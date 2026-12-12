using WindEngine.Resources.Loaders;
using Hello.Resources;
using WindEngine;
using WindEngine.Resources;

using ResourceManager manager = new();
manager.Register(new BinaryResourceLoader());
manager.Register(new LocalizationLoader());
foreach (string package in new[] { "game", "expansion" })
{
    manager.MountAssetCatalog(package, $"Demo.{package}.catalog");
}

GameResources game = new(manager);
ExpansionResources expansion = new(manager);
using Localization localization = new(manager);
localization.SetCulture("zh-CN", expansion.Chinese.Id, game.Chinese.Id);
if (localization.Translate("TITLE") != "扩展包标题" || localization.Translate("START") != "开始")
{
    throw new InvalidOperationException("Localization package fallback failed.");
}

using ResourceLease<BinaryResource> settings = manager.Get<BinaryResource>("Settings", new ResourceScope("expansion", "game")).Load();
if (settings.Value.Bytes.IsEmpty)
{
    throw new InvalidOperationException("Resource scope fallback failed.");
}

Console.WriteLine("PASS: two MSBuild-generated asset catalogs, typed references, localization and explicit scope fallback.");
