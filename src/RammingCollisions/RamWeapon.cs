using System;
using HarmonyLib;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>
    /// The ram as a weapon, for ships built around one (galleys): [Ramming] RamWeapon=&lt;ammunition&gt;. Firing it at a
    /// ship orders the ram (nothing is launched); one round is shown when the ram is ready, none while a ram is under
    /// way; cease fire calls it off. Such ships have no "Ram..." entry in the right-click menu.
    /// </summary>
    internal static class RamWeapon
    {
        static float _clock;

        public static void Install(Harmony h)
        {
            try { h.Patch(AccessTools.Method(typeof(WeaponSystemLauncher), nameof(WeaponSystemLauncher.launch)), prefix: new HarmonyMethod(typeof(RamWeapon), nameof(LaunchPre))); }
            catch (Exception e) { Plugin.Log("RamWeapon patch: " + e.Message); }
            try { h.Patch(AccessTools.Method(typeof(WeaponSystemLauncher), nameof(WeaponSystemLauncher.OnUpdate)), prefix: new HarmonyMethod(typeof(RamWeapon), nameof(UpdatePre))); }
            catch (Exception e) { Plugin.Log("RamWeapon update patch: " + e.Message); }
            try { h.Patch(AccessTools.Method(typeof(ObjectBase), nameof(ObjectBase.HandleEngageTasks)), prefix: new HarmonyMethod(typeof(RamWeapon), nameof(TasksPre))); }
            catch (Exception e) { Plugin.Log("RamWeapon tasks patch: " + e.Message); }
        }

        public static bool Has(ObjectBase o) => o != null && ShipSpecs.Of(o).RamWeapon.Length > 0;

        /// <summary>
        /// First gate: the ship's own list of engagements, before the game looks for a launcher, checks its rounds
        /// or its arcs. A ram order on that list is carried out and taken off at once.
        /// </summary>
        static void TasksPre(ObjectBase __instance)
        {
            try
            {
                var list = __instance._currentEngageTasks; if (list == null || list.Count == 0) return;
                string w = ShipSpecs.Of(__instance).RamWeapon; if (w.Length == 0) return;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var t = list[i]; if (t == null || !string.Equals(t._ammoId, w, StringComparison.OrdinalIgnoreCase)) continue;
                    var target = t._targetObject; int uid = t._uid;
                    list.RemoveAt(i);
                    try { __instance.EndAlignment(uid, "RammingCollisions"); } catch { }
                    Order(null, __instance, target);
                }
            }
            catch (Exception e) { Plugin.Log("Ram weapon (tasks): " + e.Message); }
        }

        /// <summary>
        /// The order is taken as soon as the "launcher" picks up the engagement, before the game's own firing drill
        /// (range, reload from the magazine, alignment): a ram needs none of it, and the drill can hold the shot for
        /// ever when the single dummy tube is loaded with another round (a boarding party).
        /// </summary>
        static bool UpdatePre(WeaponSystemLauncher __instance)
        {
            try
            {
                if (!__instance._executingEngageTask) return true;
                if (!IsRamShot(__instance, out var ship)) return true;
                Order(__instance, ship, __instance._targetObject);
            }
            catch (Exception e) { Plugin.Log("Ram weapon (update): " + e.Message); }
            return true;
        }

        static bool IsRamShot(WeaponSystemLauncher l, out ObjectBase ship)
        {
            ship = null; string ammo = null;
            try { ship = l._baseObject; ammo = l._ammoForEngage?._ap?._ammunitionFileName; } catch { }
            if (ship == null || string.IsNullOrEmpty(ammo)) return false;
            var spec = ShipSpecs.Of(ship);
            return spec.RamWeapon.Length > 0 && string.Equals(ammo, spec.RamWeapon, StringComparison.OrdinalIgnoreCase);
        }

        static bool LaunchPre(WeaponSystemLauncher __instance, ObjectBase targetObject, ref bool __result)
        {
            if (!IsRamShot(__instance, out var ship)) return true;
            __result = false;
            Order(__instance, ship, targetObject);
            return false;
        }

        static void Order(WeaponSystemLauncher launcher, ObjectBase ship, ObjectBase targetObject)
        {
            try
            {
                if (!Plugin.Enabled.Value) { }
                else if (RamJobs.IsRammer(ship)) { }
                else if (targetObject == null || !(targetObject is Vessel || targetObject is Submarine)) Alert(ship, "Ram: the target must be a ship.");
                else if (!RamJobs.CanBeRammed(ship, targetObject)) Alert(ship, $"Ram: {Damage.Display(targetObject)} cannot be rammed.");
                else { RamJobs.Start(ship, targetObject, !ship.IsPlayerObject); Plugin.Log($"Ram weapon fired: {Damage.SafeName(ship)} -> {Damage.SafeName(targetObject)}"); }
            }
            catch (Exception e) { Plugin.Log("Ram weapon: " + e.Message); }
            if (launcher == null) return;
            EngageTask task = null;
            try { task = launcher._takenEngageTask; } catch { }
            try { launcher.EndEngageTask(true); } catch { }
            try { if (task != null) ship.RemoveEngageTask(task); } catch { }
        }

        static void Alert(ObjectBase o, string s) { try { if (o._taskforce == Globals._playerTaskforce) Globals._mainGameViewModel?.RaiseAlert(o, s); } catch { } }

        /// <summary>Keeps the round count at 1 (ready) / 0 (ramming) for every ship with a ram weapon.</summary>
        public static void Tick(float dt)
        {
            _clock += dt; if (_clock < 0.5f) return; _clock = 0f;
            var all = Singleton<ObjectsManager>.Instance?._listOfAllUnits; if (all == null) return;
            foreach (var o in all)
            {
                try
                {
                    if (o == null || o.IsDestroyed || !(o is Vessel)) continue;
                    var w = ShipSpecs.Of(o).RamWeapon; if (w.Length == 0) continue;
                    int want = RamJobs.IsRammer(o) ? 0 : 1;
                    var list = o._obp?._weaponSystems; if (list == null) continue; bool has = false;
                    foreach (var ws in list)
                        if (ws is WeaponSystemLauncher l && l._vwp?._associatedMagazine != null && l._vwp._associatedMagazine.getAmmunitionCount(w) >= 0)
                        { if (l._vwp._associatedMagazine.getAmmunitionCount(w) != want) l._vwp._associatedMagazine.setAmmunitionCount(w, want); has = true; }
                    if (has && o.getAmmunitionAmountByName(w) != want) o.setAmmunitionAmount(w, want);
                }
                catch { }
            }
        }
    }
}
