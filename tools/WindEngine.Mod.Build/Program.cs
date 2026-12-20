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
    Console.Error.WriteLine($"WindEngine.Mod.Build : error : WindEngine mod weaving failed: {error.Message}");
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
    var resultHooks = new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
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
            bool isResultHook = marker.AttributeType.FullName == package + ".ModResultHookAttribute";
            if (!isHook && !isResultHook && marker.AttributeType.FullName != package + ".ModExportAttribute")
            {
                continue;
            }

            string label = isResultHook ? "ModResultHook" : isHook ? "ModHook" : "ModExport";
            var id = marker.ConstructorArguments.Single().Value as string;
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException($"Empty [{label}] id on {method.FullName}.");
            }

            var registrations = isResultHook ? resultHooks : isHook ? hooks : exports;
            if (!registrations.TryAdd(id, method) || (isHook && resultHooks.ContainsKey(id)) || (isResultHook && hooks.ContainsKey(id)))
            {
                throw new ArgumentException($"Duplicate [{label}(\"{id}\")] on {method.FullName}.");
            }

            if (isResultHook)
            {
                ResultHookWriter.Validate(method);
            }
            else
            {
                Validate(method, label);
                if (!isHook) BindingProviderWriter.ValidateAccessibility(method);
            }
        }
    }
    if (hooks.Count == 0 && resultHooks.Count == 0 && exports.Count == 0)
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

    foreach (var (id, method) in resultHooks)
        ResultHookWriter.Write(method, id, runtime, catalogEntry);

    var structs = new HookStructWriter(module, runtime);
    foreach (var (id, method) in hooks)
    {
        var parameters = method.Parameters.Select(parameter => structs.GetCodec(parameter.ParameterType)).ToArray();
        var result = structs.GetCodec(method.ReturnType);
        var layouts = parameters.Append(result).OfType<HookStructWriter.Codec>().Distinct().ToArray();
        // The published layout key is the full type name, without an assembly qualifier.
        var duplicate = layouts.GroupBy(c => c.Encode.Parameters[0].ParameterType.FullName).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new NotSupportedException($"Ambiguous [ModHook] structure '{duplicate.Key}' from multiple assemblies on {method.FullName}.");
        var constructor = layouts.Length == 0 ? catalogEntry : module.ImportReference(runtime.GetType(package + ".ModHookExportAttribute")
            .Methods.Single(m => m.IsConstructor && m.Parameters.Count == 4));
        var attribute = new CustomAttribute(constructor);
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, id));
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(module.TypeSystem.String, method.ReturnType.FullName));
        attribute.ConstructorArguments.Add(new CustomAttributeArgument(new ArrayType(module.TypeSystem.String),
            method.Parameters.Select(p => new CustomAttributeArgument(module.TypeSystem.String,
                p.ParameterType is ByReferenceType && p.IsOut ? "out " + p.ParameterType.FullName : p.ParameterType.FullName)).ToArray()));
        if (layouts.Length > 0)
        {
            attribute.ConstructorArguments.Add(new CustomAttributeArgument(new ArrayType(module.TypeSystem.String),
                layouts.Select(layout => new CustomAttributeArgument(module.TypeSystem.String, layout.Descriptor)).ToArray()));
        }
        assembly.CustomAttributes.Add(attribute);
        Inject(method, assembly.Name.Name + ":" + id, hasHook, invoke, read, originalCtor, new HookReferenceWriter(method, runtime), parameters, result);
    }
    if (exports.Count > 0)
    {
        BindingProviderWriter.Write(module, runtime, exports, read, originalCtor);
    }

    assembly.Write(output, new WriterParameters { WriteSymbols = module.HasSymbols, DeterministicMvid = true });
    Console.WriteLine($"Wove {hooks.Count + resultHooks.Count} mod hook(s) and {exports.Count} game API binding(s) in {assembly.Name.Name}.");
}

