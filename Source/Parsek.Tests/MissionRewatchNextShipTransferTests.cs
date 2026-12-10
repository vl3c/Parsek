using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The next-ship hand-over's watch entry (docs/dev/design-mission-rewatch.md 14.2): after a
    /// crash the wreck hold's expiry has exited the watch (<c>watchedRecordingIndex = -1</c>)
    /// while the visit's far watch stays in Following holding the drone, so the jump must enter
    /// the watch afresh on the next ship instead of refusing for want of a watched ghost.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchNextShipTransferTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly Func<string> savedVisitTree;

        public MissionRewatchNextShipTransferTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            savedVisitTree = RewatchHooks.VisitMissionTreeId;
            RewatchHooks.VisitMissionTreeId = () => "tree-r1";
        }

        public void Dispose()
        {
            RewatchHooks.VisitMissionTreeId = savedVisitTree;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the pure refusal

        // catches: the hand-over refused for want of a watched ghost (the crash path's watch has
        // exited), or let through outside a visit, to another tree, or to a ship with no ghost.
        [Fact]
        public void TransferRefusal_NeedsTheVisitNotAWatchedGhost()
        {
            Assert.Null(RewatchDecisions.NextShipTransferRefusal(true, "tree-r1", true, "tree-r1", true, false));
            Assert.Equal("no-rewatch-visit",
                RewatchDecisions.NextShipTransferRefusal(false, "tree-r1", true, "tree-r1", true, false));
            Assert.Equal("no-rewatch-visit",
                RewatchDecisions.NextShipTransferRefusal(true, null, true, "tree-r1", true, false));
            Assert.Equal("no-recording",
                RewatchDecisions.NextShipTransferRefusal(true, "tree-r1", false, null, false, false));
            Assert.Equal("not-a-member",
                RewatchDecisions.NextShipTransferRefusal(true, "tree-r1", true, "tree-other", true, false));
            Assert.Equal("no-drawn-ghost",
                RewatchDecisions.NextShipTransferRefusal(true, "tree-r1", true, "tree-r1", false, false));
            Assert.Equal("no-drawn-ghost",
                RewatchDecisions.NextShipTransferRefusal(true, "tree-r1", true, "tree-r1", true, true));
        }

        // ------------------------------------------------------------------ the real controller

        private sealed class Rig
        {
            internal WatchModeController Watch;
            internal GhostPlaybackEngine Engine;
            internal List<int> Entered = new List<int>();
        }

        private static Rig MakeRig(bool rewatchFarWatch, bool entryTakes = true)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            var engine = new GhostPlaybackEngine(null);
            flight.engine = engine;
            var far = (FarWatchController)FormatterServices.GetUninitializedObject(typeof(FarWatchController));
            SetField(far, "rewatch", rewatchFarWatch);
            SetField(far, "state", FarWatchState.Following);
            flight.farWatch = far;
            var watch = new WatchModeController(flight);
            SetField(flight, "watchMode", watch);
            // The wreck hold's expiry exited the watch: no ghost is watched.
            SetField(watch, "watchedRecordingIndex", -1);
            var rig = new Rig { Watch = watch, Engine = engine };
            watch.NextShipEnterForTesting = idx =>
            {
                rig.Entered.Add(idx);
                if (entryTakes)
                    SetField(watch, "watchedRecordingIndex", idx);
            };
            return rig;
        }

        private static void CommitMission()
        {
            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "rec-capsule", VesselName = "Capsule", TreeId = "tree-r1" });
            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "rec-lander", VesselName = "Lander", TreeId = "tree-r1" });
            RecordingStore.AddCommittedInternal(new Recording { RecordingId = "rec-other", VesselName = "Other", TreeId = "tree-other" });
        }

        private static void SetField(object target, string name, object value)
        {
            FieldInfo f = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(f);
            f.SetValue(target, value);
        }

        // catches (review finding, 2026-12-10): after a crash the jump to the next ship was
        // refused `no-rewatch-ghost-watched` because the wreck hold had already exited the
        // watch, and the rewatch ended instead of moving to the ship still flying.
        [Fact]
        public void Transfer_NoGhostWatched_InAVisit_EntersTheWatchOnTheNextShip()
        {
            CommitMission();
            Rig rig = MakeRig(rewatchFarWatch: true);
            rig.Engine.ghostStates[1] = new GhostPlaybackState { vesselName = "Lander" };
            Assert.False(rig.Watch.IsWatchingGhost);

            Assert.True(rig.Watch.TransferRewatchToRecording("rec-lander"), string.Join("\n", logLines));
            Assert.Equal(new[] { 1 }, rig.Entered.ToArray());
            Assert.Equal(1, rig.Watch.WatchedRecordingIndex);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Step from=#-1 to=#1 via=next-ship rec=rec-lander"));
            Assert.DoesNotContain(logLines, l => l.Contains("via=next-ship refused"));
        }

        // catches: the hand-over let through to another tree's recording, a ship with no drawn
        // ghost, or outside a rewatch's far watch; and an entry the watch did not take read as
        // a success (the session would then wait for a rekey that never comes).
        [Fact]
        public void Transfer_Refusals_NoVisit_WrongTree_NoGhost_EntryNotTaken()
        {
            CommitMission();
            Rig rig = MakeRig(rewatchFarWatch: false);
            rig.Engine.ghostStates[1] = new GhostPlaybackState();
            rig.Engine.ghostStates[2] = new GhostPlaybackState();
            Assert.False(rig.Watch.TransferRewatchToRecording("rec-lander"));
            Assert.Contains(logLines, l => l.Contains("Step to rec=rec-lander via=next-ship refused: no-rewatch-visit"));

            rig = MakeRig(rewatchFarWatch: true);
            rig.Engine.ghostStates[2] = new GhostPlaybackState();
            Assert.False(rig.Watch.TransferRewatchToRecording("rec-other"));
            Assert.Contains(logLines, l => l.Contains("Step to rec=rec-other via=next-ship refused: not-a-member"));
            Assert.False(rig.Watch.TransferRewatchToRecording("rec-lander"));
            Assert.Contains(logLines, l => l.Contains("Step to rec=rec-lander via=next-ship refused: no-drawn-ghost"));
            Assert.False(rig.Watch.TransferRewatchToRecording("rec-gone"));
            Assert.Contains(logLines, l => l.Contains("Step to rec=rec-gone via=next-ship refused: no-recording"));
            Assert.Empty(rig.Entered);

            RewatchHooks.VisitMissionTreeId = () => null;
            rig.Engine.ghostStates[1] = new GhostPlaybackState();
            Assert.False(rig.Watch.TransferRewatchToRecording("rec-lander"));
            Assert.Equal(2, logLines.FindAll(l => l.Contains("refused: no-rewatch-visit")).Count);

            RewatchHooks.VisitMissionTreeId = () => "tree-r1";
            rig = MakeRig(rewatchFarWatch: true, entryTakes: false);
            rig.Engine.ghostStates[1] = new GhostPlaybackState();
            Assert.False(rig.Watch.TransferRewatchToRecording("rec-lander"));
            Assert.Equal(new[] { 1 }, rig.Entered.ToArray());
            Assert.Contains(logLines, l => l.Contains("Step to rec=rec-lander via=next-ship refused: entry-not-taken")
                && l.Contains("watching=False") && l.Contains("farWatch=Following"));
        }
    }
}
