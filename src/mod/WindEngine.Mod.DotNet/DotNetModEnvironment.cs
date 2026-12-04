using System.Runtime.InteropServices;
using Mono.Cecil;

namespace WindEngine.Mod.DotNet
{
    internal sealed partial record DotNetModProfile
    {
        internal bool SystemInformation { get; init; }
        internal bool UserAndMachineNames { get; init; }
        internal IReadOnlyDictionary<string, string>? Variables { get; init; }
        internal IReadOnlyDictionary<string, bool>? AppSwitches { get; init; }
        internal string[]? CommandLine { get; init; }
    }

    public sealed partial class DotNetModBackend
    {
        /// <summary>Supplies initial AppContext switches. Each mod session can update its own copy.</summary>
        public DotNetModBackend WithAppContextSwitches(IReadOnlyDictionary<string, bool> switches)
        {
            ArgumentNullException.ThrowIfNull(switches);
            var copy = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (var (key, value) in switches)
            {
                ArgumentException.ThrowIfNullOrEmpty(key);
                copy.Add(key, value);
            }
            return new(this, profile with { AppSwitches = copy });
        }

        /// <summary>Grants read access to OS / processor information. Personal identifiers require a separate opt-in.</summary>
        public DotNetModBackend WithSystemInformation(bool includeUserAndMachineNames = false) =>
            new(this, profile with { SystemInformation = true, UserAndMachineNames = includeUserAndMachineNames });

        /// <summary>Sets the program name and argument vector seen by the mod. By default it sees its package entry name.</summary>
        public DotNetModBackend WithCommandLine(string program, params string[] arguments)
        {
            ArgumentException.ThrowIfNullOrEmpty(program);
            ArgumentNullException.ThrowIfNull(arguments);
            if (arguments.Any(a => a == null))
            {
                throw new ArgumentException("Mod arguments must be strings.", nameof(arguments));
            }

            return new(this, profile with { CommandLine = [program, .. arguments] });
        }

        /// <summary>Seeds a private environment table for each mod. A guest can update its own copy.</summary>
        public DotNetModBackend WithEnvironmentVariables(IReadOnlyDictionary<string, string> variables)
        {
            ArgumentNullException.ThrowIfNull(variables);
            var snapshot = new Dictionary<string, string>(ManagedVm.EnvironmentKeyComparer);
            foreach (var (key, value) in variables)
            {
                ManagedVm.ValidateEnvironmentKey(key);
                ArgumentNullException.ThrowIfNull(value);
                snapshot.Add(key, value);
            }
            return new(this, profile with { Variables = snapshot });
        }
    }

    internal sealed partial class ManagedVm
    {
        internal static StringComparer EnvironmentKeyComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        internal int ExitCode { get; set; }
        internal string EntryFile { get; private set; } = "";
        private Dictionary<string, string>? variables;
        private Dictionary<string, bool>? appSwitches;

        internal bool ReadAppSwitch(string switchName, out bool value)
        {
            ArgumentException.ThrowIfNullOrEmpty(switchName);
            value = false;
            return (appSwitches ?? Profile.AppSwitches)?.TryGetValue(switchName, out value) == true;
        }

        internal void WriteAppSwitch(string switchName, bool value)
        {
            ArgumentException.ThrowIfNullOrEmpty(switchName);
            appSwitches ??= Profile.AppSwitches == null ? new(StringComparer.Ordinal) : new(Profile.AppSwitches, StringComparer.Ordinal);
            appSwitches[switchName] = value;
        }
        internal static void ValidateEnvironmentKey(string key)
        {
            ArgumentException.ThrowIfNullOrEmpty(key);
            if (key.Contains('=') || key.Contains('\0'))
            {
                throw new ArgumentException("Invalid environment variable name.", nameof(key));
            }
        }

        internal string? GetVariable(string key)
        {
            ArgumentNullException.ThrowIfNull(key);
            var entries = variables ?? Profile.Variables;
            return entries != null && entries.TryGetValue(key, out var value) ? value : null;
        }

        internal void SetVariable(string key, string? value)
        {
            ValidateEnvironmentKey(key);
            variables ??= Profile.Variables == null ? new(EnvironmentKeyComparer) : new(Profile.Variables, EnvironmentKeyComparer);
            if (value == null)
            {
                variables.Remove(key);
            }
            else
            {
                variables[key] = value;
            }
        }
    }

