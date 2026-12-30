using System.Collections.Generic;
using UnityEngine;

namespace Parsek.Reaim
{
    // Per-window IPlaybackTrajectory adapter for a re-aimed ghost (docs/dev/plans/
    // reaim-interplanetary-transfers.md, Phase 3). Wraps the recording and presents the
    // ReaimSegmentAssembler's per-window absolute-UT OrbitSegment list in place of the recorded
    // trajectory, delegating identity / visual / loop-config to the wrapped recording so the ghost
    // still looks like the recorded vessel.
    //
    // EAGER (review C3): the assembled segment list is computed ONCE by the caller for the window and
    // passed to the constructor; the OrbitSegments getter is a pure field return. No Lambert /
    // CalculatePatch ever runs inside a getter (those are on the per-frame hot path).
    //
    // Render contract: the re-aim ghost renders its TRAJECTORY from OrbitSegments. Points and
    // TrackSections stay EMPTY because the recorded per-frame samples for the heliocentric leg trace the
    // PRE-re-aim path (aimed at the target's ORIGINAL position); the synthesized OrbitSegment replaces that
    // phase.
    //
    // LAUNCH SIDE (todo REAIM-LOOP-CLIMB-NOT-IN-WINDOW): up to the recorded SOI exit a window flies what
    // was recorded, on the recorded clock, so where no assembled segment covers the UT (the climb from the
    // pad, the burns between the parking orbits) it is drawn from the wrapped recording itself
    // (DrawnSourceAt), as every reader of that UT must be. A window whose launch side turns keeps this:
    // the clock launches when the planet stands psiD further round, so a recorded latitude and longitude
    // is on the turned path as it stands.
    //
    // PartEvents ARE delegated (this was the review-M1 concern, now obsolete): the assembled segments are
    // placed on the RECORDED-span clock - ReaimSegmentAssembler.ShiftInTime shifts the transfer epoch into
    // recorded time so it lines up with the recorded escape/capture legs - so a recorded-UT engine/staging
    // event resolves coherently against the right span. And the ghost MUST see the real engine events: the
    // engine-FX/audio orphan auto-start fires whenever a recording reports ZERO engine events (assuming a
    // debris booster firing continuously), so empty PartEvents made it misfire on the MAIN ship and loop
    // every engine through the coast (the "engine sounds on the transfer segment" playtest bug).
    //
    // ONE EXCEPTION - the parking-departure F2 capture re-time (review FIX #2): when the F2 path shifts the
    // capture leg EARLIER (the Hohmann tof is shorter than the recorded tof), the resolver re-times the
    // in-capture PartEvents (ut >= RecordedArrivalUT) by the SAME shift via ReaimSegmentAssembler
    // .ShiftCapturePartEvents and passes them through the (inner, segments, retimedPartEvents) overload, so a
    // capture-phase event still aligns with the shifted capture OrbitSegment. PRE-capture events
    // (transfer / launch / park) are unchanged. Direct transfers + non-shifted windows pass null and keep the
    // plain delegated list (byte-identical). FlagEvents stay empty (a surface-planted flag is not part of the
    // transfer replay).
    //
    // LANDING-TURN SECTIONS (todo REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS): on a window whose landing
    // turn engaged, the member's recorded Absolute sections on the target body from the recorded SOI
    // arrival on are the turned path as they stand: the clock waits psi / 360 of a target day, so a
    // recorded lat / lon / alt placed at today's rotation lands where the turned conics go (the rule the
    // landing riders use). The window names them through TryFindLandingTurnSection (indices into the
    // wrapped recording's own TrackSections) so the flight positioner can place the ghost where no
    // assembled segment covers the UT; Points and TrackSections stay EMPTY (the loop turn-back unwrap and
    // the map chain assembler read that). A window that turned an arrival which stays in orbit names its
    // own the same way (todo REAIM-MAP-LEG-TURN-LEFTOVERS): nothing waits there, so those samples take the
    // window's turn from the loop turn-back (LaunchCutClock.ArrivalTurn). A flight aimed from its burn round
    // the Sun (KeptFirstLeg) names its own although its arrival did not turn: it never re-times the capture.
    // Every other window whose arrival did not turn names those of every body but the one its path round the Sun
    // goes round, and is placed on them where the ground stands as recorded or the flight only goes round the body
    // (SamplesJoinRecordedOrbits). A window with a re-timed capture or a re-stitched arrival names none.
    //
    // ATTITUDE: such a window also names its recorded attitude (AttitudeWindowOf). The coast attitude plan
    // reads which end leads, and how the ship is held through the samples the window does not draw (the
    // burn round the Sun, a course correction), from the recording: a ship held as recorded against its
    // path is right on the turned and the solved orbits too.
    //
    // TOUR (docs/dev/plans/plan-slingshot-missions.md): a launch of a flight past several planets has more than
    // one such stretch. Its window names the recorded stretches flown near a planet (LaunchCutClock.TurnAt)
    // where a launch side names one; between them it has the aimed arcs alone. Those stretches are drawn from the
    // recording with the launch's own orbits (asFlown), so what a replay reads across the two, such as a stage that
    // goes from its last sample over to its predicted fall, joins up.
    internal sealed class ReaimedTrajectory : IPlaybackTrajectory, IBorrowedPayloadStart
    {
        // Written once more by WithLeave alone, on a copy nobody has seen yet.
        private IPlaybackTrajectory inner;
        private List<OrbitSegment> segments;
        private readonly List<PartEvent> partEventsOverride; // re-timed in-capture events (FIX #2), or null => delegate
        private readonly double arrivalTurnDeg;         // orbit-arrival turn (0 => terminal LAN delegated)
        private readonly TurnedBodies arrivalTurnBodies;
        private readonly double spanStartUT;
        private readonly double spanEndUT;
        /// <summary>The bodies of a landing-turned window whose recorded post-arrival Absolute sections the
        /// window names; none on every other window.</summary>
        internal readonly TurnedBodies LandingTurnBodies;
        /// <summary>True for a window whose arrival did not turn: the samples it names are drawn only where they
        /// stand on the recorded orbits (<see cref="LoopTurnBack.StandsWhereItWasInSpace"/>).</summary>
        internal bool SamplesJoinRecordedOrbits => LandingTurnBodies.AllBut != null;
        // The recorded SOI arrival they start from.
        private readonly double landingTurnArrivalUT;
        // The recorded SOI exit when the wrapped recording has data before it (NaN otherwise), and
        // whether this window's launch-side conics are turned off the recorded ones.
        private readonly double launchSideEndUT = double.NaN;
        private readonly bool launchSideTurned;
        private readonly double departureTurnDeg;
        // The ends of the burns the window is aimed from, a kept first leg's or a tour's (TourKeptBurn), null for none, and
        // KeptFirstLeg.ThrustTurn there.
        private readonly KeyValuePair<double, Quaternion>[] aimedBurns;
        private readonly LaunchCutClock tour; // the turns of a tour's launch, null on every other window
        private ReaimedTrajectory asFlown; // a tour's: this launch with the recording's samples in it
        private readonly bool hasSamples;           // true on that one alone
        private readonly double terminalInclination = double.NaN, terminalLan, terminalArgPe; // a tour's, NaN: as recorded
        private static readonly List<TrajectoryPoint> EmptyPoints = new List<TrajectoryPoint>();
        private static readonly List<TrackSection> EmptySections = new List<TrackSection>();
        private static readonly List<FlagEvent> EmptyFlagEvents = new List<FlagEvent>();

