using WindEngine.UI.Geometry;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Scrolling
{
    /// <summary>Animated targets and velocity history in local units, independent of pointer capture.</summary>
    internal sealed class UiScrollMotion
    {
        private const float MomentumFriction = 0.975f;
        private const float MaximumWheelVelocity = 1600f;
        private const float OverscrollFriction = 0.85f;
        private const float PhysicsStepSeconds = 0.01f;
        private const float StopDistance = 0.01f;
        private const float StopVelocity = 0.1f;
        private const float TargetSpringStrength = 0.1f;
        private const float VelocitySampleWindowSeconds = 0.1f;
        private float dragPendingDeltaX;
        private float dragPendingDeltaY;
        private double dragVelocityTimestamp = double.NaN;
        private bool seekScrollTarget;
        private float scrollVelocityX;
        private float scrollVelocityY;
        private float scrollTargetX;
        private float scrollTargetY;

        internal void Seek(UiPoint current, UiPoint target)
        {
            Stop();
            scrollTargetX = target.X;
            scrollTargetY = target.Y;
            seekScrollTarget = current != target;
        }

        internal void LimitTarget(float x, float y)
        {
            scrollTargetX = Math.Clamp(scrollTargetX, 0, x);
            scrollTargetY = Math.Clamp(scrollTargetY, 0, y);
        }

        internal void Impulse(UiOrientation orientation, float velocityImpulse)
        {
            seekScrollTarget = false;
            ref float velocity = ref (orientation == UiOrientation.Horizontal ? ref scrollVelocityX : ref scrollVelocityY);
            velocity = Math.Clamp(velocity + velocityImpulse, -MaximumWheelVelocity, MaximumWheelVelocity);
        }

        internal void Stop()
        {
            seekScrollTarget = false;
            scrollVelocityX = scrollVelocityY = 0;
            dragPendingDeltaX = dragPendingDeltaY = 0;
        }

        internal void StartDrag(double timestamp)
        {
            Stop();
            dragVelocityTimestamp = timestamp;
        }

        internal UiPoint Step(float x, float y, float maxX, float maxY, bool inertia, bool bounce, float spring, float targetSpring)
        {
            if (seekScrollTarget)
            {
                float strength = targetSpring == 0 ? TargetSpringStrength : Math.Clamp(targetSpring, 0, 1);
                float nextX = UpdateScrollTargetAxis(x, scrollTargetX, strength, out bool reachedX);
                float nextY = UpdateScrollTargetAxis(y, scrollTargetY, strength, out bool reachedY);
                seekScrollTarget = !reachedX || !reachedY;
                return new(Math.Clamp(nextX, 0, maxX), Math.Clamp(nextY, 0, maxY));
            }

            return new(UpdateScrollAxis(x, ref scrollVelocityX, maxX, inertia, bounce, spring),
                UpdateScrollAxis(y, ref scrollVelocityY, maxY, inertia, bounce, spring));
        }

        internal void SampleDragVelocity(float movedX, float movedY, bool sampleX, bool sampleY, double timestampSeconds)
        {
            if (!sampleX)
            {
                this.scrollVelocityX = 0f;
                this.dragPendingDeltaX = 0f;
            }
            else
            {
                this.dragPendingDeltaX += movedX;
            }

            if (!sampleY)
            {
                this.scrollVelocityY = 0f;
                this.dragPendingDeltaY = 0f;
            }
            else
            {
                this.dragPendingDeltaY += movedY;
            }

            double elapsedSeconds = timestampSeconds - this.dragVelocityTimestamp;
            if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0)
            {
                return;
            }

            float blend = (float)Math.Min(1.0, elapsedSeconds / VelocitySampleWindowSeconds);
            if (sampleX)
            {
                float sampledVelocityX = this.dragPendingDeltaX / (float)elapsedSeconds;
                this.scrollVelocityX = (blend * sampledVelocityX) + ((1f - blend) * this.scrollVelocityX);
            }

            if (sampleY)
            {
                float sampledVelocityY = this.dragPendingDeltaY / (float)elapsedSeconds;
                this.scrollVelocityY = (blend * sampledVelocityY) + ((1f - blend) * this.scrollVelocityY);
            }

            this.dragPendingDeltaX = 0f;
            this.dragPendingDeltaY = 0f;
            this.dragVelocityTimestamp = timestampSeconds;
        }

        private static float UpdateScrollAxis(float offset, ref float velocity, float maximum, bool inertia, bool bounce, float strength)
        {
            if (!inertia)
            {
                velocity = 0f;
                return Math.Clamp(offset, 0f, maximum);
            }

            if (Math.Abs(velocity) < StopVelocity)
            {
                velocity = 0f;
            }
            else
            {
                bool movingPastStart = offset <= 0f && velocity < 0f;
                bool movingPastEnd = offset >= maximum && velocity > 0f;
                bool overscrolled = offset < 0f || offset > maximum;
                offset += velocity * PhysicsStepSeconds;
                velocity *= overscrolled || movingPastStart || movingPastEnd ? OverscrollFriction : MomentumFriction;
            }

            if (!bounce)
            {
                float clampedOffset = Math.Clamp(offset, 0f, maximum);
                if (clampedOffset != offset)
                {
                    velocity = 0f;
                }

                return clampedOffset;
            }

            float target = offset < 0f ? 0f : maximum;
            if (offset < 0f || offset > maximum)
            {
                float spring = Math.Clamp(strength, 0f, 1f);
                offset += spring * (target - offset);
                if (Math.Abs(target - offset) < StopDistance && Math.Abs(velocity) < 1f)
                {
                    offset = target;
                    velocity = 0f;
                }
            }

            return offset;
        }

        private static float UpdateScrollTargetAxis(float offset, float target, float spring, out bool reached)
        {
            if (Math.Abs(target - offset) < StopDistance)
            {
                reached = true;
                return target;
            }

            reached = false;
            return offset + (spring * (target - offset));
        }
    }
}
