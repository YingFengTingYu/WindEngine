#if VISIONOS
using Foundation;
using UIKit;
using WindEngine.App;
using WindEngine.Graphics.Drawing;
using WindEngine.Input;

// Exercise SDK -> UIKit -> registered platform delegate -> game, including a
// surrogate pair and marked text. This does not select a system IME or touch the clipboard.
internal sealed class VisionEditorProbe(AppHostServices services) : Application(services)
{
    private readonly ITextInputEditHandler input = (ITextInputEditHandler)services.TextInput;
    private string value = "A😀B";
    private int step;
    private int edits;
    private UITextView editor;

    private void Accept(object sender, TextInputEditEventArgs args)
    {
        var edit = args.Edit;
        if (edit.Kind == TextInputEditKind.ReplaceRange)
        {
            value = value[..edit.ReplacementStart] + edit.Text + value[edit.ReplacementEnd..];
            edits++;
        }
        args.AcceptedState = new(value, edit.SelectionAnchor, edit.SelectionCaret, 100, default, default);
    }

    protected override void OnUpdate(TimeSpan elapsed)
    {
        switch (step++)
        {
            case 0:
                input.TextEdit += Accept;
                input.StartTextInput(new(value, 1, 3, 100, default, default));
                editor = UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>()
                    .Select(scene => scene.KeyWindow?.RootViewController?.View).OfType<MetalKit.MTKView>()
                    .Single().Subviews.OfType<UITextView>().Single();
                if (!editor.AccessibilityElementsHidden || editor.Text != value || editor.SelectedTextRange is not { } selection ||
                    editor.GetOffsetFromPosition(selection.Start, selection.End) != 2)
                    throw new Exception("Incorrect UTF-16 selection or accessibility visibility.");
                GC.Collect();
                break;
            case 1:
                editor.InsertText("中");
                break;
            case 2:
                if (edits == 0 || value != "A中B") throw new Exception($"Unexpected UIKit edit {value} ({edits}).");
                editor.SetMarkedText("wen", new NSRange(3, 0));
                if (editor.MarkedTextRange is not { IsEmpty: false }) throw new Exception("Missing marked text.");
                editor.InsertText("文");
                break;
            case 3:
                if (value != "A中文B" || editor.MarkedTextRange != null)
                    throw new Exception($"Unexpected composition commit {value}.");
                input.UpdateTextInputState(new(value, 3, 3, 100, default, default) { IsSecure = true });
                if (!editor.SecureTextEntry) throw new Exception("Missing secure input.");
                input.StopTextInput();
                input.TextEdit -= Accept;
                if (input.Enabled || editor.IsFirstResponder) throw new Exception("Editor still focused.");
                Console.WriteLine("visionOS UIKit edits, composition and focus: PASS");
                RequestExit();
                break;
        }
    }

    protected override void OnDraw(DrawingContext graphics, double interpolation) { }
}
#endif
