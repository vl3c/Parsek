using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    internal static partial class PartStateSeeder
    {
        /// <summary>
        /// Deep-copies a <see cref="PartTrackingSets"/> so it can be held across a rails span while
        /// the originals keep mutating. <see cref="BuildPartTrackingSetsFromState"/>-style bundles
        /// point AT a recorder's live collections; a shallow copy of one would track the live state
        /// and diff against itself.
        /// </summary>
        internal static PartTrackingSets ClonePartTrackingSets(PartTrackingSets source)
        {
            var clone = new PartTrackingSets();
            if (source == null) return clone;

            clone.deployedFairings = new HashSet<uint>(source.deployedFairings ?? new HashSet<uint>());
            clone.jettisonedShrouds = new HashSet<uint>(source.jettisonedShrouds ?? new HashSet<uint>());
            clone.parachuteStates = new Dictionary<uint, int>(source.parachuteStates ?? new Dictionary<uint, int>());
            clone.realChuteCanopyStates = new Dictionary<ulong, int>(source.realChuteCanopyStates ?? new Dictionary<ulong, int>());
            clone.extendedDeployables = new HashSet<uint>(source.extendedDeployables ?? new HashSet<uint>());
            clone.brokenDeployables = new HashSet<uint>(source.brokenDeployables ?? new HashSet<uint>());
            clone.activeConverterParts = new HashSet<uint>(source.activeConverterParts ?? new HashSet<uint>());
            clone.runningConverters = new Dictionary<uint, int>(source.runningConverters ?? new Dictionary<uint, int>());
            clone.convertersSwitchedByThemselves = new Dictionary<uint, int>(source.convertersSwitchedByThemselves ?? new Dictionary<uint, int>());
            clone.damagedWheelParts = new HashSet<uint>(source.damagedWheelParts ?? new HashSet<uint>());
            clone.jetpackDeployedParts = new HashSet<uint>(source.jetpackDeployedParts ?? new HashSet<uint>());
            clone.ragdollParts = new HashSet<uint>(source.ragdollParts ?? new HashSet<uint>());
            clone.lightsOn = new HashSet<uint>(source.lightsOn ?? new HashSet<uint>());
            clone.blinkingLights = new HashSet<uint>(source.blinkingLights ?? new HashSet<uint>());
            clone.lightBlinkRates = new Dictionary<uint, float>(source.lightBlinkRates ?? new Dictionary<uint, float>());
            clone.deployedGear = new HashSet<uint>(source.deployedGear ?? new HashSet<uint>());
            clone.openCargoBays = new HashSet<uint>(source.openCargoBays ?? new HashSet<uint>());
            clone.deployedLadders = new HashSet<ulong>(source.deployedLadders ?? new HashSet<ulong>());
            clone.deployedAnimationGroups = new HashSet<ulong>(source.deployedAnimationGroups ?? new HashSet<ulong>());
            clone.deployedAnimateGenericModules = new HashSet<ulong>(source.deployedAnimateGenericModules ?? new HashSet<ulong>());
            clone.deployedAeroSurfaceModules = new HashSet<ulong>(source.deployedAeroSurfaceModules ?? new HashSet<ulong>());
            clone.deployedControlSurfaceModules = new HashSet<ulong>(source.deployedControlSurfaceModules ?? new HashSet<ulong>());
            clone.deployedRobotArmScannerModules = new HashSet<ulong>(source.deployedRobotArmScannerModules ?? new HashSet<ulong>());
            clone.spinningParts = new HashSet<uint>(source.spinningParts ?? new HashSet<uint>());
            clone.modClipLevels = new Dictionary<ulong, float>(source.modClipLevels ?? new Dictionary<ulong, float>());
            clone.modPoseTargets = new Dictionary<ulong, float>(source.modPoseTargets ?? new Dictionary<ulong, float>());
            clone.modLamps = new Dictionary<ulong, float>(source.modLamps ?? new Dictionary<ulong, float>());
            clone.animateHeatLevels = new Dictionary<ulong, HeatLevel>(source.animateHeatLevels ?? new Dictionary<ulong, HeatLevel>());
            clone.activeEngineKeys = new HashSet<ulong>(source.activeEngineKeys ?? new HashSet<ulong>());
            clone.lastThrottle = new Dictionary<ulong, float>(source.lastThrottle ?? new Dictionary<ulong, float>());
            clone.activeRcsKeys = new HashSet<ulong>(source.activeRcsKeys ?? new HashSet<ulong>());
            clone.lastRcsThrottle = new Dictionary<ulong, float>(source.lastRcsThrottle ?? new Dictionary<ulong, float>());
            clone.rcsNozzleStates = new Dictionary<ulong, RcsNozzleMaskState>();
            if (source.rcsNozzleStates != null)
                foreach (var kv in source.rcsNozzleStates)
                    if (kv.Value != null) clone.rcsNozzleStates[kv.Key] = kv.Value.Clone();
            clone.allEngineKeys = new HashSet<ulong>(source.allEngineKeys ?? new HashSet<ulong>());
            return clone;
        }

        /// <summary>
        /// Emits the PartEvents that reconcile <paramref name="before"/> to <paramref name="after"/>.
        ///
        /// <para>
        /// This is the M6 rails-span reconciler. A background vessel that packs onto rails has its
        /// <c>loadedStates</c> entry dropped; when it later unpacks, <c>SeedBackgroundPartStates</c>
        /// repopulates the tracking sets from live truth but <c>TrySeedLoadedPartEvents</c> declines
        /// to write anything because the recording already has events. Every state change across the
        /// span was therefore ERASED rather than deferred: the tracking sets silently agreed with
        /// reality again and the recording never learned about it. Diffing the pre-rails snapshot
        /// against the post-rails seed turns that erasure into the two or three events it should
        /// always have been.
        /// </para>
        /// <para>
        /// A family whose events are one-way (<see cref="PartEventType.ShroudJettisoned"/>,
        /// <see cref="PartEventType.FairingJettisoned"/>) only emits on ARRIVAL: a pid dropping out
        /// of those sets means the part is gone, which is a decouple/destroy the recorder covers
        /// through its own GameEvents, not an un-jettison.
        /// </para>
        /// <para>
        /// Pure: no Unity or KSP call beyond the already-captured tracking data, so the whole
        /// reconciler is directly testable.
        /// </para>
        /// </summary>
        /// <param name="before">Tracking state snapshotted at the rails transition (post terminal emit).</param>
        /// <param name="after">Tracking state freshly seeded from the live vessel on re-entry.</param>
        /// <param name="partNamesByPid">Map from part persistentId to part name for event logging.</param>
        /// <param name="ut">The UT to stamp on every emitted event.</param>
        /// <param name="logTag">Log subsystem tag.</param>
        /// <param name="label">What the two states straddle, as the log lines name it; null logs
        /// nothing (the caller logs its own line per event).</param>
        /// <param name="vessel">The live vessel, for the values its surfaces' events carry
        /// (<see cref="StampSurfaceDeflections"/>).</param>
        /// <returns>The reconciling PartEvents (may be empty, never null).</returns>
        internal static List<PartEvent> EmitDiffEvents(
            PartTrackingSets before,
            PartTrackingSets after,
            Dictionary<uint, string> partNamesByPid,
            double ut,
            string logTag,
            string label = "Rails-span",
            Vessel vessel = null)
        {
            var events = new List<PartEvent>();
            if (before == null || after == null) return events;

            string NameFor(uint pid)
            {
                string n;
                return partNamesByPid != null && partNamesByPid.TryGetValue(pid, out n) ? n : "unknown";
            }

            void Emit(uint pid, int midx, PartEventType type, float value)
            {
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = type,
                    partName = NameFor(pid),
                    value = value,
                    moduleIndex = midx
                });
            }

            // --- pid-keyed boolean families ---

            void DiffUintSetWithDepartureCarveOut(
                HashSet<uint> beforeSet, HashSet<uint> afterSet,
                PartEventType onArrival, PartEventType? onDeparture,
                HashSet<uint> departureCarveOut)
            {
                if (afterSet != null)
                {
                    foreach (uint pid in afterSet)
                    {
                        if (beforeSet != null && beforeSet.Contains(pid)) continue;
                        Emit(pid, 0, onArrival, 0f);
                    }
                }

                if (onDeparture.HasValue && beforeSet != null)
                {
                    foreach (uint pid in beforeSet)
                    {
                        if (afterSet != null && afterSet.Contains(pid)) continue;
                        if (departureCarveOut != null && departureCarveOut.Contains(pid)) continue;
                        Emit(pid, 0, onDeparture.Value, 0f);
                    }
                }
            }

            void DiffUintSet(
                HashSet<uint> beforeSet, HashSet<uint> afterSet,
                PartEventType onArrival, PartEventType? onDeparture)
                => DiffUintSetWithDepartureCarveOut(
                    beforeSet, afterSet, onArrival, onDeparture, departureCarveOut: null);

            // S6: BROKEN takes PRECEDENCE over the extended/retracted diff, for exactly the
            // reason the live poll does (CheckDeployableBrokenTransition rule 1). A panel that
            // breaks across a rails span leaves extendedDeployables AND arrives in
            // brokenDeployables; running the plain extended diff would ALSO emit a
            // DeployableRetracted for it, and playback would animate the panel folding neatly
            // shut before hiding it. So the broken diff runs first and its arrivals are carved
            // out of the extended diff's DEPARTURE side.
            //
            // The ARRIVAL side deliberately has no carve-out: a pid that was broken before the
            // span and extended after it was repaired AND re-deployed, which is two real events
            // (DeployableRetracted from the broken departure here, then DeployableExtended
            // below) and both belong in the recording.
            DiffUintSetWithDepartureCarveOut(before.brokenDeployables, after.brokenDeployables,
                PartEventType.DeployableBroken, PartEventType.DeployableRetracted,
                departureCarveOut: PidsRepairedDeployed(before, after));

            DiffUintSetWithDepartureCarveOut(
                before.extendedDeployables, after.extendedDeployables,
                PartEventType.DeployableExtended, PartEventType.DeployableRetracted,
                departureCarveOut: after.brokenDeployables);
            // S7: a drill switched on or off across a rails span. Bidirectional and independent -
            // nothing else reads or writes this family, so it needs no precedence dance.
            DiffUintSet(before.activeConverterParts, after.activeConverterParts,
                PartEventType.ConverterActivated, PartEventType.ConverterDeactivated);
            // Which converters of a part run: with the start of one that came on, or on its own when
            // another one of a part that ran before the span runs after it.
            DiffRunningConverters(before, after, events, Emit);
            // A wheel broken or repaired across a rails span. Independent of every other family.
            DiffUintSet(before.damagedWheelParts, after.damagedWheelParts,
                PartEventType.WheelBroken, PartEventType.WheelRepaired);
            // A centrifuge switched on or off across a rails span: value 0, no ramp was seen.
            DiffUintSet(before.spinningParts, after.spinningParts,
                PartEventType.ModuleSpinStarted, PartEventType.ModuleSpinStopped);

            // S4: a kerbal who deployed his jetpack, or got knocked over, across a rails span. The
            // THRUST pair has no diff by design - a burst is a momentary input, so there is no
            // steady state for a span boundary to have missed, and the debounce frame counts are
            // recorder-local bookkeeping rather than part state.
            DiffUintSet(before.jetpackDeployedParts, after.jetpackDeployedParts,
                PartEventType.EvaJetpackDeployed, PartEventType.EvaJetpackStowed);
            DiffUintSet(before.ragdollParts, after.ragdollParts,
                PartEventType.EvaRagdollStarted, PartEventType.EvaRagdollEnded);
            DiffUintSet(before.jettisonedShrouds, after.jettisonedShrouds,
                PartEventType.ShroudJettisoned, null);
            DiffUintSet(before.deployedFairings, after.deployedFairings,
                PartEventType.FairingJettisoned, null);
            DiffUintSet(before.lightsOn, after.lightsOn,
                PartEventType.LightOn, PartEventType.LightOff);
            DiffUintSet(before.deployedGear, after.deployedGear,
                PartEventType.GearDeployed, PartEventType.GearRetracted);
            DiffUintSet(before.openCargoBays, after.openCargoBays,
                PartEventType.CargoBayOpened, PartEventType.CargoBayClosed);

            // Blink is three-valued: enabled, disabled, and rate-changed-while-enabled.
            DiffBlinkingLights(before, after, Emit);

            // --- parachutes: routed through the same 4-state transition table the poll uses ---
            DiffParachutes(before, after, Emit);
            DiffRealChuteCanopies(before, after, Emit);

            // --- module-keyed deployable families (all speak DeployableExtended/Retracted) ---

            void DiffUlongSet(HashSet<ulong> beforeSet, HashSet<ulong> afterSet)
            {
                if (afterSet != null)
                {
                    foreach (ulong key in afterSet)
                    {
                        if (beforeSet != null && beforeSet.Contains(key)) continue;
                        FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                        Emit(pid, midx, PartEventType.DeployableExtended, 0f);
                    }
                }

                if (beforeSet != null)
                {
                    foreach (ulong key in beforeSet)
                    {
                        if (afterSet != null && afterSet.Contains(key)) continue;
                        FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                        // A mod part that broke: its DeployableBroken says it all, as for a panel above.
                        if (after.brokenDeployables != null && after.brokenDeployables.Contains(pid)) continue;
                        Emit(pid, midx, PartEventType.DeployableRetracted, 0f);
                    }
                }
            }

            DiffUlongSet(before.deployedLadders, after.deployedLadders);
            DiffUlongSet(before.deployedAnimationGroups, after.deployedAnimationGroups);
            DiffUlongSet(before.deployedAnimateGenericModules, after.deployedAnimateGenericModules);
            DiffUlongSet(before.deployedAeroSurfaceModules, after.deployedAeroSurfaceModules);
            DiffUlongSet(before.deployedControlSurfaceModules, after.deployedControlSurfaceModules);
            DiffUlongSet(before.deployedRobotArmScannerModules, after.deployedRobotArmScannerModules);

            DiffModValues(before.modClipLevels, after.modClipLevels, PartEventType.ModuleClipPlayed, Emit);
            DiffModValues(before.modPoseTargets, after.modPoseTargets, PartEventType.ModulePoseSet, Emit);
            ModPartLamps.Diff(before.modLamps, after.modLamps, Emit);
            DiffAnimateHeat(before, after, Emit);
            DiffEngines(before, after, Emit);
            DiffRcs(before, after, Emit);
            StampSurfaceDeflections(events, vessel, logTag);

            if (events.Count > 0 && label != null)
            {
                ParsekLog.Info(logTag,
                    $"{label} reconcile: {events.Count} event(s) at " +
                    $"UT={ut.ToString("F2", CultureInfo.InvariantCulture)}");
                for (int i = 0; i < events.Count; i++)
                {
                    ParsekLog.Verbose(logTag,
                        $"{label} event: {events[i].eventType} pid={events[i].partPersistentId} " +
                        $"midx={events[i].moduleIndex} part='{events[i].partName}' " +
                        $"val={events[i].value.ToString("F2", CultureInfo.InvariantCulture)}");
                }
            }

            return events;
        }

        private static void DiffRunningConverters(
            PartTrackingSets before, PartTrackingSets after, List<PartEvent> events,
            System.Action<uint, int, PartEventType, float> emit)
        {
            if (after.runningConverters == null) return;
            for (int i = 0; i < events.Count; i++)
            {
                if (events[i].eventType != PartEventType.ConverterActivated) continue;
                PartEvent started = events[i];
                started.value = ConverterSet.SeedValue(after.runningConverters, started.partPersistentId);
                events[i] = started;
            }
            foreach (KeyValuePair<uint, int> now in after.runningConverters)
                if (before.runningConverters != null && before.runningConverters.TryGetValue(now.Key, out int was)
                    && was != now.Value)
                    emit(now.Key, 0, PartEventType.ConvertersChanged, now.Value);
            MarkConvertersThatSwitchedThemselves(before, after, events);
        }

        private static void MarkConvertersThatSwitchedThemselves(
            PartTrackingSets before, PartTrackingSets after, List<PartEvent> events)
        {
            if (before.runningConverters == null || after.convertersSwitchedByThemselves == null) return;
            for (int i = 0; i < events.Count; i++)
            {
                PartEvent evt = events[i];
                if (evt.eventType != PartEventType.ConverterActivated
                    && evt.eventType != PartEventType.ConverterDeactivated
                    && evt.eventType != PartEventType.ConvertersChanged) continue;
                before.runningConverters.TryGetValue(evt.partPersistentId, out int ranBefore);
                after.runningConverters.TryGetValue(evt.partPersistentId, out int running);
                after.convertersSwitchedByThemselves.TryGetValue(evt.partPersistentId, out int byThemselves);
                if (ConverterSet.AllSwitchedThemselves(ranBefore, running, byThemselves))
                    events[i] = ConverterSet.MarkSwitchedThemselves(evt, running);
            }
        }

        /// <summary>The mod parts repaired across the span that now stand deployed: their
        /// DeployableExtended is the whole of it (<see cref="ModPartModulePoll.CheckBrokenTransition"/>).
        /// Null for none.</summary>
        private static HashSet<uint> PidsRepairedDeployed(PartTrackingSets before, PartTrackingSets after)
        {
            if (before.brokenDeployables == null || before.brokenDeployables.Count == 0
                || after.deployedAnimateGenericModules == null) return null;
            HashSet<uint> result = null;
            foreach (ulong key in after.deployedAnimateGenericModules)
            {
                FlightRecorder.DecodeEngineKey(key, out uint pid, out _);
                if (!before.brokenDeployables.Contains(pid)) continue;
                if (result == null) result = new HashSet<uint>();
                result.Add(pid);
            }
            return result;
        }

        /// <summary>A mod clip that holds another level, or a mod pose with another target, after the
        /// span; one gone is rest (0).</summary>
        private static void DiffModValues(
            Dictionary<ulong, float> before, Dictionary<ulong, float> after, PartEventType type,
            System.Action<uint, int, PartEventType, float> emit)
        {
            var keys = new SortedSet<ulong>();
            if (before != null) keys.UnionWith(before.Keys);
            if (after != null) keys.UnionWith(after.Keys);
            foreach (ulong key in keys)
            {
                float was = 0f, now = 0f;
                before?.TryGetValue(key, out was);
                after?.TryGetValue(key, out now);
                if (System.Math.Abs(now - was) < ModClipEvents.LevelEpsilon) continue;
                FlightRecorder.DecodeEngineKey(key, out uint pid, out int slot);
                emit(pid, slot, type, now);
            }
        }

        private static void DiffBlinkingLights(
            PartTrackingSets before, PartTrackingSets after,
            System.Action<uint, int, PartEventType, float> emit)
        {
            float RateFor(PartTrackingSets sets, uint pid)
            {
                float rate = 1f;
                if (sets.lightBlinkRates != null && sets.lightBlinkRates.TryGetValue(pid, out float found))
                    rate = found;
                return rate;
            }

            if (after.blinkingLights != null)
            {
                foreach (uint pid in after.blinkingLights)
                {
                    bool wasBlinking = before.blinkingLights != null && before.blinkingLights.Contains(pid);
                    if (!wasBlinking)
                    {
                        emit(pid, 0, PartEventType.LightBlinkEnabled, RateFor(after, pid));
                        continue;
                    }

                    float oldRate = RateFor(before, pid);
                    float newRate = RateFor(after, pid);
                    // Same epsilon the per-frame blink-rate check uses.
                    if (UnityEngine.Mathf.Abs(newRate - oldRate) > 0.01f)
                        emit(pid, 0, PartEventType.LightBlinkRate, newRate);
                }
            }

            if (before.blinkingLights != null)
            {
                foreach (uint pid in before.blinkingLights)
                {
                    if (after.blinkingLights != null && after.blinkingLights.Contains(pid)) continue;
                    emit(pid, 0, PartEventType.LightBlinkDisabled, 0f);
                }
            }
        }

        private static void DiffParachutes(
            PartTrackingSets before, PartTrackingSets after,
            System.Action<uint, int, PartEventType, float> emit)
        {
            // The maps only hold non-Stowed chutes: an absent pid reads as Stowed. See
            // FlightRecorder.ParachuteStateStowed.
            var seen = new HashSet<uint>();

            int StateOf(Dictionary<uint, int> map, uint pid)
            {
                if (map != null && map.TryGetValue(pid, out int state)) return state;
                return FlightRecorder.ParachuteStateStowed;
            }

            void Consider(uint pid)
            {
                if (!seen.Add(pid)) return;
                int oldState = StateOf(before.parachuteStates, pid);
                int newState = StateOf(after.parachuteStates, pid);
                PartEventType? type = FlightRecorder.ClassifyParachuteTransitionEvent(oldState, newState);
                if (type.HasValue)
                    emit(pid, 0, type.Value, 0f);
            }

            if (before.parachuteStates != null)
                foreach (var kvp in before.parachuteStates) Consider(kvp.Key);
            if (after.parachuteStates != null)
                foreach (var kvp in after.parachuteStates) Consider(kvp.Key);
        }

        /// <summary>The per-canopy twin of <see cref="DiffParachutes"/> (canopy index as moduleIndex).</summary>
        private static void DiffRealChuteCanopies(
            PartTrackingSets before, PartTrackingSets after,
            System.Action<uint, int, PartEventType, float> emit)
        {
            var keys = new List<ulong>();
            var seen = new HashSet<ulong>();
            if (before.realChuteCanopyStates != null)
                foreach (var kvp in before.realChuteCanopyStates) if (seen.Add(kvp.Key)) keys.Add(kvp.Key);
            if (after.realChuteCanopyStates != null)
                foreach (var kvp in after.realChuteCanopyStates) if (seen.Add(kvp.Key)) keys.Add(kvp.Key);
            if (keys.Count == 0) return;
            keys.Sort();

            int StateOf(Dictionary<ulong, int> map, ulong key)
            {
                if (map != null && map.TryGetValue(key, out int state)) return state;
                return FlightRecorder.ParachuteStateStowed;
            }

            for (int i = 0; i < keys.Count; i++)
            {
                PartEventType? type = FlightRecorder.ClassifyParachuteTransitionEvent(
                    StateOf(before.realChuteCanopyStates, keys[i]),
                    StateOf(after.realChuteCanopyStates, keys[i]));
                if (!type.HasValue) continue;
                FlightRecorder.DecodeEngineKey(keys[i], out uint pid, out int canopy);
                emit(pid, canopy, type.Value, 0f);
            }
        }

        private static void DiffAnimateHeat(
            PartTrackingSets before, PartTrackingSets after,
            System.Action<uint, int, PartEventType, float> emit)
        {
            // Absent from the map == Cold (EmitSeedEvents never seeds a Cold level).
            var seen = new HashSet<ulong>();

            HeatLevel LevelOf(Dictionary<ulong, HeatLevel> map, ulong key)
            {
                if (map != null && map.TryGetValue(key, out HeatLevel level)) return level;
                return HeatLevel.Cold;
            }

            void Consider(ulong key)
            {
                if (!seen.Add(key)) return;
                HeatLevel oldLevel = LevelOf(before.animateHeatLevels, key);
                HeatLevel newLevel = LevelOf(after.animateHeatLevels, key);
                if (oldLevel == newLevel) return;

                FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                PartEventType type;
                if (newLevel == HeatLevel.Hot) type = PartEventType.ThermalAnimationHot;
                else if (newLevel == HeatLevel.Medium) type = PartEventType.ThermalAnimationMedium;
                else type = PartEventType.ThermalAnimationCold;
                emit(pid, midx, type, 0f);
            }

            if (before.animateHeatLevels != null)
                foreach (var kvp in before.animateHeatLevels) Consider(kvp.Key);
            if (after.animateHeatLevels != null)
                foreach (var kvp in after.animateHeatLevels) Consider(kvp.Key);
        }

        private static void DiffEngines(
            PartTrackingSets before, PartTrackingSets after,
            System.Action<uint, int, PartEventType, float> emit)
        {
            float ThrottleOf(Dictionary<ulong, float> map, ulong key)
            {
                if (map != null && map.TryGetValue(key, out float t)) return t;
                return 0f;
            }

            if (after.activeEngineKeys != null)
            {
                foreach (ulong key in after.activeEngineKeys)
                {
                    FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                    float newThrottle = ThrottleOf(after.lastThrottle, key);
                    bool wasActive = before.activeEngineKeys != null && before.activeEngineKeys.Contains(key);

                    if (!wasActive)
                    {
                        // #165: an engine that is staged but idle gets no plume. The rails-entry
                        // terminal emit already left it shut down, so there is nothing to correct.
                        if (ShouldSkipZeroThrottleEngineSeed(newThrottle)) continue;
                        emit(pid, midx, PartEventType.EngineIgnited, newThrottle);
                        continue;
                    }

                    float oldThrottle = ThrottleOf(before.lastThrottle, key);
                    float delta = newThrottle - oldThrottle;
                    if (delta > FlightRecorder.EngineThrottleDeadband
                        || delta < -FlightRecorder.EngineThrottleDeadband)
                        emit(pid, midx, PartEventType.EngineThrottle, newThrottle);
                }
            }

            if (before.activeEngineKeys != null)
            {
                foreach (ulong key in before.activeEngineKeys)
                {
                    if (after.activeEngineKeys != null && after.activeEngineKeys.Contains(key)) continue;
                    FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                    emit(pid, midx, PartEventType.EngineShutdown, 0f);
                }
            }
        }

        private static void DiffRcs(
            PartTrackingSets before, PartTrackingSets after,
            System.Action<uint, int, PartEventType, float> emit)
        {
            if (after.activeRcsKeys != null)
            {
                foreach (ulong key in after.activeRcsKeys)
                {
                    FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                    int mask = SeededRcsNozzleMask(after, key);
                    if (before.activeRcsKeys != null && before.activeRcsKeys.Contains(key))
                    {
                        // Firing on both sides: only a changed lit-nozzle set needs a word.
                        if (mask != 0 && mask != SeededRcsNozzleMask(before, key))
                            emit(pid, midx, PartEventType.RCSNozzles, mask);
                        continue;
                    }
                    float power = 0f;
                    if (after.lastRcsThrottle != null)
                        after.lastRcsThrottle.TryGetValue(key, out power);
                    if (mask != 0)
                        emit(pid, midx, PartEventType.RCSNozzles, mask);
                    emit(pid, midx, PartEventType.RCSActivated, power);
                }
            }

            if (before.activeRcsKeys != null)
            {
                foreach (ulong key in before.activeRcsKeys)
                {
                    if (after.activeRcsKeys != null && after.activeRcsKeys.Contains(key)) continue;
                    FlightRecorder.DecodeEngineKey(key, out uint pid, out int midx);
                    emit(pid, midx, PartEventType.RCSStopped, 0f);
                }
            }
        }
    }
}
