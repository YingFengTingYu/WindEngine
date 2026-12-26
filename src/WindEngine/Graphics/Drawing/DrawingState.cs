using WindEngine.Graphics.Rendering;
using System.Runtime.InteropServices;
using WindEngine.Fonts;

namespace WindEngine.Graphics.Drawing
{
    // Only drawing parameters can be saved. The render target belongs to the surface.
    internal struct DrawingParameters
    {
        public float TransX, TransY;
        public float ScaleX, ScaleY;
        public float ScaleOrigX, ScaleOrigY;
        public FRect ClippingRectangle;
        public Color Color;
        public Font Font;
        public DrawMode DrawMode;
        public bool ColorizeImages, FastStretch, WriteColoredString, LinearBlend;
    }

    internal sealed class DrawingState
    {
        private readonly record struct Snapshot(DrawingParameters Parameters, int ColorCount);

        private readonly Stack<Snapshot> snapshots = new();
        private readonly List<Color> multipliers = [];
        private readonly List<Color> savedMultipliers = [];
        public DrawingParameters Current;
        // Independent of PushState/PopState so a snapshot cannot resurrect a disposed clip.
        internal MaskLayer? Mask;
        public Color EffectiveColor { get; private set; }
        public Color ImageColor => Current.ColorizeImages ? EffectiveColor :
            multipliers.Count == 0 ? Color.White : multipliers[^1];

        public void Reset(FRect bounds)
        {
            Mask = null;
            Current = new DrawingParameters
            {
                ScaleX = 1,
                ScaleY = 1,
                ClippingRectangle = bounds,
                Color = Color.White,
                WriteColoredString = true
            };
            EffectiveColor = Color.White;
            multipliers.Clear();
        }

        public void CopyFrom(DrawingState source)
        {
            Mask = source.Mask;
            Current = source.Current;
            EffectiveColor = source.EffectiveColor;
            multipliers.Clear();
            multipliers.AddRange(source.multipliers);
        }

        public void Push(RenderDevice device)
        {
            // A nested draw may pop and replace colors, so saving the depth alone is insufficient.
            snapshots.Push(new(Current, multipliers.Count));
            savedMultipliers.AddRange(multipliers);
            try
            {
                device.PushState();
            }
            catch
            {
                Restore();
                throw;
            }
        }

        public void Pop(GraphicsTarget target)
        {
            if (snapshots.Count == 0) return;
            RenderDevice device = target.Bind();
            Restore();
            device.PopState();
        }

        private void Restore()
        {
            Snapshot snapshot = snapshots.Pop();
            Current = snapshot.Parameters;
            int start = savedMultipliers.Count - snapshot.ColorCount;
            multipliers.Clear();
#if NETSTANDARD2_1
            for (int i = start; i < savedMultipliers.Count; i++) multipliers.Add(savedMultipliers[i]);
#else
            multipliers.AddRange(CollectionsMarshal.AsSpan(savedMultipliers)[start..]);
#endif
            savedMultipliers.RemoveRange(start, snapshot.ColorCount);
            UpdateColor();
        }

        public void Unwind(RenderDevice device)
        {
            // Balance unfinished pushes even if user drawing threw before PopState.
            while (snapshots.TryPop(out _))
            {
                device?.PopState();
            }
            savedMultipliers.Clear();
        }

        public void SetColor(Color color)
        {
            Current.Color = color;
            UpdateColor();
        }

        public void PushColor()
        {
            multipliers.Add(EffectiveColor);
            UpdateColor();
        }

        public void PopColor()
        {
            if (multipliers.Count > 0)
            {
                multipliers.RemoveAt(multipliers.Count - 1);
                UpdateColor();
            }
        }

        private void UpdateColor()
        {
            Color color = Current.Color;
            if (multipliers.Count == 0)
            {
                EffectiveColor = color;
                return;
            }

            Color tint = multipliers[^1];
            EffectiveColor = new Color(Math.Min(255, tint.Red * color.Red / 255),
                Math.Min(255, tint.Green * color.Green / 255), Math.Min(255, tint.Blue * color.Blue / 255),
                Math.Min(255, tint.Alpha * color.Alpha / 255));
        }
    }
}
