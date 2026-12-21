using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// CHAIN-PIECE-ONE-POINT-REMNANT (save 46, tree f8330bdc): a committed ship was resumed and
    /// switched to at once; the recorder flushed its one boundary sample (one point and a
    /// zero-length orbit segment at the switch UT) into the committed row's live copy before the
    /// switch segment took over. The commit read that sample as a later flight and cut it off as
    /// a one-point, zero-duration chain piece between the row and its continuation.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private static void AddBoundaryRemnant(Recording rec, double ut)
        {
            rec.Points.Add(new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = ut, endUT = ut, epoch = ut, bodyName = "Kerbin",
                semiMajorAxis = 680000, eccentricity = 0.006,
            });
            rec.CachedStats = null;
            rec.CachedStatsPointCount = 0;
        }

        // catches: the boundary sample flushed into the committed row's live copy at a switch
        // committed as a chain piece of its own (the save 46 shape), or the kept row losing the
        // link to the switch segment.
        [Fact]
        public void LaterFlightRemnant_BoundarySampleAtASwitch_NoChainPiece_TheRowTakesTheLink()
        {
            CommitThroughTheRealPath(SwTree("trm", "ship", SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000)));
            CommittedListOptimizer.RunOptimizationPass();
            Recording ship = Stored("trm").Recordings["ship"];
            double commitEnd = SplitRuleV4.CommitEndOf(ship);

            RecordingTree live = LiveCopy(Stored("trm"));
            foreach (Recording r in live.Recordings.Values)
            {
                Recording c = Stored("trm").Recordings[r.RecordingId];
                r.VesselSnapshot = c.VesselSnapshot;
                r.GhostVisualSnapshot = c.GhostVisualSnapshot;
            }
            const double switchUT = 1500;
            AddBoundaryRemnant(live.Recordings["ship"], switchUT);
            var created = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, "ship", ship.VesselPersistentId,
                ship.VesselName, switchUT, SwitchSegmentEntryReason.MapSwitchTo, Guid.NewGuid(), Guid.NewGuid(),
                "ship-on", SwBp, ut => new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" },
                ship.VesselPersistentId);
            Assert.True(created.Created, created.FailureReason);
            Recording seg = live.Recordings["ship-on"];
            FlyOn(seg, Build("x", switchUT, Lko(500)));
            seg.RecordedVesselGuid = ship.RecordedVesselGuid;
            seg.VesselSnapshot = ship.VesselSnapshot;
            seg.GhostVisualSnapshot = ship.GhostVisualSnapshot;
            Orbiting(seg, 680000, 0.006);
            seg.TerminalStateValue = TerminalState.Orbiting;
            seg.MergeState = MergeState.Immutable;

            Assert.True(TreeCommitService.CommitTree(live));

            RecordingTree t = Stored("trm");
            Assert.Equal(new[] { "ship", "ship-on" }, t.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Same(ship, t.Recordings["ship"]);
            Assert.Equal(commitEnd, SplitRuleV4.CommitEndOf(ship));
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            Assert.Equal(new[] { "ship" }, t.BranchPoints.Single(b => b.Id == SwBp).ParentRecordingIds.ToArray());
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("split rules v4 append for 'ship'") && l.Contains("is a remnant (samplesPastEnd=1 orbitTimePastEnd=0)"));
            Assert.DoesNotContain(logLines, l => l.Contains("split rules v4 append: later flight of 'ship'"));
        }

        // The save 46 shape in full (8f75724c and switch segment c75c9af1): the committed row ends
        // in a predicted tail, the take-over drops it on the live copy, the recorder flushes its
        // boundary remnant there, and the switch segment flies on. The remnant takes the kept-whole
        // branch, so the kept committed row must still lose its predicted part past the commit end
        // when it takes the link (design 5.4 THE PREDICTED PART).
        // NEEDS PR 3385 (PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE): KeepLiveChildLinks makes
        // that drop only from there on; this cell fails before it.
        // catches: the remnant path keeping the row's predicted tail past its continuation.
        [Fact]
        public void LaterFlightRemnant_RowWithAPredictedTail_LinkedAndEndsAtItsCommitEnd()
        {
            const double tailEnd = 50000, switchUT = 1500;
            Recording row = SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000);
            row.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000, endUT = tailEnd, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 1000, isPredicted = true,
            });
            row.ExplicitEndUT = tailEnd;
            row.TerminalPredicted = true;
            CommitThroughTheRealPath(SwTree("trp", "ship", row));
            CommittedListOptimizer.RunOptimizationPass();
            Recording ship = Stored("trp").Recordings["ship"];
            double commitEnd = SplitRuleV4.CommitEndOf(ship);
            Assert.Equal(tailEnd, ship.EndUT, 3);

            RecordingTree live = LiveCopy(Stored("trp"));
            foreach (Recording r in live.Recordings.Values)
            {
                Recording c = Stored("trp").Recordings[r.RecordingId];
                r.VesselSnapshot = c.VesselSnapshot;
                r.GhostVisualSnapshot = c.GhostVisualSnapshot;
            }
            PredictedEndingTakeover.DropPredictedEndingForTakeover(live.Recordings["ship"], switchUT, "remnant cell");
            AddBoundaryRemnant(live.Recordings["ship"], switchUT);
            var created = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, "ship", ship.VesselPersistentId,
                ship.VesselName, switchUT, SwitchSegmentEntryReason.MapSwitchTo, Guid.NewGuid(), Guid.NewGuid(),
                "ship-on", SwBp, ut => new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" },
                ship.VesselPersistentId);
            Assert.True(created.Created, created.FailureReason);
            Recording seg = live.Recordings["ship-on"];
            FlyOn(seg, Build("x", switchUT, Lko(500)));
            seg.RecordedVesselGuid = ship.RecordedVesselGuid;
            seg.VesselSnapshot = ship.VesselSnapshot;
            seg.GhostVisualSnapshot = ship.GhostVisualSnapshot;
            Orbiting(seg, 680000, 0.006);
            seg.MergeState = MergeState.Immutable;

            Assert.True(TreeCommitService.CommitTree(live));

            RecordingTree t = Stored("trp");
            Assert.Equal(new[] { "ship", "ship-on" }, t.Recordings.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Same(ship, t.Recordings["ship"]);
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            Assert.Contains(logLines, l => l.Contains("split rules v4 append for 'ship'") && l.Contains("is a remnant"));
            Assert.DoesNotContain(ship.OrbitSegments, s => s.isPredicted && s.endUT > commitEnd + 1e-6);
            Assert.DoesNotContain(ship.TrackSections, sec => sec.checkpoints != null
                && sec.checkpoints.Any(s => s.isPredicted && s.endUT > commitEnd + 1e-6));
            Assert.Equal(commitEnd, ship.EndUT, 3);
            Assert.True(ship.EndUT <= t.Recordings["ship-on"].StartUT);
        }

        [Fact]
        public void DescribeLaterFlightRemnant_OnePointAndAZeroLengthOrbit_IsARemnant()
        {
            var rec = new Recording { RecordingId = "r" };
            rec.Points.Add(new TrajectoryPoint { ut = 900 });
            AddBoundaryRemnant(rec, 1500);
            Assert.Equal("samplesPastEnd=1 orbitTimePastEnd=0", TreeCommitService.DescribeLaterFlightRemnant(rec, 1000));
        }

        [Fact]
        public void DescribeLaterFlightRemnant_TwoSamplesPastTheEnd_IsAFlight()
        {
            var rec = new Recording { RecordingId = "r" };
            AddBoundaryRemnant(rec, 1500);
            rec.Points.Add(new TrajectoryPoint { ut = 1501 });
            Assert.Null(TreeCommitService.DescribeLaterFlightRemnant(rec, 1000));
        }

        [Fact]
        public void DescribeLaterFlightRemnant_AnOrbitStretchPastTheEnd_IsAFlight()
        {
            var rec = new Recording { RecordingId = "r" };
            rec.Points.Add(new TrajectoryPoint { ut = 1500 });
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 1500, endUT = 5000, bodyName = "Kerbin" });
            Assert.Null(TreeCommitService.DescribeLaterFlightRemnant(rec, 1000));
        }

        [Fact]
        public void DescribeLaterFlightRemnant_SectionFramesPastTheEnd_CountAsSamples()
        {
            var rec = new Recording { RecordingId = "r" };
            rec.Points.Add(new TrajectoryPoint { ut = 1500 });
            rec.TrackSections.Add(new TrackSection
            {
                startUT = 1500, endUT = 1510,
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 1500 }, new TrajectoryPoint { ut = 1510 } },
            });
            Assert.Null(TreeCommitService.DescribeLaterFlightRemnant(rec, 1000));
        }

        [Fact]
        public void DescribeLaterFlightRemnant_APredictedOrbitDoesNotMakeAFlight()
        {
            var rec = new Recording { RecordingId = "r" };
            rec.Points.Add(new TrajectoryPoint { ut = 1500 });
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 1500, endUT = 5000, bodyName = "Kerbin", isPredicted = true });
            Assert.NotNull(TreeCommitService.DescribeLaterFlightRemnant(rec, 1000));
        }
    }
}
