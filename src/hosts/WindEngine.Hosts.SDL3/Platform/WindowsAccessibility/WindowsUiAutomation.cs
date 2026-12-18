using WindEngine.App;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WindEngine.UI.Accessibility;

namespace WindEngine.Hosts.SDL3.Accessibility
{
    internal sealed partial class WindowsUiAutomation(nint window, Application app = null, Func<nint> getHostProvider = null) : IDisposable
    {
        private readonly UiAccessibilityTree tree = new();
        private readonly ConcurrentDictionary<int, UiaProvider> providers = new();
        private AccessibilityTree snapshot;
        private bool requested;
        private volatile bool disposed;

        internal AccessibilityTree Snapshot => Volatile.Read(ref snapshot);

        internal void Attach(Application application) => app = application;

        internal UiaRootProvider GetRoot(int width, int height, bool visible, bool focused)
        {
            requested = true;
            if (Snapshot == null)
            {
                Update(width, height, visible, focused);
            }

            return (UiaRootProvider)GetProvider(AccessibilityTree.RootId);
        }

        internal UiaProvider GetProvider(int id) => providers.GetOrAdd(id, key => key == AccessibilityTree.RootId
            ? new UiaRootProvider(this) : new UiaProvider(this, key));

        internal void Update(int width, int height, bool visible, bool focused)
        {
            if (!requested || disposed)
            {
                return;
            }

            NativePoint origin = default;
            if (window != 0)
            {
                ClientToScreen(window, ref origin);
            }

            Rect client = new(origin.X, origin.Y, width, height);
            AccessibilityTree next;
            if (app == null)
            {
                var root = AccessibilityTree.CreateRoot(client, visible ? client : default, []);
                next = new(new Dictionary<int, AccessibilityNode> { [root.Id] = root }, focused ? root.Id : 0);
            }
            else
            {
                using (app.Loop.Enter())
                {
                    next = tree.Capture(app.UI, client, visible, focused);
                }
            }
            AccessibilityTree previous = Snapshot;
            Volatile.Write(ref snapshot, next);
            if (previous == null)
            {
                return;
            }

            bool structureChanged = previous.Nodes.Count != next.Nodes.Count;
            foreach (var entry in previous.Nodes)
            {
                if (!next.Nodes.TryGetValue(entry.Key, out AccessibilityNode node))
                {
                    providers.TryRemove(entry.Key, out _);
                    structureChanged = true;
                    continue;
                }
                structureChanged |= node.Parent != entry.Value.Parent || !node.Children.AsSpan().SequenceEqual(entry.Value.Children);
            }
            if (UiaNative.UiaClientsAreListening() == 0)
            {
                return;
            }

            if (structureChanged)
            {
                nint provider = GetProvider(AccessibilityTree.RootId).GetInterface<IRawElementProviderSimple>();
                try { UiaNative.UiaRaiseStructureChangedEvent(provider, UiaNative.ChildrenInvalidated, 0, 0); }
                finally { Marshal.Release(provider); }
            }
            if (next.Focus != 0 && next.Focus != previous.Focus)
            {
                nint provider = GetProvider(next.Focus).GetInterface<IRawElementProviderSimple>();
                try { UiaNative.UiaRaiseAutomationEvent(provider, UiaNative.FocusChangedEvent); }
                finally { Marshal.Release(provider); }
            }
            foreach (var entry in next.Nodes)
            {
                AccessibilityNode current = entry.Value;
                if (!previous.Nodes.TryGetValue(entry.Key, out AccessibilityNode old))
                {
                    continue;
                }

                if (old.Info.Name != current.Info.Name)
                {
                    RaiseProperty(entry.Key, UiaProperty.Name, UiaVariant.From(old.Info.Name), UiaVariant.From(current.Info.Name));
                }

                if (old.Enabled != current.Enabled)
                {
                    RaiseProperty(entry.Key, UiaProperty.IsEnabled, UiaVariant.From(old.Enabled), UiaVariant.From(current.Enabled));
                }

                if (old.Info.Checked != current.Info.Checked && current.Actions.HasFlag(AccessibilityAction.Toggle))
                {
                    RaiseProperty(entry.Key, UiaProperty.ToggleState, UiaVariant.From(old.Info.Checked == true ? 1 : 0),
                                    UiaVariant.From(current.Info.Checked == true ? 1 : 0));
                }

                if (old.Range is { } oldRange && current.Range is { } range && oldRange.Value != range.Value)
                {
                    RaiseProperty(entry.Key, UiaProperty.RangeValue, UiaVariant.From(oldRange.Value), UiaVariant.From(range.Value));
                }

                if (old.Info.Value != current.Info.Value && current.Range == null && !current.Info.Password && !old.Info.Password)
                {
                    RaiseProperty(entry.Key, current.Info.Role == AccessibilityRole.TextInput ? UiaProperty.Value : UiaProperty.ItemStatus,
                                    UiaVariant.From(old.Info.Value), UiaVariant.From(current.Info.Value));
                }
            }
        }

