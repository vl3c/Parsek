using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Reads from a rival's shared files what <see cref="UncountedPathWalk"/> asks of a flight. This module may
    /// name neither a recording nor the readers of its files, so the composer hands one in
    /// (<see cref="SyncPorts.Payload"/>).
    /// </summary>
    internal interface IPayloadPathNodes
    {
        /// <summary>The walk of the race, by its own content table and part sets.</summary>
        UncountedPathWalk PathWalk { get; }

        /// <summary>
        /// Reads one file, a piece of the work per step: null for one more step, else why the file is of no use, after
        /// which it is not asked again. It may throw for a file that no Parsek wrote.
        /// </summary>
        /// <param name="id">Of the mission for a tree file, else of the recording.</param>
        IEnumerator<string> Read(RaceFileKind kind, string id, byte[] file, PayloadPaths into);
    }

    /// <summary>What one shared file says of the way of its flights.</summary>
    internal sealed class PayloadPaths
    {
        /// <summary>Of a tree file: every recording in it, without its parts.</summary>
        internal readonly List<PathFlight> Flights = new List<PathFlight>();
        /// <summary>
        /// Of those, the ones after which nothing of their chain can follow: they end with a fate of the vessel, or where
        /// others go on from. After any other piece there can be one that is not shared, because it was replaced.
        /// </summary>
        internal readonly HashSet<string> Ended = new HashSet<string>();
        /// <summary>Of a ghost.</summary>
        internal readonly List<OutsidePart> Aboard = new List<OutsidePart>();
        /// <summary>Of a trajectory.</summary>
        internal readonly List<PartMove> Moves = new List<PartMove>();
        /// <summary>Why the file was of no use; null while it is.</summary>
        internal string Reason;

        internal void Clear()
        {
            Flights.Clear();
            Ended.Clear();
            Aboard.Clear();
            Moves.Clear();
        }
    }
}
