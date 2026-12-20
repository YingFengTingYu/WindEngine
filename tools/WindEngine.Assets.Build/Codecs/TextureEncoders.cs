using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using BCnEncoder.Encoder;
using PVRTexLib;
using TextureCompressor.Bitmaps;
using TextureCompressor.Codecs;
using TextureCompressor.Codecs.AstcEnc;
using TextureCompressor.Codecs.BasisUniversal;
using TextureCompressor.Codecs.BCnEncoder;
using TextureCompressor.Codecs.DirectXTex;
using TextureCompressor.Codecs.PVRTexLib;
using TextureCompressor.Colors;
using TextureCompressor.Formats;
using TextureCompressor.Registry;
using WindEngine.Textures.Formats;

namespace WindEngine.Build.Codecs;

internal static class TextureEncoders
{
    internal static bool IsHdr(string encoding) => encoding is "bc6h-ufloat" or "bc6h-sfloat" || TextureFormatInfo.TryAstc(encoding, out _, out bool hdr) && hdr;

    internal static TextureFormat GetFormat(string encoding)
    {
        if (TextureFormatInfo.TryAstc(encoding, out _, out bool hdr))
        {
            var footprint = TextureFormatInfo.Get(encoding);
            return TextureFormatCatalog.Get($"RGBA_ASTC_{footprint.BlockWidth}X{footprint.BlockHeight}_{(hdr ? "FLOAT" : "UNORM")}");
        }
        string name = encoding switch
        {
            "rgba8888" => "RGBA8_UNORM",
            "rgba4444" => "RGBA4_UNORM",
            "rgba5551" => "RGB5_A1_UNORM",
            "rgb565" => "RGB565_UNORM",
            "bc1" => "BC1_RGBA_UNORM",
            "bc2" => "BC2_RGBA_UNORM",
            "bc3" => "BC3_RGBA_UNORM",
            "bc6h-ufloat" => "BC6H_UFLOAT",
            "bc6h-sfloat" => "BC6H_SFLOAT",
            "bc7" => "BC7_UNORM",
            "etc1" => "RGB_ETC1_UNORM",
            "etc2-rgb" => "RGB_ETC2_UNORM",
            "etc2-rgba1" => "RGB_A1_ETC2_UNORM",
            "etc2-rgba" => "RGBA_ETC2_EAC_UNORM",
            "atc-rgb" => "ATC_RGB_UNORM",
            "atc-rgba-explicit" => "ATC_RGBA_EXPLICIT_ALPHA_UNORM",
            "atc-rgba-interpolated" => "ATC_RGBA_INTERPOLATED_ALPHA_UNORM",
            "pvrtc1-2-rgb" => "RGB_PVRTC1_2BPP_UNORM",
            "pvrtc1-2-rgba" => "RGBA_PVRTC1_2BPP_UNORM",
            "pvrtc1-4-rgb" => "RGB_PVRTC1_4BPP_UNORM",
            "pvrtc1-4" => "RGBA_PVRTC1_4BPP_UNORM",
            "pvrtc2-2" => "RGBA_PVRTC2_2BPP_UNORM",
            "pvrtc2-4" => "RGBA_PVRTC2_4BPP_UNORM",
            "uastc" => "RGBA_BASIS_UASTC_LDR_4X4_UNORM",
            "etc1s" => "RGBA_BASIS_ETC1S_UNORM",
            "bc4" => "BC4_UNORM",
            "bc5" => "BC5_UNORM",
            "eac-r11" => "R11_EAC_UNORM",
            "eac-rg11" => "RG11_EAC_UNORM",
            "fxt1-rgb" => "RGB_FXT1_UNORM",
            _ => throw new NotSupportedException($"Unknown build texture format '{encoding}'.")
        };
        return TextureFormatCatalog.Get(name);
    }

    private enum Backend { AstcEnc, BCnEncoder, DirectXTex, PVRTexLib, BasisUniversal, Managed }

    // A retry may choose a different implementation. Never publish fallback bytes
    // under the preferred encoder's cache key.
    [ThreadStatic] private static int fallbacks;
    internal static int FallbackCount => fallbacks;
    internal static string PreferredEncoder(string encoding)
    {
        if (encoding is "etc1s" or "uastc") return "BasisUniversal";
        var candidates = Candidates(encoding);
        return candidates.IsEmpty ? "Managed" : candidates[0].ToString();
    }

    private static readonly ConcurrentDictionary<Backend, byte> unavailable = new();
    private static readonly ConcurrentDictionary<(string Encoding, Backend Backend), byte> reported = new();
    private static readonly ConcurrentDictionary<(string Encoding, Backend Backend), byte> declined = new();

