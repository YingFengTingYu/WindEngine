using WindEngine.App;
using WindEngine.App.Storage;
using WindEngine.Audio.Decoding;
using System.Runtime.InteropServices;
using Windows.ApplicationModel.Core;

namespace WindEngine.Platforms.Uwp
{
    public static partial class UwpEntryPoint
    {
        [MTAThread]
        public static void Run(Func<AppHostServices, Application> createApp, UwpHostOptions? options = null, UwpGraphicsDrivers? drivers = null, IRegistry? registry = null, MusicDecoderRegistry? musicDecoders = null)
        {
            Marshal.ThrowExceptionForHR(RoInitialize(1));
            try
            {
                CoreApplication.Run(new ViewSource(() => new UwpHost(createApp, options, drivers, registry, musicDecoders)));
            }
            finally
            {
                RoUninitialize();
            }
        }

        [LibraryImport("combase.dll")]
        private static partial int RoInitialize(uint initializationType);
        [LibraryImport("combase.dll")]
        private static partial void RoUninitialize();
        private sealed partial class ViewSource(Func<UwpHost> create) : IFrameworkViewSource
        {
            public IFrameworkView CreateView() => create();
        }
    }
}
