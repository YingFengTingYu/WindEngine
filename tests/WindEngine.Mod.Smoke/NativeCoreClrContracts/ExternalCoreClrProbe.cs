using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WindEngine.Mod;
using WindEngine.Mod.DotNet;

internal static class ExternalCoreClrProbe
{
    private const string CommonHash = "6E580D1B1C8E2273C227E8FAA8611DA85C882629E7FB8CF4B3E26ACD2321C6A0";
    private static readonly Dictionary<string, (string AdapterHash, string Setting)> Cases = ReadCases();
    private readonly record struct AdapterExecution(Version SdkAssemblyVersion, int VersionOffset, string Sha256);

    internal static bool TryRunCommandLine(string[] args)
    {
        if (args is not ["--external-coreclr", var profile, var suite, var selector, var adapterPath, var guestPath,
            var commonPath, var adapterHash, var guestHash])
        {
            return false;
        }

        Console.WriteLine($"host {RuntimeInformation.ProcessArchitecture} dynamic={RuntimeFeature.IsDynamicCodeSupported}");
        try
        {
            string outcome = Observe(File.ReadAllBytes(adapterPath), File.ReadAllBytes(guestPath),
                File.ReadAllBytes(commonPath), suite, selector, profile, adapterHash, guestHash, out var execution);
            if (execution is { } binding)
            {
                Console.WriteLine($"adapter-execution {binding.SdkAssemblyVersion} {binding.VersionOffset} {binding.Sha256}");
            }
            Console.WriteLine(outcome);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            Environment.ExitCode = 1;
        }
        return true;
    }

    internal static string Observe(byte[] adapter, byte[] guest, byte[] common, string suite, string selector,
        string profile, string adapterSha256, string guestSha256) =>
        Observe(adapter, guest, common, suite, selector, profile, adapterSha256, guestSha256, out _);

    private static string Observe(byte[] adapter, byte[] guest, byte[] common, string suite, string selector,
        string profile, string adapterSha256, string guestSha256, out AdapterExecution? execution)
    {
        execution = null;
        try
        {
            Run(adapter, guest, common, suite, selector, profile, adapterSha256, guestSha256, out execution);
            return "passed";
        }
        catch (Exception error) when (profile == "default" && Cases.TryGetValue(selector, out var entry) &&
            IsExpectedDefaultFailure(entry.Setting, error.GetBaseException()))
        {
            var reason = error.GetBaseException();
            return $"expected-default:{entry.Setting}\n{reason.GetType().Name}: {reason.Message}";
        }
    }

    private static bool IsExpectedDefaultFailure(string setting, Exception reason)
    {
        bool interpreterFault = reason.GetType().Assembly == typeof(DotNetModBackend).Assembly;
        return setting switch
        {
            "explicit-gc" => interpreterFault && (reason.Message == "Explicit garbage collection is disabled for this mod." ||
                reason.Message.EndsWith("unavailable framework call 'System.Void System.GC::Collect()'.", StringComparison.Ordinal)),
            "optional-pinvoke" => interpreterFault && reason.Message.StartsWith(
                "Unregistered native/runtime import 'System.Int32 ManagedNet10.Smoke.Program::UnsupportedNativeEntry()'", StringComparison.Ordinal),
            "layout-metadata" => reason is InvalidOperationException && reason.Message == "struct layout attribute lookup failed",
            "assembly-argv" => reason is InvalidOperationException && reason.Message == "command line argv0 assembly name failed",
            _ => false
        };
    }

    private static void Run(byte[] adapter, byte[] guest, byte[] common, string suite, string selector,
        string profile, string adapterSha256, string guestSha256, out AdapterExecution? execution)
    {
        string expectedGuest = suite switch
        {
            "Smoke" => "E44C87DB014859752E77953F960CEA1BEE629D677F2EFE5FAEB6C85100D1F772",
            "GcContracts" => "89655F5F329D471CBE9B31030BE312B3EA25D2B34A453A341761B97E7ECF29F5",
            "ApiContracts" => "913367AF5CF6BC079C5ED704A2CBAA147ABC7674F54D37925AA599A46CE02A43",
            _ => throw new InvalidDataException("Unknown upstream suite: " + suite)
        };
        if (!selector.StartsWith($"ManagedNet10.{suite}.Program::", StringComparison.Ordinal) ||
            !Cases.TryGetValue(selector, out var entry))
            throw new InvalidDataException("Unknown upstream selector for this suite: " + selector);
        if (guestSha256 != expectedGuest || adapterSha256 != entry.AdapterHash ||
            !Matches(guest, expectedGuest) || !Matches(adapter, entry.AdapterHash) || !Matches(common, CommonHash))
            throw new InvalidDataException("Upstream guest, callback or Common.dll hash mismatch: " + selector);

        var backend = new DotNetModBackend();
        if (profile == "upstream-contracts")
        {
            backend = entry.Setting switch
            {
                "explicit-gc" => backend.WithExplicitGarbageCollection(),
                "layout-metadata" => backend.WithLayoutPseudoAttributes(),
                "optional-pinvoke" => backend.WithOptionalPInvokes(),
                "assembly-argv" => backend.WithCommandLine($"ManagedNet10.{suite}.dll"),
                _ => throw new InvalidDataException("No isolated setting for selector: " + selector)
            };
        }
        else if (profile != "default")
            throw new InvalidDataException("Unknown upstream test profile: " + profile);

        var (boundAdapter, binding) = BindAdapter(adapter);
        execution = binding;
        ConformanceProbe.Run(new() { ["Adapter.dll"] = boundAdapter, ["CoreTests.dll"] = guest, ["Common.dll"] = common }, backend);
    }

