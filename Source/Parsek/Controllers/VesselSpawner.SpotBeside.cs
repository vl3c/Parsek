using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>How the bare ground lies under a ship: its height at the root part's spot and how it
    /// falls away over the ship's length.</summary>
    internal struct GroundLie
    {
        public double Height, Lowest, Highest;
        /// <summary>Metres up per metre east and north, across the whole ship.</summary>
        public double RiseEast, RiseNorth;
        /// <summary>The steepest of the four ways out from the middle, so a hump or a ditch under
        /// the ship counts as well as a slope.</summary>
        public double TiltDegrees;
    }

    /// <summary>Where a landed or splashed ship comes back.</summary>
    internal struct SurfaceSpawnPlace
    {
        public SpawnCollisionDetector.DeOverlapResult Spot;
        public double Altitude;
        /// <summary>What turns the recorded attitude (body axes) with the ground from the recorded
        /// place to the spot beside it; null when it stays as recorded.</summary>
        public Quaternion? GroundTurn;
    }

    /// <summary>The place and attitude a recording's own snapshot names, kept over a spawn beside it.</summary>
    internal struct RecordedPlaceValues
    {
        private static readonly string[] Keys = { "lat", "lon", "alt", "rot" };
        private string[] values;

        internal static RecordedPlaceValues Read(ConfigNode snapshot) => new RecordedPlaceValues
            { values = snapshot == null ? null : Array.ConvertAll(Keys, snapshot.GetValue) };

        internal void RestoreTo(ConfigNode snapshot, int index, string vesselName)
        {
            if (values == null || snapshot == null) return;
            for (int i = 0; i < Keys.Length; i++)
            {
                if (values[i] == null) snapshot.RemoveValues(Keys[i]);
                else snapshot.SetValue(Keys[i], values[i], true);
            }
            ParsekLog.Verbose("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Spawn #{0} ({1}) went beside its place: the recording keeps the place, lat={2} lon={3} alt={4}",
                index, vesselName, values[0], values[1], values[2]));
        }
    }

    // A ship whose recorded place is taken: the nearest level spot beside it (owner ruling 2026-12-29).
    public static partial class VesselSpawner
    {
        /// <summary>The ground is read at least this far out, so a stone under a small probe is not a slope.</summary>
        private const double GroundLieMinReachMeters = 2.0;

        /// <summary>And no farther than this: a long plane would span a whole hill.</summary>
        private const double GroundLieMaxReachMeters = 15.0;

        /// <summary>
        /// A collider this far over the bare terrain is a building. The loaded ground mesh strays
        /// less than this from the terrain height near a ship.
        /// </summary>
        internal const double BuildingOverTerrainMeters = 1.5;

        /// <summary>The ground turns under a ship by less than this: its attitude is left as recorded.</summary>
        private const double GroundTurnMinDegrees = 1.0;

        /// <summary>
        /// A spot on the ship's own track farther back than this is no longer beside its place (a
        /// lander's track leads up its descent and away), and the spot beside it is looked for.
        /// </summary>
        internal const double MaxTrackBackMeters = 100.0;

        /// <summary>How far around the place ships still to come back are looked for: the judged search's reach.</summary>
        private const double StillToComeBackRangeMeters =
            SpawnCollisionDetector.MaxJudgedSpiralSteps * SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;

        /// <summary>Reads how the ground lies at a spot from five heights. Pure apart from <paramref name="groundAt"/>.</summary>
        internal static GroundLie ReadGroundLie(
            Func<double, double, double> groundAt, double lat, double lon, double reachMeters, double bodyRadius)
        {
            double reach = Math.Max(GroundLieMinReachMeters, Math.Min(GroundLieMaxReachMeters, reachMeters));
            double dLat = reach * 180.0 / (Math.PI * bodyRadius);
            double dLon = dLat / Math.Max(1e-6, Math.Cos(lat * Math.PI / 180.0));
            double middle = groundAt(lat, lon);
            double east = groundAt(lat, lon + dLon), west = groundAt(lat, lon - dLon);
            double north = groundAt(lat + dLat, lon), south = groundAt(lat - dLat, lon);
            double steepest = Math.Max(
                Math.Max(Math.Abs(east - middle), Math.Abs(west - middle)),
                Math.Max(Math.Abs(north - middle), Math.Abs(south - middle)));
            return new GroundLie
            {
                Height = middle,
                Lowest = Math.Min(middle, Math.Min(Math.Min(east, west), Math.Min(north, south))),
                Highest = Math.Max(middle, Math.Max(Math.Max(east, west), Math.Max(north, south))),
                RiseEast = (east - west) / (2.0 * reach),
                RiseNorth = (north - south) / (2.0 * reach),
                TiltDegrees = Math.Atan(steepest / reach) * 180.0 / Math.PI,
            };
        }

        /// <summary>
        /// Can the ship stand on this ground? A splashed ship needs the sea floor under its depth all
        /// around; a landed one the side of the shore it stood on: dry ground for a ship that stood on
        /// dry ground, the sea floor for one that stood on that or on a floating ship. Unreadable
        /// ground is refused. Pure.
        /// </summary>
        internal static bool GroundSuits(
            TerminalState? terminal, bool ocean, double recordedAlt, GroundLie recorded, GroundLie spot)
        {
            if (double.IsNaN(spot.Lowest) || double.IsNaN(spot.Highest))
                return false;
            if (terminal == TerminalState.Splashed)
                return ocean && spot.Highest < Math.Min(0.0, recordedAlt);
            if (!ocean)
                return true;
            return recorded.Height < 0.0 ? spot.Highest < 0.0 : spot.Lowest >= 0.0;
        }

        /// <summary>
        /// The rotation, in the body's own axes, that carries the ground's lie at one spot to another,
        /// so a ship that stood square on a slope stands square on the level spot beside it instead of
        /// with two legs in the ground. Null under <see cref="GroundTurnMinDegrees"/>. Pure.
        /// </summary>
        internal static Quaternion? ResolveGroundTurn(
            double fromLat, double fromLon, GroundLie from, double toLat, double toLon, GroundLie to)
        {
            Vector3 a = GroundNormal(fromLat, fromLon, from), b = GroundNormal(toLat, toLon, to);
            Vector3 axis = Vector3.Cross(a, b);
            double degrees = Math.Atan2(axis.magnitude, Vector3.Dot(a, b)) * 180.0 / Math.PI;
            return degrees >= GroundTurnMinDegrees
                ? (Quaternion?)TrajectoryMath.PureAngleAxis((float)degrees, axis)
                : null;
        }

        /// <summary>Straight up from the ground, in the body's own axes. Pure.</summary>
        internal static Vector3 GroundNormal(double lat, double lon, GroundLie lie)
        {
            double phi = lat * Math.PI / 180.0, lambda = lon * Math.PI / 180.0;
            var up = new Vector3d(Math.Cos(phi) * Math.Cos(lambda), Math.Sin(phi), Math.Cos(phi) * Math.Sin(lambda));
            var east = new Vector3d(-Math.Sin(lambda), 0.0, Math.Cos(lambda));
            var north = new Vector3d(-Math.Sin(phi) * Math.Cos(lambda), Math.Cos(phi), -Math.Sin(phi) * Math.Sin(lambda));
            Vector3d normal = (up - east * lie.RiseEast - north * lie.RiseNorth).normalized;
            return new Vector3((float)normal.x, (float)normal.y, (float)normal.z);
        }

        /// <summary>The recorded attitude turned with the ground; unchanged without a turn. Pure.</summary>
        internal static Quaternion TurnWithGround(Quaternion? groundTurn, Quaternion surfaceRelativeRotation)
            => groundTurn.HasValue
                ? TrajectoryMath.PureMultiply(groundTurn.Value, surfaceRelativeRotation)
                : surfaceRelativeRotation;

        /// <summary>The world attitude a ship turned with the ground appears with; null when unknown.</summary>
        private static Quaternion? ResolveTurnedWorldRotation(
            Recording rec, ConfigNode snapshot, CelestialBody body, Quaternion? groundTurn)
        {
            Quaternion? attitude = ResolveSurfaceRelativeSpawnRotation(rec, snapshot, LastPointOrNull(rec));
            Quaternion? bodyRotation = ReadBodyRotation(body);
            return attitude.HasValue && bodyRotation.HasValue
                ? (Quaternion?)TrajectoryMath.PureMultiply(bodyRotation.Value, TurnWithGround(groundTurn, attitude.Value))
                : null;
        }

        /// <summary>
        /// The search for a spot beside one ship's taken place: what stands there now, how the ground
        /// lies there, and how a spot is judged and settled on.
        /// </summary>
        private sealed class SpotBesideSearch
        {
            private readonly Recording rec;
            private readonly int index;
            private readonly CelestialBody body;
            private readonly ConfigNode snapshot;
            private readonly double lat, lon, alt, reach;
            private readonly string site;
            private readonly SpawnBox box;
            private readonly GroundLie recorded;
            private readonly bool onBuilding, turns;
            private int onWater, onABuilding, byLoadedShip, onLaunchSite;

            internal SpotBesideSearch(Recording rec, int index, CelestialBody body, ConfigNode snapshot,
                double lat, double lon, double alt, LandedFootprint footprint, string site)
            {
                this.rec = rec;
                this.index = index;
                this.body = body;
                this.snapshot = snapshot;
                this.lat = lat;
                this.lon = lon;
                this.alt = alt;
                this.site = site;
                reach = footprint.Reach;
                box = ResolveSpawnBox(rec, snapshot, LastPointOrNull(rec), body, placedByOrbit: false);
                recorded = LieAt(lat, lon);
                onBuilding = StandsOnBuilding(lat, lon, recorded.Height);
                // On a building, a deck or the water the ship did not lie with the bare ground, and a
                // kerbal stands upright on any slope.
                turns = box.WorldRotation.HasValue && string.IsNullOrEmpty(rec.EvaCrewName)
                    && rec.TerminalStateValue == TerminalState.Landed && !onBuilding && !StoodOnShip(rec)
                    && !(body.ocean && recorded.Height < 0.0);
            }

            private GroundLie LieAt(double atLat, double atLon)
                => ReadGroundLie((la, lo) => LiveGround.ReadAltitude(body, la, lo), atLat, atLon, reach, body.Radius);

            private bool StandsOnBuilding(double atLat, double atLon, double terrain)
            {
                ResolveWalkbackGroundRay(alt, terrain, out double start, out double length);
                return CastDownOntoScenery(body, atLat, atLon, start, length, out _) - terrain
                    > BuildingOverTerrainMeters;
            }

            private Quaternion? TurnAt(double atLat, double atLon, GroundLie lie)
                => turns ? ResolveGroundTurn(lat, lon, recorded, atLat, atLon, lie) : null;

            private Quaternion? WorldAttitude(Quaternion? turn)
                => ResolveTurnedWorldRotation(rec, snapshot, body, turn);

            private double AltitudeAt(double atLat, double atLon, Quaternion? turn)
                => ReFloorNudgedSurfaceSpawnAltitude(
                    rec, index, body, lat, lon, atLat, atLon, alt, WorldAttitude(turn), site);

            internal SpawnCollisionDetector.SideSpot Judge(double atLat, double atLon)
            {
                var spot = new SpawnCollisionDetector.SideSpot();
                if (IsOnLaunchSite(body, atLat, atLon)) { onLaunchSite++; return spot; }
                GroundLie lie = LieAt(atLat, atLon);
                if (!GroundSuits(rec.TerminalStateValue, body.ocean, alt, recorded, lie)) { onWater++; return spot; }
                if (!onBuilding && StandsOnBuilding(atLat, atLon, lie.Height)) { onABuilding++; return spot; }
                Quaternion? turn = TurnAt(atLat, atLon, lie);
                if (MeetsLoadedShip(atLat, atLon, turn)) { byLoadedShip++; return spot; }
                spot.Usable = true;
                spot.TiltDegrees = rec.TerminalStateValue == TerminalState.Splashed ? 0.0 : lie.TiltDegrees;
                return spot;
            }

            /// <summary>Where no ship may be put whatever the ground: into a loaded one, or onto a launch
            /// site, where it keeps the name of the place it came from and the next launch is built into it.</summary>
            internal bool IsNoSpot(double atLat, double atLon)
                => IsOnLaunchSite(body, atLat, atLon) || MeetsLoadedShip(atLat, atLon, TurnAt(atLat, atLon, LieAt(atLat, atLon)));

            // Ships near the player: their colliders, with the 5 m of every other spawn check. No
            // recording is named: whoever stood beside this place is in the way at any other.
            private bool MeetsLoadedShip(double atLat, double atLon, Quaternion? turn)
                => SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                    body.GetWorldSurfacePosition(atLat, atLon, AltitudeAt(atLat, atLon, turn)),
                    new SpawnBox(box.Local, WorldAttitude(turn)), VesselGhoster.SpawnCollisionPadding,
                    spawningRecording: null, site: site, surfaceReturn: true).overlap;

            /// <summary>Does the ground lie at this spot as it lay at the recorded place, so the ship
            /// can stand there as it did?</summary>
            internal bool LiesAlike(double atLat, double atLon)
                => rec.TerminalStateValue != TerminalState.Landed || !string.IsNullOrEmpty(rec.EvaCrewName)
                    || Vector3.Dot(GroundNormal(lat, lon, recorded), GroundNormal(atLat, atLon, LieAt(atLat, atLon)))
                        >= Math.Cos(SpawnCollisionDetector.LevelGroundMaxTiltDegrees * Math.PI / 180.0);

            internal SurfaceSpawnPlace Settle(SpawnCollisionDetector.DeOverlapResult spot)
            {
                GroundLie lie = LieAt(spot.Latitude, spot.Longitude);
                Quaternion? turn = TurnAt(spot.Latitude, spot.Longitude, lie);
                var place = new SurfaceSpawnPlace
                {
                    Spot = spot, GroundTurn = turn, Altitude = AltitudeAt(spot.Latitude, spot.Longitude, turn),
                };
                ParsekLog.InfoRateLimited("Spawner",
                    "spot-beside|" + site + "|" + index.ToString(CultureInfo.InvariantCulture) + "|" + rec.RecordingId,
                    string.Format(CultureInfo.InvariantCulture,
                        "Spot beside a taken place for #{0} ({1}) site={2}: {3:F1}m aside, lat={4:F6} lon={5:F6} " +
                        "alt={6:F2} ground tilt={7:F1} deg (recorded place {8:F1} deg) turnedWithGround={9} " +
                        "refused: water={10} building={11} loadedShip={12} launchSite={13}{14}",
                        index, rec.VesselName, site, spot.NudgeMeters, spot.Latitude, spot.Longitude,
                        place.Altitude, lie.TiltDegrees, recorded.TiltDegrees, turn.HasValue,
                        onWater, onABuilding, byLoadedShip, onLaunchSite, spot.Exhausted ? " no usable spot" : ""));
                return place;
            }
        }

        private static bool StoodOnShip(Recording rec)
        {
            List<StandingShipNote> notes = rec.TerminalPosition?.standingShips;
            return notes != null && notes.Exists(n => n.touching);
        }

        /// <summary>
        /// The places of the ships that are still to come back near this one. A ship put beside its
        /// taken place must not take the place of the next, or one parked rover would push a whole
        /// base around.
        /// </summary>
        internal static List<LandedSpot> PlacesStillToComeBack(
            IEnumerable<Recording> recordings, Recording rec, string bodyName, double lat, double lon, double bodyRadius)
        {
            var places = new List<LandedSpot>();
            foreach (Recording other in recordings)
            {
                if (other == null || other == rec || other.RecordingId == rec.RecordingId
                    || other.VesselSpawned || other.SpawnAbandoned || other.IsDebris
                    || !IsSurfaceTerminal(other.TerminalStateValue) || !other.TerminalPosition.HasValue)
                    continue;
                SurfacePosition end = other.TerminalPosition.Value;
                if (end.body != bodyName
                    || SpawnCollisionDetector.SurfaceDistance(lat, lon, end.latitude, end.longitude, bodyRadius)
                        > StillToComeBackRangeMeters)
                    continue;
                places.Add(new LandedSpot(end.latitude, end.longitude));
            }
            return places;
        }

        /// <summary>
        /// The ships around the place <paramref name="rec"/> comes back to, each with whether it stands in
        /// that very place by both ships' own shapes; the ones it was recorded with go to
        /// <paramref name="exempt"/> instead. <paramref name="includeLoadedVessels"/> false: a loaded ship is
        /// seen by its colliders, not here.
        /// </summary>
        private static List<LandedSpot> ShipsAtPlace(
            Recording rec, CelestialBody body, ConfigNode snapshot, double lat, double lon, double alt,
            bool includeLoadedVessels, List<LandedSpot> exempt, out LandedFootprint footprint)
        {
            footprint = ResolveSpawnFootprint(rec, snapshot, LastPointOrNull(rec), lat, lon);
            Quaternion? attitude = ResolveSurfaceRelativeSpawnRotation(rec, snapshot, LastPointOrNull(rec));
            var ownShape = attitude.HasValue
                ? new PlacedShape
                {
                    Shape = SpawnCollisionDetector.ReadStandingShape(snapshot),
                    Rotation = attitude.Value, Lat = lat, Lon = lon, Alt = alt,
                }
                : default;
            // excludePid 0: the craft-baked VesselPersistentId is shared by every delivery of
            // the same craft, so excluding it would drop the very vessels to de-overlap from.
            return GatherExistingLandedVesselPositions(
                body, 0u, rec, lat, lon,
                SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters,
                includeLoadedVessels: includeLoadedVessels,
                spawnFootprint: footprint,
                spawnAlt: alt,
                exempt: exempt,
                spawnShape: ownShape);
        }

        /// <summary>
        /// Does one of <paramref name="existing"/> stand in this very place? Logs who, once in a while for
        /// each place and taker: a ship that waits asks again and again. Pure apart from the log.
        /// </summary>
        internal static bool IsPlaceTaken(
            Recording rec, double bodyRadius, double lat, double lon, List<LandedSpot> existing,
            LandedFootprint footprint, string site, out double nearest, out LandedSpot taker)
        {
            const double separation = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;
            taker = default;
            if (!SpawnCollisionDetector.IsRecordedPlaceTaken(
                    lat, lon, existing, separation, bodyRadius, footprint, out nearest, out _))
                return false;
            var one = new List<LandedSpot>(1);
            for (int i = 0; i < existing.Count; i++)
            {
                one.Clear();
                one.Add(existing[i]);
                if (!SpawnCollisionDetector.IsRecordedPlaceTaken(
                        lat, lon, one, separation, bodyRadius, footprint, out _, out _))
                    continue;
                taker = existing[i];
                break;
            }
            ParsekLog.InfoRateLimited("Spawner", "place-taken|" + site + "|" + rec?.RecordingId + "|" + taker.Who,
                string.Format(CultureInfo.InvariantCulture,
                    "Place taken: '{0}' rec={1} site={2} lat={3:F6} lon={4:F6} by {5}, {6:F1}m between root parts",
                    rec?.VesselName ?? "(unnamed)", rec?.RecordingId ?? "(none)", site, lat, lon,
                    taker.Who ?? "(unknown)", SpawnCollisionDetector.SurfaceDistance(lat, lon, taker.Lat, taker.Lon, bodyRadius)));
            return true;
        }

        /// <summary>
        /// The ships that are not loaded around the end of <paramref name="track"/>, for a walk back along it,
        /// where the loaded ones are met by their colliders; null for an end that is not on the ground.
        /// </summary>
        internal static List<LandedSpot> ShipsNotLoadedAround(
            Recording rec, CelestialBody body, ConfigNode snapshot, List<TrajectoryPoint> track,
            out LandedFootprint footprint)
        {
            footprint = default;
            if (!IsSurfaceTerminal(rec.TerminalStateValue) || track == null || track.Count == 0)
                return null;
            TrajectoryPoint end = track[track.Count - 1];
            footprint = ResolveSpawnFootprint(rec, snapshot, end, end.latitude, end.longitude);
            return GatherExistingLandedVesselPositions(body, 0u, null, end.latitude, end.longitude,
                includeLoadedVessels: false, spawnFootprint: footprint);
        }

        /// <summary>
        /// Is the place at <paramref name="worldPos"/> free of every real ship, loaded or not, for the ship
        /// of <paramref name="rec"/>? For an entry that waits when it is not: a chain tip and a held ship.
        /// A loaded ship is seen by its colliders, one that is not by its saved parts. A place that is not
        /// known (no body, no position) is not free: it waits, named once in the log.
        /// </summary>
        internal static (bool taken, float distance, string blockerName, Vessel blocker) AskPlace(
            Recording rec, CelestialBody body, ConfigNode snapshot, SpawnBox spawnBox, Vector3d worldPos, string site)
        {
            if (body == null || !IsKnownPosition(worldPos))
            {
                SpawnPlaceWait.WarnPlaceUnknown("rec-" + rec?.RecordingId, $"'{rec?.VesselName}' rec={rec?.RecordingId}",
                    (body == null ? "no body" : "no position") + " at " + site);
                return (true, 0f, "(place not known)", (Vessel)null);
            }
            bool standing = IsSurfaceTerminal(rec?.TerminalStateValue);
            var loaded = SpawnCollisionDetector.CheckRecordedPlace(
                worldPos, spawnBox, standing, 0u, rec, site, body, standing ? double.NaN : ReadSpawnUT());
            if (loaded.overlap || !standing)
                return loaded;
            body.GetLatLonAlt(worldPos, out double lat, out double lon, out double alt);
            List<LandedSpot> notLoaded = ShipsAtPlace(
                rec, body, snapshot, lat, lon, alt, includeLoadedVessels: false, exempt: null, out LandedFootprint footprint);
            return IsPlaceTaken(rec, body.Radius, lat, lon, notLoaded, footprint, site, out _, out LandedSpot taker)
                ? (true, (float)SpawnCollisionDetector.SurfaceDistance(lat, lon, taker.Lat, taker.Lon, body.Radius),
                    taker.Who, (Vessel)null)
                : loaded;
        }

        /// <summary>Zero is what the position resolvers give when they have none. Pure.</summary>
        internal static bool IsKnownPosition(Vector3d worldPos)
            => !double.IsNaN(worldPos.x + worldPos.y + worldPos.z) && worldPos.sqrMagnitude > 0.0;

        /// <summary>
        /// Where a landed or splashed spawn goes, against the ships that are not loaded
        /// (<paramref name="includeLoadedVessels"/>: all of them, at the Space Center): its own place,
        /// or, when one of them stands in it, the nearest level spot beside it. Shared by the
        /// end-of-recording and the Space Center spawn.
        /// </summary>
        internal static SurfaceSpawnPlace ResolveSurfaceSpawnPlace(
            Recording rec, int index, CelestialBody body, ConfigNode snapshot,
            double lat, double lon, double alt, bool includeLoadedVessels, string site, out int existingCount)
        {
            var exempt = new List<LandedSpot>();
            List<LandedSpot> existing = ShipsAtPlace(
                rec, body, snapshot, lat, lon, alt, includeLoadedVessels, exempt, out LandedFootprint footprint);
            existingCount = existing.Count;
            if (!IsPlaceTaken(rec, body.Radius, lat, lon, existing, footprint, site, out double nearest, out _))
                return new SurfaceSpawnPlace
                {
                    Altitude = alt,
                    Spot = new SpawnCollisionDetector.DeOverlapResult
                        { Latitude = lat, Longitude = lon, NearestBlockerMeters = nearest },
                };

            exempt.AddRange(PlacesStillToComeBack(EffectiveState.ComputeERS(), rec, body.name, lat, lon, body.Radius));
            var search = new SpotBesideSearch(rec, index, body, snapshot, lat, lon, alt, footprint, site);
            return search.Settle(
                ResolveLandedDeOverlap(lat, lon, existing, exempt, body.Radius, footprint, search.Judge, search.IsNoSpot));
        }

        /// <summary>
        /// Where a landed spawn goes: its own place when no ship of <paramref name="existing"/> stands
        /// in it, else the nearest spot clear of those AND of <paramref name="exempt"/>, the ships that
        /// are no obstacle at the recorded place (it stood on or beside them) and are one everywhere
        /// else. When <paramref name="judge"/> likes no spot at all the ship still gets one that is clear
        /// of every ship and of <paramref name="noSpotAt"/> (loaded ships, launch sites); with none the
        /// result is Exhausted and the caller waits. Pure apart from the judges.
        /// </summary>
        internal static SpawnCollisionDetector.DeOverlapResult ResolveLandedDeOverlap(
            double lat, double lon, List<LandedSpot> existing, List<LandedSpot> exempt,
            double bodyRadius, LandedFootprint footprint,
            Func<double, double, SpawnCollisionDetector.SideSpot> judge = null,
            Func<double, double, bool> noSpotAt = null)
        {
            const double separation = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;
            if (!SpawnCollisionDetector.IsRecordedPlaceTaken(lat, lon, existing, separation, bodyRadius, footprint,
                    out double nearest, out bool forSize))
                return new SpawnCollisionDetector.DeOverlapResult
                    { Latitude = lat, Longitude = lon, NearestBlockerMeters = nearest };
            var all = new List<LandedSpot>(existing);
            all.AddRange(exempt);
            SpawnCollisionDetector.DeOverlapResult aside = SpawnCollisionDetector.FindSpotBeside(
                lat, lon, all, separation, bodyRadius, footprint, forSize, judge);
            if (!aside.Exhausted || judge == null)
                return aside;
            return SpawnCollisionDetector.FindSpotBeside(lat, lon, all, separation, bodyRadius, footprint, forSize,
                noSpotAt == null ? (Func<double, double, SpawnCollisionDetector.SideSpot>)null
                    : (atLat, atLon) => new SpawnCollisionDetector.SideSpot { Usable = !noSpotAt(atLat, atLon) });
        }

        /// <summary>
        /// A surface ship near the player whose place a loaded ship stands in: back along its own track
        /// when that leads to a clear spot close by where the ground lies alike (a plane behind the
        /// plane, on the runway), else the nearest level spot beside it, else any clear spot of the
        /// track. False only when there is no clear spot at all.
        /// </summary>
        private static bool TryResolveSpotForTakenPlace(
            Recording rec, int index, CelestialBody body, SpawnBox spawnBox,
            List<TrajectoryPoint> walkPoints, uint exemptVesselPid, string blockerName,
            double lat, double lon, double alt, out SurfaceSpawnPlace place)
        {
            place = default;
            ConfigNode snapshot = rec.VesselSnapshot;
            LandedFootprint footprint = ResolveSpawnFootprint(rec, snapshot, LastPointOrNull(rec), lat, lon);
            var search = new SpotBesideSearch(rec, index, body, snapshot, lat, lon, alt, footprint, "beside-loaded-ship");

            // On its track the loaded ships are seen by their colliders; these have none.
            List<LandedSpot> notLoaded = GatherExistingLandedVesselPositions(body, 0u, null, lat, lon,
                includeLoadedVessels: false, spawnFootprint: footprint);
            List<LandedSpot> stillToCome =
                PlacesStillToComeBack(EffectiveState.ComputeERS(), rec, body.name, lat, lon, body.Radius);
            notLoaded.AddRange(stillToCome);

            bool onTrack = false;
            if (walkPoints != null && walkPoints.Count > 1
                && TryWalkbackForEndOfRecordingSpawn(rec, index, spawnBox, body,
                    out double walkLat, out double walkLon, out double walkAlt,
                    exemptVesselPid, walkPoints,
                    shipsNotLoaded: notLoaded, footprint: footprint)
                && !IsOnLaunchSite(body, walkLat, walkLon))
            {
                onTrack = true;
                double back = SpawnCollisionDetector.SurfaceDistance(lat, lon, walkLat, walkLon, body.Radius);
                bool alike = search.LiesAlike(walkLat, walkLon);
                place = new SurfaceSpawnPlace
                {
                    Altitude = walkAlt,
                    Spot = new SpawnCollisionDetector.DeOverlapResult
                        { Latitude = walkLat, Longitude = walkLon, Nudged = true, NudgeMeters = back },
                };
                if (back <= MaxTrackBackMeters && alike)
                    return true;
                ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "Clear spot on the track of #{0} ({1}) not taken: {2:F0}m back (max {3:F0}m), ground lies alike={4} " +
                    "- looking beside the place", index, rec.VesselName, back, MaxTrackBackMeters, alike));
            }

            // The loaded ships are in this list too, by their root parts, and in the judge by their colliders.
            List<LandedSpot> around = GatherExistingLandedVesselPositions(body, 0u, null, lat, lon,
                spawnFootprint: footprint);
            around.AddRange(stillToCome);
            SpawnCollisionDetector.DeOverlapResult aside = SpawnCollisionDetector.FindSpotBeside(
                lat, lon, around, SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters, body.Radius,
                footprint, forSize: false, judge: search.Judge);
            if (!aside.Exhausted)
            {
                place = search.Settle(aside);
                return true;
            }
            ParsekLog.WarnRateLimited("Spawner", "no-spot-beside|" + rec.RecordingId, string.Format(CultureInfo.InvariantCulture,
                "No usable spot beside the place of #{0} ({1}), taken by '{2}': {3}", index, rec.VesselName,
                blockerName ?? "(unknown)", onTrack ? "the clear spot on its track is used" : "none on its track either"));
            return onTrack;
        }
    }
}
