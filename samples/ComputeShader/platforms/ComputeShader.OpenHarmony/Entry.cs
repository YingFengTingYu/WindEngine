using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine;
using WindEngine.Platforms.OpenHarmony;
using WindEngine.Samples.ComputeShader;

namespace ComputeShader.OpenHarmony
{
    public static class Entry
    {
        [UnmanagedCallersOnly(EntryPoint = "wind_oh_initialize", CallConvs = [typeof(CallConvCdecl)])]
        public static nint Initialize(nint environment, nint exports) => OpenHarmonyModule.Initialize(environment, exports, services => new ComputeApp(services));
    }
}
