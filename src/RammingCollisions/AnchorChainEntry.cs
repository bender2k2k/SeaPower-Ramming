using System;
using System.Reflection;
using AnchorChain;
using BepInEx.Bootstrap;
using UnityEngine;

namespace RammingCollisions
{
    [ACPlugin(Plugin.Guid, Plugin.Name, Plugin.Version, null, null)]
    public class AnchorChainEntry : IAnchorChainMod
    {
        public void TriggerEntryPoint()
        {
            Assembly self = typeof(Plugin).Assembly;
            AppDomain.CurrentDomain.AssemblyResolve += (s, a) => new AssemblyName(a.Name).Name == self.GetName().Name ? self : null;
            GameObject mgr = Chainloader.ManagerObject;
            if (mgr == null) { Debug.LogWarning("[Ramming & Collisions] BepInEx manager object not found; not started."); return; }
            if (Chainloader.PluginInfos.ContainsKey(Plugin.Guid) || mgr.GetComponent<Plugin>() != null)
            {
                Debug.LogWarning("[Ramming & Collisions] already loaded (a copy is also in BepInEx/plugins); keep only one copy.");
                return;
            }
            mgr.AddComponent<Plugin>();
        }
    }
}
