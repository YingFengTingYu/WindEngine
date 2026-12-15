using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
#if !VISIONOS
using Foundation;
using global::Metal;
#endif

namespace WindEngine.Graphics.Metal;

public unsafe sealed partial class MetalGraphicsDriver
{
    private readonly Dictionary<(bool Replace, DrawMode Mode), IMTLRenderPipelineState> multisampleBatchPipelines = new();
    private MetalTexture? multisampleTarget;
    private nuint CurrentSampleCount => multisampleTarget != null ? IMultisampleRenderTargetDriver.SampleCount : 1u;

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height) =>
        (NSThread.IsMain ? TryCreateMultisampleRenderTarget(width, height)
            : InvokeOnMainThread(() => TryCreateMultisampleRenderTarget(width, height)))!;

    private DeviceImage? TryCreateMultisampleRenderTarget(int width, int height)
    {
        const int samples = IMultisampleRenderTargetDriver.SampleCount;
        if ((!this.device.SupportsFamily(MTLGpuFamily.Apple3) && !this.device.SupportsFamily(MTLGpuFamily.Mac2)) ||
            !this.device.SupportsTextureSampleCount(samples))
            return null;

        MetalTexture? target = TryCreateNativeTexture(width, height, true, MTLPixelFormat.BGRA8Unorm);
        if (target == null) return null;
        try
        {
            using var descriptor = MTLTextureDescriptor.CreateTexture2DDescriptor(target.PixelFormat, (nuint)width, (nuint)height, false);
            descriptor.TextureType = MTLTextureType.k2DMultisample;
            descriptor.SampleCount = samples;
            descriptor.StorageMode = MTLStorageMode.Private;
            descriptor.Usage = MTLTextureUsage.RenderTarget;
            target.MultisampleColor = this.device.CreateTexture(descriptor);
            if (target.MultisampleColor == null)
            {
                target.Dispose();
                return null;
            }
            return new MetalDeviceImage(this, target);
        }
        catch
        {
            target.Dispose();
            throw;
        }
    }

    private IMTLRenderPipelineState GetMultisampleBatchPipeline(bool replace, int drawMode)
    {
        DrawMode blendMode = (DrawMode)drawMode switch
        {
            DrawMode.Multiply or DrawMode.Screen or DrawMode.SourceAlphaDestinationAlpha when !replace => (DrawMode)drawMode,
            _ => DrawMode.Normal
        };
        var key = (replace, blendMode);
        if (!this.multisampleBatchPipelines.TryGetValue(key, out var pipeline))
        {
            pipeline = CreatePipelineState(!replace, blendMode, CurrentSampleCount);
            this.multisampleBatchPipelines.Add(key, pipeline);
        }
        return pipeline;
    }

    private void DisposeMultisampleTarget(MetalTexture target)
    {
        if (ReferenceEquals(this.multisampleTarget, target))
            RenderDevice.BindTargets(RenderTargetBinding.Screen);
        else
        {
            Flush(MetalFlushReason.DrawBoundary);
            SubmitPendingDraws();
        }
        target.Dispose();
    }
}
