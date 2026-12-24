using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The two presets behind lanes CI-14 and CI-15 (<see cref="DriftDockPresets"/>), injected into
    /// a temp copy of their host: the save must have the shape the lanes rely on, and the lanes'
    /// regexes must match the lines the shipped code prints and the lines it printed before the fix.
    /// </summary>
    [Collection("Sequential")]
    public class DriftDockPresetTests : IDisposable
    {
        private const string SpecCi14 = "CI-14-resumed-spawn-docked-rewind.toml";
        private const string SpecCi15 = "CI-15-refly-hold-from-own-world.toml";
        private const double DockUT = 405.0;
        private const double RewindUT = 342.9;
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public DriftDockPresetTests()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "parsek-driftdock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ClaimedVesselHoldGhost.ResetRewindSaveVesselsForTesting();
            VesselNameStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }

        private string Inject(Action<ScenarioWriter> populate)
        {
            string savePath = Path.Combine(tempDir, "persistent.sfs");
            File.Copy(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "dkn-drift-dock-lko", "persistent.sfs"),
                savePath, overwrite: true);
            var writer = new ScenarioWriter().WithV3Format();
            populate(writer);
            writer.InjectIntoSaveFile(savePath, savePath + ".tmp");
            File.Copy(savePath + ".tmp", savePath, overwrite: true);
            return savePath;
        }

        private static ConfigNode Game(string path)
        {
            ConfigNode loaded = ConfigNode.Load(path);
            return loaded.GetNode("GAME") ?? loaded;
        }

        private static ConfigNode Vessel(ConfigNode flightState, uint pid) =>
            flightState.GetNodes("VESSEL").Single(
                v => v.GetValue("persistentId") == pid.ToString(CultureInfo.InvariantCulture));

        private static ConfigNode ParsekNode(ConfigNode game) =>
            game.GetNodes("SCENARIO").Single(s => s.GetValue("name") == "ParsekScenario");

        private static RecordingTree ResumedTree()
        {
            RecordingBuilder b = DriftDockPresets.ResumedTug();
            RecordingTree tree = ScenarioWriter.MaterializeTree(new[] { b });
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(
                b.BuildTrajectoryNode(), tree.Recordings[DriftDockPresets.ResumedRecordingId]);
            return tree;
        }

        // The docking flight as the lane commits it: the station recorded, the tug absorbed.
        private static RecordingTree DockTree()
        {
            Recording Leg(string id, double start, double end) => new Recording
            {
                RecordingId = id,
                TreeId = "dock-tree",
                VesselName = "DKN Station",
                VesselPersistentId = DriftDockPresets.StationPid,
                RecordedVesselGuid = DriftDockPresets.StationGuid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
            };
            Recording before = Leg("station", 358, DockUT);
            before.ChildBranchPointId = "bp-dock";
            Recording after = Leg("stack", DockUT, 415);
            after.ParentBranchPointId = "bp-dock";
            after.TerminalStateValue = TerminalState.Orbiting;
            var tree = new RecordingTree { Id = "dock-tree", RootRecordingId = "station" };
            tree.Recordings["station"] = before;
            tree.Recordings["stack"] = after;
            tree.BranchPoints.Add(ScenarioWriter.DockBranch("bp-dock", new[] { "station" }, "stack", DockUT,
                targetVesselPid: DriftDockPresets.TugPid, targetVesselGuid: DriftDockPresets.TugGuid));
            return tree;
        }

        private static List<string> Patterns(string spec, string list)
        {
            List<string> patterns = DepartureTurnLaneSyncTests.Patterns(
                DepartureTurnLaneSyncTests.ReadSpec(spec), list);
            Assert.NotEmpty(patterns);
            return patterns;
        }

        private static string One(string spec, string list, string fragment) =>
            Patterns(spec, list).Single(p => p.Contains(fragment));

        // ---- CI-14 ----

        [Fact]
        public void ResumedSpawnDock_SaveCarriesTheLinkedRecordingAndCommNet()
        {
            string path = Inject(DriftDockPresets.PopulateResumedSpawnDock);
            File.WriteAllText(path, DriftDockPresets.EnableCommNet(File.ReadAllText(path)));
            string text = File.ReadAllText(path);
            Assert.Contains("EnableCommNet = True", text);
            Assert.DoesNotContain("EnableCommNet = False", text);

            ConfigNode game = Game(path);
            ConfigNode tug = Vessel(game.GetNode("FLIGHTSTATE"), DriftDockPresets.TugPid);
            Assert.Equal(DriftDockPresets.TugName, tug.GetValue("name"));
            Assert.Equal(DriftDockPresets.TugGuid, tug.GetValue("pid"));

            ConfigNode scenario = ParsekNode(game);
            ConfigNode rec = scenario.GetNodes("RECORDING_TREE").Single().GetNodes("RECORDING").Single();
            Assert.Equal(DriftDockPresets.ResumedRecordingId, rec.GetValue("recordingId"));
            Assert.Null(rec.GetValue("spawnedPid"));

            // The link row the save holds is the one that joins the live tug to its recording.
            Assert.True(VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                DriftDockPresets.TugGuid, DriftDockPresets.OriginalLaunchGuid));
            VesselNameStore.Load(scenario);
            Assert.False(VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                DriftDockPresets.TugGuid, DriftDockPresets.OriginalLaunchGuid));
            string loaded = One(SpecCi14, "required", "Loaded VESSEL_NAMES");
            Assert.Contains(logLines, l => Regex.IsMatch(l, loaded));
        }

        [Fact]
        public void ResumedSpawnDock_TheDockMarksTheRecording_OnlyThroughTheLink()
        {
            RecordingTree tree = ResumedTree();
            Recording resumed = tree.Recordings[DriftDockPresets.ResumedRecordingId];
            Assert.Equal(DriftDockPresets.TugPid, resumed.VesselPersistentId);
            Assert.Equal(DriftDockPresets.ResumedStartUT, resumed.StartUT, 6);
            Assert.Equal(DriftDockPresets.ResumedEndUT, resumed.EndUT, 6);
            Assert.True(RewindUT < resumed.StartUT && resumed.EndUT < DriftDockPresets.HostSaveUT);
            RecordingStore.AddCommittedInternal(resumed);
            string required = One(SpecCi14, "required", "match=baked-pid");
            const string station = "MISSIONMARK label=ci14-station ut=357.90\n";

            int Mark() => TreeCommitService.MarkTerminalSpawnSupersededByDockMerge(
                DriftDockPresets.TugPid, DriftDockPresets.TugGuid, DriftDockPresets.StationPid,
                "0123456789abcdef0123456789abcdef", "CreateMergeBranch");

            Assert.Equal(0, Mark());   // no link: what the code before the fix always answered
            Assert.DoesNotMatch(required, station + string.Join("\n", logLines));
            VesselNameStore.Load(Wrap(DriftDockPresets.ResumeLinkNode()));
            Assert.Equal(1, Mark());
            Assert.Matches(required, station + string.Join("\n", logLines));
        }

        [Fact]
        public void ResumedSpawnDock_AfterTheRewind_TheTugIsHeldForTheDockAndCoveredWhileItsRecordingPlays()
        {
            VesselNameStore.Load(Wrap(DriftDockPresets.ResumeLinkNode()));
            var trees = new List<RecordingTree> { ResumedTree(), DockTree() };
            Dictionary<uint, GhostChain> chains = GhostChainWalker.ComputeAllGhostChains(trees, RewindUT, null);
            ReFlyHoldEntry hold = RewindVesselHold.CollectChainHolds(
                chains, RewindUT, pid => pid == DriftDockPresets.TugPid ? DriftDockPresets.TugGuid : null)
                .Single(h => h.Pid == DriftDockPresets.TugPid);
            Assert.Equal("stack", hold.RecordingId);

            var recs = trees.SelectMany(t => t.Recordings.Values).ToList();
            bool Covered(double ut) => ClaimedVesselHoldGhost.CoveredByRecording(
                DriftDockPresets.TugPid, DriftDockPresets.TugGuid, recs, ut);
            Assert.False(Covered(RewindUT));
            Assert.True(Covered(350.0));
            Assert.False(Covered(356.0));
        }

        [Theory]
        [InlineData(346.2, true)]
        [InlineData(354.98, true)]
        [InlineData(355.44, true)]
        [InlineData(355.52, false)]
        [InlineData(356.10, false)]
        [InlineData(371.00, false)]
        public void Ci14_HoldGhostPatterns_SplitAtTheRecordingsEnd(double ut, bool insideRecording)
        {
            string line = "invokerewindtolaunch complete rec=x tree=y adjustedUT=342.9 elapsed=1\n"
                + ClaimedVesselHoldGhost.BuildShownMessage(DriftDockPresets.TugPid, DriftDockPresets.TugName,
                    DriftDockPresets.TugPid, false, "Kerbin", 3, DockUT, ut, fromRewindSave: true);
            Assert.Equal(insideRecording,
                Regex.IsMatch(line, One(SpecCi14, "forbidden", "Claimed vessel hold ghost shown")));
            Assert.Equal(!insideRecording,
                Regex.IsMatch(line, One(SpecCi14, "required", "Claimed vessel hold ghost shown")));
        }

        // ---- CI-15 ----

        [Fact]
        public void HoldCopyReFly_RewindSaveHoldsTheHostsShipsAndTheTwoSlotsAwayFromThem()
        {
            var ic = CultureInfo.InvariantCulture;
            string path = Inject(DriftDockPresets.PopulateHoldCopyReFly);
            ConfigNode host = Game(path).GetNode("FLIGHTSTATE");
            ConfigNode world = Game(Path.Combine(tempDir, "Parsek", "RewindPoints",
                DriftDockPresets.RewindPointId + ".sfs")).GetNode("FLIGHTSTATE");

            Assert.Equal(DriftDockPresets.SplitUT, double.Parse(world.GetValue("UT"), ic), 6);
            Assert.True(DriftDockPresets.SplitUT < RewindUT - 5.0);
            Assert.Equal(5, world.GetNodes("VESSEL").Length);
            foreach (uint pid in new[] { DriftDockPresets.StationPid, DriftDockPresets.TugPid, DriftDockPresets.WatcherPid })
                Assert.Equal(Vessel(host, pid).ToString(), Vessel(world, pid).ToString());

            double tugMna = double.Parse(Vessel(world, DriftDockPresets.TugPid).GetNode("ORBIT").GetValue("MNA"), ic);
            var partIds = new HashSet<string>();
            foreach (ConfigNode v in world.GetNodes("VESSEL"))
                foreach (ConfigNode p in v.GetNodes("PART"))
                    Assert.True(partIds.Add(p.GetValue("uid")), "part id used twice: " + p.GetValue("uid"));
            foreach (string id in new[] { DriftDockPresets.UpperRecordingId, DriftDockPresets.BoosterRecordingId })
            {
                ConfigNode slot = Vessel(world, ScenarioWriter.DeriveVesselPersistentId(id));
                Assert.Equal(ScenarioWriter.DeriveVesselLaunchGuid(id), slot.GetValue("pid"));
                Assert.Equal("ORBITING", slot.GetValue("sit"));
                double away = Math.Abs(double.Parse(slot.GetNode("ORBIT").GetValue("MNA"), ic) - tugMna) * 700000.0;
                Assert.InRange(away, 5000.0, 30000.0);
            }
        }

        [Fact]
        public void HoldCopyReFly_TheScrubKeepsTheTugForTheHold()
        {
            Inject(DriftDockPresets.PopulateHoldCopyReFly);
            string temp = Path.Combine(tempDir, "Parsek_Rewind_test.sfs");
            File.Copy(Path.Combine(tempDir, "Parsek", "RewindPoints", DriftDockPresets.RewindPointId + ".sfs"), temp);
            RewindInvoker.ReFlySaveScrubResult scrub = RewindInvoker.ScrubQuicksaveToSelectedSlotForReFly(
                temp, DriftDockPresets.BuildRewindPoint(), DriftDockPresets.BoosterSlotIndex);
            Assert.True(scrub.Applied);
            ConfigNode world = Game(temp).GetNode("FLIGHTSTATE");
            Assert.Equal(DriftDockPresets.TugGuid, Vessel(world, DriftDockPresets.TugPid).GetValue("pid"));
            Assert.Equal(4, world.GetNodes("VESSEL").Length);
        }

        [Fact]
        public void Ci15_Patterns_TellTheFixedReFlyFromTheOldOne()
        {
            string fixedOrder = One(SpecCi15, "required", "reason=refly-start");
            string staleCopy = One(SpecCi15, "forbidden", "from=rewind-save");
            string otherDrop = One(SpecCi15, "forbidden", "Rewind-save copies dropped");

            // The real capture and the real drop, on the host's own ships.
            ConfigNode host = Game(Inject(DriftDockPresets.PopulateHoldCopyReFly)).GetNode("FLIGHTSTATE");
            Assert.True(ClaimedVesselHoldGhost.CaptureRewindSaveVessels(
                host, new HashSet<uint> { DriftDockPresets.TugPid }) > 0);
            Assert.NotNull(ClaimedVesselHoldGhost.TryGetRewindSaveVessel(DriftDockPresets.TugPid, DriftDockPresets.TugGuid));
            logLines.Clear();
            ClaimedVesselHoldGhost.DropRewindSaveVessels("refly-start");
            Assert.Null(ClaimedVesselHoldGhost.TryGetRewindSaveVessel(DriftDockPresets.TugPid, DriftDockPresets.TugGuid));
            string dropped = Assert.Single(logLines);

            string Shown(bool copy) => ClaimedVesselHoldGhost.BuildShownMessage(DriftDockPresets.TugPid,
                DriftDockPresets.TugName, DriftDockPresets.TugPid, false, "Kerbin", 3, DockUT, 331.2, copy);
            const string start = "MISSIONMARK label=ci15-refly ut=358.02\n"
                + "Re-Fly (Rewind-to-Separation) StartInvoke: sess=abc rp=rp_hcr_root slot=1. Re-fly from x\n";

            string after = start + dropped + "\n" + Shown(false);
            Assert.Matches(fixedOrder, after);
            Assert.DoesNotMatch(staleCopy, after);
            Assert.DoesNotMatch(otherDrop, after);

            string before = start + Shown(true);
            Assert.DoesNotMatch(fixedOrder, before);
            Assert.Matches(staleCopy, before);
            Assert.Matches(otherDrop, dropped.Replace("refly-start", "cold-load"));
        }

        private static ConfigNode Wrap(ConfigNode child)
        {
            var scenario = new ConfigNode("SCENARIO");
            scenario.AddNode(child);
            return scenario;
        }
    }
}
