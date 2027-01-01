using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// How the windows of a flight round the Sun are aimed at the moons of its target that a turn alone does not lead
    /// to: what the resolver asks of it. Those that read it out of the recordings are <c>MoonArrivalAim</c> (one moon),
    /// <c>MoonOfAMoonArrivalAim</c> and <c>MoonsArrivalAim</c> (several); the re-aim code names only this, so it does not come to depend on the
    /// recordings through its plan.
    /// </summary>
    internal interface IMoonAim
    {
        /// <summary>The aim of the window that reaches the planet's edge so much later than recorded
        /// (<see cref="LandingTurnHold.Terms.ArrivalShiftSeconds"/>).</summary>
        IMoonWindowAim InWindow(double arrivalShiftSeconds);

        /// <summary>Everything the answers hang on that differs between two plans of the same recordings, for the
        /// name a window's result is kept under (<see cref="ReaimWindowDigest"/>).</summary>
        IEnumerable<double> TellsApart { get; }
    }

    /// <summary>Such a window of a flight that docks with stations round those moons.</summary>
    internal interface IMoonStationsInWindow
    {
        /// <summary>Whether every path of the window finds that station in its place. They all find the same ones.</summary>
        bool MeetsStation(uint pid);
    }

    /// <summary>An aim whose launches may wait docked at several stations, so that a later one can come to a station first.</summary>
    internal interface IMoonDocksInOrder
    {
        /// <summary>The recorded instants of those docks; null for launches that do not wait so.</summary>
        IReadOnlyList<double> DockUTsAfterWaits { get; }

        /// <summary>For a launch that was under way when this was built: whether a later one came to a station first, as it was
        /// decided then. Null for every other. Its argument is that of <see cref="IMoonAim.InWindow"/>.</summary>
        bool? WasOvertaken(double arrivalShiftSeconds);

        /// <summary>Says so for a launch, so that the next build keeps to it.</summary>
        void NoteOvertaken(double arrivalShiftSeconds, bool isOvertaken);
    }

    /// <summary>Everything flown round the planet from <see cref="FromUT"/> on is turned so many degrees further than the
    /// way in.</summary>
    internal struct WayOn
    {
        public double FromUT, ExtraDegrees;
    }

    /// <summary>A window whose ship waits docked at several stations one after the other: its path is turned anew after each.</summary>
    internal interface IMoonWaysOn
    {
        /// <summary>In the order flown; empty where nothing waits so.</summary>
        IReadOnlyList<WayOn> WaysOn(double pathDeg);
    }

    /// <summary>The same in one window. All angles are the turn of the path about the planet's axis, in degrees from
    /// the recorded flight.</summary>
    internal interface IMoonWindowAim
    {
        /// <summary>The turns that lead to every moon, the soonest first, where only these do; null where any turn may be
        /// asked for.</summary>
        IReadOnlyList<double> OnlyTurns { get; }

        /// <summary>Whether every ship can be aimed at its moon on a path turned by <paramref name="pathDeg"/>, for a
        /// burn it may make.</summary>
        bool Meets(double pathDeg);

        /// <summary>Whether they can for any burn at all, short of doubling back at the moon's edge: for a launch that
        /// would jump at the planet's edge otherwise.</summary>
        bool Reaches(double pathDeg);

        /// <summary>The sharpest corner at a moon's edge on such a path, as the step of the ship's velocity against the moon
        /// there over its speed (2 is straight back); infinite where the path leads nowhere.</summary>
        double SharpestEdgeStep(double pathDeg);

        /// <summary>How many times its limit the dearest burn on such a path is, or the sharpest corner, to choose the least
        /// of several that are over it; infinite where the path leads nowhere.</summary>
        double OverTheLimit(double pathDeg);

        /// <summary>The bodies whose orbits turn on such a path, <paramref name="planet"/> and its moons, each by its
        /// own angle.</summary>
        TurnedBodies BodiesAt(string planet, double pathDeg);

        /// <summary>How many degrees further than the path the way on turns from <paramref name="fromUT"/> on: that of a
        /// ship that waits there in the orbit it flies. 0 for one that does not.</summary>
        double WayOnExtraDegrees(double pathDeg, out double fromUT);

        /// <summary>The orbits of a recording, already turned by <paramref name="pathDeg"/>, with its coasts to and
        /// from the moons aimed again; or the list itself.</summary>
        List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg);

        /// <summary>The recording as it is before that turn, its samples on those coasts moved onto them; or itself. What
        /// <see cref="WayOnExtraDegrees"/> turns further is left to the clock's turn (<c>LaunchSideTurn</c>).</summary>
        IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg);

        /// <summary>Whether such a path leads to the moon at a time when the station there that the flight waits for too
        /// (<see cref="ReaimMissionPlan.NextStation"/>) is not in its place.</summary>
        bool MissesTheStation(double pathDeg);

        /// <summary>The words that say what a window turned by <paramref name="pathDeg"/> asks of its ships.</summary>
        string Describe(double pathDeg);
    }
}
