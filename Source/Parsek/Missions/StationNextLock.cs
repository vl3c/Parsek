using System.Collections.Generic;

namespace Parsek
{
    // The live reading of the station a supply route flies on to from its destination
    // (docs/dev/plans/plan-one-wait-schedule.md 4.4), read once per build of the route's backing
    // mission beside the start station's and the destination's (StationOriginLock,
    // StationPhaseLock). It times the ladder's last leg (StationLadder.AppendNextConstraint) and
    // feeds the Logistics hold (StationLoopCancel keeps it, RouteStationOrbitGate reads it).
    // Nothing is stored.
    internal static class StationNextLock
    {
        /// <summary>The <see cref="StationLockMemo"/> key of a mission's next station reading.
        /// Pure.</summary>
        internal static string MemoKey(string missionId) => (missionId ?? "") + "|next";

        /// <summary>The next station of <paramref name="trip"/> and its recorded dock, for a mission
        /// whose launches wait for it (<see cref="Mission.RouteWaitsForNextStation"/>): the first one
        /// after the docked wait. Unset for every other mission. Pure.</summary>
        internal static StationLockFocus FocusFor(Mission mission, MissionTrip trip)
        {
            if (mission == null || trip == null || !mission.RouteWaitsForNextStation)
                return StationLockFocus.None;
            StationLadderStay stay = mission.RouteLadderStay;
            return trip.NextFocusAfter(stay.IsSet ? stay.EndUT : double.NaN);
        }

        /// <summary>Reads the next station at its recorded dock (<paramref name="next"/>) against the
        /// live one, by the rule and with the states of the return dock's
        /// (<see cref="StationOriginLock.ReadDock"/>).</summary>
        internal static StationLockResult Read(
            in StationLockFocus next, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> timingWindows,
            IReadOnlyList<Recording> committed, IStationGeometrySource source)
        {
            if (source == null || tree == null || !next.IsSet)
                return new StationLockResult
                {
                    State = StationLockState.NotEvaluated,
                    LeadSeconds = double.NaN,
                    ToleranceSeconds = double.NaN,
                    BiasSeconds = double.NaN,
                };
            return StationOriginLock.ReadDock(
                next, "next station's dock point unresolved", tree, timingWindows, committed, source);
        }
    }
}
