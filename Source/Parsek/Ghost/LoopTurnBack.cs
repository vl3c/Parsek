using System;
using System.Collections.Generic;

namespace Parsek
{
    // The loop turn-back's data types (owner ruling 2026-12-09, "Burn stays with its orbit";
    // todo LOOP-BODY-FIXED-PHASE-MISMATCH). The decisions that read the replay set (loop units,
    // sections, endings) live in GhostPlaybackLogic.LoopTurnBack.cs; these types name no
    // playback type, so the ghost state and every surface can hold them without depending on
    // GhostPlaybackLogic.

    /// <summary>
    /// The bodies of one loop replay set that a body-fixed stretch must stay coupled to: a
    /// body with a surface, atmospheric or Approach section in any member, or a member that
    /// ended Landed, Splashed or Destroyed on it. Every other body is "orbit-only" for the
    /// set and its Absolute stretches are turned back with the conics. Immutable once built.
    /// </summary>
    internal sealed class LoopTurnBackBodies
    {
        private readonly HashSet<string> surfaceCoupled;
        private readonly string[] memberIds;
        private readonly object[] memberSections;

        internal LoopTurnBackBodies(HashSet<string> surfaceCoupled, string[] memberIds, object[] memberSections)
        {
            this.surfaceCoupled = surfaceCoupled ?? new HashSet<string>(StringComparer.Ordinal);
            this.memberIds = memberIds ?? Array.Empty<string>();
            this.memberSections = memberSections ?? Array.Empty<object>();
        }

        /// <summary>
        /// True for a loop whose every launch flies the whole recorded flight turned with the
        /// planet (<see cref="MissionRelaunchSchedule.PathTurn"/>): its body-fixed samples
        /// keep their places over the ground and every conic turns by the replay offset, the
        /// recorded coasts and orbits as well as a fall (owner ruling 2026-12-23).
        /// </summary>
        internal bool TurnsWithGround => PathTurn != null;

        /// <summary>How such a loop turns at each body; null for every other. Set once, by
        /// GhostPlaybackLogic.ResolveLoopTurnBackBodies.</summary>
        internal LoopPathTurn PathTurn { get; set; }

        private LoopTurnBackBodies asRecorded;

        /// <summary>The same set for a launch that is flown where it was recorded, on a schedule that turns the paths of others
        /// (<see cref="LaunchTimings.TurnsItsPathAt"/>).</summary>
        internal LoopTurnBackBodies AsRecorded
        {
            get
            {
                if (PathTurn == null)
                    return this;
                if (asRecorded != null)
                    return asRecorded;
                asRecorded = new LoopTurnBackBodies(surfaceCoupled, memberIds, memberSections)
                {
                    DrawnInSpace = DrawnInSpace,
                    ConicsTurnFromUT = ConicsTurnFromUT,
                };
                if (drawnWith != null)
                {
                    asRecorded.drawnWith = new Dictionary<string, LoopTurnBackBodies>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, LoopTurnBackBodies> entry in drawnWith)
                        asRecorded.drawnWith[entry.Key] = ReferenceEquals(entry.Value, this) ? asRecorded : entry.Value;
                }
                return asRecorded;
            }
        }

        /// <summary>
        /// True for a loop whose every part is drawn where it stood in space, turned as a whole (a tour,
        /// <c>Reaim.TourLaunch</c>): a part tied to the ground is flown when the turned ground is back under it, so the
        /// recorded ground is met by the same rule and no body is an exception. Set once, like
        /// <see cref="TurnsWithGround"/>.
        /// </summary>
        internal bool DrawnInSpace { get; set; }
        /// <summary>The recorded instant from which the drawn member's conics turn with the ground (its
        /// way down after changed laps, <see cref="LandingAfterLaps"/>); null for none. Set once,
        /// like <see cref="TurnsWithGround"/>.</summary>
        internal double? ConicsTurnFromUT { get; set; }

        /// <summary>
        /// True when a body-fixed stretch on <paramref name="bodyName"/> is turned back in a
        /// loop: the set never lands on it nor flies through its air, or it is
        /// <see cref="DrawnInSpace"/>. A null or empty name is never orbit-only. Pure.
        /// </summary>
        internal bool IsOrbitOnly(string bodyName)
        {
            return !TurnsWithGround && !string.IsNullOrEmpty(bodyName)
                && (DrawnInSpace || !surfaceCoupled.Contains(bodyName));
        }

        // Recording id -> the turn-back bodies that recording is drawn with: every member of this
        // set maps to this set; every anchor a member's Relative section names (and the members of
        // that anchor's own set) maps to the set it replays in, or to null when it is not drawn on
        // a loop clock; and a live station the loop is timed to meet (LoopTurnBack.LiveAnchorKey)
        // maps to this set. Filled once by GhostPlaybackLogic.ResolveLoopTurnBackBodies after the build.
        private Dictionary<string, LoopTurnBackBodies> drawnWith;

        /// <summary>Installs the recording id -> drawn-with map (build time only).</summary>
        internal void SetDrawnWith(Dictionary<string, LoopTurnBackBodies> map)
        {
            drawnWith = map;
        }