    internal static byte[] Encode<TPixel>(string encoding, TextureFormat format, BitmapView<TPixel> source)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        ReadOnlySpan<Backend> candidates = Candidates(encoding);
        foreach (var backend in candidates)
        {
            if (unavailable.ContainsKey(backend))
            {
                fallbacks++;
                continue;
            }
            try
            {
                var encoded = Encode(Create(backend, format), source);
                ReportSelection(encoding, backend);
                return encoded;
            }
            catch (Exception error) when (error.GetBaseException() is
                DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or PlatformNotSupportedException)
            {
                fallbacks++;
                if (unavailable.TryAdd(backend, 0))
                    Console.Error.WriteLine($"Texture encoder {backend} is unavailable: {FirstLine(error.GetBaseException().Message)}");
            }
            catch (Exception error) when (CannotEncode(backend, error))
            {
                fallbacks++;
                if (declined.TryAdd((encoding, backend), 0))
                    Console.Error.WriteLine($"Texture encoder {backend} declined '{encoding}': {FirstLine(error.Message)}");
            }
        }

        var fallback = Encode(TextureCoderManager.Global.GetCoder(format), source);
        if (format.IsCompressed) ReportSelection(encoding, Backend.Managed);
        return fallback;
    }

    private static ReadOnlySpan<Backend> Candidates(string encoding) => encoding switch
    {
        "bc1" or "bc2" or "bc3" or "bc7" => [Backend.BCnEncoder],
        "bc6h-ufloat" or "bc6h-sfloat" => [Backend.DirectXTex, Backend.BCnEncoder],
        "etc1" or "etc2-rgb" or "etc2-rgba1" or "etc2-rgba" => [Backend.PVRTexLib],
        "atc-rgb" or "atc-rgba-interpolated" => [Backend.BasisUniversal],
        _ when encoding.StartsWith("astc", StringComparison.Ordinal) => [Backend.AstcEnc],
        _ when encoding.StartsWith("pvrtc", StringComparison.Ordinal) => [Backend.PVRTexLib],
        _ => [],
    };

    private static ITextureCoder Create(Backend backend, TextureFormat format)
    {
        return backend switch
        {
            // AstcEncoderCSharp 5.4.4 can select SVE on a NEON-only Linux CPU.
            Backend.AstcEnc when OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64 =>
                throw new PlatformNotSupportedException("The native binding cannot safely select an instruction set on Linux ARM64."),
            Backend.AstcEnc => new AstcEncTextureCoder(format),
            Backend.BCnEncoder => new BCnEncoderTextureCoder(format, new BCnEncoderCoderOptions
            {
                Quality = format == TextureFormats.Bc7UNorm ? CompressionQuality.BestQuality : CompressionQuality.Balanced,
            }),
            Backend.DirectXTex => new DirectXTexTextureCoder(format),
            Backend.PVRTexLib => new PVRTexLibTextureCoder(format, new PVRTexLibCompressorOptions
            {
                EtcQuality = PVRTexLibCompressorQuality.ETCSlow,
                Etc2InputIsPremultiplied = true,
                MaxThreads = 1,
            }),
            Backend.BasisUniversal => new BasisUniversalTextureCoder(format, new BasisUniversalCoderOptions { QualityLevel = 75 }),
            _ => throw new ArgumentOutOfRangeException(nameof(backend)),
        };
    }

    private static bool CannotEncode(Backend backend, Exception error) => error is NotSupportedException ||
        error is InvalidOperationException && backend switch
        {
            Backend.PVRTexLib => error.Message.StartsWith("PVRTexLib ", StringComparison.Ordinal),
            Backend.DirectXTex => error.Message.StartsWith("DirectXTex ", StringComparison.Ordinal),
            Backend.BasisUniversal => error.Message.StartsWith("BasisUniversal.NET ", StringComparison.Ordinal),
            _ => false,
        };

    private static byte[] Encode<TPixel>(ITextureCoder coder, BitmapView<TPixel> source)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        var encoded = GC.AllocateUninitializedArray<byte>(coder.GetEncodedByteCount(source.Width, source.Height));
        coder.Encode(source, encoded);
        return encoded;
    }

    private static void ReportSelection(string encoding, Backend backend)
    {
        if (reported.TryAdd((encoding, backend), 0))
            Console.WriteLine($"Texture encoder for '{encoding}': {(backend == Backend.Managed ? "managed TextureCompressor" : backend)}.");
    }

    private static string FirstLine(string message) => message.Split('\n', 2)[0].TrimEnd();
}
