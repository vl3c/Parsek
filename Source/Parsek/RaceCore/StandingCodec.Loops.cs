using System;
using System.Collections.Generic;

namespace Parsek
{
    // The missions a player flies in loops (design 6.1, 7.7). The one block whose rows are dropped one by one: a
    // later build shares loops this one cannot draw, and the flights are worth more than their repeats.
    internal static partial class StandingCodec
    {
        internal const string NodeLoops = "LOOPS";
        internal const string NodeLoop = "LOOP";
        internal const string NodeLoopShip = "SHIP";
        internal const string KeyFirstUT = "firstUT";
        internal const string KeyEverySeconds = "everyS";
        internal const string KeyDrawnUntilUT = "drawnUntilUT";
        /// <summary>The launches are one step apart.</summary>
        internal const string LoopKindEven = "even";
        /// <summary>Each launch is told by itself (StandingCodec.LoopLaunches.cs).</summary>
        internal const string LoopKindListed = "listed";

        /// <summary>The most nodes of the block, so that loops cannot take the room of the flights (<see cref="MaxRows"/>).</summary>
        internal const int MaxLoopRows = 2000;
        /// <summary>
        /// How much longer than its step a flight may be, in seconds: two dates read from text are not the one
        /// they were made of.
        /// </summary>
        internal const double LoopStepSlack = 1e-3;

        /// <summary>The shortest step of a loop in seconds, as in the game itself (<c>LoopTiming.MinCycleDuration</c>). A shorter one starts a ship at every frame.</summary>
        internal const double LeastLoopStep = 5.0;

        internal const string ReasonLoopRowsFull = "too-many-loop-rows";
        internal const string ReasonLoopOverlaps = "loops-overlap";
        /// <summary>Followed by the kind.</summary>
        internal const string UnknownLoopKindPrefix = "unknown-kind:";
        /// <summary>Followed by the recording's id: a ship that is not among the standing's recordings.</summary>
        internal const string NotSharedPrefix = "not-shared:";

        /// <summary>The nodes a loop takes in the file.</summary>
        internal static int LoopRows(StandingLoop loop)
        {
            int rows = 1 + loop.Ships.Count + loop.LoopWays.Count + loop.Launches.Count + loop.Hides.Count;
            foreach (StandingLoopWay way in loop.LoopWays)
            {
                rows += way.Ships.Count;
                foreach (StandingLoopWayShip ship in way.Ships)
                    rows += ship.Besides.Count;
            }
            return rows;
        }

        private static void AddLoops(ConfigNode node, List<StandingLoop> loops)
        {
            if (loops.Count == 0)
                return;
            ConfigNode block = node.AddNode(NodeLoops);
            foreach (StandingLoop loop in loops)
            {
                ConfigNode row = block.AddNode(NodeLoop);
                row.AddValue(KeyKind, loop.IsListed ? LoopKindListed : LoopKindEven);
                row.AddValue(KeyTree, loop.TreeId);
                if (loop.IsListed)
                {
                    row.AddValue(KeyFromUT, Number(loop.FromUT));
                    row.AddValue(KeyUntilUT, NumberOrEmpty(loop.UntilUT));
                    if (loop.Number > 0)
                        row.AddValue(KeyLoopNumber, Number(loop.Number));
                    AddLaunches(row, loop);
                    continue;
                }
                row.AddValue(KeyFirstUT, Number(loop.FirstUT));
                row.AddValue(KeyEverySeconds, Number(loop.EverySeconds));
                row.AddValue(KeyStartUT, Number(loop.StartUT));
                row.AddValue(KeyFromUT, Number(loop.FromUT));
                row.AddValue(KeyUntilUT, NumberOrEmpty(loop.UntilUT));
                foreach (StandingLoopShip ship in loop.Ships)
                {
                    ConfigNode part = row.AddNode(NodeLoopShip);
                    part.AddValue(KeyRecordingId, ship.RecordingId);
                    part.AddValue(KeyStartUT, Number(ship.StartUT));
                    part.AddValue(KeyEndUT, Number(ship.EndUT));
                    if (ship.DrawnUntilUT > ship.EndUT)
                        part.AddValue(KeyDrawnUntilUT, Number(ship.DrawnUntilUT));
                }
            }
        }

        /// <summary>These loops as a standing has them, to compare two states by.</summary>
        internal static string LoopsText(List<StandingLoop> loops)
        {
            var node = new ConfigNode(NodeStanding);
            AddLoops(node, loops);
            return RaceCfgText.Text(node, "\n");
        }

