using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which flight a row of the Missions window is. A flight that an older version saved as several
    /// missions (<see cref="JoinedFlight"/>) is the one row of the mission it was launched in; the later
    /// missions have none. Every mission stays in the save as it is, one per tree.
    /// <para>A part with a loop or a selection of its own keeps it: that flight keeps a row per mission
    /// until the loop is off and the selection whole. A loop or a selection made on the joined row is the
    /// whole flight's and says so (<see cref="Mission.FlightTreeId"/>).</para>
    /// </summary>
    internal static class MissionFlight
    {
        /// <summary>The flights of the committed trees saved as several missions.</summary>
        internal static JoinedFlight.Groups Flights()
            => JoinedFlight.GroupsOf(RecordingStore.CommittedTrees, EffectiveState.CurrentSupersedesOrEmpty());

        /// <summary>The id of the flight the row of <paramref name="mission"/> shows: the joined id where
        /// the row is a whole flight saved as several missions, else its own tree's.</summary>
        internal static string TreeIdOf(Mission mission)
        {
            if (mission == null)
                return null;
            string flown = FlownTreeId(mission, RecordingStore.CommittedTrees);
            if (JoinedTreeId.IsJoinedId(flown))
                return flown;
            string flight = Flights().FlightOf(mission.TreeId);
            return flight != null && JoinedTreeId.PartIndex(flight, mission.TreeId) == 0 && !AnyPartOnItsOwn(flight)
                ? flight : mission.TreeId;
        }

        /// <summary>The id of the flight the loop of <paramref name="mission"/> flies: the whole flight
        /// its loop or selection was made for while that still holds, else its own tree's.</summary>
        internal static string FlownTreeId(Mission mission, IReadOnlyList<RecordingTree> trees)
        {
            if (mission == null)
                return null;
            return mission.FlightTreeId != null
                && JoinedFlight.Holds(trees, mission.FlightTreeId, EffectiveState.CurrentSupersedesOrEmpty())
                ? mission.FlightTreeId : mission.TreeId;
        }

        /// <summary>The mission whose row shows <paramref name="mission"/>: itself, or the launch's
        /// mission of a flight it is a later part of.</summary>
        internal static Mission RowOf(Mission mission)
        {
            if (mission == null || HasOwnSettings(mission))
                return mission;
            string flight = Flights().FlightOf(mission.TreeId);
            int at = JoinedTreeId.PartIndex(flight, mission.TreeId);
            if (at <= 0)
                return mission;
            string[] parts = flight.Split(JoinedTreeId.Separator);
            for (int i = 0; i < at; i++)
            {
                Mission row = MissionStore.FindOriginalMission(parts[i]);
                if (row != null && JoinedTreeId.HasPart(TreeIdOf(row), mission.TreeId))
                    return row;
            }
            return mission;
        }

        /// <summary>The mission whose row shows the recordings of tree <paramref name="treeId"/>.</summary>
        internal static Mission RowOfTree(string treeId) => RowOf(MissionStore.FindOriginalMission(treeId));

        /// <summary>False for a later part of a flight that is the launch's one row.</summary>
        internal static bool HasRow(Mission mission) => ReferenceEquals(RowOf(mission), mission);

        /// <summary>The whole flight a Mission Rewatch of <paramref name="treeId"/> plays: the joined id
        /// where the tree holds the launch of a flight saved as several missions, whether or not that
        /// flight is one row.</summary>
        internal static string RewatchedTreeId(string treeId)
        {
            string flight = Flights().FlightOf(treeId);
            return JoinedTreeId.PartIndex(flight, treeId) == 0 ? flight : treeId;
        }

        /// <summary>The mission of the launch of the flight tree <paramref name="treeId"/> is a later part
        /// of, else null.</summary>
        internal static Mission LaunchOfLaterPart(string treeId)
        {
            string flight = Flights().FlightOf(treeId);
            return JoinedTreeId.PartIndex(flight, treeId) > 0 ? MissionStore.FindOriginalMission(flight) : null;
        }

        /// <summary>A loop or a selection that is not the whole mission.</summary>
        internal static bool HasOwnSettings(Mission mission)
            => mission != null && (mission.LoopPlayback || mission.ExcludedIntervalKeys.Count > 0
                || mission.IncludedForeignDockLinkIds.Count > 0);

        private static bool AnyPartOnItsOwn(string flight)
        {
            foreach (string part in flight.Split(JoinedTreeId.Separator))
                if (HasOwnSettings(MissionStore.FindOriginalMission(part)))
                    return true;
            return false;
        }

        /// <summary>Call before the loop or the selection of <paramref name="mission"/> changes: on a
        /// joined row the change is for the whole flight.</summary>
        internal static void BeforeSettingChange(Mission mission)
        {
            if (mission == null || mission.IsRouteOwned || JoinedTreeId.IsJoinedId(mission.TreeId))
                return;
            string shown = TreeIdOf(mission);
            string flight = JoinedTreeId.IsJoinedId(shown) ? shown : null;
            if (string.Equals(flight, mission.FlightTreeId, StringComparison.Ordinal))
                return;
            ParsekLog.Info("Mission",
                $"Loop and selection of '{mission.Name}' (tree={mission.TreeId}) are for flight={flight ?? "its own tree"} " +
                $"(was {mission.FlightTreeId ?? "its own tree"})");
            mission.FlightTreeId = flight;
        }

        /// <summary>Call after it changed: with the loop off and the selection whole nothing is left to
        /// say which flight it is for.</summary>
        internal static void AfterSettingChange(Mission mission)
        {
            if (mission?.FlightTreeId == null || HasOwnSettings(mission))
                return;
            ParsekLog.Info("Mission",
                $"Loop off and selection whole for '{mission.Name}' (tree={mission.TreeId}): flight={mission.FlightTreeId} forgotten");
            mission.FlightTreeId = null;
        }
    }
}
