using System.Runtime.InteropServices;
using System.Text;
using SDL;
using static SDL.SDL3;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    // WindFX already ships Slang SPIR-V. SDL reserves separate descriptor sets for
    // each stage and resource kind. Only rewrite decorations on a private copy.
    internal sealed unsafe class SdlGpuShaders : IDisposable
    {
        private readonly SDL_GPUDevice* device;
        private readonly bool cross;
        private readonly Dictionary<(string, WindFxShader), Shader> shaders = [];

        internal readonly record struct Shader(nint Handle, uint Uniforms, int[] Slots);

        internal SdlGpuShaders(SDL_GPUDevice* device)
        {
            this.device = device;
            cross = (SDL_GetGPUShaderFormats(device) & SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV) == 0;
            if (cross && !SDL_ShaderCross_Init())
            {
                throw SdlGpuGraphicsDriver.Error("initialize SDL_shadercross");
            }
        }

        internal Shader Get(string name, WindFxShader source, bool vertex)
        {
            if (shaders.TryGetValue((name, source), out Shader result))
            {
                return result;
            }

            byte[] bytes;
            uint uniforms;
            int[] slots;
            if (source == null)
            {
                using Stream stream = typeof(SdlGpuShaders).Assembly.GetManifestResourceStream($"WindEngine.Graphics.SDLGPU.Shaders.{name}.spv")
                    ?? throw new InvalidOperationException($"Missing shader {name}.");
                bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                uniforms = name.StartsWith("Batch", StringComparison.Ordinal) ? 0u :
                    name == "SkinnedMesh.vert" ? 2u : 1u;
                slots = vertex ? [] : [0];
            }
            else
            {
                bytes = source.Data.ToArray();
                (uniforms, slots) = RemapGraphics(bytes, vertex);
            }

            fixed (byte* code = bytes, entry = "main\0"u8)
            {
                SDL_GPUShaderStage stage = vertex ? SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_VERTEX : SDL_GPUShaderStage.SDL_GPU_SHADERSTAGE_FRAGMENT;
                SDL_GPUShader* shader;
                if (cross)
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
                        stage = stage,
                        format = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV,
                        num_samplers = (uint)slots.Length,
                        num_uniform_buffers = uniforms
                    };
                    shader = SDL_CreateGPUShader(device, &info);
                }
                if (shader == null)
                {
                    throw SdlGpuGraphicsDriver.Error($"create {name} shader");
                }

                result = new((nint)shader, uniforms, slots);
                shaders.Add((name, source), result);
                return result;
            }
        }

        private sealed class Descriptor
        {
            internal int SetIndex, BindingIndex;
            internal uint Storage;
        }

        private static IEnumerable<Descriptor> Descriptors(Span<uint> words)
        {
            if (words.Length < 5 || words[0] != 0x07230203)
            {
                throw new InvalidDataException("Expected a SPIR-V module.");
            }

            Dictionary<uint, Descriptor> variables = [];
            for (int offset = 5; offset < words.Length;)
            {
                int length = (int)(words[offset] >> 16);
                if (length == 0 || length > words.Length - offset)
                {
                    throw new InvalidDataException("Invalid SPIR-V instruction.");
                }

                int op = (int)(words[offset] & 65535);
                if (op == 71 && length == 4 && words[offset + 2] is 33 or 34) // OpDecorate Binding / DescriptorSet
                {
                    uint id = words[offset + 1];
                    if (!variables.TryGetValue(id, out Descriptor variable))
                    {
                        variables[id] = variable = new();
                    }

                    if (words[offset + 2] == 33)
                    {
                        variable.BindingIndex = offset + 3;
                    }
                    else
                    {
                        variable.SetIndex = offset + 3;
                    }
                }
                if (op == 59 && length >= 4 && variables.TryGetValue(words[offset + 2], out Descriptor resource)) // OpVariable
                {
                    resource.Storage = words[offset + 3];
                }

                offset += length;
            }
            foreach (Descriptor variable in variables.Values)
            {
                if (variable.SetIndex == 0 || variable.BindingIndex == 0)
                {
                    throw new InvalidDataException("Incomplete SPIR-V binding.");
                }
            }

            return variables.Values;
        }

        private static (uint Uniforms, int[] Slots) RemapGraphics(byte[] bytes, bool vertex)
        {
            Span<uint> words = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
            List<int> slots = [];
            uint uniforms = 0;
            foreach (Descriptor variable in Descriptors(words))
            {
                ref uint set = ref words[variable.SetIndex];
                ref uint binding = ref words[variable.BindingIndex];
                if (set != 0)
                {
                    throw new NotSupportedException("WindFX graphics resources must use space zero.");
                }

                if (variable.Storage == 2) // Uniform
                {
                    set = vertex ? 1u : 3u;
                    binding = uniforms++;
                }
                else if (variable.Storage == 0 && !vertex && binding < RenderEffectPass.DefaultTextureSlotCount)
                {
                    if (slots.Contains((int)binding))
                    {
                        throw new InvalidDataException("Duplicate WindFX texture binding.");
                    }

                    set = 2;
                    slots.Add((int)binding);
                    binding = (uint)slots.Count - 1;
                }
                else
                {
                    throw new NotSupportedException("Expected a fragment sampler or a uniform buffer.");
                }
            }
            if (uniforms > 1)
            {
                throw new NotSupportedException("WindFX uses one constant block per stage.");
            }

            return (uniforms, slots.ToArray());
        }

        internal SDL_GPUComputePipeline* Compute(WindFxShader shader, uint[] sets, uint[] bindings, uint[] metadata)
        {
            byte[] bytes = shader.Data.ToArray();
            Span<uint> words = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
            foreach (Descriptor variable in Descriptors(words))
            {
                int index = 0;
                while (index < shader.Parameters.Count && (shader.Parameters[index].Space != words[variable.SetIndex] ||
                    shader.Parameters[index].Binding != words[variable.BindingIndex]))
                {
                    index++;
                }

                if (index == shader.Parameters.Count)
                {
                    throw new InvalidDataException("Missing WindFX compute binding.");
                }

                words[variable.SetIndex] = sets[index];
                words[variable.BindingIndex] = bindings[index];
            }
            fixed (byte* code = bytes, entry = Encoding.UTF8.GetBytes(shader.EntryPoint + "\0"))
            fixed (uint* resources = metadata)
            {
                if (cross)
                {
                    SpirvInfo info = new() { Code = code, Length = (nuint)bytes.Length, Entry = entry, Stage = 2 };
                    return SDL_ShaderCross_CompileComputePipelineFromSPIRV(device, &info, resources, 0);
                }
                SDL_GPUComputePipelineCreateInfo native = new()
                {
                    code = code,
                    code_size = (nuint)bytes.Length,
                    entrypoint = entry,
                    format = SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV,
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

        public void Dispose()
        {
            foreach (Shader shader in shaders.Values)
            {
                SDL_ReleaseGPUShader(device, (SDL_GPUShader*)shader.Handle);
            }

            if (cross)
            {
                SDL_ShaderCross_Quit();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SpirvInfo
        {
            internal byte* Code;
            internal nuint Length;
            internal byte* Entry;
            internal int Stage;
            internal uint Properties;
        }

        [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
        private static extern SDLBool SDL_ShaderCross_Init();
        [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
        private static extern void SDL_ShaderCross_Quit();
        [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
        private static extern SDL_GPUShader* SDL_ShaderCross_CompileGraphicsShaderFromSPIRV(SDL_GPUDevice* device, SpirvInfo* info, uint* resources, uint properties);
        [DllImport("SDL3_shadercross", CallingConvention = CallingConvention.Cdecl)]
        private static extern SDL_GPUComputePipeline* SDL_ShaderCross_CompileComputePipelineFromSPIRV(SDL_GPUDevice* device, SpirvInfo* info, uint* resources, uint properties);
    }
}
