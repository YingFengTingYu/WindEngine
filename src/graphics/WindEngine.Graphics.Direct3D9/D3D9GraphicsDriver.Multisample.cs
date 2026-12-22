using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
using WindEngine.Graphics.Direct3D9.Bindings;

namespace WindEngine.Graphics.Direct3D9;

public unsafe sealed partial class D3D9GraphicsDriver
{
    private D3D9Texture multisampleTarget;
    private bool multisampleDirty;

    DeviceImage IMultisampleRenderTargetDriver.TryCreateMultisampleRenderTarget(int width, int height) =>
        this.host.IsRenderThread ? TryCreateMultisampleRenderTarget(width, height)
            : InvokeOnD3D9Thread(() => TryCreateMultisampleRenderTarget(width, height));

    private DeviceImage TryCreateMultisampleRenderTarget(int width, int height)
    {
        if (TextureLimits.Query(width, height, TextureUsage.RenderTarget).Support != FeatureSupport.Native) return null;
        const uint stretchRectFromTextures = 0x10;
        if ((this.textureCaps.DevCaps2 & stretchRectFromTextures) == 0) return null;

        Surface color = null;
        Surface depth = null;
        D3D9Texture target = null;
        try
        {
            color = this.device.CreateMultisampleColor(width, height, WindEngine.Graphics.Direct3D9.Bindings.Format.A8R8G8B8);
            depth = this.device.CreateDepthSurface(width, height, MultisampleType.Multisample4);
            target = CreateNativeTexture(width, height, true);
            // Check that this driver can stretch into a texture surface before reporting 4×.
            Flush();
            EndSceneIfNeeded();
            using (Surface destination = target.Texture.GetSurfaceLevel(0))
                this.device.ResolveColor(color, destination);
            target.MultisampleColor = color;
            target.Multisampled = true;
            target.DepthSurface = depth;
            color = depth = null;
            return new D3D9DeviceImage(this, target);
        }
        catch (D3D9Exception error) when (error.HResult is unchecked((int)0x8876086a) or unchecked((int)0x8876086c))
        {
            target?.Dispose();
            return null;
        }
        catch
        {
            target?.Dispose();
            throw;
        }
        finally
        {
            depth?.Dispose();
            color?.Dispose();
        }
    }

    private void ResolveMultisampleTarget()
    {
        if (!this.multisampleDirty) return;
        EndSceneIfNeeded();
        D3D9Texture target = this.multisampleTarget;
        using Surface destination = target.Texture.GetSurfaceLevel(0);
        this.device.ResolveColor(target.MultisampleColor, destination);
        this.multisampleDirty = false;
    }
}
