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

    // The station approach hide (owner ruling Q4 of the looped station dock: the ghost docks and
    // disappears), shared by every scene that draws a mission loop unit: the flight engine's 3D
    // ghost, the flight map and Tracking Station surfaces (they all read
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
        /// the live station exists (it docked early and is hidden for the rest of its window).
        /// False on a unit with no plan, on an overlapping unit (its members never take the
        /// approach), and for every other member. <paramref name="live"/> is asked only for a
        /// member the rule would hide, so a frame with no candidate scans no vessel list.
        /// Pure over <paramref name="live"/>.
        /// </summary>
        internal static bool IsUnitMemberHiddenByStationApproach(
            LoopUnit unit, int memberIndex, double currentUT, double spanLoopUT,
            IStationApproachLiveQuery live)
        {
            LoopStationApproachPlan plan = unit.StationApproach;
            if (plan == null || live == null || memberIndex < 0 || UnitMemberOverlaps(unit))
                return false;
            if (memberIndex == plan.CarrierIndex)
                return plan.Mode == StationApproachMode.TimingOnly
                    && GhostPlaybackEngine.ResolveStationApproachFrame(unit, memberIndex, currentUT, spanLoopUT).Stretch
                        == StationApproachStretch.Docked
                    && live.IsStationLive(plan, currentUT);
            return IsAfterDockMemberHiddenByStation(plan, memberIndex, currentUT, live);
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

            internal static readonly Func<SceneStationHideLine, string> Format = s =>
                "scene station hide: member=#" + s.Index.ToString(CultureInfo.InvariantCulture)
                    + (s.Carrier ? " (timing-only carrier docked early)" : " (after the dock)")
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
