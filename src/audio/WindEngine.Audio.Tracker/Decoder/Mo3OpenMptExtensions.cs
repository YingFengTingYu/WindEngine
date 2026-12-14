#nullable enable
using System;
using System.Buffers.Binary;
using System.Text;

// Extended instrument properties adapted from OpenMPT 0.8.7 InstrumentExtensions.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors.
// BSD-3-Clause; see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder
{
    internal static class Mo3OpenMptExtensions
    {
        // Load_mo3.cpp converts old ModPlug pitch envelopes from XM loop semantics.
        public static void ConvertLegacyPitchEnvelope(Mo3Envelope envelope, Mo3ModuleType type)
        {
            envelope.ReleasePoint = 255;
            if (type == Mo3ModuleType.Xm)
            {
                return;
            }

            if (envelope.Loop && envelope.SustainPoint > envelope.LoopEndPoint)
            {
                envelope.Sustain = false;
            }

            if (!envelope.Loop && !envelope.Sustain && !envelope.Points.IsEmpty)
            {
                envelope.Sustain = true;
                envelope.SustainPoint = envelope.SustainEndPoint = envelope.Points.Length - 1;
            }

            int end = envelope.LoopEndPoint;
            if (!envelope.Loop || end <= envelope.LoopStartPoint || end >= envelope.Points.Length)
            {
                return;
            }

            Mo3EnvelopePoint before = PortableLibraryCompat.ReadAt(envelope.Points.Span, end - 1);
            Mo3EnvelopePoint after = PortableLibraryCompat.ReadAt(envelope.Points.Span, end);
            if (after.Tick - 1 <= before.Tick)
            {
                envelope.LoopEndPoint--;
                return;
            }

            Mo3EnvelopePoint[] points = new Mo3EnvelopePoint[envelope.Points.Length + 1];
            envelope.Points.Span.Slice(0, end).CopyTo(points);
            envelope.Points.Span.Slice(end).CopyTo(points.AsSpan(end + 1));
            int value = before.Value * 1024 + (after.Value - before.Value) * 1024 * (after.Tick - before.Tick - 1) / (after.Tick - before.Tick);
            points[end] = new Mo3EnvelopePoint(after.Tick - 1, (value + 512) / 1024);
            envelope.Points = points;
        }

        public static void Read(ReadOnlyMemory<byte> chunk, Mo3Instrument[] instruments)
        {
            Mo3BinaryReader reader = new(chunk);
            foreach (string name in new[]
            {
                "PNAM",
                "CNAM"
            }

            )
            {
                if (reader.Remaining >= 4 && chunk.Span.Slice(reader.Position, 4).SequenceEqual(Encoding.ASCII.GetBytes(name)))
                {
                    reader.Read(4);
                    uint length = reader.UInt32();
                    if (length > reader.Remaining)
                    {
                        throw new Mo3FormatException("openmpt-properties", "Truncated OpenMPT names.");
                    }

                    reader.Read((int)length);
                }
            }

            if (reader.Remaining >= 4 && chunk.Span.Slice(reader.Position, 4).SequenceEqual("XTPM"u8))
            {
                reader.Read(4);
                while (reader.Remaining >= 6 && !chunk.Span.Slice(reader.Position, 4).SequenceEqual("STPM"u8))
                {
                    byte[] id = reader.Read(4).ToArray();
                    Array.Reverse(id);
                    string property = Encoding.ASCII.GetString(id);
                    int size = reader.UInt16();
                    foreach (Mo3Instrument instrument in instruments)
                    {
                        ReadInstrument(instrument, property, reader.Read(size).Span);
                    }
                }
            }

            foreach (Mo3Instrument instrument in instruments)
            {
                foreach (Mo3Envelope envelope in new[]
                {
                    instrument.VolumeEnvelope,
                    instrument.PanningEnvelope,
                    instrument.PitchEnvelope
                }

                )
                {
                    int count = envelope.Points.Length;
                    if (envelope.Enabled && (count == 0 || envelope.Sustain && (envelope.SustainPoint >= count || envelope.SustainEndPoint >= count || envelope.SustainPoint > envelope.SustainEndPoint) || envelope.Loop && (envelope.LoopStartPoint >= count || envelope.LoopEndPoint >= count || envelope.LoopStartPoint > envelope.LoopEndPoint)))
                    {
                        throw new Mo3FormatException("openmpt-properties", "Invalid extended envelope points.");
                    }

                    if (envelope.ReleasePoint >= count)
                    {
                        envelope.ReleasePoint = 255;
                    }

                    for (int point = 1; point < count; point++)
                    {
                        if (PortableLibraryCompat.ReadAt(envelope.Points.Span, point).Tick < PortableLibraryCompat.ReadAt(envelope.Points.Span, point - 1).Tick)
                        {
                            throw new Mo3FormatException("openmpt-properties", "Unordered extended envelope ticks.");
                        }
                    }
                }
            }

            if (reader.Remaining != 0)
            {
                throw new Mo3FormatException("openmpt-properties", "Unsupported or truncated OpenMPT song properties.");
            }
        }

        private static uint Integer(ReadOnlySpan<byte> bytes)
        {
            uint result = 0;
            for (int index = 0; index < Math.Min(4, bytes.Length); index++)
            {
                result |= (uint)PortableLibraryCompat.ReadAt(bytes, index) << (index * 8);
            }

            return result;
        }

        private static void ReadInstrument(Mo3Instrument instrument, string property, ReadOnlySpan<byte> bytes)
        {
            uint raw = Integer(bytes);
            int value = (int)Math.Min(raw, int.MaxValue);
            switch (property)
            {
                case "FO..":
                    instrument.FadeOut = Math.Min(value, 65536);
                    break;
                case "MPWD":
                    instrument.MidiPitchWheelDepth = unchecked((sbyte)raw);
                    break;
                case "GV..":
                    instrument.GlobalVolume = Math.Min(value, 64);
                    break;
                case "P...":
                    instrument.DefaultPanning = Math.Min(value, 256);
                    if (instrument.Panning >= 0)
                    {
                        instrument.Panning = instrument.DefaultPanning;
                    }

                    break;
                case "NNA.":
                    instrument.NewNoteAction = (byte)Math.Min(value, 3);
                    break;
                case "DCT.":
                    instrument.DuplicateCheck = (byte)Math.Min(value, 3);
                    break;
                case "DNA.":
                    instrument.DuplicateAction = (byte)Math.Min(value, 2);
                    break;
                case "PS..":
                    instrument.PanSwing = Math.Min(value, 64);
                    break;
                case "VS..":
                    instrument.VolumeSwing = Math.Min(value, 100);
                    break;
                case "IFC.":
                    instrument.FilterCutoff = (value & 128) != 0 ? value & 127 : -1;
                    break;
                case "IFR.":
                    instrument.FilterResonance = (value & 128) != 0 ? value & 127 : -1;
                    break;
                case "PPS.":
                    instrument.PitchPanSeparation = unchecked((sbyte)raw);
                    break;
                case "PPC.":
                    instrument.PitchPanCenter = Math.Min(value, 119);
                    break;
                case "VR..":
                    instrument.VolumeRampUp = Math.Min(value, 1000000);
                    break;
                case "PTTL":
                    instrument.PitchTempoLock = instrument.PitchTempoLock % 10000 + (raw & 65535) * 10000;
                    break;
                case "FTTP":
                    instrument.PitchTempoLock = instrument.PitchTempoLock / 10000 * 10000 + (raw & 65535) % 10000;
                    break;
                case "NM[.":
                    byte[] notes = instrument.NoteMap.ToArray();
                    bytes.Slice(0, Math.Min(bytes.Length, notes.Length)).CopyTo(notes);
                    instrument.NoteMap = notes;
                    break;
                case "VFLG":
                    EnvelopeFlags(instrument.VolumeEnvelope, value);
                    break;
                case "AFLG":
                    EnvelopeFlags(instrument.PanningEnvelope, value);
                    break;
                case "PFLG":
                    EnvelopeFlags(instrument.PitchEnvelope, value);
                    break;
                case "dF..":
                    EnvelopeFlags(instrument.VolumeEnvelope, (value & 1) | ((value & 2) << 1) | ((value & 4) >> 1) | ((value & 0x800) >> 8));
                    EnvelopeFlags(instrument.PanningEnvelope, ((value & 8) >> 3) | ((value & 16) >> 2) | ((value & 32) >> 4) | ((value & 0x1000) >> 9));
                    EnvelopeFlags(instrument.PitchEnvelope, ((value & 64) >> 6) | ((value & 128) >> 5) | ((value & 256) >> 7) | ((value & 0x2000) >> 10) | ((value & 0x400) >> 6));
                    instrument.Panning = (value & 0x200) != 0 ? instrument.DefaultPanning : -1;
                    instrument.Muted = (value & 0x4000) != 0;
                    break;
                case "R...":
                    if (value <= 5)
                    {
                        instrument.ResamplingMode = value;
                    }

                    break;
                case "CS..":
                    instrument.CutoffSwing = value & 255;
                    break;
                case "RS..":
                    instrument.ResonanceSwing = value & 255;
                    break;
                case "FM..":
                    instrument.FilterMode = value & 255;
                    break;
                case "PERN":
                    instrument.PitchEnvelope.ReleasePoint = Math.Min(value, 255);
                    break;
                case "AERN":
                    instrument.PanningEnvelope.ReleasePoint = Math.Min(value, 255);
                    break;
                case "VERN":
                    instrument.VolumeEnvelope.ReleasePoint = Math.Min(value, 255);
                    break;
                default:
                    ReadEnvelopeProperty(instrument, property, bytes, value);
                    break;
            }
        }

        private static void EnvelopeFlags(Mo3Envelope envelope, int flags)
        {
            envelope.Enabled = (flags & 1) != 0;
            envelope.Loop = (flags & 2) != 0;
            envelope.Sustain = (flags & 4) != 0;
            envelope.Carry = (flags & 8) != 0;
            envelope.Filter = (flags & 16) != 0;
        }

        private static void ReadEnvelopeProperty(Mo3Instrument instrument, string property, ReadOnlySpan<byte> bytes, int value)
        {
            Mo3Envelope? envelope = property.StartsWith("Pi", StringComparison.Ordinal) ? instrument.PitchEnvelope : property[0] == 'V' ? instrument.VolumeEnvelope : property[0] == 'P' ? instrument.PanningEnvelope : null;
            if (envelope == null)
            {
                return;
            }

            string suffix = property.TrimEnd('.').Substring(property.StartsWith("Pi", StringComparison.Ordinal) ? 2 : 1);
            switch (suffix)
            {
                case "LS":
                    envelope.LoopStartPoint = value;
                    break;
                case "LE":
                    envelope.LoopEndPoint = value;
                    break;
                case "SB":
                    envelope.SustainPoint = value;
                    break;
                case "SE":
                    envelope.SustainEndPoint = value;
                    break;
                case "E":
                    Mo3EnvelopePoint[] resized = new Mo3EnvelopePoint[Math.Min(value, 240)];
                    envelope.Points.Span.Slice(0, Math.Min(envelope.Points.Length, resized.Length)).CopyTo(resized);
                    envelope.Points = resized;
                    break;
                case "P[":
                case "E[":
                    Mo3EnvelopePoint[] points = envelope.Points.ToArray();
                    bool ticks = suffix == "P[";
                    int count = Math.Min(points.Length, bytes.Length / (ticks ? 2 : 1));
                    for (int index = 0; index < count; index++)
                    {
                        points[index] = ticks ? points[index] with
                        {
                            Tick = BinaryPrimitives.ReadUInt16LittleEndian(bytes.Slice(index * 2))
                        }

                        : points[index] with
                        {
                            Value = Math.Min(64, (int)PortableLibraryCompat.ReadAt(bytes, index))
                        };
                    }

                    envelope.Points = points;
                    break;
            }
        }
    }
}
