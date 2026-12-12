using System;
using WindEngine.UI.Core;
using WindEngine.UI.Input;

namespace WindEngine.UI.Overlays
{
    public interface IUiDialog : IDisposable
    {
        string DialogId { get; }

        bool IsModal { get; }

        UiRoot UiRoot { get; }

        UiNode RootNode { get; }

        UiInputRouter InputRouter { get; }

        void FocusDefault();
        void MarkDirty();
    }
}
