using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner rule 2026-12-30: a ship that exists at a time and is used later by a saved flight is
    /// there as a ghost until that flight takes it over. A ship an earlier rewind took out of the
    /// world is in no world written while it was held, so its hold has to come over every load that
    /// lands in such a world, and every feed that takes a ship out of the world has to leave a hold.
    /// </summary>
    [Collection("Sequential")]
    public class HeldShipsStayHeldTests : IDisposable
    {
        private const uint ShipPid = 4242u;
        private const string ShipGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const string OtherGuid = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
        private const uint TugPid = 50u;
        private const string TugGuid = "dddddddddddddddddddddddddddddddd";

        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public HeldShipsStayHeldTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_held_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
            try { Directory.Delete(tempDir, true); } catch (IOException) { }
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            RewindVesselHold.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            SceneEntryVesselScope.ResetForTesting();
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = null;
            GhostPlaybackLogic.SetIsGhostedOverride(null);
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = null;
        }

        // ---------------------------------------------------------------- builders

        private static ConfigNode ShipCopy(string mark = null)
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("pid", ShipGuid);
            v.AddValue("persistentId", ShipPid.ToString());
            v.AddValue("name", "Relay");
            if (mark != null) v.AddValue("mark", mark);
            return v;
        }

        private static RewindVesselHold.Hold ShipHold(
            double claimUT, string evidence = ReFlyInvokeHold.EvidenceChanges, uint pid = ShipPid,
            string guid = ShipGuid, string mark = null)
        {
            return new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry
                    { Pid = pid, LaunchGuid = guid, FirstClaimUT = claimUT, Evidence = evidence, RecordingId = "T" },
                VesselName = "Relay",
                Snapshot = ShipCopy(mark),
            };
        }

        private static ConfigNode ParsekNode(params RewindVesselHold.Hold[] holds)
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", nameof(ParsekScenario));
            RewindVesselHold.Replace(holds, "test");
            RewindVesselHold.SaveInto(node);
            RewindVesselHold.ResetForTesting();
            return node;
        }

        private static void Load(ConfigNode node, EarlyLoadKind kind)
        {
            MethodInfo load = typeof(ParsekScenario).GetMethod(
                "LoadRewindVesselHolds", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(load);
            load.Invoke(null, new object[] { node, kind });
        }

        // ---------------------------------------------------------------- 1. a second rewind

        // Rewind (the relay is held), launch N while it is held (N's save lacks the relay and has
        // its hold), rewind to N.
        [Fact]
        public void RewindToALaunchMadeWhileAShipWasHeld_TheShipIsStillHeld()
        {
            ConfigNode launchSave = ParsekNode(ShipHold(900));
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(launchSave, ParsekNode()));

            Load(launchSave, EarlyLoadKind.PlainRewind);

            RewindVesselHold.Hold held = Assert.Single(RewindVesselHold.Holds);
            Assert.Equal(ShipPid, held.Entry.Pid);
            Assert.NotNull(held.Snapshot);
        }

        // The rewind point's own node, loaded as it is by a Re-Fly start.
        [Fact]
        public void ReFlyFromARewindPointMadeWhileAShipWasHeld_TheShipIsStillHeld()
        {
            Load(ParsekNode(ShipHold(900)), EarlyLoadKind.ReFlyStart);
            Assert.Equal(ShipPid, Assert.Single(RewindVesselHold.Holds).Entry.Pid);
        }

        [Fact]
        public void DiscardReFlyIntoAWorldMadeWhileAShipWasHeld_TheShipIsStillHeld()
        {
            ConfigNode rewindPoint = ParsekNode(ShipHold(900));
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(rewindPoint, ParsekNode()));
            Load(rewindPoint, EarlyLoadKind.DiscardReFly);
            Assert.Equal(ShipPid, Assert.Single(RewindVesselHold.Holds).Entry.Pid);
        }

        private static List<(uint pid, string guid)> World(params (uint pid, string guid)[] ships) =>
            new List<(uint pid, string guid)>(ships);

        [Fact]
        public void Carry_NeedsAShipTheWorldLacks_AClaimAhead_ACopy_AndAShipThatExisted()
        {
            var memory = new List<RewindVesselHold.Hold>();
            List<RewindVesselHold.Hold> Carry(RewindVesselHold.Hold saved, double landingUT,
                List<(uint pid, string guid)> world) => RewindVesselHold.CarryHolds(
                    memory, new List<RewindVesselHold.Hold> { saved }, true, landingUT, world);

            Assert.True(Assert.Single(Carry(ShipHold(900), 300, World())).Carried);
            // The landed world has the ship: its own scan decides.
            Assert.Empty(Carry(ShipHold(900), 300, World((ShipPid, ShipGuid))));
            // A relaunch of the craft (its baked pid, another launch) is not the ship.
            Assert.Single(Carry(ShipHold(900), 300, World((ShipPid, OtherGuid))));
            // The flight has taken it over (or it was recovered) by the landing.
            Assert.Empty(Carry(ShipHold(900), 900, World()));
            // No clock to compare with: the saved flights decide in the rescan.
            Assert.Single(Carry(ShipHold(900), double.NaN, World()));
            RewindVesselHold.Hold noCopy = ShipHold(900);
            noCopy.Snapshot = null;
            Assert.Empty(Carry(noCopy, 300, World()));
            // A rescue pod has its own carry.
            Assert.Empty(Carry(ShipHold(900, ReFlyInvokeHold.EvidenceRescue), 300, World()));
        }

        // Only the session holds the ship: it was taken out of the world of another landing.
        [Theory]
        [InlineData(200.0, true)]        // held before this landing: it existed then
        [InlineData(400.0, false)]       // held at a later clock: it may have been launched after this landing
        [InlineData(double.NaN, false)]  // a hold of an older build does not say
        public void Carry_AHoldOnlyTheSessionHas_ComesOverOnlyIfTheShipExistedAtTheLanding(double heldAtUT, bool carried)
        {
            RewindVesselHold.Hold hold = ShipHold(900);
            hold.HeldAtUT = heldAtUT;
            var session = new List<RewindVesselHold.Hold> { hold };
            Assert.Equal(carried ? 1 : 0,
                RewindVesselHold.CarryHolds(session, session, false, 300, World()).Count);
        }

        [Fact]
        public void WhereTheSessionAndTheLandedSaveHoldTheShip_TheLandedSavesCopyWins()
        {
            RewindVesselHold.Hold session = ShipHold(700, mark: "session");
            session.HeldAtUT = 10;
            var sessionOnly = ShipHold(800, pid: 5u, guid: OtherGuid, mark: "session-only");
            ConfigNode landedSave = ParsekNode(ShipHold(900, mark: "landed"));
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(landedSave, ParsekNode(session, sessionOnly)));
            Assert.Contains(logLines, l => l.Contains("[RewindSave]") && l.Contains(
                "splice kept the landed save's own holds of ships a saved flight uses later: landed=1 written=1"));

            List<RewindVesselHold.Hold> loaded = RewindVesselHold.LoadFrom(landedSave);
            Assert.Equal(new[] { "session-only", "landed" },
                loaded.Select(h => h.Snapshot.GetValue("mark")).ToArray());
            RewindVesselHold.Hold carried = Assert.Single(RewindVesselHold.CarryHolds(
                new List<RewindVesselHold.Hold> { session }, loaded, false, 300, World()));
            Assert.Equal("landed", carried.Snapshot.GetValue("mark"));
        }

        [Fact]
        public void HeldAtUT_IsSaved_AndTheLandedMarkIsNot()
        {
            RewindVesselHold.Hold hold = ShipHold(900);
            hold.HeldAtUT = 123.25;
            hold.InLandedSave = true;
            ConfigNode node = ParsekNode(hold, ShipHold(900, pid: 5u));
            List<RewindVesselHold.Hold> loaded = RewindVesselHold.LoadFrom(node);
            Assert.Equal(123.25, loaded[0].HeldAtUT);
            Assert.True(double.IsNaN(loaded[1].HeldAtUT));
            Assert.DoesNotContain(loaded, h => h.InLandedSave);
        }

        /// <summary>A tug that docks to the ship at <paramref name="dockUT"/> and is lost with it at 1000.</summary>
        private static RecordingTree TugThatDocks(double dockUT)
        {
            var tree = new RecordingTree { Id = "tree", TreeName = "Tug", RootRecordingId = "T" };
            void Add(string id, double start, double end, string parentBp, string childBp, TerminalState? terminal)
            {
                tree.Recordings[id] = new Recording
                {
                    RecordingId = id, TreeId = "tree", VesselPersistentId = TugPid, RecordedVesselGuid = TugGuid,
                    ExplicitStartUT = start, ExplicitEndUT = end, ParentBranchPointId = parentBp,
                    ChildBranchPointId = childBp, TerminalStateValue = terminal,
                };
            }
            Add("T", 500, dockUT, null, "bp", null);
            Add("T2", dockUT, 1000, "bp", null, TerminalState.Destroyed);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp", Type = BranchPointType.Dock, UT = dockUT, TargetVesselPersistentId = ShipPid,
                TargetVesselGuid = ShipGuid, ParentRecordingIds = new List<string> { "T" },
                ChildRecordingIds = new List<string> { "T2" },
            });
            return tree;
        }

        private static void CommitTug(double dockUT)
        {
            RecordingTree tree = TugThatDocks(dockUT);
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
        }

        private static List<RewindVesselHold.Hold> Rescan(double cutoffUT, params RewindVesselHold.Hold[] carried)
        {
            MethodInfo rescan = typeof(ParsekScenario).GetMethod(
                "RescanCarriedHolds", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(rescan);
            foreach (RewindVesselHold.Hold h in carried) h.Carried = true;
            return (List<RewindVesselHold.Hold>)rescan.Invoke(null, new object[]
                { carried.ToList(), new List<ProtoVessel>(), cutoffUT, false, "test" });
        }

        // The saved flights changed since the hold was taken: the dock is at 800 now.
        [Fact]
        public void ACarriedHold_ReadsItsFirstUseAgainFromTheSavedFlights()
        {
            CommitTug(800);
            RewindVesselHold.Hold held = Assert.Single(Rescan(300, ShipHold(900, ReFlyInvokeHold.EvidenceFlies)));
            Assert.Equal(800, held.Entry.FirstClaimUT);
            Assert.Equal("T", held.Entry.RecordingId);
            Assert.Equal(ReFlyInvokeHold.EvidenceChanges, held.Entry.Evidence);
            Assert.False(held.Carried);
            Assert.NotNull(held.Snapshot);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Carried holds checked (test): carried=1 kept=1 returnedToWorld=0 returnFailed=0"));
        }

        // Its flight is gone: the ship is the player's again. With no game to ask about its place (this
        // test), it waits in its hold: what cannot be asked is not free, and the hold is its only copy.
        [Fact]
        public void ACarriedHoldNoFlightUses_IsPutBack_AndNeverLost()
        {
            CommitTug(800);
            RewindVesselHold.Hold other = ShipHold(900, pid: ShipPid, guid: OtherGuid);
            List<RewindVesselHold.Hold> held = Rescan(300, ShipHold(900), other);
            Assert.Equal(2, held.Count);
            Assert.Contains(logLines, l => l.Contains(
                "Carried hold has no later flight any more: pid=4242 name='Relay' guid=" + OtherGuid));
            Assert.Contains(logLines, l => l.Contains(
                "Place of held ship 'Relay' pid=4242 could not be asked for, it waits"));
            RewindVesselHold.Hold waiting = Assert.Single(held, h => RewindVesselHold.IsUnusedShip(h));
            Assert.Equal(OtherGuid, waiting.Entry.LaunchGuid);
            Assert.True(waiting.WaitsForPlace);
            Assert.Contains(logLines, l => l.Contains("carried=2 kept=1 returnedToWorld=0 returnFailed=0"));
        }

        [Fact]
        public void ACarriedShipThePlayerRecoversLaterByHand_KeepsItsHold()
        {
            var unused = new List<RewindVesselHold.Hold>();
            RewindVesselHold.Hold held = Assert.Single(RewindVesselHold.ResolveCarriedHolds(
                new[] { ShipHold(900, ReFlyInvokeHold.EvidenceRecovery) }, null, null, h => true, unused));
            Assert.Equal(900, held.Entry.FirstClaimUT);
            Assert.Empty(unused);
        }

        [Fact]
        public void TheCarriedWorld_HasTheCrewTheSpaceObjectsAndTheRootParts()
        {
            RewindVesselHold.Hold rock = ShipHold(900);
            rock.Snapshot.AddValue("type", "SpaceObject");
            rock.Snapshot.AddValue("root", "1");
            rock.Snapshot.AddNode("PART").AddValue("uid", "7");
            ConfigNode root = rock.Snapshot.AddNode("PART");
            root.AddValue("uid", "8");
            root.AddValue("crew", "Bob Kerman");
            var world = RewindVesselHold.BuildCarriedWorld(new[] { rock, ShipHold(900, pid: 5u) },
                out Dictionary<uint, string> spaceObjects,
                out Dictionary<uint, ReFlyInvokeHold.RootPartWitness> rootParts);
            Assert.Equal(2, world.Count);
            Assert.Equal(new[] { "Bob Kerman" }, world[0].crew.ToArray());
            Assert.Equal(new[] { ShipPid }, spaceObjects.Keys.ToArray());
            Assert.Equal(8u, rootParts[ShipPid].RootPartUid);
            Assert.Equal(0u, rootParts[5u].RootPartUid);
        }

        [Fact]
        public void AReturnedShip_HasTheKerbalsTheHoldSentHome_AndNobodyWhoIsElsewhere()
        {
            RewindVesselHold.Hold hold = ShipHold(900);
            ConfigNode part = hold.Snapshot.AddNode("PART");
            part.AddValue("crew", "Bob Kerman");
            part.AddValue("crew", "Val Kerman");
            UnrecordedWorldVessels.CopyDecision copy = UnrecordedWorldVessels.DecideReturn(
                CapturedWorldVessel.FromVesselNode(hold.Snapshot, false),
                name => name == "Bob Kerman"
                    ? UnrecordedWorldVessels.CrewFact.AtComplex : UnrecordedWorldVessels.CrewFact.Aboard,
                _ => false, _ => false);
            Assert.Equal(new[] { "Val Kerman" }, copy.StrippedCrew.Select(c => c.Key).ToArray());
        }

        // A released pod a saved flight docks to before any pickup: no pod to release, a ship to hold.
        [Fact]
        public void ACarriedPodWithAFlightOfItsOwnFirst_IsHeldForThatFlight()
        {
            RewindVesselHold.Hold pod = ShipHold(900, ReFlyInvokeHold.EvidenceRescue);
            ReFlyHoldEntry dock = ShipHold(800).Entry;
            var pods = new List<RewindVesselHold.Hold> { pod };
            Assert.Same(pod, Assert.Single(RewindVesselHold.SelectPodsHeldForTheirOwnUse(
                pods, new[] { dock }, 300, World())));
            Assert.Empty(RewindVesselHold.SelectPodsHeldForTheirOwnUse(pods, new[] { pod.Entry }, 300, World()));
            Assert.Empty(RewindVesselHold.SelectPodsHeldForTheirOwnUse(
                pods, new[] { dock }, 300, World((ShipPid, ShipGuid))));
        }

        // Rewound to before the ship was launched: its own launch is the use ahead, so a hold taken later
        // must not draw it. The landed save's own hold of the same ship proves that it was there.
        [Fact]
        public void ACarriedPodHeldOnlyAfterTheLanding_IsNotDrawnBeforeItsLaunch()
        {
            RewindVesselHold.Hold Pod(double heldAtUT)
            {
                RewindVesselHold.Hold h = ShipHold(900, ReFlyInvokeHold.EvidenceRescue);
                h.HeldAtUT = heldAtUT;
                return h;
            }
            ReFlyHoldEntry flies = ShipHold(800).Entry;
            Assert.Empty(RewindVesselHold.SelectPodsHeldForTheirOwnUse(
                new[] { Pod(500) }, new[] { flies }, 300, World()));
            Assert.Single(RewindVesselHold.SelectPodsHeldForTheirOwnUse(
                RewindVesselHold.CarryRescueHolds(new[] { Pod(500) }, new[] { Pod(200) }, 300, World()),
                new[] { flies }, 300, World()));

            var node = new ConfigNode("SCENARIO");
            RewindVesselHold.Replace(new[] { Pod(500) }, "test");
            RewindVesselHold.SaveInto(node);
            Assert.Equal(0, RewindVesselHold.AddLandedRescueHolds(node, new[] { Pod(200) }));
            Assert.Equal(200, Assert.Single(RewindVesselHold.LoadFrom(node)).HeldAtUT);
        }

        // The live halves run in OnLoad and in a loaded flight; this pins that they call the cores above.
        [Fact]
        public void Wiring_TheRewindPassAndTheReFlyStartCheckTheCarriedShips()
        {
            string Code(string file) => SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                Path.Combine(RepoRoot(), "Source", "Parsek", file))).Replace("\r\n", "\n");
            string holds = Code("Controllers/ParsekScenario.RewindVesselHold.cs");
            int carried = holds.IndexOf("carriedRescueHolds.FindAll(\n                h => h.Carried", StringComparison.Ordinal);
            int rescan = holds.IndexOf("withCarried.AddRange(RescanCarriedHolds(", StringComparison.Ordinal);
            int replace = holds.IndexOf("RewindVesselHold.Replace(withCarried, source);", StringComparison.Ordinal);
            Assert.True(carried > 0 && carried < rescan && rescan < replace);
            string reFly = Code("Rewind/RewindInvoker.StripActivate.cs");
            int marker = reFly.IndexOf("marker.InvokeHolds = new List<ReFlyHoldEntry>(held);", StringComparison.Ordinal);
            Assert.True(marker > 0 && marker < reFly.IndexOf(
                "ParsekScenario.RescanCarriedHoldsAtReFlyStart(flightState.protoVessels, rewindUT);", StringComparison.Ordinal));
        }

        private static string RepoRoot()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 5; i++) root = Path.GetDirectoryName(root.TrimEnd('/', '\\'));
            return root;
        }

        // ---------------------------------------------------------------- 2. a merged Re-Fly

        private static ParsekFlight Flight(VesselGhoster ghoster)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            flight.vesselGhoster = ghoster;
            FieldInfo holds = typeof(ParsekFlight).GetField(
                "reFlyInvokeHolds", BindingFlags.Instance | BindingFlags.NonPublic);
            holds.SetValue(flight, new Dictionary<uint, ChainClaimedVessel>());
            return flight;
        }

        // The hold a Re-Fly took lives in the flight and on the session marker. The merge clears the
        // marker and the scene exit clears the flight's, so a hold with its copy must exist by then.
        [Fact]
        public void AReFlysHold_IsAlsoAHoldTheNextSceneReads()
        {
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting =
                rp => Path.Combine(tempDir, rp.QuicksaveFilename);
            File.WriteAllText(Path.Combine(tempDir, "rp1.sfs"),
                "GAME\n{\n\tFLIGHTSTATE\n\t{\n\t\tVESSEL\n\t\t{\n\t\t\tpid = " + ShipGuid
                + "\n\t\t\tpersistentId = 4242\n\t\t\tname = Relay\n\t\t}\n\t}\n}\n");
            var marker = new ReFlySessionMarker { SessionId = "sess", RewindPointId = "rp_1" };
            marker.InvokeHolds.Add(ShipHold(900).Entry);
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                ActiveReFlySessionMarker = marker,
                RewindPoints = new List<RewindPoint>
                    { new RewindPoint { RewindPointId = "rp_1", QuicksaveFilename = "rp1.sfs" } },
            });
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);

            flight.PlaybackHost.RestoreReFlyInvokeHoldsFromMarker(100);
            Assert.True(ghoster.IsGhosted(ShipPid));

            // The merge and the scene exit.
            ParsekScenario.Instance.ActiveReFlySessionMarker = null;
            flight.reFlyInvokeHolds.Clear();

            RewindVesselHold.Hold held = Assert.Single(RewindVesselHold.Holds);
            Assert.Equal(ShipPid, held.Entry.Pid);
            Assert.Equal(900, held.Entry.FirstClaimUT);
            Assert.Equal("Relay", held.Snapshot.GetValue("name"));
        }

        // The invoke itself, on a ship in the scene; and a later flight draws it once, from that hold.
        [Fact]
        public void AReFlyThatTakesAShip_LeavesAHoldTheNextFlightDrawsOnce()
        {
            FakeShip ship = ShipInTheScene();
            ParsekFlight flight = Flight(new VesselGhoster());
            Assert.Single(flight.PlaybackHost.HoldReFlyInvokeVessels(
                new List<ReFlyHoldEntry> { ShipHold(900).Entry }, out _, out _, 100));
            Assert.True(ship.Destroyed);
            Assert.Equal(100, Assert.Single(RewindVesselHold.Holds).HeldAtUT);

            ParsekFlight next = Flight(new VesselGhoster());
            next.SpawnHost.FilterAndGhostChains(ChainOnTheShip(), 200, out _, out _);
            next.PlaybackHost.RestoreRewindVesselHolds(200);
            Assert.Equal(new[] { ShipPid }, next.reFlyInvokeHolds.Keys.ToArray());
            Assert.True(next.vesselGhoster.IsGhosted(ShipPid));
            Assert.Single(RewindVesselHold.Holds);
            next.PlaybackHost.RestoreRewindVesselHolds(200);
            Assert.Contains(logLines, l => l.Contains("saved=1 restored=0 heldLive=0 alreadyHeld=1"));
        }

        [Fact]
        public void KeepShip_ReplacesAPassedHold_KeepsOneStillAhead_AndHoldsNothingForAReachedClaim()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { ShipHold(200, mark: "old") }, "test");
            Assert.True(RewindVesselHold.KeepShipTakenFromTheWorld(
                ShipHold(900).Entry, "Relay", ShipCopy("new"), 300, "test", VesselSpawner.SeatWhoFlewInAHold));
            Assert.Equal("new", Assert.Single(RewindVesselHold.Holds).Snapshot.GetValue("mark"));
            Assert.False(RewindVesselHold.KeepShipTakenFromTheWorld(
                ShipHold(900).Entry, "Relay", ShipCopy("newer"), 400, "test", VesselSpawner.SeatWhoFlewInAHold));
            Assert.Equal("new", Assert.Single(RewindVesselHold.Holds).Snapshot.GetValue("mark"));
            Assert.False(RewindVesselHold.KeepShipTakenFromTheWorld(
                ShipHold(900, pid: 5u).Entry, "Relay", ShipCopy(), 900, "test", VesselSpawner.SeatWhoFlewInAHold));
            Assert.Single(RewindVesselHold.Holds);
        }

        // ---------------------------------------------------------------- 3. the chain feed

        private sealed class FakeShip : IClaimedVesselRemovalTarget
        {
            internal bool Destroyed;
            public uint PersistentId { get { return ShipPid; } }
            public string VesselName { get { return "Relay"; } }
            public List<string> DetachCrew() { return new List<string>(); }
            public void Destroy() { Destroyed = true; }
            public bool ReleaseCrew(string name) { return false; }
            public int ReattachCrew() { return 0; }
        }

        private static FakeShip ShipInTheScene()
        {
            var ship = new FakeShip();
            VesselGhoster.ResolveClaimedVesselForTesting = pid => pid == ShipPid && !ship.Destroyed
                ? new VesselGhoster.ClaimedVesselForGhosting
                    { Name = "Relay", Snapshot = ShipCopy(), Target = ship, LaunchGuid = ShipGuid }
                : null;
            return ship;
        }

        private static Dictionary<uint, GhostChain> ChainOnTheShip()
        {
            var chain = new GhostChain
            {
                OriginalVesselPid = ShipPid, LaunchGuid = ShipGuid, GhostStartUT = 900, SpawnUT = 1200,
                TipRecordingId = "tip",
            };
            chain.Links.Add(new ChainLink { ut = 900, interactionType = "MERGE", treeId = "tree" });
            return new Dictionary<uint, GhostChain> { { ShipPid, chain } };
        }

        // A stock revert leaves a ship a chain claims in the world for the flight's chain feed. The
        // feed takes it out of the world for good: the save the player leaves with lacks it.
        [Fact]
        public void AShipTheFlightsChainFeedTakes_IsHeldForTheScenesAfterThatFlight()
        {
            FakeShip ship = ShipInTheScene();
            var ghoster = new VesselGhoster();
            ParsekFlight flight = Flight(ghoster);

            int ghosted = flight.SpawnHost.FilterAndGhostChains(ChainOnTheShip(), 100, out _, out _);

            Assert.Equal(1, ghosted);
            Assert.True(ship.Destroyed);
            RewindVesselHold.Hold held = Assert.Single(RewindVesselHold.Holds);
            Assert.Equal(ShipPid, held.Entry.Pid);
            Assert.Equal(ShipGuid, held.Entry.LaunchGuid);
            Assert.Equal(900, held.Entry.FirstClaimUT);
            Assert.NotNull(held.Snapshot);
        }
    }
}
