using System;
using WindEngine.Textures.Formats;

namespace WindEngine.Textures
{
    public enum RawTextureFormat : uint
    {
        Rgba8888 = 0,
        Rgba4444 = 1,
        Rgb565 = 2,
        Rgba5551 = 3,
        Bgra8888 = 6,
        Rgba4444Tile = 21,
        Rgb565Tile = 22,
        Rgba5551Tile = 23,
        RgbaPvrtcI4bpp = 30,
        RgbaPvrtcI2bpp = 31,
        RgbEtc1 = 32,
        RgbEtc2 = 33,
        RgbaEtc2Eac = 34,
        RgbBc1 = 35,
        RgbaBc2 = 36,
        RgbaBc3 = 37,
        RgbAtc = 38,
        RgbaAtcExplicit = 39,
        RgbaAtcInterpolate = 40,
        RgbaPvrtcII4bpp = 41,
        RgbaPvrtcII2bpp = 42,
        RgbaAstc4x4 = 160,
        RgbaAstc5x5 = 161,
        RgbaAstc6x6 = 162,
        RgbaAstc8x8 = 163,
        RgbaBasisUastcLdr4x4 = 164,
        RgbaBc7 = 165,
        RgbaBc1 = 166,
        RgbA1Etc2 = 167,
        Bc6HUFloat = 168,
        Bc6HSFloat = 169,
        RgbaAstc5x4 = 170,
        RgbaAstc6x5 = 171,
        RgbaAstc8x5 = 172,
        RgbaAstc8x6 = 173,
        RgbaAstc10x5 = 174,
        RgbaAstc10x6 = 175,
        RgbaAstc10x8 = 176,
        RgbaAstc10x10 = 177,
        RgbaAstc12x10 = 178,
        RgbaAstc12x12 = 179,
        RBc4 = 180,
        RgBc5 = 181,
        EacR11 = 182,
        EacRg11 = 183,
    }

    public readonly record struct RawTextureFormatInfo(RawTextureFormat Format, string Name, bool IsCompressed, bool IsTiled, uint BytesPerPixel, uint BlockWidth, uint BlockHeight, uint BytesPerBlock, bool RequiresPowerOfTwo, uint MinimumBlockColumns, uint MinimumBlockRows)
    {
        public bool IsPvrtc1 => Format is RawTextureFormat.RgbaPvrtcI4bpp or RawTextureFormat.RgbaPvrtcI2bpp;

        public void GetAlignedDimensions(uint width, uint height, out uint alignedWidth, out uint alignedHeight)
        {
            BclCompat.ThrowIfZero(width);
            BclCompat.ThrowIfZero(height);
            if (IsPvrtc1)
            {
                // Legacy raw buffers use square storage. Catalog mip dimensions stay rectangular.
                uint minimumSide = Math.Max(BlockWidth * MinimumBlockColumns, BlockHeight * MinimumBlockRows);
                uint side = BclCompat.RoundUpToPowerOf2(Math.Max(Math.Max(width, height), minimumSide));
                if (side == 0)
                {
                    throw new OverflowException("PVRTC1 texture dimensions are too large.");
                }

                alignedWidth = alignedHeight = side;
                return;
            }

            alignedWidth = IsCompressed ? checked(Math.Max(RawTextureFormats.DivideRoundUp(width, BlockWidth), MinimumBlockColumns) * BlockWidth) : width;
            alignedHeight = IsCompressed ? checked(Math.Max(RawTextureFormats.DivideRoundUp(height, BlockHeight), MinimumBlockRows) * BlockHeight) : height;
        }

        public uint GetRowByteCount(uint width, uint pitch)
        {
            if (pitch != 0)
            {
                return pitch;
            }

            if (!IsCompressed)
            {
                return checked(width * BytesPerPixel);
            }

            uint columns = Math.Max(RawTextureFormats.DivideRoundUp(width, BlockWidth), MinimumBlockColumns);
            return checked(columns * BytesPerBlock);
        }

        public uint GetDataSize(uint width, uint height, uint pitch)
        {
            GetAlignedDimensions(width, height, out width, out height);
            ValidateDimensions(width, height);
            if (IsPvrtc1)
            {
                // PVRTC1 数据是完整的紧密编码图像，不使用逻辑宽度或旧行距计算长度。
                pitch = 0;
            }

            if (IsTiled)
            {
                return checked(GetRowByteCount(checked(RawTextureFormats.DivideRoundUp(width, BlockWidth) * BlockWidth), pitch) * checked(RawTextureFormats.DivideRoundUp(height, BlockHeight) * BlockHeight));
            }

            uint rowByteCount = GetRowByteCount(width, pitch);
            if (!IsCompressed)
            {
                return checked(rowByteCount * height);
            }

            uint rows = Math.Max(RawTextureFormats.DivideRoundUp(height, BlockHeight), MinimumBlockRows);
            return checked(rowByteCount * rows);
        }

        public uint GetDefaultPitch(uint width, uint height)
        {
            GetAlignedDimensions(width, height, out uint storageWidth, out _);
            return GetDefaultPitch(storageWidth);
        }

        public uint GetDefaultPitch(uint width)
        {
            return GetRowByteCount(IsTiled ? checked(RawTextureFormats.DivideRoundUp(width, BlockWidth) * BlockWidth) : width, 0);
        }

        private readonly void ValidateDimensions(uint width, uint height)
        {
            if (width == 0 || height == 0)
            {
                throw new ArgumentOutOfRangeException(width == 0 ? nameof(width) : nameof(height));
            }

            if (RequiresPowerOfTwo && (!IsPowerOfTwo(width) || !IsPowerOfTwo(height)))
            {
                throw new ArgumentException($"{Name} textures must have power-of-two dimensions.");
            }
        }

        private static bool IsPowerOfTwo(uint value)
        {
            return value != 0 && (value & (value - 1)) == 0;
        }
    }

