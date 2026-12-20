#nullable enable annotations
using global::Spine;
using System;

namespace WindEngine.Animation.Spine
{
    public sealed class SpineAnimation
    {
        internal SpineAnimation(SpineAsset asset)
        {
            Asset = asset ?? throw new ArgumentNullException(nameof(asset));
            Bone.yDown = true;
            Skeleton = new Skeleton(asset.SkeletonData);
            State = new AnimationState(asset.AnimationStateData);
            Skeleton.SetupPose();
            Skeleton.UpdateWorldTransform(Physics.Pose);
        }

        public SpineAsset Asset { get; }
        public Skeleton Skeleton { get; }
        public AnimationState State { get; }

        public TrackEntry SetAnimation(string animationName, bool loop, int trackIndex = 0)
        {
            return State.SetAnimation(trackIndex, animationName, loop);
        }

        public TrackEntry AddAnimation(string animationName, bool loop, float delay = 0f, int trackIndex = 0)
        {
            return State.AddAnimation(trackIndex, animationName, loop, delay);
        }

        public void SetMix(string fromAnimation, string toAnimation, float duration)
        {
            Asset.AnimationStateData.SetMix(fromAnimation, toAnimation, duration);
        }

        public void SetSkin(string skinName)
        {
            Skeleton.SetSkin(skinName);
            Skeleton.SetupPoseSlots();
        }

        public void Update(float deltaSeconds)
        {
            if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaSeconds), "Spine animation delta must be finite and non-negative.");
            }

            Skeleton.Update(deltaSeconds);
            State.Update(deltaSeconds);
            State.Apply(Skeleton);
            Skeleton.UpdateWorldTransform(Physics.Update);
        }
    }
}
