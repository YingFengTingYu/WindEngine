using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using WindEngine.Build;
using WindEngine.Build.Shaders;

var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
var descriptor = Path.Combine(directory, "Sprite.windfx.json");
var bytes = RenderEffectCompiler.CompileFile(descriptor);
var bad = Path.Combine(directory, Guid.NewGuid() + ".windfx.json");
try
{
    File.WriteAllText(bad, File.ReadAllText(descriptor).Replace("texture_f", "texture_v"));
    try
    {
        RenderEffectCompiler.CompileFile(bad);
        throw new Exception("Accepted vertex GXP in fragment stage");
    }
    catch (InvalidDataException e) when (e.Message.Contains("Wrong GXP stage")) { }
}
finally { File.Delete(bad); }
File.WriteAllBytes(Path.Combine(directory, "Sprite.windfx"), bytes);
Console.WriteLine($"PASS GXM WindFX {bytes.Length} bytes and reversed stage rejection");

var sample = Path.GetFullPath(Path.Combine(directory, "../VitaSlang/Sample.windfx"));
var generated = RenderEffectCompiler.CompileFile(sample + ".json");
if (!generated.AsSpan().SequenceEqual(RenderEffectCompiler.CompileFile(sample + ".json")))
    throw new Exception("GXP generation must be deterministic.");
// Decode the on-disk layout independently of the writer's offset constants.
var programs = WindFxDocument.Read(generated).Techniques.SelectMany(t => t.Passes)
    .SelectMany(p => p.Shaders).Where(s => s.Backend == "gxm").ToArray();
if (programs.Length != 4) throw new Exception("Expected two vertex and fragment pairs");
int secondaryPrograms = 0;
foreach (var program in programs)
{
    var data = program.Data.Span;
    int length = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
    int count = BinaryPrimitives.ReadInt32LittleEndian(data[0x3c..]);
    int start = checked(0x40 + BinaryPrimitives.ReadInt32LittleEndian(data[0x40..]));
    int secondaryCount = BinaryPrimitives.ReadInt32LittleEndian(data[0x44..]);
    int secondaryStart = checked(0x48 + BinaryPrimitives.ReadInt32LittleEndian(data[0x48..]));
    int secondaryEnd = checked(0x4c + BinaryPrimitives.ReadInt32LittleEndian(data[0x4c..]));
    int parameters = checked(0x28 + BinaryPrimitives.ReadInt32LittleEndian(data[0x28..]));
    int parameterCount = BinaryPrimitives.ReadInt32LittleEndian(data[0x24..]);
    if (!data.StartsWith("GXP\0"u8) || length > data.Length || data.Length - length > 3 ||
        ((data[0x14] & 1) != 0) != (program.Stage == WindFxShaderStage.Fragment) ||
        count < 1 || start < 0x9c || start % 8 != 0 || start + 8L * count > parameters ||
        secondaryCount < 0 || secondaryStart < 0x9c || secondaryEnd > start ||
        secondaryStart + 8L * secondaryCount != secondaryEnd ||
        parameterCount < 1 || parameters + 16L * parameterCount > length ||
        BinaryPrimitives.ReadUInt64LittleEndian(data[start..]) != 0xfa44070000000000UL)
        throw new Exception($"Invalid generated GXP tables for {program.Stage}");
    if (secondaryCount > 0)
    {
        secondaryPrograms++;
        if (secondaryStart % 8 != 0 ||
            BinaryPrimitives.ReadUInt64LittleEndian(data[(secondaryEnd - 8)..]) != 0xf804014000000000UL)
            throw new Exception("Invalid GXP secondary program alignment or terminator.");
    }
}
if (secondaryPrograms == 0) throw new Exception("Uniform calculations were not moved into a secondary program.");
File.WriteAllBytes(sample, generated);

var temp = Directory.CreateTempSubdirectory("wind-gxp-");
try
{
    try
    {
        RenderEffectCompiler.CompileFile(descriptor, "gxmm");
        throw new Exception("Unknown target silently accepted");
    }
    catch (ArgumentException ex) when (ex.Message.Contains("Unknown WindFX effect target")) { }

    string compute = Path.GetFullPath(Path.Combine(directory, "../RenderEffectBlend/Compute.windfx.json"));
    var deko = RenderEffectCompiler.CompileFile(compute, "deko3d");
    var variants = WindFxDocument.Read(deko).Techniques.SelectMany(t => t.Passes).SelectMany(p => p.Shaders).ToArray();
    if (variants.Length != 2 || variants.Any(v => v.Backend != "deko3d" || v.Stage != WindFxShaderStage.Compute ||
        !v.Data.Span.StartsWith("DKSH"u8) || v.Parameters.Count == 0))
        throw new Exception("Deko3D compute target did not isolate DKSH shaders");
    try
    {
        RenderEffectCompiler.CompileFile(compute, "gxm");
        throw new Exception("GXM accepted compute passes");
    }
    catch (InvalidDataException ex) when (ex.Message.Contains("does not support compute")) { }
    Console.WriteLine("PASS native target selection, DKSH compute, GXM compute rejection and unknown target");

    string path = Path.Combine(temp.FullName, "Sample.windfx.json");
    string source = File.ReadAllText(Path.ChangeExtension(sample, "slang"));
    string shader = Path.Combine(temp.FullName, "Sample.slang");
    string json = File.ReadAllText(sample + ".json");
    void Reject(string descriptorText, string sourceText, string reason)
    {
        File.WriteAllText(path, descriptorText);
        File.WriteAllText(shader, sourceText);
        try { RenderEffectCompiler.CompileFile(path); }
        catch (InvalidDataException ex) when (ex.Message.Contains(reason, StringComparison.OrdinalIgnoreCase)) { return; }
        throw new Exception("Did not reject " + reason);
    }
    Reject(json.Replace("\"gxm\"", "\"vulkan\""), source, "slang-gxp requires");
    Reject(json, source.Replace("SampleLevel(uv, 0.0)", "SampleLevel(uv, 1.0)"), "ImageSampleExplicitLod");
    Reject(json.Replace("Vector4", "Vector3"), source, "Declare matching");

    // Prefer the descriptor on Windows, even when an invalid binary exists.
    string binary = Path.Combine(temp.FullName, "Sample.windfx");
    File.WriteAllBytes(binary, [0, 1, 2]);
    File.WriteAllText(path, json);
    var vita = RenderEffectCompiler.CompileFile(binary, "gxm");
    if (!vita.AsSpan().SequenceEqual(RenderEffectCompiler.CompileFile(path, "gxm")))
        throw new Exception("Vita must compile the adjacent descriptor");
    File.WriteAllText(shader, source.Replace("SampleLevel(uv, 0.0)", "SampleLevel(uv, 3.0)"));
    File.WriteAllBytes(binary, generated);
    try
    {
        RenderEffectCompiler.CompileFile(binary, "gxm");
        throw new Exception("Vita silently reused stale GXP");
    }
    catch (InvalidDataException ex) when (ex.Message.Contains("ImageSampleExplicitLod")) { }
    File.Delete(path);
    if (!generated.AsSpan().SequenceEqual(RenderEffectCompiler.CompileFile(binary, "gxm")))
        throw new Exception("Vita must accept precompiled GXP without an adjacent descriptor");
}
finally { temp.Delete(true); }
Console.WriteLine($"PASS Slang GXP {generated.Length} bytes, deterministic output and target/LOD/parameter errors");
