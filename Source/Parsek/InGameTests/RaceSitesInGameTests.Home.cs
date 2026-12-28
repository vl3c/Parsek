using CommNet;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// What stock itself shows and counts as "home" follows the moved space center (multiplayer R2-11):
    /// the map's KSC marker, the distance a recovery is paid by, and the ground station that gives a craft
    /// its signal. The Space Center's camera and the longitude of the morning warp are read by
    /// <c>HomeSiteMoved</c>.
    /// </summary>
    public partial class RaceSitesInGameTests
    {
        [InGameTest(Category = "RaceSitesTrackingStation", Scene = GameScenes.TRACKSTATION,
            Description = "In a race save the map's KSC marker stands on the runway of the player's own site.")]
        public void MapKscNode()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            SiteRow home = HomeSite;
            CelestialBody world = FlightGlobals.GetHomeBody();
            LaunchArea runway = LaunchArea.Strip(
                SiteRow.StockRunwayWestLatitude, SiteRow.StockRunwayWestLongitude + home.LongitudeShift,
                SiteRow.StockRunwayEastLatitude, SiteRow.StockRunwayEastLongitude + home.LongitudeShift,
                SiteRow.RunwayHalfWidthMeters, SiteRow.RunwayAreaMarginMeters);
            int found = 0;
            foreach (SiteNode node in MapView.fetch.siteNodes)
            {
                if (node.siteObject.GetName() != "KSC")
                    continue;
                found++;
                // Drawn at the first, labelled from the second, which stock reads once per scene.
                Vector3d at = node.siteObject.GetWorldPos().position;
                double latitude = world.GetLatitude(at), longitude = world.GetLongitude(at);
                ParsekLog.Info(Tag, "MapKscNode: slot=" + home.SiteSlot + " at=" + G(latitude) + "," + G(longitude)
                    + " waypoint=" + G(node.wayPoint.latitude) + "," + G(node.wayPoint.longitude));
                InGameAssert.IsTrue(LaunchAreaGeometry.Contains(runway, latitude, longitude, world.Radius),
                    "the KSC marker is beside the home runway: " + G(latitude) + "," + G(longitude));
                InGameAssert.IsTrue(LaunchAreaGeometry.Contains(runway, node.wayPoint.latitude,
                        node.wayPoint.longitude, world.Radius),
                    "the KSC marker's waypoint is beside the home runway: " + G(node.wayPoint.latitude) + ","
                    + G(node.wayPoint.longitude));
            }
            InGameAssert.AreEqual(1, found, "KSC markers on the map");
        }

        [InGameTest(Category = "RaceSitesFlight", Scene = GameScenes.FLIGHT,
            Description = "In a race save stock measures a recovery from the player's own site: next to nothing from "
                + "its launch pad, and the true distance from the pads of the others.")]
        public void RecoveryDistance()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            SiteRow home = HomeSite;
            CelestialBody world = FlightGlobals.GetHomeBody();
            foreach (SiteRow site in Rows)
            {
                // What VesselRecovery and the recovery dialog ask for a landed craft.
                double meters = SpaceCenter.Instance.GreatCircleDistance(
                    world.GetRelSurfaceNVector(site.PadLatitude, site.PadLongitude));
                double wanted = LaunchAreaGeometry.SurfaceDistanceMeters(home.CentreLatitude, home.CentreLongitude,
                    site.PadLatitude, site.PadLongitude, world.Radius);
                ParsekLog.Info(Tag, "RecoveryDistance: home=" + home.SiteSlot + " pad=" + site.SiteSlot + " meters=" + F(meters)
                    + " fromCentre=" + F(wanted));
                InGameAssert.IsTrue(System.Math.Abs(meters - wanted) < 6000.0 && (site != home || meters < 3000.0),
                    "the pad of site " + site.SiteSlot + " counts as " + F(meters) + " m from home");
            }
        }

        [InGameTest(Category = "RaceSitesFlight", Scene = GameScenes.FLIGHT,
            Description = "In a race save the circles in which a parked flight has ended lie on the launch pad and the "
                + "runway of the player's own site, and on none of the others.")]
        public void RetirementCirclesAtHome()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            SiteRow home = HomeSite;
            CelestialBody world = FlightGlobals.GetHomeBody();
            world.GetLatLonAlt(LaunchPad.spawnPoints[0].GetSpawnPointTransform().position,
                out double latitude, out double longitude, out _);
            ParsekLog.Info(Tag, "RetirementCirclesAtHome: slot=" + home.SiteSlot + " version=" + LiveHomeSpaceCenter.Current.Version
                + " pad=" + G(LiveHomeSpaceCenter.Current.PadLatitude) + "," + G(LiveHomeSpaceCenter.Current.PadLongitude)
                + " launchPoint=" + G(latitude) + "," + G(longitude));
            InGameAssert.AreEqual(KscExclusionZone.Pad, KscZone(latitude, longitude, world), "the home launch pad");
            // The fully built runway's start, whatever level stands (LiveHomeSpaceCenter.Resolve).
            InGameAssert.AreEqual(KscExclusionZone.Runway, KscZone(LiveHomeSpaceCenter.Current.RunwayStartLatitude,
                LiveHomeSpaceCenter.Current.RunwayStartLongitude, world), "the home runway");
            foreach (SiteRow site in Rows)
                if (site != home)
                    InGameAssert.AreEqual(KscExclusionZone.None, KscZone(site.PadLatitude, site.PadLongitude, world),
                        "the launch pad of site " + site.SiteSlot);
        }

        private static KscExclusionZone KscZone(double latitude, double longitude, CelestialBody world)
            => SpawnCollisionDetector.ClassifyKscExclusionZone(latitude, longitude, world.Radius,
                SpawnCollisionDetector.DefaultKscExclusionRadiusMeters);

        [InGameTest(Category = "RaceSitesFlight", Scene = GameScenes.FLIGHT,
            Description = "In a race save the space center's own ground station sends from the player's own site, "
                + "where the network has it.")]
        public void HomeGroundStation()
        {
            if (!RaceGate.HasRaceMark)
            {
                InGameAssert.Skip("requires a race save");
                return;
            }
            if (!CommNetScenario.CommNetEnabled || !CommNetNetwork.Initialized)
            {
                InGameAssert.Skip("requires a game with the communication network on");
                return;
            }
            SiteRow home = HomeSite;
            CelestialBody world = FlightGlobals.GetHomeBody();
            int found = 0;
            foreach (CommNetHome station in SpaceCenter.Instance.GetComponentInParent<PQSCity>()
                .GetComponentsInChildren<CommNetHome>(true))
            {
                if (!station.isKSC)
                    continue;
                found++;
                var node = (CommNode)typeof(CommNetHome).GetField("comm", System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.NonPublic).GetValue(station);
                InGameAssert.IsTrue(node != null && node.Net != null, "the network has the space center's station");
                double off = LaunchAreaGeometry.SurfaceDistanceMeters(world.GetLatitude(node.precisePosition),
                    world.GetLongitude(node.precisePosition), home.CentreLatitude, home.CentreLongitude, world.Radius);
                double altitude = world.GetAltitude(node.precisePosition);
                ParsekLog.Info(Tag, "HomeGroundStation: home=" + home.SiteSlot + " station=" + station.nodeName + " offCentre=" + F(off)
                    + " altitude=" + F(altitude));
                InGameAssert.IsTrue(off < 3000.0, "the station sends " + F(off) + " m from its site's centre");
                InGameAssert.IsTrue(altitude > home.GroundHeightMeters - 5.0 && altitude < home.GroundHeightMeters + 200.0,
                    "the station sends from " + F(altitude) + " m");
            }
            InGameAssert.AreEqual(1, found, "stations of the space center");
        }

        private static string G(double degrees) => degrees.ToString("F5", System.Globalization.CultureInfo.InvariantCulture);
    }
}