        /// <summary>Adds every entry of this set's drawn-with map that
        /// <paramref name="map"/> lacks (build time only): a pose composed through a Relative
        /// anchor names the recording below it, which the anchor's own set has resolved.</summary>
        internal void CopyDrawnWithInto(Dictionary<string, LoopTurnBackBodies> map)
        {
            if (drawnWith == null || map == null || ReferenceEquals(drawnWith, map))
                return;
            foreach (KeyValuePair<string, LoopTurnBackBodies> entry in drawnWith)
                if (!map.ContainsKey(entry.Key))
                    map[entry.Key] = entry.Value;
        }

        /// <summary>The member recording ids of this set (build order).</summary>
        internal IReadOnlyList<string> MemberIds => memberIds;

        /// <summary>
        /// The turn-back bodies <paramref name="recordingId"/> is drawn with, as this set knows
        /// it: this set for a member, the anchor's own set for an anchor drawn on a loop clock,
        /// null for a recording drawn on the live clock or one this set never names. This set for any on one that is
        /// <see cref="DrawnInSpace"/>. Pure.
        /// </summary>
        internal LoopTurnBackBodies DrawnBodiesFor(string recordingId)
        {
            // Every launch is flown whole, so what was recorded beside another ship goes with this one's own path.
            if (DrawnInSpace)
                return this;
            if (string.IsNullOrEmpty(recordingId))
                return null;
            if (drawnWith != null)
                return drawnWith.TryGetValue(recordingId, out LoopTurnBackBodies bodies) ? bodies : null;
            for (int k = 0; k < memberIds.Length; k++)
                if (string.Equals(memberIds[k], recordingId, StringComparison.Ordinal))
                    return this;
            return null;
        }

        // Farther down than a kerbal beside a lander beside a mother ship nobody is recorded.
        private const int MaxAnchorSteps = 8;

        /// <summary>
        /// True when this loop draws <paramref name="recordingId"/>, a member or an anchor it knows, at the recorded
        /// <paramref name="ut"/> on an orbit round <paramref name="bodyName"/> that stays where it was in space, or beside
        /// another ship that is on one, while its samples there go with the ground. An orbit with points beside it goes
        /// where they are drawn, and one on a path that turns whole goes with that.
        /// </summary>
        internal bool RidesAnOrbitLeftInSpace(string recordingId, string bodyName, double ut)
        {
            if (!(ut >= ridesFromUT && ut < ridesUntilUT && string.Equals(ridesId, recordingId, StringComparison.Ordinal)
                    && string.Equals(ridesBody, bodyName, StringComparison.Ordinal)))
            {
                (ridesId, ridesBody, ridesFromUT, ridesUntilUT) = (recordingId, bodyName, double.NegativeInfinity, double.PositiveInfinity);
                rides = FindOrbitLeftInSpace(recordingId, bodyName, ut, ref ridesFromUT, ref ridesUntilUT);
            }
            return rides;
        }

        // The last answer and the recorded stretch it holds for: a map line asks for every sample in every frame.
        private string ridesId, ridesBody;
        private double ridesFromUT = double.NaN, ridesUntilUT = double.NaN;
        private bool rides;

