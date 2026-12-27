using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

try
{
    WriteArchive(args);
    return 0;
}
catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or RegexMatchTimeoutException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine($"Bilibili Toy packaging failed. {ex.Message}");
    return 1;
}

static void WriteArchive(string[] args)
{
    // Package the exact MSBuild publication inventory, never a recursive copy of the user's output directory.
    if (args is not [var source, var inventory, var destination])
        throw new ArgumentException("Usage: WindEngine.Toy.Pack <site> <files.txt> <output.zip>");

    const int limit = 50_000_000;
    const int entryLimit = 1024 * 1024;
    const int maxFiles = 2000;
    var root = Path.GetFullPath(source);
    var output = Path.GetFullPath(destination);
    var allowed = new HashSet<string>(("""
        html htm css js json wasm webmanifest txt data md csv tsv xml lrc ini pdf png jpg jpeg gif svg webp avif ico
        woff2 woff ttf eot otf mp3 wav ogg m4a mp4 webm mov atlas ani part nani unityweb pck sog bin dat glb hdr
        cconb skel dbbin resj resjson csf mix hva vxl
        """).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
    var inputs = new SortedDictionary<string, string>(StringComparer.Ordinal);
    var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    const string descriptor = "wind/wind-runtime-info.js";
    string? modulePath = null;
    byte[]? wasm = null;
    string? runtimeInfo = null;
    var compact = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    var blocks = new SortedDictionary<string, int[]>(StringComparer.Ordinal);
    long total = 0;
    foreach (var file in File.ReadLines(inventory).Where(line => line.Length != 0))
    {
        var relative = file.Replace('\\', '/');
        if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Any(char.IsControl) ||
            relative.Split('/').Any(part => part is "" or "." or ".." || part.StartsWith('.')))
            throw new InvalidDataException($"Expected a relative Toy filename: {file}");
        var path = Path.Combine(root, relative);
        if (!File.Exists(path)) throw new FileNotFoundException($"Missing site file: {relative}");
        if (string.Equals(path, output, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The output ZIP cannot be an input.");
        long size = new FileInfo(path).Length;
        if (size >= limit)
            throw new InvalidDataException($"File exceeds the Toy size limit: {relative}");
        var name = relative;
        if (relative.StartsWith("wind/wind-assets/", StringComparison.Ordinal) &&
            Path.GetExtension(relative) is ".catalog" or ".bundle" or ".list")
        {
            name = Path.ChangeExtension(relative, ".bin");
            if (size >= 65536 && relative.EndsWith(".bundle", StringComparison.Ordinal) &&
                Path.GetFileNameWithoutExtension(relative) is { Length: 64 } hash && hash.All(char.IsAsciiHexDigit))
            {
                var (payload, copies) = BundleBlocks.Compact(File.ReadAllBytes(path));
                if (copies.Length > 0)
                {
                    name = Path.ChangeExtension(relative, ".blocks.bin");
                    compact.Add(name, payload);
                    blocks.Add(hash, copies);
                }
            }
        }
        else if (relative.EndsWith(".mjs", StringComparison.Ordinal))
            name = Path.ChangeExtension(relative, ".js");
        else if (Path.GetFileName(relative) is "LICENSE" or "NOTICE")
            name += ".txt";
        else if (relative.StartsWith("runtime/wasm/", StringComparison.Ordinal) && relative.EndsWith(".wasm", StringComparison.Ordinal))
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = new byte[8];
            stream.ReadExactly(header);
            if (!header.SequenceEqual("\0asm\x01\0\0\0"u8))
                throw new InvalidDataException($"Invalid WASM module: {relative}");
            stream.Position = 0;
            if (modulePath != null) throw new InvalidDataException("Expected only one WASM module.");
            // ZIP compression is lost when Toy serves the extracted site. Compress the network payload too.
            using var buffer = new MemoryStream();
            using (var compressor = new GZipStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
                stream.CopyTo(compressor);
            wasm = buffer.ToArray();
            var digest = Convert.ToHexStringLower(SHA256.HashData(wasm));
            name = modulePath = $"runtime/wasm/{digest[..16]}.wasm.bin";
            runtimeInfo = $"export const toyRuntime = {{ path: '../{name}', hash: '{digest}', bytes: {wasm.Length}, size: {stream.Length} }};\n";
        }
        if (!allowed.Contains(Path.GetExtension(name).TrimStart('.')))
            throw new InvalidDataException($"Unsupported Toy file: {relative}");
        if (!names.Add(name))
            throw new InvalidDataException($"Duplicate Toy path after file conversion: {name}");
        inputs.Add(name, path);
    }
    if (Environment.GetEnvironmentVariable("WIND_TOY_ESBUILD") is { Length: > 0 } esbuild)
        ModuleBundler.Bundle(esbuild, root, inputs, compact);

    if (!inputs.ContainsKey(descriptor)) throw new InvalidDataException("Missing Toy runtime descriptor.");
    if (!inputs.ContainsKey("index.html") || wasm == null || runtimeInfo == null || inputs.Count > maxFiles)
        throw new InvalidDataException($"Expected index.html, one WASM module and at most {maxFiles} files.");

    var manifest = Encoding.UTF8.GetBytes(runtimeInfo + "export const toyBundles = " +
        System.Text.Json.JsonSerializer.Serialize(blocks) + ";\n");
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    var pending = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
    try
    {
        using (var archive = ZipFile.Open(pending, ZipArchiveMode.Create))
        {
            foreach (var (name, path) in inputs)
            {
                var data = name == modulePath ? wasm : name == descriptor ? manifest :
                    compact.TryGetValue(name, out var literals) ? literals : File.ReadAllBytes(path);
                if (Path.GetExtension(name) is ".html" or ".htm" or ".js")
                {
                    // Convert module URLs only, including Bootsharp's relative imports, worklets and manifest.
                    var text = Encoding.UTF8.GetString(data);
                    if (name.EndsWith(".html", StringComparison.Ordinal) || name.EndsWith(".htm", StringComparison.Ordinal))
                    {
                        // A script src, unlike an import specifier, may omit the leading "./".
                        text = Regex.Replace(text, """(\b(?:src|href)\s*=\s*["'])(?!/)([^:"'?#\r\n]+?)\.mjs(?=[?#"'])""",
                            "$1$2.js", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2));
                    }
                    text = Regex.Replace(text, """(?<=['"\x60])((?:\.\.?/)[^'"\x60\r\n]*?)\.mjs(?=[?#'"\x60])""",
                        "$1.js", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
                    data = Encoding.UTF8.GetBytes(text);
                }
                if (name == "index.html" && data.Length > entryLimit)
                    throw new InvalidDataException($"index.html must not exceed {entryLimit} bytes.");
                total += data.Length;
                if (total >= limit) throw new InvalidDataException($"Toy content must be under {limit} bytes before compression.");
                var entry = archive.CreateEntry(name, name == modulePath ? CompressionLevel.NoCompression : CompressionLevel.SmallestSize);
                entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var writer = entry.Open();
                writer.Write(data);
            }
        }
        long packed = new FileInfo(pending).Length;
        if (packed >= limit) throw new InvalidDataException($"Toy ZIP must be smaller than {limit} bytes.");
        using (var verify = ZipFile.OpenRead(pending))
        {
            if (verify.Entries.Count != inputs.Count || verify.Entries.Sum(e => e.Length) != total)
                throw new InvalidDataException("Toy archive verification failed.");
        }
        File.Move(pending, output, overwrite: true);
        Console.WriteLine($"Bilibili Toy: {output} ({inputs.Count} files, {packed:N0} bytes ZIP, {total:N0} bytes unpacked).");
    }
    finally
    {
        File.Delete(pending);
    }
}
