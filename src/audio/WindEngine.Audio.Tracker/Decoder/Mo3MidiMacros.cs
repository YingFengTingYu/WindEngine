#nullable enable
using System;
using System.Collections.Generic;
using System.Text;

// Internal MIDI macros adapted from OpenMPT 0.8.7 Load_mo3.cpp and MIDIMacros.cpp.
// Copyright (c) 2004-2026 OpenMPT Project Developers and Contributors;
// Copyright (c) 1997-2003 Olivier Lapicque. BSD-3-Clause;
// see licenses/components/Mo3/LICENSE.OpenMPT.txt.
namespace WindEngine.Audio.Tracker.Decoder
{
    internal readonly record struct Mo3MidiMessage(byte Code, int Value);
    internal static class Mo3MidiMacros
    {
        internal static Mo3MidiMessage[][] FromHeader(ReadOnlySpan<byte> data)
        {
            Mo3MidiMessage[][] macros = new Mo3MidiMessage[144][];
            bool custom = data.Slice(0, 16).IndexOfAnyExcept((byte)0) >= 0;
            for (int i = 0; i < 128; i++)
            {
                custom |= PortableLibraryCompat.ReadAt(data, 17 + i * 2) != 0;
            }

            for (int i = 0; i < macros.Length; i++)
            {
                if (!custom)
                {
                    macros[i] = i == 0 ? [new(0, -1)] : i is >= 16 and < 32 ? [new(1, (i - 16) * 8)] : [];
                }
                else if (i < 16)
                {
                    macros[i] = PortableLibraryCompat.ReadAt(data, i) == 0 ? [] : [new((byte)(PortableLibraryCompat.ReadAt(data, i) - 1), -1)];
                }
                else
                {
                    int offset = 16 + (i - 16) * 2;
                    macros[i] = PortableLibraryCompat.ReadAt(data, offset + 1) == 0 ? [] : [new((byte)(PortableLibraryCompat.ReadAt(data, offset + 1) - 1), PortableLibraryCompat.ReadAt(data, offset))];
                }
            }

            return macros;
        }

        internal static Mo3MidiMessage[][] FromConfig(ReadOnlySpan<byte> data)
        {
            if (data.Length < 153 * 32)
            {
                throw new Mo3FormatException("midi-config", "Truncated MIDI macro configuration.");
            }

            Mo3MidiMessage[][] macros = new Mo3MidiMessage[144][];
            for (int i = 0; i < macros.Length; i++)
            {
                ReadOnlySpan<byte> source = data.Slice((i + 9) * 32, 32);
                int end = source.IndexOf((byte)0);
                string macro = Encoding.ASCII.GetString(end >= 0 ? source.Slice(0, end) : source);
                List<Mo3MidiMessage> commands = new();
                macro = macro.Replace(" ", string.Empty);
                for (int position = 0; position + 6 < macro.Length; position++)
                {
                    if (!macro.AsSpan(position, 4).SequenceEqual("F0F0"))
                    {
                        continue;
                    }

                    int code = Hex(macro[position + 4]) * 16 + Hex(macro[position + 5]);
                    if (code is < 0 or > 2)
                    {
                        continue;
                    }

                    if (macro[position + 6] == 'z')
                    {
                        commands.Add(new((byte)code, -1));
                        position += 6;
                    }
                    else if (position + 7 < macro.Length)
                    {
                        int high = Hex(macro[position + 6]);
                        int low = Hex(macro[position + 7]);
                        if (high >= 0 && low >= 0)
                        {
                            commands.Add(new((byte)code, high * 16 + low));
                        }

                        position += 7;
                    }
                }

                macros[i] = commands.ToArray();
            }

            return macros;
        }

        private static int Hex(char value) => value is >= '0' and <= '9' ? value - '0' : value is >= 'A' and <= 'F' ? value - 'A' + 10 : -1;
    }
}
