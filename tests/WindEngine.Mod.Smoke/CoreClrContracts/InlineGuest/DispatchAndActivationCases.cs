using System.Reflection;
using System.Runtime.CompilerServices;

public static class DispatchAndActivationCases
{
    public static void CustomAttributeBuilderStoresDescription()
    {
        var ctor = typeof(System.Diagnostics.DebuggerTypeProxyAttribute).GetConstructor([typeof(Type)])!;
        var builder = new System.Reflection.Emit.CustomAttributeBuilder(ctor, [typeof(DispatchAndActivationCases)]);
        if (builder.GetType() != typeof(System.Reflection.Emit.CustomAttributeBuilder))
        {
            throw new InvalidOperationException("The builder lost its metadata identity.");
        }
        try { _ = new System.Reflection.Emit.CustomAttributeBuilder(ctor, []); throw new InvalidOperationException("Missing attribute argument accepted."); }
        catch (ArgumentException) { }
    }

    public static void DerivedTextReaderDispatch()
    {
        var derived = new WrappedTextReader(new StringReader("first\nsecond"));
        TextReader reader = derived;
        if (reader.Peek() != 'f' || reader.ReadLine() != "first" || reader.ReadToEnd() != "second")
        {
            throw new InvalidOperationException("Derived reader dispatch changed the input.");
        }

        reader.Close();
        reader.Dispose();
        ((IDisposable)reader).Dispose();
        if (derived.Disposals != 3)
        {
            throw new InvalidOperationException("Derived reader did not receive each disposal call.");
        }
    }

    private sealed class WrappedTextReader(TextReader source) : TextReader
    {
        public int Disposals { get; private set; }
        public override int Peek() => source.Peek();
        public override string ReadLine() => source.ReadLine();
        public override string ReadToEnd() => source.ReadToEnd();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposals++;
                source.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private interface IValue<T> where T : IValue<T>
    {
        static abstract int Score(int value);
        static abstract U Echo<U>(U value);
        static virtual int Default() => 3;
        static virtual int Property => 19;
    }

    private interface ISpecial<T> : IValue<T> where T : ISpecial<T>
    {
        static int IValue<T>.Default() => 11;
    }

    private sealed class Plain : IValue<Plain>
    {
        public static int Score(int value) => value + 1;
        public static U Echo<U>(U value) => value;
    }

    private struct Special<A> : ISpecial<Special<A>>
    {
        static int IValue<Special<A>>.Score(int value) => value + 2;
        static U IValue<Special<A>>.Echo<U>(U value) => value;
    }

    private static int Dispatch<T>() where T : IValue<T>
    {
        Func<int, int> function = T.Score;
        return function(4) + T.Echo(6) + T.Default() + T.Property;
    }

    public static void StaticMethodsAndDefaults()
    {
        if (Dispatch<Plain>() != 33 || Dispatch<Special<string>>() != 42)
        {
            throw new Exception("Incorrect static virtual dispatch.");
        }
    }

    private interface IPick { static abstract int Pick(); }
    private class Base : IPick { public static int Pick() => 1; }
    private sealed class Hidden : Base { public new static int Pick() => 2; }
    private sealed class Reimplemented : Base, IPick { public new static int Pick() => 3; }
    private static int Pick<T>() where T : IPick => T.Pick();

    public static void InheritedSlots()
    {
        if (Pick<Base>() != 1 || Pick<Hidden>() != 1 || Pick<Reimplemented>() != 3)
        {
            throw new Exception("Invalid inherited static slot.");
        }
    }

    private static int initializers;
    private sealed class PrivateTarget
    {
        static PrivateTarget() { initializers++; }
        private readonly int value;
        private PrivateTarget() { value = 17; }
        public int Read() => value;
    }
    private sealed class Broken { private Broken() { throw new FormatException(); } }
    private interface IUnconstructible { }
    private sealed class Open<T> { }
    private struct Constructed { public int Value; public Constructed() { Value = 9; } }

    private class Fields<T>
    {
        public int Visible = 1;
        private int Hidden = 2;
        internal int AssemblyOnly = 3;
        protected int Family = 4;
        protected internal int Union = 5;
        private protected int Intersection = 6;
        [NonSerialized, SpecialName] public int Annotated = 7;
        public int Sum() => Visible + Hidden + AssemblyOnly + Family + Union + Intersection + Annotated;
    }

