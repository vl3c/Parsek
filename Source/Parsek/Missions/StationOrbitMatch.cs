using System;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // Does the live station still pass the recorded meeting point (todo LOOPED-DOCK-LIVE-STATION,
    // plan section 2.1 / 2.5)? One pure function answers both questions the looped dock needs:
    // WHEN the live station passes the point of its orbit nearest the meeting point (the timing
    // bias), and HOW FAR that point is from the meeting point, and HOW FAST the station passes it
    // against the recorded station (the "station moved" rule). All come from the same
    // nearest-point search, so timing and invalidation cannot disagree.
    //
    // Frame: the live elements are KSP-native (degrees, LAN from Planetarium.right, mean anomaly in
    // radians), the same convention a recorded OrbitSegment uses, and they are propagated through
    // TwoBodyOrbit.TryCreateFromSegmentStoredFrame, the stored element frame the meeting point is
    // already in (StationMeetingPoint). No live Planetarium.Zup is read. Pure: no Unity or KSP call.

    /// <summary>The station's standing against the recorded meeting point.</summary>
    internal enum StationOrbitClass
    {
        /// <summary>No live vessel is the recorded station: none carries its launch guid or a
        /// guid linked to it, and the recorded pid is absent or on another launch whose guid
        /// conclusively differs (recovered, destroyed, a new launch of the same craft file).</summary>
        Gone,
        /// <summary>Not a phase reference: on the surface, not closed (e &gt;= 1, degenerate
        /// period), or the orbit dips into the air or the ground
        /// (<see cref="MissionPeriodicity.IsPhaseAnchorEligible"/>).</summary>
        NotAnOrbit,
        /// <summary>Orbits a different body than the recorded meeting point.</summary>
        OtherBody,
        /// <summary>The live orbit no longer passes within the move limit of the meeting point, at
        /// any phase, or passes it at a velocity that differs from the recorded station's by more
        /// than <see cref="StationOrbitMatch.StationMoveToleranceSpeedMetersPerSecond"/> (owner
        /// ruling 2026-12-12: a station that changed speed there has moved too).</summary>
        Moved,
        /// <summary>The live orbit still passes the meeting point; a phase shift alone is a match
        /// (it is the bias).</summary>
        Match,
        /// <summary>Not an orbit's class: a base on the ground that stands too far from where the
        /// recordings leave it (<c>Logistics.RouteBaseGate</c>).</summary>
        LeftItsPlace
    }

    /// <summary>
    /// The live station read once per loop-unit build through
    /// <see cref="IStationGeometrySource"/>. Plain values so the classification is testable.
    /// </summary>
    internal struct StationLiveOrbit
    {
        /// <summary>A live vessel is the recorded station (loaded or on rails).</summary>
        public bool Found;
        /// <summary>The rule that found it (<see cref="LiveStationIdentity"/>): the recorded
        /// guid, a guid linked to it, or the recorded pid; None when not found.</summary>
        public LiveStationMatch Match;
        /// <summary>The live vessel's own id (<c>Vessel.persistentId</c>), 0 when that is not known.</summary>
        public uint VesselPid;
        /// <summary>Its attitude against the body's own axes when it was read (the recorder's anchor frame);
        /// all 0 when that is not known.</summary>
        public UnityEngine.Quaternion SurfaceAttitude;
        /// <summary>The live vessel's launch guid (<c>Vessel.id</c>), or null.</summary>
        public string LaunchGuid;
        /// <summary>The live vessel's name (<c>Vessel.vesselName</c>), or null: the station's
        /// name in the loop cancel message (<c>StationLoopCancel</c>).</summary>
        public string VesselName;
        /// <summary>Landed, splashed or prelaunch (stock keeps a pseudo-orbit on those).</summary>
        public bool OnSurface;
        /// <summary>Where a vessel on the surface stands (degrees, metres above the sea).</summary>
        public double Latitude, Longitude, Altitude;
        /// <summary>On rails (<c>Vessel.packed</c>): its elements stay fixed, so a derived
        /// bias is stable. A loaded vessel's elements carry per-frame physics noise.</summary>
        public bool Packed;
        /// <summary>The live orbit's elements, KSP-native units, <c>bodyName</c> = the body orbited.</summary>
        public OrbitSegment Elements;
        public double BodyGravParameter;
        public double BodyRadius;
        public bool BodyHasAtmosphere;
        public double BodyAtmosphereDepth;
        /// <summary>When it was read; 0 when that is not known.</summary>
        public double ReadUT;
        /// <summary>Not a live reading: the orbit the recordings left the station on, given to a loop whose
        /// real station is not there any more (<see cref="StationsAsFlown"/>). With <see cref="Found"/> off,
        /// no recorded orbit was found either.</summary>
        public bool AsRecorded;
    }

    /// <summary>The numbers of one classification. NaN where a stage did not run.</summary>
    internal struct StationOrbitMatchResult
    {
        public StationOrbitClass Class;
        /// <summary>The live orbit's period (seconds).</summary>
        public double PeriodSeconds;
        /// <summary>The UT, nearest the meeting instant E (within half a period), at which the live
        /// station passes the point of its orbit nearest the meeting point.</summary>
        public double PassUT;
        /// <summary>Distance from the meeting point to that nearest orbit point (metres): radial
        /// plus out-of-plane, never along-track.</summary>
        public double MissDistanceMeters;
        /// <summary>The orbit-scaled move limit (<see cref="StationOrbitMatch.ComputeMoveLimitMeters"/>).</summary>
        public double MoveLimitMeters;
        /// <summary>|live velocity at the nearest orbit point - recorded station velocity at the
        /// meeting point| (m/s, stored frame); NaN when the meeting point carries no velocity
        /// (<see cref="StationMeetingPoint.HasVelocity"/>), and then only the distance decides.</summary>
        public double SpeedDeltaMetersPerSecond;
        /// <summary>True when the class is Moved by the speed check alone (the miss is inside the
        /// limit).</summary>
        public bool MovedBySpeed;
        /// <summary>E - PassUT, in (-T/2, T/2]: positive = the live station passed the meeting
        /// point before the recorded instant (it is ahead of the recording).</summary>
        public double BiasSeconds;
        /// <summary>The live orbit is a match only against the orbit on which the flight's recordings leave the
        /// station (<see cref="StationMeetingPoint.HasLeft"/>): the flight itself changed it after the
        /// meeting, and the ship's coast is made to reach it (<see cref="StationApproachCoast"/>).</summary>
        public bool AsLeft;
        /// <summary>The live orbit against that one (metres, m/s); NaN when it was not read.</summary>
        public double LeftMissMeters;
        public double LeftSpeedDeltaMetersPerSecond;
        /// <summary>The orbit to put the station back on, from the recorded place and velocity
        /// (<see cref="StationOrbitMatch.TryRecordedAltitudes"/>), metres above the surface; 0 when
        /// not known. For the player's text only: no rule reads them.</summary>
        public double RecordedApoapsisMeters;
        public double RecordedPeriapsisMeters;
        /// <summary>Why the class is not Match, for the log; null on Match.</summary>
        public string Reason;
    }

    internal static class StationOrbitMatch
    {
        /// <summary>
        /// The impulse the move limit tolerates (owner decision Q5, 2026-12-10): "a few RCS puffs".
        /// A station whose orbit moved by no more than a worst-direction impulse of this size could
        /// produce still matches; the limit scales with the orbit, about 500 m in low Kerbin orbit
        /// (like a supply route's 500 m docking tolerance). The speed check has its own limit,
        /// <see cref="StationMoveToleranceSpeedMetersPerSecond"/>.
        /// </summary>
        internal const double StationMoveToleranceDeltaV = 0.4;

        /// <summary>
        /// The largest difference (m/s) between the live station's velocity where it passes
        /// nearest the meeting point and the recorded station's velocity there that still
        /// matches (owner ruling 2026-12-12: a station that changed speed at the meeting point
        /// has moved, though its path still passes the point). 2 m/s (owner ruling 2026-12-12,
        /// picked over the move-limit impulse 0.4): an undock push or a docking contact is
        /// ordinary play and moves a station about 1 m/s (LSD-1's station took 1.26 m/s from
        /// the undock after its recorded dock), while a real burn is tens of m/s. One constant,
        /// so the pick is a one-line change.
        /// </summary>
        internal const double StationMoveToleranceSpeedMetersPerSecond = 2.0;

        /// <summary>The same limit as a share of the station's speed, for slow orbits round small moons: the
        /// smaller of the two counts (route-and-loop-rules.md G8). Only against a reading that has the push of
        /// the undock in it (<see cref="StationMeetingPoint.LeftAlone"/>), which alone can be over 2%.</summary>
        internal const double StationMoveToleranceSpeedShare = 0.02;

        /// <summary>The most (m/s) a station's velocity may differ from the recorded one and still match.</summary>
        internal static double SpeedLimit(in StationMeetingPoint meeting)
            => meeting.HasLeft && meeting.LeftAlone
                ? Math.Min(StationMoveToleranceSpeedMetersPerSecond, StationMoveToleranceSpeedShare * meeting.LeftVelocity.magnitude)
                : StationMoveToleranceSpeedMetersPerSecond;

        // Coarse samples of the eccentric anomaly for the nearest-point search, then a golden
        // section refine around the best sample. 720 samples put the coarse step at 0.5 deg, far
        // below the width of any distance minimum of an ellipse.
        private const int NearestPointCoarseSamples = 720;
        private const int NearestPointRefineIterations = 80;

        /// <summary>
        /// Classifies the live station against <paramref name="meeting"/>. Order: Gone (no vessel,
        /// or <paramref name="recordedGuid"/> conclusively differs from the live launch guid with
        /// no link row joining them; an unknown guid, the all-zero guid included, falls back to
        /// pid-only, the <see cref="VesselLaunchIdentity"/> rule),
        /// NotAnOrbit (surface, open or degenerate, or periapsis at or below the atmosphere top /
        /// surface, the <see cref="MissionPeriodicity.IsPhaseAnchorEligible"/> contract), OtherBody,
        /// then Moved when the miss distance exceeds the orbit-scaled limit, then Moved when the
        /// live velocity at the nearest orbit point differs from the recorded station velocity by
        /// more than <see cref="StationMoveToleranceSpeedMetersPerSecond"/> (skipped when the meeting point
        /// carries no velocity), else Match. A phase shift alone keeps both near zero: the
        /// nearest point of the same orbit is the meeting point, at the same velocity. Pass time,
        /// miss distance, speed difference and bias are filled whenever the orbit propagates,
        /// Moved included.
        ///
        /// <para>A station off the recorded meeting is still in place on the orbit on which the flight's
        /// recordings leave it (<see cref="StationMeetingPoint.HasLeft"/>), within the same limits: only what
        /// happened after them counts as a move (owner, 2026-12-24).</para>
        /// </summary>
        internal static StationOrbitMatchResult Classify(
            in StationMeetingPoint meeting, string recordedGuid, in StationLiveOrbit live)
        {
            var result = new StationOrbitMatchResult
            {
                PeriodSeconds = double.NaN,
                PassUT = double.NaN,
                MissDistanceMeters = double.NaN,
                MoveLimitMeters = double.NaN,
                SpeedDeltaMetersPerSecond = double.NaN,
                BiasSeconds = double.NaN,
                LeftMissMeters = double.NaN,
                LeftSpeedDeltaMetersPerSecond = double.NaN,
            };

            if (!live.Found)
                return Fail(result, StationOrbitClass.Gone,
                    "no live vessel is the station (its guid, a guid linked to it, or its pid)");
            // The links variant: a station re-keyed by an undock (fresh pid and guid, joined to
            // the recorded guid by a link row) is still the station. An all-zero guid on either
            // side is unknown (VesselLaunchIdentity.KnownGuidOrNull), as LiveStationIdentity
            // reads it, so the resolver's pid fallback is not undone here.
            if (VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(
                    VesselLaunchIdentity.KnownGuidOrNull(recordedGuid),
                    VesselLaunchIdentity.KnownGuidOrNull(live.LaunchGuid)))
                return Fail(result, StationOrbitClass.Gone,
                    "live vessel is a different launch of the same craft (guid differs, no link)");

            if (live.OnSurface)
                return Fail(result, StationOrbitClass.NotAnOrbit, "on the surface");
            OrbitSegment e = live.Elements;
            if (!TwoBodyOrbit.AreSegmentElementsPropagatable(e, live.BodyGravParameter)
                || !(e.eccentricity < 1.0))
                return Fail(result, StationOrbitClass.NotAnOrbit, "not a closed orbit");
            double periapsisAltitude = e.semiMajorAxis * (1.0 - e.eccentricity) - live.BodyRadius;
            if (!MissionPeriodicity.IsPhaseAnchorEligible(
                    periapsisAltitude, live.BodyHasAtmosphere, live.BodyAtmosphereDepth))
                return Fail(result, StationOrbitClass.NotAnOrbit,
                    "periapsis " + periapsisAltitude.ToString("F0", CultureInfo.InvariantCulture)
                    + " m is in the air or the ground");

            if (!string.Equals(e.bodyName, meeting.BodyName, StringComparison.Ordinal))
                return Fail(result, StationOrbitClass.OtherBody,
                    "orbits " + (e.bodyName ?? "?") + ", recorded at " + (meeting.BodyName ?? "?"));

            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(e, live.BodyGravParameter, out TwoBodyOrbit orbit)
                || !IsFinite(orbit.Period) || orbit.Period <= 0.0)
                return Fail(result, StationOrbitClass.NotAnOrbit, "orbit does not propagate");

            result.PeriodSeconds = orbit.Period;
            if (!TryNearestPoint(orbit, meeting.Inertial, out double eccentricAnomaly,
                    out double missDistance, out double nearestRadius))
                return Fail(result, StationOrbitClass.NotAnOrbit, "nearest-point search failed");

            result.MissDistanceMeters = missDistance;
            result.PassUT = PassUTNearest(orbit, eccentricAnomaly, meeting.UT);
            result.BiasSeconds = meeting.UT - result.PassUT;
            result.MoveLimitMeters = ComputeMoveLimitMeters(
                e.semiMajorAxis, e.eccentricity, live.BodyGravParameter, nearestRadius,
                StationMoveToleranceDeltaV);
            if (meeting.HasVelocity)
            {
                // The live velocity where the live orbit passes nearest the meeting point (the
                // pass instant is that eccentric anomaly), same stored frame as the recorded one.
                orbit.GetStateAtUT(result.PassUT, out _, out Vector3d liveVelocity);
                result.SpeedDeltaMetersPerSecond = (liveVelocity - meeting.InertialVelocity).magnitude;
                // A first section of a few hundredths of a second misreads the speed: where it says
                // the station changed speed, the coast after it decides.
                if (meeting.HasSettledVelocity
                    && !(result.SpeedDeltaMetersPerSecond <= StationMoveToleranceSpeedMetersPerSecond))
                    result.SpeedDeltaMetersPerSecond = (liveVelocity - meeting.SettledVelocity).magnitude;
            }

            double speedLimit = SpeedLimit(meeting);
            if ((!(missDistance <= result.MoveLimitMeters)
                    || (meeting.HasVelocity && !(result.SpeedDeltaMetersPerSecond <= speedLimit)))
                && IsAsLeft(meeting, live, orbit, speedLimit, ref result))
            {
                result.AsLeft = true;
                result.Class = StationOrbitClass.Match;
                return result;
            }

            TryRecordedAltitudes(meeting, live.BodyGravParameter, live.BodyRadius,
                out result.RecordedApoapsisMeters, out result.RecordedPeriapsisMeters);
            if (!(missDistance <= result.MoveLimitMeters))
                return Fail(result, StationOrbitClass.Moved,
                    "orbit passes " + missDistance.ToString("F0", CultureInfo.InvariantCulture)
                    + " m from the meeting point (limit "
                    + result.MoveLimitMeters.ToString("F0", CultureInfo.InvariantCulture) + " m)");

            if (meeting.HasVelocity && !(result.SpeedDeltaMetersPerSecond <= speedLimit))
            {
                result.MovedBySpeed = true;
                return Fail(result, StationOrbitClass.Moved,
                    "passes the meeting point at a velocity "
                    + FormatSpeed(result.SpeedDeltaMetersPerSecond)
                    + " m/s off the recorded station's (limit "
                    + FormatSpeed(speedLimit) + " m/s)");
            }

            result.Class = StationOrbitClass.Match;
            return result;
        }

        /// <summary>
        /// The altitudes of the recorded orbit: the one the recordings leave the station on when
        /// that is known, else the one at the meeting. False (zeros) without a recorded velocity
        /// or when it is not a closed orbit clear of the surface. Pure.
        /// </summary>
        internal static bool TryRecordedAltitudes(
            in StationMeetingPoint meeting, double gravParameter, double bodyRadius,
            out double apoapsisMeters, out double periapsisMeters)
        {
            apoapsisMeters = periapsisMeters = 0.0;
            if (!meeting.HasLeft && !meeting.HasVelocity)
                return false;
            Vector3d r = meeting.HasLeft ? meeting.LeftInertial : meeting.Inertial;
            Vector3d v = meeting.HasLeft ? meeting.LeftVelocity
                : meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity;
            double radius = r.magnitude;
            double energy = v.sqrMagnitude / 2.0 - gravParameter / radius;
            if (!(gravParameter > 0.0) || !(radius > 0.0) || !(energy < 0.0))
                return false;
            double semiMajorAxis = -gravParameter / (2.0 * energy);
            double p = Vector3d.Cross(r, v).sqrMagnitude / gravParameter;
            double eccentricity = Math.Sqrt(Math.Max(0.0, 1.0 - p / semiMajorAxis));
            double pe = semiMajorAxis * (1.0 - eccentricity) - bodyRadius;
            double ap = semiMajorAxis * (1.0 + eccentricity) - bodyRadius;
            if (!(pe > 0.0) || !IsFinite(ap))
                return false;
            apoapsisMeters = ap;
            periapsisMeters = pe;
            return true;
        }

        // Whether the live orbit is the one on which the recordings leave the station.
        private static bool IsAsLeft(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, double speedLimit,
            ref StationOrbitMatchResult result)
        {
            if (!meeting.HasLeft || !TryNearestPoint(orbit, meeting.LeftInertial, out double at, out double miss, out double radius))
                return false;
            orbit.GetStateAtUT(PassUTNearest(orbit, at, meeting.LeftUT), out _, out Vector3d velocity);
            result.LeftMissMeters = miss;
            result.LeftSpeedDeltaMetersPerSecond = (velocity - meeting.LeftVelocity).magnitude;
            return miss <= ComputeMoveLimitMeters(live.Elements.semiMajorAxis, live.Elements.eccentricity,
                    live.BodyGravParameter, radius, StationMoveToleranceDeltaV)
                && result.LeftSpeedDeltaMetersPerSecond <= speedLimit;
        }

        /// <summary>
        /// The orbit-scaled move limit: an upper bound, to first order in
        /// <paramref name="deltaV"/>, on how far the PATH of the orbit (phase ignored) at radius
        /// <paramref name="pointRadius"/> can move under one impulse of that size, applied at the
        /// worst point of the orbit in the worst direction.
        ///
        /// <para>Derivation. With r = p / (1 + e_vec . u(theta)) for a fixed inertial direction
        /// u, an impulse dv at burn radius r_b with velocity v_b changes the angular momentum by
        /// dh_vec = r_b x dv and the eccentricity vector by
        /// de_vec = (dv x h + v_b x dh_vec) / mu, so |dh| &lt;= r_b dv and
        /// |de_vec| &lt;= (h + r_b v_b) dv / mu. The in-plane radial shift of the path is
        /// dr = r dp / p - (r^2 / p) de_vec . u with dp / p = 2 dh / h, so
        /// |dr| &lt;= dv [2 r r_b / h + r^2 (h + r_b v_b) / (p mu)]. The plane tilts by at most
        /// r_b dv / h, moving the point out of plane by at most r r_b dv / h, which the in-plane
        /// coefficient already bounds (2 r r_b / h). In-plane shape changes come from the radial
        /// and along-track parts of the impulse and the tilt from the normal part, so the combined
        /// displacement is at most dv times the larger coefficient. Taking the burn anywhere on
        /// the orbit, r_b &lt;= r_a (apoapsis) and v_b &lt;= v_p (periapsis speed):</para>
        /// <para>limit = dv [2 r r_a / h + r^2 (h + r_a v_p) / (p mu)], h = sqrt(mu p),
        /// p = a (1 - e^2).</para>
        /// <para>For a circular orbit (r = r_a = a, v_p = v, h = a v, mu = a v^2) this is exactly
        /// 4 a dv / v, the classic result: a prograde burn raises the opposite side by twice the
        /// semi-major axis change 2 a dv / v. 0.4 m/s gives about 477 m at 80 km above Kerbin, 499 m
        /// at 100 km and 690 m at 30 km above the Mun. NaN on unusable inputs.</para>
        /// </summary>
        internal static double ComputeMoveLimitMeters(
            double semiMajorAxis, double eccentricity, double gravParameter,
            double pointRadius, double deltaV)
        {
            if (!IsFinite(semiMajorAxis) || semiMajorAxis <= 0.0
                || !IsFinite(eccentricity) || eccentricity < 0.0 || eccentricity >= 1.0
                || !IsFinite(gravParameter) || gravParameter <= 0.0
                || !IsFinite(deltaV) || deltaV < 0.0)
                return double.NaN;
            double p = semiMajorAxis * (1.0 - eccentricity * eccentricity);
            double h = Math.Sqrt(gravParameter * p);
            double rApo = semiMajorAxis * (1.0 + eccentricity);
            double rPeri = semiMajorAxis * (1.0 - eccentricity);
            double vPeri = Math.Sqrt(gravParameter * (2.0 / rPeri - 1.0 / semiMajorAxis));
            double r = IsFinite(pointRadius) && pointRadius > 0.0
                ? Math.Min(Math.Max(pointRadius, rPeri), rApo)
                : rApo;
            double inPlane = 2.0 * r * rApo / h + r * r * (h + rApo * vPeri) / (p * gravParameter);
            double outOfPlane = r * rApo / h;
            return deltaV * Math.Max(inPlane, outOfPlane);
        }

        /// <summary>
        /// The point of the (elliptic) <paramref name="orbit"/> nearest <paramref name="target"/>
        /// (both in the stored element frame): eccentric anomaly, distance, and the orbit radius
        /// there. Coarse sampling over the eccentric anomaly, then a golden-section refine inside
        /// the best sample's neighbours. Pure.
        /// </summary>
        internal static bool TryNearestPoint(
            in TwoBodyOrbit orbit, Vector3d target,
            out double eccentricAnomaly, out double distance, out double radius)
        {
            eccentricAnomaly = double.NaN;
            distance = double.NaN;
            radius = double.NaN;
            if (!orbit.IsElliptic || !IsFinite(target.x) || !IsFinite(target.y) || !IsFinite(target.z))
                return false;

            double step = 2.0 * Math.PI / NearestPointCoarseSamples;
            double bestE = 0.0;
            double bestD = double.PositiveInfinity;
            for (int i = 0; i < NearestPointCoarseSamples; i++)
            {
                double ea = i * step;
                double d = DistanceAtEccentricAnomaly(orbit, ea, target);
                if (d < bestD)
                {
                    bestD = d;
                    bestE = ea;
                }
            }
            if (!IsFinite(bestD))
                return false;

            double lo = bestE - step;
            double hi = bestE + step;
            const double invPhi = 0.6180339887498949;
            double x1 = hi - invPhi * (hi - lo);
            double x2 = lo + invPhi * (hi - lo);
            double f1 = DistanceAtEccentricAnomaly(orbit, x1, target);
            double f2 = DistanceAtEccentricAnomaly(orbit, x2, target);
            for (int it = 0; it < NearestPointRefineIterations; it++)
            {
                if (f1 < f2)
                {
                    hi = x2; x2 = x1; f2 = f1;
                    x1 = hi - invPhi * (hi - lo);
                    f1 = DistanceAtEccentricAnomaly(orbit, x1, target);
                }
                else
                {
                    lo = x1; x1 = x2; f1 = f2;
                    x2 = lo + invPhi * (hi - lo);
                    f2 = DistanceAtEccentricAnomaly(orbit, x2, target);
                }
            }
            double refinedE = 0.5 * (lo + hi);
            double refinedD = DistanceAtEccentricAnomaly(orbit, refinedE, target);
            if (refinedD > bestD)
            {
                refinedE = bestE;
                refinedD = bestD;
            }
            eccentricAnomaly = NormalizeAngle(refinedE);
            distance = refinedD;
            radius = orbit.SemiMajorAxis * (1.0 - orbit.Eccentricity * Math.Cos(eccentricAnomaly));
            return IsFinite(distance) && IsFinite(radius);
        }

        /// <summary>The stored-frame position of <paramref name="orbit"/> at an eccentric anomaly
        /// (the same perifocal rotation <see cref="TwoBodyOrbit.GetStateAtUT"/> applies, reached
        /// through the UT the eccentric anomaly maps to).</summary>
        internal static Vector3d PositionAtEccentricAnomaly(in TwoBodyOrbit orbit, double eccentricAnomaly)
        {
            return orbit.GetPositionAtUT(UTOfEccentricAnomaly(orbit, eccentricAnomaly, orbit.Epoch));
        }

        /// <summary>The pass UT of the eccentric anomaly nearest <paramref name="nearUT"/>: the
        /// time of that mean anomaly, moved by whole periods into (nearUT - T/2, nearUT + T/2].</summary>
        internal static double PassUTNearest(in TwoBodyOrbit orbit, double eccentricAnomaly, double nearUT)
        {
            double ut = UTOfEccentricAnomaly(orbit, eccentricAnomaly, orbit.Epoch);
            double period = orbit.Period;
            double k = Math.Round((nearUT - ut) / period);
            ut += k * period;
            // Round half to even can leave the result on the lower edge; keep (-T/2, T/2].
            if (nearUT - ut > 0.5 * period) ut += period;
            else if (nearUT - ut <= -0.5 * period) ut -= period;
            return ut;
        }

        /// <summary>
        /// <paramref name="passUT"/> made exact. The nearest point is found to half the digits of a number, which round the Sun
        /// is hundreds of metres of the orbit. Pure.
        /// </summary>
        internal static double RefinePassUT(in TwoBodyOrbit orbit, Vector3d target, double passUT)
        {
            orbit.GetStateAtUT(passUT, out Vector3d at, out Vector3d velocity);
            return passUT + Vector3d.Dot(target - at, velocity) / velocity.sqrMagnitude;
        }

        private static double UTOfEccentricAnomaly(in TwoBodyOrbit orbit, double eccentricAnomaly, double epoch)
        {
            double meanMotion = orbit.GetMeanMotion();
            double meanAnomaly = eccentricAnomaly - orbit.Eccentricity * Math.Sin(eccentricAnomaly);
            double dM = NormalizeAngle(meanAnomaly - orbit.MeanAnomalyAtEpoch);
            return epoch + dM / meanMotion;
        }

        private static double DistanceAtEccentricAnomaly(in TwoBodyOrbit orbit, double eccentricAnomaly, Vector3d target)
        {
            Vector3d p = PositionAtEccentricAnomaly(orbit, eccentricAnomaly);
            double dx = p.x - target.x, dy = p.y - target.y, dz = p.z - target.z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>A speed for a log line or reason: two decimals, invariant ("n/a" when not
        /// finite).</summary>
        internal static string FormatSpeed(double metersPerSecond)
        {
            return IsFinite(metersPerSecond)
                ? metersPerSecond.ToString("F2", CultureInfo.InvariantCulture)
                : "n/a";
        }

        private static StationOrbitMatchResult Fail(
            StationOrbitMatchResult result, StationOrbitClass cls, string reason)
        {
            result.Class = cls;
            result.Reason = reason;
            return result;
        }

        private static double NormalizeAngle(double a)
        {
            double twoPi = 2.0 * Math.PI;
            a %= twoPi;
            if (a < 0.0) a += twoPi;
            return a;
        }

        internal static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
