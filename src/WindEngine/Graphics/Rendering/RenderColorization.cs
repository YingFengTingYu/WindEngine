using WindEngine.Graphics.Drawing;
using System.Numerics;

namespace WindEngine.Graphics.Rendering
{
    // RenderEffect 的分类色参数；不持有或复制纹理。
    internal readonly record struct RenderColorization(Color Tint, bool PreserveBlack = false)
    {
        public bool Enabled => Tint.Alpha != 0;
        public Vector4 Parameters => new(Tint.Red / 255f, Tint.Green / 255f, Tint.Blue / 255f, PreserveBlack ? 0f : 0.4f);
    }
}
