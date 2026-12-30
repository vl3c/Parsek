using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A launch that differs from the flown flight by more than its date (<see cref="StandingLoopLaunch"/>), written out as
    /// a flight like any other when it is made, so the engine, the map and the ghost's parts need to know nothing of it.
    /// <para>
    /// Each part shows a stretch of the recording later and turned about the body's axis, IN SPACE. An orbit has the
    /// elements of the stars, so it takes the turn as it is, on its ascending node. A sample is over the ground, which
    /// has turned on by itself in the time between, so it takes the turn less the ground's own.
    /// </para>
    /// </summary>
    internal sealed partial class RivalFlight
    {
        /// <summary>How far a part may end from the end of the recording and still be all of it: a reader of the owner's game
        /// finds a date to a thousandth, and so do the parts among themselves.</summary>
        private const double SameDate = StandingCodec.LoopPartSlack;

        // One part and how it moves what was recorded.
        private struct Turned
        {
            internal double FromUT, UntilUT;
            /// <summary>Of the recording; they are the same for a ship that stands.</summary>
            internal double RecordedFrom, RecordedUntil;
            internal double By, Turn;
            /// <summary>How what was recorded at a body is turned first (<see cref="StandingLoopLaunch.Tilts"/>); null for a part
            /// on an orbit of the launch's own.</summary>
            internal List<StandingLoopTilt> Tilts;
            /// <summary>Where the ship flies faster or slower within this part; null for nowhere. <see cref="By"/> is of no use then:
            /// each date is moved by itself.</summary>
            internal List<StationHurry> Hurries;
            /// <summary>From the recorded date to the clock of the ship.</summary>
            internal double ClockBy;
            /// <summary>All there are of the ship.</summary>
            internal List<StationHurry> Clock;
            private string body;
            private double groundTurn;
            private Quaternion attitude;
            private TrajectoryMath.AxisTurn? tilt;
            private TrajectoryMath.BoundaryFrame.BodyRotation rotates;

            internal double ClockUT(double ut) => ut + StationHurry.At(Clock, ut);

            /// <summary>When it shows a recorded date, and which one it shows.</summary>
            internal double GameUT(double recordedUT) => Hurries == null ? recordedUT + By : StationHurry.WhenAt(Hurries, recordedUT + ClockBy);

            internal double RecordedAt(double ut) => Hurries == null ? ut - By : ClockUT(ut) - ClockBy;

            /// <summary>How it moves what was recorded at that date.</summary>
            internal Turned AtRecorded(double recordedUT)
            {
                if (Hurries == null)
                    return this;
                Turned at = this;
                at.By = GameUT(recordedUT) - recordedUT;
                at.Hurries = null;
                at.body = null;
                return at;
            }

            /// <summary>The same place shown at <paramref name="ut"/>, for a ship that stays at a recorded date.</summary>
            internal Turned Until(double ut)
                => new Turned { By = ut - RecordedFrom, Turn = Turn, Tilts = Tilts, FromUT = FromUT, UntilUT = UntilUT, RecordedFrom = RecordedFrom, RecordedUntil = RecordedUntil };

            internal double Longitude(double longitude, string bodyName, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            {
                Know(bodyName, bodies);
                return OrbitReseed.WrapLongitudeDegrees(longitude + groundTurn);
            }

            internal Quaternion Attitude(Quaternion overTheGround, string bodyName, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            {
                Know(bodyName, bodies);
                return TrajectoryMath.PureMultiply(attitude, overTheGround);
            }

            private void Know(string bodyName, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            {
                if (body != null && (ReferenceEquals(bodyName, body) || bodyName == body))
                    return;
                body = bodyName ?? "";
                var rotation = bodies(body)?.Rotation;
                rotates = rotation ?? default(TrajectoryMath.BoundaryFrame.BodyRotation);
                tilt = rotation.HasValue ? TiltAt(Tilts, body) : null;
                double own = rotation.HasValue && rotation.Value.Rotates && rotation.Value.RotationPeriod != 0.0
                    ? 360.0 * (By / rotation.Value.RotationPeriod % 1.0) : 0.0;
                groundTurn = Math.IEEERemainder(Turn - own, 360.0);
                // Eastward is the negative way round Unity's axis (TrajectoryMath.FrameTransform.ShiftSurfaceRelativeRotation).
                attitude = TrajectoryMath.PureAngleAxis((float)-groundTurn, Vector3.up);
            }

            internal TrajectoryPoint Moved(TrajectoryPoint point, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            {
                Know(point.bodyName, bodies);
                if (tilt.HasValue)
                {
                    TrajectoryMath.AxisTurn overGround = tilt.Value.InFrameAt(TrajectoryMath.BoundaryFrame.RotationAngleDegAt(rotates, point.ut) % 360.0);
                    overGround.TurnPlace(ref point.latitude, ref point.longitude);
                    point.rotation = TrajectoryMath.PureMultiply(overGround.BodyLocalRotation(), point.rotation);
                }
                point.ut += By;
                point.longitude = Longitude(point.longitude, point.bodyName, bodies);
                point.rotation = Attitude(point.rotation, point.bodyName, bodies);
                return point;
            }

            internal OrbitSegment Moved(OrbitSegment orbit)
            {
                orbit.startUT = Math.Max(orbit.startUT + By, FromUT);
                orbit.endUT = Math.Min(orbit.endUT + By, UntilUT);
                orbit.epoch += By;
                TrajectoryMath.AxisTurn? first = TiltAt(Tilts, orbit.bodyName);
                if (first.HasValue)
                    orbit = first.Value.Turn(orbit);
                orbit.longitudeOfAscendingNode = PositiveDegrees(orbit.longitudeOfAscendingNode + Turn);
                return orbit;
            }

            internal SurfacePosition? Moved(SurfacePosition? place, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
            {
                if (!place.HasValue)
                    return null;
                SurfacePosition moved = place.Value;
                moved.longitude = Longitude(moved.longitude, moved.body, bodies);
                if (moved.HasRecordedRotation)
                    moved.rotation = Attitude(moved.rotation, moved.body, bodies);
                return moved;
            }
        }

        // The turns that count for a part: the first of each body, or those with its number.
        private static List<StandingLoopTilt> TiltsOf(StandingLoopLaunch launch, in StandingLoopPart part)
        {
            if (part.Tilt == 0)
                return launch.Tilts;
            var of = new List<StandingLoopTilt>();
            for (int i = 0; i < launch.Tilts.Count; i++)
            {
                int before = 0;
                for (int k = 0; k < i; k++)
                    before += launch.Tilts[k].BodyName == launch.Tilts[i].BodyName ? 1 : 0;
                if (before == part.Tilt)
                    of.Add(launch.Tilts[i]);
            }
            return of;
        }

        internal static TrajectoryMath.AxisTurn? TiltAt(List<StandingLoopTilt> tilts, string bodyName)
        {
            for (int i = 0; tilts != null && i < tilts.Count; i++)
                if (tilts[i].BodyName == bodyName)
                {
                    if (tilts[i].Degrees == 0.0)
                        return null;
                    double latitude = tilts[i].AxisLatitude * (Math.PI / 180.0), longitude = tilts[i].AxisLongitude * (Math.PI / 180.0), wide = Math.Cos(latitude);
                    return TrajectoryMath.AxisTurn.About(new Vector3d(wide * Math.Cos(longitude), wide * Math.Sin(longitude), Math.Sin(latitude)), tilts[i].Degrees);
                }
            return null;
        }

        private static double PositiveDegrees(double degrees)
        {
            degrees %= 360.0;
            return degrees < 0.0 ? degrees + 360.0 : degrees;
        }

        private static Turned PartOf(StandingLoopLaunch launch, StandingLoopWayShip ship, int i, double notBefore)
        {
            StandingLoopPart part = ship.Parts[i];
            List<StationHurry> hurries = launch.HurriesOf(ship.RecordingId);
            double from = launch.UT + part.AfterSeconds, clockBy = from - part.RecordedUT, until = StationHurry.WhenAt(hurries, from + part.Seconds);
            from = StationHurry.WhenAt(hurries, from);
            // Elsewhere its clock runs with the game's.
            List<StationHurry> clock = hurries;
            if (hurries != null && (part.Stands || !hurries.Exists(h => h.FromUT < until && h.UntilUT > from)))
                hurries = null;
            return new Turned
            {
                Hurries = hurries, Clock = clock, ClockBy = clockBy, By = from - part.RecordedUT, Turn = launch.TurnDegrees + part.TurnDegrees, Tilts = part.Orbit >= 0 && part.Beside == 0 ? null : TiltsOf(launch, part), FromUT = Math.Max(from, notBefore),
                UntilUT = Math.Max(until, notBefore), RecordedFrom = part.RecordedUT,
                RecordedUntil = part.Stands ? part.RecordedUT : part.RecordedUT + part.Seconds,
            };
        }

        /// <summary>The flight's own ending as the launch's last part shows it.</summary>
        private static RivalFlightHeader LaunchHeader(RivalFlightHeader flown, RivalMove move, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            List<StandingLoopPart> parts = move.Flies.Parts;
            Turned last = PartOf(move.Told, move.Flies, parts.Count - 1, double.NegativeInfinity);
            last = last.AtRecorded(last.RecordedUntil);
            flown.StartUT = move.Told.WhenAt(move.Flies, parts[0].AfterSeconds);
            flown.EndUT = last.UntilUT;
            flown.TerminalOrbitEpoch += last.By;
            TiltAt(last.Tilts, flown.TerminalOrbitBody)?.TurnElements(ref flown.TerminalOrbitInclination, ref flown.TerminalOrbitLAN, ref flown.TerminalOrbitArgumentOfPeriapsis);
            flown.TerminalOrbitLAN = PositiveDegrees(flown.TerminalOrbitLAN + last.Turn);
            flown.TerminalPosition = last.Moved(flown.TerminalPosition, bodies);
            flown.SurfacePos = last.Moved(flown.SurfacePos, bodies);
            return flown;
        }

        // A standing may name the whole of a big recording two hundred times. What is past this is not drawn: a real
        // launch shows each sample once, and goes round again on orbits only.
        private const int MostTimesFlown = 3;
        private const int AlwaysAllowed = 2000;

        private void WriteLaunch(RivalFlight flown, RivalMove move, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, RivalFlight over, FlightOf flights)
        {
            List<StandingLoopPart> parts = move.Flies.Parts;
            points = Emptied(over?.points, flown.points.Count);
            orbitSegments = Emptied(over?.orbitSegments, flown.flownOrbits.Count);
            partEvents = Emptied(over?.partEvents, flown.partEvents.Count);
            notDrawnWindows = Emptied(over?.notDrawnWindows, flown.flownNotDrawn);
            List<TrackSection> old = over?.trackSections;
            trackSections = new List<TrackSection>(flown.trackSections.Count);

            long left = AlwaysAllowed + MostTimesFlown * (2L * flown.points.Count + flown.flownOrbits.Count + flown.flownNotDrawn + flown.trackSections.Count);
            double hangStep = HangStep(flown, move, bodies);
            double drawnUntil = double.NaN;
            hurriedLeft = MostOfALaunch;
            int besideSamples = LoopStationAnchor.MostBesideSamples, staySamples = MostStaySamples;
            for (int i = 0; i < parts.Count; i++)
            {
                Turned part = PartOf(move.Told, move.Flies, i, double.IsNaN(drawnUntil) ? double.NegativeInfinity : drawnUntil);
                if (part.UntilUT <= part.FromUT)
                    continue;
                // Two parts that touch do so to a thousandth.
                if (part.FromUT - drawnUntil > SameDate)
                    notDrawnWindows.Add(new RivalUtWindow { StartUT = drawnUntil, EndUT = part.FromUT });
                drawnUntil = part.UntilUT;
                if (left < 0)
                {
                    notDrawnWindows.Add(new RivalUtWindow { StartUT = part.FromUT, EndUT = part.UntilUT });
                    continue;
                }
                if (parts[i].Beside > 0)
                    AddBeside(flown, part, move.Flies, move.Flies.Besides[parts[i].Beside - 1],
                        parts[i].Orbit >= 0 ? move.Told.Orbits[parts[i].Orbit] : (OrbitSegment?)null, move.Told, parts[i].Stands, bodies, flights, ref besideSamples, ref staySamples);
                else if (parts[i].InSpace)
                    AddHanging(flown, part, parts[i].Orbit >= 0 ? move.Told.Orbits[parts[i].Orbit] : (OrbitSegment?)null, bodies, hangStep);
                else if (parts[i].Orbit >= 0)
                    AddOwnOrbit(flown, part, move.Told.Orbits[parts[i].Orbit], bodies);
                else if (parts[i].Stands)
                    AddStanding(flown, part, PoseAt(flown, part.RecordedFrom), bodies);
                else
                {
                    int without = SampleAtTheNextBody(flown, move, i, part.RecordedUntil);
                    foreach (Turned each in Pieces(part))
                    {
                        if (left < 0 || each.Hurries != null && hurriedLeft <= 0)
                        {
                            notDrawnWindows.Add(new RivalUtWindow { StartUT = each.FromUT, EndUT = part.UntilUT });
                            break;
                        }
                        Turned piece = each;
                        AddRecorded(flown, ref piece, bodies, old, without, ref left);
                    }
                    if (without >= 0)
                        LeadOn(PartOf(move.Told, move.Flies, i + 1, drawnUntil).FromUT);
                }
            }
            AddEvents(flown, move);
            if (left < 0 || hurriedLeft <= 0)
                ParsekLog.WarnRateLimited(RivalFlight.LogTag, "launch-too-long-" + playbackId, "launch is shown in part only: player=" + header.PlayerId
                    + " rec=" + header.RecordingId + " parts=" + parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), 60.0);
        }

        private static List<T> Emptied<T>(List<T> into, int count)
        {
            if (into == null)
                return new List<T>(count);
            into.Clear();
            return into;
        }

        private void AddRecorded(RivalFlight flown, ref Turned part, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, List<TrackSection> old, int without, ref long left)
        {
            double from = part.RecordedFrom, until = part.RecordedUntil;
            for (int i = 0; i < flown.trackSections.Count; i++)
            {
                TrackSection section = flown.trackSections[i];
                // AddHurried writes the orbits.
                if (section.startUT >= until || section.endUT <= from || part.Hurries != null && IsOnOrbits(section))
                    continue;
                int at = trackSections.Count;
                TrackSection over = old != null && at < old.Count ? old[at] : default(TrackSection);
                double shownFrom = Math.Max(section.startUT, from), shownUntil = Math.Min(section.endUT, until);
                section.startUT = Math.Max(part.GameUT(section.startUT), part.FromUT);
                section.endUT = Math.Min(part.GameUT(section.endUT), part.UntilUT);
                section.frames = Samples(section.frames, over.frames, shownFrom, shownUntil, ref part, bodies, ref left);
                section.bodyFixedFrames = Samples(section.bodyFixedFrames, over.bodyFixedFrames, shownFrom, shownUntil, ref part, bodies, ref left);
                if (section.checkpoints != null)
                {
                    List<OrbitSegment> into = Emptied(over.checkpoints, section.checkpoints.Count);
                    AddOrbits(section.checkpoints, into, part, ref left);
                    section.checkpoints = into;
                }
                section.recordedCheckpoints = null;
                trackSections.Add(section);
                left--;
            }
            if (part.Hurries == null)
                AddOrbits(flown.flownOrbits, orbitSegments, part, ref left);
            for (int i = 0; i < flown.flownNotDrawn; i++)
            {
                RivalUtWindow window = flown.notDrawnWindows[i];
                if (window.StartUT >= until || window.EndUT <= from)
                    continue;
                left--;
                notDrawnWindows.Add(new RivalUtWindow { StartUT = Math.Max(part.GameUT(window.StartUT), part.FromUT), EndUT = Math.Min(part.GameUT(window.EndUT), part.UntilUT) });
            }

            if (part.Hurries != null)
            {
                AddHurried(flown, part, bodies, ref left);
                return;
            }
            int first = FirstAt(flown.points, from);
            AddEdge(flown, from, first, ref part, bodies);
            int k = first;
            for (; k < flown.points.Count && flown.points[k].ut <= until && k != without; k++, left--)
                AddPoint(part.Moved(flown.points[k], bodies));
            AddEdge(flown, until, k, ref part, bodies);
            if (until > flown.flightEndUT + SameDate)
                AddStanding(flown, part, PoseAfterTheEnd(flown, part, bodies), bodies, Math.Max(part.FromUT, flown.flightEndUT + part.By));
        }

        /// <summary>
        /// The sample with which a part ends where the ship is already told round another body, and the launch goes on to that
        /// body on orbits of its own: those are aimed anew, so the recorded place is far from them. -1 for none.
        /// </summary>
        private static int SampleAtTheNextBody(RivalFlight flown, RivalMove move, int i, double until)
        {
            int led = TrajectoryMath.FindOrbitSegmentIndex(flown.flownOrbits, until - 2.0 * SameDate);
            if (led < 0)
                return -1;
            int k = FirstAt(flown.points, until - SameDate);
            while (k < flown.points.Count && flown.points[k].ut <= until && flown.points[k].bodyName == flown.flownOrbits[led].bodyName)
                k++;
            if (k == 0 || k >= flown.points.Count || flown.points[k].ut > until)
                return -1;
            // A moment more round the first body may come before the orbit round the next.
            List<StandingLoopPart> parts = move.Flies.Parts;
            for (int next = i + 1; next < parts.Count && parts[next].Orbit >= 0; next++)
                if (move.Told.Orbits[parts[next].Orbit].bodyName == flown.points[k].bodyName)
                    return k;
            return -1;
        }

        // With that sample left out, the orbit that led there has the ship until the launch's own begins.
        private void LeadOn(double untilUT)
        {
            int last = orbitSegments.Count - 1;
            if (last < 0 || !(untilUT > orbitSegments[last].endUT) || untilUT - orbitSegments[last].endUT > 2.0 * SameDate)
                return;
            OrbitSegment led = orbitSegments[last];
            led.endUT = untilUT;
            orbitSegments[last] = led;
        }

        private static void AddOrbits(List<OrbitSegment> orbits, List<OrbitSegment> into, Turned part, ref long left)
        {
            for (int i = 0; i < orbits.Count; i++)
                if (orbits[i].startUT < part.RecordedUntil && orbits[i].endUT > part.RecordedFrom)
                {
                    into.Add(part.Moved(orbits[i]));
                    left--;
                }
        }

        // The samples of a section between two dates, and the one before and after them: the ship is drawn between two.
        private List<TrajectoryPoint> Samples(List<TrajectoryPoint> from, List<TrajectoryPoint> into, double startUT, double endUT,
            ref Turned part, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, ref long left)
        {
            if (from == null)
                return null;
            int first = Math.Max(0, FirstAt(from, startUT) - 1), last = Math.Min(from.Count - 1, FirstAt(from, endUT));
            into = Emptied(into, Math.Max(0, last - first + 1));
            if (part.Hurries != null)
            {
                AddHurried(from, first, last, into, part, bodies, ref left);
                return into;
            }
            for (int i = first; i <= last; i++, left--)
                into.Add(part.Moved(from[i], bodies));
            return into;
        }

        private static int FirstAt(List<TrajectoryPoint> points, double ut)
        {
            int low = 0, high = points.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (points[middle].ut < ut)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low;
        }

        private void AddPoint(TrajectoryPoint point)
        {
            if (points.Count == 0 || point.ut > points[points.Count - 1].ut)
                points.Add(point);
        }

        // Where a part ends between two samples of the flat list the next part's samples must not be flown towards. On an
        // orbit there is nothing between two samples to be found, and nothing reads them there.
        private void AddEdge(RivalFlight flown, double ut, int next, ref Turned part, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            if (next == 0 || next >= flown.points.Count || flown.points[next].ut == ut || TrajectoryMath.FindOrbitSegmentIndex(flown.flownOrbits, ut) >= 0)
                return;
            TrajectoryPoint? between = Between(flown.points[next - 1], flown.points[next], ut);
            if (between.HasValue)
                AddPoint(part.Moved(between.Value, bodies));
        }

        private static TrajectoryPoint? Between(TrajectoryPoint before, TrajectoryPoint after, double ut)
        {
            if (before.bodyName != after.bodyName)
                return null;
            double t = (ut - before.ut) / (after.ut - before.ut);
            TrajectoryPoint at = before;
            at.ut = ut;
            at.latitude += (after.latitude - before.latitude) * t;
            at.longitude = TrajectoryMath.LerpLongitudeDegrees(before.longitude, after.longitude, t);
            at.altitude += (after.altitude - before.altitude) * t;
            at.rotation = TrajectoryMath.PureSlerp(before.rotation, after.rotation, (float)t);
            return at;
        }

        // An orbit of the launch's own has no attitude of its own: the ship keeps the one it had to its path.
        private void AddOwnOrbit(RivalFlight flown, Turned part, OrbitSegment orbit, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            orbit.startUT = part.RecordedFrom;
            orbit.endUT = part.RecordedUntil;
            for (int i = 0; i < flown.flownOrbits.Count && (i == 0 || flown.flownOrbits[i].startUT <= part.RecordedFrom + SameDate); i++)
            {
                orbit.orbitalFrameRotation = flown.flownOrbits[i].orbitalFrameRotation;
                orbit.isPredicted = flown.flownOrbits[i].isPredicted;
            }
            orbit.isPredicted |= part.RecordedFrom > flown.flightEndUT - SameDate;
            foreach (Turned piece in Pieces(part))
            {
                if (piece.Hurries == null)
                    orbitSegments.Add(piece.Moved(orbit));
                else if (TryAddHurriedOrbit(piece, orbit, bodies, out List<TrajectoryPoint> samples))
                    samples.ForEach(AddPoint);
                else
                    notDrawnWindows.Add(new RivalUtWindow { StartUT = piece.FromUT, EndUT = piece.UntilUT });
            }
        }

        // Where the samples have the ship at a date, for one that waits there.
        private static TrajectoryPoint? PoseAt(RivalFlight flown, double ut)
        {
            List<TrajectoryPoint> samples = flown.points;
            if (samples.Count == 0)
                return null;
            int next = FirstAt(samples, ut);
            return next == 0 ? samples[0] : next == samples.Count ? samples[samples.Count - 1]
                : Between(samples[next - 1], samples[next], ut) ?? samples[next - 1];
        }

        // Past the end of the recording a ship stands where it was left; one that came down from an orbit since, where that
        // orbit ends. Said as a place of the recording, which the part then moves.
        private TrajectoryPoint? PoseAfterTheEnd(RivalFlight flown, Turned part, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            TrajectoryPoint? left = PoseAt(flown, double.PositiveInfinity);
            if (orbitSegments.Count == 0 || part.RecordedFrom < flown.flightEndUT - SameDate || orbitSegments[orbitSegments.Count - 1].endUT < part.FromUT - SameDate)
                return left;
            string body;
            double latitude, longitude, altitude;
            if (!TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(orbitSegments, orbitSegments[orbitSegments.Count - 1].endUT, name => bodies(name)?.Rotation,
                    out body, out latitude, out longitude, out altitude))
                return left;
            TrajectoryPoint foot = left ?? new TrajectoryPoint { rotation = Quaternion.identity };
            // Where that orbit ends it has all its turns, so what is said of it here has none but the one the part gives it.
            var back = part;
            if (TiltAt(part.Tilts, body).HasValue)
                return left;
            foot.bodyName = body;
            foot.latitude = latitude;
            foot.longitude = longitude - back.Longitude(0.0, body, bodies);
            foot.altitude = altitude;
            foot.recordedGroundClearance = double.NaN;
            return foot;
        }

        private void AddStanding(RivalFlight flown, Turned part, TrajectoryPoint? pose, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, double? sinceUT = null)
        {
            double since = sinceUT ?? part.FromUT;
            if (!pose.HasValue)
            {
                notDrawnWindows.Add(new RivalUtWindow { StartUT = since, EndUT = part.UntilUT });
                return;
            }
            TrajectoryPoint from = part.Moved(pose.Value, bodies);
            from.ut = since;
            from.velocity = Vector3.zero;
            TrajectoryPoint until = from;
            until.ut = part.UntilUT;
            AddPoint(from);
            AddPoint(until);
            trackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute, startUT = since, endUT = part.UntilUT,
                frames = new List<TrajectoryPoint> { from, until }, checkpoints = new List<OrbitSegment>(),
            });
        }

        // How far the ground turns between two samples of a ship that hangs in space, more where one launch would have more samples
        // than the most: it is drawn on the chord between two, which is 10 m off for 0.1 degrees where Duna's pull begins.
        private const double HangStepDegrees = 0.05;
        private const int MostHangSamples = 7200;

        private static double HangStep(RivalFlight flown, RivalMove move, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            double degrees = 0.0;
            foreach (StandingLoopPart part in move.Flies.Parts)
                if (part.InSpace)
                    degrees += part.Seconds * DegreesPerSecond(part.Orbit >= 0 ? move.Told.Orbits[part.Orbit].bodyName : PoseAt(flown, part.RecordedUT)?.bodyName, bodies);
            return Math.Max(HangStepDegrees, degrees / MostHangSamples);
        }

        private static double DegreesPerSecond(string body, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            double day = body == null ? 0.0 : Math.Abs(bodies(body)?.Rotation.RotationPeriod ?? 0.0);
            return day > 0.0 ? 360.0 / day : 0.0;
        }

        // A place in space goes back over the ground as fast as that turns on.
        private void AddHanging(RivalFlight flown, Turned part, OrbitSegment? orbit, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, double step)
        {
            TrajectoryPoint? pose = PoseAt(flown, part.RecordedFrom);
            if (orbit.HasValue)
            {
                OrbitSegment there = orbit.Value;
                there.startUT = part.RecordedFrom - 1.0;
                there.endUT = part.RecordedFrom + 1.0;
                string body;
                double latitude, longitude, altitude;
                if (TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(new List<OrbitSegment> { there }, part.RecordedFrom, name => bodies(name)?.Rotation,
                        out body, out latitude, out longitude, out altitude))
                    pose = new TrajectoryPoint
                    {
                        bodyName = body, latitude = latitude, longitude = longitude, altitude = altitude,
                        rotation = pose?.rotation ?? Quaternion.identity, recordedGroundClearance = double.NaN,
                    };
                else
                    pose = null;
            }
            if (!pose.HasValue)
            {
                notDrawnWindows.Add(new RivalUtWindow { StartUT = part.FromUT, EndUT = part.UntilUT });
                return;
            }
            TrajectoryPoint at = pose.Value;
            at.ut = part.RecordedFrom;
            at.velocity = Vector3.zero;
            double lasts = part.UntilUT - part.FromUT;
            int steps = (int)Math.Max(1.0, Math.Min(MostHangSamples, Math.Ceiling(lasts * DegreesPerSecond(at.bodyName, bodies) / step)));
            var frames = new List<TrajectoryPoint>(steps + 1);
            for (int i = 0; i <= steps; i++)
            {
                TrajectoryPoint sample = part.Until(part.FromUT + lasts * i / steps).Moved(at, bodies);
                frames.Add(sample);
                AddPoint(sample);
            }
            trackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = part.FromUT, endUT = part.UntilUT,
                frames = frames, checkpoints = new List<OrbitSegment>(),
            });
        }

        // What happened to the craft happens at the same recorded date, and what happened in a stretch that is left out
        // has happened when the next one begins. Laps flown once more are flown before the date goes back.
        private void AddEvents(RivalFlight flown, RivalMove move)
        {
            List<StandingLoopPart> parts = move.Flies.Parts;
            var soonest = new double[parts.Count];
            soonest[parts.Count - 1] = parts[parts.Count - 1].RecordedUT;
            for (int i = parts.Count - 2; i >= 0; i--)
                soonest[i] = Math.Min(parts[i].RecordedUT, soonest[i + 1]);
            int at = 0;
            foreach (PartEvent happened in flown.partEvents)
            {
                while (at + 1 < parts.Count && soonest[at + 1] <= happened.ut)
                    at++;
                if (happened.eventType == PartEventType.InventoryPartPlaced && move.Hides?.Contains(happened.partPersistentId) == true)
                    continue;
                PartEvent moved = happened;
                double when = parts[at].AfterSeconds + (happened.ut - parts[at].RecordedUT);
                moved.ut = move.Told.WhenAt(move.Flies, at + 1 < parts.Count ? Math.Min(when, parts[at + 1].AfterSeconds) : when);
                partEvents.Add(moved);
            }
            if (move.Hides == null)
                return;
            // Taken away before the ship is first drawn. Nothing recorded brings them back but the placing of a part.
            double first = partEvents.Count > 0 ? Math.Min(startUT, partEvents[0].ut) : startUT;
            partEvents.InsertRange(0, move.Hides.ConvertAll(pid => new PartEvent
                { ut = first, partPersistentId = pid, eventType = PartEventType.InventoryPartRemoved, partName = "" }));
        }
    }
}
