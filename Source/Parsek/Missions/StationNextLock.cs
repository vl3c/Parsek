using System.Collections.Generic;

namespace Parsek
{
    // The live reading of the station a supply route or a loop flies on to from its destination
    // (docs/dev/plans/plan-one-wait-schedule.md 4.4), read once per build of the mission beside the start station's and the destination's (StationOriginLock,
    // StationPhaseLock). It times the ladder's last leg (StationLadder.AppendNextConstraint) and
    // feeds the Logistics hold (StationLoopCancel keeps it, RouteStationOrbitGate reads it).
    // Nothing is stored.
    internal static class StationNextLock
    {
        /// <summary>The <see cref="StationLockMemo"/> key of a mission's next station reading.
        /// Pure.</summary>
        internal static string MemoKey(string missionId) => (missionId ?? "") + "|next";

        /// <summary>The station of <paramref name="trip"/> after the destination whose recorded dock the
        /// launches of <paramref name="mission"/> wait for: a supply route's own
        /// (<see cref="Mission.RouteNextDockUT"/>), a loop's the next one of its trip. Pure.</summary>
        internal static StationLockFocus FocusFor(Mission mission, MissionTrip trip)
        {
            return mission == null || trip == null ? StationLockFocus.None
                : TripTiming.KnowsItsStations(mission) ? trip.FocusAt(mission.RouteNextDockUT) : trip.NextFocus;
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
