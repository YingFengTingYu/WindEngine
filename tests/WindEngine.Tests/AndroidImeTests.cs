using WindEngine;
using WindEngine.Platforms.Android;

internal sealed class AndroidImeTests : IAndroidImeSink
{
    private readonly AndroidImeBatch batch;
    private readonly List<string> events = [];

    private AndroidImeTests() => batch = new AndroidImeBatch(this, "", 0, 0);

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
        batch.SetComposition("ni", 2, 0);
        batch.UpdateSelection(4, 4, 2, 4);
        test.Expect();
        batch.End();
        test.Expect("commit 替换 2 2", "compose ni 2 0", "selection 4 4 2 4");

        // Closing a preedit must reconcile the authoritative game field even
        // when the committed text and selection return to their previous values.
        batch.SetCommitted("替换", 2, 2);
        batch.UpdateSelection(2, 2, -1, -1);
        test.Expect("compose  0 0", "commit 替换 2 2", "selection 2 2 -1 -1");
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
    public void Compose(string text, int start, int length) => events.Add($"compose {text} {start} {length}");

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
