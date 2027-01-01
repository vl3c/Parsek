using System.Collections.Generic;

namespace Parsek
{
    /// <summary>Where a ship is beside a station at a recorded date, in the station's own axes (<c>at</c>).</summary>
    internal struct StandingLoopPlace
    {
        internal double RecordedUT;
        internal double X, Y, Z;
        /// <summary>Of the ship, beside that of the station.</summary>
        internal float RotationX, RotationY, RotationZ, RotationW;
    }

    /// <summary>
    /// A station of the same player that a ship of a way is drawn from for some of its parts (<c>BESIDE</c>, design 6.1), in
    /// place of its own path: the station as it stands in the game that shows it. Never a vessel of that game's own player.
    /// </summary>
    internal sealed class StandingLoopBeside
    {
        /// <summary>The flight that left the station there; null when that one is not shared.</summary>
        internal string RecordingId;
        /// <summary>Which of the launch's orbits the station flies on, for a game that shows no such station.</summary>
        internal int Orbit;
        /// <summary>The station goes by the clock of the ship, which flies faster or slower for a time (<see cref="StandingLoopLaunch.Hurries"/>):
        /// the one it leaves, which keeps its recorded place for as long as the ship is beside it.</summary>
        internal bool ByShipsClock;
        /// <summary>Which of the ship's others it is drawn from until it comes over to this one, from 1 and one before this; 0 for its own
        /// path.</summary>
        internal int From;
        /// <summary>The recorded dates between which the ship comes over from its own path; null for one that is there from the
        /// start.</summary>
        internal double? ComesFromUT, ComesUntilUT;
        /// <summary>The recorded dates between which it goes back to its own path.</summary>
        internal double? LeavesFromUT, LeavesUntilUT;
        /// <summary>For a launch aimed at where the station is now (<c>then</c>): the orbit the station was on when the ship was
        /// recorded, read at the recorded dates, and the station's place less that, in the frame of the orbits. With no station's
        /// recording it is the ship that let this one go, or the orbit it comes down from. On its own path
        /// the ship is moved along then: it is as far from the station as it was. Null for a path that is only turned.</summary>
        internal OrbitSegment? Then;
        internal double ThenX, ThenY, ThenZ;
        /// <summary>With <see cref="Then"/>, where no coast reaches the station: the recorded dates between which the ship slides over
        /// from its own path to where it is moved with the station, or back from there (<see cref="SlidesBack"/>). Null for a ship that
        /// is moved with it all the time.</summary>
        internal double? SlidesFromUT, SlidesUntilUT;
        internal bool SlidesBack;
        /// <summary>With the dates above, for a ship that circles before it is back on its own path (<c>circlesAside</c>): it circles as far beside
        /// that as the one place is from the other, in the frame of <see cref="Then"/>. The ship goes over to there from the station
        /// between the dates, or back to its own path from there (<see cref="SlidesBack"/>).</summary>
        internal StationAside? Aside;
        /// <summary>For a way in to a station on which its path is moved over to there by this between those dates, in place of a plain
        /// slide.</summary>
        internal StationWayIn? WayIn;
        /// <summary>With <see cref="Then"/>: the path of the ship moves with the station as it is so many seconds after the date of the
        /// ship's own clock. Its game may aim it a little early or late, and it comes to its place beside the station from there. Null
        /// for a path that is where the station is.</summary>
        internal double? AheadSeconds;
        /// <summary>In order of date. Between two of them the ship is on the line; before the first and after the last it is
        /// there. Empty for a ship that never leaves its own path, and for one that comes in along the orbit up to the dock.</summary>
        internal readonly List<StandingLoopPlace> Places = new List<StandingLoopPlace>();
        /// <summary>The way in along the station's orbit (<c>along</c>), up to the first of <see cref="Places"/>: x away from the planet,
        /// y forward, z out of the plane of the orbit. The ship has the attitude of its own path there. Empty for none.</summary>
        internal readonly List<StandingLoopPlace> Along = new List<StandingLoopPlace>();
    }
}
