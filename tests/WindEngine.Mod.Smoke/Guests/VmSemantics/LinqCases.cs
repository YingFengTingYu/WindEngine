namespace VmSemantics
{
    public static class LinqCases
    {
        private static int starts;
        private static int moves;
        private static int disposals;

        private static IEnumerable<int> Numbers()
        {
            starts++;
            try
            {
                for (int i = 1; i <= 5; i++)
                {
                    moves++;
                    yield return i;
                }
            }
            finally { disposals++; }
        }

        private struct Score
        {
            public int Points;
        }

        private static void CheckProjection()
        {
            int visited = 0, disposed = 0;
            System.Collections.IEnumerable Mixed()
            {
                try
                {
                    visited++;
                    yield return null;
                    yield return "skip";
                    yield return 12;
                }
                finally { disposed++; }
            }
            var filtered = Mixed().OfType<int>();
            if (visited != 0 || filtered.First() != 12 || disposed != 1 || filtered.Count() != 1 || disposed != 2)
            {
                throw new Exception("OfType did not preserve deferred enumeration or iterator disposal.");
            }

            var map = new Dictionary<int, Score>();
            IReadOnlyDictionary<int, Score> readOnly = map;
            var values = map.Values;
            var keys = map.Keys;
            if (!ReferenceEquals(readOnly.Values, values) || !ReferenceEquals(readOnly.Keys, keys) ||
                !map.TryAdd(2, new Score { Points = 13 }))
            {
                throw new Exception("Dictionary view identity or insertion.");
            }

            var first = values.GetEnumerator();
            if (map.TryAdd(2, default) || !first.MoveNext() || first.Current.Points != 13)
            {
                throw new Exception("Duplicate insertion changed dictionary state.");
            }

            var copied = first;
            map.Add(3, new Score { Points = 4 });
            if (copied.Current.Points != 13 || values.Count != 2 || !keys.Contains(3) || values.ToArray()[1].Points != 4)
            {
                throw new Exception("Dictionary views must remain live.");
            }

            try { first.MoveNext(); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Dictionary insertion did not invalidate its view enumerator.");
        }

        public static int Validate()
        {
            CheckProjection();
            starts = moves = disposals = 0;
            var selected = 0;
            var query = Numbers().Where(x => x % 2 != 0).Select(x => { selected++; return x * 10; }).Take(2);
            if (starts != 0 || selected != 0 || Numbers().Take(0).Any())
            {
                throw new Exception("LINQ ran during construction.");
            }

            using (var cursor = query.GetEnumerator())
            {
                if (!cursor.MoveNext() || cursor.Current != 10 || cursor.Current != 10 || selected != 1)
                {
                    throw new Exception("Current re-evaluated the selector.");
                }
            }
            if (moves != 1 || disposals != 1 || starts != 1)
            {
                throw new Exception("Enumeration did not stop or dispose.");
            }

            var values = query.ToArray();
            if (values.Length != 2 || values[1] != 30 || starts != 2 || moves != 4 || disposals != 2)
            {
                throw new Exception("Repeated enumeration did not restart.");
            }

            var scores = new List<Score> { new Score { Points = 7 } };
            var live = scores.Select(s => { s.Points++; return s; }).Skip(1);
            scores.Add(new Score { Points = 10 });
            var copies = live.ToList();
            if (copies.Count != 1 || copies[0].Points != 11 || scores[1].Points != 10)
            {
                throw new Exception("List or struct was captured incorrectly.");
            }

            if (Array.Empty<int>().FirstOrDefault() != 0 || scores.Take(0).FirstOrDefault().Points != 0 ||
                            new[] { 1, 2, 3 }.FirstOrDefault(x => x > 9, -5) != -5 || !query.Any(x => x == 30))
            {
                throw new Exception("Element selection failed.");
            }

            var first = Numbers().First(x => x > 2);
            if (first != 3)
            {
                throw new Exception("First predicate failed.");
            }

            int before = disposals;
            try
            {
                Numbers().Where(x => x == 2 ? throw new FormatException() : true).Count();
                throw new Exception("Predicate exception was swallowed.");
            }
            catch (FormatException) { }
            if (disposals != before + 1 || query.Count(x => x >= 10) != 2)
            {
                throw new Exception("Enumerator was not disposed while unwinding.");
            }

            return 42;
        }
    }
}
