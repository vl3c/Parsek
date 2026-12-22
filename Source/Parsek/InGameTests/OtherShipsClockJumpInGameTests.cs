using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks for todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI (lane SOI-4), at the Space Center,
    /// where every ship is unloaded: a jump past an unloaded ship's sphere change must leave the
    /// ship where stock's own rails warp leaves it.
    ///
    /// <para>Each cell first rails-warps the real ship past the change (stock moves it, tick by
    /// tick), keeps the orbit stock gave it, puts the clock and every ship's orbit back, then runs
    /// the real jump over the same time and compares the two orbits at one UT. The clock and the
    /// ships go back again afterwards, so the cells do not depend on their order. The truth is stock's
    /// warp, never Parsek's own propagation. The escape cell uses the fixture's own saved ship
    /// (<c>mun-escape-probe-stack</c>, leaving the Mun 900 s after the save); the two Mun
    /// encounter cells add an unloaded single-part vessel through stock's <c>Game.AddVessel</c>.</para>
    /// <para>Two more cells hold the loss rule (owner ruling 2026-12-22, "Lost, as in normal warp"):
    /// a ship whose path hits the Mun is gone after the warp and after the jump, and a ship that
    /// dips to 15 km over Kerbin lives through both, because stock's thick-air rule does not run at
    /// the Space Center.</para>
    /// </summary>
    public class OtherShipsClockJumpInGameTests
    {
        private const string Category = "ClockJumpOtherShips";
        private const string Tag = "ClockJumpOtherShips";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string ProbePart = "probeCoreOcto.v2";
        /// <summary>The encounter craft would stand here (undeflected) this long after the cell starts.</summary>
        private const double EncounterLeadSeconds = 14400.0;
        /// <summary>Its undeflected distance from the Mun then, straight out from Kerbin.</summary>
        private const double EncounterOffsetMeters = 1.2e6;
        /// <summary>Its speed then, as a part of the Mun's own (parallel to it).</summary>
        private const double EncounterSpeedFraction = 0.4;
        /// <summary>Long enough to leave the Mun again in every cell that asks for it.</summary>
        private const double PastTheMunSeconds = 40000.0;
        /// <summary>The miss this lane is for is 490 km and more. Stock's own warp converts a sphere
        /// exit up to one tick early (measured, scenario RW-26: 20 s here), worth up to 17 km after
        /// 40000 s.</summary>
        private const double PositionToleranceMeters = 50000.0;
        /// <summary>Undeflected distance that ends on the ground of the Mun, about 13000 s in.</summary>
        private const double ImpactOffsetMeters = 1000.0;
        private const double PastTheImpactSeconds = 20000.0;
        /// <summary>1000x.</summary>
        private const int WarpRateIndex = 5;
        private const float WarpTimeoutSeconds = 90f;
        /// <summary>Stock blocks a second sphere change of one vessel for 1 s (OrbitDriver.frameShift).</summary>
        private const float FrameShiftSettleSeconds = 2f;

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A forward jump past an unloaded ship's exit from the Mun leaves it on the orbit rails warp gives")]
        public IEnumerator ForwardJumpPastAMunExit()
        {
            Vessel ship = FindUnloadedShipLeavingTheMun();
            if (ship == null)
            {
                InGameAssert.Skip("No unloaded ship on an open orbit around the Mun (host mun-escape-probe-stack)");
                yield break;
            }
            yield return CompareJumpWithWarp("escape", ship, "forward", PastTheMunSeconds, "Kerbin");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A forward jump over an unloaded ship's whole Mun fly-by leaves it on the deflected orbit rails warp gives")]
        public IEnumerator ForwardJumpOverAMunFlyBy()
        {
            yield return RunEncounterCell("flyby", "forward", PastTheMunSeconds, "Kerbin");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "The Real Spawn Control jump into an unloaded ship's Mun fly-by leaves it on the Mun orbit rails warp gives")]
        public IEnumerator EpochShiftJumpIntoAMunFlyBy()
        {
            yield return RunEncounterCell("inside", "epoch-shift", EncounterLeadSeconds, "Mun");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "An unloaded ship on its way into the Mun is lost in the forward jump, as rails warp loses it")]
        public IEnumerator ForwardJumpLosesAShipThatHitsTheMun()
        {
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            if (!ProbePartExists() || mun == null || mun.orbit == null)
            {
                InGameAssert.Skip("No stock Mun or no part named " + ProbePart + " on this install");
                yield break;
            }

            double t0 = Planetarium.GetUniversalTime();
            List<KeyValuePair<Vessel, Orbit>> world = SnapshotUnloadedOrbits();
            bool goneByWarp, goneByJump;
            ProtoVessel probe = AddProbe("impact warp", EncounterOrbit(mun, ImpactOffsetMeters));
            try
            {
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(IsGone(probe), "the ship must exist before the warp");
                float deadline = Time.realtimeSinceStartup + WarpTimeoutSeconds;
                TimeWarp.SetRate(WarpRateIndex, true);
                while (Planetarium.GetUniversalTime() < t0 + PastTheImpactSeconds)
                {
                    InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline,
                        "rails warp did not reach the target UT in time");
                    yield return new WaitForFixedUpdate();
                }
                goneByWarp = IsGone(probe);
            }
            finally
            {
                TimeWarp.SetRate(0, true);
                RestoreWorld(t0, world);
                RemoveProbe(probe);
            }

            yield return new WaitForSecondsRealtime(FrameShiftSettleSeconds);
            t0 = Planetarium.GetUniversalTime();
            probe = AddProbe("impact jump", EncounterOrbit(mun, ImpactOffsetMeters));
            try
            {
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(IsGone(probe), "the ship must exist before the jump");
                TimeJumpManager.ExecuteForwardJump(t0 + PastTheImpactSeconds);
                // Read before the next fixed update, so stock's own check cannot stand in.
                goneByJump = IsGone(probe);
            }
            finally
            {
                RestoreWorld(t0, world);
                RemoveProbe(probe);
            }
            ParsekLog.Info(Tag, string.Format(IC,
                "clock jump against warp: cell=impact kind=forward jump={0:F0} goneByWarp={1} goneByJump={2}",
                PastTheImpactSeconds, goneByWarp, goneByJump));
            InGameAssert.IsTrue(goneByWarp, "stock's rails warp at the Space Center did not remove a ship under the "
                + "ground: then the jump must not either (TimeJumpManager.ShipLosses.cs)");
            InGameAssert.IsTrue(goneByJump, "the jump kept a ship that rails warp loses");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "An unloaded ship that dips to 15 km over Kerbin lives through a forward jump at the Space Center, as through rails warp")]
        public IEnumerator ForwardJumpKeepsAShipInThickAirAtTheSpaceCenter()
        {
            CelestialBody kerbin = FlightGlobals.GetBodyByName("Kerbin");
            if (!ProbePartExists() || kerbin == null || !kerbin.atmosphere)
            {
                InGameAssert.Skip("No stock Kerbin or no part named " + ProbePart + " on this install");
                yield break;
            }
            // High point 300 km now, low point 15 km (well over 1 kPa) after about 1100 s, then every 2200 s.
            double low = kerbin.Radius + 15000.0, high = kerbin.Radius + 300000.0;
            var orbit = new Orbit(0.0, (high - low) / (high + low), (high + low) / 2.0, 0.0, 0.0, Math.PI,
                Planetarium.GetUniversalTime(), kerbin);
            yield return RunProbeCell("air", AddProbe("air", orbit), "forward", 6000.0, "Kerbin");
        }

        private static bool ProbePartExists()
        {
            AvailablePart info = PartLoader.getPartInfoByName(ProbePart);
            return info != null && info.partPrefab != null;
        }

        private static bool IsGone(ProtoVessel probe)
        {
            return probe == null || probe.vesselRef == null || probe.vesselRef.state == Vessel.State.DEAD;
        }

        private static IEnumerator RunEncounterCell(string cell, string jumpKind, double jumpSeconds, string expectedBody)
        {
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            if (!ProbePartExists() || mun == null || mun.orbit == null)
            {
                InGameAssert.Skip("No stock Mun or no part named " + ProbePart + " on this install");
                yield break;
            }

            yield return RunProbeCell(cell, AddProbe(cell, EncounterOrbit(mun, EncounterOffsetMeters)),
                jumpKind, jumpSeconds, expectedBody);
        }

        private static IEnumerator RunProbeCell(
            string cell, ProtoVessel probe, string jumpKind, double jumpSeconds, string expectedBody)
        {
            InGameAssert.IsNotNull(probe, "could not add the encounter vessel");
            try
            {
                // Stock starts the new vessel's OrbitDriver on the next frame.
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsTrue(probe.vesselRef != null && !probe.vesselRef.loaded,
                    "the encounter vessel must be registered and unloaded");
                yield return CompareJumpWithWarp(cell, probe.vesselRef, jumpKind, jumpSeconds, expectedBody);
            }
            finally
            {
                RemoveProbe(probe);
            }
        }

        private static IEnumerator CompareJumpWithWarp(
            string cell, Vessel ship, string jumpKind, double jumpSeconds, string expectedBody)
        {
            InGameAssert.AreEqual(OrbitDriver.UpdateMode.UPDATE, ship.orbitDriver.updateMode,
                "an unloaded ship in space is moved by its orbit");
            // An earlier cell may have changed this ship's sphere under a second ago.
            yield return new WaitForSecondsRealtime(FrameShiftSettleSeconds);
            double t0 = Planetarium.GetUniversalTime();
            double target = t0 + jumpSeconds;
            // The warp and the jump move every ship, so every ship goes back, not only this one.
            List<KeyValuePair<Vessel, Orbit>> world = SnapshotUnloadedOrbits();
            Orbit before = CopyOrbit(ship.orbit);
            Orbit warped = null;
            try
            {
                float deadline = Time.realtimeSinceStartup + WarpTimeoutSeconds;
                TimeWarp.SetRate(WarpRateIndex, true);
                while (Planetarium.GetUniversalTime() < target)
                {
                    InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline,
                        "rails warp did not reach the target UT in time");
                    yield return new WaitForFixedUpdate();
                }
                warped = CopyOrbit(ship.orbit);
            }
            finally
            {
                TimeWarp.SetRate(0, true);
                RestoreWorld(t0, world);
            }
            LogOrbit(cell, "warp", ship, warped, target);
            InGameAssert.AreEqual(expectedBody, warped.referenceBody.bodyName,
                "the cell's own premise: where stock's rails warp takes the ship");

            yield return new WaitForSecondsRealtime(FrameShiftSettleSeconds);
            InGameAssert.AreEqual(before.referenceBody.bodyName, ship.orbit.referenceBody.bodyName,
                "the ship must be back on its first orbit before the jump");

            Orbit jumped;
            double now;
            try
            {
                if (jumpKind == "forward")
                    TimeJumpManager.ExecuteForwardJump(target);
                else
                    TimeJumpManager.ExecuteJump(target);
                for (int i = 0; i < 5; i++)
                    yield return new WaitForFixedUpdate();
                jumped = CopyOrbit(ship.orbit);
                now = Planetarium.GetUniversalTime();
            }
            finally
            {
                RestoreWorld(t0, world);
            }
            LogOrbit(cell, "jump", ship, jumped, target);
            InGameAssert.IsTrue(now >= target && now < target + 60.0,
                "the jump did not land at " + target.ToString("R", IC) + ": now " + now.ToString("R", IC));
            bool sameBody = ReferenceEquals(warped.referenceBody, jumped.referenceBody);
            double gap = sameBody
                ? (warped.getRelativePositionAtUT(now) - jumped.getRelativePositionAtUT(now)).magnitude
                : double.NaN;
            ParsekLog.Info(Tag, string.Format(IC,
                "clock jump against warp: cell={0} kind={1} jump={2:F0} warpBody={3} jumpBody={4} gapMeters={5:F1}",
                cell, jumpKind, jumpSeconds, warped.referenceBody.bodyName, jumped.referenceBody.bodyName, gap));
            InGameAssert.IsTrue(sameBody, "the jump left the ship around " + jumped.referenceBody.bodyName
                + ", rails warp around " + warped.referenceBody.bodyName);
            InGameAssert.IsTrue(gap < PositionToleranceMeters,
                "the jump left the ship " + (gap / 1000.0).ToString("F0", IC)
                + " km from where rails warp takes it (sma " + jumped.semiMajorAxis.ToString("F0", IC)
                + " m, warp " + warped.semiMajorAxis.ToString("F0", IC) + " m)");
        }

        private static Vessel FindUnloadedShipLeavingTheMun()
        {
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v == null || v.loaded || v.orbit == null || v.orbitDriver == null || v.LandedOrSplashed) continue;
                if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                if (v.orbit.referenceBody != null && v.orbit.referenceBody.bodyName == "Mun" && v.orbit.eccentricity > 1.0)
                    return v;
            }
            return null;
        }

        /// <summary>
        /// A Kerbin orbit that, with no Mun gravity, passes <paramref name="offsetMeters"/>
        /// outside the Mun at the lead time: a slow transfer whose real path meets the sphere
        /// about 6000 s earlier and swings round the Mun (at about 550 km height for
        /// <see cref="EncounterOffsetMeters"/>).
        /// </summary>
        private static Orbit EncounterOrbit(CelestialBody mun, double offsetMeters)
        {
            double now = Planetarium.GetUniversalTime();
            double passUT = now + EncounterLeadSeconds;
            Vector3d munPos = mun.orbit.getRelativePositionAtUT(passUT);
            Vector3d munVel = mun.orbit.getOrbitalVelocityAtUT(passUT);
            var orbit = new Orbit();
            orbit.UpdateFromStateVectors(munPos + munPos.normalized * offsetMeters,
                munVel * EncounterSpeedFraction, mun.referenceBody, passUT);
            return orbit;
        }

        private static ProtoVessel AddProbe(string cell, Orbit orbit)
        {
            uint flightId = ShipConstruction.GetUniqueFlightID(HighLogic.CurrentGame.flightState);
            ConfigNode partNode = ProtoVessel.CreatePartNode(ProbePart, flightId);
            ConfigNode vesselNode = ProtoVessel.CreateVesselNode(
                "ClockJump " + cell, VesselType.Probe, orbit, 0, new[] { partNode });
            return HighLogic.CurrentGame.AddVessel(vesselNode);
        }

        private static void RemoveProbe(ProtoVessel probe)
        {
            if (probe == null) return;
            try
            {
                Vessel v = probe.vesselRef;
                HighLogic.CurrentGame.flightState.protoVessels.Remove(probe);
                if (v != null)
                    v.Die();
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "could not remove the encounter vessel: " + ex.Message);
            }
        }

        private static List<KeyValuePair<Vessel, Orbit>> SnapshotUnloadedOrbits()
        {
            var world = new List<KeyValuePair<Vessel, Orbit>>();
            foreach (Vessel v in FlightGlobals.Vessels)
            {
                if (v != null && !v.loaded && v.orbit != null && v.orbitDriver != null
                    && v.orbitDriver.updateMode == OrbitDriver.UpdateMode.UPDATE)
                    world.Add(new KeyValuePair<Vessel, Orbit>(v, CopyOrbit(v.orbit)));
            }
            return world;
        }

        /// <summary>The same instant again; the bodies follow the clock on the next fixed update.</summary>
        private static void RestoreWorld(double ut, List<KeyValuePair<Vessel, Orbit>> world)
        {
            Planetarium.SetUniversalTime(ut);
            foreach (KeyValuePair<Vessel, Orbit> entry in world)
            {
                if (entry.Key != null && entry.Key.orbit != null)
                    SetOrbit(entry.Key, entry.Value);
            }
        }

        private static Orbit CopyOrbit(Orbit o)
        {
            return new Orbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN,
                o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch, o.referenceBody);
        }

        private static void SetOrbit(Vessel v, Orbit o)
        {
            v.orbit.SetOrbit(o.inclination, o.eccentricity, o.semiMajorAxis, o.LAN,
                o.argumentOfPeriapsis, o.meanAnomalyAtEpoch, o.epoch, o.referenceBody);
        }

        private static void LogOrbit(string cell, string step, Vessel v, Orbit o, double targetUT)
        {
            ParsekLog.Info(Tag, string.Format(IC,
                "ship orbit after {0}: cell={1} vessel='{2}' targetUT={3:F1} body={4} sma={5:F0} ecc={6:F5} inc={7:F3} epoch={8:F1}",
                step, cell, v.vesselName, targetUT, o.referenceBody.bodyName, o.semiMajorAxis, o.eccentricity,
                o.inclination, o.epoch));
        }
    }
}
