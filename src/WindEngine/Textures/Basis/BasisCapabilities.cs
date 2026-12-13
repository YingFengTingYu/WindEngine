namespace WindEngine.Textures.Basis;

internal enum BasisTarget
{
    Rgba32, Bc1, Bc3, Bc4, Bc5, Bc7, Etc1, Etc2, EacR11, EacRg11,
    Astc, Pvrtc1Rgb, Pvrtc1Rgba, Pvrtc2, AtcRgb, AtcRgba, Fxt1
}

internal static class BasisCapabilities
{
    private static readonly BasisTarget[] UastcColor =
    [
        BasisTarget.Astc, BasisTarget.Bc7, BasisTarget.Etc2, BasisTarget.Bc3, BasisTarget.Bc1,
        BasisTarget.Etc1, BasisTarget.Pvrtc1Rgb, BasisTarget.Pvrtc1Rgba
    ];

    private static readonly BasisTarget[] Etc1sColor =
    [
        BasisTarget.Etc1, BasisTarget.Etc2, BasisTarget.Bc3, BasisTarget.Bc1, BasisTarget.Bc7,
        BasisTarget.Astc, BasisTarget.Pvrtc1Rgb, BasisTarget.Pvrtc1Rgba, BasisTarget.Pvrtc2,
        BasisTarget.AtcRgb, BasisTarget.AtcRgba, BasisTarget.Fxt1
    ];

    internal static bool IsBasis(string source) => source is "etc1s" or "uastc";

    internal static string Name(BasisTarget target) => target switch
    {
        BasisTarget.Rgba32 => "rgba8888",
        BasisTarget.Bc1 => "bc1",
        BasisTarget.Bc3 => "bc3",
        BasisTarget.Bc4 => "bc4",
        BasisTarget.Bc5 => "bc5",
        BasisTarget.Bc7 => "bc7",
        BasisTarget.Etc1 => "etc1",
        BasisTarget.Etc2 => "etc2-rgba",
        BasisTarget.EacR11 => "eac-r11",
        BasisTarget.EacRg11 => "eac-rg11",
        BasisTarget.Astc => "astc4x4",
        BasisTarget.Pvrtc1Rgb => "pvrtc1-4-rgb",
        BasisTarget.Pvrtc1Rgba => "pvrtc1-4",
        BasisTarget.Pvrtc2 => "pvrtc2-4",
        BasisTarget.AtcRgb => "atc-rgb",
        BasisTarget.AtcRgba => "atc-rgba-interpolated",
        BasisTarget.Fxt1 => "fxt1-rgb",
        _ => throw new ArgumentOutOfRangeException(nameof(target))
    };

    private static readonly Dictionary<string, BasisTarget> Targets =
        Enum.GetValues<BasisTarget>().ToDictionary(Name, StringComparer.Ordinal);

    internal static BasisTarget Parse(string name) => Targets.TryGetValue(name, out var target)
        ? target : throw new NotSupportedException($"Unsupported Basis target '{name}'.");

    internal static ReadOnlySpan<BasisTarget> ColorCandidates(AssetTextureInfo info) => info.Encoding switch
    {
        "etc1s" => Etc1sColor,
        "uastc" => UastcColor,
        _ => []
    };

    private static bool HasColorTarget(AssetTextureInfo info, BasisTarget target)
    {
        foreach (var candidate in ColorCandidates(info))
            if (candidate == target) return true;
        return false;
    }

    internal static bool Supports(AssetTextureInfo info, BasisTarget target)
    {
        if (!IsBasis(info.Encoding)) return false;
        if (target is BasisTarget.Rgba32 or BasisTarget.Bc4 or BasisTarget.Bc5 or BasisTarget.EacR11 or BasisTarget.EacRg11)
            return true;
        if (!HasColorTarget(info, target)) return false;
        if (info.Alpha != "opaque" && target is BasisTarget.Etc1 or BasisTarget.Bc1 or BasisTarget.Pvrtc1Rgb
            or BasisTarget.AtcRgb or BasisTarget.Fxt1) return false;
        if (target is not (BasisTarget.Pvrtc1Rgb or BasisTarget.Pvrtc1Rgba)) return true;
        var top = info.Mips[0];
        return System.Numerics.BitOperations.IsPow2(top.Width) && System.Numerics.BitOperations.IsPow2(top.Height);
    }

    internal static void Validate(AssetTextureInfo info, BasisTarget target)
    {
        if (!Supports(info, target))
            throw new NotSupportedException($"Unsupported Basis transcode from {info.Encoding} to {Name(target)} for this texture.");
    }
}
