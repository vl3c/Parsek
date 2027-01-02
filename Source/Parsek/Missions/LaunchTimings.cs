using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The launches of one loop unit, answered the same way whether they come from a launch list
    /// (<see cref="MissionRelaunchSchedule"/>), an even step, or transfer windows between planets
    /// (step 4 of docs/dev/plans/plan-one-launch-planner.md). A reader asks
    /// <see cref="GhostPlaybackLogic.LoopUnit.Launches"/> and never which of them the unit carries.
    ///
    /// <para>A launch is named by the number the span clock counts it with: the ghost states, the
    /// routes' saved cursors and the re-aim window index are that number. It starts at 0, except on a
    /// station ladder, whose chain keeps its absolute cycles over a rebuild.</para>
    ///
    /// <para>A list need not have a period, and its next launch may still be being worked out: NaN then,
    /// with <see cref="TryGetRecheckUT"/>. A reader draws or counts nothing until it is known. It never
    /// waits for it and never asks for launches further ahead than it needs, since each may cost a
    /// search.</para>
    /// </summary>
    internal abstract class LaunchTimings
    {
        /// <summary>True when the launches are a searched list with uneven gaps, false when they are
        /// steps of the unit's cadence (a launch hold or a moon may still move each one). The number of a
        /// listed launch cannot be converted to another clock's by arithmetic.</summary>
        internal virtual bool IsListed => false;

        /// <summary>True when every launch is one step after the last and plays the recording from its
        /// first moment on: no list, no early departure, no launch of a moon's own.</summary>
        internal virtual bool EvenlySpaced => false;

        /// <summary>The launch whose run is over while nothing else of the unit flies, so that its clock stands in the wait
        /// after that run however late it is; -1 for every unit that launches on.</summary>
        internal virtual long EndedLaunch => -1L;

        /// <summary>The newest launch that is up at <paramref name="ut"/>. False before the first. The
        /// next one may already have left early while this one still flies (the launch hold).</summary>
        internal abstract bool TryGetActive(double ut, out long launch);

        /// <summary>When launch <paramref name="launch"/> leaves, an early departure taken off; NaN
        /// when there is no such launch or it has not been resolved yet.</summary>
        internal abstract double LaunchUT(long launch);

        /// <summary>What a launch is known by from one build to the next: when it leaves, and where ships of two windows may
        /// leave together, or days apart, when it goes on from the station it waits at
        /// (<see cref="Parsek.Reaim.ClimbToStation.Moon"/>).</summary>
        internal double WindowUT(long launch) => LaunchUT(launch) + WaitSeconds(launch);

        /// <summary>From the launch to <see cref="WindowUT"/>; 0 where the launch itself tells them apart.</summary>
        internal virtual double WaitSeconds(long launch) => 0.0;

        /// <summary>True for a launch a supply route sends no ship on: it would miss one of the stations the flight docks
        /// with (docs/dev/route-and-loop-rules.md section 11).</summary>
        internal virtual bool LeavesOut(long launch) => false;

        private IReadOnlyList<double> homeWindowUTs;
        private double homeToleranceSeconds;

        /// <summary>Tells the unit which of a supply route's launches stayed home, each by its <see cref="WindowUT"/>
        /// (null = none), and how close to one a launch counts as it. Set by every scene before it draws
        /// (<see cref="MissionLoopUnitBuilder.ResolveLiveUnits"/>).</summary>
        internal virtual void SetStayedHome(IReadOnlyList<double> windowUTs, double toleranceSeconds)
        {
            homeWindowUTs = windowUTs;
            homeToleranceSeconds = toleranceSeconds;
        }

        /// <summary>Whether launch <paramref name="launch"/> never left, so that no ship of it is drawn however long after:
        /// the route held it, or it would have missed a station (<see cref="LeavesOut"/>).</summary>
        internal virtual bool StayedHome(long launch)
        {
            if (LeavesOut(launch))
                return true;
            if (homeWindowUTs == null || homeWindowUTs.Count == 0)
                return false;
            double windowUT = WindowUT(launch);
            for (int i = 0; i < homeWindowUTs.Count; i++)
                if (Math.Abs(homeWindowUTs[i] - windowUT) <= homeToleranceSeconds)
                    return true;
            return false;
        }

        /// <summary>When the next launch leaves; NaN when none is known. A listed launch is strictly
        /// after <paramref name="nowUT"/>, a step may be <paramref name="nowUT"/> itself. On a unit
        /// that overlaps itself this counts every copy's launch.</summary>
        internal abstract double NextLaunchUT(double nowUT);

        // So many windows are looked at for the time between two launches that leaves some of them out: each may have to be
        // worked out first.
        private const int WindowsCounted = 12, MostWindowsCounted = 24;

        /// <summary>From one step to the next; NaN for launches with no even step.</summary>
        internal virtual double StepSeconds => double.NaN;

        /// <summary>The time between two launches that are not left out, on the average and at the longest, of the first
        /// <see cref="WindowsCounted"/>, or of every <paramref name="every"/>th window from the first such launch on, as a
        /// route counts them. No launch is resolved for it.</summary>
        internal void CountSent(int every, out double typicalSeconds, out double longestSeconds)
        {
            int windows = Math.Max(WindowsCounted, Math.Min(MostWindowsCounted, WindowsCounted * every));
            int sent = 0, since = 0, longest = every;
            long first = -1L;
            for (long launch = 0; launch < windows; launch++)
            {
                since++;
                if ((first >= 0 && (launch - first) % every != 0) || LeavesOut(launch))
                    continue;
                longest = Math.Max(longest, since);
                if (first < 0)
                    first = launch;
                sent++;
                since = 0;
            }
            longestSeconds = Math.Max(longest, since) * StepSeconds;
            typicalSeconds = Math.Max(every, windows / (double)Math.Max(1, sent)) * StepSeconds;
        }

        /// <summary>While no next launch is known: when the search for one goes on, and up to where it
        /// has looked. False when nothing is being searched.</summary>
        internal virtual bool TryGetRecheckUT(double nowUT, out double recheckUT, out double searchedUntilUT)
        {
            recheckUT = searchedUntilUT = double.NaN;
            return false;
        }

        /// <summary>True while the next launch is not known only because its search is still under way.</summary>
        internal virtual bool IsBeingWorkedOut(double nowUT) => false;

        /// <summary>The waits and cuts of the launch up at <paramref name="ut"/>. False when every
        /// launch of the unit flies the same ones (they are on the unit then), or this one flies as
        /// recorded. Costs nothing on a unit without a list.</summary>
        internal virtual bool TryGetActiveTiming(double ut, out long launch, out LaunchTimingEntry timing)
        {
            launch = 0;
            timing = default;
            return false;
        }

        /// <summary>When launch <paramref name="launch"/> has played its recorded flight to the end, its
        /// waits and cuts counted; NaN when there is no such launch. An early departure does not move it:
        /// what it borrows is waited out on the way.</summary>
        internal abstract double EndUT(long launch);

        /// <summary>When the last ship of launch <paramref name="launch"/> has arrived, on a flight that ships part from:
        /// until then those that are there already are drawn on. No end elsewhere.</summary>
        internal virtual double FlightEndUT(long launch) => double.PositiveInfinity;

        /// <summary>When launch <paramref name="launch"/> plays recorded time <paramref name="recordedUT"/>,
        /// the waits before it counted. False where that has to be searched for on the clock.</summary>
        internal virtual bool TryGetEventUT(long launch, double recordedUT, out double liveUT)
        {
            liveUT = double.NaN;
            return false;
        }

        /// <summary>How much longer than recorded the next launch after <paramref name="nowUT"/> plays
        /// (negative = shorter): the laps it adds or leaves out and its circling. The docked time left out
        /// of every launch is not counted, a route's run length has it. 0 before a launch is known and
        /// without a list (<c>RouteOrchestrator.NextRunTransitSeconds</c> adds a window's early
        /// departure).</summary>
        internal virtual double NextExtraSeconds(double nowUT) => 0.0;

        /// <summary>The circling orbit launch <paramref name="launch"/> burns onto, on its way out or on
        /// the leg after its first dock (<paramref name="later"/>), with the recorded departure it was
        /// worked out from. False when that leg flies its orbit as recorded.</summary>
        internal virtual bool TryGetCircling(
            long launch, bool later, out LadderCircling circling, out CirclingDeparture departure)
        {
            circling = null;
            departure = null;
            return false;
        }

        /// <summary>True when the launches of a list leave out a stop's docked time. Without a list the
        /// cuts are the unit's (<c>GhostPlaybackLogic.CarriesStaticCuts</c>).</summary>
        internal virtual bool CarriesStayCuts => false;

        /// <summary>Why the launches of a list cannot leave out <paramref name="cuts"/>, by the rule the
        /// builder makes the list with; null when they can. Without a list the builder decides, so nobody
        /// asks.</summary>
        internal virtual string RefuseStayCuts(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts) => null;

        /// <summary>The list when it is a station ladder, whose launches a supply route numbers and keeps
        /// over a rebuild (its saved base); null for every other kind.</summary>
        internal virtual MissionRelaunchSchedule StationLadder => null;

        /// <summary>The launch up at <paramref name="ut"/> and by how much time it misses the station it
        /// docks at: the one it is timed to, or its later dock number
        /// <paramref name="laterDock"/> (<see cref="LoopStationApproachPlan.LaterDock"/>). False when the launch meets no station there, which costs
        /// nothing to ask without a list.</summary>
        internal virtual bool TryGetActiveStationLeftover(
            double ut, int laterDock, out long launch, out double leftoverSeconds)
        {
            launch = 0;
            leftoverSeconds = double.NaN;
            return false;
        }

        /// <summary>Whether every launch is on time at that dock, so that one whose dock is behind it was: the station's orbit
        /// of today may say otherwise once it was pushed.</summary>
        internal virtual bool MeetsAlways(int laterDock) => false;

        /// <summary>How launch <paramref name="launch"/>, flown <paramref name="offsetSeconds"/> after the recorded
        /// one, comes to the station it is timed to: how far its path is turned there, as the seconds the body
        /// the station goes round takes to turn that far, and by how much time it misses it. False when it meets none and
        /// for a launch whose turn there is not known.</summary>
        internal virtual bool TryGetStationTurn(
            long launch, out double offsetSeconds, out double turnedSeconds, out double leftoverSeconds)
        {
            offsetSeconds = turnedSeconds = leftoverSeconds = double.NaN;
            return false;
        }

        /// <summary>The same for a dock after the first (<see cref="LoopStationApproachPlan.DockUT"/>), with
        /// <paramref name="offsetSeconds"/> as it is there: how much later than recorded the launch gets to it. How early or late the
        /// station is there is read off its orbit. <paramref name="changedUntilUT"/>: up to where the launch flies other laps or
        /// waits than recorded on the way there, minus infinity for none. False when the launch does not come to dock number
        /// <paramref name="laterDock"/> (<see cref="LoopStationApproachPlan.LaterDock"/>, 0 for one that is there with the first) in time.</summary>
        internal virtual bool TryGetTurnAtLaterDock(
            long launch, int laterDock, double dockUT, string bodyName, out double offsetSeconds, out double turnedSeconds, out double changedUntilUT)
        {
            offsetSeconds = turnedSeconds = changedUntilUT = double.NaN;
            return false;
        }

        /// <summary>The real station the launches start from, with where the recording had it on its orbit
        /// (<c>MissionRelaunchSchedule.TryGetLadderStartStation</c>), as read for a ship that flies to its
        /// dock at <paramref name="dockUT"/> (NaN: the first). False without one.</summary>
        internal virtual bool TryGetStartStation(
            out uint pid, out double biasSeconds, out double periodSeconds, double dockUT = double.NaN)
        {
            pid = 0u;
            biasSeconds = periodSeconds = double.NaN;
            return false;
        }

        /// <summary>
        /// How much later than recorded the launch up at <paramref name="ut"/> plays recorded time
        /// <paramref name="loopUT"/>, which is how long the planet has turned on under what is fixed to it.
        /// 0 for a launch flown as recorded, unless <paramref name="onStationClock"/>: a ship drawn on a
        /// station approach's clock is off its recorded place by the skew there too. A stretch of
        /// <paramref name="member"/> (-1 = none) that keeps its place over the ground after changed laps
        /// takes only what comes after them (<see cref="LandingAfterLaps"/>). Always 0 without a list:
        /// there the shift belongs to each member (<c>LoopUnit.LaunchCutForCycle</c>).
        /// </summary>
        internal virtual double PlanetTurnSeconds(
            double ut, double loopUT, bool onStationClock, int member = -1) => 0.0;

        /// <summary>
        /// For a part of the flight that keeps its place over the ground after changed laps
        /// (<see cref="LandingAfterLaps"/>) and that the ship, drawn at <paramref name="loopUT"/>, has not
        /// reached: how much longer than recorded the launch up at <paramref name="ut"/> still takes to its
        /// recorded instant <paramref name="pieceUT"/> (what is left of the wait before it). Null for any
        /// other part.
        /// </summary>
        internal virtual double? ExtraSecondsToGroundPiece(double ut, double loopUT, int member, double pieceUT) => null;

        /// <summary>The recorded instant from which <paramref name="member"/>'s orbits turn with the ground,
        /// its way down after changed laps (<see cref="LandingAfterLaps"/>); null for none.</summary>
        internal virtual double? ConicsTurnFromUT(int member) => null;

        /// <summary>True for a ship or stage left in orbit that goes on round it through the wait before
        /// another ship's landing and stays ahead of its recording by that wait
        /// (<see cref="LandingAfterLaps.PlaysOn"/>), with the recorded instant <paramref name="waitUT"/> of
        /// that wait.</summary>
        internal virtual bool PlaysOnAfterWait(string recordingId, out double waitUT)
        {
            waitUT = double.NaN;
            return false;
        }

        /// <summary>True when launch <paramref name="launch"/> does not draw the dropped stage
        /// <paramref name="index"/>: after its changed laps the stage would come down beside its place, or stop
        /// on its way down (<see cref="MissionRelaunchSchedule.LeavesOutDroppedStage"/>). Only the flight
        /// scene asks: no other draws a dropped stage on its parent's loop clock.</summary>
        internal virtual bool LeavesOutDroppedStage(int index, long launch) => false;

        /// <summary>How the path of every launch is turned; null when each is flown as recorded.</summary>
        internal virtual LoopPathTurn PathTurn => null;

        /// <summary>The same for <paramref name="recordingId"/>: a ship left behind where the others wait or turn off
        /// keeps the turn it was brought up with, and one that stays up when they land keeps the later one.</summary>
        internal virtual LoopPathTurn PathTurnOf(string recordingId) => PathTurn;
        /// <summary>False while the launch in the air is flown where it was recorded, on a schedule that turns only those of its
        /// launches it gains by (<see cref="TurnedAfterDock"/>).</summary>
        internal virtual bool TurnsItsPathAt(double ut) => true;
        /// <summary>True when that launch comes to its dock at <paramref name="dockUT"/> on a path turned on the way
        /// (<see cref="MissionRelaunchSchedule.ComesTurnedToDock"/>).</summary>
        internal virtual bool ComesTurnedToDock(double ut, double dockUT) => false;

        /// <summary>How the launch up at <paramref name="ut"/> brings the parts of its path together, with the head
        /// at recorded time <paramref name="loopUT"/>; the default for one flown as recorded, and for a
        /// <paramref name="member"/> that stands on the ground through all of it.</summary>
        internal virtual LoopPathTurn.Wait PathWait(double ut, double loopUT, int member) => default(LoopPathTurn.Wait);

        /// <summary>True when every launch's ships are aimed again at the planet's moon on the way, so
        /// each launch has orbits of its own.</summary>
        internal virtual bool AimsItsCoasts => false;

        /// <summary>What aims the ships of launch <paramref name="launch"/> again, and by how much. False when it is
        /// flown as recorded.</summary>
        internal virtual bool TryGetAimedLaunch(long launch, out MoonTurn moon, out MoonLaunch aim)
        {
            moon = null;
            aim = default;
            return false;
        }

        /// <summary>True when a launch may begin the way down after a wait beside its recorded place, and so has a coast
        /// of its own there (<see cref="WayDownCoast"/>).</summary>
        internal virtual bool AimsItsWaysDown => false;

        /// <summary>What launch <paramref name="launch"/>, aimed by <paramref name="onTheWay"/> before (null for
        /// nothing), is aimed by with its ways down. <paramref name="offsetSeconds"/> is filled in where it is not a
        /// number.</summary>
        internal virtual IAimedLaunch WithWaysDown(long launch, IAimedLaunch onTheWay, ref double offsetSeconds) => onTheWay;

        /// <summary>The time from one launch to the next, on the average and at the longest. A list says it
        /// of the launches it resolved when it was made and resolves none for the question; steps name
        /// their step. False while a list knows fewer than two launches.</summary>
        internal abstract bool TryGetGaps(out double typicalSeconds, out double longestSeconds);

        /// <summary>The shortest and longest gap of the first launches of a list; NaN for even steps,
        /// whose gap is the unit's cadence, and for a list that does not know them.</summary>
        internal virtual double MinIntervalSeconds => double.NaN;
        internal virtual double MaxIntervalSeconds => double.NaN;

        /// <summary>False once a listed launch had to miss what it is timed to by more than its
        /// tolerance.</summary>
        internal virtual bool AllWithinTolerance => true;
    }

    /// <summary>The launches of a <see cref="MissionRelaunchSchedule"/>.</summary>
    internal sealed class ListedLaunches : LaunchTimings
    {
        private readonly MissionRelaunchSchedule schedule;
        private readonly double spanStartUT;
        private readonly double spanEndUT;
        private readonly double spanSeconds;

        internal ListedLaunches(MissionRelaunchSchedule schedule, double spanStartUT, double spanEndUT)
        {
            this.schedule = schedule;
            this.spanStartUT = spanStartUT;
            this.spanEndUT = spanEndUT;
            spanSeconds = spanEndUT - spanStartUT;
        }

        internal override bool IsListed => true;

        internal override bool TryGetActive(double ut, out long launch)
            => schedule.TryResolveActiveLaunch(ut, out _, out launch);

        internal override double LaunchUT(long launch)
            => schedule.TryGetLaunchUT(launch, out double launchUT) ? launchUT : double.NaN;

        internal override double NextLaunchUT(double nowUT) => schedule.NextLaunchAfter(nowUT);

        internal override bool TryGetRecheckUT(double nowUT, out double recheckUT, out double searchedUntilUT)
        {
            searchedUntilUT = schedule.NoLaunchScannedUntilUT;
            return schedule.TryGetNoLaunchRecheckUT(nowUT, out recheckUT);
        }

        internal override bool TryGetActiveTiming(double ut, out long launch, out LaunchTimingEntry timing)
        {
            timing = default;
            return schedule.TryResolveActiveLaunch(ut, out _, out launch)
                && schedule.TryGetLaunchTiming(launch, out timing);
        }

        internal override bool IsBeingWorkedOut(double nowUT) => schedule.IsWorkingOutAfter(nowUT);

        internal override double EndUT(long launch)
        {
            if (!(spanSeconds > 0.0) || launch < 0 || !schedule.TryGetLaunchUT(launch, out double launchUT))
                return double.NaN;
            return launchUT + (schedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing)
                ? GhostPlaybackLogic.EffectiveLaunchSpanSeconds(timing, spanSeconds) : spanSeconds);
        }

        internal override double FlightEndUT(long launch)
            => schedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing) && timing.FlightEndUT > 0.0
                ? timing.FlightEndUT : double.PositiveInfinity;

        internal override bool TryGetEventUT(long launch, double recordedUT, out double liveUT)
        {
            liveUT = double.NaN;
            if (!schedule.TryGetLadderLaunch(launch, out LadderLaunch l))
                return false;
            liveUT = l.LaunchUT + (recordedUT - spanStartUT) + schedule.LadderEventShiftSeconds(l, recordedUT);
            return !double.IsNaN(liveUT) && !double.IsInfinity(liveUT);
        }

        internal override double NextExtraSeconds(double nowUT)
        {
            if (schedule.IsStationLadder)
                return schedule.TryGetLadderLaunchAfter(nowUT, out LadderLaunch next)
                    ? schedule.LadderExtraSeconds(next.Cycle) : 0.0;
            if (double.IsNaN(schedule.NextLaunchAfter(nowUT)))
                return 0.0;
            // By number: asking which launch is up at the next one's own time would resolve one more.
            long launch = schedule.TryResolveActiveLaunch(nowUT, out _, out long active) ? active + 1 : 0;
            return schedule.TryGetLaunchTiming(launch, out LaunchTimingEntry timing)
                ? GhostPlaybackLogic.EffectiveLaunchSpanSeconds(timing, spanSeconds) - spanSeconds
                    + schedule.StayCutSecondsBefore(spanEndUT)
                : 0.0;
        }

        internal override bool TryGetCircling(
            long launch, bool later, out LadderCircling circling, out CirclingDeparture departure)
        {
            // A wait in the orbit the ship flew burns nothing.
            circling = schedule.WaitsInFlownOrbit || !schedule.TryGetLadderLaunch(launch, out LadderLaunch l) ? null
                : later ? l.CirclingBack : l.Circling;
            departure = later ? schedule.LadderCirclingBackTable : schedule.LadderCirclingTable;
            return circling != null;
        }

        internal override bool CarriesStayCuts => schedule.CarriesStayCuts;

        internal override string RefuseStayCuts(IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts, int leadCuts)
            => MissionRelaunchSchedule.StayCuts.Refuse(
                cuts, leadCuts, schedule.RefusesStayCuts, schedule.LastTimedEventUT, spanStartUT, spanEndUT);

        internal override MissionRelaunchSchedule StationLadder => schedule.IsStationLadder ? schedule : null;

        internal override bool MeetsAlways(int laterDock) => schedule.MeetsAlways(laterDock);

        internal override bool TryGetGaps(out double typicalSeconds, out double longestSeconds)
        {
            typicalSeconds = schedule.AverageIntervalSeconds;
            longestSeconds = schedule.MaxIntervalSeconds;
            return schedule.GapsMeasured;
        }

        internal override bool TryGetActiveStationLeftover(
            double ut, int laterDock, out long launch, out double leftoverSeconds)
        {
            leftoverSeconds = double.NaN;
            // A flight past other planets is turned until its station is in place, so nothing is left over.
            if (schedule.DrawsEachLaunch)
            {
                leftoverSeconds = 0.0;
                return schedule.TryResolveActiveLaunch(ut, out _, out launch);
            }
            return schedule.TryResolveActiveLaunch(ut, out _, out launch)
                && (laterDock > 0
                    ? schedule.TryGetLaterStationLeftoverSeconds(launch, laterDock, out leftoverSeconds)
                    : schedule.TryGetStationLeftoverSeconds(launch, out leftoverSeconds));
        }

        internal override bool TryGetStationTurn(
            long launch, out double offsetSeconds, out double turnedSeconds, out double leftoverSeconds)
        {
            offsetSeconds = LaunchUT(launch) - spanStartUT;
            // A path that turns after its first dock, or for its landing, comes to that one as recorded.
            bool asRecorded = schedule.PathTurn == null || schedule.LadderAfterDock != null || schedule.LandsFromSpace;
            turnedSeconds = asRecorded ? 0.0 : offsetSeconds;
            leftoverSeconds = double.NaN;
            return (schedule.TryGetTurnAtMeeting(launch, ref turnedSeconds)
                    || (!schedule.LaunchRetimesCoastToStation(launch)
                        && (asRecorded || ReferenceEquals(schedule.PathTurn, LoopPathTurn.WithGround))))
                && schedule.TryGetStationLeftoverSeconds(launch, out leftoverSeconds);
        }

        internal override bool TryGetTurnAtLaterDock(
            long launch, int laterDock, double dockUT, string bodyName, out double offsetSeconds, out double turnedSeconds, out double changedUntilUT)
        {
            changedUntilUT = schedule.LastChangeEndsAt(launch, dockUT);
            return schedule.TryGetTurnAtLaterDock(launch, dockUT, bodyName, LaunchUT(launch) - spanStartUT, out offsetSeconds, out turnedSeconds)
                && (laterDock <= 0 || schedule.TryGetLaterStationLeftoverSeconds(launch, laterDock, out _));
        }

        internal override bool TryGetStartStation(
            out uint pid, out double biasSeconds, out double periodSeconds, double dockUT = double.NaN)
            => schedule.TryGetLadderStartStation(out pid, out biasSeconds, out periodSeconds, dockUT);

        internal override double PlanetTurnSeconds(
            double ut, double loopUT, bool onStationClock, int member = -1)
        {
            if (!schedule.TryResolveActiveLaunch(ut, out double launchUT, out long launch))
                return 0.0;
            bool retimed = schedule.LaunchRetimesCoast(launch);
            if (!retimed && !onStationClock)
                return 0.0;
            double shift = GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(
                schedule, member, launch, ut, launchUT, loopUT, spanStartUT);
            return retimed || LoopTurnBack.IsUsableOffset(shift) ? shift : 0.0;
        }

        internal override double? ExtraSecondsToGroundPiece(double ut, double loopUT, int member, double pieceUT)
        {
            if (schedule.Landing == null || !schedule.Landing.TryFindStretch(member, pieceUT, out GroundStretch stretch)
                || loopUT >= stretch.FromUT || !schedule.TryResolveActiveLaunch(ut, out double launchUT, out long launch))
                return null;
            return schedule.ClockShiftAt(launch, pieceUT)
                - GhostPlaybackLogic.ComputeScheduledBodyFixedShiftSeconds(ut, launchUT, loopUT, spanStartUT);
        }

        internal override double? ConicsTurnFromUT(int member) => schedule.Landing?.ConicsTurnFromUT(member);

        internal override bool PlaysOnAfterWait(string recordingId, out double waitUT)
        {
            if (schedule.GoesOnBesideTheWait(recordingId, out waitUT))
                return true;
            LandingAfterLaps landing = schedule.Landing;
            waitUT = landing?.Wait?.HoldUT ?? double.NaN;
            return landing?.Wait != null && landing.PlaysOn(recordingId);
        }

        internal override bool LeavesOutDroppedStage(int index, long launch)
            => schedule.LeavesOutDroppedStage(index, launch);

        internal override LoopPathTurn PathTurn => schedule.PathTurn;
        internal override LoopPathTurn PathTurnOf(string recordingId) => schedule.PathTurnOf(recordingId);
        internal override bool TurnsItsPathAt(double ut) => schedule.TurnsItsPathAt(ut);
        internal override bool ComesTurnedToDock(double ut, double dockUT) => schedule.ComesTurnedToDock(ut, dockUT);
        internal override LoopPathTurn.Wait PathWait(double ut, double loopUT, int member)
            => schedule.TryResolveActiveLaunch(ut, out double launchUT, out long launch)
                ? schedule.PathWait(launch, loopUT, (ut - launchUT) - (loopUT - spanStartUT), member) : default(LoopPathTurn.Wait);
        internal override bool AimsItsCoasts => schedule.AimsItsCoasts;
        internal override bool TryGetAimedLaunch(long launch, out MoonTurn moon, out MoonLaunch aim)
            => schedule.TryGetAimedLaunch(launch, out moon, out aim);
        internal override bool AimsItsWaysDown => schedule.WaysDown.Count > 0;
        internal override IAimedLaunch WithWaysDown(long launch, IAimedLaunch onTheWay, ref double offsetSeconds)
            => schedule.WithWaysDown(launch, spanStartUT, onTheWay, ref offsetSeconds);
        internal override double MinIntervalSeconds => schedule.MinIntervalSeconds;
        internal override double MaxIntervalSeconds => schedule.MaxIntervalSeconds;
        internal override bool AllWithinTolerance => schedule.AllLaunchesWithinTolerance;
    }
}
