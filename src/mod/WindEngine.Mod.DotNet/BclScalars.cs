using System.Globalization;
using System.Numerics;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal static partial class ManagedBcl
    {
        private static bool ConvertPrimitive(ManagedVm vm, string method, object? value, out object? result)
        {
            switch (method)
            {
                case "ToBoolean": result = Convert.ToBoolean(value, vm.Profile.CurrentCulture); return true;
                case "ToByte": result = Convert.ToByte(value, vm.Profile.CurrentCulture); return true;
                case "ToSByte": result = Convert.ToSByte(value, vm.Profile.CurrentCulture); return true;
                case "ToInt16": result = Convert.ToInt16(value, vm.Profile.CurrentCulture); return true;
                case "ToUInt16": result = Convert.ToUInt16(value, vm.Profile.CurrentCulture); return true;
                case "ToInt32": result = Convert.ToInt32(value, vm.Profile.CurrentCulture); return true;
                case "ToUInt32": result = Convert.ToUInt32(value, vm.Profile.CurrentCulture); return true;
                case "ToInt64": result = Convert.ToInt64(value, vm.Profile.CurrentCulture); return true;
                case "ToUInt64": result = Convert.ToUInt64(value, vm.Profile.CurrentCulture); return true;
                case "ToSingle": result = Convert.ToSingle(value, vm.Profile.CurrentCulture); return true;
                case "ToDouble": result = Convert.ToDouble(value, vm.Profile.CurrentCulture); return true;
                case "ToChar": result = Convert.ToChar(value, vm.Profile.CurrentCulture); return true;
                case "ToString": result = Convert.ToString(value, vm.Profile.CurrentCulture); return true;
                default: result = null; return false;
            }
        }

        private static bool TryParseNumber(ManagedVm vm, MethodReference method, object?[] args, out object? result)
        {
            result = null;
            var p = method.Parameters;
            if (method.HasThis || !ValidScalarSignature(method) || p.Count == 0 ||
                p[0].ParameterType.MetadataType != MetadataType.String)
            {
                return false;
            }
            int end = p.Count;
            VmReference? output = null;
            if (method.Name == "TryParse")
            {
                if (method.ReturnType.MetadataType != MetadataType.Boolean || p[^1].ParameterType is not ByReferenceType byref ||
                    !Matches(byref.ElementType, method.DeclaringType) || args[^1] is not VmReference destination)
                {
                    return false;
                }
                output = destination;
                end--;
            }
            else if (!Matches(method.DeclaringType, method.ReturnType))
            {
                return false;
            }
            int index = 1;
            NumberStyles? styles = null;
            if (index < end && CapabilityType(p[index].ParameterType, "System.Globalization.NumberStyles"))
            {
                styles = (NumberStyles)(int)args[index++]!;
            }
            object? provider = null;
            if (index < end && CapabilityType(p[index].ParameterType, "System.IFormatProvider"))
            {
                provider = args[index++];
            }
            if (index != end)
            {
                return false;
            }
            IFormatProvider format = provider as IFormatProvider ?? (provider == null ? vm.Profile.CurrentCulture : new ModFormatter(vm, method.Module, provider));
            var text = (string?)args[0];
            object Parse<T>() where T : struct, INumberBase<T>
            {
                if (text != null)
                {
                    vm.ChargeBlock(text.Length);
                }

                if (output == null)
                {
                    return styles is { } style ? T.Parse(text!, style, format) : T.Parse(text!, format);
                }
                T number;
                bool parsed = styles is { } explicitStyle ? T.TryParse(text, explicitStyle, format, out number) : T.TryParse(text, format, out number);
                output.Value = number;
                return parsed;
            }
            result = method.DeclaringType.FullName switch
            {
                "System.Byte" => Parse<byte>(),
                "System.SByte" => Parse<sbyte>(),
                "System.UInt16" => Parse<ushort>(),
                "System.Int16" => Parse<short>(),
                "System.UInt32" => Parse<uint>(),
                "System.Int32" => Parse<int>(),
                "System.UInt64" => Parse<ulong>(),
                "System.Int64" => Parse<long>(),
                "System.Single" => Parse<float>(),
                "System.Double" => Parse<double>(),
                "System.Decimal" => Parse<decimal>(),
                _ => null
            };
            return result != null;
        }

        private static bool TryPrimitive(ManagedVm vm, string owner, MethodReference method, object? target, object?[] args, out object? result)
        {
            result = null;
            if (method.Name is "Parse" or "TryParse" && TryParseNumber(vm, method, args, out result))
            {
                return true;
            }
            if (owner is not ("System.Boolean" or "System.Byte" or "System.SByte" or "System.Int16" or "System.UInt16"
                or "System.Int32" or "System.UInt32" or "System.Int64" or "System.UInt64" or "System.Single" or "System.Double" or "System.Char"))
            {
                return false;
            }

            switch (method.Name, args.Length)
            {
                case ("ToUpperOrdinal" or "ToLowerOrdinal", 1) when owner == "System.Char" && !method.HasThis &&
                    ValidScalarSignature(method) && method.ReturnType.MetadataType == MetadataType.Char &&
                    method.Parameters[0].ParameterType.MetadataType == MetadataType.Char && args[0] is char character:
                    result = OrdinalCase(character, method.Name == "ToUpperOrdinal"); return true;
                case ("ToString", 0): result = FormatValue(vm, target); return true;
                case ("ToString", 1) when args[0] is string format && target is IFormattable scalar:
                    result = scalar.ToString(format, vm.Profile.CurrentCulture); return true;
                case ("GetHashCode", 0): result = target!.GetHashCode(); return true;
                case ("Equals", 1): result = Equals(target, args[0]); return true;
                case ("CompareTo", 1) when target is IComparable value: result = value.CompareTo(args[0]); return true;
                case ("Parse", 1) when args[0] is string:
                    return ConvertPrimitive(vm, "To" + method.DeclaringType.Name, args[0], out result);
                case ("TryParse", 2) when args[1] is VmReference output && method.Parameters[0].ParameterType.MetadataType == MetadataType.String:
                    try
                    {
                        if (args[0] is null)
                        {
                            throw new FormatException();
                        }

                        if (!ConvertPrimitive(vm, "To" + method.DeclaringType.Name, args[0], out var parsed))
                        {
                            return false;
                        }

                        output.Value = parsed; result = true;
                    }
                    catch (Exception error) when (error is FormatException or OverflowException)
                    {
                        ConvertPrimitive(vm, "To" + method.DeclaringType.Name, null, out var zero);
                        output.Value = zero; result = false;
                    }
                    return true;
            }
            return false;
        }

        private static bool TryString(ManagedVm vm, MethodReference method, string? target, object?[] args, out object? result)
        {
            result = null;
            switch (method.Name)
            {
                case "get_Length" when args.Length == 0: result = target!.Length; return true;
                case "get_Chars" when args is [int index]: result = target![index]; return true;
                case "ToString" when args.Length == 0: result = target; return true;
                case "op_Equality" when args.Length == 2: result = (string?)args[0] == (string?)args[1]; return true;
                case "op_Inequality" when args.Length == 2: result = (string?)args[0] != (string?)args[1]; return true;
                case "Equals" when method.HasThis && ValidScalarSignature(method) &&
                    method.FullName == "System.Boolean System.String::Equals(System.Object)":
                    result = target!.Equals(args[0]); return true;
                case "Concat" when method.Parameters.All(p => p.ParameterType.FullName is "System.String" or "System.Object"):
                    result = string.Concat(args.Select(v => FormatValue(vm, v))); return true;
                case "Concat" when args is [Array array] && method.Parameters[0].ParameterType is ArrayType:
                    result = string.Concat(array.Cast<object?>().Select(v => FormatValue(vm, v))); return true;
                case "Substring" when args is [int start]: result = target!.Substring(start); return true;
                case "Substring" when args is [int start, int count]: result = target!.Substring(start, count); return true;
                case "Insert" when method.HasThis && ValidScalarSignature(method) &&
                    method.FullName == "System.String System.String::Insert(System.Int32,System.String)":
                    var addition = (string?)args[1] ?? throw new ArgumentNullException("value");
                    int insertion = (int)args[0]!;
                    if ((uint)insertion <= (uint)target!.Length && target.Length > MaxCollectionLength - addition.Length)
                    {
                        throw new VmLimitException("Inserted string exceeds the mod size limit.");
                    }

                    result = target.Insert(insertion, addition); return true;
                case "ToUpperInvariant" when args.Length == 0: result = target!.ToUpperInvariant(); return true;
                case "ToLowerInvariant" when args.Length == 0: result = target!.ToLowerInvariant(); return true;
                case "ToUpperOrdinal" or "ToLowerOrdinal" when method.HasThis && args.Length == 0 &&
                    ValidScalarSignature(method) && method.ReturnType.MetadataType == MetadataType.String:
                    result = OrdinalCase(vm, target!, method.Name == "ToUpperOrdinal"); return true;
                case "Replace" when method.HasThis && ValidScalarSignature(method) && method.FullName is
                    "System.String System.String::Replace(System.String,System.String)" or
                    "System.String System.String::Replace(System.String,System.String,System.StringComparison)":
                    var oldText = (string?)args[0] ?? throw new ArgumentNullException("oldValue");
                    ArgumentException.ThrowIfNullOrEmpty(oldText, "oldValue");
                    var replacement = (string?)args[1];
                    var mode = args.Length == 3 ? (StringComparison)(int)args[2]! : StringComparison.Ordinal;
                    if (vm.Profile.InvariantGlobalization)
                    {
                        mode = InvariantComparison(mode);
                    }

                    var culture = mode is StringComparison.CurrentCulture or StringComparison.CurrentCultureIgnoreCase ?
                                            vm.Profile.CurrentCulture : CultureInfo.InvariantCulture;
                    var options = mode switch
                    {
                        StringComparison.Ordinal => CompareOptions.Ordinal,
                        StringComparison.OrdinalIgnoreCase => CompareOptions.OrdinalIgnoreCase,
                        StringComparison.CurrentCulture or StringComparison.InvariantCulture => CompareOptions.None,
                        StringComparison.CurrentCultureIgnoreCase or StringComparison.InvariantCultureIgnoreCase => CompareOptions.IgnoreCase,
                        _ => throw new ArgumentException("Invalid string comparison.", "comparisonType")
                    };
                    // This upper bound avoids a counting pass for ordinary strings. Cultural matches can
                    // occupy a different number of UTF-16 code units from the search term.
                    if ((long)target!.Length * (1L + (replacement?.Length ?? 0)) > MaxCollectionLength)
                    {
                        long total = target.Length;
                        var tail = target.AsSpan();
                        while (!tail.IsEmpty)
                        {
                            int index = culture.CompareInfo.IndexOf(tail, oldText, options, out int matched);
                            if (index < 0 || matched == 0)
                            {
                                break;
                            }

                            vm.Tick();
                            total += (replacement?.Length ?? 0) - matched;
                            if (total > MaxCollectionLength)
                            {
                                throw new VmLimitException("Replacement string exceeds the mod size limit.");
                            }

                            tail = tail[(index + matched)..];
                        }
                    }
                    result = options is CompareOptions.Ordinal or CompareOptions.OrdinalIgnoreCase ?
                        target.Replace(oldText, replacement, mode) : target.Replace(oldText, replacement, options == CompareOptions.IgnoreCase, culture);
                    return true;
                case "Replace" when args is [char oldChar, char newChar]: result = target!.Replace(oldChar, newChar); return true;
                default: return false;
            }
        }

        // Type names in a MemberRef are insufficient on their own. Core types and their
        // reference-assembly facades may use the same signatures across target frameworks.
        internal static bool ScalarPlatformType(TypeReference type)
        {
            var scope = PackageAssemblies.Scope(type);
            return scope.Name is "mscorlib" or "netstandard" or "System.Private.CoreLib" or "System.Runtime" or "System"
                or "System.Runtime.Extensions" or "System.Memory" or "System.Numerics" or "System.Numerics.Vectors"
                or "System.Text.Encoding" or "System.Text.Encoding.Extensions" or "System.Globalization" or "System.IO"
                && PackageAssemblies.IsFramework(scope);
        }

        private static bool ValidScalarSignature(MethodReference method) =>
            method.CallingConvention == MethodCallingConvention.Default && !method.ExplicitThis &&
            !method.HasGenericParameters && method is not MethodSpecification && method.DeclaringType is not TypeSpecification &&
            ScalarPlatformType(method.DeclaringType) && ScalarPlatformType(method.ReturnType) &&
            method.Parameters.All(p => ScalarPlatformType(p.ParameterType));
    }
}
