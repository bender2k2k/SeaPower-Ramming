using System;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>
    /// The game's AI orders a ram when a ship has nothing else to fight with (Desperate), or also when an armed
    /// ship is already very close to a hostile ship (Aggressive). Only units not controlled by the human player, and never
    /// merchantmen (1.1.4).
    /// </summary>
    internal static class AiRam
    {
        private static double _next;
        private const float NmPerUnit = Constants.UNITY_TO_METER / 1852f;

        public static void Reset() { _next = 0; }

        public static void Tick()
        {
            string mode = Plugin.AiRamMode.Value;
            if (mode == "Off") return;
            double now = GameTime.missionElapsedTime;
            if (now < _next) return;
            _next = now + Mathf.Max(2f, Plugin.AiCheckSeconds.Value);
            bool aggressive = mode == "Aggressive";
            var all = Singleton<ObjectsManager>.Instance?._listOfAllUnits;
            if (all == null) return;
            foreach (var o in all)
            {
                try { Consider(o, aggressive); } catch (Exception e) { Plugin.Trace("AI ram: " + e.Message); }
            }
        }

        private static void Consider(ObjectBase o, bool aggressive)
        {
            if (o == null || o.IsDestroyed || !o.HasControl || !Hull.IsShip(o) || RamJobs.IsRammer(o)) return;
            var tf = o._taskforce;
            if (tf == null || tf == Globals._playerTaskforce || tf.IsCivilian) return;
            if (o._weaponStatus != ObjectBase.WeaponStatus.Free) return;
            if (!RamJobs.CanRam(o) || (o is Submarine && o.isSubmerged())) return;
            if (IsMerchant(o)) return;                           // merchantmen run or strike, they never ram
            var me = Hull.Of(o); if (me == null) return;
            bool armed = HasSurfaceWeapon(o);
            float range = armed ? (aggressive ? Plugin.AiAggressiveRangeNm.Value : 0f) : Plugin.AiShipRamRangeNm.Value;
            if (range <= 0f) return;
            ObjectBase best = null; float bestNm = range;
            Vector3 p = ((Component)o).transform.position;
            var known = tf.PlottingTable?.LocalVehicles;
            if (known == null) return;
            foreach (var kv in known)
            {
                var t = kv.Key;
                if (t == null || t.IsDestroyed || !Hull.IsShip(t) || t._taskforce == null) continue;
                if (t is Submarine && t.isSubmerged()) continue;
                if (tf.RelationshipTo(t._taskforce) != RelationsState.Hostile) continue;
                var th = Hull.Of(t); if (th == null) continue;
                if (me.MassT < Plugin.AiShipMassRatio.Value * th.MassT) continue;
                Vector3 q = ((Component)t).transform.position;
                float nm = new Vector2(q.x - p.x, q.z - p.z).magnitude * NmPerUnit;
                if (nm < bestNm) { bestNm = nm; best = t; }
            }
            if (best != null && RamJobs.Start(o, best, true))
                Plugin.Log($"AI ram: {Damage.SafeName(o)} ({(armed ? "armed, close" : "no anti-surface weapons")}) -> {Damage.SafeName(best)} at {bestNm:0.0} nm");
        }

        /// <summary>A merchantman: Role=Cargo/Civilian in her ini, or a ship built with no weapon systems at all and no ram.</summary>
        internal static bool IsMerchant(ObjectBase o)
        {
            var sp = ShipSpecs.Of(o);
            if (sp.Merchant) return true;
            if (sp.RamFactor > 1f || sp.RamWeapon.Length > 0) return false;
            try { var l = o._obp?._weaponSystems; return l == null || l.Count == 0; } catch { return false; }
        }

        /// <summary>Does the ship still have a working weapon with ammunition that can hit a ship?</summary>
        internal static bool HasSurfaceWeapon(ObjectBase o)
        {
            try
            {
                foreach (var ws in o._obp._weaponSystems)
                {
                    if (ws == null) continue;
                    try { if (ws.Inoperable.Value) continue; } catch { }
                    if (ws._loadedAmmunitionCount != null)
                        foreach (var kv in ws._loadedAmmunitionCount)
                            if (kv.Value > 0 && IsSurfaceAmmo(kv.Key)) return true;
                    if (ws._associatedAmmunitionNames != null && ws.hasAMagazine())
                        foreach (var n in ws._associatedAmmunitionNames)
                            if (ws.getMagazineAmmoCount(n) > 0 && IsSurfaceAmmo(n)) return true;
                }
            }
            catch { return true; } // when in doubt, consider it armed
            return false;
        }

        private static bool IsSurfaceAmmo(string name)
        {
            AmmunitionParameters ap = null;
            try { ap = PointValueCalculator.GetAmmoParameters(name); } catch { }
            if (ap == null || ap._warheadPower <= 0f) return false;
            if (ap._targetType == Ammunition.Target.ASuW) return true;
            // guns are dual purpose
            return ap._type == Ammunition.Type.Projectile && ap._warheadPower >= 2f;
        }
    }
}
