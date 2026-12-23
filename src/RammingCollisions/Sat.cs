using UnityEngine;

namespace RammingCollisions
{
    /// <summary>Separating-axis test between two oriented boxes on the sea plane.</summary>
    internal static class Sat
    {
        /// <summary>
        /// Returns true if the boxes overlap. n = unit normal pointing from A to B, depth = penetration along n,
        /// contact = approximate contact point (x, z).
        /// </summary>
        public static bool Overlap(in Hull.Box a, in Hull.Box b, out Vector2 n, out float depth, out Vector2 contact)
        {
            n = Vector2.zero; depth = float.MaxValue; contact = 0.5f * (a.C + b.C);
            Vector2 d = b.C - a.C;
            Vector2[] axes = { a.F, a.R, b.F, b.R };
            for (int i = 0; i < 4; i++)
            {
                Vector2 ax = axes[i];
                float ra = a.HL * Mathf.Abs(Vector2.Dot(a.F, ax)) + a.HW * Mathf.Abs(Vector2.Dot(a.R, ax));
                float rb = b.HL * Mathf.Abs(Vector2.Dot(b.F, ax)) + b.HW * Mathf.Abs(Vector2.Dot(b.R, ax));
                float dist = Vector2.Dot(d, ax);
                float o = ra + rb - Mathf.Abs(dist);
                if (o <= 0f) return false;
                if (o < depth)
                {
                    depth = o;
                    n = dist >= 0f ? ax : -ax;
                }
            }
            // contact point: average of the corners of each box lying inside the other
            Vector2 sum = Vector2.zero; int cnt = 0;
            Corners(a, out var ca);
            for (int i = 0; i < 4; i++) if (Inside(b, ca[i])) { sum += ca[i]; cnt++; }
            Corners(b, out var cb);
            for (int i = 0; i < 4; i++) if (Inside(a, cb[i])) { sum += cb[i]; cnt++; }
            if (cnt > 0) contact = sum / cnt;
            else
            {
                // edge-edge crossing: closest point of B's centre to A's box, pulled half way to B's
                Vector2 pa = Clamp(a, b.C), pb = Clamp(b, a.C);
                contact = 0.5f * (pa + pb);
            }
            return true;
        }

        public static void Corners(in Hull.Box b, out Vector2[] c)
        {
            Vector2 f = b.F * b.HL, r = b.R * b.HW;
            c = new[] { b.C + f + r, b.C + f - r, b.C - f - r, b.C - f + r };
        }

        public static bool Inside(in Hull.Box b, Vector2 p)
        {
            Vector2 d = p - b.C;
            return Mathf.Abs(Vector2.Dot(d, b.F)) <= b.HL && Mathf.Abs(Vector2.Dot(d, b.R)) <= b.HW;
        }

        public static Vector2 Clamp(in Hull.Box b, Vector2 p)
        {
            Vector2 d = p - b.C;
            float u = Mathf.Clamp(Vector2.Dot(d, b.F), -b.HL, b.HL);
            float v = Mathf.Clamp(Vector2.Dot(d, b.R), -b.HW, b.HW);
            return b.C + b.F * u + b.R * v;
        }

        /// <summary>Does the 3D segment p0-p1 enter the box (with margin, game units)? Returns the entry point.</summary>
        public static bool SegmentHits(in Hull.Box b, Vector3 p0, Vector3 p1, float margin, out Vector3 hit)
        {
            hit = p1;
            int steps = Mathf.Clamp(Mathf.CeilToInt((p1 - p0).magnitude / Mathf.Max(0.0005f, 0.25f * Mathf.Min(b.HW, b.HL))), 1, 64);
            for (int i = 1; i <= steps; i++)
            {
                Vector3 p = Vector3.Lerp(p0, p1, (float)i / steps);
                if (p.y > b.YMax + margin || p.y < b.YMin - margin) continue;
                Vector2 d = new Vector2(p.x, p.z) - b.C;
                if (Mathf.Abs(Vector2.Dot(d, b.F)) <= b.HL + margin && Mathf.Abs(Vector2.Dot(d, b.R)) <= b.HW + margin)
                {
                    hit = p; return true;
                }
            }
            return false;
        }
    }
}
