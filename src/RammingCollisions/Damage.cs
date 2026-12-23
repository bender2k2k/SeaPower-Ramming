using System;
using System.Collections.Generic;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    internal static class Damage
    {
        // Warhead power grows roughly with the square root of the charge: FAB-250 = 30, FAB-500 = 43, Harpoon (221 kg) = 45.
        private const float PowerExp = 0.51f;

        public static float PowerFromEnergy(float mj, float scale)
        {
            if (mj <= 0f) return 0f;
            return Plugin.PowerPerMJ.Value * Mathf.Pow(mj, Plugin.EnergyExponent.Value) * scale;
        }

        /// <summary>Combines two warhead powers as if their charges were added.</summary>
        public static float Combine(float p1, float p2)
        {
            if (p1 <= 0f) return Mathf.Max(0f, p2);
            if (p2 <= 0f) return p1;
            return Mathf.Pow(Mathf.Pow(p1, 1f / PowerExp) + Mathf.Pow(p2, 1f / PowerExp), PowerExp);
        }

        public static AmmunitionParameters.ImpactSize SizeFor(float power)
        {
            if (power < 4f) return AmmunitionParameters.ImpactSize.VerySmall;
            if (power < 9f) return AmmunitionParameters.ImpactSize.Small;
            if (power < 20f) return AmmunitionParameters.ImpactSize.SemiSmall;
            if (power < 40f) return AmmunitionParameters.ImpactSize.Medium;
            if (power < 80f) return AmmunitionParameters.ImpactSize.Large;
            return AmmunitionParameters.ImpactSize.VeryLarge;
        }

        public static float RadiusFor(AmmunitionParameters.ImpactSize size)
        {
            var dv = Globals._damageValues;
            if (dv == null) return 0.01f;
            switch (size)
            {
                case AmmunitionParameters.ImpactSize.Tiny: return dv._impactSizeTiny;
                case AmmunitionParameters.ImpactSize.VerySmall: return dv._impactSizeVerySmall;
                case AmmunitionParameters.ImpactSize.Small: return dv._impactSizeSmall;
                case AmmunitionParameters.ImpactSize.SemiSmall: return dv._impactSizeSemiSmall;
                case AmmunitionParameters.ImpactSize.Medium: return dv._impactSizeMedium;
                case AmmunitionParameters.ImpactSize.Large: return dv._impactSizeLarge;
                default: return dv._impactSizeVeryLarge;
            }
        }

        /// <summary>True while a collision blast is applied with CollisionFires off: the game's own fire roll is skipped.</summary>
        internal static bool SuppressFire;
        /// <summary>The unit a collision blast is meant for: the blast radius must not hurt the other ship (the rammer's bow is right there).</summary>
        internal static ObjectBase BlastTarget;

        /// <summary>One blast of the given power, through the game's own pipeline (flooding, systems, fires), without explosion visual.</summary>
        private static void Blast(ObjectBase target, ObjectBase source, Vector3 worldPoint, float power, int fire, string what)
        {
            var size = SizeFor(power);
            var ap = new AmmunitionParameters
            {
                _type = Ammunition.Type.Missile,
                _warheadType = AmmunitionParameters.WarheadType.HighExplosive,
                _warheadPower = power,
                _warheadDudPower = power,
                _damageMultiplier = 1f,
                _impactSize = size,
                _impactSizeUnity = RadiusFor(size),
                _penetration = AmmunitionParameters.Penetration.Always,
                _addFire = fire,
            };
            try { ap._displayedName = what; } catch { }
            Vector3 centre = ((Component)target).transform.position;
            Vector3 dir = centre - worldPoint; dir.y = 0f;
            if (dir.sqrMagnitude < 1e-10f) dir = ((Component)target).transform.forward;
            dir.Normalize();
            // start just outside the hull so that the game's raycast finds the struck collider
            Vector3 p = worldPoint - dir * (3f * Constants.METER_TO_UNITY);
            var bz = new Blastzone(ap, p, dir, source);
            bz._isSecondaryExplosion = true; // a hull breach is not stopped by belt armour
            SuppressFire = !Plugin.CollisionFires.Value;
            BlastTarget = target;
            try { bz.CreateExplosion(target); }
            finally { SuppressFire = false; BlastTarget = null; }
        }

        /// <summary>
        /// Applies a collision damage of total power P to a unit. Above SplitPower the damage is spread over several
        /// blasts along the hull around the contact (a long gash, as several warheads would do), with the same
        /// equivalent total: n blasts of P / n^0.51.
        /// </summary>
        public static void Apply(ObjectBase target, ObjectBase source, Vector3 worldPoint, Vector3 hullAxis, float spanU, float power, int fire, string what)
        {
            if (target == null || target.IsDestroyed || power < 0.5f) return;
            try
            {
                float before = Integrity(target), floodBefore = Flooding(target);
                int n = Mathf.Clamp(Mathf.CeilToInt(power / Mathf.Max(10f, Plugin.SplitPower.Value)), 1, 5);
                float each = power / Mathf.Pow(n, PowerExp);
                hullAxis.y = 0f; if (hullAxis.sqrMagnitude > 1e-12f) hullAxis.Normalize();
                for (int i = 0; i < n; i++)
                {
                    float f = n == 1 ? 0f : (i / (float)(n - 1) - 0.5f);
                    Vector3 p = worldPoint + hullAxis * (f * spanU);
                    Blast(target, source, p, each, i == n / 2 ? fire : 0, what);
                }
                Plugin.Log($"Damage: {what} -> {target.getUIDAndName()} power {power:0.0} as {n} x {each:0.0} ({SizeFor(each)}); integrity {before:0}%, flooding {floodBefore:0}% before");
                Later.Add(new Pending { Due = GameTime.missionElapsedTime + 3.0, O = target, Before = before, FloodBefore = floodBefore });
            }
            catch (Exception e)
            {
                Plugin.Log($"Damage failed on {SafeName(target)}: {e.Message}");
            }
        }

        private sealed class Pending { public double Due; public ObjectBase O; public float Before, FloodBefore; }
        private static readonly List<Pending> Later = new List<Pending>();

        /// <summary>The game applies part of the damage over the next frames: report the result a few seconds later.</summary>
        public static void TickReports()
        {
            if (Later.Count == 0) return;
            double now = GameTime.missionElapsedTime;
            for (int i = Later.Count - 1; i >= 0; i--)
            {
                var p = Later[i];
                if (now < p.Due && now >= p.Due - 60.0) continue;
                Later.RemoveAt(i);
                if (p.O == null) continue;
                string state = p.O.IsDestroyed ? "destroyed" : (p.O.Compartments != null && p.O.Compartments._isSinking ? "sinking" : "afloat");
                Plugin.Log($"  after 3 s: {SafeName(p.O)} integrity {p.Before:0}% -> {Integrity(p.O):0}%, flooding {p.FloodBefore:0}% -> {Flooding(p.O):0}%, {state}");
            }
        }

        public static void ResetReports() { Later.Clear(); }

        public static float Integrity(ObjectBase o) { try { return o.Compartments != null ? o.Compartments.IntegrityPercentage : -1f; } catch { return -1f; } }
        public static float Flooding(ObjectBase o) { try { return o.Compartments != null ? o.Compartments.FloodingPercentage : -1f; } catch { return -1f; } }

        private static readonly Dictionary<string, Effect> EffectCache = new Dictionary<string, Effect>();

        public static void ImpactEffect(Vector3 p, float power)
        {
            try
            {
                string ammo = Plugin.CollisionEffectAmmo.Value;
                if (string.IsNullOrEmpty(ammo)) return;
                if (!EffectCache.TryGetValue(ammo, out var eff))
                {
                    eff = null;
                    try { eff = PointValueCalculator.GetAmmoParameters(ammo)?._dudExplosionEffect; } catch { }
                    EffectCache[ammo] = eff;
                }
                if (eff == null) return;
                Singleton<EffectsManager>.Instance.spawnEffect(new EffectParameters(eff, p, Quaternion.identity, power > 20f, Mathf.Clamp(power / 30f, 0.3f, 2f)));
            }
            catch { }
        }

        public static void Effect(Effect eff, Vector3 p, Quaternion rot)
        {
            if (eff == null) return;
            try { Singleton<EffectsManager>.Instance.spawnEffect(new EffectParameters(eff, p, rot, true)); } catch { }
        }

        public static string SafeName(ObjectBase o)
        {
            try { return o == null ? "null" : o.getUIDAndName(); } catch { return "?"; }
        }

        public static string Display(ObjectBase o)
        {
            try { var n = o.Name.Value; return string.IsNullOrEmpty(n) ? SafeName(o) : n; } catch { return SafeName(o); }
        }
    }
}
