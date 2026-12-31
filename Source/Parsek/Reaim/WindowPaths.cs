using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek.Reaim
{
    /// <summary>How <see cref="WindowPaths"/> settled one window.</summary>
    internal enum WindowPathKind
    {
        /// <summary>No path could be solved: the window keeps the even step and the recorded flight time.</summary>
        AsRecorded = 0,
        /// <summary>The cheapest path that takes within a fifth of the recorded flight time.</summary>
        NearTheRecordedTime = 1,
        /// <summary>That one is too dear: the path nearest to the recorded flight time that is not.</summary>
        NearestAffordable = 2,
        /// <summary>The window has no room for an affordable one: the cheapest there is room for, within a fifth of
        /// the recorded flight time where one of those can be flown at all.</summary>
        CheapestInRoom = 3,
    }

    /// <summary>The path one window flies.</summary>
    internal struct WindowPath
    {
        public WindowPathKind Kind;
        /// <summary>How much later than the even step the ship leaves the planet (signed).</summary>
        public double DepartureOffsetSeconds;
        /// <summary>How much longer than recorded it flies (signed).</summary>
        public double FlightTimeChangeSeconds;
        /// <summary>What the path costs at its two ends and its bend, the cheapest path of the window whatever its
        /// time, and the most the path may cost; m/s.</summary>
        public double Cost, Cheapest, Allowed;
    }

    /// <summary>What <see cref="WindowPaths"/> is made of. Two equal ones give the same paths.</summary>
    internal struct WindowPathTerms : IEquatable<WindowPathTerms>
    {
        internal TourBody Launch, Target;
        internal double RootMu, LaunchRadius, TargetRadius;
        internal double RecordedDepartureUT, RecordedFlightSeconds;
        /// <summary>The departure of window 0 on the even step, and the step.</summary>
        internal double FirstDepartureUT, CadenceSeconds, SynodicSeconds;
        /// <summary>The ship leaves a whole number of these from the even step, so that its launch place is where it
        /// was: a day of the launch planet.</summary>
        internal double StepSeconds;
        /// <summary>How far from the even step a window may leave, and how much longer than recorded it may fly,
        /// before two launches of the unit would meet.</summary>
        internal double MaxShiftSeconds, MaxLaterSeconds;
        /// <summary>How much earlier than the even step window 0 may leave: the loop's first launch comes after
        /// the switch-on and the recorded flight. Negative where that step itself is over by then and the
        /// window leaves at least that much later.</summary>
        internal double FirstMaxEarlierSeconds;
        /// <summary>The recorded flight went so fast that it would have left the Sun, so a window may too
        /// (<see cref="ReaimMissionPlan.MayLeaveTheSun"/>).</summary>
        internal bool MayLeave;
        /// <summary>The ship may be drawn on a path that bends on the way: only where its arrival turns with the
        /// path (<see cref="ReaimPlaybackResolver.MayTurnArrival"/>). Any other window is drawn on the flat path,
        /// so that is the one whose cost counts.</summary>
        internal bool MayBend;
        /// <summary>From which sides the recorded way in can be reached, turned to its path or, on a planet that turns too slowly
        /// to wait for, to its ground.</summary>
        internal ArrivalSide Side;

        public bool Equals(WindowPathTerms o)
            => RootMu.Equals(o.RootMu)
                && LaunchRadius.Equals(o.LaunchRadius) && TargetRadius.Equals(o.TargetRadius)
                && RecordedDepartureUT.Equals(o.RecordedDepartureUT) && RecordedFlightSeconds.Equals(o.RecordedFlightSeconds)
                && FirstDepartureUT.Equals(o.FirstDepartureUT) && CadenceSeconds.Equals(o.CadenceSeconds)
                && SynodicSeconds.Equals(o.SynodicSeconds) && StepSeconds.Equals(o.StepSeconds)
                && MaxShiftSeconds.Equals(o.MaxShiftSeconds) && MaxLaterSeconds.Equals(o.MaxLaterSeconds)
                && FirstMaxEarlierSeconds.Equals(o.FirstMaxEarlierSeconds) && MayLeave == o.MayLeave && MayBend == o.MayBend && Side.Equals(o.Side)
                && Same(Launch, o.Launch) && Same(Target, o.Target);

        public override bool Equals(object obj) => obj is WindowPathTerms o && Equals(o);

        public override int GetHashCode()
            => FirstDepartureUT.GetHashCode() ^ (RecordedFlightSeconds.GetHashCode() * 31) ^ (MaxLaterSeconds.GetHashCode() * 17)
                ^ (RecordedDepartureUT.GetHashCode() * 13);

        /// <summary>What the cheapest path of a window depends on besides its even step: all that says how a unit is timed, and
        /// from which side it may come in, is left out.</summary>
        internal WindowPathTerms OfTheCheapest => new WindowPathTerms
        {
            Launch = Launch, Target = Target, RootMu = RootMu, LaunchRadius = LaunchRadius, TargetRadius = TargetRadius,
            RecordedDepartureUT = RecordedDepartureUT, SynodicSeconds = SynodicSeconds, MayBend = MayBend,
        };

        /// <summary>The numbers a window's path depends on, for the digest of the window. The bodies' orbits are
        /// not in it: they are read live by the window's build too, and no save changes them.</summary>
        internal double[] TellsApart => new[]
        {
            RecordedDepartureUT, RecordedFlightSeconds, FirstDepartureUT, CadenceSeconds, SynodicSeconds,
            StepSeconds, MaxShiftSeconds, MaxLaterSeconds, FirstMaxEarlierSeconds, MayLeave ? 1.0 : 0.0, MayBend ? 1.0 : 0.0,
        }.Concat(Side.TellsApart).ToArray();

        private static bool Same(TourBody a, TourBody b)
        {
            if (ReferenceEquals(a, b))
                return true;
            if (a == null || b == null || a.Name != b.Name || !a.Mu.Equals(b.Mu))
                return false;
            a.StateAt(0.0, out Vector3d pa, out Vector3d va);
            b.StateAt(0.0, out Vector3d pb, out Vector3d vb);
            return pa == pb && va == vb;
        }
    }

    /// <summary>
    /// Which path between two planets each launch of a loop or a supply route flies (docs/dev/route-and-loop-rules.md,
    /// G7; owner, 2026-12-24): of each transfer window the cheapest path that takes within 20% of the recorded
    /// flight time, for at most 10% of the trip more than the window's cheapest path, or for as much more as the
    /// recorded flight itself did. Where that costs more, the path nearest to the recorded time up to that cost.
    /// Of these the ship takes one that comes in where the recorded way in begins (<see cref="ArrivalSide"/>), if
    /// there is one: on any other it would step from one side of the target to the other.
    ///
    /// The planets' orbits are oval and tilted, so no window is like the recorded one: the ship leaves some days
    /// before or after the even step of the synodic period, and flies a little shorter or longer. The two are
    /// looked for as whole numbers of steps, so one window gives the same answer whoever asks, and window by
    /// window, so an answer does not depend on which was asked first.
    ///
    /// PURE: orbits and plain numbers, no Unity.
    /// </summary>
    internal sealed class WindowPaths
    {
        /// <summary>How far from the recorded flight time a path may be.</summary>
        internal const double NearTime = 0.2;
        /// <summary>What a path near the recorded flight time may cost more than the cheapest, of the trip.</summary>
        internal const double DearerThanCheapest = 0.1;
        /// <summary>How far from the even step the search looks, in synodic periods.</summary>
        internal const double MaxShiftWindows = 0.2;

        // Flight times are looked at in steps of this part of the recorded one.
        private const int TimeStepsPerFlight = 400;
        // The cheapest path of a window is looked for between these parts of the half ellipse between the two orbits.
        private const double ShortestOfHalfEllipse = 0.4, LongestOfHalfEllipse = 1.9;
        private const int CoarseCells = 10;

        // Room for the ships of several flights, 20 each, that every build asks for two or three of.
        private const int MostKept = 256;
        private static readonly Dictionary<WindowPathTerms, WindowPaths> kept = new Dictionary<WindowPathTerms, WindowPaths>();
        private static readonly Queue<WindowPathTerms> keptInOrder = new Queue<WindowPathTerms>();

        internal readonly WindowPathTerms Terms;
        private readonly Dictionary<long, WindowPath> settled = new Dictionary<long, WindowPath>();
        private readonly Vector3d normal;
        private readonly double timeStep, halfEllipseSeconds;
        private readonly ITransferSolver solver;
        private double recordedExtra = double.NaN;
        // By the even step. One map for every unit of a flight: its ships, and the unit of before a change, ask for the same
        // windows, and all of them for the recorded one.
        private Dictionary<double, double> cheapestCosts = new Dictionary<double, double>();
        /// <summary>How many paths were looked at, for the measured cost.</summary>
        internal long Looks { get; private set; }

        /// <summary>The paths for these terms: one object for equal terms, so a unit built again asks for nothing
        /// twice.</summary>
        internal static WindowPaths For(in WindowPathTerms terms)
        {
            if (kept.TryGetValue(terms, out WindowPaths known))
                return known;
            var made = new WindowPaths(terms);
            WindowPathTerms cheapest = terms.OfTheCheapest;
            foreach (WindowPaths other in kept.Values)
            {
                if (!other.Terms.OfTheCheapest.Equals(cheapest))
                    continue;
                made.cheapestCosts = other.cheapestCosts;
                break;
            }
            if (kept.Count >= MostKept)
                kept.Remove(keptInOrder.Dequeue());
            kept.Add(terms, made);
            keptInOrder.Enqueue(terms);
            return made;
        }

        internal static void ResetForTesting()
        {
            kept.Clear();
            keptInOrder.Clear();
        }

        /// <param name="solver">What solves the arcs; null for the fast one: a window looks at thousands of them, for
        /// each ship of a flight (todo LOOPED-FLIGHTS-LONG-FRAMES).</param>
        internal WindowPaths(in WindowPathTerms terms, ITransferSolver solver = null)
        {
            Terms = terms;
            this.solver = solver ?? FastTransferSolver.Default;
            timeStep = terms.RecordedFlightSeconds / TimeStepsPerFlight;
            terms.Launch.StateAt(terms.RecordedDepartureUT, out Vector3d r, out Vector3d v);
            normal = Vector3d.Cross(r, v).normalized;
            double a = 0.5 * (terms.Launch.Orbit.SemiMajorAxis + terms.Target.Orbit.SemiMajorAxis);
            halfEllipseSeconds = Math.PI * Math.Sqrt(a * a * a / terms.RootMu);
        }

        internal double DepartureOffsetSeconds(long window) => At(window).DepartureOffsetSeconds;

        internal double FlightTimeChangeSeconds(long window) => At(window).FlightTimeChangeSeconds;

        /// <summary>How much later than on the even step with the recorded flight time the window arrives.</summary>
        internal double ArrivalOffsetSeconds(long window)
        {
            WindowPath p = At(window);
            return p.DepartureOffsetSeconds + p.FlightTimeChangeSeconds;
        }

        internal WindowPath At(long window)
        {
            if (window < 0)
                return default;
            if (!settled.TryGetValue(window, out WindowPath path))
                settled[window] = path = Settle(window);
            return path;
        }

        /// <summary>True when the window before these, whose even step is over, still has a path near the recorded
        /// flight time that leaves in time: a loop switched on now flies that one first.</summary>
        internal bool WindowBeforeIsOpen()
        {
            WindowPathTerms before = Terms;
            before.FirstDepartureUT -= Terms.SynodicSeconds;
            before.FirstMaxEarlierSeconds -= Terms.SynodicSeconds;
            return before.FirstMaxEarlierSeconds < 0.0 && -before.FirstMaxEarlierSeconds <= Terms.MaxShiftSeconds
                && For(before).At(0).Kind == WindowPathKind.NearTheRecordedTime;
        }

        private WindowPath Settle(long window)
        {
            double nominal = Terms.FirstDepartureUT + window * Terms.CadenceSeconds;
            double cheapest = CheapestCost(nominal);
            if (double.IsPositiveInfinity(cheapest))
                return default;
            var path = new WindowPath { Cheapest = cheapest, Allowed = AllowedCost(cheapest, RecordedExtraCost()) };

            int mostLater = Steps(Terms.MaxShiftSeconds, Terms.StepSeconds);
            int mostEarlier = window != 0 ? mostLater
                : Terms.FirstMaxEarlierSeconds < 0.0 ? -Steps(Terms.StepSeconds - Terms.FirstMaxEarlierSeconds, Terms.StepSeconds)
                : Math.Min(mostLater, Steps(Terms.FirstMaxEarlierSeconds, Terms.StepSeconds));
            Point best = Choose(nominal, mostEarlier, mostLater, default, ref path);
            if (double.IsPositiveInfinity(best.Cost))
                return default;
            if (Terms.Side.IsKnown && double.IsPositiveInfinity(CostOf(best, nominal, Terms.Side)))
            {
                WindowPath meets = path;
                Point there = Choose(nominal, mostEarlier, mostLater, Terms.Side, ref meets);
                if (there.Cost <= path.Allowed && meets.Kind == path.Kind)
                    best = there;
            }
            path.DepartureOffsetSeconds = best.Shift * Terms.StepSeconds;
            path.FlightTimeChangeSeconds = best.Time * timeStep;
            path.Cost = best.Cost;
            return path;
        }

        // The rule itself, over the paths that come in on the given side.
        private Point Choose(double nominal, int mostEarlier, int mostLater, ArrivalSide side, ref WindowPath path)
        {
            int near = Steps(NearTime * Terms.RecordedFlightSeconds, timeStep);
            int longest = Steps(Terms.MaxLaterSeconds, timeStep);
            var room = new Search(this, nominal, Terms.RecordedFlightSeconds, Terms.StepSeconds, timeStep, true, side);

            Point nearTime = room.Cheapest(-mostEarlier, mostLater, -near, Math.Min(near, longest));
            path.Kind = WindowPathKind.NearTheRecordedTime;
            path.Cheapest = Math.Min(path.Cheapest, nearTime.Cost); // two searches of whole steps meet within a percent or two
            if (nearTime.Cost <= path.Allowed)
                return nearTime;
            Point best = NearestAffordable(room, mostEarlier, mostLater, near, longest, path.Allowed);
            path.Kind = WindowPathKind.NearestAffordable;
            if (!double.IsPositiveInfinity(best.Cost))
                return best;
            // No path keeps to the price, so none is worth leaving the flown time for.
            path.Kind = WindowPathKind.CheapestInRoom;
            return !double.IsPositiveInfinity(nearTime.Cost) ? nearTime
                : room.Cheapest(-mostEarlier, mostLater, -TimeStepsPerFlight / 2, longest);
        }

        private double CostOf(in Point point, double nominal, ArrivalSide side)
            => Cost(nominal + point.Shift * Terms.StepSeconds, Terms.RecordedFlightSeconds + point.Time * timeStep,
                true, Terms.MayBend, side);

        /// <summary>The most a path may cost in a window whose cheapest one costs <paramref name="cheapest"/>, when
        /// the recorded flight cost <paramref name="recordedExtra"/> more than its own window's cheapest. Pure.</summary>
        internal static double AllowedCost(double cheapest, double recordedExtra)
            => cheapest + Math.Max(DearerThanCheapest * cheapest, recordedExtra);

        // Out from the ends of the near times, both ways, until one is affordable: the first is the nearest.
        private static Point NearestAffordable(Search room, int mostEarlier, int mostLater, int near, int longest, double allowed)
        {
            const int stride = 4; // 1% of the flight time
            for (int out_ = near + stride; out_ <= TimeStepsPerFlight; out_ += stride)
            {
                Point shorter = out_ <= TimeStepsPerFlight / 2
                    ? room.Cheapest(-mostEarlier, mostLater, -out_, -out_) : Point.None;
                Point longer = out_ <= longest ? room.Cheapest(-mostEarlier, mostLater, out_, out_) : Point.None;
                Point cheaper = longer.Cost < shorter.Cost ? longer : shorter;
                if (cheaper.Cost <= allowed)
                    return cheaper;
            }
            return Point.None;
        }

        // The cheapest path of a window whatever its flight time and whether or not the unit has room for it: what
        // the others are measured against.
        private double CheapestCost(double nominalUT)
        {
            if (!cheapestCosts.TryGetValue(nominalUT, out double cost))
                cheapestCosts[nominalUT] = cost = FindCheapestCost(nominalUT);
            return cost;
        }

        private double FindCheapestCost(double nominalUT)
        {
            int shift = CoarseCells * 16;
            double shiftStep = 1.25 * MaxShiftWindows * Terms.SynodicSeconds / shift;
            double timeStepHere = halfEllipseSeconds / TimeStepsPerFlight;
            return new Search(this, nominalUT, halfEllipseSeconds, shiftStep, timeStepHere, false, default).Cheapest(
                -shift, shift, -(int)((1.0 - ShortestOfHalfEllipse) * TimeStepsPerFlight),
                (int)((LongestOfHalfEllipse - 1.0) * TimeStepsPerFlight)).Cost;
        }

        private double RecordedExtraCost()
        {
            if (double.IsNaN(recordedExtra))
            {
                // The player bent the recorded one wherever that was cheaper.
                double flown = Cost(Terms.RecordedDepartureUT, Terms.RecordedFlightSeconds, mustClose: false, mayBend: true);
                double extra = flown - CheapestCost(Terms.RecordedDepartureUT);
                recordedExtra = extra > 0.0 && !double.IsInfinity(extra) ? extra : 0.0;
            }
            return recordedExtra;
        }

        private static int Steps(double seconds, double step)
            => seconds > 0.0 && step > 0.0 ? (int)Math.Min(100000.0, Math.Floor(seconds / step + 1e-9)) : 0;

        /// <summary>
        /// What a trip costs that leaves at <paramref name="departureUT"/> and flies <paramref name="seconds"/>
        /// (<see cref="TripCost"/>). Positive infinity for no path, and with <paramref name="mustClose"/> for one that
        /// leaves the Sun where a window may not: when the recorded flight did not, and when it flies longer than
        /// recorded, because the ghost is drawn on it past its recorded arrival, which only a closed orbit allows. Pure.
        /// </summary>
        internal double Cost(double departureUT, double seconds, bool mustClose, bool mayBend = true, ArrivalSide side = default)
        {
            if (!(seconds > 0.0))
                return double.PositiveInfinity;
            Terms.Launch.StateAt(departureUT, out Vector3d r1, out Vector3d from);
            return Cost(r1, from, departureUT + seconds, seconds, mustClose, mayBend, side);
        }

        private double Cost(
            Vector3d r1, Vector3d from, double arrivalUT, double seconds, bool mustClose, bool mayBend, ArrivalSide side)
        {
            Terms.Target.StateAt(arrivalUT, out Vector3d r2, out Vector3d to);
            Looks++;
            return TripCost.MetersPerSecond(solver, Terms.RootMu, r1, from, r2, to, seconds, normal,
                new TripCost.End { Mu = Terms.Launch.Mu, Radius = Terms.LaunchRadius },
                new TripCost.End { Mu = Terms.Target.Mu, Radius = Terms.TargetRadius },
                mustClose: mustClose && (seconds > Terms.RecordedFlightSeconds || !Terms.MayLeave), mayBend: mayBend,
                side: side, arrivalUT: arrivalUT);
        }

        /// <summary>The room the paths of this unit are looked for in. Pure.</summary>
        internal string DescribeRoom()
        {
            var ic = CultureInfo.InvariantCulture;
            return $"paths=+-{Terms.MaxShiftSeconds.ToString("F0", ic)}s in steps of {Terms.StepSeconds.ToString("F1", ic)}s " +
                $"(first at most {Terms.FirstMaxEarlierSeconds.ToString("F0", ic)}s early), " +
                $"at most {Terms.MaxLaterSeconds.ToString("F0", ic)}s longer";
        }

        internal string Describe(long window)
        {
            WindowPath p = At(window);
            var ic = CultureInfo.InvariantCulture;
            return $"path={p.Kind} leaves={p.DepartureOffsetSeconds.ToString("F0", ic)}s " +
                $"flies={p.FlightTimeChangeSeconds.ToString("F0", ic)}s " +
                $"cost={p.Cost.ToString("F0", ic)} cheapest={p.Cheapest.ToString("F0", ic)} allowed={p.Allowed.ToString("F0", ic)}m/s";
        }

        private struct Point
        {
            internal int Shift, Time;
            internal double Cost;
            internal static Point None => new Point { Cost = double.PositiveInfinity };
        }

        // The cheapest of a box of whole steps: a coarse net, then ever smaller steps around its best point.
        private sealed class Search
        {
            private readonly WindowPaths paths;
            private readonly double leavesUT, flies, shiftStep, timeStep;
            private readonly bool mustClose;
            private readonly ArrivalSide side;
            private readonly Dictionary<int, KeyValuePair<Vector3d, Vector3d>> starts = new Dictionary<int, KeyValuePair<Vector3d, Vector3d>>();
            private readonly Dictionary<long, double> known = new Dictionary<long, double>();

            internal Search(WindowPaths paths, double leavesUT, double flies, double shiftStep, double timeStep, bool mustClose,
                ArrivalSide side)
            {
                this.paths = paths;
                this.leavesUT = leavesUT;
                this.flies = flies;
                this.shiftStep = shiftStep;
                this.timeStep = timeStep;
                this.mustClose = mustClose;
                this.side = side;
            }

            private double CostAt(int shift, int time)
            {
                long key = ((long)shift << 32) ^ (uint)time;
                if (known.TryGetValue(key, out double cost))
                    return cost;
                double ut = leavesUT + shift * shiftStep, seconds = flies + time * timeStep;
                if (!starts.TryGetValue(shift, out KeyValuePair<Vector3d, Vector3d> start))
                {
                    paths.Terms.Launch.StateAt(ut, out Vector3d r, out Vector3d v);
                    starts[shift] = start = new KeyValuePair<Vector3d, Vector3d>(r, v);
                }
                cost = seconds > 0.0
                    ? paths.Cost(start.Key, start.Value, ut + seconds, seconds, mustClose, paths.Terms.MayBend, side)
                    : double.PositiveInfinity;
                known[key] = cost;
                return cost;
            }

            internal Point Cheapest(int fromShift, int toShift, int fromTime, int toTime)
            {
                Point best = Point.None;
                if (toShift < fromShift || toTime < fromTime)
                    return best;
                int shiftCell = Cell(fromShift, toShift, shiftStep), timeCell = Cell(fromTime, toTime, timeStep);
                for (int s = fromShift; s <= toShift; s += shiftCell)
                    for (int t = fromTime; t <= toTime; t += timeCell)
                        Try(s, t, ref best);
                if (double.IsPositiveInfinity(best.Cost))
                    return best;
                while (true)
                {
                    bool moved = false;
                    for (int ds = -1; ds <= 1; ds++)
                        for (int dt = -1; dt <= 1; dt++)
                        {
                            int s = Math.Max(fromShift, Math.Min(toShift, best.Shift + ds * shiftCell));
                            int t = Math.Max(fromTime, Math.Min(toTime, best.Time + dt * timeCell));
                            moved |= Try(s, t, ref best);
                        }
                    if (moved)
                        continue;
                    if (shiftCell == 1 && timeCell == 1)
                        return best;
                    shiftCell = Math.Max(1, shiftCell / 2);
                    timeCell = Math.Max(1, timeCell / 2);
                }
            }

            // The cost has a valley for each lap of the faster planet, which a net wider than that steps over.
            private int Cell(int from, int to, double step)
            {
                double lap = Math.Min(paths.Terms.Launch.LapSeconds, paths.Terms.Target.LapSeconds) / CoarseCells;
                return Math.Max(1, (int)Math.Min((to - from + CoarseCells - 1) / CoarseCells, lap / step));
            }

            private bool Try(int shift, int time, ref Point best)
            {
                double cost = CostAt(shift, time);
                if (!(cost < best.Cost))
                    return false;
                best = new Point { Shift = shift, Time = time, Cost = cost };
                return true;
            }
        }
    }
}
