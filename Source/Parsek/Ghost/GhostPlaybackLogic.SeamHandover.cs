using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The state half of a seam hand-over (GhostSeamHandover, GhostPlaybackEngine.SeamHandover.cs):
    // the move of the built ghost from one chain piece's state to the next one's, and its reset to
    // the look a fresh build of that next piece starts from.
    internal static partial class GhostPlaybackLogic
    {
        #region Seam hand-over

        /// <summary>
        /// Moves the built ghost out of an ended piece's state into the next piece's new state and
        /// leaves the ended one an empty slot: nothing it still holds can free, move or drive the
        /// object. Reference moves only, so it cannot stop halfway. What it moves, what the reset
        /// clears and what is derived again is one row a field in
        /// <c>GhostSeamHandoverStateTests</c>; a new field of <see cref="GhostPlaybackState"/> needs
        /// its row there.
        /// </summary>
        internal static void MoveBuiltGhostForSeam(GhostPlaybackState from, GhostPlaybackState to)
        {
            to.ghost = from.ghost;
            to.cameraPivot = from.cameraPivot;
            to.horizonProxy = from.horizonProxy;
            to.parachuteInfos = from.parachuteInfos;
            to.jettisonInfos = from.jettisonInfos;
            to.engineInfos = from.engineInfos;
            to.rcsInfos = from.rcsInfos;
            to.audioInfos = from.audioInfos;
            to.roboticInfos = from.roboticInfos;
            to.dockedArms = from.dockedArms;
            to.deployableInfos = from.deployableInfos;
            to.activeDeployableTransitions = from.activeDeployableTransitions;
            to.wheelDamageInfos = from.wheelDamageInfos;
            to.synthesizedMotionInfos = from.synthesizedMotionInfos;
            to.repaints = from.repaints;
            to.heatInfos = from.heatInfos;
            to.lightInfos = from.lightInfos;
            to.waterfallAirLightFxCount = from.waterfallAirLightFxCount;
            to.waterfallPlumes = from.waterfallPlumes;
            // The trail runs on: the next piece starts where and when this one ends.
            to.contrails = from.contrails;
            to.colorChangerInfos = from.colorChangerInfos;
            to.fairingInfos = from.fairingInfos;
            to.snapshotBaselines = from.snapshotBaselines;
            to.compoundPartInfos = from.compoundPartInfos;
            to.fakeCanopies = from.fakeCanopies;
            to.heldPartVisual = from.heldPartVisual;
            to.launchDustInfo = from.launchDustInfo;
            to.evaJetpackPlumeInfo = from.evaJetpackPlumeInfo;
            to.evaJetpackPlumeUnavailable = from.evaJetpackPlumeUnavailable;
            // The glow of a ghost in mid entry stays lit across the seam. A built effect is never
            // marked for a second build: that would copy the part materials again and leave the
            // first copies until the ghost goes.
            to.reentryFxInfo = from.reentryFxInfo;
            to.reentryMpb = from.reentryMpb;
            // What is already stopped, muted or cut by distance on the object itself.
            to.visualFxSuppressed = from.visualFxSuppressed;
            to.rcsSuppressed = from.rcsSuppressed;
            to.audioMuted = from.audioMuted;
            to.distanceLodReduced = from.distanceLodReduced;
            to.fidelityDisabledRenderers = from.fidelityDisabledRenderers;
            // The air the ghost flies in. The engines remember the serial of the air they were
            // last sized in, so it goes with them.
            to.atmosphereFactor = from.atmosphereFactor;
            to.cachedAudioBody = from.cachedAudioBody;
            to.cachedAudioBodyName = from.cachedAudioBodyName;
            to.engineAir = from.engineAir;
            to.engineAirSerial = from.engineAirSerial;
            to.smokeDensityBodyName = from.smokeDensityBodyName;
            to.smokeDensityAltitude = from.smokeDensityAltitude;
            to.smokeDensity = from.smokeDensity;
            // The watch camera's fallback heading while the velocity is near zero.
            to.lastValidHorizonForward = from.lastValidHorizonForward;

            from.ClearLoadedVisualReferences();
            from.partTree = null;
            from.logicalPartIds = null;
            from.SetDecoupleSnapshot(null);
            from.heldPartVisual = null;
            from.endedCopyHiddenMesh = null;
            // Set after the clear above, which empties the link with the other references.
            from.seamGhostTakenBy = to;
        }

        /// <summary>
        /// Pure: the state that draws what <paramref name="state"/> drew. A slot whose ghost a chain
        /// seam handed to the next piece holds no ghost until the watch moves on after the frame's
        /// loop; every reader of the watched ghost reads the successor that holds it, so the ghost
        /// is measured from itself, not from the parked ship (todo SEAM-HANDOVER-NEAR-WATCH).
        /// Otherwise the state itself.
        /// </summary>
        internal static GhostPlaybackState FollowSeamHandover(GhostPlaybackState state)
        {
            if (state == null || state.ghost != null || state.cameraPivot != null)
                return state;
            GhostPlaybackState taker = state.seamGhostTakenBy;
            return taker != null && taker.ghost != null ? taker : state;
        }

        /// <summary>
        /// The managed half of the reset: every counter, flag and per-part number a fresh build
        /// starts at its default, over the state the move filled. The flags that describe the
        /// object itself (what is muted, suppressed, the air) survive it.
        /// </summary>
        internal static void ResetHandedOverNumbers(GhostPlaybackState state)
        {
            if (state == null) return;
            bool visualFxSuppressed = state.visualFxSuppressed;
            bool rcsSuppressed = state.rcsSuppressed;
            bool audioMuted = state.audioMuted;
            float atmosphereFactor = state.atmosphereFactor;
            LaunchDustInfo dust = state.launchDustInfo;
            float reentryIntensity = state.reentryFxInfo != null ? state.reentryFxInfo.lastIntensity : 0f;
            // Dust in the air and the entry glow are driven from the trajectory every frame: they
            // run on instead of starting again from nothing.
            state.launchDustInfo = null;
            // A plume goes on where it was: an engine still spooling up keeps its ramp.
            GhostWaterfallPlumes plumes = state.waterfallPlumes;
            state.waterfallPlumes = null;

            ResetForLoopCycle(state, -1);

            state.launchDustInfo = dust;
            state.waterfallPlumes = plumes;
            if (state.reentryFxInfo != null) state.reentryFxInfo.lastIntensity = reentryIntensity;
            state.visualFxSuppressed = visualFxSuppressed;
            state.rcsSuppressed = rcsSuppressed;
            state.audioMuted = audioMuted;
            state.atmosphereFactor = atmosphereFactor;

            if (state.deployableInfos != null)
                foreach (DeployableGhostInfo info in state.deployableInfos.Values)
                    RestoreBuiltSurfaceDeflection(info);
            RestoreBuiltDeployLimits(state);

            RestartSmokeTrailFades(state);

            // One default entry a lamp, as PopulateLightInfos makes.
            state.lightPlaybackStates = null;
            if (state.lightInfos != null)
            {
                state.lightPlaybackStates = new Dictionary<uint, LightPlaybackState>();
                foreach (uint pid in state.lightInfos.Keys)
                    state.lightPlaybackStates[pid] = new LightPlaybackState();
            }
        }

        /// <summary>
        /// Puts a handed-over ghost into the look a fresh build of <paramref name="traj"/> has
        /// before its first part event: every part shown, every baseline of the launch snapshot,
        /// and the bindings read from the recording itself. The particles, the sounds and the
        /// mesh stay live through it; <see cref="SettleHandedOverFx"/> stops what the new piece's
        /// events left off.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void ResetHandedOverGhost(
            GhostPlaybackState state, IPlaybackTrajectory traj, ConfigNode snapshot, string rootName)
        {
            GhostVisualBuilder.ClearMissingAudioClipWarnings(state.ghost.name);
            state.ghost.name = rootName;
            ApplyDistanceLodFidelity(state, shouldReduceFidelity: false);
            ResetHandedOverNumbers(state);

            DestroyAllFakeCanopies(state);
            if (state.heldPartVisual != null)
            {
                Object.Destroy(state.heldPartVisual);
                state.heldPartVisual = null;
            }
            ReactivateGhostPartHierarchyForLoopRewind(state);
            // Every arm back where a fresh build has it, before the servos are posed again.
            RestartDockedArms(state);

            state.partTree = GhostVisualBuilder.BuildPartSubtreeMap(snapshot);
            state.SetDecoupleSnapshot(snapshot);
            state.logicalPartIds = GhostVisualBuilder.BuildSnapshotPartIdSet(snapshot);

            BindNozzleGlows(state, traj);
            BindEngineEdges(state, traj);
            BindHeldDismountKerbalPart(state, traj);
            LaunchDustInfo dust = state.launchDustInfo;
            state.launchDustInfo = null;
            ReapplySpawnTimeModuleBaselinesForLoopCycle(state, traj);
            state.launchDustInfo = dust;
            RestoreBuiltServoValues(state);
            LightOrphanEngineNozzles(state, traj);

            InitializeInventoryPlacementVisibility(traj, state);
            RefreshCompoundPartVisibility(state);
            RecalculateCameraPivot(state);
            if (state.reentryFxInfo != null)
                GhostVisualBuilder.RebuildReentryMeshes(state.ghost, state.reentryFxInfo);
        }

        /// <summary>
        /// The colour changers as a fresh build shows them: cabin lights out on parts with no lamp
        /// of their own, and no char on a heat shield, which playback only ever deepens. A step of
        /// <see cref="ReapplySpawnTimeModuleBaselinesForLoopCycle"/>, so a new loop cycle and a
        /// handed-over ghost start alike.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ResetColorChangersToBuild(GhostPlaybackState state)
        {
            if (state.colorChangerInfos == null) return;
            foreach (var kvp in state.colorChangerInfos)
            {
                WriteColorChangerLightState(state, kvp.Key, false);
                List<ColorChangerGhostInfo> infos = kvp.Value;
                for (int c = 0; infos != null && c < infos.Count; c++)
                {
                    ColorChangerGhostInfo info = infos[c];
                    if (info == null || !info.isAblationChar || info.materials == null) continue;
                    info.peakCharIntensity = 0f;
                    for (int i = 0; i < info.materials.Count; i++)
                        if (info.materials[i].material != null)
                            info.materials[i].material.SetColor(info.shaderProperty, info.materials[i].offColor);
                }
            }
        }

        /// <summary>A built smoke trail has no fade written yet, so the first frame that drives it
        /// writes one. The loop reset keeps the last one, which says what the object shows.</summary>
        internal static void RestartSmokeTrailFades(GhostPlaybackState state)
        {
            if (state?.engineInfos == null) return;
            foreach (EngineGhostInfo info in state.engineInfos.Values)
                for (int i = 0; info?.smokeTrailFades != null && i < info.smokeTrailFades.Count; i++)
                    if (info.smokeTrailFades[i] != null) info.smokeTrailFades[i].appliedLevel = -1;
        }

        /// <summary>A built servo that has no pose in the snapshot starts from the number its part
        /// prefab holds. The loop reset starts it from its rest pose; both stand the mesh alike.</summary>
        internal static void RestoreBuiltServoValues(GhostPlaybackState state)
        {
            if (state?.roboticInfos == null) return;
            foreach (RoboticGhostInfo info in state.roboticInfos.Values)
                if (info != null && !info.hasSnapshotBaseline) info.currentValue = info.builtValue;
        }

        /// <summary>The nozzle half of the orphan auto-start, which the loop reset leaves out
        /// because its glows keep the power; a re-bind starts them from 0.</summary>
        private static void LightOrphanEngineNozzles(GhostPlaybackState state, IPlaybackTrajectory traj)
        {
            if (state.engineInfos == null || state.nozzleGlows == null || traj?.PartEvents == null
                || BuildEngineEventKeySet(traj.PartEvents).Count != 0)
                return;
            foreach (ulong key in state.engineInfos.Keys)
                SetNozzleGlowBasePower(state, key, 1f);
        }

        /// <summary>
        /// After the replay of the new piece's events: every engine and thruster they left off is
        /// stopped with its particles, and the sound sources follow the new powers. One that they
        /// left running was never interrupted.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void SettleHandedOverFx(GhostPlaybackState state)
        {
            if (state.engineInfos != null)
                foreach (EngineGhostInfo info in new List<EngineGhostInfo>(state.engineInfos.Values))
                    if (info != null && !(info.currentPower > 0f))
                        SetEngineEmission(state, new PartEvent
                        { partPersistentId = info.partPersistentId, moduleIndex = info.moduleIndex }, 0f);
            StopThrustersLeftOff(state);
            EnforceLoopedAudioPlaybackCap(state);
        }

        /// <summary>
        /// The thruster half. The nozzle mask stays: a power too faint to draw puffs comes with the
        /// nozzles that fire, and the next power event draws them without naming them again.
        /// </summary>
        internal static void StopThrustersLeftOff(GhostPlaybackState state)
        {
            if (state.rcsInfos == null) return;
            foreach (RcsGhostInfo info in new List<RcsGhostInfo>(state.rcsInfos.Values))
            {
                if (info == null || info.currentPower > 0f) continue;
                int mask = info.nozzleMask;
                SetRcsEmission(state, new PartEvent
                { partPersistentId = info.partPersistentId, moduleIndex = info.moduleIndex }, 0f);
                info.nozzleMask = mask;
            }
        }

        #endregion
    }
}
