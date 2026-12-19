namespace WindEngine.Platforms.iOS.Legacy;

internal static unsafe partial class ManagedHost
{
    static int keyboardHeight;
    static bool changing;
    static void RegisterViews()
    {
        Register("WindGameView", "UIView", [],
            ("canBecomeFirstResponder", (nint)(delegate* unmanaged<nint, nint, byte>)&Yes, BoolEncoding + "@:"),
            PairMethod("touchesBegan:withEvent:", &Touches), PairMethod("touchesMoved:withEvent:", &Touches),
            PairMethod("touchesEnded:withEvent:", &Touches), PairMethod("touchesCancelled:withEvent:", &Touches));
        Register("WindGameController", "UIViewController", [],
            ("prefersStatusBarHidden", (nint)(delegate* unmanaged<nint, nint, byte>)&Yes, BoolEncoding + "@:"),
            ("shouldAutorotate", (nint)(delegate* unmanaged<nint, nint, byte>)&Yes, BoolEncoding + "@:"),
            ("supportedInterfaceOrientations", (nint)(delegate* unmanaged<nint, nint, nuint>)&Landscape, IntPtr.Size == 8 ? "Q@:" : "I@:"));
        Register("WindEditor", "UITextView", [],
            ("pointInside:withEvent:", (nint)(delegate* unmanaged<nint, nint, CGPoint, nint, byte>)&PassThrough,
                BoolEncoding + "@:" + (IntPtr.Size == 8 ? "{CGPoint=dd}" : "{CGPoint=ff}") + "@"),
            ("caretRectForPosition:", (nint)(delegate* unmanaged<nint, nint, nint, CGRect>)&Caret, RectEncoding + "@:@"),
            ("firstRectForRange:", (nint)(delegate* unmanaged<nint, nint, nint, CGRect>)&Caret, RectEncoding + "@:@"));
    }
    [UnmanagedCallersOnly] static byte Yes(nint self, nint cmd) => 1;
    [UnmanagedCallersOnly] static nuint Landscape(nint self, nint cmd) => 24;
    [UnmanagedCallersOnly] static byte PassThrough(nint self, nint cmd, CGPoint point, nint ev) => 0;
    [UnmanagedCallersOnly]
    static CGRect Caret(nint self, nint cmd, nint pos)
    {
        try { return UIView.Bounds(self); } catch (Exception e) { Failure(e); return default; }
    }
    static (double X, double Y) Scale()
    {
        var rect = UIView.Bounds(View);
        int w = (int)GLKView.DrawableWidth(gl), h = (int)GLKView.DrawableHeight(gl);
        double scale = UIView.ContentScaleFactor(View);
        return (w > 0 && rect.Width > 0 ? w / (double)rect.Width : scale, h > 0 && rect.Height > 0 ? h / (double)rect.Height : scale);
    }
    [UnmanagedCallersOnly]
    static void Touches(nint self, nint cmd, nint touches, nint ev)
    {
        try
        {
            int phase = cmd == Selector("touchesBegan:withEvent:") ? 0 : cmd == Selector("touchesMoved:withEvent:") ? 1 :
                cmd == Selector("touchesEnded:withEvent:") ? 2 : 3;
            var scale = Scale();
            nint list = NSSet.AllObjects(touches);
            for (nuint i = 0, n = NSArray.Count(list); i < n; i++)
            {
                nint touch = NSArray.ObjectAtIndex(list, i);
                CGPoint p = UITouch.LocationInView(touch, self);
                host?.Touch(phase, (nuint)touch, (float)(p.X * scale.X), (float)(p.Y * scale.Y));
            }
        }
        catch (Exception e) { Failure(e); }
    }
    [DllImport("__Internal")] static extern CGRect CGRectIntersection(CGRect a, CGRect b);
    [DllImport("__Internal")] static extern byte CGRectIsEmpty(CGRect r);
    [UnmanagedCallersOnly]
    static void KeyboardChanged(nint self, nint cmd, nint note)
    {
        try
        {
            var screen = NSValue.CGRectValue(NSDictionary.ObjectForKey(NSNotification.UserInfo(note), Field("UIKeyboardFrameEndUserInfoKey")));
            var local = UIView.ConvertRect(View, UIWindow.ConvertRect(window, screen, 0), window);
            var bounds = UIView.Bounds(View);
            var r = CGRectIntersection(bounds, local);
            keyboardHeight = CGRectIsEmpty(r) == 0 && r.Y + r.Height >= bounds.Y + bounds.Height
                ? (int)Math.Round((double)(r.Height * UIView.ContentScaleFactor(View)), MidpointRounding.AwayFromZero) : 0;
        }
        catch (Exception e) { Failure(e); }
    }
    internal static int KeyboardHeight() => keyboardHeight;
    static void Changed(nint view)
    {
        if (changing) return;
        var range = UITextView.SelectedRange(view);
        var mark = UITextInput.MarkedTextRange(view);
        int start = mark == 0 ? -1 : (int)UITextInput.OffsetFromPosition(view, UITextInput.BeginningOfDocument(view), UITextRange.Start(mark));
        int length = mark == 0 ? 0 : (int)UITextInput.OffsetFromPosition(view, UITextRange.Start(mark), UITextRange.End(mark));
        host?.Text(UITextView.Text(view), (int)range.Location, (int)range.Length, start, length);
    }
    [UnmanagedCallersOnly]
    static void TextChanged(nint self, nint cmd, nint view)
    {
        try { Changed(view); } catch (Exception e) { Failure(e); }
    }
    [UnmanagedCallersOnly]
    static byte ShouldChange(nint self, nint cmd, nint view, NSRange range, nint text)
    {
        try
        {
            if (changing) return 1;
            nint mark = UITextInput.MarkedTextRange(view);
            int result = host?.ShouldChangeText(UITextView.Text(view), (int)range.Location, (int)range.Length, text,
                mark != 0 && UITextRange.IsEmpty(mark) == 0 ? 1 : 0) ?? 0;
            if (result == 2) { UITextInput.UnmarkText(view); Changed(view); }
            return (byte)(result == 1 ? 1 : 0);
        }
        catch (Exception e) { Failure(e); return 0; }
    }
    internal static void SetText(string text, int start, int length, int multiline, int secure, int cancel, int x, int y, int width, int height)
    {
        if (editor == 0) return;
        var (sx, sy) = Scale();
        changing = true;
        try
        {
            var frame = new CGRect(x / sx, y / sy, Math.Max(1, width / sx), Math.Max(1, height / sy));
            if (!UIView.Frame(editor).Equals(frame)) UIView.SetFrame(editor, frame);
            nint mark = UITextInput.MarkedTextRange(editor);
            bool marked = mark != 0 && UITextRange.IsEmpty(mark) == 0;
            if (marked && cancel == 0) return;
            int key = multiline != 0 ? 0 : 9;
            bool keyChanged = UITextInputTraits.ReturnKeyType(editor) != key;
            bool privacyChanged = UITextInputTraits.IsSecureTextEntry(editor) != secure;
            if (marked) UITextInput.UnmarkText(editor);
            if (keyChanged) UITextInputTraits.SetReturnKeyType(editor, key);
            if (privacyChanged) UITextInputTraits.SetSecureTextEntry(editor, (byte)secure);
            if (marked || privacyChanged || ObjC.Text(UITextView.Text(editor)) != text)
                UITextView.SetText(editor, ObjC.String(text));
            var selection = UITextView.SelectedRange(editor);
            if (selection.Location != (nuint)start || selection.Length != (nuint)length)
                UITextView.SetSelectedRange(editor, new((nuint)start, (nuint)length));
            if ((keyChanged || privacyChanged) && UIResponder.IsFirstResponder(editor) != 0) UIResponder.ReloadInputViews(editor);
        }
        finally { changing = false; }
    }
    internal static void SetTextFocus(int enabled)
    {
        bool focused = UIResponder.IsFirstResponder(editor) != 0;
        if (enabled != 0 && !focused) UIResponder.BecomeFirstResponder(editor);
        if (enabled == 0 && focused) { UIResponder.ResignFirstResponder(editor); UIResponder.BecomeFirstResponder(View); }
    }
}
