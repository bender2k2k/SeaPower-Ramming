using System;
using System.Reflection;
using HarmonyLib;
using SeaPower;

namespace RammingCollisions
{
    internal static class Patches
    {
        // >0 while a player-level cease fire is being given to a formation
        [ThreadStatic] private static int _formationCeaseFire;

        public static void InstallCore(Harmony h)
        {
            Try(h, AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.CeaseFire)), post: nameof(CeaseFirePost));
            Try(h, AccessTools.Method(typeof(UnitFormation), nameof(UnitFormation.CeaseFire)), pre: nameof(FormationCfPre), fin: nameof(FormationCfFin));
            Try(h, AccessTools.Method(typeof(UnitFormation), nameof(UnitFormation.AllReturnToFormation)), pre: nameof(FormationCfPre), fin: nameof(FormationCfFin));
            Try(h, AccessTools.Method(typeof(SystemCompartment), nameof(SystemCompartment.AddCompartmentFire)), pre: nameof(AddFirePre));
            Try(h, AccessTools.Method(typeof(Blastzone), "OnHitUnit"), pre: nameof(OnHitUnitPre));
            Try(h, AccessTools.PropertySetter(typeof(ObjectCollisionAvoidance), nameof(ObjectCollisionAvoidance.UnitToAvoid)), pre: nameof(UnitToAvoidPre));
        }

        /// <summary>Collision blasts do not start fires (unless CollisionFires is on).</summary>
        private static bool AddFirePre() => !Damage.SuppressFire;

        /// <summary>A collision blast damages only the ship it is meant for.</summary>
        private static bool OnHitUnitPre(ObjectBase hitObject) => Damage.BlastTarget == null || hitObject == Damage.BlastTarget;

        private static void Try(Harmony h, MethodBase m, string pre = null, string post = null, string fin = null)
        {
            if (m == null) { Plugin.Log($"Patch target not found ({pre ?? post ?? fin})"); return; }
            try
            {
                h.Patch(m,
                    prefix: pre != null ? new HarmonyMethod(typeof(Patches), pre) : null,
                    postfix: post != null ? new HarmonyMethod(typeof(Patches), post) : null,
                    finalizer: fin != null ? new HarmonyMethod(typeof(Patches), fin) : null);
            }
            catch (Exception e) { Plugin.Log($"Patch {m.DeclaringType?.Name}.{m.Name} failed: {e.Message}"); }
        }

        /// <summary>
        /// A cease fire given by a commander (X key, formation menu, return to formation) ends a ram order.
        /// The game's AI also calls CeaseFire(report: false) to manage its own weapons: those do not.
        /// </summary>
        private static void CeaseFirePost(ObjectBase __instance, bool report)
        {
            try
            {
                if (!RamJobs.IsRammer(__instance)) return;
                if (report || _formationCeaseFire > 0) RamJobs.Cancel(__instance, "cease fire");
            }
            catch { }
        }

        private static void FormationCfPre() { _formationCeaseFire++; }
        private static Exception FormationCfFin(Exception __exception) { if (_formationCeaseFire > 0) _formationCeaseFire--; return __exception; }

        /// <summary>A ramming ship does not avoid anything (the target still tries to avoid it).</summary>
        private static void UnitToAvoidPre(ObjectCollisionAvoidance __instance, ref ObjectBase value)
        {
            try
            {
                if (value != null && RamJobs.IsRammer(__instance.ParentObjectBase)) value = null;
            }
            catch { }
        }
    }
}
