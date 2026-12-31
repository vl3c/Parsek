using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The ships that wait for a later saved flight, drawn at the Space Center (flight recorder design 14.1,
    // owner ruling 2026-12-31: "yes, but only if its not on the launchpad or at the start of the runway, so it
    // does not interfere visually with other launches and flights"). Two kinds: a ship whose own replay has ended
    // stands where it ended (its recording's own ghost, StandsWaitingAtKsc), and one a rewind holds back is
    // drawn from the copy the hold keeps until its first use (UpdateHeldShipsKsc).
    public partial class ParsekKSC
    {
        internal const string WaitingTag = "KSCWaiting";
        internal const string WaitPlaceFar = "away-from-the-space-center";

        /// <summary>
        /// Why a ship that waits at this place is not drawn at the Space Center, or null when it is: farther
        /// from the launchpad than the Space Center draws anything (<see cref="WaitPlaceFar"/>), or inside the
        /// circle of a launchpad or of a runway's start, where the next launch stands ("KSC pad", "KSC runway",
        /// "Desert Launch Site pad"). <paramref name="siteCircles"/> are the sites besides the KSC pair,
        /// <see cref="LaunchSiteExclusionZones.WithEveryRunwayStart"/> included. Pure.
        /// </summary>
        internal static string DecideWaitPlaceRefusal(
            string bodyName, bool bodyIsHomeWorld, double latitude, double longitude, double bodyRadius,
            HomeSpaceCenter home, IList<LaunchSiteCircle> siteCircles)
        {
            if (!bodyIsHomeWorld || home == null
                || !(LaunchAreaGeometry.SurfaceDistanceMeters(
                        latitude, longitude, home.PadLatitude, home.PadLongitude, bodyRadius)
                    <= DistanceThresholds.KscGhosts.CullDistanceMeters))
                return WaitPlaceFar;
            LaunchSiteZoneHit hit = LaunchSiteExclusionZones.ClassifyOnBody(
                bodyName, bodyIsHomeWorld: true, latitude, longitude, bodyRadius,
                SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, siteCircles);
            return hit.IsHit
                ? LaunchSiteExclusionZones.DescribeSite(hit.SiteName) + " "
                    + SpawnCollisionDetector.DescribeKscExclusionZone(hit.Kind)
                : null;
        }

        /// <summary>
        /// Does the ghost of <paramref name="rec"/> go on standing where its replay ended? The Tracking Station's
        /// own rule (<see cref="GhostMapPresence.WaitsWhereItLanded"/>), never beside a real ship, and only at a
        /// place that is drawn (<paramref name="placeRefusal"/>, <see cref="DecideWaitPlaceRefusal"/>).
        /// <paramref name="refusedAt"/> names the launchpad or runway a waiting ship is not drawn on, else null.
        /// The cheap questions come first: this is asked for every recording past its end, every frame.
        /// </summary>
        internal static bool StandsWaitingAtKsc(
            Recording rec, double currentUT, Func<Recording, string> placeRefusal,
            Func<Recording, bool> realVesselExists, out string refusedAt)
        {
            refusedAt = null;
            if (rec == null || rec.IsDebris || rec.LoopPlayback || !(currentUT > rec.EndUT)
                || !ParsekFlight.IsSurfaceTerminalState(rec.TerminalStateValue)
                || GhostMapPresence.IsTrackingStationRecordingMaterialized(rec, realVesselExists: false))
                return false;
            string refusal = placeRefusal(rec);
            if (refusal == WaitPlaceFar
                || !GhostMapPresence.WaitsWhereItLanded(rec, currentUT, out _)
                || realVesselExists(rec))
                return false;
            refusedAt = refusal;
            return refusal == null;
        }

        // Recording id -> the refusal of the place its ship stands at. Its end does not move, so it is read once per
        // state of the committed list and of the launch sites.
        private readonly Dictionary<string, string> waitPlaceRefusals = new Dictionary<string, string>(StringComparer.Ordinal);
        private (int store, int home, int sites) waitPlaceVersion;
        private Func<Recording, string> waitPlaceRefusalReader;

        // Recording id -> null while its ship stands here waiting, or the launch site it is not drawn on. For the log.
        private readonly Dictionary<string, string> waitingShipsNoted = new Dictionary<string, string>(StringComparer.Ordinal);

        private string ReadWaitPlaceRefusal(Recording rec)
        {
            var version = (RecordingStore.StateVersion, LiveHomeSpaceCenter.Current.Version, LaunchSiteRegistry.ListVersion);
            if (waitPlaceVersion != version)
            {
                waitPlaceRefusals.Clear();
                waitPlaceVersion = version;
            }
            string id = rec.RecordingId ?? string.Empty;
            if (id.Length > 0 && waitPlaceRefusals.TryGetValue(id, out string known))
                return known;
            string refusal = WaitPlaceFar;
            if (RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                    rec, out string bodyName, out double lat, out double lon, out _))
                refusal = WaitPlaceRefusalAt(LookupBody(bodyName), lat, lon);
            if (id.Length > 0)
                waitPlaceRefusals[id] = refusal;
            return refusal;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string WaitPlaceRefusalAt(CelestialBody body, double lat, double lon)
        {
            if (body == null || !body.isHomeWorld)
                return WaitPlaceFar;
            return DecideWaitPlaceRefusal(body.name, true, lat, lon, body.Radius, LiveHomeSpaceCenter.Current,
                LaunchSiteExclusionZones.WithEveryRunwayStart(LaunchSiteExclusionZones.GetAltSiteCircles()));
        }

        /// <summary>
        /// One recording past its end: whether its ghost stands on, waiting. Its end decision runs all the same, as for
        /// any recording past its end, and a ship that came back by it is no longer waited for.
        /// </summary>
        private bool UpdateWaitingShipKsc(int i, Recording rec, double currentUT)
        {
            if (waitPlaceRefusalReader == null)
                waitPlaceRefusalReader = ReadWaitPlaceRefusal;
            bool stands = StandsWaitingAtKsc(rec, currentUT, waitPlaceRefusalReader,
                RealVesselExistsForRecordingDelegate, out string refusedAt);
            if (stands)
            {
                TrySpawnAtRecordingEnd(i, rec);
                stands = !GhostMapPresence.IsTrackingStationRecordingMaterialized(rec, realVesselExists: false);
            }
            NoteWaitingShip(i, rec, currentUT, stands, refusedAt);
            return stands;
        }

        // One line when a ship starts to wait here, on a launch site or not, and one when it stops.
        private void NoteWaitingShip(int i, Recording rec, double currentUT, bool stands, string refusedAt)
        {
            if (rec.RecordingId == null || (waitingShipsNoted.Count == 0 && !stands && refusedAt == null))
                return;
            bool noted = waitingShipsNoted.TryGetValue(rec.RecordingId, out string before);
            if (!stands && refusedAt == null)
            {
                if (!noted)
                    return;
                waitingShipsNoted.Remove(rec.RecordingId);
                ParsekLog.Info(WaitingTag, string.Format(CultureInfo.InvariantCulture,
                    "Waiting ship no longer waits at the Space Center: #{0} \"{1}\" id={2} UT={3:F1}",
                    i, rec.VesselName, rec.RecordingId, currentUT));
                return;
            }
            if (noted && before == refusedAt)
                return;
            waitingShipsNoted[rec.RecordingId] = refusedAt;
            ParsekLog.Info(WaitingTag, string.Format(CultureInfo.InvariantCulture,
                "Waiting ship {0}: #{1} \"{2}\" id={3} endUT={4:F1} UT={5:F1}",
                refusedAt == null ? "stands at the Space Center" : "not drawn, it stands on the launch site (" + refusedAt + ")",
                i, rec.VesselName, rec.RecordingId, rec.EndUT, currentUT));
        }

        /// <summary>A held ship as this scene shows it, or why it does not.</summary>
        private sealed class KscHeldShip
        {
            public RewindVesselHold.Hold Hold;
            public ConfigNode Snapshot;
            public int HomeVersion;
            public string Refusal;
            public GameObject Ghost;
            public CelestialBody Body;
            public ClaimedVesselHoldPose Pose;
            public Quaternion SurfaceRotation;
        }

        private readonly Dictionary<(uint Pid, string Launch), KscHeldShip> kscHeldShips =
            new Dictionary<(uint Pid, string Launch), KscHeldShip>();
        private readonly List<(uint Pid, string Launch)> kscHeldShipScratch = new List<(uint Pid, string Launch)>();
        private static readonly Func<uint, string, bool> RealVesselOfLaunchExistsDelegate =
            GhostPlaybackLogic.RealVesselOfLaunchExists;
        private Func<uint, string, bool> kscHeldShipDrawnReader;
        private Func<int, bool> kscLoopMemberReader;
        private double kscHeldShipsUT;

        /// <summary>
        /// A held ship by its pid and its launch: two launches of one craft carry the same pid and may be held together
        /// (<see cref="RewindVesselHold.IsSameHeldVessel"/>), each with a copy of its own. Called every frame, so no text is built.
        /// </summary>
        internal static (uint Pid, string Launch) HeldShipKey(ReFlyHoldEntry entry)
        {
            return (entry.Pid, entry.LaunchGuid ?? string.Empty);
        }

        /// <summary>
        /// Draws every ship a rewind holds that stands near the Space Center, from the rewind until its first use
        /// (<see cref="GhostMapPresence.DecideHeldShipHideReason"/>, the Tracking Station's rule). Runs after the
        /// recordings' own ghosts of the frame, to which it yields.
        /// </summary>
        private void UpdateHeldShipsKsc(double currentUT)
        {
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            if (holds.Count == 0 && kscHeldShips.Count == 0)
                return;
            kscHeldShipsUT = currentUT;
            if (kscHeldShipDrawnReader == null)
            {
                kscHeldShipDrawnReader = IsHeldShipDrawnByARecordingKsc;
                kscLoopMemberReader = row => currentLoopUnits.IsMember(row);
            }
            int homeVersion = LiveHomeSpaceCenter.Current.Version;
            kscHeldShipScratch.Clear();
            kscHeldShipScratch.AddRange(kscHeldShips.Keys);
            for (int i = 0; i < holds.Count; i++)
            {
                RewindVesselHold.Hold hold = holds[i];
                if (hold?.Entry == null || hold.Entry.Pid == 0u)
                    continue;
                (uint Pid, string Launch) key = HeldShipKey(hold.Entry);
                if (kscHeldShips.TryGetValue(key, out KscHeldShip ship)
                    && (!ReferenceEquals(ship.Snapshot, hold.Snapshot) || ship.HomeVersion != homeVersion))
                {
                    ReleaseHeldShipKsc(key, "changed");
                    ship = null;
                }
                // A ship that is not drawn here at all is not asked about any further.
                if (ship?.Refusal != null)
                {
                    kscHeldShipScratch.Remove(key);
                    continue;
                }
                string hide = GhostMapPresence.DecideHeldShipHideReason(
                    hold, currentUT, RealVesselOfLaunchExistsDelegate, kscHeldShipDrawnReader);
                if (hide != null)
                {
                    kscHeldShipScratch.Remove(key);
                    if (ship != null)
                        ReleaseHeldShipKsc(key, hide);
                    continue;
                }
                kscHeldShipScratch.Remove(key);
                if (ship == null)
                {
                    ship = BuildHeldShipKsc(hold, homeVersion, currentUT);
                    kscHeldShips[key] = ship;
                }
                if (ship.Refusal == null)
                    PlaceHeldShipKsc(ship);
            }
            for (int i = 0; i < kscHeldShipScratch.Count; i++)
                ReleaseHeldShipKsc(kscHeldShipScratch[i], "hold-dropped");
            kscHeldShipScratch.Clear();
        }

        private bool IsHeldShipDrawnByARecordingKsc(uint pid, string launchGuid)
        {
            return ClaimedVesselHoldGhost.CoveredByRecording(pid, launchGuid, EffectiveState.ComputeERS(), kscHeldShipsUT)
                || GhostMapPresence.IsShipDrawnByARecordingGhost(
                    pid, launchGuid, kscGhosts.Keys, PlaybackRows.All, kscLoopMemberReader);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private KscHeldShip BuildHeldShipKsc(RewindVesselHold.Hold hold, int homeVersion, double currentUT)
        {
            var ship = new KscHeldShip { Hold = hold, Snapshot = hold.Snapshot, HomeVersion = homeVersion };
            if (!ClaimedVesselHoldGhost.TryReadPose(hold.Snapshot, out ship.Pose)
                || FlightGlobals.Bodies == null || ship.Pose.BodyIndex >= FlightGlobals.Bodies.Count)
                ship.Refusal = "snapshot-pose-unreadable";
            else if (!ship.Pose.Landed)
                ship.Refusal = "not-on-the-ground";
            else
            {
                ship.Body = FlightGlobals.Bodies[ship.Pose.BodyIndex];
                ship.Refusal = WaitPlaceRefusalAt(ship.Body, ship.Pose.Lat, ship.Pose.Lon);
            }
            if (ship.Refusal == null)
            {
                ship.SurfaceRotation = ship.Pose.HasRotation
                    ? new Quaternion((float)ship.Pose.RotX, (float)ship.Pose.RotY, (float)ship.Pose.RotZ, (float)ship.Pose.RotW)
                    : Quaternion.identity;
                // A copy that cannot be drawn is refused once, not tried again on every frame.
                try
                {
                    GhostBuildResult build = GhostVisualBuilder.BuildTimelineGhostFromSnapshot(
                        new Recording
                        {
                            VesselName = hold.VesselName,
                            RecordedVesselName = hold.VesselName,
                            VesselPersistentId = hold.Entry.Pid,
                            GhostVisualSnapshot = hold.Snapshot,
                        },
                        "Parsek_KSC_Held_" + hold.Entry.Pid.ToString(CultureInfo.InvariantCulture),
                        RaceLooks.OwnGhosts);
                    ship.Ghost = build?.root;
                    if (ship.Ghost == null)
                        ship.Refusal = "ghost-build-failed";
                }
                catch (Exception ex)
                {
                    ship.Refusal = "threw " + ParsekLog.DescribeException(ex);
                }
            }
            ParsekLog.Info(WaitingTag, FormatHeldShipLine(hold, ship.Refusal, ship.Pose, currentUT));
            return ship;
        }

        /// <summary>The line written once when a held ship is first shown here, or refused.</summary>
        internal static string FormatHeldShipLine(
            RewindVesselHold.Hold hold, string refusal, ClaimedVesselHoldPose pose, double currentUT)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Held ship {0}: pid={1} name='{2}' lat={3:F4} lon={4:F4} firstClaimUT={5:F1} UT={6:F1} evidence={7}",
                refusal == null ? "stands at the Space Center" : "not drawn at the Space Center (" + refusal + ")",
                hold.Entry.Pid, hold.VesselName ?? "(unnamed)", pose.Lat, pose.Lon,
                hold.Entry.FirstClaimUT, currentUT, hold.Entry.Evidence ?? "(none)");
        }

        // Placed anew each frame like every ghost here, so a move of the scene's origin needs no other handling.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PlaceHeldShipKsc(KscHeldShip ship)
        {
            if (ship.Ghost == null || ship.Body == null)
                return;
            ship.Ghost.transform.position = ship.Body.GetWorldSurfacePosition(ship.Pose.Lat, ship.Pose.Lon, ship.Pose.Alt);
            ship.Ghost.transform.rotation = ship.Body.bodyTransform.rotation * ship.SurfaceRotation;
            bool near = !IsPastKscCullDistance(ship.Ghost);
            if (ship.Ghost.activeSelf != near)
                ship.Ghost.SetActive(near);
        }

        private void ReleaseHeldShipKsc((uint Pid, string Launch) key, string reason)
        {
            if (!kscHeldShips.TryGetValue(key, out KscHeldShip ship))
                return;
            kscHeldShips.Remove(key);
            if (ship.Refusal != null)
                return;
            DestroyHeldShipObjectKsc(ship);
            ParsekLog.Info(WaitingTag, string.Format(CultureInfo.InvariantCulture,
                "Held ship no longer stands at the Space Center: pid={0} name='{1}' reason={2} UT={3:F1}",
                key.Pid, ship.Hold.VesselName ?? "(unnamed)", reason, kscHeldShipsUT));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DestroyHeldShipObjectKsc(KscHeldShip ship)
        {
            if (ship.Ghost != null)
                Destroy(ship.Ghost);
            ship.Ghost = null;
        }

        private void ClearHeldShipsKsc(string reason)
        {
            if (kscHeldShips.Count == 0)
                return;
            kscHeldShipScratch.Clear();
            kscHeldShipScratch.AddRange(kscHeldShips.Keys);
            for (int i = 0; i < kscHeldShipScratch.Count; i++)
                ReleaseHeldShipKsc(kscHeldShipScratch[i], reason);
            kscHeldShipScratch.Clear();
        }
    }
}