    private static (byte[] Image, AdapterExecution Binding) BindAdapter(byte[] adapter)
    {
        const string sdkName = "WindEngine.Mod";
        var sdk = typeof(ModCallbackAttribute).Assembly.GetName();
        if (sdk.Name != sdkName || sdk.Version is not { } version || !string.IsNullOrEmpty(sdk.CultureName) ||
            sdk.GetPublicKeyToken() is { Length: > 0 })
        {
            throw new InvalidDataException("Unexpected Mod SDK identity for the frozen callback.");
        }

        using var pe = new PEReader(new MemoryStream(adapter, writable: false));
        var metadata = pe.GetMetadataReader();
        if (!metadata.IsAssembly || !metadata.StringComparer.Equals(metadata.GetAssemblyDefinition().Name, "Adapter"))
        {
            throw new InvalidDataException("Expected the frozen callback assembly.");
        }

        AssemblyReferenceHandle sdkReference = default;
        foreach (var handle in metadata.AssemblyReferences)
        {
            var reference = metadata.GetAssemblyReference(handle);
            if (!metadata.StringComparer.Equals(reference.Name, sdkName)) continue;
            if (!sdkReference.IsNil || reference.Version != new Version(0, 0, 0, 0) ||
                !reference.Culture.IsNil || !reference.PublicKeyOrToken.IsNil || reference.Flags != 0)
            {
                throw new InvalidDataException("Unexpected frozen callback reference to the Mod SDK.");
            }
            sdkReference = handle;
        }
        if (sdkReference.IsNil) throw new InvalidDataException("Missing frozen callback reference to the Mod SDK.");

        // ECMA-335 AssemblyRef starts with the four 16-bit version components.
        int offset = checked(pe.PEHeaders.MetadataStartOffset + metadata.GetTableMetadataOffset(TableIndex.AssemblyRef) +
            (MetadataTokens.GetRowNumber(sdkReference) - 1) * metadata.GetTableRowSize(TableIndex.AssemblyRef));
        if (adapter.AsSpan(offset, 8).IndexOfAnyExcept((byte)0) >= 0)
        {
            throw new InvalidDataException("Frozen callback AssemblyRef version bytes do not match 0.0.0.0.");
        }

        var image = (byte[])adapter.Clone();
        var versionBytes = image.AsSpan(offset, 8);
        BinaryPrimitives.WriteUInt16LittleEndian(versionBytes, checked((ushort)version.Major));
        BinaryPrimitives.WriteUInt16LittleEndian(versionBytes[2..], checked((ushort)version.Minor));
        BinaryPrimitives.WriteUInt16LittleEndian(versionBytes[4..], checked((ushort)version.Build));
        BinaryPrimitives.WriteUInt16LittleEndian(versionBytes[6..], checked((ushort)version.Revision));
        return (image, new AdapterExecution(version, offset, Hash(image)));
    }

    private static bool Matches(byte[] bytes, string expected) => Hash(bytes) == expected;

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static Dictionary<string, (string, string)> ReadCases()
    {
        using var stream = typeof(ExternalCoreClrProbe).Assembly.GetManifestResourceStream("WindEngine.Tests.ExternalCoreClr.tsv")
            ?? throw new InvalidDataException("Missing original callback fingerprints.");
        using var reader = new StreamReader(stream);
        if (reader.ReadLine() != "selector\tadapterSha256\tisolatedSetting")
            throw new InvalidDataException("Invalid original callback inventory.");
        var cases = new Dictionary<string, (string, string)>(StringComparer.Ordinal);
        while (reader.ReadLine() is string line)
        {
            string[] fields = line.Split('\t');
            if (fields.Length != 3) throw new InvalidDataException("Invalid original callback row.");
            cases.Add(fields[0], (fields[1], fields[2]));
        }
        return cases;
    }
}
