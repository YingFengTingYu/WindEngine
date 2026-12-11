// BasisLZ entropy decoder adapted from TextureCompressor (MIT, YingFengTingYu).
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using WindEngine.Assets.Decoding.Bitmaps;
using WindEngine.Assets.Decoding.Codecs;
using WindEngine.Assets.Decoding.Colors;

namespace WindEngine.Assets;

internal static partial class Etc1sTranscoder
{
    internal static void Transcode(string target, ResourcePayload source, AssetMip[] levels, Span<byte> output)
    {
        var decoder = new BasisEtc1sBitstreamDecoder();
        var alphaTable = target == "etc2-rgba" ? new EacEntry[256] : null;
        var container = source.Bytes.Span;
        byte[] scratch = null;
        Span<byte> alpha = stackalloc byte[8];
        for (int i = 0; i < levels.Length; i++)
        {
            var input = source.Texture.Mips[i];
            var payload = BasisContainer.Etc1s(container, container.Slice((int)input.Offset, input.Length), i);
            if (i == 0) Initialize(decoder, payload);
            var level = levels[i];
            var dest = output.Slice((int)level.Offset, level.Length);
            int columns = (level.Width + 3) / 4, rows = (level.Height + 3) / 4;
            if (target == "etc1")
            {
                decoder.Unpack(payload.RgbSliceData, columns, rows, dest, 8, 0);
                continue;
            }
            if (target == "rgba8888")
            {
                DecodePixels(decoder, payload, level, dest, ref scratch);
                continue;
            }

            if (target is "pvrtc2-4" or "pvrtc2-4-rgb" or "atc-rgb" or "atc-rgba-interpolated" or "fxt1-rgb")
            {
                TranscodeLegacy(target, decoder, payload, columns, rows, dest);
                continue;
            }
            if (target is not ("bc3" or "etc2-rgba"))
            {
                TranscodeAdditional(target, decoder, payload, columns, rows, dest);
                continue;
            }

            // Unpack the codebook entries into 8-byte slots. BC3 remaps the
            // four palette colors and selectors without materializing RGBA pixels.
            decoder.Unpack(payload.RgbSliceData, columns, rows, dest, 16, 8);
            if (target == "bc3")
            {
                TranscodeBc3Alpha(decoder, payload, columns, rows, dest);
                for (int at = 8; at < dest.Length; at += 16)
                    TranscodeBc3Color(dest.Slice(at, 8));
                continue;
            }
            if (payload.AlphaSliceData.IsEmpty)
            {
                for (int at = 0; at < dest.Length; at += 16)
                {
                    dest.Slice(at, 8).Clear();
                    dest[at] = 255;
                }
                continue;
            }
            decoder.Unpack(payload.AlphaSliceData, columns, rows, dest, 16, 0);
            for (int at = 0; at < dest.Length; at += 16)
            {
                var block = dest.Slice(at, 8);
                block.CopyTo(alpha);
                TranscodeAlpha(alpha, block, alphaTable);
            }
        }
    }

    internal static void DecodeMip(ReadOnlySpan<byte> container, ReadOnlySpan<byte> bytes, AssetMip mip,
        int level, Span<byte> output)
    {
        var payload = BasisContainer.Etc1s(container, bytes, level);
        var decoder = new BasisEtc1sBitstreamDecoder();
        Initialize(decoder, payload);
        byte[] scratch = null;
        DecodePixels(decoder, payload, mip, output, ref scratch);
    }

    private static void Initialize(BasisEtc1sBitstreamDecoder decoder, BasisContainer.Etc1sPayload payload)
    {
        decoder.DecodePalettes(payload.EndpointCount, payload.EndpointData, payload.SelectorCount, payload.SelectorData);
        decoder.DecodeTables(payload.TablesData);
    }

