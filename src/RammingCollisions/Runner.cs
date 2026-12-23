using System;
using SeaPower;
using UnityEngine;

namespace RammingCollisions
{
    internal class Runner : MonoBehaviour
    {
        private object _mission;

        private void FixedUpdate()
        {
            if (!Plugin.Enabled.Value) return;
            try
            {
                var om = Singleton<ObjectsManager>.Instance;
                if (om == null || om._listOfAllUnits == null || om._listOfAllUnits.Count == 0 || Globals._mainGameViewModel == null) return;
                // new mission: reset state
                object key = Globals._playerTaskforce;
                if (!ReferenceEquals(key, _mission))
                {
                    _mission = key;
                    ShipCollisions.Reset(); RamJobs.Reset(); AiRam.Reset(); SinkIntegration.Reset(); Damage.ResetReports();
                    SinkIntegration.Hook();
                    Ui.InstallOnce(Plugin.H);
                                        Plugin.Log("Mission started");
                }
                float dt = (float)GameTime.fixedDeltaTime;
                if (dt <= 0f) return; // paused
                RamJobs.Tick();
                RamWeapon.Tick(dt);
                ShipCollisions.FixedStep(dt);
                AiRam.Tick();
                Damage.TickReports();
            }
            catch (Exception e)
            {
                Plugin.Log("Runner: " + e);
            }
        }
    }
}
