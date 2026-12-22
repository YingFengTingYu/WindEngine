#nullable enable annotations
using WindEngine.Graphics.Imaging;

namespace WindEngine.Graphics.Rendering
{
    /// <summary>Ordered color attachments. The default value selects the logical screen.</summary>
    public readonly struct RenderTargetBinding : IEquatable<RenderTargetBinding>
    {
        public static RenderTargetBinding Screen { get; } = new((Image?)null);
        internal static RenderTargetBinding Output { get; } = new(null, bypassScreenMapping: true);
        private readonly bool bypassScreenMapping;

        public RenderTargetBinding(Image? image) : this(image, bypassScreenMapping: false)
        {
        }

        private RenderTargetBinding(Image? image, bool bypassScreenMapping)
        {
            Image = image;
            this.bypassScreenMapping = bypassScreenMapping;
        }

        private readonly Image[]? attachments;
        internal RenderTargetBinding(Image[] targets)
        {
            Image = targets[0];
            attachments = targets;
        }

        public int TargetCount => attachments?.Length ?? 1;
        public Image? GetTarget(int slot) => attachments != null ? attachments[slot] :
            slot == 0 ? Image : throw new ArgumentOutOfRangeException(nameof(slot));

        internal void Validate(RenderDevice device)
        {
            if (IsScreen && attachments == null) return;
            if (TargetCount > (device.Context?.GraphicsDriver.MaxColorTargets ?? 1))
                throw new NotSupportedException("Too many simultaneous color targets.");
            for (int i = 0; i < TargetCount; i++)
            {
                var image = GetTarget(i) ?? throw new ArgumentNullException(nameof(attachments));
                if (image.IsDisposed) throw new ArgumentException("Cannot bind a disposed attachment.", nameof(image));
                if (image is not DeviceImage { IsRenderTarget: true } target ||
                    !ReferenceEquals(target.GraphicsDriver.RenderDevice, device) ||
                    target.Width != target.PixelWidth || target.Height != target.PixelHeight ||
                    target.PixelWidth != Image.PixelWidth || target.PixelHeight != Image.PixelHeight)
                    throw new ArgumentException("Expected full render targets of identical size from this device.");
                if (target.HasLock) throw new InvalidOperationException("Cannot bind a locked target.");
                if (TargetCount > 1 && target.ActualSampleCount != 1)
                    throw new NotSupportedException("Multisampled scene targets require one color attachment.");
                for (int j = 0; j < i; j++)
                    if (target.SharesStorageWith(GetTarget(j))) throw new ArgumentException("Duplicate render attachment.");
            }
        }

        public bool ContainsTarget(Image? candidate)
        {
            if (candidate == null || IsScreen) return false;
            for (int i = 0; i < TargetCount; i++)
                if (candidate.SharesStorageWith(GetTarget(i))) return true;
            return false;
        }

        internal bool ContainsNativeTarget(object resource)
        {
            if (resource == null) return false;
            for (int i = 0; i < TargetCount; i++)
                if (GetTarget(i)?.GetRenderSource() is DeviceImage attachment && ReferenceEquals(attachment.ResourceIdentity, resource)) return true;
            return false;
        }

        public Image? Image { get; }
        public bool IsScreen => Image == null;
        internal bool IsLogicalScreen => IsScreen && !bypassScreenMapping;

        public bool Equals(RenderTargetBinding other)
        {
            if (!ReferenceEquals(Image, other.Image) || bypassScreenMapping != other.bypassScreenMapping) return false;
            if (ReferenceEquals(attachments, other.attachments)) return true;
            if (TargetCount != other.TargetCount) return false;
            for (int i = 1; i < TargetCount; i++)
                if (!ReferenceEquals(GetTarget(i), other.GetTarget(i))) return false;
            return true;
        }

        public override bool Equals(object? obj)
        {
            return obj is RenderTargetBinding other && Equals(other);
        }

        public override int GetHashCode()
        {
            HashCode hash = new();
            hash.Add(bypassScreenMapping);
            for (int i = 0; i < TargetCount; i++) hash.Add(GetTarget(i));
            return hash.ToHashCode();
        }

        public static bool operator ==(RenderTargetBinding left, RenderTargetBinding right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(RenderTargetBinding left, RenderTargetBinding right)
        {
            return !left.Equals(right);
        }
    }
}
