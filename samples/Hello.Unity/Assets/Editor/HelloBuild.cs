using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using WindEngine.Platforms.Unity;

public static class HelloBuild
{
    [MenuItem("WindEngine/Build Windows Player")]
    public static void Windows()
    {
        const string path = "Assets/Hello.unity";
        const string pipelinePath = "Assets/WindRenderPipeline.asset";
        var pipeline = AssetDatabase.LoadAssetAtPath<WindRenderPipeline>(pipelinePath);
        if (!pipeline)
        {
            pipeline = ScriptableObject.CreateInstance<WindRenderPipeline>();
            AssetDatabase.CreateAsset(pipeline, pipelinePath);
        }
        GraphicsSettings.defaultRenderPipeline = pipeline;
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.CoreCLR);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 960; PlayerSettings.defaultScreenHeight = 540;
        PlayerSettings.colorSpace = ColorSpace.Gamma;
        string output = Environment.GetEnvironmentVariable("WIND_UNITY_PLAYER") ??
            Path.GetFullPath(Path.Combine(Application.dataPath, "../../../artifacts/unity-player/Hello.exe"));
        Directory.CreateDirectory(Path.GetDirectoryName(output));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { path },
            target = BuildTarget.StandaloneWindows64,
            locationPathName = output
        });
        if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException(report.summary.result.ToString());
    }
}
