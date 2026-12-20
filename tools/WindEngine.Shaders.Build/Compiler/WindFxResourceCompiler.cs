using Slangc.NET;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Vortice.D3DCompiler;
using D3DCompiler = Vortice.D3DCompiler.Compiler;

namespace WindEngine.Build.Shaders
{
    internal sealed partial class WindFxResourceCompiler
    {
        private const string CompilerSchemaVersion = "WindEngine.WindFX.Compiler/1-slang-uam-1.1.0";
        private const string GlslEsDefaultPrecision = "precision highp float;\nprecision highp int;";

        public string CalculateSourceHash(string descriptorPath)
        {
            WindFxSourceDescriptor descriptor = ReadDescriptor(descriptorPath, out byte[] descriptorBytes);
            SortedDictionary<string, byte[]> dependencies = CollectDependencies(descriptorPath, descriptor);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            AppendHashValue(hash, CompilerSchemaVersion, Encoding.UTF8.GetBytes(CompilerSchemaVersion));
            if (descriptor.Techniques.Any(technique => technique.Passes.Any(pass => pass.IsCompute)))
                AppendHashValue(hash, "compute", "3"u8);
            if (descriptor.Targets.Any(t => t.Backend.Equals("metal", StringComparison.OrdinalIgnoreCase)))
                AppendHashValue(hash, "metal-msl", "1"u8);
            if (SelectedTarget != null) AppendHashValue(hash, "target", Encoding.UTF8.GetBytes(SelectedTarget.Backend));
            foreach (var native in NativeTargets)
                if (native.CacheVersion is { } version && descriptor.Targets.Any(t => native.MatchesCompiler(t.Compiler)))
                    AppendHashValue(hash, native.Compiler, Encoding.UTF8.GetBytes(version));
            AppendHashValue(hash, "descriptor", NormalizeTextForHash(descriptorBytes));
            foreach ((string path, byte[] data) in dependencies)
            {
                AppendHashValue(hash, path, data);
            }

            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }

        public byte[] Compile(string descriptorPath, string sourceHash)
        {
            WindFxSourceDescriptor descriptor = ReadDescriptor(descriptorPath, out _);
            var sourceTargets = descriptor.Targets.Where(t => !t.Compiler.Equals("copy", StringComparison.OrdinalIgnoreCase)).ToArray();
            bool metalOnly = descriptor.Targets.Count > 0 && descriptor.Targets.All(t =>
                t.Backend.Equals("metal", StringComparison.OrdinalIgnoreCase) && t.Target.Equals("metal", StringComparison.OrdinalIgnoreCase));
            if (!OperatingSystem.IsWindows() && !metalOnly)
                throw new PlatformNotSupportedException("WindFX multi-backend compilation requires Windows. Select the Metal target or supply a compiled .windfx resource.");
            if (sourceTargets.Length != 0 && !metalOnly)
                NativeShaderLibraries.EnsureLoaded(requireDxc: sourceTargets.Any(t => CompilerFor(t)?.SlangTarget != "spirv"));
            ValidateDescriptor(descriptor, descriptorPath);
            string descriptorDirectory = GetParentPath(descriptorPath);
            Dictionary<string, SlangSource> sources = new(StringComparer.OrdinalIgnoreCase);
            List<WindFxTechnique> techniques = [];
            foreach (WindFxTechniqueDescriptor techniqueDescriptor in descriptor.Techniques)
            {
                List<WindFxPass> passes = [];
                foreach (WindFxPassDescriptor passDescriptor in techniqueDescriptor.Passes)
                {
                    string sourceName = string.IsNullOrWhiteSpace(passDescriptor.Source) ? descriptor.Source : passDescriptor.Source;
                    bool needsSlang = sourceTargets.Length != 0;
                    string sourcePath = needsSlang || !string.IsNullOrWhiteSpace(sourceName) ? ResolvePath(descriptorDirectory, sourceName) : string.Empty;
                    if (!sources.TryGetValue(sourcePath, out var source))
                    {
                        string text = string.IsNullOrEmpty(sourcePath) ? string.Empty : ReadAllText(sourcePath);
                        sources.Add(sourcePath, source = new SlangSource(sourcePath, text));
                    }
                    List<WindFxShader> shaders = [];
                    foreach (WindFxTargetDescriptor target in descriptor.Targets)
                    {
                        if (passDescriptor.IsCompute)
                        {
                            foreach (string backend in BackendNames(target.Backend))
                            {
                                if (CreateComputeTarget(target, backend) is { } computeTarget &&
                                    !shaders.Any(shader => shader.Backend.Equals(computeTarget.Backend, StringComparison.OrdinalIgnoreCase) &&
                                        shader.Profile == computeTarget.Profile && shader.MinimumApiVersion == computeTarget.MinimumApiVersion &&
                                        shader.MaximumApiVersion == computeTarget.MaximumApiVersion))
                                    AddShaderVariant(shaders, descriptor, passDescriptor, computeTarget, descriptorDirectory, source, WindFxShaderStage.Compute);
                            }
                        }
                        else
                        {
                            AddShaderVariant(shaders, descriptor, passDescriptor, target, descriptorDirectory, source, WindFxShaderStage.Vertex);
                            AddShaderVariant(shaders, descriptor, passDescriptor, target, descriptorDirectory, source, WindFxShaderStage.Fragment);
                        }
                    }
                    if (passDescriptor.IsCompute && shaders.Count == 0)
                        throw new InvalidDataException($"Compute pass '{passDescriptor.Name}' requires a supported compute target.");

                    passes.Add(new WindFxPass { Name = passDescriptor.Name, States = passDescriptor.States.Select(state => new WindFxRenderState { Name = state.Name, Value = state.Value }).ToArray(), Shaders = shaders });
                }

                techniques.Add(new WindFxTechnique { Name = techniqueDescriptor.Name, Fallback = techniqueDescriptor.Fallback, Passes = passes });
            }

            WindFxDocument document = new()
            {
                Name = descriptor.Name,
                SourceHash = sourceHash,
                Parameters = descriptor.Parameters.Select(parameter => new WindFxParameter { Name = parameter.Name, Semantic = parameter.Semantic, Type = parameter.Type, DefaultValue = parameter.DefaultValue }).ToArray(),
                Techniques = techniques
            };
            SelectedTarget?.ValidateDocument(document, descriptorPath);
            return WindFxDocument.Write(document);
        }