    public static class RawTextureFormats
    {
        public static bool TryGetInfo(uint format, out RawTextureFormatInfo info)
        {
            RawTextureFormat ptxFormat = (RawTextureFormat)format;
            info = ptxFormat switch
            {
                RawTextureFormat.Rgba8888 => Linear(ptxFormat, "RGBA8888", 4),
                RawTextureFormat.Rgba4444 => Linear(ptxFormat, "RGBA4444", 2),
                RawTextureFormat.Rgb565 => Linear(ptxFormat, "RGB565", 2),
                RawTextureFormat.Rgba5551 => Linear(ptxFormat, "RGBA5551", 2),
                RawTextureFormat.Bgra8888 => Linear(ptxFormat, "BGRA8888", 4),
                RawTextureFormat.Rgba4444Tile => Tiled(ptxFormat, "RGBA4444_32x32"),
                RawTextureFormat.Rgb565Tile => Tiled(ptxFormat, "RGB565_32x32"),
                RawTextureFormat.Rgba5551Tile => Tiled(ptxFormat, "RGBA5551_32x32"),
                RawTextureFormat.RgbaPvrtcI4bpp => Compressed(ptxFormat, "PVRTCI4bpp_RGBA", "pvrtc1-4"),
                RawTextureFormat.RgbaPvrtcI2bpp => Compressed(ptxFormat, "PVRTCI2bpp_RGBA", "pvrtc1-2-rgba"),
                RawTextureFormat.RgbaPvrtcII4bpp => Compressed(ptxFormat, "PVRTCII4bpp_RGBA", "pvrtc2-4"),
                RawTextureFormat.RgbaPvrtcII2bpp => Compressed(ptxFormat, "PVRTCII2bpp_RGBA", "pvrtc2-2"),
                RawTextureFormat.RgbEtc1 => Compressed(ptxFormat, "ETC1", "etc1"),
                RawTextureFormat.RgbEtc2 => Compressed(ptxFormat, "ETC2_RGB", "etc2-rgb"),
                RawTextureFormat.RgbaEtc2Eac => Compressed(ptxFormat, "ETC2_RGBA_EAC", "etc2-rgba"),
                RawTextureFormat.EacR11 => Compressed(ptxFormat, "EAC_R11", "eac-r11"),
                RawTextureFormat.EacRg11 => Compressed(ptxFormat, "EAC_RG11", "eac-rg11"),
                RawTextureFormat.RgbaBc1 => Compressed(ptxFormat, "BC1_RGBA", "bc1"),
                RawTextureFormat.RgbBc1 => Compressed(ptxFormat, "BC1_RGB", "bc1"),
                RawTextureFormat.RgbaBc2 => Compressed(ptxFormat, "BC2_RGBA", "bc2"),
                RawTextureFormat.RgbaBc3 => Compressed(ptxFormat, "BC3_RGBA", "bc3"),
                RawTextureFormat.RBc4 => Compressed(ptxFormat, "BC4_R", "bc4"),
                RawTextureFormat.RgBc5 => Compressed(ptxFormat, "BC5_RG", "bc5"),
                RawTextureFormat.RgbAtc => Compressed(ptxFormat, "ATITC_RGB", "atc-rgb"),
                RawTextureFormat.RgbaAtcExplicit => Compressed(ptxFormat, "ATITC_RGBA_Explicit", "atc-rgba-explicit"),
                RawTextureFormat.RgbaAtcInterpolate => Compressed(ptxFormat, "ATITC_RGBA_Interpolate", "atc-rgba-interpolated"),
                RawTextureFormat.RgbaAstc4x4 => Compressed(ptxFormat, "ASTC4x4", "astc4x4"),
                RawTextureFormat.RgbaAstc5x5 => Compressed(ptxFormat, "ASTC5x5", "astc5x5"),
                RawTextureFormat.RgbaAstc6x6 => Compressed(ptxFormat, "ASTC6x6", "astc6x6"),
                RawTextureFormat.RgbaAstc8x8 => Compressed(ptxFormat, "ASTC8x8", "astc8x8"),
                RawTextureFormat.RgbaBasisUastcLdr4x4 => Compressed(ptxFormat, "BASIS_UASTC_LDR_4x4", "uastc"),
                RawTextureFormat.RgbaBc7 => Compressed(ptxFormat, "BC7_RGBA", "bc7"),
                RawTextureFormat.RgbA1Etc2 => Compressed(ptxFormat, "ETC2-RGBA1", "etc2-rgba1"),
                RawTextureFormat.Bc6HUFloat => Compressed(ptxFormat, "BC6H-UFLOAT", "bc6h-ufloat"),
                RawTextureFormat.Bc6HSFloat => Compressed(ptxFormat, "BC6H-SFLOAT", "bc6h-sfloat"),
                RawTextureFormat.RgbaAstc5x4 => Compressed(ptxFormat, "ASTC5X4", "astc5x4"),
                RawTextureFormat.RgbaAstc6x5 => Compressed(ptxFormat, "ASTC6X5", "astc6x5"),
                RawTextureFormat.RgbaAstc8x5 => Compressed(ptxFormat, "ASTC8X5", "astc8x5"),
                RawTextureFormat.RgbaAstc8x6 => Compressed(ptxFormat, "ASTC8X6", "astc8x6"),
                RawTextureFormat.RgbaAstc10x5 => Compressed(ptxFormat, "ASTC10X5", "astc10x5"),
                RawTextureFormat.RgbaAstc10x6 => Compressed(ptxFormat, "ASTC10X6", "astc10x6"),
                RawTextureFormat.RgbaAstc10x8 => Compressed(ptxFormat, "ASTC10X8", "astc10x8"),
                RawTextureFormat.RgbaAstc10x10 => Compressed(ptxFormat, "ASTC10X10", "astc10x10"),
                RawTextureFormat.RgbaAstc12x10 => Compressed(ptxFormat, "ASTC12X10", "astc12x10"),
                RawTextureFormat.RgbaAstc12x12 => Compressed(ptxFormat, "ASTC12X12", "astc12x12"),
                _ => default
            };
            return info.Name != null;
        }

