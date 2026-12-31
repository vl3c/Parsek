using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class RecordingOptimizerTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RecordingOptimizerTests()
        {
            // Most tests suppress logging entirely. Tests that assert on log
            // output flip SuppressLogging back off + register the sink locally.
            ParsekLog.SuppressLogging = true;
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekScenario.ResetInstanceForTesting();
        }

        private void EnableLogCapture()
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        private static ParsekScenario InstallScenarioWithSupersedes(
            params RecordingSupersedeRelation[] relations)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(relations),
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            return scenario;
        }

        private static RecordingSupersedeRelation MakeSupersedeRelation(string oldId, string newId)
        {
            return new RecordingSupersedeRelation
            {
                RelationId = "rsr_" + oldId + "_" + newId,
                OldRecordingId = oldId,
                NewRecordingId = newId,
                UT = 0.0,
            };
        }

        #region Helpers

        private static Recording MakeChainSegment(string chainId, int chainIndex,
            string phase = "exo", string body = "Mun", double startUT = 17000, double endUT = 17060)
        {
            var rec = new Recording
            {
                ChainId = chainId,
                ChainIndex = chainIndex,
                ChainBranch = 0,
                SegmentPhase = phase,
                SegmentBodyName = body,
                LoopPlayback = false,
                PlaybackEnabled = true,
                Hidden = false,
                LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel,
                LoopAnchorVesselId = 0,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 50000 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000 });
            return rec;
        }

        private static Recording MakeRecordingWithSections(double startUT, double midUT, double endUT,
            SegmentEnvironment env1, SegmentEnvironment env2,
            string body1 = "Kerbin", string body2 = "Kerbin")
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = startUT, altitude = 80000, bodyName = body1 });
            rec.Points.Add(new TrajectoryPoint { ut = midUT - 1, altitude = 40000, bodyName = body1 });
            rec.Points.Add(new TrajectoryPoint { ut = midUT, altitude = 30000, bodyName = body2 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 100, bodyName = body2 });

            rec.TrackSections.Add(new TrackSection
            {
                environment = env1,
                startUT = startUT,
                endUT = midUT,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = env2,
                startUT = midUT,
                endUT = endUT,
                frames = new List<TrajectoryPoint>()
            });
            return rec;
        }

        private static Recording MakeRecordingWith3Sections(
            double ut0, double ut1, double ut2, double ut3,
            SegmentEnvironment env1, SegmentEnvironment env2, SegmentEnvironment env3,
            string body1 = "Kerbin", string body2 = "Kerbin", string body3 = "Mun")
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = ut0, altitude = 80000, bodyName = body1 });
            rec.Points.Add(new TrajectoryPoint { ut = ut1 - 1, altitude = 40000, bodyName = body1 });
            rec.Points.Add(new TrajectoryPoint { ut = ut1, altitude = 30000, bodyName = body2 });
            rec.Points.Add(new TrajectoryPoint { ut = ut2 - 1, altitude = 20000, bodyName = body2 });
            rec.Points.Add(new TrajectoryPoint { ut = ut2, altitude = 10000, bodyName = body3 });
            rec.Points.Add(new TrajectoryPoint { ut = ut3, altitude = 100, bodyName = body3 });

            rec.TrackSections.Add(new TrackSection
            {
                environment = env1, startUT = ut0, endUT = ut1,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = env2, startUT = ut1, endUT = ut2,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = env3, startUT = ut2, endUT = ut3,
                frames = new List<TrajectoryPoint>()
            });
            return rec;
        }

        private static TrajectoryPoint PointAt(double ut, double altitude = 0)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                altitude = altitude,
                bodyName = "Kerbin",
                rotation = Quaternion.identity,
                velocity = Vector3.zero,
            };
        }

        private static OrbitSegment PredictedOrbitSegment(double startUT, double endUT)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.08,
                semiMajorAxis = 800000.0,
                longitudeOfAscendingNode = 120.0,
                argumentOfPeriapsis = 45.0,
                meanAnomalyAtEpoch = 0.1,
                epoch = startUT,
                isPredicted = true,
                orbitalFrameRotation = Quaternion.identity,
                angularVelocity = Vector3.zero
            };
        }

        #endregion

        #region CanAutoMerge

        [Fact]
        public void CanAutoMerge_SamePhase_DefaultSettings_ReturnsTrue()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_DifferentPhase_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0, phase: "exo");
            var b = MakeChainSegment("chain1", 1, phase: "approach");
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_ContinuousEvaAtmoToSurface_ReturnsTrue()
        {
            var a = MakeChainSegment("chain1", 0, phase: "atmo", body: "Kerbin", startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, phase: "surface", body: "Kerbin", startUT: 17029.5, endUT: 17060);
            a.EvaCrewName = "Bill Kerman";
            b.EvaCrewName = "Bill Kerman";
            a.ParentRecordingId = "parent-1";
            b.ParentRecordingId = "parent-1";
            a.VesselPersistentId = 1001;
            b.VesselPersistentId = 1001;

            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_EvaAtmoToSurface_DifferentVesselPids_ReturnsFalse()
        {
            // The VesselPersistentId-mismatch arm of the EVA identity check: two
            // DIFFERENT vessels' EVA recordings across the atmo/surface boundary must
            // not merge. The other EVA fixtures here use equal pids or leave the pid
            // at 0, where the mismatch conjunct is undiscriminated.
            var a = MakeChainSegment("chain1", 0, phase: "atmo", body: "Kerbin", startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, phase: "surface", body: "Kerbin", startUT: 17029.5, endUT: 17060);
            a.EvaCrewName = "Bill Kerman";
            b.EvaCrewName = "Bill Kerman";
            a.ParentRecordingId = "parent-1";
            b.ParentRecordingId = "parent-1";
            a.VesselPersistentId = 1001;
            b.VesselPersistentId = 1002;

            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_GappedEvaAtmoToSurface_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0, phase: "atmo", body: "Kerbin", startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, phase: "surface", body: "Kerbin", startUT: 17033.1, endUT: 17060);
            a.EvaCrewName = "Bill Kerman";
            b.EvaCrewName = "Bill Kerman";
            a.ParentRecordingId = "parent-1";
            b.ParentRecordingId = "parent-1";

            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_NonEvaAtmoToSurface_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0, phase: "atmo", body: "Kerbin", startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, phase: "surface", body: "Kerbin", startUT: 17029.5, endUT: 17060);

            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_EvaAtmoToSurface_UnknownBody_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0, phase: "atmo", body: "Kerbin", startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, phase: "surface", body: "Kerbin", startUT: 17029.5, endUT: 17060);
            a.EvaCrewName = "Bill Kerman";
            b.EvaCrewName = "Bill Kerman";
            a.ParentRecordingId = "parent-1";
            b.ParentRecordingId = "parent-1";
            a.SegmentBodyName = null;

            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_DifferentBody_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0, body: "Mun");
            var b = MakeChainSegment("chain1", 1, body: "Minmus");
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_LoopEnabled_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.LoopPlayback = true;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_PlaybackDisabled_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            b.PlaybackEnabled = false;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_Hidden_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.Hidden = true;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_CustomLoopInterval_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            b.LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel + 15.0;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_UntouchedRecordingFieldInit_StaysInLockstepWithSentinel()
        {
            // Regression guard for a prior bug: DefaultLoopIntervalSeconds was bumped
            // 10 -> 30 and RecordingOptimizer.CanAutoMerge used it as the "untouched"
            // sentinel, but Recording.LoopIntervalSeconds field init stayed at 10. Fresh
            // captures and legacy saves then failed the guard (10 != 30) and stopped
            // auto-merging. This test pins the invariant: the field init and the sentinel
            // MUST be equal.
            var fresh = new Recording();
            Assert.Equal(LoopTiming.UntouchedLoopIntervalSentinel, fresh.LoopIntervalSeconds);
        }

        [Fact]
        public void CanAutoMerge_AnchorSet_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.LoopAnchorVesselId = 12345;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_LoopStartUTSet_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.LoopStartUT = 500;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_LoopEndUTSet_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            b.LoopEndUT = 600;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_DifferentGroups_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.RecordingGroups = new List<string> { "GroupA" };
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_FolderMergeHoldOnEitherSide_ReturnsFalse()
        {
            // A load that folded a hand-made folder away must not let the pass join rows the
            // player's folders kept apart (ManualFolderFoldBack, todo MANUAL-FOLDERS-REMOVED).
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
            b.FolderMergeHold = true;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
            b.FolderMergeHold = false;
            a.FolderMergeHold = true;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_SameGroups_ReturnsTrue()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.RecordingGroups = new List<string> { "GroupA" };
            b.RecordingGroups = new List<string> { "GroupA" };
            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_BranchPointBetween_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.ChildBranchPointId = "bp_001";
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_HasGhostingTriggerEvents_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.PartEvents.Add(new PartEvent { eventType = PartEventType.FairingJettisoned, ut = 17010 });
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_DifferentChain_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain2", 1);
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_NonConsecutiveIndex_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 2); // gap
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_NonZeroBranch_ReturnsFalse()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            b.ChainBranch = 1;
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_NullInputs_ReturnsFalse()
        {
            Assert.False(RecordingOptimizer.CanAutoMerge(null, new Recording()));
            Assert.False(RecordingOptimizer.CanAutoMerge(new Recording(), null));
        }

        // --- M2 harvest data (plan D13) ------------------------------------

        private static RouteRunCargoManifest MakeRunManifest(
            double startOre, double endOre, bool endCaptured = true, params uint[] pids)
        {
            if (pids == null || pids.Length == 0)
                pids = new uint[] { 100u, 200u };
            return new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(pids),
                StartTransportResources = new Dictionary<string, ResourceAmount>
                {
                    { "Ore", new ResourceAmount { amount = startOre, maxAmount = 1500.0 } }
                },
                EndTransportResources = endCaptured
                    ? new Dictionary<string, ResourceAmount>
                    {
                        { "Ore", new ResourceAmount { amount = endOre, maxAmount = 1500.0 } }
                    }
                    : null,
                EndCaptured = endCaptured
            };
        }

        private static List<RouteHarvestWindow> MakeHarvestWindows(int count)
        {
            var windows = new List<RouteHarvestWindow>();
            for (int i = 0; i < count; i++)
            {
                windows.Add(new RouteHarvestWindow
                {
                    WindowId = "harvest-" + i,
                    StartUT = 17000 + i * 10,
                    EndUT = 17005 + i * 10,
                });
            }
            return windows;
        }

        // catches (round-2 correction 3 / report pin c): blocking the merge
        // pass on ANY run manifest. RunOptimizationPass runs on every save
        // load; window-less post-M2 recordings MUST keep auto-merging or the
        // pass is silently disabled globally.
        [Fact]
        public void CanAutoMerge_WindowlessRunManifests_StillMerges()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.RouteRunManifest = MakeRunManifest(0.0, 50.0);
            b.RouteRunManifest = MakeRunManifest(50.0, 120.0);

            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        // catches (plan D13): merging away the D5 bridge witnesses - harvest
        // WINDOWS on either side refuse the merge.
        [Fact]
        public void CanAutoMerge_RefusesWhenHarvestDataPresent()
        {
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.RouteHarvestWindows = MakeHarvestWindows(2);
            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));

            var c = MakeChainSegment("chain2", 0);
            var d = MakeChainSegment("chain2", 1);
            d.RouteHarvestWindows = MakeHarvestWindows(1);
            Assert.False(RecordingOptimizer.CanAutoMerge(c, d));
        }

        [Fact]
        public void CanAutoMerge_HarvestRefusal_LogsCounts()
        {
            EnableLogCapture();
            var a = MakeChainSegment("chain1", 0);
            var b = MakeChainSegment("chain1", 1);
            a.RouteHarvestWindows = MakeHarvestWindows(2);
            b.RouteHarvestWindows = MakeHarvestWindows(1);

            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("Merge refused: harvest windows present")
                && l.Contains("a=2") && l.Contains("b=1"));
        }

        // catches (plan D13): the merge compose - matching pid scope keeps
        // first's START + second's END + the scope set; the merged span stays
        // an honest manifest.
        [Fact]
        public void MergeInto_ComposesRunManifests_OnScopeMatch()
        {
            var target = MakeChainSegment("chain1", 0);
            var absorbed = MakeChainSegment("chain1", 1, startUT: 17060, endUT: 17120);
            target.RouteRunManifest = MakeRunManifest(0.0, 50.0, endCaptured: true, 100u, 200u);
            // Same scope, different list order: scope identity is a SET.
            absorbed.RouteRunManifest = MakeRunManifest(50.0, 120.0, endCaptured: true, 200u, 100u);

            RecordingOptimizer.MergeInto(target, absorbed);

            Assert.NotNull(target.RouteRunManifest);
            Assert.True(target.RouteRunManifest.IsComplete);
            Assert.Equal(0.0, target.RouteRunManifest.StartTransportResources["Ore"].amount);
            Assert.Equal(120.0, target.RouteRunManifest.EndTransportResources["Ore"].amount);
            Assert.Equal(2, target.RouteRunManifest.TransportPartPersistentIds.Count);
        }

        // catches (plan D13): composing across a scope change (different
        // physical transport composition) - the merged manifest is VOIDED and
        // the presence gate degrades the tree to legacy analysis.
        [Fact]
        public void MergeInto_VoidsRunManifest_OnScopeMismatch()
        {
            EnableLogCapture();
            var target = MakeChainSegment("chain1", 0);
            var absorbed = MakeChainSegment("chain1", 1, startUT: 17060, endUT: 17120);
            target.RouteRunManifest = MakeRunManifest(0.0, 50.0, endCaptured: true, 100u, 200u);
            absorbed.RouteRunManifest = MakeRunManifest(50.0, 120.0, endCaptured: true, 100u, 999u);

            RecordingOptimizer.MergeInto(target, absorbed);

            Assert.Null(target.RouteRunManifest);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("RouteRunManifest voided")
                && l.Contains("reason=merge-scope-mismatch"));
        }

        // catches: a one-sided manifest (post-M2 leg merged with a pre-M2 or
        // voided leg) surviving the merge - the merged span cannot be
        // described honestly, so it voids.
        [Fact]
        public void MergeInto_VoidsRunManifest_OneSided()
        {
            var target = MakeChainSegment("chain1", 0);
            var absorbed = MakeChainSegment("chain1", 1, startUT: 17060, endUT: 17120);
            target.RouteRunManifest = MakeRunManifest(0.0, 50.0);
            // absorbed has no manifest

            RecordingOptimizer.MergeInto(target, absorbed);

            Assert.Null(target.RouteRunManifest);
        }

        [Fact]
        public void ComposeRunManifestsForMerge_BothNull_Null()
        {
            Assert.Null(RecordingOptimizer.ComposeRunManifestsForMerge(null, null, "a", "b"));
        }

        [Fact]
        public void ComposeRunManifestsForMerge_StartOnlySecond_ComposedStaysIncomplete()
        {
            // A second half that never completed its END (ForceStop-shaped)
            // composes into a start-only manifest: scope + first START kept,
            // EndCaptured stays false so the presence gate still degrades.
            RouteRunCargoManifest composed = RecordingOptimizer.ComposeRunManifestsForMerge(
                MakeRunManifest(0.0, 50.0, endCaptured: true),
                MakeRunManifest(50.0, 0.0, endCaptured: false),
                "first", "second");

            Assert.NotNull(composed);
            Assert.False(composed.EndCaptured);
            Assert.False(composed.IsComplete);
            Assert.Equal(0.0, composed.StartTransportResources["Ore"].amount);
            Assert.Null(composed.EndTransportResources);
        }

        [Fact]
        public void PartPidScopesMatch_OrderInsensitive_EmptyNeverMatches()
        {
            Assert.True(RecordingOptimizer.PartPidScopesMatch(
                new List<uint> { 1u, 2u, 3u }, new List<uint> { 3u, 1u, 2u }));
            Assert.False(RecordingOptimizer.PartPidScopesMatch(
                new List<uint> { 1u, 2u }, new List<uint> { 1u, 2u, 3u }));
            Assert.False(RecordingOptimizer.PartPidScopesMatch(null, new List<uint> { 1u }));
            Assert.False(RecordingOptimizer.PartPidScopesMatch(
                new List<uint>(), new List<uint>()));
        }

        private static RouteHarvestWindow MakeSpanWindow(string id, double startUT, double endUT)
        {
            return new RouteHarvestWindow { WindowId = id, StartUT = startUT, EndUT = endUT };
        }

        // catches (logistics D13, revised by plan-route-loop-start-choice step A): a split
        // half keeping a run manifest whose END describes the original full span (the run
        // manifest stays voided on BOTH halves), harvest windows dropped instead of kept,
        // a window landing on the half that does not hold its StartUT, a window that
        // straddles the cut being clipped or copied to both halves, or a window copied
        // rather than moved.
        [Fact]
        public void Split_VoidsRunManifest_PartitionsHarvestWindowsByStartUT_Whole()
        {
            EnableLogCapture();
            Recording rec = MakeRecordingWithSections(
                17000, 17100, 17200,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.RecordingId = "split-harvest";
            rec.RouteRunManifest = MakeRunManifest(0.0, 120.0);
            RouteHarvestWindow before = MakeSpanWindow("before", 17010, 17050);
            RouteHarvestWindow across = MakeSpanWindow("across", 17080, 17150);
            RouteHarvestWindow openAcross = MakeSpanWindow("open-across", 17090, double.NaN);
            RouteHarvestWindow atCut = MakeSpanWindow("at-cut", 17100, 17110);
            RouteHarvestWindow after = MakeSpanWindow("after", 17120, 17180);
            // List order is not time order: the partition reads each window's StartUT.
            rec.RouteHarvestWindows = new List<RouteHarvestWindow> { after, across, before, atCut, openAcross };

            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.NotNull(second);
            Assert.Null(rec.RouteRunManifest);
            Assert.Null(second.RouteRunManifest);
            Assert.Equal(new[] { "across", "before", "open-across" },
                rec.RouteHarvestWindows.Select(w => w.WindowId).ToArray());
            Assert.Equal(new[] { "after", "at-cut" },
                second.RouteHarvestWindows.Select(w => w.WindowId).ToArray());
            // Moved, not copied, and never clipped at the cut.
            Assert.Same(across, rec.RouteHarvestWindows[0]);
            Assert.Equal(17080, across.StartUT);
            Assert.Equal(17150, across.EndUT);
            Assert.True(openAcross.IsOpen);
            Assert.Same(after, second.RouteHarvestWindows[0]);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("Split: run manifest voided on both halves (had=1)")
                && l.Contains("harvest windows kept by start UT first=3 second=2 straddling=2")
                && l.Contains("recording=split-harvest"));
        }

        // catches: a half left with an empty (non-null) window list, which the hasher and the
        // codec would read as a different shape than null; and a split of a recording with
        // windows only after the cut leaving the windows on the first half.
        [Fact]
        public void Split_HarvestWindowsAllAfterCut_FirstHalfNull_RunManifestAbsentLogsHad0()
        {
            EnableLogCapture();
            Recording rec = MakeRecordingWithSections(
                17000, 17100, 17200,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.RecordingId = "split-harvest-late";
            rec.RouteHarvestWindows = new List<RouteHarvestWindow> { MakeSpanWindow("late", 17150, 17190) };

            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Null(rec.RouteHarvestWindows);
            Assert.Equal("late", Assert.Single(second.RouteHarvestWindows).WindowId);
            Assert.Null(rec.RouteRunManifest);
            Assert.Null(second.RouteRunManifest);
            Assert.Contains(logLines, l => l.Contains("Split: run manifest voided on both halves (had=0)")
                && l.Contains("first=0 second=1 straddling=0"));
        }

        // catches: the pure partition helper diverging from the split (null entries, a window
        // with no StartUT, a NaN cut, an empty list normalised to null on both halves).
        [Fact]
        public void MoveRouteHarvestWindowsTo_EdgeCases()
        {
            var first = new Recording
            {
                RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    null, MakeSpanWindow("no-start", double.NaN, 10), MakeSpanWindow("early", 5, 20),
                },
            };
            var second = new Recording();
            first.MoveRouteHarvestWindowsTo(second, 10, out int moved, out int kept, out int straddling);
            Assert.Equal(2, moved);
            Assert.Equal(1, kept);
            Assert.Equal(1, straddling);
            Assert.Equal("early", Assert.Single(first.RouteHarvestWindows).WindowId);
            Assert.Null(second.RouteHarvestWindows[0]);
            Assert.Equal("no-start", second.RouteHarvestWindows[1].WindowId);

            var nanCut = new Recording { RouteHarvestWindows = new List<RouteHarvestWindow> { MakeSpanWindow("w", 5, 6) } };
            var nanSecond = new Recording();
            nanCut.MoveRouteHarvestWindowsTo(nanSecond, double.NaN, out moved, out kept, out _);
            Assert.Equal(1, moved);
            Assert.Equal(0, kept);
            Assert.Null(nanCut.RouteHarvestWindows);

            var empty = new Recording { RouteHarvestWindows = new List<RouteHarvestWindow>() };
            var emptySecond = new Recording { RouteHarvestWindows = new List<RouteHarvestWindow>() };
            empty.MoveRouteHarvestWindowsTo(emptySecond, 10, out moved, out kept, out straddling);
            Assert.Equal(0, moved + kept + straddling);
            Assert.Null(empty.RouteHarvestWindows);
            Assert.Null(emptySecond.RouteHarvestWindows);
        }

        // catches: the Re-Fly HEAD / TIP split (SplitAtUT inside a section, which clones the
        // straddled section at the cut) partitioning by a different rule than the optimizer's.
        [Fact]
        public void SplitAtUT_PartitionsHarvestWindowsByStartUT_SameRuleAsSplitAtSection()
        {
            Recording rec = MakeRecordingWithSections(
                17000, 17100, 17200,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.RecordingId = "splitut-harvest";
            // A sample exactly at the cut, so the split interpolates no boundary point
            // (Quaternion.Slerp is a Unity internal call the headless host cannot run).
            rec.Points.Insert(3, new TrajectoryPoint { ut = 17150, altitude = 5000, bodyName = "Kerbin" });
            rec.RouteRunManifest = MakeRunManifest(0.0, 120.0);
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeSpanWindow("head", 17010, 17040),
                MakeSpanWindow("straddle", 17140, 17160),
                MakeSpanWindow("tip", 17150, 17190),
            };

            Recording tip = RecordingOptimizer.SplitAtUT(rec, 17150);

            Assert.NotNull(tip);
            Assert.Null(rec.RouteRunManifest);
            Assert.Null(tip.RouteRunManifest);
            Assert.Equal(new[] { "head", "straddle" }, rec.RouteHarvestWindows.Select(w => w.WindowId).ToArray());
            Assert.Equal(new[] { "tip" }, tip.RouteHarvestWindows.Select(w => w.WindowId).ToArray());
            Assert.Equal(17160, rec.RouteHarvestWindows[1].EndUT);
        }

        [Fact]
        public void Split_NoHarvestData_NoVoidLog()
        {
            EnableLogCapture();
            Recording rec = MakeRecordingWithSections(
                17000, 17100, 17200,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.RecordingId = "split-plain";

            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.NotNull(second);
            Assert.DoesNotContain(logLines, l => l.Contains("Split: run manifest voided"));
            Assert.Null(rec.RouteHarvestWindows);
            Assert.Null(second.RouteHarvestWindows);
        }

        // A Re-Fly slot's open/closed bit is read from the slot's effective chain
        // TIP, and the split moves the terminal onto the second half - which makes
        // that half the tip. Leaving the second half at Recording.MergeState's
        // Immutable default silently closed the slot and the reaper then deleted its
        // rewind-point quicksave (session 2026-09-08_2317_refly-a-manual).
        [Fact]
        public void SplitAtSection_CarriesMergeStateToTheTerminalCarryingHalf()
        {
            EnableLogCapture();
            Recording rec = MakeRecordingWithSections(
                17000, 17100, 17200,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "split-open-slot";
            rec.TerminalStateValue = TerminalState.Destroyed;
            rec.MergeState = MergeState.CommittedProvisional;

            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.NotNull(second);
            // The terminal moved (pre-existing behavior) ...
            Assert.Equal(TerminalState.Destroyed, second.TerminalStateValue);
            Assert.Null(rec.TerminalStateValue);
            // ... and the open bit travelled with it.
            Assert.Equal(MergeState.CommittedProvisional, second.MergeState);
            // Copy, not move: the first half keeps its state. That is inert - it stays
            // chain-linked behind the tip, and every open/closed read goes through the tip.
            Assert.Equal(MergeState.CommittedProvisional, rec.MergeState);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("Split: MergeState=CommittedProvisional carried with terminal=Destroyed"));
        }

        [Fact]
        public void SplitAtSection_ImmutableOriginalStaysImmutableOnBothHalves()
        {
            Recording rec = MakeRecordingWithSections(
                17000, 17100, 17200,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "split-sealed";
            rec.TerminalStateValue = TerminalState.Landed;
            rec.MergeState = MergeState.Immutable;

            Recording second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.NotNull(second);
            Assert.Equal(TerminalState.Landed, second.TerminalStateValue);
            // The carry never OPENS a sealed recording - it only preserves what the
            // original already was.
            Assert.Equal(MergeState.Immutable, second.MergeState);
            Assert.Equal(MergeState.Immutable, rec.MergeState);
        }

        // --- Supersede-row guard (post-Re-Fly-split HEAD/TIP invariant) -----
        //
        // After RecordingTreeSplitter.SplitOriginAtRewindUT splits the origin
        // recording into HEAD (visible) and TIP (superseded by fork), the two
        // adjacent chain siblings share a ChainId. The optimizer's next pass
        // could otherwise see them as merge candidates and glue them back
        // together. The supersede-row guard rejects merging if either side
        // appears as `OldRecordingId` in scenario.RecordingSupersedes.

        [Fact]
        public void CanAutoMerge_BothNonSuperseded_AllowsAsBefore()
        {
            // Sanity: with no supersede rows installed, the pre-fix path is
            // still reachable. Locks in that the new guard is a no-op when
            // there is nothing to guard against.
            InstallScenarioWithSupersedes();

            var a = MakeChainSegment("chain1", 0);
            a.RecordingId = "head_id";
            var b = MakeChainSegment("chain1", 1);
            b.RecordingId = "tip_id";

            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_RejectsHeadAndTipAfterSplit()
        {
            // Two adjacent chain siblings sharing ChainId / env-class — they
            // would normally merge. A supersede row marks TIP as superseded
            // by the fork → the guard rejects.
            InstallScenarioWithSupersedes(MakeSupersedeRelation("tip_id", "fork_id"));
            EnableLogCapture();

            var head = MakeChainSegment("chain1", 0);
            head.RecordingId = "head_id";
            var tip = MakeChainSegment("chain1", 1);
            tip.RecordingId = "tip_id";

            Assert.False(RecordingOptimizer.CanAutoMerge(head, tip));

            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("CanAutoMerge")
                && l.Contains("head_id")
                && l.Contains("tip_id")
                && l.Contains("supersede"));
        }

        [Fact]
        public void CanAutoMerge_RejectsWhenAIsSuperseded()
        {
            // Symmetric case: `a` is the OldRecordingId in the supersede row.
            // The guard rejects regardless of which side carries the relation.
            InstallScenarioWithSupersedes(MakeSupersedeRelation("a_id", "successor_id"));

            var a = MakeChainSegment("chain1", 0);
            a.RecordingId = "a_id";
            var b = MakeChainSegment("chain1", 1);
            b.RecordingId = "b_id";

            Assert.False(RecordingOptimizer.CanAutoMerge(a, b));
        }

        [Fact]
        public void CanAutoMerge_JournalActive_RejectsHeadPlusTipBeforeTheRowsExist()
        {
            // M8: a crash between the split save and Durable Save #1 leaves HEAD + TIP on
            // disk with no supersede row yet; the cold OnLoad's pass runs before the
            // finisher and must not glue them back.
            EnableLogCapture();
            var scenario = InstallScenarioWithSupersedes();
            scenario.ActiveReFlySessionMarker = new ReFlySessionMarker
            {
                SessionId = "sess_m8",
                OriginChildRecordingId = "head_id",
                ActiveReFlyRecordingId = "fork_id",
                SupersedeTargetId = "tip_id",
            };
            scenario.ActiveMergeJournal = new MergeJournal { SessionId = "sess_m8", Phase = MergeJournal.Phases.Split };

            var head = MakeChainSegment("chain1", 0);
            head.RecordingId = "head_id";
            var tip = MakeChainSegment("chain1", 1);
            tip.RecordingId = "tip_id";

            Assert.False(RecordingOptimizer.CanAutoMerge(head, tip, CommittedListOptimizer.CollectLiveReFlyMergeHeldIds()));
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("rejecting merge of 'head_id' + 'tip_id'")
                && l.Contains("Re-Fly merge not finished"));

            // The provisional is protected only while the journal is active.
            var forkA = MakeChainSegment("chain2", 0);
            forkA.RecordingId = "fork_id";
            var forkB = MakeChainSegment("chain2", 1);
            forkB.RecordingId = "fork_tail_id";
            Assert.False(RecordingOptimizer.CanAutoMerge(forkA, forkB, CommittedListOptimizer.CollectLiveReFlyMergeHeldIds()));
            scenario.ActiveMergeJournal = null;
            Assert.True(RecordingOptimizer.CanAutoMerge(forkA, forkB, CommittedListOptimizer.CollectLiveReFlyMergeHeldIds()));
            // The marker alone still protects its supersede target.
            Assert.False(RecordingOptimizer.CanAutoMerge(head, tip, CommittedListOptimizer.CollectLiveReFlyMergeHeldIds()));

            scenario.ActiveReFlySessionMarker = null;
            Assert.True(RecordingOptimizer.CanAutoMerge(head, tip, CommittedListOptimizer.CollectLiveReFlyMergeHeldIds()));
        }

        [Fact]
        public void CanAutoMerge_NoScenario_AllowsAsBefore()
        {
            // Defensive: with no scenario installed (unit-test fixtures
            // without ParsekScenario.Instance set), the supersede guard
            // short-circuits and CanAutoMerge proceeds to its existing logic.
            // The constructor already calls ResetInstanceForTesting() so
            // this just verifies the short-circuit semantics.
            ParsekScenario.ResetInstanceForTesting();

            var a = MakeChainSegment("chain1", 0);
            a.RecordingId = "head_id";
            var b = MakeChainSegment("chain1", 1);
            b.RecordingId = "tip_id";

            Assert.True(RecordingOptimizer.CanAutoMerge(a, b));
        }

        #endregion

        #region CanAutoSplit

        [Fact]
        public void CanAutoSplit_NoGhostingTriggers_ReturnsTrue()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            Assert.True(RecordingOptimizer.CanAutoSplit(rec, 1));
        }

        [Fact]
        public void CanAutoSplit_HasGhostingTriggers_ReturnsFalse()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            rec.PartEvents.Add(new PartEvent { eventType = PartEventType.Decoupled, ut = 17010 });
            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 1));
        }

        [Fact]
        public void CanAutoSplit_HalfTooShort_ReturnsFalse()
        {
            // Second half only 3s
            var rec = MakeRecordingWithSections(17000, 17057, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 1));
        }

        [Fact]
        public void CanAutoSplit_FirstHalfTooShort_ReturnsFalse()
        {
            // First half only 3s. CanAutoSplit holds its OWN copy of the 5 s floor
            // (CanAutoSplitIgnoringGhostTriggers has a second, independent copy), and
            // CanAutoSplit_HalfTooShort only shrinks the SECOND half, so the
            // firstHalfDuration arm is otherwise unguarded here.
            var rec = MakeRecordingWithSections(17000, 17003, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 1));
        }

        [Fact]
        public void CanAutoSplit_SingleSection_ReturnsFalse()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 17000 });
            rec.Points.Add(new TrajectoryPoint { ut = 17060 });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17000, endUT = 17060,
                frames = new List<TrajectoryPoint>()
            });
            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 1));
        }

        [Fact]
        public void CanAutoSplit_IndexOutOfRange_ReturnsFalse()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 0)); // can't split before first
            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 2)); // out of range
        }

        [Fact]
        public void CanAutoSplit_NullRecording_ReturnsFalse()
        {
            Assert.False(RecordingOptimizer.CanAutoSplit(null, 1));
        }

        #endregion

        #region FindMergeCandidates

        [Fact]
        public void FindMergeCandidates_ThreeExoSegments_ReturnsTwoPairs()
        {
            var committed = new List<Recording>
            {
                MakeChainSegment("chain1", 0, startUT: 17000, endUT: 17060),
                MakeChainSegment("chain1", 1, startUT: 17060, endUT: 17120),
                MakeChainSegment("chain1", 2, startUT: 17120, endUT: 17180),
            };

            var candidates = RecordingOptimizer.FindMergeCandidates(committed);
            Assert.Equal(2, candidates.Count);
            Assert.Equal((0, 1), candidates[0]);
            Assert.Equal((1, 2), candidates[1]);
        }

        [Fact]
        public void FindMergeCandidates_MixedPhases_OnlyMatchingPairs()
        {
            var committed = new List<Recording>
            {
                MakeChainSegment("chain1", 0, phase: "exo", startUT: 17000, endUT: 17060),
                MakeChainSegment("chain1", 1, phase: "approach", startUT: 17060, endUT: 17120),
                MakeChainSegment("chain1", 2, phase: "approach", startUT: 17120, endUT: 17180),
            };

            var candidates = RecordingOptimizer.FindMergeCandidates(committed);
            Assert.Single(candidates);
            Assert.Equal((1, 2), candidates[0]);
        }

        [Fact]
        public void FindMergeCandidates_EmptyList_ReturnsEmpty()
        {
            Assert.Empty(RecordingOptimizer.FindMergeCandidates(new List<Recording>()));
        }

        [Fact]
        public void FindMergeCandidates_NoChain_ReturnsEmpty()
        {
            var committed = new List<Recording>
            {
                new Recording { SegmentPhase = "exo" },
                new Recording { SegmentPhase = "exo" },
            };
            Assert.Empty(RecordingOptimizer.FindMergeCandidates(committed));
        }

        #endregion

        #region FindSplitCandidates

        [Fact]
        public void FindSplitCandidates_CoarseEnvironmentChange_ReturnsSplit()
        {
            // Atmospheric → ExoBallistic is a real environment class change
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            var committed = new List<Recording> { rec };

            var candidates = RecordingOptimizer.FindSplitCandidates(committed);
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void FindSplitCandidates_ExoToExo_ReturnsEmpty()
        {
            // ExoBallistic → ExoPropulsive is the same coarse class — no split
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidates(committed));
        }

        [Fact]
        public void FindSplitCandidates_SameEnvironment_ReturnsEmpty()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoBallistic);
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidates(committed));
        }

        [Fact]
        public void FindSplitCandidates_SurfaceMobileToStationary_ReturnsEmpty()
        {
            // SurfaceMobile → SurfaceStationary is the same coarse class
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.SurfaceMobile, SegmentEnvironment.SurfaceStationary);
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidates(committed));
        }

        [Fact]
        public void FindSplitCandidates_ExoToSurface_ReturnsSplit()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.SurfaceMobile);
            var committed = new List<Recording> { rec };

            var candidates = RecordingOptimizer.FindSplitCandidates(committed);
            Assert.Single(candidates);
        }

        [Fact]
        public void FindSplitCandidates_SkipsContinuousEvaAtmosphereSurfaceBoundary()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.EvaCrewName = "Bill Kerman";
            rec.ParentRecordingId = "parent-1";
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidates(committed));
        }

        #endregion

        #region MergeInto

        [Fact]
        public void MergeInto_ConcatenatesPoints()
        {
            var a = MakeChainSegment("c1", 0, startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("c1", 1, startUT: 17030, endUT: 17060);
            RecordingOptimizer.MergeInto(a, b);
            Assert.Equal(4, a.Points.Count); // 2 + 2
            Assert.Equal(17000, a.Points[0].ut);
            Assert.Equal(17060, a.Points[3].ut);
        }

        [Fact]
        public void MergeInto_MergesPartEvents_Sorted()
        {
            var a = MakeChainSegment("c1", 0, startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("c1", 1, startUT: 17030, endUT: 17060);
            a.PartEvents.Add(new PartEvent { ut = 17020, eventType = PartEventType.LightOn });
            b.PartEvents.Add(new PartEvent { ut = 17010, eventType = PartEventType.LightOff });
            RecordingOptimizer.MergeInto(a, b);
            Assert.Equal(2, a.PartEvents.Count);
            Assert.True(a.PartEvents[0].ut <= a.PartEvents[1].ut);
        }

        [Fact]
        public void MergeInto_InheritsVesselSnapshot_WhenAbsorbedIsChainTip()
        {
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            a.VesselSnapshot = null; // mid-chain
            b.VesselSnapshot = new ConfigNode("VESSEL");
            RecordingOptimizer.MergeInto(a, b);
            Assert.NotNull(a.VesselSnapshot);
        }

        [Fact]
        public void MergeInto_KeepsNullSnapshot_WhenAbsorbedIsMidChain()
        {
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            a.VesselSnapshot = null;
            b.VesselSnapshot = null;
            RecordingOptimizer.MergeInto(a, b);
            Assert.Null(a.VesselSnapshot);
        }

        [Fact]
        public void MergeInto_InheritsTerminalState()
        {
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            b.TerminalStateValue = TerminalState.Landed;
            RecordingOptimizer.MergeInto(a, b);
            Assert.Equal(TerminalState.Landed, a.TerminalStateValue);
        }

        // Mirror direction of SplitAtSection_CarriesMergeStateToTheTerminalCarryingHalf:
        // absorbing an OPEN terminal-carrying tip into a head must not close the slot.
        [Fact]
        public void MergeInto_TakesTheMoreOpenMergeState_WhenAbsorbedCarriesTheTerminal()
        {
            EnableLogCapture();
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            a.RecordingId = "merge-head";
            b.RecordingId = "merge-open-tip";
            a.MergeState = MergeState.Immutable;
            b.MergeState = MergeState.CommittedProvisional;
            b.TerminalStateValue = TerminalState.Destroyed;

            RecordingOptimizer.MergeInto(a, b);

            Assert.Equal(TerminalState.Destroyed, a.TerminalStateValue);
            Assert.Equal(MergeState.CommittedProvisional, a.MergeState);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("MergeInto: MergeState carried with terminal=Destroyed")
                && l.Contains("target=merge-head"));
        }

        [Fact]
        public void MergeInto_KeepsOpenTarget_WhenAbsorbedTerminalIsSealed()
        {
            // One direction only: the carry never DEMOTES an open target.
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            a.MergeState = MergeState.CommittedProvisional;
            b.MergeState = MergeState.Immutable;
            b.TerminalStateValue = TerminalState.Landed;

            RecordingOptimizer.MergeInto(a, b);

            Assert.Equal(MergeState.CommittedProvisional, a.MergeState);
        }

        [Fact]
        public void MergeInto_NoTerminalOnAbsorbed_LeavesTargetMergeStateAlone()
        {
            // The open bit is terminal-keyed: a mid-chain absorb that carries no
            // terminal must not move the target's state.
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            a.MergeState = MergeState.Immutable;
            b.MergeState = MergeState.CommittedProvisional;
            b.TerminalStateValue = null;

            RecordingOptimizer.MergeInto(a, b);

            Assert.Equal(MergeState.Immutable, a.MergeState);
        }

        [Fact]
        public void MergeInto_ClearsExplicitUTRanges()
        {
            var a = MakeChainSegment("c1", 0);
            a.ExplicitStartUT = 17000;
            a.ExplicitEndUT = 17030;
            var b = MakeChainSegment("c1", 1);
            RecordingOptimizer.MergeInto(a, b);
            Assert.True(double.IsNaN(a.ExplicitStartUT));
            Assert.True(double.IsNaN(a.ExplicitEndUT));
        }

        [Fact]
        public void MergeInto_TransfersBranchAndTerminalMetadata()
        {
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            b.ChildBranchPointId = "bp_001";
            b.TerminalStateValue = TerminalState.Landed;
            b.TerminalOrbitInclination = 28.5;
            b.TerminalOrbitEccentricity = 0.01;
            b.TerminalOrbitSemiMajorAxis = 700000;
            b.TerminalOrbitLAN = 90.0;
            b.TerminalOrbitArgumentOfPeriapsis = 45.0;
            b.TerminalOrbitMeanAnomalyAtEpoch = 1.23;
            b.TerminalOrbitEpoch = 17060;
            b.TerminalOrbitBody = "Kerbin";
            b.TerminalPosition = new SurfacePosition { body = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0 };
            b.TerrainHeightAtEnd = 123.4;
            b.SurfacePos = new SurfacePosition { body = "Kerbin", latitude = 4.0, longitude = 5.0, altitude = 6.0 };

            RecordingOptimizer.MergeInto(a, b);

            Assert.Equal("bp_001", a.ChildBranchPointId);
            Assert.Equal(TerminalState.Landed, a.TerminalStateValue);
            Assert.Equal("Kerbin", a.TerminalOrbitBody);
            Assert.Equal(123.4, a.TerrainHeightAtEnd);
            Assert.True(a.TerminalPosition.HasValue);
            Assert.True(a.SurfacePos.HasValue);
        }

        [Fact]
        public void MergeInto_RefreshesEndpointDecisionFromMergedTerminalState()
        {
            var a = MakeChainSegment("c1", 0);
            var b = MakeChainSegment("c1", 1);
            var firstPoint = a.Points[0];
            firstPoint.bodyName = "Kerbin";
            a.Points[0] = firstPoint;
            var secondPoint = a.Points[1];
            secondPoint.bodyName = "Kerbin";
            a.Points[1] = secondPoint;
            a.EndpointPhase = RecordingEndpointPhase.TrajectoryPoint;
            a.EndpointBodyName = "Kerbin";
            b.TerminalStateValue = TerminalState.Landed;
            b.TerminalPosition = new SurfacePosition
            {
                body = "Mun",
                latitude = 1.0,
                longitude = 2.0,
                altitude = 3.0
            };

            RecordingOptimizer.MergeInto(a, b);

            Assert.Equal(RecordingEndpointPhase.TerminalPosition, a.EndpointPhase);
            Assert.Equal("Mun", a.EndpointBodyName);
        }

        #endregion

        #region SplitAtSection

        [Fact]
        public void SplitAtSection_PartitionsPoints()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            int originalCount = rec.Points.Count;
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.True(rec.Points.Count > 0);
            Assert.True(second.Points.Count > 0);
            Assert.Equal(originalCount, rec.Points.Count + second.Points.Count);
            Assert.True(rec.Points[rec.Points.Count - 1].ut < second.Points[0].ut);
        }

        [Fact]
        public void SplitAtSection_PartitionsSections()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Single(rec.TrackSections);
            Assert.Single(second.TrackSections);
            Assert.Equal(SegmentEnvironment.ExoBallistic, rec.TrackSections[0].environment);
            Assert.Equal(SegmentEnvironment.ExoPropulsive, second.TrackSections[0].environment);
        }

        [Fact]
        public void SplitAtSection_ClonesSnapshot()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            rec.GhostVisualSnapshot = new ConfigNode("VESSEL");
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.NotNull(rec.GhostVisualSnapshot);
            Assert.NotNull(second.GhostVisualSnapshot);
            // Should be separate instances
            Assert.NotSame(rec.GhostVisualSnapshot, second.GhostVisualSnapshot);
        }

        [Fact]
        public void SplitAtSection_TagsPhaseFromEnvironment()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.SegmentBodyName = "Kerbin";
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal("exo", rec.SegmentPhase);
            Assert.Equal("atmo", second.SegmentPhase);
            Assert.Equal("Kerbin", second.SegmentBodyName);
        }

        [Fact]
        public void SplitAtSection_SurfaceTaggedAsSurface()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.SurfaceStationary);
            rec.SegmentBodyName = "Mun";
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal("exo", rec.SegmentPhase);
            Assert.Equal("surface", second.SegmentPhase);
        }

        [Fact]
        public void SplitAtSection_BothHalvesHaveValidUTRanges()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.True(rec.StartUT < rec.EndUT);
            Assert.True(second.StartUT < second.EndUT);
            Assert.True(rec.EndUT <= second.StartUT);
            Assert.Equal(rec.StartUT, rec.ExplicitStartUT);
            Assert.Equal(rec.EndUT, rec.ExplicitEndUT);
            Assert.Equal(second.StartUT, second.ExplicitStartUT);
            Assert.Equal(second.EndUT, second.ExplicitEndUT);
        }

        [Fact]
        public void SplitAtSection_PreservesOrbitOnlyPredictedTailOnSecondHalf()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            const double startUT = 100.0;
            const double splitUT = 150.0;
            const double recordedEndUT = 180.0;
            const double terminalUT = 760.0;

            var p0 = PointAt(startUT, 12000.0);
            var p1 = PointAt(splitUT, 72000.0);
            var p2 = PointAt(recordedEndUT, 84000.0);

            var rec = new Recording
            {
                RecordingId = "split-predicted-tail",
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitEndUT = terminalUT
            };
            rec.Points.AddRange(new[] { p0, p1, p2 });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT,
                endUT = splitUT,
                sampleRateHz = 1f,
                frames = new List<TrajectoryPoint> { p0, p1 }
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = splitUT,
                endUT = recordedEndUT,
                sampleRateHz = 1f,
                frames = new List<TrajectoryPoint> { p1, p2 }
            });
            rec.OrbitSegments.Add(PredictedOrbitSegment(recordedEndUT, 400.0));
            rec.OrbitSegments.Add(PredictedOrbitSegment(400.0, terminalUT));

            Assert.True(TrajectoryTextSidecarCodec.FlatTrajectoryExtendsTrackSectionPayload(
                rec, rec.TrackSections, allowRelativeSections: true));

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Empty(rec.OrbitSegments);
            Assert.Null(rec.TerminalStateValue);
            Assert.Equal(splitUT, rec.ExplicitEndUT);

            Assert.Equal(TerminalState.Destroyed, second.TerminalStateValue);
            Assert.Equal(splitUT, second.ExplicitStartUT);
            Assert.Equal(terminalUT, second.ExplicitEndUT);
            Assert.Equal(2, second.OrbitSegments.Count);
            Assert.All(second.OrbitSegments, seg => Assert.True(seg.isPredicted));
            Assert.Equal(recordedEndUT, second.OrbitSegments[0].startUT);
            Assert.Equal(terminalUT, second.OrbitSegments[second.OrbitSegments.Count - 1].endUT);
            Assert.False(TrajectoryTextSidecarCodec.ShouldWriteSectionAuthoritativeTrajectory(second));
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("SplitAtSection: split split-predicted-tail")
                && l.Contains("flatSync=track-sections/track-sections-preserved-flat-tail:2"));
        }

        [Fact]
        public void SplitAtSection_SeedsRunningEngineStateIntoSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17005,
                partPersistentId = 100u,
                eventType = PartEventType.EngineIgnited,
                partName = "liquidEngine",
                value = 0.4f,
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 100u,
                eventType = PartEventType.EngineThrottle,
                partName = "liquidEngine",
                value = 0.75f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.EngineIgnited, seed.eventType);
            Assert.Equal((uint)100, seed.partPersistentId);
            Assert.Equal(0, seed.moduleIndex);
            Assert.Equal(0.75f, seed.value);
        }

        [Fact]
        public void SplitAtSection_EngineThrottleWithoutPriorIgnite_SeedsRunningEngine()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 100u,
                eventType = PartEventType.EngineThrottle,
                partName = "liquidEngine",
                value = 0.65f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.EngineIgnited, seed.eventType);
            Assert.Equal((uint)100, seed.partPersistentId);
            Assert.Equal(0, seed.moduleIndex);
            Assert.Equal(0.65f, seed.value);
        }

        [Fact]
        public void SplitAtSection_ActiveEngineAtZeroThrottle_SeedsZeroThrottleIntoSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17005,
                partPersistentId = 100u,
                eventType = PartEventType.EngineIgnited,
                partName = "liquidEngine",
                value = 0.4f,
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 100u,
                eventType = PartEventType.EngineThrottle,
                partName = "liquidEngine",
                value = 0f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.EngineThrottle, seed.eventType);
            Assert.Equal((uint)100, seed.partPersistentId);
            Assert.Equal(0, seed.moduleIndex);
            Assert.Equal(0f, seed.value);
        }

        [Fact]
        public void SplitAtSection_ThrottleZeroWithoutPriorIgnite_SeedsShutdownSentinelIntoSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 100u,
                eventType = PartEventType.EngineThrottle,
                partName = "liquidEngine",
                value = 0f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.EngineShutdown, seed.eventType);
            Assert.Equal((uint)100, seed.partPersistentId);
            Assert.Equal(0, seed.moduleIndex);
            Assert.Equal(0f, seed.value);
        }

        [Fact]
        public void SplitAtSection_SeedsActiveRcsStateIntoSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 200u,
                eventType = PartEventType.RCSActivated,
                partName = "RCSBlock",
                value = 0.3f,
                moduleIndex = 1
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 200u,
                eventType = PartEventType.RCSThrottle,
                partName = "RCSBlock",
                value = 0.6f,
                moduleIndex = 1
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.RCSActivated, seed.eventType);
            Assert.Equal((uint)200, seed.partPersistentId);
            Assert.Equal(1, seed.moduleIndex);
            Assert.Equal(0.6f, seed.value);
        }

        [Fact]
        public void SplitAtSection_DeployableExtendedBeforeSplit_SeedsDeployableIntoSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableExtended,
                partName = "telescopicLadderBay",
                moduleIndex = 2
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.DeployableExtended, seed.eventType);
            Assert.Equal((uint)300, seed.partPersistentId);
            Assert.Equal(2, seed.moduleIndex);
        }

        /// <summary>
        /// Was <c>..._ReliesOnSpawnBaseline</c> and pinned an EMPTY tail. That premise died
        /// with M1: a tail no longer spawns at the all-stowed prefab pose but at whatever
        /// its snapshot says — and a split TIP's snapshot is a COPY of the parent's
        /// launch-time one, so "retracted" has to be STATED rather than assumed.
        /// </summary>
        [Fact]
        public void SplitAtSection_DeployableRetractedBeforeSplit_SeedsTheRetract()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17005,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableExtended,
                partName = "telescopicLadderBay",
                moduleIndex = 2
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableRetracted,
                partName = "telescopicLadderBay",
                moduleIndex = 2
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(PartEventType.DeployableRetracted, seed.eventType);
            Assert.Equal(17030, seed.ut);
            Assert.Equal((uint)300, seed.partPersistentId);
            Assert.Equal(2, seed.moduleIndex);
        }

        /// <summary>
        /// Deployables are kept per module (each has its own clip on the ghost), so the tail gets
        /// one seed for each. They stand in the order their events did, not in module order: a
        /// ghost with one pose shows the last one.
        /// </summary>
        [Fact]
        public void SplitAtSection_DeployablesOfTwoModules_SeedBoth_InEventOrder()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17005,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableExtended,
                partName = "multiDeployable",
                moduleIndex = 1
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableRetracted,
                partName = "multiDeployable",
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1), (PartEventType.DeployableRetracted, 0) },
                second.PartEvents.ConvertAll(e => (e.eventType, e.moduleIndex)));
        }

        // The tail of an earlier split opens with both seeds at one UT.
        [Fact]
        public void SplitAtSection_DeployableSeedsOfAnEarlierSplit_KeepTheirOrder()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17000, partPersistentId = 300u, eventType = PartEventType.DeployableExtended,
                partName = "multiDeployable", moduleIndex = 1
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17000, partPersistentId = 300u, eventType = PartEventType.DeployableRetracted,
                partName = "multiDeployable", moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(new[] { (PartEventType.DeployableExtended, 1), (PartEventType.DeployableRetracted, 0) },
                second.PartEvents.ConvertAll(e => (e.eventType, e.moduleIndex)));
        }

        [Fact]
        public void SplitAtSection_ReversibleVisualStatesBeforeSplit_SeedsActiveStatesIntoSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17004,
                partPersistentId = 401u,
                eventType = PartEventType.LightOn,
                partName = "spotLight"
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17005,
                partPersistentId = 401u,
                eventType = PartEventType.LightBlinkEnabled,
                partName = "spotLight",
                value = 2.5f
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17006,
                partPersistentId = 401u,
                eventType = PartEventType.LightBlinkRate,
                partName = "spotLight",
                value = 4f
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17007,
                partPersistentId = 402u,
                eventType = PartEventType.GearDeployed,
                partName = "landingLeg"
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17008,
                partPersistentId = 403u,
                eventType = PartEventType.CargoBayOpened,
                partName = "serviceBay"
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17009,
                partPersistentId = 404u,
                eventType = PartEventType.ThermalAnimationMedium,
                partName = "heatShield",
                moduleIndex = 1
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 405u,
                eventType = PartEventType.ParachuteSemiDeployed,
                partName = "parachuteSingle"
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(6, second.PartEvents.Count);
            Assert.Contains(second.PartEvents, e =>
                e.eventType == PartEventType.LightOn && e.partPersistentId == 401u);
            var blinkSeed = second.PartEvents.Single(e =>
                e.eventType == PartEventType.LightBlinkEnabled && e.partPersistentId == 401u);
            Assert.Equal(4f, blinkSeed.value);
            Assert.Contains(second.PartEvents, e =>
                e.eventType == PartEventType.GearDeployed && e.partPersistentId == 402u);
            Assert.Contains(second.PartEvents, e =>
                e.eventType == PartEventType.CargoBayOpened && e.partPersistentId == 403u);
            Assert.Contains(second.PartEvents, e =>
                e.eventType == PartEventType.ThermalAnimationMedium &&
                e.partPersistentId == 404u && e.moduleIndex == 1);
            Assert.Contains(second.PartEvents, e =>
                e.eventType == PartEventType.ParachuteSemiDeployed && e.partPersistentId == 405u);
            Assert.All(second.PartEvents, e => Assert.Equal(17030, e.ut));
        }

        [Fact]
        public void SplitAtSection_BoundaryDeployableExtendedSuppressesDuplicateSeed()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableRetracted,
                partName = "telescopicLadderBay",
                moduleIndex = 2
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17030,
                partPersistentId = 300u,
                eventType = PartEventType.DeployableExtended,
                partName = "telescopicLadderBay",
                moduleIndex = 2
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var evt = Assert.Single(second.PartEvents);
            Assert.Equal(PartEventType.DeployableExtended, evt.eventType);
            Assert.Equal(17030, evt.ut);
            Assert.Equal((uint)300, evt.partPersistentId);
            Assert.Equal(2, evt.moduleIndex);
        }

        /// <summary>
        /// Was <c>..._ClearsDeploySeedWithoutForwardingCut</c> and pinned an EMPTY tail. The
        /// cut is now forwarded: post-M1 a tail's canopy pose comes from its snapshot, and
        /// the "cut" state is exactly the one a stale DEPLOYED baseline would contradict.
        /// (ParachuteDESTROYED is still not seeded here — <c>ForwardPermanentStateEvents</c>
        /// owns that one; see <c>RecordingOptimizerSplitAtUTTests</c>.)
        /// </summary>
        [Fact]
        public void SplitAtSection_ParachuteCutBeforeSplit_ForwardsTheCut()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 405u,
                eventType = PartEventType.ParachuteDeployed,
                partName = "parachuteSingle"
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 405u,
                eventType = PartEventType.ParachuteCut,
                partName = "parachuteSingle"
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(PartEventType.ParachuteCut, seed.eventType);
            Assert.Equal(17030, seed.ut);
            Assert.Equal((uint)405, seed.partPersistentId);
        }

        [Fact]
        public void SplitAtSection_HeatColdOnSamePartDifferentModule_ClearsPidLevelHeatSeed()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 404u,
                eventType = PartEventType.ThermalAnimationHot,
                partName = "multiHeatPart",
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17020,
                partPersistentId = 404u,
                eventType = PartEventType.ThermalAnimationCold,
                partName = "multiHeatPart",
                moduleIndex = 1
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Empty(second.PartEvents);
        }

        [Fact]
        public void SplitAtSection_InsertsPermanentSeedsBeforeTransientSeeds()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17005,
                partPersistentId = 90u,
                eventType = PartEventType.ShroudJettisoned,
                partName = "fairingBase",
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 100u,
                eventType = PartEventType.EngineIgnited,
                partName = "liquidEngine",
                value = 0.5f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(2, second.PartEvents.Count);
            Assert.Equal(PartEventType.ShroudJettisoned, second.PartEvents[0].eventType);
            Assert.Equal(PartEventType.EngineIgnited, second.PartEvents[1].eventType);
            Assert.All(second.PartEvents, e => Assert.Equal(17030, e.ut));
        }

        [Fact]
        public void SplitAtSection_BoundaryTransientEventSuppressesDuplicateSeed()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 100u,
                eventType = PartEventType.EngineIgnited,
                partName = "liquidEngine",
                value = 0.4f,
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17030,
                partPersistentId = 100u,
                eventType = PartEventType.EngineThrottle,
                partName = "liquidEngine",
                value = 0.8f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Single(second.PartEvents);
            Assert.Equal(PartEventType.EngineThrottle, second.PartEvents[0].eventType);
            Assert.Equal(0.8f, second.PartEvents[0].value);
        }

        [Fact]
        public void SplitAtSection_BoundaryZeroThrottleSuppressesDuplicateIdleSeed()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17010,
                partPersistentId = 100u,
                eventType = PartEventType.EngineIgnited,
                partName = "liquidEngine",
                value = 0.4f,
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 17030,
                partPersistentId = 100u,
                eventType = PartEventType.EngineThrottle,
                partName = "liquidEngine",
                value = 0f,
                moduleIndex = 0
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            var seed = Assert.Single(second.PartEvents);
            Assert.Equal(17030, seed.ut);
            Assert.Equal(PartEventType.EngineThrottle, seed.eventType);
            Assert.Equal((uint)100, seed.partPersistentId);
            Assert.Equal(0, seed.moduleIndex);
            Assert.Equal(0f, seed.value);
        }

        [Fact]
        public void SplitAtSection_WithConcreteTrackFrames_RebuildsFlatTrajectoryPerHalf()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 10, latitude = 10, longitude = 10, altitude = 10, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 20, latitude = 20, longitude = 20, altitude = 20, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 30, latitude = 30, longitude = 30, altitude = 30, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 40, latitude = 40, longitude = 40, altitude = 40, bodyName = "Kerbin" });

            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 10,
                endUT = 20,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 10, latitude = 1, longitude = 1, altitude = 100, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero },
                    new TrajectoryPoint { ut = 20, latitude = 2, longitude = 2, altitude = 200, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero }
                }
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 30,
                endUT = 40,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 30, latitude = 3, longitude = 3, altitude = 300, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero },
                    new TrajectoryPoint { ut = 40, latitude = 4, longitude = 4, altitude = 400, bodyName = "Kerbin", rotation = Quaternion.identity, velocity = Vector3.zero }
                }
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(new[] { 10.0, 20.0 }, rec.Points.Select(p => p.ut).ToArray());
            Assert.Equal(new[] { 30.0, 40.0 }, second.Points.Select(p => p.ut).ToArray());
            Assert.Equal(100, rec.Points[0].altitude);
            Assert.Equal(400, second.Points[1].altitude);
        }

        #endregion

        #region ReindexChain

        [Fact]
        public void ReindexChain_AfterMerge_IndicesSequential()
        {
            var committed = new List<Recording>
            {
                MakeChainSegment("c1", 0, startUT: 17000, endUT: 17030),
                // index 1 was merged into 0, so index 2 is now at position 1
                MakeChainSegment("c1", 2, startUT: 17060, endUT: 17090),
            };
            RecordingOptimizer.ReindexChain(committed, "c1");
            Assert.Equal(0, committed[0].ChainIndex);
            Assert.Equal(1, committed[1].ChainIndex);
        }

        [Fact]
        public void ReindexChain_PreservesChainBranch()
        {
            var committed = new List<Recording>
            {
                MakeChainSegment("c1", 0, startUT: 17000, endUT: 17030),
                MakeChainSegment("c1", 5, startUT: 17060, endUT: 17090), // gap
            };
            // Add a branch-1 recording — should not be re-indexed
            var branch = MakeChainSegment("c1", 0, startUT: 17030, endUT: 17060);
            branch.ChainBranch = 1;
            committed.Add(branch);

            RecordingOptimizer.ReindexChain(committed, "c1");
            Assert.Equal(0, committed[0].ChainIndex);
            Assert.Equal(1, committed[1].ChainIndex);
            Assert.Equal(0, committed[2].ChainIndex); // branch-1 untouched
        }

        #endregion

        #region RunOptimizationPass integration

        [Fact]
        public void RunOptimizationPass_MergesThreeExoSegments()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            // Commit 3 consecutive exo segments in the same chain
            var a = MakeChainSegment("chain1", 0, startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, startUT: 17030, endUT: 17060);
            var c = MakeChainSegment("chain1", 2, startUT: 17060, endUT: 17090);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(a);
            RecordingStore.AddRecordingWithTreeForTesting(b);
            RecordingStore.AddRecordingWithTreeForTesting(c);

            CommittedListOptimizer.RunOptimizationPass();

            // Should be merged into 1 recording
            Assert.Single(recordings);
            Assert.Equal(0, recordings[0].ChainIndex);
            Assert.Equal(6, recordings[0].Points.Count); // 2+2+2
            Assert.Equal(17000, recordings[0].StartUT);
            Assert.Equal(17090, recordings[0].EndUT);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_MergeUpdatesTreeMembershipAndBranchParentLinks()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var first = MakeChainSegment("merge_tree", 0);
            first.RecordingId = "seg0";
            first.TreeId = "tree_merge";

            var second = MakeChainSegment("merge_tree", 1);
            second.RecordingId = "seg1";
            second.TreeId = "tree_merge";
            second.ChildBranchPointId = "bp_merge";
            second.TerminalStateValue = TerminalState.Landed;
            second.TerminalPosition = new SurfacePosition
            {
                body = "Kerbin",
                latitude = 1,
                longitude = 2,
                altitude = 3
            };

            var bp = new BranchPoint
            {
                Id = "bp_merge",
                ParentRecordingIds = new List<string> { "seg1" }
            };

            var tree = new RecordingTree
            {
                Id = "tree_merge",
                RootRecordingId = "seg0",
                ActiveRecordingId = "seg1",
                BranchPoints = new List<BranchPoint> { bp },
                Recordings = new Dictionary<string, Recording>
                {
                    { "seg0", first },
                    { "seg1", second }
                }
            };

            RecordingStore.CommittedTrees.Add(tree);
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(second);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Single(RecordingStore.CommittedRecordings);
            Assert.Single(tree.Recordings);
            Assert.Contains("seg0", tree.Recordings.Keys);
            Assert.DoesNotContain("seg1", tree.Recordings.Keys);
            Assert.Equal("seg0", tree.ActiveRecordingId);
            Assert.Equal("bp_merge", first.ChildBranchPointId);
            Assert.Contains("seg0", bp.ParentRecordingIds);
            Assert.DoesNotContain("seg1", bp.ParentRecordingIds);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SkipsUserModifiedSegments()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var a = MakeChainSegment("chain1", 0, startUT: 17000, endUT: 17030);
            var b = MakeChainSegment("chain1", 1, startUT: 17030, endUT: 17060);
            b.LoopPlayback = true; // user enabled loop — blocks merge
            var c = MakeChainSegment("chain1", 2, startUT: 17060, endUT: 17090);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(a);
            RecordingStore.AddRecordingWithTreeForTesting(b);
            RecordingStore.AddRecordingWithTreeForTesting(c);

            CommittedListOptimizer.RunOptimizationPass();

            // No merges should occur (b blocks both pairs)
            Assert.Equal(3, recordings.Count);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_ContinuousEvaAtmosphereSurfaceRemainsSingleRecording()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "eva_continuous";
            rec.VesselName = "Bill Kerman";
            rec.VesselPersistentId = 1001;
            rec.EvaCrewName = "Bill Kerman";
            rec.ParentRecordingId = "parent-1";

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Single(recordings);
            Assert.Equal("eva_continuous", recordings[0].RecordingId);
            Assert.True(string.IsNullOrEmpty(recordings[0].ChainId));

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_EvaBoundarySurfaceBridgeWithLaterSurfaceGapRemainsSingleRecording()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = new Recording
            {
                RecordingId = "eva_surface_bridge",
                VesselName = "Jeb Kerman",
                VesselPersistentId = 1002,
                EvaCrewName = "Jeb Kerman",
                ParentRecordingId = "parent-1",
                StartBodyName = "Kerbin"
            };

            var atmoFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 17000, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17010, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17019.5, bodyName = "Kerbin" },
            };
            var bridgeFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" },
            };
            var laterSurfaceFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 17080, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17100, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17120, bodyName = "Kerbin" },
            };

            rec.Points.AddRange(atmoFrames);
            rec.Points.AddRange(bridgeFrames);
            rec.Points.AddRange(laterSurfaceFrames);
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17000,
                endUT = 17020,
                frames = new List<TrajectoryPoint>(atmoFrames)
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17020,
                endUT = 17020,
                frames = new List<TrajectoryPoint>(bridgeFrames)
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17080,
                endUT = 17120,
                frames = new List<TrajectoryPoint>(laterSurfaceFrames)
            });

            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(new List<Recording> { rec }));

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Single(recordings);
            Assert.Equal("eva_surface_bridge", recordings[0].RecordingId);
            Assert.True(recordings[0].TrackSections.Count >= 2);
            Assert.Equal(SegmentEnvironment.Atmospheric, recordings[0].TrackSections[0].environment);
            Assert.Equal(SegmentEnvironment.SurfaceStationary, recordings[0].TrackSections[1].environment);
            Assert.Equal(17020, recordings[0].TrackSections[1].startUT);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_HealsSplitEvaAtmosphereSurfacePairWithoutNonMonotonicPoints()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var first = MakeChainSegment("eva_chain", 0, phase: "atmo", body: "Kerbin", startUT: 17000, endUT: 17020);
            first.RecordingId = "eva_first";
            first.VesselName = "Bill Kerman";
            first.VesselPersistentId = 1001;
            first.EvaCrewName = "Bill Kerman";
            first.ParentRecordingId = "parent-1";
            first.StartBodyName = "Kerbin";
            first.Points.Clear();
            first.TrackSections.Clear();
            var firstFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 17000, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17010, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" },
            };
            first.Points.AddRange(firstFrames);
            first.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17000,
                endUT = 17020,
                frames = new List<TrajectoryPoint>(firstFrames)
            });

            var second = MakeChainSegment("eva_chain", 1, phase: "surface", body: "Kerbin", startUT: 17019.5, endUT: 17040);
            second.RecordingId = "eva_second";
            second.VesselName = "Bill Kerman";
            second.VesselPersistentId = 1001;
            second.EvaCrewName = "Bill Kerman";
            second.ParentRecordingId = "parent-1";
            second.StartBodyName = "Kerbin";
            second.Points.Clear();
            second.TrackSections.Clear();
            var secondFrames = new List<TrajectoryPoint>
            {
                new TrajectoryPoint { ut = 17019.5, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17021, bodyName = "Kerbin" },
                new TrajectoryPoint { ut = 17040, bodyName = "Kerbin" },
            };
            second.Points.AddRange(secondFrames);
            second.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17019.5,
                endUT = 17040,
                frames = new List<TrajectoryPoint>(secondFrames)
            });

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(first);
            RecordingStore.AddRecordingWithTreeForTesting(second);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Single(recordings);
            Assert.Equal(0, recordings[0].ChainIndex);
            Assert.Equal("Bill Kerman", recordings[0].EvaCrewName);
            Assert.Equal(new[] { 17000.0, 17010.0, 17020.0, 17021.0, 17040.0 },
                recordings[0].Points.Select(p => p.ut).ToArray());
            for (int i = 1; i < recordings[0].Points.Count; i++)
                Assert.True(recordings[0].Points[i - 1].ut <= recordings[0].Points[i].ut);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_MergesDifferentChainsSeparately()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var a1 = MakeChainSegment("chain1", 0, startUT: 17000, endUT: 17030);
            var a2 = MakeChainSegment("chain1", 1, startUT: 17030, endUT: 17060);
            var b1 = MakeChainSegment("chain2", 0, phase: "approach", startUT: 17000, endUT: 17020);
            var b2 = MakeChainSegment("chain2", 1, phase: "approach", startUT: 17020, endUT: 17040);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(a1);
            RecordingStore.AddRecordingWithTreeForTesting(a2);
            RecordingStore.AddRecordingWithTreeForTesting(b1);
            RecordingStore.AddRecordingWithTreeForTesting(b2);

            CommittedListOptimizer.RunOptimizationPass();

            // Both chains should be merged independently → 2 recordings
            Assert.Equal(2, recordings.Count);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_LiveContinuation_KeepsBoringTail_PlainPassTrimsIt()
        {
            // INFLIGHT-COMMIT-TRIMS-LIVE-TAIL: an in-flight commit after which the player keeps
            // flying passes the active recording id; its quiet tail stays so the restore resumes
            // it in place. The plain pass (the next commit, a cold load) trims it as before.
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.SurfaceMobile, SegmentEnvironment.SurfaceStationary);
                rec.RecordingId = "live_rover";
                rec.VesselName = "Rover";
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass("live_rover");
                Assert.Equal(17630, Assert.Single(RecordingStore.CommittedRecordings).EndUT);

                CommittedListOptimizer.RunOptimizationPass();
                double trimmedEnd = Assert.Single(RecordingStore.CommittedRecordings).EndUT;
                Assert.True(trimmedEnd < 17630 && trimmedEnd >= 17030,
                    $"plain pass should trim the tail, endUT={trimmedEnd}");
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void RunOptimizationPass_UnsplitDrillRecording_KeepsResourceChangingTail_OnEveryPass()
        {
            // A recording that stays on the surface (rover drive, then parked with the drill
            // running) is not split, so its harvest windows survive into the trim of this pass
            // and of every later pass (load, next commit).
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.SurfaceMobile, SegmentEnvironment.SurfaceStationary);
                rec.RecordingId = "drill_unsplit";
                rec.VesselName = "Drill";
                rec.RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    MakeHarvestWindow(17035, 17630, oreStart: 0.0, oreEnd: 300.0),
                };
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass();
                CommittedListOptimizer.RunOptimizationPass();

                var leaf = Assert.Single(RecordingStore.CommittedRecordings);
                Assert.Equal(17630, leaf.EndUT);
                Assert.NotNull(leaf.RouteHarvestWindows);
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void RunOptimizationPass_FlownThenLandedDrillRecording_KeepsConverterTail_OnEveryPass()
        {
            // TAIL-TRIM-KEEPS-COMMIT-SNAPSHOT, owner ruling 2026-10-07. Fly, land, drill: the
            // split at the Atmospheric -> Surface boundary runs before the trim in the same pass.
            // The drill's window opened after the cut, so it goes whole to the surface half
            // (logistics D13 as revised by plan-route-loop-start-choice step A) and the head keeps
            // none; the drill's ConverterActivated part event lands on the surface half too, so
            // the tail is kept - on this pass and on every later one (load, next commit). The
            // window on the leaf also keeps the halves apart (CanAutoMerge refuses windows).
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                // 10 s point spacing in the tail, so a trim to just after the converter event
                // keeps two points and would go ahead (a sparser tail is refused as
                // keep-count-too-low and would pass this cell for the wrong reason).
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                    boringPointCount: 60);
                rec.RecordingId = "drill_split";
                rec.VesselName = "Drill";
                rec.RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    MakeHarvestWindow(17035, 17630, oreStart: 0.0, oreEnd: 300.0),
                };
                rec.PartEvents.Add(MakeConverterEvent(17035, 4242, PartEventType.ConverterActivated));
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass();

                Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
                var head = RecordingStore.CommittedRecordings[0];
                var leaf = RecordingStore.CommittedRecordings[1];
                Assert.Null(head.RouteHarvestWindows);
                RouteHarvestWindow kept = Assert.Single(leaf.RouteHarvestWindows);
                Assert.Equal(17035, kept.StartUT);
                Assert.Equal(17630, kept.EndUT);
                Assert.Equal(17630, leaf.EndUT);

                CommittedListOptimizer.RunOptimizationPass();
                Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
                Assert.Single(RecordingStore.CommittedRecordings[1].RouteHarvestWindows);
                Assert.Equal(17630, RecordingStore.CommittedRecordings[1].EndUT);
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void RunOptimizationPass_ConverterSwitchedOnBeforeLanding_SeededAcrossSplit_KeepsTail()
        {
            // The converter came on during the flight (a fuel cell, or a drill armed before
            // touchdown): its event stays on the flown half, and the split re-seeds the running
            // converter at the start of the surface half (RecordingOptimizer.SeedEvents.cs), so
            // the surface leaf still knows the converter runs through its end.
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                // Dense tail for the same reason as the cell above.
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                    boringPointCount: 60);
                rec.RecordingId = "drill_seeded";
                rec.VesselName = "Drill";
                rec.PartEvents.Add(MakeConverterEvent(17010, 4242, PartEventType.ConverterActivated));
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass();
                CommittedListOptimizer.RunOptimizationPass();

                Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
                var leaf = RecordingStore.CommittedRecordings[1];
                Assert.Contains(leaf.PartEvents, e => e.eventType == PartEventType.ConverterActivated
                    && e.partPersistentId == 4242 && e.ut == 17030);
                Assert.Equal(17630, leaf.EndUT);
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void RunOptimizationPass_FlownThenLandedRecording_NoConverter_TrimsAsBefore()
        {
            // Control for the two cells above: the same flight with no converter event (and no
            // harvest window) has nothing that witnesses a resource change, so the surface leaf
            // is all-boring and trims to its second point plus the buffer, exactly as before.
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
                rec.RecordingId = "lander_no_converter";
                rec.VesselName = "Lander";
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass();

                Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
                Assert.Equal(17060, RecordingStore.CommittedRecordings[1].EndUT);
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void RunOptimizationPass_WindowStraddlingTheLandingCut_StaysOnHead_LeafKeepsTailThroughConverterStop()
        {
            // Step A of plan-route-loop-start-choice: a window that opened before the cut stays
            // whole on the head, so the surface leaf cannot read it; the leaf still keeps its
            // tail through the converter stop event the split left on it, so no trim cuts the
            // window's measured change off the leaf. The head keeps the window whole although
            // it ends past the head's end.
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                    boringPointCount: 60);
                rec.RecordingId = "drill_straddle";
                rec.VesselName = "Drill";
                rec.RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    MakeHarvestWindow(17010, 17400, oreStart: 0.0, oreEnd: 300.0),
                };
                rec.PartEvents.Add(MakeConverterEvent(17010, 4242, PartEventType.ConverterActivated));
                rec.PartEvents.Add(MakeConverterEvent(17400, 4242, PartEventType.ConverterDeactivated));
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass();
                CommittedListOptimizer.RunOptimizationPass();

                Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
                var head = RecordingStore.CommittedRecordings[0];
                var leaf = RecordingStore.CommittedRecordings[1];
                RouteHarvestWindow kept = Assert.Single(head.RouteHarvestWindows);
                Assert.Equal(17010, kept.StartUT);
                Assert.Equal(17400, kept.EndUT);
                Assert.Null(leaf.RouteHarvestWindows);
                Assert.True(leaf.EndUT >= 17400, $"leaf trimmed before the converter stop, endUT={leaf.EndUT}");
                Assert.True(leaf.EndUT < 17630, $"leaf tail after the stop should trim, endUT={leaf.EndUT}");
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        [Fact]
        public void RunOptimizationPass_WindowOnLeafWithNoConverterEvents_KeepsTailThroughWindowEnd()
        {
            // Step A: a window that opened after the cut now reaches the surface leaf, so the
            // leaf's trim keeps its tail through the window's measured change even with no
            // converter part event (before step A the split dropped the window and this leaf
            // trimmed to 17060 like the no-converter control above).
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                    SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                    boringPointCount: 60);
                rec.RecordingId = "drill_window_only";
                rec.VesselName = "Drill";
                rec.RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    MakeHarvestWindow(17100, 17300, oreStart: 0.0, oreEnd: 80.0),
                };
                RecordingStore.AddRecordingWithTreeForTesting(rec);

                CommittedListOptimizer.RunOptimizationPass();

                Assert.Equal(2, RecordingStore.CommittedRecordings.Count);
                var leaf = RecordingStore.CommittedRecordings[1];
                Assert.Single(leaf.RouteHarvestWindows);
                Assert.True(leaf.EndUT >= 17300, $"leaf trimmed into its window, endUT={leaf.EndUT}");
                Assert.True(leaf.EndUT < 17630, $"leaf tail after the window should trim, endUT={leaf.EndUT}");
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        #endregion

        #region CanAutoSplitIgnoringGhostTriggers

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_AllowsEngineEvents()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.PartEvents.Add(new PartEvent { eventType = PartEventType.EngineIgnited, ut = 17010 });

            Assert.False(RecordingOptimizer.CanAutoSplit(rec, 1));
            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(rec, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_TreeIdIsNotAGate_SameVerdictAsCanAutoSplit()
        {
            // Renamed from ..._AllowsTreeRecordings, which overclaimed: neither
            // CanAutoSplitIgnoringGhostTriggers nor anything it calls reads
            // Recording.TreeId, so "allows tree recordings" was not a property
            // this fixture could witness. What the cell CAN pin is the
            // contrast: the tree recording and the identical non-tree
            // recording must both be splittable, and with no trigger events on
            // the fixture the base CanAutoSplit must agree with the
            // ignoring-triggers overload. A newly added tree skip reds the
            // first assertion and leaves the control green.
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.TreeId = "tree-001";

            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(rec, 1));
            Assert.True(RecordingOptimizer.CanAutoSplit(rec, 1));

            var noTree = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            Assert.Null(noTree.TreeId);
            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(noTree, 1));
            Assert.True(RecordingOptimizer.CanAutoSplit(noTree, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_StillChecksMinDuration()
        {
            var rec = MakeRecordingWithSections(17000, 17057, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            Assert.False(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(rec, 1));
        }

        // ------------------------------------------------------------------
        // THE 5.0 s BOTH-HALVES FLOOR AT THE MAGNITUDES ONE LANE ACTUALLY
        // STRADDLED. The cell above proves the floor exists at a 3 s tail; these
        // pin it at the numbers that made a harness lane nondeterministic, so the
        // rule stays a deliberate contract rather than an implementation detail
        // some later refactor can round off.
        //
        // THE SHAPE, from `L6-career-same-name-recover`: the flight lands, sits,
        // and is RECOVERED - which ENDS the recording. The optimizer's split
        // candidate is the touchdown `SurfaceStationary` section, so the second
        // half is exactly `recoverUT - touchdownSectionUT`, and three flights of
        // one mission on one fixture (the last two on one DLL) measured it at
        // 5.34 s, 4.82 s and 5.88 s - margins of +0.34, -0.18 and +0.88. The same
        // inputs therefore produced 2 recordings, then 1, then 2. THAT IS THE
        // RULE WORKING: a 4.8 s, 2-point landed tail is not worth its own
        // recording, and the hop guard behind the floor (a rover that touches
        // down and lifts again must not be shredded into fragments) is the
        // deliberate behaviour. What was uncontrolled was the INPUT, which is now
        // a mission param (`preRecoverDwellSeconds`).
        //
        // WHY THESE CELLS AND NOT A FLIGHT: a hold can only make the tail LONGER,
        // so a scenario can reach the SPLIT side of this floor deterministically
        // and can never reach the NO-SPLIT side. This is where the no-split side
        // is proven.
        // ------------------------------------------------------------------

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_L6LandedTailUnderTheFloor_DoesNotSplit()
        {
            // Run `2026-09-02_1402`: touchdown 748.98, recovery 753.8 -> 4.82 s.
            // Its own log said so: `Split summary: ... splittableButRejected=2`.
            var rec = MakeRecordingWithSections(400.0, 748.98, 753.8,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.False(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(rec, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_L6LandedTailOverTheFloor_Splits()
        {
            // Runs `_1328` (749.16 -> 754.5 = 5.34 s) and `_1411` (747.82 ->
            // 753.7 = 5.88 s), both of which logged `SplitAtSection: split ...
            // (second: 2 pts/1 sections)` and committed 2 recordings.
            var runA = MakeRecordingWithSections(400.0, 749.16, 754.5,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(runA, 1));

            var runB = MakeRecordingWithSections(400.0, 747.82, 753.7,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(runB, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_FloorIsInclusiveAtExactlyFiveSeconds()
        {
            // The predicate refuses on `< 5.0`, so 5.0 itself SPLITS. Pinned
            // because the lane's whole margin arithmetic is written against this
            // side of the comparison, and a `<=` would silently move it.
            var exactly = MakeRecordingWithSections(700.0, 1000.0, 1005.0,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(exactly, 1));

            var justUnder = MakeRecordingWithSections(700.0, 1000.0, 1004.999,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.False(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(justUnder, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_L6LongDwellVariantTail_Splits()
        {
            // What `L6-career-same-name-recover` now buys with
            // `preRecoverDwellSeconds = 12`. The dwell is anchored on the LANDING
            // frame and the `SurfaceStationary` section opens ~3-4 s later (stock
            // needs <0.1 m/s for 3 s), so the tail this lane authors is
            // `12 - ~3.4 = ~8.6 s` - a +3.6 s margin over the floor against the
            // natural dwell's worst measured -0.18. Sized at the PESSIMISTIC end
            // of that offset here (a 4.5 s section-start lag, tail 7.5 s), which
            // is the value the spec header's arithmetic has to survive.
            var pessimistic = MakeRecordingWithSections(400.0, 749.0, 756.5,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.True(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(pessimistic, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_TheFloorGuardsBOTHHalves()
        {
            // The mirror direction, checked rather than assumed: the L6 arithmetic
            // is all about the SECOND half because the first is a whole flight, so
            // a reader could conclude the floor only looks one way. It does not.
            var shortFirstHalf = MakeRecordingWithSections(745.0, 749.0, 800.0,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            Assert.False(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(shortFirstHalf, 1));
        }

        [Fact]
        public void CanAutoSplitIgnoringGhostTriggers_StillChecksSectionCount()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 17000 });
            rec.Points.Add(new TrajectoryPoint { ut = 17060 });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17000, endUT = 17060,
                frames = new List<TrajectoryPoint>()
            });
            Assert.False(RecordingOptimizer.CanAutoSplitIgnoringGhostTriggers(rec, 1));
        }

        #endregion

        #region FindSplitCandidatesForOptimizer

        [Fact]
        public void FindSplitCandidatesForOptimizer_FindsCandidatesWithGhostingEvents()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.PartEvents.Add(new PartEvent { eventType = PartEventType.EngineIgnited, ut = 17010 });
            rec.PartEvents.Add(new PartEvent { eventType = PartEventType.RCSActivated, ut = 17015 });
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidates(committed));
            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(committed);
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void FindSplitCandidatesForOptimizer_NotCommittedRecording_KeptWhole()
        {
            // A live Re-Fly provisional: the marker and the supersede commit name it by id and
            // read its terminal, so a split would hand the terminal to an unnamed second half.
            EnableLogCapture();
            var live = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            live.MergeState = MergeState.NotCommitted;
            var committedRow = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            committedRow.MergeState = MergeState.CommittedProvisional;

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(
                new List<Recording> { live, committedRow });

            Assert.Equal((1, 1), Assert.Single(candidates));
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("kept 1 NotCommitted recording(s) whole"));
        }

        [Fact]
        public void FindSplitCandidatesForOptimizer_ExoToAtmoBoundary_TreeIdIsNotAGate()
        {
            // Renamed from ..._FindsTreeRecordings: RecordingOptimizer reads
            // Recording.TreeId nowhere, so the old name named a property the
            // fixture could not witness. The boundary it DOES cover is
            // ExoBallistic -> Atmospheric, and the pinned contract is that the
            // tree recording and the identical non-tree recording produce the
            // SAME single (0,1) candidate. A tree skip added to the scan reds
            // the tree arm and leaves the control green.
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.TreeId = "tree-001";
            var committed = new List<Recording> { rec };

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(committed);
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);

            var noTree = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            Assert.Null(noTree.TreeId);
            var controlCandidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(
                new List<Recording> { noTree });
            Assert.Single(controlCandidates);
            Assert.Equal((0, 1), controlCandidates[0]);
        }

        [Fact]
        public void FindSplitCandidatesForOptimizer_SkipsExoToExo()
        {
            // ExoPropulsive → ExoBallistic in same coarse class — no split even for optimizer
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoPropulsive, SegmentEnvironment.ExoBallistic);
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(committed));
        }

        [Fact]
        public void FindSplitCandidatesForOptimizer_SkipsContinuousEvaAtmosphereSurfaceBoundary()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.EvaCrewName = "Bill Kerman";
            rec.ParentRecordingId = "parent-1";
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(committed));
        }

        [Fact]
        public void FindSplitCandidatesForOptimizer_NonEvaAtmosphereSurfaceStillSplits()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            var committed = new List<Recording> { rec };

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(committed);
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void FindSplitCandidatesForOptimizer_SkipsContinuousEvaSurfaceAtmoSurface()
        {
            var rec = MakeRecordingWith3Sections(
                17000, 17020, 17040, 17060,
                SegmentEnvironment.SurfaceMobile, SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                body1: "Kerbin", body2: "Kerbin", body3: "Kerbin");
            rec.EvaCrewName = "Bill Kerman";
            rec.ParentRecordingId = "parent-1";
            var committed = new List<Recording> { rec };

            Assert.Empty(RecordingOptimizer.FindSplitCandidatesForOptimizer(committed));
        }

        #endregion

        #region SplitEnvironmentClass

        [Fact]
        public void SplitEnvironmentClass_ExoTypesAreSameClass()
        {
            Assert.Equal(
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.ExoPropulsive),
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.ExoBallistic));
        }

        [Fact]
        public void SplitEnvironmentClass_SurfaceTypesAreSameClass()
        {
            Assert.Equal(
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.SurfaceMobile),
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.SurfaceStationary));
        }

        [Fact]
        public void SplitEnvironmentClass_AtmoAndExoAreDifferent()
        {
            Assert.NotEqual(
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.Atmospheric),
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.ExoBallistic));
        }

        [Fact]
        public void SplitEnvironmentClass_ExoAndSurfaceAreDifferent()
        {
            Assert.NotEqual(
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.ExoBallistic),
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.SurfaceMobile));
        }

        [Fact]
        public void SplitEnvironmentClass_ApproachIsDistinctFromExo()
        {
            Assert.NotEqual(
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.Approach),
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.ExoBallistic));
        }

        [Fact]
        public void SplitEnvironmentClass_ApproachIsDistinctFromSurface()
        {
            Assert.NotEqual(
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.Approach),
                RecordingOptimizer.SplitEnvironmentClass(SegmentEnvironment.SurfaceMobile));
        }

        [Fact]
        public void FindSplitCandidates_ExoToApproach_ReturnsSplit()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Approach);
            var committed = new List<Recording> { rec };

            var candidates = RecordingOptimizer.FindSplitCandidates(committed);
            Assert.Single(candidates);
        }

        #endregion

        #region SplitAtSection field transfers

        [Fact]
        public void SplitAtSection_TransfersVesselSnapshotToSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.VesselSnapshot = new ConfigNode("VESSEL");

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Null(rec.VesselSnapshot);
            Assert.NotNull(second.VesselSnapshot);
        }

        [Fact]
        public void SplitAtSection_TransfersTerminalStateToSecondHalf()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitInclination = 28.5;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 700000;
            rec.TerminalOrbitLAN = 90.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            rec.TerminalOrbitMeanAnomalyAtEpoch = 1.23;
            rec.TerminalOrbitEpoch = 17050;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalPosition = new SurfacePosition { latitude = 1.0, longitude = 2.0 };
            rec.TerrainHeightAtEnd = 123.4;
            rec.SurfacePos = new SurfacePosition { latitude = 3.0, longitude = 4.0 };

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Null(rec.TerminalStateValue);
            Assert.Null(rec.TerminalOrbitBody);
            Assert.Null(rec.TerminalPosition);
            Assert.True(double.IsNaN(rec.TerrainHeightAtEnd));
            Assert.Null(rec.SurfacePos);

            Assert.Equal(TerminalState.Orbiting, second.TerminalStateValue);
            Assert.Equal(28.5, second.TerminalOrbitInclination);
            Assert.Equal(0.01, second.TerminalOrbitEccentricity);
            Assert.Equal(700000, second.TerminalOrbitSemiMajorAxis);
            Assert.Equal(90.0, second.TerminalOrbitLAN);
            Assert.Equal(45.0, second.TerminalOrbitArgumentOfPeriapsis);
            Assert.Equal(1.23, second.TerminalOrbitMeanAnomalyAtEpoch);
            Assert.Equal(17050, second.TerminalOrbitEpoch);
            Assert.Equal("Kerbin", second.TerminalOrbitBody);
            Assert.NotNull(second.TerminalPosition);
            Assert.Equal(123.4, second.TerrainHeightAtEnd);
            Assert.NotNull(second.SurfacePos);
        }

        [Fact]
        public void SplitAtSection_RecomputesEndpointDecisionForBothHalves()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric,
                body1: "Kerbin", body2: "Mun");
            // Seed stale endpoint metadata that matches neither split half's final endpoint.
            // Both halves now recompute their endpoint decision from the split payload, so
            // the assertions below would fail if the split-time refresh were removed.
            rec.EndpointPhase = RecordingEndpointPhase.OrbitSegment;
            rec.EndpointBodyName = "Minmus";

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(RecordingEndpointPhase.TrajectoryPoint, rec.EndpointPhase);
            Assert.Equal("Kerbin", rec.EndpointBodyName);
            Assert.Equal(RecordingEndpointPhase.TrajectoryPoint, second.EndpointPhase);
            Assert.Equal("Mun", second.EndpointBodyName);
        }

        [Fact]
        public void SplitAtSection_CopiesControllersToBoth()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.Controllers = new List<ControllerInfo>
            {
                new ControllerInfo { partPersistentId = 1, type = "ProbeCore" }
            };

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.NotNull(rec.Controllers);
            Assert.Single(rec.Controllers);
            Assert.NotNull(second.Controllers);
            Assert.Single(second.Controllers);
            Assert.NotSame(rec.Controllers, second.Controllers);
        }

        [Fact]
        public void SplitAtSection_CopiesIsDebris()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.IsDebris = true;
            rec.UndockedHalf = true;

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.True(rec.IsDebris);
            Assert.True(second.IsDebris);
            Assert.True(second.UndockedHalf);
        }

        [Fact]
        public void SplitAtSection_CopiesRecordingFormatVersion()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.RecordingFormatVersion = 0;

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(0, second.RecordingFormatVersion);
        }

        [Fact]
        public void SplitAtSection_CopiesGeneration()
        {
            // Both halves are the same logical vessel and must share Generation
            // so the cascade-depth cap (#284) treats them identically.
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.Atmospheric);
            rec.Generation = 1;

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(1, rec.Generation);
            Assert.Equal(1, second.Generation);
        }

        #endregion

        #region RunOptimizationPass integration -- split

        [Fact]
        public void RunOptimizationPass_SplitsMultiEnvRecording()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWith3Sections(
                17000, 17030, 17060, 17090,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic, SegmentEnvironment.SurfaceStationary,
                body1: "Kerbin", body2: "Kerbin", body3: "Mun");
            rec.RecordingId = "original_id";
            rec.VesselName = "TestVessel";
            rec.VesselPersistentId = 12345;

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(3, recordings.Count);
            Assert.NotNull(recordings[0].ChainId);
            Assert.Equal(recordings[0].ChainId, recordings[1].ChainId);
            Assert.Equal(recordings[0].ChainId, recordings[2].ChainId);
            Assert.Equal("TestVessel", recordings[0].VesselName);
            Assert.Equal("TestVessel", recordings[1].VesselName);
            Assert.Equal("TestVessel", recordings[2].VesselName);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitAssignsChainIdAndIndexes()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "orig_id";

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, recordings.Count);
            Assert.NotEmpty(recordings[0].ChainId);
            Assert.Equal(recordings[0].ChainId, recordings[1].ChainId);
            Assert.Equal(0, recordings[0].ChainIndex);
            Assert.Equal(1, recordings[1].ChainIndex);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitsTreeRecordingsAtEnvBoundary()
        {
            // T56: tree recordings are now split at environment boundaries.
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "rec_in_tree";
            rec.TreeId = "tree_001";

            var tree = new RecordingTree
            {
                Id = "tree_001",
                Recordings = new System.Collections.Generic.Dictionary<string, Recording>
                {
                    { "rec_in_tree", rec }
                }
            };
            RecordingStore.CommittedTrees.Add(tree);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            // Tree recording should be split into 2 chain segments
            Assert.Equal(2, recordings.Count);
            Assert.Equal("rec_in_tree", recordings[0].RecordingId);
            Assert.Equal("tree_001", recordings[0].TreeId);
            Assert.Equal("tree_001", recordings[1].TreeId);
            Assert.Equal(2, tree.Recordings.Count);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitDerivesSegmentBodyNameFromPoints()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                body1: "Kerbin", body2: "Mun");
            rec.RecordingId = "body_test";

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, recordings.Count);
            Assert.Equal("Kerbin", recordings[0].SegmentBodyName);
            Assert.Equal("Mun", recordings[1].SegmentBodyName);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitsTreeRecordingAndUpdatesBranchPoint()
        {
            // T56: tree recordings are now split at environment boundaries.
            // The ChildBranchPointId moves to the second half, and the
            // BranchPoint.ParentRecordingIds is updated to reference it.
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "parent_rec";
            rec.TreeId = "tree_bp";
            rec.ChildBranchPointId = "bp_001";

            var bp = new BranchPoint
            {
                Id = "bp_001",
                UT = 17060,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "parent_rec" }
            };
            var tree = new RecordingTree
            {
                Id = "tree_bp",
                BranchPoints = new List<BranchPoint> { bp },
                Recordings = new System.Collections.Generic.Dictionary<string, Recording>
                {
                    { "parent_rec", rec }
                }
            };
            RecordingStore.CommittedTrees.Add(tree);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            // Tree recording should be split into 2
            Assert.Equal(2, recordings.Count);
            Assert.Equal(2, tree.Recordings.Count);

            // First half keeps original ID, no ChildBranchPointId
            Assert.Equal("parent_rec", recordings[0].RecordingId);
            Assert.Null(recordings[0].ChildBranchPointId);

            // Second half gets ChildBranchPointId
            var secondHalf = recordings[1];
            Assert.Equal("bp_001", secondHalf.ChildBranchPointId);
            Assert.Equal("tree_bp", secondHalf.TreeId);

            // BP.ParentRecordingIds updated to reference second half
            Assert.Contains(secondHalf.RecordingId, bp.ParentRecordingIds);
            Assert.DoesNotContain("parent_rec", bp.ParentRecordingIds);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitKeepsBranchPointOnFirstHalfWhenBranchUTPrecedesSplit()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(100, 170, 240,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "upper_parent";
            rec.TreeId = "tree_bp_early";
            rec.ChildBranchPointId = "bp_early";

            var bp = new BranchPoint
            {
                Id = "bp_early",
                UT = 116.711,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "upper_parent" }
            };
            var tree = new RecordingTree
            {
                Id = "tree_bp_early",
                BranchPoints = new List<BranchPoint> { bp },
                Recordings = new System.Collections.Generic.Dictionary<string, Recording>
                {
                    { "upper_parent", rec }
                }
            };
            RecordingStore.CommittedTrees.Add(tree);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, recordings.Count);
            Assert.Equal("bp_early", recordings[0].ChildBranchPointId);
            Assert.Null(recordings[1].ChildBranchPointId);
            Assert.Contains("upper_parent", bp.ParentRecordingIds);
            Assert.DoesNotContain(recordings[1].RecordingId, bp.ParentRecordingIds);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SingleEnvNotSplit()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "single_env";

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Single(recordings);
            Assert.Equal("single_env", recordings[0].RecordingId);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitIsIdempotent()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "idem_test";

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(2, recordings.Count);
            string chainId = recordings[0].ChainId;
            string id0 = recordings[0].RecordingId;
            string id1 = recordings[1].RecordingId;

            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(2, recordings.Count);
            Assert.Equal(chainId, recordings[0].ChainId);
            Assert.Equal(id0, recordings[0].RecordingId);
            Assert.Equal(id1, recordings[1].RecordingId);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitCopiesPreLaunchBudget()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "budget_test";
            rec.PreLaunchFunds = 100000;
            rec.PreLaunchScience = 50;
            rec.PreLaunchReputation = 25;

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, recordings.Count);
            Assert.Equal(100000, recordings[1].PreLaunchFunds);
            Assert.Equal(50, recordings[1].PreLaunchScience);
            Assert.Equal(25, recordings[1].PreLaunchReputation);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_SplitCopiesRecordingGroups()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "groups_test";
            rec.RecordingGroups = new List<string> { "Launches", "Mun Missions" };

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, recordings.Count);
            Assert.NotNull(recordings[1].RecordingGroups);
            Assert.Equal(2, recordings[1].RecordingGroups.Count);
            Assert.Contains("Launches", recordings[1].RecordingGroups);
            Assert.Contains("Mun Missions", recordings[1].RecordingGroups);
            Assert.NotSame(recordings[0].RecordingGroups, recordings[1].RecordingGroups);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_DoesNotSetParentRecordingId()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.RecordingId = "no_parent_test";

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(2, recordings.Count);
            // MUST-FIX 1: ParentRecordingId should NOT be set on the second half
            Assert.Null(recordings[1].ParentRecordingId);

            RecordingStore.ResetForTesting();
        }

        #endregion

        #region SplitAtSection boundary interpolation

        [Fact]
        public void SplitAtSection_PointExactlyAtSplitUT_NoExtraPointCreated()
        {
            // MakeRecordingWithSections places a point at exactly midUT (17030),
            // so the interpolation path should NOT be triggered.
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);
            int originalPointCount = rec.Points.Count;

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            // Total points should equal original count (no interpolation added)
            Assert.Equal(originalPointCount, rec.Points.Count + second.Points.Count);

            // The split boundary point (UT=17030) should end up in the second half
            // (since splitPointIdx is the first point >= splitUT)
            Assert.True(second.Points[0].ut <= 17030.0);
        }

        [Fact]
        public void SplitAtSection_PointExactlyAtSplitUT_FirstHalfEndsBeforeBoundary()
        {
            // When a point exists at exactly splitUT, the first half should contain
            // points strictly before splitUT, and the second half starts at splitUT.
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.ExoBallistic, SegmentEnvironment.ExoPropulsive);

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            // First half's last point should be before splitUT
            Assert.True(rec.Points[rec.Points.Count - 1].ut < 17030.0);

            // Second half's first point should be at splitUT
            Assert.Equal(17030.0, second.Points[0].ut);
        }

        [Fact]
        public void SplitAtSection_ZeroPoints_HandlesGracefully()
        {
            // Recording with 0 points but valid track sections (degenerate case)
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17000, endUT = 17030,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 17030, endUT = 17060,
                frames = new List<TrajectoryPoint>()
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            // Both halves should have 0 points (no crash)
            Assert.Empty(rec.Points);
            Assert.Empty(second.Points);

            // Sections should still be partitioned correctly
            Assert.Single(rec.TrackSections);
            Assert.Single(second.TrackSections);
        }

        [Fact]
        public void SplitAtSection_ZeroPoints_PreservesEnvironmentTags()
        {
            // Even with zero points, section environment should be preserved
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17000, endUT = 17030,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                startUT = 17030, endUT = 17060,
                frames = new List<TrajectoryPoint>()
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(SegmentEnvironment.Atmospheric, rec.TrackSections[0].environment);
            Assert.Equal(SegmentEnvironment.SurfaceStationary, second.TrackSections[0].environment);
            Assert.Equal("atmo", rec.SegmentPhase);
            Assert.Equal("surface", second.SegmentPhase);
        }

        [Fact]
        public void SplitAtSection_AllPointsBeforeSplitUT_SecondHalfEmpty()
        {
            // All points are before splitUT — second half gets no points.
            // (No gap to interpolate because splitPointIdx ends up at Points.Count)
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 17010, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" });

            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                startUT = 17010, endUT = 17030,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 17030, endUT = 17060,
                frames = new List<TrajectoryPoint>()
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            // All points stay in first half, second half is empty
            Assert.Equal(2, rec.Points.Count);
            Assert.Empty(second.Points);
        }

        // NOTE: The boundary interpolation path in SplitAtSection (lines 308-336 in
        // RecordingOptimizer.cs) — which creates a synthetic point via Quaternion.Slerp
        // and Vector3.Lerp when no trajectory point falls at exactly splitUT — cannot
        // be unit tested because Quaternion.Slerp and Vector3.Lerp are Unity native
        // methods that throw SecurityException outside the engine runtime.
        //
        // Integration test checklist for boundary interpolation:
        //   1. Record a trajectory with sparse sampling across a TrackSection boundary
        //      (e.g., points at UT=100 and UT=200, section boundary at UT=150)
        //   2. Trigger an optimization split at that boundary
        //   3. Verify: interpolated point appears at UT=150 in BOTH halves
        //   4. Verify: lat/lon/alt are linearly interpolated (t=0.5 in above example)
        //   5. Verify: rotation is slerped, velocity is lerped
        //   6. Verify: funds/science/reputation are interpolated

        #endregion

        #region PopulateLoopSyncParentIndices

        [Fact]
        public void PopulateLoopSync_LinksDebrisToParent()
        {
            var parent = new Recording
            {
                RecordingId = "parent1",
                TreeId = "tree1",
                VesselPersistentId = 100,
                IsDebris = false
            };
            parent.Points.Add(new TrajectoryPoint { ut = 10 });
            parent.Points.Add(new TrajectoryPoint { ut = 50 });

            var debris = new Recording
            {
                RecordingId = "debris1",
                TreeId = "tree1",
                VesselPersistentId = 200, // different vessel (detached part)
                IsDebris = true
            };
            debris.Points.Add(new TrajectoryPoint { ut = 30 });
            debris.Points.Add(new TrajectoryPoint { ut = 35 });

            var recordings = new List<Recording> { parent, debris };
            CommittedListOptimizer.PopulateLoopSyncParentIndices(recordings);

            Assert.Equal(0, debris.LoopSyncParentIdx);
            Assert.Equal(-1, parent.LoopSyncParentIdx);
        }

        [Fact]
        public void PopulateLoopSync_NonDebrisGetsMinusOne()
        {
            // A LINKABLE partner is present on purpose: same tree, non-debris,
            // different pid, and a UT range that covers rec1's StartUT - i.e.
            // every term the candidate scan requires. With the debris-only
            // fast-skip in place both stay at -1; without it rec1 would link to
            // the partner. A list holding rec1 alone cannot tell the skip from
            // the field's own -1 default.
            var rec = new Recording
            {
                RecordingId = "rec1",
                TreeId = "tree1",
                VesselPersistentId = 100,
                IsDebris = false
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10 });
            rec.Points.Add(new TrajectoryPoint { ut = 50 });

            var partner = new Recording
            {
                RecordingId = "rec2",
                TreeId = "tree1",
                VesselPersistentId = 999,
                IsDebris = false
            };
            partner.Points.Add(new TrajectoryPoint { ut = 5 });
            partner.Points.Add(new TrajectoryPoint { ut = 60 });

            var recordings = new List<Recording> { rec, partner };
            CommittedListOptimizer.PopulateLoopSyncParentIndices(recordings);

            Assert.Equal(-1, rec.LoopSyncParentIdx);
            Assert.Equal(-1, partner.LoopSyncParentIdx);
        }

        [Fact]
        public void PopulateLoopSync_DebrisWithoutMatchingParent_GetsMinusOne()
        {
            var debris = new Recording
            {
                RecordingId = "debris1",
                TreeId = "tree1",
                VesselPersistentId = 200,
                IsDebris = true
            };
            debris.Points.Add(new TrajectoryPoint { ut = 30 });
            debris.Points.Add(new TrajectoryPoint { ut = 35 });

            // No parent recording in the list
            var recordings = new List<Recording> { debris };
            CommittedListOptimizer.PopulateLoopSyncParentIndices(recordings);

            Assert.Equal(-1, debris.LoopSyncParentIdx);
        }

        [Fact]
        public void PopulateLoopSync_DebrisWithoutTreeId_GetsMinusOne()
        {
            // The partner is the one the candidate scan WOULD accept if the
            // TreeId conjunct were dropped from the fast-skip: non-debris,
            // different pid, covering the debris's StartUT, and carrying the
            // SAME (null) TreeId, since the scan compares the two tree ids for
            // equality. With the guard in place the debris never scans and
            // stays at -1; without it the pair links. A list holding the
            // debris alone cannot tell the guard from the field default.
            var debris = new Recording
            {
                RecordingId = "debris1",
                TreeId = null,
                VesselPersistentId = 200,
                IsDebris = true
            };
            debris.Points.Add(new TrajectoryPoint { ut = 30 });
            debris.Points.Add(new TrajectoryPoint { ut = 35 });

            var partner = new Recording
            {
                RecordingId = "parent_no_tree",
                TreeId = null,
                VesselPersistentId = 100,
                IsDebris = false
            };
            partner.Points.Add(new TrajectoryPoint { ut = 10 });
            partner.Points.Add(new TrajectoryPoint { ut = 50 });

            var recordings = new List<Recording> { debris, partner };
            CommittedListOptimizer.PopulateLoopSyncParentIndices(recordings);

            Assert.Equal(-1, debris.LoopSyncParentIdx);
        }

        [Fact]
        public void PopulateLoopSync_MultipleDebris_LinkToCorrectParents()
        {
            var parent1 = new Recording
            {
                RecordingId = "p1", TreeId = "tree1", VesselPersistentId = 100, IsDebris = false
            };
            parent1.Points.Add(new TrajectoryPoint { ut = 10 });
            parent1.Points.Add(new TrajectoryPoint { ut = 50 });

            var parent2 = new Recording
            {
                RecordingId = "p2", TreeId = "tree1", VesselPersistentId = 100, IsDebris = false
            };
            parent2.Points.Add(new TrajectoryPoint { ut = 50 });
            parent2.Points.Add(new TrajectoryPoint { ut = 100 });

            var debris1 = new Recording
            {
                RecordingId = "d1", TreeId = "tree1", VesselPersistentId = 300, IsDebris = true
            };
            debris1.Points.Add(new TrajectoryPoint { ut = 30 });
            debris1.Points.Add(new TrajectoryPoint { ut = 35 });

            var debris2 = new Recording
            {
                RecordingId = "d2", TreeId = "tree1", VesselPersistentId = 400, IsDebris = true
            };
            debris2.Points.Add(new TrajectoryPoint { ut = 70 });
            debris2.Points.Add(new TrajectoryPoint { ut = 75 });

            var recordings = new List<Recording> { parent1, parent2, debris1, debris2 };
            CommittedListOptimizer.PopulateLoopSyncParentIndices(recordings);

            Assert.Equal(0, debris1.LoopSyncParentIdx); // parent1 covers UT 30
            Assert.Equal(1, debris2.LoopSyncParentIdx); // parent2 covers UT 70
        }

        [Fact]
        public void Issue316_PopulateLoopSync_LateDebrisAfterWatchedSegment_GetsMinusOne()
        {
            var chain0 = new Recording
            {
                RecordingId = "8582d3de9ee74681856352edc49563c3",
                TreeId = "tree-316",
                VesselPersistentId = 100,
                ChainId = "chain-316",
                ChainIndex = 0
            };
            chain0.Points.Add(new TrajectoryPoint { ut = 60.1 });
            chain0.Points.Add(new TrajectoryPoint { ut = 193.6 });

            var chain1 = new Recording
            {
                RecordingId = "06efb0cf37ac493ca3e3fa72c8c2d0d0",
                TreeId = "tree-316",
                VesselPersistentId = 100,
                ChainId = "chain-316",
                ChainIndex = 1
            };
            chain1.Points.Add(new TrajectoryPoint { ut = 193.6 });
            chain1.Points.Add(new TrajectoryPoint { ut = 784.2 });

            var watched = new Recording
            {
                RecordingId = "707490bbcabe495895eecadabed34c2b",
                TreeId = "tree-316",
                VesselPersistentId = 100,
                ChainId = "chain-316",
                ChainIndex = 2
            };
            watched.Points.Add(new TrajectoryPoint { ut = 784.2 });
            watched.Points.Add(new TrajectoryPoint { ut = 817.5 });

            var debrisDuringHold = new Recording
            {
                RecordingId = "aea21e7f06914584be43bebc00ce52f2",
                TreeId = "tree-316",
                VesselPersistentId = 200,
                IsDebris = true
            };
            debrisDuringHold.Points.Add(new TrajectoryPoint { ut = 817.66795427392969 });
            debrisDuringHold.Points.Add(new TrajectoryPoint { ut = 850.44795427389988 });

            var debrisAfterHold = new Recording
            {
                RecordingId = "62e4c90147454cc8aec091d2950e6056",
                TreeId = "tree-316",
                VesselPersistentId = 201,
                IsDebris = true
            };
            debrisAfterHold.Points.Add(new TrajectoryPoint { ut = 921.89877580711743 });
            debrisAfterHold.Points.Add(new TrajectoryPoint { ut = 932.71452898094788 });

            var recordings = new List<Recording>
            {
                chain0,
                chain1,
                watched,
                debrisDuringHold,
                debrisAfterHold
            };

            CommittedListOptimizer.PopulateLoopSyncParentIndices(recordings);

            Assert.Equal(-1, debrisDuringHold.LoopSyncParentIdx);
            Assert.Equal(-1, debrisAfterHold.LoopSyncParentIdx);
        }

        #endregion

        #region FindLastInterestingUT

        [Fact]
        public void FindLastInterestingUT_LastNonBoringSectionEnd()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 200, endUT = 800 });

            Assert.Equal(200, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastInterestingUT_PartEventAfterBoringSectionStart()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 200, endUT = 800 });
            rec.PartEvents.Add(new PartEvent { ut = 205, eventType = PartEventType.ParachuteDeployed });

            Assert.Equal(205, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastInterestingUT_ZeroThrottleEngineSeedInBoringTail_Ignored()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.ExoBallistic, startUT = 200, endUT = 800 });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 790,
                eventType = PartEventType.EngineIgnited,
                value = 0f,
                partPersistentId = 2485666303,
                partName = "liquidEngineMainsail.v2",
                moduleIndex = 0
            });

            Assert.Equal(200, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastInterestingUT_SegmentEventTakesMaximum()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceMobile, startUT = 100, endUT = 150 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 150, endUT = 800 });
            rec.SegmentEvents.Add(new SegmentEvent { ut = 160 });

            Assert.Equal(160, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastInterestingUT_FlagEventTakesMaximum()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.ExoBallistic, startUT = 200, endUT = 800 });
            rec.FlagEvents.Add(new FlagEvent { ut = 250 });

            Assert.Equal(250, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastInterestingUT_AllBoring_ReturnsNaN()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 100, endUT = 800 });

            Assert.True(double.IsNaN(RecordingOptimizer.FindLastInterestingUT(rec)));
        }

        [Fact]
        public void FindLastInterestingUT_NoSections_ReturnsNaN()
        {
            var rec = new Recording();
            Assert.True(double.IsNaN(RecordingOptimizer.FindLastInterestingUT(rec)));
        }

        [Fact]
        public void FindLastInterestingUT_NoBoringTail_ReturnsLastSectionEnd()
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceMobile, startUT = 200, endUT = 300 });

            Assert.Equal(300, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        private static RouteHarvestWindow MakeHarvestWindow(
            double startUT, double endUT,
            double oreStart, double oreEnd,
            double ecStart = 100.0, double ecEnd = 100.0)
        {
            return new RouteHarvestWindow
            {
                WindowId = "hw-" + startUT.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StartUT = startUT,
                EndUT = endUT,
                StartTransportResources = new Dictionary<string, ResourceAmount>
                {
                    { "Ore", new ResourceAmount { amount = oreStart, maxAmount = 1500.0 } },
                    { "ElectricCharge", new ResourceAmount { amount = ecStart, maxAmount = 1000.0 } },
                },
                EndTransportResources = new Dictionary<string, ResourceAmount>
                {
                    { "Ore", new ResourceAmount { amount = oreEnd, maxAmount = 1500.0 } },
                    { "ElectricCharge", new ResourceAmount { amount = ecEnd, maxAmount = 1000.0 } },
                },
            };
        }

        [Fact]
        public void FindLastInterestingUT_HarvestWindowWithResourceChange_ExtendsToWindowEnd()
        {
            // A drill ran through the boring tail and the window's measured manifests
            // differ: the tail changed the vessel's resources, so it is not boring.
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 200, endUT = 800 });
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeHarvestWindow(210, 800, oreStart: 0.0, oreEnd: 75.0),
            };

            Assert.Equal(800, RecordingOptimizer.FindLastInterestingUT(rec));
            Assert.Equal(800, RecordingOptimizer.FindLastResourceChangeUT(rec));
        }

        [Fact]
        public void FindLastInterestingUT_HarvestWindowWithOnlyElectricChargeChange_Ignored()
        {
            // A stalled drill: no non-environmental resource moved. EC drift is
            // environmental noise (ResourceTransferability.IsAlwaysIgnored).
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 200, endUT = 800 });
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeHarvestWindow(210, 800, oreStart: 40.0, oreEnd: 40.0, ecStart: 900.0, ecEnd: 120.0),
            };

            Assert.Equal(200, RecordingOptimizer.FindLastInterestingUT(rec));
            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
        }

        [Fact]
        public void FindLastResourceChangeUT_ResourceAppearingOnlyAtEnd_Counts()
        {
            var window = MakeHarvestWindow(210, 640, oreStart: 0.0, oreEnd: 0.0);
            window.EndTransportResources["LiquidFuel"] =
                new ResourceAmount { amount = 12.5, maxAmount = 400.0 };
            var rec = new Recording { RouteHarvestWindows = new List<RouteHarvestWindow> { window } };

            Assert.Equal(640, RecordingOptimizer.FindLastResourceChangeUT(rec));
        }

        [Fact]
        public void FindLastResourceChangeUT_OpenWindow_Ignored()
        {
            // An open window has no end manifest: nothing measured, nothing witnessed.
            var window = MakeHarvestWindow(210, double.NaN, oreStart: 0.0, oreEnd: 0.0);
            window.EndTransportResources = null;
            var rec = new Recording { RouteHarvestWindows = new List<RouteHarvestWindow> { window } };

            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
        }

        private static PartEvent MakeConverterEvent(double ut, uint pid, PartEventType type)
        {
            return new PartEvent
            {
                ut = ut,
                partPersistentId = pid,
                eventType = type,
                partName = "RadialDrill",
            };
        }

        private static Recording MakeSurfaceRecordingWithEvents(params PartEvent[] events)
        {
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.PartEvents.AddRange(events);
            return rec;
        }

        [Fact]
        public void FindLastResourceChangeUT_ConverterRunningAtEnd_ReturnsEndUT()
        {
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated));

            Assert.Equal(17630, RecordingOptimizer.FindLastResourceChangeUT(rec));
            Assert.Equal(17630, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastResourceChangeUT_ConverterStopped_NotAWitness()
        {
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated),
                MakeConverterEvent(17200, 7, PartEventType.ConverterDeactivated));

            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
            // The stop itself is an interesting UT: the tail trims to just after it.
            Assert.Equal(17200, RecordingOptimizer.FindLastInterestingUT(rec));
        }

        [Fact]
        public void FindLastResourceChangeUT_OneOfTwoConvertersStillRunning_ReturnsEndUT()
        {
            // Per part: the ISRU stopped, the drill did not.
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated),
                MakeConverterEvent(17040, 8, PartEventType.ConverterActivated),
                MakeConverterEvent(17200, 8, PartEventType.ConverterDeactivated));

            Assert.Equal(17630, RecordingOptimizer.FindLastResourceChangeUT(rec));
        }

        [Fact]
        public void FindLastResourceChangeUT_ConverterEventsOutOfOrder_UsesTheLatestPerPart()
        {
            // The list is not guaranteed sorted by UT: the later stop wins over an
            // earlier-listed start.
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17200, 7, PartEventType.ConverterDeactivated),
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated));

            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
        }

        [Fact]
        public void FindLastResourceChangeUT_RunningConverterPartDestroyed_NotAWitness()
        {
            // A destroyed part takes its converter with it; the recorder never writes a stop
            // for a part that left the vessel.
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated),
                MakeConverterEvent(17100, 7, PartEventType.Destroyed));

            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
        }

        [Fact]
        public void FindLastResourceChangeUT_DestroyedSeedAheadOfActivatedSeedAtOneUT_NotAWitness()
        {
            // An optimizer split forwards the Destroyed seed first and re-adds the running
            // converter's ConverterActivated seed after it, both at the cut's UT. A destroyed
            // part never runs again, whatever follows it at the same moment.
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17030, 4242, PartEventType.Destroyed),
                MakeConverterEvent(17030, 4242, PartEventType.ConverterActivated));

            Assert.Equal(0, RecordingOptimizer.CountConvertersRunningAtEnd(rec));
            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
        }

        [Fact]
        public void FindLastResourceChangeUT_ConverterOnlyEverOff_NotAWitness()
        {
            // A split seeds a stopped converter's off state at the cut; off is not running.
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17030, 7, PartEventType.ConverterDeactivated));

            Assert.True(double.IsNaN(RecordingOptimizer.FindLastResourceChangeUT(rec)));
        }

        #endregion

        #region IsLeafRecording

        [Fact]
        public void IsLeafRecording_Standalone_ReturnsTrue()
        {
            var rec = new Recording();
            Assert.True(RecordingOptimizer.IsLeafRecording(rec, new List<Recording> { rec }));
        }

        [Fact]
        public void IsLeafRecording_HasChildBranch_ReturnsFalse()
        {
            var rec = new Recording { ChildBranchPointId = "bp1" };
            Assert.False(RecordingOptimizer.IsLeafRecording(rec, new List<Recording> { rec }));
        }

        [Fact]
        public void IsLeafRecording_MidChain_ReturnsFalse()
        {
            var rec1 = new Recording { ChainId = "c1", ChainIndex = 0, ChainBranch = 0 };
            var rec2 = new Recording { ChainId = "c1", ChainIndex = 1, ChainBranch = 0 };
            Assert.False(RecordingOptimizer.IsLeafRecording(rec1, new List<Recording> { rec1, rec2 }));
        }

        [Fact]
        public void IsLeafRecording_LastInChain_ReturnsTrue()
        {
            var rec1 = new Recording { ChainId = "c1", ChainIndex = 0, ChainBranch = 0 };
            var rec2 = new Recording { ChainId = "c1", ChainIndex = 1, ChainBranch = 0 };
            Assert.True(RecordingOptimizer.IsLeafRecording(rec2, new List<Recording> { rec1, rec2 }));
        }

        [Fact]
        public void IsLeafRecording_BranchNonZero_ReturnsTrue()
        {
            // Branch > 0 recordings are ghost-only parallel paths — no successor
            var rec1 = new Recording { ChainId = "c1", ChainIndex = 0, ChainBranch = 0 };
            var rec2 = new Recording { ChainId = "c1", ChainIndex = 1, ChainBranch = 1 };
            // rec1 has a branch-0 successor (rec2 is branch 1, doesn't count)
            // but actually rec2 is branch 1 so it does NOT make rec1 a non-leaf
            // Wait: the check looks for ChainBranch == 0 && higher index — rec2 is branch 1
            Assert.True(RecordingOptimizer.IsLeafRecording(rec1, new List<Recording> { rec1, rec2 }));
        }

        #endregion

        #region TrimBoringTail

        private static Recording MakeRecordingWithBoringTail(
            double startUT, double midUT, double endUT,
            SegmentEnvironment activeEnv, SegmentEnvironment boringEnv,
            int activePointCount = 5, int boringPointCount = 20)
        {
            var rec = new Recording();
            // Active phase points
            for (int i = 0; i < activePointCount; i++)
            {
                double t = startUT + (midUT - startUT) * i / (activePointCount - 1);
                rec.Points.Add(new TrajectoryPoint { ut = t });
            }
            // Boring tail points
            for (int i = 0; i < boringPointCount; i++)
            {
                double t = midUT + (endUT - midUT) * (i + 1) / boringPointCount;
                rec.Points.Add(new TrajectoryPoint { ut = t });
            }
            rec.TrackSections.Add(new TrackSection
                { environment = activeEnv, startUT = startUT, endUT = midUT });
            rec.TrackSections.Add(new TrackSection
                { environment = boringEnv, startUT = midUT, endUT = endUT });
            return rec;
        }

        [Fact]
        public void TrimBoringTail_TrimsLongSurfaceStationaryTail()
        {
            // 30s atmospheric + 600s SurfaceStationary → should trim to ~10s past midUT
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            // EndUT should be ~10s past last interesting (17030)
            Assert.True(rec.EndUT <= 17030 + RecordingOptimizer.DefaultTailBufferSeconds + 1);
            Assert.True(rec.EndUT >= 17030);
        }

        [Fact]
        public void TrimBoringTail_ResourceChangingTail_IsKept()
        {
            // TAIL-TRIM-KEEPS-COMMIT-SNAPSHOT: trimming moves the spawn earlier but the
            // spawn snapshot is the commit-time vessel. A tail whose resources changed
            // (a drill filling the tanks) must survive, or the ore arrives early.
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "drill_tail";
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeHarvestWindow(17035, 17630, oreStart: 0.0, oreEnd: 300.0),
            };
            var recordings = new List<Recording> { rec };
            int pointsBefore = rec.Points.Count;

            Assert.False(RecordingOptimizer.TrimBoringTailInternal(
                rec, recordings, RecordingOptimizer.DefaultTailBufferSeconds,
                logSkipReason: false, skipCategory: out string skipCategory));
            Assert.Equal("resource-changing-tail", skipCategory);
            Assert.Equal(17630, rec.EndUT);
            Assert.Equal(pointsBefore, rec.Points.Count);
        }

        [Fact]
        public void TrimBoringTail_ResourceChangingTail_LogsTheReason()
        {
            EnableLogCapture();
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "drill_tail_log";
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeHarvestWindow(17035, 17630, oreStart: 0.0, oreEnd: 300.0),
            };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("TrimBoringTail: skipped (resource-changing-tail)")
                && l.Contains("id='drill_tail_log'")
                && l.Contains("lastResourceChangeUT=17630.0"));
        }

        [Fact]
        public void TrimBoringTail_UnchangedResourceTail_StillTrims()
        {
            // Same shape, but the converter window measured no non-EC change: the
            // tail stays boring and is trimmed as before.
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeHarvestWindow(17035, 17630, oreStart: 300.0, oreEnd: 300.0, ecStart: 800.0, ecEnd: 790.0),
            };
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.True(rec.EndUT <= 17030 + RecordingOptimizer.DefaultTailBufferSeconds + 1);
        }

        [Fact]
        public void TrimBoringTail_ResourceChangeEndingMidTail_TrimsAfterIt()
        {
            // The drill stopped at 17200: the tail after 17200 + buffer is boring again.
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                MakeHarvestWindow(17035, 17200, oreStart: 0.0, oreEnd: 90.0),
            };
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.True(rec.EndUT >= 17200, $"EndUT {rec.EndUT} cut into the resource change");
            Assert.True(rec.EndUT <= 17200 + RecordingOptimizer.DefaultTailBufferSeconds + 31,
                $"EndUT {rec.EndUT} not trimmed after the resource change");
        }

        [Fact]
        public void TrimBoringTail_ConverterRunningAtEnd_IsKept_AndLogsTheReason()
        {
            // No harvest window (a background leg, or a window the split voided): the drill's
            // last converter event is a start, so the tail is not boring.
            EnableLogCapture();
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated));
            rec.RecordingId = "drill_converter_tail";
            int pointsBefore = rec.Points.Count;

            Assert.False(RecordingOptimizer.TrimBoringTailInternal(
                rec, new List<Recording> { rec }, RecordingOptimizer.DefaultTailBufferSeconds,
                logSkipReason: true, skipCategory: out string skipCategory));
            Assert.Equal("resource-changing-tail", skipCategory);
            Assert.Equal(17630, rec.EndUT);
            Assert.Equal(pointsBefore, rec.Points.Count);
            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("TrimBoringTail: skipped (resource-changing-tail)")
                && l.Contains("id='drill_converter_tail'")
                && l.Contains("lastResourceChangeUT=17630.0")
                && l.Contains("runningConverters=1"));
        }

        [Fact]
        public void TrimBoringTail_ConverterStoppedMidTail_TrimsToJustAfterTheStop()
        {
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated),
                MakeConverterEvent(17200, 7, PartEventType.ConverterDeactivated));

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.True(rec.EndUT >= 17200, $"EndUT {rec.EndUT} cut into the converter run");
            Assert.True(rec.EndUT <= 17200 + RecordingOptimizer.DefaultTailBufferSeconds,
                $"EndUT {rec.EndUT} not trimmed after the converter stopped");
        }

        [Fact]
        public void TrimBoringTail_ConverterOnlyEverOff_Trims()
        {
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17030, 7, PartEventType.ConverterDeactivated));

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.True(rec.EndUT <= 17030 + RecordingOptimizer.DefaultTailBufferSeconds + 1,
                $"EndUT {rec.EndUT} kept a tail no running converter witnesses");
        }

        [Fact]
        public void TrimBoringTail_RunningConverterPartDecoupledAway_TrimsAfterTheDeparture()
        {
            // TAIL-TRIM-UNWITNESSED-RESOURCE-CHANGES, decoupled-converter residue: the drill
            // left the vessel at 17200 while running. The recorder's departed-converter stop
            // ends its run on the parent, so the parent's boring tail trims after it.
            var rec = MakeSurfaceRecordingWithEvents(
                MakeConverterEvent(17035, 7, PartEventType.ConverterActivated));
            var active = new HashSet<uint> { 7u };
            FlightRecorder.AppendDepartedConverterStopsCore(
                active, new HashSet<uint> { 1u, 2u }, rec.PartEvents, 17200, "Recorder", "test");

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, new List<Recording> { rec }));
            Assert.True(rec.EndUT >= 17200, $"EndUT {rec.EndUT} cut before the departure");
            Assert.True(rec.EndUT <= 17200 + RecordingOptimizer.DefaultTailBufferSeconds,
                $"EndUT {rec.EndUT} not trimmed after the departed converter's stop");
        }

        [Fact]
        public void TrimBoringTail_ClampsExplicitEndUTToTrimmedBounds()
        {
            // Regression: commit sets rec.ExplicitEndUT to the scene-exit UT
            // (e.g. 17630 for a full 630-second recording), but the trim only
            // physically removes Points and TrackSections past trimUT. Without
            // clearing ExplicitEndUT, Recording.EndUT keeps returning the stale
            // finalize-time value because the getter prefers ExplicitEndUT over
            // the actual trajectory bounds, so the player sees the full original
            // duration in the Recordings table and the ghost plays past the end
            // of the trimmed trajectory. Post-trim, ExplicitEndUT must be clamped
            // to the new authoritative bounds.
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.ExplicitEndUT = 17630; // simulate scene-exit-time finalize value
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.False(double.IsNaN(rec.ExplicitEndUT),
                "ExplicitEndUT must be stamped after trim so .sfs metadata remains a sidecar-failure fallback.");
            Assert.Equal(rec.EndUT, rec.ExplicitEndUT);
            // EndUT should now be close to trimUT (17030 + 10 = 17040), not 17630.
            Assert.True(rec.EndUT <= 17030 + RecordingOptimizer.DefaultTailBufferSeconds + 1,
                $"Post-trim EndUT should be trimmed, got {rec.EndUT}");
            Assert.True(rec.EndUT < 17630,
                "Post-trim EndUT must not fall back to the stale pre-trim ExplicitEndUT.");
        }

        [Fact]
        public void TrimBoringTail_LandedStableTerminalState_StillTrims()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = new Recording
            {
                RecordingId = "trim-landed-identity",
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = 1.0,
                    longitude = 2.0,
                    altitude = 3.0,
                    rotation = Quaternion.identity,
                    situation = SurfaceSituation.Landed
                }
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin", latitude = 0.1, longitude = 0.2, altitude = 100, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 110, bodyName = "Kerbin", latitude = 0.3, longitude = 0.4, altitude = 60, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 120, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 130, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 140, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 150, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 120 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 120, endUT = 150 });

            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(130, rec.EndUT);
            Assert.Contains(logLines, l =>
                l.Contains("TryGetTerminalSurfaceReference")
                && l.Contains("trim-landed-identity")
                && l.Contains("ignoring identity terminal rotation"));
        }

        [Fact]
        public void TryGetTerminalSurfaceReference_LastPointIdentityRotation_DoesNotMarkRotationRecorded()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint
            {
                bodyName = "Kerbin",
                latitude = 1.0,
                longitude = 2.0,
                altitude = 3.0,
                rotation = Quaternion.identity
            });

            MethodInfo method = typeof(RecordingOptimizer).GetMethod(
                "TryGetTerminalSurfaceReference",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);

            object[] args =
            {
                rec,
                null,
                0.0,
                0.0,
                0.0,
                Quaternion.identity,
                false
            };

            bool found = (bool)method.Invoke(null, args);

            Assert.True(found);
            Assert.False((bool)args[6]);
        }

        [Fact]
        public void TrimBoringTail_LandedIdleTailWithFloatJitter_StillTrims()
        {
            // Regression: TailMatchesTerminalSurfaceState used to compare
            // lat/lon/alt/rotation with exact equality. A landed rover at rest
            // accumulates tiny float/double drift every physics frame, so the
            // tail never matched the captured terminal pose byte-for-byte and
            // the trim was silently skipped on every real recording. After the
            // fix, the comparison uses epsilon tolerances sized to absorb
            // physics jitter while still rejecting real movement.
            // Quaternion.Euler is a Unity engine call and cannot be invoked in
            // headless xUnit; use raw quaternions instead. A ~0.05° rotation
            // change is represented by tiny jitter in the y component.
            var baseRot = new Quaternion(0f, 0.1045285f, 0f, 0.9945219f); // ~12° yaw
            var jitterRotA = new Quaternion(0f, 0.1046f, 0f, 0.9945f);    // ~12.01°
            var jitterRotB = new Quaternion(0f, 0.1044f, 0f, 0.9945f);    // ~11.98°

            var rec = new Recording
            {
                RecordingId = "trim-landed-jitter",
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = 1.0,
                    longitude = 2.0,
                    altitude = 3.0,
                    rotation = baseRot,
                    rotationRecorded = true,
                    situation = SurfaceSituation.Landed
                }
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin", latitude = 0.1, longitude = 0.2, altitude = 100, rotation = baseRot });
            rec.Points.Add(new TrajectoryPoint { ut = 110, bodyName = "Kerbin", latitude = 0.3, longitude = 0.4, altitude = 60, rotation = baseRot });
            rec.Points.Add(new TrajectoryPoint { ut = 120, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = baseRot });
            rec.Points.Add(new TrajectoryPoint { ut = 130, bodyName = "Kerbin", latitude = 1.0 + 1e-10, longitude = 2.0 - 1e-10, altitude = 3.0 + 0.02, rotation = jitterRotA });
            rec.Points.Add(new TrajectoryPoint { ut = 140, bodyName = "Kerbin", latitude = 1.0 - 2e-10, longitude = 2.0 + 3e-10, altitude = 3.0 - 0.03, rotation = jitterRotB });
            rec.Points.Add(new TrajectoryPoint { ut = 150, bodyName = "Kerbin", latitude = 1.0 + 5e-10, longitude = 2.0 - 1e-10, altitude = 3.0 + 0.01, rotation = jitterRotA });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 120 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 120, endUT = 150 });

            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings),
                "Sub-meter / sub-degree jitter in the idle tail must not block the trim.");
            Assert.True(rec.EndUT <= 120 + RecordingOptimizer.DefaultTailBufferSeconds + 1);
            Assert.True(rec.EndUT >= 120);
        }

        [Fact]
        public void TrimBoringTail_LandedTerminalStateChangesLater_DoesNotTrim()
        {
            var rec = new Recording
            {
                TerminalStateValue = TerminalState.Landed,
                TerminalPosition = new SurfacePosition
                {
                    body = "Kerbin",
                    latitude = 1.0,
                    longitude = 2.0,
                    altitude = 3.0,
                    rotation = Quaternion.identity,
                    situation = SurfaceSituation.Landed
                }
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin", latitude = 0.1, longitude = 0.2, altitude = 100, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 110, bodyName = "Kerbin", latitude = 0.3, longitude = 0.4, altitude = 60, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 120, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 130, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            // Mid-tail jump representing real vessel movement (≈55 m). The tail match
            // tolerances are sized to absorb physics jitter but reject movement this
            // large — a vessel that drove even briefly would exceed this threshold.
            rec.Points.Add(new TrajectoryPoint { ut = 140, bodyName = "Kerbin", latitude = 1.0005, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint { ut = 150, bodyName = "Kerbin", latitude = 1.0, longitude = 2.0, altitude = 3.0, rotation = Quaternion.identity });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 100, endUT = 120 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 120, endUT = 150 });

            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(150, rec.EndUT);
        }

        [Fact]
        public void TrimBoringTail_TrimsExoBallisticTail()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17060, 17660,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.True(rec.EndUT <= 17060 + RecordingOptimizer.DefaultTailBufferSeconds + 1);
        }

        [Fact]
        public void TrimBoringTail_PreservesBufferSeconds()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.SurfaceMobile, SegmentEnvironment.SurfaceStationary,
                activePointCount: 5, boringPointCount: 60);
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            // Both loose bounds also hold for a ZERO buffer (the trim would
            // keep the point at 17050 and EndUT would be 17050), so they pin
            // "no more than the buffer", never the buffer itself. Pin the
            // exact trimmed end: trimUT = lastInterestingUT 17050 + the
            // 10 s default buffer, and the boring tail samples every 10 s, so
            // the last kept point is exactly 17060.
            Assert.True(rec.EndUT >= 17050);
            Assert.True(rec.EndUT <= 17060);
            Assert.Equal(17060.0, rec.EndUT, 6);
        }

        [Fact]
        public void TrimBoringTail_NoBoringTail_ReturnsFalse()
        {
            var rec = new Recording();
            for (int i = 0; i < 10; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 17000 + i * 10 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 17000, endUT = 17090 });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
        }

        [Fact]
        public void TrimBoringTail_ShortRecording_ReturnsFalse()
        {
            // Duration < MinDurationForTrimSeconds → skip
            var rec = MakeRecordingWithBoringTail(17000, 17010, 17025,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                activePointCount: 3, boringPointCount: 3);
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
        }

        [Fact]
        public void TrimBoringTail_Idempotent()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            double endAfterFirst = rec.EndUT;
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(endAfterFirst, rec.EndUT);
        }

        [Fact]
        public void TrimBoringTail_HasChildBranch_ReturnsFalse()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.ChildBranchPointId = "bp1";
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
        }

        [Fact]
        public void TrimBoringTail_MidChain_ReturnsFalse()
        {
            var rec1 = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec1.ChainId = "c1";
            rec1.ChainIndex = 0;
            rec1.ChainBranch = 0;
            var rec2 = new Recording { ChainId = "c1", ChainIndex = 1, ChainBranch = 0 };
            rec2.Points.Add(new TrajectoryPoint { ut = 17650 });
            rec2.Points.Add(new TrajectoryPoint { ut = 17700 });
            var recordings = new List<Recording> { rec1, rec2 };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec1, recordings));
        }

        [Fact]
        public void TrimBoringTail_DestroyedTerminalWithPredictedTail_RefusesTrim()
        {
            // Regression for the Kerbal-X-ghost-destroyed-too-soon bug:
            // optimizer split + sidecar finalize leaves a Destroyed leaf with a
            // boring (ExoBallistic) last TrackSection and predicted orbit
            // segments through the impact UT. The previous default-true branch
            // of TailPreservesTerminalSpawnState let TrimBoringTail strip the
            // predicted destruction tail, collapsing the ghost at the chain-
            // segment boundary instead of riding the predicted impact arc.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = new Recording
            {
                RecordingId = "trim-destroyed-predicted-tail",
                TerminalStateValue = TerminalState.Destroyed,
                ExplicitEndUT = 1837.7
            };
            rec.Points.Add(new TrajectoryPoint { ut = 145.0, bodyName = "Kerbin", altitude = 70000 });
            rec.Points.Add(new TrajectoryPoint { ut = 150.0, bodyName = "Kerbin", altitude = 72000 });
            rec.Points.Add(new TrajectoryPoint { ut = 155.0, bodyName = "Kerbin", altitude = 74000 });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 145.0,
                endUT = 155.0
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 155.0,
                endUT = 900.0,
                bodyName = "Kerbin",
                semiMajorAxis = 800000.0,
                isPredicted = true,
                orbitalFrameRotation = Quaternion.identity,
                angularVelocity = Vector3.zero
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 900.0,
                endUT = 1837.7,
                bodyName = "Kerbin",
                semiMajorAxis = 800000.0,
                isPredicted = true,
                orbitalFrameRotation = Quaternion.identity,
                angularVelocity = Vector3.zero
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings),
                "Destroyed-terminal recordings carry meaningful predicted-tail content; TrimBoringTail must refuse.");
            Assert.Equal(2, rec.OrbitSegments.Count);
            Assert.Equal(1837.7, rec.OrbitSegments[rec.OrbitSegments.Count - 1].endUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TailPreservesTerminalSpawnState: refused trim for unstable terminal")
                && l.Contains("trim-destroyed-predicted-tail")
                && l.Contains("terminal=Destroyed"));
            // Suppress the misleading "(terminal-mismatch) … tail still diverges from
            // terminal state" line for unstable terminals — the tail wasn't compared,
            // the gate refused upfront. Only the dedicated unstable-terminal log fires.
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Optimizer]") && l.Contains("(terminal-mismatch)"));
        }

        [Fact]
        public void TrimBoringTail_BoardedTerminal_RefusesTrim()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-boarded";
            rec.TerminalStateValue = TerminalState.Boarded;
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
        }

        [Fact]
        public void TrimBoringTail_RecoveredTerminal_RefusesTrim()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-recovered";
            rec.TerminalStateValue = TerminalState.Recovered;
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
        }

        [Fact]
        public void TailPreservesTerminalSpawnState_NullTerminal_AllowsTrim()
        {
            var rec = new Recording { RecordingId = "trim-null-terminal" };
            Assert.True(RecordingOptimizer.TailPreservesTerminalSpawnState(rec, 100.0));
        }

        [Fact]
        public void TrimBoringTail_TrimsOrbitSegments()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 17050, endUT = 17650 });
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            Assert.Single(rec.OrbitSegments);
            Assert.True(rec.OrbitSegments[0].endUT <= 17060 + 1);
        }

        [Fact]
        public void TrimBoringTail_ShortensMidSpanTrackSection()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            // The boring section should be shortened, not removed (trimUT falls within it)
            Assert.Equal(2, rec.TrackSections.Count);
            Assert.True(rec.TrackSections[1].endUT <= 17060 + 1);
        }

        [Fact]
        public void TrimBoringTail_TrimsSectionFramesAndFlatSyncDoesNotRegrowTail()
        {
            var rec = new Recording
            {
                VesselName = "TrimFrames",
                RecordingId = "trim_frames"
            };
            rec.Points.Add(new TrajectoryPoint { ut = 17000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17040, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17050, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17150, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17250, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17350, bodyName = "Kerbin" });

            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17000,
                endUT = 17050,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 17000, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17040, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17050, bodyName = "Kerbin" }
                }
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17050,
                endUT = 17350,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 17050, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17150, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17250, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17350, bodyName = "Kerbin" }
                }
            });

            var recordings = new List<Recording> { rec };
            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(17050, rec.EndUT);
            Assert.Single(rec.TrackSections[1].frames);
            Assert.Equal(17050, rec.TrackSections[1].frames[0].ut);

            Assert.True(TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec));
            Assert.Equal(17050, rec.EndUT);
            Assert.Equal(17050, rec.Points[rec.Points.Count - 1].ut);
        }

        [Fact]
        public void TrimBoringTail_TrimsCheckpointSectionsAndFlatSyncDoesNotRegrowTail()
        {
            var rec = new Recording
            {
                VesselName = "TrimCheckpoints",
                RecordingId = "trim_checkpoints"
            };
            rec.Points.Add(new TrajectoryPoint { ut = 17000, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17040, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17050, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17150, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17250, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 17350, bodyName = "Kerbin" });

            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric,
                referenceFrame = ReferenceFrame.Absolute,
                startUT = 17000,
                endUT = 17050,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 17000, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17020, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17040, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 17050, bodyName = "Kerbin" }
                }
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                startUT = 17050,
                endUT = 17350,
                checkpoints = new List<OrbitSegment>
                {
                    new OrbitSegment { startUT = 17050, endUT = 17150, bodyName = "Kerbin" },
                    new OrbitSegment { startUT = 17150, endUT = 17250, bodyName = "Kerbin" },
                    new OrbitSegment { startUT = 17250, endUT = 17350, bodyName = "Kerbin" }
                }
            });
            rec.OrbitSegments.AddRange(rec.TrackSections[1].checkpoints);

            var recordings = new List<Recording> { rec };
            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(17060, rec.EndUT);
            Assert.Single(rec.TrackSections[1].checkpoints);
            Assert.Equal(17060, rec.TrackSections[1].checkpoints[0].endUT);

            Assert.True(TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec));
            Assert.Equal(17060, rec.EndUT);
            Assert.Single(rec.OrbitSegments);
            Assert.Equal(17060, rec.OrbitSegments[0].endUT);
        }

        [Fact]
        public void SplitAtSection_RelativeSectionsUseFlatSync()
        {
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 100, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 150, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 200, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 250, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 300, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 100,
                endUT = 200,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 100, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 125, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 150, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 200, bodyName = "Kerbin" }
                }
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary,
                referenceFrame = ReferenceFrame.Relative,
                startUT = 200,
                endUT = 300,
                frames = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = 200, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 240, bodyName = "Kerbin" },
                    new TrajectoryPoint { ut = 300, bodyName = "Kerbin" }
                }
            });

            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal(4, rec.Points.Count);
            Assert.Equal(100, rec.Points[0].ut);
            Assert.Equal(200, rec.Points[rec.Points.Count - 1].ut);
            Assert.Equal(3, second.Points.Count);
            Assert.Equal(200, second.Points[0].ut);
            Assert.Equal(300, second.Points[second.Points.Count - 1].ut);
        }

        [Fact]
        public void TrimBoringTail_PreservesEventsBeforeTrimUT()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.PartEvents.Add(new PartEvent { ut = 17020, eventType = PartEventType.Decoupled });
            rec.SegmentEvents.Add(new SegmentEvent { ut = 17025 });
            rec.FlagEvents.Add(new FlagEvent { ut = 17030 });
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            Assert.Single(rec.PartEvents);
            Assert.Single(rec.SegmentEvents);
            Assert.Single(rec.FlagEvents);
        }

        [Fact]
        public void TrimBoringTail_StripsEventsPastNewEndUT()
        {
            // Sparse boring points (every 100s) with an event between them.
            // The event at 17080 defines lastInterestingUT → trimUT=17090,
            // but the last kept point is at 17050 (next point 17150 is past trimUT).
            // So newEndUT=17050 and the event at 17080 > 17050 gets stripped.
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                activePointCount: 5, boringPointCount: 6); // sparse: ~100s spacing
            rec.PartEvents.Add(new PartEvent { ut = 17020, eventType = PartEventType.Decoupled });
            rec.PartEvents.Add(new PartEvent { ut = 17080, eventType = PartEventType.LightOn });
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            // Event at 17020 survives (before newEndUT), event at 17080 stripped
            Assert.Single(rec.PartEvents);
            Assert.Equal(17020, rec.PartEvents[0].ut);
        }

        [Fact]
        public void TrimBoringTail_AllBoringSections_TrimsToMinimalWindow()
        {
            var rec = new Recording();
            for (int i = 0; i < 10; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 17000 + i * 100 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.ExoBallistic, startUT = 17000, endUT = 17900 });
            var recordings = new List<Recording> { rec };

            // All-boring leaf: trims to Points[1].ut + buffer.
            // Points[1] = 17100, buffer = 10, trimUT = 17110 → keeps 2 points (17000, 17100)
            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(2, rec.Points.Count);
            Assert.True(rec.EndUT <= 17100 + RecordingOptimizer.DefaultTailBufferSeconds + 1);
        }

        [Fact]
        public void TrimBoringTail_AllBoringSections_TooFewPoints_ReturnsFalse()
        {
            // Only 2 points — not enough to trim (need >= 3 for trimming to make sense)
            var rec = new Recording();
            rec.Points.Add(new TrajectoryPoint { ut = 17000 });
            rec.Points.Add(new TrajectoryPoint { ut = 17900 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.ExoBallistic, startUT = 17000, endUT = 17900 });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(2, rec.Points.Count);
        }

        [Fact]
        public void TrimBoringTail_InvalidatesCachedStats()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.CachedStats = new RecordingStats();
            rec.CachedStatsPointCount = 25;
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            Assert.Null(rec.CachedStats);
            Assert.Equal(0, rec.CachedStatsPointCount);
        }

        [Fact]
        public void TrimBoringTail_PartEventInBoringTail_ExtendsBuffer()
        {
            // Part event at UT 200 (in boring section) pushes last-interesting past section boundary
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.PartEvents.Add(new PartEvent { ut = 17200, eventType = PartEventType.ParachuteDeployed });
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings);
            // Should trim based on event at 17200, not section end at 17050
            Assert.True(rec.EndUT >= 17200);
            Assert.True(rec.EndUT <= 17210 + 1);
        }

        [Fact]
        public void TrimBoringTail_StableOrbitLateZeroThrottleEngineSeed_StillTrims()
        {
            var rec = MakeRecordingWithBoringTail(2000, 2042.84, 5000,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 6, boringPointCount: 40);
            rec.PartEvents.Add(new PartEvent
            {
                ut = 2042.84,
                eventType = PartEventType.EngineThrottle,
                value = 0f,
                partPersistentId = 2485666303,
                partName = "liquidEngineMainsail.v2",
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 2042.84,
                eventType = PartEventType.EngineShutdown,
                value = 0f,
                partPersistentId = 2485666303,
                partName = "unknown",
                moduleIndex = 0
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 4995,
                eventType = PartEventType.EngineIgnited,
                value = 0f,
                partPersistentId = 2485666303,
                partName = "liquidEngineMainsail.v2",
                moduleIndex = 0
            });
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.True(rec.EndUT >= 2042.84);
            Assert.True(rec.EndUT <= 2042.84 + RecordingOptimizer.DefaultTailBufferSeconds + 1,
                $"Expected stable orbit to trim near entry, got EndUT={rec.EndUT}");
            Assert.DoesNotContain(rec.PartEvents,
                e => e.eventType == PartEventType.EngineIgnited && e.value <= 0f && e.ut > rec.EndUT);
        }

        [Fact]
        public void TrimBoringTail_StableOrbitingTerminalShape_StillTrims()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 120.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.01,
                semiMajorAxis = 800000.0,
                longitudeOfAscendingNode = 120.0,
                argumentOfPeriapsis = 45.0
            });
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.True(rec.EndUT <= 140);
        }

        [Fact]
        public void TrimBoringTail_OrbitChangesAfterTrimPoint_DoesNotTrim()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 3.5;
            rec.TerminalOrbitEccentricity = 0.2;
            rec.TerminalOrbitSemiMajorAxis = 1200000.0;
            rec.TerminalOrbitLAN = 200.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 75.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 175,
                bodyName = "Kerbin",
                inclination = 3.5,
                eccentricity = 0.2,
                semiMajorAxis = 1200000.0,
                longitudeOfAscendingNode = 200.0,
                argumentOfPeriapsis = 75.0
            });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 175,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 3.5,
                eccentricity = 0.2,
                // Delta = 100 km, well above the SMA epsilon (max(10m, 1e-3 * 1.2Mm) = 1200m).
                // A real circularization burn at 1.2 Mm shifts SMA by tens of km, so this
                // is a realistic "tail still maneuvering" scenario the guard must reject.
                semiMajorAxis = 1300000.0,
                longitudeOfAscendingNode = 200.0,
                argumentOfPeriapsis = 75.0
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(220, rec.EndUT);
        }

        [Fact]
        public void TrimBoringTail_SubOrbitalTerminal_RefusesTrim_ShapeMismatch()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.RecordingId = "trim-suborbital-shape-mismatch";
            rec.TerminalStateValue = TerminalState.SubOrbital;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 120.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.05, // far above the absolute epsilon (1e-3)
                semiMajorAxis = 800000.0,
                longitudeOfAscendingNode = 120.0,
                argumentOfPeriapsis = 45.0
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(220, rec.EndUT);
        }

        [Fact]
        public void TrimBoringTail_SubOrbitalTerminal_RefusesTrim_RegardlessOfShapeMatch()
        {
            // Regression for "probe booster ghost disappears 10s after vacuum exit".
            // Mirrors the real log scenario: probe finalized as SubOrbital, terminal
            // orbit healed by PopulateTerminalOrbitFromLastSegment to match the
            // captured on-rails BG orbit, ExoBallistic boring tail past the BubbleExit
            // anchor. Pre-fix, TailMatchesTerminalOrbit returned true on the shape
            // match and trim chopped the ballistic tail; post-fix, IsSpawnableTerminal
            // refuses upfront because ShouldSpawnAtRecordingEnd never spawns a real
            // vessel for SubOrbital (mid-air FLYING materialization would crash, #45),
            // so the boring tail is the only continuation the player sees and must
            // be preserved.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = MakeRecordingWithBoringTail(404, 414, 440,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 12);
            rec.RecordingId = "trim-suborbital-shape-match";
            rec.VesselName = "Kerbal X Probe";
            rec.TerminalStateValue = TerminalState.SubOrbital;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 0.4721;
            rec.TerminalOrbitEccentricity = 0.3481;
            rec.TerminalOrbitSemiMajorAxis = 601698.0;
            rec.TerminalOrbitLAN = 0.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 75.83;
            // Captured tail orbit shape matches the healed terminal byte-for-byte —
            // the old guard would have accepted this and trimmed.
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 413.6,
                endUT = 440.0,
                bodyName = "Kerbin",
                inclination = 0.4721,
                eccentricity = 0.3481,
                semiMajorAxis = 601698.0,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 75.83
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings),
                "SubOrbital recordings never spawn a real vessel — the boring tail " +
                "is the only post-finalize playback and must survive TrimBoringTail.");
            Assert.Equal(440, rec.EndUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TailPreservesTerminalSpawnState: refused trim for unstable terminal")
                && l.Contains("trim-suborbital-shape-match")
                && l.Contains("terminal=SubOrbital"));
        }

        [Fact]
        public void TrimBoringTail_DockedTerminal_RefusesTrim()
        {
            // Docked recordings are merged into another vessel — ShouldSpawnAtRecordingEnd
            // refuses them, so the boring tail is the final playback and must be preserved.
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.RecordingId = "trim-docked";
            rec.TerminalStateValue = TerminalState.Docked;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 0.0;
            rec.TerminalOrbitEccentricity = 0.001;
            rec.TerminalOrbitSemiMajorAxis = 700000.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 0.0,
                eccentricity = 0.001,
                semiMajorAxis = 700000.0,
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(220, rec.EndUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TailPreservesTerminalSpawnState: refused trim for unstable terminal")
                && l.Contains("trim-docked")
                && l.Contains("terminal=Docked"));
        }

        [Fact]
        public void IsSpawnableTerminal_MatchesShouldSpawnAtRecordingEndRefusalSet()
        {
            // Contract test: prevent the optimizer/policy divergence that caused the
            // "probe booster ghost disappears" bug. For every TerminalState value, the
            // IsSpawnableTerminal predicate must agree with ShouldSpawnAtRecordingEnd's
            // terminal-state branch — otherwise TrimBoringTail can chop tails of
            // recordings that never get a real-vessel takeover. The set of spawnable
            // terminals is intentionally narrow: any change must update both call sites.
            foreach (TerminalState ts in System.Enum.GetValues(typeof(TerminalState)))
            {
                bool spawnable = GhostPlaybackLogic.IsSpawnableTerminal(ts);
                var rec = new Recording
                {
                    RecordingId = "contract-" + ts,
                    TerminalStateValue = ts,
                    VesselSnapshot = new ConfigNode("VESSEL"),
                };
                rec.VesselSnapshot.AddValue("sit", "ORBITING");
                var (needsSpawn, reason) = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                    rec, isActiveChainMember: false);
                if (spawnable)
                {
                    // Recording is built to clear every non-terminal gate (no
                    // ChildBranchPointId, not debris, not ghost-only, branch=0,
                    // VesselSnapshot present with safe ORBITING sit, no prior
                    // spawned PID). With a spawnable terminal it MUST reach
                    // needsSpawn=true — otherwise IsSpawnableTerminal disagrees
                    // with the spawn policy on this terminal in some other branch.
                    Assert.True(needsSpawn,
                        "IsSpawnableTerminal(" + ts + ")=true but ShouldSpawnAtRecordingEnd " +
                        "refused spawn (reason='" + reason + "').");
                }
                else
                {
                    Assert.False(needsSpawn,
                        "IsSpawnableTerminal(" + ts + ")=false but ShouldSpawnAtRecordingEnd " +
                        "allowed spawn (reason='" + reason + "').");
                    // The refusal must specifically cite the terminal state — not
                    // a downstream gate — so any future spawn-policy edit that
                    // forgets to consult IsSpawnableTerminal trips this assertion.
                    Assert.StartsWith("terminal state ", reason);
                }

                // Optimizer must agree: non-spawnable terminals always refuse trim.
                if (!spawnable)
                {
                    Assert.False(
                        RecordingOptimizer.TailPreservesTerminalSpawnState(rec, trimUT: 0.0),
                        "IsSpawnableTerminal(" + ts + ")=false but TailPreservesTerminalSpawnState " +
                        "allowed trim.");
                }
            }
        }

        /// <summary>
        /// Helper: builds a recording mirroring the real Butterfly Rover playtest scenario.
        /// 30s drive at UT 155-185 (15 dense points), then 30 game-minutes of landed idle
        /// (60 sparse points) ending at UT 2070. Two TrackSections (SurfaceMobile then
        /// SurfaceStationary). The specific PartEvent injection differs per test.
        /// </summary>
        private static Recording MakeRoverScenarioRecording()
        {
            var rec = new Recording();
            // Active drive: 15 points from 155 to 183 (2s apart)
            for (int i = 0; i < 15; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 155 + i * 2 });
            // Boring tail: 60 points from 215 to 1985 (30s apart)
            for (int i = 1; i <= 60; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 185 + i * 30 });
            // Final point at UT 2070 (simulates the recording's true end)
            rec.Points.Add(new TrajectoryPoint { ut = 2070 });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile, startUT = 155, endUT = 185,
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, startUT = 185, endUT = 2070,
            });
            return rec;
        }

        [Fact]
        public void TrimBoringTail_RoverScenario_OnlyStartSeedEvents_TrimsCorrectly()
        {
            // Reproduces the Butterfly Rover bug A scenario: a rover recording that
            // starts with seed events (DeployableExtended for solar panels at recording
            // start), then the rover sits boring for 30+ game-minutes. Without the
            // FlightRecorder/BackgroundRecorder fix that suppresses spurious seed events
            // on chain promotion, a duplicate DeployableExtended event would fire at the
            // end of the boring tail, poisoning FindLastInterestingUT and preventing trim.
            //
            // This test verifies the GOOD state: when all PartEvents live at the start,
            // TrimBoringTail correctly trims the long boring tail. The fix in
            // FlightRecorder.ResetPartEventTrackingState (skipping emitSeedEvents on
            // promotion) and BackgroundRecorder.InitializeLoadedState (skipping emission
            // when the tree recording already has events) ensures this state is the
            // runtime reality for chain-continued recordings.
            var rec = MakeRoverScenarioRecording();
            int originalPointCount = rec.Points.Count;
            double originalEndUT = rec.EndUT;
            // Seed events at start only (DeployableExtended for both solar panels)
            rec.PartEvents.Add(new PartEvent
            {
                ut = 155, eventType = PartEventType.DeployableExtended, partPersistentId = 873017503,
            });
            rec.PartEvents.Add(new PartEvent
            {
                ut = 155, eventType = PartEventType.DeployableExtended, partPersistentId = 955579157,
            });
            var recordings = new List<Recording> { rec };

            Assert.Equal(2070, originalEndUT);
            Assert.Equal(76, originalPointCount);

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            // Last interesting = 185 (SurfaceMobile endUT), trimUT = 195
            // All points with UT > 195 trimmed → keeps only the 15 active points
            Assert.Equal(15, rec.Points.Count);
            Assert.True(rec.EndUT <= 195, $"Expected EndUT <= 195, got {rec.EndUT}");
            Assert.True(rec.EndUT >= 155, $"Expected EndUT >= 155, got {rec.EndUT}");
        }

        [Fact]
        public void TrimBoringTail_RoverScenario_StaleLateSeedEvent_BlocksTrim()
        {
            // Reproduces the PRE-FIX bug state: same rover scenario but with a bogus
            // DeployableExtended event at UT 2068.78 (near the end), simulating what
            // happened when the backgrounded rover was re-loaded and the seeder
            // re-emitted events at the current UT. This stale event pushes
            // FindLastInterestingUT to 2068, and trimUT = 2078 > EndUT = 2070,
            // so TrimBoringTail returns false and the recording is NOT trimmed.
            //
            // Documents the symptom so regressions are caught: the fix lives in
            // FlightRecorder / BackgroundRecorder, not TrimBoringTail itself. If this
            // test ever starts returning true (trim succeeds), something changed in
            // TrimBoringTail that may mask the seed-event fix in the recorders.
            var rec = MakeRoverScenarioRecording();
            rec.PartEvents.Add(new PartEvent
            {
                ut = 155, eventType = PartEventType.DeployableExtended, partPersistentId = 873017503,
            });
            // Bug A symptom: spurious duplicate at UT 2068.78 from chain-promotion re-seed
            rec.PartEvents.Add(new PartEvent
            {
                ut = 2068.78, eventType = PartEventType.DeployableExtended, partPersistentId = 955579157,
            });
            var recordings = new List<Recording> { rec };

            // Documents pre-fix behavior: trim SKIPPED because trimUT=2078.78 > EndUT=2070
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(2070, rec.EndUT);
            Assert.Equal(76, rec.Points.Count);
        }

        [Fact]
        public void TrimBoringTail_MultipleTrailingBoringSections()
        {
            // Atmospheric 100-200, SurfaceStationary 200-400, ExoBallistic 400-800
            var rec = new Recording();
            for (int i = 0; i < 5; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 17000 + i * 50 }); // 17000-17200
            for (int i = 1; i <= 30; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 17200 + i * 20 }); // 17220-17800
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 17000, endUT = 17200 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 17200, endUT = 17400 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.ExoBallistic, startUT = 17400, endUT = 17800 });
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings));
            // Last interesting = 17200 (Atmospheric endUT), trim at 17210
            Assert.True(rec.EndUT <= 17210 + 1);
            // ExoBallistic section entirely removed, SurfaceStationary shortened
            Assert.Equal(2, rec.TrackSections.Count);
        }

        [Fact]
        public void TrimBoringTail_CustomBufferSeconds()
        {
            var rec = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary,
                activePointCount: 5, boringPointCount: 60);
            var recordings = new List<Recording> { rec };

            RecordingOptimizer.TrimBoringTail(rec, recordings, bufferSeconds: 5.0);
            // Buffer is 5s instead of 10s, so trim at 17055
            Assert.True(rec.EndUT >= 17050);
            Assert.True(rec.EndUT <= 17055 + 1);
        }

        [Fact]
        public void TrimBoringTail_AllPointsPastTrimUT_ReturnsFalse()
        {
            // Construct a recording where the non-boring section has no points
            // but the boring section has all the points — trimUT falls before first point
            var rec = new Recording();
            // All points are in the boring tail, well past the section boundary
            for (int i = 0; i < 10; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 17500 + i * 50 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.Atmospheric, startUT = 17000, endUT = 17050 });
            rec.TrackSections.Add(new TrackSection
                { environment = SegmentEnvironment.SurfaceStationary, startUT = 17050, endUT = 17950 });
            var recordings = new List<Recording> { rec };

            // lastInteresting=17050, trimUT=17060, but all points are at 17500+
            // keepCount would be 0 (< 2), so returns false
            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(10, rec.Points.Count); // untouched
        }

        // Regression #612: a stable on-rails orbit accumulates jitter from rails /
        // pack-unpack / conic prediction during the boring tail. The previous exact
        // float-equality check on SMA / ecc / inc / LAN / argP rejected the trim on
        // every real recording. With epsilon comparisons the trim now succeeds for
        // jitter inside tolerance and still rejects deltas above tolerance.
        [Fact]
        public void TrimBoringTail_StableOrbitWithRailsJitter_StillTrims()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 120.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            // Tail OrbitSegment matches the terminal shape with realistic stable-orbit
            // jitter: SMA shifted by a few metres, eccentricity by 5e-4, angles by
            // ~0.005 deg. All within the new epsilons (10 m / 1e-3 / 0.01 deg).
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.255,
                eccentricity = 0.0105,
                semiMajorAxis = 800003.5,
                longitudeOfAscendingNode = 120.005,
                argumentOfPeriapsis = 45.005,
            });
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings),
                $"Expected jittered stable orbit to pass epsilon check, got endUT={rec.EndUT}");
            Assert.True(rec.EndUT <= 140);
        }

        // Regression #612 negative case: a real maneuver shifts SMA / ecc / angles
        // by amounts well above the epsilons, and the guard must still reject the trim.
        [Fact]
        public void TrimBoringTail_StableOrbitWithRealManeuver_DoesNotTrim()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 120.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            // Eccentricity delta = 0.05 (50x epsilon) — represents a real circularization
            // burn the recorder hasn't finalized yet. Trim must be skipped.
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.06,
                semiMajorAxis = 800000.0,
                longitudeOfAscendingNode = 120.0,
                argumentOfPeriapsis = 45.0,
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(220, rec.EndUT);
        }

        // Regression #612 follow-up (wraparound). LAN and argP are angular and
        // routinely cross the 0/360 boundary on a stable orbit. Raw Math.Abs(a-b)
        // produced a ~360 deg false mismatch; the OrbitShapeMatchesTerminal helper
        // now uses TrajectoryMath.AngularDeltaDegrees so a tail at LAN=0.002 still
        // matches a terminal at LAN=359.997 (true delta 0.005, well under the
        // 0.01 deg epsilon). Companion test below verifies the helper still rejects
        // a real 1 deg cross-boundary delta.
        [Fact]
        public void TrimBoringTail_LanWrapsAroundZeroBoundary_StillTrims()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 359.997;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.01,
                semiMajorAxis = 800000.0,
                // True wrapped delta = 0.005 deg, below the 0.01 deg angle epsilon.
                // Raw |a-b| = 359.995 would have rejected the trim before the fix.
                longitudeOfAscendingNode = 0.002,
                argumentOfPeriapsis = 45.0,
            });
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings),
                $"Expected wraparound LAN to pass shortest-angle check, got endUT={rec.EndUT}");
            Assert.True(rec.EndUT <= 140);
        }

        [Fact]
        public void TrimBoringTail_ArgPWrapsAroundZeroBoundary_StillTrims()
        {
            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 120.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 0.001;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.01,
                semiMajorAxis = 800000.0,
                longitudeOfAscendingNode = 120.0,
                // True wrapped delta = 0.003 deg, below epsilon. Raw |a-b| = 359.997.
                argumentOfPeriapsis = 359.998,
            });
            var recordings = new List<Recording> { rec };

            Assert.True(RecordingOptimizer.TrimBoringTail(rec, recordings),
                $"Expected wraparound argP to pass shortest-angle check, got endUT={rec.EndUT}");
            Assert.True(rec.EndUT <= 140);
        }

        [Fact]
        public void TrimBoringTail_LanCrossBoundaryRealManeuver_DoesNotTrim()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.RecordingId = "lan-cross-boundary";
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 359.5;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.01,
                semiMajorAxis = 800000.0,
                // True wrapped delta = 1.0 deg, well above the 0.01 deg epsilon —
                // the guard must reject this even though both ends sit near the
                // 0/360 boundary. Pins the wraparound helper against false-pass.
                longitudeOfAscendingNode = 0.5,
                argumentOfPeriapsis = 45.0,
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Equal(220, rec.EndUT);
            // The divergence log line now reports the wrapped delta, not the raw
            // Abs(a-b) (which would have been 359.0).
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("OrbitShapeMatchesTerminal")
                && l.Contains("LAN wrapped delta")
                && l.Contains("lan-cross-boundary"));
        }

        // Regression #612: TrimBoringTail's entry guards used to silently return
        // false; the visible-from-KSP.log skip-reason logging now records WHICH
        // guard rejected.
        [Fact]
        public void TrimBoringTail_NotLeaf_LogsSkipReason()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            // Two-segment chain — rec1 is mid-chain (has a successor), so IsLeafRecording
            // returns false and TrimBoringTail must skip with reason "not-leaf".
            var rec1 = MakeRecordingWithBoringTail(17000, 17050, 17650,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec1.RecordingId = "trim-not-leaf-rec1";
            rec1.ChainId = "chain-trim-test";
            rec1.ChainIndex = 0;
            rec1.ChainBranch = 0;
            var rec2 = new Recording
            {
                RecordingId = "trim-not-leaf-rec2",
                ChainId = "chain-trim-test",
                ChainIndex = 1,
                ChainBranch = 0,
            };
            rec2.Points.Add(new TrajectoryPoint { ut = 17650 });
            rec2.Points.Add(new TrajectoryPoint { ut = 17700 });
            var recordings = new List<Recording> { rec1, rec2 };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec1, recordings));
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TrimBoringTail: skipped (not-leaf)")
                && l.Contains("trim-not-leaf-rec1"));
        }

        [Fact]
        public void TrimBoringTail_TooShort_LogsSkipReason()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            // 25s recording — under the 30s minimum, must skip with "too-short".
            var rec = MakeRecordingWithBoringTail(17000, 17010, 17025,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-too-short";
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TrimBoringTail: skipped (too-short)")
                && l.Contains("trim-too-short"));
        }

        [Fact]
        public void TrimBoringTail_TerminalMismatch_LogsSkipReasonWithDelta()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = MakeRecordingWithBoringTail(100, 130, 220,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic,
                activePointCount: 4, boringPointCount: 6);
            rec.RecordingId = "trim-terminal-mismatch";
            rec.VesselName = "TerminalMismatchProbe";
            rec.TerminalStateValue = TerminalState.Orbiting;
            rec.TerminalOrbitBody = "Kerbin";
            rec.TerminalOrbitInclination = 1.25;
            rec.TerminalOrbitEccentricity = 0.01;
            rec.TerminalOrbitSemiMajorAxis = 800000.0;
            rec.TerminalOrbitLAN = 120.0;
            rec.TerminalOrbitArgumentOfPeriapsis = 45.0;
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 130,
                endUT = 220,
                bodyName = "Kerbin",
                inclination = 1.25,
                eccentricity = 0.06, // delta 0.05, well above 1e-3 epsilon
                semiMajorAxis = 800000.0,
                longitudeOfAscendingNode = 120.0,
                argumentOfPeriapsis = 45.0,
            });
            var recordings = new List<Recording> { rec };

            Assert.False(RecordingOptimizer.TrimBoringTail(rec, recordings));
            // The TrimBoringTail "terminal-mismatch" skip reason fires AND the
            // OrbitShapeMatchesTerminal helper records which field diverged.
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TrimBoringTail: skipped (terminal-mismatch)")
                && l.Contains("trim-terminal-mismatch"));
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("OrbitShapeMatchesTerminal")
                && l.Contains("ecc delta"));
        }

        // Bulk-pass logging contract: when `CommittedListOptimizer.TrimBoringTailsForOptimization`
        // walks every committed recording, it now passes `logSkipReason: false` and
        // aggregates skip categories into a single summary line. Direct callers (and
        // the existing per-recording skip-reason tests above) keep the verbose detail
        // by leaving the default-arg overload alone.
        [Fact]
        public void TrimBoringTailInternal_LogSkipReasonFalse_SuppressesPerRecordingLogAndReportsCategory()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            // Same shape as TrimBoringTail_TooShort_LogsSkipReason above (25s, under
            // the 30s minimum) — but the bulk-mode call must be silent and surface
            // the category through the out parameter instead.
            var rec = MakeRecordingWithBoringTail(17000, 17010, 17025,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-too-short-bulk";
            var recordings = new List<Recording> { rec };

            bool trimmed = RecordingOptimizer.TrimBoringTailInternal(
                rec,
                recordings,
                RecordingOptimizer.DefaultTailBufferSeconds,
                logSkipReason: false,
                skipCategory: out string skipCategory);

            Assert.False(trimmed);
            Assert.Equal("too-short", skipCategory);
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Optimizer]") && l.Contains("TrimBoringTail: skipped"));
        }

        [Fact]
        public void TrimBoringTailInternal_LogSkipReasonTrue_MatchesLegacyPerRecordingLog()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = MakeRecordingWithBoringTail(17000, 17010, 17025,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-too-short-direct";
            var recordings = new List<Recording> { rec };

            bool trimmed = RecordingOptimizer.TrimBoringTailInternal(
                rec,
                recordings,
                RecordingOptimizer.DefaultTailBufferSeconds,
                logSkipReason: true,
                skipCategory: out string skipCategory);

            Assert.False(trimmed);
            Assert.Equal("too-short", skipCategory);
            // Legacy per-recording detail still emitted for direct callers.
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TrimBoringTail: skipped (too-short)")
                && l.Contains("trim-too-short-direct"));
        }

        // Regression for review-pass P2: the bulk-pass log-suppression contract
        // must extend through TailPreservesTerminalSpawnState. Pre-fix, that helper
        // emitted its own `refused trim for unstable terminal` Verbose line when
        // the recording's terminal was Destroyed/Recovered/Boarded — even when the
        // bulk caller passed logSkipReason: false — so a save with many recovered
        // boring-tail leaves still produced one [Optimizer] line per recording
        // per pass. The fix routes the dedicated refusal log through the same
        // logSkipReason flag and surfaces the bucket via skipCategory instead.
        [Fact]
        public void TrimBoringTailInternal_LogSkipReasonFalse_UnstableTerminal_SuppressesRefusalLogAndReportsCategory()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            // Long-enough boring tail that lastInterestingUT + buffer < endUT, so the
            // gate is reached. Destroyed terminal triggers the unstable-terminal
            // carve-out inside TailPreservesTerminalSpawnState.
            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-unstable-bulk";
            rec.VesselName = "DestroyedProbe";
            rec.TerminalStateValue = TerminalState.Destroyed;
            var recordings = new List<Recording> { rec };

            bool trimmed = RecordingOptimizer.TrimBoringTailInternal(
                rec,
                recordings,
                RecordingOptimizer.DefaultTailBufferSeconds,
                logSkipReason: false,
                skipCategory: out string skipCategory);

            Assert.False(trimmed);
            Assert.Equal("unstable-terminal", skipCategory);
            // Bulk path stays silent on per-recording lines (both the
            // TrimBoringTail skip and the TailPreservesTerminalSpawnState refusal).
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Optimizer]") && l.Contains("TrimBoringTail: skipped"));
            Assert.DoesNotContain(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TailPreservesTerminalSpawnState: refused trim for unstable terminal"));
        }

        [Fact]
        public void TrimBoringTailInternal_LogSkipReasonTrue_UnstableTerminal_EmitsDedicatedRefusalLog()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            var rec = MakeRecordingWithBoringTail(17000, 17030, 17630,
                SegmentEnvironment.Atmospheric, SegmentEnvironment.SurfaceStationary);
            rec.RecordingId = "trim-unstable-direct";
            rec.VesselName = "DestroyedProbe";
            rec.TerminalStateValue = TerminalState.Destroyed;
            var recordings = new List<Recording> { rec };

            bool trimmed = RecordingOptimizer.TrimBoringTailInternal(
                rec,
                recordings,
                RecordingOptimizer.DefaultTailBufferSeconds,
                logSkipReason: true,
                skipCategory: out string skipCategory);

            Assert.False(trimmed);
            Assert.Equal("unstable-terminal", skipCategory);
            // Direct-call path surfaces the refusal through the dedicated log line.
            Assert.Contains(logLines, l =>
                l.Contains("[Optimizer]")
                && l.Contains("TailPreservesTerminalSpawnState: refused trim for unstable terminal")
                && l.Contains("trim-unstable-direct"));
        }

        #endregion

        #region RunOptimizationPass -- tree with branch points

        /// <summary>
        /// Simulates a Mun mission: launch (atmo), orbit+transfer (exo), approach, surface.
        /// The main recording has a staging branch point at the end.
        /// After optimizer splits, verifies:
        /// - 4 chain segments from main (atmo, exo, approach, surface) + 1 debris = 5 total
        /// - ChildBranchPointId ends up on the last chain segment (surface)
        /// - BranchPoint.ParentRecordingIds correctly references the last segment
        /// - Chain indices are sequential
        /// - All chain segments are in the tree's Recordings dict
        /// - Debris recording is untouched
        /// </summary>
        [Fact]
        public void RunOptimizationPass_TreeMultiSection_SplitsIntoChainSegments()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            // Main recording: Atmo [17000,17100] -> Exo [17100,17500] -> Approach [17500,17600] -> Surface [17600,17700]
            var main = new Recording { RecordingId = "main_rec", TreeId = "tree_mun" };
            main.Points.Add(new TrajectoryPoint { ut = 17000, altitude = 100, bodyName = "Kerbin" });
            main.Points.Add(new TrajectoryPoint { ut = 17050, altitude = 30000, bodyName = "Kerbin" });
            main.Points.Add(new TrajectoryPoint { ut = 17099, altitude = 69000, bodyName = "Kerbin" });
            main.Points.Add(new TrajectoryPoint { ut = 17100, altitude = 71000, bodyName = "Kerbin" });
            main.Points.Add(new TrajectoryPoint { ut = 17200, altitude = 100000, bodyName = "Kerbin" });
            main.Points.Add(new TrajectoryPoint { ut = 17300, altitude = 200000, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17400, altitude = 50000, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17499, altitude = 31000, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17500, altitude = 29000, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17550, altitude = 10000, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17599, altitude = 100, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17600, altitude = 10, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17650, altitude = 5, bodyName = "Mun" });
            main.Points.Add(new TrajectoryPoint { ut = 17700, altitude = 5, bodyName = "Mun" });

            main.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Atmospheric, startUT = 17000, endUT = 17100,
                frames = new List<TrajectoryPoint>()
            });
            main.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, startUT = 17100, endUT = 17500,
                frames = new List<TrajectoryPoint>()
            });
            main.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Approach, startUT = 17500, endUT = 17600,
                frames = new List<TrajectoryPoint>()
            });
            main.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, startUT = 17600, endUT = 17700,
                frames = new List<TrajectoryPoint>()
            });

            main.ChildBranchPointId = "bp_staging";

            var bp = new BranchPoint
            {
                Id = "bp_staging",
                UT = 17700,
                Type = BranchPointType.JointBreak,
                ParentRecordingIds = new List<string> { "main_rec" },
                ChildRecordingIds = new List<string> { "main_continuation", "debris_rec" }
            };

            // Debris recording (booster) -- single environment, won't be split
            var debris = new Recording
            {
                RecordingId = "debris_rec",
                TreeId = "tree_mun",
                IsDebris = true,
                ParentBranchPointId = "bp_staging",
                VesselName = "Booster"
            };
            debris.Points.Add(new TrajectoryPoint { ut = 17200, altitude = 100000, bodyName = "Kerbin" });
            debris.Points.Add(new TrajectoryPoint { ut = 17300, altitude = 50000, bodyName = "Kerbin" });
            debris.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, startUT = 17200, endUT = 17300,
                frames = new List<TrajectoryPoint>()
            });

            var tree = new RecordingTree
            {
                Id = "tree_mun",
                TreeName = "Mun Mission",
                RootRecordingId = "main_rec",
                BranchPoints = new List<BranchPoint> { bp },
                Recordings = new System.Collections.Generic.Dictionary<string, Recording>
                {
                    { "main_rec", main },
                    { "debris_rec", debris }
                }
            };
            RecordingStore.CommittedTrees.Add(tree);

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(main);
            RecordingStore.AddRecordingWithTreeForTesting(debris);

            CommittedListOptimizer.RunOptimizationPass();

            // 4 chain segments from main + 1 debris = 5 recordings
            Assert.Equal(5, recordings.Count);
            Assert.Equal(5, tree.Recordings.Count);

            // All chain segments should have TreeId set and share a ChainId
            var chainMembers = recordings.Where(r => r.RecordingId == "main_rec" || r.ChainId == main.ChainId).ToList();
            Assert.Equal(4, chainMembers.Count);
            chainMembers.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            for (int i = 0; i < chainMembers.Count; i++)
            {
                Assert.Equal("tree_mun", chainMembers[i].TreeId);
                Assert.Equal(i, chainMembers[i].ChainIndex);
            }

            // ChildBranchPointId should be on the last chain segment only
            for (int i = 0; i < chainMembers.Count - 1; i++)
                Assert.Null(chainMembers[i].ChildBranchPointId);
            Assert.Equal("bp_staging", chainMembers[chainMembers.Count - 1].ChildBranchPointId);

            // BP.ParentRecordingIds should reference the last chain segment
            Assert.Contains(chainMembers[chainMembers.Count - 1].RecordingId, bp.ParentRecordingIds);

            // Debris recording unchanged
            var debrisResult = recordings.FirstOrDefault(r => r.RecordingId == "debris_rec");
            Assert.NotNull(debrisResult);
            Assert.True(debrisResult.IsDebris);
            Assert.Equal("bp_staging", debrisResult.ParentBranchPointId);

            RecordingStore.ResetForTesting();
        }

        [Fact]
        public void RunOptimizationPass_MultiStageTree_SplitsChildBranchesAndPreservesBranchTopology()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                var rover = new Recording
                {
                    RecordingId = "root_rover",
                    TreeId = "tree_multistage",
                    VesselName = "Rover",
                    VesselPersistentId = 1001,
                    ChildBranchPointId = "bp_launch"
                };
                rover.Points.Add(new TrajectoryPoint { ut = 0, altitude = 0, bodyName = "Kerbin" });
                rover.Points.Add(new TrajectoryPoint { ut = 10, altitude = 0, bodyName = "Kerbin" });
                rover.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceMobile,
                    startUT = 0,
                    endUT = 10,
                    frames = new List<TrajectoryPoint>()
                });

                var roverContinuation = new Recording
                {
                    RecordingId = "rover_cont",
                    TreeId = "tree_multistage",
                    VesselName = "Rover",
                    VesselPersistentId = 1001,
                    ParentBranchPointId = "bp_launch"
                };
                roverContinuation.Points.Add(new TrajectoryPoint { ut = 10, altitude = 0, bodyName = "Kerbin" });
                roverContinuation.Points.Add(new TrajectoryPoint { ut = 20, altitude = 0, bodyName = "Kerbin" });
                roverContinuation.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceStationary,
                    startUT = 10,
                    endUT = 20,
                    frames = new List<TrajectoryPoint>()
                });

                var rocket = MakeRecordingWithSections(100, 300, 600,
                    SegmentEnvironment.Atmospheric, SegmentEnvironment.ExoBallistic);
                rocket.RecordingId = "rocket";
                rocket.TreeId = "tree_multistage";
                rocket.VesselName = "Rocket";
                rocket.VesselPersistentId = 2002;
                rocket.ParentBranchPointId = "bp_launch";
                rocket.ChildBranchPointId = "bp_sep";

                var transferStage = new Recording
                {
                    RecordingId = "transfer_stage",
                    TreeId = "tree_multistage",
                    VesselName = "Transfer Stage",
                    VesselPersistentId = 3003,
                    ParentBranchPointId = "bp_sep",
                    TerminalStateValue = TerminalState.Destroyed
                };
                transferStage.Points.Add(new TrajectoryPoint { ut = 600, altitude = 90000, bodyName = "Kerbin" });
                transferStage.Points.Add(new TrajectoryPoint { ut = 700, altitude = 80000, bodyName = "Kerbin" });
                transferStage.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.ExoBallistic,
                    startUT = 600,
                    endUT = 700,
                    frames = new List<TrajectoryPoint>()
                });

                var capsule = MakeRecordingWith3Sections(
                    600, 860, 1040, 1200,
                    SegmentEnvironment.ExoBallistic,
                    SegmentEnvironment.Atmospheric,
                    SegmentEnvironment.SurfaceStationary,
                    body1: "Kerbin",
                    body2: "Kerbin",
                    body3: "Kerbin");
                capsule.RecordingId = "capsule";
                capsule.TreeId = "tree_multistage";
                capsule.VesselName = "Capsule";
                capsule.VesselPersistentId = 4004;
                capsule.ParentBranchPointId = "bp_sep";
                capsule.ChildBranchPointId = "bp_dock";

                var stationMerged = new Recording
                {
                    RecordingId = "station_merged",
                    TreeId = "tree_multistage",
                    VesselName = "Station",
                    VesselPersistentId = 5005,
                    ParentBranchPointId = "bp_dock"
                };
                stationMerged.Points.Add(new TrajectoryPoint { ut = 1200, altitude = 0, bodyName = "Kerbin" });
                stationMerged.Points.Add(new TrajectoryPoint { ut = 1260, altitude = 0, bodyName = "Kerbin" });
                stationMerged.TrackSections.Add(new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceStationary,
                    startUT = 1200,
                    endUT = 1260,
                    frames = new List<TrajectoryPoint>()
                });

                var launchBp = new BranchPoint
                {
                    Id = "bp_launch",
                    UT = 10,
                    Type = BranchPointType.Launch,
                    ParentRecordingIds = new List<string> { "root_rover" },
                    ChildRecordingIds = new List<string> { "rover_cont", "rocket" }
                };
                var sepBp = new BranchPoint
                {
                    Id = "bp_sep",
                    UT = 600,
                    Type = BranchPointType.JointBreak,
                    ParentRecordingIds = new List<string> { "rocket" },
                    ChildRecordingIds = new List<string> { "transfer_stage", "capsule" }
                };
                var dockBp = new BranchPoint
                {
                    Id = "bp_dock",
                    UT = 1200,
                    Type = BranchPointType.Dock,
                    ParentRecordingIds = new List<string> { "capsule" },
                    ChildRecordingIds = new List<string> { "station_merged" },
                    TargetVesselPersistentId = 5005
                };
                var tree = new RecordingTree
                {
                    Id = "tree_multistage",
                    TreeName = "Multistage Optimizer Tree",
                    RootRecordingId = "root_rover",
                    BranchPoints = new List<BranchPoint> { launchBp, sepBp, dockBp },
                    Recordings = new Dictionary<string, Recording>
                    {
                        { "root_rover", rover },
                        { "rover_cont", roverContinuation },
                        { "rocket", rocket },
                        { "transfer_stage", transferStage },
                        { "capsule", capsule },
                        { "station_merged", stationMerged }
                    }
                };
                RecordingStore.CommittedTrees.Add(tree);

                var recordings = RecordingStore.CommittedRecordings;
                RecordingStore.AddRecordingWithTreeForTesting(rover);
                RecordingStore.AddRecordingWithTreeForTesting(roverContinuation);
                RecordingStore.AddRecordingWithTreeForTesting(rocket);
                RecordingStore.AddRecordingWithTreeForTesting(transferStage);
                RecordingStore.AddRecordingWithTreeForTesting(capsule);
                RecordingStore.AddRecordingWithTreeForTesting(stationMerged);

                CommittedListOptimizer.RunOptimizationPass();

                Assert.Equal(9, recordings.Count);
                Assert.Equal(9, tree.Recordings.Count);

                var rocketHead = recordings.Single(r => r.RecordingId == "rocket");
                Assert.False(string.IsNullOrEmpty(rocketHead.ChainId));
                var rocketSegments = recordings
                    .Where(r => !string.IsNullOrEmpty(r.ChainId) && r.ChainId == rocketHead.ChainId)
                    .OrderBy(r => r.StartUT)
                    .ToList();
                Assert.Equal(2, rocketSegments.Count);
                Assert.Equal("bp_launch", rocketSegments[0].ParentBranchPointId);
                Assert.Null(rocketSegments[0].ChildBranchPointId);
                Assert.Equal("bp_sep", rocketSegments[1].ChildBranchPointId);
                for (int i = 0; i < rocketSegments.Count; i++)
                    Assert.Equal(i, rocketSegments[i].ChainIndex);

                var capsuleHead = recordings.Single(r => r.RecordingId == "capsule");
                Assert.False(string.IsNullOrEmpty(capsuleHead.ChainId));
                var capsuleSegments = recordings
                    .Where(r => !string.IsNullOrEmpty(r.ChainId) && r.ChainId == capsuleHead.ChainId)
                    .OrderBy(r => r.StartUT)
                    .ToList();
                Assert.Equal(3, capsuleSegments.Count);
                Assert.NotEqual(rocketHead.ChainId, capsuleHead.ChainId);
                Assert.Equal("bp_sep", capsuleSegments[0].ParentBranchPointId);
                Assert.Null(capsuleSegments[0].ChildBranchPointId);
                Assert.Null(capsuleSegments[1].ChildBranchPointId);
                Assert.Equal("bp_dock", capsuleSegments[2].ChildBranchPointId);
                for (int i = 0; i < capsuleSegments.Count; i++)
                    Assert.Equal(i, capsuleSegments[i].ChainIndex);

                Assert.Equal(new[] { rocketSegments[1].RecordingId }, sepBp.ParentRecordingIds);
                Assert.Equal(new[] { capsuleSegments[2].RecordingId }, dockBp.ParentRecordingIds);
                // Upstream child ids stay on the original head segment; chain traversal follows ChainId for split tails.
                Assert.Equal(new[] { "rover_cont", "rocket" }, launchBp.ChildRecordingIds);
                Assert.Equal(new[] { "transfer_stage", "capsule" }, sepBp.ChildRecordingIds);
                Assert.Equal(new[] { "station_merged" }, dockBp.ChildRecordingIds);

                foreach (var segment in rocketSegments.Concat(capsuleSegments))
                    Assert.True(tree.Recordings.ContainsKey(segment.RecordingId), segment.RecordingId);

                var lineagePids = GhostChainWalker.GetRootLineageVesselPids(tree);
                Assert.Contains((uint)1001, lineagePids);
                Assert.Contains((uint)2002, lineagePids);
                Assert.Contains((uint)3003, lineagePids);
                Assert.Contains((uint)4004, lineagePids);
                Assert.Contains((uint)5005, lineagePids);

                var chains = GhostChainWalker.ComputeAllGhostChains(
                    new List<RecordingTree> { tree }, rewindUT: 0);
                var dockChain = GhostChainWalker.FindChainForVessel(chains, 5005);
                Assert.NotNull(dockChain);
                Assert.Equal((uint)5005, dockChain.OriginalVesselPid);
                Assert.Single(dockChain.Links);
                Assert.Equal(capsuleSegments[2].RecordingId, dockChain.Links[0].recordingId);
                Assert.Equal("bp_dock", dockChain.Links[0].branchPointId);
                Assert.Equal("station_merged", dockChain.TipRecordingId);
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        /// <summary>
        /// Verifies that the all-boring leaf trim works end-to-end through RunOptimizationPass.
        /// After splitting Approach from Surface, the Surface leaf (all SurfaceStationary)
        /// should be trimmed to a minimal window.
        /// </summary>
        [Fact]
        public void RunOptimizationPass_AllBoringLeaf_TrimmedToMinimalWindow()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            // Recording: Approach [17000,17030] -> SurfaceStationary [17030,17200]
            var rec = new Recording { RecordingId = "approach_surface" };
            rec.Points.Add(new TrajectoryPoint { ut = 17000, altitude = 20000, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = 17015, altitude = 10000, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = 17029, altitude = 100, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = 17030, altitude = 5, bodyName = "Mun" });
            // Long boring tail: 170 seconds of sitting on the surface
            for (int i = 1; i <= 17; i++)
                rec.Points.Add(new TrajectoryPoint { ut = 17030 + i * 10, altitude = 5, bodyName = "Mun" });

            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.Approach, startUT = 17000, endUT = 17030,
                frames = new List<TrajectoryPoint>()
            });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, startUT = 17030, endUT = 17200,
                frames = new List<TrajectoryPoint>()
            });

            var recordings = RecordingStore.CommittedRecordings;
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            CommittedListOptimizer.RunOptimizationPass();

            // Should split into 2: Approach + Surface
            Assert.Equal(2, recordings.Count);
            var approach = recordings[0];
            var surface = recordings[1];
            Assert.Equal("approach", approach.SegmentPhase);
            Assert.Equal("surface", surface.SegmentPhase);

            // Surface leaf is all-boring -> trimmed to Points[1].ut + buffer.
            // After split, surface points start at 17030 with 10s spacing,
            // so Points[1]=17040, trimUT=17050. Significantly shorter than original 170s.
            Assert.True(surface.EndUT < 17100,
                $"Surface EndUT {surface.EndUT} should be trimmed well below original 17200");

            RecordingStore.ResetForTesting();
        }

        #endregion

        #region SplitAtSection — EVA field propagation

        [Fact]
        public void SplitAtSection_PropagatesEvaCrewName()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.SurfaceMobile, SegmentEnvironment.Atmospheric);
            rec.EvaCrewName = "Bill Kerman";
            rec.ParentRecordingId = "parent-abc";
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Equal("Bill Kerman", rec.EvaCrewName);
            Assert.Equal("Bill Kerman", second.EvaCrewName);
            Assert.Equal("parent-abc", rec.ParentRecordingId);
            Assert.Equal("parent-abc", second.ParentRecordingId);
        }

        [Fact]
        public void SplitAtSection_NullEvaFieldsStayNull()
        {
            var rec = MakeRecordingWithSections(17000, 17030, 17060,
                SegmentEnvironment.SurfaceMobile, SegmentEnvironment.Atmospheric);
            var second = RecordingOptimizer.SplitAtSection(rec, 1);

            Assert.Null(rec.EvaCrewName);
            Assert.Null(second.EvaCrewName);
            Assert.Null(rec.ParentRecordingId);
            Assert.Null(second.ParentRecordingId);
        }

        #endregion

        #region Relative Absolute Shadow Optimizer Trims

        [Fact]
        public void TrimBoringTailPayload_RelativeSection_TrimsBodyFixedPrimaryFrames()
        {
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative,
                environment = SegmentEnvironment.ExoBallistic,
                startUT = 10,
                endUT = 40,
                frames = new List<TrajectoryPoint>
                {
                    PointAt(10),
                    PointAt(20),
                    PointAt(30),
                    PointAt(40),
                },
                bodyFixedFrames = new List<TrajectoryPoint>
                {
                    PointAt(10, 100),
                    PointAt(20, 200),
                    PointAt(30, 300),
                    PointAt(40, 400),
                },
            };
            MethodInfo method = typeof(RecordingOptimizer).GetMethod(
                "TryTrimTrackSectionPayload",
                BindingFlags.NonPublic | BindingFlags.Static);

            object[] args = { section, 25.0 };
            bool trimmed = (bool)method.Invoke(null, args);
            section = (TrackSection)args[0];

            Assert.True(trimmed);
            Assert.Equal(new[] { 10.0, 20.0 }, section.frames.Select(p => p.ut).ToArray());
            Assert.Equal(new[] { 10.0, 20.0 }, section.bodyFixedFrames.Select(p => p.ut).ToArray());
            Assert.Equal(20, section.endUT);
        }

        [Fact]
        public void TrimOverlappingSectionFrames_RelativeSection_TrimsBodyFixedPrimaryFrames()
        {
            var sections = new List<TrackSection>
            {
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute,
                    environment = SegmentEnvironment.Atmospheric,
                    startUT = 10,
                    endUT = 20,
                    frames = new List<TrajectoryPoint>
                    {
                        PointAt(10),
                        PointAt(20),
                    },
                },
                new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative,
                    environment = SegmentEnvironment.ExoBallistic,
                    startUT = 15,
                    endUT = 30,
                    frames = new List<TrajectoryPoint>
                    {
                        PointAt(15),
                        PointAt(21),
                        PointAt(30),
                    },
                    bodyFixedFrames = new List<TrajectoryPoint>
                    {
                        PointAt(15, 150),
                        PointAt(21, 210),
                        PointAt(30, 300),
                    },
                },
            };
            MethodInfo method = typeof(RecordingOptimizer).GetMethod(
                "TrimOverlappingSectionFrames",
                BindingFlags.NonPublic | BindingFlags.Static);

            method.Invoke(null, new object[] { sections });

            Assert.Equal(new[] { 21.0, 30.0 }, sections[1].frames.Select(p => p.ut).ToArray());
            Assert.Equal(new[] { 21.0, 30.0 }, sections[1].bodyFixedFrames.Select(p => p.ut).ToArray());
            Assert.Equal(21, sections[1].startUT);
            Assert.Equal(30, sections[1].endUT);
        }

        #endregion

        #region Persistence-based split predicate (Phase 2, plan §3 / §3.1)

        // Helper: build a Recording from a list of (env, duration_seconds, body, isBoundarySeam)
        // tuples. Sections start at startUT and run consecutively. Each section has 2 frames
        // (start, end) so CanAutoSplitIgnoringGhostTriggers's >= 5s half check passes when the
        // halves themselves are ≥ 5s.
        private static Recording MakePersistenceRecording(
            string recordingId,
            double startUT,
            params (SegmentEnvironment env, double duration, string body, bool isSeam)[] sections)
        {
            var rec = new Recording { RecordingId = recordingId };
            double cur = startUT;
            for (int i = 0; i < sections.Length; i++)
            {
                var (env, duration, body, isSeam) = sections[i];
                double sectionStart = cur;
                double sectionEnd = cur + duration;
                rec.Points.Add(new TrajectoryPoint { ut = sectionStart, altitude = 50000, bodyName = body });
                rec.Points.Add(new TrajectoryPoint { ut = sectionEnd, altitude = 50000, bodyName = body });
                rec.TrackSections.Add(new TrackSection
                {
                    environment = env,
                    referenceFrame = ReferenceFrame.Absolute,
                    source = TrackSectionSource.Active,
                    startUT = sectionStart,
                    endUT = sectionEnd,
                    sampleRateHz = 10f,
                    frames = new List<TrajectoryPoint>
                    {
                        new TrajectoryPoint { ut = sectionStart, altitude = 50000, bodyName = body },
                        new TrajectoryPoint { ut = sectionEnd, altitude = 50000, bodyName = body },
                    },
                    checkpoints = new List<OrbitSegment>(),
                    isBoundarySeam = isSeam,
                });
                cur = sectionEnd;
            }
            return rec;
        }

        // Convenience overload: same body throughout, no seam flags set.
        private static Recording MakePersistenceRecording(
            string recordingId,
            double startUT,
            params (SegmentEnvironment env, double duration)[] sections)
        {
            var withBody = sections
                .Select(s => (s.env, s.duration, "Kerbin", false))
                .ToArray();
            return MakePersistenceRecording(recordingId, startUT, withBody);
        }

        private static List<Recording> SingleRec(Recording rec) => new List<Recording> { rec };

        // Test #1: Real ascent (Atmo[long], Exo[long]) splits at the env-class boundary.
        // Guards the "engine-off coast through 70 km" regression that PR #625 caused.
        [Fact]
        public void Persistence_AscentLongAtmoLongExo_Splits()
        {
            var rec = MakePersistenceRecording("ascent-long-atmo-long-exo", 17000,
                (SegmentEnvironment.SurfaceStationary, 30),
                (SegmentEnvironment.Atmospheric, 300),
                (SegmentEnvironment.ExoBallistic, 600));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));

            // Optimizer returns one candidate per pass (break after first), so we just check
            // a candidate IS produced. The Surface boundary at s=1 is reached first: this
            // recording carries no launch-site start (no LaunchSiteName, no Prelaunch
            // StartSituation), so its leading Surface run is an ordinary landed start and
            // still splits. A pad launch keeps that run with the ascent (owner ruling
            // 2026-10-07); its twin is OptimizerLaunchSiteLeadingRunTests
            // .PadLaunch_LongPadRun_FirstCandidateIsTheAtmosphereExit.
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        // Test #2: Passive deorbit reentry — Exo→Atmo→Surface. Both env-class boundaries split.
        // Guards the passive-deorbit regression from PR #625.
        [Fact]
        public void Persistence_DeorbitLongExoMediumAtmoLongSurface_Splits()
        {
            var rec = MakePersistenceRecording("deorbit-passive-coast", 17000,
                (SegmentEnvironment.ExoBallistic, 1800),
                (SegmentEnvironment.Atmospheric, 200),
                (SegmentEnvironment.SurfaceMobile, 60));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]); // Exo→Atmo splits first (forward bracket would
                                                  // need next-class neighbour to be Exo, but it's
                                                  // Surface — so no graze, splits).
        }

        // Test #3: S16 chain-explosion case — eccentric Pe grazing produces N atmo dips.
        // All boundaries suppress via clause A or B.
        [Fact]
        public void Persistence_EccentricGrazing_4Crossings_AllSuppress()
        {
            var rec = MakePersistenceRecording("eccentric-grazing", 17000,
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.Atmospheric, 40),
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.Atmospheric, 40),
                (SegmentEnvironment.ExoBallistic, 1500));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #4: Single aerobrake pass (Exo → brief Atmo → Exo) stays as one segment.
        [Fact]
        public void Persistence_AerobrakeSinglePass_BothBoundariesSuppress()
        {
            var rec = MakePersistenceRecording("aerobrake-single-pass", 17000,
                (SegmentEnvironment.ExoBallistic, 1000),
                (SegmentEnvironment.Atmospheric, 60),
                (SegmentEnvironment.ExoBallistic, 1000));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #5: Karman-line tourist hop (Surface → Atmo → brief Exo → Atmo → Surface).
        // The Exo above 70 km is brief and bracketed by Atmo on both sides — the two Exo
        // boundaries suppress; the two Surface boundaries always split.
        [Fact]
        public void Persistence_KarmanLineHop_ExoBracketed_SuppressesExoSplits()
        {
            var rec = MakePersistenceRecording("karman-hop", 17000,
                (SegmentEnvironment.SurfaceStationary, 30),
                (SegmentEnvironment.Atmospheric, 300),
                (SegmentEnvironment.ExoBallistic, 40),
                (SegmentEnvironment.Atmospheric, 200),
                (SegmentEnvironment.SurfaceMobile, 60));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            // First candidate produced is at s=1 (Surface→Atmo, always splits). Don't assert
            // the count beyond ≥1 since the loop breaks after the first add per pass.
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);

            // After splitting at s=1, the optimizer would re-scan. We assert here that the
            // brief-Exo boundaries (s=2 and s=3) IsGrazePattern correctly suppresses.
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 2, out var fwdReason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.SuppressedGrazeForward, fwdReason);
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 3, out var bwdReason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.SuppressedGrazeBackward, bwdReason);
        }

        // Test #6: Real suborbital arc with sustained apogee — Atmo[long] → Exo[300s] → Atmo[long]
        // → Surface. With K=120, Exo is sustained (300>K), all env-class boundaries split.
        [Fact]
        public void Persistence_RealSuborbitalArc_LongApogee_AllSplit()
        {
            var rec = MakePersistenceRecording("suborbital-sustained", 17000,
                (SegmentEnvironment.SurfaceStationary, 30),
                (SegmentEnvironment.Atmospheric, 300),
                (SegmentEnvironment.ExoBallistic, 300),
                (SegmentEnvironment.Atmospheric, 200),
                (SegmentEnvironment.SurfaceMobile, 60));

            // Each Atmo↔Exo boundary persists (Exo run is 300s > K=120s). Verify
            // IsGrazePattern returns false for both.
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 2, out _));
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 3, out _));
        }

        // Test #7: Producer-C boundary seam — `Loaded[long, Exo], Absolute[1 frame, Atmo, seam=true]`.
        // Seam short-circuit at step 1 of §3 ordering — boundary is not a candidate.
        [Fact]
        public void Persistence_BoundarySeam_NotASplitCandidate()
        {
            var rec = MakePersistenceRecording("producer-c-seam", 17000,
                (SegmentEnvironment.ExoBallistic, 1500, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 0.0, "Kerbin", true)); // brief seam-flagged

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #8: Symmetric variant — the *previous* section has isBoundarySeam=true.
        // Hard step-1 short-circuit fires regardless of which side carries the flag.
        [Fact]
        public void Persistence_BoundarySeamFlagOnEitherSide_NotASplitCandidate()
        {
            var rec = MakePersistenceRecording("seam-prev-side", 17000,
                (SegmentEnvironment.ExoBallistic, 0.0, "Kerbin", true), // brief seam-flagged
                (SegmentEnvironment.Atmospheric, 1500, "Kerbin", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #9: ExoPropulsive S3 short-circuit — `Atmo[300], ExoPropulsive[600]` always splits
        // regardless of persistence predicate. Engine-firing-at-the-crossing is gameplay-meaningful.
        [Fact]
        public void Persistence_ExoPropulsiveAtCrossing_AlwaysSplits_RegressionOfS3()
        {
            var rec = MakePersistenceRecording("exo-propulsive-crossing", 17000,
                (SegmentEnvironment.Atmospheric, 300),
                (SegmentEnvironment.ExoPropulsive, 600));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        // Test #10: Kerbin ExoBallistic -> Mun ExoBallistic. Coasting body changes
        // stay cohesive so transfer coasts remain one loopable recording; the UI surfaces
        // the body path instead.
        [Fact]
        public void Persistence_BodyChange_ExoBallisticCoast_StaysCohesive()
        {
            var rec = MakePersistenceRecording("body-change-same-class", 17000,
                (SegmentEnvironment.ExoBallistic, 600, "Kerbin", false),
                (SegmentEnvironment.ExoBallistic, 600, "Mun", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #11: A cross-body ExoPropulsive boundary remains split-worthy. The
        // cohesive-transfer rule only applies to ballistic/coasting Exo transitions.
        [Fact]
        public void Persistence_BodyChange_ExoPropulsiveCrossing_Splits()
        {
            var rec = MakePersistenceRecording("body-change-exo-propulsive", 17000,
                (SegmentEnvironment.ExoBallistic, 600, "Kerbin", false),
                (SegmentEnvironment.ExoPropulsive, 600, "Mun", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        // Test #12: Body change AND env-class change with no bracket still splits through
        // the environment boundary.
        [Fact]
        public void Persistence_BodyChange_AndClassChange_NoBracket_Splits()
        {
            var rec = MakePersistenceRecording("body-change-class-change", 17000,
                (SegmentEnvironment.ExoBallistic, 600, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 600, "Mun", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        // Test #13: Mun grazing — Approach↔Exo goes through the same persistence predicate as
        // Atmo↔Exo (eccentric Mun grazing case is structurally identical to atmo grazing).
        [Fact]
        public void Persistence_ApproachExoGrazing_BothSuppress()
        {
            var rec = MakePersistenceRecording("mun-approach-grazing", 17000,
                (SegmentEnvironment.ExoBallistic, 1000, "Mun", false),
                (SegmentEnvironment.Approach, 40, "Mun", false),
                (SegmentEnvironment.ExoBallistic, 1000, "Mun", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #14: Mun Approach→Surface always splits (Surface bucket bypasses the persistence
        // predicate — gated upstream by Vessel.Situations).
        [Fact]
        public void Persistence_ApproachToSurface_AlwaysSplits()
        {
            var rec = MakePersistenceRecording("mun-approach-landing", 17000,
                (SegmentEnvironment.Approach, 60, "Mun", false),
                (SegmentEnvironment.SurfaceStationary, 600, "Mun", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void Persistence_SurfaceAtmoSurfaceTouchdownGraze_SuppressesAndLogsSurfaceCounters()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                var rec = MakePersistenceRecording("surface-touchdown-graze", 681.46,
                    (SegmentEnvironment.SurfaceMobile, 1.78, "Kerbin", false),
                    (SegmentEnvironment.Atmospheric, 10.48, "Kerbin", false),
                    (SegmentEnvironment.Atmospheric, 2.08, "Kerbin", false),
                    (SegmentEnvironment.SurfaceMobile, 4.30, "Kerbin", false),
                    (SegmentEnvironment.SurfaceStationary, 7.56, "Kerbin", false));

                Assert.True(RecordingOptimizer.IsSurfaceGrazePattern(
                    rec, 1, out var forwardReason));
                Assert.Equal(
                    RecordingOptimizer.SplitBoundaryReason.SuppressedSurfaceGrazeForward,
                    forwardReason);
                Assert.True(RecordingOptimizer.IsSurfaceGrazePattern(
                    rec, 3, out var backwardReason));
                Assert.Equal(
                    RecordingOptimizer.SplitBoundaryReason.SuppressedSurfaceGrazeBackward,
                    backwardReason);

                var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));

                Assert.Empty(candidates);
                Assert.Contains(logLines, l =>
                    l.Contains("[Optimizer]") &&
                    l.Contains("Split summary:") &&
                    l.Contains("rec=surface-touchdown-graze") &&
                    l.Contains("surfaceGrazeForward=1") &&
                    l.Contains("surfaceGrazeBackward=1"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        [Fact]
        public void Persistence_SurfaceAtmoSurface_LongAtmoRunStillSplits()
        {
            var rec = MakePersistenceRecording("surface-long-atmo-surface", 17000,
                (SegmentEnvironment.SurfaceStationary, 30, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, RecordingOptimizer.BriefSectionMaxSeconds + 1.0, "Kerbin", false),
                (SegmentEnvironment.SurfaceMobile, 60, "Kerbin", false));

            Assert.False(RecordingOptimizer.IsSurfaceGrazePattern(rec, 1, out _));
            Assert.False(RecordingOptimizer.IsSurfaceGrazePattern(rec, 2, out _));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void Persistence_SurfaceBodyChange_RemainsHardSplit()
        {
            var rec = MakePersistenceRecording("surface-body-change", 17000,
                (SegmentEnvironment.SurfaceStationary, 600, "Kerbin", false),
                (SegmentEnvironment.SurfaceMobile, 600, "Mun", false));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void Persistence_ReentryExoAtmoSurfaceEndingInSurface_StillSplits()
        {
            var rec = MakePersistenceRecording("reentry-exo-atmo-surface", 17000,
                (SegmentEnvironment.ExoBallistic, 1800, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 80, "Kerbin", false),
                (SegmentEnvironment.SurfaceMobile, 60, "Kerbin", false));

            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 1, out _));
            Assert.False(RecordingOptimizer.IsSurfaceGrazePattern(rec, 2, out _));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        [Fact]
        public void Persistence_SurfaceApproachSurfaceGraze_Suppresses()
        {
            var rec = MakePersistenceRecording("surface-approach-surface-graze", 17000,
                (SegmentEnvironment.SurfaceStationary, 60, "Mun", false),
                (SegmentEnvironment.Approach, 40, "Mun", false),
                (SegmentEnvironment.SurfaceMobile, 60, "Mun", false));

            Assert.True(RecordingOptimizer.IsSurfaceGrazePattern(
                rec, 1, out var forwardReason));
            Assert.Equal(
                RecordingOptimizer.SplitBoundaryReason.SuppressedSurfaceGrazeForward,
                forwardReason);
            Assert.True(RecordingOptimizer.IsSurfaceGrazePattern(
                rec, 2, out var backwardReason));
            Assert.Equal(
                RecordingOptimizer.SplitBoundaryReason.SuppressedSurfaceGrazeBackward,
                backwardReason);

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #14: End of recording — `Exo[1500], Atmo[40, EOR]`. Only 2 sections, recording
        // ends in Atmo. The forward walk reaches sections.Count without finding a different-class
        // bracket. Falls through to split (conservative §3.3 default).
        [Fact]
        public void Persistence_EndOfRecording_BriefNextNoFollowup_Splits()
        {
            var rec = MakePersistenceRecording("eor-brief-atmo", 17000,
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.Atmospheric, 40));

            // s=1 (only env-class boundary): IsGrazePattern returns false (no forward bracket
            // because s+1 doesn't exist; backward needs prev brief but prev is 1500s).
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 1, out _));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
            Assert.Equal((0, 1), candidates[0]);
        }

        // Test #15: Same shape as #14 but with isBoundarySeam=true on the brief Atmo. Seam
        // short-circuit at §3 step 1 overrides the §3.3 fallback, no split.
        [Fact]
        public void Persistence_EndOfRecording_BriefNextWithSeamFlag_Suppressed()
        {
            var rec = MakePersistenceRecording("eor-brief-atmo-seam", 17000,
                (SegmentEnvironment.ExoBallistic, 1500, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 40, "Kerbin", true)); // seam-flagged EOR

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #16: Minimal recording with boundary at index 1 — no s-2 lookup possible. Clause
        // (B) cannot fire. Tests array-index safety on the smallest realistic input.
        [Fact]
        public void Persistence_BoundaryAtIndexOne_NoBackwardLookup_DoesntCrash()
        {
            var rec = MakePersistenceRecording("boundary-at-index-one", 17000,
                (SegmentEnvironment.Atmospheric, 300),
                (SegmentEnvironment.ExoBallistic, 600));

            // Both sections long → no bracket either side. Splits.
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 1, out _));
            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
        }

        // Test #16b: Minimal recording with boundary at index 1 AND brief prev. Exercises the
        // `bracketIdx >= 0` array-index guard in clause (B) when the brief-prev cumulative-
        // duration check would otherwise pass. The walk's `prevRunStartIdx - 1 >= 0` precondition
        // is what prevents an out-of-bounds read at sections[-1]. Falls through to split.
        // Complements test #16, which exercised the long-prev path; this one exercises the
        // brief-prev path on the same edge.
        [Fact]
        public void Persistence_BoundaryAtIndexOne_BriefPrev_DoesntCrash_Splits()
        {
            var rec = MakePersistenceRecording("boundary-at-index-one-brief-prev", 17000,
                (SegmentEnvironment.Atmospheric, 40),  // brief prev — would be eligible for clause (B)
                (SegmentEnvironment.ExoBallistic, 40)); // brief next — would be eligible for clause (A)

            // Forward bracket: nextRunEndIdx=1, walk forward (s+1=2 >= count=2), no walk; cumDur=40<K
            // but forwardBracketIdx=2 NOT < count=2, so no fire.
            // Backward bracket: prevRunStartIdx=0, walk back (-1 < 0), no walk; cumDur=40<K
            // but backwardBracketIdx=-1 NOT >= 0, so no fire.
            // Both index guards fire correctly. Falls through to split.
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 1, out var reason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.PersistedPhaseChange, reason);

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates);
        }

        // Test #17: Minimum-duration brief section — single 0.4 s middle Atmo bracketed by long
        // same-class neighbours. Predicate suppresses via collapse-walk clause A or B (the single
        // brief section IS the entire run). Defensive sanity check that very short sections do
        // not break the algorithm.
        [Fact]
        public void Persistence_BriefSectionWithMinimalDuration_Suppresses()
        {
            var rec = MakePersistenceRecording("minimal-duration-brief", 17000,
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.Atmospheric, 0.4),
                (SegmentEnvironment.ExoBallistic, 1500));

            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 1, out _));
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 2, out _));
            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #18: Vessel-switch / source-change forced break inside a graze. Two adjacent
        // same-`SegmentEnvironment` Atmo sections (envChanged=false at the seam between them, so
        // s=2 is not a candidate). Forward walk through both Atmo sections (cumDur=40s<K),
        // bracket=Exo, suppress. Symmetric for the s=3 boundary. Guards mechanism 2 from §3.2 —
        // a single-step bracket would land on the seam-split half and split both boundaries.
        [Fact]
        public void Persistence_ForcedBreakSameEnvMidGraze_CollapseWalkSuppresses()
        {
            var rec = MakePersistenceRecording("forced-break-same-env-graze", 17000,
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.Atmospheric, 20),
                (SegmentEnvironment.Atmospheric, 20), // forced break, same env
                (SegmentEnvironment.ExoBallistic, 1500));

            // s=1 (Exo→Atmo): forward bracket on Exo
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 1, out var s1Reason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.SuppressedGrazeForward, s1Reason);
            // s=2 is Atmo→Atmo, not an env-class boundary — IsSplittableEnvOrBodyBoundary
            // returns false with NotABoundary. The optimizer skips it.
            // s=3 (Atmo→Exo): backward bracket on Exo
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 3, out var s3Reason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.SuppressedGrazeBackward, s3Reason);

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #19: ExoBallistic↔ExoPropulsive thrust toggles before a graze. The thrust toggles
        // at s=1, s=2 are intra-class (both class 1, envChanged=false). s=3 (ExoBallistic→Atmo)
        // and s=4 (Atmo→ExoBallistic) are env-class boundaries; both suppress because the brief
        // Atmo is bracketed by class-1 sections on both sides. Guards mechanism 1 from §3.2.
        [Fact]
        public void Persistence_ThrustToggleAdjacentToGraze_CollapseWalkSuppresses()
        {
            var rec = MakePersistenceRecording("thrust-toggle-around-graze", 17000,
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.ExoPropulsive, 5),  // intra-class
                (SegmentEnvironment.ExoBallistic, 5),   // intra-class
                (SegmentEnvironment.Atmospheric, 20),
                (SegmentEnvironment.ExoBallistic, 1500));

            // s=3 (ExoBallistic→Atmo, env-class boundary): forward bracket — Atmo[20s] alone
            // (next neighbour is Exo class 1, walk stops), bracketIdx=Exo class 1=prev class 1.
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 3, out var s3Reason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.SuppressedGrazeForward, s3Reason);
            // s=4 (Atmo→ExoBallistic, env-class boundary): backward bracket — Atmo[20s] alone
            // (sections[s-2]=ExoBallistic class 1, walk stops), bracketIdx=ExoBallistic class 1=
            // next class 1.
            Assert.True(RecordingOptimizer.IsGrazePattern(rec, 4, out var s4Reason));
            Assert.Equal(RecordingOptimizer.SplitBoundaryReason.SuppressedGrazeBackward, s4Reason);

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Empty(candidates);
        }

        // Test #20: Cumulative-too-long — three same-env Atmo sections (multiple forced breaks),
        // cumDur = 40+40+40 = 120s. cumDur < K is FALSE (strict <) for K=120. Falls through to
        // split. Guards the strict `<` comparison at the K boundary.
        [Fact]
        public void Persistence_CumulativeRunBeyondK_Splits()
        {
            var rec = MakePersistenceRecording("cumulative-beyond-k", 17000,
                (SegmentEnvironment.ExoBallistic, 1500),
                (SegmentEnvironment.Atmospheric, 40),
                (SegmentEnvironment.Atmospheric, 40),
                (SegmentEnvironment.Atmospheric, 40),
                (SegmentEnvironment.ExoBallistic, 1500));

            // s=1: forward walk through three Atmo sections, cumDur=120s, NOT <K, no bracket.
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 1, out _));
            // s=4: symmetric backward walk, cumDur=120s, NOT <K, no bracket.
            Assert.False(RecordingOptimizer.IsGrazePattern(rec, 4, out _));

            var candidates = RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));
            Assert.Single(candidates); // First env-class boundary found is at s=1.
            Assert.Equal((0, 1), candidates[0]);
        }

        // Test #21: Aggregate suppression log fires once per recording. 4 graze boundaries in
        // one recording → exactly one `Split summary: rec=…` aggregate line, no per-boundary
        // suppression spam. Guards CLAUDE.md "Batch counting convention" pattern.
        //
        // Negative assertion is the strict "exactly one [Optimizer] log line per recording id"
        // form rather than "no line containing pattern X" — that way a future regression that
        // adds a per-boundary log line under a NEW name (e.g. "Suppressed graze:" or "Skipped
        // boundary:") still trips the test, instead of slipping through because the substring
        // we banned doesn't match the new wording. The Split-summary line is the only
        // [Optimizer] line allowed for a recording with no accepted candidate.
        [Fact]
        public void Persistence_AggregateSuppressionLog_FiresOncePerRecording()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                var rec = MakePersistenceRecording("agg-suppress-log", 17000,
                    (SegmentEnvironment.ExoBallistic, 1500),
                    (SegmentEnvironment.Atmospheric, 40),
                    (SegmentEnvironment.ExoBallistic, 1500),
                    (SegmentEnvironment.Atmospheric, 40),
                    (SegmentEnvironment.ExoBallistic, 1500));

                RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));

                // Strict: total [Optimizer] lines tagged with this rec-id must be exactly 1.
                // No accepted candidate (eccentric grazing → all 4 boundaries suppressed), so
                // the summary line is the only [Optimizer] line that should mention this rec.
                int totalRecLines = logLines.Count(l =>
                    l.Contains("[Optimizer]") && l.Contains("rec=agg-suppress-log"));
                Assert.Equal(1, totalRecLines);

                // The single line must be the "Split summary:" aggregate, not anything else.
                int summaryLines = logLines.Count(l =>
                    l.Contains("[Optimizer]") && l.Contains("Split summary:") &&
                    l.Contains("rec=agg-suppress-log"));
                Assert.Equal(1, summaryLines);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        // Test #22: Acceptance log emits the discriminator. One accepted Atmo→Exo (long, long)
        // → one `Split candidate (PersistedPhaseChange): …` line.
        [Fact]
        public void Persistence_AcceptanceLog_EmitsDiscriminator()
        {
            var logLines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            try
            {
                var rec = MakePersistenceRecording("accept-log", 17000,
                    (SegmentEnvironment.Atmospheric, 300),
                    (SegmentEnvironment.ExoBallistic, 600));

                RecordingOptimizer.FindSplitCandidatesForOptimizer(SingleRec(rec));

                Assert.Contains(logLines, l =>
                    l.Contains("[Optimizer]") &&
                    l.Contains("Split candidate (PersistedPhaseChange)") &&
                    l.Contains("rec=accept-log"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
                ParsekLog.SuppressLogging = true;
            }
        }

        #endregion

        #region Persistence-based split — integration tests through RunOptimizationPass (Phase 3, plan §9.2)

        // Helper: build a synthetic recording suitable for `RunOptimizationPass` by ensuring
        // (a) each section is ≥ 5s long so CanAutoSplit's halves-≥5s check passes, (b) the
        // recording has the metadata RunOptimizationPass needs (RecordingId, TreeId, vessel
        // name) without going through the full PreCommit pipeline. This is the integration
        // counterpart to MakePersistenceRecording.
        private static Recording MakePersistenceIntegrationRecording(
            string recordingId,
            string treeId,
            double startUT,
            params (SegmentEnvironment env, double duration, string body, bool isSeam)[] sections)
        {
            var rec = MakePersistenceRecording(recordingId, startUT, sections);
            rec.TreeId = treeId;
            rec.VesselName = "TestVessel";
            rec.MergeState = MergeState.Immutable;
            return rec;
        }

        // Test #23: Real ascent + reentry chain — `Surface, Atmo[long], ExoBallistic[long],
        // Atmo[medium], Surface`. After RunOptimizationPass, each phase becomes its own chain
        // segment. Guards the player-facing per-phase loop split that the entire feature is for.
        // The leading Surface run carries no launch-site start (no LaunchSiteName, no Prelaunch
        // StartSituation), so it still splits off as a landed start's would; a pad launch
        // keeps it with the ascent (owner ruling 2026-10-07), pinned by the twin
        // OptimizerLaunchSiteLeadingRunTests.PadLaunch_AscentOrbitReentryLanding_ProducesFourSegmentsWithNoPadSegment.
        [Fact]
        public void OptimizationPass_PassiveDeorbitReentry_ProducesAscentExoReentryChain()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakePersistenceIntegrationRecording("ascent-reentry-chain", "tree-1", 17000,
                (SegmentEnvironment.SurfaceStationary, 30, "Kerbin", false), // landed start (no launch site)
                (SegmentEnvironment.Atmospheric, 300, "Kerbin", false),       // ascent
                (SegmentEnvironment.ExoBallistic, 1800, "Kerbin", false),     // orbit
                (SegmentEnvironment.Atmospheric, 200, "Kerbin", false),       // reentry
                (SegmentEnvironment.SurfaceMobile, 60, "Kerbin", false));     // landing

            RecordingStore.AddRecordingWithTreeForTesting(rec);
            CommittedListOptimizer.RunOptimizationPass();

            // Four env-class boundaries → up to 4 splits → chain length 4 (or capped by
            // RunOptimizationSplitPass.MaxSplitsPerPass; verify chain >= 4 to be tolerant).
            int chainLength = RecordingStore.CommittedRecordings.Count;
            Assert.True(chainLength >= 4,
                $"Expected at least 4 chain segments (landed start / ascent / orbit / reentry-and-landing); got {chainLength}.");

            RecordingStore.ResetForTesting();
        }

        // Test #24: Eccentric grazing recording stays as one segment after RunOptimizationPass.
        // Synthetic 4-crossing oscillation, no Surface, no body change. Chain length should
        // remain 1 (no splits). Guards the S16 chain-explosion case end-to-end.
        [Fact]
        public void OptimizationPass_EccentricGrazing_StaysOneSegment()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakePersistenceIntegrationRecording("eccentric-grazing-int", "tree-eg", 17000,
                (SegmentEnvironment.ExoBallistic, 1500, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 40, "Kerbin", false),
                (SegmentEnvironment.ExoBallistic, 1500, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 40, "Kerbin", false),
                (SegmentEnvironment.ExoBallistic, 1500, "Kerbin", false));

            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int initialCount = RecordingStore.CommittedRecordings.Count;
            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(initialCount, RecordingStore.CommittedRecordings.Count); // no chain expansion

            RecordingStore.ResetForTesting();
        }

        // Test #25: Producer-C boundary seam case — a `Loaded[long, Exo], Absolute[1 frame,
        // Atmo, seam=true]` recording stays as one segment after RunOptimizationPass. The seam
        // short-circuit at §3 step 1 prevents the bookkeeping artifact from producing a split.
        [Fact]
        public void OptimizationPass_ProducerCSeam_NotSplit_NoChainGrowth()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();

            var rec = MakePersistenceIntegrationRecording("producer-c-seam-int", "tree-pc", 17000,
                (SegmentEnvironment.ExoBallistic, 1500, "Kerbin", false),
                (SegmentEnvironment.Atmospheric, 0.0, "Kerbin", true)); // seam-flagged single-frame

            RecordingStore.AddRecordingWithTreeForTesting(rec);
            int initialCount = RecordingStore.CommittedRecordings.Count;
            CommittedListOptimizer.RunOptimizationPass();

            Assert.Equal(initialCount, RecordingStore.CommittedRecordings.Count);

            RecordingStore.ResetForTesting();
        }

        #endregion
    }
}
