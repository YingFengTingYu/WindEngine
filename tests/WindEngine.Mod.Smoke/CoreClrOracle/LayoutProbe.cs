using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using ManagedNet10.Smoke;

internal static class LayoutProbe
{
    private const string Target = "ManagedNet10.Smoke.ExplicitLayoutProbe";

    public static void Main()
    {
        using var dll = File.OpenRead(typeof(HostBridgeWrapperSmoke).Assembly.Location);
        using var image = new PEReader(dll);
        var metadata = image.GetMetadataReader();
        var type = metadata.TypeDefinitions.Select(metadata.GetTypeDefinition)
            .Single(t => metadata.GetString(t.Namespace) + "." + metadata.GetString(t.Name) == Target);
        var field = type.GetFields().Select(metadata.GetFieldDefinition).Single(f => metadata.GetString(f.Name) == "Right");
        Console.WriteLine($"PE TypeDef layout={type.Attributes & TypeAttributes.LayoutMask}, pack={type.GetLayout().PackingSize}, size={type.GetLayout().Size}, charset={type.Attributes & TypeAttributes.StringFormatMask}, customAttributeRows={type.GetCustomAttributes().Count}");
        Console.WriteLine($"PE FieldLayout offset={field.GetOffset()}, customAttributeRows={field.GetCustomAttributes().Count}");
        Describe();
    }

    public static void Describe()
    {
        Type type = typeof(HostBridgeWrapperSmoke).Assembly.GetType(Target, throwOnError: true)!;
        FieldInfo field = type.GetField("Right")!;
        Console.WriteLine("Type.StructLayoutAttribute=" + Layout(type.StructLayoutAttribute));
        Console.WriteLine("type.GetCustomAttribute<StructLayoutAttribute>=" + Layout(type.GetCustomAttribute<StructLayoutAttribute>()));
        Console.WriteLine("type.IsDefined(StructLayoutAttribute)=" + type.IsDefined(typeof(StructLayoutAttribute), false));
        Console.WriteLine("type.GetCustomAttributes(StructLayoutAttribute).Length=" + type.GetCustomAttributes(typeof(StructLayoutAttribute), false).Length);
        Console.WriteLine("type.GetCustomAttributesData matching StructLayoutAttribute=" + MatchingData(type, typeof(StructLayoutAttribute)));
        var offset = field.GetCustomAttribute<FieldOffsetAttribute>();
        Console.WriteLine("field.GetCustomAttribute<FieldOffsetAttribute>=" + (offset == null ? "null" : offset.Value.ToString()));
        Console.WriteLine("field.IsDefined(FieldOffsetAttribute)=" + field.IsDefined(typeof(FieldOffsetAttribute), false));
        Console.WriteLine("field.GetCustomAttributesData matching FieldOffsetAttribute=" + MatchingData(field, typeof(FieldOffsetAttribute)));
    }

    private static int MatchingData(MemberInfo member, Type attribute)
    {
        int count = 0;
        foreach (var data in member.GetCustomAttributesData())
        {
            if (data.AttributeType == attribute)
            {
                count++;
            }
        }

        return count;
    }

    private static string Layout(StructLayoutAttribute? attribute) => attribute == null ? "null" :
        attribute.Value + ", pack=" + attribute.Pack + ", size=" + attribute.Size + ", charset=" + attribute.CharSet;
}