        public static bool IsCompressed(uint format)
        {
            return TryGetInfo(format, out RawTextureFormatInfo info) && info.IsCompressed;
        }

        public static bool IsTiled16Bit(uint format)
        {
            return TryGetInfo(format, out RawTextureFormatInfo info) && info.IsTiled;
        }

        public static uint GetDataSize(uint width, uint height, uint pitch, uint format)
        {
            if (!TryGetInfo(format, out RawTextureFormatInfo info))
            {
                return checked(pitch * height);
            }

            return info.GetDataSize(width, height, pitch);
        }

        public static uint GetDefaultPitch(uint width, uint format)
        {
            if (!TryGetInfo(format, out RawTextureFormatInfo info))
            {
                return checked(width * (format == (uint)RawTextureFormat.Rgba8888 ? 4u : 2u));
            }

            return info.GetDefaultPitch(width);
        }

        public static uint DivideRoundUp(uint value, uint divisor)
        {
            return checked((value + divisor - 1) / divisor);
        }

        private static RawTextureFormatInfo Linear(RawTextureFormat format, string name, uint bytesPerPixel)
        {
            return new RawTextureFormatInfo(format, name, false, false, bytesPerPixel, 1, 1, bytesPerPixel, false, 0, 0);
        }

        private static RawTextureFormatInfo Tiled(RawTextureFormat format, string name)
        {
            return new RawTextureFormatInfo(format, name, false, true, 2, 32, 32, 0x800, false, 0, 0);
        }

        private static RawTextureFormatInfo Compressed(RawTextureFormat format, string name, string encoding)
        {
            var layout = TextureFormatInfo.Get(encoding);
            uint minimum = (uint)layout.MinimumBlocks;
            return new(format, name, true, false, 0, (uint)layout.BlockWidth, (uint)layout.BlockHeight,
                (uint)layout.BytesPerBlock, layout.Twiddled, minimum, minimum);
        }
    }
}
