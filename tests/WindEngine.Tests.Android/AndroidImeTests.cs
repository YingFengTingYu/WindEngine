using WindEngine.Platforms.Android.Input;
using WindEngine.Input;
using WindEngine.Platforms.Android;
using Android.Text;

internal sealed class AndroidImeTests : IAndroidImeSink
{
    private readonly AndroidImeBatch batch;
    private readonly List<string> events = [];

    private AndroidImeTests() => batch = new AndroidImeBatch(this, "", 0, 0);

    public static void KeyboardOptions()
    {
        static InputTypes Flags(TextKeyboardType keyboard, bool secure = false) =>
            EngineSurfaceView.GetInputType(new TextInputState("", 0, 0, 100, default, default)
            {
                IsSecure = secure, Options = new(KeyboardType: keyboard, AutoCorrect: true, Suggestions: true)
            });
        if (Flags(TextKeyboardType.Email, secure: true) !=
            (InputTypes.ClassText | InputTypes.TextVariationPassword | InputTypes.TextFlagNoSuggestions))
            throw new Exception("Password state must override language and email hints.");
        if (Flags(TextKeyboardType.Number, secure: true) != (InputTypes.ClassNumber | InputTypes.NumberVariationPassword))
            throw new Exception("PIN keyboard lost the password variation.");
        if (!Flags(TextKeyboardType.Decimal).HasFlag(InputTypes.NumberFlagDecimal) ||
            !Flags(TextKeyboardType.Email).HasFlag(InputTypes.TextVariationEmailAddress))
            throw new Exception("Keyboard type not mapped.");
    }

    public static void QueuedMultilinePastes()
    {
        foreach (string separator in new[] { "\n", "\r", "\r\n" })
        {
            var test = new AndroidImeTests();
            string native = "甲";
            test.batch.Begin();
            foreach (var clip in new[] { "🔑" + separator + "下一条", "乙" })
            {
                // Cursor positions are UTF-16 offsets in the filtered Editable.
                native += clip[..TextInputState.GetSingleLineLength(clip)];
                test.batch.SetCommitted(native, native.Length, native.Length);
                test.batch.UpdateSelection(native.Length, native.Length, -1, -1);
            }
            test.batch.End();
            test.Expect("commit 甲🔑乙 4 4", "selection 4 4 -1 -1");
        }
    }

    public static void RepeatedPaste()
    {
        var test = new AndroidImeTests();
        AndroidImeBatch batch = test.batch;
        batch.SetCommitted("账号", 2, 2);
        batch.UpdateSelection(2, 2, -1, -1);
        batch.SetCommitted("账号账号", 4, 4);
        batch.UpdateSelection(4, 4, -1, -1);
        for (int i = 0; i < 1000; i++)
        {
            batch.SetCommitted("账号账号", 4, 4);
            batch.UpdateSelection(4, 4, -1, -1);
        }
        test.Expect("commit 账号 2 2", "selection 2 2 -1 -1", "commit 账号账号 4 4", "selection 4 4 -1 -1");

        batch.Begin();
        batch.Begin();
        batch.SetCommitted("替换", 2, 2);
        batch.UpdateSelection(2, 2, -1, -1);
        batch.End();
        batch.SetComposition("替换ni", 2, 4, 2, 0);
        batch.UpdateSelection(4, 4, 2, 4);
        test.Expect();
        batch.End();
        test.Expect("commit 替换 2 2", "compose ni 2 0 2:2", "selection 4 4 2 4");

        // Closing a preedit must reconcile the authoritative game field even
        // when the committed text and selection return to their previous values.
        batch.SetCommitted("替换", 2, 2);
        batch.UpdateSelection(2, 2, -1, -1);
        test.Expect("compose  0 0 -", "commit 替换 2 2", "selection 2 2 -1 -1");
    }

