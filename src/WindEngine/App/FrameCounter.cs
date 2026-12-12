using System.Collections.Generic;
using System.Linq;

namespace WindEngine.App
{
    public class FrameCounter
    {
        public const int MaximumSamples = 100;
        private readonly Queue<float> sampleBuffer = new();
        public long TotalFrames { get; private set; }
        public float TotalSeconds { get; private set; }
        public float AverageFramesPerSecond { get; private set; }
        public float CurrentFramesPerSecond { get; private set; }

        public bool Update(float deltaTime)
        {
            CurrentFramesPerSecond = 1.0f / deltaTime;
            this.sampleBuffer.Enqueue(CurrentFramesPerSecond);
            if (this.sampleBuffer.Count > MaximumSamples)
            {
                this.sampleBuffer.Dequeue();
                AverageFramesPerSecond = this.sampleBuffer.Average(i => i);
            }
            else
            {
                AverageFramesPerSecond = CurrentFramesPerSecond;
            }

            TotalFrames++;
            TotalSeconds += deltaTime;
            return true;
        }
    }
}
