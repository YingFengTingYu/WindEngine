using System.Text;

namespace WindEngine.Build
{
    public sealed class LocalizationCompiler : IResourceCompiler
    {
        public string Type => "wind.localization";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.LocalizationTable";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            string text = new UTF8Encoding(false, true).GetString(File.ReadAllBytes(input.SourceFile));
            WindEngine.LocalizationTable.Parse(text);
            return new(input.Id, input.Group, Type, FormatVersion, Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n")), input.Properties);
        }
    }
}
