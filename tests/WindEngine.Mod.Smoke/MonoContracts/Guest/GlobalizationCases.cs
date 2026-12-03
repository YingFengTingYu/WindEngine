using System.Globalization;
using System.Text;

namespace MonoContractGuest
{
    public static class GlobalizationCases
    {
        public static int HostCulture()
        {
            if (CultureInfo.CurrentCulture.Name != "tr-TR" || CultureInfo.CurrentUICulture.Name != "fr-FR" ||
                12.5.ToString() != "12,5" || "i".ToUpper() != "\u0130" ||
                new CultureInfo("tr-TR").Name != "tr-TR")
            {
                throw new Exception("Host culture changed.");
            }

            return 4;
        }

        public static int Invariant()
        {
            if (CultureInfo.CurrentCulture.Name != "" || CultureInfo.CurrentUICulture.Name != "" ||
                new CultureInfo(127).Name != "" || CultureInfo.GetCultureInfo("").LCID != 127 ||
                CultureInfo.GetCultures(CultureTypes.AllCultures).Length != 1)
            {
                throw new Exception("Invariant culture lookup.");
            }

            try { _ = CultureInfo.GetCultureInfo(1055); throw new Exception("Accepted named LCID."); }
            catch (CultureNotFoundException) { }
            try { _ = CultureInfo.CreateSpecificCulture("tr-TR"); throw new Exception("Accepted named culture."); }
            catch (CultureNotFoundException) { }
            try { _ = CultureInfo.GetCultureInfo("", "tr-TR"); throw new Exception("Accepted named alternate culture."); }
            catch (CultureNotFoundException) { }
            try { _ = CultureInfo.GetCultures((CultureTypes)0); throw new Exception("Accepted zero flags."); }
            catch (ArgumentOutOfRangeException) { }
            if (12.5.ToString() != "12.5" || 12.5.ToString(CultureInfo.CurrentCulture) != "12.5" ||
                double.Parse("12.5") != 12.5 || string.Format("{0:F1}", 12.5) != "12.5" ||
                new DateTime(2026, 11, 13).ToString("d") != "11/13/2026")
            {
                throw new Exception("Invariant formatting.");
            }

            using var writer = new StringWriter();
            writer.Write(12.5);
            if (writer.ToString() != "12.5" || !ReferenceEquals(writer.FormatProvider, CultureInfo.InvariantCulture))
            {
                throw new Exception("Invariant writer.");
            }

            if ("i".ToUpper() != "I" || "I".ToLower() != "i" || string.Compare("abc", "a\u00adbc") == 0 ||
                        "a\u00adbc".IndexOf("ab", StringComparison.CurrentCulture) != -1 || "a\u00adbc".StartsWith("ab") ||
                        "e\u0301".Normalize(NormalizationForm.FormC) != "e\u0301")
            {
                throw new Exception("Invariant casing, sorting, searching or normalization.");
            }

            return 3;
        }
    }
}
