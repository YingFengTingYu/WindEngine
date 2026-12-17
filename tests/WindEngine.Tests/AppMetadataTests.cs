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
            void Generate(string platform, string template, bool translated = true)
            {
                File.WriteAllText(FileAt("template"), template);
                File.WriteAllLines(FileAt("settings"), [
                    $"platform={platform}", $"title={title}", $"id={id}", "version=2.3.4", "build=7",
                    "fourPartVersion=2.3.4.5", "code=True", $"template={FileAt("template")}",
                    .. translated ? new[] { "title.zh=标题 & 测试", "title.en-GB=Game UK" } : Array.Empty<string>(),
                    "icon=logo", $"productId={guid}", "tizenAppId=org.example.sample.tv"
                ]);
                AppMetadata.Generate(FileAt("settings"));
                if (File.ReadAllText(FileAt("template")) != template) throw new Exception("Source template changed.");
            }

            const string package = """
                <Package xmlns="urn:test" xmlns:uap="urn:uap"><Identity Publisher="CN=Test"/>
                <Properties><DisplayName/></Properties><Resources><Resource Language="en-GB"/></Resources>
                <Applications><Application><uap:VisualElements><uap:DefaultTile ShortName="Old"/></uap:VisualElements>
                </Application></Applications></Package>
                """;
            Generate("Uwp", package);
            XNamespace ns = "urn:test";
            var uwp = XElement.Load(FileAt("Package.appxmanifest"));
            var identity = uwp.Element(ns + "Identity");
            const string resource = "ms-resource:WindEngineTitle";
            string Label(string tag) => XElement.Load(FileAt($"lang-{tag}/Resources.resw")).Element("data").Element("value").Value;
            if ((string)identity.Attribute("Name") != id || (string)identity.Attribute("Version") != "2.3.4.5" ||
                (string)identity.Attribute("Publisher") != "CN=Test" || uwp.Descendants(ns + "DisplayName").Single().Value != resource ||
                (string)uwp.Descendants(XName.Get("VisualElements", "urn:uap")).Single().Attribute("DisplayName") != resource ||
                (string)uwp.Descendants(XName.Get("DefaultTile", "urn:uap")).Single().Attribute("ShortName") != resource ||
                uwp.Descendants(ns + "Resource").Count() != 3 || File.ReadAllLines(FileAt("uwp.list")).Length != 4 ||
                Label("zh-Hans") != "标题 & 测试" || Label("zh-Hant") != "标题 & 测试" || Label("en-GB") != "Game UK" || Label("und") != title)
                throw new Exception("Unexpected UWP identity or title.");
            Generate("uwp", package, translated: false);
            if (XElement.Load(FileAt("Package.appxmanifest")).Descendants(ns + "DisplayName").Single().Value != title)
                throw new Exception("Untranslated UWP title must stay literal.");

            const string deployment = "<Deployment><App><Tokens><Title/></Tokens></App></Deployment>";
            Generate("wp7", deployment);
            var phone = XElement.Load(FileAt("WMAppManifest.xml")).Element("App");
            if ((string)phone.Attribute("ProductID") != guid || phone.Descendants("Title").Single().Value != "@AppResLib.dll,-200" ||
                (string)phone.Attribute("Title") != "@AppResLib.dll,-100" || (string)phone.Attribute("Version") != "2.3.4.5")
                throw new Exception("Unexpected phone metadata.");
            foreach (var (suffix, text) in new[] { ("", title), (".0804.mui", "标题 & 测试"), (".0809.mui", "Game UK") })
            {
                string name = "AppResLib.dll" + suffix;
                using var image = new System.Reflection.PortableExecutable.PEReader(File.OpenRead(FileAt(name)));
                var section = image.GetSectionData(".rsrc").GetContent().AsSpan();
                var value = System.Text.Encoding.Unicode.GetBytes(text);
                int first = section.IndexOf(value);
                if (!File.ReadAllLines(FileAt("wp7.list")).Contains(name) || image.HasMetadata ||
                    image.PEHeaders.PEHeader.AddressOfEntryPoint != 0 || first < 0 || section[(first + value.Length)..].IndexOf(value) < 0)
                    throw new Exception("Invalid phone shell resource " + name);
            }
            Generate("wp7", deployment, translated: false);
            if ((string)XElement.Load(FileAt("WMAppManifest.xml")).Element("App").Attribute("Title") != title)
                throw new Exception("Untranslated phone title must stay literal.");

            var control = new byte[0x4000];
            control[0x200] = 42; // author
            control[0x302C] = 1; // existing language flag
            control[0x3060] = 55; // display version
            var labels = AppTitles.Read(AppMetadata.Settings(FileAt("settings")));
            labels.Add("zh", "中文");
            labels.Add("zh-Hant", "繁體");
            labels.Add("en-GB", "UK");
            AppTitles.LocalizeNacp(control, labels);
            string Name(int slot) => System.Text.Encoding.UTF8.GetString(control, slot * 0x300,
                Array.IndexOf(control, (byte)0, slot * 0x300) - slot * 0x300);
            if (Name(0) != "" || Name(1) != "UK" || Name(13) != "繁體" || Name(14) != "中文" ||
                control[0x302C] != 3 || control[0x302D] != 0x60 || control[0x200] != 42 || control[0x3060] != 55)
                throw new Exception("Invalid Switch title slots, flags or metadata.");
            try
            {
                AppTitles.LocalizeNacp(control, new() { ["en"] = new string('界', 171) });
                throw new Exception("Oversized Switch name was accepted.");
            }
            catch (InvalidDataException) { }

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
