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
                    + " ecc=0.010755 peAfter=111948 apAfter=127429 posDelta=20012.3 memory=new", line);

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
                TestCommandSetVesselOrbit.PackFailedReason,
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
