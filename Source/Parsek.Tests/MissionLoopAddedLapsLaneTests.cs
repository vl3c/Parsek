using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Lane LSD-13 (harness/scenarios/LSD-13-mission-loop-added-laps.toml) with no game: the
    /// pad-launched mission of `depot-route-recorded` (launch, parking orbit, dock with its Depot,
    /// undock) looped, so that it leaves when the Depot passes over the pad. Every number the lane pins is computed here from the fixture.
    /// </summary>
    [Collection("Sequential")]
    public class MissionLoopAddedLapsLaneTests : IDisposable
    {
        private const string Fixture = "depot-route-recorded", Tree = "c9ef80ee91b34de2b3717a4fb8bd1226";
        private const string Spec = "LSD-13-mission-loop-added-laps.toml";
        private const string Ship = "a85a7ae00da043c28e13fe221630ce85", Depot = "0c8ec58d618246e38eafedc116a262c8";
        private const string ShipLaunch = "44129e52aec64f08b25cdd3ca22ea34d", Docked = "70667ab4a1d34ef0bc05ce9911bfcd30";
        private const string Undocked = "efb9be7191284013983a9f3662604bc4";
        private const uint DepotPid = 3620499050u;
        private const double KerbinDay = 21549.425183089825;
        private readonly List<string> lines = new List<string>();

        public MissionLoopAddedLapsLaneTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            GhostPlaybackLogic.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            StationLadder.GroundLaunchesTurnForTesting = null;
            VesselNameStore.ResetForTesting();
        }

        // The mission as the seam loops it: the saved entry (10 s, seconds), anchored at the load.
        private static GhostPlaybackLogic.LoopUnitSet Build(F.Loaded f)
        {
            var mission = new Mission("m", Tree, "Kerbal X #2")
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = 10.0, LoopAnchorUT = SaveUT() + 3.0 };
            return MissionLoopUnitBuilder.Build(new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source);
        }

        private static double SaveUT() => double.Parse(FixtureCorpus.LoadTextNode(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), Fixture, "persistent.sfs")).GetNode("GAME").GetNode("FLIGHTSTATE")
            .GetValue("UT"), CultureInfo.InvariantCulture);

        private static string SpecText() => File.ReadAllText(Path.GetFullPath(Path.Combine(
            FixtureCorpus.HarnessSavesRoot(), "..", "..", "scenarios", Spec)));

        /// <summary>What one drawn instant of a recording reads on each surface, in seconds of spin.</summary>
        private static double SurfaceShift(F.Loaded f, GhostPlaybackLogic.LoopUnitSet units, GhostPlaybackLogic.LoopUnit unit,
            string recordingId, double liveUT, double launch, out double drawnUT, out LoopTurnBack turnBack)
        {
            int i = F.IndexOf(f, recordingId);
            Recording rec = f.Committed[i];
            drawnUT = GhostPlaybackLogic.ResolveTrackingStationSampleUT(i, rec.StartUT, rec.EndUT, liveUT, units, out bool hidden);
            Assert.False(hidden, recordingId + " hidden at " + liveUT.ToString("R", CultureInfo.InvariantCulture));
            // The map line, the markers and the Space Center ghost read this one.
            turnBack = GhostPlaybackLogic.ResolveSampleLoopTurnBack(i, liveUT, drawnUT,
                f.Committed.Cast<IPlaybackTrajectory>().ToList(), units, new LoopTurnBackBodiesCache());
            Assert.NotNull(turnBack.Bodies);
            double map = GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, "Kerbin").Seconds;
            // The flight ghost is stamped with this one.
            double flight = GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(liveUT, launch, drawnUT, unit.SpanStartUT);
            Assert.Equal(flight, map, 6);
            return map;
        }

        // Every step the drive hangs on the launch, read off the spec: its rate and its UT past it.
        private static List<double> LaunchRelativeWarps(string spec)
            => Regex.Matches(spec, "^\\s*\\{ cmd = \"WarpToUT\",\\s*args = \\{ ut = \"\\$\\{slp\\.relaunchUt\\+([0-9.]+)\\}\"", RegexOptions.Multiline)
                .Cast<Match>().Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();

        // Every place the lane looks at, off its spec: the ship alone, beside its Depot, docked, and on
        // its own again at the Space Center, each with the stretch of recording it must fall in. The dock is
        // with a station of the mission's own recording: the ship is lined up with the live Depot, which
        // stands in for the docked pair, so its clock runs ahead of the others on the way in: up to
        // `aheadSeconds` less of a turn at the same instant, given back up to the dock.
        private void AssertLooks(F.Loaded f, GhostPlaybackLogic.LoopUnitSet units, GhostPlaybackLogic.LoopUnit unit,
            double launch, IReadOnlyList<double> looks, double turnSeconds, double aheadSeconds)
        {
            Assert.NotNull(unit.StationApproach);
            Assert.Equal(DepotPid, unit.StationApproach.StationPid);
            Assert.Contains(lines, l => l.Contains(unit.StationApproach.Describe()));
            Assert.True(unit.StationApproach.IsHiddenAfterDock(F.IndexOf(f, Docked)), unit.StationApproach.Describe());
            Assert.False(unit.StationApproach.IsHiddenAfterDock(F.IndexOf(f, Undocked)), unit.StationApproach.Describe());

            double drawn = 0.0;
            LoopTurnBack turnBack = default(LoopTurnBack);
            void Look(double rel, double stays, string recordingId, ReferenceFrame frame, double ahead = 0.0)
            {
                double shift = SurfaceShift(f, units, unit, recordingId, launch + rel, launch, out drawn, out turnBack);
                Assert.InRange(shift, turnSeconds - ahead - 0.05, turnSeconds + 0.05);
                double from = drawn;
                Assert.Contains(f.Committed[F.IndexOf(f, recordingId)].TrackSections, x => x.referenceFrame == frame
                    && x.startUT <= from && from + stays <= x.endUT);
            }
            // The ship alone, closing in; the look has 25 s before the burn's stretch ends.
            Look(looks[0], 25.0, Ship, ReferenceFrame.Absolute, aheadSeconds);
            Assert.InRange(drawn, 17212.0, 17219.0);
            // Beside its Depot, which is recorded against the ship and takes the ship's turn.
            Look(looks[1], 20.0, Ship, ReferenceFrame.Absolute, aheadSeconds);
            Look(looks[1], 25.0, Depot, ReferenceFrame.Relative);
            TrackSection against = f.Committed[F.IndexOf(f, Depot)].TrackSections.Single(
                x => x.startUT <= drawn && drawn <= x.endUT);
            // Stored against the ship's first piece, the one its name was given at the launch.
            Assert.Equal(ShipLaunch, against.anchorRecordingId);
            Assert.Equal(f.Tree.Recordings[Ship].ChainId, f.Tree.Recordings[ShipLaunch].ChainId);
            Assert.Equal(turnSeconds, ParsekFlightGhostPositioner.RecordedAnchorTurnSeconds(turnBack,
                new AnchorPose(Vector3d.zero, Quaternion.identity, 0, ShipLaunch, ShipLaunch, "Kerbin")).Seconds, 6);
            // Docked, in flight; then the ship on its own again, at the Space Center.
            Look(looks[2], 25.0, Docked, ReferenceFrame.Absolute);
            Look(looks[3], 10.0, Undocked, ReferenceFrame.Relative);
            string beside = f.Committed[F.IndexOf(f, Undocked)].TrackSections.Single(
                x => x.startUT <= drawn && drawn <= x.endUT).anchorRecordingId;
            Assert.Equal(turnSeconds, turnBack.AnchoredBodyFixedShiftFor(beside, "Kerbin").Seconds, 2);
            Assert.True(ParsekKSC.IsKscDrawEligible(f.Committed[F.IndexOf(f, Undocked)]));
        }

        // catches: a surface that does not turn what was recorded over the ground by the laps a run
        // added. A loop from the pad to its station adds none any more, so this is the one place its
        // whole flight is checked with added laps; the launch windows are what a loop that cannot turn
        // its launch keeps.
        [Fact]
        public void ARunThatAddsTwoLaps_TurnsEverySurfaceByThem()
        {
            StationLadder.GroundLaunchesTurnForTesting = false;
            F.Loaded f = F.Load(Fixture, Tree);
            GhostPlaybackLogic.LoopUnitSet units = Build(f);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(units.UnitsByOwner.Values);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.HasPhasingKnob);
            Assert.True(s.TryGetLaunchUT(0, out double launch));
            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry t));
            Assert.Equal(44519.10, launch, 2);
            Assert.Equal(5L, t.KeptRevs);
            Assert.Equal(2790.94, t.Inserts[0].LapSeconds, 2);
            double added = GhostPlaybackLogic.TotalInsertLength(t.Inserts);
            Assert.Equal(2.0 * t.Inserts[0].LapSeconds, added, 6);
            Assert.Equal(93.2, GhostPlaybackLogic.LoopTurnBackDegrees(added, KerbinDay), 1);
            // Its station is 10 km from the recorded place and no coast is aimed: the way in is guided.
            Assert.True(unit.StationApproach.FramesAlongOrbit && unit.StationApproach.BesideFrames != null);
            AssertLooks(f, units, unit, launch, new[] { 21375.0, 21500.0, 21645.0, 21760.0 }, added, 5.0);
        }

        // catches: a drive whose looks fall outside the stretches they are for, a jump that moves
        // the Depot off the phase the launch is timed to, and pins that are not the fixture's.
        [Fact]
        public void LaneLsd13_TheLoopLeavesWhenTheDepotPasses_AndNothingOverTheGroundTurns()
        {
            string spec = SpecText();
            F.Loaded f = F.Load(Fixture, Tree);
            StationLiveOrbit depot = f.Source.Live[DepotPid];
            GhostPlaybackLogic.LoopUnitSet units = Build(f);
            GhostPlaybackLogic.LoopUnit unit = Assert.Single(units.UnitsByOwner.Values);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.NotNull(s.PathTurn);
            double launch = s.NextLaunchAfter(SaveUT());
            Assert.Equal(37087.64, launch, 2);
            Assert.Contains(string.Format(CultureInfo.InvariantCulture, "relaunchUt={0:F0}", Math.Floor(launch)), spec);
            Assert.Equal(1420.25, unit.SpanStartUT, 2);

            // The jump: whole Depot orbits, landing before the first look.
            double period = 2.0 * Math.PI * Math.Sqrt(
                Math.Pow(depot.Elements.semiMajorAxis, 3.0) / StationMeetingPointTests.KerbinMu);
            double jump = double.Parse(Regex.Match(spec, "deltaSeconds = \"([0-9.]+)\"").Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.Equal(6.0 * period, jump, 2);
            List<double> looks = LaunchRelativeWarps(spec);
            Assert.Equal(new[] { 15793.0, 15918.0, 16063.0, 16178.0 }, looks);
            Assert.InRange(jump, 0.0, looks[0] - 60.0);
            AssertLooks(f, units, unit, launch, looks, 0.0, 0.0);

            // The jump keeps the launch, with the Depot up to 10 s ahead of or behind its phase.
            foreach (double off in new[] { -10.0, 0.0, 10.0 })
            {
                StationLockMemo.ResetForTesting();
                StationLaunchCommitment.ResetForTesting();
                StationLoopCancel.ResetForTesting();
                StationLiveOrbit moved = depot;
                moved.Elements.meanAnomalyAtEpoch -= 2.0 * Math.PI * (jump + off) / period;
                f.Source.Live[DepotPid] = moved;
                MissionRelaunchSchedule again = Build(f).UnitsByOwner.Values.Single().RelaunchSchedule;
                Assert.InRange(again.NextLaunchAfter(SaveUT()), launch - 15.0, launch + 15.0);
            }
        }
    }
}