        private void RaiseProperty(int id, UiaProperty property, UiaVariant previous, UiaVariant current)
        {
            nint provider = 0;
            try
            {
                provider = GetProvider(id).GetInterface<IRawElementProviderSimple>();
                UiaNative.UiaRaiseAutomationPropertyChangedEvent(provider, property, previous, current);
            }
            finally
            {
                if (provider != 0)
                {
                    Marshal.Release(provider);
                }

                previous.Free();
                current.Free();
            }
        }

        internal int Perform(int id, AccessibilityAction action, double number = 0, string text = null)
        {
            Application application = app;
            if (application == null)
            {
                return UiaNative.ElementNotAvailable;
            }

            if (Snapshot?.Nodes.TryGetValue(id, out AccessibilityNode node) != true)
            {
                return UiaNative.ElementNotAvailable;
            }

            if (!node.Enabled)
            {
                return UiaNative.ElementNotEnabled;
            }

            if (!node.Actions.HasFlag(action))
            {
                return UiaNative.NotSupported;
            }

            if (action == AccessibilityAction.SetRangeValue && (!double.IsFinite(number) || node.Range is not { } range ||
                        number < range.Minimum || number > range.Maximum))
            {
                return UiaNative.InvalidArgument;
            }

            // Run outside the UIA callback. Actions can open a modal window or start native text input.
            return application.Loop.TryPost(() =>
            {
                if (!disposed)
                {
                    tree.Perform(application.UI, id, action, number, text);
                }
            }) ? 0 : UiaNative.ElementNotAvailable;
        }

        public void Dispose()
        {
            disposed = true;
            Volatile.Write(ref snapshot, null);
            app = null;
            tree.Clear();
            providers.Clear();
        }

        internal int GetHostProvider(out nint provider)
        {
            provider = 0;
            if (disposed)
            {
                return UiaNative.ElementNotAvailable;
            }

            provider = getHostProvider?.Invoke() ?? 0;
            return provider == 0 && window != 0 ? UiaNative.UiaHostProviderFromHwnd(window, out provider) : 0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X; public int Y; }

        [LibraryImport("User32.dll")]
        private static partial int ClientToScreen(nint window, ref NativePoint point);
    }

