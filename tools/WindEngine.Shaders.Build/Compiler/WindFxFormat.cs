using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WindEngine.Build.Shaders
{
    internal enum WindFxShaderStage
    {
        Vertex,
        Fragment,
        Compute
    }

    internal enum WindFxShaderCodeKind
    {
        Source,
        Binary
    }

    internal enum WindFxParameterType
    {
        Float,
        Int,
        Vector2,
        Vector3,
        Vector4,
        Matrix4x4,
        Texture,
        Sampler,
        ConstantBuffer,
        StorageBuffer,
        ReadWriteStorageBuffer,
        StorageImageRgba8
    }

    internal sealed class WindFxParameter
    {
        public string Name { get; init; } = string.Empty;
        public string Semantic { get; init; } = string.Empty;
        public WindFxParameterType Type { get; init; }
        public float[] DefaultValue { get; init; } = [];
    }

    internal sealed record WindFxShaderParameter
    {
        public string Name { get; init; } = string.Empty;
        public string Semantic { get; init; } = string.Empty;
        public WindFxParameterType Type { get; init; }
        public int Binding { get; init; } = -1;
        public int Space { get; init; }
        public int Offset { get; init; } = -1;
        public int Size { get; init; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool WriteOnly { get; init; }
    }

    internal sealed record WindFxShader
    {
        public WindFxShaderStage Stage { get; init; }
        public uint[]? ThreadGroupSize { get; init; }
        public string Backend { get; init; } = string.Empty;
        public string Format { get; init; } = string.Empty;
        public string EntryPoint { get; init; } = string.Empty;
        public string Profile { get; init; } = string.Empty;
        public WindFxShaderCodeKind CodeKind { get; init; }
        public uint MinimumApiVersion { get; init; }
        public uint MaximumApiVersion { get; init; }
        public IReadOnlyList<WindFxShaderParameter> Parameters { get; init; } = [];
        public ReadOnlyMemory<byte> Data { get; init; }
    }

    internal sealed class WindFxRenderState
    {
        public string Name { get; init; } = string.Empty;
        public string Value { get; init; } = string.Empty;
    }

    internal sealed class WindFxPass
    {
        public string Name { get; init; } = string.Empty;
        public IReadOnlyList<WindFxRenderState> States { get; init; } = [];
        public IReadOnlyList<WindFxShader> Shaders { get; init; } = [];
    }

    internal sealed class WindFxTechnique
    {
        public string Name { get; init; } = string.Empty;
        public string Fallback { get; init; } = string.Empty;
        public IReadOnlyList<WindFxPass> Passes { get; init; } = [];
    }

    internal sealed class WindFxDocument
    {
        public const uint Magic = 0x32584650;
        public const uint CurrentVersion = 1;
        private const int HeaderSize = 64;
        private const int HashOffset = 32;
        private const int HashSize = 32;
        private const int PayloadAlignment = 16;
        public string Name { get; init; } = string.Empty;
        public string SourceHash { get; init; } = string.Empty;
        public IReadOnlyList<WindFxParameter> Parameters { get; init; } = [];
        public IReadOnlyList<WindFxTechnique> Techniques { get; init; } = [];

        public static WindFxDocument Read(ReadOnlyMemory<byte> data)
        {
            if (!TryRead(data, out WindFxDocument? document, out string? error))
            {
                throw new InvalidDataException(error);
            }

            return document;
        }

        public static bool TryRead(ReadOnlyMemory<byte> data, [NotNullWhen(true)] out WindFxDocument? document, [NotNullWhen(false)] out string? error)
        {
            document = null;
            error = null;
            try
            {
                document = Parse(data);
                return true;
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException or OverflowException or ArgumentOutOfRangeException)
            {
                error = exception.Message;
                return false;
            }
        }

        public static byte[] Write(WindFxDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            ValidateDocument(document);
            List<WindFxShaderDto> shaderDtos = [];
            using MemoryStream payloadStream = new();
            foreach (WindFxTechnique technique in document.Techniques)
            {
                foreach (WindFxPass pass in technique.Passes)
                {
                    foreach (WindFxShader shader in pass.Shaders)
                    {
                        AlignStream(payloadStream, 4);
                        int offset = checked((int)payloadStream.Position);
                        payloadStream.Write(shader.Data.Span);
                        shaderDtos.Add(new WindFxShaderDto(shader, offset, shader.Data.Length));
                    }
                }
            }

            WindFxManifestDto manifest = WindFxManifestDto.FromDocument(document, shaderDtos);
            byte[] manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, WindFxJsonContext.Default.WindFxManifestDto);
            byte[] payloadBytes = payloadStream.ToArray();
            int payloadOffset = Align(checked(HeaderSize + manifestBytes.Length), PayloadAlignment);
            int fileSize = checked(payloadOffset + payloadBytes.Length);
            byte[] result = new byte[fileSize];
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0, 4), Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), CurrentVersion);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(8, 4), HeaderSize);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(12, 4), checked((uint)fileSize));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(16, 4), HeaderSize);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(20, 4), checked((uint)manifestBytes.Length));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(24, 4), checked((uint)payloadOffset));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(28, 4), checked((uint)payloadBytes.Length));
            manifestBytes.CopyTo(result, HeaderSize);
            payloadBytes.CopyTo(result, payloadOffset);
            ComputeContentHash(result.AsSpan(HeaderSize, manifestBytes.Length), result.AsSpan(payloadOffset), result.AsSpan(HashOffset, HashSize));
            return result;
        }

        private static WindFxDocument Parse(ReadOnlyMemory<byte> data)
        {
            if (data.Length < HeaderSize)
            {
                throw Invalid("header is truncated");
            }

            ReadOnlySpan<byte> bytes = data.Span;
            uint magic = ReadUInt32(bytes, 0);
            if (magic != Magic)
            {
                throw Invalid($"unexpected magic 0x{magic:X8}");
            }

            uint version = ReadUInt32(bytes, 4);
            if (version != CurrentVersion)
            {
                throw Invalid($"unsupported version {version}");
            }

            int headerSize = ReadLength(bytes, 8, "header size");
            int fileSize = ReadLength(bytes, 12, "file size");
            int manifestOffset = ReadLength(bytes, 16, "manifest offset");
            int manifestLength = ReadLength(bytes, 20, "manifest length");
            int payloadOffset = ReadLength(bytes, 24, "payload offset");
            int payloadLength = ReadLength(bytes, 28, "payload length");
            if (headerSize != HeaderSize || fileSize != data.Length)
            {
                throw Invalid("header or file size is invalid");
            }

            ValidateRange(manifestOffset, manifestLength, fileSize, "manifest");
            ValidateRange(payloadOffset, payloadLength, fileSize, "payload");
            if (manifestOffset < HeaderSize || payloadOffset < checked(manifestOffset + manifestLength))
            {
                throw Invalid("manifest and payload ranges overlap or are out of order");
            }

            Span<byte> actualHash = stackalloc byte[HashSize];
            ComputeContentHash(bytes.Slice(manifestOffset, manifestLength), bytes.Slice(payloadOffset, payloadLength), actualHash);
            if (!CryptographicOperations.FixedTimeEquals(bytes.Slice(HashOffset, HashSize), actualHash))
            {
                throw Invalid("content hash does not match");
            }

            WindFxManifestDto manifest = JsonSerializer.Deserialize(bytes.Slice(manifestOffset, manifestLength), WindFxJsonContext.Default.WindFxManifestDto) ?? throw Invalid("manifest is empty");
            WindFxDocument document = manifest.ToDocument(data.Slice(payloadOffset, payloadLength));
            ValidateDocument(document);
            return document;
        }

        private static void ValidateDocument(WindFxDocument document)
        {
            if (string.IsNullOrWhiteSpace(document.Name))
            {
                throw Invalid("effect name is required");
            }

            int constantCount = RenderEffectParameterLayout.GetPackedConstantCount(document.Parameters);
            if (constantCount > RenderEffectParameterLayout.MaxFloatConstants)
            {
                throw Invalid($"effect declares {constantCount} float constants, but the maximum is " + $"{RenderEffectParameterLayout.MaxFloatConstants}");
            }

            HashSet<string> techniqueNames = new(StringComparer.OrdinalIgnoreCase);
            foreach (WindFxTechnique technique in document.Techniques)
            {
                if (string.IsNullOrWhiteSpace(technique.Name) || !techniqueNames.Add(technique.Name))
                {
                    throw Invalid($"technique name '{technique.Name}' is empty or duplicated");
                }

                foreach (WindFxPass pass in technique.Passes)
                {
                    bool compute = false;
                    bool graphics = false;
                    HashSet<(WindFxShaderStage Stage, string Backend, string Format, string Profile)> variants = [];
                    foreach (WindFxShader shader in pass.Shaders)
                    {
                        if (string.IsNullOrWhiteSpace(shader.Backend) || string.IsNullOrWhiteSpace(shader.Format) || string.IsNullOrWhiteSpace(shader.EntryPoint))
                        {
                            throw Invalid($"pass '{pass.Name}' contains an incomplete shader variant");
                        }

                        if (!variants.Add((shader.Stage, shader.Backend.ToUpperInvariant(), shader.Format.ToUpperInvariant(), shader.Profile.ToUpperInvariant())))
                        {
                            throw Invalid($"pass '{pass.Name}' contains a duplicate {shader.Stage} variant for {shader.Backend}/{shader.Format}/{shader.Profile}");
                        }

                        if (shader.Stage == WindFxShaderStage.Compute)
                        {
                            compute = true;
                            if (shader.ThreadGroupSize is not { Length: 3 } groups || groups[0] == 0 || groups[1] == 0 || groups[2] == 0 ||
                                shader.Data.IsEmpty)
                                throw Invalid($"pass '{pass.Name}' has invalid compute shader metadata");

                            HashSet<string> names = new(StringComparer.Ordinal);
                            foreach (WindFxShaderParameter parameter in shader.Parameters)
                                if (string.IsNullOrWhiteSpace(parameter.Name) || !names.Add(parameter.Name) || parameter.Binding < 0 || parameter.Space < 0 ||
                                    (parameter.Type == WindFxParameterType.StorageImageRgba8 ? parameter.Size != 0 :
                                        parameter.Type is not (WindFxParameterType.ConstantBuffer or WindFxParameterType.StorageBuffer or WindFxParameterType.ReadWriteStorageBuffer) || parameter.Size <= 0))
                                    throw Invalid($"pass '{pass.Name}' has an invalid compute binding '{parameter.Name}'");
                        }
                        else
                        {
                            graphics = true;
                        }

                        if (shader.Format.Equals("dksh", StringComparison.OrdinalIgnoreCase))
                        {
                            ValidateDksh(shader);
                        }
                    }
                    if (compute && (graphics || pass.States.Count != 0))
                        throw Invalid($"pass '{pass.Name}' mixes a compute shader with graphics shaders or render states");
                }
            }

            if (!techniqueNames.Contains("Default"))
            {
                throw Invalid("a Default technique is required");
            }
        }

        private static void ValidateDksh(WindFxShader shader)
        {
            ReadOnlySpan<byte> data = shader.Data.Span;
            if (shader.CodeKind != WindFxShaderCodeKind.Binary || data.Length < 512 || data.Length > 16 * 1024 * 1024 || ReadUInt32(data, 0) != 0x48534B44 || ReadUInt32(data, 4) != 24)
            {
                throw Invalid("DKSH requires a binary UAM module with a valid header");
            }

            uint controlSize = ReadUInt32(data, 8);
            uint codeSize = ReadUInt32(data, 12);
            uint programsOffset = ReadUInt32(data, 16);
            if (controlSize < 256 || (controlSize & 255) != 0 || codeSize == 0 || (codeSize & 255) != 0 || (ulong)controlSize + codeSize != (ulong)data.Length || ReadUInt32(data, 20) != 1 || programsOffset < 24 || (programsOffset & 3) != 0 || programsOffset > controlSize - 64)
            {
                throw Invalid("DKSH sections or program table are invalid");
            }

            int program = checked((int)programsOffset);
            uint type = ReadUInt32(data, program);
            uint constantOffset = ReadUInt32(data, program + 12);
            uint constantSize = ReadUInt32(data, program + 16);
            uint expectedType = shader.Stage switch { WindFxShaderStage.Compute => 5u, WindFxShaderStage.Vertex => 0u, _ => 1u };
            if (shader.Stage == WindFxShaderStage.Compute &&
                (ReadUInt32(data, program + 24) != shader.ThreadGroupSize![0] ||
                 ReadUInt32(data, program + 28) != shader.ThreadGroupSize[1] ||
                 ReadUInt32(data, program + 32) != shader.ThreadGroupSize[2]))
                throw Invalid("DKSH threadgroup dimensions do not match the shader metadata");
            if (type != expectedType || ReadUInt32(data, program + 4) >= codeSize || constantOffset > codeSize || constantSize > codeSize - constantOffset)
            {
                throw Invalid("DKSH stage, entry point or constants are invalid");
            }
        }

        private static void ComputeContentHash(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> payload, Span<byte> destination)
        {
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(manifest);
            hash.AppendData(payload);
            if (!hash.TryGetHashAndReset(destination, out int written) || written != HashSize)
            {
                throw new CryptographicException("Failed to compute the WindFX content hash.");
            }
        }

        private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
        {
            return BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset, 4));
        }

        private static int ReadLength(ReadOnlySpan<byte> data, int offset, string label)
        {
            uint value = ReadUInt32(data, offset);
            if (value > int.MaxValue)
            {
                throw Invalid($"{label} is too large");
            }

            return (int)value;
        }

        private static void ValidateRange(int offset, int length, int totalLength, string label)
        {
            if (offset < 0 || length < 0 || offset > totalLength || length > totalLength - offset)
            {
                throw Invalid($"{label} range is outside the file");
            }
        }

        private static int Align(int value, int alignment)
        {
            return checked((value + alignment - 1) & ~(alignment - 1));
        }

        private static void AlignStream(Stream stream, int alignment)
        {
            int aligned = Align(checked((int)stream.Position), alignment);
            while (stream.Position < aligned)
            {
                stream.WriteByte(0);
            }
        }

        private static InvalidDataException Invalid(string message)
        {
            return new InvalidDataException("Invalid WindFX: " + message + ".");
        }
    }

    internal sealed class WindFxManifestDto
    {
        public string Name { get; set; } = string.Empty;
        public string SourceHash { get; set; } = string.Empty;
        public List<WindFxParameter> Parameters { get; set; } = [];
        public List<WindFxTechniqueDto> Techniques { get; set; } = [];

        public static WindFxManifestDto FromDocument(WindFxDocument document, IReadOnlyList<WindFxShaderDto> shaderDtos)
        {
            int shaderIndex = 0;
            WindFxManifestDto result = new()
            {
                Name = document.Name,
                SourceHash = document.SourceHash,
                Parameters = [.. document.Parameters]
            };
            foreach (WindFxTechnique technique in document.Techniques)
            {
                WindFxTechniqueDto techniqueDto = new()
                {
                    Name = technique.Name,
                    Fallback = technique.Fallback
                };
                foreach (WindFxPass pass in technique.Passes)
                {
                    WindFxPassDto passDto = new()
                    {
                        Name = pass.Name,
                        States = [.. pass.States]
                    };
                    for (int i = 0; i < pass.Shaders.Count; i++)
                    {
                        passDto.Shaders.Add(shaderDtos[shaderIndex++]);
                    }

                    techniqueDto.Passes.Add(passDto);
                }

                result.Techniques.Add(techniqueDto);
            }

            return result;
        }

        public WindFxDocument ToDocument(ReadOnlyMemory<byte> payload)
        {
            List<WindFxTechnique> techniques = [];
            foreach (WindFxTechniqueDto technique in Techniques)
            {
                List<WindFxPass> passes = [];
                foreach (WindFxPassDto pass in technique.Passes)
                {
                    List<WindFxShader> shaders = [];
                    foreach (WindFxShaderDto shader in pass.Shaders)
                    {
                        if (shader.DataOffset < 0 || shader.DataLength < 0 || shader.DataOffset > payload.Length || shader.DataLength > payload.Length - shader.DataOffset)
                        {
                            throw new InvalidDataException($"Invalid WindFX: shader payload for '{pass.Name}' is outside the file.");
                        }

                        shaders.Add(shader.ToShader(payload.Slice(shader.DataOffset, shader.DataLength)));
                    }

                    passes.Add(new WindFxPass { Name = pass.Name, States = pass.States, Shaders = shaders });
                }

                techniques.Add(new WindFxTechnique { Name = technique.Name, Fallback = technique.Fallback, Passes = passes });
            }

            return new WindFxDocument
            {
                Name = Name,
                SourceHash = SourceHash,
                Parameters = Parameters,
                Techniques = techniques
            };
        }
    }

    internal sealed class WindFxTechniqueDto
    {
        public string Name { get; set; } = string.Empty;
        public string Fallback { get; set; } = string.Empty;
        public List<WindFxPassDto> Passes { get; set; } = [];
    }

    internal sealed class WindFxPassDto
    {
        public string Name { get; set; } = string.Empty;
        public List<WindFxRenderState> States { get; set; } = [];
        public List<WindFxShaderDto> Shaders { get; set; } = [];
    }

    internal sealed class WindFxShaderDto
    {
        public WindFxShaderDto()
        {
        }

        public WindFxShaderDto(WindFxShader shader, int dataOffset, int dataLength)
        {
            Stage = shader.Stage;
            ThreadGroupSize = shader.ThreadGroupSize;
            Backend = shader.Backend;
            Format = shader.Format;
            EntryPoint = shader.EntryPoint;
            Profile = shader.Profile;
            CodeKind = shader.CodeKind;
            MinimumApiVersion = shader.MinimumApiVersion;
            MaximumApiVersion = shader.MaximumApiVersion;
            Parameters = [.. shader.Parameters];
            DataOffset = dataOffset;
            DataLength = dataLength;
        }

        public WindFxShaderStage Stage { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public uint[]? ThreadGroupSize { get; set; }
        public string Backend { get; set; } = string.Empty;
        public string Format { get; set; } = string.Empty;
        public string EntryPoint { get; set; } = string.Empty;
        public string Profile { get; set; } = string.Empty;
        public WindFxShaderCodeKind CodeKind { get; set; }
        public uint MinimumApiVersion { get; set; }
        public uint MaximumApiVersion { get; set; }
        public List<WindFxShaderParameter> Parameters { get; set; } = [];
        public int DataOffset { get; set; }
        public int DataLength { get; set; }

        public WindFxShader ToShader(ReadOnlyMemory<byte> data)
        {
            return new WindFxShader
            {
                Stage = Stage,
                ThreadGroupSize = ThreadGroupSize,
                Backend = Backend,
                Format = Format,
                EntryPoint = EntryPoint,
                Profile = Profile,
                CodeKind = CodeKind,
                MinimumApiVersion = MinimumApiVersion,
                MaximumApiVersion = MaximumApiVersion,
                Parameters = Parameters,
                Data = data
            };
        }
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, GenerationMode = JsonSourceGenerationMode.Metadata, WriteIndented = false, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(WindFxManifestDto))]
    internal partial class WindFxJsonContext : JsonSerializerContext
    {
    }

    internal static class RenderEffectParameterLayout
    {
        public const int MaxFloatConstants = 64;
        public static int GetPackedConstantCount(IReadOnlyList<WindFxParameter> definitions)
        {
            int offset = 0;
            foreach (WindFxParameter definition in definitions)
            {
                int componentCount = GetComponentCount(definition.Type);
                if (componentCount == 0)
                {
                    continue;
                }

                int registerOffset = offset & 3;
                if (componentCount > 4 || registerOffset + componentCount > 4)
                {
                    offset = (offset + 3) & ~3;
                }

                offset += componentCount;
            }

            return (offset + 3) & ~3;
        }

        public static int GetComponentCount(WindFxParameterType type)
        {
            return type switch
            {
                WindFxParameterType.Float or WindFxParameterType.Int => 1,
                WindFxParameterType.Vector2 => 2,
                WindFxParameterType.Vector3 => 3,
                WindFxParameterType.Vector4 => 4,
                WindFxParameterType.Matrix4x4 => 16,
                _ => 0
            };
        }
    }
}