    private static void DecodePixels(BasisEtc1sBitstreamDecoder decoder, BasisContainer.Etc1sPayload payload,
        AssetMip level, Span<byte> dest, ref byte[] scratch)
    {
        int columns = (level.Width + 3) / 4, rows = (level.Height + 3) / 4;
        int stride = payload.AlphaSliceData.IsEmpty ? 8 : 16;
        int size = checked(columns * rows * stride);
        if (scratch == null || scratch.Length < size) scratch = GC.AllocateUninitializedArray<byte>(size);
        var blocks = scratch.AsSpan(0, size);
        decoder.Unpack(payload.RgbSliceData, columns, rows, blocks, stride, 0);
        if (stride == 16) decoder.Unpack(payload.AlphaSliceData, columns, rows, blocks, stride, 8);
        var etc = new EtcTextureCoder(AssetTextureCodec.Format("etc1"));
        Span<Rgba8UNorm> rgb = stackalloc Rgba8UNorm[16], alpha = stackalloc Rgba8UNorm[16];
        var rgbView = new BitmapView<Rgba8UNorm>(rgb, 4, 4);
        var alphaView = new BitmapView<Rgba8UNorm>(alpha, 4, 4);
        for (int y = 0; y < level.Height; y += 4)
            for (int x = 0; x < level.Width; x += 4)
            {
                int index = (y / 4 * columns + x / 4) * stride;
                etc.Decode(blocks.Slice(index, 8), rgbView, 8);
                if (stride == 16)
                {
                    etc.Decode(blocks.Slice(index + 8, 8), alphaView, 8);
                    for (int i = 0; i < 16; i++) rgb[i].Alpha = alpha[i].Green;
                }
                int rowBytes = Math.Min(4, level.Width - x) * 4;
                for (int row = 0; row < Math.Min(4, level.Height - y); row++)
                    MemoryMarshal.AsBytes(rgb.Slice(row * 4, 4))[..rowBytes]
                        .CopyTo(dest[(((y + row) * level.Width + x) * 4)..]);
            }
    }

    private readonly record struct EacEntry(byte Base, byte ScaleTable, ushort Map);
    private static ReadOnlySpan<int> EacModifiers =>
    [
        -3, -6, -9, -15, 2, 5, 8, 14,
        -3, -7, -10, -13, 2, 6, 9, 12,
        -2, -5, -8, -13, 1, 4, 7, 12,
        -2, -4, -6, -13, 1, 3, 5, 12,
        -3, -6, -8, -12, 2, 5, 7, 11,
        -3, -7, -9, -11, 2, 6, 8, 10,
        -4, -7, -8, -11, 3, 6, 7, 10,
        -3, -5, -8, -11, 2, 4, 7, 10,
        -2, -6, -8, -10, 1, 5, 7, 9,
        -2, -5, -8, -10, 1, 4, 7, 9,
        -2, -4, -8, -10, 1, 3, 7, 9,
        -2, -5, -7, -10, 1, 4, 6, 9,
        -3, -4, -7, -10, 2, 3, 6, 9,
        -1, -2, -3, -10, 0, 1, 2, 9,
        -4, -6, -8, -9, 3, 5, 7, 8,
        -3, -5, -7, -9, 2, 4, 6, 8
    ];
    private static ReadOnlySpan<int> EtcModifiers =>
        [-8,-2,2,8,-17,-5,5,17,-29,-9,9,29,-42,-13,13,42,-60,-18,18,60,-80,-24,24,80,-106,-33,33,106,-183,-47,47,183];

    private static void TranscodeAlpha(ReadOnlySpan<byte> input, Span<byte> output, EacEntry[] cache)
    {
        int green = input[1] >> 3, intensity = input[3] >> 5, key = green * 8 + intensity;
        ref var entry = ref cache[key];
        if (entry.ScaleTable == 0)
        {
            int center = (green << 3) | (green >> 2), best = int.MaxValue;
            // Only four palette values occur in an ETC1S endpoint.
            for (int table = 0; table < 16; table++)
                for (int scale = 1; scale <= 15; scale++)
                {
                    int error = 0, map = 0;
                    for (int code = 0; code < 4; code++)
                    {
                        int selector = code < 2 ? code+2 : 3-code;
                        int value = Math.Clamp(center + EtcModifiers[intensity*4+selector],0,255);
                        int distance = int.MaxValue, closest = 0;
                        for (int k = 0; k < 8; k++)
                        {
                            int d = Math.Abs(Math.Clamp(center+EacModifiers[table*8+k]*scale,0,255)-value);
                            if (d < distance) { distance = d; closest = k; }
                        }
                        error += distance*distance;
                        map |= closest << (code*3);
                    }
                    if (error < best) { best = error; entry = new((byte)center,(byte)(scale*16+table),(ushort)map); }
                }
        }
        uint bits = BinaryPrimitives.ReadUInt32BigEndian(input[4..]);
        ulong encoded = (ulong)entry.Base << 56 | (ulong)entry.ScaleTable << 48;
        for (int i = 0; i < 16; i++)
        {
            int code = (int)((bits >> i & 1) | ((bits >> (16+i) & 1) << 1));
            encoded |= (ulong)((entry.Map >> (3*code)) & 7) << (45-3*i);
        }
        BinaryPrimitives.WriteUInt64BigEndian(output, encoded);
    }

