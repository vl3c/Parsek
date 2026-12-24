using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Logistics;
using Parsek.TestCommands;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Lane RVR-31 (<c>harness/scenarios/RVR-31-route-long-last-stay.toml</c>): a supply route whose
    /// ship stayed docked at its last stop longer than the drive to it (todo
    /// ROUTE-LONG-LAST-STAY-CUTS-HOP). The <c>long-last-stay</c> preset makes that flight out of
    /// <c>rover-relay-c-recorded</c> (hop 61.64 s, last stay 61.14 s) by letting the docked pair
    /// stand <see cref="ExtraStay"/> longer; the cells below play the edited save through the
    /// lane's clock and are where the lane's numbers come from.
    /// </summary>
    [Collection("Sequential")]
    public class LongLastStayLaneTests : IDisposable
    {
        internal const double ExtraStay = 20.0;
        private const string Host = "rover-relay-c-recorded";
        private const string Spec = "RVR-31-route-long-last-stay.toml";
        // Everything recorded in [LastStandingUT, FlightEndUT) comes ExtraStay later: the undock at
        // 335.32, the pieces' samples from 335.28 on and the drive away, which ends at 375.64. The
        // sample before it is at 334.66, so the longer wait is one step between two samples of the
        // pair at rest, about 1 cm apart.
        private const double LastStandingUT = 335.0;
        private const double FlightEndUT = 376.0;
        private const double LastDock = 274.18, LastUndock = 335.32 + ExtraStay;
        private const double HopStart = 212.54, SpanStart = 111.44, OldLoopEnd = 227.76;
        private const double Run = 162.74, CutRun = 116.02, FirstDock = 44.38;
        private const double KerbinDaySeconds = 21549.425183089825;
        private const string HopId = "5c8476924adb4a1d8bf0215034b69e78";
        private const string DriveAwayId = "ec4bf428ea0048adbeaede46aa2f6b49";
        private const uint RoverB = 90564594u, RoverA = 4280917262u;

        // The recordings with anything at or after LastStandingUT: the stay at A, rover C driving
        // off and the two pieces of rover A's own leg.
        private static readonly string[] MovedRecordings =
        {
            "b9df0ee00fd84831a0d9619b4e34fc97", DriveAwayId,
            "a597f168e5d24e4f94f0803f80246832", "4a61a530e8784a2c9322f00d18ab422f"
        };

        // Nine times in the relay's tree (the stay's end, its window's undock, both ends of the three
        // later recordings, the undock's branch point), the live rover A's creation at that undock, the
        // time stock last ran each of the three rovers and the distance record of the drive away.
        private const int MovedSaveValues = 14;

        private readonly List<string> lines = new List<string>();
        private readonly string dir = Path.Combine(Path.GetTempPath(), "long-last-stay-" + Guid.NewGuid().ToString("N"));

        public LongLastStayLaneTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            RouteWarpLaneFixtureTests.ResetAll();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            CopyFolder(HostDir(), dir);
        }

        public void Dispose()
        {
            RouteWarpLaneFixtureTests.ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            Directory.Delete(dir, recursive: true);
        }

        private static string HostDir() => Path.Combine(FixtureCorpus.HarnessSavesRoot(), Host);

        private static string SidecarPath(string saveDir, string id, string extension)
            => Path.Combine(saveDir, "Parsek", "Recordings", id + extension);

        private static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            foreach (string sub in Directory.GetDirectories(from))
                CopyFolder(sub, Path.Combine(to, Path.GetFileName(sub)));
        }

        // ------------------------------------------------------------------
        // The preset
        // ------------------------------------------------------------------

        /// <summary>
        /// The <c>long-last-stay</c> preset (<c>SyntheticRecordingTests.InjectLongLastStay</c>):
        /// edits the staged host save in place. Only times move; no sample, event or part is added,
        /// dropped or changed. The save file is written last, so the harness's token in it proves the
        /// sidecars too. Refuses a save without exactly the values above, so also a second edit.
        /// </summary>
        internal static void LengthenLastStay(string saveDir, string targetSave)
        {
            var saves = new Dictionary<string, string>();
            foreach (string file in new[] { "persistent.sfs", targetSave }.Distinct())
            {
                string path = Path.Combine(saveDir, file);
                if (!File.Exists(path))
                    continue;
                string text = File.ReadAllText(path);
                Assert.Contains("id = " + RoverRelayCOracleTests.TreeId, text);
                saves[path] = MoveTimes(text, "explicitStartUT|explicitEndUT|undockUT|ut|lct|lastUT|reached", out int moved);
                Assert.True(moved == MovedSaveValues,
                    file + " is not " + Host + " as committed: " + moved + " times to move");
            }
            Assert.NotEmpty(saves);

            foreach (string id in MovedRecordings)
            {
                string mirror = SidecarPath(saveDir, id, ".prec.txt");
                string text = MoveTimes(File.ReadAllText(mirror), "ut|startUT|endUT|epoch", out int moved);
                Assert.True(moved > 0, id + " has no time to move");
                // The one stored orbit (rover C at the undock, a place on the ground) turns with Kerbin.
                text = Regex.Replace(text, @"(?m)^(\s*lan = )([0-9.]+)", m => m.Groups[1].Value
                    + Num(Parse(m.Groups[2].Value) + 360.0 * ExtraStay / KerbinDaySeconds));
                File.WriteAllText(mirror, text);
                WriteBinaryFromMirror(mirror, SidecarPath(saveDir, id, ".prec"));
                // A smoothing cache of the old times under the same epoch: the game builds it again.
                File.Delete(SidecarPath(saveDir, id, ".pann"));
            }
            foreach (KeyValuePair<string, string> save in saves)
                File.WriteAllText(save.Key, save.Value);
        }

        private static string MoveTimes(string text, string keys, out int moved)
        {
            int count = 0;
            string result = Regex.Replace(text, @"(?m)^(\s*(?:" + keys + @") = )([0-9.]+)", m =>
            {
                double ut = Parse(m.Groups[2].Value);
                if (ut < LastStandingUT || ut >= FlightEndUT)
                    return m.Value;
                count++;
                return m.Groups[1].Value + Num(ut + ExtraStay);
            });
            moved = count;
            return result;
        }

        // The recording's binary sidecar from its text mirror, through the game's own reader and writer.
        private static void WriteBinaryFromMirror(string mirror, string path)
        {
            ConfigNode node = ConfigNode.Load(mirror);
            var rec = new Recording { RecordingId = node.GetValue("recordingId"), RecordingFormatVersion = 1 };
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, rec);
            RecordingSidecarStore.WriteTrajectorySidecar(path, rec,
                int.Parse(node.GetValue("sidecarEpoch"), CultureInfo.InvariantCulture));
        }

        private static double Parse(string s) => double.Parse(s, CultureInfo.InvariantCulture);

        private static string Num(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        // catches: the edit writing a sidecar that differs from the recorded one by more than its
        // times. Unedited, the same path gives back three committed files byte for byte. The fourth
        // (rover C driving off, after the last undock) carries four flat points its sections do not
        // hold, which the reader drops at every load and the writer then leaves out.
        [Fact]
        public void ThePresetsWriter_GivesBackTheCommittedSidecars()
        {
            foreach (string id in MovedRecordings)
            {
                WriteBinaryFromMirror(SidecarPath(dir, id, ".prec.txt"), SidecarPath(dir, id, ".prec"));
                Assert.True(id == DriveAwayId || File.ReadAllBytes(SidecarPath(HostDir(), id, ".prec"))
                    .SequenceEqual(File.ReadAllBytes(SidecarPath(dir, id, ".prec"))), id + " is not the recorded file");
            }
            AssertSameRecordings(LoadTree(HostDir()), LoadTree(dir), ut => ut);
        }

        private static void AssertSameRecordings(RecordingTree before, RecordingTree after, Func<double, double> time)
        {
            Assert.Equal(before.Recordings.Count, after.Recordings.Count);
            foreach (Recording was in before.Recordings.Values)
            {
                Recording now = after.Recordings[was.RecordingId];
                Assert.Equal(time(was.StartUT), now.StartUT, 9);
                Assert.Equal(time(was.EndUT), now.EndUT, 9);
                AssertSamePoints(was.Points, now.Points, time);
                Assert.Equal(was.PartEvents.Select(e => (time(e.ut), e.partPersistentId, e.eventType, e.value, e.moduleIndex)),
                    now.PartEvents.Select(e => (e.ut, e.partPersistentId, e.eventType, e.value, e.moduleIndex)));
                Assert.Equal(was.OrbitSegments.Select(o => (time(o.startUT), time(o.endUT), o.semiMajorAxis, o.meanAnomalyAtEpoch)),
                    now.OrbitSegments.Select(o => (o.startUT, o.endUT, o.semiMajorAxis, o.meanAnomalyAtEpoch)));
                Assert.Equal(was.TrackSections.Select(s => (time(s.startUT), time(s.endUT), s.environment, s.referenceFrame, s.source)),
                    now.TrackSections.Select(s => (s.startUT, s.endUT, s.environment, s.referenceFrame, s.source)));
                for (int i = 0; i < was.TrackSections.Count; i++)
                {
                    AssertSamePoints(was.TrackSections[i].frames, now.TrackSections[i].frames, time);
                    AssertSamePoints(was.TrackSections[i].bodyFixedFrames, now.TrackSections[i].bodyFixedFrames, time);
                }
            }
        }

        private static void AssertSamePoints(List<TrajectoryPoint> was, List<TrajectoryPoint> now, Func<double, double> time)
        {
            Assert.Equal(was?.Count ?? 0, now?.Count ?? 0);
            for (int i = 0; i < (was?.Count ?? 0); i++)
            {
                TrajectoryPoint p = was[i], q = now[i];
                Assert.Equal(time(p.ut), q.ut, 9);
                Assert.True(i == 0 || now[i - 1].ut <= q.ut, "time runs back");
                q.ut = p.ut;
                Assert.Equal(p, q);
            }
        }

        // catches: the preset touching anything but the times after the last standing sample, a time
        // left behind, or a save whose recordings no longer agree with their sidecars.
        [Fact]
        public void ThePreset_MovesOnlyTheTimesAfterTheStay()
        {
            LengthenLastStay(dir, "persistent.sfs");

            string[] Files(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(root.Length + 1).Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var changed = Files(HostDir()).Where(p => !File.Exists(Path.Combine(dir, p))
                || !File.ReadAllBytes(Path.Combine(dir, p)).SequenceEqual(File.ReadAllBytes(Path.Combine(HostDir(), p))));
            var expected = new List<string> { "persistent.sfs" };
            foreach (string id in MovedRecordings)
                expected.AddRange(new[] { ".pann", ".prec", ".prec.txt" }.Select(e => "Parsek/Recordings/" + id + e));
            Assert.Equal(expected.OrderBy(p => p, StringComparer.Ordinal), changed);
            Assert.Empty(Files(dir).Except(Files(HostDir())));

            RecordingTree after = LoadTree(dir);
            AssertSameRecordings(LoadTree(HostDir()), after, Moved);

            // The flight still ends before the save's clock.
            Assert.Equal(395.64, after.Recordings.Values.Max(r => r.EndUT), 2);
            Assert.Equal(LastUndock, after.BranchPoints.Max(b => b.UT), 2);
            string save = File.ReadAllText(Path.Combine(dir, "persistent.sfs"));
            Assert.Contains("undockUT = 355.3", save);   // run.py's proof that the preset ran
            Assert.DoesNotContain("undockUT = 355.3", File.ReadAllText(Path.Combine(HostDir(), "persistent.sfs")));
            Assert.ThrowsAny<Exception>(() => LengthenLastStay(dir, "persistent.sfs"));
        }

        private static double Moved(double ut) => ut < LastStandingUT ? ut : ut + ExtraStay;

        // The save as the game reads it: the tree from the save file, the samples from the .prec files.
        private static RecordingTree LoadTree(string saveDir)
        {
            ConfigNode node = FixtureCorpus.ScenarioNode(saveDir).GetNodes("RECORDING_TREE")
                .Single(n => n.GetValue("id") == RoverRelayCOracleTests.TreeId);
            RecordingTree tree = RecordingTree.Load(node);
            foreach (Recording rec in tree.Recordings.Values)
                Assert.True(RecordingSidecarStore.LoadTrajectorySidecarForTesting(
                    SidecarPath(saveDir, rec.RecordingId, ".prec"), rec), "unreadable: " + rec.RecordingId);
            return tree;
        }

        // ------------------------------------------------------------------
        // The lane
        // ------------------------------------------------------------------

        // catches: the last hop cut out of the loop, so the run takes the fuel at rover B and never
        // reaches rover A; and the lane's jumps or patterns leaving the numbers of the real build.
        [Fact]
        public void TheLane_PicksUpAtB_AndDeliversAtA()
        {
            LengthenLastStay(dir, "persistent.sfs");
            F.Loaded f = F.Load(dir, RoverRelayCOracleTests.TreeId);
            var env = new RouteLaneCargo { Resource = "LiquidFuel" };
            env.Stage(RoverB, 200.0, 400.0);
            env.Stage(RoverA, 200.0, 400.0);
            env.Stored[RoverB] = RouteWarpLaneFixtureTests.RoverBStock();
            env.FreeSlots[RoverA] = 3;
            env.InstallMultiStop(RoverB, RoverA);
            foreach (Recording rec in f.Tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(f.Tree);
            RouteOrchestrator.LoopUnitBodyInfoForTesting = f.Source;

            // `RouteCommand create`: two stops, and the loop ends at the last dock.
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(analysis.IsEligible, analysis.RejectDetail);
            Route route = RouteBuilder.BuildRoute(analysis, f.Tree,
                new RouteBuilder.RouteCreationInputs { Name = "relay-c", DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => "0c1d9b7a4e5f46d2a3b8c7e6f5041331", RouteStatus.Paused,
                allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            Assert.Equal(new[] { 155.82, LastDock }, route.Stops.Select(s => Math.Round(s.RecordedDockUT, 2)));
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                f.Tree, route.ExcludedIntervalKeys, out double start, out double end));
            Assert.Equal(SpanStart, start, 1);
            Assert.Equal(LastDock, end, 2);
            RouteStore.AddRoute(route);

            // `RouteCommand send-once` at the press, then the lane's two jumps.
            const double press = 415.0;
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, press));
            GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, press).Value;
            Assert.Equal(Run, unit.SpanEndUT - unit.SpanStartUT, 2);
            Assert.Equal(CutRun, unit.CadenceSeconds, 2);
            // The game's own build, which writes the lane's loop line.
            MissionLoopUnitBuilder.Build(new List<Mission> { RouteBackingMission.BuildMission(route, press) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source);
            double[] jumps = Regex.Matches(SpecText(), @"(?m)^  \{ cmd = ""TimeJump"",\s+args = \{ ut = ""\$\{act\.ut\+([0-9]+)\}""")
                .Cast<Match>().Select(m => Parse(m.Groups[1].Value)).ToArray();
            Assert.Equal(2, jumps.Length);
            Assert.InRange(jumps[0], FirstDock + 2.0, FirstDock + 10.0);
            Assert.InRange(jumps[1], CutRun + 2.0, CutRun + 10.0);

            RouteWarpLaneFixtureTests.TickTo(press + 1.0, press + jumps[0], 1.0, 1.0, env);
            Assert.Equal("44.38:RouteCargoPickedUp", Moves(press));
            Assert.Equal(45.6, env.Amount[RoverB], 6);
            Assert.Equal(200.0, env.Amount[RoverA], 6);
            RouteWarpLaneFixtureTests.TickTo(press + jumps[0] + 1.0, press + jumps[1], 1.0, 1.0, env);
            Assert.Equal("44.38:RouteCargoPickedUp 116.02:RouteCargoDelivered", Moves(press));
            Assert.Equal(400.0, env.Amount[RoverA], 6);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(1, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);

            string dump = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            if (!string.IsNullOrEmpty(dump))
                File.WriteAllLines(Path.Combine(dump, "rvr31.txt"), lines);
            AssertPatterns();
        }

        private static string Moves(double press) => string.Join(" ", RouteEventLog.StoredRows
            .Where(r => r.Type == RouteEventType.RouteCargoPickedUp || r.Type == RouteEventType.RouteCargoDelivered)
            .Select(r => (r.HistoryUT - press).ToString("F2", CultureInfo.InvariantCulture) + ":" + r.Type));

        // The lines only the game writes: the seam's own through its builders, the load, the create and
        // the live tanks' in the format of ParsekTestCommandAddon, LiveOriginDebitWriters and LiveDeliveryWriters.
        private static IEnumerable<string> GameLines()
        {
            const string id = "0c1d9b7a4e5f46d2a3b8c7e6f5041331";
            yield return "[Parsek][INFO][TestCommands] loadgame complete scene=FLIGHT save=RVR-31 game-loaded=true expected=Flight";
            yield return "[Parsek][INFO][TestCommands] routecommand complete action=create tree=" + RoverRelayCOracleTests.TreeId
                + " route=" + id + " name='relay-c' status=Paused intervalSeconds=116.02 transitSeconds=116.02 cadence=1 stops=2 "
                + "manualLoopsCleared=0";
            yield return "[Parsek][INFO][TestCommands] " + TestCommandMissionMark.FormatMarkMessage("rvr31-docked", 463.5);
            yield return "[Parsek][INFO][Route] Origin debit: route=" + id + " origin=B pid=90564594 resource=LiquidFuel "
                + "requested=154.3999999999952 debited=154.3999999999952 tankBefore=200 tankAfter=45.6000000000048 path=loaded parts=whole";
            yield return "[Parsek][INFO][TestCommands] " + RouteLine(id, RouteStatus.Active, 0);
            yield return "[Parsek][INFO][TestCommands] " + TestCommandMissionMark.FormatMarkMessage("rvr31-delivered", 534.5);
            yield return "[Parsek][INFO][Route] Delivery write: route=" + id + " dest=A pid=4280917262 resource=LiquidFuel "
                + "requested=200 written=200 tankBefore=200 tankAfter=400 capacity=400 path=loaded parts=whole";
            yield return "[Parsek][INFO][TestCommands] " + RouteLine(id, RouteStatus.Paused, 1);
        }

        private static string RouteLine(string id, RouteStatus status, int delivered)
        {
            var row = new RouteRow
            {
                Id = id, Name = "relay-c", Status = status, CompletedCycles = delivered, KscOrigin = true,
                Dispatched = 1, PickedUp = 1, Delivered = delivered
            };
            return Assert.Single(TestCommandListHandles.RouteLogLines(
                TestCommandListHandles.BuildRoutesPayload(new[] { row }, 0), ListHandlesKind.Routes));
        }

        private void AssertPatterns()
        {
            string log = string.Join("\n", lines.Concat(GameLines()));
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            Assert.True(required.Length >= 8 && forbidden.Length >= 4);
            foreach (string pattern in required)
                Assert.True(Regex.IsMatch(log, pattern), "no line for " + pattern);
            foreach (string pattern in forbidden)
                Assert.False(Regex.IsMatch(log, pattern), "a green run writes " + pattern);
        }

        private static string[] Patterns(string key)
        {
            string body = Regex.Match(SpecText(), @"(?ms)^" + key + @"\s*= \[\r?\n(.*?)^\]").Groups[1].Value;
            return Regex.Matches(body, @"(?m)^  ""((?:[^""\\]|\\.)*)"",\r?$").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToArray();
        }

        private static string SpecText() => File.ReadAllText(Path.GetFullPath(
            Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", "scenarios", Spec)));

        // ------------------------------------------------------------------
        // The unfixed code
        // ------------------------------------------------------------------

        // The pick before the fix was the undock nearest the last dock on either side
        // (RouteBackingMission.CollectUndockChildLegIdsFrom now takes none before it). On this
        // flight that is the undock the hop started from, and on the host as recorded it is not.
        // With the hop's leg cut the loop ends at 227.76, 46 s before the last dock, and the
        // lane's span and delivery patterns have no line.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheOldPick_CutsTheHop_OnlyOnTheLongerStay(bool lengthened)
        {
            if (lengthened)
                LengthenLastStay(dir, "persistent.sfs");
            RecordingTree tree = LoadTree(dir);
            BranchPoint oldPick = tree.BranchPoints.Where(b => b.Type == BranchPointType.Undock)
                .OrderBy(b => Math.Abs(b.UT - LastDock)).First();
            Assert.Equal(lengthened ? HopStart : LastUndock - ExtraStay, oldPick.UT, 2);
            Assert.Equal(lengthened, oldPick.ChildRecordingIds.Contains(HopId));
            if (!lengthened)
                return;

            HashSet<string> keys = RouteBackingMission.ComputeExcludedIntervalKeys(tree, LastDock, SpanStart);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, keys, out double start, out double end));
            Assert.Equal(LastDock, end, 2);
            keys.Add(HopId);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, keys, out start, out end));
            Assert.Equal(OldLoopEnd, end, 2);
            string oldUnit = string.Format(CultureInfo.InvariantCulture, "MissionLoopUnit: mission='relay-c' "
                + "tree={0} members=3 foreignMembers=0 skipped=0 span=[{1:R},{2:R}] spanDur={3:R} unit=Sec cadence=116.02",
                tree.Id, start, end, end - start);
            Assert.DoesNotContain(Patterns("required").Where(p => p.StartsWith("MissionLoopUnit", StringComparison.Ordinal)),
                p => Regex.IsMatch(oldUnit, p));
        }
    }
}