    [GeneratedComClass]
    internal partial class UiaProvider(WindowsUiAutomation owner, int id) :
        IRawElementProviderSimple, IRawElementProviderFragment, IInvokeProvider, IToggleProvider,
        IRangeValueProvider, IValueProvider, IScrollItemProvider
    {
        protected WindowsUiAutomation Owner => owner;

        internal unsafe nint GetInterface<T>() where T : class
        {
            return (nint)ComInterfaceMarshaller<T>.ConvertToUnmanaged((T)(object)this);
        }

        private bool TryGetNode(out AccessibilityNode node)
        {
            node = null;
            return owner.Snapshot?.Nodes.TryGetValue(id, out node) == true;
        }

        int IRawElementProviderSimple.GetProviderOptions(out UiaProviderOptions options)
        {
            options = UiaProviderOptions.ServerSideProvider | UiaProviderOptions.UseComThreading;
            return 0;
        }

        int IRawElementProviderSimple.GetPatternProvider(UiaPattern pattern, out nint provider)
        {
            provider = 0;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            provider = pattern switch
            {
                UiaPattern.Invoke when node.Actions.HasFlag(AccessibilityAction.Invoke) => GetInterface<IInvokeProvider>(),
                UiaPattern.Toggle when node.Actions.HasFlag(AccessibilityAction.Toggle) => GetInterface<IToggleProvider>(),
                UiaPattern.RangeValue when node.Range != null => GetInterface<IRangeValueProvider>(),
                UiaPattern.Value when node.Actions.HasFlag(AccessibilityAction.SetText) => GetInterface<IValueProvider>(),
                UiaPattern.ScrollItem when node.Actions.HasFlag(AccessibilityAction.ScrollIntoView) => GetInterface<IScrollItemProvider>(),
                _ => 0
            };
            return 0;
        }

        int IRawElementProviderSimple.GetPropertyValue(UiaProperty property, out UiaVariant value)
        {
            value = default;
            AccessibilityTree tree = Owner.Snapshot;
            if (tree?.Nodes.TryGetValue(id, out var node) != true)
            {
                return UiaNative.ElementNotAvailable;
            }

            value = property switch
            {
                UiaProperty.ControlType when id != AccessibilityTree.RootId => UiaVariant.From(node.Info.Role switch
                {
                    AccessibilityRole.Button => 50000,
                    AccessibilityRole.Toggle when node.Actions.HasFlag(AccessibilityAction.Toggle) => 50002,
                    AccessibilityRole.Toggle => 50000,
                    AccessibilityRole.TextInput => 50004,
                    AccessibilityRole.Link => 50005,
                    AccessibilityRole.Item => 50008, // List
                    AccessibilityRole.ProgressBar => 50012,
                    AccessibilityRole.Slider => 50015,
                    AccessibilityRole.Text => 50020,
                    AccessibilityRole.Dialog => 50032,
                    _ => 50026 // Group
                }),
                UiaProperty.Name => UiaVariant.From(node.Info.Name),
                UiaProperty.HelpText => UiaVariant.From(node.Info.Description),
                UiaProperty.HasKeyboardFocus => UiaVariant.From(tree.Focus == id),
                UiaProperty.IsKeyboardFocusable => UiaVariant.From(node.Focusable),
                UiaProperty.IsEnabled => UiaVariant.From(node.Enabled),
                UiaProperty.IsControlElement or UiaProperty.IsContentElement => UiaVariant.From(true),
                UiaProperty.IsPassword => UiaVariant.From(node.Info.Password),
                UiaProperty.IsOffscreen => UiaVariant.From(node.VisibleBounds.IsEmpty()),
                UiaProperty.IsDialog => UiaVariant.From(node.Info.Role == AccessibilityRole.Dialog),
                UiaProperty.FrameworkId => UiaVariant.From("WindEngine"),
                UiaProperty.AutomationId when id != AccessibilityTree.RootId => UiaVariant.From(id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                UiaProperty.ItemStatus when node.Range == null && node.Info.Role != AccessibilityRole.TextInput => UiaVariant.From(node.Info.Value),
                UiaProperty.Value when node.Actions.HasFlag(AccessibilityAction.SetText) => UiaVariant.From(node.Info.Value ?? string.Empty),
                UiaProperty.RangeValue when node.Range is { } range => UiaVariant.From(range.Value),
                UiaProperty.ToggleState when node.Actions.HasFlag(AccessibilityAction.Toggle) => UiaVariant.From(node.Info.Checked == true ? 1 : 0),
                _ => default
            };
            return 0;
        }

        int IRawElementProviderSimple.GetHostRawElementProvider(out nint provider)
        {
            provider = 0;
            return id == AccessibilityTree.RootId ? owner.GetHostProvider(out provider) : 0;
        }

        int IRawElementProviderFragment.Navigate(UiaDirection direction, out nint result)
        {
            result = 0;
            AccessibilityTree tree = owner.Snapshot;
            if (tree?.Nodes.TryGetValue(id, out var node) != true)
            {
                return UiaNative.ElementNotAvailable;
            }

            int target = 0;
            switch (direction)
            {
                case UiaDirection.Parent: target = node.Parent; break;
                case UiaDirection.FirstChild when node.Children.Length > 0: target = node.Children[0]; break;
                case UiaDirection.LastChild when node.Children.Length > 0: target = node.Children[^1]; break;
                case UiaDirection.NextSibling or UiaDirection.PreviousSibling when node.Parent != 0:
                    int[] siblings = tree.Nodes[node.Parent].Children;
                    int index = Array.IndexOf(siblings, id) + (direction == UiaDirection.NextSibling ? 1 : -1);
                    if ((uint)index < (uint)siblings.Length)
                    {
                        target = siblings[index];
                    }

                    break;
            }
            if (target != 0)
            {
                result = owner.GetProvider(target).GetInterface<IRawElementProviderFragment>();
            }

            return 0;
        }

        int IRawElementProviderFragment.GetRuntimeId(out nint runtimeId)
        {
            runtimeId = 0;
            if (!TryGetNode(out _))
            {
                return UiaNative.ElementNotAvailable;
            }

            if (id == AccessibilityTree.RootId)
            {
                return 0; // The HWND supplies the root's ID.
            }

            runtimeId = UiaNative.CreateRuntimeId(id);
            return runtimeId == 0 ? UiaNative.OutOfMemory : 0;
        }

        int IRawElementProviderFragment.GetBoundingRectangle(out UiaRect bounds)
        {
            bounds = default;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            Rect rectangle = node.VisibleBounds;
            bounds = new(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);
            return 0;
        }

        int IRawElementProviderFragment.GetEmbeddedFragmentRoots(out nint roots) { roots = 0; return 0; }
        int IRawElementProviderFragment.SetFocus() => owner.Perform(id, AccessibilityAction.Focus);
        int IRawElementProviderFragment.GetFragmentRoot(out nint root)
        {
            root = TryGetNode(out _) ? owner.GetProvider(AccessibilityTree.RootId).GetInterface<IRawElementProviderFragmentRoot>() : 0;
            return root == 0 ? UiaNative.ElementNotAvailable : 0;
        }

        int IInvokeProvider.Invoke() => owner.Perform(id, AccessibilityAction.Invoke);
        int IToggleProvider.Toggle() => owner.Perform(id, AccessibilityAction.Toggle);
        int IToggleProvider.GetToggleState(out int state)
        {
            state = 0;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            state = node.Info.Checked == true ? 1 : 0;
            return 0;
        }

        int IRangeValueProvider.SetValue(double value) => owner.Perform(id, AccessibilityAction.SetRangeValue, value);
        int IRangeValueProvider.GetValue(out double value) => ReadRange(out value, static range => range.Value);
        int IRangeValueProvider.GetMinimum(out double minimum) => ReadRange(out minimum, static range => range.Minimum);
        int IRangeValueProvider.GetMaximum(out double maximum) => ReadRange(out maximum, static range => range.Maximum);
        int IRangeValueProvider.GetSmallChange(out double change) => ReadRange(out change, static range => range.Step);
        int IRangeValueProvider.GetLargeChange(out double change) =>
            ReadRange(out change, static range => Math.Max(range.Step, (range.Maximum - range.Minimum) / 10));

        private int ReadRange(out double result, Func<AccessibilityRange, double> read)
        {
            result = 0;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            if (node.Range is not { } range)
            {
                return UiaNative.NotSupported;
            }

            result = read(range);
            return 0;
        }

        int IRangeValueProvider.GetIsReadOnly(out int readOnly)
        {
            readOnly = 1;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            readOnly = node.Range is { ReadOnly: false } ? 0 : 1;
            return 0;
        }

        unsafe int IValueProvider.SetValue(char* value) => value == null ? UiaNative.InvalidArgument :
            owner.Perform(id, AccessibilityAction.SetText, text: new string(value));
        int IValueProvider.GetValue(out nint value)
        {
            value = 0;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            if (node.Info.Password)
            {
                return UiaNative.NotSupported;
            }

            value = Marshal.StringToBSTR(node.Info.Value ?? string.Empty);
            return 0;
        }

        int IValueProvider.GetIsReadOnly(out int readOnly)
        {
            readOnly = 1;
            if (!TryGetNode(out var node))
            {
                return UiaNative.ElementNotAvailable;
            }

            readOnly = node.Actions.HasFlag(AccessibilityAction.SetText) ? 0 : 1;
            return 0;
        }

        int IScrollItemProvider.ScrollIntoView() => owner.Perform(id, AccessibilityAction.ScrollIntoView);
    }

    [GeneratedComClass]
    internal sealed partial class UiaRootProvider(WindowsUiAutomation owner) :
        UiaProvider(owner, AccessibilityTree.RootId), IRawElementProviderFragmentRoot
    {
        int IRawElementProviderFragmentRoot.ElementProviderFromPoint(double x, double y, out nint result)
        {
            result = 0;
            AccessibilityTree tree = Owner.Snapshot;
            if (tree == null)
            {
                return UiaNative.ElementNotAvailable;
            }

            int target = Find(tree.Nodes[AccessibilityTree.RootId]);
            if (target != 0)
            {
                result = Owner.GetProvider(target).GetInterface<IRawElementProviderFragment>();
            }

            return 0;

            int Find(AccessibilityNode node)
            {
                for (int i = node.Children.Length - 1; i >= 0; i--)
                {
                    int found = Find(tree.Nodes[node.Children[i]]);
                    if (found != 0)
                    {
                        return found;
                    }
                }
                return x >= node.VisibleBounds.X && x < (double)node.VisibleBounds.X + node.VisibleBounds.Width &&
                    y >= node.VisibleBounds.Y && y < (double)node.VisibleBounds.Y + node.VisibleBounds.Height ? node.Id : 0;
            }
        }

        int IRawElementProviderFragmentRoot.GetFocus(out nint result)
        {
            result = 0;
            AccessibilityTree tree = Owner.Snapshot;
            if (tree == null)
            {
                return UiaNative.ElementNotAvailable;
            }

            if (tree.Focus != 0)
            {
                result = Owner.GetProvider(tree.Focus).GetInterface<IRawElementProviderFragment>();
            }

            return 0;
        }
    }
}
