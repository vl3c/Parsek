using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// What a ship waits for in an orbit round the target before it flies on (<see cref="OrbitWaitArrivalAim"/>): a moon
    /// (<see cref="MoonArrivalAim"/>) or another station there (<see cref="NextStationAim"/>). All angles are the turn of the
    /// path about the planet's axis, in degrees from the recorded flight.
    /// </summary>
    internal interface IWaitedFor
    {
        double LapSeconds { get; }

        /// <summary>1 where it goes round with the planet's spin axis, -1 against it.</summary>
        int Direction { get; }

        /// <summary>How fast it goes round where it is fastest, as a share of its mean rate.</summary>
        double FastestShareOfItsRate { get; }

        /// <summary>The fewest laps the waiting ship must gain on it in a lap of its own.</summary>
        double LeastLapsGained { get; }

        /// <summary>From how many on the search for the moment to leave settles by itself. Below that the two swing past
        /// each other more than once before one is gone by.</summary>
        double LapsGainedToSettle { get; }

        /// <summary>The moon, whose own part of the flight may turn by an angle of its own; null for a station.</summary>
        string MoonName { get; }

        /// <summary>How far the clock lets it go on, in degrees of its lap, for it to stand over a path turned by
        /// <paramref name="pathDeg"/>.</summary>
        double ClockDegrees(double pathDeg);

        /// <summary>The other way round: the turn of the path that has it in place once the clock has let it go on by
        /// <paramref name="clockDeg"/>, in (-180, 180].</summary>
        double PathDegrees(double clockDeg);

        /// <summary>How many degrees further than the path the part of the flight at the moon turns.</summary>
        double MoonExtraDegrees(double pathDeg);

        IMoonWindowAim InWindow(double arrivalShiftSeconds);

        IEnumerable<double> TellsApart { get; }
    }
}
