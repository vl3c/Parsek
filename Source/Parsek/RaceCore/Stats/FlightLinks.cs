using System.Collections.Generic;

namespace Parsek
{
    internal enum FlightKind
    {
        Craft,
        /// <summary>A kerbal outside.</summary>
        Kerbal,
        /// <summary>A dropped stage or a broken-off piece that nobody could fly.</summary>
        Debris,
    }

    /// <summary>Whose flight a recording is.</summary>
    internal struct FlightLink
    {
        internal string RecordingId;
        /// <summary>The same for every flight of one ship, and good for one <see cref="FlightLinks"/> only.</summary>
        internal string CraftKey;
        internal FlightKind CraftKind;
        /// <summary>It begins at a launch.</summary>
        internal bool IsLaunch;
        /// <summary>It was let go by another ship and nobody flew it: it is recorded beside that one.</summary>
        internal bool IsDropped;
        /// <summary>The flight that began with the launch its ship came up with, in one piece with others perhaps; null when none is known.</summary>
        internal string LaunchId;
    }

    /// <summary>Two ships became one.</summary>
    internal struct FlightDock
    {
        internal double UT;
        /// <summary>The flight that goes on from it.</summary>
        internal string RecordingId;
        internal string CraftKey;
        /// <summary>The other one; null when it is not known.</summary>
        internal string OtherKey;
        /// <summary>Both came up with one launch.</summary>
        internal bool IsSameLaunch;
    }

    /// <summary>Who gave what stands in a <see cref="FlightHandover"/>.</summary>
    internal struct FlightGiver
    {
        internal string WindowId;
        internal string CraftKey;
        /// <summary>Who took it; null when it is not known.</summary>
        internal string TakerKey;
        internal bool IsSameLaunch;
    }

    /// <summary>A kerbal left a ship.</summary>
    internal struct FlightExit
    {
        internal double UT;
        /// <summary>The kerbal's own flight.</summary>
        internal string RecordingId;
        internal string CraftKey;
    }

    /// <summary>What was on one ship goes on in a flight of another: an undocked ship, a stage that broke off, a kerbal who left or went in.</summary>
    internal struct FlightPassage
    {
        internal double UT;
        internal string FromKey;
        /// <summary>The flight that begins with it.</summary>
        internal string RecordingId;
    }

    /// <summary>How the flights that count hang together, as plain data: flights that a Re-Fly replaced are not in it.</summary>
    internal sealed class FlightLinks
    {
        internal readonly List<FlightLink> Flights = new List<FlightLink>();
        internal readonly List<FlightDock> Docks = new List<FlightDock>();
        internal readonly List<FlightGiver> Givers = new List<FlightGiver>();
        internal readonly List<FlightExit> Exits = new List<FlightExit>();
        /// <summary>Docks are not in it: <see cref="Docks"/> has both ships of each. Neither is debris.</summary>
        internal readonly List<FlightPassage> Passages = new List<FlightPassage>();
    }
}
