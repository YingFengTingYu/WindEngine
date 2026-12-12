using System.Text;

namespace WindEngine.Text.Unicode;

internal sealed partial class UnicodeTextData
{
    private readonly Normalization normalization;

    // Older catalogs preceded the normalization tables and retain their original shaping behavior.
    internal static string Canonical(string text, bool compose = true) =>
        text.Length == 0 || text.Length == 1 && text[0] < 128 ? text : Data.normalization?.Convert(text, compose) ?? text;

    internal static int CanonicalCombiningClass(int scalar) => Data.normalization?.CombiningClass(scalar) ?? 0;

    private sealed class Normalization
    {
        private const int Hangul = 0xac00, Leading = 0x1100, Vowel = 0x1161, Trailing = 0x11a7;
        private const int Vowels = 21, Tails = 28, Block = Vowels * Tails, Syllables = 19 * Block;
        private readonly RangeTable classes, quickCheck;
        private readonly Dictionary<int, int[]> decompositions = [];
        private readonly Dictionary<(int, int), int> compositions = [];

        internal Normalization(BinaryReader reader)
        {
            classes = new(reader);
            quickCheck = new(reader);
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                int scalar = reader.ReadInt32();
                var parts = new int[reader.ReadByte()];
                for (int j = 0; j < parts.Length; j++) parts[j] = reader.ReadInt32();
                decompositions.Add(scalar, parts);
                if (reader.ReadBoolean()) compositions.Add((parts[0], parts[1]), scalar);
            }
        }

        internal int CombiningClass(int scalar) => classes.Get(scalar);

        internal string Convert(string text, bool compose)
        {
            int previous = 0;
            foreach (var rune in text.EnumerateRunes())
            {
                int c = rune.Value;
                int cls = classes.Get(c);
                bool changed = compose ? quickCheck.Get(c) != 0 : (uint)(c - Hangul) < Syllables || decompositions.ContainsKey(c);
                if (changed || cls != 0 && cls < previous) return Normalize(text, compose);
                previous = cls;
            }
            return text;
        }

        private void Decompose(int c, List<int> result)
        {
            int index = c - Hangul;
            if ((uint)index < Syllables)
            {
                result.Add(Leading + index / Block);
                result.Add(Vowel + index % Block / Tails);
                if (index % Tails != 0) result.Add(Trailing + index % Tails);
            }
            else if (decompositions.TryGetValue(c, out var parts))
                foreach (int part in parts) Decompose(part, result);
            else result.Add(c);
        }

        private bool Compose(int a, int b, out int result)
        {
            if ((uint)(a - Leading) < 19 && (uint)(b - Vowel) < Vowels)
            {
                result = Hangul + (a - Leading) * Block + (b - Vowel) * Tails;
                return true;
            }
            if ((uint)(a - Hangul) < Syllables && (a - Hangul) % Tails == 0 && (uint)(b - Trailing - 1) < Tails - 1)
            {
                result = a + b - Trailing;
                return true;
            }
            return compositions.TryGetValue((a, b), out result);
        }

        private string Normalize(string text, bool compose)
        {
            var parts = new List<int>(text.Length);
            foreach (var rune in text.EnumerateRunes()) Decompose(rune.Value, parts);
            for (int i = 0; i < parts.Count;)
            {
                if (classes.Get(parts[i]) == 0) { i++; continue; }
                int start = i, lastClass = 0;
                bool sorted = true;
                while (i < parts.Count)
                {
                    int cls = classes.Get(parts[i]);
                    if (cls == 0) break;
                    sorted &= cls >= lastClass;
                    lastClass = cls;
                    i++;
                }
                if (!sorted)
                {
                    var ordered = parts.GetRange(start, i - start).OrderBy(classes.Get).ToArray();
                    for (int j = 0; j < ordered.Length; j++) parts[start + j] = ordered[j];
                }
            }
            int length = parts.Count;
            if (compose)
            {
                int starter = -1, previous = 0, write = 0;
                for (int i = 0; i < parts.Count; i++)
                {
                    int c = parts[i], cls = classes.Get(c);
                    if (starter >= 0 && (previous == 0 || previous < cls) && Compose(parts[starter], c, out int combined))
                        parts[starter] = combined;
                    else
                    {
                        if (cls == 0) starter = write;
                        parts[write++] = c;
                        previous = cls;
                    }
                }
                length = write;
            }
            var value = new StringBuilder(text.Length);
            Span<char> encoded = stackalloc char[2];
            for (int i = 0; i < length; i++)
            {
                int units = new Rune(parts[i]).EncodeToUtf16(encoded);
                value.Append(encoded[..units]);
            }
            return value.Equals(text.AsSpan()) ? text : value.ToString();
        }
    }
}
