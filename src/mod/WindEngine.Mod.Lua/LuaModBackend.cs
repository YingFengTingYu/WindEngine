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
                    if (--remaining <= 0 || Stopwatch.GetElapsedTime(start) >= ModContext.ExecutionTimeout)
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
                    context.Register(id, args =>
                    {
                        int previous = remaining;
                        long previousStart = start;
                        remaining = budgetIntervals;
                        start = Stopwatch.GetTimestamp();
                        try { return Invoke(state, function, args); }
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

        private static object? Invoke(LuaState state, LuaFunction function, object?[] arguments)
        {
            var top = state.Stack.Count;
            try
            {
                var values = state.CallAsync(function, Array.ConvertAll(arguments, ToLua))
                                  .GetAwaiter().GetResult();
                return values.Length == 0 ? null : FromLua(values[0]);
            }
            finally
            {
                state.Stack.PopUntil(top);
            }
        }

        private static LuaValue ToLua(object? value) => ModValues.ToScriptScalar(value) switch
        {
            double n => n,
            bool b => b,
            string s => s,
            _ => LuaValue.Nil
        };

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
