using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The times a flight of a <see cref="TourPlan"/> can be at each planet, on a grid, and the cheapest way through them.
    ///
    /// <para>The way on is worked out from the end of the flight: for each time at a planet, what is left over from there
    /// on when the piece there is turned by each of a few angles. A launch then costs one look at the arcs out of its first
    /// piece, however many planets and stays come after it. The angles are coarse and a piece that may be tipped is taken
    /// as flat, so this picks the times alone; what they cost is asked of the <see cref="TourAimer"/>.</para>
    /// </summary>
    internal sealed class TourGrid
    {
        // A time is looked at this often per lap of its planet, and half as often again per arc next to it.
        internal const double StepsPerLap = 45.0;
        private const double ShortestArc = 0.35, LongestArc = 1.9;
        private const int Turns = 72;
        private const int Asked = 12;
        // Of those the ways handed on: the cheapest of each start, for one that costs a little more on the grid may be the one
        // that fits. Two are one and the same when no time of theirs is further apart than this many grid times.
        private const int HandedOn = 3, Alike = 3;

        private readonly TourAimer aimer;
        private readonly TourPlan plan;
        private readonly double[] shortest, longest, half;
        private readonly List<Dictionary<long, Row>> rows = new List<Dictionary<long, Row>>();
        // Where the planet an arc ends at is at the grid times of its piece.
        private readonly List<Dictionary<long, TourAimer.Place>> places = new List<Dictionary<long, TourAimer.Place>>();
        private readonly List<Dictionary<long, WayOn>> waysOn = new List<Dictionary<long, WayOn>>();
        private readonly long[] next;
        // The speeds each piece comes in and goes out with at each angle it is turned by; none where no arc that comes in
        // has a say in how it goes out.
        private readonly Vector3d[][] entry, exit;

        /// <summary>The seconds from one grid time of a piece to the next.</summary>
        internal readonly double[] Step;

        // The arcs that leave a piece at one grid time, for every grid time at the next: a flat one and an unrolled one
        // each, in that order.
        private sealed class Row
        {
            internal long First;
            internal RowArc[] Arcs;
        }

        private struct RowArc
        {
            internal Vector3d Leaving, Arriving;
            internal double BendCost;
            // What the arc costs at the least, whatever it is next to: the bend and the sizes of the speeds. Nearly every
            // arc is thrown out on this alone.
            internal double Least;
            // Of an arc with a burn on it: which way the ship leaves and when it burns (TourAimer.SolveOverTheBurn).
            internal double WayOut, Share;
        }

        // What is left over from one grid time on, for each angle, and the arc or the end of the stay that leaves it.
        private sealed class WayOn
        {
            internal double[] Cost;
            internal int[] Next;
            internal double Least = double.PositiveInfinity;
        }

        /// <summary>A way through the grid: a time for each piece, a kind for each arc.</summary>
        internal sealed class Way
        {
            internal readonly long[] Times;
            internal readonly bool[] Unrolled;
            // Where it burns on the arcs that keep a burn; null without any.
            internal BurnPlace[] Burns;
            // What the aimer says it costs, m/s.
            internal double Cost;

            internal Way(int pieces)
            {
                Times = new long[pieces];
                Unrolled = new bool[pieces - 1];
            }
        }

        internal TourGrid(TourPlan plan, TourAimer aimer, double stepsPerLap)
        {
            this.plan = plan;
            this.aimer = aimer;
            int arcs = plan.Arcs.Count;
            Step = new double[arcs + 1];
            shortest = new double[arcs];
            longest = new double[arcs];
            half = new double[arcs];
            next = new long[arcs + 1];
            entry = new Vector3d[arcs + 1][];
            exit = new Vector3d[arcs + 1][];
            for (int i = 0; i <= arcs; i++)
            {
                Step[i] = aimer.Planets[i].LapSeconds / stepsPerLap;
                waysOn.Add(new Dictionary<long, WayOn>());
            }
            for (int a = 0; a < arcs; a++)
            {
                rows.Add(new Dictionary<long, Row>());
                places.Add(new Dictionary<long, TourAimer.Place>());
                if (plan.Arcs[a].Stay != null)
                    continue;
                half[a] = 0.5 * ReaimLoiterCompressor.OrbitalPeriod(
                    0.5 * (aimer.Planets[a].MeanRadius + aimer.Planets[a + 1].MeanRadius), plan.RootMu);
                Step[a] = Math.Min(Step[a], 1.5 * half[a] / stepsPerLap);
                Step[a + 1] = Math.Min(Step[a + 1], 1.5 * half[a] / stepsPerLap);
            }
            Forget();
            // A stay is as long as it has to be, or up to the next time the way on is open.
            for (int a = 0; a < arcs; a++)
                if (plan.Arcs[a].Stay != null)
                {
                    shortest[a] = plan.LeastGap(a);
                    longest[a] = Math.Max(plan.RecordedGap(a), shortest[a] + Math.Min(TourSearch.WaitYears * aimer.Planets[0].LapSeconds,
                        1.05 * Synodic(aimer.Planets[a].LapSeconds, aimer.Planets[a + 2].LapSeconds)));
                }
            bool alone = true;
            for (int i = 1; i < arcs; i++)
            {
                TourStay before = plan.Arcs[i - 1].Stay;
                alone = before != null && (!plan.TurnAsOne(i - 1) || alone);
                if (!alone && plan.Pieces[i].Station == null && (plan.Arcs[i].Stay == null || plan.TurnAsOne(i)))
                    Turned(i);
            }
        }

        private void Turned(int i)
        {
            TourPiece p = plan.Pieces[i];
            // Tipped over a piece bends the other way.
            entry[i] = new Vector3d[p.TurnsFreely ? 2 * Turns : Turns];
            exit[i] = new Vector3d[entry[i].Length];
            double bend = p.TurnsFreely ? KeptFirstLeg.BendDegrees(p.EntryVel, p.ExitVel) : 0.0;
            for (int s = 0; s < entry[i].Length; s++)
            {
                double deg = s * 360.0 / Turns;
                entry[i][s] = p.Turned(p.TurnsFreely ? new Vector3d(p.EntryVel.magnitude, 0.0, 0.0) : p.EntryVel, deg);
                exit[i][s] = p.Turned(p.TurnsFreely ? new Vector3d(p.ExitVel.magnitude, 0.0, 0.0) : p.ExitVel,
                    deg + (s < Turns ? bend : -bend));
            }
        }

        internal static double Synodic(double a, double b)
        {
            double rate = Math.Abs(1.0 / a - 1.0 / b);
            return rate > 0.0 ? 1.0 / rate : Math.Max(a, b);
        }

        /// <summary>Forgets every time: a search starts anew, with arcs as long as <see cref="TourAimer.TimeShare"/> says.</summary>
        internal void Forget()
        {
            for (int a = 0; a < half.Length; a++)
            {
                TourArc arc = plan.Arcs[a];
                if (arc.Stay != null)
                    continue;
                // Without a limit round the recorded length and round half a lap between the two orbits: a burn on the
                // way makes the recorded one a poor hint.
                bool any = double.IsPositiveInfinity(aimer.TimeShare);
                shortest[a] = any ? ShortestArc * Math.Min(arc.PartTurnSeconds, half[a]) : (1.0 - aimer.TimeShare) * arc.PartTurnSeconds;
                longest[a] = any ? LongestArc * Math.Max(arc.PartTurnSeconds, half[a]) : (1.0 + aimer.TimeShare) * arc.PartTurnSeconds;
            }
            foreach (Dictionary<long, Row> r in rows)
                r.Clear();
            foreach (Dictionary<long, TourAimer.Place> p in places)
                p.Clear();
            ForgetWaysOn();
        }

        /// <summary>Forgets the ways on, which are known below one bound alone.</summary>
        internal void ForgetWaysOn()
        {
            for (int i = 0; i < next.Length; i++)
            {
                waysOn[i].Clear();
                next[i] = long.MinValue;
            }
        }

        /// <summary>Works out the way on from one more time, of those the launches from <paramref name="first"/> to
        /// <paramref name="leave"/> can come to; the last piece first. True when all are known.</summary>
        internal bool LookOnward(long first, long leave, double bound)
        {
            int arcs = plan.Arcs.Count;
            var from = new long[arcs + 1];
            var until = new long[arcs + 1];
            from[0] = first;
            until[0] = leave;
            for (int a = 0; a < arcs; a++)
            {
                from[a + 1] = SoonestAfter(a, from[a]);
                until[a + 1] = SoonestAfter(a, until[a]) + CountAfter(a, until[a]) - 1;
            }
            for (int i = arcs - 1; i > 0; i--)
            {
                long key = Math.Max(next[i], from[i]);
                if (key > until[i])
                    continue;
                next[i] = key + 1;
                waysOn[i][key] = plan.Arcs[i].Stay != null ? AfterAStay(i, key) : ByAnArc(i, key, bound);
                return false;
            }
            return true;
        }

        private double AtUT(int piece, long key) => piece == 0 && !double.IsNaN(aimer.StartsUT) ? aimer.StartsUT : key * Step[piece];

        private double LeavesUT(int piece, long key)
            => AtUT(piece, key) + (plan.Arcs[piece].Stay != null ? 0.0 : plan.Pieces[piece].StaySeconds);

        private long SoonestAfter(int arc, long key) => (long)Math.Ceiling((LeavesUT(arc, key) + shortest[arc]) / Step[arc + 1]);

        private int CountAfter(int arc, long key)
            => Math.Max(1, (int)((LeavesUT(arc, key) + longest[arc]) / Step[arc + 1] - SoonestAfter(arc, key)) + 1);

        private WayOn AfterAStay(int piece, long key)
        {
            // Turned as one with what comes after it, or by an angle of its own, which the ship that comes in then has.
            int angles = plan.TurnAsOne(piece) && entry[piece + 1] != null ? entry[piece + 1].Length : 1;
            WayOn on = NoneYet(angles);
            long soonest = SoonestAfter(piece, key);
            for (int k = CountAfter(piece, key) - 1; k >= 0; k--)
            {
                if (!waysOn[piece + 1].TryGetValue(soonest + k, out WayOn after) || double.IsPositiveInfinity(after.Least))
                    continue;
                for (int s = 0; s < angles; s++)
                    Take(on, s, after.Cost[s], k);
            }
            return on;
        }

        private WayOn ByAnArc(int piece, long key, double bound)
        {
            Vector3d[] leaves = exit[piece];
            WayOn on = NoneYet(leaves != null ? leaves.Length : 1);
            Row row = RowOf(piece, key);
            for (int k = 0; k < row.Arcs.Length; k++)
            {
                RowArc arc = row.Arcs[k];
                long there = row.First + (k >> 1);
                bool kind = (k & 1) != 0;
                if (!(arc.Least + LeastFrom(piece + 1, there) < bound))
                    continue;
                double after = arc.BendCost + ArriveAt(piece + 1, there, arc.Arriving, kind, out _);
                if (leaves == null)
                {
                    Take(on, 0, after + aimer.RoughMisfit(piece, kind, null, arc.Leaving), k);
                    continue;
                }
                Vector3d leaving = Seen(piece, arc.Leaving);
                for (int s = 0; s < leaves.Length; s++)
                {
                    double room = Math.Min(bound, on.Cost[s]) - after, off = SquaredGap(leaving, leaves[s]);
                    if (room > 0.0 && off < room * room)
                        Take(on, s, after + Math.Sqrt(off), k);
                }
            }
            return on;
        }

        private static WayOn NoneYet(int angles)
        {
            var on = new WayOn { Cost = new double[angles], Next = new int[angles] };
            for (int s = 0; s < angles; s++)
                on.Cost[s] = double.PositiveInfinity;
            return on;
        }

        private static void Take(WayOn on, int s, double cost, int next)
        {
            if (!(cost < on.Cost[s]))
                return;
            on.Cost[s] = cost;
            on.Next[s] = next;
            on.Least = Math.Min(on.Least, cost);
        }

        private double LeastFrom(int piece, long key)
            => piece == plan.Arcs.Count ? 0.0 : waysOn[piece].TryGetValue(key, out WayOn on) ? on.Least : double.PositiveInfinity;

        // Of a piece that may be tipped only the sizes and the bend count.
        private Vector3d Seen(int piece, Vector3d v)
        {
            if (!plan.Pieces[piece].TurnsFreely)
                return v;
            double flat = Math.Sqrt(v.x * v.x + v.y * v.y);
            return flat > 0.0 ? new Vector3d(v.x, v.y, 0.0) * (v.magnitude / flat) : v;
        }

        // What is left over from the end of an arc on, and the angle the piece there is best turned by.
        private double ArriveAt(int piece, long key, Vector3d arriving, bool kind, out int angle)
        {
            angle = 0;
            if (piece == plan.Arcs.Count)
                return aimer.RoughMisfit(piece, kind, arriving, null);
            if (!waysOn[piece].TryGetValue(key, out WayOn on))
                return double.PositiveInfinity;
            if (on.Cost.Length == 1)
                return on.Cost[0] + aimer.RoughMisfit(piece, kind, arriving, null);
            double least = double.PositiveInfinity;
            Vector3d seen = Seen(piece, arriving);
            for (int s = 0; s < on.Cost.Length; s++)
            {
                double room = least - on.Cost[s];
                if (!(room > 0.0))
                    continue;
                double off = SquaredGap(seen, entry[piece][s]);
                if (!(off < room * room))
                    continue;
                least = on.Cost[s] + Math.Sqrt(off);
                angle = s;
            }
            return least;
        }

        private static double SquaredGap(in Vector3d a, in Vector3d b)
        {
            double x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
            return x * x + y * y + z * z;
        }

        /// <summary>The cheapest ways of a launch at one grid time, none like another, the cheapest first, and what that one
        /// costs, m/s; infinity when none is below the bound. The ways that look cheapest are asked of the aimer, for what
        /// the grid takes as flat is not.</summary>
        internal double CheapestFrom(long leave, double bound, out List<Way> ways)
        {
            ways = new List<Way>();
            Row row = RowOf(0, leave);
            var cost = new double[row.Arcs.Length];
            var angle = new int[cost.Length];
            var by = new int[cost.Length];
            for (int k = 0; k < cost.Length; k++)
            {
                RowArc arc = row.Arcs[k];
                long there = row.First + (k >> 1);
                bool kind = (k & 1) != 0;
                by[k] = k;
                cost[k] = arc.Least + LeastFrom(1, there) < bound
                    ? arc.BendCost + aimer.RoughMisfit(0, kind, null, arc.Leaving) + ArriveAt(1, there, arc.Arriving, kind, out angle[k])
                    : double.PositiveInfinity;
            }
            Array.Sort(cost, by);
            var asked = new List<Way>();
            for (int n = 0; n < Asked && n < cost.Length && !double.IsPositiveInfinity(cost[n]); n++)
            {
                Way found = Follow(leave, by[n], angle[by[n]]);
                found.Cost = aimer.HasBurns ? aimer.RoughCost(TimesOf(found), found.Unrolled, found.Burns) : aimer.RoughCost(TimesOf(found), found.Unrolled);
                if (!(found.Cost < bound))
                    continue;
                int place = asked.Count;
                while (place > 0 && found.Cost < asked[place - 1].Cost)
                    place--;
                asked.Insert(place, found);
            }
            foreach (Way found in asked)
                if (ways.Count < HandedOn && !ways.Exists(w => AreAlike(w, found)))
                    ways.Add(found);
            return ways.Count > 0 ? ways[0].Cost : double.PositiveInfinity;
        }

        private static bool AreAlike(Way a, Way b)
        {
            for (int i = 0; i < a.Times.Length; i++)
                if (Math.Abs(a.Times[i] - b.Times[i]) > Alike)
                    return false;
            return true;
        }

        /// <summary>The times of a way at each piece, in seconds.</summary>
        internal double[] TimesOf(Way way)
        {
            var times = new double[way.Times.Length];
            for (int i = 0; i < times.Length; i++)
                times[i] = AtUT(i, way.Times[i]);
            return times;
        }

        private Way Follow(long leave, int by, int angle)
        {
            int arcs = plan.Arcs.Count;
            var way = new Way(arcs + 1);
            if (aimer.HasBurns)
                way.Burns = new BurnPlace[arcs];
            way.Times[0] = leave;
            for (int a = 0; a < arcs; a++)
            {
                if (a > 0)
                    by = waysOn[a][way.Times[a]].Next[angle];
                if (plan.Arcs[a].Stay != null)
                {
                    way.Times[a + 1] = SoonestAfter(a, way.Times[a]) + by;
                    continue;
                }
                Row row = RowOf(a, way.Times[a]);
                way.Times[a + 1] = row.First + (by >> 1);
                way.Unrolled[a] = (by & 1) != 0;
                if (plan.Arcs[a].Burn != null)
                {
                    double exitUT = LeavesUT(a, way.Times[a]);
                    way.Burns[a] = aimer.PlaceOfTheBurn(a, aimer.PlaceOf(a, exitUT), way.Times[a + 1] * Step[a + 1] - exitUT, row.Arcs[by].WayOut, row.Arcs[by].Share);
                }
                ArriveAt(a + 1, way.Times[a + 1], row.Arcs[by].Arriving, way.Unrolled[a], out angle);
            }
            return way;
        }

        // One arc with its burn instead of the two kinds, looked for from where the one before it in the row has the burn, or from
        // where the recorded one was.
        private void OverTheBurn(int arc, in TourAimer.Place from, in TourAimer.Place to, double seconds, RowArc[] row, int at)
        {
            ref RowArc r = ref row[at];
            row[at + 1].Least = double.PositiveInfinity;
            r.Least = double.PositiveInfinity;
            for (int tried = at >= 2 && row[at - 2].Least < plan.Limits.CleanLaunch ? 0 : 1; tried < 2 && !(r.Least < plan.Limits.CleanLaunch); tried++)
            {
                RowArc a = default;
                if (tried == 0)
                    (a.WayOut, a.Share) = (row[at - 2].WayOut, row[at - 2].Share);
                else
                    aimer.AsRecorded(arc, out a.WayOut, out a.Share);
                if (!aimer.SolveOverTheBurn(arc, from, to, seconds, ref a.WayOut, ref a.Share, out a.Leaving, out a.Arriving, out a.BendCost))
                    continue;
                a.Least = a.BendCost + aimer.LeastMisfit(arc, a.Leaving, a.Arriving);
                if (a.Least < r.Least)
                    r = a;
            }
        }

        private Row RowOf(int arc, long key)
        {
            if (rows[arc].TryGetValue(key, out Row row))
                return row;
            double exitUT = LeavesUT(arc, key);
            long first = SoonestAfter(arc, key);
            int count = CountAfter(arc, key);
            row = new Row { First = first, Arcs = new RowArc[2 * count] };
            TourAimer.Place from = aimer.PlaceOf(arc, exitUT);
            for (int k = 0; k < count; k++)
            {
                double entryUT = (first + k) * Step[arc + 1];
                if (!places[arc].TryGetValue(first + k, out TourAimer.Place to))
                    places[arc][first + k] = to = aimer.PlaceOf(arc + 1, entryUT);
                if (plan.Arcs[arc].Burn != null)
                {
                    OverTheBurn(arc, from, to, entryUT - exitUT, row.Arcs, 2 * k);
                    continue;
                }
                for (int kind = 0; kind < 2; kind++)
                {
                    ref RowArc r = ref row.Arcs[2 * k + kind];
                    r.Least = aimer.SolveBetween(arc, kind == 1, from, to, entryUT - exitUT, out r.Leaving, out r.Arriving, out r.BendCost)
                        ? r.BendCost + aimer.LeastMisfit(arc, r.Leaving, r.Arriving) : double.PositiveInfinity;
                }
            }
            rows[arc][key] = row;
            return row;
        }
    }
}
