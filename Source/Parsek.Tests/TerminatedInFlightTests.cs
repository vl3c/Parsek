using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship terminated during a flight, from a mod's ship list, ends its recording as one
    /// terminated in the Tracking Station does (todo HAYSTACK-LIST-SKIPS-THE-RULES): the
    /// background recording is closed first and the terminate stamp is the same one.
    /// </summary>
    [Collection("Sequential")]
    public class TerminatedInFlightTests : IDisposable
    {
        private const uint Pid = 100u;
        private const string RecordedGuid = "0123456789abcdef0123456789abcdef";
        private const string SpawnedGuid = "fedcba9876543210fedcba9876543210";
        private readonly List<string> logLines = new List<string>();

        public TerminatedInFlightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static RecordingTree FlightTree(out Recording flown, out Recording member)
        {
            flown = new Recording { RecordingId = "rec_flown", VesselName = "Mothership", VesselPersistentId = 200u };
            member = new Recording
            {
                RecordingId = "rec_probe",
                VesselName = "Probe",
                VesselPersistentId = Pid,
                RecordedVesselGuid = RecordedGuid,
                VesselSnapshot = new ConfigNode("VESSEL"),
            };
            member.Points.Add(new TrajectoryPoint { ut = 100.0 });
            var tree = new RecordingTree { Id = "tree_t", TreeName = "Test", RootRecordingId = "rec_flown", ActiveRecordingId = "rec_flown" };
            tree.AddOrReplaceRecording(flown);
            tree.AddOrReplaceRecording(member);
            tree.BackgroundMap[Pid] = "rec_probe";
            return tree;
        }

        private static bool Stamp(RecordingTree tree, string guid, Recording known, string name = "Probe") =>
            ParsekScenario.StampTreeForTerminalEvent(tree, "active", RecoveredVesselIdentity.FromRawName(name, guid),
                TerminalState.Destroyed, 150.0, Pid, known, keepCommitted: true);

        // catches: an engine left burning on the replay, or the member still sampled after it is gone.
        [Fact]
        public void Member_IsClosedAndLeavesTheBackground()
        {
            RecordingTree tree = FlightTree(out _, out Recording member);
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectLoadedStateForTesting(Pid, "rec_probe");
            recorder.InjectActiveEngineKeysForTesting(Pid,
                FlightRecorder.EncodeEngineKey(4242u, 0), FlightRecorder.EncodeEngineKey(5353u, 1));

            Assert.Equal("rec_probe", recorder.EndTerminatedMember(Pid, 150.0));

            Assert.False(tree.BackgroundMap.ContainsKey(Pid));
            Assert.Contains(member.PartEvents, e => e.eventType == PartEventType.EngineShutdown && e.ut == 150.0);
            // The ending is the caller's: a verdict here would make the terminate stamp a no-op.
            Assert.Null(member.TerminalStateValue);
            Assert.Null(recorder.GetFinalizationCacheForTesting(Pid));
            Assert.Null(recorder.EndTerminatedMember(Pid, 151.0));
            Assert.Null(recorder.EndTerminatedMember(999u, 151.0));
        }

        [Fact]
        public void Member_GetsTheTrackingStationsEnding()
        {
            RecordingTree tree = FlightTree(out Recording flown, out Recording member);
            Assert.True(Stamp(tree, RecordedGuid, member));

            // The same recording, terminated in the Tracking Station while its flight waits.
            RecordingTree waiting = FlightTree(out _, out Recording other);
            PendingTreeSlot.StashPendingTree(waiting);
            Assert.True(ParsekScenario.UpdateRecordingsForTerminalEvent(
                RecoveredVesselIdentity.FromRawName("Probe", RecordedGuid), TerminalState.Destroyed, 150.0, Pid));

            foreach (Recording rec in new[] { member, other })
            {
                Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
                Assert.Equal(150.0, rec.ExplicitEndUT);
                Assert.Null(rec.VesselSnapshot);
            }
            Assert.Equal(other.VesselDestroyed, member.VesselDestroyed);
            Assert.Equal(other.QuietDestroyedEnd, member.QuietDestroyedEnd);
            Assert.Null(flown.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("Updated active tree recording 'Probe' with Destroyed"));
        }

        // catches: a ship Parsek spawned, whose launch guid is not its recording's, keeping a
        // recording that says it still flies.
        [Fact]
        public void SpawnedMember_IsMatchedByTheFlightsOwnMap()
        {
            RecordingTree tree = FlightTree(out _, out Recording member);
            Assert.False(Stamp(tree, SpawnedGuid, null));
            Assert.Null(member.TerminalStateValue);
            Assert.True(Stamp(tree, SpawnedGuid, member));
            Assert.Equal(TerminalState.Destroyed, member.TerminalStateValue);
        }

        // catches: the ship of an earlier, committed flight terminated while another ship of its
        // mission flies on in a copy of that tree. The copy's row replaces the committed one at the
        // commit, so an ending written on it would rewrite the committed recording.
        [Fact]
        public void CommittedRowOfTheFlightsCopy_KeepsItsOwnEnd()
        {
            RecordingTree committed = FlightTree(out _, out Recording saved);
            saved.TerminalStateValue = TerminalState.Orbiting;
            saved.ExplicitEndUT = 120.0;
            RecordingStore.AddCommittedInternal(saved);
            RecordingTree tree = RecordingTree.DeepClone(committed);
            Recording copy = tree.Recordings["rec_probe"];

            Assert.False(Stamp(tree, RecordedGuid, null));
            Assert.Equal(TerminalState.Orbiting, copy.TerminalStateValue);
            Assert.Equal(120.0, copy.ExplicitEndUT);
            Assert.NotNull(copy.VesselSnapshot);
            Assert.Contains(logLines, l => l.Contains("stamped=0 keptCommitted=1"));

            // The one this flight records on in the background does end.
            Assert.True(Stamp(tree, RecordedGuid, copy));
            Assert.Equal(TerminalState.Destroyed, copy.TerminalStateValue);
        }

        [Fact]
        public void RecoveredMember_StaysRecovered()
        {
            RecordingTree tree = FlightTree(out _, out Recording member);
            member.TerminalStateValue = TerminalState.Recovered;
            Assert.False(Stamp(tree, RecordedGuid, member));
            Assert.Equal(TerminalState.Recovered, member.TerminalStateValue);
        }

        [Fact]
        public void OutsideAFlight_NothingIsEnded()
        {
            Assert.False(ParsekFlight.EndTerminatedVessel(null, RecoveredVesselIdentity.FromRawName("Probe"), 150.0));
        }
    }
}
