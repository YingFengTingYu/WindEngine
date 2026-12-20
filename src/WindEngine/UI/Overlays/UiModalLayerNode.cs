using WindEngine.Graphics.Drawing;
using System;
using System.Collections.Generic;
using WindEngine.UI.Containers;
using WindEngine.UI.Core;
using WindEngine.UI.Geometry;
using WindEngine.UI.Input;
using WindEngine.UI.Layout;

namespace WindEngine.UI.Overlays
{
    public class UiModalLayerNode : UiPanelNode
    {
        private readonly List<ModalEntry> modalStack = [];
        private bool dismissOnBack = true;
        private bool dismissOnCancel = true;
        private bool dismissOnOutsidePointer;
        private bool drawScrim = true;
        private Color scrimColor = new(0, 0, 0, 130);
        public UiModalLayerNode()
        {
            Layout = UiLayoutSpec.Fill();
            HitTestMode = UiHitTestMode.ChildrenOnly;
            HitTestVisible = false;
        }

        public bool HasModal => this.modalStack.Count > 0;
        public UiNode? TopModal => HasModal ? this.modalStack[^1].Modal : null;

        public event Action<UiModalLayerNode, UiNode>? ModalPopped;
        public bool DismissOnBack { get => this.dismissOnBack; set => this.dismissOnBack = value; }
        public bool DismissOnCancel { get => this.dismissOnCancel; set => this.dismissOnCancel = value; }
        public bool DismissOnOutsidePointer { get => this.dismissOnOutsidePointer; set => this.dismissOnOutsidePointer = value; }

        public bool DrawScrim
        {
            get => this.drawScrim;
            set
            {
                if (this.drawScrim == value)
                {
                    return;
                }

                this.drawScrim = value;
                InvalidateVisual();
            }
        }

        public Color ScrimColor
        {
            get => this.scrimColor;
            set
            {
                if (this.scrimColor == value)
                {
                    return;
                }

                this.scrimColor = value;
                InvalidateVisual();
            }
        }

        public void PushModal(UiInputRouter? inputRouter, UiNode modal)
        {
            if (modal == null)
            {
                throw new ArgumentNullException(nameof(modal));
            }

            if (this.modalStack.Exists(entry => entry.Modal == modal))
            {
                return;
            }

            UiNode previousFocus = inputRouter?.FocusedNode;
            AddChild(modal);
            modal.Visible = true;
            this.modalStack.Add(new ModalEntry(modal, previousFocus));
            UpdateHitTestState();
            FocusModal(inputRouter, modal);
        }

        public bool PopTopModal(UiInputRouter? inputRouter)
        {
            if (!HasModal)
            {
                return false;
            }

            ModalEntry entry = this.modalStack[^1];
            this.modalStack.RemoveAt(this.modalStack.Count - 1);
            RemoveChild(entry.Modal);
            UpdateHitTestState();
            ModalPopped?.Invoke(this, entry.Modal);
            RestoreFocus(inputRouter, entry.PreviousFocus);
            return true;
        }

        public bool PopModal(UiInputRouter? inputRouter, UiNode modal)
        {
            int index = this.modalStack.FindIndex(entry => entry.Modal == modal);
            if (index < 0)
            {
                return false;
            }

            if (index == this.modalStack.Count - 1)
            {
                return PopTopModal(inputRouter);
            }

            ModalEntry entry = this.modalStack[index];
            this.modalStack.RemoveAt(index);
            RemoveChild(entry.Modal);
            UpdateHitTestState();
            ModalPopped?.Invoke(this, entry.Modal);
            return true;
        }

        protected internal override bool OnPointerEvent(UiInputRouter inputRouter, UiPointerEvent e)
        {
            if (!HasModal)
            {
                return false;
            }

            if (e.Phase == UiPointerPhase.Down && DismissOnOutsidePointer && !IsInsideTopModal(e.Position))
            {
                PopTopModal(inputRouter);
            }

            return true;
        }

        protected internal override bool OnCommand(UiInputRouter inputRouter, UiCommand command)
        {
            if (!HasModal)
            {
                return false;
            }

            if (command == UiCommand.Back && DismissOnBack)
            {
                return PopTopModal(inputRouter);
            }

            if (command == UiCommand.Cancel && DismissOnCancel)
            {
                return PopTopModal(inputRouter);
            }

            return base.OnCommand(inputRouter, command);
        }

        protected override void DrawSelf(DrawingContext g)
        {
            if (!HasModal || !DrawScrim || ScrimColor.Alpha <= 0)
            {
                return;
            }

            g.Color = ScrimColor;
            g.FillRect(GetAbsoluteBounds().ToRect());
        }

        private void FocusModal(UiInputRouter inputRouter, UiNode modal)
        {
            if (inputRouter == null)
            {
                return;
            }

            if (!inputRouter.FocusDefault(modal))
            {
                inputRouter.SetFocus(null);
            }
        }

        private void RestoreFocus(UiInputRouter inputRouter, UiNode previousFocus)
        {
            if (inputRouter == null)
            {
                return;
            }

            UiNode nextModal = TopModal;
            if (nextModal != null)
            {
                if (previousFocus != null && nextModal.ContainsNode(previousFocus) && inputRouter.CanFocus(previousFocus))
                {
                    inputRouter.SetFocus(previousFocus);
                    return;
                }

                inputRouter.FocusDefault(nextModal);
                return;
            }

            if (previousFocus != null && inputRouter.CanFocus(previousFocus))
            {
                inputRouter.SetFocus(previousFocus);
                return;
            }

            inputRouter.FocusDefault();
        }

        private bool IsInsideTopModal(UiPoint point)
        {
            UiNode topModal = TopModal;
            return topModal != null && topModal.GetAbsoluteBounds().Contains(point);
        }

        private void UpdateHitTestState()
        {
            bool hasModal = HasModal;
            HitTestVisible = hasModal;
            HitTestMode = hasModal ? UiHitTestMode.Opaque : UiHitTestMode.ChildrenOnly;
            InvalidateVisual();
        }

        private readonly record struct ModalEntry(UiNode Modal, UiNode PreviousFocus);
    }
}
