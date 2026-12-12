using WindEngine.Resources;

namespace WindEngine
{
    public enum MouseCursorType
    {
        Normal,
        Link,
        Text
    }

    public sealed record CursorRequest(MouseCursorType Type, ReadOnlyMemory<byte> Png, int Width, int Height, int HotSpotX, int HotSpotY);
    public sealed class CursorService : IDisposable
    {
        private readonly Action<CursorRequest> apply;
        private readonly ResourceManager resources;
        private ResourceLease<BinaryResource> custom;
        private MouseCursorType current;
        private CursorRequest request = new(MouseCursorType.Normal, default, 0, 0, 0, 0);
        public CursorService(ResourceManager resources, Action<CursorRequest> apply)
        {
            this.resources = resources;
            this.apply = apply ?? throw new ArgumentNullException(nameof(apply));
        }

        public void SetSystem(MouseCursorType type)
        {
            CursorRequest next = new(type, default, 0, 0, 0, 0);
            this.apply(next);
            this.request = next;
            this.custom?.Dispose();
            this.custom = null;
            this.current = type;
        }

        public void SetCustom(ResourceId id, MouseCursorType fallback, int width, int height, int hotSpotX, int hotSpotY)
        {
            if (width < 1 || height < 1 || hotSpotX < 0 || hotSpotY < 0 || hotSpotX >= width || hotSpotY >= height)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "Invalid cursor dimensions or hot spot.");
            }

            ResourceLease<BinaryResource> next = this.resources.Get<BinaryResource>(id).Load();
            CursorRequest nextRequest = new(fallback, next.Value.Bytes, width, height, hotSpotX, hotSpotY);
            try
            {
                this.apply(nextRequest);
            }
            catch
            {
                next.Dispose();
                throw;
            }

            this.custom?.Dispose();
            this.custom = next;
            this.request = nextRequest;
            this.current = fallback;
        }

        public void SwitchIfHovered(MouseCursorType type, bool hovered)
        {
            if (hovered)
            {
                SetSystem(type);
            }
            else if (this.current == type)
            {
                SetSystem(MouseCursorType.Normal);
            }
        }

        public void Refresh() => this.apply(this.request);
        public void Dispose()
        {
            if (this.custom != null)
            {
                SetSystem(MouseCursorType.Normal);
            }
        }
    }
}