        /// <summary>
        /// The loops of the file, after everything they name. It refuses nothing: a row that is wrong, that
        /// overlaps one before it or that is past the limit goes to <see cref="Standing.LoopsPassedOver"/>.
        /// </summary>
        private static void ReadLoops(ConfigNode node, Standing s)
        {
            ConfigNode block = node.GetNode(NodeLoops);
            if (block == null)
                return;
            var shared = new Dictionary<string, StandingRecording>(StringComparer.Ordinal);
            foreach (StandingRecording rec in s.Recordings)
                shared[rec.Id] = rec;
            var freeFrom = new Dictionary<string, double>(StringComparer.Ordinal);
            int rows = 0;
            foreach (ConfigNode row in Rows(block, NodeLoop))
            {
                StandingLoop loop;
                string why;
                rows += 1 + CountRows(row);
                if (rows > MaxLoopRows)
                {
                    // Every row after it is past the limit too, and one line says so.
                    s.LoopsPassedOver.Add(ReasonLoopRowsFull);
                    break;
                }
                double free;
                if (TryReadLoop(row, shared, out loop, out why)
                    && freeFrom.TryGetValue(loop.Key, out free) && loop.FromUT < free)
                    why = ReasonLoopOverlaps;
                if (why != null)
                {
                    s.LoopsPassedOver.Add(why);
                    continue;
                }
                freeFrom[loop.Key] = loop.UntilUT ?? double.PositiveInfinity;
                s.Loops.Add(loop);
            }
        }

        private static bool TryReadLoop(ConfigNode row, Dictionary<string, StandingRecording> shared,
            out StandingLoop loop, out string reason)
        {
            loop = new StandingLoop();
            string kind;
            // First, as another kind may have none of the keys below.
            if (!RaceLinkCodec.TryReadString(row, KeyKind, out kind, out reason))
                return false;
            if (kind == LoopKindListed)
                return TryReadId(row, KeyTree, out loop.TreeId, out reason)
                    && TryReadNumber(row, KeyFromUT, out loop.FromUT, out reason)
                    && TryReadEnd(row, KeyUntilUT, loop.FromUT, out loop.UntilUT, out reason)
                    && TryReadLoopNumber(row, loop, out reason)
                    && TryReadLaunches(row, loop, shared, out reason);
            if (kind != LoopKindEven)
                return Refuse(UnknownLoopKindPrefix + (kind.Length > 40 ? kind.Substring(0, 40) : kind), out reason);
            if (!TryReadId(row, KeyTree, out loop.TreeId, out reason)
                || !TryReadNumber(row, KeyFirstUT, out loop.FirstUT, out reason)
                || !TryReadNumber(row, KeyEverySeconds, out loop.EverySeconds, out reason)
                || !TryReadNumber(row, KeyStartUT, out loop.StartUT, out reason)
                || !TryReadNumber(row, KeyFromUT, out loop.FromUT, out reason)
                || !TryReadEnd(row, KeyUntilUT, loop.FromUT, out loop.UntilUT, out reason))
                return false;
            if (loop.EverySeconds < LeastLoopStep - LoopStepSlack)
                return Bad(KeyEverySeconds, out reason);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode part in Rows(row, NodeLoopShip))
            {
                StandingLoopShip ship;
                if (!TryReadLoopShip(part, loop, shared, out ship, out reason))
                    return false;
                if (!ids.Add(ship.RecordingId))
                    return Refuse(DuplicatePrefix + NodeLoopShip, out reason);
                loop.Ships.Add(ship);
            }
            return loop.Ships.Count > 0 || Refuse(RaceLinkCodec.MissingPrefix + NodeLoopShip, out reason);
        }

        private static bool TryReadLoopShip(ConfigNode row, StandingLoop loop, Dictionary<string, StandingRecording> shared,
            out StandingLoopShip ship, out string reason)
        {
            ship = new StandingLoopShip();
            if (!TryReadId(row, KeyRecordingId, out ship.RecordingId, out reason)
                || !TryReadNumber(row, KeyStartUT, out ship.StartUT, out reason)
                || !TryReadNumber(row, KeyEndUT, out ship.EndUT, out reason))
                return false;
            StandingRecording rec;
            if (!shared.TryGetValue(ship.RecordingId, out rec) || rec.TreeId != loop.TreeId)
                return Refuse(NotSharedPrefix + ship.RecordingId, out reason);
            if (ship.StartUT < loop.StartUT)
                return Bad(KeyStartUT, out reason);
            if (ship.EndUT <= ship.StartUT)
                return Bad(KeyEndUT, out reason);
            double? drawn;
            if (!TryReadEnd(row, KeyDrawnUntilUT, ship.EndUT, out drawn, out reason))
                return false;
            ship.DrawnUntilUT = drawn ?? ship.EndUT;
            // One ship at a time: what a launch shows is over when the next one leaves.
            return ship.DrawnUntilUT - loop.StartUT <= loop.EverySeconds + LoopStepSlack || Bad(KeyEverySeconds, out reason);
        }
    }
}
