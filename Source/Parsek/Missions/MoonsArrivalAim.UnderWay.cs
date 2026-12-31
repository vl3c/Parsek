using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    // The docked waits of ships that are under way, over a new build of their flight. A push of a station by a metre can make
    // another wait the shortest, and the ship would leave its dock at once, or be found somewhere else. So a ship keeps what it
    // has flown, and the waits it left with for as long as they lead to its next stations; when they no longer do, it is planned
    // anew from where it is now.
    internal sealed partial class MoonsArrivalAim
    {
        /// <summary>One launch with its waits, as it was flown at the last build.</summary>
        internal sealed class DockedFlight
        {
            /// <summary>When it is at the planet's edge without a wait, so long after the recorded flight
            /// (<see cref="LandingTurnHold.Terms.ArrivalShiftSeconds"/>).</summary>
            internal double ArrivesSeconds;
            /// <summary>For the way in, and after each docked wait: so long after the recorded flight, on a path turned by so much,
            /// after so many laps of the station.</summary>
            internal double[] OffsetSeconds, PathDeg;
            internal long[] Laps;
            /// <summary>From when it is read as under way, until when, and the time between two launches of the whole flight.</summary>
            internal double FromUT, UntilUT, WindowSeconds;
            /// <summary>Whether a later launch came to a station first, so that a supply route did not send it; null where nobody asked.</summary>
            internal bool? Overtaken;

            internal bool IsUnderWay(double nowUT) => nowUT >= FromUT && nowUT < UntilUT;

            /// <summary>Whether its run is over and a supply route may still owe its cargo: one that left before it, at the planet at
            /// <paramref name="firstArrivesSeconds"/>, has not come home yet, and cargo is handed over in that order.</summary>
            internal bool MayBeOwed(double nowUT, double firstArrivesSeconds)
                => Overtaken == false && nowUT >= UntilUT && ArrivesSeconds > firstArrivesSeconds + 0.5 * WindowSeconds;

            /// <summary>Whether it is the launch that is at the planet's edge then.</summary>
            internal bool Is(double arrivesSeconds) => Math.Abs(ArrivesSeconds - arrivesSeconds) < 0.5 * WindowSeconds;
        }

        // A ship is read as under way so much of its way there before it leaves: which hour it leaves at is not known yet here.
        private const double SoonUnderWayShare = 0.25;
        // One moment read twice, and one turn: past this a ship on its way would be seen to jump.
        private const double SameMomentSeconds = 1.0, SamePathDeg = 1e-3;

        private double leavesUT, edgeUT, endsUT, nowUT, windowOfAllSeconds;
        private readonly List<DockedFlight> underWay = new List<DockedFlight>();
        // Those, the ones that come in another way now, and those whose cargo is still owed: whether a route sent them stays as it was.
        private readonly List<DockedFlight> sent = new List<DockedFlight>();

        /// <summary>The ships it was given then, of the whole flight: a loaded save makes it again with them.</summary>
        internal IReadOnlyList<DockedFlight> GivenShips { get; private set; } = Array.Empty<DockedFlight>();
        // What was asked of each window since: the turn of the path its ship flies, and whether a route sends it.
        private readonly Dictionary<double, (double? PathDeg, bool? Overtaken)> flown = new Dictionary<double, (double? PathDeg, bool? Overtaken)>();

        /// <summary>
        /// Has the ships of <paramref name="before"/> that are under way at <paramref name="nowUT"/> keep their waits. The recorded
        /// flight left at <paramref name="leavesUT"/>, was at the planet's edge at <paramref name="edgeUT"/> and is over at
        /// <paramref name="endsUT"/>; the ships of the whole flight leave every <paramref name="windowSeconds"/>.
        /// </summary>
        internal void KeepShipsUnderWay(
            IReadOnlyList<DockedFlight> before, double leavesUT, double edgeUT, double endsUT, double windowSeconds, double nowUT)
        {
            (this.leavesUT, this.edgeUT, this.endsUT, windowOfAllSeconds, this.nowUT) = (leavesUT, edgeUT, endsUT, windowSeconds, nowUT);
            GivenShips = before;
            underWay.Clear();
            sent.Clear();
            windows.Clear();
            foreach (DockedFlight flight in before)
            {
                // The others are of the further ships of the flight.
                double off = Math.IEEERemainder(flight.ArrivesSeconds - firstOffsetSeconds, cadenceSeconds);
                if (Math.Abs(off) >= 0.5 * windowSeconds)
                    continue;
                sent.Add(flight);
                // One that is home keeps them too: planned anew, its cargo would come later, or never where no wait leads on now.
                if (AsItLeft(flight) is DockedFlight kept)
                    underWay.Add(kept);
            }
        }

        /// <summary>Whether it has a plan of its own for that launch, which is newer than what builds before it knew.</summary>
        internal bool Knows(DockedFlight flight)
            => underWay.Exists(f => f.Is(flight.ArrivesSeconds)) || flown.Any(w => w.Value.PathDeg.HasValue && flight.Is(w.Key));

        /// <summary>Its launches that are under way at <paramref name="atUT"/>: those it was asked for since it was made, and those
        /// it was given. Empty for a flight that does not wait docked.</summary>
        internal List<DockedFlight> ShipsUnderWay(double atUT)
        {
            var found = new List<DockedFlight>();
            if (dockedLegs == null || !(windowOfAllSeconds > 0.0))
                return found;
            foreach (KeyValuePair<double, (double? PathDeg, bool? Overtaken)> window in flown)
            {
                if (!(window.Value.PathDeg is double pathDeg) || atUT < FromUT(window.Key) || atUT > endsUT + window.Key + dockedRoomSeconds + lapSeconds
                    || !(Of(window.Key).Find(pathDeg) is Meeting meeting) || meeting.Legs == null)
                    continue;
                DockedFlight flight = Read(meeting, window.Key);
                flight.Overtaken = WasOvertaken(window.Key) ?? window.Value.Overtaken;
                found.Add(flight);
            }
            found.AddRange(underWay.Where(kept => !found.Exists(f => f.Is(kept.ArrivesSeconds))).ToList());
            found.RemoveAll(f => !f.IsUnderWay(atUT));
            return found;
        }

        /// <summary>Its launches whose run is over and whose cargo may still be owed (<see cref="DockedFlight.MayBeOwed"/>).</summary>
        internal List<DockedFlight> ShipsStillOwed(double atUT, double firstArrivesSeconds)
        {
            if (dockedLegs == null || !(windowOfAllSeconds > 0.0))
                return new List<DockedFlight>();
            List<DockedFlight> found = underWay.FindAll(f => f.MayBeOwed(atUT, firstArrivesSeconds));
            foreach (KeyValuePair<double, (double? PathDeg, bool? Overtaken)> window in flown)
                if (!found.Exists(f => f.Is(window.Key)) && window.Key > firstArrivesSeconds && window.Value.PathDeg is double pathDeg && atUT >= FromUT(window.Key)
                    && Of(window.Key).Find(pathDeg) is Meeting meeting && meeting.Legs != null)
                {
                    DockedFlight flight = Read(meeting, window.Key);
                    flight.Overtaken = WasOvertaken(window.Key) ?? window.Value.Overtaken;
                    if (flight.MayBeOwed(atUT, firstArrivesSeconds))
                        found.Add(flight);
                }
            return found;
        }

        private double FromUT(double arrives) => leavesUT + arrives - SoonUnderWayShare * (edgeUT - leavesUT);

        public bool? WasOvertaken(double arrivalShiftSeconds) => sent.Find(f => f.Is(arrivalShiftSeconds))?.Overtaken;

        public void NoteOvertaken(double arrivalShiftSeconds, bool isOvertaken)
        {
            flown.TryGetValue(arrivalShiftSeconds, out (double? PathDeg, bool? Overtaken) known);
            flown[arrivalShiftSeconds] = (known.PathDeg, isOvertaken);
        }

        private void NoteFlown(double arrives, double pathDeg)
        {
            if (!flown.TryGetValue(arrives, out (double? PathDeg, bool? Overtaken) known) || known.PathDeg != pathDeg)
                flown[arrives] = (pathDeg, known.Overtaken);
        }

        private DockedFlight Read(Meeting meeting, double arrives) => new DockedFlight
        {
            ArrivesSeconds = arrives, WindowSeconds = windowOfAllSeconds,
            FromUT = FromUT(arrives), UntilUT = endsUT + meeting.Legs[meeting.Legs.Length - 1].OffsetSeconds,
            OffsetSeconds = Array.ConvertAll(meeting.Legs, l => l.OffsetSeconds),
            PathDeg = meeting.Legs.Select((l, i) => i == 0 ? meeting.PathDeg : l.PathDeg).ToArray(),
            Laps = meeting.Legs.Select((l, i) => i == 0 ? 0L : (long)Math.Round(l.WaitSeconds / dockedLegs[i].From.LapSeconds)).ToArray(),
        };

        // The recorded instant part `l` of the flight begins at: the planet's edge, or the end of a docked stay.
        private double BeginsUT(int l) => l == 0 ? edgeUT : dockedLegs[l].From.LeaveUT;

        // `flight` by what the stations answer now; null where nothing of it is to be kept.
        private DockedFlight AsItLeft(DockedFlight flight)
        {
            int count = dockedLegs.Count;
            if (flight.OffsetSeconds.Length != count || flight.PathDeg.Length != count || flight.Laps.Length != count)
                return null;
            bool IsFlown(int l) => BeginsUT(l) + flight.OffsetSeconds[l] <= nowUT;
            foreach (Meeting meeting in MeetingsIn(flight.ArrivesSeconds))
            {
                if (meeting.Legs == null)
                    continue;
                DockedFlight now = Read(meeting, flight.ArrivesSeconds);
                if (Enumerable.Range(0, count).All(l => now.Laps[l] == flight.Laps[l] && (l > 0 && !IsFlown(l)
                        || Math.Abs(now.OffsetSeconds[l] - flight.OffsetSeconds[l]) <= SameMomentSeconds
                            && Math.Abs(OrbitArrivalTurn.Wrap180(now.PathDeg[l] - flight.PathDeg[l])) <= SamePathDeg)))
                {
                    now.Overtaken = flight.Overtaken;
                    return now;
                }
            }
            if (!TryFlyOn(flight, flight.ArrivesSeconds, IsFlown, out Meeting kept))
                return null;
            DockedFlight on = Read(kept, flight.ArrivesSeconds);
            on.Overtaken = flight.Overtaken;
            return on;
        }

        // The flight with what it has flown as it was, and the rest with the waits it left with, or anew from now where those no
        // longer lead to its stations. Where nothing does any more it flies on as it left.
        private bool TryFlyOn(DockedFlight flight, double arrives, Func<int, bool> isFlown, out Meeting meeting)
        {
            meeting = null;
            BeginToLook();
            var legs = new LegFlown[dockedLegs.Count];
            var aims = new MoonBend.Aim[bends.All.Count];
            int dearest = 0;
            for (int l = 0; l < legs.Length; l++)
            {
                DockedLeg leg = dockedLegs[l];
                double before = l == 0 ? arrives : legs[l - 1].OffsetSeconds, offset = flight.OffsetSeconds[l];
                MoonBend.Aim[] part;
                int price;
                if (l == 0 || isFlown(l))
                {
                    if (!isFlown(l) && !leg.Way.Tour.StationsAreInPlace(offset, leg.Way.LeftFrom))
                        return false;
                    if (!TryAimAsFlown(leg.Way, offset, flight.PathDeg[l], out part, out price))
                    {
                        // A ship that is home flies nothing any more: only when it docked is still asked, for its cargo.
                        if (nowUT < flight.UntilUT)
                            return false;
                        (part, price) = (new MoonBend.Aim[aims.Length], 0);
                    }
                    legs[l] = new LegFlown { OffsetSeconds = offset, PathDeg = flight.PathDeg[l], WaitSeconds = Math.Max(0.0, offset - before) };
                }
                else
                {
                    double lap = leg.From.LapSeconds;
                    long first = (long)Math.Floor(before / lap), phase = (long)Math.Round((before - first * lap) * PhasesASecond), at = first + flight.Laps[l];
                    Onward onward = null;
                    for (price = 0; leg.Way.Tour.StationsAreInPlace(before + flight.Laps[l] * lap, leg.Way.LeftFrom) && price < MoonTour.Prices; price++)
                        if ((onward = After(leg, phase, at, price)).Aims != null)
                            break;
                    if (onward?.Aims == null)
                    {
                        // Not yet at the planet's edge, it comes in another way where nothing leads on from this one.
                        if (!TryGoOnSoonest(l, legs, aims, dockedRoomSeconds - (before - arrives), out price))
                            return isFlown(0) && TryFlyOn(flight, arrives, x => true, out meeting);
                        dearest = Math.Max(dearest, price);
                        break;
                    }
                    part = onward.Aims;
                    legs[l] = new LegFlown { OffsetSeconds = before + flight.Laps[l] * lap, PathDeg = onward.PathDeg, WaitSeconds = flight.Laps[l] * lap };
                }
                dearest = Math.Max(dearest, price);
                foreach (int b in leg.Way.Only)
                    aims[b] = part[b];
            }
            meeting = new Meeting
            {
                PathDeg = legs[0].PathDeg, WaitSeconds = legs[0].WaitSeconds, FirstSeconds = legs[0].WaitSeconds, Price = dearest,
                DearestBurn = aims.Max(a => a.BurnMetersPerSecond), Way = dockedLegs[0].Way, Aims = aims, Legs = legs,
            };
            return true;
        }

        // From the dock it is at, or comes to, by the shortest wait from now on: a dearer burn only where those that do without
        // wait longer, as for a launch (MeetingsDocked).
        private bool TryGoOnSoonest(int l, LegFlown[] legs, MoonBend.Aim[] aims, double most, out int price)
        {
            foreach (double room in Rooms(LongestWaitSecondsForStations, most))
                for (price = 0; price < MoonTour.Prices; price++)
                {
                    int tries = MostWaysOnTried;
                    if (TryGoOnFrom(l, legs, aims, room, price, ref tries, nowUT - BeginsUT(l)))
                        return true;
                }
            price = MoonTour.Prices;
            return false;
        }

        private bool TryAimAsFlown(Way way, double offsetSeconds, double pathDeg, out MoonBend.Aim[] aims, out int price)
        {
            aims = null;
            for (price = 0; price < MoonTour.Prices; price++)
                if ((aims = way.Aim(bends, offsetSeconds, pathDeg * Degree, price)) != null)
                    return true;
            return false;
        }

        // The ways of a window: of a ship that is under way its own alone. Which of several it left by hung on which of them its
        // path could come round to, and a new one among them could be the first it can.
        private List<Meeting> WithTheShipUnderWay(double arrives, List<Meeting> found)
        {
            DockedFlight kept = dockedLegs == null ? null : underWay.Find(f => f.Is(arrives));
            return kept != null && TryFlyOn(kept, arrives, l => true, out Meeting flown) ? new List<Meeting> { flown } : found;
        }

        private IEnumerable<double> KeptNumbers()
            => underWay.SelectMany(f => f.OffsetSeconds.Concat(f.PathDeg).Prepend(f.ArrivesSeconds));
    }
}
