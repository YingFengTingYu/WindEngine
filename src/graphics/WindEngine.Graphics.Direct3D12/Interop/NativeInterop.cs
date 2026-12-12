using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Direct3D12.Interop
{
    [StructLayout(LayoutKind.Sequential)]
    internal unsafe struct ComPtr<T>
        where T : unmanaged
    {
        public T* Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Bool32
    {
        private readonly int value;
        public Bool32(bool value)
        {
            this.value = value ? 1 : 0;
        }

        public static implicit operator Bool32(bool value)
        {
            return new Bool32(value);
        }

        public static implicit operator bool(Bool32 value)
        {
            return value.value != 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Box2D<T>
        where T : unmanaged
    {
        public readonly T X1;
        public readonly T Y1;
        public readonly T X2;
        public readonly T Y2;
        public Box2D(T x1, T y1, T x2, T y2)
        {
            this.X1 = x1;
            this.Y1 = y1;
            this.X2 = x2;
            this.Y2 = y2;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct Vector2D<T>
        where T : unmanaged
    {
        public readonly T X;
        public readonly T Y;
        public Vector2D(T x, T y)
        {
            this.X = x;
            this.Y = y;
        }
    }

    internal static unsafe class ComInterop
    {
        public static bool HasHandle<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return value.Handle != null;
        }

        public static uint Release<T>(ComPtr<T> value)
            where T : unmanaged
        {
            return Release(value.Handle);
        }

        public static uint Release(void* handle)
        {
            if (handle == null)
            {
                return 0;
            }

            void** vtable = *(void***)handle;
            return ((delegate* unmanaged[Stdcall]<void*, uint>)vtable[2])(handle);
        }

        public static int QueryInterface<TSource, TResult>(ComPtr<TSource> source, in Guid interfaceId, out ComPtr<TResult> result)
            where TSource : unmanaged where TResult : unmanaged
        {
            result = default;
            Guid id = interfaceId;
            TResult* handle = null;
            void** vtable = *(void***)source.Handle;
            int hresult = ((delegate* unmanaged[Stdcall]<TSource*, Guid*, TResult**, int>)vtable[0])(source.Handle, &id, &handle);
            result.Handle = handle;
            return hresult;
        }
    }
}
