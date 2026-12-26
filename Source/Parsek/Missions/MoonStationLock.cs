using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The live reading of the station a flight round the Sun docks with round a moon of its target. The launches
    /// are timed to the moon; the turn of each path is then taken so that this station is at the dock too
    /// (<see cref="Parsek.Reaim.LandingTurnHold.Terms.TurnsOntoItsGround"/>). Read for itself, because a flight that
    /// also docks round the planet meets two stations, and the station lock then names neither.
    /// </summary>
    internal static class MoonStationLock
    {
        /// <summary>The <see cref="StationLockMemo"/> key of a mission's reading of it. Pure.</summary>
        internal static string MemoKey(string missionId) => (missionId ?? "") + "|moon";

        /// <summary>
        /// The first station outside the mission it docks with round <paramref name="moon"/> after
        /// <paramref name="arrivalUT"/>, read at that dock against the live one
        /// (<see cref="StationOriginLock.ReadDock"/>, with its states); <see cref="StationLockState.NoStation"/>
        /// when there is none, <see cref="StationLockState.NotEvaluated"/> without live orbits.
        /// </summary>
        internal static StationLockResult Read(
            string moon, double arrivalUT, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> timingWindows,
            IReadOnlyList<Recording> committed, IStationGeometrySource source)
        {
            var none = new StationLockResult
            {
                State = source == null || tree == null ? StationLockState.NotEvaluated : StationLockState.NoStation,
                LeadSeconds = double.NaN, ToleranceSeconds = double.NaN, BiasSeconds = double.NaN,
            };
            if (none.State == StationLockState.NotEvaluated || string.IsNullOrEmpty(moon))
                return none;
            foreach (StationMeetingCandidate dock in StationMeetingDiagnostic.FindForeignDocks(tree, timingWindows, committed))
            {
                if (!(dock.UT > arrivalUT))
                    continue;
                StationLockResult read = StationOriginLock.ReadDock(
                    new StationLockFocus { StationPid = dock.StationPid, StationGuid = dock.StationGuid, DockUT = dock.UT },
                    "the dock round the moon did not resolve", tree, timingWindows, committed, source);
                if (read.HaveMeeting && string.Equals(read.Meeting.BodyName, moon, StringComparison.Ordinal))
                    return read;
            }
            return none;
        }

        /// <summary>The clock of a station that is where the recording left it; none for any other
        /// reading. Pure.</summary>
        internal static Parsek.Reaim.LandingTurnHold.PlaceAtMoon ClockOf(in StationLockResult read)
            => read.Match.Class == StationOrbitClass.Match && read.HaveMeeting && read.Match.PeriodSeconds > 0.0
                    && !double.IsInfinity(read.Match.PeriodSeconds) && !double.IsNaN(read.Match.BiasSeconds)
                ? new Parsek.Reaim.LandingTurnHold.PlaceAtMoon
                {
                    PeriodSeconds = read.Match.PeriodSeconds, AheadSeconds = read.Match.BiasSeconds, KeepsItsDirection = true,
                }
                : default(Parsek.Reaim.LandingTurnHold.PlaceAtMoon);
    }
}
