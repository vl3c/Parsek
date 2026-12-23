using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Display;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// What draws a flight aimed from its burn round the Sun (KeptFirstLeg, step 3 of
    /// docs/dev/plans/plan-reaim-two-arc-trips.md): the map's line, the map's traced pieces and the ghost
    /// with the camera beside it, over the segments the real resolver builds of kerbin-return-recorded.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimKeptFirstLegReaderTests : IDisposable
    {
        // The recorded burn: sampled in physics, so no recorded orbit covers it.
        private const double BurnStartUT = 37098556.092056312;
        private readonly ITestOutputHelper output;

        public ReaimKeptFirstLegReaderTests(ITestOutputHelper output)
        {
            this.output = output;
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        private static OrbitArrivalTurnFixtureTests.LoadedUnit Load()
            => OrbitArrivalTurnFixtureTests.BuildUnit("kerbin-return-recorded",
                CommittedListOptimizer.PopulateLoopSyncParentIndices,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true), trueWindows: true);

        // The map's line over the first leg ends at the burn, and over the next arc at that arc's own end.
        // The flight map and the Tracking Station both read these bounds and these lists.
        // catches: the line of one arc widened over the recorded coast on past the burn; the recorded burn
        // drawn where the ship was, beside the turned path; a hole in the path at the burn.
        [Fact]
        public void TheMap_DrawsUpToTheBurn_AndNothingOfTheRecordedOne()
        {
            using (new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load();
                Recording rec = u.Committed[u.TransferMemberIndex];
                double exitUT = u.Plan.RecordedSoiExitUT, burnUT = u.Plan.RecordedDepartureUT, entryUT = u.Plan.RecordedArrivalUT;
                Assert.True(BurnStartUT > exitUT && BurnStartUT < burnUT);
                ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments);
                RecordingStore.ResetForTesting();
                RecordingStore.AddCommittedInternal(rec);
                const uint pid = 812345u;
                const double shift = 4096.0;
                for (long w = 0; w <= 10; w++)
                {
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(key, rec.OrbitSegments,
                        u.Plan, u.Schedule, w, out List<OrbitSegment> segs, out _));
                    List<OrbitSegment> legs = segs.Where(s => s.bodyName == "Sun").ToList();
                    Assert.True(legs.Count >= 2);
                    foreach (OrbitSegment leg in legs)
                    {
                        GhostMapPresence.TrackEndpointTailGhostBoundsForTesting(pid, 0, rec.RecordingId, "Sun",
                            leg.startUT + shift, leg.endUT + shift);
                        GhostMapPresence.ghostOrbitEpochShift[pid] = shift;
                        GhostMapPresence.ghostOrbitLoopShiftedPids.Add(pid);
                        Assert.True(GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                            pid, leg.startUT + shift + 1.0, out double from, out double to));
                        Assert.Equal(leg.startUT, from - shift, 3);
                        Assert.Equal(leg.endUT, to - shift, 3);
                    }
                    Assert.Contains(legs, s => s.endUT == burnUT);
                    Assert.Contains(legs, s => s.startUT == burnUT);

                    Assert.True(GhostTrajectoryPolylineRenderer.IsLegSupersededByReaimedConic(
                        segs, rec.OrbitSegments, "Sun", "Sun", BurnStartUT, burnUT));
                    GhostRenderChain chain = ChainAssembler.Build(rec, 0, 0, rec.StartUT, rec.EndUT,
                        orbitSegmentsOverride: segs, reaimAncestorBody: "Sun");
                    Assert.DoesNotContain(chain.Segments, s => s.Treatment != Treatment.StockConic
                        && s.EndUT > exitUT + 1.0 && s.StartUT < entryUT - 1.0);
                    double at = exitUT;
                    foreach (RenderSegment s in chain.Segments.Where(s => s.Treatment == Treatment.StockConic
                        && s.StartUT >= exitUT - 0.001 && s.StartUT < entryUT - 1.0))
                    {
                        Assert.Equal(at, s.StartUT, 3);
                        at = s.EndUT;
                    }
                    Assert.Equal(entryUT, at, 3);
                }
            }
        }

        // The recorded burn takes 863 s in physics samples round the Sun. An aimed launch has none of them:
        // the ship and the camera beside it fly on along the turned first leg to the burn's end, and from
        // there on the aimed arc.
        // catches: a ship that stands still through the burn, falls back to the recorded one, or hops.
        [Fact]
        public void TheShip_FliesThroughTheBurn_WithNoStopAndNoHop()
        {
            using (var stock = new StockReaimBodies())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = Load();
                Recording rec = u.Committed[u.TransferMemberIndex];
                double burnUT = u.Plan.RecordedDepartureUT;
                Assert.Contains(rec.Points, p => p.ut > BurnStartUT && p.ut < burnUT && p.bodyName == "Sun");
                ReaimMemberKey key = u.Unit.ResolveReaimMemberKey(rec.RecordingId, rec.OrbitSegments);
                double worst = 0.0;
                for (long w = 0; w <= 10; w++)
                {
                    IPlaybackTrajectory flown = ReaimPlaybackResolver.Shared.ResolveForFrame(
                        key, rec, u.Plan, u.Schedule, w, out _);
                    Assert.NotSame(rec, flown);
                    Assert.True(flown.Points == null || flown.Points.Count == 0);
                    Vector3d before = Vector3d.zero;
                    for (double ut = BurnStartUT - 30.0; ut <= burnUT + 30.0; ut += 1.0)
                    {
                        OrbitSegment? on = TrajectoryMath.FindOrbitSegment(flown.OrbitSegments, ut);
                        Assert.True(on.HasValue, "nothing to fly at " + ut.ToString("R", CultureInfo.InvariantCulture));
                        Assert.Equal("Sun", on.Value.bodyName);
                        OrbitSegment s = on.Value;
                        var orbit = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                            s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, stock["Sun"]);
                        Vector3d pos = orbit.getRelativePositionAtUT(ut);
                        if (before != Vector3d.zero)
                            worst = Math.Max(worst, Math.Abs((pos - before).magnitude - orbit.getOrbitalVelocityAtUT(ut).magnitude));
                        before = pos;
                    }
                }
                output.WriteLine("largest step off one second of flight: " + worst.ToString("F1", CultureInfo.InvariantCulture) + " m");
                Assert.True(worst < 1000.0, worst.ToString("R", CultureInfo.InvariantCulture));
            }
        }
    }
}
