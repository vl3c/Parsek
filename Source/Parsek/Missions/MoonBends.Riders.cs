using System;
using System.Collections.Generic;
using System.Globalization;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    // A ship that lets another one go (a stage, a probe) near the edge of the moon's space, on its way there or back. The two have
    // to part where they did, so the ship could be aimed only on the short way between the parting and the edge, which is too short
    // to turn it. Instead both fly the new coast: the ship is aimed as if it were alone, and the other one leaves it there as
    // recorded, at the same instant, place and speed against the ship, and goes on from there.
    internal sealed partial class MoonBends
    {
        /// <summary>A ship that begins beside another one on its way and only coasts from there on. What it flew right after the
        /// parting is known against the other ship; from <see cref="FromUT"/> on it has an orbit of its own.</summary>
        internal sealed class Rider
        {
            public uint Ship, Carrier;
            public double PartsUT;
            /// <summary>Where its own orbit begins, or its record ends when it has none.</summary>
            public double FromUT;
            /// <summary>When it ends, or passes the moon's edge.</summary>
            public double UntilUT;
            public bool PassesTheEdge;
            /// <summary>It does nothing more than coast to here: then it burns, comes into the air or passes into another
            /// space.</summary>
            public double CoastsUntilUT;
            /// <summary>Its record ends while it coasts.</summary>
            public bool EndsInFlight;
            /// <summary>Of a rider with an orbit: that orbit, and where it was against the other ship at <see cref="FromUT"/>.</summary>
            public OrbitSegment? Coast;
            public MoonBend.Parting Parting;
            /// <summary>The other ship's coast that is aimed again and on which they part; null when they part elsewhere.</summary>
            public MoonBend On;
            /// <summary>The recorded samples of the other ship from the parting to <see cref="FromUT"/>, and its orbits there.</summary>
            public readonly List<TrajectoryPoint> CarrierSamples = new List<TrajectoryPoint>();
            public readonly List<TwoBodyOrbit> CarrierOrbits = new List<TwoBodyOrbit>();
            public readonly List<KeyValuePair<double, double>> CarrierOrbitSpans = new List<KeyValuePair<double, double>>();

            /// <summary>Whether a sample of that time is still placed against the other ship. One of a section recorded beside that
            /// ship is to the section's end; any other goes onto its own orbit from the hole before it on (<see cref="AimedCoast"/>).</summary>
            internal bool IsBefore(double ut, bool inASectionBesideIt) => ut >= PartsUT - SameInstantSeconds
                && (inASectionBesideIt ? ut <= FromUT + SameInstantSeconds : Coast.HasValue ? ut < FromUT - TrajectoryMath.EdgeHoleSeconds : ut <= FromUT);

            /// <summary>Where the other ship was, about the planet in the stored frame. False between its samples when they are too
            /// far apart to say.</summary>
            internal bool TryCarrierAt(double ut, in BodyRotation planet, out Vector3d position)
            {
                for (int i = 0; i < CarrierOrbits.Count; i++)
                    if (ut >= CarrierOrbitSpans[i].Key && ut <= CarrierOrbitSpans[i].Value)
                    {
                        position = CarrierOrbits[i].GetPositionAtUT(ut);
                        return true;
                    }
                position = default;
                int after = CarrierSamples.FindIndex(p => p.ut >= ut);
                if (after < 0 || (after == 0 && CarrierSamples[0].ut > ut + SameInstantSeconds))
                {
                    int last = CarrierSamples.Count - 1;
                    if (after == 0 || last < 0 || ut > CarrierSamples[last].ut + SameInstantSeconds)
                        return false;
                    after = last;
                }
                TrajectoryPoint b = CarrierSamples[after], a = CarrierSamples[Math.Max(0, after - 1)];
                if (after == 0 && CarrierSamples.Count > 1)
                    b = CarrierSamples[1];
                if (!(b.ut > a.ut))
                    return false;
                if (b.ut - a.ut > MaxSampleGapSeconds)
                    return false;
                Vector3d from = StoredFrame(a, planet), to = StoredFrame(b, planet);
                position = from + (ut - a.ut) / (b.ut - a.ut) * (to - from);
                return true;
            }

            // How far the orbit told for the other ship may be from where that ship is.
            private const double SamePlaceMeters = 0.1;

            /// <summary>The orbit the other ship is on now at <paramref name="ut"/>, on its new coast <paramref name="carrier"/>, and
            /// the one it was on as it was recorded, both read at the recorded dates. False where no orbit of it was recorded. Pure.</summary>
            internal bool TryTellCarrier(in MoonBend.Aim carrier, double ut, in BodyRotation planet, out OrbitSegment now, out OrbitSegment then)
            {
                now = then = default;
                int at = CarrierOrbitSpans.FindIndex(s => ut >= s.Key && ut <= s.Value);
                // The same orbit at every date of the span, so that they are one stretch.
                double from = at < 0 ? ut : Math.Max(PartsUT, CarrierOrbitSpans[at].Key);
                if (at < 0 || !On.TryStateOn(carrier, from, out Vector3d position, out Vector3d velocity)
                    || !TwoBodyOrbit.TryCreate(position, velocity, planet.GravParameter, from, out TwoBodyOrbit orbit)
                    || !On.TryStateOn(carrier, ut, out Vector3d there, out _) || !((orbit.GetPositionAtUT(ut) - there).magnitude <= SamePlaceMeters))
                    return false;
                now = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, planet.BodyName, from, FromUT);
                then = BallisticExtrapolator.CreateSegmentStoredFrame(CarrierOrbits[at], planet.BodyName, from, FromUT);
                return true;
            }

            /// <summary>Its samples from the instant it was let go until it is on an orbit of its own: as far from the other ship as
            /// recorded, wherever that one is on its new coast <paramref name="carrier"/>. Not those that are metres beside a ship,
            /// which go where it is. The list itself when none is moved. Pure.</summary>
            internal List<TrajectoryPoint> BesideTheCarrier(
                List<TrajectoryPoint> samples, List<TrackSection> flatIn, in MoonBend.Aim carrier, in BodyRotation planet, bool besideAShip = false)
            {
                List<TrajectoryPoint> result = null;
                for (int i = 0; samples != null && i < samples.Count; i++)
                {
                    TrajectoryPoint p = samples[i];
                    if (!IsBefore(p.ut, besideAShip) || !(p.ut <= On.EndUT)
                        || (flatIn != null && FlatPointFrameDispatch.Classify(flatIn, p, out _) != FlatPointFrame.BodyFixed)
                        || !TryCarrierAt(p.ut, planet, out Vector3d was) || !On.TryStateOn(carrier, p.ut, out Vector3d now, out _)
                        || !TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                            StoredFrame(p, planet) + (now - was), planet, p.ut, out double lat, out double lon, out double alt))
                        continue;
                    p.latitude = lat;
                    p.longitude = lon;
                    p.altitude = alt;
                    (result = result ?? new List<TrajectoryPoint>(samples))[i] = p;
                }
                return result ?? samples;
            }

            /// <summary>The same for its sections.</summary>
            internal List<TrackSection> BesideTheCarrier(List<TrackSection> sections, in MoonBend.Aim carrier, in BodyRotation planet)
            {
                List<TrackSection> result = null;
                for (int i = 0; sections != null && i < sections.Count; i++)
                {
                    TrackSection s = sections[i];
                    if (s.referenceFrame == ReferenceFrame.Relative)
                        s.bodyFixedFrames = BesideTheCarrier(s.bodyFixedFrames, null, carrier, planet, besideAShip: true);
                    else
                        s.frames = BesideTheCarrier(s.frames, null, carrier, planet);
                    if (!ReferenceEquals(s.frames, sections[i].frames) || !ReferenceEquals(s.bodyFixedFrames, sections[i].bodyFixedFrames))
                        (result = result ?? new List<TrackSection>(sections))[i] = s;
                }
                return result ?? sections;
            }
        }

        // Two samples of a coasting ship this close say where it was between them to a metre or two.
        private const double MaxSampleGapSeconds = 10.0;

        private readonly List<Rider> riders = new List<Rider>();

        /// <summary>The ships that part from another one on a coast that is aimed again.</summary>
        internal IReadOnlyList<Rider> Riders => riders;

        internal static Vector3d StoredFrame(in TrajectoryPoint p, in BodyRotation planet)
            => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                p.latitude, p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(planet, p.ut) % 360.0, p.altitude, planet.Radius);

        // Every ship of the flight that could ride along, by itself.
        private static Dictionary<uint, Rider> FindRiders(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, Dictionary<uint, List<ShipOrbit>> orbits,
            Dictionary<uint, List<KeyValuePair<double, double>>> flown, in Ways ways)
        {
            var found = new Dictionary<uint, Rider>();
            foreach (uint ship in flown.Keys)
                if (TryReadRider(trip, pieces, orbits, flown, ship, ways, out Rider rider))
                    found[ship] = rider;
            return found;
        }

        private static bool TryReadRider(
            in MoonTrip trip, IReadOnlyList<MoonTrip.Piece> pieces, Dictionary<uint, List<ShipOrbit>> orbits,
            Dictionary<uint, List<KeyValuePair<double, double>>> flown, uint ship, in Ways ways, out Rider rider)
        {
            rider = null;
            string planetName = trip.PlanetName;
            Recording first = null, last = null;
            foreach (MoonTrip.Piece piece in pieces)
                if (piece.Recording != null && piece.Recording.VesselPersistentId == ship)
                {
                    first = first == null || piece.Recording.StartUT < first.StartUT ? piece.Recording : first;
                    last = last == null || piece.Recording.EndUT > last.EndUT ? piece.Recording : last;
                }
            // One that meets a ship again has to be there on time.
            if (first == null || last.TerminalStateValue == TerminalState.Docked || last.TerminalStateValue == TerminalState.Boarded)
                return false;
            double parts = first.StartUT, end = last.EndUT;
            if (!TryFindCarrier(pieces, orbits, flown, first, parts, ways, out uint carrier))
                return false;
            double edge = double.NaN;
            foreach (MoonTrip.Crossing c in trip.ShipCrossings)
                if (c.Ship == ship && c.UT > parts && !(c.UT >= edge))
                    edge = c.UT;
            var read = new Rider { Ship = ship, Carrier = carrier, PartsUT = parts, FromUT = end, UntilUT = end, CoastsUntilUT = double.PositiveInfinity };
            if (edge <= end)
            {
                read.UntilUT = edge;
                read.PassesTheEdge = true;
            }
            bool mayStopCoasting = ways.RidersComeDown && !read.PassesTheEdge;
            if (!TryReadCoast(orbits[ship], read, mayStopCoasting) || (read.PassesTheEdge && !read.Coast.HasValue))
                return false;
            // A fall to the ground, or to its end at the planet, has to come down where it was recorded.
            read.EndsInFlight = !read.PassesTheEdge && (last.TerminalStateValue == null
                || last.TerminalStateValue == TerminalState.Orbiting || last.TerminalStateValue == TerminalState.SubOrbital);
            // On the way to the moon it holds the ship to its path until they part: the burn that aims it comes after that.
            if (!read.PassesTheEdge && !read.EndsInFlight && ComesToTheMoonAfter(trip, carrier, parts))
                return false;
            if (!TryReadTheCarrier(pieces, orbits[carrier], read, planetName, mayStopCoasting))
                return false;
            if (read.Coast.HasValue)
            {
                if (!TryCoastAt(pieces, carrier, orbits[carrier], read.FromUT, out Vector3d at, out Vector3d moves)
                    || !TryCoastAt(pieces, ship, orbits[ship], read.FromUT, out Vector3d own, out Vector3d ownMoves)
                    || !((own - at).magnitude <= TogetherMeters))
                    return false;
                read.Parting = new MoonBend.Parting(read.FromUT, own - at, ownMoves - moves);
            }
            if (!KnowsWhereItWas(pieces, read, planetName, ways.Planet))
                return false;
            rider = read;
            return true;
        }

        private static bool ComesToTheMoonAfter(in MoonTrip trip, uint ship, double ut)
        {
            MoonTrip.Crossing? next = null;
            foreach (MoonTrip.Crossing c in trip.ShipCrossings)
                if (c.Ship == ship && c.UT > ut && !(next?.UT <= c.UT))
                    next = c;
            return next.HasValue && !string.Equals(next.Value.To, trip.PlanetName, StringComparison.Ordinal);
        }

        // Its one orbit round the planet until it ends or passes the edge. When it flies more than one it burned: false, unless it may
        // stop coasting.
        private static bool TryReadCoast(List<ShipOrbit> orbits, Rider read, bool mayStopCoasting)
        {
            foreach (ShipOrbit o in orbits)
            {
                if (o.Segment.startUT >= read.UntilUT - SameInstantSeconds)
                    break;
                if (!o.AtPlanet || (read.Coast is OrbitSegment coast && !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(coast, o.Segment)))
                {
                    if (!mayStopCoasting || !read.Coast.HasValue)
                        return false;
                    read.CoastsUntilUT = o.Segment.startUT;
                    return true;
                }
                if (read.Coast.HasValue)
                    continue;
                read.Coast = o.Segment;
                read.FromUT = Math.Max(read.PartsUT, o.Segment.startUT);
            }
            return true;
        }

        // Where the other ship was from the parting on. False when the one let go does more than coast, and may not.
        private static bool TryReadTheCarrier(
            IReadOnlyList<MoonTrip.Piece> pieces, List<ShipOrbit> carrierOrbits, Rider read, string planetName, bool mayStopCoasting)
        {
            uint ship = read.Ship, carrier = read.Carrier;
            double parts = read.PartsUT;
            foreach (MoonTrip.Piece piece in pieces)
            {
                Recording rec = piece.Recording;
                for (int i = 0; rec?.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    TrackSection s = rec.TrackSections[i];
                    if (rec.VesselPersistentId == ship && s.environment != SegmentEnvironment.ExoBallistic
                        && s.startUT < read.UntilUT - SameInstantSeconds && s.endUT > read.FromUT + SameInstantSeconds)
                    {
                        if (!mayStopCoasting || !(s.startUT > read.FromUT))
                            return false;
                        read.CoastsUntilUT = Math.Min(read.CoastsUntilUT, s.startUT);
                    }
                    if (rec.VesselPersistentId == carrier && s.referenceFrame == ReferenceFrame.Absolute && s.frames != null
                        && s.startUT <= read.FromUT + SameInstantSeconds && s.endUT >= parts - SameInstantSeconds)
                        read.CarrierSamples.AddRange(s.frames.FindAll(p => p.bodyName == planetName
                            && p.ut >= parts - MaxSampleGapSeconds && p.ut <= read.FromUT + MaxSampleGapSeconds));
                }
            }
            read.CarrierSamples.SortCounted((a, b) => a.ut.CompareTo(b.ut));
            foreach (ShipOrbit o in carrierOrbits)
                if (o.AtPlanet && o.Segment.startUT <= read.FromUT && o.Segment.endUT >= parts)
                {
                    read.CarrierOrbits.Add(o.Orbit);
                    read.CarrierOrbitSpans.Add(new KeyValuePair<double, double>(o.Segment.startUT, o.Segment.endUT));
                }
            return true;
        }

        // Every sample it draws before it is on its own orbit has to be readable against the other ship, or it would stay behind
        // on the recorded path.
        private static bool KnowsWhereItWas(IReadOnlyList<MoonTrip.Piece> pieces, Rider rider, string planetName, BodyRotation planet)
        {
            foreach (MoonTrip.Piece piece in pieces)
            {
                Recording rec = piece.Recording;
                if (rec == null || rec.VesselPersistentId != rider.Ship)
                    continue;
                for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
                {
                    TrackSection s = rec.TrackSections[i];
                    if (!(s.startUT < rider.FromUT - SameInstantSeconds))
                        continue;
                    bool besideAShip = s.referenceFrame == ReferenceFrame.Relative;
                    if ((besideAShip && !(s.bodyFixedFrames?.Count > 0)) || !AllKnown(besideAShip ? s.bodyFixedFrames : s.frames, null, besideAShip))
                        return false;
                }
                if (!AllKnown(rec.Points, rec.TrackSections, false))
                    return false;
            }
            return true;

            bool AllKnown(List<TrajectoryPoint> samples, List<TrackSection> flatIn, bool besideAShip)
            {
                foreach (TrajectoryPoint p in samples ?? new List<TrajectoryPoint>())
                    if (rider.IsBefore(p.ut, besideAShip) && (flatIn == null || FlatPointFrameDispatch.Classify(flatIn, p, out _) == FlatPointFrame.BodyFixed)
                        && (p.bodyName != planetName || !rider.TryCarrierAt(p.ut, planet, out _)))
                        return false;
                return true;
            }
        }

        // The ship it is recorded to come from, else the one ship that is beside it when it begins.
        private static bool TryFindCarrier(
            IReadOnlyList<MoonTrip.Piece> pieces, Dictionary<uint, List<ShipOrbit>> orbits,
            Dictionary<uint, List<KeyValuePair<double, double>>> flown, Recording first, double partsUT, in Ways ways, out uint carrier)
        {
            carrier = 0;
            uint ship = first.VesselPersistentId;
            foreach (MoonTrip.Piece piece in pieces)
                if (first.ParentAnchorRecordingId != null && piece.Recording?.RecordingId == first.ParentAnchorRecordingId)
                    carrier = piece.Recording.VesselPersistentId;
            if (carrier == 0 && first.ParentAnchorRecordingId != null && ways.ShipOf != null && flown.ContainsKey(ways.ShipOf(first.ParentAnchorRecordingId)))
                carrier = ways.ShipOf(first.ParentAnchorRecordingId);
            double nearest = TogetherMeters;
            if (carrier == 0)
                foreach (uint other in flown.Keys)
                    if (other != ship && FliesThrough(flown[other], partsUT)
                        && TryPosition(orbits[ship], partsUT, out Vector3d a, out string aAt) && TryPosition(orbits[other], partsUT, out Vector3d b, out string bAt)
                        && string.Equals(aAt, bAt, StringComparison.Ordinal) && (a - b).magnitude <= nearest)
                    {
                        nearest = (a - b).magnitude;
                        carrier = other;
                    }
            return carrier != 0 && carrier != ship && FliesThrough(flown[carrier], partsUT);
        }

        private static bool FliesThrough(List<KeyValuePair<double, double>> spans, double ut)
        {
            bool before = false, after = false;
            foreach (KeyValuePair<double, double> span in spans)
            {
                before |= span.Key < ut - SameInstantSeconds && span.Value >= ut - SameInstantSeconds;
                after |= span.Value > ut + SameInstantSeconds && span.Key <= ut + SameInstantSeconds;
            }
            return before && after;
        }

        // The ship's state on its orbit at that time, or on the one next to it when it only coasts from there to here.
        private static bool TryCoastAt(
            IReadOnlyList<MoonTrip.Piece> pieces, uint ship, List<ShipOrbit> orbits, double ut, out Vector3d position, out Vector3d velocity)
        {
            position = velocity = default;
            int best = -1;
            double off = MaxEdgeGapSeconds;
            for (int i = 0; i < orbits.Count; i++)
            {
                double gap = Math.Max(0.0, Math.Max(orbits[i].Segment.startUT - ut, ut - orbits[i].Segment.endUT));
                if (orbits[i].AtPlanet && gap <= off && (best < 0 || gap < off))
                {
                    best = i;
                    off = gap;
                }
            }
            if (best < 0)
                return false;
            OrbitSegment s = orbits[best].Segment;
            double from = Math.Min(ut, s.startUT > ut ? ut : s.endUT), to = Math.Max(ut, s.startUT > ut ? s.startUT : Math.Min(ut, s.endUT));
            foreach (MoonTrip.Piece piece in pieces)
                if (off > 0.0 && piece.Recording?.TrackSections != null && piece.Recording.VesselPersistentId == ship
                    && piece.Recording.TrackSections.Exists(t => t.environment != SegmentEnvironment.ExoBallistic && t.startUT < to && t.endUT > from))
                    return false;
            orbits[best].Orbit.GetStateAtUT(ut, out position, out velocity);
            return true;
        }

        // The times of the other ships that hold `ship` to its recorded path: not those of the ships that ride with it.
        private static Dictionary<uint, List<KeyValuePair<double, double>>> WithoutRiders(
            Dictionary<uint, List<KeyValuePair<double, double>>> flown, Dictionary<uint, Rider> riders, uint ship)
        {
            if (riders == null)
                return flown;
            uint carrier = riders.TryGetValue(ship, out Rider own) && own.On != null ? own.Carrier : ship;
            var others = new Dictionary<uint, List<KeyValuePair<double, double>>>();
            foreach (KeyValuePair<uint, List<KeyValuePair<double, double>>> other in flown)
                if (other.Key == ship || (other.Key != carrier && !(riders.TryGetValue(other.Key, out Rider r) && r.Carrier == carrier)))
                    others.Add(other.Key, other.Value);
            return others;
        }

        // When a ship that comes from the moon has to be on its recorded path at the latest for those it lets go on the way to be back
        // on theirs before they do more than coast; not a number when none of them asks for it.
        private static double BackForItsRiders(Dictionary<uint, Rider> riders, in MoonTrip.Crossing crossing, string planetName)
        {
            double latest = double.NaN;
            if (riders != null && string.Equals(crossing.To, planetName, StringComparison.Ordinal))
                foreach (Rider r in riders.Values)
                    if (r.Carrier == crossing.Ship && r.PartsUT > crossing.UT && r.Coast.HasValue && !r.PassesTheEdge && !r.EndsInFlight)
                    {
                        double back = Math.Min(r.CoastsUntilUT, r.UntilUT);
                        latest = back >= latest ? latest : back;
                    }
            return latest;
        }

        // The first time `ship` comes to the moon after it parted from another one on that one's new coast.
        private static bool RidesTo(Dictionary<uint, Rider> riders, in MoonTrip.Crossing crossing, List<MoonBend> aimed, out Rider rider)
        {
            rider = null;
            if (riders == null || !riders.TryGetValue(crossing.Ship, out Rider own) || !own.PassesTheEdge || own.UntilUT != crossing.UT)
                return false;
            rider = own;
            return TryPutOn(own, aimed);
        }

        private static bool TryPutOn(Rider rider, List<MoonBend> aimed)
        {
            rider.On = aimed.Find(b => b.Ship == rider.Carrier && b.StartUT < rider.PartsUT && b.EndUT > rider.PartsUT);
            return rider.On != null;
        }

        // The coast of a rider that comes to the moon: from where its own orbit begins to its own place at the edge.
        private static MoonBend ToTheEdgeWith(
            Rider rider, in MoonTrip.Crossing crossing, in Target moon, List<ShipOrbit> ship, int planetSide, int moonSide, double gravParameter, out string reason)
        {
            ship[planetSide].Orbit.GetStateAtUT(crossing.UT, out Vector3d position, out Vector3d velocity);
            moon.Place(crossing.UT, 0.0, out Vector3d moonPosition, out Vector3d moonVelocity, out _);
            Vector3d edgePosition = position - moonPosition, edgeVelocity = velocity - moonVelocity;
            if (moonSide >= 0)
                ship[moonSide].Orbit.GetStateAtUT(crossing.UT, out edgePosition, out edgeVelocity);
            double mismatch = (position - moonPosition - edgePosition).magnitude;
            reason = mismatch <= MaxEdgeMismatch * moon.ReachMeters ? null
                : "the recorded orbits do not meet at the moon's edge (" + Text(mismatch) + " m apart)";
            return reason != null ? null : new MoonBend(crossing.Ship, true, crossing.UT, rider.FromUT, gravParameter,
                Vector3d.zero, Vector3d.zero, edgePosition, edgeVelocity)
                { Moon = moon.Name, Limit = moon.Limit, Carrier = rider.On, Parted = rider.Parting };
        }

        // The riders that do not come to the moon: one that ends on the way is let go and coasts on; one that goes on longer than
        // the ship's new coast is back on its recorded path when the ship is on its own.
        private bool TryAddRiders(
            Dictionary<uint, Rider> all, Dictionary<uint, List<ShipOrbit>> orbits,
            Dictionary<uint, List<KeyValuePair<double, double>>> flown, List<KeyValuePair<uint, TrackSection>> beside, double gravParameter, double? groundRadius, out string reason)
        {
            reason = null;
            foreach (Rider rider in all.Values)
            {
                if (rider.On == null && !TryPutOn(rider, bends))
                    continue;
                riders.Add(rider);
                MoonBend on = rider.On;
                double until = on.Arrives ? rider.UntilUT : Math.Min(rider.UntilUT, on.EndUT);
                // Another ship that parts from the rider, or comes to it, holds it to its recorded path.
                foreach (double ut in OtherShipsPartings(rider.Ship, orbits[rider.Ship], orbits, WithoutRiders(flown, all, rider.Ship)))
                    if (ut > rider.PartsUT && ut < until - SameInstantSeconds)
                        reason = "a ship parts from another one that was let go on the way to the moon";
                if (beside.Exists(s => s.Key == rider.Ship && s.Value.endUT > rider.FromUT + SameInstantSeconds && s.Value.startUT < until - SameInstantSeconds))
                    reason = "a ship flies beside another one on the way to the moon";
                if (rider.Coast.HasValue && until > rider.CoastsUntilUT + SameInstantSeconds)
                    reason = "a ship that was let go on the way does more than coast before it is back on its recorded path";
                if (reason != null)
                    return false;
                if (bends.Exists(b => b.Ship == rider.Ship && b.Carrier == on) || !rider.Coast.HasValue || !(rider.FromUT < until))
                    continue;
                bool ends = !(rider.UntilUT > on.EndUT) || on.Arrives;
                ShipOrbit coast = orbits[rider.Ship].FindLast(o => o.AtPlanet && o.Segment.startUT <= until && o.Segment.endUT >= until - (ends ? MaxEdgeGapSeconds : 0.0));
                if (coast.Segment.bodyName == null || (ends && !rider.EndsInFlight))
                {
                    reason = "a ship that was let go on the way does not end on the coast it is let go on";
                    return false;
                }
                coast.Orbit.GetStateAtUT(until, out Vector3d jointPosition, out Vector3d jointVelocity);
                bends.Add(new MoonBend(rider.Ship, false, on.CrossingUT, until, gravParameter, jointPosition, jointVelocity, Vector3d.zero, Vector3d.zero)
                    { Moon = on.Moon, Limit = on.Limit, Leg = on.Leg, Carrier = on, Parted = rider.Parting, GoesFree = ends,
                        GroundRadius = groundRadius ?? double.PositiveInfinity });
            }
            return true;
        }
    }
}
