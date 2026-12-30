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
    /// <para>Three more cells hold the loss rule (owner ruling 2026-12-22, "Lost, as in normal warp"):
    /// a ship whose path hits the Mun is gone after the warp and after the jump; a ship on that
    /// same path that a committed future flight holds, and a landed one, live through the jump;
    /// and a ship that dips to 15 km over Kerbin lives through warp and jump, because stock's
    /// thick-air rule does not run at the Space Center.</para>
    /// <para>Two cells need no jump, only stock's rails warp at the Space Center (todo
    /// PUT-BACK-SHIP-LOST-OUTSIDE-FLIGHT-FORGOTTEN): a ship Parsek put back that hits the Mun later is
    /// lost for good, with its timeline row, and one that stock removes at its first check is a failed
    /// spawn, with none.</para>
    /// <para>The category <c>ClockJumpCrewLoss</c> is one cell with a kerbal aboard the ship that
    /// hits the Mun: the dead crew and, in a career, the reputation stock takes for it must be
    /// the same in the jump as in the warp. Stock reports each kerbal of such a ship killed
    /// twice and charges both reports (<c>Vessel.CheckKill</c> calls <c>MurderCrew</c>, and
    /// <c>Vessel.Die</c> calls it again), so the cell compares the two legs and pins no number.
    /// SOI-4 flies it in a sandbox game (no reputation), SOI-5 in a career.</para>
    /// </summary>
    public class OtherShipsClockJumpInGameTests
    {
        private const string Category = "ClockJumpOtherShips";
        private const string CrewCategory = "ClockJumpCrewLoss";
        private const string Tag = "ClockJumpOtherShips";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string ProbePart = "probeCoreOcto.v2";
        private const string PodPart = "mk1pod.v2";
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
        private const double DepthUnderTheMunMeters = 20000.0;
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
            Description = "A ship on its way into the Mun that a committed future flight holds, and a landed ship, live through a forward jump")]
        public IEnumerator ForwardJumpKeepsAHeldShipAndALandedOne()
        {
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            if (!ProbePartExists() || mun == null || mun.orbit == null)
            {
                InGameAssert.Skip("No stock Mun or no part named " + ProbePart + " on this install");
                yield break;
            }

            double t0 = Planetarium.GetUniversalTime();
            List<KeyValuePair<Vessel, Orbit>> world = SnapshotUnloadedOrbits();
            Func<uint, string, IList<string>, bool, double, ReFlyHoldEntry> savedUse =
                ClaimedVesselDisposalGate.FutureUseOverrideForTesting;
            bool heldAlive, landedAlive;
            ProtoVessel held = AddProbe("held jump", EncounterOrbit(mun, ImpactOffsetMeters));
            ProtoVessel landed = null;
            try
            {
                landed = AddLandedProbe("landed jump", mun.referenceBody);
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(IsGone(held) || IsGone(landed), "both ships must exist before the jump");
                InGameAssert.IsTrue(landed.vesselRef.LandedOrSplashed, "the second ship must stand on the ground");
                // The real rule and the real gate, with the scan's answer for this one ship.
                uint heldPid = held.vesselRef.persistentId;
                ClaimedVesselDisposalGate.FutureUseOverrideForTesting = (pid, guid, crew, spaceObject, ut) =>
                    pid == heldPid
                        ? new ReFlyHoldEntry { Pid = pid, FirstClaimUT = t0 + PastTheMunSeconds, Evidence = ReFlyInvokeHold.EvidenceFlies }
                        : null;
                TimeJumpManager.ExecuteForwardJump(t0 + PastTheImpactSeconds);
                heldAlive = !IsGone(held);
                landedAlive = !IsGone(landed);
            }
            finally
            {
                ClaimedVesselDisposalGate.FutureUseOverrideForTesting = savedUse;
                RestoreWorld(t0, world);
                RemoveProbe(held);
                RemoveProbe(landed);
            }
            ParsekLog.Info(Tag, string.Format(IC,
                "clock jump keeps: cell=kept kind=forward jump={0:F0} heldAlive={1} landedAlive={2}",
                PastTheImpactSeconds, heldAlive, landedAlive));
            InGameAssert.IsTrue(heldAlive, "the jump removed a ship that a committed future flight holds");
            InGameAssert.IsTrue(landedAlive, "the jump removed a ship that stands on the ground");
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A ship Parsek put back that hits the Mun later, under rails warp at the Space Center, gets its lost row")]
        public IEnumerator WarpLosesAPutBackShipForGood()
        {
            yield return RunPutBackCell("lost", mun => EncounterOrbit(mun, ImpactOffsetMeters),
                spawnedInWarp: false, expectedRows: 1);
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A ship Parsek puts back under the ground in rails warp at the Space Center is a failed spawn, with no lost row")]
        public IEnumerator WarpSpawnUnderTheGroundIsAFailedSpawn()
        {
            yield return RunPutBackCell("failed spawn", mun => new Orbit(0.0, 0.0, mun.Radius - DepthUnderTheMunMeters,
                    0.0, 0.0, 0.0, Planetarium.GetUniversalTime(), mun),
                spawnedInWarp: true, expectedRows: 0);
        }

        /// <summary>A committed recording whose ship Parsek puts back through the real spawn, then
        /// rails warp until stock removes the ship.</summary>
        private static IEnumerator RunPutBackCell(
            string cell, Func<CelestialBody, Orbit> orbitOf, bool spawnedInWarp, int expectedRows)
        {
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            if (!ProbePartExists() || mun == null || mun.orbit == null)
            {
                InGameAssert.Skip("No stock Mun or no part named " + ProbePart + " on this install");
                yield break;
            }

            yield return new WaitForSecondsRealtime(FrameShiftSettleSeconds);
            double t0 = Planetarium.GetUniversalTime();
            List<KeyValuePair<Vessel, Orbit>> world = SnapshotUnloadedOrbits();
            var rec = new Recording
            {
                RecordingId = "clockjump-putback-" + Guid.NewGuid().ToString("N"),
                VesselName = "ClockJump put back " + cell,
                VesselPersistentId = FlightGlobals.GetUniquepersistentId(),
                RecordedVesselGuid = Guid.NewGuid().ToString("N"),
                ExplicitStartUT = t0 - 100.0,
                ExplicitEndUT = t0 - 1.0,
                TerminalStateValue = TerminalState.Orbiting,
            };
            Vessel ship = null;
            RecordingStore.AddCommittedInternal(rec);
            try
            {
                if (spawnedInWarp)
                {
                    TimeWarp.SetRate(WarpRateIndex, true);
                    yield return new WaitForSecondsRealtime(0.5f);
                }
                double putBackUT = Planetarium.GetUniversalTime();
                int putBackFrame = Time.frameCount;
                uint pid = VesselSpawner.RespawnVessel(
                    ProbeNode("put back " + cell, orbitOf(mun), ProbePart, VesselType.Probe), nameSource: rec);
                InGameAssert.IsTrue(pid != 0u && FlightGlobals.FindVessel(pid, out ship) && ship != null,
                    "Parsek must have put the ship back");
                rec.VesselSpawned = true;
                rec.SpawnedVesselPersistentId = pid;

                float deadline = Time.realtimeSinceStartup + WarpTimeoutSeconds;
                TimeWarp.SetRate(WarpRateIndex, true);
                while (ship != null && ship.state != Vessel.State.DEAD)
                {
                    InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline
                            && Planetarium.GetUniversalTime() < putBackUT + PastTheImpactSeconds,
                        "the cell's own premise: stock's rails warp removes the ship");
                    yield return new WaitForFixedUpdate();
                }
                int rows = 0;
                foreach (GameAction a in Ledger.Actions)
                    if (a != null && a.Type == GameActionType.VesselDestroyed && a.LostRecordingId == rec.RecordingId)
                        rows++;
                ParsekLog.Info(Tag, string.Format(IC,
                    "put back ship at the Space Center: cell={0} pid={1} seconds={2:F0} frames={3} lostRows={4}",
                    cell, pid, Planetarium.GetUniversalTime() - putBackUT, Time.frameCount - putBackFrame, rows));
                InGameAssert.AreEqual(expectedRows, rows, "rows that keep the ship lost");
            }
            finally
            {
                TimeWarp.SetRate(0, true);
                RestoreWorld(t0, world);
                RemoveProbe(ship != null ? ship.protoVessel : null);
                Ledger.RemoveWhere(a => a.LostRecordingId == rec.RecordingId, "in-game test cleanup");
                RecordingStore.RemoveCommittedInternal(rec);
            }
        }

        [InGameTest(Category = CrewCategory, Scene = GameScenes.SPACECENTER,
            Description = "A crewed ship that hits the Mun costs the same crew and the same reputation in a forward jump as under rails warp")]
        public IEnumerator ForwardJumpLosesACrewAsRailsWarpDoes()
        {
            CelestialBody mun = FlightGlobals.GetBodyByName("Mun");
            if (PartLoader.getPartInfoByName(PodPart) == null || mun == null || mun.orbit == null)
            {
                InGameAssert.Skip("No stock Mun or no part named " + PodPart + " on this install");
                yield break;
            }

            double t0 = Planetarium.GetUniversalTime();
            List<KeyValuePair<Vessel, Orbit>> world = SnapshotUnloadedOrbits();
            float reputationBefore = ReadReputation();
            var warp = new CrewLoss();
            var jump = new CrewLoss();
            try
            {
                // One after the other on one clock, not over the same time as the other cells: a
                // career's ledger would count the first death again if the clock went back between.
                yield return RunCrewLeg("crew warp", mun, warp, jumped: false);
                yield return RunCrewLeg("crew jump", mun, jump, jumped: true);
            }
            finally
            {
                TimeWarp.SetRate(0, true);
                RestoreWorld(t0, world);
                if (Reputation.Instance != null)
                    using (SuppressionGuard.Resources())
                        Reputation.Instance.SetReputation(reputationBefore, TransactionReasons.None);
            }
            ParsekLog.Info(Tag, string.Format(IC,
                "crew loss, clock jump against warp: jump={0:F0} goneByWarp={1} goneByJump={2} killedByWarp={3} killedByJump={4} " +
                "statusAfterWarp={5} statusAfterJump={6} repChargedByWarp={7} repChargedByJump={8} repChangeWarp={9} repChangeJump={10}",
                PastTheImpactSeconds, warp.Gone, jump.Gone, warp.Killed, jump.Killed, warp.Status, jump.Status,
                FormatReputation(warp.Charged), FormatReputation(jump.Charged),
                FormatReputation(warp.Change), FormatReputation(jump.Change)));
            InGameAssert.IsTrue(warp.Gone && warp.Killed > 0,
                "the cell's own premise: stock's rails warp loses the ship and its kerbal");
            InGameAssert.IsTrue(jump.Gone, "the jump kept a crewed ship that rails warp loses");
            InGameAssert.AreEqual(warp.Killed, jump.Killed, "death reports");
            InGameAssert.AreEqual(warp.Status, jump.Status, "the kerbal's roster status");
            if (Reputation.Instance == null)
                yield break;
            InGameAssert.IsTrue(warp.Charged < -1f, "the cell's own premise: stock takes reputation for a dead kerbal");
            InGameAssert.IsTrue(Math.Abs(warp.Charged - jump.Charged) < ReputationTolerance, "the reputation stock took");
            // The net change is logged only: the warp leg runs first and earns the new career's
            // first-time rewards (a Mun fly-by, leaving Kerbin), which the jump leg cannot earn again.
        }

        /// <summary>What one leg of the crew cell cost.</summary>
        private sealed class CrewLoss
        {
            internal bool Gone;
            /// <summary>Stock's crew-killed reports, two for each kerbal lost this way.</summary>
            internal int Killed;
            internal string Status;
            /// <summary>What stock took for the death (its curve depends on the pool, hence the tolerance).</summary>
            internal float Charged;
            /// <summary>The pool after the leg less the pool before it, first-time rewards and ledger
            /// patch included. Logged, never compared.</summary>
            internal float Change;
        }

        private const float ReputationTolerance = 0.5f;

        private static float ReadReputation()
        {
            return Reputation.Instance != null ? Reputation.Instance.reputation : 0f;
        }

        private static string FormatReputation(float value)
        {
            return Reputation.Instance != null ? value.ToString("F1", IC) : "none";
        }

        private static IEnumerator RunCrewLeg(string name, CelestialBody mun, CrewLoss result, bool jumped)
        {
            KerbalRoster roster = HighLogic.CurrentGame.CrewRoster;
            ProtoCrewMember kerbal;
            using (SuppressionGuard.Crew())
            {
                kerbal = roster.GetNewKerbal(ProtoCrewMember.KerbalType.Crew);
                kerbal.rosterStatus = ProtoCrewMember.RosterStatus.Assigned;
            }
            float pool = ReadReputation();
            float before = pool;
            EventData<EventReport>.OnEvent onKilled = report =>
            {
                if (report.sender == kerbal.name)
                    result.Killed++;
            };
            EventData<float, TransactionReasons>.OnEvent onReputation = (now, reason) =>
            {
                if (reason == TransactionReasons.VesselLoss)
                    result.Charged += now - pool;
                pool = now;
            };
            ProtoVessel ship = null;
            GameEvents.onCrewKilled.Add(onKilled);
            GameEvents.OnReputationChanged.Add(onReputation);
            try
            {
                double target = Planetarium.GetUniversalTime() + PastTheImpactSeconds;
                ship = AddProbe(name, EncounterOrbit(mun, ImpactOffsetMeters), PodPart, VesselType.Ship, kerbal);
                yield return new WaitForSecondsRealtime(0.5f);
                InGameAssert.IsFalse(IsGone(ship), "the ship must exist before the time skip");
                InGameAssert.AreEqual(1, ship.vesselRef.GetVesselCrew().Count, "the ship must have its one kerbal aboard");
                if (jumped)
                {
                    TimeJumpManager.ExecuteForwardJump(target);
                    // Read before the next fixed update, so stock's own check cannot stand in.
                    result.Gone = IsGone(ship);
                }
                else
                {
                    float deadline = Time.realtimeSinceStartup + WarpTimeoutSeconds;
                    TimeWarp.SetRate(WarpRateIndex, true);
                    while (Planetarium.GetUniversalTime() < target)
                    {
                        InGameAssert.IsTrue(Time.realtimeSinceStartup < deadline,
                            "rails warp did not reach the target UT in time");
                        yield return new WaitForFixedUpdate();
                    }
                    TimeWarp.SetRate(0, true);
                    result.Gone = IsGone(ship);
                }
                // The ledger patches the pools after both.
                yield return new WaitForSecondsRealtime(FrameShiftSettleSeconds);
                result.Status = kerbal.rosterStatus.ToString();
                result.Change = ReadReputation() - before;
            }
            finally
            {
                TimeWarp.SetRate(0, true);
                GameEvents.onCrewKilled.Remove(onKilled);
                GameEvents.OnReputationChanged.Remove(onReputation);
                RemoveProbe(ship);
                using (SuppressionGuard.Crew())
                    roster.Remove(kerbal);
            }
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

        internal static bool ProbePartExists()
        {
            AvailablePart info = PartLoader.getPartInfoByName(ProbePart);
            return info != null && info.partPrefab != null;
        }

        internal static bool IsGone(ProtoVessel probe)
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

        internal static ProtoVessel AddProbe(string cell, Orbit orbit)
        {
            return AddProbe(cell, orbit, ProbePart, VesselType.Probe);
        }

        private static ProtoVessel AddProbe(
            string cell, Orbit orbit, string part, VesselType type, params ProtoCrewMember[] crew)
        {
            return HighLogic.CurrentGame.AddVessel(ProbeNode(cell, orbit, part, type, crew));
        }

        private static ConfigNode ProbeNode(
            string cell, Orbit orbit, string part, VesselType type, params ProtoCrewMember[] crew)
        {
            uint flightId = ShipConstruction.GetUniqueFlightID(HighLogic.CurrentGame.flightState);
            ConfigNode partNode = ProtoVessel.CreatePartNode(part, flightId, crew);
            return ProtoVessel.CreateVesselNode("ClockJump " + cell, type, orbit, 0, new[] { partNode });
        }

        /// <summary>A probe standing on the ground. Its orbit, which stock ignores on the ground,
        /// is one that goes far under it, as every landed ship's is.</summary>
        private static ProtoVessel AddLandedProbe(string cell, CelestialBody body)
        {
            const double latitude = 10.0, longitude = -80.0;
            var orbit = new Orbit(0.0, 0.99, body.Radius / 1.99, 0.0, 0.0, Math.PI, Planetarium.GetUniversalTime(), body);
            ConfigNode node = ProbeNode(cell, orbit, ProbePart, VesselType.Probe);
            node.SetValue("sit", Vessel.Situations.LANDED.ToString());
            node.SetValue("landed", "True");
            node.SetValue("lat", latitude.ToString("R", IC));
            node.SetValue("lon", longitude.ToString("R", IC));
            node.SetValue("alt", (Math.Max(0.0, body.TerrainAltitude(latitude, longitude)) + 1.0).ToString("R", IC));
            return HighLogic.CurrentGame.AddVessel(node);
        }

        internal static void RemoveProbe(ProtoVessel probe)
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
