using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace RammingCollisions
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.silvio.seapower.ramming";
        public const string Name = "Ramming & Collisions";
        public const string Version = "1.1.5";

        internal static ManualLogSource L;
        internal static Harmony H;
        internal static Plugin Instance;

        // [General]
        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> VerboseLog;
        // [Collisions]
        internal static ConfigEntry<bool> ShipCollisions;
        internal static ConfigEntry<float> PowerPerMJ;
        internal static ConfigEntry<float> EnergyExponent;
        internal static ConfigEntry<float> ShipDamageScale;
        internal static ConfigEntry<float> MinEnergyMJ;
        internal static ConfigEntry<float> Restitution;
        internal static ConfigEntry<float> BowShare;
        internal static ConfigEntry<float> SplitPower;
        internal static ConfigEntry<float> LateralDragSeconds;
        internal static ConfigEntry<float> YawDragSeconds;
        internal static ConfigEntry<bool> CollisionAlerts;
        internal static ConfigEntry<bool> CollisionFires;
        internal static ConfigEntry<string> CollisionEffectAmmo;
        // [BreakInTwo]
        internal static ConfigEntry<bool> RamBreakInTwo;
        internal static ConfigEntry<float> RamBreakPower;
        internal static ConfigEntry<float> RamBreakChance;
        internal static ConfigEntry<bool> RamBreakImmediate;
        internal static ConfigEntry<float> RamBreakMidship;
        internal static ConfigEntry<float> RamBreakWindowSeconds;
        // [Ram]
        internal static ConfigEntry<float> RamEndEnergyMJ;
        internal static ConfigEntry<float> ShipRamTimeoutMin;
        internal static ConfigEntry<int> SpeedAfterImpact;
        // [AI]
        internal static ConfigEntry<string> AiRamMode;
        internal static ConfigEntry<float> AiShipRamRangeNm;
        internal static ConfigEntry<float> AiCheckSeconds;
        internal static ConfigEntry<float> AiAggressiveRangeNm;
        internal static ConfigEntry<float> AiShipMassRatio;

        private static StreamWriter _file;
        private static bool _started;

        private void Awake()
        {
            if (_started) return;
            _started = true;
            Instance = this;
            L = Logger;
            BindConfig(Config);
            try
            {
                string dir = Path.Combine(Paths.BepInExRootPath, "RammingCollisions");
                Directory.CreateDirectory(dir);
                _file = new StreamWriter(Path.Combine(dir, "RammingCollisions.log"), false) { AutoFlush = true };
            }
            catch { }
            Log($"{Name} {Version} starting");
            H = new Harmony(Guid);
            Patches.InstallCore(H);
            RamWeapon.Install(H);
            gameObject.AddComponent<Runner>();
            Log("ready");
        }

        internal static void BindConfig(ConfigFile c)
        {
            Enabled = c.Bind("General", "Enabled", true, "Master switch for the whole mod.");
            VerboseLog = c.Bind("General", "VerboseLog", false, "Write detailed guidance and collision traces to BepInEx/RammingCollisions/RammingCollisions.log.");

            ShipCollisions = c.Bind("Collisions", "ShipCollisions", true, "Ships and submarines collide with each other instead of passing through.");
            PowerPerMJ = c.Bind("Collisions", "PowerPerMJ", 2.8f, "Damage power = PowerPerMJ * E^EnergyExponent, with E the collision energy absorbed in MJ. Same scale as warhead Power (FAB-250 = 30, Harpoon = 45, Mk48 = 68).");
            EnergyExponent = c.Bind("Collisions", "EnergyExponent", 0.75f, "Exponent of the energy -> damage power curve.");
            ShipDamageScale = c.Bind("Collisions", "ShipDamageScale", 1.0f, "Multiplier on all ship collision damage (0 = no damage, only physics).");
            MinEnergyMJ = c.Bind("Collisions", "MinEnergyMJ", 0.5f, "Below this energy (MJ) a contact is a harmless bump.");
            Restitution = c.Bind("Collisions", "Restitution", 0.1f, "Bounce of hull-to-hull impacts (0 = plastic, 1 = elastic).");
            BowShare = c.Bind("Collisions", "BowShare", 0.25f, "Share of the energy taken by a bow that strikes a ship's side (the rest goes to the struck side). Head-on bows share 50/50.");
            SplitPower = c.Bind("Collisions", "SplitPower", 40f, "Damage above this power is spread over several hits along the hull (up to 5), with the same equivalent total.");
            LateralDragSeconds = c.Bind("Collisions", "LateralDragSeconds", 6f, "Time constant (s) with which the sideways push given by an impact dies out in the water.");
            YawDragSeconds = c.Bind("Collisions", "YawDragSeconds", 5f, "Time constant (s) with which the turn given by an impact dies out.");
            CollisionFires = c.Bind("Collisions", "CollisionFires", false, "Collisions and ram strikes may start fires (off: the hull is holed and floods, but nothing burns).");
            CollisionAlerts = c.Bind("Collisions", "CollisionAlerts", true, "Show a message in the game log when a ship collides.");
            CollisionEffectAmmo = c.Bind("Collisions", "CollisionEffectAmmo", "usn_cal_127mm", "Ammunition whose 'dud' impact effect is used as the visual of a hull impact (empty = none).");

            RamBreakInTwo = c.Bind("BreakInTwo", "Enabled", true, "With Sinking Variety installed: a ship killed by (or shortly after) a bow strike amidships breaks in two at the point of impact.");
            RamBreakPower = c.Bind("BreakInTwo", "PowerFor4000t", 100f, "Damage power of the strike that gives the full chance on a 4000 t ship; scales with the square root of displacement. From half of it the chance grows linearly.");
            RamBreakChance = c.Bind("BreakInTwo", "Chance", 0.95f, "Chance to break in two when the strike reaches the full power.");
            RamBreakImmediate = c.Bind("BreakInTwo", "Immediate", true, "Break at the moment of impact, torn apart without explosion (needs Sinking Variety 0.4.1+; with older versions the ship breaks late, after settling).");
            RamBreakMidship = c.Bind("BreakInTwo", "MidshipFraction", 0.3f, "Strikes within this fraction of the length from the middle count as amidships.");
            RamBreakWindowSeconds = c.Bind("BreakInTwo", "WindowSeconds", 20f, "A death within this time after the strike counts as caused by it.");
            RamEndEnergyMJ = c.Bind("Ram", "EndEnergyMJ", 50f, "A ram order ends at a bow strike or at a contact of at least this energy (MJ); after a lighter glancing blow the ship keeps trying.");
            ShipRamTimeoutMin = c.Bind("Ram", "ShipRamTimeoutMinutes", 30f, "A ship ram order without contact ends after this many minutes.");
            SpeedAfterImpact = c.Bind("Ram", "TelegraphAfterImpact", 1, "Telegraph set on a ramming ship after the impact (-1 astern, 0 stop, 1-5 ahead).");

            AiRamMode = c.Bind("AI", "AiRamMode", "Desperate", new ConfigDescription("When the game's AI orders a ship to ram: Off; Desperate (a ship with no usable anti-surface weapon left rams a hostile ship nearby); Aggressive (also armed ships that are already very close to a hostile ship).", new AcceptableValueList<string>("Off", "Desperate", "Aggressive")));
            AiShipRamRangeNm = c.Bind("AI", "AiShipRamRangeNm", 4f, "AI ships ram only targets within this range (nm).");
            AiAggressiveRangeNm = c.Bind("AI", "AiAggressiveRangeNm", 1.5f, "Aggressive mode: armed AI ships closer than this (nm) to a hostile ship may ram it.");
            AiCheckSeconds = c.Bind("AI", "AiCheckSeconds", 20f, "How often (game seconds) the AI is checked.");
            AiShipMassRatio = c.Bind("AI", "AiShipMassRatio", 0.6f, "An AI ship rams only a target whose displacement is at most 1/AiShipMassRatio times its own (0.6 = target up to ~1.7 times heavier).");
        }

        internal static void Log(string msg)
        {
            try { L?.LogInfo(msg); } catch { }
            try { _file?.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}"); } catch { }
        }

        internal static void Trace(string msg)
        {
            if (VerboseLog != null && VerboseLog.Value)
                try { _file?.WriteLine($"{DateTime.Now:HH:mm:ss} . {msg}"); } catch { }
        }
    }
}
