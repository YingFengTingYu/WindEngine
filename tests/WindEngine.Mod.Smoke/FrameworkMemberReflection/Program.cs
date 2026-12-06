using System.Reflection;
using System.Reflection.Emit;

switch (args[0])
{
    case nameof(Cases.Properties): Cases.Properties(); break;
    case nameof(Cases.Fields): Cases.Fields(); break;
    case nameof(Cases.Events): Cases.Events(); break;
    case nameof(Cases.ClosedAndInherited): Cases.ClosedAndInherited(); break;
    case nameof(Cases.MemberKinds): Cases.MemberKinds(); break;
    case nameof(Cases.ReflectedOpCode): Cases.ReflectedOpCode(); break;
    case nameof(Cases.UnboundProperty): Cases.UnboundProperty(); break;
    case nameof(Cases.UnboundInstanceField): Cases.UnboundInstanceField(); break;
    case nameof(Cases.UnboundStaticField): Cases.UnboundStaticField(); break;
    case nameof(Cases.UnboundEvent): Cases.UnboundEvent(); break;
    default: throw new ArgumentException(args[0]);
}

public static class Cases
{
    private const BindingFlags DeclaredInstance = BindingFlags.DeclaredOnly | BindingFlags.Instance;

    public static void Properties()
    {
        var property = typeof(string).GetProperty(nameof(string.Length))!;
        var index = typeof(string).GetProperty("Chars", [typeof(int)])!;
        Console.WriteLine($"{property.Name}/{property.PropertyType.Name}/{property.GetValue("coins")}");
        Console.WriteLine($"{property.CanRead}/{property.CanWrite}/{(int)property.Attributes}/{(int)property.MemberType}");
        Console.WriteLine($"{property.MetadataToken}/{property.GetMethod!.MetadataToken}/{property.GetAccessors().Length}");
        Console.WriteLine($"{index.GetValue("coins", [2])}/{index.GetIndexParameters()[0].Name}/{index.GetIndexParameters()[0].ParameterType.Name}");
        Console.WriteLine(index.GetValue("coins", BindingFlags.Default, null, [3], null));
    }

    public static void Fields()
    {
        var field = typeof(int).GetField(nameof(int.MaxValue))!;
        Console.WriteLine($"{field.GetRawConstantValue()}/{field.GetValue(null)}/{field.FieldType.Name}/{field.MetadataToken}");
        Console.WriteLine($"{(int)field.Attributes}/{field.IsLiteral}/{field.IsStatic}/{field.IsInitOnly}/{(int)field.MemberType}");
        var enumeration = typeof(StringSplitOptions).GetField(nameof(StringSplitOptions.RemoveEmptyEntries))!;
        Console.WriteLine($"{enumeration.GetRawConstantValue()}/{(int)(StringSplitOptions)enumeration.GetValue(null)!}");
        var staticField = typeof(Guid).GetField(nameof(Guid.Empty))!;
        Console.WriteLine($"{staticField.IsInitOnly}/{(Guid)staticField.GetValue(null)! == Guid.Empty}");
        try { field.SetValue(null, 0); }
        catch (FieldAccessException) { Console.WriteLine("literal assignment denied"); }
        try { staticField.GetRawConstantValue(); }
        catch (InvalidOperationException) { Console.WriteLine("no metadata constant"); }
    }

    public static void Events()
    {
        var entry = typeof(FileSystemWatcher).GetEvent(nameof(FileSystemWatcher.Changed))!;
        Console.WriteLine($"{entry.Name}/{entry.EventHandlerType!.Name}/{entry.AddMethod!.Name}/{entry.RemoveMethod!.Name}");
        Console.WriteLine($"{(int)entry.MemberType}/{(int)entry.Attributes}/{entry.MetadataToken}/{entry.GetAddMethod()!.MetadataToken}");
        Console.WriteLine($"{entry.RaiseMethod == null}/{entry.GetOtherMethods().Length}/{entry.ReflectedType == typeof(FileSystemWatcher)}/{entry.IsMulticast}");
        var subscription = typeof(AppDomain).GetEvent(nameof(AppDomain.AssemblyLoad))!;
        AssemblyLoadEventHandler handler = static (_, _) => { };
        subscription.AddEventHandler(AppDomain.CurrentDomain, handler);
        subscription.RemoveEventHandler(AppDomain.CurrentDomain, handler);
        Console.WriteLine("subscribed and unsubscribed");
    }

    public static void ClosedAndInherited()
    {
        var item = typeof(List<int>).GetProperty("Item", [typeof(int)])!;
        var list = new List<int> { 15 };
        item.SetValue(list, 23, [0]);
        Console.WriteLine($"{item.PropertyType.Name}/{item.GetValue(list, [0])}/{item.SetMethod!.DeclaringType == typeof(List<int>)}");
        var data = typeof(List<int>).GetField("_items", DeclaredInstance | BindingFlags.NonPublic)!;
        Console.WriteLine($"{data.FieldType.Name}/{data.IsPrivate}/{data.ReflectedType == typeof(List<int>)}");
        var inherited = typeof(FileSystemWatcher).GetProperty(nameof(FileSystemWatcher.Container))!;
        var entry = typeof(FileSystemWatcher).GetEvent(nameof(FileSystemWatcher.Disposed))!;
        Console.WriteLine($"{inherited.DeclaringType!.Name}/{inherited.GetMethod!.ReflectedType == typeof(FileSystemWatcher)}");
        Console.WriteLine($"{entry.DeclaringType!.Name}/{entry.GetRemoveMethod()!.ReflectedType == typeof(FileSystemWatcher)}");
    }

    public static void MemberKinds()
    {
        var field = typeof(string).GetField("_stringLength", DeclaredInstance | BindingFlags.NonPublic)!;
        Console.WriteLine($"{field.Name}/{field.FieldType.Name}/{field.IsPrivate}/{field.MetadataToken}");
        Console.WriteLine($"{typeof(string).GetProperties(DeclaredInstance | BindingFlags.Public).Length}");
        var members = typeof(FileSystemWatcher).GetMembers(DeclaredInstance | BindingFlags.Public);
        int properties = 0;
        int events = 0;
        foreach (var member in members)
        {
            if (member.MemberType == MemberTypes.Property) properties++;
            if (member.MemberType == MemberTypes.Event) events++;
        }
        Console.WriteLine($"{properties}/{events}/{typeof(FileSystemWatcher).GetEvents(DeclaredInstance | BindingFlags.Public).Length}");
    }

    public static void UnboundProperty() => Console.WriteLine(typeof(Environment).GetProperty(nameof(Environment.ProcessorCount))!.GetValue(null));

    public static void UnboundInstanceField() => Console.WriteLine(typeof(string).GetField("_stringLength",
        DeclaredInstance | BindingFlags.NonPublic)!.GetValue("coins"));

    public static void ReflectedOpCode() => Console.WriteLine(((OpCode)typeof(OpCodes).GetField(nameof(OpCodes.Nop))!.GetValue(null)!).Name);

    public static void UnboundStaticField() => Console.WriteLine(typeof(OpCodes).GetField(nameof(OpCodes.Prefix7))!.GetValue(null));

    public static void UnboundEvent()
    {
        var entry = typeof(AppDomain).GetEvent(nameof(AppDomain.ProcessExit))!;
        EventHandler handler = static (_, _) => { };
        entry.AddEventHandler(AppDomain.CurrentDomain, handler);
        entry.RemoveEventHandler(AppDomain.CurrentDomain, handler);
        Console.WriteLine("subscribed and unsubscribed");
    }
}
