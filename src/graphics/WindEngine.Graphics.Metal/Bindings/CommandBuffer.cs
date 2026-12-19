using static WindEngine.Graphics.Metal.ObjC;

namespace WindEngine.Graphics.Metal;

internal sealed class MetalCommandQueue : MetalObject
{
    internal readonly MetalDevice Device;
    internal readonly bool Modern;
    internal readonly nint CompletionEvent;
    internal ulong Timeline;

    internal MetalCommandQueue(MetalDevice device, bool modern)
        : base(Send(device.Handle, Sel(modern ? "newMTL4CommandQueue" : "newCommandQueue")))
    {
        Device = device;
        Modern = modern;
        if (modern) CompletionEvent = Require(Send(device.Handle, Sel("newSharedEvent")), "completion event");
    }

    internal MetalCommandBuffer CommandBuffer() => new(this);
    public override void Dispose()
    {
        if (Handle != 0 && Modern) objc_release(CompletionEvent);
        base.Dispose();
    }
}

internal sealed class MetalCommandBuffer : MetalObject
{
    private readonly MetalCommandQueue queue;
    internal readonly Metal4Submission? Modern;
    private nint drawable;
    private ulong signal;

    internal MetalCommandBuffer(MetalCommandQueue queue)
        : base(queue.Modern ? Send(queue.Device.Handle, Sel("newCommandBuffer")) : objc_retain(Send(queue.Handle, Sel("commandBuffer"))))
    {
        this.queue = queue;
        if (queue.Modern) Modern = new(queue.Device.Handle, Handle);
    }

    internal MetalRenderCommandEncoder CreateRenderCommandEncoder(MTLRenderPassDescriptor pass)
    {
        Modern?.UseAttachments(pass.Handle);
        return new(objc_retain(Send(Handle, Sel("renderCommandEncoderWithDescriptor:"), pass.Handle)), Modern);
    }

    internal MetalComputeCommandEncoder ComputeCommandEncoder => new(objc_retain(Get("computeCommandEncoder")), Modern);
    internal MetalBlitCommandEncoder BlitCommandEncoder => new(objc_retain(Get(Modern == null ? "blitCommandEncoder" : "computeCommandEncoder")), Modern);

    internal void PresentDrawable(MetalDrawable target)
    {
        if (Modern == null) Set("presentDrawable:", target.Handle);
        else drawable = target.Handle;
    }

    internal unsafe void Commit()
    {
        if (Modern == null)
        {
            Get("commit");
            return;
        }
        Modern.Finish(Handle);
        nint buffer = Handle;
        if (drawable != 0) Send(queue.Handle, Sel("waitForDrawable:"), drawable);
        Send(queue.Handle, Sel("commit:count:"), (nint)(&buffer), 1);
        if (drawable != 0)
        {
            Send(queue.Handle, Sel("signalDrawable:"), drawable);
            Send(drawable, Sel("present"));
        }
        signal = ++queue.Timeline;
        Send(queue.Handle, Sel("signalEvent:value:"), queue.CompletionEvent, (nint)signal);
    }

    internal void WaitUntilCompleted()
    {
        if (Modern == null)
        {
            Get("waitUntilCompleted");
            if ((MTLCommandBufferStatus)Get("status") == MTLCommandBufferStatus.Error)
                throw new InvalidOperationException($"Metal submission failed: {ObjC.Error(Get("error"))?.LocalizedDescription}");
        }
        else if (signal != 0 && Bool(queue.CompletionEvent, Sel("waitUntilSignaledValue:timeoutMS:"), signal, 60000) == 0)
            throw new TimeoutException("Timed out waiting for Metal 4 command completion.");
    }

    public override void Dispose()
    {
        if (Handle != 0) Modern?.Dispose();
        base.Dispose();
    }
}
