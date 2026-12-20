using System.Globalization;
using System.Text.Json;
using Mono.Cecil;

// Read the published metadata. Do not load or execute any package, or require its target workload.
internal static class PublicApi
{
    public static IEnumerable<string> Read(ModuleDefinition module)
    {
        foreach (var forwarded in module.ExportedTypes.Where(t => t.IsForwarder))
            yield return $"forward {forwarded.FullName} -> {forwarded.Scope.Name}";

        foreach (var type in module.GetTypes().Where(Visible))
        {
            string name = type.FullName;
            string kind = type.IsInterface ? "interface" : type.IsEnum ? "enum" : type.IsValueType ? "struct" : "class";
            string bases = string.Join(", ", type.Interfaces.Select(i => i.InterfaceType.FullName)
                .Append(type.BaseType?.FullName).Where(n => n != null).Order(StringComparer.Ordinal));
            string declaration = $"{Visibility(type)}{Flag(type.IsAbstract, "abstract")}{Flag(type.IsSealed, "sealed")}{kind}{Generics(type)}";
            yield return $"{name} {declaration}{(bases.Length == 0 ? "" : " : " + bases)}{Attributes(type)}";

            foreach (var field in type.Fields.Where(f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly))
            {
                string flags = Flag(!field.IsPublic, "protected") + Flag(field.IsStatic, "static")
                    + Flag(field.IsInitOnly, "readonly") + Flag(field.IsLiteral, "const");
                yield return $"{name} :: {flags}{field.FieldType.FullName} {field.Name}{Constant(field)}{Attributes(field)}";
            }

            // Keep accessors as methods to capture asymmetric visibility, init-only setters and abstract slots.
            foreach (var method in type.Methods.Where(Visible))
            {
                string flags = Flag(!method.IsPublic, "protected") + Flag(method.IsStatic, "static")
                    + Flag(method.IsAbstract, "abstract") + Flag(method.IsVirtual, "virtual")
                    + Flag(method.IsNewSlot, "newslot") + Flag(method.IsFinal, "final");
                string parameters = string.Join(", ", method.Parameters.Select(Parameter));
                string result = method.ReturnType.FullName + Attributes(method.MethodReturnType);
                yield return $"{name} :: {flags}{result} {method.Name}{Generics(method)}({parameters}){Attributes(method)}";
            }

            foreach (var property in type.Properties.Where(p => Visible(p.GetMethod) || Visible(p.SetMethod)))
                yield return $"{name} :: property {property.PropertyType.FullName} {property.Name}{Attributes(property)}";
            foreach (var evt in type.Events.Where(e => Visible(e.AddMethod) || Visible(e.RemoveMethod)))
                yield return $"{name} :: event {evt.EventType.FullName} {evt.Name}{Attributes(evt)}";
        }
    }

    private static bool Visible(TypeDefinition type) => type.IsPublic ||
        (type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly) && Visible(type.DeclaringType);

    private static bool Visible(MethodDefinition? m) => m != null && (m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly);

    private static string Visibility(TypeDefinition t) => t.IsNestedFamily || t.IsNestedFamilyOrAssembly ? "protected " : "";
    private static string Flag(bool enabled, string name) => enabled ? name + " " : "";

    private static string Parameter(ParameterDefinition p) =>
        Flag(p.IsIn, "in") + Flag(p.IsOut, "out") + Flag(p.IsOptional, "optional") +
        p.ParameterType.FullName + " " + p.Name + Constant(p) + Attributes(p);

    private static string Constant(IConstantProvider value) =>
        !value.HasConstant ? "" : " = " + (value.Constant switch
        {
            null => "null",
            string s => JsonSerializer.Serialize(s),
            char c => JsonSerializer.Serialize(c),
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            var other => other.ToString()
        });

    private static string Generics(IGenericParameterProvider owner)
    {
        if (!owner.HasGenericParameters) return "";
        return "<" + string.Join(", ", owner.GenericParameters.Select(p =>
        {
            string constraints = string.Join("&", p.Constraints.Select(c => c.ConstraintType.FullName).Order(StringComparer.Ordinal));
            return p.Name + (p.Attributes == 0 ? "" : " " + p.Attributes)
                + (constraints.Length == 0 ? "" : " : " + constraints) + Attributes(p);
        })) + ">";
    }

    // Only contract-bearing attributes. Compare their encoded arguments without resolving platform assemblies.
    private static string Attributes(ICustomAttributeProvider provider)
    {
        if (!provider.HasCustomAttributes) return "";
        return string.Concat(provider.CustomAttributes.Where(a => a.AttributeType.Name is
            "ParamArrayAttribute" or "ParamCollectionAttribute" or "ExtensionAttribute" or "IsReadOnlyAttribute"
            or "IsByRefLikeAttribute" or "RequiredMemberAttribute" or "SetsRequiredMembersAttribute"
            or "NullableAttribute" or "NullableContextAttribute" or "NotNullWhenAttribute" or "MaybeNullAttribute"
            or "NotNullIfNotNullAttribute" or "AllowNullAttribute" or "DisallowNullAttribute"
            or "TupleElementNamesAttribute" or "DynamicAttribute" or "ObsoleteAttribute"
            or "DecimalConstantAttribute" or "DateTimeConstantAttribute" or "CallerMemberNameAttribute"
            or "CallerArgumentExpressionAttribute" or "CallerFilePathAttribute" or "CallerLineNumberAttribute"
            or "UnscopedRefAttribute" or "ScopedRefAttribute" or "InlineArrayAttribute" or "FlagsAttribute")
            .Select(a =>
            {
                byte[] data = a.GetBlob();
                string argument = data.Length == 4 ? "" : ":" + Convert.ToHexString(data);
                return $" [{a.AttributeType.Name[..^9]}{argument}]";
            }).Order(StringComparer.Ordinal));
    }
}
