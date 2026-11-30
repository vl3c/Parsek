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
            Assert.Contains(logLines, l => l.Contains("Rescue pod release pass: due=1 released=1 failed=0"));

            // Released once: the next frame finds nothing due.
            calls.Clear();
            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(900, n => true, pid => calls.Add("prepare"), (h, l) => 1u));
            Assert.Empty(calls);
        }

        [Fact]
        public void ReleaseDue_AFailedSpawn_WarnsOnceAndDropsTheHold()
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                Hold(ReFlyInvokeHold.EvidenceRescue, 500, PodSnapshot())
            }, "test");

            Assert.Equal(0, RewindVesselHold.ReleaseDueRescuePods(600, n => true, null, (h, l) => 0u));
            Assert.Empty(RewindVesselHold.Holds);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Rescue pod release failed"));
        }

        [Fact]
        public void CollectRescuedCrew_ReadsTheSeatedCrewTheRescuesName()
        {
            Assert.Equal(new[] { "Bill Kerman" },
                RewindVesselHold.CollectRescuedCrew(PodSnapshot(), n => n == "Bill Kerman").ToArray());
            Assert.Empty(RewindVesselHold.CollectRescuedCrew(null, n => true));
            Assert.Empty(RewindVesselHold.CollectRescuedCrew(PodSnapshot(), null));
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
