using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // KSC end-of-flight retirement: the retirement decision, its zone text and the retired-final-flight predicates.
    public static partial class VesselSpawner
    {
        /// <summary>Outcome of <see cref="EvaluateKscEndOfFlightRetirement"/>.</summary>
        internal struct KscRetirementDecision
        {
            public KscExclusionZone Zone;
            /// <summary>Site name of the circle hit ("KSC" for the KSC pair).</summary>
            public string SiteName;
            public bool IsKsc;
            public double Latitude;
            public double Longitude;
            public string BodyName;
            public TerminalState? EffectiveTerminal;
            public bool Retire => Zone != KscExclusionZone.None;
        }

        /// <summary>
        /// The terminal state a spawn would honour: the stamped
        /// <see cref="Recording.TerminalStateValue"/>, or for an un-finalized recording
        /// the snapshot situation mapped the way the finalize path would have stamped it
        /// (<see cref="GhostPlaybackLogic.TryMapSituationNameToTerminalState"/>; PRELAUNCH
        /// maps to Landed). Null when neither is available.
        /// </summary>
        internal static TerminalState? ResolveEffectiveTerminalForRetirement(Recording rec)
        {
            if (rec == null)
                return null;
            if (rec.TerminalStateValue.HasValue)
                return rec.TerminalStateValue.Value;
            TerminalState mapped;
            if (rec.VesselSnapshot != null
                && GhostPlaybackLogic.TryMapSituationNameToTerminalState(
                    rec.VesselSnapshot.GetValue("sit"), out mapped))
                return mapped;
            return null;
        }

        /// <summary>
        /// The EVA exemption of the KSC end-of-flight retirement (an EVA kerbal has no vessel to
        /// park and its pad spawn was never blocked): true when the recording is an EVA branch
        /// (<see cref="Recording.EvaCrewName"/>) or its own vessel is a kerbal on EVA, read from
        /// the end vessel snapshot's stock vessel type (<c>type = EVA</c>). The second form
        /// covers kerbal recordings with no <c>EvaCrewName</c>: an adopted foreign cargo-partner
        /// kerbal's member recording and a recording started on a kerbal already out on EVA.
        /// Only the END snapshot is read (the spawn form), never the start situation or the
        /// ghost snapshot, so a recording whose spawn form is a vessel is never exempted. Pure
        /// over the recording; null snapshot reads "not a kerbal".
        /// </summary>
        internal static bool IsEvaKerbalRecordingForRetirement(Recording rec)
        {
            if (rec == null)
                return false;
            if (!string.IsNullOrEmpty(rec.EvaCrewName))
                return true;
            string snapshotType = rec.VesselSnapshot != null ? rec.VesselSnapshot.GetValue("type") : null;
            return string.Equals(snapshotType, "EVA", StringComparison.Ordinal);
        }

        /// <summary>
        /// Recording-level form of <see cref="SpawnCollisionDetector.DecideKscEndOfFlightRetirement"/>:
        /// resolves the effective terminal, the EVA flag, the spawn position
        /// (<see cref="SelectSpawnCoordinates(Recording, TrajectoryPoint?, out string, out double, out double, out double, out bool, out double, out double)"/>,
        /// i.e. where the vessel would be placed), the resolved trajectory endpoint, and the
        /// endpoint body (<see cref="RecordingEndpointResolver.TryGetPreferredEndpointBodyName"/>,
        /// the body the flight spawn uses, else the endpoint's own body) and asks the
        /// predicate. The spawn side and the crew side (<see cref="IsKscRetiredFinalFlight"/>)
        /// both call this, so they read the same position: when the trajectory endpoint lies
        /// in a KSC circle and the in-memory vessel snapshot was dropped, the snapshot is
        /// re-hydrated from its sidecar exactly as the spawn gate does (surface
        /// terminals only, debris included), because a snapshot-sourced position must agree with the endpoint
        /// before the flight retires (a stale snapshot on the pad of a flight that ended
        /// elsewhere is not retired). An endpoint outside both circles answers "not retired"
        /// without touching the disk. The body registry is read through
        /// <see cref="LiveVesselSnapshot.TryResolveBodyByName"/> (test seam <see cref="LiveVesselSnapshot.BodyResolverForTesting"/>);
        /// when the registry or a KSP-only resolver is unavailable the answer is "not
        /// retired", which keeps today's behaviour (spawn, crew stays reserved). Silent.
        /// </summary>
        internal static KscRetirementDecision EvaluateKscEndOfFlightRetirement(Recording rec)
        {
            KscRetirementDecision circles = EvaluateLaunchSiteEnding(rec, EndingGround.Circles);
            return circles.Retire || rec == null || !rec.WholeSitePutAway
                ? circles
                : EvaluateLaunchSiteEnding(rec, EndingGround.WholeSiteAskedAbout);
        }

        /// <summary>What counts as a flight that ended on a launch site.</summary>
        private enum EndingGround
        {
            /// <summary>A ship in one of the 50 m circles: put away, whenever the flight was committed.</summary>
            Circles,
            /// <summary>What the Space Center would ask about, anywhere on the site (<see cref="LaunchSiteGround"/>):
            /// put away too in a flight committed since 1.0.7 (<see cref="Recording.WholeSitePutAway"/>).</summary>
            WholeSiteAskedAbout,
            /// <summary>Anything anywhere on the site, a kerbal too: it does not come back in flight.</summary>
            WholeSiteAnything,
        }

        /// <summary>On which launch site the flight of <paramref name="rec"/> ended.</summary>
        private static KscRetirementDecision EvaluateLaunchSiteEnding(Recording rec, EndingGround ground)
        {
            bool wholeSite = ground != EndingGround.Circles, kerbalsToo = ground == EndingGround.WholeSiteAnything;
            var decision = new KscRetirementDecision { Zone = KscExclusionZone.None };
            if (rec == null)
                return decision;

            bool isEva = IsEvaKerbalRecordingForRetirement(rec);
            TerminalState? terminal = ResolveEffectiveTerminalForRetirement(rec);
            decision.EffectiveTerminal = terminal;
            // Cheap gates first: the predicate would say no anyway, and skipping them keeps
            // the body lookup and endpoint resolution off every non-parked recording.
            if ((isEva && !kerbalsToo) || !IsSurfaceTerminal(terminal))
                return decision;

            try
            {
                TrajectoryPoint? lastPt = rec.Points != null && rec.Points.Count > 0
                    ? (TrajectoryPoint?)rec.Points[rec.Points.Count - 1]
                    : null;
                SpawnCoordinateSource source = SelectSpawnCoordinates(
                    rec, lastPt, out string endpointBodyName,
                    out double lat, out double lon, out _,
                    out bool haveEndpoint, out double endpointLat, out double endpointLon);
                if (source == SpawnCoordinateSource.None && !haveEndpoint)
                    return decision;

                string bodyName;
                if (!RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out bodyName)
                    || string.IsNullOrEmpty(bodyName))
                    bodyName = endpointBodyName;
                if (string.IsNullOrEmpty(bodyName)
                    || !LiveVesselSnapshot.TryResolveBodyByName(bodyName, out CelestialBody body)
                    || object.ReferenceEquals(body, null))
                    return decision;
                IList<LaunchSiteCircle> altCircles = wholeSite
                    ? LaunchSiteGround.Circles()
                    : LaunchSiteExclusionZones.WithOwnRunwayStart(
                        LaunchSiteExclusionZones.GetAltSiteCircles(),
                        rec, body.isHomeWorld, bodyName, body.Radius);
                bool named = wholeSite && body.isHomeWorld;
                if (!LaunchSiteExclusionZones.HasSiteOnBody(altCircles, bodyName, body.isHomeWorld))
                    return decision;

                // A known endpoint outside every launch-site circle settles it: whatever the
                // snapshot says, the flight did not END on launch-site infrastructure. Where the whole
                // site counts, only one far from every site settles it before the snapshot is read.
                if (haveEndpoint
                    && !(named
                        ? LaunchSiteGround.MayStandOnASite(endpointLat, endpointLon, body.Radius, altCircles)
                        : LaunchSiteExclusionZones.ClassifyOnBody(
                            bodyName, body.isHomeWorld, endpointLat, endpointLon, body.Radius,
                            SpawnCollisionDetector.DefaultKscExclusionRadiusMeters, altCircles).IsHit))
                    return decision;

                // The spawn gate re-hydrates a dropped snapshot before it spawns; do the same
                // here so the crew side reads the snapshot position the spawn will use.
                if (rec.VesselSnapshot == null
                    && RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec))
                {
                    // The re-hydrated snapshot may show the recording's vessel is a kerbal.
                    if (!kerbalsToo && IsEvaKerbalRecordingForRetirement(rec))
                        return decision;
                    source = SelectSpawnCoordinates(
                        rec, lastPt, out endpointBodyName,
                        out lat, out lon, out _,
                        out haveEndpoint, out endpointLat, out endpointLon);
                }
                if (source == SpawnCoordinateSource.None)
                    return decision;

                decision.Latitude = lat;
                decision.Longitude = lon;
                decision.BodyName = bodyName;
                if (named)
                {
                    LaunchSiteZoneHit site = NamedSiteAt(rec, bodyName, lat, lon, body.Radius);
                    if (!site.IsHit
                        || (ground == EndingGround.WholeSiteAskedAbout && !EndsAsAskedAbout(rec, site))
                        || (haveEndpoint && !NamedSiteAt(rec, bodyName, endpointLat, endpointLon, body.Radius).IsHit))
                        return decision;
                    decision.Zone = site.Kind;
                    decision.SiteName = site.SiteName;
                    decision.IsKsc = site.IsKsc;
                    return decision;
                }
                LaunchSiteZoneHit hit = SpawnCollisionDetector.DecideLaunchSiteEndOfFlightRetirement(
                    terminal, isEva, body.isHomeWorld, lat, lon, body.Radius, altCircles,
                    positionIsSnapshot: source == SpawnCoordinateSource.Snapshot,
                    endpointLatitude: haveEndpoint ? endpointLat : double.NaN,
                    endpointLongitude: haveEndpoint ? endpointLon : double.NaN,
                    bodyName: bodyName);
                decision.Zone = hit.Kind;
                decision.SiteName = hit.SiteName;
                decision.IsKsc = hit.IsKsc;
                return decision;
            }
            catch (Exception ex)
            {
                if (!IsHeadlessKspAccessFailure(ex) && !LiveVesselSnapshot.IsHeadlessBodyRegistryFailure(ex))
                    throw;
                return new KscRetirementDecision
                {
                    Zone = KscExclusionZone.None,
                    EffectiveTerminal = terminal,
                };
            }
        }

        /// <summary>Would the Space Center ask about the ship <paramref name="rec"/> ends with, standing on
        /// <paramref name="site"/>? Pure.</summary>
        private static bool EndsAsAskedAbout(Recording rec, LaunchSiteZoneHit site)
        {
            ConfigNode snapshot = rec.VesselSnapshot;
            VesselType type = rec.IsDebris ? VesselType.Debris
                : Enum.TryParse(snapshot?.GetValue("type"), true, out VesselType read) ? read : VesselType.Ship;
            return LaunchSiteGround.AsksAbout(type, snapshot?.GetValue("sit") == "PRELAUNCH",
                LaunchSiteGround.NameStockGave(snapshot, rec), site, LaunchSiteRegistry.HomeSiteNames());
        }

        /// <summary>
        /// The home-world launch site a place of <paramref name="rec"/>'s ending stands on. The name its end
        /// snapshot has for the ground (<see cref="LaunchSiteGround.NameStockGave"/>) counts for a place within
        /// <see cref="LaunchSiteRegistry.SiteRadiusMeters"/> of where that snapshot stands; further off the
        /// ground has none.
        /// </summary>
        private static LaunchSiteZoneHit NamedSiteAt(
            Recording rec, string bodyName, double lat, double lon, double bodyRadius)
        {
            string landedAt = LaunchSiteGround.NameStockGave(rec.VesselSnapshot, rec);
            if (landedAt != null && !(VesselSnapshotOps.TryGetSnapshotDouble(rec.VesselSnapshot, "lat", out double snapLat)
                && VesselSnapshotOps.TryGetSnapshotDouble(rec.VesselSnapshot, "lon", out double snapLon)
                && LaunchAreaGeometry.SurfaceDistanceMeters(lat, lon, snapLat, snapLon, bodyRadius)
                    < LaunchSiteRegistry.SiteRadiusMeters))
                landedAt = string.Empty;
            return LaunchSiteGround.At(landedAt, bodyName, true, lat, lon, bodyRadius);
        }

        /// <summary>Test seam: whether the running scene is flight.</summary>
        internal static Func<bool> InFlightOverrideForTesting;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ReadInFlight() => HighLogic.LoadedSceneIsFlight;

        internal static bool IsPlayerInFlight()
            => InFlightOverrideForTesting != null ? InFlightOverrideForTesting() : ReadInFlight();

        /// <summary>
        /// Does what <paramref name="rec"/> ends with wait for the Space Center? Owner ruling 2027-01-02: what a
        /// flight left on a launch site and is not put away comes back real, but never while the player is in
        /// flight (a plane became real in front of one taking off). It comes back at the Space Center, where the
        /// recover dialog asks about it, or in the Tracking Station. A kerbal on his own waits like a ship.
        /// </summary>
        internal static bool WaitsForSpaceCenter(Recording rec)
        {
            return rec != null && !rec.VesselSpawned && IsPlayerInFlight()
                && EvaluateLaunchSiteEnding(rec, EndingGround.WholeSiteAnything).Zone != KscExclusionZone.None;
        }

        /// <summary>
        /// Gives a ship that comes back from a landing stock never saw the name of the runway it stands on, as
        /// stock does on contact (<c>Vessel.SetLandedAt</c>, decompiled KSP 1.12.5): the recover dialog and
        /// stock's own clearing of the site go by that name.
        /// </summary>
        internal static void NameTheRunwayUnderneath(ConfigNode spawnNode, Recording rec)
        {
            if (rec == null || spawnNode?.GetValue("sit") != "LANDED"
                || LaunchSiteGround.NameStockGave(spawnNode, rec) != null
                || !VesselSnapshotOps.TryGetSnapshotDouble(spawnNode, "lat", out double lat)
                || !VesselSnapshotOps.TryGetSnapshotDouble(spawnNode, "lon", out double lon)
                || !RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out string bodyName)
                || !LiveVesselSnapshot.TryResolveBodyByName(bodyName, out CelestialBody body)
                || ReferenceEquals(body, null) || !body.isHomeWorld)
                return;
            if (!LaunchSiteGround.IsOnStockRunway(lat, lon, body.Radius))
                return;
            spawnNode.SetValue("landedAt", "Runway", true);
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Runway named under '{0}' rec={1}: a landing stock did not see, lat={2:F6} lon={3:F6}",
                rec.VesselName, rec.RecordingId, lat, lon));
        }

        /// <summary>The same for a ship or a kerbal put back from a copy of itself (<see cref="HeldShipPlace"/>),
        /// of any kind and in any situation. Not asked for one that a later saved flight uses
        /// (<see cref="RewindVesselHold.RunRescuePodReleasePass"/>): that flight's replay takes it over.</summary>
        internal static bool CopyWaitsForSpaceCenter(
            ConfigNode copy, string bodyName, bool isHomeWorld, double lat, double lon, double bodyRadius)
            => isHomeWorld && IsPlayerInFlight()
                && LaunchSiteGround.At(copy.GetValue("landedAt"), bodyName, true, lat, lon, bodyRadius).IsHit;

        internal const string WaitsForSpaceCenterBlocker = "(the player is in flight)";

        /// <summary>Notes that the end spawn of <paramref name="rec"/> waits for the Space Center; true when it does.
        /// Nothing is settled: it is a place that is taken (<see cref="WaitsForItsPlace"/>) for the whole flight.</summary>
        internal static bool HoldForSpaceCenter(Recording rec, int index)
        {
            if (!WaitsForSpaceCenter(rec))
                return false;
            rec.CollisionBlockCount++;
            SpawnPlaceWait.NoteAsked(rec.RecordingId);
            ParsekLog.InfoRateLimited("Spawner", "waits-for-space-center|" + rec.RecordingId,
                string.Format(CultureInfo.InvariantCulture,
                    "Spawn of #{0} ({1}) rec={2} waits for the Space Center: it stands on a launch site and the player is in flight",
                    index, rec.VesselName, rec.RecordingId), 60.0);
            return true;
        }

        /// <summary>
        /// Spawn entry-point gate for the KSC end-of-flight retirement (operator ruling
        /// 2026-09-23). Every end-of-recording real-spawn entry point calls this right
        /// where the spawn would be attempted (after the source-vessel adoption check, so
        /// a real counterpart that still exists is adopted, never retired). When the
        /// recording's flight ended parked in a KSC exclusion zone it is settled as
        /// "spawned, no vessel" (<c>VesselSpawned = true</c> + <c>SpawnAbandoned = true</c>,
        /// <c>SpawnedVesselPersistentId</c> stays 0: the same transient settled state an
        /// abandoned spawn uses, which map presence, the vessel-gone check and every scene
        /// spawn predicate already honour, and which a rewind / revert resets), one Info
        /// line is logged, and true is returned so the caller neither spawns nor holds
        /// the ghost. No-op (false) for a recording that is already settled.
        /// <paramref name="requireNoMaterializedSource"/> is for callers that run BEFORE
        /// the adoption check (the warp-deferred completion): they retire only when no
        /// real counterpart exists, and otherwise leave the recording to the normal path.
        /// </summary>
        /// <summary>
        /// Zone phrase of the retirement log line. The KSC wording is unchanged
        /// ("KSC exclusion zone (pad)", pinned by EX-1); another site reads
        /// "launch-site exclusion zone (Desert Launch Site pad)".
        /// </summary>
        internal static string FormatRetirementZone(KscRetirementDecision decision)
        {
            string kind = SpawnCollisionDetector.DescribeKscExclusionZone(decision.Zone);
            if (decision.IsKsc || string.IsNullOrEmpty(decision.SiteName))
                return "KSC exclusion zone (" + kind + ")";
            return "launch-site exclusion zone ("
                + LaunchSiteExclusionZones.DescribeSite(decision.SiteName) + " " + kind + ")";
        }

        internal static bool TryRetireEndedFlightAtKsc(
            Recording rec,
            int index,
            bool requireNoMaterializedSource = false)
        {
            if (rec == null || rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0)
                return false;

            KscRetirementDecision decision = EvaluateKscEndOfFlightRetirement(rec);
            if (!decision.Retire)
                return false;

            if (requireNoMaterializedSource && MaterializedSourceVesselExists(rec))
                return false;

            rec.VesselSpawned = true;
            rec.SpawnAbandoned = true;
            rec.CollisionBlockCount = 0;
            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "Spawn RETIRED for #{0} ({1}): flight ended within {2} - no vessel " +
                "lat={3:F4} lon={4:F4} body={5} terminal={6} rec={7}",
                index,
                rec.VesselName,
                FormatRetirementZone(decision),
                decision.Latitude,
                decision.Longitude,
                decision.BodyName ?? "(null)",
                decision.EffectiveTerminal.HasValue
                    ? decision.EffectiveTerminal.Value.ToString()
                    : "(none)",
                rec.RecordingId ?? "(null)"));
            return true;
        }

        /// <summary>
        /// True when <paramref name="rec"/> is settled as a KSC retirement: settled with no
        /// vessel (<c>VesselSpawned</c>, <c>SpawnAbandoned</c>, pid 0) AND its flight ended
        /// in a KSC exclusion zone. Lets callers word a retirement as Info rather than
        /// the Warn of an abandoned spawn. Silent.
        /// </summary>
        internal static bool IsSettledAsKscRetirement(Recording rec)
        {
            return rec != null
                && rec.VesselSpawned
                && rec.SpawnAbandoned
                && rec.SpawnedVesselPersistentId == 0
                && EvaluateKscEndOfFlightRetirement(rec).Retire;
        }

        /// <summary>
        /// The first effective recording of <paramref name="recordingIds"/> that has ended by
        /// <paramref name="nowUT"/> and whose ship has still to appear, in this scene or a later
        /// one, or null. For the crew side (a stand-in's dismissal waits for the ship he is
        /// aboard), so it reads the gates every scene's end spawn shares.
        /// </summary>
        internal static Recording FindFlightWhoseShipIsStillDue(ICollection<string> recordingIds, double nowUT)
        {
            if (recordingIds == null || recordingIds.Count == 0 || double.IsNaN(nowUT)) return null;
            var effective = EffectiveState.ComputeERS();
            for (int i = 0; effective != null && i < effective.Count; i++)
            {
                Recording rec = effective[i];
                if (rec != null && recordingIds.Contains(rec.RecordingId) && IsShipStillDue(rec, nowUT))
                    return rec;
            }
            return null;
        }

        /// <summary>
        /// False once the spawn is settled (spawned, abandoned, retired at the KSC, out of attempts,
        /// recovered or terminated since), for a historical flight nobody replays, and for a ship
        /// a later committed flight carries on (its own tip answers).
        /// </summary>
        private static bool IsShipStillDue(Recording rec, double nowUT)
        {
            if (nowUT < rec.EndUT || GhostPlaybackLogic.IsSpawnSettledUnspawnable(rec))
                return false;
            if (GhostPlaybackLogic.ResolveReplayScope(
                    rec, rec.LoopPlayback, nowUT,
                    SessionSuppressionState.ActiveMarker, notePlayhead: false).HoldsSpawn)
                return false;
            if (!GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(
                    rec, isActiveChainMember: false, treeContext: null,
                    GhostPlaybackLogic.ResolveRewindSuppressionLiveLaunchPresence(rec)).needsSpawn)
                return false;
            return !GhostPlaybackLogic.ShouldSuppressSpawnForChain(
                GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, nowUT), rec).suppressed;
        }

        /// <summary>
        /// The crew side of the KSC retirement ruling: true when the kerbals aboard
        /// <paramref name="rec"/> at its end are freed at its EndUT, as if recovered.
        /// Uses the SAME final-segment notion as the spawn side
        /// (<see cref="GhostPlaybackLogic.IsFinalSpawnSegment"/>: only where the vessel
        /// ends its WHOLE flight counts) and the same position predicate. Two mirror
        /// guards keep a kerbal who is aboard a REAL vessel reserved: a recording already
        /// materialized as a real vessel (spawned or adopted, pid != 0) is not retired,
        /// and neither is one whose recorded launch still exists in the save (the real
        /// counterpart still sits on the pad; the spawn path would adopt it rather than
        /// retire it). When the spawn side has already settled the recording as a KSC
        /// retirement (<see cref="IsSettledAsKscRetirement"/>) that answer is taken as is.
        /// Both sides evaluate the position through <see cref="EvaluateKscEndOfFlightRetirement"/>,
        /// which re-hydrates a dropped snapshot the same way the spawn gate does. Silent:
        /// the live-counterpart probe does not log a relaunch rejection (this runs on every
        /// ledger recalculation).
        /// </summary>
        internal static bool IsKscRetiredFinalFlight(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId))
                return false;
            if (rec.SpawnedVesselPersistentId != 0)
                return false;
            if (IsSettledAsKscRetirement(rec))
                return true;
            if (!EvaluateKscEndOfFlightRetirement(rec).Retire)
                return false;
            if (!GhostPlaybackLogic.IsFinalSpawnSegment(rec))
                return false;
            if (MaterializedSourceVesselExists(rec, logAdoptionRejection: false))
                return false;
            return true;
        }
    }
}