    public static void FieldVisibility()
    {
        int checkedFields = 0;
        foreach (var field in typeof(Fields<string>).GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                               BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            int access = (field.IsPublic ? 1 : 0) | (field.IsPrivate ? 2 : 0) | (field.IsAssembly ? 4 : 0) |
                (field.IsFamily ? 8 : 0) | (field.IsFamilyOrAssembly ? 16 : 0) | (field.IsFamilyAndAssembly ? 32 : 0);
            int expected = field.Name switch
            {
                "Visible" or "Annotated" => 1,
                "Hidden" => 2,
                "AssemblyOnly" => 4,
                "Family" => 8,
                "Union" => 16,
                "Intersection" => 32,
                _ => -1
            };
#pragma warning disable SYSLIB0050 // The legacy metadata flag is part of this reflection test.
            if (access != expected || field.IsSpecialName != (field.Name == "Annotated") ||
                field.IsNotSerialized != (field.Name == "Annotated"))
            {
                throw new Exception(field.Name);
            }
#pragma warning restore SYSLIB0050
            checkedFields++;
        }
        if (checkedFields != 7 || new Fields<string>().Sum() != 28)
        {
            throw new Exception("Incomplete field metadata.");
        }
    }

    public static void ValueTypeMembers()
    {
        var type = typeof(ValueType);
        const BindingFlags declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public;
        int methods = 0;
        foreach (var member in type.GetMembers(declared))
        {
            if (member.MemberType != MemberTypes.Method || member.ReflectedType != type || member.DeclaringType != type ||
                member.Name is not ("Equals" or "GetHashCode" or "ToString"))
            {
                throw new Exception("Unexpected declared ValueType member.");
            }
            methods++;
        }
        var ctor = type.GetConstructors(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        var inherited = type.GetMethod("GetType", BindingFlags.Instance | BindingFlags.Public)!;
        if (methods != 3 || ctor.Length != 1 || !ctor[0].IsFamily || ctor[0].MemberType != MemberTypes.Constructor ||
            inherited.DeclaringType != typeof(object) || inherited.ReflectedType != type)
        {
            throw new Exception("Unexpected declaring type or constructor visibility.");
        }
    }

    private sealed class Options { public string Label { get; init; } = ""; }

    public static void InitOnlySetter()
    {
        if (new Options { Label = "wind" }.Label != "wind")
        {
            throw new Exception("Lost required-modifier setter result.");
        }
    }

    public static void ArrayMethodsAndAttributes()
    {
        const BindingFlags declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly;
        var vector = new[] { 10, 20 };
        var type = vector.GetType();
        var methods = type.GetMethods(declared);
        if (methods.Length != 3 || methods[0].Name != "Get" || methods[1].Name != "Set" || methods[2].Name != "Address" ||
            methods[2].ReturnType != typeof(int).MakeByRefType() ||
            methods[0].DeclaringType != type || methods[0].IsVirtual || methods[0].GetCustomAttributesData().Count != 0)
        {
            throw new Exception("Array-generated methods differ from the CLR.");
        }
        methods[1].Invoke(vector, [1, 42]);
        if ((int)methods[0].Invoke(vector, [1])! != 42 ||
            type.GetMethod("GetValue", declared) != null || type.GetMethod("GetLength")!.DeclaringType != typeof(Array))
        {
            throw new Exception("Array element access or inherited member lookup failed.");
        }
        var matrix = new int[2, 3];
        var get = matrix.GetType().GetMethod("Get", declared)!;
        var set = matrix.GetType().GetMethod("Set", declared)!;
        set.Invoke(matrix, [1, 2, 17]);
        if ((int)get.Invoke(matrix, [1, 2])! != 17)
        {
            throw new Exception("Invalid rectangular array methods.");
        }

        try { get.Invoke(matrix, [2, 2]); throw new Exception("Invalid array access succeeded."); }
        catch (TargetInvocationException e) when (e.InnerException is IndexOutOfRangeException) { }
        var data = type.GetCustomAttributesData();
        if (data.Count != 1 || data[0].AttributeType != typeof(SerializableAttribute) ||
            type.IsDefined(typeof(SerializableAttribute), true) || type.IsDefined(typeof(CompilerGeneratedAttribute), true))
        {
            throw new Exception("Invalid array pseudo-attribute visibility.");
        }
    }

    public static unsafe void StringConstruction()
    {
        var text = new string(' ', 4);
        object alias = text;
        if (!ReferenceEquals(alias, text))
        {
            throw new Exception("Construction changed reference identity.");
        }
        fixed (char* raw = text)
        {
            raw[0] = 'W';
            var bytes = (byte*)(raw + 1);
            bytes[0] = 0x2D;
            bytes[1] = 0x4E;
            raw[2] = '\uD83C';
            raw[3] = '\uDF31';
        }
        string[] array = [text];
        if (text != "W中🌱" || !ReferenceEquals(alias, array[0]) || text[1] != '中')
        {
            throw new Exception("Pinned UTF-16 content or alias identity was lost.");
        }
        fixed (char* pointer = text)
        fixed (char* spanPointer = text.AsSpan())
        {
            if (pointer != spanPointer || pointer[1] != '中')
            {
                throw new Exception("Read-only views lost their string storage identity.");
            }
        }
        char[] source = ['a', 'b', 'c'];
        var slice = new string(source, 1, 2);
        var fromSpan = new string(source.AsSpan());
        fixed (char* a = slice)
        fixed (char* b = fromSpan)
        {
            a[0] = 'X';
            b[0] = 'Y';
        }
        if (slice != "Xc" || fromSpan != "Ybc" || source[0] != 'a')
        {
            throw new Exception("String construction changed its source array or span.");
        }
    }

    public static void MemoryTextStreams()
    {
        using var memory = new MemoryStream();
        using (var writer = new StreamWriter(memory, System.Text.Encoding.Unicode, 128, true))
        {
            writer.Write("文\nW");
        }
        memory.Position = 0;
        using var reader = new StreamReader(memory, System.Text.Encoding.UTF8, true, 128, true);
        if (!ReferenceEquals(reader.BaseStream, memory) || reader.EndOfStream || reader.ReadLine() != "文" ||
            reader.Peek() != 'W' || reader.Read() != 'W' || !reader.EndOfStream || reader.Read() != -1)
        {
            throw new Exception("Buffered text stream decoding failed.");
        }
    }

    public static void NumericText()
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (!long.TryParse("7fffffffffffffff", System.Globalization.NumberStyles.HexNumber, culture, out long wide) ||
            wide != long.MaxValue || short.TryParse("32768", System.Globalization.NumberStyles.Integer, culture, out short small) ||
            small != 0 || double.Parse("1.5e1", culture) != 15 || uint.Parse("255", culture) != 255)
        {
            throw new Exception("Invalid numeric text or overflow result.");
        }
    }

