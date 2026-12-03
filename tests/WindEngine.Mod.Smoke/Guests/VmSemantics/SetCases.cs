#nullable enable
using System.Collections;

namespace VmSemantics
{
    public static class SetCases
    {
        private struct Tile
        {
            public int Id;
        }

        private sealed class Remainders : IEqualityComparer<int>
        {
            bool IEqualityComparer<int>.Equals(int left, int right) => left % 10 == right % 10;
            int IEqualityComparer<int>.GetHashCode(int value) => value % 10;
        }

        private static IEnumerable<int> UntilError()
        {
            yield return 7;
            throw new FormatException();
        }

        public static int Validate()
        {
            var set = new HashSet<int>(12) { 1, 2, 2 };
            ISet<int> writable = set;
            IReadOnlySet<int> readable = set;
            ICollection<int> collection = set;
            if (writable.Add(1) || collection.IsReadOnly || !writable.Add(3) || collection.Count != 3)
            {
                throw new Exception("Set did not enforce unique membership.");
            }
            collection.Add(1);
            writable.UnionWith(new[] { 2, 3, 4, 5 });
            writable.IntersectWith(new List<int> { 2, 3, 3, 4 });
            if (!readable.SetEquals(new[] { 4, 3, 2, 2 }) || !readable.IsProperSubsetOf(new[] { 2, 3, 4, 5 })
                || !readable.Overlaps(new[] { 3, 6 }) || readable.Count != 3)
            {
                throw new Exception("Set algebra failed.");
            }
            set.ExceptWith(new[] { 2, 2 });
            set.SymmetricExceptWith(new[] { 3, 3, 8, 8 });
            if (!set.SetEquals(new[] { 4, 8 }) || !set.Remove(8) || set.Remove(8))
            {
                throw new Exception("Set difference mishandled duplicates.");
            }
            var query = set.Where(x => x >= 4);
            try { set.UnionWith(UntilError()); throw new Exception("Missing source error."); }
            catch (FormatException) { }
            set.Add(6);
            if (query.Count() != 3 || !query.Any(x => x == 6) || !set.Contains(7))
            {
                throw new Exception("Deferred set enumeration missed a mutation.");
            }
            set.UnionWith(set);
            set.IntersectWith(set);
            set.SymmetricExceptWith(set);
            if (set.Count != 0)
            {
                throw new Exception("Incorrect aliasing in set operations.");
            }

            var values = new HashSet<int> { 1, 2, 3 };
            var cursor = values.GetEnumerator();
            if (cursor.Current != 0 || !cursor.MoveNext())
            {
                throw new Exception("Wrong initial cursor state.");
            }

            var clone = cursor;
            if (!clone.MoveNext() || cursor.Current == clone.Current)
            {
                throw new Exception("Set struct cursors shared state.");
            }

            if (values.Add(3) || !cursor.MoveNext())
            {
                throw new Exception("Duplicate add invalidated cursor.");
            }

            values.Remove(3);
            if (cursor.MoveNext() || cursor.Current != 0)
            {
                throw new Exception("Removed value leaked through cursor.");
            }

            values.Add(4);
            try { cursor.MoveNext(); throw new Exception("Successful add did not invalidate cursor."); }
            catch (InvalidOperationException) { }
            IEnumerator untyped = ((IEnumerable)values).GetEnumerator();
            try { _ = untyped.Current; throw new Exception("Untyped Current allowed before first item."); }
            catch (InvalidOperationException) { }
            if (!untyped.MoveNext() || (int)untyped.Current != 1)
            {
                throw new Exception("Untyped enumeration failed.");
            }

            untyped.Reset();
            if (!untyped.MoveNext() || (int)untyped.Current != 1)
            {
                throw new Exception("Untyped Reset failed.");
            }

            var array = new int[values.Count + 1];
            ((ICollection<int>)values).CopyTo(array, 1);
            if (array[0] != 0 || array[1] != 1)
            {
                throw new Exception("Wrong destination index in CopyTo.");
            }

            using var typed = ((IEnumerable<int>)values).GetEnumerator();
            if (!typed.MoveNext() || typed.Current != 1)
            {
                throw new Exception("Typed enumeration failed.");
            }

            values.Clear();
            if (typed.MoveNext() || values.Count != 0)
            {
                throw new Exception("Clear left live cursor entries.");
            }

            var tiles = new HashSet<Tile>();
            var tile = new Tile { Id = 9 };
            tiles.Add(tile);
            tile.Id = 3;
            if (!tiles.TryGetValue(new Tile { Id = 9 }, out var stored))
            {
                throw new Exception("Missing struct key.");
            }

            stored.Id = 20;
            var copies = new Tile[1];
            tiles.CopyTo(copies);
            copies[0].Id = 20;
            if (tiles.First().Id != 9 || tiles.Contains(tile))
            {
                throw new Exception("Set stored structs by reference.");
            }

            var labels = new HashSet<string?>(new string?[] { "A", null, null });
            if (labels.Count != 2 || !labels.Remove(null) || !labels.Contains("A"))
            {
                throw new Exception("Nullable element failed.");
            }

            var custom = new Remainders();
            var wrapped = new HashSet<int>(new[] { 2, 12, 14 }, custom);
            if (!ReferenceEquals(wrapped.Comparer, custom) || wrapped.Count != 2 || wrapped.Add(32) ||
                !wrapped.TryGetValue(22, out int representative) || representative != 2)
            {
                throw new Exception("Set comparer or representative value was discarded.");
            }
            if (!ReferenceEquals(values.Comparer, EqualityComparer<int>.Default))
            {
                throw new Exception("Incorrect default comparer.");
            }

            var useDefault = new HashSet<int>(3, EqualityComparer<int>.Default) { 1, 1 };
            var useNull = new HashSet<int>((IEqualityComparer<int>?)null) { 1, 1 };
            if (!ReferenceEquals(useNull.Comparer, useDefault.Comparer) || !useDefault.SetEquals(useNull))
            {
                throw new Exception("Explicit null or default comparer changed equality semantics.");
            }

            try { useNull.UnionWith(null!); throw new Exception("Missing null operand error."); }
            catch (ArgumentNullException) { }
            int total = 0;
            foreach (int key in wrapped)
            {
                total += key;
            }

            return total;
        }
    }
}
