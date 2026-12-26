using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// A recorded flight between one planet and one or more of its own moons, read for
    /// <see cref="MoonTurn"/>: which bodies, and when the flight passes from one to the other.
    /// Everything the loop draws counts, the dropped stages too. Pure.
    /// </summary>
    internal struct MoonTrip
    {
        public string PlanetName;
        /// <summary>The moon it visits, the first one of several (<see cref="Moons"/>).</summary>
        public string MoonName;
        /// <summary>Every moon it visits, in the order it comes to them; null for a trip read near one moon.</summary>
        public string[] Moons;
        /// <summary>The bodies among them whose ground the flight touches; null as above.</summary>
        public HashSet<string> Touched;
        /// <summary>Some of the flight is on the body's ground, in its air or low over it: that part
        /// has to stay over the same ground.</summary>
        public bool TouchesPlanet;
        public bool TouchesMoon;
        /// <summary>The recorded instants at which a ship passes between the planet's space and the
        /// moon's, sorted. At each the moon has to be on the turned path.</summary>
        public double[] CrossingUTs;
        /// <summary>The same instants, ship by ship.</summary>
        public Crossing[] ShipCrossings;

        public bool VisitsSeveralMoons => Moons != null && Moons.Length > 1;

        /// <summary>The last of <see cref="CrossingUTs"/>: time may be left out of the flight only
        /// after it, when no turn has to fit the moon any more.</summary>
        public double LastCrossingUT => CrossingUTs[CrossingUTs.Length - 1];

        /// <summary>When the first ship is on its way home, after the last one came to the moon; not a number when
        /// none comes back.</summary>
        public double HomeUT
        {
            get
            {
                double home = double.NaN;
                for (int i = ShipCrossings.Length - 1; i >= 0 && ShipCrossings[i].To == PlanetName; i--)
                    home = ShipCrossings[i].UT;
                return home;
            }
        }

        /// <summary>True for a flight that leaves the moon for its planet, every ship of it, and comes back to the
        /// moon.</summary>
        public bool ComesBackToTheMoon
        {
            get
            {
                string planet = PlanetName;
                int back = Array.FindIndex(ShipCrossings, c => c.To != planet);
                return !VisitsSeveralMoons && back > 0 && Array.FindLastIndex(ShipCrossings, c => c.To == planet) < back;
            }
        }

        /// <summary>The body the flight is at, by its first ship there and its first ship back. Pure.</summary>
        internal string BodyAt(double ut)
        {
            if (!VisitsSeveralMoons && !ComesBackToTheMoon)
                return ut < CrossingUTs[0] ? (ShipCrossings[0].To == MoonName ? PlanetName : MoonName) : ut >= HomeUT ? PlanetName : MoonName;
            string at = ShipCrossings[0].To == PlanetName ? MoonName : PlanetName;
            for (int i = 0; i < ShipCrossings.Length && ShipCrossings[i].UT <= ut; i++)
                at = ShipCrossings[i].To;
            return at;
        }

        /// <summary>A ship passes the edge of the moon's space.</summary>
        internal struct Crossing
        {
            public uint Ship;
            public double UT;
            /// <summary>The body it comes from; null when the recording does not say.</summary>
            public string From;
            /// <summary>The body whose space it comes into.</summary>
            public string To;

            /// <summary>The moon whose edge it is; null for a ship first seen at the planet, whose moon only a
            /// flight to one moon tells.</summary>
            public string MoonOf(string planet) => string.Equals(To, planet, StringComparison.Ordinal) ? From : To;
        }

        /// <summary>A recording the flight draws, and the part of it that is drawn.</summary>
        internal struct Piece
        {
            public Recording Recording;
            public double FromUT;
            public double ToUT;
            /// <summary>The conics drawn over its unrecorded holes; null for none.</summary>
            public List<OrbitSegment> Bridges;
        }

        // A stretch of one ship round one body.
        private struct Stretch
        {
            public uint Ship;
            public string Body;
            public double StartUT;
            public double EndUT;
        }

        // Two stretches this close follow on from each other (one frame at the highest warp a
        // recording crosses a body's edge at leaves less).
        private const double JoinSeconds = 1.0;

        /// <summary>
        /// Reads the flight the loop draws as <paramref name="pieces"/>, which has to stay over the ground of
        /// <paramref name="touched"/>. False with <paramref name="reason"/> when it is not one between a planet
        /// and its moons.
        /// </summary>
        internal static bool TryRead(
            IReadOnlyList<Piece> pieces, HashSet<string> touched, IBodyInfo bodyInfo,
            out MoonTrip trip, out string reason)
        {
            trip = default;
            var stretches = new List<Stretch>();
            var crossings = new List<Crossing>();
            bool coasts = false;
            for (int i = 0; i < pieces.Count; i++)
            {
                AddStretches(pieces[i].Recording, pieces[i].FromUT, pieces[i].ToUT, stretches, crossings);
                coasts |= pieces[i].Recording?.OrbitSegments?.Count > 0;
            }

            var bodies = new HashSet<string>(touched, StringComparer.Ordinal);
            for (int i = 0; i < stretches.Count; i++)
                bodies.Add(stretches[i].Body);
            if (bodies.Count < 2)
            {
                reason = "the flight stays at one body";
                return false;
            }
            AddCrossingsBetweenRecordings(stretches, crossings);
            if (crossings.Count == 0)
            {
                reason = "the flight never passes from one body to the other";
                return false;
            }
            // Loose points do not say when it changed bodies.
            if (!coasts)
            {
                reason = "the recording holds no coast";
                return false;
            }
            string planet = PlanetOf(bodies, bodyInfo);
            if (planet == null)
            {
                reason = "the flight is not between a planet and its own moons";
                return false;
            }
            crossings.Sort((a, b) => a.UT.CompareTo(b.UT));
            var moons = new List<string>();
            foreach (Crossing crossing in crossings)
            {
                string moon = crossing.MoonOf(planet);
                if (moon == null && bodies.Count > 2)
                {
                    reason = "a ship comes from nobody knows which moon";
                    return false;
                }
                if (moon != null && crossing.From != null && !string.Equals(crossing.From, planet, StringComparison.Ordinal)
                    && !string.Equals(crossing.To, planet, StringComparison.Ordinal))
                {
                    reason = "the recording jumps from one moon to another";
                    return false;
                }
                if (moon != null && !moons.Contains(moon))
                    moons.Add(moon);
            }
            foreach (string body in bodies)
                if (bodies.Count == 2 && moons.Count == 0 && !string.Equals(body, planet, StringComparison.Ordinal))
                    moons.Add(body);
            if (moons.Count != bodies.Count - 1)
            {
                reason = "the flight reaches a moon that nobody is seen to fly to";
                return false;
            }
            trip.PlanetName = planet;
            trip.Moons = moons.ToArray();
            trip.MoonName = trip.Moons[0];
            trip.Touched = touched;
            trip.TouchesPlanet = touched.Contains(trip.PlanetName);
            trip.TouchesMoon = touched.Contains(trip.MoonName);
            trip.ShipCrossings = crossings.ToArray();
            trip.CrossingUTs = Distinct(crossings);
            reason = null;
            return true;
        }

        /// <summary>
        /// The part of a longer flight that <paramref name="pieces"/> draw near <paramref name="planet"/> up to
        /// <paramref name="untilUT"/>, read as a trip to or from <paramref name="moon"/> of it: when each ship
        /// passes between the two. A ship at <paramref name="moonOfTheMoon"/>, which goes round that moon, is at the
        /// moon. Nothing else of the answer is set but the names, and no crossing when no ship does. Pure.
        /// </summary>
        internal static MoonTrip ReadNear(
            IReadOnlyList<Piece> pieces, string planet, string moon, double untilUT = double.PositiveInfinity,
            string moonOfTheMoon = null)
        {
            var stretches = new List<Stretch>();
            var crossings = new List<Crossing>();
            foreach (Piece piece in pieces)
                AddStretches(piece.Recording, piece.FromUT, Math.Min(piece.ToUT, untilUT), stretches, crossings, body =>
                    string.Equals(body, planet, StringComparison.Ordinal) || string.Equals(body, moon, StringComparison.Ordinal) ? body
                    : moonOfTheMoon != null && string.Equals(body, moonOfTheMoon, StringComparison.Ordinal) ? moon : null);
            AddCrossingsBetweenRecordings(stretches, crossings);
            crossings.Sort((a, b) => a.UT.CompareTo(b.UT));
            return new MoonTrip
            {
                PlanetName = planet, MoonName = moon, ShipCrossings = crossings.ToArray(), CrossingUTs = Distinct(crossings),
            };
        }

        // The body all the others go round; null when there is none.
        private static string PlanetOf(HashSet<string> bodies, IBodyInfo bodyInfo)
        {
            foreach (string planet in bodies)
            {
                bool all = true;
                foreach (string moon in bodies)
                    all &= ReferenceEquals(moon, planet) || IsParent(planet, moon, bodyInfo);
                if (all)
                    return planet;
            }
            return null;
        }

        private static bool IsParent(string planet, string moon, IBodyInfo bodyInfo)
            => string.Equals(bodyInfo.ReferenceBodyName(moon), planet, StringComparison.Ordinal);

        // The recording's stretches, in order; a change of body inside it is a crossing.
        private static void AddStretches(
            Recording rec, double fromUT, double toUT, List<Stretch> into, List<Crossing> crossings,
            Func<string, string> placeOf = null)
        {
            if (rec == null)
                return;
            var own = new List<Stretch>();
            for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
                Add(own, rec.OrbitSegments[i].bodyName, rec.OrbitSegments[i].startUT, rec.OrbitSegments[i].endUT, fromUT, toUT);
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                TrackSection section = rec.TrackSections[i];
                AddPoints(own, section.frames, fromUT, toUT);
                AddPoints(own, section.bodyFixedFrames, fromUT, toUT);
                for (int c = 0; section.checkpoints != null && c < section.checkpoints.Count; c++)
                    Add(own, section.checkpoints[c].bodyName, section.checkpoints[c].startUT, section.checkpoints[c].endUT, fromUT, toUT);
            }
            if (rec.TrackSections == null || rec.TrackSections.Count == 0)
                for (int i = 0; rec.Points != null && i < rec.Points.Count; i++)
                    Add(own, rec.Points[i].bodyName, rec.Points[i].ut, rec.Points[i].ut, fromUT, toUT);
            if (placeOf != null)
            {
                own = own.ConvertAll(s => new Stretch { Ship = s.Ship, Body = placeOf(s.Body), StartUT = s.StartUT, EndUT = s.EndUT });
                own.RemoveAll(s => s.Body == null);
            }
            own.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            int first = into.Count;
            for (int i = 0; i < own.Count; i++)
            {
                Stretch next = own[i];
                next.Ship = rec.VesselPersistentId;
                int last = into.Count - 1;
                if (last >= first && string.Equals(into[last].Body, next.Body, StringComparison.Ordinal))
                {
                    Stretch joined = into[last];
                    joined.EndUT = Math.Max(joined.EndUT, next.EndUT);
                    into[last] = joined;
                    continue;
                }
                if (last >= first)
                    crossings.Add(new Crossing { Ship = next.Ship, UT = next.StartUT, From = into[last].Body, To = next.Body });
                into.Add(next);
            }
        }

        // A section stays at one body: its ends say which and from when to when.
        private static void AddPoints(List<Stretch> into, List<TrajectoryPoint> points, double fromUT, double toUT)
        {
            if (points == null || points.Count == 0)
                return;
            TrajectoryPoint first = points[0], last = points[points.Count - 1];
            if (string.Equals(first.bodyName, last.bodyName, StringComparison.Ordinal))
            {
                Add(into, first.bodyName, first.ut, last.ut, fromUT, toUT);
                return;
            }
            Add(into, first.bodyName, first.ut, first.ut, fromUT, toUT);
            Add(into, last.bodyName, last.ut, last.ut, fromUT, toUT);
        }

        private static void Add(List<Stretch> into, string body, double startUT, double endUT, double fromUT, double toUT)
        {
            double start = Math.Max(startUT, fromUT), end = Math.Min(endUT, toUT);
            if (!string.IsNullOrEmpty(body) && start <= end)
                into.Add(new Stretch { Body = body, StartUT = start, EndUT = end });
        }

        // A recording can also begin on the far side: a flight is cut in pieces where it changes
        // bodies. Its first stretch is a crossing when its ship was at the other body before, and,
        // for a ship new to the flight, unless some other ship was there for it to part from.
        private static void AddCrossingsBetweenRecordings(List<Stretch> stretches, List<Crossing> crossings)
        {
            double firstUT = double.PositiveInfinity;
            for (int i = 0; i < stretches.Count; i++)
                firstUT = Math.Min(firstUT, stretches[i].StartUT);
            for (int i = 0; i < stretches.Count; i++)
            {
                Stretch at = stretches[i];
                if (at.StartUT <= firstUT + JoinSeconds)
                    continue;
                int before = -1;
                bool joins = false;
                for (int j = 0; j < stretches.Count; j++)
                {
                    Stretch other = stretches[j];
                    if (j == i || !(other.StartUT < at.StartUT))
                        continue;
                    if (other.Ship == at.Ship && (before < 0 || other.StartUT > stretches[before].StartUT))
                        before = j;
                    joins |= other.EndUT >= at.StartUT - JoinSeconds
                        && string.Equals(other.Body, at.Body, StringComparison.Ordinal);
                }
                if (before >= 0
                    ? !string.Equals(stretches[before].Body, at.Body, StringComparison.Ordinal)
                    : !joins)
                    crossings.Add(new Crossing
                    {
                        Ship = at.Ship, UT = at.StartUT, From = before >= 0 ? stretches[before].Body : null, To = at.Body,
                    });
            }
        }

        private static double[] Distinct(List<Crossing> sorted)
        {
            var distinct = new List<double>();
            for (int i = 0; i < sorted.Count; i++)
                if (distinct.Count == 0 || sorted[i].UT - distinct[distinct.Count - 1] > JoinSeconds)
                    distinct.Add(sorted[i].UT);
            return distinct.ToArray();
        }
    }
}
