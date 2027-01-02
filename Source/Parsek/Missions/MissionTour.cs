using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The tour of a looped mission (<see cref="TourPlan"/>, docs/dev/plans/plan-slingshot-missions.md): a ship of it
    /// that flies round the Sun, and its orbits and ground over every recording it was cut into. A ship that came with another
    /// (a lander, a stage that flies home) has that one's flight before it. A flight that stays in the space of one planet
    /// has rules of its own. Pure.
    /// </summary>
    internal sealed partial class MissionTour
    {
        internal const string ReasonNoShip = "no-ship-flies-round-the-sun";
        internal const string ReasonTwoShips = "two-ships-fly-round-the-sun";
        internal const string ReasonCutsAnother = "cuts-another-ship-short";
        internal const string ReasonShipsMeetAgain = "ships-part-and-dock-again";
        internal const string ReasonLeavesItsPlanet = "leaves-its-planet";
        internal const string ReasonPartsElsewhere = "parts-where-the-first-ship-does-not-go";
        internal const string ReasonMoonNotAimedAt = "a-moon-out-of-reach-of-the-turned-way";

        internal TourPlan Plan { get; private set; }
        /// <summary>The same flight as 1.0.6 worked it out, for the launches of a loop that had left when the rules of 1.0.7 came; null
        /// where there are none or they are the same.</summary>
        internal MissionTour AsOf106 { get; set; }

        /// <summary><see cref="AsOf106"/>, or this one where 1.0.6 worked it out the same.</summary>
        internal MissionTour AsItWas => AsOf106 ?? this;

        /// <summary>The coasts to or from a moon are aimed at one planet where the flight touches the ground too
        /// (<see cref="TourPlan.MoonBesideTheGround"/>).</summary>
        internal bool MeetsAMoonBesideTheGround { get; private set; }

        /// <summary>True when the coasts to and from a moon it only passes are aimed (<see cref="TourPlan.MoonOnlyPassed"/>).</summary>
        internal bool MeetsAMoonOnlyPassed { get; private set; }

        /// <summary>True when the coasts to and from the moon it passes after its launch are aimed (<see cref="TourPlan.MoonPastTheLaunchSite"/>).</summary>
        internal bool MeetsAMoonPastTheLaunchSite { get; private set; }

        /// <summary>True for a flight whose launches 1.0.6 worked out otherwise.</summary>
        internal bool ChangedSince106 => !Plan.Limits.AreStock || Plan.WayThere != null || Plan.FarBurns.Count > 0 || Plan.CountsLapsAnew || MeetsAMoonBesideTheGround || MeetsAMoonOnlyPassed
            || MeetsAMoonPastTheLaunchSite || Plan.KeepsItsMoonsInReach || StandsBetweenFlights;

        /// <summary>True when it stands on the ground, in a stay a launch makes shorter or longer, through time nobody recorded: between
        /// two flights of the ship.</summary>
        internal bool StandsBetweenFlights { get; private set; }
        /// <summary>The bodies it was read against, for its search.</summary>
        internal TourBodyMemo Bodies { get; private set; }
        /// <summary>The recordings of the ship, as indices into the committed list, in the order flown.</summary>
        internal IReadOnlyList<int> Line { get; private set; }
        /// <summary>The same for two tours that fly the same launches: of the same orbits, ground and recordings.</summary>
        internal ulong Digest => StationsDigest == 0UL ? DigestWithoutStations : ReaimWindowDigest.Mix(DigestWithoutStations, StationsDigest);
        internal ulong DigestWithoutStations { get; private set; }
        /// <summary>The orbits of the stations it docks with, 0 for none.</summary>
        internal ulong StationsDigest { get; private set; }
        /// <summary>The further ships that fly round the Sun too, each on a tour of its own from where it parts on; empty for a
        /// flight of one. A ship stands after the one it parts from.</summary>
        internal IReadOnlyList<MissionTour> Parted { get; private set; } = new MissionTour[0];
        /// <summary>The recorded time this ship leaves <see cref="PartsFrom"/>; NaN for the ship that launches.</summary>
        internal double PartsUT { get; private set; } = double.NaN;
        internal MissionTour PartsFrom { get; private set; }
        /// <summary>The recordings a launch of this ship draws, its stages, landers and debris among them, in the order of the
        /// committed list. Of several ships each recording is one's.</summary>
        internal IReadOnlyList<int> Members { get; private set; }
        private List<Leg> legs;
        private Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> drawn;
        private Func<int, TourShipPlaces> placesOf;

        /// <summary>Where member <paramref name="index"/> was round the Sun by its samples; null on a flight that meets no station
        /// there.</summary>
        internal TourShipPlaces PlacesOf(int index) => placesOf?.Invoke(index);

        // A recording of the ship. One of a ship it came with may go on when it has left: it is the ship's until then.
        private struct Leg
        {
            internal int Index;
            internal string Id;
            internal double FromUT, UntilUT;
        }

        /// <summary>The recording id of member <paramref name="index"/>, null for one that is not of this ship.</summary>
        internal string IdOf(int index) => ids.TryGetValue(index, out string id) ? id : null;
        private readonly Dictionary<int, string> ids = new Dictionary<int, string>();

        /// <summary>The recorded time up to which recording <paramref name="index"/> is the ship's own: past its end for a
        /// whole one, negative infinity for one of another ship.</summary>
        internal double LineUntilUT(int index) => LineUntilUT(leg => leg.Index == index);

        internal double LineUntilUT(string recordingId) => LineUntilUT(leg => leg.Id == recordingId);

        private double LineUntilUT(Predicate<Leg> which)
        {
            int at = legs.FindIndex(which);
            return at >= 0 ? legs[at].UntilUT : double.NegativeInfinity;
        }

        /// <summary>What of member <paramref name="index"/> of the mission a launch draws (<see cref="TourPlan.Clip"/>). False
        /// when that is nothing, and for a recording that is no member.</summary>
        internal bool TryGetWindow(int index, out double fromUT, out double untilUT)
        {
            bool any = drawn.TryGetValue(index, out GhostPlaybackLogic.LoopUnit.MemberWindow window);
            fromUT = window.StartUT;
            untilUT = window.EndUT;
            return any;
        }

        /// <summary>
        /// Reads the tour of the drawn part of a mission: of the ship that launches, and of each other that flies round the
        /// Sun from where it parts on (<see cref="Parted"/>). Null with the reason when no ship does, one has no such shape,
        /// or several do and one meets a station.
        /// </summary>
        internal static MissionTour Read(
            MissionThroughLineView view, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            ITourBodies bodies, double spanStartUT, double spanEndUT, out string reason, IReadOnlyList<TourTie> stations = null,
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations = null, bool keepsFarBurns = true, bool meetsMoonsBesideTheGround = true, bool lapsAsFlown = false,
            SpeedLimits limits = default, bool waitsAtAMoonOfHome = true, bool fliesWithTheShipThatGoesOn = true)
        {
            reason = ReasonNoShip;
            if (view == null || committed == null || windows == null || bodies == null)
                return null;
            var known = new TourBodyMemo(bodies);
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].Station.Body != null)
                    known.Add(stations[i].Station.Body);
            double besideFromUT = double.NegativeInfinity, firstTieUT = double.PositiveInfinity;
            for (int i = 0; stations != null && i < stations.Count; i++)
                if (stations[i].Station.Body != null)
                    firstTieUT = Math.Min(firstTieUT, stations[i].RecordedUT + StandMeetsSeconds);
            // The station goes on round the Sun after the ship has left it, and so does what stays beside it: that is no way.
            List<OrbitSegment> WaysOf(List<Leg> ship)
            {
                List<OrbitSegment> flown = OrbitsOf(ship, committed, windows);
                if (stations != null)
                    flown.RemoveAll(s => s.endUT > besideFromUT && known.Find(s.bodyName) is TourBody at && at.Parent == null && TourStationVisit.IsBeside(s, stations, at.Name, at.Mu));
                return flown;
            }
            var ways = new List<List<Leg>>();
            List<Leg> line = null;
            double last = double.NegativeInfinity;
            FindTheLine();
            if (line == null && !double.IsInfinity(firstTieUT))
            {
                // A way there that was never much faster than the station looks like staying beside it. Without it no ship
                // flies, so what was flown up to the first dock then counts as one.
                besideFromUT = firstTieUT;
                FindTheLine();
            }
            void FindTheLine()
            {
                foreach (MissionThroughLine ship in view.ByHeadId.Values)
                {
                    double left = LastRoundTheRootUT(WaysOf(LegsOf(ship, committed, windows, double.PositiveInfinity)), known);
                    if (double.IsNegativeInfinity(left))
                        continue;
                    List<Leg> way = WayOf(ship, view, committed, windows);
                    ways.Add(way);
                    if (left > last)
                    {
                        last = left;
                        line = way;
                    }
                }
            }
            if (line == null)
                return null;
            bool IsOneOfItsOwn(List<Leg> way, List<Leg> beside)
                => !double.IsNegativeInfinity(LastRoundTheRootUT(WaysOf(Without(way, beside)), known));
            TourShipPlaces PlacesFor(List<Leg> ship) => stations == null || rotations == null || !new List<TourTie>(stations).Exists(tie => tie.Station.Body != null)
                ? null : PlacesOf(ship, committed, windows, rotations, known);
            if (!ways.Exists(way => IsOneOfItsOwn(way, line)))
                return ReadShip(line, null, double.NaN, committed, windows, new List<int>(windows.Keys), known, spanStartUT, spanEndUT, out reason, stations, PlacesFor, null, null, keepsFarBurns, meetsMoonsBesideTheGround, lapsAsFlown, limits,
                    waitsAtAMoonOfHome, rotations);
            if (stations != null && stations.Count > 0)
            {
                // A station's place is read by the one ship that comes to it.
                reason = ReasonTwoShips;
                return null;
            }
            MissionTour OfShips(List<TourShip> ships, out string why)
            {
                why = null;
                Dictionary<int, int> shipOf = OwnersOf(ships, view, committed, windows);
                if (AnyTwoDockAgain(shipOf, committed))
                {
                    // Each is aimed for itself, so nothing would bring them together.
                    why = ReasonShipsMeetAgain;
                    return null;
                }
                for (int i = 0; i < ships.Count; i++)
                {
                    foreach (KeyValuePair<int, int> of in shipOf)
                        if (of.Value == i)
                            ships[i].Own.Add(of.Key);
                    foreach (int index in ships[i].Own)
                        ships[i].Drawn[index] = windows[index];
                    foreach (Leg leg in ships[i].Way)
                        ships[i].Drawn[leg.Index] = windows[leg.Index];
                }
                var tours = new List<MissionTour>();
                for (int i = 0; i < ships.Count; i++)
                {
                    TourShip ship = ships[i];
                    int at = i;
                    double endUT = Math.Min(spanEndUT, MissionMemberWindows.ComputeTimingSpanEndUT(ship.Drawn, committed, out _));
                    MissionTour from = i > 0 ? tours[ship.From] : null;
                    MissionTour tour = ReadShip(ship.Way, from, ship.PartsUT, committed, ship.Drawn, ship.Own, known, i > 0 ? ship.PartsUT : spanStartUT, endUT, out why, null, PlacesFor,
                        PartingsOf(i, ships, committed, known), (planet, since) => GoesThere(planet, since, at, ships, committed, known), keepsFarBurns, meetsMoonsBesideTheGround, lapsAsFlown, limits,
                        partsWith: rotations);
                    if (tour == null)
                        return null;
                    tours.Add(tour);
                }
                MissionTour first = tours[0];
                first.Parted = tours.GetRange(1, tours.Count - 1);
                foreach (MissionTour ship in first.Parted)
                    first.DigestWithoutStations = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(first.DigestWithoutStations, ship.DigestWithoutStations), ship.PartsUT), tours.IndexOf(ship.PartsFrom));
                return first;
            }
            MissionTour tourOfAll = OfShips(Place(ways, committed, windows, known, fliesWithTheShipThatGoesOn), out reason);
            // What the ship that stays did later may not fit in a launch timed for the one that goes on. Timed for the one that
            // stays, as before 1.0.7, all of it does.
            if (tourOfAll == null && fliesWithTheShipThatGoesOn && OfShips(Place(ways, committed, windows, known, false), out _) is MissionTour asBefore)
            {
                reason = null;
                return asBefore;
            }
            return tourOfAll;
        }

        /// <summary>
        /// Reads the flight of a mission that never leaves the planet it starts at and waits somewhere for long
        /// (<see cref="TourPlan.ReadAtHome"/>): of the ship that flies last. The inputs are those of <see cref="Read"/>. Null with the reason when it has
        /// no such wait. Pure.
        /// </summary>
        internal static MissionTour ReadAtHome(
            MissionThroughLineView view, IReadOnlyList<Recording> committed, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            ITourBodies bodies, double spanStartUT, double spanEndUT, out string reason, IReadOnlyList<TourTie> stations,
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations, bool lapsAsFlown, SpeedLimits limits, bool waitsAtEachStop)
        {
            reason = ReasonNoShip;
            if (view == null || committed == null || windows == null || bodies == null)
                return null;
            var known = new TourBodyMemo(bodies);
            List<Leg> line = null;
            double last = double.NegativeInfinity;
            foreach (MissionThroughLine ship in view.ByHeadId.Values)
            {
                List<Leg> way = WayOf(ship, view, committed, windows);
                way.RemoveAll(leg => committed[leg.Index].IsDebris);
                if (way.Count == 0)
                    continue;
                if (!double.IsNegativeInfinity(LastRoundTheRootUT(OrbitsOf(way, committed, windows), known)))
                {
                    reason = ReasonLeavesItsPlanet;
                    return null;
                }
                double ends = windows[way[way.Count - 1].Index].EndUT;
                if (ends > last)
                {
                    last = ends;
                    line = way;
                }
            }
            return line == null ? null : ReadShip(line, null, double.NaN, committed, windows, new List<int>(windows.Keys), known, spanStartUT, spanEndUT, out reason,
                stations, of => null, null, null, false, false, lapsAsFlown, limits, rotations: rotations, staysAtHome: true, waitsAtEachStop: waitsAtEachStop);
        }

        // One ship's tour, over its own part of the mission: from where it parts from another one on, or from the start. The places the
        // two part at, read with "partsWith", are for the drawing alone; those read with "rotations" say when it launches.
        private static MissionTour ReadShip(List<Leg> line, MissionTour from, double partsUT, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, List<int> members, TourBodyMemo known,
            double spanStartUT, double spanEndUT, out string reason, IReadOnlyList<TourTie> stations, Func<List<Leg>, TourShipPlaces> places,
            TourPartings partings, Func<string, double, bool> aShipThatPartsGoes, bool keepsFarBurns, bool meetsMoonsBesideTheGround, bool lapsAsFlown, in SpeedLimits limits,
            bool waitsAtAMoonOfHome = false, Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations = null, bool staysAtHome = false,
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> partsWith = null, bool waitsAtEachStop = false)
        {
            List<OrbitSegment> orbits = OrbitsOf(line, committed, windows);
            TourParting.Drift? leavesWith = null;
            if (from != null && orbits.Count > 0)
            {
                List<OrbitSegment> along = TourParting.AlongWith(from.Plan.Recorded, from.Plan.Root, partsUT, orbits[0]);
                leavesWith = TourParting.DriftOf(along, orbits, from.Plan.Root, from.Plan.RootMu, partsUT,
                    ut => partsWith == null ? null : PlaceAt(line, committed, from.Plan.Root, ut, partsWith) - PlaceAt(from.legs, committed, from.Plan.Root, ut, partsWith));
                orbits.InsertRange(0, along);
            }
            // The other ships of the mission are turned and timed with this one, so where they stood counts as well.
            List<Leg> others = OthersOf(line, committed, windows);
            List<KeyValuePair<string, double>> ground = GroundOf(line, committed, windows);
            ground.AddRange(GroundOf(others, committed, windows));
            List<KeyValuePair<string, double>> moons = MoonsOf(others, committed, windows, known);
            List<GhostPlaybackLogic.LoopUnit.MemberWindow> stands = StandsOf(line, committed, windows, partings, lapsAsFlown ? known : null, out List<GhostPlaybackLogic.LoopUnit.MemberWindow> unrecorded);
            bool Alone(double start, double until, bool maySomethingStand) => IsAlone(line, committed, windows, start, until, maySomethingStand);
            Vector3d? At(string body, double ut) => rotations == null ? null : PlaceAt(line, committed, body, ut, rotations);
            TourPlan plan = staysAtHome
                ? TourPlan.ReadAtHome(orbits, ground, known, spanStartUT, spanEndUT, out reason, moons, stands, Alone, stations, lapsAsFlown, limits, At, waitsAtEachStop)
                : TourPlan.Read(orbits, ground, known, spanStartUT, spanEndUT, out reason, moons, stands, Alone,
                (planet, since) => StaysAt(planet, since, others, committed, windows, known) || (aShipThatPartsGoes?.Invoke(planet, since) ?? false),
                stations, places(line), from != null, partings, keepsFarBurns, lapsAsFlown, limits, waitsAtAMoonOfHome, At);
            if (plan == null)
                return null;
            plan.LeavesWith = leavesWith;
            if (from != null && !plan.StartsAtThePoint
                && (from.Plan.PieceAt(partsUT) < 0 || from.Plan.Pieces[from.Plan.PieceAt(partsUT)].Planet != plan.Pieces[0].Planet))
            {
                reason = ReasonPartsElsewhere;
                return null;
            }
            foreach (Leg other in others)
                if (LosesMoreThanAStay(plan, other, committed[other.Index], windows[other.Index].EndUT))
                {
                    reason = ReasonCutsAnother;
                    return null;
                }
            var drawn = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            members.Sort();
            var tour = new MissionTour
            {
                Plan = plan, Bodies = known, Line = line.ConvertAll(leg => leg.Index), legs = line, Members = members, PartsUT = partsUT, PartsFrom = from,
                DigestWithoutStations = DigestOf(plan, orbits, ground, moons, line, spanStartUT, spanEndUT),
                drawn = drawn, placesOf = index => places(new List<Leg> { new Leg { Index = index, FromUT = double.NegativeInfinity, UntilUT = double.PositiveInfinity } }),
            };
            foreach (Leg left in line)
                if (!double.IsPositiveInfinity(left.UntilUT) && plan.PieceAt(left.UntilUT) < 0)
                    tour.ReadLeft(left, committed, partsWith ?? rotations);
            foreach (TourArc arc in plan.Arcs)
                tour.StandsBetweenFlights |= arc.Stay != null && unrecorded.Exists(gap => arc.Stay.FromUT <= gap.StartUT && arc.Stay.UntilUT >= gap.EndUT);
            for (int i = 0; stations != null && i < stations.Count; i++)
                tour.StationsDigest = stations[i].Station.Mix(ReaimWindowDigest.Mix(tour.StationsDigest, stations[i].RecordedUT));
            foreach (int index in members)
            {
                tour.ids[index] = index >= 0 && index < committed.Count ? committed[index]?.RecordingId : null;
                double start = windows[index].StartUT, until = windows[index].EndUT;
                tour.DigestWithoutStations = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(tour.DigestWithoutStations, index), start), until);
                if (plan.Clip(tour.LineUntilUT(index), ref start, ref until))
                    drawn[index] = new GhostPlaybackLogic.LoopUnit.MemberWindow(start, until);
            }
            return AimsAtItsMoons(tour, committed, partings, meetsMoonsBesideTheGround, out reason) ? tour : null;
        }

        // The paths to the moons that a turn alone does not lead to. False when one of a side of a long wait is out of reach.
        private static bool AimsAtItsMoons(MissionTour tour, IReadOnlyList<Recording> committed, TourPartings partings, bool meetsMoonsBesideTheGround, out string reason)
        {
            reason = null;
            TourPlan plan = tour.Plan;
            TourBodyMemo known = tour.Bodies;
            if (plan.WayOn != null)
            {
                foreach (TourPlan side in plan.WaysThere.Select(way => way.Plan).Append(plan))
                    if (side.MoonToMoon != null && !AimsBetweenItsMoons(side, tour, committed) || side.MoonOfTheSideToAimAt(known) is string moon && !(known.Source is IBodyInfo toAimAt && AimAt(side, 0, moon, false, tour, committed, toAimAt)
                        // To or from a tilted station of the planet that is twice in a lap of the moon, and no other method has all in place.
                        && (side.TurnsFreelyAtItsMoon || side.MoonAims[0].ShareInReach(side.Pieces[0]) >= LeastShareInReach)))
                    {
                        reason = ReasonMoonNotAimedAt;
                        return false;
                    }
            }
            else
                foreach (TourWayThere way in plan.WaysThere)
                    if (way.Plan.MoonToMoon != null || way.Plan.TurnsFreelyAtItsMoon)
                    {
                        if (!AimsAtTheMoonsOf(way.Plan, tour, committed))
                        {
                            reason = ReasonMoonNotAimedAt;
                            return false;
                        }
                    }
                    else if (way.MoonOnTheWay != null && way.Plan.Recorded.Any(s => s.bodyName != way.MoonOnTheWay) && known.Source is IBodyInfo around && known.Find(way.MoonOnTheWay) is TourBody stopsAt
                        // A station turns what is flown at the moon about its own axis.
                        && (way.Piece.MoonAxis.HasValue || stopsAt.StraysBy > TourPlan.NoticedShare * stopsAt.SoiRadius))
                        AimAt(way.Plan, 0, way.MoonOnTheWay, false, tour, committed, around);
            if (plan.WayThere != null)
                tour.DigestWithoutStations = plan.WayThere.Mix(tour.DigestWithoutStations);
            if (plan.WayOn != null)
                tour.DigestWithoutStations = plan.WayOn.Mix(tour.DigestWithoutStations);
            for (int i = 0; plan.WayOn == null && i < plan.Pieces.Count; i++)
            {
                if (!(known.Source is IBodyInfo bodies))
                    continue;
                // A ship that leaves this one there starts from its recorded path.
                bool parts = partings != null && partings.AnyIn(plan.FromUT(i), plan.UntilUT(i));
                if (!parts && plan.MoonToAimAt(i, known, out bool atItsOwnTime) is string moon)
                    AimAt(i, moon, atItsOwnTime, tour, committed, bodies);
                else if (!parts && meetsMoonsBesideTheGround && plan.MoonBesideTheGround(i, known) is string beside
                    && AimAt(i, beside, true, tour, committed, bodies, passesWithThePlanet: true))
                {
                    tour.MeetsAMoonBesideTheGround = true;
                    // The launches of one flight are kept by this, and a supply route has them without the aim.
                    tour.DigestWithoutStations = ReaimWindowDigest.Mix(tour.DigestWithoutStations, i + 1);
                }
                else if (!parts && meetsMoonsBesideTheGround && plan.MoonOnlyPassed(i, known) is string passed
                    && AimAt(i, passed, false, tour, committed, bodies))
                {
                    tour.MeetsAMoonOnlyPassed = true;
                    tour.DigestWithoutStations = ReaimWindowDigest.Mix(tour.DigestWithoutStations, -i - 1);
                }
                else if (meetsMoonsBesideTheGround && plan.MoonPastTheLaunchSite(i, known) is string atHome
                    && AimAt(i, atHome, true, tour, committed, bodies, passesWithThePlanet: false, limitsTheLaunch: false, parts ? partings : null))
                {
                    tour.MeetsAMoonPastTheLaunchSite = true;
                    tour.DigestWithoutStations = ReaimWindowDigest.Mix(tour.DigestWithoutStations, -plan.Pieces.Count - 1);
                }
            }
            plan.LeftPastAMoonOfHome = plan.PassesAMoonAtHome || tour.PartsFrom?.Plan.LeftPastAMoonOfHome == true;
            plan.KeepsItsMoonsInReach = meetsMoonsBesideTheGround && plan.MoonAims.Any(aimed => aimed?.LimitsTheLaunch == true);
            return true;
        }

        // How a ship that goes nowhere moved away from the one of the tour, which left it between two planets. The one of the tour burns, if
        // any does, so it is read against the orbit of the other one.
        private void ReadLeft(Leg left, IReadOnlyList<Recording> committed, Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations)
        {
            string root = Plan.Root;
            double partsUT = left.UntilUT;
            var own = new List<OrbitSegment>();
            foreach (OrbitSegment s in Plan.Recorded)
                if (s.endUT > partsUT + TrajectoryMath.EdgeHoleSeconds)
                    own.Add(s);
            Vector3d? Left(double ut) => ut <= committed[left.Index].EndUT && StationMeetingPointMath.TryShipAt(committed[left.Index], ut, rotations, out StationMeetingPoint at)
                && at.BodyName == root ? at.Inertial : (Vector3d?)null;
            if (own.Count > 0 && TourParting.DriftOf(TourParting.AlongWith(Plan.Recorded, root, partsUT, own[0]), own, root, Plan.RootMu, partsUT,
                    ut => rotations == null ? null : PlaceAt(legs, committed, root, ut, rotations) - Left(ut)) is TourParting.Drift drift)
                staysBehind[left.Id] = TourParting.OfTheOther(drift, partsUT);
        }

        private readonly Dictionary<string, TourParting.Drift> staysBehind = new Dictionary<string, TourParting.Drift>(StringComparer.Ordinal);

        /// <summary>How recording <paramref name="recordingId"/> moves away from the ship of the tour, which leaves it between two planets. Null
        /// for every other one.</summary>
        internal TourParting.Drift? StaysBehind(string recordingId)
            => recordingId != null && staysBehind.TryGetValue(recordingId, out TourParting.Drift drift) ? drift : (TourParting.Drift?)null;

        // Where the ship was by its samples, from the centre of the body.
        private static Vector3d? PlaceAt(List<Leg> line, IReadOnlyList<Recording> committed, string body, double ut, Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations)
        {
            foreach (Leg leg in line)
                if (ut >= leg.FromUT && ut < leg.UntilUT && ut <= committed[leg.Index].EndUT
                    && StationMeetingPointMath.TryShipAt(committed[leg.Index], ut, rotations, out StationMeetingPoint at) && at.BodyName == body)
                    return at.Inertial;
            return null;
        }

        // Of a moon in reach more seldom than this (Gilly from some orbits) a launch would come less often than with the wait as it was flown.
        private const double LeastShareInReach = 0.1;

        private static bool AimAt(
            int at, string moon, bool atItsOwnTime, MissionTour tour, IReadOnlyList<Recording> committed, IBodyInfo bodies, bool? passesWithThePlanet = null, bool limitsTheLaunch = true,
            TourPartings partings = null)
            => AimAt(tour.Plan, at, moon, atItsOwnTime, tour, committed, bodies, passesWithThePlanet, limitsTheLaunch, partings);

        // All that a side of a flight that waits at its stops is to be aimed at: both moons of a way from the one to the other, or its moon where a turn does not lead there.
        private static bool AimsAtTheMoonsOf(TourPlan side, MissionTour tour, IReadOnlyList<Recording> committed)
            => (side.MoonToMoon == null || AimsBetweenItsMoons(side, tour, committed)) && (!(side.MoonOfTheSideToAimAt(tour.Bodies) is string moon)
                || tour.Bodies.Source is IBodyInfo bodies && AimAt(side, 0, moon, false, tour, committed, bodies));

        // The way from one moon to another, on its half of the coast between them. The aim at the one it turns with is made as on every other way.
        private static bool AimsBetweenItsMoons(TourPlan side, MissionTour tour, IReadOnlyList<Recording> committed)
        {
            TourMoonToMoon between = side.MoonToMoon;
            TourPiece piece = side.Pieces[0];
            double from = between.LeavesTheAimed ? piece.FromUT : between.HalfWayUT, until = between.LeavesTheAimed ? between.HalfWayUT : piece.UntilUT;
            MoonArrivalAim aim = tour.Bodies.Source is IBodyInfo bodies ? MoonArrivalAim.AimAtTheMoon(piece.Planet, between.Aimed, from, MoonArrivalAim.MoonPart.TurnsWithPath,
                DrawnUntil(tour, until), committed, new List<Recording>(), tour.Members, bodies, side.Limits, out string reason, goesOn: true, stationAxis: between.AimedAxis, turnsForItself: true) : null;
            if (aim != null)
                between.AimBy(aim.MetAt);
            return aim != null;
        }

        private static Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> DrawnUntil(MissionTour tour, double untilUT)
        {
            var there = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in tour.drawn)
                if (member.Value.StartUT < untilUT)
                    there[member.Key] = new GhostPlaybackLogic.LoopUnit.MemberWindow(member.Value.StartUT, Math.Min(member.Value.EndUT, untilUT));
            return there;
        }

        private static bool AimAt(
            TourPlan plan, int at, string moon, bool atItsOwnTime, MissionTour tour, IReadOnlyList<Recording> committed, IBodyInfo bodies, bool? passesWithThePlanet = null, bool limitsTheLaunch = true,
            TourPartings partings = null)
        {
            TourPiece piece = plan.Pieces[at];
            // On the way from one moon to another each has its half of the coast.
            TourMoonToMoon between = plan.MoonToMoon;
            double from = between != null && !between.LeavesTheAimed ? piece.FromUT : between?.HalfWayUT ?? piece.FromUT, until = between != null && !between.LeavesTheAimed ? between.HalfWayUT : piece.UntilUT;
            MoonArrivalAim aim = MoonArrivalAim.AimAtTheMoon(piece.Planet, moon, from, MoonArrivalAim.MoonPart.TurnsWithPath,
                DrawnUntil(tour, until), committed, new List<Recording>(), tour.Members, bodies, plan.Limits, out string reason, goesOn: piece.HasExit || between != null, stationAxis: piece.MoonAxis, passesWithThePlanet: passesWithThePlanet, pathAxis: piece.Axis, turnsForItself: plan.TurnsFreelyAtItsMoon || between != null);
            // The new coast takes as long as the recorded one, so nothing may be left out on it.
            if (aim != null && piece.Cuts.Exists(cut => aim.AimsBetween(cut.StartUT, cut.StartUT + cut.LengthSeconds)))
            {
                reason = "laps are left out on it";
                aim = null;
            }
            // A ship that leaves this one from the new coast on would start from the recorded path; one it leaves before (its station) does not.
            if (aim != null && partings != null && partings.At.Exists(ut => ut >= plan.FromUT(at) && ut <= plan.UntilUT(at) && aim.AimsBetween(double.NegativeInfinity, ut)))
            {
                reason = "another ship leaves it there";
                aim = null;
            }
            if (aim != null)
                plan.AimAt(at, new TourMoonAim(moon, atItsOwnTime, aim.MetAt, aim.ClockDegrees, aim.PathDegrees, limitsTheLaunch));
            else
                ParsekLog.InfoRateLimited("Mission", "tour-moon|" + moon + "|" + reason,
                    $"MissionLoopUnit: the way to and from {moon} is turned with the way past {piece.Planet} and not aimed: {reason}", 60.0);
            return aim != null;
        }

        private static ulong DigestOf(TourPlan plan, List<OrbitSegment> orbits, List<KeyValuePair<string, double>> ground,
            List<KeyValuePair<string, double>> moons, List<Leg> line, double spanStartUT, double spanEndUT)
        {
            ulong h = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.OffsetBasis, spanStartUT), spanEndUT);
            foreach (OrbitSegment s in orbits)
                h = ReaimWindowDigest.MixSegment(h, s);
            foreach (KeyValuePair<string, double> on in ground)
                h = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(h, on.Key), on.Value);
            h = ReaimWindowDigest.Mix(h, ground.Count);
            foreach (KeyValuePair<string, double> met in moons)
                h = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(h, met.Key), met.Value);
            // What the other ships do in it decides whether a stay may be made longer and a weak pass left out.
            h = ReaimWindowDigest.Mix(h, plan.LeftOut.Count);
            if (!plan.Limits.AreStock)
                h = ReaimWindowDigest.Mix(h, plan.Limits.Scale);
            h = ReaimWindowDigest.Mix(h, plan.LowOrbit?.LeaveUT ?? 0.0);
            foreach (TourArc link in plan.Arcs)
                // The end of a docked stay moves with the station's lap, which is no part of what was flown.
                h = link.Stay == null ? ReaimWindowDigest.Mix(h, 0)
                    : ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(h, link.Stay.FromUT), link.Stay.IsDocked ? 0.0 : link.Stay.UntilUT);
            foreach (TourArc arc in plan.Arcs)
                h = arc.Burn?.Mix(h) ?? h;
            // The laps left out in a piece are counted in one of two ways (ReaimLoiterCompressor.DetectRuns).
            foreach (TourPiece piece in plan.Pieces)
                foreach (GhostPlaybackLogic.LoopCut cut in piece.Cuts)
                    h = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(h, cut.StartUT), cut.LengthSeconds);
            foreach (Leg leg in line)
                h = ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(ReaimWindowDigest.Mix(h, leg.Index),
                    leg.Id), leg.UntilUT);
            return h;
        }

        // The recordings a ship came by, in the order flown: its own, and before it left another ship that one's.
        private static List<Leg> WayOf(MissionThroughLine ship, MissionThroughLineView view, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var way = new List<Leg>();
            double untilUT = double.PositiveInfinity;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (ship != null && seen.Add(ship.HeadLegId))
            {
                way.AddRange(LegsOf(ship, committed, windows, untilUT));
                untilUT = Math.Min(untilUT, ship.StartUT);
                string head = ship.HeadLegId;
                ship = null;
                foreach (MissionThroughLine other in view.ByHeadId.Values)
                    if (other.OffshootHeadIds.Contains(head))
                        ship = other;
            }
            way.Sort((a, b) => a.FromUT.CompareTo(b.FromUT));
            return way;
        }

        private static List<Leg> LegsOf(MissionThroughLine ship, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, double untilUT)
        {
            var legs = new List<Leg>();
            foreach (int index in windows.Keys)
                if (index >= 0 && index < committed.Count && committed[index] != null
                    && ship.MemberLegIds.Contains(committed[index].RecordingId) && windows[index].StartUT < untilUT)
                    legs.Add(new Leg { Index = index, Id = committed[index].RecordingId, FromUT = windows[index].StartUT, UntilUT = untilUT });
            legs.Sort((a, b) => a.FromUT.CompareTo(b.FromUT));
            return legs;
        }

        // What of a way is not on the line: other recordings, and the rest of those the ship left.
        private static List<Leg> Without(List<Leg> way, List<Leg> line)
        {
            var rest = new List<Leg>();
            foreach (Leg leg in way)
            {
                Leg left = leg;
                foreach (Leg own in line)
                    if (own.Index == leg.Index)
                        left.FromUT = own.UntilUT;
                rest.Add(left);
            }
            return rest;
        }

        // What the mission's other ships flew: their recordings, and of one the ship left the rest. Debris is nobody's.
        private static List<Leg> OthersOf(List<Leg> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var others = new List<Leg>();
            foreach (int index in windows.Keys)
            {
                if (index < 0 || index >= committed.Count || committed[index] == null || committed[index].IsDebris)
                    continue;
                int own = line.FindIndex(leg => leg.Index == index);
                double from = own >= 0 ? line[own].UntilUT : windows[index].StartUT;
                if (from < windows[index].EndUT)
                    others.Add(new Leg { Index = index, Id = committed[index].RecordingId, FromUT = from, UntilUT = double.PositiveInfinity });
            }
            others.Sort((a, b) => a.FromUT != b.FromUT ? a.FromUT.CompareTo(b.FromUT) : a.Index.CompareTo(b.Index));
            return others;
        }

        // True when one of the ships stands on the ground of a planet or its moons, or goes round one of them, from then on.
        private static bool StaysAt(string planet, double fromUT, List<Leg> ships, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, ITourBodies bodies)
        {
            string root = bodies.Find(planet)?.Parent;
            foreach (KeyValuePair<string, double> on in GroundOf(ships, committed, windows))
                if (on.Value >= fromUT && TourPlan.PlanetOf(on.Key, root, bodies) == planet)
                    return true;
            foreach (Leg ship in ships)
                foreach (OrbitSegment s in OrbitsOf(new List<Leg> { ship }, committed, windows))
                    if (s.startUT >= fromUT && s.eccentricity < 1.0 && TourPlan.PlanetOf(s.bodyName, root, bodies) == planet)
                        return true;
            return false;
        }

        // The moons the ships came to: each entry into the space of one.
        private static List<KeyValuePair<string, double>> MoonsOf(List<Leg> ships, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, ITourBodies bodies)
        {
            var moons = new List<KeyValuePair<string, double>>();
            foreach (Leg ship in ships)
            {
                string at = null;
                foreach (OrbitSegment s in OrbitsOf(new List<Leg> { ship }, committed, windows))
                {
                    TourBody body = bodies.Find(s.bodyName);
                    if (s.bodyName != at && body?.Parent != null && bodies.Find(body.Parent)?.Parent != null)
                        moons.Add(new KeyValuePair<string, double>(s.bodyName, s.startUT));
                    at = s.bodyName;
                }
            }
            return moons;
        }

        // A launch draws another ship until this one leaves that planet. One that goes on round the orbit it is on, or
        // stands where it stands, may end there; one that still flies somewhere may not. Pure.
        private static bool LosesMoreThanAStay(TourPlan plan, Leg other, Recording rec, double endUT)
        {
            double from = other.FromUT, until = endUT;
            bool any = plan.Clip(double.NegativeInfinity, ref from, ref until);
            if (!any)
                from = until = other.FromUT;
            if (from > other.FromUT)
                return true;
            if (!(until < endUT))
                return false;
            OrbitSegment? on = null;
            for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
            {
                OrbitSegment s = rec.OrbitSegments[i];
                if (any ? s.startUT <= until && s.endUT > until : !on.HasValue && s.endUT > until)
                    on = s;
            }
            for (int i = 0; rec.OrbitSegments != null && i < rec.OrbitSegments.Count; i++)
            {
                OrbitSegment s = rec.OrbitSegments[i];
                if (s.startUT > until && s.startUT < endUT
                    && !(on.HasValue && TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(on.Value, s)))
                    return true;
            }
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                TrackSection section = rec.TrackSections[i];
                if (section.endUT > until && section.startUT < endUT
                    && section.environment != SegmentEnvironment.SurfaceStationary
                    // It coasts there: no other orbit follows, or the ship would have been one that flies on.
                    && section.environment != SegmentEnvironment.ExoBallistic)
                    return true;
            }
            return false;
        }

        // Two recordings of one ship may share the moment they were cut at: the later one begins where the earlier ends.
        private static List<OrbitSegment> OrbitsOf(List<Leg> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var orbits = new List<OrbitSegment>();
            double from = double.NegativeInfinity;
            foreach (Leg leg in line)
            {
                if (committed[leg.Index].OrbitSegments == null)
                    continue;
                var own = new List<OrbitSegment>(committed[leg.Index].OrbitSegments);
                own.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
                foreach (OrbitSegment recorded in own)
                {
                    OrbitSegment s = recorded;
                    s.startUT = Math.Max(Math.Max(s.startUT, leg.FromUT), from);
                    s.endUT = Math.Min(s.endUT, Math.Min(windows[leg.Index].EndUT, leg.UntilUT));
                    if (s.isPredicted || !(s.endUT > s.startUT))
                        continue;
                    orbits.Add(s);
                    from = s.endUT;
                }
            }
            return orbits;
        }

        // Where the ship stood or drove: the first and the last moment of each time.
        private static List<KeyValuePair<string, double>> GroundOf(List<Leg> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows)
        {
            var ground = new List<KeyValuePair<string, double>>();
            foreach (Leg leg in line)
            {
                Recording rec = committed[leg.Index];
                double legEndUT = Math.Min(windows[leg.Index].EndUT, leg.UntilUT);
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    TrackSection section = rec.TrackSections[i];
                    double from = Math.Max(section.startUT, leg.FromUT), until = Math.Min(section.endUT, legEndUT);
                    if ((section.environment != SegmentEnvironment.SurfaceMobile
                            && section.environment != SegmentEnvironment.SurfaceStationary) || !(until >= from))
                        continue;
                    string body = MissionPeriodicity.ResolveSectionBody(rec, section);
                    ground.Add(new KeyValuePair<string, double>(body, from));
                    ground.Add(new KeyValuePair<string, double>(body, until));
                }
            }
            return ground;
        }

        // The times the ship stood on the ground with nothing going on: no part of any ship did anything, none was docked,
        // left or dropped, and nothing else of the mission was moving. With bodies one goes on through the time between two flights of
        // the ship, which nobody recorded (unrecorded), where the later one finds it in the place the earlier one left it in.
        private static List<GhostPlaybackLogic.LoopUnit.MemberWindow> StandsOf(List<Leg> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, TourPartings partings, ITourBodies bodies,
            out List<GhostPlaybackLogic.LoopUnit.MemberWindow> unrecorded)
        {
            var standing = new List<GhostPlaybackLogic.LoopUnit.MemberWindow>();
            unrecorded = new List<GhostPlaybackLogic.LoopUnit.MemberWindow>();
            for (int i = 0; i < line.Count; i++)
            {
                Leg leg = line[i];
                if (bodies != null && i > 0 && StandsUntil(committed[line[i - 1].Index], windows[line[i - 1].Index], committed[leg.Index], windows[leg.Index], bodies))
                {
                    var between = new GhostPlaybackLogic.LoopUnit.MemberWindow(windows[line[i - 1].Index].EndUT, windows[leg.Index].StartUT);
                    unrecorded.Add(between);
                    AddUpTo(standing, between.StartUT, between.EndUT);
                }
                foreach (TrackSection section in committed[leg.Index].TrackSections ?? new List<TrackSection>())
                    if (section.environment == SegmentEnvironment.SurfaceStationary)
                        AddUpTo(standing, Math.Max(section.startUT, leg.FromUT),
                            Math.Min(section.endUT, Math.Min(windows[leg.Index].EndUT, leg.UntilUT)));
            }
            var quiet = new List<GhostPlaybackLogic.LoopUnit.MemberWindow>();
            foreach (GhostPlaybackLogic.LoopUnit.MemberWindow stand in standing)
            {
                var happens = new List<double> { stand.StartUT, stand.EndUT };
                if (partings != null)
                    happens.AddRange(partings.At);
                foreach (int index in windows.Keys)
                {
                    if (index < 0 || index >= committed.Count || committed[index] == null)
                        continue;
                    GhostPlaybackLogic.LoopUnit.MemberWindow window = windows[index];
                    bool own = line.Exists(leg => leg.Index == index);
                    if (!own || !unrecorded.Exists(gap => gap.EndUT == window.StartUT))
                        happens.Add(window.StartUT);
                    if (!own || !unrecorded.Exists(gap => gap.StartUT == window.EndUT))
                        happens.Add(window.EndUT);
                    foreach (PartEvent e in committed[index].PartEvents ?? new List<PartEvent>())
                        happens.Add(e.ut);
                }
                happens.RemoveAll(ut => !(ut >= stand.StartUT && ut <= stand.EndUT));
                happens.Sort();
                double from = 0.0, until = 0.0;
                for (int i = 1; i < happens.Count; i++)
                    if (happens[i] - happens[i - 1] > until - from && IsAlone(line, committed, windows, happens[i - 1], happens[i], true))
                    {
                        from = happens[i - 1];
                        until = happens[i];
                    }
                if (until > from)
                    quiet.Add(new GhostPlaybackLogic.LoopUnit.MemberWindow(from, until));
            }
            return quiet;
        }

        // Whether the ship stands where a recording of it ends until its next one begins.
        private static bool StandsUntil(Recording before, GhostPlaybackLogic.LoopUnit.MemberWindow drawn, Recording after,
            GhostPlaybackLogic.LoopUnit.MemberWindow next, ITourBodies bodies)
        {
            List<TrackSection> last = before.TrackSections, first = after.TrackSections;
            return next.StartUT > drawn.EndUT + StandMeetsSeconds
                && drawn.EndUT >= before.EndUT - StandMeetsSeconds && next.StartUT <= after.StartUT + StandMeetsSeconds
                && last?.Count > 0 && first?.Count > 0
                && last[last.Count - 1].environment == SegmentEnvironment.SurfaceStationary && first[0].environment == SegmentEnvironment.SurfaceStationary
                && FramesOf(last[last.Count - 1]) is List<TrajectoryPoint> until && until.Count > 0 && FramesOf(first[0]) is List<TrajectoryPoint> on && on.Count > 0
                && until[until.Count - 1] is TrajectoryPoint left && on[0] is TrajectoryPoint found
                && left.bodyName == found.bodyName && bodies.Find(left.bodyName) is TourBody ground
                && LaunchAreaGeometry.SurfaceDistanceMeters(left.latitude, left.longitude, found.latitude, found.longitude, ground.ClearRadius)
                    <= GroundDockPause.SamePlaceMeters;

            List<TrajectoryPoint> FramesOf(TrackSection section) => section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames : section.frames;
        }

        // Sections of one stand, and the recordings it was cut into, meet.
        private static void AddUpTo(List<GhostPlaybackLogic.LoopUnit.MemberWindow> standing, double from, double until)
        {
            if (!(until > from))
                return;
            int last = standing.Count - 1;
            if (last >= 0 && from <= standing[last].EndUT + StandMeetsSeconds)
                standing[last] = new GhostPlaybackLogic.LoopUnit.MemberWindow(standing[last].StartUT, Math.Max(until, standing[last].EndUT));
            else
                standing.Add(new GhostPlaybackLogic.LoopUnit.MemberWindow(from, until));
        }

        private const double StandMeetsSeconds = 1.0;

        // Nothing of the mission but the ship itself is flown between two times. What stands on the ground then need not
        // count: it stays there however long that is.
        private static bool IsAlone(List<Leg> line, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows, double fromUT, double untilUT, bool maySomethingStand)
        {
            foreach (int index in windows.Keys)
            {
                if (index < 0 || index >= committed.Count || committed[index] == null)
                    continue;
                int own = line.FindIndex(leg => leg.Index == index);
                double from = Math.Max(fromUT, own >= 0 ? line[own].UntilUT : windows[index].StartUT);
                double until = Math.Min(untilUT, windows[index].EndUT);
                if (until <= from)
                    continue;
                double stood = from;
                foreach (TrackSection section in committed[index].TrackSections ?? new List<TrackSection>())
                    if (maySomethingStand && section.environment == SegmentEnvironment.SurfaceStationary && section.startUT <= stood + StandMeetsSeconds)
                        stood = Math.Max(stood, section.endUT);
                if (stood < until)
                    return false;
            }
            return true;
        }

        // The samples of a ship round the root: where its recordings hold any.
        private static TourShipPlaces PlacesOf(List<Leg> ship, IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> windows,
            Func<string, TrajectoryMath.BoundaryFrame.BodyRotation?> rotations, ITourBodies bodies)
        {
            var covered = new List<KeyValuePair<double, double>>();
            var by = new List<Recording>();
            foreach (Leg leg in ship)
            {
                Recording rec = leg.Index >= 0 && leg.Index < committed.Count ? committed[leg.Index] : null;
                if (rec == null)
                    continue;
                // A stage that rides on a member has no window of its own.
                GhostPlaybackLogic.LoopUnit.MemberWindow window = windows.TryGetValue(leg.Index, out GhostPlaybackLogic.LoopUnit.MemberWindow drawn)
                    ? drawn : new GhostPlaybackLogic.LoopUnit.MemberWindow(double.NegativeInfinity, double.PositiveInfinity);
                foreach (TrackSection section in rec.TrackSections ?? new List<TrackSection>())
                {
                    List<TrajectoryPoint> samples = section.referenceFrame == ReferenceFrame.Relative ? section.bodyFixedFrames : section.frames;
                    if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint || samples == null || samples.Count == 0
                        || bodies.Find(samples[0].bodyName)?.Parent != null)
                        continue;
                    double from = Math.Max(Math.Max(section.startUT, samples[0].ut), Math.Max(leg.FromUT, window.StartUT));
                    double until = Math.Min(Math.Min(section.endUT, samples[samples.Count - 1].ut), Math.Min(leg.UntilUT, window.EndUT));
                    if (!(until > from))
                        continue;
                    covered.Add(new KeyValuePair<double, double>(from, until));
                    by.Add(rec);
                }
            }
            bool TryRead(double ut, out double readUT, out Vector3d place)
            {
                readUT = ut;
                place = Vector3d.zero;
                for (int i = 0; i < covered.Count; i++)
                    if (ut >= covered[i].Key && ut <= covered[i].Value
                        && StationMeetingPointMath.TryShipAt(by[i], ut, rotations, out StationMeetingPoint at) && bodies.Find(at.BodyName)?.Parent == null)
                    {
                        readUT = at.UT;
                        place = at.Inertial;
                        return true;
                    }
                return false;
            }
            return new TourShipPlaces(TryRead, covered);
        }

        private static double LastRoundTheRootUT(List<OrbitSegment> orbits, ITourBodies bodies)
        {
            double last = double.NegativeInfinity;
            foreach (OrbitSegment s in orbits)
            {
                TourBody body = bodies.Find(s.bodyName);
                if (body != null && body.Parent == null)
                    last = Math.Max(last, s.endUT);
            }
            return last;
        }
    }
}
