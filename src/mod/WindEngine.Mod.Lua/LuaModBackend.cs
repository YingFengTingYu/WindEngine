using global::Lua;
using global::Lua.Standard;
using System.Diagnostics;

namespace WindEngine.Mod.Lua
{
    public sealed class LuaModBackend : IModBackend
    {
        public IDisposable Load(ModContext context, ModPackage package)
        {
            var state = LuaState.Create();
            try
            {
                LuaTable? referenceMetatable = null;
                state.OpenBasicLibrary();
                state.OpenMathLibrary();
                state.OpenStringLibrary();
                state.OpenTableLibrary();
                state.OpenBitwiseLibrary();

                // Count in the interpreter thread so loops also stop on single-threaded AOT hosts.
                const int budgetIntervals = 100;
                int remaining = budgetIntervals;
                long start = Stopwatch.GetTimestamp();
                state.SetHook(new LuaFunction((ctx, _) =>
                {
                    if (--remaining <= 0 || PortableLibraryCompat.GetElapsedTime(start) >= ModContext.ExecutionTimeout)
                    {
                        throw new TimeoutException($"Lua execution budget exceeded in '{context.Name}'.");
                    }

                    return new(ctx.Return());
                }), "", 1024);

                state.Environment["hook"] = new LuaFunction("hook", (ctx, _) =>
                {
                    if (ctx.ArgumentCount != 2)
                    {
                        throw new ArgumentException("hook expects a string and a function.");
                    }

                    var id = ctx.GetArgument<string>(0);
                    var function = ctx.GetArgument<LuaFunction>(1);
                    var resultLayout = context.StructResultLayout(id);
                    context.Register(id, args =>
                    {
                        int previous = remaining;
                        long previousStart = start;
                        remaining = budgetIntervals;
                        start = Stopwatch.GetTimestamp();
                        try
                        {
                            return Invoke(state, function, args, resultLayout, reference =>
                                new LuaValue(new LuaHookReference(reference, referenceMetatable ??= CreateReferenceMetatable())));
                        }
                        finally { remaining = previous; start = previousStart; }
                    });
                    return new(ctx.Return());
                });
                state.Environment["game"] = new LuaFunction("game", (ctx, _) =>
                {
                    var name = ctx.GetArgument<string>(0);
                    var args = new object?[ctx.ArgumentCount - 1];
                    for (int i = 0; i < args.Length; i++)
                    {
                        args[i] = FromLua(ctx.GetArgument(i + 1));
                    }

                    return new(ctx.Return(ToLua(context.CallGame(name, args))));
                });
                state.Environment["proceed"] = new LuaFunction("proceed", (ctx, _) =>
                {
                    if (ctx.ArgumentCount != 0)
                    {
                        throw new ArgumentException("proceed() takes no arguments.");
                    }

                    return new(ctx.Return(ToLua(context.Proceed())));
                });
                state.Environment["readText"] = new LuaFunction("readText", (ctx, _) =>
                {
                    if (ctx.ArgumentCount != 1)
                    {
                        throw new ArgumentException("readText expects a package-relative path.");
                    }

                    return new(ctx.Return(package.ReadText(ctx.GetArgument<string>(0))));
                });
                state.DoStringAsync(package.ReadText(package.EntryPoint), package.EntryPoint).GetAwaiter().GetResult();
                return state;
            }
            catch
            {
                state.Dispose();
                throw;
            }
        }

        private sealed class LuaHookReference(ModHookReference reference, LuaTable metatable) : ILuaUserData
        {
            public ModHookReference Reference => reference;
            public LuaTable? Metatable { get; set; } = metatable;
        }

        private static LuaTable CreateReferenceMetatable() => new()
        {
            ["__index"] = new LuaFunction("reference.value", (ctx, _) =>
            {
                var reference = ctx.GetArgument<LuaHookReference>(0).Reference;
                return new(ctx.Return(ctx.GetArgument(1).TryRead<string>(out var key) && key == "value"
                    ? ToLua(reference.Read()) : LuaValue.Nil));
            }),
            ["__newindex"] = new LuaFunction("reference.value", (ctx, _) =>
            {
                var reference = ctx.GetArgument<LuaHookReference>(0).Reference;
                if (!ctx.GetArgument(1).TryRead<string>(out var key) || key != "value")
                {
                    throw new ArgumentException("A gameplay hook reference only has a value property.");
                }
                reference.Write(FromLua(ctx.GetArgument(2)));
                return new(ctx.Return());
            })
        };

        private static object? Invoke(LuaState state, LuaFunction function, object?[] arguments, ModHookStructLayout? resultLayout,
            Converter<ModHookReference, LuaValue> convertReference)
        {
            var top = state.Stack.Count;
            try
            {
                var values = state.CallAsync(function, ModHookReference.ToScriptArguments(arguments, ToLua, convertReference))
                                  .GetAwaiter().GetResult();
                var result = values.Length == 0 ? LuaValue.Nil : values[0];
                return resultLayout is null ? FromLua(result) : ReadStructure(result, resultLayout);
            }
            finally
            {
                state.Stack.PopUntil(top);
            }
        }

        private static LuaValue ToLua(object? value)
        {
            if (value is ModHookStructValue structure)
            {
                var fields = structure.Layout.Fields;
                var table = new LuaTable(0, fields.Length);
                for (int i = 0; i < fields.Length; i++)
                {
                    table[fields[i].Name] = ToLua(structure.GetField(i));
                }

                return table;
            }

            return ModValues.ToScriptScalar(value) switch
            {
                double n => n,
                bool b => b,
                string s => s,
                _ => LuaValue.Nil
            };
        }

        private static ModHookStructValue ReadStructure(LuaValue value, ModHookStructLayout layout)
        {
            if (!value.TryRead<LuaTable>(out var table) || table.Take(layout.Fields.Length + 1).Count() != layout.Fields.Length)
            {
                throw new InvalidCastException($"Lua hook must return a table with the fields of '{layout.TypeName}'.");
            }

            var values = new object?[layout.Fields.Length];
            for (int i = 0; i < values.Length; i++)
            {
                var field = layout.Fields[i];
                if (!table.TryGetValue(field.Name, out var member))
                {
                    throw new InvalidCastException($"Lua hook result is missing field '{field.Name}' of '{layout.TypeName}'.");
                }

                values[i] = FromLua(member);
            }

            return new ModHookStructValue(layout, values);
        }

        private static object? FromLua(LuaValue value) => value.Type switch
        {
            LuaValueType.Nil => null,
            LuaValueType.Boolean => value.Read<bool>(),
            LuaValueType.String => value.Read<string>(),
            LuaValueType.Number => value.Read<double>(),
            _ => throw new ArgumentException($"Unsupported Lua value {value.Type}.")
        };
    }
}
