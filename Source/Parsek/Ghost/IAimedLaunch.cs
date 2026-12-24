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
    }
}
