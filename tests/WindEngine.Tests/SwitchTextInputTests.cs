using WindEngine.Platforms.Switch.Homebrew.Input;
using WindEngine.Input;
using WindEngine;
using WindEngine.Platforms.Switch.Homebrew;

internal static class SwitchTextInputTests
{
    internal static void ReopenShortText()
    {
        var opens = new List<(string Text, int Limit, bool Multiline, bool Secure)>();
        var results = new Queue<string>([null, "旧名", "新名😀"]);
        var input = new SwitchTextInputHandler((text, limit, multiline, secure) =>
        {
            opens.Add((text, limit, multiline, secure));
            return results.Dequeue();
        }) { ShouldOpenOnFocus = () => false };
        var edits = new List<TextInputEdit>();
        var activity = new List<bool>();
        input.TextEdit += (_, args) =>
        {
            edits.Add(args.Edit);
            args.AcceptedState = State(args.Edit.Text, 16, secure: true);
        };
        input.StartTextInput(State("旧名", 16, secure: true));
        var keyboard = (ISoftwareKeyboardHandler)input;
        Check(keyboard.RequestOnTouchRelease && !input.Pump(false), "Touch focus waits for a completed tap.");
        keyboard.RequestSoftwareKeyboard(fromTouch: true);
        Check(input.Pump(false, activity.Add) && edits.Count == 0, "Cancel preserves text and selection.");
        Check(!input.Pump(false), "The completed tap is consumed once.");
        Check(input.Pump(true) && edits.Count == 0, "Confirming the original text preserves selection and undo.");
        keyboard.RequestSoftwareKeyboard(fromTouch: true);
        Check(input.Pump(false) && edits.Count == 1 &&
            edits[0].ReplacementStart == 0 && edits[0].ReplacementEnd == 2 &&
            edits[0].Text == "新名😀" && edits[0].SelectionCaret == 4, "Confirm a short Unicode value as one edit.");
        Check(opens.Count == 3 && opens.All(open => open == ("旧名", 16, false, true)),
            "Each reopen prefills the original value and preserves the secure input options.");
        Check(activity.SequenceEqual(new[] { false, true }), "Suspend and resume the game around the full-screen keyboard.");
    }

    internal static void ProtectCommittedText()
    {
        SwitchTextInputHandler input = null;
        int opens = 0;
        input = new SwitchTextInputHandler((_, limit, _, _) =>
        {
            opens++;
            Check(limit == 249, "Match the libnx prefill buffer even for an unbounded field.");
            input.StartTextInput(State("另一个字段"));
            return "过期结果";
        });
        input.TextEdit += (_, _) => throw new InvalidOperationException("A stale result must not reach the new field.");
        input.StartTextInput(State(new string('名', 250)));
        Check(!input.Pump(false) && opens == 0, "A field that cannot fit in the prefill buffer keeps its original value.");
        input.StartTextInput(State("原名", 0));
        Check(!input.Pump(false) && opens == 0, "A zero-capacity field does not open the editor.");
        input.StartTextInput(State("原名"));
        Check(input.Pump(false) && opens == 1, "Discard the result when the focused field changes during the applet.");
    }

    internal static void IgnoreAppletClosingButtons()
    {
        var source = new SwitchInputSource((_, _) => { }, TimeProvider.System);
        var snapshot = new SwitchNative.InputSnapshot { Connected = 1, Buttons = 1UL << 10 };
        source.Update(snapshot, active: true);
        Check(PlusPressed(), "A fresh + press can open the applet.");
        source.SuppressUntilReleased();
        source.Update(snapshot, active: true);
        Check(source.IsInputSuppressed && !PlusPressed(), "A held + from the applet cannot reopen it.");
        snapshot.Buttons = 0;
        source.Update(snapshot, active: true);
        Check(!source.IsInputSuppressed && !PlusPressed(), "Releasing the applet buttons restores input.");
        snapshot.Buttons = 1UL << 10;
        source.Update(snapshot, active: true);
        Check(PlusPressed(), "The next + press is available again.");

        bool PlusPressed() => (source.GetGamePads()[0].Buttons & InputGamePadButtons.Start) != 0;
    }

    private static TextInputState State(string text, int limit = int.MaxValue, bool secure = false) =>
        new(text, 0, Math.Min(1, text.Length), limit, default, default) { IsSecure = secure };

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