        public static bool HasSourceHash(ReadOnlyMemory<byte> data, string sourceHash)
        {
            return WindFxDocument.TryRead(data, out WindFxDocument? document, out _) && string.Equals(document.SourceHash, sourceHash, StringComparison.OrdinalIgnoreCase);
        }

        private static WindFxTargetDescriptor? CreateComputeTarget(WindFxTargetDescriptor target, string backendName)
        {
            var native = NativeTargets.FirstOrDefault(t => t.MatchesBackend(backendName));
            if (native != null) return native.ComputeTarget(target);
            string backend = backendName.ToLowerInvariant();
            var (format, compilerTarget, profile, minimum, codeKind) = backend switch
            {
                "d3d11" => ("dxbc", "dxbc", "sm_5_0", 1100u, WindFxShaderCodeKind.Binary),
                "d3d12" => ("dxil", "dxil", "sm_6_0", 1200u, WindFxShaderCodeKind.Binary),
                "vulkan" => ("spirv", "spirv", "spirv_1_0", 100u, WindFxShaderCodeKind.Binary),
                "metal" => ("msl", "metal", "-", 200u, WindFxShaderCodeKind.Source),
                "webgpu" => ("wgsl", "wgsl", "-", 100u, WindFxShaderCodeKind.Source),
                "opengl" => ("glsl", "glsl", "glsl_450", 430u, WindFxShaderCodeKind.Source),
                "opengles" => ("glsl-es", "glsl", "glsl_450", 310u, WindFxShaderCodeKind.Source),
                _ => (string.Empty, string.Empty, string.Empty, 0u, WindFxShaderCodeKind.Binary)
            };
            if (backend == "d3d12" && target.Profile.StartsWith("sm_6_", StringComparison.OrdinalIgnoreCase))
                profile = target.Profile.ToLowerInvariant();
            minimum = Math.Max(minimum, target.MinimumApiVersion);
            if (format.Length == 0 || (target.MaximumApiVersion != 0 && target.MaximumApiVersion < minimum))
                return null;
            return new()
            {
                Backend = backend,
                Compiler = "slang",
                Target = compilerTarget,
                Profile = backend switch
                {
                    "opengl" => "glsl_430",
                    "opengles" => "essl_310",
                    _ => profile == "-" ? string.Empty : profile
                },
                CompileProfile = profile,
                Format = format,
                CodeKind = codeKind,
                MinimumApiVersion = minimum,
                MaximumApiVersion = target.MaximumApiVersion,
                Arguments = target.Arguments
            };
        }

        // Scope the cache to one descriptor build. Multiple passes can share a
        // vertex entry, and several targets can consume identical SPIR-V. Always
        // include ordered arguments (entry, stage, profile, defines, includes).
        internal sealed class SlangSource(string path, string text)
        {
            internal string Path => path;
            internal string Text => text;
            private readonly Dictionary<string, (byte[] Data, SlangReflection Reflection)> variants = new(StringComparer.Ordinal);

            internal (byte[] Data, SlangReflection Reflection) Compile(List<string> arguments)
            {
                if (arguments.Any(arg => arg.Contains('\0')))
                    throw new InvalidDataException("A Slang argument contains a null character.");
                string key = string.Join('\0', arguments);
                if (variants.TryGetValue(key, out var result)) return result;
                byte[] bytes = SlangCompiler.CompileWithReflection(text, arguments.ToArray(), out var reflection);
                variants.Add(key, (bytes, reflection));
                return (bytes, reflection);
            }
        }

