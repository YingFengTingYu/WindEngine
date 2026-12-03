using Mono.Cecil;
using Mono.Cecil.Cil;

try
{
    if (args.Length != 3)
    {
        throw new ArgumentException("Usage: WindEngine.Mod.Build <input.dll> <output.dll> <references.txt>");
    }

    Weave(args[0], args[1], args[2]);
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"WindEngine mod weaving failed: {error.Message}");
    return 1;
}

static void Weave(string input, string output, string referenceList)
{
    const string package = "WindEngine.Mod";
    using var resolver = new DefaultAssemblyResolver();
    foreach (var directory in File.ReadLines(referenceList).Select(Path.GetDirectoryName).Distinct())
    {
        resolver.AddSearchDirectory(directory);
    }

    using var assembly = AssemblyDefinition.ReadAssembly(input, new ReaderParameters
    {
        AssemblyResolver = resolver
    });
    var module = assembly.MainModule;
    // Roslyn can leave an old external PDB beside the DLL after DebugType changes.
    // Probe symbols only when the current PE actually references them.
    var debugEntries = module.GetDebugHeader().Entries;
    var embedded = debugEntries.Any(e => e.Directory.Type == ImageDebugType.EmbeddedPortablePdb);
    if (embedded || debugEntries.Any(e => e.Directory.Type == ImageDebugType.CodeView))
    {
        var reader = new DefaultSymbolReaderProvider(false).GetSymbolReader(module, input);
        if (reader is not null)
        {
            module.ReadSymbols(reader);
        }
    }
    var hooks = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
    var exports = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
    foreach (var method in module.GetTypes().SelectMany(t => t.Methods))
    {
        foreach (var marker in method.CustomAttributes)
        {
            if (marker.AttributeType.Scope.Name != package)
            {
                continue;
            }

            bool isHook = marker.AttributeType.FullName == package + ".ModHookAttribute";
            if (!isHook && marker.AttributeType.FullName != package + ".ModExportAttribute")
            {
                continue;
            }

            string label = isHook ? "ModHook" : "ModExport";
            var id = marker.ConstructorArguments.Single().Value as string;
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException($"Empty [{label}] id on {method.FullName}.");
            }

            if (!(isHook ? hooks : exports).TryAdd(id, method))
            {
                throw new ArgumentException($"Duplicate [{label}(\"{id}\")] on {method.FullName}.");
            }

            Validate(method, label);
            if (!isHook)
            {
                BindingProviderWriter.ValidateAccessibility(method);
            }
        }
    }
    if (hooks.Count == 0 && exports.Count == 0)
    {
        File.Copy(input, output, true);
        if (module.HasSymbols && !embedded)
        {
            File.Copy(Path.ChangeExtension(input, ".pdb"), Path.ChangeExtension(output, ".pdb"), true);
        }

        return;
    }
    if (assembly.Name.HasPublicKey)
    {
        throw new NotSupportedException($"Weaving strong-named assembly '{assembly.Name.Name}' requires re-signing.");
    }

    var runtime = resolver.Resolve(module.AssemblyReferences.Single(a => a.Name == package)).MainModule;
    var dispatch = runtime.GetType(package + ".ModDispatch");
    MethodReference Import(string name) => module.ImportReference(dispatch.Methods.Single(m => m.Name == name));
    var hasHook = Import("HasHook");
    var invoke = Import("TryInvoke");
    var read = Import("ReadResult");
    var originalCtor = module.ImportReference(runtime.GetType(package + ".ModOriginal").Methods.Single(m => m.IsConstructor));
    var catalogEntry = module.ImportReference(runtime.GetType(package + ".ModHookExportAttribute").Methods.Single(m => m.IsConstructor && m.Parameters.Count == 3));

    foreach (var (id, method) in hooks)
    {
        var attribute = new CustomAttribute(catalogEntry);
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, id));
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, method.ReturnType.FullName));
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(new ArrayType(module.TypeSystem.String),
            method.Parameters.Select(p => new CustomAttributeArgument(module.TypeSystem.String, p.ParameterType.FullName)).ToArray()));
        assembly.CustomAttributes.Add(attribute);
        Inject(method, assembly.Name.Name + ":" + id, hasHook, invoke, read, originalCtor);
    }
    if (exports.Count > 0)
    {
        BindingProviderWriter.Write(module, runtime, exports, read, originalCtor);
    }

    assembly.Write(output, new WriterParameters { WriteSymbols = module.HasSymbols, DeterministicMvid = true });
    Console.WriteLine($"Wove {hooks.Count} mod hook(s) and {exports.Count} game API binding(s) in {assembly.Name.Name}.");
}

