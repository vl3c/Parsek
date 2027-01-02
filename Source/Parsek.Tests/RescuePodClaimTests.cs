using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-11-30 (todo REWOUND-RESCUE-POD-STAYS-LIVE): a rewind past a committed
    /// rescue holds the stranded vessel the rescued kerbal came from until the pickup, then
    /// brings it back as the empty derelict the committed timeline left behind; a rescue or
    /// part-recovery contract whose completion is committed later cannot be completed earlier.
    /// </summary>
    [Collection("Sequential")]
    public class RescuePodClaimTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RescuePodClaimTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RewindVesselHold.ResetForTesting();
        }

        public void Dispose()
        {
            RewindVesselHold.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private const string PodGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private const uint PodPid = 4242u;

        private static GameAction RescueRow(double ut, string name, string recordingId)
        {
            return new GameAction
            {
                UT = ut, Type = GameActionType.KerbalRescue, KerbalName = name, KerbalRole = "Pilot",
                RecordingId = recordingId, ActionId = "rescue-" + name + "-" + ut
            };
        }

        private static List<ReFlyInvokeHold.CrewedSurvivor> Survivors()
        {
            return new List<ReFlyInvokeHold.CrewedSurvivor>
            {
                new ReFlyInvokeHold.CrewedSurvivor(PodPid, PodGuid, new List<string> { "Bill Kerman" }),
                new ReFlyInvokeHold.CrewedSurvivor(77u, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", new List<string> { "Jeb Kerman" })
            };
        }

        // ---------------- the claim ----------------

        [Fact]
        public void PickupClaim_ClaimsTheVesselCarryingTheKerbal_AtTheRescueUT()
        {
            var rows = new List<GameAction>
            {
                RescueRow(500, "Bill Kerman", "rec-rescue"),
                RescueRow(50, "Jeb Kerman", "rec-old"),            // before the rewind: not a future use
                RescueRow(600, "Val Kerman", ""),                  // ownerless: recovers the whole vessel
                RescueRow(700, "Jeb Kerman", "rec-not-replayed")   // will not play after the rewind
            };
            int skipped;
            List<ReFlyInvokeHold.ChangeClaim> claims = ReFlyInvokeHold.CollectRescuePickupClaims(
                Survivors(), rows, 100, id => id != "rec-not-replayed", out skipped);

            ReFlyInvokeHold.ChangeClaim claim = Assert.Single(claims);
            Assert.Equal(PodPid, claim.Pid);
            Assert.Equal(PodGuid, claim.LaunchGuid);
            Assert.Equal(500.0, claim.UT);
            Assert.Equal("rec-rescue", claim.RecordingId);
            Assert.Equal(ReFlyInvokeHold.ClaimKindRescue, claim.Kind);
            Assert.Equal(2, skipped);
        }

        [Fact]
        public void Classify_HoldsThePodWithRescueEvidence_UntilThePickup()
        {
            int skipped;
            var claims = ReFlyInvokeHold.CollectRescuePickupClaims(
                Survivors(), new List<GameAction> { RescueRow(500, "Bill Kerman", "rec-rescue") }, 100, null, out skipped);
            var survivors = new List<(uint pid, string guid)> { (PodPid, PodGuid), (77u, "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb") };

            int matchedWithoutFuture;
            List<ReFlyHoldEntry> held = ReFlyInvokeHold.Classify(
                survivors, null, new List<Recording>(), new List<GameAction>(), claims, 100, out matchedWithoutFuture);

            ReFlyHoldEntry entry = Assert.Single(held);
            Assert.Equal(PodPid, entry.Pid);
            Assert.Equal(500.0, entry.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, entry.Evidence);
            Assert.Empty(entry.FlyingRecordingIds);

            // Without the rescue claim nothing records the pod, so it stayed live (the gap).
            Assert.Empty(ReFlyInvokeHold.Classify(
                survivors, null, new List<Recording>(), new List<GameAction>(),
                new List<ReFlyInvokeHold.ChangeClaim>(), 100, out matchedWithoutFuture));
        }

        // ---------------- the release ----------------

        private static ConfigNode PodSnapshot()
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("name", "Bill's Shipwreck");
            ConfigNode part = v.AddNode("PART");
            part.AddValue("name", "mk1pod.v2");
            part.AddValue("crew", "Bill Kerman");
            part.AddValue("crew", "Ride Kerman");
            return v;
        }

        private static RewindVesselHold.Hold Hold(string evidence, double claimUT, ConfigNode snapshot, params string[] flying)
        {
            var entry = new ReFlyHoldEntry
            {
                Pid = PodPid, LaunchGuid = PodGuid, FirstClaimUT = claimUT, Evidence = evidence, RecordingId = "rec-rescue"
            };
            entry.FlyingRecordingIds.AddRange(flying);
            return new RewindVesselHold.Hold { Entry = entry, VesselName = "Bill's Shipwreck", Snapshot = snapshot };
        }

        [Fact]
        public void IsDue_OnlyARescueHoldWithACopy_NoFlyingRecording_AtOrPastThePickup()
        {
            Assert.False(RewindVesselHold.IsRescuePodDue(Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()), 499));
            Assert.True(RewindVesselHold.IsRescuePodDue(Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()), 500));
            Assert.False(RewindVesselHold.IsRescuePodDue(Hold(ReFlyInvokeHold.EvidenceChanges, 500, PodSnapshot()), 900));
            Assert.False(RewindVesselHold.IsRescuePodDue(Hold(ReFlyInvokeHold.EvidenceRescue, 500, null), 900));
            // A committed recording that flies the pod brings it back with its own end spawn.
            Assert.False(RewindVesselHold.IsRescuePodDue(Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot(), "rec-pod"), 900));
            Assert.False(RewindVesselHold.IsRescuePodDue(null, 900));
        }

        [Fact]
        public void ReleaseDue_SpawnsTheCopyWithoutTheRescuedCrew_LetsTheHoldGoFirst_AndDropsTheHold()
        {
            var other = Hold(ReFlyInvokeHold.EvidenceChanges, 300, PodSnapshot());
            other.Entry.Pid = 9u;
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()), other
            }, "test");
            var calls = new List<string>();
            HashSet<string> spawnedWithout = null;

            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(499, n => n == "Bill Kerman",
                pid => calls.Add("prepare " + pid), (h, leftOut) => { calls.Add("spawn"); return 1u; }));
            Assert.Empty(calls);

            int released = RewindVesselHold.ReleaseDueRescuePods(500, n => n == "Bill Kerman",
                pid => calls.Add("prepare " + pid),
                (h, leftOut) => { calls.Add("spawn " + h.Entry.Pid); spawnedWithout = leftOut; return PodPid; });

            Assert.Equal(1, released);
            Assert.Equal(new[] { "prepare 4242", "spawn 4242" }, calls.ToArray());
            Assert.Equal(new[] { "Bill Kerman" }, spawnedWithout.ToArray());
            RewindVesselHold.Hold left = Assert.Single(RewindVesselHold.Holds);
            Assert.Equal(9u, left.Entry.Pid);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Rescue pod released as its empty derelict: 'Bill's Shipwreck' pid=4242")
                && l.Contains("crewLeftOut=Bill Kerman"));
            Assert.Contains(logLines, l => l.Contains("Rescue pod release pass: due=1 released=1 alreadyInWorld=0 failed=0"));

            // Released once: the next frame finds nothing due.
            calls.Clear();
            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(900, n => true, pid => calls.Add("prepare"), (h, l) => 1u));
            Assert.Empty(calls);
        }

        [Fact]
        public void ReleaseDue_AFailedSpawn_WarnsAndKeepsTheHold_UntilATryWorks()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot())
            }, "test");

            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(600, n => true, null, (h, l) => 0u));
            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(605, n => true, null, (h, l) => throw new InvalidOperationException("x")));
            RewindVesselHold.Hold kept = Assert.Single(RewindVesselHold.Holds);
            Assert.True(kept.WaitsForPlace);
            Assert.False(RewindVesselHold.HasDueHoldNotYetAsked(RewindVesselHold.Holds, 605)); // the slow clock
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Rescue pod could not be put back, its hold stays"));

            Assert.Equal(1, RewindVesselHold.ReleaseDueRescuePods(610, n => true, null, (h, l) => 77u));
            Assert.Empty(RewindVesselHold.Holds);
        }

        // A pod with parts that are not installed keeps its hold and comes back once they are (S14-G1).
        [Fact]
        public void ReleaseDue_APodWithMissingParts_KeepsItsHold_AndTellsThePlayerOnce()
        {
            var messages = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            VesselSpawner.ResetMissingPartsAnnouncedForTesting();
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = name => false;
            try
            {
                var calls = new List<string>();
                for (int load = 0; load < 2; load++)
                {
                    RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
                    {
                        Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot())
                    }, "test");
                    for (int frame = 0; frame < 2; frame++)
                        Assert.Equal(0, RewindVesselHold.RunRescuePodReleasePass(600 + frame, false, null, null,
                            pid => calls.Add("prepare"), (h, l) => { calls.Add("spawn"); return PodPid; },
                            VesselSpawner.HoldsRescuePodForMissingParts));

                    Assert.Empty(calls);
                    Assert.Single(RewindVesselHold.Holds);
                    Assert.False(RewindVesselHold.HasDueRescuePod(RewindVesselHold.Holds, 700));
                }
                Assert.Contains("stays away until its missing parts are installed", Assert.Single(messages));

                RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
                {
                    Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot())
                }, "test");
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = name => true;
                Assert.Equal(1, RewindVesselHold.RunRescuePodReleasePass(700, false, null, null,
                    null, (h, l) => PodPid, VesselSpawner.HoldsRescuePodForMissingParts));
            }
            finally
            {
                RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
                VesselSpawner.ResetMissingPartsAnnouncedForTesting();
                ParsekLog.ScreenMessageSinkForTesting = null;
            }
        }

        [Fact]
        public void CollectRescuedCrew_ReadsTheSeatedCrewTheRescuesName()
        {
            Assert.Equal(new[] { "Bill Kerman" },
                RewindVesselHold.CollectRescuedCrew(PodSnapshot(), n => n == "Bill Kerman").ToArray());
            Assert.Empty(RewindVesselHold.CollectRescuedCrew(null, n => true));
            Assert.Empty(RewindVesselHold.CollectRescuedCrew(PodSnapshot(), null));
        }

        // ---------------- the world read and the release wiring ----------------

        private static List<(uint pid, string guid, IList<string> crew)> World(params (uint pid, string guid, string[] crew)[] vessels)
        {
            return vessels.Select(v => (v.pid, v.guid, (IList<string>)v.crew.ToList())).ToList();
        }

        [Fact]
        public void WorldRead_ClaimsOnlyTheVesselOfThatLaunchCarryingHim_AndClassifyHoldsIt()
        {
            // The stranded pod, a crewless probe and a relaunch of the same craft (pid baked,
            // other launch) carrying nobody: only the pod carries Bill.
            // (Classify reads the first vessel of a pid, so the pod is listed first here; the
            // claim itself is matched by launch guid whatever the order.)
            var world = World(
                (PodPid, PodGuid, new[] { "Bill Kerman" }),
                (55u, "dddddddddddddddddddddddddddddddd", new string[0]),
                (PodPid, "cccccccccccccccccccccccccccccccc", new string[0]));
            var rows = new List<GameAction> { RescueRow(500, "Bill Kerman", "rec-rescue") };
            int skipped;
            List<ReFlyInvokeHold.ChangeClaim> claims = ParsekScenario.CollectRescueClaimsForWorld(
                world, rows, 100, id => true, out skipped);
            ReFlyInvokeHold.ChangeClaim claim = Assert.Single(claims);
            Assert.Equal(PodGuid, claim.LaunchGuid);
            Assert.Equal(0, skipped);

            // The same survivor list ApplyRewindVesselHolds hands Classify.
            var survivors = world.Select(v => (v.pid, v.guid)).ToList();
            int matchedWithoutFuture;
            List<ReFlyHoldEntry> held = ReFlyInvokeHold.Classify(
                survivors, null, new List<Recording>(), rows, claims, 100, out matchedWithoutFuture);
            ReFlyHoldEntry entry = Assert.Single(held);
            Assert.Equal(PodGuid, entry.LaunchGuid);
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, entry.Evidence);
        }

        [Fact]
        public void ReleasePass_WaitsForThePendingRewindClock()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) }, "test");
            int spawns = 0;
            Assert.Equal(0, RewindVesselHold.RunRescuePodReleasePass(600, true,
                new List<GameAction> { RescueRow(500, "Bill Kerman", "rec-rescue") },
                new List<(uint pid, string guid)>(), null, (h, l) => { spawns++; return 1u; }));
            Assert.Equal(0, spawns);
            Assert.Single(RewindVesselHold.Holds);
        }

        [Fact]
        public void ReleasePass_APodTheLoadedWorldHolds_IsNotSpawnedAgain_TheHoldGoes()
        {
            // Review scenario B: a save written after an earlier release holds the derelict;
            // a hold from a later rewind is still in memory when it loads.
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) }, "test");
            var calls = new List<string>();
            Assert.Equal(0, RewindVesselHold.RunRescuePodReleasePass(600, false,
                new List<GameAction> { RescueRow(500, "Bill Kerman", "rec-rescue") },
                new List<(uint pid, string guid)> { (PodPid, PodGuid) },
                pid => calls.Add("prepare " + pid), (h, l) => { calls.Add("spawn"); return 1u; }));
            Assert.Equal(new[] { "prepare 4242" }, calls.ToArray());
            Assert.Empty(RewindVesselHold.Holds);
            Assert.Contains(logLines, l => l.Contains("Rescue pod release skipped: 'Bill's Shipwreck' pid=4242")
                && l.Contains("already in the loaded world"));
            Assert.Contains(logLines, l => l.Contains("Rescue pod release pass: due=1 released=0 alreadyInWorld=1 failed=0"));
        }

        [Fact]
        public void ReleasePass_ARelaunchOfTheSameCraft_DoesNotCountAsThePod_AndOnlyPickedUpCrewIsLeftOut()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) }, "test");
            HashSet<string> leftOut = null;
            var rows = new List<GameAction>
            {
                RescueRow(500, "Bill Kerman", "rec-rescue"),
                RescueRow(700, "Jeb Kerman", "rec-second")   // from another pod
            };
            Assert.Equal(1, RewindVesselHold.RunRescuePodReleasePass(600, false, rows,
                new List<(uint pid, string guid)> { (PodPid, "cccccccccccccccccccccccccccccccc") },
                null, (h, l) => { leftOut = l; return PodPid; }));
            Assert.Equal(new[] { "Bill Kerman" }, leftOut.ToArray());
            Assert.Empty(RewindVesselHold.Holds);
        }

        // Two missions take one kerbal each: red before the fix, the pod stood live with the second aboard.
        [Fact]
        public void ReleasePass_AnotherKerbalIsPickedUpLater_ThePodStaysHeldUntilThen()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) }, "test");
            var rows = new List<GameAction>
            {
                RescueRow(900, "Ride Kerman", "rec-third"),
                RescueRow(500, "Bill Kerman", "rec-rescue"),
                RescueRow(800, "Ride Kerman", "rec-second"),
            };
            int spawns = 0;
            HashSet<string> leftOut = null;
            var kept = new List<string>();
            int Pass(double ut) => RewindVesselHold.RunRescuePodReleasePass(ut, false, rows, null, null,
                (h, l) => { spawns++; leftOut = l; return PodPid; }, null,
                heldForNextUse: (h, gone) => kept.Add(h.Entry.FirstClaimUT + ":" + string.Join(",", gone)));

            Assert.Equal(0, Pass(600));
            Assert.Equal(0, spawns);
            RewindVesselHold.Hold hold = Assert.Single(RewindVesselHold.Holds);
            Assert.Equal(800, hold.Entry.FirstClaimUT);
            Assert.Equal("rec-second", hold.Entry.RecordingId);
            // Bill is out: only Ride counts as aboard the held pod from here on.
            Assert.Equal(new[] { "Ride Kerman" }, hold.Snapshot.GetNode("PART").GetValues("crew"));
            Assert.Equal(new[] { "800:Bill Kerman" }, kept.ToArray());
            Assert.Contains(logLines, l => l.Contains("Rescue pod held for its next pickup: 'Bill's Shipwreck' pid=4242 pickupUT=500.0")
                && l.Contains("crewTakenOut=Bill Kerman nextPickupUT=800.0 nextKerbal=Ride Kerman"));
            // A rewind to between the two pickups carries it, because its pickup is still ahead.
            Assert.Single(RewindVesselHold.CarryRescueHolds(RewindVesselHold.Holds, null, 650));

            Assert.Equal(0, Pass(700));
            Assert.Equal(0, spawns);
            Assert.Equal(1, Pass(800));
            Assert.Equal(1, spawns);
            Assert.Equal(new[] { "Ride Kerman" }, leftOut.ToArray());
            Assert.Empty(RewindVesselHold.Holds);
        }

        // A hold that also waits for later damage names the ship's own recording, which tells what it is: that stays.
        [Fact]
        public void ReleasePass_ADamagedShipWithALaterPickup_WaitsAndKeepsItsOwnRecording()
        {
            RewindVesselHold.Hold hold = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            hold.Entry.RecordingId = "rec-the-ship";
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
            var rows = new List<GameAction> { RescueRow(800, "Ride Kerman", "rec-second") };
            Assert.Equal(0, RewindVesselHold.RunRescuePodReleasePass(
                600, false, rows, null, null, (h, l) => PodPid, null, isDamagedShip: h => true));
            Assert.Equal(800, Assert.Single(RewindVesselHold.Holds).Entry.FirstClaimUT);
            Assert.Equal("rec-the-ship", RewindVesselHold.Holds[0].Entry.RecordingId);
        }

        // The second kerbal leaves by a dock: the flight that docks brings the pod back with it, so the pickup hold
        // becomes that flight's. Red before the fix: a derelict stood beside the ship that took it. The pickup's own
        // row can come with the dock or later (a crew transfer). With one kerbal the pod is as much the dock's.
        [Theory]
        [InlineData(1500, TerminalState.Orbiting, "chain", 1200)]
        [InlineData(1540, TerminalState.Orbiting, "chain", 1200)]
        [InlineData(1500, TerminalState.Recovered, null, 1200)]
        [InlineData(1500, TerminalState.Destroyed, "changes", 1200)]
        [InlineData(0, TerminalState.Orbiting, "chain", 1200)]
        // A time jump over the pickup and the dock, to before and after the end of that flight.
        [InlineData(1500, TerminalState.Orbiting, "chain", 1550)]
        [InlineData(1500, TerminalState.Recovered, null, 1550)]
        [InlineData(1500, TerminalState.Destroyed, "changes", 1550)]
        [InlineData(1540, TerminalState.Orbiting, "chain", 3000)]
        [InlineData(1500, TerminalState.Recovered, null, 3000)]
        [InlineData(1500, TerminalState.Destroyed, "changes", 3000)]
        public void ReleasePass_AFlightDocksToThePodLater_ThePodIsLeftToIt(
            double rowUT, TerminalState end, string evidence, double firstPassUT)
        {
            var tree = new RecordingTree { Id = "tree-T", TreeName = "Tug", RootRecordingId = "T" };
            Recording Leg(string id, double from, double to) => tree.Recordings[id] = new Recording
            {
                RecordingId = id, TreeId = tree.Id, VesselName = id, VesselPersistentId = 9000u,
                RecordedVesselGuid = "dddddddddddddddddddddddddddddddd",
                ExplicitStartUT = from, ExplicitEndUT = to
            };
            Leg("T", 1100, 1500).ChildBranchPointId = "bp-dock";
            Recording merged = Leg("T-merged", 1500, 1600);
            merged.ParentBranchPointId = "bp-dock";
            merged.TerminalStateValue = end;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock", Type = BranchPointType.Dock, UT = 1500,
                TargetVesselPersistentId = PodPid, TargetVesselGuid = PodGuid,
                ParentRecordingIds = new List<string> { "T" }, ChildRecordingIds = new List<string> { "T-merged" }
            });
            RecordingStore.ResetForTesting();
            try
            {
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values) RecordingStore.AddCommittedInternal(rec);
                // The rewind landed at 1000, before the tug's launch: it is on its way when the first pickup is due.
                PlaybackScopeTracker.ResetForTesting();
                PlaybackScopeTracker.NotePlayheadSweep(RecordingStore.CommittedRecordings, 1000);
                RewindVesselHold.Hold hold = Hold(ReFlyInvokeHold.EvidenceRescue, 1200, PodSnapshot());
                RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
                var rows = new List<GameAction> { RescueRow(1200, "Bill Kerman", "rec-rescue") };
                if (rowUT > 0) rows.Add(RescueRow(rowUT, "Ride Kerman", "T-merged"));
                int spawns = 0;
                var kept = new List<string>();
                int Pass(double ut) => RewindVesselHold.RunRescuePodReleasePass(ut, false, rows, null, null,
                    (h, l) => { spawns++; return PodPid; }, null,
                    heldForNextUse: (h, gone) => kept.Add(h.Entry.FirstClaimUT + ":" + string.Join(",", gone)),
                    nextUseOf: h => ParsekScenario.NextUseOfHeldShip(h, h.Entry.FirstClaimUT));

                foreach (double ut in new[] { 1150, firstPassUT, 1300, 1500, 1541, 1700, 3001 })
                    if (ut <= 1150 || ut >= firstPassUT) Pass(ut);
                Assert.Equal(0, spawns);
                Assert.Same(hold, Assert.Single(RewindVesselHold.Holds));
                Assert.Equal(1500, hold.Entry.FirstClaimUT);
                Assert.NotEqual(ReFlyInvokeHold.EvidenceRescue, hold.Entry.Evidence);
                if (evidence != null) Assert.Equal(evidence, hold.Entry.Evidence);
                bool rideOutToo = rowUT > 0 && firstPassUT >= rowUT;
                Assert.Equal("1500:Bill Kerman" + (rideOutToo ? ",Ride Kerman" : ""), Assert.Single(kept));
                Assert.Equal(rideOutToo ? new string[0] : new[] { "Ride Kerman" },
                    hold.Snapshot.GetNode("PART").GetValues("crew"));
                Assert.Contains(logLines, l => l.Contains("Rescue pod left to the flight that uses it next: 'Bill's Shipwreck' pid=4242")
                    && l.Contains("nextUseUT=1500.0 evidence=" + hold.Entry.Evidence));

                // Another launch of the pod's craft carries its pid: the dock is not this pod's.
                RewindVesselHold.Hold twin = Hold(ReFlyInvokeHold.EvidenceRescue, 1200, PodSnapshot());
                twin.Entry.LaunchGuid = "eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee";
                Assert.Null(ParsekScenario.NextUseOfHeldShip(twin, 1200));
            }
            finally
            {
                RecordingStore.ResetForTesting();
                PlaybackScopeTracker.ResetForTesting();
            }
        }

        // An EVA pickup before the dock comes first; a read that throws leaves the pickups as they were.
        [Fact]
        public void ReleasePass_APickupBeforeTheDock_ComesFirst_AndAFailedReadCountsPickupsOnly()
        {
            var rows = new List<GameAction> { RescueRow(500, "Bill Kerman", "rec-rescue"), RescueRow(800, "Ride Kerman", "rec-second") };
            var dock = new ReFlyHoldEntry { Pid = PodPid, FirstClaimUT = 900, RecordingId = "rec-tug", Evidence = ReFlyInvokeHold.EvidenceChanges };
            int spawns = 0;
            int Pass(double ut, Func<RewindVesselHold.Hold, ReFlyHoldEntry> use) => RewindVesselHold.RunRescuePodReleasePass(
                ut, false, rows, null, null, (h, l) => { spawns++; return PodPid; }, null, nextUseOf: use);

            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) }, "test");
            Pass(500, h => dock);
            Assert.Equal(800, Assert.Single(RewindVesselHold.Holds).Entry.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceRescue, RewindVesselHold.Holds[0].Entry.Evidence);
            Pass(800, h => dock);
            Assert.Equal(900, Assert.Single(RewindVesselHold.Holds).Entry.FirstClaimUT);
            Assert.Equal("rec-tug", RewindVesselHold.Holds[0].Entry.RecordingId);
            Pass(950, h => dock);
            Assert.Equal(0, spawns);

            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) }, "test");
            Pass(500, h => throw new InvalidOperationException("boom"));
            Assert.Contains(logLines, l => l.Contains("could not be read, only its pickups count: InvalidOperationException: boom"));
            Assert.Equal(1, Pass(800, null));
        }

        // The same after the hold moved on to a flight that docks to the wreck: the session's copy has lost
        // the kerbal the landed world still has aboard, so the landed save's own hold comes back beside it.
        [Fact]
        public void AddLandedRescueHolds_TheSessionWaitsForALaterDock_TheEarlierPickupIsAdded()
        {
            ConfigNode node = ParsekNodeWithHolds(Hold(ReFlyInvokeHold.EvidenceChanges, 800, PodSnapshot()));
            var landed = new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot()) };
            Assert.Equal(1, RewindVesselHold.AddLandedRescueHolds(node, landed));
            Assert.Equal(500, Assert.Single(RewindVesselHold.CarryRescueHolds(
                new List<RewindVesselHold.Hold>(), RewindVesselHold.LoadFrom(node), 200)).Entry.FirstClaimUT);

            node = ParsekNodeWithHolds(Hold(ReFlyInvokeHold.EvidenceChanges, 400, PodSnapshot()));
            Assert.Equal(0, RewindVesselHold.AddLandedRescueHolds(node, landed));
        }

        // A launch made while the pod waited for its first pickup, rewound after the hold moved on to the second:
        // that world owes the first pickup, with both kerbals aboard.
        [Fact]
        public void CarryRescueHolds_TheLandedSaveOwesTheEarlierPickup_ItsHoldComesBack()
        {
            var movedOn = Hold(ReFlyInvokeHold.EvidenceRescue, 800, PodSnapshot());
            var landed = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            ConfigNode node = ParsekNodeWithHolds(movedOn);
            Assert.Equal(1, RewindVesselHold.AddLandedRescueHolds(node, new List<RewindVesselHold.Hold> { landed, landed }));
            Assert.Equal(0, RewindVesselHold.AddLandedRescueHolds(node, new List<RewindVesselHold.Hold> { landed }));
            var memory = new List<RewindVesselHold.Hold> { movedOn };
            List<RewindVesselHold.Hold> saved = RewindVesselHold.LoadFrom(node);

            // The Discard of a Re-Fly knows its clock at the load.
            Assert.Equal(500, Assert.Single(RewindVesselHold.CarryRescueHolds(memory, saved, 200)).Entry.FirstClaimUT);
            Assert.Equal(800, Assert.Single(RewindVesselHold.CarryRescueHolds(memory, saved, 650)).Entry.FirstClaimUT);

            // A plain rewind knows it only when it adds the carried holds to its own.
            List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryRescueHolds(memory, saved, double.NaN);
            Assert.Equal(new double[] { 800, 500 }, carried.Select(h => h.Entry.FirstClaimUT).ToArray());
            int added;
            Assert.Equal(500, Assert.Single(RewindVesselHold.MergeCarriedRescueHolds(null, carried, 200, null, out added)).Entry.FirstClaimUT);
            Assert.Equal(1, added);
            Assert.Equal(800, Assert.Single(RewindVesselHold.MergeCarriedRescueHolds(null, carried, 650, null, out added)).Entry.FirstClaimUT);
            Assert.Equal(1, added);
        }

        [Theory]
        [InlineData(4242u, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]   // same launch
        [InlineData(1u, "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]      // same launch, re-pidded
        [InlineData(4242u, "cccccccccccccccccccccccccccccccc", false)]  // relaunch of the craft
        [InlineData(4242u, null, true)]                                  // guid unknown: pid decides
        [InlineData(5u, null, false)]
        public void IsHeldVesselInWorld_GuidAware(uint pid, string guid, bool expected)
        {
            var entry = new ReFlyHoldEntry { Pid = PodPid, LaunchGuid = PodGuid };
            Assert.Equal(expected, RewindVesselHold.IsHeldVesselInWorld(entry,
                new List<(uint pid, string guid)> { (pid, guid) }));
            var noGuid = new ReFlyHoldEntry { Pid = PodPid };
            Assert.Equal(pid == PodPid, RewindVesselHold.IsHeldVesselInWorld(noGuid,
                new List<(uint pid, string guid)> { (pid, guid) }));
        }

        [Fact]
        public void CollectRescuedByUT_OnlyPickupsAtOrBeforeNow()
        {
            var rows = new List<GameAction>
            {
                RescueRow(500, "Bill Kerman", "r1"), RescueRow(800, "Ride Kerman", "r2"),
                new GameAction { UT = 100, Type = GameActionType.KerbalHire, KerbalName = "Val Kerman" }
            };
            Assert.Equal(new[] { "Bill Kerman" }, RewindVesselHold.CollectRescuedByUT(rows, 500).ToArray());
            Assert.Equal(2, RewindVesselHold.CollectRescuedByUT(rows, 800).Count);
            Assert.Empty(RewindVesselHold.CollectRescuedByUT(rows, 499));
            Assert.Empty(RewindVesselHold.CollectRescuedByUT(null, 900));
        }

        // A revert to a launch made before the pickup, after memory left the pod to the flight that docks to it.
        [Fact]
        public void InSessionLoad_ASaveThatWaitsForAnEarlierPickup_BeatsTheHoldMemoryLeftToTheDock()
        {
            var memory = new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceChanges, 1500, PodSnapshot()) };
            var early = new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 1200, PodSnapshot()) };
            Assert.Same(early[0], Assert.Single(RewindVesselHold.MergeRescueHoldsFromSave(memory, early)));
            var late = new List<RewindVesselHold.Hold> { Hold(ReFlyInvokeHold.EvidenceRescue, 1600, PodSnapshot()) };
            Assert.Same(memory[0], Assert.Single(RewindVesselHold.MergeRescueHoldsFromSave(memory, late)));
        }

        [Fact]
        public void InSessionLoad_RescueHoldsFollowTheSave_OtherHoldsStayMemorys()
        {
            var chainA = Hold(ReFlyInvokeHold.EvidenceChanges, 300, PodSnapshot()); chainA.Entry.Pid = 1u;
            var rescueP = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            var chainB = Hold(ReFlyInvokeHold.EvidenceChanges, 300, PodSnapshot()); chainB.Entry.Pid = 2u;
            var rescueQ = Hold(ReFlyInvokeHold.EvidenceRescue, 700, PodSnapshot()); rescueQ.Entry.Pid = 3u;

            // Review scenario A: memory released P (no rescue hold), the launch save still has it.
            List<RewindVesselHold.Hold> reverted = RewindVesselHold.MergeRescueHoldsFromSave(
                new List<RewindVesselHold.Hold> { chainA },
                new List<RewindVesselHold.Hold> { rescueP, chainB });
            Assert.Equal(new uint[] { 1u, PodPid }, reverted.Select(h => h.Entry.Pid).ToArray());

            // A save written after the release carries none: memory's rescue hold goes.
            List<RewindVesselHold.Hold> later = RewindVesselHold.MergeRescueHoldsFromSave(
                new List<RewindVesselHold.Hold> { chainA, rescueP }, new List<RewindVesselHold.Hold>());
            Assert.Equal(new uint[] { 1u }, later.Select(h => h.Entry.Pid).ToArray());

            List<RewindVesselHold.Hold> swapped = RewindVesselHold.MergeRescueHoldsFromSave(
                new List<RewindVesselHold.Hold> { chainA, rescueP }, new List<RewindVesselHold.Hold> { rescueQ });
            Assert.Equal(new uint[] { 1u, 3u }, swapped.Select(h => h.Entry.Pid).ToArray());
        }

        // Review blocker: a plain rewind held the pod; a later Re-Fly start or Discard Re-fly
        // lands in a rewind point's world written while it was held, so it has no pod.
        [Theory]
        [InlineData((int)EarlyLoadKind.ReFlyStart)]
        [InlineData((int)EarlyLoadKind.DiscardReFly)]
        public void ClearingLoad_CarriesTheRescueHold_WhenTheLandedWorldLacksThePod(int kindValue)
        {
            var kind = (EarlyLoadKind)kindValue;
            var chain = Hold(ReFlyInvokeHold.EvidenceChanges, 300, PodSnapshot()); chain.Entry.Pid = 1u;
            var rescue = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            var memory = new List<RewindVesselHold.Hold> { chain, rescue };
            var podless = new List<(uint pid, string guid)> { (7u, "dddddddddddddddddddddddddddddddd") };

            double landing = ParsekScenario.ResolveRescueCarryLandingUT(kind, 300);
            Assert.Equal(300, landing);
            List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryRescueHolds(
                memory, new List<RewindVesselHold.Hold>(), landing, podless);
            Assert.Equal(new uint[] { PodPid }, carried.Select(h => h.Entry.Pid).ToArray());

            // Memory released it already, the rewind point's own node still holds it.
            carried = RewindVesselHold.CarryRescueHolds(
                new List<RewindVesselHold.Hold> { chain }, new List<RewindVesselHold.Hold> { rescue }, landing, podless);
            Assert.Equal(new uint[] { PodPid }, carried.Select(h => h.Entry.Pid).ToArray());

            // The pickup is not after the landed clock, or the landed world has the pod: nothing.
            Assert.Empty(RewindVesselHold.CarryRescueHolds(memory, null,
                ParsekScenario.ResolveRescueCarryLandingUT(kind, 500), podless));
            Assert.Empty(RewindVesselHold.CarryRescueHolds(memory, null, landing,
                new List<(uint pid, string guid)> { (PodPid, PodGuid) }));
        }

        [Theory]
        [InlineData((int)LoadKind.PlainRewind)]
        [InlineData((int)LoadKind.ReFlyStart)]
        [InlineData((int)LoadKind.DiscardReFly)]
        public void PolicyCell_ClearsButNamesTheRescueCarry(int kindValue)
        {
            var kind = (LoadKind)kindValue;
            LoadReconcileDecision d = LoadReconcilePolicy.Decide(kind, LoadStateCategory.RewindVesselHolds);
            Assert.Equal(LoadReconcileAction.Clear, d.Action);
            Assert.Contains("RewindVesselHold.CarryRescueHolds", d.Reason);
        }

        [Fact]
        public void PlainRewind_CarriesEveryRescueHold_AndTheRecomputeMergesThemByItsRewindUT()
        {
            Assert.True(double.IsNaN(ParsekScenario.ResolveRescueCarryLandingUT(EarlyLoadKind.PlainRewind, 300)));
            var rescue = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            var late = Hold(ReFlyInvokeHold.EvidenceRescue, 900, PodSnapshot()); late.Entry.Pid = 5u;
            List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryRescueHolds(
                new List<RewindVesselHold.Hold> { rescue, late }, null, double.NaN, null);
            Assert.Equal(2, carried.Count);

            var computed = Hold(ReFlyInvokeHold.EvidenceFlies, 200, PodSnapshot()); computed.Entry.Pid = 9u;
            int added;
            List<RewindVesselHold.Hold> merged = RewindVesselHold.MergeCarriedRescueHolds(
                new List<RewindVesselHold.Hold> { computed }, carried, 600,
                new List<(uint pid, string guid)>(), out added);
            Assert.Equal(new uint[] { 9u, 5u }, merged.Select(h => h.Entry.Pid).ToArray());
            Assert.Equal(1, added);

            // The recompute found the pod itself (it is in the rewind save's world): one hold.
            var fresh = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            merged = RewindVesselHold.MergeCarriedRescueHolds(
                new List<RewindVesselHold.Hold> { fresh }, carried, 100, null, out added);
            Assert.Equal(new uint[] { PodPid, 5u }, merged.Select(h => h.Entry.Pid).ToArray());
            Assert.Same(fresh, merged[0]);
        }

        // Todo REWOUND-RESCUE-POD-LOST-AT-REWIND-TO-A-LAUNCH-MADE-WHILE-HELD: a plain rewind held
        // the pod, the player launched L while it was held, the release brought the pod back and
        // dropped the hold, then the player rewound to L. The OnLoad node is the session's
        // (released: no hold) spliced around L's world (no pod); only L's own node still holds it.
        private static ConfigNode ParsekNodeWithHolds(params RewindVesselHold.Hold[] holds)
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", nameof(ParsekScenario));
            RewindVesselHold.ResetForTesting();
            RewindVesselHold.Replace(holds, "test");
            RewindVesselHold.SaveInto(node);
            RewindVesselHold.ResetForTesting();
            return node;
        }

        [Fact]
        public void RewindToALaunchMadeWhileHeld_TheSpliceKeepsTheLaunchSavesRescueHold_AndTheLoadCarriesIt()
        {
            var rescue = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            var chain = Hold(RewindVesselHold.EvidenceChain, 400, PodSnapshot()); chain.Entry.Pid = 1u;
            ConfigNode launchSaveNode = ParsekNodeWithHolds(rescue, chain);
            ConfigNode sessionNode = ParsekNodeWithHolds();
            logLines.Clear();

            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(launchSaveNode, sessionNode));

            // The launch save's other holds come over too, marked as its own: its world lacks those
            // ships as well (HeldShipsStayHeldTests has their half of the load).
            List<RewindVesselHold.Hold> loaded = RewindVesselHold.LoadFrom(launchSaveNode);
            Assert.Equal(new uint[] { 1u, PodPid }, loaded.Select(h => h.Entry.Pid).ToArray());
            Assert.True(loaded[0].InLandedSave);
            Assert.False(loaded[1].InLandedSave);
            loaded.RemoveAt(0);
            Assert.Equal(500, loaded[0].Entry.FirstClaimUT);
            Assert.NotNull(loaded[0].Snapshot);
            Assert.Contains(logLines, l => l.Contains("[RewindSave]")
                && l.Contains("splice kept the landed save's own rescue pickup holds: landed=1 added=1"));

            // The plain rewind's load carries it (memory released it), and the recompute over L's
            // world (no pod, so it finds nothing) keeps it until the pickup.
            var podless = new List<(uint pid, string guid)> { (7u, "dddddddddddddddddddddddddddddddd") };
            List<RewindVesselHold.Hold> carried = RewindVesselHold.CarryRescueHolds(
                new List<RewindVesselHold.Hold>(), loaded, double.NaN, podless);
            int added;
            List<RewindVesselHold.Hold> merged = RewindVesselHold.MergeCarriedRescueHolds(
                new List<RewindVesselHold.Hold>(), carried, 300, podless, out added);
            Assert.Equal(new uint[] { PodPid }, merged.Select(h => h.Entry.Pid).ToArray());
            Assert.Equal(1, added);

            // A rewind to a save written after the pickup, or into a world that has the pod, keeps none.
            Assert.Empty(RewindVesselHold.MergeCarriedRescueHolds(
                new List<RewindVesselHold.Hold>(), carried, 600, podless, out added));
            Assert.Empty(RewindVesselHold.CarryRescueHolds(
                null, loaded, double.NaN, new List<(uint pid, string guid)> { (PodPid, PodGuid) }));
        }

        [Fact]
        public void Splice_TheSessionsOwnHoldOfThePodWins_AndALandedSaveWithoutRescueHoldsAddsNothing()
        {
            var landedRescue = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            var sessionRescue = Hold(ReFlyInvokeHold.EvidenceRescue, 450, PodSnapshot());
            var other = Hold(ReFlyInvokeHold.EvidenceRescue, 800, PodSnapshot()); other.Entry.Pid = 5u;
            ConfigNode target = ParsekNodeWithHolds(landedRescue, other);
            logLines.Clear();
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(target, ParsekNodeWithHolds(sessionRescue)));
            List<RewindVesselHold.Hold> loaded = RewindVesselHold.LoadFrom(target);
            Assert.Equal(new uint[] { PodPid, 5u }, loaded.Select(h => h.Entry.Pid).ToArray());
            Assert.Equal(450, loaded[0].Entry.FirstClaimUT);
            Assert.Contains(logLines, l => l.Contains("rescue pickup holds: landed=2 added=1"));

            var chain = Hold(RewindVesselHold.EvidenceChain, 400, PodSnapshot());
            target = ParsekNodeWithHolds(chain);
            logLines.Clear();
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(target, ParsekNodeWithHolds()));
            Assert.False(RewindVesselHold.IsRescueHold(Assert.Single(RewindVesselHold.LoadFrom(target))));
            Assert.DoesNotContain(logLines, l => l.Contains("rescue pickup holds"));

            // The session's rescue hold of a ship the landed save holds for another use stays.
            target = ParsekNodeWithHolds(chain);
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(target, ParsekNodeWithHolds(sessionRescue)));
            Assert.True(RewindVesselHold.IsRescueHold(Assert.Single(RewindVesselHold.LoadFrom(target))));

            Assert.Equal(0, RewindVesselHold.AddLandedRescueHolds(null, new List<RewindVesselHold.Hold> { landedRescue }));
            Assert.Equal(0, RewindVesselHold.AddLandedRescueHolds(new ConfigNode("SCENARIO"), null));
        }

        // Review of PR #2964: a hold carried from a launch save written before the release
        // predates what the session did with the released derelict. A committed dock to it (or a
        // recording that flies or recovers it) carries the pod; releasing the stale hold too
        // would bring back a second copy or a pod the timeline recovered.
        [Fact]
        public void CarriedRescueHold_ThePodACommittedFlightDocksTo_IsDropped_OthersStay()
        {
            var rescue = Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot());
            var other = Hold(ReFlyInvokeHold.EvidenceRescue, 800, PodSnapshot());
            other.Entry.Pid = 5u; other.Entry.LaunchGuid = "cccccccccccccccccccccccccccccccc";
            var carried = new List<RewindVesselHold.Hold> { rescue, other };
            var dock = new ReFlyInvokeHold.ChangeClaim
            {
                Pid = PodPid, LaunchGuid = PodGuid, UT = 550, RecordingId = "rec-tug", Kind = "dock"
            };

            List<(uint pid, string guid)> pods = RewindVesselHold.CollectRescuePodIdentities(carried);
            Assert.Equal(new uint[] { PodPid, 5u }, pods.Select(p => p.pid).ToArray());
            int matched, fliesNotReplayed;
            List<ReFlyHoldEntry> uses = ReFlyInvokeHold.Classify(
                pods, null, new List<Recording>(), new List<GameAction>(),
                new List<ReFlyInvokeHold.ChangeClaim> { dock }, 300, null, out matched, out fliesNotReplayed);
            logLines.Clear();
            int dropped;
            List<RewindVesselHold.Hold> kept = RewindVesselHold.DropRescueHoldsTheFutureUses(carried, uses, null, out dropped);
            Assert.Equal(1, dropped);
            Assert.Equal(new uint[] { 5u }, kept.Select(h => h.Entry.Pid).ToArray());
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Carried rescue pickup hold dropped") && l.Contains("pid=" + PodPid));

            // A ghost chain keyed on the pod drops it too; with no use at all both stay.
            kept = RewindVesselHold.DropRescueHoldsTheFutureUses(carried, null, new HashSet<uint> { 5u }, out dropped);
            Assert.Equal(new uint[] { PodPid }, kept.Select(h => h.Entry.Pid).ToArray());
            kept = RewindVesselHold.DropRescueHoldsTheFutureUses(carried, new List<ReFlyHoldEntry>(), null, out dropped);
            Assert.Equal(2, kept.Count);
            Assert.Equal(0, dropped);

            // A rescue-evidence entry for the pod is not a use of its own.
            var rescueUse = new ReFlyHoldEntry { Pid = PodPid, Evidence = ReFlyInvokeHold.EvidenceRescue };
            kept = RewindVesselHold.DropRescueHoldsTheFutureUses(
                carried, new List<ReFlyHoldEntry> { rescueUse }, null, out dropped);
            Assert.Equal(2, kept.Count);
        }

        [Fact]
        public void Wiring_TheLiveWrappersCallTheTestedCores()
        {
            string root = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 5; i++) root = System.IO.Path.GetDirectoryName(root.TrimEnd('/', '\\'));
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(root,
                "Source", "Parsek", "Controllers", "ParsekScenario.RewindVesselHold.cs"))).Replace("\r\n", "\n");

            string apply = Between(text, "private int ApplyRewindVesselHolds(", "internal sealed class CommittedFutureUseScan");
            string scanCore = Between(text, "internal static CommittedFutureUseScan ScanCommittedFutureUses(",
                "internal static CommittedFutureUseScan ScanLiveCommittedFutureUses(");
            int read = scanCore.IndexOf("CollectRescueClaimsForWorld(\n                world, els", StringComparison.Ordinal);
            int add = scanCore.IndexOf("changeClaims.AddRange(rescueClaims);", StringComparison.Ordinal);
            int scanClassify = scanCore.IndexOf("ReFlyInvokeHold.Classify(", StringComparison.Ordinal);
            Assert.True(read >= 0 && read < add && add < scanClassify, "the rescue claims join the change claims before Classify");
            int scan = apply.IndexOf("ScanLiveCommittedFutureUses(\n                ReadVesselCrews(protoVessels)", StringComparison.Ordinal);
            int classify = apply.IndexOf("ReFlyInvokeHold.Classify(", StringComparison.Ordinal);
            Assert.True(scan >= 0 && scan < classify, "the rewind hold reads the shared scan before the carried pods' uses");

            string release = Between(text, "private static void ReleaseDueRescuePods(double currentUT)", "ReadFlightGlobalsReadyCore()\n        {");
            Assert.Contains("RewindVesselHold.RunRescuePodReleasePass(", release);
            Assert.Contains("RecordingStore.RewindUTAdjustmentPending", release);
            Assert.Contains("CollectSurvivingVesselIdentities(protoVessels)", release);
            Assert.Contains("preserveIdentity: true", release);
            Assert.Contains("VesselSpawner.HoldsRescuePodForMissingParts", release);
            Assert.Contains("hold => NextUseOfHeldShip(hold, hold.Entry.FirstClaimUT)", release);

            string load = Between(text, "private static void LoadRewindVesselHolds(", "private static int CountRescueHolds(");
            Assert.Contains("RewindVesselHold.MergeRescueHoldsFromSave(", load);
            string clear = Between(load, "case LoadReconcileAction.Clear:", "default:");
            Assert.Contains("RewindVesselHold.CarryRescueHolds(", clear);
            Assert.Contains("ResolveRescueCarryLandingUT(", clear);

            int podUses = apply.IndexOf("RewindVesselHold.CollectRescuePodIdentities(carriedRescueHolds)", StringComparison.Ordinal);
            int drop = apply.IndexOf("RewindVesselHold.DropRescueHoldsTheFutureUses(", StringComparison.Ordinal);
            int carry = apply.IndexOf("RewindVesselHold.MergeCarriedRescueHolds(", StringComparison.Ordinal);
            Assert.True(classify < podUses && podUses < drop && drop < carry,
                "the carried rescue holds lose a pod the committed future uses before they join the recompute's holds");
            int replace = apply.IndexOf("RewindVesselHold.Replace(withCarried, source);", StringComparison.Ordinal);
            Assert.True(classify < carry && carry < replace, "the carried rescue holds join the recompute's holds");
        }

        private static string Between(string text, string start, string end)
        {
            int s = text.IndexOf(start, StringComparison.Ordinal);
            Assert.True(s >= 0, "missing " + start);
            int e = text.IndexOf(end, s + start.Length, StringComparison.Ordinal);
            Assert.True(e > s, "missing " + end);
            return text.Substring(s, e - s);
        }

        // ---------------- no early completion of a recovery contract ----------------

        private static CommittedFutureEntry Completion(double ut, string recordingId)
        {
            return new CommittedFutureEntry(CommittedFutureKind.ContractComplete, "guid-1", ut, recordingId, "Rescue");
        }

        [Fact]
        public void RecoveryCompletion_RefusedWhileACommittedCompletionIsAhead_UnlessTheReFlyReplacesIt()
        {
            Assert.True(ContractEarlyFailPatch.DecideRecoveryCompletion("guid-1", "Rescue Bill", 100, null, _ => false));

            Assert.False(ContractEarlyFailPatch.DecideRecoveryCompletion(
                "guid-1", "Rescue Bill", 100, Completion(500, "rec-rescue"), _ => false));
            Assert.Contains(logLines, l => l.Contains("[ContractEarlyFailPatch]")
                && l.Contains("refusing early completion of recovery contract \"Rescue Bill\"")
                && l.Contains("committed completion ut=500"));

            // The live Re-Fly session replaces the recording that completed it: the attempt may.
            Assert.True(ContractEarlyFailPatch.DecideRecoveryCompletion(
                "guid-1", "Rescue Bill", 100, Completion(500, "rec-rescue"), id => id == "rec-rescue"));
        }
    }
}