        private void AddShaderVariant(List<WindFxShader> shaders, WindFxSourceDescriptor descriptor, WindFxPassDescriptor pass, WindFxTargetDescriptor target, string descriptorDirectory, SlangSource source, WindFxShaderStage stage)
        {
            string sourcePath = source.Path;
            string entryPoint = EntryPoint(target, pass, stage);
            var native = CompilerFor(target);
            var copy = CopyTarget(target);
            string copyPath = stage == WindFxShaderStage.Vertex ? target.VertexSource : target.FragmentSource;
            if (copy != null) copyPath = copy.CopyPath(copyPath, entryPoint);
            bool copyTarget = target.Compiler.Equals("copy", StringComparison.OrdinalIgnoreCase);
            bool d3d9Target = target.Compiler.Equals("slang-d3d9", StringComparison.OrdinalIgnoreCase);
            bool hlslccTarget = target.Compiler.Equals("slang-hlslcc", StringComparison.OrdinalIgnoreCase);
            bool downlevel = !copyTarget && target.Target.Equals("dxbc", StringComparison.OrdinalIgnoreCase) &&
                target.Profile is "sm_4_0_level_9_1" or "sm_4_0_level_9_3";
            string? variantProfile = native == null ? target.Profile : native.ResolveProfile(target.Profile, stage);
            if (variantProfile == null || d3d9Target && !D3D9ProfileMatchesStage(target.Profile, stage))
            {
                return;
            }

            if (copyTarget ? string.IsNullOrWhiteSpace(copyPath) : string.IsNullOrWhiteSpace(entryPoint))
            {
                return;
            }

            byte[] data;
            IReadOnlyList<WindFxShaderParameter> parameters;
            uint[]? threadGroupSize = null;
            WindFxShader Variant() => new()
            {
                Stage = stage,
                Backend = target.Backend,
                Format = target.Format,
                EntryPoint = entryPoint,
                Profile = variantProfile,
                CodeKind = target.CodeKind,
                MinimumApiVersion = target.MinimumApiVersion,
                MaximumApiVersion = target.MaximumApiVersion,
                Parameters = parameters,
                Data = data,
                ThreadGroupSize = threadGroupSize
            };

            if (copyTarget)
            {
                string resolvedCopyPath = ResolvePath(descriptorDirectory, copyPath);
                data = ReadAllBytes(resolvedCopyPath);
                copy?.ValidateBinary(data, stage, resolvedCopyPath);
                parameters = [];
                if (string.IsNullOrWhiteSpace(entryPoint))
                {
                    entryPoint = stage == WindFxShaderStage.Vertex ? "VSMain" : "PSMain";
                }
            }
            else
            {
                string slangTarget = native?.SlangTarget ?? (d3d9Target || hlslccTarget || downlevel ? "hlsl" : target.Target);
                if (string.IsNullOrWhiteSpace(slangTarget))
                {
                    throw new InvalidDataException($"WindFX target '{target.Backend}' does not specify a Slang target.");
                }

                string stageName = stage switch
                {
                    WindFxShaderStage.Compute => "compute",
                    WindFxShaderStage.Vertex => "vertex",
                    _ => "fragment"
                };
                List<string> arguments = ["-lang", descriptor.Language, "-entry", entryPoint, "-stage", stageName, "-target", slangTarget, "-matrix-layout-row-major", "-O3"];
                if (stage == WindFxShaderStage.Compute && target.Target.Equals("spirv", StringComparison.OrdinalIgnoreCase))
                    arguments.Add("-fvk-use-entrypoint-name");
                // A dotnet-tool shim may live outside the compiler assembly directory.
                // Slang loads downstream native compilers itself, so give it explicit library paths.
                string compilerDirectory = Path.GetDirectoryName(typeof(WindFxResourceCompiler).Assembly.Location)!;
                arguments.AddRange(["-dxc-path", compilerDirectory.Replace('\\', '/'), "-glslang-path", compilerDirectory.Replace('\\', '/')]);
                string compileProfile = native?.CompileProfile ?? (downlevel ? "sm_4_0" : d3d9Target || target.CompileProfile == "-"
                    ? string.Empty : string.IsNullOrWhiteSpace(target.CompileProfile) ? target.Profile : target.CompileProfile);
                if (!string.IsNullOrWhiteSpace(compileProfile))
                {
                    arguments.Add("-profile");
                    arguments.Add(compileProfile);
                }

                foreach (string includeDirectory in CollectIncludeDirectories(sourcePath, source.Text))
                {
                    arguments.Add("-I");
                    arguments.Add(includeDirectory);
                }

                arguments.AddRange(target.Arguments);
                try
                {
                    var (compiled, reflection) = source.Compile(arguments);
                    data = compiled;
                    if (stage == WindFxShaderStage.Compute)
                    {
                        if (target.Target.Equals("spirv", StringComparison.OrdinalIgnoreCase) &&
                            (data.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != 0x00010000))
                            throw new InvalidDataException("The Vulkan backend requires SPIR-V 1.0 compute code.");
                        var entry = reflection.EntryPoints.Single();
                        threadGroupSize = entry.ThreadGroupSize.Select(dimension => checked((uint)dimension)).ToArray();
                        parameters = ConvertComputeParameters(reflection);
                    }
                    else
                    {
                        parameters = native?.Reflect(reflection, descriptor.Parameters) ?? ConvertParameters(reflection, descriptor.Parameters);
                    }

                    if (native != null)
                    {
                        var variants = native.Compile(Variant(), descriptor, shaders);
                        native.ValidateVariants(variants, sourcePath);
                        shaders.AddRange(variants);
                        return;
                    }
                    else if (downlevel)
                    {
                        // Slang emits HLSL and reflection. FXC validates the downlevel restrictions
                        // and writes the 10Level9 program alongside the regular SM4 bytecode.
                        string hlsl = Encoding.UTF8.GetString(NormalizeGeneratedSource(data)).TrimEnd('\0');
                        string profile = (stage == WindFxShaderStage.Vertex ? "vs_" : "ps_") + target.Profile[3..];
                        data = D3DCompiler.Compile(hlsl, entryPoint, Path.GetFileName(sourcePath) + ".hlsl", profile,
                            ShaderFlags.EnableStrictness | ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor).ToArray();
                    }
                    else if (d3d9Target)
                    {
                        data = CompileD3D9Shader(data, entryPoint, target.Profile, sourcePath);
                    }
                    else if (hlslccTarget)
                    {
                        data = CompileHlslccShader(data, entryPoint, stage, target.Profile, sourcePath, parameters);
                    }
                    else if (target.CodeKind == WindFxShaderCodeKind.Source)
                    {
                        data = NormalizeGeneratedSource(data);
                        if (target.Format.Equals("glsl", StringComparison.OrdinalIgnoreCase) || target.Format.Equals("glsl-es", StringComparison.OrdinalIgnoreCase))
                        {
                            bool es = target.Format.Equals("glsl-es", StringComparison.OrdinalIgnoreCase);
                            data = stage == WindFxShaderStage.Compute ? NormalizeComputeGlsl(data, es) : NormalizeGlslSource(data, es);
                            if (stage == WindFxShaderStage.Compute)
                                entryPoint = "main";
                        }
                    }
                }
                catch (Exception exception)
                {
                    throw new InvalidDataException($"Failed to compile {descriptor.Name}/{pass.Name}/{target.Backend}/{stage} ({entryPoint}): {exception.Message}", exception);
                }
            }

            if (!copyTarget && target.Backend.Equals("metal", StringComparison.OrdinalIgnoreCase) &&
                target.Format.Equals("msl", StringComparison.OrdinalIgnoreCase) && target.CodeKind == WindFxShaderCodeKind.Source)
                shaders.AddRange(MetalVariants(Variant()));
            else
                shaders.Add(Variant());
        }

