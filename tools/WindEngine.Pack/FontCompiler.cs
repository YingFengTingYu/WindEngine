using System.Globalization;
using System.Text;

namespace WindEngine.Build
{
    public sealed class FontCompiler : IResourceCompiler
    {
        public string Type => "wind.font";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.FontAsset";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            byte[] bytes = File.ReadAllBytes(input.SourceFile);
            int faceIndex = int.Parse(input.Properties.GetValueOrDefault("face_index") ?? "0", CultureInfo.InvariantCulture);
            _ = new FontAsset(bytes, faceIndex);
            return new(input.Id, input.Group, Type, FormatVersion, bytes, input.Properties);
        }
    }

    public sealed class FontStyleCompiler : IResourceCompiler
    {
        public string Type => "wind.fontstyle";
        public int FormatVersion => 1;
        public string CSharpType => "global::WindEngine.FontStyle";

        public CompiledResource Compile(ResourceBuildInput input)
        {
            FontStyleDefinition definition = FontStyleDefinition.Parse(new UTF8Encoding(false, true).GetString(File.ReadAllBytes(input.SourceFile)));
            string[] dependencies = definition.GetResourceIds().ToArray();
            return new(input.Id, input.Group, Type, FormatVersion, Encoding.UTF8.GetBytes(definition.ToJson()), input.Properties, Dependencies: dependencies);
        }
    }
}
