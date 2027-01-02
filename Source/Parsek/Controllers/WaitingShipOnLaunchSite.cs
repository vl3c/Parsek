using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// Is a ship that waits for a later saved flight left out of the flight view, because it stands on a launchpad or
    /// at the start of a runway, where the player's next ship starts (flight recorder design 14.1, owner ruling
    /// 2026-12-31)? Only its model is left out, and only while it waits: its replay, its map vessel and its relay go
    /// on. One of these is kept with each waiting ship; the place and the flights that come to it are read once per
    /// state of the committed list and of the launch sites.
    /// </summary>
    internal sealed class WaitingShipOnLaunchSite
    {
        internal const string Tag = "FlightWaiting";

        /// <summary>A wait no longer than this is a pause in one visit: the ship is not left out for it.</summary>
        internal const double ShortWaitSeconds = 60.0;

        /// <summary>A flight that ends this near the ship comes to it (physics range on the ground).</summary>
        internal const double VisitorRangeMeters = 2500.0;

        /// <summary>The last stretch of such a flight, in which the ship it comes to is shown.</summary>
        internal const double VisitorLeadSeconds = 3600.0;

        private (int Store, int Home, int Sites) readAt = (int.MinValue, int.MinValue, int.MinValue);
        private string readForUse;
        private string site;
        private readonly List<Recording> visitors = new List<Recording>();
        private string noted;

        /// <summary>
        /// The launch site at this place ("KSC pad", "KSC runway", "Desert Launch Site pad"), or null.
        /// <paramref name="siteCircles"/> are the sites besides the KSC pair,
        /// <see cref="LaunchSiteExclusionZones.WithEveryRunwayStart"/> included. Pure.
        /// </summary>
        internal static string SiteAt(string bodyName, bool bodyIsHomeWorld, double latitude, double longitude,
            double bodyRadius, IList<LaunchSiteCircle> siteCircles)
        {
            LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody(
                bodyName, bodyIsHomeWorld, latitude, longitude, bodyRadius,
                SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, siteCircles);
            return hit.IsHit
                ? LaunchSiteExclusionZones.DescribeSite(hit.SiteName) + " "
                    + SpawnCollisionDetector.DescribeKscExclusionZone(hit.Kind)
                : null;
        }

        /// <summary>
        /// Why a ship that waits on a launch site is shown all the same, or null when it is left out: the camera is on
        /// it, the whole wait is a short pause, or a flight that comes to it is in its last hour (a tanker that drives
        /// up to dock, the kerbal who walks around his parked ship). Pure.
        /// </summary>
        internal static string DecideShownBecause(
            double currentUT, double waitsFromUT, double waitsUntilUT, bool watched, IList<Recording> visitors)
        {
            if (watched)
                return "watched";
            if (waitsUntilUT - waitsFromUT <= ShortWaitSeconds)
                return "short-wait";
            for (int i = 0; visitors != null && i < visitors.Count; i++)
            {
                Recording visitor = visitors[i];
                if (visitor.GhostVisible && currentUT >= visitor.StartUT && currentUT <= visitor.EndUT
                    && currentUT >= visitor.EndUT - VisitorLeadSeconds)
                    return "visited";
            }
            return null;
        }

        /// <summary>
        /// The flights that come to the waiting ship: those of its own missions and of the mission that uses it next
        /// (<paramref name="useRecordingId"/>) that end on the ground beside it. Into <paramref name="into"/>.
        /// </summary>
        internal static void CollectVisitors(IReadOnlyList<Recording> recordings, uint pid, string launchGuid,
            string ownRecordingId, string useRecordingId, string bodyName, double latitude, double longitude,
            double bodyRadius, List<Recording> into)
        {
            into.Clear();
            var missions = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; recordings != null && i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec != null && !string.IsNullOrEmpty(rec.TreeId)
                    && (IsNamed(rec, ownRecordingId) || IsNamed(rec, useRecordingId)
                        || VesselLaunchIdentity.HeldShipIsRecordedShip(
                            rec.VesselPersistentId, rec.RecordedVesselGuid, pid, launchGuid)))
                    missions.Add(rec.TreeId);
            }
            for (int i = 0; missions.Count > 0 && i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || rec.IsDebris || rec.LoopPlayback || IsNamed(rec, ownRecordingId)
                    || string.IsNullOrEmpty(rec.TreeId) || !missions.Contains(rec.TreeId)
                    || !RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                        rec, out string endBody, out double endLat, out double endLon, out _)
                    || !string.Equals(endBody, bodyName, StringComparison.Ordinal)
                    || !(LaunchAreaGeometry.SurfaceDistanceMeters(latitude, longitude, endLat, endLon, bodyRadius)
                        <= VisitorRangeMeters))
                    continue;
                into.Add(rec);
            }
        }

        private static bool IsNamed(Recording rec, string id)
            => !string.IsNullOrEmpty(id) && string.Equals(rec.RecordingId, id, StringComparison.Ordinal);

        /// <summary>The site a ship is left out on, whose replay ended and that stands until its next use; null when it is shown.</summary>
        internal string LeftOutOn(Recording rec, string useRecordingId, double untilUT, double currentUT, bool watched)
        {
            if (rec == null)
                return null;
            if (IsStale(useRecordingId)
                && RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                    rec, out string bodyName, out double lat, out double lon, out _))
                Read(ResolveBody(bodyName), lat, lon, rec.VesselPersistentId, rec.RecordedVesselGuid,
                    rec.RecordingId, useRecordingId);
            return Decide(rec.VesselName, rec.RecordingId, currentUT, rec.EndUT, untilUT, watched);
        }

        /// <summary>
        /// The same for the stand-in of a ship that is held for its next use. It waits since the rewind, whenever this
        /// scene began, so the last seconds of the wait are no short pause.
        /// </summary>
        internal string LeftOutOn(CelestialBody body, double lat, double lon, string vesselName, uint pid, string launchGuid,
            string useRecordingId, double untilUT, double currentUT)
        {
            if (IsStale(useRecordingId))
                Read(body, lat, lon, pid, launchGuid, null, useRecordingId);
            return Decide(vesselName, null, currentUT, double.NegativeInfinity, untilUT, watched: false);
        }

        private bool IsStale(string useRecordingId)
        {
            var now = (RecordingStore.StateVersion, LiveHomeSpaceCenter.Current.Version, LaunchSiteRegistry.ListVersion);
            if (readAt == now && string.Equals(readForUse, useRecordingId, StringComparison.Ordinal))
                return false;
            readAt = now;
            readForUse = useRecordingId;
            site = null;
            visitors.Clear();
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static CelestialBody ResolveBody(string bodyName)
        {
            try
            {
                return LiveVesselSnapshot.TryResolveBodyByName(bodyName, out CelestialBody body) ? body : null;
            }
            catch (Exception ex)
            {
                if (!LiveVesselSnapshot.IsHeadlessBodyRegistryFailure(ex) && !VesselSpawner.IsHeadlessKspAccessFailure(ex))
                    throw;
                return null;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Read(CelestialBody body, double lat, double lon, uint pid, string launchGuid,
            string ownRecordingId, string useRecordingId)
        {
            if (object.ReferenceEquals(body, null))
                return;
            string bodyName = body.bodyName;
            site = SiteAt(bodyName, body.isHomeWorld, lat, lon, body.Radius,
                LaunchSiteExclusionZones.WithEveryRunwayStart(LaunchSiteExclusionZones.GetAltSiteCircles()));
            if (site != null)
                CollectVisitors(EffectiveState.ComputeERS(), pid, launchGuid, ownRecordingId, useRecordingId,
                    bodyName, lat, lon, body.Radius, visitors);
        }

        private string Decide(string vesselName, string recordingId, double currentUT, double fromUT, double untilUT, bool watched)
        {
            if (site == null)
                return null;
            string shownBecause = DecideShownBecause(currentUT, fromUT, untilUT, watched, visitors);
            string answer = shownBecause ?? "left-out";
            if (!string.Equals(answer, noted, StringComparison.Ordinal))
            {
                noted = answer;
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                    "Waiting ship {0}: \"{1}\" id={2} site={3} UT={4:F1} from={5:F1} until={6:F1} visitors={7}",
                    shownBecause == null ? "not drawn, it stands on a launch site"
                        : "drawn on a launch site (" + shownBecause + ")",
                    vesselName ?? "(unnamed)", recordingId ?? "(held)", site, currentUT, fromUT, untilUT, visitors.Count));
            }
            return shownBecause == null ? site : null;
        }
    }
}