        private static byte[] NormalizeComputeGlsl(ReadOnlySpan<byte> data, bool es)
        {
            string source = Encoding.UTF8.GetString(data);
            int headerEnd = source.IndexOf('\n');
            if (headerEnd < 0 || !source.StartsWith("#version ", StringComparison.Ordinal))
                throw new InvalidDataException("Slang emitted compute GLSL without a #version line.");
            string header = es
                ? $"#version 310 es\n{GlslEsDefaultPrecision}\nprecision highp image2D;"
                : "#version 430 core";
            return Encoding.UTF8.GetBytes(header + source[headerEnd..]);
        }

        private static IReadOnlyList<WindFxShaderParameter> ConvertComputeParameters(SlangReflection reflection)
        {
            List<WindFxShaderParameter> result = [];
            var entryParameters = (reflection.EntryPoints.Single().Parameters ?? [])
                .Where(parameter => parameter.Bindings.Any() || string.IsNullOrEmpty(parameter.SemanticName));
            foreach (SlangParameter parameter in reflection.Parameters.Concat(entryParameters))
            {
                var binding = parameter.Bindings.SingleOrDefault(value => value.Kind is SlangParameterCategory.ConstantBuffer or
                    SlangParameterCategory.DescriptorTableSlot or SlangParameterCategory.ShaderResource or SlangParameterCategory.UnorderedAccess)
                    ?? throw new InvalidDataException($"Cannot reflect the binding for compute parameter '{parameter.Name}'.");
                WindFxParameterType kind;
                int size;
                if (parameter.Type.ConstantBuffer is { } constant)
                {
                    kind = WindFxParameterType.ConstantBuffer;
                    var layout = constant.ElementVarLayout?.Bindings.Single(value => value.Kind == SlangParameterCategory.Uniform)
                        ?? throw new InvalidDataException($"Cannot reflect the layout of '{parameter.Name}'.");
                    size = checked((int)layout.Size);
                }
                else if (parameter.Type.Resource is { BaseShape: SlangResourceShape.StructuredBuffer } buffer &&
                         buffer.Access is SlangResourceAccess.Read or SlangResourceAccess.ReadWrite)
                {
                    kind = buffer.Access == SlangResourceAccess.Read ? WindFxParameterType.StorageBuffer : WindFxParameterType.ReadWriteStorageBuffer;
                    var layout = buffer.ResultType?.Sizes.Single(value => value.Kind == SlangParameterCategory.Uniform)
                        ?? throw new InvalidDataException($"Cannot reflect the element layout of '{parameter.Name}'.");
                    size = checked((int)((layout.Value + layout.Alignment - 1) / layout.Alignment * layout.Alignment));
                }
                else if (parameter.Type.Resource is { BaseShape: SlangResourceShape.Texture2D, Access: SlangResourceAccess.ReadWrite or SlangResourceAccess.Write, Array: false, Multisample: false } &&
                         string.Equals(parameter.Format, "rgba8", StringComparison.OrdinalIgnoreCase))
                {
                    kind = WindFxParameterType.StorageImageRgba8;
                    size = 0;
                }
                else
                {
                    throw new InvalidDataException($"Unsupported compute resource '{parameter.Name}'.");
                }

                result.Add(new WindFxShaderParameter
                {
                    Name = parameter.Name ?? string.Empty,
                    Type = kind,
                    Binding = checked((int)binding.Index),
                    Space = checked((int)binding.Space),
                    Size = size,
                    WriteOnly = kind == WindFxParameterType.StorageImageRgba8 && parameter.Type.Resource!.Access == SlangResourceAccess.Write
                });
            }

            return result;
        }

        private static bool D3D9ProfileMatchesStage(string profile, WindFxShaderStage stage)
        {
            return stage switch
            {
                WindFxShaderStage.Vertex => profile.StartsWith("vs_", StringComparison.OrdinalIgnoreCase),
                WindFxShaderStage.Fragment => profile.StartsWith("ps_", StringComparison.OrdinalIgnoreCase),
                _ => false
            };
        }

        private static byte[] CompileD3D9Shader(ReadOnlySpan<byte> generatedHlsl, string entryPoint, string profile, string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(profile))
            {
                throw new InvalidDataException("A slang-d3d9 WindFX target requires a D3D9 shader profile.");
            }

            string hlsl = Encoding.UTF8.GetString(NormalizeGeneratedSource(generatedHlsl)).TrimEnd('\0');
            ReadOnlyMemory<byte> bytecode = D3DCompiler.Compile(hlsl, entryPoint, Path.GetFileName(sourcePath) + ".hlsl", profile, ShaderFlags.EnableStrictness | ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor);
            return bytecode.ToArray();
        }

