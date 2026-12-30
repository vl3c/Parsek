using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SWITCH-LINK-LOST-AT-COMMIT-OLD-SAVES (<see cref="LostSwitchLinkRepair"/>): saves version 1.0.5
    /// wrote hold a version-4 recording that its later flight names as the parent and that does not
    /// name that flight back. The load puts the link back only where no kerbal and no Re-Fly offer
    /// other than the stale one changes (owner card 2026-12-18 "Build the safe repair").
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        /// <summary>The produced save of lane FW-24 on main c56d94b1c6 (run 2026-12-16_2332), cut to
        /// the ParsekScenario node and the recordings' files: Kerbal X (Valentina and Bob aboard)
        /// recorded, committed, flown on from the Tracking Station and committed by a build with the
        /// defect.</summary>
        private static string Sw105Save(string name) => Path.Combine(MissionProfileFixtureTests.FixtureRoot(),
            "..", "..", "..", "Source", "Parsek.Tests", "Fixtures", "SwitchLink105", name);

        private const string Sw105First = "0e4b065b576947f0925ddeb79f447bd7";
        private const string Sw105Second = "5e01fa79-3ba5-46b4-9535-4a47359e479c";
        private const string Sw105Switch = "1909bdd0-8a43-4cbf-8321-f4c93e49653e";
        private const string Sw105Tree = "8770c3dd980446fb9a8774a1ecde58cd";
        /// <summary>The backup of persistent.sfs, relative to the save folder.</summary>
        private static readonly string SwBackup = Path.Combine(SwBackupDir("."), "persistent.sfs");

        private static string SwBackupDir(string saveDir) => RecordingPaths.SwitchLinkRepairBackupDirectory(saveDir);

        private static LostSwitchLinkTally SwRepair(RecordingTree t, LostSwitchLinkRepairContext ctx = null)
            => LostSwitchLinkRepair.Run(t, ctx ?? new LostSwitchLinkRepairContext { Source = "test" });

        private List<string> SwLostLines() => logLines.Where(l => l.Contains("lost switch link")).ToList();

        // ------------------------------------------------------------------ the FW-24 save

        // Kerbal X carries Valentina and Bob, so its link stays as 1.0.5 left it, on every load.
        // catches: a crewed ship repaired, a sidecar file touched, a backup written for a load that
        // repaired nothing, a second load deciding differently from the first.
        [Fact]
        public void SwitchLinkLoad_SaveWrittenBy105_CrewedShip_LeftOnEveryLoad_FilesUntouched()
        {
            RsRun(() =>
            {
                Assert.Null(RsLink(Sw105Tree, Sw105First));
                Assert.Null(RsLink(Sw105Tree, Sw105Second));
                Dictionary<string, string> files = RsFiles();
                for (int load = 0; load < 2; load++)
                {
                    ConfigNode save = RsSave();
                    Assert.Null(RsRecordings(save).Single(r => r.GetValue("recordingId") == Sw105First).GetValue("childBranchPointId"));
                    logLines.Clear();
                    RsLoad(save);
                    Assert.Null(RsLink(Sw105Tree, Sw105First));
                    string left = Assert.Single(SwLostLines(), l => l.Contains("lost switch link left"));
                    Assert.Contains("[INFO][SplitParentLinks] LoadRecordingTrees: lost switch link left rec=" + Sw105First, left);
                    Assert.Contains("link=none flownOnAt=" + Sw105Switch + " reason=crew-aboard", left);
                    Assert.Single(logLines, l => l.Contains("LoadRecordingTrees: lost switch links: restored=0 left=1 (crew-aboard=1)"));
                    Assert.DoesNotContain(logLines, l => l.Contains("lost switch link restored") || l.Contains("save backed up"));
                    Assert.DoesNotContain(logLines, l => l.Contains("[WARN][SplitParentLinks]"));
                    Assert.Equal(files, RsFiles());
                }
            }, Sw105Save("fw24"), scen =>
                Assert.Null(RsRecordings(scen).Single(r => r.GetValue("recordingId") == Sw105First).GetValue("childBranchPointId")));
        }

        // The rule finds the FW-24 row; only its crew keeps the repair off. With no kerbal aboard
        // either flight the same stored rows are repaired, with one line naming both ids.
        // catches: the crew skip hiding a rule that no longer matches the 1.0.5 save at all.
        [Fact]
        public void SwitchLinkLoad_SaveWrittenBy105_WithoutItsCrew_IsRepaired_OneInfoLine()
        {
            RsRun(() =>
            {
                RecordingTree t = Stored(Sw105Tree);
                Assert.Equal(LostSwitchLinkRepair.ReasonCrewAboard,
                    Assert.Single(SwRepair(t).Reasons).Key);
                foreach (string id in new[] { Sw105First, Sw105Second })
                {
                    Recording r = t.Recordings[id];
                    foreach (ConfigNode snap in new[] { r.VesselSnapshot, r.GhostVisualSnapshot })
                        foreach (ConfigNode part in snap?.GetNodes("PART") ?? new ConfigNode[0])
                            part.RemoveValues("crew");
                    r.CrewEndStates = null;
                    r.StartCrew = null;
                    r.EndCrew = null;
                    r.EvaCrewName = null;
                }
                logLines.Clear();
                LostSwitchLinkTally tally = SwRepair(t);
                Assert.Equal(1, tally.Restored);
                string line = Assert.Single(SwLostLines());
                Assert.Contains("[INFO][SplitParentLinks] test: lost switch link restored rec=" + Sw105First, line);
                Assert.Contains("old=none new=" + Sw105Switch, line);
                Assert.Equal(Sw105Switch, t.Recordings[Sw105First].ChildBranchPointId);
                Assert.False(t.Recordings[Sw105First].FilesDirty);
                Assert.Equal(0, SwRepair(t).Restored);
            }, Sw105Save("fw24"));
        }

        // FW-24's save holds no rewind point; the load must not make or open one.
        [Fact]
        public void SwitchLinkLoad_SaveWrittenBy105_NoPointNoOpenSlot()
        {
            SwRunWithPointFiles(() =>
            {
                SwLoadAndCollect(RsSave());
                Assert.Empty(SwPointState());
            }, Sw105Save("fw24"));
        }

        // ------------------------------------------------------------------ the recorded docking save

        private static ConfigNode Sw105Shape(ConfigNode save, string id, string link)
        {
            ConfigNode rec = RsRecordings(save).Single(r => r.GetValue("recordingId") == id);
            Assert.StartsWith("bp-", rec.GetValue("childBranchPointId"));
            rec.RemoveValue("childBranchPointId");
            if (link != null) rec.AddValue("childBranchPointId", link);
            return save;
        }

        private static void Sw105SetMergeState(ConfigNode save, string id, MergeState state)
        {
            ConfigNode rec = RsRecordings(save).Single(r => r.GetValue("recordingId") == id);
            rec.SetValue("mergeState", state.ToString(), true);
        }

        /// <summary>The probe's later flight with the probe's own snapshots, as a real commit stores
        /// them (the test flight builder writes none, which the repair reads as crew unknown).</summary>
        private static void SwProbeOnSnapshots(string segId = "probe-on")
        {
            RecordingTree t = Stored(RsProbeTree);
            Recording p = t.Recordings[RsProbe], on = t.Recordings[segId];
            on.VesselSnapshot = p.VesselSnapshot?.CreateCopy();
            on.GhostVisualSnapshot = (p.GhostVisualSnapshot ?? p.VesselSnapshot)?.CreateCopy();
            Assert.NotNull(on.GhostVisualSnapshot);
            on.MarkFilesDirty();
        }

        private static bool SwOffered(string id)
            => EffectiveState.ComputeERS().Any(m => m.RecordingId == id && EffectiveState.IsUnfinishedFlight(m));

        // The ship (Kerbal X, crewed) kept its link to its own decouple in 1.0.5; the dropped probe
        // (no crew) lost its link and landed, so its Re-Fly offer is the stale one.
        // catches: the crewed ship repaired; the probe not repaired; the stale offer left open.
        [Fact]
        public void SwitchLinkLoad_UncrewedProbeRepaired_CrewedShipLeft()
        {
            RsRun(() =>
            {
                RsFlyShip(5000, "ship-on1");
                RsFlyProbe("probe-on");
                SwProbeOnSnapshots();
                ConfigNode save = Sw105Shape(RsSave(), RsShip, RsShipStaging);
                Sw105Shape(save, RsProbe, null);
                Dictionary<string, string> files = RsFiles();
                logLines.Clear();
                RsLoad(save);
                Assert.Single(logLines, l => l.Contains("lost switch link restored rec=" + RsProbe)
                    && l.Contains("old=none new=bp-probe-on"));
                Assert.Single(logLines, l => l.Contains("lost switch link left rec=" + RsShip)
                    && l.Contains("link=" + RsShipStaging) && l.Contains("reason=crew-aboard"));
                Assert.Single(logLines, l => l.Contains("lost switch links: restored=1 left=1 (crew-aboard=1)"));
                Assert.Equal(RsShipStaging, RsLink(RsShipTree, RsShip));
                Assert.Equal("bp-probe-on", RsLink(RsProbeTree, RsProbe));
                Assert.False(SwOffered(RsProbe));
                Assert.DoesNotContain(rsScenario.RewindPoints, p => p.RewindPointId == RsProbeRp);
                RsSave();
                Assert.Equal(files, RsFiles());
            });
        }

        // In 1.0.5 ship, probe, ship left the third flight under the first one: two flights name the
        // first row. Which one its link meant is not known, and the third flight is not moved.
        // catches: a guess between two flights, or a flight moved to another parent.
        [Fact]
        public void SwitchLinkLoad_ThirdFlightUnderTheFirstRow_StaysThere_OneLine()
        {
            RsRun(() =>
            {
                RsFlyShip(5000, "ship-on1");
                SwSet(Stored(RsShipTree), RsShip, RsShipStaging);
                RsFlyShipTreeProbe(7000, "probe-on1");
                Assert.Equal(RsShip, RsFlyShip(10000, "ship-on2"));
                ConfigNode save = Sw105Shape(RsSave(), RsShip, RsShipStaging);
                logLines.Clear();
                RsLoad(save);
                Assert.Equal(RsShipStaging, RsLink(RsShipTree, RsShip));
                Assert.Equal(new[] { RsShip }, Stored(RsShipTree).BranchPoints.Single(b => b.Id == "bp-ship-on2").ParentRecordingIds.ToArray());
                string line = Assert.Single(logLines, l => l.Contains("lost switch link left"));
                Assert.Contains("[INFO]", line);
                Assert.Contains("link=" + RsShipStaging, line);
                Assert.Contains("bp-ship-on1", line);
                Assert.Contains("bp-ship-on2", line);
                Assert.Contains("reason=more-than-one", line);
            });
        }

        // ------------------------------------------------------------------ the rewind points

        /// <summary>Every rewind point of the scenario and every open Re-Fly slot (the reaper's rule:
        /// the slot's effective recording is not concluded), and the point files on disk.</summary>
        private List<string> SwPointState()
        {
            var lines = new List<string>();
            foreach (RewindPoint rp in rsScenario.RewindPoints)
            {
                lines.Add("point " + rp.RewindPointId);
                foreach (ChildSlot slot in rp.ChildSlots)
                {
                    Recording tip = EffectiveState.FindCommittedRecordingByIdRaw(slot.EffectiveRecordingId(rsScenario.RecordingSupersedes));
                    if (tip != null && tip.MergeState != MergeState.Immutable)
                        lines.Add("open " + rp.RewindPointId + " slot " + slot.SlotIndex.ToString(Ic));
                }
            }
            string dir = Path.Combine(rsDir, "Parsek", "RewindPoints");
            if (Directory.Exists(dir))
                lines.AddRange(Directory.GetFiles(dir).Select(f => "file " + Path.GetFileName(f)));
            return lines.OrderBy(x => x, StringComparer.Ordinal).ToList();
        }

        /// <summary><see cref="RsRun"/> with the save's rewind point files copied too.</summary>
        private void SwRunWithPointFiles(Action body, string saveDir)
        {
            RsRun(body, saveDir, scen =>
            {
                string src = Path.Combine(saveDir, "Parsek", "RewindPoints"), dst = Path.Combine(rsDir, "Parsek", "RewindPoints");
                if (!Directory.Exists(src)) return;
                Directory.CreateDirectory(dst);
                foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)));
            });
        }

        /// <summary>The load, and the file collection once no older save lists a point any more,
        /// which is when the file of a reaped point goes.</summary>
        private void SwLoadAndCollect(ConfigNode save)
        {
            RsLoad(save);
            ParsekFileCollector.ResetForTesting();
            Assert.True(ParsekFileCollector.Run("test", rsScenario).Ran);
            ParsekFileCollector.ResetForTesting();
        }

        // The repair, the load-time sweep and the reaper over a save with three real points. The
        // ship and the probe were flown on in 1.0.5; the probe landed, so its offer is the stale one.
        // catches: any other point, file or open slot going with it, or the stale one staying.
        [Fact]
        public void SwitchLinkLoad_RealPoints_OnlyTheStaleOneGoes()
        {
            SwRunWithPointFiles(() =>
            {
                RsFlyShip(5000, "ship-on1");
                RsFlyProbe("probe-on");
                SwProbeOnSnapshots();
                ConfigNode save = Sw105Shape(RsSave(), RsShip, RsShipStaging);
                Sw105Shape(save, RsProbe, null);
                SwSet(Stored(RsShipTree), RsShip, RsShipStaging);
                SwSet(Stored(RsProbeTree), RsProbe, null);
                EffectiveState.ResetCachesForTesting();
                List<string> before = SwPointState();
                SwLoadAndCollect(save);
                List<string> after = SwPointState();
                output.WriteLine(string.Join("\n", before) + "\n--\n" + string.Join("\n", after));
                Assert.Equal(3, before.Count(l => l.StartsWith("file ")));
                Assert.Equal(new[] { "file " + RsProbeRp + ".sfs.gz", "open " + RsProbeRp + " slot 1", "point " + RsProbeRp },
                    before.Except(after).ToArray());
                Assert.Empty(after.Except(before));
            }, Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture));
        }

        // The probe's later flight crashed. A 1.0.6 commit keeps that offer open and reading the
        // crash; 1.0.5 never marked the crash open, so writing only the link would close the offer.
        // The row is left, and the offer stays open on it.
        // catches: the repair closing an offer 1.0.6 keeps open, deleting its point or its file.
        [Fact]
        public void SwitchLinkLoad_LaterFlightCrashed_OfferStaysOpen()
        {
            SwRunWithPointFiles(() =>
            {
                Recording p = Stored(RsProbeTree).Recordings[RsProbe];
                Assert.Equal(RsProbe, RsFly(p.SpawnedVesselPersistentId, p.RecordedVesselGuid, p.EndUT + 5000, 600,
                    TerminalState.Destroyed, "probe-on"));
                SwProbeOnSnapshots();
                ConfigNode save = Sw105Shape(RsSave(), RsProbe, null);
                Sw105SetMergeState(save, "probe-on", MergeState.Immutable);
                SwSet(Stored(RsProbeTree), RsProbe, null);
                Stored(RsProbeTree).Recordings["probe-on"].MergeState = MergeState.Immutable;
                EffectiveState.ResetCachesForTesting();
                List<string> before = SwPointState();
                Assert.Contains("open " + RsProbeRp + " slot 1", before);
                Assert.True(SwOffered(RsProbe));
                logLines.Clear();
                SwLoadAndCollect(save);
                Assert.Null(RsLink(RsProbeTree, RsProbe));
                Assert.Single(logLines, l => l.Contains("[INFO]") && l.Contains("lost switch link left rec=" + RsProbe)
                    && l.Contains("reason=re-fly-offer-stays-open"));
                Assert.Equal(before, SwPointState());
                Assert.True(SwOffered(RsProbe));
            }, Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture));
        }

        /// <summary>A 1.0.5 save in which the probe was put back by a rewind (new pid), flown on and
        /// landed, and then flown again from its stale offer as "fork", which crashed. The supersede
        /// rows are the ones 1.0.5 wrote: its merge set did not reach the later flight.</summary>
        private ConfigNode Sw105ProbeReFlown(int version, bool merged)
        {
            Recording p = Stored(RsProbeTree).Recordings[RsProbe];
            p.VesselSpawned = true;
            p.SpawnedVesselPersistentId = 987654u;
            Assert.Equal(RsProbe, RsFly(987654u, SwRespawnGuid, p.EndUT + 5000, 600, TerminalState.Landed, "probe-on"));
            RecordingTree t = Stored(RsProbeTree);
            p = t.Recordings[RsProbe];
            SwSet(t, RsProbe, null);
            RewindPoint rp = rsScenario.RewindPoints.Single(x => x.RewindPointId == RsProbeRp);
            var marker = new ReFlySessionMarker { SessionId = "s1", TreeId = RsProbeTree, OriginChildRecordingId = RsProbe,
                SupersedeTargetId = RsProbe, ActiveReFlyRecordingId = "fork", RewindPointId = RsProbeRp,
                InvokedUT = rp.UT, RewindPointUT = rp.UT, InvokedRealTime = "2026-12-17T00:00:00Z" };
            List<string> replaced = EffectiveState.BuildSubtreeClosureUncached(marker, RsProbe).ToList();
            Assert.Contains(RsProbe, replaced);
            Assert.DoesNotContain("probe-on", replaced);
            Recording fork = Build("fork", rp.UT, Lko(300));
            fork.TreeId = t.Id;
            fork.VesselPersistentId = p.VesselPersistentId;
            fork.RecordedVesselGuid = p.RecordedVesselGuid;
            fork.VesselName = p.VesselName;
            fork.ParentBranchPointId = p.ParentBranchPointId;
            fork.TerminalStateValue = TerminalState.Destroyed;
            fork.MergeState = merged ? MergeState.CommittedProvisional : MergeState.NotCommitted;
            fork.SplitRuleVersion = 4;
            fork.VesselSnapshot = p.VesselSnapshot;
            fork.GhostVisualSnapshot = p.GhostVisualSnapshot;
            if (!merged) { fork.CreatingSessionId = "s1"; fork.ProvisionalForRpId = RsProbeRp; fork.SupersedeTargetId = RsProbe; }
            fork.MarkFilesDirty();
            t.BranchPoints.Single(b => b.Id == p.ParentBranchPointId).ChildRecordingIds.Add("fork");
            t.AddOrReplaceRecording(fork);
            if (merged)
                foreach (string id in replaced)
                    rsScenario.RecordingSupersedes.Add(new RecordingSupersedeRelation {
                        RelationId = "r-" + id, OldRecordingId = id, NewRecordingId = "fork", UT = rp.UT });
            else rsScenario.ActiveReFlySessionMarker = marker;
            p.SplitRuleVersion = version;
            EffectiveState.ResetCachesForTesting();
            return RsSave();
        }

        // The Re-Fly that replaced the probe crashed, so its point must stay for another try. Version
        // 3 is the control: the repair does not reach that row.
        // catches: the repair linking a replaced recording, which leads the slot past the Re-Fly to the
        // landed flight, closes it and deletes the point with its file.
        [Theory]
        [InlineData(4)]
        [InlineData(3)]
        public void SwitchLinkLoad_RowReplacedByAReFly_KeepsItsPointAndFile(int version)
        {
            SwRunWithPointFiles(() =>
            {
                ConfigNode save = Sw105ProbeReFlown(version, merged: true);
                List<string> before = SwPointState();
                Assert.Contains("open " + RsProbeRp + " slot 1", before);
                logLines.Clear();
                SwLoadAndCollect(save);
                output.WriteLine(string.Join("\n", SwPointState()));
                Assert.Equal(before, SwPointState());
                Assert.Null(RsLink(RsProbeTree, RsProbe));
                Assert.Equal(version == 4 ? 1 : 0, logLines.Count(l => l.Contains("[INFO]")
                    && l.Contains("lost switch link left rec=" + RsProbe) && l.Contains("reason=replaced-by-a-re-fly")));
                Assert.DoesNotContain(logLines, l => l.Contains("lost switch link restored"));
            }, Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture));
        }

        // The same save made while that Re-Fly is still flying: the marker skips the whole load, so
        // the Re-Fly's merge reads the tree as 1.0.5 left it. After the merge the row is replaced
        // and the next load leaves it too.
        // catches: the repair taking the point of a Re-Fly in progress, or of one that crashed after it.
        [Fact]
        public void SwitchLinkLoad_DuringAReFly_NothingRepaired_KeepsItsPointAndFile()
        {
            SwRunWithPointFiles(() =>
            {
                ConfigNode save = Sw105ProbeReFlown(4, merged: false);
                logLines.Clear();
                SwLoadAndCollect(save);
                Assert.Equal("s1", rsScenario.ActiveReFlySessionMarker?.SessionId);
                Assert.Null(RsLink(RsProbeTree, RsProbe));
                // A whole-load skip writes one line per tree, naming its rows.
                string skipLine = Assert.Single(logLines, l => l.Contains("lost switch links left tree=" + RsProbeTree));
                Assert.Contains("[INFO][SplitParentLinks]", skipLine);
                Assert.Contains("reason=re-fly-session", skipLine);
                Assert.Contains(RsProbe, skipLine);
                Assert.DoesNotContain(logLines, l => l.Contains("lost switch link left rec="));
                Assert.Contains("point " + RsProbeRp, SwPointState());
                Assert.Contains("file " + RsProbeRp + ".sfs.gz", SwPointState());

                List<string> replaced = EffectiveState.BuildSubtreeClosureUncached(rsScenario.ActiveReFlySessionMarker, RsProbe).ToList();
                foreach (string id in replaced)
                    rsScenario.RecordingSupersedes.Add(new RecordingSupersedeRelation {
                        RelationId = "r-" + id, OldRecordingId = id, NewRecordingId = "fork", UT = 1 });
                rsScenario.ActiveReFlySessionMarker = null;
                Stored(RsProbeTree).Recordings["fork"].MergeState = MergeState.CommittedProvisional;
                logLines.Clear();
                SwLoadAndCollect(RsSave());
                Assert.Null(RsLink(RsProbeTree, RsProbe));
                Assert.Single(logLines, l => l.Contains("lost switch link left rec=" + RsProbe) && l.Contains("reason=replaced-by-a-re-fly"));
                Assert.Contains("open " + RsProbeRp + " slot 1", SwPointState());
                Assert.Contains("file " + RsProbeRp + ".sfs.gz", SwPointState());
            }, Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture));
        }

        // A merge interrupted by a crash finishes on the next load; until then nothing is repaired.
        // catches: a link written under a half-done merge, which recomputes what it replaces through it.
        [Fact]
        public void SwitchLinkLoad_MergeJournal_NothingRepaired()
        {
            RsRun(() =>
            {
                RsFlyProbe("probe-on");
                SwProbeOnSnapshots();
                ConfigNode save = Sw105Shape(RsSave(), RsProbe, null);
                rsScenario.ActiveMergeJournal = new MergeJournal { JournalId = "j1", SessionId = "s1", TreeId = RsShipTree };
                logLines.Clear();
                RsLoad(save);
                Assert.Null(RsLink(RsProbeTree, RsProbe));
                string skipLine = Assert.Single(logLines, l => l.Contains("lost switch links left tree=" + RsProbeTree));
                Assert.Contains("[INFO][SplitParentLinks]", skipLine);
                Assert.Contains("rows=1 reason=merge-journal recs=" + RsProbe, skipLine);
                Assert.DoesNotContain(logLines, l => l.Contains("lost switch link left rec="));
                Assert.Single(logLines, l => l.Contains("LoadRecordingTrees: lost switch links: restored=0 left=1 (merge-journal=1)"));
                Assert.DoesNotContain(logLines, l => l.Contains("lost switch link restored") || l.Contains("save backed up"));
                Assert.False(File.Exists(Path.Combine(rsDir, SwBackup)));

                rsScenario.ActiveMergeJournal = null;
                logLines.Clear();
                RsLoad(save);
                Assert.Equal("bp-probe-on", RsLink(RsProbeTree, RsProbe));
            });
        }

        // ------------------------------------------------------------------ the backup

        // The save folder is copied once, before the first link is written; a load that repairs
        // nothing copies nothing, and an existing backup is never overwritten.
        // catches: no backup, a backup after the write, a second backup over the first, a backup of
        // a backup.
        [Fact]
        public void SwitchLinkLoad_SaveBackedUpOnce_BeforeTheFirstLink()
        {
            RsRun(() =>
            {
                string persistent = Path.Combine(rsDir, "persistent.sfs");
                string quicksave = Path.Combine(rsDir, "quicksave.sfs");
                File.WriteAllText(persistent, "A");
                File.WriteAllText(quicksave, "B");
                // Parsek's own temp saves (the cold-load sweep deletes them) get no backup.
                foreach (string temp in new[] { "parsek_rw_abc.sfs", "Parsek_Rewind_x.sfs", "Parsek_TempRP_y.sfs" })
                    File.WriteAllText(Path.Combine(rsDir, temp), "T");
                RsFlyProbe("probe-on");
                SwProbeOnSnapshots();
                ConfigNode save = Sw105Shape(RsSave(), RsProbe, null);
                logLines.Clear();
                RsLoad(save);
                Assert.Equal("A", File.ReadAllText(Path.Combine(rsDir, SwBackup)));
                Assert.Equal("B", File.ReadAllText(Path.Combine(SwBackupDir(rsDir), "quicksave.sfs")));
                int backedUp = logLines.FindIndex(l => l.Contains("save backed up before the lost switch link repair: 'persistent.sfs'"));
                int restored = logLines.FindIndex(l => l.Contains("lost switch link restored rec=" + RsProbe));
                Assert.True(backedUp >= 0 && restored > backedUp, "backup " + backedUp + ", restored " + restored);
                Assert.Contains(logLines, l => l.Contains("written=2 alreadyThere=0 parsekTempSavesLeft=3"));
                Assert.Equal(2, Directory.GetFiles(SwBackupDir(rsDir), "*.sfs").Length);
                // Nothing beside the saves: stock's Load list shows only the top-level saves.
                Assert.Empty(Directory.GetFiles(rsDir, "*" + LostSwitchLinkRepair.BackupSuffix + "*"));

                // The next load finds the link and copies nothing.
                File.WriteAllText(persistent, "C");
                logLines.Clear();
                RsLoad(RsSave());
                Assert.Empty(SwLostLines());
                Assert.DoesNotContain(logLines, l => l.Contains("save backed up"));
                Assert.Equal("A", File.ReadAllText(Path.Combine(rsDir, SwBackup)));

                // The old save loaded again repairs again and keeps the first backup.
                logLines.Clear();
                RsLoad(save);
                Assert.Equal("bp-probe-on", RsLink(RsProbeTree, RsProbe));
                Assert.Equal("A", File.ReadAllText(Path.Combine(rsDir, SwBackup)));
                Assert.Contains(logLines, l => l.Contains("written=0 alreadyThere=2"));
                Assert.Equal(2, Directory.GetFiles(SwBackupDir(rsDir), "*.sfs").Length);
                // Nothing beside the saves: stock's Load list shows only the top-level saves.
                Assert.Empty(Directory.GetFiles(rsDir, "*" + LostSwitchLinkRepair.BackupSuffix + "*"));
            });
        }

        [Fact]
        public void SwitchLinkLoad_NothingRepaired_NoBackup()
        {
            RsRun(() =>
            {
                File.WriteAllText(Path.Combine(rsDir, "persistent.sfs"), "A");
                RsFlyShip(5000, "ship-on1");
                ConfigNode save = Sw105Shape(RsSave(), RsShip, RsShipStaging);
                logLines.Clear();
                RsLoad(save);
                Assert.Single(logLines, l => l.Contains("lost switch link left rec=" + RsShip) && l.Contains("reason=crew-aboard"));
                Assert.False(File.Exists(Path.Combine(rsDir, SwBackup)));
            });
        }

        [Fact]
        public void BackUpSaveFolder_NoFolder_FalseOneWarn()
        {
            logLines.Clear();
            Assert.False(LostSwitchLinkRepair.BackUpSaveFolder(null, "test"));
            Assert.False(LostSwitchLinkRepair.BackUpSaveFolder(
                Path.Combine(Path.GetTempPath(), "parsek-no-such-" + Guid.NewGuid().ToString("N")), "test"));
            Assert.Equal(2, logLines.Count(l => l.Contains("[WARN][SplitParentLinks]") && l.Contains("no save folder")));
        }

        [Fact]
        public void BackUpSaveFolder_CopiesEveryTopLevelSave_NeverABackup_NeverOverwrites()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-backup-" + Guid.NewGuid().ToString("N"));
            try
            {
                string backups = SwBackupDir(dir);
                Directory.CreateDirectory(Path.Combine(dir, "Backup"));
                Directory.CreateDirectory(backups);
                File.WriteAllText(Path.Combine(dir, "persistent.sfs"), "P");
                File.WriteAllText(Path.Combine(dir, "named.sfs"), "N");
                File.WriteAllText(Path.Combine(backups, "named.sfs"), "old");
                File.WriteAllText(Path.Combine(dir, "left" + LostSwitchLinkRepair.BackupSuffix + ".sfs"), "L");
                File.WriteAllText(Path.Combine(dir, "Backup", "persistent (2026).sfs"), "X");
                File.WriteAllText(Path.Combine(dir, "Parsek_TempRP_z.sfs"), "T");
                Assert.True(LostSwitchLinkRepair.BackUpSaveFolder(dir, "test", ParsekScenario.IsStaleParsekTempSaveFileName));
                Assert.Equal("P", File.ReadAllText(Path.Combine(backups, "persistent.sfs")));
                Assert.Equal("old", File.ReadAllText(Path.Combine(backups, "named.sfs")));
                Assert.Equal(new[] { "named.sfs", "persistent.sfs" },
                    Directory.GetFiles(backups).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray());
                Assert.Equal(new[] { "Parsek_TempRP_z.sfs", "left.pre-switch-link-repair.sfs", "named.sfs", "persistent.sfs" },
                    Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray());
                Assert.Single(Directory.GetFiles(Path.Combine(dir, "Backup")));
                Assert.Contains(logLines, l => l.Contains("written=1 alreadyThere=1 parsekTempSavesLeft=1"));
                Assert.Contains(logLines, l => l.Contains("'persistent.sfs' -> 'Parsek/Backups/pre-switch-link-repair/persistent.sfs'"));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // ------------------------------------------------------------------ moving old backups

        private string SwTempSaveDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-swmove-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static string[] SwNames(string dir) => Directory.Exists(dir)
            ? Directory.GetFiles(dir).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal).ToArray()
            : new string[0];

        [Theory]
        [InlineData("persistent.pre-switch-link-repair.sfs", "persistent", ".sfs")]
        [InlineData("40.pre-switch-link-repair.loadmeta", "40", ".loadmeta")]
        [InlineData("Duna 4.PRE-SWITCH-LINK-REPAIR.SFS", "Duna 4", ".SFS")]
        [InlineData("persistent.sfs", null, null)]
        [InlineData("persistent.loadmeta", null, null)]
        [InlineData(".pre-switch-link-repair.sfs", null, null)]
        [InlineData("x.pre-switch-link-repair.sfs.tmp", null, null)]
        [InlineData("x.pre-switch-link-repair.txt", null, null)]
        [InlineData(null, null, null)]
        public void TryParseOldBackupFileName_OnlyTheOldBackupNames(string fileName, string expectedName, string expectedExt)
        {
            bool ok = LostSwitchLinkRepair.TryParseOldBackupFileName(fileName, out string name, out string ext);
            Assert.Equal(expectedName != null, ok);
            Assert.Equal(expectedName, name);
            Assert.Equal(expectedExt, ext);
        }

        [Fact]
        public void FreeBackupName_FirstFreeNameForTheWholePair()
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "40.sfs", "40 (2).loadmeta" };
            var both = new[] { ".sfs", ".loadmeta" };
            Assert.Equal("40 (3)", LostSwitchLinkRepair.FreeBackupName("40", both, taken.Contains));
            Assert.Equal("40 (2)", LostSwitchLinkRepair.FreeBackupName("40", new[] { ".sfs" }, taken.Contains));
            Assert.Equal("41", LostSwitchLinkRepair.FreeBackupName("41", both, taken.Contains));
            Assert.Null(LostSwitchLinkRepair.FreeBackupName("40", both, n => true, maxTries: 5));
        }

        // The Steam case: backups and the .loadmeta stock wrote for them sit beside the saves; one
        // cold load moves them into the backup folder (created), under the save's own name, and
        // leaves every real save where it was.
        // catches: a backup left in the Load list, a real save moved, the pair split, a second
        // move on the next load.
        [Fact]
        public void MoveOldBackups_MovesEveryBackupAndItsLoadmeta_Once()
        {
            string dir = SwTempSaveDir();
            try
            {
                foreach (string n in new[] { "persistent", "40", "quicksave" })
                {
                    File.WriteAllText(Path.Combine(dir, n + ".sfs"), "save " + n);
                    File.WriteAllText(Path.Combine(dir, n + ".loadmeta"), "meta " + n);
                }
                File.WriteAllText(Path.Combine(dir, "persistent" + LostSwitchLinkRepair.BackupSuffix + ".sfs"), "bp");
                File.WriteAllText(Path.Combine(dir, "persistent" + LostSwitchLinkRepair.BackupSuffix + ".loadmeta"), "bpm");
                File.WriteAllText(Path.Combine(dir, "40" + LostSwitchLinkRepair.BackupSuffix + ".sfs"), "b40");
                File.WriteAllText(Path.Combine(dir, "40" + LostSwitchLinkRepair.BackupSuffix + ".loadmeta"), "b40m");
                File.WriteAllText(Path.Combine(dir, "quicksave" + LostSwitchLinkRepair.BackupSuffix + ".sfs"), "bq");
                logLines.Clear();

                Assert.Equal(5, LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(dir));

                string backups = SwBackupDir(dir);
                Assert.Equal(new[] { "40.loadmeta", "40.sfs", "persistent.loadmeta", "persistent.sfs", "quicksave.sfs" },
                    SwNames(backups));
                Assert.Equal("b40", File.ReadAllText(Path.Combine(backups, "40.sfs")));
                Assert.Equal("bpm", File.ReadAllText(Path.Combine(backups, "persistent.loadmeta")));
                Assert.Equal(new[] { "40.loadmeta", "40.sfs", "persistent.loadmeta", "persistent.sfs", "quicksave.loadmeta", "quicksave.sfs" },
                    SwNames(dir));
                Assert.Equal("save persistent", File.ReadAllText(Path.Combine(dir, "persistent.sfs")));
                Assert.Single(logLines, l => l.Contains("[INFO][SplitParentLinks]")
                    && l.Contains("Old switch link repair backups moved out of the Load list")
                    && l.Contains("saves=3 files=5 renamedOnClash=0 failed=0"));

                // Already moved: the next load finds nothing and moves nothing.
                logLines.Clear();
                Assert.Equal(0, LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(dir));
                Assert.Equal(5, SwNames(backups).Length);
                Assert.Single(logLines, l => l.Contains("Old switch link repair backups: none beside the saves"));
                Assert.DoesNotContain(logLines, l => l.Contains("moved out of the Load list"));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // A name already taken in the backup folder (a newer backup of the same save) keeps both:
        // the moved pair takes "<name> (2)" together, nothing is overwritten.
        // catches: an overwrite, a lost file, the .sfs and its .loadmeta under different names.
        [Fact]
        public void MoveOldBackups_NameClash_KeepsBoth_PairTogether()
        {
            string dir = SwTempSaveDir();
            try
            {
                string backups = SwBackupDir(dir);
                Directory.CreateDirectory(backups);
                File.WriteAllText(Path.Combine(backups, "persistent.sfs"), "new");
                File.WriteAllText(Path.Combine(backups, "persistent (2).loadmeta"), "stray");
                File.WriteAllText(Path.Combine(dir, "persistent" + LostSwitchLinkRepair.BackupSuffix + ".sfs"), "old");
                File.WriteAllText(Path.Combine(dir, "persistent" + LostSwitchLinkRepair.BackupSuffix + ".loadmeta"), "oldm");
                logLines.Clear();

                Assert.Equal(2, LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(dir));

                Assert.Equal(new[] { "persistent (2).loadmeta", "persistent (3).loadmeta", "persistent (3).sfs", "persistent.sfs" },
                    SwNames(backups));
                Assert.Equal("new", File.ReadAllText(Path.Combine(backups, "persistent.sfs")));
                Assert.Equal("stray", File.ReadAllText(Path.Combine(backups, "persistent (2).loadmeta")));
                Assert.Equal("old", File.ReadAllText(Path.Combine(backups, "persistent (3).sfs")));
                Assert.Equal("oldm", File.ReadAllText(Path.Combine(backups, "persistent (3).loadmeta")));
                Assert.Empty(SwNames(dir));
                Assert.Single(logLines, l => l.Contains("saves=1 files=2 renamedOnClash=1 failed=0"));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // No save folder, or a folder with no old backup: nothing moved, no backup folder created.
        // catches: a throw on a missing folder, an empty Parsek/Backups folder made for nothing.
        [Fact]
        public void MoveOldBackups_MissingFolderOrNothingThere_MovesNothing()
        {
            logLines.Clear();
            Assert.Equal(0, LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(null));
            Assert.Equal(0, LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(
                Path.Combine(Path.GetTempPath(), "parsek-no-such-" + Guid.NewGuid().ToString("N"))));
            Assert.Equal(2, logLines.Count(l => l.Contains("Old switch link repair backups: no save folder")));
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));

            string dir = SwTempSaveDir();
            try
            {
                File.WriteAllText(Path.Combine(dir, "persistent.sfs"), "P");
                Assert.Equal(0, LostSwitchLinkRepair.MoveOldBackupsIntoBackupFolder(dir));
                Assert.False(Directory.Exists(Path.Combine(dir, "Parsek")));
                Assert.Equal(new[] { "persistent.sfs" }, SwNames(dir));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // ------------------------------------------------------------------ the limits

        /// <summary>Row "ship" (UT 0 to 1000, version 4, link <paramref name="link"/>, no crew) with a
        /// decouple "bp-own" at UT 400 and the flight "ship-on" from UT 1500 under the switch "bp-on".</summary>
        private static RecordingTree Sw105Tree1(string link)
        {
            Recording ship = SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000, 1u);
            ship.SplitRuleVersion = 4;
            ship.ChildBranchPointId = link;
            Recording on = SwRow("ship-on", SwTransportPid, SwTransportGuid, 1500, 500, 1u);
            on.SplitRuleVersion = 4;
            on.ParentBranchPointId = "bp-on";
            RecordingTree t = SwTree("tsw", "ship", ship, on);
            t.BranchPoints.Add(new BranchPoint { Id = "bp-own", UT = 400, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string>() });
            t.BranchPoints.Add(new BranchPoint { Id = "bp-on", UT = 1500, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "ship-on" } });
            return t;
        }

        private static void SwCrew(Recording r, string kerbal)
        {
            r.VesselSnapshot.GetNodes("PART")[0].AddValue("crew", kerbal);
            r.GhostVisualSnapshot.GetNodes("PART")[0].AddValue("crew", kerbal);
        }

        /// <summary>Runs the repair over <paramref name="t"/> and checks the link, the one line per
        /// row and that a second run writes nothing.</summary>
        private void Sw105Expect(RecordingTree t, int restored, string link, string leftReason,
            LostSwitchLinkRepairContext ctx = null)
        {
            logLines.Clear();
            Assert.Equal(restored, SwRepair(t, ctx).Restored);
            Assert.Equal(link, t.Recordings["ship"].ChildBranchPointId);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
            string[] left = logLines.Where(l => l.Contains("lost switch link left")).ToArray();
            if (leftReason == null) Assert.Empty(left);
            else Assert.Contains("reason=" + leftReason, Assert.Single(left));
            Assert.Equal(restored, logLines.Count(l => l.Contains("[INFO]") && l.Contains("lost switch link restored")));
            Assert.Equal(0, SwRepair(t, ctx).Restored);
        }

        [Fact]
        public void SwitchLinkLoad_EmptyLink_IsSet() => Sw105Expect(Sw105Tree1(null), 1, "bp-on", null);

        // The staging types whose parent goes on recording past them.
        [Theory]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Breakup)]
        [InlineData(BranchPointType.Launch)]
        public void SwitchLinkLoad_LinkToAStagingInsideTheRow_IsReplaced(BranchPointType type)
        {
            RecordingTree t = Sw105Tree1("bp-own");
            t.BranchPoints[0].Type = type;
            Sw105Expect(t, 1, "bp-on", null);
        }

        // catches: the stale case reaching a link that says where the row ended, or one the tree
        // cannot explain.
        [Theory]
        [InlineData("dock-inside")]
        [InlineData("at-the-end")]
        [InlineData("not-in-tree")]
        [InlineData("another-rows")]
        public void SwitchLinkLoad_AnyOtherLink_Stays_OneLine(string shape)
        {
            RecordingTree t = Sw105Tree1(shape == "not-in-tree" ? "bp-gone" : "bp-own");
            if (shape == "dock-inside") t.BranchPoints[0].Type = BranchPointType.Dock;
            if (shape == "at-the-end") t.BranchPoints[0].UT = 1000;
            if (shape == "another-rows") t.BranchPoints[0].ParentRecordingIds = new List<string> { "ship-on" };
            Sw105Expect(t, 0, shape == "not-in-tree" ? "bp-gone" : "bp-own", "link-names-another-ending");
        }

        // catches: the rule reaching a row 1.0.5 did not write that way, or a branch point that is
        // not a later flight from the row's end. Nothing is wrong in these trees, so no line either.
        [Theory]
        [InlineData("version-3")]
        [InlineData("later-chain-piece")]
        [InlineData("child-missing")]
        [InlineData("before-the-end")]
        [InlineData("dock")]
        [InlineData("ground-part")]
        [InlineData("inventory")]
        [InlineData("linked")]
        public void SwitchLinkLoad_OutsideTheRule_NothingAndNoLine(string shape)
        {
            foreach (string link in new[] { null, "bp-own" })
            {
                RecordingTree t = Sw105Tree1(shape == "linked" ? "bp-on" : link);
                Recording ship = t.Recordings["ship"];
                BranchPoint on = t.BranchPoints[1];
                switch (shape)
                {
                    case "version-3": ship.SplitRuleVersion = 3; break;
                    case "later-chain-piece":
                        ship.ChainId = "c";
                        ship.ChainIndex = 0;
                        Recording tail = SwRow("tail", SwTransportPid, SwTransportGuid, 1000, 200);
                        tail.ChainId = "c";
                        tail.ChainIndex = 1;
                        t.AddOrReplaceRecording(tail);
                        break;
                    case "child-missing": on.ChildRecordingIds = new List<string> { "gone" }; break;
                    case "before-the-end": on.UT = 900; break;
                    case "dock": on.Type = BranchPointType.Dock; break;
                    case "ground-part": on.Type = BranchPointType.GroundPartPlaced; break;
                    case "inventory": on.Type = BranchPointType.InventoryTransfer; break;
                }
                Sw105Expect(t, 0, shape == "linked" ? "bp-on" : link, null);
            }
        }

        // The crew rule on stored data (owner Q2 = C): a kerbal aboard the row or the later flight,
        // or no snapshot to tell, leaves the row.
        [Theory]
        [InlineData("row-snapshot", LostSwitchLinkRepair.ReasonCrewAboard)]
        [InlineData("later-snapshot", LostSwitchLinkRepair.ReasonCrewAboard)]
        [InlineData("row-eva", LostSwitchLinkRepair.ReasonCrewAboard)]
        [InlineData("later-end-crew", LostSwitchLinkRepair.ReasonCrewAboard)]
        [InlineData("row-end-state", LostSwitchLinkRepair.ReasonCrewAboard)]
        [InlineData("row-no-snapshot", LostSwitchLinkRepair.ReasonCrewUnknown)]
        [InlineData("later-no-snapshot", LostSwitchLinkRepair.ReasonCrewUnknown)]
        public void SwitchLinkLoad_Crew_LeavesTheRow(string shape, string reason)
        {
            RecordingTree t = Sw105Tree1(null);
            Recording ship = t.Recordings["ship"], on = t.Recordings["ship-on"];
            switch (shape)
            {
                case "row-snapshot": SwCrew(ship, "Jebediah Kerman"); break;
                case "later-snapshot": SwCrew(on, "Jebediah Kerman"); break;
                case "row-eva": ship.EvaCrewName = "Jebediah Kerman"; break;
                case "later-end-crew": on.EndCrew = new Dictionary<string, int> { { "Pilot", 1 } }; break;
                case "row-end-state":
                    ship.CrewEndStates = new Dictionary<string, KerbalEndState> { { "Jebediah Kerman", KerbalEndState.Dead } };
                    break;
                case "row-no-snapshot": ship.VesselSnapshot = null; ship.GhostVisualSnapshot = null; break;
                case "later-no-snapshot": on.VesselSnapshot = null; on.GhostVisualSnapshot = null; break;
            }
            Sw105Expect(t, 0, null, reason);
        }

        // A kerbal who died aboard the row stays dead: the link is not written on the first load
        // nor on the next, so the kerbal walk never hands him to the later flight's row.
        // catches: a crew decision remembered from one load instead of re-read from the save.
        [Fact]
        public void SwitchLinkLoad_CrewedRow_PermanentDeathStaysPermanent_AcrossTwoLoads()
        {
            const string jeb = "Jebediah Kerman";
            var handoffs = new Dictionary<string, KerbalsModule.SplitHandoff>
            {
                { KerbalsModule.SplitHandoffKey("tsw", "bp-on", jeb),
                    new KerbalsModule.SplitHandoff { ChildRecordingId = "ship-on", ChildStartUT = 1500 } },
            };
            // Control: with the link, the row's hold of Jeb would end at the switch.
            Assert.Equal(1000, KerbalsModule.ResolveSplitHandoffUT(handoffs, "tsw", "bp-on", 1000, jeb, out _));
            for (int load = 0; load < 2; load++)
            {
                RecordingTree t = Sw105Tree1(null);
                Recording ship = t.Recordings["ship"];
                SwCrew(ship, jeb);
                SwCrew(t.Recordings["ship-on"], jeb);
                ship.CrewEndStates = new Dictionary<string, KerbalEndState> { { jeb, KerbalEndState.Dead } };
                Sw105Expect(t, 0, null, LostSwitchLinkRepair.ReasonCrewAboard);
                Assert.True(double.IsPositiveInfinity(KerbalsModule.ResolveSplitHandoffUT(
                    handoffs, "tsw", ship.ChildBranchPointId, 1000, jeb, out string child)));
                Assert.Null(child);
            }
        }

        // The Re-Fly offer gate over the tree: the row's offer is open while it is CommittedProvisional.
        [Theory]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Landed, 1, null)]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Recovered, 1, null)]
        [InlineData(MergeState.CommittedProvisional, MergeState.CommittedProvisional, TerminalState.Destroyed, 1, null)]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Destroyed, 0, LostSwitchLinkRepair.ReasonOfferStaysOpen)]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Orbiting, 0, LostSwitchLinkRepair.ReasonOfferStaysOpen)]
        [InlineData(MergeState.Immutable, MergeState.CommittedProvisional, TerminalState.Destroyed, 0, LostSwitchLinkRepair.ReasonWouldOpenOffer)]
        [InlineData(MergeState.Immutable, MergeState.Immutable, TerminalState.Destroyed, 1, null)]
        public void SwitchLinkLoad_ReFlyOffer_OpensNothing_ClosesOnlyTheStaleOne(MergeState row, MergeState later,
            TerminalState end, int restored, string reason)
        {
            RecordingTree t = Sw105Tree1(null);
            t.Recordings["ship"].MergeState = row;
            t.Recordings["ship-on"].MergeState = later;
            t.Recordings["ship-on"].TerminalStateValue = end;
            Sw105Expect(t, restored, restored == 1 ? "bp-on" : null, reason);
        }

        [Fact]
        public void SwitchLinkLoad_StashedSlotInTheTree_OfferStaysOpen()
        {
            RecordingTree t = Sw105Tree1(null);
            t.Recordings["ship"].MergeState = MergeState.CommittedProvisional;
            t.Recordings["ship-on"].TerminalStateValue = TerminalState.Landed;
            Sw105Expect(t, 0, null, LostSwitchLinkRepair.ReasonOfferStaysOpen,
                new LostSwitchLinkRepairContext { Source = "test", StashedSlotOriginIds = new[] { "ship" } });
        }

        [Fact]
        public void SwitchLinkLoad_LaterFlightReplaced_IsLeft()
        {
            var rows = new List<RecordingSupersedeRelation> {
                new RecordingSupersedeRelation { RelationId = "r1", OldRecordingId = "ship-on", NewRecordingId = "fork", UT = 1600 } };
            Sw105Expect(Sw105Tree1(null), 0, null, LostSwitchLinkRepair.ReasonLaterFlightReplaced,
                new LostSwitchLinkRepairContext { Source = "test", Supersedes = rows });
            rows[0].OldRecordingId = "ship";
            Sw105Expect(Sw105Tree1(null), 0, null, LostSwitchLinkRepair.ReasonReplaced,
                new LostSwitchLinkRepairContext { Source = "test", Supersedes = rows });
        }

        // An active or pending copy takes the committed copy's answer, so the two never disagree.
        [Theory]
        [InlineData("bp-on", 1, null)]
        [InlineData(null, 0, LostSwitchLinkRepair.ReasonCommittedCopyKeepsIt)]
        public void SwitchLinkLoad_ActiveOrPendingCopy_MirrorsTheCommittedCopy(string committedLink, int restored, string reason)
        {
            RecordingTree committed = Sw105Tree1(committedLink);
            RecordingTree copy = Sw105Tree1(null);
            // The copy's own data would be repaired; the committed copy decides.
            Sw105Expect(copy, restored, restored == 1 ? "bp-on" : null, reason,
                new LostSwitchLinkRepairContext { Source = "test", CommittedCopy = committed });
        }

        // The production entry: the whole-load skips read the live scenario.
        // catches: a repair on the load that starts a Re-Fly (its real supersede rows come after the
        // trees), under a Re-Fly marker or under a merge journal.
        [Theory]
        [InlineData("re-fly-starting")]
        [InlineData("re-fly-session")]
        [InlineData("merge-journal")]
        public void SwitchLinkLoad_WholeLoadSkips_NothingRepaired_ThenTheNextLoadRepairs(string skip)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RewindPoints = new List<RewindPoint>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            string dir = Path.Combine(Path.GetTempPath(), "parsek-skip-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            RecordingPaths.SaveRootOverrideForTesting = dir;
            try
            {
                if (skip == "re-fly-starting") RewindInvokeContext.Pending = true;
                if (skip == "re-fly-session") scenario.ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "s1", TreeId = "other" };
                if (skip == "merge-journal") scenario.ActiveMergeJournal = new MergeJournal { JournalId = "j1", TreeId = "other" };
                RecordingTree t = Sw105Tree1(null);
                logLines.Clear();
                LostSwitchLinkTally skippedTally = ParsekScenario.RestoreLostSwitchLinksOnLoad(t, "test", isCopy: false);
                Assert.Equal(0, skippedTally.Restored);
                Assert.Equal(1, skippedTally.Reasons[skip]);
                Assert.Null(t.Recordings["ship"].ChildBranchPointId);
                string line = Assert.Single(SwLostLines());
                Assert.Contains("[INFO][SplitParentLinks] test: lost switch links left tree=tsw rows=1 reason=" + skip + " recs=ship", line);

                RewindInvokeContext.Clear();
                scenario.ActiveReFlySessionMarker = null;
                scenario.ActiveMergeJournal = null;
                Assert.Equal(1, ParsekScenario.RestoreLostSwitchLinksOnLoad(t, "test", isCopy: false).Restored);
                Assert.Equal("bp-on", t.Recordings["ship"].ChildBranchPointId);
            }
            finally
            {
                RewindInvokeContext.Clear();
                ParsekScenario.ResetInstanceForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        // A save that cannot be backed up is not repaired.
        // catches: a link written with no copy of the save from before it.
        [Fact]
        public void SwitchLinkLoad_BackupFails_NothingWritten_OneWarn()
        {
            RecordingTree t = Sw105Tree1(null);
            logLines.Clear();
            LostSwitchLinkTally tally = SwRepair(t, new LostSwitchLinkRepairContext { Source = "test", BackUpSave = () => false });
            Assert.Equal(0, tally.Restored);
            Assert.Equal(1, tally.Reasons[LostSwitchLinkRepair.ReasonBackupFailed]);
            Assert.Null(t.Recordings["ship"].ChildBranchPointId);
            Assert.Single(logLines, l => l.Contains("[WARN][SplitParentLinks]") && l.Contains("could not be backed up"));
        }

        [Fact]
        public void LoadSkipReason_FirstHeldWins()
        {
            Assert.Null(LostSwitchLinkRepair.LoadSkipReason(false, false, false));
            Assert.Equal("re-fly-starting", LostSwitchLinkRepair.LoadSkipReason(true, true, true));
            Assert.Equal("re-fly-session", LostSwitchLinkRepair.LoadSkipReason(false, true, true));
            Assert.Equal("merge-journal", LostSwitchLinkRepair.LoadSkipReason(false, false, true));
        }

        [Fact]
        public void CrewVerdict_Cases()
        {
            Assert.Equal(LostSwitchLinkRepair.ReasonCrewUnknown, LostSwitchLinkRepair.CrewVerdict(null));
            Recording r = SwRow("r", 1u, SwTransportGuid, 0, 10, 1u);
            Assert.Null(LostSwitchLinkRepair.CrewVerdict(r));
            r.StartCrew = new Dictionary<string, int> { { "Pilot", 0 } };
            Assert.Null(LostSwitchLinkRepair.CrewVerdict(r));
            r.StartCrew["Pilot"] = 1;
            Assert.Equal(LostSwitchLinkRepair.ReasonCrewAboard, LostSwitchLinkRepair.CrewVerdict(r));
            r.StartCrew = null;
            r.VesselSnapshot = null;
            Assert.Null(LostSwitchLinkRepair.CrewVerdict(r));
            r.GhostVisualSnapshot.GetNodes("PART")[0].AddValue("crew", "Bill Kerman");
            Assert.Equal(LostSwitchLinkRepair.ReasonCrewAboard, LostSwitchLinkRepair.CrewVerdict(r));
            r.GhostVisualSnapshot = null;
            Assert.Equal(LostSwitchLinkRepair.ReasonCrewUnknown, LostSwitchLinkRepair.CrewVerdict(r));
        }

        [Theory]
        // Neither open: nothing changes.
        [InlineData(MergeState.Immutable, MergeState.Immutable, TerminalState.Destroyed, false, false, null)]
        [InlineData(MergeState.NotCommitted, MergeState.Immutable, null, false, false, null)]
        // Would open an offer.
        [InlineData(MergeState.Immutable, MergeState.CommittedProvisional, TerminalState.Destroyed, false, false, "would-open-a-re-fly")]
        // Both open: the offer reads the later flight.
        [InlineData(MergeState.CommittedProvisional, MergeState.CommittedProvisional, TerminalState.Destroyed, false, false, null)]
        // The stale offer 1.0.6 closes.
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Landed, false, false, null)]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Splashed, false, false, null)]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Recovered, false, false, null)]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Docked, false, false, null)]
        // Every other ending keeps the offer on the row.
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Destroyed, false, false, "re-fly-offer-stays-open")]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Orbiting, false, false, "re-fly-offer-stays-open")]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, null, false, false, "re-fly-offer-stays-open")]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Landed, true, false, "re-fly-offer-stays-open")]
        [InlineData(MergeState.CommittedProvisional, MergeState.Immutable, TerminalState.Landed, false, true, "re-fly-offer-stays-open")]
        [InlineData(MergeState.CommittedProvisional, MergeState.NotCommitted, TerminalState.Landed, false, false, "re-fly-offer-stays-open")]
        public void OfferVerdict_Table(MergeState head, MergeState tip, TerminalState? end, bool predicted, bool stashed, string expected)
            => Assert.Equal(expected, LostSwitchLinkRepair.OfferVerdict(head, tip, end, predicted, stashed));

        // ------------------------------------------------------------------ the offer, read by the classifier

        private const string SwHidRp = "rp_hid";

        /// <summary>
        /// A separation at UT 100 ("bp-sep", rewind point <see cref="SwHidRp"/>, one slot: "ship")
        /// off "mother"; "ship" (UT 100 to 1000, version 4, CommittedProvisional, ended
        /// <paramref name="shipEnd"/>) flew past a debris staging "bp-own" at UT 400 and was flown on
        /// in "ship-on" (UT 1500 to 2000, <paramref name="laterState"/>, ended
        /// <paramref name="laterEnd"/>) under the switch "bp-on". <paramref name="stale"/>: the row's
        /// link names "bp-own" (1.0.5's STALE value), else none (EMPTY).
        /// </summary>
        private static RecordingTree SwHiddenOfferTree(bool stale, TerminalState shipEnd,
            MergeState laterState, TerminalState laterEnd)
        {
            Recording mother = SwRow("mother", 300u, SwDepotGuid, 0, 100, 3u);
            mother.ChildBranchPointId = "bp-sep";
            Recording ship = SwRow("ship", SwTransportPid, SwTransportGuid, 100, 900, 1u);
            ship.SplitRuleVersion = 4;
            ship.ParentBranchPointId = "bp-sep";
            ship.MergeState = MergeState.CommittedProvisional;
            ship.TerminalStateValue = shipEnd;
            ship.ChildBranchPointId = stale ? "bp-own" : null;
            Recording stage = SwRow("stage", 999u, SwProbeGuid, 400, 200, 9u);
            stage.IsDebris = true;
            stage.ParentBranchPointId = "bp-own";
            Recording on = SwRow("ship-on", SwTransportPid, SwTransportGuid, 1500, 500, 1u);
            on.SplitRuleVersion = 4;
            on.ParentBranchPointId = "bp-on";
            on.MergeState = laterState;
            on.TerminalStateValue = laterEnd;
            RecordingTree t = SwTree("thid", "mother", mother, ship, stage, on);
            foreach (Recording r in t.Recordings.Values) r.TreeId = t.Id;
            t.BranchPoints.Add(new BranchPoint { Id = "bp-sep", UT = 100, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "mother" }, ChildRecordingIds = new List<string> { "ship" } });
            t.BranchPoints.Add(new BranchPoint { Id = "bp-own", UT = 400, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "stage" } });
            t.BranchPoints.Add(new BranchPoint { Id = "bp-on", UT = 1500, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "ship-on" } });
            return t;
        }

        /// <summary>Installs <paramref name="t"/> as the one committed tree with its rewind point in a
        /// scenario, so <see cref="EffectiveState.IsUnfinishedFlight"/> reads it as the game does.</summary>
        private static ParsekScenario SwInstallHiddenOfferSave(RecordingTree t)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                RewindPoints = new List<RewindPoint>
                {
                    new RewindPoint { RewindPointId = SwHidRp, BranchPointId = "bp-sep", UT = 100, FocusSlotIndex = 0,
                        ChildSlots = new List<ChildSlot> { new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "ship" } } },
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            RecordingStore.AddCommittedTreeForTesting(t);
            foreach (Recording r in t.Recordings.Values) RecordingStore.AddRecordingWithTreeForTesting(r);
            EffectiveState.ResetCachesForTesting();
            return scenario;
        }

        /// <summary>The recordings the game lists under Unfinished Flights right now.</summary>
        private static SortedSet<string> SwOffersShown(RecordingTree t)
        {
            EffectiveState.ResetCachesForTesting();
            return new SortedSet<string>(t.Recordings.Values.Where(EffectiveState.IsUnfinishedFlight)
                .Select(r => r.RecordingId), StringComparer.Ordinal);
        }

        // The owner rule: an offer shown after the repair was shown before it; the only change an
        // offer may see is the stale one closing. Each case reads the game's own Unfinished Flights
        // answer before and after the repair, and the offer with the link set by hand (what the
        // repair would make of it).
        // catches: the repair opening an offer the classifier hides today (a CommittedProvisional row
        // whose stale link blocks it, `downstreamBp`, with a later flight that is itself open), and an
        // offer closing other than the stale one.
        [Theory]
        // STALE link: the row's offer is hidden today (the switch it was flown on at blocks it). The
        // later flight crashed and is open: the link would open an offer. Left.
        [InlineData(true, TerminalState.SubOrbital, MergeState.CommittedProvisional, TerminalState.Destroyed,
            "", "ship", 0, LostSwitchLinkRepair.ReasonWouldOpenOffer)]
        // STALE link, the later flight landed and is closed: no offer either way. Repaired.
        [InlineData(true, TerminalState.SubOrbital, MergeState.Immutable, TerminalState.Landed,
            "", "", 1, null)]
        // EMPTY link: the stale offer is shown today; the later flight landed, so it closes (1.0.6).
        [InlineData(false, TerminalState.SubOrbital, MergeState.Immutable, TerminalState.Landed,
            "ship", "", 1, null)]
        // EMPTY link, the later flight crashed and is open: the offer stays and reads the later flight.
        [InlineData(false, TerminalState.SubOrbital, MergeState.CommittedProvisional, TerminalState.Destroyed,
            "ship", "ship", 1, null)]
        public void SwitchLinkLoad_ReFlyOffer_ShownAfterIsShownBefore(bool stale, TerminalState shipEnd,
            MergeState laterState, TerminalState laterEnd, string shownBefore, string shownByHand, int restored,
            string reason)
        {
            RecordingTree t = SwHiddenOfferTree(stale, shipEnd, laterState, laterEnd);
            ParsekScenario scenario = SwInstallHiddenOfferSave(t);
            Recording ship = t.Recordings["ship"];
            string link = ship.ChildBranchPointId;
            SortedSet<string> before = SwOffersShown(t);
            Assert.Equal(shownBefore, string.Join(",", before));

            // What the link alone does to the game's offer.
            ship.ChildBranchPointId = "bp-on";
            Assert.Equal(shownByHand, string.Join(",", SwOffersShown(t)));
            ship.ChildBranchPointId = link;

            logLines.Clear();
            LostSwitchLinkTally tally = SwRepair(t, new LostSwitchLinkRepairContext
            {
                Source = "test", Supersedes = scenario.RecordingSupersedes, RewindPoints = scenario.RewindPoints,
            });
            Assert.Equal(restored, tally.Restored);
            Assert.Equal(restored == 1 ? "bp-on" : link, ship.ChildBranchPointId);
            if (reason == null) Assert.Empty(logLines.Where(l => l.Contains("lost switch link left")));
            else Assert.Contains("reason=" + reason, Assert.Single(logLines, l => l.Contains("lost switch link left rec=ship")));

            SortedSet<string> after = SwOffersShown(t);
            Assert.True(after.IsSubsetOf(before),
                "shown before [" + string.Join(",", before) + "] after [" + string.Join(",", after) + "]");
        }

        // The merge-state table alone (OfferVerdict) reads the hidden-offer row as open and would
        // repair it; the classifier comparison refuses it. Pins that the comparison is what holds.
        [Fact]
        public void SwitchLinkLoad_HiddenOffer_MergeStatesAloneWouldRepair_TheClassifierRefuses()
        {
            Assert.Null(LostSwitchLinkRepair.OfferVerdict(MergeState.CommittedProvisional, MergeState.CommittedProvisional,
                TerminalState.Destroyed, false, false));
            RecordingTree t = SwHiddenOfferTree(true, TerminalState.SubOrbital, MergeState.CommittedProvisional, TerminalState.Destroyed);
            ParsekScenario scenario = SwInstallHiddenOfferSave(t);
            Assert.Empty(LostSwitchLinkRepair.ShownOffers(t, scenario.RewindPoints, scenario.RecordingSupersedes));
            t.Recordings["ship"].ChildBranchPointId = "bp-on";
            Assert.Equal(new[] { SwHidRp + "#0" },
                LostSwitchLinkRepair.ShownOffers(t, scenario.RewindPoints, scenario.RecordingSupersedes).ToArray());
            t.Recordings["ship"].ChildBranchPointId = "bp-own";
            // Without the rewind points in the context the comparison has nothing to read and
            // the merge-state table decides (a unit context, never the production one).
            Assert.Equal(1, SwRepair(SwHiddenOfferTree(true, TerminalState.SubOrbital, MergeState.CommittedProvisional,
                TerminalState.Destroyed)).Restored);
            logLines.Clear();
            Assert.Equal(0, SwRepair(t, new LostSwitchLinkRepairContext
            {
                Source = "test", Supersedes = scenario.RecordingSupersedes, RewindPoints = scenario.RewindPoints,
            }).Restored);
            Assert.Single(logLines, l => l.Contains("lost switch link offer check rec=ship")
                && l.Contains("before=[] after=[" + SwHidRp + "#0] onlyClose=false"));
            Assert.Equal("bp-own", t.Recordings["ship"].ChildBranchPointId);
        }

        // ------------------------------------------------------------------ an active copy with its own link

        // A 1.0.5 save written while a restore attempt flew the ship on a second time: 1.0.5 hung that
        // flight ("bp-on2") under the row again, so the attempt's copy names it while the committed
        // copy, repaired on this load, names the first later flight ("bp-on"). The repair never
        // touches the copy's live link, so the two differ until the attempt merges or is discarded,
        // as they did before the repair (none against "bp-on2"). One line says so.
        // catches: the copy's live link overwritten, or the disagreement passing silently.
        [Fact]
        public void SwitchLinkLoad_ActiveCopyWithItsOwnLink_IsLeft_AndLogged()
        {
            RecordingTree committed = Sw105Tree1(null);
            Assert.Equal(1, SwRepair(committed).Restored);
            Assert.Equal("bp-on", committed.Recordings["ship"].ChildBranchPointId);

            RecordingTree copy = Sw105Tree1("bp-on2");
            Recording again = SwRow("ship-on2", SwTransportPid, SwTransportGuid, 3000, 500, 1u);
            again.SplitRuleVersion = 4;
            again.ParentBranchPointId = "bp-on2";
            copy.AddOrReplaceRecording(again);
            copy.BranchPoints.Add(new BranchPoint { Id = "bp-on2", UT = 3000, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "ship-on2" } });

            logLines.Clear();
            LostSwitchLinkTally tally = SwRepair(copy, new LostSwitchLinkRepairContext { Source = "test", CommittedCopy = committed });
            Assert.Equal(0, tally.Restored);
            Assert.Equal(1, tally.Reasons[LostSwitchLinkRepair.ReasonCopyKeepsItsOwnLink]);
            Assert.Equal("bp-on2", copy.Recordings["ship"].ChildBranchPointId);
            string line = Assert.Single(SwLostLines());
            Assert.Contains("[INFO][SplitParentLinks] test: lost switch link left rec=ship tree=tsw link=bp-on2 " +
                "committedLink=bp-on flownOnAt=bp-on,bp-on2 reason=copy-keeps-its-own-link", line);

            // A copy whose committed copy was not repaired (its link is none) is the ordinary 1.0.6
            // shape of a restore attempt flying the ship on: nothing to say.
            logLines.Clear();
            Assert.Equal(0, SwRepair(copy, new LostSwitchLinkRepairContext { Source = "test", CommittedCopy = Sw105Tree1(null) })
                .Restored);
            Assert.Empty(SwLostLines());
            Assert.Equal("bp-on2", copy.Recordings["ship"].ChildBranchPointId);
        }

        // ------------------------------------------------------------------ in-session copies

        [Fact]
        public void CopySkipReason_OnlyACopyWithoutCommittedCopy_WhileThePointsArePending()
        {
            Assert.Equal(LostSwitchLinkRepair.SkipRewindPointsNotFinal, LostSwitchLinkRepair.CopySkipReason(true, false, true));
            Assert.Null(LostSwitchLinkRepair.CopySkipReason(true, true, true));
            Assert.Null(LostSwitchLinkRepair.CopySkipReason(false, false, true));
            Assert.Null(LostSwitchLinkRepair.CopySkipReason(true, false, false));
        }

        // The invariant holds in every save a correct build wrote: no committed fixture is changed,
        // and none is named. The harness host of lane SWL-2 is a save 1.0.5 wrote, kept with its
        // lost link on purpose; it is judged by its own cell below, not by this one.
        private const string Sw105HarnessFixture = "fw24-switch-link-105";

        public static IEnumerable<object[]> SwFixtures() => SplitParentLinksTests.RecordedFixtures()
            .Where(f => !string.Equals((string)f[0], Sw105HarnessFixture, StringComparison.Ordinal));

        // The harness copy of the FW-24 save (host of lane SWL-2) holds exactly one lost link, on
        // Kerbal X, left for its crew; nothing is repaired. Its absence from SwFixtures is not a hole.
        // catches: the theory's exclusion hiding a fixture that is no longer the 1.0.5 shape, or the
        // crew skip no longer holding on the harness copy.
        [Fact]
        public void SwitchLinkLoad_HarnessHostSavedBy105_OneLinkLeftForCrew_NoneRepaired()
        {
            Assert.Contains(SplitParentLinksTests.RecordedFixtures(), f => (string)f[0] == Sw105HarnessFixture);
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(MissionProfileFixtureTests.FixtureRoot(), Sw105HarnessFixture));
            var total = new LostSwitchLinkTally();
            foreach (RecordingTree t in RecordingStore.CommittedTrees.ToList())
                total.Add(SwRepair(t));
            Assert.Equal(0, total.Restored);
            Assert.Equal(1, total.Left);
            Assert.Equal(1, Assert.Single(total.Reasons, kv => kv.Key == LostSwitchLinkRepair.ReasonCrewAboard).Value);
            string left = Assert.Single(SwLostLines(), l => l.Contains("lost switch link left"));
            Assert.Contains("rec=" + Sw105First, left);
            Assert.Contains("reason=crew-aboard", left);
            Assert.Null(RecordingStore.CommittedTrees.Single(t => t.Id == Sw105Tree).Recordings[Sw105First].ChildBranchPointId);
        }

        [Theory]
        [MemberData(nameof(SwFixtures))]
        public void SwitchLinkLoad_EveryRecordedFixture_NothingToRepair(string fixture)
        {
            OptimizerRepeatPassSweepTests.Reset();
            logLines.Clear();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture));
            Assert.DoesNotContain(logLines, l => l.Contains("lost switch link"));
            foreach (RecordingTree t in RecordingStore.CommittedTrees.ToList())
            {
                LostSwitchLinkTally tally = SwRepair(t);
                Assert.Equal(0, tally.Restored + tally.Left);
            }
        }
    }
}
