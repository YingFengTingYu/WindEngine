using System.Reflection;
using IronPython.Compiler;
using IronPython.Runtime.Types;
using Microsoft.Scripting;

public class GenericOverrideBase
{
    public virtual T RoundTrip<T>(T input) where T : class => input;
}

public static partial class IronPythonProbe
{
    public static void GenericOverride()
    {
        var engine = CreateEngine(debug: true);
        var scope = engine.CreateScope();
        scope.SetVariable("HostBase", DynamicHelpers.GetPythonTypeFromType(typeof(GenericOverrideBase)));
        var options = (PythonCompilerOptions)engine.GetCompilerOptions(scope);
        options.Interpreted = true;
        var source = engine.CreateScriptSourceFromString("""
            class Child(HostBase):
                pass
            instance = Child()
            """, "generic_override.py", SourceCodeKind.File);
        source.Compile(options).Execute(scope);

        object value = scope.GetVariable("instance");
        var instance = (GenericOverrideBase)value;
        var generated = instance.GetType().GetMethod(nameof(GenericOverrideBase.RoundTrip),
            BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public);
        if (generated is not { IsGenericMethodDefinition: true } ||
            (generated.GetGenericArguments()[0].GenericParameterAttributes & GenericParameterAttributes.ReferenceTypeConstraint) == 0)
        {
            throw new InvalidOperationException("IronPython did not generate the constrained method override.");
        }

        var result = instance.RoundTrip("score");
        if (result != "score")
        {
            throw new InvalidOperationException("Unexpected result from the generated generic override.");
        }
        Console.WriteLine($"generic override={result}");
    }
}