static void Validate(MethodDefinition method, string label)
{
    static bool Supported(TypeReference type) => type.MetadataType is MetadataType.Boolean or MetadataType.String
        or MetadataType.SByte or MetadataType.Byte or MetadataType.Int16 or MetadataType.UInt16
        or MetadataType.Int32 or MetadataType.UInt32 or MetadataType.Int64 or MetadataType.UInt64
        or MetadataType.Single or MetadataType.Double;
    bool SupportedValue(TypeReference type) => Supported(type) ||
        (label == "ModHook" && type.MetadataType == MetadataType.ValueType && type is not TypeSpecification);

    if (!method.HasBody || method.IsConstructor || method.HasGenericParameters || method.DeclaringType.HasGenericParameters
        || (!method.IsStatic && method.DeclaringType.IsValueType) || method.CallingConvention == MethodCallingConvention.VarArg
        || method.CustomAttributes.Any(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute")
        || method.Parameters.Any(p => p.ParameterType is ByReferenceType address
            ? label != "ModHook" || p.IsIn || !Supported(address.ElementType)
            : !SupportedValue(p.ParameterType))
        || (method.ReturnType.MetadataType != MetadataType.Void && !SupportedValue(method.ReturnType)))
    {
        string values = label == "ModHook" ? "scalar or supported structure values, scalar ref/out parameters, and optional void return"
            : "scalar parameters and a scalar or void return";
        throw new NotSupportedException($"Unsupported [{label}] signature: {method.FullName}. Use a synchronous, non-generic method with {values}.");
    }
}

// The bridge calls the exact method (non-virtual). The dispatch re-entry guard takes
// that call straight into its untouched body. This also works for base implementations.
static MethodDefinition AddOriginalBridge(MethodDefinition method, HookReferenceWriter references,
    HookStructWriter.Codec?[] parameters, HookStructWriter.Codec? result)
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
        if (parameter.ParameterType is ByReferenceType)
        {
            references.LoadAddress(il, parameter);
        }
        else if (parameters[parameter.Index] is { } codec)
        {
            codec.EmitDecode(il.Append);
        }
        else
        {
            il.Emit(parameter.ParameterType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, parameter.ParameterType);
        }
    }
    il.Emit(OpCodes.Call, method);
    if (result is not null)
    {
        il.Emit(OpCodes.Call, result.Encode);
    }
    else if (method.ReturnType.MetadataType == MetadataType.Void)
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
    MethodReference read, MethodReference originalCtor, HookReferenceWriter references,
    HookStructWriter.Codec?[] parameterCodecs, HookStructWriter.Codec? resultCodec)
{
    var body = method.Body;
    var il = body.GetILProcessor();
    var first = body.Instructions[0];
    var original = Instruction.Create(OpCodes.Nop);
    var objectType = method.Module.TypeSystem.Object;
    var result = new VariableDefinition(objectType);
    var arguments = new VariableDefinition(new ArrayType(objectType));
    body.Variables.Add(result);
    body.Variables.Add(arguments);

    void Emit(Instruction instruction) => il.InsertBefore(first, instruction);
    Emit(Instruction.Create(OpCodes.Ldstr, key));
    Emit(Instruction.Create(OpCodes.Call, hasHook));
    Emit(Instruction.Create(OpCodes.Brfalse, original));
    Emit(Instruction.Create(OpCodes.Ldc_I4, method.Parameters.Count));
    Emit(Instruction.Create(OpCodes.Newarr, objectType));
    Emit(Instruction.Create(OpCodes.Stloc, arguments));
    foreach (var parameter in method.Parameters)
    {
        if (parameter.ParameterType is ByReferenceType)
        {
            continue;
        }

        Emit(Instruction.Create(OpCodes.Ldloc, arguments));
        Emit(Instruction.Create(OpCodes.Ldc_I4, parameter.Index));
        Emit(Instruction.Create(OpCodes.Ldarg, parameter));
        if (parameterCodecs[parameter.Index] is { } codec)
        {
            Emit(Instruction.Create(OpCodes.Call, codec.Encode));
        }
        else if (parameter.ParameterType.IsValueType)
        {
            Emit(Instruction.Create(OpCodes.Box, parameter.ParameterType));
        }

        Emit(Instruction.Create(OpCodes.Stelem_Ref));
    }
    references.FillSlots(Emit, arguments);

    var bridge = AddOriginalBridge(method, references, parameterCodecs, resultCodec);
    void EmitInvoke()
    {
        Emit(Instruction.Create(OpCodes.Ldstr, key));
        Emit(Instruction.Create(method.IsStatic ? OpCodes.Ldnull : OpCodes.Ldarg_0));
        Emit(Instruction.Create(OpCodes.Ldloc, arguments));
        Emit(Instruction.Create(OpCodes.Ldnull));
        Emit(Instruction.Create(OpCodes.Ldftn, bridge));
        Emit(Instruction.Create(OpCodes.Newobj, originalCtor));
        Emit(Instruction.Create(OpCodes.Ldloca, result));
        Emit(Instruction.Create(OpCodes.Call, invoke));
    }

    if (references.HasReferences)
    {
        var dispatched = new VariableDefinition(method.Module.TypeSystem.Boolean);
        body.Variables.Add(dispatched);
        var tryStart = Instruction.Create(OpCodes.Nop);
        var finallyStart = Instruction.Create(OpCodes.Ldloc, dispatched);
        var finallyEnd = Instruction.Create(OpCodes.Endfinally);
        var afterFinally = Instruction.Create(OpCodes.Ldloc, dispatched);
        Emit(Instruction.Create(OpCodes.Ldc_I4_1));
        Emit(Instruction.Create(OpCodes.Stloc, dispatched));
        Emit(tryStart);
        EmitInvoke();
        Emit(Instruction.Create(OpCodes.Stloc, dispatched));
        Emit(Instruction.Create(OpCodes.Leave, afterFinally));
        Emit(finallyStart);
        Emit(Instruction.Create(OpCodes.Brfalse, finallyEnd));
        references.CopyBack(Emit, arguments);
        Emit(finallyEnd);
        Emit(afterFinally);
        body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally)
        {
            TryStart = tryStart,
            TryEnd = finallyStart,
            HandlerStart = finallyStart,
            HandlerEnd = afterFinally
        });
    }
    else
    {
        EmitInvoke();
    }
    Emit(Instruction.Create(OpCodes.Brfalse, original));
    if (resultCodec is not null)
    {
        Emit(Instruction.Create(OpCodes.Ldloc, result));
        resultCodec.EmitDecode(Emit);
    }
    else if (method.ReturnType.MetadataType != MetadataType.Void)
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
