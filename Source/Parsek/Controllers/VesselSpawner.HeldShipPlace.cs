using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Where a ship stands that is put back from a copy of itself (a held ship, or a recording's own
    /// snapshot): default, exactly where the copy says.
    /// </summary>
    internal struct HeldShipPlace
    {
        /// <summary>Something stands in the ship's own place.</summary>
        public bool Taken;
        /// <summary>And there is no safe spot beside it: the ship stays held and is asked about again.</summary>
        public bool Waits;
        public double Latitude, Longitude, Altitude;
        /// <summary>The attitude turned with the ground at the spot beside; null when it stays.</summary>
        public Quaternion? Rotation;
        /// <summary>In orbit: the orbit a little along its own, or beside the rock; null when it stays.</summary>
        public Orbit MovedOrbit;
        public CelestialBody MovedOrbitBody;
        /// <summary>What stands in the place, for the log.</summary>
        public string Blocker;

        /// <summary><paramref name="copy"/> itself, or a copy of it at the spot beside.</summary>
        internal ConfigNode PutInto(ConfigNode copy)
        {
            if (!Taken || Waits || copy == null)
                return copy;
            CultureInfo ic = CultureInfo.InvariantCulture;
            ConfigNode moved = copy.CreateCopy();
            if (MovedOrbit != null)
            {
                LiveVesselSnapshot.ReplaceSnapshotOrbitNode(moved, MovedOrbit, MovedOrbitBody);
                return moved;
            }
            moved.SetValue("lat", Latitude.ToString("R", ic), true);
            moved.SetValue("lon", Longitude.ToString("R", ic), true);
            moved.SetValue("alt", Altitude.ToString("R", ic), true);
            if (Rotation.HasValue)
                moved.SetValue("rot", string.Format(ic, "{0:R},{1:R},{2:R},{3:R}",
                    Rotation.Value.x, Rotation.Value.y, Rotation.Value.z, Rotation.Value.w), true);
            return moved;
        }
    }

    // The place of a ship a rewind took out of the world, when it comes back from its copy and not by
    // the end of a recording (RewindVesselHold).
    public static partial class VesselSpawner
    {
        /// <summary>
        /// A ship whose place is taken waits for it when that place is on a launch site (what stands there is
        /// about to leave, and the ship beside it would be in its way), when there is no spot beside it, or
        /// when that spot is on a launch site. Pure.
        /// </summary>
        internal static bool HeldShipWaits(bool ownPlaceOnLaunchSite, bool foundSpotBeside, bool spotOnLaunchSite)
            => ownPlaceOnLaunchSite || !foundSpotBeside || spotOnLaunchSite;

        /// <summary>The recording of a held ship for the place check: its own one <paramref name="ship"/> where
        /// it has one, so what it was recorded beside stays exempt, else a stand-in made from its copy.</summary>
        internal static Recording HeldShipStandIn(RewindVesselHold.Hold hold, CapturedWorldVessel copy, Recording ship)
        {
            Recording standIn = RewindVesselHold.BuildReleaseStandIn(
                ship?.RecordingId ?? "held-" + hold.Entry.Pid.ToString(CultureInfo.InvariantCulture),
                hold.VesselName, hold, hold.Entry.FirstClaimUT);
            standIn.TerminalStateValue = copy.Situation == "SPLASHED" ? TerminalState.Splashed : TerminalState.Landed;
            if (copy.TypeName == nameof(VesselType.EVA))
                standIn.EvaCrewName = hold.VesselName;
            return standIn;
        }

        /// <summary>The same stand-in for a recording whose snapshot says where its ship goes.</summary>
        internal static Recording CopyStandIn(Recording rec, ConfigNode snapshot, CapturedWorldVessel copy)
            => new Recording
            {
                RecordingId = rec.RecordingId,
                VesselName = rec.VesselName,
                RecordedVesselName = rec.RecordedVesselName,
                VesselPersistentId = rec.VesselPersistentId,
                RecordedVesselGuid = rec.RecordedVesselGuid,
                EvaCrewName = rec.EvaCrewName,
                TreeId = rec.TreeId,
                VesselSnapshot = snapshot,
                TerminalStateValue = copy.Situation == "SPLASHED" ? TerminalState.Splashed
                    : StandsInCopy(copy) ? TerminalState.Landed : TerminalState.Orbiting,
            };

        private static bool StandsInCopy(CapturedWorldVessel copy)
            => copy.Situation == "LANDED" || copy.Situation == "SPLASHED" || copy.Situation == "PRELAUNCH";

        /// <summary>
        /// Where the ship of <paramref name="hold"/> goes (<see cref="AskCopyPlace"/>). <paramref name="ship"/>:
        /// its own recording, null when the hold has none. <paramref name="lookBeside"/> false: the ground is
        /// not ready to be read (a load), a taken place on it waits.
        /// </summary>
        internal static HeldShipPlace AskHeldShipPlace(
            RewindVesselHold.Hold hold, Recording ship, string site, bool lookBeside)
        {
            CapturedWorldVessel copy = CapturedWorldVessel.FromVesselNode(hold.Snapshot, isGhost: false);
            Recording standIn = HeldShipStandIn(hold, copy, ship);
            if (!StandsInCopy(copy))
            {
                standIn.TerminalStateValue = TerminalState.Orbiting;
                standIn.TreeId = ship?.TreeId;
            }
            string pid = hold.Entry.Pid.ToString(CultureInfo.InvariantCulture);
            return AskCopyPlace(hold.Snapshot, copy,
                StandsInCopy(copy) && ship != null && IsSurfaceTerminal(ship.TerminalStateValue) ? ship : standIn, standIn,
                "held-" + pid, string.Format(CultureInfo.InvariantCulture, "held ship '{0}' pid={1} guid={2} rec={3}",
                    hold.VesselName ?? "(unnamed)", pid, hold.Entry.LaunchGuid ?? "(none)", hold.Entry.RecordingId ?? "(none)"),
                site, lookBeside);
        }

        /// <summary>
        /// Asks for the place a recording's own snapshot names, where nothing else says where the ship goes,
        /// and puts the spot beside it into <paramref name="snapshot"/> when something stands there. False:
        /// the ship waits (<see cref="WaitForItsPlace"/>), nothing may be put into the world now.
        /// </summary>
        internal static bool TakeCopyPlace(Recording rec, int index, ref ConfigNode snapshot, string site)
        {
            HeldShipPlace place;
            try
            {
                CapturedWorldVessel copy = CapturedWorldVessel.FromVesselNode(snapshot, isGhost: false);
                Recording standIn = CopyStandIn(rec, snapshot, copy);
                place = AskCopyPlace(snapshot, copy,
                    StandsInCopy(copy) && IsSurfaceTerminal(rec.TerminalStateValue) ? rec : standIn, standIn,
                    "rec-" + rec.RecordingId, $"'{rec.VesselName}' rec={rec.RecordingId}", site, lookBeside: true);
            }
            catch (Exception ex)
            {
                place = new HeldShipPlace { Taken = true, Waits = true, Blocker = "(asking threw: " + ex.Message + ")" };
                ParsekLog.WarnRateLimited("Spawner", "copy-place-threw|" + rec.RecordingId,
                    $"Place of '{rec.VesselName}' rec={rec.RecordingId} could not be asked for, it waits: {ex}", 60.0);
            }
            if (place.Waits)
            {
                WaitForItsPlace(rec, index, place.Blocker, site);
                return false;
            }
            PlaceIsFree(rec);
            snapshot = place.PutInto(snapshot);
            return true;
        }

        /// <summary>
        /// Where a ship goes that is put back from <paramref name="snapshot"/>: its own place when that is free
        /// of every real ship (<see cref="AskPlace"/>), else the level spot beside it a ship that comes back
        /// gets (<see cref="TryResolveSpotForTakenPlace"/>), or, in orbit or in the air, a little along its own
        /// orbit, else it waits. A place that cannot be read is not free: the ship waits, named once in the log.
        /// <paramref name="asker"/> carries what the ship was recorded beside.
        /// </summary>
        private static HeldShipPlace AskCopyPlace(
            ConfigNode snapshot, CapturedWorldVessel copy, Recording asker, Recording standIn,
            string key, string shipText, string site, bool lookBeside)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            CelestialBody body = bodies != null && copy.BodyIndex >= 0 && copy.BodyIndex < bodies.Count
                ? bodies[copy.BodyIndex] : null;
            if (body == null)
                return UnknownCopyPlace(key, shipText, string.Format(ic, "body index {0}", copy.BodyIndex));
            if (!StandsInCopy(copy))
                return AskCopyOrbit(snapshot, body, asker, key, shipText, site);
            if (double.IsNaN(copy.Latitude) || double.IsNaN(copy.Longitude)
                || !double.TryParse(snapshot.GetValue("alt"), NumberStyles.Float, ic, out double alt) || double.IsNaN(alt))
                return UnknownCopyPlace(key, shipText, "no latitude, longitude or altitude");

            double lat = copy.Latitude, lon = copy.Longitude;
            SpawnBox box = ResolveSpawnBox(standIn, snapshot, null, body, placedByOrbit: false);
            var (taken, _, blocker, _) = AskPlace(
                asker, body, snapshot, box, body.GetWorldSurfacePosition(lat, lon, alt), site);
            if (!taken)
                return default;

            bool onSite = IsOnLaunchSite(body, lat, lon);
            SurfaceSpawnPlace beside = default;
            bool found = lookBeside && !onSite && TryResolveSpotForTakenPlace(
                standIn, -1, body, box, null, 0u, blocker, lat, lon, alt, out beside);
            var place = new HeldShipPlace
            {
                Taken = true,
                Blocker = blocker,
                Waits = HeldShipWaits(onSite, found, found && IsOnLaunchSite(body, beside.Spot.Latitude, beside.Spot.Longitude)),
            };
            if (!place.Waits)
            {
                place.Latitude = beside.Spot.Latitude;
                place.Longitude = beside.Spot.Longitude;
                place.Altitude = beside.Altitude;
                Quaternion? attitude = ResolveSurfaceRelativeSpawnRotation(standIn, snapshot, null);
                if (beside.GroundTurn.HasValue && attitude.HasValue)
                    place.Rotation = TurnWithGround(beside.GroundTurn, attitude.Value);
            }
            LogCopyPlace(place, key, shipText, site, string.Format(ic, "lat={0:F6} lon={1:F6} taken by {2} onLaunchSite={3}{4}",
                lat, lon, blocker ?? "(unknown)", onSite,
                place.Waits ? "" : string.Format(ic, " {0:F1}m aside", beside.Spot.NudgeMeters)));
            return place;
        }

        // A copy that does not stand is placed by its own orbit, at any distance (stock ProtoVessel.Load).
        private static HeldShipPlace AskCopyOrbit(
            ConfigNode snapshot, CelestialBody body, Recording asker, string key, string shipText, string site)
        {
            Orbit orbit = LoadCopyOrbit(snapshot.GetNode("ORBIT"));
            string nonFinite = "no ORBIT node";
            if (orbit == null || OrbitReseed.HasNonFiniteOrbitElement(orbit, out nonFinite))
                return UnknownCopyPlace(key, shipText, "orbit: " + nonFinite);
            SpawnBox box = ResolveSpawnBox(asker, snapshot, null, body, placedByOrbit: true);
            OrbitSpawnClearanceResult clearance = SpawnCollisionDetector.ResolveOrbitSpawnClearance(
                orbit, body, Planetarium.GetUniversalTime(), box, OrbitRouteCollisionPadding,
                ResolveEndOfRecordingCollisionExemptPid(asker), asker, site, shipText);
            if (clearance.CanSpawn && !clearance.StateChanged)
                return default;
            var place = new HeldShipPlace
            {
                Taken = true, Waits = !clearance.CanSpawn, Blocker = clearance.BlockerName,
                MovedOrbit = clearance.CanSpawn ? clearance.Orbit : null, MovedOrbitBody = body,
            };
            LogCopyPlace(place, key, shipText, site, string.Format(CultureInfo.InvariantCulture,
                "orbit around {0} taken by {1}, {2}", body.name, clearance.BlockerName ?? "(unknown)", clearance.Outcome));
            return place;
        }

        /// <summary>
        /// What is where the orbit of a ship no flight recorded has it at <paramref name="ut"/>, the landing of
        /// a rewind, in the restored world <paramref name="world"/>: null when its place is free. A place that
        /// cannot be read is not free. The load of that world is running, so only its saved ships are asked.
        /// </summary>
        internal static (UnrecordedWorldVessels.SurfacePresence blocker, double distance)? FindOrbitBlockerOfCopy(
            CapturedWorldVessel v, List<ProtoVessel> world, IReadOnlyList<CapturedWorldVessel> captured, double ut)
        {
            string key = "copy-" + v.Pid.ToString(CultureInfo.InvariantCulture);
            string shipText = string.Format(CultureInfo.InvariantCulture, "unrecorded ship '{0}' pid={1}", v.Name, v.Pid);
            try
            {
                List<CelestialBody> bodies = FlightGlobals.Bodies;
                CelestialBody body = bodies != null && v.BodyIndex >= 0 && v.BodyIndex < bodies.Count ? bodies[v.BodyIndex] : null;
                Orbit orbit = body != null ? LoadCopyOrbit(v.Node.GetNode("ORBIT")) : null;
                string unusable = null;
                if (orbit == null || OrbitReseed.HasNonFiniteOrbitElement(orbit, out unusable))
                    return UnknownOrbitOfCopy(key, shipText, unusable ?? (body == null ? "no body" : "no ORBIT node"));
                Vector3d at = orbit.getPositionAtUT(ut);
                SpawnBox box = ResolveSpawnBox(null, v.Node, null, body, placedByOrbit: true);
                List<UnloadedShip> ships = SpawnCollisionDetector.GatherSavedShips(
                    world, at, SpawnCollisionDetector.ReachOf(box), ut, body);
                return PickOrbitBlockerOfCopy(v, at, box, ships, captured, c => c.IsOnSurface
                    ? null : (Vector3d?)LoadCopyOrbit(c.Node?.GetNode("ORBIT"))?.getPositionAtUT(ut));
            }
            catch (Exception ex)
            {
                return UnknownOrbitOfCopy(key, shipText, "asking threw " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static (UnrecordedWorldVessels.SurfacePresence blocker, double distance)? UnknownOrbitOfCopy(
            string key, string shipText, string why)
        {
            SpawnPlaceWait.WarnPlaceUnknown(key, shipText, why);
            return (new UnrecordedWorldVessels.SurfacePresence { Name = "(place not known: " + why + ")" }, double.NaN);
        }

        /// <summary>
        /// Which of <paramref name="ships"/> the copy of <paramref name="v"/> would be in, put at
        /// <paramref name="at"/>? Not itself, and not a ship that flew beside it in the captured world
        /// (<see cref="UnrecordedWorldVessels.FlewThereBeforeTheRewind"/>). Pure.
        /// </summary>
        internal static (UnrecordedWorldVessels.SurfacePresence blocker, double distance)? PickOrbitBlockerOfCopy(
            CapturedWorldVessel v, Vector3d at, SpawnBox box, List<UnloadedShip> ships,
            IReadOnlyList<CapturedWorldVessel> captured, Func<CapturedWorldVessel, Vector3d?> placeAtLanding)
        {
            List<UnloadedShip> others = ships.FindAll(s => s.Pid != v.Pid && !UnrecordedWorldVessels.IsGhostName(s.Name)
                && !UnrecordedWorldVessels.FlewThereBeforeTheRewind(
                    s.Pid, s.LaunchGuid, v.BodyIndex, s.Centre, captured, placeAtLanding));
            if (!SpawnCollisionDetector.TryHitUnloadedShip(others, at, SpawnCollisionDetector.ReachOf(box),
                    SpawnCollisionDetector.RecordedSpotMargin(box, OrbitRouteCollisionPadding),
                    out UnloadedShip hit, out double distance, SpawnCollisionDetector.BoxesAbout(box)))
                return null;
            return (new UnrecordedWorldVessels.SurfacePresence
            {
                Pid = hit.Pid, Guid = hit.LaunchGuid, Name = hit.Name, BodyIndex = v.BodyIndex,
                Latitude = double.NaN, Longitude = double.NaN,
            }, distance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Orbit LoadCopyOrbit(ConfigNode node) => node == null ? null : new OrbitSnapshot(node).Load();

        private static HeldShipPlace UnknownCopyPlace(string key, string shipText, string why)
        {
            SpawnPlaceWait.WarnPlaceUnknown(key, shipText, why);
            return new HeldShipPlace { Taken = true, Waits = true, Blocker = "(place not known: " + why + ")" };
        }

        private static void LogCopyPlace(HeldShipPlace place, string key, string shipText, string site, string where)
            => ParsekLog.InfoRateLimited(RewindVesselHold.Tag, "held-place|" + key + "|" + place.Waits,
                string.Format(CultureInfo.InvariantCulture, "Ship put back from its copy {0}: {1} site={2} {3}",
                    place.Waits ? "waits for its place" : "goes beside its place", shipText, site, where));

        /// <summary>
        /// The same question for an end in orbit or in the air outside flight, where no ship is loaded: an
        /// orbit moves a little along itself, any other place waits when it is taken. False: it waits.
        /// </summary>
        internal static bool TakePlaceOffTheGround(
            Recording rec, int index, CelestialBody body, ConfigNode snapshot, double ut, string site,
            ref Orbit orbit, ref Vector3d velocity, ref double lat, ref double lon, ref double alt)
        {
            SpawnBox box = ResolveSpawnBox(rec, snapshot, LastPointOrNull(rec), body, placedByOrbit: orbit != null);
            if (orbit == null)
            {
                var (taken, _, blocker, _) = AskPlace(
                    rec, body, snapshot, box, body.GetWorldSurfacePosition(lat, lon, alt), site);
                if (taken)
                {
                    WaitForItsPlace(rec, index, blocker, site);
                    return false;
                }
                PlaceIsFree(rec);
                return true;
            }
            OrbitSpawnClearanceResult clearance = SpawnCollisionDetector.ResolveOrbitSpawnClearance(
                orbit, body, ut, box, OrbitRouteCollisionPadding, ResolveEndOfRecordingCollisionExemptPid(rec), rec,
                site, OrbitRouteLogContext(rec, index));
            if (!clearance.CanSpawn)
            {
                BlockOrbitRouteSpawn(rec, index, clearance.BlockerName, lat, lon, alt, clearance.WorldPos);
                return false;
            }
            PlaceIsFree(rec);
            if (clearance.StateChanged)
            {
                orbit = clearance.Orbit;
                velocity = clearance.VelocityZup;
                body.GetLatLonAlt(clearance.WorldPos, out lat, out lon, out alt);
            }
            return true;
        }

        private static bool IsOnLaunchSite(CelestialBody body, double lat, double lon)
            => IsOnLaunchSite(body.name, body.isHomeWorld, body.Radius, lat, lon);

        /// <summary>The start of any launch site, those of a runway's lower levels too.</summary>
        internal static bool IsOnLaunchSite(string bodyName, bool isHomeWorld, double bodyRadius, double lat, double lon)
            => LaunchSiteExclusionZones.ClassifyOnBody(
                bodyName, isHomeWorld, lat, lon, bodyRadius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters,
                LaunchSiteExclusionZones.WithEveryRunwayStart(LaunchSiteExclusionZones.GetAltSiteCircles())).IsHit;
    }
}
