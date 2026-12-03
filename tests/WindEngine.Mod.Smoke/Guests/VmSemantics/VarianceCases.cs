#nullable enable
namespace VmSemantics
{
    public static class VarianceCases
    {
        private class Animal(int value) { public int Value = value; }
        private sealed class Cat(int value) : Animal(value);
        private interface ISource<out T> { T Read(); }
        private interface ISink<in T> { int Write(T value); }
        private interface IInvariant<T> { }
        private delegate TOutput Map<in TInput, out TOutput>(TInput value);
        private sealed class Source<T>(T value) : ISource<T>, IInvariant<T>
        {
            T ISource<T>.Read() => value;
        }
        private readonly struct StructSource(Cat value) : ISource<Cat>
        {
            public Cat Read() => value;
        }
        private sealed class Sink : ISink<Animal>
        {
            int ISink<Animal>.Write(Animal value) => value.Value + 2;
        }
        private class BaseProducer : ISource<Animal> { public Animal Read() => new Animal(1); }
        private sealed class DerivedProducer : BaseProducer, ISource<Cat> { public new Cat Read() => new Cat(2); }
        private sealed class Roster<T>(IEnumerable<T> items) : List<T>(items);
        private sealed class Lookup<K, V>(IDictionary<K, V> items) : Dictionary<K, V>(items) where K : notnull;
        private static ISource<TBase> Widen<TDerived, TBase>(ISource<TDerived> source)
            where TDerived : class, TBase where TBase : class => source;
        private static Cat Convert(Animal value) => new Cat(value.Value + 1);
        private static bool Is<T>(object value) => value is T;

        public static int Validate()
        {
            var cat = new Cat(6);
            var source = new Source<Cat>(cat);
            var widened = Widen<Cat, Animal>(source);
            if (((ISource<Animal>)new DerivedProducer()).Read().Value != 2)
            {
                throw new Exception("Inherited exact interface masked the derived variant.");
            }

            if (!ReferenceEquals(widened.Read(), cat) || !Is<ISource<object>>(source) ||
                            Is<IInvariant<Animal>>(source) || Is<ISource<object>>(new Source<int>(9)) ||
                            !Is<ISource<Animal>>(new StructSource(cat)))
            {
                throw new Exception("Interface variance lost reference or value type identity.");
            }

            ISink<Cat> sink = new Sink();
            if (sink.Write(cat) != 8 || Is<ISink<object>>(sink))
            {
                throw new Exception("Contravariant explicit dispatch failed.");
            }

            ISource<ISource<Animal>> nested = new Source<ISource<Cat>>(source);
            if (!ReferenceEquals(cat, nested.Read().Read()))
            {
                throw new Exception("Nested covariance failed.");
            }

            object original = (Map<Animal, Cat>)Convert;
            if (!Is<Map<Cat, Animal>>(original) || ((Map<Cat, Animal>)original)(cat).Value != 7)
            {
                throw new Exception("Guest delegate variance failed.");
            }

            original = (Func<Animal, Cat>)Convert;
            if (!Is<Func<Cat, Animal>>(original) || ((Func<Cat, Animal>)original)(cat).Value != 7 ||
                Is<Func<object>>((Func<int>)(() => 1)))
            {
                throw new Exception("Framework delegate variance failed.");
            }

            var list = new List<Cat> { cat };
            var readOnly = (IReadOnlyList<Animal>)(object)list;
            if (readOnly[0] != cat || Is<IList<Animal>>(list) || !Is<IEnumerable<object>>(list))
            {
                throw new Exception("List variance or invariance failed.");
            }

            var set = new HashSet<Cat> { cat };
            var setView = (IEnumerable<Animal>)(object)set;
            using (var cursor = setView.GetEnumerator())
            {
                if (!cursor.MoveNext() || cursor.Current != cat)
                {
                    throw new Exception("Covariant set enumerator failed.");
                }
            }
            object array = new Cat[] { cat };
            if (!Is<Animal[]>(array) || !Is<IList<Animal>>(array) || ((IReadOnlyList<Animal>)array)[0] != cat ||
                Is<IEnumerable<object>>(new int[2]))
            {
                throw new Exception("Array interface variance failed.");
            }

            if (((IEqualityComparer<Cat>)EqualityComparer<object>.Default).Equals(cat, new Cat(6)))
            {
                throw new Exception("Contravariant framework comparer failed.");
            }

            var roster = new Roster<Cat>([cat]);
            roster.Add(new Cat(9));
            IReadOnlyList<Animal> rosterView = roster;
            var map = new Lookup<string, Animal>(new Dictionary<string, Animal> { ["first"] = rosterView[0] });
            map["second"] = roster[1];
            if (roster.GetType() != typeof(Roster<Cat>) || !ReferenceEquals(map["first"], cat) ||
                new Lookup<string, Animal>(map)["second"].Value != 9)
            {
                throw new Exception("Guest collection lost its derived type or base storage.");
            }

            var queue = new System.Collections.Concurrent.ConcurrentQueue<Animal>(roster);
            if (!queue.TryDequeue(out var first) || first != cat || !queue.TryPeek(out var second) || second.Value != 9 ||
                queue.Count != 1 || queue.ToArray()[0] != second)
            {
                throw new Exception("ConcurrentQueue lost its FIFO state.");
            }

            return 63;
        }
    }
}
