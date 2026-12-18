using SDL;
using static SDL.SDL3;
using Blend = SDL.SDL_GPUBlendFactor;
using Element = SDL.SDL_GPUVertexElementFormat;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Rendering;

namespace WindEngine.Graphics.SDLGPU
{
    internal enum SdlGpuLayout { Batch, Mesh, InstancedMesh, SkinnedMesh }

    internal sealed unsafe class SdlGpuPipelines(SDL_GPUDevice* device) : IDisposable
    {
        internal SdlGpuShaders Shaders { get; } = new(device);
        private readonly record struct Key(SdlGpuLayout Layout, int Mode, int Count, SDL_GPUSampleCount Samples, RenderEffectProgram Program);
        private readonly Dictionary<Key, nint> pipelines = [];

        internal SDL_GPUGraphicsPipeline* Get(SdlGpuLayout layout, int mode, int count, SDL_GPUSampleCount samples, RenderEffectPass effect)
        {
            Key key = new(layout, mode, count, samples, effect?.Program);
            if (pipelines.TryGetValue(key, out nint handle))
            {
                return (SDL_GPUGraphicsPipeline*)handle;
            }

            bool mesh = layout != SdlGpuLayout.Batch;
            bool instanced = layout == SdlGpuLayout.InstancedMesh;
            bool skin = layout == SdlGpuLayout.SkinnedMesh;
            var vertex = Shaders.Get(layout + ".vert", key.Program, true);
            var fragment = Shaders.Get(mesh ? "Mesh.frag" : "Batch.frag", key.Program, false);

            SDL_GPUVertexBufferDescription* streams = stackalloc SDL_GPUVertexBufferDescription[2];
            streams[0] = new() { pitch = mesh ? (uint)sizeof(MeshVertex3D) : (uint)sizeof(SdlGpuRenderDevice.Vertex) };
            streams[1] = new() { slot = 1, pitch = (uint)sizeof(MeshSkinWeights) };
            SDL_GPUVertexAttribute* attributes = stackalloc SDL_GPUVertexAttribute[8];
            attributes[0] = new() { format = mesh ? Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT3 : Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT2 };
            attributes[1] = new() { location = 1, format = Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT2, offset = mesh ? 24u : 8u };
            attributes[2] = new() { location = 2, format = mesh ? Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT4 : Element.SDL_GPU_VERTEXELEMENTFORMAT_UBYTE4_NORM, offset = mesh ? 32u : 16u };
            if (skin)
            {
                attributes[3] = new() { location = 3, buffer_slot = 1, format = Element.SDL_GPU_VERTEXELEMENTFORMAT_USHORT4 };
                attributes[4] = new() { location = 4, buffer_slot = 1, format = Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT4, offset = 8 };
            }
            else if (mesh)
            {
                attributes[3] = new() { location = 3, format = Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT3, offset = 12 };
            }
            if (instanced)
            {
                streams[1] = new() { slot = 1, pitch = 64, input_rate = SDL_GPUVertexInputRate.SDL_GPU_VERTEXINPUTRATE_INSTANCE };
                for (uint i = 0; i < 4; i++)
                {
                    attributes[4 + i] = new() { location = 4 + i, buffer_slot = 1, format = Element.SDL_GPU_VERTEXELEMENTFORMAT_FLOAT4, offset = i * 16 };
                }
            }
            SDL_GPUColorTargetDescription* colors = stackalloc SDL_GPUColorTargetDescription[count];
            for (int i = 0; i < count; i++)
            {
                colors[i] = new() { format = SdlGpuGraphicsDriver.ColorFormat, blend_state = BlendState(mode) };
            }

            SDL_GPUGraphicsPipelineCreateInfo info = new()
            {
                vertex_shader = (SDL_GPUShader*)vertex.Handle,
                fragment_shader = (SDL_GPUShader*)fragment.Handle,
                primitive_type = SDL_GPUPrimitiveType.SDL_GPU_PRIMITIVETYPE_TRIANGLELIST,
                vertex_input_state = new()
                {
                    vertex_buffer_descriptions = streams,
                    num_vertex_buffers = skin || instanced ? 2u : 1u,
                    vertex_attributes = attributes,
                    num_vertex_attributes = instanced ? 8u : skin ? 5u : mesh ? 4u : 3u
                },
                multisample_state = new() { sample_count = samples },
                rasterizer_state = new() { enable_depth_clip = true },
                depth_stencil_state = new()
                {
                    enable_depth_test = mesh,
                    enable_depth_write = mesh && mode < 0,
                    compare_op = SDL_GPUCompareOp.SDL_GPU_COMPAREOP_LESS_OR_EQUAL
                },
                target_info = new()
                {
                    color_target_descriptions = colors,
                    num_color_targets = (uint)count,
                    has_depth_stencil_target = mesh,
                    depth_stencil_format = mesh ? SdlGpuGraphicsDriver.DepthFormat : default
                }
            };
            SDL_GPUGraphicsPipeline* pipeline = SDL_CreateGPUGraphicsPipeline(device, &info);
            if (pipeline == null)
            {
                throw SdlGpuGraphicsDriver.Error("create graphics pipeline");
            }

            pipelines.Add(key, (nint)pipeline);
            return pipeline;
        }

        private static SDL_GPUColorTargetBlendState BlendState(int mode)
        {
            DrawMode draw = (DrawMode)mode;
            bool alpha = draw == DrawMode.SourceAlphaDestinationAlpha;
            return new()
            {
                enable_blend = mode >= 0,
                src_color_blendfactor = draw == DrawMode.Multiply ? Blend.SDL_GPU_BLENDFACTOR_DST_COLOR : Blend.SDL_GPU_BLENDFACTOR_ONE,
                dst_color_blendfactor = draw switch
                {
                    DrawMode.Screen => Blend.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_COLOR,
                    DrawMode.SourceAlphaDestinationAlpha => Blend.SDL_GPU_BLENDFACTOR_DST_ALPHA,
                    _ => Blend.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA
                },
                src_alpha_blendfactor = alpha ? Blend.SDL_GPU_BLENDFACTOR_SRC_ALPHA : Blend.SDL_GPU_BLENDFACTOR_ONE,
                dst_alpha_blendfactor = alpha ? Blend.SDL_GPU_BLENDFACTOR_DST_ALPHA : Blend.SDL_GPU_BLENDFACTOR_ONE_MINUS_SRC_ALPHA,
                color_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD,
                alpha_blend_op = SDL_GPUBlendOp.SDL_GPU_BLENDOP_ADD
            };
        }

        internal void CollectEffectPrograms()
        {
            RenderEffectPrograms.Collect(pipelines, static key => key.Program,
                pipeline => SDL_ReleaseGPUGraphicsPipeline(device, (SDL_GPUGraphicsPipeline*)pipeline));
            Shaders.CollectEffectPrograms();
        }

        public void Dispose()
        {
            foreach (nint pipeline in pipelines.Values)
            {
                SDL_ReleaseGPUGraphicsPipeline(device, (SDL_GPUGraphicsPipeline*)pipeline);
            }

            Shaders.Dispose();
        }
    }
}
