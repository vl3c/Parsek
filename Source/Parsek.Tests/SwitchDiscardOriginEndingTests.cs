using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// todo LOOK-AT-SHIP-STOPS-ITS-RECORDING: switching to a background member gives its recording
    /// an ending because the continuation segment takes over. When that segment is discarded in
    /// flight nothing takes over, so the ending goes too and the member is background recorded
    /// again. A stashed (finalized) tree, a restore clone and an ending the switch did not give
    /// keep it.
    /// </summary>
    [Collection("Sequential")]
    public class SwitchDiscardOriginEndingTests : IDisposable
    {
        private const uint MemberPid = 4242u;

        private readonly List<string> logLines = new List<string>();

        public SwitchDiscardOriginEndingTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            ResetAll();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == MemberPid);
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            SetFlightInstance(null);
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
        }

        [Fact]
        public void InFlightDiscard_ReopensTheMembersRecording()
        {
            RecordingTree tree = SwitchToMember(out Recording ship, out Recording member,
                out ParsekFlight flight);
            SetFlightInstance(flight);

            Discard();

            Assert.Null(member.TerminalStateValue);
            Assert.Null(member.TerminalPosition);
            Assert.Null(member.ChildBranchPointId);
            Assert.Contains(logLines, l => l.Contains("[PredictedTakeover]")
                && l.Contains("Recording reopened after a discarded switch")
                && l.Contains("rec=rec_member") && l.Contains("previousTerminal=Landed"));

            // The player goes back to the ship; any save and load rebuilds the map from the rows.
            tree.ActiveRecordingId = ship.RecordingId;
            tree.RebuildBackgroundMap();
            Assert.True(tree.BackgroundMap.ContainsKey(MemberPid),
                "the member's recording must go on in the background after the discard");
        }

        [Fact]
        public void StashedTreeDiscard_KeepsTheEnding()
        {
            // After a scene exit the tree is finalized and nothing would end the row again.
            RecordingTree tree = SwitchToMember(out _, out Recording member, out _);
            PendingTreeSlot.StashPendingTree(tree);

            Discard();

            Assert.Equal(TerminalState.Landed, member.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]")
                && l.Contains("not reopened: reason=tree-not-flying"));
        }

        [Fact]
        public void InFlightDiscard_AfterTheMemberDockedAway_KeepsTheEnding()
        {
            // The member docked into another ship during the discarded switch: its vessel is gone,
            // so a reopened row would be ended Destroyed, crew dead, by the next commit.
            RecordingTree tree = SwitchToMember(out Recording ship, out Recording member,
                out ParsekFlight flight);
            SetFlightInstance(flight);
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => pid == ship.VesselPersistentId);

            Discard();

            Assert.Equal(TerminalState.Landed, member.TerminalStateValue);
            Assert.False(tree.BackgroundMap.ContainsKey(MemberPid));
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]")
                && l.Contains("not reopened: reason=vessel-gone"));
        }

        [Fact]
        public void EndingTheSwitchDidNotGive_IsNotNamedAndStays()
        {
            var member = Rec("rec_member", MemberPid);
            member.TerminalStateValue = TerminalState.Splashed;
            Vessel v = Vessel(MemberPid, alive: true, body: null);
            v.situation = global::Vessel.Situations.LANDED;
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));

            Assert.False(Stamp(flight, member, v));
            Assert.Equal(TerminalState.Splashed, member.TerminalStateValue);
        }

        [Theory]
        [InlineData(null, true, false, true, true, true, "switch-stamped-no-ending")]
        [InlineData("m", true, true, true, true, true, "committed-restore-clone")]
        [InlineData("m", false, false, true, true, true, "tree-not-flying")]
        [InlineData("m", true, false, false, true, true, "recording-gone")]
        [InlineData("m", true, false, true, false, true, "no-ending")]
        [InlineData("m", true, false, true, true, false, "vessel-gone")]
        [InlineData("m", true, false, true, true, true, null)]
        public void ClassifyReopenAfterDiscard_Cells(
            string stampedId, bool flying, bool clone, bool hasRec, bool ended, bool vesselInWorld,
            string expected)
        {
            Recording rec = hasRec ? Rec("m", MemberPid) : null;
            if (hasRec && ended)
                rec.TerminalStateValue = TerminalState.Orbiting;
            Assert.Equal(expected,
                SwitchSegmentAttempts.ClassifyReopenAfterDiscard(
                    stampedId, rec, flying, clone, vesselInWorld));
        }

        [Fact]
        public void Session_EndingStampedRecordingId_RoundTripsAndIsOptional()
        {
            var session = new SwitchSegmentSession
            {
                SessionId = Guid.NewGuid(), IntentId = Guid.NewGuid(), TreeId = "t1",
                ParentRecordingId = "p", ActiveSegmentRecordingId = "s", SwitchUT = 1.0,
                EntryReason = SwitchSegmentEntryReason.MapSwitchTo,
                EndingStampedRecordingId = "rec_member"
            };
            var node = new ConfigNode("SCENARIO");
            session.SaveInto(node);
            ConfigNode saved = node.GetNode(SwitchSegmentSession.NodeName);
            Assert.Equal("rec_member",
                Loaded(saved).EndingStampedRecordingId);

            session.EndingStampedRecordingId = null;
            node = new ConfigNode("SCENARIO");
            session.SaveInto(node);
            saved = node.GetNode(SwitchSegmentSession.NodeName);
            Assert.False(saved.HasValue("endingStampedRecordingId"));
            Assert.Null(Loaded(saved).EndingStampedRecordingId);
        }

        private static SwitchSegmentSession Loaded(ConfigNode node)
        {
            Assert.True(SwitchSegmentSession.TryLoadFrom(node, out SwitchSegmentSession session));
            return session;
        }

        /// <summary>
        /// A flight with a ship and a landed member, after the player switched to the member: its
        /// recording is closed by the production stamp, and the segment and its session stand.
        /// </summary>
        private static RecordingTree SwitchToMember(
            out Recording ship, out Recording member, out ParsekFlight flight)
        {
            ship = Rec("rec_ship", 1111u);
            member = Rec("rec_member", MemberPid);
            var tree = new RecordingTree
            {
                Id = "t1", TreeName = "t1", RootRecordingId = ship.RecordingId,
                ActiveRecordingId = ship.RecordingId, BranchPoints = new List<BranchPoint>()
            };
            tree.AddOrReplaceRecording(ship);
            tree.AddOrReplaceRecording(member);
            tree.RebuildBackgroundMap();
            Assert.True(tree.BackgroundMap.ContainsKey(MemberPid));

            Vessel v = Vessel(MemberPid, alive: true, body: null);
            v.situation = global::Vessel.Situations.LANDED;
            flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            flight.activeTree = tree;
            Assert.True(Stamp(flight, member, v));
            Assert.Equal(TerminalState.Landed, member.TerminalStateValue);

            var sessionId = Guid.NewGuid();
            var segment = Rec("rec_seg", MemberPid);
            segment.SwitchSegmentSessionId = sessionId.ToString("D", CultureInfo.InvariantCulture);
            segment.ParentBranchPointId = "bp_seg";
            member.ChildBranchPointId = "bp_seg";
            tree.AddOrReplaceRecording(segment);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp_seg", UT = 200.0, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { member.RecordingId },
                ChildRecordingIds = new List<string> { segment.RecordingId }
            });
            tree.ActiveRecordingId = segment.RecordingId;
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.ArmSwitchSegmentSession(new SwitchSegmentSession
            {
                SessionId = sessionId, IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.MapSwitchTo, TreeId = tree.Id,
                ParentRecordingId = member.RecordingId, ActiveSegmentRecordingId = segment.RecordingId,
                SwitchUT = 200.0, PreSessionBranchPointIds = new List<string>(),
                EndingStampedRecordingId = member.RecordingId
            });
            return tree;
        }

        private static bool Stamp(ParsekFlight flight, Recording member, Vessel v)
        {
            return new ParsekFlightSwitchContinuation(flight)
                .StampTerminalOnSwitchClosedBgOrigin(member, v, MemberPid, 200.0);
        }

        private static void Discard()
        {
            SwitchSegmentAttempts.TryDiscardActiveSwitchSegmentAttempt(
                LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard,
                LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard,
                VesselNameStore.ForgetLegsOfScopedDiscard,
                out string reason);
            Assert.Equal("scoped-discard-success", reason);
        }

        private static void SetFlightInstance(ParsekFlight flight)
        {
            typeof(ParsekFlight).GetField("<Instance>k__BackingField",
                BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, flight);
        }

        private static Recording Rec(string id, uint pid)
        {
            return new Recording
            {
                RecordingId = id, TreeId = "t1", VesselName = id, VesselPersistentId = pid,
                ExplicitStartUT = 100.0, ExplicitEndUT = 200.0
            };
        }
    }
}
