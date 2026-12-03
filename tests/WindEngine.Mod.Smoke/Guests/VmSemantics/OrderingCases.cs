#nullable enable

namespace VmSemantics
{
    public static class OrderingCases
    {
        private sealed class LastDigit : IComparer<int>, IEqualityComparer<int>
        {
            public int Compare(int x, int y) => x % 10 - y % 10;
            public bool Equals(int x, int y) => x % 10 == y % 10;
            public int GetHashCode(int value) => value % 10;
        }

        private sealed class FailingComparer : IComparer<int>
        {
            public int Compare(int x, int y) => throw new FormatException();
        }

        private static void Check(int[] actual, params int[] expected)
        {
            if (actual.Length != expected.Length)
            {
                throw new Exception("Unexpected sequence length.");
            }

            for (int i = 0; i < expected.Length; i++)
            {
                if (actual[i] != expected[i])
                {
                    throw new Exception("Unexpected sequence element.");
                }
            }
        }

        public static int Validate()
        {
            int[] scores = [205, 203, 104, 201, 105, 204, 102];
            int groups = 0, ties = 0;
            var ordered = scores.OrderBy(x => { groups++; return x / 100; })
                .ThenByDescending(x => { ties++; return x % 2; });
            using (var cursor = ordered.GetEnumerator())
            {
                if (groups != 0 || ties != 0 || !cursor.MoveNext() || cursor.Current != 105 ||
                    groups != scores.Length || ties != scores.Length)
                {
                    throw new Exception("OrderBy evaluated a selector early or repeatedly.");
                }
            }
            Check(ordered.ToArray(), 105, 104, 102, 205, 203, 201, 204);
            scores[0] = 207;
            Check(ordered.ToArray(), 105, 104, 102, 207, 203, 201, 204);
            if (groups != 3 * scores.Length || ties != 3 * scores.Length)
            {
                throw new Exception("Ordered enumeration reused keys.");
            }

            Check(scores.OrderByDescending(x => x / 100, null).ThenBy(x => x % 2, Comparer<int>.Default).ToArray(),
                            204, 207, 203, 201, 104, 102, 105);
            var lastDigit = new LastDigit();
            Check(scores.OrderBy(x => x, lastDigit).ToArray(), 201, 102, 203, 104, 204, 105, 207);
            Check(Array.Empty<int>().OrderBy(x => x).ThenByDescending(x => x).Distinct().ToArray());

            int keys = 0;
            var distinct = scores.DistinctBy(x => { keys++; return x % 10; });
            if (keys != 0 || distinct.Take(1).First() != 207 || keys != 1)
            {
                throw new Exception("DistinctBy failed to stream the first item.");
            }

            Check(distinct.ToArray(), 207, 203, 104, 201, 105, 102);
            scores[0] = 104;
            Check(distinct.ToArray(), 104, 203, 201, 105, 102);
            if (keys != 1 + 2 * scores.Length)
            {
                throw new Exception("DistinctBy did not restart its selector or uniqueness table.");
            }

            Check(scores.Distinct(lastDigit).ToArray(), 104, 203, 201, 105, 102);
            Check(scores.DistinctBy(x => x, lastDigit).ToArray(), 104, 203, 201, 105, 102);
            Check(scores.Distinct(EqualityComparer<int>.Default).ToArray(), 104, 203, 201, 105, 204, 102);

            string?[] words = ["b", null, "a", null, "b"];
            var sorted = words.Distinct().OrderBy(s => s).ToArray();
            if (sorted.Length != 3 || sorted[0] != null || sorted[1] != "a" || sorted[2] != "b")
            {
                throw new Exception("Null ordering or equality failed.");
            }

            try { _ = scores.OrderBy((Func<int, int>)null!); throw new Exception("Expected null selector failure."); }
            catch (ArgumentNullException) { }
            try { _ = Enumerable.Distinct<int>(null!); throw new Exception("Expected null source failure."); }
            catch (ArgumentNullException) { }
            var failing = scores.OrderBy(x => x == 201 ? throw new FormatException() : x);
            try { _ = failing.ToArray(); throw new Exception("Expected deferred key selector failure."); }
            catch (FormatException) { }
            var badComparer = scores.OrderBy(x => x, new FailingComparer());
            try { _ = badComparer.ToArray(); throw new Exception("Expected deferred comparer failure."); }
            catch (InvalidOperationException) { }
            ValidateGroupsAndQueue();
            PriorityQueueCases.Validate();
            return 84;
        }

        private static void ValidateGroupsAndQueue()
        {
            var queue = new Queue<int>(new[] { 2, 3, 5 });
            var cursor = queue.GetEnumerator();
            if (!cursor.MoveNext())
            {
                throw new Exception("Queue cursor did not start.");
            }

            var copied = cursor;
            if (!cursor.MoveNext() || copied.Current != 2 || cursor.Current != 3)
            {
                throw new Exception("Queue cursor copy changed.");
            }

            queue.Enqueue(7);
            try { cursor.MoveNext(); throw new Exception("Queue mutation was not detected."); }
            catch (InvalidOperationException) { }
            if (!queue.TryDequeue(out var first) || first != 2 || string.Join(",", queue) != "3,5,7")
            {
                throw new Exception("Generic queue join mismatch.");
            }

            var words = new string?[] { "mint", null, "MINT", null, "pea" };
            int selected = 0;
            var groups = words.GroupBy(s => { selected++; return s; }, s => s?.Length ?? 0,
                (key, lengths) => (key ?? "?") + "=" + lengths.Sum(), StringComparer.OrdinalIgnoreCase);
            if (selected != 0 || string.Join(",", groups) != "mint=8,?=0,pea=3" || selected != 5 ||
                groups.Count() != 3 || selected != 10)
            {
                throw new Exception("Grouping order, null keys or deferred enumeration mismatch.");
            }

            try { _ = words.ToDictionary(s => s ?? "?", StringComparer.OrdinalIgnoreCase); throw new Exception("Duplicate key was accepted."); }
            catch (ArgumentException) { }
            try { _ = new[] { int.MaxValue, 1 }.Sum(); throw new Exception("Sum lost its checked overflow."); }
            catch (OverflowException) { }
        }
    }
}
