using System;

namespace OutOfScale.SceneMerge
{
    internal struct V3
    {
        public double X, Y, Z;

        public V3(double x, double y, double z) { X = x; Y = y; Z = z; }

        public static V3 From(double[] v) { return v == null ? new V3() : new V3(v[0], v[1], v[2]); }
        public static V3 operator +(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static V3 operator -(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }

        public double Length { get { return Math.Sqrt(X * X + Y * Y + Z * Z); } }

        public bool Near(V3 o, double tolerance)
        {
            return Math.Abs(X - o.X) <= tolerance && Math.Abs(Y - o.Y) <= tolerance && Math.Abs(Z - o.Z) <= tolerance;
        }

        public override string ToString()
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(c, "{0:0.##}, {1:0.##}, {2:0.##}", X, Y, Z);
        }
    }

    /// <summary>Where a transform sits. Good for positions; it does not model skew from rotated, non-uniformly scaled parents.</summary>
    internal struct Pose
    {
        public V3 P;
        public double Qx, Qy, Qz, Qw;
        public V3 S;

        public static Pose Identity
        {
            get { return new Pose { Qw = 1, S = new V3(1, 1, 1) }; }
        }

        V3 Rotate(V3 v, double sign)
        {
            double x = Qx * sign, y = Qy * sign, z = Qz * sign, w = Qw;
            double tx = 2 * (y * v.Z - z * v.Y), ty = 2 * (z * v.X - x * v.Z), tz = 2 * (x * v.Y - y * v.X);
            return new V3(v.X + w * tx + y * tz - z * ty, v.Y + w * ty + z * tx - x * tz, v.Z + w * tz + x * ty - y * tx);
        }

        public V3 ToWorld(V3 local)
        {
            return P + Rotate(new V3(local.X * S.X, local.Y * S.Y, local.Z * S.Z), 1);
        }

        public V3 ToLocal(V3 world)
        {
            V3 v = Rotate(world - P, -1);
            return new V3(S.X == 0 ? 0 : v.X / S.X, S.Y == 0 ? 0 : v.Y / S.Y, S.Z == 0 ? 0 : v.Z / S.Z);
        }

        /// <summary>This pose as the parent of a child with the given local pose.</summary>
        public Pose Child(Pose local)
        {
            return new Pose
            {
                P = ToWorld(local.P),
                Qx = Qw * local.Qx + Qx * local.Qw + Qy * local.Qz - Qz * local.Qy,
                Qy = Qw * local.Qy - Qx * local.Qz + Qy * local.Qw + Qz * local.Qx,
                Qz = Qw * local.Qz + Qx * local.Qy - Qy * local.Qx + Qz * local.Qw,
                Qw = Qw * local.Qw - Qx * local.Qx - Qy * local.Qy - Qz * local.Qz,
                S = new V3(S.X * local.S.X, S.Y * local.S.Y, S.Z * local.S.Z),
            };
        }
    }
}
