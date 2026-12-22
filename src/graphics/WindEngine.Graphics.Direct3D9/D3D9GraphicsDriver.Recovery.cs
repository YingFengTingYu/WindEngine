using WindEngine.Graphics.Direct3D9.Bindings;
using WindEngine.Graphics.Rendering;
using Format = WindEngine.Graphics.Direct3D9.Bindings.Format;

namespace WindEngine.Graphics.Direct3D9;

public sealed unsafe partial class D3D9GraphicsDriver
{
    private const int DeviceLost = unchecked((int)0x88760868);
    private const int DeviceNotReset = unchecked((int)0x88760869);
    private bool deviceLost, resetPending, resetting;

    /// <summary>Host exception filter for device loss reported outside Present, for example on resize.</summary>
    public bool HandleDeviceLoss(Exception error)
    {
        if (error is not D3D9Exception || error.HResult is not (DeviceLost or DeviceNotReset)) return false;
        deviceLost = true;
        return true;
    }

    /// <summary>Poll before a frame on the device thread. Skip the frame while recovery is pending.
    /// After a device loss render targets must be redrawn. Managed textures retain their contents.</summary>
    public bool TryRecoverDevice()
    {
        if (disposed || resetting) return false;
        if (!deviceLost) return true;
        if (!host.IsRenderThread) throw new InvalidOperationException("D3D9 recovery requires the device thread.");
        if (host.BackBufferWidth < 1 || host.BackBufferHeight < 1) return false;
        return RecoverDevice(device.TestCooperativeLevel());
    }

    private bool RecoverDevice(int status)
    {
        if (status == DeviceLost) return false;
        if (status != DeviceNotReset) D3D9Compat.Check(status, "TestCooperativeLevel");
        resetting = true;
        try
        {
            // A failed Reset permits only TestCooperativeLevel, another Reset and releases.
            // Detach bindings once, before the first attempt, never during a retry.
            if (!resetPending)
            {
                vertexCount = indexCount = 0;
                multisampleDirty = false;
                multisampleTarget = null;
                Context?.RenderTargets.BeginDeviceReset();
                try
                {
                    EndSceneIfNeeded();
                    EndMeshState();
                    for (int i = 1; i < boundColorTargets; i++) device.SetRenderTarget(i, null);
                    ReleaseDeviceReferences();
                }
                catch (D3D9Exception error) when (HandleDeviceLoss(error)) { }
                ReleaseVolatileResources();
                resetPending = true;
            }

            var parameters = CreatePresentParameters();
            device.Reset(parameters);
            resetPending = false;
            presentParameters = parameters;
            presentationSwapChain = device.CreateAdditionalSwapChain(parameters);
            InitializeDynamicVertexBuffers();
            InitializeDeviceState();
            foreach (var target in resettableTextures)
            {
                target.ReplaceDeviceTexture(CreateD3DTexture(target.StorageWidth, target.StorageHeight, true, target.Format));
                if (!target.Multisampled) continue;
                target.MultisampleColor = device.CreateMultisampleColor(target.StorageWidth, target.StorageHeight, Format.A8R8G8B8);
                target.DepthSurface = device.CreateDepthSurface(target.StorageWidth, target.StorageHeight, MultisampleType.Multisample4);
            }
            foreach (var mesh in ownedMeshes)
            {
                if (!mesh.Dynamic) continue;
                mesh.Vertices = device.CreateVertexBuffer(checked(mesh.VertexCount * sizeof(MeshVertex3D)),
                    Usage.WriteOnly | Usage.Dynamic, Pool.Default);
                mesh.Vertices.SetData(0, mesh.LastVertices.AsSpan(), LockFlags.Discard);
            }

            if (!currentContext.IsScreen && GetTexture(currentContext.Image).Multisampled)
                multisampleTarget = GetTexture(currentContext.Image);
            BindCurrentRenderTarget();
            Context?.RenderTargets.EndDeviceReset();
            deviceLost = false;
            return true;
        }
        catch (D3D9Exception error) when (HandleDeviceLoss(error))
        {
            return false;
        }
        finally { resetting = false; }
    }

    private void ReleaseVolatileResources()
    {
        sceneBegun = meshActive = cachedBatchClipValid = false;
        boundColorTargets = 1;
        boundMesh = null;
        boundDepth = null;
        currentTexture = null;
        activeShaders = null;
        InvalidateBatchDeviceState();
        if (Context != null) Context.SpriteBatchBegan = false;
        screenDepth?.Dispose();
        screenDepth = null;
        foreach (var target in resettableTextures)
        {
            ReleaseTargetDepth(target);
            target.MultisampleColor?.Dispose();
            target.MultisampleColor = null;
            target.ReleaseDeviceTexture()?.Dispose();
        }
        foreach (var mesh in ownedMeshes)
        {
            if (!mesh.Dynamic) continue;
            mesh.Vertices?.Dispose();
            mesh.Vertices = null;
        }
        DisposeDynamicVertexBuffers();
        presentationSwapChain?.Dispose();
        presentationSwapChain = null;
    }
}
