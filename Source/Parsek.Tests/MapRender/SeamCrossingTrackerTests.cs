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
            internal readonly HashSet<string> Next = new HashSet<string>();
            internal double Speed; // how far a conic has moved a second away from its epoch
            internal double BodiesAt;
            public bool TryGapMeters(
                OrbitSegment a, double oldUT, OrbitSegment b, double newUT, double liveUT, out double m)
            {
                ReadAt.Add((oldUT, newUT));
                BodiesAt = liveUT;
                m = Math.Abs(a.semiMajorAxis + Speed * (oldUT - a.epoch) - b.semiMajorAxis - Speed * (newUT - b.epoch));
                return !Fails;
            }
            public double SoiRadius(string body) => Soi.TryGetValue(body, out double r) ? r : double.NaN;
            public double PhaseLockAllowance(string body, double shift) => Allowance;
            public bool ContinuesInto(string a, string b) => Next.Contains(a + ">" + b);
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
        [InlineData(true, 1000, 1)]
        [InlineData(false, 1000, 0)]  // another vessel
        [InlineData(true, 3000, 0)]   // another launch
        public void AChangeAtAHandOver_IsMeasuredAgainstThePreviousRecording(
            bool sameVessel, double nextShift, int expected)
        {
            if (sameVessel) geometry.Next.Add("a>b");
            var first = new List<OrbitSegment> { Leg(100, 200, "Kerbin", 5e6) };
            var second = new List<OrbitSegment> { Leg(201, 400, "Sun", 5.1e6) };
            See(At(195, first[0], first, pid: 1, rec: "a"));
            tracker.BeginFrame(new HashSet<uint>(), found);
            See(At(205, second[0], second, pid: 2, rec: "b", shift: nextShift));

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
        public void AStepOverAHandOverAndMore_CountsEveryChange()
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
            Assert.Contains("OnConic = !placed && !standIn && ",
                SourceTextCache.ReadAllText(Path.Combine(folder, "MapRenderProbe.SeamCrossing.cs")));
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
            public bool ContinuesInto(string a, string b) => false;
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
                new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose, false,
                out GhostPlaybackLogic.LoopUnit unit));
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
