using System;
using System.Collections.Generic;
using SeaPower;

namespace RammingCollisions
{
    /// <summary>
    /// Optional per-unit keys, in a [Ramming] section of the unit's own ini:
    ///   RamFactor=12      a ram (bronze embolon): multiplies the damage this ship deals with its bow and divides the damage its own bow takes
    ///   HullStrength=0.5  below 1 the hull takes more damage from collisions (light wooden hulls), above 1 less
    ///   RamWeapon=grc_ram the ram as a real weapon: firing that ammunition orders the ram; the round reads 1 when ready, 0 while ramming
    /// Units without the section behave as before (1, 1).
    /// </summary>
    internal sealed class ShipSpecs
    {
        public float RamFactor = 1f, HullStrength = 1f;
        /// <summary>RamWeapon=&lt;ammunition&gt;: the ram is one of the ship's weapons (fired like any other) instead of the Ram... menu.</summary>
        public string RamWeapon = "";
        /// <summary>A merchantman by her ini: [AI] Role=Cargo (or Civilian).
        /// The AI never orders her to ram: she runs or strikes.</summary>
        public bool Merchant;
        private static readonly Dictionary<string, ShipSpecs> Cache = new Dictionary<string, ShipSpecs>();
        private static readonly ShipSpecs Default = new ShipSpecs();

        public static ShipSpecs Of(ObjectBase o)
        {
            try
            {
                var obp = o?._obp; if (obp == null || string.IsNullOrEmpty(obp._objectIniName)) return Default;
                string folder = string.IsNullOrEmpty(obp._objectIniFolder) ? "vessels" : obp._objectIniFolder;
                string key = folder + "/" + obp._objectIniName;
                if (Cache.TryGetValue(key, out var s)) return s;
                s = new ShipSpecs();
                var ini = Utils.openIniFile("/" + folder, "/" + obp._objectIniName + ".ini", false);
                try
                {
                    string role = ini != null ? (ini.readValue("AI", "Role", "", performLogging: false) ?? "").Trim() : "";
                    if (role.Equals("Cargo", StringComparison.OrdinalIgnoreCase) || role.Equals("Civilian", StringComparison.OrdinalIgnoreCase)) s.Merchant = true;
                }
                catch { }
                if (ini != null && ini.doesSectionExist("Ramming"))
                {
                    s.RamFactor = Math.Max(0.1f, ini.readValue("Ramming", "RamFactor", 1f, performLogging: false));
                    s.HullStrength = Math.Max(0.05f, ini.readValue("Ramming", "HullStrength", 1f, performLogging: false));
                    s.RamWeapon = (ini.readValue("Ramming", "RamWeapon", "", performLogging: false) ?? "").Trim();
                    Plugin.Log($"Specs {key}: RamFactor {s.RamFactor:0.##}, HullStrength {s.HullStrength:0.##}{(s.RamWeapon.Length > 0 ? ", ram weapon " + s.RamWeapon : "")}");
                }
                if (s.Merchant) Plugin.Log($"Specs {key}: merchantman (Role), never ordered to ram by the AI");
                Cache[key] = s;
                return s;
            }
            catch (Exception e) { Plugin.Log("ShipSpecs: " + e.Message); return Default; }
        }
    }
}
