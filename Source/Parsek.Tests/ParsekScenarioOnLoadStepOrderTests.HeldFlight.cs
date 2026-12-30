using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight in progress whose ROOT recording cannot be read at a cold load (todo
    /// LOAD-UNREADABLE-FILE-DROPS-RECORDING, design-load-restores-the-save.md 4.4): the whole
    /// flight is held beside the session and written back on every save, the ship flies on with a
    /// fresh recording, and a later cold load outside flight that can read the root brings the
    /// flight back as its own committed mission. Every fact runs the real OnLoad over the node
    /// the real save writer produced, with the recording files on disk.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const string HeldTreeId = "tree_flight";
        private const uint RocketPid = 11u;
        private const string RocketGuid = "0123456789abcdef0123456789abcdef";
        private static readonly byte[] Garbled = { 1, 2, 3 };
        private static readonly string[] WholeFlight = { "rec_booster", "rec_fairing", "rec_rocket" };

        // The flight of UnwritableFlightMemberTests, recorded from UT 10 to 40 (the loads run at
        // UT 100 unless a fact sets another clock). The rocket carries Jeb.
        private static RecordingTree HeldFlight(string treeId = HeldTreeId, string prefix = "rec_", uint firstPid = RocketPid)
        {
            var tree = new RecordingTree
            {
                Id = treeId, TreeName = "Mun Flight",
                RootRecordingId = prefix + "rocket", ActiveRecordingId = prefix + "rocket",
            };
            AddHeldLeg(tree, prefix + "rocket", "Mun Rocket", firstPid, 10.0);
            AddHeldLeg(tree, prefix + "booster", "Booster Debris", firstPid + 1, 10.0);
            AddHeldLeg(tree, prefix + "fairing", "Fairing Debris", firstPid + 2, 10.0);
            tree.Recordings[prefix + "booster"].IsDebris = true;
            tree.Recordings[prefix + "fairing"].IsDebris = true;
            Recording rocket = tree.Recordings[prefix + "rocket"];
            rocket.RecordedVesselGuid = RocketGuid;
            rocket.GhostVisualSnapshot = HeldShip("Mun Rocket", firstPid);
            rocket.VesselSnapshot = HeldShip("Mun Rocket", firstPid);
            return tree;
        }

        private static void AddHeldLeg(RecordingTree tree, string id, string name, uint pid, double startUT)
        {
            Recording rec = UnwritableFlightMemberTests.Rec(id, name, pid, tree.Id, points: 0);
            for (int i = 0; i < 4; i++)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = startUT + 10 * i, altitude = 80000.0 + i, bodyName = "Kerbin",
                    rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
                });
            tree.AddOrReplaceRecording(rec);
        }

        private static ConfigNode HeldShip(string name, uint pid)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("pid", RocketGuid);
            vessel.AddValue("persistentId", pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            vessel.AddValue("name", name);
            vessel.AddValue("type", "Ship");
            vessel.AddValue("sit", "ORBITING");
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("name", "mk1pod.v2");
            part.AddValue("persistentId", "100000");
            part.AddValue("crew", "Jebediah Kerman");
            return vessel;
        }

        /// <summary>One save folder over several loads, driven through the real OnLoad and the
        /// real save writer.</summary>
        private sealed class HeldFolder : IDisposable
        {
            private readonly ParsekScenarioOnLoadStepOrderTests owner;
            private readonly string root;
            private readonly HighLogic previousHighLogic = HighLogic.fetch;
            internal HashSet<uint> World = new HashSet<uint> { RocketPid };
            internal double ClockUT = 100.0;
            internal double SaveUT = double.NaN;
            /// <summary>The VESSEL nodes of the loaded save (read only with a <see cref="SaveUT"/>).</summary>
            internal List<ConfigNode> SavedShips;
            internal bool AutoMerge;
            internal ConfigNode Next;
            internal bool FreshArmed;
            internal string ScheduledRestore;
            internal bool HasPending;

            internal HeldFolder(ParsekScenarioOnLoadStepOrderTests owner)
            {
                this.owner = owner;
                root = Path.Combine(Path.GetTempPath(), "parsek-held-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                ResetStatics();
                Bind();
            }

            internal void Bind()
            {
                RecordingPaths.SaveRootOverrideForTesting = root;
                SidecarLockRetry.HeldByAnotherProgramForTesting = p => false;
                RecordingStore.SuppressLogging = false;
                VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => World.Contains(pid));
                VesselSpawner.SetMaterializedSourceVesselGuidOverrideForTesting(
                    pid => pid == RocketPid ? RocketGuid : null);
            }

            private static void InstallLoadedGame(double saveUT, List<ConfigNode> savedShips)
            {
                if (double.IsNaN(saveUT))
                    return;
                var game = (Game)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Game));
                game.flightState = (FlightState)System.Runtime.Serialization.FormatterServices
                    .GetUninitializedObject(typeof(FlightState));
                game.flightState.universalTime = saveUT;
                if (savedShips != null)
                    game.flightState.protoVessels = savedShips.Select(SavedProtoVessel).ToList();
                // HighLogic.CurrentGame reads and writes HighLogic.fetch, which is null headless.
                HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
                HighLogic.CurrentGame = game;
            }

            internal string File(string id) => UnwritableFlightMemberTests.TrajectoryPath(id);

            internal ConfigNode SaveWith(PendingTreeState state, params RecordingTree[] committed)
            {
                PendingTreeSlot.StashPendingTree(HeldFlight(), state);
                foreach (RecordingTree tree in committed)
                    AddCommitted(tree);
                Next = UnwritableFlightMemberTests.Save();
                return Next;
            }

            internal static void AddCommitted(RecordingTree tree)
            {
                RecordingStore.CommittedTrees.Add(tree);
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
            }

            /// <summary>A cold load of <see cref="Next"/>, then a save; <paramref name="check"/>
            /// reads memory before the scenario goes.</summary>
            internal void Load(GameScenes scene, Action check = null)
            {
                ConfigNode save = Next;
                // RunScenario turns a throw into a row; a failed check here must fail as itself.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo failed = null;
                List<string> rows = owner.RunScenario(new Scenario
                {
                    Kind = "Cold", Scene = scene, PrimeWithColdLoad = false,
                    Arm = () =>
                    {
                        Bind();
                        InstallPlanetarium(ClockUT);
                        InstallLoadedGame(SaveUT, SavedShips);
                        ParsekScenario.SetCachedAutoMergeForTesting(AutoMerge);
                    },
                    SaveNode = () => save,
                    AfterLoad = () =>
                    {
                        try
                        {
                            FreshArmed = ParsekScenario.IsFreshRecordingAfterDiscardArmed;
                            ScheduledRestore = ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady.ToString();
                            HasPending = PendingTreeSlot.HasPendingTree;
                            check?.Invoke();
                            Next = UnwritableFlightMemberTests.Save();
                        }
                        catch (Exception ex)
                        {
                            failed = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
                        }
                    },
                });
                failed?.Throw();
                Assert.DoesNotContain(rows, r => r.StartsWith("threw ", StringComparison.Ordinal));
                Bind();
            }

            public void Dispose()
            {
                HighLogic.fetch = previousHighLogic;
                ResetStatics();
                VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
                SidecarLockRetry.ResetForTesting();
                ParsekScenario.ClearFreshRecordingAfterDiscardForTesting();
                RecordingPaths.SaveRootOverrideForTesting = null;
                RecordingStore.SuppressLogging = true;
                try { Directory.Delete(root, true); } catch { }
            }
        }

        private static ConfigNode[] TreeNodes(ConfigNode save, string id) =>
            save.GetNodes("RECORDING_TREE").Where(n => n.GetValue("id") == id).ToArray();

        private static RecordingTree Committed(string id) =>
            RecordingStore.CommittedTrees.SingleOrDefault(t => t.Id == id);

        private static bool WouldSpawn(Recording rec) =>
            GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false, Committed(rec.TreeId)).Item1;

        // Scenario 1, locked for one load. Today the flight is dropped and the next save forgets it.
        [Fact]
        public void HeldFlight_LockedForOneLoad_TheShipFliesOnAndTheFlightComesBackAsAMission()
        {
            using (var folder = new HeldFolder(this))
            {
                ConfigNode saved = folder.SaveWith(PendingTreeState.Limbo);
                Assert.Equal(WholeFlight, UnwritableFlightMemberTests.SavedIds(saved));
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);

                folder.Load(GameScenes.FLIGHT);

                // The flight is still in the save, as one tree that no load resumes.
                Assert.Equal(WholeFlight, UnwritableFlightMemberTests.SavedIds(folder.Next));
                ConfigNode held = Assert.Single(TreeNodes(folder.Next, HeldTreeId));
                Assert.Null(held.GetValue("isActive"));
                Assert.Equal("active", held.GetValue("heldFlight"));
                Assert.Equal(saved.GetNode("RECORDING_TREE").GetNodes("RECORDING")[0].ToString(),
                    held.GetNodes("RECORDING")[0].ToString());
                Assert.Equal(Garbled, File.ReadAllBytes(folder.File("rec_rocket")));
                // The ship flies on with a fresh recording, and nothing is resumed.
                Assert.True(folder.FreshArmed);
                Assert.False(folder.HasPending);
                Assert.Equal("None", folder.ScheduledRestore);

                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    RecordingTree back = Committed(HeldTreeId);
                    Assert.NotNull(back);
                    Assert.Equal(3, back.Recordings.Count);
                    Recording rocket = back.Recordings["rec_rocket"];
                    Assert.Equal(4, rocket.Points.Count);
                    // Its ship is the one in the world: adopted, never spawned a second time.
                    Assert.True(rocket.VesselSpawned);
                    Assert.Equal(RocketPid, rocket.SpawnedVesselPersistentId);
                    Assert.False(WouldSpawn(rocket));
                    Assert.False(PendingTreeSlot.HasPendingTree);
                });
                ConfigNode mission = Assert.Single(TreeNodes(folder.Next, HeldTreeId));
                Assert.Null(mission.GetValue("heldFlight"));
                Assert.Equal(WholeFlight, UnwritableFlightMemberTests.SavedIds(folder.Next));
            }
        }

        // Scenario 2, damaged for good: written back unchanged on every save, never written over.
        [Fact]
        public void HeldFlight_DamagedForGood_StaysHeldAndIsWrittenBackUnchanged()
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT);
                string first = Assert.Single(TreeNodes(folder.Next, HeldTreeId)).ToString();
                for (int i = 0; i < 3; i++)
                {
                    folder.Load(GameScenes.SPACECENTER, () => Assert.Null(Committed(HeldTreeId)));
                    Assert.Equal(first, Assert.Single(TreeNodes(folder.Next, HeldTreeId)).ToString());
                    Assert.False(folder.FreshArmed);
                }
                Assert.Equal(Garbled, File.ReadAllBytes(folder.File("rec_rocket")));
                Assert.Contains(logLines, l => l.Contains("[HeldFlight]") && l.Contains("stays held")
                    && l.Contains("rec_rocket"));
            }
        }

        // Scenario 3, F9 into a save made while the flight was held: a live recorder runs there,
        // so the flight waits for a load outside flight.
        [Fact]
        public void HeldFlight_LoadIntoFlight_StaysHeldEvenWhenReadable()
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT);
                File.WriteAllBytes(folder.File("rec_rocket"), good);

                folder.Load(GameScenes.FLIGHT, () => Assert.Null(Committed(HeldTreeId)));
                Assert.Equal("active", Assert.Single(TreeNodes(folder.Next, HeldTreeId)).GetValue("heldFlight"));
                Assert.False(folder.FreshArmed);

                folder.Load(GameScenes.TRACKSTATION, () => Assert.NotNull(Committed(HeldTreeId)));
            }
        }

        // The ship was recovered, or crashed, while the flight was held: the mission comes back
        // as history. Nothing spawns and nobody is held for a ship that is not there.
        [Fact]
        public void HeldFlight_ShipGoneMeanwhile_ComesBackAsHistoryWithNoSpawnAndNoCrewHold()
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.SPACECENTER);
                Assert.False(folder.FreshArmed);
                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.World.Clear();

                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    RecordingTree back = Committed(HeldTreeId);
                    Recording rocket = back.Recordings["rec_rocket"];
                    Assert.False(WouldSpawn(rocket));
                    Assert.False(rocket.VesselSpawned);
                    Assert.Null(rocket.VesselSnapshot);
                    Assert.NotNull(rocket.GhostVisualSnapshot);
                    Assert.False(WouldSpawn(back.Recordings["rec_booster"]));
                    Assert.Equal(KerbalEndState.Recovered, rocket.CrewEndStates["Jebediah Kerman"]);
                });

                // The next load reads the same answer from the save and the files.
                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    Recording rocket = Committed(HeldTreeId).Recordings["rec_rocket"];
                    Assert.False(WouldSpawn(rocket));
                    Assert.Equal(KerbalEndState.Recovered, rocket.CrewEndStates["Jebediah Kerman"]);
                });
            }
        }

        // Scenario 5, the career was taken back to before the flight while it was held: the
        // flight is still ahead, so its ship appears at its end as any committed ship does.
        [Fact]
        public void HeldFlight_ClockBeforeItsEnd_KeepsItsEndSpawn()
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT);
                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.World.Clear();
                folder.ClockUT = 5.0;

                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    Recording rocket = Committed(HeldTreeId).Recordings["rec_rocket"];
                    Assert.NotNull(rocket.VesselSnapshot);
                    Assert.False(rocket.VesselSpawned);
                    Assert.Null(rocket.TerminalSpawnSupersededByRecordingId);
                    Assert.True(WouldSpawn(rocket));
                });
            }
        }

        // The fresh flight of the same ship was merged: the ship's end is that flight's, whether
        // the ship is still there, is gone, or both flights lie ahead of the clock.
        [Theory]
        [InlineData(100.0, true)]
        [InlineData(100.0, false)]
        [InlineData(5.0, false)]
        public void HeldFlight_FreshFlightMerged_TheFreshFlightOwnsTheShipsEnd(double clockUT, bool shipThere)
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT, () =>
                {
                    var fresh = new RecordingTree
                    {
                        Id = "tree_fresh", TreeName = "Mun Rocket", RootRecordingId = "rec_fresh",
                    };
                    AddHeldLeg(fresh, "rec_fresh", "Mun Rocket", RocketPid, 40.4);
                    fresh.Recordings["rec_fresh"].RecordedVesselGuid = RocketGuid;
                    fresh.Recordings["rec_fresh"].TreeOrder = 1;
                    fresh.Recordings["rec_fresh"].VesselSnapshot = HeldShip("Mun Rocket", RocketPid);
                    fresh.Recordings["rec_fresh"].GhostVisualSnapshot = HeldShip("Mun Rocket", RocketPid);
                    HeldFolder.AddCommitted(fresh);
                });
                Assert.Equal(2, folder.Next.GetNodes("RECORDING_TREE").Length);
                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.ClockUT = clockUT;
                if (!shipThere)
                    folder.World.Clear();

                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    Recording rocket = Committed(HeldTreeId).Recordings["rec_rocket"];
                    Assert.False(WouldSpawn(rocket));
                    if (shipThere || clockUT < 40.0)
                        Assert.Equal("rec_fresh", rocket.TerminalSpawnSupersededByRecordingId);
                    // The fresh flight is untouched and stays its own mission.
                    Assert.Single(Committed("tree_fresh").Recordings);
                    Assert.NotNull(Committed("tree_fresh").Recordings["rec_fresh"].VesselSnapshot);
                });
            }
        }

        // The held flight comes back uncut: its ship's end is settled first and its commit cuts it after.
        // catches: the mark left on the first half, so the end half brings the ship back a second time.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HeldFlight_FreshFlightMerged_AndCutByItsCommit_TheEndHalfSpawnsNoSecondShip(bool shipThere)
        {
            using (var folder = new HeldFolder(this))
            {
                RecordingTree flight = HeldFlight();
                Recording climb = flight.Recordings["rec_rocket"];
                climb.Points.Clear();
                for (int i = 0; i <= 20; i++)
                    climb.Points.Add(new TrajectoryPoint
                    {
                        ut = 10.0 + 10 * i, altitude = 50000.0 + 2000 * i, bodyName = "Kerbin",
                        rotation = new UnityEngine.Quaternion(0, 0, 0, 1),
                    });
                climb.TrackSections.Clear();
                foreach (SegmentEnvironment environment in new[] { SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoPropulsive })
                {
                    double from = environment == SegmentEnvironment.Atmospheric ? 10.0 : 110.0;
                    climb.TrackSections.Add(new TrackSection
                    {
                        environment = environment, referenceFrame = ReferenceFrame.Absolute, startUT = from, endUT = from + 100.0,
                        sampleRateHz = 1f, minAltitude = float.NaN, maxAltitude = float.NaN,
                        frames = climb.Points.Where(p => p.ut >= from && p.ut <= from + 100.0).ToList(),
                    });
                }
                PendingTreeSlot.StashPendingTree(flight, PendingTreeState.Limbo);
                folder.Next = UnwritableFlightMemberTests.Save();
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.ClockUT = 300.0;
                folder.Load(GameScenes.FLIGHT, () =>
                {
                    var fresh = new RecordingTree { Id = "tree_fresh", TreeName = "Mun Rocket", RootRecordingId = "rec_fresh" };
                    AddHeldLeg(fresh, "rec_fresh", "Mun Rocket", RocketPid, 210.4);
                    Recording leg = fresh.Recordings["rec_fresh"];
                    leg.RecordedVesselGuid = RocketGuid;
                    leg.TreeOrder = 1;
                    leg.VesselSnapshot = HeldShip("Mun Rocket", RocketPid);
                    leg.GhostVisualSnapshot = HeldShip("Mun Rocket", RocketPid);
                    HeldFolder.AddCommitted(fresh);
                });
                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.ClockUT = shipThere ? 300.0 : 5.0;
                if (!shipThere)
                    folder.World.Clear();

                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    List<Recording> halves = Committed(HeldTreeId).Recordings.Values
                        .Where(r => r.VesselPersistentId == RocketPid).OrderBy(r => r.StartUT).ToList();
                    Assert.Equal(2, halves.Count);
                    Assert.Equal("rec_fresh", halves[1].TerminalSpawnSupersededByRecordingId);
                    Assert.Null(halves[0].TerminalSpawnSupersededByRecordingId);
                    Assert.All(halves, half => Assert.False(WouldSpawn(half)));
                });
            }
        }

        // A finished flight waiting for its merge is held the same way; nothing starts recording.
        [Fact]
        public void HeldFlight_PendingTree_HeldAndReturned()
        {
            using (var folder = new HeldFolder(this))
            {
                ConfigNode saved = folder.SaveWith(PendingTreeState.Finalized);
                Assert.True(ParsekScenario.IsPendingTreeNode(saved.GetNode("RECORDING_TREE")));
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);

                folder.Load(GameScenes.SPACECENTER, () => Assert.Null(Committed(HeldTreeId)));
                ConfigNode held = Assert.Single(TreeNodes(folder.Next, HeldTreeId));
                Assert.Equal("pending", held.GetValue("heldFlight"));
                Assert.Null(held.GetValue("isPending"));
                Assert.False(folder.FreshArmed);

                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.Load(GameScenes.SPACECENTER, () => Assert.Equal(3, Committed(HeldTreeId).Recordings.Count));
            }
        }

        // The first load after the game starts lands at the Space Center with the Planetarium still
        // at 0; the save's own time is what the ship ends are settled at (lane QL-20b, 2026-12-22).
        [Theory]
        [InlineData(100.0, false)]
        [InlineData(5.0, true)]
        public void HeldFlight_BootLoadAtSpaceCenter_ComesBackAtTheSavesOwnTime(double saveUT, bool spawnsAtEnd)
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT);
                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.World.Clear();
                folder.ClockUT = 0.0;
                folder.SaveUT = saveUT;

                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    Assert.NotNull(Committed(HeldTreeId));
                    Assert.Equal(spawnsAtEnd, WouldSpawn(Committed(HeldTreeId).Recordings["rec_rocket"]));
                });
            }
        }

        // Scenario 6, a second flight becomes unreadable while the first is held: each is held and
        // comes back on its own.
        [Fact]
        public void HeldFlight_SecondUnreadableFlight_HeldAndReturnedIndependently()
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT, () => PendingTreeSlot.StashPendingTree(
                    HeldFlight("tree_two", "two_", 21u), PendingTreeState.Limbo));
                Assert.Single(TreeNodes(folder.Next, "tree_two"));
                byte[] goodTwo = File.ReadAllBytes(folder.File("two_rocket"));
                File.WriteAllBytes(folder.File("two_rocket"), Garbled);

                folder.Load(GameScenes.FLIGHT);
                Assert.Equal("active", Assert.Single(TreeNodes(folder.Next, HeldTreeId)).GetValue("heldFlight"));
                Assert.Equal("active", Assert.Single(TreeNodes(folder.Next, "tree_two")).GetValue("heldFlight"));

                File.WriteAllBytes(folder.File("two_rocket"), goodTwo);
                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    Assert.Null(Committed(HeldTreeId));
                    Assert.NotNull(Committed("tree_two"));
                });
                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.Load(GameScenes.SPACECENTER, () =>
                {
                    Assert.NotNull(Committed(HeldTreeId));
                    Assert.NotNull(Committed("tree_two"));
                });
            }
        }

        // A committed mission being flown on (the save holds the committed tree and its live copy
        // under one id): the committed mission is kept, as it is with no live copy beside it. The
        // copy is not held: one id never means two trees.
        [Fact]
        public void HeldFlight_CommittedMissionFlownOn_TheCommittedMissionIsKept()
        {
            using (var folder = new HeldFolder(this))
            {
                HeldFolder.AddCommitted(HeldFlight());
                ConfigNode save = UnwritableFlightMemberTests.Save();
                ConfigNode clone = save.GetNode("RECORDING_TREE").CreateCopy();
                clone.AddValue("isActive", "True");
                save.AddNode(clone);
                folder.Next = save;
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);

                folder.Load(GameScenes.FLIGHT);
                ConfigNode kept = Assert.Single(TreeNodes(folder.Next, HeldTreeId));
                Assert.Null(kept.GetValue("heldFlight"));
                Assert.Equal(WholeFlight, UnwritableFlightMemberTests.SavedIds(folder.Next));

                File.WriteAllBytes(folder.File("rec_rocket"), good);
                folder.Load(GameScenes.FLIGHT, () => Assert.Equal(3, Committed(HeldTreeId).Recordings.Count));
            }
        }

        // The mirror: only the committed copy's root fails (its older file was replaced by the live
        // copy's own write). The live copy's root is fine, so the flight resumes as before.
        [Fact]
        public void HeldFlight_OnlyTheCommittedCopyUnreadable_TheLiveCopyIsResumed()
        {
            using (var folder = new HeldFolder(this))
            {
                HeldFolder.AddCommitted(HeldFlight());
                ConfigNode save = UnwritableFlightMemberTests.Save();
                ConfigNode committed = save.GetNode("RECORDING_TREE");
                ConfigNode clone = committed.CreateCopy();
                clone.AddValue("isActive", "True");
                save.AddNode(clone);
                ConfigNode root = committed.GetNodes("RECORDING").Single(n => n.GetValue("recordingId") == "rec_rocket");
                string hash = root.GetValue("precHash");
                root.SetValue("precHash", (hash[0] == '0' ? "1" : "0") + hash.Substring(1));
                folder.Next = save;

                folder.Load(GameScenes.FLIGHT, () => Assert.Equal(0, InertRecordingTrees.Count));
                Assert.True(folder.HasPending);
                Assert.Equal("Quickload", folder.ScheduledRestore);
                Assert.False(folder.FreshArmed);
                Assert.Equal(WholeFlight, UnwritableFlightMemberTests.SavedIds(folder.Next));
                Assert.Contains(logLines, l => l.Contains("dropped entire tree 'Mun Flight'"));
            }
        }

        // The save's own world is unknown (no vessel list): nobody can say which ships are there,
        // so the flight waits.
        [Fact]
        public void HeldFlight_WorldUnknown_StaysHeld()
        {
            using (var folder = new HeldFolder(this))
            {
                folder.SaveWith(PendingTreeState.Limbo);
                byte[] good = File.ReadAllBytes(folder.File("rec_rocket"));
                File.WriteAllBytes(folder.File("rec_rocket"), Garbled);
                folder.Load(GameScenes.FLIGHT);
                File.WriteAllBytes(folder.File("rec_rocket"), good);

                ConfigNode save = folder.Next;
                bool checkedIt = false;
                List<string> rows = RunScenario(new Scenario
                {
                    Kind = "Cold", Scene = GameScenes.SPACECENTER, PrimeWithColdLoad = false,
                    Arm = () =>
                    {
                        folder.Bind();
                        VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
                    },
                    SaveNode = () => save,
                    AfterLoad = () =>
                    {
                        Assert.Null(Committed(HeldTreeId));
                        Assert.Equal("active", Assert.Single(TreeNodes(
                            UnwritableFlightMemberTests.Save(), HeldTreeId)).GetValue("heldFlight"));
                        checkedIt = true;
                    },
                });
                Assert.DoesNotContain(rows, x => x.StartsWith("threw ", StringComparison.Ordinal));
                Assert.True(checkedIt);
                Assert.Contains(logLines, l => l.Contains("[HeldFlight]") && l.Contains("the vessel list is not known"));
            }
        }
    }
}
