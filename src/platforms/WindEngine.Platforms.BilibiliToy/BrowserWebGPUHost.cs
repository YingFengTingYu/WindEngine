using WindEngine.Graphics.WebGPU;
using WindEngine.Graphics.Rendering;
using WindEngine;

namespace WindEngine.Platforms.BilibiliToy
{
    internal sealed class BrowserWebGPUHost : IWebGPUGraphicsHost, IWebGPUComputeHost, IGraphicsBudgetSource
    {
        private readonly Func<int> getDeviceMemoryMiB;
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => GraphicsBudgetEstimate.FromSystemMemory((long)(getDeviceMemoryMiB?.Invoke() ?? 0) << 20);

        private readonly IBrowserBridge bridge;
        private readonly Func<bool, int, int, int, bool> allocateMultisampleTexture;
        public BrowserWebGPUHost(IBrowserBridge bridge, Func<bool, int, int, int, bool> allocateMultisampleTexture, Func<int> getDeviceMemoryMiB)
        {
            this.getDeviceMemoryMiB = getDeviceMemoryMiB;
            this.bridge = bridge;
            this.allocateMultisampleTexture = allocateMultisampleTexture;
        }
        public int CreateMesh(nint vertices, int vertexCount, nint indices, int indexCount)
            => bridge.CreateStaticMesh(true, (int)vertices, vertexCount, (int)indices, indexCount);
        public void DeleteMesh(int id) => bridge.DeleteStaticMesh(true, id);
        public int CreateDynamicMesh(nint vertices, int vertexCount, nint indices, int indexCount)
            => bridge.CreateDynamicMesh(true, (int)vertices, vertexCount, (int)indices, indexCount);
        public int GetMaxSkinJoints() => bridge.GetMaxSkinJoints(true);
        public int CreateSkinnedMesh(nint vertices, int vertexCount, nint indices, int indexCount, nint weights, int jointCount)
            => bridge.CreateSkinnedMesh(true, (int)vertices, vertexCount, (int)indices, indexCount, (int)weights, jointCount);
        public int GetMaxTextureSize() => bridge.GetWebGPUMaxTextureSize();
        public int GetMaxColorTargets() => bridge.GetWebGPUMaxColorTargets();
        public int GetMaxMeshInstances() => bridge.GetMaxMeshInstances(true);
        public void DrawMeshInstances(int id, int target, int width, int height, int texture, nint constants, nint transforms, int count)
            => bridge.DrawMeshInstances(true, id, target, width, height, texture, (int)constants, (int)transforms, count);
        public void DrawSkinnedMesh(int id, int target, int width, int height, int texture, nint constants, nint palette, int jointCount)
            => bridge.DrawSkinnedMesh(true, id, target, width, height, texture, (int)constants, (int)palette, jointCount);
        public void UpdateMeshVertices(int id, nint vertices, int vertexCount)
            => bridge.UpdateMeshVertices(true, id, (int)vertices, vertexCount);
        public void ClearMeshDepth(int target, int width, int height, float depth)
            => bridge.ClearMeshDepth(true, target, width, height, depth);
        public void DrawMesh(int id, int target, int width, int height, int texture, nint constants)
            => bridge.DrawStaticMesh(true, id, target, width, height, texture, (int)constants);
        public bool IsTextureFormatSupported(uint format)
        {
            return bridge.IsWebGPUTextureFormatSupported(format);
        }

        public bool AllocateTexture(int id, int width, int height)
        {
            return bridge.AllocateWebGPUTexture(id, width, height);
        }

        public bool AllocateMultisampleTexture(int id, int width, int height) =>
            this.allocateMultisampleTexture?.Invoke(true, id, width, height) ?? false;

        public bool SupportsAssetTexture(string encoding) => bridge.SupportsWebGPUAssetTexture(encoding);
        public bool UploadAssetMip(int id,string encoding,int level,int levels,int width,int height,nint data,int length) =>
            bridge.UploadWebGPUAssetMip(id,encoding,level,levels,width,height,unchecked((int)data),length);
        public bool UploadTexture(int id, int width, int height, uint format, nint data, int byteLength, int x, int y, int uploadWidth, int uploadHeight)
        {
            return bridge.UploadWebGPUTextureFromWasm(id, width, height, format, unchecked((int)data), byteLength, x, y, uploadWidth, uploadHeight);
        }

        public Task<bool> ReadTextureAsync(int id, int width, int height, nint destination, int length) =>
            bridge.ReadWebGPUTextureAsync(id, width, height, unchecked((int)destination), length);

        public bool ReadTexture(int id, int width, int height, nint destination, int byteLength)
        {
            return bridge.ReadWebGPUTextureFromWasm(id, width, height, unchecked((int)destination), byteLength);
        }

        public void DeleteTexture(int id)
        {
            bridge.DeleteWebGPUTexture(id);
        }

        public void Clear(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha)
        {
            bridge.ClearWebGPU(targetId, targetWidth, targetHeight, x, y, width, height, red, green, blue, alpha);
        }

        public void SubmitDraws(nint vertices, int vertexCount, nint commands, int commandCount)
        {
            bridge.SubmitWebGPUDraws(unchecked((int)vertices), vertexCount, unchecked((int)commands), commandCount);
        }

        public int CreateRenderEffectProgram(string vertexShaderSource, string vertexEntryPoint, string fragmentShaderSource, string fragmentEntryPoint)
        {
            return bridge.CreateWebGPURenderEffectProgram(vertexShaderSource, vertexEntryPoint, fragmentShaderSource, fragmentEntryPoint);
        }

        public void DeleteRenderEffectProgram(int programId)
        {
            bridge.DeleteWebGPURenderEffectProgram(programId);
        }

        public void Flush()
        {
            bridge.FlushWebGPU();
        }

        public int GetComputeLimit(WebGPUComputeLimit limit) => bridge.GetWebGPUComputeLimit((int)limit);
        public bool AllocateStorageTexture(int id, int width, int height) => bridge.AllocateWebGPUStorageTexture(id, width, height);
        public int CreateComputeBuffer(int byteLength, bool uniform) => bridge.CreateWebGPUComputeBuffer(byteLength, uniform);
        public void WriteComputeBuffer(int id, nint pointer, int byteLength) => bridge.WriteWebGPUComputeBuffer(id, (int)pointer, byteLength);
        public Task<bool> ReadComputeBufferAsync(int id, nint pointer, int byteLength)
            => bridge.ReadWebGPUComputeBufferAsync(id, (int)pointer, byteLength);
        public int CreateComputePipeline(string source, string entryPoint, nint parameters, int count)
            => bridge.CreateWebGPUComputePipeline(source, entryPoint, (int)parameters, count);
        public int CreateComputeBindings(int pipeline, nint resources, int count) => bridge.CreateWebGPUComputeBindings(pipeline, (int)resources, count);
        public void DispatchCompute(int pipeline, int bindings, int x, int y, int z) => bridge.DispatchWebGPUCompute(pipeline, bindings, x, y, z);
        public void DeleteComputeObject(int kind, int id) => bridge.DeleteWebGPUComputeObject(kind, id);

        public void SetPreferredWindowSize(int width, int height)
        {
        }

        public void SetCursor(string cursor)
        {
            bridge.SetWebGLCursor(cursor);
        }

        public bool CanToggleFullScreen => bridge.CanToggleFullScreen();

        public void SetFullScreen(bool fullScreen)
        {
            bridge.SetWebGLFullScreen(fullScreen);
        }
    }
}
