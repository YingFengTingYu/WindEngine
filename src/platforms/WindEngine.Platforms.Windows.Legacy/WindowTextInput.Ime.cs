using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WindEngine.Input;

namespace WindEngine.Platforms.Windows.Legacy
{
    internal sealed partial class WindowTextInput
    {
        private const int Composition = 0x8, CursorPosition = 0x80, Result = 0x800;
        private IntPtr window;
        private int candidateX, candidateY;
        internal bool IsComposing { get; private set; }

        internal void Attach(IntPtr handle)
        {
            window = handle;
            if (Enabled) PositionIme();
        }

        internal bool HandleIme(ref Message message)
        {
            if (!Enabled) return false;
            switch (message.Msg)
            {
                case 0x281: // WM_IME_SETCONTEXT: draw preedit inside the editor, leave candidates to the IME.
                    message.LParam = new IntPtr(message.LParam.ToInt64() & 0x7fffffff);
                    return false;
                case 0x10d: // WM_IME_STARTCOMPOSITION
                    decoder.Reset();
                    IsComposing = true;
                    PositionIme();
                    return true;
                case 0x10e: // WM_IME_ENDCOMPOSITION
                    Reset();
                    return true;
                case 0x10f: // WM_IME_COMPOSITION
                    int flags = unchecked((int)message.LParam.ToInt64());
                    if (flags == 0) { Reset(); return true; }
                    if ((flags & (Composition | CursorPosition | Result)) == 0) return false;
                    return ReadIme(message.HWnd, flags);
                case 0x286: // WM_IME_CHAR, for IMEs that use the character path
                    Commit(unchecked((char)message.WParam.ToInt64()));
                    return true;
                default:
                    return false;
            }
        }

        private bool ReadIme(IntPtr handle, int flags)
        {
            IntPtr context = ImmGetContext(handle);
            if (context == IntPtr.Zero) return false;
            string result = null, composition = null;
            int cursor = 0;
            try
            {
                if ((flags & Result) != 0) result = ReadString(context, Result);
                if ((flags & (Composition | CursorPosition)) != 0)
                {
                    composition = ReadString(context, Composition);
                    cursor = ImmGetCompositionStringW(context, CursorPosition, null, 0);
                }
            }
            finally { ImmReleaseContext(handle, context); }
            // Release the native context before user code can transfer focus or close the window.
            if (result == null && composition == null) return false;
            ApplyIme(result, composition, cursor);
            return true; // DefWindowProc would generate a second copy through WM_CHAR.
        }

        internal void ApplyIme(string result, string composition, int cursor)
        {
            if (!Enabled) return;
            decoder.Reset();
            if (result != null)
            {
                Reset();
                if (Enabled && result.Length != 0)
                    TextInput?.Invoke(this, new TextInputReceivedEventArgs(result));
            }
            if (!Enabled || composition == null) return;
            IsComposing = composition.Length != 0;
            TextComposition?.Invoke(this, new TextCompositionEventArgs(composition, Math.Max(0, cursor), 0));
        }

        private static string ReadString(IntPtr context, int index)
        {
            int size = ImmGetCompositionStringW(context, index, null, 0);
            if (size < 0) return null;
            if (size == 0) return string.Empty;
            byte[] data = new byte[size];
            int actual = ImmGetCompositionStringW(context, index, data, size);
            return actual < 0 || actual > size ? null : System.Text.Encoding.Unicode.GetString(data, 0, actual);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FormPosition
        {
            internal uint Style;
            internal int X, Y, Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Candidate
        {
            internal uint Index;
            internal FormPosition Position;
        }

        private void PositionIme()
        {
            if (window == IntPtr.Zero) return;
            IntPtr handle = window;
            IntPtr context = ImmGetContext(handle);
            if (context == IntPtr.Zero) return;
            try
            {
                var form = new FormPosition { Style = 0x40, X = candidateX, Y = candidateY };
                var candidate = new Candidate { Position = form };
                ImmSetCandidateWindow(context, ref candidate);
                form.Style = 2;
                ImmSetCompositionWindow(context, ref form);
            }
            finally { ImmReleaseContext(handle, context); }
        }

        [DllImport("imm32.dll")] private static extern IntPtr ImmGetContext(IntPtr hwnd);
        [DllImport("imm32.dll")] private static extern bool ImmReleaseContext(IntPtr hwnd, IntPtr context);
        [DllImport("imm32.dll", ExactSpelling = true)]
        private static extern int ImmGetCompositionStringW(IntPtr context, int index, [Out] byte[] data, int count);
        [DllImport("imm32.dll")] private static extern bool ImmSetCandidateWindow(IntPtr context, ref Candidate candidate);
        [DllImport("imm32.dll")] private static extern bool ImmSetCompositionWindow(IntPtr context, ref FormPosition form);
    }
}
