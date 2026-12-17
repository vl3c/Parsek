using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// SWITCH-LINK-LOST-AT-COMMIT, the load's half (<see cref="SplitParentLinks.RestoreLostSwitchLinks"/>):
    /// saves version 1.0.5 wrote hold a version-4 recording that its later flight names as the
    /// parent and that does not name that flight back.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        /// <summary>The produced save of lane FW-24 on main c56d94b1c6 (run 2026-12-16_2332), cut to
        /// the ParsekScenario node and the recordings' files: Kerbal X recorded, committed, flown on
        /// from the Tracking Station and committed by a build with the defect.</summary>
        private static string Sw105Save(string name) => Path.Combine(MissionProfileFixtureTests.FixtureRoot(),
            "..", "..", "..", "Source", "Parsek.Tests", "Fixtures", "SwitchLink105", name);

        private const string Sw105First = "0e4b065b576947f0925ddeb79f447bd7";
        private const string Sw105Second = "5e01fa79-3ba5-46b4-9535-4a47359e479c";
        private const string Sw105Switch = "1909bdd0-8a43-4cbf-8321-f4c93e49653e";
        private const string Sw105Tree = "8770c3dd980446fb9a8774a1ecde58cd";

        // catches: the empty case not repaired by the production tree load, a sidecar file touched,
        // the link not reaching the next save, a second load writing again.
        [Fact]
        public void SwitchLinkLoad_SaveWrittenBy105_LinkIsBack_FilesUntouched()
        {
            RsRun(() =>
            {
                Assert.Equal(Sw105Switch, RsLink(Sw105Tree, Sw105First));
                Assert.Null(RsLink(Sw105Tree, Sw105Second));
                Assert.Equal(new[] { Sw105Second }, Stored(Sw105Tree).GetSpawnableLeaves().Select(r => r.RecordingId).ToArray());
                Dictionary<string, string> files = RsFiles();
                ConfigNode save = RsSave();
                Assert.Equal(files, RsFiles());
                Assert.Equal(Sw105Switch, RsRecordings(save).Single(r => r.GetValue("recordingId") == Sw105First).GetValue("childBranchPointId"));
                logLines.Clear();
                RsLoad(save);
                Assert.Equal(Sw105Switch, RsLink(Sw105Tree, Sw105First));
                Assert.DoesNotContain(logLines, l => l.Contains("lost switch link"));
                Assert.Equal(files, RsFiles());
            }, Sw105Save("fw24"), scen =>
            {
                Assert.Null(RsRecordings(scen).Single(r => r.GetValue("recordingId") == Sw105First).GetValue("childBranchPointId"));
                logLines.Clear();
            });
        }

        // catches: the one line a player's log shows for a repaired recording.
        [Fact]
        public void SwitchLinkLoad_SaveWrittenBy105_OneInfoLineWithBothIds()
        {
            RecordingTree t = RecordingTree.Load(ConfigNode.Load(Path.Combine(Sw105Save("fw24"), "persistent.sfs"))
                .GetNode("GAME").GetNode("SCENARIO").GetNode("RECORDING_TREE"));
            logLines.Clear();
            Assert.Equal(1, SplitParentLinks.RestoreLostSwitchLinks(t, "test", null));
            string line = Assert.Single(logLines, l => l.Contains("lost switch link"));
            Assert.Contains("[INFO][SplitParentLinks] test: lost switch link restored rec=" + Sw105First, line);
            Assert.Contains("old=none new=" + Sw105Switch, line);
            Assert.False(t.Recordings[Sw105First].FilesDirty);
            Assert.Equal(0, SplitParentLinks.RestoreLostSwitchLinks(t, "test", null));
        }

        // The replaced case on the recorded docking save: the ship's row had a link to its own
        // decouple, which version 1.0.5 kept. The save is the fixed build's with that one value
        // written back, which is all the two builds' saves differ in.
        // catches: the stale link kept at load; the probe's Re-Fly offer not closed by the same load.
        [Fact]
        public void SwitchLinkLoad_LinkLeftOnTheOwnDecouple_IsReplaced()
        {
            RsRun(() =>
            {
                RsFlyShip(5000, "ship-on1");
                RsFlyProbe("probe-on");
                ConfigNode save = Sw105Shape(RsSave(), RsShip, RsShipStaging);
                Sw105Shape(save, RsProbe, null);
                Dictionary<string, string> files = RsFiles();
                logLines.Clear();
                RsLoad(save);
                Assert.Equal(2, logLines.Count(l => l.Contains("lost switch link restored")));
                Assert.Single(logLines, l => l.Contains("rec=" + RsShip) && l.Contains("old=" + RsShipStaging + " new=bp-ship-on1"));
                Assert.Equal(new[] { "Launch>Orbiting 27..5887" }, RsRows(RsShipTree).ToArray());
                Assert.DoesNotContain(rsScenario.RewindPoints, p => p.RewindPointId == RsProbeRp);
                RsSave();
                Assert.Equal(files, RsFiles());
            });
        }

        // In 1.0.5 ship, probe, ship left the third flight under the first one: two flights name the
        // first row. Which one its link meant is not known, and the third flight is not moved.
        // catches: a guess between two flights, or a flight moved to another parent.
        [Fact]
        public void SwitchLinkLoad_ThirdFlightUnderTheFirstRow_StaysThere_OneWarn()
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
                string warn = Assert.Single(logLines, l => l.Contains("lost switch link"));
                Assert.Contains("[WARN]", warn);
                Assert.Contains("link=" + RsShipStaging, warn);
                Assert.Contains("bp-ship-on1", warn);
                Assert.Contains("bp-ship-on2", warn);
            });
        }

        private static ConfigNode Sw105Shape(ConfigNode save, string id, string link)
        {
            ConfigNode rec = RsRecordings(save).Single(r => r.GetValue("recordingId") == id);
            Assert.StartsWith("bp-", rec.GetValue("childBranchPointId"));
            rec.RemoveValue("childBranchPointId");
            if (link != null) rec.AddValue("childBranchPointId", link);
            return save;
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

        // FW-24's save holds no rewind point; the load must not make or open one.
        [Fact]
        public void SwitchLinkLoad_SaveWrittenBy105_NoPointNoOpenSlot()
        {
            SwRunWithPointFiles(() =>
            {
                Assert.Equal(Sw105Switch, RsLink(Sw105Tree, Sw105First));
                SwLoadAndCollect(RsSave());
                Assert.Empty(SwPointState());
            }, Sw105Save("fw24"));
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
            }, Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture));
        }

        // The same save made while that Re-Fly is still flying. Nothing is replaced yet, so the link
        // comes back and the merge replaces the landed flight too, as it does for a version-3 row.
        // catches: the repair taking the point of a Re-Fly in progress, or of one that crashed after it.
        [Fact]
        public void SwitchLinkLoad_DuringAReFly_KeepsItsPointAndFile()
        {
            SwRunWithPointFiles(() =>
            {
                ConfigNode save = Sw105ProbeReFlown(4, merged: false);
                SwLoadAndCollect(save);
                Assert.Equal("s1", rsScenario.ActiveReFlySessionMarker?.SessionId);
                Assert.Contains("point " + RsProbeRp, SwPointState());
                Assert.Contains("file " + RsProbeRp + ".sfs.gz", SwPointState());
                List<string> replaced = EffectiveState.BuildSubtreeClosureUncached(rsScenario.ActiveReFlySessionMarker, RsProbe).ToList();
                Assert.Equal(new[] { RsProbe, "probe-on" }, replaced.OrderBy(x => x, StringComparer.Ordinal).ToArray());

                foreach (string id in replaced)
                    rsScenario.RecordingSupersedes.Add(new RecordingSupersedeRelation {
                        RelationId = "r-" + id, OldRecordingId = id, NewRecordingId = "fork", UT = 1 });
                rsScenario.ActiveReFlySessionMarker = null;
                Stored(RsProbeTree).Recordings["fork"].MergeState = MergeState.CommittedProvisional;
                SwLoadAndCollect(RsSave());
                Assert.Contains("open " + RsProbeRp + " slot 1", SwPointState());
                Assert.Contains("file " + RsProbeRp + ".sfs.gz", SwPointState());
            }, Path.Combine(MissionProfileFixtureTests.FixtureRoot(), RsFixture));
        }

        // The load that starts a Re-Fly installs the real supersede rows only after it.
        // catches: a repair decided on rows that are not there yet.
        [Fact]
        public void SwitchLinkLoad_WhileAReFlyStarts_NothingIsRepaired()
        {
            RewindInvokeContext.Pending = true;
            try { Sw105Expect(Sw105Tree1(null), 0, null, null); }
            finally { RewindInvokeContext.Clear(); }
            Sw105Expect(Sw105Tree1(null), 1, "bp-on", null);
        }

        // ------------------------------------------------------------------ the limits

        /// <summary>Row "ship" (UT 0 to 1000, version 4, link <paramref name="link"/>) with a decouple
        /// "bp-own" at UT 400 and the flight "ship-on" from UT 1500 under the switch "bp-on".</summary>
        private static RecordingTree Sw105Tree1(string link)
        {
            Recording ship = SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000);
            ship.SplitRuleVersion = 4;
            ship.ChildBranchPointId = link;
            Recording on = SwRow("ship-on", SwTransportPid, SwTransportGuid, 1500, 500);
            on.SplitRuleVersion = 4;
            on.ParentBranchPointId = "bp-on";
            RecordingTree t = SwTree("tsw", "ship", ship, on);
            t.BranchPoints.Add(new BranchPoint { Id = "bp-own", UT = 400, Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string>() });
            t.BranchPoints.Add(new BranchPoint { Id = "bp-on", UT = 1500, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "ship-on" } });
            return t;
        }

        private void Sw105Expect(RecordingTree t, int restored, string link, string warnReason)
        {
            logLines.Clear();
            Assert.Equal(restored, SplitParentLinks.RestoreLostSwitchLinks(t, "test", null));
            Assert.Equal(link, t.Recordings["ship"].ChildBranchPointId);
            string[] warns = logLines.Where(l => l.Contains("[WARN]")).ToArray();
            if (warnReason == null) Assert.Empty(warns);
            else Assert.Contains("reason=" + warnReason, Assert.Single(warns));
            Assert.Equal(restored, logLines.Count(l => l.Contains("[INFO]")));
            Assert.Equal(0, SplitParentLinks.RestoreLostSwitchLinks(t, "test", null));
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

        // catches: the replaced case reaching a link that says where the row ended, or one the tree
        // cannot explain.
        [Theory]
        [InlineData("dock-inside")]
        [InlineData("at-the-end")]
        [InlineData("not-in-tree")]
        [InlineData("another-rows")]
        public void SwitchLinkLoad_AnyOtherLink_Stays_OneWarn(string shape)
        {
            RecordingTree t = Sw105Tree1(shape == "not-in-tree" ? "bp-gone" : "bp-own");
            if (shape == "dock-inside") t.BranchPoints[0].Type = BranchPointType.Dock;
            if (shape == "at-the-end") t.BranchPoints[0].UT = 1000;
            if (shape == "another-rows") t.BranchPoints[0].ParentRecordingIds = new List<string> { "ship-on" };
            Sw105Expect(t, 0, shape == "not-in-tree" ? "bp-gone" : "bp-own", "link-names-another-ending");
        }

        // catches: the rule reaching a row 1.0.5 did not write that way, or a branch point that is
        // not a later flight from the row's end. Nothing is wrong in these trees, so no Warn either.
        [Theory]
        [InlineData("version-3")]
        [InlineData("later-chain-piece")]
        [InlineData("child-missing")]
        [InlineData("before-the-end")]
        [InlineData("dock")]
        [InlineData("ground-part")]
        [InlineData("inventory")]
        [InlineData("linked")]
        public void SwitchLinkLoad_OutsideTheRule_NothingAndNoWarn(string shape)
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

        // The invariant holds in every save a correct build wrote: no committed fixture is changed,
        // and none is warned about.
        public static IEnumerable<object[]> SwFixtures() => SplitParentLinksTests.RecordedFixtures();

        [Theory]
        [MemberData(nameof(SwFixtures))]
        public void SwitchLinkLoad_EveryRecordedFixture_NothingToRepair(string fixture)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(MissionProfileFixtureTests.FixtureRoot(), fixture));
            logLines.Clear();
            foreach (RecordingTree t in RecordingStore.CommittedTrees.ToList())
            {
                SplitParentLinks.RepairStaleParents(t, "fixture");
                Assert.Equal(0, SplitParentLinks.RestoreLostSwitchLinks(t, "fixture", null));
            }
            Assert.DoesNotContain(logLines, l => l.Contains("lost switch link"));
        }
    }
}