        private bool FindOrbitLeftInSpace(string recordingId, string bodyName, double ut, ref double fromUT, ref double untilUT)
        {
            LoopTurnBackBodies set = this;
            for (int step = 0; step < MaxAnchorSteps; step++)
            {
                set = set.DrawnBodiesFor(recordingId);
                int member = set == null || set.TurnsWithGround || set.IsOrbitOnly(bodyName) ? -1 : Array.IndexOf(set.memberIds, recordingId);
                if (member < 0 || member >= set.memberSections.Length)
                    return false;
                var sections = set.memberSections[member] as List<TrackSection>;
                int at = TrajectoryMath.FindTrackSectionForUT(sections, ut);
                if (at < 0)
                {
                    fromUT = untilUT = double.NaN;
                    return false;
                }
                TrackSection section = sections[at];
                fromUT = Math.Max(fromUT, section.startUT);
                untilUT = Math.Min(untilUT, section.endUT);
                if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    if (section.frames?.Count > 0)
                        return false;
                    if (!(TrajectoryMath.FindOrbitSegment(section.checkpoints, ut) is OrbitSegment orbit))
                    {
                        fromUT = untilUT = double.NaN;
                        return false;
                    }
                    fromUT = Math.Max(fromUT, orbit.startUT);
                    untilUT = Math.Min(untilUT, orbit.endUT);
                    return string.Equals(orbit.bodyName, bodyName, StringComparison.Ordinal)
                        && !(orbit.startUT >= set.ConicsTurnFromUT);
                }
                if (section.referenceFrame != ReferenceFrame.Relative || string.IsNullOrEmpty(section.anchorRecordingId))
                    return false;
                recordingId = section.anchorRecordingId;
            }
            return false;
        }

        private Dictionary<(string, string, string), string> logKeys;

        /// <summary>The composed rate-limit key of one turn-back log triple (cached).</summary>
        internal string LogKey(string surface, string recordingId, string bodyName)
        {
            var k = (surface, recordingId, bodyName);
            if (logKeys == null)
                logKeys = new Dictionary<(string, string, string), string>();
            if (!logKeys.TryGetValue(k, out string key))
            {
                key = ParsekLog.ComposeKey("Playback", "loop-turn-back|" + (surface ?? "?")
                    + "|" + (recordingId ?? "(none)") + "|" + (bodyName ?? "(none)"));
                logKeys[k] = key;
            }
            return key;
        }

        /// <summary>A re-aim window carries no sections, and a turned later piece may carry
        /// turned copies of them; the recorded data of both is the wrapped recording's (its id and
        /// section list are what the set was built from). What is drawn past the end of a recording
        /// (<see cref="Recording.Tail"/>) was not recorded either. Pure.</summary>
        internal static IPlaybackTrajectory Unwrap(IPlaybackTrajectory traj)
        {
            IPlaybackTrajectory recorded = Parsek.Reaim.ReaimedTrajectory.UnwrapRecorded(traj);
            return recorded is Recording rec ? rec.Flown : recorded;
        }

        /// <summary>
        /// True when this set was built from the same member trajectories (ids and section
        /// lists) <paramref name="members"/> names now, so a cached answer is still good. Pure.
        /// </summary>
        internal bool Matches(IReadOnlyList<int> members, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            if (members == null || trajectories == null || members.Count != memberIds.Length)
                return false;
            for (int k = 0; k < members.Count; k++)
            {
                int idx = members[k];
                if (idx < 0 || idx >= trajectories.Count)
                    return false;
                IPlaybackTrajectory t = Unwrap(trajectories[idx]);
                if (t == null
                    || !string.Equals(t.RecordingId, memberIds[k], StringComparison.Ordinal)
                    || !ReferenceEquals(t.TrackSections, memberSections[k]))
                    return false;
            }
            return true;
        }
    }

    /// <summary>
    /// A loop placement's turn-back inputs: the replay offset (live UT minus the drawn UT,
    /// 0 outside a loop) and the replay set's surface-coupled bodies (null outside a loop).
    /// <c>default</c> turns nothing back.
    /// </summary>
    internal struct LoopTurnBack
    {
        public double ReplayOffsetSeconds;
        public LoopTurnBackBodies Bodies;
        /// <summary>The phasing knob's shift (seconds) of the placement: how much later than
        /// recorded a retimed coast (extra laps, a cut) makes it, the flight engine's
        /// GhostPlaybackState.bodyFixedShiftSeconds; the launch cut's of a re-aimed loop
        /// (<see cref="LaunchCutClock"/>) is one. 0 without a retimed coast.</summary>
        public double KnobShiftSeconds;
        /// <summary>The station ladder's start station of the placement's carrier (unset for
        /// every other placement): a Relative section anchored to it is drawn where the
        /// recording had the station, not where the live one is (<see cref="StartStationPhase"/>).</summary>
        public StartStationPhase StartStation;
        /// <summary>The coast lead of the placement (seconds flown since a direct hop's hold
        /// began, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds; 0 for every other
        /// placement): an orbit is read at the drawn UT plus it, everything else at the drawn UT.</summary>
        public double CoastLeadSeconds;
        /// <summary>The circling orbit the placement is carried round while the clock stands
        /// (GhostPlaybackLogic.TryGetCirclingOrbit); null for every other placement. Its coast lead is
        /// then 0: the member is drawn where it was recorded and carried from there.</summary>
        public LoopCircling Circling;
        /// <summary>True once the launch has begun to circle away from its start station
        /// (GhostPlaybackLogic.HasCircledAwayFromStation), and past an arrival timed for a moon
        /// (<see cref="WithLaunchTurn"/>): a Relative section is placed from its
        /// body-fixed shadow, turned like an Absolute one.</summary>
        public bool ShadowSections;
        /// <summary>True when every conic of the replay turns with the planet
        /// (<see cref="LoopTurnBackBodies.TurnsWithGround"/>).</summary>
        public bool TurnsWithGround => PathTurn != null;
        /// <summary>How the replay's path turns at each body (<see cref="LoopTurnBackBodies.PathTurn"/>).</summary>
        public LoopPathTurn PathTurn;
        /// <summary>The launch, when it waits on the way or its <see cref="PathTurn"/> changes there; the default
        /// for every other one.</summary>
        internal LoopPathTurn.Wait PathWait;
        /// <summary>True on a launch of a tour (<see cref="LoopTurnBackBodies.DrawnInSpace"/>): its conics are drawn in
        /// space, turned with their part of the flight (<see cref="InSpace"/>), and never with the ground.</summary>
        public bool ConicsTurned { get => conicsTurned || (Bodies != null && Bodies.DrawnInSpace); set => conicsTurned = value; }
        private bool conicsTurned;
        /// <summary><see cref="LoopTurnBackBodies.ConicsTurnFromUT"/> of the placement.</summary>
        public double? ConicsTurnFromUT;
        /// <summary>The bodies whose conics the placement's trajectory hands out already turned (a
        /// turned later piece of a re-aimed arrival), or that stay where they stand in space (the moon a
        /// ground launch waits round); none for every other placement.</summary>
        public TurnedBodies TurnedConicBodies;
        /// <summary>The window's turn at the drawn time (<see cref="LaunchCutClock.TurnAt"/>): a moon
        /// launch's up to the planet's edge, an orbit arrival's from the target's edge on; null for every
        /// other placement.</summary>
        public LaunchSideTurn LaunchTurn { get; private set; }
        private LaunchCutClock launchClock;
        /// <summary>The recorded instant being drawn: how the ground stood under the sample, which a
        /// <see cref="LaunchTurn"/> that tilts depends on, and whether a <see cref="PathTurn"/> has begun.</summary>
        internal double DrawnUT { get; private set; }

        /// <summary>The live time of a placement <see cref="WithLaunchTurn"/> was asked for.</summary>
        internal double LiveUT => DrawnUT + ReplayOffsetSeconds;

        /// <summary>This placement with the window's turn <paramref name="clock"/> has at the drawn recorded
        /// time. Pure.</summary>
        internal LoopTurnBack WithLaunchTurn(LaunchCutClock clock, double drawnUT)
        {
            LoopTurnBack turned = this;
            turned.LaunchTurn = clock?.TurnAt(drawnUT);
            turned.launchClock = clock;
            // A later piece turned to a parked ship hands out its samples at the target turned already.
            if (turned.LaunchTurn != null && turned.LaunchTurn.PiecesTurnTheirSamples
                && turned.LaunchTurn.IsAt(TurnedConicBodies.Planet))
                turned.LaunchTurn = null;
            // An arrival timed for a moon has its later pieces read over the ground
            // (OrbitArrivalTurn.ReadRelativeOverTheGround), so their body-fixed shadows are the ship's own path.
            if (turned.LaunchTurn != null && turned.LaunchTurn.IsArrival && !turned.LaunchTurn.PiecesTurnTheirSamples)
                turned.ShadowSections = true;
            turned.DrawnUT = drawnUT;
            return turned;
        }

        /// <summary>This placement for a line of the same launch flown at <paramref name="recordedUT"/>, seen while
        /// the ship is somewhere else: the ship is late by its waits on what follows them, and not on what came
        /// before. The placement itself for a launch that does not wait. Pure.</summary>
        internal LoopTurnBack For(double recordedUT)
        {
            if (double.IsNaN(recordedUT))
                return this;
            if (PathTurn == null || PathWait.Launch == null)
            {
                LoopTurnBack leg = this;
                leg.LaunchTurn = LaunchTurn?.At(recordedUT);
                return leg;
            }
            double flown = PathWait.Launch.LateAt(recordedUT);
            LoopTurnBack line = this;
            line.ReplayOffsetSeconds += flown - PathWait.FlownSeconds;
            line.KnobShiftSeconds = PathWait.Launch.KnobSeconds(PathTurn, recordedUT, line.ReplayOffsetSeconds);
            line.PathWait.FlownSeconds = flown;
            line.DrawnUT = recordedUT;
            return line;
        }

        // An orbit that begins where the launch changes is flown after the change.
        private const double IntoOrbitSeconds = 1e-3;

        /// <summary><see cref="For(double)"/> of an orbit, which is flown just after the instant it begins at: the
        /// second piece of a coast that is flown longer turns with where it goes to. Pure.</summary>
        internal LoopTurnBack For(in OrbitSegment segment)
            => For(Math.Min(segment.startUT + IntoOrbitSeconds, 0.5 * (segment.startUT + segment.endUT)));

        /// <summary>A recorded orbit as the launch flies it at the drawn time: turned with its part of a tour, as
        /// recorded on every other placement. Pure.</summary>
        internal OrbitSegment InSpace(OrbitSegment recorded)
            => ConicsTurned && LaunchTurn != null && !LaunchTurn.Stands ? LaunchTurn.WholeOn(recorded.bodyName).Turn(recorded) : recorded;

        /// <summary>The UT an orbit is read at for a placement drawn at <paramref name="drawnUT"/>. Pure.</summary>
        internal double OrbitUT(double drawnUT) => drawnUT + CoastLeadSeconds;

        /// <summary><paramref name="drawnUT"/> is asked for by a flight whose turn changes on the way: left out, all
        /// of it reads as on the part at the moon (<see cref="LoopPathTurn.Between"/>).</summary>
        internal LoopTurnBack(double replayOffsetSeconds, LoopTurnBackBodies bodies, double drawnUT = double.NaN)
        {
            ReplayOffsetSeconds = replayOffsetSeconds;
            DrawnUT = drawnUT;
            Bodies = bodies;
            PathTurn = bodies?.PathTurn;
            ConicsTurnFromUT = bodies?.ConicsTurnFromUT;
        }

        /// <summary>How the orbit <paramref name="segment"/> turns with the planet: as the path of a loop
        /// that turns whole does, with the ground on a way down after changed laps, null for every other
        /// orbit. Pure.</summary>
        // At its very end the ship is on it still, where the turn may have changed for what comes after. An orbit flown on past
        // its recorded end (OrbitAcrossShortHole) is flown over the ground there, like the samples it goes over into.
        internal LoopPathTurn ConicTurn(in OrbitSegment segment)
            => PathTurn?.At(DrawnUT > segment.startUT && DrawnUT <= segment.endUT
                ? Math.Max(segment.startUT, Math.Min(DrawnUT, segment.endUT - 2.0 * LoopPathTurn.JustBeforeSeconds)) : segment.startUT) ?? (segment.startUT >= ConicsTurnFromUT || (DrawnUT >= ConicsTurnFromUT && DrawnUT < segment.endUT) ? LoopPathTurn.WithGround : null);

        /// <summary>
        /// This placement for the orbits on both sides of a leg that begins at <paramref name="legStartUT"/>:
        /// on a way down that turns with the ground the orbit before the leg (from
        /// <paramref name="beforeStartUT"/>) turns too. The ship left that orbit where the wait ended, over
        /// the place the leg was flown from, not where the recording left it. Pure.
        /// </summary>
        internal LoopTurnBack ForSeamsOf(double legStartUT, double beforeStartUT)
        {
            LoopTurnBack seams = this;
            if (legStartUT >= ConicsTurnFromUT && beforeStartUT < ConicsTurnFromUT)
                seams.ConicsTurnFromUT = beforeStartUT;
            return seams;
        }

        /// <summary>
        /// True for a leg from <paramref name="legStartUT"/> on that is not flown from where the orbit before it (from
        /// <paramref name="beforeStartUT"/>) is drawn: the path turns otherwise from the wait between the two on. The ship
        /// leaves that orbit at another place than the recorded one, or beside it (<see cref="WayDownCoast"/>), so only
        /// the orbit after the leg says where it is. Pure.
        /// </summary>
        internal bool LeavesTheOrbitBefore(double legStartUT, double beforeStartUT)
            => (legStartUT >= ConicsTurnFromUT && beforeStartUT < ConicsTurnFromUT)
                || (PathTurn != null && PathTurn.IndexAt(beforeStartUT) != PathTurn.IndexAt(legStartUT));

        // Composed once per pid: the positioner asks every frame.
        private static readonly Dictionary<uint, string> liveAnchorKeys = new Dictionary<uint, string>();

        /// <summary>The drawn-with map key of a live anchor vessel that has no recording.</summary>
        internal static string LiveAnchorKey(uint vesselPid)
        {
            if (!liveAnchorKeys.TryGetValue(vesselPid, out string key))
            {
                key = "pid:" + vesselPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                liveAnchorKeys[vesselPid] = key;
            }
            return key;
        }

        /// <summary>Below this replay offset no turn-back applies (float dust).</summary>
        internal const double MinSeconds = 1e-3;

        /// <summary>True for a finite offset of at least <see cref="MinSeconds"/>. Pure.</summary>
        internal static bool IsUsableOffset(double offsetSeconds)
        {
            return !double.IsNaN(offsetSeconds) && !double.IsInfinity(offsetSeconds)
                && Math.Abs(offsetSeconds) >= MinSeconds;
        }

        /// <summary>
        /// The longitude shift for an Absolute body-fixed point on <paramref name="bodyName"/>
        /// drawn by a loop: the whole replay offset when the body is orbit-only for the replay
        /// set, otherwise the phasing knob's shift (today's rule). The two never add: the knob
        /// shift is the part of the replay offset the knob moved past the schedule's
        /// rotation-aligned time (<c>knob = (live - launch) - (loopUT - spanStart)</c>, so
        /// <c>offset = live - loopUT = knob + (launch - spanStart)</c>). Identity (the knob
        /// shift) for a null set, an offset under <see cref="MinSeconds"/> or a body that is
        /// not orbit-only. Pure.
        /// </summary>
        internal static double ResolveShiftSeconds(
            string bodyName, double knobShiftSeconds, double loopReplayOffsetSeconds,
            LoopTurnBackBodies bodies, double drawnUT = double.NaN)
        {
            if (bodies == null || !IsUsableOffset(loopReplayOffsetSeconds))
                return knobShiftSeconds;
            return ShiftAt(bodies, bodyName, knobShiftSeconds, loopReplayOffsetSeconds, drawnUT);
        }

        private static double ShiftAt(
            LoopTurnBackBodies drawn, string bodyName, double knobShiftSeconds, double loopReplayOffsetSeconds, double drawnUT)
            => drawn.PathTurn != null
                ? knobShiftSeconds + drawn.PathTurn.At(drawnUT).SampleShiftSeconds(bodyName, loopReplayOffsetSeconds)
                : drawn.IsOrbitOnly(bodyName) ? loopReplayOffsetSeconds : knobShiftSeconds;

        /// <summary>True when some body-fixed point could be turned back. Pure.</summary>
        internal bool IsActive => Bodies != null && IsUsableOffset(ReplayOffsetSeconds);

        /// <summary>
        /// The turn of an Absolute body-fixed point on <paramref name="bodyName"/>: the longitude shift of
        /// <see cref="ResolveShiftSeconds"/> and the window's launch turn. Pure.
        /// </summary>
        internal BodyFixedTurn ShiftFor(string bodyName, double knobShiftSeconds)
            => WithLaunchSideTurn(ResolveShiftSeconds(bodyName, knobShiftSeconds, ReplayOffsetSeconds, Bodies, DrawnUT),
                Bodies, bodyName);

        // Only a sample turned back to its recorded place in space takes the window's turn: a body the
        // flight stood on has turned under it (LaunchSideTurn), but for a flight that has left it for a station.
        private BodyFixedTurn WithLaunchSideTurn(double shift, LoopTurnBackBodies drawn, string bodyName)
            => LaunchTurn?.Stands == true || launchClock?.IsLeftBehind(bodyName, DrawnUT) == true ? 0.0
                : LaunchTurn != null && drawn != null && IsUsableOffset(ReplayOffsetSeconds)
                && (drawn.IsOrbitOnly(bodyName) || LaunchTurn.LeavesTheGroundAtUT.HasValue)
                    ? new BodyFixedTurn(shift + LaunchTurn.ShiftSecondsFor(bodyName), LaunchTurn, DrawnUT, bodyName)
                    : shift;

        /// <summary>
        /// The longitude shift for a placement tied to recording <paramref name="anchorRecordingId"/>
        /// on <paramref name="bodyName"/> (a Relative section's body-fixed shadow or primary, whose
        /// anchor is that recording; or the body-fixed points of that recording an anchor pose
        /// reads): the whole replay offset when that recording is drawn turned (it replays on a loop
        /// clock and <paramref name="bodyName"/> is orbit-only for ITS replay set), otherwise
        /// <paramref name="knobShiftSeconds"/>. A placement follows the anchor as drawn: an anchor on
        /// the live clock, a live loop anchor (no recording id) or an unknown id is never turned,
        /// except the live station the loop is timed to meet: it stands where the recording had it
        /// in space, so the stretch beside it turns with the ship's own orbit
        /// (GhostPlaybackLogic.TurnBackAnchorKey). Pure.
        /// </summary>
        internal static double ResolveAnchoredShiftSeconds(
            string anchorRecordingId, string bodyName, double knobShiftSeconds,
            double loopReplayOffsetSeconds, LoopTurnBackBodies bodies, double drawnUT = double.NaN)
        {
            if (bodies == null || !IsUsableOffset(loopReplayOffsetSeconds))
                return knobShiftSeconds;
            LoopTurnBackBodies drawn = bodies.DrawnBodiesFor(anchorRecordingId);
            return drawn != null ? ShiftAt(drawn, bodyName, knobShiftSeconds, loopReplayOffsetSeconds, drawnUT) : knobShiftSeconds;
        }

        /// <summary>
        /// The turn with the body that makes a circling orbit leave the place the ship is drawn at when
        /// the clock stops: the ship's body-fixed samples are drawn <see cref="BodyFixedShiftFor"/> back
        /// from the ground's turn, an orbit the whole replay offset. None where the samples are drawn as
        /// they stood in space; one value for the whole wait, since shift and offset grow by the same
        /// seconds. None for an orbit that is where it is flown already. Pure.
        /// </summary>
        internal BodyFixedTurn CirclingOrbitTurn(LoopCircling circling)
        {
            if (!IsActive || circling.InSpace)
                return default(BodyFixedTurn);
            BodyFixedTurn samples = BodyFixedShiftFor(circling.Orbit.bodyName);
            return samples.WithSeconds(samples.Seconds - ReplayOffsetSeconds);
        }

        /// <summary><see cref="ResolveAnchoredShiftSeconds"/> over this turn-back, for a sample recorded at
        /// <paramref name="sampleUT"/> (left out: the instant being drawn). Beside an anchor on an orbit that stays in
        /// space where the ground turns on, it goes back by the whole replay offset: over its ground it would be left
        /// there while the anchor flies on.</summary>
        internal BodyFixedTurn AnchoredShiftFor(
            string anchorRecordingId, string bodyName, double knobShiftSeconds, double sampleUT = double.NaN)
        {
            if (ShadowSections)
                return ShiftFor(bodyName, knobShiftSeconds);
            if (IsActive && !ConicsTurned && !HandsOutTurned(bodyName) && Bodies.RidesAnOrbitLeftInSpace(
                    anchorRecordingId, bodyName, double.IsNaN(sampleUT) ? DrawnUT : sampleUT))
                return ReplayOffsetSeconds;
            double shift = ResolveAnchoredShiftSeconds(
                anchorRecordingId, bodyName, knobShiftSeconds, ReplayOffsetSeconds, Bodies, DrawnUT);
            return LaunchTurn == null && launchClock == null
                ? shift : WithLaunchSideTurn(shift, Bodies?.DrawnBodiesFor(anchorRecordingId), bodyName);
        }

        /// <summary><see cref="ShiftFor(string, double)"/> with this placement's own
        /// <see cref="KnobShiftSeconds"/>. Pure.</summary>
        internal BodyFixedTurn BodyFixedShiftFor(string bodyName) => ShiftFor(bodyName, KnobShiftSeconds);

        /// <summary><paramref name="shift"/> for a sample of <paramref name="bodyName"/> read from the recording itself,
        /// not from the trajectory of the launch, which hands it out turned into a station's orbit
        /// (<see cref="TurnedBodies.Tilts"/>). Pure.</summary>
        internal BodyFixedTurn AsHandedOut(BodyFixedTurn shift, string bodyName)
            => bodyName != null && TurnedConicBodies.Tilts != null && TurnedConicBodies.Tilts.TryGetValue(bodyName, out ITiltedTurn tilt)
                ? new BodyFixedTurn(shift.Seconds, tilt, DrawnUT, bodyName) : shift;

        /// <summary>True for a body whose orbits the trajectory of this launch hands out turned already. Pure.</summary>
        internal bool HandsOutTurned(string bodyName)
            => !TurnedConicBodies.IsNone
                && (LaunchTurn != null && !LaunchTurn.IsArrival // a turned launch piece hands out both its bodies' turned
                    || TurnedConicBodies.Covers(bodyName));

        /// <summary>How far, in radians round the body, <see cref="StandsWhereItWasInSpace"/> lets a sample stand
        /// from its recorded place: 2% of the distance from the body's centre, 6 km in a low orbit round Duna.</summary>
        internal const double MaxOffOrbitRadians = 0.02;

        /// <summary>
        /// True when a body-fixed sample on <paramref name="bodyName"/> is drawn where the ship was in space when it
        /// was recorded, so it joins an orbit drawn as recorded: the body is orbit-only for the replay set, or its
        /// ground stands as it did then. Elsewhere the sample goes with the ground and the orbit does not. Pure.
        /// </summary>
        internal bool StandsWhereItWasInSpace(string bodyName, double rotationPeriod, double knobShiftSeconds)
        {
            if (!IsActive || double.IsInfinity(rotationPeriod))
                return true;
            double off = Math.IEEERemainder(
                ReplayOffsetSeconds - ResolveShiftSeconds(bodyName, knobShiftSeconds, ReplayOffsetSeconds, Bodies, DrawnUT), rotationPeriod);
            return Math.Abs(off / rotationPeriod) * 2.0 * Math.PI <= MaxOffOrbitRadians;
        }

        /// <summary><see cref="AnchoredShiftFor"/> with this placement's own
        /// <see cref="KnobShiftSeconds"/>.</summary>
        internal BodyFixedTurn AnchoredBodyFixedShiftFor(string anchorRecordingId, string bodyName, double sampleUT = double.NaN)
            => AnchoredShiftFor(anchorRecordingId, bodyName, KnobShiftSeconds, sampleUT);
    }

    /// <summary>
    /// A station ladder's start station as the route reads it (docs/dev/plans/plan-route-destination-lock.md
    /// 4.3): its pid, its period and its live phase bias (how far the live station is ahead of
    /// the recording, seconds of its travel), so the live station at <c>u</c> stands where the
    /// recording had it at <c>u + Bias</c> (mod the period). The route's docking ship is drawn
    /// in-tree relative to that station's recording, and the live-launch-matched anchor bind
    /// draws it against the live station; on a launch where the live station is not at its
    /// recorded phase (rung 4, or a TimingOnly skew) the bind must read the live station
    /// <see cref="LeadSeconds"/> ahead, where the recording had it at the drawn UT, or the ship
    /// docks beside the start station instead of at the destination (LSD-7's 357 km).
    /// <c>default</c> (no pid) leaves every placement as it was.
    /// </summary>
    internal struct StartStationPhase
    {
        public uint Pid;
        public double BiasSeconds;
        public double PeriodSeconds;

        internal StartStationPhase(uint pid, double biasSeconds, double periodSeconds)
        {
            Pid = pid;
            BiasSeconds = biasSeconds;
            PeriodSeconds = periodSeconds;
        }

        /// <summary>True for a pid, a finite bias and a positive finite period. Pure.</summary>
        internal bool IsSet => Pid != 0u
            && !double.IsNaN(BiasSeconds) && !double.IsInfinity(BiasSeconds)
            && !double.IsNaN(PeriodSeconds) && !double.IsInfinity(PeriodSeconds) && PeriodSeconds > 0.0;

        /// <summary>
        /// How far ahead of <paramref name="liveUT"/> the live start station stands where the
        /// recording had it at <paramref name="recordedUT"/>: <c>recordedUT - Bias - liveUT</c>
        /// wrapped into (-T/2, T/2]. 0 when unset or a time is not finite. Pure.
        /// </summary>
        internal double LeadSeconds(double recordedUT, double liveUT)
        {
            if (!IsSet || double.IsNaN(recordedUT) || double.IsInfinity(recordedUT)
                || double.IsNaN(liveUT) || double.IsInfinity(liveUT))
                return 0.0;
            double m = (recordedUT - BiasSeconds - liveUT) % PeriodSeconds;
            if (m < 0.0)
                m += PeriodSeconds;
            if (m > 0.5 * PeriodSeconds)
                m -= PeriodSeconds;
            return m;
        }
    }

    /// <summary>
    /// Per-consumer cache of <see cref="LoopTurnBackBodies"/> by committed index, so a
    /// per-frame loop placement reads a dictionary instead of walking sections; read through
    /// <c>GhostPlaybackLogic.ResolveLoopTurnBackBodies</c>, which owns the replay-set rule.
    /// The loop-synced children map is rebuilt once per <see cref="BeginFrame"/> on the first
    /// read. Cleared when the unit set or the list changes. Not thread-safe (main thread).
    /// </summary>
    internal sealed class LoopTurnBackBodiesCache
    {
        private IReadOnlyList<IPlaybackTrajectory> source;
        private int sourceCount = -1;
        private object sourceUnits;
        private bool childrenStale = true;
        private readonly Dictionary<int, LoopTurnBackBodies> byIndex = new Dictionary<int, LoopTurnBackBodies>();
        private readonly Dictionary<int, List<int>> childrenByParent = new Dictionary<int, List<int>>();
        private readonly List<int> scratch = new List<int>();
        private readonly Dictionary<string, int> indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        private bool indexByIdStale = true;

        /// <summary>The replay-set scratch list the resolver fills.</summary>
        internal List<int> Scratch => scratch;

        /// <summary>Marks the loop-synced children map stale (once per playback frame).</summary>
        internal void BeginFrame()
        {
            childrenStale = true;
        }

        /// <summary>Clears every entry when the list (reference or count) or the unit set
        /// (reference) differs from the last read.</summary>
        internal void Validate(IReadOnlyList<IPlaybackTrajectory> trajectories, object units)
        {
            if (!ReferenceEquals(trajectories, source) || (trajectories?.Count ?? -1) != sourceCount
                || !ReferenceEquals(units, sourceUnits))
            {
                byIndex.Clear();
                source = trajectories;
                sourceCount = trajectories?.Count ?? -1;
                sourceUnits = units;
                childrenStale = true;
                indexByIdStale = true;
            }
        }

        /// <summary>
        /// The index of the recording <paramref name="recordingId"/> in
        /// <paramref name="trajectories"/> (a re-aim window reads its inner recording's id), or
        /// -1. The id map is rebuilt after <see cref="Validate"/> changed the source, and on a
        /// stale hit.
        /// </summary>
        internal int IndexOfRecording(string recordingId, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            if (string.IsNullOrEmpty(recordingId) || trajectories == null)
                return -1;
            if (!indexByIdStale && indexById.TryGetValue(recordingId, out int hit)
                && hit >= 0 && hit < trajectories.Count
                && string.Equals(LoopTurnBackBodies.Unwrap(trajectories[hit])?.RecordingId, recordingId,
                    StringComparison.Ordinal))
                return hit;
            if (!indexByIdStale && !indexById.ContainsKey(recordingId))
                return -1;
            indexById.Clear();
            for (int j = 0; j < trajectories.Count; j++)
            {
                string id = LoopTurnBackBodies.Unwrap(trajectories[j])?.RecordingId;
                if (!string.IsNullOrEmpty(id) && !indexById.ContainsKey(id))
                    indexById[id] = j;
            }
            indexByIdStale = false;
            return indexById.TryGetValue(recordingId, out int found) ? found : -1;
        }

        /// <summary>Parent index -> the indices whose LoopSyncParentIdx names it, rebuilt on
        /// the first read after <see cref="BeginFrame"/>.</summary>
        internal Dictionary<int, List<int>> ChildrenByParent(IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            if (childrenStale && trajectories != null)
            {
                RebuildChildren(trajectories);
                childrenStale = false;
            }
            return childrenByParent;
        }

        internal bool TryGet(int index, out LoopTurnBackBodies bodies) => byIndex.TryGetValue(index, out bodies);

        internal void Store(int index, LoopTurnBackBodies bodies) => byIndex[index] = bodies;

        private void RebuildChildren(IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            foreach (var list in childrenByParent.Values)
                list.Clear();
            for (int j = 0; j < trajectories.Count; j++)
            {
                IPlaybackTrajectory t = trajectories[j];
                int parent = t != null ? t.LoopSyncParentIdx : -1;
                if (parent < 0 || parent >= trajectories.Count)
                    continue;
                if (!childrenByParent.TryGetValue(parent, out List<int> children))
                {
                    children = new List<int>();
                    childrenByParent[parent] = children;
                }
                children.Add(j);
            }
        }

        internal void Clear()
        {
            byIndex.Clear();
            childrenByParent.Clear();
            source = null;
            sourceCount = -1;
            sourceUnits = null;
            childrenStale = true;
            indexById.Clear();
            indexByIdStale = true;
        }
    }
}
