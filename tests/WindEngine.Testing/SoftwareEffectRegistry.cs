using System.Numerics;

namespace WindEngine
{
    public delegate Vector4 SoftwareFragmentShader(Vector4 texel, Vector4 color, ReadOnlySpan<float> constants);
    public sealed class SoftwareEffectRegistry
    {
        private readonly Dictionary<string, SoftwareFragmentShader> shaders = new(StringComparer.Ordinal);
        public void Register(string id, SoftwareFragmentShader shader)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentNullException.ThrowIfNull(shader);
            shaders.Add(id, shader);
        }

        internal bool TryGet(string id, out SoftwareFragmentShader shader) => shaders.TryGetValue(id.Trim(), out shader);
    }

    internal sealed class SoftwareEffectState(SoftwareFragmentShader shader, RenderEffectParameterSnapshot constants)
    {
        public Vector4 Shade(Vector4 texel, Vector4 color) => shader(texel, color, constants);
    }

    internal sealed class SoftwareRenderEffectPass(WindFxPass definition, WindFxShader vertex, WindFxShader pixel, SoftwareFragmentShader shader) : RenderEffectPass(definition, vertex, pixel)
    {
        private RenderDevice activeDevice;
        public SoftwareFragmentShader Shader => shader;
        public override bool IsValid => true;

        protected override void OnBegin(RenderDevice device, HRenderContext context, RenderEffectParameterBlock parameters)
        {
            activeDevice = device;
            device.BeginRenderEffectPass(this, parameters);
        }

        protected override void OnUpdateParameters(RenderEffectParameterBlock parameters) => activeDevice?.UpdateRenderEffectPassParameters(this, parameters);
        protected override void OnEnd(RenderDevice device, HRenderContext context)
        {
            try
            {
                device.EndRenderEffectPass(this);
            }
            finally
            {
                activeDevice = null;
            }
        }
    }
}
