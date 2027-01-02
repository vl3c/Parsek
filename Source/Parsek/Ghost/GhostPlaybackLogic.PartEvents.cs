using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Part event replay: decouple / destroy / parachute / inventory / flag events and fake canopies.
    internal static partial class GhostPlaybackLogic
    {
        #region Part Events

        /// <summary>
        /// The events that change which parts of the vessel exist. The reduced distance tier skips
        /// part events to save effects work, but not these: the dropped stage flies as its own ghost,
        /// so the parent would draw it a second time (todo FAR-GHOST-KEEPS-DROPPED-STAGES).
        /// </summary>
        internal static bool ChangesWhichPartsAreDrawn(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.Decoupled:
                case PartEventType.Destroyed:
                case PartEventType.ParachuteDestroyed:
                case PartEventType.ShroudJettisoned:
                case PartEventType.FairingJettisoned:
                case PartEventType.InventoryPartPlaced:
                case PartEventType.InventoryPartRemoved:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether an event of <see cref="ChangesWhichPartsAreDrawn"/> is due at <paramref name="ut"/>
        /// and the part-event cursor has not passed it. The caller then runs the whole walk, so
        /// every event keeps its order (an ignition before the decouple that stops its plume). The
        /// lookup scans once per cursor position, so a frame costs two comparisons.
        /// </summary>
        internal static bool IsPartsChangeDue(List<PartEvent> events, GhostPlaybackState state, double ut)
        {
            if (events == null || state == null)
                return false;
            if (!ReferenceEquals(state.partsChangeEvents, events)
                || state.partsChangeFromIndex != state.partEventIndex)
            {
                state.partsChangeEvents = events;
                state.partsChangeFromIndex = state.partEventIndex;
                state.partsChangeUT = double.PositiveInfinity;
                for (int i = System.Math.Max(0, state.partEventIndex); i < events.Count; i++)
                {
                    if (!ChangesWhichPartsAreDrawn(events[i].eventType))
                        continue;
                    state.partsChangeUT = events[i].ut;
                    break;
                }
            }
            return state.partsChangeUT <= ut;
        }

        /// <summary>How many events a walk consumes before it looks for glow events it can pass over.</summary>
        internal const int HeatCatchUpEvents = 64;

        /// <summary>
        /// Pure: the index of each part's last glow event among those due from
        /// <paramref name="from"/> to <paramref name="ut"/>, or null for a walk of few events. A
        /// glow event says how the part looks now, so only the last one of a walk shows. A recording
        /// made before radiators that swing in time warp were held back
        /// (<see cref="PartStateFlickerGate"/>) has tens of thousands, and a start in its middle or a
        /// new loop run would set every one on the part's materials in one frame.
        /// </summary>
        internal static Dictionary<uint, int> FindLastHeatEvents(List<PartEvent> events, int from, double ut)
        {
            if (events == null || from + HeatCatchUpEvents >= events.Count
                || events[from + HeatCatchUpEvents].ut > ut) return null;
            Dictionary<uint, int> last = null;
            for (int i = from; i < events.Count && events[i].ut <= ut; i++)
            {
                if (!IsHeatEvent(events[i].eventType)) continue;
                if (last == null) last = new Dictionary<uint, int>();
                last[events[i].partPersistentId] = i;
            }
            return last;
        }

        internal static bool IsHeatEvent(PartEventType type)
            => type == PartEventType.ThermalAnimationHot
                || type == PartEventType.ThermalAnimationMedium
                || type == PartEventType.ThermalAnimationCold;

        internal static void ApplyPartEvents(
            int recIdx, IPlaybackTrajectory rec, double currentUT, GhostPlaybackState state,
            bool allowTransientEffects = true)
        {
            if (rec.PartEvents == null || rec.PartEvents.Count == 0)
            {
                // A warm nozzle cools in a recording with no events (the KSC path reaches only here), and a
                // balloon that was out from the start follows the air.
                UpdateNozzleGlows(state, currentUT);
                UpdateKerBalloons(state, currentUT);
                UpdateSupercavities(state, currentUT);
                // A lamp lit from the start blinks, and a helmet lamp minds the distance, without events too.
                UpdateBlinkingLights(state, currentUT);
                UpdateModLamps(state, currentUT);
                return;
            }
            if (state.ghost == null)
            {
                ParsekLog.VerboseRateLimited("Flight", $"apply-part-events-null-ghost-{recIdx}",
                    $"ApplyPartEvents: ghost is null for recording #{recIdx}");
                return;
            }

            KeepOrClearStoppedFx(state, currentUT);

            int evtIdx = state.partEventIndex;
            var tree = state.partTree;
            var ghost = state.ghost;
            var logicalPartIds = state.logicalPartIds;
            bool visibilityChanged = false;
            bool needsReentryMeshRebuild = false;
            bool audioPowerTouched = false;
            // P8 step 1: allocated lazily on the first CONSUMED event, so the common
            // frame (cursor already caught up, loop body never entered) pays nothing.
            GhostPartEventApplyTally tally = null;

            // The walk starts over (spawn, scrub, loop): the nozzle glows and the
            // engines' start times replay from the start too.
            if (evtIdx == 0 && rec.PartEvents[0].ut <= currentUT)
            {
                RestartNozzleGlows(state);
                RestartEngineEdges(state);
                RestartModPartMotion(state);
                RestoreDeployClipHolds(state);
                RestoreBuiltDeployLimits(state);
                RestoreBuiltPaint(state);
                RestoreKerbalHelmets(state);
            }
            // Same: the servos re-arm their interpolation segments from the replayed events.
            if (evtIdx == 0)
            {
                ClearRoboticSegments(state);
                RestartDockedArms(state);
                tree = state.partTree;
            }
            // And the chutes: a canopy an earlier walk opened is stowed again before the replay.
            if (ShouldRestoreParachuteSpawnLookOnWalkRestart(evtIdx, state.parachuteEventsApplied))
                RestoreParachuteSpawnLookForWalkRestart(state);

            // An end-marked deploy event reads its floor (the part's previous event) from the
            // trajectory's schedule while the walk consumes it.
            PrepareEndMarkedDeploySchedule(state, rec);
            // A chute stage recorded after the trajectory's start grows from its event; a start
            // seed shows the open canopy at once.
            state.parachuteGrowthFloorUT = ResolveParachuteGrowthFloorUT(rec);

            // The trajectory's start UT, read once per walk that consumes an event (the jetpack
            // puff burst skips a thrust start at a piece's start: a continuation, not a start).
            double trajectoryStartUT = double.NaN;
            Dictionary<uint, int> lastHeatEvents = FindLastHeatEvents(rec.PartEvents, evtIdx, currentUT);
            int passedHeatEvents = 0;
            while (evtIdx < rec.PartEvents.Count && rec.PartEvents[evtIdx].ut <= currentUT)
            {
                var evt = rec.PartEvents[evtIdx];
                if (tally == null)
                {
                    tally = new GhostPartEventApplyTally();
                    trajectoryStartUT = rec.StartUT;
                }
                if (lastHeatEvents != null && IsHeatEvent(evt.eventType)
                    && lastHeatEvents[evt.partPersistentId] != evtIdx)
                {
                    passedHeatEvents++;
                    evtIdx++;
                    continue;
                }
                // Joint events in a row are posed on the lifted arm; a burst or a part that comes off
                // is drawn where the part stands.
                if (!IsRoboticEventType(evt.eventType)) PlaceDockedArms(state);
                ApplyOnePartEvent(
                    tally,
                    state,
                    ghost,
                    logicalPartIds,
                    tree,
                    evt,
                    currentUT,
                    allowTransientEffects,
                    ref visibilityChanged,
                    ref needsReentryMeshRebuild,
                    ref audioPowerTouched,
                    trajectoryStartUT);
                ApplyNozzleGlowEvent(state, evt);
                ApplyEngineEdgeEvent(state, evt, trajectoryStartUT);
                ApplyEngineLinkedMods(state, evt, trajectoryStartUT);
                ApplyRcsLinkedMods(state, evt);
                ApplyDeployLinkedMods(state, evt, trajectoryStartUT);
                if (evt.eventType == PartEventType.DockedEndSwitched)
                    tree = state.partTree;
                if (IsParachutePartEvent(evt.eventType))
                    state.parachuteEventsApplied = true;
                if (evt.eventType == PartEventType.RoboticMotionStarted
                    || evt.eventType == PartEventType.RoboticPositionSample)
                    ArmRoboticInterpolation(state, rec.PartEvents, evtIdx);
                evtIdx++;
            }

            PlaceDockedArms(state);
            FinishPartEventWalk(recIdx, state, evtIdx, audioPowerTouched, tally);
            if (passedHeatEvents > 0)
                ParsekLog.VerboseRateLimited("Flight", $"part-events-heat-passed-{recIdx}",
                    $"Part event walk of ghost #{recIdx} passed over {passedHeatEvents} glow events " +
                    $"a later one of the same walk replaces ({lastHeatEvents.Count} parts)", 5.0);
            // A deploy whose event is still ahead may already be moving: stock's motion ended at
            // the event. Armed here, posed by UpdateActiveDeployables below.
            ArmUpcomingEndMarkedDeployMotions(recIdx, state, rec, currentUT);
            if (visibilityChanged)
                RefreshGhostAfterPartVisibilityChange(
                    state, ghost, ref needsReentryMeshRebuild);
            UpdateBlinkingLights(state, currentUT);
            // Retained so every caller (flight preview, the KSC-scene ghost paths) keeps driving
            // continuous robotic motion exactly as before. The flight engine ALSO calls this from
            // ApplyFrameVisuals, because this method early-returns when a recording has no
            // PartEvents at all and wheel spin must not depend on that. Calling it twice in one
            // frame is a no-op: each pass stamps info.lastUpdateUT = currentUT, so the second sees
            // deltaSeconds == 0 and skips.
            //
            // DELIBERATE ASYMMETRY, do not "fix" by adding a second call to the other scenes: only
            // the flight engine drives wheel spin unconditionally. A KSC-scene ghost never spins its
            // wheels at all (ParsekKSC never calls SetInterpolated, so the surface velocity
            // source stays None and TryResolveWheelGroundSpeedInputs declines), and the flight PREVIEW
            // ghost spins only for a recording that carries at least one part event, because a
            // zero-event recording early-returns above before reaching here. Both are acceptable:
            // KSC is a static parked-craft display, and preview is a scrubbing aid, not the replay.
            UpdateActiveRobotics(
                state, currentUT, Parsek.Reaim.ReaimedTrajectory.DrawnSourceAt(rec, currentUT).TrackSections);
            // S2, and retained here for exactly the reason UpdateActiveRobotics is: the flight
            // engine ALSO calls this from ApplyFrameVisuals, but the KSC-scene and flight-PREVIEW
            // ghost paths reach ApplyPartEvents and nothing else. Without this call a panel whose
            // deploy event just fired on one of those paths would arm a transition and then sit at
            // its stowed pose forever, which is worse than the snap S2 replaces. Calling it twice
            // in one frame is a no-op: the progress is a pure function of the event UT, so the
            // second pass recomputes the same fraction and writes the same pose.
            UpdateActiveDeployables(state, currentUT);
            // Same reason again: the KSC-scene and preview ghosts reach only ApplyPartEvents.
            // A second call in one frame holds (same UT), so the flight engine's call is a no-op.
            UpdateParachuteCanopyAim(state, currentUT);
            // Same again: a pure function of the recorded UTs, so a second call writes nothing.
            UpdateNozzleGlows(state, currentUT);
            UpdateModLamps(state, currentUT);
            UpdateKerBalloons(state, currentUT);
            UpdateSupercavities(state, currentUT);
        }

        /// <summary>
        /// A deploy also starts (a retract stops) the part's deploy-driven ModuleAnimationGroup
        /// loop, the orbital scanner's spin, keyed on the UT its deploy motion ends: stock's Update
        /// (ModuleAnimationGroup, decompiled) asks for activity only once the deploy clip has
        /// stopped. Tallied only for a part that has one, so a plain deployable adds no line.
        /// </summary>
        internal static void RecordDeployDrivenLoop(
            GhostPartEventApplyTally tally, GhostPlaybackState state, PartEvent evt, bool deployed)
        {
            if (!HasDeployDrivenLoop(state, evt.partPersistentId)) return;
            tally.Record(
                evt.eventType,
                GhostPartEventSurface.ConverterLoop,
                evt.partPersistentId,
                ApplyDeployDrivenLoopStateWithOutcome(state, evt.partPersistentId, deployed,
                    evt.ut + (deployed ? RemainingDeploySeconds(state, evt) : 0.0)));
        }

        /// <summary>Pure over the state: how long the deploy motion this event just started still runs;
        /// 0 for a part that stands already or has no deploy clip.</summary>
        internal static double RemainingDeploySeconds(GhostPlaybackState state, PartEvent evt)
        {
            if (state?.deployableInfos == null
                || !state.deployableInfos.TryGetValue(evt.partPersistentId, out DeployableGhostInfo info)) return 0.0;
            if (info?.clips != null) info = SelectDeployableClip(info, DeployClipIndexOf(evt));
            if (info == null || !info.transitionActive || info.transitionTargetFraction < 0.5f) return 0.0;
            double share = info.transitionTargetFraction - info.transitionStartFraction;
            return Math.Max(0.0, info.transitionStartUT + share * ClampDeployableClipSeconds(MotionClipSeconds(info)) - evt.ut);
        }

        /// <summary>
        /// One consumed part event: routes it to its family's applier and tallies every surface
        /// the applier reports on. The flags and the placed-target set are the walk's own and
        /// accumulate across the events of one frame.
        /// </summary>
        internal static void ApplyOnePartEvent(
            GhostPartEventApplyTally tally,
            GhostPlaybackState state,
            GameObject ghost,
            HashSet<uint> logicalPartIds,
            Dictionary<uint, List<uint>> tree,
            PartEvent evt,
            double currentUT,
            bool allowTransientEffects,
            ref bool visibilityChanged,
            ref bool needsReentryMeshRebuild,
            ref bool audioPowerTouched,
            double trajectoryStartUT = double.NaN)
        {
            // What an engine or thruster this event stops does with its particles.
            double stoppedFxFadeUT = ResolveStoppedFxFadeUT(
                allowTransientEffects, state.visualFxSuppressed, evt.ut, currentUT);
            switch (evt.eventType)
            {
                case PartEventType.Decoupled:
                    // A false joint break on the snapshot's root part: applied, it would hide the
                    // whole ghost (every part is under the root). Recorded data stays as it is.
                    if (IsRootPartDecoupledOnGhost(state, evt))
                    {
                        ParsekLog.VerboseRateLimited("GhostPartEvents",
                            $"root-decouple-skip-{evt.partPersistentId}",
                            $"Decoupled event on the ghost's root part '{evt.partName}' " +
                            $"pid={evt.partPersistentId} ut={evt.ut.ToString("F2", CultureInfo.InvariantCulture)} " +
                            $"vessel='{state.vesselName}' skipped (reason=root-part: the root cannot separate " +
                            $"from its own vessel)");
                        tally.Record(
                            evt.eventType,
                            GhostPartEventSurface.Visibility,
                            evt.partPersistentId,
                            GhostPartEventOutcome.IgnoredRecordedSignal);
                        break;
                    }
                    // A seat dismount the recording ends on: the kerbal stays in his seat until
                    // his EVA ghost is drawn or this ghost ends (ReleaseHeldDismountKerbalPart).
                    if (IsHeldDismountEvent(state, evt))
                    {
                        tally.Record(
                            evt.eventType,
                            GhostPartEventSurface.Visibility,
                            evt.partPersistentId,
                            GhostPartEventOutcome.HeldUntilGhostEnd);
                        break;
                    }
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Visibility,
                        evt.partPersistentId,
                        ApplyDecoupledPartEvent(
                            state,
                            ghost,
                            logicalPartIds,
                            tree,
                            evt,
                            allowTransientEffects,
                            ref visibilityChanged,
                            ref needsReentryMeshRebuild));
                    break;
                case PartEventType.Destroyed:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Visibility,
                        evt.partPersistentId,
                        ApplyDestroyedPartEvent(
                            state,
                            ghost,
                            logicalPartIds,
                            evt,
                            allowTransientEffects,
                            ref visibilityChanged,
                            ref needsReentryMeshRebuild));
                    break;
                case PartEventType.ParachuteCut:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Parachute,
                        evt.partPersistentId,
                        ApplyParachuteCutEvent(state, evt.partPersistentId, evt.moduleIndex));
                    break;
                case PartEventType.ParachuteRepacked:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Parachute,
                        evt.partPersistentId,
                        ApplyParachuteRepackedEvent(state, evt.partPersistentId, evt.moduleIndex));
                    break;
                case PartEventType.ShroudJettisoned:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.JettisonPanel,
                        evt.partPersistentId,
                        ApplyJettisonPanelStateWithOutcome(state, evt, jettisoned: true));
                    break;
                case PartEventType.ParachuteDestroyed:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Visibility,
                        evt.partPersistentId,
                        ApplyParachuteDestroyedEvent(
                            state,
                            ghost,
                            logicalPartIds,
                            evt.partPersistentId,
                            ref visibilityChanged));
                    break;
                case PartEventType.ParachuteSemiDeployed:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Parachute,
                        evt.partPersistentId,
                        ApplyParachuteSemiDeployedEvent(state, evt.partPersistentId, evt.ut, evt.moduleIndex));
                    break;
                case PartEventType.ParachuteDeployed:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Parachute,
                        evt.partPersistentId,
                        ApplyParachuteDeployedEvent(state, ghost, evt.partPersistentId, evt.ut, evt.moduleIndex));
                    break;
                case PartEventType.EngineIgnited:
                    // Producers never emit a zero-throttle ignition (#165,
                    // PartStateSeeder.ShouldSkipZeroThrottleEngineSeed).
                    RecordEngineEvent(tally, state, evt, evt.value, ref audioPowerTouched, stoppedFxFadeUT);
                    break;
                case PartEventType.EngineShutdown:
                    RecordEngineEvent(tally, state, evt, 0f, ref audioPowerTouched, stoppedFxFadeUT);
                    break;
                case PartEventType.EngineThrottle:
                    RecordEngineEvent(tally, state, evt, evt.value, ref audioPowerTouched, stoppedFxFadeUT);
                    break;
                // S2: the four deployable-family event pairs take the ANIMATED path
                // (immediate: false). Every BASELINE caller keeps the snap overload; the
                // distinction is "the recording says this moved now" vs "put the ghost into
                // the state it spawned in".
                case PartEventType.DeployableExtended:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Deployable,
                        evt.partPersistentId,
                        ApplyDeployableStateWithOutcome(
                            state, evt, deployed: true,
                            immediate: IsDeployStartSeed(state, evt, trajectoryStartUT)));
                    RecordDeployDrivenLoop(tally, state, evt, deployed: true);
                    break;
                case PartEventType.DeployableRetracted:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Deployable,
                        evt.partPersistentId,
                        ApplyDeployableStateWithOutcome(
                            state, evt, deployed: false, immediate: false));
                    RecordDeployDrivenLoop(tally, state, evt, deployed: false);
                    break;
                // S6: a break is a SNAP, never an animation. The panel is gone in the frame it
                // broke (stock flings the subtree off as debris), so there is no pose to
                // interpolate toward and no `immediate` distinction to make.
                case PartEventType.DeployableBroken:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Deployable,
                        evt.partPersistentId,
                        ApplyDeployableBrokenStateWithOutcome(
                            state, evt.partPersistentId, broken: true));
                    break;
                // A wheel break / repair is a mesh swap, a snap in the frame it happened.
                case PartEventType.WheelBroken:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.WheelDamage,
                        evt.partPersistentId,
                        ApplyWheelDamageStateWithOutcome(
                            state, evt.partPersistentId, damaged: true));
                    break;
                case PartEventType.WheelRepaired:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.WheelDamage,
                        evt.partPersistentId,
                        ApplyWheelDamageStateWithOutcome(
                            state, evt.partPersistentId, damaged: false));
                    break;
                case PartEventType.ModuleSpinStarted:
                case PartEventType.ModuleSpinStopped:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.ModuleSpin,
                        evt.partPersistentId,
                        ApplyModSpinEvent(state, evt));
                    break;
                case PartEventType.ModuleClipPlayed:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.ModuleClip,
                        evt.partPersistentId,
                        ApplyModClipEvent(state, evt, trajectoryStartUT));
                    break;
                case PartEventType.ModulePoseSet:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.ModulePose,
                        evt.partPersistentId,
                        ApplyModPoseEvent(state, evt, trajectoryStartUT));
                    break;
                // S7: evt.ut is the loop's phase origin, which is what makes a scrubbed or
                // looping replay land on the SAME pose for the same recorded moment.
                case PartEventType.ConverterActivated:
                case PartEventType.ConverterDeactivated:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.ConverterLoop,
                        evt.partPersistentId,
                        ApplyConverterEvent(state, evt, trajectoryStartUT));
                    break;
                // S4: all six EVA members share one applier so the plume gate lives in one
                // place. The RAGDOLL pair gates the plume; the limp body itself is an EvaMotion.
                case PartEventType.EvaJetpackDeployed:
                case PartEventType.EvaJetpackStowed:
                case PartEventType.EvaJetpackThrustStarted:
                case PartEventType.EvaJetpackThrustStopped:
                case PartEventType.EvaRagdollStarted:
                case PartEventType.EvaRagdollEnded:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Eva,
                        evt.partPersistentId,
                        ApplyEvaStateWithOutcome(
                            state, evt.eventType, allowTransientEffects, evt.ut, currentUT,
                            trajectoryStartUT));
                    break;
                // Drawn every frame by GhostKerbalAnimator from the event list itself.
                case PartEventType.EvaMotionChanged:
                    tally.Record(evt.eventType, GhostPartEventSurface.Eva, evt.partPersistentId,
                        GhostPartEventOutcome.DeferredToDriver);
                    break;
                case PartEventType.KerbalHelmetSet:
                    tally.Record(evt.eventType, GhostPartEventSurface.Eva, evt.partPersistentId,
                        ShowKerbalHelmet(state, evt.partPersistentId, (int)evt.value, atStart: false));
                    break;
                // Which converters of a running part run: for the no-change check of a visit, not drawn.
                case PartEventType.ConvertersChanged:
                    tally.Record(evt.eventType, GhostPartEventSurface.ConverterLoop, evt.partPersistentId,
                        GhostPartEventOutcome.IgnoredRecordedSignal);
                    break;
                case PartEventType.DrainValveOpened:
                case PartEventType.DrainValveClosed:
                    tally.Record(evt.eventType, GhostPartEventSurface.DrainValve, evt.partPersistentId,
                        ApplyDrainValveEvent(state, evt, stoppedFxFadeUT));
                    break;
                case PartEventType.PartRepainted:
                    tally.Record(evt.eventType, GhostPartEventSurface.Paint, evt.partPersistentId,
                        ApplyRepaintEvent(state, evt));
                    break;
                case PartEventType.ThermalAnimationHot:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Heat,
                        evt.partPersistentId,
                        ApplyHeatStateWithOutcome(state, evt, HeatLevel.Hot));
                    break;
                case PartEventType.ThermalAnimationMedium:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Heat,
                        evt.partPersistentId,
                        ApplyHeatStateWithOutcome(state, evt, HeatLevel.Medium));
                    break;
                case PartEventType.ThermalAnimationCold:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Heat,
                        evt.partPersistentId,
                        ApplyHeatStateWithOutcome(state, evt, HeatLevel.Cold));
                    break;
                case PartEventType.LightOn:
                case PartEventType.LightOff:
                    if (TryApplyModLampEvent(state, evt, trajectoryStartUT, out GhostPartEventOutcome lampOutcome))
                        tally.Record(evt.eventType, GhostPartEventSurface.Light, evt.partPersistentId, lampOutcome);
                    else
                        RecordLightPowerEvent(tally, state, evt, on: evt.eventType == PartEventType.LightOn);
                    break;
                case PartEventType.LightBlinkEnabled:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.BlinkState,
                        evt.partPersistentId,
                        ApplyLightBlinkModeEventWithOutcome(
                            state, evt.partPersistentId, enabled: true, evt.value));
                    break;
                case PartEventType.LightBlinkDisabled:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.BlinkState,
                        evt.partPersistentId,
                        ApplyLightBlinkModeEventWithOutcome(
                            state, evt.partPersistentId, enabled: false, evt.value));
                    break;
                case PartEventType.LightBlinkRate:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.BlinkState,
                        evt.partPersistentId,
                        ApplyLightBlinkRateEventWithOutcome(
                            state, evt.partPersistentId, evt.value));
                    break;
                case PartEventType.GearDeployed:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Deployable,
                        evt.partPersistentId,
                        ApplyDeployableStateWithOutcome(
                            state, evt, deployed: true, immediate: false));
                    break;
                case PartEventType.GearRetracted:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Deployable,
                        evt.partPersistentId,
                        ApplyDeployableStateWithOutcome(
                            state, evt, deployed: false, immediate: false));
                    break;
                case PartEventType.CargoBayOpened:
                    RecordCargoBayEvent(tally, state, evt, open: true);
                    break;
                case PartEventType.CargoBayClosed:
                    RecordCargoBayEvent(tally, state, evt, open: false);
                    break;
                case PartEventType.DeployLimitSet:
                    tally.Record(evt.eventType, GhostPartEventSurface.Deployable, evt.partPersistentId,
                        ApplyDeployLimitEvent(state, evt));
                    break;
                case PartEventType.FairingJettisoned:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Fairing,
                        evt.partPersistentId,
                        ApplyFairingJettisonedState(state, evt.partPersistentId));
                    break;
                case PartEventType.RCSActivated:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.RcsFx,
                        evt.partPersistentId,
                        SetRcsEmissionUnlessThePartLeft(state, evt, stoppedFxFadeUT));
                    break;
                case PartEventType.RCSStopped:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.RcsFx,
                        evt.partPersistentId,
                        SetRcsEmissionWithOutcome(state, evt, 0f, stoppedFxFadeUT));
                    break;
                case PartEventType.RCSThrottle:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.RcsFx,
                        evt.partPersistentId,
                        SetRcsEmissionUnlessThePartLeft(state, evt, stoppedFxFadeUT));
                    break;
                case PartEventType.RCSNozzles:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.RcsFx,
                        evt.partPersistentId,
                        ApplyRcsNozzleMaskWithOutcome(state, evt, stoppedFxFadeUT));
                    break;
                case PartEventType.RoboticMotionStarted:
                case PartEventType.RoboticPositionSample:
                case PartEventType.RoboticMotionStopped:
                case PartEventType.RoboticSpinRate:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Robotic,
                        evt.partPersistentId,
                        ApplyRoboticEvent(state, evt, currentUT));
                    break;
                case PartEventType.DockedEndSwitched:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Robotic,
                        evt.partPersistentId,
                        ApplyDockedEndSwitchEvent(state, evt));
                    break;
                case PartEventType.InventoryPartPlaced:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Inventory,
                        evt.partPersistentId,
                        ApplyInventoryPartPlacedEvent(
                            state,
                            logicalPartIds,
                            evt.partPersistentId,
                            ref visibilityChanged));
                    break;
                case PartEventType.InventoryPartRemoved:
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Inventory,
                        evt.partPersistentId,
                        ApplyInventoryPartRemovedEvent(
                            state,
                            logicalPartIds,
                            evt.partPersistentId,
                            ref visibilityChanged));
                    break;
                default:
                    // Docked / Undocked are chain-segment boundary markers with no ghost
                    // pose, ScienceExperimentRun is a Log entry with none, and an older
                    // build reading a NEWER sidecar can materialise an undefined member
                    // here (the binary reader raw-casts). All of them land in this arm;
                    // naming them in the log is the whole point of the
                    // unhandled-event-type reason class.
                    tally.Record(
                        evt.eventType,
                        GhostPartEventSurface.Visibility,
                        evt.partPersistentId,
                        GhostPartEventOutcome.UnhandledEventType);
                    break;
            }
        }

        /// <summary>
        /// After the walk: advances the cursor, enforces the looped-audio cap when an engine
        /// event touched audio power, and writes the aggregate line and the per-family lines.
        /// </summary>
        internal static void FinishPartEventWalk(
            int recIdx,
            GhostPlaybackState state,
            int evtIdx,
            bool audioPowerTouched,
            GhostPartEventApplyTally tally)
        {
            int appliedCount = evtIdx - state.partEventIndex;
            state.partEventIndex = evtIdx;
            if (audioPowerTouched)
                EnforceLoopedAudioPlaybackCapWithTestingOverride(state);
            if (appliedCount > 0)
                ParsekLog.VerboseRateLimited("Flight", $"part-events-{recIdx}",
                    $"Applied {appliedCount} part events for ghost #{recIdx} (evtIdx now {evtIdx})");
            // P8 step 1: the per-family breakdown the aggregate line above cannot carry.
            // One rate-limited line per (recording, family, surface) actually touched.
            if (tally != null) tally.Flush(recIdx);
        }

        /// <summary>
        /// After a walk that hid or showed a part: re-derives what shows by other parts,
        /// rebuilds the reentry meshes when anything moved,
        /// and recentres the camera pivot on the parts still shown.
        /// </summary>
        internal static void RefreshGhostAfterPartVisibilityChange(
            GhostPlaybackState state,
            GameObject ghost,
            ref bool needsReentryMeshRebuild)
        {
            if (RefreshCompoundPartVisibility(state))
                needsReentryMeshRebuild = true;
            if (needsReentryMeshRebuild)
                GhostVisualBuilder.RebuildReentryMeshes(ghost, state.reentryFxInfo);
            RecalculateCameraPivot(state);
        }

        /// <summary>
        /// A cut restates every engine and thruster that was firing, also one whose stage had left
        /// by then (<c>RecordingOptimizer.BuildTransientStateSeeds</c> reads no Decoupled). The ghost
        /// has no such part any more, but its sound hangs on the camera pivot and would play. Pure.
        /// </summary>
        internal static bool IsFiringOnAPartThatLeft(GhostPlaybackState state, uint partPersistentId, float power)
            => power > 0f && state?.logicalPartIds != null && state.logicalPartIds.Count > 0
               && !state.logicalPartIds.Contains(partPersistentId);

        private static GhostPartEventOutcome SetRcsEmissionUnlessThePartLeft(
            GhostPlaybackState state, PartEvent evt, double stoppedFxFadeUT)
            => IsFiringOnAPartThatLeft(state, evt.partPersistentId, evt.value)
                ? GhostPartEventOutcome.IgnoredRecordedSignal
                : SetRcsEmissionWithOutcome(state, evt, evt.value, stoppedFxFadeUT);

        /// <summary>
        /// P8 step 1: the engine arms drive TWO surfaces (particle FX and the ghost's
        /// looped audio) and the audio half already had its own boolean, which the
        /// switch consumed for the playback-cap enforcement and then threw away. Both
        /// are tallied so a silent-but-visible plume (or the reverse) is readable.
        /// </summary>
        private static void RecordEngineEvent(
            GhostPartEventApplyTally tally,
            GhostPlaybackState state,
            PartEvent evt,
            float power,
            ref bool audioPowerTouched,
            double stoppedFxFadeUT)
        {
            if (IsFiringOnAPartThatLeft(state, evt.partPersistentId, power))
            {
                tally.Record(evt.eventType, GhostPartEventSurface.EngineFx, evt.partPersistentId,
                    GhostPartEventOutcome.IgnoredRecordedSignal);
                tally.Record(evt.eventType, GhostPartEventSurface.EngineAudio, evt.partPersistentId,
                    GhostPartEventOutcome.IgnoredRecordedSignal);
                return;
            }
            tally.Record(
                evt.eventType,
                GhostPartEventSurface.EngineFx,
                evt.partPersistentId,
                SetEngineEmissionWithOutcome(state, evt, power, stoppedFxFadeUT));

            // The classifier mirrors SetEngineAudio's only two declining paths, so the
            // recorded outcome and the boolean below cannot disagree - it is there to
            // name WHICH of the two, which the boolean cannot.
            GhostPartEventOutcome audioOutcome = ClassifyEngineAudioApply(state, evt);
            if (SetEngineAudio(state, evt, power, enforcePlaybackCap: false))
                audioPowerTouched = true;
            tally.Record(
                evt.eventType,
                GhostPartEventSurface.EngineAudio,
                evt.partPersistentId,
                audioOutcome);
        }

        /// <summary>
        /// P8 step 1: a light event's two independent surfaces, tallied separately.
        /// See <see cref="ApplyLightPowerEventWithOutcomes"/> for why one boolean for
        /// the pair was the thing that made the colour-changer half unmeasurable.
        /// </summary>
        private static void RecordLightPowerEvent(
            GhostPartEventApplyTally tally,
            GhostPlaybackState state,
            PartEvent evt,
            bool on)
        {
            ApplyLightPowerEventWithOutcomes(
                state,
                evt.partPersistentId,
                on,
                out GhostPartEventOutcome lightOutcome,
                out GhostPartEventOutcome colorChangerOutcome,
                evt.ut);
            tally.Record(
                evt.eventType, GhostPartEventSurface.Light, evt.partPersistentId, lightOutcome);
            tally.Record(
                evt.eventType, GhostPartEventSurface.ColorChanger, evt.partPersistentId,
                colorChangerOutcome);
        }

        /// <summary>
        /// P8 step 1: the cargo-bay CASCADE. The jettison arm is tallied only when the
        /// cascade actually reached it, so a bay whose doors animated does not also
        /// report a phantom jettison skip.
        /// </summary>
        private static void RecordCargoBayEvent(
            GhostPartEventApplyTally tally,
            GhostPlaybackState state,
            PartEvent evt,
            bool open)
        {
            ApplyCargoBayStateWithOutcomes(
                state,
                evt,
                open,
                immediate: false,
                out GhostPartEventOutcome deployableOutcome,
                out GhostPartEventOutcome jettisonOutcome,
                out bool jettisonArmReached);
            tally.Record(
                evt.eventType, GhostPartEventSurface.Deployable, evt.partPersistentId,
                deployableOutcome);
            if (jettisonArmReached)
                tally.Record(
                    evt.eventType, GhostPartEventSurface.JettisonPanel, evt.partPersistentId,
                    jettisonOutcome);
        }

        /// <summary>
        /// P8 step 1: the FairingJettisoned arm, lifted out of the switch so its three
        /// distinct early-outs become named reason classes instead of one silent
        /// nested-if fall-through.
        /// </summary>
        internal static GhostPartEventOutcome ApplyFairingJettisonedState(
            GhostPlaybackState state, uint partPersistentId)
        {
            GhostPartEventOutcome precondition = ClassifyFairingJettisonApply(state, partPersistentId);
            if (precondition != GhostPartEventOutcome.Applied) return precondition;

            state.fairingInfos[partPersistentId].fairingMeshObject.SetActive(false);
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>P8 step 1 precondition classifier (pure).</summary>
        internal static GhostPartEventOutcome ClassifyFairingJettisonApply(
            GhostPlaybackState state, uint partPersistentId)
        {
            if (state.fairingInfos == null) return GhostPartEventOutcome.NoFamilyState;
            FairingGhostInfo fInfo;
            if (!state.fairingInfos.TryGetValue(partPersistentId, out fInfo) || fInfo == null)
                return GhostPartEventOutcome.NoInfoForPart;
            if (fInfo.fairingMeshObject == null)
                return GhostPartEventOutcome.NoResolvedVisual;
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>
        /// True for a Decoupled event on the root part of the snapshot the ghost was built from
        /// (<see cref="RootPartDecouple"/>). False when the ghost carries no readable snapshot.
        /// </summary>
        internal static bool IsRootPartDecoupledOnGhost(GhostPlaybackState state, PartEvent evt)
            => state != null && RootPartDecouple.IsRootPartDecoupled(evt, state.decoupleSnapshotRootPid);

        /// <summary>
        /// P8 step 1: unconditional - the subtree is hidden and dropped from logical
        /// presence on every path - so Applied on the VISIBILITY surface is always the
        /// honest report. There is no ghost lookup here that can miss.
        /// </summary>
        private static GhostPartEventOutcome ApplyDecoupledPartEvent(
            GhostPlaybackState state,
            GameObject ghost,
            HashSet<uint> logicalPartIds,
            Dictionary<uint, List<uint>> tree,
            PartEvent evt,
            bool allowTransientEffects,
            ref bool visibilityChanged,
            ref bool needsReentryMeshRebuild)
        {
            // The decoupled subtree's parts are about to become a separate debris
            // recording with its own AudioSources. The parent ghost's per-pid
            // AudioGhostInfo / EngineGhostInfo / RcsGhostInfo entries for those parts
            // would otherwise keep playing, because audio sources get reanchored to the
            // ghost's cameraPivot at spawn (AttachGhostAudioToWatchPivot) — hiding the
            // part visual no longer takes the audio with it. Walk the whole subtree.
            StopFxAndAudioForSubtree(state, evt.partPersistentId, tree);
            ApplyHeatState(state, evt, HeatLevel.Cold);
            // Before the subtree is hidden: the decoupler that fired may be the joint child.
            if (allowTransientEffects)
                SpawnDecoupleBurstForJoint(state, ghost, evt);
            if (tree != null)
            {
                HidePartSubtree(ghost, evt.partPersistentId, tree);
                RemovePartSubtreeFromLogicalPresence(logicalPartIds, evt.partPersistentId, tree);
            }
            else
            {
                HideGhostPart(ghost, evt.partPersistentId);
                RemovePartSubtreeFromLogicalPresence(logicalPartIds, evt.partPersistentId, null);
            }
            if (HasAnyCarriedShroud(state))
                ApplyCarriedOffShrouds(state, evt, CollectSubtreePids(evt.partPersistentId, tree), logicalPartIds);
            visibilityChanged = true;
            needsReentryMeshRebuild = true;
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>What a part leaving the ghost does to one carried shroud (pure).</summary>
        internal enum CarriedShroudDecision
        {
            NoCarrier,
            CarrierStays,
            LeftTogether,
            OwnerGone,
            AlreadyHidden,
            Hide
        }

        /// <summary>
        /// Pure: stock re-parents an isFairing + decoupleEnabled shroud onto the part on the
        /// engine's bottom node at flight start, so the shroud leaves when that part leaves. A
        /// shroud hides when its carrier is among <paramref name="removedPids"/>, its owner part
        /// is not and is still on the ghost, and nothing hid it already (a ShroudJettisoned event
        /// or an earlier carry-off).
        /// </summary>
        internal static CarriedShroudDecision ClassifyCarriedShroudOnPartsLeaving(
            uint ownerPid, uint carrierPid, bool alreadyHidden,
            List<uint> removedPids, HashSet<uint> logicalPartIds)
        {
            if (carrierPid == 0) return CarriedShroudDecision.NoCarrier;
            if (removedPids == null || !removedPids.Contains(carrierPid))
                return CarriedShroudDecision.CarrierStays;
            if (removedPids.Contains(ownerPid)) return CarriedShroudDecision.LeftTogether;
            if (logicalPartIds != null && !logicalPartIds.Contains(ownerPid))
                return CarriedShroudDecision.OwnerGone;
            if (alreadyHidden) return CarriedShroudDecision.AlreadyHidden;
            return CarriedShroudDecision.Hide;
        }

        internal static bool HasAnyCarriedShroud(GhostPlaybackState state)
        {
            if (state == null || state.jettisonInfos == null) return false;
            foreach (var kvp in state.jettisonInfos)
                if (kvp.Value != null && kvp.Value.carrierPartPersistentId != 0) return true;
            return false;
        }

        /// <summary>
        /// Hides every carried shroud whose carrier is in <paramref name="removedPids"/> (todo
        /// GHOST-SHROUD-KEPT-AFTER-STAGING). Runs once per Decoupled / Destroyed event, never
        /// per frame. Recordings made before the recorder learned the carry-off carry no
        /// ShroudJettisoned event for it; a recording that has one hid the shroud already and
        /// is skipped. Returns how many shrouds it hid. The Unity write sits in a NoInlining
        /// helper reached only for a non-empty transform list, so xUnit drives the rest.
        /// </summary>
        internal static int ApplyCarriedOffShrouds(
            GhostPlaybackState state, PartEvent evt, List<uint> removedPids, HashSet<uint> logicalPartIds)
        {
            if (state == null || state.jettisonInfos == null) return 0;
            int hidden = 0;
            foreach (var kvp in state.jettisonInfos)
            {
                JettisonGhostInfo info = kvp.Value;
                if (info == null || info.carrierPartPersistentId == 0) continue;
                CarriedShroudDecision decision = ClassifyCarriedShroudOnPartsLeaving(
                    info.partPersistentId, info.carrierPartPersistentId, info.shroudHidden,
                    removedPids, logicalPartIds);
                if (decision == CarriedShroudDecision.CarrierStays) continue;
                if (decision != CarriedShroudDecision.Hide)
                {
                    ParsekLog.Verbose("GhostVisual",
                        $"Carried shroud kept as is: part '{info.partName}' pid={info.partPersistentId} " +
                        $"shroud '{info.carriedShroudNames}' carrier pid={info.carrierPartPersistentId} " +
                        $"{evt.eventType} pid={evt.partPersistentId}: {decision} " +
                        $"(vessel='{state.vesselName ?? "unknown"}')");
                    continue;
                }
                if (info.carriedTransforms != null && info.carriedTransforms.Count > 0)
                    HideCarriedShroudTransforms(info);
                info.shroudHidden = true;
                hidden++;
                ParsekLog.Verbose("GhostVisual",
                    $"Carried shroud hidden: part '{info.partName}' pid={info.partPersistentId} " +
                    $"shroud '{info.carriedShroudNames}' left with carrier pid={info.carrierPartPersistentId} " +
                    $"on {evt.eventType} pid={evt.partPersistentId} at ut={evt.ut.ToString("R", System.Globalization.CultureInfo.InvariantCulture)} " +
                    "(stock re-parents an isFairing + decoupleEnabled shroud onto its bottom-node part) " +
                    $"(vessel='{state.vesselName ?? "unknown"}')");
            }
            return hidden;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void HideCarriedShroudTransforms(JettisonGhostInfo info)
        {
            for (int i = 0; i < info.carriedTransforms.Count; i++)
            {
                Transform t = info.carriedTransforms[i];
                if (t == null) continue;
                t.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Walks the part-tree subtree rooted at <paramref name="rootPid"/> and returns
        /// every pid reachable through it (root + descendants). Pure logic: no Unity
        /// dependencies, safe to call from xUnit. If <paramref name="tree"/> is null
        /// only the root pid is returned, matching HidePartSubtree's null-tree
        /// fallback.
        /// </summary>
        internal static List<uint> CollectSubtreePids(
            uint rootPid, Dictionary<uint, List<uint>> tree)
        {
            var result = new List<uint>();
            var stack = new Stack<uint>();
            stack.Push(rootPid);
            while (stack.Count > 0)
            {
                uint pid = stack.Pop();
                result.Add(pid);
                if (tree == null) continue;
                List<uint> children;
                if (tree.TryGetValue(pid, out children))
                {
                    for (int i = 0; i < children.Count; i++)
                        stack.Push(children[i]);
                }
            }
            return result;
        }

        /// <summary>
        /// Walks the part-tree subtree rooted at <paramref name="rootPid"/> and stops
        /// engine FX, RCS FX, and ghost audio for every pid in the subtree. Used by
        /// Decoupled events so the parent ghost's per-pid FX/audio entries for parts
        /// that are physically gone (and now belong to a separate debris recording)
        /// stop emitting on the parent. The single-pid Stop helpers were not enough:
        /// HidePartSubtree hides every descendant of the decoupler, but FX and audio
        /// dictionaries are keyed by part pid, so a child engine's plume/audio survived
        /// the decouple and kept playing under the parent's cameraPivot until the
        /// parent ghost itself was destroyed.
        ///
        /// Touches Unity APIs through the per-pid Stop helpers so it cannot be
        /// invoked from xUnit (`System.Security.SecurityException : ECall methods
        /// must be packaged into a system module.`). The pure-walk logic is exposed
        /// via <see cref="CollectSubtreePids"/> for unit testing; the integrated
        /// audio-stop behavior is covered by in-game tests.
        /// </summary>
        internal static void StopFxAndAudioForSubtree(
            GhostPlaybackState state, uint rootPid, Dictionary<uint, List<uint>> tree)
        {
            if (state == null) return;
            var pids = CollectSubtreePids(rootPid, tree);
            for (int i = 0; i < pids.Count; i++)
            {
                StopEngineFxForPart(state, pids[i]);
                StopRcsFxForPart(state, pids[i]);
                StopAudioForPart(state, pids[i]);
            }
            if (pids.Count > 1)
                ParsekLog.VerboseRateLimited("GhostAudio", $"subtree-fx-stop-{rootPid}",
                    $"Stopped FX/audio for decoupled subtree rooted at pid={rootPid}: {pids.Count} pid(s)",
                    5.0);
        }

        /// <summary>
        /// P8 step 1: unconditional, like the decouple sibling - Applied on the
        /// VISIBILITY surface.
        /// </summary>
        private static GhostPartEventOutcome ApplyDestroyedPartEvent(
            GhostPlaybackState state,
            GameObject ghost,
            HashSet<uint> logicalPartIds,
            PartEvent evt,
            bool allowTransientEffects,
            ref bool visibilityChanged,
            ref bool needsReentryMeshRebuild)
        {
            StopEngineFxForPart(state, evt.partPersistentId);
            StopRcsFxForPart(state, evt.partPersistentId);
            StopAudioForPart(state, evt.partPersistentId);
            if (allowTransientEffects && !SkipExplosionForWaterDeath(state, evt))
            {
                double surfaceSpeed = PartExplosionSurfaceSpeed(state, out string speedSource);
                PlayPartDestroyedFxAtPart(
                    ghost,
                    evt.partPersistentId,
                    evt.partName,
                    state.audioPaused,
                    state.atmosphereFactor,
                    ResolveAudioPriorityDistance(state),
                    surfaceSpeed,
                    speedSource);
            }
            ApplyHeatState(state, evt, HeatLevel.Cold);
            HideGhostPart(ghost, evt.partPersistentId);
            RemovePartSubtreeFromLogicalPresence(logicalPartIds, evt.partPersistentId, null);
            if (HasAnyCarriedShroud(state))
                ApplyCarriedOffShrouds(state, evt, new List<uint> { evt.partPersistentId }, logicalPartIds);
            visibilityChanged = true;
            needsReentryMeshRebuild = true;
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>
        /// Owner ruling Q1 (b): true, with the explosion-suppressed line, when the destroyed part
        /// was judged in the water by the splash evaluation that ran before this walk (it drew the
        /// part's splash, under its own gates), so the part plays no explosion.
        /// </summary>
        internal static bool SkipExplosionForWaterDeath(GhostPlaybackState state, PartEvent evt)
        {
            if (state == null || !ShouldReplaceExplosionWithSplash(
                    state.splashWaterDeathPids != null && state.splashWaterDeathPids.Contains(evt.partPersistentId)))
                return false;
            ParsekLog.Info("SplashFx", FormatWaterDeathExplosionSuppressedLine(
                "destroyed part of \"" + (state.vesselName ?? "?") + "\"", evt.partPersistentId, evt.partName,
                double.NaN));
            return true;
        }

        /// <summary>
        /// Spawn a stock-style explosion (visual + audio) at an individual destroyed part's world
        /// position. The flight scene path delegates to <see cref="FXMonger.Explode(Part, Vector3d, double)"/>
        /// with the power stock's `Part.explode()` uses, so KSP picks the size-appropriate prefab
        /// and clip: decompiled `Part.explode` calls
        /// `FXMonger.Explode(this, partTransform.position, explosionPotential + speedOffset)`,
        /// most stock parts default to `explosionPotential = 0.5f` (decompiled `Part.cs:591`), and
        /// the speed offset (0.25 from 2000 m/s surface speed on) is read from the ghost's own
        /// surface speed <paramref name="surfaceSpeedMps"/> (<see cref="StockPartExplosionPower"/>).
        ///
        /// Replaces the old `PlayOneShotAtGhost(Destroyed)` path which always played
        /// <c>sound_explosion_large</c> through the ghost's per-vessel cameraPivot-anchored
        /// AudioSource regardless of part size and reserved a global "audio gate" for the full
        /// clip duration that then suppressed every subsequent terminal-vessel
        /// <see cref="FXMonger.Explode"/> call inside the same window, leaving multi-debris
        /// breakups nearly silent in watch mode (only the first explosion played sound).
        ///
        /// While the stock pause menu is open (<paramref name="audioPaused"/>=true), the FXMonger
        /// path is skipped — `FXMonger.Explode` would queue a SHIP_VOLUME `PlayOneShot` on a fresh
        /// AudioSource that does NOT respect the engine-side pause, so a destroyed-part event
        /// applied in the same frame the player opens Esc would punch through the pause and
        /// regress the flight pause-audio fix. A silent copy of stock's explosion for the same
        /// power runs instead (<see cref="GhostVisualBuilder.SpawnFallbackExplosionFx"/>), so the
        /// destruction looks as it does in flight without queuing audio.
        ///
        /// FXMonger isn't loaded outside the flight scene; KSC playback (and any other scene
        /// where the singleton is not live) falls back to that silent stock copy (Parsek's hand-built
        /// explosion before the session's first flight) PLUS
        /// an independent positional explosion AudioSource via
        /// <see cref="TryPlayIndependentExplosionOneShot"/> so destroyed-part events at KSC stay
        /// audible (pre-fix the per-vessel `oneShotAudio.audioSource.PlayOneShot` covered this;
        /// removing that plumbing without an independent-audio fallback silenced KSC per-part
        /// destruction). The independent path is also the rescue route when FXMonger is live but
        /// `Explode` returned false (empty prefab array, threw, etc.) so the user still hears
        /// destruction audio.
        /// </summary>
        internal static void PlayPartDestroyedFxAtPart(
            GameObject ghost,
            uint persistentId,
            string partName,
            bool audioPaused,
            float atmosphereFactor,
            double audioPriorityDistanceMeters,
            double surfaceSpeedMps,
            string speedSource)
        {
            if (ghost == null) return;
            if (ShouldSuppressVisualFx(TimeWarp.CurrentRate)) return;

            var t = GhostVisualBuilder.FindGhostPartTransform(ghost, persistentId);
            if (t == null || !t.gameObject.activeSelf) return;

            float potential = ResolvePartExplosionPotential(partName);
            double power = StockPartExplosionPower(potential, surfaceSpeedMps);
            string powerDetail = FormatPartExplosionPower(potential, surfaceSpeedMps, speedSource, power);

            // Flight scene: FXMonger handles audio + visual + spatial coalescing in one call.
            // We only take this branch when audio isn't paused (FXMonger.Explode would queue a
            // SHIP_VOLUME PlayOneShot on a fresh AudioSource that the per-source PauseAllAudio
            // doesn't reach mid-flight; PauseFxMongerExplosionAudioSources covers the in-flight
            // case but new spawns during the pause should not happen at all).
            if (!audioPaused && GhostVisualBuilder.IsFxMongerLive())
            {
                if (GhostVisualBuilder.TryTriggerStockExplosionFx(t.position, power, out string failure))
                {
                    ParsekLog.VerboseRateLimited("ExplosionFx", $"part-destroyed-fxmonger-{persistentId}",
                        $"FXMonger.Explode queued for destroyed part pid={persistentId} part='{partName ?? "?"}' " +
                        $"at ({t.position.x:F1},{t.position.y:F1},{t.position.z:F1}) " +
                        $"{powerDetail}",
                        5.0);
                    return;
                }

                ParsekLog.VerboseRateLimited("ExplosionFx", $"part-destroyed-fxmonger-failed-{persistentId}",
                    $"FXMonger.Explode failed for destroyed part pid={persistentId}: {failure}; " +
                    $"falling back to puff + independent audio ({powerDetail})",
                    10.0);
            }
            else if (audioPaused)
            {
                ParsekLog.VerboseRateLimited("ExplosionFx", $"part-destroyed-paused-{persistentId}",
                    $"Pause menu open: skipping FXMonger.Explode for destroyed part pid={persistentId}, " +
                    $"falling back to particle puff (visual only)",
                    5.0);
            }

            // Fallback path — runs when (a) FXMonger isn't loaded (KSC scene and other non-flight
            // scenes), (b) FXMonger.Explode itself failed, or (c) the stock pause menu is open.
            // Stock's explosion for this power is always drawn, as a silent copy kept from the
            // flight scene (the hand-built explosion before the first flight of the session).
            // Audio is queued via the independent
            // explosion one-shot path UNLESS audio is paused — then we deliberately keep the
            // event silent so destroyed-part events applied during pause don't punch through.
            GhostVisualBuilder.SpawnFallbackExplosionFx(t.position, power, ResolveGhostPartScale(t));
            if (!audioPaused && atmosphereFactor > 0.001f)
            {
                TryPlayIndependentExplosionOneShot(
                    t.position,
                    atmosphereFactor,
                    audioPriorityDistanceMeters,
                    power,
                    $"destroyed part pid={persistentId} part='{partName ?? "?"}'");
            }
            else
            {
                ParsekLog.VerboseRateLimited("ExplosionFx", $"part-destroyed-puff-only-{persistentId}",
                    $"Fallback explosion spawned for destroyed part pid={persistentId} " +
                    $"(audio suppressed: paused={audioPaused} atmosphereFactor={atmosphereFactor.ToString("F2", CultureInfo.InvariantCulture)}) " +
                    $"{powerDetail}",
                    5.0);
            }
        }

        /// <summary>
        /// The part prefab's `explosionPotential`, the value stock's `Part.explode()` adds its speed
        /// term to (<see cref="StockPartExplosionPower"/> sums and clamps). Returns
        /// <see cref="GhostAudioPresets.DefaultPartExplosionPotential"/> (0.5, stock's default) when
        /// the part name is missing, does not resolve to a loaded `AvailablePart`, or names a
        /// non-finite potential. Pure helper with optional <paramref name="lookup"/> seam for unit
        /// tests; production callers leave it null and use PartLoader.
        /// </summary>
        internal static float ResolvePartExplosionPotential(
            string partName, ExplosionPotentialLookup lookup = null)
        {
            ExplosionPotentialLookup resolve = lookup ?? DefaultExplosionPotentialLookup;
            float? potential = resolve(partName);
            if (!potential.HasValue || float.IsNaN(potential.Value) || float.IsInfinity(potential.Value))
                return (float)GhostAudioPresets.DefaultPartExplosionPotential;
            return potential.Value;
        }

        internal delegate float? ExplosionPotentialLookup(string partName);

        private static float? DefaultExplosionPotentialLookup(string partName)
        {
            if (string.IsNullOrEmpty(partName)) return null;
            try
            {
                AvailablePart info = PartLoader.getPartInfoByName(partName);
                return info?.partPrefab?.explosionPotential;
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("ExplosionFx", $"explosion-potential-lookup-failed-{partName}",
                    $"PartLoader.getPartInfoByName('{partName}') threw {ex.GetType().Name}: {ex.Message}; " +
                    $"using default explosionPotential",
                    30.0);
                return null;
            }
        }

        /// <summary>
        /// Applies the semi-deployed (drogue-stage) canopy pose. Extracted from the
        /// ApplyPartEvents switch so the M1 snapshot baseline can reach the same code —
        /// a pack whose snapshot says SEMIDEPLOYED must render half-open at spawn, not
        /// stowed. No-ops unless the build sampled a semi-deployed pose for this pack.
        /// <remarks>
        /// Stock plays the semi clip from the event at <c>semiDeploymentSpeed</c>, so a recorded
        /// event (<paramref name="eventUT"/>) arms the growth the per-frame canopy pass plays out;
        /// a snapshot baseline or a start seed (NaN, or at the trajectory's start) shows the end.
        /// </remarks>
        private static GhostPartEventOutcome ApplyParachuteSemiDeployedEvent(
            GhostPlaybackState state,
            uint partPersistentId,
            double eventUT = double.NaN,
            int moduleIndex = 0)
        {
            if (state?.parachuteInfos == null) return GhostPartEventOutcome.NoFamilyState;

            ParachuteGhostInfo semiInfo;
            if (!TryGetParachuteInfo(state.parachuteInfos, partPersistentId, moduleIndex, out semiInfo)
                || semiInfo == null)
                return GhostPartEventOutcome.NoInfoForPart;
            if (semiInfo.canopyTransform == null)
                return GhostPartEventOutcome.NoResolvedVisual;
            // The semi-deployed (drogue) pose is optional at build time; a pack whose
            // prefab exposed no streamer stage has nothing to interpolate toward, which
            // is a BUILD fact and not an apply failure.
            if (!semiInfo.semiDeployedSampled)
                return GhostPartEventOutcome.PoseNotSampled;

            if (TryBeginCanopyGrowth(state, semiInfo, CanopyPoseStage.SemiDeployed, eventUT))
                AdvanceCanopyGrowth(semiInfo, eventUT);
            else
                WriteCanopyStageEndPose(semiInfo, CanopyPoseStage.SemiDeployed);
            semiInfo.shownStage = CanopyPoseStage.SemiDeployed;
            BeginCanopyAim(state, semiInfo, CanopyPoseStage.SemiDeployed);
            if (TryResolveParachuteCanopyActive(PartEventType.ParachuteSemiDeployed, out bool semiCanopyActive))
                SetGhostCanopyActive(semiInfo, semiCanopyActive, "semi-deployed");
            if (semiInfo.capTransform != null)
                semiInfo.capTransform.gameObject.SetActive(false);
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>
        /// The cap-visibility half of every parachute event's ghost pose, pulled out of the
        /// Transform-touching handlers so it is assertable without a Unity scene. Returns false for
        /// event types that say nothing about a cap.
        ///
        /// The cap is the whole bug this table exists to pin down. A stock chute's cap is the nose
        /// cone that covers the packed canopy: DEPLOY blows it off, and stock <c>Repack()</c> puts it
        /// back (<c>cap.gameObject.SetActive(true)</c>). Playback had a cut hide the cap with nothing
        /// that ever re-showed it, so once the recorder mistook a repack for a cut the chute rendered
        /// as an empty can for the rest of the recording — visually permanent, and faithfully
        /// reproduced on every replay.
        /// </summary>
        internal static bool TryResolveParachuteCapActive(PartEventType type, out bool capActive)
        {
            switch (type)
            {
                case PartEventType.ParachuteSemiDeployed:
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteCut:
                case PartEventType.ParachuteDestroyed:
                    capActive = false;
                    return true;
                case PartEventType.ParachuteRepacked:
                    // The only parachute event that puts the cap BACK.
                    capActive = true;
                    return true;
                default:
                    capActive = false;
                    return false;
            }
        }

        /// <summary>
        /// The canopy GameObject's active state on a stowed chute: stock
        /// <c>ModuleParachute.OnStart</c> (and <c>ModuleEvaChute.OnStart</c>) call
        /// <c>canopy.gameObject.SetActive(false)</c>, so a stowed or armed chute's canopy
        /// renderers are inactive, not merely scaled away.
        /// </summary>
        internal const bool StowedCanopyActive = false;

        /// <summary>
        /// The canopy-visibility half of every parachute event's ghost pose, the canopy twin of
        /// <see cref="TryResolveParachuteCapActive"/> (pure). Stock (decompiled
        /// <c>ModuleParachute</c>, KSP 1.12.5): the semi-deploy in <c>FixedUpdate</c> and the load
        /// path <c>SetUIEVents</c> for SEMIDEPLOYED / DEPLOYED call
        /// <c>canopy.gameObject.SetActive(true)</c>; <c>CutParachute</c> and <c>Repack</c> call
        /// <c>SetActive(false)</c>. A destroyed part is hidden whole, and its canopy goes back to
        /// the stowed state with it. Returns false for event types that say nothing about a canopy.
        /// </summary>
        internal static bool TryResolveParachuteCanopyActive(PartEventType type, out bool canopyActive)
        {
            switch (type)
            {
                case PartEventType.ParachuteSemiDeployed:
                case PartEventType.ParachuteDeployed:
                    canopyActive = true;
                    return true;
                case PartEventType.ParachuteCut:
                case PartEventType.ParachuteRepacked:
                case PartEventType.ParachuteDestroyed:
                    canopyActive = StowedCanopyActive;
                    return true;
                default:
                    canopyActive = false;
                    return false;
            }
        }

        /// <summary>The parachute event types, the ones that move a ghost canopy (pure).</summary>
        internal static bool IsParachutePartEvent(PartEventType type)
            => TryResolveParachuteCanopyActive(type, out _);

        /// <summary>
        /// Whether a part-event walk that starts over (cursor 0) must first put every chute back
        /// to its spawn look (pure): only when an earlier walk applied a parachute event to this
        /// ghost, so a fresh ghost (already at its spawn look) and a recording with no chute
        /// events pay nothing. Without it a canopy a deploy event opened stays open when
        /// playback goes back before the deploy (watch sync, the watch loop reset).
        /// </summary>
        internal static bool ShouldRestoreParachuteSpawnLookOnWalkRestart(
            int eventCursor, bool parachuteEventsApplied)
            => eventCursor == 0 && parachuteEventsApplied;

        /// <summary>
        /// Sets a ghost canopy's GameObject active state the way stock sets the real canopy's.
        /// Returns true when the state changed. Unity-touching, so kept out of the pure paths.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static bool SetGhostCanopyActive(ParachuteGhostInfo info, bool active, string reason)
        {
            Transform canopy = info?.canopyTransform;
            if (canopy == null) return false;
            // A canopy that resolved to the part root would hide the whole part.
            if (info.partTransform != null && canopy == info.partTransform) return false;
            GameObject go = canopy.gameObject;
            if (go.activeSelf == active) return false;
            go.SetActive(active);
            ParsekLog.VerboseRateLimited("GhostVisual",
                "canopy-active-" + info.partPersistentId.ToString(CultureInfo.InvariantCulture) + "-" +
                (active ? "on" : "off") + "-" + reason,
                $"Canopy {(active ? "shown" : "hidden")}: pid={info.partPersistentId.ToString(CultureInfo.InvariantCulture)} " +
                $"canopy='{canopy.name}' reason={reason}", 5.0);
            return true;
        }

        /// <summary>
        /// Puts one chute back to its build-time (stowed) look: canopy at the captured stowed
        /// pose and inactive, bones stowed, cap on, growth and aim stopped. Shared by the loop
        /// cycle baseline and the walk restart.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static void RestowParachuteCanopy(ParachuteGhostInfo info, string reason)
        {
            if (info == null) return;
            StopCanopyAim(info);
            StopCanopyGrowth(info);
            info.shownStage = CanopyPoseStage.Stowed;
            if (info.canopyTransform != null)
            {
                info.canopyTransform.localScale = info.stowedCanopyScale;
                info.canopyTransform.localPosition = info.stowedCanopyPos;
                info.canopyTransform.localRotation = info.stowedCanopyRot;
                ApplyCanopyBonePoses(info, CanopyPoseStage.Stowed);
                SetGhostCanopyActive(info, StowedCanopyActive, reason);
            }
            if (info.capTransform != null)
                info.capTransform.gameObject.SetActive(true);
        }

        /// <summary>
        /// A part-event walk starting over on a ghost an earlier walk posed: every chute back to
        /// its stowed look, fake canopies gone, then the snapshot's parachute baseline re-applied
        /// (a chute recorded open at the start is open again), so the walk replays the chute
        /// events from the spawn look exactly as on a fresh ghost.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void RestoreParachuteSpawnLookForWalkRestart(GhostPlaybackState state)
        {
            int restowed = 0;
            if (state.parachuteInfos != null)
            {
                foreach (var kvp in state.parachuteInfos)
                {
                    if (kvp.Value == null) continue;
                    RestowParachuteCanopy(kvp.Value, "walk-restart");
                    restowed++;
                }
            }
            DestroyAllFakeCanopies(state);
            int baselines = 0;
            if (state.snapshotBaselines != null)
            {
                foreach (var kvp in state.snapshotBaselines)
                {
                    if (kvp.Value == null) continue;
                    SnapshotBaselineActions actions = ResolveSnapshotBaselineActions(kvp.Value);
                    if (ApplySnapshotParachuteBaseline(state, kvp.Key, actions.parachuteAction))
                        baselines++;
                    baselines += ApplySnapshotRealChuteBaseline(state, kvp.Key, actions.realChuteCanopyActions);
                }
            }
            state.parachuteEventsApplied = false;
            ParsekLog.VerboseRateLimited("GhostVisual", "parachute-walk-restart-" + (state.vesselName ?? "unknown"),
                $"Part-event walk restart: restowed {restowed.ToString(CultureInfo.InvariantCulture)} chute(s), " +
                $"re-applied {baselines.ToString(CultureInfo.InvariantCulture)} snapshot chute baseline(s) " +
                $"(vessel='{state.vesselName ?? "unknown"}')", 5.0);
        }

        private static GhostPartEventOutcome ApplyParachuteCutEvent(
            GhostPlaybackState state,
            uint partPersistentId,
            int moduleIndex = 0)
        {
            GhostPartEventOutcome outcome = GhostPartEventOutcome.NoFamilyState;
            if (state.parachuteInfos != null)
            {
                ParachuteGhostInfo cutInfo;
                if (!TryGetParachuteInfo(state.parachuteInfos, partPersistentId, moduleIndex, out cutInfo)
                    || cutInfo == null)
                {
                    outcome = GhostPartEventOutcome.NoInfoForPart;
                }
                else
                {
                    bool touched = false;
                    StopCanopyAim(cutInfo);
                    StopCanopyGrowth(cutInfo);
                    cutInfo.shownStage = CanopyPoseStage.Stowed;
                    if (cutInfo.canopyTransform != null)
                    {
                        cutInfo.canopyTransform.localScale = Vector3.zero;
                        if (TryResolveParachuteCanopyActive(PartEventType.ParachuteCut, out bool cutCanopyActive))
                            SetGhostCanopyActive(cutInfo, cutCanopyActive, "cut");
                        touched = true;
                    }
                    if (cutInfo.capTransform != null &&
                        TryResolveParachuteCapActive(PartEventType.ParachuteCut, out bool cutCapActive))
                    {
                        cutInfo.capTransform.gameObject.SetActive(cutCapActive);
                        touched = true;
                    }
                    outcome = touched
                        ? GhostPartEventOutcome.Applied
                        : GhostPartEventOutcome.NoResolvedVisual;
                }
            }
            DestroyFakeCanopy(state, partPersistentId);
            return outcome;
        }

        /// <summary>
        /// Applies a ParachuteRepacked event: the exact inverse of
        /// <see cref="ApplyParachuteCutEvent"/>, and a faithful mirror of what stock
        /// <c>ModuleParachute.Repack()</c> does to the real part
        /// (<c>cap.gameObject.SetActive(true)</c> + <c>canopy.gameObject.SetActive(false)</c>).
        ///
        /// Canopy back to its captured stowed pose (hidden), and — the part that matters — the CAP
        /// RESTORED. The cut hid the cap permanently, which is why a repack replayed as a cut left
        /// the chute rendering as an empty can for the rest of the recording.
        ///
        /// The fake-canopy destroy is kept: a stowed chute has no canopy, so if the deploy fell back
        /// to a fake canopy sphere it must be gone here too. DestroyFakeCanopy is idempotent, so
        /// this is safe whether the preceding cut already removed it or the repack arrives without
        /// one (the ordinary real-canopy path).
        /// </summary>
        private static GhostPartEventOutcome ApplyParachuteRepackedEvent(
            GhostPlaybackState state,
            uint partPersistentId,
            int moduleIndex = 0)
        {
            GhostPartEventOutcome outcome = GhostPartEventOutcome.NoFamilyState;
            if (state.parachuteInfos != null)
            {
                ParachuteGhostInfo repackInfo;
                if (!TryGetParachuteInfo(state.parachuteInfos, partPersistentId, moduleIndex, out repackInfo)
                    || repackInfo == null)
                {
                    outcome = GhostPartEventOutcome.NoInfoForPart;
                }
                else
                {
                    bool touched = false;
                    StopCanopyAim(repackInfo);
                    StopCanopyGrowth(repackInfo);
                    repackInfo.shownStage = CanopyPoseStage.Stowed;
                    if (repackInfo.canopyTransform != null)
                    {
                        repackInfo.canopyTransform.localScale = repackInfo.stowedCanopyScale;
                        repackInfo.canopyTransform.localPosition = repackInfo.stowedCanopyPos;
                        repackInfo.canopyTransform.localRotation = repackInfo.stowedCanopyRot;
                        ApplyCanopyBonePoses(repackInfo, CanopyPoseStage.Stowed);
                        if (TryResolveParachuteCanopyActive(PartEventType.ParachuteRepacked, out bool repackCanopyActive))
                            SetGhostCanopyActive(repackInfo, repackCanopyActive, "repacked");
                        touched = true;
                    }
                    if (repackInfo.capTransform != null &&
                        TryResolveParachuteCapActive(PartEventType.ParachuteRepacked, out bool repackCapActive))
                    {
                        repackInfo.capTransform.gameObject.SetActive(repackCapActive);
                        touched = true;
                    }
                    outcome = touched
                        ? GhostPartEventOutcome.Applied
                        : GhostPartEventOutcome.NoResolvedVisual;
                }
            }
            DestroyFakeCanopy(state, partPersistentId);
            return outcome;
        }

        /// <summary>
        /// P8 step 1: unconditional, so it reports Applied on the VISIBILITY surface -
        /// the part is hidden and dropped from logical presence whatever the ghost
        /// carried for it. The canopy cleanup above is best-effort tidying of a visual
        /// that is about to be hidden anyway, not the outcome.
        /// </summary>
        private static GhostPartEventOutcome ApplyParachuteDestroyedEvent(
            GhostPlaybackState state,
            GameObject ghost,
            HashSet<uint> logicalPartIds,
            uint partPersistentId,
            ref bool visibilityChanged)
        {
            // Clean up canopy visuals before hiding the part (every canopy of a RealChute part).
            if (state.parachuteInfos != null)
            {
                foreach (var kvp in state.parachuteInfos)
                {
                    ParachuteGhostInfo destroyedInfo = kvp.Value;
                    if (destroyedInfo == null || destroyedInfo.partPersistentId != partPersistentId)
                        continue;
                    StopCanopyAim(destroyedInfo);
                    StopCanopyGrowth(destroyedInfo);
                    destroyedInfo.shownStage = CanopyPoseStage.Stowed;
                    if (destroyedInfo.canopyTransform != null)
                    {
                        destroyedInfo.canopyTransform.localScale = Vector3.zero;
                        if (TryResolveParachuteCanopyActive(PartEventType.ParachuteDestroyed, out bool destroyedCanopyActive))
                            SetGhostCanopyActive(destroyedInfo, destroyedCanopyActive, "destroyed");
                    }
                }
            }
            DestroyFakeCanopy(state, partPersistentId);
            HideGhostPart(ghost, partPersistentId);
            RemovePartSubtreeFromLogicalPresence(logicalPartIds, partPersistentId, null);
            visibilityChanged = true;
            return GhostPartEventOutcome.Applied;
        }

        /// <summary>
        /// The bookkeeping (logical presence, placed-target set) is unconditional, but the
        /// REPORTED outcome follows the ghost: <c>applied</c> only when the ghost carries a
        /// transform for the pid, otherwise <c>no-info-for-part</c>. The distinction is
        /// real rather than defensive: stock places an EVA ground-science part as its OWN
        /// new vessel (<c>ModuleInventoryPart.DeployGroundPart</c> -> <c>AddVessel</c>), so
        /// the pid the recorder captures on the kerbal's recording is never a part of the
        /// kerbal's ghost, and an unconditional <c>applied</c> claimed a visual write that
        /// did not happen (coverage wave 10, todo EVA-GROUND-SCIENCE-PLACED-PART-PID-NOT-ON-VESSEL).
        /// </summary>
        private static GhostPartEventOutcome ApplyInventoryPartPlacedEvent(
            GhostPlaybackState state,
            HashSet<uint> logicalPartIds,
            uint partPersistentId,
            ref bool visibilityChanged)
        {
            bool carried = GhostCarriesPart(state, partPersistentId);
            SetGhostPartActive(state, partPersistentId, true);
            if (logicalPartIds != null)
                logicalPartIds.Add(partPersistentId);
            visibilityChanged = true;
            return InventoryApplyOutcome(carried);
        }

        private static GhostPartEventOutcome ApplyInventoryPartRemovedEvent(
            GhostPlaybackState state,
            HashSet<uint> logicalPartIds,
            uint partPersistentId,
            ref bool visibilityChanged)
        {
            bool carried = GhostCarriesPart(state, partPersistentId);
            SetGhostPartActive(state, partPersistentId, false);
            RemovePartSubtreeFromLogicalPresence(logicalPartIds, partPersistentId, null);
            visibilityChanged = true;
            return InventoryApplyOutcome(carried);
        }

        /// <summary>The inventory surface's reported outcome. Pure.</summary>
        internal static GhostPartEventOutcome InventoryApplyOutcome(bool ghostCarriesPart)
            => ghostCarriesPart ? GhostPartEventOutcome.Applied : GhostPartEventOutcome.NoInfoForPart;

        private static bool GhostCarriesPart(GhostPlaybackState state, uint persistentId)
            => state != null && state.ghost != null
               && GhostVisualBuilder.FindGhostPartTransform(state.ghost, persistentId) != null;

        /// <summary>
        /// A ghost part's size for an explosion that falls back to the part's length (half its
        /// first renderer's bounds diagonal; 1 m with no renderer).
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static float ResolveGhostPartScale(Transform t)
        {
            var renderer = t != null ? t.GetComponentInChildren<Renderer>() : null;
            return renderer != null ? renderer.bounds.size.magnitude * 0.5f : 1f;
        }

        /// <summary>
        /// Y4: the FX a recorded joint break draws on the ghost, which is what stock draws: the
        /// decoupler that fired bursts its own stock FX group (<see cref="GhostDecoupleBurst"/>
        /// reads which one from the ghost's snapshot), and a joint that just broke (a plain part
        /// decoupled, a structural failure) draws nothing. One burst per decoupler per firing: an
        /// omni decoupler's several joints, written at one UT and applied in one frame, burst once.
        /// </summary>
        internal static void SpawnDecoupleBurstForJoint(GhostPlaybackState state, GameObject ghost, PartEvent evt)
        {
            if (ghost == null) return;
            if (ShouldSuppressVisualFx(TimeWarp.CurrentRate)) return;
            uint childPid = evt.partPersistentId;
            GhostDecoupleBurstChoice choice = GhostDecoupleBurst.ResolveFiredDecoupler(
                state.EnsureDecoupleTopology(GhostVisualBuilder.TryExtractPartName), childPid,
                GhostVisualBuilder.ReadPrefabDecouplerModules, DecoupleFire.Read(evt));
            string ut = evt.ut.ToString("F2", CultureInfo.InvariantCulture);
            // A recording without the fire state keeps the Y4 line as it was.
            string fire = choice.Fire == DecoupleFireState.Unrecorded
                ? "" : $" fire={DecoupleFire.Word(choice.Fire)}";
            if (!choice.Fires)
            {
                string torn = choice.Reason == GhostDecoupleBurstReason.DecouplerTornOff
                    ? $" decoupler='{choice.DecouplerPartName}'" : "";
                ParsekLog.Verbose("DecoupleFx",
                    $"Joint break draws nothing: '{state.vesselName}' child pid={childPid} " +
                    $"part='{evt.partName ?? "?"}' parent pid={choice.ParentPid} " +
                    $"reason={GhostDecoupleBurst.ReasonWord(choice.Reason)}{torn}{fire} ut={ut}");
                return;
            }
            int frame = ReadDecoupleBurstFrame();
            if (GhostDecoupleBurst.IsRepeatBurst(state.lastDecoupleBurstPid, state.lastDecoupleBurstUT,
                    state.lastDecoupleBurstFrame, choice.DecouplerPid, evt.ut, frame))
            {
                ParsekLog.Verbose("DecoupleFx",
                    $"Decouple burst already drawn this frame: '{state.vesselName}' decoupler pid={choice.DecouplerPid} " +
                    $"child pid={childPid} ut={ut}");
                return;
            }
            state.lastDecoupleBurstPid = choice.DecouplerPid;
            state.lastDecoupleBurstUT = evt.ut;
            state.lastDecoupleBurstFrame = frame;

            Transform t = GhostVisualBuilder.FindGhostPartTransform(ghost, choice.DecouplerPid);
            if (t == null || !t.gameObject.activeSelf)
            {
                ParsekLog.Verbose("DecoupleFx",
                    $"Decouple burst skipped: '{state.vesselName}' decoupler pid={choice.DecouplerPid} " +
                    $"part='{choice.DecouplerPartName}' is {(t == null ? "not on the ghost" : "hidden")} ut={ut}");
                return;
            }
            GameObject fx = GhostVisualBuilder.SpawnDecoupleBurstFx(
                t, choice.DecouplerPartName, choice.Module.FxGroupName, out string failure);
            bool flash = !(state.lastRenderDistance > ModLampLightMaxDistance)
                && GhostVisualBuilder.SpawnDecouplerFlash(t, choice.DecouplerPartName);
            ParsekLog.Verbose("DecoupleFx",
                $"Decoupler fired: '{state.vesselName}' decoupler pid={choice.DecouplerPid} " +
                $"part='{choice.DecouplerPartName}' module={choice.Module.ModuleName} " +
                $"node={choice.Module.ExplosiveNodeId} omni={(choice.Module.IsOmni ? "T" : "F")} " +
                $"child pid={childPid} parent pid={choice.ParentPid} " +
                $"reason={GhostDecoupleBurst.ReasonWord(choice.Reason)}{fire} ut={ut} " +
                (fx != null ? "burst=played" : $"burst=none ({failure})") + (flash ? " flash=lit" : ""));
        }

        // Unity's frame clock, kept out of the method a headless test enters.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int ReadDecoupleBurstFrame() => Time.frameCount;

        internal static void HideGhostPart(GameObject ghost, uint persistentId)
        {
            var t = GhostVisualBuilder.FindGhostPartTransform(ghost, persistentId);
            if (t != null) t.gameObject.SetActive(false);
        }

        /// <summary>
        /// Hides the parts <paramref name="units"/> masks for member <paramref name="index"/> (a
        /// supply route's docked stretch at a middle stop draws only the transporter, not the
        /// station it docked to). Called after the frame's part events by the flight engine and
        /// the Space Center driver. Re-applies only when the part-event cursor moved, the ghost
        /// was re-primed (cursor reset to -1) or the unit set changed (<paramref name="generation"/>),
        /// so an unmasked ghost costs one dictionary lookup on those frames and nothing otherwise.
        /// Parts an earlier mask hid that this one does not are shown again.
        /// </summary>
        internal static void ApplyLoopUnitPartMask(
            LoopUnitSet units, int generation, int index, GhostPlaybackState state)
        {
            if (state?.ghost == null || units == null
                || (units.Count == 0 && state.loopPartMaskHiddenPids == null))
                return;
            if (state.loopPartMaskCursor == state.partEventIndex
                && state.loopPartMaskGeneration == generation)
                return;
            state.loopPartMaskCursor = state.partEventIndex;
            state.loopPartMaskGeneration = generation;
            HashSet<uint> pids = null;
            if (units.TryGetUnitForMember(index, out LoopUnit unit))
                unit.TryGetMemberHiddenPartPids(index, out pids);
            int shown = ShowGhostPartsNoLongerMasked(state, pids);
            if (shown > 0)
                ParsekLog.VerboseRateLimited("Engine", "loop-part-unmask-" + index.ToString(CultureInfo.InvariantCulture),
                    $"Ghost #{index} \"{state.vesselName}\" loop part mask changed: shows " +
                    $"{shown.ToString(CultureInfo.InvariantCulture)} part(s) again",
                    5.0);
            if (pids == null)
                return;
            int hidden = HideGhostParts(state, pids);
            if (hidden > 0)
                ParsekLog.VerboseRateLimited("Engine", "loop-part-mask-" + index.ToString(CultureInfo.InvariantCulture),
                    $"Ghost #{index} \"{state.vesselName}\" loop part mask: hid {hidden.ToString(CultureInfo.InvariantCulture)} " +
                    $"of {pids.Count.ToString(CultureInfo.InvariantCulture)} station part(s) (route middle stop draws the transporter only)",
                    5.0);
        }

        /// <summary>
        /// Hides each listed part of the ghost (and silences its audio) that is still active.
        /// Returns how many were hidden this call. Used for a loop unit's member part mask, whose
        /// parts it remembers in <see cref="GhostPlaybackState.loopPartMaskHiddenPids"/>.
        /// </summary>
        internal static int HideGhostParts(GhostPlaybackState state, HashSet<uint> persistentIds)
        {
            if (state?.ghost == null || persistentIds == null)
                return 0;
            int hidden = 0;
            foreach (uint pid in persistentIds)
            {
                Transform t = GhostVisualBuilder.FindGhostPartTransform(state.ghost, pid);
                if (t == null || !t.gameObject.activeSelf)
                    continue;
                SetGhostPartActive(state, pid, false);
                if (state.loopPartMaskHiddenPids == null)
                    state.loopPartMaskHiddenPids = new HashSet<uint>();
                state.loopPartMaskHiddenPids.Add(pid);
                hidden++;
            }
            return hidden;
        }

        /// <summary>
        /// Takes every part but those of <paramref name="keep"/> off the ghost for good, as its own part events do.
        /// Returns how many were still on it.
        /// </summary>
        internal static int TakeOffPartsExcept(GhostPlaybackState state, HashSet<uint> keep)
        {
            List<uint> off = TakePartsExcept(state, keep);
            for (int i = 0; i < off.Count; i++)
                SetGhostPartActive(state, off[i], false);
            return off.Count;
        }

        /// <summary>The part of <see cref="TakeOffPartsExcept"/> with no Unity call.</summary>
        internal static List<uint> TakePartsExcept(GhostPlaybackState state, HashSet<uint> keep)
        {
            var off = new List<uint>();
            if (state?.logicalPartIds == null)
                return off;
            foreach (uint pid in state.logicalPartIds)
                if (keep == null || !keep.Contains(pid))
                    off.Add(pid);
            state.logicalPartIds.ExceptWith(off);
            return off;
        }

        /// <summary>
        /// Shows the parts an earlier loop part mask hid that <paramref name="mask"/> (null: none)
        /// does not name. Returns how many were shown.
        /// </summary>
        internal static int ShowGhostPartsNoLongerMasked(GhostPlaybackState state, HashSet<uint> mask)
        {
            List<uint> show = TakePartsNoLongerMasked(state, mask);
            if (show == null)
                return 0;
            for (int i = 0; i < show.Count; i++)
                SetGhostPartActive(state, show[i], true);
            return show.Count;
        }

        /// <summary>
        /// Takes the parts <paramref name="mask"/> no longer names out of the state's mask-hidden
        /// set and returns those to show; null when there are none. A part that a decouple,
        /// destroy or removal event took off the ghost while it was masked is no longer in
        /// <see cref="GhostPlaybackState.logicalPartIds"/> and stays hidden. No Unity call.
        /// </summary>
        internal static List<uint> TakePartsNoLongerMasked(GhostPlaybackState state, HashSet<uint> mask)
        {
            HashSet<uint> hidden = state?.loopPartMaskHiddenPids;
            if (hidden == null)
                return null;
            List<uint> released = null;
            foreach (uint pid in hidden)
            {
                if (mask != null && mask.Contains(pid))
                    continue;
                if (released == null)
                    released = new List<uint>();
                released.Add(pid);
            }
            if (released == null)
                return null;
            hidden.ExceptWith(released);
            if (hidden.Count == 0)
                state.loopPartMaskHiddenPids = null;
            HashSet<uint> present = state.logicalPartIds;
            released.RemoveAll(pid => present == null || !present.Contains(pid));
            return released.Count > 0 ? released : null;
        }

        internal static void SetGhostPartActive(GameObject ghost, uint persistentId, bool active)
        {
            if (ghost == null) return;
            var t = GhostVisualBuilder.FindGhostPartTransform(ghost, persistentId);
            if (t != null) t.gameObject.SetActive(active);
        }

        internal static void SetGhostPartActive(GhostPlaybackState state, uint persistentId, bool active)
        {
            if (state == null)
                return;

            SetGhostPartActive(state.ghost, persistentId, active);

            if (state.audioInfos == null)
                return;

            var restores = active ? new List<(int moduleIndex, float power)>() : null;
            foreach (var info in state.audioInfos.Values)
            {
                if (info == null || info.partPersistentId != persistentId || info.audioSource == null)
                    continue;

                if (!active && info.audioSource.isPlaying)
                    StopLoopedGhostAudio(info, "part-inactive");

                info.audioSource.gameObject.SetActive(active);

                if (active && info.currentPower > 0f)
                    restores.Add((info.moduleIndex, info.currentPower));
            }

            if (restores == null)
                return;

            bool audioPowerTouched = false;
            for (int i = 0; i < restores.Count; i++)
            {
                if (SetEngineAudio(state, new PartEvent
                    {
                        partPersistentId = persistentId,
                        moduleIndex = restores[i].moduleIndex
                    }, restores[i].power, enforcePlaybackCap: false))
                    audioPowerTouched = true;
            }
            if (audioPowerTouched)
                EnforceLoopedAudioPlaybackCapWithTestingOverride(state);
        }

        internal static void InitializeInventoryPlacementVisibility(
            IPlaybackTrajectory rec, GhostPlaybackState state)
        {
            if (rec == null || rec.PartEvents == null || rec.PartEvents.Count == 0) return;
            if (state == null || state.ghost == null) return;

            // If a part's first placement-related event is "placed", start hidden so it
            // visibly appears only when the event fires.
            var initialized = new HashSet<uint>();
            int hidden = 0;
            for (int i = 0; i < rec.PartEvents.Count; i++)
            {
                var evt = rec.PartEvents[i];
                if (initialized.Contains(evt.partPersistentId)) continue;

                if (evt.eventType == PartEventType.InventoryPartPlaced)
                {
                    SetGhostPartActive(state, evt.partPersistentId, false);
                    initialized.Add(evt.partPersistentId);
                    hidden++;
                }
                else if (evt.eventType == PartEventType.InventoryPartRemoved)
                {
                    SetGhostPartActive(state, evt.partPersistentId, true);
                    initialized.Add(evt.partPersistentId);
                }
            }
        }

        /// <summary>
        /// Initializes flag ghost visibility — all flags start hidden and appear when their event fires.
        /// </summary>
        internal static void InitializeFlagVisibility(IPlaybackTrajectory rec, GhostPlaybackState state)
        {
            if (rec == null || rec.FlagEvents == null || rec.FlagEvents.Count == 0) return;
            if (state == null) return;
            state.flagEventIndex = 0;
        }

        /// <summary>
        /// Spawns flag vessels when their UT is reached. Flags are permanent world objects —
        /// they are never destroyed by Parsek. Duplicate check prevents re-spawning on loop wrap.
        /// The FlagEvent in the recording tracks which flag was planted (name, position, texture, plaque).
        /// </summary>
        internal static void ApplyFlagEvents(GhostPlaybackState state, IPlaybackTrajectory rec, double currentUT)
        {
            if (rec == null) return;

            // Recorded pick-ups first: a flag taken down by the time of this walk is never
            // planted by it (its tombstone blocks the plant below), so a catch-up walk past
            // both does not plant a flag only to take it down again.
            ApplyFlagPickUps(rec, currentUT);

            if (rec.FlagEvents == null || rec.FlagEvents.Count == 0) return;

            if (state != null)
            {
                // Fast path: cursor-driven walk advances the per-state index monotonically.
                while (state.flagEventIndex < rec.FlagEvents.Count)
                {
                    var evt = rec.FlagEvents[state.flagEventIndex];
                    if (evt.ut > currentUT) break;

                    TrySpawnFlagVessel(evt);
                    state.flagEventIndex++;
                }
                return;
            }

            // Bug #414: state-less fallback. Reached when the caller cannot yet produce a
            // GhostPlaybackState (e.g. first-spawn visual build is throttled for a frame) but
            // we still want flag vessels — which are independent permanent world objects — to
            // be placed on schedule. `FlagExistsAtPosition` dedups, so a follow-up state-aware
            // walk starting from `flagEventIndex = 0` on the next frame is cheap and correct.
            SpawnFlagVesselsUpToUT(rec, currentUT);
        }

        /// <summary>
        /// Replays all flag events whose UT is in the past for callers that do not carry
        /// a per-recording flag cursor (for example deferred spawn flushes at warp end).
        /// Returns how many flag events were eligible at the requested UT, and how many
        /// actually spawned new flag vessels after dedup, were already present, or failed.
        /// <paramref name="settledFlagMatch"/> widens the world dedup to
        /// <see cref="RemovedReplayFlags.MatchToleranceMeters"/> for a flag of the same name
        /// (<see cref="IsStandingFlagOfEvent"/>): a walk that runs at every scene load
        /// (<see cref="ReplayedFlagCatchUp"/>) must not plant again next to a flag that toppled
        /// or that stock lifted off a craft since it was planted.
        /// </summary>
        internal static (int eligibleCount, int spawnedCount, int alreadyPresentCount, int failedCount,
            int removedByPlayerCount)
            SpawnFlagVesselsUpToUT(
            IPlaybackTrajectory rec, double currentUT, bool settledFlagMatch = false)
        {
            if (rec == null)
                return (0, 0, 0, 0, 0);
            ApplyFlagPickUps(rec, currentUT);
            if (rec.FlagEvents == null || rec.FlagEvents.Count == 0)
                return (0, 0, 0, 0, 0);

            int eligibleCount = 0;
            int spawnedCount = 0;
            int alreadyPresentCount = 0;
            int failedCount = 0;
            int removedByPlayerCount = 0;
            for (int i = 0; i < rec.FlagEvents.Count; i++)
            {
                var evt = rec.FlagEvents[i];
                if (evt.ut > currentUT)
                    break;

                eligibleCount++;
                switch (TrySpawnFlagVessel(evt, settledFlagMatch))
                {
                    case FlagReplayOutcome.Spawned:
                        spawnedCount++;
                        break;
                    case FlagReplayOutcome.AlreadyPresent:
                        alreadyPresentCount++;
                        break;
                    case FlagReplayOutcome.RemovedByPlayer:
                        removedByPlayerCount++;
                        break;
                    default:
                        failedCount++;
                        break;
                }
            }

            return (eligibleCount, spawnedCount, alreadyPresentCount, failedCount, removedByPlayerCount);
        }

        /// <summary>
        /// Pure: the UT a ghost's flag walk runs to when its timeline completes. Every flag plant
        /// and recorded pick-up the recording holds is history once its replay is over, so this is
        /// the later of the clock and the recording's last flag event. A pick-up made in the frame
        /// before an EVA kerbal boards lands after the last trajectory sample (the recording's end),
        /// and a walk bounded by the clock at the end frame would skip it for good.
        /// </summary>
        internal static double ResolveTimelineEndFlagWalkUT(IPlaybackTrajectory rec, double currentUT)
        {
            double ut = currentUT;
            if (rec == null)
                return ut;
            List<FlagEvent> flags = rec.FlagEvents;
            if (flags != null)
            {
                for (int i = 0; i < flags.Count; i++)
                {
                    if (flags[i].ut > ut)
                        ut = flags[i].ut;
                }
            }
            List<SegmentEvent> segs = (rec as Recording)?.SegmentEvents;
            if (segs != null)
            {
                for (int i = 0; i < segs.Count; i++)
                {
                    if (segs[i].type == SegmentEventType.FlagPickedUp && segs[i].ut > ut)
                        ut = segs[i].ut;
                }
            }
            return ut;
        }

        /// <summary>
        /// Runs the flag walk at a ghost's timeline end (see
        /// <see cref="ResolveTimelineEndFlagWalkUT"/>). Logs when the walk reaches past the clock.
        /// </summary>
        internal static void ApplyFlagEventsAtTimelineEnd(GhostPlaybackState state, IPlaybackTrajectory rec,
            double currentUT, string host)
        {
            if (rec == null)
                return;
            double walkUT = ResolveTimelineEndFlagWalkUT(rec, currentUT);
            if (walkUT > currentUT)
            {
                ParsekLog.Verbose(RemovedReplayFlags.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Flag events at timeline end: rec={0} host={1} walkUT={2} currentUT={3} endUT={4}",
                    rec.RecordingId ?? "(none)", host ?? "?",
                    walkUT.ToString("R", CultureInfo.InvariantCulture),
                    currentUT.ToString("R", CultureInfo.InvariantCulture),
                    rec.EndUT.ToString("R", CultureInfo.InvariantCulture)));
            }
            ApplyFlagEvents(state, rec, walkUT);
        }

        internal static void SetBodyRadiusOverrideForTesting(Func<string, double> lookup)
        {
            bodyRadiusOverrideForTesting = lookup;
        }

        internal static void SetRemoveStandingFlagOverrideForTesting(Func<RemovedReplayFlags.Tombstone, int> remover)
        {
            removeStandingFlagOverrideForTesting = remover;
        }

        /// <summary>
        /// Replays the recorded flag pick-ups (<see cref="SegmentEventType.FlagPickedUp"/>) whose
        /// UT has been reached: each leaves a tombstone at its own UT (so no plant of that flag
        /// runs again) and takes down a flag standing there. A pick-up already in the tombstones
        /// (applied before, or the live pick-up itself) does nothing, so loop cycles and repeated
        /// walks are free of side effects. Returns how many were applied by this call.
        /// </summary>
        internal static int ApplyFlagPickUps(IPlaybackTrajectory rec, double currentUT)
        {
            List<SegmentEvent> segs = (rec as Recording)?.SegmentEvents;
            if (segs == null || segs.Count == 0)
                return 0;

            int applied = 0;
            for (int i = 0; i < segs.Count; i++)
            {
                SegmentEvent se = segs[i];
                if (se.type != SegmentEventType.FlagPickedUp || se.ut > currentUT)
                    continue;
                if (!FlagPickUp.TryParseDetails(se.details, out string body, out double lat, out double lon,
                        out double alt, out string name))
                {
                    ParsekLog.VerboseRateLimited(RemovedReplayFlags.Tag, "pickup-unreadable-" + i,
                        $"Flag pick-up not replayed: unreadable details '{se.details ?? "(null)"}'");
                    continue;
                }
                double radius = ResolveBodyRadius(body);
                if (double.IsNaN(radius) || radius <= 0.0)
                {
                    ParsekLog.VerboseRateLimited(RemovedReplayFlags.Tag, "pickup-no-body-" + body,
                        $"Flag pick-up not replayed: body '{body}' not found");
                    continue;
                }

                var t = new RemovedReplayFlags.Tombstone
                {
                    BodyName = body,
                    BodyRadius = radius,
                    Latitude = lat,
                    Longitude = lon,
                    Altitude = alt,
                    RemovedUT = se.ut,
                    FlagName = name,
                    Source = "replayed-pickup",
                };
                if (RemovedReplayFlags.IsAlreadyRecorded(t))
                    continue;

                RemovedReplayFlags.RecordRemoval(t);
                int removed;
                using (RemovedReplayFlags.BeginParsekRemoval())
                {
                    removed = removeStandingFlagOverrideForTesting != null
                        ? removeStandingFlagOverrideForTesting(t)
                        : RemoveStandingFlagsLive(t);
                }
                applied++;
                ParsekLog.Info(RemovedReplayFlags.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Flag pick-up replayed: '{0}' on {1} ut={2} rec={3} took down {4} standing flag(s)",
                    name ?? "", body, se.ut.ToString("R", CultureInfo.InvariantCulture),
                    rec.RecordingId ?? "(none)", removed));
            }
            return applied;
        }

        /// <summary>NaN for a body this install does not have.</summary>
        internal static double ResolveBodyRadius(string bodyName)
        {
            if (bodyRadiusOverrideForTesting != null)
                return bodyRadiusOverrideForTesting(bodyName);
            return ResolveBodyRadiusLive(bodyName);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ResolveBodyRadiusLive(string bodyName)
        {
            CelestialBody body = FlightGlobals.Bodies?.Find(b => b.name == bodyName);
            return body != null ? body.Radius : double.NaN;
        }

        /// <summary>
        /// Takes down every real flag vessel standing where <paramref name="t"/> says (same body,
        /// within <see cref="RemovedReplayFlags.MatchToleranceMeters"/>), loaded or not, and drops
        /// its flight-state entry so the next save does not carry it. Ghost map vessels are skipped.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int RemoveStandingFlagsLive(RemovedReplayFlags.Tombstone t)
        {
            if (FlightGlobals.Vessels == null)
                return 0;
            var targets = new List<Vessel>();
            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.vesselType != VesselType.Flag) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                if (v.mainBody == null || v.mainBody.name != t.BodyName) continue;
                double d = RemovedReplayFlags.SurfaceDistanceMeters(
                    t.Latitude, t.Longitude, t.Altitude, v.latitude, v.longitude, v.altitude, t.BodyRadius);
                if (d <= RemovedReplayFlags.MatchToleranceMeters)
                    targets.Add(v);
            }

            int removed = 0;
            for (int i = 0; i < targets.Count; i++)
            {
                Vessel v = targets[i];
                uint pid = v.persistentId;
                Guid id = v.id;
                ProtoVessel proto = v.protoVessel;
                try
                {
                    v.Die();
                    var protos = HighLogic.CurrentGame?.flightState?.protoVessels;
                    LiveClaimedVesselRemovalTarget.RemoveFlightStateEntries(protos, proto, pid, id);
                    removed++;
                }
                catch (Exception ex)
                {
                    ParsekLog.Warn(RemovedReplayFlags.Tag,
                        $"Flag pick-up replay: taking down '{v.vesselName}' pid={pid} threw {ex.GetType().Name}: {ex.Message}");
                }
            }
            return removed;
        }

        private enum FlagReplayOutcome
        {
            Spawned,
            AlreadyPresent,
            /// <summary>The player removed this flag after it was planted (<see cref="RemovedReplayFlags"/>).</summary>
            RemovedByPlayer,
            Failed
        }

        private static FlagReplayOutcome TrySpawnFlagVessel(FlagEvent evt, bool settledFlagMatch = false)
        {
            // A flag is planted once, at its moment; once the player removed it, no later walk
            // over the event (a loop cycle, an overlap ghost, a fresh playback state after a
            // scene change, a deferred flush) plants it again. Checked before the world scan:
            // it is pure and the common blocked case then costs no vessel walk.
            int blocking = RemovedReplayFlags.FindBlocking(evt);
            if (blocking >= 0)
            {
                ParsekLog.VerboseRateLimited(RemovedReplayFlags.Tag,
                    "replant-skipped-" + (evt.bodyName ?? "") + "-" + (evt.flagSiteName ?? ""),
                    string.Format(CultureInfo.InvariantCulture,
                        "Flag replay skipped: '{0}' on {1} (event ut={2}) was removed by the player at ut={3}",
                        evt.flagSiteName ?? "", evt.bodyName ?? "?",
                        evt.ut.ToString("R", CultureInfo.InvariantCulture),
                        RemovedReplayFlags.Tombstones[blocking].RemovedUT.ToString("R", CultureInfo.InvariantCulture)));
                return FlagReplayOutcome.RemovedByPlayer;
            }

            if (FlagExistsAtPosition(evt, settledFlagMatch))
                return FlagReplayOutcome.AlreadyPresent;

            if (spawnFlagOverrideForTesting != null)
                return spawnFlagOverrideForTesting(evt)
                    ? FlagReplayOutcome.Spawned
                    : FlagReplayOutcome.Failed;

            return GhostVisualBuilder.SpawnFlagVessel(evt) != null
                ? FlagReplayOutcome.Spawned
                : FlagReplayOutcome.Failed;
        }

        /// <summary>Would the walk above plant this flag: none stands there and the player removed none?</summary>
        internal static readonly Func<FlagEvent, bool> ReplayWouldPlant =
            evt => RemovedReplayFlags.FindBlocking(evt) < 0 && !FlagExistsAtPosition(evt, false);

        /// <summary>
        /// Pure: is a standing flag of the given name, at the given squared distance from the event's
        /// spot, the flag the event plants? Within 1 m always; with <paramref name="settledFlagMatch"/>
        /// also within <see cref="RemovedReplayFlags.MatchToleranceMeters"/> when it carries the name
        /// the event plants it under.
        /// </summary>
        internal static bool IsStandingFlagOfEvent(
            double distanceSquaredMeters, string standingName, FlagEvent evt, bool settledFlagMatch)
        {
            if (distanceSquaredMeters < 1.0)
                return true;
            return settledFlagMatch
                && distanceSquaredMeters
                    <= RemovedReplayFlags.MatchToleranceMeters * RemovedReplayFlags.MatchToleranceMeters
                && string.Equals(standingName, GhostVisualBuilder.FlagVesselNameOf(evt), StringComparison.Ordinal);
        }

        /// <summary>
        /// Checks if a flag vessel already exists at the event position (<see cref="IsStandingFlagOfEvent"/>;
        /// prevents duplicates on loop).
        /// Uses world-space 3D distance rather than lat/lon to handle high-latitude and small-body cases correctly.
        /// </summary>
        private static bool FlagExistsAtPosition(FlagEvent evt, bool settledFlagMatch)
        {
            if (flagExistsOverrideForTesting != null)
                return flagExistsOverrideForTesting(evt);

            CelestialBody body = FlightGlobals.Bodies?.Find(b => b.name == evt.bodyName);
            if (body == null || FlightGlobals.Vessels == null) return false;

            Vector3d eventPos = body.GetWorldSurfacePosition(evt.latitude, evt.longitude, evt.altitude);

            for (int i = 0; i < FlightGlobals.Vessels.Count; i++)
            {
                Vessel v = FlightGlobals.Vessels[i];
                if (v == null || v.vesselType != VesselType.Flag) continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId)) continue;
                if (v.mainBody != body) continue;

                Vector3d flagPos = body.GetWorldSurfacePosition(v.latitude, v.longitude, v.altitude);
                double dx = flagPos.x - eventPos.x;
                double dy = flagPos.y - eventPos.y;
                double dz = flagPos.z - eventPos.z;
                if (IsStandingFlagOfEvent(dx * dx + dy * dy + dz * dz, v.vesselName, evt, settledFlagMatch))
                    return true;
            }
            return false;
        }

        internal static void HidePartSubtree(GameObject ghost, uint rootPid, Dictionary<uint, List<uint>> tree)
        {
            int hidden = 0;
            int notFound = 0;
            var stack = new Stack<uint>();
            stack.Push(rootPid);
            while (stack.Count > 0)
            {
                uint pid = stack.Pop();
                var t = GhostVisualBuilder.FindGhostPartTransform(ghost, pid);
                if (t != null)
                {
                    t.gameObject.SetActive(false);
                    hidden++;
                }
                else
                    notFound++;
                List<uint> children;
                if (tree.TryGetValue(pid, out children))
                    for (int c = 0; c < children.Count; c++)
                        stack.Push(children[c]);
            }
        }

        /// <summary>
        /// Recalculate cameraPivot position after a visibility change (decouple/destroy).
        /// Sets localPosition to midpoint of remaining active parts' bounding extent.
        /// </summary>
        internal static void RecalculateCameraPivot(GhostPlaybackState state)
        {
            if (state.ghost == null || state.cameraPivot == null) return;
            int count = GhostHullCentre.Measure(state.ghost.transform, out Vector3 middle, out Vector3 hullCentre);
            state.cameraPivotCentre = middle;
            state.hullCentre = hullCentre;
            // The watch camera eases the pivot of the ghost on screen to it (WatchPivotEase).
            state.cameraPivot.localPosition = state.cameraPivotCentre;
            ParsekLog.VerboseRateLimited("CameraFollow", $"pivot-{state.ghost.name}",
                $"Camera pivot recalculated: localPos=({state.cameraPivot.localPosition.x:F2},{state.cameraPivot.localPosition.y:F2},{state.cameraPivot.localPosition.z:F2})" +
                $" activeParts={count}", 1.0);
        }

        #endregion

        #region Canopy Management

        /// <summary>
        /// Applies a ParachuteDeployed event: sets the real canopy to deployed pose if available,
        /// otherwise creates a fake canopy sphere as fallback. Hides the cap in both cases.
        /// </summary>
        /// <summary>
        /// P8 step 1: this family has a FALLBACK rather than a skip - a pack whose ghost
        /// carries no canopy transform gets a fabricated sphere canopy - so the only
        /// non-applied outcome is "neither the real canopy nor the fake one resolved".
        /// </summary>
        private static GhostPartEventOutcome ApplyParachuteDeployedEvent(
            GhostPlaybackState state, GameObject ghost, uint partPersistentId,
            double eventUT = double.NaN, int moduleIndex = 0)
        {
            bool usedRealCanopy = false;

            if (state.parachuteInfos != null)
            {
                ParachuteGhostInfo info;
                if (TryGetParachuteInfo(state.parachuteInfos, partPersistentId, moduleIndex, out info)
                    && info != null && info.canopyTransform != null)
                {
                    if (info.isRealChute)
                        BeginRealChuteDeployedGrowth(state, info, eventUT);
                    // Stock plays the full clip from the event at deploymentSpeed (see the semi
                    // applier); a baseline or a start seed shows the open canopy.
                    else if (TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, eventUT))
                        AdvanceCanopyGrowth(info, eventUT);
                    else
                        WriteCanopyStageEndPose(info, CanopyPoseStage.Deployed);
                    info.shownStage = CanopyPoseStage.Deployed;
                    BeginCanopyAim(state, info, CanopyPoseStage.Deployed);
                    if (TryResolveParachuteCanopyActive(PartEventType.ParachuteDeployed, out bool deployedCanopyActive))
                        SetGhostCanopyActive(info, deployedCanopyActive, "deployed");
                    if (info.capTransform != null)
                        info.capTransform.gameObject.SetActive(false);
                    usedRealCanopy = true;
                }
            }

            // A RealChute part whose ghost lacks this one canopy draws nothing for it: its other
            // canopies are real, and a fabricated sphere would sit over them.
            if (!usedRealCanopy && GhostHasRealChuteCanopies(state, partPersistentId))
                return GhostPartEventOutcome.NoInfoForPart;

            if (!usedRealCanopy)
            {
                var canopy = GhostVisualBuilder.CreateFakeCanopy(ghost, partPersistentId);
                if (canopy != null)
                {
                    TrackFakeCanopy(state, partPersistentId, canopy);
                    return GhostPartEventOutcome.Applied;
                }
                return GhostPartEventOutcome.NoResolvedVisual;
            }

            return GhostPartEventOutcome.Applied;
        }

        /// <summary>
        /// A RealChute deploy event: the plan of <see cref="ResolveRealChuteDeployPlan"/> armed
        /// on the canopy (the pre clip first from packed, the full clip after a pre clip still
        /// playing, else the full clip from the event; a seed or baseline shows the open canopy).
        /// </summary>
        private static void BeginRealChuteDeployedGrowth(GhostPlaybackState state, ParachuteGhostInfo info, double eventUT)
        {
            double floor = state != null ? state.parachuteGrowthFloorUT : double.NaN;
            bool growFromEvent = ShouldGrowCanopyFromEvent(eventUT, floor);
            bool semiUsable = info.semiDeployedSampled && IsUsableGrowthCurve(info.semiGrowth);
            float semiSeconds = semiUsable ? info.semiGrowth.durationSeconds : float.NaN;
            RealChuteDeployPlan plan = ResolveRealChuteDeployPlan(info.shownStage, growFromEvent, semiUsable,
                info.growthStage, info.growthStartUT, semiSeconds, eventUT, out double deployedStartUT);
            switch (plan)
            {
                case RealChuteDeployPlan.SemiThenDeployed:
                    if (TryBeginCanopyGrowth(state, info, CanopyPoseStage.SemiDeployed, eventUT))
                    {
                        info.chainedDeployedStartUT = deployedStartUT;
                        AdvanceCanopyGrowth(info, eventUT);
                    }
                    else
                        WriteCanopyStageEndPose(info, CanopyPoseStage.Deployed);
                    break;
                case RealChuteDeployPlan.ChainAfterSemi:
                    info.chainedDeployedStartUT = deployedStartUT;
                    AdvanceCanopyGrowth(info, eventUT);
                    break;
                default:
                    if (TryBeginCanopyGrowth(state, info, CanopyPoseStage.Deployed, eventUT))
                        AdvanceCanopyGrowth(info, eventUT);
                    else
                        WriteCanopyStageEndPose(info, CanopyPoseStage.Deployed);
                    break;
            }
            ParsekLog.VerboseRateLimited("GhostVisual",
                "realchute-deploy-" + info.partPersistentId.ToString(CultureInfo.InvariantCulture) + "-" +
                info.canopyIndex.ToString(CultureInfo.InvariantCulture),
                $"RealChute canopy deploy: pid={info.partPersistentId.ToString(CultureInfo.InvariantCulture)} " +
                $"canopy={info.canopyIndex.ToString(CultureInfo.InvariantCulture)} plan={plan} " +
                $"eventUT={eventUT.ToString("0.###", CultureInfo.InvariantCulture)} " +
                $"fullClipUT={deployedStartUT.ToString("0.###", CultureInfo.InvariantCulture)} " +
                $"vessel='{state?.vesselName ?? "unknown"}'", 5.0);
        }

        /// <summary>Whether the ghost carries any RealChute canopy of this part.</summary>
        internal static bool GhostHasRealChuteCanopies(GhostPlaybackState state, uint partPersistentId)
        {
            if (state?.parachuteInfos == null) return false;
            foreach (var kvp in state.parachuteInfos)
            {
                ParachuteGhostInfo info = kvp.Value;
                if (info != null && info.isRealChute && info.partPersistentId == partPersistentId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Picks a canopy bone's local pose for a stage. False when the stage was not sampled
        /// for this bone (the semi-deployed clip was missing), so the caller leaves the bone.
        /// </summary>
        internal static bool TrySelectCanopyBonePose(
            CanopyBonePose bone, CanopyPoseStage stage,
            out Vector3 pos, out Quaternion rot, out Vector3 scale)
        {
            pos = Vector3.zero;
            rot = Quaternion.identity;
            scale = Vector3.one;
            if (bone == null)
                return false;
            switch (stage)
            {
                case CanopyPoseStage.Stowed:
                    pos = bone.stowedPos; rot = bone.stowedRot; scale = bone.stowedScale;
                    return true;
                case CanopyPoseStage.SemiDeployed:
                    if (!bone.semiDeployedSampled)
                        return false;
                    pos = bone.semiPos; rot = bone.semiRot; scale = bone.semiScale;
                    return true;
                case CanopyPoseStage.Deployed:
                    pos = bone.deployedPos; rot = bone.deployedRot; scale = bone.deployedScale;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Poses the animated bones under a rigged canopy (see ParachuteGhostInfo.canopyBones)
        /// for a stage. No-op for canopies without sampled bones.
        /// </summary>
        internal static void ApplyCanopyBonePoses(ParachuteGhostInfo info, CanopyPoseStage stage)
        {
            if (info?.canopyBones == null)
                return;
            for (int i = 0; i < info.canopyBones.Count; i++)
            {
                CanopyBonePose bone = info.canopyBones[i];
                if (bone?.bone == null)
                    continue;
                if (!TrySelectCanopyBonePose(bone, stage, out Vector3 pos, out Quaternion rot, out Vector3 scale))
                    continue;
                bone.bone.localPosition = pos;
                bone.bone.localRotation = rot;
                bone.bone.localScale = scale;
            }
        }

        internal static void TrackFakeCanopy(GhostPlaybackState state, uint partPid, GameObject canopy)
        {
            if (state.fakeCanopies == null)
                state.fakeCanopies = new Dictionary<uint, GameObject>();
            // Destroy previous canopy for this part if one exists (prevents leak)
            GameObject existing;
            if (state.fakeCanopies.TryGetValue(partPid, out existing) && existing != null)
                UnityEngine.Object.Destroy(existing);
            state.fakeCanopies[partPid] = canopy;
        }

        internal static void DestroyFakeCanopy(GhostPlaybackState state, uint partPid)
        {
            if (state.fakeCanopies == null) return;
            GameObject canopy;
            if (state.fakeCanopies.TryGetValue(partPid, out canopy) && canopy != null)
                UnityEngine.Object.Destroy(canopy);
            state.fakeCanopies.Remove(partPid);
        }

        internal static void DestroyAllFakeCanopies(GhostPlaybackState state)
        {
            if (state.fakeCanopies == null) return;
            foreach (var kv in state.fakeCanopies)
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            state.fakeCanopies = null;
        }

        #endregion
    }
}
