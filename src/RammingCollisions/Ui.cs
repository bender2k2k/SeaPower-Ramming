using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using HarmonyLib;
using MapControl;
using Noesis;
using SeaPower;
using SeapowerUI;
using SeapowerUI.ViewModels;
using UniRx;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>Right-click menu entries. Installed at the first mission, never at start-up (the UI is not ready then).</summary>
    internal static class Ui
    {
        private static bool _installed;

        public static void InstallOnce(HarmonyLib.Harmony h)
        {
            if (_installed || h == null) return;
            _installed = true;
            try
            {
                var m1 = AccessTools.Method(typeof(ObjectBaseViewModel), "GetContextMenuItems");
                if (m1 != null) h.Patch(m1, postfix: new HarmonyMethod(typeof(Ui), nameof(OwnMenuPost)));
                var m2 = AccessTools.Method(typeof(MapUnitViewModel), "GetContextMenuItems");
                if (m2 != null) h.Patch(m2, postfix: new HarmonyMethod(typeof(Ui), nameof(MapMenuPost)));
                Plugin.Log("UI: Ram entries added to the right-click menus");
            }
            catch (Exception e) { Plugin.Log("UI: menus not installed: " + e.Message); }
        }

        private static ContextMenuItem Item(string label, Action act)
        {
            return new ContextMenuItem(label, (TrulyObservableCollection<ContextMenuItem>)null, (System.Windows.Input.ICommand)new DelegateCommand((object _) =>
            {
                try { act?.Invoke(); } catch (Exception e) { Plugin.Log("Ram menu: " + e.Message); }
            }), null, null, null, null, null, null, null);
        }

        private static void OwnMenuPost(ObjectBaseViewModel __instance, ref TrulyObservableCollection<ContextMenuItem> __result)
        {
            try { Add(__instance?._objectBase, __result); } catch (Exception e) { Plugin.Log("Ram menu: " + e.Message); }
        }

        private static void MapMenuPost(MapUnitViewModel __instance, ref TrulyObservableCollection<ContextMenuItem> __result)
        {
            try
            {
                var o = __instance?.Unit?.BaseObject;
                if (o != null && o._taskforce == Globals._playerTaskforce) Add(o, __result);
            }
            catch (Exception e) { Plugin.Log("Ram menu: " + e.Message); }
        }

        private static void Add(ObjectBase o, TrulyObservableCollection<ContextMenuItem> menu)
        {
            if (menu == null || o == null || !Plugin.Enabled.Value) return;
            if (o._taskforce != Globals._playerTaskforce || !RamJobs.CanRam(o)) return;
            if (RamWeapon.Has(o)) return;                 // the ram is one of her weapons: fire it, cease fire to call it off
            var tgt = RamJobs.TargetOf(o);
            if (tgt != null) ((Collection<ContextMenuItem>)(object)menu).Add(Item($"Cancel ram ({Damage.Display(tgt)})", () => RamJobs.Cancel(o, "cancelled from the menu")));
            else ((Collection<ContextMenuItem>)(object)menu).Add(Item("Ram...", () => Pick(o)));
        }

        private static void Pick(ObjectBase rammer)
        {
            bool ok = RamPickState.Start((pos, target) =>
            {
                if (target == null) { Alert(rammer, "Ram: no ship under the cursor."); return; }
                if (!RamJobs.CanBeRammed(rammer, target)) { Alert(rammer, $"Ram: {Damage.Display(target)} cannot be rammed."); return; }
                RamJobs.Start(rammer, target, false);
            });
            if (ok) Alert(rammer, "Ram: right-click the ship to ram (Esc or middle click to cancel).");
        }

        internal static void Alert(ObjectBase o, string text)
        {
            try { Globals._mainGameViewModel?.RaiseAlert(o, text); } catch { }
        }
    }

    /// <summary>Target selection on the map: right click on a ship, middle click or Esc cancels (same gesture as a weapon attack).</summary>
    public class RamPickState : InteractionState
    {
        private readonly InteractionStateManager _manager;
        private readonly Action<GeoPosition, ObjectBase> _done;

        private RamPickState(InteractionStateManager manager, Action<GeoPosition, ObjectBase> done)
        {
            _manager = manager; _done = done;
            this.CursorName = "attacking";
        }

        public static bool Start(Action<GeoPosition, ObjectBase> done)
        {
            var mgr = Globals._mainGameViewModel?.StateManager;
            if (mgr == null) return false;
            if (mgr.CurrentState?.Value is RamPickState) mgr.PopState<RamPickState>(true);
            mgr.PushSingleState<RamPickState>(new RamPickState(mgr, done));
            return true;
        }

        private static ObjectBase Under(object v)
        {
            try { return (v as MapUnitViewModel)?.Unit?.BaseObject; } catch { return null; }
        }

        public override HitTestResultBehavior MouseAction(object v, RoutedEventArgs args, GeoPosition mousePosition, MapBase map, ref bool handled)
        {
            if (args is MouseWheelEventArgs) return base.MouseAction(v, args, mousePosition, map, ref handled);
            if (args is MouseButtonEventArgs e)
            {
                if ((int)e.ChangedButton == 1) // right
                {
                    handled = true;
                    var t = Under(v);
                    _manager.PopState<RamPickState>(true);
                    try { _done?.Invoke(mousePosition, t); } catch (Exception ex) { Plugin.Log("Ram pick: " + ex.Message); }
                    return (HitTestResultBehavior)0;
                }
                if ((int)e.ChangedButton == 2) // middle
                {
                    handled = true;
                    _manager.PopState<RamPickState>(true);
                    try { Singleton<InputHandler>.Instance._attackStateDroppedThisTick = true; } catch { }
                    return (HitTestResultBehavior)0;
                }
                return base.MouseAction(v, args, mousePosition, map, ref handled);
            }
            var u = Under(v);
            string cur = u != null && u._taskforce != Globals._playerTaskforce && Hull.IsShip(u) ? "attackunit" : "attacking";
            if (this.CursorName != cur) this.CursorName = cur;
            return base.MouseAction(v, args, mousePosition, map, ref handled);
        }

        public override bool KeyAction(KeyEventArgs args)
        {
            if ((int)args.Key == 13) { _manager.PopState<RamPickState>(true); return true; } // Esc
            return false;
        }
    }
}
