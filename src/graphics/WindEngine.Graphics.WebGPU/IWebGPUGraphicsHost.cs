namespace WindEngine.Graphics.WebGPU
{
    public interface IWebGPUGraphicsHost
    {
        int CreateMesh(nint vertices, int vertexCount, nint indices, int indexCount) => throw new NotSupportedException();
        int CreateDynamicMesh(nint vertices, int vertexCount, nint indices, int indexCount) => throw new NotSupportedException();
        int GetMaxSkinJoints() => 0;
        int CreateSkinnedMesh(nint vertices, int vertexCount, nint indices, int indexCount, nint weights, int jointCount) => throw new NotSupportedException();
        int GetMaxTextureSize() => 4096;
        int GetMaxColorTargets() => 1;
        int GetMaxMeshInstances() => 1;
        void DrawMeshInstances(int id, int target, int width, int height, int texture, nint constants, nint transforms, int count) => throw new NotSupportedException();
        void DrawSkinnedMesh(int id, int target, int width, int height, int texture, nint constants, nint palette, int jointCount) => throw new NotSupportedException();
        void UpdateMeshVertices(int id, nint vertices, int vertexCount) => throw new NotSupportedException();
        void DeleteMesh(int id) => throw new NotSupportedException();
        void ClearMeshDepth(int target, int width, int height, float depth) => throw new NotSupportedException();
        void DrawMesh(int id, int target, int width, int height, int texture, nint constants) => throw new NotSupportedException();
        bool SupportsAssetTexture(string encoding) => false;
        bool UploadAssetMip(int id,string encoding,int level,int levels,int width,int height,nint data,int length) => false;
        bool IsTextureFormatSupported(uint format);
        bool AllocateTexture(int id, int width, int height);
        bool AllocateMultisampleTexture(int id, int width, int height) => false;
        bool UploadTexture(int id, int width, int height, uint format, nint data, int byteLength, int x, int y, int uploadWidth, int uploadHeight);
        bool ReadTexture(int id, int width, int height, nint destination, int byteLength);
        Task<bool> ReadTextureAsync(int id, int width, int height, nint destination, int length)
            => Task.FromResult(ReadTexture(id, width, height, destination, length));
        void DeleteTexture(int id);
        void Clear(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha);
        void SubmitDraws(nint vertices, int vertexCount, nint commands, int commandCount);
        int CreateRenderEffectProgram(string vertexShaderSource, string vertexEntryPoint, string fragmentShaderSource, string fragmentEntryPoint);
        void DeleteRenderEffectProgram(int programId);
        void Flush();
        void SetCursor(string cursor);
        bool CanToggleFullScreen => false;
        void SetFullScreen(bool fullScreen);
    }
}
