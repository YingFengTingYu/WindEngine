using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D10.Interop;
using WindEngine.Graphics.Direct3D10.Bindings;
using DxgiFormat = WindEngine.Graphics.Direct3D10.Bindings.Format;
using static WindEngine.Graphics.Direct3D10.Interop.ComInterop;

namespace WindEngine.Graphics.Direct3D10;

public sealed unsafe partial class D3D10GraphicsDriver
{
    private D3D10Texture pendingResolve;
    private ComPtr<ID3D10RasterizerState> multisampleRasterizer;
    private ComPtr<ID3D10RasterizerState> multisampleScissorRasterizer;

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height)
    {
        return this.host.IsRenderThread ? TryCreateMultisampleRenderTarget(width, height)
            : InvokeOnD3D10Thread(() => TryCreateMultisampleRenderTarget(width, height));
    }

    private DeviceImage TryCreateMultisampleRenderTarget(int width, int height)
    {
        DxgiFormat format = ColorTargetFormat;
        const uint samples = IMultisampleRenderTargetDriver.SampleCount;
        uint support = 0;
        if (this.device.CheckFormatSupport(format, ref support) < 0 ||
            ((FormatSupport)support & FormatSupport.MultisampleResolve) == 0 ||
            !SupportsMultisampling(format, samples) ||
            !SupportsMultisampling(DepthFormat, samples))
            return null;

        var description = new Texture2DDesc
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = format,
            SampleDesc = new SampleDesc(samples, 0),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.RenderTarget
        };
        ComPtr<ID3D10Texture2D> color = default;
        ComPtr<ID3D10RenderTargetView> colorView = default;
        ComPtr<ID3D10DepthStencilView> depthView = default;
        D3D10Texture resolved = null;
        try
        {
            Check(this.device.CreateTexture2D(ref description, null, ref color));
            Check(this.device.CreateRenderTargetView(color, (RenderTargetViewDesc*)null, ref colorView));
            EnsureDepthView(ref depthView, color);
            EnsureMultisampleRasterizers();
            resolved = CreateTextureResource(width, height, format, true, false, resolveDestination: true);
            resolved.MultisampleTexture = color;
            resolved.RenderTargetView = colorView;
            resolved.DepthView = depthView;
            color = default;
            colorView = default;
            depthView = default;
            var image = new D3D10DeviceImage(this, resolved);
            this.ownedTextures.Add(resolved);
            return image;
        }
        // Some 10Level9 drivers advertise the sample count but reject the attachment combination.
        catch (Exception error) when (error.HResult == unchecked((int)0x887a0004) ||
            Level9 && error.HResult == unchecked((int)0x80070057)) // DXGI_ERROR_UNSUPPORTED or E_INVALIDARG
        {
            resolved?.ReleaseNativeResources();
            return null;
        }
        catch
        {
            resolved?.ReleaseNativeResources();
            throw;
        }
        finally
        {
            DisposeIfSet(depthView);
            DisposeIfSet(colorView);
            DisposeIfSet(color);
        }
    }

    private bool SupportsMultisampling(DxgiFormat format, uint samples) =>
        this.device.CheckMultisampleQualityLevels(format, samples, out uint levels) >= 0 && levels != 0;

    private void EnsureMultisampleRasterizers()
    {
        if (HasHandle(this.multisampleScissorRasterizer)) return;
        var description = new RasterizerDesc
        {
            FillMode = FillMode.Solid,
            CullMode = CullMode.None,
            DepthClipEnable = true,
            MultisampleEnable = true
        };
        if (!HasHandle(this.multisampleRasterizer))
            Check(this.device.CreateRasterizerState(ref description, ref this.multisampleRasterizer));
        description.ScissorEnable = true;
        Check(this.device.CreateRasterizerState(ref description, ref this.multisampleScissorRasterizer));
    }

    private void ResolveMultisampleTarget()
    {
        D3D10Texture target = this.pendingResolve;
        if (target == null) return;

        UnbindShaderResource();
        this.device.OMSetRenderTargets(0, (ID3D10RenderTargetView**)null, (ID3D10DepthStencilView*)null);
        this.appliedRenderTargetValid = false;
        this.device.ResolveColor(target.Texture, target.MultisampleTexture, target.Format);
        this.pendingResolve = null;
    }
}
