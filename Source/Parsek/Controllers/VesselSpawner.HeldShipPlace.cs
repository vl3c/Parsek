using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Where a held ship stands when it is put back: default, exactly where its copy says.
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

        /// <summary><paramref name="copy"/> itself, or a copy of it at the spot beside.</summary>
        internal ConfigNode PutInto(ConfigNode copy)
        {
            if (!Taken || Waits || copy == null)
                return copy;
            CultureInfo ic = CultureInfo.InvariantCulture;
            ConfigNode moved = copy.CreateCopy();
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

        /// <summary>
        /// Where the ship of <paramref name="hold"/> goes: its own place when that is free of every real ship
        /// (<see cref="AskPlace"/>), else the level spot beside it a ship that comes back gets
        /// (<see cref="TryResolveSpotForTakenPlace"/>), else it waits. Only a copy that stands on the ground or
        /// floats is asked about. <paramref name="ship"/>: the ship's own recording, null when the hold has none.
        /// <paramref name="lookBeside"/> false: the ground is not ready to be read (a load), a taken place waits.
        /// </summary>
        internal static HeldShipPlace AskHeldShipPlace(
            RewindVesselHold.Hold hold, Recording ship, string site, bool lookBeside)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            CapturedWorldVessel copy = CapturedWorldVessel.FromVesselNode(hold.Snapshot, isGhost: false);
            List<CelestialBody> bodies = FlightGlobals.Bodies;
            bool stands = copy.Situation == "LANDED" || copy.Situation == "SPLASHED" || copy.Situation == "PRELAUNCH";
            if (!stands || bodies == null || copy.BodyIndex < 0 || copy.BodyIndex >= bodies.Count
                || double.IsNaN(copy.Latitude) || double.IsNaN(copy.Longitude)
                || !double.TryParse(hold.Snapshot.GetValue("alt"), NumberStyles.Float, ic, out double alt))
            {
                ParsekLog.VerboseRateLimited(RewindVesselHold.Tag, "held-place-not-asked|" + hold.Entry.Pid.ToString(ic),
                    string.Format(ic, "Place of held ship '{0}' pid={1} not asked for: sit={2} body={3}",
                        hold.VesselName ?? "(unnamed)", hold.Entry.Pid, copy.Situation ?? "(none)", copy.BodyIndex));
                return default;
            }
            CelestialBody body = bodies[copy.BodyIndex];
            double lat = copy.Latitude, lon = copy.Longitude;
            Recording standIn = HeldShipStandIn(hold, copy, ship);
            SpawnBox box = ResolveSpawnBox(standIn, hold.Snapshot, null, body, placedByOrbit: false);
            var (taken, _, blocker, _) = AskPlace(
                ship != null && IsSurfaceTerminal(ship.TerminalStateValue) ? ship : standIn, body, hold.Snapshot, box, body.GetWorldSurfacePosition(lat, lon, alt), site);
            if (!taken)
                return default;

            bool onSite = IsOnLaunchSite(body, lat, lon);
            SurfaceSpawnPlace beside = default;
            bool found = lookBeside && !onSite && TryResolveSpotForTakenPlace(
                standIn, -1, body, box, null, 0u, blocker, lat, lon, alt, out beside);
            var place = new HeldShipPlace
            {
                Taken = true,
                Waits = HeldShipWaits(onSite, found, found && IsOnLaunchSite(body, beside.Spot.Latitude, beside.Spot.Longitude)),
            };
            if (!place.Waits)
            {
                place.Latitude = beside.Spot.Latitude;
                place.Longitude = beside.Spot.Longitude;
                place.Altitude = beside.Altitude;
                Quaternion? attitude = ResolveSurfaceRelativeSpawnRotation(standIn, hold.Snapshot, null);
                if (beside.GroundTurn.HasValue && attitude.HasValue)
                    place.Rotation = TurnWithGround(beside.GroundTurn, attitude.Value);
            }
            ParsekLog.InfoRateLimited(RewindVesselHold.Tag,
                "held-place|" + hold.Entry.Pid.ToString(ic) + "|" + place.Waits.ToString(ic), string.Format(ic,
                    "Held ship {0}: '{1}' pid={2} guid={3} rec={4} site={5} lat={6:F6} lon={7:F6} taken by {8} onLaunchSite={9}{10}",
                    place.Waits ? "waits for its place" : "goes beside its place",
                    hold.VesselName ?? "(unnamed)", hold.Entry.Pid, hold.Entry.LaunchGuid ?? "(none)",
                    hold.Entry.RecordingId ?? "(none)", site, lat, lon, blocker ?? "(unknown)", onSite,
                    place.Waits ? "" : string.Format(ic, " {0:F1}m aside", beside.Spot.NudgeMeters)));
            return place;
        }

        private static bool IsOnLaunchSite(CelestialBody body, double lat, double lon)
            => LaunchSiteExclusionZones.ClassifyOnBody(
                body.name, body.isHomeWorld, lat, lon, body.Radius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters,
                LaunchSiteExclusionZones.WithEveryRunwayStart(LaunchSiteExclusionZones.GetAltSiteCircles())).IsHit;
    }
}
