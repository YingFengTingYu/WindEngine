using System.Reflection;
using System.Runtime.CompilerServices;
using Mono.Cecil;
using Mono.Cecil.Cil;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;
using CecilMethodAttributes = Mono.Cecil.MethodAttributes;
using CecilTypeAttributes = Mono.Cecil.TypeAttributes;

[assembly: ModHookExport("runtime-async.metadata", "System.Int32", new[] { "System.Int32" })]

const string entry = "MetadataGuest.dll";
const string hook = "Metadata:runtime-async.metadata";

(Case Name, int Inline, int Begin, int Resumed)[] successes =
[
    (Case.ReferenceLocal, 0, 0, 1),
    (Case.PinnedReference, 0, 0, 1),
    (Case.FrameAddress, 0, 0, 0),
    (Case.ArrayAddress, 0, 0, 1),
    (Case.SpanLocal, 3, 0, 0),
    (Case.SpanSpill, 3, 0, 0),
    (Case.GuestRefStruct, 53, 0, 0),
    (Case.ReadonlyReceiver, 81, 0, 81),
    (Case.DeadStackAllocation, 42, 0, 42),
    (Case.ProtectedTry, 29, 0, 29),
    (Case.TailPrefix, 17, 1, 17),
    (Case.PrivateHelper, 23, 1, 23)
];

foreach (var (name, inline, begin, resumed) in successes)
{
    var image = Build(name);
    var guest = LoadClr(image);
    using var vm = LoadVm(image);
    int[] expected = [inline, begin, 0, resumed];
    for (int phase = 0; phase < expected.Length; phase++)
    {
        int clr = (int)guest.Invoke(null, [phase])!;
        int actual = InvokeVm(phase);
        if (clr != expected[phase] || actual != clr)
        {
            throw new InvalidOperationException($"{name} phase {phase}: expected {expected[phase]}, CLR {clr}, VM {actual}.");
        }
    }
    Console.WriteLine($"{name}: CLR and VM matched");
}

foreach (var (name, diagnostic) in new (Case, string)[]
{
    (Case.CatchAwait, "cannot suspend in an exception handler"),
    (Case.FilterAwait, "cannot suspend in an exception handler"),
    (Case.LiveStackAllocation, "Cannot suspend with a live stack allocation"),
    (Case.Synchronized, "synchronized runtime async method cannot suspend")
})
{
    var image = Build(name);
    var guest = LoadClr(image);
    using var vm = LoadVm(image);
    if ((int)guest.Invoke(null, [0])! != InvokeVm(0))
    {
        throw new InvalidOperationException($"{name}: synchronous await results differ.");
    }
    Reject(() => InvokeVm(1), diagnostic);
    Console.WriteLine($"{name}: synchronous result matched and VM reported its suspension boundary");
}

foreach (var (name, diagnostic) in new (Case, string)[]
{
    (Case.Jump, "jmp is unsupported"),
    (Case.InvalidReturn, "must return Task"),
    (Case.PrivateTask, "must return Task")
})
{
    Reject(() => LoadVm(Build(name)).Dispose(), diagnostic);
    Console.WriteLine($"{name}: VM rejected invalid runtime async metadata");
}

return;

static MethodInfo LoadClr(byte[] image) =>
    Assembly.Load(image).GetType(nameof(MetadataGuest))!.GetMethod(nameof(MetadataGuest.Execute))!;

static ModSession LoadVm(byte[] image)
{
    var session = new ModSession(typeof(Program).Assembly);
    try
    {
        session.Reload(new DotNetModBackend(), new ModPackage(entry, new Dictionary<string, byte[]> { [entry] = image }));
        return session;
    }
    catch
    {
        session.Dispose();
        throw;
    }
}

static int InvokeVm(int phase)
{
    if (!ModDispatch.TryInvoke(hook, null, [phase], (_, _) => -1, out var value) || value is not int result)
    {
        throw new InvalidOperationException($"Missing metadata callback in phase {phase}.");
    }
    return result;
}

static void Reject(Action action, string diagnostic)
{
    try
    {
        action();
    }
    catch (Exception error) when (error.GetBaseException().Message.Contains(diagnostic, StringComparison.Ordinal))
    {
        return;
    }
    throw new InvalidOperationException($"Expected a diagnostic containing '{diagnostic}'.");
}

