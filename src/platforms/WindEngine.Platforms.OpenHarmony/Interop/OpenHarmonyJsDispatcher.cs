using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace WindEngine.Platforms.OpenHarmony
{
    internal sealed unsafe class OpenHarmonyJsDispatcher : IDisposable
    {
        private readonly napi_threadsafe_function function;
        private bool disposed;
        internal OpenHarmonyJsDispatcher(napi_env env, napi_value callback)
        {
            napi_value name = CreateString(env, "WindEngine commands");
            napi_threadsafe_function created = default;
            OpenHarmonyModule.Check(node_api.napi_create_threadsafe_function(env, callback, default, name, 0, 1, null, null, null, &Call, &created));
            this.function = created;
        }

        internal void Send(string command, string payload)
        {
            if (this.disposed)
            {
                return;
            }

            GCHandle handle = GCHandle.Alloc(new Command(command, payload));
            napi_status result = node_api.napi_call_threadsafe_function(this.function, (void*)GCHandle.ToIntPtr(handle), napi_threadsafe_function_call_mode.napi_tsfn_nonblocking);
            if (result != napi_status.napi_ok)
            {
                handle.Free();
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Call(napi_env env, napi_value callback, void* context, void* data)
        {
            if (data == null)
            {
                return;
            }

            GCHandle handle = GCHandle.FromIntPtr((nint)data);
            try
            {
                if (env.Pointer == 0 || callback.Pointer == 0)
                {
                    return;
                }

                Command command = (Command)handle.Target;
                napi_value* args = stackalloc napi_value[2];
                args[0] = CreateString(env, command.Name);
                args[1] = CreateString(env, command.Payload);
                napi_value receiver = default;
                OpenHarmonyModule.Check(node_api.napi_get_undefined(env, &receiver));
                _ = node_api.napi_call_function(env, receiver, callback, 2, args, null);
            }
            catch (Exception error)
            {
                Hilog.Error("WindEngine", error.ToString());
            }
            finally
            {
                handle.Free();
            }
        }

        private static napi_value CreateString(napi_env env, string text)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            napi_value result = default;
            fixed (byte* pointer = bytes)
                OpenHarmonyModule.Check(node_api.napi_create_string_utf8(env, (sbyte*)pointer, (nuint)bytes.Length, &result));
            return result;
        }

        public void Dispose()
        {
            if (this.disposed)
            {
                return;
            }

            this.disposed = true;
            _ = node_api.napi_release_threadsafe_function(this.function, napi_threadsafe_function_release_mode.napi_tsfn_release);
        }

        private sealed record Command(string Name, string Payload);
    }
}
