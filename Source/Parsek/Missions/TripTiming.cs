using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Which stations time a mission's launches: the one place that decides between the trip read
    /// from the recording and the one a supply route knows from its cargo
    /// (<see cref="Mission.KnownTrip"/>). The two are never merged.
    /// </summary>
    internal static class TripTiming
    {
        internal const string Tag = "Mission";
        private const double LogSeconds = 60.0;

        /// <summary>True when <paramref name="mission"/> brings a trip of its own beside the one read: a
        /// supply route's backing mission. Pure.</summary>
        internal static bool KnowsItsStations(Mission mission)
        {
            return mission != null && StationLoopCancel.IsRouteBackingMissionId(mission.Id);
        }

        /// <summary>
        /// The trip whose stations time the launches of a supply route's <paramref name="mission"/>, null
        /// for none (a loop's: <see cref="MissionLoopUnitBuilder.LoopTripOf"/>):
        /// <paramref name="read"/>, or the known trip when the recording could not be read
        /// (<see cref="MissionTrip.Problem"/>) or does not show the route's own start, destination or next
        /// station (<see cref="MissionTrip.OtherVisitThan"/>): a route goes where it delivers, and a
        /// dock without cargo or without a Dock branch point must not move its timing. A station keeps
        /// the identity the route follows it by (<see cref="MissionTrip.WithIdentitiesOf"/>). Pure.
        /// </summary>
        internal static MissionTrip Deciding(Mission mission, MissionTrip read)
        {
            if (!KnowsItsStations(mission))
                return null;
            return IsReadable(read) && read.OtherVisitThan(mission.KnownTrip, mission.RouteNextDockUT) == null
                ? read.WithIdentitiesOf(mission.KnownTrip) : mission.KnownTrip;
        }

        /// <summary>
        /// Which stations are timed again at a dock back after a flight to another body: those round a planet. The way back to one round
        /// a moon goes by its planet each time, and what is flown at the moon turns with the moon, so both docks there are one stop. So
        /// are those round the Sun, which every other planet lies between. Pure.
        /// </summary>
        internal static Predicate<string> PartsDocksBackAt(IBodyInfo bodies)
            => body => bodies.ReferenceBodyName(body) is string sun && sun.Length > 0 && string.IsNullOrEmpty(bodies.ReferenceBodyName(sun));

        /// <summary>
        /// Reads the trip of <paramref name="mission"/>'s drawn part. A reader that throws gives a
        /// trip with a <see cref="MissionTripReader.ProblemThrew"/> problem, so it costs the build
        /// no more than a recording that cannot be read.
        /// </summary>
        internal static MissionTrip Read(
            Mission mission, RecordingTree tree,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, Predicate<string> partsDocksBackAt = null)
        {
            try
            {
                return MissionTripReader.Read(tree, memberWindows, committed, partsDocksBackAt);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(Tag, "mission-trip-threw|" + mission.Id,
                    $"Mission trip: mission='{mission.Name}' tree={tree?.Id ?? "?"} reading failed: " +
                    ex.GetType().Name + ": " + ex.Message, LogSeconds);
                return new MissionTrip { Problem = MissionTripReader.ProblemThrew };
            }
        }

        /// <summary>The one line a loop-unit build writes about the trip it read. Rate-limited Info
        /// when a route's own stations are used instead of it, or differ from it.</summary>
        internal static void Log(Mission mission, MissionTrip read)
        {
            string line = FormatLine(mission, read, out string verdict);
            if (verdict == null || verdict == "same")
                ParsekLog.Verbose(Tag, line);
            else
                ParsekLog.InfoRateLimited(Tag, "mission-trip|" + mission.Id + "|" + verdict, line, LogSeconds);
        }

        /// <summary><c>Mission trip: ...</c>, and for a route <c>route=same</c>,
        /// <c>route=differs: ...</c> (the read trip is used), <c>route=used</c> (its own stations
        /// are, the recording could not be read) or <c>route=used: ...</c> (they are, the recording
        /// shows another start, destination or next station). <paramref name="verdict"/> is what follows
        /// <c>route=</c>, null for a looped mission. Pure.</summary>
        internal static string FormatLine(Mission mission, MissionTrip read, out string verdict)
        {
            verdict = null;
            string line = $"Mission trip: mission='{mission.Name}' tree={mission.TreeId} " + (read?.ToString() ?? "none");
            if (!KnowsItsStations(mission))
                return line;
            verdict = VerdictOf(mission, read);
            return line + " route=" + verdict;
        }

        private static string VerdictOf(Mission mission, MissionTrip read)
        {
            if (!IsReadable(read))
                return "used";
            string visit = read.OtherVisitThan(mission.KnownTrip, mission.RouteNextDockUT);
            if (visit != null)
                return "used: " + visit;
            string difference = read.DifferenceFrom(mission.KnownTrip, mission.RouteNextDockUT);
            return difference == null ? "same" : "differs: " + difference;
        }

        private static bool IsReadable(MissionTrip read) => read != null && read.Problem == null;
    }
}
