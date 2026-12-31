using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    // A flight that docks with stations round several of the moons, where these are not all in place together at every window
    // (rules file, section 11; owner, 2026-12-20: a ship from A to B to C waits docked at B until C is in place). The ship
    // arrives when the first moon and its station are in place. From there on it stays docked at each station for as many
    // whole laps of it as it takes until the next moon and its station can be flown to. After whole laps the pair is back at
    // the same place of the same orbit, so the part of the flight at that moon stays as it is, however the orbit is tilted,
    // and only the path from there on is turned anew.
    internal sealed partial class MoonsArrivalAim
    {
        /// <summary>One stay at a station at whose end the ship waits.</summary>
        internal sealed class Stay
        {
            /// <summary>The moon that station goes round.</summary>
            internal string Moon;
            /// <summary>The recorded instant the ship leaves at, the recording of the docked pair then, and the orbit of a stay
            /// that was recorded in samples alone, else null (<see cref="DockedStay"/>).</summary>
            internal double LeaveUT;
            internal string RecordingId;
            internal OrbitSegment? StayOrbit;
            /// <summary>A lap of the station, and how fast the pair's recorded orbit is read while it waits
            /// (<see cref="LowOrbitWait.ReadShare"/>).</summary>
            internal double LapSeconds, ReadShare;
            internal BodyRotation Body;
        }

        // A flight between two of those waits: the way of its coasts, with the station it leaves from and the one it comes to.
        private sealed class DockedLeg
        {
            internal Way Way;
            /// <summary>The stay it starts from; null for the way in.</summary>
            internal Stay From;
            internal double ClosingRate;
            internal double[] Round;
            /// <summary>Its moons were near enough to one turn then, and are for so long before and after.</summary>
            internal double NearAt, NearForSeconds;
            // What one question found out about it so far, for every way in and every window it is asked for: many ways in
            // reach a station at the same instants of its laps, some laps apart. A lap here is counted from the recorded
            // flight on, and Phase is where in it the ship would leave.
            internal readonly Dictionary<long, LapsInPlace> InPlace = new Dictionary<long, LapsInPlace>();
            internal readonly Dictionary<(long Phase, long Lap, int Price), Onward> Onwards = new Dictionary<(long Phase, long Lap, int Price), Onward>();
        }

        // The laps from Low on, up to but without High, after which a leg finds its station in place and its moon near.
        private sealed class LapsInPlace
        {
            internal long Low, High;
            internal readonly List<long> Laps = new List<long>();
        }

        // The least burn after one lap; Aims null for none.
        private sealed class Onward
        {
            internal bool NoTurn;
            internal double PathDeg;
            internal MoonBend.Aim[] Aims;
        }

        // How one leg is flown: so long after the recorded flight, on a path turned by so much, after so long a wait.
        private struct LegFlown
        {
            internal double OffsetSeconds, PathDeg, WaitSeconds;
        }

        private List<DockedLeg> dockedLegs;
        private double dockedRoomSeconds;
        private IReadOnlyList<MoonTour.StationStop> stops;
        private Func<MoonTour> readTour;

        /// <summary>The stations a launch waits docked at, in the order flown; null for a flight that does not.</summary>
        internal IReadOnlyList<Stay> DockedStays { get; private set; }

        public IReadOnlyList<double> DockUTsAfterWaits => DockedStays == null ? null : stops.Select(s => s.Meeting.UT).ToList();

        /// <summary>The most a launch may wait at the planet's edge and docked at its stations together; NaN for a flight that
        /// does not wait docked.</summary>
        internal double DockedRoomSeconds
        {
            get => dockedLegs == null ? double.NaN : dockedRoomSeconds;
            set
            {
                dockedRoomSeconds = value;
                digestOfAll = ReaimWindowDigest.Mix(digestOfLegs, value);
                windows.Clear();
            }
        }

        /// <summary>The room that was asked for between two launches of a ship for those waits; 0 where there was enough.</summary>
        internal double RoomAskedForSeconds;

        // The name of the flight cut at its waits; the room for them comes on top (digestOfAll).
        private ulong digestOfLegs, digestOfTheWhole;

        // So many ways on from one station are followed to the next for one way in: the first is nearly always good.
        private const int MostWaysOnTried = 24;
        // Moons a coast does not reach are not much nearer until the fastest has come so much farther round.
        private const double TryAgainRadians = 2.0 * Degree;
        // One window looks at so many laps, and an aim costs as much as several: more would halt the game. Three slow moons
        // with stations tilted by 20 degrees ask for more than 120,000.
        private const int MostLapsAsked = 300000, LapsOfAnAim = 12;
        private int lapsLeft;
        // The parts of a second two departures count as one within: less than a metre of any moon's way.
        private const double PhasesASecond = 1e4;

        // A question starts with nothing known, so that its answer does not hang on what was asked before it.
        private void BeginToLook()
        {
            lapsLeft = MostLapsAsked;
            foreach (DockedLeg leg in dockedLegs)
            {
                leg.InPlace.Clear();
                leg.NearForSeconds = 0.0;
                leg.Onwards.Clear();
            }
        }

        // Every way in is asked with a little room first, and with twice as much while none finds a wait in it: asked with all
        // of it, the first ways would use up all the laps there are to look at, and a short wait of a later one is not found.
        private IEnumerable<double> Rooms(double first, double most)
        {
            for (double room = Math.Max(first, lapSeconds); room < most; room *= 2.0)
                yield return room;
            yield return most;
        }

        /// <summary>
        /// Has each launch wait docked at the stations of <paramref name="stays"/>. False with <paramref name="reason"/>, and
        /// nothing changed, for a flight that comes to one moon twice, or that meets a station it is not timed to. Pure.
        /// </summary>
        internal bool TryWaitDocked(IReadOnlyList<Stay> stays, out string reason)
        {
            reason = StationsNotMet.Count > 0 ? StationsNotMet[0] : null;
            var legs = new List<DockedLeg>();
            for (int l = 0; l <= stays.Count && reason == null; l++)
            {
                double from = l == 0 ? double.NegativeInfinity : stays[l - 1].LeaveUT;
                double to = l == stays.Count ? double.PositiveInfinity : stays[l].LeaveUT;
                List<int> only = Enumerable.Range(0, bends.All.Count).Where(b => bends.All[b].CrossingUT > from && bends.All[b].CrossingUT <= to).ToList();
                string leftFrom = l == 0 ? null : stays[l - 1].Moon;
                foreach (int b in only)
                    if (bends.All[b].Arrives && (bends.All[b].Moon == leftFrom || legs.Exists(e => e.Way.ArrivesAt(bends, bends.All[b].Moon))))
                        reason = "the flight comes to " + bends.All[b].Moon + " twice";
                List<MoonTour.StationStop> met = stops.Where(s => s.Moon == leftFrom || s.Meeting.UT > from && s.Meeting.UT <= to).ToList();
                MoonTour part = readTour();
                if (reason == null && part.TryTimeTo(met, out reason))
                    legs.Add(new DockedLeg
                    {
                        Way = new Way(part, ways[0].Stations) { Only = only, LeftFrom = leftFrom }, From = l == 0 ? null : stays[l - 1],
                        ClosingRate = ClosingRateOf(only), Round = new double[only.Count],
                    });
            }
            if (reason != null)
                return false;
            digestOfTheWhole = digestOfLegs = digestOfAll;
            for (int l = 0; l < legs.Count; l++)
                digestOfLegs = ReaimWindowDigest.Mix(digestOfLegs, ReadBeats(legs[l].Way, l + 1.0));
            foreach (Stay stay in stays)
                digestOfLegs = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digestOfLegs, stay.LeaveUT), stay.LapSeconds);
            dockedLegs = legs;
            DockedStays = stays;
            DockedRoomSeconds = withinSeconds;
            return true;
        }

        /// <summary>Back to launches that wait at the planet's edge alone.</summary>
        internal void WaitAtTheEdgeAlone()
        {
            dockedLegs = null;
            DockedStays = null;
            digestOfAll = digestOfTheWhole;
            windows.Clear();
        }

        /// <summary>How long a launch that comes in turned by <paramref name="pathDeg"/> stays docked at stop
        /// <paramref name="stay"/> of <see cref="DockedStays"/> after its recorded stay.</summary>
        internal double DockedSeconds(int stay, double arrivalShiftSeconds, double pathDeg)
        {
            if (dockedLegs == null)
                return 0.0;
            LegFlown[] legs = Of(arrivalShiftSeconds).Find(pathDeg)?.Legs;
            if (legs == null)
                return 0.0;
            NoteFlown(arrivalShiftSeconds, pathDeg);
            return legs[stay + 1].WaitSeconds;
        }

        /// <summary>
        /// By how many windows the time between two launches of a ship has to grow for every window within
        /// <paramref name="seconds"/> to have the room for its waits, of <paramref name="roomSeconds"/> there are now
        /// (0: <see cref="DockedRoomSeconds"/> is then that room); at most <paramref name="most"/>, and without the windows no
        /// wait leads to all stations from. Negative when those are most. It asks the geometry alone, as
        /// <see cref="FindsAllStationsWithin"/>.
        /// </summary>
        internal int WindowsToWaitDocked(double roomSeconds, double seconds, double windowSeconds, int most)
        {
            ulong question = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(digestOfLegs, roomSeconds), most);
            if (!answers.TryGetValue((question, windowSeconds), out int more))
            {
                double needs = roomSeconds;
                int asked = 0, found = 0;
                BeginToLook();
                for (double shift = windowSeconds; shift <= seconds; shift += windowSeconds, asked++)
                {
                    double shortest = ShortestWaits(shift, needs, roomSeconds + most * windowSeconds);
                    if (double.IsInfinity(shortest))
                        continue;
                    found++;
                    needs = Math.Max(needs, shortest);
                }
                more = found == 0 || found < asked * ShareWithMoreStations ? -1
                    : (int)Math.Ceiling((needs - roomSeconds) / windowSeconds - 1e-9);
                Keep(question, windowSeconds, more);
            }
            if (more >= 0)
                DockedRoomSeconds = roomSeconds + more * windowSeconds;
            return more;
        }

        // The shortest a ship that arrives then has to wait in all, whatever its burns cost; any that is not over `enough` will
        // do. Infinite for none up to `most`, as far as the time to look for it goes.
        private double ShortestWaits(double arrives, double enough, double most)
        {
            lapsLeft = MostLapsAsked;
            List<Meeting> waysIn = SoonestFirst(MeetingsIn(dockedLegs[0].Way, arrives));
            foreach (double room in Rooms(enough, most))
            {
                double shortest = double.PositiveInfinity;
                foreach (Meeting way in waysIn)
                {
                    if (shortest <= enough)
                        break;
                    if (TryGoOn(way, arrives, Math.Min(room, shortest), MoonTour.Prices - 1))
                        shortest = Math.Min(shortest, AllWaits(way));
                }
                if (!double.IsInfinity(shortest))
                    return shortest;
            }
            return double.PositiveInfinity;
        }

        /// <summary>Whether every window within <paramref name="seconds"/> finds every station in place by itself, so that no
        /// ship has to wait docked.</summary>
        internal bool FindsAllStationsAlways(double seconds, double windowSeconds)
        {
            if (StationsNotMet.Count > 0 || ways[0].Stations.Count < StationsMet.Count || !(windowSeconds > 0.0))
                return false;
            ulong question = ReaimWindowDigest.Mix(digestOfAll, seconds);
            if (answers.TryGetValue((question, windowSeconds), out int known))
                return known > 0;
            turnsAsked = 0;
            bool all = true;
            for (double shift = windowSeconds; all && shift <= seconds; shift += windowSeconds)
                all = turnsAsked < MostTurnsAsked && HasAMeeting(ways[0], shift);
            Keep(question, windowSeconds, all ? 1 : 0);
            return all;
        }

        // The ways in to the first station, each with the ways on from there, the shortest wait first: the launch that arrives
        // first is flown (rules file, G4). A dearer burn only where those that do without wait longer than the room asked with.
        private List<Meeting> MeetingsDocked(double arrives)
        {
            var found = new List<Meeting>();
            BeginToLook();
            List<Meeting> waysIn = SoonestFirst(MeetingsIn(dockedLegs[0].Way, arrives));
            foreach (double room in Rooms(LongestWaitSecondsForStations, dockedRoomSeconds))
                for (int price = 0; price < MoonTour.Prices; price++)
                {
                    double most = room;
                    foreach (Meeting way in waysIn)
                    {
                        if (!TryGoOn(way, arrives, most, price))
                            continue;
                        found.Add(way);
                        // The others are for a way in that cannot be flown.
                        most = Math.Min(most, LongerWaitsOfOthers * AllWaits(way));
                    }
                    if (found.Count > 0)
                        return SoonestFirst(found);
                }
            return found;
        }

        private const double LongerWaitsOfOthers = 2.0;

        private static double AllWaits(Meeting way) => way.WaitSeconds + (way.Legs?.Sum(l => l.WaitSeconds) ?? 0.0);

        // By whole seconds: two turns at one moment wait alike, and a rounding error is not to choose between them.
        private static List<Meeting> SoonestFirst(List<Meeting> ways) => ways.OrderBy(m => Math.Round(AllWaits(m))).ToList();

        private bool TryGoOn(Meeting meeting, double arrives, double roomSeconds, int price)
        {
            int tries = MostWaysOnTried;
            var legs = new LegFlown[dockedLegs.Count];
            legs[0] = new LegFlown { OffsetSeconds = arrives + meeting.WaitSeconds, PathDeg = meeting.PathDeg };
            // Those of the way in are kept for every window that asks (MomentAt).
            var aims = (MoonBend.Aim[])meeting.Aims.Clone();
            if (!TryGoOnFrom(1, legs, aims, roomSeconds - meeting.WaitSeconds, price, ref tries))
                return false;
            meeting.Aims = aims;
            meeting.Legs = legs;
            return true;
        }

        // The first whole lap of the station it is docked at after which the next moon is in reach, with its station in place,
        // and the one after that from there. notBeforeSeconds: this part begins no sooner than so long after the recorded flight.
        private bool TryGoOnFrom(
            int l, LegFlown[] legs, MoonBend.Aim[] aims, double roomSeconds, int price, ref int tries, double notBeforeSeconds = double.NegativeInfinity)
        {
            if (l == dockedLegs.Count)
                return true;
            DockedLeg leg = dockedLegs[l];
            double lap = leg.From.LapSeconds, start = legs[l - 1].OffsetSeconds, notBefore = notBeforeSeconds;
            if (!(roomSeconds >= 0.0))
                return false;
            long first = (long)Math.Floor(start / lap), phase = (long)Math.Round((start - first * lap) * PhasesASecond);
            long last = first + (long)(roomSeconds / lap);
            for (long at = Math.Max(first, notBefore > start ? first + (long)Math.Ceiling((notBefore - start) / lap) : first); TryFindNext(leg, phase, ref at, last); at++)
            {
                double wait = (at - first) * lap, offset = start + wait;
                if (offset < notBefore)
                    continue;
                Onward onward = After(leg, phase, at, price);
                if (onward.Aims == null)
                {
                    if (!onward.NoTurn)
                        notBefore = offset + TryAgainRadians / leg.ClosingRate;
                    continue;
                }
                if (tries-- <= 0)
                    return false;
                legs[l] = new LegFlown { OffsetSeconds = offset, PathDeg = onward.PathDeg, WaitSeconds = wait };
                if (!TryGoOnFrom(l + 1, legs, aims, roomSeconds - wait, price, ref tries))
                    continue;
                foreach (int b in leg.Way.Only)
                    aims[b] = onward.Aims[b];
                return true;
            }
            return false;
        }

        private static double OffsetAt(DockedLeg leg, long phase, long lap) => lap * leg.From.LapSeconds + phase / PhasesASecond;

        // How the ship flies on after that lap.
        private Onward After(DockedLeg leg, long phase, long lap, int price)
        {
            if (leg.Onwards.TryGetValue((phase, lap, price), out Onward known))
                return known;
            double offset = OffsetAt(leg, phase, lap);
            var onward = new Onward
            {
                NoTurn = !TryTurnsNearAll(offset, leg.Way.Reach(bends, price), leg.Way.Only, out double from, out double to)
                    || !leg.Way.Tour.TryKeepTurnsForStations(offset, price, ref from, ref to),
            };
            if (!onward.NoTurn)
            {
                lapsLeft -= LapsOfAnAim;
                TryLeastBurn(leg.Way, offset, price, from, to, out onward.PathDeg, out onward.Aims);
            }
            return leg.Onwards[(phase, lap, price)] = onward;
        }

        // Moves `at` on to the next lap, up to `last`, after which the station is in place and the moon may be in reach for some
        // burn. False for none, or when there is no more to look at.
        private bool TryFindNext(DockedLeg leg, long phase, ref long at, long last)
        {
            if (!leg.InPlace.TryGetValue(phase, out LapsInPlace seen))
                leg.InPlace[phase] = seen = new LapsInPlace { Low = at, High = at };
            if (at < seen.Low)
            {
                var before = new List<long>();
                for (long lap = at; lap < seen.Low; )
                {
                    if (lapsLeft <= 0)
                        return false;
                    Look(leg, phase, ref lap, before);
                }
                seen.Laps.InsertRange(0, before.Where(lap => lap < seen.Low));
                seen.Low = at;
            }
            int next = seen.Laps.BinarySearch(at);
            next = next < 0 ? ~next : next;
            while (next == seen.Laps.Count && seen.High <= last && lapsLeft > 0)
            {
                Look(leg, phase, ref seen.High, seen.Laps);
                if (next < seen.Laps.Count && seen.Laps[next] < at)
                    next++;
            }
            if (next == seen.Laps.Count || seen.Laps[next] > last)
                return false;
            at = seen.Laps[next];
            return true;
        }

        // Looks at one lap, puts it into `found` when it will do, and goes on to the next that might.
        private void Look(DockedLeg leg, long phase, ref long lap, List<long> found)
        {
            lapsLeft--;
            double offset = OffsetAt(leg, phase, lap), apart = 0.0;
            if (!(Math.Abs(offset - leg.NearAt) < leg.NearForSeconds))
            {
                apart = SecondsApart(leg, offset, leg.Way.Reach(bends, MoonTour.Prices - 1));
                if (apart < 0.0)
                {
                    leg.NearAt = offset;
                    leg.NearForSeconds = -apart;
                }
            }
            if (!(apart > 0.0) && leg.Way.Tour.StationsAreInPlace(offset, leg.Way.LeftFrom))
                found.Add(lap);
            lap += Math.Max(1, (long)(apart / leg.From.LapSeconds));
        }

        // For at least so long no one turn of the path suits every moon of `leg`: two of them have still so far to come round.
        // Negative while one does: it does for at least so long before and after.
        private double SecondsApart(DockedLeg leg, double offsetSeconds, double[] reach)
        {
            double apart = double.NegativeInfinity;
            List<int> only = leg.Way.Only;
            for (int i = 0; i < only.Count; i++)
                leg.Round[i] = RoundSinceRecorded(only[i], offsetSeconds);
            for (int i = 1; i < only.Count; i++)
                for (int j = 0; j < i; j++)
                    apart = Math.Max(apart, Math.Abs(MoonTour.Near(leg.Round[i] - leg.Round[j])) - reach[only[i]] - reach[only[j]]);
            return apart / leg.ClosingRate;
        }

        // The fastest two of the moons of a leg come nearer to each other on their way round (radians a second).
        private double ClosingRateOf(List<int> only)
        {
            double fastest = double.NegativeInfinity, slowest = double.PositiveInfinity;
            foreach (int b in only)
            {
                MoonTour.VisitedMoon moon = tour.Find(bends.All[b].Moon);
                double e = moon.Orbit.Eccentricity, even = Math.Pow(1.0 - e * e, 1.5), level = Math.Abs(Math.Cos(moon.Orbit.Inclination));
                double high = Math.Abs(moon.Rate) * (1.0 + e) * (1.0 + e) / even / level, low = Math.Abs(moon.Rate) * (1.0 - e) * (1.0 - e) / even * level;
                fastest = Math.Max(fastest, moon.Rate > 0.0 ? high : -low);
                slowest = Math.Min(slowest, moon.Rate > 0.0 ? low : -high);
            }
            return Math.Max(fastest - slowest, 1e-12);
        }

        private static readonly List<int> NoCoasts = new List<int>(0);

        // The turn from `from` to `to` that asks the least of the ships.
        private bool TryLeastBurn(Way way, double offsetSeconds, int price, double from, double to, out double pathDeg, out MoonBend.Aim[] aims)
        {
            aims = null;
            pathDeg = 0.0;
            double least = double.PositiveInfinity;
            for (int k = 0; k <= TurnsAcross; k++)
            {
                double turn = from + (to - from) * k / TurnsAcross;
                MoonBend.Aim[] tried = way.Tour.StationAnglesFit(offsetSeconds, turn, price)
                    ? way.Tour.AimSome(bends, way.Only, offsetSeconds, turn, price) : null;
                double dearest = tried == null ? double.PositiveInfinity : 0.0;
                foreach (int b in tried == null ? NoCoasts : way.Only)
                    dearest = Math.Max(dearest, tried[b].BurnMetersPerSecond);
                if (!(dearest < least))
                    continue;
                least = dearest;
                aims = tried;
                pathDeg = OrbitArrivalTurn.Wrap180(turn / Degree);
            }
            return aims != null;
        }

        // The part of the flight between two waits that comes to `moon`: how it is flown, with the moon as that part has it.
        private MoonTour.VisitedMoon InItsLeg(MoonTour.VisitedMoon moon, Meeting meeting, out LegFlown flown)
        {
            for (int l = 0; l < dockedLegs.Count; l++)
                if (dockedLegs[l].Way.ArrivesAt(bends, moon.Name))
                {
                    flown = meeting.Legs[l];
                    return dockedLegs[l].Way.Tour.Find(moon.Name);
                }
            flown = meeting.Legs[0];
            return moon;
        }

        // How a window with docked waits is drawn: after each of them everything round the planet is turned anew.
        private sealed partial class Window : IMoonWaysOn
        {
            private readonly Dictionary<KeyValuePair<string, double>, KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>> goneOn =
                new Dictionary<KeyValuePair<string, double>, KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>>();

            public IReadOnlyList<WayOn> WaysOn(double pathDeg)
            {
                LegFlown[] legs = Find(pathDeg)?.Legs;
                if (legs == null)
                    return Array.Empty<WayOn>();
                if (!waysOn.TryGetValue(pathDeg, out WayOn[] known))
                {
                    known = new WayOn[legs.Length - 1];
                    for (int l = 1; l < legs.Length; l++)
                        known[l - 1] = new WayOn
                        {
                            FromUT = owner.DockedStays[l - 1].LeaveUT - TrajectoryMath.EdgeHoleSeconds,
                            ExtraDegrees = Math.IEEERemainder(legs[l].PathDeg - pathDeg, 360.0),
                        };
                    waysOn[pathDeg] = known;
                }
                return known;
            }

            private readonly Dictionary<double, WayOn[]> waysOn = new Dictionary<double, WayOn[]>();

            protected override double FurtherAt(double pathDeg, double recordedUT)
            {
                double further = 0.0;
                foreach (WayOn way in WaysOn(pathDeg))
                    if (recordedUT >= way.FromUT)
                        further = way.ExtraDegrees;
                return further;
            }

            public override List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg)
                => base.PutInto(turned == null || WaysOn(pathDeg).Count == 0 ? turned
                    : TurnedOn(turned, null, pathDeg).Segments, recordingId, pathDeg);

            public override IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
            {
                IPlaybackTrajectory aimed = base.TrajectoryOf(recorded, pathDeg);
                IReadOnlyList<WayOn> on = WaysOn(pathDeg);
                if (recorded?.RecordingId == null || on.Count == 0
                    || !(recorded.EndUT > on[0].FromUT) && !owner.DockedStays.Any(s => s.StayOrbit.HasValue && s.RecordingId == recorded.RecordingId))
                    return aimed;
                var key = new KeyValuePair<string, double>(recorded.RecordingId, pathDeg);
                if (goneOn.TryGetValue(key, out KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory> known) && ReferenceEquals(known.Key, aimed))
                    return known.Value;
                IReadOnlyList<OrbitSegment> orbits = aimed.OrbitSegments;
                List<TrackSection> sections = aimed.TrackSections;
                List<TrajectoryPoint> points = aimed.Points;
                foreach (Stay stay in owner.DockedStays)
                    if (stay.StayOrbit.HasValue && stay.RecordingId == recorded.RecordingId)
                        ClimbStayOrbit.Put(stay.StayOrbit.Value, stay.Body, recorded, ref orbits, ref sections, ref points);
                OrbitArrivalTurn.TurnedPieceSurface surface = TurnedOn(orbits, sections, pathDeg);
                surface.Points = points;
                if (string.Equals(aimed.TerminalOrbitBody, Planet.BodyName, StringComparison.Ordinal))
                    surface.TerminalTurn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), FurtherAt(pathDeg, recorded.EndUT));
                IPlaybackTrajectory result = new ReaimedPieceTrajectory(aimed, surface, 0.0, default(TurnedBodies));
                goneOn[key] = new KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>(aimed, result);
                return result;
            }

            // The orbits round the planet after each wait, turned as far as the path is from there on.
            private OrbitArrivalTurn.TurnedPieceSurface TurnedOn(IReadOnlyList<OrbitSegment> orbits, List<TrackSection> sections, double pathDeg)
            {
                double before = 0.0;
                var surface = new OrbitArrivalTurn.TurnedPieceSurface { Segments = orbits as List<OrbitSegment> ?? orbits?.ToList(), Sections = sections };
                foreach (WayOn way in WaysOn(pathDeg))
                {
                    OrbitArrivalTurn.TurnedPieceSurface next = OrbitArrivalTurn.TurnPieceSurface(
                        surface.Segments, surface.Sections, Planet.BodyName, way.ExtraDegrees - before, fromUT: way.FromUT);
                    next.Sections = next.Sections ?? surface.Sections;
                    surface = next;
                    before = way.ExtraDegrees;
                }
                return surface;
            }
        }
    }
}