    public static void TypeClassification()
    {
        if (!typeof(PrivateTarget).IsClass || typeof(IUnconstructible).IsClass || typeof(Constructed).IsClass ||
            !typeof(Open<>).IsClass || !typeof(Open<>).GetGenericArguments()[0].IsClass ||
            !typeof(IUnconstructible).IsAbstract || !typeof(IUnconstructible).IsInterface ||
            !typeof(int[]).IsClass || !typeof(int).MakeByRefType().IsClass || !typeof(string).IsClass || typeof(int?).IsClass ||
            typeof(IDisposable).IsClass || !typeof(IDisposable).IsInterface || !typeof(IEnumerable<int>).IsAbstract || !typeof(List<int>).IsClass)
        {
            throw new Exception("Incorrect type classification.");
        }
    }

    public static void ConstructionModes()
    {
        var raw = (PrivateTarget)RuntimeHelpers.GetUninitializedObject(typeof(PrivateTarget));
        if (initializers != 1 || raw.Read() != 0)
        {
            throw new Exception("Uninitialized allocation ran the wrong initializer.");
        }

        var field = typeof(PrivateTarget).GetField("value", BindingFlags.NonPublic | BindingFlags.Instance)!;
        field.SetValue(raw, 42);
        if (raw.Read() != 42 || ((PrivateTarget)Activator.CreateInstance(typeof(PrivateTarget), true)!).Read() != 17)
        {
            throw new Exception("Private construction or field assignment failed.");
        }

        if (((Constructed)RuntimeHelpers.GetUninitializedObject(typeof(Constructed))).Value != 0 ||
                    ((Constructed)Activator.CreateInstance(typeof(Constructed), true)!).Value != 9 ||
                    (int)RuntimeHelpers.GetUninitializedObject(typeof(int?)) != 0)
        {
            throw new Exception("Invalid boxed value.");
        }
    }

    public static void ConstructorFailures()
    {
        try { _ = Activator.CreateInstance(typeof(PrivateTarget), false); throw new Exception(); } catch (MissingMethodException) { }
        try { _ = Activator.CreateInstance(typeof(Broken), true); throw new Exception(); }
        catch (TargetInvocationException wrapped) when (wrapped.InnerException is FormatException) { }
        try { _ = RuntimeHelpers.GetUninitializedObject(null!); throw new Exception(); } catch (ArgumentNullException) { }
        try { _ = RuntimeHelpers.GetUninitializedObject(typeof(IUnconstructible)); throw new Exception(); } catch (MemberAccessException) { }
        try { _ = RuntimeHelpers.GetUninitializedObject(typeof(Open<>)); throw new Exception(); } catch (MemberAccessException) { }
        try { _ = RuntimeHelpers.GetUninitializedObject(typeof(int[])); throw new Exception(); } catch (ArgumentException) { }
    }
}
