#nullable enable annotations
using System;
using System.Threading;

namespace WindEngine.Graphics.Drawing
{
    public struct Color : IEquatable<Color>
    {
        public int Red;
        public int Green;
        public int Blue;
        public int Alpha;
        public static Color Black { get; } = new Color(0, 0, 0);
        public static Color White { get; } = new Color(255, 255, 255);
        public static Color Transparent { get; } = new Color(0, 0, 0, 0);

        public Color()
        {
            this.Red = 0;
            this.Green = 0;
            this.Blue = 0;
            this.Alpha = 255;
        }

        public Color(int color)
        {
            this.Alpha = (color >> 24) & 0xFF;
            this.Red = (color >> 16) & 0xFF;
            this.Green = (color >> 8) & 0xFF;
            this.Blue = color & 0xFF;
            if (this.Alpha == 0)
            {
                this.Alpha = 0xFF;
            }
        }

        public Color(int color, int alpha)
        {
            this.Red = (color >> 16) & 0xFF;
            this.Green = (color >> 8) & 0xFF;
            this.Blue = color & 0xFF;
            this.Alpha = alpha;
        }

        public Color(int red, int green, int blue)
        {
            this.Red = red;
            this.Green = green;
            this.Blue = blue;
            this.Alpha = 0xFF;
        }

        public Color(int red, int green, int blue, int alpha)
        {
            this.Red = red;
            this.Green = green;
            this.Blue = blue;
            this.Alpha = alpha;
        }

        public Color(Color color)
        {
            this.Red = color.Red;
            this.Green = color.Green;
            this.Blue = color.Blue;
            this.Alpha = color.Alpha;
        }

        public Color(ReadOnlySpan<byte> elements)
        {
            this.Red = BclCompat.ReadAt(elements,0);
            this.Green = BclCompat.ReadAt(elements,1);
            this.Blue = BclCompat.ReadAt(elements,2);
            this.Alpha = 0xFF;
        }

        public Color(ReadOnlySpan<int> elements)
        {
            this.Red = BclCompat.ReadAt(elements,0);
            this.Green = BclCompat.ReadAt(elements,1);
            this.Blue = BclCompat.ReadAt(elements,2);
            this.Alpha = 0xFF;
        }

        public readonly int GetRed()
        {
            return this.Red;
        }

        public readonly int GetGreen()
        {
            return this.Green;
        }

        public readonly int GetBlue()
        {
            return this.Blue;
        }

        public readonly int GetAlpha()
        {
            return this.Alpha;
        }

        public readonly uint ToInt()
        {
            return ((uint)this.Alpha << 24) | ((uint)this.Red << 16) | ((uint)this.Green << 8) | (uint)this.Blue;
        }

        public readonly int this[int idx] => idx switch
        {
            0 => this.Red,
            1 => this.Green,
            2 => this.Blue,
            3 => this.Alpha,
            _ => 0,
        };
        public static bool operator ==(Color left, Color right)
        {
            return left.Red == right.Red && left.Green == right.Green && left.Blue == right.Blue && left.Alpha == right.Alpha;
        }

        public static bool operator !=(Color left, Color right)
        {
            return left.Red != right.Red || left.Green != right.Green || left.Blue != right.Blue || left.Alpha != right.Alpha;
        }

        public readonly bool Equals(Color other)
        {
            return this.Red == other.Red && this.Green == other.Green && this.Blue == other.Blue && this.Alpha == other.Alpha;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is Color other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.Red, this.Green, this.Blue, this.Alpha);
        }
    }
}
