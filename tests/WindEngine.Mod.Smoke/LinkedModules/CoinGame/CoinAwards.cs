using WindEngine.Mod;

public static class CoinAwards
{
    [ModEntry]
    public static void Initialize()
    {
#if CHECK_MODULE_NAMES
        var assembly = typeof(CoinAwards).Assembly;
        var manifest = assembly.ManifestModule;
        var rules = assembly.GetModule("CoinAwardRules.netmodule");
        if (manifest.Name != "CoinAwards.dll" || manifest.ScopeName != "CoinAwards.Scope" ||
            manifest.ToString() != manifest.ScopeName || assembly.GetModule("CoinAwards.Scope") != manifest ||
            assembly.GetModule("CoinAwards.dll") != null || rules != typeof(CoinAwardRules).Module ||
            rules.Name != "CoinAwardRules.netmodule" || rules.ScopeName != rules.Name || rules.ToString() != rules.ScopeName)
            throw new System.InvalidOperationException("The loaded award package has inconsistent module names.");
        var matches = rules.FindTypes(System.Reflection.Module.FilterTypeNameIgnoreCase, "coinawardrules");
        if (matches.Length != 1 || matches[0].Module != rules)
            throw new System.InvalidOperationException("Could not discover the linked award rules.");
        matches[0].GetMethod(nameof(CoinAwardRules.Initialize)).Invoke(null, null);
#else
        CoinAwardRules.Initialize();
#endif
    }
}