static void Validate(MethodDefinition method, string label)
{
    static bool Supported(TypeReference type) => type.MetadataType is MetadataType.Boolean or MetadataType.String
        or MetadataType.SByte or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16
        or MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Int64 or MetadataType.UInt64
        or MetadataType.Single or MetadataType.Double;

    if (!method.HasBody || method.IsConstructor || method.HasGenericParameters || method.DeclaringType.HasGenericParameters
        || (!method.IsStatic && method.DeclaringType.IsValueType) || method.CallingConvention == MethodCallingConvention.VarArg
        || method.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute")
        || method.Parameters.Any(p => !Supported(p.ParameterType))
        || (method.ReturnType.MetadataType != MetadataType.Void && !Supported(method.ReturnType)))
    {
        throw new NotSupportedException($"Unsupported [{label}] signature: {method.FullName}. Use a synchronous, non-generic method with scalar parameters and return value, or void.");
    }
}

// The bridge calls the exact method (non-virtual). The dispatch re-entry guard takes
// that call straight into its untouched body. This also works for base implementations.
static MethodDefinition AddOriginalBridge(MethodDefinition method)
{
    var objectType = method.Module.TypeSystem.Object;
    var bridge = new MethodDefinition($"<WindModOriginal>{method.MetadataToken.RID}",
        MethodAttributes.Private | MethodAttributes.Static, objectType);
    bridge.Parameters.Add(new ParameterDefinition(objectType));
    bridge.Parameters.Add(new ParameterDefinition(new ArrayType(objectType)));
    method.DeclaringType.Methods.Add(bridge);
    var il = bridge.Body.GetILProcessor();
    if (!method.IsStatic)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, method.DeclaringType);
    }
    foreach (var parameter in method.Parameters)
    {
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldc_I4, parameter.Index);
        il.Emit(OpCodes.Ldelem_Ref);
        il.Emit(parameter.ParameterType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, parameter.ParameterType);
    }
    il.Emit(OpCodes.Call, method);
    if (method.ReturnType.MetadataType == MetadataType.Void)
    {
        il.Emit(OpCodes.Ldnull);
    }
    else if (method.ReturnType.IsValueType)
    {
        il.Emit(OpCodes.Box, method.ReturnType);
    }

    il.Emit(OpCodes.Ret);
    return bridge;
}

static void Inject(MethodDefinition method, string key, MethodReference hasHook, MethodReference invoke,
    MethodReference read, MethodReference originalCtor)
{
    var body = method.Body;
    var il = body.GetILProcessor();
    var first = body.Instructions[0];
    var original = Instruction.Create(OpCodes.Nop);
    var objectType = method.Module.TypeSystem.Object;
    var result = new VariableDefinition(objectType);
    body.Variables.Add(result);

    void Emit(Instruction instruction) => il.InsertBefore(first, instruction);
    Emit(Instruction.Create(OpCodes.Ldstr, key));
    Emit(Instruction.Create(OpCodes.Call, hasHook));
    Emit(Instruction.Create(OpCodes.Brfalse, original));
    Emit(Instruction.Create(OpCodes.Ldstr, key));
    Emit(Instruction.Create(method.IsStatic ? OpCodes.Ldnull : OpCodes.Ldarg_0));
    Emit(Instruction.Create(OpCodes.Ldc_I4, method.Parameters.Count));
    Emit(Instruction.Create(OpCodes.Newarr, objectType));
    foreach (var parameter in method.Parameters)
    {
        Emit(Instruction.Create(OpCodes.Dup));
        Emit(Instruction.Create(OpCodes.Ldc_I4, parameter.Index));
        Emit(Instruction.Create(OpCodes.Ldarg, parameter));
        if (parameter.ParameterType.IsValueType)
        {
            Emit(Instruction.Create(OpCodes.Box, parameter.ParameterType));
        }

        Emit(Instruction.Create(OpCodes.Stelem_Ref));
    }
    Emit(Instruction.Create(OpCodes.Ldnull));
    Emit(Instruction.Create(OpCodes.Ldftn, AddOriginalBridge(method)));
    Emit(Instruction.Create(OpCodes.Newobj, originalCtor));
    Emit(Instruction.Create(OpCodes.Ldloca, result));
    Emit(Instruction.Create(OpCodes.Call, invoke));
    Emit(Instruction.Create(OpCodes.Brfalse, original));
    if (method.ReturnType.MetadataType != MetadataType.Void)
    {
        var typedRead = new GenericInstanceMethod(read);
        typedRead.GenericArguments.Add(method.ReturnType);
        Emit(Instruction.Create(OpCodes.Ldloc, result));
        Emit(Instruction.Create(OpCodes.Ldstr, key));
        Emit(Instruction.Create(OpCodes.Call, typedRead));
    }
    Emit(Instruction.Create(OpCodes.Ret));
    // Fall through into the original body, including methods starting with a try block.
    Emit(original);
}
