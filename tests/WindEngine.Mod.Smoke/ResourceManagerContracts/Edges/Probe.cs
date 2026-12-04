using System.Globalization;
using System.Reflection;
using System.Resources;
using WindEngine.Mod;

[assembly: NeutralResourcesLanguage("fr", UltimateResourceFallbackLocation.Satellite)]

public static class Cases
{
    public static void Main(string[] args)
    {
        if (args is ["satellite"]) { ObserveSingleSatellite(); return; }
        if (args is ["satellites"]) { ObserveSatellites(); return; }
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-CA");
        Observe();
    }

    public static void ObserveSingleSatellite() => ReadSatellite("fr");

    public static void ObserveSatellites()
    {
        ObserveSingleSatellite();
        ReadSatellite("fr-CA");
    }

    [ModCallback("resource.satellite")]
    public static void SatelliteCallback(bool multiple)
    {
        if (multiple) ObserveSatellites();
        else ObserveSingleSatellite();
    }

    private static void ReadSatellite(string culture)
    {
        string identity = typeof(ResourceGuest.Probe).Assembly.FullName.Replace("ResourceGuest,", "ResourceGuest.resources,")
            .Replace("Culture=neutral", "Culture=" + culture);
        var domain = AppDomain.CurrentDomain;
        var satellite = domain.Load(new AssemblyName(identity));
        bool enumerated = false;
        foreach (var current in domain.GetAssemblies())
        {
            if (ReferenceEquals(current, satellite)) enumerated = true;
        }
        Console.WriteLine(enumerated);
        Console.WriteLine(satellite.FullName);
        using var bytes = satellite.GetManifestResourceStream("ResourceGuest.Strings." + culture + ".resources");
        Console.WriteLine(bytes.ReadByte());
    }

    [ModCallback("resource.verify")]
    public static void Observe()
    {
        var assembly = typeof(Cases).Assembly;
        var fallback = new ResourceManager("CaseGuest.Tests", assembly);
        Show(() => fallback.GetString("Default", CultureInfo.GetCultureInfo("en-US")));
        Show(() => fallback.GetString("Missing", CultureInfo.InvariantCulture));
        var primary = new ResourceManager("resourceguest.strings", typeof(ResourceGuest.Probe).Assembly, null);
        Show(() => primary.GetString("Greeting", CultureInfo.InvariantCulture));
        var byType = new ResourceManager(typeof(ResourceGuest.Strings));
        Show(() => byType.BaseName);
        Show(() => byType.GetString("Greeting", CultureInfo.InvariantCulture));
        Show(() => primary.GetString(""));
        Show(() => primary.GetString(null));
        Show(() => new ResourceManager(null, assembly).BaseName);
        Show(() => new ResourceManager("Tests", null).BaseName);
        Show(() => new ResourceManager((Type)null).BaseName);
        Show(() => new ResourceManager("ResourceGuest.Missing", typeof(ResourceGuest.Probe).Assembly).GetString("text"));
        var raw = new ResourceManager("CaseGuest.Raw", assembly);
        Show(() => raw.GetString("Text", CultureInfo.InvariantCulture));
        Show(() => raw.GetString("Null", CultureInfo.InvariantCulture));
        Show(() => raw.GetString("Number", CultureInfo.InvariantCulture));
        Show(() => raw.GetString("Opaque", CultureInfo.InvariantCulture));
    }

    private static void Show(Func<string> read)
    {
        try { Console.WriteLine(read() ?? "<missing>"); }
        catch (ArgumentNullException error) { Console.WriteLine(error.GetType().Name + "/" + error.ParamName); }
        catch (Exception error) { Console.WriteLine(error.GetType().Name); }
    }
}
