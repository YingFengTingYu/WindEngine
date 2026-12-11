using WindEngine.Build.Shaders;

internal static class WindFxSourceHashTests
{
    public static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("windfx-hash-");
        try
        {
            string descriptor = Path.Combine(directory.FullName, "Endian.windfx.json");
            string source = Path.Combine(directory.FullName, "Main.slang");
            string dependency = Path.Combine(directory.FullName, "Common.slang");
            File.WriteAllText(descriptor, """{"Name":"Endian","Source":"Main.slang","Techniques":[{"Passes":[{}]}]}""");
            File.WriteAllText(source, "#include \"Common.slang\"\n// main\n");
            File.WriteAllText(dependency, "// alpha\n");
            var compiler = new WindFxResourceCompiler();

            // Historical little-endian SHA256 over length-prefixed UTF-8 keys and payloads.
            const string expected = "a2d8c2b38f40bd76ab0bc99fb452c80493b1d9a2c4ea1aea509d4ff0efa2506f";
            Check(compiler.CalculateSourceHash(descriptor), expected);
            File.WriteAllText(dependency, "// alpha\r\n");
            Check(compiler.CalculateSourceHash(descriptor), expected);
            File.WriteAllText(dependency, "// beta\n");
            if (compiler.CalculateSourceHash(descriptor) == expected)
                throw new InvalidOperationException("An included shader dependency did not affect the source hash.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void Check(string actual, string expected)
    {
        if (actual != expected)
            throw new InvalidOperationException($"Expected WindFX source hash {expected}, got {actual}.");
    }
}
