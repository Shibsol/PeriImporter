using System;
using UnityEngine;

namespace PeriImporter
{
    /// Матрица 4x4
    public struct Mat4
    {
        public float m00, m01, m02, m03;
        public float m10, m11, m12, m13;
        public float m20, m21, m22, m23;
        public float m30, m31, m32, m33;

        public static Mat4 Identity => new Mat4
        {
            m00 = 1f, m11 = 1f, m22 = 1f, m33 = 1f
        };

        public static Mat4 Translate(float x, float y, float z) => new Mat4
        {
            m00 = 1f, m11 = 1f, m22 = 1f, m33 = 1f, m03 = x, m13 = y, m23 = z
        };

        public static Mat4 Scale(float x, float y, float z) => new Mat4
        {
            m00 = x, m11 = y, m22 = z, m33 = 1f
        };

        public static Mat4 RotX(float deg)
        {
            float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Mat4 { m00 = 1f, m11 = c, m12 = -s, m21 = s, m22 = c, m33 = 1f };
        }

        public static Mat4 RotY(float deg)
        {
            float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Mat4 { m00 = c, m02 = s, m11 = 1f, m20 = -s, m22 = c, m33 = 1f };
        }

        public static Mat4 RotZ(float deg)
        {
            float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Mat4 { m00 = c, m01 = -s, m10 = s, m11 = c, m22 = 1f, m33 = 1f };
        }

        public static Mat4 EulerXYZ(float x, float y, float z) => RotZ(z) * RotY(y) * RotX(x);

        public static Mat4 FromQuat(float x, float y, float z, float w)
        {
            float xx = x * x, yy = y * y, zz = z * z;
            float xy = x * y, xz = x * z, yz = y * z;
            float wx = w * x, wy = w * y, wz = w * z;
            return new Mat4
            {
                m00 = 1f - 2f * (yy + zz), m01 = 2f * (xy - wz), m02 = 2f * (xz + wy), m03 = 0f,
                m10 = 2f * (xy + wz), m11 = 1f - 2f * (xx + zz), m12 = 2f * (yz - wx), m13 = 0f,
                m20 = 2f * (xz - wy), m21 = 2f * (yz + wx), m22 = 1f - 2f * (xx + yy), m23 = 0f,
                m30 = 0f, m31 = 0f, m32 = 0f, m33 = 1f
            };
        }

        public static Mat4 FromColumnMajor(float[] a)
        {
            return new Mat4
            {
                m00 = a[0], m01 = a[4], m02 = a[8], m03 = a[12],
                m10 = a[1], m11 = a[5], m12 = a[9], m13 = a[13],
                m20 = a[2], m21 = a[6], m22 = a[10], m23 = a[14],
                m30 = a[3], m31 = a[7], m32 = a[11], m33 = a[15]
            };
        }

        public static Mat4 operator *(Mat4 a, Mat4 b)
        {
            var r = new Mat4();
            r.m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20 + a.m03 * b.m30;
            r.m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21 + a.m03 * b.m31;
            r.m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22 + a.m03 * b.m32;
            r.m03 = a.m00 * b.m03 + a.m01 * b.m13 + a.m02 * b.m23 + a.m03 * b.m33;

            r.m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20 + a.m13 * b.m30;
            r.m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21 + a.m13 * b.m31;
            r.m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22 + a.m13 * b.m32;
            r.m13 = a.m10 * b.m03 + a.m11 * b.m13 + a.m12 * b.m23 + a.m13 * b.m33;

            r.m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20 + a.m23 * b.m30;
            r.m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21 + a.m23 * b.m31;
            r.m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22 + a.m23 * b.m32;
            r.m23 = a.m20 * b.m03 + a.m21 * b.m13 + a.m22 * b.m23 + a.m23 * b.m33;

            r.m30 = a.m30 * b.m00 + a.m31 * b.m10 + a.m32 * b.m20 + a.m33 * b.m30;
            r.m31 = a.m30 * b.m01 + a.m31 * b.m11 + a.m32 * b.m21 + a.m33 * b.m31;
            r.m32 = a.m30 * b.m02 + a.m31 * b.m12 + a.m32 * b.m22 + a.m33 * b.m32;
            r.m33 = a.m30 * b.m03 + a.m31 * b.m13 + a.m32 * b.m23 + a.m33 * b.m33;
            return r;
        }

        public Vector3 Point(float x, float y, float z)
        {
            return new Vector3(
                m00 * x + m01 * y + m02 * z + m03,
                m10 * x + m11 * y + m12 * z + m13,
                m20 * x + m21 * y + m22 * z + m23);
        }

        public Vector3 Dir(float x, float y, float z)
        {
            return new Vector3(
                m00 * x + m01 * y + m02 * z,
                m10 * x + m11 * y + m12 * z,
                m20 * x + m21 * y + m22 * z);
        }
    }
}
