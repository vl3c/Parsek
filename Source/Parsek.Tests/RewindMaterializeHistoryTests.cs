using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REWIND-LOSES-HISTORY-FLOWN-AFTER-REWIND-SAVE (owner Steam play test, build 6b4bc452): the
    /// player rewound to an earlier point, flew missions at game times BEFORE a later launch's
    /// rewind save, then went back to that launch (Warp to Time = a plain Rewind-to-Launch). The
    /// rewind save predates those flights in real time and holds none of their vessels or flags,
    /// the strip scope kept their spawn pids as "committed history", the post-load reconcile
    /// reset them, and the historical replay gate refused every re-spawn: 14 vessels and flags
    /// silently deleted. These pin the materialize plan that brings such history back.
    /// </summary>
    [Collection("Sequential")]
    public class RewindMaterializeHistoryTests : IDisposable
    {
        // Mun 5 - SPL, the rewind owner: its save was written at its launch.
        private const double Mun5LaunchUT = 27700000.0;
        private const double AdjustedUT = Mun5LaunchUT - RecordingStore.RewindToLaunchLeadTimeSeconds;

        private const uint GoobPid = 1001u;
        private const string GoobGuid = "aaaaaaaa00000000aaaaaaaa00000001";
        private const uint MinmusLanderPid = 1002u;
        private const string MinmusLanderGuid = "aaaaaaaa00000000aaaaaaaa00000002";
        private const uint MinmusKerbalPid = 1003u;
        private const uint OldStationPid = 1004u;
        private const string OldStationGuid = "aaaaaaaa00000000aaaaaaaa00000004";
        private const uint Mun5Pid = 1005u;
        private const string Mun5Guid = "aaaaaaaa00000000aaaaaaaa00000005";

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RewindMaterializeHistoryTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rmh_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private static Recording Rec(
            string id, string name, string treeId, double startUT, double endUT,
            uint vesselPid, string guid = null, string chainId = null, int chainIndex = -1)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = name,
                TreeId = treeId,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                VesselPersistentId = vesselPid,
                RecordedVesselGuid = guid,
                ChainId = chainId,
                ChainIndex = chainIndex,
            };
        }

        private static void Stamp(Recording rec, uint pid)
        {
            rec.SpawnedVesselPersistentId = pid;
            rec.VesselSpawned = true;
        }

        private static RecordingTree Tree(string id, params Recording[] recs)
        {
            var tree = new RecordingTree { Id = id, TreeName = id, RootRecordingId = recs[0].RecordingId };
            foreach (var r in recs)
                tree.AddOrReplaceRecording(r);
            return tree;
        }

        private static void Commit(RecordingTree tree)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (var r in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(r);
        }

        private static FlagEvent Flag(string name, double ut)
        {
            return new FlagEvent { ut = ut, flagSiteName = name, bodyName = "Minmus", latitude = 1, longitude = 2 };
        }

        private sealed class Shape
        {
            internal Recording OldStation;   // committed before the save, vessel in the save
            internal Recording Goob;         // flown after the save at an earlier UT, ended Orbiting
            internal Recording LanderHead;   // flown after the save: chain head holding the spawn fields
            internal Recording LanderTip;    // the chain tip, still under way at the landing UT
            internal Recording Kerbal;       // the lander's EVA kerbal: planted a flag, boarded
            internal Recording Mun5;         // the rewind owner, replays
        }

        /// <summary>
        /// The owner's shape: an old station the rewind save holds; a goo station and a Minmus
        /// lander mission flown after the save was written at game times before the landing UT;
        /// the rewind owner Mun 5.
        /// </summary>
        private Shape BuildShape()
        {
            var s = new Shape();
            s.OldStation = Rec("old-station", "Probodobodyne Station", "treeOld", 1000, 5000, OldStationPid, OldStationGuid);
            s.OldStation.TerminalStateValue = TerminalState.Orbiting;
            Stamp(s.OldStation, OldStationPid);
            Commit(Tree("treeOld", s.OldStation));

            s.Goob = Rec("goob", "Go-ob ED Monitor", "treeGoob", 27000000, 27100000, GoobPid, GoobGuid);
            s.Goob.TerminalStateValue = TerminalState.Orbiting;
            Stamp(s.Goob, GoobPid);
            Commit(Tree("treeGoob", s.Goob));

            s.LanderHead = Rec("lander-head", "Minmus 7 - CL2 Lander", "treeMinmus", 27500000, 27600000,
                MinmusLanderPid, MinmusLanderGuid, "chainLander", 0);
            Stamp(s.LanderHead, MinmusLanderPid);
            s.LanderTip = Rec("lander-tip", "Minmus 7 - CL2 Lander", "treeMinmus", 27600000, 27800000,
                MinmusLanderPid, MinmusLanderGuid, "chainLander", 1);
            s.LanderTip.TerminalStateValue = TerminalState.Landed;
            s.Kerbal = Rec("kerbal", "Bill Kerman", "treeMinmus", 27550000, 27560000, MinmusKerbalPid);
            s.Kerbal.TerminalStateValue = TerminalState.Boarded;
            s.Kerbal.FlagEvents.Add(Flag("Minmus Hills", 27555000));
            Commit(Tree("treeMinmus", s.LanderHead, s.LanderTip, s.Kerbal));

            s.Mun5 = Rec("mun5", "Mun 5 - SPL", "treeMun5", Mun5LaunchUT, Mun5LaunchUT + 9000, Mun5Pid, Mun5Guid);
            s.Mun5.TerminalStateValue = TerminalState.Landed;
            Stamp(s.Mun5, Mun5Pid);
            Commit(Tree("treeMun5", s.Mun5));
            return s;
        }

        /// <summary>The Mun 5 rewind save: written before the goo station and the Minmus mission were flown.</summary>
        private string WriteRewindSave(bool withParsekScenario = true, params string[] knownIds)
        {
            var ic = CultureInfo.InvariantCulture;
            string scenario = "";
            if (withParsekScenario)
            {
                scenario = "  SCENARIO\n  {\n    name = ParsekScenario\n    RECORDING_TREE\n    {\n      id = treeOld\n";
                foreach (string id in knownIds)
                    scenario += "      RECORDING\n      {\n        recordingId = " + id + "\n      }\n";
                scenario += "    }\n  }\n";
            }
            string content =
                "GAME\n{\n" + scenario +
                "  FLIGHTSTATE\n  {\n    UT = " + Mun5LaunchUT.ToString("R", ic) + "\n" +
                "    VESSEL\n    {\n      name = Probodobodyne Station\n      persistentId = " + OldStationPid +
                "\n      pid = " + OldStationGuid + "\n    }\n" +
                "    VESSEL\n    {\n      name = Mun 5 - SPL\n      persistentId = " + Mun5Pid +
                "\n      pid = " + Mun5Guid + "\n    }\n" +
                "  }\n}\n";
            string path = Path.Combine(tempDir, "parsek_rw_mun5.sfs");
            File.WriteAllText(path, content);
            return path;
        }

        private static RewindSpawnScope.RewindSaveInventory Inventory(bool scenario, params string[] knownIds)
        {
            var inv = new RewindSpawnScope.RewindSaveInventory { HasParsekScenario = scenario };
            inv.Vessels.Add((OldStationPid, OldStationGuid));
            inv.Vessels.Add((Mun5Pid, Mun5Guid));
            foreach (string id in knownIds)
                inv.KnownRecordingIds.Add(id);
            return inv;
        }

        private static RewindSpawnScope.RewindMaterializePlan Plan(
            RewindSpawnScope.RewindSpawnStripScope scope, RewindSpawnScope.RewindSaveInventory inv,
            ICollection<string> inactive = null, Func<Recording, bool> recovered = null,
            Func<Recording, bool> terminated = null)
        {
            return RewindSpawnScope.ResolveRewindMaterializePlan(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, scope, inv, inactive, recovered, terminated);
        }

        // ---- The repro, end to end through the production pre-process + OnLoad steps ----

        [Fact]
        public void HistoryFlownAfterTheRewindSave_IsBroughtBack()
        {
            Shape s = BuildShape();
            string sfs = WriteRewindSave(true, "old-station");

            RewindLauncher.PreProcessRewindSave(
                sfs, new HashSet<string> { "Mun 5 - SPL" },
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds);

            // The keep set holds only the vessel the save really holds.
            HashSet<string> keep = RewindContext.RewindHistoricalSpawnKeepRecordingIds;
            Assert.NotNull(keep);
            Assert.Contains("old-station", keep);
            Assert.DoesNotContain("goob", keep);
            Assert.DoesNotContain("lander-head", keep);
            HashSet<string> latch = RewindContext.RewindMaterializeRecordingIds;
            Assert.NotNull(latch);
            Assert.Contains("goob", latch);
            Assert.Contains("lander-head", latch);
            Assert.Contains("lander-tip", latch);   // the chain tip owns the end spawn
            Assert.Contains("kerbal", latch);       // its flag comes back
            Assert.DoesNotContain("old-station", latch);
            Assert.DoesNotContain("mun5", latch);   // replays on its own

            // OnLoad: the reset clears the brought-back holders' spawn state and keeps the
            // present one's; the latch then opens every scene's replay gate for them.
            RewindLauncher.ResetAllPlaybackState(keep);
            int latched = ParsekScenario.LatchRewindMaterializedHistory(latch);
            Assert.Equal(4, latched);

            Assert.Equal(OldStationPid, s.OldStation.SpawnedVesselPersistentId);
            Assert.True(s.OldStation.VesselSpawned);
            Assert.Equal(0u, s.Goob.SpawnedVesselPersistentId);
            Assert.False(s.Goob.VesselSpawned);
            Assert.Equal(0u, s.LanderHead.SpawnedVesselPersistentId);

            double currentUT = AdjustedUT + 1.0;
            Assert.False(Historical(s.Goob, currentUT));
            Assert.False(Historical(s.LanderTip, currentUT));
            Assert.False(Historical(s.Kerbal, currentUT));
            Assert.True(Historical(s.OldStation, currentUT));   // kept in place, never replayed

            // The latch is part of the save: a save and a cold load keep it.
            var parsek = new ConfigNode("PARSEK");
            PlaybackScopeTracker.SaveInto(parsek);
            PlaybackScopeTracker.ResetForTesting();
            PlaybackScopeTracker.InstallFromSave(parsek, "test cold load");
            Assert.False(Historical(s.Goob, currentUT + 1e6));
            Assert.False(Historical(s.LanderTip, currentUT + 1e6));

            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Rewind materialize: bring back 'Go-ob ED Monitor' (id=goob)") && l.Contains("ended"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Rewind materialize: bring back 'Minmus 7 - CL2 Lander' (id=lander-head)")
                && l.Contains("chainMembersLatched=1"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Rewind materialize: re-plant flags of 'Bill Kerman' (id=kerbal) flagEvents=1"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Restored-world reconcile (plain-rewind): landingUT=")
                && l.Contains("keptPresent=1") && l.Contains("materializeSpawnedHolder=2")
                && l.Contains("materializeOriginal=0") && l.Contains("latchFlags=1")
                && l.Contains("chainMembersLatched=1") && !l.Contains("mirrorLogged")
                && l.Contains("latchTotal=4"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("OnLoad: rewind materialize latched 4 of 4 recording(s)"));
        }

        private static bool Historical(Recording rec, double currentUT)
        {
            return PlaybackScopeTracker.IsHistoricalNeverReplayed(
                rec.RecordingId, currentUT, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(rec));
        }

        [Fact]
        public void SaveWithoutParsekScenario_KeepsTheOldBehaviour()
        {
            Shape s = BuildShape();
            string sfs = WriteRewindSave(withParsekScenario: false);

            RewindLauncher.PreProcessRewindSave(
                sfs, new HashSet<string> { "Mun 5 - SPL" },
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds);

            Assert.Contains("goob", RewindContext.RewindHistoricalSpawnKeepRecordingIds);
            Assert.Null(RewindContext.RewindMaterializeRecordingIds);
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (plain-rewind): skipped (restored save has no Parsek scenario)"));
        }

        // ---- The plan over the scope ----

        [Fact]
        public void Plan_PresentKeptVessel_StaysKept_NotSpawnedTwice()
        {
            Shape s = BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            var plan = Plan(scope, Inventory(true, "old-station"));

            Assert.Contains("old-station", scope.KeptHolderRecordingIds);
            Assert.Contains(OldStationPid, scope.KeptPids);
            Assert.DoesNotContain("old-station", plan.LatchRecordingIds);
            Assert.Equal(1, plan.KeptPresent);

            // Its spawn state survives the reset, so its end spawn reads "already spawned".
            RewindLauncher.ResetAllPlaybackState(scope.KeptHolderRecordingIds);
            Assert.True(s.OldStation.VesselSpawned);
            Assert.Equal(OldStationPid, s.OldStation.SpawnedVesselPersistentId);
        }

        [Fact]
        public void Plan_ReplayingRecording_Unaffected()
        {
            Shape s = BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            var plan = Plan(scope, Inventory(true, "old-station"));

            Assert.Contains(Mun5Pid, scope.StripPids);
            Assert.DoesNotContain("mun5", plan.LatchRecordingIds);
            Assert.DoesNotContain("mun5", plan.MaterializedHolderIds);
        }

        [Fact]
        public void Plan_AbsentButKnownToSave_NotBroughtBack()
        {
            // The save was written after the goo station's flight and still lacks it: the vessel
            // left the world before the save (a loss that is itself history).
            Shape s = BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            var plan = Plan(scope, Inventory(true, "old-station", "goob"));

            Assert.Contains("goob", scope.KeptHolderRecordingIds);
            Assert.DoesNotContain("goob", plan.LatchRecordingIds);
            Assert.Equal(1, plan.KeptAbsentKnownToSave);
            Assert.Contains(logLines, l => l.Contains("kept holder 'Go-ob ED Monitor' (id=goob)") && l.Contains("KnownToSave"));
        }

        [Fact]
        public void Plan_TerminatedVessel_NeverComesBack()
        {
            Shape s = BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            var plan = Plan(scope, Inventory(true, "old-station"),
                terminated: r => r.RecordingId == "goob");

            Assert.Contains("goob", scope.KeptHolderRecordingIds);
            Assert.DoesNotContain("goob", plan.LatchRecordingIds);
            Assert.Equal(1, plan.KeptAbsentExcluded);
        }

        [Fact]
        public void Plan_NullInventory_PlansNothing()
        {
            BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            int keptBefore = scope.KeptHolderRecordingIds.Count;
            var plan = Plan(scope, null);
            Assert.Empty(plan.LatchRecordingIds);
            Assert.Equal(keptBefore, scope.KeptHolderRecordingIds.Count);
        }

        [Fact]
        public void Plan_DropsMaterializedPidFromKeptPids()
        {
            BuildShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            Assert.Contains(GoobPid, scope.KeptPids);
            Plan(scope, Inventory(true, "old-station"));
            Assert.DoesNotContain(GoobPid, scope.KeptPids);
            Assert.DoesNotContain(MinmusLanderPid, scope.KeptPids);
            Assert.Contains(OldStationPid, scope.KeptPids);
        }

        // ---- ClassifyKeptHolder ----

        private static Recording Holder(string id = "h", uint pid = GoobPid, string guid = GoobGuid)
        {
            var h = Rec(id, "Holder", "treeH", 100, 200, pid, guid);
            h.TerminalStateValue = TerminalState.Orbiting;
            Stamp(h, pid);
            return h;
        }

        [Fact]
        public void ClassifyKeptHolder_Verdicts()
        {
            var inv = Inventory(true, "known");
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Materialize,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), inv, null, null, null));

            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Present,
                RewindSpawnScope.ClassifyKeptHolder(Holder("p", OldStationPid, OldStationGuid), inv, null, null, null));

            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.KnownToSave,
                RewindSpawnScope.ClassifyKeptHolder(Holder("known"), inv, null, null, null));
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.KnownToSave,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), Inventory(false), null, null, null));

            var superseded = Holder();
            superseded.TerminalSpawnSupersededByRecordingId = "later";
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.SupersededSpawn,
                RewindSpawnScope.ClassifyKeptHolder(superseded, inv, null, null, null));

            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.TimelineInactive,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), inv, new HashSet<string> { "h" }, null, null));

            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Recovered,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), inv, null, r => true, null));
            var recoveredTerminal = Holder();
            recoveredTerminal.TerminalStateValue = TerminalState.Recovered;
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Recovered,
                RewindSpawnScope.ClassifyKeptHolder(recoveredTerminal, inv, null, null, null));

            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Terminated,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), inv, null, null, r => true));

            var destroyed = Holder();
            destroyed.TerminalStateValue = TerminalState.Destroyed;
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.NotSpawnable,
                RewindSpawnScope.ClassifyKeptHolder(destroyed, inv, null, null, null));
            var destroyedFlag = Holder();
            destroyedFlag.VesselDestroyed = true;
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.NotSpawnable,
                RewindSpawnScope.ClassifyKeptHolder(destroyedFlag, inv, null, null, null));
        }

        [Fact]
        public void ClassifyKeptHolder_SameBakedPidOtherLaunch_IsAbsent()
        {
            // A relaunch of the same craft reuses the baked pid; the save's vessel with that pid
            // but another launch guid is not this holder's vessel.
            var inv = Inventory(true);
            inv.Vessels.Add((GoobPid, "bbbbbbbb00000000bbbbbbbb00000009"));
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Materialize,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), inv, null, null, null));
            // Same pid, unknown guid in the save: not conclusive, so it counts as present.
            var inv2 = Inventory(true);
            inv2.Vessels.Add((GoobPid, null));
            Assert.Equal(RewindSpawnScope.KeptHolderVerdict.Present,
                RewindSpawnScope.ClassifyKeptHolder(Holder(), inv2, null, null, null));
        }

        // ---- Item 2: the original craft (no spawn claim) and the plain rewind plan ----

        [Fact]
        public void Plan_OriginalWithoutSpawnClaim_IsBroughtBack()
        {
            // The play test's Minmus 8 lander and the deployed-science ground parts: flown after
            // the save at an earlier game time, ended Landed, never a Parsek spawn (no claim).
            BuildShape();
            var rover = Rec("rover", "Minmus 8 - CL2 Lander", "treeRover", 27200000, 27300000, 2001u,
                "aaaaaaaa00000000aaaaaaaa00002001");
            rover.TerminalStateValue = TerminalState.Landed;
            Commit(Tree("treeRover", rover));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            var plan = Plan(scope, Inventory(true, "old-station"));

            Assert.Contains("rover", plan.LatchRecordingIds);
            Assert.Contains("rover", plan.MaterializedOriginalIds);
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("Rewind materialize: bring back original 'Minmus 8 - CL2 Lander' (id=rover) vesselPid=2001 ended Landed"));
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (plain-rewind):")
                && l.Contains("materializeOriginal=1"));
        }

        [Fact]
        public void Plan_OriginalTheSaveHolds_NeverDuplicated()
        {
            BuildShape();
            var rover = Rec("rover", "Rover", "treeRover", 27200000, 27300000, 2001u, "aaaaaaaa00000000aaaaaaaa00002001");
            rover.TerminalStateValue = TerminalState.Landed;
            Commit(Tree("treeRover", rover));
            var inv = Inventory(true, "old-station");
            inv.Vessels.Add((2001u, "aaaaaaaa00000000aaaaaaaa00002001"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            var plan = Plan(scope, inv);

            Assert.DoesNotContain("rover", plan.LatchRecordingIds);
            Assert.Equal(1, plan.SkippedPresent);
            Assert.Contains(logLines, l => l.Contains("Rewind materialize: leave 'Rover' (id=rover) SkippedPresent"));
        }

        [Fact]
        public void Plan_ItemNine_OutcomeIndependentOfTheSessionLatch()
        {
            // The same history decided once with nothing latched and once with every recording
            // latched earlier in the session: each ends up replaying, nothing kept stale.
            foreach (bool preLatched in new[] { false, true })
            {
                RecordingStore.ResetForTesting();
                PlaybackScopeTracker.ResetForTesting();
                Shape s = BuildShape();
                var rover = Rec("rover", "Rover", "treeRover", 27200000, 27300000, 2001u);
                rover.TerminalStateValue = TerminalState.Landed;
                Commit(Tree("treeRover", rover));
                if (preLatched)
                    PlaybackScopeTracker.LatchForRewindMaterialize(
                        new[] { "goob", "lander-head", "lander-tip", "kerbal", "rover" });

                var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
                var plan = Plan(scope, Inventory(true, "old-station"));
                RewindLauncher.ResetAllPlaybackState(scope.KeptHolderRecordingIds);
                ParsekScenario.LatchRewindMaterializedHistory(plan.LatchRecordingIds);

                double now = AdjustedUT + 1.0;
                foreach (Recording r in new[] { s.Goob, s.LanderHead, s.LanderTip, s.Kerbal, rover })
                {
                    Assert.False(Historical(r, now), r.RecordingId + " preLatched=" + preLatched);
                    Assert.DoesNotContain(r.RecordingId, scope.KeptHolderRecordingIds);
                }
                Assert.False(s.Goob.VesselSpawned);
                Assert.True(s.OldStation.VesselSpawned);
            }
        }

        // ---- ClassifyUnknownHistory ----

        private static RewindSpawnScope.UnknownHistoryVerdict Classify(
            Recording rec, RewindSpawnScope.RewindSaveInventory inv, out string reason,
            List<Recording> all = null, ICollection<string> inactive = null,
            Func<Recording, bool> recovered = null, Func<Recording, bool> terminated = null,
            double landingUT = 1000)
        {
            return RewindSpawnScope.ClassifyUnknownHistory(
                rec, all ?? new List<Recording> { rec }, landingUT, inv, inactive, recovered, terminated, out reason);
        }

        private static Recording Ended(string id, TerminalState? terminal, uint pid = 90u, string guid = null,
            double startUT = 100, double endUT = 200)
        {
            var r = Rec(id, "Craft " + id, "t-" + id, startUT, endUT, pid, guid);
            r.TerminalStateValue = terminal;
            return r;
        }

        [Fact]
        public void ClassifyUnknownHistory_EachVerdict()
        {
            var inv = Inventory(true, "known");
            string reason;

            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.MaterializeOriginal,
                Classify(Ended("orig", TerminalState.Landed), inv, out reason));
            Assert.Equal("ended Landed", reason);

            var holder = Ended("holder", TerminalState.Orbiting, 91u);
            Stamp(holder, 91u);
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.MaterializeSpawnedHolder,
                Classify(holder, inv, out reason));

            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.LatchSpanning,
                Classify(Ended("span", TerminalState.Landed, endUT: 5000), inv, out reason));
            Assert.Equal("under-way", reason);

            var kerbal = Ended("kerbal", TerminalState.Boarded);
            kerbal.FlagEvents.Add(Flag("Hills", 150));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.LatchFlags, Classify(kerbal, inv, out reason));
            Assert.Equal("ended+flags (terminal Boarded)", reason);

            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedPresent,
                Classify(Ended("present", TerminalState.Landed, OldStationPid, OldStationGuid), inv, out reason));

            var chained = Ended("chained", TerminalState.Landed, 92u);
            chained.ChainId = "c1";
            inv.KnownChainKeys.Add(RewindSpawnScope.RewindSaveInventory.ChainKey("t-chained", "c1", 92u));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedKnownChain, Classify(chained, inv, out reason));

            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedRecoveredOrTerminated,
                Classify(Ended("rec", TerminalState.Recovered), inv, out reason));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedRecoveredOrTerminated,
                Classify(Ended("ledgerRec", TerminalState.Landed), inv, out reason, recovered: r => true));
            Assert.Equal("ended (recovered (ledger row))", reason);
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedRecoveredOrTerminated,
                Classify(Ended("term", TerminalState.Orbiting), inv, out reason, terminated: r => true));
            var gone = Ended("gone", TerminalState.Landed);
            gone.VesselDestroyed = true;
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedRecoveredOrTerminated,
                Classify(gone, inv, out reason));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedRecoveredOrTerminated,
                Classify(Ended("boom", TerminalState.Destroyed), inv, out reason));

            // Recovered after planting a flag: the flag comes back, the vessel does not.
            var plantedThenRecovered = Ended("pr", TerminalState.Landed);
            plantedThenRecovered.FlagEvents.Add(Flag("Pad", 150));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.LatchFlags,
                Classify(plantedThenRecovered, inv, out reason, recovered: r => true));

            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NothingToRestore,
                Classify(Ended("unfinal", null), inv, out reason));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NothingToRestore,
                Classify(Ended("docked", TerminalState.Docked), inv, out reason));
        }

        [Fact]
        public void ClassifyUnknownHistory_NotCandidates()
        {
            var inv = Inventory(true, "known");
            string reason;
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NotCandidate,
                Classify(Ended("known", TerminalState.Landed), inv, out reason));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NotCandidate,
                Classify(Ended("x", TerminalState.Landed), inv, out reason, inactive: new HashSet<string> { "x" }));
            // Starts after the landing UT: it replays on its own.
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NotCandidate,
                Classify(Ended("x", TerminalState.Landed), inv, out reason, landingUT: 50));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NotCandidate,
                Classify(Ended("x", TerminalState.Landed), null, out reason));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NotCandidate,
                Classify(Ended("x", TerminalState.Landed), Inventory(false), out reason));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.NotCandidate,
                Classify(Ended("x", TerminalState.Landed), inv, out reason, landingUT: double.NaN));
        }

        [Fact]
        public void ClassifyUnknownHistory_SameBakedPidOtherLaunch_IsNotPresent()
        {
            var inv = Inventory(true);
            inv.Vessels.Add((93u, "bbbbbbbb00000000bbbbbbbb00000093"));
            Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.MaterializeOriginal,
                Classify(Ended("relaunch", TerminalState.Landed, 93u, "aaaaaaaa00000000aaaaaaaa00000093"), inv, out _));
        }

        [Fact]
        public void ClassifyUnknownHistory_IgnoresTheSessionLatch()
        {
            var inv = Inventory(true);
            var r = Ended("orig", TerminalState.Landed);
            var before = Classify(r, inv, out _);
            PlaybackScopeTracker.LatchForRewindMaterialize(new[] { "orig" });
            Assert.Equal(before, Classify(r, inv, out _));
            Assert.True(RewindSpawnScope.IsHistoricalAtLanding(r, 1000));
            Assert.False(RewindSpawnScope.IsHistoricalAtLanding(r, 101));   // inside the tolerance
            Assert.False(RewindSpawnScope.IsHistoricalAtLanding(r, double.NaN));
        }

        // ---- Item 3: the rewind-point flavour (Re-Fly start, Discard Re-fly) ----

        [Fact]
        public void RestoredWorldPlan_ReFlyStart_LeavesTheSessionTree_DecidesTheRest()
        {
            var inv = Inventory(true, "known");
            var holder = Ended("holder", TerminalState.Orbiting, 91u, "dddddddd00000000dddddddd00000091");
            Stamp(holder, 91u);
            var orig = Ended("orig", TerminalState.Landed);
            var session = Ended("session", TerminalState.Landed);
            session.TreeId = "sessionTree";
            var all = new List<Recording> { holder, orig, session };

            var plan = RewindSpawnScope.ResolveRestoredWorldPlan(
                all, 1000, inv, null, null, null, "sessionTree",
                RewindSpawnScope.RestoredWorldContextReFlyStart);

            Assert.Contains("holder", plan.MaterializedHolderIds);
            Assert.Contains("orig", plan.MaterializedOriginalIds);
            Assert.DoesNotContain("session", plan.LatchRecordingIds);
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (refly-start): 1 recording(s) of the Re-Fly session's tree sessionTree left to the session"));
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (refly-start): landingUT=1000.0")
                && l.Contains("materializeOriginal=1") && l.Contains("materializeSpawnedHolder=1") && l.Contains("latchTotal=2"));
        }

        // ---- The flags of a flight the save never knew and that the plan does not bring back ----

        private static Recording Planter(string id, uint pid = 90u, string guid = null)
        {
            Recording rec = Ended(id, TerminalState.Landed, pid, guid);
            rec.FlagEvents.Add(Flag("Flag " + id, 150.0));
            return rec;
        }

        private static List<string> OwedFlags(RewindSpawnScope.RewindMaterializePlan plan)
        {
            var ids = new List<string>(plan.FlagsOwedIds);
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        // catches: rewind to after a flag flight, then further back to a save older than that flight:
        // the kerbal is held or stands there from elsewhere, and its flags were lost for good
        // (SECOND-REWIND-LOSES-HELD-SHIPS).
        [Fact]
        public void FlagsOfAFlightTheSaveNeverKnew_AreOwed_WhenItsShipIsNotBroughtBack()
        {
            const string shipGuid = "dddddddd00000000dddddddd00000092";
            var present = Planter("present", 92u, shipGuid);    // the save, or a hold, has the ship
            var recovered = Planter("recovered", 93u);
            var broughtBack = Planter("brought-back", 94u);
            var noFlags = Ended("no-flags", TerminalState.Landed, 92u, shipGuid);
            var all = new List<Recording> { present, recovered, broughtBack, noFlags };
            var inv = Inventory(true, "known");
            inv.Vessels.Add((92u, shipGuid));

            var plan = RewindSpawnScope.ResolveRestoredWorldPlan(
                all, 1000, inv, null, r => r == recovered, null, null, RewindSpawnScope.RestoredWorldContextDiscardReFly);

            Assert.Equal(new[] { "present" }, OwedFlags(plan));
            Assert.Contains("brought-back", plan.LatchRecordingIds);
            Assert.DoesNotContain("present", plan.LatchRecordingIds);
            Assert.Contains("recovered", plan.LatchRecordingIds);   // no end spawn to run, so its replay plants them
            Assert.Contains(logLines, l => l.Contains("Rewind materialize: re-plant only the flags of 'Craft present' (id=present) flagEvents=1"));
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (discard-refly): landingUT=1000.0")
                && l.Contains("flagsOwed=1"));
        }

        [Fact]
        public void FlagsAreNotOwed_ByAKnown_Inactive_LaterOrExemptFlight()
        {
            var known = Planter("known");
            var laterCut = Planter("later-cut", 95u);
            laterCut.TreeId = "t-known";
            laterCut.ChainId = "chain";
            var inactive = Planter("inactive", 96u);
            var exempt = Planter("exempt", 97u);
            exempt.TreeId = "sessionTree";
            var ahead = Planter("ahead", 98u);
            ahead.ExplicitStartUT = 1100.0;
            ahead.ExplicitEndUT = 1200.0;
            var underWay = Planter("under-way", 99u);
            underWay.ExplicitEndUT = 1200.0;
            var inv = Inventory(true, "known");
            inv.KnownChainKeys.Add(RewindSpawnScope.RewindSaveInventory.ChainKey("t-known", "chain", 95u));

            var plan = RewindSpawnScope.ResolveRestoredWorldPlan(
                new List<Recording> { known, laterCut, inactive, exempt, ahead, underWay }, 1000, inv,
                new HashSet<string> { "inactive" }, null, null, "sessionTree",
                RewindSpawnScope.RestoredWorldContextReFlyStart);

            Assert.Empty(OwedFlags(plan));
        }

        [Fact]
        public void PlainRewind_HandsTheOwedFlagsToTheCatchUp()
        {
            Shape s = BuildShape();
            // The station's own flag flight: a later flight, so the save knows nothing of it but has the ship.
            var later = Rec("old-station-later", "Probodobodyne Station", "treeLater", 27000000, 27100000, OldStationPid, OldStationGuid);
            later.TerminalStateValue = TerminalState.Orbiting;
            later.FlagEvents.Add(Flag("Station Flag", 27050000));
            Commit(Tree("treeLater", later));

            RewindLauncher.PreProcessRewindSave(
                WriteRewindSave(true, "old-station"), new HashSet<string> { "Mun 5 - SPL" },
                RewindSpawnScope.ResolveRewindStripSpawnedPids, RecordingStore.RewindToLaunchLeadTimeSeconds);

            Assert.Equal(new[] { "old-station-later" }, RewindContext.RewindFlagsOwedRecordingIds);
            Assert.DoesNotContain("old-station-later", RewindContext.RewindMaterializeRecordingIds);
            Assert.Contains("kerbal", RewindContext.RewindMaterializeRecordingIds);
            RewindContext.EndRewind();
            Assert.Null(RewindContext.RewindFlagsOwedRecordingIds);
        }

        [Fact]
        public void ReconcileRestoredWorld_OwesTheFlags_WithoutReplayingTheShip()
        {
            const string shipGuid = "dddddddd00000000dddddddd00000092";
            var present = Planter("present", 92u, shipGuid);
            var inv = RewindSpawnScope.RewindSaveInventory.FromScenarioNode(
                ConfigNode.Parse("SCENARIO\n{\n  name = ParsekScenario\n}\n").GetNode("SCENARIO"), null);
            var world = new List<(uint pid, string guid)> { (92u, shipGuid) };

            ParsekScenario.ReconcileRestoredWorld(
                new List<Recording> { present }, inv, world, world, 1000, null,
                RewindSpawnScope.RestoredWorldContextDiscardReFly, null, null, null);

            Assert.True(PlaybackScopeTracker.OwesFlags("present"));
            Assert.False(PlaybackScopeTracker.IsInReplayScope("present"));
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (discard-refly): flags owed by 1 recording(s), new=1"));
        }

        [Fact]
        public void ReconcileRestoredWorld_ResetsTheAbsentHolder_LatchesThePlan()
        {
            var holder = Ended("holder", TerminalState.Orbiting, 91u, "dddddddd00000000dddddddd00000091");
            Stamp(holder, 91u);
            var orig = Ended("orig", TerminalState.Landed);
            var known = Ended("known", TerminalState.Landed, 99u);
            Stamp(known, 99u);
            var all = new List<Recording> { holder, orig, known };
            var inv = RewindSpawnScope.RewindSaveInventory.FromScenarioNode(
                ConfigNode.Parse("SCENARIO\n{\n  name = ParsekScenario\n  RECORDING_TREE\n  {\n    id = t-known\n" +
                    "    RECORDING\n    {\n      recordingId = known\n    }\n  }\n}\n").GetNode("SCENARIO"), null);
            var saveVessels = new List<(uint pid, string guid)> { (OldStationPid, OldStationGuid) };

            var plan = ParsekScenario.ReconcileRestoredWorld(
                all, inv, saveVessels, saveVessels, 1000, null,
                RewindSpawnScope.RestoredWorldContextDiscardReFly, null, null, null);

            Assert.Equal(2, plan.LatchRecordingIds.Count);
            Assert.False(holder.VesselSpawned);
            Assert.Equal(0u, holder.SpawnedVesselPersistentId);
            Assert.True(known.VesselSpawned);   // known to the save: untouched
            Assert.True(PlaybackScopeTracker.IsInReplayScope("holder"));
            Assert.True(PlaybackScopeTracker.IsInReplayScope("orig"));
            Assert.Single(inv.Vessels);
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (discard-refly): reset spawn state of 'Craft holder' (id=holder) pid=91"));
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (discard-refly): latched 2 of 2 recording(s) into replay scope"));
        }

        [Fact]
        public void ReconcileRestoredWorld_NoInventory_LogsSkip()
        {
            var orig = Ended("orig", TerminalState.Landed);
            var plan = ParsekScenario.ReconcileRestoredWorld(
                new List<Recording> { orig }, null, null, null, 1000, null,
                RewindSpawnScope.RestoredWorldContextReFlyStart, null, null, null);
            Assert.Empty(plan.LatchRecordingIds);
            Assert.False(PlaybackScopeTracker.IsInReplayScope("orig"));
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (refly-start): skipped (no restored save inventory)"));
        }

        [Fact]
        public void PendingRestoredWorldInventory_TakenOnce_OtherContextDropped()
        {
            ParsekScenario.ParkRestoredWorldSaveInventory(
                ConfigNode.Parse("SCENARIO\n{\n  name = ParsekScenario\n}\n").GetNode("SCENARIO"),
                RewindSpawnScope.RestoredWorldContextDiscardReFly, "tree1");
            Assert.Null(RewindContext.TakePendingRestoredWorldInventory(
                RewindSpawnScope.RestoredWorldContextReFlyStart, out string exempt));
            Assert.Null(exempt);
            Assert.Contains(logLines, l => l.Contains("TakePendingRestoredWorldInventory: dropped an inventory parked for discard-refly"));

            ParsekScenario.ParkRestoredWorldSaveInventory(
                ConfigNode.Parse("SCENARIO\n{\n  name = ParsekScenario\n}\n").GetNode("SCENARIO"),
                RewindSpawnScope.RestoredWorldContextDiscardReFly, "tree1");
            var inv = RewindContext.TakePendingRestoredWorldInventory(
                RewindSpawnScope.RestoredWorldContextDiscardReFly, out exempt);
            Assert.NotNull(inv);
            Assert.True(inv.HasParsekScenario);
            Assert.Equal("tree1", exempt);
            Assert.Null(RewindContext.TakePendingRestoredWorldInventory(
                RewindSpawnScope.RestoredWorldContextDiscardReFly, out _));

            ParsekScenario.ParkRestoredWorldSaveInventory(null, RewindSpawnScope.RestoredWorldContextReFlyStart, null);
            var none = RewindContext.TakePendingRestoredWorldInventory(RewindSpawnScope.RestoredWorldContextReFlyStart, out _);
            Assert.False(none.HasParsekScenario);
        }

        [Fact]
        public void Inventory_ChainKeys_FromTreesAndScenarioNode()
        {
            ConfigNode scenario = ConfigNode.Parse(
                "SCENARIO\n{\n  name = ParsekScenario\n" +
                "  RECORDING_TREE\n  {\n    id = t1\n" +
                "    RECORDING\n    {\n      recordingId = r1\n      chainId = c1\n      vesselPersistentId = 55\n    }\n" +
                "    RECORDING\n    {\n      recordingId = r2\n      treeId = t9\n      chainId = c2\n      vesselPersistentId = 56\n    }\n" +
                "    RECORDING\n    {\n      recordingId = r3\n    }\n  }\n}\n").GetNode("SCENARIO");
            var inv = RewindSpawnScope.RewindSaveInventory.FromScenarioNode(
                scenario, new[] { (7u, "5493223f-e49b-42b1-8199-8849a9a2aefa") });
            Assert.True(inv.HasParsekScenario);
            Assert.Equal(3, inv.KnownRecordingIds.Count);
            Assert.Equal(2, inv.KnownChainKeys.Count);
            Assert.True(inv.KnowsChainOf(new Recording { TreeId = "t1", ChainId = "c1", VesselPersistentId = 55u }));
            Assert.True(inv.KnowsChainOf(new Recording { TreeId = "t9", ChainId = "c2", VesselPersistentId = 56u }));
            Assert.False(inv.KnowsChainOf(new Recording { TreeId = "t1", ChainId = "c1", VesselPersistentId = 57u }));
            Assert.False(inv.KnowsChainOf(new Recording { TreeId = "t1" }));
            Assert.Equal((7u, "5493223fe49b42b181998849a9a2aefa"), inv.Vessels[0]);
            Assert.Null(RewindSpawnScope.RewindSaveInventory.ChainKey("t", null, 1u));

            var none = RewindSpawnScope.RewindSaveInventory.FromScenarioNode(null, null);
            Assert.False(none.HasParsekScenario);
        }

        // ---- IsEndSpawnRefusedRegardless / chain members ----

        [Fact]
        public void IsEndSpawnRefusedRegardless_EachGate()
        {
            var empty = new List<Recording>();
            string reason;

            var superseded = Rec("a", "A", "t", 0, 1, 1u);
            superseded.TerminalStateValue = TerminalState.Landed;
            superseded.TerminalSpawnSupersededByRecordingId = "b";
            Assert.True(RewindSpawnScope.IsEndSpawnRefusedRegardless(superseded, empty, out reason));
            Assert.Equal("terminal spawn superseded", reason);

            var branch = Rec("a", "A", "t", 0, 1, 1u);
            branch.TerminalStateValue = TerminalState.Landed;
            branch.ChainBranch = 1;
            Assert.True(RewindSpawnScope.IsEndSpawnRefusedRegardless(branch, empty, out reason));
            Assert.Equal("chain branch", reason);

            var boarded = Rec("a", "A", "t", 0, 1, 1u);
            boarded.TerminalStateValue = TerminalState.Boarded;
            Assert.True(RewindSpawnScope.IsEndSpawnRefusedRegardless(boarded, empty, out reason));
            Assert.Equal("terminal Boarded", reason);

            var parent = Rec("p", "A", "t", 0, 1, 5u);
            parent.ChildBranchPointId = "bp";
            var child = Rec("c", "A", "t", 1, 2, 5u);
            child.ParentBranchPointId = "bp";
            Assert.True(RewindSpawnScope.IsEndSpawnRefusedRegardless(
                parent, new List<Recording> { parent, child }, out reason));
            Assert.Equal("non-leaf", reason);

            var landed = Rec("a", "A", "t", 0, 1, 1u);
            landed.TerminalStateValue = TerminalState.Landed;
            Assert.False(RewindSpawnScope.IsEndSpawnRefusedRegardless(landed, empty, out reason));
            var unfinalized = Rec("a", "A", "t", 0, 1, 1u);
            Assert.False(RewindSpawnScope.IsEndSpawnRefusedRegardless(unfinalized, empty, out reason));
        }

        [Fact]
        public void LatchHistoricalChainMembers_SkipsReplayingAndOtherTrees()
        {
            var head = Rec("head", "L", "t", 100, 200, 80u, null, "c", 0);
            Stamp(head, 80u);
            var mid = Rec("mid", "L", "t", 200, 300, 80u, null, "c", 1);
            var tipReplays = Rec("tip", "L", "t", 5000, 6000, 80u, null, "c", 2);
            var otherTree = Rec("other", "L", "t2", 150, 250, 80u, null, "c", 1);
            var branch = Rec("branch", "L", "t", 150, 250, 81u, null, "c", 1);
            branch.ChainBranch = 1;
            var latch = new HashSet<string>();
            int added = RewindSpawnScope.LatchHistoricalChainMembers(
                head, new List<Recording> { head, mid, tipReplays, otherTree, branch }, 1000, null, latch);
            Assert.Equal(1, added);
            Assert.Contains("mid", latch);
            Assert.DoesNotContain("tip", latch);
            Assert.DoesNotContain("other", latch);
            Assert.DoesNotContain("branch", latch);
        }

        // ---- Review follow-ups: the resumed spawn, the original's spawn state, the wiring ----

        [Fact]
        public void ResumedSpawnedVesselTheSaveHolds_IsPresent_ThroughTheLinkRows()
        {
            // A resumed Parsek spawn: the recording reads as an adoption stamp (spawned pid ==
            // recorded pid) while the vessel carries the spawn's fresh guid, linked to the
            // recording's guid by a link row.
            const string recordedGuid = "eeeeeeee00000000eeeeeeee00000001";
            const string spawnGuid = "eeeeeeee00000000eeeeeeee00000002";
            var rec = Ended("resumed", TerminalState.Landed, 500u, recordedGuid);
            Stamp(rec, 500u);
            var inv = Inventory(true);
            inv.Vessels.Add((500u, spawnGuid));

            Func<string, string, bool> saved = VesselLaunchIdentity.GuidLinkRule;
            try
            {
                VesselLaunchIdentity.GuidLinkRule = null;
                Assert.False(RewindSpawnScope.SaveHoldsVesselOf(inv, rec));
                Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.MaterializeSpawnedHolder, Classify(rec, inv, out _));

                VesselLaunchIdentity.GuidLinkRule = (live, recorded) =>
                    VesselLaunchIdentity.NormalizeGuid(live) == spawnGuid
                    && VesselLaunchIdentity.NormalizeGuid(recorded) == recordedGuid;
                Assert.True(RewindSpawnScope.SaveHoldsVesselOf(inv, rec));
                Assert.Equal(RewindSpawnScope.UnknownHistoryVerdict.SkippedPresent, Classify(rec, inv, out _));
            }
            finally
            {
                VesselLaunchIdentity.GuidLinkRule = saved;
            }
        }

        [Fact]
        public void ReconcileRestoredWorld_ResetsTheOriginalsSpawnState()
        {
            // An original (no spawn claim) that spawned or was abandoned earlier in the session:
            // the rewind-point loads have no blanket playback reset, so without this its end
            // spawn would read "already spawned" / "abandoned" and never run.
            var spawned = Ended("spawned", TerminalState.Landed);
            spawned.VesselSpawned = true;
            spawned.SpawnAttempts = 2;
            var abandoned = Ended("abandoned", TerminalState.Orbiting, 91u);
            abandoned.SpawnAbandoned = true;
            var untouched = Ended("clean", TerminalState.Landed, 92u);
            var inv = RewindSpawnScope.RewindSaveInventory.FromScenarioNode(
                ConfigNode.Parse("SCENARIO\n{\n  name = ParsekScenario\n}\n").GetNode("SCENARIO"), null);

            var plan = ParsekScenario.ReconcileRestoredWorld(
                new List<Recording> { spawned, abandoned, untouched }, inv, null, null, 1000, null,
                RewindSpawnScope.RestoredWorldContextReFlyStart, null, null, null);

            Assert.Equal(3, plan.MaterializedOriginalIds.Count);
            Assert.False(spawned.VesselSpawned);
            Assert.Equal(0, spawned.SpawnAttempts);
            Assert.False(abandoned.SpawnAbandoned);
            Assert.Contains(logLines, l => l.Contains("Restored-world reconcile (refly-start): reset spawn state of 'Craft spawned' (id=spawned) pid=0 spawned=True"));
            Assert.Contains(logLines, l => l.Contains("reset spawn state of 'Craft abandoned'") && l.Contains("abandoned=True"));
            Assert.DoesNotContain(logLines, l => l.Contains("reset spawn state of 'Craft clean'"));
            Assert.False(ParsekScenario.HasTransientSpawnState(untouched));
            Assert.False(ParsekScenario.HasTransientSpawnState(null));
        }

        private static string ReadParsekSource(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            var all = new List<string> { root, "Source", "Parsek" };
            all.AddRange(parts);
            return SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(Path.Combine(all.ToArray())));
        }

        private static string MethodBodyOf(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "signature not found: " + signature);
            int brace = source.IndexOf('{', start);
            int depth = 0;
            for (int i = brace; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(brace, i - brace + 1);
            }
            throw new InvalidOperationException("unbalanced body: " + signature);
        }

        private static void AssertInOrder(string body, params string[] tokens)
        {
            int last = -1;
            foreach (string token in tokens)
            {
                int at = body.IndexOf(token, last + 1, StringComparison.Ordinal);
                Assert.True(at > last, "expected '" + token + "' after the previous step");
                Assert.Equal(-1, body.IndexOf(token, at + 1, StringComparison.Ordinal));
                last = at;
            }
        }

        [Fact]
        public void Wiring_ReFlyStart_ParksAtOnLoad_ReconcilesAfterTheMarkerWrite_BeforeTheHold()
        {
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.RewindLoad.cs"),
                    "private static void DispatchRewindPostLoadIfPending("),
                "ParkRestoredWorldSaveInventory(",
                "RewindSpawnScope.RestoredWorldContextReFlyStart",
                "RewindInvoker.ConsumePostLoad(loadedScenarioNode)");
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Rewind", "RewindInvoker.StripActivate.cs"),
                    "private static void RunStripActivateMarker("),
                "AtomicMarkerWrite(rp, selected, stripResult, sessionId)",
                "ParsekScenario.ReconcileRestoredWorldAtReFlyStart(",
                "HoldResurrectedVesselsWithCommittedFuture(stripResult, retireCutoffUT, sessionId)",
                "BuildInvokeHoldExcludedPids(stripResult)",
                "ParsekScenario.ApplyRestoredWorldStaleVessels(",
                "liveWorld: true",
                "ParsekScenario.ApplyUnrecordedWorldVessels(",
                "RecalculateLedgerAfterInvokeLoad(retireCutoffUT, RewindInvokeContext.ReadbackPreRewind)");
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Rewind", "RewindInvoker.StripActivate.cs"),
                    "private static void RecalculateLedgerAfterInvokeLoad("),
                "LedgerOrchestrator.RecalculateAndPatch(");
        }

        [Fact]
        public void Wiring_PlainRewind_StaleWorldAfterTheHold_BeforeTheCrewRescueAndRecalc()
        {
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.RewindLoad.cs"),
                    "private void HandleRewindOnLoad("),
                "HandleRewindOnLoadPhaseStripFutureVessels();",
                "ApplyRewindVesselHolds(RewindContext.RewindAdjustedUT);",
                "RemoveWaitingShipsTheHoldMissed(",
                "ApplyRestoredWorldStaleVessels(",
                "ApplyUnrecordedWorldVessels(",
                "ReconcileSpawnStateAfterStrip(",
                "CrewReservationManager.RescueOrphanedCrew(");
        }

        [Fact]
        public void Wiring_StaleWorld_RescuedKerbalsLeaveTheirPods_AfterTheRemovals()
        {
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.RewindVesselHold.cs"),
                    "internal static int ApplyRestoredWorldStaleVessels("),
                "ApplyStaleWorldPlan(plan,",
                "return removed + ApplyStaleRescues(");
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.RewindVesselHold.cs"),
                    "private static int ApplyStaleRescues("),
                "RewindSpawnScope.ResolveStaleRescues(",
                "proto.vesselType == VesselType.EVA",
                "ClaimedVesselRemoval.Remove(",
                "ClaimedVesselRemoval.ReleaseRescuedCrew(");
        }

        [Fact]
        public void Wiring_DiscardReFly_ParksAfterTheLoad_BeforeTheSplice_ReconcilesBeforeTheHold_StaleAfter()
        {
            AssertInOrder(
                MethodBodyOf(ReadParsekSource("Rewind", "RevertInterceptor.cs"),
                    "internal static void DiscardReFlyHandler("),
                "TryLoadGameAndAssign(staged, rpId, sessionId)",
                "ParsekScenario.ParkRestoredWorldSaveInventory(",
                "RewindSpawnScope.RestoredWorldContextDiscardReFly",
                "WriteRewindPointGameAsPersistent(");
            string hold = MethodBodyOf(ReadParsekSource("Controllers", "ParsekScenario.RewindVesselHold.cs"),
                "private void ApplyDiscardReFlyVesselHolds(");
            // The reconcile latches a recording still under way at the landing before the hold
            // (which only takes a vessel whose use replays); the stale-world pass runs after the
            // hold, and the crew rescue after both.
            AssertInOrder(hold,
                "List<(uint pid, string guid)> landedVessels",
                "ReconcileRestoredWorldAfterDiscardReFly(landedVessels, cutoffUT)",
                "ApplyRewindVesselHolds(cutoffUT, RewindHoldSourceDiscardReFly)",
                "ApplyRestoredWorldStaleVessels(",
                "ApplyUnrecordedWorldVessels(",
                "ApplyRestoredWorldCarry(RewindSpawnScope.RestoredWorldContextDiscardReFly)",
                "CrewReservationManager.RescueOrphanedCrew(");
            // The stale-world pass runs whether or not anything was held: no early return after the hold.
            int afterHold = hold.IndexOf("ApplyRewindVesselHolds(cutoffUT", StringComparison.Ordinal);
            Assert.Equal(-1, hold.IndexOf("return;", afterHold, StringComparison.Ordinal));
        }

        // ---- The inventory reader ----

        [Fact]
        public void Inventory_ScenarioNodeName_IsTheScenarioTypeName()
        {
            // The reader matches the SCENARIO by a literal (a nameof would put the plain data
            // type in the architecture type knot); a rename of the scenario type reds here.
            Assert.Equal(nameof(ParsekScenario), RewindSpawnScope.RewindSaveInventory.ParsekScenarioNodeName);
        }

        [Fact]
        public void Inventory_Read_VesselsGuidsAndRecordingIds()
        {
            ConfigNode game = ConfigNode.Parse(
                "GAME\n{\n" +
                "  SCENARIO\n  {\n    name = SomethingElse\n    RECORDING\n    {\n      recordingId = notParsek\n    }\n  }\n" +
                "  SCENARIO\n  {\n    name = ParsekScenario\n" +
                "    RECORDING_TREE\n    {\n      id = t1\n      RECORDING\n      {\n        recordingId = r1\n      }\n" +
                "      RECORDING\n      {\n        recordingId = r2\n      }\n    }\n" +
                "    RECORDING\n    {\n      recordingId = standalone\n    }\n  }\n" +
                "  FLIGHTSTATE\n  {\n" +
                "    VESSEL\n    {\n      persistentId = 42\n      pid = 5493223f-e49b-42b1-8199-8849a9a2aefa\n    }\n" +
                "    VESSEL\n    {\n      persistentId = notanumber\n    }\n" +
                "    VESSEL\n    {\n      persistentId = 43\n    }\n  }\n}\n").GetNode("GAME");
            var inv = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            Assert.True(inv.HasParsekScenario);
            Assert.True(inv.KnowsRecording("r1"));
            Assert.True(inv.KnowsRecording("r2"));
            Assert.True(inv.KnowsRecording("standalone"));
            Assert.False(inv.KnowsRecording("notParsek"));
            Assert.Equal(2, inv.Vessels.Count);
            Assert.Equal((42u, "5493223fe49b42b181998849a9a2aefa"), inv.Vessels[0]);
            Assert.Equal((43u, (string)null), inv.Vessels[1]);

            var none = RewindSpawnScope.RewindSaveInventory.Read(null, null);
            Assert.False(none.HasParsekScenario);
            Assert.Empty(none.Vessels);
        }

        // ---- The latch ----

        [Fact]
        public void LatchForRewindMaterialize_CountsNewOnly_LeavesSeenBeforeAlone()
        {
            PlaybackScopeTracker.NotePlayhead("already", 10.0, 100.0);
            int n = PlaybackScopeTracker.LatchForRewindMaterialize(new[] { "a", "already", null, "", "a" });
            Assert.Equal(1, n);
            Assert.True(PlaybackScopeTracker.IsInReplayScope("a"));
            Assert.False(PlaybackScopeTracker.WasPlayheadSeenBeforeActivation("a"));
            Assert.Equal(0, PlaybackScopeTracker.LatchForRewindMaterialize(null));
        }

        [Fact]
        public void LatchRewindMaterializedHistory_NothingPlanned_LogsNothing()
        {
            Assert.Equal(0, ParsekScenario.LatchRewindMaterializedHistory(null));
            Assert.Equal(0, ParsekScenario.LatchRewindMaterializedHistory(new HashSet<string>()));
            Assert.DoesNotContain(logLines, l => l.Contains("rewind materialize latched"));
        }
    }
}
