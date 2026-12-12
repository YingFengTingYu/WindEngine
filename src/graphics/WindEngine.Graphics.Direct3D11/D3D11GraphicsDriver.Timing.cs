using WindEngine.Graphics.Direct3D11.Interop;
using WindEngine.Graphics.Direct3D11.Bindings;

namespace WindEngine.Graphics.Direct3D11;

public unsafe sealed partial class D3D11GraphicsDriver
{
    /// <summary>Creates reusable hardware queries for profiling on the render thread.</summary>
    public GpuTimer CreateGpuTimer()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return new GpuTimer(this);
    }

    public sealed class GpuTimer : IDisposable
    {
        private enum State { Idle, Open, Pending, Disposed }
        private readonly D3D11GraphicsDriver driver;
        private void* disjoint, first, last;
        private State state;

        internal GpuTimer(D3D11GraphicsDriver driver)
        {
            this.driver = driver;
            try
            {
                disjoint = CreateQuery(3); // D3D11_QUERY_TIMESTAMP_DISJOINT
                first = CreateQuery(2);    // D3D11_QUERY_TIMESTAMP
                last = CreateQuery(2);
            }
            catch { Dispose(); throw; }
        }

        private void* CreateQuery(uint type)
        {
            ID3D11Device* device = driver.device.Handle;
            uint* descriptor = stackalloc uint[2] { type, 0 };
            void* query = null;
            var create = (delegate* unmanaged[Stdcall]<ID3D11Device*, uint*, void**, int>)(*(void***)device)[24];
            Check(create(device, descriptor, &query));
            return query;
        }

        /// <summary>Starts timing after submitting any preceding 2D batch.</summary>
        public void Begin()
        {
            Ensure(State.Idle);
            driver.Flush();
            Submit(disjoint, true);
            Submit(first, false);
            state = State.Open;
        }

        /// <summary>Includes the current 2D batch and closes the GPU interval.</summary>
        public void End()
        {
            Ensure(State.Open);
            driver.Flush();
            Submit(last, false);
            Submit(disjoint, false);
            state = State.Pending;
        }

        /// <summary>Polls without flushing or waiting. On completion, a null duration means the GPU clock was disjoint.</summary>
        public bool TryRead(out double? milliseconds)
        {
            Ensure(State.Pending);
            milliseconds = null;
            ID3D11DeviceContext* context = driver.deviceContext.Handle;
            var read = (delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, void*, uint, uint, int>)(*(void***)context)[29];
            // D3D11_QUERY_DATA_TIMESTAMP_DISJOINT is 16 bytes (UINT64 Frequency, BOOL Disjoint, padding).
            ulong* clock = stackalloc ulong[2];
            const uint noFlush = 1;
            int result = read(context, disjoint, clock, 16, noFlush);
            Check(result);
            if (result == 1) return false; // S_FALSE
            if (clock[0] != 0 && *(int*)(clock + 1) == 0)
            {
                ulong start = 0, end = 0;
                int a = read(context, first, &start, 8, noFlush);
                int b = read(context, last, &end, 8, noFlush);
                Check(a);
                Check(b);
                if (a == 1 || b == 1) return false;
                if (end >= start) milliseconds = (end - start) * 1000d / clock[0];
            }
            state = State.Idle;
            return true;
        }

        private void Submit(void* query, bool begin)
        {
            ID3D11DeviceContext* context = driver.deviceContext.Handle;
            var method = (delegate* unmanaged[Stdcall]<ID3D11DeviceContext*, void*, void>)(*(void***)context)[begin ? 27 : 28];
            method(context, query);
        }

        private void Ensure(State expected)
        {
            ObjectDisposedException.ThrowIf(state == State.Disposed || driver.disposed, this);
            if (state != expected) throw new InvalidOperationException($"Timer is {state}, expected {expected}.");
        }

        public void Dispose()
        {
            if (state == State.Disposed) return;
            if (state == State.Open && !driver.disposed) End();
            state = State.Disposed;
            ComInterop.Release(last);
            ComInterop.Release(first);
            ComInterop.Release(disjoint);
        }
    }
}