    public static void ReopenCommittedWord()
    {
        var test = new AndroidImeTests();
        AndroidImeBatch batch = test.batch;
        batch.SetCommitted("hello bye", 6, 6);
        batch.UpdateSelection(6, 6, -1, -1);
        test.events.Clear();

        batch.SetComposition("hello bye", 0, 5, 5, 0);
        batch.UpdateSelection(6, 6, 0, 5);
        test.Expect("compose hello 5 0 0:5", "selection 6 6 0 5");

        batch.SetComposition("hi bye", 0, 2, 2, 0);
        batch.UpdateSelection(2, 2, 0, 2);
        test.Expect("compose hi 2 0 0:5", "selection 2 2 0 2");

        batch.SetComposition("hello bye", 6, 9, 3, 0);
        batch.UpdateSelection(9, 9, 6, 9);
        test.Expect("compose bye 3 0 6:9", "selection 9 9 6 9");

        batch.Begin();
        batch.SetCommitted("hello goodbye", 13, 13);
        batch.SetComposition("hello goodbye!", 13, 14, 1, 0);
        batch.UpdateSelection(14, 14, 13, 14);
        batch.End();
        test.Expect("compose  0 0 -", "commit hello goodbye 13 13", "compose ! 1 0 13:13", "selection 14 14 13 14");

        batch.SetCommitted("hello goodbye", 13, 13);
        batch.UpdateSelection(13, 13, -1, -1);
        test.Expect("compose  0 0 -", "commit hello goodbye 13 13", "selection 13 13 -1 -1");
    }

    public static void ComposingEnterLetsImeFinishItsOwnWord()
    {
        var test = new AndroidImeTests();
        AndroidImeBatch batch = test.batch;
        AndroidImeEnter key = default;

        batch.SetComposition("she", 0, 3, 3, 0);
        batch.UpdateSelection(3, 3, 0, 3);
        test.Expect("compose she 3 0 0:0", "selection 3 3 0 3");

        // The Xiaomi/Sogou trace has an Enter key pair without an IME finish.
        // Composing Enter must not submit the field or queue a commit.
        if (!key.Down(false, true) || !key.Down(true, true) || !key.Up())
            throw new Exception("Composing Enter must consume the complete key pair.");
        test.Expect();

        // Its next character extends the original Editable span, not an insertion
        // after a word already committed by the host.
        batch.SetComposition("shex", 0, 4, 4, 0);
        batch.UpdateSelection(4, 4, 0, 4);
        test.Expect("compose shex 4 0 0:0", "selection 4 4 0 4");

        // The IME finally commits and reopens its own word for suggestions.
        batch.Begin();
        batch.SetCommitted("shex", 4, 4);
        batch.SetComposition("shex", 0, 4, 4, 0);
        batch.UpdateSelection(4, 4, 0, 4);
        batch.End();
        test.Expect("compose  0 0 -", "commit shex 4 4", "compose shex 4 0 0:4");

        // Consumption survives an IME finish between Down and Up, but
        // a fresh non-composing Enter is forwarded (including its Up).
        if (!key.Down(false, true) || !key.Down(true, false) || !key.Up())
            throw new Exception("The IME owns repeats and Up even if preedit finishes.");
        if (key.Down(false, false) || key.Down(true, true) || key.Up())
            throw new Exception("A non-composing Enter pair must remain a normal key event.");
    }

    private void Expect(params string[] expected)
    {
        if (!events.SequenceEqual(expected))
        {
            throw new Exception($"Unexpected IME events: {string.Join(", ", events)}");
        }
        events.Clear();
    }

    public void Commit(string text, int anchor, int caret) => events.Add($"commit {text} {anchor} {caret}");
    public void Compose(string text, int start, int length, (int Start, int End)? range)
    {
        string replacement = range is { } r ? $"{r.Start}:{r.End}" : "-";
        events.Add($"compose {text} {start} {length} {replacement}");
    }

    public void ReportSelection(int anchor, int caret, int start, int end)
    {
        events.Add($"selection {anchor} {caret} {start} {end}");
        if (events.Count > 16)
        {
            throw new Exception("Selection reporting re-entered the input connection repeatedly.");
        }
        batch.UpdateSelection(anchor, caret, start, end);
    }
}
