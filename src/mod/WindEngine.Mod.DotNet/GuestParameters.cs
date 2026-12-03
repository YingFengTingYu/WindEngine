using System.Reflection;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private sealed record BclParameter(BclMethod Method, int Position, BclProperty? Property = null)
        {
            internal ParameterDefinition? Parameter => Position < 0 ? null : Method.Metadata.Parameters[Position];
            internal Mono.Cecil.ICustomAttributeProvider Provider => Parameter is { } p ? p : Method.Metadata.MethodReturnType;
        }

        private static bool TryParameters(ManagedVm vm, MethodReference site, object? target, object?[] args, out object? result)
        {
            result = null;
            if (TryBody(vm, site, target, out result) || CustomModifiers(vm, site, target, out result)
                || TryEventOrHandle(vm, site, target, args, out result))
            {
                return true;
            }

            if (target is BclProperty property && site.Name == "GetIndexParameters" && site.DeclaringType.FullName == "System.Reflection.PropertyInfo")
            {
                var accessor = property.Getter ?? property.Setter!;
                var function = new BclMethod(accessor, property.DeclaringType, property.ReflectedType);
                var array = vm.NewArray(((ArrayType)site.ReturnType).ElementType, GenericContext.Empty, property.Metadata.Parameters.Count);
                for (int i = 0; i < array.Length; i++)
                {
                    array.SetValue(new BclParameter(function, i, property), i);
                }

                result = array; return true;
            }
            if (target is BclMethod method && site.DeclaringType.FullName is
                "System.Reflection.MethodBase" or "System.Reflection.MethodInfo" or "System.Reflection.ConstructorInfo")
            {
                if (site.Name == "get_ReturnParameter")
                {
                    result = new BclParameter(method, -1);
                    return true;
                }
                if (site.Name == "GetParameters")
                {
                    var array = vm.NewArray(((ArrayType)site.ReturnType).ElementType, GenericContext.Empty, method.Metadata.Parameters.Count);
                    for (int i = 0; i < array.Length; i++)
                    {
                        array.SetValue(new BclParameter(method, i), i);
                    }

                    result = array;
                    return true;
                }
            }
            if (target is not BclParameter parameter || site.DeclaringType.FullName != "System.Reflection.ParameterInfo")
            {
                return false;
            }

            var declaration = parameter.Method;
            var p = parameter.Parameter;
            var scope = GenericContext.For(declaration.DeclaringType) with { Methods = declaration.MethodArguments ?? [] };
            switch (site.Name)
            {
                case "get_Name": result = p?.Name ?? declaration.Metadata.MethodReturnType.Name; return true;
                case "get_Member": result = parameter.Property is { } indexed ? indexed : declaration; return true;
                case "get_MetadataToken":
                    result = FrameworkMetadataToken(p is null ? declaration.Metadata.MethodReturnType : p); return true;
                case "get_Position": result = parameter.Position; return true;
                case "get_Attributes": result = (int)(p?.Attributes ?? declaration.Metadata.MethodReturnType.Attributes); return true;
                case "get_ParameterType": result = new BclType(vm.ResolveType(p?.ParameterType ?? declaration.Metadata.ReturnType, scope)); return true;
                case "get_IsOptional": result = p?.IsOptional == true; return true;
                case "get_IsIn": result = p?.IsIn == true; return true;
                case "get_IsOut": result = p?.IsOut == true; return true;
                case "get_IsRetval": result = p?.IsReturnValue ?? declaration.Metadata.MethodReturnType.Attributes.HasFlag(Mono.Cecil.ParameterAttributes.Retval); return true;
                case "get_HasDefaultValue":
                case "get_RawDefaultValue":
                case "get_DefaultValue":
                    var value = p == null ? DBNull.Value : ParameterDefault(vm, p, scope, site.Name == "get_RawDefaultValue");
                    result = site.Name == "get_HasDefaultValue" ? value != DBNull.Value && value != Missing.Value : value;
                    return true;
                default: return false;
            }
        }

        private static bool CustomModifiers(ManagedVm vm, MethodReference site, object? target, out object? result)
        {
            result = null;
            if (site.Name is not ("GetRequiredCustomModifiers" or "GetOptionalCustomModifiers"))
            {
                return false;
            }

            TypeReference? signature = target switch
            {
                BclField f => f.Metadata.FieldType,
                BclProperty p => p.Metadata.PropertyType,
                BclParameter p => p.Parameter?.ParameterType ?? p.Method.Metadata.ReturnType,
                _ => null
            };
            if (signature == null)
            {
                return false;
            }

            var modifiers = new List<TypeReference>();
            while (signature is IModifierType modifier)
            {
                if ((signature is RequiredModifierType) == (site.Name == "GetRequiredCustomModifiers"))
                {
                    modifiers.Add(modifier.ModifierType);
                }

                signature = modifier.ElementType;
            }
            result = TypeArray(vm, site, modifiers);
            return true;
        }

        private static object? ParameterDefault(ManagedVm vm, ParameterDefinition parameter, GenericContext scope, bool raw = false)
        {
            if (parameter.HasConstant)
            {
                if (raw || parameter.Constant == null)
                {
                    return parameter.Constant;
                }

                var type = vm.ResolveType(parameter.ParameterType, scope);
                if (IsBoundEnumType(type))
                {
                    return new BoundEnumConstant(type, Convert.ToInt32(parameter.Constant));
                }

                return vm.ConvertValue(parameter.Constant, type, GenericContext.Empty);
            }
            foreach (var attribute in parameter.CustomAttributes)
            {
                if (!PackageAssemblies.IsFramework(PackageAssemblies.Scope(attribute.AttributeType)))
                {
                    continue;
                }

                if (attribute.AttributeType.FullName == "System.Runtime.CompilerServices.DecimalConstantAttribute"
                                    && attribute.ConstructorArguments is [var scale, var sign, var high, var middle, var low])
                {
                    static int Word(object value) => value is uint u ? unchecked((int)u) : (int)value;
                    return new decimal(Word(low.Value), Word(middle.Value), Word(high.Value), (byte)sign.Value != 0, (byte)scale.Value);
                }
                if (attribute.AttributeType.FullName == "System.Runtime.CompilerServices.DateTimeConstantAttribute"
                    && attribute.ConstructorArguments is [var ticks])
                {
                    return new DateTime((long)ticks.Value);
                }
            }
            return parameter.IsOptional ? Missing.Value : DBNull.Value;
        }
    }
}
