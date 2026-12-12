using WindEngine.Text.Unicode;
using static WindEngine.Text.Unicode.BidiClass;

namespace WindEngine.Text.Bidi;

// UAX #9. Levels are indexed by logical scalar. X9 controls have level -1.
internal sealed record BidiParagraph(int BaseLevel, int[] Levels, int[] VisualOrder)
{
    private readonly record struct Status(int Level, BidiClass Override, bool Isolate);

    internal static BidiParagraph Resolve(int[] scalars, int direction = -1)
    {
        var original = Array.ConvertAll(scalars, UnicodeTextData.Direction);
        var types = (BidiClass[])original.Clone();
        int n = types.Length;
        var partners = Enumerable.Repeat(-1, n).ToArray();
        var isolates = new Stack<int>();
        for (int i = 0; i < n; i++)
        {
            if (IsInitiator(types[i])) isolates.Push(i);
            else if (types[i] == PDI && isolates.TryPop(out int opener)) partners[opener] = i;
        }
        int FirstStrong(int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                if (types[i] == L) return 0;
                if (types[i] is R or AL) return 1;
                if (IsInitiator(types[i])) i = partners[i] < 0 ? end : partners[i];
            }
            return 0;
        }
        int paragraph = direction is 0 or 1 ? direction : FirstStrong(0, n);
        var stack = new Stack<Status>();
        stack.Push(new(paragraph, ON, false));
        var levels = new int[n];
        int overflowEmbeddings = 0, overflowIsolates = 0, validIsolates = 0;
        for (int i = 0; i < n; i++)
        {
            var status = stack.Peek();
            var type = types[i];
            levels[i] = status.Level;
            if (type is LRE or RLE or LRO or RLO || IsInitiator(type))
            {
                bool isolate = IsInitiator(type);
                bool rtl = type is RLE or RLO or RLI || type == FSI && FirstStrong(i + 1, partners[i] < 0 ? n : partners[i]) == 1;
                int level = rtl ? (status.Level + 1) | 1 : (status.Level + 2) & ~1;
                if (isolate && status.Override != ON) types[i] = status.Override;
                if (level <= 125 && overflowIsolates == 0 && overflowEmbeddings == 0)
                {
                    if (isolate) validIsolates++;
                    stack.Push(new(level, type == LRO ? L : type == RLO ? R : ON, isolate));
                }
                else if (isolate) overflowIsolates++;
                else if (overflowIsolates == 0) overflowEmbeddings++;
            }
            else if (type == PDI)
            {
                if (overflowIsolates > 0) overflowIsolates--;
                else if (validIsolates > 0)
                {
                    overflowEmbeddings = 0;
                    while (!stack.Pop().Isolate) { }
                    validIsolates--;
                }
                levels[i] = stack.Peek().Level;
                if (stack.Peek().Override != ON) types[i] = stack.Peek().Override;
            }
            else if (type == PDF)
            {
                if (overflowIsolates == 0)
                {
                    if (overflowEmbeddings > 0) overflowEmbeddings--;
                    else if (stack.Count > 1 && !status.Isolate) stack.Pop();
                }
            }
            else if (type == B) levels[i] = paragraph;
            else if (type != BN && status.Override != ON) types[i] = status.Override;
            if (type is LRE or RLE or LRO or RLO or PDF or BN) levels[i] = -1;
        }

