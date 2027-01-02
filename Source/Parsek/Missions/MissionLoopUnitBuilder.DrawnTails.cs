using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A looped or route ship is drawn all through its flight (owner ruling 2026-12-26): where nobody recorded it, and
    // after its last recording, its ghost goes on past the recording's end (LoopTails).
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>Shorter than one drawn frame: the next recording takes over in time.</summary>
        internal const double MinDrawnTailSeconds = 0.02;

        /// <summary>
        /// <paramref name="windows"/> with the time each ship is drawn past the end of a recording: up to the start of its
        /// next one, and after its last one to <paramref name="spanEndUT"/> when it flew on. Called after every launch is
        /// timed, because a tail is drawn and never timed. No tail for a recording the mission's selection cuts short, before
        /// one it leaves out, for a dropped stage, for a ship that was destroyed, recovered, docked or boarded, and for one of
        /// <paramref name="realStations"/>: that station stands in the world itself. With <paramref name="stationsRecordedAgain"/>
        /// one that the flight records again later is drawn up to there, and its window names it, so that every scene leaves the
        /// tail out while the real one is there (<see cref="GhostPlaybackLogic.IsStationTailHidden"/>), or names none when
        /// <paramref name="isElsewhere"/> says that the real one of that recording was moved; after its last recording it
        /// has none all the same. A ship that goes on in a unit of its own
        /// (<paramref name="parted"/>) is drawn here until its first recording there. A recording that a launch draws less of
        /// than the mission's <paramref name="selected"/> windows hold is of a ship the flight left: it goes on as long as that
        /// ship was recorded. The given windows themselves when there is no tail. Pure.
        /// </summary>
        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> WithDrawnTails(
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, MissionStructure structure,
            IReadOnlyList<Recording> committed, Dictionary<string, int> indexById, double spanEndUT,
            List<(uint Pid, string Guid)> realStations = null, List<LaunchPlan.PartedShip> parted = null,
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> selected = null, bool stationsRecordedAgain = false,
            Predicate<Recording> isElsewhere = null)
        {
            if (windows == null || structure == null || committed == null || indexById == null)
                return windows;
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> drawn = null;
            foreach (MissionThroughLine line in MissionThroughLineBuilder.Build(structure).ByHeadId.Values)
            {
                List<int> pieces = PiecesInOrder(line, committed, indexById);
                for (int p = 0; p < pieces.Count; p++)
                {
                    Recording rec = committed[pieces[p]];
                    bool isStation = IsOneOf(realStations, rec);
                    if (rec.IsDebris || !(FliesOn(rec) || rec.TerminalStateValue == null) || (isStation && !stationsRecordedAgain)
                        || !windows.TryGetValue(pieces[p], out GhostPlaybackLogic.LoopUnit.MemberWindow window)
                        || !(window.EndUT > window.StartUT))
                        continue;
                    int nextAt = p + 1 < pieces.Count ? pieces[p + 1] : -1;
                    Recording next = nextAt < 0 ? null : committed[nextAt];
                    double endUT = window.EndUT, untilUT = next == null && !isStation && FliesOn(rec) ? spanEndUT : double.NaN;
                    LaunchPlan.PartedShip apart = next == null ? null
                        : parted?.Find(s => s.MemberWindows.ContainsKey(nextAt) && !s.MemberWindows.ContainsKey(pieces[p]));
                    if (apart != null)
                    {
                        endUT = Math.Max(endUT, rec.EndUT);
                        untilUT = apart.MemberWindows[nextAt].StartUT;
                    }
                    else if (window.EndUT < rec.EndUT - LoopTiming.BoundaryEpsilon)
                    {
                        if (isStation || selected == null || !selected.TryGetValue(pieces[p], out GhostPlaybackLogic.LoopUnit.MemberWindow whole)
                            || whole.EndUT < rec.EndUT - LoopTiming.BoundaryEpsilon)
                            continue;
                        Recording last = committed[pieces[pieces.Count - 1]];
                        untilUT = FliesOn(last) ? spanEndUT : Math.Min(spanEndUT, last.EndUT);
                    }
                    else if (next != null && windows.TryGetValue(nextAt, out GhostPlaybackLogic.LoopUnit.MemberWindow after) && after.EndUT > window.EndUT)
                        untilUT = after.StartUT;
                    if (!(untilUT - endUT > MinDrawnTailSeconds))
                        continue;
                    drawn = drawn ?? new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>(windows);
                    drawn[pieces[p]] = new GhostPlaybackLogic.LoopUnit.MemberWindow(
                        window.StartUT, untilUT, endUT, next?.RecordingId, stationTail: isStation && isElsewhere?.Invoke(rec) != true ? StationTailOf(rec) : null);
                }
            }
            return drawn ?? windows;
        }

        /// <summary>
        /// <paramref name="windows"/> with the moment between two recordings of one ship, at a dock, undock, EVA or boarding or
        /// between two pieces of a chain, on each member that ends there (<see cref="SeamCarry.BuildLinks"/>). A member the
        /// mission cuts short is not at its seam, and a recording the mission leaves out takes nothing over. Each member also
        /// names those that take its ship over where its window ends, if all have begun by then. The given
        /// windows themselves when there is no seam. Pure.
        /// </summary>
        internal static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> WithSeams(
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, IReadOnlyList<Recording> committed)
        {
            if (windows == null || committed == null)
                return windows;
            var rows = new List<int>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> of in windows)
                if (of.Key >= 0 && of.Key < committed.Count && committed[of.Key] != null && of.Value.EndUT > of.Value.StartUT)
                    rows.Add(of.Key);
            Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> held = null;
            void TakesOver(int from, int[] next)
            {
                double endUT = windows[from].EndUT;
                // One of them begins a moment later: until then this one alone shows that ship.
                if (Array.Exists(next, s => windows[s].StartUT > endUT + LoopTiming.BoundaryEpsilon))
                    return;
                next = Array.FindAll(next, s => s != from && windows[s].StartUT <= endUT + LoopTiming.BoundaryEpsilon
                    && windows[s].EndUT > endUT + LoopTiming.BoundaryEpsilon);
                if (next.Length == 0 || endUT < committed[from].EndUT - LoopTiming.BoundaryEpsilon)
                    return;
                held = held ?? new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>(windows);
                held[from] = held[from].TakenOverAtItsEnd(next);
            }
            var seamless = new Dictionary<int, int>();
            List<SeamCarryLink> links = SeamCarry.BuildLinks(rows.ConvertAll(row => committed[row]), seamless);
            foreach (KeyValuePair<int, int> cut in seamless)
                TakesOver(rows[cut.Key], new[] { rows[cut.Value] });
            foreach (int row in rows)
                if (windows[row].NextRecordingId != null && windows[row].StationTail == null)
                    TakesOver(row, rows.FindAll(next => committed[next].RecordingId == windows[row].NextRecordingId).ToArray());
            foreach (SeamCarryLink link in links)
            {
                int from = rows[link.From];
                GhostPlaybackLogic.LoopUnit.MemberWindow window = windows[from];
                // A ship that broke up ends with its explosion.
                if (link.Successors != null && window.NextRecordingId == null
                    && (committed[from].TerminalStateValue != TerminalState.Destroyed || LinkedOldTip.Is(committed[from], committed)))
                    TakesOver(from, Array.ConvertAll(link.Successors, s => rows[s]));
                // A window that is cut short ends before the seam, one with a tail is drawn through it.
                if (link.Successors == null || Math.Abs(window.EndUT - committed[from].EndUT) > LoopTiming.BoundaryEpsilon
                    || !(link.FirstUT > link.FromUT)
                    || !Array.Exists(link.Successors, s => windows[rows[s]].StartUT <= link.UntilUT + LoopTiming.BoundaryEpsilon))
                    continue;
                held = held ?? new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>(windows);
                held[from] = held[from].Held(link.FromUT, link.FirstUT);
            }
            return held ?? windows;
        }

        // Asked only for a station the flight records again. The real one, not the one a loop is timed by (StationsAsFlown), and
        // where the flight left it last: that recording may be on another line than `rec`, which can go on as the ship's own.
        private static bool IsStationElsewhere(
            Mission mission, RecordingTree tree, Recording rec, IReadOnlyList<Recording> committed, Dictionary<string, int> indexById, IBodyInfo bodies)
        {
            Recording last = rec;
            foreach (string id in tree.Recordings.Keys)
                if (indexById.TryGetValue(id, out int at) && committed[at] is Recording other && other.EndUT > last.EndUT
                    && MissionPeriodicity.IsSameAnchorIdentity(rec.VesselPersistentId, rec.RecordedVesselGuid, other.VesselPersistentId, other.RecordedVesselGuid))
                    last = other;
            IStationGeometrySource live = bodies is StationsAsFlown flown ? flown.RealOnes : bodies as IStationGeometrySource;
            if (live == null || !StationTailPlace.IsElsewhere(
                    last, live.ReadStationOrbit(last.VesselPersistentId, last.RecordedVesselGuid), out string why))
                return false;
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Mission", "station-tail-elsewhere|" + mission.Id + "|" + last.RecordingId + "|" + why,
                    $"MissionLoopUnit: mission='{mission.Name}' the real '{last.VesselName}' was moved ({why}): its ghost is drawn between two visits",
                    300.0);
            return true;
        }

        // Who the real one is: the vessel of the recording that is drawn on. An undock gives a station a new id, and the save's
        // links join it to the one the ship docked with.
        private static LoopStationApproachPlan StationTailOf(Recording rec) => new LoopStationApproachPlan
        {
            Mode = StationApproachMode.TimingOnly, StationPid = rec.VesselPersistentId, StationGuid = rec.RecordedVesselGuid,
            StationName = rec.VesselName,
        };

        /// <summary>The stations the flight starts from and docks with that are no ship of the mission: a recording of one is
        /// a few seconds beside it, and the station itself is in the world.</summary>
        internal static List<(uint Pid, string Guid)> StationsOfOtherMissions(
            MissionTrip trip, RecordingTree tree, Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            IReadOnlyList<Recording> committed)
        {
            var stations = new List<(uint Pid, string Guid)>();
            if (trip != null && trip.StartStationPid != 0)
                stations.Add((trip.StartStationPid, trip.StartStationGuid));
            foreach (StationMeetingCandidate dock in StationMeetingDiagnostic.FindForeignDocks(tree, windows, committed))
                stations.Add((dock.StationPid, dock.StationGuid));
            return stations;
        }

        private static bool IsOneOf(List<(uint Pid, string Guid)> stations, Recording rec)
            => stations != null && stations.Exists(s => MissionPeriodicity.IsSameAnchorIdentity(
                s.Pid, s.Guid, rec.VesselPersistentId, rec.RecordedVesselGuid));

        private static List<int> PiecesInOrder(
            MissionThroughLine line, IReadOnlyList<Recording> committed, Dictionary<string, int> indexById)
        {
            var pieces = new List<int>();
            foreach (string id in line.MemberLegIds)
                if (id != null && indexById.TryGetValue(id, out int at) && committed[at] != null)
                    pieces.Add(at);
            pieces.Sort((a, b) =>
            {
                int byStart = committed[a].StartUT.CompareTo(committed[b].StartUT);
                return byStart != 0 ? byStart : a.CompareTo(b);
            });
            // A recording cut at a joint can leave a piece of no length that starts with the next one. Nothing of the ship is
            // drawn in it, so it does not take over from the piece before. The last one says how the ship ended.
            for (int p = pieces.Count - 2; p >= 0; p--)
            {
                Recording rec = committed[pieces[p]];
                if (!(rec.EndUT > rec.StartUT) && (FliesOn(rec) || rec.TerminalStateValue == null))
                    pieces.RemoveAt(p);
            }
            return pieces;
        }

        private static bool FliesOn(Recording rec)
            => rec.TerminalStateValue == TerminalState.Orbiting || rec.TerminalStateValue == TerminalState.SubOrbital
                || rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed;
    }
}
