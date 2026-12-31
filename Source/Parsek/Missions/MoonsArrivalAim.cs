using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
    internal sealed partial class MoonsArrivalAim : IMoonAim, IMoonDocksInOrder
    {
        private const double Degree = Math.PI / 180.0;
        // How far off a moon's own way round the path is expected to be turned (MoonTour.Targets).
        private const double OffPathRadians = 15.0 * Degree;
        /// <summary>A window arrives at most one lap of the slowest moon later, as at a single moon; only where no
        /// moment of that lap will do, up to this many.</summary>
        internal const double LongestWaitLaps = 3.0;
        /// <summary>The same with stations: tilted ones are at the places of the flight for seconds in every lap, and two of
        /// them seldom at the same time.</summary>
        private const double LongestWaitLapsForStations = 12.0;
        // Round slow moons, whose laps take weeks, more than the usual laps are only worth so much, 60 Kerbin days.
        private const double LongestWaitSecondsForStations = 60.0 * 21600.0;

        /// <summary>How much later than planned a window may arrive for moons of which the slowest takes
        /// <paramref name="lapSeconds"/>, <paramref name="docksThere"/> for a flight that docks with stations round them. Pure.</summary>
        internal static double LongestWaitSeconds(double lapSeconds, bool docksThere)
            => Math.Max(LongestWaitLaps * lapSeconds,
                docksThere ? Math.Min(LongestWaitLapsForStations * lapSeconds, LongestWaitSecondsForStations) : 0.0);

        private const int WindowsKept = 64;
        // Moments looked at per lap of the quickest moon, and turns at each.
        private const int MomentsPerLap = 360, TurnsAcross = 8;
        // One answer is kept for every so many degrees of turn: the least burn in the first stretch, this share of a
        // lap of the quickest moon long.
        private const double TurnBucketDeg = 10.0, StretchLaps = 1.0 / 12.0;
        // The flight is not turned by exactly nothing: that reads as a window without an answer.
        private const double LeastTurnDeg = 0.01;
        private const double SameTurnDeg = 1e-6;

        // The flight with every station it can be timed to, and what it falls back on, down to the moons alone.
        private readonly MoonTour tour;
        private readonly List<Way> ways;
        private readonly MoonBends bends;
        private readonly BodyRotation planet;
        private readonly double firstOffsetSeconds, cadenceSeconds, withinSeconds, lapSeconds, stepSeconds, stretchSeconds;
        private readonly Func<double, double> waitUnaimed;
        private readonly Dictionary<double, Window> windows = new Dictionary<double, Window>();

        // The moon each coast crosses the edge of, and how far round the planet it stood then: asked some 10,000 times a window.
        private readonly MoonTour.VisitedMoon[] moonOf;
        private readonly double[] recordedRound;
        // The moments asked so far, by everything their answers are worked out from: a window has thousands of them, a
        // tenth of a second in all, and each try of its launch hour and every new build of the loop asks for the same.
        private static readonly Dictionary<(ulong Digest, int Price, long Step), Moment> asked =
            new Dictionary<(ulong Digest, int Price, long Step), Moment>();
        private const int MomentsKept = 65536;
        // The answers of the windows asked so far with stations, likewise: one that finds none in place has looked at every
        // moment there is. And whether a flight's stations are ever in
        // place together, and what its docked waits ask for.
        private static readonly Dictionary<(ulong Digest, double Arrives), List<Meeting>> met =
            new Dictionary<(ulong Digest, double Arrives), List<Meeting>>();
        private static readonly Dictionary<(ulong Digest, double Window), int> answers =
            new Dictionary<(ulong Digest, double Window), int>();
        private const int AnswersKeptOfAll = 4096;
        private ulong digestOfAll;

        /// <summary>The flight timed to some of its stations.</summary>
        private sealed class Way
        {
            internal readonly MoonTour Tour;
            /// <summary>Those stations (<see cref="MoonTour.StationStop.Station"/>), in the order of the flight.</summary>
            internal readonly List<int> Stations;
            /// <summary>The moments to look at.</summary>
            internal readonly List<Beat> Beats = new List<Beat>();
            private readonly double[][] reach = new double[MoonTour.Prices][];

            internal Way(MoonTour tour, List<int> stations)
            {
                Tour = tour;
                Stations = stations;
            }

            /// <summary>The coasts it is about, where a docked wait cuts the flight in two; null for all.</summary>
            internal List<int> Only;
            /// <summary>The moon it leaves after such a wait; null for none.</summary>
            internal string LeftFrom;

            internal double[] Reach(MoonBends bends, int price) => reach[price] ?? (reach[price] = Tour.ReachOf(bends, price));

            internal bool ArrivesAt(MoonBends bends, string moon) => Only.Exists(b => bends.All[b].Arrives && bends.All[b].Moon == moon);

            internal MoonBend.Aim[] Aim(MoonBends bends, double offsetSeconds, double pathTurn, int price)
                => Only == null ? Tour.AimAll(bends, offsetSeconds, pathTurn, price) : Tour.AimSome(bends, Only, offsetSeconds, pathTurn, price);
        }

        /// <summary>Moments an even step apart, this long after the recorded flight.</summary>
        private sealed class Beat
        {
            internal double FirstSeconds, StepSeconds, LongestWaitSeconds;
            internal ulong Digest;

            internal double Offset(long step) => FirstSeconds + step * StepSeconds;
        }

        private MoonsArrivalAim(
            List<Way> ways, MoonBends bends, in BodyRotation planet, double firstOffsetSeconds, double cadenceSeconds,
            double withinSeconds, Func<double, double> waitUnaimed)
        {
            this.ways = ways;
            tour = ways[0].Tour;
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
            moonOf = new MoonTour.VisitedMoon[bends.All.Count];
            recordedRound = new double[moonOf.Length];
            for (int b = 0; b < moonOf.Length; b++)
            {
                moonOf[b] = tour.Find(bends.All[b].Moon);
                recordedRound[b] = moonOf[b].RoundAt(bends.All[b].CrossingUT);
            }
            digestOfAll = ReaimWindowDigest.Mix(ReaimWindowDigest.OffsetBasis, withinSeconds);
            foreach (Way way in ways)
            {
                digestOfAll = ReaimWindowDigest.Mix(digestOfAll, ReadBeats(way, 0.0));
                foreach (int station in way.Stations)
                    digestOfAll = ReaimWindowDigest.Mix(digestOfAll, station);
            }
        }

        // The moments to look at for `way`, and the name its answers go by. leg: which part of the flight it is, 0 for all.
        private ulong ReadBeats(Way way, double leg)
        {
            ulong digest = ReaimWindowDigest.OffsetBasis;
            foreach (MoonTour.VisitedMoon moon in way.Tour.Moons)
                digest = Mix(digest, moon.Name, moon.Numbers());
            foreach (MoonBend bend in bends.All)
                digest = Mix(digest, bend.Moon, bend.Numbers());
            foreach (double number in StationNumbers(way.Tour))
                digest = ReaimWindowDigest.Mix(digest, number);
            if (leg > 0.0)
                digest = ReaimWindowDigest.Mix(digest, leg);
            way.Beats.Add(new Beat
            {
                StepSeconds = stepSeconds, LongestWaitSeconds = Math.Min(LongestWaitLaps * lapSeconds, withinSeconds), Digest = digest,
            });
            // A tilted station is at the recorded place once in a lap, for seconds: those instants are looked at one by one.
            foreach (MoonTour.VisitedMoon moon in way.Tour.Moons)
                if (moon.Clock != null)
                    way.Beats.Add(new Beat
                    {
                        FirstSeconds = moon.Clock.BackAfterSeconds, StepSeconds = moon.Clock.LapSeconds, LongestWaitSeconds = withinSeconds,
                        Digest = Mix(digest, moon.Name, new[] { moon.Clock.BackAfterSeconds, moon.Clock.LapSeconds }),
                    });
            return digest;
        }

        /// <summary>
        /// The aim at every moon of <paramref name="trip"/>, or null with <paramref name="reason"/>.
        /// <paramref name="pieces"/> is every recording drawn after the arrival. The windows arrive
        /// <paramref name="firstOffsetSeconds"/> and every <paramref name="cadenceSeconds"/> from there after the recorded
        /// flight did when nothing waits; one without an answer waits <paramref name="waitUnaimed"/> of that shift.
        /// <paramref name="stops"/>: the stations round those moons (null for none), of which <see cref="StationsMet"/> says
        /// which a launch can be timed to. With <paramref name="someWillDo"/> one that cannot find all of them is timed to
        /// fewer, else to the moons alone. Pure apart from the reads of the bodies.
        /// </summary>
        internal static MoonsArrivalAim TryRead(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, IMoonOrbitSource orbits, IStationGeometrySource geometry,
            IBodyInfo bodies, SpeedLimits limits, double firstOffsetSeconds, double cadenceSeconds, double withinSeconds,
            Func<double, double> waitUnaimed, IReadOnlyList<MoonTour.StationStop> stops, bool someWillDo, out string reason)
        {
            BodyRotation? planet = geometry?.BodyRotationOf(trip.PlanetName);
            if (orbits == null || !planet.HasValue)
            {
                reason = "the moons' orbits are not known";
                return null;
            }
            MoonTrip flown = trip;
            MoonTour Read(out string why) => MoonTour.TryRead(flown, orbits, geometry, bodies, out why, limits);
            MoonTour bare = Read(out reason);
            MoonBends bends = bare == null ? null
                : MoonBends.TryRead(trip, pieces, planet.Value.GravParameter, bare.Targets(OffPathRadians), out reason);
            if (bends == null)
                return null;
            var met = new List<int>();
            var notMet = new List<string>();
            foreach (int station in (stops ?? new MoonTour.StationStop[0]).Select(s => s.Station).Distinct())
                if (Read(out _).TryTimeTo(stops.Where(s => s.Station == station).ToList(), out string why))
                    met.Add(station);
                else
                    notMet.Add(why);
            var ways = new List<Way>();
            foreach (List<int> stations in FirstAndOthers(met))
            {
                if (!someWillDo && ways.Count > 0)
                    break;
                MoonTour tour = Read(out _);
                if (tour.TryTimeTo(stops.Where(s => stations.Contains(s.Station)).ToList(), out _))
                    ways.Add(new Way(tour, stations));
            }
            ways.Add(new Way(bare, new List<int>()));
            return new MoonsArrivalAim(
                ways, bends, planet.Value, firstOffsetSeconds, cadenceSeconds, withinSeconds, waitUnaimed)
            {
                StationsMet = new HashSet<int>(met), StationsNotMet = notMet, stops = stops, readTour = () => Read(out _),
            };
        }

        // The first station with all others, with fewer and fewer of them, and alone. Beyond a few, only with those that
        // come next: the number of choices doubles with each.
        private const int StationsToChooseFrom = 4;

        internal static List<List<int>> FirstAndOthers(List<int> stations)
        {
            var found = new List<List<int>>();
            for (int count = stations.Count; count > StationsToChooseFrom; count--)
                found.Add(stations.GetRange(0, count));
            int others = Math.Min(stations.Count, StationsToChooseFrom) - 1;
            if (others < 0)
                return found;
            var choices = new List<List<int>>();
            for (int choice = (1 << others) - 1; choice >= 0; choice--)
                choices.Add(stations.Where((_, i) => i == 0 || i <= others && (choice >> (others - i) & 1) != 0).ToList());
            found.AddRange(choices.OrderByDescending(c => c.Count));
            return found;
        }

        /// <summary>The stations a launch can be timed to (<see cref="MoonTour.StationStop.Station"/>).</summary>
        internal HashSet<int> StationsMet { get; private set; }

        /// <summary>Why the others are not.</summary>
        internal IReadOnlyList<string> StationsNotMet { get; private set; }

        /// <summary>That for the player; null when none is missed.</summary>
        internal string AmberReason => StationsNotMet == null || StationsNotMet.Count == 0 ? null
            : "a station round a moon is not timed: " + string.Join("; ", StationsNotMet) + "; the launches wait for the moons";

        private static IEnumerable<double> StationNumbers(MoonTour tour)
        {
            foreach (MoonTour.VisitedMoon moon in tour.Moons)
                if (moon.Clock != null)
                    foreach (double number in moon.Clock.Numbers())
                        yield return number;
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
                foreach (double number in StationNumbers(tour))
                    yield return number;
                foreach (Stay stay in DockedStays ?? Array.Empty<Stay>())
                {
                    yield return stay.LeaveUT;
                    yield return stay.LapSeconds;
                    yield return stay.StayOrbit.HasValue ? 1.0 : 0.0;
                    yield return dockedRoomSeconds;
                }
                foreach (double number in KeptNumbers())
                    yield return number;
            }
        }

        public IMoonWindowAim InWindow(double arrivalShiftSeconds) => Of(arrivalShiftSeconds);

        /// <summary>How long after its own arrival a window is at the planet's edge with its way in turned by <paramref name="pathDeg"/>; what it waits without an aim for any other turn.</summary>
        internal double WaitSeconds(double arrivalShiftSeconds, double pathDeg)
        {
            Meeting meeting = Of(arrivalShiftSeconds).Find(pathDeg);
            return meeting == null ? Math.Min(waitUnaimed(arrivalShiftSeconds), withinSeconds - stepSeconds) : meeting.WaitSeconds;
        }

        // Fewer than so many windows with every station in place are none to fly by. Of three stations or more, a third of
        // the windows: when all of them are steeply tilted a route would send a ship about once in ten windows. Four drift
        // apart: after good windows for 20 years none may come for 26.
        private const int FewestWindows = 2, PairOfStations = 2, MostStationsOfARoute = 3;
        private const double ShareWithMoreStations = 1.0 / 3.0;
        // A count that needs more turns than these (three stations, Tylo, Bop and Pol) would halt the game for seconds, here and
        // again at the first look at the launches. Counted, not clocked: the answer is the same on every computer.
        private const long MostTurnsAsked = 50000;
        private long turnsAsked;

        /// <summary>Whether enough windows within <paramref name="seconds"/> after the recorded flight, one every
        /// <paramref name="windowSeconds"/>, find every station in place. It asks the geometry alone and not the launches of
        /// this unit, so every ship of a flight, and every build of it, gets the same answer.</summary>
        internal bool FindsAllStationsWithin(double seconds, double windowSeconds)
        {
            // Two stations round one moon can each be met, but by no one turn.
            if (StationsNotMet.Count > 0 || ways[0].Stations.Count < StationsMet.Count
                || ways[0].Stations.Count > MostStationsOfARoute || !(windowSeconds > 0.0))
                return false;
            if (answers.TryGetValue((digestOfAll, windowSeconds), out int known))
                return known > 0;
            turnsAsked = 0;
            bool isPair = ways[0].Stations.Count <= PairOfStations;
            int left = (int)(seconds / windowSeconds), found = 0;
            int needed = isPair ? FewestWindows
                : Math.Max(FewestWindows, (int)Math.Ceiling(left * ShareWithMoreStations));
            for (double shift = windowSeconds; found < needed && found + left >= needed && (isPair || turnsAsked < MostTurnsAsked); shift += windowSeconds, left--)
                found += HasAMeeting(ways[0], shift) ? 1 : 0;
            Keep(digestOfAll, windowSeconds, found >= needed ? 1 : 0);
            return found >= needed;
        }

        private static void Keep(ulong question, double windowSeconds, int answer)
        {
            if (answers.Count >= AnswersKeptOfAll)
                answers.Clear();
            answers[(question, windowSeconds)] = answer;
        }

        /// <summary>The stations by their pid, with their numbers; null for a flight with none.</summary>
        internal Dictionary<uint, int> StationPids;

        private Window Of(double arrivalShiftSeconds)
        {
            if (windows.TryGetValue(arrivalShiftSeconds, out Window known))
                return known;
            if (windows.Count >= WindowsKept)
                windows.Clear();
            var found = new Window(this, arrivalShiftSeconds, WithTheShipUnderWay(arrivalShiftSeconds, MeetingsIn(arrivalShiftSeconds)));
            return windows[arrivalShiftSeconds] = found;
        }

        /// <summary>One turn of the way in that leads to every moon.</summary>
        private sealed class Meeting
        {
            internal double PathDeg, WaitSeconds, FirstSeconds, DearestBurn;
            internal int Price;
            internal Way Way;
            internal MoonBend.Aim[] Aims;
            /// <summary>Every part of the flight between two docked waits; null where nothing waits docked.</summary>
            internal LegFlown[] Legs;
        }

        /// <summary>One moment, and the turns tried at it: those that every moon stands near enough to
        /// (<see cref="MoonTour.ReachOf"/>), none where there is no such turn.</summary>
        private sealed class Moment
        {
            private static readonly double[] None = new double[0];
            internal double[] Turns = None;
            /// <summary>Whether a turn was asked, and what it gave: null where some coast cannot be aimed.</summary>
            internal bool[] Tried;
            internal MoonBend.Aim[][] Aims;
        }

        // For a moment at which the stations are in place.
        private MoonBend.Aim[] AimsAt(Moment moment, int k, Way way, double offsetSeconds, int price)
        {
            if (!moment.Tried[k])
            {
                moment.Tried[k] = true;
                if (!way.Tour.MeetsStations || way.Tour.StationAnglesFit(offsetSeconds, moment.Turns[k] * Degree, price))
                    moment.Aims[k] = way.Aim(bends, offsetSeconds, moment.Turns[k] * Degree, price);
            }
            return moment.Aims[k];
        }

        // The moments stand on one clock, that of the recorded flight, for every window: a launch some seconds later finds
        // the same ones, so what it aims at does not move along with it.
        private Moment MomentAt(Way way, Beat beat, long step, int price)
        {
            var key = (beat.Digest, price, step);
            if (asked.TryGetValue(key, out Moment known))
                return known;
            if (asked.Count >= MomentsKept)
                asked.Clear();
            var moment = new Moment();
            if (TryTurnsNearAll(beat.Offset(step), way.Reach(bends, price), way.Only, out double from, out double to))
            {
                moment.Turns = new double[TurnsAcross + 1];
                moment.Tried = new bool[TurnsAcross + 1];
                moment.Aims = new MoonBend.Aim[TurnsAcross + 1][];
                for (int k = 0; k <= TurnsAcross; k++)
                {
                    double degrees = OrbitArrivalTurn.Wrap180((from + (to - from) * k / TurnsAcross) / Degree);
                    moment.Turns[k] = Math.Abs(degrees) < LeastTurnDeg ? LeastTurnDeg : degrees;
                }
            }
            return asked[key] = moment;
        }

        // By turn, for the lowest price that has any, with as many stations in place as there can be.
        private List<Meeting> MeetingsIn(double arrives)
        {
            bool isKept = ways.Count > 1 || dockedLegs != null;
            if (isKept && met.TryGetValue((digestOfAll, arrives), out List<Meeting> known))
                return known;
            List<Meeting> found = dockedLegs != null ? MeetingsDocked(arrives) : new List<Meeting>();
            for (int i = 0; i < ways.Count && found.Count == 0; i++)
                found = MeetingsIn(ways[i], arrives);
            if (!isKept)
                return found;
            if (met.Count >= AnswersKeptOfAll)
                met.Clear();
            return met[(digestOfAll, arrives)] = found;
        }

        private List<Meeting> MeetingsIn(Way way, double arrives)
        {
            List<Meeting> found = MeetingsIn(way, arrives, 0.0, Math.Min(lapSeconds, withinSeconds));
            return found.Count > 0 ? found : MeetingsIn(way, arrives, lapSeconds, withinSeconds);
        }

        // Whether that finds any, without looking for the best.
        private bool HasAMeeting(Way way, double arrives)
            => HasAMeeting(way, arrives, 0.0, Math.Min(lapSeconds, withinSeconds)) || HasAMeeting(way, arrives, lapSeconds, withinSeconds);

        private bool HasAMeeting(Way way, double arrives, double fromSeconds, double toSeconds)
        {
            foreach ((double _, Beat beat, long step) in MomentsIn(way, arrives, fromSeconds, toSeconds))
            {
                if (!MayMeet(way, beat, step))
                    continue;
                for (int price = 0; price < MoonTour.Prices; price++)
                {
                    Moment moment = MomentAt(way, beat, step, price);
                    turnsAsked += moment.Turns.Length;
                    for (int k = 0; k < moment.Turns.Length; k++)
                        if (AimsAt(moment, k, way, beat.Offset(step), price) != null)
                            return true;
                }
            }
            return false;
        }

        // Where the stations stand has nothing to do with the turn or the price, and rules out nearly every moment. The
        // dearest price reaches farthest.
        private bool MayMeet(Way way, Beat beat, long step)
            => !way.Tour.MeetsStations || (MomentAt(way, beat, step, MoonTour.Prices - 1).Turns.Length > 0
                && way.Tour.StationsAreInPlace(beat.Offset(step)));

        private static ulong Mix(ulong digest, string moon, double[] numbers)
        {
            digest = ReaimWindowDigest.Mix(digest, moon);
            foreach (double number in numbers)
                digest = ReaimWindowDigest.Mix(digest, number);
            return digest;
        }

        internal static void ForgetMomentsForTesting()
        {
            asked.Clear();
            met.Clear();
            answers.Clear();
        }

        internal static int MomentsKeptForTesting => asked.Count;

        private List<(double Wait, Beat Beat, long Step)> MomentsIn(Way way, double arrives, double fromSeconds, double toSeconds)
        {
            var moments = new List<(double Wait, Beat Beat, long Step)>();
            foreach (Beat beat in way.Beats)
                for (long step = (long)Math.Ceiling((arrives + fromSeconds - beat.FirstSeconds) / beat.StepSeconds); ; step++)
                {
                    double wait = beat.Offset(step) - arrives;
                    if (!(wait < Math.Min(toSeconds, beat.LongestWaitSeconds) - stepSeconds))
                        break;
                    moments.Add((wait, beat, step));
                }
            moments.Sort((a, b) => a.Wait.CompareTo(b.Wait));
            return moments;
        }

        private List<Meeting> MeetingsIn(Way way, double arrives, double fromSeconds, double toSeconds)
        {
            List<(double Wait, Beat Beat, long Step)> moments = MomentsIn(way, arrives, fromSeconds, toSeconds);
            moments.RemoveAll(m => !MayMeet(way, m.Beat, m.Step));
            var found = new SortedDictionary<int, Meeting>();
            for (int price = 0; price < MoonTour.Prices && found.Count == 0; price++)
                foreach ((double wait, Beat beat, long step) in moments)
                {
                    Moment moment = MomentAt(way, beat, step, price);
                    for (int k = 0; k < moment.Turns.Length; k++)
                    {
                        double degrees = moment.Turns[k];
                        int bucket = (int)Math.Floor(degrees / TurnBucketDeg);
                        bool known = found.TryGetValue(bucket, out Meeting best);
                        if (known && wait > best.FirstSeconds + stretchSeconds)
                            continue;
                        MoonBend.Aim[] aims = AimsAt(moment, k, way, beat.Offset(step), price);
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
                            DearestBurn = dearest, Price = price, Way = way, Aims = aims,
                        };
                    }
                }
            var meetings = new List<Meeting>(found.Values);
            meetings.Sort((a, b) => a.WaitSeconds != b.WaitSeconds
                ? a.WaitSeconds.CompareTo(b.WaitSeconds) : a.PathDeg.CompareTo(b.PathDeg));
            return meetings;
        }

        // How far round the planet the moon of coast `b` has come since the recorded flight (radians).
        private double RoundSinceRecorded(int b, double offsetSeconds)
            => moonOf[b].RoundAt(bends.All[b].CrossingUT + offsetSeconds) - recordedRound[b];

        // The turns of the path (radians) that every moon stands near to, this long after the recorded flight.
        // only: which of the coasts count, null for all.
        private bool TryTurnsNearAll(double offsetSeconds, double[] near, List<int> only, out double from, out double to)
        {
            double first = from = to = 0.0;
            for (int i = 0; i < (only?.Count ?? bends.All.Count); i++)
            {
                int b = only?[i] ?? i;
                double round = RoundSinceRecorded(b, offsetSeconds);
                if (i == 0)
                    first = round;
                double at = first + MoonTour.Near(round - first);
                from = i == 0 ? at - near[b] : Math.Max(from, at - near[b]);
                to = i == 0 ? at + near[b] : Math.Min(to, at + near[b]);
                if (from > to)
                    return false;
            }
            return true;
        }

        public override string ToString() => tour + " aimed=[" + bends + "]";

        /// <summary>The moments of one window.</summary>
        private sealed partial class Window : MoonArrivalCoasts, IMoonStationsInWindow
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

            /// <summary>What it is timed to; null when nothing leads to the moons.</summary>
            internal Way Way => meetings.Count > 0 ? meetings[0].Way : null;

            public bool MeetsStation(uint pid)
                => owner.StationPids != null && owner.StationPids.TryGetValue(pid, out int station) && Way?.Stations.Contains(station) == true;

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
                IReadOnlyList<MoonTour.VisitedMoon> moons = (meeting?.Way.Tour ?? owner.tour).Moons;
                var others = new KeyValuePair<string, double>[moons.Count - 1];
                for (int i = 0; i < others.Length; i++)
                    others[i] = new KeyValuePair<string, double>(moons[i].Name, FurtherOn(moons[i], meeting));
                MoonTour.VisitedMoon last = moons[moons.Count - 1];
                return bodies[pathDeg] = new TurnedBodies(planet, last.Name, FurtherOn(last, meeting), otherMoons: others);
            }

            // The part at a moon the flight touches turns with that moon's ground, which has turned as long as the
            // clock ran, one at a station turns to where that is, and any other turns along with the path.
            private double FurtherOn(MoonTour.VisitedMoon moon, Meeting meeting)
            {
                if (meeting == null)
                    return 0.0;
                double offset = arrivesOffset + meeting.WaitSeconds, pathDeg = meeting.PathDeg;
                if (meeting.Legs != null)
                {
                    moon = owner.InItsLeg(moon, meeting, out LegFlown flown);
                    offset = flown.OffsetSeconds;
                    pathDeg = flown.PathDeg;
                }
                return !moon.Touched && moon.Clock == null && pathDeg == meeting.PathDeg ? 0.0
                    : Math.IEEERemainder(moon.SideTurn(offset, pathDeg * Degree) / Degree - meeting.PathDeg, 360.0);
            }

            public override string Describe(double pathDeg)
            {
                var ic = CultureInfo.InvariantCulture;
                Meeting meeting = Find(pathDeg);
                var parts = new List<string>();
                for (int i = 0; meeting != null && i < meeting.Aims.Length; i++)
                    parts.Add((Bends.All[i].Arrives ? "to " : "from ") + Bends.All[i].Moon + " burn="
                        + meeting.Aims[i].BurnMetersPerSecond.ToString("F1", ic)
                        + "m/s edgeStep=" + meeting.Aims[i].EdgeStep.ToString("F2", ic));
                return "moons=" + (meeting?.Way.Tour ?? owner.tour) + " psi=" + pathDeg.ToString("F3", ic)
                    + (meeting == null ? " out-of-reach" : " later=" + meeting.WaitSeconds.ToString("F0", ic) + "s price="
                        + meeting.Price.ToString(ic) + " aimed=[" + string.Join("; ", parts.ToArray()) + "]")
                    + (meeting?.Legs == null ? "" : " waitsDocked=" + string.Join(",", meeting.Legs.Skip(1).Select((l, i) => owner.DockedStays[i].Moon + ":"
                        + l.WaitSeconds.ToString("F0", ic) + "s,then" + l.PathDeg.ToString("F3", ic))));
            }
        }
    }
}