        private static byte[] CompileHlslccShader(ReadOnlySpan<byte> generatedHlsl, string entryPoint, WindFxShaderStage stage, string profile, string sourcePath, IReadOnlyList<WindFxShaderParameter> parameters)
        {
            if (profile is not ("glsl_150" or "essl_100" or "essl_300"))
            {
                throw new InvalidDataException("A slang-hlslcc WindFX target requires profile glsl_150, essl_100, or essl_300.");
            }

            string hlsl = Encoding.UTF8.GetString(NormalizeGeneratedSource(generatedHlsl)).TrimEnd('\0');
            string shaderModel = stage == WindFxShaderStage.Vertex ? "vs_5_0" : "ps_5_0";
            ReadOnlyMemory<byte> dxbc = D3DCompiler.Compile(hlsl, entryPoint, Path.GetFileName(sourcePath) + ".hlsl", shaderModel, ShaderFlags.EnableStrictness | ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor);
            string toolPath = Environment.GetEnvironmentVariable("WINDENGINE_HLSLCC_PATH") ?? Path.Combine(Path.GetDirectoryName(typeof(WindFxResourceCompiler).Assembly.Location)!, "Hlslcc.exe");
            if (!File.Exists(toolPath))
            {
                throw new FileNotFoundException("Hlslcc.exe was not found in the WindEngine shader compiler package. Set WINDENGINE_HLSLCC_PATH to an explicit tool path.", toolPath);
            }

            string temporaryDirectory = Path.Combine(Path.GetTempPath(), "windengine-windfx-hlslcc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryDirectory);
            string inputPath = Path.Combine(temporaryDirectory, "shader.dxbc");
            string outputPath = Path.Combine(temporaryDirectory, "shader.glsl");
            try
            {
                File.WriteAllBytes(inputPath, dxbc.ToArray());
                ProcessStartInfo startInfo = new(toolPath)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                startInfo.ArgumentList.Add(profile);
                startInfo.ArgumentList.Add(inputPath);
                startInfo.ArgumentList.Add(outputPath);
                using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start Hlslcc.exe.");
                string standardOutput = process.StandardOutput.ReadToEnd();
                string standardError = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || !File.Exists(outputPath))
                {
                    string diagnostics = string.Join(Environment.NewLine, new[] { standardOutput.Trim(), standardError.Trim() }.Where(value => !string.IsNullOrWhiteSpace(value)));
                    throw new InvalidDataException($"HLSLcc failed with exit code {process.ExitCode}: {diagnostics}");
                }

                byte[] source = NormalizeGeneratedSource(File.ReadAllBytes(outputPath));
                return NormalizeHlslccSource(source, profile, parameters);
            }
            finally
            {
                Directory.Delete(temporaryDirectory, true);
            }
        }

