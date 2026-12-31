using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// RESPAWN-DUP-SAVE-STAMP: a plain rewind to a launch save that already holds a recording's
    /// end-spawned vessel, while memory stamps that recording with a LATER spawn of the same
    /// vessel (a respawn after an earlier rewind or load), left the save's copy in the world and
    /// then spawned the recording's end vessel again: two copies. Evidence shape: the 2026-12-12
    /// Steam play test (build 4eb153059e), Rewind-to-Launch to parsek_rw_1eaa35 (Minmus 9, save
    /// UT 27756239.56, landing 27756224.6): 'Mun 5 - SPL' #146 (memory stamp 1602102498, save
    /// stamp 1644947707) and 'Mun 6 - SPL' #158 (memory 2907308785, save 4130271533), both
    /// latched in replay scope by this session's earlier play, both spawned again at the Space
    /// Center beside the kept copies (15 m de-overlap nudge).
    /// </summary>
    [Collection("Sequential")]
    public class RewindSaveStampRespawnDedupTests : IDisposable
    {
        private const double SaveUT = 27756239.559994645;
        private const double AdjustedUT = SaveUT - RecordingStore.RewindToLaunchLeadTimeSeconds;

        // Mun 5 - SPL #146 (tree 065b796e, chain 59b18384 index 5).
        private const string Mun5Id = "90436c5057864ee7b77ff1d2544e7355";
        private const string Mun5Guid = "44688e33f810440f96b3bdc28f0070f2";
        private const uint Mun5MemoryStamp = 1602102498u;
        private const uint Mun5SaveStamp = 1644947707u;
        private const string Mun5SaveVesselGuid = "1d323289e8834e9a93c64dd22b4d16ab";

        // Mun 6 - SPL #158 (tree 3622d06e, chain e9e710dd index 8).
        private const string Mun6Id = "d62a311fbf384b5a8580b2e0d2443127";
        private const string Mun6Guid = "4cc1628adf164c85a3af8e3e843937d1";
        private const uint Mun6MemoryStamp = 2907308785u;
        private const uint Mun6SaveStamp = 4130271533u;
        private const string Mun6SaveVesselGuid = "d1eff879b1b04a8ca6be60f54069045c";

        // Both landers fly the same craft-baked vessel pid.
        private const uint CraftPid = 2689626284u;

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public RewindSaveStampRespawnDedupTests()
        {
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rssd_" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private static Recording Rec(
            string id, string name, string treeId, double startUT, double endUT,
            uint vesselPid, string guid, string chainId, int chainIndex)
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
                TerminalStateValue = TerminalState.Landed,
            };
        }

        private static void Commit(string treeId, string treeName, Recording rec)
        {
            var tree = new RecordingTree { Id = treeId, TreeName = treeName, RootRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
        }

        /// <summary>Memory at the 12:10:22 rewind: each tip stamped with today's respawn.</summary>
        private (Recording mun5, Recording mun6) BuildPlayTestShape(bool latched = true)
        {
            var mun5 = Rec(Mun5Id, "Mun 5 - SPL", "065b796eaa4a4c66ac30a1d448410bc9",
                27736607.589045171, 27738060.370350681, CraftPid, Mun5Guid, "59b18384705e457d921321b875bf71bb", 5);
            mun5.SpawnedVesselPersistentId = Mun5MemoryStamp;
            mun5.VesselSpawned = true;
            Commit(mun5.TreeId, "Mun 5", mun5);

            var mun6 = Rec(Mun6Id, "Mun 6 - SPL", "3622d06e89f7405bb1cd715edc68e164",
                1349243.1972309705, 1442000.7808296906, CraftPid, Mun6Guid, "e9e710dd0f3e47c3a8186a51a08d15c8", 8);
            mun6.SpawnedVesselPersistentId = Mun6MemoryStamp;
            mun6.VesselSpawned = true;
            Commit(mun6.TreeId, "Mun 6", mun6);

            if (latched)
            {
                // Both played earlier in the session (Mun 6 spawned at 11:33:45, Mun 5 at
                // 11:53:15), so both are latched in replay scope.
                PlaybackScopeTracker.NotePlayhead(Mun5Id, 25919263.2, mun5.ExplicitStartUT);
                PlaybackScopeTracker.NotePlayhead(Mun6Id, 1000000.0, mun6.ExplicitStartUT);
            }
            return (mun5, mun6);
        }

        private static string RecordingNode(
            string id, string name, string treeId, uint vesselPid, string guid, string chainId, int chainIndex,
            uint spawnedPid)
        {
            var ic = CultureInfo.InvariantCulture;
            return
                "      RECORDING\n      {\n" +
                "        recordingId = " + id + "\n" +
                "        vesselName = " + name + "\n" +
                "        treeId = " + treeId + "\n" +
                "        vesselPersistentId = " + vesselPid.ToString(ic) + "\n" +
                "        recordedVesselGuid = " + guid + "\n" +
                "        chainId = " + chainId + "\n" +
                "        chainIndex = " + chainIndex.ToString(ic) + "\n" +
                (spawnedPid != 0 ? "        spawnedPid = " + spawnedPid.ToString(ic) + "\n" : "") +
                "      }\n";
        }

        private static string VesselNode(string name, uint pid, string guid)
        {
            return "    VESSEL\n    {\n" +
                (guid != null ? "      pid = " + guid + "\n" : "") +
                "      persistentId = " + pid.ToString(CultureInfo.InvariantCulture) + "\n" +
                "      name = " + name + "\n    }\n";
        }

        /// <summary>
        /// The rewind save shape: FLIGHTSTATE with the Minmus 9 pad vessel (the owner), a flag
        /// and yesterday's two landers, and the Parsek scenario whose recordings stamp those landers.
        /// </summary>
        private string WriteRewindSave(uint mun5SaveStamp = Mun5SaveStamp, uint mun6SaveStamp = Mun6SaveStamp,
            string extraVessels = "")
        {
            string content =
                "GAME\n{\n" +
                "  FLIGHTSTATE\n  {\n" +
                "    UT = " + SaveUT.ToString("R", CultureInfo.InvariantCulture) + "\n" +
                VesselNode("Minmus 9 - CL", 3259457465u, "aaaa1111aaaa1111aaaa1111aaaa1111") +
                VesselNode("Minmus Hills", 4294117242u, null) +
                VesselNode("Mun 5 - SPL", Mun5SaveStamp, Mun5SaveVesselGuid) +
                VesselNode("Mun 6 - SPL", Mun6SaveStamp, Mun6SaveVesselGuid) +
                extraVessels +
                "  }\n" +
                "  SCENARIO\n  {\n    name = ParsekScenario\n" +
                "    RECORDING_TREE\n    {\n      id = 065b796eaa4a4c66ac30a1d448410bc9\n" +
                RecordingNode(Mun5Id, "Mun 5 - SPL", "065b796eaa4a4c66ac30a1d448410bc9", CraftPid, Mun5Guid,
                    "59b18384705e457d921321b875bf71bb", 5, mun5SaveStamp) +
                "    }\n" +
                "    RECORDING_TREE\n    {\n      id = 3622d06e89f7405bb1cd715edc68e164\n" +
                RecordingNode(Mun6Id, "Mun 6 - SPL", "3622d06e89f7405bb1cd715edc68e164", CraftPid, Mun6Guid,
                    "e9e710dd0f3e47c3a8186a51a08d15c8", 8, mun6SaveStamp) +
                "    }\n" +
                "  }\n" +
                "}\n";
            string path = Path.Combine(tempDir, "parsek_rw_1eaa35.sfs");
            File.WriteAllText(path, content);
            return path;
        }

        private static List<uint> SavePids(string sfs)
        {
            ConfigNode root = ConfigNode.Load(sfs);
            ConfigNode game = root.HasNode("GAME") ? root.GetNode("GAME") : root;
            var pids = new List<uint>();
            foreach (var v in game.GetNode("FLIGHTSTATE").GetNodes("VESSEL"))
                pids.Add(uint.Parse(v.GetValue("persistentId"), CultureInfo.InvariantCulture));
            return pids;
        }

        private static void PreProcess(string sfs)
        {
            RewindLauncher.PreProcessRewindSave(
                sfs, new HashSet<string> { "Minmus 9 - CL" },
                RewindSpawnScope.ResolveRewindStripSpawnedPids,
                RecordingStore.RewindToLaunchLeadTimeSeconds);
        }

        // ---- The repro: the play test's rewind over the real shapes ----

        [Fact]
        public void PlayTestShape_RewindStripsTheSavesEarlierSpawnOfEachReplayingLander()
        {
            var shape = BuildPlayTestShape();
            string sfs = WriteRewindSave();

            PreProcess(sfs);

            // On 4eb153059e both landers stayed in the save (the memory stamps name vessels the
            // save does not hold) and the end spawns made second copies.
            List<uint> pids = SavePids(sfs);
            Assert.DoesNotContain(Mun5SaveStamp, pids);
            Assert.DoesNotContain(Mun6SaveStamp, pids);
            Assert.DoesNotContain(3259457465u, pids); // the owner, stripped by name
            Assert.Contains(4294117242u, pids); // the flag: nothing else touched
            Assert.DoesNotContain(Mun5SaveStamp, RewindContext.RewindQuicksaveVesselPids ?? new HashSet<uint>());
            Assert.DoesNotContain(Mun6SaveStamp, RewindContext.RewindQuicksaveVesselPids ?? new HashSet<uint>());

            // The reset leaves each lander's end spawn to run once (no copy left to duplicate).
            RewindLauncher.ResetAllPlaybackState(RewindContext.RewindHistoricalSpawnKeepRecordingIds);
            Assert.False(shape.mun5.VesselSpawned);
            Assert.False(shape.mun6.VesselSpawned);

            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("strip earlier spawn pid=" + Mun5SaveStamp + " of 'Mun 5 - SPL' (id=" + Mun5Id + ")")
                && l.Contains("memory stamp pid=" + Mun5MemoryStamp) && l.Contains("via holder-replays"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]")
                && l.Contains("strip earlier spawn pid=" + Mun6SaveStamp + " of 'Mun 6 - SPL'"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]") && l.Contains("Rewind strip scope: adjustedUT=")
                && l.Contains("saveStampStripPids=2"));
            Assert.Contains(logLines, l => l.Contains("[Rewind]") && l.Contains("Rewind strip scope save stamps:")
                && l.Contains("examined=2") && l.Contains("stripped=2"));
            Assert.Contains(logLines, l => l.Contains("SetRewindSaveInventory:") && l.Contains("savedSpawnStamps=2"));
        }

        [Fact]
        public void PlayTestShape_ScopeAddsSaveStampsToStripPids()
        {
            BuildPlayTestShape();
            string sfs = WriteRewindSave();
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            Assert.Equal((Mun5SaveStamp, CraftPid), inventory.SavedSpawnStamps[Mun5Id]);
            Assert.Equal((Mun6SaveStamp, CraftPid), inventory.SavedSpawnStamps[Mun6Id]);

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            Assert.Contains(Mun5MemoryStamp, scope.StripPids);
            Assert.Contains(Mun6MemoryStamp, scope.StripPids);
            Assert.Contains(Mun5SaveStamp, scope.StripPids);
            Assert.Contains(Mun6SaveStamp, scope.StripPids);
            Assert.Equal(new HashSet<uint> { Mun5SaveStamp, Mun6SaveStamp }, scope.SaveStampStripPids);
            Assert.Empty(scope.KeptPids);
        }

        // ---- Mirror direction: where the save's copy must stay ----

        [Fact]
        public void HolderDoesNotReplay_SavesEarlierSpawnKeptAsHistory()
        {
            // Not latched: both landers are committed history behind the landing UT, nothing
            // spawns them again, so the save's copies are the only copies and stay.
            BuildPlayTestShape(latched: false);
            string sfs = WriteRewindSave();

            PreProcess(sfs);

            List<uint> pids = SavePids(sfs);
            Assert.Contains(Mun5SaveStamp, pids);
            Assert.Contains(Mun6SaveStamp, pids);
            Assert.Contains(logLines, l => l.Contains("keep earlier spawn pid=" + Mun5SaveStamp));
            Assert.Contains(logLines, l => l.Contains("saveStampStripPids=0"));
        }

        // The kept copy's recording forgets it: memory's later spawn pid names nothing in the save,
        // so the reconcile clears it and nothing stamps the save's pid again. The player then
        // recovers (or terminates) the kept lander.
        [Theory]
        [InlineData(GameActionType.VesselRecovered)]
        [InlineData(GameActionType.VesselTerminated)]
        public void KeptEarlierSpawn_RecoveredOrTerminatedAfterTheRewind_WritesTheRowOfItsFlight(GameActionType type)
        {
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            try
            {
                var shape = BuildPlayTestShape(latched: false);
                Assert.True(VesselNameStore.AddLink(Mun5SaveVesselGuid, Mun5Guid, VesselIdentityLinkKind.Spawn, "spawn"));
                string sfs = WriteRewindSave();

                PreProcess(sfs);
                RewindLauncher.ResetAllPlaybackState(RewindContext.RewindHistoricalSpawnKeepRecordingIds);
                ParsekScenario.ReconcileSpawnStateAfterStrip(
                    new List<(uint pid, string guid)>
                    {
                        (Mun5SaveStamp, Mun5SaveVesselGuid), (Mun6SaveStamp, Mun6SaveVesselGuid)
                    }, RecordingStore.CommittedRecordings);

                Assert.Contains(Mun5SaveStamp, SavePids(sfs));
                Assert.Equal(0u, shape.mun5.SpawnedVesselPersistentId);

                double ut = SaveUT + 5000.0;
                int written = type == GameActionType.VesselRecovered
                    ? LedgerOrchestrator.OnRealVesselRecovered(ut, Mun5SaveStamp, Mun5SaveVesselGuid, "Mun 5 - SPL")
                    : LedgerOrchestrator.OnRealVesselTerminated(ut, Mun5SaveStamp, Mun5SaveVesselGuid, "Mun 5 - SPL");

                Assert.Equal(1, written);
                Assert.Contains(Ledger.Actions, a => a.Type == type && a.RecordingId == Mun5Id && a.UT == ut);
                Assert.DoesNotContain(Ledger.Actions, a => a.RecordingId == Mun6Id);
            }
            finally
            {
                LedgerOrchestrator.ResetForTesting();
                KspStatePatcher.ResetForTesting();
            }
        }

        [Fact]
        public void SaveStampEqualsMemoryStamp_DecidedByMemoryPassOnly()
        {
            var shape = BuildPlayTestShape();
            shape.mun5.SpawnedVesselPersistentId = Mun5SaveStamp;
            shape.mun6.SpawnedVesselPersistentId = Mun6SaveStamp;
            string sfs = WriteRewindSave();
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            // The pre-fix behaviour for matching stamps: stripped by the memory pass.
            Assert.Contains(Mun5SaveStamp, scope.StripPids);
            Assert.Contains(Mun6SaveStamp, scope.StripPids);
            Assert.Empty(scope.SaveStampStripPids);
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope save stamps:") && l.Contains("sameAsMemory=2"));
        }

        [Fact]
        public void SaveStampNamesVesselTheSaveLacks_NoOp()
        {
            BuildPlayTestShape();
            string sfs = WriteRewindSave(mun5SaveStamp: 111u, mun6SaveStamp: 222u);
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            Assert.Empty(scope.SaveStampStripPids);
            Assert.DoesNotContain(111u, scope.StripPids);
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope save stamps:") && l.Contains("notInSave=2"));
        }

        [Fact]
        public void MemoryStampCleared_SaveStampStillStrippedForReplayingHolder()
        {
            // An earlier plain rewind's playback reset (RewindLauncher.ResetRecordingPlaybackFields)
            // zeroes the stamp of every holder outside the keep set, and the end spawn has not run
            // again yet: memory has no stamp while the save still stamps the copy it holds. The
            // vessel was neither recovered nor terminated (no ledger row, see the two cells below),
            // so the end spawn runs on the replay: the memory pass skips the holder, the save
            // pass strips.
            var shape = BuildPlayTestShape();
            shape.mun5.SpawnedVesselPersistentId = 0;
            shape.mun5.VesselSpawned = false;
            string sfs = WriteRewindSave();
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            Assert.Contains(Mun5SaveStamp, scope.SaveStampStripPids);
            Assert.Contains(logLines, l => l.Contains("strip earlier spawn pid=" + Mun5SaveStamp)
                && l.Contains("memory stamp pid=0"));
        }

        // Review item 1: the player recovered (or terminated) the save's copy, so
        // TryClearRecoveredSpawnClaim / TryClearTerminatedSpawnClaim zeroed the memory stamp.
        // The holder is still latched, but its end spawn is refused (recovery / termination row,
        // no UT filter): stripping the save's copy would lose the vessel between the save and
        // the recovery. Kept.
        [Theory]
        [InlineData(GameActionType.VesselRecovered, "recovered")]
        [InlineData(GameActionType.VesselTerminated, "terminated")]
        public void SaveStamp_VesselRecoveredOrTerminatedLater_KeptNotStripped(GameActionType rowType, string word)
        {
            var shape = BuildPlayTestShape();
            shape.mun5.SpawnedVesselPersistentId = 0;
            shape.mun5.VesselSpawned = false;
            Ledger.AddAction(new GameAction { UT = SaveUT + 5000.0, Type = rowType, RecordingId = Mun5Id });
            EffectiveState.ResetCachesForTesting();
            string sfs = WriteRewindSave();
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            Assert.DoesNotContain(Mun5SaveStamp, scope.StripPids);
            Assert.Contains(Mun6SaveStamp, scope.SaveStampStripPids); // Mun 6 untouched by the row
            Assert.Contains(logLines, l => l.Contains("keep earlier spawn pid=" + Mun5SaveStamp)
                && l.Contains("its vessel was " + word + " after the commit"));
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope save stamps:")
                && l.Contains("stripped=1 keptHistory=0 keptRecoveredOrTerminated=1"));
        }

        // The memory pass has the same flaw when the stamp was not cleared yet (the recovery
        // happened where the playback policy did not run): the latched holder's own replay no
        // longer counts, so the save's copy is kept instead of stripped.
        [Theory]
        [InlineData(GameActionType.VesselRecovered, "recovered")]
        [InlineData(GameActionType.VesselTerminated, "terminated")]
        public void MemoryStamp_VesselRecoveredOrTerminatedLater_KeptNotStripped(GameActionType rowType, string word)
        {
            var shape = BuildPlayTestShape();
            shape.mun5.SpawnedVesselPersistentId = Mun5SaveStamp;
            Ledger.AddAction(new GameAction { UT = SaveUT + 5000.0, Type = rowType, RecordingId = Mun5Id });
            EffectiveState.ResetCachesForTesting();

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, null);

            Assert.DoesNotContain(Mun5SaveStamp, scope.StripPids);
            Assert.Contains(Mun5SaveStamp, scope.KeptPids);
            Assert.Contains(Mun6MemoryStamp, scope.StripPids);
            Assert.Contains(logLines, l => l.Contains("keep spawned pid=" + Mun5SaveStamp)
                && l.Contains("its vessel was " + word + " after the commit"));
        }

        // Without the row the same memory shape still strips (the guard is the row, not the
        // stamp): the control for the cell above.
        [Fact]
        public void MemoryStamp_NoRecoveryRow_StillStripped()
        {
            var shape = BuildPlayTestShape();
            shape.mun5.SpawnedVesselPersistentId = Mun5SaveStamp;

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, null);

            Assert.Contains(Mun5SaveStamp, scope.StripPids);
        }

        [Fact]
        public void AdoptionShapedSaveStamp_OtherLaunch_LeftAlone()
        {
            // The save stamps the craft-baked vessel pid (an adoption stamp) and holds a vessel
            // with that pid whose launch guid is another launch: not this recording's vessel.
            var shape = BuildPlayTestShape();
            string sfs = WriteRewindSave(mun5SaveStamp: 555u, mun6SaveStamp: Mun6SaveStamp,
                extraVessels: VesselNode("Mun 5 - SPL", 555u, "bbbb2222bbbb2222bbbb2222bbbb2222"));
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            // Make the stamp adoption-shaped: the recording's own vessel pid is the stamped pid.
            foreach (var tree in game.GetNode("SCENARIO").GetNodes("RECORDING_TREE"))
                foreach (var r in tree.GetNodes("RECORDING"))
                    if (r.GetValue("recordingId") == Mun5Id)
                        r.SetValue("vesselPersistentId", "555");
            shape.mun5.VesselPersistentId = 555u;
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            Assert.DoesNotContain(555u, scope.SaveStampStripPids);
            Assert.Contains(Mun6SaveStamp, scope.SaveStampStripPids);
            Assert.Contains(logLines, l => l.Contains("save stamp pid=555 of 'Mun 5 - SPL'")
                && l.Contains("another launch"));
        }

        [Fact]
        public void AdoptionShapedSaveStamp_SameLaunch_Stripped()
        {
            var shape = BuildPlayTestShape();
            string sfs = WriteRewindSave(mun5SaveStamp: 555u, mun6SaveStamp: Mun6SaveStamp,
                extraVessels: VesselNode("Mun 5 - SPL", 555u, Mun5Guid));
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            foreach (var tree in game.GetNode("SCENARIO").GetNodes("RECORDING_TREE"))
                foreach (var r in tree.GetNodes("RECORDING"))
                    if (r.GetValue("recordingId") == Mun5Id)
                        r.SetValue("vesselPersistentId", "555");
            shape.mun5.VesselPersistentId = 555u;
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT, null, inventory);

            Assert.Contains(555u, scope.SaveStampStripPids);
        }

        [Fact]
        public void ForeignAdoptedSaveStamp_LeftAlone()
        {
            var shape = BuildPlayTestShape();
            // A transfer member of Mun 5's tree flies the save-stamped vessel: a foreign vessel
            // the tree adopted, never stripped by its holder.
            var member = Rec("member1", "Foreign", shape.mun5.TreeId, 27736700, 27736800,
                Mun5SaveStamp, null, null, -1);
            RecordingStore.AddRecordingWithTreeForTesting(member);
            string sfs = WriteRewindSave();
            ConfigNode game = ConfigNode.Load(sfs).GetNode("GAME");
            var inventory = RewindSpawnScope.RewindSaveInventory.Read(game, game.GetNode("FLIGHTSTATE"));

            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT,
                new HashSet<string> { "member1" }, inventory);

            Assert.DoesNotContain(Mun5SaveStamp, scope.SaveStampStripPids);
            Assert.Contains(logLines, l => l.Contains("Rewind strip scope save stamps:") && l.Contains("foreignAdopted=1"));
        }

        [Fact]
        public void NoInventory_BehaviourUnchanged()
        {
            BuildPlayTestShape();
            var scope = RewindSpawnScope.ResolveRewindSpawnStripScope(
                RecordingStore.CollectAllCommittedRecordings(), AdjustedUT);
            Assert.Empty(scope.SaveStampStripPids);
            Assert.DoesNotContain(Mun5SaveStamp, scope.StripPids);
            Assert.Contains(Mun5MemoryStamp, scope.StripPids);
        }
    }
}
