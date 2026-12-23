using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>
    /// Hull-to-hull collisions between vessels and submarines. The game moves ships kinematically
    /// (Translate every fixed step, rigidbody X/Z frozen), so PhysX can only separate overlapping hulls
    /// vertically: the lighter ship gets pushed under water. Here PhysX contacts between hulls are disabled
    /// and the collision is resolved on the sea plane with momentum, sideways drift and yaw.
    /// </summary>
    internal static class ShipCollisions
    {
        private const float Kn = 0.514444f;           // m/s per knot
        private const float U2M = Constants.UNITY_TO_METER;
        private const float M2U = Constants.METER_TO_UNITY;

        internal sealed class Motion
        {
            public Vector2 DriftMs;   // sideways push, m/s (x, z)
            public float YawDegS;     // turn given by impacts, deg/s
        }

        private sealed class Pair
        {
            public double LastContact = -1e9;
            public double LastIgnore = -1e9;
            public bool InContact;
            public double SuspendedUntil = -1e9;
        }

        private static readonly Dictionary<ObjectBase, Motion> Motions = new Dictionary<ObjectBase, Motion>();
        private static readonly Dictionary<long, Pair> Pairs = new Dictionary<long, Pair>();
        private static readonly List<ObjectBase> Ships = new List<ObjectBase>(128);

        /// <summary>Raised on every damaging impact: (a, b, energy MJ).</summary>
        internal static event Action<ObjectBase, ObjectBase, float> Impact;

        public static void Reset()
        {
            Motions.Clear(); Pairs.Clear(); Ships.Clear(); ColCache.Clear();
        }

        private static long Key(ObjectBase a, ObjectBase b)
        {
            int ia = a.GetInstanceID(), ib = b.GetInstanceID();
            if (ia > ib) { int t = ia; ia = ib; ib = t; }
            return ((long)ia << 32) ^ (uint)ib;
        }

        private const float MaxSuspend = 60f;

        internal static bool Suspend(ObjectBase a, ObjectBase b, float seconds)
        {
            if (a == null || b == null || a == b) return false;
            long k = Key(a, b);
            if (!Pairs.TryGetValue(k, out var pr)) { pr = new Pair(); Pairs[k] = pr; }
            pr.SuspendedUntil = GameTime.missionElapsedTime + Mathf.Clamp(seconds, 0f, MaxSuspend);
            return true;
        }

        public static void FixedStep(float dt)
        {
            if (!Plugin.ShipCollisions.Value || dt <= 0f) return;
            Ships.Clear();
            var all = Singleton<ObjectsManager>.Instance?._listOfAllUnits;
            if (all == null) return;
            foreach (var o in all)
            {
                // wrecks stay solid until they are gone or below the keels (vertical test), so a rammer cannot push them under
                if (o == null || !Hull.IsShip(o) || (!o.IsDestroyed && !o.HasControl)) continue;
                if (o._obp == null || o.Compartments == null) continue;
                Ships.Add(o);
            }
            double now = GameTime.missionElapsedTime;
            for (int i = 0; i < Ships.Count; i++)
            {
                var a = Ships[i];
                var ha = Hull.Of(a); if (ha == null) continue;
                var ba = ha.BoxOf(a);
                for (int j = i + 1; j < Ships.Count; j++)
                {
                    var b = Ships[j];
                    var hb = Hull.Of(b); if (hb == null) continue;
                    var bb = hb.BoxOf(b);
                    float reach = ba.HL + bb.HL + 0.6f * (ha.L + hb.L); // start ignoring PhysX contacts well before touching
                    if ((ba.C - bb.C).sqrMagnitude > reach * reach) continue;
                    long k = Key(a, b);
                    if (!Pairs.TryGetValue(k, out var pr)) { pr = new Pair(); Pairs[k] = pr; }
                    if (now - pr.LastIgnore > 0.5 || now < pr.LastIgnore) { IgnorePhysX(a, b); pr.LastIgnore = now; }
                    if (pr.SuspendedUntil > now)
                    {
                        // held together by another mod: no push, no damage; still "in contact", so letting go is not a new impact
                        if (pr.SuspendedUntil - now > MaxSuspend) pr.SuspendedUntil = -1e9; // clock went back (another mission)
                        else { pr.InContact = true; pr.LastContact = now; continue; }
                    }
                    if (ba.YMax < bb.YMin || bb.YMax < ba.YMin) { pr.InContact = false; continue; }
                    if (!Sat.Overlap(ba, bb, out var n, out var depth, out var cp)) { if (now - pr.LastContact > 2.0) pr.InContact = false; continue; }
                    Resolve(a, ha, ba, b, hb, bb, n, depth, cp, pr, now, dt);
                }
            }
            ApplyMotions(dt);
        }

        private static void IgnorePhysX(ObjectBase a, ObjectBase b)
        {
            try
            {
                var ca = Colliders(a); var cb = Colliders(b);
                foreach (var x in ca)
                {
                    if (x == null || !x.enabled || !((Component)x).gameObject.activeInHierarchy) continue;
                    foreach (var y in cb)
                    {
                        if (y == null || !y.enabled || !((Component)y).gameObject.activeInHierarchy) continue;
                        Physics.IgnoreCollision(x, y, true);
                    }
                }
            }
            catch (Exception e) { Plugin.Trace("IgnorePhysX: " + e.Message); }
        }

        private static readonly List<Collider> Tmp = new List<Collider>();
        private static readonly Dictionary<ObjectBase, KeyValuePair<double, List<Collider>>> ColCache = new Dictionary<ObjectBase, KeyValuePair<double, List<Collider>>>();
        private static List<Collider> Colliders(ObjectBase o)
        {
            double now = GameTime.missionElapsedTime;
            if (ColCache.TryGetValue(o, out var c) && now - c.Key < 3.0 && now >= c.Key) return c.Value;
            var list = new List<Collider>();
            Tmp.Clear();
            ((Component)o).GetComponentsInChildren(true, Tmp);
            foreach (var x in Tmp)
            {
                if (x == null || x.isTrigger) continue;
                var owner = ((Component)x).GetComponentInParent<ObjectBase>();
                if (owner != null && owner != o) continue; // aircraft on deck and other units parented to the ship
                list.Add(x);
            }
            ColCache[o] = new KeyValuePair<double, List<Collider>>(now, list);
            return list;
        }

        private static Vector2 Vel(ObjectBase o)
        {
            Vector3 f = ((Component)o).transform.forward; f.y = 0f; f.Normalize();
            Vector2 v = new Vector2(f.x, f.z) * (o._velocityInKnots * Kn);
            if (Motions.TryGetValue(o, out var m)) v += m.DriftMs;
            return v;
        }

        private static Motion Mo(ObjectBase o)
        {
            if (!Motions.TryGetValue(o, out var m)) { m = new Motion(); Motions[o] = m; }
            return m;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static void Resolve(ObjectBase a, Hull ha, Hull.Box ba, ObjectBase b, Hull hb, Hull.Box bb,
                                    Vector2 n, float depth, Vector2 cp, Pair pr, double now, float dt)
        {
            float ma = ha.MassT * 1000f, mb = hb.MassT * 1000f;
            Vector2 va = Vel(a), vb = Vel(b);
            float vn = Vector2.Dot(va - vb, n); // > 0: closing
            bool newContact = !pr.InContact;
            pr.InContact = true;
            pr.LastContact = now;

            // positional correction on the sea plane (half the penetration per step, mass weighted)
            float wa = mb / (ma + mb), wb = ma / (ma + mb);
            Vector2 corr = n * (depth * 0.5f);
            Move(a, -corr * wa);
            Move(b, corr * wb);

            if (vn <= 0.02f) return;
            float kna = a._velocityInKnots, knb = b._velocityInKnots;
            bool bowA = IsBowStrike(a, ha, ba, cp, n), bowB = IsBowStrike(b, hb, bb, cp, -n);
            float e = newContact ? Mathf.Clamp01(Plugin.Restitution.Value) : 0f;
            float mu = ma * mb / (ma + mb);
            float J = (1f + e) * mu * vn;                 // N s
            Vector2 dva = -n * (J / ma), dvb = n * (J / mb);
            Kick(a, ha, ba, dva, cp, J / ma, -n);
            Kick(b, hb, bb, dvb, cp, J / mb, n);

            if (!newContact) return; // grinding: momentum only, damage once per contact
            if (a.IsDestroyed || b.IsDestroyed) { Plugin.Trace($"Contact with wreck {Damage.SafeName(a.IsDestroyed ? a : b)}: physics only"); return; }
            float mj = 0.5f * mu * vn * vn * (1f - e * e) / 1e6f;
            Plugin.Log($"Collision {Damage.SafeName(a)} / {Damage.SafeName(b)}: closing {vn / Kn:0.0} kn, {mj:0.00} MJ, depth {depth * U2M:0.0} m");
            Vector3 p3 = new Vector3(cp.x, 0f, cp.y);
            Damage.ImpactEffect(p3 + Vector3.up * (2f * M2U), PowerOfShare(mj, 1f));
            try { Impact?.Invoke(a, b, mj); } catch (Exception ex) { Plugin.Log("Impact handler: " + ex.Message); }
            try { RamJobs.OnContact(a, b, mj, bowA, bowB); } catch (Exception ex) { Plugin.Log("Ram contact: " + ex.Message); }
            var sa = ShipSpecs.Of(a); var sb = ShipSpecs.Of(b);
            bool ramA = bowA && !bowB && sa.RamFactor > 1f, ramB = bowB && !bowA && sb.RamFactor > 1f;
            // a ram concentrates the blow: it is never a harmless bump when it lands squarely
            if (mj < Plugin.MinEnergyMJ.Value && !((ramA || ramB) && mj * Math.Max(sa.RamFactor, sb.RamFactor) >= Plugin.MinEnergyMJ.Value)) { Alert(a, b, false); return; }

            float shareA, shareB;
            if (bowA && bowB) { shareA = shareB = 0.5f; }
            else if (bowA) { shareA = Plugin.BowShare.Value; shareB = 1f - shareA; }
            else if (bowB) { shareB = Plugin.BowShare.Value; shareA = 1f - shareB; }
            else { shareA = shareB = 0.5f; }
            if (ramA) { shareA /= sa.RamFactor; shareB = 1f - shareA; }
            if (ramB) { shareB /= sb.RamFactor; shareA = 1f - shareB; }
            float pa = PowerOfShare(mj, shareA), pb = PowerOfShare(mj, shareB);
            if (ramA) pb *= sa.RamFactor;
            if (ramB) pa *= sb.RamFactor;
            // ram against ram, bow to bow: no ram bonus, but each bronze beak still bites the other's bow (catheads and stem)
            if (bowA && bowB) { if (sb.RamFactor > 1f) pa *= Mathf.Sqrt(sb.RamFactor); if (sa.RamFactor > 1f) pb *= Mathf.Sqrt(sa.RamFactor); }
            pa /= sa.HullStrength; pb /= sb.HullStrength;
            if (ramA || ramB || sa.HullStrength != 1f || sb.HullStrength != 1f)
                Plugin.Log($"  specs: {(ramA ? "ram A x" + sa.RamFactor.ToString("0.#") : ramB ? "ram B x" + sb.RamFactor.ToString("0.#") : bowA && bowB ? "rams head-on" : "no ram")}, hull strength {sa.HullStrength:0.##}/{sb.HullStrength:0.##}; powers {pa:0.0}/{pb:0.0}");
            int fa = Plugin.CollisionFires.Value && pa > 60f ? 1 : 0, fb = Plugin.CollisionFires.Value && pb > 60f ? 1 : 0;
            if (bowA && !bowB) SinkIntegration.NoteRam(b, a, p3, pb);
            if (bowB && !bowA) SinkIntegration.NoteRam(a, b, p3, pa);
            Plugin.Log($"  speeds before {Damage.SafeName(a)} {kna:0.0} kn, {Damage.SafeName(b)} {knb:0.0} kn; bow strike: {(bowA ? "A" : bowB ? "B" : "none")}; shares {shareA:0.00}/{shareB:0.00}");
            // a bow takes its damage concentrated at the stem, a struck side over a gash as long as the other ship's beam (or more)
            Damage.Apply(a, b, HitPoint(a, ha, ba, cp), new Vector3(ba.F.x, 0f, ba.F.y), bowA ? 0.05f * ha.L : Mathf.Max(hb.W, 0.12f * ha.L), pa, fa, bowA ? "ramming (bow)" : "collision");
            Damage.Apply(b, a, HitPoint(b, hb, bb, cp), new Vector3(bb.F.x, 0f, bb.F.y), bowB ? 0.05f * hb.L : Mathf.Max(ha.W, 0.12f * hb.L), pb, fb, bowB ? "ramming (bow)" : "collision");
            Alert(a, b, true);
        }

        private static float PowerOfShare(float mj, float share) => Damage.PowerFromEnergy(mj * share, Plugin.ShipDamageScale.Value);

        private static bool IsBowStrike(ObjectBase o, Hull h, in Hull.Box box, Vector2 cp, Vector2 nOut)
        {
            float u = Vector2.Dot(cp - box.C, box.F);              // along the hull
            bool forward = u > 0.3f * box.HL;
            bool facing = Vector2.Dot(box.F, nOut) > 0.5f;         // heading into the contact
            return forward && facing && o._velocityInKnots > 1f;
        }

        /// <summary>Point on this hull where the damage goes.</summary>
        private static Vector3 HitPoint(ObjectBase o, Hull h, in Hull.Box box, Vector2 cp)
        {
            Vector2 p = Sat.Clamp(box, cp);
            // at the waterline: the game scales system damage by 0.1 for hits below the surface,
            // while hull damage (and the flooding that follows) is the same
            float y;
            if (o is Submarine && o.isSubmerged()) y = 0.5f * (box.YMin + box.YMax);
            else y = 0.5f * Constants.METER_TO_UNITY;
            return new Vector3(p.x, y, p.y);
        }

        private static void Kick(ObjectBase o, Hull h, in Hull.Box box, Vector2 dv, Vector2 cp, float jPerMass, Vector2 dir)
        {
            Vector2 f = box.F;
            float along = Vector2.Dot(dv, f);
            Vector2 lateral = dv - f * along;
            try { o._velocityInKnots += along / Kn; } catch { }
            var m = Mo(o);
            m.DriftMs += lateral;
            // yaw from the off-centre impulse: I = m (L^2 + W^2) / 12, in metres
            float L = h.L * U2M, W = h.W * U2M;
            float iPerMass = (L * L + W * W) / 12f;
            Vector2 r = (cp - box.C) * U2M;
            float dOmega = Cross(r, dv) / Mathf.Max(1f, iPerMass);   // rad/s, counter-clockwise in (x, z)
            m.YawDegS += -dOmega * Mathf.Rad2Deg;                     // Unity yaw is clockwise seen from above
            m.YawDegS = Mathf.Clamp(m.YawDegS, -6f, 6f);
        }

        private static void Move(ObjectBase o, Vector2 d)
        {
            if (d.sqrMagnitude < 1e-14f) return;
            var t = ((Component)o).transform;
            t.position += new Vector3(d.x, 0f, d.y);
        }

        private static readonly List<ObjectBase> Dead = new List<ObjectBase>();
        private static void ApplyMotions(float dt)
        {
            Dead.Clear();
            float kl = Mathf.Exp(-dt / Mathf.Max(0.5f, Plugin.LateralDragSeconds.Value));
            float ky = Mathf.Exp(-dt / Mathf.Max(0.5f, Plugin.YawDragSeconds.Value));
            foreach (var kv in Motions)
            {
                var o = kv.Key; var m = kv.Value;
                if (o == null || o.IsDestroyed) { Dead.Add(o); continue; }
                var t = ((Component)o).transform;
                if (m.DriftMs.sqrMagnitude > 1e-6f)
                    t.position += new Vector3(m.DriftMs.x, 0f, m.DriftMs.y) * (M2U * dt);
                if (Mathf.Abs(m.YawDegS) > 1e-3f)
                    t.RotateAround(t.position, Vector3.up, m.YawDegS * dt);
                m.DriftMs *= kl; m.YawDegS *= ky;
                if (m.DriftMs.sqrMagnitude < 1e-4f && Mathf.Abs(m.YawDegS) < 1e-3f) Dead.Add(o);
            }
            foreach (var o in Dead) Motions.Remove(o);
        }

        private static void Alert(ObjectBase a, ObjectBase b, bool damaging)
        {
            if (!Plugin.CollisionAlerts.Value) return;
            try
            {
                var me = Globals._playerTaskforce;
                ObjectBase own = a._taskforce == me ? a : b._taskforce == me ? b : null;
                if (own == null) return;
                ObjectBase other = own == a ? b : a;
                if (RamJobs.IsRamming(a, b) || RamJobs.IsRamming(b, a)) return; // the ram job reports itself
                string txt = damaging ? $"Collision with {Damage.Display(other)}!" : $"Touched {Damage.Display(other)}.";
                Globals._mainGameViewModel?.RaiseAlert(own, txt);
            }
            catch { }
        }
    }
}
