using System.Text;

public static class EncodingCases
{
    public static void Main(string[] args)
    {
        switch (args[0])
        {
            case nameof(DerivedState): DerivedState(); break;
            case nameof(DerivedVirtuals): DerivedVirtuals(); break;
            case nameof(Provider): Provider(); break;
            case nameof(ProviderSystemDefault): ProviderSystemDefault(); break;
            default: throw new ArgumentException("Unknown encoding case.");
        }
    }

    public static void DerivedState()
    {
        Encoding defaultPage = new FixtureEncoding();
        Encoding numberedPage = new FixtureEncoding(65536);
        EncoderFallback enc = EncoderFallback.ExceptionFallback;
        DecoderFallback dec = DecoderFallback.ExceptionFallback;
        Encoding configured = new FixtureEncoding(20127, enc, dec);
        Encoding nullFallbacks = new FixtureEncoding(20127, null, null);
        Console.WriteLine(defaultPage.CodePage);
        Console.WriteLine(defaultPage.GetPreamble().Length);
        Console.WriteLine(numberedPage.CodePage);
        Console.WriteLine(configured.CodePage);
        Console.WriteLine(configured.IsReadOnly);
        Console.WriteLine(ReferenceEquals(configured.EncoderFallback, enc));
        Console.WriteLine(ReferenceEquals(configured.DecoderFallback, dec));
        Console.WriteLine(ReferenceEquals(nullFallbacks.EncoderFallback, defaultPage.EncoderFallback));
        Console.WriteLine(ReferenceEquals(nullFallbacks.DecoderFallback, defaultPage.DecoderFallback));

        try { _ = new FixtureEncoding(-1); }
        catch (ArgumentOutOfRangeException error) { Console.WriteLine(error.ParamName); }
        try { configured.EncoderFallback = null; }
        catch (InvalidOperationException) { Console.WriteLine("read-only encoder"); }
        try { configured.DecoderFallback = null; }
        catch (InvalidOperationException) { Console.WriteLine("read-only decoder"); }

        var clone = (FixtureEncoding)configured.Clone();
        Console.WriteLine(clone.IsReadOnly);
        Console.WriteLine(clone.Marker == ((FixtureEncoding)configured).Marker);
        Console.WriteLine(ReferenceEquals(clone.EncoderFallback, enc));
        Console.WriteLine(ReferenceEquals(clone.DecoderFallback, dec));
        clone.EncoderFallback = new EncoderReplacementFallback("!");
        clone.DecoderFallback = new DecoderReplacementFallback("?");
        Console.WriteLine(ReferenceEquals(clone.EncoderFallback, configured.EncoderFallback));
        Console.WriteLine(ReferenceEquals(clone.DecoderFallback, configured.DecoderFallback));
        try { clone.EncoderFallback = null; }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }
        try { clone.DecoderFallback = null; }
        catch (ArgumentNullException error) { Console.WriteLine(error.ParamName); }

        var memberwise = ((FixtureEncoding)configured).Mirror();
        Console.WriteLine(memberwise.IsReadOnly);
        Console.WriteLine(memberwise.CodePage);
        var throughInterface = (FixtureEncoding)((ICloneable)configured).Clone();
        Console.WriteLine(throughInterface.IsReadOnly);
        Console.WriteLine(throughInterface.CodePage);
        var guestFallback = new FixtureFallback();
        throughInterface.EncoderFallback = guestFallback;
        Console.WriteLine(ReferenceEquals(throughInterface.EncoderFallback, guestFallback));
        Console.WriteLine(throughInterface.EncoderFallback.MaxCharCount);
    }

    public static void DerivedVirtuals()
    {
        Encoding encoding = new OverrideEncoding();
        Console.WriteLine(encoding.CodePage);
        Console.WriteLine(Convert.ToHexString(encoding.GetPreamble()));
        Console.WriteLine(encoding.EncodingName);
        Console.WriteLine(encoding.GetByteCount("abc"));
        Console.WriteLine(encoding.GetByteCount(new char[] { 'a', 'b', 'c' }));
        Console.WriteLine(Convert.ToHexString(encoding.GetBytes("abc")));
        Console.WriteLine(Convert.ToHexString(encoding.GetBytes(new char[] { 'f', 'o', 'o' })));
        Console.WriteLine(encoding.GetCharCount(new byte[] { 100, 101, 102 }));
        Console.WriteLine(new string(encoding.GetChars(new byte[] { 100, 101 })));
        Console.WriteLine(encoding.GetString(new byte[] { 111, 108, 100 }, 1, 2));
        Console.WriteLine(encoding.GetMaxByteCount(10));
        Console.WriteLine(encoding.GetMaxCharCount(10));
        Console.WriteLine(((FixtureEncoding)encoding.Clone()).Marker);
        Console.WriteLine(((FixtureEncoding)((ICloneable)encoding).Clone()).Marker);
    }

    public static void Provider()
    {
        Console.WriteLine(Encoding.GetEncoding(0).CodePage);
        try { Console.WriteLine(Encoding.GetEncoding(1252).CodePage); }
        catch (NotSupportedException) { Console.WriteLine("unregistered"); }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Console.WriteLine(Encoding.GetEncoding(1252).CodePage);
        Console.WriteLine(Encoding.GetEncoding(1252).GetString(new byte[] { 128 }));
        Console.WriteLine(Encoding.GetEncoding(65001).CodePage);
    }

    public static void ProviderSystemDefault()
    {
        Console.WriteLine(Encoding.GetEncoding(0).CodePage);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Console.WriteLine(Encoding.GetEncoding(0).CodePage);
    }

    private sealed class FixtureFallback : EncoderFallback
    {
        public override int MaxCharCount => 2;
        public override EncoderFallbackBuffer CreateFallbackBuffer() => throw new NotSupportedException();
    }

    private class FixtureEncoding : Encoding
    {
        public int Marker = 42;
        public FixtureEncoding() { }
        public FixtureEncoding(int codePage) : base(codePage) { }
        public FixtureEncoding(int codePage, EncoderFallback encoder, DecoderFallback decoder) : base(codePage, encoder, decoder) { }
        public FixtureEncoding Mirror() => (FixtureEncoding)MemberwiseClone();
        public override int GetByteCount(char[] chars, int index, int count) => count;
        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            for (int i = 0; i < charCount; i++) bytes[byteIndex + i] = (byte)(chars[charIndex + i] + 1);
            return charCount;
        }
        public override int GetCharCount(byte[] bytes, int index, int count) => count;
        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            for (int i = 0; i < byteCount; i++) chars[charIndex + i] = (char)(bytes[byteIndex + i] + 1);
            return byteCount;
        }
        public override int GetMaxByteCount(int charCount) => charCount + 2;
        public override int GetMaxCharCount(int byteCount) => byteCount + 4;
    }

    private sealed class OverrideEncoding() : FixtureEncoding(20127)
    {
        public override int CodePage => base.CodePage + 17;
        public override byte[] GetPreamble() => new byte[] { 17, 27 };
        public override string EncodingName => "fixture";
        public override int GetByteCount(string text) => text.Length + 3;
        public override object Clone()
        {
            var clone = (FixtureEncoding)base.Clone();
            clone.Marker++;
            return clone;
        }
    }
}
