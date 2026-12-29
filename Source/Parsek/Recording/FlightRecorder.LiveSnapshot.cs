using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The recorder's live capture entry points: backing up a live vessel into a snapshot
    /// ConfigNode (<see cref="TryBackupSnapshot"/>, with the crew-name reverse map and the
    /// terminal-state normalization) and stamping a pending recording at stop
    /// (<see cref="SnapshotVessel"/>). They live on the recorder, not on
    /// <see cref="LiveVesselSnapshot"/>, because the crew-name reverse map reads
    /// <c>KerbalsModule</c> / <c>CrewReservationManager</c> and the terminal state reads
    /// <c>RecordingTree</c>, all type-knot members: on <see cref="LiveVesselSnapshot"/> those
    /// calls put that type in the knot.
    /// </summary>
    public partial class FlightRecorder
    {
        public static ConfigNode TryBackupSnapshot(Vessel vessel)
        {
            SnapshotBackupCost unusedCost;
            return TryBackupSnapshot(vessel, out unusedCost);
        }

        /// <summary>
        /// <see cref="TryBackupSnapshot(Vessel)"/> with its cost split by phase
        /// (<see cref="SnapshotBackupCost"/>): the stock backup, the stock save into the node,
        /// and each Parsek pass after it, plus the collections that ran inside the call. The
        /// timing reads <c>Stopwatch</c> timestamps only, so the returned node is the same one
        /// the untimed overload returns. <paramref name="recordBackground"/> false leaves out the
        /// state Background Resource Processing keeps for an unloaded ship (a solve over all its
        /// tanks and converters), for the frequent safety copies.
        /// </summary>
        internal static ConfigNode TryBackupSnapshot(Vessel vessel, out SnapshotBackupCost cost,
            bool recordBackground = true)
        {
            cost = default(SnapshotBackupCost);
            if (vessel == null) return null;
            long ticksPerSecond = System.Diagnostics.Stopwatch.Frequency;
            int gcAtStart = GC.CollectionCount(0);
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            long mark = start;
            try
            {
                // BackupVessel() sets vessel.isBackingUp = true internally (confirmed
                // via decompilation) — PartModules see the flag during serialization. (#236)
                // A vessel stock is unloading already has no parts: BackupVessel() would replace
                // its protoVessel with an empty one (VesselUnloadState). Its protoVessel is
                // current, stock built it at the top of the unload.
                bool midUnload = VesselUnloadState.IsMidUnload(vessel);
                if (recordBackground && !midUnload)
                    BackgroundResourceBridge.RecordLoadedState(vessel);
                ProtoVessel pv = midUnload ? vessel.protoVessel : vessel.BackupVessel();
                cost.backupMs = LapMs(ref mark, ticksPerSecond);
                if (pv == null) return null;
                cost.partCount = pv.protoPartSnapshots != null ? pv.protoPartSnapshots.Count : 0;
                if (midUnload)
                {
                    ParsekLog.Verbose("Spawner",
                        $"TryBackupSnapshot: vessel is unloading, snapshot read from its protoVessel " +
                        $"pid={vessel.persistentId} protoParts={pv.protoPartSnapshots.Count}");
                }
                ConfigNode node = new ConfigNode("VESSEL");
                pv.Save(node);
                BackgroundResourceBridge.StripUnrecordedState(node, vessel, midUnload);
                cost.saveMs = LapMs(ref mark, ticksPerSecond);
                // One context string for both passes that log with it (built once, not per pass).
                string logContext =
                    $"TryBackupSnapshot pid={vessel.persistentId} vessel='{vessel.vesselName ?? "(unknown)"}'";
                NormalizeBackedUpSnapshotFromLiveVessel(node, vessel, logContext);
                cost.normalizeMs = LapMs(ref mark, ticksPerSecond);
                // A fairing truss kept on after its stage separated is not derivable from
                // the attach rows; record what the craft actually shows.
                GhostFairingStructureStamp.StampFromLiveVessel(vessel, node);
                ModPartModulePoll.StampKeptPanels(vessel, node);
                cost.fairingMs = LapMs(ref mark, ticksPerSecond);
                // Crew inventories live on the roster, not in PART nodes: capture them with
                // the snapshot so a spawn from it restores what the crew carried at this
                // moment (CrewInventorySnapshot). Keyed by live names; the reverse map below
                // renames the keys together with the PART crew values.
                CrewInventorySnapshot.CaptureFromLiveVessel(vessel, node);
                // The crew's open flight log is on the roster too; its keys keep the live names.
                CrewFlightLogSnapshot.CaptureFromLiveVessel(vessel, node);
                // Kerbals a mod froze sit in no seat; note who is frozen in which part.
                FrozenCrewReader.Capture(node, logContext);
                cost.crewInventoryMs = LapMs(ref mark, ticksPerSecond);
                // Live PART/crew= reflects whichever kerbal is physically seated, which
                // after a SwapReservedCrewInFlight pass is a stand-in. Persisting the
                // stand-in name would cause EnsureCrewExistInRoster to fabricate a new
                // kerbal with that name at spawn time instead of restoring the original.
                KerbalsModule.ReverseMapCrewNamesInSnapshot(
                    node,
                    CrewReservationManager.CrewReplacements,
                    logContext);
                cost.crewNamesMs = LapMs(ref mark, ticksPerSecond);
                return node;
            }
            catch (Exception ex)
            {
                ParsekLog.Error("Spawner", $"Failed to backup vessel snapshot: {ex.Message}");
                return null;
            }
            finally
            {
                cost.totalMs = SnapshotBackupCost.TicksToMs(
                    System.Diagnostics.Stopwatch.GetTimestamp() - start, ticksPerSecond);
                cost.gcCollections = GC.CollectionCount(0) - gcAtStart;
            }
        }

        private static double LapMs(ref long mark, long ticksPerSecond)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            double ms = SnapshotBackupCost.TicksToMs(now - mark, ticksPerSecond);
            mark = now;
            return ms;
        }

        private static void NormalizeBackedUpSnapshotFromLiveVessel(
            ConfigNode snapshot, Vessel vessel, string logContext)
        {
            if (snapshot == null || vessel == null)
                return;

            LiveVesselSnapshot.ResolveLocalizedVesselNameInSnapshot(snapshot);

            TerminalState liveState = ResolveLiveSnapshotTerminalState(vessel);
            CelestialBody surfaceBody = vessel.situation == Vessel.Situations.LANDED
                || vessel.situation == Vessel.Situations.SPLASHED
                ? vessel.mainBody
                : null;
            LiveVesselSnapshot.NormalizeStableSnapshotForPersistence(
                snapshot,
                liveState,
                surfaceBody,
                logContext);
        }

        private static TerminalState ResolveLiveSnapshotTerminalState(Vessel vessel)
        {
            if (vessel == null)
                return TerminalState.SubOrbital;

            return RecordingTree.DetermineTerminalState((int)vessel.situation, vessel);
        }

        public static void SnapshotVessel(
            Recording pending,
            bool vesselDestroyed,
            Vessel vesselOverride = null,
            ConfigNode destroyedFallbackSnapshot = null,
            TrackSection? openSection = null)
        {
            if (pending == null || pending.Points.Count == 0)
            {
                ParsekLog.Warn("Spawner", "SnapshotVessel skipped: pending recording is null or has no points");
                return;
            }

            // Compute distance from launch. A recording carrying a Relative TrackSection
            // cannot use the flat Points list: its Relative frames hold anchor-local
            // Cartesian metres in latitude/longitude/altitude, so it measures over the
            // sections' body-fixed surfaces instead (see ClassifySnapshotDistanceRoute).
            // openSection is the recorder's still-open section on a stop that did not
            // close it (the vessel-switch stop); it counts like a closed one.
            bool bodyFixedRoute =
                LiveVesselSnapshot.ClassifySnapshotDistanceRoute(pending, openSection) == LiveVesselSnapshot.SnapshotDistanceRoute.BodyFixedSections;
            var firstPoint = pending.Points[0];
            CelestialBody bodyFirst = null;
            if (!bodyFixedRoute)
            {
                bodyFirst = FlightGlobals.Bodies?.Find(b => b.name == firstPoint.bodyName);
                if (bodyFirst == null)
                    ParsekLog.Warn("Spawner", $"SnapshotVessel: body '{firstPoint.bodyName}' not found — distance computation will be skipped");
            }

            if (vesselDestroyed)
            {
                pending.VesselDestroyed = true;
                pending.VesselSnapshot = destroyedFallbackSnapshot != null
                    ? destroyedFallbackSnapshot.CreateCopy()
                    : null;
                if (bodyFixedRoute)
                {
                    // End position is the latest body-fixed sample (vessel already gone).
                    LiveVesselSnapshot.ApplySnapshotDistancesFromBodyFixedSurfaces(pending, null, "destroyed", openSection);
                }
                else
                {
                    // Use last recorded point for distance (may be a different SOI)
                    var lastPoint = pending.Points[pending.Points.Count - 1];
                    CelestialBody bodyLast = FlightGlobals.Bodies?.Find(b => b.name == lastPoint.bodyName);
                    if (bodyFirst != null && bodyLast != null)
                    {
                        Vector3d launchPos = bodyFirst.GetWorldSurfacePosition(
                            firstPoint.latitude, firstPoint.longitude, firstPoint.altitude);
                        Vector3d lastPos = bodyLast.GetWorldSurfacePosition(
                            lastPoint.latitude, lastPoint.longitude, lastPoint.altitude);
                        pending.DistanceFromLaunch = Vector3d.Distance(launchPos, lastPos);
                    }

                    // Compute max distance from launch across all recorded points
                    LiveVesselSnapshot.ComputeMaxDistance(pending, bodyFirst, firstPoint);
                }

                pending.VesselSituation = pending.VesselSnapshot != null ? "Destroyed (snapshot kept)" : "Destroyed";

                // End biome from the last body-fixed position (vessel already destroyed).
                // The flat tail may be a Relative frame, whose lat/lon are anchor-local metres.
                TrajectoryPoint endBiomePoint;
                if (LiveVesselSnapshot.TryGetEndBiomeSamplePoint(pending, bodyFixedRoute, out endBiomePoint, openSection))
                    pending.EndBiome = LiveVesselSnapshot.TryResolveBiome(endBiomePoint.bodyName, endBiomePoint.latitude, endBiomePoint.longitude);

                ParsekLog.Info("Spawner", $"Vessel was destroyed during recording. Distance from launch: {pending.DistanceFromLaunch:F0}m, " +
                    $"Max distance: {pending.MaxDistanceFromLaunch:F0}m, Snapshot kept: {pending.VesselSnapshot != null}");
                return;
            }

            Vessel vessel = vesselOverride ?? ResolveRecordedOrFallbackVessel(null, "SnapshotVessel");
            ParsekLog.Verbose("Spawner",
                $"SnapshotVessel: using {(vesselOverride != null ? "override" : "active")} vessel, " +
                $"vesselDestroyed={vesselDestroyed}, points={pending.Points.Count}");
            if (vessel == null)
            {
                pending.VesselDestroyed = true;
                pending.VesselSnapshot = null;
                pending.VesselSituation = "Unknown (no active vessel)";
                ParsekLog.Info("Spawner", "No active vessel at snapshot time");
                return;
            }

            // Compute distance from launch position
            if (bodyFixedRoute)
            {
                LiveVesselSnapshot.ApplySnapshotDistancesFromBodyFixedSurfaces(pending, vessel.GetWorldPos3D(), "live", openSection);
            }
            else if (bodyFirst != null)
            {
                Vector3d launchPos = bodyFirst.GetWorldSurfacePosition(
                    firstPoint.latitude, firstPoint.longitude, firstPoint.altitude);
                Vector3d currentPos = vessel.GetWorldPos3D();
                pending.DistanceFromLaunch = Vector3d.Distance(launchPos, currentPos);

                LiveVesselSnapshot.ComputeMaxDistance(pending, bodyFirst, firstPoint);
            }

            // Snapshot the vessel (works for regular vessels and EVA kerbals)
            if (!vessel.loaded)
                ParsekLog.Warn("Spawner", "Active vessel is unloaded at snapshot time — snapshot may be incomplete");
            ConfigNode node = TryBackupSnapshot(vessel);
            if (node == null)
            {
                pending.VesselDestroyed = true;
                pending.VesselSnapshot = null;
                pending.VesselSituation = "Unknown (snapshot failed)";
                ParsekLog.Error("Spawner", "Failed to backup active vessel at snapshot time");
                return;
            }
            pending.VesselSnapshot = node;
            pending.VesselDestroyed = false;

            // Build situation string (humanized, not raw enum)
            pending.VesselSituation = vessel.isEVA
                ? $"EVA {vessel.mainBody.name}"
                : $"{LiveVesselSnapshot.HumanizeSituation(vessel.situation)} {vessel.mainBody.name}";

            // Capture end biome (Phase 10)
            pending.EndBiome = LiveVesselSnapshot.TryResolveBiome(vessel.mainBody?.name, vessel.latitude, vessel.longitude);

            ParsekLog.Info("Spawner", $"Vessel snapshot taken. Distance from launch: {pending.DistanceFromLaunch:F0}m, " +
                $"Max distance: {pending.MaxDistanceFromLaunch:F0}m, Situation: {pending.VesselSituation}, " +
                $"EndBiome: {pending.EndBiome ?? "(null)"}");
        }
    }
}
