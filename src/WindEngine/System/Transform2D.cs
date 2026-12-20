#nullable enable annotations
using System;

namespace WindEngine
{
    public struct Transform2D : IEquatable<Transform2D>
    {
        public float M00;
        public float M01;
        public float M02;
        public float M10;
        public float M11;
        public float M12;
        public float M20;
        public float M21;
        public float M22;
        public Transform2D()
        {
            this = Identity;
        }

        public Transform2D(bool loadIdentity)
        {
            this = default;
            if (loadIdentity)
            {
                LoadIdentity();
            }
        }

        public Transform2D(float m00, float m01, float m02, float m10, float m11, float m12, float m20, float m21, float m22)
        {
            this.M00 = m00;
            this.M01 = m01;
            this.M02 = m02;
            this.M10 = m10;
            this.M11 = m11;
            this.M12 = m12;
            this.M20 = m20;
            this.M21 = m21;
            this.M22 = m22;
        }

        public static Transform2D Identity
        {
            get
            {
                Transform2D matrix = default;
                matrix.LoadIdentity();
                return matrix;
            }
        }

        public static Transform2D Zero => default;

        public Vector3 Translation
        {
            readonly get => new Vector3(this.M02, this.M12, 0f);
            set
            {
                this.M02 = value.X;
                this.M12 = value.Y;
            }
        }

        public void ZeroMatrix()
        {
            this = default;
        }

        public void LoadIdentity()
        {
            this = default;
            this.M00 = 1f;
            this.M11 = 1f;
            this.M22 = 1f;
        }

        public void Translate(float tx, float ty)
        {
            Transform2D matrix = Identity;
            matrix.M02 = tx;
            matrix.M12 = ty;
            this = matrix * this;
        }

        public void RotateRad(float rot)
        {
            Transform2D matrix = Identity;
            (float sinRot, float cosRot) = BclCompat.SinCos(rot);
            sinRot = -sinRot;
            matrix.M00 = cosRot;
            matrix.M01 = -sinRot;
            matrix.M10 = sinRot;
            matrix.M11 = cosRot;
            this = matrix * this;
        }

        public void RotateDeg(float rot)
        {
            RotateRad(MathF.PI * rot / 180f);
        }

        public void Scale(float sx, float sy)
        {
            Transform2D matrix = Identity;
            matrix.M00 = sx;
            matrix.M11 = sy;
            this = matrix * this;
        }

        public readonly Vector2 Transform(Vector2 vector)
        {
            return new Vector2(this.M00 * vector.X + this.M01 * vector.Y + this.M02, this.M10 * vector.X + this.M11 * vector.Y + this.M12);
        }

        public static Transform2D CreateTranslation(float x, float y, float z = 0f)
        {
            Transform2D matrix = Identity;
            matrix.M02 = x;
            matrix.M12 = y;
            return matrix;
        }

        public static Transform2D CreateTranslation(Vector3 position)
        {
            return CreateTranslation(position.X, position.Y, position.Z);
        }

        public static Transform2D CreateScale(float scale)
        {
            return CreateScale(scale, scale, scale);
        }

        public static Transform2D CreateScale(float x, float y, float z = 1f)
        {
            Transform2D matrix = Identity;
            matrix.M00 = x;
            matrix.M11 = y;
            return matrix;
        }

        public static Transform2D CreateScale(Vector3 scales)
        {
            return CreateScale(scales.X, scales.Y, scales.Z);
        }

        public static Transform2D CreateRotationZ(float radians)
        {
            Transform2D matrix = Identity;
            (float sinRot, float cosRot) = BclCompat.SinCos(radians);
            sinRot = -sinRot;
            matrix.M00 = cosRot;
            matrix.M01 = -sinRot;
            matrix.M10 = sinRot;
            matrix.M11 = cosRot;
            return matrix;
        }

        public static Transform2D Transpose(Transform2D matrix)
        {
            return new Transform2D(matrix.M00, matrix.M10, matrix.M20, matrix.M01, matrix.M11, matrix.M21, matrix.M02, matrix.M12, matrix.M22);
        }

        public static Transform2D Invert(Transform2D matrix)
        {
            float determinant = matrix.M00 * (matrix.M11 * matrix.M22 - matrix.M12 * matrix.M21) + matrix.M01 * (matrix.M12 * matrix.M20 - matrix.M10 * matrix.M22) + matrix.M02 * (matrix.M10 * matrix.M21 - matrix.M11 * matrix.M20);
            if (MathF.Abs(determinant) <= float.Epsilon)
            {
                return Identity;
            }

            float invDet = 1f / determinant;
            return new Transform2D((matrix.M11 * matrix.M22 - matrix.M12 * matrix.M21) * invDet, (matrix.M02 * matrix.M21 - matrix.M01 * matrix.M22) * invDet, (matrix.M01 * matrix.M12 - matrix.M02 * matrix.M11) * invDet, (matrix.M12 * matrix.M20 - matrix.M10 * matrix.M22) * invDet, (matrix.M00 * matrix.M22 - matrix.M02 * matrix.M20) * invDet, (matrix.M02 * matrix.M10 - matrix.M00 * matrix.M12) * invDet, (matrix.M10 * matrix.M21 - matrix.M11 * matrix.M20) * invDet, (matrix.M01 * matrix.M20 - matrix.M00 * matrix.M21) * invDet, (matrix.M00 * matrix.M11 - matrix.M01 * matrix.M10) * invDet);
        }

        public static Transform2D operator *(Transform2D left, Transform2D right)
        {
            return new Transform2D(left.M00 * right.M00 + left.M01 * right.M10 + left.M02 * right.M20, left.M00 * right.M01 + left.M01 * right.M11 + left.M02 * right.M21, left.M00 * right.M02 + left.M01 * right.M12 + left.M02 * right.M22, left.M10 * right.M00 + left.M11 * right.M10 + left.M12 * right.M20, left.M10 * right.M01 + left.M11 * right.M11 + left.M12 * right.M21, left.M10 * right.M02 + left.M11 * right.M12 + left.M12 * right.M22, left.M20 * right.M00 + left.M21 * right.M10 + left.M22 * right.M20, left.M20 * right.M01 + left.M21 * right.M11 + left.M22 * right.M21, left.M20 * right.M02 + left.M21 * right.M12 + left.M22 * right.M22);
        }

        public static Vector2 operator *(Transform2D matrix, Vector2 vector)
        {
            return matrix.Transform(vector);
        }

        public static bool operator ==(Transform2D left, Transform2D right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(Transform2D left, Transform2D right)
        {
            return !left.Equals(right);
        }

        public readonly bool Equals(Transform2D other)
        {
            return this.M00.Equals(other.M00) && this.M01.Equals(other.M01) && this.M02.Equals(other.M02) && this.M10.Equals(other.M10) && this.M11.Equals(other.M11) && this.M12.Equals(other.M12) && this.M20.Equals(other.M20) && this.M21.Equals(other.M21) && this.M22.Equals(other.M22);
        }

        public override readonly bool Equals(object? obj)
        {
            return obj is Transform2D other && Equals(other);
        }

        public override readonly int GetHashCode()
        {
            return HashCode.Combine(HashCode.Combine(this.M00, this.M01, this.M02), HashCode.Combine(this.M10, this.M11, this.M12), HashCode.Combine(this.M20, this.M21, this.M22));
        }

        public override readonly string ToString()
        {
            return $"{{m00:{this.M00} m01:{this.M01} m02:{this.M02} m10:{this.M10} m11:{this.M11} m12:{this.M12} m20:{this.M20} m21:{this.M21} m22:{this.M22}}}";
        }
    }
}
