using Slangc.NET;
using System.Text;
using System.Text.Json;

namespace WindEngine.Build.Shaders
{
    internal sealed partial class WindFxResourceCompiler
    {
        private static IReadOnlyList<WindFxShaderParameter> ConvertDeko3dParameters(SlangReflection reflection, IReadOnlyList<WindFxSourceParameter> declarations)
        {
            using JsonDocument json = JsonDocument.Parse(reflection.Json);
            List<WindFxShaderParameter> result = [];
            HashSet<int> bufferBindings = [];
            HashSet<int> textureBindings = [];
            foreach (JsonElement parameter in json.RootElement.GetProperty("parameters").EnumerateArray())
            {
                string name = parameter.GetProperty("name").GetString()!;
                JsonElement type = parameter.GetProperty("type");
                JsonElement binding = parameter.GetProperty("binding");
                if (binding.GetProperty("kind").GetString() != "descriptorTableSlot" || !binding.TryGetProperty("index", out JsonElement bindingIndex))
                {
                    throw new InvalidDataException($"deko3d parameter '{name}' must be a resource or a cbuffer member.");
                }

                int index = bindingIndex.GetInt32();
                if (binding.TryGetProperty("space", out JsonElement space) && space.GetInt32() != 0)
                {
                    throw new InvalidDataException($"deko3d parameter '{name}' must use binding space 0.");
                }

                string? kind = type.GetProperty("kind").GetString();
                if (kind == "resource" && type.GetProperty("baseShape").GetString() == "texture2D" && type.TryGetProperty("combined", out JsonElement combined) && combined.GetBoolean() && index is >= 0 and < 16 && textureBindings.Add(index))
                {
                    result.Add(new WindFxShaderParameter { Name = name, Type = WindFxParameterType.Texture, Binding = index });
                    continue;
                }

                if (kind != "constantBuffer" || index != 1 || !bufferBindings.Add(index))
                {
                    throw new InvalidDataException($"deko3d parameter '{name}' requires a combined sampler2D in slots 0–15 or a cbuffer at binding 1.");
                }

                JsonElement element = type.GetProperty("elementType");
                foreach (JsonElement size in element.GetProperty("sizes").EnumerateArray())
                {
                    if (size.GetProperty("kind").GetString() == "uniform" && size.GetProperty("value").GetInt32() > 256)
                    {
                        throw new InvalidDataException("deko3d constant buffers cannot exceed 256 bytes.");
                    }
                }

                foreach (JsonElement field in element.GetProperty("fields").EnumerateArray())
                {
                    string fieldName = field.GetProperty("name").GetString()!;
                    WindFxSourceParameter declaration = declarations.FirstOrDefault(value => value.Name == fieldName) ?? throw new InvalidDataException($"deko3d cbuffer member '{fieldName}' is missing from Parameters.");
                    JsonElement layout = field.GetProperty("binding");
                    int offset = layout.GetProperty("offset").GetInt32();
                    int size = layout.GetProperty("size").GetInt32();
                    WindFxParameterType actualType = GetDeko3dParameterType(field.GetProperty("type"));
                    if (actualType != declaration.Type || offset < 0 || offset % 4 != 0 || size != RenderEffectParameterLayout.GetComponentCount(actualType) * sizeof(float) || offset > 256 - size)
                    {
                        throw new InvalidDataException($"deko3d cbuffer member '{fieldName}' has an incompatible type or layout.");
                    }

                    result.Add(new WindFxShaderParameter { Name = fieldName, Semantic = declaration.Semantic, Type = actualType, Binding = 1, Offset = offset, Size = size });
                }
            }

            return result;
        }

        private static WindFxParameterType GetDeko3dParameterType(JsonElement type)
        {
            string? kind = type.GetProperty("kind").GetString();
            if (kind == "scalar")
            {
                return type.GetProperty("scalarType").GetString() switch
                {
                    "float32" => WindFxParameterType.Float,
                    "int32" => WindFxParameterType.Int,
                    _ => throw new InvalidDataException("deko3d scalar parameters must be float or int.")
                };
            }

            if (kind == "vector" && type.GetProperty("elementType").GetProperty("scalarType").GetString() == "float32")
            {
                return type.GetProperty("elementCount").GetInt32() switch
                {
                    2 => WindFxParameterType.Vector2,
                    3 => WindFxParameterType.Vector3,
                    4 => WindFxParameterType.Vector4,
                    _ => throw new InvalidDataException("deko3d vector parameters must be float2, float3 or float4.")
                };
            }

            if (kind == "matrix" && type.GetProperty("rowCount").GetInt32() == 4 && type.GetProperty("columnCount").GetInt32() == 4 && type.GetProperty("elementType").GetProperty("scalarType").GetString() == "float32")
            {
                return WindFxParameterType.Matrix4x4;
            }

            throw new InvalidDataException("deko3d parameters support float, int, float2/3/4 and float4x4; arrays and nested structs are not supported.");
        }

        public static byte[] CreateDeko3dHeader(byte[] data)
        {
            WindFxDocument document = WindFxDocument.Read(data);
            StringBuilder header = new("// Generated by WindFxCompiler from shared Slang sources.\n#pragma once\n");
            HashSet<string> names = new(StringComparer.Ordinal);
            foreach (WindFxPass pass in document.Techniques.SelectMany(technique => technique.Passes))
            {
                foreach (WindFxShader shader in pass.Shaders.Where(shader => shader.Backend == "deko3d" && shader.Format == "dksh"))
                {
                    string name = pass.Name.ToLowerInvariant() + (shader.Stage switch
                    {
                        WindFxShaderStage.Compute => "_comp",
                        WindFxShaderStage.Vertex => "_vert",
                        _ => "_frag"
                    });
                    if (!names.Add(name) || name.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '_') || char.IsAsciiDigit(name[0]))
                    {
                        throw new InvalidDataException("C header export requires unique pass names containing ASCII letters, digits or underscores.");
                    }

                    header.Append("static const unsigned char ").Append(name).Append("[] = {\n");
                    ReadOnlySpan<byte> bytes = shader.Data.Span;
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        header.Append(bytes[i]).Append(',');
                        if (i % 24 == 23)
                        {
                            header.Append('\n');
                        }
                    }

                    header.Append("\n};\n");
                }
            }

            if (names.Count == 0)
            {
                throw new InvalidDataException("C header export requires deko3d shader variants.");
            }

            return Encoding.UTF8.GetBytes(header.ToString());
        }
    }
}
