using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The ghost playback engine and other timelines (multiplayer plan r0b-prep-playback, P2a-02).
    /// Two halves. The engine's static coverage helpers take an optional
    /// <see cref="IPlaybackCatalog"/> that falls back to the player's own timeline, so an
    /// instance call that forgets to pass the lane's catalog compiles and answers from the wrong
    /// recordings: a gate over the built IL refuses it. And the three part-visual and map-line
    /// reads of the player's committed trees that stay outside the catalog answer "no tree" for a
    /// trajectory that is not the player's.
    /// </summary>
    [Collection("Sequential")]
    public class PlaybackCatalogEngineTests : IDisposable
    {
        private const uint KerbalPid = 777u;
        private readonly List<string> logLines = new List<string>();

        public PlaybackCatalogEngineTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // The lane's catalog reaches every catalog-taking call
        // ------------------------------------------------------------------

        [Fact]
        public void EngineAndPositioner_NeverLeaveOutTheCatalogTheyHold()
        {
            var omitted = new List<string>();
            var calleesByOwner = new Dictionary<Type, HashSet<string>>();
            foreach (Type owner in new[] { typeof(GhostPlaybackEngine), typeof(ParsekFlightGhostPositioner) })
            {
                var callees = calleesByOwner[owner] = new HashSet<string>();
                foreach (MethodBase caller in MethodsHoldingACatalog(owner))
                {
                    foreach (KeyValuePair<MethodBase, OpCode> call in IlFieldWriteWalk.NamedMethodsWithLastPush(caller))
                    {
                        ParameterInfo last = call.Key.GetParameters().LastOrDefault();
                        if (last == null || last.ParameterType != typeof(IPlaybackCatalog)) continue;
                        callees.Add(call.Key.Name);
                        if (call.Value == OpCodes.Ldnull)
                            omitted.Add(caller.DeclaringType.Name + "::" + caller.Name + " -> " + call.Key.Name);
                    }
                }
            }

            Assert.True(omitted.Count == 0,
                "these calls leave the catalog out and read the player's own timeline: "
                + string.Join(", ", omitted));
            // Not vacuous: the scan saw the engine's helpers and the positioner's calls to them.
            Assert.Subset(calleesByOwner[typeof(GhostPlaybackEngine)], new HashSet<string>
            {
                nameof(GhostPlaybackEngine.ShouldUseLoopAnchoredDebrisChain),
                nameof(GhostPlaybackEngine.ShouldApplyOrdinaryParentAnchoredDebrisCoveragePolicy),
                nameof(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage),
                nameof(GhostPlaybackEngine.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap),
                nameof(GhostPlaybackEngine.AuthoredFrameGapHasShadowCoverage),
                nameof(GhostPlaybackEngine.ShouldPositionLoopFromOrbitTail),
                nameof(GhostPlaybackEngine.ShouldCompleteParentAnchoredDebrisEndpointCoverageMiss),
                nameof(GhostPlaybackEngine.TryResolvePendingPlaybackInterpolation),
            });
            Assert.Subset(calleesByOwner[typeof(ParsekFlightGhostPositioner)], new HashSet<string>
            {
                nameof(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage),
                nameof(GhostPlaybackEngine.ShouldSkipRecordedRelativeResolverForAuthoredFrameGap),
            });
        }

        // An instance method reaches the owner's catalog (the engine's field, the positioner's lane), a static one only a catalog it is
        // handed. A static without one (a caller of the player's own timeline) is not held to it.
        private static IEnumerable<MethodBase> MethodsHoldingACatalog(Type owner)
        {
            const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var types = new List<Type> { owner };
            types.AddRange(owner.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic));
            foreach (Type t in types)
            {
                foreach (MethodBase m in t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)))
                {
                    if (!m.IsStatic || m.GetParameters().Any(p => p.ParameterType == typeof(IPlaybackCatalog)))
                        yield return m;
                }
            }
        }

        // ------------------------------------------------------------------
        // A trajectory that is not the player's gets the no-tree answer
        // ------------------------------------------------------------------

        // The player's committed split: "pod" ends on Jeb's seat dismount and "jeb" begins there.
        private static void CommitOwnSeatSplit(BranchPointType type, out Recording pod, out Recording jeb)
        {
            pod = Pod("own-tree");
            jeb = Jeb("own-tree");
            var split = new BranchPoint { Id = "bp", UT = pod.EndUT, Type = type };
            split.ParentRecordingIds.Add(pod.RecordingId);
            split.ChildRecordingIds.Add(jeb.RecordingId);
            var tree = new RecordingTree { Id = "own-tree", ActiveRecordingId = pod.RecordingId };
            tree.BranchPoints.Add(split);
            tree.Recordings[pod.RecordingId] = pod;
            tree.Recordings[jeb.RecordingId] = jeb;
            RecordingStore.AddCommittedTreeForTesting(tree);
        }

        private static Recording Pod(string treeId)
        {
            var rec = new Recording
            {
                RecordingId = "pod", TreeId = treeId, ChildBranchPointId = "bp",
                ExplicitStartUT = 14.0, ExplicitEndUT = 44.9,
            };
            rec.PartEvents.Add(KerbalLeaves());
            return rec;
        }

        private static Recording Jeb(string treeId) => new Recording
        {
            RecordingId = "jeb", TreeId = treeId, ParentBranchPointId = "bp",
            EvaCrewName = "Jebediah Kerman", ExplicitStartUT = 44.9, ExplicitEndUT = 55.0,
        };

        private static PartEvent KerbalLeaves() => new PartEvent
        {
            ut = 44.88, eventType = PartEventType.Decoupled, partPersistentId = KerbalPid, partName = "kerbalEVA",
        };

        // Another timeline's flight is an IPlaybackTrajectory and no Recording. This one is the
        // worst case: it carries the id of the player's own recording and the same part events.
        private static MockTrajectory OtherTimelinePod()
        {
            var traj = new MockTrajectory { RecordingId = "pod", StartUTOverride = 14.0, EndUTOverride = 44.9 };
            traj.PartEvents.Add(KerbalLeaves());
            return traj;
        }

        [Fact]
        public void HeldDismount_ATrajectoryOfAnotherTimeline_ReadsNoTree()
        {
            CommitOwnSeatSplit(BranchPointType.EVA, out Recording pod, out _);
            var own = new GhostPlaybackState { recordingId = "pod" };
            GhostPlaybackLogic.BindHeldDismountKerbalPart(own, pod);
            Assert.Equal(KerbalPid, own.heldDismountKerbalPartPid);
            Assert.NotNull(GhostPlaybackLogic.GetHeldDismountTree(pod));

            logLines.Clear();
            var state = new GhostPlaybackState { recordingId = "pod", heldDismountKerbalPartPid = 5u };
            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, OtherTimelinePod());
            Assert.Equal(0u, state.heldDismountKerbalPartPid);
            Assert.Null(GhostPlaybackLogic.GetHeldDismountTree(OtherTimelinePod()));
            Assert.Contains(logLines, l => l.Contains("[GhostVisual]") && l.Contains("Seat dismount not held")
                && l.Contains("reason=" + GhostPlaybackLogic.HeldDismountNoRecording));
        }

        [Fact]
        public void HeldDismount_ARecordingWithAForeignTreeId_ReadsNoTree()
        {
            CommitOwnSeatSplit(BranchPointType.EVA, out _, out _);

            var state = new GhostPlaybackState { recordingId = "pod", heldDismountKerbalPartPid = 5u };
            GhostPlaybackLogic.BindHeldDismountKerbalPart(state, Pod("foreign-tree"));
            Assert.Equal(0u, state.heldDismountKerbalPartPid);
            Assert.Null(GhostPlaybackLogic.GetHeldDismountTree(Pod("foreign-tree")));
            Assert.Null(GhostPlaybackLogic.GetHeldDismountTree(Pod(null)));
            Assert.Contains(logLines, l => l.Contains("reason=" + GhostPlaybackLogic.HeldDismountNoTree));
        }

        [Fact]
        public void SeatDismountParent_ARecordingWithAForeignTreeId_HasNone()
        {
            CommitOwnSeatSplit(BranchPointType.EVA, out Recording pod, out Recording jeb);

            Assert.Same(pod, GhostPlaybackLogic.GetSeatDismountParent(jeb));
            Assert.Null(GhostPlaybackLogic.GetSeatDismountParent(Jeb("foreign-tree")));
            Assert.Null(GhostPlaybackLogic.GetSeatDismountParent(Jeb(null)));
        }

        [Fact]
        public void NozzleGlowSplitParent_ATrajectoryThatIsNotThePlayers_HasNone()
        {
            CommitOwnSeatSplit(BranchPointType.Undock, out Recording pod, out Recording jeb);

            Assert.Same(pod, GhostPlaybackLogic.GetNozzleGlowSplitParent(jeb));
            Assert.Null(GhostPlaybackLogic.GetNozzleGlowSplitParent(Jeb("foreign-tree")));
            // The spawn-time bind reaches the split parent and the chain rows only through this
            // unwrap, so a trajectory that is no Recording asks the store for neither.
            Assert.Null(GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(OtherTimelinePod()));
            Assert.Null(GhostPlaybackLogic.ResolveNozzleGlowHistoryRecording(
                new Parsek.Reaim.ReaimedTrajectory(OtherTimelinePod(), new List<OrbitSegment>())));
            Assert.Null(GhostPlaybackLogic.GetNozzleGlowSplitParent(null));
        }

        [Fact]
        public void CommittedTreeActiveRecording_ARecordingWithAForeignTreeId_IsNot()
        {
            CommitOwnSeatSplit(BranchPointType.EVA, out Recording pod, out _);

            Assert.True(GhostPlaybackLogic.IsCommittedTreeActiveRecording(pod));
            Assert.False(GhostPlaybackLogic.IsCommittedTreeActiveRecording(Pod("foreign-tree")));
            Assert.False(GhostPlaybackLogic.IsCommittedTreeActiveRecording(Pod(null)));
        }
    }
}
