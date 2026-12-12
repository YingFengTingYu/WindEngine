namespace WindEngine.Platforms.tvOS.Input
{
    using CoreFoundation;
    using GameController;
    using UIKit;

    // 只接管 micro/directional profile，完整手柄继续由 TVOSGamepad 读取。
    internal sealed class TVOSRemoteInput : IDisposable
    {
        private readonly TVOSInputSource source;
        private GCController? controller;
        private GCMicroGamepad? profile;
        private bool touchSignalAvailable;
        private bool disposed;
        private readonly HashSet<UIPressType> responderButtons = [];
        public TVOSRemoteInput(TVOSInputSource source) => this.source = source;
        public bool UsesResponderInput { get; private set; } = true;

        public void Refresh(double elapsedSeconds)
        {
            if (!source.RemoteInputEnabled)
            {
                responderButtons.Clear();
            }

            GCController? selected = null;
            UsesResponderInput = true;
            foreach (GCController candidate in GCController.Controllers)
            {
                if (candidate.ExtendedGamepad != null || candidate.MicroGamepad != null)
                {
                    UsesResponderInput = false;
                }

                if (candidate.ExtendedGamepad != null || candidate.MicroGamepad == null)
                {
                    continue;
                }

                selected ??= candidate;
                if (candidate.Handle == controller?.Handle)
                {
                    selected = candidate;
                }
            }

            if (selected?.Handle != controller?.Handle)
            {
                Detach();
                controller = selected;
                profile = selected?.MicroGamepad;
                if (profile != null)
                {
                    controller!.HandlerQueue = DispatchQueue.MainQueue;
                    profile.AllowsRotation = false;
                    profile.ReportsAbsoluteDpadValues = true;
                    profile.ValueChangedHandler = (_, _) => ReadState();
                    profile.ButtonA.TouchedChangedHandler = (_, _, _, _) => ReadState();
                }
            }

            // 也读取当前值，原生键盘关闭及前台恢复时先等所有按钮释放。
            ReadState();
            source.AdvanceRemote(elapsedSeconds);
        }

        private void ReadState(bool responder = false)
        {
            if (disposed)
            {
                return;
            }

            if (responder || responderButtons.Count > 0 || profile == null)
            {
                source.OnRemoteInput(new TVOSRemoteState(false, false, (responderButtons.Contains(UIPressType.RightArrow) ? 1 : 0) - (responderButtons.Contains(UIPressType.LeftArrow) ? 1 : 0), (responderButtons.Contains(UIPressType.UpArrow) ? 1 : 0) - (responderButtons.Contains(UIPressType.DownArrow) ? 1 : 0), responderButtons.Contains(UIPressType.Select), responderButtons.Contains(UIPressType.PlayPause), responderButtons.Contains(UIPressType.Menu)));
                return;
            }

            float x = profile.Dpad.XAxis.Value;
            float y = profile.Dpad.YAxis.Value;
            bool analog = profile.Dpad.IsAnalog;
            GCControllerButtonInput selectButton = profile.ButtonA;
            if (!analog && profile is GCDirectionalGamepad && profile.Buttons.TryGetValue(GCInputDirectional.CenterButton.GetConstant()!, out GCControllerButtonInput? center))
            {
                selectButton = center;
            }

            bool select = selectButton.IsPressed;
            bool touched = profile.ButtonA.Touched;
            touchSignalAvailable |= touched && !select;
            bool contact = touchSignalAvailable ? touched || select : select || x != 0 || y != 0;
            source.OnRemoteInput(new TVOSRemoteState(analog, contact, x, y, select, profile.ButtonX.IsPressed, profile.ButtonMenu.IsPressed));
        }

        private void Detach()
        {
            if (profile != null)
            {
                profile.ValueChangedHandler = null;
                profile.ButtonA.TouchedChangedHandler = null;
            }

            profile = null;
            controller = null;
            touchSignalAvailable = false;
            responderButtons.Clear();
            source.CancelRemoteInput();
        }

        // Simulator 和不提供 GameController profile 的系统遥控器走响应链。
        // 已有原生 profile 时不重复处理同一遥控器，键盘文本事件也不在这里接管。
        public bool HandlePress(UIPressType type, bool pressed, bool keyboard = false)
        {
            if (profile != null && !keyboard || !source.RemoteInputEnabled || type is not (UIPressType.UpArrow or UIPressType.DownArrow or UIPressType.LeftArrow or UIPressType.RightArrow or UIPressType.Select or UIPressType.PlayPause or UIPressType.Menu))
            {
                return false;
            }

            if (pressed)
            {
                responderButtons.Add(type);
            }
            else
            {
                responderButtons.Remove(type);
            }

            ReadState(true);
            return true;
        }

        public void CancelPresses()
        {
            responderButtons.Clear();
            source.CancelRemoteInput();
        }

        public void Dispose()
        {
            disposed = true;
            Detach();
        }
    }
}
