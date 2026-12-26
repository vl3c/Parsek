namespace Parsek
{
    /// <summary>
    /// The launches of a flight that is flown turned about its planet's axis: a launch at UT0 + x
    /// flies every recorded point turned by the angle the planet turns in x, so every place on the
    /// ground stays where it was recorded. The launches stand at
    /// <c>UT0 - BiasSeconds + k * PeriodSeconds</c>, where whatever the flight meets comes back to
    /// its place in the turned flight: a station that passes overhead (<see cref="StationOverhead"/>),
    /// the planet's moon (<see cref="MoonTurn"/>), or both (<see cref="MoonMeeting"/>);
    /// or wherever a station is, when the ship leaves its low orbit later (<see cref="LowOrbitLaunch"/>). Each launch is still asked how well it fits.
    /// </summary>
    internal interface ITurnedLaunchGrid
    {
        /// <summary>The seconds between two launches of the grid.</summary>
        double PeriodSeconds { get; }

        double BiasSeconds { get; }

        /// <summary>How a flight launched <paramref name="offsetSeconds"/> after the recorded one is
        /// met: <paramref name="leftoverSeconds"/>, positive when the ship is there first, and
        /// <paramref name="missMeters"/>, how far off. False when that cannot be read. Pure.</summary>
        bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters);

        /// <summary>The leftover of such a launch, not a number when it passes too far off. Whether
        /// the leftover itself is small enough is the caller's question. Pure.</summary>
        double LeftoverOrNaN(double offsetSeconds);

        /// <summary>How the turned path is drawn at each body.</summary>
        LoopPathTurn PathTurn { get; }
    }

    /// <summary>A grid whose station may be met by turning what is flown round its body into its orbit, on a launch where
    /// the turn about the pole alone leads past it.</summary>
    internal interface ITurnsIntoOrbit
    {
        /// <summary>Lets the flight be turned so; false, and nothing changes, when that adds no launch. Pure.</summary>
        bool TryAllowTurnIntoOrbit();

        /// <summary>What is left to turn on a flight turned by <paramref name="angleRadians"/> about the pole, said about
        /// the path as it was before that turn; null where nothing is. Pure.</summary>
        TrajectoryMath.AxisTurn? TiltAt(double offsetSeconds, double angleRadians);
    }
}
