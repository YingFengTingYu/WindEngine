namespace WindEngine.Graphics.Metal
{
    using WindEngine;

    internal sealed class MetalFrameTimingCollector
    {
        private const string TimingStatsEnvironmentVariable = "LAWN_METAL_TIMING_STATS";
        private const int DefaultSampleFrames = 1200;
        private readonly double[] tickMilliseconds;
        private readonly double[] renderMilliseconds;
        private readonly double[] drawableAcquireMilliseconds;
        private readonly double[] finalEncodeMilliseconds;
        private readonly double[] presentDrawableMilliseconds;
        private readonly double[] commitMilliseconds;
        private readonly double[] presentMilliseconds;
        private readonly double[] frameCpuMilliseconds;
        private readonly double[] frameIntervalMilliseconds;
        private int sampleCount;
        private long tickCalls;
        private MetalFrameTimingCollector(int sampleFrames)
        {
            this.tickMilliseconds = new double[sampleFrames];
            this.renderMilliseconds = new double[sampleFrames];
            this.drawableAcquireMilliseconds = new double[sampleFrames];
            this.finalEncodeMilliseconds = new double[sampleFrames];
            this.presentDrawableMilliseconds = new double[sampleFrames];
            this.commitMilliseconds = new double[sampleFrames];
            this.presentMilliseconds = new double[sampleFrames];
            this.frameCpuMilliseconds = new double[sampleFrames];
            this.frameIntervalMilliseconds = new double[sampleFrames];
        }

        public static MetalFrameTimingCollector? CreateFromEnvironment()
        {
            string? value = Environment.GetEnvironmentVariable(TimingStatsEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(value) || value.Equals("0", StringComparison.OrdinalIgnoreCase) || value.Equals("false", StringComparison.OrdinalIgnoreCase) || value.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            int sampleFrames = DefaultSampleFrames;
            if (int.TryParse(value, out int parsedFrames))
            {
                sampleFrames = Math.Max(2, parsedFrames);
            }

            return new MetalFrameTimingCollector(sampleFrames);
        }

        public void Record(int frameTickCalls, double tickMs, double renderMs, double drawableAcquireMs, double finalEncodeMs, double presentDrawableMs, double commitMs, double presentMs, double frameCpuMs, double frameIntervalMs)
        {
            int index = this.sampleCount;
            this.tickMilliseconds[index] = tickMs;
            this.renderMilliseconds[index] = renderMs;
            this.drawableAcquireMilliseconds[index] = drawableAcquireMs;
            this.finalEncodeMilliseconds[index] = finalEncodeMs;
            this.presentDrawableMilliseconds[index] = presentDrawableMs;
            this.commitMilliseconds[index] = commitMs;
            this.presentMilliseconds[index] = presentMs;
            this.frameCpuMilliseconds[index] = frameCpuMs;
            this.frameIntervalMilliseconds[index] = frameIntervalMs;
            this.tickCalls += frameTickCalls;
            this.sampleCount++;
            if (this.sampleCount != this.tickMilliseconds.Length)
            {
                return;
            }

            double durationMs = 0.0;
            for (int i = 1; i < this.frameIntervalMilliseconds.Length; i++)
            {
                durationMs += this.frameIntervalMilliseconds[i];
            }

            double tickPerCallAverageMs = this.tickCalls == 0 ? 0.0 : Sum(this.tickMilliseconds) / this.tickCalls;
            Debug.Log(DebugType.Info, $"Metal timing stats frames={this.sampleCount}, " + $"duration={durationMs / 1000.0:0.000}s, tickCalls={this.tickCalls}, " + $"tickPerCallAvg={tickPerCallAverageMs:0.000}ms, " + $"{FormatDistribution("tickPerFrame", this.tickMilliseconds)}, " + $"{FormatDistribution("render", this.renderMilliseconds)}, " + $"{FormatDistribution("drawableAcquire", this.drawableAcquireMilliseconds)}, " + $"{FormatDistribution("finalEncode", this.finalEncodeMilliseconds)}, " + $"{FormatDistribution("presentDrawable", this.presentDrawableMilliseconds)}, " + $"{FormatDistribution("commit", this.commitMilliseconds)}, " + $"{FormatDistribution("presentTotal", this.presentMilliseconds)}, " + $"{FormatDistribution("frameCpu", this.frameCpuMilliseconds)}, " + $"{FormatDistribution("frameInterval", this.frameIntervalMilliseconds)}");
            this.sampleCount = 0;
            this.tickCalls = 0;
        }

        private static string FormatDistribution(string name, double[] values)
        {
            double average = Sum(values) / values.Length;
            Array.Sort(values);
            return $"{name}=avg:{average:0.000}/p50:{Percentile(values, 0.50):0.000}/" + $"p95:{Percentile(values, 0.95):0.000}/p99:{Percentile(values, 0.99):0.000}/" + $"max:{values[^1]:0.000}ms";
        }

        private static double Sum(double[] values)
        {
            double total = 0.0;
            for (int i = 0; i < values.Length; i++)
            {
                total += values[i];
            }

            return total;
        }

        private static double Percentile(double[] sortedValues, double percentile)
        {
            int index = Math.Clamp((int)Math.Ceiling(sortedValues.Length * percentile) - 1, 0, sortedValues.Length - 1);
            return sortedValues[index];
        }
    }
}
