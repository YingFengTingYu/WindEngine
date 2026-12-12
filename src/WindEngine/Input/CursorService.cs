using WindEngine.Resources;

namespace WindEngine.Input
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
        private bool disposed;
        private CursorRequest request = new(MouseCursorType.Normal, default, 0, 0, 0, 0);
        public CursorService(ResourceManager resources, Action<CursorRequest> apply)
        {
            this.resources = resources;
            this.apply = apply ?? throw new ArgumentNullException(nameof(apply));
        }

        public void SetSystem(MouseCursorType type)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            CursorRequest next = new(type, default, 0, 0, 0, 0);
            this.apply(next);
            this.request = next;
            this.custom?.Dispose();
            this.custom = null;
        }

        public void SetCustom(ResourceId id, MouseCursorType fallback, int width, int height, int hotSpotX, int hotSpotY)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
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
        }

        public void SwitchIfHovered(MouseCursorType type, bool hovered)
        {
            if (hovered)
            {
                SetSystem(type);
            }
            else if (request.Type == type)
            {
                SetSystem(MouseCursorType.Normal);
            }
        }

        public void Refresh()
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            apply(request);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (custom == null) return;
            var previous = custom;
            custom = null;
            request = new(MouseCursorType.Normal, default, 0, 0, 0, 0);
            try { apply(request); }
            finally { previous.Dispose(); }
        }
    }
}
