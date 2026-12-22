using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Tests for the effective-leaf detection in
    /// <see cref="ParsekFlight.FinalizeIndividualRecording"/>.
    ///
    /// Reproduces the LU-stage-separation symptom where both halves of a
    /// multi-stage vessel get destroyed, but the original parent recording
    /// (which kept its PID after the side-off split) silently failed to receive
    /// a TerminalState and disappeared from the Unfinished Flights list.
    ///
    /// The original predicate `isLeaf = rec.ChildBranchPointId == null` was
    /// too strict: a recording that points at a branch point whose only child
    /// has a DIFFERENT PID is still the effective continuation of its own PID
    /// and must be finalized like any leaf. Mirrors the pattern already used by
    /// <see cref="GhostPlaybackLogic.IsEffectiveLeafForVessel"/> (#224).
    /// </summary>
    [Collection("Sequential")]
    public class EffectiveLeafFinalizationTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public EffectiveLeafFinalizationTests()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        /// <summary>
        /// LU-stage repro: parent recording (pid 2708531065) carries
        /// ChildBranchPointId; the BP's only child recording is the new L probe
        /// with a DIFFERENT pid (334653631). The parent IS the effective leaf for
        /// its own PID (the U continuation) and must get its terminal state set
        /// during finalization.
        /// </summary>
        [Fact]
        public void FinalizeIndividualRecording_DifferentPidChild_TreatsParentAsEffectiveLeaf()
        {
            var tree = new RecordingTree { Id = "tree-1", TreeName = "Kerbal X" };

            var parent = new Recording
            {
                RecordingId = "34757abf-parent",
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 2708531065,
                ChildBranchPointId = "bc780859-bp",
                // No live vessel + non-scene-exit path → falls through to
                // "vessel genuinely missing → mark as Destroyed". Mirrors the
                // user's playtest where both halves crashed before finalize.
            };
            parent.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 200.0 });
            parent.Points.Add(new TrajectoryPoint { ut = 138.0, altitude = 5.0 });

            var sideOff = new Recording
            {
                RecordingId = "b4b0470e-sideoff",
                TreeId = tree.Id,
                VesselName = "Kerbal X Probe",
                VesselPersistentId = 334653631, // DIFFERENT PID — side-off split
                ParentBranchPointId = "bc780859-bp",
            };

            tree.Recordings[parent.RecordingId] = parent;
            tree.Recordings[sideOff.RecordingId] = sideOff;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bc780859-bp",
                Type = BranchPointType.JointBreak,
                UT = 130.0,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { sideOff.RecordingId },
            });

            ParsekFlight.FinalizeIndividualRecording(
                parent,
                commitUT: 200.0,
                isSceneExit: false,
                finalizationCache: null,
                treeContext: tree);

            // Smoking-gun assertion: the parent should now have a terminal state
            // (was null before the fix because isLeaf was false).
            Assert.True(parent.TerminalStateValue.HasValue,
                "parent recording must receive a terminal state when its only " +
                "BP child has a different PID");
            Assert.Equal(TerminalState.Destroyed, parent.TerminalStateValue.Value);

            // The summary log line at the bottom of FinalizeIndividualRecording
            // exposes the leaf= flag and the resolved terminal — this is the
            // exact line that the playtest log showed as `terminal=none leaf=False`
            // before the fix.
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("FinalizeTreeRecordings:") &&
                l.Contains("34757abf-parent") &&
                l.Contains("terminal=Destroyed") &&
                l.Contains("leaf=True"));

            // The IsEffectiveLeafForVessel diagnostic should also have fired,
            // confirming the new code path is what flipped the decision.
            Assert.Contains(logLines, l =>
                l.Contains("IsEffectiveLeafForVessel:") &&
                l.Contains("34757abf-parent") &&
                l.Contains("breakup-continuous, no same-PID continuation child"));
        }

        [Fact]
        public void FinalizeIndividualRecording_DestroyedCacheRepairsStaleSubOrbitalEffectiveLeaf()
        {
            var tree = new RecordingTree { Id = "tree-cache-repair", TreeName = "Kerbal X" };

            var parent = new Recording
            {
                RecordingId = "a8079-upper",
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 2708531065,
                ChildBranchPointId = "bp-stage",
                TerminalStateValue = TerminalState.SubOrbital,
                ExplicitEndUT = 150.0
            };
            parent.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 40000.0, bodyName = "Kerbin" });
            parent.Points.Add(new TrajectoryPoint { ut = 150.0, altitude = 12000.0, bodyName = "Kerbin" });
            parent.OrbitSegments.Add(TestOrbitSegment(100.0, 150.0, isPredicted: false));
            parent.OrbitSegments.Add(TestOrbitSegment(150.0, 190.0, isPredicted: true));

            var sideOff = new Recording
            {
                RecordingId = "994b-probe",
                TreeId = tree.Id,
                VesselName = "Kerbal X Probe",
                VesselPersistentId = 1509110526,
                ParentBranchPointId = "bp-stage",
            };

            tree.Recordings[parent.RecordingId] = parent;
            tree.Recordings[sideOff.RecordingId] = sideOff;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-stage",
                Type = BranchPointType.JointBreak,
                UT = 140.0,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { sideOff.RecordingId },
            });

            var cache = TestFinalizationCache(
                parent.RecordingId,
                parent.VesselPersistentId,
                TerminalState.Destroyed,
                terminalUT: 220.0,
                TestOrbitSegment(150.0, 220.0, isPredicted: true));

            ParsekFlight.FinalizeIndividualRecording(
                parent,
                commitUT: 230.0,
                isSceneExit: false,
                finalizationCache: cache,
                treeContext: tree);

            Assert.Equal(TerminalState.Destroyed, parent.TerminalStateValue);
            Assert.Equal(220.0, parent.ExplicitEndUT);
            Assert.Equal(2, parent.OrbitSegments.Count);
            Assert.False(parent.OrbitSegments[0].isPredicted);
            Assert.True(parent.OrbitSegments[1].isPredicted);
            Assert.Equal(220.0, parent.OrbitSegments[1].endUT);

            Assert.Contains(logLines, l =>
                l.Contains("consumer=FinalizeIndividualRecordingRepair") &&
                l.Contains("terminal=Destroyed"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("FinalizeTreeRecordings:") &&
                l.Contains("a8079-upper") &&
                l.Contains("terminal=Destroyed") &&
                l.Contains("leaf=True"));
        }

        [Fact]
        public void FinalizeTreeRecordingsAfterFlush_ActiveRecorderDestroyed_LiveFlyingVesselOverridesSubOrbital()
        {
            var tree = new RecordingTree
            {
                Id = "tree-active-destroyed",
                TreeName = "Kerbal X",
                RootRecordingId = "active-destroyed",
                ActiveRecordingId = "active-destroyed"
            };
            var rec = new Recording
            {
                RecordingId = "active-destroyed",
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 2708531065
            };
            rec.Points.Add(new TrajectoryPoint { ut = 60.9, altitude = 130.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 61.1, altitude = 125.6, bodyName = "Kerbin" });
            tree.Recordings[rec.RecordingId] = rec;

            Vessel liveFlyingVessel = TestVessel(rec.VesselPersistentId, Vessel.Situations.FLYING);

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 61.2,
                isSceneExit: false,
                resolveFinalizationCache: null,
                resolveDestroyedDuringRecording: r => r != null && r.RecordingId == rec.RecordingId,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? liveFlyingVessel : null,
                liveVesselAccess: TestLiveVesselAccess);

            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][Flight]") &&
                l.Contains("active-recorder destruction override") &&
                l.Contains("from SubOrbital to Destroyed"));
        }

        [Fact]
        public void FinalizeTreeRecordingsAfterFlush_CrashedRecordingFlushedToBackground_IsDestroyed()
        {
            // CRASH-HANDOFF-LOSES-DESTROYED: the crashed craft's recorder was flushed through
            // the background transition when KSP moved control to a surviving piece, so the
            // commit's active-recorder override no longer named it. The flush now leaves
            // VesselDestroyed on the tree recording and finalization reads it.
            var tree = new RecordingTree
            {
                Id = "tree-crash-handoff",
                TreeName = "Kerbal X",
                RootRecordingId = "crashed",
                ActiveRecordingId = "survivor"
            };
            var crashed = new Recording
            {
                RecordingId = "crashed",
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 111u
            };
            crashed.Points.Add(new TrajectoryPoint { ut = 60.0, altitude = 40.0, bodyName = "Kerbin" });
            crashed.Points.Add(new TrajectoryPoint { ut = 61.0, altitude = 2.0, bodyName = "Kerbin" });
            tree.Recordings[crashed.RecordingId] = crashed;
            tree.BackgroundMap[111u] = crashed.RecordingId;

            Assert.True(ParsekFlight.PropagateRecorderDestructionToTreeRecording(
                recorderVesselDestroyed: true, crashed, "test-flush"));

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 90.0,
                isSceneExit: false,
                resolveFinalizationCache: null,
                resolveDestroyedDuringRecording: r => false,
                findVesselByPid: pid => null,
                liveVesselAccess: TestLiveVesselAccess);

            Assert.Equal(TerminalState.Destroyed, crashed.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("test-flush: recorder saw the vessel destroyed; marked tree recording 'crashed' destroyed"));
        }

        [Fact]
        public void FinalizeTreeRecordingsAfterFlush_CrashedRecordingFlushedToBackground_SceneExitIsDestroyed()
        {
            var tree = new RecordingTree
            {
                Id = "tree-crash-handoff-exit",
                TreeName = "Kerbal X",
                RootRecordingId = "crashed",
                ActiveRecordingId = "survivor"
            };
            var crashed = new Recording
            {
                RecordingId = "crashed",
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 111u,
                VesselDestroyed = true
            };
            crashed.Points.Add(new TrajectoryPoint { ut = 60.0, altitude = 40.0, bodyName = "Kerbin" });
            crashed.Points.Add(new TrajectoryPoint { ut = 61.0, altitude = 2.0, bodyName = "Kerbin" });
            tree.Recordings[crashed.RecordingId] = crashed;
            tree.BackgroundMap[111u] = crashed.RecordingId;

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 90.0,
                isSceneExit: true,
                resolveFinalizationCache: null,
                resolveDestroyedDuringRecording: r => false,
                findVesselByPid: pid => null,
                liveVesselAccess: TestLiveVesselAccess);

            Assert.Equal(TerminalState.Destroyed, crashed.TerminalStateValue);
        }

        [Fact]
        public void LimboFlushThenResume_LandedVessel_IsNotStampedDestroyed()
        {
            // CRASH-HANDOFF-LOSES-DESTROYED follow-up: the Limbo stash on F9 flushes the
            // recorder (VesselDestroyedDuringRecording set) into the tree recording that the
            // quickload then resumes on the same Recording object. The resume must clear the
            // flag, or the commit stamps a safely landed vessel Destroyed.
            var tree = new RecordingTree
            {
                Id = "tree-limbo-resume",
                TreeName = "Kerbal X",
                RootRecordingId = "resumed",
                ActiveRecordingId = "resumed"
            };
            var rec = new Recording
            {
                RecordingId = "resumed",
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 222u
            };
            rec.Points.Add(new TrajectoryPoint { ut = 50.0, altitude = 900.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 70.0, altitude = 40.0, bodyName = "Kerbin" });
            tree.Recordings[rec.RecordingId] = rec;

            Assert.True(ParsekFlight.PropagateRecorderDestructionToTreeRecording(
                recorderVesselDestroyed: true, rec, "StashActiveTreeAsPendingLimbo-flush"));

            IncompleteBallisticSceneExitFinalizer.ClearStaleDestroyedTerminalForResume(
                rec, "RestoreActiveTreeFromPending");
            ParsekScenario.TrimRecordingTreePastUT(tree, 60.0);

            Vessel landed = TestVessel(rec.VesselPersistentId, Vessel.Situations.LANDED);
            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 90.0,
                isSceneExit: false,
                resolveFinalizationCache: null,
                resolveDestroyedDuringRecording: r => false,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? landed : null,
                liveVesselAccess: TestLiveVesselAccess);

            Assert.False(rec.VesselDestroyed);
            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.Contains(logLines, l => l.Contains("[Extrapolator]")
                && l.Contains("RestoreActiveTreeFromPending: cleared recorder destruction flag for resume rec=resumed"));
        }

        [Fact]
        public void ClearFlushedDestructionFlagForResume_ClearsOnlyTheUnsealedFlag()
        {
            var flushed = new Recording { RecordingId = "flushed", VesselDestroyed = true };
            Assert.True(ParsekFlight.ClearFlushedDestructionFlagForResume(flushed, "PromoteRecordingFromBackground"));
            Assert.False(flushed.VesselDestroyed);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("PromoteRecordingFromBackground: cleared recorder destruction flag for resume rec=flushed"));

            var sealedRec = new Recording
            {
                RecordingId = "sealed",
                VesselDestroyed = true,
                TerminalStateValue = TerminalState.Destroyed
            };
            Assert.False(ParsekFlight.ClearFlushedDestructionFlagForResume(sealedRec, "t"));
            Assert.True(sealedRec.VesselDestroyed);
            Assert.False(ParsekFlight.ClearFlushedDestructionFlagForResume(
                new Recording { RecordingId = "clean" }, "t"));
            Assert.False(ParsekFlight.ClearFlushedDestructionFlagForResume(null, "t"));
        }

        [Fact]
        public void PropagateRecorderDestruction_NotDestroyedOrAlreadyMarked_DoesNothing()
        {
            var rec = new Recording { RecordingId = "r" };
            Assert.False(ParsekFlight.PropagateRecorderDestructionToTreeRecording(false, rec, "t"));
            Assert.False(rec.VesselDestroyed);
            rec.VesselDestroyed = true;
            Assert.False(ParsekFlight.PropagateRecorderDestructionToTreeRecording(true, rec, "t"));
            Assert.False(ParsekFlight.PropagateRecorderDestructionToTreeRecording(true, null, "t"));
        }

        private static ParsekFlight.FinalizationLiveVesselAccess IdentityAccess(
            bool identityLost, bool remnantSurvives = true) =>
            new ParsekFlight.FinalizationLiveVesselAccess(
                isFound: vessel => !ReferenceEquals(vessel, null),
                determineTerminalState: vessel =>
                    RecordingTree.DetermineTerminalState((int)vessel.situation),
                captureTerminalOrbit: (rec, vessel) => { },
                captureTerminalPosition: (rec, vessel) => { },
                tryBackupSnapshot: vessel => null,
                tryRefreshStableTerminalSnapshot: (rec, vessel, isSceneExit, logPrefix) => false,
                isRecordedIdentityLost: (rec, vessel) => identityLost,
                remnantSurvives: vessel => remnantSurvives);

        private static Recording RemnantRecording(string id)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Kerbal X",
                VesselPersistentId = 777u,
                Controllers = new List<ControllerInfo>
                {
                    new ControllerInfo { partName = "mk1pod.v2", partPersistentId = 5000u }
                }
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 3.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 110.0, altitude = 1.0, bodyName = "Kerbin" });
            return rec;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void FinalizeIndividualRecording_LiveRemnantLostItsControllers_IsDestroyed(bool isSceneExit)
        {
            // BREAKUP-REMNANT-ENDING-DEPENDS-ON-DISTANCE: the identity-loss override ran only
            // when a background remnant went on rails; a remnant still loaded at the commit (or
            // flown as the active vessel) took KSP's LANDED and could respawn as a wreck.
            var tree = new RecordingTree { Id = "tree-remnant", TreeName = "Kerbal X" };
            Recording rec = RemnantRecording("remnant");
            tree.Recordings[rec.RecordingId] = rec;
            Vessel wreck = TestVessel(rec.VesselPersistentId, Vessel.Situations.LANDED);

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: isSceneExit,
                treeContext: tree,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? wreck : null,
                liveVesselAccess: IdentityAccess(identityLost: true));

            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.True(rec.VesselDestroyed);
            Assert.Null(rec.TerminalPosition);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("recorded controllable identity lost for 'remnant'"));
        }

        // Owner ruling Q6b: a wreck KSP still has is not a death for the crew sitting in it, so
        // the identity-loss Destroyed is stamped as one KSP did not carry out; a remnant whose
        // parts all died is a real destruction.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FinalizeIndividualRecording_IdentityLoss_PredictedOnlyWhileTheRemnantSurvives(bool survives)
        {
            var tree = new RecordingTree { Id = "tree-remnant-q6b", TreeName = "Kerbal X" };
            Recording rec = RemnantRecording("remnant-q6b");
            tree.Recordings[rec.RecordingId] = rec;
            Vessel wreck = TestVessel(rec.VesselPersistentId, Vessel.Situations.LANDED);

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: false,
                treeContext: tree,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? wreck : null,
                liveVesselAccess: IdentityAccess(identityLost: true, remnantSurvives: survives));

            Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
            Assert.Equal(survives, rec.TerminalPredicted);
            Assert.Equal(survives, rec.TerminalRemnantSurvives);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("recorded controllable identity lost for 'remnant-q6b'")
                && l.Contains("remnantSurvives=" + survives));
        }

        [Fact]
        public void RemnantSurvives_TruthTable()
        {
            Assert.False(IdentityLossClassifier.RemnantSurvives(vesselDead: true, vesselLoaded: true, loadedPartCount: 4));
            Assert.False(IdentityLossClassifier.RemnantSurvives(vesselDead: false, vesselLoaded: true, loadedPartCount: 0));
            Assert.True(IdentityLossClassifier.RemnantSurvives(vesselDead: false, vesselLoaded: true, loadedPartCount: 1));
            Assert.True(IdentityLossClassifier.RemnantSurvives(vesselDead: false, vesselLoaded: false, loadedPartCount: 0));
            Assert.False(IdentityLossClassifier.RemnantSurvives(null));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FinalizeIndividualRecording_ControllersLeftInARecordedUndock_RemnantTakesItsSituation(bool survives)
        {
            // REMNANT-AFTER-UNDOCK-SEALED-DESTROYED: the lander base kept the vessel id when the
            // cabin undocked at touchdown; the cabin flies on as its own recording, so the base
            // is a surviving piece that ends Landed, not a wreck.
            var tree = new RecordingTree { Id = "tree-remnant-undock", TreeName = "Mun 9" };
            Recording rec = RemnantRecording("base");
            var cabin = new Recording
            {
                RecordingId = "cabin",
                VesselPersistentId = 888u,
                Controllers = new List<ControllerInfo>
                {
                    new ControllerInfo { partName = "mk1pod.v2", partPersistentId = 5000u }
                }
            };
            tree.Recordings[rec.RecordingId] = rec;
            tree.Recordings[cabin.RecordingId] = cabin;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-undock",
                UT = 105.0,
                Type = BranchPointType.JointBreak,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "base" },
                ChildRecordingIds = new List<string> { "cabin" }
            });
            Vessel lander = TestVessel(rec.VesselPersistentId, Vessel.Situations.LANDED);

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: false,
                treeContext: tree,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? lander : null,
                liveVesselAccess: IdentityAccess(identityLost: true, remnantSurvives: survives));

            if (!survives)
            {
                // Nothing of the base is left: an ordinary destruction, not a surviving piece.
                Assert.Equal(TerminalState.Destroyed, rec.TerminalStateValue);
                Assert.True(rec.VesselDestroyed);
                return;
            }
            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.False(rec.VesselDestroyed);
            Assert.Contains(logLines, l => l.Contains("[Flight]")
                && l.Contains("recorded controllers of 'base' left through a separation")
                && l.Contains("child=cabin bp=bp-undock"));
            Assert.DoesNotContain(logLines, l => l.Contains("recorded controllable identity lost for 'base'"));
        }

        [Fact]
        public void FinalizeIndividualRecording_LiveRemnantKeptItsControllers_TakesItsSituation()
        {
            var tree = new RecordingTree { Id = "tree-remnant-ok", TreeName = "Kerbal X" };
            Recording rec = RemnantRecording("intact");
            tree.Recordings[rec.RecordingId] = rec;
            Vessel lander = TestVessel(rec.VesselPersistentId, Vessel.Situations.LANDED);

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 120.0,
                isSceneExit: false,
                treeContext: tree,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? lander : null,
                liveVesselAccess: IdentityAccess(identityLost: false));

            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.False(rec.VesselDestroyed);
        }

        [Fact]
        public void IsRecordedIdentityLostAtFinalization_NoControllersOrDebris_IsFalseWithoutALiveRead()
        {
            // A vessel object nothing initialised: reaching the live classifier would throw.
            Vessel bare = TestVessel(1u, Vessel.Situations.LANDED);
            Assert.False(ParsekFlight.IsRecordedIdentityLostAtFinalization(
                new Recording { RecordingId = "no-controllers" }, bare));
            var debris = RemnantRecording("debris");
            debris.IsDebris = true;
            Assert.False(ParsekFlight.IsRecordedIdentityLostAtFinalization(debris, bare));
            Assert.False(ParsekFlight.IsRecordedIdentityLostAtFinalization(debris, null));
        }

        [Fact]
        public void PendingSplitDestroyedCapture_AppendedActiveLeafBeatsLiveSplashedSceneExit()
        {
            var tree = new RecordingTree
            {
                Id = "tree-pending-split-crash",
                TreeName = "Kerbal X",
                RootRecordingId = "kerbal-x-root",
                ActiveRecordingId = "kerbal-x-root"
            };
            var active = new Recording
            {
                RecordingId = tree.ActiveRecordingId,
                TreeId = tree.Id,
                VesselName = "Kerbal X",
                VesselPersistentId = 2708531065
            };
            active.Points.Add(new TrajectoryPoint { ut = 410.2, altitude = 100.0, bodyName = "Kerbin" });
            active.Points.Add(new TrajectoryPoint { ut = 434.2, altitude = 1200.0, bodyName = "Kerbin" });
            tree.Recordings[active.RecordingId] = active;

            var captured = new Recording
            {
                RecordingId = "stale-pending-split-capture",
                VesselName = "Kerbal X",
                VesselPersistentId = active.VesselPersistentId,
                MaxDistanceFromLaunch = 7018.0,
                EndBiome = "Water"
            };
            captured.Points.Add(new TrajectoryPoint { ut = 434.2, altitude = 1200.0, bodyName = "Kerbin" });
            captured.Points.Add(new TrajectoryPoint { ut = 460.8, altitude = 0.0, bodyName = "Kerbin" });
            var capturedSnapshot = new ConfigNode("VESSEL");
            capturedSnapshot.AddValue("name", "Kerbal X");
            captured.VesselSnapshot = capturedSnapshot;

            Assert.True(ParsekFlight.ApplyPendingSplitDestructionToCapturedRecording(
                captured,
                vesselDestroyedDuringRecording: true,
                source: "FallbackCommitSplitRecorder.entry"));
            Assert.True(ParsekFlight.TryAppendCapturedToTree(tree, captured));
            Assert.True(active.VesselDestroyed);
            Assert.Equal(TerminalState.Destroyed, active.TerminalStateValue);
            Assert.Same(capturedSnapshot, captured.VesselSnapshot);

            Vessel liveSplashedVessel = TestVessel(
                active.VesselPersistentId,
                Vessel.Situations.SPLASHED);

            ParsekFlight.FinalizeTreeRecordingsAfterFlush(
                tree,
                commitUT: 464.1,
                isSceneExit: true,
                resolveFinalizationCache: null,
                findVesselByPid: pid => pid == active.VesselPersistentId ? liveSplashedVessel : null,
                liveVesselAccess: TestLiveVesselAccess);

            Assert.Equal(TerminalState.Destroyed, active.TerminalStateValue);
            Assert.Contains(logLines, l =>
                l.Contains("TryAppendCapturedToTree: appended 2 points") &&
                l.Contains("destroyed=True"));
        }

        [Theory]
        [InlineData(Vessel.Situations.LANDED, TerminalState.Landed)]
        [InlineData(Vessel.Situations.SPLASHED, TerminalState.Splashed)]
        public void FinalizeIndividualRecording_NotDestroyed_LiveStableVesselKeepsStableTerminal(
            Vessel.Situations situation,
            TerminalState expected)
        {
            var rec = new Recording
            {
                RecordingId = "stable-live",
                VesselName = "Stable Vessel",
                VesselPersistentId = 42
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10.0, altitude = 0.0, bodyName = "Kerbin" });
            Vessel liveVessel = TestVessel(rec.VesselPersistentId, situation);

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 12.0,
                isSceneExit: false,
                finalizationCache: null,
                treeContext: null,
                vesselDestroyedDuringRecording: false,
                findVesselByPid: pid => pid == rec.VesselPersistentId ? liveVessel : null,
                liveVesselAccess: TestLiveVesselAccess);

            Assert.Equal(expected, rec.TerminalStateValue);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("active-recorder destruction override") &&
                l.Contains("stable-live"));
        }

        [Fact]
        public void FinalizationLiveVesselAccess_DefaultDelegatesBindOuterLiveVesselMethods()
        {
            AssertDefaultDelegate("captureTerminalOrbit", typeof(ParsekFlight), "CaptureTerminalOrbit");
            AssertDefaultDelegate("captureTerminalPosition", typeof(ParsekFlight), "CaptureTerminalPosition");
            AssertDefaultDelegate("tryRefreshStableTerminalSnapshot", typeof(ParsekFlight), "TryRefreshStableTerminalSnapshot");
        }

        [Fact]
        public void FinalizeIndividualRecording_DestroyedCacheDoesNotRepairFutureTerminal()
        {
            var rec = new Recording
            {
                RecordingId = "future-destroyed",
                VesselName = "Future Impact",
                VesselPersistentId = 4242,
                TerminalStateValue = TerminalState.SubOrbital,
                ExplicitEndUT = 100.0
            };
            rec.Points.Add(new TrajectoryPoint { ut = 80.0, altitude = 40000.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 25000.0, bodyName = "Kerbin" });

            var cache = TestFinalizationCache(
                rec.RecordingId,
                rec.VesselPersistentId,
                TerminalState.Destroyed,
                terminalUT: 220.0,
                TestOrbitSegment(100.0, 220.0, isPredicted: true));

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 180.0,
                isSceneExit: false,
                finalizationCache: cache,
                treeContext: null);

            Assert.Equal(TerminalState.SubOrbital, rec.TerminalStateValue);
            Assert.Equal(100.0, rec.ExplicitEndUT);
            Assert.Empty(rec.OrbitSegments);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("consumer=FinalizeIndividualRecordingRepair") &&
                l.Contains("future-destroyed"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("Finalization cache repair skipped") &&
                l.Contains("reason=futureOrInvalidTerminalUT"));
        }

        [Theory]
        [InlineData(TerminalState.Landed, "existingTerminalNotSubOrbital")]
        [InlineData(TerminalState.Splashed, "existingTerminalNotSubOrbital")]
        [InlineData(TerminalState.Orbiting, "existingTerminalNotSubOrbital")]
        [InlineData(TerminalState.Docked, "existingTerminalNotSubOrbital")]
        [InlineData(TerminalState.Destroyed, "alreadyDestroyed")]
        public void ShouldRepairExistingTerminalFromDestroyedCache_RejectsNonSubOrbitalTerminals(
            TerminalState existing,
            string expectedReason)
        {
            var rec = new Recording
            {
                RecordingId = "stable-terminal-" + existing,
                VesselName = "Stable Terminal",
                VesselPersistentId = 4242,
                TerminalStateValue = existing
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10.0, altitude = 0.0, bodyName = "Kerbin" });

            var cache = TestFinalizationCache(
                rec.RecordingId,
                rec.VesselPersistentId,
                TerminalState.Destroyed,
                terminalUT: 40.0,
                TestOrbitSegment(10.0, 40.0, isPredicted: true));

            bool shouldRepair = ParsekFlight.ShouldRepairExistingTerminalFromDestroyedCache(
                rec,
                cache,
                commitUT: 50.0);

            Assert.False(shouldRepair);
            Assert.Equal(existing, rec.TerminalStateValue);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("Finalization cache repair skipped") &&
                l.Contains("existingTerminal=" + existing) &&
                l.Contains("reason=" + expectedReason));
        }

        [Fact]
        public void FinalizeIndividualRecording_DestroyedCacheDoesNotRepairStableLandedTerminal()
        {
            var rec = new Recording
            {
                RecordingId = "stable-landed",
                VesselName = "Stable Lander",
                VesselPersistentId = 4242,
                TerminalStateValue = TerminalState.Landed
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10.0, altitude = 0.0, bodyName = "Kerbin" });

            var cache = TestFinalizationCache(
                rec.RecordingId,
                rec.VesselPersistentId,
                TerminalState.Destroyed,
                terminalUT: 40.0,
                TestOrbitSegment(10.0, 40.0, isPredicted: true));

            ParsekFlight.FinalizeIndividualRecording(
                rec,
                commitUT: 50.0,
                isSceneExit: false,
                finalizationCache: cache,
                treeContext: null);

            Assert.Equal(TerminalState.Landed, rec.TerminalStateValue);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("consumer=FinalizeIndividualRecordingRepair") &&
                l.Contains("stable-landed"));
        }

        /// <summary>
        /// Regression guard: when the BP DOES have a same-PID child, the parent
        /// is a true non-leaf (an interior continuation node) and must NOT get
        /// its terminal state set by the per-recording finalize. The active
        /// recording's non-leaf path is handled separately by
        /// EnsureActiveRecordingTerminalState — pinning that this fix did not
        /// blanket-flip the behaviour for ordinary continuations.
        /// </summary>
        [Fact]
        public void FinalizeIndividualRecording_SamePidContinuation_StillSkipsTerminalAssignment()
        {
            var tree = new RecordingTree { Id = "tree-2", TreeName = "Continuation" };

            var parent = new Recording
            {
                RecordingId = "parent-with-continuation",
                TreeId = tree.Id,
                VesselName = "Kerbal Y",
                VesselPersistentId = 4242,
                ChildBranchPointId = "bp-cont",
            };
            parent.Points.Add(new TrajectoryPoint { ut = 50.0 });

            var continuation = new Recording
            {
                RecordingId = "same-pid-continuation",
                TreeId = tree.Id,
                VesselName = "Kerbal Y",
                VesselPersistentId = 4242, // SAME pid — true non-leaf parent
                ParentBranchPointId = "bp-cont",
            };

            tree.Recordings[parent.RecordingId] = parent;
            tree.Recordings[continuation.RecordingId] = continuation;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-cont",
                Type = BranchPointType.Undock,
                UT = 60.0,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { continuation.RecordingId },
            });

            ParsekFlight.FinalizeIndividualRecording(
                parent,
                commitUT: 200.0,
                isSceneExit: false,
                finalizationCache: null,
                treeContext: tree);

            Assert.False(parent.TerminalStateValue.HasValue,
                "true non-leaf (same-PID continuation child) must not get " +
                "terminal state assigned by the per-recording finalize");
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("FinalizeTreeRecordings:") &&
                l.Contains("parent-with-continuation") &&
                l.Contains("terminal=none") &&
                l.Contains("leaf=False"));
        }

        /// <summary>
        /// Three-child variant: BP has multiple children, none sharing the
        /// parent's PID. Parent is still the effective leaf for its own PID.
        /// Pins that the same-PID check considers EVERY child, not just the
        /// first.
        /// </summary>
        [Fact]
        public void FinalizeIndividualRecording_MultipleDifferentPidChildren_TreatsParentAsEffectiveLeaf()
        {
            var tree = new RecordingTree { Id = "tree-3", TreeName = "Multi-debris" };

            var parent = new Recording
            {
                RecordingId = "multi-debris-parent",
                TreeId = tree.Id,
                VesselName = "Kerbal Z",
                VesselPersistentId = 1000,
                ChildBranchPointId = "bp-multi",
            };
            parent.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 8.0 });

            var debrisA = new Recording
            {
                RecordingId = "debris-a",
                TreeId = tree.Id,
                VesselPersistentId = 2000,
                ParentBranchPointId = "bp-multi",
                IsDebris = true,
            };
            var debrisB = new Recording
            {
                RecordingId = "debris-b",
                TreeId = tree.Id,
                VesselPersistentId = 3000,
                ParentBranchPointId = "bp-multi",
                IsDebris = true,
            };

            tree.Recordings[parent.RecordingId] = parent;
            tree.Recordings[debrisA.RecordingId] = debrisA;
            tree.Recordings[debrisB.RecordingId] = debrisB;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-multi",
                Type = BranchPointType.Breakup,
                UT = 120.0,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { debrisA.RecordingId, debrisB.RecordingId },
            });

            ParsekFlight.FinalizeIndividualRecording(
                parent,
                commitUT: 200.0,
                isSceneExit: true,
                finalizationCache: null,
                treeContext: tree);

            Assert.True(parent.TerminalStateValue.HasValue);
            // Scene-exit path with no live vessel + low-altitude last point →
            // InferTerminalStateFromTrajectory returns Landed.
            Assert.Equal(TerminalState.Landed, parent.TerminalStateValue.Value);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("FinalizeTreeRecordings:") &&
                l.Contains("multi-debris-parent") &&
                l.Contains("terminal=Landed") &&
                l.Contains("leaf=True"));
        }

        /// <summary>
        /// Mirror of the multi-debris cell: the SAME-PID continuation is the
        /// SECOND child of the branch point, so a scan that stopped at the first
        /// child would wrongly call the parent an effective leaf. This is the
        /// shape that discriminates "every child" from "first child only"; the
        /// all-different-PID cell above cannot.
        /// </summary>
        [Fact]
        public void FinalizeIndividualRecording_SamePidChildIsNotFirst_ParentIsNotEffectiveLeaf()
        {
            var tree = new RecordingTree { Id = "tree-4", TreeName = "Debris then continuation" };

            var parent = new Recording
            {
                RecordingId = "ordered-parent",
                TreeId = tree.Id,
                VesselName = "Kerbal W",
                VesselPersistentId = 1000,
                ChildBranchPointId = "bp-ordered",
            };
            parent.Points.Add(new TrajectoryPoint { ut = 100.0, altitude = 8.0 });

            var debris = new Recording
            {
                RecordingId = "ordered-debris",
                TreeId = tree.Id,
                VesselPersistentId = 2000,
                ParentBranchPointId = "bp-ordered",
                IsDebris = true,
            };
            var continuation = new Recording
            {
                RecordingId = "ordered-continuation",
                TreeId = tree.Id,
                VesselPersistentId = 1000,   // same PID as the parent
                ParentBranchPointId = "bp-ordered",
            };

            tree.Recordings[parent.RecordingId] = parent;
            tree.Recordings[debris.RecordingId] = debris;
            tree.Recordings[continuation.RecordingId] = continuation;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-ordered",
                Type = BranchPointType.Breakup,
                UT = 120.0,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                // Order matters: different-PID debris FIRST, same-PID second.
                ChildRecordingIds = new List<string> { debris.RecordingId, continuation.RecordingId },
            });

            ParsekFlight.FinalizeIndividualRecording(
                parent,
                commitUT: 200.0,
                isSceneExit: true,
                finalizationCache: null,
                treeContext: tree);

            Assert.False(parent.TerminalStateValue.HasValue);
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][Flight]") &&
                l.Contains("FinalizeTreeRecordings:") &&
                l.Contains("ordered-parent") &&
                l.Contains("leaf=False"));
        }

        private static RecordingFinalizationCache TestFinalizationCache(
            string recordingId,
            uint vesselPid,
            TerminalState terminalState,
            double terminalUT,
            params OrbitSegment[] segments)
        {
            return new RecordingFinalizationCache
            {
                RecordingId = recordingId,
                VesselPersistentId = vesselPid,
                Owner = FinalizationCacheOwner.BackgroundLoaded,
                Status = FinalizationCacheStatus.Fresh,
                CachedAtUT = terminalUT - 1.0,
                LastObservedUT = terminalUT - 1.0,
                RefreshReason = "unit-test",
                TailStartsAtUT = segments != null && segments.Length > 0
                    ? segments[0].startUT
                    : terminalUT,
                TerminalUT = terminalUT,
                TerminalState = terminalState,
                TerminalBodyName = "Kerbin",
                PredictedSegments = segments != null
                    ? new List<OrbitSegment>(segments)
                    : new List<OrbitSegment>()
            };
        }

        private static OrbitSegment TestOrbitSegment(
            double startUT,
            double endUT,
            bool isPredicted)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = "Kerbin",
                semiMajorAxis = 700000.0,
                eccentricity = 0.2,
                inclination = 1.0,
                longitudeOfAscendingNode = 2.0,
                argumentOfPeriapsis = 3.0,
                meanAnomalyAtEpoch = 0.4,
                epoch = startUT,
                isPredicted = isPredicted
            };
        }

        private static Vessel TestVessel(uint persistentId, Vessel.Situations situation)
        {
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            vessel.persistentId = persistentId;
            vessel.situation = situation;
            return vessel;
        }

        private static ParsekFlight.FinalizationLiveVesselAccess TestLiveVesselAccess =>
            new ParsekFlight.FinalizationLiveVesselAccess(
                isFound: vessel => !ReferenceEquals(vessel, null),
                determineTerminalState: vessel =>
                    RecordingTree.DetermineTerminalState((int)vessel.situation),
                captureTerminalOrbit: (rec, vessel) => { },
                captureTerminalPosition: (rec, vessel) => { },
                tryBackupSnapshot: vessel => null,
                tryRefreshStableTerminalSnapshot: (rec, vessel, isSceneExit, logPrefix) => false);

        private static void AssertDefaultDelegate(
            string fieldName,
            Type declaringType,
            string methodName)
        {
            var field = typeof(ParsekFlight.FinalizationLiveVesselAccess).GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);

            var del = Assert.IsAssignableFrom<Delegate>(
                field.GetValue(ParsekFlight.FinalizationLiveVesselAccess.Default));
            Assert.Equal(declaringType, del.Method.DeclaringType);
            Assert.Equal(methodName, del.Method.Name);
        }
    }
}
