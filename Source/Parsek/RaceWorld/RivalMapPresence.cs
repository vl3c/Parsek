using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    internal enum RivalMapKind : byte
    {
        /// <summary>Nothing on the map.</summary>
        None = 0,
        /// <summary>On an orbit: stock's icon and line.</summary>
        Orbit,
        /// <summary>Between the last recorded point and an orbit that begins later.</summary>
        Slide,
        /// <summary>On the pad, in the air or on the ground.</summary>
        Sample,
    }

    /// <summary>Where one flight stands on the map at one moment.</summary>
    internal struct RivalMapPlace
    {
        public RivalMapKind PlaceKind;
        /// <summary>For an orbit and a slide.</summary>
        public OrbitSegment Segment;
        /// <summary>For a slide: where it begins.</summary>
        public double LastPointUT;
        /// <summary>For a sample.</summary>
        public TrajectoryPoint Sample;

        public string BodyName => PlaceKind == RivalMapKind.Sample ? Sample.bodyName : Segment.bodyName;
    }

    /// <summary>The map vessels of one scene, by their persistent id.</summary>
    internal interface IRivalMapVessels
    {
        bool TryCreate(RivalFlight flight, RivalMapPlace place, double ut, PlaybackTrajectoryStyle style, out uint pid);
        /// <summary>False once something else has destroyed it.</summary>
        bool IsAlive(uint pid);
        void SetOrbit(uint pid, OrbitSegment segment);
        void ApplyStyle(uint pid, PlaybackTrajectoryStyle style);
        /// <summary>When the ship left: stock counts its mission time from it.</summary>
        void SetLaunch(uint pid, double launchUT, double ut);
        /// <param name="sceneEnds">Stock's map camera may be half gone: leave it alone.</param>
        void Remove(uint pid, string reason, bool sceneEnds);
    }

    /// <summary>
    /// The rivals on the map (design 7.7): one icon per flight from its pad to its landing, in the rival's
    /// name and color, and stock's orbit line while it is in orbit. Each is a ghost map vessel of the shared
    /// service (<see cref="GhostMapVessels"/>) under the rival's name as owner, so every guard that keeps an
    /// own ghost out of the save and out of the player's hands holds for it too. It is in none of
    /// <see cref="GhostMapPresence"/>'s own lists: a rename there rewrites every name without the rival's.
    /// <para>The vessel is always built on an orbit. Where the flight is not on one, the icon placement pass
    /// puts the icon at the pose given here (<see cref="TryGetPose"/>).</para>
    /// </summary>
    internal sealed class RivalMapPresence : IForeignGhostPose
    {
        /// <summary>As the Tracking Station's own.</summary>
        internal const double TickSeconds = 0.25;

        /// <summary>A map vessel is a whole stock vessel, so a scene that begins among many flights builds
        /// them over some ticks.</summary>
        internal const int MaxCreatesPerTick = 2;
        internal const double ListSeconds = 3.0;

        /// <summary>How long a flight whose turn threw stays off the map. The other flights go on.</summary>
        internal const double PauseSeconds = 10.0;

        // The slack of the own ghosts' placement at the first and last sample.
        private const double EndSlackSeconds = 1e-6;

        private sealed class Entry
        {
            internal RivalFlight Flight;
            internal PlaybackTrajectoryStyle Style;
            internal int SampleIndex = -1;
            /// <summary>0 while there is no vessel.</summary>
            internal uint Pid;
            /// <summary>The start of the segment the vessel is on, NaN for none.</summary>
            internal double OrbitStartUT = double.NaN;
            /// <summary>What the vessel counts its mission time from, NaN for not said yet.</summary>
            internal double LaunchUT = double.NaN;
            internal bool CannotBuild;
            /// <summary>Until then, on the clock of the ticks, it is off the map because its turn threw.</summary>
            internal double PausedUntil = double.NegativeInfinity;
            /// <summary>Since then, on the same clock, it has a vessel and is nowhere; NaN for not so.</summary>
            internal double NowhereSince = double.NaN;
        }

        private readonly List<Entry> entries = new List<Entry>();
        private readonly Dictionary<string, Entry> byId = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Func<string, bool> isShown;
        private readonly Func<string, bool> isOnMap;
        private readonly IRivalMapVessels vessels;
        private double now = double.NegativeInfinity;
        private double nextTick = double.NegativeInfinity;
        private double nextList = double.NegativeInfinity;
        private bool listIsOld;

        /// <param name="isOnMap">False for a rival whose filter button is off: the vessels stay and stock's filter hides them.</param>
        /// <param name="vessels">Null for those of the game.</param>
        internal RivalMapPresence(IReadOnlyList<RivalFlight> flights, RivalStyleSource styles, Func<string, bool> isShown,
            Func<string, bool> isOnMap, IRivalMapVessels vessels = null)
        {
            this.isShown = isShown;
            this.isOnMap = isOnMap;
            this.vessels = vessels ?? new StockVessels();
            foreach (RivalFlight flight in flights)
            {
                // Own debris has no map vessel either.
                if (!flight.Playable || flight.Header.IsDebris)
                    continue;
                var entry = new Entry { Flight = flight, Style = styles.StyleOf(flight) };
                entries.Add(entry);
                byId[flight.RecordingId] = entry;
            }
            GhostMapVessels.RegisterForeignPoseProvider(this);
        }

        /// <summary>How many rivals' vessels are on the map.</summary>
        internal int Count { get; private set; }

        /// <summary>How many of them are this rival's, filtered or not, as stock counts its own types.</summary>
        internal int CountOf(string playerId)
        {
            int count = 0;
            foreach (Entry entry in entries)
                if (entry.Pid != 0u && double.IsNaN(entry.NowhereSince) && entry.Flight.Header.PlayerId == playerId)
                    count++;
            return count;
        }

        public bool IsFilteredOut(GhostMapVesselOwner owner) => !isOnMap(owner.LaneId);

        /// <summary>The map vessel of a flight, 0 for none.</summary>
        internal uint PidOf(RivalFlight flight)
        {
            return byId.TryGetValue(flight.RecordingId, out Entry entry) ? entry.Pid : 0u;
        }

        /// <summary>
        /// Where the flight is, by the rules of an own ghost's icon: the recorded orbit, the orbit after the
        /// last sample, the way there, then the samples; past the last one only a flight that ended on the
        /// ground stays, until its end. Nothing where the flight ghost is not drawn either. What an ended
        /// flight left is at the place its header gives, with no file opened. Allocates nothing.
        /// </summary>
        /// <param name="sampleIndex">The caller's, for the search in the samples; -1 to begin with.</param>
        internal static RivalMapPlace Decide(RivalFlight flight, double ut, bool shown, ref int sampleIndex)
        {
            var place = new RivalMapPlace();
            if (!shown || !flight.IsShownAt(ut))
                return place;
            if (flight.IsLeftoverAt(ut))
                return LeftoverPlace(flight);
            if (!flight.HasPayload || flight.Header.IsDebris || !(ut >= flight.StartUT && ut <= flight.EndUT)
                || flight.IsNotDrawnAt(ut))
                return place;

            int segment = TrajectoryMath.FindOrbitSegmentIndex(flight.OrbitSegments, ut);
            if (segment >= 0)
            {
                place.PlaceKind = RivalMapKind.Orbit;
                place.Segment = flight.OrbitSegments[segment];
                return place;
            }
            if (GhostPlaybackLogic.TryFindTailSegment(flight, ut, out place.Segment))
            {
                place.PlaceKind = RivalMapKind.Orbit;
                return place;
            }
            if (GhostPlaybackLogic.TryFindTailSlide(flight, ut, out place.Segment, out place.LastPointUT))
            {
                place.PlaceKind = RivalMapKind.Slide;
                return place;
            }
            if (TrySample(flight, ut, ref sampleIndex, out place.Sample))
                place.PlaceKind = RivalMapKind.Sample;
            return place;
        }

        private static RivalMapPlace LeftoverPlace(RivalFlight flight)
        {
            RivalFlightHeader header = flight.Header;
            if (!RivalLeftover.StandsOnGround(header))
                return new RivalMapPlace
                {
                    PlaceKind = RivalMapKind.Orbit, Segment = RivalLeftover.OrbitOf(header, flight.FlightEndUT, flight.EndUT),
                };
            var place = header.EndPlace.Value;
            return new RivalMapPlace
            {
                PlaceKind = RivalMapKind.Sample,
                Sample = new TrajectoryPoint
                {
                    ut = flight.FlightEndUT, bodyName = place.body, latitude = place.latitude, longitude = place.longitude,
                    altitude = place.altitude,
                },
            };
        }

        /// <summary>How far what a flight left is from a point of the world, NaN when it is nowhere here.</summary>
        internal static double LeftoverDistance(RivalFlight flight, double ut, Vector3d from)
        {
            RivalMapPlace place = LeftoverPlace(flight);
            CelestialBody body = GhostMapVessels.FindBodyByName(place.BodyName);
            return !ReferenceEquals(body, null) && TryPlace(flight, place, body, ut, out Vector3d bodyRelative)
                ? (body.position + bodyRelative - from).magnitude
                : double.NaN;
        }

        private static bool TrySample(RivalFlight flight, double ut, ref int sampleIndex, out TrajectoryPoint sample)
        {
            sample = default(TrajectoryPoint);
            List<TrajectoryPoint> points = flight.Points;
            if (points.Count == 0 || ut < points[0].ut - EndSlackSeconds)
                return false;
            TrajectoryPoint last = points[points.Count - 1];
            if (ut > last.ut + EndSlackSeconds && flight.TerminalStateValue != TerminalState.Landed
                && flight.TerminalStateValue != TerminalState.Splashed && !flight.StandsInAPause)
                return false;
            if (points.Count == 1 || ut >= last.ut)
            {
                sample = last;
                return true;
            }
            if (!TrajectoryMath.InterpolatePoints(points, ref sampleIndex, Math.Max(ut, points[0].ut),
                    out TrajectoryPoint before, out TrajectoryPoint after, out float t))
                return false;
            // Between two bodies there is no way to go along: the nearer sample answers.
            if (!string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
            {
                sample = t < 0.5f ? before : after;
                return true;
            }
            sample = before;
            sample.latitude = before.latitude + (after.latitude - before.latitude) * t;
            sample.longitude = TrajectoryMath.LerpLongitudeDegrees(before.longitude, after.longitude, t);
            sample.altitude = TrajectoryMath.InterpolateAltitude(before.altitude, after.altitude, t);
            return true;
        }

        /// <summary>
        /// Once a frame; it does its work every <see cref="TickSeconds"/>. Builds the vessels of the flights
        /// that are somewhere now, moves the ones that changed orbit and removes the ones that are over.
        /// </summary>
        /// <param name="realSeconds">The clock that no time warp moves.</param>
        /// <returns>Whether it is time for a list of the vessels to be made again. Stock makes all of its rows
        /// new, so while more are to be built that is every <see cref="ListSeconds"/>.</returns>
        internal bool Tick(double ut, double realSeconds)
        {
            if (realSeconds < nextTick)
                return false;
            nextTick = realSeconds + TickSeconds;

            now = realSeconds;

            int created = 0;
            int waiting = 0;
            foreach (Entry entry in entries)
                try
                {
                    TickOne(entry, ut, ref created, ref waiting);
                }
                catch (Exception ex)
                {
                    Pause(entry, "tick", ex);
                }
            if (waiting > 0)
                ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "map-create-budget", string.Format(CultureInfo.InvariantCulture,
                    "map vessels wait for the next tick: created={0} waiting={1}", created, waiting));
            listIsOld |= created > 0;
            if (!listIsOld || waiting > 0 && realSeconds < nextList)
                return false;
            listIsOld = false;
            nextList = realSeconds + ListSeconds;
            return true;
        }

        private void TickOne(Entry entry, double ut, ref int created, ref int waiting)
        {
            if (entry.Pid != 0u && !vessels.IsAlive(entry.Pid))
                Remove(entry, "gone");
            if (now < entry.PausedUntil)
            {
                if (entry.Pid != 0u)
                    Remove(entry, "failed");
                return;
            }
            RivalMapPlace place = Decide(entry.Flight, ut, isShown(entry.Flight.Header.PlayerId), ref entry.SampleIndex);
            if (place.PlaceKind == RivalMapKind.None)
            {
                if (entry.Pid != 0u && !IsKeptForNextLaunch(entry))
                    Remove(entry, ut > entry.Flight.EndUT ? "flight-over" : "not-drawn");
                return;
            }
            entry.NowhereSince = double.NaN;
            if (entry.Pid == 0u)
            {
                if (entry.CannotBuild)
                    return;
                if (created == MaxCreatesPerTick)
                {
                    waiting++;
                    return;
                }
                created++;
                Create(entry, place, ut);
            }
            else if (place.PlaceKind == RivalMapKind.Orbit && place.Segment.startUT != entry.OrbitStartUT)
            {
                vessels.SetOrbit(entry.Pid, place.Segment);
                entry.OrbitStartUT = place.Segment.startUT;
            }
            if (entry.Pid == 0u)
                return;
            // Stock gives a new vessel's line its own color a frame after the build.
            vessels.ApplyStyle(entry.Pid, entry.Style);
            // The files of a flight may be opened later, and the vessel is kept for the next launch of a loop.
            if (entry.Flight.LaunchUT != entry.LaunchUT)
            {
                vessels.SetLaunch(entry.Pid, entry.Flight.LaunchUT, ut);
                entry.LaunchUT = entry.Flight.LaunchUT;
            }
        }

        /// <summary>How long the map vessel of a ship that flies again and again is kept with no icon and no line between
        /// two of its flights. A fast clock is at the next one sooner, and stock need not make a new vessel for each.</summary>
        internal const double KeepSeconds = 3.0;

        private bool IsKeptForNextLaunch(Entry entry)
        {
            if (entry.Flight.CopyOf == null || !isShown(entry.Flight.Header.PlayerId))
                return false;
            if (double.IsNaN(entry.NowhereSince))
                entry.NowhereSince = now;
            return now - entry.NowhereSince < KeepSeconds;
        }

        /// <summary>The copy of a flight that is shown from now on takes the place of the one before it.</summary>
        internal void Replace(RivalFlight copy)
        {
            if (!byId.TryGetValue(copy.RecordingId, out Entry entry))
                return;
            entry.Flight = copy;
            entry.SampleIndex = -1;
        }

        // The next tick takes its vessel off the map.
        private void Pause(Entry entry, string where, Exception ex)
        {
            entry.PausedUntil = now + PauseSeconds;
            ParsekLog.WarnRateLimited(RivalFlight.LogTag, "map-failed-" + entry.Flight.RecordingId, "map " + where + " threw player="
                + entry.Flight.Header.PlayerId + " rec=" + entry.Flight.Header.RecordingId + ", off the map for "
                + PauseSeconds.ToString("F0", CultureInfo.InvariantCulture) + " s: " + ParsekLog.DescribeException(ex), 60.0);
        }

        private void Create(Entry entry, RivalMapPlace place, double ut)
        {
            if (!vessels.TryCreate(entry.Flight, place, ut, entry.Style, out entry.Pid))
            {
                // It would fail again in every tick of the scene.
                entry.CannotBuild = true;
                ParsekLog.Warn(RivalFlight.LogTag, "map vessel not built player=" + entry.Flight.Header.PlayerId
                    + " rec=" + entry.Flight.Header.RecordingId);
                return;
            }
            entry.OrbitStartUT = place.PlaceKind == RivalMapKind.Orbit ? place.Segment.startUT : double.NaN;
            Count++;
            ParsekLog.Info(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "map vessel built player={0} rec={1} pid={2} place={3} body={4} ut={5:F1}{6}", entry.Flight.Header.PlayerId,
                entry.Flight.Header.RecordingId, entry.Pid, place.PlaceKind, place.BodyName, ut, LoopNote(entry.Flight)));
        }

        private void Remove(Entry entry, string reason, bool sceneEnds = false)
        {
            // Forgotten first: a removal that throws is not tried again.
            uint pid = entry.Pid;
            entry.Pid = 0u;
            entry.OrbitStartUT = double.NaN;
            entry.LaunchUT = double.NaN;
            Count--;
            vessels.Remove(pid, reason, sceneEnds);
            ParsekLog.Info(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "map vessel removed player={0} rec={1} pid={2} reason={3}{4}", entry.Flight.Header.PlayerId,
                entry.Flight.Header.RecordingId, pid, reason, LoopNote(entry.Flight)));
        }

        /// <summary>Behind a line that names a flight by its bare id: a looped flight has two vessels, one for what it left and
        /// one for its loop.</summary>
        internal static string LoopNote(RivalFlight flight) => flight.CopyOf != null ? " loop=true" : "";

        /// <summary>Takes every rival off the map; the next tick puts back the ones that are somewhere.</summary>
        internal void RemoveAll(string reason, bool sceneEnds = false)
        {
            foreach (Entry entry in entries)
                try
                {
                    if (entry.Pid != 0u)
                        Remove(entry, reason, sceneEnds);
                }
                catch (Exception ex)
                {
                    Pause(entry, "removal", ex);
                }
        }

        /// <param name="sceneEnds">As <see cref="IRivalMapVessels.Remove"/>.</param>
        internal void Dispose(bool sceneEnds = false)
        {
            RemoveAll("disposed", sceneEnds);
            GhostMapVessels.UnregisterForeignPoseProvider(this);
        }

        /// <summary>
        /// Asked in every frame for every rival on the map. A flight that is nowhere now says "before the
        /// start", also past its end: the answer for "ended" would leave the icon on the vessel's last orbit
        /// until the tick removes it.
        /// </summary>
        public bool TryGetPose(GhostMapVesselOwner owner, double ut, out ForeignGhostPose pose)
        {
            pose = new ForeignGhostPose(GhostIconPoseKind.BeforeStart, null, Vector3d.zero, ut);
            if (owner.RecordingId == null || !byId.TryGetValue(owner.RecordingId, out Entry entry))
                return false;
            if (now < entry.PausedUntil)
                return true;
            try
            {
                pose = PoseOf(entry, ut, pose);
            }
            catch (Exception ex)
            {
                Pause(entry, "pose", ex);
            }
            return true;
        }

        private ForeignGhostPose PoseOf(Entry entry, double ut, ForeignGhostPose nowhere)
        {
            RivalMapPlace place = Decide(entry.Flight, ut, isShown(entry.Flight.Header.PlayerId), ref entry.SampleIndex);
            if (place.PlaceKind == RivalMapKind.None)
                return nowhere;
            CelestialBody body = GhostMapVessels.FindBodyByName(place.BodyName);
            var kind = GhostIconPoseKind.Refused;
            Vector3d bodyRelative = Vector3d.zero;
            if (!ReferenceEquals(body, null) && TryPlace(entry.Flight, place, body, ut, out bodyRelative))
                // On an orbit the vessel is not on yet, the icon stands at the place and the old line is off.
                kind = place.PlaceKind == RivalMapKind.Orbit && place.Segment.startUT == entry.OrbitStartUT
                    ? GhostIconPoseKind.Tail
                    : GhostIconPoseKind.Recorded;
            return new ForeignGhostPose(kind, body, bodyRelative, ut);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryPlace(RivalFlight flight, RivalMapPlace place, CelestialBody body, double ut, out Vector3d bodyRelative)
        {
            switch (place.PlaceKind)
            {
                case RivalMapKind.Orbit:
                    return GhostPlaybackLogic.TryComputeTailWorldOffset(place.Segment, body.gravParameter, ut, out bodyRelative, out _);
                case RivalMapKind.Slide:
                    bool found = GhostPlaybackLogic.TryGetTailSlideWorldPosition(flight, place.Segment, body, place.LastPointUT, ut, 0.0,
                        out Vector3d world);
                    bodyRelative = world - body.position;
                    return found;
                default:
                    bodyRelative = body.GetWorldSurfacePosition(place.Sample.latitude, place.Sample.longitude, place.Sample.altitude)
                        - body.position;
                    return true;
            }
        }

        // Its owner's own word first: with no file opened there is no snapshot.
        internal static VesselType IconOf(RivalFlight flight)
        {
            return flight.Header.LeftoverType ?? TypeOf(flight.GhostVisualSnapshot);
        }

        /// <summary>
        /// The type decides the icon. The ghost's file is a rival's: a type that is no craft's, or none at
        /// all, reads as a ship.
        /// </summary>
        internal static VesselType TypeOf(ConfigNode snapshot)
        {
            VesselType type = GhostMapVessels.ResolveVesselType(snapshot);
            return Enum.IsDefined(typeof(VesselType), type) && type != VesselType.Unknown && type != VesselType.Flag
                && type != VesselType.SpaceObject
                ? type
                : VesselType.Ship;
        }

        private sealed class StockVessels : IRivalMapVessels
        {
            private sealed class MapGhost
            {
                internal Vessel Vessel;
                internal string BodyName;
            }

            private readonly Dictionary<uint, MapGhost> built = new Dictionary<uint, MapGhost>();

            public bool TryCreate(RivalFlight flight, RivalMapPlace place, double ut, PlaybackTrajectoryStyle style, out uint pid)
            {
                pid = 0u;
                CelestialBody body = GhostMapVessels.FindBodyByName(place.BodyName);
                if (body == null || !TryMakeOrbit(flight, place, body, ut, out Orbit orbit))
                    return false;
                var owner = new GhostMapVesselOwner(flight.Header.PlayerId, flight.RecordingId, style);
                if (!GhostMapVessels.TryLoadGhostProtoVessel(orbit, GhostMapPresence.ComposeGhostVesselName(flight.VesselName, style),
                        IconOf(flight), owner, "rival " + flight.RecordingId, out GhostMapVesselLoad load))
                    return false;
                pid = load.Vessel.persistentId;
                built[pid] = new MapGhost { Vessel = load.Vessel, BodyName = place.BodyName };
                return true;
            }

            private static bool TryMakeOrbit(RivalFlight flight, RivalMapPlace place, CelestialBody body, double ut, out Orbit orbit)
            {
                if (place.PlaceKind == RivalMapKind.Orbit)
                {
                    OrbitSegment s = place.Segment;
                    orbit = new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                        s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body);
                }
                else
                {
                    // Off an orbit the vessel only carries the icon, on the orbit an own ghost on the pad gets.
                    orbit = new Orbit();
                    if (!TryPlace(flight, place, body, ut, out Vector3d relative))
                        return false;
                    Vector3d velocity = GhostIconPlacement.ComputeCarrierSeedVelocity(
                        relative, Vector3d.zero, body.angularVelocity, out _);
                    OrbitReseed.FromWorldPosAndRecordedVelocity(orbit, body, body.position + relative, velocity, ut);
                }
                return !OrbitReseed.HasNonFiniteOrbitElement(orbit, out _);
            }

            public bool IsAlive(uint pid)
            {
                return built[pid].Vessel != null;
            }

            /// <summary>The own ghosts' way (<c>GhostMapPresence.ApplyOrbitToVessel</c>), without the
            /// loop's shift and the bounds only their lists hold.</summary>
            public void SetOrbit(uint pid, OrbitSegment s)
            {
                MapGhost ghost = built[pid];
                CelestialBody body = GhostMapVessels.FindBodyByName(s.bodyName);
                OrbitDriver driver = ghost.Vessel.orbitDriver;
                if (body == null || driver == null)
                    return;
                driver.orbit.SetOrbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                    s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body);
                driver.updateFromParameters();
                GhostMapVessels.NormalizeGhostOrbitDriverTargetIdentity(ghost.Vessel, "rival orbit");
                OrbitRenderer renderer = ghost.Vessel.orbitRenderer;
                if (renderer != null && !string.Equals(ghost.BodyName, s.bodyName, StringComparison.Ordinal))
                {
                    // Else the line stays cut at the old body's sphere of influence.
                    renderer.drawMode = OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE;
                    renderer.enabled = false;
                    renderer.enabled = true;
                }
                ghost.BodyName = s.bodyName;
                ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                    "map orbit pid={0} body={1} sma={2:F0} ecc={3:F4} startUT={4:F1} lan={5:F2}", pid, s.bodyName, s.semiMajorAxis,
                    s.eccentricity, s.startUT, s.longitudeOfAscendingNode));
            }

            public void ApplyStyle(uint pid, PlaybackTrajectoryStyle style)
            {
                GhostMapVessels.ApplyOrbitStyle(built[pid].Vessel, style);
            }

            public void SetLaunch(uint pid, double launchUT, double ut)
            {
                GhostMapPresence.SetLaunchTime(built[pid].Vessel, launchUT, ut);
                ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                    "map launch pid={0} launchUT={1:F1} missionTime={2:F1}", pid, launchUT, ut - launchUT));
            }

            public void Remove(uint pid, string reason, bool sceneEnds)
            {
                GhostMapPresence.RemoveForeignGhostVessel(built[pid].Vessel, pid, "rival-" + reason, sceneEnds);
                built.Remove(pid);
            }
        }
    }
}
