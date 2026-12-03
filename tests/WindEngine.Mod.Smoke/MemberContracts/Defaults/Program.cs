using System.Reflection;
using System.Runtime.CompilerServices;

public static class DefaultMembersCases
{
    public class Rewards<T>
    {
        [IndexerName("Quest")]
        public int this[int value] => value + 7;
        [IndexerName("Quest")]
        public int this[string name] => name.Length;
        public int Award => 9;
        public class Bonus;
        private class BonusDetail;
    }

    public class Derived : Rewards<int>;
    [DefaultMember("Award")] public class Override : Derived;
    [DefaultMember("Missing")] public class Missing;
    public class NoDefault;
    public class Roster<T> where T : Rewards<int>;
    public interface IRewards { int this[int value] { get; } }
    public class Points { public int Award = 3; }
    [DefaultMember("Award")]
    public class Actions : Points
    {
        public new int Award() => 12;
        public new int Award(int reward) => reward + 12;
        private new int Award(string reward) => reward.Length;
    }

    private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
    private static void Show(string label, MemberInfo[] members)
    {
        Console.WriteLine(label + "=" + members.GetType().GetElementType()!.Name + "/" + members.Length);
        foreach (var member in members)
            Console.WriteLine(member.MemberType.ToString() + "/" + member.Name + "/" + member.DeclaringType!.Name + "/" + member.ReflectedType!.Name);
    }

    public static void Main() => Run();
    public static void Run()
    {
        Show("open", typeof(Rewards<>).GetDefaultMembers());
        Show("inherited", typeof(Derived).GetDefaultMembers());
        Show("override", typeof(Override).GetDefaultMembers());
        Show("multiple-kinds", typeof(Actions).GetDefaultMembers());
        Show("interface", typeof(IRewards).GetDefaultMembers());
        Show("constrained-parameter", typeof(Roster<>).GetGenericArguments()[0].GetDefaultMembers());
        Show("string", typeof(string).GetDefaultMembers());
        Show("list", typeof(List<int>).GetDefaultMembers());
        Show("dictionary", typeof(Dictionary<string, int>).GetDefaultMembers());
        var property = typeof(Derived).GetProperty("Quest", [typeof(int)])!;
        Console.WriteLine("reward=" + property.GetValue(new Derived(), [10]));
        var empty = Array.Empty<MemberInfo>();
        Console.WriteLine("empty=" + ReferenceEquals(empty, typeof(NoDefault).GetDefaultMembers()));
        Console.WriteLine("empty-int=" + ReferenceEquals(Array.Empty<int>(), Array.Empty<int>()));
        Console.WriteLine("missing=" + ReferenceEquals(empty, typeof(Missing).GetDefaultMembers()));
        Console.WriteLine("named-empty=" + ReferenceEquals(empty, typeof(Derived).GetMember("Absent")));
        Show("prefix", typeof(Actions).GetMember("awa*", PublicInstance | BindingFlags.IgnoreCase));
        Show("private", typeof(Actions).GetMember("Award", MemberTypes.Method, BindingFlags.NonPublic | BindingFlags.Instance));
        Show("constructor", typeof(Derived).GetMember(".c*", MemberTypes.Constructor, PublicInstance));
        Show("declared", typeof(Derived).GetMember("Quest", MemberTypes.Property, PublicInstance | BindingFlags.DeclaredOnly));
        Show("nested", typeof(Rewards<int>).GetMember("Bonus*", MemberTypes.TypeInfo, BindingFlags.Public | BindingFlags.NonPublic));
        Show("mixed-nested-mask", typeof(Rewards<int>).GetMember("Bonus", MemberTypes.NestedType | MemberTypes.TypeInfo, BindingFlags.Public));
        Show("qualified", typeof(Dictionary<string, int>).GetMember("System.Collections.Generic.ValueC*", MemberTypes.NestedType, BindingFlags.Public));
        Show("wrong-namespace", typeof(Dictionary<string, int>).GetMember("SYSTEM.Collections.Generic.valuecollection", MemberTypes.NestedType, BindingFlags.Public | BindingFlags.IgnoreCase));
        Show("declared-constraint", typeof(Roster<>).GetGenericArguments()[0].GetMember("Quest", MemberTypes.Property, PublicInstance | BindingFlags.DeclaredOnly));
        Show("array-method", typeof(int[,]).GetMember("Get", MemberTypes.Method, PublicInstance));
        Show("array-constructor", typeof(int[,]).GetMember(".ctor", MemberTypes.Constructor, PublicInstance));
        try { typeof(Derived).GetMember(null!); }
        catch (ArgumentNullException error) { Console.WriteLine("null=" + error.ParamName); }
    }
}
