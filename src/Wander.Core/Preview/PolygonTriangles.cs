using System.Numerics;

namespace Wander.Core.Preview;

/// <summary>
/// A polygon of a model cut into triangles. A convex one is fanned from its
/// first corner, as exporters expect; a concave one - a muzzle's plate
/// with the bore cut out of it - is cut ear by ear, because a fan of it
/// lays triangles over the cut-out, where they fight the faces behind for
/// the same pixels and flicker (2026-11-27, a pistol from poly.pizza).
/// </summary>
internal static class PolygonTriangles {
    /// <summary>Past this many corners ear cutting (quadratic and more) is not tried: the fan.</summary>
    internal const int MaxEarCorners = 256;

    /// <summary>
    /// Adds the triangles of <paramref name="corners"/> to <paramref name="into"/>,
    /// as positions in it by threes, each in the polygon's own winding.
    /// </summary>
    public static void Cut(IReadOnlyList<Vector3> corners, List<int> into) {
        int n = corners.Count;
        if (n < 3) {
            return;
        }
        if (n == 3 || n > MaxEarCorners || !Flatten(corners, out var flat) || IsConvex(flat)) {
            Fan(n, into);

            return;
        }

        var left = Enumerable.Range(0, n).ToList();
        while (left.Count > 3) {
            int ear = FindEar(flat, left);
            if (ear < 0) {
                // Points on top of each other, a polygon crossing itself:
                // no ear to cut, and the rest is fanned rather than lost.
                for (int k = 2; k < left.Count; k++) {
                    Add(into, left[0], left[k - 1], left[k]);
                }

                return;
            }

            int count = left.Count;
            Add(into, left[(ear + count - 1) % count], left[ear], left[(ear + 1) % count]);
            left.RemoveAt(ear);
        }
        Add(into, left[0], left[1], left[2]);
    }


    private static void Fan(int n, List<int> into) {
        for (int k = 2; k < n; k++) {
            Add(into, 0, k - 1, k);
        }
    }

    private static void Add(List<int> into, int a, int b, int c) {
        into.Add(a);
        into.Add(b);
        into.Add(c);
    }


    /// <summary>
    /// The corners in the polygon's plane, turned so the polygon winds
    /// counter-clockwise: dropped is the axis its normal (Newell's) leans on
    /// most. False for a polygon with no area to go by.
    /// </summary>
    private static bool Flatten(IReadOnlyList<Vector3> corners, out Vector2[] flat) {
        var normal = Vector3.Zero;
        for (int i = 0; i < corners.Count; i++) {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Count];
            normal.X += (a.Y - b.Y) * (a.Z + b.Z);
            normal.Y += (a.Z - b.Z) * (a.X + b.X);
            normal.Z += (a.X - b.X) * (a.Y + b.Y);
        }

        flat = new Vector2[corners.Count];
        float ax = MathF.Abs(normal.X), ay = MathF.Abs(normal.Y), az = MathF.Abs(normal.Z);
        if (!(MathF.Max(ax, MathF.Max(ay, az)) > 0)) {
            return false;
        }

        for (int i = 0; i < corners.Count; i++) {
            var c = corners[i];
            flat[i] = az >= ax && az >= ay ? new Vector2(c.X, normal.Z > 0 ? c.Y : -c.Y)
                : ax >= ay ? new Vector2(c.Y, normal.X > 0 ? c.Z : -c.Z)
                : new Vector2(c.Z, normal.Y > 0 ? c.X : -c.X);
        }

        return true;
    }

    private static float Turn(Vector2 a, Vector2 b, Vector2 c) {
        return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
    }

    private static bool IsConvex(Vector2[] flat) {
        for (int i = 0; i < flat.Length; i++) {
            if (Turn(flat[(i + flat.Length - 1) % flat.Length], flat[i], flat[(i + 1) % flat.Length]) < 0) {
                return false;
            }
        }

        return true;
    }

    /// <summary>A corner whose triangle with its neighbours turns the polygon's way and holds no other corner; -1 for none.</summary>
    private static int FindEar(Vector2[] flat, List<int> left) {
        int count = left.Count;
        for (int i = 0; i < count; i++) {
            var a = flat[left[(i + count - 1) % count]];
            var b = flat[left[i]];
            var c = flat[left[(i + 1) % count]];
            if (Turn(a, b, c) <= 0) {
                continue;
            }

            bool holds = false;
            for (int k = 0; k < count && !holds; k++) {
                if (k == i || k == (i + count - 1) % count || k == (i + 1) % count) {
                    continue;
                }
                var p = flat[left[k]];
                holds = Turn(a, b, p) >= 0 && Turn(b, c, p) >= 0 && Turn(c, a, p) >= 0
                    && p != a && p != b && p != c;
            }
            if (!holds) {
                return i;
            }
        }

        return -1;
    }
}
