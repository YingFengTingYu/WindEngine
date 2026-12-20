using System;
using WindEngine.UI.Core;
using WindEngine.UI.Input;

namespace WindEngine.UI.Containers
{
    public class UiFocusScopeNode : UiNineSlicePanelNode
    {
        public UiFocusScopeNode()
        {
            Navigation.IsFocusScope = true;
        }

        public bool TrapFocus { get => Navigation.TrapFocus; set => Navigation.TrapFocus = value; }
        public UiNode? DefaultFocus { get => Navigation.DefaultFocus; set => Navigation.DefaultFocus = value; }
        public Action<UiActionContext>? BackRequested { get; set; }
        public Action<UiActionContext>? CancelRequested { get; set; }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            if (command == UiCommand.Back && BackRequested != null)
            {
                BackRequested(new UiActionContext(inputRouter, this));
                return true;
            }

            if (command == UiCommand.Cancel && CancelRequested != null)
            {
                CancelRequested(new UiActionContext(inputRouter, this));
                return true;
            }

            return base.OnCommand(inputRouter, command);
        }
    }
}
