using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>A part of a snapshot that is outside the race's part sets, or one stowed in it that is.</summary>
    internal struct OutsidePart
    {
        internal string Name;
        /// <summary>The snapshot's own id of the part, or of the one it is stowed in: part events go by it.</summary>
        internal uint PartId;
    }

    /// <summary>An engineer attached a part to the vessel, or took one off.</summary>
    internal struct PartMove
    {
        internal uint PartId;
        /// <summary>Null when the recorder could not name it.</summary>
        internal string Name;
        internal double UT;
        internal bool IsPlaced;
    }

    /// <summary>One recording of a mission as its owner's save or a rival's shared files have it.</summary>
    internal sealed class PathFlight
    {
        internal PathNode Node;
        internal double StartUT;
        internal double EndUT;
        /// <summary>Of its snapshot, those that do not count.</summary>
        internal IReadOnlyList<OutsidePart> Aboard = new OutsidePart[0];
        internal IReadOnlyList<PartMove> Moves = new PartMove[0];
    }

    /// <summary>
    /// From when on each part was aboard. Who shares a flight and who checks it date the parts here, so that
    /// the same flight gives both the same dates.
    /// </summary>
    internal static class PathDates
    {
        /// <summary>
        /// Seconds by which the checker's dates stay inside each border, and by which a part has to be there before the
        /// first date listed: more than a number loses on its way through a text file, and less than anybody gains by
        /// it.
        /// </summary>
        internal const double Slack = 0.01;

        /// <summary>
        /// Gives each recording's node its <see cref="PathNode.Parts"/>. A part an engineer attached is in the
        /// one snapshot of the whole recording, which each piece of a later cut has, and the event is in one
        /// piece only: so the first attach or detach of a part is looked up over its whole chain.
        /// </summary>
        /// <param name="slack">A part that came this short before a recording's end is left out: 0 for the owner, for the
        /// checker <see cref="Slack"/>.</param>
        internal static void Fill(IReadOnlyList<PathFlight> flights, UncountedPathWalk walk, double slack = 0)
        {
            Dictionary<string, PartMove> firstMoves = FirstMoves(flights);
            foreach (PathFlight flight in flights)
            {
                List<PathPart> parts = flight.Node.Parts;
                parts.Clear();
                foreach (OutsidePart part in flight.Aboard)
                {
                    PartMove first;
                    double from = part.PartId != 0 && firstMoves.TryGetValue(MoveKey(flight.Node, part.PartId), out first)
                        && first.IsPlaced && first.UT > flight.StartUT ? first.UT : flight.StartUT;
                    if (from <= flight.EndUT - slack)
                        parts.Add(new PathPart { Name = part.Name, FromUT = from });
                }
                foreach (PartMove move in flight.Moves)
                {
                    if (move.IsPlaced && walk.IsOutside(move.Name))
                        parts.Add(new PathPart { Name = move.Name, FromUT = move.UT });
                }
            }
        }

        private static Dictionary<string, PartMove> FirstMoves(IReadOnlyList<PathFlight> flights)
        {
            var first = new Dictionary<string, PartMove>(StringComparer.Ordinal);
            foreach (PathFlight flight in flights)
            {
                foreach (PartMove move in flight.Moves)
                {
                    string key = MoveKey(flight.Node, move.PartId);
                    PartMove known;
                    if (!first.TryGetValue(key, out known) || move.UT < known.UT)
                        first[key] = move;
                }
            }
            return first;
        }

        private static string MoveKey(PathNode node, uint partId)
        {
            string line = string.IsNullOrEmpty(node.ChainId) ? node.Id
                : node.ChainId + "|" + node.ChainBranch.ToString(CultureInfo.InvariantCulture);
            return line + "|" + partId.ToString(CultureInfo.InvariantCulture);
        }
    }
}
