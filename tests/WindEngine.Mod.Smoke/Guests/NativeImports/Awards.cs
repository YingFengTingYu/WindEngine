using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindEngine.Mod;

namespace NativeImports
{
    public static class Awards
    {
        [DllImport("mod_rules", EntryPoint = "gain")]
        private static extern int GetGain(int points);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern string Round();

        [ModCallback("score.award.v1")]
        public static int Award(int points)
        {
            if (points >= 0)
            {
                return GetGain(points) + Round().Length;
            }

            try { return GetGain(points); }
            catch (PlatformNotSupportedException) { return 42; }
        }
    }
}
