using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Display;
using Parsek.MapRender;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // The orbit the map goes on drawing over a stretch its chain does not cover, over the same rows.
    public partial class MarkerMatrixTests
    {
        private struct Decided
        {
            internal int Member;
            internal double Live;
            internal double UT;
            internal ProbeGhost Ship;
            internal GhostSample Sample;
            internal double Lead;
            internal bool Aimed;
        }

        // A coast whose orbit dips under the ground is in no segment of the chain, and the clock can come into it from
        // anywhere: a warp button, or time warp past the burn before it.
        // catches: the orbit of before the jump, line and icon, until the next flown part (lane LCO-2, 170 km over Dres).
        [Theory]
        [MemberData(nameof(Keys))]
        public void AfterAJump_TheMapDrawsNoOrbitTheShipHasLeft(string key)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            using (LoopWorld world = WorldOf(row))
            {
                LoopFlight f = row.Load(world);
                if (f.Refusal != null || GhostPlaybackLogic.UnitMemberOverlaps(f.Unit))
                    return;
                List<Decided> all = Decide(world, f);
                List<Decided> conics = all.Where(d => d.Sample.Coverage == Coverage.InSegment && d.Sample.Treatment == Treatment.StockConic
                        // The turn of a landing or a departure is put on the drawn orbit later than here.
                        && OffTheShip(world, d.Sample.Segment.Payload.Conic, d) < OffMetres).ToList();
                double worst = 0.0;
                string where = "";
                int undrawn = 0;
                var blank = new List<string>();
                foreach (Decided gap in all.Where(d => d.Sample.Coverage == Coverage.InInteriorGap))
                {
                    if ((gap.Sample.LeftOutCoast.Payload.HasConic || gap.Sample.BeforeGap.Treatment == Treatment.TracedPath)
                        && !GhostRenderDirector.Decide(gap.Sample, default(GhostRenderIntent), "x").Visible)
                        undrawn++;
                    if (gap.Sample.BeforeGap.Treatment == Treatment.TracedPath && !gap.Sample.LeftOutCoast.Payload.HasConic
                        && NoLineAt(world, f, gap))
                        blank.Add(FormattableString.Invariant($"member {gap.Member} at {gap.UT:R}"));
                    foreach (Decided from in conics)
                    {
                        GhostRenderIntent before = GhostRenderDirector.Decide(from.Sample, default(GhostRenderIntent), "x");
                        GhostRenderIntent held = GhostRenderDirector.Decide(gap.Sample, before, "x");
                        if (!held.Visible || !held.Payload.HasConic)
                            continue;
                        // At the edge of a sphere of influence the orbit up to it is held for the moment to the next one.
                        if (held.SegmentEndUT == gap.Sample.GapStartUT && gap.UT - gap.Sample.GapStartUT <= ProximityRateSelector.MidInterval)
                            continue;
                        OrbitSegment orbit = held.Payload.Conic;
                        if (ShadowRenderDriver.ShouldSkipReaimSegment(true, orbit.bodyName == "Sun",
                            f.Unit.FliesAimedOrbits, gap.Aimed, gap.Sample.HasOwnGeometry))
                        {
                            undrawn += gap.Sample.LeftOutCoast.Payload.HasConic ? 1 : 0;
                            continue;
                        }
                        double off = OffTheShip(world, orbit, gap);
                        if (off <= worst)
                            continue;
                        worst = off;
                        where = FormattableString.Invariant($"member {gap.Member} at {gap.UT:R} on the orbit of member {from.Member} at {from.UT:R}");
                    }
                }
                Assert.Equal(0, undrawn);
                Assert.Equal(new string[0], blank.ToArray());
                Assert.True(worst < OffMetres, FormattableString.Invariant($"{f.Name}: {worst:G6} m off: {where}"));
            }
        }

        // Past a burn's last sample no line lies ahead before the next orbit starts: the burn's own must stay.
        private static bool NoLineAt(LoopWorld world, LoopFlight f, Decided gap)
        {
            Recording rec = f.Committed[gap.Member];
            GhostRenderIntent shown = GhostRenderDirector.Decide(gap.Sample, default(GhostRenderIntent), "x");
            return !GhostPlaybackLogic.FliesOffItsSamples(gap.Member, rec, gap.Live, gap.UT, f.Units)
                && GhostTrajectoryPolylineRenderer.FindHeadLeg(
                    GhostTrajectoryPolylineRenderer.BuildLegsForRecording(
                        rec, (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo s) => Surface(world, body, out s)).ToArray(),
                    gap.UT, shown.SegmentEndUT) < 0;
        }

        private static double OffTheShip(LoopWorld world, OrbitSegment orbit, Decided at)
            => (world.BodyPos(orbit.bodyName, at.Live) + world.OrbitPos(orbit, at.UT + at.Lead) - at.Ship.Pos).magnitude;

        private static List<Decided> Decide(LoopWorld world, LoopFlight f)
        {
            var probe = new ReplayProbe(f);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
            var all = new List<Decided>();
            var chains = new Dictionary<(int, List<OrbitSegment>), PhaseChain>();
            double lo = launch.UT + 1e-3;
            foreach (double ut in Recorded(f))
            {
                double live = lo = LiveAt(f.Unit, ut, lo, launch.EndUT - 1e-3);
                foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Placed && !g.NextCopy))
                {
                    Recording rec = f.Committed[g.Member];
                    List<OrbitSegment> flown = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                        g.Member, rec.RecordingId, rec.OrbitSegments, live, f.Units);
                    if (!chains.TryGetValue((g.Member, flown), out PhaseChain chain))
                        chains[(g.Member, flown)] = chain = PhaseFactory.BuildPhaseChain(rec, g.Member, 0,
                            f.Unit.MemberStartUT(g.Member, rec.StartUT), f.Unit.MemberEndUT(g.Member, rec.EndUT),
                            surface: (string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo s) => Surface(world, body, out s),
                            orbitSegmentsOverride: ReferenceEquals(flown, rec.OrbitSegments) ? null : flown,
                            reaimAncestorBody: f.Unit.AimedRootBody, overrideIsLaunchPath: true);
                    all.Add(new Decided
                    {
                        Member = g.Member, Live = live, UT = g.ReplayUT, Ship = g,
                        Sample = ChainSampler.Sample(chain, live, f.Units),
                        Aimed = !ReferenceEquals(flown, rec.OrbitSegments),
                        Lead = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(g.Member, live, g.ReplayUT, f.Units, rec),
                    });
                }
            }
            return all;
        }

        private static bool Surface(LoopWorld world, string body, out GhostTrajectoryPolylineRenderer.BodySurfaceInfo info)
        {
            info = default(GhostTrajectoryPolylineRenderer.BodySurfaceInfo);
            if (!world.Has(body))
                return false;
            info.radius = world[body].Radius;
            info.gravParameter = world[body].gravParameter;
            return true;
        }
    }
}
