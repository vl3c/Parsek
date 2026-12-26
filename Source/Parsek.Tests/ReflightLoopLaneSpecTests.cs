using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of lanes LX-3 (todo LOOP-TIMED-FROM-REPLACED-ATTEMPT) and FW-39 (todo
    /// FAR-WATCH-LOOPED-DEBRIS-HELD-AT-END). Their waits and pinned numbers come from the unit the real
    /// builder makes of the lane's fixture, every pattern is run over the lines the code writes, and the run
    /// before each fix fails its lane.
    /// </summary>
    [Collection("Sequential")]
    public class ReflightLoopLaneSpecTests : IDisposable
    {
        private const string LoopSpec = "LX-3-loop-after-merged-refly.toml";
        private const string WatchSpec = "FW-39-far-watch-looped-dropped-stage.toml";
        private const string Fixture = "refly-split-crewed-merged";
        private const string Tree = "d9f85dd590e848989344b68d473c5fa7";
        private const string Fork = "rec_92498045bde0451ebb7a7a1038a0d06c";
        private const string Lost = "2e31fb1e46d34f8b92aacb9cff38507d";
        private const string WatchFixture = "bdock-relative-recorded";
        private const string WatchTree = "f8090c31dc494aea98986fbf195f9078";
        private const string Booster = "913d13133c314280bc877d2252335660";
        private const uint ShipPid = 1575386027;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public ReflightLoopLaneSpecTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            // The lanes' patterns read these lines, and other test classes leave the builder silenced.
            MissionLoopUnitBuilder.SuppressLogging = false;
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The fixture as the game holds it after the load, its mission looped as the lane loops it.
        private GhostPlaybackLogic.LoopUnit Loop(string fixture, string treeId, double? interval, double switchOnUT,
            List<RecordingSupersedeRelation> replacedRows, out List<Recording> committed)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.RunOptimizationPass();
            committed = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(committed);
            var mission = new Mission("m", treeId, "Kerbal X") { LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = interval ?? 10.0 };
            MissionStore.SetLoopEnabled(mission, true, switchOnUT);
            lines.Clear();
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, RecordingStore.CommittedTrees.ToList(), committed, LoopTiming.DefaultLoopIntervalSeconds,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true), TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit, replacedRows));
            return unit;
        }

        private static Match[] Steps(string spec, string cmd)
            => Regex.Matches(spec, @"(?m)^  \{ cmd = """ + cmd + @""".*$").Cast<Match>().ToArray();

        // The wait offsets after the launch, in the order they are flown.
        private static List<double> Waits(string spec) => Steps(spec, "WarpToUT").Select(m => double.Parse(
            Regex.Match(m.Value, @"\$\{mc\.phaseAnchorUt\+([0-9.]+)\}").Groups[1].Value, IC)).ToList();

        private static string Seam(string text) => "[Parsek][INFO][TestCommands] " + text;
        private static string Mark(string label, double ut)
            => Seam("MISSIONMARK label=" + label + " ut=" + ut.ToString("R", IC));

        private static void CheckContract(string spec, List<string> good, List<string> bad,
            out List<string> unmet, out List<string> hit)
        {
            List<string> required = DepartureTurnLaneSyncTests.Patterns(spec, "required");
            List<string> forbidden = DepartureTurnLaneSyncTests.Patterns(spec, "forbidden");
            string goodLog = string.Join("\n", good), badLog = string.Join("\n", bad);
            Assert.True(required.Count > 8 && forbidden.Count > 4);
            foreach (string p in required)
                Assert.True(Regex.IsMatch(goodLog, p), "no line for " + p + "\n" + goodLog);
            foreach (string p in forbidden)
                Assert.False(Regex.IsMatch(goodLog, p), "a good run writes " + p);
            unmet = required.Where(p => !Regex.IsMatch(badLog, p)).ToList();
            hit = forbidden.Where(p => Regex.IsMatch(badLog, p)).ToList();
        }

        private static string MissionConfigLine(GhostPlaybackLogic.LoopUnit unit, double switchOnUT) => Seam(string.Format(IC,
            "missionconfig applied: mission='{0}' tree={1} loop={2} intervalSeconds={3} anchorUt={4} unitBuilt={5} phaseAnchorUt={6} "
            + "spanSeconds={7} compressedSpanSeconds={8} loiterCutCount={9} ", "Kerbal X", Tree, true, "300",
            switchOnUT.ToString("R", IC), true, unit.PhaseAnchorUT.ToString("R", IC),
            (unit.SpanEndUT - unit.SpanStartUT).ToString("R", IC), (unit.SpanEndUT - unit.SpanStartUT).ToString("R", IC), 0));

        // The members on show at a moment of the run, as the ghost census writes them.
        private static string CensusLine(GhostPlaybackLogic.LoopUnit unit, List<Recording> committed, double ut)
        {
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double loopUT, out _));
            var rows = unit.MemberIndices.Where(i => loopUT >= unit.MemberStartUT(i, committed[i].StartUT)
                    && loopUT <= unit.MemberEndUT(i, committed[i].EndUT))
                .Select(i => new FlightGhostCensusRow
                {
                    Index = i, RecordingId = committed[i].RecordingId, ShortId = committed[i].RecordingId.Substring(0, 8),
                    State = FlightGhostCensusState.Drawn, VisibleParts = 12, AttachedParts = 13, SnapshotParts = 13, DrawnMeshes = 1
                }).ToList();
            return "[Parsek][INFO][GhostCensus] " + FlightGhostCensus.FormatLine(ut, 1f, rows, FlightGhostCensus.FormatRows(rows), true);
        }

        private List<string> FlyLoopLane(string spec, double switchOnUT, bool fixedRun, List<StructureStep> log)
        {
            GhostPlaybackLogic.LoopUnit unit = Loop(Fixture, Tree, 300.0, switchOnUT,
                fixedRun ? MissionReflownFixtureTests.Rows(Fixture) : new List<RecordingSupersedeRelation>(), out List<Recording> committed);
            Assert.Equal(11, committed.Count);
            Assert.InRange(unit.PhaseAnchorUT - switchOnUT, 0.0, 5.0);
            double at(int wait) => unit.PhaseAnchorUT + Waits(spec)[wait];
            int fork = committed.FindIndex(r => r.RecordingId == Fork);
            var all = new List<string>
            {
                TestCommandEditorRouteLine(),
                Seam("uiaction target window=structure target=mission id=" + Tree + " title=Log: Kerbal X mode=Mission steps=" + log.Count + " frames=2"),
                "[Parsek][VERBOSE][UI] Structure window vessel names: tree=" + Tree + " legs=5 partners=0 numbered=0 continuations=1 "
                    + (fixedRun ? "replaced=1 reflights=1" : "replaced=0 reflights=0")
            };
            foreach (string text in new[] { "Flown again from here", "Launch" })
            {
                int n = log.Count(s => s.Label == text);
                if (n > 0)
                    all.Add(Seam("uiaction find window=structure text=" + text + " ctrl=label match=exact matches=" + n
                        + " rect=1,2,3,4 centre=2,4 searched=40"));
            }
            all.AddRange(lines);
            all.Add(MissionConfigLine(unit, switchOnUT));
            all.Add("[Parsek][INFO][GhostCensus] " + FlightGhostCensus.FormatNameLine(
                new FlightGhostCensusRow { Index = fork, RecordingId = Fork, ShortId = Fork.Substring(0, 8) }, false, "Kerbal X"));
            all.Add(Mark("lx3-both", at(1)));
            all.Add(CensusLine(unit, committed, at(1) + 5.0));
            all.Add(Mark("lx3-both-end", at(2)));
            all.Add(CensusLine(unit, committed, at(2) + 1.0));
            all.Add(Mark("lx3-past-loss", at(3)));
            all.Add(CensusLine(unit, committed, at(3) + 5.0));
            all.Add(Mark("lx3-done", at(4)));

            // The header's table and the waits against the recordings.
            double L(string id, bool end)
            {
                Recording r = committed.Single(x => x.RecordingId == id);
                return (end ? r.EndUT : r.StartUT) - unit.SpanStartUT;
            }
            foreach (double v in new[] { L(Lost, false), L(Lost, true), L(Fork, false), L(Fork, true), unit.SpanEndUT - unit.SpanStartUT })
                Assert.Contains("L + " + v.ToString("F2", IC), spec);
            List<double> w = Waits(spec);
            Assert.Equal(5, w.Count);
            Assert.True(w[0] < L(Fork, false) && w[1] > L(Fork, false) + 1.0 && w[2] < L(Lost, true) - 1.0, "the both-up window");
            Assert.True(w[3] > L(Lost, true) + 1.0 && w[4] < L(Fork, true), "the after-loss window");
            Assert.True(w[2] - w[1] > FlightGhostCensus.HeartbeatSeconds + 2.0 && w[4] - w[3] > FlightGhostCensus.HeartbeatSeconds + 2.0);
            return all;
        }

        private static string TestCommandEditorRouteLine() => Seam(
            "launchfromeditor complete scene=FLIGHT vessel=Jumping Flea pid=123 site=LaunchPad situation=PRELAUNCH elapsed=9.1s");

        private static List<StructureStep> LogRows(bool counted)
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees(Fixture, -1).Single(t => t.Id == Tree);
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            return MissionStructureListBuilder.Build(tree, structure,
                counting: counted ? MissionCountingFlight.Of(tree, structure, MissionReflownFixtureTests.Rows(Fixture)) : null);
        }

        [Theory]
        [InlineData(316.0)]
        [InlineData(322.3)]
        [InlineData(345.0)]
        public void LX3_NumbersAndPatternsAreTheLoopUnits_AndTheOldLoopFailsThem(double switchOnUT)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(LoopSpec);
            Assert.Contains("fixtures/saves/" + Fixture + "\"", spec);
            Assert.Contains("tree = \"" + Tree + "\", loop = \"true\", unit = \"sec\", intervalSeconds = \"300\"", spec);

            List<StructureStep> log = LogRows(true);
            Assert.DoesNotContain(log, s => s.Location == "Launch" || s.VesselName == "Launch"); // the exact find is one label
            List<string> good = FlyLoopLane(spec, switchOnUT, true, log);
            List<string> bad = FlyLoopLane(spec, switchOnUT, false, LogRows(false));
            foreach (string l in good.Where(l => l.Contains("MissionLoopUnit") || l.Contains("GhostCensus")))
                output.WriteLine(l);
            CheckContract(spec, good, bad, out List<string> unmet, out List<string> hit);

            output.WriteLine("before the fix, unmet:\n  " + string.Join("\n  ", unmet) + "\nhit:\n  " + string.Join("\n  ", hit));
            Assert.Contains(unmet, p => p.Contains("leaves out replaced=1"));
            Assert.Contains(unmet, p => p.Contains("Flown again from here"));
            Assert.Contains(unmet, p => p.Contains("text=Launch "));
            Assert.Contains(hit, p => p.Contains("members=(?!4 )"));
            Assert.Contains(hit, p => p.Contains(":2e31fb1e:"));
        }

        // Ship to booster at a UT: Kerbal X on the orbit the save holds, set against the ground by the
        // longitude the save holds beside it, and the booster where its recording has it. frozen: the seconds of a
        // time jump the ship did not fly.
        private static double ShipToBoosterMeters(ConfigNode vessel, Recording booster, double ut, double boosterUT, double frozen)
        {
            const double mu = 3.5316e12, radius = 600000.0, day = 21549.425183;
            ConfigNode orbit = vessel.GetNode("ORBIT");
            double O(string key) => double.Parse(orbit.GetValue(key), IC);
            Vector3d At(double t)
            {
                double M = O("MNA") + Math.Sqrt(mu / Math.Pow(O("SMA"), 3)) * (t - O("EPH")), E = M, e = O("ECC");
                for (int i = 0; i < 30; i++) E = M + e * Math.Sin(E);
                double nu = 2.0 * Math.Atan2(Math.Sqrt(1 + e) * Math.Sin(E / 2), Math.Sqrt(1 - e) * Math.Cos(E / 2));
                double r = O("SMA") * (1 - e * Math.Cos(E)), u = nu + O("LPE") * Math.PI / 180, inc = O("INC") * Math.PI / 180;
                double lan = O("LAN") * Math.PI / 180;
                return new Vector3d(
                    r * (Math.Cos(lan) * Math.Cos(u) - Math.Sin(lan) * Math.Sin(u) * Math.Cos(inc)),
                    r * (Math.Sin(lan) * Math.Cos(u) + Math.Cos(lan) * Math.Sin(u) * Math.Cos(inc)),
                    r * Math.Sin(u) * Math.Sin(inc));
            }
            double saved = O("EPH"), now = double.Parse(vessel.GetValue("lon"), IC) * Math.PI / 180;
            Vector3d then = At(saved), ship = At(ut - frozen);
            double lon = now + Math.Atan2(ship.y, ship.x) - Math.Atan2(then.y, then.x) - 2 * Math.PI * (ut - saved) / day;
            double lat = Math.Asin(ship.z / ship.magnitude);
            TrajectoryPoint p = booster.Points.First(x => x.ut >= boosterUT);
            double pLon = p.longitude * Math.PI / 180, pLat = p.latitude * Math.PI / 180, pr = radius + p.altitude;
            double cos = Math.Sin(lat) * Math.Sin(pLat) + Math.Cos(lat) * Math.Cos(pLat) * Math.Cos(lon - pLon);
            return Math.Sqrt(ship.sqrMagnitude + pr * pr - 2 * ship.magnitude * pr * cos);
        }

        private List<string> FlyWatchLane(string spec, double switchOnUT, bool fixedRun)
        {
            GhostPlaybackLogic.LoopUnit unit = Loop(WatchFixture, WatchTree, null, switchOnUT,
                new List<RecordingSupersedeRelation>(), out List<Recording> committed);
            Assert.Equal(22, committed.Count);
            Assert.Equal(27.3 + 21549.425183, unit.PhaseAnchorUT, 3);
            Assert.Contains("launches once per Kerbin day, when the pad is where it was: UT " + unit.PhaseAnchorUT.ToString("F2", IC), spec);
            var all = new List<string>(lines);
            int index = committed.FindIndex(r => r.RecordingId == Booster);
            Recording booster = committed[index];
            Assert.True(booster.IsDebris && booster.LoopSyncParentIdx >= 0);
            List<double> w = Waits(spec);
            Assert.Equal(3, w.Count);
            double startUT = unit.PhaseAnchorUT + w[1], stopUT = unit.PhaseAnchorUT + w[2];

            // The follow's own clock over the leg, once a second, from the real watch controller.
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null) { DestroyGhostResourcesOverrideForTesting = s => { } };
            typeof(ParsekFlight).GetField("engine", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(host, engine);
            var watch = new WatchModeController(host);
            engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex)));
            double clock = 1000.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            lines.Clear();
            double late = double.NaN;
            for (double ut = startUT; ut <= stopUT; ut += 1.0, clock += 1.0)
            {
                late = fixedRun ? watch.ResolveWatchPlaybackUT(booster, null, ut, index) : ut;
                if (fixedRun)
                    Assert.Equal(ut - unit.PhaseAnchorUT + unit.SpanStartUT, late, 6);
                if (ut == startUT)
                    Assert.Equal(!fixedRun, FarWatchGapDecisions.IsPastRecordingEnd(late, booster.StartUT, booster.EndUT));
            }
            Assert.Equal(!fixedRun, late > booster.EndUT - 5.0);

            all.Add(Seam("loadgame complete scene=FLIGHT save=x game-loaded=true expected=Flight"));
            all.Add(Seam("startloopplayback initiated: mission='Kerbal X' tree=" + WatchTree + " relaunchUt="
                + MissionsWindowUI.ComputeNextRelaunchUT(unit, switchOnUT).ToString("R", IC) + " nowUt=" + switchOnUT.ToString("R", IC)));
            all.Add(Mark("fw39-start", startUT));
            all.Add(Seam("farwatch start index=" + index + " mode=follow via=seam tree="));
            all.Add("[Parsek][INFO][FarWatchSafety] " + FarWatchShipSafety.FormatVerdictLine(
                new FarWatchSafetyVerdict { DangerUT = double.PositiveInfinity, ReturnUT = double.PositiveInfinity }, null, 0, "start"));
            all.Add("[Parsek][INFO][FarWatch] " + FarWatchTransitions.FormatTransitionLine(
                FarWatchState.HandoverOut, FarWatchState.Following, FarWatchEndReason.None, Booster, "Kerbal X", ShipPid, 77, startUT + 3));
            List<KeyValuePair<string, string>> status = TestCommandFarWatch.BuildPayload(FarWatchState.Following, 77, ShipPid, index,
                true, FarWatchEndReason.None, double.NaN, default(FarWatchReturnCause), null);
            all.Add(Seam("farwatch start complete " + TestCommandFarWatch.FormatPayload(status)));
            all.Add("[Parsek][INFO][FarWatch] follow body=Kerbin recordingBody=Kerbin match=True rec=#" + index + " mainBody=Kerbin source=Recording");
            if (fixedRun)
                all.AddRange(lines);
            else
                all.Add("[Parsek][INFO][FarWatch] " + FarWatchGapDecisions.FormatPastEndHoldLine(FarWatchEndSpawnHold.BodyFixed,
                    booster.TerminalStateValue, index, Booster, startUT + 3, booster.EndUT, "Kerbin"));
            all.Add(Seam("farwatch status " + TestCommandFarWatch.FormatPayload(status)));
            all.Add("[Parsek][INFO][FarWatch] " + FarWatchTransitions.FormatTransitionLine(
                FarWatchState.Following, FarWatchState.HandoverBack, FarWatchEndReason.SeamStop, Booster, "Kerbal X", ShipPid, 77, stopUT));
            all.Add("[Parsek][INFO][FarWatch] " + FarWatchTransitions.FormatGhostDeviationLine(3.2, 900, 4, Booster)
                + FarWatchTransitions.FormatFollowJumpSuffix(0, 0));
            all.Add("[Parsek][INFO][CameraDrone] " + FarWatchReturnChecks.FormatDroneCheckLine("teardown", 0, 9, null));
            all.Add("[Parsek][INFO][FarWatch] " + FarWatchTransitions.FormatTransitionLine(
                FarWatchState.Teardown, FarWatchState.Idle, FarWatchEndReason.SeamStop, Booster, "Kerbal X", ShipPid, 0, stopUT + 2));
            all.Add(Mark("fw39-done", stopUT + 2));

            // The header's table, the leg inside the fall, and the ship far enough at both ends.
            double drop = booster.StartUT - unit.SpanStartUT, end = booster.EndUT - unit.SpanStartUT;
            Assert.Contains("L + " + drop.ToString("F2", IC), spec);
            Assert.Contains("L + " + end.ToString("F2", IC), spec);
            Assert.True(w[0] < drop && w[1] > drop + 2.0 && w[2] < end - 10.0);
            Assert.True(w[2] + unit.SpanStartUT < booster.Points.Last().ut, "the leg ends inside the booster's own samples");
            ConfigNode vessel = FixtureCorpus.LoadNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), WatchFixture, "persistent.sfs"))
                .GetNode("GAME").GetNode("FLIGHTSTATE").GetNodes("VESSEL").Single(v => v.GetValue("persistentId") == ShipPid.ToString(IC));
            foreach (double ut in new[] { startUT, stopUT })
                foreach (double frozen in new[] { 0.0, unit.PhaseAnchorUT - 15.0 - switchOnUT })
                {
                    double far = ShipToBoosterMeters(vessel, booster, ut, ut - unit.PhaseAnchorUT + unit.SpanStartUT, frozen);
                    output.WriteLine("ut=" + ut.ToString("F1", IC) + " frozen=" + frozen.ToString("F0", IC) + " ship to booster "
                        + (far / 1000).ToString("F0", IC) + " km");
                    Assert.InRange(far, 900000.0, 1300000.0);
                }
            return all;
        }

        [Theory]
        [InlineData(8857.0)]
        [InlineData(8866.1)]
        [InlineData(8880.0)]
        public void FW39_TheLegIsInsideTheFall_AndTheOldClockFailsTheLane(double switchOnUT)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(WatchSpec);
            Assert.Contains("fixtures/saves/" + WatchFixture + "\"", spec);
            Assert.Contains("tree = \"" + WatchTree + "\", loop = \"true\" }, label = \"mc\"", spec);
            Assert.Contains("rec = \"" + Booster + "\", mode = \"follow\"", spec);
            Assert.Null(TestCommandFarWatch.TryParseArgs("start", null, null, "follow", null, Booster, null, null, null, out _));

            List<string> good = FlyWatchLane(spec, switchOnUT, true);
            foreach (string l in good.Where(l => l.Contains("Watch UT") || l.Contains("FarWatch")))
                output.WriteLine(l);
            List<string> bad = FlyWatchLane(spec, switchOnUT, false);
            CheckContract(spec, good, bad, out List<string> unmet, out List<string> hit);

            Assert.Contains(unmet, p => p.Contains("looping parent's clock"));
            Assert.Contains(hit, p => p.StartsWith("follow past the recording end", StringComparison.Ordinal));
        }
    }
}
