using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The one answer to "on which launch site does this place stand?" (owner ruling 2027-01-02), for the
    /// three that ask it: the recover dialog at the Space Center, the put-away of a flight that ended on a
    /// site (<see cref="VesselSpawner.EvaluateKscEndOfFlightRetirement"/>) and the ship of an older flight
    /// that waits for the Space Center (<see cref="VesselSpawner.WaitsForSpaceCenter"/>).
    ///
    /// <para>In this order: the 50 m circles of <see cref="LaunchSiteExclusionZones"/> on any body; on the
    /// home world the name stock wrote into <c>landedAt</c>, read as
    /// <c>ShipConstruction.FindVesselsLandedAt</c> reads it (<c>landedAt.Contains(site)</c>, decompiled KSP
    /// 1.12.5); and, only for an ending stock never saw (a landing Parsek predicted or corrected), the strip of
    /// the stock KSC Runway. Ground that stock names otherwise, or leaves without a name, is no launch site.</para>
    /// </summary>
    internal static class LaunchSiteGround
    {
        // The stock KSC Runway at its full length, both thresholds. The west one is 60 m behind the measured
        // start spot (HomeSpaceCenter.StockRunwayStartLongitude), the east one the position published for the
        // start of runway 27: no stock file holds either, and the width is not measured.
        internal const double StripWestLatitude = -0.0486;
        internal const double StripWestLongitude = -74.7302;
        internal const double StripEastLatitude = -0.0502;
        internal const double StripEastLongitude = -74.4899;
        internal const double StripHalfWidthMeters = 35.0;
        // LaunchAreaGeometry.Contains holds nothing with a margin of zero.
        private const double NoMarginMeters = 0.001;

        /// <summary>
        /// The stock KSC Runway at one level of its building (<see cref="LaunchSiteExclusionZones.RunwayLevel"/>).
        /// A lower level is shorter: its start is measured further east, and its far end is taken to be as much
        /// further west, which is not measured. Pure.
        /// </summary>
        internal static LaunchArea RunwayStrip(float runwayLevel)
        {
            double shorter = (runwayLevel < 0.25f ? HomeSpaceCenter.FirstLevelRunwayStartLongitude
                : runwayLevel < 0.75f ? HomeSpaceCenter.SecondLevelRunwayStartLongitude
                : HomeSpaceCenter.StockRunwayStartLongitude) - HomeSpaceCenter.StockRunwayStartLongitude;
            return new LaunchArea(LaunchAreaKind.Strip, StripWestLatitude, StripWestLongitude + shorter,
                StripEastLatitude, StripEastLongitude - shorter, StripHalfWidthMeters, NoMarginMeters);
        }

        /// <summary>Whether a place lies on the strip. No margin: what lies beside it is grass. Pure.</summary>
        internal static bool IsOnStockRunway(
            double latitude, double longitude, double bodyRadius, bool kscAtStockPlace, float runwayLevel)
            => kscAtStockPlace
                && LaunchAreaGeometry.Contains(RunwayStrip(runwayLevel), latitude, longitude, bodyRadius);

        /// <summary>The same in the running game.</summary>
        internal static bool IsOnStockRunway(double latitude, double longitude, double bodyRadius)
            => IsOnStockRunway(latitude, longitude, bodyRadius, LiveHomeSpaceCenter.Current.Version == 0,
                LaunchSiteExclusionZones.RunwayLevel());

        /// <summary>
        /// The launch site a place stands on. <paramref name="landedAt"/>: the name stock gave the ground, empty
        /// when it gave none, null when stock never saw the ship on this ground (<see cref="NameStockGave"/>):
        /// only then does the strip count, because stock leaves the grass beside the runway without a name.
        /// <paramref name="circles"/>: <see cref="Circles"/>. <paramref name="homeSites"/>: the launch sites of
        /// the home world by stock's own names. Pure.
        /// </summary>
        internal static LaunchSiteZoneHit At(
            string landedAt, string bodyName, bool isHomeWorld, double latitude, double longitude, double bodyRadius,
            IList<LaunchSiteCircle> circles, IList<string> homeSites, bool kscAtStockPlace, float runwayLevel)
        {
            LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody(bodyName, isHomeWorld, latitude, longitude,
                bodyRadius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, circles);
            if (hit.IsHit || !isHomeWorld)
                return hit;
            if (!string.IsNullOrEmpty(landedAt))
                return SiteNamedBy(landedAt, circles, homeSites);
            return landedAt == null && IsOnStockRunway(latitude, longitude, bodyRadius, kscAtStockPlace, runwayLevel)
                ? new LaunchSiteZoneHit
                    { Kind = KscExclusionZone.Runway, SiteName = LaunchSiteExclusionZones.KscSiteName, IsKsc = true }
                : LaunchSiteZoneHit.None;
        }

        /// <summary>The home-world site a <c>landedAt</c> names: the site of exactly that name, else the
        /// longest one it contains. Pure.</summary>
        internal static LaunchSiteZoneHit SiteNamedBy(
            string landedAt, IList<LaunchSiteCircle> circles, IList<string> homeSites)
        {
            string site = null;
            for (int i = 0; homeSites != null && i < homeSites.Count; i++)
            {
                string name = homeSites[i];
                if (!string.IsNullOrEmpty(name) && (site == null || name.Length > site.Length)
                    && landedAt.IndexOf(name, StringComparison.Ordinal) >= 0)
                    site = name;
            }
            if (site == null)
                return LaunchSiteZoneHit.None;
            bool runway = string.Equals(site, "Runway", StringComparison.Ordinal);
            if (runway || string.Equals(site, "LaunchPad", StringComparison.Ordinal))
                return new LaunchSiteZoneHit
                {
                    Kind = runway ? KscExclusionZone.Runway : KscExclusionZone.Pad,
                    SiteName = LaunchSiteExclusionZones.KscSiteName, IsKsc = true,
                };
            var hit = new LaunchSiteZoneHit { Kind = KscExclusionZone.Pad, SiteName = site };
            for (int i = 0; circles != null && i < circles.Count; i++)
                if (circles[i].BodyName == null && string.Equals(circles[i].SiteName, site, StringComparison.Ordinal))
                    hit.Kind = circles[i].Kind;
            return hit;
        }

        /// <summary><see cref="At(string,string,bool,double,double,double,IList{LaunchSiteCircle},IList{string},bool,float)"/>
        /// with the launch sites of the running game.</summary>
        internal static LaunchSiteZoneHit At(
            string landedAt, string bodyName, bool isHomeWorld, double latitude, double longitude, double bodyRadius)
            => At(landedAt, bodyName, isHomeWorld, latitude, longitude, bodyRadius, Circles(),
                LaunchSiteRegistry.HomeSiteNames(), LiveHomeSpaceCenter.Current.Version == 0,
                LaunchSiteExclusionZones.RunwayLevel());

        /// <summary>
        /// Is a vessel that stands on <paramref name="site"/> asked about at the Space Center? The put-away of
        /// the whole site reads the same answer, so a replay takes nothing away that the player would not have
        /// been asked about. Not one that was rolled out and never launched, wreckage, a flag or a space rock;
        /// what was placed to stay (<see cref="IsPlacedToStay"/>) only on ground stock
        /// itself names as the site, where stock recovers it at the next launch anyway. Pure.
        /// </summary>
        internal static bool AsksAbout(
            VesselType type, bool prelaunch, string landedAt, LaunchSiteZoneHit site, IList<string> homeSites)
            => site.IsHit && !prelaunch && type != VesselType.Debris
                && !SpawnCollisionDetector.ShouldSkipVesselType(type, surfaceReturn: true)
                && (!IsPlacedToStay(type)
                    || (!string.IsNullOrEmpty(landedAt) && SiteNamedBy(landedAt, null, homeSites).IsHit));

        /// <summary>A base, or a part a kerbal set down on the ground: placed science and its control
        /// station, a ground anchor. A part that only fell there is not. Pure.</summary>
        internal static bool IsPlacedToStay(VesselType type)
            => type == VesselType.Base || type == VesselType.DeployedScienceController
                || type == VesselType.DeployedSciencePart || type == VesselType.DeployedGroundPart;

        /// <summary>
        /// The name stock gave the ground under the end snapshot of <paramref name="rec"/>; empty when stock saw
        /// the ship stand there and gave none; null when it never saw that: the snapshot is from the air, or
        /// Parsek wrote the landing into it (a correction leaves the key out, one saved before 1.0.7 left it
        /// empty). Pure.
        /// </summary>
        internal static string NameStockGave(ConfigNode snapshot, Recording rec)
        {
            string name = snapshot?.GetValue("landedAt");
            if (name == null || VesselSnapshotOps.ComputeCorrectedSituation(
                    snapshot.GetValue("sit"), rec.TerminalStateValue) != null)
                return null;
            return name.Length == 0 && PredictedTouchdownStockFate.IsPredictedTouchdown(rec) ? null : name;
        }

        /// <summary>The start circles of every launch site, those of a runway's lower levels too.</summary>
        internal static IList<LaunchSiteCircle> Circles()
            => LaunchSiteExclusionZones.WithEveryRunwayStart(LaunchSiteExclusionZones.GetAltSiteCircles());

        /// <summary>How near a runway's start a place must be for its runway to be worth asking about: longer
        /// than any stock runway.</summary>
        internal const double RunwayReachMeters = 5000.0;

        /// <summary>Whether a place is near enough to a home-world launch site that the name of its ground may be
        /// one, so that a flight that ended far from every site is not read from disk for it. Pure.</summary>
        internal static bool MayStandOnASite(
            double latitude, double longitude, double bodyRadius, IList<LaunchSiteCircle> circles)
            => LaunchSiteExclusionZones.ClassifyOnBody(
                null, true, latitude, longitude, bodyRadius, RunwayReachMeters, circles).IsHit;
    }
}
