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

namespace WindEngine.Build.Codecs;

internal static class TextureEncoders
{
    private enum Backend { AstcEnc, BCnEncoder, DirectXTex, PVRTexLib, BasisUniversal, Managed }

    private static readonly ConcurrentDictionary<Backend, byte> unavailable = new();
    private static readonly ConcurrentDictionary<(string Encoding, Backend Backend), byte> reported = new();
    private static readonly ConcurrentDictionary<(string Encoding, Backend Backend), byte> declined = new();

    internal static byte[] Encode<TPixel>(string encoding, TextureFormat format, BitmapView<TPixel> source)
        where TPixel : unmanaged, IPixel<TPixel>
    {
        ReadOnlySpan<Backend> candidates = Candidates(encoding);
        foreach (var backend in candidates)
        {
            if (unavailable.ContainsKey(backend)) continue;
            try
            {
                var encoded = Encode(Create(backend, format), source);
                ReportSelection(encoding, backend);
                return encoded;
            }
            catch (Exception error) when (error.GetBaseException() is
                DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or PlatformNotSupportedException)
            {
                if (unavailable.TryAdd(backend, 0))
                    Console.Error.WriteLine($"Texture encoder {backend} is unavailable: {FirstLine(error.GetBaseException().Message)}");
            }
            catch (Exception error) when (CannotEncode(backend, error))
            {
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
