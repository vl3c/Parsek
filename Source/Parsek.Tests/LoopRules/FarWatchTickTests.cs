using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The far watch moves its craft on the physics tick, between two frames of the engine. Read with the stamps of the
    /// frame before, a ghost on a turning body was short by the turn since: each row reads every ship of a launch one tick
    /// on, with the stamps as they were and as <see cref="GhostPlaybackLogic.StampForTick"/> brings them up, against where
    /// the next frame draws it.
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchTickTests : IDisposable
    {
        private const int Instants = 150;
        private readonly ITestOutputHelper output;

        public FarWatchTickTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose() => LoopFlight.ResetProduct();

        [Theory]
        // Kerbin: a wait in orbit and the laps to the station; a wait at the station the ship docks at later.
        [InlineData("station-to-station route station-direct-recorded", 2.0, 400.0)]
        [InlineData("station-to-station route station-direct-recorded", 200.0, 40000.0)]
        [InlineData("planet-to-own-moon route interbody-route-recorded/02382fcd", 2.0, 430.0)]
        [InlineData("planet-to-own-moon route interbody-route-recorded/02382fcd", 200.0, 40000.0)]
        // Other turning bodies: planets, moons, one that takes its cuts on the clock of each member.
        [InlineData("planet-to-own-moon loop ike-orbit-recorded", 200.0, 2000.0)]
        [InlineData("planet-to-own-moon loop jool-return-recorded", 200.0, 200000.0)]
        [InlineData("planet-to-tilted-moon loop gilly-orbit-recorded", 200.0, 30000.0)]
        [InlineData("moon-to-moon loop laythe-tylo-recorded", 200.0, 20000.0)]
        [InlineData("moon-to-planet loop mun-duna-recorded", 2.0, 25.0)]
        // Nothing turned: the ground a landing comes down on, and Minmus where its orbits are drawn as orbits.
        [InlineData("orbit-to-landing loop kerbin-splashdown-recorded", 200.0, 0.0)]
        [InlineData("planet-to-tilted-moon route minmus-station-recorded", 200.0, 0.0)]
        public void TheTickReadsTheShipWhereTheNextFrameDrawsIt(string key, double tick, double staleAtLeast)
        {
            MatrixRow row = SituationMatrixTests.AllRows.Single(r => r.Key == key);
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = row.Load(world);
                var probe = new ReplayProbe(f);
                LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
                double worst = 0.0, stale = 0.0;
                string where = "";
                int read = 0;
                double from = launch.UT + tick + 1.0;
                for (int k = 0; k < Instants; k++)
                {
                    double live = from + (launch.EndUT - 1.0 - from) * k / Instants;
                    foreach (ProbeGhost next in probe.Flight(live).Where(IsOnItsOwnPlace))
                    {
                        var before = new List<ProbeGhost>();
                        probe.Member(next.Member, live - tick, before);
                        if (!before.Any(g => IsOnItsOwnPlace(g) && g.Cycle == next.Cycle))
                            continue;
                        GhostPlaybackState stamped = probe.LastState;
                        if (!probe.ReadBetweenFrames(next.Member, live, next.ReplayUT, stamped, out Vector3d asStamped, stamps: false)
                            || !probe.ReadBetweenFrames(next.Member, live, next.ReplayUT, stamped, out Vector3d atTick))
                            continue;
                        read++;
                        stale = Math.Max(stale, (asStamped - next.Pos).magnitude);
                        double off = (atTick - next.Pos).magnitude;
                        if (off > worst)
                        {
                            worst = off;
                            where = FormattableString.Invariant(
                                $"#{next.Member} {live - launch.UT:F0} s after the launch, replay {next.ReplayUT:F0}, {next.Body}");
                        }
                    }
                }
                output.WriteLine(FormattableString.Invariant($"{key} tick {tick}: read {read}, off {worst:F2} m, stale {stale:F0} m {where}"));
                Assert.True(read > 5, key + ": read " + read);
                Assert.True(worst < 1.0, FormattableString.Invariant($"{key}: {worst:F1} m off at {where}"));
                Assert.True(stale >= staleAtLeast, FormattableString.Invariant($"{key}: only {stale:F1} m off without the stamps"));
            }
        }

        // A dropped stage is no member of the unit: it takes the turn of the ship it fell from.
        [Fact]
        public void TheTickReadsADroppedStageWhereTheNextFrameDrawsIt()
        {
            const double Tick = 20.0;
            MatrixRow row = SituationMatrixTests.AllRows.Single(r => r.Key == "burn-round-the-sun loop moho2-landing-stock");
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = row.Load(world);
                var probe = new ReplayProbe(f);
                LaunchTable.Launch launch = LaunchTable.First(f.Unit, 1).Single();
                int[] stages = Enumerable.Range(0, f.Committed.Count)
                    .Where(i => f.Committed[i].LoopSyncParentIdx >= 0 && !f.Unit.MemberIndices.Contains(i)).ToArray();
                double stale = 0.0;
                int read = 0;
                for (double live = launch.UT + Tick + 1.0, step = (launch.EndUT - launch.UT) / 2000.0; live < launch.EndUT; live += step)
                foreach (int stage in stages)
                {
                    List<ProbeGhost> next = new List<ProbeGhost>(), before = new List<ProbeGhost>();
                    probe.DroppedStage(stage, live, next);
                    probe.DroppedStage(stage, live - Tick, before);
                    if (next.Count != 1 || before.Count != 1 || !IsOnItsOwnPlace(next[0]) || !IsOnItsOwnPlace(before[0]))
                        continue;
                    GhostPlaybackState stamped = probe.LastState;
                    Assert.True(probe.ReadBetweenFrames(stage, live, next[0].ReplayUT, stamped, out Vector3d asStamped, stamps: false));
                    Assert.True(probe.ReadBetweenFrames(stage, live, next[0].ReplayUT, stamped, out Vector3d atTick));
                    read++;
                    stale = Math.Max(stale, (asStamped - next[0].Pos).magnitude);
                    Assert.InRange((atTick - next[0].Pos).magnitude, 0.0, 1.0);
                }
                output.WriteLine(FormattableString.Invariant($"{stages.Length} stages: read {read}, stale {stale:F0} m"));
                Assert.True(read > 0);
                Assert.True(stale > 400.0, FormattableString.Invariant($"only {stale:F1} m off without the stamps"));
            }
        }

        private static bool IsOnItsOwnPlace(ProbeGhost g)
            => g.Placed && !g.NextCopy && !g.Held && g.Approach == StationApproachStretch.None && g.Beside == 0u;
    }
}
