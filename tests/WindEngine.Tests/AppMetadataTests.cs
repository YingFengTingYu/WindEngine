using System.Text.Json;
using System.Xml.Linq;
using WindEngine.Build;

internal static class AppMetadataTests
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("wind-app-");
        try
        {
            string FileAt(string name) => Path.Combine(directory.FullName, name);
            const string title = "A & B = <游戏>";
            const string id = "org.example.sample";
            const string guid = "{C2B3F35B-3E5D-4F94-8E36-23198E096647}";
            void Generate(string platform, string template)
            {
                File.WriteAllText(FileAt("template"), template);
                File.WriteAllLines(FileAt("settings"), [
                    $"platform={platform}", $"title={title}", $"id={id}", "version=2.3.4", "build=7",
                    "fourPartVersion=2.3.4.5", "code=True", $"template={FileAt("template")}",
                    "title.zh=标题 & 测试", "title.en-GB=Game UK",
                    "icon=logo", $"productId={guid}", "tizenAppId=org.example.sample.tv"
                ]);
                AppMetadata.Generate(FileAt("settings"));
                if (File.ReadAllText(FileAt("template")) != template) throw new Exception("Source template changed.");
            }

            Generate("Uwp", """
                <Package xmlns="urn:test" xmlns:uap="urn:uap"><Identity Publisher="CN=Test"/>
                <Properties><DisplayName/></Properties><Applications><Application>
                <uap:VisualElements/></Application></Applications></Package>
                """);
            XNamespace ns = "urn:test";
            var uwp = XElement.Load(FileAt("Package.appxmanifest"));
            var identity = uwp.Element(ns + "Identity");
            if ((string)identity.Attribute("Name") != id || (string)identity.Attribute("Version") != "2.3.4.5" ||
                (string)identity.Attribute("Publisher") != "CN=Test" || uwp.Descendants(ns + "DisplayName").Single().Value != title ||
                (string)uwp.Descendants(XName.Get("VisualElements", "urn:uap")).Single().Attribute("DisplayName") != title)
                throw new Exception("Unexpected UWP identity or title.");

            Generate("wp7", "<Deployment><App><Tokens><Title/></Tokens></App></Deployment>");
            var phone = XElement.Load(FileAt("WMAppManifest.xml")).Element("App");
            if ((string)phone.Attribute("ProductID") != guid || phone.Descendants("Title").Single().Value != title ||
                (string)phone.Attribute("Title") != title || (string)phone.Attribute("Version") != "2.3.4.5")
                throw new Exception("Unexpected phone metadata.");

            Generate("ios-legacy", "<plist><dict><key>CFBundleName</key><string>old</string></dict></plist>");
            if (XElement.Load(FileAt("zh.lproj/InfoPlist.strings")).Descendants("string").Count(x => x.Value == "标题 & 测试") != 2 ||
                !File.Exists(FileAt("en-GB.lproj/InfoPlist.strings"))) throw new Exception("Invalid localized bundle title.");
            var plist = XElement.Load(FileAt("Info.plist")).Descendants("key")
                .ToDictionary(key => key.Value, key => key.ElementsAfterSelf().First().Value);
            if (plist["CFBundleIdentifier"] != id || plist["CFBundleName"] != title || plist["CFBundleDisplayName"] != title ||
                plist["CFBundleShortVersionString"] != "2.3.4" || plist["CFBundleVersion"] != "7")
                throw new Exception("Unexpected bundle metadata.");

            Generate("tizen", """<manifest xmlns="urn:test"><ui-application><label/></ui-application></manifest>""");
            var tizen = XElement.Load(FileAt("tizen-manifest.xml"));
            var ui = tizen.Element(ns + "ui-application");
            if ((string)tizen.Attribute("package") != id || (string)tizen.Attribute("version") != "2.3.4" ||
                (string)ui.Attribute("appid") != id + ".tv" || ui.Element(ns + "label").Value != title ||
                !ui.Elements(ns + "label").Any(e => (string)e.Attribute(XNamespace.Xml + "lang") == "zh" && e.Value == "标题 & 测试") ||
                ui.Element(ns + "icon").Value != "logo.png") throw new Exception("Unexpected Tizen identity.");

            Generate("android", "");
            if (XElement.Load(FileAt("values-zh/wind_title.xml")).Value != "\"标题 & 测试\"" ||
                !File.Exists(FileAt("values-en-rGB/wind_title.xml"))) throw new Exception("Missing Android title resources.");

            Generate("web", "<head><!--WindEngineApp--></head>");
            using var localized = JsonDocument.Parse(File.ReadAllText(FileAt("manifest.zh.webmanifest")));
            if (localized.RootElement.GetProperty("name").GetString() != "标题 & 测试" ||
                !File.ReadAllText(FileAt("index.html")).Contains("wind-title.js")) throw new Exception("Missing Web title selection.");
            using var manifest = JsonDocument.Parse(File.ReadAllText(FileAt("manifest.webmanifest")));
            if (manifest.RootElement.GetProperty("name").GetString() != title ||
                manifest.RootElement.GetProperty("id").GetString() != "./" + id ||
                !File.ReadAllText(FileAt("index.html")).Contains("<title>A &amp; B = &lt;游戏&gt;</title>") ||
                !File.ReadAllText(FileAt("AppInfo.g.cs")).Contains(JsonSerializer.Serialize(title)))
                throw new Exception("Invalid Web or C# escaping.");
        }
        finally { directory.Delete(true); }
    }
}
