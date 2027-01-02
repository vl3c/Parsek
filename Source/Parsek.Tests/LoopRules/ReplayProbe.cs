using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Parsek.Reaim;
using UnityEngine;

namespace Parsek.Tests.LoopRules
{
    /// <summary>One ghost of a loop unit at a live instant.</summary>
    internal struct ProbeGhost
    {
        /// <summary>The committed index and the copy (launch) it belongs to.</summary>
        internal int Member;
        internal long Cycle;
        /// <summary>The recorded time it is drawn at.</summary>
        internal double ReplayUT;
        /// <summary>Whose sphere it was recorded in at that time.</summary>
        internal string Body;
        /// <summary>Where it is, relative to the Sun (<see cref="LoopWorld"/>'s frame). Read only when <see cref="Reason"/>
        /// is null.</summary>
        internal Vector3d Pos;
        /// <summary>Why it has no place: never a guess.</summary>
        internal string Reason;
        internal StationApproachStretch Approach;
        /// <summary>The live station it is drawn beside, 0 when on its own place: then only its distance from the station is
        /// known, not the side it is on (<see cref="ReplayProbe.StationAttitude"/>).</summary>
        internal uint Beside;
        /// <summary>How far from the live station it is drawn by that station alone, m: its recorded distance, less while it still
        /// comes over from its own path. A station turned another way moves it by up to twice that.</summary>
        internal double BySide;
        /// <summary>How far from the live station its own path alone still draws it while it comes over, m; 0 once it is there.</summary>
        internal double ByOwnPath;
        /// <summary>The docking ship after its dock, held on the live station while the docked recording is hidden for it
        /// (<c>GhostPlaybackLogic.TryGetStationDockedHold</c>): <see cref="ReplayUT"/> stands at the dock.</summary>
        internal bool Held;
        /// <summary>The early next copy a unit draws beside the running one.</summary>
        internal bool NextCopy;

        internal bool Placed => Reason == null;
    }

    /// <summary>
    /// What a loop unit shows at a live time: which members, at which recorded time, in which copy, and where. It holds
    /// no rule of its own; every answer is a product function's, asked in the order the scene asks them.
    ///
    /// <para><b>Flight scene</b> (<see cref="Flight"/>), <c>GhostPlaybackEngine.UpdateUnitMemberPlayback</c>:
    /// <c>GhostPlaybackLogic.DecideUnitMemberRender</c> is the clock and the member's window;
    /// <c>ApplyDescentMemberRenderOverride</c>, <c>ApplyDescentHandoffHide</c> and
    /// <c>ClampTransferMemberHeadToLoiterGap</c> the landing trigger; <c>DecideUnitMemberBoundarySecondary</c> the early
    /// next copy; <c>IsStartStationPieceHiddenByCircling</c>, <c>ResolveStationApproachFrame</c> and
    /// <c>IsAfterDockMemberHiddenByStation</c> the live station's part, <c>TryGetStationDockedHold</c> the docked ship on it;
    /// <c>ResolveGhostActivationStartUT</c> hides a member before its first own sample; <c>ParsekFlightPlaybackHost.SelectReaimCopyTrajectory</c>
    /// the window's own re-aimed trajectory; <c>StampLoopTurnBack</c>, <c>ComputeScheduledBodyFixedShiftSeconds</c>,
    /// <c>ResolveLaunchCutShiftSeconds</c> and <c>ResolveCarrierStartStationPhase</c> the stamps. The place is
    /// <c>ParsekFlightGhostPositioner.TryResolvePlaybackWorldPosition</c>, which the far watch, the zone distance and the
    /// near-ghost rule read (added laps and circling included), blended onto the live station by
    /// <c>LoopStationAnchor.ResolveLiveAnchoredPose</c> / <c>BlendPosition</c> as
    /// <c>ApplyStationApproachBlendCore</c> does. The engine method itself needs live GameObjects, so
    /// <c>ReplayProbeTests</c> holds this order to its source.</para>
    ///
    /// <para><b>Map, Tracking Station</b> (<see cref="Map"/>): <c>ResolveTrackingStationSampleUT</c> is the whole clock;
    /// on an orbit the icon rides <c>GhostMapPresence.ResolveEffectiveMapOrbitSegments</c> +
    /// <c>FindOrbitSegmentForMapDisplay</c>, turned by <c>TurnMapTailSegment</c>; elsewhere the marker is
    /// <c>ParsekFlightMapMarkers.TryResolveOverlapInstanceHead</c>.</para>
    ///
    /// <para>Copies that overlap (<c>UnitMemberOverlaps</c>) run <c>UpdateOverlapPlayback</c>'s clock, each its own.</para>
    ///
    /// <para>Not reached without a running game: the attitude of the live station, a Unity transform. It is taken as
    /// <see cref="StationAttitude"/>, which decides on which side of the station the recorded offset stands, never how
    /// far from it. Not modelled: a dropped stage that falls on after its unit has moved on (<c>MemberHasLoopFall</c>).</para>
    /// </summary>
    internal sealed class ReplayProbe
    {
        internal const string Unplaced = "the positioner refused";
        private const string NoPlaceAsked = "no place was asked for";

        private readonly LoopWorld world;
        private readonly GhostPlaybackLogic.LoopUnitSet units;
        // The ship last asked about: the ships that part from a flight each have a unit of their own.
        private GhostPlaybackLogic.LoopUnit unit;
        private readonly List<Recording> committed;
        private readonly List<IPlaybackTrajectory> recorded;
        private readonly LoopTurnBackBodiesCache turnBodies = new LoopTurnBackBodiesCache();
        private readonly LoopTurnBackBodiesCache mapTurnBodies = new LoopTurnBackBodiesCache();
        private readonly ParsekFlightGhostPositioner positioner;
        private readonly ParsekFlightPlaybackLane lane;
        private readonly GhostMapPlacementResolver marker;

