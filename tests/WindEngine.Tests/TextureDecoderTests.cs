using System.Security.Cryptography;
using WindEngine.Textures;
using WindEngine.Textures.Cache;
using WindEngine.Textures.Decoding;
using WindEngine.Textures.Layout;

internal static class TextureDecoderTests
{
    // Generated against 7e33e093. Keep dimensions, generator and byte order independent of the encoder.
    internal static void Run()
    {
        (string Name, string Hash)[] golden =
        [
            ("rgba8888", "FC028B20B82F2B885C350ACCB531EA853CE1C2BA25520F0406EDEB8D1AAB24B4"),
            ("bgra8888", "A39EAC3A0F34F253340A724F2FB000D66D18E7326D9E61023D71FA8797F57988"),
            ("rgba4444", "6E66AD10484EAF748C4942215666E698DD36BCF9B1E637F3450C4D1CA9C9D906"),
            ("rgba5551", "FD72CF7E32806698726DC9FE18B4DF3E4C77438C389149644A08817C8F9FCFF9"),
            ("rgb565", "DA09639DAB29DA7CB5FBB9F579041C71B1046E57FE5A90A61BAAE2AA6457C689"),
            ("bc1", "B34D469F58065FD0758A7E08474FF7D9B51516F49EFAEE9213BFF128B0CE573C"),
            ("bc2", "41C767763444ACAC153CE556FA9ED508A10AF9DE0EE547BC8D2A20EBCA4767E3"),
            ("bc3", "D9E96452B3E27A8A93F65446866AB9870D3E493864A91BC57277CD0361433A34"),
            ("bc4", "F83415BECE658709F50969C9F95BAC140AA70FEC02559A3F7C895D791227150E"),
            ("bc5", "974FE5800BCBFF47542D1B99C145F2022E982962CA2691F88108AF21BF64EF57"),
            ("bc6h-ufloat", "573DA7E6F65A1FB84BD22B4C81062E5324FA53FE96CD4D90697D5851B11D5D6B"),
            ("bc6h-sfloat", "D2A5FE59CAD49AE0FBB0E76829DA8B9EC30851B5F104EDD76ED5481ACE340417"),
            ("bc7", "F007B52BCE7024C21BEB5F0D65ADF0F9272D7BF4CFFA35E2447B73E015DA330C"),
            ("etc1", "4AA879AE7986AE90F9A1A4577849509D98104DBBF8302F99A6F1AE5DFB0996B1"),
            ("etc2-rgb", "D537E7E515434762E67EC9494AB2F2CD1EE0AEA49493D949D84AA55D79F204A3"),
            ("etc2-rgba1", "CCAF44C43E0ECB1C817F7F82D308CF5C09D6D04A9091706BC1316003E1746CC2"),
            ("etc2-rgba", "63D3863F30493EE45047E66CCB4B2517A71E3E26F8CF4AC4A21053465F8BB1B3"),
            ("eac-r11", "82C73518945EE5797C38D133E00083CB7CB96BC28C61AF4C510EAC0771DC008A"),
            ("eac-rg11", "C7CF8714635AFE2450434E85157B04A90B89B8CFEAB0E43F4D641981924E87BC"),
            ("atc-rgb", "9C85DF81F719775F8F969E297D360D078B9D8A34A3D34DFF793AC57AD6209BE0"),
            ("atc-rgba-explicit", "F550E5ECAAE4C849D66A1DAE7DEF4628670BA276D7920691833B667DF92CE779"),
            ("atc-rgba-interpolated", "6111E238B7D0DCE24837386EAB46DB9E7EE42A3750D8DDCA6C72689DBAC97CAA"),
            ("fxt1-rgb", "26EAB381B865D0DA9CFCD4E78DA5355BB91F1B19851C23B1AE3A7FE687F3FBE6"),
            ("pvrtc1-2-rgb", "A27885267BF636254FAD4A0CB5BF2931AAF5A52C048B5DD61E8DAFC9F605419B"),
            ("pvrtc1-2-rgba", "8D0F2A036CCABE732DFA7F9CC2973875F14BABF2EA97E3490382C208FDF2756A"),
            ("pvrtc1-4-rgb", "C3D7E81B95A41993A3C63D36BACBD0154E923C735A85631352B8D9DA1B753221"),
            ("pvrtc1-4", "972D18C12CE6AC9A726E12337928B123E5AB2CFBCEF29FD6A8FFDBE9C5BBEEB8"),
            ("pvrtc2-2", "8C0B87511DD96D11DF9F55956BA0EFF3E4CA07BDEFB3587BC0866A9D5E33D26E"),
            ("pvrtc2-4", "50D4F625E57961F5AC00427DF8596514469149230BB26B0B0F479E7BC6044CE2"),
            ("astc4x4", "CD2A492A47FEAB24A9BE577050C888A014FD2137E6F7EF6C1037CEC95A3E09D7"),
            ("astc5x4", "B5F82132392CEA277210F44A8336556F7C1B8E7E36607380BEFAAC38E538B8AF"),
            ("astc5x5", "33B88088D17704C3D9A3A1835B5444151246CC3B5A6F58CF8B3786A350BE016B"),
            ("astc6x5", "5B6DE3ED7397D99DBE010B493A7E925A273324788E770558ABA1BEEE8493867D"),
            ("astc6x6", "A25D9F314F95E58200016FD3680B6B00E53D7F924C13CD43DD242CF17B3F147C"),
            ("astc8x5", "EB62D06E6D97DE753F9D6877A06EEFF77CEBCC676DDE20095E1E5E54010B52A0"),
            ("astc8x6", "F87F22976A4259D8D8DBD030A2E833F273B5A6833017E9F64737AF9CD9A9B562"),
            ("astc8x8", "3FAC0069EA6434988492C7D0463CA4101E28338A8B6A1490894BA4433A50CA35"),
            ("astc10x5", "F1FC81F7B35B22284AAF825FD4340242F5B05ED9C80205A825EA457DE4974C1C"),
            ("astc10x6", "72854F809DAD2DF92A01786D8FC66BCF892B638393832260A36F1E74CC34AD09"),
            ("astc10x8", "A4F7C0063DEE1A4E0A09A7CF0602940A54B6B401AC52CAEE2D77403B3F38AD3B"),
            ("astc10x10", "766A6229EBE4B1631BF3C54076E53190AC43D02AEC716A163C78DF0B1461CA93"),
            ("astc12x10", "FDB455CB48AAEFC21A4DDDF3B6925124F0215E121D76B2319F0CE0E01A4C0C55"),
            ("astc12x12", "2C5ADAC33CF958CAA6F08D128B7755E1BB19390966401AC7FE5DCEA4D85D64DA"),
            ("astc4x4-hdr", "57F69587BAEFB43F69C6F41A7D24835DE50614D1059F348EA92BB309B2A7B042"),
            ("astc5x4-hdr", "00EDD3A4945802A270C6BF35D42F220FC4FF1E8F72220212B33F0FE6D039E325"),
            ("astc5x5-hdr", "8A6FFFD58F66E31A010FCFB1177E5F048A744E8E06B5B730E78E03446B9CCBC8"),
            ("astc6x5-hdr", "8EDC061B7BACE42BFF2953A331C1B24C95FF1918AF72504F86393E82CF252BEF"),
            ("astc6x6-hdr", "EB9F90334B29B81632652140BD16DC769692680DA88A5AAEFFC2A1E8E5D59F79"),
            ("astc8x5-hdr", "C0C6AAFD6EDA375ED616212C6EF1BADD554B20541F957A8C1ACF91A259975B59"),
            ("astc8x6-hdr", "5F6F53123A48FC4F7B630095CC2D54368105B1C62236BFAFA71FB66662B0EE2E"),
            ("astc8x8-hdr", "A111975DF2E9ACE5CAA32A18CAE77FFCB7E8A2ED6F88C5B8ADB59EC4BE9BC523"),
            ("astc10x5-hdr", "F0FFA0D2198C5B596E70255187B3E3261515EA526AE7E16DE1E913FEA6A8B3AB"),
            ("astc10x6-hdr", "E04A56F79D245423D1D1B4F579FFE158AABE7E28AAEC0CBF6CAC4E316536F69B"),
            ("astc10x8-hdr", "D4E50786998E26B08C72F07A1763C33BF6D5182CBF282325C5B616BF25C18D31"),
            ("astc10x10-hdr", "5D3ED5121E4E7E6B6F88DE2A2E829EF12E206DE4F845635722D0C102CF31A140"),
            ("astc12x10-hdr", "DF28551B37DDF503B0530BDBA0F0D8FC364A54AA37ABF2A6561319F41ADB09DA"),
            ("astc12x12-hdr", "D534312FD18CC6AD50CE40C9C4360CB8EB2314452F8BA2F456399A55BFE0E796"),
        ];
        foreach (var (name, expected) in golden)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (var (w,h) in new[] { (1,1), (1,8), (8,2), (32,16), (16,32), (3,5), (19,13), (67,49) })
            {
                if (name.StartsWith("pvrtc1-", StringComparison.Ordinal) && !System.Numerics.BitOperations.IsPow2(w)) continue;
                int size = TextureLayout.ByteCount(name, w, h);
                var mip = new AssetMip(w, h, 3, size, TextureLayout.Pitch(name, w));
                var input = new byte[size + 6];
                uint state = 0x5a7ef01d;
                for (int i = 0; i < input.Length; i++)
                {
                    state = unchecked(state * 1664525 + 1013904223);
                    input[i] = (byte)(state >> 24);
                }
                int length = w * h * 4;
                var result = new byte[length + 2];
                Array.Fill(result, (byte)0x5c);
                TextureDecoder.Decode(name, input, mip, 0, result.AsSpan(1));
                if (result[0] != 0x5c || result[^1] != 0x5c) throw new Exception($"Out-of-bounds write for {name}.");
                hash.AppendData(result.AsSpan(1, length));
            }
            if (Convert.ToHexString(hash.GetHashAndReset()) != expected)
                throw new Exception($"Changed decoded bytes for {name}.");
            CheckInvalidMip(name);
        }
        CheckPitchedRows();
        CheckChannels();
        CheckCacheIdentity();
        Reject<NotSupportedException>(() => TextureLayout.ByteCount("pvrtc2-4-rgb", 8, 8));
        Reject<NotSupportedException>(() => TextureLayout.ByteCount("pvrtc2-2-rgb", 8, 8));
        Reject<NotSupportedException>(() => TextureLayout.ByteCount("astc3x3x3", 8, 8));
        Reject<ArgumentException>(() => TextureLayout.ByteCount("pvrtc1-4", 7, 8));
        Reject<OverflowException>(() => TextureLayout.ByteCount("bc7", int.MaxValue, int.MaxValue));
    }

    private static void CheckInvalidMip(string name)
    {
        var mip = new AssetMip(8, 4, 0, TextureLayout.ByteCount(name, 8, 4), TextureLayout.Pitch(name, 8));
        var bytes = new byte[mip.Length];
        var output = new byte[128];
        Array.Fill(output, (byte)0xcc);
        void Decode(AssetMip level) => TextureDecoder.Decode(name, bytes, level, 0, output);
        Reject<InvalidDataException>(() => Decode(mip with { Length = mip.Length - 1 }));
        Reject<InvalidDataException>(() => Decode(mip with { Offset = 1 }));
        Reject<InvalidDataException>(() => Decode(mip with { RowPitch = mip.RowPitch + 1 }));
        Reject<InvalidDataException>(() => Decode(mip with { Width = 0 }));
        Reject<ArgumentOutOfRangeException>(() => TextureDecoder.Decode(name, bytes, mip, 0, output.AsSpan(1)));
        if (output.Any(b => b != 0xcc)) throw new Exception($"Invalid {name} mip wrote pixels.");
    }

    private static void CheckPitchedRows()
    {
        // Two 4x4 rows, 3 bytes of padding after the first, clipped right and lower edges.
        byte[] bc = Convert.FromHexString("00F8000000000000E007000000000000" + "ABCDEF" +
                                         "1F00000000000000FFFF000000000000");
        var rgba = new byte[5 * 5 * 4];
        TextureDecoder.DecodePitched("bc1", bc, 5, 5, 19, rgba);
        for (int i = 0; i < 25; i++)
        {
            string expected = i < 20 ? (i % 5 < 4 ? "FF0000FF" : "00FF00FF") : (i < 24 ? "0000FFFF" : "FFFFFFFF");
            if (Convert.ToHexString(rgba.AsSpan(4 * i, 4)) != expected) throw new Exception($"Wrong BC1 pixel {i}.");
        }
        Reject<InvalidDataException>(() => TextureDecoder.DecodePitched("bc1", bc, 5, 5, 15, rgba));
        Reject<InvalidDataException>(() => TextureDecoder.DecodePitched("bc1", bc.AsSpan(1), 5, 5, 19, rgba));
        TextureDecoder.DecodePitched("argb1555", [0, 252, 17, 31, 0], 1, 2, 3, rgba);
        if (Convert.ToHexString(rgba.AsSpan(0, 8)) != "FF0000FF0000FF00") throw new Exception("Pitched ARGB1555.");
    }

    private static void CheckCacheIdentity()
    {
        var mip = new AssetMip(4, 4, 0, 8, 8);
        var info = new AssetTextureInfo("bc1", "opaque", "linear", [mip]);
        string Key(AssetTextureInfo value) => TextureConversionCache.Key("01234567", value, "rgba8888", 1);
        if (Key(info) == Key(info with { ColorSpace = "srgb" }) ||
            Key(info) == Key(info with { Alpha = "premultiplied" }) ||
            Key(info) == Key(info with { Mips = [mip with { Width = 3 }] }))
            throw new Exception("Conversion cache mixed color, alpha or mip semantics.");
    }

    private static void CheckChannels()
    {
        Check("bc1", "0000FFFFFFFFFFFF", "00000000");
        Check("bc4", "7B00000000000000", "7B0000FF");
        Check("bc5", "7B00000000000000D000000000000000", "7BD000FF");
        Check("etc1", "0000000000000000", "020202FF");
        Check("eac-r11", "8000000000000000", "800000FF");
        // Floating-point void extent with -1, 0.5, 2 and NaN. LDR rejects the HDR marker.
        Check("astc5x4-hdr", "FCFFFFFFFFFFFFFF00BC00380040007E", "0080FF00");
        Check("astc5x4", "FCFFFFFFFFFFFFFF00BC00380040007E", "FF00FFFF");

        static void Check(string name, string block, string expected)
        {
            byte[] bytes = Convert.FromHexString(block), output = new byte[4];
            TextureDecoder.Decode(name, bytes, new(1, 1, 0, bytes.Length, bytes.Length), 0, output);
            if (Convert.ToHexString(output) != expected) throw new Exception($"{name} pixel {Convert.ToHexString(output)}.");
        }
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}.");
    }
}
