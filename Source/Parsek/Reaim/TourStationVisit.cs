using System;
using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// What a tour flies beside a station that goes round the common parent itself (route-and-loop-rules.md, "A station or
    /// ship in an orbit round the Sun"): it is a piece like that near a planet, but nothing there turns about a pole. The
    /// ship is where it was beside the station, said along the station's orbit (<see cref="OrbitAxes"/>), wherever that has
    /// come to. The piece begins at the end of the last orbit that led to the station and ends where the first one that
    /// leads away begins.
    /// </summary>
    internal sealed class TourStationVisit
    {
        /// <summary>An orbit on which the ship is this much faster or slower than the station leads to it or away, m/s; a
        /// slower one is flown beside it.</summary>
        internal const double PassingSpeed = 100.0;

        /// <summary>How much of a docked time is always shown, like that of a stay on the ground.</summary>
        private const double KeptDockedSeconds = TourStay.KeptOnTheGroundSeconds;

        // Two stretches of samples this near are one: a section ends at its last sample and the next begins at its first.
        private const double StretchesMeetSeconds = 1.0;

        // Two recorded times this near are one.
        private const double SameSeconds = 1e-3;

        internal TourStation Station { get; private set; }
        /// <summary>The recorded times it is flown between, infinite where the flight begins or ends there.</summary>
        internal double FromUT { get; private set; } = double.NegativeInfinity;
        internal double UntilUT { get; private set; } = double.PositiveInfinity;
        /// <summary>The recorded state against the station where the piece begins and ends; zero where the flight does.</summary>
        internal Vector3d EntryPos, EntryVel, ExitPos, ExitVel;
        /// <summary>The times docked, in order; the first begins before the flight and the last ends after it where no
        /// dock, or no undock, is flown.</summary>
        internal readonly List<KeyValuePair<double, double>> Docked = new List<KeyValuePair<double, double>>();
        /// <summary>The ship's own recorded orbits in the piece.</summary>
        internal readonly List<OrbitSegment> Coasts = new List<OrbitSegment>();
        private double mu;
        private List<TourTie> ties;
        private TourShipPlaces own;
        internal TourShipPlaces Own => own;

        internal bool HasEntry => !double.IsInfinity(FromUT);
        internal bool HasExit => !double.IsInfinity(UntilUT);

        internal bool IsAt(double recordedUT) => recordedUT >= FromUT && recordedUT <= UntilUT;

        /// <summary>
        /// Takes what was flown beside stations round <paramref name="root"/> out of the ship's orbits: one stretch named
        /// after the station (<see cref="TourStation.Body"/>) stands for each visit. Null with the reason where two such
        /// stations stand in one visit. Pure.
        /// </summary>
        /// <param name="ship">Where the ship was off its orbits, null when that is not known.</param>
        internal static List<TourStationVisit> TakeOut(
            List<OrbitSegment> segments, IReadOnlyList<TourTie> stations, string root, double mu, out string reason, TourShipPlaces ship = null)
        {
            reason = null;
            var visits = new List<TourStationVisit>();
            var ties = new List<TourTie>();
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].Station.Body != null)
                    ties.Add(stations[i]);
            ties.Sort((a, b) => a.RecordedUT.CompareTo(b.RecordedUT));
            for (int first = 0, last; first < ties.Count; first = last + 1)
            {
                TourStation station = ties[first].Station;
                // Taken along to a planet or onto another orbit and undocked there, it is no longer where it was flown to.
                if (first > 0 && ties[first].Undocks || !IsRoundTheRoot(segments, ties[first].RecordedUT, root))
                {
                    reason = TourPlan.ReasonStationAndMore;
                    return null;
                }
                var visit = new TourStationVisit { Station = station, mu = mu, own = ship, ties = new List<TourTie> { ties[first] } };
                for (last = first; last + 1 < ties.Count
                    && !segments.Exists(s => s.startUT >= ties[last].RecordedUT - SameSeconds && s.endUT <= ties[last + 1].RecordedUT + SameSeconds
                        && (s.bodyName != root || visit.LeadsPast(s, s.startUT))); last++)
                    if (ties[last + 1].Station.Pid != station.Pid)
                    {
                        reason = TourPlan.ReasonStationAndMore;
                        return null;
                    }
                    else
                        visit.ties.Add(ties[last + 1]);
                visit.ReadDocks();
                visit.TakeFrom(segments, root, ties[first].RecordedUT, !ties[first].Undocks, ties[last].RecordedUT, ties[last].Undocks);
                visits.Add(visit);
            }
            return visits;
        }

        /// <summary>A visit that only is where a ship parts from another one, at <paramref name="recordedUT"/>: nothing is flown
        /// beside that one, and the way on begins there with its speed.</summary>
        internal static TourStationVisit PartingFrom(TourStation ship, double recordedUT, double mu)
            => new TourStationVisit
            {
                Station = ship, mu = mu, UntilUT = recordedUT,
                ties = new List<TourTie> { new TourTie { Body = ship.Body.Name, RecordedUT = recordedUT, Station = ship, Undocks = true } },
            };

        private static bool IsRoundTheRoot(List<OrbitSegment> segments, double ut, string root)
        {
            int next = segments.FindIndex(s => s.endUT >= ut);
            return next < 0 ? segments.Count == 0 || segments[segments.Count - 1].bodyName == root
                : segments[next].bodyName == root || segments[next].startUT > ut && next > 0 && segments[next - 1].bodyName == root;
        }

        private void ReadDocks()
        {
            double from = ties[0].Undocks ? double.NegativeInfinity : double.NaN;
            foreach (TourTie tie in ties)
                if (!tie.Undocks)
                    from = double.IsNaN(from) ? tie.RecordedUT : from;
                else if (!double.IsNaN(from))
                {
                    Docked.Add(new KeyValuePair<double, double>(from, tie.RecordedUT));
                    from = double.NaN;
                }
            if (!double.IsNaN(from))
                Docked.Add(new KeyValuePair<double, double>(from, double.PositiveInfinity));
        }

        /// <summary>True for an orbit round the root on which a ship goes along with one of the stations of
        /// <paramref name="ties"/> from its start to its end. Pure.</summary>
        internal static bool IsBeside(in OrbitSegment s, IReadOnlyList<TourTie> ties, string root, double mu)
        {
            if (s.bodyName != root || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out TwoBodyOrbit ship))
                return false;
            for (int i = 0; ties != null && i < ties.Count; i++)
                if (ties[i].Station?.Body != null && ties[i].Station.GoesAlong(ship, s.startUT, PassingSpeed) && ties[i].Station.GoesAlong(ship, s.endUT, PassingSpeed))
                    return true;
            return false;
        }

        // True when the ship is on its way past the station rather than beside it on this orbit.
        private bool LeadsPast(in OrbitSegment s, double ut)
            => TryBeside(s, ut, out _, out Vector3d speed) && speed.magnitude > PassingSpeed;

        private void TakeFrom(List<OrbitSegment> segments, string root, double firstUT, bool comes, double lastUT, bool leaves)
        {
            int before = -1, after = segments.Count;
            for (int i = 0; comes && i < segments.Count && segments[i].startUT < firstUT; i++)
                if (segments[i].bodyName != root)
                    before = -1;
                // Of a way that never was much faster than the station the first orbit leads there.
                else if (before < 0 || LeadsPast(segments[i], Math.Min(segments[i].endUT, firstUT)))
                    before = i;
            for (int i = segments.Count - 1; i > before && segments[i].endUT > lastUT; i--)
                if (segments[i].bodyName != root)
                    after = segments.Count;
                else if (after == segments.Count && leaves && i + 1 < segments.Count || LeadsPast(segments[i], Math.Max(segments[i].startUT, lastUT)))
                    after = i;
            for (int i = before + 1; i < after; i++)
                Coasts.Add(segments[i]);
            if (before >= 0)
            {
                OrbitSegment to = segments[before];
                if (to.endUT > firstUT)
                    to.endUT = firstUT;
                segments[before] = to;
                FromUT = to.endUT;
                TryBeside(to, FromUT, out EntryPos, out EntryVel);
            }
            if (after < segments.Count)
            {
                OrbitSegment away = segments[after];
                if (away.startUT < lastUT)
                    away.startUT = lastUT;
                segments[after] = away;
                UntilUT = away.startUT;
                TryBeside(away, UntilUT, out ExitPos, out ExitVel);
            }
            int stays = Docked.Count - 1;
            if (HasExit && stays >= 0 && double.IsPositiveInfinity(Docked[stays].Value))
                Docked[stays] = new KeyValuePair<double, double>(Docked[stays].Key, TakesItAlongFromUT(lastUT));
            double from = HasEntry ? FromUT : Math.Min(firstUT, Coasts.Count > 0 ? Coasts[0].startUT : firstUT) - 1.0;
            double until = HasExit ? UntilUT : Math.Max(lastUT, Coasts.Count > 0 ? Coasts[Coasts.Count - 1].endUT : lastUT) + 1.0;
            segments.RemoveRange(before + 1, after - before - 1);
            TwoBodyOrbit orbit = Station.Body.Orbit;
            orbit.Epoch -= Station.LaterSeconds;
            segments.Insert(before + 1, BallisticExtrapolator.CreateSegmentStoredFrame(orbit, Station.Body.Name, from, until));
        }

        // A ship that leaves with the station docked to it is with it up to the burn it leaves by: from there it is drawn where it was.
        private double TakesItAlongFromUT(double dockUT)
        {
            double coasted = Coasts.Count > 0 ? Math.Min(Math.Max(dockUT, Coasts[Coasts.Count - 1].endUT), UntilUT) : dockUT, from = UntilUT;
            // A burn and the coast after it are two stretches.
            for (bool earlier = own != null; earlier; )
            {
                earlier = false;
                foreach (KeyValuePair<double, double> time in own.Covered)
                    if (time.Key < from && time.Value >= from - StretchesMeetSeconds)
                    {
                        from = time.Key;
                        earlier = true;
                    }
            }
            return from < UntilUT ? Math.Max(coasted, from) : coasted;
        }

        // The recorded state on an orbit against the station then, both in space.
        private bool TryBeside(in OrbitSegment s, double ut, out Vector3d offset, out Vector3d speed)
        {
            offset = speed = Vector3d.zero;
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, mu, out TwoBodyOrbit ship))
                return false;
            ship.GetStateAtUT(ut, out Vector3d at, out Vector3d velocity);
            RecordedStateAt(ut, out Vector3d place, out Vector3d goes);
            offset = at - place;
            speed = velocity - goes;
            return true;
        }

        /// <summary>The longest time docked, for a launch to make shorter or longer; null when it is shorter than what is
        /// always shown, or another ship of the mission is flown in it.</summary>
        internal TourStay LongestDocked(Func<double, double, bool, bool> alone)
        {
            TourStay stay = null;
            foreach (KeyValuePair<double, double> docked in Docked)
            {
                double from = docked.Key + ClearOfTheDockSeconds, until = docked.Value - ClearOfTheDockSeconds;
                if (double.IsInfinity(until - from) || !(until - from > (stay != null ? stay.UntilUT - stay.FromUT : KeptDockedSeconds))
                    || alone == null || !alone(from, until, true))
                    continue;
                stay = TourStay.BesideAStation(from, until);
            }
            return stay;
        }

        private const double ClearOfTheDockSeconds = 1.0;

        /// <summary>A vector said against the station at <paramref name="recordedUT"/>, along its orbit the same at
        /// <paramref name="liveUT"/>.</summary>
        internal Vector3d AsThen(Vector3d recorded, double recordedUT, double liveUT) => InSpace(Along(recorded, recordedUT), liveUT);

        /// <summary>
        /// The orbits of a ship of the mission beside the station, from <paramref name="from"/> to <paramref name="until"/>
        /// in recorded time, where a launch plays that so much later: at every time as far from the station along its orbit
        /// as it was. The ship that comes and leaves (<paramref name="ends"/>) goes along with the station while it is docked,
        /// and straight on over what was not recorded; another one has no orbit there. Pure.
        /// </summary>
        internal void AddOrbits(List<OrbitSegment> to, IReadOnlyList<OrbitSegment> coasts, TourShipPlaces places, bool ends,
            double from, double until, double liveMinusRecorded, string root)
        {
            var drawn = new Drawn { To = to, Coasts = CoastsRound(coasts, root), Places = places, Ends = ends, Later = liveMinusRecorded, Root = root };
            for (double at = from; at < until; )
            {
                double next = until;
                bool docked = false, docks = false;
                for (int i = 0; ends && i < Docked.Count; i++)
                    if (at >= Docked[i].Key && at < Docked[i].Value)
                    {
                        docked = true;
                        next = Math.Min(until, Docked[i].Value);
                    }
                    else if (Docked[i].Key > at && Docked[i].Key <= next)
                    {
                        next = Docked[i].Key;
                        docks = true;
                    }
                if (docked)
                    to.Add(TourLaunch.InRecordedTime(Station.Body.Orbit, root, liveMinusRecorded, at, next));
                else
                    AddFree(drawn, at, ends && Docked.Exists(stay => stay.Value == at) ? Vector3d.zero : ends && at == FromUT ? Along(EntryPos, at) : (Vector3d?)null,
                        next, docks ? Vector3d.zero : ends && next == UntilUT ? Along(ExitPos, next) : (Vector3d?)null);
                at = next;
            }
        }

        // One ship whose orbits are made.
        private sealed class Drawn
        {
            internal List<OrbitSegment> To, Coasts;
            internal TourShipPlaces Places;
            internal bool Ends;
            internal double Later;
            internal string Root;
        }

        private static List<OrbitSegment> CoastsRound(IReadOnlyList<OrbitSegment> coasts, string root)
        {
            var round = new List<OrbitSegment>();
            for (int i = 0; coasts != null && i < coasts.Count; i++)
                if (!coasts[i].isPredicted && coasts[i].bodyName == root && coasts[i].endUT > coasts[i].startUT)
                    round.Add(coasts[i]);
            return round;
        }

        // Where the ship was along the station's orbit; null for a time that was not recorded.
        private Vector3d? PlaceOf(Drawn ship, double ut)
        {
            foreach (OrbitSegment s in ship.Coasts)
                if (ut >= s.startUT && ut <= s.endUT && TryBeside(s, ut, out Vector3d offset, out _))
                    return Along(offset, ut);
            if (ship.Places == null || !ship.Places.TryAt(ut, out double readUT, out Vector3d place))
                return null;
            RecordedStateAt(readUT, out Vector3d station, out _);
            return Along(place - station, readUT);
        }

        private void AddFree(Drawn ship, double from, Vector3d? first, double until, Vector3d? last)
        {
            var recorded = new List<KeyValuePair<double, double>>(ship.Places != null ? ship.Places.Covered : new List<KeyValuePair<double, double>>());
            foreach (OrbitSegment s in ship.Coasts)
                recorded.Add(new KeyValuePair<double, double>(s.startUT, s.endUT));
            var marks = new List<double> { from, until };
            foreach (KeyValuePair<double, double> time in recorded)
                foreach (double ut in new[] { time.Key, time.Value })
                    if (ut > from + SameSeconds && ut < until - SameSeconds)
                        marks.Add(ut);
            marks.Sort();
            var places = new Vector3d?[marks.Count];
            for (int i = 0; i < marks.Count; i++)
                places[i] = (i == 0 ? first : i == marks.Count - 1 ? last : null) ?? PlaceOf(ship, marks[i]);
            int known = Array.FindIndex(places, p => p.HasValue);
            Vector3d here = places[Math.Max(known, 0)] ?? Vector3d.zero;
            for (int i = 1; i < marks.Count; i++)
            {
                if (!(marks[i] > marks[i - 1] + SameSeconds) && i < marks.Count - 1)
                    continue;
                double middle = 0.5 * (marks[i - 1] + marks[i]);
                bool isRecorded = places[i - 1].HasValue && places[i].HasValue && recorded.Exists(time => time.Key <= middle && time.Value >= middle);
                Vector3d there = places[i] ?? here;
                if (isRecorded || ship.Ends)
                    AddBetween(ship, marks[i - 1], places[i - 1] ?? here, marks[i], there, isRecorded, MostSplits);
                here = there;
            }
        }

        // As few orbits as follow what was recorded closely enough.
        private void AddBetween(Drawn ship, double from, Vector3d here, double until, Vector3d there, bool isRecorded, int splits)
        {
            double middle = 0.5 * (from + until);
            bool made = TryThrough(from + ship.Later, here, until + ship.Later, there, out TwoBodyOrbit orbit);
            bool fits = made && until - from <= LongestShareOfALap * Station.Body.LapSeconds;
            for (int k = 1; fits && isRecorded && until - from > LeastSeconds && k < 4; k++)
            {
                double ut = from + 0.25 * k * (until - from);
                if (!(PlaceOf(ship, ut) is Vector3d was))
                    continue;
                orbit.GetStateAtUT(ut + ship.Later, out Vector3d at, out _);
                Station.Body.StateAt(ut + ship.Later, out Vector3d station, out _);
                fits = (at - station - InSpace(was, ut + ship.Later)).magnitude <= Math.Max(LeastOffMetres, OffShare * was.magnitude);
            }
            if (fits || splits == 0)
            {
                if (made)
                    ship.To.Add(TourLaunch.InRecordedTime(orbit, ship.Root, ship.Later, from, until));
                return;
            }
            Vector3d between = (isRecorded ? PlaceOf(ship, middle) : null) ?? 0.5 * (here + there);
            AddBetween(ship, from, here, middle, between, isRecorded, splits - 1);
            AddBetween(ship, middle, between, until, there, isRecorded, splits - 1);
        }

        private const int MostSplits = 10;
        private const double LeastSeconds = 1.0, LeastOffMetres = 5.0, OffShare = 0.005, LongestShareOfALap = 0.05;

        // The orbit that leads from one place beside the station to the next. Straight there first, then as much further
        // as that came out short.
        private bool TryThrough(double fromUT, Vector3d here, double untilUT, Vector3d there, out TwoBodyOrbit orbit)
        {
            Station.Body.StateAt(fromUT, out Vector3d start, out _);
            Station.Body.StateAt(untilUT, out Vector3d end, out _);
            start += InSpace(here, fromUT);
            end += InSpace(there, untilUT);
            double seconds = untilUT - fromUT;
            // Half of what the Sun bends the way by is speed at its start.
            double radius = start.magnitude;
            Vector3d velocity = (end - start) / seconds + 0.5 * seconds * mu / (radius * radius * radius) * start;
            for (int i = 0; ; i++)
            {
                if (!TwoBodyOrbit.TryCreate(start, velocity, mu, fromUT, out orbit))
                    return false;
                orbit.GetStateAtUT(untilUT, out Vector3d comes, out _);
                if (i == ThroughSteps)
                    return true;
                velocity += (end - comes) / seconds;
            }
        }

        private const int ThroughSteps = 4;

        // An offset at a recorded time, along the station's orbit.
        private Vector3d Along(Vector3d offset, double recordedUT)
        {
            RecordedStateAt(recordedUT, out Vector3d position, out Vector3d velocity);
            return OrbitAxes.TryInto(position, velocity, offset, out Vector3d along) ? along : Vector3d.zero;
        }

        private Vector3d InSpace(Vector3d along, double liveUT)
        {
            Station.Body.StateAt(liveUT, out Vector3d position, out Vector3d velocity);
            return OrbitAxes.TryOutOf(position, velocity, along, out Vector3d offset) ? offset : Vector3d.zero;
        }

        /// <summary>
        /// Where the station was at a recorded time, and how fast. The ship was at it at every dock and undock, and it is where
        /// the ship is while they are docked; in between it is on the orbit it has today. A station the ship pushed as it left
        /// comes to stand tens of thousands of km further on in a year, so what is read at one dock says nothing of the next.
        /// </summary>
        private void RecordedStateAt(double ut, out Vector3d position, out Vector3d velocity)
        {
            int after = ties.FindIndex(tie => tie.RecordedUT > ut), before = (after < 0 ? ties.Count : after) - 1;
            ties[Math.Max(before, 0)].Station.RecordedStateAt(ut, out position, out velocity);
            if (before < 0 || after < 0)
                return;
            double share = (ut - ties[before].RecordedUT) / (ties[after].RecordedUT - ties[before].RecordedUT);
            ties[after].Station.RecordedStateAt(ut, out Vector3d next, out Vector3d goes);
            position += share * (next - position);
            velocity += share * (goes - velocity);
            if (ties[before].Undocks || own == null || !own.TryAt(ut, out double readUT, out Vector3d ship) || readUT != ut)
                return;
            position = ship;
        }
    }
}
