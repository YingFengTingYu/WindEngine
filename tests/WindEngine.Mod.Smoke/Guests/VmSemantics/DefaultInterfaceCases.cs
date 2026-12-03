namespace VmSemantics
{
    public static class DefaultInterfaceCases
    {
        private interface IBase { int Score() => 1; }
        private interface ILeft : IBase { int IBase.Score() => 2; }
        private interface IRight : IBase { int IBase.Score() => 3; }
        private interface IDiamond : ILeft, IRight { int IBase.Score() => 4; }
        private interface IMustImplement : ILeft { abstract int IBase.Score(); }
        private sealed class Diamond : IDiamond;
        private sealed class Left : ILeft;
        private sealed class Resolved : IMustImplement { public int Score() => 5; }
        private class Root : IBase { public virtual int Score() => 6; }
        private sealed class Child : Root { public override int Score() => 7; }
        private sealed class Hidden : Root { public new int Score() => 8; }
        private sealed class Remapped : Root, IBase { int IBase.Score() => 9; }
        private interface IValue<out T> { T Read(); int Score() => 10; }
        private interface IRefined<T> : IValue<T> { int IValue<T>.Score() => 11; }
        private sealed class Text : IRefined<string> { public string Read() => "text"; }
        private interface IMark<out T> { int Mark() => 1; }
        private interface IMarkLeft : IMark<string> { int IMark<string>.Mark() => 2; }
        private interface IMarkRight : IMark<Exception> { int IMark<Exception>.Mark() => 3; }
        private sealed class Multiple : IMarkLeft, IMarkRight;
        private interface ICounter { int Value { get; set; } void Increment() => Value++; }
        private struct Counter : ICounter { public int Value { get; set; } }
        private static void Increment<T>(ref T counter) where T : ICounter => counter.Increment();
        private static int Score<T>(T value) where T : IBase => value.Score();
        public static int Validate()
        {
            IValue<object> text = new Text();
            if (Score(new Left()) != 2 || Score(new Diamond()) != 4 || Score(new Resolved()) != 5 ||
                Score(new Child()) != 7 || Score(new Hidden()) != 6 || Score(new Remapped()) != 9 ||
                text.Score() != 11 || (string)text.Read() != "text")
            {
                throw new Exception("Interface defaults or class slot mapping failed.");
            }

            if (((IMark<object>)new Multiple()).Mark() != 2)
            {
                throw new Exception("Variant interface instantiations lost declaration order.");
            }

            var counter = new Counter();
            Increment(ref counter);
            ICounter boxed = counter;
            boxed.Increment();
            if (counter.Value != 0 || boxed.Value != 1)
            {
                throw new Exception("Default interface receiver boxing failed.");
            }

            return 79;
        }
    }
}
