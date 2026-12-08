using WindEngine.Audio.Mo3;
using WindEngine.Audio.Mo3.Playback;
using System;

namespace WindEngine
{
    internal sealed class Mo3MusicPlayback : MusicPlayback
    {
        private readonly Mo3Player player;
        private readonly float[] channelVolumes;
        private readonly float[] seekPrimeBuffer = new float[StereoChannels];
        private bool hasSeekPrime;
        private bool disposed;
        private int startOrder;
        private Mo3Player.SequenceTimeline timeline;
        private double seekTimeCorrection;
        private double sequenceStartPosition;
        public Mo3MusicPlayback(int songId, ReadOnlyMemory<byte> data, Mo3Module module, Func<double> globalVolumeProvider, int outputSampleRate) : base(songId, globalVolumeProvider, outputSampleRate)
        {
            Data = data;
            Module = module;
            this.player = new Mo3Player(module, outputSampleRate);
            this.channelVolumes = new float[module.ChannelCount];
            Array.Fill(this.channelVolumes, 1f);
        }

        internal ReadOnlyMemory<byte> Data { get; }
        internal Mo3Module Module { get; }
        public override bool IsStream => false;

        public override void Play(int offset, bool loop)
        {
            base.Play(offset, loop);
            this.player.RepeatCount = loop ? -1 : 0;
        }

        public override void PlayFromOrder(int order, bool loop)
        {
            Play(Math.Max(0, order), loop);
        }

        public override void MixInto(float[] destination, int frameCount)
        {
            if (!IsActive || this.disposed)
            {
                return;
            }

            if (frameCount < 0 || frameCount > destination.Length / StereoChannels)
            {
                throw new ArgumentOutOfRangeException(nameof(frameCount));
            }

            // Keep the original native adapter's caller read boundaries. Additional scratch
            // chunks change OpenMPT's integer DC-offset decay, even when the frame count agrees.
            // The player's additive path preserves those boundaries without allocating a buffer.
            float gain = CurrentGain();
            int destinationFrame = 0;
            if (this.hasSeekPrime && frameCount > 0)
            {
                if (gain > 0f)
                {
                    destination[0] += this.seekPrimeBuffer[0] * gain;
                    destination[1] += this.seekPrimeBuffer[1] * gain;
                }

                this.hasSeekPrime = false;
                destinationFrame = 1;
            }

            while (destinationFrame < frameCount)
            {
                int renderedFrames = this.player.ReadAndMixInterleavedStereo(destination.AsSpan(destinationFrame * StereoChannels, (frameCount - destinationFrame) * StereoChannels), gain);
                if (renderedFrames <= 0)
                {
                    Stop();
                    break;
                }

                destinationFrame += renderedFrames;
            }
        }

        public override void Dispose()
        {
            this.disposed = true;
            Stop();
        }

        public override (int Order, int Row)? TrackerPosition
        {
            get
            {
                int order = player.CurrentOrder;
                int row = player.CurrentRow;
                return order < 0 || row < 0 ? null : (order, row);
            }
        }

        public override uint GetMusicOrder()
        {
            if (TrackerPosition is not (int order, int row))
            {
                return uint.MaxValue;
            }

            // The game retains BASS's historical row unit: four units per tracker row.
            return ((uint)row * 4u << 16) | ((uint)order & 0xffff);
        }

        public override double GetPositionSeconds()
        {
            double duration = GetDurationSeconds();
            double position = Math.Max(0, this.player.PositionSeconds - this.sequenceStartPosition + this.seekTimeCorrection);
            return Loop && duration > 0 ? position % duration : position;
        }

        public override double GetDurationSeconds()
        {
            this.timeline ??= this.player.GetSequenceTimeline(this.startOrder);
            return this.timeline.Duration;
        }

        public override bool SetPositionSeconds(double seconds)
        {
            if (!double.IsFinite(seconds) || GetDurationSeconds() <= 0 || this.timeline.Rows.Count == 0)
            {
                return false;
            }

            seconds = Math.Clamp(seconds, 0, this.timeline.Duration);
            (int Order, int Row, double Seconds) target = this.timeline.Rows[0];
            foreach ((int Order, int Row, double Seconds) row in this.timeline.Rows)
            {
                if (row.Seconds > seconds)
                {
                    break;
                }

                target = row;
            }

            Seek(target.Order, target.Row);
            this.seekTimeCorrection = this.sequenceStartPosition + target.Seconds + 1.0 / OutputSampleRate - this.player.PositionSeconds;
            return true;
        }

        public override int GetMusicBpm()
        {
            return this.player.CurrentTempo;
        }

        public override void SetMusicBpm(int bpm)
        {
            this.player.Tempo = Math.Clamp(bpm, 32, 512);
        }

        public override int GetMusicSpeed()
        {
            return this.player.CurrentSpeed;
        }

        public override void SetMusicSpeed(int speed)
        {
            this.player.Speed = Math.Clamp(speed, 1, 65535);
        }

        public override void SetTrackVolume(int track, float volume)
        {
            if ((uint)track >= (uint)this.channelVolumes.Length)
            {
                return;
            }

            this.channelVolumes[track] = Math.Clamp(volume, 0f, 1f);
            ApplyChannelVolume(track);
        }

        public override void SetOrderPosition(int order)
        {
            Seek(Math.Max(0, order));
        }

        public override void SetDecodePosition(int position)
        {
            // As in the native backend, byte offsets apply only to streams. MO3 accepts zero
            // here to restart; order offsets are supplied through SetOrderPosition instead.
            if (position == 0)
            {
                Seek(0);
            }
        }

        public override void SetAmplify(double amp)
        {
            int millibel = (int)Math.Round(2000.0 * Math.Log10(Math.Max(0.01, amp)));
            this.player.MasterGain = Math.Pow(10.0, millibel / 2000.0);
        }

        protected override void SeekForPlay(int offset)
        {
            if (offset >= 0)
            {
                this.startOrder = offset;
                this.timeline = null;
                Seek(offset);
                this.sequenceStartPosition = this.player.PositionSeconds - (this.hasSeekPrime ? 1.0 / OutputSampleRate : 0);
            }
        }

        private void Seek(int order, int row = 0)
        {
            if (!this.player.SetPositionOrderRow(order, row))
            {
                return;
            }

            this.seekTimeCorrection = 0;
            // The player resets active samples when seeking (seek.sync_samples=false).
            // Restore interactive gains, then execute the first tick immediately so Music.cs
            // can query the destination BPM/speed before committing all three playback layers.
            for (int channel = 0; channel < this.channelVolumes.Length; channel++)
            {
                ApplyChannelVolume(channel);
            }

            this.hasSeekPrime = this.player.ReadInterleavedStereo(this.seekPrimeBuffer) == 1;
        }

        private void ApplyChannelVolume(int channel)
        {
            float volume = this.channelVolumes[channel];
            // Native channel mute freezes sample/envelope progress after the current tick, but
            // still processes notes and global effects. Gain zero alone has different semantics.
            this.player.SetChannelVolume(channel, volume);
            this.player.SetChannelMuteStatus(channel, volume <= 0.0001f);
        }
    }
}
