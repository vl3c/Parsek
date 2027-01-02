using System.Collections.Generic;

namespace Parsek
{
    internal enum Footing
    {
        Land,
        /// <summary>Floating, or under water.</summary>
        Water,
        Off,
    }

    /// <summary>How a flight ended, as the save has it.</summary>
    internal enum FlightEnding
    {
        /// <summary>It goes on in another flight, or nobody knows.</summary>
        Open,
        Landed,
        Splashed,
        Orbiting,
        SubOrbital,
        Destroyed,
        Recovered,
        /// <summary>It became a part of another ship.</summary>
        Docked,
        /// <summary>A kerbal went into a ship.</summary>
        Boarded,
    }

    /// <summary>A time on the ground, on water, or off both. One that reaches the start or the end of its flight may go on in another.</summary>
    internal sealed class FlightStretch
    {
        internal Footing On;
        /// <summary>At its start; a ship off the ground may leave for another.</summary>
        internal string World;
        internal double WorldRadius;
        internal double FromUT;
        internal double UntilUT;
        internal FlightPlace From;
        internal FlightPlace Until;
        /// <summary>Aboard as it began.</summary>
        internal int Kerbals;
        /// <summary>How fast it came down, in metres a second; NaN when it did not, or nobody knows.</summary>
        internal double TouchdownSpeed = double.NaN;
        /// <summary>Of a time off the ground: how fast it came down at its end, for a touch that the next flight begins with; NaN when nobody knows.</summary>
        internal double LastSinkSpeed = double.NaN;
        /// <summary>It stood still at least once.</summary>
        internal bool StoodStill;
        /// <summary>The height of the ground it stood or drove on; null where none is known, and off the ground.</summary>
        internal StatSteps HighestGround;
        internal StatSteps LowestGround;
        /// <summary>Metres under water; null but on water.</summary>
        internal StatSteps Depth;
        /// <summary>Where it was on the ground, every 50 m.</summary>
        internal List<FlightPlace> Places;
        /// <summary>The ways it drove on its wheels; null for none.</summary>
        internal List<FlightDrive> Drives;
    }

    /// <summary>A way driven on wheels without a stop.</summary>
    internal sealed class FlightDrive
    {
        internal double FromUT;
        internal double UntilUT;
        /// <summary>It was already rolling as the stretch began, or still as the stretch ended.</summary>
        internal bool RollsIn, RollsOut;
        /// <summary>Metres from its start.</summary>
        internal readonly StatSteps Way = new StatSteps(grain: 50);
        internal readonly StatSteps TopSpeed = new StatSteps(grain: 0.5);
    }

    internal struct FlightSpan
    {
        internal double FromUT;
        internal double UntilUT;
        /// <summary>Null where it does not matter.</summary>
        internal string World;
    }

    /// <summary>A flight low in the air: below a third of it.</summary>
    internal sealed class FlightTrack
    {
        internal string World;
        internal double WorldRadius;
        internal double FromUT;
        internal double UntilUT;
        /// <summary>Every quarter of a degree, and the last one.</summary>
        internal readonly List<FlightPlace> Places = new List<FlightPlace>();
    }

    /// <summary>A way low through the air with no engine and no parachute, from its highest point on.</summary>
    internal sealed class FlightGlide
    {
        internal string World;
        internal double FromUT;
        internal double UntilUT;
        /// <summary>Of its highest point, and as it ended.</summary>
        internal double FromAltitude, UntilAltitude;
        internal StatSteps Way = new StatSteps(grain: 50);
    }

    /// <summary>Parts that were lost at one moment.</summary>
    internal struct FlightLoss
    {
        internal double UT;
        internal int Parts;
    }

    /// <summary>What was given to another ship between a dock and the undocking after it.</summary>
    internal sealed class FlightHandover
    {
        internal string WindowId;
        internal double DockedUT;
        internal double UndockedUT;
        /// <summary>By resource, in units; <see cref="StoredParts"/> for parts out of a cargo container. Never empty.</summary>
        internal readonly SortedDictionary<string, double> Given = new SortedDictionary<string, double>(System.StringComparer.Ordinal);

        internal const string StoredParts = "parts";
    }

    /// <summary>
    /// What ONE recording says (plan R9, section 2, layer 2). It names no other flight, so it stays right while that recording is
    /// unchanged; <see cref="ShipJoin"/> puts the flights of a ship together. Dates are the game's, lengths are metres.
    /// </summary>
    internal sealed class FlightFacts
    {
        internal string RecordingId;
        internal double StartUT;
        internal double EndUT;
        internal FlightEnding Ending;
        /// <summary>The end was worked out and not seen.</summary>
        internal bool EndingIsPredicted;
        /// <summary>It ended in an orbit that meets neither ground nor air, nor leaves its world.</summary>
        internal bool EndsInStableOrbit;

        /// <summary>In order of date; between two there may be a time that nobody knows anything of.</summary>
        internal readonly List<FlightStretch> Stretches = new List<FlightStretch>();
        /// <summary>The worlds it was at, in order.</summary>
        internal readonly List<FlightSpan> Visits = new List<FlightSpan>();
        /// <summary>When it was in a stable orbit, and round which world.</summary>
        internal readonly List<FlightSpan> Orbits = new List<FlightSpan>();
        /// <summary>When it was above the air, or above the ground hops of a world without air.</summary>
        internal readonly List<FlightSpan> InSpace = new List<FlightSpan>();
        /// <summary>When an engine burned. RCS and jetpacks are none.</summary>
        internal readonly List<FlightSpan> Burns = new List<FlightSpan>();
        internal readonly List<FlightTrack> LowTracks = new List<FlightTrack>();
        internal readonly List<FlightGlide> Glides = new List<FlightGlide>();

        /// <summary>As the navball shows it in orbit.</summary>
        internal readonly StatSteps TopOrbitSpeed = new StatSteps(grain: 1);
        /// <summary>Over the ground, in the air.</summary>
        internal readonly StatSteps TopAirSpeed = new StatSteps(grain: 1);
        internal readonly StatSteps FarthestFromSun = new StatSteps();
        internal readonly StatSteps ClosestToSun = new StatSteps(least: true);
        /// <summary>The lowest altitude in the air of each world that has no ground.</summary>
        internal readonly Dictionary<string, StatSteps> LowestInAir = new Dictionary<string, StatSteps>(System.StringComparer.Ordinal);
        internal readonly StatSteps MostSolidBoosters = new StatSteps();

        /// <summary>When a parachute opened.</summary>
        internal readonly List<double> Canopies = new List<double>();
        internal readonly List<FlightLoss> Losses = new List<FlightLoss>();
        /// <summary>When the first part was dropped or lost; +Infinity for never. A launch clamp is none.</summary>
        internal double FirstDropUT = double.PositiveInfinity;
        internal readonly List<FlightHandover> Handovers = new List<FlightHandover>();
    }
}