    internal static partial class ManagedBcl
    {
        internal static bool AllowsEnvironment(ManagedVm vm, MethodReference m)
        {
            if (m.HasThis)
            {
                return false;
            }

            if (m.DeclaringType.FullName == "System.Runtime.InteropServices.RuntimeInformation")
            {
                return vm.Profile.SystemInformation && m.Name is "get_ProcessArchitecture" or "get_OSArchitecture" && m.Parameters.Count == 0;
            }

            if (m.DeclaringType.FullName != "System.Environment")
            {
                return false;
            }

            return m.Name switch
            {
                "get_ExitCode" => m.Parameters.Count == 0,
                "set_ExitCode" => m.Parameters is [{ ParameterType.MetadataType: MetadataType.Int32 }],
                "get_TickCount" => vm.Profile.SystemInformation && ValidScalarSignature(m) && m.FullName == "System.Int32 System.Environment::get_TickCount()",
                "GetCommandLineArgs" => m.FullName == "System.String[] System.Environment::GetCommandLineArgs()",
                "GetEnvironmentVariable" => m.Parameters is [{ ParameterType.MetadataType: MetadataType.String }],
                "SetEnvironmentVariable" => m.Parameters is [{ ParameterType.MetadataType: MetadataType.String }, { ParameterType.MetadataType: MetadataType.String }],
                "get_OSVersion" or "get_ProcessorCount" or "get_SystemPageSize" or "get_Is64BitOperatingSystem" => vm.Profile.SystemInformation && m.Parameters.Count == 0,
                "get_UserName" or "get_MachineName" => vm.Profile.UserAndMachineNames && m.Parameters.Count == 0,
                _ => false
            };
        }

        private static bool TryEnvironment(ManagedVm vm, MethodReference m, object? target, object?[] args, out object? result)
        {
            result = null;
            if (m.DeclaringType.FullName == "System.AppContext" && !m.HasThis && ValidScalarSignature(m))
            {
                if (m.FullName == "System.Boolean System.AppContext::TryGetSwitch(System.String,System.Boolean&)" &&
                    args is [string or null, VmReference or null])
                {
                    result = vm.ReadAppSwitch((string)args[0]!, out bool value);
                    ((VmReference?)args[1] ?? throw new NullReferenceException()).Value = value;
                    return true;
                }
                if (m.FullName == "System.Void System.AppContext::SetSwitch(System.String,System.Boolean)" && args is [string or null, bool valueToSet])
                {
                    vm.WriteAppSwitch((string)args[0]!, valueToSet);
                    return true;
                }
            }
            if (target is OperatingSystem os && m.DeclaringType.FullName == "System.OperatingSystem" && args.Length == 0)
            {
                switch (m.Name)
                {
                    case "get_Platform": result = (int)os.Platform; return true;
                    case "get_VersionString" or "ToString": result = os.VersionString; return true;
                    case "get_Version": result = os.Version; return true;
                }
            }
            if (!AllowsEnvironment(vm, m))
            {
                return false;
            }

            switch (m.Name)
            {
                case "GetCommandLineArgs":
                    string[] commandLine = vm.Profile.CommandLine is { } configured ? (string[])configured.Clone() : [vm.EntryFile];
                    result = vm.TrackScalarArray((ArrayType)m.ReturnType, commandLine);
                    break;
                case "get_ExitCode": result = vm.ExitCode; break;
                case "get_TickCount": result = Environment.TickCount; break;
                case "set_ExitCode": vm.ExitCode = (int)args[0]!; break;
                case "GetEnvironmentVariable": result = vm.GetVariable((string)args[0]!); break;
                case "SetEnvironmentVariable": vm.SetVariable((string)args[0]!, (string?)args[1]); break;
                case "get_OSVersion": result = Environment.OSVersion; break;
                case "get_ProcessorCount": result = Environment.ProcessorCount; break;
                case "get_SystemPageSize": result = Environment.SystemPageSize; break;
                case "get_Is64BitOperatingSystem": result = Environment.Is64BitOperatingSystem; break;
                case "get_UserName": result = Environment.UserName; break;
                case "get_MachineName": result = Environment.MachineName; break;
                case "get_ProcessArchitecture": result = (int)RuntimeInformation.ProcessArchitecture; break;
                case "get_OSArchitecture": result = (int)RuntimeInformation.OSArchitecture; break;
                default: return false;
            }
            return true;
        }
    }
}
