using System;
using System.Collections.Generic;
using System.Reflection;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    /// <summary>
    /// Optional link with Sinking Variety (no hard dependency): a ship killed shortly after being rammed amidships
    /// by a bow with enough power breaks in two at the point of impact, at once. Everything else is left to
    /// Sinking Variety's own Break in Two module, whose delegates are wrapped, not replaced.
    /// </summary>
    internal static class SinkIntegration
    {
        private sealed class Rec { public double Time; public float Z; public float Power; public float Thr; public string By; }

        private static readonly Dictionary<Compartments, Rec> Recs = new Dictionary<Compartments, Rec>();
        private static Type _api;
        private static FieldInfo _fChance, _fReason, _fCut, _fImmediate, _fIsRam;
        private static int _apiVersion;
        private static Func<Compartments, float> _myChance, _origChance;
        private static Func<Compartments, bool> _myIsRam, _origIsRam;
        private static Func<Compartments, string> _myReason, _origReason;
        private static Func<Compartments, float, float> _myCut, _origCut;
        private static bool _searched;
        public static bool Present => _api != null;

        public static void Reset() { Recs.Clear(); }

        /// <summary>Find Sinking Variety and (re)wrap its delegates. Called at every mission start.</summary>
        public static void Hook()
        {
            if (!Plugin.RamBreakInTwo.Value) return;
            try
            {
                if (!_searched)
                {
                    _searched = true;
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        if (asm.GetName().Name != "SinkingVariety") continue;
                        _api = asm.GetType("SinkingVariety.SinkingApi");
                        break;
                    }
                    if (_api == null) { Plugin.Log("Sinking Variety not found: ships rammed to death sink the usual way."); return; }
                    var bf = BindingFlags.Public | BindingFlags.Static;
                    _fChance = _api.GetField("BreakChance", bf);
                    _fReason = _api.GetField("BreakReason", bf);
                    _fCut = _api.GetField("BreakCut", bf);
                    _fImmediate = _api.GetField("BreakImmediateChance", bf);
                    _fIsRam = _api.GetField("BreakIsRamFor", bf);
                    try { _apiVersion = (int)_api.GetField("ApiVersion", bf).GetRawConstantValue(); } catch { _apiVersion = 0; }
                    _myChance = Chance; _myReason = Reason; _myCut = Cut; _myIsRam = IsRam;
                    Plugin.Log($"Sinking Variety found (API {_apiVersion}){(_fIsRam == null ? ": no ram break style, a rammed ship breaks late (update Sinking Variety to 0.4.1+ for the break at the moment of impact)" : "")}");
                }
                if (_api == null) return;
                if (_fChance == null || _fCut == null) { Plugin.Log("Sinking Variety API too old for the ram break."); return; }
                Wrap(_fChance, ref _origChance, _myChance);
                if (_fReason != null) Wrap(_fReason, ref _origReason, _myReason);
                Wrap(_fCut, ref _origCut, _myCut);
                if (_fIsRam != null) Wrap(_fIsRam, ref _origIsRam, _myIsRam);
            }
            catch (Exception e) { Plugin.Log("Sinking Variety link failed: " + e.Message); }
        }

        private static void Wrap<T>(FieldInfo f, ref T orig, T mine) where T : class
        {
            var cur = f.GetValue(null) as T;
            if (ReferenceEquals(cur, mine)) return;
            orig = cur;
            f.SetValue(null, mine);
            Plugin.Log($"Sinking Variety: {f.Name} linked{(cur == null ? " (no module behind it)" : "")}");
        }

        /// <summary>Called before the damage of a bow strike on the side of 'target' is applied.</summary>
        public static void NoteRam(ObjectBase target, ObjectBase rammer, Vector3 contactWorld, float power)
        {
            if (!Plugin.RamBreakInTwo.Value || _api == null || target == null) return;
            var c = target.Compartments; if (c == null) return;
            var h = Hull.Of(target); if (h == null) return;
            float z = ((Component)target).transform.InverseTransformPoint(contactWorld).z;
            if (Mathf.Abs(z - h.Zc) > Plugin.RamBreakMidship.Value * h.L) return; // only amidships
            float thr = Plugin.RamBreakPower.Value * Mathf.Sqrt(Mathf.Max(0.05f, h.MassT / 4000f));
            if (power < 0.5f * thr) return;
            Recs[c] = new Rec { Time = GameTime.missionElapsedTime, Z = z, Power = power, Thr = thr, By = Damage.Display(rammer) };
            Plugin.Log($"Ram break candidate: {Damage.SafeName(target)} struck at z={z * Constants.UNITY_TO_METER:0} m by {Damage.SafeName(rammer)}, power {power:0} / threshold {thr:0}");
        }

        private static Rec Fresh(Compartments c)
        {
            if (c == null || !Recs.TryGetValue(c, out var r)) return null;
            if (GameTime.missionElapsedTime - r.Time > Plugin.RamBreakWindowSeconds.Value) { Recs.Remove(c); return null; }
            return r;
        }

        private static float RamChance(Rec r) => Mathf.Clamp01(Plugin.RamBreakChance.Value * Mathf.Clamp01(r.Power / r.Thr));

        private static float Chance(Compartments c)
        {
            float orig = 0f;
            try { orig = _origChance != null ? _origChance(c) : 0f; } catch { }
            var r = Fresh(c);
            return r == null ? orig : Mathf.Max(orig, RamChance(r));
        }

        private static string Reason(Compartments c)
        {
            var r = Fresh(c);
            if (r != null) return $"rammed amidships by {r.By}";
            try { return _origReason?.Invoke(c); } catch { return null; }
        }

        private static float Cut(Compartments c, float def)
        {
            var r = Fresh(c);
            if (r != null) return r.Z;
            try { return _origCut != null ? _origCut(c, def) : float.NaN; } catch { return float.NaN; }
        }

        /// <summary>API 6: the break of a rammed ship comes at once, torn apart, without the catastrophic explosion.</summary>
        private static bool IsRam(Compartments c)
        {
            if (Fresh(c) != null && Plugin.RamBreakImmediate.Value) return true;
            try { return _origIsRam != null && _origIsRam(c); } catch { return false; }
        }
    }
}
