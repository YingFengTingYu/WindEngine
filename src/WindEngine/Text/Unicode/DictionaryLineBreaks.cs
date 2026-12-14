using WindEngine.Fonts;
using WindEngine.IO;
using WindEngine.Resources;
using WindEngine.Text.Shaping;

namespace WindEngine.Text.Unicode;

// The original ICU release-77-1 dictionaries, including notices, are in the engine bundle.
// https://github.com/unicode-org/icu/tree/release-77-1/icu4c/source/data/brkitr/dictionaries
internal sealed class DictionaryLineBreaks(EngineResources resources = null)
{
    internal static DictionaryLineBreaks Standalone { get; } = new();

    internal static DictionaryLineBreaks Resolve(Font font, DictionaryLineBreaks inherited = null) =>
        font?.DictionaryBreaks ?? inherited ?? Standalone;

    private sealed class Lexicon
    {
#if NET9_0_OR_GREATER
        internal readonly HashSet<string> Words = new(StringComparer.Ordinal);
#else
        // Store slices so candidate words can be probed without allocating a substring.
        private sealed class WordComparer : IEqualityComparer<ReadOnlyMemory<char>>
        {
            public bool Equals(ReadOnlyMemory<char> x, ReadOnlyMemory<char> y) => x.Span.SequenceEqual(y.Span);
            public int GetHashCode(ReadOnlyMemory<char> word) => BclCompat.HashChars(word.Span);
        }

        internal readonly HashSet<ReadOnlyMemory<char>> Words = new(new WordComparer());
#endif
        internal int Longest { get; }

        internal Lexicon(ReadOnlyMemory<byte> bytes)
        {
            using var reader = new StreamReader(new ReadOnlyMemoryStream(bytes));
            while (reader.ReadLine() is { } line)
            {
                string word = line.Trim();
                if (word.Length == 0 || word[0] == '#') continue;
#if NET9_0_OR_GREATER
                Words.Add(word);
#else
                Words.Add(word.AsMemory());
#endif
                Longest = Math.Max(Longest, word.Length);
            }
        }
    }

    private readonly Lazy<Lexicon> thai = CreateLexicon(resources?.ThaiDictionary, nameof(EngineResources.ThaiDictionary));
    private readonly Lazy<Lexicon> burmese = CreateLexicon(resources?.BurmeseDictionary, nameof(EngineResources.BurmeseDictionary));

    private static Lazy<Lexicon> CreateLexicon(ResourceRef<BinaryResource> resource, string name) => new(() => resource != null
        ? EngineTextResources.Read(resource, static bytes => new Lexicon(bytes))
        : EngineTextResources.ReadStandalone(name, static bytes => new Lexicon(bytes)));

    internal bool[] Opportunities(string text)
    {
        var allowed = UnicodeBreaks.Opportunities(text);
        MarkWords(text, allowed, includeRunEdges: false);
        return allowed;
    }

    internal bool[] WordBoundaries(string text)
    {
        var boundaries = UnicodeBreaks.WordBoundaries(text);
        MarkWords(text, boundaries, includeRunEdges: true);
        return boundaries;
    }

    private void MarkWords(string text, bool[] allowed, bool includeRunEdges)
    {
        for (int at = 0; at < text.Length;)
        {
            var dictionary = Script(text[at]);
            if (dictionary == null) { at++; continue; }
            int start = at;
            var offsets = new List<int> { at };
            do
            {
                at += UnicodeBreaks.GraphemeLength(text.AsSpan(at));
                offsets.Add(at);
            } while (at < text.Length && Script(text[at]) == dictionary);
            if (includeRunEdges)
            {
                allowed[start] = allowed[at] = true;
                for (int i = 1; i < offsets.Count - 1; i++) allowed[offsets[i]] = false;
            }
            if (at - start > 1 && offsets.Count > 2) Segment(text, offsets, dictionary.Value, allowed);
        }
    }

    private Lazy<Lexicon> Script(char c)
    {
        var dictionary = c switch
        {
            >= '\u0e00' and <= '\u0e7f' => thai,
            >= '\u1000' and <= '\u109f' or >= '\ua9e0' and <= '\ua9ff' or >= '\uaa60' and <= '\uaa7f' => burmese,
            _ => null
        };
        return dictionary != null && UnicodeTextData.LineBreak(c) == LineClass.SA ? dictionary : null;
    }

    // Minimize unknown graphemes first, then word count. Keep consecutive unknown graphemes together.
    private static void Segment(string text, List<int> offsets, Lexicon dictionary, bool[] allowed)
    {
#if NET9_0_OR_GREATER
        var lookup = dictionary.Words.GetAlternateLookup<ReadOnlySpan<char>>();
#endif
        int end = offsets.Count - 1;
        var best = new (int Unknown, int Words, int Next, bool Known)[end + 1];
        for (int i = end - 1; i >= 0; i--)
        {
            var tail = best[i + 1];
            best[i] = (tail.Unknown + 1, tail.Words, i + 1, false);
            for (int j = i + 1; j <= end; j++)
            {
                int length = offsets[j] - offsets[i];
                if (length > dictionary.Longest) break;
#if NET9_0_OR_GREATER
                if (!lookup.Contains(text.AsSpan(offsets[i], length))) continue;
#else
                if (!dictionary.Words.Contains(text.AsMemory(offsets[i], length))) continue;
#endif
                tail = best[j];
                if (tail.Unknown < best[i].Unknown || tail.Unknown == best[i].Unknown && tail.Words + 1 <= best[i].Words)
                    best[i] = (tail.Unknown, tail.Words + 1, j, true);
            }
        }
        for (int i = 0; best[i].Next < end; i = best[i].Next)
        {
            int next = best[i].Next, at = offsets[next];
            if ((best[i].Known || best[next].Known) && text[at] is not ('\u0e2f' or '\u0e46') && text[at - 1] != '\u1039')
                allowed[at] = true;
        }
    }
}
