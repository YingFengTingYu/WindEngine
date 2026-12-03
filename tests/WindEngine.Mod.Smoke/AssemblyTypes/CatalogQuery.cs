using System.Reflection;
using System.Text;
using WindEngine.Mod;

namespace QuestPack;

public static class CatalogQuery
{
    [ModCallback("quest.catalog")]
    public static string Inspect(string assembly, int view)
    {
        var image = Assembly.Load(assembly);
        var names = new StringBuilder();
        try
        {
            IEnumerable<Type> types = view switch
            {
                0 => image.DefinedTypes,
                1 => image.ExportedTypes,
                2 => image.GetForwardedTypes(),
                _ => throw new ArgumentOutOfRangeException(nameof(view))
            };
            names.AppendLine(types.GetType().FullName);
            foreach (var type in types) AppendType(names, type);
        }
        catch (ReflectionTypeLoadException missing)
        {
            names.AppendLine(nameof(ReflectionTypeLoadException));
            foreach (var type in missing.Types) AppendType(names, type);
            foreach (var error in missing.LoaderExceptions)
                names.AppendLine(error?.GetType().Name + "/" + (error as FileNotFoundException)?.FileName);
        }
        return names.ToString();
    }

    private static void AppendType(StringBuilder names, Type? type) => names.AppendLine(type == null
        ? "(null)" : type.MetadataToken + " " + type.Assembly.GetName().Name + " " + type.AssemblyQualifiedName);
}
