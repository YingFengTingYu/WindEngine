using System;
using System.Collections;
using System.IO;
using UnityEngine;
using WindEngine;
using WindEngine.Platforms.Unity;
using WindEngine.Samples;

public sealed class HelloPlayer : WindEngineHost
{
    protected override App CreateGame(AppHostServices services) => new UnitySampleGame(services);
    protected override void Start()
    {
        base.Start();
        if (Array.IndexOf(Environment.GetCommandLineArgs(), "-windSmoke") >= 0)
        {
            Application.runInBackground = true;
            StartCoroutine(CheckScreen());
        }
    }
    private IEnumerator CheckScreen()
    {
        // A hidden Windows player has no readable swap chain. Read the output of the
        // same presentation pass from the camera's own GPU target.
        var camera = GetComponent<Camera>();
        var output = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        output.Create();
        camera.targetTexture = output;
        int presented = 0;
        void CountCamera(UnityEngine.Rendering.ScriptableRenderContext context, Camera drawn)
        {
            if (drawn == camera) presented++;
        }
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += CountCamera;
        for (int i = 0; i < 8; i++) yield return new WaitForEndOfFrame();
        Texture2D image = null;
        var originalTarget = RenderTexture.active;
        try
        {
            if (presented == 0) camera.Render();
            Debug.Log($"WindEngine presentation: {presented} camera pass(es), pipeline {UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline}, camera viewport {camera.pixelRect}.");
            RenderTexture.active = output;
            image = new Texture2D(output.width, output.height, TextureFormat.RGBA32, false, true);
            image.ReadPixels(new UnityEngine.Rect(0, 0, image.width, image.height), 0, 0, false);
            image.Apply();
            string screenshot = Environment.GetEnvironmentVariable("WIND_UNITY_SCREENSHOT");
            if (!string.IsNullOrEmpty(screenshot)) File.WriteAllBytes(screenshot, image.EncodeToPNG());
            var scale = new ScreenScales();
            scale.Init(Screen.width, Screen.height, LogicalWidth, LogicalHeight);
            Color32 At(int x, int y) => image.GetPixel((int)(scale.TransX + x * scale.ScaleRatioX), Screen.height - 1 - (int)(scale.TransY + y * scale.ScaleRatioY));
            var red = At(130, 257);
            var black = At(130, 384);
            var green = At(310, 360);
            var background = At(410, 440);
            int glyphPixels = 0;
            for (int y = 70; y < 115; y += 2)
                for (int x = 60; x < 420; x += 2) if (At(x, y).r > 200) glyphPixels++;
            Debug.Log($"WindEngine screen: {red}, {black}, {green}, {background}, glyph pixels {glyphPixels}; GPU {SystemInfo.graphicsDeviceName}");
            if (red.r < 240 || red.g > 15 || black.r > 15 || green.g < 240 || green.r > 15 || background.b < 45 || background.b > 65 || glyphPixels < 25)
            {
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = FrameTexture;
                    image.ReadPixels(new UnityEngine.Rect(0, 0, image.width, image.height), 0, 0, false);
                    image.Apply();
                    Debug.Log($"Offscreen target {FrameTexture}: {At(130, 257)}, {At(310, 360)}, {At(410, 440)}.");
                    if (!string.IsNullOrEmpty(screenshot)) File.WriteAllBytes(Path.ChangeExtension(screenshot, "target.png"), image.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
                throw new InvalidOperationException("Unexpected Player framebuffer.");
            }
            Debug.Log("PASS WindEngine Unity Windows Player");
            Application.Quit(0);
        }
        catch (Exception error) { Debug.LogException(error); Application.Quit(1); }
        finally
        {
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= CountCamera;
            RenderTexture.active = originalTarget;
            camera.targetTexture = null;
            Destroy(output);
            Destroy(image);
        }
    }
}
