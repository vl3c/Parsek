using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal struct FlightSecond
    {
        internal FlightPlace Place;
        internal string World;
        internal double WorldRadius;
    }

    /// <summary>Where a ship was low in the air at each whole second of a time.</summary>
    internal sealed class FlightSecondReader : FlightReader
    {
        /// <summary>Over a longer time between two samples the ship was anywhere. The recorder waits 8 s at most.</summary>
        private const double LongestSeconds = 9;

        internal readonly List<FlightSecond> Seconds = new List<FlightSecond>();
        private readonly double fromUT, untilUT;
        private FlightPlace last;
        private bool hasLast;

        internal FlightSecondReader(double fromUT, double untilUT)
        {
            this.fromUT = fromUT;
            this.untilUT = untilUT;
        }

        /// <summary>It is past the time it was asked for.</summary>
        internal bool IsDone { get; private set; }

        internal override void Sample(ref FlightSample sample)
        {
            FlightPlace now = sample.Place;
            IsDone = now.UT > untilUT;
            bool isLow = FlightAirReader.IsLow(ref sample);
            if (isLow && now.UT >= fromUT)
            {
                bool follows = hasLast && !sample.IsNewStart && now.UT - last.UT <= LongestSeconds;
                double first = Math.Ceiling(follows ? Math.Max(last.UT, fromUT) : now.UT);
                for (double ut = first; ut <= Math.Min(now.UT, untilUT); ut++)
                {
                    if (Seconds.Count == 0 || Seconds[Seconds.Count - 1].Place.UT < ut)
                        Seconds.Add(new FlightSecond { Place = follows ? Between(last, now, ut) : now, World = sample.Body.Name, WorldRadius = sample.Body.Radius });
                }
            }
            hasLast = isLow;
            last = now;
        }

        internal override void Orbit(ref FlightOrbit orbit) => hasLast = false;

        private static FlightPlace Between(FlightPlace a, FlightPlace b, double ut)
        {
            double t = b.UT > a.UT ? (ut - a.UT) / (b.UT - a.UT) : 1, east = b.Longitude - a.Longitude;
            east -= 360 * Math.Round(east / 360);
            return new FlightPlace
            {
                UT = ut, Latitude = a.Latitude + (b.Latitude - a.Latitude) * t, Longitude = a.Longitude + east * t, Altitude = a.Altitude + (b.Altitude - a.Altitude) * t,
            };
        }
    }

    /// <summary>
    /// When two own ships flew near each other. One flight alone does not say it, and no rule reads a sample, so this is a step of its own:
    /// the coarse tracks tell which flights may have met (<see cref="FlightPairs"/>), and of those alone the samples are read once more.
    /// What came out is kept under the keys of both flights.
    /// </summary>
    internal sealed class FlightMeetings
    {
        private const string Tag = "RaceStats";

        private sealed class PairFlight
        {
            internal Recording Rec;
            internal double FromUT = double.PositiveInfinity, UntilUT = double.NegativeInfinity;
            internal List<FlightSecond> Seconds;
        }

        private Dictionary<string, List<FlightSpan>> known = new Dictionary<string, List<FlightSpan>>(StringComparer.Ordinal);

        internal int Count => known.Count;

        /// <summary>A small piece of the work a step: null until the last one, which has the meetings.</summary>
        internal IEnumerator<IReadOnlyList<FlightMeeting>> Steps(IReadOnlyList<ShipFacts> ships, IEnumerable<Recording> flights, Func<string, FlightBody?> bodyOf)
        {
            var recordingOf = new Dictionary<string, Recording>(StringComparer.Ordinal);
            foreach (Recording rec in flights)
                recordingOf[rec.RecordingId] = rec;
            IEnumerator<List<FlightPairWindow>> finding = FlightPairs.Steps(ships);
            while (finding.MoveNext() && finding.Current == null)
                yield return null;
            List<FlightPairWindow> windows = finding.Current;
            var needed = new Dictionary<string, PairFlight>(StringComparer.Ordinal);
            var kept = new Dictionary<string, List<FlightSpan>>(StringComparer.Ordinal);
            var left = new Dictionary<string, List<FlightPairWindow>>(StringComparer.Ordinal);
            foreach (FlightPairWindow window in windows)
            {
                string key = KeyOf(window, recordingOf);
                List<FlightSpan> met;
                if (key == null)
                    continue;
                if (known.TryGetValue(key, out met))
                {
                    kept[key] = met;
                    continue;
                }
                List<FlightPairWindow> ofPair;
                if (!left.TryGetValue(key, out ofPair))
                    left[key] = ofPair = new List<FlightPairWindow>();
                ofPair.Add(window);
                Need(needed, recordingOf[window.Flight.Facts.RecordingId], window);
                Need(needed, recordingOf[window.Other.Facts.RecordingId], window);
            }
            yield return null;
            foreach (PairFlight flight in needed.Values)
            {
                FlightSecondReader reader = null;
                FlightFactsWalk walk = null;
                do
                {
                    if (!ReadOn(flight, bodyOf, ref walk, ref reader))
                        break;
                    yield return null;
                }
                while (true);
            }
            foreach (KeyValuePair<string, List<FlightPairWindow>> pair in left)
            {
                List<FlightSecond> a = needed[pair.Value[0].Flight.Facts.RecordingId].Seconds, b = needed[pair.Value[0].Other.Facts.RecordingId].Seconds;
                // One that could not be read now is asked again with the next change.
                if (a != null && b != null)
                    kept[pair.Key] = Meet(a, b);
                yield return null;
            }
            known = kept;
            var meetings = new List<FlightMeeting>();
            var told = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlightPairWindow window in windows)
            {
                string key = KeyOf(window, recordingOf);
                List<FlightSpan> met;
                if (key == null || !kept.TryGetValue(key, out met) || !told.Add(key))
                    continue;
                foreach (FlightSpan span in met)
                    meetings.Add(new FlightMeeting { RecordingId = window.Flight.Facts.RecordingId, OtherId = window.Other.Facts.RecordingId, FromUT = span.FromUT, UntilUT = span.UntilUT });
            }
            if (windows.Count > 0)
                ParsekLog.VerboseRateLimited(Tag, "pairs", string.Format(CultureInfo.InvariantCulture, "flights in pairs: near={0} looked={1} read={2} meetings={3}",
                    windows.Count, left.Count, needed.Count, meetings.Count));
            yield return meetings;
        }

        /// <summary>Null for a pair of which a flight is not on disk as it is now.</summary>
        private static string KeyOf(FlightPairWindow window, Dictionary<string, Recording> recordingOf)
        {
            Recording a, b;
            if (!recordingOf.TryGetValue(window.Flight.Facts.RecordingId, out a) || !recordingOf.TryGetValue(window.Other.Facts.RecordingId, out b) || a.FilesDirty || b.FilesDirty)
                return null;
            return a.RecordingId + " " + FlightFactsMemory.KeyOf(a) + "\n" + b.RecordingId + " " + FlightFactsMemory.KeyOf(b);
        }

        private static void Need(Dictionary<string, PairFlight> needed, Recording rec, FlightPairWindow window)
        {
            PairFlight flight;
            if (!needed.TryGetValue(rec.RecordingId, out flight))
                needed[rec.RecordingId] = flight = new PairFlight { Rec = rec };
            flight.FromUT = Math.Min(flight.FromUT, window.FromUT);
            flight.UntilUT = Math.Max(flight.UntilUT, window.UntilUT);
        }

        /// <summary>One step of the reading of a flight; false when it is read, or cannot be.</summary>
        private static bool ReadOn(PairFlight flight, Func<string, FlightBody?> bodyOf, ref FlightFactsWalk walk, ref FlightSecondReader reader)
        {
            try
            {
                if (walk == null)
                {
                    reader = new FlightSecondReader(flight.FromUT, flight.UntilUT);
                    walk = new FlightFactsWalk(new FlightRead { Rec = flight.Rec, Facts = new FlightFacts { RecordingId = flight.Rec.RecordingId }, Craft = new FlightCraft(flight.Rec), BodyOf = bodyOf },
                        new FlightReader[] { reader });
                    return true;
                }
                if (!flight.Rec.FilesDirty && !reader.IsDone && walk.Step(FlightFactsPass.StepSamples))
                    return true;
                flight.Seconds = flight.Rec.FilesDirty ? null : reader.Seconds;
            }
            // A damaged flight met nobody.
            catch (Exception fault)
            {
                ParsekLog.VerboseRateLimited(Tag, "pair " + flight.Rec.RecordingId, "flight not read for its pairs: rec=" + flight.Rec.RecordingId + " fault=" + fault.GetType().Name);
            }
            return false;
        }

        private static List<FlightSpan> Meet(List<FlightSecond> a, List<FlightSecond> b)
        {
            var met = new List<FlightSpan>();
            for (int i = 0, j = 0; i < a.Count && j < b.Count;)
            {
                double ut = a[i].Place.UT;
                if (ut < b[j].Place.UT)
                    i++;
                else if (ut > b[j].Place.UT)
                    j++;
                else
                {
                    if (IsNear(a[i], b[j]))
                        FlightSpans.Extend(met, a[i].World, ut, ut, met.Count == 0 || ut - met[met.Count - 1].UntilUT > 1);
                    i++;
                    j++;
                }
            }
            return met;
        }

        private static bool IsNear(FlightSecond a, FlightSecond b)
        {
            double up = a.Place.Altitude - b.Place.Altitude;
            if (a.World != b.World || Math.Abs(up) > FlightPairs.NearMetres)
                return false;
            double along = FlightPlace.Between(a.Place, b.Place, a.WorldRadius + a.Place.Altitude);
            return along * along + up * up <= FlightPairs.NearMetres * FlightPairs.NearMetres;
        }
    }
}