        internal Quaternion StationAttitude;

        internal ReplayProbe(LoopFlight flight) : this(flight.World, flight.Units, flight.Committed) => planted = flight.Planted;

        private readonly Func<ProbeGhost, double, ProbeGhost?> planted;

        /// <param name="ship">Which of several units it draws; null for the only one.</param>
        internal ReplayProbe(LoopWorld world, GhostPlaybackLogic.LoopUnitSet units, List<Recording> committed, GhostPlaybackLogic.LoopUnit? ship = null)
        {
            this.world = world;
            StationAttitude = world.StationAttitude;
            this.units = units;
            this.committed = committed = DrawnRows(units, committed);
            oneShip = ship != null;
            main = unit = ship ?? units.UnitsByOwner.Values.Single(u => u.FlightOwnerIndex == u.OwnerIndex);
            recorded = committed.Cast<IPlaybackTrajectory>().ToList();
            positioner = NewPositioner(units, out lane);
            marker = new GhostMapPlacementResolver("GhostMap", "Map marker", "replay-probe-", null, n => world.Has(n) ? world[n] : null);
            GhostMapPresence.NoteMapLoopUnits(units);
        }

        /// <summary>A probe that knows no loop: only <see cref="Recorded"/> answers.</summary>
        internal static ReplayProbe OfRecordings(LoopWorld world, List<Recording> committed) => new ReplayProbe(world, committed);

        private ReplayProbe(LoopWorld world, List<Recording> committed)
        {
            this.world = world;
            StationAttitude = world.StationAttitude;
            this.committed = committed;
            units = GhostPlaybackLogic.LoopUnitSet.Empty;
            recorded = committed.Cast<IPlaybackTrajectory>().ToList();
            positioner = NewPositioner(units, out lane);
        }

        // The rows the scenes draw (PlaybackRows.ShowTails).
        private static List<Recording> DrawnRows(GhostPlaybackLogic.LoopUnitSet units, List<Recording> committed)
        {
            Dictionary<int, Recording> tails = LoopTails.RowsOf(units, committed);
            PlaybackRows.ShowTails(tails);
            return tails == null ? committed : committed.Select((r, i) => tails.TryGetValue(i, out Recording tail) ? tail : r).ToList();
        }

        /// <summary>The flight scene's positioner over an empty host and the player's own playback lane.</summary>
        internal static ParsekFlightGhostPositioner NewPositioner(GhostPlaybackLogic.LoopUnitSet units, out ParsekFlightPlaybackLane lane)
        {
            ParsekFlight host = StateVectorOrbitUpdateCharacterizationTests.Alive(
                (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight)));
            lane = new ParsekFlightPlaybackLane(null, null, RecordingPlaybackCatalog.Own) { cachedLoopUnits = units };
            return new ParsekFlightGhostPositioner(host, lane);
        }

        private readonly GhostPlaybackLogic.LoopUnit main;

        internal GhostPlaybackLogic.LoopUnit Unit => main;

        private readonly bool oneShip;

        // The rows of one ship of several are counted from its own first, and only its own unit knows them.
        private void Turn(int member) => unit = oneShip ? main : units.TryGetUnitForMember(member, out GhostPlaybackLogic.LoopUnit of)
            || units.TryGetUnitForMember(committed[member].LoopSyncParentIdx, out of) ? of : main;

        /// <summary>Every ghost the flight scene draws of the unit at <paramref name="live"/>.</summary>
        internal List<ProbeGhost> Flight(double live)
        {
            var shown = new List<ProbeGhost>();
            foreach (int i in oneShip ? main.MemberIndices : units.UnitsByOwner.Values.SelectMany(u => u.MemberIndices))
                Member(i, live, shown);
            return shown;
        }

        /// <summary>The same ghosts as <see cref="Member"/>'s, with a place only for the copies of one launch, or for none
        /// (null). The places are nearly the whole cost of a probe, and most instants of an audit only look for where the clock
        /// turns.</summary>
        internal void Member(int i, double live, List<ProbeGhost> shown, long? placeOnly)
        {
            this.placeOnly = placeOnly;
            placeAll = false;
            try
            {
                Member(i, live, shown);
            }
            finally
            {
                placeAll = true;
            }
        }

        private bool placeAll = true;
        private long? placeOnly;

        private bool Asked(long cycle) => placeAll || placeOnly == cycle;

        private static ProbeGhost Unasked(int i, double ut, long cycle)
            => new ProbeGhost { Member = i, Cycle = cycle, ReplayUT = ut, Reason = NoPlaceAsked };

        // A member's window and its first own sample: worked out from all its sections, and the same at every instant.
        private (double Start, double End, double FirstOwnSample) TimesOf(int i)
        {
            if (!memberTimes.TryGetValue(i, out (double, double, double) times))
                memberTimes[i] = times = (unit.MemberStartUT(i, committed[i].StartUT), unit.MemberEndUT(i, committed[i].EndUT),
                    GhostPlaybackEngine.ResolveGhostActivationStartUT(recorded[i]));
            return times;
        }

        private readonly Dictionary<int, (double, double, double)> memberTimes = new Dictionary<int, (double, double, double)>();

        /// <summary>Whether a ship is looked for past the timing of its flight too, on the predicted ending of its recording:
        /// in the wait for the next launch and beside later ones. Off, a launch is over for the tables where nobody recorded any
        /// more of it.</summary>
        internal bool FollowsPredictedEndings;

        /// <summary>One member's ghosts: none, the running copy, the early next one, or both.</summary>
        internal void Member(int i, double live, List<ProbeGhost> shown)
        {
            int had = shown.Count;
            Drawn(i, live, shown);
            if (planted == null)
                return;
            List<ProbeGhost> seen = shown.Skip(had).Select(g => planted(g, live)).Where(g => g.HasValue).Select(g => g.Value).ToList();
            shown.RemoveRange(had, shown.Count - had);
            shown.AddRange(seen);
        }