        /// <summary>
        /// Wraps <paramref name="inner"/> (the recorded trajectory) with the per-window
        /// <paramref name="assembledSegments"/> (absolute-UT, from ReaimSegmentAssembler). The span is
        /// derived from the assembled list's first start / last end. PartEvents are delegated to
        /// <paramref name="inner"/> at their recorded UTs.
        /// </summary>
        internal ReaimedTrajectory(IPlaybackTrajectory inner, List<OrbitSegment> assembledSegments)
            : this(inner, assembledSegments, null)
        {
        }

        /// <summary>
        /// Re-aim adapter overload that ALSO substitutes the PartEvents list (review FIX #2). When the
        /// parking-departure F2 path shifts the capture leg earlier (the Hohmann tof is shorter than the
        /// recorded tof), the resolver re-times the in-capture PartEvents by the SAME shift and passes them
        /// as <paramref name="retimedPartEvents"/> so a capture-phase event (capture-burn / staging /
        /// decouple) stays aligned with the shifted capture OrbitSegment - the engine consumes PartEvents for
        /// FX, so an unshifted event would fire off the shifted geometry. Null (the other constructor) keeps
        /// the delegated recorded-UT events (direct path / no shift).
        /// </summary>
        internal ReaimedTrajectory(
            IPlaybackTrajectory inner, List<OrbitSegment> assembledSegments, List<PartEvent> retimedPartEvents)
            : this(inner, assembledSegments, retimedPartEvents, 0.0, null)
        {
        }

