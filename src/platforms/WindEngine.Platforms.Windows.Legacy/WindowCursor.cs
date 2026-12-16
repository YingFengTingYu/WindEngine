using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WindEngine.Graphics.Imaging;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    // Cursor(IntPtr) borrows the handle. Keep it alive until the window switches cursors.
    internal sealed class WindowCursor : IDisposable
    {
        private IntPtr handle;
        private Cursor custom;
        private CursorRequest current;

        internal void Apply(Control window, CursorRequest request)
        {
            if (request == current) return;
            IntPtr replacement = request.Png.IsEmpty ? IntPtr.Zero : Create(request);
            var cursor = replacement == IntPtr.Zero ? null : new Cursor(replacement);
            try
            {
                window.Cursor = cursor ?? (request.Type == MouseCursorType.Link ? Cursors.Hand :
                    request.Type == MouseCursorType.Text ? Cursors.IBeam : Cursors.Default);
            }
            catch
            {
                cursor?.Dispose();
                if (replacement != IntPtr.Zero) DestroyCursor(replacement);
                throw;
            }
            Dispose();
            custom = cursor;
            handle = replacement;
            current = request;
        }

        private static IntPtr Create(CursorRequest request)
        {
            int w = request.Width, h = request.Height;
            if (w < 1 || h < 1 || (uint)request.HotSpotX >= w || (uint)request.HotSpotY >= h ||
                !ImagePixels.TryDecode(request.Png, out int sw, out int sh, out var pixels, out _))
                return IntPtr.Zero;

            // RT_CURSOR stores the hotspot, a bottom-up BGRA DIB and a DWORD-aligned AND mask.
            int stride = checked((w + 31) / 32 * 4);
            int size = checked(4 + 40 + (4 * w + stride) * h);
            var data = new byte[size];
            using (var writer = new BinaryWriter(new MemoryStream(data)))
            {
                writer.Write(checked((ushort)request.HotSpotX));
                writer.Write(checked((ushort)request.HotSpotY));
                writer.Write(40);
                writer.Write(w);
                writer.Write(h * 2);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.BaseStream.Position = 44;
                for (int y = h - 1; y >= 0; y--)
                {
                    int row = (int)((long)y * sh / h) * sw;
                    for (int x = 0; x < w; x++)
                    {
                        int rgba = pixels[row + (int)((long)x * sw / w)];
                        writer.Write((byte)(rgba >> 16));
                        writer.Write((byte)(rgba >> 8));
                        writer.Write((byte)rgba);
                        writer.Write((byte)(rgba >> 24));
                    }
                }
            }
            return CreateIconFromResourceEx(data, data.Length, false, 0x30000, w, h, 0);
        }

        public void Dispose()
        {
            custom?.Dispose();
            if (handle != IntPtr.Zero) DestroyCursor(handle);
            handle = IntPtr.Zero;
            custom = null;
            current = null;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr CreateIconFromResourceEx(byte[] bits, int size, bool icon, int version, int width, int height, int flags);
        [DllImport("user32.dll")] private static extern bool DestroyCursor(IntPtr cursor);
    }
}
