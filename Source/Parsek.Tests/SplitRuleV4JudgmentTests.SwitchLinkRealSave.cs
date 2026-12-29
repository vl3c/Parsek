using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SWITCH-LINK-LOST-AT-COMMIT on the recorded save <c>bdock-relative-recorded</c>: its ships are
    /// flown on through the production restore pick, the segment builder and
    /// <see cref="TreeCommitService.CommitTree"/>, saved and loaded through the production writers
    /// and readers over a copy of its files.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const string RsFixture = "bdock-relative-recorded";
        private const string RsShipTree = "f8090c31dc494aea98986fbf195f9078";
        private const string RsShip = "695d66fd5d5e4c3688f2182f75863df9";
        private const string RsProbeTree = "55111233ca554938af70def7a82db7a5";
        private const string RsProbe = "58843aab1d2840c8be688ad14fa88e58";
        private const string RsProbeRp = "rp_8fb7ffa595d84e33acc2f051d49759ee";
        /// <summary>The decouple inside the ship's last row (UT 381, the row ends at 386): the
        /// link the row holds before it is flown on.</summary>
        private const string RsShipStaging = "ce30558a387647d9a1b3d26f60ba587f";

        private string rsDir;
        private ParsekScenario rsScenario;

        /// <summary>Runs <paramref name="body"/> over a private copy of the save in
        /// <paramref name="saveDir"/>, loaded (the recorded docking save when none is given).</summary>
        private void RsRun(Action body, string saveDir = null, Action<ConfigNode> editScenario = null)
        {
            bool committed = saveDir == null;
            saveDir = saveDir ?? Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture);
            rsDir = Path.Combine(Path.GetTempPath(), "parsek-switch-link-" + Guid.NewGuid().ToString("N"));
            try
            {
                string dst = Path.Combine(rsDir, "Parsek", "Recordings");
                Directory.CreateDirectory(dst);
                foreach (string f in Directory.GetFiles(Path.Combine(saveDir, "Parsek", "Recordings")))
                    File.Copy(f, Path.Combine(dst, Path.GetFileName(f)));
                RecordingPaths.SaveRootOverrideForTesting = rsDir;
                SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
                ConfigNode scen = committed
                    ? FixtureCorpus.ScenarioNodes(saveDir).Single()
                    : ConfigNode.Load(Path.Combine(saveDir, "persistent.sfs")).GetNode("GAME")
                        .GetNodes("SCENARIO").Single(n => n.GetValue("name") == "ParsekScenario");
                // The docking save names one sidecar an epoch behind its file, which a real load
                // answers by setting the ship's tree aside whole.
                foreach (ConfigNode rec in RsRecordings(scen))
                    if (rec.GetValue("recordingId") == RsShip) rec.SetValue("sidecarEpoch", "2");
                editScenario?.Invoke(scen);
                rsScenario = new ParsekScenario
                {
                    RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                    LedgerTombstones = new List<LedgerTombstone>(),
                    RewindPoints = (scen.GetNode("REWIND_POINTS")?.GetNodes("POINT") ?? new ConfigNode[0])
                        .Select(RewindPoint.LoadFrom).ToList(),
                };
                ParsekScenario.SetInstanceForTesting(rsScenario);
                RsLoad(scen);
                logLines.Clear();
                body();
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                try { Directory.Delete(rsDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static IEnumerable<ConfigNode> RsRecordings(ConfigNode scen)
            => scen.GetNodes("RECORDING_TREE").SelectMany(t => t.GetNodes("RECORDING"));

        /// <summary>The cold load's order over the trees of <paramref name="scen"/>: the production
        /// tree load, the optimizer pass, the orphan relink, the load-time sweep and the reaper.</summary>
        private void RsLoad(ConfigNode scen)
        {
            RecordingStore.ResetForTesting();
            SplitRuleV4.CurrentVersionForTesting = SplitRuleV4.Version;
            ParsekScenario.LoadRecordingTrees(scen, RecordingStore.CommittedRecordings);
            CommittedListOptimizer.RunOptimizationPass();
            EffectiveState.ResetCachesForTesting();
            SwitchSegmentBuilder.RelinkOrphanSegments(RecordingStore.CommittedTrees.ToList(), "test load");
            LoadTimeSweep.Run();
            RewindPointReaper.ReapOrphanedRPs();
            rsScenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
        }

        private static ConfigNode RsSave()
        {
            var node = new ConfigNode("SCENARIO");
            ParsekScenario.SaveTreeRecordings(node);
            return node;
        }

        private Dictionary<string, string> RsFiles()
        {
            using (var md5 = System.Security.Cryptography.MD5.Create())
                return Directory.GetFiles(rsDir, "*", SearchOption.AllDirectories)
                    .ToDictionary(f => f, f => Convert.ToBase64String(md5.ComputeHash(File.ReadAllBytes(f))));
        }

        /// <summary>One Tracking Station Fly as <c>ParsekFlight.TryRestoreCommittedTreeForSpawnedActiveVessel</c>
        /// runs it (restore pick, then a new segment past the resume gap), and the commit. Returns
        /// the recording the flight hangs under.</summary>
        private static string RsFly(uint pid, string guid, double ut, double seconds, TerminalState end, string segId)
        {
            Assert.True(ParsekFlight.TryTakeCommittedTreeForSpawnedVesselRestore(pid, out RecordingTree live,
                out string target, out _, guid, ut));
            Recording t = live.Recordings[target];
            Assert.True(ParsekFlight.IsResumeAcrossRecordingGap(t.EndUT, ut, out _));
            var c = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, target, pid, t.VesselName, ut,
                SwitchSegmentEntryReason.ResumedSpawnedVessel, Guid.Empty, Guid.NewGuid(), segId, "bp-" + segId,
                u => new TrajectoryPoint { ut = u, altitude = 80000, bodyName = "Kerbin" });
            Assert.True(c.Created, c.FailureReason);
            Recording seg = live.Recordings[segId];
            FlyOn(seg, Build("x" + segId, ut, Lko(seconds)));
            seg.RecordedVesselGuid = guid;
            Orbiting(seg, 680000, 0.006);
            seg.TerminalStateValue = end;
            Assert.True(TreeCommitService.CommitTree(live));
            CommittedTreeRestoreAttempt.ClearCommittedTreeRestoreAttempt("test");
            CommittedListOptimizer.RunOptimizationPass();
            EffectiveState.ResetCachesForTesting();
            return target;
        }

        private static string RsFlyShip(double after, string segId)
        {
            Recording ship = Stored(RsShipTree).Recordings[RsShip];
            return RsFly(ship.VesselPersistentId, ship.RecordedVesselGuid, ship.EndUT + after, 500, TerminalState.Orbiting, segId);
        }

        private static string RsFlyShipTreeProbe(double after, string segId)
        {
            RecordingTree t = Stored(RsShipTree);
            Recording probe = t.Recordings.Values.Single(r => r.VesselName == "Kerbal X Probe" && r.ParentBranchPointId != null
                && !r.IsDebris && r.SpawnedVesselPersistentId != 0u);
            return RsFly(probe.SpawnedVesselPersistentId, probe.RecordedVesselGuid,
                t.Recordings[RsShip].EndUT + after, 500, TerminalState.Orbiting, segId);
        }

        private static string RsFlyProbe(string segId)
        {
            Recording p = Stored(RsProbeTree).Recordings[RsProbe];
            return RsFly(p.SpawnedVesselPersistentId, p.RecordedVesselGuid, p.EndUT + 5000, 600, TerminalState.Landed, segId);
        }

        private static List<string> RsRows(string treeId)
            => MissionVesselRowBuilder.Build(MissionCompositionBuilder.Build(MissionStructureBuilder.Build(Stored(treeId))))
                .Select(r => r.StartEvent + ">" + r.EndEvent + " " + r.StartUT.ToString("F0", Ic) + ".." + r.EndUT.ToString("F0", Ic))
                .ToList();

        private static string RsLink(string treeId, string id) => Stored(treeId).Recordings[id].ChildBranchPointId;

        // ------------------------------------------------------------------ the commit

        // The ship dropped a probe and flew on before its first flight was committed, so its row
        // already held a link, to that decouple.
        // catches: the old link kept, the Missions row ending at the first flight, a third flight
        // hung under the first one, the probe's flight between them changing the pick.
        [Fact]
        public void SwitchLink_RealSave_ShipProbeShip_OneLineToTheLastFlight()
        {
            RsRun(() =>
            {
                Assert.Equal(RsShipStaging, RsLink(RsShipTree, RsShip));
                Assert.Equal(new[] { "Launch>Orbiting 27..387" }, RsRows(RsShipTree).ToArray());
                Dictionary<string, string> files = RsFiles();

                Assert.Equal(RsShip, RsFlyShip(5000, "ship-on1"));
                Assert.Equal("bp-ship-on1", RsLink(RsShipTree, RsShip));
                Assert.Equal(new[] { "Launch>Orbiting 27..5887" }, RsRows(RsShipTree).ToArray());

                string probe = RsFlyShipTreeProbe(7000, "probe-on1");
                Assert.Equal("bp-probe-on1", RsLink(RsShipTree, probe));
                Assert.Equal("ship-on1", RsFlyShip(10000, "ship-on2"));
                Assert.Equal("bp-ship-on1", RsLink(RsShipTree, RsShip));
                Assert.Equal("bp-ship-on2", RsLink(RsShipTree, "ship-on1"));
                Assert.Equal(new[] { "Launch>Orbiting 27..10887" }, RsRows(RsShipTree).ToArray());

                RsSave();
                Dictionary<string, string> after = RsFiles();
                foreach (KeyValuePair<string, string> f in files) Assert.Equal(f.Value, after[f.Key]);
            });
        }

        // catches: the ship's old end spawning a vessel of its own when nothing but the link says
        // the ship flew on (no spawn stamp, so the commit leaves no superseded mark): the row is a
        // later chain piece, and the reader that looks at the branch points' parents skips it there.
        [Fact]
        public void SwitchLink_RealSave_TheOldEndDoesNotSpawn_OnTheLinkAlone()
        {
            RsRun(() =>
            {
                Stored(RsShipTree).Recordings[RsShip].TerminalSpawnSupersededByRecordingId = null;
                RsFlyShip(5000, "ship-on1");
                RecordingTree t = Stored(RsShipTree);
                Assert.Null(t.Recordings[RsShip].TerminalSpawnSupersededByRecordingId);
                Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(t.Recordings[RsShip], false, t).needsSpawn);
                SwSet(t, RsShip, RsShipStaging);
                Assert.True(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(t.Recordings[RsShip], false, t).needsSpawn);
            });
        }

        // Taking the live copy's link drops the old one, as every commit did before split rule
        // version 4 (the live copy replaced the row). So each reader that finds the decouple only
        // through the row's own link must answer as it does for a row of version 3.
        // catches: a version-4 row read differently from a version-3 one after the same flight.
        [Fact]
        public void SwitchLink_RealSave_ReadersAnswerAsForARowBeforeVersion4()
        {
            string v4 = null, v3 = null;
            RsRun(() => v4 = RsReadersAfterTheShipFliesOn());
            RsRun(() => v3 = RsReadersAfterTheShipFliesOn(), null, scen =>
            {
                foreach (ConfigNode rec in RsRecordings(scen))
                    if (rec.GetValue("recordingId") == RsShip) rec.SetValue("splitRuleVersion", "3");
            });
            output.WriteLine(v4);
            Assert.Equal(v3, v4);
        }

        private string RsReadersAfterTheShipFliesOn()
        {
            RsFlyShip(5000, "ship-on1");
            RecordingTree t = Stored(RsShipTree);
            Recording ship = t.Recordings[RsShip];
            IReadOnlyList<Recording> all = RecordingStore.CommittedRecordings;
            Func<int, string> name = i => i < 0 ? "none" : all[i].RecordingId;
            var lines = new List<string>();
            lines.Add("link " + ship.ChildBranchPointId);
            lines.Add("missions rows " + string.Join(" | ", RsRows(RsShipTree)));
            lines.Add("mission events " + string.Join(" | ", MissionEventDigest.Build(DockEventGraph.Build(RecordingStore.CommittedTrees, null), t, null, null, null)
                .Select(e => e.UT.ToString("F1", Ic) + " " + e.Verb + " " + e.SubjectName)));
            lines.Add("rewind point " + UnfinishedFlightClassifier.TryResolveRewindPointForRecording(ship, out RewindPoint rp, out int slot)
                + " " + (rp?.RewindPointId ?? "-") + " " + slot.ToString(Ic));
            lines.Add("re-fly " + UnfinishedFlightClassifier.IsVisibleUnfinishedFlight(ship, out string why) + " " + why);
            var marker = new ReFlySessionMarker { SessionId = "x", TreeId = t.Id, OriginChildRecordingId = RsShip,
                SupersedeTargetId = RsShip, InvokedUT = 382, RewindPointUT = 382 };
            lines.Add("re-fly merge set " + string.Join(",", EffectiveState.BuildSubtreeClosureUncached(marker, RsShip).OrderBy(x => x)));
            lines.Add("debris of the decouple " + string.Join(",", t.Recordings.Values
                .Where(r => r.ParentBranchPointId == RsShipStaging).Select(r => r.RecordingId + ":" + r.ParentAnchorRecordingId).OrderBy(x => x)));
            lines.Add("watch goes on to " + name(GhostPlaybackLogic.FindNextWatchTarget(ship, all, RecordingStore.CommittedTrees, _ => true)));
            foreach (SplitRuleV4.LineInput l in SplitRuleV4.BuildLines(t, null).OrderBy(x => x.Key))
                lines.Add("line " + string.Join(">", l.Pieces.Select(p => p.Rec.RecordingId)) + " fences "
                    + string.Join(",", l.Fences.Select(f => f.UT.ToString("R", Ic))));
            lines.Add("leaf " + GhostPlaybackLogic.IsEffectiveLeafForVessel(ship, t) + " " + GhostPlaybackLogic.IsNonLeafInTree(ship, t));
            return string.Join("\n", lines);
        }

        // A dropped probe, committed in orbit, is flown on and lands without earning anything.
        // catches: the probe's Re-Fly offer staying open (its merge would replace the landing too),
        // and the rewind point outliving the save and load.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SwitchLink_RealSave_LandedProbe_ItsReFlyOfferIsClosed(bool linkLost)
        {
            RsRun(() =>
            {
                // The probe is in orbit: offered on its own row, not listed (rewind design 1.9).
                Func<bool> offered = () => EffectiveState.ComputeERS().Any(
                    m => m.RecordingId == RsProbe && EffectiveState.IsUnfinishedFlight(m));
                Assert.True(offered());
                Assert.DoesNotContain(UnfinishedFlightsGroup.ComputeMembers(), m => m.RecordingId == RsProbe);
                Assert.Equal(RsProbe, RsFlyProbe("probe-on"));
                Assert.Equal("bp-probe-on", RsLink(RsProbeTree, RsProbe));
                if (linkLost) SwSet(Stored(RsProbeTree), RsProbe, null);
                rsScenario.BumpSupersedeStateVersion();
                Assert.Equal(linkLost, offered());
                // What a Re-Fly of the probe would replace: the landed flight as well, which is why
                // the offer must not stand.
                RewindPoint rp = rsScenario.RewindPoints.Single(p => p.RewindPointId == RsProbeRp);
                var marker = new ReFlySessionMarker { SessionId = "x", TreeId = RsProbeTree, OriginChildRecordingId = RsProbe,
                    SupersedeTargetId = RsProbe, RewindPointId = RsProbeRp, InvokedUT = rp.UT, RewindPointUT = rp.UT };
                Assert.Contains("probe-on", EffectiveState.BuildSubtreeClosureUncached(marker, RsProbe));
                if (linkLost) return;
                RsLoad(RsSave());
                Assert.DoesNotContain(rsScenario.RewindPoints, p => p.RewindPointId == RsProbeRp);
            });
        }
    }
}