        /// <summary>
        /// Overload for the orbit-arrival turn (<see cref="OrbitArrivalTurn"/>): on a turned window the
        /// recorded arrival chain was turned by <paramref name="arrivalTurnDeg"/> about
        /// <paramref name="arrivalTurnBodies"/>'s spin axis, and an orbit arrival ENDS on that
        /// orbit, so the terminal orbit LAN is handed out turned by the same angle (only when the
        /// terminal orbit is about that body). 0 / null keeps the delegated LAN.
        /// </summary>
        internal ReaimedTrajectory(
            IPlaybackTrajectory inner, List<OrbitSegment> assembledSegments, List<PartEvent> retimedPartEvents,
            double arrivalTurnDeg, TurnedBodies arrivalTurnBodies)
            : this(inner, assembledSegments, retimedPartEvents, arrivalTurnDeg, arrivalTurnBodies,
                default(TurnedBodies), double.NaN)
        {
        }

        /// <summary>
        /// Overload for a landing-turned window: <paramref name="landingTurnBodies"/> (the target and the
        /// moon of it the flight ends at, or none on every other window) names the wrapped recording's Absolute sections on that body
        /// starting at or after <paramref name="recordedArrivalUT"/>
        /// (<see cref="TryFindLandingTurnSection"/>). <paramref name="recordedSoiExitUT"/> is where
        /// the launch side ends (<see cref="DrawnSourceAt"/>; NaN: the window borrows no launch) and
        /// <paramref name="departureTurnDeg"/> the turn its launch-side conics carry.
        /// <paramref name="aimedBurnUT"/> and <paramref name="aimedBurnTurn"/>: <see cref="TryGetAimedBurn(double, double, out Quaternion)"/>.
        /// </summary>
        internal ReaimedTrajectory(
            IPlaybackTrajectory inner, List<OrbitSegment> assembledSegments, List<PartEvent> retimedPartEvents,
            double arrivalTurnDeg, TurnedBodies arrivalTurnBodies,
            TurnedBodies landingTurnBodies, double recordedArrivalUT,
            double recordedSoiExitUT = double.NaN, double departureTurnDeg = 0.0,
            double aimedBurnUT = double.NaN, Quaternion aimedBurnTurn = default(Quaternion))
        {
            this.departureTurnDeg = departureTurnDeg;
            if (!double.IsNaN(aimedBurnUT))
                aimedBurns = new[] { new KeyValuePair<double, Quaternion>(aimedBurnUT, aimedBurnTurn) };
            LandingTurnBodies = landingTurnBodies;
            this.landingTurnArrivalUT = recordedArrivalUT;
            this.arrivalTurnDeg = arrivalTurnDeg;
            this.arrivalTurnBodies = arrivalTurnBodies;
            this.inner = inner;
            if (inner != null && arrivalTurnDeg != 0.0 && arrivalTurnBodies.Axis != null
                && arrivalTurnBodies.Covers(inner.TerminalOrbitBody))
            {
                terminalInclination = inner.TerminalOrbitInclination;
                terminalLan = inner.TerminalOrbitLAN;
                terminalArgPe = inner.TerminalOrbitArgumentOfPeriapsis;
                arrivalTurnBodies.Axis.Turn(arrivalTurnBodies.DegreesOn(inner.TerminalOrbitBody, arrivalTurnDeg), inner.TerminalOrbitBody)
                    .TurnElements(ref terminalInclination, ref terminalLan, ref terminalArgPe);
            }
            this.segments = assembledSegments ?? new List<OrbitSegment>();
            this.partEventsOverride = retimedPartEvents;
            if (this.segments.Count > 0)
            {
                spanStartUT = this.segments[0].startUT;
                spanEndUT = this.segments[this.segments.Count - 1].endUT;
            }
            else
            {
                spanStartUT = inner != null ? inner.StartUT : 0.0;
                spanEndUT = inner != null ? inner.EndUT : 0.0;
            }
            double recordedStartUT = inner != null ? inner.StartUT : double.NaN;
            if (recordedStartUT < recordedSoiExitUT)
            {
                launchSideEndUT = recordedSoiExitUT;
                launchSideTurned = departureTurnDeg != 0.0;
                if (recordedStartUT < spanStartUT)
                    spanStartUT = recordedStartUT;
            }
        }

