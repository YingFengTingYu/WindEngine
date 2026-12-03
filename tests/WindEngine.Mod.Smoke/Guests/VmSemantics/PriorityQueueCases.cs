#nullable enable
using System.Collections;

namespace VmSemantics
{
    internal static class PriorityQueueCases
    {
        private sealed class Reversed : IComparer<int>
        {
            public int Compare(int x, int y) => y.CompareTo(x);
        }

        internal static void Validate()
        {
            var comparer = new Reversed();
            var queue = new PriorityQueue<int, int>(3, comparer);
            if (queue.Count != 0 || queue.Capacity != 3 || !ReferenceEquals(comparer, queue.Comparer) ||
                queue.TryDequeue(out var value, out var priority) || value != 0 || priority != 0)
            {
                throw new Exception("Priority queue initialization or empty out parameters.");
            }

            try { queue.DequeueEnqueue(1, 1); throw new Exception("Empty queue accepted replacement."); }
            catch (InvalidOperationException) { }
            try { queue.EnsureCapacity(-1); throw new Exception("Priority queue accepted negative capacity."); }
            catch (ArgumentOutOfRangeException) { }
            if (queue.EnqueueDequeue(14, 8) != 14 || queue.Count != 0)
            {
                throw new Exception("Fast enqueue/dequeue.");
            }

            queue.EnqueueRange(new[] { (1, 1), (2, 1), (3, 1), (4, 1), (5, 1), (6, 1) });
            // The quaternary heap makes no FIFO guarantee. Compare this sequence with the CLR.
            if (queue.Dequeue() != 1 || queue.Dequeue() != 6 || queue.Dequeue() != 5)
            {
                throw new Exception("Priority ties.");
            }

            queue.EnqueueRange(new[] { 7, 8 }, 8);
            if (!queue.TryPeek(out _, out priority) || priority != 8)
            {
                throw new Exception("Custom priority ordering.");
            }

            bool found = queue.Remove(3, out value, out priority, null);
            if (!found || value != 3 || priority != 1 || queue.Remove(21, out value, out priority, null) || value != 0 || priority != 0)
            {
                throw new Exception("Priority queue remove.");
            }

            var view = queue.UnorderedItems;
            var iter = view.GetEnumerator();
            if (!iter.MoveNext())
            {
                throw new Exception("Unordered queue enumeration.");
            }

            var copy = iter;
            var first = copy.Current;
            if (!iter.MoveNext() || copy.Current != first)
            {
                throw new Exception("Copied priority enumerator.");
            }

            if (view.Count != 4 || ((IReadOnlyCollection<(int, int)>)view).Count != 4 || view.ToArray().Length != 4)
            {
                throw new Exception("Priority queue collection view.");
            }

            var boxed = new object[view.Count];
            ((ICollection)view).CopyTo(boxed, 0);
            if ((ValueTuple<int, int>)boxed[0] != first)
            {
                throw new Exception("Boxed queue pairs.");
            }

            var max = queue.DequeueEnqueue(9, 0);
            if (max != 7 && max != 8)
            {
                throw new Exception("Priority replacement.");
            }

            try { iter.MoveNext(); throw new Exception("Priority queue mutation escaped enumerator."); }
            catch (InvalidOperationException) { }
            queue.Clear();
            queue.TrimExcess();
            if (view.Count != 0 || queue.Capacity != 0)
            {
                throw new Exception("Priority queue view lifetime.");
            }

            var from = new PriorityQueue<string, int>(new[] { ("high", 2), ("low", 1) });
            if (from.Dequeue() != "low" || !ReferenceEquals(from.Comparer, Comparer<int>.Default))
            {
                throw new Exception("Priority queue heap construction.");
            }

            try { from.EnqueueRange(null!); throw new Exception("Null queue range accepted."); }
            catch (ArgumentNullException) { }
        }
    }
}