static byte[] Build(Case sample)
{
    using var fixture = AssemblyDefinition.ReadAssembly(typeof(MetadataGuest).Assembly.Location);
    var module = fixture.MainModule;
    var guest = module.GetType(nameof(MetadataGuest));
    var method = guest.Methods.Single(method => method.Name == "Run");
    if (sample == Case.ReadonlyReceiver)
    {
        var instanceMethod = guest.NestedTypes.Single(type => type.Name == "ReadonlyCounter").Methods.Single(method => method.Name == "After");
        if ((instanceMethod.ImplAttributes & (Mono.Cecil.MethodImplAttributes)0x2000) == 0)
        {
            throw new InvalidOperationException("The readonly instance method must use Roslyn runtime async.");
        }
        return File.ReadAllBytes(typeof(MetadataGuest).Assembly.Location);
    }

    method.ImplAttributes |= (Mono.Cecil.MethodImplAttributes)0x2000;
    method.Body = new Mono.Cecil.Cil.MethodBody(method) { InitLocals = true };
    var il = method.Body.GetILProcessor();
    var awaitTask = module.ImportReference(typeof(AsyncHelpers).GetMethod(nameof(AsyncHelpers.Await), [typeof(Task)])!);
    var intType = module.TypeSystem.Int32;

    VariableDefinition Local(TypeReference type)
    {
        var local = new VariableDefinition(type);
        method.Body.Variables.Add(local);
        return local;
    }

    void Await(MethodReference? target = null)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, target ?? awaitTask);
    }

    switch (sample)
    {
        case Case.ReferenceLocal:
        case Case.PinnedReference:
        case Case.FrameAddress:
        case Case.ArrayAddress:
            if (sample == Case.ArrayAddress)
            {
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Newarr, intType);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ldelema, intType);
                Await();
            }
            else
            {
                var storage = Local(intType);
                il.Emit(OpCodes.Ldloca, storage);
                if (sample == Case.FrameAddress)
                {
                    Await();
                }
                else
                {
                    TypeReference type = new ByReferenceType(intType);
                    var reference = Local(sample == Case.PinnedReference ? new PinnedType(type) : type);
                    il.Emit(OpCodes.Stloc, reference);
                    Await();
                    il.Emit(OpCodes.Ldloc, reference);
                }
            }
            il.Emit(OpCodes.Conv_I);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Conv_I);
            il.Emit(OpCodes.Ceq);
            break;
        case Case.SpanLocal:
        case Case.SpanSpill:
            var span = Local(module.ImportReference(typeof(Span<int>)));
            il.Emit(OpCodes.Ldc_I4_3);
            il.Emit(OpCodes.Newarr, intType);
            il.Emit(OpCodes.Newobj, module.ImportReference(typeof(Span<int>).GetConstructor([typeof(int[])])!));
            if (sample == Case.SpanLocal) il.Emit(OpCodes.Stloc, span);
            Await();
            if (sample == Case.SpanSpill) il.Emit(OpCodes.Stloc, span);
            il.Emit(OpCodes.Ldloca, span);
            il.Emit(OpCodes.Call, module.ImportReference(typeof(Span<int>).GetProperty(nameof(Span<int>.Length))!.GetMethod!));
            break;
        case Case.GuestRefStruct:
            var marker = guest.NestedTypes.Single(type => type.Name == "LocalMarker");
            var slot = Local(marker);
            il.Emit(OpCodes.Ldloca, slot);
            il.Emit(OpCodes.Ldc_I4, 53);
            il.Emit(OpCodes.Call, marker.Methods.Single(method => method.IsConstructor));
            Await();
            il.Emit(OpCodes.Ldloca, slot);
            il.Emit(OpCodes.Call, marker.Methods.Single(method => method.Name == "ReadLength"));
            break;
        case Case.DeadStackAllocation:
        case Case.LiveStackAllocation:
            var address = Local(module.TypeSystem.IntPtr);
            il.Emit(OpCodes.Ldc_I4_1);
            il.Emit(OpCodes.Conv_U);
            il.Emit(OpCodes.Localloc);
            if (sample == Case.LiveStackAllocation) il.Emit(OpCodes.Stloc, address);
            else il.Emit(OpCodes.Pop);
            Await();
            if (sample == Case.LiveStackAllocation)
            {
                il.Emit(OpCodes.Ldloc, address);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_I);
                il.Emit(OpCodes.Cgt_Un);
            }
            else
            {
                il.Emit(OpCodes.Ldc_I4, 42);
            }
            break;
        case Case.ProtectedTry:
        case Case.CatchAwait:
        case Case.FilterAwait:
            var tryStart = il.Create(OpCodes.Nop);
            var handlerStart = il.Create(OpCodes.Nop);
            var afterHandler = il.Create(OpCodes.Ldc_I4, 29);
            Instruction? filterStart = null;
            il.Append(tryStart);
            if (sample == Case.ProtectedTry)
            {
                Await();
                il.Emit(OpCodes.Leave, afterHandler);
            }
            else
            {
                il.Emit(OpCodes.Newobj, module.ImportReference(typeof(InvalidOperationException).GetConstructor([])!));
                il.Emit(OpCodes.Throw);
            }
            if (sample == Case.FilterAwait)
            {
                filterStart = il.Create(OpCodes.Pop);
                il.Append(filterStart);
                Await();
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Endfilter);
            }
            il.Append(handlerStart);
            if (sample == Case.ProtectedTry)
            {
                il.Emit(OpCodes.Endfinally);
            }
            else
            {
                il.Emit(OpCodes.Pop);
                if (sample == Case.CatchAwait) Await();
                il.Emit(OpCodes.Leave, afterHandler);
            }
            il.Append(afterHandler);
            method.Body.ExceptionHandlers.Add(new ExceptionHandler(sample switch
            {
                Case.ProtectedTry => ExceptionHandlerType.Finally,
                Case.CatchAwait => ExceptionHandlerType.Catch,
                _ => ExceptionHandlerType.Filter
            })
            {
                TryStart = tryStart,
                TryEnd = filterStart ?? handlerStart,
                FilterStart = filterStart,
                HandlerStart = handlerStart,
                HandlerEnd = afterHandler,
                CatchType = sample == Case.CatchAwait ? module.ImportReference(typeof(InvalidOperationException)) : null
            });
            break;
        case Case.Synchronized:
            method.IsSynchronized = true;
            Await();
            il.Emit(OpCodes.Ldc_I4, 31);
            break;
        case Case.TailPrefix:
            il.Emit(OpCodes.Tail);
            il.Emit(OpCodes.Call, guest.Methods.Single(method => method.Name == "Synchronous"));
            break;
        case Case.PrivateHelper:
            var lookalike = new TypeDefinition("System.Runtime.CompilerServices", "AsyncHelpers",
                CecilTypeAttributes.NotPublic, module.TypeSystem.Object);
            module.Types.Add(lookalike);
            var helper = new MethodDefinition("Await", CecilMethodAttributes.Assembly | CecilMethodAttributes.Static, module.TypeSystem.Void);
            lookalike.Methods.Add(helper);
            helper.Parameters.Add(new ParameterDefinition(awaitTask.Parameters[0].ParameterType));
            helper.Body.GetILProcessor().Emit(OpCodes.Ret);
            Await(helper);
            il.Emit(OpCodes.Ldc_I4, 23);
            break;
        case Case.Jump:
            il.Emit(OpCodes.Jmp, guest.Methods.Single(method => method.Name == "SynchronousTask"));
            break;
        case Case.InvalidReturn:
            method.ReturnType = intType;
            il.Emit(OpCodes.Ldc_I4_0);
            break;
        case Case.PrivateTask:
            var impostor = new TypeDefinition("System.Threading.Tasks", "Task",
                CecilTypeAttributes.NotPublic, module.TypeSystem.Object);
            module.Types.Add(impostor);
            method.ReturnType = impostor;
            break;
        default:
            throw new ArgumentOutOfRangeException(nameof(sample), sample, null);
    }

    if (sample != Case.Jump) il.Emit(OpCodes.Ret);
    using var image = new MemoryStream();
    fixture.Write(image);
    return image.ToArray();
}

internal enum Case
{
    ReferenceLocal,
    PinnedReference,
    FrameAddress,
    ArrayAddress,
    SpanLocal,
    SpanSpill,
    GuestRefStruct,
    ReadonlyReceiver,
    DeadStackAllocation,
    ProtectedTry,
    TailPrefix,
    PrivateHelper,
    CatchAwait,
    FilterAwait,
    LiveStackAllocation,
    Synchronized,
    Jump,
    InvalidReturn,
    PrivateTask
}
