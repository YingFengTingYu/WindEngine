using WindEngine.App;
using WindEngine.Graphics.Imaging;
using WindEngine;

namespace WindEngine.Samples
{
    // Exercises the same continuation path in desktop NativeAOT and browser WASM builds.
    internal static class LoopProbe
    {
        internal static async Task RunAsync(Application app)
        {
            int owner = Environment.CurrentManagedThreadId;
            await Task.Yield();
            await Task.Delay(20, app.Loop.Lifetime);
            if (Environment.CurrentManagedThreadId != owner || Application.Current != app || SynchronizationContext.Current != app.Loop.SynchronizationContext)
            {
                throw new InvalidOperationException("Async continuation did not return to the Core AppLoop.");
            }

            using DeviceImage image = app.Render.GraphicsDriver.CreateImage(1, 1);
            app.Render.GraphicsDriver.SetImageData(image, [unchecked((int)0xFFFFFFFF)]);
            Console.WriteLine("PASS AppLoop: await resumed on the owner thread and uploaded a texture.");
        }
    }
}
