using System;
using System.Reflection;

internal static class ModuleTypeDiscovery
{
    private sealed class Visits
    {
        public string Names = "";

        public bool Selected(Type type, object criteria)
        {
            if (!ReferenceEquals(criteria, this)) throw new InvalidOperationException("Changed filter criteria.");
            Names += "|" + type.Name;
            return type.IsNested;
        }
    }

    private sealed class SuppliedModule : Module
    {
        internal Type[] Rows = { typeof(string), typeof(int), typeof(Visits) };
        internal int Reads;

        public override Type[] GetTypes()
        {
            Reads++;
            return Rows;
        }
    }

    private static void CheckSuppliedModule()
    {
        var module = new SuppliedModule();
        var all = module.FindTypes(null, null);
        Console.WriteLine("virtual=" + ReferenceEquals(all, module.Rows) + "," + module.Reads);
        Print("selected", module.FindTypes(Module.FilterTypeName, "Int32"));
        Console.WriteLine("source=" + (module.Rows[0] == null) + "," + (module.Rows[1] == typeof(int)) + "," +
            (module.Rows[2] == null) + "," + module.Reads);
    }

    internal static void Observe(Module module)
    {
        var visits = new Visits();
        Print("all", module.FindTypes(null, null));
        Print("nested", module.FindTypes(visits.Selected, visits));
        Console.WriteLine("visited=" + visits.Names);
        Print("prefix", module.FindTypes(Module.FilterTypeName, "Module*"));
        Print("ignore-case", module.FindTypes(Module.FilterTypeNameIgnoreCase, "linkedwidget"));
        Print("match-all", module.FindTypes(Module.FilterTypeName, "*"));
        Print("empty", module.FindTypes(Module.FilterTypeName, ""));
        Print("qualified", module.FindTypes(Module.FilterTypeName, "Fixture.LinkedWidget"));
        Print("inner-star", module.FindTypes(Module.FilterTypeName, "Mo*es"));

        var filter = Module.FilterTypeName;
        var ignoreCase = Module.FilterTypeNameIgnoreCase;
        Console.WriteLine("delegate=" + ReferenceEquals(filter, Module.FilterTypeName) + "," +
            !filter.Equals(ignoreCase) + "," + (filter.Method != ignoreCase.Method));
        TypeFilter combined = visits.Selected;
        combined += filter;
        Console.WriteLine("direct=" + filter(typeof(ModuleNames), "Module*") + "," +
            ignoreCase(typeof(ModuleNames), "modulenames"));
        var values = new object[] { typeof(Visits[]), "Visits[]" };
        Console.WriteLine("reflected=" + filter.DynamicInvoke(values) + "," + filter.Method.Invoke(filter.Target, values));
        try { filter(null, "pattern"); }
        catch (NullReferenceException) { Console.WriteLine("null-type"); }
        try { filter(null, null); }
        catch (InvalidFilterCriteriaException) { Console.WriteLine("null-criteria-first"); }
        try { combined(typeof(ModuleNames), visits); }
        catch (InvalidFilterCriteriaException) { Console.WriteLine("invalid-criteria"); }
        try { module.FindTypes(ThrowOnFirst, null); }
        catch (ApplicationException error) { Console.WriteLine(error.Message); }
        CheckSuppliedModule();
    }

    private static bool ThrowOnFirst(Type type, object criteria) => throw new ApplicationException("stopped=" + type.Name);

    private static void Print(string label, Type[] types)
    {
        string line = label + "=" + types.GetType().GetElementType().Name;
        foreach (var type in types) line += "|" + type.FullName;
        Console.WriteLine(line);
    }
}
