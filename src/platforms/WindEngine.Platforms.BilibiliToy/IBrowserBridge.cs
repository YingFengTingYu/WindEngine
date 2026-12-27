namespace WindEngine.Platforms.BilibiliToy
{
    public interface IBrowserBridge
    {
        int CreateStaticMesh(bool gpu, int vertices, int vertexCount, int indices, int indexCount);
        int CreateDynamicMesh(bool gpu, int vertices, int vertexCount, int indices, int indexCount);
        int GetMaxSkinJoints(bool gpu);
        int GetMaxMeshInstances(bool gpu);
        int GetWebGPUMaxTextureSize();
        int GetWebGPUMaxColorTargets();
        void DrawMeshInstances(bool gpu, int id, int target, int width, int height, int texture, int constants, int transforms, int count);
        int CreateSkinnedMesh(bool gpu, int vertices, int vertexCount, int indices, int indexCount, int weights, int jointCount);
        void DrawSkinnedMesh(bool gpu, int id, int target, int width, int height, int texture, int constants, int palette, int jointCount);
        void UpdateMeshVertices(bool gpu, int id, int vertices, int vertexCount);
        void DeleteStaticMesh(bool gpu, int id);
        void ClearMeshDepth(bool gpu, int target, int width, int height, float depth);
        void DrawStaticMesh(bool gpu, int id, int target, int width, int height, int texture, int constants);
        bool IsSpeechSupported();
        int GetSpeechState();
        string GetSpeechVoicesJson();
        void SpeakText(string text, string language, string voiceId, int volume, int rate, bool interrupt);
        void StopSpeech();
        void PublishAccessibility(string tree);
        double GetAssetLength(string path);
        void ReadAsset(string path, double offset, int destination, int count);
        void RequestLoopPump();
        void BeginInteraction(int id, string kind, string text, string details, byte[] data);
        void SetClipboardText(string text);
        int QueueAudioPcm(byte[] data, int frameCount);
        void FlushAudio();
        double GetPcmOutputTime(int id, float volume);
        void SchedulePcm(int id, double seconds, byte[] data, int frames);
        void StopPcmOutput(int id);
        bool SupportsNotifications();
        Task<int> RequestNotifications();
        bool ReplaceNotifications(string items);
        Task<int> OpenMicrophone();
        int ReadMicrophone(int pointer, int samples);
        void CloseMicrophone();
        bool SetGamepadMotors(int deviceId, int milliseconds, float low, float high);
        int GetGamepadControls(int deviceId);
        bool AllocateTexture(int id, int width, int height);
        bool SupportsWebGPUAssetTexture(string encoding);
        bool UploadWebGPUAssetMip(int id,string encoding,int level,int levels,int width,int height,int pointer,int length);
        int GetWebGLMaxTextureSize();
        int GetWebGLApiVersion();
        int GetWebGLMaxColorTargets();
        bool SupportsWebGLAssetTexture(string encoding);
        bool UploadWebGLAssetMip(int id, string encoding, int level, int levels, int width, int height, int pointer, int length);
        bool UploadTextureFromWasm(int id, int width, int height, uint format, int pointer, int byteLength, int x, int y, int uploadWidth, int uploadHeight);
        bool ReadTextureFromWasm(int id, int width, int height, int pointer, int byteLength);
        void DeleteTexture(int id);
        void ClearWebGL(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha);
        void SubmitWebGLDraws(int vertexPointer, int vertexCount, int commandPointer, int commandCount);
        int CreateWebGLRenderEffectProgram(string vertexShaderSource, string fragmentShaderSource, string parameterLayout);
        void DeleteWebGLRenderEffectProgram(int programId);
        void FlushWebGL();
        void SetWebGLCursor(string cursor);
        bool CanToggleFullScreen();
        void SetWebGLFullScreen(bool fullScreen);
        bool IsWebGPUTextureFormatSupported(uint format);
        bool AllocateWebGPUTexture(int id, int width, int height);
        bool UploadWebGPUTextureFromWasm(int id, int width, int height, uint format, int pointer, int byteLength, int x, int y, int uploadWidth, int uploadHeight);
        Task<bool> ReadWebGPUTextureAsync(int id, int width, int height, int pointer, int byteLength);
        bool ReadWebGPUTextureFromWasm(int id, int width, int height, int pointer, int byteLength);
        void DeleteWebGPUTexture(int id);
        void ClearWebGPU(int targetId, int targetWidth, int targetHeight, int x, int y, int width, int height, float red, float green, float blue, float alpha);
        void SubmitWebGPUDraws(int vertexPointer, int vertexCount, int commandPointer, int commandCount);
        int CreateWebGPURenderEffectProgram(string vertexShaderSource, string vertexEntryPoint, string fragmentShaderSource, string fragmentEntryPoint);
        void DeleteWebGPURenderEffectProgram(int programId);
        int GetWebGPUComputeLimit(int limit);
        bool AllocateWebGPUStorageTexture(int id, int width, int height);
        int CreateWebGPUComputeBuffer(int byteLength, bool uniform);
        void WriteWebGPUComputeBuffer(int id, int pointer, int byteLength);
        Task<bool> ReadWebGPUComputeBufferAsync(int id, int destination, int byteLength);
        int CreateWebGPUComputePipeline(string source, string entryPoint, int parameters, int count);
        int CreateWebGPUComputeBindings(int pipeline, int resources, int count);
        void DispatchWebGPUCompute(int pipeline, int bindings, int x, int y, int z);
        void DeleteWebGPUComputeObject(int kind, int id);
        void FlushWebGPU();
        void SetTextInputEnabled(bool enabled, string text, int anchor, int caret, int maxLength, int x, int y, int width, int height, bool multiline,
            bool secure, string inputMode, string enterKeyHint, int autoCorrect, int autoCapitalize, int suggestions,
            bool submitOnEnter);
        string GetCacheDirectory();
        void RestoreCacheFolder(string name, int id);
#nullable enable annotations
        string? ReadSetting(string key);
#nullable restore annotations
        void WriteSetting(string key, string value);
    }
}
