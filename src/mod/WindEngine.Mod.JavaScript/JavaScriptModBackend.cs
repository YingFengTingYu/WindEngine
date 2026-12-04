using Jint;
using Jint.Native;
using Jint.Native.Function;
using Jint.Runtime.Descriptors;
using Jint.Runtime.Interop;

namespace WindEngine.Mod.JavaScript
{
    public sealed class JavaScriptModBackend : IModBackend
    {
        public IDisposable Load(ModContext context, ModPackage package)
        {
            var engine = new Engine(options =>
            {
                options.Host.StringCompilationAllowed = false;
                options.AgentCanSuspend = false;
                options.LimitRecursion(128).MaxStatements(100_000).LimitMemory(16_000_000)
                       .MaxArraySize(1_000_000).TimeoutInterval(ModContext.ExecutionTimeout)
                       .RegexTimeoutInterval(ModContext.ExecutionTimeout);
            });
            try
            {
                engine.SetValue("hook", new ClrFunction(engine, "hook", (_, args) =>
                {
                    if (args.Length != 2 || !args[0].IsString() || args[1] is not Function function)
                    {
                        throw new ArgumentException("hook expects a string and a function.");
                    }

                    var id = args[0].AsString();
                    var resultLayout = context.StructResultLayout(id);
                    context.Register(id, arguments =>
                    {
                        var value = engine.Call(function, ModHookReference.ToScriptArguments(arguments, argument => ToJs(engine, argument),
                            reference => CreateReference(engine, reference)));
                        engine.Advanced.ProcessTasks();
                        return resultLayout is null ? FromJs(value) : ReadStructure(value, resultLayout);
                    });
                    return JsValue.Undefined;
                }));
                engine.SetValue("game", new ClrFunction(engine, "game", (_, args) =>
                {
                    if (args.Length == 0 || !args[0].IsString())
                    {
                        throw new ArgumentException("game expects an API name.");
                    }

                    var arguments = new object?[args.Length - 1];
                    for (int i = 0; i < arguments.Length; i++)
                    {
                        arguments[i] = FromJs(args[i + 1]);
                    }

                    return ToJs(engine, context.CallGame(args[0].AsString(), arguments));
                }));
                engine.SetValue("proceed", new ClrFunction(engine, "proceed", (_, args) =>
                {
                    if (args.Length != 0)
                    {
                        throw new ArgumentException("proceed() takes no arguments.");
                    }

                    return ToJs(engine, context.Proceed());
                }));
                engine.SetValue("readText", new ClrFunction(engine, "readText", (_, args) =>
                {
                    if (args.Length != 1 || !args[0].IsString())
                    {
                        throw new ArgumentException("readText expects a package-relative path.");
                    }

                    return package.ReadText(args[0].AsString());
                }));
                engine.Execute(package.ReadText(package.EntryPoint), package.EntryPoint);
                return engine;
            }
            catch
            {
                engine.Dispose();
                throw;
            }
        }

        private static JsValue CreateReference(Engine engine, ModHookReference reference)
        {
            var value = engine.Intrinsics.Object.Construct([]);
            var get = new ClrFunction(engine, "get value", (_, _) => ToJs(engine, reference.Read()));
            var set = new ClrFunction(engine, "set value", (_, args) =>
            {
                reference.Write(FromJs(args.Length == 0 ? JsValue.Undefined : args[0]));
                return JsValue.Undefined;
            });
            value.DefineOwnProperty("value", new GetSetPropertyDescriptor(get, set, enumerable: true, configurable: false));
            value.PreventExtensions();
            return value;
        }

        private static JsValue ToJs(Engine engine, object? value)
        {
            if (value is ModHookStructValue structure)
            {
                var fields = structure.Layout.Fields;
                var record = engine.Intrinsics.Object.Construct([]);
                for (int i = 0; i < fields.Length; i++)
                {
                    record.FastSetDataProperty(fields[i].Name, ToJs(engine, structure.GetField(i)));
                }

                return record;
            }

            return ModValues.ToScriptScalar(value) switch
            {
                double n => JsNumber.Create(n),
                bool b => b,
                string s => s,
                _ => JsValue.Null
            };
        }

        private static ModHookStructValue ReadStructure(JsValue value, ModHookStructLayout layout)
        {
            if (value is not JsObject record || record.GetOwnProperties().Take(layout.Fields.Length + 1).Count() != layout.Fields.Length)
            {
                throw new InvalidCastException($"JavaScript hook must return an object with the fields of '{layout.TypeName}'.");
            }

            var values = new object?[layout.Fields.Length];
            for (int i = 0; i < values.Length; i++)
            {
                var field = layout.Fields[i];
                var property = record.GetOwnProperty(field.Name);
                if (!property.IsDataDescriptor())
                {
                    throw new InvalidCastException($"JavaScript hook result requires own data field '{field.Name}' of '{layout.TypeName}'.");
                }

                values[i] = FromJs(property.Value);
            }

            return new ModHookStructValue(layout, values);
        }

        private static object? FromJs(JsValue value)
        {
            if (value.IsNull() || value.IsUndefined())
            {
                return null;
            }

            if (value.IsString())
            {
                return value.AsString();
            }

            if (value.IsBoolean())
            {
                return value.AsBoolean();
            }

            if (value.IsNumber())
            {
                return value.AsNumber();
            }

            throw new ArgumentException($"Unsupported JavaScript value {value.Type}.");
        }
    }
}
