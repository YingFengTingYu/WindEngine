using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    // WM_TOUCH is available from Windows 7. Older systems retain normal mouse promotion.
    internal sealed class WindowTouch
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Contact
        {
            internal int X, Y; // hundredths of a screen pixel
            internal IntPtr Source;
            internal uint Id, Flags, Mask, Time;
            internal UIntPtr Extra;
            internal uint Width, Height;
        }

        private readonly WindowInput input;
        private readonly Dictionary<int, InputPoint> contacts = new();
        private readonly List<InputTouch> current = new();
        private Contact[] buffer = new Contact[4];
        private bool registered;

        internal WindowTouch(WindowInput input) { this.input = input; }

        internal int Maximum => registered ? Math.Max(0, GetSystemMetrics(95)) : 0;

        internal void Attach(IntPtr hwnd)
        {
            try { registered = RegisterTouchWindow(hwnd, 0); }
            catch (EntryPointNotFoundException) { registered = false; }
        }

        internal void Detach()
        {
            // Destroying the window removes its registration.
            registered = false;
            Cancel();
        }

        internal IList<InputTouch> Snapshot()
        {
            current.Clear();
            foreach (var pair in contacts)
                current.Add(new InputTouch(pair.Key, pair.Value, pair.Value, true, InputTouchState.Moved));
            return current;
        }

        internal void Cancel()
        {
            foreach (var pair in contacts)
                input.Touch(new InputTouch(pair.Key, pair.Value, pair.Value, true, InputTouchState.Invalid));
            contacts.Clear();
        }

        internal static bool FromTouch(long extra) => (unchecked((uint)extra) & 0xffffff80) == 0xff515780;

        internal bool Handle(Control window, ref Message message, bool active)
        {
            if (!registered) return false;
            // Only suppress the compatibility mouse events while we own the native contacts.
            if (message.Msg >= 0x200 && message.Msg <= 0x20e)
                return FromTouch(GetMessageExtraInfo().ToInt64());
            if (message.Msg != 0x240) return false;
            try
            {
                int count = (int)(message.WParam.ToInt64() & 0xffff);
                if (!active || count == 0) return true;
                if (count > buffer.Length) buffer = new Contact[count];
                if (!GetTouchInputInfo(message.LParam, count, buffer, Marshal.SizeOf(typeof(Contact))))
                {
                    Cancel();
                    return true;
                }
                var origin = window.PointToScreen(System.Drawing.Point.Empty);
                Size size = window.ClientSize;
                for (int i = 0; i < count; i++) Process(buffer[i], origin, size);
                return true;
            }
            finally { CloseTouchInputHandle(message.LParam); }
        }

        internal void Process(Contact contact, System.Drawing.Point origin, Size size)
        {
            const int Move = 1, Down = 2, Up = 4;
            int id = contact.Id < int.MaxValue ? (int)contact.Id + 1 : unchecked((int)contact.Id);
            bool known = contacts.TryGetValue(id, out var previous);
            InputTouchState state;
            if ((contact.Flags & Down) != 0) state = InputTouchState.Pressed;
            else if (!known) return; // Ignore trailing updates after cancellation or focus loss.
            else if ((contact.Flags & Up) != 0) state = InputTouchState.Released;
            else if ((contact.Flags & Move) != 0) state = InputTouchState.Moved;
            else return;
            var point = new InputPoint(
                Math.Max(0, Math.Min(size.Width - 1, contact.X / 100 - origin.X)),
                Math.Max(0, Math.Min(size.Height - 1, contact.Y / 100 - origin.Y)));
            if (state == InputTouchState.Released) contacts.Remove(id);
            else contacts[id] = point;
            bool hasPrevious = state != InputTouchState.Pressed;
            input.Touch(new InputTouch(id, point, hasPrevious ? previous : point, hasPrevious, state));
        }

        [DllImport("user32.dll")] private static extern bool RegisterTouchWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetTouchInputInfo(IntPtr handle, int count, [Out] Contact[] contacts, int size);
        [DllImport("user32.dll")] private static extern bool CloseTouchInputHandle(IntPtr handle);
        [DllImport("user32.dll")] private static extern IntPtr GetMessageExtraInfo();
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    }
}
