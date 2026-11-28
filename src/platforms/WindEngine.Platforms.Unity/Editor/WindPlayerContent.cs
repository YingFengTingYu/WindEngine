using System.IO;
using UnityEditor.Build;
using UnityEngine;

internal sealed class WindPlayerContent : BuildPlayerProcessor
{
    public override void PrepareForBuild(BuildPlayerContext context)
    {
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../BuildData/Game.content"));
        if (!File.Exists(path)) throw new BuildFailedException("Stage the game's Game.content in BuildData before building the Player.");
        context.AddAdditionalPathToStreamingAssets(path, "WindEngine/Game.content");
        var notices = Path.Combine(Path.GetDirectoryName(path), "licenses");
        if (Directory.Exists(notices)) context.AddAdditionalPathToStreamingAssets(notices, "WindEngine/licenses");
    }
}
