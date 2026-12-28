using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The tail-lift plan and its recording lookup.
    internal sealed partial class ParsekFlightGhostPositioner
    {
        // The altitude to draw a body-fixed point of this lane at. A lane whose flights no catalog finds brings its own lift.
        private double ResolveEffectiveAltitudeWithTailLift(CelestialBody body, in TrajectoryPoint point, string recordingId)
        {
            if (lane.GroundLift == null)
                return ParsekFlight.ResolveEffectiveAltitudeWithTailLift(
                    body, point.latitude, point.longitude, point.altitude,
                    point.recordedGroundClearance, ReferenceFrame.Absolute,
                    point.ut, recordingId, lane.Catalog);
            double altitude = ParsekFlight.ResolvePhase7EffectiveAltitude(
                body, point.latitude, point.longitude, point.altitude, point.recordedGroundClearance, ReferenceFrame.Absolute);
            return double.IsNaN(point.recordedGroundClearance)
                ? altitude + lane.GroundLift.At(recordingId, body, point.ut) : altitude;
        }

        /// <summary>
        /// Resolves a recording by id without driving the active scene's
        /// playback context: the catalog's flat list of the rows drawn, so the
        /// preview-source tail-lift resolver can locate a recording outside
        /// the active playback scope. A null catalog reads
        /// <see cref="RecordingPlaybackCatalog.Own"/>.
        /// </summary>
        internal static Recording ResolveRecordingById(
            string recordingId, IPlaybackCatalog catalog = null)
        {
            if (string.IsNullOrEmpty(recordingId)) return null;
            try
            {
                Recording found;
                if ((catalog ?? RecordingPlaybackCatalog.Own).TryFindRecording(
                        recordingId, CatalogRecordingScope.CommittedListOnly, out found))
                    return found;
            }
            catch
            {
                // Mid-load mutation; treat as missing.
            }
            return null;
        }

        private static Recording ResolveRecordingForTailLift(
            string recordingId, IPlaybackCatalog catalog = null)
        {
            Recording committed = ResolveRecordingById(recordingId, catalog);
            if (committed != null) return committed;

            Recording preview = ParsekFlight.s_previewRecordingForTailLift;
            if (preview != null
                && !string.IsNullOrEmpty(preview.RecordingId)
                && string.Equals(preview.RecordingId, recordingId, StringComparison.Ordinal))
            {
                return preview;
            }
            return null;
        }

        /// <summary>
        /// The tail-lift plan of recording <paramref name="recordingId"/> on
        /// <paramref name="body"/>, looked up through <paramref name="catalog"/>
        /// (null reads <see cref="RecordingPlaybackCatalog.Own"/>). The plan
        /// caches are keyed by recording id only, so they are shared by every
        /// catalog.
        /// </summary>
        internal static TerrainCorrector.TailLiftPlan ResolveTailLiftPlan(
            string recordingId, CelestialBody body, IPlaybackCatalog catalog = null)
        {
            if (string.IsNullOrEmpty(recordingId))
                return TerrainCorrector.TailLiftPlan.Inactive;

            TerrainCorrector.TailLiftPlan cached;
            string cachedTerminalBodyName;
            if (ParsekFlight.s_tailLiftPlanCache.TryGetValue(recordingId, out cached))
            {
                if (!ParsekFlight.s_tailLiftPlanTerminalBodyCache.TryGetValue(recordingId, out cachedTerminalBodyName)
                    || TailLiftBodyMatches(body, cachedTerminalBodyName))
                {
                    return cached;
                }

                return TerrainCorrector.TailLiftPlan.Inactive;
            }

            Recording rec = ResolveRecordingForTailLift(recordingId, catalog);
            if (rec == null || rec.Points == null || rec.Points.Count == 0)
            {
                string reason = ResolveTailLiftInactiveReason(rec, body, double.NaN);
                CacheInactiveTailLiftPlanIfStable(recordingId, null, reason);
                LogTailLiftInactive(recordingId, rec, reason,
                    double.NaN, double.NaN);
                return TerrainCorrector.TailLiftPlan.Inactive;
            }

            TrajectoryPoint lastPt = rec.Points[rec.Points.Count - 1];
            string terminalBodyName = ResolveTailLiftTerminalBodyName(rec, lastPt);
            if (object.ReferenceEquals(body, null) || string.IsNullOrEmpty(terminalBodyName))
            {
                string reason = object.ReferenceEquals(body, null) ? "body-missing" : "terminal-body-missing";
                CacheInactiveTailLiftPlanIfStable(recordingId, terminalBodyName, reason);
                LogTailLiftInactive(recordingId, rec, reason, double.NaN, double.NaN);
                return TerrainCorrector.TailLiftPlan.Inactive;
            }

            if (!TailLiftBodyMatches(body, terminalBodyName))
            {
                LogTailLiftInactive(recordingId, rec, "current-body-not-terminal",
                    double.NaN, double.NaN);
                return TerrainCorrector.TailLiftPlan.Inactive;
            }

            if (!TailLiftTerminalPointIsAbsolute(rec, lastPt))
            {
                const string reason = "terminal-non-absolute-frame";
                CacheInactiveTailLiftPlanIfStable(recordingId, terminalBodyName, reason);
                LogTailLiftInactive(recordingId, rec, reason, double.NaN, double.NaN);
                return TerrainCorrector.TailLiftPlan.Inactive;
            }

            CelestialBody terminalBody = ResolveTailLiftTerminalBody(terminalBodyName, body);
            if (object.ReferenceEquals(terminalBody, null))
            {
                const string reason = "terminal-body-missing";
                CacheInactiveTailLiftPlanIfStable(recordingId, terminalBodyName, reason);
                LogTailLiftInactive(recordingId, rec, reason, double.NaN, double.NaN);
                return TerrainCorrector.TailLiftPlan.Inactive;
            }

            double currentTerrain = Parsek.Rendering.TerrainCacheBuckets.GetCachedSurfaceHeight(
                terminalBody, lastPt.latitude, lastPt.longitude);
            TerrainCorrector.TailLiftPlan plan = TerrainCorrector.BuildTailLiftPlan(
                rec.TerminalStateValue,
                rec.TerrainHeightAtEnd,
                currentTerrain,
                lastPt.ut,
                TerrainCorrector.DefaultTailLiftRampSeconds,
                TerrainCorrector.TailLiftMinAbsDeltaMeters);
            if (plan.Active && TailLiftStoredHeightIsAboveGround(rec, currentTerrain))
                plan = TerrainCorrector.TailLiftPlan.Inactive;

            if (plan.Active)
            {
                ParsekFlight.s_tailLiftPlanCache[recordingId] = plan;
                ParsekFlight.s_tailLiftPlanTerminalBodyCache[recordingId] = terminalBodyName;
                LogTailLiftActive(recordingId, rec, plan, currentTerrain);
            }
            else
            {
                string reason = ResolveTailLiftInactiveReason(rec, terminalBody, currentTerrain);
                CacheInactiveTailLiftPlanIfStable(recordingId, terminalBodyName, reason);
                LogTailLiftInactive(recordingId, rec, reason,
                    currentTerrain,
                    currentTerrain - rec.TerrainHeightAtEnd);
            }
            return plan;
        }

        /// <summary>
        /// Settles a plan that lowers the ghost by reading the surface under the recording's end
        /// with a down ray, scenery only (<see cref="TerrainCorrector.LiftOverBuiltGround"/>).
        /// Asked only in the ramp. While no scenery is loaded there the bare-terrain plan is drawn
        /// and the next draw asks again; an answer replaces the cached plan.
        /// </summary>
        internal static TerrainCorrector.TailLiftPlan ReadSurfaceForTailLift(
            string recordingId, CelestialBody body, in TerrainCorrector.TailLiftPlan plan,
            IPlaybackCatalog catalog = null)
        {
            Recording rec = ResolveRecordingForTailLift(recordingId, catalog);
            if (rec == null || rec.Points == null || rec.Points.Count == 0)
                return plan;
            TrajectoryPoint lastPt = rec.Points[rec.Points.Count - 1];
            double bareTerrain = Parsek.Rendering.TerrainCacheBuckets.GetCachedSurfaceHeight(
                body, lastPt.latitude, lastPt.longitude);
            if (double.IsNaN(bareTerrain))
                return plan;
            if (!TryReadSurfaceUnderEnd(recordingId, rec, TailLiftEndAltitude(rec), lastPt, body, bareTerrain, in plan,
                    out TerrainCorrector.TailLiftPlan settled))
                return plan;
            ParsekFlight.s_tailLiftPlanCache[recordingId] = settled;
            return settled;
        }

        /// <summary>The read itself; false while no scenery is loaded there.</summary>
        internal static bool TryReadSurfaceUnderEnd(string recordingId, IPlaybackTrajectory rec, double endAltitude,
            TrajectoryPoint lastPt, CelestialBody body, double bareTerrain, in TerrainCorrector.TailLiftPlan plan,
            out TerrainCorrector.TailLiftPlan settled)
        {
            settled = plan;
            double startAlt = System.Math.Max(rec.TerrainHeightAtEnd, endAltitude)
                + VesselSpawner.SceneryRayStartAboveMeters;
            double surface = VesselSpawner.CastDownOntoScenery(body, lastPt.latitude, lastPt.longitude,
                startAlt, startAlt - bareTerrain + VesselSpawner.SceneryRayStartAboveMeters, out string hit);
            if (double.IsNaN(surface))
            {
                LogTailLiftSurfaceMiss(recordingId, plan.TerrainDelta);
                return false;
            }
            settled = TerrainCorrector.LiftOverBuiltGround(
                in plan, rec.TerrainHeightAtEnd, bareTerrain, surface,
                TerrainCorrector.TailLiftMinAbsDeltaMeters, out bool built);
            ParsekLog.Verbose("Pipeline-Terrain", string.Format(CultureInfo.InvariantCulture,
                "TailLift ground read: rec={0} vessel='{1}' built={2} recTerrain={3:F2} bareTerrain={4:F2} " +
                "surface={5:F2} delta={6:F2}->{7:F2}m {8}",
                recordingId, rec.VesselName ?? "?", built, rec.TerrainHeightAtEnd, bareTerrain,
                surface, plan.TerrainDelta, settled.Active ? settled.TerrainDelta : 0.0, hit));
            return true;
        }

        private static void LogTailLiftSurfaceMiss(string recordingId, double delta)
            => ParsekLog.VerboseRateLimited("Pipeline-Terrain", $"tail-lift-surface-miss-{recordingId}",
                CultureInfo.InvariantCulture,
                $"TailLift ground not read: rec={recordingId} no scenery loaded at its end; delta={delta:F2}m from the bare terrain",
                30.0);

        private static void CacheInactiveTailLiftPlanIfStable(
            string recordingId, string terminalBodyName, string reason)
        {
            if (string.IsNullOrEmpty(recordingId) || IsTransientTailLiftInactiveReason(reason))
                return;

            ParsekFlight.s_tailLiftPlanCache[recordingId] = TerrainCorrector.TailLiftPlan.Inactive;
            if (!string.IsNullOrEmpty(terminalBodyName))
                ParsekFlight.s_tailLiftPlanTerminalBodyCache[recordingId] = terminalBodyName;
        }

        internal static bool IsTransientTailLiftInactiveReason(string reason)
        {
            return string.Equals(reason, "recording-missing", StringComparison.Ordinal)
                || string.Equals(reason, "body-missing", StringComparison.Ordinal)
                || string.Equals(reason, "terminal-body-missing", StringComparison.Ordinal)
                || string.Equals(reason, "current-body-not-terminal", StringComparison.Ordinal)
                || string.Equals(reason, "current-terrain-nan", StringComparison.Ordinal);
        }

        internal static string ResolveTailLiftTerminalBodyName(Recording rec, TrajectoryPoint lastPt)
        {
            string terminalBodyName;
            if (RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out terminalBodyName)
                && !string.IsNullOrEmpty(terminalBodyName))
            {
                return terminalBodyName;
            }

            return !string.IsNullOrEmpty(lastPt.bodyName) ? lastPt.bodyName : null;
        }

        private static CelestialBody ResolveTailLiftTerminalBody(
            string terminalBodyName, CelestialBody fallbackBody)
        {
            if (!string.IsNullOrEmpty(terminalBodyName)
                && TailLiftBodyMatches(fallbackBody, terminalBodyName))
            {
                return fallbackBody;
            }

            if (!string.IsNullOrEmpty(terminalBodyName) && FlightGlobals.Bodies != null)
            {
                CelestialBody resolved = FindFirstMatching(
                    FlightGlobals.Bodies, terminalBodyName, TailLiftTerminalBodyNameMatches);
                if (!object.ReferenceEquals(resolved, null))
                    return resolved;
            }

            return null;
        }

        private static bool TailLiftBodyMatches(CelestialBody body, string bodyName)
        {
            return !object.ReferenceEquals(body, null)
                && !string.IsNullOrEmpty(bodyName)
                && string.Equals(body.bodyName, bodyName, StringComparison.Ordinal);
        }

        internal static bool TailLiftTerminalPointIsAbsolute(IPlaybackTrajectory rec, TrajectoryPoint lastPt)
        {
            if (rec == null || rec.TrackSections == null || rec.TrackSections.Count == 0)
                return true;

            int sectionIndex = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, lastPt.ut);
            if (sectionIndex < 0)
                return true;

            return rec.TrackSections[sectionIndex].referenceFrame == ReferenceFrame.Absolute;
        }

        private static string ResolveTailLiftInactiveReason(
            Recording rec, CelestialBody body, double currentTerrain)
        {
            return ResolveTailLiftInactiveReasonCore(
                rec, !object.ReferenceEquals(body, null), currentTerrain);
        }

        /// <summary>
        /// Pure: true when the recording's stored terrain height is really its height above
        /// ground (<see cref="TerrainCorrector.StoredTerrainIsHeightAboveGround"/>), read
        /// against the altitude of the terminal pose stored with it, else of the last point.
        /// </summary>
        internal static bool TailLiftStoredHeightIsAboveGround(Recording rec, double currentTerrain)
        {
            return TerrainCorrector.StoredTerrainIsHeightAboveGround(
                rec.TerrainHeightAtEnd, TailLiftEndAltitude(rec), currentTerrain);
        }

        private static double TailLiftEndAltitude(Recording rec) => rec.TerminalPosition.HasValue
            ? rec.TerminalPosition.Value.altitude
            : rec.Points[rec.Points.Count - 1].altitude;

        /// <summary>
        /// Names why a recording's tail lift is inactive, checked in order: the recording, its
        /// points, the body, the terminal state (only a surface terminal lifts), the recorded and
        /// current terrain heights, the minimum delta, then a stored height that is no terrain
        /// height (<see cref="TailLiftStoredHeightIsAboveGround"/>).
        /// </summary>
        internal static string ResolveTailLiftInactiveReasonCore(
            Recording rec, bool hasBody, double currentTerrain)
        {
            if (rec == null)
                return "recording-missing";
            if (rec.Points == null || rec.Points.Count == 0)
                return "no-points";
            if (!hasBody)
                return "body-missing";
            if (!rec.TerminalStateValue.HasValue)
                return "terminal-missing";

            TerminalState terminal = rec.TerminalStateValue.Value;
            if (terminal != TerminalState.Landed
                && terminal != TerminalState.Splashed
                && terminal != TerminalState.Recovered)
                return "non-surface-terminal";
            if (double.IsNaN(rec.TerrainHeightAtEnd))
                return "recorded-terrain-nan";
            if (double.IsNaN(currentTerrain))
                return "current-terrain-nan";

            double delta = currentTerrain - rec.TerrainHeightAtEnd;
            if (System.Math.Abs(delta) < TerrainCorrector.TailLiftMinAbsDeltaMeters)
                return "delta-below-threshold";
            if (TailLiftStoredHeightIsAboveGround(rec, currentTerrain))
                return "stored-height-above-ground";
            return "inactive";
        }

        private static void LogTailLiftActive(
            string recordingId, Recording rec,
            TerrainCorrector.TailLiftPlan plan, double currentTerrain)
        {
            string vesselName = rec != null && !string.IsNullOrEmpty(rec.VesselName)
                ? rec.VesselName
                : "?";
            double rampSeconds = plan.TerminalUT - plan.RampStartUT;
            ParsekLog.Verbose("Pipeline-Terrain",
                string.Format(CultureInfo.InvariantCulture,
                    "TailLift active: rec={0} vessel='{1}' delta={2}m terminalUT={3:R} " +
                    "rampSec={4:F1} (recTerrain={5:F1} curTerrain={6:F1})",
                    recordingId,
                    vesselName,
                    plan.TerrainDelta.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture),
                    plan.TerminalUT,
                    rampSeconds,
                    rec != null ? rec.TerrainHeightAtEnd : double.NaN,
                    currentTerrain));
        }

        private static void LogTailLiftInactive(
            string recordingId, Recording rec, string reason,
            double currentTerrain, double delta)
        {
            string vesselName = rec != null && !string.IsNullOrEmpty(rec.VesselName)
                ? rec.VesselName
                : "?";
            string key = "tail-lift-inactive-" + recordingId + "-" + reason;
            ParsekLog.VerboseRateLimited("Pipeline-Terrain",
                key,
                string.Format(CultureInfo.InvariantCulture,
                    "TailLift inactive: rec={0} vessel='{1}' reason={2} delta={3}m " +
                    "(recTerrain={4:F1} curTerrain={5:F1})",
                    recordingId,
                    vesselName,
                    reason,
                    delta.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture),
                    rec != null ? rec.TerrainHeightAtEnd : double.NaN,
                    currentTerrain),
                30.0);
        }
    }
}