        /// <summary>
        /// Overload for one recording of a launch of a tour: <paramref name="turns"/> say where the recording's own
        /// samples are drawn, <paramref name="segments"/> are its orbits near the planets, turned, and the aimed arcs.
        /// </summary>
        internal ReaimedTrajectory(IPlaybackTrajectory inner, LaunchCutClock turns, List<OrbitSegment> segments,
            List<PartEvent> events, double startUT, double endUT, KeyValuePair<double, Quaternion>[] burns = null, bool withSamples = false)
        {
            this.inner = inner;
            hasSamples = withSamples;
            asFlown = withSamples ? null : new ReaimedTrajectory(inner, turns, segments, events, startUT, endUT, burns, true);
            this.segments = segments;
            partEventsOverride = events;
            tour = turns;
            spanStartUT = startUT;
            spanEndUT = endUT;
            aimedBurns = burns;
            landingTurnArrivalUT = double.NaN;
            LaunchSideTurn atEnd = turns.TurnAt(endUT);
            if (atEnd != null && !string.IsNullOrEmpty(inner.TerminalOrbitBody))
            {
                terminalInclination = inner.TerminalOrbitInclination;
                terminalLan = inner.TerminalOrbitLAN;
                terminalArgPe = inner.TerminalOrbitArgumentOfPeriapsis;
                atEnd.WholeOn(inner.TerminalOrbitBody).TurnElements(ref terminalInclination, ref terminalLan, ref terminalArgPe);
            }
        }

        /// <summary>The same window without the coast from a real station (<see cref="StationLeaveCoast"/>); null when it
        /// has none.</summary>
        internal ReaimedTrajectory WithoutLeave { get; private set; }

        /// <summary>This window with the first coast after an undock aimed anew: <paramref name="leaving"/> in place of
        /// <see cref="Inner"/> and <paramref name="orbits"/> of its own.</summary>
        internal ReaimedTrajectory WithLeave(IPlaybackTrajectory leaving, List<OrbitSegment> orbits)
        {
            var window = (ReaimedTrajectory)MemberwiseClone();
            window.inner = leaving;
            window.segments = orbits;
            window.asFlown = asFlown?.WithLeave(leaving, orbits);
            window.WithoutLeave = this;
            return window;
        }

        /// <summary>The recorded trajectory this window wraps (a Recording, or another window).</summary>
        internal IPlaybackTrajectory Inner => inner;

        /// <summary>
        /// True when <paramref name="traj"/> is a per-window re-aim surface: the transfer member's
        /// window (this type) or a turned later piece of its vessel line
        /// (<see cref="ReaimedPieceTrajectory"/>, todo REAIM-LATER-PIECE-TURN). The one test every
        /// reader that asks "is this a re-aim window" uses, so a piece is never read as a plain
        /// recording. Pure.
        /// </summary>
        internal static bool IsReaimWindow(IPlaybackTrajectory traj)
            => traj is ReaimedTrajectory || traj is ReaimedPieceTrajectory;

