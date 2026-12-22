using WindEngine.Graphics.Imaging;
using WindEngine.Graphics.Rendering;
namespace WindEngine.Graphics.Drawing
{
    internal sealed class GraphicsTarget(RenderContext context)
    {
        public RenderContext Context { get; } = context;
        public RenderDevice Device => Context.RenderDevice;
        public RenderTargetBinding Handle { get; private set; }
        public Image Destination => Handle.Image ?? Context.WhiteImage;
        public bool Is3D => Handle.IsScreen || (Destination.DataLocation & ImageDataLocation.Gpu) != 0;
        public long Generation { get; private set; }
        public bool Active { get; private set; }
        public bool Borrowed { get; private set; }
        public int TransformBase { get; private set; }

        public void Open(RenderTargetBinding target, bool borrowed)
        {
            Generation++;
            Active = true;
            Borrowed = borrowed;
            TransformBase = borrowed ? Context.TransformStack.Count : 0;
            Handle = target;
            for (int i = 0; i < target.TargetCount; i++)
                if (target.GetTarget(i) is DeviceImage image) image.DrawingScopes++;
            Bind();
        }

        public RenderDevice Bind()
        {
            BclCompat.ThrowIfDisposed(!Active || Context.IsDisposed, this);
            RenderDevice device = Device;
            device.BindTargets(Handle);
            return device;
        }

        public void Close(RenderTargetBinding? restore)
        {
            Active = false;
            try
            {
                if (Context.IsDisposed) return;
                if (Borrowed && Context.TransformStack.Count > TransformBase)
                {
                    while (Context.TransformStack.Count > TransformBase) Context.TransformStack.Pop();
                    Context.MarkTransformStackChanged();
                }
                if (restore.HasValue)
                {
                    RenderTargetBinding previous = restore.Value;
                    for (int i = 0; i < previous.TargetCount; i++)
                    {
                        if (previous.GetTarget(i)?.IsDisposed == true)
                        {
                            previous = RenderTargetBinding.Screen;
                            break;
                        }
                    }
                    Device.BindTargets(previous);
                }
                else if (!Handle.IsScreen && Device.CurrentTargets == Handle)
                {
                    Device.BindTargets(RenderTargetBinding.Screen);
                }
            }
            finally
            {
                for (int i = 0; i < Handle.TargetCount; i++)
                    if (Handle.GetTarget(i) is DeviceImage image) image.DrawingScopes--;
                Handle = default;
            }
        }

        public Rect Bounds
        {
            get
            {
                int width = Handle.IsScreen ? Context.ScreenWidth : Destination.GetWidth();
                int height = Handle.IsScreen ? Context.ScreenHeight : Destination.GetHeight();
                Rect bounds = new(-width / 2, -height / 2, width * 2, height * 2);
                return Handle.IsScreen ? bounds.Union(Context.LogicalClipBounds) : bounds;
            }
        }

        public void Clear(Color color, FRect? area = null)
        {
            RenderDevice device = Bind();
            RenderTargetBinding current = device.CurrentTargets;
            if (current.TargetCount == 1)
            {
                ClearAttachment(device, color, area);
                return;
            }

            try
            {
                for (int i = 0; i < current.TargetCount; i++)
                {
                    device.BindTargets(new RenderTargetBinding(current.GetTarget(i)));
                    ClearAttachment(device, color, area);
                }
            }
            finally
            {
                device.BindTargets(current);
            }
        }

        private static void ClearAttachment(RenderDevice device, Color color, FRect? area)
        {
            if (area.HasValue) device.ClearRect(area.Value);
            else device.Clear(color);
        }
    }
}
