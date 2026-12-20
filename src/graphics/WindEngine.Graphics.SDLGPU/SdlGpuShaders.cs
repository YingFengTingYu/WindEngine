using System.Text;
using SDL;
using static SDL.SDL3;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    internal sealed unsafe partial class SdlGpuShaders : IDisposable
    {
        private readonly SDL_GPUDevice* device;
        private readonly SDL_GPUShaderFormat format;
        internal string FormatName { get; }
        private readonly Dictionary<(string, RenderEffectProgram Program), Shader> shaders = [];

        internal readonly record struct Constant(int Source, int Destination, int Count);
        internal readonly record struct Shader(nint Handle, uint Uniforms, int[] Slots, Constant[] Constants)
        {
            internal void Pack(in RenderEffectParameterSnapshot source, out RenderEffectParameterSnapshot target)
            {
                target = source;
                foreach (var copy in Constants)
                {
                    source.AsReadOnlySpan().Slice(copy.Source, copy.Count).CopyTo(target.AsSpan()[copy.Destination..]);
                }
            }
        }

        internal SdlGpuShaders(SDL_GPUDevice* device)
        {
            this.device = device;
            var formats = SDL_GetGPUShaderFormats(device);
            if ((formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV) != 0)
            {
                format = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV;
                FormatName = "spirv";
            }
            else if ((formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL) != 0)
            {
                format = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_DXIL;
                FormatName = "dxil";
            }
            else if ((formats & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL) != 0)
            {
                format = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_MSL;
                FormatName = "msl";
            }
            else throw new NotSupportedException($"Unsupported SDL GPU shader formats: {formats}.");
        }

        internal bool Matches(WindFxShader shader) =>
            shader.Backend.Equals("sdlgpu", StringComparison.OrdinalIgnoreCase) &&
            shader.Format.Equals(FormatName, StringComparison.OrdinalIgnoreCase) &&
            shader.CodeKind == (FormatName == "msl" ? WindFxShaderCodeKind.Source : WindFxShaderCodeKind.Binary);

        // WindFX snapshots pack values into float registers. SDL GPU shaders use the
        // reflected SPIR-V block layout, with native integers and std140 padding.
        private static Constant[] ConstantCopies(WindFxShader shader, bool native)
        {
            List<Constant> copies = [];
            int index = 0;
            foreach (var p in shader.Parameters)
            {
                int count = RenderEffectParameterLayout.GetComponentCount(p.Type);
                if (count == 0) continue;
                if ((index & 3) + count > 4) index = (index + 3) & ~3;
                int source = native ? index : p.Offset / 4;
                index += count;
                if (p.Offset == -1) continue;
                if (p.Offset < 0 || (p.Offset & 3) != 0 || p.Offset / 4 > RenderEffectParameterSnapshot.Capacity - count ||
                    source > RenderEffectParameterSnapshot.Capacity - count)
                    throw new InvalidDataException($"Invalid SDL GPU constant offset for '{p.Name}'.");
                if (source != p.Offset / 4)
                    copies.Add(new(source, p.Offset / 4, count));
            }
            return copies.ToArray();
        }

        internal Shader Get(string name, RenderEffectProgram program, bool vertex)
        {
            if (shaders.TryGetValue((name, program), out Shader result)) return result;
            var source = vertex ? program?.Vertex : program?.Fragment;

            ReadOnlySpan<byte> bytes;
            uint uniforms;
            int[] slots;
            string entryPoint;
            bool legacy = source != null && !Matches(source);
            if (source == null)
            {
                string extension = FormatName == "spirv" ? "spv" : FormatName;
                using Stream stream = typeof(SdlGpuShaders).Assembly.GetManifestResourceStream($"WindEngine.Graphics.SDLGPU.Shaders.{name}.{extension}")
                    ?? throw new InvalidOperationException($"Missing shader {name}.{extension}.");
                byte[] data = new byte[stream.Length];
                stream.ReadExactly(data);
                bytes = data;
                entryPoint = FormatName == "msl" ? "main0" : "main";
                uniforms = name.StartsWith("Batch", StringComparison.Ordinal) ? 0u : name == "SkinnedMesh.vert" ? 2u : 1u;
                slots = vertex ? [] : [0];
            }
            else if (legacy)
            {
                byte[] data = source.Data.ToArray();
                (uniforms, slots) = RemapGraphics(data, vertex);
                bytes = data;
                entryPoint = "main";
            }
            else
            {
                bytes = source.Data.Span;
                entryPoint = source.EntryPoint;
                uniforms = (uint)source.Parameters.Count(p => p.Type == WindFxParameterType.ConstantBuffer);
                slots = source.Parameters.Where(p => p.Type == WindFxParameterType.Texture).Select(p => p.Binding).ToArray();
                if (uniforms > 1 || vertex && slots.Length != 0 || slots.Length > RenderEffectPass.DefaultTextureSlotCount ||
                    slots.Any(slot => (uint)slot >= RenderEffectPass.DefaultTextureSlotCount) || slots.Distinct().Count() != slots.Length)
                    throw new InvalidDataException("Invalid SDL GPU graphics bindings.");
            }

            Constant[] constants = source == null || uniforms == 0 ? [] : ConstantCopies(source, !legacy);
            if (!legacy && FormatName == "msl") bytes = Terminate(bytes);
            fixed (byte* code = bytes, entry = Encoding.UTF8.GetBytes(entryPoint + "\0"))
            {
                SDL_GPUShader* shader;
                if (legacy && RequiresConversion())
                {
                    SpirvInfo info = new() { Code = code, Length = (nuint)bytes.Length, Entry = entry, Stage = vertex ? 0 : 1 };
                    uint* resources = stackalloc uint[4] { (uint)slots.Length, 0, 0, uniforms };
                    shader = SDL_ShaderCross_CompileGraphicsShaderFromSPIRV(device, &info, resources, 0);
                }
                else
                {
                    SDL_GPUShaderCreateInfo info = new()
                    {
                        code = code,
                        code_size = (nuint)bytes.Length,
                        entrypoint = entry,
                        stage = vertex ? SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX : SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT,
                        format = format,
                        num_samplers = (uint)slots.Length,
                        num_uniform_buffers = uniforms
                    };
                    shader = SDL_CreateGPUShader(device, &info);
                }
                if (shader == null) throw SdlGpuGraphicsDriver.Error($"create {name} shader");

                result = new((nint)shader, uniforms, slots, constants);
                shaders.Add((name, program), result);
                return result;
            }
        }

        private static byte[] Terminate(ReadOnlySpan<byte> source)
        {
            byte[] bytes = new byte[source.Length + 1];
            source.CopyTo(bytes);
            return bytes;
        }

        internal SDL_GPUComputePipeline* Compute(WindFxShader shader, uint[] sets, uint[] bindings, uint[] metadata)
        {
            bool legacy = !Matches(shader);
            ReadOnlySpan<byte> bytes = legacy ? RemapCompute(shader, sets, bindings) : shader.Data.Span;
            if (!legacy && FormatName == "msl") bytes = Terminate(bytes);
            fixed (byte* code = bytes, entry = Encoding.UTF8.GetBytes(shader.EntryPoint + "\0"))
            fixed (uint* resources = metadata)
            {
                if (legacy && RequiresConversion())
                {
                    SpirvInfo info = new() { Code = code, Length = (nuint)bytes.Length, Entry = entry, Stage = 2 };
                    return SDL_ShaderCross_CompileComputePipelineFromSPIRV(device, &info, resources, 0);
                }
                SDL_GPUComputePipelineCreateInfo native = new()
                {
                    code = code,
                    code_size = (nuint)bytes.Length,
                    entrypoint = entry,
                    format = format,
                    num_readonly_storage_buffers = metadata[2],
                    num_readwrite_storage_textures = metadata[3],
                    num_readwrite_storage_buffers = metadata[4],
                    num_uniform_buffers = metadata[5],
                    threadcount_x = metadata[6],
                    threadcount_y = metadata[7],
                    threadcount_z = metadata[8]
                };
                return SDL_CreateGPUComputePipeline(device, &native);
            }
        }

        internal void CollectEffectPrograms() =>
            RenderEffectPrograms.Collect(shaders, static key => key.Program,
                shader => SDL_ReleaseGPUShader(device, (SDL_GPUShader*)shader.Handle));

        public void Dispose()
        {
            foreach (Shader shader in shaders.Values)
                SDL_ReleaseGPUShader(device, (SDL_GPUShader*)shader.Handle);
            if (cross) SDL_ShaderCross_Quit();
        }
    }
}
