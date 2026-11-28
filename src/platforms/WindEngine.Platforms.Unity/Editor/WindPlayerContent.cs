using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using WindEngine;
using WindEngine.Assets;
using WindEngine.Platforms.Unity;

internal sealed class WindPlayerContent : BuildPlayerProcessor
{
    private static string ArchivePath => Path.GetFullPath(Path.Combine(Application.dataPath, "../BuildData/Game.content"));

    public override void PrepareForBuild(BuildPlayerContext context)
    {
        var path = ArchivePath;
        if (!File.Exists(path)) throw new BuildFailedException("Stage the game's Game.content in BuildData before building the Player.");
        WarnAboutMissingShaders(path);
        context.AddAdditionalPathToStreamingAssets(path, "WindEngine/Game.content");
        var notices = Path.Combine(Path.GetDirectoryName(path), "licenses");
        if (Directory.Exists(notices)) context.AddAdditionalPathToStreamingAssets(notices, "WindEngine/licenses");
    }

    [MenuItem("WindEngine/Check Effect Shaders")]
    private static void CheckEffectShaders()
    {
        if (!File.Exists(ArchivePath))
        {
            Debug.LogWarning("Stage BuildData/Game.content before checking WindEngine effect shaders.");
            return;
        }
        int missing = WarnAboutMissingShaders(ArchivePath);
        Debug.Log($"WindEngine effect shader check finished: {missing} missing.");
    }

    private static int WarnAboutMissingShaders(string path)
    {
        const string effectType = "wind.effect";
        int missing = 0;
        using var archive = new ContentArchive(path);
        foreach (var catalogName in archive.Names.Where(name => name.EndsWith(".catalog", StringComparison.OrdinalIgnoreCase)))
        {
            using var stream = archive.OpenRead(catalogName);
            var catalog = AssetMetadata.ReadCatalog(stream);
            if (!catalog.Resources.Any(resource => resource.Type == effectType)) continue;

            using var package = new AssetPackage(catalog.Package, catalogName, archive);
            foreach (var resource in package.Descriptors.Where(resource => resource.Type == effectType))
            {
                using var payload = package.Acquire(resource);
                var effect = WindFxDocument.Read(payload.Bytes);
                foreach (var technique in effect.Techniques)
                foreach (var pass in technique.Passes)
                {
                    if (pass.Shaders.Count == 0) continue;
                    var shaderPath = UnityRenderDevice.EffectShaderPath(effect, technique, pass);
                    if (Resources.Load<Shader>(shaderPath)) continue;
                    Debug.LogWarning($"Missing Unity shader for WindFX '{resource.Id}' " +
                        $"({catalogName}, bundle '{package.GetBundle(resource.Id.Name)}'). Expected Resources/{shaderPath}.shader");
                    missing++;
                }
            }
        }
        return missing;
    }
}
