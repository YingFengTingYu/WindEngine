using WindEngine.Input;
using WindEngine.UI.Controls;
using WindEngine.UI.Core;

namespace WindEngine.UI.TextEditing;

// Each root remembers its focus, but only the active editor owns the host keyboard.
internal sealed class UiTextInputSession(UiServices services)
{
    private UiTextInputNode owner;
    private ITextInputHandler handler;
    private TextInputState last;
    private int revision;

    internal ITextInputHandler HandlerFor(UiTextInputNode node) => owner == node ? handler : null;

    internal void Select(UiTextInputNode node)
    {
        if (owner == node) return;
        int request = ++revision;
        var previous = owner;
        var keyboard = handler;
        owner = null;
        handler = null;
        last = null;
        previous?.EndTextSession();
        keyboard?.StopTextInput();
        if (request != revision || node == null || !node.IsFocused || node.Services != services) return;

        owner = node;
        node.Session = this;
        if (node.IsReadOnly) return;
        services.BeginTextInputCapture();
        if (request != revision || services.TextInput is not { } input) return;
        var state = node.GetTextInputState();
        if (request != revision) return;
        handler = input;
        input.StartTextInput(last = state);
    }

    internal void Refresh(UiTextInputNode node)
    {
        if (owner != node) return;
        int request = revision;
        Select(null);
        if (revision == request + 1) Select(node);
    }

    internal void Release(UiTextInputNode node)
    {
        if (owner == node) Select(null);
    }

    internal void Reopen(UiTextInputNode node)
    {
        if (HandlerFor(node) is { Enabled: false } input)
            input.StartTextInput(last = node.GetTextInputState());
    }

    internal void Sync(UiTextInputNode node)
    {
        if (HandlerFor(node) is not { Enabled: true } input) return;
        var state = node.GetTextInputState();
        if (owner != node) return;
        if (last is { } prior && prior.CaretRectangle == state.CaretRectangle && prior.ControlRectangle == state.ControlRectangle &&
            prior.SelectionAnchor == state.SelectionAnchor && prior.SelectionCaret == state.SelectionCaret && prior.Multiline == state.Multiline &&
            prior.Options == state.Options && prior.MaxLength == state.MaxLength && prior.IsSecure == state.IsSecure &&
            prior.IsComposing == state.IsComposing && prior.Text == state.Text) return;
        last = state;
        input.UpdateTextInputState(state);
    }
}
