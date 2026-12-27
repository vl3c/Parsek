using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    // A launch whose ship flies faster or slower for a time, to meet its station (StandingLoopLaunch.Hurries). What was recorded
    // is shown at other dates then, further and further from those of the recording: each sample is moved by itself, with more
    // between two that lie far apart, and an orbit is written out as samples. The map keeps the orbit, in pieces.
    internal sealed partial class RivalFlight
    {
        // How far a sample that is left out may be from the line between two, as a time: a third of a metre low over Kerbin.
        private const double HurryErrorSeconds = 1.5e-4;
        // How far an orbit may be from the line between two of its samples, and the most samples of one part.
        private const double HurrySagMeters = 1.0;
        private const int MostHurrySamples = 8000;
        // The most of one launch, its map pieces among them: a real one has some thousands, and a file may name hundreds of orbits.
        private const int MostOfALaunch = 3 * MostHurrySamples;
        private const int LeastOfAnOrbit = 16;
        private int hurriedLeft;
        // As the map of the own game moves such a ship (GhostPlaybackLogic.StationApproachMapStepSeconds).
        private const double MapStepSeconds = 0.25;
        private const double MostMapSteps = 200.0;

        /// <summary>How long apart two samples may be.</summary>
        private static double HurryStep(in Turned part)
        {
            double step = double.PositiveInfinity;
            foreach (StationHurry hurry in part.Hurries)
                if (hurry.FromUT < part.UntilUT && hurry.UntilUT > part.FromUT)
                    step = Math.Min(step, Math.Sqrt(HurryErrorSeconds / hurry.Curves(1.0)));
            return Math.Max(step, (part.RecordedUntil - part.RecordedFrom) / MostHurrySamples);
        }

        /// <summary>The part, cut where its clock begins and ends to run otherwise: between those dates it is one like any other.</summary>
        private static IEnumerable<Turned> Pieces(Turned part)
        {
            if (part.Hurries == null)
            {
                yield return part;
                yield break;
            }
            List<double> cuts = CutsOf(part, part.FromUT, part.UntilUT);
            for (int i = 1; i < cuts.Count; i++)
            {
                Turned piece = part;
                double from = cuts[i - 1], until = cuts[i], middle = 0.5 * (from + until);
                // One ends where the next begins.
                if (!(until > from))
                    continue;
                piece.FromUT = from;
                piece.UntilUT = until;
                piece.RecordedFrom = i == 1 ? part.RecordedFrom : part.RecordedAt(from);
                piece.RecordedUntil = i == cuts.Count - 1 ? part.RecordedUntil : part.RecordedAt(until);
                List<StationHurry> now = part.Hurries.FindAll(h => h.FromUT < middle && h.UntilUT > middle);
                if (now.Count > 0)
                {
                    // Each date is asked of these alone: what was gained before is one number.
                    foreach (StationHurry over in part.Hurries)
                        if (over.UntilUT <= middle)
                            piece.ClockBy -= over.Seconds;
                    piece.Hurries = piece.Clock = now;
                }
                else
                {
                    piece.Hurries = null;
                    piece.By = middle - part.RecordedAt(middle);
                }
                yield return piece;
            }
        }

        // From one of them to the next the clock only gains, or only loses.
        private static List<double> CutsOf(in Turned part, double fromUT, double untilUT)
        {
            var cuts = new List<double> { fromUT, untilUT };
            foreach (StationHurry hurry in part.Hurries)
                foreach (double cut in new[] { hurry.FromUT, hurry.UntilUT })
                    if (cut > fromUT && cut < untilUT)
                        cuts.Add(cut);
            cuts.Sort();
            return cuts;
        }

        // The samples of a list from the first to the last one asked for, and those between them that the hurry needs.
        private void AddHurried(List<TrajectoryPoint> from, int first, int last, List<TrajectoryPoint> into, in Turned part,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, ref long left)
        {
            double step = HurryStep(part);
            for (int i = first; i <= last; i++, left--)
            {
                into.Add(part.AtRecorded(from[i].ut).Moved(from[i], bodies));
                if (i == last)
                    continue;
                double at = Math.Max(from[i].ut, part.RecordedFrom), until = Math.Min(from[i + 1].ut, part.RecordedUntil);
                for (int k = at > from[i].ut ? 0 : 1; at + k * step < until && hurriedLeft > 0; k++)
                    AddBetween(at + k * step, part);
                if (until < from[i + 1].ut && until > from[i].ut)
                    AddBetween(until, part);

                void AddBetween(double ut, in Turned moves)
                {
                    hurriedLeft--;
                    TrajectoryPoint? between = OnTheLine(from[i], from[i + 1], ut, bodies);
                    if (between.HasValue)
                        into.Add(moves.AtRecorded(ut).Moved(between.Value, bodies));
                }
            }
        }

        // Where the scenes draw a ship between two samples: on the straight line, up to 10 m under the way it flew.
        private static TrajectoryPoint? OnTheLine(TrajectoryPoint before, TrajectoryPoint after, double ut, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            TrajectoryPoint? between = Between(before, after, ut);
            double? radius = bodies(before.bodyName)?.Rotation.Radius;
            if (!between.HasValue || !radius.HasValue)
                return between;
            TrajectoryPoint at = between.Value;
            Vector3d a = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(before.latitude, before.longitude, before.altitude, radius.Value);
            Vector3d b = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(after.latitude, after.longitude, after.altitude, radius.Value);
            Vector3d on = a + (b - a) * ((ut - before.ut) / (after.ut - before.ut));
            double far = on.magnitude;
            if (!(far > 0.0))
                return between;
            at.latitude = Math.Asin(on.z / far) * (180.0 / Math.PI);
            at.longitude = Math.Atan2(on.y, on.x) * (180.0 / Math.PI);
            at.altitude = far - radius.Value;
            return at;
        }

        // What is flown of the recording in a hurry, but for the samples of its sections: the orbits, and the flat samples between.
        private void AddHurried(RivalFlight flown, Turned part, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, ref long left)
        {
            double from = part.RecordedFrom, until = part.RecordedUntil;
            var orbits = new List<OrbitSegment>();
            foreach (OrbitSegment orbit in flown.flownOrbits)
                if (orbit.startUT < until && orbit.endUT > from && !HasSamplesAt(flown, 0.5 * (Math.Max(orbit.startUT, from) + Math.Min(orbit.endUT, until))))
                    orbits.Add(orbit);
            foreach (TrackSection section in flown.trackSections)
                for (int i = 0; IsOnOrbits(section) && i < section.checkpoints?.Count; i++)
                {
                    OrbitSegment orbit = section.checkpoints[i];
                    if (orbit.startUT < until && orbit.endUT > from && TrajectoryMath.FindOrbitSegmentIndex(orbits, 0.5 * (orbit.startUT + orbit.endUT)) < 0)
                        orbits.Add(orbit);
                }

            var samples = new List<TrajectoryPoint>();
            int first = FirstAt(flown.points, from), last = first;
            while (last < flown.points.Count && flown.points[last].ut <= until)
                last++;
            // One before and one after: the ship is drawn between two.
            if (flown.points.Count > 0)
                AddHurried(flown.points, Math.Max(0, first - 1), Math.Min(flown.points.Count - 1, last), samples, part, bodies, ref left);
            samples.RemoveAll(p => p.ut < part.FromUT - SameDate || p.ut > part.UntilUT + SameDate);
            foreach (OrbitSegment orbit in orbits)
            {
                left--;
                hurriedLeft -= LeastOfAnOrbit;
                double start = part.GameUT(Math.Max(orbit.startUT, from)), end = part.GameUT(Math.Min(orbit.endUT, until));
                if (!TryAddHurriedOrbit(part, orbit, bodies, out List<TrajectoryPoint> on))
                {
                    notDrawnWindows.Add(new RivalUtWindow { StartUT = start, EndUT = end });
                    continue;
                }
                samples.RemoveAll(p => p.ut >= start && p.ut <= end);
                samples.AddRange(on);
            }
            samples.SortCounted((a, b) => a.ut.CompareTo(b.ut));
            samples.ForEach(AddPoint);
            if (until > flown.flightEndUT + SameDate)
                AddStanding(flown, part.AtRecorded(flown.flightEndUT), PoseAfterTheEnd(flown, part.AtRecorded(flown.flightEndUT), bodies), bodies, Math.Max(part.FromUT, part.GameUT(flown.flightEndUT)));
            trackSections.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
        }

        private static bool HasSamplesAt(RivalFlight flown, double ut)
            => flown.trackSections.Exists(s => !IsOnOrbits(s) && s.frames.Count > 1 && ut >= s.startUT && ut <= s.endUT);

        // Where a section has both, the scenes draw the ship on its orbit (DecideCheckpointPlacementSurface).
        private static bool IsOnOrbits(in TrackSection section)
            => section.checkpoints?.Count > 0 && section.referenceFrame == ReferenceFrame.OrbitalCheckpoint || !(section.frames?.Count > 0);

        /// <summary>The part of an orbit that is flown in a hurry; false where that cannot be worked out.</summary>
        /// <param name="orbit">In recorded dates, and not turned.</param>
        private bool TryAddHurriedOrbit(in Turned part, OrbitSegment orbit, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out List<TrajectoryPoint> frames)
        {
            frames = null;
            TrajectoryMath.BoundaryFrame.BodyRotation? body = bodies(orbit.bodyName)?.Rotation;
            // All its turns, on the clock of the ship.
            double from = Math.Max(orbit.startUT, part.RecordedFrom), until = Math.Min(orbit.endUT, part.RecordedUntil);
            double fromUT = part.GameUT(from), untilUT = part.GameUT(until), by = part.ClockBy;
            OrbitSegment flown = new Turned { By = by, Turn = part.Turn, Tilts = part.Tilts, FromUT = double.NegativeInfinity, UntilUT = double.PositiveInfinity }.Moved(orbit);
            flown.isPredicted = false;
            if (hurriedLeft <= 0 || !body.HasValue || !(untilUT > fromUT) || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(flown, body.Value.GravParameter, out BallisticExtrapolator.TwoBodyOrbit path))
                return false;
            var ship = new BesideStation { Orbit = path, Turns = body.Value, BodyName = orbit.bodyName, ToItsPath = orbit.orbitalFrameRotation };
            double low = LowestRadius(flown, path, from + by, until + by, body.Value.GravParameter), lasts = untilUT - fromUT;
            double step = Math.Min(HurryStep(part), Math.Sqrt(8.0 * HurrySagMeters * low * low / body.Value.GravParameter));
            int steps = (int)Math.Max(1.0, Math.Min(MostHurrySamples, Math.Ceiling(lasts / step)));
            hurriedLeft -= steps;
            if (hurriedLeft < 0)
                return false;
            frames = new List<TrajectoryPoint>(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                double ut = i == steps ? untilUT : fromUT + lasts * i / steps;
                ship.At(part.ClockUT(ut), ut, out Vector3d place, out Quaternion attitude);
                TrajectoryPoint? sample = OverGround(ship, ut, place, attitude);
                if (!sample.HasValue)
                    return false;
                frames.Add(sample.Value);
            }
            trackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = fromUT, endUT = untilUT,
                frames = frames, checkpoints = new List<OrbitSegment>(),
            });
            AddMapPieces(part, flown, fromUT, untilUT);
            return true;
        }

        private static double LowestRadius(in OrbitSegment orbit, BallisticExtrapolator.TwoBodyOrbit path, double fromUT, double untilUT, double gravParameter)
        {
            double a = Math.Abs(orbit.semiMajorAxis), perSecond = Math.Sqrt(gravParameter / (a * a * a)) / (2.0 * Math.PI), at = orbit.meanAnomalyAtEpoch / (2.0 * Math.PI);
            double before = at + (fromUT - orbit.epoch) * perSecond, after = at + (untilUT - orbit.epoch) * perSecond;
            // Unbound, it comes by its low point once.
            bool passes = orbit.eccentricity < 1.0 ? Math.Floor(before) < Math.Floor(after) : before < 0.0 && after > 0.0;
            return passes ? a * Math.Abs(1.0 - orbit.eccentricity) : Math.Min(path.GetPositionAtUT(fromUT).magnitude, path.GetPositionAtUT(untilUT).magnitude);
        }

        // The scenes ask the samples first and the map the orbits.
        private void AddMapPieces(in Turned part, OrbitSegment flown, double fromUT, double untilUT)
        {
            double first = part.ClockUT(fromUT) - fromUT, last = part.ClockUT(untilUT) - untilUT;
            int pieces = (int)Math.Max(1.0, Math.Min(MostMapSteps, Math.Ceiling(Math.Abs(last - first) / MapStepSeconds)));
            hurriedLeft -= pieces;
            double epoch = flown.epoch, at = fromUT;
            for (int i = 0; i < pieces; i++)
            {
                double next = i == pieces - 1 ? untilUT : WhenAhead(part, first + (last - first) * (i + 1) / pieces, at, untilUT);
                if (!(next > at))
                    continue;
                OrbitSegment piece = flown;
                piece.startUT = at;
                piece.endUT = next;
                piece.epoch = epoch - (first + (last - first) * (i + 0.5) / pieces);
                orbitSegments.Add(piece);
                at = next;
            }
        }

        private static double WhenAhead(in Turned part, double seconds, double from, double until)
        {
            bool grows = part.ClockUT(until) - until > part.ClockUT(from) - from;
            for (int k = 0; k < 40; k++)
            {
                double middle = 0.5 * (from + until);
                if (part.ClockUT(middle) - middle < seconds == grows) from = middle; else until = middle;
            }
            return until;
        }
    }
}
