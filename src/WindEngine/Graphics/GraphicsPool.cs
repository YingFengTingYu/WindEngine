using System.Collections.Generic;

namespace WindEngine
{
    internal class GraphicsPool
    {
        private readonly Stack<Graphics> unusedObjects = new(20);
        public void Clear() => this.unusedObjects.Clear();
        public int Count => this.unusedObjects.Count;

        public void Return(Graphics graphics)
        {
            this.unusedObjects.Push(graphics);
        }

        public Graphics Rent()
        {
            return this.unusedObjects.Pop();
        }
    }
}
