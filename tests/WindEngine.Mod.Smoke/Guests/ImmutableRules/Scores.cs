using System.Collections.Immutable;

namespace ImmutableRules
{
    public static class Scores
    {
        public static int FromStack(int points)
        {
            var previous = ImmutableStack<int>.Empty.Push(points);
            var current = previous.Push(4);
            return current.Peek() * 10 + current.Pop().Peek() + (previous.Pop().IsEmpty ? 1 : 0);
        }
    }
}
