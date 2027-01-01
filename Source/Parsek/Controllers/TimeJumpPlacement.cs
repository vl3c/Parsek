using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Why a Real Spawn Control time jump that moves the player's group (design
    /// docs/dev/design-realspawn-time-jump-move.md, Section 4.3) is refused. Declaration
    /// order is the gate order of <see cref="TimeJumpPlacement.EvaluateGates"/>.
    /// </summary>
    internal enum MoveRefusal
    {
        None = 0,
        /// <summary>The player's vessel, a group member, or the reference at T0 or T1 is
        /// inside an atmosphere.</summary>
        Atmosphere,
        /// <summary>The reference's body differs between T0 and T1, or from the player's.</summary>
        BodyChange,
        /// <summary>The reference is landed or splashed when it becomes real.</summary>
        Lands,
        /// <summary>The reference moves to another orbit round the same body first
        /// (<see cref="ShipDepartureFinder"/>).</summary>
        OtherOrbit,
        /// <summary>The reference's local frame cannot be built (no orbit to follow).</summary>
        Degenerate,
        /// <summary>A group member's placed spot overlaps a vessel outside the group.</summary>
        DestinationTaken,
        /// <summary>The player stands on the ground, where a jump moves nobody, and the ship becomes
        /// real somewhere else.</summary>
        ElsewhereThen,
    }

    /// <summary>
    /// The reference ghost's local frame at one instant: radial, along-track, orbit
    /// normal, and the frame's rotation rate. Every vector is in the stock Zup
    /// body-relative frame (<c>Orbit.getRelativePositionAtUT</c>), never swizzled.
    /// </summary>
    internal struct LocalFrame
    {
        public Vector3d ur;
        public Vector3d ut;
        public Vector3d un;
        public Vector3d omega;
    }

    /// <summary>
    /// A vessel's state relative to the reference, as components along
    /// (radial, along-track, normal). <see cref="Offset"/> is metres;
    /// <see cref="Velocity"/> is the rotating-frame relative velocity in m/s. Frame-free:
    /// these are the only kinematic quantities that cross the clock-set frame boundary.
    /// </summary>
    internal struct RelativeState
    {
        public Vector3d Offset;
        public Vector3d Velocity;
    }

    /// <summary>The first gate that failed, with a short detail for the log.</summary>
    internal struct MoveGateVerdict
    {
        public MoveRefusal Refusal;
        public string Detail;

        public bool Passed => Refusal == MoveRefusal.None;

        public static MoveGateVerdict Pass => new MoveGateVerdict { Refusal = MoveRefusal.None, Detail = string.Empty };
    }

    /// <summary>Everything <see cref="TimeJumpPlacement.EvaluateGates"/> decides on.</summary>
    internal struct MoveGateInputs
    {
        public bool ActiveInsideAtmosphere;
        public bool MemberInsideAtmosphere;
        public string MemberInsideAtmosphereName;
        public bool ReferenceInsideAtmosphereT0;
        public bool ReferenceInsideAtmosphereT1;
        public string ActiveBody;
        public string ReferenceBodyT0;
        public string ReferenceBodyT1;
        /// <summary>From the reference's orbit at T0 to its orbit at T1, and the most it may be.</summary>
        public double BurnDeltaV;
        public double BurnLimit;
        public bool FrameDegenerate;
        public bool DestinationTaken;
        public string DestinationBlocker;
        public double DestinationGap;
    }

    /// <summary>A body at its placed (or predicted) spot, for the destination gate.</summary>
    internal struct PlacedBody
    {
        public Vector3d Position;
        public double Radius;
        public string Name;
    }

    /// <summary>
    /// A group member at its placed spot for the spawn-room slide (design 4.4): its offset
    /// from the reference's spawn spot in the reference's local frame (radial, along-track,
    /// normal; metres) and the half-size of a cube that encloses it under any rotation.
    /// </summary>
    internal struct SpawnRoomMember
    {
        public Vector3d Offset;
        public double HalfExtent;
        public string Name;
    }

    /// <summary>Outcome of <see cref="TimeJumpPlacement.ComputeSpawnRoomSlide"/>.</summary>
    internal struct SlideResult
    {
        /// <summary>False when no shift up to the cap clears every overlap.</summary>
        public bool Cleared;
        /// <summary>Signed along-track metres to add to every member's offset (0 when no
        /// overlap). Negative is behind the reference.</summary>
        public double ShiftMeters;
        public int StepsTried;
    }

    /// <summary>
    /// Pure core of the time jump that keeps the player's group beside the chosen ghost
    /// (design Section 4.1): the reference ghost's local frame, the relative-state map from
    /// T0 to T1, the group predicate, the reference's burn estimate, the gates and the spawn
    /// room slide. Positions and velocities are Zup body-relative and are never swizzled
    /// here; attitude crosses the frame boundary only as an orbital-frame-relative rotation
    /// built from WORLD vectors (<see cref="EncodeAttitude"/> / <see cref="DecodeAttitude"/>).
    /// </summary>
    internal static class TimeJumpPlacement
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Group distance gate: the Real Spawn Control spawn radius (ruling Q2).</summary>
        internal const double GroupRadiusMeters = ParsekFlight.NearbySpawnRadius;

        /// <summary>Group relative-speed gate, from orbit states (ruling Q2).</summary>
        internal const double GroupMaxRelativeSpeed = ParsekFlight.MaxRelativeSpeed;

        internal const double SlideStepMeters = 1.0;
        internal const double SlideCapMeters = 250.0;
        internal const double SlideMarginMeters = 5.0;

        /// <summary>A frame is degenerate when the velocity is nearly radial (sine of the
        /// r-v angle below this) or nearly zero.</summary>
        internal const double DegenerateSine = 1e-6;
        internal const double DegenerateSpeed = 1e-3;

        /// <summary>
        /// Only an orbital player vessel moves (design rule 5): a landed, splashed or
        /// prelaunch vessel keeps today's jump, which the body carries.
        /// </summary>
        internal static bool IsOrbitalPlayerVessel(Vessel.Situations situation)
        {
            return situation != Vessel.Situations.LANDED
                && situation != Vessel.Situations.SPLASHED
                && situation != Vessel.Situations.PRELAUNCH;
        }

        /// <summary>
        /// Builds the local frame at state (r, v): ur = r/|r|, un = (r x v)/|r x v|,
        /// ut = un x ur, omega = (r x v)/|r|^2. False for a degenerate state (nearly
        /// radial or nearly zero velocity, or non-finite input).
        /// </summary>
        internal static bool TryBuildFrame(Vector3d r, Vector3d v, out LocalFrame frame)
        {
            frame = default(LocalFrame);
            double rMag = r.magnitude;
            double vMag = v.magnitude;
            if (!IsFinite(rMag) || !IsFinite(vMag) || rMag < 1e-3 || vMag < DegenerateSpeed)
                return false;
            Vector3d h = Vector3d.Cross(r, v);
            double hMag = h.magnitude;
            if (!IsFinite(hMag) || hMag < DegenerateSine * rMag * vMag)
                return false;
            frame.ur = r / rMag;
            frame.un = h / hMag;
            frame.ut = Vector3d.Cross(frame.un, frame.ur);
            frame.omega = h / (rMag * rMag);
            return true;
        }

        /// <summary>
        /// Capture at T0: d = E0^T (r - rRef0), e = E0^T ((v - vRef0) - omega0 x (r - rRef0)).
        /// </summary>
        internal static RelativeState Capture(
            LocalFrame f0, Vector3d rRef0, Vector3d vRef0, Vector3d r, Vector3d v)
        {
            Vector3d dr = r - rRef0;
            Vector3d dvRot = (v - vRef0) - Vector3d.Cross(f0.omega, dr);
            return new RelativeState
            {
                Offset = new Vector3d(
                    Vector3d.Dot(dr, f0.ur), Vector3d.Dot(dr, f0.ut), Vector3d.Dot(dr, f0.un)),
                Velocity = new Vector3d(
                    Vector3d.Dot(dvRot, f0.ur), Vector3d.Dot(dvRot, f0.ut), Vector3d.Dot(dvRot, f0.un)),
            };
        }

        /// <summary>
        /// Place at T1: r = rRef1 + E1 d, v = vRef1 + E1 e + omega1 x (E1 d).
        /// </summary>
        internal static void Place(
            LocalFrame f1, Vector3d rRef1, Vector3d vRef1, RelativeState s,
            out Vector3d r, out Vector3d v)
        {
            Vector3d dr = f1.ur * s.Offset.x + f1.ut * s.Offset.y + f1.un * s.Offset.z;
            Vector3d dv = f1.ur * s.Velocity.x + f1.ut * s.Velocity.y + f1.un * s.Velocity.z;
            r = rRef1 + dr;
            v = vRef1 + dv + Vector3d.Cross(f1.omega, dr);
        }

        /// <summary>
        /// A loaded vessel moves with the player when it is close and on nearly the same
        /// orbit (ruling Q2): within <see cref="GroupRadiusMeters"/> and
        /// <see cref="GroupMaxRelativeSpeed"/> of the player's vessel, measured from orbit
        /// states, around the same body. Surface vessels and ghost map vessels never join.
        /// </summary>
        internal static bool IsGroupMember(
            double distance, double relativeSpeed, bool surfaceSituation,
            bool ghostMapVessel, bool sameBody)
        {
            if (ghostMapVessel || surfaceSituation || !sameBody)
                return false;
            return distance <= GroupRadiusMeters && relativeSpeed <= GroupMaxRelativeSpeed;
        }

        /// <summary>
        /// The least burn (m/s) that turns the orbit through one state into the orbit through the other:
        /// what a ship was pushed, or moved itself, in between. Read on the ORBITS, not on the state
        /// difference (along-track drift would grow a 0.8 m/s trim into about 12 m/s over 20 minutes).
        /// The smaller of two readings, since each reads too much where the other is right:
        /// <see cref="LeastSinglePush"/>, exact for one push on any orbit, and the small-change Gauss
        /// estimate <c>max(v |da| / (2a), v |de| / 2) + v * dplane</c>, right for several pushes on a
        /// nearly round one. Both states must be in the same frame (resolved at the same body
        /// rotation). Non-finite input returns +infinity.
        /// </summary>
        /// <param name="enough">For a caller that only asks whether it is at most this: the search, 90
        /// microseconds long, ends at the first reading that is.</param>
        internal static double EstimateBurnDeltaV(
            Vector3d r0, Vector3d v0, Vector3d r1, Vector3d v1, double gravParameter, double enough = 0.0)
        {
            if (!(gravParameter > 0.0))
                return double.PositiveInfinity;
            if (!TryElements(r0, v0, gravParameter, out double a0, out Vector3d e0, out Vector3d h0)
                || !TryElements(r1, v1, gravParameter, out double a1, out Vector3d e1, out Vector3d h1))
                return double.PositiveInfinity;

            double aRef = Math.Abs(a0);
            double speed = Math.Sqrt(gravParameter / aRef);
            double sizeTerm = speed * Math.Abs(Math.Abs(a1) - aRef) / (2.0 * aRef);
            double shapeTerm = speed * (e1 - e0).magnitude / 2.0;
            double plane = Math.Atan2(Vector3d.Cross(h0, h1).magnitude, Vector3d.Dot(h0, h1));
            double result = Math.Max(sizeTerm, shapeTerm) + speed * Math.Abs(plane);
            if (!(result <= enough))
                result = Math.Min(result, LeastSinglePush(r0, e0, h0, e1, h1, gravParameter, enough));
            return IsFinite(result) ? result : double.PositiveInfinity;
        }

        private const int SinglePushPlaces = 360;

        /// <summary>
        /// Over the places of the first orbit, the least of the speed difference against the second orbit
        /// there plus the gap between them times the angular rate there. A push made at one place leaves no
        /// gap at that place and its own size as the speed difference, so one push never reads more than it
        /// is (1% for the step of the search).
        /// </summary>
        private static double LeastSinglePush(
            Vector3d r0, Vector3d e0, Vector3d h0, Vector3d e1, Vector3d h1, double mu, double enough)
        {
            Vector3d x = r0.normalized;
            Vector3d y = Vector3d.Cross(h0.normalized, x);
            double best = double.PositiveInfinity;
            for (int i = 0; i < SinglePushPlaces && !(best <= enough); i++)
            {
                double turn = 2.0 * Math.PI * i / SinglePushPlaces;
                if (!TryStateTowards(x * Math.Cos(turn) + y * Math.Sin(turn), e0, h0, mu, out Vector3d ra, out Vector3d va)
                    || !TryStateTowards(ra, e1, h1, mu, out Vector3d rb, out Vector3d vb))
                    continue;
                double radius = ra.magnitude;
                double rate = Math.Sqrt(mu / radius) / radius;
                double push = (vb - va).magnitude + (rb - ra).magnitude * rate;
                if (push < best)
                    best = push;
            }
            return best;
        }

        // The state of the orbit with this eccentricity vector and angular momentum where it passes the
        // direction (turned into its plane); false where an open orbit has no such place.
        private static bool TryStateTowards(
            Vector3d direction, Vector3d e, Vector3d h, double mu, out Vector3d r, out Vector3d v)
        {
            r = v = Vector3d.zero;
            double h2 = h.sqrMagnitude;
            Vector3d inPlane = direction - h * (Vector3d.Dot(direction, h) / h2);
            double length = inPlane.magnitude;
            if (!(length > 0.0))
                return false;
            Vector3d u = inPlane / length;
            double q = 1.0 + Vector3d.Dot(e, u);
            if (!(q > 1e-6))
                return false;
            r = u * (h2 / mu / q);
            v = Vector3d.Cross(h, e + u) * (mu / h2);
            return true;
        }

        private static bool TryElements(
            Vector3d r, Vector3d v, double mu, out double a, out Vector3d e, out Vector3d h)
        {
            a = double.NaN;
            e = Vector3d.zero;
            h = Vector3d.zero;
            double rMag = r.magnitude;
            double v2 = v.sqrMagnitude;
            if (!IsFinite(rMag) || !IsFinite(v2) || rMag <= 0.0)
                return false;
            double energyTerm = 2.0 / rMag - v2 / mu;
            if (Math.Abs(energyTerm) < 1e-18)
                return false;
            a = 1.0 / energyTerm;
            e = (r * (v2 - mu / rMag) - v * Vector3d.Dot(r, v)) / mu;
            h = Vector3d.Cross(r, v);
            return IsFinite(a) && h.magnitude > 0.0;
        }

        /// <summary>True when a vessel at <paramref name="altitude"/> is inside its body's
        /// atmosphere. A non-finite altitude counts as inside (refuses).</summary>
        internal static bool IsInsideAtmosphere(bool bodyHasAtmosphere, double altitude, double atmosphereDepth)
        {
            if (!IsFinite(altitude))
                return true;
            return bodyHasAtmosphere && altitude < atmosphereDepth;
        }

        /// <summary>
        /// The gates of design Section 4.3, in order: Atmosphere, BodyChange, OtherOrbit,
        /// Degenerate, DestinationTaken. Returns the first failure with a short detail.
        /// Called only for an orbital player vessel.
        /// </summary>
        internal static MoveGateVerdict EvaluateGates(MoveGateInputs i)
        {
            if (i.ActiveInsideAtmosphere)
                return Refuse(MoveRefusal.Atmosphere, "who=active");
            if (i.MemberInsideAtmosphere)
                return Refuse(MoveRefusal.Atmosphere, "who=member name=" + (i.MemberInsideAtmosphereName ?? "?"));
            if (i.ReferenceInsideAtmosphereT0)
                return Refuse(MoveRefusal.Atmosphere, "who=reference-t0");
            if (i.ReferenceInsideAtmosphereT1)
                return Refuse(MoveRefusal.Atmosphere, "who=reference-t1");

            if (!string.Equals(i.ReferenceBodyT0, i.ReferenceBodyT1, StringComparison.Ordinal)
                || !string.Equals(i.ReferenceBodyT0, i.ActiveBody, StringComparison.Ordinal))
                return Refuse(MoveRefusal.BodyChange,
                    "active=" + (i.ActiveBody ?? "?") + " refT0=" + (i.ReferenceBodyT0 ?? "?")
                    + " refT1=" + (i.ReferenceBodyT1 ?? "?"));

            if (!(i.BurnDeltaV <= i.BurnLimit))
                return Refuse(MoveRefusal.OtherOrbit,
                    "dv=" + i.BurnDeltaV.ToString("F2", IC) + " max=" + i.BurnLimit.ToString("F2", IC));

            if (i.FrameDegenerate)
                return Refuse(MoveRefusal.Degenerate, "frame=degenerate");

            if (i.DestinationTaken)
                return Refuse(MoveRefusal.DestinationTaken,
                    "blocker=" + (i.DestinationBlocker ?? "?") + " gap="
                    + i.DestinationGap.ToString("F1", IC));

            return MoveGateVerdict.Pass;
        }

        private static MoveGateVerdict Refuse(MoveRefusal refusal, string detail)
        {
            return new MoveGateVerdict { Refusal = refusal, Detail = detail ?? string.Empty };
        }

        /// <summary>
        /// Destination gate: the first placed group body that overlaps a body outside the
        /// group, as bounding spheres plus <paramref name="padding"/>. False when clear.
        /// <paramref name="gap"/> is the most negative clearance found (metres).
        /// </summary>
        internal static bool TryFindDestinationConflict(
            IList<PlacedBody> placed, IList<PlacedBody> others, double padding,
            out string blocker, out double gap)
        {
            blocker = null;
            gap = double.PositiveInfinity;
            if (placed == null || others == null)
                return false;
            bool conflict = false;
            for (int p = 0; p < placed.Count; p++)
            {
                for (int o = 0; o < others.Count; o++)
                {
                    double clearance = (placed[p].Position - others[o].Position).magnitude
                        - placed[p].Radius - others[o].Radius - padding;
                    if (clearance < 0.0 && clearance < gap)
                    {
                        gap = clearance;
                        blocker = others[o].Name;
                        conflict = true;
                    }
                }
            }
            if (!conflict)
                gap = double.PositiveInfinity;
            return conflict;
        }

        /// <summary>
        /// Spawn room (design 4.4, used by Step 2): the smallest along-track shift that
        /// clears every overlap <paramref name="overlapsAtShift"/> reports, in 1 m steps up to
        /// <see cref="SlideCapMeters"/>, then <see cref="SlideMarginMeters"/> more. The shift
        /// runs away from the reference along the group's along-track offset, or behind the
        /// reference when that offset is zero. No overlap at zero shift returns 0.
        /// </summary>
        internal static SlideResult ComputeSpawnRoomSlide(
            double alongTrackOffset, Func<double, bool> overlapsAtShift)
        {
            if (overlapsAtShift == null)
                return new SlideResult { Cleared = true, ShiftMeters = 0.0, StepsTried = 0 };
            double direction = alongTrackOffset > 1e-9 ? 1.0 : -1.0;
            int maxSteps = (int)Math.Round(SlideCapMeters / SlideStepMeters);
            for (int k = 0; k <= maxSteps; k++)
            {
                double shift = direction * k * SlideStepMeters;
                if (overlapsAtShift(shift))
                    continue;
                if (k == 0)
                    return new SlideResult { Cleared = true, ShiftMeters = 0.0, StepsTried = 1 };
                double withMargin = direction * (k * SlideStepMeters + SlideMarginMeters);
                // The margin must not land in a second overlap; fall back to the bare clear.
                double chosen = overlapsAtShift(withMargin) ? shift : withMargin;
                return new SlideResult { Cleared = true, ShiftMeters = chosen, StepsTried = k + 1 };
            }
            return new SlideResult { Cleared = false, ShiftMeters = 0.0, StepsTried = maxSteps + 1 };
        }

        /// <summary>
        /// Half-size of the cube that encloses <paramref name="bounds"/> (vessel-local, as
        /// <see cref="SpawnCollisionDetector.ComputeVesselBounds"/> builds it) under ANY
        /// rotation about the vessel's origin: |center| + |extents|. The spawn-room test runs
        /// in the reference's local frame, where neither box's orientation is known, so both
        /// sides are made rotation-safe (conservative: a real overlap is never missed).
        /// </summary>
        internal static double EnclosingHalfExtent(Bounds bounds)
        {
            Vector3 c = bounds.center;
            Vector3 e = bounds.extents;
            double r = Math.Sqrt((double)c.x * c.x + (double)c.y * c.y + (double)c.z * c.z)
                + Math.Sqrt((double)e.x * e.x + (double)e.y * e.y + (double)e.z * e.z);
            return IsFinite(r) && r > 0.0 ? r : 0.0;
        }

        /// <summary>
        /// Spawn-room predicate (design 4.4): whether any group member, slid
        /// <paramref name="alongTrackShift"/> metres along track, overlaps the reference's
        /// spawn box at the local origin. The test is the spawn collision guard's own
        /// <see cref="SpawnCollisionDetector.BoundsOverlap"/> with the guard's padding, on
        /// rotation-safe cubes. <paramref name="first"/> names the first overlapping member.
        /// </summary>
        internal static bool OverlapsSpawnAtShift(
            double spawnHalfExtent, IList<SpawnRoomMember> members, double alongTrackShift,
            float padding, out string first)
        {
            first = null;
            if (members == null)
                return false;
            var spawnCube = new Bounds(Vector3.zero, Vector3.one * (float)(2.0 * Math.Max(0.0, spawnHalfExtent)));
            for (int i = 0; i < members.Count; i++)
            {
                SpawnRoomMember m = members[i];
                var memberCube = new Bounds(Vector3.zero, Vector3.one * (float)(2.0 * Math.Max(0.0, m.HalfExtent)));
                Vector3d at = m.Offset + new Vector3d(0.0, alongTrackShift, 0.0);
                if (SpawnCollisionDetector.BoundsOverlap(spawnCube, Vector3d.zero, memberCube, at, padding))
                {
                    first = m.Name;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Spawn room for a Ready move (design 4.4): the smallest along-track slide of the
        /// whole group, away from the reference along <paramref name="alongTrackOffset"/>
        /// (the player's own along-track offset; behind the reference when it is zero), that
        /// clears every member from the spawn box, plus the margin. Not cleared within
        /// <see cref="SlideCapMeters"/> means the spot is taken.
        /// </summary>
        internal static SlideResult ComputeReadySpawnRoomSlide(
            double spawnHalfExtent, IList<SpawnRoomMember> members, double alongTrackOffset,
            float padding)
        {
            return ComputeSpawnRoomSlide(alongTrackOffset,
                shift => OverlapsSpawnAtShift(spawnHalfExtent, members, shift, padding, out _));
        }

        /// <summary>The same relative state slid <paramref name="alongTrackShift"/> metres
        /// along track; the local-frame velocity is unchanged (design 4.4).</summary>
        internal static RelativeState ShiftAlongTrack(RelativeState s, double alongTrackShift)
        {
            return new RelativeState
            {
                Offset = new Vector3d(s.Offset.x, s.Offset.y + alongTrackShift, s.Offset.z),
                Velocity = s.Velocity,
            };
        }

        /// <summary>
        /// Degrees to add to the node longitude of an orbit seeded from body-fixed recorded
        /// samples (the Ready T0 pair, <c>OrbitReseed.TryFromRecordedTailPair</c>),
        /// built at <paramref name="builtAtUT"/>, so it reads as if built at
        /// <paramref name="rotationUT"/>. The pair converts recorded lat/lon with the body's
        /// LIVE rotation, so the seed turns with the body about its spin axis (the reference
        /// plane normal), which moves the node line and nothing else: a, e and inclination are
        /// unchanged (plan Step 2 item 1). Zero for any other seed (stored elements carry no
        /// rotation) and for a body that does not rotate.
        /// </summary>
        internal static double TailSeedLanCorrectionDegrees(
            bool seedFromBodyFixedSamples, bool bodyRotates, double rotationPeriod,
            double builtAtUT, double rotationUT)
        {
            if (!seedFromBodyFixedSamples || !bodyRotates)
                return 0.0;
            if (!IsFinite(rotationPeriod) || Math.Abs(rotationPeriod) < 1e-9
                || !IsFinite(builtAtUT) || !IsFinite(rotationUT))
                return 0.0;
            return 360.0 * (rotationUT - builtAtUT) / rotationPeriod;
        }

        /// <summary>An angle in degrees folded into [0, 360).</summary>
        internal static double NormalizeDegrees(double degrees)
        {
            if (!IsFinite(degrees))
                return degrees;
            double d = degrees % 360.0;
            if (d < 0.0)
                d += 360.0;
            return d;
        }

        /// <summary>
        /// The recorded pair that brackets <paramref name="ut"/> for a Ready reference whose
        /// recording has no orbit segment there (plan Step 2 item 1, T0): two consecutive
        /// samples of the ballistic coast section covering <paramref name="ut"/>, from its
        /// body-fixed list (Absolute frames, or a Relative section's body-fixed shadow; never
        /// the anchor-local Relative offsets), on one body. Their velocities are never read
        /// here; the pair resolver fits the motion from the positions.
        /// </summary>
        internal static bool TryFindBracketingCoastPair(
            List<TrackSection> sections, double ut,
            out TrajectoryPoint previous, out TrajectoryPoint next, out string reason)
        {
            previous = default(TrajectoryPoint);
            next = default(TrajectoryPoint);
            int idx = TrajectoryMath.FindTrackSectionForUT(sections, ut);
            if (idx < 0)
            {
                reason = "no-section-at-t0";
                return false;
            }
            TrackSection section = sections[idx];
            if (section.environment != SegmentEnvironment.ExoBallistic)
            {
                reason = "not-coasting-at-t0";
                return false;
            }
            List<TrajectoryPoint> frames = OrbitSeedResolver.SelectAbsoluteFramesList(section, out _);
            if (frames == null || frames.Count < 2)
            {
                reason = "no-body-fixed-pair-at-t0";
                return false;
            }
            for (int i = 0; i + 1 < frames.Count; i++)
            {
                TrajectoryPoint a = frames[i];
                TrajectoryPoint b = frames[i + 1];
                if (!(a.ut <= ut && ut <= b.ut) || !(b.ut > a.ut))
                    continue;
                if (string.IsNullOrEmpty(a.bodyName)
                    || !string.Equals(a.bodyName, b.bodyName, StringComparison.Ordinal))
                {
                    reason = "pair-body-mismatch";
                    return false;
                }
                previous = a;
                next = b;
                reason = null;
                return true;
            }
            reason = "no-bracketing-pair-at-t0";
            return false;
        }

        /// <summary>The longest step between two recorded places read as one short path when the ship did not coast
        /// between them: a recorder samples a ship under thrust at least that often.</summary>
        internal const double ManeuverPairMaxSeconds = 3.0;

        /// <summary>
        /// The recorded places on either side of <paramref name="ut"/>, at most <see cref="ManeuverPairMaxSeconds"/>
        /// apart, for a moment at which the ship is in flight but on no recorded coast: it uses its engines or RCS,
        /// or one section has just ended and the next has no place yet. Places on the ground and in the air do not
        /// count. Over so short a step the path through the two is where the ship is, and its speed is right to half
        /// of what the ship changes it by in that step. Pure.
        /// </summary>
        internal static bool TryFindManeuverPair(
            List<TrackSection> sections, double ut,
            out TrajectoryPoint previous, out TrajectoryPoint next, out string reason)
        {
            previous = default(TrajectoryPoint);
            next = default(TrajectoryPoint);
            bool before = false, after = false;
            for (int s = 0; sections != null && s < sections.Count; s++)
            {
                SegmentEnvironment env = sections[s].environment;
                if (env != SegmentEnvironment.ExoBallistic && env != SegmentEnvironment.ExoPropulsive
                    && env != SegmentEnvironment.Approach)
                    continue;
                List<TrajectoryPoint> frames = OrbitSeedResolver.SelectAbsoluteFramesList(sections[s], out _);
                for (int i = 0; frames != null && i < frames.Count; i++)
                {
                    TrajectoryPoint p = frames[i];
                    if (p.ut <= ut && (!before || p.ut > previous.ut))
                    {
                        previous = p;
                        before = true;
                    }
                    else if (p.ut > ut && (!after || p.ut < next.ut))
                    {
                        next = p;
                        after = true;
                    }
                }
            }
            reason = !before || !after ? "no-place-recorded"
                : next.ut - previous.ut > ManeuverPairMaxSeconds ? "places-too-far-apart"
                : string.IsNullOrEmpty(previous.bodyName)
                    || !string.Equals(previous.bodyName, next.bodyName, StringComparison.Ordinal) ? "pair-body-mismatch"
                : null;
            return reason == null;
        }

        /// <summary>The spawn-room line, logged once at the click (design 4.4).</summary>
        internal static string FormatSpawnRoomLine(
            string recordingId, SlideResult slide, int members, double spawnHalfExtent,
            float padding, string firstOverlap)
        {
            return "Placement spawn room: ref=" + (recordingId ?? "(null)")
                + " slide=" + slide.ShiftMeters.ToString("F1", IC) + "m"
                + " cleared=" + (slide.Cleared ? "true" : "false")
                + " steps=" + slide.StepsTried.ToString(IC)
                + " members=" + members.ToString(IC)
                + " spawnHalfExtent=" + FormatMeters(spawnHalfExtent) + "m"
                + " padding=" + padding.ToString("F1", IC) + "m"
                + " firstOverlap=" + (firstOverlap ?? "none");
        }

        /// <summary>
        /// The Ready reference resolved in frame F+1 from the spawner's own resolver, against
        /// the click-time estimate the burn gate and the slide used.
        /// </summary>
        internal static string FormatReadyReferenceLine(
            string recordingId, string seedSource, string bodyName, double placeUT,
            double sma, double ecc, double gapToClickEstimate)
        {
            return "Placement reference: ref=" + (recordingId ?? "(null)")
                + " kind=Ready source=" + (seedSource ?? "?")
                + " body=" + (bodyName ?? "?")
                + " placeUT=" + placeUT.ToString("F2", IC)
                + " sma=" + sma.ToString("F1", IC)
                + " ecc=" + ecc.ToString("F5", IC)
                + " gapToClickEstimate=" + FormatMeters(gapToClickEstimate) + "m";
        }

        /// <summary>
        /// The Ready reference's spawn, read once it is a real vessel: its distance from the
        /// player's vessel against the placed distance, and its gap to the reference's T1
        /// orbit (near zero when it spawned on its recorded spot, design rule 4).
        /// </summary>
        internal static string FormatReadySpawnCheckLine(
            string recordingId, uint spawnedPid, double ut, double toActive,
            double expectedToActive, double orbitGap, bool spawnedBeforePlacement,
            double toActiveOrbit = double.NaN)
        {
            double drift = IsFinite(toActive) && IsFinite(expectedToActive)
                ? Math.Abs(toActive - expectedToActive) : double.NaN;
            return "Placement spawn check: ref=" + (recordingId ?? "(null)")
                + " pid=" + spawnedPid.ToString(IC)
                + " ut=" + ut.ToString("F2", IC)
                + " toActive=" + FormatMeters(toActive) + "m"
                + " expected=" + FormatMeters(expectedToActive) + "m"
                + " drift=" + FormatMeters(drift) + "m"
                + " orbitGap=" + FormatMeters(orbitGap) + "m"
                + " spawnedBeforePlacement=" + (spawnedBeforePlacement ? "true" : "false")
                + " toActiveOrbit=" + FormatMeters(toActiveOrbit) + "m";
        }

        /// <summary>
        /// Encodes a WORLD attitude against the reference's WORLD orbital frame, the
        /// recorder's convention (<c>LookRotation(orbitalVelocity_WORLD, radialOut_WORLD)</c>,
        /// <see cref="FlightRecorder.StampVesselOrbitalFrameRotation"/>). The reference's Zup
        /// state VECTORS are swizzled to world once; no rotation is ever applied to the
        /// quaternion itself, so a world-frame rotation between encode and decode cancels.
        /// </summary>
        internal static Quaternion EncodeAttitude(
            Quaternion worldRotation, Vector3d refPosZup, Vector3d refVelZup)
        {
            Vector3d velWorld = TrajectoryMath.SwizzleZupBodyRelativeToWorld(refVelZup);
            Vector3d radialWorld = TrajectoryMath.SwizzleZupBodyRelativeToWorld(refPosZup).normalized;
            return TrajectoryMath.ComputeOrbitalFrameRotation(worldRotation, velWorld, radialWorld);
        }

        /// <summary>
        /// Decodes an orbital-frame attitude against the reference's WORLD orbital frame at
        /// another instant: the inverse of <see cref="EncodeAttitude"/>, built through the
        /// same frame construction (so the near-parallel fallback agrees on both sides).
        /// </summary>
        internal static Quaternion DecodeAttitude(
            Quaternion orbitalFrameRotation, Vector3d refPosZup, Vector3d refVelZup)
        {
            Vector3d velWorld = TrajectoryMath.SwizzleZupBodyRelativeToWorld(refVelZup);
            Vector3d radialWorld = TrajectoryMath.SwizzleZupBodyRelativeToWorld(refPosZup).normalized;
            Quaternion inverseFrame = TrajectoryMath.ComputeOrbitalFrameRotation(
                Quaternion.identity, velWorld, radialWorld);
            return TrajectoryMath.PureNormalize(TrajectoryMath.PureMultiply(
                TrajectoryMath.PureInverse(inverseFrame), orbitalFrameRotation));
        }

        /// <summary>"(r,t,n)" components at one decimal, invariant.</summary>
        internal static string FormatComponents(Vector3d v)
        {
            return "(" + v.x.ToString("F1", IC) + "," + v.y.ToString("F1", IC) + ","
                + v.z.ToString("F1", IC) + ")";
        }

        /// <summary>A metre or m/s value at one decimal, "n/a" when unknown.</summary>
        internal static string FormatMeters(double value)
        {
            return IsFinite(value) ? value.ToString("F1", IC) : "n/a";
        }

        /// <summary>The per-member placement line (one per moved vessel, bounded by the group).</summary>
        internal static string FormatPlacedVesselLine(
            uint pid, string name, RelativeState atT0, RelativeState atT1)
        {
            return "Placed vessel: pid=" + pid.ToString(IC)
                + " name=" + (name ?? "(null)")
                + " offsetT0=" + FormatComponents(atT0.Offset)
                + " offsetT1=" + FormatComponents(atT1.Offset)
                + " dvRel=" + atT0.Velocity.magnitude.ToString("F2", IC);
        }

        /// <summary>The one summary line of a placement jump.</summary>
        internal static string FormatPlacementSummary(
            string recordingId, string kind, double t0, double t1, double placeUT,
            IList<uint> movedPids, double refGapToDrawn, double slideMeters,
            string recorderOutcome, int backgroundRecaptured)
        {
            var moved = new System.Text.StringBuilder();
            int count = movedPids != null ? movedPids.Count : 0;
            for (int i = 0; i < count; i++)
            {
                if (i > 0) moved.Append(',');
                moved.Append(movedPids[i].ToString(IC));
            }
            return "Placement jump: ref=" + (recordingId ?? "(null)")
                + " kind=" + (kind ?? "?")
                + " T0=" + t0.ToString("F1", IC)
                + " T1=" + t1.ToString("F1", IC)
                + " placeUT=" + placeUT.ToString("F2", IC)
                + " group=" + count.ToString(IC)
                + " moved=" + (count > 0 ? moved.ToString() : "none")
                + " refGapToDrawn=" + FormatMeters(refGapToDrawn) + "m"
                + " slide=" + slideMeters.ToString("F1", IC) + "m"
                + " recorder=" + (recorderOutcome ?? "none")
                + " bgRecaptured=" + backgroundRecaptured.ToString(IC);
        }

        /// <summary>How far (m) a captured distance may be from the drawn one beyond the gap between the
        /// recorded reference and its drawn ghost.</summary>
        internal const double CaptureToleranceMeters = 5.0;

        /// <summary>The distance the jump keeps is not the one the player saw at the click.</summary>
        internal static bool IsCaptureOff(double captured, double drawn, double refGapToDrawn)
            => IsFinite(captured) && IsFinite(drawn) && IsFinite(refGapToDrawn)
                && Math.Abs(captured - drawn) > refGapToDrawn + CaptureToleranceMeters;

        /// <summary>
        /// One line per moved ship at the click: its distance to the recorded reference as captured, the
        /// distance to the drawn ghost, and what the ship's last measured orbit state alone would have given.
        /// </summary>
        internal static string FormatCaptureLine(
            uint pid, string name, double captured, double drawn, double refGapToDrawn,
            double orbitBehindSeconds, double capturedFromOldState)
        {
            return "Placement capture: pid=" + pid.ToString(IC)
                + " name=" + (name ?? "(null)")
                + " captured=" + FormatMeters(captured) + "m"
                + " drawn=" + FormatMeters(drawn) + "m"
                + " off=" + FormatMeters(Math.Abs(captured - drawn)) + "m"
                + " refGapToDrawn=" + FormatMeters(refGapToDrawn) + "m"
                + " orbitBehind=" + orbitBehindSeconds.ToString("F3", IC) + "s"
                + " fromOldState=" + FormatMeters(capturedFromOldState) + "m";
        }

        /// <summary>
        /// The per-member check at the first unpacked frame: the distance to the DRAWN
        /// reference ghost and to the player's vessel, at the click and now.
        /// </summary>
        internal static string FormatUnpackedLine(
            uint pid, string name, double ut,
            double refDistanceT0, double refDistanceNow,
            double toActiveT0, double toActiveNow,
            double attitudeErrorDeg, bool reasserted)
        {
            double refDrift = IsFinite(refDistanceT0) && IsFinite(refDistanceNow)
                ? Math.Abs(refDistanceNow - refDistanceT0) : double.NaN;
            double activeDrift = IsFinite(toActiveT0) && IsFinite(toActiveNow)
                ? Math.Abs(toActiveNow - toActiveT0) : double.NaN;
            return "Placement unpacked: pid=" + pid.ToString(IC)
                + " name=" + (name ?? "(null)")
                + " ut=" + ut.ToString("F2", IC)
                + " refDistanceT0=" + FormatMeters(refDistanceT0) + "m"
                + " refDistanceNow=" + FormatMeters(refDistanceNow) + "m"
                + " refDrift=" + FormatMeters(refDrift) + "m"
                + " toActiveT0=" + FormatMeters(toActiveT0) + "m"
                + " toActiveNow=" + FormatMeters(toActiveNow) + "m"
                + " toActiveDrift=" + FormatMeters(activeDrift) + "m"
                + " attitudeErrDeg=" + FormatMeters(attitudeErrorDeg)
                + " reasserted=" + (reasserted ? "true" : "false");
        }

        internal static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
