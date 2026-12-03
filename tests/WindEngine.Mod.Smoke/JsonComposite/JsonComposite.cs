using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;

public static class JsonCompositeProbe
{
    public static void Main(string[] arg)
    {
        switch (arg[0])
        {
            case nameof(Shapes): Shapes(); break;
            case nameof(InterfaceAndStruct): InterfaceAndStruct(); break;
            case nameof(Annotations): Annotations(); break;
            case nameof(Errors): Errors(); break;
            case nameof(Depth): Depth(); break;
        }
    }

    private record Shape<T>(T Value)
    {
        public virtual int Score => 11;
        public static int Unrelated => 1000;
        public int ExcludedField = 900;
        public int this[int i] => i;
    }

    private sealed record Detail(string Text) : Shape<string>(Text)
    {
        public override int Score => 23;
        public bool IsHighlighted => true;
    }

    private sealed record Nested(Shape<string> Declared, object Dynamic, IReadOnlyList<Shape<string>> Items,
        IReadOnlyList<Shape<string>> ArrayItems, IReadOnlyList<Shape<string>> View,
        object[] Mixed, DateTimeOffset CapturedAt);

    public static void Shapes()
    {
        var detail = new Detail("A<&");
        var list = new List<Detail> { detail };
        var values = new Nested(detail, detail, list, new[] { detail }, list.AsReadOnly(),
            new object[] { detail, new object(), new[] { true, false }, new byte[] { 232 }, (byte)4 },
            new DateTimeOffset(2025, 11, 29, 1, 2, 3, TimeSpan.Zero));
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Console.WriteLine(JsonSerializer.Serialize((object)values, web));
        Console.WriteLine(Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(values, web)));
    }

    private interface IBase
    {
        string Id { get; }
    }

    private interface IShape : IBase
    {
        int Score { get; }
    }

    private sealed class Alternate : IShape
    {
        string IBase.Id => "item";
        int IShape.Score => 8;
        public int Hidden => 100;
    }

    private readonly record struct Row(int Number, bool Flag, char Character);
    private sealed record Both(IShape Interface, Row Value, Row? Optional);

    public static void InterfaceAndStruct()
    {
        Console.WriteLine(JsonSerializer.Serialize(new Both(new Alternate(), new Row(5, true, 'Z'), new Row(7, false, 'a'))));
    }

    private sealed class Annotated
    {
        [JsonPropertyOrder(2)] public int Last => 5;
        [JsonPropertyOrder(-3), JsonPropertyName("first_custom")] public int First => 8;
        [JsonIgnore] public int Secret => throw new InvalidOperationException();
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Missing => null;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Nullable => 7;
    }

    public static void Annotations() => Console.WriteLine(JsonSerializer.Serialize(new Annotated()));

    private sealed class Collision
    {
        public int Name => 1;
        public int name => 2;
    }

    private sealed class Node
    {
        public Node? Next { get; set; }
    }

    private sealed class Failing(InvalidOperationException original)
    {
        public string Status => throw original;
    }

    public static void Errors()
    {
        var original = new InvalidOperationException("getter-body");
        try { _ = JsonSerializer.Serialize(new Failing(original)); throw new Exception("getter was skipped"); }
        catch (InvalidOperationException observed) when (ReferenceEquals(original, observed)) { Console.WriteLine("getter"); }
        try { _ = JsonSerializer.Serialize(new Collision(), new JsonSerializerOptions(JsonSerializerDefaults.Web)); throw new Exception("collision was skipped"); }
        catch (InvalidOperationException) { Console.WriteLine("collision"); }
        var loop = new Node();
        loop.Next = loop;
        try { _ = JsonSerializer.Serialize(loop); throw new Exception("cycle was ignored"); }
        catch (JsonException) { Console.WriteLine("cycle"); }
    }

    public static void Depth()
    {
        var root = new Node();
        var tail = root;
        for (int i = 0; i < 63; ++i)
        {
            tail.Next = new Node();
            tail = tail.Next;
        }
        var json = JsonSerializer.Serialize(root);
        Console.WriteLine(json.Length);
        tail.Next = new Node();
        try { _ = JsonSerializer.Serialize(root); throw new Exception("depth was ignored"); }
        catch (JsonException) { Console.WriteLine("depth"); }
    }
}
