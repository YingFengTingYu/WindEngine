using WindEngine.Graphics.Direct3D12.Interop;
using WindEngine.Graphics.Direct3D12.Bindings;

namespace WindEngine.Graphics.Direct3D12
{
    internal static unsafe class D3D12Compat
    {
        public static ComPtr<T> Attach<T>(T* handle)
            where T : unmanaged
        {
            ComPtr<T> result = default;
            result.Handle = handle;
            return result;
        }

        public static uint Release<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return ComInterop.Release(value);
        }

        public static uint Release(void* handle)
        {
            return ComInterop.Release(handle);
        }

        public static void* GetBufferPointer(ComPtr<ID3D10Blob> blob)
        {
            void** vtable = *(void***)blob.Handle;
            return ((delegate* unmanaged[Stdcall]<ID3D10Blob*, void*>)vtable[3])(blob.Handle);
        }

        public static nuint GetBufferSize(ComPtr<ID3D10Blob> blob)
        {
            void** vtable = *(void***)blob.Handle;
            return ((delegate* unmanaged[Stdcall]<ID3D10Blob*, nuint>)vtable[4])(blob.Handle);
        }
    }
}
