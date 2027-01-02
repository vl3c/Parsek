using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// A rival's ship beside a station of his (<see cref="StandingLoopBeside"/>). The station is what his own flights left in
    /// this game's view of him, at the place it is drawn at; one that this game does not show is taken from the row. No vessel
    /// of the local game is ever asked for, whatever its id: what is written here is a path over the ground like any other,
    /// with nothing in it that a scene could look up.
    /// </summary>
    internal sealed partial class RivalFlight
    {
        /// <summary>The rival's own flight with that recording id; null for one that is not here.</summary>
        internal delegate RivalFlight FlightOf(string playerId, string recordingId);

        // As far as the own game takes a ship over to a station from its own path (StationLeaveBlend.MaxGapMeters).
        internal const double NearMeters = 50000.0;

        // The stations this copy was written beside, and whether their files were open then: how one is turned is in the file.
        private List<KeyValuePair<RivalFlight, bool>> besides;

        /// <summary>Whether a station's files were opened or closed since this copy was written beside it.</summary>
        internal bool IsBesideAnother
        {
            get
            {
                for (int i = 0; besides != null && i < besides.Count; i++)
                    if (besides[i].Key.HasPayload != besides[i].Value)
                        return true;
                return false;
            }
        }

        private struct BesideStation
        {
            /// <summary>Where it is drawn, and where the row has it: the ship's own path was aimed at the second.</summary>
            internal BallisticExtrapolator.TwoBodyOrbit Orbit, Told;
            /// <summary>Where it was when the ship was recorded; for a path that moves along with it.</summary>
            internal BallisticExtrapolator.TwoBodyOrbit? Then;
            internal Vector3d ThenOffset;
            /// <summary>The recorded dates between which the ship slides over to it, or back from it.</summary>
            internal double? SlidesFromUT, SlidesUntilUT;
            internal bool SlidesBack;
            /// <summary>How far beside its own path it circles, as recorded.</summary>
            internal StationAside? Aside;
            /// <summary>How it slides over where that is no plain slide.</summary>
            internal StationWayIn? WayIn;
            /// <summary>The way round it slides back, in space.</summary>
            internal StationWayRound Round;
            /// <summary>How far ahead of the ship's clock its path has the station it moves with.</summary>
            internal double? AheadSeconds;
            internal TrajectoryMath.AxisTurn? Tilt;
            /// <summary>What the ship flies on its way there in place of the recording.</summary>
            internal BallisticExtrapolator.TwoBodyOrbit? Aimed;
            internal TrajectoryMath.BoundaryFrame.BodyRotation Turns;
            internal string BodyName;
            /// <summary>Of <see cref="Orbit"/>.</summary>
            internal OrbitSegment Elements;
            /// <summary>What it is drawn moved by on that orbit, along the orbit's axes (<see cref="OrbitPointJoin"/>).</summary>
            internal Vector3d Joined;
            /// <summary>To its path; all 0 for nothing known, and it flies nose first then.</summary>
            internal Quaternion ToItsPath;

            /// <summary>Goes by the clock of the ship.</summary>
            internal bool ByShipsClock;
            /// <summary>The way in along its orbit, and the ship's places beside it after that.</summary>
            internal LoopStationApproachFrame? Way;

            // The station of the ship's own clock, which runs ahead or behind where the ship hurries.
            internal double ToldUT(in Turned part, double ut)
                => AheadSeconds.HasValue ? part.ClockUT(ut) + AheadSeconds.Value : ByShipsClock ? part.ClockUT(ut) : ut;

            internal void KeepItsWayRound(in Turned part)
            {
                if (!SlidesBack || Aside.HasValue || !SlidesFromUT.HasValue || !Then.HasValue)
                    return;
                double degrees = part.Turn;
                TrajectoryMath.AxisTurn? tilt = Tilt;
                TrajectoryMath.AxisTurn turn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), degrees);
                Round = new StationWayRound(Then.Value, Told, SlidesFromUT.Value, ToldUT(part, part.FromUT) + SlidesFromUT.Value - part.RecordedAt(part.FromUT),
                    v => turn.Rotate(tilt?.Rotate(v) ?? v));
            }

            // In the axes of the body's own transform, y up its axis, at a date: where the orbit has it at the first one, over the
            // ground of the second.
            internal void At(double orbitUT, double ut, out Vector3d place, out Quaternion attitude) => At(orbitUT, ut, out place, out attitude, out _);

            internal void At(double orbitUT, double ut, out Vector3d place, out Quaternion attitude, out Vector3d itsSpeed)
            {
                Vector3d at = Orbit.GetPositionAtUT(orbitUT), speed = Orbit.GetPositionAtUT(orbitUT + 0.5) - Orbit.GetPositionAtUT(orbitUT - 0.5);
                double turned = TrajectoryMath.BoundaryFrame.RotationAngleDegAt(Turns, ut) * (Math.PI / 180.0), cos = Math.Cos(turned), sin = Math.Sin(turned);
                place = OverTheGround(at + OrbitPointJoin.ToFrame(Joined, at, speed), cos, sin);
                itsSpeed = OverTheGround(speed, cos, sin);
                Vector3 forward = (Vector3)itsSpeed.normalized, up = (Vector3)OverTheGround(at, cos, sin).normalized;
                bool isKnown = ToItsPath.x != 0f || ToItsPath.y != 0f || ToItsPath.z != 0f || ToItsPath.w != 0f;
                // As the scenes turn a ghost on an orbit (ParsekFlight.ComputeOrbitalRotation).
                attitude = isKnown ? TrajectoryMath.PureMultiply(TrajectoryMath.PureLookRotation(forward, up), ToItsPath)
                    : TrajectoryMath.PureLookRotation(forward, Vector3.up);
            }

            // The same of a place in space that was recorded, turned with the launch.
            internal Vector3d Turned(Vector3d recorded, double degrees, double ut)
            {
                double turned = (TrajectoryMath.BoundaryFrame.RotationAngleDegAt(Turns, ut) - degrees) * (Math.PI / 180.0);
                return OverTheGround(recorded, Math.Cos(turned), Math.Sin(turned));
            }

            internal StationAside AsideAt(in Turned part, double ut)
            {
                Vector3d from = Aside.Value.From, to = Aside.Value.To;
                return new StationAside(Turned(Tilt?.Rotate(from) ?? from, part.Turn, ut), Turned(Tilt?.Rotate(to) ?? to, part.Turn, ut));
            }

            private static Vector3d OverTheGround(Vector3d v, double cos, double sin) => new Vector3d(v.x * cos + v.y * sin, v.z, v.y * cos - v.x * sin);
        }

        private bool TryFindStation(StandingLoopBeside beside, OrbitSegment told, List<StandingLoopTilt> tilts, double fromUT, double untilUT,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, FlightOf flights, out BesideStation station)
        {
            station = new BesideStation { BodyName = told.bodyName, Elements = told, ByShipsClock = beside.ByShipsClock };
            TrajectoryMath.BoundaryFrame.BodyRotation? body = bodies(told.bodyName)?.Rotation;
            if (!body.HasValue || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(told, body.Value.GravParameter, out station.Orbit))
                return false;
            station.Turns = body.Value;
            station.Told = station.Orbit;
            station.Tilt = TiltAt(tilts, told.bodyName);
            if (beside.Then.HasValue)
            {
                if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(beside.Then.Value, body.Value.GravParameter, out BallisticExtrapolator.TwoBodyOrbit then))
                    return false;
                station.Then = then;
                station.ThenOffset = new Vector3d(beside.ThenX, beside.ThenY, beside.ThenZ);
                station.SlidesFromUT = beside.SlidesFromUT;
                station.SlidesUntilUT = beside.SlidesUntilUT;
                station.SlidesBack = beside.SlidesBack;
                station.Aside = beside.Aside;
                station.WayIn = beside.WayIn;
                station.AheadSeconds = beside.AheadSeconds;
            }
            if (beside.Along.Count > 1)
                station.Way = new LoopStationApproachFrame { ReanchoredFrames = SamplesOf(beside.Along), BesideFrames = beside.Places.Count > 0 ? SamplesOf(beside.Places) : null };
            RivalFlight left = beside.RecordingId == null ? null : flights?.Invoke(header.PlayerId, beside.RecordingId);
            if (left == null)
                return true;
            besides = besides ?? new List<KeyValuePair<RivalFlight, bool>>();
            if (!besides.Exists(b => b.Key == left))
                besides.Add(new KeyValuePair<RivalFlight, bool>(left, left.HasPayload));
            RivalFlightHeader of = left.header;
            OrbitSegment itsOrbit = RivalLeftover.OrbitOf(of, fromUT, untilUT);
            if (!of.LeftoverUntilUT.HasValue || fromUT < of.EndUT || untilUT > of.LeftoverUntilUT.Value || RivalLeftover.StandsOnGround(of) || of.TerminalOrbitBody != told.bodyName
                || !BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(itsOrbit, body.Value.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                return true;
            // A station that has gone round to another place since is not the one the launch was timed to.
            double middle = 0.5 * (fromUT + untilUT);
            if (!((orbit.GetPositionAtUT(middle) - station.Orbit.GetPositionAtUT(middle)).magnitude <= NearMeters))
                return true;
            station.Orbit = orbit;
            station.Elements = itsOrbit;
            if (left.HasPayload && left.orbitSegments.Count > 0)
            {
                OrbitSegment drawnOn = left.orbitSegments[left.orbitSegments.Count - 1];
                station.ToItsPath = drawnOn.orbitalFrameRotation;
                if (OrbitPointJoin.TryBuild(drawnOn, new OrbitJoinRequest { Rec = left }, bodies, out OrbitPointJoin join))
                    station.Joined = join.OffsetAt(middle);
            }
            return true;
        }

        private static List<TrajectoryPoint> SamplesOf(List<StandingLoopPlace> places) => places.ConvertAll(p => new TrajectoryPoint
        {
            ut = p.RecordedUT, latitude = p.X, longitude = p.Y, altitude = p.Z, rotation = new Quaternion(p.RotationX, p.RotationY, p.RotationZ, p.RotationW),
        });

        // The station a ship comes over from.
        private sealed class FromStation
        {
            internal StandingLoopBeside Beside;
            internal BesideStation Where;
        }

        private void AddBeside(RivalFlight flown, Turned part, StandingLoopWayShip ship, StandingLoopBeside beside, OrbitSegment? on, StandingLoopLaunch launch, bool isDocked,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, FlightOf flights, ref int samplesLeft, ref int staySamplesLeft)
        {
            var dates = new List<double>();
            BesideStation station;
            bool isKnown = TryFindStation(beside, launch.Orbits[beside.Orbit], part.Tilts, part.FromUT, part.UntilUT, bodies, flights, out station);
            if (isKnown && on.HasValue)
            {
                isKnown = BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(on.Value, station.Turns.GravParameter, out BallisticExtrapolator.TwoBodyOrbit aimed) && on.Value.bodyName == station.BodyName;
                station.Aimed = aimed;
            }
            if (isKnown)
                station.KeepItsWayRound(part);
            FromStation from = null;
            if (isKnown && beside.From > 0)
            {
                from = new FromStation { Beside = ship.Besides[beside.From - 1] };
                isKnown = TryFindStation(from.Beside, launch.Orbits[from.Beside.Orbit], part.Tilts, part.FromUT, part.UntilUT, bodies, flights, out from.Where) && from.Where.BodyName == station.BodyName;
                // It comes from its own path, aimed at where the station was before a push.
                if (from.Beside.Then.HasValue)
                    from.Where.Aimed = station.Aimed;
                if (isKnown)
                    from.Where.KeepItsWayRound(part);
            }
            if (isKnown && isDocked && StaySamples(part, station) > staySamplesLeft - 3 && TryAddStay(part, beside, station))
                return;
            // How long it flies beside a station is told of a launch by what is left for that alone (LaunchStretchReader.BesideSamples).
            if (!isKnown || !TryFindDates(flown, part, beside, station, isDocked, isDocked ? staySamplesLeft : samplesLeft, dates))
            {
                notDrawnWindows.Add(new RivalUtWindow { StartUT = part.FromUT, EndUT = part.UntilUT });
                return;
            }
            if (isDocked)
                staySamplesLeft -= dates.Count;
            else
                samplesLeft -= dates.Count;
            var frames = new List<TrajectoryPoint>(dates.Count);
            foreach (double ut in dates)
            {
                TrajectoryPoint? sample = Beside(flown, ref part, beside, station, isDocked ? part.RecordedFrom : part.RecordedAt(ut), ut, isDocked, bodies, from);
                if (!sample.HasValue)
                    continue;
                TrajectoryPoint at = sample.Value;
                if (!isDocked)
                    at.velocity = RecordedVelocity(flown, part.RecordedAt(ut));
                frames.Add(at);
                AddPoint(at);
            }
            if (frames.Count == 0)
            {
                notDrawnWindows.Add(new RivalUtWindow { StartUT = part.FromUT, EndUT = part.UntilUT });
                return;
            }
            // Its own game draws the way between two samples by what it did there: on a curve where it coasts or burns in space, straight
            // on an approach (CoastArcScope). Beside the station it is in space.
            SegmentEnvironment During(int before)
            {
                double middle = frames.Count < 2 ? double.NaN : part.RecordedAt((frames[before].ut + frames[before + 1].ut) * 0.5);
                int at = isDocked || middle >= beside.ComesFromUT ? -1 : flown.trackSections.FindIndex(s => s.startUT <= middle && s.endUT >= middle);
                return at < 0 ? SegmentEnvironment.ExoBallistic : flown.trackSections[at].environment;
            }
            double since = part.FromUT;
            int first = 0;
            for (int i = 1, last = Math.Max(1, frames.Count - 1); i <= last; i++)
            {
                SegmentEnvironment during = During(i - 1);
                if (i < last && During(i) == during)
                    continue;
                double until = i == last ? part.UntilUT : frames[i].ut;
                trackSections.Add(new TrackSection
                {
                    environment = during, referenceFrame = ReferenceFrame.Absolute, startUT = since, endUT = until,
                    frames = frames.GetRange(first, Math.Min(i, frames.Count - 1) - first + 1), checkpoints = new List<OrbitSegment>(),
                });
                since = until;
                first = i;
            }
        }

        // As it was recorded: who reads it turns it onto the path itself (CoastArc.TryReadBurnKick).
        private static Vector3 RecordedVelocity(RivalFlight flown, double ut)
        {
            List<TrajectoryPoint> samples = flown.points;
            int next = FirstAt(samples, ut);
            if (next == 0 || next == samples.Count)
                return samples.Count == 0 ? Vector3.zero : samples[Math.Min(next, samples.Count - 1)].velocity;
            TrajectoryPoint before = samples[next - 1], after = samples[next];
            return before.velocity + (after.velocity - before.velocity) * (float)((ut - before.ut) / (after.ut - before.ut));
        }

        private static double StaySamples(in Turned part, in BesideStation station)
        {
            double wide = Math.Min(station.Orbit.GetPositionAtUT(part.FromUT).magnitude, station.Orbit.GetPositionAtUT(part.UntilUT).magnitude);
            return (part.UntilUT - part.FromUT) / LoopStationAnchor.BesideStepSeconds(wide, station.Turns.GravParameter);
        }

        // On its own path the ship has the samples of the recording; beside the station more, so that the two do not shake.
        private static bool TryFindDates(RivalFlight flown, in Turned part, StandingLoopBeside beside, in BesideStation station, bool isDocked, int most, List<double> dates)
        {
            double from = part.FromUT;
            if (!isDocked && beside.ComesFromUT.HasValue && beside.ComesFromUT.Value > part.RecordedFrom)
            {
                from = Math.Min(part.UntilUT, part.GameUT(beside.ComesFromUT.Value));
                dates.Add(part.FromUT);
                double step = part.Hurries == null ? double.PositiveInfinity : HurryStep(part);
                for (int i = FirstAt(flown.points, part.RecordedFrom); i < flown.points.Count && dates[dates.Count - 1] < from && dates.Count < most; i++)
                {
                    double next = Math.Min(from, part.GameUT(flown.points[i].ut));
                    while (next - dates[dates.Count - 1] > step && dates.Count < most)
                        dates.Add(dates[dates.Count - 1] + step);
                    if (next > dates[dates.Count - 1] && next < from)
                        dates.Add(next);
                }
            }
            double lasts = part.UntilUT - from;
            if (lasts > 0.0)
            {
                double wide = Math.Min(station.Orbit.GetPositionAtUT(from).magnitude, station.Orbit.GetPositionAtUT(part.UntilUT).magnitude);
                double steps = Math.Max(1.0, Math.Ceiling(lasts / LoopStationAnchor.BesideStepSeconds(wide, station.Turns.GravParameter)));
                if (!(steps + dates.Count < most))
                    return false;
                for (int i = 0; i < (int)steps; i++)
                    dates.Add(from + lasts * i / steps);
            }
            dates.Add(part.UntilUT);
            return dates.Count < most;
        }

        private static TrajectoryPoint? Beside(RivalFlight flown, ref Turned part, StandingLoopBeside beside, in BesideStation station, double recordedUT, double ut,
            bool isDocked, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, FromStation comesFrom = null)
            => TryPlaceBeside(flown, ref part, beside, station, recordedUT, ut, isDocked, bodies, comesFrom, out Vector3d at, out Quaternion rotation) ? OverGround(station, ut, at, rotation) : null;

        private static bool TryPlaceBeside(RivalFlight flown, ref Turned part, StandingLoopBeside beside, in BesideStation station, double recordedUT, double ut,
            bool isDocked, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, FromStation comesFrom, out Vector3d at, out Quaternion rotation)
        {
            double there = !beside.ComesFromUT.HasValue || isDocked ? 1.0
                : LoopStationAnchor.Smoothstep((recordedUT - beside.ComesFromUT.Value) / (beside.ComesUntilUT.Value - beside.ComesFromUT.Value));
            double still = !beside.LeavesFromUT.HasValue || isDocked ? 1.0
                : 1.0 - LoopStationAnchor.Smoothstep((recordedUT - beside.LeavesFromUT.Value) / (beside.LeavesUntilUT.Value - beside.LeavesFromUT.Value));
            at = Vector3d.zero;
            rotation = Quaternion.identity;
            // Along the orbit the ship has the attitude it has on its own path. Docked it stands at the last of its places.
            bool isOnItsWay = station.Way.HasValue && !isDocked;
            bool isOwnKnown = (there < 1.0 || still < 1.0 || isOnItsWay) && (comesFrom != null
                ? TryPlaceBeside(flown, ref part, comesFrom.Beside, comesFrom.Where, recordedUT, ut, false, bodies, null, out at, out rotation)
                : TryOwnPath(flown, ref part, station, recordedUT, ut, bodies, out at, out rotation));
            if (there > 0.0 || !isOwnKnown)
            {
                if (beside.Places.Count == 0 && !station.Way.HasValue)
                    return false;
                Vector3d ownPlace = at;
                Quaternion ownAttitude = rotation;
                station.At(station.ByShipsClock ? part.ClockUT(ut) : ut, ut, out Vector3d place, out Quaternion attitude, out Vector3d speed);
                PlaceAt(beside.Places, recordedUT, out Vector3d offset, out Quaternion turned);
                if (isOnItsWay)
                {
                    LoopStationApproachFrame way = station.Way.Value;
                    way.PositionUT = recordedUT;
                    if (!LoopStationAnchor.TryResolveAlongOrbit(way, place.xzy, speed.xzy, attitude, ownAttitude, out offset, out turned))
                        return false;
                }
                if (isOwnKnown && still < 1.0)
                {
                    // Where the station would be if the ship were on its own path.
                    Quaternion was = TrajectoryMath.PureMultiply(ownAttitude, TrajectoryMath.PureInverse(turned));
                    Vector3d from = TrajectoryMath.ResolveRelativePlaybackPosition(ownPlace, was, -offset.x, -offset.y, -offset.z);
                    if ((from - place).magnitude <= NearMeters)
                    {
                        place = LoopStationAnchor.BlendPosition(from, place, still);
                        attitude = LoopStationAnchor.BlendRotation(was, attitude, still);
                    }
                }
                LoopStationAnchor.ResolveLiveAnchoredPose(place, attitude, offset, turned, out at, out rotation);
                if (isOwnKnown && there < 1.0)
                {
                    at = LoopStationAnchor.BlendPosition(ownPlace, at, there);
                    rotation = LoopStationAnchor.BlendRotation(ownAttitude, rotation, there);
                }
            }
            return true;
        }

        private static TrajectoryPoint? OverGround(in BesideStation station, double ut, Vector3d at, Quaternion rotation)
        {
            double far = at.magnitude;
            if (!(far > 0.0) || RacePayloadLimits.IsBad(far))
                return null;
            return new TrajectoryPoint
            {
                ut = ut, bodyName = station.BodyName, latitude = Math.Asin(at.y / far) * (180.0 / Math.PI), longitude = Math.Atan2(at.z, at.x) * (180.0 / Math.PI),
                altitude = far - station.Turns.Radius, rotation = rotation, velocity = Vector3.zero, recordedGroundClearance = double.NaN,
            };
        }

        // As the recording has it, turned, and moved with the station it was aimed at (StationApproachCoast).
        private static bool TryOwnPath(RivalFlight flown, ref Turned part, in BesideStation station, double recordedUT, double ut,
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies, out Vector3d place, out Quaternion attitude)
        {
            place = Vector3d.zero;
            attitude = Quaternion.identity;
            TrajectoryPoint? own = PoseAt(flown, recordedUT);
            if (station.Aimed.HasValue && TryAttitudeOnOrbit(flown, station, part.Turn, recordedUT, ut, out attitude))
            {
                place = station.Turned(station.Aimed.Value.GetPositionAtUT(recordedUT), part.Turn, ut);
                return true;
            }
            if (!own.HasValue || own.Value.bodyName != station.BodyName)
                return false;
            // A part that hurries moves each date by itself.
            Turned now = part.AtRecorded(recordedUT);
            TrajectoryPoint moved = part.Hurries == null ? part.Moved(own.Value, bodies) : now.Moved(own.Value, bodies);
            attitude = moved.rotation;
            if (station.Aimed.HasValue)
            {
                place = station.Turned(station.Aimed.Value.GetPositionAtUT(recordedUT), part.Turn, ut);
                return true;
            }
            Vector3d z = TrajectoryMath.BoundaryFrame.BodyFixedCartesian(moved.latitude, moved.longitude, moved.altitude, station.Turns.Radius);
            place = new Vector3d(z.x, z.z, z.y);
            if (station.Then.HasValue)
            {
                Vector3d then = station.Then.Value.GetPositionAtUT(recordedUT) + station.ThenOffset;
                // Its own game moves it with that one too.
                double at = station.ToldUT(part, ut);
                then = station.Tilt?.Rotate(then) ?? then;
                Vector3d itsPlace = station.Told.GetPositionAtUT(at), was = station.Turned(then, part.Turn, ut), there = station.Turned(itsPlace, 0.0, ut);
                if (station.Aside.HasValue)
                {
                    StationAside aside = station.AsideAt(part, ut);
                    double slid = ShareSlid(station, recordedUT);
                    // Up to where it leaves the station it is moved along with it. The way back begins where its own path is by then.
                    place = station.SlidesBack ? aside.Moved(place + (there - was), slid)
                        : recordedUT > station.SlidesFromUT.Value ? aside.MovedFromStation(place, was, 1.0 - slid) : place + (there - was);
                }
                else if (station.WayIn.HasValue && station.SlidesFromUT.HasValue)
                {
                    double meets = station.WayIn.Value.MeetingUT;
                    Vector3d thenMet = station.Then.Value.GetPositionAtUT(meets) + station.ThenOffset;
                    thenMet = station.Turned(station.Tilt?.Rotate(thenMet) ?? thenMet, part.Turn, ut);
                    place = StationWayIn.Moved(place, was, there, thenMet, station.Turned(station.Told.GetPositionAtUT(at + meets - recordedUT), 0.0, ut),
                        recordedUT, station.SlidesFromUT.Value, station.SlidesUntilUT.Value, station.WayIn.Value);
                }
                else if (!station.SlidesFromUT.HasValue)
                    place += there - was;
                else if (station.Round == null)
                    place = StationSlide.SlidOver(place, was, there, ShareSlid(station, recordedUT));
                else
                {
                    // Over the ground y and z change places, and so does the way round (OverTheGround).
                    double degrees = station.Round.DegreesAt(recordedUT, TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), part.Turn).Rotate(then), itsPlace);
                    place = StationSlide.SlidOver(place, was, there, ShareSlid(station, recordedUT), station.Turned(station.Round.Axis, 0.0, ut), -degrees);
                }
            }
            return true;
        }

        private static double ShareSlid(in BesideStation station, double recordedUT)
        {
            double slid = StationHurry.Eased((recordedUT - station.SlidesFromUT.Value) / (station.SlidesUntilUT.Value - station.SlidesFromUT.Value));
            return station.SlidesBack ? 1.0 - slid : slid;
        }

        private const double SoonOnItsOrbitSeconds = 10.0;

        // Where the recording has no samples the ship has the attitude its recorded orbit was given.
        private static bool TryAttitudeOnOrbit(RivalFlight flown, in BesideStation station, double turnDegrees, double recordedUT, double ut, out Quaternion attitude)
        {
            attitude = Quaternion.identity;
            string body = station.BodyName;
            int at = flown.orbitSegments.FindIndex(s => s.startUT <= recordedUT && s.endUT >= recordedUT && s.bodyName == body);
            if (at < 0) // a stretch may begin some seconds before its recorded orbit does
                at = flown.orbitSegments.FindIndex(s => s.startUT > recordedUT && s.startUT <= recordedUT + SoonOnItsOrbitSeconds && s.bodyName == body);
            if (at < 0)
                return false;
            Quaternion toItsPath = flown.orbitSegments[at].orbitalFrameRotation;
            if (toItsPath.x == 0f && toItsPath.y == 0f && toItsPath.z == 0f && toItsPath.w == 0f)
                return false;
            BallisticExtrapolator.TwoBodyOrbit on = station.Aimed.Value;
            Vector3d forward = station.Turned(on.GetPositionAtUT(recordedUT + 0.5) - on.GetPositionAtUT(recordedUT - 0.5), turnDegrees, ut);
            attitude = TrajectoryMath.PureMultiply(
                TrajectoryMath.PureLookRotation((Vector3)forward.normalized, (Vector3)station.Turned(on.GetPositionAtUT(recordedUT), turnDegrees, ut).normalized), toItsPath);
            return true;
        }

        // At the station itself where nothing was recorded beside it.
        private static void PlaceAt(List<StandingLoopPlace> places, double ut, out Vector3d offset, out Quaternion rotation)
        {
            offset = Vector3d.zero;
            rotation = Quaternion.identity;
            if (places.Count == 0)
                return;
            int next = 0;
            while (next < places.Count && places[next].RecordedUT <= ut)
                next++;
            StandingLoopPlace a = places[Math.Max(0, next - 1)], b = places[Math.Min(places.Count - 1, next)];
            double t = b.RecordedUT > a.RecordedUT ? Math.Max(0.0, Math.Min(1.0, (ut - a.RecordedUT) / (b.RecordedUT - a.RecordedUT))) : 0.0;
            offset = new Vector3d(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
            rotation = TrajectoryMath.PureSlerp(new Quaternion(a.RotationX, a.RotationY, a.RotationZ, a.RotationW),
                new Quaternion(b.RotationX, b.RotationY, b.RotationZ, b.RotationW), (float)t);
        }
    }
}
