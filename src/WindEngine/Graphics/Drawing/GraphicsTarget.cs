namespace WindEngine.Drawing
{
    internal sealed class GraphicsTarget(RenderContext context)
    {
        public RenderContext Context { get; } = context;
        public RenderDevice Device => Context.RenderDevice;
        public HRenderContext Handle { get; private set; }
        public Image Destination => Handle.Image ?? Context.WhiteImage;
        public bool Is3D => Handle.IsScreen || (Destination.DataLocation & ImageDataLocation.Gpu) != 0;
        private bool ownsHandle;
        public long Generation { get; private set; }
        public bool Active { get; private set; }
        public bool Borrowed { get; private set; }
        public int TransformBase { get; private set; }

        public void Open(HRenderContext target, HRenderContext shared, bool borrowed)
        {
            Generation++;
            Active = true;
            Borrowed = borrowed;
            TransformBase = borrowed ? Context.TransformStack.Count : 0;
            // Multiple attachments form one immutable handle. Recreating it from Image would lose slots 1..N.
            if (!target.IsScreen && target.TargetCount == 1)
            {
                Handle = Device.CreateContext(target.Image, shared);
                ownsHandle = true;
            }
            else
            {
                Handle = target;
            }
            Bind();
        }

        public RenderDevice Bind()
        {
            ObjectDisposedException.ThrowIf(!Active || Context.IsDisposed, this);
            RenderDevice device = Device;
            device.SetCurrentContext(Handle);
            return device;
        }

        public void Close(HRenderContext? restore)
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
                    HRenderContext previous = restore.Value;
                    for (int i = 0; i < previous.TargetCount; i++)
                    {
                        if (previous.GetTarget(i)?.IsDisposed == true)
                        {
                            previous = HRenderContext.Screen;
                            break;
                        }
                    }
                    Device.SetCurrentContext(previous);
                }
                else if (!Handle.IsScreen && Device.GetCurrentContext() == Handle)
                {
                    Device.SetCurrentContext(HRenderContext.Screen);
                }
            }
            finally
            {
                HRenderContext released = Handle;
                Handle = default;
                if (ownsHandle)
                {
                    ownsHandle = false;
                    if (!Context.IsDisposed) Device.DeleteContext(released);
                }
            }
        }

        public Rect Bounds
        {
            get
            {
                int width = Handle.IsScreen ? Context.ScreenWidth : Destination.GetWidth();
                int height = Handle.IsScreen ? Context.ScreenHeight : Destination.GetHeight();
                Rect bounds = new(-width / 2, -height / 2, width * 2, height * 2);
                return Handle.IsScreen ? bounds.Union(Context.ScreenScales.LogicalClipBounds) : bounds;
            }
        }

        public void Clear(Color color, FRect? area = null)
        {
            RenderDevice device = Bind();
            HRenderContext current = device.GetCurrentContext();
            if (current.TargetCount == 1)
            {
                ClearAttachment(device, color, area);
                return;
            }

            try
            {
                for (int i = 0; i < current.TargetCount; i++)
                {
                    device.SetCurrentContext(new HRenderContext(current.GetTarget(i)));
                    ClearAttachment(device, color, area);
                }
            }
            finally
            {
                device.SetCurrentContext(current);
            }
        }

        private static void ClearAttachment(RenderDevice device, Color color, FRect? area)
        {
            if (area.HasValue) device.ClearRect(area.Value);
            else device.Clear(color);
        }
    }
}
