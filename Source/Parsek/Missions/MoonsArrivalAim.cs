using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    /// <summary>
    /// The moons a flight round the Sun visits at its target, when there are several. Each goes round at its own
    /// pace, so where they all stand is a matter of the moment the ship arrives: for every loop window this looks for
    /// the first moments at which one turn of the whole way in leads
    /// past all of them with a burn each ship may make on the coast to each moon (<see cref="MoonTour.AimAll"/>, the
    /// rule of a tour inside one planet's space). The path from the last planet is then made to arrive at that
    /// moment. Nothing here names a body. Pure but for its log lines, and the same numbers give the same answer:
    /// a window is asked again by its turn alone.
    /// </summary>
    internal sealed class MoonsArrivalAim : IMoonAim
    {
        private const double Degree = Math.PI / 180.0;
        // How far off a moon's own way round the path is expected to be turned (MoonTour.Targets).
        private const double OffPathRadians = 15.0 * Degree;
        /// <summary>A window arrives at most one lap of the slowest moon later, as at a single moon; only where no
        /// moment of that lap will do, up to this many.</summary>
        internal const double LongestWaitLaps = 3.0;
        private const int WindowsKept = 64;
        // Moments looked at per lap of the quickest moon, and turns at each.
        private const int MomentsPerLap = 360, TurnsAcross = 8;
        // One answer is kept for every so many degrees of turn: the least burn in the first stretch, this share of a
        // lap of the quickest moon long.
        private const double TurnBucketDeg = 10.0, StretchLaps = 1.0 / 12.0;
        // The flight is not turned by exactly nothing: that reads as a window without an answer.
        private const double LeastTurnDeg = 0.01;
        private const double SameTurnDeg = 1e-6;

        private readonly MoonTour tour;
        private readonly MoonBends bends;
        private readonly BodyRotation planet;
        private readonly double firstOffsetSeconds, cadenceSeconds, withinSeconds, lapSeconds, stepSeconds, stretchSeconds;
        private readonly Func<double, double> waitUnaimed;
        private readonly double[][] reach = new double[MoonTour.Prices][];
        private readonly Dictionary<double, Window> windows = new Dictionary<double, Window>();

        // The moments found for a window, by everything they are worked out from: a search takes about a tenth of a second,
        // and every new build of the loop asks for the same windows.
        private static readonly Dictionary<ulong, List<Meeting>> searched = new Dictionary<ulong, List<Meeting>>();
        private const int SearchesKept = 256;
        private readonly ulong digest;

        private MoonsArrivalAim(
            MoonTour tour, MoonBends bends, in BodyRotation planet, double firstOffsetSeconds, double cadenceSeconds,
            double withinSeconds, Func<double, double> waitUnaimed)
        {
            this.tour = tour;
            this.bends = bends;
            this.planet = planet;
            this.firstOffsetSeconds = firstOffsetSeconds;
            this.cadenceSeconds = cadenceSeconds;
            this.withinSeconds = withinSeconds;
            this.waitUnaimed = waitUnaimed;
            double quickest = double.PositiveInfinity;
            foreach (MoonTour.VisitedMoon moon in tour.Moons)
            {
                quickest = Math.Min(quickest, moon.Orbit.Period);
                lapSeconds = Math.Max(lapSeconds, moon.Orbit.Period);
            }
            stepSeconds = quickest / MomentsPerLap;
            stretchSeconds = quickest * StretchLaps;
            digest = ReaimWindowDigest.Mix(ReaimWindowDigest.OffsetBasis, withinSeconds);
            foreach (MoonTour.VisitedMoon moon in tour.Moons)
                digest = Mix(digest, moon.Name, moon.Numbers());
            foreach (MoonBend bend in bends.All)
                digest = Mix(digest, bend.Moon, bend.Numbers());
        }

        /// <summary>
        /// The aim at every moon of <paramref name="trip"/>, or null with <paramref name="reason"/>.
        /// <paramref name="pieces"/> is every recording drawn after the arrival. The windows arrive
        /// <paramref name="firstOffsetSeconds"/> and every <paramref name="cadenceSeconds"/> from there after the recorded
        /// flight did when nothing waits; one without an answer waits <paramref name="waitUnaimed"/> of that shift. Pure
        /// apart from the reads of the bodies.
        /// </summary>
        internal static MoonsArrivalAim TryRead(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, IMoonOrbitSource orbits, IStationGeometrySource geometry,
            IBodyInfo bodies, double firstOffsetSeconds, double cadenceSeconds, double withinSeconds,
            Func<double, double> waitUnaimed, out string reason)
        {
            BodyRotation? planet = geometry?.BodyRotationOf(trip.PlanetName);
            if (orbits == null || !planet.HasValue)
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            MoonTour tour = MoonTour.TryRead(trip, orbits, geometry, bodies, out reason);
            MoonBends bends = tour == null ? null
                : MoonBends.TryRead(trip, pieces, planet.Value.GravParameter, tour.Targets(OffPathRadians), out reason);
            return bends == null ? null : new MoonsArrivalAim(
                tour, bends, planet.Value, firstOffsetSeconds, cadenceSeconds, withinSeconds, waitUnaimed);
        }

        public IEnumerable<double> TellsApart
        {
            get
            {
                yield return firstOffsetSeconds;
                yield return cadenceSeconds;
                yield return withinSeconds;
                yield return waitUnaimed(firstOffsetSeconds);
                yield return waitUnaimed(firstOffsetSeconds + cadenceSeconds);
                foreach (MoonTour.VisitedMoon moon in tour.Moons)
                    yield return moon.Touched ? 1.0 : 0.0;
                foreach (MoonBend bend in bends.All)
                {
                    yield return bend.CrossingUT;
                    yield return bend.JointUT;
                }
            }
        }

        public IMoonWindowAim InWindow(double arrivalShiftSeconds) => Of(arrivalShiftSeconds);

        /// <summary>How long after its own arrival a window is at the planet's edge with its way in turned by <paramref name="pathDeg"/>; what it waits without an aim for any other turn.</summary>
        internal double WaitSeconds(double arrivalShiftSeconds, double pathDeg)
        {
            Meeting meeting = Of(arrivalShiftSeconds).Find(pathDeg);
            return meeting == null ? Math.Min(waitUnaimed(arrivalShiftSeconds), withinSeconds - stepSeconds) : meeting.WaitSeconds;
        }

        private Window Of(double arrivalShiftSeconds)
        {
            if (windows.TryGetValue(arrivalShiftSeconds, out Window known))
                return known;
            if (windows.Count >= WindowsKept)
                windows.Clear();
            var found = new Window(this, arrivalShiftSeconds, MeetingsIn(arrivalShiftSeconds));
            return windows[arrivalShiftSeconds] = found;
        }

        /// <summary>One turn of the way in that leads to every moon.</summary>
        private sealed class Meeting
        {
            internal double PathDeg, WaitSeconds, FirstSeconds, DearestBurn;
            internal int Price;
            internal MoonBend.Aim[] Aims;
        }

        // By turn, for the lowest price that has any. A moment is asked only where the moons stand near enough to one
        // turn of the recorded path for every coast (MoonTour.ReachOf).
        private List<Meeting> MeetingsIn(double arrives)
        {
            ulong key = ReaimWindowDigest.Mix(digest, arrives);
            if (searched.TryGetValue(key, out List<Meeting> known))
                return known;
            if (searched.Count >= SearchesKept)
                searched.Clear();
            List<Meeting> soon = MeetingsIn(arrives, 0.0, Math.Min(lapSeconds, withinSeconds));
            return searched[key] = soon.Count > 0 ? soon : MeetingsIn(arrives, lapSeconds, withinSeconds);
        }

        private static ulong Mix(ulong digest, string moon, double[] numbers)
        {
            digest = ReaimWindowDigest.Mix(digest, moon);
            foreach (double number in numbers)
                digest = ReaimWindowDigest.Mix(digest, number);
            return digest;
        }

        internal static void ForgetSearchesForTesting() => searched.Clear();

        internal static int SearchesKeptForTesting => searched.Count;

        private List<Meeting> MeetingsIn(double arrives, double fromSeconds, double toSeconds)
        {
            var found = new SortedDictionary<int, Meeting>();
            for (int price = 0; price < MoonTour.Prices && found.Count == 0; price++)
            {
                double[] near = reach[price] ?? (reach[price] = tour.ReachOf(bends, price));
                for (int i = (int)(fromSeconds / stepSeconds); i * stepSeconds < toSeconds - stepSeconds; i++)
                {
                    double wait = i * stepSeconds;
                    if (!TryTurnsNearAll(arrives + wait, near, out double from, out double to))
                        continue;
                    for (int k = 0; k <= TurnsAcross; k++)
                    {
                        double degrees = OrbitArrivalTurn.Wrap180((from + (to - from) * k / TurnsAcross) / Degree);
                        if (Math.Abs(degrees) < LeastTurnDeg)
                            degrees = LeastTurnDeg;
                        int bucket = (int)Math.Floor(degrees / TurnBucketDeg);
                        bool known = found.TryGetValue(bucket, out Meeting best);
                        if (known && wait > best.FirstSeconds + stretchSeconds)
                            continue;
                        MoonBend.Aim[] aims = tour.AimAll(bends, arrives + wait, degrees * Degree, price);
                        if (aims == null)
                            continue;
                        double dearest = 0.0;
                        foreach (MoonBend.Aim aim in aims)
                            dearest = Math.Max(dearest, aim.BurnMetersPerSecond);
                        if (known && dearest >= best.DearestBurn)
                            continue;
                        found[bucket] = new Meeting
                        {
                            PathDeg = degrees, WaitSeconds = wait, FirstSeconds = known ? best.FirstSeconds : wait,
                            DearestBurn = dearest, Price = price, Aims = aims,
                        };
                    }
                }
            }
            var meetings = new List<Meeting>(found.Values);
            meetings.Sort((a, b) => a.WaitSeconds != b.WaitSeconds
                ? a.WaitSeconds.CompareTo(b.WaitSeconds) : a.PathDeg.CompareTo(b.PathDeg));
            return meetings;
        }

        // The turns of the path (radians) that every moon stands near to, this long after the recorded flight.
        private bool TryTurnsNearAll(double offsetSeconds, double[] near, out double from, out double to)
        {
            double first = from = to = 0.0;
            for (int b = 0; b < bends.All.Count; b++)
            {
                MoonTour.VisitedMoon moon = tour.Find(bends.All[b].Moon);
                double recordedUT = bends.All[b].CrossingUT;
                moon.Orbit.GetStateAtUT(recordedUT, out Vector3d recorded, out _);
                double round = moon.RoundSince(recordedUT, recorded, offsetSeconds, out _, out _);
                if (b == 0)
                    first = round;
                double at = first + MoonTour.Near(round - first);
                from = b == 0 ? at - near[b] : Math.Max(from, at - near[b]);
                to = b == 0 ? at + near[b] : Math.Min(to, at + near[b]);
                if (from > to)
                    return false;
            }
            return true;
        }

        public override string ToString() => tour + " aimed=[" + bends + "]";

        /// <summary>The moments of one window.</summary>
        private sealed class Window : MoonArrivalCoasts
        {
            private readonly MoonsArrivalAim owner;
            private readonly double arrivesOffset;
            private readonly List<Meeting> meetings;
            private readonly List<double> turns = new List<double>();
            private readonly Dictionary<double, TurnedBodies> bodies = new Dictionary<double, TurnedBodies>();

            internal Window(MoonsArrivalAim owner, double arrivesOffset, List<Meeting> meetings) : base(owner.planet, owner.bends)
            {
                this.owner = owner;
                this.meetings = meetings;
                this.arrivesOffset = arrivesOffset;
                foreach (Meeting meeting in meetings)
                    turns.Add(meeting.PathDeg);
            }

            public override IReadOnlyList<double> OnlyTurns => turns;

            internal Meeting Find(double pathDeg)
            {
                foreach (Meeting meeting in meetings)
                    if (Math.Abs(meeting.PathDeg - pathDeg) <= SameTurnDeg)
                        return meeting;
                return null;
            }

            protected override MoonBend.Aim[] AimsAt(double pathDeg) => Find(pathDeg)?.Aims;

            public override TurnedBodies BodiesAt(string planet, double pathDeg)
            {
                if (bodies.TryGetValue(pathDeg, out TurnedBodies known))
                    return known;
                if (bodies.Count >= AnswersKept)
                    bodies.Clear();
                Meeting meeting = Find(pathDeg);
                IReadOnlyList<MoonTour.VisitedMoon> moons = owner.tour.Moons;
                var others = new KeyValuePair<string, double>[moons.Count - 1];
                for (int i = 0; i < others.Length; i++)
                    others[i] = new KeyValuePair<string, double>(moons[i].Name, FurtherOn(moons[i], meeting));
                MoonTour.VisitedMoon last = moons[moons.Count - 1];
                return bodies[pathDeg] = new TurnedBodies(planet, last.Name, FurtherOn(last, meeting), otherMoons: others);
            }

            // The part at a moon the flight touches turns with that moon's ground, which has turned as long as the
            // clock ran; any other turns along with the path.
            private double FurtherOn(MoonTour.VisitedMoon moon, Meeting meeting)
                => meeting == null || !moon.Touched ? 0.0
                    : Math.IEEERemainder(moon.SpinRate * (arrivesOffset + meeting.WaitSeconds) / Degree - meeting.PathDeg, 360.0);

            public override string Describe(double pathDeg)
            {
                var ic = CultureInfo.InvariantCulture;
                Meeting meeting = Find(pathDeg);
                var parts = new List<string>();
                for (int i = 0; meeting != null && i < meeting.Aims.Length; i++)
                    parts.Add((Bends.All[i].Arrives ? "to " : "from ") + Bends.All[i].Moon + " burn="
                        + meeting.Aims[i].BurnMetersPerSecond.ToString("F1", ic)
                        + "m/s edgeStep=" + meeting.Aims[i].EdgeStep.ToString("F2", ic));
                return "moons=" + owner.tour + " psi=" + pathDeg.ToString("F3", ic)
                    + (meeting == null ? " out-of-reach" : " later=" + meeting.WaitSeconds.ToString("F0", ic) + "s price="
                        + meeting.Price.ToString(ic) + " aimed=[" + string.Join("; ", parts.ToArray()) + "]");
            }
        }
    }
}
