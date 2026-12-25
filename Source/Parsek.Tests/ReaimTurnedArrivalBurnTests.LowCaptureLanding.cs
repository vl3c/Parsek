using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // What lane LCO-2 sees beside the ship: the injected flight (LowCaptureLandingFixture) drawn twice a second.
    public partial class ReaimTurnedArrivalBurnTests
    {
        private void FlyTheLandingPreset(bool clockOnTheBurn)
        {
            StandUpTheBodies();
            chain = LowCaptureLandingFixture.BuildChain();
            List<Recording> rows = ReaimKeptFirstLegLaneSpecTests.LoadLandingPreset(out builtTree);
            // A stage that fell to the ground in the burn keeps the clock on the burn, the look before the fix.
            if (clockOnTheBurn)
                Beside(rows, "crashed", true, SegmentEnvironment.Approach, "Dres", CaptureUT, CaptureUT + 100.0)
                    .TerminalStateValue = TerminalState.Destroyed;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            logLines.Clear();
            GhostPlaybackLogic.LoopUnit built = ReaimKeptFirstLegLaneSpecTests.LandingUnit(
                builtTree, rows, ReaimKeptFirstLegLaneSpecTests.LandingJumpPastUT(chain) + 30.0,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true));
            Take(new OrbitArrivalTurnFixtureTests.LoadedUnit
            {
                Plan = built.ReaimPlan.Value, Schedule = built.ReaimSchedule.Value,
                TransferMemberIndex = built.TransferMemberIndex, Committed = rows, Unit = built,
            });
        }

        // The largest step of the far watch's follow target over one watch, by the camera's own reading of a jump, and
        // whether it is one; and how far the ship is drawn from the flight turned as one piece.
        private (double Step, bool Jumps, double OffPath) Watch(ReaimKeptFirstLegLaneSpecTests.LaneStop stop)
        {
            double step = 0.0, off = 0.0, psi = Decision(stop.Cycle).OrbitArrivalTurnDeg;
            bool jumps = false;
            Vector3d last = default(Vector3d), speed = default(Vector3d);
            int read = 0;
            const double dt = 0.5; // the capture burn's 1.2 km/s sit between two samples: at 1 s they would read as a jump
            for (double at = stop.Jump; at <= stop.Until.Last(); at += dt)
            {
                double asked = unit.PhaseAnchorUT + at;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, asked, out double head, out long cycle));
                Assert.Equal(stop.Cycle, cycle);
                Vector3d drawn = Drawn(cycle, head, out double live, out int _, "+" + at.ToString("F0", IC));
                Assert.InRange(live - asked, -0.01, 0.01);
                off = Math.Max(off, (drawn - Flown(head, live, psi)).magnitude);
                if (read >= 2)
                {
                    double moved = FarWatchDecisions.FollowTargetJumpMeters(drawn, last, speed, dt);
                    if (moved > step) step = moved;
                    if (FarWatchDecisions.IsFollowTargetJump(moved, dt))
                    {
                        jumps = true;
                        read = 0; // the camera carries its speed over the jump
                    }
                }
                if (read > 0) speed = (drawn - last) / dt;
                last = drawn;
                read++;
            }
            return (step, jumps, off);
        }

        private List<(string Name, double Step, bool Jumps, double OffPath)> TheWatches()
        {
            var seen = new List<(string, double, bool, double)>();
            string[] names = { "capture burn", "deorbit burn", "descent", "descent of launch 1" };
            foreach (ReaimKeptFirstLegLaneSpecTests.LaneStop stop in ReaimKeptFirstLegLaneSpecTests.LandingStops(unit, chain).Where(s => s.Body == null))
            {
                var w = Watch(stop);
                output.WriteLine(string.Format(IC, "{0}: largest step {1:F0} m, jump {2}, off its path at most {3:F1} m", names[seen.Count], w.Step, w.Jumps, w.OffPath));
                seen.Add((names[seen.Count], w.Step, w.Jumps, w.OffPath));
            }
            return seen;
        }

        /// <summary>Beside the ship in every watch of lane LCO-2: on its orbits through both burns, and over its
        /// recorded ground from the top of the descent on, with nothing the camera reads as a jump.</summary>
        [Fact]
        public void LCO2_BesideTheShip_NothingJumps()
        {
            FlyTheLandingPreset(clockOnTheBurn: false);
            foreach (var w in TheWatches())
            {
                Assert.False(w.Jumps, w.Name + " " + w.Step.ToString("F0", IC));
                Assert.True(w.OffPath < 100.0, w.Name + " " + w.OffPath.ToString("F0", IC));
            }
            // And over the ground it came down on, to the touchdown.
            CelestialBody dres = stock["Dres"];
            for (long k = 0; k <= 1; k++)
                foreach (double ut in new[] { chain.BrakesFromUT + 1.0, LowCaptureLandingFixture.ClearOfTheGroundUT(chain), chain.EndUT - 31.0, chain.EndUT - 10.0 })
                {
                    Vector3d drawn = Drawn(k, ut, out double _, out int _, "w" + k);
                    TrajectoryPoint p = MoonLaunchFixture.OverTheGround(chain, ut);
                    Assert.InRange((drawn - (dres.GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude) - dres.position)).magnitude, 0.0, 30.0);
                }
        }

        /// <summary>The same watches with the clock left on the capture burn, as before the fix: the camera reads a jump
        /// at the deorbit burn and at the top of the descent, so the lane's <c>drone follow target jumped
        /// kind=SameBody</c> goes red.</summary>
        [Fact]
        public void LCO2_WithTheClockOnTheBurn_TheCameraJumps()
        {
            FlyTheLandingPreset(clockOnTheBurn: true);
            Assert.Contains(logLines, l => l.Contains("destination loiter re-timed for the first part over the ground of Dres"));
            var seen = TheWatches();
            Assert.All(seen.Skip(1), w => Assert.True(w.Jumps && w.Step > 100000.0, w.Name + " " + w.Step.ToString("F0", IC)));
        }
    }
}
