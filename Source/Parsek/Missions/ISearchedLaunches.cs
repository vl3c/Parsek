using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Launches that a search finds one after the other. A search is seconds of work, so it is done in small steps
    /// (<see cref="WorkOut"/>), and until it is over the next launch is not known. The launches do not hang on when the
    /// work was done.
    /// </summary>
    internal interface ISearchedLaunches
    {
        /// <summary>The body the aimed arcs go round.</summary>
        string RootBody { get; }
        int Count { get; }
        double LaunchUTOf(int index);
        LaunchTimingEntry TimingOf(int index);
        /// <summary>The last launch at or before <paramref name="liveUT"/>, -1 before the first.</summary>
        int IndexAt(double liveUT);
        /// <summary>True when the launch after <paramref name="liveUT"/> is known, or that there is none.</summary>
        bool IsKnownAfter(double liveUT);
        /// <summary>Works until <see cref="IsKnownAfter"/> or <paramref name="mayGoOn"/> says stop. True when anything new
        /// was found.</summary>
        bool WorkOut(double liveUT, Func<bool> mayGoOn);
    }

    /// <summary>How one launch draws the recordings of its mission, where that is not as recorded.</summary>
    internal interface ILaunchPath
    {
        /// <summary>The launch's turns, as body-fixed samples take them.</summary>
        LaunchCutClock Clock { get; }
        /// <summary>Recording <paramref name="member"/> of the committed list as this launch flies it; one that is over
        /// before it begins when it has no part in it.</summary>
        IPlaybackTrajectory Of(int member, IPlaybackTrajectory recorded);
        /// <summary>The same orbits for the map, which has only the recorded ones at hand. The list stays the same
        /// object as long as <paramref name="recorded"/> does.</summary>
        List<OrbitSegment> OrbitsOf(int member, List<OrbitSegment> recorded);
        /// <summary>True when the recording is on the way between two planets at <paramref name="recordedUT"/>: there it
        /// is on the launch's own orbits alone, whatever was recorded.</summary>
        bool FliesAnArcAt(string recordingId, double recordedUT);
        /// <summary>The same path for who asks beside the scenes, which keep what they were handed.</summary>
        ILaunchPath Beside();
        /// <summary>True for a ship beside a station round the body the arcs go round (the Sun) at
        /// <paramref name="recordedUT"/>: the launch is aimed at where that station is then.</summary>
        bool IsAimedAtStation(string bodyName, double recordedUT);
    }
}
