using System.Runtime.InteropServices;
using SDL;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    // Older WindFX files only carry Vulkan SPIR-V. Rewrite a private copy, and
    // initialize SDL_shadercross only if the device cannot consume it directly.
    internal sealed unsafe partial class SdlGpuShaders
    {
        private bool cross;

        private bool RequiresConversion()
        {
            if (format == SDL_GPUShaderFormat.SDL_GPU_SHADERFORMAT_SPIRV) return false;
            if (!cross)
            {
                if (!SDL_ShaderCross_Init()) throw SdlGpuGraphicsDriver.Error("initialize SDL_shadercross");
                cross = true;
            }
            return true;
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

        private static byte[] RemapCompute(WindFxShader shader, uint[] sets, uint[] bindings)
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
            return bytes;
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
