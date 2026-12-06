# ManagedIL

ManagedIL interprets managed DLLs in a .NET 10 or NativeAOT host. An `IlSession` owns the guest statics, serializes calls and disposes of the loaded images. Supply the entry DLL and its private dependencies as a snapshot of package-relative files.

```csharp
using ManagedIL;

using var vm = IlSession.Load("Guest.dll", new Dictionary<string, byte[]>
{
    ["Guest.dll"] = File.ReadAllBytes("Guest.dll")
});
var answer = (int)vm.InvokeStatic("Demo.Calculator", "Add", typeof(int),
    [typeof(int), typeof(int)], 20, 22)!;
Console.WriteLine(answer);
```

The example calls `public static int Demo.Calculator.Add(int, int)` in the guest. Select a public static method by its exact return and parameter types. The boundary supports Boolean, signed and unsigned 8/16/32/64-bit integers, Single, Double and String. A void method returns null. Each outermost call uses the session's `IlLimits`.

Add private DLLs to the same file map. Use the `libraries` argument to supply trusted implementation libraries separately. Guests that need the supported expression-tree or C# dynamic-binder implementations must receive the appropriate `System.Linq.Expressions.dll` or `Microsoft.CSharp.dll` from the caller. The embedded .NET 10.0.15 framework catalog supplies reflection metadata.
