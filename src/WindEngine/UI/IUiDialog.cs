using System;

namespace WindEngine.UI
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
