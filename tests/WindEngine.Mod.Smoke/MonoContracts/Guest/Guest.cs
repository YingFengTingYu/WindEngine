using System.Globalization;
using System.Reflection;
using WindEngine.Mod;

namespace MonoContractGuest
{
    public static class Guest
    {
        [ModCallback("contract")]
        public static int Check(int mode)
        {
            if (mode == 3)
            {
                return GlobalizationCases.Invariant();
            }

            if (mode == 4)
            {
                return GlobalizationCases.HostCulture();
            }

            if (mode == 2)
            {
                foreach (string name in new[] { "en", "en-US", "zh", "zh-CN" })
                {
                    var culture = CultureInfo.GetCultureInfo(name);
                    var symbol = name == "zh" ? "\u00a5" : name == "zh-CN" ? "\uffe5" : "$";
                    if (culture.NumberFormat.CurrencySymbol != symbol || culture.NumberFormat.NumberDecimalDigits != 2 ||
                        string.Format(culture, "{0:N}", 12345.5) != "12,345.50")
                    {
                        throw new Exception("Number format: " + name);
                    }
                }
                return 4;
            }
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Static;
            var owner = typeof(RuntimeTypeHandle);
            var runtime = owner.Assembly.GetType("System.RuntimeType");
            var named = owner.GetMethod("HasInstantiation", hidden);
            if (mode == 0)
            {
                if (runtime != null || named != null || typeof(Guid).GetMethods(hidden).Length != 0)
                {
                    throw new Exception("Modern metadata exposed a runtime-private method.");
                }

                return 0;
            }
            if (runtime == null || named == null || named.IsPublic || !named.IsStatic || named.ReturnType != typeof(bool) ||
                named.GetParameters()[0].ParameterType != runtime || runtime.IsPublic || !runtime.IsInstanceOfType(typeof(int)) ||
                owner.GetMethod("HasInstantiation", BindingFlags.Public | BindingFlags.Static) != null ||
                owner.GetMethod("HasInstantiation", hidden, null, new[] { typeof(Type) }, null) != null)
            {
                throw new Exception("Incorrect Mono signature or visibility.");
            }

            try { named.Invoke(null, new object[] { "System.Int32" }); throw new Exception("Accepted the wrong argument."); }
            catch (ArgumentException) { }
            try { named.Invoke(null, Array.Empty<object>()); throw new Exception("Accepted the wrong argument count."); }
            catch (TargetParameterCountException) { }
            return (bool)named.Invoke(null, new object[] { typeof(List<>) })! ? 1 : -1;
        }
    }
}
