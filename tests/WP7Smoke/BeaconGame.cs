using System;
using System.IO;
using System.IO.IsolatedStorage;
using WindEngine.Graphics.Drawing;
using WindEngine.Graphics.Imaging;
using WindEngine.Input;
using WindEngine.Platforms.WP7;

namespace WP7Smoke
{
    public sealed class BeaconGame : XnaGame
    {
        private DeviceImage lights, panel;
        private double phase;
        private int offset, updates, draws, touches, samples;
        private int left = 160, right = 160;
        private string results = "";
        private System.Threading.Tasks.Task<int> workerRead;

        protected override void LoadGraphics()
        {
            InputGamePadFrame pads = default;
            pads[1] = pads[0];
            if (pads[1].IsConnected)
                throw new InvalidOperationException("Default gamepad frame must be disconnected.");
            using var assets = new PhoneAssetStorage();
            using (var a = assets.OpenRead("stream.bin"))
            using (var b = assets.OpenRead("stream.bin"))
            {
                a.Seek(-2, SeekOrigin.End);
                if (a.ReadByte() != 29 || b.ReadByte() != 3 || a.ReadByte() != 41 || a.ReadByte() != -1)
                    throw new IOException("Packaged resource cursors are not independent.");
                results += "stream=ok\n";
                workerRead = System.Threading.Tasks.Task.Run(() =>
                {
                    using var workerAssets = new PhoneAssetStorage();
                    using var stream = workerAssets.OpenRead("stream.bin");
                    return stream.ReadByte();
                });
            }
            var driver = Context.GraphicsDriver;
            lights = driver.CreateImage(4, 4);
            int[] texels = new int[16];
            for (int i = 0; i < 16; i++)
                texels[i] = unchecked((int)(i < 8 ? ((i & 2) == 0 ? 0xff2040e0u : 0xff40d020u) :
                    ((i & 2) == 0 ? 0xffd08040u : 0xff20c0f0u)));
            driver.SetImageData(lights, texels);
            panel = driver.CreateRenderTarget(320, 192);
        }

        protected override void UpdateGame(TimeSpan elapsed, bool backPressed)
        {
            if (backPressed) { Save(true); Exit(); return; }
            if (workerRead != null && workerRead.IsCompleted)
            {
                if (workerRead.Result != 3) throw new IOException("Worker asset read failed.");
                workerRead = null;
                results += "worker=ok\n";
            }
            var points = Input.GetTouchState();
            for (int i = 0; i < points.Count; i++)
            {
                var touch = points[i];
                if (touch.State != InputTouchState.Pressed && touch.State != InputTouchState.Moved) continue;
                int x = (int)(touch.Position.X * 320 / BackBufferWidth);
                left = Math.Min(left, x);
                right = Math.Max(right, x);
                offset = x - 160;
                touches++;
            }
            phase += elapsed.TotalSeconds * 2;
            updates++;
        }

        protected override void DrawGame(DrawingContext screen)
        {
            if (draws == 0)
            {
                GraphicsChecks.Run(Context);
                results += "graphics=ok\n";
            }
            var scope = Context.BorrowGraphics(panel);
            try
            {
                var g = scope.Graphics;
                g.Clear(new Color(16, 32, 48));
                g.DrawImage(lights, 16, 16, 160, 160);
                g.Color = new Color(16, 64, 224, 128);
                g.FillRect(48, 48, 240, 96);
                g.Color = new Color(124, 230, 245);
                for (int i = 0; i < 12; i++)
                {
                    int h = 6 + (int)(19 * (1 + Math.Sin(phase + i * .55)));
                    g.FillRect(194 + i * 7, 96 - h, 4, 2 * h);
                }
                g.Color = Color.White;
                g.FillRect(150 + offset, 182, 20, 2);
            }
            finally { scope.Dispose(); }
            screen.Clear(Color.Black);
            screen.DrawImage(panel, 0, 0, BackBufferWidth, BackBufferHeight);
            draws++;
            // Read the unbound target only twice. These pixels never feed presentation.
            if ((samples == 0 && updates >= 5) || (samples == 1 && updates >= 60))
            {
                CheckPanel();
                samples++;
                Save(false);
            }
        }

        private void CheckPanel()
        {
            var driver = Context.GraphicsDriver;
            var pixel = new int[1];
            string row = "frame=" + draws + " update=" + updates;
            void Sample(int x, int y, int r, int g, int b)
            {
                using (var view = driver.CreateImage(panel, x, y, 1, 1))
                    driver.GetImageData(view, pixel);
                int p = pixel[0];
                row += " " + p.ToString("X8");
                if (Math.Abs((p & 255) - r) > 1 || Math.Abs(((p >> 8) & 255) - g) > 1 ||
                    Math.Abs(((p >> 16) & 255) - b) > 1 || (p >> 24) != -1)
                    throw new InvalidOperationException("Unexpected ABGR at " + x + "," + y + ": " + row);
            }
            Sample(4, 4, 16, 32, 48);
            Sample(32, 32, 224, 64, 32);
            Sample(152, 32, 32, 208, 64);
            Sample(32, 156, 64, 128, 208);
            Sample(152, 156, 240, 192, 32);
            Sample(60, 60, 120, 64, 128);
            Sample(195, 96, 124, 230, 245);
            results += row + "\n";
        }

        private void Save(bool back)
        {
            using (var store = IsolatedStorageFile.GetUserStoreForApplication())
            using (var writer = new StreamWriter(store.CreateFile("Beacon.txt")))
            {
                writer.Write(results);
                writer.WriteLine("updates=" + updates + " draws=" + draws + " touches=" + touches +
                    " left=" + left + " right=" + right + " back=" + back);
            }
        }

        protected override void UnloadGraphics()
        {
            panel?.Dispose();
            lights?.Dispose();
        }
    }
}
