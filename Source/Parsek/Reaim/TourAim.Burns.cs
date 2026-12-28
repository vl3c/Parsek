using System;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The arcs with a burn on them that every launch makes (<see cref="TourKeptBurn"/>): two arcs that meet in a place of the
    /// launch's own. The place and the time are chosen so that the burn is as strong as recorded and the pieces on both sides
    /// fit as well as they can.
    /// </summary>
    internal sealed partial class TourAimer
    {
        /// <summary>True when any arc of the plan has such a burn.</summary>
        internal bool HasBurns { get; private set; }

        // Where the recorded burn was, and which way the ship left the planet, radians from the direction away from the parent.
        private BurnPlace[] recordedPlace;
        private double[] recordedWayOut;

        // A burn that turns the path this much more than recorded counts as a corner that does not fit.
        private const double TurnedTooFarDeg = 2.0 * TourSearch.FitsCornerDeg;

        private void ReadBurns()
        {
            int arcs = Plan.Arcs.Count;
            recordedPlace = new BurnPlace[arcs];
            recordedWayOut = new double[arcs];
            for (int a = 0; a < arcs; a++)
            {
                TourKeptBurn burn = Plan.Arcs[a].Burn;
                if (burn == null)
                    continue;
                HasBurns = true;
                Planets[a].StateAt(Plan.Pieces[a].ExitUT, out Vector3d from, out _);
                var frame = new Frame(from, Sweep(a));
                recordedPlace[a] = new BurnPlace { Share = burn.Share, Place = frame.Into(burn.Position) / from.magnitude };
                Vector3d leaves = frame.Into(Plan.Pieces[a].ExitVel);
                recordedWayOut[a] = Math.Atan2(leaves.y, leaves.x);
            }
        }

        private struct Frame
        {
            private readonly Vector3d x, y, z;

            internal Frame(Vector3d from, Vector3d sweep)
            {
                x = from.normalized;
                y = Vector3d.Cross(sweep, x).normalized;
                z = Vector3d.Cross(x, y);
            }

            internal Vector3d Into(Vector3d v) => new Vector3d(Vector3d.Dot(v, x), Vector3d.Dot(v, y), Vector3d.Dot(v, z));
            internal Vector3d OutOf(Vector3d v) => x * v.x + y * v.y + z * v.z;
        }

        // The two arcs of a launch that burns there. Its bend is said only when it turns the path too far.
        private bool SolveOverTheBurn(int arc, Vector3d r1, Vector3d r2, double seconds, in BurnPlace burn, out BrokenPlaneTransfer.Legs legs)
        {
            legs = default;
            if (!(burn.Share > 0.0 && burn.Share < 1.0))
                return false;
            Solves += 2;
            bool prograde = Plan.Arcs[arc].Prograde;
            legs.HingePos = new Frame(r1, Sweep(arc)).OutOf(burn.Place) * r1.magnitude;
            legs.HingeSeconds = burn.Share * seconds;
            if (!UvLambert.SolveFast(Plan.RootMu, r1, legs.HingePos, legs.HingeSeconds, prograde, Vector3d.zero, out legs.V1, out legs.HingeVelIn)
                || !UvLambert.SolveFast(Plan.RootMu, legs.HingePos, r2, seconds - legs.HingeSeconds, prograde, Vector3d.zero, out legs.HingeVelOut, out legs.V2))
                return false;
            if (KeptFirstLeg.BendsTooFar(KeptFirstLeg.BendDegrees(legs.HingeVelIn, legs.HingeVelOut), Plan.Arcs[arc].Burn.TurnDeg))
                legs.BendDeg = TurnedTooFarDeg;
            return true;
        }

        private double BurnMisfit(int arc, in BrokenPlaneTransfer.Legs legs)
            => (legs.HingeVelOut - legs.HingeVelIn).magnitude - Plan.Arcs[arc].Burn.Speed;

        // ------------------------------------------------------------------ on the grid

        private const int MostGridSteps = 7;
        private const double GridSettledSpeed = 5.0;

        /// <summary>
        /// The arc between two planets' centres with its burn, as the search looks at it: the ship leaves in the plane of the first
        /// planet's orbit as fast as recorded, <paramref name="wayOut"/> radians from the direction away from the parent, and
        /// burns after <paramref name="share"/> of the time. Both are looked for from what is given until the burn is as strong
        /// and the ship arrives as fast as recorded; <paramref name="burnOff"/> is what is left of the first.
        /// </summary>
        internal bool SolveOverTheBurn(int arc, in Place from, in Place to, double seconds, ref double wayOut, ref double share,
            out Vector3d leaving, out Vector3d arriving, out double burnOff)
        {
            leaving = arriving = Vector3d.zero;
            burnOff = double.PositiveInfinity;
            if (!(seconds > 0.0))
                return false;
            var frame = new Frame(from.Pos, Sweep(arc));
            Place start = from, end = to;
            double speed = Plan.Arcs[arc].Burn.Speed;
            bool prograde = Plan.Arcs[arc].Prograde;
            bool Try(double way, double part, out Vector3d leaves, out Vector3d arrives, out double off, out double fast)
            {
                leaves = frame.OutOf(new Vector3d(Math.Cos(way), Math.Sin(way), 0.0)) * exitSpeed[arc];
                arrives = Vector3d.zero;
                off = fast = 0.0;
                Solves += 2;
                if (!TwoBodyOrbit.TryCreate(start.Pos, start.Vel + leaves, Plan.RootMu, 0.0, out TwoBodyOrbit orbit))
                    return false;
                orbit.GetStateAtUT(part * seconds, out Vector3d at, out Vector3d before);
                if (!UvLambert.SolveFast(Plan.RootMu, at, end.Pos, (1.0 - part) * seconds, prograde, Vector3d.zero, out Vector3d after, out Vector3d there))
                    return false;
                arrives = there - end.Vel;
                off = (after - before).magnitude - speed;
                fast = arrives.magnitude - entrySpeed[arc + 1];
                return true;
            }
            double least = Plan.Arcs[arc].Burn.LeastShareBefore, most = Plan.Arcs[arc].Burn.MostShareBefore;
            share = Clamp(share, least, most);
            if (!Try(wayOut, share, out leaving, out arriving, out double burn, out double entry))
                return false;
            const double DWay = 1e-4, DShare = 1e-4;
            double damp = 1e-3;
            for (int step = 0; step < MostGridSteps && Math.Abs(burn) + Math.Abs(entry) > GridSettledSpeed; step++)
            {
                if (!Try(wayOut + DWay, share, out _, out _, out double b1, out double e1) || !Try(wayOut, share + DShare, out _, out _, out double b2, out double e2))
                    break;
                double bw = (b1 - burn) / DWay, ew = (e1 - entry) / DWay, bs = (b2 - burn) / DShare, es = (e2 - entry) / DShare;
                double ww = bw * bw + ew * ew, ss = bs * bs + es * es, ws = bw * bs + ew * es, gw = bw * burn + ew * entry, gs = bs * burn + es * entry;
                bool better = false;
                for (int tried = 0; tried < 3 && !better; tried++)
                {
                    double a = ww * (1.0 + damp) + 1e-6, d = ss * (1.0 + damp) + 1e-6, det = a * d - ws * ws;
                    double way = wayOut - Clamp((d * gw - ws * gs) / det, -0.6, 0.6), part = share - Clamp((a * gs - ws * gw) / det, -0.2, 0.2);
                    if (part < least || part > most)
                    {
                        // As far as it may go, and the way out alone makes up for the rest.
                        part = Clamp(part, least, most);
                        way = wayOut - Clamp((gw + ws * (part - share)) / a, -0.6, 0.6);
                    }
                    better = Try(way, part, out Vector3d leaves, out Vector3d arrives, out double b, out double e) && b * b + e * e < burn * burn + entry * entry;
                    if (!better)
                    {
                        damp = Math.Max(1e-2, damp * 10.0);
                        continue;
                    }
                    damp *= 0.1;
                    (wayOut, share, leaving, arriving, burn, entry) = (way, part, leaves, arrives, b, e);
                }
                if (!better)
                    break;
            }
            burnOff = Math.Abs(burn);
            return true;
        }

        /// <summary>Where the recorded flight left the planet and burned, to look from.</summary>
        internal void AsRecorded(int arc, out double wayOut, out double share)
        {
            wayOut = recordedWayOut[arc];
            share = recordedPlace[arc].Share;
        }

        /// <summary>The place of a burn the grid found.</summary>
        internal BurnPlace PlaceOfTheBurn(int arc, in Place from, double seconds, double wayOut, double share)
        {
            var frame = new Frame(from.Pos, Sweep(arc));
            Vector3d leaves = frame.OutOf(new Vector3d(Math.Cos(wayOut), Math.Sin(wayOut), 0.0)) * exitSpeed[arc];
            TwoBodyOrbit.TryCreate(from.Pos, from.Vel + leaves, Plan.RootMu, 0.0, out TwoBodyOrbit orbit);
            orbit.GetStateAtUT(share * seconds, out Vector3d at, out _);
            return new BurnPlace { Share = share, Place = frame.Into(at) / from.Pos.magnitude };
        }

        private static double Clamp(double v, double least, double most) => v < least ? least : v > most ? most : v;

        // ------------------------------------------------------------------ with what is next to it

        // What does not fit, as groups of numbers: the length of each group is one of the speeds PieceMisfit adds up.
        private const int MostNumbers = 13, MostGroups = 5, Unknowns = 4;

        private sealed class Misfits
        {
            internal readonly double[] Of = new double[MostNumbers];
            internal readonly int[] GroupEnd = new int[MostGroups];
            internal int Count, Groups;
            internal double Sum;

            internal void Clear()
            {
                Count = Groups = 0;
                Sum = 0.0;
            }

            internal void Add(double x) => Close(Put(x));
            internal void Add(double x, double y) => Close(Put(x), Put(y));
            internal void Add(Vector3d v) => Close(Put(v.x), Put(v.y), Put(v.z));

            private double Put(double x)
            {
                Of[Count++] = x;
                return x;
            }

            private void Close(double x, double y = 0.0, double z = 0.0)
            {
                GroupEnd[Groups++] = Count;
                Sum += Math.Sqrt(x * x + y * y + z * z);
            }
        }

        private readonly Misfits now = new Misfits(), next = new Misfits();
        private readonly double[,] slope = new double[MostNumbers, Unknowns], normalMatrix = new double[Unknowns, Unknowns + 1];

        // PieceMisfit, number by number.
        private void AddPiece(int piece, Vector3d? arriving, Vector3d? leaving, Misfits to)
        {
            TourPiece p = Plan.Pieces[piece];
            if (piece == 0 && startTurn.HasValue && leaving.HasValue && p.Station == null)
            {
                to.Add(leaving.Value - startTurn.Value.Rotate(p.ExitVel));
                return;
            }
            if (!p.TurnsFreely)
            {
                double deg = TurnDeg(p, arriving, leaving);
                if (arriving.HasValue)
                    to.Add(arriving.Value - p.Turned(p.EntryVel, deg));
                if (leaving.HasValue)
                    to.Add(leaving.Value - p.Turned(p.ExitVel, deg));
                return;
            }
            if (p.Station == null && arriving.HasValue && leaving.HasValue)
            {
                double v = arriving.Value.magnitude, w = leaving.Value.magnitude;
                double half = 0.5 * (KeptFirstLeg.BendDegrees(arriving.Value, leaving.Value) - bend[piece]) * Math.PI / 180.0, s = 2.0 * Math.Sin(0.5 * half);
                to.Add(v - entrySpeed[piece], Math.Sqrt(v * entrySpeed[piece]) * s);
                to.Add(w - exitSpeed[piece], Math.Sqrt(w * exitSpeed[piece]) * s);
                return;
            }
            if (arriving.HasValue)
                to.Add(arriving.Value.magnitude - entrySpeed[piece]);
            if (leaving.HasValue && (p.Station != null || !p.ComesIn))
                to.Add(leaving.Value.magnitude - exitSpeed[piece]);
        }

        // The speeds an arc leaves and arrives with, against the planets.
        private struct Ends
        {
            internal Vector3d Leaving, Arriving;
        }

        private const double LeastWeighedSpeed = 2.0, SettledStep = 1e-9;

        /// <summary>
        /// Moves the burn of an arc to where it, and the pieces on both sides, fit best next to what comes into the first and goes
        /// out of the second: at most <paramref name="steps"/> steps from where it is, each to the least of the squares of all
        /// that does not fit, weighed so that their sum is what falls. Returns that sum; infinity when there is no arc.
        /// </summary>
        private double MoveTheBurn(int arc, in Place from, in Place to, double seconds, Vector3d? into, Vector3d? outOf, int steps, ref BurnPlace burn, out Ends ends)
        {
            ends = default;
            if (!TryMisfits(arc, from, to, seconds, into, outOf, burn, now, out ends))
                return double.PositiveInfinity;
            double damp = 1e-3;
            for (int step = 0; step < steps; step++)
            {
                int numbers = now.Count;
                for (int k = 0; k < Unknowns; k++)
                {
                    const double d = 1e-6;
                    if (!TryMisfits(arc, from, to, seconds, into, outOf, Moved(burn, k, d), next, out _) || next.Count != numbers)
                        return now.Sum;
                    for (int i = 0; i < numbers; i++)
                        slope[i, k] = (next.Of[i] - now.Of[i]) / d;
                }
                double before = now.Sum;
                bool better = false;
                for (int tried = 0; tried < 4 && !better; tried++)
                {
                    if (!TryStep(damp, double.NaN, out Vector3d place, out double share))
                        return now.Sum;
                    BurnPlace there = burn;
                    there.Share = Clamp(there.Share + Clamp(share, -0.15, 0.15), Plan.Arcs[arc].Burn.LeastShareBefore, Plan.Arcs[arc].Burn.MostShareBefore);
                    // As far as it may go, and the place alone makes up for the rest.
                    if (there.Share != burn.Share + share && !TryStep(damp, there.Share - burn.Share, out place, out _))
                        return now.Sum;
                    there.Place += place.magnitude > 0.3 ? place * (0.3 / place.magnitude) : place;
                    better = TryMisfits(arc, from, to, seconds, into, outOf, there, next, out Ends thereEnds) && next.Sum < before;
                    if (!better)
                    {
                        damp = Math.Max(1e-3, damp * 10.0);
                        continue;
                    }
                    burn = there;
                    ends = thereEnds;
                    damp *= 0.2;
                    CopyOf(next, now);
                }
                if (!better || before - now.Sum < 1e-6 * before + SettledStep)
                    break;
            }
            return now.Sum;
        }

        private static void CopyOf(Misfits from, Misfits to)
        {
            Array.Copy(from.Of, to.Of, from.Count);
            Array.Copy(from.GroupEnd, to.GroupEnd, from.Groups);
            to.Count = from.Count;
            to.Groups = from.Groups;
            to.Sum = from.Sum;
        }

        private static BurnPlace Moved(BurnPlace burn, int unknown, double by)
        {
            if (unknown == 0) burn.Share += by;
            else if (unknown == 1) burn.Place.x += by;
            else if (unknown == 2) burn.Place.y += by;
            else burn.Place.z += by;
            return burn;
        }

        private bool TryMisfits(int arc, in Place from, in Place to, double seconds, Vector3d? into, Vector3d? outOf, in BurnPlace burn, Misfits sum, out Ends ends)
        {
            ends = default;
            sum.Clear();
            if (!SolveOverTheBurn(arc, from.Pos, to.Pos, seconds, burn, out BrokenPlaneTransfer.Legs legs))
                return false;
            ends.Leaving = legs.V1 - from.Vel;
            ends.Arriving = legs.V2 - to.Vel;
            sum.Add(BurnMisfit(arc, legs));
            AddPiece(arc, into, ends.Leaving, sum);
            AddPiece(arc + 1, ends.Arriving, outOf, sum);
            return !double.IsNaN(sum.Sum);
        }

        // One step to the least of the weighed squares: a group counts for one over its length, so its square falls as the length does.
        // With givenShare the share moves by that much and only the place is looked for.
        private bool TryStep(double damp, double givenShare, out Vector3d place, out double share)
        {
            place = Vector3d.zero;
            share = 0.0;
            for (int j = 0; j < Unknowns; j++)
                for (int k = 0; k <= Unknowns; k++)
                    normalMatrix[j, k] = 0.0;
            for (int g = 0, i = 0; g < now.Groups; g++)
            {
                int start = i;
                double length = 0.0;
                for (; i < now.GroupEnd[g]; i++)
                    length += now.Of[i] * now.Of[i];
                double weight = 1.0 / Math.Max(LeastWeighedSpeed, Math.Sqrt(length));
                for (int n = start; n < i; n++)
                    for (int j = 0; j < Unknowns; j++)
                    {
                        for (int k = 0; k < Unknowns; k++)
                            normalMatrix[j, k] += weight * slope[n, j] * slope[n, k];
                        normalMatrix[j, Unknowns] -= weight * slope[n, j] * now.Of[n];
                    }
            }
            double most = 0.0;
            for (int j = 0; j < Unknowns; j++)
                most = Math.Max(most, normalMatrix[j, j]);
            for (int j = 0; j < Unknowns; j++)
                normalMatrix[j, j] += damp * normalMatrix[j, j] + 1e-9 * most;
            if (!double.IsNaN(givenShare))
            {
                for (int j = 1; j < Unknowns; j++)
                {
                    normalMatrix[j, Unknowns] -= normalMatrix[j, 0] * givenShare;
                    normalMatrix[j, 0] = normalMatrix[0, j] = 0.0;
                }
                normalMatrix[0, 0] = 1.0;
                normalMatrix[0, Unknowns] = givenShare;
            }
            // Positive and symmetric, so no row needs another one's place.
            for (int j = 0; j < Unknowns; j++)
            {
                if (!(normalMatrix[j, j] > 0.0))
                    return false;
                for (int row = j + 1; row < Unknowns; row++)
                {
                    double f = normalMatrix[row, j] / normalMatrix[j, j];
                    for (int k = j; k <= Unknowns; k++)
                        normalMatrix[row, k] -= f * normalMatrix[j, k];
                }
            }
            for (int j = Unknowns - 1; j >= 0; j--)
            {
                double x = normalMatrix[j, Unknowns];
                for (int k = j + 1; k < Unknowns; k++)
                    x -= normalMatrix[j, k] * normalMatrix[k, Unknowns];
                normalMatrix[j, Unknowns] = x / normalMatrix[j, j];
            }
            share = normalMatrix[0, Unknowns];
            place = new Vector3d(normalMatrix[1, Unknowns], normalMatrix[2, Unknowns], normalMatrix[3, Unknowns]);
            return !double.IsNaN(share + place.sqrMagnitude);
        }

        private const int RoughSteps = 4;
        internal const int CloseSteps = 40;

        /// <summary>
        /// The speeds at both ends of every arc from planet to planet, those without a burn as <paramref name="solve"/> has them,
        /// and the burns moved to where all fits best next to them. False where an arc has no solution.
        /// </summary>
        private bool TryEndsWithBurns(double[] anchors, BurnPlace[] burns, int steps, Func<int, double, Ends?> solve, Vector3d?[] leaving, Vector3d?[] arriving)
        {
            int withBurn = 0;
            for (int a = 0; a < Plan.Arcs.Count; a++)
            {
                if (Plan.Arcs[a].Stay != null)
                    continue;
                if (Plan.Arcs[a].Burn != null)
                {
                    withBurn++;
                    continue;
                }
                Ends? ends = solve(a, ExitUT(anchors, a));
                if (!ends.HasValue)
                    return false;
                leaving[a] = ends.Value.Leaving;
                arriving[a] = ends.Value.Arriving;
            }
            // Two of them on both sides of one piece say something about each other.
            for (int round = 0; round < (withBurn > 1 ? 2 : 1); round++)
                for (int a = 0; a < Plan.Arcs.Count; a++)
                {
                    if (Plan.Arcs[a].Burn == null)
                        continue;
                    double exitUT = ExitUT(anchors, a);
                    if (double.IsPositiveInfinity(MoveTheBurn(a, PlaceOf(a, exitUT), PlaceOf(a + 1, anchors[a + 1]), anchors[a + 1] - exitUT,
                            Into(a, arriving), OutOf(a + 1, leaving), steps, ref burns[a], out Ends ends)))
                        return false;
                    leaving[a] = ends.Leaving;
                    arriving[a] = ends.Arriving;
                }
            return true;
        }

        /// <summary><see cref="RoughCost(double[], bool[])"/> of a plan with burns, which are moved to where they fit best.</summary>
        internal double RoughCost(double[] anchors, bool[] unrolled, BurnPlace[] burns)
        {
            if (!InOrder(anchors))
                return double.PositiveInfinity;
            int arcs = Plan.Arcs.Count;
            var leaving = new Vector3d?[arcs];
            var arriving = new Vector3d?[arcs];
            double sum = OffTimeCost(anchors);
            Ends? Solved(int a, double exitUT)
            {
                if (!SolveBetween(a, unrolled[a], PlaceOf(a, exitUT), PlaceOf(a + 1, anchors[a + 1]), anchors[a + 1] - exitUT,
                        out Vector3d leaves, out Vector3d arrives, out double bendCost))
                    return null;
                sum += bendCost;
                return new Ends { Leaving = leaves, Arriving = arrives };
            }
            if (!TryEndsWithBurns(anchors, burns, RoughSteps, Solved, leaving, arriving))
                return double.PositiveInfinity;
            for (int a = 0; a < arcs; a++)
                if (Plan.Arcs[a].Burn != null)
                    sum += Math.Abs(BurnOff(a, anchors, burns[a]));
            Vector3d? comes = null;
            for (int a = 0; a < arcs; a++)
            {
                if (Plan.Arcs[a].Stay != null)
                {
                    if (Plan.TurnAsOne(a))
                        continue;
                    sum += RoughMisfit(a, unrolled[a - 1], comes, null);
                    comes = null;
                    continue;
                }
                sum += RoughMisfit(a, unrolled[a], comes, leaving[a]);
                comes = arriving[a];
            }
            return sum + RoughMisfit(arcs, unrolled[arcs - 1], comes, null);
        }

        private double BurnOff(int arc, double[] anchors, in BurnPlace burn)
        {
            double exitUT = ExitUT(anchors, arc);
            return SolveOverTheBurn(arc, PlaceOf(arc, exitUT).Pos, PlaceOf(arc + 1, anchors[arc + 1]).Pos, anchors[arc + 1] - exitUT, burn, out BrokenPlaneTransfer.Legs legs)
                ? BurnMisfit(arc, legs) : double.PositiveInfinity;
        }

        /// <summary>Moves the burns to where they fit best for these times next to the arcs with these bends.</summary>
        internal bool TryMoveTheBurns(double[] anchors, Vector3d[] hinges, BurnPlace[] burns, int steps)
        {
            Ends? Solved(int a, double exitUT)
            {
                Place from = PlaceOf(a, exitUT), to = PlaceOf(a + 1, anchors[a + 1]);
                if (!Solve(a, from.Pos, to.Pos, anchors[a + 1] - exitUT, hinges[a], out Vector3d leaves, out Vector3d arrives, out _))
                    return null;
                return new Ends { Leaving = leaves - from.Vel, Arriving = arrives - to.Vel };
            }
            return InOrder(anchors) && TryEndsWithBurns(anchors, burns, steps, Solved, new Vector3d?[Plan.Arcs.Count], new Vector3d?[Plan.Arcs.Count]);
        }
    }
}