        private static byte[] NormalizeHlslccSource(ReadOnlySpan<byte> data, string profile, IReadOnlyList<WindFxShaderParameter> parameters)
        {
            string source = Encoding.UTF8.GetString(data).Replace("\r\n", "\n", StringComparison.Ordinal);
            Dictionary<string, string> uniformStructs = new(StringComparer.Ordinal);
            Dictionary<string, List<WindFxShaderParameter>> uniformStructParameters = new(StringComparer.Ordinal);
            foreach (WindFxShaderParameter parameter in parameters)
            {
                if (parameter.Offset < 0 || parameter.Size <= 0)
                {
                    continue;
                }

                Match member = Regex.Match(source, @"\b(?<instance>[A-Za-z_][A-Za-z0-9_]*)\." + Regex.Escape(parameter.Name) + @"(?:_[0-9]+)?\b", RegexOptions.CultureInvariant);
                if (!member.Success)
                {
                    continue;
                }

                string instanceName = member.Groups["instance"].Value;
                Match uniform = Regex.Match(source, @"\buniform\s+(?<type>[A-Za-z_][A-Za-z0-9_]*)\s+" + Regex.Escape(instanceName) + @"\s*;", RegexOptions.CultureInvariant);
                if (uniform.Success)
                {
                    uniformStructs[instanceName] = uniform.Groups["type"].Value;
                    if (!uniformStructParameters.TryGetValue(instanceName, out List<WindFxShaderParameter>? structParameters))
                    {
                        structParameters = [];
                        uniformStructParameters.Add(instanceName, structParameters);
                    }

                    structParameters.Add(parameter);
                }

                source = Regex.Replace(source, @"\b" + Regex.Escape(instanceName) + @"\." + Regex.Escape(parameter.Name) + @"(?:_[0-9]+)?\b", parameter.Name, RegexOptions.CultureInvariant);
            }

            foreach ((string instanceName, string typeName) in uniformStructs)
            {
                List<WindFxShaderParameter> structParameters = uniformStructParameters[instanceName];
                if (Regex.IsMatch(source, @"\b" + Regex.Escape(instanceName) + @"\.", RegexOptions.CultureInvariant))
                {
                    throw new InvalidDataException($"HLSLcc emitted an undeclared WindFX parameter in uniform block '{instanceName}'.");
                }

                string declarations = string.Join('\n', structParameters.Select(parameter => $"uniform {GetGlslUniformType(parameter.Type)} {parameter.Name};"));
                string pattern = @"struct\s+" + Regex.Escape(typeName) + @"\s*\{[\s\S]*?\}\s*;\s*" + @"uniform\s+" + Regex.Escape(typeName) + @"\s+" + Regex.Escape(instanceName) + @"\s*;";
                source = Regex.Replace(source, pattern, declarations, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }

            foreach (WindFxShaderParameter parameter in parameters.Where(parameter => parameter.Type is WindFxParameterType.Texture or WindFxParameterType.Sampler))
            {
                Match combinedSampler = Regex.Match(source, @"\b" + Regex.Escape(parameter.Name) + @"[A-Za-z0-9_]*TEX_with_SMP[A-Za-z0-9_]*\b", RegexOptions.CultureInvariant);
                if (combinedSampler.Success)
                {
                    source = Regex.Replace(source, @"\b" + Regex.Escape(combinedSampler.Value) + @"\b", parameter.Name, RegexOptions.CultureInvariant);
                }

                string unusedSamplerPattern = @"(?m)^[ \t]*uniform\s+(?:(?:lowp|mediump|highp)\s+)?sampler[A-Za-z0-9_]*\s+" + @"(?<name>" + Regex.Escape(parameter.Name) + @"_[A-Za-z0-9_]+)\s*;[ \t]*\n?";
                source = Regex.Replace(source, unusedSamplerPattern, match => Regex.Matches(source, @"\b" + Regex.Escape(match.Groups["name"].Value) + @"\b", RegexOptions.CultureInvariant).Count == 1 ? string.Empty : match.Value, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }

            if (profile.Equals("essl_100", StringComparison.OrdinalIgnoreCase))
            {
                if (Regex.IsMatch(source, @"\bgl_FragData\s*\[\s*[1-9]", RegexOptions.CultureInvariant))
                {
                    if (!source.Contains("#extension GL_EXT_draw_buffers", StringComparison.Ordinal))
                    {
                        int versionEnd = source.StartsWith("#version", StringComparison.Ordinal) ? source.IndexOf('\n') + 1 : 0;
                        source = source.Insert(versionEnd, "#extension GL_EXT_draw_buffers : require\n");
                    }
                }
                else source = source.Replace("gl_FragData[0]", "gl_FragColor", StringComparison.Ordinal);
            }

            return Encoding.UTF8.GetBytes(source);
        }

        private static string GetGlslUniformType(WindFxParameterType type)
        {
            return type switch
            {
                WindFxParameterType.Float => "float",
                WindFxParameterType.Int => "int",
                WindFxParameterType.Vector2 => "vec2",
                WindFxParameterType.Vector3 => "vec3",
                WindFxParameterType.Vector4 => "vec4",
                WindFxParameterType.Matrix4x4 => "mat4",
                _ => throw new InvalidDataException($"WindFX parameter type {type} cannot be emitted as a GLSL uniform.")
            };
        }

        private static IReadOnlyList<WindFxShaderParameter> ConvertParameters(SlangReflection reflection, IReadOnlyList<WindFxSourceParameter> declaredParameters)
        {
            List<WindFxShaderParameter> result = [];
            if (reflection?.Parameters != null)
            {
                foreach (SlangParameter parameter in reflection.Parameters)
                {
                    if (!TryConvertParameterType(parameter.Type, out WindFxParameterType type))
                    {
                        continue;
                    }

                    // Global reflection describes register assignments. Only per-entry reflection has a used bit.
                    SlangBinding? binding = parameter.Bindings?.FirstOrDefault(value => value.Used);
                    if (binding == null && type is WindFxParameterType.Texture or WindFxParameterType.Sampler)
                        binding = parameter.Bindings?.FirstOrDefault();
                    result.Add(new WindFxShaderParameter { Name = parameter.Name ?? string.Empty, Semantic = parameter.SemanticName ?? string.Empty, Type = type, Binding = binding == null ? -1 : checked((int)binding.Index), Space = binding == null ? 0 : checked((int)binding.Space), Offset = binding == null ? -1 : checked((int)binding.Offset), Size = binding == null ? 0 : checked((int)binding.Size) });
                }
            }

            HashSet<string> reflectedNames = result.Select(parameter => parameter.Name).ToHashSet(StringComparer.Ordinal);
            int offset = 0;
            foreach (WindFxSourceParameter parameter in declaredParameters)
            {
                int componentCount = RenderEffectParameterLayout.GetComponentCount(parameter.Type);
                if (componentCount == 0)
                {
                    continue;
                }

                int registerOffset = offset & 3;
                if (componentCount > 4 || registerOffset + componentCount > 4)
                {
                    offset = (offset + 3) & ~3;
                }

                if (!reflectedNames.Contains(parameter.Name))
                {
                    result.Add(new WindFxShaderParameter { Name = parameter.Name, Semantic = parameter.Semantic, Type = parameter.Type, Binding = -1, Offset = checked(offset * sizeof(float)), Size = checked(componentCount * sizeof(float)) });
                }

                offset += componentCount;
            }

            return result;
        }

        private static byte[] NormalizeGlslSource(ReadOnlySpan<byte> data, bool esProfile)
        {
            string source = Encoding.UTF8.GetString(data).Replace("\r\n", "\n");
            int firstLineEnd = source.IndexOf('\n');
            if (firstLineEnd < 0 || !source.StartsWith("#version ", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Slang emitted GLSL without a #version line.");
            }

            string header = esProfile ? $"#version 300 es\n{GlslEsDefaultPrecision}" : "#version 330 core";
            source = header + source[firstLineEnd..];
            source = source.Replace("layout(column_major) uniform;\n", string.Empty, StringComparison.Ordinal);
            source = source.Replace("layout(column_major) buffer;\n", string.Empty, StringComparison.Ordinal);
            source = Regex.Replace(source, @"layout\(binding\s*=\s*\d+\)\s*\n(?=uniform\s+sampler)", string.Empty, RegexOptions.CultureInvariant);
            return Encoding.UTF8.GetBytes(source);
        }

        private static byte[] NormalizeGeneratedSource(ReadOnlySpan<byte> data)
        {
            string source = Encoding.UTF8.GetString(data).Replace("\r\n", "\n");
            source = Regex.Replace(source, "(?m)(#line[\\t ]+[0-9]+[\\t ]+\")[^\"\\r\\n]*\\.tmp\\.slang(\")", "$1WindFxSource.slang$2", RegexOptions.CultureInvariant);
            return Encoding.UTF8.GetBytes(source);
        }

        private static bool TryConvertParameterType(SlangType type, out WindFxParameterType result)
        {
            result = WindFxParameterType.Float;
            if (type == null)
            {
                return false;
            }

            switch (type.Kind)
            {
                case SlangTypeKind.Scalar:
                    if (type.Scalar == null)
                    {
                        return false;
                    }

                    result = type.Scalar.ScalarType is SlangScalarType.Float16 or SlangScalarType.Float32 or SlangScalarType.Float64 ? WindFxParameterType.Float : WindFxParameterType.Int;
                    return true;
                case SlangTypeKind.Vector:
                    if (type.Vector == null)
                    {
                        return false;
                    }

                    result = type.Vector.ElementCount switch
                    {
                        2 => WindFxParameterType.Vector2,
                        3 => WindFxParameterType.Vector3,
                        _ => WindFxParameterType.Vector4
                    };
                    return true;
                case SlangTypeKind.Matrix:
                    result = WindFxParameterType.Matrix4x4;
                    return true;
                case SlangTypeKind.Resource:
                    result = WindFxParameterType.Texture;
                    return true;
                case SlangTypeKind.SamplerState:
                    result = WindFxParameterType.Sampler;
                    return true;
                default:
                    return false;
            }
        }

        private WindFxSourceDescriptor ReadDescriptor(string descriptorPath, out byte[] bytes)
        {
            bytes = ReadAllBytes(descriptorPath);
            var descriptor = JsonSerializer.Deserialize(bytes, WindFxCompilerJsonContext.Default.WindFxSourceDescriptor)
                ?? throw new InvalidDataException("WindFX source descriptor is empty: " + descriptorPath);
            if (SelectedTarget != null)
            {
                descriptor.Targets.RemoveAll(target => !SelectedTarget.MatchesBackend(target.Backend));
                foreach (var target in descriptor.Targets) SelectedTarget.SelectDescriptor(target);
                if (descriptor.Targets.Count == 0) descriptor.Targets.Add(SelectedTarget.DefaultDescriptor());
            }
            return descriptor;
        }

        private SortedDictionary<string, byte[]> CollectDependencies(string descriptorPath, WindFxSourceDescriptor descriptor)
        {
            SortedDictionary<string, byte[]> dependencies = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
            string descriptorDirectory = GetParentPath(descriptorPath);
            foreach (string source in descriptor.Techniques.SelectMany(technique => technique.Passes).Select(pass => string.IsNullOrWhiteSpace(pass.Source) ? descriptor.Source : pass.Source).Where(source => !string.IsNullOrWhiteSpace(source)))
            {
                string logicalPath = NormalizeLogicalPath(source);
                CollectSourceDependency(ResolvePath(descriptorDirectory, source), logicalPath, dependencies, visited);
            }

            foreach (WindFxTargetDescriptor target in descriptor.Targets)
            {
                if (!target.Compiler.Equals("copy", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (string source in CopySources(target, descriptor))
                {
                    if (!string.IsNullOrWhiteSpace(source))
                    {
                        string path = ResolvePath(descriptorDirectory, source);
                        byte[] data = ReadAllBytes(path);
                        dependencies[NormalizeLogicalPath(source)] = target.CodeKind == WindFxShaderCodeKind.Source ? NormalizeTextForHash(data) : data;
                    }
                }
            }

            return dependencies;
        }

        private void CollectSourceDependency(string sourcePath, string logicalPath, SortedDictionary<string, byte[]> dependencies, HashSet<string> visited)
        {
            if (!visited.Add(logicalPath))
            {
                return;
            }

            byte[] data = ReadAllBytes(sourcePath);
            dependencies[logicalPath] = NormalizeTextForHash(data);
            string text = Encoding.UTF8.GetString(data);
            string parent = GetParentPath(sourcePath);
            string logicalParent = GetLogicalParent(logicalPath);
            foreach (Match match in IncludeRegex().Matches(text))
            {
                string include = match.Groups[1].Value;
                CollectSourceDependency(ResolvePath(parent, include), NormalizeLogicalPath(string.IsNullOrEmpty(logicalParent) ? include : logicalParent + "/" + include), dependencies, visited);
            }
        }

        private IEnumerable<string> CollectIncludeDirectories(string sourcePath, string sourceText)
        {
            HashSet<string> directories = new(StringComparer.OrdinalIgnoreCase)
            {
                GetParentPath(sourcePath)
            };
            foreach (Match match in IncludeRegex().Matches(sourceText))
            {
                string includePath = ResolvePath(GetParentPath(sourcePath), match.Groups[1].Value);
                directories.Add(GetParentPath(includePath));
            }

            return directories;
        }

        private static void ValidateDescriptor(WindFxSourceDescriptor descriptor, string descriptorPath)
        {
            if (string.IsNullOrWhiteSpace(descriptor.Name) || descriptor.Techniques.Count == 0 || descriptor.Targets.Count == 0)
            {
                throw new InvalidDataException("WindFX descriptor requires Name, Techniques, and Targets: " + descriptorPath);
            }

            if (!descriptor.Techniques.Any(technique => technique.Name.Equals("Default", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException("WindFX descriptor requires a Default technique: " + descriptorPath);
            }

            foreach (var technique in descriptor.Techniques)
                foreach (var pass in technique.Passes)
                    if (pass.IsCompute &&
                        (!string.IsNullOrWhiteSpace(pass.VertexEntry) || !string.IsNullOrWhiteSpace(pass.FragmentEntry) || pass.States.Count != 0))
                        throw new InvalidDataException($"Compute pass '{pass.Name}' cannot declare graphics stages or render states.");

            foreach (WindFxTargetDescriptor target in descriptor.Targets)
            {
                if (string.IsNullOrWhiteSpace(target.Backend) || string.IsNullOrWhiteSpace(target.Format))
                {
                    throw new InvalidDataException("Every WindFX target requires Backend and Format: " + descriptorPath);
                }

                (CompilerFor(target) ?? CopyTarget(target))?.Validate(target, descriptor);

                if (target.Compiler.Equals("copy", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(target.VertexSource) && string.IsNullOrWhiteSpace(target.FragmentSource))
                {
                    throw new InvalidDataException("A copied WindFX target requires VertexSource or FragmentSource: " + target.Backend);
                }
            }
        }

        private string ResolvePath(string parent, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidDataException("WindFX source path is empty.");
            }

            if (Path.IsPathRooted(path))
            {
                throw new InvalidDataException("WindFX source dependencies must use relative paths: " + path);
            }

            return Path.Combine(parent, path);
        }

        private static string NormalizeLogicalPath(string path)
        {
            List<string> segments = [];
            foreach (string segment in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment == ".")
                {
                    continue;
                }

                if (segment == ".." && segments.Count > 0 && segments[^1] != "..")
                {
                    segments.RemoveAt(segments.Count - 1);
                }
                else
                {
                    segments.Add(segment);
                }
            }

            return string.Join('/', segments);
        }

        private static string GetLogicalParent(string path)
        {
            int separator = path.LastIndexOf('/');
            return separator < 0 ? string.Empty : path[..separator];
        }

        private string GetParentPath(string path)
        {
            return Path.GetDirectoryName(path) ?? string.Empty;
        }

        internal Action<string>? InputRead { get; init; }

        private byte[] ReadAllBytes(string path)
        {
            InputRead?.Invoke(path);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("WindFX source dependency was not found.", path);
            }

            using Stream stream = File.OpenRead(path);
            using MemoryStream memory = new();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        private string ReadAllText(string path)
        {
            return Encoding.UTF8.GetString(ReadAllBytes(path));
        }

        private static byte[] NormalizeTextForHash(ReadOnlySpan<byte> data)
        {
            string text = Encoding.UTF8.GetString(data);
            text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
            return Encoding.UTF8.GetBytes(text);
        }

        private static void AppendHashValue(IncrementalHash hash, string name, ReadOnlySpan<byte> data)
        {
            byte[] nameBytes = Encoding.UTF8.GetBytes(name.Replace('\\', '/').ToLowerInvariant());
            // Keep the historical little-endian hash framing on every host.
            Span<byte> length = stackalloc byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(length, nameBytes.Length);
            hash.AppendData(length);
            hash.AppendData(nameBytes);
            BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
            hash.AppendData(length);
            hash.AppendData(data);
        }

        [GeneratedRegex("^[\\t ]*#[\\t ]*include[\\t ]*[\\\"<]([^\\\">]+)[\\\">]", RegexOptions.Multiline)]
        private static partial Regex IncludeRegex();
    }

    internal sealed class WindFxSourceDescriptor
    {
        public string Name { get; set; } = string.Empty;
        public string Language { get; set; } = "slang";
        public string Source { get; set; } = string.Empty;
        public List<WindFxSourceParameter> Parameters { get; set; } = [];
        public List<WindFxTechniqueDescriptor> Techniques { get; set; } = [];
        public List<WindFxTargetDescriptor> Targets { get; set; } = [];
    }

    internal sealed class WindFxSourceParameter
    {
        public string Name { get; set; } = string.Empty;
        public string Semantic { get; set; } = string.Empty;
        public WindFxParameterType Type { get; set; }
        public float[] DefaultValue { get; set; } = [];
    }

    internal sealed class WindFxTechniqueDescriptor
    {
        public string Name { get; set; } = string.Empty;
        public string Fallback { get; set; } = string.Empty;
        public List<WindFxPassDescriptor> Passes { get; set; } = [];
    }

    internal sealed class WindFxPassDescriptor
    {
        public string Name { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string VertexEntry { get; set; } = string.Empty;
        public string FragmentEntry { get; set; } = string.Empty;
        public string ComputeEntry { get; set; } = string.Empty;
        [JsonIgnore]
        public bool IsCompute => !string.IsNullOrWhiteSpace(ComputeEntry);
        public List<WindFxStateDescriptor> States { get; set; } = [];
    }

    internal sealed class WindFxStateDescriptor
    {
        public string Name { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }

    internal sealed class WindFxTargetDescriptor
    {
        public string Backend { get; set; } = string.Empty;
        public string Format { get; set; } = string.Empty;
        public string Compiler { get; set; } = "slang";
        public string Target { get; set; } = string.Empty;
        public string Profile { get; set; } = string.Empty;
        public string CompileProfile { get; set; } = string.Empty;
        public string VertexEntry { get; set; } = string.Empty;
        public string FragmentEntry { get; set; } = string.Empty;
        public WindFxShaderCodeKind CodeKind { get; set; }
        public uint MinimumApiVersion { get; set; }
        public uint MaximumApiVersion { get; set; }
        public string VertexSource { get; set; } = string.Empty;
        public string FragmentSource { get; set; } = string.Empty;
        public List<string> Arguments { get; set; } = [];
    }

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, GenerationMode = JsonSourceGenerationMode.Metadata, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(WindFxSourceDescriptor))]
    internal partial class WindFxCompilerJsonContext : JsonSerializerContext
    {
    }
}
