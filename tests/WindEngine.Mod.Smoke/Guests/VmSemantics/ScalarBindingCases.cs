#nullable enable
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace VmSemantics
{
    public static class ScalarBindingCases
    {
        private sealed class Label
        {
            public override string ToString() => "label";
        }

        private sealed class Provider : IFormatProvider, ICustomFormatter
        {
            public int Requests;
            public object? GetFormat(Type? type)
            {
                if (type != typeof(ICustomFormatter))
                {
                    return null;
                }

                Requests++;
                return this;
            }
            public string Format(string? format, object? value, IFormatProvider? provider) =>
                format == "custom" && value is Label && ReferenceEquals(provider, this) ? "override" : null!;
        }

        private readonly struct Tag : IFormattable
        {
            public string ToString(string? format, IFormatProvider? provider) =>
                provider is Provider ? "tag-" + format : "unexpected";
        }

        private static void CheckOffsetTime()
        {
            var timestamp = new DateTimeOffset(2026, 1, 2, 8, 30, 0, TimeSpan.FromMinutes(330));
            var stored = new DateTimeOffset[2];
            stored[1] = timestamp;
            object boxed = stored[1];
            var utc = DateTimeOffset.FromUnixTimeMilliseconds(timestamp.ToUnixTimeMilliseconds());
            if (stored[0].Ticks != 0 || boxed.GetType() != typeof(DateTimeOffset) || !((DateTimeOffset)boxed).EqualsExact(timestamp) ||
                utc != timestamp || utc.EqualsExact(timestamp) || utc.UtcDateTime.Hour != 3 || timestamp.Offset.TotalMinutes != 330 ||
                timestamp.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture) != "2026-01-02 08:30 +05:30" ||
                (timestamp.AddMinutes(12) - utc).TotalMinutes != 12)
            {
                throw new Exception("DateTimeOffset lost the instant, offset, or formatted representation.");
            }

            var now = DateTimeOffset.UtcNow;
            if (now.Offset.Ticks != 0 || Math.Abs((now.UtcDateTime - DateTime.UtcNow).TotalMinutes) > 1)
            {
                throw new Exception("UTC clock did not return a current UTC timestamp.");
            }
        }

        public static int Validate()
        {
            CheckOffsetTime();
            string padded = "x.y.x";
            if (padded.Trim('x') != ".y." || padded.TrimStart(new[] { 'x', '.' }) != "y.x" ||
                padded.TrimEnd(new[] { 'x', '.' }) != "x.y" || " \ttext ".Trim((char[]?)null) != "text")
            {
                throw new Exception("String trim overload mismatch.");
            }

            long timestamp = System.Diagnostics.Stopwatch.GetTimestamp();
            if (System.Diagnostics.Stopwatch.GetElapsedTime(timestamp, timestamp).Ticks != 0 ||
                System.Diagnostics.Stopwatch.GetElapsedTime(timestamp).Ticks < 0)
            {
                throw new Exception("Stopwatch elapsed timestamp mismatch.");
            }

            if (Math.Round(2.5, MidpointRounding.AwayFromZero) != 3 || Math.Round(2.5) != 2 ||
                            MathF.ScaleB(1.25f, 3) != 10f || Math.Max(9_007_199_254_740_992L, 9_007_199_254_740_993L) != 9_007_199_254_740_993L)
            {
                throw new Exception("Incorrect numeric overload or precision.");
            }

            try { Math.Abs(int.MinValue); throw new Exception("Missing checked overflow."); }
            catch (OverflowException) { }
            if (Math.DivRem(23, 4, out var remainder) != 5 || remainder != 3)
            {
                throw new Exception("Numeric out parameter was lost.");
            }

            uint bits = 0x95000001;
            if (BitOperations.PopCount(bits) != 5 || BitOperations.TrailingZeroCount(256UL) != 8 ||
                BitOperations.RotateRight(BitOperations.RotateLeft(bits, 11), 11) != bits ||
                BinaryPrimitives.ReverseEndianness((ushort)0x4321) != 0x2143)
            {
                throw new Exception("Bit arithmetic failed.");
            }

            long negativeZero = BitConverter.DoubleToInt64Bits(-0d);
            var bytes = BitConverter.GetBytes(negativeZero);
            object boxedBytes = bytes;
            if (negativeZero != long.MinValue || boxedBytes is not byte[] || BitConverter.ToInt64(bytes, 0) != negativeZero ||
                BitConverter.IsLittleEndian != (bytes[0] == 0))
            {
                throw new Exception("Bit conversion lost the sign or array identity.");
            }

            try { BitConverter.ToInt32(bytes, -1); throw new Exception("Missing offset check."); }
            catch (ArgumentOutOfRangeException) { }

            const string token = "00112233-4455-4677-8899-aabbccddeeff";
            var id = new Guid(token);
            var roundTrip = new Guid(id.ToByteArray());
            if (!Guid.TryParseExact(token, "D", out var parsed) || parsed != roundTrip ||
                parsed != Guid.Parse(token) || parsed.Version != 4 || parsed.ToString("N").Length != 32)
            {
                throw new Exception("Guid parsing or formatting failed.");
            }

            if (Guid.TryParse("broken", out parsed) || parsed != Guid.Empty || (new Guid[1])[0] != Guid.Empty)
            {
                throw new Exception("Guid default value was lost.");
            }

            object boxed = id;
            if (boxed is not Guid || (Guid)boxed != id || boxed.GetType() != typeof(Guid))
            {
                throw new Exception("Guid boxing failed.");
            }

            var duration = new TimeSpan(1, 2, 3);
            var step = TimeSpan.FromMilliseconds(1500d);
            if (duration.TotalSeconds != 3723 || (step * 2 - step).Ticks != step.Ticks || step / TimeSpan.FromSeconds(1d) != 1.5 ||
                default(TimeSpan) != TimeSpan.Zero || !(duration > step))
            {
                throw new Exception("TimeSpan arithmetic failed.");
            }

            if ("AbcAbc".LastIndexOf("AB", StringComparison.OrdinalIgnoreCase) != 3 ||
                            "AbcAbc".IndexOfAny(new char[] { 'c', 'd' }, 1, 3) != 2 ||
                            !"Abc".Contains("BC", StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception("String search overload failed.");
            }

            var pieces = "甲,乙;;丙".Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            var copy = pieces[1].ToCharArray();
            if (pieces.Length != 3 || new string(copy) != "乙" || Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(pieces[2])) != "丙")
            {
                throw new Exception("Unicode split, char array, or UTF-8 round-trip failed.");
            }

            if (!ReferenceEquals(string.Intern(new string(new char[] { '乙' })), "乙"))
            {
                throw new Exception("Mod string interning lost canonical identity.");
            }

            var provider = new Provider();
            object?[] arguments = [new Label(), 15, new Tag(), null];
            if (string.Format(provider, "{{{0:custom}}}:{1,4:X2}:{2:abc}:{0}:{3}", arguments) != "{override}:  0F:tag-abc:label:" ||
                provider.Requests != 1 || string.Format(CultureInfo.InvariantCulture, "{0:F2}", 1.25) != "1.25")
            {
                throw new Exception("Composite formats or guest format providers failed.");
            }

            try { _ = string.Format("{1:X}", 3); throw new Exception("Missing argument index error."); }
            catch (FormatException) { }
            decimal amount = 2.45m;
            if (Math.Round(amount, 1, MidpointRounding.AwayFromZero) != 2.5m || (int)(amount * 10m) != 24 ||
                string.Format(CultureInfo.InvariantCulture, "{0:F2}", amount) != "2.45")
            {
                throw new Exception("Decimal conversion or rounding failed.");
            }

            var pair = new KeyValuePair<string, Label>("id", new Label());
            if (pair.ToString() != "[id, label]" || (object)default(KeyValuePair<int, int>) == null)
            {
                throw new Exception("KeyValuePair formatting or default initialization failed.");
            }

            VerifyBuffers();
            return (int)step.TotalMilliseconds + remainder;
        }

        private static void VerifyBuffers()
        {
            byte[] bytes = [1, 2, 3, 4];
            Buffer.BlockCopy(bytes, 0, bytes, 1, 3);
            Buffer.SetByte(bytes, 2, 8);
            if (Buffer.ByteLength(bytes) != 4 || Buffer.GetByte(bytes, 2) != 8 || bytes[3] != 3)
            {
                throw new Exception("Overlapping byte copy failed.");
            }

            using var memory = new MemoryStream();
            Stream stream = memory;
            stream.Write(bytes, 0, bytes.Length);
            stream.Seek(-2, SeekOrigin.End);
            stream.WriteByte(9);
            stream.Position = 1;
            var output = new byte[2];
            if (stream.Read(output, 0, 2) != 2 || output[0] != 1 || output[1] != 9 || stream.Length != 4)
            {
                throw new Exception("Memory stream seek/write/read failed.");
            }

            memory.Dispose();
            if (memory.ToArray()[2] != 9)
            {
                throw new Exception("Closed memory stream lost its buffer.");
            }

            try { stream.ReadByte(); throw new Exception("Read succeeded after disposal."); }
            catch (ObjectDisposedException) { }

            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            TextWriter text = writer;
            text.NewLine = "\n";
            text.Write("abc");
            text.WriteLine(12);
            text.Write("{0,4:X2}", 10);
            writer.Close();
            if (writer.ToString() != "abc12\n  0A")
            {
                throw new Exception("StringWriter formatting failed.");
            }
        }
    }
}