        int[] explicitLevels = (int[])levels.Clone();
        int[] visible = Enumerable.Range(0, n).Where(i => levels[i] >= 0).ToArray();
        var runs = new List<List<int>>();
        var byIndex = new int[n];
        foreach (int i in visible)
        {
            if (runs.Count == 0 || levels[runs[^1][^1]] != levels[i]) runs.Add([]);
            runs[^1].Add(i);
            byIndex[i] = runs.Count - 1;
        }
        var continuation = new bool[runs.Count];
        foreach (var run in runs)
            if (partners[run[^1]] >= 0) continuation[byIndex[partners[run[^1]]]] = true;
        for (int r = 0; r < runs.Count; r++)
        {
            if (continuation[r]) continue;
            var sequence = new List<int>(runs[r]);
            while (partners[sequence[^1]] >= 0) sequence.AddRange(runs[byIndex[partners[sequence[^1]]]]);
            int first = sequence[0], last = sequence[^1];
            int before = first - 1, after = last + 1;
            while (before >= 0 && explicitLevels[before] < 0) before--;
            while (after < n && explicitLevels[after] < 0) after++;
            var sos = Strong(Math.Max(explicitLevels[first], before < 0 ? paragraph : explicitLevels[before]));
            var eos = Strong(Math.Max(explicitLevels[last], after == n || IsInitiator(original[last]) ? paragraph : explicitLevels[after]));
            ResolveSequence(sequence, scalars, original, types, levels, sos, eos);
        }
        // L1, reset paragraph separators and trailing whitespace (including isolate controls).
        bool trailing = true;
        for (int i = n - 1; i >= 0; i--)
        {
            if (levels[i] < 0) continue;
            if (original[i] is S or B) trailing = true;
            else if (original[i] is not (WS or LRI or RLI or FSI or PDI)) trailing = false;
            if (trailing) levels[i] = paragraph;
        }
        Reorder(visible, levels);
        return new(paragraph, levels, visible);
    }

    internal static void Reorder(int[] indices, int[] levels)
    {
        if (indices.Length == 0) return;
        int highest = 0, lowestOdd = 126;
        foreach (int index in indices)
        {
            int level = levels[index];
            highest = Math.Max(highest, level);
            if ((level & 1) != 0) lowestOdd = Math.Min(lowestOdd, level);
        }
        for (int level = highest; level >= lowestOdd; level--)
        {
            for (int i = 0; i < indices.Length;)
            {
                if (levels[indices[i]] < level) { i++; continue; }
                int start = i++;
                while (i < indices.Length && levels[indices[i]] >= level) i++;
                Array.Reverse(indices, start, i - start);
            }
        }
    }

    private static bool IsInitiator(BidiClass c) => c is LRI or RLI or FSI;
    private static BidiClass Strong(int level) => (level & 1) == 0 ? L : R;
    private static BidiClass AsStrong(BidiClass c) => c is EN or AN ? R : c;
    private static bool Neutral(BidiClass c) => c is B or S or WS or ON or FSI or LRI or RLI or PDI;

    private static void ResolveSequence(List<int> seq, int[] scalars, BidiClass[] original, BidiClass[] types,
        int[] levels, BidiClass sos, BidiClass eos)
    {
        BidiClass previous = sos, strong = sos;
        foreach (int i in seq)
        {
            if (types[i] == NSM) types[i] = IsInitiator(previous) || previous == PDI ? ON : previous;
            previous = types[i];
            if (types[i] == EN && strong == AL) types[i] = AN;
            if (types[i] is R or L or AL) strong = types[i];
            if (types[i] == AL) types[i] = R;
        }
        for (int k = 1; k + 1 < seq.Count; k++)
        {
            int i = seq[k];
            var left = types[seq[k - 1]];
            if (left == types[seq[k + 1]] && (types[i] == ES && left == EN || types[i] == CS && left is EN or AN))
                types[i] = left;
        }
        for (int k = 0; k < seq.Count;)
        {
            if (types[seq[k]] != ET) { k++; continue; }
            int start = k++;
            while (k < seq.Count && types[seq[k]] == ET) k++;
            if ((start > 0 && types[seq[start - 1]] == EN) || (k < seq.Count && types[seq[k]] == EN))
                for (int j = start; j < k; j++) types[seq[j]] = EN;
        }
        strong = sos;
        foreach (int i in seq)
        {
            if (types[i] is ET or ES or CS) types[i] = ON;
            if (types[i] is R or L) strong = types[i];
            if (types[i] == EN && strong == L) types[i] = L;
        }

        var open = new List<(int Position, int Close)>();
        var pairs = new List<(int First, int Last)>();
        for (int k = 0; k < seq.Count; k++)
        {
            int i = seq[k];
            if (types[i] != ON) continue;
            int bracket = UnicodeTextData.Bracket(scalars[i]);
            if (bracket > 0)
            {
                if (open.Count == 63) break;
                open.Add((k, bracket == 0x232A ? 0x3009 : bracket));
            }
            else if (bracket < 0)
            {
                int close = scalars[i] == 0x232A ? 0x3009 : scalars[i];
                int index = open.FindLastIndex(item => item.Close == close);
                if (index < 0) continue;
                pairs.Add((open[index].Position, k));
                open.RemoveRange(index, open.Count - index);
            }
        }
        BidiClass embedding = Strong(levels[seq[0]]);
        pairs.Sort();
        foreach (var (first, last) in pairs)
        {
            BidiClass found = ON;
            for (int k = first + 1; k < last; k++)
            {
                var c = AsStrong(types[seq[k]]);
                if (c is not (L or R)) continue;
                found = c;
                if (found == embedding) break;
            }
            if (found == ON) continue;
            if (found != embedding)
            {
                var preceding = sos;
                for (int k = first - 1; k >= 0; k--)
                {
                    var c = AsStrong(types[seq[k]]);
                    if (c is L or R) { preceding = c; break; }
                }
                if (preceding != found) found = embedding;
            }
            SetBracket(first);
            SetBracket(last);
            void SetBracket(int k)
            {
                types[seq[k]] = found;
                while (++k < seq.Count && original[seq[k]] == NSM) types[seq[k]] = found;
            }
        }
        for (int k = 0; k < seq.Count;)
        {
            if (!Neutral(types[seq[k]])) { k++; continue; }
            int start = k++;
            while (k < seq.Count && Neutral(types[seq[k]])) k++;
            var left = start == 0 ? sos : AsStrong(types[seq[start - 1]]);
            var right = k == seq.Count ? eos : AsStrong(types[seq[k]]);
            for (int j = start; j < k; j++) types[seq[j]] = left == right ? left : embedding;
        }
        foreach (int i in seq)
        {
            if ((levels[i] & 1) == 0) levels[i] += types[i] == R ? 1 : types[i] is EN or AN ? 2 : 0;
            else if (types[i] != R) levels[i]++;
        }
    }
}
