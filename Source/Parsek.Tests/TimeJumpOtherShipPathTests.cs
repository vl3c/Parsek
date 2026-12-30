using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Unloaded ships across a clock jump (todo CLOCK-JUMP-SKIPS-OTHER-SHIPS-SOI): the pure
    /// decisions of <c>TimeJumpManager.OtherShipPaths.cs</c>. A ship whose sphere of influence
    /// changes inside the skipped time is carried through the change, one whose path ends on the way
    /// is lost where stock's rails warp loses it; every other ship is left to stock. The orbits are the ones lane SOI-4 flies against a real rails warp.
    /// </summary>
    [Collection("Sequential")]
    public class TimeJumpOtherShipPathTests : IDisposable
    {
        private const double SunMu = 1.1723328e18;
        private const double KerbinMu = 3.5316e12;
        private const double MunMu = 6.5138398e10;
        private const double MunSoi = 2429559.1;
        private const double T0 = 1000.0;
        private const int FullBudget = TimeJumpManager.OtherShipPathSampleBudget;

        private readonly List<string> logLines = new List<string>();

        public TimeJumpOtherShipPathTests()
        {
            EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            EscapeTrajectoryTerminal.ResetCarryPathCacheForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- the walk ----

        [Fact]
        public void EscapeInsideTheJump_IsConvertedAtItsOwnUT_NotAtTheJumpsEnd()
        {
            OrbitSegment ship = MunEscape(T0, exitAfterSeconds: 900.0);
            double target = T0 + 40000.0;

            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, target, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            OrbitSegment after = Assert.Single(plan.Changes);
            Assert.Equal("Kerbin", after.bodyName);
            Assert.InRange(after.startUT, T0 + 899.0, T0 + 901.0);

            // The new conic is the old one at the crossing plus the Mun's own state there.
            Vector3d atCrossing = StateAroundKerbin(ship, after.startUT, out Vector3d velocityAtCrossing);
            Propagate(after, KerbinMu, after.startUT, out Vector3d position, out Vector3d velocity);
            Assert.InRange((position - atCrossing).magnitude, 0.0, 1.0);
            Assert.InRange((velocity - velocityAtCrossing).magnitude, 0.0, 0.01);

            // What the ship got before the fix: the Mun hyperbola run on to the jump's end and
            // converted there. Thousands of kilometres from the real path.
            Vector3d stockAfterJump = StateAroundKerbin(ship, target, out _);
            Propagate(after, KerbinMu, target, out Vector3d real, out _);
            Assert.True((real - stockAfterJump).magnitude > 3.0e6);
        }

        [Fact]
        public void FlyByInsideTheJump_EntersAndLeavesTheMun()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1.2e6), KerbinSystem(), T0, T0 + 40000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            Assert.Equal(new[] { "Mun", "Kerbin" }, new[] { plan.Changes[0].bodyName, plan.Changes[1].bodyName });
            Assert.Equal(2, plan.Changes.Count);
            Assert.InRange(plan.Changes[0].startUT - T0, 7900.0, 8000.0);
            Assert.InRange(plan.Changes[1].startUT - T0, 22200.0, 22330.0);
            // The deflected orbit; the undeflected one is sma 7.24 Mm, ecc 0.824.
            Assert.InRange(plan.Changes[1].semiMajorAxis, 12.0e6, 12.4e6);
            Assert.InRange(plan.Changes[1].eccentricity, 0.55, 0.58);
        }

        [Fact]
        public void OrbitWithItsEpochAheadOfTheClock_IsFollowedFromTheClock()
        {
            // As stock writes an asteroid: the epoch is the closest approach, 14400 s ahead.
            OrbitSegment ship = MunFlyBy(1.2e6);
            Assert.Equal(T0 + 14400.0, ship.epoch);

            OrbitSegment rebased = TimeJumpManager.WithEpochNotAfter(ship, KerbinSystem(), T0);
            Assert.Equal(T0, rebased.epoch);
            Propagate(ship, KerbinMu, T0 + 5000.0, out Vector3d before, out _);
            Propagate(rebased, KerbinMu, T0 + 5000.0, out Vector3d after, out _);
            Assert.InRange((before - after).magnitude, 0.0, 0.01);

            OrbitSegment past = TimeJumpManager.WithEpochNotAfter(ship, KerbinSystem(), T0 + 20000.0);
            Assert.Equal(T0 + 14400.0, past.epoch);
        }

        [Fact]
        public void JumpEndingInsideTheSphere_LeavesTheShipOnAMunConic()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1.2e6), KerbinSystem(), T0, T0 + 14400.0, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            Assert.Equal("Mun", Assert.Single(plan.Changes).bodyName);
        }

        [Fact]
        public void JumpEndingBeforeTheEncounter_ChangesNothing()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1.2e6), KerbinSystem(), T0, T0 + 7000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.NoSphereChange, plan.Verdict);
            Assert.Null(plan.Changes);
        }

        [Fact]
        public void PathThatHitsTheMunInsideTheJump_EntersTheSphereAndEndsOnTheGround()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1000.0), StockKillSystem(airKills: false), T0, T0 + 40000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, plan.Verdict);
            Assert.False(plan.EndsInAir);
            Assert.False(plan.GroundHeightUnknown);
            Assert.Equal("Mun", plan.EndBody);
            OrbitSegment inTheSphere = Assert.Single(plan.Changes);
            Propagate(inTheSphere, MunMu, plan.EndUT, out Vector3d atEnd, out _);
            Assert.InRange(atEnd.magnitude - 200000.0, -1.0, 1.0);

            // Lost: the sphere entry first, at its own UT, then the end.
            List<JumpShipEvent> events = TimeJumpManager.OrderShipEvents(new[] { plan }, new[] { ShipPathEndFate.Lost });
            Assert.Equal(new[] { false, true }, events.ConvertAll(e => e.Lost));
            Assert.Equal(new[] { inTheSphere.startUT, plan.EndUT }, events.ConvertAll(e => e.UT));

            // Kept: the old orbit stays whole.
            Assert.Empty(TimeJumpManager.OrderShipEvents(new[] { plan }, new[] { ShipPathEndFate.KeptHeld }));
        }

        [Fact]
        public void PathThatHitsTheMunOnlyAfterTheJump_IsCarriedIntoTheSphere()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1000.0), KerbinSystem(), T0, T0 + 9000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.SphereChanges, plan.Verdict);
            Assert.Equal("Mun", Assert.Single(plan.Changes).bodyName);
        }

        // ---- where stock's rails warp loses a ship, per scene ----

        [Fact]
        public void LowPassThroughThickAir_IsLostInFlight_AndLivesAtTheSpaceCenter()
        {
            OrbitSegment ship = KerbinOrbit(15000.0);

            JumpPathPlan inFlight = TimeJumpManager.PlanShipPathAcrossJump(
                ship, StockKillSystem(airKills: true), T0, T0 + 6000.0, FullBudget);
            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, inFlight.Verdict);
            Assert.True(inFlight.EndsInAir);
            Assert.Equal("Kerbin", inFlight.EndBody);
            // At the 1 kPa line on the way down, not at the low point.
            Propagate(ship, KerbinMu, inFlight.EndUT, out Vector3d position, out Vector3d velocity);
            Assert.InRange(position.magnitude - 625000.0, -1.0, 1.0);
            Assert.True(Vector3d.Dot(position, velocity) < 0.0);

            JumpPathPlan atSpaceCenter = TimeJumpManager.PlanShipPathAcrossJump(
                ship, StockKillSystem(airKills: false), T0, T0 + 6000.0, FullBudget);
            Assert.Equal(JumpPathVerdict.NoSphereChange, atSpaceCenter.Verdict);
        }

        [Fact]
        public void LowPassThroughThinAir_LivesInFlightToo()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                KerbinOrbit(26000.0), StockKillSystem(airKills: true), T0, T0 + 6000.0, FullBudget);
            Assert.Equal(JumpPathVerdict.NoSphereChange, plan.Verdict);
        }

        [Fact]
        public void JumpEndingBetweenTheAirLineAndTheLowPoint_IsLost_AndBeforeTheLineIsNot()
        {
            OrbitSegment ship = KerbinOrbit(15000.0);
            Dictionary<string, ExtrapolationBody> bodies = StockKillSystem(airKills: true);
            double lineUT = TimeJumpManager.PlanShipPathAcrossJump(ship, bodies, T0, T0 + 6000.0, FullBudget).EndUT;

            JumpPathPlan past = TimeJumpManager.PlanShipPathAcrossJump(ship, bodies, T0, lineUT + 5.0, FullBudget);
            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, past.Verdict);
            Assert.True(past.EndsInAir);
            Assert.InRange(past.EndUT, lineUT - 0.01, lineUT + 0.01);

            JumpPathPlan before = TimeJumpManager.PlanShipPathAcrossJump(ship, bodies, T0, lineUT - 5.0, FullBudget);
            Assert.Equal(JumpPathVerdict.NoSphereChange, before.Verdict);
        }

        [Fact]
        public void PathIntoTheGround_IsLostInEveryScene_InFlightAlreadyAtTheAirLine()
        {
            OrbitSegment ship = KerbinOrbit(-50000.0);
            JumpPathPlan inFlight = TimeJumpManager.PlanShipPathAcrossJump(
                ship, StockKillSystem(airKills: true), T0, T0 + 6000.0, FullBudget);
            JumpPathPlan atSpaceCenter = TimeJumpManager.PlanShipPathAcrossJump(
                ship, StockKillSystem(airKills: false), T0, T0 + 6000.0, FullBudget);

            Assert.True(inFlight.EndsInAir);
            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, atSpaceCenter.Verdict);
            Assert.False(atSpaceCenter.EndsInAir);
            Assert.True(inFlight.EndUT < atSpaceCenter.EndUT);
        }

        [Theory]
        [InlineData(-200.0, false)]
        [InlineData(-2000.0, true)]
        public void AtTheSpaceCenter_TheSeaFloorIsTheGround(double periapsisAltitude, bool ends)
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                KerbinOrbit(periapsisAltitude), StockKillSystem(airKills: false, kerbinGround: -1000.0),
                T0, T0 + 6000.0, FullBudget);
            Assert.Equal(ends ? JumpPathVerdict.EndsInAirOrGround : JumpPathVerdict.NoSphereChange, plan.Verdict);
        }

        [Fact]
        public void GroundHeightThatCannotBeRead_KeepsTheShip()
        {
            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(
                MunFlyBy(1000.0), KerbinSystem(), T0, T0 + 40000.0, FullBudget);

            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, plan.Verdict);
            Assert.True(plan.GroundHeightUnknown);
            Assert.Equal(ShipPathEndFate.KeptGroundUnknown,
                TimeJumpManager.DecideShipPathEnd(plan, VesselType.Probe, () => false));
        }

        [Theory]
        [InlineData((int)JumpPathVerdict.EndsInAirOrGround, VesselType.Ship, false, (int)ShipPathEndFate.Lost)]
        [InlineData((int)JumpPathVerdict.EndsInAirOrGround, VesselType.Debris, false, (int)ShipPathEndFate.Lost)]
        [InlineData((int)JumpPathVerdict.EndsInAirOrGround, VesselType.EVA, false, (int)ShipPathEndFate.Lost)]
        [InlineData((int)JumpPathVerdict.EndsInAirOrGround, VesselType.Ship, true, (int)ShipPathEndFate.KeptHeld)]
        [InlineData((int)JumpPathVerdict.EndsInAirOrGround, VesselType.SpaceObject, false, (int)ShipPathEndFate.KeptSpaceObject)]
        [InlineData((int)JumpPathVerdict.EndsInAirOrGround, VesselType.Unknown, false, (int)ShipPathEndFate.KeptSpaceObject)]
        [InlineData((int)JumpPathVerdict.NotFollowed, VesselType.Ship, false, (int)ShipPathEndFate.None)]
        [InlineData((int)JumpPathVerdict.SphereChanges, VesselType.Ship, false, (int)ShipPathEndFate.None)]
        [InlineData((int)JumpPathVerdict.NoSphereChange, VesselType.Ship, false, (int)ShipPathEndFate.None)]
        public void OnlyAShipWhosePathSurelyEndsAndNoFutureFlightHoldsIsLost(
            int verdict, VesselType type, bool held, int fate)
        {
            var plan = new JumpPathPlan { Verdict = (JumpPathVerdict)verdict };
            Assert.Equal((ShipPathEndFate)fate, TimeJumpManager.DecideShipPathEnd(plan, type, () => held));
        }

        [Fact]
        public void WithNoHeldRuleInstalled_EveryShipIsKept()
        {
            var saved = TimeJumpManager.ShipHeldRule;
            try
            {
                TimeJumpManager.ShipHeldRule = null;
                Assert.True(TimeJumpManager.IsHeldFromLoss(null, "time jump test"));
                Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("time jump test: no held-ship rule installed, ship kept"));

                TimeJumpManager.ShipHeldRule = (v, site) => site == "held";
                Assert.True(TimeJumpManager.IsHeldFromLoss(null, "held"));
                Assert.False(TimeJumpManager.IsHeldFromLoss(null, "free"));
            }
            finally
            {
                TimeJumpManager.ShipHeldRule = saved;
            }
        }

        [Fact]
        public void TheStartupAddonInstallsTheGateAsTheRule_AndAFailedReadHolds()
        {
            var saved = TimeJumpManager.ShipHeldRule;
            var savedNote = TimeJumpManager.ShipLostNote;
            try
            {
                TimeJumpManager.ShipHeldRule = null;
                Parsek.Patches.ClaimedVesselJumpHoldInstaller.Install();
                Assert.NotNull(TimeJumpManager.ShipHeldRule);
                Assert.Equal(nameof(ParsekScenario.NoteUnrecordedVesselDestroyed), TimeJumpManager.ShipLostNote.Method.Name);
                string source = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.GetFullPath(
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek",
                        "Patches", "ClaimedVesselJumpHoldInstaller.cs"))));
                Assert.Contains("ClaimedVesselDisposalGate.IsHeldLive(v, site, out _, failureMeansHeld: true)", source);
                Assert.Contains("[KSPAddon(KSPAddon.Startup.Instantly, true)]", source);
            }
            finally
            {
                TimeJumpManager.ShipLostNote = savedNote;
                TimeJumpManager.ShipHeldRule = saved;
            }
        }

        [Fact]
        public void UnknownGroundDoesNotSaveAShipFromTheAir_AndTheHoldIsAskedOnlyWhenItMatters()
        {
            var inAir = new JumpPathPlan
            {
                Verdict = JumpPathVerdict.EndsInAirOrGround, EndsInAir = true, GroundHeightUnknown = true,
            };
            Assert.Equal(ShipPathEndFate.Lost, TimeJumpManager.DecideShipPathEnd(inAir, VesselType.Ship, () => false));

            var lives = new JumpPathPlan { Verdict = JumpPathVerdict.SphereChanges };
            TimeJumpManager.DecideShipPathEnd(lives, VesselType.Ship, () => throw new InvalidOperationException());
        }

        [Fact]
        public void StockKillRules_TakeTheAirLineAwayOnlyOutsideFlight()
        {
            var body = new ExtrapolationBody { DeletionAltitude = 25000.0 };
            TimeJumpManager.SetStockKillRules(body, true, -1400.0, FlatGround(-3.0));
            Assert.Equal(25000.0, body.DeletionAltitude);
            Assert.Equal(-1400.0, body.SurfaceFloorAltitude);

            TimeJumpManager.SetStockKillRules(body, false, -1400.0, FlatGround(-3.0));
            Assert.Equal(0.0, body.DeletionAltitude);
        }

        // ---- what the player reads ----

        [Fact]
        public void LossTexts_NameEveryShipOnce_AndLeaveEmptyDebrisOut()
        {
            var losses = new List<JumpShipLoss>
            {
                Loss("Relay 3", "Kerbin"),
                Loss("Kerbal X Debris", "Kerbin", VesselType.Debris),
                Loss("Tug", "Mun", VesselType.Ship, crew: 2),
                Loss("Bob Kerman", "Mun", VesselType.EVA, crew: 1),
            };
            Assert.Equal("Will be lost on the way: Relay 3 (hits Kerbin), Tug with its crew (hits Mun), " +
                "Bob Kerman (hits Mun).\n\n", TimeJumpManager.BuildLossWarning(losses));
            Assert.Equal("Lost on the way: Relay 3 (hit Kerbin), Tug with its crew (hit Mun), Bob Kerman (hit Mun)",
                TimeJumpManager.BuildLossMessage(losses));
        }

        /// <summary>The flown ship may still burn: its line speaks of the course it is on.</summary>
        [Fact]
        public void LossTexts_SayWhichShipIsTheFlownOne()
        {
            JumpShipLoss ship = Loss("Tug", "Mun", VesselType.Ship, crew: 2);
            JumpShipLoss kerbal = Loss("Bob Kerman", "Mun", VesselType.EVA, crew: 1);
            JumpShipLoss debris = Loss("Kerbal X Debris", "Kerbin", VesselType.Debris);
            ship.Flown = kerbal.Flown = debris.Flown = true;

            Assert.Equal("Will be lost on the way: Tug with its crew (your ship, hits Mun on its present course), " +
                "Relay 3 (hits Kerbin).\n\n", TimeJumpManager.BuildLossWarning(new[] { ship, Loss("Relay 3", "Kerbin") }));
            Assert.Equal("Will be lost on the way: Bob Kerman (hits Mun on its present course).\n\n",
                TimeJumpManager.BuildLossWarning(new[] { kerbal }));
            Assert.Equal("Will be lost on the way: Kerbal X Debris (your ship, hits Kerbin on its present course).\n\n",
                TimeJumpManager.BuildLossWarning(new[] { debris }));
        }

        [Fact]
        public void LossTexts_SayNothingWhenNothingNamedIsLost()
        {
            var debris = new List<JumpShipLoss> { Loss("Kerbal X Debris", "Kerbin", VesselType.Debris) };
            Assert.Equal("", TimeJumpManager.BuildLossWarning(debris));
            Assert.Null(TimeJumpManager.BuildLossMessage(debris));
            Assert.Null(TimeJumpManager.BuildLossMessage(new List<JumpShipLoss>()));
            Assert.True(TimeJumpManager.IsNamedLoss(Loss("Pod Debris", "Kerbin", VesselType.Debris, crew: 1)));
        }

        /// <summary>The hover of a button that jumps without a question: two names, a crew first.</summary>
        [Fact]
        public void LossHover_NamesTwoShips_ThoseWithACrewFirst()
        {
            var losses = new List<JumpShipLoss>
            {
                Loss("Relay 3", "Kerbin"),
                Loss("Kerbal X Debris", "Kerbin", VesselType.Debris),
                Loss("Relay 4", "Mun"),
                Loss("Tug", "Mun", VesselType.Ship, crew: 2),
                Loss("Relay 5", "Mun"),
            };
            Assert.Equal("Lost on the way: Tug with its crew (hits Mun), Relay 3 (hits Kerbin) and 2 more",
                TimeJumpManager.BuildLossHover(losses));
            Assert.Equal("Lost on the way: Relay 3 (hits Kerbin)",
                TimeJumpManager.BuildLossHover(losses.GetRange(0, 2)));
            Assert.Equal("", TimeJumpManager.BuildLossHover(losses.GetRange(1, 1)));
            Assert.Equal("", TimeJumpManager.BuildLossHover(null));
        }

        [Fact]
        public void LossTexts_CountTheShipsPastTheFifth()
        {
            var losses = new List<JumpShipLoss>();
            for (int i = 1; i <= 7; i++)
                losses.Add(Loss("S" + i, "Mun"));
            string message = TimeJumpManager.BuildLossMessage(losses);
            Assert.EndsWith("S5 (hit Mun) and 2 more", message);
            Assert.DoesNotContain("S6", message);
        }

        /// <summary>The three confirm dialogs that precede a jump list the losses first, over the way the jump will really go (up to an alarm).</summary>
        [Theory]
        [InlineData("Controllers/WarpToTimeController.cs", "end.UT, runsAtSpaceCenter: true) + message;")]
        [InlineData("UI/RecordingsTableUI.RewindColumns.cs", "preview.UT, runsAtSpaceCenter: false) + string.Format(")]
        [InlineData("UI/MissionsWindowUI.Interact.cs", "preview.UT, runsAtSpaceCenter: false) + string.Format(")]
        public void EveryJumpDialogListsTheLossesFirst(string file, string call)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", file));
            Assert.Contains("message = TimeJumpManager.LossWarningBeforeJump(" + call,
                SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)));
        }

        /// <summary>
        /// Real Spawn Control asks no question, so its two buttons name the losses in their hover,
        /// over the way the jump will really go, and only while the pointer is on one.
        /// </summary>
        [Fact]
        public void RealSpawnControlNamesTheLossesInItsHovers()
        {
            string code = ReadParsekCode("UI/SpawnControlUI.cs");
            Assert.Contains("SpawnControlPresentation.WarpHoverWithLosses(row, lossHover.TextFor(cand.recordingId))", code);
            Assert.Contains(".Contains(Event.current.mousePosition))\n                    flight.ReadSpawnWarpLosses(lossHover, cand, currentUT);", code);
            Assert.Contains("ResolveWarpToNextTooltip(droneFlies, next, currentUT,\n                next != null ? lossHover.TextFor(next.Value.recordingId) : null)", code);
            Assert.Contains("if (nextHovered && next != null && !droneFlies && Event.current.type == EventType.Repaint)\n                flight.ReadSpawnWarpLosses(lossHover, next.Value, currentUT);", code);
            string host = ReadParsekCode("Controllers/ParsekFlightSpawnHost.cs");
            Assert.Contains("return JumpAlarmStop.Preview(currentUT, targetUT).UT;", host);
            Assert.Contains("hover.Read(cand.recordingId, SpawnWarpEndUT(cand, currentUT),\n                Time.realtimeSinceStartup, TimeJumpManager.LossHoverBeforeJump);", host);
        }

        /// <summary>The Tracking Station's popup names the losses above its Warp to Spawn button.</summary>
        [Fact]
        public void WarpToSpawnNamesTheLossesInItsPopup()
        {
            string code = ReadParsekCode("Controllers/ParsekTrackingStation.cs");
            Assert.Contains("materialize.Enabled && context.MaterializeFastForwardEligible\n                ? TimeJumpManager.LossHoverBeforeJump(JumpAlarmStop.Preview(currentUT, selection.EndUT).UT)", code);
            Assert.Contains("BuildGhostPopupText(selection, currentUT, loopReplay, losses)", code);
        }

        private static string ReadParsekCode(string file)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", file));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path)).Replace("\r\n", "\n");
        }

        /// <summary>The probe of lanes H89 and H90 is on the ground in the half minute their clocks have.</summary>
        [Theory]
        [InlineData(0.0, 29.0, 31.0)]
        [InlineData(7100.0, 24.0, 27.0)]
        public void TheFallingProbeOfTheLossTextLanes_HitsInTime(double terrain, double after, double before)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                new Vector3d(200000.0 + InGameTests.JumpLossTextInGameTests.FallStartAltitude, 0.0, 0.0),
                new Vector3d(-InGameTests.JumpLossTextInGameTests.FallSpeed, InGameTests.JumpLossTextInGameTests.FallSideSpeed, 0.0),
                MunMu, T0, out BallisticExtrapolator.TwoBodyOrbit orbit));
            OrbitSegment fall = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Mun", T0, T0);
            Dictionary<string, ExtrapolationBody> bodies = StockKillSystem(airKills: false);
            bodies["Mun"].TerrainAltitude = FlatGround(terrain);

            JumpPathPlan plan = TimeJumpManager.PlanShipPathAcrossJump(fall, bodies, T0, T0 + 60.0, FullBudget);
            Assert.Equal(JumpPathVerdict.EndsInAirOrGround, plan.Verdict);
            Assert.InRange(plan.EndUT - T0, after, before);
            Assert.Equal(JumpPathVerdict.NoSphereChange,
                TimeJumpManager.PlanShipPathAcrossJump(fall, bodies, T0, T0 + 10.0, FullBudget).Verdict);
        }

        [Fact]
        public void SpentBudget_LeavesTheShip_AndDoesNotPoisonALaterFullWalk()
        {
            OrbitSegment ship = MunFlyBy(1.2e6);

            JumpPathPlan none = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, T0 + 40000.0, 0);
            Assert.Equal(JumpPathVerdict.NotFollowed, none.Verdict);
            Assert.Equal(TimeJumpManager.OtherShipBudgetSpentReason, none.Reason);
            Assert.Equal(ShipPathEndFate.None, TimeJumpManager.DecideShipPathEnd(none, VesselType.Ship, () => false));

            JumpPathPlan tooLittle = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, T0 + 40000.0, 3);
            Assert.Equal(JumpPathVerdict.NotFollowed, tooLittle.Verdict);
            Assert.Equal(EscapeTrajectoryTerminal.RefusalChildEncounterSearchIncomplete, tooLittle.Reason);

            JumpPathPlan full = TimeJumpManager.PlanShipPathAcrossJump(ship, KerbinSystem(), T0, T0 + 40000.0, FullBudget);
            Assert.Equal(JumpPathVerdict.SphereChanges, full.Verdict);
            Assert.True(full.SamplesSpent > 3);
        }

        // ---- which ships, in which order ----

        [Theory]
        [InlineData((int)ForwardJumpPlacementVerdict.Place, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.PlaceAtFirstFixedUpdate, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.NotOrbiting, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.NonFinite, false)]
        [InlineData((int)ForwardJumpPlacementVerdict.NotElliptic, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.LeavesSoi, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.IntoAirOrGround, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.PatchEndsBeforeTarget, true)]
        [InlineData((int)ForwardJumpPlacementVerdict.MayMeetChildBody, true)]
        public void OnlyAnOrbitThatMayNotHoldIsFollowed(int verdict, bool followed)
        {
            Assert.Equal(followed, TimeJumpManager.NeedsPathAcrossJump((ForwardJumpPlacementVerdict)verdict));
        }

        /// <summary>
        /// Warp to Time from flight leaves the flight first. In physics the driver of the flown
        /// ship and of its loaded neighbours only tracks the rigidbody, which the hold gate reads
        /// as not in orbit.
        /// </summary>
        [Fact]
        public void ALoadedShipIsJudgedAsTheUnloadedShipTheJumpWillFind()
        {
            var intoTheGround = new ForwardJumpOrbitFacts
            {
                Mode = OrbitDriver.UpdateMode.TRACK_Phys, Eccentricity = 0.5, PeriapsisRadius = 300000.0,
                ApoapsisRadius = 900000.0, BodyRadius = 600000.0, SphereOfInfluence = 84159286.0, TargetUT = T0,
                HasPatchSolver = true,
            };
            Assert.False(TimeJumpManager.NeedsPathAcrossJump(
                TimeJumpManager.DecideForwardJumpPlacement(intoTheGround, out _)));

            ForwardJumpOrbitFacts loaded = TimeJumpManager.AsUnloaded(intoTheGround, loaded: true);
            Assert.False(loaded.HasPatchSolver);
            Assert.True(TimeJumpManager.NeedsPathAcrossJump(TimeJumpManager.DecideForwardJumpPlacement(loaded, out _)));

            // An unloaded ship's mode is stock's own answer (IDLE on the ground) and stays.
            intoTheGround.Mode = OrbitDriver.UpdateMode.IDLE;
            Assert.Equal(OrbitDriver.UpdateMode.IDLE, TimeJumpManager.AsUnloaded(intoTheGround, loaded: false).Mode);
        }

        // ---- the live guards in front of a deletion ----

        /// <summary>
        /// The skips a ship has to pass before its path may cost it its life, each a condition of
        /// its own that ends the ship's turn, all of them before the ship is taken up.
        /// </summary>
        [Fact]
        public void NoGhostNoDroneAndNoShipOnTheGroundIsEverFollowed()
        {
            string body = MethodBody("OtherShipPaths", "List<Vessel> CollectShipsToFollow");
            int firstTakenUp = body.IndexOf("byPriority[0].Insert(0, v)", StringComparison.Ordinal);
            Assert.True(firstTakenUp > 0 && firstTakenUp < body.IndexOf("].Add(v)", StringComparison.Ordinal));

            var skips = new List<string>();
            foreach (string condition in SourceScanText.IfConditions(body.Substring(0, firstTakenUp)))
            {
                int at = body.IndexOf("if (" + condition + ")", StringComparison.Ordinal);
                if (Regex.IsMatch(body.Substring(at + condition.Length + 5), @"^\s*continue\s*;"))
                    skips.Add(condition);
            }
            Assert.Equal(new[]
            {
                "v == null || v.state == Vessel.State.DEAD",
                "v.loaded && !includeLoaded",
                "v.LandedOrSplashed",
                "v.orbitDriver == null || v.orbit == null || v.orbit.referenceBody == null",
                "GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)",
            }, skips);
        }

        /// <summary>The fate asks the held-ship rule about this very ship, and only a ship with
        /// the fate Lost reaches the one place that deletes.</summary>
        [Fact]
        public void EveryDeletionPassesTheHeldShipRule()
        {
            Assert.Contains(
                "result.Fates.Add(DecideShipPathEnd(plan, v.vesselType, () => IsHeldFromLoss(v, ",
                Regex.Replace(MethodBody("OtherShipPaths", "OtherShipPlans PlanOtherShips"), @"\s+", " "));
            Assert.Contains("if (e.Lost) ApplyShipLoss(",
                Regex.Replace(MethodBody("OtherShipPaths", "void CarryUnloadedShipsAcrossJump"), @"\s+", " "));

            string all = PreparedSource("OtherShipPaths") + PreparedSource("ShipLosses");
            Assert.Equal(2, Regex.Matches(all, @"\bApplyShipLoss\s*\(").Count);
            Assert.Single(Regex.Matches(all, @"\.\s*MurderCrew\s*\("));
            Assert.Single(Regex.Matches(all, @"\.\s*Die\s*\("));
        }

        /// <summary>
        /// A ship whose removal threw may have lost its crew already, so the message names it
        /// too. Outside flight no onVesselWillDestroy handler notes the departure.
        /// </summary>
        [Fact]
        public void ALossIsToldEvenWhenTheRemovalThrew_AndNotedOutsideFlight()
        {
            string body = Regex.Replace(MethodBody("ShipLosses", "void ApplyShipLoss"), @"\s+", " ");
            Assert.Matches(@"catch \(Exception ex\) \{ threw = true;", body);
            Assert.Contains("if (gone || threw) lost.Add(loss);", body);
            Assert.Contains("if (gone && HighLogic.LoadedScene != GameScenes.FLIGHT) ShipLostNote?.Invoke(v, ", body);
        }

        private static string PreparedSource(string part)
        {
            return SourceScanText.StripCommentsAndMaskLiterals(SourceTextCache.ReadAllText(Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek",
                    "Controllers", "TimeJumpManager." + part + ".cs"))));
        }

        private static string MethodBody(string part, string signature)
        {
            string source = PreparedSource(part);
            int at = source.IndexOf(signature + "(", StringComparison.Ordinal);
            Assert.True(at >= 0, "no method " + signature);
            return SourceScanText.BraceMatchedBlock(source, source.IndexOf('{', at));
        }

        [Fact]
        public void ShipsAreFollowedBeforeDebrisAndAsteroids()
        {
            Assert.Equal(0, TimeJumpManager.JumpPathPriority(VesselType.Ship));
            Assert.Equal(0, TimeJumpManager.JumpPathPriority(VesselType.Probe));
            Assert.Equal(0, TimeJumpManager.JumpPathPriority(VesselType.EVA));
            Assert.Equal(1, TimeJumpManager.JumpPathPriority(VesselType.Debris));
            Assert.Equal(2, TimeJumpManager.JumpPathPriority(VesselType.SpaceObject));
        }

        [Fact]
        public void SphereChangesOfAllShipsRunInTimeOrder()
        {
            var plans = new[]
            {
                Changes(100.0, 400.0),
                new JumpPathPlan { Verdict = JumpPathVerdict.NoSphereChange },
                Changes(50.0, 100.0, 500.0),
            };

            List<JumpShipEvent> ordered = TimeJumpManager.OrderShipEvents(plans, new ShipPathEndFate[3]);

            Assert.Equal(new[] { 50.0, 100.0, 100.0, 400.0, 500.0 }, ordered.ConvertAll(c => c.UT));
            Assert.Equal(new[] { 2, 0, 2, 0, 2 }, ordered.ConvertAll(c => c.Ship));
        }

        [Fact]
        public void LogLinesNameTheShipAndTheChange()
        {
            string change = TimeJumpManager.FormatShipSphereChange("forward", 42, "Relay 3", "Mun",
                new OrbitSegment { bodyName = "Kerbin", startUT = 1316.94, semiMajorAxis = 6398896.4, eccentricity = 0.7145222, inclination = 0.084 });
            Assert.Equal("Time jump (forward): ship pid=42 name=Relay 3 changes sphere Mun -> Kerbin at UT=1316.9 " +
                "sma=6398896 ecc=0.71452 inc=0.084", change);

            string left = TimeJumpManager.FormatShipPathLeftToStock("epoch-shift", 7, "Tug", "Kerbin",
                new JumpPathPlan { Verdict = JumpPathVerdict.EndsInAirOrGround, Reason = "hit", EndBody = "Mun", EndUT = 12.34 },
                ShipPathEndFate.KeptHeld);
            Assert.Equal("Time jump (epoch-shift): ship pid=7 name=Tug body=Kerbin left on its old orbit " +
                "verdict=EndsInAirOrGround fate=KeptHeld reason=hit endBody=Mun endUT=12.3", left);

            string lost = TimeJumpManager.FormatShipLost("forward", 7, Loss("Tug", "Mun", VesselType.Ship, crew: 2),
                new JumpPathPlan { EndUT = 12.34 }, gone: true);
            Assert.Equal("Time jump (forward): ship pid=7 name=Tug type=Ship crew=2 lost at UT=12.3 body=Mun " +
                "cause=ground gone=True", lost);
        }

        /// <summary>
        /// Every jump that sets the clock carries the unloaded ships first, right before it.
        /// </summary>
        [Fact]
        public void EveryJumpCarriesTheOtherShipsRightBeforeItSetsTheClock()
        {
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "Parsek", "Controllers"));
            var clockSet = new Regex(@"Planetarium\s*\.\s*SetUniversalTime\s*\(\s*(\w+)\s*\)\s*;");
            var kinds = new List<string>();
            foreach (string path in Directory.GetFiles(dir, "TimeJumpManager*.cs"))
            {
                if (path.EndsWith("TimeJumpManager.OtherShipPaths.cs", StringComparison.Ordinal))
                    continue;
                string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
                foreach (Match m in clockSet.Matches(text))
                {
                    Match before = Regex.Match(text.Substring(0, m.Index),
                        "CarryUnloadedShipsAcrossJump\\(\"([a-z-]+)\", t0, " + m.Groups[1].Value + "\\);\\s*$");
                    Assert.True(before.Success, "a clock set with no carry before it in " + Path.GetFileName(path));
                    kinds.Add(before.Groups[1].Value);
                }
            }
            kinds.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "epoch-shift", "forward", "placement" }, kinds);
        }

        // ---- fixtures ----

        private static JumpPathPlan Changes(params double[] uts)
        {
            var list = new List<OrbitSegment>();
            foreach (double ut in uts)
                list.Add(new OrbitSegment { startUT = ut, bodyName = "Mun" });
            return new JumpPathPlan { Verdict = JumpPathVerdict.SphereChanges, Changes = list };
        }

        /// <summary>The fixture ship's hyperbola (periapsis radius 500 km, ecc 1.2), outbound.</summary>
        private static OrbitSegment MunEscape(double epoch, double exitAfterSeconds)
        {
            const double sma = -2500000.0, ecc = 1.2;
            double n = Math.Sqrt(MunMu / Math.Pow(-sma, 3.0));
            double coshH = (1.0 - MunSoi / sma) / ecc;
            double h = Math.Log(coshH + Math.Sqrt(coshH * coshH - 1.0));
            double exitMean = ecc * Math.Sinh(h) - h;
            return Elements("Mun", 0.084, ecc, sma, 142.0, 178.3, exitMean - n * exitAfterSeconds, epoch);
        }

        /// <summary>
        /// A Kerbin ellipse that would stand <paramref name="offset"/> metres outside the Mun's
        /// centre 14400 s after <see cref="T0"/>, at 0.4 of the Mun's velocity, with no Mun gravity.
        /// </summary>
        private static OrbitSegment MunFlyBy(double offset)
        {
            double passUT = T0 + 14400.0;
            Propagate(MunOrbit(), KerbinMu, passUT, out Vector3d munPosition, out Vector3d munVelocity);
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreate(
                munPosition * (1.0 + offset / munPosition.magnitude), munVelocity * 0.4, KerbinMu, passUT,
                out BallisticExtrapolator.TwoBodyOrbit orbit));
            return BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Kerbin", passUT, passUT);
        }

        private static JumpShipLoss Loss(string name, string body, VesselType type = VesselType.Probe, int crew = 0)
        {
            return new JumpShipLoss { Name = name, Body = body, Type = type, CrewCount = crew };
        }

        /// <summary>A Kerbin ellipse with its high point (300 km) at <see cref="T0"/>.</summary>
        private static OrbitSegment KerbinOrbit(double periapsisAltitude)
        {
            double low = 600000.0 + periapsisAltitude, high = 900000.0;
            return Elements("Kerbin", 0.0, (high - low) / (high + low), (high + low) / 2.0, 0.0, 0.0, Math.PI, T0);
        }

        private static TerrainAltitudeResolver FlatGround(double height)
        {
            return (double latitude, double longitude, out double altitude) => { altitude = height; return true; };
        }

        /// <summary><see cref="KerbinSystem"/> under the end rules stock has in the scene.</summary>
        private static Dictionary<string, ExtrapolationBody> StockKillSystem(bool airKills, double kerbinGround = 0.0)
        {
            Dictionary<string, ExtrapolationBody> bodies = KerbinSystem();
            foreach (ExtrapolationBody body in bodies.Values)
            {
                double ground = body.Name == "Kerbin" ? kerbinGround : 0.0;
                TimeJumpManager.SetStockKillRules(body, airKills, ground, FlatGround(ground));
            }
            return bodies;
        }

        private static Vector3d StateAroundKerbin(OrbitSegment munOrbit, double ut, out Vector3d velocity)
        {
            Propagate(munOrbit, MunMu, ut, out Vector3d position, out velocity);
            Propagate(MunOrbit(), KerbinMu, ut, out Vector3d munPosition, out Vector3d munVelocity);
            velocity += munVelocity;
            return position + munPosition;
        }

        private static void Propagate(OrbitSegment orbit, double mu, double ut, out Vector3d position, out Vector3d velocity)
        {
            Assert.True(BallisticExtrapolator.TryPropagate(orbit, mu, ut, out position, out velocity));
        }

        private static OrbitSegment MunOrbit() => Elements("Kerbin", 0.0, 0.0, 12000000.0, 0.0, 0.0, 1.7, 0.0);

        private static OrbitSegment Elements(
            string body, double inc, double ecc, double sma, double lan, double argPe, double meanAnomaly, double epoch)
        {
            return new OrbitSegment
            {
                startUT = epoch, endUT = epoch, inclination = inc, eccentricity = ecc, semiMajorAxis = sma,
                longitudeOfAscendingNode = lan, argumentOfPeriapsis = argPe, meanAnomalyAtEpoch = meanAnomaly,
                epoch = epoch, bodyName = body,
            };
        }

        private static ParentFrameStateResolver OnRails(OrbitSegment orbit, double parentMu)
        {
            return (double ut, out Vector3d position, out Vector3d velocity) =>
                Propagate(orbit, parentMu, ut, out position, out velocity);
        }

        private static Dictionary<string, ExtrapolationBody> KerbinSystem()
        {
            return new Dictionary<string, ExtrapolationBody>
            {
                ["Sun"] = new ExtrapolationBody { Name = "Sun", GravitationalParameter = SunMu, Radius = 261600000.0 },
                ["Kerbin"] = new ExtrapolationBody
                {
                    Name = "Kerbin", ParentBodyName = "Sun", GravitationalParameter = KerbinMu, Radius = 600000.0,
                    AtmosphereDepth = 70000.0, DeletionAltitude = 25000.0, SphereOfInfluence = 84159286.0,
                    ParentFrameState = OnRails(Elements("Sun", 0.0, 0.0, 13599840256.0, 0.0, 0.0, 3.14, 0.0), SunMu),
                },
                ["Mun"] = new ExtrapolationBody
                {
                    Name = "Mun", ParentBodyName = "Kerbin", GravitationalParameter = MunMu, Radius = 200000.0,
                    SphereOfInfluence = MunSoi, ParentFrameState = OnRails(MunOrbit(), KerbinMu),
                },
            };
        }
    }
}
