using System.Reflection;
using WindEngine.Mod;

namespace VmSemantics
{
    public static class ModState
    {
        private static int counter = 0;

        [ModCallback("score.count")]
        public static int Count()
        {
            var field = typeof(ModState).GetField(nameof(counter), BindingFlags.Static | BindingFlags.NonPublic)!;
            int current = (int)field.GetValue(null)! + 1;
            field.SetValue(null, current);
            if (counter != current)
            {
                throw new InvalidOperationException("Guest field did not retain its value.");
            }

            return 10 * Convert.ToInt32(ModApi.Proceed()) + counter;
        }
    }
}