        private void Drawn(int i, double live, List<ProbeGhost> shown)
        {
            Turn(i);
            (double start, double end, double firstOwnSample) = TimesOf(i);
            if (GhostPlaybackLogic.UnitMemberOverlaps(unit))
            {
                Overlapping(i, live, start, end, shown);
                return;
            }
            var decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(
                unit, live, start, end, out double loopUT, out long cycle, out _);
            if (decision == GhostPlaybackLogic.UnitMemberRenderDecision.SpanClockUnresolved)
                return;

            const GhostPlaybackLogic.UnitMemberRenderDecision Render = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
            // GhostPlaybackEngine.UpdateNonUniformFall, for a ship that waits for the others of its flight.
            bool stays = GhostPlaybackLogic.StaysAfterTheSpan(unit, i);
            if (stays || FollowsPredictedEndings)
                GhostPlaybackLogic.TryExtendRenderIntoFall(unit, i, live, start, end, cycle, ref decision, ref loopUT);
            if (FollowsPredictedEndings && !stays && !unit.LaunchHoldEngaged && GhostPlaybackLogic.MemberHasLoopFall(unit, end)
                && !GhostPlaybackLogic.IsDescentDrivenMember(unit, i))
                for (long c = Math.Max(0, GhostPlaybackLogic.OldestDrawnFallCycle(cycle)); c < cycle; c++)
                    if (GhostPlaybackLogic.TryComputeFallLoopUT(unit, c, live, out double fallUT) && fallUT >= start && fallUT <= end)
                        shown.Add(CopyOf(i, live, fallUT, c));
            var ctx = new FrameContext { currentUT = live };
            bool descent = unit.HasDescentTrigger && unit.IsDescentMember(i);
            if (descent)
                GhostPlaybackEngine.ApplyDescentMemberRenderOverride(i, unit, ctx, cycle, start, end, ref loopUT, ref decision);
            bool handoff = false, landed = false;
            if (!descent && decision == Render && unit.HasDescentTrigger)
                GhostPlaybackEngine.ApplyDescentHandoffHide(i, unit, ctx, cycle, loopUT, ref decision, ref handoff, ref landed);
            if (!descent && decision == Render)
                loopUT = GhostPlaybackLogic.ClampTransferMemberHeadToLoiterGap(unit, i, loopUT, cycle);

            if (GhostPlaybackEngine.DecideUnitMemberBoundarySecondary(unit, live, start, end, descent, out double nextUT, out long nextCycle)
                == GhostPlaybackLogic.BoundaryOverlapSecondaryDecision.Render)
                shown.Add(NextCopy(i, live, nextUT, nextCycle));

            LoopStationApproachFrame approach = BeforeHide(i, live, ref loopUT, ref decision, out bool held);
            if (decision == Render && GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, i, live, loopUT, recorded,
                    GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting, isDrawnNow: false, isSkipped: null, isDrawn: null))
                return;
            if (decision != Render || loopUT < firstOwnSample)
                return;
            ProbeGhost g = Running(i, live, loopUT, cycle, descent, approach);
            g.Held = held;
            shown.Add(g);
        }

        /// <summary>A dropped stage of the unit, on the clock of the member it fell from
        /// (<c>GhostPlaybackEngine.TryUpdateLoopSyncedDebris</c>, one copy at a time). Nothing while it is not drawn.</summary>
        internal void DroppedStage(int i, double live, List<ProbeGhost> shown)
        {
            Recording rec = committed[i];
            int parent = rec.LoopSyncParentIdx;
            Turn(i);
            if (!unit.MemberIndices.Contains(parent))
                return;
            // Past the end of the flight a predicted fall plays on until the next launch.
            IPlaybackTrajectory drawn = Trajectory(i, live, GhostPlaybackLogic.PrimaryCopyCycle);
            if (!GhostPlaybackEngine.TryComputeRiderSpanClock(unit, i, drawn, live, GhostPlaybackLogic.DebrisHasLoopFall(unit, drawn),
                    out double loopUT, out long cycle, out bool waits, out bool falls, out _)
                || (waits && !falls) || !(loopUT >= rec.StartUT && loopUT <= rec.EndUT))
                return;
            shown.Add(Place(i, live, loopUT, cycle, GhostPlaybackLogic.PrimaryCopyCycle,
                GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(parent, live, loopUT, units, i),
                unit.TakesLaunchCut ? unit.LaunchCutForCycle(cycle)?.ForIndex(i) : null, default(StartStationPhase)));
        }

        // GhostPlaybackEngine.UpdateUnitMemberSelfOverlap and UpdateOverlapPlayback: a mission launched again before it is
        // over, every copy on its own clock and ended at its own end.
        private void Overlapping(int i, double live, double start, double end, List<ProbeGhost> shown)
        {
            double duration = end - start;
            double schedule = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(unit.PhaseAnchorUT, unit.SpanStartUT, start);
            if (duration <= 0 || live < schedule)
                return;
            double cadence = OverlapCadence(duration);
            GhostPlaybackLogic.GetActiveCycles(live, schedule, schedule + duration, cadence,
                GhostPlayback.MaxOverlapGhostsPerRecording, out long first, out long last);
            for (long c = first; c <= last; c++)
                if (!GhostPlaybackLogic.HasOverlapCopyEnded(live, c, schedule, cadence, duration))
                    shown.Add(Place(i, live, GhostPlaybackLogic.ComputeOverlapCyclePlaybackUT(live, schedule, start, duration, cadence, c),
                        c, c, 0.0, null, default(StartStationPhase)));
        }

        private double OverlapCadence(double duration)
            => Math.Max(GhostPlaybackLogic.ResolveOverlapCadence(unit.OverlapCadenceSeconds, duration, false), LoopTiming.MinCycleDuration);

        /// <summary>Whether a ghost whose recorded time stands still goes round an orbit meanwhile.</summary>
        internal bool Circling(int i, double live, double ut)
            => GhostPlaybackLogic.TryGetCirclingOrbit(i, committed[i], live, ut, units, out _);

        // GhostPlaybackEngine.ApplyStationApproachBeforeHide, less its logs and its per-carrier runtime.
        private LoopStationApproachFrame BeforeHide(
            int i, double live, ref double loopUT, ref GhostPlaybackLogic.UnitMemberRenderDecision decision, out bool held)
        {
            LoopStationApproachPlan docked = null;
            held = decision == GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow
                && GhostPlaybackLogic.TryGetStationDockedHold(unit, i, live, loopUT,
                    GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting, out docked);
            if (held)
            {
                GhostPlaybackLogic.TryGetStationLeftover(unit, docked, live, out _, out double leftover);
                decision = GhostPlaybackLogic.UnitMemberRenderDecision.Render;
                loopUT = GhostPlaybackLogic.DockedHoldUT(unit, i, docked, live, loopUT);
                return GhostPlaybackLogic.DockedHoldFrame(docked, leftover, loopUT);
            }
            var none = new LoopStationApproachFrame { Stretch = StationApproachStretch.None, PositionUT = loopUT, SectionIndex = -1, LastSectionIndex = -1 };
            if (decision != GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                return none;
            const GhostPlaybackLogic.UnitMemberRenderDecision Hidden = GhostPlaybackLogic.UnitMemberRenderDecision.HiddenOutsideWindow;
            if (GhostPlaybackLogic.IsStartStationPieceHiddenByCircling(unit, i, live, loopUT))
            {
                decision = Hidden;
                return none;
            }
            IStationApproachLiveQuery stations = GhostPlaybackLogic.StationApproachLiveQueryOverrideForTesting;
            LoopStationApproachPlan plan = unit.StationApproach == null ? null : unit.StationApproachOf(i);
            if (plan != null)
            {
                LoopStationApproachFrame frame = GhostPlaybackEngine.ResolveStationApproachFrame(unit, i, live, loopUT);
                if (frame.Stretch == StationApproachStretch.Docked && stations.IsStationLive(plan, live))
                    decision = Hidden;
                return frame;
            }
            if (unit.StationApproach != null
                && GhostPlaybackLogic.IsAfterDockMemberHiddenByStation(
                    GhostPlaybackLogic.FindAfterDockApproach(unit, i, live, loopUT), i, live, stations))
                decision = Hidden;
            if (GhostPlaybackLogic.IsStationTailHidden(unit, i, live, loopUT, stations, out _))
                decision = Hidden;
            return none;
        }

        // The running copy, steps (4a') to (6) of the engine's method.
        private ProbeGhost Running(int i, double live, double loopUT, long cycle, bool descent, LoopStationApproachFrame approach)
        {
            if (!Asked(cycle))
                return Unasked(i, approach.IsActive ? approach.PositionUT : loopUT, cycle);
            double shift = 0.0;
            LaunchCutClock cut = null;
            if (!descent && !unit.TakesLaunchCut)
                shift = unit.Launches.PlanetTurnSeconds(live, loopUT, onStationClock: false, member: i);
            else if (!descent)
            {
                cut = unit.LaunchCutForCycle(cycle)?.ForIndex(i);
                shift = GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, loopUT, cycle, i);
            }
            double at = loopUT;
            if (approach.IsActive)
            {
                shift = GhostPlaybackEngine.ResolveApproachShiftSeconds(unit, i, live, shift, ref approach);
                cut = cut?.TurnsAlone;
                at = approach.PositionUT;
            }
            ProbeGhost g = Place(i, live, at, cycle, GhostPlaybackLogic.PrimaryCopyCycle, shift, cut,
                GhostPlaybackEngine.ResolveCarrierStartStationPhase(unit, i, live), approach.IsActive ? approach.CoastLeadSeconds : double.NaN);
            g.Approach = approach.Stretch;
            if (approach.IsActive && approach.Weight > 0.0 && g.Placed)
                Blend(ref g, live, approach);
            return g;
        }

        // GhostPlaybackEngine.UpdateBoundaryOverlapSecondary.
        private ProbeGhost NextCopy(int i, double live, double loopUT, long cycle)
        {
            ProbeGhost g = CopyOf(i, live, loopUT, cycle);
            g.NextCopy = true;
            return g;
        }

        // A copy of a launch that is not the one the unit's clock is on.
        private ProbeGhost CopyOf(int i, double live, double loopUT, long cycle)
            => Place(i, live, loopUT, cycle, cycle,
                unit.TakesLaunchCut ? GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, loopUT, cycle, i) : 0.0,
                unit.LaunchCutForCycle(cycle)?.ForIndex(i), default(StartStationPhase));

        internal ProbeGhost Place(int i, double live, double ut, long cycle, long copyCycle, double shift, LaunchCutClock cut,
            StartStationPhase startStation, double approachLead = double.NaN)
        {
            Turn(i);
            if (!Asked(cycle))
                return Unasked(i, ut, cycle);
            IPlaybackTrajectory drawn = Trajectory(i, live, copyCycle);
            var g = new ProbeGhost { Member = i, Cycle = cycle, ReplayUT = ut, Body = BodyAt(committed[i], ut) };
            if (g.Body == null)
            {
                g.Reason = "no recorded body at " + ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                return g;
            }
            world.StandAt(live, g.Body);
            var state = new GhostPlaybackState { loopCycleIndex = cycle };
            GhostPlaybackLogic.StampLoopTurnBack(state,
                GhostPlaybackLogic.ResolveLoopTurnBackBodies(turnBodies, i, recorded, units, live), live,
                ReaimedPieceTrajectory.TurnedConicBodiesOf(drawn));
            state.bodyFixedShiftSeconds = shift;
            state.launchCut = cut;
            state.startStationPhase = startStation;
            GhostPlaybackLogic.StampLandingTurnRider(state, GhostPlaybackLogic.ResolveLandingTurnRiderBody(
                unit.ArrivalTurnSource, committed[i].RecordingId, cycle), live);
            LoopCircling circling = null;
            bool rides = copyCycle == GhostPlaybackLogic.PrimaryCopyCycle && !unit.IsDescentMember(i)
                && GhostPlaybackLogic.TryGetCirclingOrbit(unit, recorded[i], live, ut, units, i, out circling, approachLead)
                && !GhostPlaybackLogic.HasCircledAwayFromStation(unit, live, ut);
            if (BesideLiveStation(ref g, drawn, live, startStation, state))
            {
                if (rides && g.Placed)
                    CarryRound(ref g, live, circling, state);
                return g;
            }
            LastState = state;
            state.circling = circling;
            if (Placed(i, drawn, state, ut, out Vector3d at))
                g.Pos = at.xzy + world.BodyPos(g.Body, live);
            else
                g.Reason = Unplaced;
            return g;
        }

        // Where the positioner puts it. A recording with nothing but the ground it stood on is placed there from FlightGlobals,
        // which the test host cannot start: this world's ground is used in its stead.
        private bool Placed(int i, IPlaybackTrajectory drawn, GhostPlaybackState state, double ut, out Vector3d at)
        {
            try
            {
                return positioner.TryResolvePlaybackWorldPosition(i, drawn, state, ut, out at);
            }
            catch (TypeInitializationException) when (drawn.SurfacePos.HasValue)
            {
                SurfacePosition stood = drawn.SurfacePos.Value;
                at = world[stood.body].GetWorldSurfacePosition(stood.latitude, stood.longitude, stood.altitude);
                return true;
            }
        }

        /// <summary>What the far watch, the zone distance and the near-ghost rule read for a member with no wait or
        /// approach of its own, relative to the Sun. False when refused.</summary>
        internal bool ReadAtJoint(int i, double live, double ut, out Vector3d pos)
        {
            Turn(i);
            pos = Vector3d.zero;
            world.StandAt(live, world.Root);
            var state = new GhostPlaybackState();
            IPlaybackTrajectory drawn = Trajectory(i, live);
            GhostPlaybackLogic.StampLoopTurnBack(state, GhostPlaybackLogic.ResolveLoopTurnBackBodies(turnBodies, i, recorded, units, live),
                live, ReaimedPieceTrajectory.TurnedConicBodiesOf(drawn));
            if (!Placed(i, drawn, state, ut, out Vector3d at))
                return false;
            pos = at.xzy + world.BodyPos(world.Root, live);
            return true;
        }

        /// <summary>The stamps of the ghost <see cref="Place"/> put somewhere last.</summary>
        internal GhostPlaybackState LastState { get; private set; }

        /// <summary>Where the far watch reads a ghost on a physics tick at <paramref name="live"/>, with the stamps
        /// <paramref name="state"/> of the frame before it (<c>ParsekFlight.StampTickForFarWatch</c>), or with those as they
        /// are when <paramref name="stamps"/> is false.</summary>
        internal bool ReadBetweenFrames(int i, double live, double ut, GhostPlaybackState state, out Vector3d pos, bool stamps = true)
        {
            Turn(i);
            pos = Vector3d.zero;
            string body = BodyAt(committed[i], ut);
            world.StandAt(live, body);
            IPlaybackTrajectory drawn = Trajectory(i, live);
            if (stamps)
            {
                GhostPlaybackLogic.LeaveWaitBetweenFrames(state, i, drawn, live, ut, units);
                GhostPlaybackLogic.StampForTick(state, i, drawn, live, ut, units);
            }
            if (!Placed(i, drawn, state, ut, out Vector3d at))
                return false;
            pos = at.xzy + world.BodyPos(body, live);
            return true;
        }

        // A stretch recorded beside a vessel of the flight's own tree is drawn beside that vessel itself while it is in
        // the world (RelativeAnchorResolver.TryBindLiveLaunchMatchedAnchorPose), a route's start station where the
        // recording had it (ApplyStartStationLead). Both read FlightGlobals, so the bind is made here from this world;
        // the choice, the offset, the lead and the hand-over to its own path at the end of the stretch are the product's.
        private bool BesideLiveStation(
            ref ProbeGhost g, IPlaybackTrajectory drawn, double live, StartStationPhase startStation, GhostPlaybackState state)
        {
            Recording rec = committed[g.Member];
            // ParsekFlight.IsReadAsRecorded: a station the loop flies to as recorded is no live one for it.
            uint[] asRecorded = units.StationsAsRecordedFor(rec.RecordingId, committed, live);
            bool InPlace(Recording station) => asRecorded?.Contains(station.VesselPersistentId) != true;
            // An aimed arc round the Sun has no sections: what was flown beside another ship there is on the arc.
            if (!(ReaimedTrajectory.DrawnSourceAt(drawn, g.ReplayUT)?.TrackSections?.Count > 0))
                return false;
            List<TrackSection> sections = rec.TrackSections;
            int s = sections == null ? -1 : GhostPlaybackEngine.DrawnSectionIndex(rec, g.ReplayUT, false);
            // Recorded the wrong way round, it is drawn from the turned sections the positioner makes.
            positioner.LiveAnchorPoseForTesting = (r, ut) => InPlace(r) && world.TryFindStation(r.VesselPersistentId, r.RecordedVesselGuid, out _)
                ? (Vector3d.zero, Quaternion.identity) : ((Vector3d, Quaternion)?)null;
            if (positioner.TryGetStationLeaveTarget(ReaimedTrajectory.DrawnSourceAt(drawn, g.ReplayUT), g.ReplayUT, out RelativeSectionPlaybackTarget leaving))
            {
                s = leaving.SectionIndex;
                sections = positioner.SectionsOf(rec, ref s);
            }
            positioner.LiveAnchorPoseForTesting = null;
            if (s < 0 || sections[s].referenceFrame != ReferenceFrame.Relative
                || GhostPlaybackLogic.DrawsFromOwnSamples(unit, rec, live, g.ReplayUT, units)
                || (ReferenceEquals(sections, rec.TrackSections)
                    && ReadsItOverTheGround(ReaimedTrajectory.DrawnSourceAt(drawn, g.ReplayUT), s)))
                return false; // laps on, it is drawn from its own body-fixed samples
            Recording anchor = committed.FirstOrDefault(r => r.RecordingId == sections[s].anchorRecordingId);
            if (anchor == null || positioner.IsStationOfTurnedLeave(rec.RecordingId, anchor.RecordingId) || !InPlace(anchor) || !world.TryFindStation(anchor.VesselPersistentId, anchor.RecordedVesselGuid, out uint pid))
                return false;
            if (!ParsekFlightGhostPositioner.TrySelectRelativeOffset(sections[s].frames, g.ReplayUT,
                    out double dx, out double dy, out double dz))
            {
                g.Reason = "no recorded offset from the live station";
                return true;
            }
            double lead = startStation.IsSet && startStation.Pid == pid ? startStation.LeadSeconds(g.ReplayUT, live) : 0.0;
            Vector3d origin = world.BodyPos(g.Body, live);
            Vector3d station = (world.StationPos(pid, live + lead) - world.BodyPos(g.Body, live + lead)).xzy;
            Quaternion attitude = AttitudeOf(pid, live + lead);
            g.Beside = pid;
            positioner.LiveUTForTesting = live;
            positioner.VisitsLiveStationForTesting = (r, from) =>
                units.VisitsLiveStation(rec.RecordingId, r.VesselPersistentId, r.RecordedVesselGuid, from, live, committed);
            if (!positioner.SettleBesideLiveStation(committed.GroupBy(r => r.RecordingId).ToDictionary(r => r.Key, r => r.First()),
                rec.RecordingId, anchor, sections, s, g.ReplayUT,
                ParsekFlightGhostPositioner.WorldPositionLoopTurnBack(state, g.ReplayUT), ref station, ref attitude))
                g.Beside = 0;
            g.Pos = (station + (Vector3d)(attitude * new Vector3((float)dx, (float)dy, (float)dz))).xzy + origin;
            return true;
        }

        // A turned piece may hand out a stretch beside a vessel as one over the ground (OrbitArrivalTurn.ReadRelativeOverTheGround).
        private static bool ReadsItOverTheGround(IPlaybackTrajectory drawn, int section)
            => drawn?.TrackSections != null && section < drawn.TrackSections.Count
                && drawn.TrackSections[section].referenceFrame != ReferenceFrame.Relative;

        // A base turns with its ground.
        private Quaternion AttitudeOf(uint station, double live)
            => world.StationOnSurface(station) ? world.GroundAttitude(world.StationBody(station), live) : StationAttitude;

        // ICirclingGhostPositioner.CarryRoundCirclingOrbit: from the held place round the circling orbit to now.
        private void CarryRound(ref ProbeGhost g, double live, LoopCircling circling, GhostPlaybackState state)
        {
            CelestialBody body = world[circling.Orbit.bodyName];
            GhostPlaybackLogic.TryResolveTailPlanetTurn(body, GhostPlaybackLogic.StateLoopTurnBack(state).CirclingOrbitTurn(circling),
                out GhostPlaybackLogic.TailPlanetTurn turn);
            if (!GhostPlaybackLogic.TryCreateCirclingCarry(circling, body.gravParameter, turn, out LoopCirclingCarry carry))
            {
                g.Reason = "no way round the circling orbit";
                return;
            }
            Vector3d origin = world.BodyPos(g.Body, live);
            g.Pos = carry.Place(Vector3d.zero, (g.Pos - origin).xzy).xzy + origin;
        }

        /// <summary>The trajectory one copy plays: <c>SubstituteReaimTrajectories</c> for the running copy,
        /// <c>SelectReaimCopyTrajectory</c> for the next one; a launch aimed at a moon on the way has its own coasts.</summary>
        internal IPlaybackTrajectory Trajectory(int i, double live, long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
            => OnItsOwnPath ? WithoutLeave(i, live, copyCycle)
                : GhostPlaybackLogic.LeavingTrajectory(units, i, WithoutLeave(i, live, copyCycle), live, copyCycle);

        /// <summary>Draws the ship as if no station had moved it off its own path.</summary>
        internal bool OnItsOwnPath { get; set; }

        // SubstituteLeaves and ResolveCopyTrajectory put the coast from a real station on last of all.
        private IPlaybackTrajectory WithoutLeave(int i, double live, long copyCycle)
        {
            Turn(i);
            if (unit.DrawsEachLaunch)
                return ParsekFlightPlaybackHost.SelectReaimCopyTrajectory(unit, i, recorded[i], live, copyCycle);
            if (!unit.IsReaim)
                return GhostPlaybackLogic.AimedCopyTrajectory(unit, recorded[i], live, copyCycle);
            long window = GhostPlaybackLogic.ResolveReaimWindow(unit, live, copyCycle);
            var key = (i, window);
            if (windowTrajectories.TryGetValue(key, out IPlaybackTrajectory known))
                return known;
            IPlaybackTrajectory drawn = ReaimPlaybackResolver.Shared.ResolveForFrame(
                unit.ResolveReaimMemberKey(recorded[i].RecordingId, recorded[i].OrbitSegments), recorded[i],
                unit.ReaimPlan.Value, unit.ReaimSchedule.Value, window, out _);
            if (ReferenceEquals(drawn, recorded[i]) && copyCycle == GhostPlaybackLogic.PrimaryCopyCycle)
            {
                var list = new List<IPlaybackTrajectory>(recorded);
                ParsekFlightPlaybackHost.SubstituteLaterPieces(unit, live, list);
                drawn = list[i];
            }
            else if (ReferenceEquals(drawn, recorded[i]))
                return ParsekFlightPlaybackHost.SelectReaimCopyTrajectory(unit, i, WithoutLeave(i, live, GhostPlaybackLogic.PrimaryCopyCycle), live, copyCycle);
            return windowTrajectories[key] = drawn;
        }

        private readonly Dictionary<(int, long), IPlaybackTrajectory> windowTrajectories =
            new Dictionary<(int, long), IPlaybackTrajectory>();

        // ApplyStationApproachBlendCore, the live station's pose from this world.
        private void Blend(ref ProbeGhost g, double live, in LoopStationApproachFrame frame)
        {
            if (!world.TryFindStation(frame.StationPid, frame.StationGuid, out uint pid))
                return;
            // What the engine draws from: a turned piece of the ship hands out its own sections.
            IPlaybackTrajectory drawn = ReaimedTrajectory.DrawnSourceAt(Trajectory(g.Member, live), frame.PositionUT);
            if (!frame.IsBesideNoSection
                && !GhostPlaybackEngine.TryResolveStationApproachTarget(drawn, frame, frame.PositionUT, false, out _))
                return;
            List<TrackSection> sections = drawn.TrackSections;
            Vector3d offset;
            Quaternion rot;
            bool have = frame.IsReanchored
                ? LoopStationAnchor.TryInterpolateRelativeOffset(frame.ReanchoredFrames, frame.BesideUT, out offset, out rot)
                : LoopStationAnchor.TryInterpolateRunOffset(sections, frame.SectionIndex, frame.RunLastSectionIndex,
                    frame.BesideUT, out offset, out rot);
            if (!have)
            {
                g.Reason = "the approach has no recorded offset";
                return;
            }
            g.Beside = pid;
            Vector3d origin = world.BodyPos(g.Body, live);
            Vector3d station = world.StationPos(pid, live) - origin;
            if (frame.FramesAlongOrbit)
            {
                Vector3d speed = world.StationPos(pid, live + 0.5) - world.BodyPos(g.Body, live + 0.5)
                    - world.StationPos(pid, live - 0.5) + world.BodyPos(g.Body, live - 0.5);
                if (!LoopStationAnchor.TryResolveAlongOrbit(
                        frame, station, speed, AttitudeOf(pid, live), Quaternion.identity, out offset, out rot))
                    return;
            }
            LoopStationAnchor.ResolveLiveAnchoredPose(station.xzy, AttitudeOf(pid, live), offset, rot, out Vector3d onStation, out _);
            g.BySide = frame.Weight * offset.magnitude;
            g.ByOwnPath = (1.0 - frame.Weight) * (g.Pos - origin - station).magnitude;
            g.Pos = LoopStationAnchor.BlendPosition((g.Pos - origin).xzy, onStation, frame.Weight).xzy + origin;
        }

        // ------------------------------------------------------------------ the map

        /// <summary>Where the map and the Tracking Station show member <paramref name="i"/>; false when they hide it.</summary>
        internal bool Map(int i, double live, out ProbeGhost g)
        {
            Turn(i);
            Recording rec = committed[i];
            double ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(i, rec.StartUT, rec.EndUT, live, units, out bool hidden);
            g = new ProbeGhost { Member = i, ReplayUT = ut, Body = hidden ? null : BodyAt(rec, ut) };
            if (hidden)
                return false;
            if (g.Body == null)
            {
                g.Reason = "no recorded body";
                return true;
            }
            world.StandAt(live, g.Body);
            List<OrbitSegment> segments = GhostMapPresence.ResolveEffectiveMapOrbitSegments(i, rec.RecordingId, rec.OrbitSegments, live, units);
            // Where nobody recorded, the map takes the coast that bridges the hole (GhostMapPresence.FlightMapLifecycle): of a flight
            // that is not aimed again from the list, else from the launch that is drawn.
            if (ReferenceEquals(segments, rec.OrbitSegments))
                segments = CoastBridgePlayback.PlaybackOrbitSegments(rec, world.BridgeBodyOf);
            OrbitSegment? on = OnRecordedSamples(rec, ut) && !GhostPlaybackLogic.FliesAnArcAt(unit, live, rec, ut) ? null : TrajectoryMath.FindOrbitSegmentForMapDisplay(segments, ut);
            if (!on.HasValue && CoastBridgePlayback.TryGetBridgeAtUT(GhostPlaybackLogic.DrawnRecording(units, i, rec, live), ut, world.BridgeBodyOf, out OrbitSegment bridge, out _))
                on = bridge;
            if (on.HasValue)
            {
                OrbitSegment seg = GhostPlaybackLogic.TurnMapTailSegment(rec, on.Value, live - ut, world[on.Value.bodyName], "replay-probe",
                    GhostMapPresence.ResolveMapConicTurnBack(i, on.Value, live - ut));
                double lead = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(i, live, ut, units, rec);
                if (GhostPlaybackLogic.TryGetCirclingOrbit(i, rec, live, ut, units, out LoopCircling circling))
                    lead = circling.LeadSeconds;
                g.Body = seg.bodyName;
                g.Pos = world.BodyPos(seg.bodyName, live) + world.OrbitPos(seg, ut + lead);
                return true;
            }
            int cached = -1;
            Stand(ref g, live, ParsekFlightMapMarkers.TryResolvePrimaryHead(marker, committed, i, ut, live, units, mapTurnBodies,
                ref cached, out GhostMapPlacementResolver.GhostMapPlacement at), at);
            return true;
        }

        /// <summary>Where the placed icon of member <paramref name="i"/> stands at recorded time <paramref name="ut"/>. The map
        /// reads it in place of the stock icon until the line of the climb has gone, a quarter of a second at any warp.</summary>
        internal bool PlacedIcon(int i, double ut, double live, out ProbeGhost g)
        {
            Turn(i);
            g = new ProbeGhost { Member = i, ReplayUT = ut, Body = BodyAt(committed[i], ut) };
            if (g.Body == null)
                return false;
            world.StandAt(live, g.Body);
            int cached = -1;
            Stand(ref g, live, ParsekFlightMapMarkers.TryResolvePrimaryHead(marker, committed, i, ut, live, units, mapTurnBodies,
                ref cached, out GhostMapPlacementResolver.GhostMapPlacement at), at);
            return g.Placed;
        }

        /// <summary>The path the map's line of member <paramref name="i"/> is made from.</summary>
        internal Recording DrawnOnTheMap(int i, double live)
        {
            world.StandAt(live, BodyAt(committed[i], committed[i].StartUT));
            return GhostPlaybackLogic.DrawnRecording(units, i, committed[i], live);
        }

        /// <summary>Where the map's plain marker stands for the ghost <paramref name="shown"/>, at the time it replays: the
        /// marker of an overlapping or early next copy, on that copy's own launch.</summary>
        internal ProbeGhost Marker(ProbeGhost shown, double live)
        {
            var g = new ProbeGhost
            {
                Member = shown.Member, Cycle = shown.Cycle, ReplayUT = shown.ReplayUT, Body = BodyAt(committed[shown.Member], shown.ReplayUT),
            };
            if (g.Body == null)
            {
                g.Reason = "no recorded body";
                return g;
            }
            world.StandAt(live, g.Body);
            int cached = -1;
            Stand(ref g, live, ParsekFlightMapMarkers.TryResolveOverlapInstanceHead(marker, committed, g.Member, g.ReplayUT, live, units,
                mapTurnBodies, ref cached, out GhostMapPlacementResolver.GhostMapPlacement at, shown.Cycle), at);
            return g;
        }

        // The world stands at the recorded body, where the marker's place is counted from.
        private void Stand(ref ProbeGhost g, double live, bool placed, GhostMapPlacementResolver.GhostMapPlacement at)
        {
            if (!placed)
            {
                g.Reason = "marker " + at.Refusal;
                return;
            }
            g.Pos = at.WorldPos.xzy + world.BodyPos(g.Body, live);
            g.Body = at.Body.bodyName;
        }

        private static bool OnRecordedSamples(Recording rec, double ut)
        {
            int s = rec.TrackSections == null ? -1 : TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            return s >= 0 && rec.TrackSections[s].referenceFrame != ReferenceFrame.OrbitalCheckpoint;
        }

        // ------------------------------------------------------------------ the recording

        /// <summary>Where the recording had a member at a recorded time, by the same positioner with the world's clock
        /// there and no loop. False with the reason when it has no place then.</summary>
        internal bool Recorded(int i, double ut, out ProbeGhost g)
        {
            g = new ProbeGhost { Member = i, ReplayUT = ut, Body = BodyAt(committed[i], ut) };
            if (g.Body == null)
            {
                g.Reason = "no recorded body";
                return false;
            }
            world.StandAt(ut, g.Body);
            GhostPlaybackLogic.LoopUnitSet loops = lane.cachedLoopUnits;
            lane.cachedLoopUnits = null;
            try
            {
                if (Placed(i, recorded[i], new GhostPlaybackState(), ut, out Vector3d at))
                    g.Pos = at.xzy + world.BodyPos(g.Body, ut);
                else
                    g.Reason = Unplaced;
            }
            finally
            {
                lane.cachedLoopUnits = loops;
            }
            return g.Placed;
        }

        /// <summary>The body whose sphere the recording was in at a recorded time, null when it does not say.</summary>
        internal static string BodyAt(Recording rec, double ut)
        {
            int s = rec.TrackSections == null ? -1 : TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, ut);
            if (s >= 0)
            {
                TrackSection sec = rec.TrackSections[s];
                List<TrajectoryPoint> frames = sec.referenceFrame == ReferenceFrame.Relative ? sec.bodyFixedFrames : sec.frames;
                if (sec.referenceFrame != ReferenceFrame.OrbitalCheckpoint && frames != null && frames.Count > 0)
                    return Nearest(frames, ut).bodyName;
            }
            // Of two orbits that meet at an instant the later one, as the draw takes it.
            OrbitSegment? on = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, ut);
            if (on.HasValue)
                return on.Value.bodyName;
            foreach (OrbitSegment seg in rec.OrbitSegments ?? new List<OrbitSegment>())
                if (ut >= seg.startUT - 1e-6 && ut <= seg.endUT + 1e-6)
                    return seg.bodyName;
            if (rec.Points != null && rec.Points.Count > 0)
                return Nearest(rec.Points, ut).bodyName;
            OrbitSegment? near = rec.OrbitSegments?.OrderBy(o => Math.Min(Math.Abs(o.startUT - ut), Math.Abs(o.endUT - ut)))
                .Cast<OrbitSegment?>().FirstOrDefault();
            return near?.bodyName ?? rec.SurfacePos?.body;
        }

        private static TrajectoryPoint Nearest(List<TrajectoryPoint> frames, double ut)
        {
            int lo = 0, hi = frames.Count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (frames[mid].ut <= ut) lo = mid; else hi = mid;
            }
            return Math.Abs(frames[lo].ut - ut) <= Math.Abs(frames[hi].ut - ut) ? frames[lo] : frames[hi];
        }
    }
}
