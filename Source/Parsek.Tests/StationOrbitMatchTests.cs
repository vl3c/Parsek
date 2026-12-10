using System;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // Does the live station still pass the recorded meeting point, and when (todo
    // LOOPED-DOCK-LIVE-STATION, plan 2.1 / 2.5 / 4.1)? The meeting point is built from the SAME
    // numbers as the station orbit, so every expected value is exact up to the search precision.
    public class StationOrbitMatchTests
    {
        private const double KerbinRadius = 600000.0;
        private const double KerbinMu = 3.5316e12;
        private const double KerbinAtmosphere = 70000.0;
        private const double MunMu = 6.5138398e10;
        private const double MeetingUT = 10000.0;

        private static OrbitSegment StationElements(
            double sma = 700000.0, double ecc = 0.001, double inc = 5.0,
            double lan = 30.0, double argPe = 40.0, double mEp = 0.5, string body = "Kerbin")
        {
            return new OrbitSegment
            {
                bodyName = body,
                semiMajorAxis = sma,
                eccentricity = ecc,
                inclination = inc,
                longitudeOfAscendingNode = lan,
                argumentOfPeriapsis = argPe,
                meanAnomalyAtEpoch = mEp,
                epoch = 0.0,
            };
        }

        private static StationLiveOrbit Live(OrbitSegment elements, string guid = "aaaa1111bbbb2222cccc3333dddd4444")
        {
            return new StationLiveOrbit
            {
                Found = true,
                LaunchGuid = guid,
                Elements = elements,
                BodyGravParameter = KerbinMu,
                BodyRadius = KerbinRadius,
                BodyHasAtmosphere = true,
                BodyAtmosphereDepth = KerbinAtmosphere,
            };
        }

        private static TwoBodyOrbit Orbit(OrbitSegment e)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, KerbinMu, out TwoBodyOrbit o));
            return o;
        }

        private static StationMeetingPoint MeetingOn(OrbitSegment e, double ut, Vector3d extraOffset = default(Vector3d))
        {
            Vector3d p = Orbit(e).GetPositionAtUT(ut);
            return new StationMeetingPoint
            {
                Source = StationMeetingSource.DockBranchPoint,
                BodyName = e.bodyName,
                UT = ut,
                Inertial = new Vector3d(p.x + extraOffset.x, p.y + extraOffset.y, p.z + extraOffset.z),
            };
        }

        private const string RecordedGuid = "aaaa1111bbbb2222cccc3333dddd4444";

        [Fact]
        public void SameOrbit_Match_MissUnderOneMetre()
        {
            OrbitSegment e = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(e, MeetingUT), RecordedGuid, Live(e));

            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(r.MissDistanceMeters < 1.0, "miss " + r.MissDistanceMeters);
            Assert.True(Math.Abs(r.BiasSeconds) < 0.05, "bias " + r.BiasSeconds);
            Assert.True(Math.Abs(r.PassUT - MeetingUT) < 0.05);
            Assert.Equal(Orbit(e).Period, r.PeriodSeconds, 6);
            Assert.Null(r.Reason);
        }

        [Fact]
        public void SamePeriodShiftedPhase_Match_WithBias()
        {
            // The case the period-only rule cannot see: same orbit, station 300 s ahead.
            OrbitSegment recorded = StationElements();
            double n = Orbit(recorded).GetMeanMotion();
            OrbitSegment live = StationElements(mEp: 0.5 + n * 300.0);

            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(recorded, MeetingUT), RecordedGuid, Live(live));

            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(r.MissDistanceMeters < 1.0, "a phase shift alone never counts as moved, miss " + r.MissDistanceMeters);
            Assert.Equal(300.0, r.BiasSeconds, 1);
            Assert.Equal(MeetingUT - 300.0, r.PassUT, 1);

            // Behind instead of ahead: negative bias.
            OrbitSegment behind = StationElements(mEp: 0.5 - n * 250.0);
            StationOrbitMatchResult rb = StationOrbitMatch.Classify(MeetingOn(recorded, MeetingUT), RecordedGuid, Live(behind));
            Assert.Equal(-250.0, rb.BiasSeconds, 1);
        }

        [Fact]
        public void Bias_StaysWithinHalfAPeriod()
        {
            OrbitSegment recorded = StationElements();
            TwoBodyOrbit o = Orbit(recorded);
            double n = o.GetMeanMotion();
            // A shift of 0.9 periods is the same as 0.1 periods behind.
            OrbitSegment live = StationElements(mEp: 0.5 + n * 0.9 * o.Period);
            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(recorded, MeetingUT), RecordedGuid, Live(live));
            Assert.Equal(-0.1 * o.Period, r.BiasSeconds, 1);
            Assert.True(Math.Abs(r.BiasSeconds) <= 0.5 * o.Period);
        }

        [Fact]
        public void Reboost20km_Moved()
        {
            OrbitSegment recorded = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(StationElements(sma: 720000.0)));

            Assert.Equal(StationOrbitClass.Moved, r.Class);
            Assert.InRange(r.MissDistanceMeters, 19000.0, 21000.0);
            Assert.Contains("limit", r.Reason);
            Assert.False(double.IsNaN(r.BiasSeconds)); // Moved still carries the numbers
        }

        [Fact]
        public void SmallReboostInsideLimit_Match()
        {
            OrbitSegment recorded = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(StationElements(sma: 700100.0)));

            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.InRange(r.MissDistanceMeters, 80.0, 120.0);
            Assert.True(r.MissDistanceMeters < r.MoveLimitMeters);
        }

        [Fact]
        public void InclinationChange_Moved()
        {
            // Meeting 90 deg past the node (argPe 0 and mean anomaly pi/2 at E, near circular).
            OrbitSegment recorded = StationElements(ecc: 0.0001, argPe: 0.0, mEp: 0.0);
            double n = Orbit(recorded).GetMeanMotion();
            double meetUT = (Math.PI / 2.0) / n;
            OrbitSegment tilted = StationElements(ecc: 0.0001, argPe: 0.0, mEp: 0.0, inc: 6.0);

            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(recorded, meetUT), RecordedGuid, Live(tilted));

            Assert.Equal(StationOrbitClass.Moved, r.Class);
            // r * sin(1 deg) out of plane.
            Assert.InRange(r.MissDistanceMeters, 11500.0, 12800.0);
        }

        [Fact]
        public void Eccentric_NearestPointAndPassTime()
        {
            OrbitSegment e = StationElements(sma: 1000000.0, ecc: 0.3, mEp: 0.0);
            TwoBodyOrbit o = Orbit(e);

            // At periapsis (mean anomaly 0 at UT 0 + one period) a 50 m radial offset is
            // perpendicular to the path: miss = 50 m, pass = E.
            double atPe = o.Period;
            Vector3d pPe = o.GetPositionAtUT(atPe);
            double rPe = Math.Sqrt(pPe.x * pPe.x + pPe.y * pPe.y + pPe.z * pPe.z);
            var radial = new Vector3d(pPe.x / rPe * 50.0, pPe.y / rPe * 50.0, pPe.z / rPe * 50.0);
            StationOrbitMatchResult rPeResult = StationOrbitMatch.Classify(MeetingOn(e, atPe, radial), RecordedGuid, Live(e));
            Assert.Equal(50.0, rPeResult.MissDistanceMeters, 2);
            Assert.Equal(atPe, rPeResult.PassUT, 2);

            // At a generic point an out-of-plane offset is perpendicular to the path too.
            double ut = 0.37 * o.Period;
            o.GetStateAtUT(ut, out Vector3d pos, out Vector3d vel);
            var h = new Vector3d(pos.y * vel.z - pos.z * vel.y, pos.z * vel.x - pos.x * vel.z, pos.x * vel.y - pos.y * vel.x);
            double hm = Math.Sqrt(h.x * h.x + h.y * h.y + h.z * h.z);
            var normal = new Vector3d(h.x / hm * 75.0, h.y / hm * 75.0, h.z / hm * 75.0);
            StationOrbitMatchResult rGen = StationOrbitMatch.Classify(MeetingOn(e, ut, normal), RecordedGuid, Live(e));
            Assert.Equal(75.0, rGen.MissDistanceMeters, 2);
            Assert.Equal(ut, rGen.PassUT, 2);
            Assert.Equal(StationOrbitClass.Match, rGen.Class);
        }

        [Fact]
        public void Landed_NotAnOrbit()
        {
            OrbitSegment e = StationElements();
            StationLiveOrbit live = Live(e);
            live.OnSurface = true;
            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(e, MeetingUT), RecordedGuid, live);
            Assert.Equal(StationOrbitClass.NotAnOrbit, r.Class);
            Assert.True(double.IsNaN(r.MissDistanceMeters));
        }

        [Fact]
        public void PeriapsisInAir_NotAnOrbit()
        {
            OrbitSegment recorded = StationElements();
            // Pe = 650 km * 0.95 = 617.5 km radius = 17.5 km altitude, inside Kerbin's 70 km air.
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(StationElements(sma: 650000.0, ecc: 0.05)));
            Assert.Equal(StationOrbitClass.NotAnOrbit, r.Class);
            Assert.Contains("periapsis", r.Reason);
        }

        [Fact]
        public void Escaping_NotAnOrbit()
        {
            OrbitSegment recorded = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(StationElements(sma: -1000000.0, ecc: 1.5)));
            Assert.Equal(StationOrbitClass.NotAnOrbit, r.Class);
        }

        [Fact]
        public void OtherBody()
        {
            OrbitSegment recorded = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(StationElements(body: "Mun")));
            Assert.Equal(StationOrbitClass.OtherBody, r.Class);
        }

        [Fact]
        public void NotFound_Gone()
        {
            OrbitSegment e = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(e, MeetingUT), RecordedGuid, default(StationLiveOrbit));
            Assert.Equal(StationOrbitClass.Gone, r.Class);
        }

        [Fact]
        public void DifferentLaunchGuid_Gone()
        {
            OrbitSegment e = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(e, MeetingUT), RecordedGuid, Live(e, guid: "99999999888888887777777766666666"));
            Assert.Equal(StationOrbitClass.Gone, r.Class);
            Assert.Contains("different launch", r.Reason);
        }

        [Fact]
        public void UnknownGuid_FallsBackToPid()
        {
            OrbitSegment e = StationElements();
            Assert.Equal(StationOrbitClass.Match,
                StationOrbitMatch.Classify(MeetingOn(e, MeetingUT), null, Live(e)).Class);
            Assert.Equal(StationOrbitClass.Match,
                StationOrbitMatch.Classify(MeetingOn(e, MeetingUT), RecordedGuid, Live(e, guid: null)).Class);
            // Formatting differences are not a different launch (dashes, case).
            Assert.Equal(StationOrbitClass.Match,
                StationOrbitMatch.Classify(MeetingOn(e, MeetingUT), RecordedGuid,
                    Live(e, guid: "AAAA1111-BBBB-2222-CCCC-3333DDDD4444")).Class);
        }

        // --- the orbit-scaled move limit (owner decision Q5) ---

        private static double CircularLimit(double a, double mu, double dv) => 4.0 * a * dv / Math.Sqrt(mu / a);

        [Fact]
        public void MoveLimit_Circular_IsFourADvOverV()
        {
            double a = 680000.0;
            double limit = StationOrbitMatch.ComputeMoveLimitMeters(a, 0.0, KerbinMu, a, 0.4);
            Assert.Equal(CircularLimit(a, KerbinMu, 0.4), limit, 6);
            Assert.InRange(limit, 470.0, 485.0); // 80 km above Kerbin: ~477 m
        }

        [Fact]
        public void MoveLimit_LowKerbinOrbit_About500m()
        {
            double a = 700000.0; // 100 km
            double limit = StationOrbitMatch.ComputeMoveLimitMeters(a, 0.0, KerbinMu, a, StationOrbitMatch.StationMoveToleranceDeltaV);
            Assert.InRange(limit, 480.0, 520.0);

            // The committed bdock-recorded station orbit (sma 709717 m, e 0.0107).
            double bdock = StationOrbitMatch.ComputeMoveLimitMeters(709716.76, 0.0107, KerbinMu, 709716.76, 0.4);
            Assert.InRange(bdock, 500.0, 560.0);
        }

        [Fact]
        public void MoveLimit_MunOrbit_LargerThanLowKerbinOrbit()
        {
            double mun = StationOrbitMatch.ComputeMoveLimitMeters(230000.0, 0.0, MunMu, 230000.0, 0.4);
            double lko = StationOrbitMatch.ComputeMoveLimitMeters(700000.0, 0.0, KerbinMu, 700000.0, 0.4);
            Assert.True(mun > lko);
            Assert.InRange(mun, 680.0, 700.0); // 30 km above the Mun: ~691 m
        }

        [Fact]
        public void MoveLimit_Eccentric_BoundsTheCircularCase_AndScalesWithDv()
        {
            double circ = StationOrbitMatch.ComputeMoveLimitMeters(700000.0, 0.0, KerbinMu, 700000.0, 0.4);
            double ecc = StationOrbitMatch.ComputeMoveLimitMeters(700000.0, 0.05, KerbinMu, 700000.0, 0.4);
            Assert.True(ecc > circ);
            double ecc2 = StationOrbitMatch.ComputeMoveLimitMeters(700000.0, 0.05, KerbinMu, 700000.0, 0.8);
            Assert.Equal(2.0 * ecc, ecc2, 6);
            Assert.True(double.IsNaN(StationOrbitMatch.ComputeMoveLimitMeters(-1.0, 0.0, KerbinMu, 1.0, 0.4)));
            Assert.True(double.IsNaN(StationOrbitMatch.ComputeMoveLimitMeters(700000.0, 1.2, KerbinMu, 1.0, 0.4)));
        }

        [Fact]
        public void MoveLimit_BoundsALinearizedWorstImpulse()
        {
            // A prograde 0.4 m/s burn on a near-circular orbit moves the opposite side by
            // 4 a dv / v; the bound must cover it (and is not wildly larger).
            OrbitSegment recorded = StationElements(ecc: 1e-7, argPe: 0.0, mEp: 0.0);
            TwoBodyOrbit o = Orbit(recorded);
            double v = Math.Sqrt(KerbinMu / 700000.0);
            double newSma = 1.0 / (2.0 / 700000.0 - (v + 0.4) * (v + 0.4) / KerbinMu);
            // Raised orbit with the burn point as periapsis, the opposite side as apoapsis.
            double newEcc = 1.0 - 700000.0 / newSma;
            OrbitSegment raised = StationElements(sma: newSma, ecc: newEcc, argPe: 0.0, mEp: 0.0);
            // Meet half an orbit after the burn point (UT 0 = periapsis).
            double meetUT = 0.5 * o.Period;
            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(recorded, meetUT), RecordedGuid, Live(raised));
            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.InRange(r.MissDistanceMeters, 0.9 * CircularLimit(700000.0, KerbinMu, 0.4), r.MoveLimitMeters);
        }
    }
}
