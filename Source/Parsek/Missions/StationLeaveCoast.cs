using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// The first coast after an undock, aimed for one launch so that it starts at the station where that one is now
    /// and joins the ship's own path at its end: <see cref="StationApproachCoast"/> run backwards. The station's orbit
    /// is a little stretched or tilted against the turned recording, so on its own path the ship would have to slide
    /// kilometres over in the few seconds it was recorded beside the station. Instead what was flown from the undock
    /// to that coast (the drift beside the station, a burn) moves along with the station. A flight that ends on that
    /// coast has no path left to join and flies on from the station as it is.
    ///
    /// Frame: the stored element frame about the UNTURNED planet, as the recording has it. A list of orbits that a
    /// launch already hands out turned is told by its first coast, and gets the aimed ones turned alike. Pure.
    /// </summary>
    internal sealed class StationLeaveCoast
    {
        // An orbit that is the recorded one turned, up to rounding.
        private const double SameShapeMeters = 5.0;
        private const double SameShapeMetersPerSecond = 0.05;
        private const double SameShapeRadians = 1e-4;
        // Pieces of one orbit differ by rounding alone, half a millimetre at most: then the first one counts.
        private const double AsGoodAMatch = 1e-4;
        // A launch that is aimed on this very coast already starts it where it was recorded.
        private const double SamePlaceMeters = 2000.0;

        // How close together the burns of the wider search are looked for: a twelfth of a lap, and at most 36 joins.
        private const double PlacesPerLap = 12.0, MostPlaces = 36.0;

        /// <summary>What a leave is solved from.</summary>
        internal struct LeaveAsk
        {
            internal Recording Ship;
            /// <summary>The orbits the launch flies without this.</summary>
            internal List<OrbitSegment> Orbits;
            internal BodyRotation Body;
            internal double LowestRadius;
            /// <summary>The stretch recorded beside the station, from the undock on.</summary>
            internal double StartUT, EndUT;
            /// <summary>The last recorded time the path may be joined at.</summary>
            internal double UntilUT;
            /// <summary>Whether nothing is flown after the ship's recording.</summary>
            internal bool EndsThere;
            /// <summary>The station now and as the recording had it, at recorded times.</summary>
            internal TwoBodyOrbit Now, Then;
            internal double OffsetSeconds;
            internal SpeedLimits Limits;
            /// <summary>Whether a ship that no coast brings back to its own path slides over to it.</summary>
            internal bool MaySlide;
            /// <summary>Whether a burn right after the undock is enough to look at: what the reach of a ship is judged by, about once a
            /// second beside a station that moves (<see cref="StationReach"/>).</summary>
            internal bool PlainSearchOnly;
        }

        // One aimed coast, of the recorded path.
        private struct LeaveLeg
        {
            internal double StartUT, EndUT;
            internal TwoBodyOrbit Orbit;
        }

        private readonly LeaveAsk ask;
        private readonly List<LeaveLeg> legs;
        private readonly long pathKey;

        internal double StartUT => ask.StartUT;
        internal double EndUT => ask.EndUT;
        internal double OffsetSeconds => ask.OffsetSeconds;
        /// <summary>Recorded time from which on the ship is on its own path again.</summary>
        internal double JoinUT { get; }
        internal double CostMetersPerSecond { get; }
        internal double GapMeters { get; }
        /// <summary>Whether the last coast goes on to the end of the drawn path, which nothing follows.</summary>
        internal bool FliesFree { get; }
        // Until when the ship slides over to its own path; not a number when a coast brings it there.
        private readonly double slidesUntilUT;

        /// <summary>The recorded dates between which it slides back; not a number when a coast brings it there.</summary>
        internal double SlidesFromUT => double.IsNaN(slidesUntilUT) ? double.NaN : ask.EndUT;
        internal double SlidesUntilUT => slidesUntilUT;

        private StationLeaveCoast(in LeaveAsk ask, List<LeaveLeg> legs, bool fliesFree, double cost, double slidesUntilUT = double.NaN)
        {
            this.ask = ask;
            this.legs = legs;
            this.slidesUntilUT = slidesUntilUT;
            FliesFree = fliesFree;
            JoinUT = double.IsNaN(slidesUntilUT) ? legs[legs.Count - 1].EndUT : slidesUntilUT;
            CostMetersPerSecond = cost;
            GapMeters = Shift(ask, ask.EndUT).magnitude;
            unchecked
            {
                long key = BitConverter.DoubleToInt64Bits(ask.OffsetSeconds);
                key = key * 1000003L ^ BitConverter.DoubleToInt64Bits(ask.Now.SemiMajorAxis);
                key = key * 1000003L ^ BitConverter.DoubleToInt64Bits(ask.Now.MeanAnomalyAtEpoch);
                pathKey = key * 1000003L ^ BitConverter.DoubleToInt64Bits(JoinUT);
            }
        }

        // How far the station stands from its recorded place when the ship is drawn at recorded time ut.
        private static Vector3d Shift(in LeaveAsk ask, double ut) => ask.Now.GetPositionAtUT(ut) - ask.Then.GetPositionAtUT(ut);

        private static Vector3d ShiftRate(in LeaveAsk ask, double ut) => Shift(ask, ut + 0.5) - Shift(ask, ut - 0.5);

        // A place of the ship's own path then, moved with the station or as far as the ship has not slid back yet.
        private static Vector3d Moved(in LeaveAsk ask, double slidesUntilUT, Vector3d place, double ut)
            => double.IsNaN(slidesUntilUT) ? place + Shift(ask, ut)
                : StationApproachCoast.SlidOver(place, ask.Then.GetPositionAtUT(ut), ask.Now.GetPositionAtUT(ut),
                    1.0 - StationApproachCoast.Eased((ut - ask.EndUT) / (slidesUntilUT - ask.EndUT)));

        /// <summary>The leave of <paramref name="ask"/>, or null with <paramref name="reason"/>.</summary>
        internal static StationLeaveCoast TrySolve(in LeaveAsk ask, out string reason)
        {
            reason = null;
            double gap = Shift(ask, ask.EndUT).magnitude;
            if (!(gap > StationApproachCoast.SmallestGapMeters))
                return Refuse("the station stands where it was recorded", out reason);
            double mu = ask.Body.GravParameter;
            List<ShipCoast> recorded =
                ShipCoast.ReadCoasts(ask.Ship.OrbitSegments, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            List<ShipCoast> coasts =
                ShipCoast.ReadCoasts(ask.Orbits, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            if (recorded.Count == 0 || coasts.Count == 0)
                return Refuse("no coast after the undock", out reason);
            if (!TryTurnBetween(ask, recorded[0], coasts[0], out TrajectoryMath.AxisTurn turn, out bool ofLaterPiece))
                return Refuse("the first coast is not the recorded one", out reason);
            TrajectoryMath.AxisTurn back = turn.Inverse();
            // Drawn on a later piece of the coast: only the first one starts where the ship left the station.
            TwoBodyOrbit? leaves = ofLaterPiece ? recorded[0].First : (TwoBodyOrbit?)null;

            List<LeaveLeg> best = null;
            double cost = double.NaN;
            bool free = false;
            for (int last = 0; last < coasts.Count && last < StationApproachCoast.MostCoasts; last++)
            {
                bool ends = ask.EndsThere && last == coasts.Count - 1 && coasts[last].EndUT >= ask.Ship.EndUT - 1.0;
                for (int k = StationApproachCoast.StartsPerCoast; k >= 1; k--)
                {
                    double end = coasts[last].StartUT
                        + (coasts[last].EndUT - coasts[last].StartUT) * k / StationApproachCoast.StartsPerCoast;
                    if (!ends && end - coasts[last].StartUT < StationApproachCoast.ShortestCoastSeconds)
                        break;
                    if (TrySolveTo(ask, coasts, back, leaves, last, end, ends, out List<LeaveLeg> legs, out double costs) && !(costs >= cost))
                    {
                        best = legs;
                        cost = costs;
                        free = ends;
                    }
                    if (ends)
                        break;
                }
                if (cost <= StationApproachCoast.CheapMetersPerSecond)
                    break;
            }
            if (best == null && !ask.PlainSearchOnly)
                best = SearchBurnTimes(ask, coasts, back, leaves, out cost);
            if (best != null)
                return new StationLeaveCoast(ask, best, free, cost);
            if (!ask.MaySlide)
                return Refuse("no coast joins the ship's own path", out reason);
            return TrySlide(ask, back, gap, out StationLeaveCoast slide, out string why) ? slide
                : Refuse("no coast joins the ship's own path, and it does not slide over to it: " + why, out reason);
        }

        // Keeps the ship on its own path, moved with the station it leaves, and moves it back within minutes.
        private static bool TrySlide(in LeaveAsk ask, in TrajectoryMath.AxisTurn back, double gap, out StationLeaveCoast slide, out string why)
        {
            slide = null;
            why = "something leaves it, or it waits, too soon";
            double until = Math.Min(ask.UntilUT, ask.EndUT + StationApproachCoast.SlideSecondsFor(gap));
            if (!(until - ask.EndUT >= StationApproachCoast.ShortestCoastSeconds))
                return false;
            LeaveAsk of = ask;
            TrajectoryMath.AxisTurn turn = back;
            List<OrbitSegment> arcs = StationApproachCoast.SlideArcs(
                ask.Orbits, ask.EndUT, until, ask.Body.BodyName, ask.Body.GravParameter,
                (place, ut) => Moved(of, until, turn.Rotate(place), ut));
            why = "no arcs between its places";
            if (arcs == null)
                return false;
            var legs = new List<LeaveLeg>();
            foreach (OrbitSegment arc in arcs)
            {
                if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(arc, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                    return false;
                legs.Add(new LeaveLeg { StartUT = arc.startUT, EndUT = arc.endUT, Orbit = orbit });
            }
            slide = new StationLeaveCoast(ask, legs, false, StationApproachCoast.SlideSpeed(gap, until - ask.EndUT), until);
            return true;
        }

        // A station on a stretched orbit that the launch meets at another place of it leaves the ship an orbit stretched another
        // way. Turning it costs least where the two orbits come close, so the ship may stay on the station's orbit for a part
        // of a lap first, and the join is looked for at more places. Asked only when the plain search finds nothing, so a leave
        // that has a coast keeps it.
        private static List<LeaveLeg> SearchBurnTimes(
            in LeaveAsk ask, List<ShipCoast> coasts, in TrajectoryMath.AxisTurn back, TwoBodyOrbit? leaves, out double cost)
        {
            cost = double.NaN;
            List<LeaveLeg> best = null;
            for (int last = 0; last < coasts.Count && last < StationApproachCoast.MostCoasts && best == null; last++)
            {
                ShipCoast coast = coasts[last];
                double length = coast.EndUT - coast.StartUT, lap = coast.First.IsElliptic ? coast.First.Period : length;
                double step = Math.Max(lap / PlacesPerLap, length / MostPlaces);
                for (double burn = 0.0; burn < Math.Min(lap, length); burn += step)
                    for (double end = coast.EndUT; end - coast.StartUT - burn >= Math.Max(step, StationApproachCoast.ShortestCoastSeconds); end -= step)
                        if (TrySolveTo(ask, coasts, back, leaves, last, end, false, out List<LeaveLeg> legs, out double costs, burn) && !(costs >= cost))
                        {
                            best = legs;
                            cost = costs;
                        }
            }
            return best;
        }

        private static StationLeaveCoast Refuse(string why, out string reason)
        {
            reason = why;
            return null;
        }

        private static bool TrySolveTo(
            in LeaveAsk ask, List<ShipCoast> coasts, in TrajectoryMath.AxisTurn back, TwoBodyOrbit? leaves, int last,
            double endUT, bool free, out List<LeaveLeg> legs, out double costs, double burnAfterSeconds = 0.0)
        {
            legs = new List<LeaveLeg>();
            costs = 0.0;
            double mu = ask.Body.GravParameter;
            for (int i = 0; i <= last; i++)
            {
                ShipCoast coast = coasts[i];
                double start = coast.StartUT, end = i == last ? endUT : coast.EndUT;
                coast.First.GetStateAtUT(start, out Vector3d p0, out Vector3d v0);
                p0 = back.Rotate(p0);
                v0 = back.Rotate(v0);
                if (i == 0 && leaves.HasValue)
                    leaves.Value.GetStateAtUT(start, out p0, out v0);
                p0 += Shift(ask, start);
                v0 += ShiftRate(ask, start);
                TwoBodyOrbit orbit;
                if (i == last && burnAfterSeconds > 0.0)
                {
                    if (!TwoBodyOrbit.TryCreate(p0, v0, mu, start, out orbit)
                        || !StationApproachCoast.StaysUp(coast.First, orbit, start, start + burnAfterSeconds, ask.LowestRadius))
                        return false;
                    legs.Add(new LeaveLeg { StartUT = start, EndUT = start + burnAfterSeconds, Orbit = orbit });
                    start += burnAfterSeconds;
                    orbit.GetStateAtUT(start, out p0, out v0);
                }
                if (i == last && free)
                {
                    if (!TwoBodyOrbit.TryCreate(p0, v0, mu, start, out orbit))
                        return false;
                }
                else
                {
                    (i == last && end < coast.EndUT ? coast.First : coast.Last).GetStateAtUT(end, out Vector3d p1, out Vector3d v1);
                    p1 = back.Rotate(p1);
                    v1 = back.Rotate(v1);
                    if (i < last)
                    {
                        p1 += Shift(ask, end);
                        v1 += ShiftRate(ask, end);
                    }
                    if (!ShipCoast.TryAim(p0, v0, start, p1, end, mu, ask.Limits.Aiming, out orbit))
                        return false;
                    orbit.GetStateAtUT(start, out _, out Vector3d from);
                    orbit.GetStateAtUT(end, out _, out Vector3d to);
                    costs += (from - v0).magnitude + (to - v1).magnitude;
                }
                // One that flies on goes round as often as it likes.
                double seen = i == last && free && orbit.IsElliptic ? Math.Max(end, start + orbit.Period) : end;
                if (!(costs <= ask.Limits.Aiming)
                    || !StationApproachCoast.StaysUp(coast.First, orbit, start, seen, ask.LowestRadius))
                    return false;
                legs.Add(new LeaveLeg { StartUT = start, EndUT = end, Orbit = orbit });
            }
            return legs.Count > 0;
        }

        // The turn a list of orbits has against the recorded one, read off the coast both start with. A joined coast is
        // drawn on the piece flown longest (TrajectoryMath.CoalesceSameOrbitFragments), which need not be the first.
        private static bool TryTurnBetween(
            in LeaveAsk ask, in ShipCoast recorded, in ShipCoast drawn, out TrajectoryMath.AxisTurn turn, out bool ofLaterPiece)
        {
            turn = NoTurn;
            ofLaterPiece = false;
            double at = Math.Max(recorded.StartUT, drawn.StartUT);
            if (!(at < Math.Min(recorded.EndUT, drawn.EndUT)))
                return false;
            recorded.First.GetStateAtUT(at, out Vector3d p, out Vector3d v);
            drawn.First.GetStateAtUT(at, out Vector3d q, out Vector3d w);
            double best = Mismatch(p, v, q, w);
            Vector3d from = p, going = v;
            foreach (OrbitSegment piece in ask.Ship.OrbitSegments)
                if (piece.startUT < recorded.EndUT && piece.endUT > recorded.StartUT
                    && string.Equals(piece.bodyName, ask.Body.BodyName, StringComparison.Ordinal)
                    && TwoBodyOrbit.TryCreateFromSegmentStoredFrame(piece, ask.Body.GravParameter, out TwoBodyOrbit orbit))
                {
                    orbit.GetStateAtUT(at, out Vector3d r, out Vector3d s);
                    double miss = Mismatch(r, s, q, w);
                    if (!(miss < best - AsGoodAMatch))
                        continue;
                    best = miss;
                    from = r;
                    going = s;
                    ofLaterPiece = true;
                }
            if (!(best < 1.0))
                return (p - q).magnitude < SamePlaceMeters;
            if (!IsSamePlace(from, going, q, w))
                turn = TrajectoryMath.AxisTurn.Onto(from, going, q, w);
            return true;
        }

        // How far q, w is from being p, v turned, as a part of what is allowed; 1 where it is not. A piece a metre higher
        // is within the limits too, but turned onto it the ship would start as far ahead or behind as its laps left it.
        private static double Mismatch(Vector3d p, Vector3d v, Vector3d q, Vector3d w)
        {
            double miss = Math.Max(Math.Abs(p.magnitude - q.magnitude) / SameShapeMeters, Math.Abs(v.magnitude - w.magnitude) / SameShapeMetersPerSecond);
            if (!IsSamePlace(p, v, q, w))
                miss = Math.Max(miss, Math.Abs(Vector3d.Dot(p, v) - Vector3d.Dot(q, w)) / (SameShapeRadians * p.magnitude * v.magnitude));
            return miss < 1.0 ? miss : 1.0;
        }

        private static bool IsSamePlace(Vector3d p, Vector3d v, Vector3d q, Vector3d w)
            => (p - q).magnitude < SameShapeMeters && (v - w).magnitude < SameShapeMetersPerSecond;

        private static readonly TrajectoryMath.AxisTurn NoTurn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), 0.0);

        // ------------------------------------------------------------------ what the launch draws

        // One answer per list, so that every reader of a frame gets the same object.
        private readonly List<KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>> orbitsMade =
            new List<KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>>();
        private const int ListsKept = 6;

        /// <summary><paramref name="drawn"/>, the orbits a launch flies (turned or not), with the aimed coasts in them; the
        /// list itself when it does not fly the coast they start with, or has them already.</summary>
        internal List<OrbitSegment> OrbitsOf(List<OrbitSegment> drawn)
        {
            if (drawn == null || drawn.Count == 0)
                return drawn;
            foreach (KeyValuePair<List<OrbitSegment>, List<OrbitSegment>> made in orbitsMade)
                if (ReferenceEquals(made.Key, drawn) || ReferenceEquals(made.Value, drawn))
                    return made.Value;
            List<OrbitSegment> now = drawn;
            if (TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn))
            {
                now = AimedCoast.Replace(drawn, AimedOrbits(turn, drawn), ask.EndUT, double.PositiveInfinity);
                DrawnTail tail = DrawnTail.In(drawn);
                if (tail != null)
                    DrawnTail.Name(now, tail);
            }
            if (orbitsMade.Count >= ListsKept)
                orbitsMade.RemoveAt(0);
            orbitsMade.Add(new KeyValuePair<List<OrbitSegment>, List<OrbitSegment>>(drawn, now));
            return now;
        }

        private bool TryTurnOf(List<OrbitSegment> drawn, out TrajectoryMath.AxisTurn turn)
        {
            turn = NoTurn;
            double mu = ask.Body.GravParameter;
            List<ShipCoast> theirs =
                ShipCoast.ReadCoasts(drawn, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            List<ShipCoast> own =
                ShipCoast.ReadCoasts(ask.Ship.OrbitSegments, ask.Body.BodyName, mu, ask.EndUT, ask.UntilUT);
            return theirs.Count > 0 && own.Count > 0 && TryTurnBetween(ask, own[0], theirs[0], out turn, out _);
        }

        // The aimed coasts as segments of a path turned by turn; the last one to the end of the drawn list when it flies free.
        private List<OrbitSegment> AimedOrbits(in TrajectoryMath.AxisTurn turn, List<OrbitSegment> drawn)
        {
            var orbits = new List<OrbitSegment>(legs.Count);
            for (int i = 0; i < legs.Count; i++)
            {
                double end = legs[i].EndUT;
                if (FliesFree && i == legs.Count - 1 && drawn != null)
                    foreach (OrbitSegment s in drawn)
                    {
                        if (!(s.endUT > end))
                            continue;
                        if (s.startUT > end + 1.0 || !string.Equals(s.bodyName, ask.Body.BodyName, StringComparison.Ordinal))
                            break;
                        end = s.endUT;
                    }
                orbits.Add(turn.Turn(BallisticExtrapolator.CreateSegmentStoredFrame(
                    legs[i].Orbit, ask.Body.BodyName, legs[i].StartUT, end)));
            }
            return orbits;
        }

        private List<OrbitSegment> with, withCoasts;

        /// <summary>The aimed coasts of the list <see cref="OrbitsOf"/> gives for <paramref name="drawn"/>, behind
        /// <paramref name="others"/>, those aimed for another reason (null for none).</summary>
        internal List<OrbitSegment> CoastsWith(List<OrbitSegment> others, List<OrbitSegment> drawn)
        {
            if (withCoasts == null || !ReferenceEquals(with, others))
            {
                TryTurnOf(drawn, out TrajectoryMath.AxisTurn turn);
                withCoasts = new List<OrbitSegment>(others ?? new List<OrbitSegment>());
                withCoasts.AddRange(AimedOrbits(turn, drawn));
                with = others;
            }
            return withCoasts;
        }

        /// <summary>Names the aimed coasts for a cache of what is made from them.</summary>
        internal ulong Digest => unchecked((ulong)pathKey) | 1UL;

        private IPlaybackTrajectory trajectoryOf, trajectory;

        /// <summary><paramref name="flown"/>, the ship's recording as a launch flies it without this, or itself.</summary>
        internal IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory flown)
        {
            if (flown == null)
                return null;
            if (!ReferenceEquals(flown, trajectoryOf) && !ReferenceEquals(flown, trajectory))
            {
                trajectory = Make(flown);
                trajectoryOf = flown;
            }
            return trajectory;
        }

        private IPlaybackTrajectory Make(IPlaybackTrajectory flown)
        {
            List<OrbitSegment> orbits = OrbitsOf(flown.OrbitSegments);
            if (ReferenceEquals(orbits, flown.OrbitSegments))
                return flown;
            // The launch side is drawn from the recording inside it.
            if (flown is Reaim.ReaimedTrajectory window)
                return window.WithLeave(Make(window.Inner), orbits);
            Place(flown.TrackSections, flown.Points, flown.OrbitSegments, out List<TrackSection> sections, out List<TrajectoryPoint> points);
            return new Reaim.ReaimedPieceTrajectory(flown, new Reaim.OrbitArrivalTurn.TurnedPieceSurface
            {
                Segments = orbits, Sections = sections, Points = points, TerminalTurn = NoTurn,
            }, 0.0, Reaim.ReaimedPieceTrajectory.TurnedConicBodiesOf(flown))
            {
                CoastBridges = CoastBridgePlayback.Bridges(flown), WithoutLeave = flown, LeftOn = OrbitAcrossShortHole.LeftOnOf(flown),
            };
        }

        /// <summary>What <see cref="TrajectoryOf"/> was made from; any other trajectory as it is.</summary>
        internal static IPlaybackTrajectory Without(IPlaybackTrajectory drawn)
            => drawn is Reaim.ReaimedTrajectory window ? window.WithoutLeave ?? drawn
                : drawn is Reaim.ReaimedPieceTrajectory piece ? piece.WithoutLeave ?? drawn : drawn;

        private readonly UnrecordedCoastBridgeCache bridges = new UnrecordedCoastBridgeCache();
        private object viewSectionsOf, viewPointsOf;
        private List<TrackSection> viewSections;
        private List<TrajectoryPoint> viewPoints;

        /// <summary><paramref name="flown"/>, the map's view of <paramref name="recorded"/> on a launch, with this.</summary>
        internal Recording ViewOf(Recording recorded, Recording flown)
        {
            List<OrbitSegment> orbits = OrbitsOf(flown.OrbitSegments);
            if (ReferenceEquals(orbits, flown.OrbitSegments))
                return flown;
            if (!ReferenceEquals(viewSectionsOf, flown.TrackSections) || !ReferenceEquals(viewPointsOf, flown.Points))
            {
                Place(flown.TrackSections, flown.Points, flown.OrbitSegments, out viewSections, out viewPoints);
                viewSectionsOf = flown.TrackSections;
                viewPointsOf = flown.Points;
            }
            return recorded.CreateReadViewWithPath(viewPoints ?? flown.Points, orbits, viewSections ?? flown.TrackSections, bridges,
                unchecked(flown.ViewPathKey * 1000003L ^ pathKey) | 1L, flown.ViewLeftOn);
        }

        // ------------------------------------------------------------------ the samples

        private void Place(
            List<TrackSection> flown, List<TrajectoryPoint> flat, List<OrbitSegment> orbits,
            out List<TrackSection> sections, out List<TrajectoryPoint> points)
        {
            TrajectoryMath.AxisTurn samples = SampleTurnOf(flown);
            TryTurnOf(orbits, out TrajectoryMath.AxisTurn turn);
            sections = null;
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrackSection s = flown[i];
                if (s.endUT < ask.StartUT || s.startUT > JoinUT)
                    continue;
                if (s.referenceFrame == ReferenceFrame.Relative)
                    s.bodyFixedFrames = Place(s.bodyFixedFrames, null, samples) ?? s.bodyFixedFrames;
                else
                {
                    s.frames = Place(s.frames, null, samples) ?? s.frames;
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint && s.checkpoints != null)
                        s.checkpoints = AimedCoast.Replace(s.checkpoints, AimedOrbits(turn, null), s.startUT, s.endUT);
                }
                sections = sections ?? new List<TrackSection>(flown);
                sections[i] = s;
            }
            points = Place(flat, flown, samples);
        }

        private TrajectoryMath.AxisTurn SampleTurnOf(List<TrackSection> flown)
            => SampleTurnBetween(ask.Ship.TrackSections, flown, ask.StartUT, ask.EndUT, ask.Body);

        /// <summary>The turn a launch hands out the samples of a recording with, between the two times: read off two of them
        /// that the recording, <paramref name="own"/>, has too.</summary>
        internal static TrajectoryMath.AxisTurn SampleTurnBetween(
            List<TrackSection> own, List<TrackSection> flown, double startUT, double endUT, in BodyRotation body)
        {
            if (flown == null || own == null || ReferenceEquals(flown, own) || flown.Count != own.Count)
                return NoTurn;
            for (int k = 0; k < own.Count; k++)
            {
                List<TrajectoryPoint> was = SamplesOf(own[k]), now = SamplesOf(flown[k]);
                if (was == null || now == null || ReferenceEquals(was, now) || was.Count != now.Count || was.Count < 2
                    || own[k].endUT < startUT || own[k].startUT > endUT)
                    continue;
                Vector3d a = Lift(was[0], body), b = Lift(was[was.Count - 1], body);
                Vector3d c = Lift(now[0], body), d = Lift(now[now.Count - 1], body);
                if ((a - c).magnitude < SameShapeMeters && (b - d).magnitude < SameShapeMeters)
                    return NoTurn;
                return TrajectoryMath.AxisTurn.Onto(a, b - a, c, d - c);
            }
            return NoTurn;
        }

        private static List<TrajectoryPoint> SamplesOf(TrackSection s)
            => s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames
                : s.referenceFrame == ReferenceFrame.Absolute ? s.frames : null;

        private static Vector3d Lift(TrajectoryPoint p, in BodyRotation body) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
            p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, p.ut), p.altitude, body.Radius);

        private List<TrajectoryPoint> Place(
            List<TrajectoryPoint> flown, List<TrackSection> flatSections, in TrajectoryMath.AxisTurn turn)
        {
            List<TrajectoryPoint> result = null;
            for (int i = 0; flown != null && i < flown.Count; i++)
            {
                TrajectoryPoint p = flown[i];
                // A flat sample can hold metres beside the anchor, not a place.
                if (!(p.ut >= ask.StartUT) || !(p.ut <= JoinUT + TrajectoryMath.EdgeHoleSeconds)
                    || !string.Equals(p.bodyName, ask.Body.BodyName, StringComparison.Ordinal)
                    || FlatPointFrameDispatch.Classify(flatSections, p, out _) != FlatPointFrame.BodyFixed
                    || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                        PlaceAt(p, turn), ask.Body, p.ut, out double lat, out double lon, out double alt))
                    continue;
                p.latitude = lat;
                p.longitude = lon;
                p.altitude = alt;
                result = result ?? new List<TrajectoryPoint>(flown);
                result[i] = p;
            }
            return result;
        }

        // On an aimed coast, else beside the station or on a burn that moves along with it.
        private Vector3d PlaceAt(TrajectoryPoint p, in TrajectoryMath.AxisTurn turn)
        {
            foreach (LeaveLeg leg in legs)
                if (p.ut >= leg.StartUT - TrajectoryMath.EdgeHoleSeconds && p.ut <= leg.EndUT + TrajectoryMath.EdgeHoleSeconds)
                    return turn.Rotate(leg.Orbit.GetPositionAtUT(p.ut));
            return turn.Rotate(Moved(ask, slidesUntilUT, turn.Inverse().Rotate(Lift(p, ask.Body)), p.ut));
        }

        /// <summary>How a sample of recorded time <paramref name="ut"/> is moved, before the turn of the launch: onto an aimed
        /// coast, or with the station from where it was recorded (<paramref name="stationThen"/>). False for one that stays. Pure.</summary>
        internal bool TryTellMove(double ut, out OrbitSegment? coast, out OrbitSegment stationThen)
        {
            coast = null;
            stationThen = BallisticExtrapolator.CreateSegmentStoredFrame(ask.Then, ask.Body.BodyName, ask.StartUT, JoinUT);
            if (!(ut >= ask.StartUT) || !(ut <= JoinUT + TrajectoryMath.EdgeHoleSeconds))
                return false;
            foreach (LeaveLeg leg in legs)
                if (!coast.HasValue && ut >= leg.StartUT - TrajectoryMath.EdgeHoleSeconds && ut <= leg.EndUT + TrajectoryMath.EdgeHoleSeconds)
                    coast = BallisticExtrapolator.CreateSegmentStoredFrame(leg.Orbit, ask.Body.BodyName, leg.StartUT, leg.EndUT);
            return true;
        }

        /// <summary>The recorded dates at which the way it is moved changes.</summary>
        internal IEnumerable<double> Changes()
        {
            yield return ask.StartUT;
            yield return ask.EndUT;
            yield return JoinUT;
            foreach (LeaveLeg leg in legs)
            {
                yield return leg.StartUT;
                yield return leg.EndUT;
            }
        }

        internal string Describe()
        {
            var ic = CultureInfo.InvariantCulture;
            if (!double.IsNaN(slidesUntilUT))
                return "no coast joins its own path, slides over to it until ut=" + slidesUntilUT.ToString("F1", ic)
                    + ", " + CostMetersPerSecond.ToString("F1", ic) + "m/s at most";
            return (FliesFree ? "flies on beside it, nothing follows" : "joins its own path at ut=" + JoinUT.ToString("F1", ic))
                + " after " + legs.Count.ToString(ic) + " coast(s), " + CostMetersPerSecond.ToString("F1", ic) + "m/s";
        }
    }
}
