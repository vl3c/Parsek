using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Reaim
{
    /// <summary>
    /// PURE rules for the orbit-arrival turn of a looped re-aimed interplanetary mission (todo
    /// REAIM-SOI-EDGE-ARRIVAL-JUMP, owner rulings 2026-12-18 / 2026-12-19). Today each window's
    /// heliocentric leg is a Lambert conic from the launch body's centre to the TARGET's centre,
    /// while the recorded arrival chain replays target-relative from the recorded SOI-entry point,
    /// so the ghost jumps by one SOI radius at the arrival seam. For an arrival that STAYS IN ORBIT
    /// at the target this file:
    /// <list type="number">
    /// <item><see cref="DecideEligibility"/>: decides once per loop unit, from stored data, whether
    /// the mission may be turned (a structural scan; the first failing reason names why not).</item>
    /// <item><see cref="SolveShell"/>: solves the window's leg to the SOI shell point
    /// <c>r2 = rTarget(arr) + R(psi) * rEntry</c>, where <c>psi</c> turns the recorded arrival about
    /// the target's spin axis so its entry velocity bearing matches the conic's arrival
    /// v-infinity bearing. A FIXED number of passes (<see cref="ShellPasses"/>), no convergence
    /// branch; the chain is drawn with the psi that BUILT r2, so the position gap is zero by
    /// construction. Gates are evaluated once per window in a fixed order; a gated window keeps
    /// today's look.</item>
    /// </list>
    /// Frame: every vector is in the synthesizer's .xzy-unswizzled frame (pole on +Y, the
    /// prograde-positive bearing is <c>atan2(z, x)</c>, see <see cref="ArrivalRestitch"/>), and a
    /// LAN advance of +D on a target-bodied segment
    /// (<see cref="ReaimSegmentAssembler.RotateLanForParkRephase"/>) turns its states by +D about
    /// that pole, which is <see cref="RotateAboutPole"/>. Nothing here reads the game.
    /// </summary>
    internal static partial class OrbitArrivalTurn
    {
        /// <summary>Shell solves per window (the first one already closes the position gap;
        /// later passes only tidy the velocity bearing). Fixed: no convergence test.</summary>
        internal const int ShellPasses = 3;

        /// <summary>Gate on the CENTRE solution's arrival v-infinity latitude (degrees): above it
        /// the in-plane bearing that drives psi is badly conditioned. The value is the S4 landing
        /// re-stitch's 60 degrees; the windows measured not to converge sat above 80.</summary>
        internal const double MaxVinfLatitudeDeg = ArrivalRestitch.MaxEntryLatitudeDeg;

        /// <summary>The inside-entry-radius gate samples the last fifth of the leg.</summary>
        internal const double InsideRadiusSampleFraction = 0.2;
        internal const int InsideRadiusSamples = 192;

        /// <summary>A sample closer to the target than <c>|rEntry| * (1 - this)</c> fails the
        /// inside-entry-radius gate.</summary>
        internal const double InsideRadiusMargin = 1e-6;

        /// <summary>The live accept: the stock conic built from the shell solution must end
        /// within this fraction of the target's SOI radius of r2 (stock's own Kepler solve is not
        /// exact, so a relative tolerance; Duna: 48 km on a 48 Mm sphere, a fraction of a pixel
        /// at map scale).</summary>
        internal const double EndpointToleranceSoiFraction = 1e-3;

        /// <summary>The tilt rule's keep band (degrees): on a window whose centre transfer the
        /// tilt guard re-pinned, the shell conic is kept when its plane lies within this angle of
        /// the re-pinned plane (owner card open, the default proposed 2026-12-19).</summary>
        internal const double TiltRepinKeepDeg = 1.0;

        // ---- eligibility reasons (DecideEligibility, fixed order) ----
        internal const string ReasonNoTransferMember = "no-transfer-member";
        internal const string ReasonNotHeliocentric = "not-heliocentric";
        internal const string ReasonSolarPark = "solar-park";
        internal const string ReasonLanding = "landing";
        internal const string ReasonStation = "station";
        internal const string ReasonMoon = "moon";
        internal const string ReasonDropMode = "drop-mode";
        internal const string ReasonLoopAnchor = "loop-anchor";
        internal const string ReasonNotInOrbit = "not-in-orbit";
        internal const string ReasonLeavesTarget = "leaves-target";
        internal const string ReasonAtmosphereOrSurface = "atmosphere-or-surface";
        internal const string ReasonRelativeSection = "relative-section";
        internal const string ReasonMemberAtTarget = "member-at-target";
        internal const string ReasonDebrisAtTarget = "debris-at-target";

        // ---- per-window reasons (resolver + SolveShell, fixed order) ----
        internal const string ReasonParkingDeparture = "parking-departure";
        internal const string ReasonTofCandidate = "tof-candidate";
        internal const string ReasonEntryState = "entry-state";
        internal const string ReasonVinfLatitude = "vinf-latitude";
        internal const string ReasonSolver = "solver";
        internal const string ReasonNotInbound = "not-inbound";
        internal const string ReasonInsideEntryRadius = "inside-entry-radius";
        internal const string ReasonTiltRepin = "tilt-repin";
        internal const string ReasonEndpoint = "endpoint-miss";

        /// <summary>The anchor value the resolver's ready line carries on a turned window.</summary>
        internal const string AnchorShell = "shell";

        /// <summary><c>shell</c>, or <c>centre(&lt;reason&gt;)</c> for a window that keeps today's
        /// look. The <c>arriveAnchor=</c> value of the resolver's ready line.</summary>
        internal static string FormatAnchor(string declineReason)
        {
            return string.IsNullOrEmpty(declineReason)
                ? AnchorShell
                : "centre(" + declineReason + ")";
        }

        // ------------------------------------------------------------------ eligibility

        internal struct EligibilityInputs
        {
            public string TargetBody;
            /// <summary>The transfer's common ancestor (the body the heliocentric leg orbits).
            /// Only a leg about the system root (the Sun) is turned.</summary>
            public string CommonAncestor;
            public double RecordedArrivalUT;
            public bool DepartedFromHeliocentricPark;
            /// <summary>The descent trigger engaged or the S4 landing restitch was stamped.</summary>
            public bool LandingEngaged;
            public bool HasLandingRotation;
            public bool HasStation;
            public int ConstrainedMoonCount;
            public bool DropMode;
            /// <summary>The member whose own segments classified Supported (it holds the
            /// heliocentric leg and the arrival).</summary>
            public Recording TransferMember;
            /// <summary>Every member of the unit, the transfer member included (it is skipped by
            /// reference in the other-member scan).</summary>
            public IReadOnlyList<Recording> Members;
            /// <summary>Recordings drawn on this unit's loop clock without being members (the
            /// tree's debris, which rides its parent member's clock and is never re-aimed).</summary>
            public IReadOnlyList<Recording> LoopRiders;
            /// <summary>Parent body name of a body (null for the Sun / unknown).</summary>
            public Func<string, string> ReferenceBodyOf;
            /// <summary>The transfer member's later pieces of the same vessel line that turn with the arrival
            /// (<see cref="IdentifyLaterPieces"/>); null for none.</summary>
            public IReadOnlyList<Recording> LinePieces;
            /// <summary>Every other recording at the target turns with the arrival where the turn can carry it
            /// (<see cref="ClassifyOrbitCompanion"/>); false keeps the arrival as it is recorded then (the timing of
            /// 1.0.6).</summary>
            public bool TurnsCompanions;
            /// <summary>The committed indices of the unit's members (<see cref="LandingEligibilityInputs.MemberIndices"/>).</summary>
            public IReadOnlyCollection<int> MemberIndices;
            /// <summary><see cref="LandingEligibilityInputs.StagesMayLeaveFromUT"/>.</summary>
            public double? StagesMayLeaveFromUT;
            /// <summary>True for a recording that ties the replay to the ground of the target: it comes down on it or
            /// breaks up there, and the samples of the flight round that body then stay over the ground.</summary>
            public Func<Recording, bool> IsTiedToTheGround;
        }

        /// <summary>
        /// Null when the unit may be turned, else the FIRST failing reason in this fixed order:
        /// no transfer member; a transfer whose common ancestor is not the system root (a
        /// moon-to-moon transfer under a planet keeps today's look); solar-parking departure;
        /// landing (descent engaged, a landing
        /// rotation, or a Landed / Splashed transfer ending); destination station; constrained
        /// moon; alignment mode Drop; a loop anchor on any member; a transfer ending other than in
        /// orbit (an unterminated chain piece passes, the member scan judges what follows); any
        /// transfer-member data at or after the arrival off the target (segments predicted ones
        /// included, points, the terminal orbit body); an atmosphere / surface / approach
        /// section after the arrival; a Relative section after the arrival; any OTHER member, or
        /// loop rider (a dropped stage), holding data on the target or one of its moons after the
        /// arrival that the turn cannot carry (<see cref="ClassifyOrbitCompanion"/>), with why.
        /// <paramref name="companions"/> (when given) lists those it does carry, or names the one that
        /// declined. The later pieces of the ship's own line (<see cref="EligibilityInputs.LinePieces"/>)
        /// turn with it and are not asked about. Pure.
        /// </summary>
        internal static string DecideEligibility(in EligibilityInputs i, LandingRiderOutcome companions = null)
        {
            string reason = DecideEligibilityCore(i, companions);
            if (reason != null)
                companions?.TurnedCompanions.Clear();
            return reason;
        }

        private static string DecideEligibilityCore(in EligibilityInputs i, LandingRiderOutcome companions)
        {
            Recording tm = i.TransferMember;
            if (tm == null || string.IsNullOrEmpty(i.TargetBody))
                return ReasonNoTransferMember;
            if (!IsSystemRoot(i.CommonAncestor, i.ReferenceBodyOf))
                return ReasonNotHeliocentric;
            if (i.DepartedFromHeliocentricPark)
                return ReasonSolarPark;
            if (i.LandingEngaged || i.HasLandingRotation
                || tm.TerminalStateValue == TerminalState.Landed
                || tm.TerminalStateValue == TerminalState.Splashed)
                return ReasonLanding;
            if (i.HasStation)
                return ReasonStation;
            if (i.ConstrainedMoonCount > 0)
                return ReasonMoon;
            if (i.DropMode)
                return ReasonDropMode;
            if (i.Members != null)
            {
                for (int m = 0; m < i.Members.Count; m++)
                {
                    if (i.Members[m] != null && i.Members[m].LoopAnchorVesselId != 0)
                        return ReasonLoopAnchor;
                }
            }
            if (tm.TerminalStateValue.HasValue && tm.TerminalStateValue.Value != TerminalState.Orbiting)
                return ReasonNotInOrbit;

            double arr = i.RecordedArrivalUT;
            string target = i.TargetBody;
            if (!string.IsNullOrEmpty(tm.TerminalOrbitBody)
                && !string.Equals(tm.TerminalOrbitBody, target, StringComparison.Ordinal))
                return ReasonLeavesTarget;
            if (tm.OrbitSegments != null)
            {
                for (int s = 0; s < tm.OrbitSegments.Count; s++)
                {
                    OrbitSegment seg = tm.OrbitSegments[s];
                    if (seg.startUT >= arr - 1.0
                        && !string.Equals(seg.bodyName, target, StringComparison.Ordinal))
                        return ReasonLeavesTarget;
                }
            }
            if (tm.Points != null)
            {
                for (int p = 0; p < tm.Points.Count; p++)
                {
                    TrajectoryPoint pt = tm.Points[p];
                    if (pt.ut > arr + 1.0 && !string.IsNullOrEmpty(pt.bodyName)
                        && !string.Equals(pt.bodyName, target, StringComparison.Ordinal))
                        return ReasonLeavesTarget;
                }
            }
            if (tm.TrackSections != null)
            {
                for (int t = 0; t < tm.TrackSections.Count; t++)
                {
                    TrackSection sec = tm.TrackSections[t];
                    if (sec.endUT <= arr)
                        continue;
                    if (sec.environment == SegmentEnvironment.Atmospheric
                        || sec.environment == SegmentEnvironment.SurfaceMobile
                        || sec.environment == SegmentEnvironment.SurfaceStationary
                        || sec.environment == SegmentEnvironment.Approach)
                        return ReasonAtmosphereOrSurface;
                }
                for (int t = 0; t < tm.TrackSections.Count; t++)
                {
                    TrackSection sec = tm.TrackSections[t];
                    if (sec.endUT > arr && sec.referenceFrame == ReferenceFrame.Relative)
                        return ReasonRelativeSection;
                }
            }
            return OtherThatCannotTurn(i.Members, i, false, companions) is string member ? ReasonMemberAtTarget + member
                : OtherThatCannotTurn(i.LoopRiders, i, true, companions) is string rider ? ReasonDebrisAtTarget + rider : null;
        }

        // ":" and why the first of recs that is at the target cannot turn, "" where none may, null when all of them turn.
        private static string OtherThatCannotTurn(
            IReadOnlyList<Recording> recs, in EligibilityInputs i, bool ridesTheClock, LandingRiderOutcome companions)
        {
            for (int m = 0; recs != null && m < recs.Count; m++)
            {
                Recording other = recs[m];
                if (other == null || ReferenceEquals(other, i.TransferMember) || ListHolds(i.LinePieces, other)
                    || !HoldsDestinationDataAfter(other, i.TargetBody, i.RecordedArrivalUT, i.ReferenceBodyOf))
                    continue;
                string why = i.TurnsCompanions ? ClassifyOrbitCompanion(other, i, ridesTheClock) : string.Empty;
                if (why != null)
                {
                    if (companions != null)
                        companions.DeclinedCompanionId = other.RecordingId;
                    return why.Length == 0 ? why : ":" + why;
                }
                companions?.TurnedCompanions.Add(other);
            }
            return null;
        }

        private static bool ListHolds(IReadOnlyList<Recording> list, Recording r)
        {
            if (list == null)
                return false;
            for (int k = 0; k < list.Count; k++)
                if (ReferenceEquals(list[k], r))
                    return true;
            return false;
        }

        /// <summary>True when <paramref name="body"/> is the root of the body graph (no parent,
        /// or its own parent, as stock reports the Sun). An empty name is not a root.
        /// Pure.</summary>
        internal static bool IsSystemRoot(string body, Func<string, string> referenceBodyOf)
        {
            if (string.IsNullOrEmpty(body) || referenceBodyOf == null)
                return false;
            string parent = referenceBodyOf(body);
            return string.IsNullOrEmpty(parent) || string.Equals(parent, body, StringComparison.Ordinal);
        }

        // Deeper than any planet pack's body graph; ends the walk on one with a loop in it.
        private const int MaxBodyDepth = 32;

        /// <summary>True for <paramref name="target"/> itself and every body that goes round it, moons of its
        /// moons too. Pure.</summary>
        internal static bool InDestinationSystem(string body, string target, Func<string, string> referenceBodyOf)
        {
            for (int depth = 0; !string.IsNullOrEmpty(body) && depth < MaxBodyDepth; depth++)
            {
                if (string.Equals(body, target, StringComparison.Ordinal))
                    return true;
                string parent = referenceBodyOf?.Invoke(body);
                if (string.Equals(parent, body, StringComparison.Ordinal))
                    return false;
                body = parent;
            }
            return false;
        }

        /// <summary>True when <paramref name="rec"/> holds any data on the target or one of its
        /// moons after <paramref name="arrivalUT"/>: an orbit segment (predicted included), a
        /// section checkpoint, a trajectory point (flat or a section's own frames) or a terminal
        /// orbit there. Pure.</summary>
        internal static bool HoldsDestinationDataAfter(
            Recording rec, string target, double arrivalUT, Func<string, string> referenceBodyOf)
        {
            if (rec == null)
                return false;
            if (rec.OrbitSegments != null)
            {
                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                {
                    OrbitSegment seg = rec.OrbitSegments[s];
                    if (seg.endUT > arrivalUT && InDestinationSystem(seg.bodyName, target, referenceBodyOf))
                        return true;
                }
            }
            if (rec.Points != null)
            {
                for (int p = 0; p < rec.Points.Count; p++)
                {
                    TrajectoryPoint pt = rec.Points[p];
                    if (pt.ut > arrivalUT && InDestinationSystem(pt.bodyName, target, referenceBodyOf))
                        return true;
                }
            }
            if (rec.TrackSections != null)
            {
                for (int t = 0; t < rec.TrackSections.Count; t++)
                {
                    TrackSection sec = rec.TrackSections[t];
                    if (sec.endUT <= arrivalUT)
                        continue;
                    if (AnyPointInSystemAfter(sec.frames, target, arrivalUT, referenceBodyOf)
                        || AnyPointInSystemAfter(sec.bodyFixedFrames, target, arrivalUT, referenceBodyOf))
                        return true;
                    if (sec.checkpoints != null)
                    {
                        for (int c = 0; c < sec.checkpoints.Count; c++)
                        {
                            if (sec.checkpoints[c].endUT > arrivalUT
                                && InDestinationSystem(sec.checkpoints[c].bodyName, target, referenceBodyOf))
                                return true;
                        }
                    }
                }
            }
            if (InDestinationSystem(rec.TerminalOrbitBody, target, referenceBodyOf)
                && LastDataUT(rec) > arrivalUT)
                return true;
            return false;
        }

        private static bool AnyPointInSystemAfter(
            List<TrajectoryPoint> pts, string target, double arrivalUT, Func<string, string> referenceBodyOf)
        {
            if (pts == null)
                return false;
            for (int p = 0; p < pts.Count; p++)
            {
                if (pts[p].ut > arrivalUT && InDestinationSystem(pts[p].bodyName, target, referenceBodyOf))
                    return true;
            }
            return false;
        }

        private static double LastDataUT(Recording rec)
        {
            double last = double.NegativeInfinity;
            if (rec.OrbitSegments != null)
                for (int s = 0; s < rec.OrbitSegments.Count; s++)
                    last = Math.Max(last, rec.OrbitSegments[s].endUT);
            if (rec.Points != null && rec.Points.Count > 0)
                last = Math.Max(last, rec.Points[rec.Points.Count - 1].ut);
            if (rec.TrackSections != null)
                for (int t = 0; t < rec.TrackSections.Count; t++)
                    last = Math.Max(last, rec.TrackSections[t].endUT);
            return last;
        }

        // ------------------------------------------------------------------ the shell solve

        internal struct ShellInputs
        {
            /// <summary>The arrival keeps its recorded place (it may not turn): the leg ends at the target's
            /// centre, and none of the arrival gates is asked. Turned then only means solved, with a turn of
            /// 0.</summary>
            public bool ToCentre;
            /// <summary>The arrival turns by exactly this many degrees, whichever way the leg comes in: a
            /// landing whose way in is turned to its landing place (<see cref="LandingAim"/>). Null: it turns
            /// to meet the leg's own arrival bearing.</summary>
            public double? FixedPsiDeg;
            /// <summary>What the arrival turns about: the normal of the tilted orbit of the station it is timed to
            /// (.xzy frame); zero for the target's pole.</summary>
            public Vector3d ArrivalAxis;
            /// <summary>Gravitational parameter of the common parent (the Sun).</summary>
            public double Mu;
            /// <summary>Launch body centre at departure (parent-relative).</summary>
            public Vector3d R1;
            /// <summary>Launch body velocity at departure: the solver's handedness axis is
            /// <c>R1 x LaunchVelocity</c>, as in the centre synthesis.</summary>
            public Vector3d LaunchVelocity;
            public double DepartureUT;
            public double TofSeconds;
            public bool Prograde;
            /// <summary>Target centre state at the arrival instant (departure + tof).</summary>
            public Vector3d TargetPos;
            public Vector3d TargetVel;
            /// <summary>Orbit inclinations (degrees) of the launch and target bodies.</summary>
            public double LaunchIncDeg;
            public double TargetIncDeg;
            /// <summary>The RECORDED arrival leg's target-relative state at the recorded arrival.</summary>
            public Vector3d EntryPos;
            public Vector3d EntryVel;
            /// <summary>Target centre position (parent-relative) at any UT, for the
            /// inside-entry-radius gate.</summary>
            public Func<double, Vector3d> TargetPositionAtUT;
            public ITransferSolver Solver;
            /// <summary>The centre synthesis drew this window's transfer RE-PINNED by its tilt guard
            /// (disposition Fire and the re-pinned conic met the target).</summary>
            public bool CentreTiltRepinned;
            /// <summary>The recorded escape's launch-body-relative velocity at its SOI exit; zero when
            /// it is not known, and then the departure corner is left out.</summary>
            public Vector3d ExitVel;
            /// <summary>Which windows may fold (default: none).</summary>
            public TransferFoldPolicy Fold;
            /// <summary>The latest the fold may be after the departure, null anywhere on the leg. A leg that
            /// arrives later than recorded is flown on past this from one instant of its second arc
            /// (<see cref="GhostPlaybackLogic.AimedArrivalStandSeconds"/>), so the fold lies before it.</summary>
            public double? LatestFoldSeconds;
            /// <summary>A path that would leave the Sun is taken too
            /// (<see cref="ReaimTransferSynthesizer.IsSaneTransferConic(double, double, bool)"/>).</summary>
            public bool MayLeave;
            /// <summary>The folded leg starts on the launch planet's SOI shell too
            /// (<see cref="OrbitDepartureTurn"/>): at the recorded exit point <see cref="ExitPos"/>
            /// turned about the pole. False: at its centre <see cref="R1"/>. The one-arc solve here
            /// reads none of the three.</summary>
            public bool TurnDeparture;
            /// <summary><see cref="OrbitDepartureTurn.Inputs.ExitFixed"/>.</summary>
            public bool ExitFixed;
            public Vector3d ExitPos;
            /// <summary>Launch planet centre position (parent-relative) at any UT.</summary>
            public Func<double, Vector3d> LaunchPositionAtUT;
        }

        internal struct ShellResult
        {
            /// <summary>True: draw the shell conic and turn the arrival chain by
            /// <see cref="PsiDeg"/>. False: today's look, <see cref="Reason"/> says why.</summary>
            public bool Turned;
            public string Reason;
            public string Detail;
            /// <summary>The spin-axis turn (degrees, (-180, 180]) that BUILT the final r2.</summary>
            public double PsiDeg;
            public double FirstPsiDeg;
            /// <summary>|psi(next) - psi(built)| after the last pass (diagnostic only).</summary>
            public double LastStepDeg;
            public Vector3d R2;
            public Vector3d V1;
            public Vector3d V2;
            /// <summary>The centre solution's arrival v-infinity latitude (degrees).</summary>
            public double CentreVinfLatitudeDeg;
            /// <summary>dot(turned entry direction, arrival v-infinity direction); below 0 = inbound.</summary>
            public double InboundDot;
            /// <summary>Closest sampled approach before the seam over |rEntry|.</summary>
            public double MinEntryRadiusRatio;
            /// <summary>|conic(arrival) - r2| in metres (two-body; the live accept re-checks it
            /// on the stock conic).</summary>
            public double EndpointGapMeters;
            public double IncDeg;
            public ReaimTransferSynthesizer.TiltDisposition Tilt;
            /// <summary>Angle (degrees) between the shell conic's plane and the plane the tilt
            /// guard re-pins to (the target's orbit plane through r1). NaN when degenerate.</summary>
            public double RepinPlaneAngleDeg;
            /// <summary>Folded only: where the first arc starts, the turn that put it there (0 when
            /// the departure is not turned), how far one more pass would move that turn, and the
            /// closest sampled approach to the launch planet after the start over |rExit|.</summary>
            public Vector3d StartPos;
            public double DepartPsiDeg, DepartStepDeg, MinExitRadiusRatio;
            /// <summary>Folded only: why one arc does not turn this window's arrival, null when it
            /// does.</summary>
            public string OneArcReason;
            /// <summary>True: the leg is two arcs. The first leaves StartPos with V1, the second leaves
            /// <see cref="HingePos"/> at <see cref="FoldUT"/> with <see cref="HingeVelOut"/> and
            /// arrives with V2; IncDeg and EndpointGapMeters are the second arc's.</summary>
            public bool Folded;
            public double FoldUT;
            public Vector3d HingePos;
            public Vector3d HingeVelOut;
            /// <summary>The leg's up/down corners (degrees) in mid-course, at the target and at the
            /// launch planet; NaN when the recorded state to compare with is missing.</summary>
            public double MidDeg, ArriveDeg, DepartDeg;
            /// <summary>Why the leg is one arc or two.</summary>
            public string PlaneReason;
        }

        /// <summary>Turns <paramref name="v"/> by <paramref name="deg"/> about the pole (+Y of
        /// the .xzy frame), increasing its <c>atan2(z, x)</c> bearing by <paramref name="deg"/>:
        /// the state-space twin of a +deg LAN advance. Pure.</summary>
        internal static Vector3d RotateAboutPole(Vector3d v, double deg)
        {
            double a = deg * Math.PI / 180.0;
            double c = Math.Cos(a), s = Math.Sin(a);
            return new Vector3d(v.x * c - v.z * s, v.y, v.x * s + v.z * c);
        }

        /// <summary>Bearing (degrees, atan2(z, x)) and latitude (degrees, asin(y/|v|)) of a
        /// direction; false on NaN or a near-polar (zero in-plane) vector. Pure.</summary>
        internal static bool TryBearing(Vector3d v, out double bearingDeg, out double latitudeDeg)
        {
            bearingDeg = double.NaN;
            latitudeDeg = double.NaN;
            if (double.IsNaN(v.x) || double.IsNaN(v.y) || double.IsNaN(v.z)
                || double.IsInfinity(v.x) || double.IsInfinity(v.y) || double.IsInfinity(v.z))
                return false;
            double planar = Math.Sqrt(v.x * v.x + v.z * v.z);
            double mag = Math.Sqrt(planar * planar + v.y * v.y);
            if (!(planar > 0.0) || !(mag > 0.0))
                return false;
            bearingDeg = Math.Atan2(v.z, v.x) * 180.0 / Math.PI;
            latitudeDeg = Math.Asin(v.y / mag) * 180.0 / Math.PI;
            return true;
        }

        /// <summary><see cref="RotateAboutPole"/> about <paramref name="axis"/>, a unit vector of the same .xzy frame;
        /// zero is the pole. Pure.</summary>
        internal static Vector3d RotateAbout(Vector3d axis, Vector3d v, double deg)
            => axis == Vector3d.zero ? RotateAboutPole(v, deg)
                : TrajectoryMath.AxisTurn.About(axis.xzy, deg).Rotate(v.xzy).xzy;

        /// <summary><see cref="TryBearing(Vector3d, out double, out double)"/> about <paramref name="axis"/>: how far
        /// round it a direction points, from a mark of the axis's own, and how far off its plane. Pure.</summary>
        internal static bool TryBearing(Vector3d axis, Vector3d v, out double bearingDeg, out double latitudeDeg)
        {
            if (axis == Vector3d.zero)
                return TryBearing(v, out bearingDeg, out latitudeDeg);
            Vector3d n = axis.xzy, from = v.xzy;
            var mark = Vector3d.Cross(Math.Abs(n.x) < 0.5 ? new Vector3d(1.0, 0.0, 0.0) : new Vector3d(0.0, 1.0, 0.0), n).normalized;
            return TryBearing(
                new Vector3d(Vector3d.Dot(from, mark), Vector3d.Dot(from, n), Vector3d.Dot(from, Vector3d.Cross(n, mark))),
                out bearingDeg, out latitudeDeg);
        }

        internal static double Wrap180(double deg)
        {
            double d = deg % 360.0;
            if (d > 180.0) d -= 360.0;
            if (d <= -180.0) d += 360.0;
            return d;
        }

        private static double AngleDeg(Vector3d a, Vector3d b)
        {
            double am = a.magnitude, bm = b.magnitude;
            if (!(am > 0.0) || !(bm > 0.0))
                return double.NaN;
            double c = Vector3d.Dot(a, b) / (am * bm);
            if (c > 1.0) c = 1.0;
            if (c < -1.0) c = -1.0;
            return Math.Acos(c) * 180.0 / Math.PI;
        }

        // One Lambert solve to r2 plus the synthesizer's sanity and direction guards, judged on
        // the two-body conic of (r1, v1). False with a reason detail on any failure.
        private static bool SolveLeg(in ShellInputs i, Vector3d r2, out Vector3d v1, out Vector3d v2,
            out BallisticExtrapolator.TwoBodyOrbit conic, out string detail)
        {
            conic = default(BallisticExtrapolator.TwoBodyOrbit);
            detail = null;
            Vector3d normal = Vector3d.Cross(i.R1, i.LaunchVelocity);
            if (!i.Solver.Solve(i.Mu, i.R1, r2, i.TofSeconds, i.Prograde, normal, out v1, out v2))
            {
                detail = "lambert";
                return false;
            }
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreate(i.R1.xzy, v1.xzy, i.Mu, i.DepartureUT, out conic)
                || !ReaimTransferSynthesizer.IsSaneTransferConic(conic.Eccentricity, conic.SemiMajorAxis, i.MayLeave))
            {
                detail = "sane";
                return false;
            }
            if (ReaimTransferSynthesizer.GoesAgainst(normal, i.R1, v1) != !i.Prograde)
            {
                detail = "direction";
                return false;
            }
            return true;
        }

        private static ShellResult Decline(ShellResult r, string reason, string detail)
        {
            r.Turned = false;
            r.Reason = reason;
            r.Detail = detail;
            return r;
        }

        /// <summary>
        /// The one-arc shell solve for one window. Order (fixed): the centre solution (r2 = target
        /// centre) gives the first psi and the v-infinity latitude gate; then
        /// <see cref="ShellPasses"/> shell solves, each aiming at
        /// <c>TargetPos + RotateAboutPole(EntryPos, psi)</c> and taking the next psi from its own
        /// arrival v-infinity; then the gates on the LAST pass: solver or sanity failure (any
        /// pass), not inbound at r2, the arc inside the recorded entry radius before the seam,
        /// and the tilt rule (a window the centre synthesis drew re-pinned keeps today's look unless
        /// the shell conic's plane lies within <see cref="TiltRepinKeepDeg"/> of the re-pinned
        /// plane). Deterministic: a pure function of its inputs. <paramref name="v1Drawn"/> /
        /// <paramref name="v2Drawn"/> are the last solve's end velocities (the centre one's on a
        /// window its latitude gate declines), for the corners the leg shows. Pure.
        /// </summary>
        private static ShellResult SolveOneArc(in ShellInputs i, out Vector3d v1Drawn, out Vector3d v2Drawn)
        {
            v1Drawn = v2Drawn = Vector3d.zero;
            var r = new ShellResult
            {
                PsiDeg = double.NaN,
                FirstPsiDeg = double.NaN,
                LastStepDeg = double.NaN,
                CentreVinfLatitudeDeg = double.NaN,
                InboundDot = double.NaN,
                MinEntryRadiusRatio = double.NaN,
                EndpointGapMeters = double.NaN,
                IncDeg = double.NaN,
                RepinPlaneAngleDeg = double.NaN,
            };
            if (i.Solver == null || !(i.TofSeconds > 0.0) || !(i.Mu > 0.0))
                return Decline(r, ReasonSolver, "inputs");
            double entryRadius = i.EntryPos.magnitude;
            if (!TryBearing(i.ArrivalAxis, i.EntryVel, out double entryVelBearing, out _)
                || !(entryRadius > 0.0) || double.IsNaN(entryRadius) || double.IsInfinity(entryRadius))
                return Decline(r, ReasonEntryState, "degenerate recorded entry");

            // 1. The centre solution: the first psi and the latitude gate.
            if (!SolveLeg(i, i.TargetPos, out Vector3d v1c, out Vector3d v2c,
                    out BallisticExtrapolator.TwoBodyOrbit centreConic, out string centreDetail))
                return Decline(r, ReasonSolver, "centre " + centreDetail);
            v1Drawn = v1c;
            v2Drawn = v2c;
            if (i.ToCentre)
                return SolvedToCentre(r, i, v1c, v2c, centreConic);
            if (!TryBearing(i.ArrivalAxis, v2c - i.TargetVel, out double centreBearing, out double centreLat))
                return Decline(r, ReasonVinfLatitude, "polar centre v-infinity");
            r.CentreVinfLatitudeDeg = centreLat;
            if (!i.FixedPsiDeg.HasValue && Math.Abs(centreLat) > MaxVinfLatitudeDeg)
                return Decline(r, ReasonVinfLatitude,
                    "lat=" + centreLat.ToString("F1", CultureInfo.InvariantCulture));
            double psi = ArrivalPsi(i, centreBearing, entryVelBearing);
            r.FirstPsiDeg = psi;

            // 2. Fixed shell passes.
            Vector3d r2 = i.TargetPos, v1 = Vector3d.zero, v2 = Vector3d.zero;
            BallisticExtrapolator.TwoBodyOrbit conic = default(BallisticExtrapolator.TwoBodyOrbit);
            double psiBuilt = psi;
            for (int pass = 0; pass < ShellPasses; pass++)
            {
                psiBuilt = psi;
                r2 = i.TargetPos + RotateAbout(i.ArrivalAxis, i.EntryPos, psiBuilt);
                if (!SolveLeg(i, r2, out v1, out v2, out conic, out string passDetail))
                    return Decline(r, ReasonSolver,
                        "pass " + pass.ToString(CultureInfo.InvariantCulture) + " " + passDetail);
                if (!TryBearing(i.ArrivalAxis, v2 - i.TargetVel, out double b, out _))
                    return Decline(r, ReasonSolver, "polar shell v-infinity");
                double next = ArrivalPsi(i, b, entryVelBearing);
                r.LastStepDeg = Math.Abs(Wrap180(next - psiBuilt));
                psi = next;
            }
            r.PsiDeg = psiBuilt;
            r.R2 = r2;
            r.V1 = v1Drawn = v1;
            r.V2 = v2Drawn = v2;
            r.IncDeg = conic.Inclination * 180.0 / Math.PI;
            double arrivalUT = i.DepartureUT + i.TofSeconds;
            r.EndpointGapMeters = (conic.GetPositionAtUT(arrivalUT).xzy - r2).magnitude;

            // 3. Inbound at r2.
            r.InboundDot = InboundAt(i, psiBuilt, v2);
            if (!(r.InboundDot < 0.0))
                return Decline(r, ReasonNotInbound,
                    "dot=" + r.InboundDot.ToString("F3", CultureInfo.InvariantCulture));

            // 4. The arc stays outside the recorded entry radius before the seam.
            double minRatio = MinEntryRatio(i, conic, conic, double.NaN);
            r.MinEntryRadiusRatio = minRatio;
            if (minRatio < 1.0 - InsideRadiusMargin)
                return Decline(r, ReasonInsideEntryRadius,
                    "minRatio=" + minRatio.ToString("F4", CultureInfo.InvariantCulture));

            // 5. The tilt rule. Today's drawn conic on a window whose centre synthesis RE-PINNED the
            // plane (tilt disposition Fire and the re-pinned conic met the target) is flat; the shell
            // conic is the solver's own and so carries the tilt the guard removed. Such a window
            // keeps the shell conic only when its plane lies within TiltRepinKeepDeg of the plane
            // the guard re-pins to (the target's orbit plane through r1), else today's look (owner
            // card open, todo REAIM-SOI-EDGE-ARRIVAL-JUMP). Every other window already draws the
            // solver's conic today (Noop, Retain, or a re-pin that missed and was retained), so its
            // shell twin is the same kind of conic and turns. The shell conic's own disposition is
            // diagnostic only.
            double bound = ReaimTransferSynthesizer.InclinationBoundDegrees(i.LaunchIncDeg, i.TargetIncDeg);
            bool safe = false;
            Vector3d nTarget = ReaimTransferSynthesizer.ComputeIntendedPlaneNormal(i.TargetPos, i.TargetVel);
            if (ReaimTransferSynthesizer.IsExcessiveTiltTransfer(r.IncDeg, bound))
            {
                safe = nTarget != Vector3d.zero
                    && ReaimTransferSynthesizer.ConstrainTransferPlaneIsSafe(
                        i.R1, nTarget, i.TargetIncDeg, ReaimTransferSynthesizer.InclinationToleranceDegrees);
            }
            r.Tilt = ReaimTransferSynthesizer.DecideTiltDisposition(r.IncDeg, bound, safe);
            if (nTarget != Vector3d.zero
                && ReaimTransferSynthesizer.ConstrainTransferPlane(i.R1, v1, nTarget, out Vector3d v1Repinned))
                r.RepinPlaneAngleDeg = AngleDeg(Vector3d.Cross(i.R1, v1), Vector3d.Cross(i.R1, v1Repinned));
            if (i.CentreTiltRepinned && !(r.RepinPlaneAngleDeg <= TiltRepinKeepDeg))
            {
                return Decline(r, ReasonTiltRepin,
                    "inc=" + r.IncDeg.ToString("F2", CultureInfo.InvariantCulture)
                    + " bound=" + bound.ToString("F2", CultureInfo.InvariantCulture)
                    + " repinAngle=" + r.RepinPlaneAngleDeg.ToString("F3", CultureInfo.InvariantCulture)
                    + " keep=" + TiltRepinKeepDeg.ToString("F1", CultureInfo.InvariantCulture));
            }

            r.Turned = true;
            r.Reason = null;
            return r;
        }

        // The arrival's turn for a leg that comes in on one bearing.
        private static double ArrivalPsi(in ShellInputs i, double arrivalBearing, double entryVelBearing)
            => i.ToCentre ? 0.0 : i.FixedPsiDeg ?? Wrap180(arrivalBearing - entryVelBearing);

        // The one arc to the target's centre of an arrival that may not turn.
        private static ShellResult SolvedToCentre(ShellResult r, in ShellInputs i, Vector3d v1, Vector3d v2,
            in BallisticExtrapolator.TwoBodyOrbit conic)
        {
            r.PsiDeg = r.FirstPsiDeg = r.LastStepDeg = 0.0;
            r.R2 = i.TargetPos;
            r.V1 = v1;
            r.V2 = v2;
            r.IncDeg = conic.Inclination * 180.0 / Math.PI;
            r.EndpointGapMeters = (conic.GetPositionAtUT(i.DepartureUT + i.TofSeconds).xzy - r.R2).magnitude;
            r.Turned = true;
            return r;
        }

        /// <summary>The live accept on the stock conic: true when its arrival point lies within
        /// <see cref="EndpointToleranceSoiFraction"/> of the target SOI radius of r2. Pure.</summary>
        internal static bool EndpointWithinTolerance(double gapMeters, double targetSoiRadius)
        {
            if (double.IsNaN(gapMeters) || double.IsInfinity(gapMeters)
                || double.IsNaN(targetSoiRadius) || !(targetSoiRadius > 0.0))
                return false;
            return gapMeters <= EndpointToleranceSoiFraction * targetSoiRadius;
        }

        /// <summary>A recording's terminal-orbit LAN turned by <paramref name="turnDeg"/> when it
        /// ends in orbit about one of <paramref name="turned"/>, wrapped like
        /// <see cref="ReaimSegmentAssembler.RotateLanForParkRephase"/> into [0, 360); unchanged
        /// otherwise. Pure.</summary>
        internal static double TurnTerminalLan(double lanDeg, string terminalOrbitBody, TurnedBodies turned, double turnDeg)
        {
            if (turnDeg == 0.0 || double.IsNaN(turnDeg) || double.IsNaN(lanDeg)
                || !turned.Covers(terminalOrbitBody))
                return lanDeg;
            double lan = (lanDeg + turned.DegreesOn(terminalOrbitBody, turnDeg)) % 360.0;
            if (lan < 0.0)
                lan += 360.0;
            return lan;
        }
    }
}
