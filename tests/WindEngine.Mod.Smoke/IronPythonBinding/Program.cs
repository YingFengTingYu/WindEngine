using System.Reflection;
using System.Runtime.CompilerServices;

public static class IronPythonBindingProbe
{
    public static void Main(string[] args)
    {
        if (args is ["DynamicCodePolicy"])
        {
            Console.WriteLine(RuntimeFeature.IsDynamicCodeSupported);
            return;
        }
        typeof(IronPythonBindingProbe).GetMethod(args.Single(), BindingFlags.Public | BindingFlags.Static)!.Invoke(null, null);
    }

    public static void CallSiteDelegates() => CallSiteProbe.Run();

    public static void DynamicBinderMetadata() => CallSiteProbe.BinderMetadata();

    public static void ExceptionData() => ScopeProbe.ExceptionData();

    public static void ObjectArrayDelegate() => DelegateThunkProbe.Run();

    public static void RuleDependencies() => CallSiteProbe.RuleDependencies();

    public static void DlrArithmetic()
    {
        try
        {
            ArithmeticProbe.Run();
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.StackTrace);
            throw;
        }
    }

    public static void ScopeStorageAccess() => ScopeProbe.StorageAccess();

    public static void HostedScopeVariables() => ScopeProbe.HostedVariables();

    public static void NestedScopeVariables() => ScopeProbe.NestedVariables();
}
