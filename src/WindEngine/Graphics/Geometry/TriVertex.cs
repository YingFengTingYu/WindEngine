using WindEngine.Graphics.Drawing;
namespace WindEngine.Graphics.Geometry
{
    public struct TriVertex
    {
        public float X;
        public float Y;
        public float U;
        public float V;
        public uint Color; // ARGB (0 = use color specified in function call)
        public TriVertex()
        {
            this.X = 0f;
            this.Y = 0f;
            this.U = 0f;
            this.V = 0f;
            this.Color = 0;
        }

        public TriVertex(float x, float y)
        {
            this.X = x;
            this.Y = y;
            this.U = 0f;
            this.V = 0f;
            this.Color = 0;
        }

        public TriVertex(float x, float y, float u, float v)
        {
            this.X = x;
            this.Y = y;
            this.U = u;
            this.V = v;
            this.Color = 0;
        }

        public TriVertex(float x, float y, float u, float v, uint color)
        {
            this.X = x;
            this.Y = y;
            this.U = u;
            this.V = v;
            this.Color = color;
        }
    }
}
