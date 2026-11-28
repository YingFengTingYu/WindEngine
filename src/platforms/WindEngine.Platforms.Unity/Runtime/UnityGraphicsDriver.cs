using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using WindEngine.Assets;
using U = UnityEngine;

namespace WindEngine.Platforms.Unity;

internal sealed class UnityGraphicsDriver : IGraphicsDriver, IAssetTextureDriver
{
    private readonly UnityRenderDevice device;
    private readonly Dictionary<string, TextureFormat> uploadFormats = new(StringComparer.Ordinal);
    public RenderTexture ScreenTarget { get; private set; }
    public UnityGraphicsDriver()
    {
        device = new UnityRenderDevice(this);
        Register("rgba8888", TextureFormat.RGBA32);
        Register("bgra8888", TextureFormat.BGRA32);
        Register("bc1", TextureFormat.DXT1);
        Register("bc3", TextureFormat.DXT5);
        Register("bc7", TextureFormat.BC7);
    }
    private void Register(string encoding, TextureFormat format)
    {
        // Capability queries touch Unity objects. The packing planner can run on a worker.
        if (SystemInfo.SupportsTextureFormat(format)) uploadFormats.Add(encoding, format);
    }
    public bool ConsumesUploadBeforeReturn => true;
    public bool NeedsAssetPixelSource(string encoding) => true;
    public bool SupportsAssetTexture(string encoding, IReadOnlyList<AssetMip> mips)
    {
        if (mips.Count == 0 || !uploadFormats.ContainsKey(encoding)) return false;
        return !encoding.StartsWith("bc", StringComparison.Ordinal) || (mips[0].Width % 4 == 0 && mips[0].Height % 4 == 0);
    }
    public unsafe DeviceImage CreateAssetTexture(string encoding, IReadOnlyList<AssetMip> mips, ReadOnlyMemory<byte> data)
    {
        if (!SupportsAssetTexture(encoding, mips)) throw new NotSupportedException(encoding);
        var first = mips[0];
        var texture = new Texture2D(first.Width, first.Height, uploadFormats[encoding], mips.Count, true) { wrapMode = TextureWrapMode.Clamp };
        try
        {
            bool blocks = encoding.StartsWith("bc", StringComparison.Ordinal);
            for (int level = 0; level < mips.Count; level++)
            {
                var mip = mips[level];
                int rows = blocks ? (mip.Height + 3) / 4 : mip.Height;
                int pitch = blocks ? ((mip.Width + 3) / 4) * (encoding == "bc1" ? 8 : 16) : mip.Width * 4;
                var src = data.Span.Slice(checked((int)mip.Offset), mip.Length);
                var raw = texture.GetPixelData<byte>(level);
                var dst = new Span<byte>(global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(raw), raw.Length);
                if (mip.RowPitch < pitch || dst.Length != checked(rows * pitch)) throw new InvalidDataException("Unity texture mip layout mismatch.");
                for (int row = 0; row < rows; row++)
                    src.Slice(row * mip.RowPitch, pitch).CopyTo(dst.Slice(row * pitch));
            }
            texture.Apply(false, true);
            return new UnityImage(this, texture, true, 0, 0, first.Width, first.Height);
        }
        catch { U.Object.Destroy(texture); throw; }
    }
    public RenderDevice RenderDevice => device;
    public object NativeSpriteBatch => null;
    public object NativeGraphicsDevice => device;
    public int BackBufferWidth => Math.Max(1, Screen.width);
    public int BackBufferHeight => Math.Max(1, Screen.height);
    public int DisplayWidth => Display.main.systemWidth;
    public int DisplayHeight => Display.main.systemHeight;
    public bool IsFullScreen => Screen.fullScreen;
    public int PreferredBackBufferWidth { get; private set; } = Screen.width;
    public int PreferredBackBufferHeight { get; private set; } = Screen.height;
    public int ViewportWidth => device.Target ? device.Target.width : BackBufferWidth;
    public int ViewportHeight => device.Target ? device.Target.height : BackBufferHeight;
    public bool SupportsRenderEffects => true;
    public void SetPreferredBackBufferSize(int width, int height) => (PreferredBackBufferWidth, PreferredBackBufferHeight) = (width, height);
    public void ApplyScreenChanges() => Screen.SetResolution(PreferredBackBufferWidth, PreferredBackBufferHeight, Screen.fullScreenMode);
    public void SetFullScreen(bool value) => Screen.fullScreen = value;
    public void ToggleFullScreen() => Screen.fullScreen = !Screen.fullScreen;
    public void SetHardwareModeSwitch(bool value) { }
    public void SetSupportedOrientations(RenderDisplayOrientation value) { }
    public void SetupPrimitiveMatrices() { }
    public void SetupPrimitiveMatrices(int width, int height) { }
    public void EndDrawImageTransformed(Graphics graphics, bool startSpriteBatch) => device.Flush();
    public void BeginFrame(int drawMode, RenderSortMode sortMode, RenderRasterizerMode rasterizerMode, Transform2D? transform)
    {
        if (!ScreenTarget || ScreenTarget.width != BackBufferWidth || ScreenTarget.height != BackBufferHeight)
        {
            U.Object.Destroy(ScreenTarget);
            ScreenTarget = MakeTarget(BackBufferWidth, BackBufferHeight);
        }
        device.SetCurrentContext(HRenderContext.Screen);
    }
    public void EndFrame() => device.Flush();
    private static RenderTexture MakeTarget(int width, int height)
    {
        var target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        target.wrapMode = TextureWrapMode.Clamp;
        if (!target.Create()) { U.Object.Destroy(target); throw new InvalidOperationException("Unity could not allocate the render target."); }
        return target;
    }
    public DeviceImage CreateImage(int width, int height) =>
        new UnityImage(this, new Texture2D(width, height, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp }, true, 0, 0, width, height);
    public DeviceImage CreateImage(ReadOnlySpan<ushort> pixels, int width, int height, PixelFormat format)
    {
        var rgba = AssetTextureUpload.ExpandPackedPixels(pixels, width, height, format);
        var result = CreateImage(width, height);
        try { SetImageData(result, null, rgba); return result; }
        catch { result.Dispose(); throw; }
    }
    public DeviceImage CreateRenderTarget(int width, int height) => new UnityImage(this, MakeTarget(width, height), true, 0, 0, width, height);
    public Image CreateImage(Image parent, int s, int t, int width, int height) => new Image(parent, s, t, width, height);
    public DeviceImage CreateImageFromNativeTexture(object nativeTexture, int s, int t, int width, int height) =>
        new UnityImage(this, (Texture)nativeTexture, false, s, t, width, height);
    public DeviceImage CreateImageFromNativeRenderTarget(object nativeRenderTarget)
    {
        var target = (RenderTexture)nativeRenderTarget;
        return new UnityImage(this, target, false, 0, 0, target.width, target.height);
    }
    public DeviceImage CreateImageCopy(Image image)
    {
        if (AssetImage.TryCopy(this, image, out var assetCopy)) return assetCopy;
        var texture = TextureOf(image);
        var result = CreateImage(texture.width, texture.height);
        try
        {
            var pixels = new int[checked(texture.width * texture.height)];
            GetImageData(image, pixels);
            SetImageData(result, pixels);
            return result;
        }
        catch { result.Dispose(); throw; }
    }
    public static Texture TextureOf(Image image) => ((UnityImage)image.GetRenderSource()).Texture;
    public void GetImageData(Image image, int[] data)
    {
        if (AssetImage.Read(this, image, data)) return;
        device.Flush();
        var source = TextureOf(image);
        if (source is Texture2D texture)
        {
            var pixels = texture.GetPixelData<int>(0);
            for (int i = 0; i < Math.Min(pixels.Length, data.Length); i++) data[i] = pixels[i];
            return;
        }
        var previous = RenderTexture.active;
        var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, true);
        try
        {
            RenderTexture.active = (RenderTexture)source;
            copy.ReadPixels(new U.Rect(0, 0, source.width, source.height), 0, 0, false);
            var pixels = copy.GetPixelData<int>(0);
            for (int i = 0; i < Math.Min(data.Length, pixels.Length); i++)
                data[i] = pixels[(source.height - 1 - i / source.width) * source.width + i % source.width];
        }
        finally { RenderTexture.active = previous; U.Object.Destroy(copy); }
    }
    public void SetImageData(Image image, int[] data) => SetImageData(image, null, data);
    public unsafe void SetImageData(Image image, Rect? destination, Array data)
    {
        if (AssetImage.Write(this, image, destination, data)) return;
        device.Flush();
        if (TextureOf(image) is not Texture2D texture) throw new NotSupportedException("Upload pixels to a Texture2D; draw to a render target.");
        var rect = destination ?? new Rect(0, 0, texture.width, texture.height);
        ReadOnlySpan<byte> bytes = data switch
        {
            byte[] raw => raw,
            int[] words => MemoryMarshal.AsBytes(words.AsSpan()),
            uint[] words => MemoryMarshal.AsBytes(words.AsSpan()),
            _ => throw new ArgumentException("Expected RGBA8 bytes or packed RGBA pixels.", nameof(data))
        };
        if (rect.X < 0 || rect.Y < 0 || rect.Width < 0 || rect.Height < 0 || rect.X > texture.width - rect.Width || rect.Y > texture.height - rect.Height
            || bytes.Length < checked(rect.Width * rect.Height * 4)) throw new ArgumentOutOfRangeException(nameof(destination));
        var native = texture.GetPixelData<byte>(0);
        var output = new Span<byte>(global::Unity.Collections.LowLevel.Unsafe.NativeArrayUnsafeUtility.GetUnsafePtr(native), native.Length);
        for (int y = 0; y < rect.Height; y++)
            bytes.Slice(y * rect.Width * 4, rect.Width * 4).CopyTo(output.Slice(((rect.Y + y) * texture.width + rect.X) * 4));
        texture.Apply(false, false);
    }
    private bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        device.Dispose();
        U.Object.Destroy(ScreenTarget);
        ScreenTarget = null;
    }
}

internal sealed class UnityImage : DeviceImage
{
    private readonly bool owned;
    public Texture Texture { get; private set; }
    public UnityImage(UnityGraphicsDriver driver, Texture texture, bool owned, int x, int y, int width, int height) : base(width, height)
    {
        Texture = texture; this.owned = owned; GraphicsDriver = driver;
        SetNativeData(texture, !owned);
        S = x; T = y; ActualWidth = texture.width; ActualHeight = texture.height;
        MaxS = Math.Min(x + width, ActualWidth); MaxT = Math.Min(y + height, ActualHeight);
    }
    public override int TextureWidth => ActualWidth;
    public override int TextureHeight => ActualHeight;
    public override bool IsDisposed => !Texture;
    public override void Dispose()
    {
        if (owned && Texture) U.Object.Destroy(Texture);
        Texture = null;
        base.Dispose();
    }
}
