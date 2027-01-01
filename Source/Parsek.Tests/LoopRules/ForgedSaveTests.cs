using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A forged flight that went through a save plays as the one in memory does: the save is written as a lane's injection
    /// writes it, read back by the product's own load, and looped or run as a route in both places. Every flight a lane in
    /// harness/scenarios injects, found by its <c>injectedRecordings</c>.
    /// </summary>
    [Collection("Sequential")]
    public class ForgedSaveTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public ForgedSaveTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>Preset, host save, and whether the lane runs it as a route. A route of a part of the flight is told by the recorded
        /// parts, which only the save holds: that flight is compared as a loop here (its route: <see cref="RetouchedFlightsTests"/>).</summary>
        public static IEnumerable<object[]> Lanes()
        {
            string folder = Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios");
            foreach (string file in Directory.GetFiles(folder, "*.toml").OrderBy(f => f, StringComparer.Ordinal))
            {
                string spec = SourceTextCache.ReadAllText(file);
                Match m = Regex.Match(spec, @"(?m)^injectedRecordings\s*=\s*""(forged-[^""]+)""");
                if (m.Success)
                    yield return new object[] { m.Groups[1].Value, Regex.Match(spec, @"saveTemplate\s*=\s*""fixtures/saves/([^""]+)""").Groups[1].Value,
                        spec.Contains("cmd = \"RouteCommand\"") && !spec.Contains("start = \"mining\"") };
            }
            // No lane flies these yet: the loop does not reach the moons (LOOP-PROBES-LET-GO-ON-THE-WAY-MISS-THEIR-MOONS).
            foreach (string name in ProbesToJool.Names)
                yield return new object[] { ForgedSave.Prefix + name, "pad-runway-pair", false };
        }

        // On Windows the injected scenario block ends its lines with CRLF and the host save's own lines end with LF.
        [Fact]
        public void ASaveWithBothLineEnds_IsStagedAsOneWithOne()
        {
            object[] lane = Lanes().First(l => (bool)l[2]);
            string host = File.ReadAllText(Path.Combine(FixtureCorpus.HarnessSavesRoot(), (string)lane[1], "persistent.sfs")).Replace("\r\n", "\n");
            int state = host.IndexOf("\tFLIGHTSTATE", StringComparison.Ordinal);
            string both = host.Substring(0, state).Replace("\n", "\r\n") + host.Substring(state);
            using (LoopWorld world = ForgedSave.World((string)lane[0]))
            {
                ForgedFlight f = ForgedSave.Flight((string)lane[0], world);
                Assert.NotEmpty(f.Stations);
                string staged = ForgedSave.SetStage((string)lane[0], both, f, f.StartUT);
                Assert.Equal(ForgedSave.SetStage((string)lane[0], host, f, f.StartUT), staged);
                Assert.Contains("name = Forged ", staged);
                Assert.DoesNotContain("\r", staged);
            }
        }

        private static List<LaunchTable.Launch> Launches(LoopFlight f)
        {
            Assert.True(f.Refusal == null, f.Refusal);
            // Each launch past several planets, and each window of several ships, is searched for on its own.
            return LaunchTable.First(f.Unit, f.Unit.DrawsEachLaunch || f.Ships > 1 ? 2 : 5);
        }

        private static string Said(IEnumerable<LaunchTable.Launch> l) => string.Join(" ", l.Select(x => x.Cycle + "@" + x.UT.ToString("F3", IC)));

        [Theory]
        [MemberData(nameof(Lanes))]
        public void TheSave_ReadBack_PlaysAsTheFlightInMemory(string preset, string host, bool route)
        {
            string dir = ForgedSave.InjectIntoCopy(preset, Path.Combine(FixtureCorpus.HarnessSavesRoot(), host));
            try
            {
                List<LaunchTable.Launch> inMemory, fromSave;
                List<string> rows;
                string kind;
                using (LoopWorld world = ForgedSave.World(preset))
                {
                    LoopFlight f = ForgedFlights.Play(world, ForgedSave.Flight(preset, world), route);
                    inMemory = Launches(f);
                    kind = LaunchTable.Kind(f.Unit);
                    rows = f.Committed.Select(Row).OrderBy(r => r, StringComparer.Ordinal).ToList();
                }
                LoopFlight.ResetProduct();
                Parsek.Reaim.ReaimPlaybackResolver.Shared.ResetForTesting(); // the loaded flight finds its own launches
                using (LoopWorld world = ForgedSave.World(preset))
                {
                    ConfigNode state = FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")).GetNode("GAME").GetNode("FLIGHTSTATE");
                    world.AddStationsFromSave(state);
                    RecordingTree tree = Load(dir, out ConfigNode mission);
                    Assert.True(double.Parse(state.GetValue("UT"), IC) > tree.Recordings.Values.Max(r => r.EndUT), "the clock is not past the flight");
                    Mission entry = Mission.Load(mission);
                    Assert.Equal(ForgedSave.IsOldLoop(preset), entry.LoopPlayback);
                    LoopFlight f = LoopFlight.FromStore(world, preset);
                    Assert.Equal(rows, f.Committed.Select(Row).OrderBy(r => r, StringComparer.Ordinal));
                    f = route ? f.AsRoute() : f.Loop(m => m.ExcludedIntervalKeys.UnionWith(entry.ExcludedIntervalKeys));
                    fromSave = Launches(f);
                    Assert.Equal(kind, LaunchTable.Kind(f.Unit));
                    output.WriteLine(preset + " " + kind + " " + Said(fromSave) + " rows=" + f.Committed.Count);
                }
                Assert.True(inMemory.Count == fromSave.Count && inMemory.Zip(fromSave, (a, b) => Math.Abs(a.UT - b.UT)).Max() < 0.01,
                    "in memory " + Said(inMemory) + ", from the save " + Said(fromSave));
            }
            finally { Directory.Delete(dir, true); }
        }

        // What of a row the loop reads.
        private static string Row(Recording r) => r.RecordingId + " " + r.ChainId + " " + r.ChainIndex.ToString(IC) + " " + r.VesselPersistentId.ToString(IC) + " "
            + r.RecordedVesselGuid + " " + r.StartUT.ToString("R", IC) + " " + r.EndUT.ToString("R", IC) + " " + r.TerminalStateValue + " " + r.Points.Count.ToString(IC)
            + " " + r.OrbitSegments.Count.ToString(IC) + " " + string.Join(",", r.TrackSections.Select(s => s.environment + "/" + s.referenceFrame + "/" + s.anchorRecordingId));

        // As the game loads it: the tree node, then every sidecar through the store, then the optimizer, which may change nothing.
        private static RecordingTree Load(string dir, out ConfigNode mission)
        {
            ConfigNode scenario = FixtureCorpus.ScenarioNode(dir);
            mission = scenario.GetNodes("MISSION").Single();
            RecordingTree tree = RecordingTree.Load(scenario.GetNodes("RECORDING_TREE").Single());
            Assert.Equal(tree.Id, mission.GetValue("treeId"));
            foreach (Recording r in tree.Recordings.Values)
            {
                string at = Path.Combine(dir, "Parsek", "Recordings", r.RecordingId);
                Assert.True(RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting(r, at + ".prec", at + "_vessel.craft", at + "_ghost.craft"), "sidecars of " + r.RecordingId);
                Assert.NotNull(r.GhostVisualSnapshot);
                Assert.Null(r.VesselSnapshot);
                foreach (ConfigNode part in r.GhostVisualSnapshot.GetNodes("PART").Where(n => n.GetValue("name").Contains("Engine")))
                    Assert.Contains(r.PartEvents, e => e.eventType == PartEventType.EngineShutdown && e.ut == r.StartUT
                        && e.partPersistentId.ToString(IC) == part.GetValue("persistentId"));
                // A height of 0 above the ground makes the ghost stand on it, wherever the sample is.
                foreach (TrajectoryPoint p in r.Points.Concat(r.TrackSections.SelectMany(s => (s.frames ?? new List<TrajectoryPoint>()).Concat(s.bodyFixedFrames ?? new List<TrajectoryPoint>()))))
                    Assert.True(double.IsNaN(p.recordedGroundClearance), "a clearance of " + p.recordedGroundClearance.ToString("R", IC) + " at " + p.ut.ToString("R", IC));
            }
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording r in tree.Recordings.Values) RecordingStore.AddRecordingWithTreeForTesting(r);
            List<string> before = tree.Recordings.Keys.ToList();
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(before, RecordingStore.CommittedRecordings.Select(r => r.RecordingId));
            Assert.True(RouteCandidateFinder.IsTreeFullySealed(tree));
            return tree;
        }

        // A lane names trees and rows by id, and stations by pid.
        [Theory]
        [InlineData("forged-kerbin-two-stations", "pad-runway-pair")]
        [InlineData("forged-kerbin-mun-landing", "pad-runway-pair")]
        [InlineData("forged-opm-polta-priax", "gloops-airshow")]
        [InlineData("forged-mpe-zore-two-stations", "gloops-airshow")]
        [InlineData("forged-x25-kerbin-two-stations", "gloops-airshow")]
        [InlineData("forged-jnsq-kerbin-ground-minmus-station", "fresh-sandbox")]
        public void TwoInjections_WriteTheSameSave(string preset, string host)
        {
            string from = Path.Combine(FixtureCorpus.HarnessSavesRoot(), host), a = ForgedSave.InjectIntoCopy(preset, from), b = ForgedSave.InjectIntoCopy(preset, from);
            try
            {
                Assert.Equal(File.ReadAllText(Path.Combine(a, "persistent.sfs")), File.ReadAllText(Path.Combine(b, "persistent.sfs")));
                List<string> names = Directory.GetFiles(Path.Combine(a, "Parsek", "Recordings")).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToList();
                Assert.Equal(names, Directory.GetFiles(Path.Combine(b, "Parsek", "Recordings")).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
                foreach (string n in names.Where(n => n.EndsWith(".prec", StringComparison.Ordinal)))
                    Assert.Equal(File.ReadAllBytes(Path.Combine(a, "Parsek", "Recordings", n)), File.ReadAllBytes(Path.Combine(b, "Parsek", "Recordings", n)));
            }
            finally
            {
                Directory.Delete(a, true);
                Directory.Delete(b, true);
            }
        }

        // The id is made from what was asked, not from a computed time, whose last digits another machine rounds otherwise.
        [Fact]
        public void TheIdOfAFlight_IsTheOneTheLanesName()
        {
            // Each spec is looked through once, not once for every flight.
            ILookup<string, string> specs = Directory.GetFiles(Path.Combine(FixtureCorpus.RepoRoot(), "harness", "scenarios"), "*.toml")
                .Select(SourceTextCache.ReadAllText)
                .SelectMany(spec => Regex.Matches(spec, "(?m)^injectedRecordings\\s*=\\s*\"([^\"]+)\"").Cast<Match>().Select(m => (Preset: m.Groups[1].Value, Spec: spec)))
                .ToLookup(x => x.Preset, x => x.Spec);
            int named = 0;
            foreach (object[] lane in Lanes())
            {
                var preset = (string)lane[0];
                string id = ForgedSave.TreeId(preset);
                Assert.Matches("^[0-9a-f]{32}$", id);
                // A save that holds its route already: the lane creates nothing, so it names no tree.
                if (ForgedSave.IsOldRoute(preset)) continue;
                foreach (string spec in specs[preset])
                {
                    Assert.Contains("tree = \"" + id + "\"", spec);
                    named++;
                }
            }
            Assert.True(named > 40, named + " specs name a made-up flight");
        }

        [Fact]
        public void TheStation_StandsWhereTheFlightDockedWithIt()
        {
            string dir = ForgedSave.InjectIntoCopy("forged-kerbin-two-stations", Path.Combine(FixtureCorpus.HarnessSavesRoot(), "pad-runway-pair"));
            try
            {
                ConfigNode state = FixtureCorpus.LoadTextNode(Path.Combine(dir, "persistent.sfs")).GetNode("GAME").GetNode("FLIGHTSTATE");
                double clock = double.Parse(state.GetValue("UT"), IC);
                using (LoopWorld world = ForgedSave.World("forged-kerbin-two-stations"))
                {
                    ForgedFlight f = ForgedSave.Flight("forged-kerbin-two-stations", world);
                    world.AddStationsFromSave(state);
                    Assert.Equal(new[] { "A", "B" }, f.Stations.Select(s => s.Name));
                    foreach (ForgedStation s in f.Stations)
                    {
                        ConfigNode v = state.GetNodes("VESSEL").Single(n => n.GetValue("persistentId") == s.Pid.ToString(IC));
                        Assert.Equal(s.LaunchGuid, v.GetValue("pid"));
                        ConfigNode[] parts = v.GetNodes("PART");
                        Assert.Equal(new[] { "Rockomax16.BW", "dockingPort2", "probeCoreOcto.v2" }, parts.Select(p => p.GetValue("name")));
                        RouteConnectionWindow w = f.Committed.SelectMany(r => r.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
                            .First(x => x.TransferTargetVesselPid == s.Pid);
                        Assert.Equal(w.EndpointRootPartUId.ToString(IC), parts[0].GetValue("uid"));
                        Assert.Contains(w.EndpointPartPersistentIds.Single().ToString(IC), parts.Select(p => p.GetValue("persistentId")));
                        foreach (double ut in new[] { w.DockUT, clock, clock + 1.0e5 })
                            Assert.True((world.StationPos(s.Pid, ut) - world.BodyPos(s.Body, ut) - s.Conic.Pos(ut)).magnitude < 1.0, s.Name + " at " + ut.ToString("R", IC));
                    }
                }
                // The player's own vessel is still the one in control.
                Assert.Equal("2", state.GetValue("activeVessel"));
                Assert.Equal(5, state.GetNodes("VESSEL").Length);
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