        /// <summary>True for a recording as a launch of a tour flies it: every orbit it hands out is turned already,
        /// a predicted one included. Pure.</summary>
        internal static bool IsOfATour(IPlaybackTrajectory traj) => traj is ReaimedTrajectory window && window.tour != null;

        /// <summary>
        /// The recorded trajectory under any stack of re-aim windows (transfer windows and turned
        /// later pieces), or <paramref name="traj"/> itself when it is none. Readers that need the
        /// recording's own sections, chain or history (the loop turn-back, the nozzle glow history)
        /// unwrap through this. Pure.
        /// </summary>
        internal static IPlaybackTrajectory UnwrapRecorded(IPlaybackTrajectory traj)
        {
            for (int guard = 0; traj != null && guard < 8; guard++)
            {
                IPlaybackTrajectory next = traj is ReaimedTrajectory window ? window.Inner
                    : traj is ReaimedPieceTrajectory piece ? piece.Inner
                    : null;
                if (next == null)
                    return traj;
                traj = next;
            }
            return traj;
        }

        /// <summary>
        /// The trajectory that <paramref name="traj"/> is drawn from at <paramref name="ut"/>: the
        /// wrapped recording on the launch side of a re-aim window where none of its segments covers
        /// the UT (the climb, a burn between two parking orbits; on a tour also where a predicted one does,
        /// which carries on from the last sample), <paramref name="traj"/> itself
        /// everywhere else and for every other trajectory. Every reader of a window at a UT that
        /// needs samples or sections (the draw, the position read, the environment tests) asks here, so
        /// they read the same samples. Where the ghost stands is more than that: past a cut parking
        /// orbit the draw and the position read also shift them (<see cref="LaunchCutClock"/>). Pure.
        /// </summary>
        internal static IPlaybackTrajectory DrawnSourceAt(IPlaybackTrajectory traj, double ut)
            => traj is ReaimedTrajectory window && (window.DrawsRecordedLaunchAt(ut) || window.IsBesideAVesselAt(ut))
                ? window.asFlown ?? window.inner : traj;

        /// <summary>Two Relative sections of one approach, and the last one and its dock, may lie this far apart
        /// (<see cref="LoopStationAnchor.RunGapToleranceSeconds"/>).</summary>
        private const double BesideGapSeconds = LoopStationAnchor.RunGapToleranceSeconds;

        /// <summary>True where a window is flown beside another vessel round its target (an
        /// approach, a dock): such a stretch is recorded relative to that vessel, so it is drawn from the
        /// recording, with the turn the ship's other samples there take. A window whose arrival did not turn too: it
        /// jumps at the edge, and is drawn from there on (owner, 2026-12-26). Pure.</summary>
        internal bool IsBesideAVesselAt(double ut)
        {
            if (hasSamples || LandingTurnBodies.IsNone || !(ut >= landingTurnArrivalUT) || inner?.TrackSections == null)
                return false;
            List<TrackSection> sections = inner.TrackSections;
            int s = TrajectoryMath.FindTrackSectionForUT(sections, ut);
            for (int i = sections.Count - 1; s < 0 && i >= 0; i--)
                if (sections[i].endUT <= ut && ut - sections[i].endUT <= BesideGapSeconds)
                    s = i;
            if (s < 0 || !IsBesideAVessel(sections[s]))
                return false;
            foreach (OrbitSegment segment in segments)
                if (ut >= segment.startUT && ut < segment.endUT)
                    return false;
            return true;
        }

        private bool IsBesideAVessel(TrackSection section)
            => section.referenceFrame == ReferenceFrame.Relative && section.startUT >= landingTurnArrivalUT - 1.0
                && section.bodyFixedFrames != null && section.bodyFixedFrames.Count > 0
                && (section.bodyFixedFrames[0].bodyName == LandingTurnBodies.Planet
                    || (SamplesJoinRecordedOrbits && LandingTurnBodies.Covers(section.bodyFixedFrames[0].bodyName)));

