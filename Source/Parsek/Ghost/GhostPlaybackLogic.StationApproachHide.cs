using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Whether the live station a <see cref="LoopStationApproachPlan"/> docks with exists this
    /// frame. The flight engine answers it through its positioner (one read per frame); the map,
    /// Tracking Station and Space Center answer it through <see cref="SceneStationLiveQuery"/>.
    /// </summary>
    internal interface IStationApproachLiveQuery
    {
        bool IsStationLive(LoopStationApproachPlan plan, double frameUT);
    }

    // The station approach hide (the docked pair and the pieces that are the station are left out while
    // the live station exists: they would show it twice), shared by every scene that draws a mission loop
    // unit: the flight engine's 3D ghost, the flight map and Tracking Station surfaces (they all read
    // ResolveTrackingStationSampleUT: the ghost map vessel, its icon and orbit line, the markers and
    // the polyline) and the Space Center ghost. One predicate, so a member hidden in flight is never
    // drawn beside the live station on the map.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// True when the station approach rule hides member <paramref name="memberIndex"/> of
        /// <paramref name="unit"/> this frame, whatever its window says: a member after the dock
        /// (<see cref="LoopStationApproachPlan.HiddenAfterDockMembers"/>) while the live station
        /// exists, or the carrier of a timing-only plan whose skewed clock reached the dock while
        /// the live station exists (it docked early and is hidden for the rest of its window), or a station
        /// of another mission past the end of its recording (<see cref="IsStationTailHidden"/>).
        /// False on a unit with neither, on an overlapping unit (its members never take the
        /// approach), and for every other member. <paramref name="live"/> is asked only for a
        /// member the rule would hide, so a frame with no candidate scans no vessel list.
        /// Pure over <paramref name="live"/>.
        /// </summary>
        internal static bool IsUnitMemberHiddenByStationApproach(
            LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT,
            IStationApproachLiveQuery live)
            => IsUnitMemberHiddenByStationApproach(unit, memberIndex, currentUT, spanLoopUT, live, out _);

        /// <summary>The same, with the approach whose station hides the member
        /// (<paramref name="hiding"/>, null when none does): on a run with two approaches the one
        /// the member flies, else the first whose dock it comes after.</summary>
        internal static bool IsUnitMemberHiddenByStationApproach(
            in LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT,
            IStationApproachLiveQuery live, out LoopStationApproachPlan hiding)
        {
            hiding = null;
            if (!StationMayHideMembers(unit, currentUT) || memberIndex < 0 || UnitMemberOverlaps(unit))
                return false;
            if (IsStartStationPieceHiddenByCircling(unit, memberIndex, currentUT, spanLoopUT))
                return true;
            if (IsStationTailHidden(unit, memberIndex, currentUT, spanLoopUT, live, out hiding))
                return true;
            if (unit.StationApproach == null || live == null)
                return false;
            LoopStationApproachPlan plan = unit.StationApproachOf(memberIndex);
            bool hidden;
            if (plan != null)
            {
                hidden = plan.Mode == StationApproachMode.TimingOnly
                    && GhostPlaybackEngine.ResolveStationApproachFrame(unit, memberIndex, currentUT, spanLoopUT).Stretch
                        == StationApproachStretch.Docked
                    && live.IsStationLive(plan, currentUT);
            }
            else
            {
                plan = FindAfterDockApproach(unit, memberIndex, currentUT, spanLoopUT);
                hidden = IsAfterDockMemberHiddenByStation(plan, memberIndex, currentUT, live);
            }
            hiding = hidden ? plan : null;
            return hidden;
        }

        /// <summary>Whether any member of <paramref name="unit"/> can be hidden for a live station: a
        /// destination it docks to, one that is drawn on past its recording, or the start station when the
        /// launch active now circles away from it. Pure.</summary>
        internal static bool StationMayHideMembers(in LoopUnit unit, double currentUT)
            => unit.StationApproach != null || unit.HasStationTails || TryFindCirclingWait(unit, currentUT, double.NaN, out _);

        /// <summary>
        /// True when member <paramref name="memberIndex"/> is a station of another mission, drawn on past the end of its
        /// recording until the flight records it again, and the real one is there (rules, The ship is always drawn: a station
        /// recorded in the flight is left out for as long as the real one is there). A real one that was moved hides nothing:
        /// it is given no such stretch when the loop is planned (<see cref="StationTailPlace"/>), and one the loop is timed by
        /// is flown to as recorded (<see cref="LoopStationApproachPlan.AsRecorded"/>).
        /// Pure over <paramref name="live"/>, which is asked only in the tail.
        /// </summary>
        internal static bool IsStationTailHidden(
            in LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT,
            IStationApproachLiveQuery live, out LoopStationApproachPlan hiding)
        {
            hiding = null;
            LoopStationApproachPlan tail = unit.StationTailAt(memberIndex, spanLoopUT);
            if (tail == null || live == null)
                return false;
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.AsRecorded && MissionPeriodicity.IsSameAnchorIdentity(
                        plan.StationPid, plan.StationGuid, tail.StationPid, tail.StationGuid))
                    return false;
            if (live.IsStationLive(tail, currentUT))
                hiding = tail;
            return hiding != null;
        }

        /// <summary>
        /// The after-dock half of <see cref="IsUnitMemberHiddenByStationApproach"/>: member
        /// <paramref name="memberIndex"/> descends from the dock and the live station exists.
        /// Pure over <paramref name="live"/>.
        /// </summary>
        internal static bool IsAfterDockMemberHiddenByStation(
            LoopStationApproachPlan plan, int memberIndex, double currentUT, IStationApproachLiveQuery live)
            => plan != null && live != null
                && plan.IsHiddenAfterDock(memberIndex)
                && live.IsStationLive(plan, currentUT);

        /// <summary>
        /// The approach whose dock hides member <paramref name="memberIndex"/> of
        /// <paramref name="unit"/> while its station lives: the first one it comes after, of those
        /// the active launch meets (<see cref="LaunchMeetsStation"/>); null for none. The member
        /// decides, not the clock: the station's own piece an undock leaves behind stays hidden
        /// while the ship flies on to its next dock. One exception (<see cref="IsAtItsReplayNow"/>). Pure.
        /// </summary>
        internal static LoopStationApproachPlan FindAfterDockApproach(
            in LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT)
        {
            for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                if (plan.IsHiddenAfterDock(memberIndex) && LaunchMeetsStation(unit, plan, currentUT)
                    && !IsAtItsReplayNow(unit, plan, memberIndex, currentUT, spanLoopUT))
                    return plan;
            return null;
        }

        // A station docked with twice has every later row of it hidden for the first dock. Where the ship meets it as recorded the
        // next time (the real one was moved since), those rows are drawn: from the way to that dock on, and all that come after it.
        private static bool IsAtItsReplayNow(
            in LoopUnit unit, LoopStationApproachPlan left, int memberIndex, double currentUT, double spanLoopUT)
        {
            for (LoopStationApproachPlan plan = left.Next; plan != null; plan = plan.Next)
                if ((spanLoopUT >= plan.RampStartUT || Array.IndexOf(plan.HiddenAfterDockMembers ?? Array.Empty<int>(), memberIndex) >= 0)
                    && (plan.AsRecorded || !LaunchMeetsStation(unit, plan, currentUT))
                    && MissionPeriodicity.IsSameAnchorIdentity(plan.StationPid, plan.StationGuid, left.StationPid, left.StationGuid))
                    return true;
            return false;
        }

        /// <summary>
        /// Whether the launch active at <paramref name="currentUT"/> brings the ship to
        /// <paramref name="plan"/>'s station. Always for the station the run is timed to; at a
        /// later dock only when the schedule has a time error for it, so a way back no wait could
        /// bring in is drawn as recorded, docked pair included. Pure over the unit.
        /// </summary>
        internal static bool LaunchMeetsStation(
            in LoopUnit unit, LoopStationApproachPlan plan, double currentUT)
            => !plan.IsLaterDock
                || TryGetStationLeftover(unit, plan, currentUT, out _, out _);

        /// <summary>The step (seconds) the map's approach skew moves in. The ghost map vessel's orbit
        /// is re-seeded at each change of the sample's distance from the live clock, so a lead whose
        /// skew ramps every frame moves it in steps this long (about 550 m along a low orbit).</summary>
        internal const double StationApproachMapStepSeconds = 0.25;

        /// <summary>
        /// The recorded UT the map and the Tracking Station draw a station approach's carrier at
        /// (<see cref="ResolveTrackingStationSampleUT"/>), so its icon, marker, orbit phase and line
        /// head meet the live station as the flight ghost does. In the lead it is the flight frame's
        /// own skewed UT. In the hand-over and final stretches the flight ghost is held on the live
        /// station, which the recorded path passes the launch's applied leftover ahead of the loop
        /// clock, so the whole skew is kept (what is left is the station's own miss distance) and
        /// <paramref name="docked"/> turns true once it reaches the dock; with the station gone the
        /// flight frame's UT is used there too. <paramref name="loopUT"/> for every other member,
        /// outside the approach and on an overlapping unit. The skew moves in
        /// <see cref="StationApproachMapStepSeconds"/> steps. <paramref name="live"/> is asked only
        /// in the hand-over and final stretches. In a direct hop's extra laps the skewed instant
        /// is one of the held clock's: the returned UT is then exactly the held one, and how far
        /// round the ship is goes to <paramref name="coastLeadSeconds"/>, so UT plus lead moves with
        /// the live clock and only the skew's steps move the sample against it. The lead is 0
        /// outside a hold and for every member but the carrier.
        /// Pure over <paramref name="live"/>.
        /// </summary>
        internal static double ResolveStationApproachMapUT(
            LoopUnit unit, int memberIndex, double currentUT, double loopUT,
            IStationApproachLiveQuery live, out bool docked, out double coastLeadSeconds)
        {
            docked = false;
            coastLeadSeconds = 0.0;
            LoopStationApproachPlan plan = unit.StationApproachOf(memberIndex);
            if (plan == null || UnitMemberOverlaps(unit))
                return loopUT;
            LoopStationApproachFrame frame =
                GhostPlaybackEngine.ResolveStationApproachFrame(unit, memberIndex, currentUT, loopUT);
            if (!frame.IsActive)
            {
                coastLeadSeconds = ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT);
                return loopUT;
            }
            if (frame.Stretch == StationApproachStretch.Docked)
                return frame.PositionUT;
            bool held = frame.IsLiveStretch && live != null && live.IsStationLive(plan, currentUT);
            double skew = held ? frame.AppliedLeftoverSeconds : frame.PositionUT - loopUT - frame.WrapSeconds;
            double steppedSkew = Math.Round(skew / StationApproachMapStepSeconds) * StationApproachMapStepSeconds;
            double mapUT;
            if (TryResolveHeldApproachTimeline(unit, currentUT, loopUT, out LoopApproachTimeline timeline))
            {
                mapUT = timeline.ToRecordedUT(timeline.NowUT + steppedSkew);
                coastLeadSeconds = timeline.CoastLeadAt(timeline.NowUT + steppedSkew);
            }
            else
            {
                mapUT = loopUT + frame.WrapSeconds + steppedSkew;
            }
            if (double.IsNaN(plan.DockUT) || mapUT < plan.DockUT)
                return mapUT;
            docked = held;
            return plan.DockUT;
        }

        /// <summary>
        /// The approach's timeline of a launch that holds its clock (a direct hop's extra laps), read
        /// the way <see cref="GhostPlaybackEngine.ResolveStationApproachFrame(in LoopUnit, int, double, double)"/>
        /// reads it. False for every other launch, and when the timeline does not play
        /// <paramref name="loopUT"/> now. Pure.
        /// </summary>
        private static bool TryResolveHeldApproachTimeline(
            in LoopUnit unit, double currentUT, double loopUT, out LoopApproachTimeline timeline)
        {
            timeline = LoopApproachTimeline.Recorded;
            if (!TryGetActiveCoastHolds(unit, currentUT, out _))
                return false;
            timeline = ResolveLaunchApproachTimeline(
                unit.Launches, currentUT, unit.SpanStartUT, unit.SpanEndUT, loopUT,
                ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT));
            return timeline.Active;
        }

        // The composed rate-limit keys of the scene hide line, one per member index, built once so
        // a hidden member's per-frame resolve allocates nothing.
        private static readonly Dictionary<int, string> sceneStationHideLogKeys = new Dictionary<int, string>();

        private struct SceneStationHideLine
        {
            internal int Index;
            internal long Cycle;
            internal double LoopUT;
            internal uint StationPid;
            internal bool Carrier;
            internal bool TimingOnly;

            internal static readonly Func<SceneStationHideLine, string> Format = s =>
                "scene station hide: member=#" + s.Index.ToString(CultureInfo.InvariantCulture)
                    + (s.Carrier
                        ? (s.TimingOnly ? " (timing-only carrier docked early)" : " (carrier on the station)")
                        : " (after the dock)")
                    + " cycle=" + s.Cycle.ToString(CultureInfo.InvariantCulture)
                    + " loopUT=" + s.LoopUT.ToString("F2", CultureInfo.InvariantCulture)
                    + " station pid=" + s.StationPid.ToString(CultureInfo.InvariantCulture)
                    + " is live (no map vessel, icon, orbit line, marker or Space Center ghost)";
        }

        /// <summary>The Verbose, rate-limited line of a member the map / Tracking Station / Space
        /// Center hides by the station approach rule (the engine logs its own "after-dock hide:" line).</summary>
        internal static void LogSceneStationApproachHide(
            int memberIndex, LoopStationApproachPlan plan, long unitCycle, double loopUT)
        {
            if (!ParsekLog.IsVerboseEnabled || plan == null)
                return;
            if (!sceneStationHideLogKeys.TryGetValue(memberIndex, out string key))
            {
                key = ParsekLog.ComposeKey(LoopStationAnchor.Tag,
                    "scene-station-hide-" + memberIndex.ToString(CultureInfo.InvariantCulture));
                sceneStationHideLogKeys[memberIndex] = key;
            }
            ParsekLog.VerboseRateLimitedComposed(LoopStationAnchor.Tag, key,
                new SceneStationHideLine
                {
                    Index = memberIndex,
                    Cycle = unitCycle,
                    LoopUT = loopUT,
                    StationPid = plan.StationPid,
                    Carrier = memberIndex == plan.CarrierIndex,
                    TimingOnly = plan.Mode == StationApproachMode.TimingOnly,
                },
                SceneStationHideLine.Format, 5.0);
        }

        /// <summary>Test seam: the live query the map, Tracking Station and Space Center read in
        /// place of <see cref="SceneStationLiveQuery.Shared"/>. Reset by
        /// <see cref="ResetForTesting"/>.</summary>
        internal static IStationApproachLiveQuery StationApproachLiveQueryOverrideForTesting;

        /// <summary>The live query of the scenes with no flight engine (and the flight map).</summary>
        internal static IStationApproachLiveQuery SceneStationApproachLiveQuery
            => StationApproachLiveQueryOverrideForTesting ?? SceneStationLiveQuery.Shared;
    }
}
