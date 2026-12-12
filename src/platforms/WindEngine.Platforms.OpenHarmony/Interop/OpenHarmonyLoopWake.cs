using WindEngine.App;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindEngine.Platforms.OpenHarmony.Interop
{
    // A native wake signal only. All business work remains in Core's AppLoop queue.
    internal sealed unsafe class OpenHarmonyLoopWake : IDisposable
    {
        private readonly napi_threadsafe_function function;
        private bool disposed;

        internal OpenHarmonyLoopWake(napi_env env, Action pump)
        {
            GCHandle context = GCHandle.Alloc(pump);
            try
            {
                napi_value name = default;
                fixed (byte* text = "WindEngine AppLoop"u8)
                    OpenHarmonyModule.Check(node_api.napi_create_string_utf8(env, (sbyte*)text, 18, &name));
                napi_threadsafe_function created = default;
                void* data = (void*)GCHandle.ToIntPtr(context);
                OpenHarmonyModule.Check(node_api.napi_create_threadsafe_function(env, default, default, name, 1, 1, data, &Finalize, data, &Pump, &created));
                this.function = created;
            }
            catch
            {
                context.Free();
                throw;
            }
        }

        internal void Request()
        {
            if (!this.disposed)
            {
                // Core coalesces requests; at most one signal needs to be pending.
                napi_status result = node_api.napi_call_threadsafe_function(this.function, null, napi_threadsafe_function_call_mode.napi_tsfn_nonblocking);
                if (result != napi_status.napi_queue_full)
                {
                    OpenHarmonyModule.Check(result);
                }
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Pump(napi_env env, napi_value callback, void* context, void* data)
        {
            if (env.Pointer != 0)
            {
                // The supplied callback catches errors before returning to native code.
                ((Action)GCHandle.FromIntPtr((nint)context).Target)();
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void Finalize(napi_env env, void* data, void* hint) => GCHandle.FromIntPtr((nint)data).Free();

        public void Dispose()
        {
            if (!this.disposed)
            {
                this.disposed = true;
                _ = node_api.napi_release_threadsafe_function(this.function, napi_threadsafe_function_release_mode.napi_tsfn_abort);
            }
        }
    }
}
