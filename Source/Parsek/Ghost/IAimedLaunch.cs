using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What aims the ships of a launch again: some of its coasts are not the recorded ones, so that it meets
    /// the planet's moon (<see cref="MoonTurn"/>) or arrives where its station is now
    /// (<see cref="StationApproachCoast"/>). The answers are of the recorded path, about the unturned planet,
    /// and the same objects for every reader of one launch.
    /// </summary>
    internal interface IAimedLaunch
    {
        /// <summary>The orbits recording <paramref name="recordingId"/> is drawn on by a flight launched
        /// <paramref name="offsetSeconds"/> after the recorded one, and <paramref name="coasts"/>, the aimed
        /// ones alone. False when none of its orbits is aimed again. <paramref name="recorded"/> may be the
        /// answer itself. Pure.</summary>
        bool TryGetAimedSegments(
            string recordingId, List<OrbitSegment> recorded, double offsetSeconds,
            out List<OrbitSegment> segments, out List<OrbitSegment> coasts);

        /// <summary><paramref name="recorded"/> as that flight draws it, or itself. Pure.</summary>
        IPlaybackTrajectory AimedTrajectory(IPlaybackTrajectory recorded, double offsetSeconds);

        /// <summary><paramref name="recorded"/> with the path of that flight where its samples off the orbits
        /// moved too (a burn, an approach), for the map: a read view, or itself.</summary>
        Recording DrawnRecording(Recording recorded, double offsetSeconds);

        /// <summary>How it turns what was flown round <paramref name="bodyName"/> into the orbit of a station there, about
        /// the path before its turn about the pole; null where it does not. Pure.</summary>
        TrajectoryMath.AxisTurn? TiltAt(string bodyName);
    }

    /// <summary>The coasts before a dock, aimed for each launch at the place its station has then
    /// (<see cref="LoopStationApproachPlan.Coast"/>).</summary>
    internal interface IStationCoast
    {
        /// <summary>What the launch flown <paramref name="offsetSeconds"/> after the recorded one is aimed at,
        /// its path turned as far as the station's body turns in <paramref name="turnedSeconds"/>. <paramref name="leftoverSeconds"/> is its time
        /// error at the station (positive: the ship is late). <paramref name="onTheWay"/>: what has aimed the launch before it
        /// comes there, null for nothing. Null when it flies the recorded coasts. The same object for the same launch.</summary>
        IStationCoastLaunch ForLaunch(double offsetSeconds, double turnedSeconds, double leftoverSeconds, IAimedLaunch onTheWay);
    }

    /// <summary>One launch of <see cref="IStationCoast"/>.</summary>
    internal interface IStationCoastLaunch : IAimedLaunch
    {
        /// <summary>Whether the aimed coasts bring the ship to the station on time, so that the approach has no
        /// time error left to take up.</summary>
        bool OnTime { get; }

        /// <summary>This launch flown after <paramref name="onTheWay"/>, what aims its ships at a moon before they come to
        /// the station (null for none). The same object for the same one.</summary>
        IAimedLaunch After(IAimedLaunch onTheWay);
    }
}
