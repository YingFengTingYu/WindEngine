internal static class FontFixture
{
    internal static Stream Open(string file) =>
        typeof(FontFixture).Assembly.GetManifestResourceStream("fixture." + file)
        ?? File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Fixtures", "text", file));
}
