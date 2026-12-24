using System;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // The rule of a direct landing that turns its way in instead of waiting (LandingAim), on plain numbers.
    public class LandingAimTests
    {
        private const double Day = 1210000.0; // Moho's
        private const double Cadence = 2909172.4;

        private static LandingTurnHold.Terms Terms(double day, double first = 400000.0)
            => new LandingTurnHold.Terms { FirstHoldSeconds = first, CadenceSeconds = Cadence, TargetDaySeconds = day };

        // catches: a sign or half-turn slip that leaves the clock waiting, or snaps to a whole day's wait.
        [Fact]
        public void TheGroundTurn_LeavesNoWait_InAnyWindow()
        {
            LandingTurnHold.Terms t = Terms(Day);
            for (long w = 0; w <= 200; w++)
            {
                double psi = t.GroundTurn(w);
                Assert.InRange(psi, -180.0, 180.0);
                Assert.Equal(0.0, t.HoldSeconds(w, psi));
                // A turn that is not the ground's keeps its wait: only the crumbs of the sum are dropped.
                Assert.True(t.HoldSeconds(w, psi + 0.001) > 1.0);
            }
        }

        [Fact]
        public void ATargetOfNoDay_OrNoHold_TurnsNothing()
        {
            Assert.False(default(LandingTurnHold.Terms).Usable);
            Assert.False(default(LandingTurnHold.Terms).EveryWindowTurns);
            Assert.False(Terms(double.PositiveInfinity).Usable);
            Assert.False(Terms(Day, 0.0).Usable);
            Assert.Equal(0.0, LandingTurnHold.GroundTurnDegrees(5.0, 0.0));
            Assert.Equal(0.0, LandingTurnHold.GroundTurnDegrees(double.NaN, Day));
            LandingAim.Window none = LandingAim.DecideWindow(default, 3, true, 10.0, default, null, default, default);
            Assert.False(none.TurnsTheWayIn);
            Assert.True(double.IsNaN(none.PsiDeg));
        }

        [Theory]
        [InlineData(65517.859375, false)] // Duna
        [InlineData(84600.0, false)] // Ike-like, still under a day
        [InlineData(86400.0, false)]
        [InlineData(86401.0, true)]
        [InlineData(1210000.0, true)] // Moho
        public void OnlyABodyThatTurnsSlowerThanADay_TurnsEveryWindow(double day, bool every)
            => Assert.Equal(every, Terms(day).EveryWindowTurns);

        // A target circling the Sun; the solver flies straight lines, so arriving later is slower and cheaper
        // at the start and the arrival costs what the target's own speed adds.
        private static OrbitArrivalTurn.ShellInputs Inputs(Func<double, bool> solves) => new OrbitArrivalTurn.ShellInputs
        {
            Mu = 1.0,
            DepartureUT = 0.0,
            TofSeconds = 100.0,
            R1 = Vector3d.zero,
            LaunchVelocity = Vector3d.zero,
            TargetPos = new Vector3d(100000.0, 0.0, 0.0),
            TargetVel = Vector3d.zero,
            TargetPositionAtUT = ut => new Vector3d(100000.0 + 5000.0 * (ut - 100.0), 0.0, 0.0),
            Solver = new Straight { Solves = solves },
        };

        private sealed class Straight : ITransferSolver
        {
            internal Func<double, bool> Solves;
            public bool Solve(double mu, Vector3d r1, Vector3d r2, double tof, bool prograde, Vector3d normal,
                out Vector3d v1, out Vector3d v2)
            {
                v1 = v2 = (r2 - r1) / tof;
                return Solves(tof);
            }
        }

        // catches: a window that cannot arrive later at all (no path) reading as free.
        [Fact]
        public void ArrivingLater_IsPricedAgainstTheWindowsOwnPath()
        {
            Func<double, Vector3d> still = ut => Vector3d.zero;
            var none = default(LandingAim.End);
            // 1000 m/s now; 100 s later 600 km in 200 s: 3000 m/s at both ends.
            Assert.Equal(4000.0, LandingAim.ExtraCostOfArrivingLater(Inputs(t => true), still, 100.0, none, none), 6);
            Assert.Equal(0.0, LandingAim.ExtraCostOfArrivingLater(Inputs(t => true), still, 0.0, none, none));
            Assert.Equal(double.PositiveInfinity,
                LandingAim.ExtraCostOfArrivingLater(Inputs(t => t < 150.0), still, 100.0, none, none));
            Assert.Equal(double.PositiveInfinity,
                LandingAim.ExtraCostOfArrivingLater(Inputs(t => true), null, 100.0, none, none));
        }

        // From a parking orbit a burn far away is worth less: the deep start hides most of it.
        [Fact]
        public void ABurnNearABody_CostsLessThanTheSpeedItAdds()
        {
            const double kerbinMu = 3.5316e12, kerbinRadius = 600000.0;
            double slow = LandingAim.BurnMetersPerSecond(1000.0, kerbinMu, kerbinRadius);
            double fast = LandingAim.BurnMetersPerSecond(1100.0, kerbinMu, kerbinRadius);
            Assert.InRange(fast - slow, 1.0, 100.0);
            Assert.Equal(1000.0, LandingAim.BurnMetersPerSecond(1000.0, 0.0, 0.0));
        }

        // catches: a cheap window that stops waiting, a dear or unsolved one that keeps waiting, and a slow
        // target asking the price.
        [Theory]
        [InlineData(65517.859375, true, 1e-6, false)]
        [InlineData(65517.859375, true, 5000.0, true)]
        [InlineData(65517.859375, false, 1e-6, true)]
        [InlineData(1210000.0, true, 1e-6, true)]
        public void AWindowTurnsItsWayIn_WhenWaitingIsNotCheap(double day, bool met, double targetSpeed, bool turns)
        {
            OrbitArrivalTurn.ShellInputs i = Inputs(t => true);
            i.TargetPos = new Vector3d(1.0, 0.0, 0.0);
            i.TargetPositionAtUT = ut => new Vector3d(1.0 + targetSpeed * (ut - 100.0), 0.0, 0.0);
            LandingTurnHold.Terms terms = Terms(day, 30000.0);
            LandingAim.Window w = LandingAim.DecideWindow(terms, 2, met, 12.0, i, ut => Vector3d.zero, default, default);
            Assert.Equal(turns, w.TurnsTheWayIn);
            Assert.Equal(met ? terms.HoldSeconds(2, 12.0) : terms.HoldSeconds(2), w.WaitSeconds);
            Assert.Equal(turns ? terms.GroundTurn(2) : double.NaN, w.PsiDeg);
        }

        [Fact]
        public void ASteepPath_IsRefusedOnlyAgainstTheWindowsOwn()
        {
            Assert.False(LandingAim.IsTooSteep(24.0, true, 20.0));
            Assert.True(LandingAim.IsTooSteep(20.0 + OrbitArrivalTurn.KeepOneArcDeg + 0.1, true, 20.0));
            Assert.False(LandingAim.IsTooSteep(83.0, false, double.NaN));
        }

        [Fact]
        public void TheLine_NamesTheWay()
            => Assert.Equal(
                "landing place: member=m window=4 way=turned-way-in-edge-jump psi=-12.500 wait=0.0 aimCost=250.0 corner=81.3 why=not-inbound",
                LandingAim.FormatLine("m", 4, LandingWay.JumpsAtEdge, -12.5, 0.0, 250.0, 81.3, "not-inbound"));
    }
}
