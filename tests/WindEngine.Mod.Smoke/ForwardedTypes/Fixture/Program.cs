using Mono.Cecil;

const string fixture = "Forwarded.Fixture";
var version = new Version(1, 0, 0, 0);
string output = args.Single();
Directory.CreateDirectory(output);

using (var assembly = NewAssembly("ForwardedImplementation"))
{
    var module = assembly.MainModule;
    module.Types.Add(new TypeDefinition(fixture, "Second", TypeAttributes.Public, module.TypeSystem.Object));
    var outer = new TypeDefinition(fixture, "Outer", TypeAttributes.Public, module.TypeSystem.Object);
    var zulu = AddNested(outer, "Zulu", TypeAttributes.NestedPublic);
    var hidden = AddNested(outer, "Hidden", TypeAttributes.NestedPrivate);
    AddNested(outer, "Alpha", TypeAttributes.NestedPublic);
    AddNested(zulu, "Deep", TypeAttributes.NestedPublic);
    AddNested(hidden, "NotVisible", TypeAttributes.NestedPublic);
    module.Types.Add(outer);
    var generic = new TypeDefinition(fixture, "Generic`1", TypeAttributes.Public, module.TypeSystem.Object);
    generic.GenericParameters.Add(new GenericParameter("T", generic));
    module.Types.Add(generic);
    Write(assembly);

    TypeDefinition AddNested(TypeDefinition parent, string name, TypeAttributes attributes)
    {
        var definition = new TypeDefinition("", name, attributes, module.TypeSystem.Object);
        parent.NestedTypes.Add(definition);
        return definition;
    }
}

using (var bridge = NewAssembly("ForwardedBridge"))
{
    var target = AddReference(bridge, "ForwardedImplementation");
    foreach (var name in new[] { "Second", "Generic`1", "Outer" }) AddForwarder(bridge, name, target);
    Write(bridge);
}

using (var facade = NewAssembly("ForwardedFacade"))
{
    var bridge = AddReference(facade, "ForwardedBridge");
    AddForwarder(facade, "Generic`1", bridge);
    var outer = AddForwarder(facade, "Outer", bridge);
    facade.MainModule.ExportedTypes.Add(new ExportedType("", "Alpha", facade.MainModule, bridge)
    {
        Attributes = TypeAttributes.NestedPublic,
        DeclaringType = outer
    });
    AddForwarder(facade, "Second", bridge).Attributes = 0;
    Write(facade);
}

using (var broken = NewAssembly("ForwardedPartial"))
{
    var missing = AddReference(broken, "ForwardedMissing");
    var target = AddReference(broken, "ForwardedImplementation");
    AddForwarder(broken, "Unreachable", missing);
    AddForwarder(broken, "Second", target);
    AddForwarder(broken, "Deleted", target);
    AddForwarder(broken, "Outer", target);
    // The missing reference is exercised during reflection in an opt-in stream image.
    Write(broken, ".bin");
}

using (var target = NewAssembly("ForwardedNestedTarget"))
{
    var module = target.MainModule;
    var parent = new TypeDefinition(fixture, "Parent", TypeAttributes.Public, module.TypeSystem.Object);
    parent.NestedTypes.Add(new TypeDefinition("", "Valid", TypeAttributes.NestedPublic, module.TypeSystem.Object));
    var ghost = new TypeReference(fixture, "Ghost", module, AddReference(target, "ForwardedMissing"));
    parent.NestedTypes.Add(new TypeDefinition("", "Invalid", TypeAttributes.NestedPublic, ghost));
    module.Types.Add(parent);
    module.Types.Add(new TypeDefinition(fixture, "Survivor", TypeAttributes.Public, module.TypeSystem.Object));
    Write(target, ".bin");
}

using (var facade = NewAssembly("ForwardedNestedFacade"))
{
    var target = AddReference(facade, "ForwardedNestedTarget");
    AddForwarder(facade, "Parent", target);
    AddForwarder(facade, "Survivor", target);
    Write(facade, ".bin");
}

AssemblyDefinition NewAssembly(string name) =>
    AssemblyDefinition.CreateAssembly(new AssemblyNameDefinition(name, version), name + ".dll", ModuleKind.Dll);

AssemblyNameReference AddReference(AssemblyDefinition assembly, string name)
{
    var target = new AssemblyNameReference(name, version);
    assembly.MainModule.AssemblyReferences.Add(target);
    return target;
}

ExportedType AddForwarder(AssemblyDefinition assembly, string name, AssemblyNameReference target)
{
    var forwarder = new ExportedType(fixture, name, assembly.MainModule, target) { Attributes = TypeAttributes.Forwarder };
    assembly.MainModule.ExportedTypes.Add(forwarder);
    return forwarder;
}

void Write(AssemblyDefinition assembly, string extension = ".dll") => assembly.Write(
    Path.Combine(output, assembly.Name.Name + extension), new WriterParameters { DeterministicMvid = true, Timestamp = 0 });
