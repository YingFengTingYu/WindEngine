using System;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.GamerServices;
using WindEngine.App;
using WindEngine.Input;

namespace WindEngine.Platforms.WP7
{
    // The phone Guide owns a modal editor and returns a whole string, including an empty one.
    internal sealed class PhoneTextInput : ITextInputEditHandler, ISoftwareKeyboardHandler, IAsyncClipboardHandler
    {
        // Phone 7.1 forbids Clipboard.GetText. Retain in-game paste even if the shell denies a write.
        private string localText = string.Empty;
        public string GetClipboardText() => localText;
        public void SetClipboardText(string text) => TrySetClipboardTextAsync(text);

        public Task<bool> TrySetClipboardTextAsync(string text)
        {
            localText = text ?? string.Empty;
            try
            {
                System.Windows.Clipboard.SetText(localText);
                return Task.FromResult(true);
            }
            catch (Exception e) when (e is System.Security.SecurityException or InvalidOperationException or NotSupportedException)
            {
                // Cut must not delete the selection when the system rejected the write.
                return Task.FromResult(false);
            }
        }

        private readonly PhoneInput input;
        internal PhoneTextInput(PhoneInput input) { this.input = input; }

        private TextInputState state;
        private bool requested;
        private int session;
        public bool Enabled => state != null;
        public bool Showing { get; private set; }
        public int VirtualKeyboardHeight => 0;
        public bool RequestOnTouchRelease => true;

        public event EventHandler<TextInputEditEventArgs> TextEdit;
        public event EventHandler<TextInputReceivedEventArgs> TextInput { add { } remove { } }
        public event EventHandler<TextCompositionEventArgs> TextComposition { add { } remove { } }

        public void StartTextInput(TextInputState value)
        {
            session++;
            state = value;
            // Let selection drags and cancelled taps finish without opening a modal Guide.
            requested = !input.TouchDown;
        }

        public void UpdateTextInputState(TextInputState value) => state = value;

        public void StopTextInput()
        {
            session++;
            state = null;
            requested = false;
        }

        public void RequestSoftwareKeyboard(bool fromTouch)
        {
            if (fromTouch && Enabled && !Showing) requested = true;
        }

        internal void Pump(AppLoop loop)
        {
            if (!requested || Showing || Guide.IsVisible) return;
            requested = false;
            var before = state;
            if (before == null || before.MaxLength == 0 || before.Text.Length > before.MaxLength || before.Text.IndexOf('\0') >= 0) return;
            int generation = session;
            Showing = true;
            try
            {
                Guide.BeginShowKeyboardInput(PlayerIndex.One, " ", " ", before.Text, result =>
                {
                    string answer = null;
                    try { answer = Guide.EndShowKeyboardInput(result); }
                    catch (Exception e) when (e is not OutOfMemoryException) { }
                    finally
                    {
                        // The Guide deactivates the game. Only deliver edits on a resumed game tick.
                        loop.TryPost(() => Finish(generation, before, answer));
                    }
                }, null, before.IsSecure);
            }
            catch (GuideAlreadyVisibleException) { Showing = false; requested = true; }
            catch (ArgumentException) { Showing = false; }
            catch (NotSupportedException) { Showing = false; }
            catch (InvalidOperationException) { Showing = false; }
        }

        private void Finish(int generation, TextInputState before, string answer)
        {
            Showing = false;
            if (answer == null || generation != session || state == null || before.Text != state.Text ||
                before.IsSecure != state.IsSecure || before.Multiline != state.Multiline || state.MaxLength == 0) return;
            string value = TextInputState.TruncateUtf16(answer, state.MaxLength);
            if (value == before.Text || (answer.Length != 0 && value.Length == 0)) return;
            var edit = new TextInputEditEventArgs(TextInputEdit.ReplaceRange(0, before.Text.Length,
                value, value.Length, value.Length));
            TextEdit?.Invoke(this, edit);
            if (session == generation) state = edit.AcceptedState;
        }
    }
}