        /// <summary>The recorded trajectory whose samples <paramref name="traj"/> is drawn from somewhere, null when it
        /// has only its own. Pure.</summary>
        internal static IPlaybackTrajectory BorrowedSamplesOf(IPlaybackTrajectory traj)
            => traj is ReaimedTrajectory window && !window.hasSamples && window.spanEndUT >= window.spanStartUT
                && (window.tour != null || !double.IsNaN(window.launchSideEndUT)) ? window.inner : null;

        /// <summary>
        /// The recorded sections that carry samples on the launch side of a re-aim window (its own
        /// conics carry the orbits), or <paramref name="traj"/>'s own sections for every other
        /// trajectory. Builds a list, so not for a per-frame caller.
        /// </summary>
        internal static List<TrackSection> SampledSectionsOf(IPlaybackTrajectory traj)
        {
            if (!(traj is ReaimedTrajectory window) || (double.IsNaN(window.launchSideEndUT) && window.tour == null)
                || window.inner.TrackSections == null)
                return traj?.TrackSections;
            var sampled = new List<TrackSection>();
            foreach (TrackSection section in window.inner.TrackSections)
                if (section.referenceFrame != ReferenceFrame.OrbitalCheckpoint
                    && window.IsOnBorrowedStretch(section.startUT))
                    sampled.Add(section);
            return sampled;
        }

        /// <summary>
        /// The recording a window with a turned arrival takes its attitude from, null for every other
        /// trajectory: the solved legs of the other windows run on their own clock (a re-timed capture) or
        /// keep the look they have. Pure.
        /// </summary>
        internal static ReaimedTrajectory AttitudeWindowOf(IPlaybackTrajectory traj)
            => traj is ReaimedTrajectory window && (!window.LandingTurnBodies.IsNone || window.tour != null)
                && window.inner?.TrackSections != null && window.inner.TrackSections.Count > 0 ? window : null;

        /// <summary>True when the window can place the ghost on the samples of
        /// <paramref name="section"/>, one of <see cref="Inner"/>'s: on the launch side, or named after the
        /// arrival. The others are recorded on a path the window does not fly. Pure.</summary>
        internal bool PlacesOnSamplesOf(TrackSection section)
            => IsOnBorrowedStretch(section.startUT) || IsLandingTurnSection(section, LandingTurnBodies, landingTurnArrivalUT);

        /// <summary>The burn the window was aimed from that ended after <paramref name="fromUT"/> and by
        /// <paramref name="untilUT"/> as recorded: the turn of its push in the ship's orbital frame
        /// (<see cref="KeptFirstLeg.ThrustTurn"/>). False where there is none. Pure.</summary>
        internal bool TryGetAimedBurn(double fromUT, double untilUT, out Quaternion turn)
        {
            turn = default(Quaternion);
            for (int i = 0; aimedBurns != null && i < aimedBurns.Length; i++)
                if (aimedBurns[i].Key > fromUT && aimedBurns[i].Key <= untilUT)
                {
                    turn = aimedBurns[i].Value;
                    return true;
                }
            return false;
        }

        /// <summary>The first of them; false on a window aimed from none. Pure.</summary>
        internal bool TryGetAimedBurn(out double burnUT, out Quaternion turn)
        {
            KeyValuePair<double, Quaternion> burn = aimedBurns != null && aimedBurns.Length > 0
                ? aimedBurns[0] : new KeyValuePair<double, Quaternion>(double.NaN, default(Quaternion));
            burnUT = burn.Key;
            turn = burn.Value;
            return !double.IsNaN(burnUT);
        }

        // The launch side, or, on a tour, near any of its planets, and on the ground of one.
        private bool IsOnBorrowedStretch(double ut) => tour != null ? tour.TurnAt(ut) != null || StandsOnTheGround(ut) : ut < launchSideEndUT;

        // A ship that was left on a planet stands there while the tour is between two others.
        private bool StandsOnTheGround(double ut)
        {
            int s = TrajectoryMath.FindTrackSectionForUT(inner?.TrackSections, ut);
            return s >= 0 && inner.TrackSections[s].referenceFrame == ReferenceFrame.Absolute
                && inner.TrackSections[s].environment == SegmentEnvironment.SurfaceStationary;
        }

