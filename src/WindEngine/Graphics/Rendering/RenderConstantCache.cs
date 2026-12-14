using System;
using System.Runtime.InteropServices;

namespace WindEngine.Graphics.Rendering
{
    /// <summary>
    /// 保存一个实际 GPU 常量槽的最后一次提交。槽被覆盖、资源重建或命令状态重置时必须失效。
    /// </summary>
    public sealed class RenderConstantCache
    {
        private byte[] bytes = [];
        private int length = -1;
        public void Invalidate()
        {
            this.length = -1;
        }

        public bool Update<T>(in T value)
            where T : unmanaged
        {
            return UpdateBytes(MemoryMarshal.AsBytes(BclCompat.AsReadOnlySpan(in value, 1)));
        }

        public bool Update(ReadOnlySpan<float> values)
        {
            return UpdateBytes(MemoryMarshal.AsBytes(values));
        }

        public bool UpdateBytes(ReadOnlySpan<byte> values)
        {
            // 按位比较，保留 -0 和 NaN 的位表示；不使用近似浮点比较。
            if (this.length == values.Length && values.SequenceEqual(this.bytes.AsSpan(0, this.length)))
            {
                return false;
            }

            if (this.bytes.Length < values.Length)
            {
                Array.Resize(ref this.bytes, values.Length);
            }

            values.CopyTo(this.bytes);
            this.length = values.Length;
            return true;
        }
    }
}