    private sealed class BasisEtc1sBitstreamDecoder
    {
        private const int Color5Pal0PrevHigh = 9;
        private const int Color5Pal1PrevHigh = 21;
        private const int EndpointPredTotalSymbols = (4 * 4 * 4 * 4) + 1;
        private const int EndpointPredRepeatLastSymbol = EndpointPredTotalSymbols - 1;
        private const int EndpointPredMinRepeatCount = 3;
        private const int EndpointPredCountVlcBits = 4;
        private const int ConditionalReplenishmentEndpointPredIndex = 2;
        private const int SelectorHistoryBufferRleCountThreshold = 3;
        private const int SelectorHistoryBufferRleCountTotal = 1 << 6;

        private readonly List<BasisEtc1sEndpoint> _endpoints = [];
        private readonly List<BasisEtc1sSelector> _selectors = [];
        private readonly BasisHuffmanDecodingTable _endpointPredModel = new();
        private readonly BasisHuffmanDecodingTable _deltaEndpointModel = new();
        private readonly BasisHuffmanDecodingTable _selectorModel = new();
        private readonly BasisHuffmanDecodingTable _selectorHistoryBufferRleModel = new();

        private int _selectorHistoryBufferSize;

        public void DecodePalettes(
            int endpointCount,
            ReadOnlySpan<byte> endpointData,
            int selectorCount,
            ReadOnlySpan<byte> selectorData)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(endpointCount);
            ArgumentOutOfRangeException.ThrowIfNegative(selectorCount);

            var endpointDecoder = new BasisBitwiseDecoder(endpointData);
            var color5DeltaModel0 = endpointDecoder.ReadHuffmanTable();
            var color5DeltaModel1 = endpointDecoder.ReadHuffmanTable();
            var color5DeltaModel2 = endpointDecoder.ReadHuffmanTable();
            var intensityDeltaModel = endpointDecoder.ReadHuffmanTable();

            if (!color5DeltaModel0.IsValid || !color5DeltaModel1.IsValid || !color5DeltaModel2.IsValid || !intensityDeltaModel.IsValid)
            {
                throw new InvalidDataException("Basis ETC1S endpoint codebook contains an invalid Huffman model.");
            }

            var endpointsAreGrayscale = endpointDecoder.GetBits(1) != 0;
            _endpoints.Clear();
            _endpoints.Capacity = Math.Max(_endpoints.Capacity, endpointCount);

            Span<byte> previousColor5 = [16, 16, 16];
            var previousIntensity = 0;
            for (var i = 0; i < endpointCount; i++)
            {
                var intensityDelta = endpointDecoder.DecodeHuffman(intensityDeltaModel);
                var intensity = (intensityDelta + previousIntensity) & 7;
                previousIntensity = intensity;

                var red5 = (byte)0;
                var green5 = (byte)0;
                var blue5 = (byte)0;
                var componentCount = endpointsAreGrayscale ? 1 : 3;
                for (var component = 0; component < componentCount; component++)
                {
                    var model = previousColor5[component] <= Color5Pal0PrevHigh
                        ? color5DeltaModel0
                        : previousColor5[component] <= Color5Pal1PrevHigh
                            ? color5DeltaModel1
                            : color5DeltaModel2;

                    var delta = endpointDecoder.DecodeHuffman(model);
                    var value = (previousColor5[component] + delta) & 31;
                    switch (component)
                    {
                        case 0:
                            red5 = checked((byte)value);
                            break;
                        case 1:
                            green5 = checked((byte)value);
                            break;
                        case 2:
                            blue5 = checked((byte)value);
                            break;
                    }

                    previousColor5[component] = checked((byte)value);
                }

                if (endpointsAreGrayscale)
                {
                    green5 = red5;
                    blue5 = red5;
                }

                _endpoints.Add(new BasisEtc1sEndpoint(red5, green5, blue5, checked((byte)intensity)));
            }

