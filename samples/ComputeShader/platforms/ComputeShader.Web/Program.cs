using WindEngine.Graphics.Rendering;
using WindEngine;
using WindEngine.Platforms.Web;
using WindEngine.Samples.ComputeShader;

BrowserApplication.Run("wind.compute-shader", services => new ComputeApp(services), new BrowserHostOptions
{
    GraphicsBackend = GraphicsBackend.WebGPU,
    LogicalWidth = 800,
    LogicalHeight = 600,
    EnableAudio = false
});
