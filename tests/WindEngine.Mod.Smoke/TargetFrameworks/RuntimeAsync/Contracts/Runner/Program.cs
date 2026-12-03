using Mono.Cecil;
using Mono.Cecil.Cil;

if (args is not [var directory] || Environment.Version.Major != 10)
{
    throw new InvalidOperationException("Run on .NET 10 with the runtime async contract replay directory.");
}

RuntimeAsyncReplay.Verify(directory, typeof(Program).Assembly, VerifyRuntimeAsyncIl);

static void VerifyRuntimeAsyncIl(byte[] bytes)
{
    using var guest = AssemblyDefinition.ReadAssembly(new MemoryStream(bytes));
    var framework = guest.CustomAttributes.Single(attribute =>
        attribute.AttributeType.FullName == "System.Runtime.Versioning.TargetFrameworkAttribute");
    if (framework.ConstructorArguments[0].Value is not ".NETCoreApp,Version=v11.0" ||
        !guest.MainModule.AssemblyReferences.Any(reference => reference.Name == "System.Runtime" && reference.Version.Major == 11))
    {
        throw new InvalidOperationException("Expected a .NET 11 guest assembly.");
    }

    string[] names =
    [
        "NestedValueTasks", "CarryThroughAwait", "Pause", "FiltersAndFinally", "AsynchronousFault",
        "AwaitCancellation", "SynchronousSuccess", "SynchronousFault", "AwaitSafe", "AwaitCritical", "PendingValueTask",
        "CallbackIdentity", "CompletedTask", "CachedTask", "CompletedValueTask", "CachedValueTask",
        "CleanupAfterFailure", "SharedSource", "ReadSharedSource", "RecursiveDepth", "InlineDepth"
    ];
    var fixture = guest.MainModule.GetType("RuntimeAsyncCases");
    var methods = names.Select(name => fixture.Methods.Single(method => method.Name == name)).ToArray();
    const MethodImplAttributes runtimeAsync = (MethodImplAttributes)0x2000;
    if (methods.Any(method => (method.ImplAttributes & runtimeAsync) == 0))
    {
        throw new InvalidOperationException("Expected runtime-async=on methods in the guest IL.");
    }

    string[] expectedSignatures =
    [
        "System.Void Await(System.Threading.Tasks.Task)",
        "!!0 Await`1(System.Threading.Tasks.Task`1<!!0>)",
        "System.Void Await(System.Threading.Tasks.ValueTask)",
        "!!0 Await`1(System.Threading.Tasks.ValueTask`1<!!0>)",
        "System.Void Await(System.Runtime.CompilerServices.ConfiguredTaskAwaitable)",
        "!!0 Await`1(System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1<!!0>)",
        "System.Void Await(System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable)",
        "!!0 Await`1(System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1<!!0>)",
        "System.Void AwaitAwaiter`1(!!0)",
        "System.Void UnsafeAwaitAwaiter`1(!!0)"
    ];
    var signatures = methods.SelectMany(method => method.Body.Instructions)
        .Where(instruction => instruction.OpCode == OpCodes.Call)
        .Select(instruction => (MethodReference)instruction.Operand)
        .Where(method => method.DeclaringType.FullName == "System.Runtime.CompilerServices.AsyncHelpers")
        .Select(method => method.GetElementMethod())
        .Select(method =>
        {
            string name = method.HasGenericParameters ? $"{method.Name}`{method.GenericParameters.Count}" : method.Name;
            return $"{method.ReturnType.FullName} {name}({string.Join(", ", method.Parameters.Select(parameter => parameter.ParameterType.FullName))})";
        })
        .ToHashSet(StringComparer.Ordinal);
    if (!signatures.SetEquals(expectedSignatures))
    {
        throw new InvalidOperationException($"Unexpected runtime async IL helper signatures:{Environment.NewLine}{string.Join(Environment.NewLine, signatures.Order(StringComparer.Ordinal))}");
    }
}
