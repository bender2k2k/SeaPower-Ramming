using System;
using SeaPower;

namespace RammingCollisions
{
    /// <summary>
    /// Public API for other mods (e.g. LLM Commander, Staff Commands). Call through reflection to keep the
    /// dependency optional: Type.GetType("RammingCollisions.RamApi, RammingCollisions").
    /// </summary>
    public static class RamApi
    {
        public const int ApiVersion = 1;

        /// <summary>Orders a ship to ram another ship. Returns false if the order is not possible.</summary>
        public static bool Ram(ObjectBase rammer, ObjectBase target) => RamJobs.Start(rammer, target, true);

        /// <summary>Cancels a ram order (no effect if there is none).</summary>
        public static void Cancel(ObjectBase rammer) => RamJobs.Cancel(rammer, "cancelled by API");

        public static bool IsRamming(ObjectBase rammer) => RamJobs.IsRammer(rammer);

        /// <summary>The rammer holds her present course for a while instead of re-aiming (e.g. the target lost her nerve and sheers off).</summary>
        public static bool HoldCourse(ObjectBase rammer, float seconds) => RamJobs.Hold(rammer, seconds);

        public static ObjectBase TargetOf(ObjectBase rammer) => RamJobs.TargetOf(rammer);

        public static bool CanRam(ObjectBase rammer, ObjectBase target) => RamJobs.CanRam(rammer) && RamJobs.CanBeRammed(rammer, target);

        /// <summary>
        /// The two ships do not collide with each other for this many game seconds (since 1.1.5). For ships made fast together,
        /// e.g. grappled for a boarding: call it again before it runs out. It says nothing about collisions with other ships.
        /// </summary>
        public static bool SuspendCollision(ObjectBase a, ObjectBase b, float seconds) => ShipCollisions.Suspend(a, b, seconds);

        /// <summary>Raised after every ship collision: (a, b, energy MJ). Harmless bumps included.</summary>
        public static event Action<ObjectBase, ObjectBase, float> Collision
        {
            add => ShipCollisions.Impact += value;
            remove => ShipCollisions.Impact -= value;
        }
    }
}
