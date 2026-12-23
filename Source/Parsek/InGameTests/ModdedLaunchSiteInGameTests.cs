using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks of launch sites a mod added or moved (todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY).
    /// Consumers: lanes <c>KKS-1</c> and <c>KSW-1</c> on the <c>modded-sites</c> install, whose
    /// test sites are committed in <c>harness/provision/gamedata/ParsekTestLaunchSites</c>.
    /// </summary>
    public class ModdedLaunchSiteInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string KerbinSite = "Parsek Test Pad";
        private const string MunSite = "Parsek Test Mun Pad";
        private const string DunaSite = "Parsek Test Duna Pad";

        // A spawn transform may sit a little off its group centre; well inside the 50 m circle.
        private const double SitePositionToleranceMeters = 10.0;
        private const double HomeCenterToleranceMeters = 5.0;

        [InGameTest(Category = "ModdedLaunchSites", Scene = GameScenes.SPACECENTER,
            Description = "Every Kerbal Konstructs test pad has its put-away circle at the position its config names, on its own body (lanes KKS-1, KSW-1)")]
        public void EachModSite_HasItsCircle_OnItsOwnBody()
        {
            if (!LaunchSiteRegistry.TryGetBody(MunSite, out string munBody))
                InGameAssert.Skip("needs the modded-sites install (Kerbal Konstructs and the test pads)");
            InGameAssert.AreEqual("Mun", munBody, "the Mun pad's body");
            CheckSite(KerbinSite, "Kerbin", null, -0.2, -74.65);
            CheckSite(MunSite, "Mun", "Mun", 0.77462, -124.68787);
            // Another planet: the position stock stores for its spawn point is far off.
            CheckSite(DunaSite, "Duna", "Duna", -5, 20);
        }

        private static void CheckSite(string site, string bodyName, string circleBody, double lat, double lon)
        {
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            InGameAssert.IsTrue(LaunchSiteRegistry.TryGetBody(site, out string registered) && registered == bodyName,
                site + " is registered on " + bodyName);
            PSystemSetup.SpaceCenterFacility facility = PSystemSetup.Instance.GetSpaceCenterFacility(site);
            facility.spawnPoints[0].GetSpawnPointLatLonAlt(out double storedLat, out double storedLon, out _);
            double storedOff = LaunchAreaGeometry.SurfaceDistanceMeters(storedLat, storedLon, lat, lon, body.Radius);
            int found = 0;
            IList<LaunchSiteCircle> circles = LaunchSiteExclusionZones.GetAltSiteCircles();
            for (int i = 0; i < circles.Count; i++)
            {
                LaunchSiteCircle c = circles[i];
                if (c.SiteName != site)
                    continue;
                found++;
                double off = LaunchAreaGeometry.SurfaceDistanceMeters(
                    c.Latitude, c.Longitude, lat, lon, body.Radius);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ModdedLaunchSites site: name='{0}' body={1} kind={2} lat={3:F5} lon={4:F5} offMeters={5:F1} storedOffMeters={6:F1}",
                    site, c.BodyName ?? "home", c.Kind, c.Latitude, c.Longitude, off, storedOff));
                InGameAssert.AreEqual(circleBody, c.BodyName, "circle body of " + site);
                InGameAssert.IsTrue(off < SitePositionToleranceMeters,
                    string.Format(IC, "{0} circle is {1:F1} m from its config position", site, off));
            }
            InGameAssert.AreEqual(1, found, "circles of " + site);
        }

        [InGameTest(Category = "ModdedLaunchSites", Scene = GameScenes.SPACECENTER,
            Description = "Parsek's launch pad and runway positions are where the game's own spawn points stand, also after a mod moved the space center (lanes KKS-1, KSW-1)")]
        public void HomeSpaceCenter_StandsWhereTheGamesSpawnPointsDo()
        {
            HomeSpaceCenter home = LiveHomeSpaceCenter.Current;
            CheckHome("LaunchPad", home.PadLatitude, home.PadLongitude, home.Version);
            CheckHome("Runway", home.RunwayThresholdLatitude, home.RunwayThresholdLongitude, home.Version);
        }

        private static void CheckHome(string facility, double lat, double lon, int version)
        {
            PSystemSetup.SpaceCenterFacility f = PSystemSetup.Instance.GetSpaceCenterFacility(facility);
            InGameAssert.IsTrue(f != null && f.spawnPoints != null && f.spawnPoints.Length > 0,
                facility + " has a spawn point");
            Transform spawn = f.spawnPoints[0].GetSpawnPointTransform();
            f.hostBody.GetLatLonAlt(spawn.position, out double liveLat, out double liveLon, out _);
            double off = LaunchAreaGeometry.SurfaceDistanceMeters(lat, lon, liveLat, liveLon, f.hostBody.Radius);
            double fromStock = LaunchAreaGeometry.SurfaceDistanceMeters(
                HomeSpaceCenter.StockPadLatitude, HomeSpaceCenter.StockPadLongitude, liveLat, liveLon,
                f.hostBody.Radius);
            // An unmoved space center keeps the stock constants, which are only near the spawn points.
            double allowed = version == 0
                ? LiveHomeSpaceCenter.KeepStockWithinMeters
                : HomeCenterToleranceMeters;
            ParsekLog.Info("TestRunner", string.Format(IC,
                "ModdedLaunchSites home: facility={0} version={1} live={2:F5},{3:F5} offMeters={4:F2} fromStockPadMeters={5:F0}",
                facility, version, liveLat, liveLon, off, fromStock));
            InGameAssert.IsTrue(off < allowed,
                string.Format(IC, "{0} is {1:F1} m from the game's spawn point", facility, off));
        }

        [InGameTest(Category = "ModdedLaunchSites", Scene = GameScenes.SPACECENTER,
            Description = "A flight recorded from the Mun test pad names it as its launch site and is a free supply route origin (lane KKS-1)")]
        public void AFlightFromTheMunSite_IsAFreeRouteOrigin()
        {
            Recording launch = null;
            foreach (Recording rec in EffectiveState.ComputeERS())
            {
                if (string.Equals(rec.LaunchSiteName, MunSite, StringComparison.Ordinal))
                    launch = rec;
            }
            if (launch == null)
                InGameAssert.Skip("needs a committed flight from " + MunSite + " (lane KKS-1)");
            InGameAssert.AreEqual("Mun", launch.StartBodyName, "start body");
            InGameAssert.IsTrue(RouteAnalysisEngine.IsKscOriginRecording(launch), "free route origin");
            string label = RouteCreationFormatters.FormatOriginName(
                new RouteCreationFormatters.RouteOriginIdentity
                {
                    Kind = RouteCreationFormatters.RouteOriginKind.Ksc,
                    BodyName = launch.StartBodyName,
                    LaunchSiteName = launch.LaunchSiteName,
                }, withLaunchSite: false, unknown: "-");
            InGameAssert.AreEqual(MunSite, label, "origin label");
            ParsekLog.Info("TestRunner", string.Format(IC,
                "ModdedLaunchSites origin PASS: rec={0} body={1} site='{2}' label='{3}'",
                launch.RecordingId, launch.StartBodyName, launch.LaunchSiteName, label));
        }
    }
}
