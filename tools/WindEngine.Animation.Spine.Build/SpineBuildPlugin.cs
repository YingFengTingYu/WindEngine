using System.Text.Json;
using WindEngine.Build;

namespace WindEngine.Animation.Spine.Build
{
    public sealed class SpineBuildPlugin : IResourceBuildPlugin
    {
        public void Register(IResourceCompilerRegistry registry) => registry.Register(new SpineCompiler());
        private sealed class SpineCompiler : IResourceCompiler, IAtlasPageProvider, IResourceBuildInputs
        {
            public string Type => "wind.spine";
            public int FormatVersion => 1;
            public string CSharpType => "global::WindEngine.Animation.Spine.SpineAsset";

            public IEnumerable<string> GetAdditionalInputs(ResourceBuildInput input) => [];

            public IEnumerable<string> GetAtlasPages(string sourceFile)
            {
                using var stream = File.OpenRead(sourceFile);
                using var document = JsonDocument.Parse(stream);
                foreach (var page in document.RootElement.GetProperty("images").EnumerateObject())
                    yield return Reference(page.Value);
            }

            public CompiledResource Compile(ResourceBuildInput input)
            {
                byte[] bytes = File.ReadAllBytes(input.SourceFile);
                using JsonDocument document = JsonDocument.Parse(bytes);
                JsonElement root = document.RootElement;
                List<string> dependencies = [Reference(root.GetProperty("skeleton")), Reference(root.GetProperty("atlas"))];
                Dictionary<string, string> images = new(StringComparer.Ordinal);
                foreach (JsonProperty page in root.GetProperty("images").EnumerateObject())
                {
                    if (string.IsNullOrWhiteSpace(page.Name) || !images.TryAdd(page.Name.Replace('\\', '/'), Reference(page.Value)))
                    {
                        throw new InvalidDataException("Invalid or duplicate Spine atlas page name.");
                    }
                }

                if (images.Count == 0)
                {
                    throw new InvalidDataException("Spine atlas page mappings are required.");
                }

                dependencies.AddRange(images.Values);
                float scale = root.TryGetProperty("scale", out JsonElement value) ? value.GetSingle() : 1;
                if (!float.IsFinite(scale) || scale <= 0)
                {
                    throw new InvalidDataException("Spine scale must be finite and positive.");
                }

                if (root.TryGetProperty("format", out JsonElement format) && !new[]
                {
                    "auto",
                    "json",
                    "binary"
                }.Contains(format.GetString().ToLowerInvariant()))
                {
                    throw new InvalidDataException("Spine format must be Auto, Json or Binary.");
                }

                return new(input.Id, input.Group, Type, FormatVersion, bytes, input.Properties, Dependencies: dependencies);
            }

            private static string Reference(JsonElement value)
            {
                string id = value.GetString();
                if (string.IsNullOrWhiteSpace(id) || id.Split(':').Any(part => string.IsNullOrWhiteSpace(part) || part != part.Trim()) || id.Count(c => c == ':') > 1)
                {
                    throw new InvalidDataException("Spine dependencies must be resource IDs.");
                }

                return id;
            }
        }
    }
}
