using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>A ship (vessel or surfaced submarine) steering at flank speed on a collision course with another ship.</summary>
    internal sealed class ShipRam
    {
        public ObjectBase Rammer, Target;
        public double Start;
        public bool Done, ByAi, Hit;
        private bool _prevOverride, _setup;
        private float _lastCourse = -1f;
        private object _myCmd;
        private int _phase, _side;
        private double _nextTrace;
        private float _commit = -1f;      // heading held over the last length (no last-second helm)
        public string CancelledBy;
        public double HoldUntil; public float HoldCourse = -1f;   // hold a straight course (the target lost her nerve)

        public void Tick(double now)
        {
            if (Rammer == null || Rammer.IsDestroyed || Sinking(Rammer)) { End("rammer lost"); return; }
            if (Target == null || Target.IsDestroyed || Sinking(Target)) { End("target gone"); return; }
            if (now - Start > Plugin.ShipRamTimeoutMin.Value * 60.0) { Say($"Ram on {Damage.Display(Target)} abandoned: no contact."); End("timeout"); return; }
            if (!_setup)
            {
                _setup = true;
                _prevOverride = Rammer._playerCommandOverride;
                try { Rammer._playerCommandOverride = true; } catch { }
                try { Rammer.CollisionAvoidance.UnitToAvoid = null; } catch { }
                try { var f = Rammer.Formation; if (f != null) f.DetachUnit(Rammer); } catch (Exception e) { Plugin.Trace("Detach: " + e.Message); }
            }
            // a course given by someone else (the player, the AI, another mod) replaces the ram order
            try
            {
                var cur = Rammer.CourseCommand.Value;
                if (_myCmd != null && cur != null && !ReferenceEquals(cur, _myCmd)) { CancelledBy = "new course"; Say($"Ram on {Damage.Display(Target)} cancelled: new course ordered."); End("new course order"); return; }
            }
            catch { }
            var hull = Hull.Of(Rammer);
            var th = Hull.Of(Target);
            float maxKn = Mathf.Max(Rammer._velocityInKnots, 5f);
            try { if (Rammer is Vessel v) maxKn = Mathf.Max(maxKn, 0.95f * v.MaxForwardSpeedInKnots); } catch { }
            float s = maxKn * 0.514444f * Constants.METER_TO_UNITY;
            Vector3 p = ((Component)Rammer).transform.position, q = ((Component)Target).transform.position;
            Vector3 vt = VelocityOf(Target);
            float tKn = Target._velocityInKnots;
            Vector3 tf = ((Component)Target).transform.forward; tf.y = 0f; tf.Normalize();
            Vector3 tr = new Vector3(tf.z, 0f, -tf.x);
            float dist = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(q.x, q.z));
            float tl = th != null ? th.L : 0.002f;

            // The firing solution is worked from her BOW (the ram is half a length ahead of her pivot) and, once she is
            // close, with the speed she is really making (tired rowers, a turn just made), not her nominal top speed.
            Vector3 rf = ((Component)Rammer).transform.forward; rf.y = 0f; rf.Normalize();
            float hl = hull != null ? 0.5f * hull.L : 0f;
            Vector3 bow = p + rf * hl;
            float sNow = Rammer._velocityInKnots * 0.514444f * Constants.METER_TO_UNITY;
            float sLead = dist < 12f * Mathf.Max(2f * hl, tl) && sNow > 0.4f * s ? sNow : s;
            Vector3 aim = Intercept(bow, sLead, q, vt);
            Vector3 approach = aim - p; approach.y = 0f;
            // angle between our approach and the target's course: near 0 = stern chase (glancing blow), 90 = beam strike
            float cosA = approach.sqrMagnitude > 1e-12f && tKn > 2f ? Vector3.Dot(approach.normalized, tf) : 0f;
            bool canOvertake = maxKn > 1.25f * tKn + 3f;
            if (_phase == 0 && cosA > 0.5f && canOvertake && dist > 3f * tl) _phase = 1;   // set up a beam attack
            if (_phase == 1)
            {
                // station ahead of the target, on our side, then turn in
                if (_side == 0) _side = Vector3.Dot(p - q, tr) >= 0f ? 1 : -1;
                // how far ahead of her to take station: a few of her lengths, or what we cover in ~40 s (a galley sets up her
                // beam attack within a few hundred metres, a destroyer over half a mile)
                float d = Mathf.Max(4f * tl, Mathf.Min(0.6f * 1852f * Constants.METER_TO_UNITY, 40f * s));
                Vector3 station = q + tf * d + tr * (_side * 0.8f * d) + vt * Mathf.Min(120f, dist / Mathf.Max(s, 1e-5f));
                aim = station;
                Vector3 rel = p - q; rel.y = 0f;
                float bearingOff = Vector3.Angle(tf, rel); // 0 = right ahead of the target, 180 = astern
                if (bearingOff < 75f || (station - p).magnitude < 1.5f * tl) _phase = 2;
                if (!canOvertake) _phase = 2;
            }
            if (_phase == 2) aim = Intercept(bow, sLead, q, vt);
            if (now >= _nextTrace)
            {
                _nextTrace = now + 10.0;
                Plugin.Trace($"Ram {Damage.SafeName(Rammer)}: {Rammer._velocityInKnots:0.0}/{maxKn:0.0} kn, target {tKn:0.0} kn at {dist * Constants.UNITY_TO_METER / 1852f:0.00} nm, phase {_phase}, aspect cos {cosA:0.00}");
            }
            try { string txt = $"Ramming {Damage.Display(Target)}"; if (Rammer.CurrentOrderText.Value != txt) Rammer.CurrentOrderText.Value = txt; } catch { }
            float crs = Mathf.Atan2(aim.x - p.x, aim.z - p.z) * Mathf.Rad2Deg;
            // Committed: once her bow is within about a length of the target and she is on her line, the helm is steady.
            // The solution is no longer reworked, so she cannot twitch a few metres ahead or astern at the last second.
            if (_phase != 1 && hl > 0f)
            {
                float gap = dist - hl - 0.5f * tl;
                float head = ((Component)Rammer).transform.eulerAngles.y;
                if (_commit < 0f && gap < 1.5f * hl && Mathf.Abs(Mathf.DeltaAngle(head, crs)) < 4f) { _commit = crs; Plugin.Trace($"Ram {Damage.SafeName(Rammer)}: committed on {crs:0}"); }
                else if (_commit >= 0f && (gap > 4f * hl || Vector3.Dot(q - p, rf) < 0f)) _commit = -1f;      // she missed: work it out again
                if (_commit >= 0f) crs = _commit;
            }
            // she flinched: hold on straight, let her swerve into our bow (her side, her oars)
            if (HoldCourse >= 0f && now < HoldUntil) { Vector3 rel = q - p; if (Vector3.Dot(rel, ((Component)Rammer).transform.forward) > 0f) crs = HoldCourse; else HoldUntil = 0; }
            if (crs < 0f) crs += 360f;
            if (_lastCourse < 0f || Mathf.Abs(Mathf.DeltaAngle(crs, _lastCourse)) > 0.5f)
            {
                _lastCourse = crs;
                try { var cmd = new SetCourse(crs); _myCmd = cmd; Rammer.CourseCommand.Value = cmd; } catch (Exception e) { Plugin.Trace("SetCourse: " + e.Message); }
            }
            // In direct control the game does not steer to CourseCommand (only its Default state does): steer the rudder here.
            float delta = Mathf.DeltaAngle(((Component)Rammer).transform.eulerAngles.y, crs);
            float rudder = Mathf.Clamp(delta / 2f, -25f, 25f);
            if (Mathf.Abs(rudder) > 0.25f && Mathf.Abs(rudder) < 1f) rudder = Mathf.Sign(rudder);
            try { Rammer.setRudderAngle(rudder); } catch { }
            try { if (!Hit && Rammer.getTelegraph() < 5) Rammer.setTelegraph(5); } catch { }
        }

        public void OnImpact()
        {
            if (Hit) return;
            Hit = true;
            Plugin.Log($"Ram impact: {Damage.SafeName(Rammer)} at {Rammer._velocityInKnots:0.0} kn on {Damage.SafeName(Target)} ({Target._velocityInKnots:0.0} kn), phase {_phase}");
            Say($"{Damage.Display(Rammer)} has rammed {Damage.Display(Target)}!");
            try { Rammer.setTelegraph(Mathf.Clamp(Plugin.SpeedAfterImpact.Value, -1, 5)); } catch { }
            End("impact");
        }

        public void End(string reason)
        {
            if (Done) return;
            Done = true;
            try { if (Rammer != null && !Rammer.IsDestroyed) { Rammer.setRudderAngle(0f); Rammer._playerCommandOverride = Rammer._taskforce == Globals._playerTaskforce ? false : _prevOverride; Rammer.CurrentOrderText.Value = ""; } } catch { }
            // our SetCourse left in CourseCommand would override the commander's waypoints for good
            try { if (Rammer != null && _myCmd != null && ReferenceEquals(Rammer.CourseCommand.Value, _myCmd)) Rammer.CourseCommand.Value = null; } catch { }
            Plugin.Log($"Ram {Damage.SafeName(Rammer)} -> {Damage.SafeName(Target)} ended: {reason}");
        }

        private static bool Sinking(ObjectBase o) { try { return o.Compartments != null && o.Compartments._isSinking; } catch { return false; } }

        private static Vector3 VelocityOf(ObjectBase o)
        {
            Vector3 f = ((Component)o).transform.forward; f.y = 0f; f.Normalize();
            return f * (o._velocityInKnots * 0.514444f * Constants.METER_TO_UNITY);
        }

        /// <summary>Where a pursuer at speed s from p meets a target at q moving with velocity v (sea plane).</summary>
        private static Vector3 Intercept(Vector3 p, float s, Vector3 q, Vector3 v)
        {
            Vector3 d = q - p; d.y = 0f;
            float a = Vector3.Dot(v, v) - s * s, b = 2f * Vector3.Dot(d, v), c = Vector3.Dot(d, d);
            float t = -1f;
            if (Mathf.Abs(a) < 1e-12f) { if (b < 0f) t = -c / b; }
            else
            {
                float disc = b * b - 4f * a * c;
                if (disc >= 0f)
                {
                    float sq = Mathf.Sqrt(disc);
                    float t1 = (-b - sq) / (2f * a), t2 = (-b + sq) / (2f * a);
                    t = Mathf.Min(t1, t2); if (t < 0f) t = Mathf.Max(t1, t2);
                }
            }
            if (t < 0f || float.IsNaN(t)) t = d.magnitude / Mathf.Max(s, 1e-6f); // cannot catch it: chase its future position
            return q + v * Mathf.Min(t, 1800f);
        }

        private void Say(string text)
        {
            try
            {
                var me = Globals._playerTaskforce;
                if (Rammer != null && Rammer._taskforce == me) Globals._mainGameViewModel?.RaiseAlert(Rammer, text);
                else if (Target != null && Target._taskforce == me && Hit) Globals._mainGameViewModel?.RaiseAlert(Target, $"{Damage.Display(Target)} has been rammed!");
            }
            catch { }
        }
    }

    internal static class RamJobs
    {
        private static readonly Dictionary<ObjectBase, ShipRam> Jobs = new Dictionary<ObjectBase, ShipRam>();
        private static readonly List<ObjectBase> Ended = new List<ObjectBase>();

        public static void Reset()
        {
            foreach (var j in Jobs.Values) j.End("mission reset");
            Jobs.Clear();
        }

        public static bool IsRammer(ObjectBase o) => o != null && Jobs.TryGetValue(o, out var j) && !j.Done;
        public static bool IsRamming(ObjectBase o, ObjectBase target) => o != null && Jobs.TryGetValue(o, out var j) && !j.Done && j.Target == target;
        public static ObjectBase TargetOf(ObjectBase o) => o != null && Jobs.TryGetValue(o, out var j) && !j.Done ? j.Target : null;

        public static bool CanRam(ObjectBase rammer)
        {
            if (rammer == null || rammer.IsDestroyed || !Hull.IsShip(rammer)) return false;
            try { if (rammer.Compartments != null && rammer.Compartments._isSinking) return false; } catch { }
            try { if (rammer is Submarine && rammer.isSubmerged()) return true; } catch { }
            return true;
        }

        public static bool CanBeRammed(ObjectBase rammer, ObjectBase target)
        {
            if (target == null || target == rammer || target.IsDestroyed || !Hull.IsShip(target)) return false;
            if (rammer != null && target._taskforce == rammer._taskforce) return false;
            return true;
        }

        public static bool Start(ObjectBase rammer, ObjectBase target, bool byAi)
        {
            if (!Plugin.Enabled.Value || !CanRam(rammer) || !CanBeRammed(rammer, target)) return false;
            if (Jobs.TryGetValue(rammer, out var old) && !old.Done) old.End("new ram order");
            var job = new ShipRam { Rammer = rammer, Target = target, Start = GameTime.missionElapsedTime, ByAi = byAi };
            Jobs[rammer] = job;
            Plugin.Log($"Ram order{(byAi ? " (AI)" : "")}: {Damage.SafeName(rammer)} -> {Damage.SafeName(target)}");
            try
            {
                if (rammer._taskforce == Globals._playerTaskforce)
                    Globals._mainGameViewModel?.RaiseAlert(rammer, $"Ramming {Damage.Display(target)}: full speed, collision course.");
            }
            catch { }
            return true;
        }

        public static bool Hold(ObjectBase rammer, float seconds)
        {
            if (rammer == null || !Jobs.TryGetValue(rammer, out var j) || j.Done) return false;
            j.HoldCourse = ((Component)rammer).transform.eulerAngles.y; j.HoldUntil = GameTime.missionElapsedTime + seconds;
            Plugin.Log($"Ram {Damage.SafeName(rammer)}: holding course {j.HoldCourse:0} for {seconds:0} s");
            return true;
        }

        public static void Cancel(ObjectBase rammer, string reason)
        {
            if (rammer == null || !Jobs.TryGetValue(rammer, out var j) || j.Done) return;
            j.End(reason);
            try
            {
                if (rammer._taskforce == Globals._playerTaskforce)
                    Globals._mainGameViewModel?.RaiseAlert(rammer, $"Ram on {Damage.Display(j.Target)} cancelled.");
            }
            catch { }
        }

        public static void Tick()
        {
            if (Jobs.Count == 0) return;
            double now = GameTime.missionElapsedTime;
            Ended.Clear();
            foreach (var kv in Jobs)
            {
                var j = kv.Value;
                if (!j.Done) { try { j.Tick(now); } catch (Exception e) { Plugin.Log("Ram tick: " + e.Message); j.End("error"); } }
                if (j.Done) Ended.Add(kv.Key);
            }
            foreach (var k in Ended) Jobs.Remove(k);
        }

        /// <summary>
        /// Called by the collision engine on every new contact between two ships. A ram ends at a bow strike or at a
        /// heavy contact; after a light glancing blow the rammer keeps trying.
        /// </summary>
        public static void OnContact(ObjectBase a, ObjectBase b, float mj, bool bowA, bool bowB)
        {
            Check(a, b, mj, bowA);
            Check(b, a, mj, bowB);
        }

        private static void Check(ObjectBase rammer, ObjectBase other, float mj, bool bow)
        {
            if (!Jobs.TryGetValue(rammer, out var j) || j.Done || j.Target != other) return;
            if (bow || mj >= Plugin.RamEndEnergyMJ.Value) j.OnImpact();
            else Plugin.Log($"Ram {Damage.SafeName(rammer)}: glancing contact with {Damage.SafeName(other)} ({mj:0.0} MJ), keeps trying");
        }
    }
}
