namespace WindEngine.Fonts.ColorGlyphs;

// TIFF 6.0 sections 10 and 11, and ITU-T T.4 table 4.
internal ref struct TiffGlyphFaxDecoder
{
    internal const int TwoDimensional = 1;
    internal const int AlignedEol = 4;

    private const int Pass = 4;
    private const int Horizontal = 5;
    private const int MaximumCodeBits = 13;

    // Codewords are listed in run length order: 0–63, then multiples of 64.
    private static readonly short[] WhiteCodes = BuildCodes(
        """
        00110101 000111 0111 1000 1011 1100 1110 1111
        10011 10100 00111 01000 001000 000011 110100 110101
        101010 101011 0100111 0001100 0001000 0010111 0000011 0000100
        0101000 0101011 0010011 0100100 0011000 00000010 00000011 00011010
        00011011 00010010 00010011 00010100 00010101 00010110 00010111 00101000
        00101001 00101010 00101011 00101100 00101101 00000100 00000101 00001010
        00001011 01010010 01010011 01010100 01010101 00100100 00100101 01011000
        01011001 01011010 01011011 01001010 01001011 00110010 00110011 00110100
        11011 10010 010111 0110111 00110110 00110111 01100100 01100101
        01101000 01100111 011001100 011001101 011010010 011010011 011010100 011010101
        011010110 011010111 011011000 011011001 011011010 011011011 010011000 010011001
        010011010 011000 010011011
        """);

    private static readonly short[] BlackCodes = BuildCodes(
        """
        0000110111 010 11 10 011 0011 0010 00011
        000101 000100 0000100 0000101 0000111 00000100 00000111 000011000
        0000010111 0000011000 0000001000 00001100111 00001101000 00001101100 00000110111 00000101000
        00000010111 00000011000 000011001010 000011001011 000011001100 000011001101 000001101000 000001101001
        000001101010 000001101011 000011010010 000011010011 000011010100 000011010101 000011010110 000011010111
        000001101100 000001101101 000011011010 000011011011 000001010100 000001010101 000001010110 000001010111
        000001100100 000001100101 000001010010 000001010011 000000100100 000000110111 000000111000 000000100111
        000000101000 000001011000 000001011001 000000101011 000000101100 000001011010 000001100110 000001100111
        0000001111 000011001000 000011001001 000001011011 000000110011 000000110100 000000110101 0000001101100
        0000001101101 0000001001010 0000001001011 0000001001100 0000001001101 0000001110010 0000001110011 0000001110100
        0000001110101 0000001110110 0000001110111 0000001010010 0000001010011 0000001010100 0000001010101 0000001011010
        0000001011011 0000001100100 0000001100101
        """);

    private static short[] BuildCodes(string codes)
    {
        const string additionalMakeup = """
            00000001000 00000001100 00000001101 000000010010 000000010011 000000010100 000000010101
            000000010110 000000010111 000000011100 000000011101 000000011110 000000011111
            """;
        var words = (codes + " " + additionalMakeup).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        var table = new short[1 << (MaximumCodeBits + 1)];
        for (int i = 0; i < words.Length; i++)
        {
            // A leading one preserves the length when the codeword starts with zero bits.
            int prefix = Convert.ToInt32("1" + words[i], 2);
            table[prefix] = (short)((i < 64 ? i : (i - 63) * 64) + 1);
        }
        return table;
    }

    private readonly ReadOnlySpan<byte> source;
    private readonly bool leastSignificantBitFirst;
    private int byteIndex, bitIndex;

    internal TiffGlyphFaxDecoder(ReadOnlySpan<byte> source, bool leastSignificantBitFirst)
    {
        this.source = source;
        this.leastSignificantBitFirst = leastSignificantBitFirst;
    }

    internal void DecodeBlock(Span<byte> output, int width, int rows, int compression, uint options, ref long remainingFillBits)
    {
        int stride = (width + 7) / 8;
        bool mixed = compression == 3 && (options & TwoDimensional) != 0;
        ReadOnlySpan<byte> reference = default;
        for (int row = 0; row < rows; row++)
        {
            bool oneDimensional = compression != 4;
            if (compression == 3)
            {
                ReadEndOfLine((options & AlignedEol) != 0, ref remainingFillBits);
                oneDimensional = !mixed || ReadBit() == 1;
                if (row == 0 && !oneDimensional)
                    throw new InvalidDataException("A mixed TIFF Group 3 block must start with a one-dimensional row.");
            }

            var line = output.Slice(row * stride, stride);
            if (oneDimensional) DecodeRuns(line, width);
            else DecodeChanges(line, reference, width);
            reference = line;

            if (compression == 2 && bitIndex != 0)
            {
                byteIndex++;
                bitIndex = 0;
            }
        }
    }

    private int ReadBit()
    {
        if ((uint)byteIndex >= (uint)source.Length)
            throw new InvalidDataException("Truncated TIFF fax block.");
        int shift = leastSignificantBitFirst ? bitIndex : 7 - bitIndex;
        int bit = (BclCompat.ReadAt(source,byteIndex) >> shift) & 1;
        if (++bitIndex == 8)
        {
            byteIndex++;
            bitIndex = 0;
        }
        return bit;
    }

    private void ReadEndOfLine(bool aligned, ref long remainingFillBits)
    {
        // T.4 permits variable-length zero fill before the 12-bit EOL. The
        // TIFF alignment flag requires the EOL's last bit to end the byte.
        for (int i = 0; i < 11; i++)
            if (ReadBit() != 0) throw new InvalidDataException("Invalid TIFF Group 3 end-of-line marker.");
        while (ReadBit() == 0)
            if (--remainingFillBits < 0) throw new InvalidDataException("Excess TIFF Group 3 fill bits.");
        if (aligned && bitIndex != 0)
            throw new InvalidDataException("Unaligned TIFF Group 3 end-of-line marker.");
    }

    private int ReadRun(bool black, int remaining)
    {
        var codes = black ? BlackCodes : WhiteCodes;
        int length = 0;
        while (true)
        {
            int prefix = 1, decoded = 0;
            for (int i = 0; i < MaximumCodeBits && decoded == 0; i++)
            {
                prefix = (prefix << 1) | ReadBit();
                decoded = codes[prefix];
            }
            int run = decoded - 1;
            if (run < 0 || run > remaining - length)
                throw new InvalidDataException("Invalid TIFF fax run length.");
            length += run;
            if (run < 64) return length;
        }
    }

    private void DecodeRuns(Span<byte> line, int width)
    {
        int x = 0;
        bool black = false;
        while (x < width)
        {
            int run = ReadRun(black, width - x);
            if (run == 0 && (x != 0 || black))
                throw new InvalidDataException("Unexpected empty TIFF fax run.");
            if (black) PaintBlack(line, x, x + run);
            x += run;
            black = !black;
        }
    }

    private void DecodeChanges(Span<byte> line, ReadOnlySpan<byte> reference, int width)
    {
        int x = 0, whiteChange = -1, blackChange = -1;
        bool black = false, first = true;
        while (x < width)
        {
            int mode = ReadMode();
            int end;
            if (mode == Horizontal)
            {
                int middle = x + ReadRun(black, width - x);
                end = middle + ReadRun(!black, width - middle);
                if ((!first && middle == x) || (middle == end && end != width))
                    throw new InvalidDataException("Unexpected empty TIFF fax horizontal run.");
                if (black) PaintBlack(line, x, middle);
                else PaintBlack(line, middle, end);
            }
            else
            {
                // b1 is the next reference change to the opposite color. The two
                // cursors advance monotonically even when the coding color flips.
                int start = first ? 0 : x + 1;
                ref int change = ref (black ? ref whiteChange : ref blackChange);
                if (change < start) change = FindChange(reference, start, width, !black);
                end = mode == Pass ? FindRunEnd(reference, change, width, !black) : change + mode;
                if (end < x || (end == x && (!first || mode == Pass)) || end > width)
                    throw new InvalidDataException("Invalid TIFF fax changing element.");
                if (black) PaintBlack(line, x, end);
                if (mode != Pass) black = !black;
            }
            x = end;
            first = false;
        }
    }

    private int ReadMode()
    {
        if (ReadBit() == 1) return 0;
        if (ReadBit() == 1) return ReadBit() == 1 ? 1 : -1;
        if (ReadBit() == 1) return Horizontal;
        if (ReadBit() == 1) return Pass;
        if (ReadBit() == 1) return ReadBit() == 1 ? 2 : -2;
        if (ReadBit() == 1) return ReadBit() == 1 ? 3 : -3;
        throw new InvalidDataException("Invalid or unsupported TIFF fax mode.");
    }

    private static int FindChange(ReadOnlySpan<byte> reference, int start, int width, bool toBlack)
    {
        if (reference.IsEmpty) return width; // Group 4 starts with an all-white reference row.
        bool previous = start > 0 && IsBlack(reference, start - 1);
        if (previous == toBlack) start = FindRunEnd(reference, start, width, toBlack);
        return FindRunEnd(reference, start, width, !toBlack);
    }

    private static int FindRunEnd(ReadOnlySpan<byte> line, int from, int width, bool black)
    {
        while (from < width && IsBlack(line, from) == black) from++;
        return from;
    }

    private static bool IsBlack(ReadOnlySpan<byte> line, int x) =>
        (BclCompat.ReadAt(line,x / 8) & (0x80 >> (x % 8))) != 0;

    private static void PaintBlack(Span<byte> line, int start, int end)
    {
        if (start == end) return;
        int first = start / 8, last = (end - 1) / 8;
        int startMask = 0xff >> (start % 8), endMask = 0xff << (7 - (end - 1) % 8);
        if (first == last)
        {
            line[first] |= (byte)(startMask & endMask);
            return;
        }
        line[first] |= (byte)startMask;
        line[(first + 1)..last].Fill(0xff);
        line[last] |= (byte)endMask;
    }
}
