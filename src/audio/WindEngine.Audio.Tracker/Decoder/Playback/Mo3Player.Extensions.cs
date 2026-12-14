#nullable enable
using System;

// Parameter extensions adapted from OpenMPT 0.8.7 soundlib/Snd_fx.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder.Playback
{
    public sealed partial class Mo3Player
    {
        private void ProcessMicroTuning(ref XmChannel channel, int index, bool firstTick)
        {
            if (channel.Cell.Effect is not (XmEffect.Finetune or XmEffect.SmoothFinetune) || !firstTick && channel.Cell.Effect == XmEffect.Finetune)
            {
                return;
            }

            int target = ExtendedParameter(index, channel.Cell, out _) - 32768;
            int ticksLeft = (this.speed + this.frameDelay) * (this.patternDelay + 1) - CurrentTick;
            channel.MicroTuning = channel.Cell.Effect == XmEffect.SmoothFinetune && ticksLeft > 1 ? channel.MicroTuning + (target - channel.MicroTuning) / ticksLeft : target;
        }

        private static int RememberTempo(ref int memory, int value)
        {
            if (value == 0)
            {
                return memory;
            }

            memory = value & 255;
            return value;
        }

        private int ExtendedParameter(int channel, Mo3Cell cell, out int extendedRows) => ExtendedParameter(this.module.Patterns[PortableLibraryCompat.ReadAt(this.module.Orders.Span, CurrentOrder)], CurrentRow, channel, cell, out extendedRows);
        private int ExtendedParameter(Mo3Pattern pattern, int row, int channel, Mo3Cell cell, out int extendedRows)
        {
            int maximum = cell.Effect == XmEffect.SampleOffset ? 2 : 1;
            int value = cell.Parameter;
            extendedRows = 0;
            for (int next = row + 1; next < Math.Min(pattern.RowCount, row + maximum + 1); next++)
            {
                Mo3Cell extension = pattern.GetCell(next, channel);
                if (extension.Effect != XmEffect.ParameterExtension)
                {
                    break;
                }

                if (cell.Effect == XmEffect.SpeedTempo && this.module.ModuleType == Mo3ModuleType.Xm && value >= 32 && value < 256)
                {
                    value -= 32;
                }

                value = (value << 8) | extension.Parameter;
                extendedRows++;
            }

            if (extendedRows == 0 && cell.Effect is XmEffect.Finetune or XmEffect.SmoothFinetune)
            {
                value <<= 8;
            }

            return value;
        }
    }
}
