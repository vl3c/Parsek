using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static class RecordingTreeRecordCodec
    {
        // The recovered vessel's crew (Recording.RecoveredCrewNames): one value per kerbal.
        internal const string RecoveredCrewNodeName = "RECOVERED_CREW";
        internal const string RecoveredCrewValueName = "kerbal";

        // --- Recording serialization helpers ---

        internal static void SaveRecordingInto(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            recNode.AddValue("recordingId", rec.RecordingId ?? "");
            // The name the leg was recorded with, never the display name a vessel name
            // decision put over it (owner rule 2026-12-07: a recording never changes after it
            // is made; the display name is looked up from the name store when shown).
            recNode.AddValue("vesselName", rec.RecordedName ?? "");
            if (rec.TreeId != null)
                recNode.AddValue("treeId", rec.TreeId);
            if (rec.TreeOrder >= 0)
                recNode.AddValue("treeOrder", rec.TreeOrder.ToString(ic));
            recNode.AddValue("vesselPersistentId", rec.VesselPersistentId.ToString(ic));
            if (!string.IsNullOrEmpty(rec.RecordedVesselGuid))
                recNode.AddValue("recordedVesselGuid", rec.RecordedVesselGuid);

            if (!double.IsNaN(rec.ExplicitStartUT))
                recNode.AddValue("explicitStartUT", rec.ExplicitStartUT.ToString("R", ic));
            if (!double.IsNaN(rec.ExplicitEndUT))
                recNode.AddValue("explicitEndUT", rec.ExplicitEndUT.ToString("R", ic));

            if (rec.TerminalStateValue.HasValue)
                recNode.AddValue("terminalState", ((int)rec.TerminalStateValue.Value).ToString(ic));
            // Sparse: only a predicted crash or touchdown carries it, so every other recording
            // stays byte-identical and an older save reads as confirmed (its crew stay Dead).
            if (rec.TerminalPredicted)
                recNode.AddValue("terminalPredicted", "True");
            // Sparse too: only an identity-loss Destroyed over a surviving remnant carries it.
            if (rec.TerminalRemnantSurvives)
                recNode.AddValue("terminalRemnantSurvives", "True");
            // Sparse too: only a quiet Destroyed end (a chuted craft stock deleted) carries it.
            if (rec.QuietDestroyedEnd)
                recNode.AddValue("quietEnd", "True");
            // Sparse too: only a Destroyed end the recorder saw a part explode in carries it.
            if (rec.ExplodedAtEnd && rec.TerminalStateValue == TerminalState.Destroyed)
                recNode.AddValue("explodedEnd", "True");
            // Sparse too: only a predicted Orbiting ending at the ground scan's end carries it.
            if (rec.GroundScanEndOrbit)
                recNode.AddValue("groundScanEnd", "True");
            // Sparse too: only a recovery stamped with the recovered vessel's crew carries it
            // (an empty node = stock recovered nobody aboard; StampTerminalState keeps the list
            // only with a Recovered ending, and the crew answer reads it only there).
            if (rec.RecoveredCrewNames != null)
            {
                ConfigNode recoveredCrewNode = recNode.AddNode(RecoveredCrewNodeName);
                for (int i = 0; i < rec.RecoveredCrewNames.Count; i++)
                    recoveredCrewNode.AddValue(RecoveredCrewValueName, rec.RecoveredCrewNames[i]);
            }
            // Sparse too: only a ground-science controller's recording carries the stock cluster
            // copy taken at its commit (GroundScienceClusterCopy).
            if (rec.GroundScienceClusterNode != null)
                recNode.AddNode(GroundScienceClusterCopy.RecordingNodeName)
                    .AddNode(rec.GroundScienceClusterNode.CreateCopy());
            // Sparse too: only a predicted touchdown whose vessel stock held carries it.
            if (!double.IsNaN(rec.StockHeldVesselUT) && !double.IsInfinity(rec.StockHeldVesselUT))
                recNode.AddValue("stockHeldUT", rec.StockHeldVesselUT.ToString("R", ic));
            // Sparse too: only a predicted ending whose vessel another ship absorbed.
            if (!double.IsNaN(rec.MergedAwayUT) && !double.IsInfinity(rec.MergedAwayUT))
                recNode.AddValue("mergedAwayUT", rec.MergedAwayUT.ToString("R", ic));
            if (rec.EndpointPhase != RecordingEndpointPhase.Unknown)
                recNode.AddValue("endpointPhase", ((int)rec.EndpointPhase).ToString(ic));
            if (!string.IsNullOrEmpty(rec.EndpointBodyName))
                recNode.AddValue("endpointBodyName", rec.EndpointBodyName);

            if (rec.ParentBranchPointId != null)
                recNode.AddValue("parentBranchPointId", rec.ParentBranchPointId);
            if (rec.ChildBranchPointId != null)
                recNode.AddValue("childBranchPointId", rec.ChildBranchPointId);

            // Terminal orbit fields (only when Orbiting or SubOrbital)
            if (!string.IsNullOrEmpty(rec.TerminalOrbitBody))
            {
                recNode.AddValue("tOrbInc", rec.TerminalOrbitInclination.ToString("R", ic));
                recNode.AddValue("tOrbEcc", rec.TerminalOrbitEccentricity.ToString("R", ic));
                recNode.AddValue("tOrbSma", rec.TerminalOrbitSemiMajorAxis.ToString("R", ic));
                recNode.AddValue("tOrbLan", rec.TerminalOrbitLAN.ToString("R", ic));
                recNode.AddValue("tOrbArgPe", rec.TerminalOrbitArgumentOfPeriapsis.ToString("R", ic));
                recNode.AddValue("tOrbMna", rec.TerminalOrbitMeanAnomalyAtEpoch.ToString("R", ic));
                recNode.AddValue("tOrbEpoch", rec.TerminalOrbitEpoch.ToString("R", ic));
                recNode.AddValue("tOrbBody", rec.TerminalOrbitBody);
            }

            // Terminal position (Landed/Splashed)
            if (rec.TerminalPosition.HasValue)
            {
                ConfigNode tpNode = recNode.AddNode("TERMINAL_POSITION");
                SurfacePosition.SaveInto(tpNode, rec.TerminalPosition.Value);
            }

            // Terrain height at recording end
            if (!double.IsNaN(rec.TerrainHeightAtEnd))
                recNode.AddValue("terrainHeightAtEnd", rec.TerrainHeightAtEnd.ToString("R", ic));

            // Background surface position
            if (rec.SurfacePos.HasValue)
            {
                ConfigNode spNode = recNode.AddNode("SURFACE_POSITION");
                SurfacePosition.SaveInto(spNode, rec.SurfacePos.Value);
            }

            // Playback settings, linkage, and chain metadata
            SaveRecordingPlaybackAndLinkage(recNode, rec);

            // Resource, rewind, geometry, and mutable state
            SaveRecordingResourceAndState(recNode, rec);
        }

        /// <summary>
        /// Saves playback settings (format version, ghost snapshot mode, loop, playback enabled),
        /// EVA child linkage, and chain linkage into a RECORDING ConfigNode.
        /// </summary>
        private static void SaveRecordingPlaybackAndLinkage(ConfigNode recNode, Recording rec)
        {
            SaveExistingRecordingMetadata(recNode, rec);
            SaveLoopAndPlaybackSettings(recNode, rec);
            SaveEvaChildLinkage(recNode, rec);
            SaveChainLinkage(recNode, rec);
        }

        private static void SaveExistingRecordingMetadata(ConfigNode recNode, Recording rec)
        {
            // Existing recording metadata. The format number is the recording's own layout
            // (design-recorder-format-step.md 4.1): written as it is, never relabelled to the
            // build's current number, so the metadata keeps naming the layout its .prec is in.
            TrajectorySidecarBinary.EnsureWritableLayout(rec, "SaveRecordingMetadata");
            rec.RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration;
            recNode.AddValue("recordingFormatVersion", rec.RecordingFormatVersion);
            recNode.AddValue("recordingSchemaGeneration", rec.RecordingSchemaGeneration);
            // Persist the mode that matches the current sidecars on disk. Recomputing
            // from live snapshots here can drift .sfs metadata away from sidecars when
            // later saves serialize tree state without rewriting files.
            GhostSnapshotMode ghostSnapshotMode = RecordingSidecarStore.GetExpectedGhostSnapshotMode(rec);
            rec.GhostSnapshotMode = ghostSnapshotMode;
            if (ghostSnapshotMode != GhostSnapshotMode.Unspecified)
                recNode.AddValue("ghostSnapshotMode", ghostSnapshotMode.ToString());
        }

        private static void SaveLoopAndPlaybackSettings(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Sidecar epoch (bug #270): stamped into .prec on write, validated on load
            if (rec.SidecarEpoch > 0)
                recNode.AddValue("sidecarEpoch", rec.SidecarEpoch.ToString(ic));
            // Content hashes (design-load-restores-the-save.md 4.4). Sparse and additive: an
            // older build ignores them, a save without them reads with the epoch rule.
            if (!string.IsNullOrEmpty(rec.PrecHash))
                recNode.AddValue("precHash", rec.PrecHash);
            if (!string.IsNullOrEmpty(rec.VesselSnapshotHash))
                recNode.AddValue("vesselHash", rec.VesselSnapshotHash);
            if (!string.IsNullOrEmpty(rec.GhostSnapshotHash))
                recNode.AddValue("ghostHash", rec.GhostSnapshotHash);
            recNode.AddValue("loopPlayback", rec.LoopPlayback);
            recNode.AddValue("loopIntervalSeconds", rec.LoopIntervalSeconds.ToString("R", ic));
            // Sparse: Sec is the load default, so only a non-Sec unit is written.
            if (rec.LoopTimeUnit != LoopTimeUnit.Sec)
                recNode.AddValue("loopTimeUnit", rec.LoopTimeUnit.ToString());
            if (!double.IsNaN(rec.LoopStartUT))
                recNode.AddValue("loopStartUT", rec.LoopStartUT.ToString("R", ic));
            if (!double.IsNaN(rec.LoopEndUT))
                recNode.AddValue("loopEndUT", rec.LoopEndUT.ToString("R", ic));
            if (rec.LoopAnchorVesselId != 0)
                recNode.AddValue("loopAnchorPid", rec.LoopAnchorVesselId.ToString(ic));
            if (!string.IsNullOrEmpty(rec.LoopAnchorBodyName))
                recNode.AddValue("loopAnchorBodyName", rec.LoopAnchorBodyName);
            if (!rec.PlaybackEnabled)
                recNode.AddValue("playbackEnabled", rec.PlaybackEnabled.ToString());
            if (rec.Hidden)
                recNode.AddValue("hidden", rec.Hidden.ToString());
        }

        private static void SaveEvaChildLinkage(ConfigNode recNode, Recording rec)
        {
            // EVA child linkage
            if (!string.IsNullOrEmpty(rec.ParentRecordingId))
                recNode.AddValue("parentRecordingId", rec.ParentRecordingId);
            if (!string.IsNullOrEmpty(rec.EvaCrewName))
                recNode.AddValue("evaCrewName", rec.EvaCrewName);
        }

        private static void SaveChainLinkage(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Chain linkage
            if (!string.IsNullOrEmpty(rec.ChainId))
                recNode.AddValue("chainId", rec.ChainId);
            if (rec.ChainIndex >= 0)
                recNode.AddValue("chainIndex", rec.ChainIndex.ToString(ic));
            if (rec.ChainBranch > 0)
                recNode.AddValue("chainBranch", rec.ChainBranch.ToString(ic));
        }

        /// <summary>
        /// Saves atmosphere segment metadata, pre-launch resources, rewind save metadata,
        /// mutable playback state, and UI grouping tags into a RECORDING ConfigNode.
        /// </summary>
        internal static void SaveRecordingResourceAndState(ConfigNode recNode, Recording rec)
        {
            SaveAtmosphereSegmentMetadata(recNode, rec);
            SaveLocationContext(recNode, rec);
            SavePreLaunchResources(recNode, rec);
            SaveRewindSaveMetadata(recNode, rec);
            SaveMutablePlaybackState(recNode, rec);
            SaveUiGroupingTags(recNode, rec);
            SaveControllerInfo(recNode, rec);
            SaveDebrisAndGhostFlags(recNode, rec);
            SaveMaxDistanceFromLaunch(recNode, rec);
            SaveCascadeDepth(recNode, rec);
            SaveCrewEndStates(recNode, rec);

            // Resource manifests (Phase 11)
            RecordingManifestCodec.SerializeResourceManifest(recNode, rec);

            SaveInventoryManifests(recNode, rec);

            // Crew manifests (Phase 11)
            RecordingManifestCodec.SerializeCrewManifest(recNode, rec);

            SaveDockTargetVesselPid(recNode, rec);

            // Logistics route proof metadata (additive; missing node = no proof data)
            RouteProofCodec.SerializeRouteProofMetadata(recNode, rec);

            // Delta-v snapshots (additive; no node when the list is empty)
            DeltaVSnapshotCodec.Serialize(recNode, rec.DeltaVSnapshots);

            // Science data moves (additive; no node when the list is empty)
            ScienceDataMoveCodec.Serialize(recNode, rec.ScienceDataMoves);

            // Who sat in which seat (additive; no node when the list is empty)
            CrewSeatingCodec.Serialize(recNode, rec.CrewSeatings);

            // Who was taken out of the ship alive (additive; no node when the list is empty)
            CrewTakenOutCodec.Serialize(recNode, rec.CrewTakenOutAlive);

            // Notes of the watch over the flown ship (additive; no node when the list is empty)
            FlightNotesCodec.Serialize(recNode, rec.FlightNotes);

            // Foreign anchors (additive; no node when the list is empty)
            ForeignAnchorList.Serialize(recNode, rec.ForeignAnchors);

            SaveRewindToStagingMergeState(recNode, rec);

            // Pre-Re-Fly anchor trajectory snapshot (#688 follow-up). Captured
            // at session start so Re-Fly recorded-coordinate resolvers can sample the
            // ORIGINAL active recording at any UT — even after the live
            // recording is trimmed past cutoffUT and re-extended with new
            // player flight data. The snapshot fields are [NonSerialized]
            // and would otherwise vanish on F5/F9 mid-session, breaking
            // recorded-coordinate resolution for every other ghost in the Re-Fly tree.
            // Encoded as a child PRE_REFLY_ANCHOR node containing a full
            // serialized trajectory (points/orbit segments/track sections);
            // SerializeTrajectoryInto is reused via a temp Recording so the
            // codec stays a single source of truth for trajectory layout.
            // SupersedeCommit clears the snapshot once the session ends, so
            // the .sfs bloat is bounded to active sessions only.
            //
            // [storage-exempt] CLAUDE.md's storage contract reserves bulk
            // trajectory data for sidecar `.prec` files. We deliberately
            // inline the snapshot into `.sfs` here because the data is
            // session-scoped (one recording per active Re-Fly, capped at
            // session lifetime), the lifetime is bounded by
            // ClearPreReFlyAnchorSnapshotsForSession at every session-end
            // path plus a load-time orphan sweep, and tying the snapshot
            // to the same atomic write as the marker / supersede / merge-
            // state metadata avoids a sidecar-orphan class of bug where the
            // snapshot's lifecycle drifts from the marker's. A future
            // optimisation could move the encoded payload into a sidecar
            // file keyed by session id; not blocking on it because the
            // worst-case bloat is bounded to active sessions only.
            if (!string.IsNullOrEmpty(rec.PreReFlyAnchorSessionId)
                && rec.HasPreReFlyAnchorTrajectory(rec.PreReFlyAnchorSessionId))
            {
                Recording snapshotRec = rec.BuildPreReFlyAnchorTrajectoryRecording(
                    rec.PreReFlyAnchorSessionId);
                if (snapshotRec != null)
                {
                    ConfigNode anchorNode = recNode.AddNode("PRE_REFLY_ANCHOR");
                    anchorNode.AddValue("sessionId", rec.PreReFlyAnchorSessionId);
                    TrajectoryTextSidecarCodec.SerializeTrajectoryInto(anchorNode, snapshotRec);
                    if (!RecordingStore.SuppressLogging)
                    {
                        var icL = CultureInfo.InvariantCulture;
                        ParsekLog.Verbose("RecordingTree",
                            "PRE_REFLY_ANCHOR written: rec=" + (rec.RecordingId ?? "<no-id>")
                            + " sess=" + rec.PreReFlyAnchorSessionId
                            + " points=" + (snapshotRec.Points?.Count ?? 0).ToString(icL)
                            + " orbitSegments=" + (snapshotRec.OrbitSegments?.Count ?? 0).ToString(icL)
                            + " trackSections=" + (snapshotRec.TrackSections?.Count ?? 0).ToString(icL));
                    }
                }
            }

            // Tool uses (A3): optional children, none when the list is empty.
            ToolUseFacts.SaveInto(recNode, rec);
        }

        #region SaveRecordingResourceAndState Block Helpers
        // The blocks below are the comment-delimited segments of
        // SaveRecordingResourceAndState, each extracted whole and called in the
        // original order so the on-disk key order is byte-identical. No AddValue
        // is reordered relative to another.

        private static void SaveAtmosphereSegmentMetadata(ConfigNode recNode, Recording rec)
        {
            // Atmosphere segment metadata
            if (!string.IsNullOrEmpty(rec.SegmentPhase))
                recNode.AddValue("segmentPhase", rec.SegmentPhase);
            if (!string.IsNullOrEmpty(rec.SegmentBodyName))
                recNode.AddValue("segmentBodyName", rec.SegmentBodyName);
            // Sparse: a recording without the key loads as version 1, so only a later version is
            // written; old recordings stay byte-identical. An unset (0) recording is stamped
            // before an in-flight tree is saved (RecordingOptimizer.StampSplitRulesForSave).
            if (rec.SplitRuleVersion > RecordingOptimizer.SplitRuleVersionLegacy)
                recNode.AddValue("splitRuleVersion",
                    rec.SplitRuleVersion.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(rec.SegmentRole))
                recNode.AddValue("segmentRole", rec.SegmentRole);
            // Split rule version 4 state (design-split-rule-v4.md 6.1): sparse, written only
            // while true, so a row without them stays byte-identical.
            if (rec.SplitPending)
                recNode.AddValue("splitPending", "True");
            if (rec.SplitCommitEnd)
                recNode.AddValue("splitCommitEnd", "True");
        }

        private static void SaveLocationContext(ConfigNode recNode, Recording rec)
        {
            // Location context (Phase 10)
            if (!string.IsNullOrEmpty(rec.StartBodyName))
                recNode.AddValue("startBodyName", rec.StartBodyName);
            if (!string.IsNullOrEmpty(rec.StartBiome))
                recNode.AddValue("startBiome", rec.StartBiome);
            if (!string.IsNullOrEmpty(rec.StartSituation))
                recNode.AddValue("startSituation", rec.StartSituation);
            if (!string.IsNullOrEmpty(rec.EndBiome))
                recNode.AddValue("endBiome", rec.EndBiome);
            if (!string.IsNullOrEmpty(rec.LaunchSiteName))
                recNode.AddValue("launchSiteName", rec.LaunchSiteName);
        }

        private static void SavePreLaunchResources(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Pre-launch resources
            if (rec.PreLaunchFunds != 0)
                recNode.AddValue("preLaunchFunds", rec.PreLaunchFunds.ToString("R", ic));
            if (rec.PreLaunchScience != 0)
                recNode.AddValue("preLaunchScience", rec.PreLaunchScience.ToString("R", ic));
            if (rec.PreLaunchReputation != 0)
                recNode.AddValue("preLaunchRep", rec.PreLaunchReputation.ToString("R", ic));
        }

        private static void SaveRewindSaveMetadata(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Rewind save metadata
            if (!string.IsNullOrEmpty(rec.RewindSaveFileName))
            {
                recNode.AddValue("rewindSave", rec.RewindSaveFileName);
                recNode.AddValue("rewindResFunds", rec.RewindReservedFunds.ToString("R", ic));
                recNode.AddValue("rewindResSci", rec.RewindReservedScience.ToString("R", ic));
                recNode.AddValue("rewindResRep", rec.RewindReservedRep.ToString("R", ic));
            }
        }

        private static void SaveMutablePlaybackState(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Mutable playback state (parallels ParsekScenario.OnSave standalone fields)
            if (rec.SpawnedVesselPersistentId != 0)
                recNode.AddValue("spawnedPid", rec.SpawnedVesselPersistentId);
            // Spawn-then-die cycles of the spawned end vessel. Persisted (additive, sparse) so
            // VesselSpawner.MaxSpawnDeathCycles binds across scene changes and loads: a
            // transient count restarted at 0 on every load, so a vessel that kept dying on
            // arrival was respawned forever.
            if (rec.SpawnDeathCount > 0)
                recNode.AddValue("spawnDeathCount", rec.SpawnDeathCount.ToString(ic));
            if (!string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId))
                recNode.AddValue("terminalSpawnSupersededBy", rec.TerminalSpawnSupersededByRecordingId);
            // BUG-C (2026-06-07 career playtest): persist the terminal-orbit
            // "cannot spawn safely" abandon so it survives save/reload. The flag
            // was transient, so every scene reload reset it to false and the only
            // thing blocking re-spawn - VesselSpawner.SpawnOrRecoverIfTooClose's
            // pre-spawn guard - then re-materialized the same known-dead terminal
            // vessel each session (R2-B2-S5 spawned -> orphan-recovered -> abandoned
            // 3x across reloads, each time logging "will not be retried"). Live
            // orbit-geometry re-evaluation at spawn time cannot re-derive this: the
            // recorded terminal orbit is geometrically safe (a 13.4 Gm heliocentric
            // coast); only the recorded spawn-death makes it unspawnable, so the
            // decision must be durable. The soft, altitude-deferred hold
            // (TerminalSpawnSafetyDeferred) is deliberately left transient so it
            // re-evaluates fresh against the propagated orbit on reload.
            // A spawned debris end vessel that has since left the world stays gone across
            // scene changes and loads (additive, sparse; todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED).
            if (rec.SpawnedDebrisGone)
                recNode.AddValue("spawnedDebrisGone", rec.SpawnedDebrisGone.ToString());
            if (rec.TerminalSpawnCannotSpawnSafely)
            {
                recNode.AddValue("terminalSpawnCannotSpawnSafely", rec.TerminalSpawnCannotSpawnSafely.ToString());
                if (!string.IsNullOrEmpty(rec.TerminalSpawnSafetyReasonCode))
                    recNode.AddValue("terminalSpawnSafetyReasonCode", rec.TerminalSpawnSafetyReasonCode);
            }
            if (rec.VesselDestroyed)
                recNode.AddValue("vesselDestroyed", rec.VesselDestroyed.ToString());
            // Stop-time situation text ("Landed Mun"); the Timeline spawn row reads it, so it
            // must outlive a reload. Sparse: absent reads back null, the terminal-state fallback.
            if (!string.IsNullOrEmpty(rec.VesselSituation))
                recNode.AddValue("vesselSituation", rec.VesselSituation);
            // #573/#589: persist scoped rewind suppression metadata. New saves only
            // write this for the active/source recording; unscoped legacy markers are
            // recognized at load/spawn time and cleared instead of blocking future
            // same-tree terminal materialization forever.
            if (rec.SpawnSuppressedByRewind)
            {
                recNode.AddValue("spawnSuppressedByRewind", rec.SpawnSuppressedByRewind.ToString());
                if (!string.IsNullOrEmpty(rec.SpawnSuppressedByRewindReason))
                    recNode.AddValue("spawnSuppressedByRewindReason", rec.SpawnSuppressedByRewindReason);
                if (!double.IsNaN(rec.SpawnSuppressedByRewindUT))
                    recNode.AddValue("spawnSuppressedByRewindUT", rec.SpawnSuppressedByRewindUT.ToString("R", ic));
            }
            recNode.AddValue("lastResIdx", rec.LastAppliedResourceIndex);
            recNode.AddValue("pointCount", rec.Points != null ? rec.Points.Count : 0);
        }

        private static void SaveUiGroupingTags(ConfigNode recNode, Recording rec)
        {
            // Folder membership is not written here: the scenario's FOLDERS node lists each
            // folder's recording ids (GroupHierarchyStore.SaveInto), so a folder rename never
            // edits a recording entry. The legacy standalone-adoption marker stays as written.
            if (!string.IsNullOrEmpty(rec.AutoAssignedStandaloneGroupName))
                recNode.AddValue("autoAssignedStandaloneGroup", rec.AutoAssignedStandaloneGroupName);
            if (rec.FolderMergeHold)
                recNode.AddValue("folderMergeHold", rec.FolderMergeHold.ToString());
            if (rec.SettingsHold != 0)
                recNode.AddValue("settingsHold", rec.SettingsHold.ToString(CultureInfo.InvariantCulture));
        }

        private static void SaveControllerInfo(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Controller info
            if (rec.Controllers != null)
            {
                for (int i = 0; i < rec.Controllers.Count; i++)
                {
                    ConfigNode ctrlNode = recNode.AddNode("CONTROLLER");
                    ctrlNode.AddValue("type", rec.Controllers[i].type ?? "");
                    ctrlNode.AddValue("part", rec.Controllers[i].partName ?? "");
                    ctrlNode.AddValue("pid", rec.Controllers[i].partPersistentId.ToString(ic));
                }
                if (!TreeSaveDetailLog.Counted(TreeSaveDetail.Controllers))
                    ParsekLog.Verbose("RecordingTree",
                        $"SaveRecordingResourceAndState: saved {rec.Controllers.Count} controller(s) for recording={rec.RecordingId}");
            }
        }

        private static void SaveDebrisAndGhostFlags(ConfigNode recNode, Recording rec)
        {
            if (rec.IsDebris)
                recNode.AddValue("isDebris", rec.IsDebris.ToString());
            if (rec.UndockedHalf)
                recNode.AddValue("undockedHalf", rec.UndockedHalf.ToString());
            // Sparse on disk: only written when non-null so recordings without a parent
            // anchor stay byte-identical. Recordings with no parent anchor omit this key
            // and load back with ParentAnchorRecordingId = null, which the legacy-debris
            // playback gate uses as its signal.
            if (rec.ParentAnchorRecordingId != null)
                recNode.AddValue("parentAnchorRecordingId", rec.ParentAnchorRecordingId);
        }

        private static void SaveMaxDistanceFromLaunch(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Max distance from launch (#302): needed for idle-on-pad auto-discard
            // after scene reload (without this, deserialized recordings default to 0.0
            // and IsTreeIdleOnPad falsely discards the whole tree).
            if (rec.MaxDistanceFromLaunch > 0)
                recNode.AddValue("maxDist", rec.MaxDistanceFromLaunch.ToString("R", ic));
        }

        private static void SaveCascadeDepth(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Cascade depth (#284). Only written when non-zero so existing
            // gen-0 recordings stay byte-identical and old saves stay clean.
            if (rec.Generation > 0)
                recNode.AddValue("generation", rec.Generation.ToString(ic));
        }

        private static void SaveCrewEndStates(ConfigNode recNode, Recording rec)
        {
            // Crew end states (kerbals module)
            if (rec.CrewEndStatesResolved)
                recNode.AddValue("crewEndStatesResolved", rec.CrewEndStatesResolved.ToString());
            RecordingManifestCodec.SerializeCrewEndStates(recNode, rec);

            // Crew death respawn stamp (sparse: only a recording whose end states recorded
            // a death carries it, so every other recording stays byte-identical).
            if (rec.CrewDeathRespawns.HasValue)
            {
                recNode.AddValue("crewDeathRespawn", rec.CrewDeathRespawns.Value.ToString());
                if (!double.IsNaN(rec.CrewDeathRespawnSeconds))
                    recNode.AddValue("crewDeathRespawnSec",
                        rec.CrewDeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        private static void SaveInventoryManifests(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Inventory manifests (Phase 11)
            RecordingManifestCodec.SerializeInventoryManifest(recNode, rec);
            if (rec.StartInventorySlots != 0)
                recNode.AddValue("startInvSlots", rec.StartInventorySlots.ToString(ic));
            if (rec.EndInventorySlots != 0)
                recNode.AddValue("endInvSlots", rec.EndInventorySlots.ToString(ic));
        }

        private static void SaveDockTargetVesselPid(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Dock target vessel PID (Phase 11)
            if (rec.DockTargetVesselPid != 0)
                recNode.AddValue("dockTargetPid", rec.DockTargetVesselPid.ToString(ic));
        }

        private static void SaveRewindToStagingMergeState(ConfigNode recNode, Recording rec)
        {
            // Rewind-to-Staging (design section 5.5). Omit the default Immutable enum value
            // so legacy saves stay byte-identical; write the string form for durability across
            // enum renumbering. SupersedeTargetId is transient but written defensively so a
            // mid-session crash can be diagnosed.
            if (rec.MergeState != MergeState.Immutable)
                recNode.AddValue("mergeState", rec.MergeState.ToString());
            if (!string.IsNullOrEmpty(rec.CreatingSessionId))
                recNode.AddValue("creatingSessionId", rec.CreatingSessionId);
            if (!string.IsNullOrEmpty(rec.SupersedeTargetId))
                recNode.AddValue("supersedeTargetId", rec.SupersedeTargetId);
            if (!string.IsNullOrEmpty(rec.ProvisionalForRpId))
                recNode.AddValue("provisionalForRpId", rec.ProvisionalForRpId);
            // Switch/Fly segment ownership (Phase A.2, segment-scoped-switch-fly-autorecord).
            // Independent from CreatingSessionId, which stays exclusively Re-Fly's field.
            if (!string.IsNullOrEmpty(rec.SwitchSegmentSessionId))
                recNode.AddValue("switchSegmentSessionId", rec.SwitchSegmentSessionId);
        }

        #endregion

        /// <summary>
        /// Pure: why a RECORDING node cannot be read even though its schema stamps are
        /// current, or null when it can. <c>recording-id-missing</c>: no <c>recordingId</c>.
        /// <c>merge-state-unknown</c>: a <c>mergeState</c> value that is not a defined
        /// <see cref="MergeState"/> member. A missing <c>mergeState</c> is readable (the
        /// writer omits it for the default). Shared by the load gate and
        /// <see cref="InertRecordingTrees.ClassifySchemaRejection"/>, so a tree whose every
        /// recording is unreadable is held inert like a schema-rejected one.
        /// </summary>
        internal static string ClassifyUnreadableRecordingNode(ConfigNode recNode)
        {
            if (recNode == null)
                return "recording-id-missing";
            if (string.IsNullOrEmpty(recNode.GetValue("recordingId")))
                return "recording-id-missing";
            string mergeStateStr = recNode.GetValue("mergeState");
            if (mergeStateStr != null && !TryParseMergeState(mergeStateStr, out _))
                return "merge-state-unknown";
            return null;
        }

        /// <summary>Parses a defined <see cref="MergeState"/> member by name or number.</summary>
        internal static bool TryParseMergeState(string value, out MergeState parsed)
        {
            parsed = MergeState.Immutable;
            if (string.IsNullOrEmpty(value))
                return false;
            MergeState candidate;
            if (!Enum.TryParse(value.Trim(), out candidate) || !Enum.IsDefined(typeof(MergeState), candidate))
                return false;
            parsed = candidate;
            return true;
        }

        /// <summary>
        /// The upgrade lane of the recording gate: runs the registered generation and format steps
        /// on a copy of <paramref name="recNode"/> (the save's own node is never rewritten), then
        /// stamps <paramref name="rec"/> with the current generation so the rest of the read and
        /// every later write use the current node shape. The format number is left as stored: it is
        /// the recording's own trajectory layout, which an older layout keeps (a format step is a
        /// decode branch, design-recorder-format-step.md 4.1, 6.2). False, with the reason, when a
        /// step refuses.
        /// </summary>
        internal static bool TryUpgradeRecordingNode(ref ConfigNode recNode, Recording rec, out string reason)
        {
            reason = null;
            ConfigNode copy = recNode.CreateCopy();
            string context = "recording " + (rec.RecordingId ?? "<no-id>");
            if (SaveFormat.RecordingSchemaGeneration.Classify(rec.RecordingSchemaGeneration) == SaveFormatClass.Upgradable
                && !SaveFormat.TryUpgradeNode(SaveFormat.RecordingSchemaGeneration, rec.RecordingSchemaGeneration,
                    copy, context, out string generationFailure))
            {
                reason = "generation-upgrade-failed " + generationFailure;
                return false;
            }
            if (SaveFormat.RecordingFormat.Classify(rec.RecordingFormatVersion) == SaveFormatClass.Upgradable
                && !SaveFormat.TryUpgradeNode(SaveFormat.RecordingFormat, rec.RecordingFormatVersion,
                    copy, context, out string formatFailure))
            {
                reason = "format-upgrade-failed " + formatFailure;
                return false;
            }
            recNode = copy;
            rec.RecordingSchemaGeneration = SaveFormat.RecordingSchemaGeneration.Current;
            return true;
        }

        internal static void LoadRecordingFrom(ConfigNode recNode, Recording rec)
        {
            var inv = NumberStyles.Float;
            var ic = CultureInfo.InvariantCulture;

            string id = recNode.GetValue("recordingId");
            if (!string.IsNullOrEmpty(id))
                rec.RecordingId = id;

            string earlyFormatVersionStr = recNode.GetValue("recordingFormatVersion");
            if (earlyFormatVersionStr != null
                && int.TryParse(earlyFormatVersionStr, NumberStyles.Integer, ic, out int earlyFormatVersion))
            {
                rec.RecordingFormatVersion = earlyFormatVersion;
            }
            else
            {
                rec.RecordingFormatVersion = 0;
            }

            string earlySchemaGenerationStr = recNode.GetValue("recordingSchemaGeneration");
            if (earlySchemaGenerationStr != null
                && int.TryParse(earlySchemaGenerationStr, NumberStyles.Integer, ic, out int earlySchemaGeneration))
            {
                rec.RecordingSchemaGeneration = earlySchemaGeneration;
            }
            else
            {
                rec.RecordingSchemaGeneration = 0;
            }

            if (!RecordingStore.IsRecordingSchemaCompatible(
                    rec.RecordingFormatVersion,
                    rec.RecordingSchemaGeneration,
                    out string schemaRejectReason,
                    out bool schemaNeedsUpgrade)
                || (schemaNeedsUpgrade
                    && !TryUpgradeRecordingNode(ref recNode, rec, out schemaRejectReason)))
            {
                ParsekLog.Warn("Codec",
                    $"LoadRecordingFrom: rejecting recording {rec.RecordingId ?? "<no-id>"} with " +
                    $"recordingFormatVersion={rec.RecordingFormatVersion.ToString(CultureInfo.InvariantCulture)} " +
                    $"recordingSchemaGeneration={rec.RecordingSchemaGeneration.ToString(CultureInfo.InvariantCulture)} " +
                    $"reason={schemaRejectReason}. Pre-reset recordings are no longer loadable.");
                rec.RecordingFormatVersion = -1;
                return;
            }

            // Reject what cannot be read rather than default it (audit R10): a recording
            // with no id cannot be named by its tree, its branch points or its sidecars,
            // and an unknown merge state must never read as the most committed one.
            string unreadableReason = ClassifyUnreadableRecordingNode(recNode);
            if (unreadableReason != null)
            {
                ParsekLog.Warn("Codec",
                    $"LoadRecordingFrom: rejecting recording {(string.IsNullOrEmpty(id) ? "<no-id>" : id)} " +
                    $"reason={unreadableReason} mergeState='{recNode.GetValue("mergeState") ?? "(missing)"}'");
                if (string.IsNullOrEmpty(id))
                    rec.RecordingId = null;
                rec.RecordingFormatVersion = -1;
                return;
            }

            rec.SetRecordedVesselName(Recording.ResolveLocalizedName(recNode.GetValue("vesselName") ?? ""));
            rec.TreeId = recNode.GetValue("treeId");
            int treeOrder;
            if (int.TryParse(recNode.GetValue("treeOrder"), NumberStyles.Integer, ic, out treeOrder))
                rec.TreeOrder = treeOrder;

            uint vesselPid;
            if (uint.TryParse(recNode.GetValue("vesselPersistentId"), NumberStyles.Integer, ic, out vesselPid))
                rec.VesselPersistentId = vesselPid;

            // Launch-unique identity (absent on recordings captured before this field existed;
            // backfilled from the snapshot on load by RecordingStore).
            rec.RecordedVesselGuid = recNode.GetValue("recordedVesselGuid");

            string explicitStartStr = recNode.GetValue("explicitStartUT");
            if (explicitStartStr != null)
            {
                double explicitStart;
                if (double.TryParse(explicitStartStr, inv, ic, out explicitStart))
                    rec.ExplicitStartUT = explicitStart;
            }
            string explicitEndStr = recNode.GetValue("explicitEndUT");
            if (explicitEndStr != null)
            {
                double explicitEnd;
                if (double.TryParse(explicitEndStr, inv, ic, out explicitEnd))
                    rec.ExplicitEndUT = explicitEnd;
            }

            string terminalStateStr = recNode.GetValue("terminalState");
            if (terminalStateStr != null)
            {
                int terminalInt;
                if (int.TryParse(terminalStateStr, NumberStyles.Integer, ic, out terminalInt))
                {
                    // An ending this build does not know (a newer build's new kind) is held
                    // verbatim as its number and written back by the writer above, never
                    // dropped: a dropped ending is gone for good once the save is written, and
                    // a null ending reads as never-terminated, which lets the tail trim cut the
                    // trajectory. Every consumer treats an undefined value as a non-spawnable
                    // final ending (GhostPlaybackLogic.IsSpawnableTerminal's default,
                    // ParsekScenario.CanOverwriteTerminalState).
                    rec.TerminalStateValue = (TerminalState)terminalInt;
                    if (!Enum.IsDefined(typeof(TerminalState), terminalInt))
                        ParsekLog.Warn("Codec",
                            $"Recording {rec.RecordingId ?? "(no id)"}: terminalState={terminalInt.ToString(ic)} " +
                            "is unknown to this build (a newer ending kind); held verbatim and written back");
                }
            }
            // Read with the terminal it qualifies: kept only beside a Destroyed, Landed or
            // Splashed ending (an absent key, or any other ending, reads false).
            rec.TerminalPredicted = Recording.IsPredictableTerminal(rec.TerminalStateValue)
                && ParseBoolOr(recNode, "terminalPredicted", false);
            rec.TerminalRemnantSurvives = rec.TerminalStateValue == TerminalState.Destroyed
                && ParseBoolOr(recNode, "terminalRemnantSurvives", false);
            rec.QuietDestroyedEnd = rec.TerminalStateValue == TerminalState.Destroyed
                && ParseBoolOr(recNode, "quietEnd", false);
            rec.ExplodedAtEnd = rec.TerminalStateValue == TerminalState.Destroyed
                && ParseBoolOr(recNode, "explodedEnd", false);
            rec.GroundScanEndOrbit = rec.TerminalStateValue == TerminalState.Orbiting
                && rec.TerminalPredicted
                && ParseBoolOr(recNode, "groundScanEnd", false);
            ConfigNode recoveredCrewNode = recNode.GetNode(RecoveredCrewNodeName);
            rec.RecoveredCrewNames = recoveredCrewNode != null
                ? Recording.CopyRecoveredCrew(recoveredCrewNode.GetValues(RecoveredCrewValueName))
                : null;
            rec.GroundScienceClusterNode = GroundScienceClusterCopy.ReadRecordingNode(
                recNode.GetNode(GroundScienceClusterCopy.RecordingNodeName));
            double stockHeldUT;
            string stockHeldText = recNode.GetValue("stockHeldUT");
            rec.StockHeldVesselUT = stockHeldText != null
                && double.TryParse(stockHeldText, NumberStyles.Float, ic, out stockHeldUT)
                && !double.IsNaN(stockHeldUT) && !double.IsInfinity(stockHeldUT)
                ? stockHeldUT
                : double.NaN;
            double mergedAwayUT;
            string mergedAwayText = recNode.GetValue("mergedAwayUT");
            rec.MergedAwayUT = mergedAwayText != null
                && double.TryParse(mergedAwayText, NumberStyles.Float, ic, out mergedAwayUT)
                && !double.IsNaN(mergedAwayUT) && !double.IsInfinity(mergedAwayUT)
                ? mergedAwayUT
                : double.NaN;

            string endpointPhaseStr = recNode.GetValue("endpointPhase");
            if (endpointPhaseStr != null)
            {
                int endpointPhaseInt;
                if (int.TryParse(endpointPhaseStr, NumberStyles.Integer, ic, out endpointPhaseInt)
                    && Enum.IsDefined(typeof(RecordingEndpointPhase), endpointPhaseInt))
                    rec.EndpointPhase = (RecordingEndpointPhase)endpointPhaseInt;
            }
            rec.EndpointBodyName = recNode.GetValue("endpointBodyName");

            rec.ParentBranchPointId = recNode.GetValue("parentBranchPointId");
            rec.ChildBranchPointId = recNode.GetValue("childBranchPointId");

            // Terminal orbit fields
            string tOrbBody = recNode.GetValue("tOrbBody");
            if (!string.IsNullOrEmpty(tOrbBody))
            {
                rec.TerminalOrbitBody = tOrbBody;
                double.TryParse(recNode.GetValue("tOrbInc"), inv, ic, out rec.TerminalOrbitInclination);
                double.TryParse(recNode.GetValue("tOrbEcc"), inv, ic, out rec.TerminalOrbitEccentricity);
                double.TryParse(recNode.GetValue("tOrbSma"), inv, ic, out rec.TerminalOrbitSemiMajorAxis);
                double.TryParse(recNode.GetValue("tOrbLan"), inv, ic, out rec.TerminalOrbitLAN);
                double.TryParse(recNode.GetValue("tOrbArgPe"), inv, ic, out rec.TerminalOrbitArgumentOfPeriapsis);
                double.TryParse(recNode.GetValue("tOrbMna"), inv, ic, out rec.TerminalOrbitMeanAnomalyAtEpoch);
                double.TryParse(recNode.GetValue("tOrbEpoch"), inv, ic, out rec.TerminalOrbitEpoch);
            }

            // Terminal position
            ConfigNode tpNode = recNode.GetNode("TERMINAL_POSITION");
            if (tpNode != null)
                rec.TerminalPosition = SurfacePosition.LoadFrom(tpNode);

            // Terrain height at recording end
            string thtStr = recNode.GetValue("terrainHeightAtEnd");
            if (thtStr != null)
            {
                double tht;
                if (double.TryParse(thtStr, inv, ic, out tht))
                    rec.TerrainHeightAtEnd = tht;
            }

            // Background surface position
            ConfigNode spNode = recNode.GetNode("SURFACE_POSITION");
            if (spNode != null)
                rec.SurfacePos = SurfacePosition.LoadFrom(spNode);

            // Playback settings, linkage, and chain metadata
            LoadRecordingPlaybackAndLinkage(recNode, rec);

            // Resource, rewind, geometry, and mutable state
            LoadRecordingResourceAndState(recNode, rec);
        }

        #region LoadRecording Extracted Helpers

        // Read-parse-assign helpers. Each reproduces the inline idiom exactly:
        // read the key, and if it is missing OR unparseable leave the field at
        // its current value (returned via the `current` parameter); otherwise
        // return the parsed value. NumberStyles match the original inline calls
        // (Integer for int/uint, Float for double/float). bool has no styles.
        /// <summary>
        /// A content hash names exact bytes, so a missing key means "no hash" (the epoch
        /// rule applies), never "keep whatever the object held". A malformed value is
        /// dropped with a Warn rather than resolved against.
        /// </summary>
        private static string ParseSidecarHash(ConfigNode node, string key, string recordingId)
        {
            string s = node.GetValue(key);
            if (string.IsNullOrEmpty(s))
                return null;
            if (SidecarContentHash.IsWellFormed(s))
                return s;
            ParsekLog.Warn("Codec",
                $"LoadRecordingFrom: recording {recordingId ?? "<no-id>"} has malformed {key}='{s}'; ignoring it");
            return null;
        }

        private static int ParseIntOr(ConfigNode node, string key, int current)
        {
            string s = node.GetValue(key);
            if (s != null && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                return v;
            return current;
        }

        private static uint ParseUintOr(ConfigNode node, string key, uint current)
        {
            string s = node.GetValue(key);
            if (s != null && uint.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint v))
                return v;
            return current;
        }

        private static double ParseDoubleOr(ConfigNode node, string key, double current)
        {
            string s = node.GetValue(key);
            if (s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return v;
            return current;
        }

        private static float ParseFloatOr(ConfigNode node, string key, float current)
        {
            string s = node.GetValue(key);
            if (s != null && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                return v;
            return current;
        }

        private static bool ParseBoolOr(ConfigNode node, string key, bool current)
        {
            string s = node.GetValue(key);
            if (s != null && bool.TryParse(s, out bool v))
                return v;
            return current;
        }

        /// <summary>
        /// Parses the sparse <c>loopTimeUnit</c> key. Only an exact defined member name is
        /// accepted (the writer emits names); a numeric, combined or unknown value keeps
        /// <paramref name="current"/> and logs one warning.
        /// </summary>
        internal static LoopTimeUnit ParseLoopTimeUnitOr(ConfigNode node, LoopTimeUnit current, string recordingId)
        {
            string s = node.GetValue("loopTimeUnit");
            if (s == null)
                return current;
            if (Enum.TryParse(s, false, out LoopTimeUnit parsed)
                && Enum.IsDefined(typeof(LoopTimeUnit), parsed)
                && string.Equals(parsed.ToString(), s, StringComparison.Ordinal))
                return parsed;
            ParsekLog.Warn("Codec",
                $"LoadRecordingFrom: recording {recordingId ?? "<no-id>"} has unrecognized " +
                $"loopTimeUnit='{s}'; keeping {current}");
            return current;
        }

        /// <summary>
        /// Loads playback settings (format version, ghost geometry version, loop,
        /// playback enabled), EVA child linkage, and chain linkage from a RECORDING
        /// ConfigNode into the given Recording.
        /// </summary>
        private static void LoadRecordingPlaybackAndLinkage(ConfigNode recNode, Recording rec)
        {
            // Existing recording metadata. recordingFormatVersion /
            // recordingSchemaGeneration were already parsed and assigned to rec
            // by LoadRecordingFrom before the schema-compatibility gate, with
            // identical default-0 semantics, so they are not re-parsed here.
            rec.GhostSnapshotMode = RecordingSidecarStore.ParseGhostSnapshotMode(recNode.GetValue("ghostSnapshotMode"));

            // Sidecar epoch (bug #270)
            rec.SidecarEpoch = ParseIntOr(recNode, "sidecarEpoch", rec.SidecarEpoch);
            rec.PrecHash = ParseSidecarHash(recNode, "precHash", rec.RecordingId);
            rec.VesselSnapshotHash = ParseSidecarHash(recNode, "vesselHash", rec.RecordingId);
            rec.GhostSnapshotHash = ParseSidecarHash(recNode, "ghostHash", rec.RecordingId);

            rec.LoopPlayback = ParseBoolOr(recNode, "loopPlayback", rec.LoopPlayback);

            rec.LoopStartUT = ParseDoubleOr(recNode, "loopStartUT", rec.LoopStartUT);

            rec.LoopEndUT = ParseDoubleOr(recNode, "loopEndUT", rec.LoopEndUT);

            rec.LoopIntervalSeconds = ParseDoubleOr(recNode, "loopIntervalSeconds", rec.LoopIntervalSeconds);

            rec.LoopTimeUnit = ParseLoopTimeUnitOr(recNode, rec.LoopTimeUnit, rec.RecordingId);

            rec.LoopAnchorVesselId = ParseUintOr(recNode, "loopAnchorPid", rec.LoopAnchorVesselId);

            string loopAnchorBodyNameStr = recNode.GetValue("loopAnchorBodyName");
            if (!string.IsNullOrEmpty(loopAnchorBodyNameStr))
                rec.LoopAnchorBodyName = loopAnchorBodyNameStr;

            rec.PlaybackEnabled = ParseBoolOr(recNode, "playbackEnabled", rec.PlaybackEnabled);
            rec.Hidden = ParseBoolOr(recNode, "hidden", rec.Hidden);

            // EVA child linkage
            rec.ParentRecordingId = recNode.GetValue("parentRecordingId");
            rec.EvaCrewName = recNode.GetValue("evaCrewName");

            // Chain linkage
            rec.ChainId = recNode.GetValue("chainId");
            rec.ChainIndex = ParseIntOr(recNode, "chainIndex", rec.ChainIndex);
            rec.ChainBranch = ParseIntOr(recNode, "chainBranch", rec.ChainBranch);
        }

        /// <summary>
        /// Loads atmosphere segment metadata, pre-launch resources, rewind save metadata,
        /// ghost geometry metadata, mutable playback state, and UI grouping tags from a
        /// RECORDING ConfigNode into the given Recording.
        /// </summary>
        internal static void LoadRecordingResourceAndState(ConfigNode recNode, Recording rec)
        {
            var ic = CultureInfo.InvariantCulture;

            // Atmosphere segment metadata
            rec.SegmentPhase = recNode.GetValue("segmentPhase");
            rec.SegmentBodyName = recNode.GetValue("segmentBodyName");
            rec.SplitRuleVersion = ParseIntOr(recNode, "splitRuleVersion",
                RecordingOptimizer.SplitRuleVersionLegacy);
            rec.SegmentRole = recNode.GetValue("segmentRole");
            rec.SplitPending = ParseBoolOr(recNode, "splitPending", false);
            rec.SplitCommitEnd = ParseBoolOr(recNode, "splitCommitEnd", false);

            // Location context (Phase 10)
            rec.StartBodyName = recNode.GetValue("startBodyName");
            rec.StartBiome = recNode.GetValue("startBiome");
            rec.StartSituation = recNode.GetValue("startSituation");
            rec.EndBiome = recNode.GetValue("endBiome");
            rec.LaunchSiteName = recNode.GetValue("launchSiteName");

            // Pre-launch resources
            rec.PreLaunchFunds = ParseDoubleOr(recNode, "preLaunchFunds", rec.PreLaunchFunds);
            rec.PreLaunchScience = ParseDoubleOr(recNode, "preLaunchScience", rec.PreLaunchScience);
            rec.PreLaunchReputation = ParseFloatOr(recNode, "preLaunchRep", rec.PreLaunchReputation);

            // Rewind save metadata
            rec.RewindSaveFileName = recNode.GetValue("rewindSave");
            rec.RewindReservedFunds = ParseDoubleOr(recNode, "rewindResFunds", rec.RewindReservedFunds);
            rec.RewindReservedScience = ParseDoubleOr(recNode, "rewindResSci", rec.RewindReservedScience);
            rec.RewindReservedRep = ParseFloatOr(recNode, "rewindResRep", rec.RewindReservedRep);

            // Mutable playback state
            string pidStr = recNode.GetValue("spawnedPid");
            if (pidStr != null)
            {
                uint spawnedPid;
                if (uint.TryParse(pidStr, NumberStyles.Integer, ic, out spawnedPid))
                {
                    rec.SpawnedVesselPersistentId = spawnedPid;
                    // Invariant: VesselSpawned ⇔ SpawnedVesselPersistentId != 0. The field
                    // is not serialized directly; re-derive on load. Without this, the
                    // scene-enter resume path (TryFindCommittedTreeForSpawnedVessel) fails
                    // its `!VesselSpawned` filter after any save/load, so auto-record
                    // doesn't resume when the player re-enters a vessel that already has
                    // a committed recording (fix for v0.8.3 playtest bug).
                    rec.VesselSpawned = spawnedPid != 0;
                }
            }
            rec.SpawnDeathCount = Math.Max(0, ParseIntOr(recNode, "spawnDeathCount", rec.SpawnDeathCount));
            rec.VesselDestroyed = ParseBoolOr(recNode, "vesselDestroyed", rec.VesselDestroyed);
            rec.SpawnedDebrisGone = ParseBoolOr(recNode, "spawnedDebrisGone", rec.SpawnedDebrisGone);
            rec.VesselSituation = recNode.GetValue("vesselSituation");
            rec.TerminalSpawnSupersededByRecordingId = recNode.GetValue("terminalSpawnSupersededBy");
            // BUG-C: restore the durable terminal-orbit cannot-spawn-safely abandon
            // so VesselSpawner.SpawnOrRecoverIfTooClose's pre-spawn guard keeps a
            // known-dead terminal-orbit vessel from re-materializing after reload.
            // Absent on saves from before this fix -> defaults to false (current
            // behaviour), so no migration is required. Only a durable refusal is
            // restored; a geometry verdict is re-derived on the next spawn attempt.
            TerminalOrbitSpawnSafety.RestoreSavedRefusal(
                rec,
                ParseBoolOr(recNode, "terminalSpawnCannotSpawnSafely", rec.TerminalSpawnCannotSpawnSafely),
                recNode.GetValue("terminalSpawnSafetyReasonCode"));
            // #573/#589: load the scoped post-rewind suppression marker. The only
            // reason produced today is same-recording. Pre-reset saves that wrote a
            // bare bool without a reason are rejected at the schema-generation gate
            // above, so no reasonless marker reaches this point.
            string spawnSuppressedStr = recNode.GetValue("spawnSuppressedByRewind");
            if (spawnSuppressedStr != null)
            {
                bool spawnSuppressed;
                if (bool.TryParse(spawnSuppressedStr, out spawnSuppressed))
                    rec.SpawnSuppressedByRewind = spawnSuppressed;
            }
            if (rec.SpawnSuppressedByRewind)
            {
                rec.SpawnSuppressedByRewindReason = recNode.GetValue("spawnSuppressedByRewindReason");
                string spawnSuppressedUTStr = recNode.GetValue("spawnSuppressedByRewindUT");
                if (spawnSuppressedUTStr != null)
                {
                    double spawnSuppressedUT;
                    if (double.TryParse(spawnSuppressedUTStr, NumberStyles.Float, ic, out spawnSuppressedUT))
                        rec.SpawnSuppressedByRewindUT = spawnSuppressedUT;
                }
            }
            rec.LastAppliedResourceIndex = ParseIntOr(recNode, "lastResIdx", rec.LastAppliedResourceIndex);
            // pointCount is informational — Points list is loaded from sidecar file

            // Folder tags of the older save shape (a save the 1->2 upgrade did not reach); the
            // current shape keeps membership in FOLDERS, applied by RecordingGroupStore.ApplyFolderMembershipFromSave.
            string[] recGroups = recNode.GetValues("recordingGroup");
            if (recGroups != null && recGroups.Length > 0)
            {
                for (int g = 0; g < recGroups.Length; g++)
                    recGroups[g] = Recording.ResolveLocalizedName(recGroups[g]);
                rec.RecordingGroups = new List<string>(recGroups);
            }
            rec.AutoAssignedStandaloneGroupName = recNode.GetValue("autoAssignedStandaloneGroup");
            rec.FolderMergeHold = ParseBoolOr(recNode, "folderMergeHold", false);
            rec.SettingsHold = ParseIntOr(recNode, "settingsHold", 0);

            // Controller info
            ConfigNode[] ctrlNodes = recNode.GetNodes("CONTROLLER");
            if (ctrlNodes.Length > 0)
            {
                rec.Controllers = new List<ControllerInfo>(ctrlNodes.Length);
                for (int i = 0; i < ctrlNodes.Length; i++)
                {
                    var ctrl = new ControllerInfo();
                    ctrl.type = ctrlNodes[i].GetValue("type") ?? "";
                    ctrl.partName = ctrlNodes[i].GetValue("part") ?? "";
                    uint pid;
                    if (uint.TryParse(ctrlNodes[i].GetValue("pid"), NumberStyles.Integer, ic, out pid))
                        ctrl.partPersistentId = pid;
                    rec.Controllers.Add(ctrl);
                }
                ParsekLog.Verbose("RecordingTree",
                    $"LoadRecordingResourceAndState: loaded {rec.Controllers.Count} controller(s) for recording={rec.RecordingId}");
            }

            rec.IsDebris = ParseBoolOr(recNode, "isDebris", rec.IsDebris);
            rec.UndockedHalf = ParseBoolOr(recNode, "undockedHalf", false);

            // Parent-anchor recording id (sparse on disk). Missing key on recordings
            // with no parent anchor, which default to null. The legacy-debris playback
            // gate fires when IsDebris && ParentAnchorRecordingId == null.
            string parentAnchorRecordingIdStr = recNode.GetValue("parentAnchorRecordingId");
            if (parentAnchorRecordingIdStr != null)
                rec.ParentAnchorRecordingId = parentAnchorRecordingIdStr;

            // Max distance from launch (#302)
            rec.MaxDistanceFromLaunch = ParseDoubleOr(recNode, "maxDist", rec.MaxDistanceFromLaunch);

            // Cascade depth (#284). Missing key = 0 (legacy save or gen-0 recording).
            rec.Generation = ParseIntOr(recNode, "generation", rec.Generation);

            // Crew end states (kerbals module)
            rec.CrewEndStatesResolved = ParseBoolOr(recNode, "crewEndStatesResolved", rec.CrewEndStatesResolved);
            RecordingManifestCodec.DeserializeCrewEndStates(recNode, rec);
            if (rec.CrewEndStates != null)
                rec.CrewEndStatesResolved = true;
            string crewDeathRespawnStr = recNode.GetValue("crewDeathRespawn");
            if (crewDeathRespawnStr != null && bool.TryParse(crewDeathRespawnStr, out bool crewDeathRespawns))
            {
                rec.CrewDeathRespawns = crewDeathRespawns;
                rec.CrewDeathRespawnSeconds = ParseDoubleOr(recNode, "crewDeathRespawnSec", double.NaN);
            }

            // Resource manifests (Phase 11)
            RecordingManifestCodec.DeserializeResourceManifest(recNode, rec);

            // Inventory manifests (Phase 11)
            RecordingManifestCodec.DeserializeInventoryManifest(recNode, rec);
            rec.StartInventorySlots = ParseIntOr(recNode, "startInvSlots", rec.StartInventorySlots);
            rec.EndInventorySlots = ParseIntOr(recNode, "endInvSlots", rec.EndInventorySlots);

            // Crew manifests (Phase 11)
            RecordingManifestCodec.DeserializeCrewManifest(recNode, rec);

            // Dock target vessel PID (Phase 11)
            rec.DockTargetVesselPid = ParseUintOr(recNode, "dockTargetPid", rec.DockTargetVesselPid);

            // Logistics route proof metadata (additive; missing node = no proof data)
            RouteProofCodec.DeserializeRouteProofMetadata(recNode, rec);

            // Delta-v snapshots (additive; missing node = no snapshots)
            rec.DeltaVSnapshots = DeltaVSnapshotCodec.Deserialize(recNode, rec.RecordingId);

            // Science data moves (additive; missing node = none)
            rec.ScienceDataMoves = ScienceDataMoveCodec.Deserialize(recNode, rec.RecordingId);
            rec.CrewSeatings = CrewSeatingCodec.Deserialize(recNode, rec.RecordingId);
            rec.CrewTakenOutAlive = CrewTakenOutCodec.Deserialize(recNode, rec.RecordingId);
            rec.FlightNotes = FlightNotesCodec.Deserialize(recNode, rec.RecordingId);
            rec.ForeignAnchors = ForeignAnchorList.Deserialize(recNode, rec.RecordingId);

            // Rewind-to-Staging (design section 5.5 + 9). Recordings without `mergeState`
            // default to Immutable. Stray transient SupersedeTargetId on committed
            // recordings is logged Warn and treated as cleared.
            // An unreadable value never reaches this point: ClassifyUnreadableRecordingNode
            // rejected the recording above.
            string mergeStateStr = recNode.GetValue("mergeState");
            MergeState parsedMergeState;
            rec.MergeState = mergeStateStr != null && TryParseMergeState(mergeStateStr, out parsedMergeState)
                ? parsedMergeState
                : MergeState.Immutable;

            rec.CreatingSessionId = recNode.GetValue("creatingSessionId");
            rec.SupersedeTargetId = recNode.GetValue("supersedeTargetId");
            rec.ProvisionalForRpId = recNode.GetValue("provisionalForRpId");
            // Phase A.2: switch/Fly segment ownership stamp. Independent from
            // CreatingSessionId; missing key leaves the field at default null.
            rec.SwitchSegmentSessionId = recNode.GetValue("switchSegmentSessionId");

            if (!string.IsNullOrEmpty(rec.SupersedeTargetId)
                && rec.MergeState != MergeState.NotCommitted)
            {
                ParsekLog.Warn("Recording",
                    $"Stray SupersedeTargetId on committed rec={rec.RecordingId}; treating as cleared");
                rec.SupersedeTargetId = null;
            }

            // Pre-Re-Fly anchor trajectory snapshot (#688 follow-up). The
            // matching SaveRecordingInto branch documents the lifecycle and
            // why the snapshot must survive F5/F9. Decoded into a temp
            // Recording (re-using SerializeTrajectoryInto's inverse) so the
            // shared trajectory codec stays a single source of truth.
            ConfigNode anchorNode = recNode.GetNode("PRE_REFLY_ANCHOR");
            if (anchorNode != null)
            {
                string anchorSessionId = anchorNode.GetValue("sessionId");
                if (!string.IsNullOrEmpty(anchorSessionId))
                {
                    Recording snapshotRec = new Recording
                    {
                        RecordingFormatVersion = rec.RecordingFormatVersion,
                    };
                    TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(anchorNode, snapshotRec);
                    rec.PreReFlyAnchorSessionId = anchorSessionId;
                    rec.PreReFlyAnchorPoints = snapshotRec.Points;
                    rec.PreReFlyAnchorOrbitSegments = snapshotRec.OrbitSegments;
                    rec.PreReFlyAnchorTrackSections = snapshotRec.TrackSections;
                    if (!RecordingStore.SuppressLogging)
                    {
                        var icL = CultureInfo.InvariantCulture;
                        ParsekLog.Verbose("RecordingTree",
                            "PRE_REFLY_ANCHOR loaded: rec=" + (rec.RecordingId ?? "<no-id>")
                            + " sess=" + anchorSessionId
                            + " points=" + (snapshotRec.Points?.Count ?? 0).ToString(icL)
                            + " orbitSegments=" + (snapshotRec.OrbitSegments?.Count ?? 0).ToString(icL)
                            + " trackSections=" + (snapshotRec.TrackSections?.Count ?? 0).ToString(icL));
                    }
                }
            }

            // Tool uses (A3)
            ToolUseFacts.LoadFrom(recNode, rec);
        }

        #endregion

    }
}