        private bool DrawsRecordedLaunchAt(double ut)
        {
            if (hasSamples || !IsOnBorrowedStretch(ut))
                return false;
            // The positioner's own coverage rule (PositionFromOrbitCore).
            for (int i = 0; i < segments.Count; i++)
            {
                if (ut >= segments[i].startUT
                    && (ut < segments[i].endUT || (i == segments.Count - 1 && ut <= segments[i].endUT)))
                    // A predicted orbit near a planet turns with what was flown there. One round the root is the launch's own.
                    return tour != null && segments[i].isPredicted && !tour.IsBetweenPlanets(segments[i].bodyName);
            }
            if (!launchSideTurned && tour == null)
                return true;
            // The recording's own conics are not turned: a checkpoint the window's segments do not
            // carry stays undrawn rather than drawn psiD off.
            int section = TrajectoryMath.FindTrackSectionForUT(inner.TrackSections, ut);
            return section < 0 || inner.TrackSections[section].referenceFrame != ReferenceFrame.OrbitalCheckpoint;
        }

        bool IBorrowedPayloadStart.TryGetBorrowedPayloadStartUT(out double startUT)
        {
            startUT = double.NaN;
            if (double.IsNaN(launchSideEndUT) && tour == null)
                return false;
            startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(inner);
            return IsOnBorrowedStretch(startUT);
        }

        /// <summary>The two turns that tell one window of a recording from another for a cache that holds
        /// per-window attitudes: two launches in flight at once are two trajectories of one recording id.</summary>
        internal double DepartureTurnDeg => departureTurnDeg;
        internal double ArrivalTurnDeg => arrivalTurnDeg;

        /// <summary>
        /// The index, in <see cref="Inner"/>'s own <c>TrackSections</c>, of the section covering
        /// <paramref name="ut"/> when this is a landing-turned window and that section is one it
        /// names (<see cref="IsLandingTurnSection"/>); the section lookup is the plain recording's
        /// (<see cref="TrajectoryMath.FindTrackSectionForUT"/>), and a hole too short for a coast bridge belongs
        /// to the section before it, whose samples reach on to the next. False on every other window and
        /// wherever the covering section is not named. Pure.
        /// </summary>
        internal bool TryFindLandingTurnSection(double ut, out int innerSectionIndex)
        {
            innerSectionIndex = -1;
            if (LandingTurnBodies.IsNone || inner == null)
                return false;
            List<TrackSection> sections = inner.TrackSections;
            int idx = TrajectoryMath.FindTrackSectionForUT(sections, ut);
            if (idx < 0)
                idx = SectionBeforeShortHole(sections, ut);
            if (idx < 0 || !IsLandingTurnSection(sections[idx], LandingTurnBodies, landingTurnArrivalUT))
                return false;
            innerSectionIndex = idx;
            return true;
        }

        // The window has no flat points to draw across the hole, as a plain recording does.
        private static int SectionBeforeShortHole(List<TrackSection> sections, double ut)
        {
            for (int i = 0; sections != null && i + 1 < sections.Count; i++)
                if (ut >= sections[i].endUT && ut < sections[i + 1].startUT)
                    return sections[i + 1].startUT - sections[i].endUT < UnrecordedCoastBridge.MinHoleSeconds ? i : -1;
            return -1;
        }

        /// <summary>
        /// Whether <paramref name="section"/> is one a landing-turned window names: an Absolute
        /// section with samples on one of <paramref name="bodies"/> that starts at or after the recorded
        /// SOI arrival <paramref name="recordedArrivalUT"/> (the same 1 s slack the arrival chain's
        /// segments take, <c>ReaimSegmentAssembler.ReplaceHeliocentricLeg</c>). An orbit checkpoint
        /// is never named: the window's assembled segments carry it, turned. Pure.
        /// </summary>
        internal static bool IsLandingTurnSection(TrackSection section, TurnedBodies bodies, double recordedArrivalUT)
        {
            if (bodies.IsNone
                || section.referenceFrame != ReferenceFrame.Absolute
                || section.frames == null || section.frames.Count == 0
                || double.IsNaN(recordedArrivalUT)
                || section.startUT < recordedArrivalUT - 1.0)
                return false;
            return bodies.Covers(section.frames[0].bodyName);
        }

