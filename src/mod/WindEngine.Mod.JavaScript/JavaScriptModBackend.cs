using Jint;
using Jint.Native;
using Jint.Native.Function;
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

                    context.Register(args[0].AsString(), arguments =>
                                {
                        var value = engine.Call(function, Array.ConvertAll(arguments, ToJs));
                        engine.Advanced.ProcessTasks();
                        return FromJs(value);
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

                    return ToJs(context.CallGame(args[0].AsString(), arguments));
                }));
                engine.SetValue("proceed", new ClrFunction(engine, "proceed", (_, args) =>
                {
                    if (args.Length != 0)
                    {
                        throw new ArgumentException("proceed() takes no arguments.");
                    }

                    return ToJs(context.Proceed());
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

        private static JsValue ToJs(object? value) => ModValues.ToScriptScalar(value) switch
        {
            double n => JsNumber.Create(n),
            bool b => b,
            string s => s,
            _ => JsValue.Null
        };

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
