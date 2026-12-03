namespace VmSemantics
{
    public static class EnumApiCases
    {
        [Flags] private enum Access : byte { None, Read, Write, Both, Execute = 8 }
        private enum Signed : sbyte { Negative = -1, Zero = 0, Two = 2, Alias = 2 }
        private enum Wide : ulong { Top = 1UL << 63, All = ulong.MaxValue }

        public static int Validate()
        {
            Access combined = Access.Read | Access.Write | Access.Execute;
            if (combined.ToString() != "Both, Execute" || ((Access)4).ToString() != "4"
                || !combined.HasFlag(Access.Both) || !combined.HasFlag(Access.None) || ((Access)1).HasFlag(Access.Execute))
            {
                throw new Exception("Flags formatting or membership");
            }

            if (Signed.Negative.ToString("x") != "FF" || Signed.Negative.ToString("D") != "-1"
                            || Wide.Top.ToString("X") != "8000000000000000" || Wide.All.ToString() != "All")
            {
                throw new Exception("Enum backing width");
            }

            Enum boxed = Access.Execute;
            if (boxed.GetType() != typeof(Access) || boxed.ToString() != "Execute" || boxed.CompareTo(Access.Read) <= 0
                || boxed.Equals((byte)8) || !boxed.Equals(Access.Execute))
            {
                throw new Exception("Boxed enum identity");
            }

            try { _ = boxed.HasFlag(Signed.Zero); throw new Exception("Wrong enum flag type accepted"); }
            catch (ArgumentException) { }
            var names = Enum.GetNames(typeof(Signed));
            var values = Enum.GetValues<Signed>();
            if (names.Length != 4 || names[0] != "Zero" || names[3] != "Negative" || values[1] != Signed.Two
                || values[2] != Signed.Alias || values[3] != Signed.Negative || Enum.GetUnderlyingType(typeof(Signed)) != typeof(sbyte))
            {
                throw new Exception("Enum metadata order or type");
            }

            if (Enum.GetName(typeof(Signed), -1) != "Negative" || Enum.GetName(typeof(Signed), 255) != null
                            || Enum.GetName(Wide.All) != "All" || Enum.IsDefined((Signed)42) || !Enum.IsDefined(typeof(Signed), "Alias"))
            {
                throw new Exception("Enum name/value lookup");
            }

            var raw = (sbyte[])Enum.GetValuesAsUnderlyingType<Signed>();
            if (raw[3] != -1 || (Signed)Enum.ToObject(typeof(Signed), 255) != Signed.Negative
                || !Enum.IsDefined(typeof(Signed), (sbyte)-1) || !Enum.IsDefined(Wide.Top)
                || Enum.Format(typeof(Wide), Wide.All, "X") != "FFFFFFFFFFFFFFFF")
            {
                throw new Exception("Enum numeric metadata and formatting");
            }

            if (!Enum.TryParse<Access>(" rEAd, WRITE ", true, out var parsed) || parsed != Access.Both
                            || Enum.Parse<Wide>("18446744073709551615") != Wide.All
                            || (Signed)Enum.Parse(typeof(Signed), "-1") != Signed.Negative)
            {
                throw new Exception("Enum name, flags or numeric parse");
            }

            if (Enum.TryParse<Signed>("128", out var failed) || failed != Signed.Zero
                            || Enum.TryParse(typeof(Signed), "unknown", out var nullable) || nullable != null)
            {
                throw new Exception("Enum failure output");
            }

            try { _ = Enum.Parse<Access>("-1"); throw new Exception("Expected unsigned overflow"); }
            catch (OverflowException) { }
            return values.Length + (int)parsed + (int)combined;
        }
    }
}
