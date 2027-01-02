using System;
using System.Collections.Generic;
using System.Globalization;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    internal partial class BackgroundRecorder
    {
        #region Part Event Polling

        /// <summary>
        /// The background sink for <see cref="PartStatePoller"/>: events land in the polled
        /// vessel's tree recording, lines on the <c>BgRecorder</c> tag naming the bg vessel.
        /// One instance is re-bound to the vessel at each Check*State call.
        /// </summary>
        private sealed class BackgroundPartPollSink : PartPollSink
        {
            internal BackgroundVesselState State;
            internal Recording TreeRec;

            internal override string Tag => "BgRecorder";
            internal override List<PartEvent> Events => TreeRec.PartEvents;
            internal override PartStateFlickerGate Flicker => State.partStateFlicker;
            internal override Dictionary<uint, int> KerbalHelmets => State.kerbalHelmets;
            internal override string EventSuffix() => $" (bg vessel {State.vesselPid})";
            internal override string DeployableBrokenSuffix(ModuleDeployablePart.DeployState ds) =>
                $" (bg vessel {State.vesselPid}, deployable-broken edge)";
            internal override string DeployableNoPoseRateKey() =>
                $"deployable-no-pose-animation-{State.vesselPid}";
            internal override string DeployableNoPoseNote() =>
                $"(deployable-no-pose-animation gate, bg vessel {State.vesselPid})";
            internal override string LabelSuffix(string label) => $" ({label}, bg vessel {State.vesselPid})";
            internal override string VesselFirstLabelSuffix(string label) => $" (bg vessel {State.vesselPid}, {label})";
            internal override string ConverterDepartureContext(Vessel v) =>
                $"bg vessel pid={State.vesselPid} rec={State.recordingId}";
            internal override string ClassificationMissDetail(PartModule module) => "";
            internal override string AnimateGenericMissDetail(ModuleAnimateGeneric module) => "";
            internal override string AnimateHeatEventSuffix(float normalizedHeat, string sourceField) =>
                $" (animate-heat, bg vessel {State.vesselPid})";
        }

        private readonly BackgroundPartPollSink pollSink = new BackgroundPartPollSink();
        private Func<uint, bool> isShipRecorded;

        private PartPollSink BindPollSink(BackgroundVesselState state, Recording treeRec)
        {
            pollSink.State = state;
            pollSink.TreeRec = treeRec;
            return pollSink;
        }

        /// <summary>
        /// Background mirror of <c>FlightRecorder.ShouldPollCachedModule</c> (M5). Returns true when
        /// a cached engine / RCS / robotic entry is still on the BG vessel being polled; logs once
        /// per key when it is not. The identity comparison is the same live-object one the
        /// foreground uses — see <see cref="FlightRecorder.DecideCachedModulePoll(bool,bool,bool,bool)"/>.
        /// </summary>
        private static bool ShouldPollCachedBackgroundModule(
            Part part, PartModule module, Vessel v, BackgroundVesselState state,
            ulong key, string family)
        {
            var decision = FlightRecorder.DecideCachedModulePoll(part, module, v);
            if (decision == FlightRecorder.CachedModulePollDecision.Poll)
                return true;

            if (decision == FlightRecorder.CachedModulePollDecision.SkipForeignVessel
                && state != null && state.loggedForeignCachedModuleKeys.Add(key))
            {
                uint pid; int midx;
                FlightRecorder.DecodeEngineKey(key, out pid, out midx);
                ParsekLog.Info("BgRecorder",
                    $"Cached {family} module dropped from poll: pid={pid} midx={midx} " +
                    $"'{part?.partInfo?.name ?? "unknown"}' is no longer on bg vessel {state.vesselPid} " +
                    $"— events for it would have landed in rec={state.recordingId}");
            }

            return false;
        }

        /// <summary>
        /// Polls all part event types for a background vessel in loaded/physics mode.
        /// Sixteen of the Check*State wrappers below run the same loop as FlightRecorder's
        /// through <see cref="PartStatePoller"/>; engine, RCS, robotic and EVA keep a
        /// background loop of their own because the two recorders poll them differently.
        ///
        /// Part Event Coverage Audit (BackgroundRecorder vs FlightRecorder):
        ///
        ///   POLLED (per-physics-frame, in PollPartEvents):
        ///     [x] CheckParachuteState        - ParachuteDeployed / ParachuteCut / ParachuteSemiDeployed / ParachuteRepacked
        ///     [x] CheckJettisonState          - ShroudJettisoned
        ///     [x] CheckEngineState            - EngineIgnited / EngineShutdown / EngineThrottle
        ///     [x] CheckRcsState               - RCSActivated / RCSStopped / RCSThrottle
        ///     [x] CheckDeployableState        - DeployableExtended / DeployableRetracted / DeployableBroken
        ///     [x] CheckLadderState            - DeployableExtended / DeployableRetracted (ladders)
        ///     [x] CheckAnimationGroupState    - DeployableExtended / DeployableRetracted (anim groups)
        ///     [x] CheckAeroSurfaceState       - DeployableExtended / DeployableRetracted (aero surfaces)
        ///     [x] CheckControlSurfaceState    - DeployableExtended / DeployableRetracted (control surfaces)
        ///     [x] CheckRobotArmScannerState   - DeployableExtended / DeployableRetracted (robot arms)
        ///     [x] CheckAnimateHeatState       - ThermalAnimationHot / ThermalAnimationMedium / ThermalAnimationCold
        ///     [x] CheckAnimateGenericState    - DeployableExtended / DeployableRetracted (generic animations)
        ///     [x] CheckLightState             - LightOn / LightOff / LightBlinkEnabled / LightBlinkDisabled / LightBlinkRate / KerbalHelmetSet
        ///     [x] CheckGearState              - GearDeployed / GearRetracted
        ///     [x] CheckCargoBayState          - CargoBayOpened / CargoBayClosed
        ///     [x] CheckFairingState           - FairingJettisoned
        ///     [x] CheckRoboticState           - RoboticMotionStarted / RoboticPositionSample / RoboticMotionStopped
        ///                                       (wheel MOTOR spin excluded — derived from ground speed at playback)
        ///     [x] CheckJointTurnState         - the same three events, for docked parts that turn (JointTurn)
        ///     [x] CheckConverterState         - ConverterActivated / ConverterDeactivated / ConvertersChanged
        ///     [x] CheckWheelDamageState       - WheelBroken / WheelRepaired
        ///     [x] CheckModPartModuleState     - the modules of ModPartModuleTable: DeployableExtended / DeployableRetracted,
        ///                                       DeployableBroken, ShroudJettisoned, LightOn / LightOff, ThermalAnimation*,
        ///                                       ModuleSpinStarted / Stopped, ModuleClipPlayed,
        ///                                       ModulePoseSet
        ///     [x] CableRecorder.Poll          - CableHeld / CableReleased (segment events, mod lines and cables)
        ///     [x] CheckEvaState               - EvaJetpackDeployed / EvaJetpackStowed / EvaRagdollStarted / EvaRagdollEnded /
        ///                                       EvaMotionChanged
        ///                                       (jetpack THRUST is flight-only by nature: a background
        ///                                        kerbal receives no input, so the edge never fires. That
        ///                                        is parity with reality, not a coverage gap.)
        ///
        ///     [x] PartPaintPoll               - PartRepainted
        ///     [x] DeployLimitPoll             - DeployLimitSet
        ///     [x] DrainValvePoll              - DrainValveOpened / DrainValveClosed
        ///
        ///   GAME-EVENT DRIVEN (via SubscribePartEvents):
        ///     [x] onPartDie                   - Destroyed / ParachuteDestroyed (OnBackgroundPartDie)
        ///     [x] onPartJointBreak            - Decoupled (OnBackgroundPartJointBreak)
        ///     [x] onStageSeparation           - the Decoupled event's fire state (OnBackgroundStageSeparation)
        ///
        ///   NOT APPLICABLE to background vessels (handled elsewhere):
        ///     [-] Docked / Undocked           - branch management in ParsekFlight
        ///     [-] InventoryPartPlaced/Removed  - EVA-only, active vessel only
        /// </summary>
        private void PollPartEvents(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            // Count delta before/after pattern: all CheckXState methods only
            // mutate treeRec.PartEvents (no Points/OrbitSegments/etc changes),
            // so a single post-polling dirty mark guarded on count-delta covers
            // all 20 child checks without 20 inline MarkFilesDirty calls.
            // If no events were emitted this poll, the mark is skipped — keeps
            // the frequent per-physics-frame poll cheap.
            int prePartEventCount = treeRec.PartEvents.Count;

            state.partStateFlicker.BeginPoll(v.packed);
            CheckParachuteState(v, state, treeRec, ut);
            CheckJettisonState(v, state, treeRec, ut);
            CheckEngineState(v, state, treeRec, ut);
            CheckRcsState(v, state, treeRec, ut);
            CheckDeployableState(v, state, treeRec, ut);
            CheckLadderState(v, state, treeRec, ut);
            CheckAnimationGroupState(v, state, treeRec, ut);
            CheckAeroSurfaceState(v, state, treeRec, ut);
            CheckControlSurfaceState(v, state, treeRec, ut);
            CheckRobotArmScannerState(v, state, treeRec, ut);
            CheckAnimateHeatState(v, state, treeRec, ut);
            CheckModPartModuleState(v, state, treeRec, ut);
            CheckDeployLimits(v, state, treeRec, ut);
            CheckAnimateGenericState(v, state, treeRec, ut);
            CheckLightState(v, state, treeRec, ut);
            CheckGearState(v, state, treeRec, ut);
            CheckCargoBayState(v, state, treeRec, ut);
            CheckFairingState(v, state, treeRec, ut);
            CheckRoboticState(v, state, treeRec, ut);
            CheckJointTurnState(v, state, treeRec, ut);
            CheckConverterState(v, state, treeRec, ut);
            CheckWheelDamageState(v, state, treeRec, ut);
            CheckEvaState(v, state, treeRec, ut);
            if (isShipRecorded == null) isShipRecorded = pid => tree != null && tree.IsRecordingShip(pid);
            bool cablesChanged = state.cableRecorder.Poll(v, isShipRecorded, treeRec.SegmentEvents, treeRec.SegmentEvents, ut, "BgRecorder");
            state.paintPoll.Poll(v, ut, treeRec, treeRec.PartEvents, "BgRecorder");
            CheckDrainValves(v, state, treeRec, ut);
            state.partStateFlicker.EndPoll(BindPollSink(state, treeRec));

            if (treeRec.PartEvents.Count > prePartEventCount || cablesChanged)
                treeRec.MarkFilesDirty();
        }

        /// <summary>The vessel leaves this recorder's polls: a state held while it swung is written
        /// as it now stands.</summary>
        private void FinishPartStateFlicker(BackgroundVesselState state, Recording treeRec)
        {
            if (state.partStateFlicker.Finish(BindPollSink(state, treeRec)) > 0)
                treeRec.MarkFilesDirty();
        }

        private void CheckDrainValves(Vessel v, BackgroundVesselState state, Recording treeRec, double ut)
            => state.drainValvePoll.Poll(v, ut, treeRec, treeRec.PartEvents, "BgRecorder");

        /// <summary>The same for a drain valve still open: it is closed at <paramref name="ut"/>.</summary>
        private void FinishDrainValves(BackgroundVesselState state, Recording treeRec, double ut)
        {
            if (!state.drainValvePoll.HasValves) return;
            if (state.drainValvePoll.Finish(FlightRecorder.FindVesselByPid(state.vesselPid), ut, treeRec,
                    treeRec.PartEvents, "BgRecorder") > 0)
                treeRec.MarkFilesDirty();
        }

        /// <summary>A save takes the recording while the vessel goes on being polled.</summary>
        private void SettlePartStateFlickerForSave(BackgroundVesselState state)
        {
            if (state.partStateFlicker.HoldingCount == 0 || IsBackgroundRecordingDestroyed(state.recordingId)
                || string.IsNullOrEmpty(state.recordingId) || tree.Recordings == null
                || !tree.Recordings.TryGetValue(state.recordingId, out Recording treeRec) || treeRec == null) return;
            if (state.partStateFlicker.SettleForSave(BindPollSink(state, treeRec)) > 0)
                treeRec.MarkFilesDirty();
        }

        private void CheckParachuteState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartPollSink sink = BindPollSink(state, treeRec);
            PartStatePoller.PollParachutes(v, state.parachuteStates, ut, sink);
            PartStatePoller.PollRealChuteCanopies(v, state.realChuteCanopyStates, ut, sink);
        }

        private void CheckJettisonState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollJettisons(v, state.jettisonedShrouds, state.jettisonNameRawCache,
                state.parsedJettisonNamesCache, ut, BindPollSink(state, treeRec));
        }

        private void CheckDeployableState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollDeployables(v, state.brokenDeployables, state.extendedDeployables,
                ut, BindPollSink(state, treeRec), state.cachedModPartModules);
        }

        /// <summary>Docked parts that turn against each other (<see cref="JointTurn"/>); their keys
        /// live in the servo containers, as in the flown recorder.</summary>
        private void CheckJointTurnState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            JointTurnPoll.Poll(v, state.jointTurns, state.activeRoboticKeys, state.lastRoboticPosition, ut,
                BindPollSink(state, treeRec));
        }

        /// <summary>
        /// S7 BG parity - and this is the case that MATTERS most for converters: a mining base you
        /// left behind keeps producing while you are elsewhere, and that is exactly when the base is
        /// a background vessel. Same Layer-1 transition, no window machinery (the harvest window is
        /// a flight-side resource-attribution device, unrelated to this visual).
        /// </summary>
        private void CheckConverterState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollConverters(v, state.activeConverterParts, state.runningConverters, ut, BindPollSink(state, treeRec));
        }

        /// <summary>
        /// Wheel damage BG parity. This is the path an EVA REPAIR takes: the engineer on EVA is
        /// the active vessel, so the rover whose wheel he fixes is a loaded background vessel and
        /// only this poll can see its <c>isDamaged</c> flag clear. Same Layer-1 transition as the
        /// flight poll.
        /// </summary>
        private void CheckWheelDamageState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollWheelDamage(v, state.damagedWheelParts, ut, BindPollSink(state, treeRec));
        }

        /// <summary>
        /// S4 BG parity for the two NON-momentary EVA signals. A background kerbal being knocked
        /// ragdoll is a real, visible case (a rover runs him over while you fly something else), and
        /// his jetpack pose persists across the span.
        ///
        /// THRUST is absent: JetpackIsThrusting is recomputed from fuel flow driven by player
        /// INPUT. A non-active kerbal receives none, and for the active one the post-switch watch
        /// still waits on, thrust is what promotes it to the active recorder, which polls the edge.
        /// </summary>
        private void CheckEvaState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            if (v == null || !v.isEVA || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var eva = p.FindModuleImplementing<KerbalEVA>();
                if (eva == null) continue;

                string partName = p.partInfo?.name ?? "unknown";

                var jetpackEvt = FlightRecorder.CheckEvaJetpackTransition(
                    p.persistentId, partName, eva.JetpackDeployed, state.jetpackDeployedParts, ut);
                if (jetpackEvt.HasValue)
                {
                    treeRec.PartEvents.Add(jetpackEvt.Value);
                    ParsekLog.Verbose("BgRecorder", $"Part event: {jetpackEvt.Value.eventType} '{partName}' " +
                        $"pid={p.persistentId} (bg vessel {state.vesselPid}, eva)");
                }

                var ragdollEvt = FlightRecorder.CheckEvaRagdollTransition(
                    p.persistentId, partName, eva.isRagdoll, state.ragdollParts, ut);
                if (ragdollEvt.HasValue)
                {
                    treeRec.PartEvents.Add(ragdollEvt.Value);
                    ParsekLog.Verbose("BgRecorder", $"Part event: {ragdollEvt.Value.eventType} '{partName}' " +
                        $"pid={p.persistentId} (bg vessel {state.vesselPid}, eva)");
                }

                EvaMotionPoll.Poll(eva, p.persistentId, partName, ut, state.evaMotionTracks, treeRec.PartEvents, "BgRecorder");
            }
        }

        private void CheckLightState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollLights(v, state.lightsOn, state.blinkingLights, state.lightBlinkRates,
                reusableEventBuffer, ut, BindPollSink(state, treeRec));
        }

        private void CheckGearState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollGear(v, state.deployedGear, ut, BindPollSink(state, treeRec));
        }

        private void CheckCargoBayState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollCargoBays(v, state.openCargoBays, state.loggedCargoBayDeployIndexIssues,
                state.loggedCargoBayAnimationIssues, state.loggedCargoBayClosedPositionIssues,
                ut, BindPollSink(state, treeRec), state.deployLimitPoll);
        }

        private void CheckFairingState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollFairings(v, state.deployedFairings, state.loggedFairingReadFailures,
                ut, BindPollSink(state, treeRec));
        }

        private void CheckEngineState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            if (state.cachedEngines == null) return;

            for (int i = 0; i < state.cachedEngines.Count; i++)
            {
                var (part, engine, moduleIndex) = state.cachedEngines[i];
                if (part == null || engine == null) continue;

                ulong key = FlightRecorder.EncodeEngineKey(part.persistentId, moduleIndex);
                // M5 ownership guard, background mirror: a booster staged off a BG-loaded vessel
                // keeps a live ModuleEngines in this cache and would otherwise write its burn into
                // the parent's recording. Same pure core as the foreground poll.
                if (!ShouldPollCachedBackgroundModule(part, engine, v, state, key, "engine")) continue;
                bool ignited = FlightRecorder.ShouldRecordEngineAsIgnited(
                    engine.EngineIgnited, engine.isOperational, engine.finalThrust);
                float recordedPower = FlightRecorder.ComputeRecordedEnginePower(
                    engine.currentThrottle, engine.finalThrust, engine.maxThrust);

                reusableEventBuffer.Clear();
                FlightRecorder.CheckEngineTransition(
                    key, part.persistentId, moduleIndex,
                    part.partInfo?.name ?? "unknown",
                    ignited, recordedPower,
                    state.activeEngineKeys, state.lastThrottle, ut, reusableEventBuffer,
                    state.engineThrottleStill);

                for (int e = 0; e < reusableEventBuffer.Count; e++)
                {
                    treeRec.PartEvents.Add(reusableEventBuffer[e]);
                    ParsekLog.Verbose("BgRecorder", $"Part event: {reusableEventBuffer[e].eventType} '{reusableEventBuffer[e].partName}' " +
                        $"pid={reusableEventBuffer[e].partPersistentId} midx={reusableEventBuffer[e].moduleIndex} " +
                        $"val={reusableEventBuffer[e].value:F2} (bg vessel {state.vesselPid})");

                    // Engine-ignite jettison fallback (same as FlightRecorder)
                    if (reusableEventBuffer[e].eventType == PartEventType.EngineIgnited &&
                        part.FindModuleImplementing<ModuleJettison>() != null)
                    {
                        var shroudEvt = FlightRecorder.CheckJettisonTransition(
                            part.persistentId,
                            part.partInfo?.name ?? "unknown",
                            isJettisoned: true,
                            jettisonedSet: state.jettisonedShrouds,
                            ut: ut);
                        if (shroudEvt.HasValue)
                        {
                            treeRec.PartEvents.Add(shroudEvt.Value);
                            ParsekLog.Verbose("BgRecorder", $"Part event: {shroudEvt.Value.eventType} '{shroudEvt.Value.partName}' " +
                                $"pid={shroudEvt.Value.partPersistentId} (engine-ignite fallback, bg vessel {state.vesselPid})");
                        }
                    }
                }
            }
        }

        private void CheckRcsState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            if (state.cachedRcsModules == null) return;

            for (int i = 0; i < state.cachedRcsModules.Count; i++)
            {
                var (part, rcs, moduleIndex) = state.cachedRcsModules[i];
                if (part == null || rcs == null) continue;

                ulong key = FlightRecorder.EncodeEngineKey(part.persistentId, moduleIndex);
                if (!ShouldPollCachedBackgroundModule(part, rcs, v, state, key, "rcs")) continue;
                bool active = rcs.rcs_active && rcs.rcsEnabled;
                uint pid = part.persistentId;
                string partName = part.partInfo?.name ?? "unknown";

                reusableEventBuffer.Clear();
                FlightRecorder.ProcessRcsDebounce(
                    key, pid, moduleIndex, partName,
                    active, rcs.thrustForces, rcs.thrusterPower, ut,
                    state.rcsActiveFrameCount, state.activeRcsKeys, state.lastRcsThrottle, reusableEventBuffer,
                    state.rcsNozzleStates);
                for (int e = 0; e < reusableEventBuffer.Count; e++)
                {
                    treeRec.PartEvents.Add(reusableEventBuffer[e]);
                    ParsekLog.Verbose("BgRecorder", $"Part event: {reusableEventBuffer[e].eventType} '{reusableEventBuffer[e].partName}' " +
                        $"pid={reusableEventBuffer[e].partPersistentId} midx={reusableEventBuffer[e].moduleIndex} " +
                        $"val={reusableEventBuffer[e].value:F2} (bg vessel {state.vesselPid})");
                }
            }
        }

        private void CheckLadderState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollLadders(v, state.deployedLadders, state.loggedLadderClassificationMisses,
                ut, BindPollSink(state, treeRec));
        }

        private void CheckAnimationGroupState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollAnimationGroups(v, state.deployedAnimationGroups,
                state.loggedAnimationGroupClassificationMisses, ut, BindPollSink(state, treeRec));
        }

        private void CheckAeroSurfaceState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollAeroSurfaces(v, state.deployedAeroSurfaceModules,
                state.loggedAeroSurfaceClassificationMisses, ut, BindPollSink(state, treeRec));
        }

        private void CheckControlSurfaceState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollControlSurfaces(v, state.deployedControlSurfaceModules,
                state.loggedControlSurfaceClassificationMisses, ut, BindPollSink(state, treeRec));
        }

        private void CheckRobotArmScannerState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollRobotArmScanners(v, state.deployedRobotArmScannerModules,
                state.loggedRobotArmScannerClassificationMisses, ut, BindPollSink(state, treeRec));
        }

        private void CheckAnimateHeatState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollAnimateHeat(v, state.animateHeatLevels,
                state.loggedAnimateHeatClassificationMisses, ut, BindPollSink(state, treeRec));
        }

        /// <summary>The Deploy Limit sliders; before the polls whose opened and closed it may hold.</summary>
        private void CheckDeployLimits(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            state.deployLimitPoll.Poll(v, ut, treeRec, treeRec.PartEvents, state.openCargoBays,
                state.deployedAnimateGenericModules, "BgRecorder");
        }

        private void CheckAnimateGenericState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            PartStatePoller.PollAnimateGeneric(v, state.deployedAnimateGenericModules,
                state.loggedAnimateGenericClassificationMisses, ut, BindPollSink(state, treeRec),
                state.cachedModPartModules, state.deployLimitPoll);
        }

        /// <summary>The mod part modules Parsek supports by name; nothing on a vessel without one.</summary>
        private void CheckModPartModuleState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            if (state.cachedModPartModules == null) return;
            ModPartModulePoll.Poll(v, state.cachedModPartModules, new ModPartStateSets
            {
                deployed = state.deployedAnimateGenericModules,
                jettisonedShrouds = state.jettisonedShrouds,
                lightsOn = state.lightsOn,
                spinningParts = state.spinningParts,
                heatLevels = state.animateHeatLevels,
                brokenDeployables = state.brokenDeployables,
                clipLevels = state.modClipLevels,
                poseTargets = state.modPoseTargets,
                lamps = state.modLamps,
            }, ut, BindPollSink(state, treeRec));
        }

        private void CheckRoboticState(Vessel v, BackgroundVesselState state,
            Recording treeRec, double ut)
        {
            if (state.cachedRoboticModules == null) return;

            for (int i = 0; i < state.cachedRoboticModules.Count; i++)
            {
                var (part, module, moduleIndex, moduleName) = state.cachedRoboticModules[i];
                if (part == null || module == null) continue;

                ulong key = FlightRecorder.EncodeEngineKey(part.persistentId, moduleIndex);
                if (!ShouldPollCachedBackgroundModule(part, module, v, state, key, "robotic")) continue;

                // The foreground gate, shared: wheel motor spin and wheel steering deflection are
                // derived from the ghost's own ground motion at playback, and wheel suspension
                // travel is not recorded. See FlightRecorder.IsRoboticEmissionSkippedModuleName.
                // Logged once per key, exactly as FlightRecorder.CheckRoboticState does: a silent
                // skip here would leave the BG half of the gate invisible in KSP.log, and the BG
                // half is the one a rover-on-a-background-vessel report lands on.
                if (!FlightRecorder.ShouldEmitRoboticEvents("BgRecorder", moduleName, key,
                        state.loggedRoboticModuleKeys, part.partInfo?.name, part.persistentId,
                        moduleIndex, state.vesselPid))
                    continue;

                bool hasPosition = FlightRecorder.TryGetRoboticPositionValue(
                    module, moduleName, out float positionValue, out float deadband, out string sourceField);

                if (!hasPosition)
                {
                    if (state.loggedRoboticModuleKeys.Add(key))
                        ParsekLog.Verbose("BgRecorder", $"Robotics: unable to sample '{part.partInfo?.name}' " +
                            $"pid={part.persistentId} midx={moduleIndex} module={moduleName} " +
                            $"(bg vessel {state.vesselPid})");
                    continue;
                }

                bool hasMovingSignal = FlightRecorder.TryGetRoboticMovingState(module, out bool movingSignal);

                // The same poll as the active recorder (FlightRecorder.CheckRoboticState): moving
                // signal, sample deadband and the debounced transition machine.
                var events = FlightRecorder.EvaluateRoboticPoll(
                    key, part.persistentId, moduleIndex,
                    part.partInfo?.name ?? "unknown", moduleName, sourceField,
                    hasMovingSignal, movingSignal, positionValue, deadband, ut,
                    state.activeRoboticKeys, state.lastRoboticPosition,
                    state.lastRoboticSampleUT, state.roboticMotionWindows,
                    roboticSampleIntervalSeconds, out string movingSource, out _,
                    FlightRecorder.TurnsWithoutEnd(module, moduleName));

                if (state.loggedRoboticModuleKeys.Add(key))
                    ParsekLog.Verbose("BgRecorder", FlightRecorder.FormatRoboticTrackingLine(
                        part.partInfo?.name, part.persistentId, moduleIndex, moduleName, sourceField,
                        deadband, movingSource, roboticSampleIntervalSeconds, state.vesselPid));

                for (int e = 0; e < events.Count; e++)
                {
                    treeRec.PartEvents.Add(events[e]);
                    ParsekLog.Verbose("BgRecorder", $"Part event: {events[e].eventType} '{events[e].partName}' " +
                        $"pid={events[e].partPersistentId} midx={events[e].moduleIndex} " +
                        $"val={events[e].value:F3} (bg vessel {state.vesselPid})");
                }
            }
        }

        internal int AppendStructuralEventSnapshot(
            double eventUT,
            IEnumerable<Vessel> involved,
            string eventType,
            bool preferRootPartSurfacePose = false)
        {
            if (tree == null || involved == null) return 0;

            int considered = 0;
            int backgroundMatches = 0;
            int loadedMatches = 0;
            int recordingMatches = 0;
            int rejected = 0;
            int deduped = 0;
            int appended = 0;

            foreach (Vessel v in involved)
            {
                considered++;
                if (v == null) continue;

                uint pid = v.persistentId;
                string recordingId;
                if (!tree.BackgroundMap.TryGetValue(pid, out recordingId))
                    continue;
                backgroundMatches++;

                BackgroundVesselState state;
                if (!loadedStates.TryGetValue(pid, out state))
                    continue;
                loadedMatches++;

                Recording treeRec;
                if (!tree.Recordings.TryGetValue(recordingId, out treeRec))
                    continue;
                recordingMatches++;

                // Mirrors the foreground recorder's same-UT structural dedup:
                // multiple structural events inside one Part.Undock() call fire
                // at the same physics-clock UT and would each append an
                // identical flagged point. Equal-UT appends pass the #419
                // tolerance but break strictly-increasing consumers
                // (Catmull-Rom section fit).
                if (FlightRecorder.HasStructuralEventSnapshotAtTail(treeRec.Points, eventUT))
                {
                    ParsekLog.Verbose("Pipeline-Smoothing",
                        string.Format(CultureInfo.InvariantCulture,
                            "BG structural event snapshot deduped: same-UT structural point already " +
                            "committed (event={0} ut={1:R} vesselId={2} recId={3})",
                            eventType ?? "unknown",
                            eventUT,
                            pid,
                            recordingId ?? "<null>"));
                    deduped++;
                    continue;
                }

                Vector3 velocity = v.packed
                    ? (Vector3)v.obt_velocity
                    : (Vector3)(v.rb_velocityD + Krakensbane.GetFrameVelocity());
                TrajectoryPoint point = CreateAbsoluteTrajectoryPointFromVessel(
                    v,
                    eventUT,
                    velocity,
                    preferRootPartSurfacePose);
                point = FlightRecorder.ApplyStructuralEventFlag(point);
                TrajectoryPoint absolutePoint = point;
                bool relativeApplied = ApplyBackgroundRelativeOffset(state, ref point, v, eventUT);
                ApplySurfaceClearanceToPoint(state, v, ref point);
                // Body-fixed shadow gets clearance too when
                // the active section is RELATIVE (see helper docstring).
                if (relativeApplied)
                {
                    ApplySurfaceClearanceToBodyFixedShadow(state, v, ref absolutePoint);
                }

                if (!ApplyTrajectoryPointToRecording(treeRec, point))
                {
                    rejected++;
                    continue;
                }

                AppendFrameToCurrentTrackSection(
                    state,
                    point,
                    relativeApplied ? (TrajectoryPoint?)absolutePoint : null);
                state.lastRecordedUT = point.ut;
                state.lastRecordedVelocity = point.velocity;
                if (v.transform != null)
                {
                    state.lastWorldRotation = TrajectoryMath.SanitizeQuaternion(v.transform.rotation);
                    state.hasLastWorldRotation = true;
                }
                ActivateBackgroundHighFidelitySampling(
                    state,
                    eventUT,
                    $"structural-event-{eventType ?? "unknown"}");
                appended++;

                ParsekLog.Verbose("Pipeline-Smoothing",
                    string.Format(CultureInfo.InvariantCulture,
                        "BG structural event snapshot appended: event={0} ut={1:R} vesselId={2} recId={3} " +
                        "flags={4} lat={5:R} lon={6:R} alt={7:R} relativeApplied={8}",
                        eventType ?? "unknown",
                        point.ut,
                        pid,
                        recordingId ?? "<null>",
                        point.flags,
                        point.latitude,
                        point.longitude,
                        point.altitude,
                        relativeApplied ? "true" : "false"));
            }

            if (considered > appended + deduped)
            {
                ParsekLog.Verbose("Pipeline-Smoothing",
                    string.Format(CultureInfo.InvariantCulture,
                        "BG structural event snapshot skipped: event={0} ut={1:R} considered={2} " +
                        "appended={3} backgroundMatches={4} loadedMatches={5} recordingMatches={6} " +
                        "rejected={7} deduped={8}",
                        eventType ?? "unknown",
                        eventUT,
                        considered,
                        appended,
                        backgroundMatches,
                        loadedMatches,
                        recordingMatches,
                        rejected,
                        deduped));
            }

            return appended;
        }

        #endregion
    }
}
