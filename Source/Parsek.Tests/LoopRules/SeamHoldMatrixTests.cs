using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Between two recordings of one ship, at a dock, undock, EVA or boarding, nothing recorded covers the clock for up to a
    /// quarter of a second (todo SHIPS-BLINK-AT-DOCK-SEAM): the map, the Tracking Station and the
    /// Space Center draw a looped or route ship there too.
    /// </summary>
    [Collection("Sequential")]
    public class SeamHoldMatrixTests : IDisposable
    {
        public SeamHoldMatrixTests() => LoopFlight.ResetProduct();

        public void Dispose() => LoopFlight.ResetProduct();

        // catches: a check that finds no moment to ask for and passes over everything.
        [Fact]
        public void TheRecordedFlights_HaveSuchMoments()
        {
            int moments = 0;
            foreach (string name in new[] { "rover-relay-recorded", "ike-station-recorded" })
            {
                LoopFlight.ResetProduct();
                using (LoopWorld world = LoopWorld.Stock())
                {
                    var gone = new List<string>();
                    moments += Check(SituationMatrixTests.AllRows.First(r => r.Name == name && r.Mode == MatrixRow.Loop).Load(world), gone);
                    Assert.True(gone.Count == 0, string.Join("\n", gone));
                }
            }
            Assert.True(moments >= 4, moments + " moments");
        }

        // catches: a ship that waits for hours exactly where one of its recordings ends and the next begins, drawn by both at one
        // place (its lamps count twice).
        [Fact]
        public void AShipThatWaitsWhereTwoRecordingsMeet_IsDrawnOnce()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = ForgedFlights.Play(world, "kerbin-ground-two-tilted-stations-mun-station", route: false);
                var probe = new ReplayProbe(f);
                GhostPlaybackLogic.LoopUnit unit = probe.Unit;
                int waits = 0;
                for (double live = unit.LaunchUTForCycle(0); live < unit.LaunchUTForCycle(1); live += 900.0)
                {
                    GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, live, unit.SpanStartUT, unit.SpanEndUT, out double loopUT, out _, out _);
                    int ends = Array.FindIndex(unit.MemberIndices, i => unit.TakenOverAtItsEnd(i, loopUT) != null);
                    if (ends < 0)
                        continue;
                    waits++;
                    var shown = new List<ProbeGhost>();
                    foreach (int member in unit.MemberIndices)
                        probe.Member(member, live, shown);
                    Assert.True(shown.Count == 1 && shown[0].Member != unit.MemberIndices[ends] && shown[0].Placed,
                        $"at the end of row {unit.MemberIndices[ends]}: " + string.Join(", ", shown.Select(g => "row " + g.Member)));
                }
                Assert.True(waits > 0, "no wait where two recordings meet");
            }
        }

        /// <summary>How many moments between two recordings the second launch of <paramref name="f"/> shows; each one a scene
        /// seen from afar does not draw the ship at is added to <paramref name="gone"/>. AlwaysDrawnTests asks for every
        /// row of the matrices.</summary>
        internal static int Check(LoopFlight f, List<string> gone)
        {
            int moments = 0;
            var probe = new ReplayProbe(f);
            foreach (SeamCarryLink link in SeamCarry.BuildLinks(f.Committed))
            {
                Recording from = f.Committed[link.From];
                if (link.Successors == null || !(link.FirstUT > link.FromUT + 1e-3)
                    || !f.Units.TryGetUnitForMember(link.From, out GhostPlaybackLogic.LoopUnit unit)
                    || unit.MemberEndUT(link.From, from.EndUT) < from.EndUT - 1e-6
                    || !Array.Exists(link.Successors, s => f.Units.TryGetUnitForMember(s, out GhostPlaybackLogic.LoopUnit of)
                        && of.OwnerIndex == unit.OwnerIndex && of.MemberEndUT(s, 1.0) > of.MemberStartUT(s, 0.0)
                        && of.MemberStartUT(s, f.Committed[s].StartUT) <= link.UntilUT + 1e-6))
                    continue;
                double seamUT = Math.Min(from.EndUT, link.FirstUT);
                foreach (double ut in new[] { 0.5 * (link.FromUT + seamUT), 0.5 * (seamUT + link.FirstUT), link.FirstUT + 2e-3 })
                {
                    if (!(ut > link.FromUT + 1e-3)
                        || !GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, unit.LaunchUTForCycle(1) + 1e-3, ut, out double live))
                        continue;
                    GhostPlaybackLogic.UnitMemberRenderDecision At(int i, out double loopUT)
                        => GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, live, unit.MemberStartUT(i, f.Committed[i].StartUT),
                            unit.MemberEndUT(i, f.Committed[i].EndUT), out loopUT, out _, out _);
                    var decision = At(link.From, out double drawnUT);
                    if (Math.Abs(drawnUT - ut) > 1e-3
                        || GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                            unit, link.From, live, link.FromUT, GhostPlaybackLogic.SceneStationApproachLiveQuery, out _))
                        continue;
                    // Docked with the real station, which is there itself.
                    GhostPlaybackLogic.ResolveStationApproachMapUT(
                        unit, link.From, live, link.FromUT, GhostPlaybackLogic.SceneStationApproachLiveQuery, out bool docked, out _);
                    if (docked || (ut > link.FirstUT && link.Successors.All(i => GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach(
                            unit, i, live, ut, GhostPlaybackLogic.SceneStationApproachLiveQuery, out _))))
                        continue;
                    moments++;
                    int[] rows = new[] { link.From }.Concat(link.Successors).ToArray();
                    string what = FormattableString.Invariant(
                        $"{from.VesselName} row {link.From}, {(ut - from.EndUT) * 1000.0:F0} ms from its end {from.EndUT:F2}");
                    if (!rows.Any(i => probe.Map(i, live, out ProbeGhost g) && g.Placed))
                        gone.Add(what + ", not on the map: "
                            + string.Join(", ", rows.Select(i => probe.Map(i, live, out ProbeGhost g) ? g.Reason : "hidden")));
                    GhostPlaybackLogic.HoldAtSeam(unit, link.From, ref decision, ref drawnUT);
                    if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.Render
                        && !link.Successors.Any(i => At(i, out _) == GhostPlaybackLogic.UnitMemberRenderDecision.Render))
                        gone.Add(what + ", not at the Space Center");
                }
            }
            return moments;
        }
    }
}
