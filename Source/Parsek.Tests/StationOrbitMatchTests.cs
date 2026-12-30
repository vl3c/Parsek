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

        // The recorded station on e at ut: its position (plus an offset) and its velocity, as a
        // conic-sourced meeting point carries them.
        private static StationMeetingPoint MeetingOn(OrbitSegment e, double ut, Vector3d extraOffset = default(Vector3d),
            bool withVelocity = true, double mu = KerbinMu)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, mu, out TwoBodyOrbit o));
            o.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            return new StationMeetingPoint
            {
                Source = StationMeetingSource.DockBranchPoint,
                BodyName = e.bodyName,
                UT = ut,
                Inertial = new Vector3d(p.x + extraOffset.x, p.y + extraOffset.y, p.z + extraOffset.z),
                HasVelocity = withVelocity,
                InertialVelocity = withVelocity ? v : default(Vector3d),
            };
        }

        // The KSP-native elements (degrees, mean anomaly in radians) of the conic through a
        // stored-frame state, the frame TryCreateFromSegmentStoredFrame reads them back in.
        internal static OrbitSegment SegmentFromState(Vector3d p, Vector3d v, double ut, double mu = KerbinMu, string body = "Kerbin")
        {
            Assert.True(TwoBodyOrbit.TryCreate(p, v, mu, ut, out TwoBodyOrbit o));
            const double r2d = 180.0 / Math.PI;
            return new OrbitSegment
            {
                bodyName = body,
                semiMajorAxis = o.SemiMajorAxis,
                eccentricity = o.Eccentricity,
                inclination = o.Inclination * r2d,
                longitudeOfAscendingNode = o.LongitudeOfAscendingNode * r2d,
                argumentOfPeriapsis = o.ArgumentOfPeriapsis * r2d,
                meanAnomalyAtEpoch = o.MeanAnomalyAtEpoch,
                epoch = ut,
            };
        }

        public enum BurnDirection { Prograde, RadialOut, Normal }

        // The recorded station's orbit after an impulse of dv at ut in one direction: the station
        // is still exactly at the meeting point at ut, only its velocity changed.
        private static OrbitSegment BurnAt(OrbitSegment e, double ut, BurnDirection dir, double dv, double mu = KerbinMu)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, mu, out TwoBodyOrbit o));
            o.GetStateAtUT(ut, out Vector3d p, out Vector3d v);
            Vector3d u;
            switch (dir)
            {
                case BurnDirection.Prograde:
                    u = v;
                    break;
                case BurnDirection.RadialOut:
                    u = p;
                    break;
                default:
                    u = new Vector3d(p.y * v.z - p.z * v.y, p.z * v.x - p.x * v.z, p.x * v.y - p.y * v.x);
                    break;
            }
            double m = Math.Sqrt(u.x * u.x + u.y * u.y + u.z * u.z);
            var nv = new Vector3d(v.x + u.x / m * dv, v.y + u.y / m * dv, v.z + u.z / m * dv);
            return SegmentFromState(p, nv, ut, mu, e.bodyName);
        }

        private static double Speed(Vector3d a, Vector3d b)
        {
            double dx = a.x - b.x, dy = a.y - b.y, dz = a.z - b.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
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
            Assert.True(r.SpeedDeltaMetersPerSecond < 1e-3, "speed delta " + r.SpeedDeltaMetersPerSecond);
            Assert.False(r.MovedBySpeed);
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
            // The nearest point of the same orbit is the meeting point, at the same velocity: a
            // phase shift only re-times (owner ruling), whatever the station's speed check reads.
            Assert.True(r.SpeedDeltaMetersPerSecond < 1e-3, "phase shift speed delta " + r.SpeedDeltaMetersPerSecond);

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
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, meetUT, withVelocity: false), RecordedGuid, Live(raised));
            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.InRange(r.MissDistanceMeters, 0.9 * CircularLimit(700000.0, KerbinMu, 0.4),
                StationOrbitMatch.ComputeMoveLimitMeters(newSma, newEcc, KerbinMu, 700000.0, 0.4));

            // With the recorded velocity the same burn still matches: at the opposite side the
            // station passes about 1.2 m/s off the recorded velocity, three times the burn (the apoapsis of the raised
            // orbit, compared at the nearest point).
            StationOrbitMatchResult rv = StationOrbitMatch.Classify(MeetingOn(recorded, meetUT), RecordedGuid, Live(raised));
            Assert.Equal(StationOrbitClass.Match, rv.Class);
            Assert.False(rv.MovedBySpeed);
            Assert.True(rv.MissDistanceMeters <= rv.MoveLimitMeters);
            Assert.InRange(rv.SpeedDeltaMetersPerSecond, 1.15, 1.25);
            Assert.True(rv.SpeedDeltaMetersPerSecond < rv.SpeedLimitMetersPerSecond);
        }

        // ---- The speed check (owner ruling 2026-12-12, fable review E1) -----------------------

        [Theory]
        [InlineData(BurnDirection.Prograde, 20.0, true)]
        [InlineData(BurnDirection.Prograde, 5.0, false)]
        [InlineData(BurnDirection.Prograde, 0.3, false)]
        [InlineData(BurnDirection.Prograde, -20.0, true)]
        [InlineData(BurnDirection.Prograde, -5.0, false)]
        [InlineData(BurnDirection.RadialOut, 20.0, true)]
        [InlineData(BurnDirection.RadialOut, 5.0, false)]
        [InlineData(BurnDirection.Normal, 20.0, true)]
        [InlineData(BurnDirection.Normal, 5.0, false)]
        public void BurnAtTheMeetingPoint_MovedOnlyAboveTheSpeedLimit(BurnDirection dir, double dv, bool moved)
        {
            // The station burns exactly at the meeting point: its new orbit still passes the
            // point (miss ~0), only its velocity there differs by |dv|.
            OrbitSegment recorded = StationElements();
            OrbitSegment burned = BurnAt(recorded, MeetingUT, dir, dv);

            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(recorded, MeetingUT), RecordedGuid, Live(burned));

            Assert.True(r.MissDistanceMeters < 1.0, "the burned orbit still passes the point, miss " + r.MissDistanceMeters);
            Assert.True(r.MissDistanceMeters < r.MoveLimitMeters);
            Assert.Equal(Math.Abs(dv), r.SpeedDeltaMetersPerSecond, 2);
            Assert.True(Math.Abs(r.BiasSeconds) < 1.0, "bias " + r.BiasSeconds);
            if (moved)
            {
                Assert.Equal(StationOrbitClass.Moved, r.Class);
                Assert.True(r.MovedBySpeed);
                Assert.Contains("m/s off the recorded station's (limit 15.0", r.Reason);
            }
            else
            {
                Assert.Equal(StationOrbitClass.Match, r.Class);
                Assert.False(r.MovedBySpeed);
                Assert.Null(r.Reason);
            }
        }

        [Fact]
        public void PlaneChangeAtTheMeetingPoint_Moved()
        {
            // The review's cell: the velocity rotated 5 deg out of plane at the meeting instant.
            // The miss is 0, the speed difference about 2 v sin(2.5 deg), some 196 m/s.
            OrbitSegment recorded = StationElements();
            TwoBodyOrbit o = Orbit(recorded);
            o.GetStateAtUT(MeetingUT, out Vector3d p, out Vector3d v);
            var h = new Vector3d(p.y * v.z - p.z * v.y, p.z * v.x - p.x * v.z, p.x * v.y - p.y * v.x);
            double hm = Math.Sqrt(h.x * h.x + h.y * h.y + h.z * h.z);
            double vm = Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            double c = Math.Cos(5.0 * Math.PI / 180.0), sn = Math.Sin(5.0 * Math.PI / 180.0);
            var tilted = new Vector3d(v.x * c + h.x / hm * vm * sn, v.y * c + h.y / hm * vm * sn, v.z * c + h.z / hm * vm * sn);

            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(SegmentFromState(p, tilted, MeetingUT)));

            Assert.Equal(StationOrbitClass.Moved, r.Class);
            Assert.True(r.MovedBySpeed);
            Assert.True(r.MissDistanceMeters < 1.0, "miss " + r.MissDistanceMeters);
            Assert.InRange(r.SpeedDeltaMetersPerSecond, 2.0 * vm * Math.Sin(2.5 * Math.PI / 180.0) - 1.0,
                2.0 * vm * Math.Sin(2.5 * Math.PI / 180.0) + 1.0);
        }

        [Theory]
        [InlineData(1000000.0, 0.3, 0.37)]   // eccentric, a generic point
        [InlineData(1000000.0, 0.3, 0.0)]    // eccentric, at periapsis
        [InlineData(1000000.0, 0.3, 0.5)]    // eccentric, at apoapsis
        [InlineData(10000000.0, 0.001, 0.2)] // high orbit
        public void BurnAtTheMeetingPoint_EccentricAndHighOrbits(double sma, double ecc, double periodFraction)
        {
            OrbitSegment recorded = StationElements(sma: sma, ecc: ecc, mEp: 0.0);
            double ut = (1.0 + periodFraction) * Orbit(recorded).Period;

            StationOrbitMatchResult same = StationOrbitMatch.Classify(MeetingOn(recorded, ut), RecordedGuid, Live(recorded));
            Assert.Equal(StationOrbitClass.Match, same.Class);
            Assert.True(same.SpeedDeltaMetersPerSecond < 1e-3, "unchanged orbit speed delta " + same.SpeedDeltaMetersPerSecond);

            StationOrbitMatchResult small = StationOrbitMatch.Classify(
                MeetingOn(recorded, ut), RecordedGuid, Live(BurnAt(recorded, ut, BurnDirection.Prograde, 1.5)));
            Assert.Equal(StationOrbitClass.Match, small.Class);
            Assert.Equal(1.5, small.SpeedDeltaMetersPerSecond, 2);

            foreach (BurnDirection dir in new[] { BurnDirection.Prograde, BurnDirection.RadialOut, BurnDirection.Normal })
            {
                StationOrbitMatchResult r = StationOrbitMatch.Classify(
                    MeetingOn(recorded, ut), RecordedGuid, Live(BurnAt(recorded, ut, dir, 40.0)));
                Assert.Equal(StationOrbitClass.Moved, r.Class);
                Assert.True(r.MovedBySpeed, dir + ": " + r.Reason);
                Assert.Equal(40.0, r.SpeedDeltaMetersPerSecond, 1);
            }
        }

        [Fact]
        public void EccentricPhaseShift_SpeedDeltaNearZero()
        {
            OrbitSegment recorded = StationElements(sma: 1000000.0, ecc: 0.3, mEp: 0.0);
            OrbitSegment shifted = StationElements(sma: 1000000.0, ecc: 0.3, mEp: 1.3);
            double ut = 0.37 * Orbit(recorded).Period;

            StationOrbitMatchResult r = StationOrbitMatch.Classify(MeetingOn(recorded, ut), RecordedGuid, Live(shifted));

            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(r.MissDistanceMeters < 1.0);
            Assert.True(r.SpeedDeltaMetersPerSecond < 1e-3, "speed delta " + r.SpeedDeltaMetersPerSecond);
        }

        [Fact]
        public void MeetingWithoutVelocity_DistanceAlone()
        {
            OrbitSegment recorded = StationElements();
            OrbitSegment burned = BurnAt(recorded, MeetingUT, BurnDirection.Prograde, 2.5);

            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT, withVelocity: false), RecordedGuid, Live(burned));

            Assert.Equal(StationOrbitClass.Match, r.Class);
            Assert.True(double.IsNaN(r.SpeedDeltaMetersPerSecond));
            Assert.False(r.MovedBySpeed);
        }

        [Fact]
        public void DistanceMovedWinsOverSpeed_ReasonNamesTheMiss()
        {
            OrbitSegment recorded = StationElements();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(
                MeetingOn(recorded, MeetingUT), RecordedGuid, Live(StationElements(sma: 720000.0)));

            Assert.Equal(StationOrbitClass.Moved, r.Class);
            Assert.False(r.MovedBySpeed);
            Assert.Contains(" m from the meeting point", r.Reason);
            Assert.True(r.SpeedDeltaMetersPerSecond > r.SpeedLimitMetersPerSecond);
        }

        // ---- a pushed station is in its place (owner, 2026-12-29) ------------------------------

        // Gravity and the size of the orbit: low over Kerbin, over the Mun and over Gilly, whose 20 m/s make 5% the smaller limit.
        public static TheoryData<double, double, double> Orbits => new TheoryData<double, double, double>
        {
            { KerbinMu, 700000.0, 0.0 }, { KerbinMu, 700000.0, 0.04 }, { KerbinMu, 3463000.0, 0.001 }, { KerbinMu, 1000000.0, 0.3 },
            { MunMu, 230000.0, 0.0 }, { MunMu, 230000.0, 0.1 }, { 8289449.8, 21000.0, 0.0 }, { 8289449.8, 25000.0, 0.15 },
        };

        // catches: a limit that holds for a push at one place, in one direction or of a small size alone. 0.4 m/s and 2 m/s failed every row.
        [Theory]
        [MemberData(nameof(Orbits))]
        public void AnyPushOfUpToFiveMetersPerSecond_LeavesTheStationInPlace(double mu, double sma, double ecc)
        {
            OrbitSegment recorded = StationElements(sma: sma, ecc: ecc, mEp: 0.0);
            double push = Math.Min(5.0, 0.05 * Math.Sqrt(mu / sma)), period = 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / mu);
            double worstMiss = 0.0, worstSpeed = 0.0;
            foreach (BurnDirection dir in new[] { BurnDirection.Prograde, BurnDirection.RadialOut, BurnDirection.Normal })
                foreach (double dv in new[] { push, -push })
                    for (int at = 0; at < 8; at++)
                        for (int meets = 0; meets < 8; meets++)
                        {
                            StationMeetingPoint meeting = MeetingOn(recorded, 4.0 * period + period * meets / 8.0, mu: mu);
                            StationLiveOrbit live = Live(BurnAt(recorded, period * at / 8.0, dir, dv, mu));
                            live.BodyGravParameter = mu;
                            live.BodyRadius = 1000.0;
                            live.BodyHasAtmosphere = false;
                            StationOrbitMatchResult r = StationOrbitMatch.Classify(meeting, RecordedGuid, live);
                            Assert.True(r.Class == StationOrbitClass.Match, dir + " " + dv + " at " + at + "/8, met at " + meets + "/8: " + r.Reason);
                            worstMiss = Math.Max(worstMiss, r.MissDistanceMeters / r.MoveLimitMeters);
                            worstSpeed = Math.Max(worstSpeed, r.SpeedDeltaMetersPerSecond / r.SpeedLimitMetersPerSecond);
                        }
            // Nor is it much wider than what a push does.
            Assert.InRange(worstMiss, ecc > 0.1 ? 0.8 : 0.93, 1.0);
            Assert.InRange(worstSpeed, ecc > 0.1 ? 0.7 : 0.92, 1.0);
        }

        // catches: small steps that add up to a free move: what counts is the orbit it is on now, and opposite pushes cancel.
        [Fact]
        public void PushesCountTogether_AndOppositeOnesCancel()
        {
            OrbitSegment recorded = StationElements(ecc: 0.0, mEp: 0.0);
            double period = Orbit(recorded).Period;
            StationMeetingPoint meeting = MeetingOn(recorded, 0.5 * period);
            OrbitSegment one = BurnAt(recorded, 0.0, BurnDirection.Prograde, 3.0);
            OrbitSegment two = BurnAt(one, Orbit(one).Period, BurnDirection.Prograde, 3.0);
            OrbitSegment back = BurnAt(two, 2.0 * Orbit(two).Period - Orbit(two).Period + Orbit(one).Period, BurnDirection.Prograde, -4.0);
            Assert.Equal(StationOrbitClass.Match, StationOrbitMatch.Classify(meeting, RecordedGuid, Live(one)).Class);
            Assert.Equal(StationOrbitClass.Moved, StationOrbitMatch.Classify(meeting, RecordedGuid, Live(two)).Class);
            Assert.Equal(StationOrbitClass.Match, StationOrbitMatch.Classify(meeting, RecordedGuid, Live(back)).Class);
        }

        // catches: the limits of a turned launch (StationOverhead, StationTurn) widened together with the one for a push.
        [Fact]
        public void TheLimitOfATurnedLaunch_KeepsItsOwnImpulse()
            => Assert.Equal(0.4, StationOrbitMatch.StationMoveToleranceDeltaV);
    }
}
