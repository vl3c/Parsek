using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The once-per-build gate of the departure turn (plan
    /// docs/dev/plans/plan-reaim-departure-restitch.md section 6, step P2; todo
    /// REAIM-SOI-EDGE-DEPARTURE-JUMP), the launch-side twin of
    /// <see cref="OrbitArrivalTurn.DecideEligibility"/>. A turned window turns every orbit of the
    /// unit about the launch planet by psiD and launches when the planet stands psiD further round
    /// (up to a day early, never late), so data stored as latitude and longitude follows with it. A unit is admitted only when that carries
    /// everything it draws there: whatever stays where it is (a live station, a moon) or is drawn on
    /// the repaid clock (body-fixed data after the ship has left) would stand psiD off the rest.
    /// Stored data only, one reason per row of the plan's table. Pure.
    /// </summary>
    internal static partial class OrbitDepartureTurn
    {
        // ---- unit reasons (DecideEligibility, fixed order; the names the arrival turn already uses
        // are its constants, exit-state is shared with the per-window solve) ----
        /// <summary>The mission starts at a moon, or passes one of the launch planet's moons: the
        /// moon is where the calendar puts it, not where a turned orbit would meet it.</summary>
        internal const string ReasonLaunchMoon = "launch-moon";
        /// <summary>A dock, undock or station in space at the launch planet: the live station does not
        /// turn. A base on the ground does, with the planet.</summary>
        internal const string ReasonLaunchStation = "launch-station";
        /// <summary>The launch planet does not turn, or its day is longer than
        /// <see cref="LongestLaunchDay"/>: the ghost would stand at the SOI edge for days.</summary>
        internal const string ReasonLaunchDay = "launch-day";
        /// <summary>The launch hour is the turn (<see cref="GroundLaunch"/>): the ship waits nowhere.</summary>
        internal const string ReasonLaunchTimeTurns = "launch-time-turns";
        /// <summary>Ground or air data, a point-recorded burn or a ground-ending predicted fall at the
        /// launch planet after the ship's exit, or the ship itself back there: the early launch is waited
        /// out before the exit (<see cref="LaunchHoldUT"/>), so the planet no longer stands psiD further
        /// round and carries that data off the turned orbits. The same data ending inside the last
        /// minute before the exit moves the wait after it, or, when nothing is left there, declines as
        /// <see cref="ReasonNoCoastBeforeExit"/>.</summary>
        internal const string ReasonLaunchDataAfterExit = "launch-data-after-exit";
        /// <summary>A recording of the mission holds launch-side data drawn neither on an orbit nor on
        /// the ground (a Relative section with no body-fixed cover, an unrecorded coast).</summary>
        internal const string ReasonPieceNotTurnable = "piece-not-turnable";
        /// <summary>The same for a dropped stage, or one not drawn on this unit's clock.</summary>
        internal const string ReasonDebrisNotTurnable = OrbitArrivalTurn.ReasonDebrisNotTurnable;
        /// <summary>A member or dropped stage falls on past the loop's span, and the launch would wait before the
        /// exit: its separate falling copies are not drawn while a launch is held. A launch that waits nowhere (its
        /// hour is the turn, or it turns where it stands) is not asked.</summary>
        internal const string ReasonFallPastSpan = "fall-past-span";

        /// <summary>The longest launch-planet day a departure always turns on (Kerbin 21,549 s, Duna 65,518 s
        /// and Eve 80,500 s pass, Moho's 1,210,000 s does not): the ghost waits up to one day at the
        /// SOI edge.</summary>
        internal const double MaxLaunchDaySeconds = 100000.0;

        /// <summary>The longest launch-planet day this unit's departures turn on:
        /// <see cref="MaxLaunchDaySeconds"/>, or as long as the ship coasts out to the edge anyway, which is the
        /// measure for a planet with a long day and a wide sphere (Plock: a day of 106,310 s, four days out). Pure.</summary>
        internal static double LongestLaunchDay(in EligibilityInputs i)
        {
            double from = LastCoastStartUT(LaunchLegs(i), i.LaunchBody, i.RecordedSoiExitUT, out double end);
            return double.IsNaN(from) ? MaxLaunchDaySeconds : Math.Max(MaxLaunchDaySeconds, end - from);
        }

        internal static bool IsLongDay(in EligibilityInputs i) => !(Math.Abs(i.LaunchDaySeconds) <= LongestLaunchDay(i));

        /// <summary>How far an orbit segment's end may sit from the recorded SOI exit and still carry
        /// the exit state, and the slack on "before / after the exit".</summary>
        internal const double ExitSlackSeconds = 1.0;

        // ---- the switch and the window decline that needs no solve ----
        /// <summary>The first copy has less than one launch-planet day between the recorded flight's
        /// end and its nominal start, so its early launch could be cut short
        /// (<see cref="GhostPlaybackLogic.ComputeFirstInstanceLaunchAdvanceSeconds"/>) under a full
        /// turn: the climb would leave the pad beside the turned orbit.</summary>
        internal const string ReasonNoRoomBeforeFirst = "no-room-before-first";

        /// <summary>Ships on: every eligible window whose departure solves turns, whatever bend is
        /// left (owner ruling 2026-12-22, option A of plan-reaim-departure-restitch.md section 5).
        /// Off, no unit's launch moves, no window solves a turn, and a unit that launches early waits
        /// on the exit itself, as before the turn was built.</summary>
        internal const bool DepartureTurnSwitch = true;

        /// <summary>Test-only: turns the departure turn off.</summary>
        internal static bool SwitchOffForTesting;

        internal static bool IsSwitchOn => DepartureTurnSwitch && !SwitchOffForTesting;

        /// <summary>
        /// True when the first copy's early launch always fits: a whole launch-planet day between
        /// <paramref name="spanEndUT"/> and <paramref name="phaseAnchorUT"/>, since an advance is
        /// under one day. Pure.
        /// </summary>
        internal static bool FirstCopyHasRoom(double phaseAnchorUT, double spanEndUT, double launchDaySeconds)
            => phaseAnchorUT - spanEndUT >= Math.Abs(launchDaySeconds);

        /// <summary>
        /// Why window <paramref name="window"/> keeps today's departure before any solve, null when
        /// it may turn: the unit's own decline, or no room before the first copy. Pure.
        /// </summary>
        internal static string DeclineWindowBeforeSolve(ReaimMissionPlan plan, long window)
        {
            if (plan.MoonTurnEligible)
                return null; // its windows are decided with their launch times (MoonLaunchTurns)
            if (!plan.DepartureTurnEligible)
                return plan.DepartureTurnDecline ?? "not-decided";
            return window == 0 && plan.DepartureTurnNoRoomBeforeFirst ? ReasonNoRoomBeforeFirst : null;
        }

        internal struct EligibilityInputs
        {
            public string LaunchBody;
            /// <summary>The body the MISSION starts on. The plan's own launch body is the transfer
            /// member's, which reads the planet for a moon launch that parks there first.</summary>
            public string MissionLaunchBody;
            /// <summary>Set to ask for a moon launch's turn (<see cref="MoonLaunchTurns"/>): the moon the
            /// ship starts at turns with its launch time and nothing waits before the exit, so the launch
            /// moon, the planet's day and the coast to wait on are not asked about.</summary>
            public string LaunchMoon;
            /// <summary>The moon <see cref="LaunchMoon"/> goes round, on a flight that starts at a moon of a moon;
            /// else null.</summary>
            public string LaunchOuterMoon;
            /// <summary>Set, without a <see cref="LaunchMoon"/>, to ask the same for a flight that leaves a real
            /// station (<see cref="LaunchStation"/>): that station turns with the launch time, so meeting it is no
            /// reason. Any other station is.</summary>
            public LaunchStation StartStation;
            /// <summary>What was flown before the ship waits at a second place near home (<see cref="ClimbToStation"/>): it has a
            /// turn and a launch time of its own, so the station it begins at is no reason either. Null without one.</summary>
            public ClimbToStation FirstLeg;
            /// <summary>The recordings of <see cref="StartStation"/> and of the first leg's, a member or not.</summary>
            public ICollection<string> StartStationRecordings;
            /// <summary>Set to ask for a launch from the planet's own ground whose launch time is its turn
            /// (<see cref="GroundLaunch"/>): nothing waits before the exit, so the length of the planet's day and the
            /// coast to wait on are not asked about.</summary>
            public bool LaunchTimeTurns;
            /// <summary>The recordings of a stay at the first station that has no orbit of its own
            /// (<see cref="ClimbStayOrbit"/>); null for none.</summary>
            public ICollection<string> DockedStayRecordings;
            public string CommonAncestor;
            public double RecordedSoiExitUT;
            public double RecordedArrivalUT;
            /// <summary>The loop span's start: data and docks before it are not replayed.</summary>
            public double SpanStartUT;
            public bool DepartedFromHeliocentricPark;
            public double LaunchDaySeconds;
            /// <summary>The constraint extraction, or a supply route's origin, names a station at the
            /// launch planet.</summary>
            public bool HasLaunchStation;
            /// <summary>No member or loop rider touches the launch planet's ground or air: such a unit turns
            /// where it stands, so nothing waits before the exit.</summary>
            public bool LaunchOrbitOnly;
            /// <summary>A flight aimed from a burn round the Sun (<see cref="KeptFirstLeg"/>): nothing else of
            /// the unit may be round the Sun, where only the transfer member turns.</summary>
            public bool KeepsFirstLeg;
            /// <summary>The recordings that share the transfer member's flight round the Sun, null when it is in
            /// one: each has its own window, so they turn with it.</summary>
            public ReaimFlightRows FlightRows;
            /// <summary>A member or loop rider is drawn past the timing span.</summary>
            public bool FallsPastSpan;
            /// <summary>Such a fall stands in the way only of a launch that waits before the exit
            /// (<see cref="LaunchSettings.LeavesItsStagesFalling"/>). Off, also of one that waits nowhere.</summary>
            public bool LeavesAFallBehind;
            public Recording TransferMember;
            public IReadOnlyList<Recording> Members;
            public IReadOnlyList<Recording> LoopRiders;
            /// <summary>Committed indices of the members (a rider rides this unit's clock when its
            /// loop-sync parent is one).</summary>
            public IReadOnlyCollection<int> MemberIndices;
            /// <summary>The mission tree's branch points (docks and undocks are read from here).</summary>
            public IReadOnlyList<BranchPoint> BranchPoints;
            /// <summary>Whether a dock or undock happened on the ground
            /// (<see cref="MissionPeriodicity.HappensOnTheGround"/>); null for none.</summary>
            public Func<BranchPoint, bool> HappensOnTheGround;
            /// <summary>Whether only ships of the mission itself part or meet at a dock or undock
            /// (<see cref="MissionTrip.IsBetweenOwnShips"/>); null for none.</summary>
            public Func<BranchPoint, bool> IsBetweenOwnShips;
            /// <summary>Whether a Relative section of a member is a meeting with a base on the ground
            /// (<see cref="ConstraintExtraction.BaseMeetings"/>); null for none.</summary>
            public Func<Recording, TrackSection, bool> MeetsABase;
            public Func<string, string> ReferenceBodyOf;
        }

        internal static string DecideEligibility(in EligibilityInputs i) => DecideEligibility(i, out _);

        /// <summary>
        /// Null when the unit's departures may turn, else the first failing reason in the fixed order:
        /// no transfer member; not about the system root; a solar park; a moon at the launch end; a
        /// station there; a loop anchor on any member; the launch day; no recorded orbit reaching a
        /// valid SOI exit; launch-side data the repaid clock would misplace; no orbit left to wait on before
        /// the exit; a recording, then a
        /// dropped stage, the turn cannot carry; a fall past the span of a launch that waits. <paramref name="detail"/> names
        /// the recording or branch point that declined, for the log. Pure.
        /// </summary>
        internal static string DecideEligibility(in EligibilityInputs i, out string detail)
        {
            detail = null;
            Recording tm = i.TransferMember;
            if (tm == null || string.IsNullOrEmpty(i.LaunchBody))
                return OrbitArrivalTurn.ReasonNoTransferMember;
            if (!OrbitArrivalTurn.IsSystemRoot(i.CommonAncestor, i.ReferenceBodyOf))
                return OrbitArrivalTurn.ReasonNotHeliocentric;
            if (i.DepartedFromHeliocentricPark)
                return OrbitArrivalTurn.ReasonSolarPark;
            // The launch time itself may carry the turn: nothing has to wait before the exit then.
            bool fromMoon = !string.IsNullOrEmpty(i.LaunchMoon), waits = !fromMoon && !i.LaunchTimeTurns && i.StartStation == null && i.FirstLeg == null;
            if (!fromMoon && TouchesLaunchMoon(i, out detail))
                return ReasonLaunchMoon;
            if (MeetsLaunchStation(i, out detail))
                return ReasonLaunchStation;
            if (i.Members != null)
            {
                for (int m = 0; m < i.Members.Count; m++)
                {
                    if (i.Members[m] == null || i.Members[m].LoopAnchorVesselId == 0)
                        continue;
                    detail = i.Members[m].RecordingId;
                    return OrbitArrivalTurn.ReasonLoopAnchor;
                }
            }
            double day = Math.Abs(i.LaunchDaySeconds);
            if (waits && (!(day > 0.0) || !(day <= LongestLaunchDay(i))))
                return ReasonLaunchDay;
            if (!HasExitState(i))
                return ReasonExitState;

            string launch = i.LaunchBody;
            double exit = i.RecordedSoiExitUT;
            Func<string, string> refOf = i.ReferenceBodyOf;
            if (AnyRecording(i, r => HoldsMisplacedDataAfterExit(r, tm, launch, exit, refOf), out detail))
                return ReasonLaunchDataAfterExit;
            string sun = i.CommonAncestor;
            double from = i.SpanStartUT, arrival = i.RecordedArrivalUT;
            ReaimFlightRows flight = i.FlightRows;
            // A stage that leaves the target for the Sun is none of the first leg's: it stays where every aimed
            // landing's does. A member there may be the way home, which this loop does not aim.
            if (i.KeepsFirstLeg && AnyRecording(i, r => !ReferenceEquals(r, tm)
                    && !(flight != null && flight.Holds(r.RecordingId))
                    && !(r.IsDebris && r.StartUT >= arrival) && OrbitArrivalTurn.AnyBodyAfter(
                    r, from, b => string.Equals(b, sun, StringComparison.Ordinal)), out detail))
                return KeptFirstLeg.ReasonOtherAtSun;
            if (waits && !i.LaunchOrbitOnly && double.IsNaN(LaunchHoldUT(i, out detail)))
                return ReasonNoCoastBeforeExit;
            detail = null;
            if (i.Members != null)
            {
                for (int m = 0; m < i.Members.Count; m++)
                {
                    if (i.Members[m] == null || LaunchSurfacesTurn(i.Members[m], i))
                        continue;
                    detail = i.Members[m].RecordingId;
                    return ReasonPieceNotTurnable;
                }
            }
            if (i.LoopRiders != null)
            {
                for (int r = 0; r < i.LoopRiders.Count; r++)
                {
                    Recording rider = i.LoopRiders[r];
                    if (rider == null || !HoldsLaunchOrbitData(rider, i))
                        continue; // body-fixed only: it turns with the planet by itself
                    if (OrbitArrivalTurn.RidesUnitClock(rider, i.MemberIndices)
                        && rider.LoopAnchorVesselId == 0 && LaunchSurfacesTurn(rider, i))
                        continue;
                    detail = rider.RecordingId;
                    return ReasonDebrisNotTurnable;
                }
            }
            // Only a launch that is waited out before the exit holds the clock, and a held clock draws no older launch of a
            // falling ship. Every other turned launch does (GhostPlaybackLogic.DrawsOlderLaunches); a dropped stage is drawn
            // until the next launch on all of them. A loop aimed from its burn
            // flies as recorded when refused, and with the hold on each launch's fall plays on in the wait
            // (TryComputeFallLoopUT).
            bool inTheWay = i.LeavesAFallBehind ? waits && !i.LaunchOrbitOnly && !i.KeepsFirstLeg
                : !i.KeepsFirstLeg || i.LaunchOrbitOnly || i.LaunchTimeTurns;
            return i.FallsPastSpan && inTheWay ? ReasonFallPastSpan : null;
        }

        private static bool AnyRecording(in EligibilityInputs i, Func<Recording, bool> test, out string id)
        {
            foreach (IReadOnlyList<Recording> list in new[] { i.Members, i.LoopRiders })
            {
                if (list == null)
                    continue;
                for (int k = 0; k < list.Count; k++)
                {
                    if (list[k] == null || !test(list[k]))
                        continue;
                    id = list[k].RecordingId;
                    return true;
                }
            }
            id = null;
            return false;
        }

        private static bool TouchesLaunchMoon(in EligibilityInputs i, out string detail)
        {
            string launch = i.LaunchBody;
            Func<string, string> refOf = i.ReferenceBodyOf;
            // A first leg with a moon is turned with it, and over when the ship waits.
            ClimbToStation firstLeg = i.FirstLeg;
            bool cameFromAMoon = firstLeg?.Moon != null;
            if (!cameFromAMoon && !string.IsNullOrEmpty(i.MissionLaunchBody)
                && !string.Equals(i.MissionLaunchBody, launch, StringComparison.Ordinal))
            {
                detail = "start=" + i.MissionLaunchBody;
                return true;
            }
            if (!OrbitArrivalTurn.IsSystemRoot(refOf != null ? refOf(launch) : null, refOf))
            {
                detail = "start=" + launch;
                return true;
            }
            double from = cameFromAMoon ? firstLeg.HoldUT : i.SpanStartUT;
            return AnyRecording(i, r => !(cameFromAMoon && firstLeg.IsFlownBefore(r.StartUT)) && OrbitArrivalTurn.AnyBodyAfter(r, from,
                b => OrbitArrivalTurn.IsMoonOf(b, launch, refOf)), out detail);
        }

        // A station at the launch planet, from the constraint extraction, a dock / undock / foreign
        // transfer of a member there, or a member recorded against a vessel outside the unit. A base on the
        // ground is none: it turns with its planet, as the climb from it does. Nor is a probe the flight itself let
        // go on the way out: its orbit turns with the ship's (IdentifyLaunchPieces). A ship that comes back to it is
        // no way out, so after the exit it counts.
        private static bool MeetsLaunchStation(in EligibilityInputs i, out string detail)
        {
            detail = null;
            if (i.HasLaunchStation)
                return true;
            if (i.BranchPoints != null)
            {
                for (int b = 0; b < i.BranchPoints.Count; b++)
                {
                    BranchPoint bp = i.BranchPoints[b];
                    if (bp == null || !JoinsAnotherVessel(bp) || !(bp.UT >= i.SpanStartUT - ExitSlackSeconds)
                        || IsAtTheStart(bp.UT, i) || !IsAtLaunchPlanet(bp, i) || i.HappensOnTheGround?.Invoke(bp) == true
                        || (bp.UT <= i.RecordedSoiExitUT && i.IsBetweenOwnShips?.Invoke(bp) == true))
                        continue;
                    detail = bp.Type + "@" + bp.Id;
                    return true;
                }
            }
            if (i.Members == null)
                return false;
            for (int m = 0; m < i.Members.Count; m++)
            {
                Recording r = i.Members[m];
                if (r?.TrackSections == null || !string.IsNullOrEmpty(r.ParentAnchorRecordingId))
                    continue;
                for (int t = 0; t < r.TrackSections.Count; t++)
                {
                    TrackSection sec = r.TrackSections[t];
                    if (sec.referenceFrame != ReferenceFrame.Relative || !(sec.endUT > i.SpanStartUT)
                        || !SectionIsAt(sec, i.LaunchBody, i.ReferenceBodyOf)
                        || IsOfAStartStation(sec, i)
                        || OrbitArrivalTurn.FindRecordingById(sec.anchorRecordingId, i.Members, i.LoopRiders) != null
                        || i.MeetsABase?.Invoke(r, sec) == true)
                        continue;
                    detail = r.RecordingId;
                    return true;
                }
            }
            return false;
        }

        // The stay at the start station: its undock and everything before it, a dock there included. So is a whole first leg.
        private static bool IsAtTheStart(double ut, in EligibilityInputs i)
            => (i.StartStation != null && ut <= i.StartStation.UndockUT + ExitSlackSeconds)
                || (i.FirstLeg != null && ut <= i.FirstLeg.HoldUT);

        private static bool IsOfAStartStation(in TrackSection sec, in EligibilityInputs i)
            => (i.StartStation != null && sec.anchorVesselId == i.StartStation.Pid)
                || (i.FirstLeg?.First != null && sec.anchorVesselId == i.FirstLeg.First.Pid)
                || (sec.anchorRecordingId != null && i.StartStationRecordings?.Contains(sec.anchorRecordingId) == true);

        // A dock's partner recorded in the mission's own tree is no proof that it is not a station
        // (a depot joins the tree as a background member), so every dock and undock counts here; the trip,
        // which follows who is docked to whom, says which are the mission's own (IsBetweenOwnShips). A board
        // with one parent boards a vessel the tree does not hold.
        private static bool JoinsAnotherVessel(BranchPoint bp)
        {
            switch (bp.Type)
            {
                case BranchPointType.Dock:
                case BranchPointType.Undock:
                    return true;
                // The base that built the ship is where the flight starts, not a station it meets.
                case BranchPointType.InventoryTransfer:
                    return !bp.IsShipyardBuild;
                case BranchPointType.Board:
                    return bp.ParentRecordingIds == null || bp.ParentRecordingIds.Count < 2;
                default:
                    return false;
            }
        }

        // True when a unit member of the branch point has orbit or section data at the launch planet
        // at its UT.
        private static bool IsAtLaunchPlanet(BranchPoint bp, in EligibilityInputs i)
        {
            foreach (List<string> ids in new[] { bp.ParentRecordingIds, bp.ChildRecordingIds })
            {
                if (ids == null)
                    continue;
                for (int k = 0; k < ids.Count; k++)
                {
                    Recording r = OrbitArrivalTurn.FindRecordingById(ids[k], i.Members, null);
                    if (r == null)
                        continue;
                    double lo = bp.UT - ExitSlackSeconds, hi = bp.UT + ExitSlackSeconds;
                    if (r.OrbitSegments != null)
                        for (int s = 0; s < r.OrbitSegments.Count; s++)
                            if (r.OrbitSegments[s].startUT <= hi && r.OrbitSegments[s].endUT >= lo
                                && OrbitArrivalTurn.InDestinationSystem(r.OrbitSegments[s].bodyName, i.LaunchBody, i.ReferenceBodyOf))
                                return true;
                    if (r.TrackSections != null)
                        for (int t = 0; t < r.TrackSections.Count; t++)
                            if (r.TrackSections[t].startUT <= hi && r.TrackSections[t].endUT >= lo
                                && SectionIsAt(r.TrackSections[t], i.LaunchBody, i.ReferenceBodyOf))
                                return true;
                }
            }
            return false;
        }

        private static bool SectionIsAt(TrackSection sec, string body, Func<string, string> refOf)
        {
            string at = sec.frames != null && sec.frames.Count > 0 ? sec.frames[0].bodyName
                : sec.bodyFixedFrames != null && sec.bodyFixedFrames.Count > 0 ? sec.bodyFixedFrames[0].bodyName
                : sec.checkpoints != null && sec.checkpoints.Count > 0 ? sec.checkpoints[0].bodyName
                : null;
            return OrbitArrivalTurn.InDestinationSystem(at, body, refOf);
        }

        private static bool HasExitState(in EligibilityInputs i)
        {
            double exit = i.RecordedSoiExitUT;
            if (double.IsNaN(exit) || double.IsInfinity(exit)
                || !(exit > i.SpanStartUT) || !(exit < i.RecordedArrivalUT))
                return false;
            return ReachesExit(LaunchLegs(i), i.LaunchBody, exit);
        }

        private static bool ReachesExit(IReadOnlyList<OrbitSegment> segs, string launchBody, double exit)
        {
            for (int s = 0; segs != null && s < segs.Count; s++)
            {
                if (!segs[s].isPredicted && segs[s].startUT < exit
                    && Math.Abs(segs[s].endUT - exit) <= ExitSlackSeconds
                    && string.Equals(segs[s].bodyName, launchBody, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        // The orbits that carry the ship out to its exit: the transfer member's own, or, where its recording was cut
        // at the edge, the whole vessel line's.
        private static IReadOnlyList<OrbitSegment> LaunchLegs(in EligibilityInputs i)
        {
            Recording tm = i.TransferMember;
            if (tm == null || i.Members == null || ReachesExit(tm.OrbitSegments, i.LaunchBody, i.RecordedSoiExitUT))
                return tm?.OrbitSegments;
            var legs = new List<OrbitSegment>();
            for (int m = 0; m < i.Members.Count; m++)
                if (i.Members[m]?.OrbitSegments != null
                    && (ReferenceEquals(i.Members[m], tm) || OrbitArrivalTurn.IsSameVesselLine(tm, i.Members[m])))
                    legs.AddRange(i.Members[m].OrbitSegments);
            return legs;
        }

        // Launch-planet data after the ship's exit that the repaid clock leaves psiD off the turned
        // orbits: body-fixed points of any vessel, a predicted fall the playback turns with the planet
        // (owner ruling R4b), and, for the ship's own line, any data at all (it came back).
        private static bool HoldsMisplacedDataAfterExit(Recording r, Recording tm, string launch, double exit,
            Func<string, string> refOf)
        {
            double after = exit + ExitSlackSeconds;
            if ((ReferenceEquals(r, tm) || OrbitArrivalTurn.IsSameVesselLine(tm, r)) && r.OrbitSegments != null)
            {
                for (int s = 0; s < r.OrbitSegments.Count; s++)
                    if (r.OrbitSegments[s].endUT > after
                        && OrbitArrivalTurn.InDestinationSystem(r.OrbitSegments[s].bodyName, launch, refOf))
                        return true;
            }
            if (OrbitArrivalTurn.HasGroundEndingPredictedTailAfter(r, after)
                && OrbitArrivalTurn.InDestinationSystem(r.OrbitSegments[r.OrbitSegments.Count - 1].bodyName, launch, refOf))
                return true;
            if (r.TrackSections == null || r.TrackSections.Count == 0)
                return OrbitArrivalTurn.AnyPointAfter(r.Points, exit,
                    b => OrbitArrivalTurn.InDestinationSystem(b, launch, refOf));
            for (int t = 0; t < r.TrackSections.Count; t++)
            {
                TrackSection sec = r.TrackSections[t];
                if (sec.endUT > after && sec.referenceFrame != ReferenceFrame.OrbitalCheckpoint
                    && SectionIsAt(sec, launch, refOf))
                    return true;
            }
            return false;
        }

        // Every launch-side surface of r is an orbit (the turn's LAN) or body-fixed (the planet).
        private static bool LaunchSurfacesTurn(Recording r, in EligibilityInputs i)
        {
            if (r.TrackSections == null)
                return true;
            for (int t = 0; t < r.TrackSections.Count; t++)
            {
                TrackSection sec = r.TrackSections[t];
                if (sec.referenceFrame == ReferenceFrame.Relative && sec.endUT > i.SpanStartUT
                    && SectionIsAt(sec, i.LaunchBody, i.ReferenceBodyOf)
                    && !OrbitArrivalTurn.RelativeSectionIsBodyFixed(sec, r, i.Members, i.LoopRiders))
                    return false;
            }
            return !OrbitArrivalTurn.HasUnrecordedCoastAfter(r, i.LaunchBody, i.SpanStartUT, i.ReferenceBodyOf);
        }

        // Anything of r at the launch planet the planet itself does not carry: an orbit, or a surface
        // LaunchSurfacesTurn refuses.
        private static bool HoldsLaunchOrbitData(Recording r, in EligibilityInputs i)
        {
            if (r.OrbitSegments != null)
                for (int s = 0; s < r.OrbitSegments.Count; s++)
                    if (r.OrbitSegments[s].endUT > i.SpanStartUT
                        && OrbitArrivalTurn.InDestinationSystem(r.OrbitSegments[s].bodyName, i.LaunchBody, i.ReferenceBodyOf))
                        return true;
            if (r.TrackSections != null)
                for (int t = 0; t < r.TrackSections.Count; t++)
                    if (r.TrackSections[t].endUT > i.SpanStartUT
                        && r.TrackSections[t].referenceFrame == ReferenceFrame.OrbitalCheckpoint
                        && SectionIsAt(r.TrackSections[t], i.LaunchBody, i.ReferenceBodyOf))
                        return true;
            return !LaunchSurfacesTurn(r, i);
        }
    }
}