            var selectorDecoder = new BasisBitwiseDecoder(selectorData);
            _selectors.Clear();
            _selectors.Capacity = Math.Max(_selectors.Capacity, selectorCount);

            var reservedSelectorHeaderBits = selectorDecoder.GetBits(2);
            if (reservedSelectorHeaderBits != 0)
            {
                throw new InvalidDataException("Basis ETC1S selector codebook reserved header bits must be zero.");
            }

            var usesRawEncoding = selectorDecoder.GetBits(1) != 0;
            if (usesRawEncoding)
            {
                Span<byte> rows = stackalloc byte[4];
                for (var i = 0; i < selectorCount; i++)
                {
                    for (var row = 0; row < 4; row++)
                    {
                        rows[row] = checked((byte)selectorDecoder.GetBits(8));
                    }

                    _selectors.Add(BasisEtc1sSelector.FromRows(rows));
                }

                return;
            }

            var deltaSelectorModel = selectorDecoder.ReadHuffmanTable();
            if (selectorCount > 1 && !deltaSelectorModel.IsValid)
            {
                throw new InvalidDataException("Basis ETC1S selector codebook contains an invalid Huffman model.");
            }

            Span<byte> previousRows = [0, 0, 0, 0];
            Span<byte> currentRows = stackalloc byte[4];
            for (var i = 0; i < selectorCount; i++)
            {
                if (i == 0)
                {
                    for (var row = 0; row < 4; row++)
                    {
                        currentRows[row] = checked((byte)selectorDecoder.GetBits(8));
                        previousRows[row] = currentRows[row];
                    }
                }
                else
                {
                    for (var row = 0; row < 4; row++)
                    {
                        var deltaRow = selectorDecoder.DecodeHuffman(deltaSelectorModel);
                        currentRows[row] = checked((byte)(deltaRow ^ previousRows[row]));
                        previousRows[row] = currentRows[row];
                    }
                }

                _selectors.Add(BasisEtc1sSelector.FromRows(currentRows));
            }
        }

        public void DecodeTables(ReadOnlySpan<byte> tableData)
        {
            var decoder = new BasisBitwiseDecoder(tableData);
            decoder.ReadHuffmanTable(_endpointPredModel);
            if (!_endpointPredModel.IsValid)
            {
                throw new InvalidDataException("Basis ETC1S endpoint predictor Huffman model is invalid.");
            }

            decoder.ReadHuffmanTable(_deltaEndpointModel);
            if (!_deltaEndpointModel.IsValid)
            {
                throw new InvalidDataException("Basis ETC1S endpoint delta Huffman model is invalid.");
            }

            decoder.ReadHuffmanTable(_selectorModel);
            if (!_selectorModel.IsValid)
            {
                throw new InvalidDataException("Basis ETC1S selector Huffman model is invalid.");
            }

            decoder.ReadHuffmanTable(_selectorHistoryBufferRleModel);
            if (!_selectorHistoryBufferRleModel.IsValid)
            {
                throw new InvalidDataException("Basis ETC1S selector history RLE Huffman model is invalid.");
            }

            _selectorHistoryBufferSize = decoder.GetBits(13);
            if (_selectorHistoryBufferSize <= 0)
            {
                throw new InvalidDataException("Basis ETC1S selector history buffer size must be positive.");
            }
        }

