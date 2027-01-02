using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// Every coast between a planet and its moons that a flight's ships are aimed on again
    /// (<see cref="MoonBend"/>): read from the recorded orbits, each with its burn at the place on the way
    /// where it costs least over one lap of the moon. On the way from one moon to another both ends may be
    /// aimed, with the recorded path between the two burns. Pure.
    /// </summary>
    internal sealed partial class MoonBends
    {
        /// <summary>What a burn on the way may cost: the change of plane at its worst, one and a half times
        /// the sideways speed of the moon's own tilt (owner ruling 2026-12-23: 41 m/s for Minmus, 130 Pol,
        /// 160 Gilly, 560 Bop), beside what aiming a path may cost anywhere (<see cref="SpeedLimits.Aiming"/>).</summary>
        internal const double TiltShare = 1.5;

        // Recorded samples may fill this much of the way between the orbits on the two sides of the edge.
        private const double MaxEdgeGapSeconds = 600.0;
        // The two recorded orbits have to meet at the edge, to this share of the moon's reach.
        private const double MaxEdgeMismatch = 0.05;
        // Ships closer than this parted or met there.
        private const double TogetherMeters = 50000.0;
        private const double SameInstantSeconds = 1.0;
        private const double ShortestCoastSeconds = 60.0;
        private const int JointsPerOrbit = 12;
        // A burn this soon after the moon's edge, as a share of the way home, is flown with the moon.
        private const double SoonShareOfTheWay = 0.1;
        // One that comes sooner than this is kept as recorded: the coast before it is too short to be aimed on most days. Past it that
        // coast is aimed as often as the one after the burn, and has its first launch sooner.
        private const double KeptShareOfTheWay = 0.075;
        // And where the ship then has this much of the way home to itself: in less there is no aim that it can pay for.
        private const double AimedShareOfTheWay = 0.08;
        // A later place is taken only when its burn is this much cheaper. To a moon that is not tilted every place costs next to
        // nothing, and the last digits, which differ from one build to the next, would pick one.
        private const double CheaperMetersPerSecond = 0.1;
        /// <summary>The most a coast is flown longer or shorter, as a share of it (<see cref="MoonWay.MaxStretch"/>).</summary>
        internal const double MaxStretch = 0.05;
        private const int LapSamples = 24;
        private const int HoldTries = 60;

        /// <summary>What a flight's way out and its way home may do besides being aimed, and may not.</summary>
        internal struct Ways
        {
            /// <summary>The path on the planet's side of the coast does not turn with the moon: the ships leave it, or
            /// come back to it, at one recorded instant, and at an angle.</summary>
            public bool OutTurnsAlone, HomeTurnsAlone;
            /// <summary>For a way home whose end is turned with the moon too (<see cref="MoonTurn.HomeStation"/>): how that end
            /// is turned besides, into the station's orbit, so long after the recorded flight. Null for every other one.</summary>
            internal Func<double, TrajectoryMath.AxisTurn?> HomeTilt;
            /// <summary>The coast may take longer or shorter than recorded.</summary>
            public bool OutStretches, HomeStretches;
            /// <summary>The flight's part at the moon does not turn with the path.</summary>
            public bool MoonPartStays;
            /// <summary>The flight leaves the moon for its planet and comes back: its way home is flown first.</summary>
            public bool ComesBack;
            /// <summary>The flight's part at the moon turns with the moon's ground there: before its way home, and
            /// after its way out.</summary>
            public bool HomeFromGround, OutToGround;
            /// <summary>The flight goes on from the end of what is read, so a coast that ends there has to end where it was
            /// recorded.</summary>
            public bool GoesOn;
            /// <summary>The moon the flight ends at, where the coast to it is its way home (<see cref="MoonTour.EndsAt"/>);
            /// null for every other flight.</summary>
            public string EndsAt;
            /// <summary>A big burn soon after the moon's edge stays, and the coast after it is aimed
            /// (<see cref="MoonBend.Burn"/>).</summary>
            public bool KeepsEarlyBurn;
            /// <summary>A ship that is let go on a coast that is aimed goes along on it (<see cref="Rider"/>), instead of holding
            /// the other one to its recorded path until they part.</summary>
            public bool TakesRiders;
            /// <summary>The planet, whose turn says where the samples of such a ship are; set with <see cref="TakesRiders"/>.</summary>
            public TrajectoryMath.BoundaryFrame.BodyRotation Planet;
            /// <summary>Such a ship may burn, come down or leave later on, once both are back on their recorded paths: the other
            /// one's new coast ends before that.</summary>
            public bool RidersComeDown;
            /// <summary>The ship of a recording that is not among those read, by its id; null when all of them are.</summary>
            public Func<string, uint> ShipOf;
            /// <summary><see cref="MoonBend.GroundRadius"/>, null when it is not known.</summary>
            public double? GroundRadius;
        }

        // The path on the planet's side of such a coast may be turned this much more or less (degrees), when the
        // place of its burn is picked.
        private static readonly double[] SideTurns = { 0.0, 3.0, -3.0, 6.0, -6.0 };

        /// <summary>Where the moon is when a ship passes its edge, and how far the path is turned then.</summary>
        internal delegate void PlaceOnLap(
            double crossingUT, double shareOfLap, out Vector3d position, out Vector3d velocity, out double turnRadians);

        /// <summary>One moon the ships fly to.</summary>
        internal struct Target
        {
            public string Name;
            /// <summary>It stands on the turned path at every launch: its ships fly the path as it is.</summary>
            public bool OnPath;
            public double GravParameter;
            public double ReachMeters;
            public MoonBend.Limits Limit;
            public PlaceOnLap Place;
            /// <summary>The flight's part there keeps its direction while the path turns.</summary>
            public bool PartStays;
            /// <summary>How that part is turned besides, so long after the recorded flight on a path turned so far
            /// (radians); null when it is not.</summary>
            public Func<double, double, TrajectoryMath.AxisTurn?> Tilt;
            public double LapSeconds;
        }

        private struct ShipOrbit
        {
            public OrbitSegment Segment;
            public TwoBodyOrbit Orbit;
            public bool AtPlanet;
        }

        public IReadOnlyList<MoonBend> All => bends;
        internal int IndexOf(MoonBend bend) => bends.IndexOf(bend);
        /// <summary>What a launch may cost; of a flight to several moons each coast has its own
        /// (<see cref="MoonBend.Limit"/>).</summary>
        public MoonBend.Limits Limit { get; private set; }

        private readonly List<MoonBend> bends = new List<MoonBend>();
        private readonly Dictionary<string, Drawn> drawnBy = new Dictionary<string, Drawn>(StringComparer.Ordinal);

        private MoonBends() { }

        /// <summary>The aimed coasts a recording draws a part of, by their place in <see cref="All"/>, and the
        /// time it draws.</summary>
        internal sealed class Drawn
        {
            public readonly List<int> Bends = new List<int>();
            public double StartUT;
            public double EndUT;
            public List<OrbitSegment> Bridges;
            /// <summary>Set for a ship let go on another one's coast that is aimed again.</summary>
            public Rider Rider;
        }

        internal bool TryGetBendsOf(string recordingId, out Drawn drawn) => drawnBy.TryGetValue(recordingId, out drawn);

        /// <summary>When the last ship is on the recorded path again: time may be left out of the flight only
        /// after it.</summary>
        internal double LastEndUT
        {
            get
            {
                double last = double.NegativeInfinity;
                for (int i = 0; i < bends.Count; i++)
                    last = Math.Max(last, bends[i].EndUT);
                return last;
            }
        }

        /// <summary>The most a burn on the way to a moon tilted by <paramref name="inclinationDegrees"/>
        /// and moving at <paramref name="moonSpeed"/> may cost (m/s). Pure.</summary>
        internal static double BurnLimitFor(double inclinationDegrees, double moonSpeed, in SpeedLimits limits)
            => TiltShare * Math.Abs(Math.Sin(inclinationDegrees * Math.PI / 180.0)) * moonSpeed + limits.Aiming;

        /// <summary>
        /// Reads the aimed coasts of <paramref name="trip"/>, one for every ship at every crossing. Null with
        /// <paramref name="reason"/> when one of them cannot be aimed. <paramref name="clearRadius"/> is
        /// <see cref="MoonBend.ClearRadius"/>.
        /// </summary>
        internal static MoonBends TryRead(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, double planetGravParameter,
            Func<string, double> gravParameterOf, double moonReachMeters, MoonBend.Limits limit, PlaceOnLap place,
            out string reason, double clearRadius = double.PositiveInfinity, Ways ways = default,
            Func<double, double, TrajectoryMath.AxisTurn?> tilt = null, double lapSeconds = double.NaN)
        {
            return TryRead(trip, pieces, planetGravParameter, new[]
            {
                new Target
                {
                    Name = trip.MoonName, GravParameter = gravParameterOf(trip.MoonName), ReachMeters = moonReachMeters,
                    Limit = limit, Place = place, PartStays = ways.MoonPartStays, Tilt = tilt, LapSeconds = lapSeconds,
                },
            }, out reason, clearRadius, ways);
        }

        /// <summary>The same for a flight to several moons, <paramref name="targets"/> being all of them. Null
        /// with <paramref name="reason"/> too when there is nothing to aim.</summary>
        internal static MoonBends TryRead(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, double planetGravParameter,
            IReadOnlyList<Target> targets, out string reason, double clearRadius = double.PositiveInfinity, Ways ways = default)
        {
            reason = null;
            bool known = trip.ShipCrossings != null && trip.ShipCrossings.Length > 0 && pieces != null
                && planetGravParameter > 0.0 && targets.Count > 0;
            for (int i = 0; known && i < targets.Count; i++)
                known = targets[i].ReachMeters > 0.0;
            if (!known)
            {
                reason = "the flight's way to the moon is not known";
                return null;
            }
            Dictionary<uint, List<ShipOrbit>> orbits = ReadOrbits(
                trip, pieces, planetGravParameter, targets, out Dictionary<uint, List<KeyValuePair<double, double>>> flown,
                out List<KeyValuePair<uint, TrackSection>> beside);

            var result = new MoonBends { Limit = targets[0].Limit };
            Dictionary<uint, Rider> letGo = ways.TakesRiders ? FindRiders(trip, pieces, orbits, flown, ways) : null;
            // One that is let go is aimed after the ship it begins on.
            var crossings = new List<MoonTrip.Crossing>(trip.ShipCrossings);
            if (letGo != null)
                crossings = crossings.FindAll(c => !letGo.ContainsKey(c.Ship)).Concat(crossings.FindAll(c => letGo.ContainsKey(c.Ship)))
                    .ToList();
            foreach (MoonTrip.Crossing crossing in crossings)
            {
                if (!TryFindTarget(targets, crossing.MoonOf(trip.PlanetName) ?? trip.MoonName, out Target moon)
                    || moon.OnPath
                    || result.bends.Exists(b => b.Ship == crossing.Ship
                        && Math.Abs(b.CrossingUT - crossing.UT) <= SameInstantSeconds))
                    continue;
                MoonBend bend = null;
                if (!orbits.TryGetValue(crossing.Ship, out List<ShipOrbit> ship)
                    || !TryFindEdge(ship, crossing.UT, out int atPlanet, out int atMoon))
                    reason = "a ship passes the moon's edge without a recorded orbit";
                else if (atMoon < 0 && BurnsBetween(pieces, crossing.Ship, crossing.UT, ship[atPlanet].Segment))
                    reason = "a ship burns on its way through the moon's edge";
                else if (RidesTo(letGo, crossing, result.bends, out Rider rider))
                    bend = ToTheEdgeWith(rider, crossing, moon, ship, atPlanet, atMoon, planetGravParameter, out reason);
                else
                    bend = Aimed(crossing, Sooner(HalfWay(trip, crossing, targets),
                            ways.RidersComeDown ? BackForItsRiders(letGo, crossing, trip.PlanetName) : double.NaN), moon, ship, atPlanet, atMoon, pieces, orbits,
                        WithoutRiders(flown, letGo, crossing.Ship), beside, result.bends, planetGravParameter, clearRadius, double.NaN, ways, out reason);
                if (bend == null)
                    return null;
                result.bends.Add(bend);
            }
            if (result.bends.Count == 0)
            {
                reason = "no ship passes the moon's edge";
                return null;
            }
            result.NameLegs(ways.ComesBack);
            foreach (MoonBend b in result.bends)
                if (ways.EndsAt != null)
                    b.Leg = b.Moon == ways.EndsAt ? MoonLeg.Home : MoonLeg.Between;
            foreach (MoonBend b in result.bends)
                b.EndsWithGround = b.Leg == MoonLeg.Home ? ways.HomeFromGround : b.Leg == MoonLeg.Out && ways.OutToGround;
            for (int i = 0; i < result.bends.Count; i++)
            {
                MoonBend bend = result.bends[i];
                if (!(bend.Leg == MoonLeg.Out ? ways.OutTurnsAlone : bend.Leg == MoonLeg.Home && ways.HomeTurnsAlone))
                    continue;
                // The whole flight turns another way from one instant on: that of the ship nearest the moon.
                double atUT = result.JointUTOf(bend.Leg);
                List<ShipOrbit> ship = orbits[bend.Ship];
                TryFindEdge(ship, bend.CrossingUT, out int atPlanet, out int atMoon);
                TryFindTarget(targets, bend.Moon, out Target moon);
                MoonBend again = bend.JointUT == atUT ? bend : Aimed(
                    new MoonTrip.Crossing { Ship = bend.Ship, UT = bend.CrossingUT }, double.NaN, moon, ship, atPlanet, atMoon, pieces, orbits, flown,
                    beside, new List<MoonBend>(), planetGravParameter, clearRadius, atUT, ways, out reason);
                if (again == null)
                    return null;
                again.Leg = bend.Leg;
                again.EndsWithGround = bend.EndsWithGround;
                result.bends[i] = again;
            }
            if ((ways.OutStretches && !result.TryFindHold(MoonLeg.Out, pieces, trip.PlanetName))
                || (ways.HomeStretches && !result.TryFindHold(MoonLeg.Home, pieces, trip.PlanetName)))
            {
                reason = "a ship is on no recorded orbit on its way between the planet and the moon";
                return null;
            }
            if (letGo != null && !result.TryAddRiders(letGo, orbits, flown, beside, planetGravParameter, ways.GroundRadius, out reason))
                return null;
            for (int i = 0; i < pieces.Count; i++)
                if (!result.TryAddDrawn(pieces[i]))
                {
                    reason = "a ship flies beside another one on the way to the moon";
                    return null;
                }
            return result;
        }

        /// <summary>Whether the ships that burn for home soon after they left <paramref name="moon"/>, dearer than its limit, keep that
        /// burn and are aimed after it (<see cref="MoonBend.Burn"/>), null without such a burn. They do where the coast before it is
        /// too short to be aimed (<see cref="KeptShareOfTheWay"/>) and the one after it is not (<see cref="AimedShareOfTheWay"/>): a ship
        /// that parts from another one has to be back on its recorded path by then. Says the same wherever the stations are. Pure.</summary>
        internal static bool? KeepsAnEarlyBurn(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, double planetGravParameter, in Target moon)
        {
            bool? keeps = null;
            if (trip.ShipCrossings == null || pieces == null)
                return keeps;
            Dictionary<uint, List<ShipOrbit>> orbits = ReadOrbits(
                trip, pieces, planetGravParameter, new[] { moon }, out Dictionary<uint, List<KeyValuePair<double, double>>> flown,
                out List<KeyValuePair<uint, TrackSection>> beside);
            foreach (MoonTrip.Crossing crossing in trip.ShipCrossings)
            {
                if (!orbits.TryGetValue(crossing.Ship, out List<ShipOrbit> ship) || !TryFindEdge(ship, crossing.UT, out int atPlanet, out _)
                    || !(ship[atPlanet].Segment.endUT > crossing.UT + SameInstantSeconds))
                    continue;
                MoonBend.EarlyBurn burn = BurnSoonAfterTheEdge(ship, atPlanet, crossing.UT, moon.Limit.BurnMetersPerSecond, out _, out double homeUT);
                if (burn == null)
                    continue;
                double way = homeUT - crossing.UT;
                double untilUT = Math.Min(homeUT, NearestOnTheRecordedPath(crossing, double.NaN, ship, false, orbits, flown, beside, new MoonBend[0]));
                keeps = keeps != false && burn.UT - crossing.UT < KeptShareOfTheWay * way && untilUT - burn.UT >= AimedShareOfTheWay * way;
            }
            return keeps;
        }

        /// <summary>Whether the coasts of both keep the same burn, each ship at each crossing (<see cref="MoonBend.Burn"/>): aimed
        /// from another place a coast is another path. Pure.</summary>
        internal static bool KeepTheSameBurns(MoonBends a, MoonBends b)
        {
            foreach (MoonBend x in a.bends)
                foreach (MoonBend y in b.bends)
                    if (x.Ship == y.Ship && Math.Abs(x.CrossingUT - y.CrossingUT) <= SameInstantSeconds
                        && !(Math.Abs(x.AimedFromUT - y.AimedFromUT) <= SameInstantSeconds))
                        return false;
            return true;
        }

        // The orbits of every ship in order, when each was flown, and what was recorded against another ship.
        private static Dictionary<uint, List<ShipOrbit>> ReadOrbits(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, double planetGravParameter, IReadOnlyList<Target> targets,
            out Dictionary<uint, List<KeyValuePair<double, double>>> flown, out List<KeyValuePair<uint, TrackSection>> beside)
        {
            var orbits = new Dictionary<uint, List<ShipOrbit>>();
            flown = new Dictionary<uint, List<KeyValuePair<double, double>>>();
            beside = new List<KeyValuePair<uint, TrackSection>>();
            for (int i = 0; i < pieces.Count; i++)
                Collect(pieces[i], trip.PlanetName, planetGravParameter, targets, orbits, flown, beside);
            foreach (List<ShipOrbit> list in orbits.Values)
                // The one that ends last comes last of two that start together: a stretch may be stored twice, once cut short.
                list.Sort((a, b) => a.Segment.startUT != b.Segment.startUT
                    ? a.Segment.startUT.CompareTo(b.Segment.startUT) : a.Segment.endUT.CompareTo(b.Segment.endUT));
            return orbits;
        }

        private static double Sooner(double a, double b) => double.IsNaN(a) || b < a ? b : a;

        private static bool TryFindTarget(IReadOnlyList<Target> targets, string moon, out Target target)
        {
            target = default;
            for (int i = 0; i < targets.Count; i++)
                if (string.Equals(targets[i].Name, moon, StringComparison.Ordinal))
                {
                    target = targets[i];
                    return true;
                }
            return false;
        }

        // The way out ends where the first ship comes to the moon and the way home begins where the last one leaves it.
        // Of a flight that comes back to it each is one way.
        private void NameLegs(bool comesBack)
        {
            foreach (MoonBend b in bends)
                b.Leg = comesBack ? b.Arrives ? MoonLeg.Out : MoonLeg.Home : b.Arrives ? bends.Exists(o => !o.Arrives && o.CrossingUT < b.CrossingUT) ? MoonLeg.Between : MoonLeg.Out
                    : bends.Exists(o => o.Arrives && o.CrossingUT > b.CrossingUT) ? MoonLeg.Between : MoonLeg.Home;
        }

        /// <summary>When the ships of <paramref name="leg"/> are on their new coasts, all of them; not a number when
        /// none flies it.</summary>
        internal double JointUTOf(MoonLeg leg)
        {
            double at = double.NaN;
            foreach (MoonBend b in bends)
                if (b.Leg == leg && !(leg == MoonLeg.Home ? b.JointUT >= at : b.JointUT <= at))
                    at = b.JointUT;
            return at;
        }

        /// <summary>The most the coasts of <paramref name="leg"/> are flown longer or shorter (seconds); 0 where the clock
        /// has no place to change at.</summary>
        internal double MostExtraSeconds(MoonLeg leg)
        {
            double shortest = double.PositiveInfinity;
            foreach (MoonBend b in bends)
                if (b.Leg == leg)
                    shortest = Math.Min(shortest, double.IsNaN(b.HoldUT) ? 0.0 : b.EndUT - b.StartUT);
            return double.IsPositiveInfinity(shortest) ? 0.0 : MaxStretch * shortest;
        }

        // One instant for all ships of the leg at which each stands on a recorded orbit, for the clock to change at:
        // the first a tenth of the way on, clear of the burn and of the edge of the moon's space, else an earlier one. What is
        // flown before a burn that stays takes as long as recorded.
        private bool TryFindHold(MoonLeg leg, IReadOnlyList<MoonTrip.Piece> pieces, string planetName)
        {
            double from = double.NegativeInfinity, to = double.PositiveInfinity;
            var ships = new HashSet<uint>();
            foreach (MoonBend b in bends)
                if (b.Leg == leg)
                {
                    from = Math.Max(from, b.AimedFromUT);
                    to = Math.Min(to, b.EndUT);
                    ships.Add(b.Ship);
                }
            if (ships.Count == 0)
                return true;
            for (int i = 0; i < HoldTries; i++)
            {
                double at = from + SameInstantSeconds + (i + HoldTries / 5) % HoldTries * (0.5 * (to - from) / HoldTries);
                bool all = at < to - ShortestCoastSeconds;
                foreach (uint ship in ships)
                    all &= StandsOnAnOrbit(ship, at, pieces, planetName);
                if (!all)
                    continue;
                foreach (MoonBend b in bends)
                    if (b.Leg == leg)
                        b.HoldUT = at;
                return true;
            }
            return false;
        }

        private static bool StandsOnAnOrbit(uint ship, double ut, IReadOnlyList<MoonTrip.Piece> pieces, string planetName)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                Recording rec = pieces[i].Recording;
                if (rec != null && rec.VesselPersistentId == ship && ut >= Math.Max(rec.StartUT, pieces[i].FromUT)
                    && ut <= Math.Min(rec.EndUT, pieces[i].ToUT)
                    && TrajectoryMath.TryFindFlownOrbitAt(rec.TrackSections, rec.OrbitSegments, ut, out OrbitSegment on, openToo: true) && on.bodyName == planetName)
                    return true;
            }
            return false;
        }

        // False for a recording placed against another ship on a coast that is aimed again.
        private bool TryAddDrawn(in MoonTrip.Piece piece)
        {
            Recording rec = piece.Recording;
            if (rec?.RecordingId == null || drawnBy.ContainsKey(rec.RecordingId))
                return true;
            var drawn = new Drawn { StartUT = rec.StartUT, EndUT = rec.EndUT, Bridges = piece.Bridges };
            for (int b = 0; b < bends.Count; b++)
            {
                if (bends[b].Ship != rec.VesselPersistentId
                    || !(drawn.StartUT < bends[b].EndUT) || !(drawn.EndUT > bends[b].StartUT))
                    continue;
                drawn.Bends.Add(b);
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                    if (rec.TrackSections[i].referenceFrame == ReferenceFrame.Relative
                        && rec.TrackSections[i].startUT < bends[b].EndUT - SameInstantSeconds
                        && rec.TrackSections[i].endUT > bends[b].StartUT + SameInstantSeconds)
                        return false;
            }
            drawn.Rider = riders.Find(r => r.Ship == rec.VesselPersistentId && r.PartsUT < drawn.EndUT && r.FromUT > drawn.StartUT);
            if (drawn.Bends.Count > 0 || drawn.Rider != null)
                drawnBy[rec.RecordingId] = drawn;
            return true;
        }

        private static void Collect(
            in MoonTrip.Piece piece, string planetName, double planetGravParameter, IReadOnlyList<Target> targets,
            Dictionary<uint, List<ShipOrbit>> orbits, Dictionary<uint, List<KeyValuePair<double, double>>> flown,
            List<KeyValuePair<uint, TrackSection>> beside)
        {
            Recording rec = piece.Recording;
            if (rec == null)
                return;
            uint ship = rec.VesselPersistentId;
            if (!flown.TryGetValue(ship, out List<KeyValuePair<double, double>> spans))
                flown[ship] = spans = new List<KeyValuePair<double, double>>();
            spans.Add(new KeyValuePair<double, double>(
                Math.Max(rec.StartUT, piece.FromUT), Math.Min(rec.EndUT, piece.ToUT)));
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                if (rec.TrackSections[i].referenceFrame == ReferenceFrame.Relative)
                    beside.Add(new KeyValuePair<uint, TrackSection>(ship, rec.TrackSections[i]));
            if (!orbits.TryGetValue(ship, out List<ShipOrbit> list))
                orbits[ship] = list = new List<ShipOrbit>();
            for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
            {
                OrbitSegment s = rec.OrbitSegments[i];
                bool atPlanet = string.Equals(s.bodyName, planetName, StringComparison.Ordinal);
                double gravParameter = atPlanet ? planetGravParameter
                    : TryFindTarget(targets, s.bodyName, out Target moon) ? moon.GravParameter : double.NaN;
                s.startUT = Math.Max(s.startUT, piece.FromUT);
                s.endUT = Math.Min(s.endUT, piece.ToUT);
                if (s.endUT > s.startUT && gravParameter > 0.0
                    && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, gravParameter, out TwoBodyOrbit orbit))
                    list.Add(new ShipOrbit { Segment = s, Orbit = orbit, AtPlanet = atPlanet });
            }
        }

        // The orbit round the planet that ends or starts at the crossing, and the one about the moon on its other
        // side: -1 for a ship that was never on rails near the moon.
        private static bool TryFindEdge(List<ShipOrbit> ship, double crossingUT, out int atPlanet, out int atMoon)
        {
            // The orbits are in order: the last one that ends there, and the first one that starts there.
            int ends = ship.FindLastIndex(o => o.Segment.endUT >= crossingUT - MaxEdgeGapSeconds
                && o.Segment.endUT <= crossingUT + SameInstantSeconds);
            int starts = ship.FindIndex(o => o.Segment.startUT <= crossingUT + MaxEdgeGapSeconds
                && o.Segment.startUT >= crossingUT - SameInstantSeconds);
            atPlanet = ends >= 0 && ship[ends].AtPlanet ? ends : starts >= 0 && ship[starts].AtPlanet ? starts : -1;
            atMoon = ends >= 0 && !ship[ends].AtPlanet ? ends : starts >= 0 && !ship[starts].AtPlanet ? starts : -1;
            return atPlanet >= 0;
        }

        // Whether the ship left its orbit by a burn before it was at the edge, or came onto it by one after.
        private static bool BurnsBetween(IReadOnlyList<MoonTrip.Piece> pieces, uint ship, double crossingUT, in OrbitSegment coast)
        {
            double from = Math.Min(crossingUT, coast.endUT) + SameInstantSeconds;
            double to = Math.Max(crossingUT, coast.startUT) - SameInstantSeconds;
            foreach (MoonTrip.Piece piece in pieces)
                if (piece.Recording?.TrackSections != null && piece.Recording.VesselPersistentId == ship
                    && piece.Recording.TrackSections.Exists(s => s.environment == SegmentEnvironment.ExoPropulsive
                        && s.startUT < to && s.endUT > from))
                    return true;
            return false;
        }

        // A coast from one aimed moon to another is shared between its two burns, half each: the first one
        // may not take all of it. The time in the middle; not a number for any other coast.
        private static double HalfWay(in MoonTrip trip, in MoonTrip.Crossing crossing, IReadOnlyList<Target> targets)
        {
            bool arrives = string.Equals(crossing.From, trip.PlanetName, StringComparison.Ordinal);
            string moon = crossing.MoonOf(trip.PlanetName);
            MoonTrip.Crossing other = default;
            foreach (MoonTrip.Crossing c in trip.ShipCrossings)
                if (c.Ship == crossing.Ship && (arrives ? c.UT < crossing.UT : c.UT > crossing.UT)
                    && (other.To == null || (arrives ? c.UT > other.UT : c.UT < other.UT)))
                    other = c;
            return other.To != null && !string.Equals(other.MoonOf(trip.PlanetName), moon, StringComparison.Ordinal)
                && TryFindTarget(targets, other.MoonOf(trip.PlanetName), out Target at) && !at.OnPath
                    ? 0.5 * (crossing.UT + other.UT) : double.NaN;
        }

        private static MoonBend Aimed(
            in MoonTrip.Crossing crossing, double halfWayUT, in Target moon, List<ShipOrbit> ship, int planetSide, int moonSide, IReadOnlyList<MoonTrip.Piece> pieces,
            Dictionary<uint, List<ShipOrbit>> orbits, Dictionary<uint, List<KeyValuePair<double, double>>> flown,
            List<KeyValuePair<uint, TrackSection>> beside, IReadOnlyList<MoonBend> aimed, double gravParameter,
            double clearRadius, double onlyAtUT, Ways ways, out string reason)
        {
            MoonBend.Limits limit = moon.Limit;
            PlaceOnLap place = moon.Place;
            bool arrives = ship[planetSide].Segment.endUT <= crossing.UT + SameInstantSeconds;
            ship[planetSide].Orbit.GetStateAtUT(crossing.UT, out Vector3d position, out Vector3d velocity);
            place(crossing.UT, 0.0, out Vector3d moonPosition, out Vector3d moonVelocity, out _);
            Vector3d edgePosition = position - moonPosition, edgeVelocity = velocity - moonVelocity;
            if (moonSide >= 0)
                ship[moonSide].Orbit.GetStateAtUT(crossing.UT, out edgePosition, out edgeVelocity);
            double mismatch = (position - moonPosition - edgePosition).magnitude;
            if (!(mismatch <= MaxEdgeMismatch * moon.ReachMeters))
            {
                reason = "the recorded orbits do not meet at the moon's edge (" + Text(mismatch) + " m apart)";
                return null;
            }

            double nearest = NearestOnTheRecordedPath(crossing, halfWayUT, ship, arrives, orbits, flown, beside, aimed);
            if (!arrives && double.IsPositiveInfinity(nearest) && double.IsNaN(onlyAtUT) && !ways.HomeTurnsAlone && !ways.HomeStretches && !ways.GoesOn
                && EndsOnTheCoastFrom(crossing, ship, planetSide, pieces, gravParameter, out double endUT))
            {
                ship[planetSide].Orbit.GetStateAtUT(endUT, out Vector3d endPosition, out Vector3d endVelocity);
                reason = null;
                return new MoonBend(crossing.Ship, false, crossing.UT, endUT, gravParameter, endPosition, endVelocity, edgePosition, edgeVelocity)
                    { GroundRadius = ways.GroundRadius ?? double.PositiveInfinity, Moon = moon.Name, Limit = limit, GoesFree = true };
            }
            MoonBend best = null;
            int bestGood = 0;
            double bestBurn = double.PositiveInfinity, dearest = 0.0;
            int nearestOrbit = planetSide;
            MoonBend.EarlyBurn burn = arrives || !ways.KeepsEarlyBurn ? null
                : BurnSoonAfterTheEdge(ship, planetSide, crossing.UT, limit.BurnMetersPerSecond, out nearestOrbit, out _);
            double coastUT = burn?.UT ?? crossing.UT;
            // From the edge outward, as long as the recorded burns between are small ones.
            for (int i = nearestOrbit; i >= 0 && i < ship.Count && ship[i].AtPlanet; i += arrives ? -1 : 1)
            {
                bool asked = false, any = false;
                OrbitSegment s = ship[i].Segment;
                for (int j = 0; j < JointsPerOrbit; j++)
                {
                    double share = j / (double)JointsPerOrbit;
                    if (!double.IsNaN(onlyAtUT))
                    {
                        if (j > 0 || onlyAtUT < s.startUT || onlyAtUT > s.endUT)
                            continue;
                        share = arrives ? (onlyAtUT - s.startUT) / (s.endUT - s.startUT) : (s.endUT - onlyAtUT) / (s.endUT - s.startUT);
                    }
                    double jointUT = !double.IsNaN(onlyAtUT) ? onlyAtUT : arrives
                        ? s.startUT + share * (s.endUT - s.startUT) : s.endUT - share * (s.endUT - s.startUT);
                    if ((arrives ? jointUT < nearest : jointUT > nearest)
                        || Math.Abs(coastUT - jointUT) < ShortestCoastSeconds)
                        continue;
                    asked = true;
                    ship[i].Orbit.GetStateAtUT(jointUT, out Vector3d jointPosition, out Vector3d jointVelocity);
                    var bend = new MoonBend(crossing.Ship, arrives, crossing.UT, jointUT, gravParameter,
                        jointPosition, jointVelocity, edgePosition, edgeVelocity)
                        { ClearRadius = clearRadius, GroundRadius = ways.GroundRadius ?? double.PositiveInfinity, Moon = moon.Name, Limit = limit, Burn = burn };
                    if (!bend.TryAim(0.0, 0.0, moonPosition, moonVelocity, out MoonBend.Aim aim)
                        || !limit.Allow(aim))
                        continue;
                    any = true;
                    int good = 0;
                    double burns = 0.0, most = 0.0;
                    for (int k = 0; k < LapSamples; k++)
                    {
                        place(crossing.UT, k / (double)LapSamples, out Vector3d at, out Vector3d moving, out double turn);
                        double side = (arrives ? ways.OutTurnsAlone : ways.HomeTurnsAlone && ways.HomeTilt == null)
                            ? SideTurns[k % SideTurns.Length] * Math.PI / 180.0 : 0.0;
                        if (!bend.TryAim(turn, moon.PartStays ? 0.0 : turn, at, moving, out aim,
                                new MoonLaunch.Way(0.0, side), moon.Tilt?.Invoke(k * moon.LapSeconds / LapSamples, turn),
                                arrives ? null : ways.HomeTilt?.Invoke(k * moon.LapSeconds / LapSamples)) || !limit.Allow(aim))
                            continue;
                        good++;
                        burns += aim.BurnMetersPerSecond;
                        most = Math.Max(most, aim.BurnMetersPerSecond);
                    }
                    if (good == 0 || good < bestGood || (good == bestGood && !(burns / good < bestBurn - CheaperMetersPerSecond)))
                        continue;
                    best = bend;
                    bestGood = good;
                    bestBurn = burns / good;
                    dearest = most;
                }
                // Close to the edge every burn is too dear, so the end of the cheap places is looked for only past the first.
                if (asked && !any && best != null)
                    break;
            }
            reason = best != null ? null
                : "the coast to the moon cannot be aimed for " + Text(limit.BurnMetersPerSecond) + " m/s or less";
            if (best != null)
                best.DearestBurn = dearest;
            return best;
        }

        // The last burn dearer than `dearMetersPerSecond` that a ship makes soon after it left the moon, with the smaller ones before
        // it; `after` is the orbit it is burned onto, and `homeUT` when that one first comes down to the planet: however long the ship
        // stays there then, its way home is no longer. Null without one.
        private static MoonBend.EarlyBurn BurnSoonAfterTheEdge(
            List<ShipOrbit> ship, int planetSide, double edgeUT, double dearMetersPerSecond, out int after, out double homeUT)
        {
            after = planetSide;
            homeUT = double.NaN;
            int last = planetSide;
            while (last + 1 < ship.Count && ship[last + 1].AtPlanet)
                last++;
            double soonUT = edgeUT + SoonShareOfTheWay * (ship[last].Segment.endUT - edgeUT);
            var uts = new List<double>();
            var burns = new List<Vector3d>();
            for (int k = planetSide + 1; k <= last; k++)
            {
                double at = ship[k].Segment.startUT;
                if (at > soonUT || at - ship[k - 1].Segment.endUT > MaxEdgeGapSeconds)
                    break;
                ship[k - 1].Orbit.GetStateAtUT(at, out _, out Vector3d before);
                ship[k].Orbit.GetStateAtUT(at, out _, out Vector3d then);
                uts.Add(at);
                burns.Add(then - before);
                double downUT = BallisticExtrapolator.TryGetNextPeriapsisUT(ship[k].Orbit, at, ship[last].Segment.endUT, out double periapsisUT) ? periapsisUT : ship[last].Segment.endUT;
                if ((then - before).magnitude > dearMetersPerSecond && at - edgeUT <= SoonShareOfTheWay * (downUT - edgeUT))
                {
                    after = k;
                    homeUT = downUT;
                }
            }
            if (after == planetSide)
                return null;
            int count = after - planetSide;
            return new MoonBend.EarlyBurn(uts.GetRange(0, count), burns.GetRange(0, count));
        }

        // Whether the ship does nothing more than coast after it left the moon, for less than a lap, and is still coasting at the end: laps may be left out, or
        // waited in, only on the recorded path.
        private static bool EndsOnTheCoastFrom(
            in MoonTrip.Crossing crossing, List<ShipOrbit> ship, int planetSide, IReadOnlyList<MoonTrip.Piece> pieces, double gravParameter, out double endUT)
        {
            endUT = double.NegativeInfinity;
            OrbitSegment coast = ship[planetSide].Segment;
            foreach (MoonTrip.Piece piece in pieces)
            {
                if (piece.Recording == null || piece.Recording.VesselPersistentId != crossing.Ship)
                    continue;
                double from = Math.Max(piece.FromUT, crossing.UT + SameInstantSeconds), until = Math.Min(piece.Recording.EndUT, piece.ToUT);
                endUT = Math.Max(endUT, until);
                // Its fall to the ground may be on record as orbits alone, on to where it hits.
                if (until == piece.Recording.EndUT && piece.Recording.TerminalStateValue is TerminalState end
                    && end != TerminalState.Orbiting && end != TerminalState.SubOrbital)
                    return false;
                if (piece.Recording.OrbitSegments != null && piece.Recording.OrbitSegments.Exists(s =>
                        s.startUT < until && s.startUT > from && s.bodyName != coast.bodyName)
                    || piece.Recording.TrackSections != null && piece.Recording.TrackSections.Exists(s =>
                        s.startUT < until && s.endUT > from && s.environment != SegmentEnvironment.ExoBallistic))
                    return false;
            }
            for (int i = planetSide + 1; i < ship.Count; i++)
                if (!ship[i].AtPlanet || !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(coast, ship[i].Segment))
                    return false;
            double lastUT = ship[ship.Count - 1].Segment.endUT;
            return lastUT >= endUT - MaxEdgeGapSeconds && endUT > coast.startUT + ShortestCoastSeconds
                && !(coast.eccentricity < 1.0 && endUT - coast.startUT > 2.0 * Math.PI * Math.Sqrt(Math.Pow(coast.semiMajorAxis, 3.0) / gravParameter));
        }

        // The instant nearest to the moon's edge at which the ship has to be on its recorded path.
        private static double NearestOnTheRecordedPath(
            in MoonTrip.Crossing crossing, double halfWayUT, List<ShipOrbit> ship, bool arrives, Dictionary<uint, List<ShipOrbit>> orbits,
            Dictionary<uint, List<KeyValuePair<double, double>>> flown, List<KeyValuePair<uint, TrackSection>> beside,
            IReadOnlyList<MoonBend> aimed)
        {
            double nearest = !double.IsNaN(halfWayUT) ? halfWayUT : arrives ? double.NegativeInfinity : double.PositiveInfinity;
            foreach (double ut in OtherShipsPartings(crossing.Ship, ship, orbits, flown))
                if (arrives ? ut < crossing.UT : ut > crossing.UT)
                    nearest = arrives ? Math.Max(nearest, ut) : Math.Min(nearest, ut);
            // Between two visits to the moon the ship is on the recorded path at least once.
            foreach (MoonBend b in aimed)
                if (b.Ship == crossing.Ship && b.Arrives != arrives && (arrives ? b.EndUT < crossing.UT : b.StartUT > crossing.UT))
                    nearest = arrives ? Math.Max(nearest, b.EndUT) : Math.Min(nearest, b.StartUT);
            // Recorded against a ship beside it: that part is flown as recorded.
            foreach (KeyValuePair<uint, TrackSection> s in beside)
                if (s.Key == crossing.Ship && (arrives ? s.Value.startUT < crossing.UT : s.Value.endUT > crossing.UT))
                    nearest = arrives ? Math.Max(nearest, s.Value.endUT) : Math.Min(nearest, s.Value.startUT);
            return nearest;
        }

        // When another ship of the flight starts or ends beside this one: their paths part or meet there, so
        // this one's must still, or again, be the recorded one.
        private static IEnumerable<double> OtherShipsPartings(
            uint ship, List<ShipOrbit> own, Dictionary<uint, List<ShipOrbit>> orbits,
            Dictionary<uint, List<KeyValuePair<double, double>>> flown)
        {
            foreach (KeyValuePair<uint, List<KeyValuePair<double, double>>> other in flown)
            {
                if (other.Key == ship)
                    continue;
                List<KeyValuePair<double, double>> spans = other.Value;
                spans.Sort((a, b) => a.Key.CompareTo(b.Key));
                double start = spans[0].Key, end = spans[0].Value;
                for (int i = 1; i <= spans.Count; i++)
                {
                    if (i < spans.Count && spans[i].Key <= end + SameInstantSeconds)
                    {
                        end = Math.Max(end, spans[i].Value);
                        continue;
                    }
                    if (IsBeside(own, orbits[other.Key], start))
                        yield return start;
                    if (IsBeside(own, orbits[other.Key], end))
                        yield return end;
                    if (i < spans.Count)
                    {
                        start = spans[i].Key;
                        end = spans[i].Value;
                    }
                }
            }
        }

        // Without a recorded orbit of both near that instant they count as beside each other.
        private static bool IsBeside(List<ShipOrbit> own, List<ShipOrbit> other, double ut)
            => !TryPosition(own, ut, out Vector3d a, out string aAt) || !TryPosition(other, ut, out Vector3d b, out string bAt)
                || (string.Equals(aAt, bAt, StringComparison.Ordinal) && (a - b).magnitude <= TogetherMeters);

        private static bool TryPosition(List<ShipOrbit> ship, double ut, out Vector3d position, out string body)
        {
            for (int i = 0; i < ship.Count; i++)
            {
                if (ut < ship[i].Segment.startUT - ShortestCoastSeconds || ut > ship[i].Segment.endUT + ShortestCoastSeconds)
                    continue;
                ship[i].Orbit.GetStateAtUT(ut, out position, out _);
                body = ship[i].Segment.bodyName;
                return true;
            }
            position = Vector3d.zero;
            body = null;
            return false;
        }

        private static string Text(double v) => v.ToString("F0", CultureInfo.InvariantCulture);

        public override string ToString()
        {
            var parts = new string[bends.Count];
            for (int i = 0; i < parts.Length; i++)
                parts[i] = (bends.Exists(b => b.Moon != bends[0].Moon) ? bends[i].Moon + " " : "") + bends[i];
            return string.Join("; ", parts);
        }
    }
}
