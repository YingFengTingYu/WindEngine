using UIKit;
using WindEngine.Input;

namespace WindEngine.Platforms;

internal static class AppleKeyboardOptions
{
    internal static bool Apply(UITextView view, TextInputState state)
    {
        var options = state.Options;
        var keyboard = options.KeyboardType switch
        {
            TextKeyboardType.Number => UIKeyboardType.NumberPad,
            TextKeyboardType.Decimal => UIKeyboardType.DecimalPad,
            TextKeyboardType.Phone => UIKeyboardType.PhonePad,
            TextKeyboardType.Email => UIKeyboardType.EmailAddress,
            TextKeyboardType.Url => UIKeyboardType.Url,
            _ => UIKeyboardType.Default
        };
        var action = options.ReturnKeyType switch
        {
            TextReturnKeyType.Search => UIReturnKeyType.Search,
            TextReturnKeyType.Send => UIReturnKeyType.Send,
            TextReturnKeyType.Go => UIReturnKeyType.Go,
            TextReturnKeyType.Next => UIReturnKeyType.Next,
            TextReturnKeyType.Done => UIReturnKeyType.Done,
            TextReturnKeyType.Return => UIReturnKeyType.Default,
            _ => state.Multiline && !options.SubmitOnEnter ? UIReturnKeyType.Default : UIReturnKeyType.Done
        };
        var capitalization = state.IsSecure || options.AutoCapitalize == false
            ? UITextAutocapitalizationType.None : UITextAutocapitalizationType.Sentences;
        var correction = state.IsSecure || options.AutoCorrect == false || options.Suggestions == false
            ? UITextAutocorrectionType.No : options.AutoCorrect == true ? UITextAutocorrectionType.Yes : UITextAutocorrectionType.Default;
        var spelling = state.IsSecure || options.Suggestions == false
            ? UITextSpellCheckingType.No : options.Suggestions == true ? UITextSpellCheckingType.Yes : UITextSpellCheckingType.Default;
        if (view.KeyboardType == keyboard && view.ReturnKeyType == action &&
            view.AutocapitalizationType == capitalization && view.AutocorrectionType == correction &&
            view.SpellCheckingType == spelling) return false;
        view.KeyboardType = keyboard;
        view.ReturnKeyType = action;
        view.AutocapitalizationType = capitalization;
        view.AutocorrectionType = correction;
        view.SpellCheckingType = spelling;
        return true;
    }
}
