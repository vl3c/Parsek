using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Xunit;
using Crossing = Parsek.MapRender.SeamCrossingTracker.Crossing;
using Sample = Parsek.MapRender.SeamCrossingTracker.Sample;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.MapRender
{
    /// <summary>
    /// The crossing census (todo FLYBY-SEAM-CENSUS-MISSES-JUMPS): every change of the drawn orbit's
    /// body is measured once, in both directions and on every launch, or counted as not measured.
    /// </summary>
    [Collection("Sequential")]
    public class SeamCrossingTrackerTests : IDisposable
    {
        public void Dispose() => OptimizerRepeatPassSweepTests.Reset();

        // Conics sit still at x = semiMajorAxis, so the gap of a change is the difference of the two.
        private sealed class LineGeometry : SeamCrossingTracker.IGeometry
        {
            internal readonly Dictionary<string, double> Soi = new Dictionary<string, double>
            { { "Sun", double.PositiveInfinity }, { "Kerbin", 1e6 }, { "Mun", 1e4 }, { "Dres", 1e5 } };
            internal double Allowance;
            internal bool Fails;
            internal readonly List<(double Old, double New)> ReadAt = new List<(double, double)>();
            internal readonly HashSet<string> Next = new HashSet<string>(); // "a>b"
            internal readonly Dictionary<string, List<OrbitSegment>> Legs =
                new Dictionary<string, List<OrbitSegment>>();
            internal double Speed; // how far a conic has moved a second away from its epoch
            internal readonly Dictionary<string, double> Rates = new Dictionary<string, double>(); // or per body
            private double X(OrbitSegment o, double ut) => o.semiMajorAxis
                + (Rates.TryGetValue(o.bodyName, out double r) ? r : Speed) * (ut - o.epoch);
            internal double BodiesAt;
            public bool TryGapMeters(
                OrbitSegment a, double oldUT, OrbitSegment b, double newUT, double liveUT, out double m)
            {
                ReadAt.Add((oldUT, newUT));
                BodiesAt = liveUT;
                m = Math.Abs(X(a, oldUT) - X(b, newUT));
                return !Fails;
            }
            public double SoiRadius(string body) => Soi.TryGetValue(body, out double r) ? r : double.NaN;
            public double PhaseLockAllowance(string body, double shift) => Allowance;
            public bool TryNextRecording(string rec, out string next, out IReadOnlyList<OrbitSegment> legs)
            {
                next = Next.FirstOrDefault(n => n.StartsWith(rec + ">", StringComparison.Ordinal))?.Substring(rec.Length + 1);
                legs = next != null && Legs.TryGetValue(next, out List<OrbitSegment> l) ? l : null;
                return next != null;
            }
        }

        private readonly LineGeometry geometry = new LineGeometry();
        private readonly List<Crossing> found = new List<Crossing>();
        private readonly SeamCrossingTracker tracker;

        public SeamCrossingTrackerTests() { tracker = new SeamCrossingTracker(geometry); }

        private static OrbitSegment Leg(double start, double end, string body, double x) => new OrbitSegment
        { startUT = start, endUT = end, epoch = start, bodyName = body, semiMajorAxis = x };

        // Kerbin to 200, the Sun to 450, Dres to 600; each leg starts where the last one ended.
        private static List<OrbitSegment> FlyBy() => new List<OrbitSegment>
        { Leg(100, 200, "Kerbin", 5e6), Leg(200, 450, "Sun", 5e6), Leg(450, 600, "Dres", 5e6) };

        // The orbit as the icon drive leaves it: its epoch moved by the shift.
        private Sample At(double head, OrbitSegment drawn, List<OrbitSegment> legs, uint pid = 1,
            string cycle = "o0", double shift = 1000, string rec = "a") => new Sample
        {
            Pid = pid, RecId = rec, Cycle = cycle, HeadUT = head, Shift = shift, Conic = Baked(drawn, shift),
            OnConic = true, Segments = legs,
        };

        // The orbit before its first drive, as a new map vessel carries it: the recorded epoch.
        private Sample RawAt(double head, OrbitSegment drawn, List<OrbitSegment> legs, uint pid = 1,
            string cycle = "o0", double shift = 1000, string rec = "a")
        {
            Sample s = At(head, drawn, legs, pid, cycle, shift, rec);
            s.Conic = drawn;
            return s;
        }

        private void See(Sample s) => tracker.Observe(s, found);

        private void Fly(List<OrbitSegment> legs, IEnumerable<double> heads, Func<OrbitSegment, OrbitSegment> draw = null,
            string cycle = "o0", double shift = 1000, uint pid = 1)
        {
            foreach (double h in heads)
            {
                OrbitSegment leg = legs[MapRenderProbe.FindCoveringOrbitSegmentIndex(legs, h)];
                See(At(h, draw != null ? draw(leg) : leg, legs, pid, cycle, shift));
            }
        }

        private static IEnumerable<double> Steps(double from, double to, double step)
        {
            for (double t = from; t <= to; t += step) yield return t;
        }

        // The Sun and Dres legs drawn off by a tenth of the smaller sphere at each change.
        private static OrbitSegment Displaced(OrbitSegment leg)
        {
            if (leg.bodyName == "Sun") leg.semiMajorAxis += 1e5;
            return leg;
        }

        [Fact]
        public void EveryChange_IsMeasuredAtItsRecordedInstant_ArrivalAndDepartureAlike()
        {
            Fly(FlyBy(), Steps(150, 550, 7));

            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.All(found, c => Assert.Equal(SeamCrossingTracker.VerdictClean, c.Verdict));
            Assert.Equal(new[] { (1200.0, 1200.0), (1450.0, 1450.0) }, geometry.ReadAt);
            // Over the finite sphere: the one left on the way out, the one entered on the way in.
            Assert.Equal(new[] { "Kerbin", "Dres" }, found.Select(c => c.SoiBody));
            Assert.Equal("seam-crossing census crossings=2 measured=2 jumps=0 phaseLocked=0 clean=2 unmeasured=0",
                tracker.FormatCensus());
        }

        [Fact]
        public void AJump_IsCountedOnTheWayOutAndOnTheWayIn()
        {
            Fly(FlyBy(), Steps(150, 550, 7), Displaced);

            Assert.Equal(new[] { 0.1, 1.0 }, found.Select(c => c.Ratio));
            Assert.All(found, c => Assert.Equal(SeamCrossingTracker.VerdictJump, c.Verdict));
            Assert.Equal(2, tracker.Jumps);
        }

        [Fact]
        public void ALaterLaunchOnTheSameGhost_IsCountedAgain_AndARestartIsNoChange()
        {
            Fly(FlyBy(), Steps(150, 550, 7), Displaced, "u0", 1000);
            Fly(FlyBy(), Steps(150, 550, 7), Displaced, "u1", 1500); // Dres back to Kerbin: a restart

            Assert.Equal(4, tracker.Jumps);
            Assert.Equal(4, tracker.Crossings);
            Assert.Equal(new[] { "u0", "u0", "u1", "u1" }, found.Select(c => c.Cycle));
        }

        // catches: a restart joined to the flight before it, whose changes would then not be counted at all. The
        // loop's name follows the live clock each frame, the shift only each half second; a loop switched off and
        // on starts again under the same name.
        [Theory]
        [InlineData("u1", 5)]
        [InlineData("u0", 0)]
        public void ARestart_IsCountedAgain_WhenTheNameComesEarlyOrStaysTheSame(string next, int framesOnTheOldShift)
        {
            List<OrbitSegment> legs = FlyBy();
            Fly(legs, Steps(150, 550, 7), Displaced, "u0", 1000);
            Fly(legs, Steps(551, 550 + framesOnTheOldShift, 1), Displaced, next, 1000);
            Fly(legs, Steps(150, 550, 7), Displaced, next, 1500);

            Assert.Equal(4, tracker.Jumps);
            Assert.Equal(4, tracker.Crossings);
        }

        [Fact]
        public void CopiesAreCountedOneByOne()
        {
            Fly(FlyBy(), Steps(440, 460, 5), Displaced, "o0", 1000, pid: 1);
            Fly(FlyBy(), Steps(340, 360, 5), Displaced, "o1", 1100, pid: 2);
            Assert.Equal(1u, Assert.Single(found).Pid);
            Fly(FlyBy(), Steps(440, 460, 5), Displaced, "o1", 1100, pid: 2);
            Assert.Equal(new uint[] { 1, 2 }, found.Select(c => c.Pid));
        }

        [Fact]
        public void AHoldAcrossTheSeam_ReadsEachOrbitOnItsOwnClock()
        {
            List<OrbitSegment> legs = FlyBy();
            See(At(199, legs[0], legs, shift: 1000));
            for (int i = 0; i < 50; i++) See(At(199, legs[0], legs, shift: 1000 + i));
            See(At(201, legs[1], legs, shift: 1050));

            Assert.Single(found);
            Assert.Equal((200.0 + 1049, 200.0 + 1050), Assert.Single(geometry.ReadAt));
        }

        // A wait next to a change: the inner body is taken at the live instant of the frame on the outer orbit,
        // the only side with a place of its own in space.
        [Fact]
        public void AWaitOnThePlanetAfterTheEntry_ReadsThePlanetAtTheEntry()
        {
            List<OrbitSegment> legs = FlyBy();
            See(At(449, legs[1], legs, shift: 1000));
            See(At(450, legs[2], legs, shift: 1400)); // 400 s into the wait on the first frame of it

            Crossing c = Assert.Single(found);
            Assert.Equal(1450.0, geometry.BodiesAt);
            Assert.Equal((450.0 + 1000, 450.0 + 1400), Assert.Single(geometry.ReadAt));
            Assert.Contains(" recordedUT=450.0 liveUT=1450.0 ", SeamCrossingTracker.FormatCrossing(c));
        }

        [Fact]
        public void AWaitOnTheSunSideOfTheEntry_ReadsThePlanetAtTheEndOfTheWait()
        {
            List<OrbitSegment> legs = FlyBy();
            foreach (double shift in new[] { 1000.0, 1200, 1399 })
                See(At(449.9, legs[1], legs, shift: shift));
            See(At(451, legs[2], legs, shift: 1400));

            Assert.Single(found);
            Assert.Equal(450.0 + 1399, geometry.BodiesAt);
        }

        [Fact]
        public void AWaitBeforeTheExit_ReadsThePlanetWhereTheShipLeavesIt()
        {
            List<OrbitSegment> legs = FlyBy();
            See(At(199, legs[0], legs, shift: 1000));
            See(At(201, legs[1], legs, shift: 1400));

            Assert.Single(found);
            Assert.Equal(200.0 + 1400, geometry.BodiesAt);
        }

        [Fact]
        public void APhaseLockedResidual_IsNeitherCleanNorAJump()
        {
            geometry.Allowance = 0.12;
            Fly(FlyBy(), Steps(150, 250, 7), Displaced);
            Crossing c = Assert.Single(found);
            Assert.Equal(SeamCrossingTracker.VerdictPhaseLocked, c.Verdict);
            Assert.Equal(1, tracker.PhaseLocked);
            Assert.Equal(0, tracker.Jumps + tracker.Clean);
        }

        // ------------------------------------------------------------ never clean unless measured

        private void AssertNotMeasured(params string[] whys)
        {
            Assert.Equal(whys, found.Select(c => c.Why));
            Assert.All(found, c => Assert.Equal(SeamCrossingTracker.VerdictUnmeasured, c.Verdict));
            Assert.Equal(whys.Length, tracker.Unmeasured);
            Assert.Equal(0, tracker.Measured);
        }

        [Fact]
        public void AStepOverTwoChanges_CountsBothAsNotMeasured()
        {
            Fly(FlyBy(), new[] { 150.0, 500.0 });
            AssertNotMeasured(SeamCrossingTracker.WhySeveralSeams, SeamCrossingTracker.WhySeveralSeams);
            Assert.EndsWith(" unmeasured=2 unmeasured.several-seams-in-step=2", tracker.FormatCensus());
        }

        [Fact]
        public void AStepOverTwoChanges_CountsNoThird_WhenTheOrbitTurnsAFrameLater()
        {
            List<OrbitSegment> legs = FlyBy();
            See(At(150, legs[0], legs));
            See(At(500, legs[0], legs));
            See(At(501, legs[2], legs));
            AssertNotMeasured(SeamCrossingTracker.WhySeveralSeams, SeamCrossingTracker.WhySeveralSeams);

            found.Clear();
            geometry.Next.Add("c>d");
            var next = new List<OrbitSegment> { Leg(200, 300, "Sun", 5e6), Leg(300, 400, "Dres", 5e6) };
            See(At(199, First[0], First, pid: 9, rec: "c"));
            See(At(350, First[0], next, pid: 9, rec: "d"));
            See(At(351, next[1], next, pid: 9, rec: "d"));
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
        }

        [Fact]
        public void AStepOutAndBackToTheSameBody_IsNotSilent()
        {
            var legs = new List<OrbitSegment>
            { Leg(100, 200, "Kerbin", 5e6), Leg(200, 300, "Mun", 5e6), Leg(300, 400, "Kerbin", 5e6) };
            Fly(legs, new[] { 150.0, 350.0 });
            AssertNotMeasured(SeamCrossingTracker.WhySeveralSeams, SeamCrossingTracker.WhySeveralSeams);
        }

        [Fact]
        public void AStepFromAnEarlierOrbitOfTheOldBody_IsNotMeasured()
        {
            // A parking orbit is not the leg that ends at the change.
            var legs = new List<OrbitSegment>
            { Leg(100, 150, "Kerbin", 7e5), Leg(150, 200, "Kerbin", 5e6), Leg(200, 300, "Sun", 5e6) };
            Fly(legs, new[] { 120.0, 250.0 });
            AssertNotMeasured(SeamCrossingTracker.WhyOldLeg);
        }

        [Fact]
        public void AStepToALaterOrbitOfTheNewBody_IsNotMeasured()
        {
            var legs = new List<OrbitSegment>
            { Leg(100, 200, "Kerbin", 5e6), Leg(200, 250, "Sun", 5e6), Leg(250, 300, "Sun", 9e6) };
            Fly(legs, new[] { 190.0, 280.0 });
            AssertNotMeasured(SeamCrossingTracker.WhyNewLeg);
        }

        [Fact]
        public void TwoStoredPiecesOfOneCoast_AreOneLeg()
        {
            var legs = new List<OrbitSegment>
            { Leg(100, 150, "Kerbin", 5e6), Leg(150, 200, "Kerbin", 5e6), Leg(200, 250, "Sun", 5e6), Leg(250, 300, "Sun", 5e6) };
            Fly(legs, new[] { 120.0, 280.0 });
            Assert.Equal(SeamCrossingTracker.VerdictClean, Assert.Single(found).Verdict);
        }

        [Fact]
        public void AnOrbitThatKeepsTheOldBody_IsReportedOnce()
        {
            List<OrbitSegment> legs = FlyBy();
            for (int i = 0; i < 200; i++) See(At(190 + i, legs[0], legs));
            AssertNotMeasured(SeamCrossingTracker.WhyBodyNotChanged);
        }

        [Fact]
        public void AnOrbitAFewFramesLate_IsStillMeasuredAtTheSeam()
        {
            List<OrbitSegment> legs = FlyBy();
            for (int i = 0; i < 5; i++) See(At(198 + i, legs[0], legs));
            See(At(203, legs[1], legs));
            Assert.True(Assert.Single(found).AtRecordedSeam);
            Assert.Equal((1200.0, 1200.0), Assert.Single(geometry.ReadAt));
        }

        [Fact]
        public void AGhostOffItsOrbitAcrossTheSeam_IsMeasuredWhenItIsBack_OrCountedWhenItNeverIs()
        {
            List<OrbitSegment> legs = FlyBy();
            See(At(190, legs[0], legs));
            Sample off = At(195, legs[0], legs);
            off.OnConic = false;
            See(off);
            off.HeadUT = 205;
            See(off);
            Assert.Empty(found);
            See(At(210, legs[1], legs));
            Assert.Equal(SeamCrossingTracker.VerdictClean, Assert.Single(found).Verdict);

            found.Clear();
            off.HeadUT = 455;
            See(off);
            tracker.BeginFrame(new HashSet<uint>(), found);
            tracker.BeginFrame(new HashSet<uint>(), found);
            Assert.Equal(SeamCrossingTracker.WhyNotDrawnAfter, Assert.Single(found).Why);
        }

        [Fact]
        public void ARecordedHoleLongerThanTheLimit_AndUnreadableGeometry_AreNotMeasured()
        {
            var legs = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6), Leg(900, 1900, "Sun", 5e6) };
            Fly(legs, new[] { 190.0, 950.0 });
            geometry.Fails = true;
            Fly(FlyBy(), new[] { 190.0, 210.0 }, pid: 2);
            AssertNotMeasured(SeamCrossingTracker.WhyRecordedGap, SeamCrossingTracker.WhyNoGeometry);
        }

        [Fact]
        public void AReaimedGhost_IsReadOnTheFrame_OnlyWhenTheStepIsShort()
        {
            List<OrbitSegment> legs = FlyBy();
            Sample a = At(180, legs[0], legs), b = At(190, legs[1], legs);
            a.Reaimed = b.Reaimed = true;
            See(a);
            See(b);
            Crossing c = Assert.Single(found);
            Assert.False(c.AtRecordedSeam);
            Assert.Equal((1190.0, 1190.0), Assert.Single(geometry.ReadAt));

            found.Clear();
            Sample far = At(1200, legs[2], legs);
            far.Reaimed = true;
            See(far);
            Assert.Equal(SeamCrossingTracker.WhyReaimed, Assert.Single(found).Why);
        }

        // ------------------------------------------------------------ the next recording

        [Theory]
        [InlineData(true, 1000, "o0", "o0", 1)]
        [InlineData(false, 1000, "o0", "o0", 0)]  // another vessel
        [InlineData(true, 3000, "o0", "o1", 0)]   // another launch
        [InlineData(true, 3000, "r0", "r0", 0)]   // so is this: r counts restarts per map vessel
        public void AChangeAtAHandOver_IsMeasuredAgainstThePreviousRecording(
            bool sameVessel, double nextShift, string cycle, string nextCycle, int expected)
        {
            if (sameVessel) geometry.Next.Add("a>b");
            var first = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6) };
            var second = new List<OrbitSegment> { Leg(201, 400, "Sun", 5.1e6) };
            See(At(195, first[0], first, pid: 1, rec: "a", cycle: cycle));
            tracker.BeginFrame(new HashSet<uint>(), found);
            See(At(205, second[0], second, pid: 2, rec: "b", shift: nextShift, cycle: nextCycle));

            Assert.Equal(expected, found.Count);
            if (expected == 1)
            {
                Assert.Equal(SeamCrossingTracker.VerdictJump, found[0].Verdict);
                Assert.Equal(0.1, found[0].Ratio, 6);
                Assert.Contains(" fromRecId=a", SeamCrossingTracker.FormatCrossing(found[0]));
            }
        }

        [Fact]
        public void OneGhostWalkingToTheNextRecording_IsAHandOverToo()
        {
            geometry.Next.Add("a>b");
            var first = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6) };
            var second = new List<OrbitSegment> { Leg(200, 400, "Sun", 5e6) };
            See(At(195, first[0], first, rec: "a"));
            See(At(205, second[0], second, rec: "b"));
            Assert.Equal(SeamCrossingTracker.VerdictClean, Assert.Single(found).Verdict);
        }

        // catches: the map vessel of the flight's last recording is kept, hidden, into the next launch and reads as on it;
        // it took the flight over, and the changes on the way were counted at the dock, unmeasured.
        [Fact]
        public void AHiddenMapVesselOfTheLaunchBefore_TakesNoFlightOver()
        {
            geometry.Next.Add("a>b");
            List<OrbitSegment> legs = FlyBy();
            var last = new List<OrbitSegment> { Leg(600, 700, "Dres", 5e6) };
            See(At(650, last[0], last, pid: 2, rec: "b", cycle: "u0"));
            See(At(110, legs[0], legs, pid: 1, rec: "a", cycle: "u1", shift: 3000));
            Sample hidden = At(110, last[0], last, pid: 2, rec: "b", cycle: "u1", shift: 3000);
            hidden.OnConic = false;
            See(hidden);
            Fly(legs, Steps(190, 590, 5), null, "u1", 3000);
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.All(found, c => Assert.Equal(SeamCrossingTracker.VerdictClean, c.Verdict));

            See(At(610, last[0], last, pid: 2, rec: "b", cycle: "u1", shift: 3000));
            Assert.Equal(2, tracker.Crossings);
        }

        [Fact]
        public void TheSameFlightOnANewMapVessel_KeepsItsPlace()
        {
            List<OrbitSegment> legs = FlyBy();
            See(At(195, legs[0], legs, pid: 1));
            tracker.BeginFrame(new HashSet<uint>(), found);
            See(At(205, legs[1], legs, pid: 2));
            Assert.Equal(SeamCrossingTracker.VerdictClean, Assert.Single(found).Verdict);
        }

        // Two recordings of one vessel that meet exactly: Kerbin to 200, then the Sun.
        private static readonly List<OrbitSegment> First = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6) };
        private static readonly List<OrbitSegment> Second = new List<OrbitSegment> { Leg(200, 400, "Sun", 5e6) };

        private Crossing OneVerdict(string verdict)
        {
            Crossing c = Assert.Single(found);
            Assert.Equal(verdict, c.Verdict);
            Assert.Equal(1, tracker.Crossings);
            return c;
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AHandOverOntoANewMapVessel_IsReadOnTheClockItsOrbitIsOn(bool rawFirstFrame)
        {
            // The conics move 1 m a second and meet at 200 on the recorded clock. A new map vessel's
            // orbit has the recorded epoch until its first drive; read at the live instant it would
            // sit 50,000 s away.
            geometry.Next.Add("a>b");
            geometry.Speed = 1.0;
            var second = new List<OrbitSegment> { Leg(200, 400, "Sun", 5e6 + 100) };
            const double shift = 50000.0;
            See(At(199, First[0], First, pid: 1, rec: "a", shift: shift));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(rawFirstFrame
                ? RawAt(201, second[0], second, pid: 2, rec: "b", shift: shift)
                : At(201, second[0], second, pid: 2, rec: "b", shift: shift));
            See(At(202, second[0], second, pid: 2, rec: "b", shift: shift));

            Assert.Equal(0.0, OneVerdict(SeamCrossingTracker.VerdictClean).Ratio);
            Assert.Equal((200.0 + shift, rawFirstFrame ? 200.0 : 200.0 + shift), Assert.Single(geometry.ReadAt));
            Assert.Equal(200.0 + shift, geometry.BodiesAt); // the bodies stand where they are now
        }

        [Fact]
        public void TheSameFlightOnANewMapVessel_IsReadOnTheClockItsOrbitIsOn()
        {
            List<OrbitSegment> legs = FlyBy();
            geometry.Speed = 50.0;
            legs[1] = Leg(200, 450, "Sun", 5e6 + 5000);
            See(At(195, legs[0], legs, pid: 1));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(RawAt(205, legs[1], legs, pid: 2));
            OneVerdict(SeamCrossingTracker.VerdictClean);
        }

        [Fact]
        public void AnOrbitOnNeitherClock_WaitsForOneThatIs()
        {
            geometry.Next.Add("a>b");
            OrbitSegment odd = Second[0];
            odd.epoch = 77777;
            See(At(199, First[0], First, rec: "a"));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(RawAt(201, odd, Second, pid: 2, rec: "b"));
            Assert.Empty(found);
            See(At(202, Second[0], Second, pid: 2, rec: "b"));
            OneVerdict(SeamCrossingTracker.VerdictClean);
        }

        [Theory]
        [InlineData(true)]   // at a hand-over
        [InlineData(false)]  // inside one recording
        public void AnOrbitThatStaysOnNeitherClock_IsNotMeasured_Once(bool handOver)
        {
            geometry.Next.Add("a>b");
            List<OrbitSegment> legs = handOver ? Second : FlyBy();
            OrbitSegment odd = Leg(200, 400, "Sun", 5e6);
            odd.epoch = 77777;
            See(At(199, handOver ? First[0] : legs[0], handOver ? First : legs, rec: "a"));
            for (int i = 0; i < 100; i++)
                See(RawAt(201 + i, odd, legs, rec: handOver ? "b" : "a"));
            AssertNotMeasured(SeamCrossingTracker.WhyOrbitClock);
            Assert.Equal(handOver ? "a" : null, found[0].FromRecId);
        }

        // The coast to the moon meets its orbit at 200 and turns a corner of 10 m/s there; the first frame past it is 30 s late.
        [Theory]
        [InlineData("Mun", 200.0, 0.0, true)]
        [InlineData("Mun", 200.0, 0.0, true, 1.5e-8)] // a launch that arrived later: its lead is two clocks apart
        [InlineData("Mun", 200.0, 0.0, false, 5.0)]
        [InlineData("Mun", 199.98, 0.0, true)]   // the one frame a recorder leaves out where the body changes
        [InlineData("Mun", 199.0, 0.0, false)]   // the orbits do not meet in time
        [InlineData("Mun", 200.0, 5.0, false)]   // the clock stood between the frames
        [InlineData("Sun", 200.0, 0.0, false)]   // the edge of a planet's own sphere
        public void AReaimedGhostAtAMoonsEdge_IsReadWhereTheOrbitsMeet(string to, double coastEnds, double stood, bool atEdge, double lead = 0.0)
        {
            var legs = new List<OrbitSegment> { Leg(100, coastEnds, "Kerbin", 5e6), Leg(200, 400, to, 5e6 + 1000.0) };
            geometry.Rates["Kerbin"] = 10.0;
            Sample before = At(190, legs[0], legs), after = At(230, legs[1], legs, shift: 1000.0 + stood);
            before.Seed = legs[0];
            after.Seed = legs[1];
            before.Reaimed = after.Reaimed = true;
            before.LeadSeconds = after.LeadSeconds = lead;
            See(before);
            See(after);

            Crossing c = Assert.Single(found);
            Assert.Equal(atEdge, c.AtRecordedSeam);
            Assert.Equal(atEdge ? 200.0 : 230.0, c.RecordedUT);
            Assert.Equal(atEdge ? 0.0 : 300.0, c.GapMeters, 6);
        }

        [Fact]
        public void AReaimedOrbit_IsReadAgainstTheOrbitTheMapIsToDraw()
        {
            List<OrbitSegment> legs = FlyBy();
            // Aimed arcs: no recorded leg has their epochs.
            OrbitSegment outbound = Leg(100, 200, "Kerbin", 5e6), transfer = Leg(200, 450, "Sun", 5e6);
            outbound.epoch = 5000;
            transfer.epoch = 6000;
            Sample Aimed(Sample s, OrbitSegment? seed)
            {
                s.Reaimed = true;
                s.Seed = seed;
                return s;
            }
            See(Aimed(At(198, outbound, legs), outbound));
            // The orbit is a frame behind its seed: the frame before still stands for the old side.
            See(Aimed(At(199, outbound, legs), transfer));
            See(Aimed(RawAt(201, transfer, legs), transfer));
            Assert.False(OneVerdict(SeamCrossingTracker.VerdictClean).AtRecordedSeam);
            Assert.Equal((1201.0, 201.0), Assert.Single(geometry.ReadAt));
        }

        // The ship changes its speed at the edge (an aimed coast), and the clock jumps 90 s past it.
        // catches: that step counted as a jump, and a real jump at the edge explained away by it.
        [Theory]
        [InlineData(0.0, false, SeamCrossingTracker.VerdictClean)]
        [InlineData(0.0, true, SeamCrossingTracker.VerdictClean)]
        [InlineData(3e4, false, SeamCrossingTracker.VerdictJump)]
        [InlineData(0.0, false, SeamCrossingTracker.VerdictClean, 1.5e-8)] // a launch that arrives later, at the edge it leaves by
        [InlineData(0.0, false, SeamCrossingTracker.VerdictJump, 5.0)]     // the clock stood
        public void AReaimedChangeWithAStepInSpeed_IsReadWhereTheOrbitsMeet(double apart, bool frameBehind, string verdict, double lead = 0.0)
        {
            List<OrbitSegment> legs = FlyBy();
            OrbitSegment outbound = Leg(100, 200, "Kerbin", 5e6), transfer = Leg(200, 450, "Sun", 5e6 + 4e4 + apart);
            geometry.Rates["Kerbin"] = 400.0;
            geometry.Rates["Sun"] = 1000.0;
            Sample a = At(190, outbound, legs), b = At(290, transfer, legs);
            a.Reaimed = b.Reaimed = true;
            a.Seed = outbound;
            b.Seed = transfer;
            a.LeadSeconds = b.LeadSeconds = lead;
            a.ArrivesLater = b.ArrivesLater = lead != 0.0;
            See(a);
            if (frameBehind)
            {
                a = At(289, outbound, legs);
                a.Reaimed = true;
                a.Seed = transfer;
                See(a);
            }
            See(b);
            Crossing c = OneVerdict(verdict);
            Assert.Equal(verdict == SeamCrossingTracker.VerdictClean, c.AtRecordedSeam);
            Assert.Equal(c.AtRecordedSeam ? 200.0 : 290.0, c.RecordedUT);
            Assert.Equal(c.AtRecordedSeam ? 0.0 : apart + 90.0 * 600.0, c.GapMeters, 3);
        }

        [Fact]
        public void AHandOverOnAKeptMapVessel_IsJudgedOnce_WhenItsOrbitTurns()
        {
            // The vessel is given the next recording while its orbit is still the previous one's.
            geometry.Next.Add("a>b");
            See(At(199, First[0], First, rec: "a"));
            See(At(201, First[0], Second, rec: "b"));
            Assert.Empty(found);
            See(At(202, Second[0], Second, rec: "b"));
            See(At(203, Second[0], Second, rec: "b"));

            Crossing c = OneVerdict(SeamCrossingTracker.VerdictClean);
            Assert.True(c.AtRecordedSeam);
            Assert.Equal("a", c.FromRecId);
            Assert.Equal("seam-crossing census crossings=1 measured=1 jumps=0 phaseLocked=0 clean=1 unmeasured=0",
                tracker.FormatCensus());
        }

        [Fact]
        public void AKeptMapVesselThatNeverTurns_IsNotMeasured_AndALateTurnIsNotASecondChange()
        {
            geometry.Next.Add("a>b");
            See(At(199, First[0], First, rec: "a"));
            for (int i = 0; i < 40; i++) See(At(201 + i, First[0], Second, rec: "b"));
            AssertNotMeasured(SeamCrossingTracker.WhyBodyNotChanged);
            Assert.Equal("Kerbin>Sun", found[0].FromBody + ">" + found[0].ToBody);
            See(At(250, Second[0], Second, rec: "b"));
            Assert.Equal(1, tracker.Crossings);
        }

        [Fact]
        public void AnOrbitThatTurnsAfterItsChangeWasCounted_IsNotASecondChange()
        {
            List<OrbitSegment> legs = FlyBy();
            for (int i = 0; i < 40; i++) See(At(199 + i, legs[0], legs));
            See(At(250, legs[1], legs));
            AssertNotMeasured(SeamCrossingTracker.WhyBodyNotChanged);
            See(At(455, legs[2], legs)); // and the next one is measured
            Assert.Equal(SeamCrossingTracker.VerdictClean, found[1].Verdict);
        }

        [Fact]
        public void AHandOverWhoseGhostGoesBeforeItTurns_IsCountedOnce()
        {
            geometry.Next.Add("a>b");
            See(At(199, First[0], First, rec: "a"));
            See(At(201, First[0], Second, rec: "b"));
            tracker.BeginFrame(new HashSet<uint>(), found);
            AssertNotMeasured(SeamCrossingTracker.WhyNotDrawnAfter);
            See(At(203, Second[0], Second, pid: 2, rec: "b")); // back on another vessel
            Assert.Equal(1, tracker.Crossings);
        }

        [Fact]
        public void AStepOverAHandOverAndAChangeOnEachSide_CountsAllThree()
        {
            geometry.Next.Add("a>b");
            var first = new List<OrbitSegment> { Leg(50, 100, "Mun", 5e6), Leg(100, 200, "Kerbin", 5e6) };
            var second = new List<OrbitSegment> { Leg(200, 300, "Sun", 5e6), Leg(300, 400, "Dres", 5e6) };
            See(At(90, first[0], first, rec: "a"));
            See(At(350, second[1], second, rec: "b"));
            Assert.Equal(new[] { "Mun>Kerbin", "Kerbin>Sun", "Sun>Dres" },
                found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.Equal(3, tracker.Unmeasured);
        }

        [Fact]
        public void AMapVesselSwappedInsideOneFrame_KeepsTheCrossing()
        {
            // The old vessel is gone from the list of the frame that first shows the new one.
            List<OrbitSegment> legs = FlyBy();
            tracker.BeginFrame(new HashSet<uint> { 1 }, found);
            See(At(195, legs[0], legs, pid: 1));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(At(205, legs[1], legs, pid: 2));
            OneVerdict(SeamCrossingTracker.VerdictClean);
        }

        // ------------------------------------------------------------ one list over the recordings

        // The next recording's ghost: on the same map vessel, or on a new one after the old one went.
        private void SeeNext(bool sameVessel, double head, OrbitSegment drawn, List<OrbitSegment> legs, double shift)
        {
            if (!sameVessel) tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(At(head, drawn, legs, pid: sameVessel ? 1u : 2u, rec: "b", shift: shift));
        }

        public static IEnumerable<object[]> VesselsAndShifts() =>
            from vessel in new[] { true, false } from shift in new[] { 0.0, 1000.0 }
            select new object[] { vessel, shift };

        [Theory]
        [MemberData(nameof(VesselsAndShifts))]
        public void AStepOverTheOldRecordingsLastChange_IntoTheNextOne_CountsIt(bool sameVessel, double shift)
        {
            geometry.Next.Add("a>b");
            var a = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6), Leg(200, 300, "Mun", 5e6) };
            var b = new List<OrbitSegment> { Leg(300, 400, "Mun", 5e6) };
            See(At(190, a[0], a, shift: shift));
            SeeNext(sameVessel, 310, b[0], b, shift);
            Crossing c = OneVerdict(SeamCrossingTracker.VerdictClean); // one coast in two pieces
            Assert.Equal((200.0, "a", "b"), (c.RecordedUT, c.FromRecId, c.RecId));
        }

        [Theory]
        [MemberData(nameof(VesselsAndShifts))]
        public void AStepOverTheNextRecordingsFirstChange_CountsIt(bool sameVessel, double shift)
        {
            geometry.Next.Add("a>b");
            var a = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6) };
            var b = new List<OrbitSegment> { Leg(200, 300, "Kerbin", 6e6), Leg(300, 400, "Mun", 6e6) };
            See(At(190, a[0], a, shift: shift));
            SeeNext(sameVessel, 350, b[1], b, shift);
            // The leg before the change is not the one last drawn.
            Assert.Equal(SeamCrossingTracker.WhyOldLeg, OneVerdict(SeamCrossingTracker.VerdictUnmeasured).Why);
        }

        [Theory]
        [MemberData(nameof(VesselsAndShifts))]
        public void AChangeInAHoleBetweenTwoRecordings_IsCounted(bool sameVessel, double shift)
        {
            geometry.Next.Add("a>b");
            var a = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6) };
            var b = new List<OrbitSegment> { Leg(900, 1900, "Sun", 5e6) };
            See(At(199, a[0], a, shift: shift));
            SeeNext(sameVessel, 901, b[0], b, shift);
            Assert.Equal(SeamCrossingTracker.WhyRecordedGap, OneVerdict(SeamCrossingTracker.VerdictUnmeasured).Why);
        }

        [Theory]
        [InlineData(true, 0, 5e6)]
        [InlineData(true, 1000, 5e6)]
        [InlineData(false, 0, 5e6)]
        [InlineData(false, 1000, 5e6)]
        [InlineData(true, 1000, 6e6)]
        [InlineData(false, 1000, 6e6)]
        public void AnOrbitStillOnTheLegBeforeTheChange_IsNeverTheOldSideWhereItIsDrawn(
            bool sameVessel, double shift, double nextOrbit)
        {
            // Both conics move, at their own speeds, and meet at 200 alone: read anywhere else they are far apart.
            geometry.Next.Add("a>b");
            geometry.Rates["Kerbin"] = 10;
            geometry.Rates["Mun"] = 40;
            var a = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6), Leg(200, 3000, "Mun", 5e6 + 1000) };
            var b = new List<OrbitSegment> { Leg(3000, 9000, "Mun", nextOrbit) };
            if (nextOrbit == 5e6) b[0] = new OrbitSegment // the same coast, stored again
            { startUT = 3000, endUT = 9000, epoch = 200, bodyName = "Mun", semiMajorAxis = 5e6 + 1000 };
            See(At(190, a[0], a, shift: shift));
            Sample stale = At(4000, a[0], b, pid: sameVessel ? 1u : 2u, rec: "b", shift: shift);
            stale.Seed = a[0];
            if (!sameVessel) tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(stale);
            Assert.Empty(found);
            See(At(4001, b[0], b, pid: sameVessel ? 1u : 2u, rec: "b", shift: shift));
            See(At(4002, b[0], b, pid: sameVessel ? 1u : 2u, rec: "b", shift: shift));
            if (nextOrbit == 5e6)
                Assert.Equal(0.0, OneVerdict(SeamCrossingTracker.VerdictClean).Ratio);
            else
                Assert.Equal(SeamCrossingTracker.WhyNewLeg, OneVerdict(SeamCrossingTracker.VerdictUnmeasured).Why);
        }

        [Theory]
        [InlineData("u3", "o3", "a")]
        [InlineData("o3", "u3", "a")]
        [InlineData("r0", "o3", "a")]
        [InlineData("u3", "o3", "b")]
        public void ALaunchTokenThatChangesOnTheFrameOfAChange_KeepsTheChange(string before, string after, string rec)
        {
            geometry.Next.Add("a>b");
            See(At(199, First[0], rec == "a" ? FlyBy() : First, cycle: before));
            See(At(201, Second[0], rec == "a" ? FlyBy() : Second, cycle: after, rec: rec));
            OneVerdict(SeamCrossingTracker.VerdictClean);
        }

        [Fact]
        public void AHoldAcrossAHandOver_KeepsTheChange()
        {
            geometry.Next.Add("a>b");
            See(At(199, First[0], First, cycle: "u3", shift: 1000));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(At(201, Second[0], Second, pid: 2, rec: "b", cycle: "u3", shift: 5000));
            OneVerdict(SeamCrossingTracker.VerdictClean);
            Assert.Equal((1200.0, 5200.0), Assert.Single(geometry.ReadAt));
        }

        [Fact]
        public void ARecordingNoGhostWasSeenIn_IsWalkedToo()
        {
            geometry.Next.UnionWith(new[] { "a>b", "b>c" });
            geometry.Legs["b"] = Second;
            var third = new List<OrbitSegment> { Leg(400, 500, "Dres", 5e6) };
            See(At(199, First[0], First));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(At(450, third[0], third, pid: 2, rec: "c"));
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
            AssertNotMeasured(SeamCrossingTracker.WhySeveralSeams, SeamCrossingTracker.WhySeveralSeams);
        }

        [Fact]
        public void OfTwoFlightsThatMergeIntoARecording_TheOneLastDrawnGoesOn()
        {
            geometry.Next.UnionWith(new[] { "a>b", "c>b" });
            var docked = new List<OrbitSegment> { Leg(100, 200, "Mun", 5e6) };
            See(At(150, docked[0], docked, pid: 3, rec: "c"));
            tracker.BeginFrame(new HashSet<uint> { 1 }, found);
            See(At(199, First[0], First));
            tracker.BeginFrame(new HashSet<uint> { 2 }, found);
            See(At(201, Second[0], Second, pid: 2, rec: "b"));
            Assert.Equal("a", OneVerdict(SeamCrossingTracker.VerdictClean).FromRecId);
        }

        [Fact]
        public void AnOrbitDrawnLongPastItsLeg_IsNotThatLegs()
        {
            var legs = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6), Leg(200, 210, "Mun", 5e6) };
            See(At(190, legs[0], legs));
            for (int i = 0; i < 40; i++) See(At(900 + i, legs[1], legs));
            AssertNotMeasured(SeamCrossingTracker.WhyNewLeg);
        }

        [Fact]
        public void ANextRecordingNeverDrawnOnItsOrbit_StillCountsTheChangeIntoIt()
        {
            geometry.Next.Add("a>b");
            See(At(199, First[0], First));
            Sample off = At(210, Second[0], Second, rec: "b");
            off.OnConic = false;
            See(off);
            tracker.BeginFrame(new HashSet<uint>(), found);
            AssertNotMeasured(SeamCrossingTracker.WhyNotDrawnAfter);
        }

        [Fact]
        public void APredictedTailTheNextRecordingReplaced_IsNoChange()
        {
            geometry.Next.Add("a>b");
            var a = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6), Leg(260, 900, "Mun", 5e6) };
            var b = new List<OrbitSegment> { Leg(200, 300, "Kerbin", 6e6), Leg(300, 400, "Sun", 6e6) };
            See(At(190, a[0], a));
            See(At(290, b[0], b, rec: "b"));
            See(At(310, b[1], b, rec: "b"));
            Assert.Equal("Kerbin", OneVerdict(SeamCrossingTracker.VerdictClean).FromBody);
        }

        [Fact]
        public void TheOldMapVesselStillThere_CountsNothingMore_AndIsNotGoneOnWithAgain()
        {
            geometry.Next.Add("a>b");
            List<OrbitSegment> next = FlyBy().Skip(1).ToList();
            See(At(199, First[0], First));
            See(At(201, next[0], next, pid: 2, rec: "b"));
            See(At(448, next[0], next, pid: 2, rec: "b"));
            See(At(449, First[0], First));
            Assert.Single(found);
            tracker.BeginFrame(new HashSet<uint> { 1, 3 }, found);
            See(At(451, next[1], next, pid: 3, rec: "b"));
            tracker.BeginFrame(new HashSet<uint> { 3 }, found);
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.Equal(2, tracker.Clean);
        }

        [Fact]
        public void AnOrbitThatIsNotItsLegs_IsNoChangeByItself()
        {
            List<OrbitSegment> legs = FlyBy();
            // A new launch's first frame still shows the last one's orbit; a turn a frame early.
            See(At(150, legs[2], legs));
            See(At(151, legs[0], legs));
            See(At(199.9, legs[1], legs));
            Assert.Empty(found);
            See(At(200.1, legs[1], legs));
            Assert.True(OneVerdict(SeamCrossingTracker.VerdictClean).AtRecordedSeam);
            Assert.Equal((1200.0, 1200.0), Assert.Single(geometry.ReadAt));
        }

        [Fact]
        public void AReaimedFlight_CountsEachRecordedChangeOnce_AsItIsDrawn()
        {
            geometry.Next.Add("a>b");
            Sample Aimed(double head, OrbitSegment drawn, List<OrbitSegment> legs, string rec)
            {
                Sample s = At(head, drawn, legs, rec: rec);
                s.Reaimed = true;
                s.Seed = drawn;
                return s;
            }
            var a = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6), Leg(200, 450, "Sun", 5e6) };
            var b = new List<OrbitSegment> { Leg(450, 600, "Dres", 5e6), Leg(600, 700, "Sun", 5e6), Leg(700, 800, "Kerbin", 5e6) };
            See(Aimed(210, a[0], a, "a")); // past the recorded instant, not yet drawn
            See(Aimed(220, a[1], a, "a"));
            See(Aimed(460, a[1], b, "b")); // the next recording, still on the way
            See(Aimed(470, b[0], b, "b"));
            See(Aimed(480, b[0], b, "b"));
            See(Aimed(590, b[2], b, "b")); // early, over the Sun
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres", "Dres>Sun", "Sun>Kerbin" },
                found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.Equal(new[] { 220.0, 470.0 }, found.Take(2).Select(c => c.RecordedUT));
            Assert.Equal((2, 2), (tracker.Clean, tracker.Unmeasured));
            See(Aimed(790, b[2], b, "b")); // the recorded instants are not new changes
            tracker.BeginFrame(new HashSet<uint>(), found);
            Assert.Equal(4, tracker.Crossings);
        }

        [Fact]
        public void AReaimedFlightThatGoesBeforeItTurns_CountsTheChangeItsClockPassed()
        {
            List<OrbitSegment> legs = FlyBy();
            Sample s = At(210, legs[0], legs);
            s.Reaimed = true;
            See(s);
            tracker.BeginFrame(new HashSet<uint>(), found);
            AssertNotMeasured(SeamCrossingTracker.WhyNotDrawnAfter);
        }

        [Fact]
        public void AReaimedChangeAfterOneThatCouldNotBeRead_HasNoOldSide()
        {
            List<OrbitSegment> legs = FlyBy();
            OrbitSegment odd = legs[1];
            odd.epoch = 77777;
            void SeeAimed(double head, OrbitSegment drawn)
            {
                Sample s = At(head, drawn, legs);
                s.Reaimed = true;
                See(s);
            }
            SeeAimed(199, legs[0]);
            for (int i = 0; i < 40; i++) SeeAimed(201 + i, odd);
            SeeAimed(451, legs[2]);
            AssertNotMeasured(SeamCrossingTracker.WhyOrbitClock, SeamCrossingTracker.WhyOldLeg);
        }

        private Sample Aimed(double head, OrbitSegment drawn, List<OrbitSegment> legs,
            string cycle = "u0", double shift = 1000, string rec = "a")
        {
            Sample s = At(head, drawn, legs, cycle: cycle, shift: shift, rec: rec);
            s.Reaimed = true;
            s.Seed = drawn;
            return s;
        }

        private void FlyAimed(List<OrbitSegment> legs, double from, double to, string cycle, double shift)
        {
            foreach (double h in Steps(from, to, 7))
                See(Aimed(h, Displaced(legs[MapRenderProbe.FindCoveringOrbitSegmentIndex(legs, h)]), legs, cycle, shift));
        }

        // The icon drive writes the last launch's orbit back, moved to the new launch's clock, while
        // the seed of it is still fresh.
        [Theory]
        [InlineData(110, 1, 2)]
        [InlineData(110, 3, 2)]
        [InlineData(430, 1, 1)] // a time jump to just before the arrival: one change is left
        public void AReaimedLaunchThatStillShowsTheLastOnesOrbit_CountsItsOwnChanges(
            double head, int staleFrames, int changes)
        {
            List<OrbitSegment> legs = FlyBy();
            FlyAimed(legs, 150, 550, "u0", 1000);
            Assert.Equal(2, tracker.Jumps);
            for (int i = 0; i < staleFrames; i++)
                See(Aimed(head + i, legs[2], legs, "u1", 5000));
            FlyAimed(legs, head + staleFrames, 550, "u1", 5000);

            Assert.Equal((2 + changes, 2 + changes, 0), (tracker.Crossings, tracker.Jumps, tracker.Unmeasured));
        }

        // Home again: the last launch's orbit is one of the first leg's body, not a leg left.
        [Fact]
        public void AReaimedLaunchJumpedInto_IsNotStartedByTheLastOnesOrbitHome()
        {
            List<OrbitSegment> legs = FlyBy();
            legs.Add(Leg(600, 800, "Kerbin", 9e6));
            FlyAimed(legs, 650, 750, "u0", 1000);
            See(Aimed(300, legs[3], legs, "u1", 5000));
            See(Aimed(301, legs[1], legs, "u1", 5000));
            Assert.Empty(found);
        }

        [Fact]
        public void AReaimedLaunchWhoseClockPassesAChangeWhileItShowsTheLastOnesOrbit_CountsIt()
        {
            List<OrbitSegment> legs = FlyBy();
            See(Aimed(550, legs[2], legs, "u0", 1000));
            See(Aimed(150, legs[2], legs, "u1", 5000));
            See(Aimed(250, legs[1], legs, "u1", 5000));
            AssertNotMeasured(SeamCrossingTracker.WhyOldLeg);
        }

        // Both launches wait on the same recorded orbit: it is this one's own from its first frame.
        [Fact]
        public void AReaimedLaunchOnTheSameRecordedOrbitAsTheLastOne_IsReadAtOnce()
        {
            List<OrbitSegment> legs = FlyBy();
            See(Aimed(150, legs[0], legs, "u0", 1000));
            See(Aimed(120, legs[0], legs, "u1", 5000));
            See(Aimed(201, legs[1], legs, "u1", 5000));
            Assert.Equal("u1", OneVerdict(SeamCrossingTracker.VerdictClean).Cycle);
        }

        // A re-aimed leg can start before the recorded instant: seen on the first frame, it is where
        // the launch starts, on a map vessel that showed another launch too.
        [Fact]
        public void AReaimedLaunchFirstSeenOnALegAhead_StartsThere()
        {
            List<OrbitSegment> legs = FlyBy();
            See(Aimed(550, legs[2], legs, "u0", 1000));
            See(Aimed(195, legs[1], legs, "u1", 5000));
            See(Aimed(205, legs[1], legs, "u1", 5000));
            Assert.Empty(found);
        }

        // An orbit that never turns is the launch's own in the end.
        [Fact]
        public void AReaimedLaunchThatKeepsTheLastOnesOrbit_IsTakenOnItAfterTheWait()
        {
            List<OrbitSegment> legs = FlyBy();
            See(Aimed(550, legs[2], legs, "u0", 1000));
            for (int i = 0; i < 60; i++) See(Aimed(430 + i * 0.1, legs[2], legs, "u1", 5000));
            AssertNotMeasured(SeamCrossingTracker.WhyOldLeg);
        }

        [Fact]
        public void AReaimedFlightFromARecordingWithNoOrbit_CountsTheNextOnesChanges()
        {
            geometry.Next.Add("a>b");
            List<OrbitSegment> legs = FlyBy();
            See(Aimed(90, legs[0], new List<OrbitSegment>()));
            foreach (double h in Steps(110, 550, 7))
                See(Aimed(h, legs[MapRenderProbe.FindCoveringOrbitSegmentIndex(legs, h)], legs, rec: "b"));
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.Equal(2, tracker.Measured);
        }

        // Conics on a line, each at its own speed (eccentricity), so a chain of legs meets at its
        // recorded instants and nowhere else.
        private sealed class RailGeometry : SeamCrossingTracker.IGeometry
        {
            internal List<OrbitSegment> Next;
            public bool TryGapMeters(
                OrbitSegment a, double oldUT, OrbitSegment b, double newUT, double liveUT, out double m)
            {
                m = Math.Abs(a.semiMajorAxis + a.eccentricity * (oldUT - a.epoch)
                    - b.semiMajorAxis - b.eccentricity * (newUT - b.epoch));
                return true;
            }
            public double SoiRadius(string body) => 1000.0;
            public double PhaseLockAllowance(string body, double shift) => 0.0;
            public bool TryNextRecording(string rec, out string next, out IReadOnlyList<OrbitSegment> legs)
            {
                next = rec == "a" && Next != null ? "b" : null;
                legs = Next;
                return next != null;
            }
        }

        [Fact]
        public void AnyFlight_CountsEveryRecordedChangeItsGhostPassed_ExactlyOnce()
        {
            string[] bodies = { "Kerbin", "Mun", "Sun", "Dres" };
            int measured = 0;
            var whys = new HashSet<string>();
            for (int seed = 0; seed < 3000; seed++)
            {
                var random = new Random(seed);
                bool Chance(double p) => random.NextDouble() < p;

                // One flight: up to seven legs, some around the same body, some after a hole, some
                // stored in two pieces; the second recording starts at any of them, or there is none.
                var flight = new List<OrbitSegment>();
                double ut = 1000, x = 0;
                for (int legs = random.Next(1, 8); legs > 0; legs--)
                {
                    var leg = new OrbitSegment
                    {
                        startUT = ut, endUT = ut + random.Next(20, 400), epoch = ut, semiMajorAxis = x,
                        bodyName = bodies[random.Next(4)], eccentricity = 100 + random.Next(1000),
                    };
                    double end = leg.endUT;
                    if (Chance(0.3))
                    {
                        leg.endUT = ut + 10;
                        flight.Add(leg);
                        leg.startUT = leg.endUT;
                        leg.endUT = end;
                    }
                    flight.Add(leg);
                    ut = end + (Chance(0.1) ? random.Next(1, 900) : 0);
                    x += leg.eccentricity * (ut - leg.epoch);
                }
                int cut = Chance(0.7) ? random.Next(1, flight.Count + 1) : flight.Count;
                List<OrbitSegment> first = flight.Take(cut).ToList(), second = flight.Skip(cut).ToList();

                double shift = Chance(0.3) ? 0.0 : 1e6 + 0.25;
                bool coarse = Chance(0.4);
                var census = new SeamCrossingTracker(new RailGeometry { Next = second.Count > 0 ? second : null });
                var seen = new List<Crossing>();
                uint pid = 1;
                double from = double.NaN, head = 1000 + random.Next(0, 300), last = head;
                OrbitSegment drawn = flight[0];
                for (; head < ut + 100; head += random.NextDouble() * (coarse ? 500 : 15))
                {
                    if (Chance(0.1)) pid++;
                    census.BeginFrame(new HashSet<uint> { pid }, seen);
                    OrbitSegment own = flight.Last(l => l.startUT <= head);
                    if (!Chance(0.4)) drawn = own; // else a frame or more behind
                    bool next = second.Count > 0 && head >= second[0].startUT;
                    Sample s = At(head, drawn, next ? second : first, pid, "u1", shift, next ? "b" : "a");
                    if (Chance(0.2)) s.Conic = drawn; // before its first drive
                    s.OnConic = !Chance(0.1);
                    if (s.OnConic && double.IsNaN(from)) from = head;
                    census.Observe(s, seen);
                    last = head;
                }
                census.BeginFrame(new HashSet<uint>(), seen);

                var expected = new List<(double, string, string)>();
                for (int i = 1; i < flight.Count; i++)
                    if (flight[i].bodyName != flight[i - 1].bodyName
                        && flight[i].startUT > from && flight[i].startUT <= last)
                        expected.Add((flight[i].startUT, flight[i - 1].bodyName, flight[i].bodyName));
                Assert.True(expected.SequenceEqual(seen.Select(c => (c.RecordedUT, c.FromBody, c.ToBody))),
                    "seed " + seed + ": " + census.FormatCensus());
                Assert.Equal(census.Crossings, census.Measured + census.Unmeasured);
                Assert.Equal(expected.Count, census.Crossings);
                Assert.True(census.Clean == census.Measured, "seed " + seed + ": " + census.FormatCensus());
                measured += census.Measured;
                whys.UnionWith(seen.Where(c => c.Why != null).Select(c => c.Why));
            }
            Assert.True(measured > 1000);
            Assert.Superset(new HashSet<string>
            { SeamCrossingTracker.WhySeveralSeams, SeamCrossingTracker.WhyRecordedGap, SeamCrossingTracker.WhyNotDrawnAfter,
              SeamCrossingTracker.WhyOldLeg, SeamCrossingTracker.WhyNewLeg }, whys);
        }

        [Fact]
        public void TheProbe_WiresTheCensusAsTheTrackerExpects()
        {
            string folder = Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "..", "..", "..", "Source", "Parsek", "MapRender");
            string probe = SourceTextCache.ReadAllText(Path.Combine(folder, "MapRenderProbe.cs"));
            int settle = probe.IndexOf("            BeginSeamCrossingFrame(pids);", StringComparison.Ordinal);
            int observe = probe.IndexOf(" ObserveSeamCrossing(v, pid, frame, currentUT);", StringComparison.Ordinal);
            Assert.InRange(settle, 0, observe);
            // The raise names the launch from the loop unit it has just read.
            Assert.Contains("string cycle = ResolveSeamCycle(pid, currentUT, seedUnit);", probe);
            // An orbit with only a stand-in shift is never one to read.
            Assert.Contains("OnConic = IsOnConic(placed, standIn, ",
                SourceTextCache.ReadAllText(Path.Combine(folder, "MapRenderProbe.SeamCrossing.cs")));
            Assert.False(MapRenderProbe.IsOnConic(
                placed: false, standIn: true, iconSuppressed: false, lineActive: true, heldFadedOut: true));
        }

        // ------------------------------------------------------------ launch tokens

        [Fact]
        public void ALoopGhostsFirstFrame_NamesItsLaunch_WhenItsSeedCarriesTheUnit()
        {
            GhostPlaybackLogic.LoopUnit unit = ReturnFromJool(40000000.0, out Recording _);
            double ut = unit.PhaseAnchorUT + unit.CadenceSeconds * 2 + 100;
            var tokens = new SeamCycleTokens();
            var units = new Dictionary<uint, GhostPlaybackLogic.LoopUnit>();
            string Token(uint pid, long? copy, GhostPlaybackLogic.LoopUnit? fresh) =>
                MapRenderProbe.ResolveSeamCycleToken(tokens, units, pid, ut, 100, copy, fresh);
            Assert.Equal("u2", Token(1, null, unit));
            Assert.Equal("u2", Token(1, null, null)); // no fresh seed this frame
            Assert.Equal("o7", Token(2, 7, unit));
            Assert.Equal("r0", Token(3, null, null));
        }

        [Fact]
        public void ALaunchTokenThatBecomesKnown_IsNotAnotherFlight()
        {
            geometry.Next.Add("a>b");
            See(At(199, First[0], First, rec: "a", cycle: "u3"));
            See(At(201, Second[0], Second, pid: 2, rec: "b", cycle: "r0"));
            See(At(202, Second[0], Second, pid: 2, rec: "b", cycle: "u3"));
            OneVerdict(SeamCrossingTracker.VerdictClean);
            // Nor is the hand-over counted again when the loop starts to overlap.
            See(At(203, Second[0], Second, pid: 2, rec: "b", cycle: "o3"));
            OneVerdict(SeamCrossingTracker.VerdictClean);

            found.Clear();
            List<OrbitSegment> legs = FlyBy();
            See(At(449, legs[1], legs, pid: 5, cycle: "r0"));
            See(At(451, legs[2], legs, pid: 5, cycle: "u3"));
            Assert.Single(found);
        }

        // ------------------------------------------------------------ a stretch with no shift

        [Fact]
        public void AStretchDrawnFromRecordedPoints_DoesNotMoveTheRecordedHead()
        {
            var shifts = new SeamLoopShifts();
            Assert.Equal(0.0, shifts.Resolve(1, null, out bool standIn)); // never looped
            Assert.False(standIn);
            Assert.Equal(1000.0, shifts.Resolve(1, 1000.0, out standIn));
            Assert.False(standIn);
            Assert.Equal(1000.0, shifts.Resolve(1, null, out standIn));
            Assert.True(standIn);
            Assert.Equal(0.0, shifts.Resolve(1, 0.0, out standIn)); // a real run, registered as such
            Assert.False(standIn);
            Assert.Equal(0.0, shifts.Resolve(1, null, out standIn));
            Assert.False(standIn);

            // The same flight through the census: segment, points (shift gone), segment. Without the
            // stand-in the head would read the live clock, 1000 s on, past both changes.
            List<OrbitSegment> legs = FlyBy();
            foreach ((double live, double? registered, int leg) in new (double, double?, int)[]
                { (1190, 1000, 0), (1195, null, 0), (1205, null, 0), (1210, 1000, 1), (1460, 1000, 2) })
            {
                double shift = shifts.Resolve(2, registered, out standIn);
                Sample s = At(live - shift, legs[leg], legs, shift: shift);
                s.OnConic = !standIn;
                See(s);
            }
            Assert.Equal(new[] { "Kerbin>Sun", "Sun>Dres" }, found.Select(c => c.FromBody + ">" + c.ToBody));
            Assert.Equal(2, tracker.Clean);
        }

        [Fact]
        public void CycleTokens_FollowTheLaunch_NotTheFrame()
        {
            var tokens = new SeamCycleTokens();
            Assert.Equal("o4", tokens.Resolve(1, 100, 4, null));
            Assert.Equal("u2", tokens.Resolve(2, 100, null, 2));
            Assert.Equal("u2", tokens.Resolve(2, 100, null, 2));    // a hold
            Assert.Equal("u2", tokens.Resolve(2, 101, null, null)); // the unit is unknown for a frame
            Assert.Equal("u3", tokens.Resolve(2, 10, null, 3));
            Assert.Equal("r0", tokens.Resolve(3, 100, null, null));
            Assert.Equal("r0", tokens.Resolve(3, 99.5, null, null));
            Assert.Equal("r1", tokens.Resolve(3, 10, null, null));
            Assert.Equal("r2", tokens.Resolve(3, 5, null, null));
        }

        [Fact]
        public void TheRaiseKey_ChangesWithTheLaunch_AndOnlyThen()
        {
            string first = MapRenderProbe.FormatSeamSignature("Sun", "Dres", 450.2, "u0");
            Assert.Equal(first, MapRenderProbe.FormatSeamSignature("Sun", "Dres", 450.2, "u0"));
            Assert.NotEqual(first, MapRenderProbe.FormatSeamSignature("Sun", "Dres", 450.2, "u1"));
        }

        // ------------------------------------------------------------ a real loop (lane OC-2)

        // The stored-frame conics of SoiSeamWorldGapTests, around a Sun at rest.
        private sealed class KeplerGeometry : SeamCrossingTracker.IGeometry
        {
            private const double SunMu = 1.1723327948324905e18;
            private static readonly Dictionary<string, (double Mu, double Soi, OrbitSegment Orbit)> Bodies =
                new Dictionary<string, (double, double, OrbitSegment)>
                {
                    { "Kerbin", (3.5316e12, 84159286.48, new OrbitSegment
                        { semiMajorAxis = 13599840256.0, meanAnomalyAtEpoch = (double)3.14f }) },
                    { "Jool", (2.8252800e14, 2455985200.0, new OrbitSegment
                        { semiMajorAxis = 68773560320.0, eccentricity = (double)0.05f, inclination = (double)1.304f,
                          longitudeOfAscendingNode = 52.0, meanAnomalyAtEpoch = (double)0.1f }) },
                };

            private static Vector3d At(OrbitSegment orbit, double mu, double ut)
            {
                Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, mu, out TwoBodyOrbit o));
                o.GetStateAtUT(ut, out Vector3d position, out Vector3d _);
                return position;
            }

            private static Vector3d Place(OrbitSegment conic, double ut, double bodyUT) =>
                conic.bodyName == "Sun"
                    ? At(conic, SunMu, ut)
                    : At(conic, Bodies[conic.bodyName].Mu, ut) + At(Bodies[conic.bodyName].Orbit, SunMu, bodyUT);

            public bool TryGapMeters(
                OrbitSegment a, double oldUT, OrbitSegment b, double newUT, double liveUT, out double m)
            {
                m = (Place(a, oldUT, liveUT) - Place(b, newUT, liveUT)).magnitude;
                return true;
            }
            public double SoiRadius(string b) => Bodies.TryGetValue(b, out var x) ? x.Soi : double.PositiveInfinity;
            public double PhaseLockAllowance(string b, double shift) => 0.0;
            public bool TryNextRecording(string rec, out string next, out IReadOnlyList<OrbitSegment> legs)
            {
                next = null;
                legs = null;
                return false;
            }
        }

        private static GhostPlaybackLogic.LoopUnit ReturnFromJool(double interval, out Recording rec)
        {
            OptimizerRepeatPassSweepTests.Reset();
            OptimizerRepeatPassSweepTests.LoadFixture(
                Path.Combine(FixtureCorpus.HarnessSavesRoot(), "kerbin-return-recorded"));
            rec = Assert.Single(RecordingStore.CommittedRecordings);
            var mission = new Mission("m", rec.TreeId, "Return")
            { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = interval };
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, RecordingStore.CommittedTrees.ToList(), RecordingStore.CommittedRecordings.ToList(), 30.0,
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                forceFaithful: true, out GhostPlaybackLogic.LoopUnit unit));
            return unit;
        }

        private static OrbitSegment Baked(OrbitSegment leg, double shift)
        {
            leg.epoch += shift;
            return leg;
        }

        private static readonly double[] LaneStops = // seconds after the loop's anchor, as lane OC-2 flies them
            { 8411000, 8411012, 8411300, 8411312, 28411000, 28411012, 28411300, 28411312,
              32578600, 32578612, 32578850, 32578862 };

        [Fact]
        public void ARealLoopThatIsNotReaimed_JumpsAtEveryCrossingOfEveryCopy()
        {
            GhostPlaybackLogic.LoopUnit unit = ReturnFromJool(20000000.0, out Recording rec);
            Assert.False(unit.IsReaim);
            Assert.True(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.Equal(20000000.0, unit.OverlapCadenceSeconds);

            var census = new SeamCrossingTracker(new KeplerGeometry());
            foreach (double stop in LaneStops)
                for (int copy = 0; copy < 2; copy++)
                {
                    double launch = unit.PhaseAnchorUT + copy * unit.OverlapCadenceSeconds;
                    double shift = launch - unit.SpanStartUT;
                    double head = unit.PhaseAnchorUT + stop - shift;
                    if (head < unit.SpanStartUT || head > unit.SpanEndUT)
                        continue;
                    OrbitSegment leg = rec.OrbitSegments[
                        MapRenderProbe.FindCoveringOrbitSegmentIndex(rec.OrbitSegments, head)];
                    census.Observe(At(head, leg, rec.OrbitSegments, (uint)(copy + 1),
                        "o" + copy, shift, rec.RecordingId), found);
                }

            Assert.Equal(new[] { "o0 Jool>Sun", "o1 Jool>Sun", "o0 Sun>Kerbin" },
                found.Select(c => c.Cycle + " " + c.FromBody + ">" + c.ToBody));
            Assert.All(found, c => Assert.Equal(SeamCrossingTracker.VerdictJump, c.Verdict));
            Assert.All(found, c => Assert.True(c.Ratio > 1.0, SeamCrossingTracker.FormatCrossing(c)));
            Assert.Equal("seam-crossing census crossings=3 measured=3 jumps=3 phaseLocked=0 clean=0 unmeasured=0",
                census.FormatCensus());

            // Lane OC-2 flies these stops: its census patterns are the lines written here.
            string log = string.Join("\n", found.Select(c => SeamCrossingTracker.FormatCrossing(c)))
                + "\n" + census.FormatCensus();
            string spec = File.ReadAllText(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..",
                "scenarios", "OC-2-mission-copies-cross-soi-apart.toml"));
            string required = spec.Substring(spec.IndexOf("required = [", StringComparison.Ordinal));
            required = required.Substring(0, required.IndexOf("forbidden = [", StringComparison.Ordinal));
            List<string> patterns = Regex.Matches(required, "^  \"(seam-crossing .*)\",\\r?$", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();
            Assert.Equal(4, patterns.Count);
            Assert.All(patterns, p => Assert.Matches(p, log));
        }

        [Fact]
        public void TheSameFlightOnItsRecordedClock_IsCleanAtBothCrossings()
        {
            ReturnFromJool(20000000.0, out Recording rec);
            var census = new SeamCrossingTracker(new KeplerGeometry());
            foreach (double head in new[] { 36198500.0, 36198530, 60366000, 60366100 })
                census.Observe(At(head, rec.OrbitSegments[
                    MapRenderProbe.FindCoveringOrbitSegmentIndex(rec.OrbitSegments, head)],
                    rec.OrbitSegments, shift: 0), found);

            // The second pair starts on the last solar leg, so the step from the first is no crossing.
            Assert.Equal(2, found.Count);
            Assert.All(found, c => Assert.True(c.Ratio < 5e-4, SeamCrossingTracker.FormatCrossing(c)));
            Assert.Equal(2, census.Clean);
        }
    }
}
