using System.Reflection;

internal static class FormatterContracts
{
    private sealed class Payload
    {
        public int Code;
        public int Amount => Code;
        public Payload(int code) { Code = code; }
    }

    public static unsafe int Validate()
    {
        if (!typeof(MethodInfo).IsClass || !typeof(MethodInfo).IsAbstract || typeof(MethodInfo).IsInterface ||
            typeof(Queue<>).IsInterface || !typeof(Queue<int>).IsClass || typeof(object).BaseType != null ||
            !typeof(Payload).IsNestedPrivate)
        {
            throw new Exception("Type classification");
        }

        int fields = 0, properties = 0, methods = 0, constructors = 0;
        foreach (var member in typeof(Payload).GetMembers(BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance))
        {
            if (member is FieldInfo)
            {
                fields++;
            }
            else if (member is PropertyInfo)
            {
                properties++;
            }
            else if (member is MethodInfo)
            {
                methods++;
            }
            else if (member is ConstructorInfo)
            {
                constructors++;
            }
        }
        if (fields != 1 || properties != 1 || methods != 1 || constructors != 1)
        {
            throw new Exception("Member filtering");
        }

        decimal price = 1.25m;
        int* words = (int*)&price;
        if (sizeof(decimal) != 16 || words[0] != 2 << 16 || words[1] != 0 || words[2] != 125 || words[3] != 0)
        {
            throw new Exception("Managed decimal layout");
        }

        words[2] = 250;
        if (price != 2.50m)
        {
            throw new Exception("Decimal updated through its address");
        }

        var here = typeof(Payload).Assembly;
        var id = here.GetName();
        int notifications = 0;
        AssemblyLoadEventHandler onLoaded = (_, e) => { if (e.LoadedAssembly.GetName().Name == id.Name) { notifications++; } };
        AppDomain.CurrentDomain.AssemblyLoad += onLoaded;
        try { _ = AppDomain.CurrentDomain.Load(id); }
        finally { AppDomain.CurrentDomain.AssemblyLoad -= onLoaded; }
        if (notifications != 0)
        {
            throw new Exception("Lookup emitted an assembly-load event.");
        }

        return 13;
    }
}
