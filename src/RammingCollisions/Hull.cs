using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>Hull geometry of a vessel or submarine, measured once in the ship's own frame (game units, 1 u = 67.2 m).</summary>
    internal sealed class Hull
    {
        public float L, W;          // length and beam
        public float Y0, Y1;        // local vertical extent (keel .. top)
        public float Zc, Xc;        // local centre of the box
        public float MassT;         // displacement in tonnes
        public float LengthM;

        private static readonly ConditionalWeakTable<ObjectBase, Hull> Cache = new ConditionalWeakTable<ObjectBase, Hull>();

        public static bool IsShip(ObjectBase o) => o is Vessel || o is Submarine;

        public static Hull Of(ObjectBase o)
        {
            if (o == null) return null;
            if (Cache.TryGetValue(o, out var h)) return h;
            h = Measure(o);
            if (h != null) Cache.Add(o, h);
            return h;
        }

        private static bool NotHull(string n)
        {
            if (string.IsNullOrEmpty(n)) return false; n = n.ToLowerInvariant();
            return n.StartsWith("oar_") || n.Contains("_oar") || n.StartsWith("rig_") || n.Contains("_rig_") || n.Contains("crew_") || n.StartsWith("legs_") || n.Contains("steer");
        }

        private static Hull Measure(ObjectBase ob)
        {
            var obp = ob._obp;
            if (obp == null) return null;
            var h = new Hull();
            float lengthM = obp._length;
            Bounds b = default;
            bool hasB = false;
            try { if (ob.Compartments != null) { b = ob.Compartments.getBounds(); hasB = true; } } catch { }
            if (lengthM < 1f) lengthM = hasB ? b.size.z * Constants.UNITY_TO_METER : 100f;
            h.LengthM = lengthM;
            h.L = Mathf.Max(lengthM * Constants.METER_TO_UNITY, 0.005f);
            h.W = hasB ? b.size.x : 0.12f * h.L;
            h.Y0 = -0.05f * h.L; h.Y1 = 0.12f * h.L;
            h.Zc = 0f; h.Xc = 0f;
            try
            {
                Transform root = ((Component)ob).transform;
                Matrix4x4 w2r = root.worldToLocalMatrix;
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = mf.sharedMesh;
                    if (mesh == null || mf.GetComponent<MeshRenderer>() == null) continue;
                    string mn = ((Object)mf.gameObject).name;
                    if (NotHull(mn) || NotHull(mesh.name)) continue; // oars, rig, crew, steering oars are not hull
                    var owner = mf.GetComponentInParent<ObjectBase>(true);
                    if (owner != null && owner != ob) continue;
                    Matrix4x4 M = w2r * mf.transform.localToWorldMatrix;
                    Vector3 cc = mesh.bounds.center, e = mesh.bounds.extents;
                    float za = float.MaxValue, zb = float.MinValue, xa = float.MaxValue, xb = float.MinValue, ya = float.MaxValue, yb = float.MinValue;
                    for (int i = 0; i < 8; i++)
                    {
                        var q = M.MultiplyPoint3x4(new Vector3(cc.x + ((i & 1) != 0 ? e.x : -e.x), cc.y + ((i & 2) != 0 ? e.y : -e.y), cc.z + ((i & 4) != 0 ? e.z : -e.z)));
                        za = Mathf.Min(za, q.z); zb = Mathf.Max(zb, q.z);
                        xa = Mathf.Min(xa, q.x); xb = Mathf.Max(xb, q.x);
                        ya = Mathf.Min(ya, q.y); yb = Mathf.Max(yb, q.y);
                    }
                    if (zb - za > 1.6f * h.L || xb - xa > h.L) continue; // water planes, effects
                    x0 = Mathf.Min(x0, xa); x1 = Mathf.Max(x1, xb);
                    y0 = Mathf.Min(y0, ya); y1 = Mathf.Max(y1, yb);
                    z0 = Mathf.Min(z0, za); z1 = Mathf.Max(z1, zb);
                }
                if (x1 > x0) { h.W = x1 - x0; h.Xc = 0.5f * (x0 + x1); }
                if (y1 > y0) { h.Y0 = y0; h.Y1 = y1; }
                if (z1 > z0)
                {
                    float lm = z1 - z0;
                    if (lm > 0.7f * h.L && lm < 1.3f * h.L) { h.L = lm; }
                    h.Zc = 0.5f * (z0 + z1);
                }
            }
            catch { }
            // the beam declared in the unit's ini is the truth (oars, rig and crew must not widen the hull)
            try
            {
                string folder = string.IsNullOrEmpty(obp._objectIniFolder) ? "vessels" : obp._objectIniFolder;
                var ini = Utils.openIniFile("/" + folder, "/" + obp._objectIniName + ".ini", false);
                float beam = ini != null ? ini.readValue("General", "Beam", 0f, performLogging: false) : 0f;
                if (beam > 0.5f) { float bw = beam * Constants.METER_TO_UNITY; if (h.W > 1.15f * bw) { h.W = bw; h.Xc = 0f; } }
            }
            catch { }
            h.W = Mathf.Clamp(h.W, 0.05f * h.L, 0.4f * h.L);
            h.Xc = Mathf.Clamp(h.Xc, -0.1f * h.W, 0.1f * h.W);
            if (h.Y1 - h.Y0 < 0.03f * h.L) h.Y1 = h.Y0 + 0.03f * h.L;
            float mass = 0f;
            if (ob is Vessel v && v.VP != null) mass = v.VP._displacement;
            else if (ob is Submarine s && s.SP != null) mass = s.SP._displacement;
            if (mass < 1f) mass = Mathf.Max(50f, 0.12f * lengthM * lengthM * 0.1f);
            h.MassT = mass;
            Plugin.Trace($"Hull {ob.getUIDAndName()}: L={h.L * Constants.UNITY_TO_METER:0} m W={h.W * Constants.UNITY_TO_METER:0.0} m Y={h.Y0 * Constants.UNITY_TO_METER:0.0}..{h.Y1 * Constants.UNITY_TO_METER:0.0} m mass={mass:0} t");
            return h;
        }

        /// <summary>World-space oriented box on the sea plane.</summary>
        public struct Box
        {
            public Vector2 C;   // centre (x, z)
            public Vector2 F;   // forward unit (x, z)
            public Vector2 R;   // right unit (x, z)
            public float HL, HW; // half length, half width
            public float YMin, YMax;
        }

        public Box BoxOf(ObjectBase ob)
        {
            Transform t = ((Component)ob).transform;
            Vector3 c3 = t.TransformPoint(new Vector3(Xc, 0f, Zc));
            Vector3 f3 = t.forward; f3.y = 0f;
            if (f3.sqrMagnitude < 1e-8f) f3 = Vector3.forward;
            f3.Normalize();
            var box = new Box
            {
                C = new Vector2(c3.x, c3.z),
                F = new Vector2(f3.x, f3.z),
                R = new Vector2(f3.z, -f3.x),
                HL = 0.5f * L,
                HW = 0.5f * W,
                YMin = t.position.y + Y0,
                YMax = t.position.y + Y1,
            };
            return box;
        }
    }
}
