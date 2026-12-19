using CoreGraphics;
using Foundation;
using UIKit;
using WindEngine.Input;

namespace WindEngine.Platforms.visionOS.Input;

[Register("WindTextEditor")]
public sealed class TextEditor : UITextViewDelegate
{
    private readonly WindView view;
    private readonly VisionOSHost host;
    private readonly UITextView text;
    private bool applying;

    internal TextEditor(VisionOSHost host, WindView view)
    {
        this.host = host;
        this.view = view;
        text = new UITextView { Alpha = 0.01f, Delegate = this, AccessibilityElementsHidden = true };
        view.AddSubview(text);
    }

    internal void Focus(bool enabled)
    {
        if (enabled && !text.IsFirstResponder) text.BecomeFirstResponder();
        else if (!enabled && text.IsFirstResponder)
        {
            text.ResignFirstResponder();
            view.BecomeFirstResponder();
        }
    }

    internal void Apply(TextInputState state, bool cancelMarkedText)
    {
        var caret = state.CaretRectangle;
        var bounds = view.Bounds;
        var drawable = view.DrawableSize;
        double sx = bounds.Width > 0 && drawable.Width > 0 ? (double)(drawable.Width / bounds.Width) : (double)view.ContentScaleFactor;
        double sy = bounds.Height > 0 && drawable.Height > 0 ? (double)(drawable.Height / bounds.Height) : (double)view.ContentScaleFactor;
        applying = true;
        try
        {
            var frame = new CGRect(caret.X / sx, caret.Y / sy, Math.Max(1, caret.Width / sx), Math.Max(1, caret.Height / sy));
            if (!text.Frame.Equals(frame)) text.Frame = frame;
            bool marked = text.MarkedTextRange is { IsEmpty: false };
            if (marked && !cancelMarkedText) return;
            if (marked) text.UnmarkText();
            var key = state.Multiline ? UIReturnKeyType.Default : UIReturnKeyType.Done;
            bool secureChanged = text.SecureTextEntry != state.IsSecure;
            bool keyChanged = text.ReturnKeyType != key;
            if (keyChanged) text.ReturnKeyType = key;
            if (secureChanged) text.SecureTextEntry = state.IsSecure;
            if (marked || secureChanged || text.Text != state.Text) text.Text = state.Text;

            var start = text.BeginningOfDocument;
            if (text.SelectedTextRange is not { } range ||
                text.GetOffsetFromPosition(start, range.Start) != state.SelectionStart ||
                text.GetOffsetFromPosition(start, range.End) != state.SelectionEnd)
            {
                text.SelectedTextRange = text.GetTextRange(text.GetPosition(start, state.SelectionStart),
                    text.GetPosition(start, state.SelectionEnd));
            }
            if ((keyChanged || secureChanged) && text.IsFirstResponder) text.ReloadInputViews();
        }
        finally { applying = false; }
    }

    public override void SelectionChanged(UITextView sender) => Changed(sender);

    public override void Changed(UITextView sender)
    {
        if (applying || text.SelectedTextRange is not { } selected) return;
        try
        {
            int Offset(UITextPosition start, UITextPosition end) => (int)text.GetOffsetFromPosition(start, end);
            var marked = text.MarkedTextRange;
            host.Editor.Changed(text.Text ?? "", Offset(text.BeginningOfDocument, selected.Start), Offset(selected.Start, selected.End),
                marked == null ? -1 : Offset(text.BeginningOfDocument, marked.Start), marked == null ? 0 : Offset(marked.Start, marked.End));
        }
        catch (Exception error) { host.Fail(error); }
    }

    // UIKit passes the union to the singular callback on older versions.
    public override bool ShouldChangeText(UITextView sender, NSRange range, string replacement)
    {
        if (applying) return true;
        try
        {
            int result = host.Editor.ShouldChange(text.Text ?? "", (int)range.Location, (int)range.Length, replacement,
                text.MarkedTextRange is { IsEmpty: false });
            if (result == 2)
            {
                text.UnmarkText();
                Changed(sender);
            }
            return result == 1;
        }
        catch (Exception error) { host.Fail(error); return false; }
    }

    public override bool ShouldChangeText(UITextView sender, NSValue[] ranges, string replacement)
    {
        if (ranges.Length == 0) return true;
        int start = int.MaxValue, end = 0;
        foreach (var value in ranges)
        {
            var range = value.RangeValue;
            start = Math.Min(start, (int)range.Location);
            end = Math.Max(end, (int)(range.Location + range.Length));
        }
        return ShouldChangeText(sender, new NSRange(start, end - start), replacement);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && text != null && (nint)text.Handle != 0)
        {
            text.Delegate = null;
            text.RemoveFromSuperview();
            text.Dispose();
        }
        base.Dispose(disposing);
    }
}
