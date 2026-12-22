using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo BG-LOADED-VESSEL-UNRECORDED-AFTER-RESTORE: a recorder rebuilt over a restored tree
    /// gives every background member a minimal on-rails state, and a member whose vessel is
    /// already loaded and in physics (the ship just left by an in-bubble switch to another ship
    /// of a committed tree) gets no go-off-rails event to replace it with a loaded state, so
    /// every physics frame skipped it (`loaded-without-loaded-state`). The attach now starts
    /// the loaded state of every in-physics member, a committed one with a terminal included.
    /// The second cells: a sealed Destroyed member in the map is not state drift.
    /// </summary>
    [Collection("Sequential")]
    public class RestoredPhysicsMemberLoadedStateTests : IDisposable
    {
        private const uint CarrierPid = 2729138097u;
        private const string CarrierRec = "a96554d0";
        private const uint ProbePid = 957528795u;
        private const string ProbeRec = "50699338";

        private readonly List<string> logLines = new List<string>();

        public RestoredPhysicsMemberLoadedStateTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- the pure predicate ----

        [Fact]
        public void IsInPhysics_LoadedUnpacked_True()
        {
            Assert.True(BackgroundRecorder.IsRestoredMemberInPhysics(InPhysics()));
        }

        [Fact]
        public void IsInPhysics_PackedOrUnloadedOrMissing_False()
        {
            BackgroundRecorder.RestoredMemberVesselFacts packed = InPhysics();
            packed.Packed = true;
            BackgroundRecorder.RestoredMemberVesselFacts unloaded = InPhysics();
            unloaded.Loaded = false;

            Assert.False(BackgroundRecorder.IsRestoredMemberInPhysics(packed));
            Assert.False(BackgroundRecorder.IsRestoredMemberInPhysics(unloaded));
            Assert.False(BackgroundRecorder.IsRestoredMemberInPhysics(null));
        }

        // ---- the pass ----

        [Fact]
        public void CommittedTerminalMemberInPhysics_GetsALoadedState()
        {
            // The bug shape: the committed carrier (terminal Orbiting) is put in the map by the
            // switch restore while it sits unpacked a few metres from the new active ship.
            Recording carrier = Member(CarrierRec, CarrierPid);
            carrier.TerminalStateValue = TerminalState.Orbiting;
            var recorder = new BackgroundRecorder(TreeWith(carrier));
            Assert.True(recorder.HasOnRailsState(CarrierPid));
            Assert.False(recorder.HasLoadedState(CarrierPid));

            var initialized = new List<string>();
            int count = recorder.InitializeLoadedStatesForRestoredPhysicsMembers(
                pid => InPhysics(),
                (pid, recId) =>
                {
                    initialized.Add(pid + ":" + recId);
                    recorder.InjectLoadedStateForTesting(pid, recId);
                },
                "test-restore");

            Assert.Equal(1, count);
            Assert.Equal(new[] { CarrierPid + ":" + CarrierRec }, initialized);
            Assert.True(recorder.HasLoadedState(CarrierPid));
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("Restored in-physics member: loaded state initialized")
                && l.Contains("pid=" + CarrierPid)
                && l.Contains("committedTerminal=Orbiting"));
            Assert.Contains(logLines, l => l.Contains("[BgRecorder]")
                && l.Contains("Restored in-physics members: reason=test-restore")
                && l.Contains("initialized=1")
                && l.Contains("notInPhysics=0"));
        }

        [Fact]
        public void PackedAndMissingVessels_AreLeftOnRails()
        {
            var recorder = new BackgroundRecorder(TreeWith(
                Member(CarrierRec, CarrierPid), Member(ProbeRec, ProbePid)));
            var packed = InPhysics();
            packed.Packed = true;

            int count = recorder.InitializeLoadedStatesForRestoredPhysicsMembers(
                pid => pid == CarrierPid ? (BackgroundRecorder.RestoredMemberVesselFacts?)packed : null,
                (pid, recId) => recorder.InjectLoadedStateForTesting(pid, recId),
                "test-restore");

            Assert.Equal(0, count);
            Assert.False(recorder.HasLoadedState(CarrierPid));
            Assert.False(recorder.HasLoadedState(ProbePid));
            Assert.Contains(logLines, l => l.Contains("Restored in-physics members:")
                && l.Contains("initialized=0") && l.Contains("notInPhysics=2"));
        }

        [Fact]
        public void DestroyedAndAlreadyLoadedMembers_AreSkipped()
        {
            Recording dead = Member(ProbeRec, ProbePid);
            dead.VesselDestroyed = true;
            var recorder = new BackgroundRecorder(TreeWith(Member(CarrierRec, CarrierPid), dead));
            recorder.InjectLoadedStateForTesting(CarrierPid, CarrierRec);
            int calls = 0;

            int count = recorder.InitializeLoadedStatesForRestoredPhysicsMembers(
                pid => InPhysics(),
                (pid, recId) => calls++,
                "test-restore");

            Assert.Equal(0, count);
            Assert.Equal(0, calls);
            Assert.False(recorder.HasLoadedState(ProbePid));
            Assert.Contains(logLines, l => l.Contains("Restored in-physics members:")
                && l.Contains("skipped=2"));
        }

        [Fact]
        public void InitializerThatStartsNoState_IsReportedAsFailed()
        {
            var recorder = new BackgroundRecorder(TreeWith(Member(CarrierRec, CarrierPid)));

            int count = recorder.InitializeLoadedStatesForRestoredPhysicsMembers(
                pid => InPhysics(),
                (pid, recId) => { },
                "test-restore");

            Assert.Equal(0, count);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Restored in-physics member: loaded state NOT initialized"));
            Assert.Contains(logLines, l => l.Contains("Restored in-physics members:")
                && l.Contains("failed=1"));
        }

        [Fact]
        public void EmptyMap_LogsNothing()
        {
            var recorder = new BackgroundRecorder(new RecordingTree { Id = "t", TreeName = "t" });

            int count = recorder.InitializeLoadedStatesForRestoredPhysicsMembers(
                pid => InPhysics(),
                (pid, recId) => recorder.InjectLoadedStateForTesting(pid, recId),
                "test-restore");

            Assert.Equal(0, count);
            Assert.DoesNotContain(logLines, l => l.Contains("Restored in-physics members:"));
        }

        [Fact]
        public void EnsureBackgroundRecorderAttached_StartsInPhysicsMembersAfterTheOnRailsPass()
        {
            string src = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek")));
            int attach = src.IndexOf("internal void EnsureBackgroundRecorderAttached(", StringComparison.Ordinal);
            Assert.True(attach >= 0);
            int end = src.IndexOf("void OnVesselSituationChange(", attach, StringComparison.Ordinal);
            string body = System.Text.RegularExpressions.Regex.Replace(
                src.Substring(attach, end - attach), @"//[^\r\n]*", "");
            int onRails = body.IndexOf("OpenOrbitSegmentsForRestoredOnRailsMembers(", StringComparison.Ordinal);
            int inPhysics = body.IndexOf("InitializeLoadedStatesForRestoredPhysicsMembers(", StringComparison.Ordinal);
            Assert.True(onRails >= 0, "the restored on-rails pass must stay in the attach");
            Assert.True(inPhysics > onRails,
                "the attach must start the loaded state of restored in-physics members after the on-rails pass");
        }

        // ---- fixed-step anchor detection (todo STEAM-JOOL2-LOW-SUSPECTS item c) ----

        [Fact]
        public void OnBackgroundPhysicsFrame_DefersAnchorDetectionInAFixedStep()
        {
            // The anchor detection samples the live vessel for the boundary point of a
            // Relative exit; in a FixedUpdate callback that vessel is one physics tick behind
            // the UT. It must run only when the active recorder's boundary-check deferral
            // says the callback is not such a step, and before the fixed-step sample skip.
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Recording", "BackgroundRecorder.cs")));
            int start = src.IndexOf("public void OnBackgroundPhysicsFrame(", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = src.IndexOf("private static void UpdateBackgroundSampleInterval(", start, StringComparison.Ordinal);
            string body = System.Text.RegularExpressions.Regex.Replace(
                src.Substring(start, end - start), @"//[^\r\n]*", "");
            body = System.Text.RegularExpressions.Regex.Replace(body, @"\s+", " ");

            Assert.Contains("bool deferAnchorDetection = PostPhysicsPoseCache.ShouldDeferBoundaryChecksInFixedStep(", body);
            Assert.Contains("if (!deferAnchorDetection) UpdateBackgroundAnchorDetection(state, bgVessel, treeRec, ut);", body);
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(body, @"UpdateBackgroundAnchorDetection\(").Count);
            int call = body.IndexOf("UpdateBackgroundAnchorDetection(", StringComparison.Ordinal);
            int skip = body.IndexOf("ShouldSkipBackgroundSampleInFixedStep(", StringComparison.Ordinal);
            Assert.True(skip > call, "the anchor detection must stay ahead of the fixed-step sample skip");
        }

        // ---- drift: a sealed Destroyed member is not drift ----

        [Fact]
        public void DriftCheck_DestroyedMemberWithNoState_IsNotDrift()
        {
            // The second shape (TS Fly of a tree whose active recording was sealed Destroyed):
            // the constructor deliberately gives the destroyed member no state, and the drift
            // check counted it as missingTrackingState every 10 s.
            Recording dead = Member(ProbeRec, ProbePid);
            dead.VesselDestroyed = true;
            var recorder = new BackgroundRecorder(TreeWith(dead));
            recorder.SetVesselFinderForTesting(pid => null);
            Assert.False(recorder.HasOnRailsState(ProbePid));
            Assert.False(recorder.HasLoadedState(ProbePid));

            recorder.WarnIfBackgroundStateDriftForTesting(100.0, "test-drift");

            Assert.DoesNotContain(logLines, l => l.Contains("Background map/state drift"));
        }

        [Fact]
        public void DriftCheck_LiveMemberWithNoState_StillDrift()
        {
            var tree = TreeWith(Member(CarrierRec, CarrierPid));
            var recorder = new BackgroundRecorder(tree);
            recorder.SetVesselFinderForTesting(pid => null);
            // A member added to the map after the constructor ran has no state.
            Recording late = Member(ProbeRec, ProbePid);
            tree.Recordings[late.RecordingId] = late;
            tree.BackgroundMap[ProbePid] = late.RecordingId;

            recorder.WarnIfBackgroundStateDriftForTesting(100.0, "test-drift");

            Assert.Contains(logLines, l => l.Contains("Background map/state drift")
                && l.Contains("missingTrackingState=1"));
        }

        // ---- fixtures ----

        private static BackgroundRecorder.RestoredMemberVesselFacts InPhysics()
        {
            return new BackgroundRecorder.RestoredMemberVesselFacts
            {
                Loaded = true,
                Packed = false,
                HasOrbit = true,
                BodyName = "Jool"
            };
        }

        private static Recording Member(string recId, uint pid)
        {
            return new Recording
            {
                RecordingId = recId,
                VesselName = "Jool 2",
                VesselPersistentId = pid
            };
        }

        private static RecordingTree TreeWith(params Recording[] recordings)
        {
            var tree = new RecordingTree { Id = "tree-bg-inphysics", TreeName = "BG in physics" };
            foreach (Recording rec in recordings)
            {
                tree.Recordings[rec.RecordingId] = rec;
                tree.BackgroundMap[rec.VesselPersistentId] = rec.RecordingId;
            }
            return tree;
        }
    }
}
