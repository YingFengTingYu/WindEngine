#nullable enable annotations
using System;

namespace WindEngine
{
    public struct Vector2 : IEquatable<Vector2>
    {
        public float X;
        public float Y;
        public Vector2(float x, float y)
        {
            this.X = x;
            this.Y = y;
        }

        public readonly float Dot(Vector2 value)
        {
            return this.X * value.X + this.Y * value.Y;
        }

        public static Vector2 operator +(Vector2 left, Vector2 right)
        {
            return new Vector2(left.X + right.X, left.Y + right.Y);
        }

        public static Vector2 operator -(Vector2 left, Vector2 right)
        {
            return new Vector2(left.X - right.X, left.Y - right.Y);
        }

        public static Vector2 operator -(Vector2 value)
        {
            return new Vector2(-value.X, -value.Y);
        }

        public static Vector2 operator *(Vector2 value, float scale)
        {
            return new Vector2(scale * value.X, scale * value.Y);
        }

        public static Vector2 operator *(float scale, Vector2 value)
        {
            return new Vector2(scale * value.X, scale * value.Y);
        }

        public static Vector2 operator /(Vector2 value, float scale)
        {
            return new Vector2(value.X / scale, value.Y / scale);
        }

        public static bool operator ==(Vector2 left, Vector2 right)
        {
            return left.X == right.X && left.Y == right.Y;
        }

        public static bool operator !=(Vector2 left, Vector2 right)
        {
            return left.X != right.X || left.Y != right.Y;
        }

        public readonly bool Equals(Vector2 other)
        {
            return this.X == other.X && this.Y == other.Y;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is Vector2 other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.X, this.Y);
        }

        public override readonly string ToString()
        {
            return $"{{X:{this.X} Y:{this.Y}}}";
        }

        public readonly float Magnitude()
        {
            return MathF.Sqrt(this.X * this.X + this.Y * this.Y);
        }

        public readonly float MagnitudeSquared()
        {
            return this.X * this.X + this.Y * this.Y;
        }

        public readonly Vector2 Normalize()
        {
            float magnitude = Magnitude();
            return magnitude != 0f ? this / magnitude : this;
        }

        public readonly Vector2 Perp()
        {
            return new Vector2(-this.Y, this.X);
        }
    }

    public struct Vector3 : IEquatable<Vector3>
    {
        public float X;
        public float Y;
        public float Z;
        public Vector3(float x, float y, float z)
        {
            this.X = x;
            this.Y = y;
            this.Z = z;
        }

        public readonly float Dot(Vector3 value)
        {
            return this.X * value.X + this.Y * value.Y + this.Z * value.Z;
        }

        public readonly Vector3 Cross(Vector3 value)
        {
            return new Vector3((this.Y * value.Z) - (this.Z * value.Y), (this.Z * value.X) - (this.X * value.Z), (this.X * value.Y) - (this.Y * value.X));
        }

        public static Vector3 operator +(Vector3 left, Vector3 right)
        {
            return new Vector3(left.X + right.X, left.Y + right.Y, left.Z + right.Z);
        }

        public static Vector3 operator -(Vector3 left, Vector3 right)
        {
            return new Vector3(left.X - right.X, left.Y - right.Y, left.Z - right.Z);
        }

        public static Vector3 operator -(Vector3 value)
        {
            return new Vector3(-value.X, -value.Y, -value.Z);
        }

        public static Vector3 operator *(Vector3 value, float scale)
        {
            return new Vector3(scale * value.X, scale * value.Y, scale * value.Z);
        }

        public static Vector3 operator *(float scale, Vector3 value)
        {
            return new Vector3(scale * value.X, scale * value.Y, scale * value.Z);
        }

        public static Vector3 operator /(Vector3 value, float scale)
        {
            return new Vector3(value.X / scale, value.Y / scale, value.Z / scale);
        }

        public readonly float Magnitude()
        {
            return MathF.Sqrt(this.X * this.X + this.Y * this.Y + this.Z * this.Z);
        }

        public readonly float MagnitudeSquared()
        {
            return this.X * this.X + this.Y * this.Y + this.Z * this.Z;
        }

        public readonly Vector3 Normalize()
        {
            float magnitude = Magnitude();
            return magnitude != 0f ? this / magnitude : this;
        }

        public static bool operator ==(Vector3 left, Vector3 right)
        {
            return left.X == right.X && left.Y == right.Y && left.Z == right.Z;
        }

        public static bool operator !=(Vector3 left, Vector3 right)
        {
            return left.X != right.X || left.Y != right.Y || left.Z != right.Z;
        }

        public readonly bool Equals(Vector3 other)
        {
            return this.X == other.X && this.Y == other.Y && this.Z == other.Z;
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is Vector3 other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(this.X, this.Y, this.Z);
        }

        public override readonly string ToString()
        {
            return $"{{X:{this.X} Y:{this.Y} Z:{this.Z}}}";
        }
    }
}
