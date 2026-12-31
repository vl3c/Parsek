using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half of the automation-only SetVesselOrbit seam verb.</summary>
    public class TestCommandSetVesselOrbitTests
    {
        // Kerbin, and Station A of the station-pair-lko host as LSD-5's sent save holds it.
        private static readonly TestCommandSetVesselOrbit.BodyLimits Kerbin =
            new TestCommandSetVesselOrbit.BodyLimits
            {
                Radius = 600000.0,
                AtmosphereDepth = 70000.0,
                SphereOfInfluence = 84159286.0,
            };

        private static TestCommandSetVesselOrbit.OrbitElements StationA() =>
            new TestCommandSetVesselOrbit.OrbitElements
            {
                Inclination = 0.0,
                Eccentricity = 0.010755383,
                SemiMajorAxis = 699688.864,
                Lan = 12.5,
                ArgumentOfPeriapsis = 230.25,
                MeanAnomalyAtEpoch = 1.25,
                Epoch = 355.83,
                BodyName = "Kerbin",
            };

        [Theory]
        [InlineData("2710512000", "shift", "20000", null, 20000.0, 0.0)]
        [InlineData("2710512000", "shift", null, "-1.5", 0.0, -1.5)]
        [InlineData("2710512000", "shift", "-1e4", "2", -10000.0, 2.0)]
        [InlineData("2710512000", "shift", "1000000", "90", 1000000.0, 90.0)]
        [InlineData("2710512000", "restore", null, null, 0.0, 0.0)]
        [InlineData("2710512000", "restore", "junk", "junk", 0.0, 0.0)]
        public void ParseArgs_Accepts(string pid, string op, string dSma, string dInc,
            double expectedDSma, double expectedDInc)
        {
            Assert.Null(TestCommandSetVesselOrbit.ParseArgs(pid, op, dSma, dInc,
                out uint parsedPid, out string parsedOp, out double parsedDSma, out double parsedDInc));
            Assert.Equal(2710512000u, parsedPid);
            Assert.Equal(op, parsedOp);
            Assert.Equal(expectedDSma, parsedDSma);
            Assert.Equal(expectedDInc, parsedDInc);
        }

        [Theory]
        [InlineData(null, "shift", "1", null, "setvesselorbit-pid-arg-missing")]
        [InlineData("", "shift", "1", null, "setvesselorbit-pid-arg-missing")]
        [InlineData("0", "shift", "1", null, "setvesselorbit-pid-arg-invalid")]
        [InlineData("-5", "shift", "1", null, "setvesselorbit-pid-arg-invalid")]
        [InlineData("4294967296", "shift", "1", null, "setvesselorbit-pid-arg-invalid")]
        [InlineData("station", "shift", "1", null, "setvesselorbit-pid-arg-invalid")]
        [InlineData("42", null, "1", null, "setvesselorbit-op-arg-missing")]
        [InlineData("42", "Shift", "1", null, "setvesselorbit-op-arg-invalid")]
        [InlineData("42", "move", "1", null, "setvesselorbit-op-arg-invalid")]
        [InlineData("42", "shift", "far", null, "setvesselorbit-dsma-arg-invalid")]
        [InlineData("42", "shift", "NaN", null, "setvesselorbit-dsma-arg-invalid")]
        [InlineData("42", "shift", "1000000.5", null, "setvesselorbit-dsma-arg-invalid")]
        [InlineData("42", "shift", "1", "Infinity", "setvesselorbit-dinc-arg-invalid")]
        [InlineData("42", "shift", null, "-90.5", "setvesselorbit-dinc-arg-invalid")]
        [InlineData("42", "shift", null, null, "setvesselorbit-shift-arg-missing")]
        [InlineData("42", "shift", "0", "0.0", "setvesselorbit-shift-arg-missing")]
        public void ParseArgs_Refuses(string pid, string op, string dSma, string dInc, string reason)
        {
            Assert.Equal(reason, TestCommandSetVesselOrbit.ParseArgs(pid, op, dSma, dInc,
                out uint parsedPid, out string parsedOp, out double parsedDSma, out double parsedDInc));
            // A refusal hands back nothing half-parsed.
            Assert.Equal(0u, parsedPid);
            Assert.Null(parsedOp);
            Assert.Equal(0.0, parsedDSma);
            Assert.Equal(0.0, parsedDInc);
        }

        [Theory]
        [InlineData("30", 30.0)]
        [InlineData("-12.5", -12.5)]
        [InlineData("180", 180.0)]
        [InlineData("-180", -180.0)]
        [InlineData("1e-3", 0.001)]
        public void ParseArgs_Phase_ReadsDDegOnly(string dDeg, double expected)
        {
            // op=phase reads dDeg and ignores the shift deltas, as op=restore does.
            Assert.Null(TestCommandSetVesselOrbit.ParseArgs("2710513000", "phase", "junk", "junk", dDeg, "junk",
                out uint pid, out string op, out double dSma, out double dInc, out double parsed, out _));
            Assert.Equal(2710513000u, pid);
            Assert.Equal("phase", op);
            Assert.Equal(0.0, dSma);
            Assert.Equal(0.0, dInc);
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData(null, "setvesselorbit-phase-arg-missing")]
        [InlineData("", "setvesselorbit-phase-arg-missing")]
        [InlineData("0", "setvesselorbit-phase-arg-missing")]
        [InlineData("-0.0", "setvesselorbit-phase-arg-missing")]
        [InlineData("180.5", "setvesselorbit-ddeg-arg-invalid")]
        [InlineData("NaN", "setvesselorbit-ddeg-arg-invalid")]
        [InlineData("ahead", "setvesselorbit-ddeg-arg-invalid")]
        [InlineData("1,5", "setvesselorbit-ddeg-arg-invalid")]
        public void ParseArgs_Phase_Refuses(string dDeg, string reason)
        {
            Assert.Equal(reason, TestCommandSetVesselOrbit.ParseArgs("42", "phase", null, null, dDeg, null,
                out uint pid, out string op, out _, out _, out double parsed, out _));
            Assert.Equal(0u, pid);
            Assert.Null(op);
            Assert.Equal(0.0, parsed);
            // The four-argument parse has no dDeg, so op=phase is refused as missing it, and a
            // shift ignores a dDeg it was given.
            Assert.Equal("setvesselorbit-phase-arg-missing", TestCommandSetVesselOrbit.ParseArgs(
                "42", "phase", null, null, out _, out _, out _, out _));
            Assert.Null(TestCommandSetVesselOrbit.ParseArgs("42", "shift", "5", null, "junk", "junk",
                out _, out _, out double dSma, out _, out double ignored, out _));
            Assert.Equal(5.0, dSma);
            Assert.Equal(0.0, ignored);
        }

        [Fact]
        public void ParseArgs_Lift_ReadsAltOnly()
        {
            Assert.Null(TestCommandSetVesselOrbit.ParseArgs("110406740", "lift", "junk", "junk", "junk", "100000.5",
                out uint pid, out string op, out double dSma, out double dInc, out double dDeg, out double alt));
            Assert.Equal(110406740u, pid);
            Assert.Equal("lift", op);
            Assert.Equal(100000.5, alt);
            Assert.Equal(0.0, dSma);
            Assert.Equal(0.0, dInc);
            Assert.Equal(0.0, dDeg);
        }

        [Theory]
        [InlineData(null, "setvesselorbit-alt-arg-missing")]
        [InlineData("", "setvesselorbit-alt-arg-missing")]
        [InlineData("0", "setvesselorbit-alt-arg-invalid")]
        [InlineData("-100000", "setvesselorbit-alt-arg-invalid")]
        [InlineData("10000001", "setvesselorbit-alt-arg-invalid")]
        [InlineData("high", "setvesselorbit-alt-arg-invalid")]
        public void ParseArgs_Lift_Refuses(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandSetVesselOrbit.ParseArgs("42", "lift", null, null, null, raw,
                out uint pid, out string op, out _, out _, out _, out double alt));
            Assert.Equal(0u, pid);
            Assert.Null(op);
            Assert.Equal(0.0, alt);
        }

        [Theory]
        [InlineData(77u, 2710511000u, null, 2)]
        [InlineData(77u, 77u, "setvesselorbit-vessel-is-active", 2)]
        [InlineData(2710512000u, 2710511000u, "setvesselorbit-vessel-not-landed", 1)]
        [InlineData(88u, 2710511000u, "setvesselorbit-vessel-not-landed", 3)]
        [InlineData(99u, 2710511000u, "setvesselorbit-vessel-not-found", -1)]
        public void PickTarget_Lift_TakesOnlyAShipOnTheGround(uint pid, uint activePid, string reason, int index)
        {
            Assert.Equal(reason, TestCommandSetVesselOrbit.PickTarget(World(), pid, activePid, out int got,
                wantGrounded: true));
            Assert.Equal(index, got);
        }

        [Theory]
        [InlineData(100000.0, null)]
        [InlineData(70500.0, "setvesselorbit-periapsis-too-low")]
        [InlineData(9000000.0, null)]
        public void ComputeLift_IsACircleThatHigh(double alt, string reason)
        {
            var kerbin = new TestCommandSetVesselOrbit.BodyLimits
            {
                Radius = 600000.0, AtmosphereDepth = 70000.0, SphereOfInfluence = 84159286.0,
            };
            Assert.Equal(reason, TestCommandSetVesselOrbit.ComputeLift("Kerbin", 41.5, alt, kerbin,
                out TestCommandSetVesselOrbit.OrbitElements lifted));
            Assert.Equal(600000.0 + alt, lifted.SemiMajorAxis);
            Assert.Equal(0.0, lifted.Eccentricity);
            Assert.Equal(0.0, lifted.Inclination);
            Assert.Equal(41.5, lifted.Epoch);
            Assert.Equal("Kerbin", lifted.BodyName);
        }

        [Fact]
        public void ParseArgs_IsInvariantCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Null(TestCommandSetVesselOrbit.ParseArgs("42", "shift", "20000.5", "1.25",
                    out _, out _, out double dSma, out double dInc));
                Assert.Equal(20000.5, dSma);
                Assert.Equal(1.25, dInc);
                Assert.Equal("setvesselorbit-dsma-arg-invalid", TestCommandSetVesselOrbit.ParseArgs(
                    "42", "shift", "1,5", null, out _, out _, out _, out _));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        private static List<TestCommandSetVesselOrbit.Candidate> World() =>
            new List<TestCommandSetVesselOrbit.Candidate>
            {
                new TestCommandSetVesselOrbit.Candidate { Pid = 2710511000u, Situation = TestCommandSetVesselOrbit.TargetSituation.Orbiting },
                new TestCommandSetVesselOrbit.Candidate { Pid = 2710512000u, Situation = TestCommandSetVesselOrbit.TargetSituation.Orbiting },
                new TestCommandSetVesselOrbit.Candidate { Pid = 77u, Situation = TestCommandSetVesselOrbit.TargetSituation.Grounded },
                new TestCommandSetVesselOrbit.Candidate { Pid = 88u, Situation = TestCommandSetVesselOrbit.TargetSituation.Other },
            };

        [Theory]
        [InlineData(2710512000u, 2710511000u, null, 1)]
        [InlineData(2710512000u, 0u, null, 1)]
        [InlineData(2710511000u, 2710511000u, "setvesselorbit-vessel-is-active", 0)]
        [InlineData(77u, 2710511000u, "setvesselorbit-vessel-landed", 2)]
        [InlineData(88u, 2710511000u, "setvesselorbit-vessel-not-orbiting", 3)]
        [InlineData(99u, 2710511000u, "setvesselorbit-vessel-not-found", -1)]
        public void PickTarget_FindsANonActiveOrbitingVessel(uint pid, uint activePid, string reason, int index)
        {
            Assert.Equal(reason, TestCommandSetVesselOrbit.PickTarget(World(), pid, activePid, out int got));
            Assert.Equal(index, got);
        }

        [Fact]
        public void PickTarget_NoCandidates_IsNotFound()
        {
            Assert.Equal(TestCommandSetVesselOrbit.VesselNotFoundReason,
                TestCommandSetVesselOrbit.PickTarget(null, 42u, 1u, out int index));
            Assert.Equal(-1, index);
        }

        [Fact]
        public void ComputeShift_RaisesTheOrbitAndKeepsItsShapeAndPhaseAtNow()
        {
            TestCommandSetVesselOrbit.OrbitElements a = StationA();
            Assert.Null(TestCommandSetVesselOrbit.ComputeShift(a, 2.5, 6010.0, 20000.0, 0.0, Kerbin,
                out TestCommandSetVesselOrbit.OrbitElements s));
            Assert.Equal(719688.864, s.SemiMajorAxis, 6);
            Assert.Equal(a.Eccentricity, s.Eccentricity);
            Assert.Equal(a.Inclination, s.Inclination);
            Assert.Equal(a.Lan, s.Lan);
            Assert.Equal(a.ArgumentOfPeriapsis, s.ArgumentOfPeriapsis);
            Assert.Equal("Kerbin", s.BodyName);
            // Re-based to now: the mean anomaly the vessel has at this UT.
            Assert.Equal(6010.0, s.Epoch);
            Assert.Equal(2.5, s.MeanAnomalyAtEpoch);
            // LSD-5's move: periapsis about 112 km, apoapsis about 127 km.
            Assert.Equal(111948.0, TestCommandSetVesselOrbit.PeriapsisAltitude(s, Kerbin.Radius), 0);
            Assert.Equal(127429.0, TestCommandSetVesselOrbit.ApoapsisAltitude(s, Kerbin.Radius), 0);
        }

        // catches: a phase move that changes the orbit (the station would read Moved instead of
        // out of step) or moves the wrong way. The orbit keeps every element; only the mean
        // anomaly at the move's UT moves dDeg ahead, wrapped to [0, 2 pi).
        [Fact]
        public void ComputePhase_KeepsTheOrbitAndMovesTheMeanAnomalyAhead()
        {
            TestCommandSetVesselOrbit.OrbitElements a = StationA();
            Assert.Null(TestCommandSetVesselOrbit.ComputePhase(a, 2.5, 3905.0, 30.0, Kerbin,
                out TestCommandSetVesselOrbit.OrbitElements p));
            Assert.Equal(a.SemiMajorAxis, p.SemiMajorAxis);
            Assert.Equal(a.Eccentricity, p.Eccentricity);
            Assert.Equal(a.Inclination, p.Inclination);
            Assert.Equal(a.Lan, p.Lan);
            Assert.Equal(a.ArgumentOfPeriapsis, p.ArgumentOfPeriapsis);
            Assert.Equal("Kerbin", p.BodyName);
            Assert.Equal(3905.0, p.Epoch);
            Assert.Equal(2.5 + System.Math.PI / 6.0, p.MeanAnomalyAtEpoch, 12);

            // Behind, across zero: wrapped into [0, 2 pi).
            Assert.Null(TestCommandSetVesselOrbit.ComputePhase(a, 0.1, 3905.0, -30.0, Kerbin,
                out TestCommandSetVesselOrbit.OrbitElements back));
            Assert.Equal(0.1 - System.Math.PI / 6.0 + 2.0 * System.Math.PI, back.MeanAnomalyAtEpoch, 12);
            Assert.Null(TestCommandSetVesselOrbit.ComputePhase(a, 6.2, 3905.0, 180.0, Kerbin,
                out TestCommandSetVesselOrbit.OrbitElements over));
            Assert.Equal(6.2 + System.Math.PI - 2.0 * System.Math.PI, over.MeanAnomalyAtEpoch, 12);
        }

        [Theory]
        // Station B of the LSD-6 host: 1957.13 s a lap, so 30 degrees is 163.09 s ahead.
        [InlineData(30.0, 1957.1254780953732, 163.0938)]
        [InlineData(-30.0, 1957.1254780953732, -163.0938)]
        [InlineData(360.0, 2000.0, 2000.0)]
        [InlineData(30.0, 0.0, 0.0)]
        [InlineData(30.0, double.NaN, 0.0)]
        public void PhaseAheadSeconds_IsTheShareOfAPeriod(double dDeg, double period, double expected)
        {
            Assert.Equal(expected, TestCommandSetVesselOrbit.PhaseAheadSeconds(dDeg, period), 4);
        }

        [Fact]
        public void ComputeShift_TiltsThePlane()
        {
            Assert.Null(TestCommandSetVesselOrbit.ComputeShift(StationA(), 0.0, 6010.0, 0.0, 1.5, Kerbin,
                out TestCommandSetVesselOrbit.OrbitElements s));
            Assert.Equal(1.5, s.Inclination);
            Assert.Equal(699688.864, s.SemiMajorAxis);
        }

        [Theory]
        // Periapsis 92.2 km: 21 km down leaves 71.4 km, 21.5 km down 70.9 km; the floor is 71 km.
        [InlineData(-21000.0, 0.0, null)]
        [InlineData(-21500.0, 0.0, "setvesselorbit-periapsis-too-low")]
        [InlineData(-699688.864, 0.0, "setvesselorbit-periapsis-too-low")]
        [InlineData(0.0, -0.5, "setvesselorbit-inclination-out-of-range")]
        public void ComputeShift_Refuses(double dSma, double dInc, string reason)
        {
            Assert.Equal(reason, TestCommandSetVesselOrbit.ComputeShift(StationA(), 0.0, 6010.0, dSma, dInc,
                Kerbin, out _));
        }

        [Fact]
        public void CheckOrbitFits_TheApoapsisMustStayInsideTheSphereOfInfluence()
        {
            var small = new TestCommandSetVesselOrbit.BodyLimits
            {
                Radius = 200000.0, AtmosphereDepth = 0.0, SphereOfInfluence = 2429559.1,
            };
            var e = new TestCommandSetVesselOrbit.OrbitElements { SemiMajorAxis = 2400000.0, Eccentricity = 0.1 };
            Assert.Equal(TestCommandSetVesselOrbit.ApoapsisPastSoiReason,
                TestCommandSetVesselOrbit.CheckOrbitFits(e, small));
            e.SemiMajorAxis = 2000000.0;
            Assert.Null(TestCommandSetVesselOrbit.CheckOrbitFits(e, small));
            // An airless body: the clearance is from the surface.
            e.SemiMajorAxis = 202000.0;
            e.Eccentricity = 0.0;
            Assert.Null(TestCommandSetVesselOrbit.CheckOrbitFits(e, small));
            e.SemiMajorAxis = 200999.0;
            Assert.Equal(TestCommandSetVesselOrbit.PeriapsisTooLowReason,
                TestCommandSetVesselOrbit.CheckOrbitFits(e, small));
            // Not a closed orbit.
            e.SemiMajorAxis = 500000.0;
            e.Eccentricity = 1.0;
            Assert.Equal(TestCommandSetVesselOrbit.PeriapsisTooLowReason,
                TestCommandSetVesselOrbit.CheckOrbitFits(e, small));
        }

        [Fact]
        public void CheckRestore_NeedsARememberedOrbitAroundTheSameBody()
        {
            TestCommandSetVesselOrbit.OrbitElements a = StationA();
            Assert.Equal(TestCommandSetVesselOrbit.NoSavedOrbitReason,
                TestCommandSetVesselOrbit.CheckRestore(false, a, "Kerbin"));
            Assert.Equal(TestCommandSetVesselOrbit.RestoreBodyChangedReason,
                TestCommandSetVesselOrbit.CheckRestore(true, a, "Mun"));
            Assert.Null(TestCommandSetVesselOrbit.CheckRestore(true, a, "Kerbin"));
        }

        [Fact]
        public void Memory_KeepsTheFirstOrbitUntilARestoreTakesIt()
        {
            var memory = new SetVesselOrbitMemory();
            TestCommandSetVesselOrbit.OrbitElements a = StationA();
            Assert.Equal("new", memory.RememberFirst(5u, a));
            TestCommandSetVesselOrbit.OrbitElements moved = a;
            moved.SemiMajorAxis += 20000.0;
            Assert.Equal("kept", memory.RememberFirst(5u, moved));
            Assert.True(memory.TryPeek(5u, out TestCommandSetVesselOrbit.OrbitElements got));
            Assert.Equal(a.SemiMajorAxis, got.SemiMajorAxis);
            Assert.Equal(a.Epoch, got.Epoch);
            Assert.Equal(a.MeanAnomalyAtEpoch, got.MeanAnomalyAtEpoch);
            Assert.False(memory.TryPeek(6u, out _));
            Assert.True(memory.Forget(5u));
            Assert.False(memory.TryPeek(5u, out _));
            Assert.Equal(0, memory.Count);
        }

        [Fact]
        public void AppliedLine_And_Payload_AreGrepStableAndInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("ro-RO");
                TestCommandSetVesselOrbit.OrbitElements a = StationA();
                Assert.Null(TestCommandSetVesselOrbit.ComputeShift(a, 2.5, 6010.0, 20000.0, 0.0, Kerbin,
                    out TestCommandSetVesselOrbit.OrbitElements s));
                string line = TestCommandSetVesselOrbit.FormatAppliedLine("shift", 2710512000u, "Station A",
                    "Kerbin", 6010.04, false, true, 20000.0, 0.0, a, s, Kerbin.Radius, 20012.34, "new");
                Assert.Equal("setvesselorbit applied: op=shift pid=2710512000 vessel='Station A' body=Kerbin"
                    + " ut=6010.0 loaded=false packedBefore=true dSma=20000.0 dInc=0.000"
                    + " smaBefore=699688.9 smaAfter=719688.9 incBefore=0.000 incAfter=0.000"
                    + " ecc=0.010755 peAfter=111948 apAfter=127429 posDelta=20012.3 memory=new"
                    + " dDeg=0.000 ahead=0.00s", line);

                // op=phase closes the line with the degrees and the seconds ahead.
                Assert.Null(TestCommandSetVesselOrbit.ComputePhase(a, 2.5, 6010.0, 30.0, Kerbin,
                    out TestCommandSetVesselOrbit.OrbitElements p));
                string phaseLine = TestCommandSetVesselOrbit.FormatAppliedLine("phase", 2710513000u,
                    "Station B", "Kerbin", 3905.5, false, true, 0.0, 0.0, a, p, Kerbin.Radius, 361980.5,
                    "new", 30.0, TestCommandSetVesselOrbit.PhaseAheadSeconds(30.0, 1957.1254780953732));
                Assert.EndsWith(" smaBefore=699688.9 smaAfter=699688.9 incBefore=0.000 incAfter=0.000"
                    + " ecc=0.010755 peAfter=92163 apAfter=107214 posDelta=361980.5 memory=new"
                    + " dDeg=30.000 ahead=163.09s", phaseLine);

                List<KeyValuePair<string, string>> payload = TestCommandSetVesselOrbit.BuildOkPayload(
                    "shift", 2710512000u, "Station A", "Kerbin", 6010.04, s, Kerbin.Radius, 20012.34);
                Assert.Equal(new[] { "op", "pid", "vessel", "body", "ut", "sma", "inc", "ecc", "pe", "ap",
                    "posDelta", "settleUT" }, payload.Select(kv => kv.Key).ToArray());
                Assert.Equal(new[] { "shift", "2710512000", "Station A", "Kerbin", "6010.0", "719688.9",
                    "0.000", "0.010755", "111948", "127429", "20012.3", "6012.0" },
                    payload.Select(kv => kv.Value).ToArray());
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Reasons_AreEveryConstantInOrder()
        {
            string[] constants =
            {
                TestCommandSetVesselOrbit.PidArgMissingReason, TestCommandSetVesselOrbit.PidArgInvalidReason,
                TestCommandSetVesselOrbit.OpArgMissingReason, TestCommandSetVesselOrbit.OpArgInvalidReason,
                TestCommandSetVesselOrbit.DSmaArgInvalidReason, TestCommandSetVesselOrbit.DIncArgInvalidReason,
                TestCommandSetVesselOrbit.ShiftArgMissingReason, TestCommandSetVesselOrbit.VesselNotFoundReason,
                TestCommandSetVesselOrbit.VesselIsActiveReason, TestCommandSetVesselOrbit.VesselLandedReason,
                TestCommandSetVesselOrbit.VesselNotOrbitingReason, TestCommandSetVesselOrbit.PeriapsisTooLowReason,
                TestCommandSetVesselOrbit.ApoapsisPastSoiReason,
                TestCommandSetVesselOrbit.InclinationOutOfRangeReason,
                TestCommandSetVesselOrbit.NoSavedOrbitReason, TestCommandSetVesselOrbit.RestoreBodyChangedReason,
                TestCommandSetVesselOrbit.PackFailedReason, TestCommandSetVesselOrbit.DDegArgInvalidReason,
                TestCommandSetVesselOrbit.PhaseArgMissingReason, TestCommandSetVesselOrbit.AltArgMissingReason,
                TestCommandSetVesselOrbit.AltArgInvalidReason, TestCommandSetVesselOrbit.VesselNotLandedReason,
            };
            Assert.Equal(constants, TestCommandSetVesselOrbit.Reasons);
        }

        [Fact]
        public void Verb_IsImplemented()
        {
            Assert.Equal(TestCommandVerbClass.Implemented,
                TestCommandVerbs.Classify(TestCommandSetVesselOrbit.Verb));
        }
    }
}
