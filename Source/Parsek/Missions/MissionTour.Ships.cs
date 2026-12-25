using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    // The ships of one mission that each go their own way round the Sun (route-and-loop-rules.md, "Flights past other
    // planets", line 9): which of them the launches are timed for, where each other parts from which, and whose each
    // recording is.
    internal sealed partial class MissionTour
    {
        private sealed class TourShip
        {
            /// <summary>What it flew: from the pad on for the first, from where it parts on for every other.</summary>
            internal List<Leg> Way;
            /// <summary>Its place among the ships of the one it parts from, -1 for the first.</summary>
            internal int From = -1;
            internal double PartsUT = double.NaN;

            // How many ships it came off one after the other, and when it left the last of them.
            internal int CameOff;
            internal double LeftUT = double.NegativeInfinity;
            internal double LastRoundUT;
            /// <summary>True when it came to a planet from round the Sun.</summary>
            internal bool Arrives;
        }

        /// <summary>
        /// The ships in the order their launches are worked out. The first is the one the launches are timed for: of those
        /// that arrive at a planet the one that came off the fewest others, and of these the last to leave, so that as much as
        /// can be of the ship they came with is flown as one. Each other one parts from the one before it that it stays with
        /// longest.
        /// </summary>
        private static List<TourShip> Place(List<List<Leg>> ways, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, ITourBodies bodies)
        {
            var left = new List<TourShip>();
            foreach (List<Leg> way in ways)
                left.Add(Read(way, committed, windows, bodies));
            TourShip first = left[0];
            foreach (TourShip ship in left)
                if (ship.Arrives != first.Arrives ? ship.Arrives
                    : ship.CameOff != first.CameOff ? ship.CameOff < first.CameOff
                    : ship.LeftUT != first.LeftUT ? ship.LeftUT > first.LeftUT : ship.LastRoundUT > first.LastRoundUT)
                    first = ship;
            left.Remove(first);
            left.Sort((a, b) => a.LeftUT != b.LeftUT ? a.LeftUT.CompareTo(b.LeftUT) : a.Way[a.Way.Count - 1].Index.CompareTo(b.Way[b.Way.Count - 1].Index));
            var placed = new List<TourShip> { first };
            var taken = new HashSet<int>(first.Way.ConvertAll(leg => leg.Index));
            foreach (TourShip ship in left)
            {
                List<Leg> own = null;
                bool goesItsOwnWay = true;
                for (int i = 0; i < placed.Count && goesItsOwnWay; i++)
                {
                    List<Leg> rest = Without(ship.Way, placed[i].Way);
                    rest.RemoveAll(leg => !(Math.Min(leg.UntilUT, windows[leg.Index].EndUT) > leg.FromUT));
                    goesItsOwnWay = !double.IsNegativeInfinity(LastRoundTheRootUT(OrbitsOf(rest, committed, windows), bodies))
                        // The rest of a recording that is another ship's up to there cannot be drawn by itself.
                        && rest.Exists(leg => !taken.Contains(leg.Index));
                    if (!goesItsOwnWay || own != null && !(rest[0].FromUT > ship.PartsUT))
                        continue;
                    own = rest;
                    ship.From = i;
                    ship.PartsUT = rest[0].FromUT;
                }
                if (!goesItsOwnWay)
                    continue;
                ship.Way = own;
                taken.UnionWith(own.ConvertAll(leg => leg.Index));
                placed.Add(ship);
            }
            return placed;
        }

        private static TourShip Read(List<Leg> way, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, ITourBodies bodies)
        {
            var ship = new TourShip { Way = way };
            var partings = new HashSet<double>();
            foreach (Leg leg in way)
                if (!double.IsPositiveInfinity(leg.UntilUT) && partings.Add(leg.UntilUT))
                    ship.LeftUT = Math.Max(ship.LeftUT, leg.UntilUT);
            ship.CameOff = partings.Count;
            bool wentRound = false;
            foreach (OrbitSegment s in OrbitsOf(way, committed, windows))
            {
                TourBody body = bodies.Find(s.bodyName);
                bool isRound = body != null && body.Parent == null;
                ship.Arrives |= wentRound && body != null && !isRound;
                wentRound |= isRound;
                if (isRound)
                    ship.LastRoundUT = s.endUT;
            }
            return ship;
        }

        // Which ship draws each recording: the first whose way it is on. A stage, a lander or debris goes with the ship it
        // came off, for it is turned and timed with that one's.
        private static Dictionary<int, int> OwnersOf(List<TourShip> ships, MissionThroughLineView view, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var owner = new Dictionary<int, int>();
            for (int i = 0; i < ships.Count; i++)
                foreach (Leg leg in ships[i].Way)
                    if (!owner.ContainsKey(leg.Index))
                        owner[leg.Index] = i;
            var came = new Dictionary<int, int>();
            foreach (MissionThroughLine line in view.ByHeadId.Values)
            {
                List<Leg> way = WayOf(line, view, committed, windows);
                int from = way.FindLastIndex(leg => owner.ContainsKey(leg.Index));
                foreach (Leg leg in way)
                    if (from >= 0 && !owner.ContainsKey(leg.Index) && !came.ContainsKey(leg.Index))
                        came[leg.Index] = owner[way[from].Index];
            }
            foreach (KeyValuePair<int, int> row in came)
                owner[row.Key] = row.Value;
            var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (int index in owner.Keys)
                indexById[committed[index].RecordingId] = index;
            foreach (int index in windows.Keys)
            {
                if (owner.ContainsKey(index))
                    continue;
                int ship = 0;
                string parent = index >= 0 && index < committed.Count ? committed[index]?.ParentAnchorRecordingId : null;
                for (int guard = 0; parent != null && guard < windows.Count; guard++)
                {
                    if (indexById.TryGetValue(parent, out int at))
                    {
                        ship = owner[at];
                        break;
                    }
                    string of = parent;
                    parent = null;
                    foreach (int other in windows.Keys)
                        if (other >= 0 && other < committed.Count && committed[other]?.RecordingId == of)
                            parent = committed[other].ParentAnchorRecordingId;
                }
                owner[index] = ship;
            }
            return owner;
        }
    }
}