        // === Re-aimed trajectory shape (overridden) ===
        public List<OrbitSegment> OrbitSegments => segments;
        public bool HasOrbitSegments => segments.Count > 0;
        public List<TrajectoryPoint> Points => hasSamples ? inner.Points : EmptyPoints;
        public List<TrackSection> TrackSections => hasSamples ? inner.TrackSections : EmptySections;
        public List<PartEvent> PartEvents => partEventsOverride
            ?? (inner != null ? inner.PartEvents : EmptyPartEventsFallback);
        public List<FlagEvent> FlagEvents => EmptyFlagEvents;
        private static readonly List<PartEvent> EmptyPartEventsFallback = new List<PartEvent>();
        public double StartUT => spanStartUT; // the recording's own start on a window with a launch side
        public double EndUT => spanEndUT;

        // === Delegated identity / visual / config (the ghost still looks + identifies as the recorded vessel) ===
        public int RecordingFormatVersion => inner.RecordingFormatVersion;
        public ConfigNode GhostVisualSnapshot => inner.GhostVisualSnapshot;
        public ConfigNode VesselSnapshot => inner.VesselSnapshot;
        public string VesselName => inner.VesselName;
        public string RecordedVesselGuid => inner.RecordedVesselGuid;
        public string RecordingId => inner.RecordingId;
        public bool LoopPlayback => inner.LoopPlayback;
        public double LoopIntervalSeconds => inner.LoopIntervalSeconds;
        public LoopTimeUnit LoopTimeUnit => inner.LoopTimeUnit;
        public uint LoopAnchorVesselId => inner.LoopAnchorVesselId;
        public double LoopStartUT => inner.LoopStartUT;
        public double LoopEndUT => inner.LoopEndUT;
        public TerminalState? TerminalStateValue => inner.TerminalStateValue;
        public bool QuietDestroyedEnd => inner.QuietDestroyedEnd;
        public SurfacePosition? SurfacePos => inner.SurfacePos;
        public double TerrainHeightAtEnd => inner.TerrainHeightAtEnd;
        public bool PlaybackEnabled => inner.PlaybackEnabled;
        public bool IsDebris => inner.IsDebris;
        public string ParentAnchorRecordingId => inner.ParentAnchorRecordingId;
        public int LoopSyncParentIdx { get => inner.LoopSyncParentIdx; set => inner.LoopSyncParentIdx = value; }
        public string StartSituation => inner.StartSituation;
        public string TerminalOrbitBody => inner.TerminalOrbitBody;
        public double TerminalOrbitSemiMajorAxis => inner.TerminalOrbitSemiMajorAxis;
        public double TerminalOrbitEccentricity => inner.TerminalOrbitEccentricity;
        public double TerminalOrbitInclination
            => double.IsNaN(terminalInclination) ? inner.TerminalOrbitInclination : terminalInclination;
        public double TerminalOrbitLAN => !double.IsNaN(terminalInclination) ? terminalLan
            : arrivalTurnDeg == 0.0
            ? inner.TerminalOrbitLAN
            : OrbitArrivalTurn.TurnTerminalLan(
                inner.TerminalOrbitLAN, inner.TerminalOrbitBody, arrivalTurnBodies, arrivalTurnDeg);
        public double TerminalOrbitArgumentOfPeriapsis
            => double.IsNaN(terminalInclination) ? inner.TerminalOrbitArgumentOfPeriapsis : terminalArgPe;
        public double TerminalOrbitMeanAnomalyAtEpoch => inner.TerminalOrbitMeanAnomalyAtEpoch;
        public double TerminalOrbitEpoch => inner.TerminalOrbitEpoch;
        public RecordingEndpointPhase EndpointPhase => inner.EndpointPhase;
        public string EndpointBodyName => inner.EndpointBodyName;
    }
}
