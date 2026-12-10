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
            Assert.Contains(logLines, l => l.Contains("[Rewind]") && l.Contains("Rewind materialize plan:")
                && l.Contains("keptPresent=1") && l.Contains("materializedHolders=2")
                && l.Contains("companionsLatched=1"));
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
            Assert.Contains(logLines, l => l.Contains("Rewind materialize plan: skipped (rewind save has no Parsek scenario)"));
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

        // ---- ClassifyCompanion / IsEndSpawnRefusedRegardless ----

        [Fact]
        public void ClassifyCompanion_FlagPlanterThatBoarded_Latched()
        {
            var kerbal = Rec("k", "Bill Kerman", "t", 100, 200, MinmusKerbalPid);
            kerbal.TerminalStateValue = TerminalState.Boarded;
            kerbal.FlagEvents.Add(Flag("Minmus Hills", 150));
            var all = new List<Recording> { kerbal };
            Assert.Equal(RewindSpawnScope.CompanionVerdict.Latch,
                RewindSpawnScope.ClassifyCompanion(kerbal, all, 1000, Inventory(true), null, out string reason));
            Assert.Contains("ended+flags", reason);
            Assert.Contains("terminal Boarded", reason);
        }

        [Fact]
        public void ClassifyCompanion_Mirrors()
        {
            var inv = Inventory(true, "known");
            var kerbal = Rec("k", "Bill Kerman", "t", 100, 200, MinmusKerbalPid);
            kerbal.TerminalStateValue = TerminalState.Boarded;
            kerbal.FlagEvents.Add(Flag("Minmus Hills", 150));
            var all = new List<Recording> { kerbal };

            // Replays anyway (the landing UT is before its start).
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(kerbal, all, 50, inv, null, out _));
            // Known to the save: its flags are the save's own.
            var known = Rec("known", "Val Kerman", "t", 100, 200, 77u);
            known.TerminalStateValue = TerminalState.Boarded;
            known.FlagEvents.Add(Flag("Old Flag", 150));
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(known, all, 1000, inv, null, out _));
            // Inactive.
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(kerbal, all, 1000, inv, new HashSet<string> { "k" }, out _));
            // Ended with nothing left to show.
            var plain = Rec("plain", "Debris", "t", 100, 200, 78u);
            plain.TerminalStateValue = TerminalState.Destroyed;
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(plain, all, 1000, inv, null, out _));
            // A holder is decided by the holder rule.
            var holder = Holder();
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(holder, all, 1000, inv, null, out _));
            // Its vessel is in the save.
            var present = Rec("present", "Probodobodyne Station", "t", 100, 2000, OldStationPid, OldStationGuid);
            present.TerminalStateValue = TerminalState.Docked;
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(present, all, 1000, inv, null, out _));
            // No inventory.
            Assert.Equal(RewindSpawnScope.CompanionVerdict.NotCandidate,
                RewindSpawnScope.ClassifyCompanion(kerbal, all, 1000, null, null, out _));
        }

        [Fact]
        public void ClassifyCompanion_SpawnableWithoutClaim_IsSpawnRisk()
        {
            // A spawnable leaf with no spawn claim: its vessel may have died after its end. A
            // latch would spawn it again, so it is left alone.
            var leaf = Rec("leaf", "Rover", "t", 100, 2000, 79u);
            leaf.TerminalStateValue = TerminalState.Landed;
            var all = new List<Recording> { leaf };
            Assert.Equal(RewindSpawnScope.CompanionVerdict.SpawnRisk,
                RewindSpawnScope.ClassifyCompanion(leaf, all, 1000, Inventory(true), null, out string reason));
            Assert.Equal("end spawn not refused without a claim", reason);
        }

        [Fact]
        public void ClassifyCompanion_UnderWayMidChain_Latched()
        {
            var head = Rec("head", "Lander", "t", 100, 2000, 80u, null, "c", 0);
            var tip = Rec("tip", "Lander", "t", 2000, 3000, 80u, null, "c", 1);
            tip.TerminalStateValue = TerminalState.Landed;
            var all = new List<Recording> { head, tip };
            Assert.Equal(RewindSpawnScope.CompanionVerdict.Latch,
                RewindSpawnScope.ClassifyCompanion(head, all, 1000, Inventory(true), null, out string reason));
            Assert.Contains("under-way", reason);
            Assert.Contains("chain mid-segment", reason);
        }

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
