using System.IO.Compression;
using System.Text;

public static class CompressionCases
{
    private enum Format { GZip, ZLib, Deflate }

    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(RoundTrip): RoundTrip(); break;
            case nameof(Text): Text(); break;
            case nameof(Expansion): Expansion(); break;
            case nameof(ZLib): ZLib(); break;
            case nameof(Deflate): Deflate(); break;
            case nameof(WireFormats): WireFormats(); break;
            case nameof(CompressionOptions): CompressionOptions(); break;
            case nameof(ZLibExpansion): ZLibExpansion(); break;
            case nameof(DeflateExpansion): DeflateExpansion(); break;
            default: throw new ArgumentException("Unknown compression case.");
        }
    }

    public static void RoundTrip() => CheckRoundTrip(Format.GZip);
    public static void Text() => CheckText(Format.GZip);
    public static void ZLib() { CheckRoundTrip(Format.ZLib); CheckText(Format.ZLib); }
    public static void Deflate() { CheckRoundTrip(Format.Deflate); CheckText(Format.Deflate); }

    private static Stream WriteStream(Format format, Stream payload) => format switch
    {
        Format.GZip => new GZipStream(payload, CompressionLevel.Optimal, leaveOpen: true),
        Format.ZLib => new ZLibStream(payload, CompressionLevel.Optimal, leaveOpen: true),
        _ => new DeflateStream(payload, CompressionLevel.Optimal, leaveOpen: true)
    };

    private static Stream Open(Format format, Stream payload, CompressionMode mode, bool leaveOpen) => format switch
    {
        Format.GZip => new GZipStream(payload, mode, leaveOpen),
        Format.ZLib => new ZLibStream(payload, mode, leaveOpen),
        _ => new DeflateStream(payload, mode, leaveOpen)
    };

    private static Stream BaseStream(Stream stream) => stream switch
    {
        GZipStream gzip => gzip.BaseStream,
        ZLibStream zlib => zlib.BaseStream,
        DeflateStream deflate => deflate.BaseStream,
        _ => throw new ArgumentException("Expected a compression stream.")
    };

    private static void CheckRoundTrip(Format format)
    {
        using var payload = new MemoryStream();
        var writer = WriteStream(format, payload);
        if (!ReferenceEquals(BaseStream(writer), payload) || writer.CanSeek || writer.CanRead || !writer.CanWrite ||
            (writer is GZipStream) != (format == Format.GZip) || (writer is ZLibStream) != (format == Format.ZLib) ||
            (writer is DeflateStream) != (format == Format.Deflate))
            throw new Exception("Incorrect compression stream shape.");
        writer.WriteByte(1);
        writer.Write(new byte[] { 2, 3, 4 }, 1, 2);
        Span<byte> fromStack = stackalloc byte[] { 5, 6 };
        writer.Write(fromStack);
        using (var suffix = new MemoryStream(new byte[] { 7, 8 })) suffix.CopyTo(writer);
        writer.Flush();
        ((IDisposable)writer).Dispose();
        if (!payload.CanRead || writer.CanWrite) throw new Exception("Unexpected disposal with leaveOpen.");

        payload.Position = 0;
        Stream reader = Open(format, payload, CompressionMode.Decompress, leaveOpen: false);
        if (!reader.CanRead || reader.CanWrite || reader.CanSeek) throw new Exception("Incorrect decompression stream shape.");
        Console.WriteLine(reader.ReadByte());
        var bytes = new byte[3];
        Console.WriteLine(reader.Read(bytes, 1, 1));
        Console.WriteLine((int)bytes[1]);
        Span<byte> intoStack = stackalloc byte[1];
        Console.WriteLine(reader.Read(intoStack));
        Console.WriteLine((int)intoStack[0]);
        using var remainder = new MemoryStream();
        reader.CopyTo(remainder, 2);
        foreach (byte item in remainder.ToArray()) Console.WriteLine((int)item);
        reader.Close();
        if (payload.CanRead || reader.CanRead) throw new Exception("Default disposal did not close the underlying stream.");
    }

    private static void CheckText(Format format)
    {
        using var payload = new MemoryStream();
        using (var compressed = Open(format, payload, CompressionMode.Compress, leaveOpen: true))
        using (var writer = new StreamWriter(compressed, Encoding.UTF8))
        {
            writer.Write("first\nsecond");
        }

        payload.Position = 0;
        using var compressedInput = Open(format, payload, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new StreamReader(compressedInput, Encoding.UTF8);
        if (!ReferenceEquals(reader.BaseStream, compressedInput)) throw new Exception("StreamReader lost its stream identity.");
        Console.WriteLine(reader.ReadLine());
        Console.WriteLine(reader.ReadToEnd());
    }

    public static void WireFormats()
    {
        // One stored DEFLATE block containing "Hello". The zlib wrapper adds CMF/FLG and Adler-32.
        byte[] raw = [1, 5, 0, 250, 255, 72, 101, 108, 108, 111];
        byte[] wrapped = [0x78, 1, 1, 5, 0, 250, 255, 72, 101, 108, 108, 111, 0x05, 0x8C, 0x01, 0xF5];
        using var deflate = new DeflateStream(new MemoryStream(raw), CompressionMode.Decompress);
        using var zlib = new ZLibStream(new MemoryStream(wrapped), CompressionMode.Decompress);
        Console.WriteLine(new StreamReader(deflate).ReadToEnd());
        Console.WriteLine(new StreamReader(zlib).ReadToEnd());

        byte[] message = Encoding.ASCII.GetBytes("Hello");
        using var rawOutput = new MemoryStream();
        using var wrappedOutput = new MemoryStream();
        using (var writer = new DeflateStream(rawOutput, CompressionLevel.NoCompression))
            writer.Write(message, 0, message.Length);
        using (var writer = new ZLibStream(wrappedOutput, CompressionLevel.NoCompression))
            writer.Write(message, 0, message.Length);
        Console.WriteLine(Convert.ToHexString(rawOutput.ToArray()));
        Console.WriteLine(Convert.ToHexString(wrappedOutput.ToArray()));

        wrapped[^1] ^= 1;
        using var damaged = new ZLibStream(new MemoryStream(wrapped), CompressionMode.Decompress);
        try { damaged.CopyTo(new MemoryStream()); }
        catch (InvalidDataException) { Console.WriteLine("checksum rejected"); return; }
        throw new Exception("An invalid zlib checksum was accepted.");
    }

    public static void CompressionOptions()
    {
        var options = new ZLibCompressionOptions();
        Console.WriteLine(options.CompressionLevel);
        Console.WriteLine((int)options.CompressionStrategy);
        options.CompressionLevel = 2;
        options.CompressionStrategy = ZLibCompressionStrategy.HuffmanOnly;
        Console.WriteLine(options.CompressionLevel);
        Console.WriteLine((int)options.CompressionStrategy);
        foreach (var format in new[] { Format.ZLib, Format.Deflate, Format.GZip })
        {
            using var payload = new MemoryStream();
            using (Stream compressed = format switch
            {
                Format.ZLib => new ZLibStream(payload, options, leaveOpen: true),
                Format.Deflate => new DeflateStream(payload, options, leaveOpen: true),
                _ => new GZipStream(payload, options, leaveOpen: true)
            }) compressed.WriteByte(75);
            payload.Position = 0;
            using var reader = Open(format, payload, CompressionMode.Decompress, leaveOpen: true);
            Console.WriteLine(reader.ReadByte());
        }
        try { options.CompressionLevel = 42; }
        catch (ArgumentOutOfRangeException error) { Console.WriteLine(error.ParamName); }
        try { _ = new ZLibStream(new MemoryStream(), (ZLibCompressionOptions)null!, true); }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
    }

    public static void Expansion() => CheckExpansion(Format.GZip);
    public static void ZLibExpansion() => CheckExpansion(Format.ZLib);
    public static void DeflateExpansion() => CheckExpansion(Format.Deflate);

    private static void CheckExpansion(Format format)
    {
        using var payload = new MemoryStream();
        byte[] chunk = new byte[131072];
        using (var writer = Open(format, payload, CompressionMode.Compress, leaveOpen: true))
        {
            for (int i = 0; i < 9; i++) writer.Write(chunk, 0, chunk.Length);
        }
        payload.Position = 0;
        using var compressedInput = Open(format, payload, CompressionMode.Decompress, leaveOpen: true);
        using var reader = new StreamReader(compressedInput);
        Console.WriteLine(reader.ReadToEnd().Length);
    }
}
