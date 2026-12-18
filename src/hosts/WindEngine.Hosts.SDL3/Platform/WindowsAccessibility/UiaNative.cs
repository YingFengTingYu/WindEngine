using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WindEngine.Hosts.SDL3.Accessibility
{
    internal enum UiaProperty
    {
        ControlType = 30003, Name = 30005, HasKeyboardFocus = 30008, IsKeyboardFocusable = 30009,
        IsEnabled = 30010, AutomationId = 30011, HelpText = 30013, IsControlElement = 30016,
        IsContentElement = 30017, IsPassword = 30019, IsOffscreen = 30022, FrameworkId = 30024,
        ItemStatus = 30026, Value = 30045, RangeValue = 30047, ToggleState = 30086, IsDialog = 30174
    }

    internal enum UiaPattern { Invoke = 10000, Value = 10002, RangeValue = 10003, Toggle = 10015, ScrollItem = 10017 }
    internal enum UiaDirection { Parent, NextSibling, PreviousSibling, FirstChild, LastChild }
    [Flags]
    internal enum UiaProviderOptions { ServerSideProvider = 0x2, UseComThreading = 0x20 }

    [StructLayout(LayoutKind.Sequential)]
    internal readonly record struct UiaRect(double X, double Y, double Width, double Height);

    [StructLayout(LayoutKind.Explicit)]
    internal struct UiaVariant
    {
        // VARIANT's BRECORD member sets the union size, including on 64-bit Windows.
        [StructLayout(LayoutKind.Sequential)]
        private struct Record { public nint Data; public nint Info; }

        [FieldOffset(0)] private ushort type;
        [FieldOffset(8)] private int integer;
        [FieldOffset(8)] private short boolean;
        [FieldOffset(8)] private double number;
        [FieldOffset(8)] private nint pointer;
        [FieldOffset(8)] private Record record;

        internal static UiaVariant From(int value) => new() { type = 3, integer = value };
        internal static UiaVariant From(double value) => new() { type = 5, number = value };
        internal static UiaVariant From(bool value) => new() { type = 11, boolean = value ? (short)-1 : (short)0 };
        internal static UiaVariant From(string value) => value == null ? default : new() { type = 8, pointer = Marshal.StringToBSTR(value) };

        internal void Free()
        {
            if (type == 8)
            {
                Marshal.FreeBSTR(pointer);
            }
        }
    }

    [GeneratedComInterface, Guid("D6DD68D1-86FD-4332-8666-9ABEDEA2D24C")]
    internal partial interface IRawElementProviderSimple
    {
        [PreserveSig] int GetProviderOptions(out UiaProviderOptions options);
        [PreserveSig] int GetPatternProvider(UiaPattern pattern, out nint provider);
        [PreserveSig] int GetPropertyValue(UiaProperty property, out UiaVariant value);
        [PreserveSig] int GetHostRawElementProvider(out nint provider);
    }

    [GeneratedComInterface, Guid("F7063DA8-8359-439C-9297-BBC5299A7D87")]
    internal partial interface IRawElementProviderFragment
    {
        [PreserveSig] int Navigate(UiaDirection direction, out nint result);
        [PreserveSig] int GetRuntimeId(out nint runtimeId);
        [PreserveSig] int GetBoundingRectangle(out UiaRect bounds);
        [PreserveSig] int GetEmbeddedFragmentRoots(out nint roots);
        [PreserveSig] int SetFocus();
        [PreserveSig] int GetFragmentRoot(out nint root);
    }

    [GeneratedComInterface, Guid("620CE2A5-AB8F-40A9-86CB-DE3C75599B58")]
    internal partial interface IRawElementProviderFragmentRoot
    {
        [PreserveSig] int ElementProviderFromPoint(double x, double y, out nint result);
        [PreserveSig] int GetFocus(out nint result);
    }

    [GeneratedComInterface, Guid("54FCB24B-E18E-47A2-B4D3-ECCBE77599A2")]
    internal partial interface IInvokeProvider
    {
        [PreserveSig] int Invoke();
    }

    [GeneratedComInterface, Guid("56D00BD0-C4F4-433C-A836-1A52A57E0892")]
    internal partial interface IToggleProvider
    {
        [PreserveSig] int Toggle();
        [PreserveSig] int GetToggleState(out int state);
    }

    [GeneratedComInterface, Guid("36DC7AEF-33E6-4691-AFE1-2BE7274B3D33")]
    internal partial interface IRangeValueProvider
    {
        [PreserveSig] int SetValue(double value);
        [PreserveSig] int GetValue(out double value);
        [PreserveSig] int GetIsReadOnly(out int readOnly);
        [PreserveSig] int GetMaximum(out double maximum);
        [PreserveSig] int GetMinimum(out double minimum);
        [PreserveSig] int GetLargeChange(out double change);
        [PreserveSig] int GetSmallChange(out double change);
    }

    [GeneratedComInterface, Guid("C7935180-6FB3-4201-B174-7DF73ADBF64A")]
    internal unsafe partial interface IValueProvider
    {
        [PreserveSig] int SetValue(char* value);
        [PreserveSig] int GetValue(out nint value);
        [PreserveSig] int GetIsReadOnly(out int readOnly);
    }

    [GeneratedComInterface, Guid("2360C714-4BF1-4B26-BA65-9B21316127EB")]
    internal partial interface IScrollItemProvider
    {
        [PreserveSig] int ScrollIntoView();
    }

    internal static partial class UiaNative
    {
        internal const int ElementNotEnabled = unchecked((int)0x80040200);
        internal const int ElementNotAvailable = unchecked((int)0x80040201);
        internal const int NotSupported = unchecked((int)0x80040204);
        internal const int InvalidArgument = unchecked((int)0x80070057);
        internal const int OutOfMemory = unchecked((int)0x8007000E);
        internal const int FocusChangedEvent = 20005;
        internal const int ChildrenInvalidated = 2;

        [LibraryImport("UIAutomationCore.dll")]
        internal static partial nint UiaReturnRawElementProvider(nint window, nint wParam, nint lParam, nint provider);

        [LibraryImport("UIAutomationCore.dll")]
        internal static partial int UiaHostProviderFromHwnd(nint window, out nint provider);

        [LibraryImport("UIAutomationCore.dll")]
        internal static partial int UiaClientsAreListening();

        [LibraryImport("UIAutomationCore.dll")]
        internal static partial int UiaRaiseAutomationEvent(nint provider, int eventId);

        [LibraryImport("UIAutomationCore.dll")]
        internal static partial int UiaRaiseAutomationPropertyChangedEvent(nint provider, UiaProperty property, UiaVariant previous, UiaVariant current);

        [LibraryImport("UIAutomationCore.dll")]
        internal static partial int UiaRaiseStructureChangedEvent(nint provider, int change, nint runtimeId, int runtimeIdLength);

        [LibraryImport("OleAut32.dll")]
        private static partial nint SafeArrayCreateVector(ushort elementType, int lowerBound, uint elements);

        [LibraryImport("OleAut32.dll")]
        private static partial int SafeArrayPutElement(nint array, in int index, in int value);

        [LibraryImport("OleAut32.dll")]
        private static partial int SafeArrayDestroy(nint array);

        internal static nint CreateRuntimeId(int node)
        {
            nint array = SafeArrayCreateVector(3, 0, 2); // VT_I4
            if (array == 0)
            {
                return 0;
            }

            if (SafeArrayPutElement(array, 0, 3) >= 0 && SafeArrayPutElement(array, 1, node) >= 0)
            {
                return array; // UiaAppendRuntimeId
            }

            SafeArrayDestroy(array);
            return 0;
        }
    }
}
