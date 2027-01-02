using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        // --- Span-clock primitives (lifted for Mission-level looping; wired in a later phase) ---

        // === Loop seam markers (design-dock-event-graph.md 5.1 / 7.3) ==========================
        // A looping mission whose story crosses a dock has two silent moments: a ghost DOUBLES in
        // size at the dock UT because the partner half materialised (R2), and a ghost VANISHES at
        // its window end because its line was absorbed into a dock this mission does not replay
        // (R3). Both are correct playback; neither is explicable from the screen. A seam marker is
        // a PRECOMPUTED (UT window, kind, string) descriptor attached to the unit at build time, so
        // the per-frame cost is one double comparison against a sorted cursor (design 14).
        //
        // The engine stays Recording-free: the marker carries a FULLY FORMATTED string that the
        // engine passes through opaquely to the policy layer.

        /// <summary>Which silent moment a <see cref="LoopSeamMarker"/> explains. Explicit values:
        /// they appear in log lines and test assertions, so they are part of the diagnostic
        /// contract.</summary>
        internal enum SeamMarkerKind
        {
            /// <summary>R2: the merged stack this member renders grew at the dock because a partner
            /// this mission does NOT replay joined it.</summary>
            MergeAppear = 0,
            /// <summary>R3: this member's line ENDS at a dock whose merged child this mission does
            /// not replay - the vessel did not disappear, it docked and continues elsewhere.</summary>
            DockedVanish = 1,
        }

        /// <summary>
        /// One precomputed loop seam explanation (design 5.1). Value carrier; runtime-only, never
        /// persisted (the unit itself is rebuilt per scene). Emitted once per (marker, unit cycle)
        /// while the shared span clock sits inside [<see cref="SeamUT"/>,
        /// <see cref="WindowEndUT"/>].
        /// </summary>
        internal readonly struct LoopSeamMarker
        {
            internal LoopSeamMarker(
                double seamUT, double windowEndUT, SeamMarkerKind kind, int memberIndex, string text)
            {
                SeamUT = seamUT;
                WindowEndUT = windowEndUT;
                Kind = kind;
                MemberIndex = memberIndex;
                Text = text;
            }

            /// <summary>The dock UT in RECORDED time (the same frame as the span clock's loopUT).</summary>
            internal double SeamUT { get; }

            /// <summary>End of the display window, = <see cref="SeamUT"/> +
            /// <see cref="LoopSeamMarkerBuilder.SeamWindowSeconds"/> of loop time (design Q5).</summary>
            internal double WindowEndUT { get; }

            internal SeamMarkerKind Kind { get; }

            /// <summary>The committed-recording index of the member whose clock carries this marker
            /// (the same index space as <see cref="LoopUnit.MemberIndices"/>).</summary>
            internal int MemberIndex { get; }

            /// <summary>Fully formatted player-facing text ("joined by CD - see mission 'CD
            /// Freighter'"). The engine never parses it.</summary>
            internal string Text { get; }
        }

        /// <summary>
        /// One loop unit: the recordings a looping Mission replays together as a single unit. The
        /// MEMBERS (<see cref="MemberIndices"/>) are the Mission's included through-line legs ONLY;
        /// ride-along debris is NOT a member - it follows its parent member's span clock via the
        /// engine's debris seam (ShouldSourceDebrisFromUnitSpan). Built by
        /// <see cref="MissionLoopUnitBuilder"/> from the Mission's selection, NOT auto-detected. The
        /// whole span [SpanStartUT, SpanEndUT] loops on ONE shared mission clock at
        /// <see cref="CadenceSeconds"/>. Members render concurrently when the shared clock is inside
        /// their own window, debris alongside their parent, exactly like a rewind. Indices are
        /// committed-recording-list indices (the alignment invariant).
        /// </summary>
        internal readonly struct LoopUnit
        {
            /// <summary>A member's trimmed render window [StartUT, EndUT] (interval-level start/end trim).</summary>
            internal readonly struct MemberWindow
            {
                internal MemberWindow(double startUT, double endUT) : this(startUT, endUT, double.NaN, null) { }

                internal MemberWindow(double startUT, double endUT, double recordedEndUT, string nextRecordingId,
                    double seamFromUT = double.NaN, double seamUntilUT = double.NaN, LoopStationApproachPlan stationTail = null,
                    int[] takenOverBy = null)
                {
                    TakenOverBy = takenOverBy;
                    StationTail = stationTail;
                    StartUT = startUT;
                    EndUT = endUT;
                    RecordedEndUT = recordedEndUT;
                    NextRecordingId = nextRecordingId;
                    SeamFromUT = seamFromUT;
                    SeamUntilUT = seamUntilUT;
                }

                internal MemberWindow Held(double seamFromUT, double seamUntilUT)
                    => new MemberWindow(StartUT, EndUT, RecordedEndUT, NextRecordingId, seamFromUT, seamUntilUT, StationTail, TakenOverBy);

                internal MemberWindow BeginningAt(double startUT)
                    => new MemberWindow(System.Math.Min(EndUT, System.Math.Max(StartUT, startUT)), EndUT, RecordedEndUT, NextRecordingId, SeamFromUT, SeamUntilUT, StationTail, TakenOverBy);

                internal MemberWindow TakenOverAtItsEnd(int[] by)
                    => new MemberWindow(StartUT, EndUT, RecordedEndUT, NextRecordingId, SeamFromUT, SeamUntilUT, StationTail, by);

                internal MemberWindow WithRowsMoved(int by)
                    => TakenOverBy == null ? this : TakenOverAtItsEnd(Moved(TakenOverBy, by));

                internal double StartUT { get; }
                internal double EndUT { get; }

                /// <summary>Where the member's own recording ends when it is drawn past that, up to <see cref="EndUT"/>
                /// (<see cref="LoopTails"/>); NaN for every other one.</summary>
                internal double RecordedEndUT { get; }

                /// <summary>The recording that takes over at the end of the tail, null when the flight ends there.</summary>
                internal string NextRecordingId { get; }

                /// <summary>The station of another mission that the tail is of; null for every ship of the flight. Its tail is
                /// drawn only while the real one is gone (<see cref="IsStationTailHidden"/>).</summary>
                internal LoopStationApproachPlan StationTail { get; }

                /// <summary>The member's last sample and the first one of the recordings that take its ship over a moment
                /// later (<see cref="SeamCarry"/>); NaN for a member that does not end at a seam.</summary>
                internal double SeamFromUT { get; }
                internal double SeamUntilUT { get; }

                /// <summary>The members whose windows have begun where this one ends and that its ship goes on in
                /// (<see cref="LoopUnit.TakenOverAtItsEnd"/>); null for a member nothing takes over.</summary>
                internal int[] TakenOverBy { get; }
            }

            // committed index -> trimmed render window. Null / absent = no trim (the member renders
            // its full [rec.StartUT, rec.EndUT], so untrimmed missions behave exactly as before).
            private readonly IReadOnlyDictionary<int, MemberWindow> memberWindows;

            internal LoopUnit(
                int ownerIndex,
                int[] memberIndices,
                double spanStartUT,
                double spanEndUT,
                double cadenceSeconds,
                double phaseAnchorUT)
                : this(ownerIndex, memberIndices, spanStartUT, spanEndUT,
                       cadenceSeconds, phaseAnchorUT, cadenceSeconds, null)
            {
            }

            internal LoopUnit(
                int ownerIndex,
                int[] memberIndices,
                double spanStartUT,
                double spanEndUT,
                double cadenceSeconds,
                double phaseAnchorUT,
                double overlapCadenceSeconds)
                : this(ownerIndex, memberIndices, spanStartUT, spanEndUT,
                       cadenceSeconds, phaseAnchorUT, overlapCadenceSeconds, null)
            {
            }

            internal LoopUnit(
                int ownerIndex,
                int[] memberIndices,
                double spanStartUT,
                double spanEndUT,
                double cadenceSeconds,
                double phaseAnchorUT,
                double overlapCadenceSeconds,
                IReadOnlyDictionary<int, MemberWindow> memberWindows)
                : this(ownerIndex, memberIndices, spanStartUT, spanEndUT, cadenceSeconds,
                       phaseAnchorUT, overlapCadenceSeconds, memberWindows, null)
            {
            }

            internal LoopUnit(
                int ownerIndex,
                int[] memberIndices,
                double spanStartUT,
                double spanEndUT,
                double cadenceSeconds,
                double phaseAnchorUT,
                double overlapCadenceSeconds,
                IReadOnlyDictionary<int, MemberWindow> memberWindows,
                MissionRelaunchSchedule relaunchSchedule)
                : this(ownerIndex, memberIndices, spanStartUT, spanEndUT, cadenceSeconds,
                       phaseAnchorUT, overlapCadenceSeconds, memberWindows, relaunchSchedule,
                       null, null)
            {
            }

            internal LoopUnit(
                int ownerIndex,
                int[] memberIndices,
                double spanStartUT,
                double spanEndUT,
                double cadenceSeconds,
                double phaseAnchorUT,
                double overlapCadenceSeconds,
                IReadOnlyDictionary<int, MemberWindow> memberWindows,
                MissionRelaunchSchedule relaunchSchedule,
                Parsek.Reaim.ReaimMissionPlan? reaimPlan,
                Parsek.Reaim.ReaimWindowPlanner.ReaimWindowSchedule? reaimSchedule,
                IReadOnlyList<LoopCut> loiterCuts = null,
                double arrivalHoldSeconds = 0.0,
                double arrivalHoldAtUT = double.NaN,
                double arrivalAlignPeriodSeconds = double.NaN,
                string arrivalAmberReason = null,
                double launchBodyRotationPeriodSeconds = double.NaN,
                bool launchHoldEngaged = false,
                double recordedSoiExitUT = double.NaN,
                int[] descentMemberIndices = null,
                double recordedDeorbitUT = double.NaN,
                double descentEndUT = double.NaN,
                double destinationBodyRotationPeriodSeconds = double.NaN,
                double loiterPeriodSeconds = double.NaN,
                double captureShiftSeconds = double.NaN,
                double parkingConicEndUT = double.NaN,
                int transferMemberIndex = -1,
                double firstDeorbitLegStartUT = double.NaN,
                double arrivalJointSecondaryPeriodSeconds = double.NaN,
                double arrivalJointSecondaryToleranceSeconds = double.NaN,
                int arrivalJointMaxWholeHoldPeriods = 0,
                string transferMemberRecordingId = null,
                IReadOnlyList<LoopSeamMarker> seamMarkers = null,
                double renderSpanEndUT = double.NaN,
                LoopStationApproachPlan stationApproach = null,
                IReadOnlyDictionary<int, HashSet<uint>> memberHiddenPartPids = null,
                IReadOnlyList<OrbitSegment> transferMemberSegments = null,
                IReadOnlyDictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys = null,
                double unreservedCadenceSeconds = double.NaN,
                double unreservedPhaseAnchorUT = double.NaN,
                ArrivalTurnSource arrivalTurnSource = null,
                DescentCaptureShiftSource descentCaptureShiftSource = null,
                string laterPieceTransferRecordingId = null,
                IReadOnlyList<OrbitSegment> laterPieceTransferSegments = null,
                double launchCutShiftEndUT = double.NaN,
                Func<Parsek.Reaim.MoonWindowTurn, LaunchSideTurn> launchSideTurnOf = null,
                Func<long, LaunchSideTurn> arrivalOrbitTurnOf = null,
                Func<long, LaunchSideTurn> launchOrbitTurnOf = null,
                int[] launchSideMemberIndices = null,
                ArrivalCutShift arrivalCutShift = null,
                EarlierLoopRun earlierRun = null,
                string windowPathMemberId = null,
                bool leavesOutBases = false,
                LoopUnit[] parted = null,
                double lapsLeftOutSeconds = 0.0,
                Parsek.Reaim.SpeedLimits limits = default)
            {
                Limits = limits;
                LapsLeftOutSeconds = lapsLeftOutSeconds;
                this.parted = parted;
                OwnerIndex = ownerIndex;
                MemberIndices = memberIndices ?? System.Array.Empty<int>();
                SpanStartUT = spanStartUT;
                SpanEndUT = spanEndUT;
                CadenceSeconds = cadenceSeconds;
                PhaseAnchorUT = phaseAnchorUT;
                OverlapCadenceSeconds = overlapCadenceSeconds;
                this.memberWindows = memberWindows;
                HasStationTails = HasStationTail(memberWindows);
                RelaunchSchedule = relaunchSchedule;
                ReaimPlan = reaimPlan;
                ReaimSchedule = reaimSchedule;
                MoonLaunch = reaimSchedule.HasValue ? reaimSchedule.Value.MoonLaunch : null;
                LoiterCuts = loiterCuts;
                ArrivalHoldSeconds = arrivalHoldSeconds;
                ArrivalHoldAtUT = arrivalHoldAtUT;
                ArrivalAlignPeriodSeconds = arrivalAlignPeriodSeconds;
                ArrivalAmberReason = arrivalAmberReason;
                LaunchBodyRotationPeriodSeconds = launchBodyRotationPeriodSeconds;
                LaunchHoldEngaged = launchHoldEngaged;
                RecordedSoiExitUT = recordedSoiExitUT;
                DescentMemberIndices = descentMemberIndices;
                RecordedDeorbitUT = recordedDeorbitUT;
                DescentEndUT = descentEndUT;
                DestinationBodyRotationPeriodSeconds = destinationBodyRotationPeriodSeconds;
                LoiterPeriodSeconds = loiterPeriodSeconds;
                CaptureShiftSeconds = captureShiftSeconds;
                ParkingConicEndUT = parkingConicEndUT;
                TransferMemberIndex = transferMemberIndex;
                LaunchSideMemberIndices = launchSideMemberIndices;
                FirstDeorbitLegStartUT = firstDeorbitLegStartUT;
                ArrivalJointSecondaryPeriodSeconds = arrivalJointSecondaryPeriodSeconds;
                ArrivalJointSecondaryToleranceSeconds = arrivalJointSecondaryToleranceSeconds;
                ArrivalJointMaxWholeHoldPeriods = arrivalJointMaxWholeHoldPeriods;
                TransferMemberRecordingId = transferMemberRecordingId;
                SeamMarkers = seamMarkers;
                RenderSpanEndUT = renderSpanEndUT > spanEndUT ? renderSpanEndUT : spanEndUT;
                StationApproach = stationApproach;
                this.memberHiddenPartPids = memberHiddenPartPids;
                TransferMemberSegments = transferMemberSegments;
                LaterPieceTransferRecordingId = laterPieceTransferRecordingId;
                LaterPieceTransferSegments = laterPieceTransferSegments;
                this.reaimMemberKeys = reaimMemberKeys;
                UnreservedCadenceSeconds = unreservedCadenceSeconds;
                UnreservedPhaseAnchorUT = unreservedPhaseAnchorUT;
                ArrivalTurnSource = arrivalTurnSource;
                DescentCaptureShiftSource = descentCaptureShiftSource;
                LaunchCutShiftEndUT = launchCutShiftEndUT;
                LaunchCut = BuildLaunchCutClock(loiterCuts, launchCutShiftEndUT, arrivalCutShift);
                moonTurnClocks = MoonLaunch?.Turns != null && launchSideTurnOf != null
                    ? new MoonTurnClocks(MoonLaunch, launchSideTurnOf, loiterCuts, launchCutShiftEndUT, LaunchCut, arrivalCutShift)
                    : null;
                moonWaitClocks = MoonLaunch != null && MoonLaunch.Pad != null
                    ? new MoonWaitClocks(MoonLaunch, loiterCuts, launchCutShiftEndUT, moonTurnClocks, arrivalCutShift)
                    : null;
                climbClocks = MoonLaunch?.Climb != null && moonTurnClocks != null && reaimPlan.HasValue
                    ? new ClimbClocks(MoonLaunch, launchSideTurnOf, loiterCuts, reaimPlan.Value.RecordedSoiExitUT, arrivalCutShift) : null;
                arrivalTurnClocks = arrivalOrbitTurnOf != null || launchOrbitTurnOf != null
                    ? new ArrivalTurnClocks(arrivalOrbitTurnOf, launchOrbitTurnOf) : null;
                EarlierRun = earlierRun;
                this.windowPathMemberId = windowPathMemberId;
                PathClock = relaunchSchedule == null && (MoonLaunch == null || MoonLaunch.Ground != null) && reaimPlan.HasValue
                    && reaimSchedule.HasValue && reaimSchedule.Value.Paths != null
                    ? new WindowPathLaunches(reaimSchedule.Value.Paths, MoonLaunch) : null;
                LeavesOutBases = leavesOutBases;
                Launches = relaunchSchedule != null ? new ListedLaunches(relaunchSchedule, spanStartUT, spanEndUT)
                    : PathClock != null ? PathClock
                    : MoonLaunch != null ? new MoonLaunches(MoonLaunch, phaseAnchorUT, cadenceSeconds)
                    : (LaunchTimings)new EvenLaunches();
                (Launches as SteppedLaunches)?.Bind(this);
            }

            private LoopUnit(
                in LoopUnit from, LoopStationApproachPlan stationApproach, uint[] stationsAsRecorded, uint[] stationsOnceAsRecorded, OwnShips ownShips)
            {
                this = from;
                StationApproach = stationApproach;
                StationsAsRecorded = stationsAsRecorded;
                StationsOnceAsRecorded = stationsOnceAsRecorded;
                OwnShips = ownShips;
                if (ownShips != null)
                    EarlierRun = from.EarlierRun?.WithPidsOf(ownShips);
            }

            private LoopUnit(in LoopUnit from, IReadOnlyDictionary<int, MemberWindow> memberWindows)
            {
                this = from;
                this.memberWindows = memberWindows;
                HasStationTails = HasStationTail(memberWindows);
            }

            private LoopUnit(in LoopUnit from, int rowsMovedBy)
            {
                this = from;
                this.rowsMovedBy += rowsMovedBy;
                OwnerIndex += rowsMovedBy;
                flightOwnerIndex += rowsMovedBy;
                MemberIndices = Moved(from.MemberIndices, rowsMovedBy);
                memberWindows = Moved(from.memberWindows, rowsMovedBy, w => w.WithRowsMoved(rowsMovedBy));
                memberHiddenPartPids = Moved(from.memberHiddenPartPids, rowsMovedBy);
                DescentMemberIndices = Moved(from.DescentMemberIndices, rowsMovedBy);
                LaunchSideMemberIndices = Moved(from.LaunchSideMemberIndices, rowsMovedBy);
                TransferMemberIndex = from.TransferMemberIndex < 0 ? from.TransferMemberIndex : from.TransferMemberIndex + rowsMovedBy;
                StationApproach = LoopStationApproachPlan.WithRowsMoved(from.StationApproach, rowsMovedBy);
                EarlierRun = from.EarlierRun?.WithRowsMoved(rowsMovedBy);
                ShipOnItsWay = from.ShipOnItsWay?.WithRowsMoved(rowsMovedBy);
            }

            private LoopUnit(in LoopUnit from, EarlierLoopRun shipOnItsWay)
            {
                this = from;
                ShipOnItsWay = shipOnItsWay;
            }

            private LoopUnit(in LoopUnit from, double laterSeconds, EarlierLoopRun after)
            {
                this = from;
                double startUT = from.SpanStartUT + laterSeconds, step = from.OverlapCadenceSeconds;
                SpanStartUT = startUT;
                PhaseAnchorUT = from.PhaseAnchorUT + laterSeconds;
                CadenceSeconds = System.Math.Ceiling((from.SpanEndUT - startUT) / step) * step;
                EarlierRun = after;
                var windows = new Dictionary<int, MemberWindow>();
                foreach (KeyValuePair<int, MemberWindow> of in from.memberWindows)
                    windows[of.Key] = of.Value.BeginningAt(startUT);
                memberWindows = windows;
                Launches = new EvenLaunches();
                ((EvenLaunches)Launches).Bind(this);
            }

            private LoopUnit(in LoopUnit from, int ownerIndex, int[] memberIndices, int flightOwnerIndex)
            {
                this = from;
                OwnerIndex = ownerIndex;
                MemberIndices = memberIndices;
                this.flightOwnerIndex = flightOwnerIndex;
            }

            private LoopUnit(in LoopUnit from, LaunchTimings launches)
            {
                this = from;
                Launches = launches;
            }

            /// <summary>This unit with what its launches answer for the run it stands behind
            /// (<see cref="LaunchTimings.EndedLaunch"/>). Pure.</summary>
            internal LoopUnit WithLaunches(LaunchTimings launches) => new LoopUnit(this, launches);

            /// <summary>This unit's clock for some of its members: a run is finished by all the ships of a flight on the clock
            /// it was started with, and from the next launch on each has a unit of its own (<see cref="Parted"/>). Pure.</summary>
            /// <param name="flightOwnerIndex"><see cref="FlightOwnerIndex"/></param>
            internal LoopUnit WithRowsOf(int ownerIndex, int[] memberIndices, int flightOwnerIndex)
                => new LoopUnit(this, ownerIndex, memberIndices, flightOwnerIndex);

            /// <summary>This unit, which launches on even steps faster than one flight lasts, without the first
            /// <paramref name="laterSeconds"/> of its recording, after <paramref name="after"/>: every launch keeps its number
            /// and the time it plays each moment at, so the ships past that beginning fly on and no other one is seen. Pure.</summary>
            internal LoopUnit BeginningLater(double laterSeconds, EarlierLoopRun after) => new LoopUnit(this, laterSeconds, after);

            /// <summary>This unit's run until <paramref name="untilUT"/>, after which nothing leaves any more: the same recordings on a
            /// clock whose first launch never comes. Pure.</summary>
            internal LoopUnit UntilItsRunIsOver(double untilUT)
                => new LoopUnit(OwnerIndex, MemberIndices, SpanStartUT, SpanEndUT, CadenceSeconds, double.PositiveInfinity, CadenceSeconds, memberWindows,
                    null, null, null, earlierRun: new EarlierLoopRun(this, untilUT, untilUT));

            private readonly int? flightOwnerIndex;

            /// <summary>The owner of the unit whose ship the flight is timed for: the same for all units of one flight whose ships
            /// part (<see cref="Parted"/>), and <see cref="OwnerIndex"/> on every other unit.</summary>
            internal int FlightOwnerIndex => flightOwnerIndex ?? OwnerIndex;

            private readonly LoopUnit[] parted;

            /// <summary>The units of the ships that part from this one's and go their own way round the Sun, each launching
            /// where it parts (<see cref="LaunchPlan.Parted"/>): units of the set like any other. Empty on every other unit.
            /// Runtime-only, never persisted.</summary>
            internal IReadOnlyList<LoopUnit> Parted => parted ?? System.Array.Empty<LoopUnit>();

            private static int[] Moved(int[] rows, int by) => rows == null ? null : System.Array.ConvertAll(rows, i => i + by);

            private static IReadOnlyDictionary<int, T> Moved<T>(IReadOnlyDictionary<int, T> byRow, int by, System.Func<T, T> each = null)
            {
                if (byRow == null)
                    return null;
                var moved = new Dictionary<int, T>(byRow.Count);
                foreach (KeyValuePair<int, T> row in byRow)
                    moved[row.Key + by] = each == null ? row.Value : each(row.Value);
                return moved;
            }

            /// <summary>This unit on rows that all stand <paramref name="by"/> places later: what a further ship of a flight
            /// (<see cref="ShipUnits"/>) flew before the committed list, which its rows follow, grew. The clock is the
            /// same object. Never for a unit with seam lines or one that draws each launch: they hold rows of their
            /// own, and no further ship has them. Pure.</summary>
            internal LoopUnit WithRowsMoved(int by) => by == 0 ? this : new LoopUnit(this, by);

            // How far the rows moved since the unit was built: its clocks and its plan's pieces are shared with the
            // unit it was, and name the rows by their old places.
            private readonly int rowsMovedBy;

            /// <summary>The place now of a row that <see cref="ReaimPlan"/> names.</summary>
            internal int RowOfPlan(int index) => index < 0 ? index : index + rowsMovedBy;

            /// <summary><see cref="LaunchCutForCycle"/> and <see cref="LaunchCutAt"/> for the recording in row
            /// <paramref name="index"/>, -1 for the ship.</summary>
            internal LaunchCutClock LaunchCutForCycle(long cycle, int index) => ForRow(LaunchCutForCycle(cycle), index);
            internal LaunchCutClock LaunchCutAt(double liveUT, int index) => ForRow(LaunchCutAt(liveUT), index);
            internal LaunchCutClock LaunchCutOf(int index) => ForRow(LaunchCut, index);

            private LaunchCutClock ForRow(LaunchCutClock clock, int index)
                => clock?.ForIndex(index < 0 ? index : index - rowsMovedBy);

            /// <summary>This unit, on the same clock, with other station approaches. Pure.</summary>
            internal LoopUnit WithStationApproach(LoopStationApproachPlan stationApproach)
                => new LoopUnit(this, stationApproach, StationsAsRecorded, StationsOnceAsRecorded, OwnShips);

            /// <summary>The vessels no ghost of this loop is drawn beside where the real one is: the stations it flies to as
            /// its recordings left them, the real ones being elsewhere (<see cref="StationsAsFlown"/>), and the ships that came
            /// with the flight (<see cref="OwnShips"/>). Null for none and for a route. Runtime-only.</summary>
            internal uint[] StationsAsRecorded { get; }

            /// <summary>Those this run docks with as recorded at one dock and as the real one at another; null for none
            /// (<see cref="LoopUnitSet.StationsAsRecordedAt"/> says when). Runtime-only.</summary>
            internal uint[] StationsOnceAsRecorded { get; }

            /// <summary>The ships that came with the flight of a loop; null for a route and for a run that ends as it left on
            /// an earlier timing. Runtime-only.</summary>
            internal OwnShips OwnShips { get; }

            internal LoopUnit WithVesselsAsRecorded(uint[] pids, OwnShips ownShips, uint[] atOneDock = null)
                => new LoopUnit(this, StationApproach, pids, atOneDock, ownShips);

            // A run being finished answers for itself (LoopUnitSet.TimedAt). Not a ship it docks with: it ends as it left.
            internal LoopUnit WithPidsOf(OwnShips ownShips)
            {
                HashSet<uint> pids = ownShips.Pids();
                for (LoopStationApproachPlan dock = StationApproach; dock != null; dock = dock.Next)
                    pids.Remove(dock.StationPid);
                pids.UnionWith(StationsAsRecorded ?? Array.Empty<uint>());
                return new LoopUnit(this, StationApproach, pids.Count > 0 ? new List<uint>(pids).ToArray() : null, StationsOnceAsRecorded, OwnShips);
            }

            /// <summary>This unit with those of another ship of its flight. Pure.</summary>
            internal LoopUnit WithVesselsAsRecordedOf(in LoopUnit first)
                => new LoopUnit(this, StationApproach, first.StationsAsRecorded, first.StationsOnceAsRecorded, first.OwnShips);

            /// <summary>When this unit launches, whichever schedule times it. A new reader asks this,
            /// not <see cref="RelaunchSchedule"/>, <see cref="ReaimSchedule"/> or <see cref="MoonLaunch"/>.
            /// Runtime-only, never persisted.</summary>
            internal LaunchTimings Launches { get; }

            // The whole flight's unit (OfFlight): this ship's own, counted in the flight's launches.
            private LoopUnit(in LoopUnit own, FlightShips ships)
            {
                this = own;
                Ships = ships;
                CadenceSeconds = own.CadenceSeconds / ships.Count;
                Launches = new ShipLaunches(ships, CadenceSeconds);
                if (!double.IsNaN(ships.PhaseAnchorBeforeUT))
                {
                    // Its numbers run on over the hand-over (FlightShips): there is no earlier clock left to count on first.
                    PhaseAnchorUT = ships.PhaseAnchorBeforeUT;
                    EarlierRun = null;
                }
            }

            /// <summary>The ships of the flight when this unit counts the launches of all of them
            /// (<see cref="OfFlight"/>), as a supply route's clock does; null on every unit that is drawn.
            /// What depends on the launch (its hold, its descent, its moon's time) is then asked of the
            /// ship that flies it.</summary>
            internal FlightShips Ships { get; }

            /// <summary>This recorded flight's unit restated for all its <paramref name="ships"/>: the same
            /// span, with <see cref="Launches"/> and <see cref="CadenceSeconds"/> those of the whole
            /// flight.</summary>
            internal LoopUnit OfFlight(FlightShips ships) => new LoopUnit(this, ships);

            /// <summary>The launches again when every window flies a path of its own (<see cref="Reaim.WindowPaths"/>),
            /// for the clock that goes with them; null on every other unit. Runtime-only, never persisted.</summary>
            internal WindowPathLaunches PathClock { get; }

            /// <summary>The recorded instant a ship that is at the target later or earlier than the loop time gets
            /// there at, and the recording that flies to it.</summary>
            internal double AimedArrivalUT => PathClock != null ? ReaimPlan.Value.RecordedArrivalUT : ArrivalHoldAtUT;
            internal string AimedArrivalMemberId => PathClock != null ? windowPathMemberId : ArrivalTurnSource?.HeldShipId;
            private readonly string windowPathMemberId;

            /// <summary>The recorded instant the ship leaves the orbit round the target at that it waits in, on a
            /// unit whose ship is at the target off the loop time too (<see cref="PathClock"/>): the clock stands
            /// at two instants there. NaN on every other unit; one that has the wait alone names it as
            /// <see cref="AimedArrivalUT"/>.</summary>
            internal double OrbitWaitUT
                => PathClock != null && ArrivalTurnSource != null && ArrivalHoldAtUT > AimedArrivalUT + 1.0
                    ? ArrivalHoldAtUT : double.NaN;

            /// <summary>The recording that flies on while the clock stands at <paramref name="loopUT"/>.</summary>
            internal string ShipThatFliesOnAt(double loopUT)
                => !double.IsNaN(OrbitWaitUT) && loopUT > AimedArrivalUT ? ArrivalTurnSource.HeldShipId : AimedArrivalMemberId;

            /// <summary>The run this loop or route was flying when its timing rules changed, finished on the
            /// timing it was started with; null on every other unit. Runtime-only, never persisted.</summary>
            internal EarlierLoopRun EarlierRun { get; }

            /// <summary>The run in the air of a supply route as it is drawn, where a station was moved since it left: the same
            /// launches by the same numbers, on the path of that time. The launches and the holds are this unit's
            /// all the same: what draws asks for it (<see cref="At"/>), and what pays a dock (<c>RouteLoopClock.DockCycleIndexAt</c>). So is a loop's ship that was up when the speed limits grew
            /// with the home planet and left its launches as they were. Null on every other unit. Runtime-only, never persisted.</summary>
            internal EarlierLoopRun ShipOnItsWay { get; }

            internal LoopUnit WithShipOnItsWay(EarlierLoopRun run) => new LoopUnit(this, run);

            /// <summary>The flight met a vessel standing on the ground, which 1.0.5 refused to time.
            /// Runtime-only, never persisted.</summary>
            internal bool LeavesOutBases { get; }

            /// <summary>The whole laps left out before the span, for a loop that begins in orbit and lands on the first
            /// pass (<c>MissionLoopUnitBuilder.FirstPassLanding</c>); 0 on every other unit. Runtime-only, never persisted.</summary>
            internal double LapsLeftOutSeconds { get; }

            /// <summary>The speeds its launches are aimed by (<c>LaunchPlanRequest.Limits</c>): a run finished on the timing of an
            /// earlier release has those of the stock system. Runtime-only, never persisted.</summary>
            internal Parsek.Reaim.SpeedLimits Limits { get; }

            /// <summary>The unit whose clock runs at <paramref name="ut"/>: the one that finishes
            /// <see cref="EarlierRun"/> until that run ends, or draws <see cref="ShipOnItsWay"/>, else this one. Pure.</summary>
            internal LoopUnit At(double ut) => EarlierRunAt(ut)?.Unit ?? this;

            /// <summary>The run that is still being finished at <paramref name="ut"/>, the first of a chain of them
            /// (<see cref="BeginningLater"/>); null when this unit's own clock runs. Pure.</summary>
            internal EarlierLoopRun EarlierRunAt(double ut)
            {
                if (Launches?.EndedLaunch >= 0)
                    return null;
                EarlierLoopRun flying = null;
                for (EarlierLoopRun run = EarlierRun; run != null && ut < run.UntilUT; run = run.Unit.EarlierRun)
                    flying = run;
                return flying ?? (ShipOnItsWay != null && ut < ShipOnItsWay.UntilUT ? ShipOnItsWay : null);
            }

            private readonly MoonWaitClocks moonWaitClocks;
            private readonly MoonTurnClocks moonTurnClocks;
            private readonly ClimbClocks climbClocks;
            private readonly ArrivalTurnClocks arrivalTurnClocks;

            /// <summary>True when each launch waits its own time at the moon it starts from, or turns its
            /// launch or its arrival orbits by its own angle, so the shift is a question about one
            /// cycle.</summary>
            internal bool LaunchCutVariesByCycle
                => climbClocks != null || moonWaitClocks != null || moonTurnClocks != null || arrivalTurnClocks != null || DrawsEachLaunch;

            /// <summary>True on a tour, where each launch draws every recording its own way
            /// (<see cref="PathOf"/>).</summary>
            internal bool DrawsEachLaunch => RelaunchSchedule != null && RelaunchSchedule.DrawsEachLaunch;

            /// <summary>True when the launches meet the real station this recording is of (<see cref="MissionRelaunchSchedule.StationsMet"/>).</summary>
            internal bool MeetsTheStationOf(string recordingId) => RelaunchSchedule?.StationsMet?.Contains(recordingId) == true;

            /// <summary>True when a launch flies orbits of its own between planets: aimed for its window, or for its
            /// launch of a tour.</summary>
            internal bool FliesAimedOrbits => IsReaim || DrawsEachLaunch;

            /// <summary>True when the way differs from launch to launch, in length too: a window's own path, or
            /// a tour's. The clock may then stand for a time that the plan does not give as a number.</summary>
            internal bool FliesOwnPaths => PathClock != null || DrawsEachLaunch;

            /// <summary>The body those orbits go round, null on a unit with none.</summary>
            internal string AimedRootBody => DrawsEachLaunch ? RelaunchSchedule.AimedRootBody
                : ReaimPlan.HasValue ? ReaimPlan.Value.CommonAncestor : null;

            /// <summary>True when the body-fixed samples are shifted by <see cref="LaunchCutForCycle"/>, false when by what
            /// the launch of a schedule re-timed.</summary>
            internal bool TakesLaunchCut => RelaunchSchedule == null || DrawsEachLaunch;

            /// <summary>How launch <paramref name="launch"/> of a tour draws the recordings; null when there is no such
            /// launch, and on every other unit. Pure.</summary>
            internal ILaunchPath PathOf(long launch)
                => DrawsEachLaunch && RelaunchSchedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing) ? timing.Path : null;

            /// <summary>
            /// The body-fixed shift clock of cycle <paramref name="cycle"/>: <see cref="LaunchCut"/>, or,
            /// on a moon launch that waits in its parking orbit, that cycle's wait on top; with the turn of
            /// that cycle's arrival orbits (<see cref="ArrivalTurnClocks"/>). Pure apart from the
            /// resolver's cache.
            /// </summary>
            internal LaunchCutClock LaunchCutForCycle(long cycle)
                => DrawsEachLaunch ? PathOf(cycle)?.Clock
                    : arrivalTurnClocks != null
                    ? arrivalTurnClocks.ForCycle(cycle, LaunchSideClock(cycle)) : LaunchSideClock(cycle);

            private LaunchCutClock LaunchSideClock(long cycle)
                => climbClocks != null ? climbClocks.ForCycle(cycle)
                    : moonWaitClocks != null ? moonWaitClocks.ForCycle(cycle)
                    : moonTurnClocks != null ? moonTurnClocks.ForCycle(cycle) : LaunchCut;

            /// <summary><see cref="LaunchCutForCycle"/> of the cycle flying at
            /// <paramref name="liveUT"/>. Pure.</summary>
            internal LaunchCutClock LaunchCutAt(double liveUT)
            {
                if (!LaunchCutVariesByCycle)
                    return LaunchCut;
                long cycle = ResolveReaimWindow(this, liveUT);
                return cycle < 0 ? LaunchCut : LaunchCutForCycle(cycle);
            }

            /// <summary>
            /// Where the launch-side loiter cut's body-fixed shift ends
            /// (<see cref="ResolveLaunchCutShiftSeconds"/>, decided by
            /// <see cref="DecideLaunchCutShiftEndUT"/>): the recorded sphere-of-influence exit of a
            /// re-aimed loop that cuts its parking orbit at the launch planet, NaN (no shift) on every
            /// other unit. Runtime-only, never persisted.
            /// </summary>
            internal double LaunchCutShiftEndUT { get; }

            /// <summary>The same decision with its cuts, as the shift of any recorded time, and the shift
            /// before a cut parking orbit at the target (<see cref="DecideArrivalCutShift"/>); null on a unit
            /// with neither. Runtime-only, never persisted.</summary>
            internal LaunchCutClock LaunchCut { get; }

            /// <summary>
            /// The per-window capture shift source (W1 landings PR A3,
            /// <see cref="GhostPlaybackLogic.DescentCaptureShiftSource"/>): set only on an engaged
            /// parking-path descent unit, so its trigger and loiter clamps read each window's
            /// applied shift (<see cref="ResolveDescentCaptureShiftSeconds"/>). Null on every other
            /// unit, which keeps <see cref="CaptureShiftSeconds"/>. Runtime-only, never persisted.
            /// </summary>
            internal DescentCaptureShiftSource DescentCaptureShiftSource { get; }

            /// <summary>
            /// The per-window arrival turn source (W1 landings PR C): the one object every clock
            /// reader of this unit asks for psi_N, so the hold each reader adds
            /// (<see cref="ApplyArrivalTurnToHold"/>) and the launch advance each reads are the same.
            /// Set only on a landing-turn unit, and on a departure-turn unit while that switch is on
            /// (<c>MissionLoopUnitBuilder.BuildWindowTurnSource</c>); null on every other unit
            /// (no turn, every clock byte-identical); never persisted.
            /// </summary>
            internal ArrivalTurnSource ArrivalTurnSource { get; }

            /// <summary>
            /// The per-window launch offsets of a flight that starts at a moon
            /// (<see cref="Parsek.Reaim.MoonLaunchPlanner"/>, owner ruling 2026-12-22), read off the
            /// schedule the resolver departs by, so the clock and the drawn transfer cannot disagree.
            /// Every reader that turns a cycle into a live UT goes through
            /// <see cref="PhaseAnchorForCycle"/>; null on every other unit (even steps of
            /// <see cref="CadenceSeconds"/>).
            /// </summary>
            internal Parsek.Reaim.MoonLaunchTiming MoonLaunch { get; }

            /// <summary>The anchor cycle <paramref name="cycle"/>'s recorded timeline counts from once
            /// the ship has left its launch body: <c>anchor + cycle * cadence + (recorded - span start)</c>
            /// is the live UT of a recorded instant there, up to the target on a unit with paths of its own
            /// (<see cref="PathClock"/>). On a moon launch that waits in its parking
            /// orbit the wait is in it, so the launch itself is <see cref="LaunchUTForCycle"/>. It is
            /// <see cref="PhaseAnchorUT"/> itself on every other unit. Pure.</summary>
            internal double PhaseAnchorForCycle(long cycle)
            {
                return MoonLaunch == null && PathClock == null
                    ? PhaseAnchorUT : PhaseAnchorUT + WindowAnchorOffsetSeconds(cycle);
            }

            /// <summary>What a moon launch's window, or a window's own path, adds to <see cref="PhaseAnchorUT"/> in
            /// <see cref="PhaseAnchorForCycle"/>; 0 on every other unit. Pure.</summary>
            internal double WindowAnchorOffsetSeconds(long cycle)
            {
                if (PathClock != null)
                    return PathClock.OffsetSeconds(cycle);
                if (MoonLaunch == null)
                    return 0.0;
                Parsek.Reaim.MoonWindow w = MoonLaunch.WindowAt(cycle);
                return w.LaunchOffsetSeconds + w.WaitSeconds;
            }

            /// <summary>The live UT cycle <paramref name="cycle"/> launches (its recorded span start). Pure.</summary>
            internal double LaunchUTForCycle(long cycle)
            {
                if (PathClock != null)
                    return PathClock.LaunchUT(cycle);
                return PhaseAnchorUT
                    + (cycle * CadenceSeconds + (MoonLaunch != null ? MoonLaunch.LaunchOffsetSeconds(cycle) : 0.0));
            }

            /// <summary>
            /// The cadence this unit would run without the landing room reserve (W1 landings PR M,
            /// <c>ReaimWindowPlanner.ReserveLandingHoldRoom</c>): set only when the reserve raised
            /// <see cref="CadenceSeconds"/> to a larger multiple of the synodic period, NaN on every
            /// other unit. A supply route whose loop cursors were counted on this clock (every route
            /// saved before the reserve) converts them through it
            /// (<c>RouteOrchestrator.ReconcileCursorClock</c>).
            /// </summary>
            internal double UnreservedCadenceSeconds { get; }

            /// <summary>The phase anchor that goes with <see cref="UnreservedCadenceSeconds"/>
            /// (pad-aligned when today's unit was), NaN when the cadence is not reserved.</summary>
            internal double UnreservedPhaseAnchorUT { get; }

            /// <summary>True when the landing room reserve raised this unit's cadence.</summary>
            internal bool IsCadenceReserved =>
                !double.IsNaN(UnreservedCadenceSeconds) && UnreservedCadenceSeconds > 0.0
                && !double.IsNaN(UnreservedPhaseAnchorUT);

            // member recording id -> its re-aim cache token, computed once per member when the unit is
            // built (MissionLoopUnitBuilder.BuildReaimMemberKeys). Null on a non-re-aim / hand-built unit.
            private readonly IReadOnlyDictionary<string, Parsek.Reaim.ReaimMemberKey> reaimMemberKeys;

            /// <summary>
            /// The re-aim cache token of member <paramref name="memberId"/>: the one the builder computed
            /// for this unit (an O(1) lookup, the same token for every reader of the unit), or, for a
            /// unit built without tokens (a hand-built unit in a test), one computed now from
            /// <paramref name="memberSegments"/>. An ineligible token on a non-re-aim unit.
            /// </summary>
            internal Parsek.Reaim.ReaimMemberKey ResolveReaimMemberKey(
                string memberId, IReadOnlyList<OrbitSegment> memberSegments)
            {
                if (memberId != null && reaimMemberKeys != null
                    && reaimMemberKeys.TryGetValue(memberId, out Parsek.Reaim.ReaimMemberKey key))
                    return key;
                if (!ReaimPlan.HasValue || !ReaimSchedule.HasValue)
                    return new Parsek.Reaim.ReaimMemberKey(memberId, false, 0UL);
                return Parsek.Reaim.ReaimMemberKey.Compute(
                    memberId, memberSegments, ReaimPlan.Value, ReaimSchedule.Value);
            }

            /// <summary>True when the builder computed a re-aim token for <paramref name="memberId"/>.</summary>
            internal bool HasReaimMemberKey(string memberId)
                => memberId != null && reaimMemberKeys != null && reaimMemberKeys.ContainsKey(memberId);

            // committed index -> part persistentIds the member's ghost hides (a supply route's
            // docked stretch at a middle stop draws only the transporter). Null = none.
            private readonly IReadOnlyDictionary<int, HashSet<uint>> memberHiddenPartPids;

            /// <summary>The part persistentIds <paramref name="committedIndex"/>'s ghost hides
            /// while this unit replays it (false when it hides none).</summary>
            internal bool TryGetMemberHiddenPartPids(int committedIndex, out HashSet<uint> pids)
            {
                pids = null;
                return memberHiddenPartPids != null
                    && memberHiddenPartPids.TryGetValue(committedIndex, out pids)
                    && pids != null && pids.Count > 0;
            }

            /// <summary>
            /// This member's trimmed render START (interval-level start-trim), or <paramref name="fallback"/>
            /// (the recording's own StartUT) when the member is not trimmed. Drives the member's render
            /// window in every scene driver, so dropping a vessel's leading interval starts it later.
            /// </summary>
            internal double MemberStartUT(int committedIndex, double fallback)
                => memberWindows != null && memberWindows.TryGetValue(committedIndex, out MemberWindow w)
                    ? w.StartUT : fallback;

            /// <summary>This member's trimmed render END, or <paramref name="fallback"/> (the recording's EndUT) when untrimmed.</summary>
            internal double MemberEndUT(int committedIndex, double fallback)
                => memberWindows != null && memberWindows.TryGetValue(committedIndex, out MemberWindow w)
                    ? w.EndUT : fallback;

            /// <summary>
            /// Is this member's ship between the last sample of its recording and the next recording of its flight at
            /// <paramref name="loopUT"/>? The map, the Tracking Station and the Space Center draw it at that sample
            /// (<paramref name="heldUT"/>) until the next recording starts.
            /// </summary>
            internal bool IsHeldAtSeam(int committedIndex, double loopUT, out double heldUT)
            {
                MemberWindow w = default(MemberWindow);
                bool held = memberWindows != null && memberWindows.TryGetValue(committedIndex, out w)
                    && loopUT > w.SeamFromUT && loopUT < w.SeamUntilUT;
                heldUT = held ? w.SeamFromUT : double.NaN;
                return held;
            }

            /// <summary>
            /// The members that take this one's ship over, when the clock stands at the very end of its window; null anywhere
            /// else. The end belongs to both windows, so a ship that waits there is in the two of them for as long as it waits.
            /// </summary>
            internal int[] TakenOverAtItsEnd(int committedIndex, double loopUT)
                => memberWindows != null && memberWindows.TryGetValue(committedIndex, out MemberWindow w) && w.TakenOverBy != null
                    && System.Math.Abs(loopUT - w.EndUT) <= LoopTiming.BoundaryEpsilon ? w.TakenOverBy : null;

            /// <summary>True when a member is drawn past the end of its recording (<see cref="LoopTails"/>):
            /// until <paramref name="untilUT"/>, where <paramref name="nextRecordingId"/> takes over.</summary>
            internal bool TryGetDrawnTail(int committedIndex, out double untilUT, out string nextRecordingId)
            {
                MemberWindow w = default(MemberWindow);
                bool has = memberWindows != null && memberWindows.TryGetValue(committedIndex, out w) && w.EndUT > w.RecordedEndUT;
                untilUT = has ? w.EndUT : double.NaN;
                nextRecordingId = has ? w.NextRecordingId : null;
                return has;
            }

            private static bool HasStationTail(IReadOnlyDictionary<int, MemberWindow> windows)
            {
                if (windows != null)
                    foreach (KeyValuePair<int, MemberWindow> of in windows)
                        if (of.Value.StationTail != null)
                            return true;
                return false;
            }

            /// <summary>Whether some member is a station of another mission that is drawn past the end of its recording.</summary>
            internal bool HasStationTails { get; }

            /// <summary>The station whose tail <paramref name="committedIndex"/> plays at <paramref name="loopUT"/>, past the end
            /// of its recording; null for every other member and moment. Pure.</summary>
            internal LoopStationApproachPlan StationTailAt(int committedIndex, double loopUT)
                => HasStationTails && memberWindows.TryGetValue(committedIndex, out MemberWindow w) && loopUT > w.RecordedEndUT
                    ? w.StationTail : null;

            /// <summary>This unit, on the same clock, with its members drawn at other times. Pure.</summary>
            internal LoopUnit WithMemberWindows(IReadOnlyDictionary<int, MemberWindow> windows) => new LoopUnit(this, windows);

            /// <summary>Earliest member's committed-recording index (owns the span clock).</summary>
            internal int OwnerIndex { get; }

            /// <summary>Committed-recording indices of all members (mission legs + ride-along debris), StartUT order.</summary>
            internal int[] MemberIndices { get; }

            /// <summary>Min member StartUT.</summary>
            internal double SpanStartUT { get; }

            /// <summary>
            /// The TIMING span's end: the latest RECORDED member end
            /// (<see cref="PredictedEndingTakeover.ResolveRecordedEndUT"/>, window-clipped). A predicted tail is left out, so no
            /// clock, cadence, first-play floor or route delivery moves with it (owner ruling
            /// 2026-11-24); the member's own window (<see cref="MemberEndUT"/>) still holds the tail.
            /// </summary>
            internal double SpanEndUT { get; }

            /// <summary>
            /// The latest DRAWN member end, predicted tails included: never before
            /// <see cref="SpanEndUT"/>, and equal to it on a unit with no tail past the span.
            /// </summary>
            internal double RenderSpanEndUT { get; }

            /// <summary>True when some member is drawn past the timing span (a predicted fall).</summary>
            internal bool HasLoopFalls => RenderSpanEndUT > SpanEndUT + LoopTiming.BoundaryEpsilon;

            /// <summary>
            /// Span-clock cadence: the Mission's loop period raised to at least the span so a SINGLE
            /// span instance never truncates (Auto = span). Consumed by the single-instance scenes
            /// (KSC, Tracking Station) and the flight engine's no-overlap branch via
            /// <see cref="TryComputeSpanLoopUT"/>. NOT the true launch cadence: when the user period
            /// is shorter than the span the mission overlaps itself instead (see
            /// <see cref="OverlapCadenceSeconds"/>); this field stays at the span so the
            /// single-instance scenes keep showing the whole mission.
            /// </summary>
            internal double CadenceSeconds { get; }

            /// <summary>The UT the loop phase is measured from (elapsed = currentUT - PhaseAnchorUT). Equals <see cref="SpanStartUT"/> when no explicit anchor was supplied, which preserves the old absolute-phase behavior.</summary>
            internal double PhaseAnchorUT { get; }

            /// <summary>
            /// True launch-to-launch cadence for MISSION self-overlap: the Mission's loop period
            /// (Auto = the global auto-loop interval, NOT the span), cap-clamped so
            /// <c>ceil(span / cadence)</c> stays within
            /// <see cref="GhostPlayback.MaxOverlapMissionInstances"/>. When this is SHORTER than the
            /// span the flight engine relaunches the whole mission every
            /// <see cref="OverlapCadenceSeconds"/> seconds, so several staggered instances of the
            /// mission play concurrently (exactly like a single recording with period &lt; duration).
            /// When it is &gt;= the span there is no self-overlap and the engine falls back to the
            /// single span-clock instance. Defaults to <see cref="CadenceSeconds"/> for the
            /// non-overlapping constructor so legacy callers keep the single-instance behavior.
            /// </summary>
            internal double OverlapCadenceSeconds { get; }

            /// <summary>
            /// The zero-drift per-window relaunch schedule for a phase-locked, drifting
            /// (multi-constraint incommensurate) Mission, or NULL for every other config (the common
            /// case). When non-null the span clock relaunches the mission at the schedule's
            /// non-uniform UTs instead of the uniform <see cref="PhaseAnchorUT"/> +
            /// n*<see cref="CadenceSeconds"/>, so each relaunch stays celestially within tolerance
            /// instead of drifting (docs/dev/plans/zero-drift-reschedule.md). INVARIANT: a unit with a
            /// non-null schedule is non-overlapping (<see cref="UnitMemberOverlaps"/> false), so the
            /// overlap engine path never sees one. Null keeps the existing uniform-cadence behavior
            /// byte-identical.
            /// </summary>
            internal MissionRelaunchSchedule RelaunchSchedule { get; }

            /// <summary>
            /// The re-aim mission plan (launch / target / common-ancestor + the recorded parking +
            /// arrival legs) for a cross-parent single-hop interplanetary loop, or NULL for every other
            /// config (same-parent, no heliocentric leg, multi-hop, non-interplanetary). When set
            /// (alongside <see cref="ReaimSchedule"/>) the flight engine substitutes a per-window
            /// re-aimed transfer trajectory for this member so the ghost relaunches every synodic
            /// window instead of replaying the faithful (rarely-recurring) recorded geometry
            /// (docs/dev/plans/reaim-interplanetary-transfers.md). Null keeps the faithful path.
            /// </summary>
            internal Parsek.Reaim.ReaimMissionPlan? ReaimPlan { get; }

            /// <summary>The synodic relaunch schedule (first window, synodic period, Hohmann tof,
            /// phase anchor, cadence) for a re-aim loop, or NULL when not re-aim. Paired with
            /// <see cref="ReaimPlan"/>.</summary>
            internal Parsek.Reaim.ReaimWindowPlanner.ReaimWindowSchedule? ReaimSchedule { get; }

            /// <summary>True when this unit is a fully-resolved re-aim interplanetary loop (a supported
            /// plan + a valid synodic schedule).</summary>
            internal bool IsReaim =>
                ReaimPlan.HasValue && ReaimPlan.Value.Supported
                && ReaimSchedule.HasValue && ReaimSchedule.Value.Valid;

            /// <summary>
            /// Whole-period loiter cuts (docs/dev/plans/reaim-loiter-compression.md) compressing this
            /// re-aim loop's repeated parking orbits to ~1 revolution, or NULL when none. The span clock
            /// (<see cref="TryComputeSpanLoopUT"/>) wraps over the COMPRESSED span and remaps the loopUT to
            /// skip these recorded intervals, so the loop relaunches close to the transfer window instead
            /// of replaying a year-long loiter. Members render at recorded UTs (the cut interval is just
            /// never sampled), so this is the only place the compression lives. Null on every non-re-aim
            /// unit and on a re-aim loop with no compressible loiter.
            /// </summary>
            internal IReadOnlyList<LoopCut> LoiterCuts { get; }

            /// <summary>
            /// Arrival HOLD (seconds) inserted at the heliocentric->capture boundary so the in-SOI replay
            /// defers and the destination's rotation phase at the deorbit recurs to recorded (re-aim
            /// cross-parent landing alignment). The INVERSE of a loiter cut. 0 on every non-re-aim unit and
            /// on a re-aim landing with alignment off / no rotation constraint, in which case the span clock
            /// is byte-identical to the pre-hold behavior.
            /// </summary>
            internal double ArrivalHoldSeconds { get; }

            /// <summary>The recorded-span UT the arrival hold is inserted at (the heliocentric->capture
            /// boundary, = the re-aim plan's RecordedArrivalUT). NaN when there is no hold.</summary>
            internal double ArrivalHoldAtUT { get; }

            /// <summary>
            /// The destination-side alignment period (seconds) used by the arrival hold, carried so the loop
            /// clock can re-align the hold per replayed loop: the destination body's rotation period T_rot for
            /// a landing, or the destination STATION's orbital period T_station for an orbit-rendezvous
            /// (M4c Tier 2). The reference hold (<see cref="ArrivalHoldSeconds"/>, W_0) aligns ONE loop; the
            /// synodic launch cadence is not a whole number of alignment periods, so the destination-side phase
            /// drifts a fraction of a turn each loop. The loop clock subtracts the per-loop drift
            /// (cycleIndex * (cadence mod T_align)) mod-wrapped into [0, T_align) so every loop re-aligns. NaN
            /// (the "no period" sentinel, matching the <see cref="ArrivalHoldAtUT"/> NaN convention) on every
            /// non-re-aim unit and on a re-aim arrival with no hold, in which case the per-loop adjustment is
            /// skipped and the span clock stays byte-identical to the constant-hold behavior.
            /// </summary>
            internal double ArrivalAlignPeriodSeconds { get; }

            /// <summary>
            /// JOINT arrival hold (D8 landing+station, the post-M4c SolveArrivalWindow wiring): the
            /// destination ROTATION period the per-loop hold must ALSO satisfy - the SECONDARY period
            /// of <see cref="ComputePerLoopJointArrivalHoldSeconds"/>, while
            /// <see cref="ArrivalAlignPeriodSeconds"/> carries the station period the hold keeps
            /// EXACT. NaN (the "not joint" sentinel) on every other unit, in which case the clock's
            /// single-period per-loop hold path is byte-identical. Runtime-only, never persisted.
            /// </summary>
            internal double ArrivalJointSecondaryPeriodSeconds { get; }

            /// <summary>The mode tolerance (seconds) for the joint hold's secondary (rotation)
            /// period. NaN when the unit is not a joint-hold unit.</summary>
            internal double ArrivalJointSecondaryToleranceSeconds { get; }

            /// <summary>The joint hold's whole-station-period extension budget (the slack-clamped
            /// DestinationArrivalSolver.MaxJointHoldWholePeriods). 0 when not a joint-hold unit -
            /// the per-loop joint dispatch degrades to the single-period hold on 0.</summary>
            internal int ArrivalJointMaxWholeHoldPeriods { get; }

            /// <summary>
            /// The arrival-alignment AMBER reason for a re-aim unit whose destination-side alignment failed
            /// closed with a station involved (design D8: landing rotation + station, station + constrained
            /// moon, a moon-orbiting station, or a station-bearing Jool-class destination - no single hold
            /// aligns two destination-side periods). Display-only: the Missions window tints the T- cell and
            /// shows this as the tooltip; the transfer still re-aims, the arrival replays faithful (hold 0).
            /// Null on every other unit. Transient like the unit itself (never persisted).
            /// </summary>
            internal string ArrivalAmberReason { get; }

            /// <summary>
            /// The launch body's sidereal rotation period T_sid (seconds) used by the PER-LOOP LAUNCH
            /// ALIGNMENT (the borrow-at-launch / repay-at-SOI-exit shift that closes the launch-&gt;escape
            /// render seam for the span&gt;=synodic re-aim regime PadAlignLaunch declines). Carried alongside
            /// <see cref="LaunchHoldEngaged"/> so the span clock can compute delta_N per replayed loop
            /// (<see cref="ComputePerLoopLaunchAdvanceSeconds"/>): the loop launches at <c>L_N - delta_N</c> so
            /// the launch body rotates to the recorded inertial orientation during the in-SOI replay and the
            /// verbatim launch ascent coincides with the frozen escape conic; delta_N is repaid as a coast hold
            /// at <see cref="RecordedSoiExitUT"/>. NaN (the "no period" sentinel, matching
            /// <see cref="ArrivalAlignPeriodSeconds"/>) on every non-re-aim unit and whenever the launch
            /// alignment is not engaged, in which case <see cref="TryComputeSpanLoopUT"/> is byte-identical to
            /// the pre-alignment behavior. Runtime-only; the LoopUnit set is rebuilt per scene, not persisted,
            /// so no OnSave/OnLoad handling is required.
            /// </summary>
            internal double LaunchBodyRotationPeriodSeconds { get; }

            /// <summary>
            /// True only when the PER-LOOP LAUNCH ALIGNMENT engages for this unit: re-aim engaged AND
            /// PadAlignLaunch did NOT apply (cadence != synodic, the regime PadAlignLaunch bails on) AND the
            /// unit has a body-fixed launch leg with a valid SOI-exit boundary to align. When false the launch
            /// advance is 0 and the span clock stays byte-identical (no double-correction with PadAlignLaunch,
            /// no no-op shift for an already-in-orbit / chained-continuation member). Runtime-only (never persisted).
            /// </summary>
            internal bool LaunchHoldEngaged { get; }

            /// <summary>
            /// The recorded-span UT the early launch is REPAID at, by every window and every clock: the unit's
            /// wait on the launch planet's own leg, up to a minute before the SOI exit
            /// (<see cref="Parsek.Reaim.OrbitDepartureTurn.LaunchHoldUT"/>), or the exit itself (the re-aim
            /// plan's RecordedSoiExitUT) when there is no orbit before it to wait on. A clock standing on the
            /// exit reads as the Sun leg, so the ship would leave the planet when the wait starts. The instant
            /// of the exit is <see cref="ReaimMissionPlan.RecordedSoiExitUT"/>, never this. The
            /// SOI-exit-and-onward timeline is the baseline L_N schedule wherever the wait stands (targeting +
            /// the destination arrival hold UNCHANGED).
            /// NaN (the "no boundary" sentinel) on every non-re-aim unit and whenever the launch alignment is not
            /// engaged, in which case <see cref="TryComputeSpanLoopUT"/> inserts no SOI-exit hold. Runtime-only.
            /// </summary>
            internal double RecordedSoiExitUT { get; }

            // === Descent trigger (re-aim looped LANDING) =====================================
            // docs/dev/plans/reaim-descent-trigger.md. For a re-aimed looped landing the parking CONIC is
            // shifted ~|captureShift| earlier (PR #1177) to meet the early-arriving transfer, opening a gap
            // before the body-fixed deorbit->reentry->landing clip. These fields let the tracking-station /
            // map resolver detach the descent member's head from the loop clock and re-anchor it to the first
            // rotation-aligned moment after the icon reaches the parking-orbit deorbit point (the icon circles
            // the conic in between, then plays the recorded clip verbatim onto the EXACT recorded site).
            // All sentinels (-1 / NaN) on every non-landing / non-re-aim unit, so the resolver is byte-identical
            // to today there. Runtime-only (the LoopUnit set is rebuilt per scene, never persisted).

            /// <summary>The committed-recording indices of the member SET carrying the post-parking body-fixed
            /// approach clip (deorbit-&gt;reentry-&gt;landing for a surface mission, OR the rendezvous/docking
            /// approach for an orbital one), or null/empty when the descent trigger is not engaged. A
            /// multi-recording chain continues PAST the destination arrival as several separate committed
            /// recordings (each a member); they all share ONE re-anchored descent clip and ONE trigger, and
            /// each renders only the slice of the clip in its own window. Ascending committed-index order.</summary>
            internal int[] DescentMemberIndices { get; }

            /// <summary>True if committed index <paramref name="i"/> is one of the descent-set members.</summary>
            internal bool IsDescentMember(int i)
            {
                if (DescentMemberIndices == null) return false;
                for (int k = 0; k < DescentMemberIndices.Length; k++)
                    if (DescentMemberIndices[k] == i) return true;
                return false;
            }

            /// <summary>The recorded UT of the descent member's deorbit (the first target-body surface section
            /// start after arrival) - where the re-anchored descent clip begins. NaN when not engaged.</summary>
            internal double RecordedDeorbitUT { get; }

            /// <summary>The recorded UT the descent clip ends (touchdown); the re-anchored head hides the member
            /// once it passes this. NaN when not engaged.</summary>
            internal double DescentEndUT { get; }

            /// <summary>The destination body's sidereal rotation period T_rot (seconds): the live rotation
            /// equals the recorded deorbit rotation iff currentUT ≡ recordedDeorbitUT (mod T_rot), so the clip
            /// lands on the exact recorded site. NaN when not engaged.</summary>
            internal double DestinationBodyRotationPeriodSeconds { get; }

            /// <summary>The destination parking orbit period T_park (seconds): the period the icon circles while
            /// waiting for the descent alignment. NaN when not engaged.</summary>
            internal double LoiterPeriodSeconds { get; }

            /// <summary>The capture shift (seconds, &lt;= 0): how far PR #1177 moved the parking conic earlier
            /// (newArrival - recordedArrival ≈ HohmannTof - recordedTof). The conic's deorbit point sits at
            /// recorded UT recordedDeorbitUT + captureShift. NaN when not engaged.</summary>
            internal double CaptureShiftSeconds { get; }

            /// <summary>
            /// SHIFTED UT of the transfer member's PARKING-conic end (= the destination loiter run end + the
            /// capture shift = the deorbit point = the start of the first deorbit-transition segment, in the
            /// RE-AIMED display frame). The map-presence segment-lookup clamp boundary (the destination-loiter
            /// "parking conic stops rendering" bug), distinct from <see cref="RecordedDeorbitUT"/> (the LAST
            /// target-body segment end / descent re-anchor, in the recorded frame). The loiter run ends at the
            /// first &gt; 5% sma step (ReaimLoiterCompressor), so the recorded value is the orbit-raise/lower
            /// boundary between the parking conic and the deorbit arc, NOT a span-subtract or terminal-tail
            /// synthesis. The builder translates it into the SHIFTED frame (<c>descentRun.EndUT +
            /// CaptureShiftSeconds</c>) because the map-presence segment lookup runs against the re-aimed
            /// (captureShift-shifted) effective segments at the loop-shifted sample UT: the clamp compares this
            /// value against that SHIFTED effUT, so it must be in the SAME frame as <c>conicEnd =
            /// RecordedDeorbitUT + CaptureShiftSeconds</c> and the effective-segment-lookup effUT. It lands ONE
            /// segment earlier than <c>conicEnd</c> (the SHIFTED parking-conic end, not the SHIFTED deorbit-arc
            /// end), so the deorbit arc no longer leaks as the loiter orbit. NaN when the descent trigger is not
            /// engaged.
            /// </summary>
            internal double ParkingConicEndUT { get; }

            /// <summary>
            /// The committed-recording index of the DESTINATION transfer member (the member whose own recorded
            /// segments classify as a Supported re-aim plan and own the shifted destination parking conic /
            /// descentRun / seamUT), or -1 when the descent trigger is not engaged. The loiter-gap clamp +
            /// line-hold gate EXACTLY on this index (<c>i == TransferMemberIndex</c>), so a non-descent ride-along
            /// member in a DIFFERENT/unshifted frame (e.g. a launch-body-orbit probe) is excluded - it is NOT the
            /// re-aim source and its loop clock never advances through the shifted destination parking conic. This
            /// is NOT <see cref="OwnerIndex"/> (the earliest-start member / tree root) and NOT "any non-descent
            /// member". Default -1 matches no real committed index, keeping the clamp byte-identical-off on every
            /// non-descent-trigger unit.
            /// </summary>
            internal int TransferMemberIndex { get; }

            /// <summary>The committed-recording indices of the members that stay at the launch body for good
            /// (a probe or a stage left in orbit there) and have no row in the descent set, or null when the
            /// descent trigger is not engaged or there is none. The landing at the destination replaces none of
            /// them, so the descent handoff leaves them on screen
            /// (<see cref="ShouldHideNonDescentMemberForDescentHandoff"/>). Runtime-only.</summary>
            internal int[] LaunchSideMemberIndices { get; }

            /// <summary>True if committed index <paramref name="i"/> stays at the launch body for good
            /// (<see cref="LaunchSideMemberIndices"/>).</summary>
            internal bool IsLaunchSideMember(int i)
                => LaunchSideMemberIndices != null && System.Array.IndexOf(LaunchSideMemberIndices, i) >= 0;

            /// <summary>
            /// The recorded UT (UNSHIFTED, same frame as <see cref="RecordedDeorbitUT"/>) of the FIRST
            /// deorbit-arc polyline leg the map renderer draws for the transfer member — i.e. the startUT of
            /// the first non-orbital descent leg <c>GhostTrajectoryPolylineRenderer.BuildLegsForRecording</c>
            /// emits for this member whose recorded window is the post-shifted-conic deorbit tail
            /// (leg.endUT in (seam + captureShift, seam + 1s]). The C1 icon-ride gate
            /// (<see cref="TryResolveTransferDeorbitIconHead"/>) engages only once the re-anchored deorbit head
            /// reaches this UT, so the parking conic keeps rendering until — and the proto retires exactly
            /// when — that leg first draws (zero loiter-orbit gap, no double-draw). Computed at build time by
            /// calling the SAME leg builder the Driver calls, so it equals the renderer's leg.startUT to the
            /// UT. NaN when the descent trigger is not engaged or no deorbit leg was found; the gate then
            /// falls back to the legacy triggerUT − LoiterPeriodSeconds heuristic (byte-identical-off).
            /// </summary>
            internal double FirstDeorbitLegStartUT { get; }

            /// <summary>
            /// The DESTINATION transfer member's recording id (<c>Recording.RecordingId</c>) - the SAME
            /// memberId the re-aim resolver caches windows under - or null when the descent trigger is
            /// not engaged. The S4 arrival re-stitch trigger offset is resolved per cycle by reading the
            /// resolver's cached rotation for (this id, cycle) via
            /// <see cref="ResolveDescentSiteAlignOffsetSeconds"/>: the offset and the rendered rotation
            /// come from ONE cache entry, so they can never disagree. Null keeps the offset 0
            /// (byte-identical-off) on every non-descent-trigger unit.
            /// </summary>
            internal string TransferMemberRecordingId { get; }

            /// <summary>
            /// The recorded orbit segments of the transfer member named by
            /// <see cref="TransferMemberRecordingId"/> (the same list the flight render and the map
            /// hand the re-aim resolver), or null when the descent trigger is not engaged. With them
            /// <see cref="ResolveDescentSiteAlignOffsetSeconds"/> builds a window's answer on demand
            /// when no scene drew it (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE). Read-only.
            /// </summary>
            internal IReadOnlyList<OrbitSegment> TransferMemberSegments { get; }

            /// <summary>
            /// The transfer member whose window turns this unit's switched-on later pieces (W1 step E2):
            /// its recording id and recorded orbit segments, the key every piece reader resolves the
            /// transfer window through. Set only when the plan's later-piece set is switched on;
            /// null otherwise. Separate from <see cref="TransferMemberRecordingId"/>, which names the
            /// S4 descent-trigger transfer and stays null on a landing-turn unit.
            /// </summary>
            internal string LaterPieceTransferRecordingId { get; }

            /// <summary>The recorded orbit segments of <see cref="LaterPieceTransferRecordingId"/>, or
            /// null with it. Read-only.</summary>
            internal IReadOnlyList<OrbitSegment> LaterPieceTransferSegments { get; }

            /// <summary>
            /// Precomputed loop seam explanations for this unit (design 7.3), sorted by
            /// <see cref="LoopSeamMarker.SeamUT"/>, or NULL when the unit has none - which is every
            /// unit built without a dock-event graph (KSC / Tracking Station / the UI mirror / every
            /// existing test), so the default keeps every construction site byte-identical. The
            /// flight engine walks it with a per-member sorted cursor and raises one
            /// <c>SeamMarkerEvent</c> per (marker, unit cycle); nothing else reads it.
            /// Runtime-only, never persisted.
            /// </summary>
            internal IReadOnlyList<LoopSeamMarker> SeamMarkers { get; }

            /// <summary>
            /// The station approach of a station-locked mission (looped station dock step 5,
            /// <see cref="LoopStationAnchor"/>): which member docks with the station outside the
            /// mission, its lead / hand-over / dock instants, and the members left undrawn after
            /// the dock while the live station exists. Null on every other unit. A run that docks
            /// at two live-read stations links the later approach to it
            /// (<see cref="LoopStationApproachPlan.Next"/>). Runtime-only, never persisted.
            /// </summary>
            internal LoopStationApproachPlan StationApproach { get; }

            /// <summary>The station approach in force for <paramref name="memberIndex"/>: the one it
            /// flies as the carrier, else null
            /// (<see cref="LoopStationApproachPlan.ForCarrier"/>). Pure.</summary>
            internal LoopStationApproachPlan StationApproachOf(int memberIndex)
                => LoopStationApproachPlan.ForCarrier(StationApproach, memberIndex);

            /// <summary>True only when this unit carries a fully-resolved descent trigger (a re-aim looped
            /// arrival with a non-empty descent member set, an early arrival, and valid periods).</summary>
            internal bool HasDescentTrigger =>
                IsReaim && DescentMemberIndices != null && DescentMemberIndices.Length > 0
                && !double.IsNaN(RecordedDeorbitUT) && !double.IsNaN(DescentEndUT)
                && DestinationBodyRotationPeriodSeconds > 0.0 && LoiterPeriodSeconds > 0.0
                && !double.IsNaN(CaptureShiftSeconds);
        }

        /// <summary>
        /// The full span-clock frame for one render frame: the PRIMARY loopUT/cycle (the continuing
        /// instance N, region-A semantics, valid for the whole cadence cycle - the long-lived
        /// through-line the camera follows), plus an OPTIONAL boundary-overlap SECONDARY (the next
        /// instance N+1's early in-SOI launch, present only inside the borrow window when the boundary
        /// overlap engages). The secondary closes the launch-&gt;escape seam on zero-slack loops without
        /// inverting the primary or yanking the camera (docs/dev/plan-launch-boundary-overlap.md,
        /// Design B). <see cref="TryComputeSpanLoopUT"/> is the primary-only wrapper around
        /// <see cref="ComputeSpanLoopFrame"/>; every existing caller stays byte-identical.
        /// </summary>
        internal readonly struct SpanLoopFrame
        {
            internal SpanLoopFrame(
                bool resolved, double loopUT, long cycleIndex, bool isInInterCycleTail,
                bool hasSecondary, double secondaryLoopUT, long secondaryCycleIndex,
                double coastLeadSeconds = 0.0)
            {
                Resolved = resolved;
                LoopUT = loopUT;
                CycleIndex = cycleIndex;
                IsInInterCycleTail = isInInterCycleTail;
                HasSecondary = hasSecondary;
                SecondaryLoopUT = secondaryLoopUT;
                SecondaryCycleIndex = secondaryCycleIndex;
                CoastLeadSeconds = coastLeadSeconds;
            }

            /// <summary>False before span start / degenerate span (mirrors the old <c>TryComputeSpanLoopUT</c> bool).</summary>
            internal bool Resolved { get; }

            /// <summary>Primary loopUT (continuing instance N, region-A semantics, valid the whole cycle).</summary>
            internal double LoopUT { get; }

            /// <summary>Primary cycle = N (region B no longer mutates this; the primary stays on instance N).</summary>
            internal long CycleIndex { get; }

            /// <summary>The inter-cycle tail flag (cadence &gt; span parked tail); always false for the loop feature.</summary>
            internal bool IsInInterCycleTail { get; }

            /// <summary>True when a concurrent boundary-overlap early-launch instance is live this frame.</summary>
            internal bool HasSecondary { get; }

            /// <summary>Instance N+1 early-launch loopUT (valid only when <see cref="HasSecondary"/>).</summary>
            internal double SecondaryLoopUT { get; }

            /// <summary>The secondary's cycle index = N+1 (valid only when <see cref="HasSecondary"/>).</summary>
            internal long SecondaryCycleIndex { get; }

            /// <summary>
            /// The seconds of a direct hop's extra laps flown while <see cref="LoopUT"/> waits
            /// at the held instant (<see cref="LoopInsert.Holds"/>): 0 to n laps, 0 at
            /// every other time. A member in an orbit segment stands on that orbit at
            /// <c>LoopUT + CoastLeadSeconds</c>; which segment, section, event or window applies is
            /// still asked at <see cref="LoopUT"/>.
            /// </summary>
            internal double CoastLeadSeconds { get; }
        }

        /// <summary>
        /// Immutable snapshot of the Mission loop units: one unit per looping Mission (multiple
        /// Missions loop concurrently, at most one per tree, so member indices never overlap across
        /// units). Built by <see cref="MissionLoopUnitBuilder"/> and handed to flight, KSC, and the
        /// tracking station so all three consume an identical view. <see cref="Empty"/> means no
        /// Mission is looping, which keeps the entire feature dormant.
        /// </summary>
        internal sealed class LoopUnitSet
        {
            internal static readonly LoopUnitSet Empty = new LoopUnitSet(
                new Dictionary<int, LoopUnit>(), new Dictionary<int, int>());

            private readonly Dictionary<int, LoopUnit> unitsByOwner;
            private readonly Dictionary<int, int> ownerByIndex;
            private readonly IReadOnlyList<IPlaybackTrajectory> standaloneLoopSource;
            private readonly bool drawsFallCopies;
            // Mission id -> the owner of the unit it was built into; null when the maker named none.
            // Every derived set carries it, so a mission is found in any view of the build.
            private readonly Dictionary<string, int> ownerByMissionId;

            internal LoopUnitSet(
                Dictionary<int, LoopUnit> unitsByOwner,
                Dictionary<int, int> ownerByIndex,
                Dictionary<string, int> ownerByMissionId = null,
                ShipUnits ships = null)
                : this(unitsByOwner, ownerByIndex, ownerByMissionId, null, false, ships, null, null)
            {
            }

            private LoopUnitSet(
                Dictionary<int, LoopUnit> unitsByOwner,
                Dictionary<int, int> ownerByIndex,
                Dictionary<string, int> ownerByMissionId,
                IReadOnlyList<IPlaybackTrajectory> standaloneLoopSource,
                bool drawsFallCopies,
                ShipUnits ships,
                BesideStationPaths besideStations,
                Parsek.Reaim.PredictedWaysOut waysOut)
            {
                Ships = ships;
                this.unitsByOwner = unitsByOwner ?? new Dictionary<int, LoopUnit>();
                this.ownerByIndex = ownerByIndex ?? new Dictionary<int, int>();
                this.ownerByMissionId = ownerByMissionId;
                this.standaloneLoopSource = standaloneLoopSource;
                this.drawsFallCopies = drawsFallCopies;
                BesideStations = besideStations;
                WaysOut = waysOut;
            }

            /// <summary>The flights of this set with several ships under way at once, and the rows of the
            /// further ones; null when every flight has one. The further ships' units are units of this
            /// set like any other.</summary>
            internal ShipUnits Ships { get; }

            /// <summary>Where the map draws this set's ships beside a real station; null for a set made without
            /// a view of the live vessels.</summary>
            internal BesideStationPaths BesideStations { get; }

            /// <summary>The orbits round the root this set's ships go on along behind their recordings; null for a set made without
            /// the bodies of a tour.</summary>
            internal Parsek.Reaim.PredictedWaysOut WaysOut { get; }

            /// <summary>True when <paramref name="index"/> is drawn now by the unit of another ship of the flight of
            /// <paramref name="unit"/>: one that parted from its ship, or the one that ship parted from. Pure.</summary>
            internal bool IsLiveWithAnotherShip(
                in LoopUnit unit, int index, IReadOnlyList<IPlaybackTrajectory> trajectories, double currentUT)
                => TryGetUnitOfAnotherShip(unit, index, out LoopUnit ship) && index < trajectories.Count && trajectories[index] != null
                    && DecideUnitMemberRenderAt(ship, currentUT, ship.MemberStartUT(index, trajectories[index].StartUT),
                        ship.MemberEndUT(index, trajectories[index].EndUT), out _, out _, out _) == UnitMemberRenderDecision.Render;

            /// <summary>The row of the vessel of <paramref name="index"/> that <see cref="IsLiveWithAnotherShip"/> now, or null.</summary>
            internal int? FindLiveWithAnotherShip(
                in LoopUnit unit, int index, IReadOnlyList<IPlaybackTrajectory> trajectories, double currentUT)
            {
                foreach (LoopUnit ship in unitsByOwner.Values)
                    if (ship.OwnerIndex != unit.OwnerIndex && ship.FlightOwnerIndex == unit.FlightOwnerIndex)
                        foreach (int row in ship.MemberIndices)
                            if (row >= 0 && row < trajectories.Count && trajectories[row] != null
                                && IsSameWatchedVessel(trajectories[index].RecordedVesselGuid, trajectories[index].VesselName,
                                    trajectories[row].RecordedVesselGuid, trajectories[row].VesselName)
                                && IsLiveWithAnotherShip(unit, row, trajectories, currentUT))
                                return row;
                return null;
            }

            /// <summary>True when the vessel of <paramref name="index"/> is recorded past <paramref name="endUT"/> with another ship
            /// of the flight of <paramref name="unit"/>. Pure.</summary>
            internal bool GoesOnWithAnotherShip(
                in LoopUnit unit, int index, IReadOnlyList<IPlaybackTrajectory> trajectories, double endUT)
            {
                foreach (LoopUnit ship in unitsByOwner.Values)
                    if (ship.OwnerIndex != unit.OwnerIndex && ship.FlightOwnerIndex == unit.FlightOwnerIndex
                        && HasLaterSameVesselRow(ship, trajectories, index, endUT))
                        return true;
                return false;
            }

            /// <summary>The unit that owns <paramref name="index"/> when that is another ship's of the flight of
            /// <paramref name="unit"/>.</summary>
            internal bool TryGetUnitOfAnotherShip(in LoopUnit unit, int index, out LoopUnit ship)
                => TryGetUnitForMember(index, out ship) && ship.OwnerIndex != unit.OwnerIndex && ship.FlightOwnerIndex == unit.FlightOwnerIndex;

            /// <summary>This set with <see cref="BesideStations"/>.</summary>
            internal LoopUnitSet WithBesideStations(BesideStationPaths paths)
                => new LoopUnitSet(unitsByOwner, ownerByIndex, ownerByMissionId, standaloneLoopSource, drawsFallCopies, Ships, paths, WaysOut);

            /// <summary>This set with <see cref="WaysOut"/>.</summary>
            internal LoopUnitSet WithWaysOut(Parsek.Reaim.PredictedWaysOut ways)
                => new LoopUnitSet(unitsByOwner, ownerByIndex, ownerByMissionId, standaloneLoopSource, drawsFallCopies, Ships, BesideStations, ways);

            /// <summary>
            /// True in the flight scene's and the Tracking Station's sets: a member whose fall outlasts
            /// the span is drawn on their map as one copy per launch
            /// (<see cref="MemberFallUsesOverlapSchedule"/>, and <see cref="DrawsOlderLaunches"/> on a unit whose
            /// cycles are not uniform), as the flight engine draws its mesh. Only the
            /// ghost map reads it. The Space Center (no map) leaves it false; its host draws the
            /// per-launch fall copies of a uniform unit's meshes by asking
            /// <see cref="MemberFallUsesOverlapSchedule"/> itself.
            /// </summary>
            internal bool DrawsFallCopies => drawsFallCopies;

            /// <summary>This set with <see cref="DrawsFallCopies"/> on; this instance when it already
            /// is, or holds no unit.</summary>
            internal LoopUnitSet WithFallCopies()
            {
                return drawsFallCopies || unitsByOwner.Count == 0
                    ? this
                    : new LoopUnitSet(unitsByOwner, ownerByIndex, ownerByMissionId, standaloneLoopSource, true, Ships, BesideStations, WaysOut);
            }

            /// <summary>
            /// The committed list (index-aligned with the member indices) whose STANDALONE per-recording
            /// loops (the Recordings-tab Loop toggle) <see cref="ResolveTrackingStationSampleUT"/> maps
            /// onto their own loop clock for a non-member index, or null when the set does not resolve
            /// them (every set the builder makes; a scene opts in with <see cref="WithStandaloneLoopSource"/>).
            /// Only the map / Tracking Station sample seam reads it: the flight engine and KSC drive the
            /// per-recording loop themselves and query this set for unit membership only.
            /// </summary>
            internal IReadOnlyList<IPlaybackTrajectory> StandaloneLoopSource => standaloneLoopSource;

            // WithStandaloneLoopSource memo: the derived set for the last source, so a scene that
            // republishes every frame allocates only when the source list instance changes.
            private IReadOnlyList<IPlaybackTrajectory> standaloneViewSource;
            private LoopUnitSet standaloneView;

            /// <summary>
            /// This set (same units, same members) whose sample seam also resolves the standalone
            /// per-recording loops of <paramref name="committed"/>. Returns this instance when it already
            /// carries that source, and a memoized derived set otherwise. Null clears the source. Pure.
            /// </summary>
            internal LoopUnitSet WithStandaloneLoopSource(IReadOnlyList<IPlaybackTrajectory> committed)
            {
                if (ReferenceEquals(committed, standaloneLoopSource))
                    return this;
                if (standaloneView != null && ReferenceEquals(committed, standaloneViewSource))
                    return standaloneView;
                standaloneViewSource = committed;
                standaloneView = new LoopUnitSet(unitsByOwner, ownerByIndex, ownerByMissionId, committed, drawsFallCopies, Ships, BesideStations, WaysOut);
                return standaloneView;
            }

            /// <summary>Owner index -> unit descriptor.</summary>
            internal IReadOnlyDictionary<int, LoopUnit> UnitsByOwner => unitsByOwner;

            /// <summary>Member index -> owning unit's owner index (absent = not a unit member).</summary>
            internal IReadOnlyDictionary<int, int> OwnerByIndex => ownerByIndex;

            /// <summary>Number of distinct units in this set.</summary>
            internal int Count => unitsByOwner.Count;

            /// <summary>The vessels the loop that draws recording <paramref name="recordingId"/> of
            /// <paramref name="committed"/> has as recorded, wherever the real ones are
            /// (<see cref="LoopUnit.StationsAsRecorded"/>): none of ITS ghosts is placed beside a real one. Another
            /// flight to the same station has its own answer, and so has each ship of one flight (its row's id) and a run that is
            /// still being finished at <paramref name="currentUT"/>. Null for none.</summary>
            internal uint[] StationsAsRecordedFor(string recordingId, IReadOnlyList<IPlaybackTrajectory> committed, double currentUT)
            {
                if (string.IsNullOrEmpty(recordingId) || committed == null)
                    return null;
                foreach (LoopUnit unit in TimedAt(currentUT).unitsByOwner.Values)
                    if (unit.StationsAsRecorded != null || unit.StationsOnceAsRecorded != null)
                        foreach (int i in unit.MemberIndices)
                            if (i >= 0 && i < committed.Count && committed[i]?.RecordingId == recordingId)
                                return StationsAsRecordedAt(unit, TryComputeUnitLoopUT(unit, currentUT, out double at, out _) ? at : double.PositiveInfinity);
                return null;
            }

            /// <summary>Whether the loop or route that draws recording <paramref name="recordingId"/> of
            /// <paramref name="committed"/> has its ship at the live vessel <paramref name="stationPid"/> /
            /// <paramref name="stationGuid"/> on the launch active at <paramref name="currentUT"/>, however far that one is from
            /// its recorded place: it brings the ship there (the approach, the docked time and the way out all belong beside
            /// it then), or it starts with the stretch beside it that began at <paramref name="stretchStartUT"/>, so that
            /// nothing of the flight is drawn elsewhere before. Null for a recording no loop or route draws. Pure apart
            /// from the installed link rule.</summary>
            internal bool? VisitsLiveStation(
                string recordingId, uint stationPid, string stationGuid, double stretchStartUT, double currentUT,
                IReadOnlyList<IPlaybackTrajectory> committed)
            {
                if (string.IsNullOrEmpty(recordingId) || committed == null)
                    return null;
                bool? visits = null;
                foreach (LoopUnit unit in TimedAt(currentUT).unitsByOwner.Values)
                {
                    if (!Array.Exists(unit.MemberIndices, i => i >= 0 && i < committed.Count && committed[i]?.RecordingId == recordingId))
                        continue;
                    visits = false;
                    if (unit.SpanStartUT >= stretchStartUT - LoopStationAnchor.RunGapToleranceSeconds)
                        return true;
                    if (UnitMemberOverlaps(unit))
                        continue;
                    LoopStationApproachPlan dock = DockOfStretch(unit.StationApproach, stationPid, stationGuid, stretchStartUT);
                    if (dock != null && !dock.AsRecorded && LaunchMeetsStation(unit, dock, currentUT))
                        return true;
                }
                return visits;
            }

            /// <summary>The <see cref="LoopUnit.StationsAsRecorded"/> of a unit while its run is at <paramref name="recordedUT"/>: a
            /// station it docks with twice, once as recorded, counts by the dock it is at then (<see cref="DockOfStretch"/>). Pure.</summary>
            internal static uint[] StationsAsRecordedAt(in LoopUnit unit, double recordedUT)
            {
                uint[] all = unit.StationsAsRecorded;
                foreach (uint pid in unit.StationsOnceAsRecorded ?? Array.Empty<uint>())
                    if (DockOfStretch(unit.StationApproach, pid, null, recordedUT)?.AsRecorded == true)
                        all = new List<uint>(all ?? Array.Empty<uint>()) { pid }.ToArray();
                return all;
            }

            /// <summary>The dock with a station that a stretch beside it belongs to: the one its approach run ends at, else
            /// the last one before the stretch, which the ship leaves in it, else its first. A flight that docks with one
            /// station twice may meet the real one at one dock and a recorded ghost of it at the other. Null without a
            /// dock there. Pure.</summary>
            internal static LoopStationApproachPlan DockOfStretch(
                LoopStationApproachPlan plans, uint stationPid, string stationGuid, double stretchStartUT)
            {
                LoopStationApproachPlan before = null, first = null;
                for (LoopStationApproachPlan plan = plans; plan != null; plan = plan.Next)
                {
                    if (!MissionPeriodicity.IsSameAnchorIdentity(plan.StationPid, plan.StationGuid, stationPid, stationGuid))
                        continue;
                    if (stretchStartUT >= plan.SectionStartUT - LoopStationAnchor.RunGapToleranceSeconds && stretchStartUT < plan.DockUT)
                        return plan;
                    if (plan.DockUT <= stretchStartUT + LoopStationAnchor.RunGapToleranceSeconds && !(plan.DockUT < before?.DockUT))
                        before = plan;
                    if (first == null || plan.DockUT < first.DockUT)
                        first = plan;
                }
                return before ?? first;
            }

            /// <summary>True if the given committed index is a member of any unit.</summary>
            internal bool IsMember(int index)
            {
                return ownerByIndex.ContainsKey(index);
            }

            /// <summary>
            /// Resolves the unit that owns <paramref name="memberIndex"/>. Returns false when
            /// the index is not a unit member (the common case until two consecutive auto-loop
            /// members exist).
            /// </summary>
            internal bool TryGetUnitForMember(int memberIndex, out LoopUnit unit)
            {
                if (ownerByIndex.TryGetValue(memberIndex, out int ownerIndex)
                    && unitsByOwner.TryGetValue(ownerIndex, out unit))
                {
                    return true;
                }
                unit = default;
                return false;
            }

            // TimedAt memo: the runs being finished at the last call, and their view.
            private List<EarlierLoopRun> timedViewRuns;
            private LoopUnitSet timedView;

            /// <summary>
            /// This set with each unit that is still finishing an earlier run at <paramref name="currentUT"/>
            /// replaced by that run's unit (<see cref="LoopUnit.At"/>). The members and owners are the same
            /// ones, except where the ships of that run part (<see cref="LoopUnit.Parted"/>): then all units of the flight are
            /// replaced by those of the run, each with the recordings it flew. This same instance when there is none (the steady state, no allocation), else a memoized
            /// set, rebuilt only when a run ends or a rewind goes back before one did. Pure: no logging.
            /// </summary>
            internal LoopUnitSet TimedAt(double currentUT)
            {
                int count = 0;
                bool sameAsMemo = timedViewRuns != null;
                foreach (var kv in unitsByOwner)
                {
                    EarlierLoopRun run = kv.Value.EarlierRunAt(currentUT);
                    if (run == null)
                        continue;
                    if (sameAsMemo && (count >= timedViewRuns.Count || !ReferenceEquals(timedViewRuns[count], run)))
                        sameAsMemo = false;
                    count++;
                }
                if (count == 0)
                    return this;
                if (sameAsMemo && count == timedViewRuns.Count)
                    return timedView;

                var runs = new List<EarlierLoopRun>(count);
                var timed = new Dictionary<int, LoopUnit>(unitsByOwner.Count);
                List<EarlierLoopRun> ofShipsThatPart = null;
                foreach (var kv in unitsByOwner)
                {
                    EarlierLoopRun run = kv.Value.EarlierRunAt(currentUT);
                    if (run != null)
                        runs.Add(run);
                    timed.Add(kv.Key, run?.Unit ?? kv.Value);
                    if (run != null && run.Unit.Parted.Count > 0)
                        (ofShipsThatPart = ofShipsThatPart ?? new List<EarlierLoopRun>()).Add(run);
                }
                Dictionary<int, int> owners = ownerByIndex;
                for (int i = 0; ofShipsThatPart != null && i < ofShipsThatPart.Count; i++)
                    owners = PutShipsOf(ofShipsThatPart[i].Unit, timed, owners);
                timedViewRuns = runs;
                timedView = new LoopUnitSet(timed, owners, ownerByMissionId, standaloneLoopSource, drawsFallCopies, Ships, BesideStations, WaysOut);
                return timedView;
            }

            // The units of the ships of one run in place of those its flight has today. Returns the owners with them.
            private static Dictionary<int, int> PutShipsOf(in LoopUnit first, Dictionary<int, LoopUnit> units, Dictionary<int, int> owners)
            {
                var today = new List<int>();
                foreach (KeyValuePair<int, LoopUnit> kv in units)
                    if (kv.Key != first.OwnerIndex && kv.Value.FlightOwnerIndex == first.OwnerIndex)
                        today.Add(kv.Key);
                foreach (int owner in today)
                    units.Remove(owner);
                var with = new Dictionary<int, int>();
                foreach (KeyValuePair<int, int> of in owners)
                    with[of.Key] = today.Contains(of.Value) ? first.OwnerIndex : of.Value;
                foreach (LoopUnit ship in first.Parted)
                {
                    units[ship.OwnerIndex] = ship.WithVesselsAsRecordedOf(first);
                    foreach (int index in ship.MemberIndices)
                        with[index] = ship.OwnerIndex;
                }
                foreach (int index in first.MemberIndices)
                    with[index] = first.OwnerIndex;
                return with;
            }

            private static bool FinishesEarlierRunAt(in LoopUnit unit, double currentUT) => unit.EarlierRunAt(currentUT) != null;

            /// <summary>How many units are finishing an earlier run at <paramref name="currentUT"/>. Pure.</summary>
            internal int CountFinishingEarlierRun(double currentUT)
            {
                int n = 0;
                foreach (var kv in unitsByOwner)
                    if (FinishesEarlierRunAt(kv.Value, currentUT))
                        n++;
                return n;
            }

            // LiveAt memo: the owners of the units still before their first loop instance at the
            // last call (in this set's own enumeration order, which is stable because the set is
            // immutable) and the view built for them. The view only changes when the clock crosses
            // an anchor, or a rewind moves it back before one.
            private List<int> liveViewPendingOwners;
            private LoopUnitSet liveView;

            /// <summary>
            /// The units that are LIVE at <paramref name="currentUT"/>: this set minus every unit
            /// still before its first loop instance (<see cref="IsLoopUnitBeforeFirstInstance"/>).
            /// Operator ruling 2026-09-24: the first run of a looped mission is the real flight and
            /// plays as a normal ghost; the loop copies begin after it. Every scene publishes this
            /// view as its per-frame unit set, so before the anchor a member is not loop-driven
            /// anywhere (flight engine, KSC, Tracking Station, map presence, watch) and plays as an
            /// ordinary recording, spawn and camera included; from the anchor on the unit owns it.
            /// Returns this same instance when every unit has started (the steady state, no
            /// allocation) and a memoized filtered set otherwise, rebuilt only when the pending
            /// subset changes. Pure: no logging.
            /// </summary>
            internal LoopUnitSet LiveAt(double currentUT)
            {
                if (unitsByOwner.Count == 0)
                    return this;
                LoopUnitSet timed = TimedAt(currentUT);
                if (!ReferenceEquals(timed, this))
                    return timed.LiveAt(currentUT);

                int pendingCount = 0;
                bool sameAsMemo = liveViewPendingOwners != null;
                foreach (var kv in unitsByOwner)
                {
                    if (!IsLoopUnitBeforeFirstInstance(currentUT, kv.Value))
                        continue;
                    if (sameAsMemo
                        && (pendingCount >= liveViewPendingOwners.Count
                            || liveViewPendingOwners[pendingCount] != kv.Key))
                        sameAsMemo = false;
                    pendingCount++;
                }

                if (pendingCount == 0)
                    return this;
                if (sameAsMemo && pendingCount == liveViewPendingOwners.Count)
                    return liveView;

                var pendingOwners = new List<int>(pendingCount);
                var liveUnits = new Dictionary<int, LoopUnit>(unitsByOwner.Count);
                foreach (var kv in unitsByOwner)
                {
                    if (IsLoopUnitBeforeFirstInstance(currentUT, kv.Value))
                        pendingOwners.Add(kv.Key);
                    else
                        liveUnits.Add(kv.Key, kv.Value);
                }

                liveViewPendingOwners = pendingOwners;
                liveView = WithUnits(liveUnits);
                return liveView;
            }

            // This set holding only the given units of it, and only the members those own.
            private LoopUnitSet WithUnits(Dictionary<int, LoopUnit> kept)
            {
                var keptOwnerByIndex = new Dictionary<int, int>(ownerByIndex.Count);
                foreach (var kv in ownerByIndex)
                {
                    if (kept.ContainsKey(kv.Value))
                        keptOwnerByIndex.Add(kv.Key, kv.Value);
                }
                return new LoopUnitSet(kept, keptOwnerByIndex, ownerByMissionId, standaloneLoopSource, drawsFallCopies, Ships, BesideStations, WaysOut);
            }

            /// <summary>This set with <paramref name="unit"/> in it again, for the rows that no unit of it has. Pure.</summary>
            internal LoopUnitSet WithUnitBack(in LoopUnit unit)
            {
                var units = new Dictionary<int, LoopUnit>(unitsByOwner) { [unit.OwnerIndex] = unit };
                var owners = new Dictionary<int, int>(ownerByIndex);
                foreach (int row in unit.MemberIndices)
                    if (!owners.ContainsKey(row))
                        owners.Add(row, unit.OwnerIndex);
                return new LoopUnitSet(units, owners, ownerByMissionId, standaloneLoopSource, drawsFallCopies, Ships, BesideStations, WaysOut);
            }

            /// <summary>
            /// <see cref="LiveAt(double)"/> without the units of <paramref name="waitingOwners"/>
            /// (<see cref="LeavingOut"/>): their ship did not leave, so no copy of them flies. Null or
            /// empty = every started unit. Pure: no logging.
            /// </summary>
            internal LoopUnitSet LiveAt(double currentUT, IReadOnlyList<int> waitingOwners)
                => LeavingOut(waitingOwners).LiveAt(currentUT);

            // LeavingOut memo: the owners asked for at the last call that left a unit out, and the set
            // without them.
            private List<int> leftOutOwners;
            private LoopUnitSet leftOutView;

            /// <summary>
            /// This set minus the units <paramref name="owners"/> own. This same instance when it holds
            /// none of them (the steady state, no allocation), else a memoized set, rebuilt as soon as the
            /// owners asked for differ. A member two units claim stays with its owner in
            /// <see cref="OwnerByIndex"/>, so leaving one unit out never takes the other's ghost. Pure.
            /// </summary>
            internal LoopUnitSet LeavingOut(IReadOnlyList<int> owners)
            {
                if (owners == null || owners.Count == 0 || unitsByOwner.Count == 0)
                    return this;
                if (leftOutOwners != null && SameOwners(leftOutOwners, owners))
                    return leftOutView;

                var kept = new Dictionary<int, LoopUnit>(unitsByOwner);
                for (int i = 0; i < owners.Count; i++)
                    kept.Remove(owners[i]);
                leftOutOwners = new List<int>(owners);
                leftOutView = kept.Count == unitsByOwner.Count ? this : WithUnits(kept);
                return leftOutView;
            }

            private static bool SameOwners(List<int> a, IReadOnlyList<int> b)
            {
                if (a.Count != b.Count)
                    return false;
                for (int i = 0; i < a.Count; i++)
                    if (a[i] != b[i])
                        return false;
                return true;
            }

            /// <summary>The owner index of the unit the mission <paramref name="missionId"/> was built
            /// into. False for a mission without a unit here, and in a set made without missions.</summary>
            internal bool TryGetOwnerOfMission(string missionId, out int ownerIndex)
            {
                ownerIndex = -1;
                return ownerByMissionId != null && !string.IsNullOrEmpty(missionId)
                    && ownerByMissionId.TryGetValue(missionId, out ownerIndex);
            }

            /// <summary>
            /// Number of units in this set still before their first loop instance at
            /// <paramref name="currentUT"/> (the ones <see cref="LiveAt"/> leaves out). Pure.
            /// </summary>
            internal int CountBeforeFirstInstance(double currentUT)
            {
                int n = 0;
                foreach (var kv in unitsByOwner)
                    if (IsLoopUnitBeforeFirstInstance(currentUT, kv.Value))
                        n++;
                return n;
            }
        }

        /// <summary>
        /// True while a loop unit has not reached its first loop instance. The span clock starts
        /// at <see cref="LoopUnit.PhaseAnchorUT"/> (the loop-enable UT floored at the span end, so
        /// the first real play always completes first, or a schedule's first launch), so before it
        /// no copy exists and the members' own first run is the only thing to render. A degenerate
        /// span or an unset anchor never counts as pending (such a unit keeps its loop handling).
        /// Pure.
        /// </summary>
        internal static bool IsLoopUnitBeforeFirstInstance(double currentUT, LoopUnit unit)
        {
            // The search for the first launch of a tour goes on after the anchor.
            if (unit.DrawsEachLaunch && !double.IsNaN(currentUT))
                return !unit.Launches.TryGetActive(currentUT, out _);
            if (!(unit.SpanEndUT > unit.SpanStartUT)
                || double.IsNaN(unit.PhaseAnchorUT)
                || double.IsNaN(currentUT)
                || (currentUT >= unit.PhaseAnchorUT && unit.PathClock == null))
                return false;
            return currentUT < ComputeFirstLoopInstanceStartUT(unit);
        }

        /// <summary>
        /// The UT the unit's first loop instance (instance 0) leaves the pad: <see cref="LoopUnit.PhaseAnchorUT"/>,
        /// or, for a launch-hold unit (docs/dev/design-reaim-launch-hold-seam.md), the anchor minus
        /// <see cref="ComputeFirstInstanceLaunchAdvanceSeconds"/>, so the unit goes live when instance 0 actually
        /// launches. A unit that is not launch-hold engaged, or carries a relaunch schedule, returns the anchor
        /// unchanged. Pure.
        /// </summary>
        internal static double ComputeFirstLoopInstanceStartUT(in LoopUnit unit)
        {
            if (unit.PathClock != null)
                return unit.PathClock.LaunchUT(0);
            if (!unit.LaunchHoldEngaged || unit.Launches.IsListed)
                return unit.PhaseAnchorUT;
            double advance = ComputeFirstInstanceLaunchAdvanceSeconds(
                unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT,
                Math.Max(unit.CadenceSeconds, LoopTiming.MinCycleDuration),
                unit.LaunchBodyRotationPeriodSeconds, unit.LoiterCuts,
                unit.ArrivalHoldSeconds, unit.ArrivalAlignPeriodSeconds,
                out bool launchesBeforeAnchor, unit.ArrivalHoldAtUT,
                unit.ArrivalJointSecondaryPeriodSeconds, unit.ArrivalJointSecondaryToleranceSeconds,
                unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource);
            return launchesBeforeAnchor ? unit.PhaseAnchorUT - advance : unit.PhaseAnchorUT;
        }

        /// <summary>
        /// How long before its nominal window (<see cref="LoopUnit.PhaseAnchorUT"/> + <paramref name="instance"/> *
        /// <paramref name="cadence"/>) the given instance of a uniform-cadence unit leaves the pad: the first
        /// instance's own advance (<see cref="ComputeFirstInstanceLaunchAdvanceSeconds"/>), else
        /// <see cref="ComputeBoundaryOverlapAdvanceSeconds"/>. 0 for a unit that is not launch-hold engaged or
        /// carries a relaunch schedule. The Missions window and the supply route countdown both read it, so they
        /// name the launch the clock renders. Pure.
        /// </summary>
        internal static double ComputeLoopInstanceLaunchAdvanceSeconds(in LoopUnit unit, long instance, double cadence)
        {
            if (unit.PathClock != null)
                return unit.PhaseAnchorUT + Math.Max(0L, instance) * unit.CadenceSeconds
                    - unit.PathClock.LaunchUT(Math.Max(0L, instance));
            if (!unit.LaunchHoldEngaged || unit.Launches.IsListed)
                return 0.0;
            return instance <= 0
                ? ComputeFirstInstanceLaunchAdvanceSeconds(
                    unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, cadence,
                    unit.LaunchBodyRotationPeriodSeconds, unit.LoiterCuts,
                    unit.ArrivalHoldSeconds, unit.ArrivalAlignPeriodSeconds,
                    out _, unit.ArrivalHoldAtUT, unit.ArrivalJointSecondaryPeriodSeconds,
                    unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource)
                : ComputeBoundaryOverlapAdvanceSeconds(
                    unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, cadence, instance,
                    unit.LaunchBodyRotationPeriodSeconds, unit.LoiterCuts,
                    unit.ArrivalHoldSeconds, unit.ArrivalAlignPeriodSeconds,
                    unit.ArrivalHoldAtUT, unit.ArrivalJointSecondaryPeriodSeconds,
                    unit.ArrivalJointSecondaryToleranceSeconds, unit.ArrivalJointMaxWholeHoldPeriods, unit.ArrivalTurnSource);
        }

        /// <summary>
        /// A short loop-role tag for the given committed member index, appended to a ghost-teardown reason
        /// so a generic "mission-loop-out-of-window" destroy line states WHICH loop role the torn-down ghost
        /// played. The only role that needs naming for diagnosis today is a DESCENT member of a re-aim looped
        /// arrival: when its head leaves the descent clip the descent ghost is destroyed and the loiter member
        /// carries the icon (the user-reported "icon moved back onto the loiter trajectory" symptom), so tagging
        /// the destroy ties the [GhostMap] teardown to the [ReaimDescent] DESCENT REVERTED line by member index.
        /// Returns the empty string for a non-member / non-descent member (so a non-descent destroy reason is
        /// byte-identical to before). Pure; no Unity.
        /// </summary>
        internal static string DescribeLoopMemberRoleForTeardown(int memberIndex, LoopUnitSet units)
        {
            if (units == null || !units.TryGetUnitForMember(memberIndex, out LoopUnit unit))
                return string.Empty;
            if (unit.HasDescentTrigger && unit.IsDescentMember(memberIndex))
                return " descent-member=" + memberIndex.ToString(CultureInfo.InvariantCulture);
            return string.Empty;
        }

        /// <summary>
        /// A whole-period loiter interval excised from a re-aim loop's recorded timeline
        /// (docs/dev/plans/reaim-loiter-compression.md). Recorded
        /// [<see cref="StartUT"/>, <see cref="StartUT"/> + <see cref="LengthSeconds"/>] is removed from
        /// the loop's ACTIVE duration; the span clock skips it. NEUTRAL value type (no re-aim / Recording
        /// reference) so the shared clock and the standalone-target engine stay decoupled from
        /// <c>Parsek.Reaim</c>; the re-aim detector (<c>ReaimLoiterCompressor.ComputeCuts</c>) produces it.
        /// </summary>
        internal struct LoopCut
        {
            public double StartUT;
            public double LengthSeconds;
            public double EndUT => StartUT + LengthSeconds;
        }

        /// <summary>Total excised duration of <paramref name="cuts"/> (0 for null/empty). Pure.</summary>
        internal static double TotalCutLength(IReadOnlyList<LoopCut> cuts)
        {
            if (cuts == null)
                return 0.0;
            double sum = 0.0;
            for (int i = 0; i < cuts.Count; i++)
                sum += cuts[i].LengthSeconds;
            return sum;
        }

        /// <summary>
        /// Recorded UT -> compressed UT: <c>t - sum of the parts of each cut at or before t</c>. Monotonic
        /// non-decreasing; a recorded UT INSIDE a cut collapses to the cut start (the cut interval maps to
        /// a single compressed instant). Identity for an empty cut list. Pure.
        /// </summary>
        internal static double CompressSpanUT(double t, IReadOnlyList<LoopCut> cuts)
        {
            if (cuts == null || cuts.Count == 0)
                return t;
            double removed = 0.0;
            for (int c = 0; c < cuts.Count; c++)
            {
                LoopCut cut = cuts[c];
                if (t <= cut.StartUT)
                    continue;
                double overlapEnd = t < cut.EndUT ? t : cut.EndUT;
                removed += overlapEnd - cut.StartUT;
            }
            return t - removed;
        }

        /// <summary>
        /// Compressed UT -> recorded UT: the inverse of <see cref="CompressSpanUT"/>. A compressed instant
        /// at a cut's collapse point maps to the cut END, so the loop resumes AFTER the excised interval
        /// (the cut is skipped, position-/velocity-continuous because it is a whole number of periods).
        /// <paramref name="cuts"/> must be sorted by StartUT ascending (ComputeCuts emits them in order).
        /// Identity for an empty cut list. Pure.
        /// </summary>
        internal static double DecompressSpanUT(double c, IReadOnlyList<LoopCut> cuts)
        {
            if (cuts == null || cuts.Count == 0)
                return c;
            double t = c;
            for (int i = 0; i < cuts.Count; i++)
            {
                if (cuts[i].StartUT <= t)
                    t += cuts[i].LengthSeconds;
            }
            return t;
        }

        // === Destination-SOI arrival HOLD (re-aim cross-parent landing alignment) =================
        // The INVERSE of a loiter cut. A loiter cut REMOVES recorded-span time (the loop plays faster,
        // skipping the excised parking). An arrival hold INSERTS dead time at the heliocentric->capture
        // boundary: the in-SOI replay starts LATER in live time so the destination's rotation phase at
        // the in-SOI entry recurs to its recorded value (the fix for the looped re-aimed landing's
        // ~131-degree rotation offset). It does not touch the launch pad or the transfer (both upstream
        // of the boundary), and a zero hold is the identity (byte-identical to today). See
        // docs/dev/design-mission-periodicity.md and docs/dev/plans/reaim-destination-arrival-alignment.md.
        // These two helpers are PURE and (this phase) UNWIRED; the loop clock wiring is the next phase.

        /// <summary>
        /// The minimal forward HOLD (seconds, in [0, T_rot)) that defers the in-SOI replay so the
        /// destination's rotation phase at the in-SOI entry matches its recorded value. The recorded entry
        /// sits at rotation phase <c>recordedArrivalUT mod T_rot</c>; the unshifted live entry sits at
        /// <c>entryLiveUT mod T_rot</c>. The hold that aligns them is
        /// <c>(recordedArrivalUT - entryLiveUT) mod T_rot</c>, normalized to [0, T_rot). Returns 0 for a
        /// degenerate rotation period (no rotation constraint =&gt; no hold) or a NaN input. Pure.
        /// </summary>
        internal static double ComputeArrivalAlignHoldSeconds(
            double recordedArrivalUT, double entryLiveUT, double rotationPeriod)
        {
            if (double.IsNaN(rotationPeriod) || double.IsInfinity(rotationPeriod) || rotationPeriod <= 0.0)
                return 0.0;
            if (double.IsNaN(recordedArrivalUT) || double.IsNaN(entryLiveUT))
                return 0.0;
            double m = (recordedArrivalUT - entryLiveUT) % rotationPeriod;
            if (m < 0.0)
                m += rotationPeriod;
            return m;
        }

        /// <summary>
        /// The PER-LOOP arrival hold W_N for replayed loop <paramref name="cycleIndex"/> (N). The reference
        /// hold <paramref name="w0"/> (W_0, from <see cref="ComputeArrivalAlignHoldSeconds"/>) aligns the
        /// destination rotation phase at the deorbit for ONE loop, but the synodic launch
        /// <paramref name="cadence"/> is not a whole number of destination rotations, so the unshifted live
        /// entry drifts <c>cadence mod T_rot</c> further around the spin each loop. Subtracting that per-loop
        /// drift re-aligns every loop:
        /// <c>W_N = ((W_0 - N * (cadence mod T_rot)) mod T_rot + T_rot) mod T_rot</c>. The double-mod-plus-T_rot
        /// form keeps W_N in [0, T_rot) for any sign of the inner term.
        ///
        /// GATED (the 13b regression fence): returns <paramref name="w0"/> unchanged when
        /// <paramref name="w0"/> &lt;= 0 (alignment Off / Drop, W_0 = 0), so the bare per-loop sawtooth never
        /// turns a zero hold nonzero and Off stays byte-identical. Also returns <paramref name="w0"/> unchanged
        /// for a degenerate <paramref name="rotationPeriod"/> (NaN / Infinity / &lt;= 0, the "no period"
        /// sentinel), so a re-aim unit with no destination rotation constraint keeps its constant hold. Pure;
        /// no Unity (xUnit-testable).
        /// </summary>
        internal static double ComputePerLoopArrivalHoldSeconds(
            double w0, long cycleIndex, double cadence, double rotationPeriod)
        {
            return Parsek.Reaim.LandingTurnHold.PerLoopHoldSeconds(w0, cycleIndex, cadence, rotationPeriod);
        }

        /// <summary>
        /// The SHARED per-loop arrival-hold resolution used by BOTH the span clock's primary hold
        /// dispatch and the launch-advance mirror (<see cref="ComputeCappedLaunchAdvanceSeconds"/>),
        /// so the two stay identical by construction instead of by manual mirroring: dispatches to
        /// the JOINT per-loop hold when the joint fields are valid (deriving entryOffset0 from the
        /// compressed-span map), else the shipped single-period hold. Pure.
        /// </summary>
        private static double ResolvePerLoopArrivalHold(
            double w0, long cycleIndex, double cadence,
            double alignPeriod,
            double phaseAnchorUT, double spanStartUT, IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldAtUT,
            double jointSecondaryPeriod, double jointSecondaryTolerance, int jointMaxWholeHoldPeriods,
            ArrivalTurnSource arrivalTurnSource,
            out bool jointValid,
            Parsek.Reaim.MoonLaunchTiming moonLaunch = null)
        {
            // A flight that starts at a moon arrives later than its even step by its window's own offset
            // (and the first wait round the moon), so W_0 and the joint check move by it.
            double later = moonLaunch != null ? moonLaunch.DepartureOffsetSeconds(cycleIndex) : 0.0;
            w0 = Parsek.Reaim.LandingTurnHold.HoldArrivingLater(w0, later, alignPeriod);
            if (moonLaunch != null)
                phaseAnchorUT += moonLaunch.FirstWaitSeconds + later;
            jointValid = !double.IsNaN(jointSecondaryPeriod)
                && !double.IsInfinity(jointSecondaryPeriod)
                && jointSecondaryPeriod > 0.0
                && jointMaxWholeHoldPeriods > 0
                && !double.IsNaN(arrivalHoldAtUT);
            // The window's arrival turn (W1 landings PR C) lengthens the single-period rotation hold
            // only: W'_N = (W_N + psi_N / 360 * T_rot) mod T_rot. A joint hold aligns a station period,
            // which a turned landing never carries, so the joint dispatch below reads no turn.
            if (!jointValid)
                return ApplyArrivalTurnToHold(
                    ComputePerLoopArrivalHoldSeconds(w0, cycleIndex, cadence, alignPeriod),
                    arrivalTurnSource, cycleIndex, alignPeriod);

            double entryOffset0 = phaseAnchorUT
                + (CompressSpanUT(arrivalHoldAtUT, loiterCuts) - spanStartUT) - arrivalHoldAtUT;
            return ComputePerLoopJointArrivalHoldSeconds(
                w0, cycleIndex, cadence, alignPeriod,
                jointSecondaryPeriod, jointSecondaryTolerance,
                entryOffset0, jointMaxWholeHoldPeriods);
        }

        /// <summary>
        /// The PER-LOOP JOINT arrival hold W_N for the D8 landing+station dual (the post-M4c
        /// SolveArrivalWindow wiring, docs/dev/design-mission-phasing-alignment.md D8): the
        /// station-lattice base hold from <see cref="ComputePerLoopArrivalHoldSeconds"/> (the STATION
        /// phase recurs EXACTLY every loop, zero drift - period <paramref name="stationPeriod"/> is
        /// the unit's <c>ArrivalAlignPeriodSeconds</c>), EXTENDED by the smallest whole number of
        /// station periods i in [0, <paramref name="maxWholeHoldPeriods"/>] that brings the
        /// destination ROTATION phase error within <paramref name="secondaryToleranceSeconds"/>. The
        /// rotation error is evaluated per loop from the ABSOLUTE offset
        /// <c>entryOffset0 + N*cadence + baseHold + i*T_station</c> (entryOffset0 =
        /// liveEntry_0 - recordedArrivalUT, the build-time base the caller derives from the
        /// compressed-span map), so the check never accumulates - each loop re-solves its own i_N,
        /// which is what makes a FIXED cadence compatible with two incommensurate periods. The
        /// build-time lattice feasibility gate (DestinationArrivalSolver.PlanJointHoldLattice)
        /// guarantees a within-tolerance i exists inside the budget; the bounded-best fallback here
        /// is defensive only (station stays exact, rotation best-effort - the caller warn-logs it).
        /// Degenerate joint inputs (NaN/non-positive secondary period, NaN offset, budget &lt;= 0)
        /// return the plain single-period hold, keeping every non-joint unit byte-identical. Pure;
        /// no Unity (xUnit-testable).
        /// </summary>
        internal static double ComputePerLoopJointArrivalHoldSeconds(
            double w0, long cycleIndex, double cadence, double stationPeriod,
            double secondaryPeriod, double secondaryToleranceSeconds,
            double entryOffset0Seconds, int maxWholeHoldPeriods)
        {
            double baseHold = ComputePerLoopArrivalHoldSeconds(w0, cycleIndex, cadence, stationPeriod);
            if (!(baseHold > 0.0) && !(w0 > 0.0))
                return baseHold; // hold disabled (w0 <= 0): the shipped Off fence, byte-identical
            if (double.IsNaN(stationPeriod) || double.IsInfinity(stationPeriod) || stationPeriod <= 0.0)
                return baseHold;
            if (double.IsNaN(secondaryPeriod) || double.IsInfinity(secondaryPeriod) || secondaryPeriod <= 0.0)
                return baseHold;
            if (double.IsNaN(secondaryToleranceSeconds) || secondaryToleranceSeconds < 0.0)
                return baseHold;
            if (double.IsNaN(entryOffset0Seconds) || double.IsNaN(cadence) || maxWholeHoldPeriods <= 0)
                return baseHold;

            // Absolute total shift from the recorded arrival at this loop's station-exact base point.
            double delta = entryOffset0Seconds + cycleIndex * cadence + baseHold;
            long bestI = 0;
            double bestErr = double.PositiveInfinity;
            for (long i = 0; i <= maxWholeHoldPeriods; i++)
            {
                double err = MissionPeriodicity.CircularPhaseError(delta + i * stationPeriod, secondaryPeriod);
                if (err <= secondaryToleranceSeconds)
                    return baseHold + i * stationPeriod;
                if (err < bestErr)
                {
                    bestErr = err;
                    bestI = i;
                }
            }
            // Defensive bounded-best: the build gate guarantees a hit, so reaching here means the
            // lattice drifted past the scanned horizon's structure. Station stays exact; the caller
            // detects the residual and warn-logs it (never silent).
            return baseHold + bestI * stationPeriod;
        }

        /// <summary>
        /// The PER-LOOP launch ADVANCE delta_N (seconds, in [0, T_sid)) to SUBTRACT from replayed loop
        /// <paramref name="cycleIndex"/> (N)'s nominal launch instant L_N so the launch body rotates to the
        /// SAME inertial orientation it had at the recorded launch DURING the in-SOI replay. Launching at
        /// <c>L_N - delta_N</c> (delta_N EARLIER than nominal) makes <c>currentUT - spanStartUT</c> a whole
        /// multiple of <c>T_sid</c> throughout the verbatim in-Kerbin-SOI replay, so the live launch-body
        /// rotation equals the recorded rotation and the body-fixed ascent / parking / escape coincide with
        /// the frozen inertial escape conic (the launch-&gt;escape render seam closes), launch on the real pad.
        /// The borrowed delta_N is REPAID as a coast hold at the Kerbin-SOI-exit boundary (see
        /// <see cref="TryComputeSpanLoopUT"/>), so the SOI-exit-and-onward timeline (heliocentric transfer,
        /// trans-target burn, destination arrival + its arrival hold) is back EXACTLY on the baseline L_N
        /// schedule (targeting + the arrival hold UNCHANGED).
        ///
        /// The alignment quantity is the LAUNCH DISPLACEMENT (NOT an absolute recorded-launch epoch): the
        /// loop's unshifted launch displacement from the recorded launch is
        /// <c>Off_N = (phaseAnchorUT - spanStartUT) + N * cadence</c> (the same quantity PadAlignLaunch
        /// snaps, <c>ReaimWindowPlanner.cs:211</c>, extended per loop;
        /// <c>phaseAnchorUT - spanStartUT == d0 - recordedDepartureUT</c> by <c>ReaimWindowPlanner.cs:124</c>).
        /// The in-SOI replay is rotation-aligned with the recorded launch iff <c>Off_N - delta_N</c> is a
        /// whole number of <c>T_sid</c>; the minimal BACKWARD advance that achieves this is
        /// <c>delta_N = (Off_N mod T_sid + T_sid) mod T_sid</c> (Off_N mod T_sid, the positive residual).
        /// The double-mod-plus-T_sid form keeps delta_N in [0, T_sid) for any sign and any N (a sawtooth in
        /// N, never growing with the loop index), exactly like <see cref="ComputePerLoopArrivalHoldSeconds"/>.
        ///
        /// <c>T_sid = Math.Abs(launchBodyRotationPeriod)</c> (the Math.Abs matches PadAlignLaunch's retrograde
        /// handling). Returns 0 for a degenerate <paramref name="launchBodyRotationPeriod"/> (NaN / Infinity /
        /// &lt;= 0, a non-rotating launch body: no pad realignment possible, no advance) or a NaN
        /// <paramref name="phaseAnchorUT"/> / <paramref name="spanStartUT"/> (matching the
        /// <see cref="ComputeArrivalAlignHoldSeconds"/> NaN guard). Pure; no Unity (xUnit-testable).
        ///
        /// <para>LAUNCH TURN (plan-reaim-departure-restitch.md section 3): a window that turns its
        /// launch side by psiD_N wants the planet psiD_N further round during the same replay, so its
        /// advance is <c>(delta_N - psiD_N / 360 * T) mod T</c>
        /// (<see cref="Parsek.Reaim.OrbitDepartureTurn.TurnedLaunchAdvanceSeconds"/>). This is the one
        /// place the clock applies it; the capped, overlap and first-instance advances all build on
        /// this value. A pad-snapped unit's untouched advance is exactly 0
        /// (<see cref="ArrivalTurnSource.UnturnedLaunchIsAligned"/>), and a window with no turn
        /// returns delta_N bit-equal.</para>
        /// </summary>
        internal static double ComputePerLoopLaunchAdvanceSeconds(
            double phaseAnchorUT, double spanStartUT, long cycleIndex, double cadence,
            double launchBodyRotationPeriod, ArrivalTurnSource arrivalTurnSource = null)
        {
            double tSid = Math.Abs(launchBodyRotationPeriod);
            if (double.IsNaN(tSid) || double.IsInfinity(tSid) || tSid <= 0.0)
                return 0.0;
            if (double.IsNaN(phaseAnchorUT) || double.IsNaN(spanStartUT))
                return 0.0;
            double raw = arrivalTurnSource != null && arrivalTurnSource.UnturnedLaunchIsAligned
                ? 0.0
                : Parsek.Reaim.OrbitDepartureTurn.UnturnedLaunchAdvanceSeconds(
                    phaseAnchorUT, spanStartUT, cycleIndex, cadence, launchBodyRotationPeriod);
            return arrivalTurnSource == null
                ? raw
                : Parsek.Reaim.OrbitDepartureTurn.TurnedLaunchAdvanceSeconds(
                    raw, arrivalTurnSource.LaunchTurnDegrees(cycleIndex), launchBodyRotationPeriod);
        }

        /// <summary>
        /// The CAPPED per-loop launch advance for replayed loop <paramref name="win"/> (the instance launched
        /// in cycle <c>win-1</c>'s idle tail): <c>min(delta_win, slack_{win-1})</c>, where
        /// <c>delta_win = ComputePerLoopLaunchAdvanceSeconds(...)</c> and <c>slack_{win-1}</c> is the LAUNCHING
        /// cycle's inter-cycle idle gap (<c>cadence - compressedSpan - W_{win-1}</c>). This is the SINGLE source
        /// of truth for the borrow-at-launch advance: <see cref="TryComputeSpanLoopUT"/> uses it for BOTH the
        /// region-B early launch of instance N+1 (launching in cycle N, slack_N) AND the region-A render of
        /// instance N (launched in cycle N-1, slack_{N-1}), so the SAME instance is capped to the SAME advance
        /// in both regions (no cycle-boundary discontinuity), and
        /// <see cref="MissionsWindowUI.ComputeNextRelaunchUT"/> uses it so the navigable launch time agrees with
        /// the clock. The borrow is bounded by the LAUNCHING cycle's slack so the early launch never overlaps
        /// the previous instance's still-live replay.
        ///
        /// The slack/clamp arithmetic MIRRORS <see cref="TryComputeSpanLoopUT"/> EXACTLY:
        /// <c>compressedSpan = (totalCut &gt; 0 &amp;&amp; totalCut &lt; span) ? span - totalCut : span</c>;
        /// <c>W_{win-1}</c> is <see cref="ComputePerLoopArrivalHoldSeconds"/> for the LAUNCHING cycle, clamped by
        /// <c>if (W &gt; 0 &amp;&amp; compressedSpan + W &gt; cadence) W = max(0, cadence - compressedSpan)</c>;
        /// <c>slack = max(0, cadence - compressedSpan - W_{win-1})</c>. A degenerate / NaN advance collapses to
        /// 0 (mirroring <see cref="ComputePerLoopLaunchAdvanceSeconds"/>). Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static double ComputeCappedLaunchAdvanceSeconds(
            double phaseAnchorUT, double spanStartUT, double spanEndUT, double cadence, long win,
            double launchBodyRotationPeriod, IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldSeconds, double arrivalAlignPeriod,
            double arrivalHoldAtUT = double.NaN,
            double arrivalJointSecondaryPeriod = double.NaN,
            double arrivalJointSecondaryTolerance = double.NaN,
            int arrivalJointMaxWholeHoldPeriods = 0,
            ArrivalTurnSource arrivalTurnSource = null)
        {
            double delta = ComputePerLoopLaunchAdvanceSeconds(
                phaseAnchorUT, spanStartUT, win, cadence, launchBodyRotationPeriod, arrivalTurnSource);
            if (!(delta > 0.0))
                return 0.0; // degenerate / NaN / already-aligned -> no advance (and nothing to cap)

            double span = spanEndUT - spanStartUT;
            double totalCut = TotalCutLength(loiterCuts);
            double compressedSpan = (totalCut > 0.0 && totalCut < span) ? span - totalCut : span;

            // W_{win-1}: the LAUNCHING cycle's per-loop arrival hold (the instance for window `win` launches in
            // cycle win-1's idle tail). Mirror TryComputeSpanLoopUT's hold derivation + clamp EXACTLY,
            // including the joint dispatch (D8 landing+station) when the joint fields are supplied.
            double w = (arrivalHoldSeconds > 0.0 && !double.IsInfinity(arrivalHoldSeconds)) ? arrivalHoldSeconds : 0.0;
            if (w > 0.0)
            {
                w = ResolvePerLoopArrivalHold(
                    w, win - 1, cadence, arrivalAlignPeriod,
                    phaseAnchorUT, spanStartUT, loiterCuts, arrivalHoldAtUT,
                    arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                    arrivalJointMaxWholeHoldPeriods, arrivalTurnSource, out _);
            }
            if (w > 0.0 && compressedSpan + w > cadence)
                w = Math.Max(0.0, cadence - compressedSpan);

            double slack = cadence - compressedSpan - w;
            if (slack < 0.0)
                slack = 0.0;
            return delta < slack ? delta : slack;
        }

        /// <summary>
        /// The BOUNDARY-OVERLAP launch advance for replayed loop <paramref name="win"/>: the advance the
        /// borrow-at-launch / repay-at-SOI-exit clock actually uses when the BOUNDARY-OVERLAP launch render
        /// (docs/dev/plan-launch-boundary-overlap.md, Design B) is in play. It is GATED, NOT blanket-uncapped:
        ///
        /// <list type="bullet">
        /// <item>When <c>rawDelta &lt;= cappedDelta</c> (the cap did NOT bite - the common, already-aligned
        /// slack&gt;0 loop), this returns the SAME value as <see cref="ComputeCappedLaunchAdvanceSeconds"/>, so the
        /// span clock primary, region B's early launch instant, and the boundary-overlap gate are ALL byte-identical
        /// to today (no secondary, no extra ghost / map vessel / polyline head). Zero regression surface.</item>
        /// <item>When <c>rawDelta &gt; cappedDelta</c> (the zero/low-slack loop the cap used to truncate, leaving a
        /// residual launch-&gt;escape seam), this returns the FULL <c>rawDelta</c> (uncapped). The launch realigns
        /// fully (the seam closes) and the early-launching NEXT instance is rendered as a SECONDARY ghost during the
        /// borrow window (the previous instance is far downstream near the destination by then, so the two ghosts sit
        /// at different places - no overlap with the still-live previous instance).</item>
        /// </list>
        ///
        /// The borrow window is then <c>[cadence - rawDelta, cadence)</c>. <c>rawDelta &lt; T_sid</c> by construction
        /// (<see cref="ComputePerLoopLaunchAdvanceSeconds"/> returns [0, T_sid)), so it is bounded by one sidereal
        /// day (~6 h for Kerbin) without any new constant. <see cref="ComputeCappedLaunchAdvanceSeconds"/> is KEPT
        /// intact (it remains the source of truth for the diagnostic <c>residualDeg</c> and is used by the cap-only
        /// readers); this helper is ADDED alongside it. A degenerate / NaN advance collapses to 0. Pure;
        /// no Unity (xUnit-testable).
        /// </summary>
        internal static double ComputeBoundaryOverlapAdvanceSeconds(
            double phaseAnchorUT, double spanStartUT, double spanEndUT, double cadence, long win,
            double launchBodyRotationPeriod, IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldSeconds, double arrivalAlignPeriod,
            double arrivalHoldAtUT = double.NaN,
            double arrivalJointSecondaryPeriod = double.NaN,
            double arrivalJointSecondaryTolerance = double.NaN,
            int arrivalJointMaxWholeHoldPeriods = 0,
            ArrivalTurnSource arrivalTurnSource = null)
        {
            double rawDelta = ComputePerLoopLaunchAdvanceSeconds(
                phaseAnchorUT, spanStartUT, win, cadence, launchBodyRotationPeriod, arrivalTurnSource);
            if (!(rawDelta > 0.0))
                return 0.0; // degenerate / NaN / already-aligned -> no advance (and no boundary overlap)

            double cappedDelta = ComputeCappedLaunchAdvanceSeconds(
                phaseAnchorUT, spanStartUT, spanEndUT, cadence, win,
                launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalAlignPeriod,
                arrivalHoldAtUT, arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                arrivalJointMaxWholeHoldPeriods, arrivalTurnSource);

            // Boundary overlap engages ONLY when the cap actually bites (the residual-seam loops): then use the
            // full raw delta so the launch realigns; otherwise the value equals the capped advance (byte-identical
            // to today, no secondary).
            return (rawDelta > cappedDelta + 1e-9) ? rawDelta : cappedDelta;
        }

        /// <summary>
        /// The launch advance of the FIRST loop instance (window 0) of a launch-hold unit. Every later instance
        /// borrows its advance from the previous cycle's idle tail; instance 0 has no previous cycle, so it
        /// borrows from the time before <paramref name="phaseAnchorUT"/>, where only the real first run exists.
        /// That borrow is floored at the recorded span's end (<paramref name="spanEndUT"/>), so the first copy
        /// never launches while the real first run is still flying (operator ruling 2026-09-24): with
        /// <c>A0 = ComputeBoundaryOverlapAdvanceSeconds(win 0)</c> and <c>room = phaseAnchorUT - spanEndUT</c>
        /// the result is <c>min(A0, room)</c> and <paramref name="launchesBeforeAnchor"/> is true. When the floor
        /// bites (<c>room &lt; A0</c>) instance 0 still launches from the pad, at the span end, with the shorter
        /// advance; the SOI-exit repay shrinks with it, so everything from the SOI exit on stays on the baseline
        /// schedule, and only that loop keeps a residual launch-&gt;escape seam of the part cut off (the same trade
        /// as the cap on later loops). An anchor at or before the span end (<c>room &lt;= 0</c>, rare: the window planner
        /// floors the departure, not the anchor, at the span end) has no room at all: the result is <c>A0</c> unchanged and
        /// <paramref name="launchesBeforeAnchor"/> is false, so nothing launches before the anchor (the clock's
        /// treatment before this rule). The span clock (cycle 0 and the pre-anchor stretch),
        /// <see cref="ComputeFirstLoopInstanceStartUT"/> and <see cref="MissionsWindowUI.ComputeNextRelaunchUT"/>
        /// all read it, so they agree. Callers gate on the launch hold being engaged. Pure; no Unity.
        /// </summary>
        internal static double ComputeFirstInstanceLaunchAdvanceSeconds(
            double phaseAnchorUT, double spanStartUT, double spanEndUT, double cadence,
            double launchBodyRotationPeriod, IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldSeconds, double arrivalAlignPeriod,
            out bool launchesBeforeAnchor,
            double arrivalHoldAtUT = double.NaN,
            double arrivalJointSecondaryPeriod = double.NaN,
            double arrivalJointSecondaryTolerance = double.NaN,
            int arrivalJointMaxWholeHoldPeriods = 0,
            ArrivalTurnSource arrivalTurnSource = null)
        {
            launchesBeforeAnchor = false;
            double advance = ComputeBoundaryOverlapAdvanceSeconds(
                phaseAnchorUT, spanStartUT, spanEndUT, cadence, 0,
                launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalAlignPeriod,
                arrivalHoldAtUT, arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                arrivalJointMaxWholeHoldPeriods, arrivalTurnSource);
            if (!(advance > 0.0))
                return 0.0;
            double room = phaseAnchorUT - spanEndUT;
            if (!(room > 0.0))
                return advance;
            launchesBeforeAnchor = true;
            return advance < room ? advance : room;
        }

        /// <summary>
        /// Where on the compressed-span phase axis every window repays its early launch: the unit's
        /// one wait (<see cref="LoopUnit.RecordedSoiExitUT"/>), before the sphere exit where the unit
        /// has an orbit to wait on. The repay's length is the same wherever it stands, so the exit and
        /// everything after it play at the same live time. NaN when the unit has none. Pure.
        /// </summary>
        internal static double LaunchHoldPhasePos(
            double soiExitAtUT, IReadOnlyList<LoopCut> loiterCuts, double spanStartUT)
            => double.IsNaN(soiExitAtUT) ? double.NaN : CompressSpanUT(soiExitAtUT, loiterCuts) - spanStartUT;

        /// <summary>
        /// Effective-span phase -&gt; compressed-span phase under an arrival HOLD of
        /// <paramref name="holdSeconds"/> inserted at compressed-span phase position
        /// <paramref name="holdPhasePos"/> (the heliocentric-&gt;capture boundary, in compressed-span phase
        /// from spanStart). Before the boundary the mapping is identity; ACROSS the hold window the phase
        /// is HELD at the boundary (the ghost waits at SOI arrival); AFTER it, the phase resumes shifted
        /// EARLIER by the hold (the recorded in-SOI sequence, just deferred in live time). The inverse of
        /// the removal <see cref="CompressSpanUT"/> performs: this INSERTS dead time. Identity for
        /// <paramref name="holdSeconds"/> &lt;= 0. The caller then maps the returned compressed-span phase
        /// through <see cref="DecompressSpanUT"/> (loiter cuts) to the recorded loopUT, so holds and cuts
        /// compose. Pure.
        /// </summary>
        internal static double ApplyArrivalHoldToPhase(
            double effectivePhase, double holdPhasePos, double holdSeconds)
        {
            if (double.IsNaN(holdSeconds) || holdSeconds <= 0.0)
                return effectivePhase;
            if (effectivePhase <= holdPhasePos)
                return effectivePhase;                  // before the boundary: identity
            if (effectivePhase <= holdPhasePos + holdSeconds)
                return holdPhasePos;                    // within the hold: held at the boundary (waiting)
            return effectivePhase - holdSeconds;        // after the hold: recorded sequence, deferred
        }

        /// <summary>
        /// The seconds flown since the hold of <see cref="ApplyArrivalHoldToPhase"/> began: 0 up to
        /// it, <paramref name="holdSeconds"/> on its last instant, 0 again after it. A direct
        /// hop's hold is a whole number of laps, so the ship is at the same place on both sides of
        /// that step. Pure.
        /// </summary>
        internal static double CoastLeadAtPhase(double effectivePhase, double holdPhasePos, double holdSeconds)
        {
            return holdSeconds > 0.0 && effectivePhase > holdPhasePos
                && effectivePhase <= holdPhasePos + holdSeconds
                ? effectivePhase - holdPhasePos : 0.0;
        }

        /// <summary>
        /// The recorded UT of a phase the arrival hold has been applied to: the ship waits ON
        /// <paramref name="arrivalHoldAtUT"/>, the first instant of the target planet's leg, and never
        /// before it. Legs are half-open, so a clock standing one rounding step short reads as the Sun leg
        /// for the whole wait: the ship stands still in space, the planet moves on by its own speed times
        /// the wait, and the ship jumps onto it at the end. Taking a loiter cut and the span start off and
        /// putting them back does round that way, for a few in a hundred missions with a cut. Bit for
        /// bit the plain mapping everywhere else. Both copies of the loop clock read their time here. Pure.
        /// </summary>
        internal static double RecordedUTPastArrivalHold(
            double cutPhase, double holdPhasePos, double holdSeconds, double arrivalHoldAtUT,
            double spanStartUT, IReadOnlyList<LoopCut> loiterCuts)
        {
            double recordedUT = DecompressSpanUT(spanStartUT + cutPhase, loiterCuts);
            return holdSeconds > 0.0 && cutPhase >= holdPhasePos && recordedUT < arrivalHoldAtUT
                ? arrivalHoldAtUT
                : recordedUT;
        }

        /// <summary>
        /// Effective-span phase -&gt; compressed-span phase under an M4b loiter EXTENSION of
        /// <paramref name="extLen"/> seconds inserted at compressed-span phase position
        /// <paramref name="insertPos"/> (the start of the phasing run's LAST recorded rev). Unlike
        /// the arrival hold (which freezes the ghost at a boundary), the inserted dead time WRAPS
        /// the final recorded parking rev: within the window the phase maps to
        /// <c>insertPos + ((phase - insertPos) mod wrapPeriod)</c>, so the ghost keeps orbiting the
        /// same closed orbit (whole-rev sawtooth, position-/velocity-continuous at every seam);
        /// after the window the phase resumes shifted EARLIER by extLen and the final rev plays
        /// once more for real before exiting the loiter. extLen is a whole multiple of
        /// <paramref name="wrapPeriod"/> by construction (d * T_park), so the exit seam is exact.
        /// Identity for a non-positive/NaN extension or degenerate inputs. Pure.
        /// </summary>
        internal static double ApplyLoiterExtensionToPhase(
            double phase, double insertPos, double extLen, double wrapPeriod)
        {
            if (double.IsNaN(extLen) || extLen <= 0.0
                || double.IsNaN(insertPos)
                || double.IsNaN(wrapPeriod) || double.IsInfinity(wrapPeriod) || wrapPeriod <= 0.0)
                return phase;
            if (phase <= insertPos)
                return phase;                            // before the loiter tail: identity
            if (phase < insertPos + extLen)
                return insertPos + ((phase - insertPos) % wrapPeriod); // wrapping the final rev
            return phase - extLen;                       // after the extension: recorded, deferred
        }

        /// <summary>
        /// The phase of window <paramref name="window"/> of a moon launch with its wait in the moon's
        /// parking orbit taken out: the recorded revolution before the orbit's end comes round again until
        /// the moon is in place, then the flight runs on. A flight that waits docked at the station it went up to
        /// first (<see cref="Parsek.Reaim.MoonLaunchTiming.Climb"/>) stands at one recorded instant instead. Identity
        /// without either. Pure.
        /// </summary>
        internal static double ApplyMoonWaitToPhase(
            Parsek.Reaim.MoonLaunchTiming moonLaunch, long window, double phaseFromLaunch,
            IReadOnlyList<LoopCut> loiterCuts, double spanStartUT)
        {
            if (moonLaunch?.Climb != null)
            {
                double holdPhase = CompressSpanUT(moonLaunch.Climb.HoldUT, loiterCuts) - spanStartUT;
                return phaseFromLaunch <= holdPhase ? phaseFromLaunch
                    : Math.Max(holdPhase, phaseFromLaunch - moonLaunch.WindowAt(window).WaitSeconds);
            }
            if (moonLaunch?.Pad == null)
                return phaseFromLaunch;
            return ApplyLoiterExtensionToPhase(
                phaseFromLaunch,
                CompressSpanUT(moonLaunch.Pad.RevolutionStartUT, loiterCuts) - spanStartUT,
                moonLaunch.WindowAt(window).WaitSeconds, moonLaunch.Pad.ParkPeriodSeconds);
        }

        /// <summary>
        /// The M4b knob's per-frame BODY-FIXED TIME SHIFT for a scheduled unit member: how much
        /// LATER (positive, loiter extension) or EARLIER (negative, loiter cut) the live replay of
        /// recorded UT <paramref name="loopUT"/> happens relative to the rotation-aligned baseline
        /// <c>launchUT + (loopUT - spanStartUT)</c>. Body-fixed point sections (vacuum burn arcs
        /// recorded as lat/lon/alt) replayed with a non-zero shift render rotated with the planet
        /// by <c>shift mod T_rot</c> (the 2026-06-11 playtest's 46-degree map-icon teleports);
        /// positioning derotates by this value via
        /// <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/>. Exact in EVERY clock
        /// phase including the extension wrap's sawtooth passes (the formula compares live phase to
        /// recorded offset directly); identically 0 for a launch flown as recorded (where
        /// <c>loopUT = spanStart + phase</c> by construction) - callers gate on
        /// <see cref="MissionRelaunchSchedule.LaunchRetimesCoast"/> to keep that exactness free of
        /// float dust. Pure.
        /// </summary>
        internal static double ComputeScheduledBodyFixedShiftSeconds(
            double currentUT, double launchUT, double loopUT, double spanStartUT)
        {
            return (currentUT - launchUT) - (loopUT - spanStartUT);
        }

        /// <summary>The same for a launch of <paramref name="schedule"/>, whose docked time left out
        /// before <paramref name="loopUT"/> is no shift: before the flight it is what the run starts
        /// later by, so the flight stands against the body as recorded, and the ground legs are
        /// fixed to the body anyway. Nor are the laps changed before a stretch of member
        /// <paramref name="memberIndex"/> that keeps its place over the ground
        /// (<see cref="MissionRelaunchSchedule.GroundRestoredSeconds"/>). Pure.</summary>
        internal static double ComputeScheduledBodyFixedShiftSeconds(
            MissionRelaunchSchedule schedule, int memberIndex, long launchCycle,
            double currentUT, double launchUT, double loopUT, double spanStartUT)
        {
            if (schedule.Landing != null && schedule.Landing.Stands(memberIndex))
                return 0.0;
            double late = ComputeScheduledBodyFixedShiftSeconds(currentUT, launchUT, loopUT, spanStartUT);
            if (schedule.TryGetPathShiftSeconds(memberIndex, loopUT, launchCycle, late, out double shift))
                return shift;
            return late
                + schedule.StayCutSecondsBefore(loopUT)
                - schedule.GroundRestoredSeconds(memberIndex, loopUT, launchCycle);
        }

        /// <summary>
        /// Resolves the body-fixed time shift for committed member <paramref name="committedIndex"/>
        /// at the current frame: 0 unless the member belongs to a loop unit whose schedule carries
        /// the M4b phasing knob (or the member is a station approach's carrier sampled on its skewed
        /// clock) and a launch is active at <paramref name="currentUT"/>, or to a re-aimed loop past
        /// a cut parking orbit (<see cref="ResolveLaunchCutShiftSeconds"/>).
        /// <paramref name="loopUT"/> must be the same span-clock loopUT the caller renders at, or the moment an
        /// older launch is at on its fall, which is answered for that launch (<see cref="AskTheLaunchDrawn"/>).
        /// The surface seam for map markers / tracking-station sampling (the flight engine computes
        /// the same value inline from the unit it already holds). <paramref name="riderIndex"/> names the
        /// debris drawn on the member's clock, -1 for the member itself. Pure.
        /// </summary>
        internal static double ComputeUnitMemberBodyFixedShiftSeconds(
            int committedIndex, double currentUT, double loopUT, LoopUnitSet units, int riderIndex = -1)
        {
            if (units == null || !units.TryGetUnitForMember(committedIndex, out LoopUnit unit))
                return 0.0;
            // The cut shift reads the drawn moment itself: it may end with the span, short of the fall.
            double drawnUT = loopUT;
            AskTheLaunchDrawn(unit, committedIndex, ref currentUT, ref loopUT);
            if (unit.TakesLaunchCut)
                return unit.LaunchCutAt(currentUT, riderIndex >= 0 ? riderIndex : committedIndex)
                    ?.ShiftAt(drawnUT) ?? 0.0;
            // A station approach's carrier is sampled on its skewed clock (ResolveStationApproachMapUT),
            // so its body-fixed samples turn back by the skew on a launch flown as recorded too.
            return unit.Launches.PlanetTurnSeconds(
                currentUT, loopUT, onStationClock: unit.StationApproachOf(committedIndex) != null, member: committedIndex);
        }

        /// <summary>
        /// Span loop clock for a chain-loop unit. Walks a single loop phase over the whole
        /// unit span [<paramref name="spanStartUT"/>, <paramref name="spanEndUT"/>] and
        /// returns the <paramref name="loopUT"/> inside that span plus the 0-based unit cycle
        /// index. v1 cadence == span duration, so the wrap from spanEnd back to spanStart is
        /// seamless (no pause window): unlike <see cref="ComputeLoopPhaseFromUT"/> there is no
        /// inter-cycle pause to report.
        ///
        /// <paramref name="loiterCuts"/> (re-aim only) excises whole-period loiters: the phase then wraps
        /// over the COMPRESSED span (<c>span - totalCut</c>) and the clamped compressed phase is remapped
        /// to a recorded loopUT that SKIPS the cut intervals. Null/empty cuts =&gt; byte-identical to the
        /// pre-compression clock (every non-re-aim caller). Only the uniform path honors the STATIC
        /// <paramref name="loiterCuts"/> list; the <paramref name="schedule"/> path ignores it (re-aim
        /// always passes schedule = null). A knob-engaged schedule instead carries its OWN per-launch
        /// cuts/extension (<see cref="MissionRelaunchSchedule.TryGetLaunchTiming"/>, M4b), which the
        /// schedule branch applies per launch.
        ///
        /// The cadence is clamped to <see cref="LoopTiming.MinCycleDuration"/> INSIDE this
        /// helper (edge 14): the span clock does NOT route through ResolveLoopInterval, so it
        /// does not inherit that clamp for free. A clamped cadence longer than the span leaves
        /// the clock parked at spanEndUT for the tail of each cycle.
        ///
        /// Returns false (loopUT = spanStartUT, cycleIndex = 0) when currentUT is before the
        /// span start or the span has zero/negative duration, so callers never see a negative
        /// phase. Pure except a single rate-limited Verbose line emitted once per replayed loop
        /// ONLY on the re-aim per-loop-hold branch (<paramref name="arrivalHoldSeconds"/> &gt; 0 with a
        /// valid <paramref name="arrivalHoldAlignPeriod"/>); the common path stays silent and
        /// per-frame callers still own their own rate-limiting.
        ///
        /// <paramref name="isInInterCycleTail"/> (mirrors <see cref="ComputeLoopPhaseFromUT"/>'s
        /// isInPause) is true exactly when the phase has run past the span and the clock is parked
        /// at spanEndUT waiting for the next cycle: the idle "tail" that only exists when
        /// cadence > span. For the loop feature cadence == span, so the phase never reaches the
        /// span in the play branch and the boundary-rollback branch reports false — the flag is
        /// ALWAYS false there (zero behavior change). A future cadence > span producer (logistics
        /// supply routes: dispatch interval >= transit) reads this to HIDE the ghost during the
        /// parked tail (vessel delivered, nothing in transit) instead of freezing the last
        /// segment's ghost at the dock. False on both early return paths and at the legitimate
        /// end-of-cycle / wrap boundary.
        /// </summary>
        internal static bool TryComputeSpanLoopUT(
            double currentUT,
            double phaseAnchorUT,
            double spanStartUT,
            double spanEndUT,
            double cadenceSeconds,
            out double loopUT,
            out long cycleIndex,
            out bool isInInterCycleTail,
            MissionRelaunchSchedule schedule = null,
            IReadOnlyList<LoopCut> loiterCuts = null,
            double arrivalHoldSeconds = 0.0,
            double arrivalHoldAtUT = double.NaN,
            double arrivalHoldAlignPeriod = double.NaN,
            double launchBodyRotationPeriod = double.NaN,
            bool launchHoldEngaged = false,
            double soiExitAtUT = double.NaN,
            double arrivalJointSecondaryPeriod = double.NaN,
            double arrivalJointSecondaryTolerance = double.NaN,
            int arrivalJointMaxWholeHoldPeriods = 0,
            ArrivalTurnSource arrivalTurnSource = null,
            Parsek.Reaim.MoonLaunchTiming moonLaunch = null)
        {
            // PRIMARY-ONLY wrapper (docs/dev/plan-launch-boundary-overlap.md 2.1): returns only the continuing
            // instance N (the long-lived through-line the camera follows). The OPTIONAL boundary-overlap secondary
            // (instance N+1's early in-SOI launch) is exposed by ComputeSpanLoopFrame for the dual-clock dispatch.
            // Every existing caller (the resolver windowIndex with schedule:null, the watch clock, KSC, the
            // loop-synced debris parent clock, the single-instance scenes) stays byte-identical: the primary equals
            // today's region-A render, and on already-aligned (slack>0) loops the boundary-overlap advance equals
            // the old capped advance, so the primary is unchanged.
            SpanLoopFrame frame = ComputeSpanLoopFrame(
                currentUT, phaseAnchorUT, spanStartUT, spanEndUT, cadenceSeconds,
                schedule, loiterCuts, arrivalHoldSeconds, arrivalHoldAtUT, arrivalHoldAlignPeriod,
                launchBodyRotationPeriod, launchHoldEngaged, soiExitAtUT,
                arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance, arrivalJointMaxWholeHoldPeriods, arrivalTurnSource,
                moonLaunch);
            loopUT = frame.LoopUT;
            cycleIndex = frame.CycleIndex;
            isInInterCycleTail = frame.IsInInterCycleTail;
            return frame.Resolved;
        }

        /// <summary>
        /// The dual-clock span-loop frame (docs/dev/plan-launch-boundary-overlap.md, Design B): the body of the old
        /// <see cref="TryComputeSpanLoopUT"/> with two changes - (1) the launch advance (region A) and the next
        /// instance's advance (region B) come from <see cref="ComputeBoundaryOverlapAdvanceSeconds"/> (gated full
        /// raw delta on the zero-slack residual-seam loops, the old capped advance otherwise), and (2) region B no
        /// longer mutates the PRIMARY's cycle - the primary stays on the continuing instance N for the whole cycle
        /// (region-A formula across the borrow window) and the early-launching instance N+1 is emitted as the
        /// OPTIONAL SECONDARY. The secondary is present ONLY inside the borrow window
        /// <c>phaseInCycle &gt;= cadence - advNext</c> AND only when the boundary overlap actually engages
        /// (<c>advNext</c> exceeds the cap = the cap bit = the residual-seam loop). On already-aligned (slack&gt;0)
        /// loops and the not-engaged / not-re-aim path the boundary-overlap advance equals the old capped advance,
        /// region B never fires (advNext == capped), so <c>HasSecondary == false</c> and the primary is
        /// byte-identical to today.
        /// </summary>
        internal static SpanLoopFrame ComputeSpanLoopFrame(
            double currentUT,
            double phaseAnchorUT,
            double spanStartUT,
            double spanEndUT,
            double cadenceSeconds,
            MissionRelaunchSchedule schedule = null,
            IReadOnlyList<LoopCut> loiterCuts = null,
            double arrivalHoldSeconds = 0.0,
            double arrivalHoldAtUT = double.NaN,
            double arrivalHoldAlignPeriod = double.NaN,
            double launchBodyRotationPeriod = double.NaN,
            bool launchHoldEngaged = false,
            double soiExitAtUT = double.NaN,
            double arrivalJointSecondaryPeriod = double.NaN,
            double arrivalJointSecondaryTolerance = double.NaN,
            int arrivalJointMaxWholeHoldPeriods = 0,
            ArrivalTurnSource arrivalTurnSource = null,
            Parsek.Reaim.MoonLaunchTiming moonLaunch = null)
        {
            double loopUT = spanStartUT;
            long cycleIndex = 0;
            bool isInInterCycleTail = false;
            bool hasSecondary = false;
            double secondaryLoopUT = spanStartUT;
            long secondaryCycleIndex = 0;

            double span = spanEndUT - spanStartUT;
            if (span <= 0)
                return new SpanLoopFrame(false, loopUT, cycleIndex, isInInterCycleTail, false, secondaryLoopUT, secondaryCycleIndex);

            // Zero-drift per-window reschedule (docs/dev/plans/zero-drift-reschedule.md): when a
            // non-uniform schedule is attached, the active relaunch is the largest scheduled launch
            // <= currentUT (NOT phaseAnchorUT + n*cadence). The phase within the span is measured
            // from that launch; the clock parks at spanEnd between launches (interval > span always
            // for a scheduled unit, so the tail engages and the caller hides all members - render
            // nothing in the gap). Null schedule -> the uniform path below, byte-identical.
            if (schedule != null)
                return ComputeScheduledSpanLoopFrame(
                    currentUT, phaseAnchorUT, spanStartUT, span, schedule, loiterCuts, arrivalHoldSeconds);

            // A flight that starts at a moon launches so that it leaves on a whole moon orbit
            // (MoonLaunchTiming): find the
            // window by its own launch, then run the plain clock from that launch.
            if (moonLaunch != null)
            {
                if (!moonLaunch.TryResolveWindow(currentUT - phaseAnchorUT, out long moonWindow))
                    return new SpanLoopFrame(false, loopUT, cycleIndex, isInInterCycleTail, false, secondaryLoopUT, secondaryCycleIndex);
                double moonLaunchUT = phaseAnchorUT
                    + (moonWindow * cadenceSeconds + moonLaunch.LaunchOffsetSeconds(moonWindow));
                double moonUT = Math.Max(currentUT, moonLaunchUT);
                if (moonLaunch.WaitsOnTheWay)
                    moonUT = moonLaunchUT + ApplyMoonWaitToPhase(
                        moonLaunch, moonWindow, moonUT - moonLaunchUT, loiterCuts, spanStartUT);
                // This window's own wait at the target, constant for the one cycle the plain clock runs.
                double moonHold = 0.0;
                if (arrivalHoldSeconds > 0.0)
                    ResolveSpanLoopHoldsAndSlack(
                        span, Math.Max(cadenceSeconds, LoopTiming.MinCycleDuration), moonWindow, phaseAnchorUT,
                        spanStartUT, loiterCuts, arrivalHoldSeconds, arrivalHoldAtUT, arrivalHoldAlignPeriod,
                        arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                        arrivalJointMaxWholeHoldPeriods, out _, out moonHold, arrivalTurnSource, moonLaunch);
                SpanLoopFrame one = ComputeSpanLoopFrame(
                    moonUT, moonLaunchUT, spanStartUT, spanEndUT, cadenceSeconds,
                    null, loiterCuts, moonHold, arrivalHoldAtUT);
                // The next launch may be up to one moon orbit later than the even step: the plain clock
                // would restart the flight there, this one stays parked at its end.
                if (one.CycleIndex > 0)
                    return new SpanLoopFrame(true, spanEndUT, moonWindow, true, false, secondaryLoopUT, secondaryCycleIndex);
                loopUT = one.LoopUT;
                double moonCoastLead = 0.0;
                if (moonHold > 0.0)
                    TryFlyThroughArrivalHold(
                        moonUT - moonLaunchUT, CompressSpanUT(arrivalHoldAtUT, loiterCuts) - spanStartUT, moonHold,
                        arrivalHoldAtUT, arrivalTurnSource, moonWindow, ref loopUT, ref moonCoastLead);
                return new SpanLoopFrame(one.Resolved, loopUT, moonWindow, one.IsInInterCycleTail, false,
                    secondaryLoopUT, secondaryCycleIndex, moonCoastLead);
            }

            // Edge 14: clamp the cadence here. The span clock has no ResolveLoopInterval clamp.
            double cycleDuration = Math.Max(cadenceSeconds, LoopTiming.MinCycleDuration);

            // The first instance's launch advance (launch hold only): instance 0 launches firstLaunchAdvance BEFORE
            // the anchor (floored at the span end), so the clock resolves from that launch on. Before it, and before
            // the anchor on every unit without a launch hold, no instance exists.
            bool firstLaunchesBeforeAnchor = false;
            double firstLaunchAdvance = launchHoldEngaged
                ? ComputeFirstInstanceLaunchAdvanceSeconds(
                    phaseAnchorUT, spanStartUT, spanEndUT, cycleDuration,
                    launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalHoldAlignPeriod,
                    out firstLaunchesBeforeAnchor, arrivalHoldAtUT, arrivalJointSecondaryPeriod,
                    arrivalJointSecondaryTolerance, arrivalJointMaxWholeHoldPeriods, arrivalTurnSource)
                : 0.0;
            if (currentUT < phaseAnchorUT
                && !(firstLaunchesBeforeAnchor && currentUT >= phaseAnchorUT - firstLaunchAdvance))
                return new SpanLoopFrame(false, loopUT, cycleIndex, isInInterCycleTail, false, secondaryLoopUT, secondaryCycleIndex);

            // Phase is measured from the anchor (the UT the loop was enabled at), NOT the absolute
            // span start: at enable-time elapsed == 0 -> phase 0 -> loopUT == spanStartUT, so every
            // enable (and re-enable) restarts the looped mission from the recording's start. When
            // phaseAnchorUT == spanStartUT this reduces to the old absolute-phase behavior. Before the anchor
            // (instance 0's early launch, launch hold only) the phase is negative and the cycle is 0, so region A
            // below gives phaseFromLaunch = elapsed + firstLaunchAdvance, 0 at the launch.
            double elapsed = currentUT - phaseAnchorUT;
            cycleIndex = elapsed < 0.0 ? 0L : (long)(elapsed / cycleDuration);
            double phaseInCycle = elapsed - (cycleIndex * cycleDuration);

            // Per-loop LAUNCH ALIGNMENT (docs/dev/design-reaim-launch-hold-seam.md, borrow-at-launch /
            // repay-at-SOI-exit): closes the launch->escape render seam for the span>=synodic re-aim regime
            // PadAlignLaunch declines (cadence != synodic). For replayed loop N the launch happens delta_N
            // EARLIER (at L_N - delta_N) so the in-Kerbin-SOI verbatim replay (ascent + parking + escape) runs
            // at the RECORDED launch-body rotation (currentUT - spanStartUT is a whole multiple of T_sid),
            // closing the seam; the borrowed delta_N is REPAID as a coast hold inserted at the SOI-exit
            // boundary, so everything from the SOI exit onward (heliocentric transfer, trans-target burn,
            // destination arrival + its arrival hold, landing) is UNCHANGED vs baseline. delta_N is computed
            // AFTER cycleIndex / phaseInCycle (like the per-loop arrival hold) so it never changes cadence, the
            // phase anchor, the cycle index, or the resolver's window-index<->departure map. Gated on
            // launchHoldEngaged (the builder sets it only when re-aim engaged && !pad.Applied && plan.Supported
            // && a valid SOI-exit boundary); a degenerate T_sid returns 0. Every other caller passes the
            // default (not engaged, NaN period), so the helper returns 0 and the clock stays byte-identical.
            //
            // The raw uncapped delta for THIS cycle's instance N (region A renders instance N). The BOUNDARY-OVERLAP
            // advance (docs/dev/plan-launch-boundary-overlap.md 2.2) is computed below through
            // ComputeBoundaryOverlapAdvanceSeconds: on an already-aligned (slack>0) loop it returns the OLD capped
            // advance (= min(delta_N, slack_{N-1}), byte-identical), so region A and region B agree on the same
            // instance's advance and the cycle boundary is continuous; on a zero/low-slack loop where the cap used to
            // bite (the residual-seam loops) it returns the FULL raw delta so the launch realigns and an N+1 secondary
            // is emitted for the borrow window. The OLD capped advance is ALSO computed (cappedLaunchAdvance) - it
            // remains the source of truth for the diagnostic residualDeg (rawDeltaN - cappedAdvance), and
            // MissionsWindowUI.ComputeNextRelaunchUT now reads ComputeBoundaryOverlapAdvanceSeconds so the navigable
            // launch time agrees with the clock. The boundary-overlap advance is gated so a not-engaged / not-re-aim
            // caller gets 0 and the clock is byte-identical.
            double rawLaunchAdvance;
            double cappedLaunchAdvance;
            double launchAdvance = ResolveSpanLoopLaunchAdvances(
                launchHoldEngaged, phaseAnchorUT, spanStartUT, spanEndUT, cycleDuration, cycleIndex,
                launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalHoldAlignPeriod,
                arrivalHoldAtUT, arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                arrivalJointMaxWholeHoldPeriods, out rawLaunchAdvance, out cappedLaunchAdvance, arrivalTurnSource);
            // Instance 0 borrows from before the anchor, not from a previous cycle: its advance is the floored
            // first-instance advance, the same value its pre-anchor launch used, so the anchor is continuous.
            bool firstInstanceFloored = false;
            if (launchHoldEngaged && cycleIndex == 0)
            {
                firstInstanceFloored = firstLaunchAdvance < launchAdvance - 1e-9;
                launchAdvance = firstLaunchAdvance;
            }
            // Whether the boundary overlap ENGAGES for the region-A instance N (the cap bit -> full raw delta used).
            // On an already-aligned loop launchAdvance == cappedLaunchAdvance and this is false (no secondary).
            bool boundaryOverlapEngagedA = launchAdvance > cappedLaunchAdvance + 1e-9;

            // Loiter compression, the arrival hold W_N and the slack the holds leave in the cadence.
            double compressedSpan;
            double hold;
            double slack = ResolveSpanLoopHoldsAndSlack(
                span, cycleDuration, cycleIndex, phaseAnchorUT, spanStartUT, loiterCuts,
                arrivalHoldSeconds, arrivalHoldAtUT, arrivalHoldAlignPeriod,
                arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance, arrivalJointMaxWholeHoldPeriods,
                out compressedSpan, out hold, arrivalTurnSource);

            // The SOI-exit repay boundary in compressed-span phase (from spanStart): where the delta_N coast
            // hold is inserted so the SOI-exit-and-onward timeline returns to baseline. Mirrors how the arrival
            // hold derives holdPhasePos from arrivalHoldAtUT. Falls back to NaN (no SOI hold) when the launch
            // alignment is not engaged or the boundary is degenerate. The PRIMARY uses this (region-A semantics
            // for the whole cycle); the SECONDARY computes its own below.
            double soiExitPhasePos = launchAdvance > 0.0
                ? LaunchHoldPhasePos(soiExitAtUT, loiterCuts, spanStartUT)
                : double.NaN;
            // The NEXT instance's boundary-overlap advance (instance N+1, launching early at
            // phaseInCycle = cadence - advNext of THIS cycle, borrowing advNext from this cycle's idle tail). On a
            // residual-seam loop ComputeBoundaryOverlapAdvanceSeconds(win=cycleIndex+1) returns the full raw delta;
            // on an already-aligned loop it returns the old capped advance and region B never fires (advNext stays
            // == cappedAdvNext, no secondary). The cap-only value is kept for the diagnostic.
            double rawAdvNext;
            double cappedAdvNext;
            double advNext = ResolveSpanLoopLaunchAdvances(
                launchHoldEngaged, phaseAnchorUT, spanStartUT, spanEndUT, cycleDuration, cycleIndex + 1,
                launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalHoldAlignPeriod,
                arrivalHoldAtUT, arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                arrivalJointMaxWholeHoldPeriods, out rawAdvNext, out cappedAdvNext, arrivalTurnSource);
            // Whether the boundary overlap ENGAGES for the next instance N+1 (the cap bit for it -> full raw delta).
            // The secondary is emitted ONLY when this is true (the residual-seam loops); on already-aligned loops
            // advNext == cappedAdvNext so this is false and there is NO secondary (byte-identical to today).
            bool boundaryOverlapEngagedNext = advNext > cappedAdvNext + 1e-9;

            // DUAL-CLOCK boundary-overlap phase model (docs/dev/plan-launch-boundary-overlap.md, Design B). Two
            // regimes, split by whether the boundary overlap ENGAGES for the next instance N+1 (the cap would have
            // bitten -> the residual-seam loop):
            //
            // (a) ALREADY-ALIGNED loop (boundaryOverlapEngagedNext == false): KEEP the OLD single-output behavior,
            //     BYTE-IDENTICAL to today. Region A renders this cycle's instance N (launched advN ago in the prior
            //     tail); region B (phaseInCycle >= cadence - advNext) flips the SINGLE output to the next instance
            //     N+1's early launch in this cycle's idle tail (cycleIndex += 1). advNext equals today's capped
            //     advNext, so the early launch starts inside the previous instance's parked idle tail exactly as it
            //     does today. NO secondary is emitted (HasSecondary stays false). This is invariant 2.
            //
            // (b) ENGAGED loop (boundaryOverlapEngagedNext == true): the cap used to truncate the launch, leaving a
            //     residual seam. The PRIMARY now STAYS on the continuing instance N (region-A formula for the WHOLE
            //     cycle, NO cycleIndex mutation) - the long-lived through-line the camera follows, far downstream
            //     near the destination during the borrow window - and the early-launching instance N+1 is emitted as
            //     the OPTIONAL SECONDARY (a separate concurrent ghost). This avoids Design A's camera yank: with the
            //     cap removed, flipping the single output to N+1 up to T_sid before the boundary would drag every
            //     primary reader onto the fresh launch. The secondary's phaseFromLaunch = phaseInCycle -
            //     (cadence - advNext) (0 at the early launch), cycle = N+1, with its OWN SOI-exit repay.
            //
            // CONTINUITY (b): at phaseInCycle -> cadence the secondary's phaseFromLaunch -> advNext; at
            // phaseInCycle = 0 of cycle N+1 the new primary has phaseFromLaunch = 0 + delta_{N+1} = advNext. Equal -
            // the secondary of cycle N hands off seamlessly to the primary of cycle N+1 (same instance, same loopUT).
            //
            // Not engaged / degenerate: both advances are 0 and both regimes collapse to the plain clock. ONE of the
            // two can be 0 on an engaged unit whose launches turn window by window (a pad-snapped unit's declined
            // window has an advance of exactly 0 next to a turned one's hours): the branch must run for the NEXT
            // instance's advance alone, or its early launch is skipped and the ship appears at the nominal start
            // already that far into its flight. With launchAdvance 0, region A is phaseFromLaunch == phaseInCycle.
            double effectiveLaunchAdvance = launchAdvance;
            double phaseFromLaunch = phaseInCycle;
            // True when regime (a)'s OLD single-output region-B early-launch flip fired (the PRIMARY became the next
            // instance N+1 on an already-aligned loop). False for region A and for regime (b) (primary stays on N).
            bool earlyNextFlip = false;
            if (launchAdvance > 0.0 || advNext > 0.0)
            {
                bool inBorrowWindow = advNext > 0.0 && phaseInCycle >= cycleDuration - advNext;
                if (inBorrowWindow && !boundaryOverlapEngagedNext)
                {
                    // (a) ALIGNED loop, region B: OLD single-output early-launch flip (byte-identical). The single
                    // output becomes the next instance N+1's early launch in this cycle's parked idle tail.
                    cycleIndex += 1;
                    phaseFromLaunch = phaseInCycle - (cycleDuration - advNext);
                    effectiveLaunchAdvance = advNext;
                    soiExitPhasePos = LaunchHoldPhasePos(soiExitAtUT, loiterCuts, spanStartUT);
                    earlyNextFlip = true;
                }
                else
                {
                    // Region A (the current cycle's instance N), OR (b) an engaged loop's borrow window where the
                    // PRIMARY stays on instance N (region-A formula for the whole cycle).
                    phaseFromLaunch = phaseInCycle + launchAdvance;
                    effectiveLaunchAdvance = launchAdvance;

                    // (b) ENGAGED loop SECONDARY: instance N+1's early launch as a separate concurrent ghost.
                    if (inBorrowWindow && boundaryOverlapEngagedNext)
                    {
                        secondaryLoopUT = ComputeBoundaryOverlapSecondaryLoopUT(
                            phaseInCycle, cycleDuration, advNext,
                            LaunchHoldPhasePos(soiExitAtUT, loiterCuts, spanStartUT),
                            loiterCuts, spanStartUT, compressedSpan, hold, arrivalHoldAtUT);
                        secondaryCycleIndex = cycleIndex + 1;
                        hasSecondary = true;
                    }
                }
            }

            // Per-loop LAUNCH ADVANCE diagnostic (design 6.4 + boundary-overlap plan 2.3); see LogSpanLoopLaunchAdvance.
            if (launchHoldEngaged)
                LogSpanLoopLaunchAdvance(
                    currentUT, phaseAnchorUT, spanStartUT, launchBodyRotationPeriod, cycleIndex, cycleDuration,
                    compressedSpan, slack, arrivalHoldSeconds, arrivalHoldAlignPeriod, earlyNextFlip,
                    rawLaunchAdvance, cappedLaunchAdvance, effectiveLaunchAdvance, boundaryOverlapEngagedA,
                    rawAdvNext, cappedAdvNext, advNext, boundaryOverlapEngagedNext,
                    hasSecondary, secondaryLoopUT, secondaryCycleIndex,
                    firstInstanceFloored: firstInstanceFloored && cycleIndex == 0,
                    arrivalTurnSource: arrivalTurnSource);

            double holdPhasePos = hold > 0.0 ? CompressSpanUT(arrivalHoldAtUT, loiterCuts) - spanStartUT : double.NaN;
            double effectiveSpan = compressedSpan + effectiveLaunchAdvance + hold;

            // Epsilon-tolerant boundary, matching ComputeLoopPhaseFromUT: at exactly a cycle boundary
            // (phaseInCycle ~ 0 with cycleIndex > 0) the clock shows the PRIOR cycle's final frame (spanEnd),
            // not the next cycle's first frame, so "currentUT == spanEnd" reports spanEnd in cycle 0 when
            // cadence == span and the wrap to spanStart happens one sliver later (seamless, no pause). The
            // launch alignment SKIPS this rollback: under borrow-repay the boundary is already continuous (the
            // prior window's region-B early launch of THIS instance hands off to region A at phaseFromLaunch ==
            // launchAdvance with no flicker), and a rollback to spanEnd would wrongly show the prior instance's
            // landed frame instead of this instance's just-launched ascent. Only the non-aligned clock rolls back.
            if (launchAdvance <= 0.0 && cycleIndex > 0 && phaseInCycle <= LoopTiming.BoundaryEpsilon)
            {
                cycleIndex -= 1;
                loopUT = spanEndUT;
                // NOT the parked idle tail: the legitimate end-of-cycle final frame at the back-to-back wrap
                // boundary (cadence == span). The ghost is still mid-loop, just showing the prior cycle's last
                // frame, so the tail flag stays false.
                isInInterCycleTail = false;
                // The phase is at the start of the cycle here, a whole cycle short of the next instance's borrow
                // window, so hasSecondary is already false; emit no secondary at a rollback.
                return new SpanLoopFrame(true, loopUT, cycleIndex, isInInterCycleTail, false, secondaryLoopUT, secondaryCycleIndex);
            }

            // Park at spanEnd once the working phase reaches the effective span. isInInterCycleTail is true
            // exactly in that parked tail (the phase ran past the span and we idle at spanEnd until the next
            // cycle / early launch). The two holds compose as two sequential insertions on one phase axis:
            // FIRST the SOI-exit repay (delta inserted at soiExitPhasePos, returning the post-SOI portion to
            // baseline), THEN the arrival hold (W_N inserted at holdPhasePos, which is measured in
            // recorded/compressed-span phase and is unchanged by the SOI-exit insertion that lies strictly
            // before it). Both reduce to the identity when their hold is 0 / their position is NaN, so a unit
            // with neither is byte-identical to the pre-hold clock.
            double clampedPhase = phaseFromLaunch >= effectiveSpan ? effectiveSpan : phaseFromLaunch;
            double afterSoi = ApplyArrivalHoldToPhase(clampedPhase, soiExitPhasePos, effectiveLaunchAdvance);
            double cutPhase = ApplyArrivalHoldToPhase(afterSoi, holdPhasePos, hold);
            loopUT = RecordedUTPastArrivalHold(cutPhase, holdPhasePos, hold, arrivalHoldAtUT, spanStartUT, loiterCuts);
            double coastLead = 0.0;
            TryFlyThroughArrivalHold(
                afterSoi, holdPhasePos, hold, arrivalHoldAtUT, arrivalTurnSource, cycleIndex, ref loopUT, ref coastLead);
            isInInterCycleTail = (phaseFromLaunch >= effectiveSpan);
            return new SpanLoopFrame(
                true, loopUT, cycleIndex, isInInterCycleTail, hasSecondary, secondaryLoopUT, secondaryCycleIndex, coastLead);
        }

        /// <summary>
        /// One instance's launch advances for <see cref="ComputeSpanLoopFrame"/>, each 0 unless the launch hold is
        /// engaged: the raw per-loop delta and the old capped advance (out), and, returned, the boundary-overlap
        /// advance the clock uses. <paramref name="window"/> is the instance's cycle index: the frame's
        /// <c>cycleIndex</c> for region A's instance N, <c>cycleIndex + 1</c> for the early-launching N+1.
        /// </summary>
        internal static double ResolveSpanLoopLaunchAdvances(
            bool launchHoldEngaged,
            double phaseAnchorUT,
            double spanStartUT,
            double spanEndUT,
            double cycleDuration,
            long window,
            double launchBodyRotationPeriod,
            IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldSeconds,
            double arrivalHoldAlignPeriod,
            double arrivalHoldAtUT,
            double arrivalJointSecondaryPeriod,
            double arrivalJointSecondaryTolerance,
            int arrivalJointMaxWholeHoldPeriods,
            out double rawAdvance,
            out double cappedAdvance,
            ArrivalTurnSource arrivalTurnSource = null)
        {
            rawAdvance = launchHoldEngaged
                ? ComputePerLoopLaunchAdvanceSeconds(
                    phaseAnchorUT, spanStartUT, window, cycleDuration, launchBodyRotationPeriod, arrivalTurnSource)
                : 0.0;
            cappedAdvance = launchHoldEngaged
                ? ComputeCappedLaunchAdvanceSeconds(
                    phaseAnchorUT, spanStartUT, spanEndUT, cycleDuration, window,
                    launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalHoldAlignPeriod,
                    arrivalHoldAtUT, arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                    arrivalJointMaxWholeHoldPeriods, arrivalTurnSource)
                : 0.0;
            return launchHoldEngaged
                ? ComputeBoundaryOverlapAdvanceSeconds(
                    phaseAnchorUT, spanStartUT, spanEndUT, cycleDuration, window,
                    launchBodyRotationPeriod, loiterCuts, arrivalHoldSeconds, arrivalHoldAlignPeriod,
                    arrivalHoldAtUT, arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                    arrivalJointMaxWholeHoldPeriods, arrivalTurnSource)
                : 0.0;
        }

        /// <summary>
        /// The holds of <see cref="ComputeSpanLoopFrame"/>: the loiter-compressed span and the arrival hold W_N
        /// for <paramref name="cycleIndex"/> (out), and, returned, the slack they leave in the cadence (never
        /// negative). The hold is clamped so the active span never passes the cadence.
        /// </summary>
        internal static double ResolveSpanLoopHoldsAndSlack(
            double span,
            double cycleDuration,
            long cycleIndex,
            double phaseAnchorUT,
            double spanStartUT,
            IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldSeconds,
            double arrivalHoldAtUT,
            double arrivalHoldAlignPeriod,
            double arrivalJointSecondaryPeriod,
            double arrivalJointSecondaryTolerance,
            int arrivalJointMaxWholeHoldPeriods,
            out double compressedSpan,
            out double hold,
            ArrivalTurnSource arrivalTurnSource = null,
            Parsek.Reaim.MoonLaunchTiming moonLaunch = null)
        {
            // Loiter compression (docs/dev/plans/reaim-loiter-compression.md section 5): when a re-aim unit
            // carries whole-period loiter cuts, the loop's ACTIVE duration is the COMPRESSED span
            // (span - totalCut); the phase wraps over that, and the clamped compressed phase is remapped to
            // a recorded loopUT that SKIPS the cut intervals. Members stay on recorded UTs (so faithful
            // Points members render unchanged, just earlier in live time); the cut interval is never
            // sampled. Cadence is cut-independent (a cut lives within one cycle), so cycleIndex / elapsed /
            // the boundary-rollback below are unchanged. Empty/null cuts => effectiveSpan == span and the
            // remap is the identity, so every non-re-aim caller is byte-identical.
            double totalCut = TotalCutLength(loiterCuts);
            compressedSpan = (totalCut > 0.0 && totalCut < span) ? span - totalCut : span;
            // Arrival HOLD (re-aim cross-parent landing alignment): the INVERSE of a loiter cut. A cut
            // REMOVES recorded-span time (compressedSpan); the hold INSERTS it at the heliocentric->capture
            // boundary, so the in-SOI replay defers and the destination rotation phase at the deorbit recurs
            // to recorded. holdPhasePos is that boundary in compressed-span phase. A zero/degenerate hold
            // leaves effectiveSpan == compressedSpan and the remap below the identity, so every existing
            // caller (passing the default 0 hold) stays byte-identical. The re-aim cadence is the synodic
            // period, far larger than span + hold, so the hold never pushes effectiveSpan past the cadence.
            hold = (arrivalHoldSeconds > 0.0 && !double.IsInfinity(arrivalHoldSeconds)) ? arrivalHoldSeconds : 0.0;
            // Per-loop arrival hold (docs/dev/plans/reaim-destination-arrival-alignment.md sections 13b/13c):
            // the constant base hold (W_0) aligns the destination rotation phase at the deorbit for ONE loop,
            // but the synodic cadence is not a whole number of destination rotations, so the deorbit drifts a
            // fraction of a turn each loop. Override the constant hold with the per-loop W_N for the current
            // cycleIndex (cadence == cycleDuration, the live per-loop advance). Strictly gated on hold > 0
            // (W_0 > 0): when the base hold is 0 (alignment Off / Drop) the helper returns 0 unchanged, so Off
            // stays byte-identical (the 13b regression fence); a degenerate rotation period also returns the
            // base hold unchanged, keeping the constant-hold behavior. cycleIndex / phaseInCycle are computed
            // above (BEFORE the base hold read), so the per-loop recurrence is open-loop in N (no feedback).
            if (hold > 0.0)
                hold = ResolveSpanLoopFrameArrivalHold(
                    hold, cycleIndex, cycleDuration, arrivalHoldAlignPeriod,
                    phaseAnchorUT, spanStartUT, loiterCuts, arrivalHoldAtUT,
                    arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                    arrivalJointMaxWholeHoldPeriods, arrivalTurnSource, moonLaunch);
            // Defense-in-depth: never let the holds push the active span past the cadence (a mid-span cycle
            // wrap would silently truncate the in-SOI replay). No current caller can trip this for the common
            // re-aim case (the SOI-exit repay nets to zero with the earlier launch, so the SOI-exit-and-onward
            // timeline stays on baseline and effectiveSpan = compressedSpan + delta + hold <= cadence whenever
            // delta <= slack). The LAUNCH ADVANCE cap (the design's delta_N > slack edge handling, §2.6) is now
            // applied UPSTREAM by ComputeCappedLaunchAdvanceSeconds (launchAdvance + advNext below are already
            // capped to the LAUNCHING cycle's slack), so launchAdvance arrives here pre-bounded; the local slack
            // below is slack_N (= cadence - compressedSpan - W_N), kept only for the diagnostic line + the hold
            // clamp. Capping bounds the borrow to the previous instance's idle gap so the early launch never
            // overlaps the previous instance's live replay, and it can never reopen the seam the way the old
            // forward H_N truncation did (the advance is bounded BY slack). When capped, a residual rotation
            // offset remains only on those loops; the common case (delta <= slack) is unaffected. A WARN fires
            // once per mission so a playtest sees which loops carry a residual.
            double slack = cycleDuration - compressedSpan - hold;
            if (slack < 0.0)
                slack = 0.0;
            // (The per-instance "still capped" diagnostic flag is computed in the diagnostics block below against
            // the RENDERED instance's raw delta vs its actually-used advance - see renderedCapped there.)
            if (hold > 0.0 && compressedSpan + hold > cycleDuration)
                hold = Math.Max(0.0, cycleDuration - compressedSpan);
            return slack;
        }

        /// <summary>
        /// Per-loop LAUNCH ADVANCE diagnostic (design 6.4 + boundary-overlap plan 2.3): a rate-limited Verbose
        /// Reaim line, gated on launchHoldEngaged && a finite/positive T_sid (a degenerate T_sid yields
        /// launchAdvance == 0). Keyed on mission identity (phaseAnchorUT + spanStartUT, NOT cycleIndex) so the key
        /// set stays bounded by mission count. The diagnostic describes the PRIMARY (instance N, region-A
        /// semantics for the whole cycle). Under the boundary overlap, the primary's launchAdvance is the FULL raw
        /// delta on engaged loops, so residualDeg ~ 0 (the seam closes). A `secondaryActive` field reports the
        /// boundary-overlap secondary when present. The capped value (cappedLaunchAdvance) is still computed so
        /// residualDeg = (rawDeltaN - cappedAdvance) reports how far the OLD cap would have fallen short - useful
        /// to confirm the boundary overlap closed a previously-capped loop. The launch-advance-capped WARN now
        /// fires only on the (re-aim-impossible) genuinely-uncloseable case (launchAdvanceCapped, where even the
        /// boundary overlap could not use the full raw delta).
        /// </summary>
        internal static void LogSpanLoopLaunchAdvance(
            double currentUT,
            double phaseAnchorUT,
            double spanStartUT,
            double launchBodyRotationPeriod,
            long cycleIndex,
            double cycleDuration,
            double compressedSpan,
            double slack,
            double arrivalHoldSeconds,
            double arrivalHoldAlignPeriod,
            bool earlyNextFlip,
            double rawLaunchAdvance,
            double cappedLaunchAdvance,
            double effectiveLaunchAdvance,
            bool boundaryOverlapEngagedA,
            double rawAdvNext,
            double cappedAdvNext,
            double advNext,
            bool boundaryOverlapEngagedNext,
            bool hasSecondary,
            double secondaryLoopUT,
            long secondaryCycleIndex,
            bool firstInstanceFloored = false,
            ArrivalTurnSource arrivalTurnSource = null)
        {
            double tSid = Math.Abs(launchBodyRotationPeriod);
            if (!double.IsNaN(tSid) && !double.IsInfinity(tSid) && tSid > 0.0)
            {
                var lic = CultureInfo.InvariantCulture;
                // The mission's identity in the rate keys, as integers: this runs several times per member
                // per frame, and a formatted double is a string even for a line the rate limit drops.
                long anchorKey = BitConverter.DoubleToInt64Bits(phaseAnchorUT);
                long spanKey = BitConverter.DoubleToInt64Bits(spanStartUT);
                // The RENDERED instance: regime (a)'s region-B flip renders instance N+1 (cycleIndex was
                // incremented; raw delta rawAdvNext); region A / regime (b) renders instance N (raw delta
                // rawLaunchAdvance). The launching-cycle slack for the rendered instance is slack_{(rendered)-1}:
                // for the flipped N+1 that is slack_N (= the local `slack`); for instance N that is slack_{N-1}.
                double rawDeltaN = earlyNextFlip ? rawAdvNext : rawLaunchAdvance;
                double renderedSlack;
                if (earlyNextFlip)
                {
                    renderedSlack = slack; // slack_N, the launching cycle of the flipped instance N+1
                }
                else
                {
                    // Diagnostic slack only; the single-period value is a lower bound on the joint
                    // hold, so a joint unit's reported slack may read slightly high here. The
                    // authoritative clamp above already used the real (joint) hold. It reads the same
                    // resolved single-period hold the clock does, the window's arrival turn included.
                    double wPrev = (arrivalHoldSeconds > 0.0 && !double.IsInfinity(arrivalHoldSeconds))
                        ? ResolvePerLoopArrivalHold(
                            arrivalHoldSeconds, cycleIndex - 1, cycleDuration, arrivalHoldAlignPeriod,
                            phaseAnchorUT, spanStartUT, null, double.NaN,
                            double.NaN, double.NaN, 0, arrivalTurnSource, out _)
                        : 0.0;
                    if (wPrev > 0.0 && compressedSpan + wPrev > cycleDuration)
                        wPrev = Math.Max(0.0, cycleDuration - compressedSpan);
                    renderedSlack = cycleDuration - compressedSpan - wPrev;
                    if (renderedSlack < 0.0)
                        renderedSlack = 0.0;
                }
                // residualDeg = the leftover launch-body rotation NOT aligned, as a fraction of one sidereal
                // rotation in degrees [0,360): (rawDeltaN - effectiveLaunchAdvance). 0 when the boundary overlap
                // engaged (advance == full raw delta) OR the loop was already aligned (raw delta <= cap, the flip
                // uses advNext == rawAdvNext). Non-zero only on the genuinely-uncloseable case.
                double residualSeconds = rawDeltaN - effectiveLaunchAdvance;
                double residualDeg = (residualSeconds % tSid) / tSid * 360.0;
                if (residualDeg < 0.0)
                    residualDeg += 360.0;
                // renderedCapped: did the rendered instance's raw delta exceed the advance it actually used?
                // For the flipped N+1 (regime a) the flip uses advNext == rawAdvNext (aligned loop, no cap), so
                // this is false; for instance N it is false when the boundary overlap engaged (full raw delta)
                // or the loop was aligned. True only on the genuinely-uncloseable case.
                bool renderedCapped = rawDeltaN > effectiveLaunchAdvance + 1e-9;
                bool boundaryOverlapEngagedRendered = earlyNextFlip ? boundaryOverlapEngagedNext : boundaryOverlapEngagedA;
                double renderedCappedAdv = earlyNextFlip ? cappedAdvNext : cappedLaunchAdvance;
                // secondaryActive reports the live N+1 secondary this frame (regime b only).
                ParsekLog.VerboseRateLimited(
                    "Reaim",
                    $"perloop-launch-advance.{anchorKey}.{spanKey}",
                    $"per-loop launch advance: cycleIndex={cycleIndex.ToString(lic)} " +
                    $"Tsid={tSid.ToString("R", lic)}s cadence={cycleDuration.ToString("R", lic)}s " +
                    $"deltaN={effectiveLaunchAdvance.ToString("R", lic)}s slack={renderedSlack.ToString("R", lic)}s " +
                    $"cappedAdv={renderedCappedAdv.ToString("R", lic)}s boundaryOverlap={boundaryOverlapEngagedRendered} " +
                    $"region={(earlyNextFlip ? "B-earlyNext" : "A-current")} " +
                    $"secondaryActive={hasSecondary} secondaryLoopUT={(hasSecondary ? secondaryLoopUT.ToString("R", lic) : "(none)")} " +
                    $"capped={renderedCapped} " +
                    $"rawDeltaN={rawDeltaN.ToString("R", lic)}s residualDeg={residualDeg.ToString("R", lic)}");
                if (renderedCapped && firstInstanceFloored && !earlyNextFlip)
                    ParsekLog.InfoRateLimited(
                        "Reaim",
                        $"first-launch-floored.{phaseAnchorUT.ToString("R", lic)}.{spanStartUT.ToString("R", lic)}",
                        $"first loop launch advance floored at the recorded span end (the real first run ends after " +
                        $"anchor - rawDelta); cycleIndex={cycleIndex.ToString(lic)} " +
                        $"deltaN={effectiveLaunchAdvance.ToString("R", lic)}s " +
                        $"rawDeltaN={rawDeltaN.ToString("R", lic)}s residualDeg={residualDeg.ToString("R", lic)}");
                else if (renderedCapped)
                    ParsekLog.WarnRateLimited(
                        "Reaim",
                        $"launch-advance-capped.{phaseAnchorUT.ToString("R", lic)}.{spanStartUT.ToString("R", lic)}",
                        $"per-loop launch advance still CAPPED (boundary overlap could not use the full raw " +
                        $"delta - genuinely uncloseable seam); cycleIndex={cycleIndex.ToString(lic)} " +
                        $"cadence={cycleDuration.ToString("R", lic)}s " +
                        $"rawDeltaN={rawDeltaN.ToString("R", lic)}s residualDeg={residualDeg.ToString("R", lic)}");
                // One-shot per-mission `boundary-overlap engaged` line (plan 2.3): fires the first time the
                // boundary overlap engages for this mission (the primary uses the full raw delta because the
                // old cap would have bitten). Rate-limited per mission identity (its own key).
                if (boundaryOverlapEngagedA || boundaryOverlapEngagedNext)
                    ParsekLog.VerboseRateLimited(
                        "Reaim",
                        $"boundary-overlap-engaged.{anchorKey}.{spanKey}",
                        $"boundary-overlap engaged: looped re-aim launch realigns via a secondary in-SOI ghost " +
                        $"on the zero-slack loops (the seam now closes on every loop). cycleIndex={cycleIndex.ToString(lic)} " +
                        $"cadence={cycleDuration.ToString("R", lic)}s Tsid={tSid.ToString("R", lic)}s");
                // ACTUAL-LAUNCH-INSTANT marker for the live secondary: name the real launch UT of the
                // early-launching instance N+1 (L_{N+1} - advNext) so a playtest can compare the Missions
                // warp-to target against where the secondary ghost actually lifts off. Rate-limited per
                // mission identity (its own key, distinct from the per-loop-advance line's key).
                if (hasSecondary)
                {
                    double nominalLNext = phaseAnchorUT + secondaryCycleIndex * cycleDuration;
                    double actualLaunchUT = nominalLNext - advNext;
                    ParsekLog.VerboseRateLimited(
                        "Reaim",
                        $"launch-instant.{anchorKey}.{spanKey}",
                        $"launch instant: secondary instance N={secondaryCycleIndex.ToString(lic)} launches at " +
                        $"UT={actualLaunchUT.ToString("R", lic)} (nominal L_N={nominalLNext.ToString("R", lic)} " +
                        $"advance={advNext.ToString("R", lic)}s)");

                    // SEAM-RENDER OBSERVABILITY 1 (docs/dev/design-reaim-launch-hold-seam.md): the AUTHORITATIVE
                    // "the launch should be visible NOW" timestamp - the live UT at which the secondary first
                    // resolves its loopUT at/just past spanStart (its computed launch instant). The next playtest
                    // compares this against when the secondary's icon/conic and polyline ascent actually appear:
                    // a few-minutes lag between this currentUT and the map-presence first-create (observability 2)
                    // measures the pre-Segment gap exactly. secondaryLoopUT near spanStart == on the pad.
                    // Rate-limited per mission identity (its own key); logging-only, no control-flow effect.
                    ParsekLog.VerboseRateLimited(
                        "Reaim",
                        $"boundary-overlap-secondary-clock-launch.{anchorKey}.{spanKey}",
                        $"boundary-overlap secondary clock-launch: secondaryCycle={secondaryCycleIndex.ToString(lic)} " +
                        $"currentUT={currentUT.ToString("R", lic)} secondaryLoopUT={secondaryLoopUT.ToString("R", lic)} " +
                        $"spanStart={spanStartUT.ToString("R", lic)}");
                }
            }
        }

        /// <summary>
        /// The schedule branch of <see cref="ComputeSpanLoopFrame"/> (zero-drift per-window reschedule): the
        /// active relaunch is the largest scheduled launch at or before <paramref name="currentUT"/>, the phase
        /// runs from it over the span (or the knob's per-launch effective span) and parks at the span end in the
        /// gap. Never a secondary. Unresolved before the first scheduled launch. Pure apart from the rate-limited
        /// INV-3 contract-violation line.
        /// </summary>
        internal static SpanLoopFrame ComputeScheduledSpanLoopFrame(
            double currentUT,
            double phaseAnchorUT,
            double spanStartUT,
            double span,
            MissionRelaunchSchedule schedule,
            IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldSeconds)
        {
            double loopUT = spanStartUT;
            long cycleIndex = 0;
            bool isInInterCycleTail = false;
            double secondaryLoopUT = spanStartUT;
            long secondaryCycleIndex = 0;

            // INV-3 self-defending guard (docs/dev/plans/zero-drift-reschedule-hardening.md Phase B):
            // a scheduled unit is mutually exclusive with loiter cuts / arrival hold BY CONSTRUCTION
            // (the builder attaches a schedule ONLY in the same-parent phase-locked block; the re-aim
            // branch that produces cuts/hold sets relaunchSchedule=null). This branch returns early
            // before the cut/hold remap, so the predicate below is ALWAYS false on the shipped path
            // (zero behavior change, byte-identical). It is here ONLY to convert a latent silent-drop
            // (a future same-parent loiter compression or a re-aim unit that ever co-attached a
            // schedule) into a LOUD contract violation. This is a per-frame hot path with a documented
            // purity contract (see the summary above), so the warning is RATE-LIMITED + keyed on
            // mission identity (phaseAnchorUT + spanStartUT), mirroring the per-loop-hold key below -
            // a raw per-frame Warn / a throw would spam the log across multiple scenes. Degrading, not
            // crashing: a future misuse stays visible without breaking playback.
            if (loiterCuts != null || arrivalHoldSeconds > 0.0)
            {
                var gic = CultureInfo.InvariantCulture;
                ParsekLog.VerboseRateLimited(
                    "MissionPeriodicity",
                    // Mission identity key: distinct missions get distinct keys (no collision); one
                    // mission keeps ONE key across all frames, so the key set is bounded by mission
                    // count, not frame count.
                    $"sched-mutex-violation.{phaseAnchorUT.ToString("R", gic)}.{spanStartUT.ToString("R", gic)}",
                    "INV-3 contract violation: a scheduled unit carries " +
                    $"loiterCuts={(loiterCuts != null ? loiterCuts.Count.ToString(gic) : "0")} " +
                    $"arrivalHoldSeconds={arrivalHoldSeconds.ToString("R", gic)} - the schedule branch " +
                    "bypasses the cut/hold remap (schedule and cuts/hold are mutually exclusive by " +
                    "construction). The cut/hold is silently DROPPED; check the builder routing.");
            }

            if (!schedule.TryResolveActiveLaunch(currentUT, out double launchUT, out long sIdx))
                return new SpanLoopFrame(false, loopUT, cycleIndex, isInInterCycleTail, false, secondaryLoopUT, secondaryCycleIndex); // parked before the first scheduled launch
            double scheduledPhase = currentUT - launchUT;
            if (scheduledPhase < 0.0)
                scheduledPhase = 0.0;
            cycleIndex = sIdx;

            // M4b phasing-loiter knob (docs/dev/plans/mission-loiter-knob.md section 4.1): a
            // knob-engaged schedule carries PER-LAUNCH timing - this launch's loiter cuts and
            // (for an extended loiter) the last-rev wrap. The phase runs over the per-launch
            // EFFECTIVE span (span - cuts + extension), maps through the extension wrap, and
            // decompresses through the cuts to the recorded loopUT. Knob-less schedules (no
            // entry) keep the plain path below byte-identical. This is the sanctioned
            // schedule+cuts composition; the INV-3 guard above still flags the UNSANCTIONED
            // pairing (a schedule with the static LoopUnit.LoiterCuts list / arrival hold).
            if (schedule.TryGetLaunchTiming(sIdx, out LaunchTimingEntry timing))
            {
                return ComputeLaunchTimingFrame(timing, scheduledPhase, spanStartUT, span, sIdx);
            }

            isInInterCycleTail = (scheduledPhase >= span);
            loopUT = spanStartUT + (scheduledPhase >= span ? span : scheduledPhase);
            return new SpanLoopFrame(true, loopUT, cycleIndex, isInInterCycleTail, false, secondaryLoopUT, secondaryCycleIndex);
        }

        /// <summary>
        /// One launch's own loop timeline for the station approach (todo
        /// LOOPED-DOCK-LIVE-STATION). A knob-engaged launch (<see cref="ComputeScheduledSpanLoopFrame"/>)
        /// replays the span with a loiter cut or with its last parking rev played d more times,
        /// so a recorded UT inside that rev comes round d + 1 times and the loop clock reaches the
        /// meeting d parking revs after the plain offset from the launch. The approach is one
        /// stretch per cycle, on the pass that runs on to the meeting: its instants are read on
        /// this timeline (span start + seconds since the launch), where every recorded instant at
        /// or after the wrapped rev's start is its LAST pass, and the drawn instant is mapped back
        /// through the clock's own wrap. <see cref="Recorded"/> (inactive) is the identity.
        /// </summary>
        internal readonly struct LoopApproachTimeline
        {
            internal static readonly LoopApproachTimeline Recorded = default(LoopApproachTimeline);

            internal LoopApproachTimeline(
                double spanStartUT, double nowUT, IReadOnlyList<LoopCut> cuts,
                IReadOnlyList<LoopInsert> inserts)
            {
                Active = true;
                SpanStartUT = spanStartUT;
                NowUT = nowUT;
                Cuts = cuts;
                Inserts = inserts;
            }

            internal bool Active { get; }
            internal double SpanStartUT { get; }
            /// <summary>This frame's instant on the timeline: span start + the launch's clamped phase.</summary>
            internal double NowUT { get; }
            internal IReadOnlyList<LoopCut> Cuts { get; }
            /// <summary>The waits the launch adds (<see cref="LaunchTimingEntry.Inserts"/>).</summary>
            internal IReadOnlyList<LoopInsert> Inserts { get; }
            /// <summary>True when a wait that holds the clock (<see cref="LoopInsert.Holds"/>) lies
            /// between two recorded instants. Pure.</summary>
            internal bool HoldsBetween(double fromUT, double toUT)
            {
                for (int i = 0; Active && Inserts != null && i < Inserts.Count; i++)
                    if (Inserts[i].Holds && Inserts[i].Applies
                        && Inserts[i].AtUT >= fromUT && Inserts[i].AtUT <= toUT)
                        return true;
                return false;
            }

            /// <summary>A recorded instant on the timeline: its last pass. NaN stays NaN. Pure.</summary>
            internal double ToTimelineUT(double recordedUT)
            {
                if (!Active || double.IsNaN(recordedUT))
                    return recordedUT;
                double phase = CompressSpanUT(recordedUT, Cuts) - SpanStartUT;
                return SpanStartUT + AddInsertsToPhase(phase, SpanStartUT, Inserts, Cuts);
            }

            /// <summary>A timeline instant back to the recorded UT the clock plays there (the
            /// clock's own waits and cut decompression). Pure.</summary>
            internal double ToRecordedUT(double timelineUT)
            {
                if (!Active || double.IsNaN(timelineUT))
                    return timelineUT;
                return DecompressSpanUT(
                    SpanStartUT + RemoveInsertsFromPhase(
                        timelineUT - SpanStartUT, SpanStartUT, Inserts, Cuts, out _), Cuts);
            }

            /// <summary>The coast lead at a timeline instant
            /// (<see cref="SpanLoopFrame.CoastLeadSeconds"/>). Pure.</summary>
            internal double CoastLeadAt(double timelineUT)
            {
                if (!Active)
                    return 0.0;
                RemoveInsertsFromPhase(timelineUT - SpanStartUT, SpanStartUT, Inserts, Cuts, out double lead);
                return lead;
            }
        }

        /// <summary>
        /// The station approach frame at loop time <paramref name="loopUT"/> on the launch's own
        /// <paramref name="timeline"/>: the stretches, the ramp and the leftover's rate limit are
        /// read on the timeline (a loiter extension's repeated rev runs the lead once, never once
        /// per pass), the drawn instant is mapped back to the recorded UT the clock plays there,
        /// and <see cref="LoopStationApproachFrame.WrapSeconds"/> carries the whole revs a skewed
        /// instant crossed. A direct hop's timeline holds between the departure and the meeting, so
        /// the ramp keeps its recorded length and ends at the meeting instead of stretching over
        /// every extra lap, and the drawn instant can fall inside the hold, where
        /// <see cref="LoopStationApproachFrame.CoastLeadSeconds"/> says how far round it is. An
        /// inactive timeline is <see cref="LoopStationAnchor.ComputeFrame"/> (the recorded axis).
        /// Pure.
        /// </summary>
        internal static LoopStationApproachFrame ComputeStationApproachFrame(
            LoopStationApproachPlan plan, double loopUT, double leftoverSeconds,
            in LoopApproachTimeline timeline, bool onTurnedWay = false)
        {
            if (!timeline.Active || plan == null)
                return LoopStationAnchor.ComputeFrame(plan, loopUT, leftoverSeconds, onTurnedWay);
            double rampFromUT = onTurnedWay ? LoopStationAnchor.TurnedWayRampStartUT(plan, leftoverSeconds) : plan.RampStartUT;
            double rampStartUT = timeline.ToTimelineUT(rampFromUT);
            double meetingUT = timeline.ToTimelineUT(plan.MeetingUT);
            if (timeline.HoldsBetween(rampFromUT, plan.MeetingUT))
                rampStartUT = Math.Max(rampStartUT, meetingUT - (plan.MeetingUT - rampFromUT));
            LoopStationApproachFrame frame = LoopStationAnchor.ComputeFrameOnAxis(
                plan, timeline.NowUT, leftoverSeconds,
                rampStartUT, meetingUT,
                timeline.ToTimelineUT(plan.HandOverEndUT), timeline.ToTimelineUT(plan.DockUT), onTurnedWay);
            if (frame.Stretch == StationApproachStretch.None)
            {
                frame.PositionUT = loopUT;
                frame.CoastLeadSeconds = timeline.CoastLeadAt(timeline.NowUT);
                return frame;
            }
            frame.CoastLeadSeconds = timeline.CoastLeadAt(frame.PositionUT);
            double besideUT = timeline.ToRecordedUT(frame.BesideUT);
            frame.PositionUT = timeline.ToRecordedUT(frame.PositionUT);
            frame.AheadBesideSeconds = besideUT - frame.PositionUT;
            frame.WrapSeconds = frame.PositionUT - loopUT - frame.SkewSeconds;
            return frame;
        }

        /// <summary>
        /// The station approach's timeline of the launch active at <paramref name="currentUT"/>
        /// (<see cref="LoopApproachTimeline"/>): the knob's per-launch cuts and extension, mapped
        /// the way <see cref="ComputeScheduledSpanLoopFrame"/> maps them, with the launch's clamped
        /// phase as its present instant. <see cref="LoopApproachTimeline.Recorded"/> (the identity)
        /// for a launch with no knob timing, and also when the timeline does not play
        /// <paramref name="loopUT"/> now (a caller that drew this member at another loop time), so
        /// the approach never reads a clock the member is not on. The same holds for the coast lead
        /// it is drawn with (<paramref name="coastLeadSeconds"/>): inside a hold every instant has
        /// one loop time, so the lead is what tells them apart. Pure.
        /// </summary>
        internal static LoopApproachTimeline ResolveLaunchApproachTimeline(
            LaunchTimings launches, double currentUT,
            double spanStartUT, double spanEndUT, double loopUT, double coastLeadSeconds = 0.0)
        {
            if (!launches.TryGetActiveTiming(currentUT, out long launch, out LaunchTimingEntry timing))
                return LoopApproachTimeline.Recorded;
            double launchUT = launches.LaunchUT(launch);
            double span = spanEndUT - spanStartUT;
            if (!(span > 0.0) || double.IsNaN(currentUT) || double.IsNaN(launchUT))
                return LoopApproachTimeline.Recorded;
            double effSpan = EffectiveLaunchSpanSeconds(timing, span);
            double phase = currentUT - launchUT;
            if (phase < 0.0)
                phase = 0.0;
            if (phase > effSpan)
                phase = effSpan;
            var timeline = new LoopApproachTimeline(
                spanStartUT, spanStartUT + phase, timing.Cuts, timing.Inserts);
            double played = timeline.ToRecordedUT(timeline.NowUT);
            if (double.IsNaN(played) || Math.Abs(played - loopUT) > LaunchApproachTimelineAgreeSeconds
                || Math.Abs(timeline.CoastLeadAt(timeline.NowUT) - coastLeadSeconds) > LaunchApproachTimelineAgreeSeconds)
                return LoopApproachTimeline.Recorded;
            return timeline;
        }

        // How far the timeline's own reading of the present may sit from the loopUT the member is
        // drawn at before the approach falls back to the recorded axis (float dust only).
        private const double LaunchApproachTimelineAgreeSeconds = 1e-3;

        /// <summary>
        /// The per-loop arrival hold of <see cref="ComputeSpanLoopFrame"/> for a positive base hold
        /// (<paramref name="hold"/> = W_0): resolves W_N for <paramref name="cycleIndex"/> through
        /// <see cref="ResolvePerLoopArrivalHold"/> (the joint dispatch included), warns (rate-limited) when a
        /// joint hold leaves a rotation residual past tolerance, and writes the rate-limited per-loop hold line
        /// when the align period is valid. Returns W_N.
        /// </summary>
        internal static double ResolveSpanLoopFrameArrivalHold(
            double hold,
            long cycleIndex,
            double cycleDuration,
            double arrivalHoldAlignPeriod,
            double phaseAnchorUT,
            double spanStartUT,
            IReadOnlyList<LoopCut> loiterCuts,
            double arrivalHoldAtUT,
            double arrivalJointSecondaryPeriod,
            double arrivalJointSecondaryTolerance,
            int arrivalJointMaxWholeHoldPeriods,
            ArrivalTurnSource arrivalTurnSource = null,
            Parsek.Reaim.MoonLaunchTiming moonLaunch = null)
        {
            double w0 = hold;
            // JOINT dispatch (D8 landing+station, post-M4c SolveArrivalWindow wiring): a unit
            // carrying a valid joint secondary period re-solves the whole-station-period
            // extension per loop so BOTH the station (exact, the align period) and the rotation
            // (within its mode tolerance) recur - the absolute entryOffset0 base (derived in
            // the shared resolver) makes the check absolute in N, never accumulating. Every
            // other unit (NaN secondary / 0 budget) takes the shipped single-period path
            // byte-identically.
            hold = ResolvePerLoopArrivalHold(
                w0, cycleIndex, cycleDuration, arrivalHoldAlignPeriod,
                phaseAnchorUT, spanStartUT, loiterCuts, arrivalHoldAtUT,
                arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                arrivalJointMaxWholeHoldPeriods, arrivalTurnSource, out bool jointValid, moonLaunch);
            if (jointValid)
            {
                // Never silent: the defensive bounded-best fallback (build gate guarantees a hit,
                // so this should not fire) leaves a rotation residual past tolerance - warn once
                // per mission so a playtest sees which loops carry it.
                double entryOffset0 = phaseAnchorUT
                    + (CompressSpanUT(arrivalHoldAtUT, loiterCuts) - spanStartUT) - arrivalHoldAtUT;
                if (moonLaunch != null)
                    entryOffset0 += moonLaunch.FirstWaitSeconds + moonLaunch.DepartureOffsetSeconds(cycleIndex);
                double jointErr = MissionPeriodicity.CircularPhaseError(
                    entryOffset0 + cycleIndex * cycleDuration + hold, arrivalJointSecondaryPeriod);
                if (jointErr > arrivalJointSecondaryTolerance)
                {
                    var jic = CultureInfo.InvariantCulture;
                    ParsekLog.WarnRateLimited(
                        "Reaim",
                        $"joint-hold-residual.{phaseAnchorUT.ToString("R", jic)}.{spanStartUT.ToString("R", jic)}",
                        $"per-loop JOINT arrival hold exceeded its budget (bounded-best fallback): " +
                        $"cycleIndex={cycleIndex.ToString(jic)} WN={hold.ToString("R", jic)}s " +
                        $"rotResidual={jointErr.ToString("R", jic)}s " +
                        $"tol={arrivalJointSecondaryTolerance.ToString("R", jic)}s " +
                        $"budget={arrivalJointMaxWholeHoldPeriods.ToString(jic)} whole periods - " +
                        "station stays exact, rotation best-effort this loop");
                }
            }
            // The arrival hold is UNCHANGED by the launch alignment (borrow-at-launch / repay-at-SOI-exit):
            // the SOI-exit repay nets to zero with the earlier launch, so the SOI entry occurs at the SAME
            // live UT as baseline and W_N aligns the destination rotation phase correctly with no
            // compensation. (The PR #1174 forward-shift required a (W_N - H_launch) subtraction; the
            // borrow-repay model removes it.)
            bool tAlignValid = !double.IsNaN(arrivalHoldAlignPeriod) && !double.IsInfinity(arrivalHoldAlignPeriod)
                && arrivalHoldAlignPeriod > 0.0;
            // Per-frame hot path: rate-limited per mission (keyed on phaseAnchorUT + spanStartUT, NOT
            // cycleIndex, so the key set stays bounded by mission count rather than growing one entry per
            // replayed loop). The message carries cycleIndex and W_N, so a playtest sees W_N step as the
            // loop advances across the periodic lines, without per-frame spam.
            if (tAlignValid)
            {
                var hic = CultureInfo.InvariantCulture;
                ParsekLog.VerboseRateLimited(
                    "Reaim",
                    // Key is the mission identity (phaseAnchorUT + spanStartUT): distinct re-aim missions
                    // get distinct keys (no collision), and a single mission keeps ONE key across all its
                    // loops, so the rate-limiter key set is bounded by mission count, not loop count.
                    $"perloop-hold.{phaseAnchorUT.ToString("R", hic)}.{spanStartUT.ToString("R", hic)}",
                    $"per-loop arrival hold: cycleIndex={cycleIndex.ToString(hic)} " +
                    $"W0={w0.ToString("R", hic)}s cadence={cycleDuration.ToString("R", hic)}s " +
                    $"Talign={arrivalHoldAlignPeriod.ToString("R", hic)}s " +
                    $"joint={jointValid} WN={hold.ToString("R", hic)}s");
            }
            return hold;
        }

        /// <summary>
        /// The boundary-overlap SECONDARY's loop UT in <see cref="ComputeSpanLoopFrame"/>: instance N+1's early
        /// in-SOI launch inside the borrow window of an engaged loop, run through the same clamp / SOI-exit repay /
        /// arrival hold / cut decompression as the primary but with its own advance <paramref name="advNext"/>.
        /// Pure.
        /// </summary>
        internal static double ComputeBoundaryOverlapSecondaryLoopUT(
            double phaseInCycle,
            double cycleDuration,
            double advNext,
            double secSoiExitPhasePos,
            IReadOnlyList<LoopCut> loiterCuts,
            double spanStartUT,
            double compressedSpan,
            double hold,
            double arrivalHoldAtUT)
        {
            double secPhaseFromLaunch = phaseInCycle - (cycleDuration - advNext);
            double secEffectiveSpan = compressedSpan + advNext + hold;
            double secClampedPhase = secPhaseFromLaunch >= secEffectiveSpan ? secEffectiveSpan : secPhaseFromLaunch;
            double secAfterSoi = ApplyArrivalHoldToPhase(secClampedPhase, secSoiExitPhasePos, advNext);
            double secHoldPhasePos = hold > 0.0 ? CompressSpanUT(arrivalHoldAtUT, loiterCuts) - spanStartUT : double.NaN;
            double secCutPhase = ApplyArrivalHoldToPhase(secAfterSoi, secHoldPhasePos, hold);
            return RecordedUTPastArrivalHold(
                secCutPhase, secHoldPhasePos, hold, arrivalHoldAtUT, spanStartUT, loiterCuts);
        }

        /// <summary>
        /// Span-progress loopUT of the NEWEST instance of a SELF-OVERLAPPING mission. Under
        /// self-overlap the mission relaunches every <paramref name="overlapCadenceSeconds"/> (the
        /// cap-clamped true period, shorter than the span), so the newest instance is the one launched
        /// at <c>anchor + missionCycle * cadence</c> where
        /// <c>missionCycle = floor((currentUT - anchor) / cadence)</c>. Its progress through the
        /// span is the phase since that launch, clamped to [0, <paramref name="span"/>], and the
        /// returned <paramref name="loopUT"/> is <c>spanStartUT + phase</c>. Feeding this into
        /// <see cref="IsLoopUTInMemberWindow"/> picks the newest-instance live member for the watch
        /// camera, so the cross-member handoff follows the newest instance and never an older one.
        /// The overlap-instance cap bounds only how many OLDER instances stay alive (the engine
        /// applies it when enumerating active instances); it never clamps the newest cycle, so no
        /// cap is applied here. Returns <paramref name="loopUT"/> = spanStartUT, cycle 0 before the
        /// anchor or for a degenerate span. Pure: no logging.
        /// </summary>
        internal static void ComputeNewestMissionInstanceSpanLoopUT(
            double phaseAnchorUT, double spanStartUT, double span,
            double overlapCadenceSeconds, double currentUT,
            out double loopUT, out long missionCycle)
        {
            loopUT = spanStartUT;
            missionCycle = 0;

            if (span <= 0 || currentUT < phaseAnchorUT)
                return;

            double cadence = Math.Max(overlapCadenceSeconds, LoopTiming.MinCycleDuration);
            double elapsed = currentUT - phaseAnchorUT;
            missionCycle = (long)Math.Floor(elapsed / cadence);
            if (missionCycle < 0)
                missionCycle = 0;

            double phase = elapsed - (missionCycle * cadence);
            if (phase < 0) phase = 0;
            if (phase > span) phase = span;
            loopUT = spanStartUT + phase;
        }

        /// <summary>
        /// The span-progress loopUT for a SPECIFIC mission overlap instance (cycle), used to drive
        /// the watch camera's stage-handoff off the instance the player is FOLLOWING instead of the
        /// newest one (so watching an overlapping mission tracks one launch all the way through,
        /// not jumping to each new launch). Returns false when that instance has not launched yet
        /// (<paramref name="currentUT"/> before its start) or has already ENDED (phase past the
        /// span) - the caller then falls back to the newest instance (snap to the newest in-flight
        /// launch on completion). Pure.
        /// </summary>
        internal static bool TryComputeMissionInstanceSpanLoopUT(
            double phaseAnchorUT, double spanStartUT, double span,
            double overlapCadenceSeconds, double currentUT, long cycle, out double loopUT)
        {
            loopUT = spanStartUT;
            if (span <= 0 || cycle < 0)
                return false;
            double cadence = Math.Max(overlapCadenceSeconds, LoopTiming.MinCycleDuration);
            double phase = currentUT - (phaseAnchorUT + cycle * cadence);
            if (phase < 0 || phase > span)
                return false; // not launched yet, or already ended -> caller uses the newest instance
            loopUT = spanStartUT + phase;
            return true;
        }

        /// <summary>
        /// True if <paramref name="loopUT"/> falls inside the member window
        /// [<paramref name="memberStartUT"/>, <paramref name="memberEndUT"/>] (epsilon-tolerant).
        /// Pure: a member renders iff the shared mission clock is inside its own window. Uses
        /// <see cref="LoopTiming.BoundaryEpsilon"/> so boundary handling agrees with the rest of
        /// the loop math.
        /// </summary>
        internal static bool IsLoopUTInMemberWindow(
            double loopUT, double memberStartUT, double memberEndUT)
        {
            return loopUT >= memberStartUT - LoopTiming.BoundaryEpsilon
                && loopUT <= memberEndUT + LoopTiming.BoundaryEpsilon;
        }

        /// <summary>
        /// The per-frame seam-marker check for ONE unit member (design 7.3 / 14): given the shared
        /// <paramref name="spanLoopUT"/>, returns the index into <paramref name="markers"/> of the
        /// marker for <paramref name="memberIndex"/> whose display window contains the clock, or -1.
        ///
        /// <para><b>Cost.</b> <paramref name="cursor"/> is per-member state the caller owns; it only
        /// ever advances past markers whose whole window is BEHIND the clock. Markers are sorted by
        /// SeamUT and every window is the same width, so WindowEndUT is sorted too and the walk is
        /// monotone: the steady-state cost is one double comparison, with zero allocations. The scan
        /// forward from the cursor stops at the first marker whose SeamUT is still ahead of the
        /// clock, so it only ever visits the handful of windows open right now.</para>
        ///
        /// <para><b>Epsilon.</b> The window opens at <c>SeamUT - LoopTiming.BoundaryEpsilon</c> so a
        /// marker sitting exactly on a member-window boundary (edge case 16 - the one frame where
        /// both the pre-dock member and the merged member render) is INSIDE, matching
        /// <see cref="IsLoopUTInMemberWindow"/>. Double-firing at that boundary is prevented by the
        /// caller's (marker, cycle) dedup, not by the epsilon.</para>
        ///
        /// <para>Returns the FIRST matching marker; a second marker for the same member in the same
        /// window is picked up on the next frame once the first is deduped away, so no marker is
        /// lost. Pure: no logging, no allocation.</para>
        ///
        /// <para><b>Warp skip.</b> Firing is CONTAINMENT-based, so at high time warp one frame can
        /// advance the loop clock past a whole 10-second window and the marker never fires. That is
        /// deliberate (a line nobody could read is worse than none) but must not be SILENT:
        /// <paramref name="skippedUnfired"/> counts this member's markers the cursor walked past
        /// without firing and <paramref name="firstSkippedIndex"/> names one, so the caller can log
        /// the skip.</para>
        /// </summary>
        internal static int TryResolveSeamMarkerToEmit(
            IReadOnlyList<LoopSeamMarker> markers,
            int memberIndex,
            double spanLoopUT,
            ref int cursor,
            HashSet<long> alreadyFiredKeys,
            long unitCycle,
            out int skippedUnfired,
            out int firstSkippedIndex)
        {
            skippedUnfired = 0;
            firstSkippedIndex = -1;
            if (markers == null || markers.Count == 0)
                return -1;
            if (cursor < 0)
                cursor = 0;
            while (cursor < markers.Count && markers[cursor].WindowEndUT < spanLoopUT)
            {
                if (markers[cursor].MemberIndex == memberIndex
                    && (alreadyFiredKeys == null
                        || !alreadyFiredKeys.Contains(SeamMarkerDedupKey(cursor, unitCycle))))
                {
                    skippedUnfired++;
                    if (firstSkippedIndex < 0)
                        firstSkippedIndex = cursor;
                }
                cursor++;
            }

            for (int i = cursor; i < markers.Count; i++)
            {
                LoopSeamMarker m = markers[i];
                if (m.SeamUT - LoopTiming.BoundaryEpsilon > spanLoopUT)
                    return -1;                       // sorted: nothing later can be open yet
                if (m.MemberIndex != memberIndex || spanLoopUT > m.WindowEndUT)
                    continue;
                if (alreadyFiredKeys != null
                    && alreadyFiredKeys.Contains(SeamMarkerDedupKey(i, unitCycle)))
                    continue;
                return i;
            }
            return -1;
        }

        /// <summary>
        /// Dedup key for one (marker index, unit cycle) pair: a marker fires ONCE per loop cycle and
        /// again on the next cycle (design 7.3). Pure and total - the cycle occupies the low 32 bits
        /// so a wrap after 4 billion cycles is the only collision, and a loop cycle is at least
        /// <see cref="LoopTiming.MinCycleDuration"/> seconds of game time.
        /// </summary>
        internal static long SeamMarkerDedupKey(int markerIndex, long unitCycle)
            => ((long)markerIndex << 32) | (uint)unitCycle;

        /// <summary>The render outcome for one member of a chain-loop unit on a given frame.</summary>
        internal enum UnitMemberRenderDecision
        {
            /// <summary>The span clock could not resolve (before span start or degenerate span).</summary>
            SpanClockUnresolved,
            /// <summary>The shared mission clock is in this member's own window — render it at <c>SpanLoopUT</c>.</summary>
            Render,
            /// <summary>The shared clock is in the inter-cycle tail-wait (cadence &gt; span) — hide ALL members.</summary>
            HiddenInterCycleTail,
            /// <summary>The shared clock is outside this member's own window — hide this member.</summary>
            HiddenOutsideWindow,
        }

        /// <summary>
        /// Pure per-member render decision for the engine's follower dispatch under the shared
        /// mission clock model. There is NO cross-member selection: each member renders
        /// independently based ONLY on whether the shared clock is in its own
        /// [<paramref name="memberStartUT"/>, <paramref name="memberEndUT"/>] window. Multiple
        /// members render concurrently (debris alongside their parent), exactly like a rewind.
        ///
        /// Computes the shared <c>spanLoopUT</c> via <see cref="TryComputeSpanLoopUT"/>:
        /// - span clock unresolved (before span start / degenerate span) -> SpanClockUnresolved.
        /// - inter-cycle tail (cadence &gt; span, the "wait" between cycles) -> HiddenInterCycleTail
        ///   (the caller hides ALL members - render nothing during the wait).
        /// - else: Render if spanLoopUT is in THIS member's own window, HiddenOutsideWindow otherwise.
        ///
        /// This is the testable seam for <c>GhostPlaybackEngine.UpdateUnitMemberPlayback</c> - the
        /// GameObject activation itself is verified in-game. Pure: no logging.
        /// </summary>
        internal static UnitMemberRenderDecision DecideUnitMemberRender(
            double currentUT,
            double phaseAnchorUT,
            double spanStartUT,
            double spanEndUT,
            double cadenceSeconds,
            double memberStartUT,
            double memberEndUT,
            out double spanLoopUT,
            out long unitCycle,
            out bool isInInterCycleTail,
            MissionRelaunchSchedule schedule = null,
            IReadOnlyList<LoopCut> loiterCuts = null,
            double arrivalHoldSeconds = 0.0,
            double arrivalHoldAtUT = double.NaN,
            double arrivalHoldAlignPeriod = double.NaN,
            double launchBodyRotationPeriod = double.NaN,
            bool launchHoldEngaged = false,
            double soiExitAtUT = double.NaN,
            double arrivalJointSecondaryPeriod = double.NaN,
            double arrivalJointSecondaryTolerance = double.NaN,
            int arrivalJointMaxWholeHoldPeriods = 0,
            ArrivalTurnSource arrivalTurnSource = null,
            Parsek.Reaim.MoonLaunchTiming moonLaunch = null)
        {
            SpanLoopFrame frame = ComputeSpanLoopFrame(
                currentUT, phaseAnchorUT, spanStartUT, spanEndUT, cadenceSeconds, schedule, loiterCuts,
                arrivalHoldSeconds, arrivalHoldAtUT, arrivalHoldAlignPeriod,
                launchBodyRotationPeriod, launchHoldEngaged, soiExitAtUT,
                arrivalJointSecondaryPeriod, arrivalJointSecondaryTolerance,
                arrivalJointMaxWholeHoldPeriods, arrivalTurnSource, moonLaunch);
            spanLoopUT = frame.LoopUT;
            unitCycle = frame.CycleIndex;
            isInInterCycleTail = frame.IsInInterCycleTail;
            return DecideMemberRender(frame, memberStartUT, memberEndUT);
        }

        /// <summary>
        /// The S4 arrival re-stitch site-align offset for one descent-trigger unit at one loop cycle
        /// (docs/dev/plans/reaim-s4-arrival-restitch.md): the extra body-rotation congruence delay
        /// that puts the RECORDED body-fixed landing site under the (rotated) deorbit point. Resolved
        /// by reading the re-aim resolver's rotation for
        /// (<see cref="LoopUnit.TransferMemberRecordingId"/>, the plan digest the unit's builder
        /// computed for that member (<see cref="LoopUnit.ResolveReaimMemberKey"/>, an O(1) lookup),
        /// <paramref name="cycleIndex"/>) - the SAME cache entry that renders the window's rotated
        /// arrival chain, built on demand from <see cref="LoopUnit.TransferMemberSegments"/> when no
        /// scene drew it yet (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE), so the offset is the same
        /// cold, warm, after a rebuild and in every scene, and the offset and the rotation can never
        /// disagree: a declined / faithful window yields 0 here AND an unrotated render there. A unit
        /// with no transfer segments and no token (hand-built) answers 0. Returns 0 for every
        /// non-descent-trigger unit, null id, negative cycle, or zero rotation (byte-identical-off).
        /// Every production DescentTrigger head/timing call site of a descent-trigger unit MUST pass
        /// this value (wiring pinned by ArrivalRestitchWiringTests).
        /// </summary>
        internal static double ResolveDescentSiteAlignOffsetSeconds(in LoopUnit unit, long cycleIndex)
        {
            if (!unit.HasDescentTrigger || cycleIndex < 0
                || string.IsNullOrEmpty(unit.TransferMemberRecordingId))
                return 0.0;
            if (!unit.ReaimPlan.HasValue || !unit.ReaimSchedule.HasValue)
                return 0.0;
            Parsek.Reaim.ReaimMemberKey member = unit.ResolveReaimMemberKey(
                unit.TransferMemberRecordingId, unit.TransferMemberSegments);
            double rotationDeg;
            bool haveRotation = unit.TransferMemberSegments != null
                ? Parsek.Reaim.ReaimPlaybackResolver.Shared.TryGetArrivalRestitchRotationDeg(
                    member, unit.TransferMemberSegments, unit.ReaimPlan.Value,
                    unit.ReaimSchedule.Value, cycleIndex, out rotationDeg)
                : Parsek.Reaim.ReaimPlaybackResolver.Shared.TryGetArrivalRestitchRotationDeg(
                    member, cycleIndex, out rotationDeg);
            if (!haveRotation || rotationDeg == 0.0)
                return 0.0;
            double offset = Parsek.Reaim.ArrivalRestitch.SiteAlignOffsetSeconds(
                rotationDeg, unit.DestinationBodyRotationPeriodSeconds);
            var oic = CultureInfo.InvariantCulture;
            ParsekLog.VerboseRateLimited("ReaimDescent",
                // Keyed WITHOUT the cycle so the rate-limit key set stays bounded by unit count, not
                // one entry per replayed loop (the arrival-hold logger's convention); the cycle rides
                // in the message.
                $"s4-offset.{unit.PhaseAnchorUT.ToString("R", oic)}.{unit.SpanStartUT.ToString("R", oic)}",
                $"S4 site-align offset cycle={cycleIndex.ToString(oic)} rotation={rotationDeg.ToString("F3", oic)}deg " +
                $"offset={offset.ToString("F1", oic)}s Trot={unit.DestinationBodyRotationPeriodSeconds.ToString("R", oic)} " +
                $"member={unit.TransferMemberRecordingId} (trigger congruence shifts; descent clip + touchdown site unchanged)");
            return offset;
        }

        /// <summary>
        /// Tracking-Station per-recording effective sample UT under the shared mission clock.
        /// The TS scene has no playback engine: it positions ProtoVessel ghosts (orbit lines +
        /// icons) and OnGUI atmospheric markers at an explicit UT. This is the single seam that
        /// substitutes the span-clock loopUT for that explicit UT so a looped Mission renders in
        /// the tracking station identically to flight / KSC.
        ///
        /// - <paramref name="units"/> null or committed index <paramref name="i"/> is NOT a unit
        ///   member -> return <paramref name="liveUT"/>, <paramref name="renderHidden"/>=false
        ///   (unchanged behavior; this is the common case until a Mission loops), EXCEPT a
        ///   non-overlapping Recordings-tab loop when the set carries a
        ///   <see cref="LoopUnitSet.StandaloneLoopSource"/>: that returns its own loop-clock UT, and
        ///   renderHidden=true before its schedule start and in the pause between cycles (where the
        ///   flight engine hides the mesh). See <see cref="TryResolveStandaloneLoopSampleUT"/>.
        /// - i IS a member -> resolve the owning unit's shared clock via
        ///   <see cref="DecideUnitMemberRender"/>: <c>Render</c> returns the span-clock loopUT with
        ///   renderHidden=false; ANY other decision (SpanClockUnresolved / HiddenInterCycleTail /
        ///   HiddenOutsideWindow) returns liveUT with renderHidden=true so the caller skips creation
        ///   / tears down the ghost / skips the marker for this frame.
        /// - i is the row of a further ship (<see cref="PlaybackRows"/>) no unit drives now: its ship
        ///   has not left yet, and unlike a recording it has no first run to show at the live UT ->
        ///   renderHidden=true.
        ///
        /// A station approach's carrier is returned on its approach clock
        /// (<see cref="ResolveStationApproachMapUT"/>), not the plain loopUT.
        ///
        /// Not pure since the station approach hide: for a member of a unit with a station approach
        /// plan it reads the live station through <see cref="SceneStationApproachLiveQuery"/> and
        /// logs one rate-limited Verbose line. Otherwise no logging (per-frame callers own
        /// rate-limiting). Inert when <paramref name="units"/>
        /// is <see cref="LoopUnitSet.Empty"/>: returns liveUT / renderHidden=false for every index.
        /// </summary>
        internal static double ResolveTrackingStationSampleUT(
            int i, double memberStartUT, double memberEndUT, double liveUT,
            LoopUnitSet units, out bool renderHidden)
        {
            renderHidden = false;
            LoopUnit unit = default(LoopUnit);
            bool member = units != null && units.TryGetUnitForMember(i, out unit);
            if (!member && PlaybackRows.IsShipRow(i))
            {
                renderHidden = true;
                return liveUT;
            }
            if (units == null)
                return liveUT;
            if (!member)
            {
                // A Recordings-tab loop is not a unit member: replay it on its own loop clock, the one
                // the flight engine and KSC play its mesh on, so the map icon, orbit line, marker and
                // polyline head follow the replayed ghost instead of the live UT past its end.
                IReadOnlyList<IPlaybackTrajectory> standalone = units.StandaloneLoopSource;
                if (standalone != null && i >= 0 && i < standalone.Count
                    && TryResolveStandaloneLoopSampleUT(
                        standalone[i], i, standalone, ResolveGlobalAutoLoopIntervalSeconds(), liveUT,
                        out double standaloneUT, out renderHidden, units.OwnerByIndex))
                    return standaloneUT;
                renderHidden = false;
                return SeamCarryTable.TryHold(i, memberEndUT, liveUT, out double heldUT) ? heldUT : liveUT;
            }

            // Interval-level start/end trim: clamp to this member's trimmed render window (falls
            // back to the passed recording bounds when untrimmed), so the tracking-station icon
            // shows the same trimmed segment the other scenes render.
            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out double loopUT, out long unitCycle, out _);

            // The newest launch's fall past the timing span is drawn through the wait between cycles. This seam
            // answers for one launch: from the next relaunch on, the map draws the older one as a copy of its own
            // (GhostMapPresence.TryGetOlderLaunchHeadUTs). Inert on a unit with no fall.
            TryExtendRenderIntoFall(
                unit, i, liveUT, memberStartUT, memberEndUT, unitCycle, ref decision, ref loopUT);
            HoldAtSeam(unit, i, ref decision, ref loopUT);

            // Station approach: the docked pair, and a timing-only carrier docked early, are
            // hidden while the live station exists, the flight engine's own rule
            // (IsUnitMemberHiddenByStationApproach), so no map, Tracking Station or Space Center
            // surface draws them beside the live station. Inert on a unit with no plan.
            if (decision == UnitMemberRenderDecision.Render
                && StationMayHideMembers(unit, liveUT)
                && IsUnitMemberHiddenByStationApproach(
                    unit, i, liveUT, loopUT, SceneStationApproachLiveQuery,
                    out LoopStationApproachPlan hidingApproach))
            {
                LogSceneStationApproachHide(i, hidingApproach, unitCycle, loopUT);
                renderHidden = true;
                return liveUT;
            }

            // The docking ship itself is drawn on the approach clock, where the flight ghost meets the
            // live station (ResolveStationApproachMapUT). Inert on a unit with no plan.
            LoopStationApproachPlan carriedApproach = unit.StationApproachOf(i);
            if (decision == UnitMemberRenderDecision.Render && carriedApproach != null)
            {
                double approachUT = ResolveStationApproachMapUT(
                    unit, i, liveUT, loopUT, SceneStationApproachLiveQuery, out bool docked, out _);
                if (docked)
                {
                    LogSceneStationApproachHide(i, carriedApproach, unitCycle, loopUT);
                    renderHidden = true;
                    return liveUT;
                }
                loopUT = approachUT;
            }

            // Descent trigger (re-aim looped arrival, docs/dev/plans/reaim-descent-trigger.md): the post-parking
            // body-fixed approach clip (deorbit->reentry->landing for a surface mission, OR the rendezvous/docking
            // approach for an orbital one) lives in a SET of chain-tail members AFTER the destination arrival.
            // Those members must NOT play on the raw loop clock - the re-aimed transfer arrives ~|captureShift|
            // early so the loop slot for the clip lands at the WRONG destination rotation phase (the icon-frozen /
            // mis-aligned bug). DETACH the whole set from the loop clock and re-anchor it to the first
            // rotation-aligned moment after the icon reaches the parking-orbit deorbit point. ONE shared, monotone
            // descent head spans the set; each member renders ONLY the slice of the clip inside its own window and
            // is HIDDEN in every other phase (Inert before the icon reaches the deorbit point, Loiter while the
            // icon circles the transfer member's shifted conic, Done after the clip ends). Byte-identical for every
            // non-descent member / non-re-aim unit (HasDescentTrigger false).
            if (unit.HasDescentTrigger && unit.IsDescentMember(i))
            {
                if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                {
                    renderHidden = true; // the loop has not started this frame
                    return liveUT;
                }

                bool renderDescent = Parsek.Reaim.DescentTrigger.TryResolveDescentMemberHead(
                    liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                    unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                    unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts,
                    memberStartUT, memberEndUT, out double descentHead,
                    out Parsek.Reaim.DescentTrigger.DescentHeadPhase descentPhase,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));

                var dic = CultureInfo.InvariantCulture;
                ParsekLog.VerboseRateLimited(
                    "ReaimDescent",
                    // Mission identity + member + phase key: bounded by mission x member x phase, not frame count.
                    $"descent-head.{unit.PhaseAnchorUT.ToString("R", dic)}.{unit.SpanStartUT.ToString("R", dic)}.{i.ToString(dic)}.{descentPhase}",
                    $"descent trigger member={i.ToString(dic)} cycle={unitCycle.ToString(dic)} phase={descentPhase} " +
                    $"render={renderDescent} liveUT={liveUT.ToString("R", dic)} head={descentHead.ToString("R", dic)} " +
                    $"win=[{memberStartUT.ToString("R", dic)},{memberEndUT.ToString("R", dic)}] " +
                    $"deorbit={unit.RecordedDeorbitUT.ToString("R", dic)} end={unit.DescentEndUT.ToString("R", dic)} " +
                    $"cs={ResolveDescentCaptureShiftSeconds(unit, unitCycle).ToString("R", dic)} {(unit.DescentCaptureShiftSource != null ? "csBuild=" + unit.CaptureShiftSeconds.ToString("R", dic) + " " : string.Empty)}Trot={unit.DestinationBodyRotationPeriodSeconds.ToString("R", dic)} Tpark={unit.LoiterPeriodSeconds.ToString("R", dic)}");

                // Always-on lifecycle trace (bounded per cycle): states whether the descent RENDERED, was SKIPPED
                // (warp stepped over its window), and the window bounds - the decision-side evidence the truth-side
                // MapRenderProbe cannot give (the descent member is never created until it actually renders).
                Parsek.Reaim.DescentTrigger.ComputeDescentTiming(
                    unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT, unit.RecordedDeorbitUT,
                    unit.DestinationBodyRotationPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts,
                    out _, out double dscEntryUT, out double dscTriggerUT,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
                Parsek.Reaim.DescentRenderTrace.Note(
                    $"{unit.PhaseAnchorUT.ToString("R", dic)}.{unit.SpanStartUT.ToString("R", dic)}",
                    i, unitCycle, descentPhase, liveUT, dscEntryUT, dscTriggerUT,
                    unit.RecordedDeorbitUT, unit.DescentEndUT, unit.CadenceSeconds,
                    unit.DestinationBodyRotationPeriodSeconds,
                    ResolveDescentCaptureShiftSeconds(unit, unitCycle),
                    ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle),
                    unit.MoonLaunch != null ? unit.WindowAnchorOffsetSeconds(unitCycle) : double.NaN);

                if (renderDescent)
                {
                    renderHidden = false; // this member owns its slice of the re-anchored clip
                    return descentHead;
                }
                // Inert / Loiter / Done / outside-this-member's-slice: hidden (the descent member NEVER rides the
                // raw loop clock; the transfer member carries the icon over the shifted conic during the wait).
                renderHidden = true;
                return liveUT;
            }

            // NON-DESCENT (transfer / loiter / launch / ride-along) member of a descent-trigger unit that would
            // render this frame. Two hides, both from the one shared decision:
            //  - Descent: the re-anchored descent member is playing the clip, so every non-descent member hides
            //    but the ones that stay at the launch body (IsLaunchSideMember). The transfer member's parking
            //    proto-icon left drawn beside the descent icon reads as "the icon stayed on the loiter" (two
            //    icons at the handoff).
            //  - Done: the ship has landed, so the DESTINATION transfer member (TransferMemberIndex) stays hidden
            //    until the cycle ends. Its raw loop clock is still inside its window (the recorded parking slot
            //    lies ~|captureShift| later), so without the hide the loiter-gap clamp below would wrap its head
            //    back onto the parking conic and draw the ship in the parking orbit after the landing.
            // A member that stays at the launch body keeps rendering in both.
            // Inert / Loiter are untouched (the loiter icon is the only one until the trigger fires). Scoped to
            // descent-trigger units (HasDescentTrigger) and to a member that would otherwise render, so it is
            // byte-identical everywhere else.
            if (unit.HasDescentTrigger && decision == UnitMemberRenderDecision.Render)
            {
                // Shared with the FLIGHT engine (UpdateUnitMemberPlayback) so the map/TS icon handoff and
                // the flight 3D-ghost handoff can never disagree. This branch is only reachable for
                // non-descent members (the descent branch above always returns), so the helper's own
                // IsDescentMember guard is inert here. The helper threads the S4 site-align offset
                // internally so the unit descent phase matches the rotated-window trigger.
                bool hideForDescentHandoff = ShouldHideNonDescentMemberForDescentHandoff(
                    unit, i, liveUT, unitCycle,
                    out Parsek.Reaim.DescentTrigger.DescentHeadPhase transferUnitPhase);
                var hdic = CultureInfo.InvariantCulture;
                ParsekLog.VerboseRateLimited(
                    "ReaimDescent",
                    // Bounded by mission x member x phase x action (NOT frame count).
                    $"transfer-handoff.{unit.PhaseAnchorUT.ToString("R", hdic)}.{unit.SpanStartUT.ToString("R", hdic)}.{i.ToString(hdic)}.{transferUnitPhase}.{hideForDescentHandoff}",
                    $"transfer/loiter member={i.ToString(hdic)} cycle={unitCycle.ToString(hdic)} " +
                    $"unitDescentPhase={transferUnitPhase} baseDecision=Render liveUT={liveUT.ToString("R", hdic)} " +
                    $"loopUT={loopUT.ToString("R", hdic)} -> {DescribeDescentHandoffOutcome(hideForDescentHandoff, transferUnitPhase, "icon")}");
                if (hideForDescentHandoff)
                {
                    renderHidden = true;
                    return liveUT;
                }

                // C1 (icon rides the deorbit arc): during the LAST parking-orbit-period of the Loiter (the
                // deorbit transition), the transfer member's icon RIDES the re-anchored I1 deorbit head so it
                // descends the recorded deorbit tail from the parking orbit down to the seam (atmo entry),
                // reaching it exactly at the trigger, where the atmospheric descent set takes over (continuous).
                // Without this the icon circles the parking conic to the deorbit point then JUMPS straight to atmo
                // entry, skipping the orbit->entry deorbit - leaving the deorbit-arc LINE drawn with NO icon on it
                // (the captured "no icon on the descent line" bug, log 2026-06-23_0005: rec 44's deorbit-arc leg
                // 10 drew every loiter frame while its marker rode the far-away loiter head at ~-18 Gm).
                //
                // CHECKED BEFORE the loiter-gap clamp (this ORDER is the fix): the clamp's gate
                // IsDescentTransferMemberInLoiterGap is loopUT > ParkingConicEndUT, which is TRUE for the ENTIRE
                // loiter, so when the clamp was checked first it returned every frame and C1 was DEAD (never
                // reached - 0 firings in the log). C1 is strictly self-gated (transfer member + Loiter phase +
                // liveUT >= triggerUT - LoiterPeriodSeconds, i.e. only the last parking period) and returns false
                // everywhere else, so the loiter-gap clamp below still owns the rest of the loiter unchanged; C1
                // only takes over in its own narrow deorbit window. Its head is in the UNSHIFTED recorded frame
                // (recordedDeorbitUT + (liveUT - triggerUT)), matching the drawn deorbit-tail leg's recorded UT,
                // so the marker actually anchors to the arc (vs the clamp's captureShift-SHIFTED parking-circle
                // head, which falls outside every unshifted leg -> ride=fallback-head-outside-legs -> the -18 Gm
                // body-fixed head). Byte-identical for the owner / ride-alongs / descent members / non-re-aim
                // units (TryResolveTransferDeorbitIconHead returns false for everything but the destination
                // transfer member). NOTE: needs the deorbit-tail LINE to draw under the icon during this window
                // (the renderer's I1 head-gated sweep, confirmed present in the log).
                if (TryResolveTransferDeorbitIconHead(
                        unit, i, liveUT, memberStartUT, memberEndUT, out double deorbitIconHead))
                {
                    renderHidden = false;
                    return deorbitIconHead;
                }

                // Loiter-gap HEAD clamp (the rogue-descent fix): once the recorded loop clock sweeps PAST the
                // parking-conic end, the raw loopUT return below would put this shared marker / line / polyline
                // head in the recorded deorbit -> descent region - but the LIVE descent has NOT triggered (the unit
                // phase is Inert / Loiter here: Descent and Done returned hidden above for this member, so the
                // clamp never draws the parking conic after the landing), so the ghost renders a descending
                // icon at the wrong time (the user's "rogue descending trajectory, only icon, no line"). Hold the
                // head at the parking-conic end so every surface using this resolver stays on the parking conic
                // through the loiter, matching the map-presence segment-lookup clamp + the orbit-line hold. Gated on
                // the destination transfer member (IsDescentTransferMemberInLoiterGap checks i == TransferMemberIndex
                // && loopUT > ParkingConicEndUT). The C1 deorbit ride above already returned for the last parking
                // period (the deorbit transition), so this clamp owns the loiter EXCEPT that final window.
                // Byte-identical-off for the owner / ride-alongs / descent set / non-re-aim units. (Step 2:
                // ClampTransferMemberHeadToLoiterGap WRAPS the head into the last recorded parking period
                // [P - Tpark, P) so the icon CIRCLES the closed parking conic through the wait instead of freezing
                // at the deorbit point - continuous at engage and at wrap-around. One wrap formula shared with the
                // FLIGHT engine drive-clock site.)
                if (IsDescentTransferMemberInLoiterGap(unit, i, loopUT, unitCycle))
                {
                    renderHidden = false;
                    return ClampTransferMemberHeadToLoiterGap(unit, i, loopUT, unitCycle);
                }
            }

            if (decision == UnitMemberRenderDecision.Render)
                return loopUT;

            // Any non-Render decision (SpanClockUnresolved / HiddenInterCycleTail / HiddenOutsideWindow) hides
            // the ghost for this frame, suppressing the icon + line + marker on every map/TS surface
            // automatically.
            renderHidden = true;
            return liveUT;
        }

        /// <summary>
        /// The FLIGHT-engine descent-member render outcome (the engine-side complement of the
        /// <see cref="ResolveTrackingStationSampleUT"/> descent branch). The map/TS resolver substitutes a
        /// single sample UT; the engine instead positions a live ghost, so it needs the head plus an explicit
        /// render flag and the phase (for logging / the lifecycle trace) rather than a UT + renderHidden pair.
        /// </summary>
        internal readonly struct DescentMemberEngineRender
        {
            internal DescentMemberEngineRender(
                bool render, double head, Parsek.Reaim.DescentTrigger.DescentHeadPhase phase, long cycleIndex)
            {
                Render = render;
                Head = head;
                Phase = phase;
                CycleIndex = cycleIndex;
            }

            /// <summary>True iff this member should render its ghost THIS frame at <see cref="Head"/> (the
            /// Descent phase, and the shared head falls in this member's window). False -> the member is
            /// HIDDEN (Inert / Loiter / Done / out-of-this-member's-slice); it must NEVER drive its ghost on
            /// the raw loop clock (that is the wrong-rotation bug).</summary>
            internal bool Render { get; }

            /// <summary>The re-anchored descent head UT to position the ghost at when <see cref="Render"/> is
            /// true; NaN otherwise.</summary>
            internal double Head { get; }

            /// <summary>The descent head phase this frame (Inert / Loiter / Descent / Done) for logging + the
            /// always-on lifecycle trace.</summary>
            internal Parsek.Reaim.DescentTrigger.DescentHeadPhase Phase { get; }

            /// <summary>The loop cycle index the descent timing was computed for (passed through for the
            /// lifecycle trace so the engine and the resolver agree on the cycle).</summary>
            internal long CycleIndex { get; }
        }

        /// <summary>
        /// FLIGHT-engine per-frame descent-member render decision (re-aim looped arrival,
        /// docs/dev/plans/reaim-descent-trigger.md). Mirrors the <see cref="ResolveTrackingStationSampleUT"/>
        /// descent branch EXACTLY so the flight engine renders a descent member identically to the map / TS:
        /// detach it from the raw loop clock and re-anchor the whole descent set to the first rotation-aligned
        /// moment after the icon reaches the parking-orbit deorbit point. The caller has already resolved the
        /// shared span clock (<paramref name="unitCycle"/>) and trimmed the member window; this only runs the
        /// descent remap via <see cref="Parsek.Reaim.DescentTrigger.TryResolveDescentMemberHead"/> and reports
        /// whether THIS member renders (and at what re-anchored head). A descent member that does not render is
        /// HIDDEN - it never drives its ghost on the raw loop clock. The caller is responsible for the
        /// SpanClockUnresolved early-out BEFORE calling this (the engine tears the ghost down there already).
        /// Pure: no Unity, no logging (the engine owns the rate-limited log + lifecycle trace at the call site,
        /// exactly like the resolver). Returns the head phase too so the caller can drive the same
        /// <see cref="Parsek.Reaim.DescentRenderTrace"/> lifecycle line.
        /// </summary>
        internal static DescentMemberEngineRender ResolveDescentMemberEngineRender(
            LoopUnit unit, int i, double liveUT, long unitCycle,
            double memberStartUT, double memberEndUT)
        {
            bool renderDescent = Parsek.Reaim.DescentTrigger.TryResolveDescentMemberHead(
                liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts,
                memberStartUT, memberEndUT, out double descentHead,
                out Parsek.Reaim.DescentTrigger.DescentHeadPhase descentPhase,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));

            return new DescentMemberEngineRender(
                renderDescent, renderDescent ? descentHead : double.NaN, descentPhase, unitCycle);
        }

        /// <summary>
        /// Descent HANDOFF hide for a NON-descent (transfer / loiter / launch / ride-along) member of a
        /// descent-trigger unit - the ONE decision shared by the map/TS resolver
        /// (<see cref="ResolveTrackingStationSampleUT"/>) and the FLIGHT engine
        /// (<c>GhostPlaybackEngine.UpdateUnitMemberPlayback</c>), so the two scenes can never disagree on
        /// when a non-descent member is hidden. Keyed on the unit-wide descent phase
        /// (<see cref="Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead"/>):
        /// <list type="bullet">
        /// <item><c>Descent</c>: the re-anchored descent member is playing the approach clip, so every
        ///   non-descent member hides except the ones that stay at the launch body
        ///   (<see cref="LoopUnit.IsLaunchSideMember"/>) - otherwise one ship shows twice at the handoff (the
        ///   parking icon/ghost + the descent one). Not the transfer member alone: the descent set is picked by
        ///   start and body, so it can hold a later row of ANOTHER ship that flew to the destination, whose
        ///   earlier row still plays on the raw clock.</item>
        /// <item><c>Done</c>: the ship has landed and its journey is over until the next cycle, so the
        ///   DESTINATION transfer member (<see cref="LoopUnit.TransferMemberIndex"/>) stays hidden. Its raw
        ///   loop clock is still inside its recorded window and past the parking-conic end, so left visible
        ///   the loiter-gap clamp (<see cref="IsDescentTransferMemberInLoiterGap(LoopUnit,int,double)"/>)
        ///   would wrap it back onto the parking conic and draw the ship in the parking orbit after the
        ///   landing. Gated on the exact index: every other non-descent member renders again.</item>
        /// <item><c>Inert</c> / <c>Loiter</c>: never hidden (the loiter icon/ghost is the only one until the
        ///   trigger fires). The next cycle starts Inert, so the transfer member renders again there.</item>
        /// </list>
        /// A Loiter -&gt; Done step with no Descent frame between (a time jump over the whole descent window)
        /// lands on the same Done answer, since the decision reads only this frame's phase. Returns false for
        /// descent members and non-descent-trigger units (byte-identical everywhere else); callers gate on
        /// their own decision==Render so a hidden member is never re-hidden. Pure: no Unity, no logging (each
        /// call site owns its rate-limited "transfer/loiter member ... -> HIDDEN/kept" trace, worded by
        /// <see cref="DescribeDescentHandoffOutcome"/>).
        /// </summary>
        internal static bool ShouldHideNonDescentMemberForDescentHandoff(
            LoopUnit unit, int i, double liveUT, long unitCycle,
            out Parsek.Reaim.DescentTrigger.DescentHeadPhase unitDescentPhase)
        {
            unitDescentPhase = Parsek.Reaim.DescentTrigger.DescentHeadPhase.Inert;
            if (!unit.HasDescentTrigger || unit.IsDescentMember(i))
                return false;
            unitDescentPhase = Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead(
                liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts, out _,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
            if (unitDescentPhase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Descent)
                return !unit.IsLaunchSideMember(i);
            return unitDescentPhase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Done
                && i == unit.TransferMemberIndex;
        }

        /// <summary>
        /// The outcome wording of the "transfer/loiter member ... -&gt;" trace both
        /// <see cref="ShouldHideNonDescentMemberForDescentHandoff"/> call sites log, so the map/TS line and the
        /// engine line cannot drift: kept, hidden for the playing descent, or hidden after the landing (a
        /// hide in the <c>Done</c> phase). <paramref name="surfaceNoun"/> is what the call site draws
        /// ("icon" for the map/TS resolver, "ghost" for the flight engine). Pure.
        /// </summary>
        internal static string DescribeDescentHandoffOutcome(
            bool hidden, Parsek.Reaim.DescentTrigger.DescentHeadPhase unitDescentPhase, string surfaceNoun)
        {
            if (!hidden)
                return "kept (loiter/normal " + surfaceNoun + ")";
            if (unitDescentPhase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Done)
                return "HIDDEN (landed; journey over until the next cycle)";
            return "HIDDEN (descent playing; hand off to descent member, no double " + surfaceNoun + ")";
        }

        /// <summary>
        /// I1 (re-aim descent "renders disconnected from the loiter"): the re-anchored DEORBIT-tail head for the
        /// DESTINATION transfer member (<see cref="LoopUnit.TransferMemberIndex"/>) of a descent-trigger unit, so
        /// the transfer member's contiguous deorbit /
        /// approach legs (the Duna legs ending AT the seam) draw swept down to the seam during the LOITER phase
        /// and join the descent member's first head at the trigger - rendering continuous loiter -&gt; deorbit -&gt;
        /// entry -&gt; surface. Resolves the unit cycle through the SAME <see cref="DecideUnitMemberRender"/> path
        /// the resolver / engine use (no parallel cycle formula - one source of truth), then delegates to the pure
        /// <see cref="Parsek.Reaim.DescentTrigger.TryComputeTransferDeorbitHead"/>, which returns a head ONLY
        /// during Loiter. Also returns the shifted-parking-conic end <paramref name="conicEndUT"/> and the seam
        /// <paramref name="seamUT"/> so the caller's per-leg deorbit-tail predicate (a pure-UT window
        /// <c>conicEndUT &lt; legEndUT &lt;= seamUT + eps</c>) can select only the contiguous post-shifted-conic
        /// destination tail. Returns false (byte-identical-off) for a null unit, any member that is NOT the
        /// destination transfer member (the owner, every ride-along in a different/unshifted frame, and every
        /// descent-set member), a unit with no descent trigger, an unresolved span clock, or any phase other than
        /// Loiter. Pure: no logging (the caller owns rate-limiting).
        /// </summary>
        internal static bool TryResolveTransferDeorbitHeadForMember(
            LoopUnit unit, int i, double liveUT, double memberStartUT, double memberEndUT,
            out double deorbitHead, out double conicEndUT, out double seamUT)
        {
            deorbitHead = double.NaN;
            conicEndUT = double.NaN;
            seamUT = double.NaN;

            // ONLY the destination transfer member (= TransferMemberIndex, the member whose shifted parking conic
            // and recorded deorbit tail exist) of a descent-trigger unit carries the deorbit tail. Gating on the
            // exact index (NOT "every non-descent member") excludes the owner AND every ride-along in a
            // DIFFERENT/unshifted frame (e.g. a launch-body-orbit probe) - they have no shifted deorbit tail and
            // must not draw one. Mirrors IsDescentTransferMemberInLoiterGap / IsTransferMemberDescentContinuation.
            // Byte-identical-off for non-re-aim units (HasDescentTrigger false) and the default
            // TransferMemberIndex == -1. The caller resolves the unit via TryGetUnitForMember, so i is a real member.
            if (!unit.HasDescentTrigger || i != unit.TransferMemberIndex)
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            // Resolve the unit cycle via the production decision path (cycle is window-independent, so the member
            // window only governs the in-window Render decision - irrelevant here, we just need unitCycle).
            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out long unitCycle, out _);
            if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                return false; // the loop has not started this frame

            seamUT = unit.RecordedDeorbitUT;
            conicEndUT = unit.RecordedDeorbitUT + ResolveDescentCaptureShiftSeconds(unit, unitCycle);

            return Parsek.Reaim.DescentTrigger.TryComputeTransferDeorbitHead(
                liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts, out deorbitHead,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
        }

        /// <summary>
        /// C1 (icon rides the deorbit arc, FIRST ITERATION): the transfer member's ICON head during the deorbit
        /// transition — the LAST parking-orbit-period of the Loiter phase. Returns the re-anchored I1 deorbit
        /// head (<see cref="Parsek.Reaim.DescentTrigger.TryComputeTransferDeorbitHead"/>, the same head that
        /// sweeps the deorbit-tail LINE) so the transfer member's icon descends the recorded deorbit tail from
        /// the parking orbit down to the seam (atmo entry), reaching it at the trigger where the atmospheric
        /// descent set takes over. Without it the icon circles the parking conic and then jumps straight to atmo
        /// entry, skipping the orbit→entry deorbit (the user's C1). The deorbit window is a HEURISTIC first cut:
        /// the last <c>LoiterPeriodSeconds</c> (one parking orbit) before <c>triggerUT</c>; tune in-game. Returns
        /// false (byte-identical) for a non-descent-trigger unit, any member that is NOT the destination transfer
        /// member (<see cref="LoopUnit.TransferMemberIndex"/>; the owner, every ride-along, and every descent-set
        /// member), a non-Loiter phase, a frame before the deorbit window, an unresolved span clock, or a
        /// degenerate trigger / loiter period. Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static bool TryResolveTransferDeorbitIconHead(
            LoopUnit unit, int i, double liveUT, double memberStartUT, double memberEndUT, out double iconHead)
        {
            iconHead = double.NaN;
            // ONLY the destination transfer member (= TransferMemberIndex) rides the deorbit tail; the owner and
            // every ride-along in a different/unshifted frame are excluded (same gate as the I1 head + loiter-gap
            // clamp). Byte-identical-off for non-re-aim units and TransferMemberIndex == -1.
            if (!unit.HasDescentTrigger || i != unit.TransferMemberIndex)
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out long unitCycle, out _);
            if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                return false;

            Parsek.Reaim.DescentTrigger.DescentHeadPhase phase =
                Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead(
                    liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                    unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                    unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts, out _,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
            if (phase != Parsek.Reaim.DescentTrigger.DescentHeadPhase.Loiter)
                return false; // the icon only descends the deorbit tail during the loiter's run-up to the trigger

            // Engage C1 only once the re-anchored deorbit head reaches the RENDERER's deorbit-arc leg start
            // (FirstDeorbitLegStartUT, UNSHIFTED). The I1 deorbit head during Loiter is
            // deorbitHead = RecordedDeorbitUT + (liveUT - triggerUT) (DescentTrigger.TryComputeTransferDeorbitHead).
            // The renderer draws / the marker rides the first deorbit-tail leg when deorbitHead >= leg.startUT
            // (ShouldDrawLegAtHeadUT), i.e. liveUT >= triggerUT + (FirstDeorbitLegStartUT - RecordedDeorbitUT).
            // Before that the resolver falls through to the loiter-gap clamp (the parking conic renders
            // normally, no proto retire); at this UT the deorbit line draws the SAME frame and TracedPath
            // takes over => continuous handoff, no loiter-orbit gap, no double-draw. FirstDeorbitLegStartUT
            // <= seam = RecordedDeorbitUT, so the offset is <= 0 and C1 still engages DURING Loiter
            // (liveUT < triggerUT). NaN/degenerate -> the legacy triggerUT - LoiterPeriodSeconds heuristic
            // (byte-identical-off). FirstDeorbitLegStartUT is computed in the builder by calling the SAME leg
            // builder the Driver calls, so this engage UT coincides with the leg-draw frame to the UT.
            Parsek.Reaim.DescentTrigger.ComputeDescentTiming(
                unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT, unit.RecordedDeorbitUT,
                unit.DestinationBodyRotationPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts,
                out _, out _, out double triggerUT,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
            if (double.IsNaN(triggerUT))
                return false;

            double iconEngageUT;
            if (!double.IsNaN(unit.FirstDeorbitLegStartUT)
                && !double.IsInfinity(unit.FirstDeorbitLegStartUT)
                && !double.IsNaN(unit.RecordedDeorbitUT))
            {
                // deorbitHead >= leg.startUT  <=>  liveUT >= triggerUT + (legStart - seam)
                iconEngageUT = triggerUT + (unit.FirstDeorbitLegStartUT - unit.RecordedDeorbitUT);
            }
            else if (!double.IsNaN(unit.LoiterPeriodSeconds) && unit.LoiterPeriodSeconds > 0.0)
            {
                iconEngageUT = triggerUT - unit.LoiterPeriodSeconds; // legacy heuristic fallback
            }
            else
            {
                return false; // degenerate loiter period AND no leg start -> identical to today's return
            }
            if (liveUT < iconEngageUT)
                return false; // not yet at the deorbit-arc leg start — keep circling the parking conic

            return Parsek.Reaim.DescentTrigger.TryComputeTransferDeorbitHead(
                liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts, out iconHead,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
        }

        /// <summary>
        /// COSMETIC fix (re-aim descent "post-landing suborbital looping ghost"): true iff committed index
        /// <paramref name="i"/> is the DESTINATION transfer member (<see cref="LoopUnit.TransferMemberIndex"/>,
        /// the member whose shifted destination parking conic exists) of a descent-trigger unit AND the
        /// shared descent has HANDED OFF or LANDED this frame (descent phase == Descent or Done). In those
        /// phases the transfer member's recorded journey is over - it carried the icon to the shifted parking
        /// deorbit point and handed off to the descent set - so its map / tracking-station orbit ghost must be
        /// RETIRED cleanly (the create resolver returns None) instead of synthesizing a spurious EndpointTail
        /// coast from the recorded deorbit endpoint (which, having no covering segment past the parking conic,
        /// is a sub-surface ellipse drawn as a closed loop). The descent set owns the visual during Descent (the
        /// re-anchored clip) and the landing is terminal during Done (a looped mission has no persistent
        /// landed-vessel ghost; it cycles back to the next launch), so a clean retire is the CORRECT outcome -
        /// the sub-surface tail was the bug.
        ///
        /// <para>Gates on the EXACT transfer-member index, NOT "any non-descent member" (the bug the loiter-gap
        /// clamp already fixed): a re-aim looped landing unit can carry non-descent RIDE-ALONG members in a
        /// DIFFERENT/unshifted frame (e.g. a launch-body-orbit probe) that never arrived at the destination and
        /// have no shifted parking conic to leak a sub-surface tail. Their loop clock never advances through the
        /// shifted deorbit point, so they must keep rendering - retiring them on the unit-level Descent/Done phase
        /// (which is member-agnostic) would wrongly blank their orbit ghost.</para>
        ///
        /// <para>Returns FALSE for Inert and Loiter (the icon is still riding the shifted PARKING conic - that
        /// conic MUST keep rendering, so this returns false and the resolver's normal covering-segment branch is
        /// untouched), for any member that is NOT the destination transfer member (the owner / tree root, every
        /// ride-along in a different/unshifted frame, and every descent-SET member - its own trigger-gated render
        /// owns it), for a unit with no descent trigger, for an unresolved span clock, and for any degenerate
        /// input. Resolves the unit cycle
        /// through the SAME <see cref="DecideUnitMemberRender"/> path the resolver / engine / I1 use (one source
        /// of truth - the live-frame phase, NOT a raw recorded-domain UT inequality), then classifies via the
        /// pure <see cref="Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead"/>. Agrees with the per-frame
        /// hide at <see cref="ResolveTrackingStationSampleUT"/>
        /// (<see cref="ShouldHideNonDescentMemberForDescentHandoff"/> hides the transfer member in Descent and
        /// Done), but does not depend on the member's base render decision, so a create path that reaches the
        /// source resolver with the member outside its raw window still retires it. Pure; no Unity
        /// (xUnit-testable).</para>
        /// </summary>
        internal static bool IsTransferMemberDescentContinuation(
            LoopUnit unit, int i, double liveUT, double memberStartUT, double memberEndUT)
        {
            // ONLY the DESTINATION transfer member (the one whose recorded journey ends at the shifted parking
            // deorbit point with no covering segment past it = TransferMemberIndex) of a descent-trigger unit can
            // carry the continuation. Gating on the exact index (NOT "every non-descent member") excludes the
            // owner / tree root AND every ride-along (e.g. a launch-body-orbit probe whose loop clock runs in a
            // DIFFERENT, unshifted frame and NEVER arrived at the destination, so its own orbit ghost must keep
            // rendering); the descent-set members are also excluded (none equals TransferMemberIndex). Mirrors the
            // loiter-gap clamp narrowing (IsDescentTransferMemberInLoiterGap) - the same TransferMemberIndex gate -
            // because both retire only the member with the shifted destination parking conic. Byte-identical-off
            // for every non-re-aim unit (HasDescentTrigger false) and every unit with the default
            // TransferMemberIndex == -1 (matches no real committed index).
            if (!unit.HasDescentTrigger || i != unit.TransferMemberIndex)
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            // Resolve the unit cycle via the production decision path (cycle is window-independent; the member
            // window only governs the in-window Render decision - irrelevant here, we just need unitCycle).
            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out long unitCycle, out _);
            if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                return false; // the loop has not started this frame

            Parsek.Reaim.DescentTrigger.DescentHeadPhase phase =
                Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead(
                    liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                    unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                    unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts, out _,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));

            // After the seam (handed off / landed) -> retire. Inert/Loiter -> false -> the shifted parking
            // (loiter) conic keeps rendering through the resolver's unchanged covering-segment branch.
            return phase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Descent
                || phase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Done;
        }

        /// <summary>
        /// COSMETIC fix convenience wrapper: resolves the owning unit from <paramref name="units"/> via
        /// <see cref="LoopUnitSet.TryGetUnitForMember"/> and delegates to
        /// <see cref="IsTransferMemberDescentContinuation(LoopUnit,int,double,double,double)"/>. Returns false
        /// for a null set or a non-member index (byte-identical-off). Lets the GhostMapPresence create callers
        /// compute the flag in one line.
        /// </summary>
        internal static bool IsTransferMemberDescentContinuation(
            LoopUnitSet units, int i, double liveUT, double memberStartUT, double memberEndUT)
        {
            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return false;
            return IsTransferMemberDescentContinuation(unit, i, liveUT, memberStartUT, memberEndUT);
        }

        /// <summary>
        /// LOITER-GAP map-presence UT clamp (the destination-loiter "parking conic stops rendering" bug): true
        /// IFF committed index <paramref name="i"/> is the DESTINATION transfer member
        /// (<see cref="LoopUnit.TransferMemberIndex"/>, the member whose shifted parking conic exists) of a re-aim
        /// descent-trigger unit AND its loop clock <paramref name="loopUT"/> (the loop-shifted sample UT the
        /// map-presence resolver uses for the OrbitSegment lookup against the re-aimed SHIFTED effective segments,
        /// NOT the live UT) has advanced PAST the SHIFTED PARKING-conic end <see cref="LoopUnit.ParkingConicEndUT"/>
        /// (the destination loiter run's recorded end + captureShift = the deorbit point = the start of the first
        /// deorbit-transition OrbitSegment, in the re-aimed display frame). A ride-along member in a
        /// DIFFERENT/unshifted frame (e.g. a launch-body-orbit probe) is excluded by the exact-index gate.
        ///
        /// <para>Geometry: PR #1177 shifted the parking conic EARLIER by <c>|CaptureShiftSeconds|</c> (~33 days)
        /// so it meets the early-arriving re-aimed transfer; the body-fixed deorbit-&gt;reentry-&gt;landing clip
        /// was NOT shifted (pinned at recorded <c>RecordedDeorbitUT</c>). The transfer member's destination data
        /// is the PARKING conic followed CONTIGUOUSLY by a deorbit-transition OrbitSegment (a real orbit-lower
        /// arc with a sub-surface periapsis). The recorded loop clock sweeps the parking conic up to
        /// <see cref="LoopUnit.ParkingConicEndUT"/>; PAST that point an UNCLAMPED segment lookup walks INTO the
        /// contiguous deorbit arc and draws THAT as the loiter orbit (the user sees ~1/3 of an ellipse), then
        /// past the deorbit-arc end NO OrbitSegment covers the UT and the proto retires mid-loiter, so the
        /// parking conic stops rendering until the descent fires. Inside this gap the caller HOLDS the
        /// segment-lookup sample UT at <see cref="LoopUnit.ParkingConicEndUT"/> so the lookup keeps returning the
        /// real recorded PARKING-conic segment and the proto stays alive on it (the icon keeps circling via its
        /// existing live-frame offset). The clamp applies ONLY to the segment lookup; every other read still uses
        /// the live <paramref name="loopUT"/>.</para>
        ///
        /// <para>The boundary is the SHIFTED parking-conic end, NOT <c>conicEnd = RecordedDeorbitUT +
        /// CaptureShiftSeconds</c>: that value lands on the LATER deorbit-ARC end (the last target-body segment
        /// end, also shifted), so <c>loopUT &gt; conicEnd</c> never fired during the loiter and the deorbit arc
        /// leaked. <see cref="LoopUnit.ParkingConicEndUT"/> is sourced from the destination loiter run end (the
        /// orbit-raise/lower sma step between the parking conic and the deorbit arc), a real recorded boundary,
        /// translated into the SHIFTED display frame (<c>descentRun.EndUT + CaptureShiftSeconds</c>) so it matches
        /// <c>conicEnd</c> and the re-aimed effective-segment-lookup effUT - it lands ONE segment EARLIER than
        /// <c>conicEnd</c> (the shifted parking-conic end, not the shifted deorbit-arc end).</para>
        ///
        /// <para>Returns FALSE for: a null unit set / non-member index / non-descent-trigger unit, any member that
        /// is NOT the destination transfer member (<see cref="LoopUnit.TransferMemberIndex"/>) - the owner, every
        /// ride-along, and every descent-SET member (its own trigger-gated render owns it, and it is hidden in the
        /// loiter) - NaN
        /// <see cref="LoopUnit.ParkingConicEndUT"/>, and <paramref name="loopUT"/> &lt;=
        /// <see cref="LoopUnit.ParkingConicEndUT"/> (the icon is still riding the conic - the conic renders
        /// through the unchanged segment lookup, no clamp). This predicate is a pure recorded-domain
        /// <c>loopUT &gt; parkingConicEnd</c> test and stays TRUE through Descent and Done (until the member's
        /// recorded window ends), so a caller must consult it only while the transfer member still renders:
        /// the per-frame resolver and the engine return hidden first
        /// (<see cref="ShouldHideNonDescentMemberForDescentHandoff"/>, Descent and Done), the map-presence
        /// reseed sites tear the ghost down on that hidden answer before they reach the clamp, and the create
        /// paths retire it via <see cref="IsTransferMemberDescentContinuation"/>. Pure; no Unity
        /// (xUnit-testable). Default-off at every non-opted-in call site.</para>
        /// </summary>
        internal static bool IsDescentTransferMemberInLoiterGap(
            LoopUnit unit, int i, double loopUT, long cycleIndex = -1)
        {
            // ONLY the destination transfer member (the one whose shifted parking conic exists, =
            // TransferMemberIndex) of a descent-trigger unit can be in the loiter gap. Gating on the exact index
            // (NOT "every non-descent member") excludes the owner / tree root AND every ride-along (e.g. a
            // launch-body-orbit probe whose loop clock runs in a DIFFERENT, unshifted frame and would otherwise
            // fire the clamp meaninglessly). The descent-set members are also excluded (none equals
            // TransferMemberIndex). Byte-identical-off for every non-re-aim unit (HasDescentTrigger false) and
            // every unit with the default TransferMemberIndex == -1 (matches no real index).
            if (!unit.HasDescentTrigger || i != unit.TransferMemberIndex)
                return false;

            // The window's own shifted parking-conic end (W1 landings PR A3): a faithful window
            // draws the recorded, unshifted conic. cycleIndex -1 keeps the build value.
            double parkingConicEnd = ResolveDescentParkingConicEndUT(unit, cycleIndex);
            if (double.IsNaN(loopUT) || double.IsNaN(parkingConicEnd))
                return false;

            // The boundary is the SHIFTED PARKING-conic end (the loiter run's recorded end + captureShift = the
            // deorbit point in the re-aimed display frame), NOT conicEnd = RecordedDeorbitUT + CaptureShiftSeconds
            // (the LATER shifted deorbit-arc end). loopUT here is the loop-shifted sample UT that the map-presence
            // path searches against the re-aimed (shifted) effective segments, so it is in the same SHIFTED frame
            // as ParkingConicEndUT. Past the parking conic the loop clock would otherwise walk INTO the contiguous
            // deorbit-transition OrbitSegment and draw the deorbit arc as the loiter orbit; holding the segment
            // lookup at the parking conic keeps the full parking ellipse rendered through the whole loiter.
            return loopUT > parkingConicEnd;
        }

        /// <summary>
        /// LOITER-GAP clamp convenience wrapper: resolves the owning unit from <paramref name="units"/> via
        /// <see cref="LoopUnitSet.TryGetUnitForMember"/> and delegates to
        /// <see cref="IsDescentTransferMemberInLoiterGap(LoopUnit,int,double)"/>. Returns false for a null set or
        /// a non-member index (byte-identical-off). Lets the GhostMapPresence flight/TS update callers compute the
        /// clamp decision in one line.
        /// </summary>
        internal static bool IsDescentTransferMemberInLoiterGap(
            LoopUnitSet units, int i, double loopUT, double liveUT = double.NaN)
        {
            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return false;
            return IsDescentTransferMemberInLoiterGap(
                unit, i, loopUT, ResolveDescentShiftCycleAt(unit, liveUT));
        }

        /// <summary>
        /// Loiter-gap HEAD wrap (the rogue-descent fix, step 2): for the destination transfer member
        /// (<see cref="LoopUnit.TransferMemberIndex"/>) of a re-aim descent-trigger unit, once the recorded loop
        /// clock <paramref name="head"/> has swept PAST the parking-conic end
        /// (<see cref="IsDescentTransferMemberInLoiterGap(LoopUnit,int,double)"/>), WRAP the head backward into the
        /// last recorded parking period <c>[P - Tpark, P)</c> (<c>P = <see cref="LoopUnit.ParkingConicEndUT"/></c>,
        /// <c>Tpark = <see cref="LoopUnit.LoiterPeriodSeconds"/></c>) so every head-driven render surface (the FLIGHT
        /// engine ghost + its projected map mesh, the map marker / line / polyline) keeps CIRCLING the closed parking
        /// conic through the loiter hold instead of freezing at the deorbit point (step 1) or playing the recorded
        /// deorbit -&gt; descent at the wrong time (the LIVE descent has not triggered yet). Continuous at engage
        /// (<c>head = P</c> wraps to <c>P - Tpark</c>, the same orbital point one parking revolution earlier on the
        /// closed orbit) and at wrap-around (<c>P-</c> ≡ <c>P - Tpark</c>), and stays inside the recorded parking
        /// segment. If <c>Tpark</c> is NaN or non-positive the wrap is undefined, so it falls back to the step-1
        /// fixed clamp (<c>return P</c>). Returns <paramref name="head"/> unchanged for every other member / phase /
        /// non-re-aim unit (byte-identical-off). Pure; no Unity (xUnit-testable). The map/TS resolver
        /// (<see cref="ResolveTrackingStationSampleUT"/>) calls this same helper inline (it needs the
        /// <c>renderHidden</c> out-param too) so there is ONE wrap formula; the FLIGHT engine drive-clock site calls
        /// it directly.
        /// </summary>
        internal static double ClampTransferMemberHeadToLoiterGap(
            LoopUnit unit, int i, double head, long cycleIndex = -1)
        {
            if (!IsDescentTransferMemberInLoiterGap(unit, i, head, cycleIndex))
                return head;

            double parkingConicEnd = ResolveDescentParkingConicEndUT(unit, cycleIndex);
            double tpark = unit.LoiterPeriodSeconds;

            // Tpark degenerate -> fall back to the step-1 fixed clamp (freeze at the deorbit point).
            if (double.IsNaN(tpark) || tpark <= 0.0)
                return parkingConicEnd;

            // Wrap the head backward into the last recorded parking period [P - Tpark, P) so the icon CIRCLES the
            // closed parking conic during the loiter hold instead of freezing at the deorbit point. Continuous at
            // engage (head=P -> P-Tpark, same orbital point one rev earlier) and at wrap-around (P- ≡ P-Tpark on a
            // closed orbit). Stays inside the recorded parking segment.
            double phase = (head - parkingConicEnd) % tpark; // head > P here, so phase in [0, Tpark)
            if (phase < 0.0) phase += tpark;                  // defensive (head > P makes this unreachable)
            return parkingConicEnd - tpark + phase;
        }

        /// <summary>
        /// LOITER-GAP clamp value: returns the SHIFTED <see cref="LoopUnit.ParkingConicEndUT"/> (the destination
        /// loiter run end + captureShift = the parking-conic end = the deorbit point, in the re-aimed display
        /// frame) for the resolved descent-trigger unit owning member <paramref name="i"/>, or NaN when the index
        /// is not the destination transfer member (<see cref="LoopUnit.TransferMemberIndex"/>) of a descent-trigger
        /// unit (or inputs are degenerate). Paired with
        /// <see cref="IsDescentTransferMemberInLoiterGap(LoopUnitSet,int,double)"/> so a caller can HOLD the
        /// segment-lookup sample UT at this value inside the gap, keeping the lookup on the recorded parking
        /// conic (NOT the contiguous deorbit arc, which the older <c>conicEnd</c> value let leak). Pure; no Unity
        /// (xUnit-testable).
        /// </summary>
        internal static double ResolveLoiterGapConicEndUT(
            LoopUnitSet units, int i, double liveUT = double.NaN)
        {
            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return double.NaN;
            // Gate on the exact destination transfer member (excludes owner / ride-along / descent-set members),
            // matching IsDescentTransferMemberInLoiterGap. Returns the SHIFTED ParkingConicEndUT so the held
            // lookup lands inside the shifted parking conic.
            if (!unit.HasDescentTrigger || i != unit.TransferMemberIndex)
                return double.NaN;
            return ResolveDescentParkingConicEndUT(unit, ResolveDescentShiftCycleAt(unit, liveUT));
        }

        /// <summary>
        /// LOITER-GAP LINE HOLD trigger UT (Layer B of the parking-conic render fix): the LIVE-frame UT the
        /// descent trigger fires for the descent-trigger unit owning the destination transfer member
        /// (<see cref="LoopUnit.TransferMemberIndex"/> == <paramref name="i"/>), so the caller can stamp a per-pid
        /// orbit-line hold that keeps the FULL parking ellipse drawn through the whole loiter (the seg-6 window AND
        /// the post-seg-6 gap) until the descent set takes over. Resolves the unit cycle via the SAME
        /// <see cref="DecideUnitMemberRender"/> path the resolver / engine / I1 use (one source of truth - the
        /// cycle the reseed loop is already on this frame), then the shared
        /// <see cref="Parsek.Reaim.DescentTrigger.ComputeDescentTiming"/>. Returns false / NaN for a null set, a
        /// non-member index, a non-descent-trigger unit, any member that is NOT the destination transfer member
        /// (the owner, a ride-along, or a descent-SET member), an unresolved span clock, or a degenerate (NaN)
        /// trigger - byte-identical-off everywhere the line-hold must not engage. Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static bool TryResolveLoiterGapHoldTriggerUT(
            LoopUnitSet units, int i, double liveUT, double memberStartUT, double memberEndUT,
            out double triggerUT)
        {
            triggerUT = double.NaN;
            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return false;
            // Line-hold is stamped ONLY for the destination transfer member (the same narrowed scope as the
            // segment-lookup clamp); the live trigger frame it resolves is unaffected by the recorded-frame shift,
            // but its gating must match the clamp so a ride-along never gets a spurious hold.
            if (!unit.HasDescentTrigger || i != unit.TransferMemberIndex)
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out long unitCycle, out _);
            if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                return false;

            Parsek.Reaim.DescentTrigger.ComputeDescentTiming(
                unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT, unit.RecordedDeorbitUT,
                unit.DestinationBodyRotationPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts,
                out _, out _, out triggerUT,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
            return !double.IsNaN(triggerUT);
        }

        /// <summary>
        /// OBSERVABILITY (descent render-window tracing): resolves the UNIT-level descent phase
        /// (Inert / Loiter / Descent / Done) for ANY member <paramref name="i"/> of a descent-trigger unit at
        /// the LIVE clock <paramref name="liveUT"/>, via the SAME <see cref="DecideUnitMemberRender"/> cycle path
        /// + <see cref="Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead"/> the resolver / engine use (the
        /// phase is member-agnostic, so the transfer member and any descent-set member return the same unit
        /// phase). Returns false (phase = Inert) for a non-descent-trigger unit or an unresolved span clock.
        /// Used ONLY to gate the per-frame map-scene snapshot dump to the loiter-orbit + descent-to-landing
        /// windows; never affects rendering. Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static bool TryGetDescentUnitRenderPhase(
            LoopUnit unit, int i, double liveUT, double memberStartUT, double memberEndUT,
            out Parsek.Reaim.DescentTrigger.DescentHeadPhase phase)
        {
            phase = Parsek.Reaim.DescentTrigger.DescentHeadPhase.Inert;
            if (!unit.HasDescentTrigger)
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out long unitCycle, out _);
            if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                return false;

            phase = Parsek.Reaim.DescentTrigger.ComputeDescentMemberHead(
                liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts, out _,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
            return true;
        }

        /// <summary>
        /// OBSERVABILITY convenience wrapper resolving the owning unit from <paramref name="units"/>. Returns
        /// false (phase = Inert) for a null set or a non-member index. See
        /// <see cref="TryGetDescentUnitRenderPhase(LoopUnit,int,double,double,double,out Parsek.Reaim.DescentTrigger.DescentHeadPhase)"/>.
        /// </summary>
        internal static bool TryGetDescentUnitRenderPhase(
            LoopUnitSet units, int i, double liveUT, double memberStartUT, double memberEndUT,
            out Parsek.Reaim.DescentTrigger.DescentHeadPhase phase)
        {
            phase = Parsek.Reaim.DescentTrigger.DescentHeadPhase.Inert;
            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return false;
            return TryGetDescentUnitRenderPhase(unit, i, liveUT, memberStartUT, memberEndUT, out phase);
        }

        /// <summary>
        /// Phase 6 (the descent re-stitch, <see cref="Parsek.MapRender.CrossMemberSeamStitcher"/>): resolve the
        /// span-clock CYCLE for descent-trigger unit member <paramref name="i"/> at the live clock
        /// <paramref name="liveUT"/>, via the SAME <see cref="DecideUnitMemberRender"/> path the resolver /
        /// engine use (one source of truth — the cycle the spine's
        /// <see cref="ResolveTrackingStationSampleUT"/> already resolved this frame). The cross-member stitcher
        /// needs the cycle to re-anchor the descent head; exposing this thin wrapper keeps the
        /// <see cref="DecideUnitMemberRender"/> argument list (and the span-clock arithmetic) out of the
        /// stitcher. Returns false (cycle 0) for a non-descent-trigger unit or an unresolved span clock —
        /// byte-identical-off everywhere the descent trigger does not engage. Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static bool TryResolveDescentUnitCycle(
            LoopUnit unit, int i, double liveUT, double memberStartUT, double memberEndUT,
            out long unitCycle)
        {
            unitCycle = 0;
            if (!unit.HasDescentTrigger)
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out unitCycle, out _);
            return decision != UnitMemberRenderDecision.SpanClockUnresolved;
        }

        /// <summary>
        /// C1 (flight descent icon ride): true iff committed index <paramref name="i"/> is a descent-SET member
        /// of a descent-trigger unit that is CURRENTLY rendering its own slice of the re-anchored descent clip
        /// this frame — i.e. <see cref="Parsek.Reaim.DescentTrigger.TryResolveDescentMemberHead"/> returns true
        /// (descent phase == Descent AND the shared monotone head falls inside this member's
        /// <c>[memberStartUT, memberEndUT]</c> window). The descent-set members spawn in WINDOW order
        /// (entry → touchdown → landing), which is NOT committed-index order, so the in-window descent member is
        /// usually not the flight-map chain index-tip and is wrongly skipped; this predicate names the member
        /// whose descent leg is actually drawn this frame so the icon can ride it. Resolves the unit cycle via
        /// the production <see cref="DecideUnitMemberRender"/> path (one source of truth). Returns false for a
        /// non-descent-trigger unit, a non-descent member, an unresolved span clock, or a head outside this
        /// member's slice — byte-identical off. Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static bool IsActiveDescentCarrierMember(
            LoopUnitSet units, int i, double liveUT, double memberStartUT, double memberEndUT)
        {
            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return false;
            if (!unit.HasDescentTrigger || !unit.IsDescentMember(i))
                return false;

            memberStartUT = unit.MemberStartUT(i, memberStartUT);
            memberEndUT = unit.MemberEndUT(i, memberEndUT);

            UnitMemberRenderDecision decision = DecideUnitMemberRenderAt(
                unit, liveUT, memberStartUT, memberEndUT, out _, out long unitCycle, out _);
            if (decision == UnitMemberRenderDecision.SpanClockUnresolved)
                return false;

            return Parsek.Reaim.DescentTrigger.TryResolveDescentMemberHead(
                liveUT, unitCycle, unit.PhaseAnchorForCycle(unitCycle), unit.CadenceSeconds, unit.SpanStartUT,
                unit.RecordedDeorbitUT, unit.DescentEndUT, unit.DestinationBodyRotationPeriodSeconds,
                unit.LoiterPeriodSeconds, ResolveDescentCaptureShiftSeconds(unit, unitCycle), unit.LoiterCuts,
                memberStartUT, memberEndUT, out _, out _,
                ResolveDescentSiteAlignOffsetSeconds(unit, unitCycle));
        }

        /// <summary>
        /// C1: the SINGLE committed index that should carry the flight-map descent icon this frame — the
        /// HIGHEST-index descent-set member currently rendering its slice
        /// (<see cref="IsActiveDescentCarrierMember"/>), or -1 when none does (no descent trigger, loiter, or
        /// between cycles). The highest-index tie-break matches the existing chain-tip preference and the
        /// observed render (the landing member rec 43 over the lander-clip rec 42 on their shared surface
        /// window), so exactly ONE descent icon is exempted from the chain-tip skip — no double icon across
        /// overlapping descent windows. Returns -1 (byte-identical off) for a null set / list or no descent-set
        /// member in window. Pure; no Unity (xUnit-testable).
        /// </summary>
        internal static int ResolveFlightDescentIconCarrier(
            System.Collections.Generic.IReadOnlyList<Recording> committed, double liveUT, LoopUnitSet units)
        {
            if (committed == null || units == null)
                return -1;
            int carrier = -1;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null)
                    continue;
                if (i > carrier
                    && IsActiveDescentCarrierMember(units, i, liveUT, rec.StartUT, rec.EndUT))
                    carrier = i;
            }
            return carrier;
        }

        /// <summary>
        /// The same choice within one ship: true when row <paramref name="index"/> is the highest member of
        /// its own unit that renders its descent slice now. Several ships of one flight can be on their way
        /// down at once and each needs its own icon, which the one index of
        /// <see cref="ResolveFlightDescentIconCarrier"/> cannot name. Pure.
        /// </summary>
        internal static bool IsDescentIconCarrierOfItsShip(
            IReadOnlyList<Recording> rows, int index, double liveUT, LoopUnitSet units)
        {
            if (rows == null || units == null || index < 0 || index >= rows.Count || rows[index] == null
                || !units.TryGetUnitForMember(index, out LoopUnit unit)
                || !IsActiveDescentCarrierMember(units, index, liveUT, rows[index].StartUT, rows[index].EndUT))
                return false;
            foreach (int member in unit.MemberIndices)
            {
                if (member > index && member < rows.Count && rows[member] != null
                    && IsActiveDescentCarrierMember(
                        units, member, liveUT, rows[member].StartUT, rows[member].EndUT))
                    return false;
            }
            return true;
        }

        /// <summary>The render outcome for the BOUNDARY-OVERLAP secondary of one member on a given frame.</summary>
        internal enum BoundaryOverlapSecondaryDecision
        {
            /// <summary>No live boundary-overlap secondary this frame (not engaged / outside the borrow window / not a member).</summary>
            NoSecondary,
            /// <summary>The boundary-overlap secondary is live AND in this member's own window — render it at <c>SecondaryLoopUT</c>.</summary>
            Render,
            /// <summary>The boundary-overlap secondary is live but OUTSIDE this member's window — hide the secondary for this member.</summary>
            HiddenOutsideWindow,
        }

        /// <summary>
        /// Dual-clock Tracking-Station / map-presence sample frame: the PRIMARY sample UT
        /// (<see cref="ResolveTrackingStationSampleUT"/>, byte-identical) PLUS the optional boundary-overlap
        /// secondary (docs/dev/plan-launch-boundary-overlap.md 2.5). Used by the map-presence boundary-secondary
        /// branch and the polyline second head; <see cref="ResolveTrackingStationSampleUT"/> stays the primary-only
        /// wrapper so non-dual callers are byte-identical.
        ///
        /// Returns the primary sample UT (clamped to the member window) and sets <paramref name="primaryHidden"/> the
        /// same way the wrapper does. <paramref name="hasSecondary"/> is true with <paramref name="secondaryUT"/>
        /// populated only when this member also carries a live boundary-overlap secondary in its own window. A
        /// non-member index returns the live UT with no secondary. Pure: no logging.
        /// </summary>
        internal static double ResolveTrackingStationSampleFrame(
            int i, double memberStartUT, double memberEndUT, double liveUT,
            LoopUnitSet units, out bool primaryHidden,
            out bool hasSecondary, out double secondaryUT, out long secondaryCycleIndex)
        {
            primaryHidden = false;
            hasSecondary = false;
            secondaryUT = liveUT;
            secondaryCycleIndex = 0;

            double primaryUT = ResolveTrackingStationSampleUT(i, memberStartUT, memberEndUT, liveUT, units, out primaryHidden);

            if (units == null || !units.TryGetUnitForMember(i, out LoopUnit unit))
                return primaryUT;

            // Descent trigger R6: a descent-set member is governed ENTIRELY by the re-anchored primary head; it
            // must NOT also emit a boundary-overlap SECONDARY (the secondary path does not descent-remap, so it
            // would draw the body-fixed clip at the raw loop UT = the wrong rotation again). Suppress it.
            if (unit.HasDescentTrigger && unit.IsDescentMember(i))
                return primaryUT;

            double trimmedStart = unit.MemberStartUT(i, memberStartUT);
            double trimmedEnd = unit.MemberEndUT(i, memberEndUT);

            BoundaryOverlapSecondaryDecision secDecision = DecideUnitSecondaryRenderAt(
                unit, liveUT, trimmedStart, trimmedEnd, out double secLoopUT, out long secCycle);

            if (secDecision == BoundaryOverlapSecondaryDecision.Render)
            {
                hasSecondary = true;
                secondaryUT = secLoopUT;
                secondaryCycleIndex = secCycle;
            }

            return primaryUT;
        }

        /// <summary>
        /// Edge 9 branch predicate for <c>GhostPlaybackEngine.TryUpdateLoopSyncedDebris</c>: returns
        /// true when a loop-synced debris's parent (<paramref name="parentIdx"/>) is itself a
        /// chain-loop unit member, in which case the debris must source the unit's SHARED span clock
        /// (resolving the owner unit via <paramref name="resolvedUnit"/>) instead of the parent's own
        /// per-recording loop clock — a unit member's standalone loop clock never sweeps into a
        /// sibling's window, so it is the wrong phase for the debris. Returns false (and the engine
        /// keeps the existing per-recording loop-clock path) when the parent is not a unit member or
        /// the set is empty. Pure: the GameObject render decision downstream is verified in-game (P8).
        /// </summary>
        internal static bool ShouldSourceDebrisFromUnitSpan(
            int parentIdx, LoopUnitSet units, out LoopUnit resolvedUnit)
        {
            resolvedUnit = default;
            if (units == null || parentIdx < 0)
                return false;
            return units.TryGetUnitForMember(parentIdx, out resolvedUnit);
        }

        /// <summary>
        /// Whether a loop-unit member is the SAME vessel as the watched member, for the
        /// watch-camera tiers below. Identity first: when both launch guids are known they
        /// decide alone (a renamed leg of the watched vessel still matches; a same-named leg of
        /// another vessel never does). Only when a guid is unknown on either side does the
        /// legacy name equality decide. Nothing watched (<paramref name="watchedName"/> and
        /// <paramref name="watchedGuid"/> both empty) never matches. Pure; unit-tested.
        /// </summary>
        internal static bool IsSameWatchedVessel(
            string watchedGuid, string watchedName, string memberGuid, string memberName)
        {
            string w = VesselLaunchIdentity.NormalizeGuid(watchedGuid);
            string m = VesselLaunchIdentity.NormalizeGuid(memberGuid);
            if (w != null && m != null)
                return string.Equals(w, m, StringComparison.OrdinalIgnoreCase);
            return !string.IsNullOrEmpty(watchedName)
                && string.Equals(memberName, watchedName, StringComparison.Ordinal);
        }

        /// <summary>
        /// Two-tier comparison used when scanning a unit's members to pick the live CAMERA member
        /// for a watch handoff. A member that is the WATCHED member's vessel
        /// (<see cref="IsSameWatchedVessel"/>: launch guid, legacy name fallback) - the continuing
        /// through-line - always beats a non-match; within a tier, the newest segment
        /// (highest StartUT) wins. Returns true when the candidate should replace the current best.
        ///
        /// This keeps the camera on the craft the player is watching across a structural fork where a
        /// piece peels off at the same UT the parent vessel continues (e.g. a crew EVA: the
        /// continuing pod and the EVA kerbal share the same StartUT, so a plain highest-StartUT pick
        /// would tie and could grab the kerbal). The caller seeds the scan with
        /// currentMatchesWatched=false and currentStartUT=NegativeInfinity, so the first in-window
        /// member always wins. When nothing is watched the caller passes matchesWatched=false for
        /// every member, degrading this to a pure highest-StartUT pick. Pure; unit-tested.
        /// </summary>
        internal static bool IsBetterUnitCameraLiveMember(
            bool candidateMatchesWatched, double candidateStartUT,
            bool currentMatchesWatched, double currentStartUT)
        {
            if (candidateMatchesWatched != currentMatchesWatched)
                return candidateMatchesWatched;
            return candidateStartUT >= currentStartUT;
        }

        /// <summary>
        /// Gates the unit-handoff retarget so the camera only follows a SAME-VESSEL continuation of
        /// the through-line the player is watching. Returns <paramref name="liveMemberIdx"/> when the
        /// chosen live member is the watched vessel (a continuation, e.g. launch stage ->
        /// upper stage of the same craft), and -1 otherwise. A -1 result tells
        /// <see cref="ShouldRetargetWatchOnUnitHandoff"/> there is no member to hand off to, so the
        /// watch stays on the ending member and its own terminal end (explosion hold -> return to
        /// anchor) takes over instead of the camera jumping onto a different-vessel sibling (a kerbal
        /// who went EVA, a separated booster) at the moment of impact. Pure; unit-tested.
        /// </summary>
        internal static int ResolveUnitHandoffRetargetMember(int liveMemberIdx, bool liveMatchesWatched)
            => liveMatchesWatched ? liveMemberIdx : -1;

        /// <summary>
        /// Edge 10 decision: should the engine fire a unit-handoff camera retarget this frame?
        /// Under the shared-clock concurrent model there is no single "selected" member - every
        /// member renders when the clock is in its own window. The camera follows ONE watched
        /// member; when the shared clock leaves that member's window it stops rendering, so the
        /// camera must move to a member that IS still rendering this frame. Returns true ONLY when
        /// (a) the watched index is a member of <paramref name="unit"/> (the camera is following this
        /// unit), AND (b) the watched member was rendering last frame
        /// (<paramref name="watchedWasRendering"/>) but is NOT rendering this frame
        /// (<paramref name="watchedIsRendering"/> == false), AND (c) there is a different live member
        /// to retarget to (<paramref name="newLiveMemberIndex"/> &gt;= 0). When this returns true the
        /// engine fires <c>CameraActionType.UnitHandoffRetarget</c> carrying
        /// <paramref name="newLiveMemberIndex"/> and the host transfers the camera. Pure; the
        /// FlightCamera transfer itself is verified in-game. Returns false while the watched member
        /// is still rendering (steady state), and when no live member exists (the inter-cycle wait /
        /// a gap), so the camera holds its current anchor rather than yanking to nothing.
        /// </summary>
        internal static bool ShouldRetargetWatchOnUnitHandoff(
            int watchedIndex, bool watchedWasRendering, bool watchedIsRendering,
            int newLiveMemberIndex, LoopUnit unit)
        {
            if (watchedIndex < 0)
                return false;
            // The camera must be following a member of THIS unit.
            bool watchingThisUnit = false;
            int[] members = unit.MemberIndices;
            if (members != null)
            {
                for (int m = 0; m < members.Length; m++)
                {
                    if (members[m] == watchedIndex)
                    {
                        watchingThisUnit = true;
                        break;
                    }
                }
            }
            if (!watchingThisUnit)
                return false;
            // Only fire on the transition from "watched member rendering" to "watched member no
            // longer rendering" (its window just ended), and only when there is a real different
            // live member to move to. Steady state (still rendering) and "nothing live" hold.
            if (!watchedWasRendering || watchedIsRendering)
                return false;
            if (newLiveMemberIndex < 0 || newLiveMemberIndex == watchedIndex)
                return false;
            return true;
        }

        /// <summary>
        /// The live UT at which <paramref name="unit"/>'s span clock first reaches the recorded
        /// <paramref name="targetLoopUT"/> in the cycle it plays at <paramref name="currentUT"/>:
        /// the inverse of <see cref="TryComputeSpanLoopUT"/>, holds and loiter cuts included. A
        /// hold between now and the target (the launch hold's SOI-exit repay, an arrival hold)
        /// keeps the clock still while live time runs, so the target arrives later than
        /// <c>currentUT + (target - loopUT)</c> by whatever of the hold is left; the seam-endpoint
        /// census reads the destination at the instant this returns (MapRenderProbe).
        /// Returns false when the clock is unresolved at <paramref name="currentUT"/>, the unit has
        /// a relaunch schedule (no uniform cycle to search), or the target is not reached before
        /// the cycle ends. When the clock is already at or past the target, liveUT = currentUT.
        /// Pure apart from the clock's own rate-limited launch-advance line, which this search
        /// silences (it asks the clock about instants nobody draws). Bisection to 1 ms.
        /// </summary>
        internal static bool TryResolveLiveUTAtLoopUT(
            in LoopUnit unit, double currentUT, double targetLoopUT, out double liveUT)
        {
            liveUT = double.NaN;
            if (unit.Launches.IsListed
                || double.IsNaN(currentUT) || double.IsInfinity(currentUT)
                || double.IsNaN(targetLoopUT) || double.IsInfinity(targetLoopUT))
                return false;
            using (ParsekLog.SuppressScope())
            {
                if (!TryComputeUnitLoopUT(unit, currentUT, out double loopNow, out long cycleNow))
                    return false;
                if (loopNow >= targetLoopUT)
                {
                    liveUT = currentUT;
                    return true;
                }
                double cycle = Math.Max(unit.CadenceSeconds, LoopTiming.MinCycleDuration);
                double lo = currentUT;
                // First guess: the clock runs 1:1 from here (exact when no hold lies before the
                // target, early by the hold left otherwise). Double the step until it is reached.
                double step = Math.Max(targetLoopUT - loopNow, 1e-3);
                double hi = lo + step;
                while (!ReachedLoopUT(unit, hi, targetLoopUT, cycleNow))
                {
                    if (hi - currentUT > cycle)
                        return false;
                    lo = hi;
                    step *= 2.0;
                    hi = currentUT + step;
                }
                for (int i = 0; i < 80 && hi - lo > 1e-3; i++)
                {
                    double mid = lo + (hi - lo) * 0.5;
                    if (ReachedLoopUT(unit, mid, targetLoopUT, cycleNow))
                        hi = mid;
                    else
                        lo = mid;
                }
                if (!TryComputeUnitLoopUT(unit, hi, out double loopAtHi, out long cycleAtHi)
                    || cycleAtHi != cycleNow || loopAtHi < targetLoopUT - 1.0)
                    return false;
                liveUT = hi;
                return true;
            }
        }

        /// <summary>When launch <paramref name="launch"/> of <paramref name="unit"/> plays recorded time
        /// <paramref name="loopUT"/>, whether or not it is in the air now: its waits and cuts included, and 1:1 past the end of
        /// the timing. False when it has no launch, or never plays that time. To 1 ms. Pure.</summary>
        internal static bool TryResolveLiveUTOfLaunch(in LoopUnit unit, long launch, double loopUT, out double liveUT)
        {
            if (!TryComputeCycleSpanEndLiveUT(unit, launch, out liveUT))
                return false;
            if (loopUT >= unit.SpanEndUT)
            {
                liveUT += loopUT - unit.SpanEndUT;
                return true;
            }
            double lo = unit.Launches.LaunchUT(launch), hi = liveUT;
            using (ParsekLog.SuppressScope())
            {
                if (double.IsNaN(lo) || !(loopUT >= unit.SpanStartUT) || !(hi > lo))
                    return false;
                for (int i = 0; i < 80 && hi - lo > 1e-3; i++)
                {
                    double mid = lo + (hi - lo) * 0.5;
                    if (ReachedLoopUT(unit, mid, loopUT, launch))
                        hi = mid;
                    else
                        lo = mid;
                }
            }
            liveUT = hi;
            return true;
        }

        // The search predicate of TryResolveLiveUTAtLoopUT: monotone in live time inside one cycle
        // (the clock never runs backwards there; a later cycle counts as reached). A moon launch's wait
        // goes round one recorded revolution again and again, so there it is monotone only for a target
        // after that revolution, which is where every sphere-of-influence change is.
        private static bool ReachedLoopUT(in LoopUnit unit, double ut, double targetLoopUT, long cycle)
        {
            if (!TryComputeUnitLoopUT(unit, ut, out double loopUT, out long c))
                return false;
            // The run before is still on its way when a launch leaves early: near its end, it has not reached anything.
            return c > cycle || (c == cycle && loopUT >= targetLoopUT);
        }

        /// <summary>
        /// Self-healing edge for the unit-handoff retarget: decides what value the engine should
        /// store for the "watched member was rendering" edge of its per-unit transition state after
        /// it fired (or considered firing) a <c>UnitHandoffRetarget</c> this frame.
        ///
        /// The host transfer can DEFER when the target member's ghost is still being built
        /// (unit-member respawns are time-sliced over several frames). If the engine advanced its
        /// edge unconditionally, the steady-state early-return would suppress any re-fire for the
        /// rest of the cycle and the camera would stay stranded on the now-hidden old member. To make
        /// the retarget retry every frame until it lands, the engine must PRESERVE the
        /// rendering-edge (return <c>true</c>) while the retarget fired but the watch camera has not
        /// yet moved to <paramref name="newLiveMemberIndex"/> (detected via
        /// <paramref name="watchedIndex"/>, which is the live watched index the engine reads each
        /// frame). Once the transfer lands (<paramref name="watchedIndex"/> ==
        /// <paramref name="newLiveMemberIndex"/>) or the retarget did not fire this frame, the real
        /// <paramref name="watchedIsRendering"/> value is stored and re-firing stops.
        ///
        /// Returns the value to store for the edge. Pure; no infinite re-fire because the stored
        /// <c>true</c> only persists while <paramref name="watchedIndex"/> still lags
        /// <paramref name="newLiveMemberIndex"/>.
        /// </summary>
        internal static bool ResolveUnitHandoffStoredRenderingEdge(
            bool retargetFired, int watchedIndex, int newLiveMemberIndex, bool watchedIsRendering)
        {
            if (retargetFired && watchedIndex != newLiveMemberIndex)
                return true; // transfer pending (target ghost not spawned yet) -> re-fire next frame
            return watchedIsRendering;
        }
    }
}
