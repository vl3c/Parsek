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
        /// than a push may change it (<see cref="StationOrbitMatch.ReachOfAPush"/>; owner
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
        /// <summary>Records the rule that found the vessel. A ship the station is docked to has a guid of
        /// its own, which says nothing against the station being there: the part was found by an id no other
        /// launch has. So the reading carries the recorded guid, and every check of it still holds.</summary>
        internal void NoteFoundBy(LiveStationMatch match, string recordedGuid)
        {
            Match = match;
            if (match == LiveStationMatch.Part)
                LaunchGuid = recordedGuid;
        }

        /// <summary>A live vessel is the recorded station (loaded or on rails).</summary>
        public bool Found;
        /// <summary>The rule that found it (<see cref="LiveStationIdentity"/>): the recorded
        /// guid, a guid linked to it, the recorded pid, or the ship that carries its root part; None
        /// when not found. Set through <see cref="NoteFoundBy"/>.</summary>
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
        /// <summary>Where it stands when it is on the surface (degrees).</summary>
        public double Latitude, Longitude;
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
        /// <summary>The farthest a push may have brought it (<see cref="StationOrbitMatch.ReachOfAPush"/>).</summary>
        public double MoveLimitMeters;
        /// <summary>|live velocity at the nearest orbit point - recorded station velocity at the
        /// meeting point| (m/s, stored frame); NaN when the meeting point carries no velocity
        /// (<see cref="StationMeetingPoint.HasVelocity"/>), and then only the distance decides.</summary>
        public double SpeedDeltaMetersPerSecond;
        /// <summary>The most it may be (<see cref="StationOrbitMatch.ReachOfAPush"/>).</summary>
        public double SpeedLimitMetersPerSecond;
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
        /// <summary>The live orbit is farther off than a push may bring it, and a match only because the ship reaches it by
        /// changing its last coast by so much (<see cref="StationReach"/>); NaN when it was not asked or no coast does.</summary>
        public double FollowsForMetersPerSecond;
        /// <summary>For a station that moved: how far off its recorded place the ship could follow it (metres), by its last coast
        /// (<see cref="StationReach.FarthestShare"/>) or as far as a push may bring it. NaN when no ship was asked.</summary>
        public double FarthestMeters;
        public bool IsFollowed => Class == StationOrbitClass.Match && FollowsForMetersPerSecond > 0.0;
        /// <summary>For a live station that does not match: the orbit to put it back on, and the one it is on. For the
        /// player's text and the log only: no rule reads them.</summary>
        public StationOrbitShape ExpectedOrbit, OrbitNow;
        /// <summary>Why the class is not Match, for the log; null on Match.</summary>
        public string Reason;
    }

    internal static class StationOrbitMatch
    {
        /// <summary>
        /// The impulse (m/s) behind the limits of a turned launch and of a station that is left
        /// (<see cref="StationOverhead"/>, <see cref="StationTurn"/>): how far off its turned place a station may stand
        /// there. It is not how far a station may be pushed, which is <see cref="MostPushMetersPerSecond"/>.
        /// </summary>
        internal const double StationMoveToleranceDeltaV = 0.4;

        /// <summary>How much (m/s) a station may be pushed since the recorded flight, all pushes together, and still be in
        /// place (owner, 2026-12-29: "docking pushes the station a bit - this is normal in gameplay"). Opposite pushes cancel: only the
        /// orbit it is on now is read.</summary>
        internal const double MostPushMetersPerSecond = 5.0;

        /// <summary>The same as a share of the station's speed, for slow orbits round small moons: the smaller of the
        /// two counts.</summary>
        internal const double MostPushShare = 0.05;

        /// <summary>
        /// As far beside the recorded place (metres) and as much faster or slower there (m/s) as the largest push allowed can bring a station
        /// whose recorded orbit is <paramref name="then"/>, wherever on it and in whatever direction the push was.
        /// Upper bounds. The distance is <see cref="ComputeMoveLimitMeters"/> of the push, which leaves out what grows with its
        /// square (12% round Gilly); for a round orbit the factor makes it exact, 4 a x (1 + x/2) / (1 - 2x - x^2) with x = dv / v. The speed there
        /// changes by dv (1 + 2 rApo / rPeri): three times the push on a round orbit. Pure.
        /// </summary>
        internal static void ReachOfAPush(in TwoBodyOrbit then, double gravParameter, double pointRadius, out double meters, out double metersPerSecond)
        {
            double speed = Math.Sqrt(gravParameter / then.SemiMajorAxis);
            double push = Math.Min(MostPushMetersPerSecond, MostPushShare * speed);
            double x = push / speed;
            meters = ComputeMoveLimitMeters(then.SemiMajorAxis, then.Eccentricity, gravParameter, pointRadius, push)
                * (1.0 + 0.5 * x) / (1.0 - 2.0 * x - x * x) * PushRounding;
            metersPerSecond = push * (1.0 + 2.0 * (1.0 + then.Eccentricity) / (1.0 - then.Eccentricity)) * (1.0 + x) * PushRounding;
        }

        // Room for rounding in ReachOfAPush, which the farthest push reaches exactly.
        private const double PushRounding = 1.001;

        // The recorded orbit a push is measured from: the one through the place with that velocity, else the live one.
        private static TwoBodyOrbit OrbitThen(Vector3d position, Vector3d velocity, bool hasVelocity, double ut, double gravParameter, in TwoBodyOrbit live)
            => hasVelocity && TwoBodyOrbit.TryCreate(position, velocity, gravParameter, ut, out TwoBodyOrbit then) && then.Eccentricity < 1.0
                && then.SemiMajorAxis > 0.0 ? then : live;

        // Places of a lap DriftOf looks at, and the steps that bring it to the live orbit's nearest one.
        private const int DriftPlaces = 36;
        private const int DriftSteps = 4;

        /// <summary>
        /// How far a station that was pushed since the recorded flight stands off the orbit it was met on, at the worst place of the
        /// lap: metres beside it, and m/s. A launch that is turned meets it at any place of the lap, so the limits of such a launch
        /// (<see cref="StationOverhead"/>, <see cref="StationTurn"/>) grow by this, and a pushed station is met as often as before.
        /// One that is farther off than a push may bring it, and that its ship still reaches (<see cref="StationReach"/>), counts as
        /// far as the ship can follow it. Both 0 for any other, and where the recording does not tell its orbit. Pure.
        /// </summary>
        internal static void DriftOf(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, out double meters, out double metersPerSecond)
        {
            meters = metersPerSecond = 0.0;
            double mu = live.BodyGravParameter;
            if (!meeting.HasVelocity || !TwoBodyOrbit.TryCreate(
                    meeting.Inertial, meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity, mu, meeting.UT,
                    out TwoBodyOrbit then)
                || !(then.Eccentricity < 1.0) || !TryNearestPoint(orbit, meeting.Inertial, out double at, out _, out _))
                return;
            double pass = PassUTNearest(orbit, at, meeting.UT), step = then.Period / DriftPlaces, met = pass;
            double most = 0.0, mostSpeed = 0.0, limit = 0.0, speedLimit = 0.0;
            bool inPlaceWhereMet = false;
            for (int i = 0; i < DriftPlaces; i++)
            {
                then.GetStateAtUT(meeting.UT + i * step, out Vector3d p, out Vector3d v);
                Vector3d q = p, w = v;
                for (int k = 0; k <= DriftSteps; k++)
                {
                    orbit.GetStateAtUT(pass, out q, out w);
                    if (k < DriftSteps)
                        pass += Vector3d.Dot(p - q, w) / w.sqrMagnitude;
                }
                pass += step * v.magnitude / w.magnitude;
                ReachOfAPush(then, mu, p.magnitude, out double meters1, out double speed1);
                limit = Math.Max(limit, meters1);
                speedLimit = Math.Max(speedLimit, speed1);
                most = Math.Max(most, (p - q).magnitude);
                mostSpeed = Math.Max(mostSpeed, (v - w).magnitude);
                if (i == 0)
                    inPlaceWhereMet = most <= meters1 && mostSpeed <= speed1;
            }
            if (!(most <= limit) || !(mostSpeed <= speedLimit))
            {
                bool follows = meeting.Reach?.Follows(meeting, live, orbit, met, out _) == true;
                // The recorded flight pushed it too, before it left it where it is still in place.
                var left = default(StationOrbitMatchResult);
                bool asLeft = IsAsLeft(meeting, live, orbit, ref left);
                if (!inPlaceWhereMet && !follows && !asLeft)
                    return; // it is somewhere else: nothing to allow for
                // Where it was met it may still be in place. At another place of the lap it is farther off than its ship can follow:
                // no launch meets it there.
                if (follows)
                    limit = Math.Max(limit, meeting.Reach.FarthestShare(meeting, live, orbit, met) * (orbit.GetPositionAtUT(met) - meeting.Inertial).magnitude);
                if (asLeft)
                    limit *= 2.0;
                most = Math.Min(most, limit);
            }
            meters = most;
            metersPerSecond = mostSpeed;
        }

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
        /// more than a push may change it (<see cref="ReachOfAPush"/>; skipped when the meeting point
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
            StationOrbitMatchResult result = ClassifyCore(meeting, recordedGuid, live);
            if (result.Class == StationOrbitClass.Match || result.Class == StationOrbitClass.Gone)
                return result;
            // A station at another body says nothing of the one it belongs to.
            bool sameBody = string.Equals(live.Elements.bodyName, meeting.BodyName, StringComparison.Ordinal);
            result.ExpectedOrbit = meeting.BodyGravParameter > 0.0
                ? RecordedOrbit(meeting, meeting.BodyGravParameter, meeting.BodyRadius)
                : sameBody ? RecordedOrbit(meeting, live.BodyGravParameter, live.BodyRadius) : default(StationOrbitShape);
            result.OrbitNow = StationOrbitShape.Live(live);
            return result;
        }

        /// <summary>The orbit to put the station back on: the one the recordings leave it on when that is known, else
        /// the one at the meeting. Not known without a recorded velocity, or when it is no closed orbit clear of the
        /// surface. Pure.</summary>
        internal static StationOrbitShape RecordedOrbit(in StationMeetingPoint meeting, double gravParameter, double bodyRadius)
        {
            var shape = default(StationOrbitShape);
            if (!(gravParameter > 0.0) || !meeting.HasLeft && !meeting.HasVelocity)
                return shape;
            Vector3d place = meeting.HasLeft ? meeting.LeftInertial : meeting.Inertial;
            Vector3d velocity = meeting.HasLeft ? meeting.LeftVelocity
                : meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity;
            if (!TwoBodyOrbit.TryCreate(place, velocity, gravParameter, meeting.HasLeft ? meeting.LeftUT : meeting.UT, out TwoBodyOrbit orbit)
                || !(orbit.Eccentricity < 1.0) || !(orbit.PeriapsisRadius > bodyRadius) || !IsFinite(orbit.ApoapsisRadius))
                return shape;
            const double toDegrees = 180.0 / Math.PI;
            shape.Known = true;
            shape.BodyName = meeting.BodyName;
            shape.ApoapsisMeters = orbit.ApoapsisRadius - bodyRadius;
            shape.PeriapsisMeters = orbit.PeriapsisRadius - bodyRadius;
            shape.InclinationDegrees = orbit.Inclination * toDegrees;
            shape.NodeDegrees = orbit.LongitudeOfAscendingNode * toDegrees;
            shape.PeriapsisDegrees = orbit.ArgumentOfPeriapsis * toDegrees;
            NoteAnglesThatCount(orbit, gravParameter, orbit.PeriapsisRadius, ref shape);
            NoteAnglesThatCount(orbit, gravParameter, orbit.ApoapsisRadius, ref shape);
            return shape;
        }

        // The plane turned half round moves the place at that height by 2 r sin(i) and the velocity there by 2 v sin(i); the long
        // axis turned half round moves them by rApo - rPeri and 2 e mu / h. Square to each other, so both angles left out of the
        // text stay inside the limits together when each alone is inside them by the square root of 2.
        private static void NoteAnglesThatCount(in TwoBodyOrbit orbit, double mu, double radius, ref StationOrbitShape shape)
        {
            ReachOfAPush(orbit, mu, radius, out double meters, out double speed);
            double share = Math.Sqrt(0.5), tilt = Math.Abs(Math.Sin(orbit.Inclination)), a = orbit.SemiMajorAxis, e = orbit.Eccentricity;
            shape.NodeCounts |= 2.0 * radius * tilt > meters * share
                || 2.0 * Math.Sqrt(mu * (2.0 / radius - 1.0 / a)) * tilt > speed * share;
            shape.PeriapsisCounts |= orbit.ApoapsisRadius - orbit.PeriapsisRadius > meters * share
                || 2.0 * e * Math.Sqrt(mu / (a * (1.0 - e * e))) > speed * share;
        }

        private static StationOrbitMatchResult ClassifyCore(
            in StationMeetingPoint meeting, string recordedGuid, in StationLiveOrbit live)
        {
            var result = new StationOrbitMatchResult
            {
                PeriodSeconds = double.NaN,
                PassUT = double.NaN,
                MissDistanceMeters = double.NaN,
                MoveLimitMeters = double.NaN,
                SpeedDeltaMetersPerSecond = double.NaN,
                SpeedLimitMetersPerSecond = double.NaN,
                BiasSeconds = double.NaN,
                LeftMissMeters = double.NaN,
                LeftSpeedDeltaMetersPerSecond = double.NaN,
                FollowsForMetersPerSecond = double.NaN,
                FarthestMeters = double.NaN,
            };

            if (!live.Found)
                return Fail(result, StationOrbitClass.Gone,
                    "no live vessel is the station (its guid, a guid linked to it, its pid, or its root part on another ship)");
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
            ReachOfAPush(
                OrbitThen(meeting.Inertial, meeting.HasSettledVelocity ? meeting.SettledVelocity : meeting.InertialVelocity,
                    meeting.HasVelocity, meeting.UT, live.BodyGravParameter, orbit),
                live.BodyGravParameter, nearestRadius, out double moveLimit, out double speedLimit);
            result.MoveLimitMeters = moveLimit;
            result.SpeedLimitMetersPerSecond = speedLimit;
            if (meeting.HasVelocity)
            {
                // The live velocity where the live orbit passes nearest the meeting point (the
                // pass instant is that eccentric anomaly), same stored frame as the recorded one.
                orbit.GetStateAtUT(result.PassUT, out _, out Vector3d liveVelocity);
                result.SpeedDeltaMetersPerSecond = (liveVelocity - meeting.InertialVelocity).magnitude;
                // A first section of a few hundredths of a second misreads the speed: where it says
                // the station changed speed, the coast after it decides.
                if (meeting.HasSettledVelocity
                    && !(result.SpeedDeltaMetersPerSecond <= speedLimit))
                    result.SpeedDeltaMetersPerSecond = (liveVelocity - meeting.SettledVelocity).magnitude;
            }

            if ((!(missDistance <= result.MoveLimitMeters)
                    || (meeting.HasVelocity && !(result.SpeedDeltaMetersPerSecond <= speedLimit)))
                && IsAsLeft(meeting, live, orbit, ref result))
            {
                result.AsLeft = true;
                result.Class = StationOrbitClass.Match;
                return result;
            }

            if (meeting.Reach != null && (!(missDistance <= result.MoveLimitMeters)
                    || (meeting.HasVelocity && !(result.SpeedDeltaMetersPerSecond <= speedLimit)))
                && meeting.Reach.Follows(meeting, live, orbit, result.PassUT, out result.FollowsForMetersPerSecond))
            {
                result.Class = StationOrbitClass.Match;
                return result;
            }

            if (meeting.Reach != null && !(missDistance <= result.MoveLimitMeters))
                result.FarthestMeters = Math.Max(
                    result.MoveLimitMeters, meeting.Reach.FarthestShare(meeting, live, orbit, result.PassUT) * missDistance);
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

        // Whether the live orbit is the one on which the recordings leave the station.
        private static bool IsAsLeft(
            in StationMeetingPoint meeting, in StationLiveOrbit live, in TwoBodyOrbit orbit, ref StationOrbitMatchResult result)
        {
            if (!meeting.HasLeft || !TryNearestPoint(orbit, meeting.LeftInertial, out double at, out double miss, out double radius))
                return false;
            orbit.GetStateAtUT(PassUTNearest(orbit, at, meeting.LeftUT), out _, out Vector3d velocity);
            result.LeftMissMeters = miss;
            result.LeftSpeedDeltaMetersPerSecond = (velocity - meeting.LeftVelocity).magnitude;
            ReachOfAPush(
                OrbitThen(meeting.LeftInertial, meeting.LeftVelocity, true, meeting.LeftUT, live.BodyGravParameter, orbit),
                live.BodyGravParameter, radius, out double most, out double mostSpeed);
            return miss <= most && result.LeftSpeedDeltaMetersPerSecond <= mostSpeed;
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