        public void Unpack(ReadOnlySpan<byte> imageData, int blockCountX, int blockCountY, Span<byte> destination, int stride, int field)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockCountX);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(blockCountY);
            if (_endpoints.Count == 0 || _selectors.Count == 0)
            {
                throw new InvalidOperationException("Basis ETC1S palettes must be decoded before slice data.");
            }

            if (_selectorHistoryBufferSize <= 0)
            {
                throw new InvalidOperationException("Basis ETC1S Huffman tables must be decoded before slice data.");
            }

            var decoder = new BasisBitwiseDecoder(imageData);
            var selectorHistory = new BasisApproximateMoveToFront(_selectorHistoryBufferSize);
            var selectorRleCount = 0;
            var endpointPredRows = new BasisEtc1sEndpointPredictionRow[2, blockCountX];
            var previousEndpointPredSymbol = 0;
            var endpointPredRepeatCount = 0;
            var previousEndpointIndex = 0;
            var selectorHistoryFirstSymbolIndex = _selectors.Count;
            var selectorHistoryRleSymbolIndex = _selectorHistoryBufferSize + selectorHistoryFirstSymbolIndex;


            for (var blockY = 0; blockY < blockCountY; blockY++)
            {
                var currentPredictionRow = blockY & 1;
                var currentPredBits = 0;

                for (var blockX = 0; blockX < blockCountX; blockX++)
                {
                    if ((blockX & 1) == 0)
                    {
                        if ((blockY & 1) == 0)
                        {
                            if (endpointPredRepeatCount > 0)
                            {
                                endpointPredRepeatCount--;
                                currentPredBits = previousEndpointPredSymbol;
                            }
                            else
                            {
                                currentPredBits = decoder.DecodeHuffman(_endpointPredModel);
                                if (currentPredBits == EndpointPredRepeatLastSymbol)
                                {
                                    endpointPredRepeatCount = decoder.DecodeVlc(EndpointPredCountVlcBits) + EndpointPredMinRepeatCount - 1;
                                    currentPredBits = previousEndpointPredSymbol;
                                }
                                else
                                {
                                    previousEndpointPredSymbol = currentPredBits;
                                }
                            }

                            endpointPredRows[currentPredictionRow ^ 1, blockX].PredictionBits = currentPredBits >> 4;
                        }
                        else
                        {
                            currentPredBits = endpointPredRows[currentPredictionRow, blockX].PredictionBits;
                        }
                    }

                    var prediction = currentPredBits & 3;
                    currentPredBits >>= 2;

                    int endpointIndex;
                    var selectorIndex = 0;
                    switch (prediction)
                    {
                        case 0:
                            if (blockX == 0)
                            {
                                throw new InvalidDataException("Basis ETC1S endpoint stream used a left predictor on the left edge.");
                            }

                            endpointIndex = previousEndpointIndex;
                            break;
                        case 1:
                            if (blockY == 0)
                            {
                                throw new InvalidDataException("Basis ETC1S endpoint stream used an upper predictor on the top edge.");
                            }

                            endpointIndex = endpointPredRows[currentPredictionRow ^ 1, blockX].EndpointIndex;
                            break;
                        case ConditionalReplenishmentEndpointPredIndex:
                            if (blockX == 0 || blockY == 0)
                            {
                                throw new InvalidDataException("Basis ETC1S endpoint stream used an upper-left predictor on an image edge.");
                            }

                            endpointIndex = endpointPredRows[currentPredictionRow ^ 1, blockX - 1].EndpointIndex;
                            break;
                        default:
                            var deltaSymbol = decoder.DecodeHuffman(_deltaEndpointModel);
                            endpointIndex = deltaSymbol + previousEndpointIndex;
                            if (endpointIndex >= _endpoints.Count)
                            {
                                endpointIndex -= _endpoints.Count;
                            }

                            break;
                    }

                    endpointPredRows[currentPredictionRow, blockX].EndpointIndex = endpointIndex;
                    previousEndpointIndex = endpointIndex;

                    int selectorSymbol;
                    if (selectorRleCount > 0)
                    {
                        selectorRleCount--;
                        selectorSymbol = _selectors.Count;
                    }
                    else
                    {
                        selectorSymbol = decoder.DecodeHuffman(_selectorModel);
                        if (selectorSymbol == selectorHistoryRleSymbolIndex)
                        {
                            var runSymbol = decoder.DecodeHuffman(_selectorHistoryBufferRleModel);
                            selectorRleCount = runSymbol == SelectorHistoryBufferRleCountTotal - 1
                                ? decoder.DecodeVlc(7) + SelectorHistoryBufferRleCountThreshold
                                : runSymbol + SelectorHistoryBufferRleCountThreshold;
                            if (selectorRleCount > blockCountX * blockCountY)
                            {
                                throw new InvalidDataException("Basis ETC1S selector history RLE count is invalid.");
                            }

                            selectorSymbol = _selectors.Count;
                            selectorRleCount--;
                        }
                    }

                    if (selectorSymbol >= _selectors.Count)
                    {
                        var historyBufferIndex = selectorSymbol - _selectors.Count;
                        if (historyBufferIndex >= selectorHistory.Count)
                        {
                            throw new InvalidDataException("Basis ETC1S selector history index is invalid.");
                        }

                        selectorIndex = selectorHistory[historyBufferIndex];
                        if (historyBufferIndex != 0)
                        {
                            selectorHistory.Use(historyBufferIndex);
                        }
                    }
                    else
                    {
                        selectorIndex = selectorSymbol;
                        selectorHistory.Add(selectorIndex);
                    }

                    if ((uint)endpointIndex >= (uint)_endpoints.Count || (uint)selectorIndex >= (uint)_selectors.Count)
                    {
                        throw new InvalidDataException("Basis ETC1S block references an endpoint or selector outside its codebook.");
                    }

                    var ep = _endpoints[endpointIndex];
                    var block = destination.Slice((blockY * blockCountX + blockX) * stride + field, 8);
                    block[0] = (byte)(ep.Red5 << 3);
                    block[1] = (byte)(ep.Green5 << 3);
                    block[2] = (byte)(ep.Blue5 << 3);
                    block[3] = (byte)((ep.Intensity << 5) | (ep.Intensity << 2) | 2);
                    BinaryPrimitives.WriteUInt32BigEndian(block[4..], _selectors[selectorIndex].Bits);
                }
            }
        }

        private readonly record struct BasisEtc1sEndpoint(byte Red5, byte Green5, byte Blue5, byte Intensity);

        private struct BasisEtc1sEndpointPredictionRow
        {
            public int PredictionBits;
            public int EndpointIndex;
        }

        private readonly record struct BasisEtc1sSelector(uint Bits)
        {
            public static BasisEtc1sSelector FromRows(ReadOnlySpan<byte> rows)
            {
                uint bits = 0;
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int value = (rows[y] >> (2*x)) & 3;
                        uint selector = (uint)(value < 2 ? 3 - value : value - 2);
                        int shift = x * 4 + y;
                        bits |= ((selector & 1) << shift) | ((selector >> 1) << (16 + shift));
                    }
                return new(bits);
            }
        }
    }

    private ref struct BasisBitwiseDecoder
    {
        private readonly ReadOnlySpan<byte> _source;
        private int _byteOffset;
        private uint _bitBuffer;
        private int _bitBufferSize;

        public BasisBitwiseDecoder(ReadOnlySpan<byte> source)
        {
            _source = source;
        }

        public uint PeekBits(int bitCount)
        {
            if (bitCount == 0)
            {
                return 0;
            }

            if ((uint)bitCount > 25)
            {
                throw new ArgumentOutOfRangeException(nameof(bitCount));
            }

            while (_bitBufferSize < bitCount)
            {
                var next = _byteOffset < _source.Length ? _source[_byteOffset++] : 0;
                _bitBuffer |= (uint)(next << _bitBufferSize);
                _bitBufferSize += 8;
            }

            return _bitBuffer & ((1u << bitCount) - 1);
        }

        public void RemoveBits(int bitCount)
        {
            if (bitCount > _bitBufferSize)
            {
                throw new InvalidDataException("Basis bitstream attempted to remove more bits than were buffered.");
            }

            _bitBuffer >>= bitCount;
            _bitBufferSize -= bitCount;
        }

        public int GetBits(int bitCount)
        {
            if (bitCount > 25)
            {
                if (bitCount > 32)
                {
                    throw new ArgumentOutOfRangeException(nameof(bitCount));
                }

                var low = PeekBits(25);
                RemoveBits(25);
                var remaining = bitCount - 25;
                var high = PeekBits(remaining);
                RemoveBits(remaining);
                return checked((int)(low | (high << 25)));
            }

            var bits = PeekBits(bitCount);
            RemoveBits(bitCount);
            return checked((int)bits);
        }

        public int DecodeVlc(int chunkBits)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(chunkBits);
            var chunkSize = 1 << chunkBits;
            var chunkMask = chunkSize - 1;
            var value = 0;
            var offset = 0;

            while (true)
            {
                var symbol = GetBits(chunkBits + 1);
                value |= (symbol & chunkMask) << offset;
                offset += chunkBits;
                if ((symbol & chunkSize) == 0)
                {
                    return value;
                }

                if (offset >= 32)
                {
                    throw new InvalidDataException("Basis VLC value exceeded 32 bits.");
                }
            }
        }

        public int DecodeHuffman(BasisHuffmanDecodingTable table) => table.Decode(ref this);

        public BasisHuffmanDecodingTable ReadHuffmanTable()
        {
            var table = new BasisHuffmanDecodingTable();
            ReadHuffmanTable(table);
            return table;
        }

        public void ReadHuffmanTable(BasisHuffmanDecodingTable table)
        {
            table.Clear();
            var totalUsedSymbols = GetBits(BasisHuffmanDecodingTable.MaxSymbolsLog2);
            if (totalUsedSymbols == 0)
            {
                return;
            }

            if (totalUsedSymbols > BasisHuffmanDecodingTable.MaxSymbols)
            {
                throw new InvalidDataException("Basis Huffman table has too many symbols.");
            }

            Span<byte> codeLengthCodeSizes = stackalloc byte[BasisHuffmanDecodingTable.TotalCodeLengthCodes];
            var codeLengthCodeCount = GetBits(5);
            if (codeLengthCodeCount < 1 || codeLengthCodeCount > BasisHuffmanDecodingTable.TotalCodeLengthCodes)
            {
                throw new InvalidDataException("Basis Huffman table has an invalid code-length code count.");
            }

            for (var i = 0; i < codeLengthCodeCount; i++)
            {
                codeLengthCodeSizes[BasisHuffmanDecodingTable.SortedCodeLengthCodes[i]] = checked((byte)GetBits(3));
            }

            var codeLengthTable = new BasisHuffmanDecodingTable();
            codeLengthTable.Initialize(codeLengthCodeSizes);
            if (!codeLengthTable.IsValid)
            {
                throw new InvalidDataException("Basis Huffman table has an invalid code-length Huffman model.");
            }

            var codeSizes = new byte[totalUsedSymbols];
            var current = 0;
            while (current < totalUsedSymbols)
            {
                var code = DecodeHuffman(codeLengthTable);
                switch (code)
                {
                    case <= 16:
                        codeSizes[current++] = checked((byte)code);
                        break;
                    case BasisHuffmanDecodingTable.SmallZeroRunCode:
                        current += GetBits(BasisHuffmanDecodingTable.SmallZeroRunExtraBits) + BasisHuffmanDecodingTable.SmallZeroRunSizeMin;
                        break;
                    case BasisHuffmanDecodingTable.BigZeroRunCode:
                        current += GetBits(BasisHuffmanDecodingTable.BigZeroRunExtraBits) + BasisHuffmanDecodingTable.BigZeroRunSizeMin;
                        break;
                    default:
                        if (current == 0)
                        {
                            throw new InvalidDataException("Basis Huffman repeat run has no previous code length.");
                        }

                        var runLength = code == BasisHuffmanDecodingTable.SmallRepeatCode
                            ? GetBits(BasisHuffmanDecodingTable.SmallRepeatExtraBits) + BasisHuffmanDecodingTable.SmallRepeatSizeMin
                            : GetBits(BasisHuffmanDecodingTable.BigRepeatExtraBits) + BasisHuffmanDecodingTable.BigRepeatSizeMin;
                        var previous = codeSizes[current - 1];
                        if (previous == 0)
                        {
                            throw new InvalidDataException("Basis Huffman repeat run attempted to repeat a zero code length.");
                        }

                        do
                        {
                            if (current >= totalUsedSymbols)
                            {
                                throw new InvalidDataException("Basis Huffman repeat run exceeded symbol count.");
                            }

                            codeSizes[current++] = previous;
                        }
                        while (--runLength > 0);
                        break;
                }

                if (current > totalUsedSymbols)
                {
                    throw new InvalidDataException("Basis Huffman zero run exceeded symbol count.");
                }
            }

            table.Initialize(codeSizes);
        }
    }

    private sealed class BasisHuffmanDecodingTable
    {
        public const int MaxSupportedInternalCodeSize = 31;
        public const int MaxSymbolsLog2 = 14;
        public const int MaxSymbols = 1 << MaxSymbolsLog2;
        public const int TotalCodeLengthCodes = 21;
        public const int SmallZeroRunSizeMin = 3;
        public const int SmallZeroRunExtraBits = 3;
        public const int BigZeroRunSizeMin = 11;
        public const int BigZeroRunExtraBits = 7;
        public const int SmallRepeatSizeMin = 3;
        public const int SmallRepeatExtraBits = 2;
        public const int BigRepeatSizeMin = 7;
        public const int BigRepeatExtraBits = 7;
        public const int SmallZeroRunCode = 17;
        public const int BigZeroRunCode = 18;
        public const int SmallRepeatCode = 19;
        public const int BigRepeatCode = 20;

        public static ReadOnlySpan<byte> SortedCodeLengthCodes =>
        [
            SmallZeroRunCode, BigZeroRunCode, SmallRepeatCode, BigRepeatCode,
            0, 8, 7, 9, 6, 0x0a, 5, 0x0b, 4, 0x0c, 3, 0x0d, 2, 0x0e, 1, 0x0f, 0x10
        ];

        private readonly Dictionary<(int Length, int Code), int> _symbols = [];
        private int _maxCodeSize;

        public bool IsValid => _symbols.Count > 0;

        public void Clear()
        {
            _symbols.Clear();
            _maxCodeSize = 0;
        }

        public void Initialize(ReadOnlySpan<byte> codeSizes)
        {
            Clear();
            if (codeSizes.Length == 0)
            {
                return;
            }

            Span<int> symbolsUsingCodeSize = stackalloc int[MaxSupportedInternalCodeSize + 1];
            for (var i = 0; i < codeSizes.Length; i++)
            {
                if (codeSizes[i] > MaxSupportedInternalCodeSize)
                {
                    throw new InvalidDataException("Basis Huffman code size exceeds the supported maximum.");
                }

                symbolsUsingCodeSize[codeSizes[i]]++;
            }

            Span<int> nextCode = stackalloc int[MaxSupportedInternalCodeSize + 1];
            nextCode[0] = 0;
            nextCode[1] = 0;

            var usedSymbols = 0;
            var total = 0;
            for (var i = 1; i < MaxSupportedInternalCodeSize; i++)
            {
                usedSymbols += symbolsUsingCodeSize[i];
                total = (total + symbolsUsingCodeSize[i]) << 1;
                nextCode[i + 1] = total;
            }

            if ((1u << MaxSupportedInternalCodeSize) != (uint)total && usedSymbols != 1)
            {
                throw new InvalidDataException("Basis Huffman code lengths do not form a complete prefix code.");
            }

            for (var symbol = 0; symbol < codeSizes.Length; symbol++)
            {
                var codeSize = codeSizes[symbol];
                if (codeSize == 0)
                {
                    continue;
                }

                var currentCode = nextCode[codeSize]++;
                var reversedCode = 0;
                for (var bit = codeSize; bit > 0; bit--, currentCode >>= 1)
                {
                    reversedCode = (reversedCode << 1) | (currentCode & 1);
                }

                if (!_symbols.TryAdd((codeSize, reversedCode), symbol))
                {
                    throw new InvalidDataException("Basis Huffman code lengths produced a duplicate code.");
                }

                _maxCodeSize = Math.Max(_maxCodeSize, codeSize);
            }
        }

        public int Decode(ref BasisBitwiseDecoder decoder)
        {
            if (!IsValid)
            {
                throw new InvalidDataException("Basis Huffman model is empty.");
            }

            var code = 0;
            for (var length = 1; length <= _maxCodeSize; length++)
            {
                code |= decoder.GetBits(1) << (length - 1);
                if (_symbols.TryGetValue((length, code), out var symbol))
                {
                    return symbol;
                }
            }

            throw new InvalidDataException("Basis Huffman stream contains an invalid code.");
        }
    }

    private sealed class BasisApproximateMoveToFront
    {
        private readonly int[] _values;
        private int _rover;

        public BasisApproximateMoveToFront(int count)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
            _values = new int[count];
            _rover = count / 2;
        }

        public int Count => _values.Length;

        public int this[int index] => _values[index];

        public void Add(int value)
        {
            _values[_rover++] = value;
            if (_rover == _values.Length)
            {
                _rover = _values.Length / 2;
            }
        }

        public void Use(int index)
        {
            if (index == 0)
            {
                return;
            }

            (_values[index / 2], _values[index]) = (_values[index], _values[index / 2]);
        }
    }

}
