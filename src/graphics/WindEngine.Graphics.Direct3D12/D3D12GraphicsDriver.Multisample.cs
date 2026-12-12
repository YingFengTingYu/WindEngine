using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D12.Interop;
using WindEngine.Graphics.Direct3D12.Bindings;
using DxgiFormat = WindEngine.Graphics.Direct3D12.Bindings.Format;

namespace WindEngine.Graphics.Direct3D12;

public unsafe sealed partial class D3D12GraphicsDriver
{
    private readonly Dictionary<(DrawMode Mode, bool Lines), ComPtr<ID3D12PipelineState>> multisampleBatchPipelines = new();
    private D3D12Texture multisampleTarget;
    private bool multisampleDirty;
    private uint CurrentSampleCount => multisampleTarget != null ? IMultisampleRenderTargetDriver.SampleCount : 1u;

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height) =>
        this.host.IsRenderThread ? TryCreateMultisampleRenderTarget(width, height)
            : InvokeOnD3D12Thread(() => TryCreateMultisampleRenderTarget(width, height));

    private DeviceImage TryCreateMultisampleRenderTarget(int width, int height)
    {
        const DxgiFormat format = DxgiFormat.FormatB8G8R8A8Unorm;
        const uint samples = IMultisampleRenderTargetDriver.SampleCount;
        if (!this.device.SupportsMultisample(format, DxgiFormat.FormatD32Float, samples)) return null;

        ResourceDesc description = CreateTexture2DDescription(format, width, height, ResourceFlags.AllowRenderTarget);
        description.SampleDesc = new SampleDesc(samples, 0);
        var colorClear = CreateClearValue(format, 0f, 0f, 0f, 0f);
        ComPtr<ID3D12Resource> color = default;
        D3D12Texture target = null;
        try
        {
            color = CreateCommittedResource(HeapType.Default, description, ResourceStates.RenderTarget, &colorClear);
            target = CreateTextureResource(width, height, format, true, false, ResourceStates.PixelShaderResource, multisample: color);
            target.MultisampleColor = color;
            color = default;
            var image = new D3D12DeviceImage(this, target);
            this.ownedTextures.Add(target);
            return image;
        }
        catch (Exception error) when (error.HResult == unchecked((int)0x887a0004)) // DXGI_ERROR_UNSUPPORTED
        {
            target?.Dispose();
            return null;
        }
        catch
        {
            target?.Dispose();
            throw;
        }
        finally { DisposeIfSet(color); }
    }

    private void ResolveMultisampleTarget()
    {
        if (!this.multisampleDirty) return;
        EnsureCommandList();
        D3D12Texture target = this.multisampleTarget;
        TransitionResource(target.MultisampleColor, ResourceStates.RenderTarget, ResourceStates.ResolveSource);
        Transition(target, ResourceStates.ResolveDest);
        this.commandList.ResolveColor(target.Resource, target.MultisampleColor, target.Format);
        Transition(target, ResourceStates.PixelShaderResource);
        TransitionResource(target.MultisampleColor, ResourceStates.ResolveSource, ResourceStates.RenderTarget);
        this.renderTargetBound = false;
        this.multisampleDirty = false;
    }

    private ComPtr<ID3D12PipelineState> GetMultisampleBatchPipeline(bool lines)
    {
        DrawMode blend = (DrawMode)this.currentDrawMode switch
        {
            DrawMode.Multiply or DrawMode.Screen or DrawMode.SourceAlphaDestinationAlpha => (DrawMode)this.currentDrawMode,
            _ => DrawMode.Normal
        };
        if (this.multisampleBatchPipelines.TryGetValue((blend, lines), out var pipeline)) return pipeline;

        var vertexCode = D3D12ShaderBytecode.BatchVertexShader;
        var pixelCode = D3D12ShaderBytecode.BatchPixelShader;
        fixed (byte* vertex = vertexCode, pixel = pixelCode, position = "POSITION\0"u8, uv = "TEXCOORD\0"u8, color = "COLOR\0"u8)
        {
            InputElementDesc* elements = stackalloc InputElementDesc[3]
            {
                new(position, 0, DxgiFormat.FormatR32G32Float, 0, 0, InputClassification.PerVertexData, 0),
                new(uv, 0, DxgiFormat.FormatR32G32Float, 0, 8, InputClassification.PerVertexData, 0),
                new(color, 0, DxgiFormat.FormatR32G32B32A32Float, 0, 16, InputClassification.PerVertexData, 0)
            };
            var topology = lines ? PrimitiveTopologyType.Line : PrimitiveTopologyType.Triangle;
            var description = CreatePipelineStateDescription(elements, vertex, vertexCode.Length, pixel, pixelCode.Length, topology, CurrentSampleCount);
            SetBlendMode(ref description, blend);
            Check(this.device.CreateGraphicsPipelineState(ref description, out pipeline));
        }
        this.multisampleBatchPipelines.Add((blend, lines), pipeline);
        return pipeline;
    }
}
