using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A ship on wheels stands on the ground while the clock jumps (todo JUMP-BREAKS-ROVER-WHEELS): its wheels
    /// keep their colliders, throw nothing, and rails warp is offered afterwards. Stock's own warp is the
    /// comparison: it packs and unpacks the same wheels some frames apart. Moves the clock and warps, so the
    /// category belongs to its lane (H91).
    /// </summary>
    public class JumpWheelsInGameTests
    {
        private const string Tag = "JumpWheelsTest";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const double JumpSeconds = 120.0;
        private const int PhysicsStepsAfter = 100;
        private const float SettleWaitSeconds = 30f;
        private const float WarpWaitSeconds = 20f;
        private const int RailsRateIndex = 4;

        [InGameTest(Category = "JumpWheels", Scene = GameScenes.FLIGHT,
            Description = "After a time jump the wheels of the parked ship you fly keep their colliders, throw no errors, and rails warp is offered")]
        public IEnumerator AJumpWithAParkedRover_LeavesItsWheelsWhole()
        {
            Vessel rover = FlightGlobals.ActiveVessel;
            float deadline = Time.realtimeSinceStartup + SettleWaitSeconds;
            while (rover != null && (rover.packed || rover.srfSpeed > 0.1) && Time.realtimeSinceStartup < deadline)
                yield return new WaitForFixedUpdate();
            List<ModuleWheelBase> wheels = RunningWheels(rover);
            if (rover == null || !(rover.LandedOrSplashed || rover.situation == Vessel.Situations.PRELAUNCH) || rover.packed || wheels.Count == 0)
            {
                InGameAssert.Skip("needs a parked ship with working wheels in physics");
                yield break;
            }
            InGameAssert.AreEqual(wheels.Count, WithCollider(wheels), "before the jump every wheel has its collider");

            int errors = 0;
            Application.LogCallback count = (text, stack, type) =>
            {
                if (type == LogType.Exception
                    && ((stack ?? "").Contains("VPWheelCollider") || (stack ?? "").Contains("KSPWheelController")))
                    errors++;
            };
            TimeWarp.Modes modeBefore = TimeWarp.WarpMode;
            Application.logMessageReceived += count;
            try
            {
                double t0 = Planetarium.GetUniversalTime();
                TimeJumpManager.ExecuteForwardJump(t0 + JumpSeconds);
                double landed = Planetarium.GetUniversalTime();
                for (int i = 0; i < PhysicsStepsAfter; i++)
                    yield return new WaitForFixedUpdate();
                int withCollider = WithCollider(wheels);
                int errorsAfterJump = errors;

                float bestRate = 1f;
                TimeWarp.fetch.Mode = TimeWarp.Modes.HIGH;
                deadline = Time.realtimeSinceStartup + WarpWaitSeconds;
                while (bestRate <= TimeWarp.MaxPhysicsRate && Time.realtimeSinceStartup < deadline)
                {
                    TimeWarp.SetRate(RailsRateIndex, true, false);
                    yield return null;
                    bestRate = Math.Max(bestRate, TimeWarp.CurrentRate);
                }
                TimeWarp.SetRate(0, true, false);
                for (int i = 0; i < PhysicsStepsAfter; i++)
                    yield return new WaitForFixedUpdate();
                int withColliderAfterWarp = WithCollider(wheels);

                ParsekLog.Info(Tag, string.Format(IC,
                    "cell=parked wheels={0} jump={1:F1}s withCollider={2} errors={3} railsRate={4:F0} "
                    + "withColliderAfterWarp={5} errorsAfterWarp={6} speed={7:F2}",
                    wheels.Count, landed - t0, withCollider, errorsAfterJump, bestRate,
                    withColliderAfterWarp, errors, rover.srfSpeed));
                InGameAssert.AreEqual(wheels.Count, withCollider, "after the jump every wheel has its collider");
                InGameAssert.AreEqual(0, errorsAfterJump, "the wheels threw errors after the jump");
                InGameAssert.IsTrue(bestRate > TimeWarp.MaxPhysicsRate, string.Format(IC,
                    "rails warp is not offered after the jump: the best rate was {0:F0}x", bestRate));
                InGameAssert.AreEqual(wheels.Count, withColliderAfterWarp, "after a warp every wheel has its collider");
                InGameAssert.AreEqual(0, errors, "the wheels threw errors after the warp");
            }
            finally
            {
                Application.logMessageReceived -= count;
                TimeWarp.SetRate(0, true, false);
                TimeWarp.fetch.Mode = modeBefore;
            }
        }

        private static List<ModuleWheelBase> RunningWheels(Vessel v)
        {
            var wheels = new List<ModuleWheelBase>();
            if (v == null || v.parts == null) return wheels;
            foreach (Part part in v.parts)
                foreach (ModuleWheelBase wheel in part.FindModulesImplementing<ModuleWheelBase>())
                    if (wheel.Wheel != null && wheel.Wheel.enabled)
                        wheels.Add(wheel);
            return wheels;
        }

        private static int WithCollider(List<ModuleWheelBase> wheels)
        {
            int n = 0;
            foreach (ModuleWheelBase wheel in wheels)
                foreach (Collider collider in wheel.Wheel.wheelCollider.GetComponents<Collider>())
                    if (collider != null && collider.GetType().Name == "WheelCollider" && collider.enabled)
                    {
                        n++;
                        break;
                    }
            return n;
        }
    }
}
