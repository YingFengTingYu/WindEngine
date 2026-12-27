using WindEngine.Graphics.OpenGL.WebGL;
using WindEngine.Graphics.Rendering;
using WindEngine;

namespace WindEngine.Platforms.BilibiliToy
{
    internal sealed class BrowserWebGLHost : IWebGLGraphicsHost, IGraphicsBudgetSource
    {
        private readonly Func<int> getDeviceMemoryMiB;
        GraphicsBudgetEstimate IGraphicsBudgetSource.EstimateBudget(long trackedBytes)
            => GraphicsBudgetEstimate.FromSystemMemory((long)(getDeviceMemoryMiB?.Invoke() ?? 0) << 20);

        private readonly IBrowserBridge bridge;
        private readonly Func<bool, int, int, int, bool> allocateMultisampleTexture;
        public BrowserWebGLHost(IBrowserBridge bridge, Func<bool, int, int, int, bool> allocateMultisampleTexture, Func<int> getDeviceMemoryMiB)
        {
            this.getDeviceMemoryMiB = getDeviceMemoryMiB;
            this.bridge = bridge;
            this.allocateMultisampleTexture = allocateMultisampleTexture;
        }
        public int CreateMesh(nint vertices, int vertexCount, nint indices, int indexCount)
            => bridge.CreateStaticMesh(false, (int)vertices, vertexCount, (int)indices, indexCount);
        public void DeleteMesh(int id) => bridge.DeleteStaticMesh(false, id);
        public int GetMaxSkinJoints() => bridge.GetMaxSkinJoints(false);
        public int CreateSkinnedMesh(nint vertices, int vertexCount, nint indices, int indexCount, nint weights, int jointCount)
            => bridge.CreateSkinnedMesh(false, (int)vertices, vertexCount, (int)indices, indexCount, (int)weights, jointCount);
        public int GetMaxMeshInstances() => bridge.GetMaxMeshInstances(false);
        public void DrawMeshInstances(int id, int target, int width, int height, int texture, nint constants, nint transforms, int count)
            => bridge.DrawMeshInstances(false, id, target, width, height, texture, (int)constants, (int)transforms, count);
        public void DrawSkinnedMesh(int id, int target, int width, int height, int texture, nint constants, nint palette, int jointCount)
            => bridge.DrawSkinnedMesh(false, id, target, width, height, texture, (int)constants, (int)palette, jointCount);
        public int CreateDynamicMesh(nint vertices, int vertexCount, nint indices, int indexCount)
            => bridge.CreateDynamicMesh(false, (int)vertices, vertexCount, (int)indices, indexCount);
        public void UpdateMeshVertices(int id, nint vertices, int vertexCount)
            => bridge.UpdateMeshVertices(false, id, (int)vertices, vertexCount);
        public void ClearMeshDepth(int target, int width, int height, float depth)
            => bridge.ClearMeshDepth(false, target, width, height, depth);
        public void DrawMesh(int id, int target, int width, int height, int texture, nint constants)
            => bridge.DrawStaticMesh(false, id, target, width, height, texture, (int)constants);
        public bool AllocateTexture(int id, int width, int height)
        {
            return bridge.AllocateTexture(id, width, height);
        }

        public bool AllocateMultisampleTexture(int id, int width, int height) =>
            this.allocateMultisampleTexture?.Invoke(false, id, width, height) ?? false;

        public int GetMaxTextureSize() => bridge.GetWebGLMaxTextureSize();
        public int GetApiVersion() => bridge.GetWebGLApiVersion();
        public int GetMaxColorTargets() => bridge.GetWebGLMaxColorTargets();
        public bool SupportsAssetTexture(string encoding) => bridge.SupportsWebGLAssetTexture(encoding);
        public bool UploadAssetMip(int id,string encoding,int level,int levels,int width,int height,nint data,int length) =>
            bridge.UploadWebGLAssetMip(id,encoding,level,levels,width,height,unchecked((int)data),length);
        public bool UploadTexture(int id, int width, int height, uint format, nint data, int byteLength, int x, int y, int uploadWidth, int uploadHeight)
        {
            return bridge.UploadTextureFromWasm(id, width, height, format, unchecked((int)data), byteLength, x, y, uploadWidth, uploadHeight);
        }

        public bool ReadTexture(int id, int width, int height, nint destination, int byteLength)
        {
            return bridge.ReadTextureFromWasm(id, width, height, unchecked((int)destination), byteLength);
        }

        public void DeleteTexture(int id)
        {
            bridge.DeleteTexture(id);
        }

        public void Clear(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha)
        {
            bridge.ClearWebGL(targetId, targetWidth, targetHeight, x, y, width, height, red, green, blue, alpha);
        }

        public void SubmitDraws(nint vertices, int vertexCount, nint commands, int commandCount)
        {
            bridge.SubmitWebGLDraws(unchecked((int)vertices), vertexCount, unchecked((int)commands), commandCount);
        }

        public int CreateRenderEffectProgram(string vertexShaderSource, string fragmentShaderSource, string parameterLayout)
        {
            return bridge.CreateWebGLRenderEffectProgram(vertexShaderSource, fragmentShaderSource, parameterLayout);
        }

        public void DeleteRenderEffectProgram(int programId)
        {
            bridge.DeleteWebGLRenderEffectProgram(programId);
        }

        public void Flush()
        {
            bridge.FlushWebGL();
        }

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
