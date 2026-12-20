#nullable enable annotations
using WindEngine.Graphics.Drawing;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using global::Spine;
using System;

namespace WindEngine.Animation.Spine
{
    public sealed class SpineNode : UiNode
    {
        public const float DefaultDeltaSeconds = 0.01f;
        private readonly SpineRenderer renderer;
        public SpineNode(SpineAnimation animation, SpineRenderer renderer)
        {
            Animation = animation ?? throw new ArgumentNullException(nameof(animation));
            this.renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            HitTestMode = UiHitTestMode.None;
        }

        public SpineAnimation Animation { get; }
        public float OriginX { get; set; }
        public float OriginY { get; set; }
        public float AnimationScaleX { get; set; } = 1f;
        public float AnimationScaleY { get; set; } = 1f;
        public bool Paused { get; set; }

        public void Update()
        {
            Update(DefaultDeltaSeconds);
        }

        public void Update(float deltaSeconds)
        {
            if (Paused)
            {
                return;
            }

            Animation.Update(deltaSeconds);
            InvalidateVisual();
        }

        protected override void DrawSelf(DrawingContext graphics)
        {
            UiTransform transform = GetAbsoluteTransform();
            Skeleton skeleton = Animation.Skeleton;
            skeleton.X = transform.OffsetX + (OriginX * transform.ScaleX);
            skeleton.Y = transform.OffsetY + (OriginY * transform.ScaleY);
            skeleton.ScaleX = AnimationScaleX * transform.ScaleX;
            skeleton.ScaleY = AnimationScaleY * transform.ScaleY;
            skeleton.UpdateWorldTransform(Physics.Pose);
            renderer.Draw(graphics, skeleton);
        }
    }
}
