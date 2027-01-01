using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal static partial class RecordingOptimizer
    {
        /// <summary>
        /// Checks if a part event represents a permanent one-way visual state change
        /// that must be seeded in subsequent segments after a split.
        ///
        /// ParachuteRepacked is deliberately NOT here, and neither is ParachuteCut — both belong to
        /// the reversible family. The reasoning, since a repack undoing a cut is exactly the case
        /// that makes "is a cut permanent?" a live question:
        ///
        /// A cut was never in this family to begin with. ParachuteDestroyed is (the part is gone for
        /// good and the tail must keep it hidden), but a cut leaves the part present, and a stock EVA
        /// Repack turns it back into a stowed chute — so cut is not one-way and a repack has no
        /// permanence to revoke. Both stay in the reversible family, where the parachute state
        /// machine collapses a per-part run of events to its last state and
        /// <see cref="AppendReversibleStateSeeds"/> emits that last state VERBATIM, in either
        /// direction: a head ending Cut seeds ParachuteCut, a head ending Repacked seeds
        /// ParachuteRepacked, and the two render differently (cut = canopy gone AND cap hidden;
        /// repacked = canopy gone WITH the cap back on). Only ParachuteDestroyed is skipped by the
        /// inactive emitter, because ForwardPermanentStateEvents copies it instead.
        ///
        /// Before the bidirectional emitter, both inactive states fell through to "no seed at all",
        /// which happened to render correctly ONLY because the tail's ghost spawned at the stowed
        /// prefab pose. That is no longer true once a TIP spawns from a snapshot baseline, so the
        /// terminal state now has to be stated rather than implied.
        /// </summary>
        internal static bool IsPermanentVisualStateEvent(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.ShroudJettisoned:
                case PartEventType.FairingJettisoned:
                case PartEventType.Decoupled:
                case PartEventType.Destroyed:
                case PartEventType.ParachuteDestroyed:
                // Every switch of an arm, in order: the first names the arm, the last says where it holds.
                case PartEventType.DockedEndSwitched:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Copies permanent visual state events from the first half to the start of
        /// the second half as seed events at splitUT. This ensures the ghost for the
        /// second segment reflects the vessel's visual state at the split point
        /// (e.g., shroud already jettisoned, parts already decoupled). A part a kerbal took off and
        /// put back before the cut is on the ship again, so its Decoupled is not copied.
        /// </summary>
        internal static void ForwardPermanentStateEvents(
            List<PartEvent> firstHalf, List<PartEvent> secondHalf, double splitUT)
        {
            if (firstHalf == null || firstHalf.Count == 0) return;

            int forwarded = 0;
            var forwardedSeeds = new List<PartEvent>();
            for (int i = 0; i < firstHalf.Count; i++)
            {
                if (!IsPermanentVisualStateEvent(firstHalf[i].eventType)) continue;

                var seed = firstHalf[i];
                if (seed.eventType == PartEventType.Decoupled
                    && firstHalf.FindIndex(i + 1, e => e.partPersistentId == seed.partPersistentId
                        && e.eventType == PartEventType.InventoryPartPlaced) >= 0)
                    continue;
                seed.ut = splitUT;
                secondHalf.Insert(forwarded, seed);
                forwardedSeeds.Add(seed);
                forwarded++;
            }

            if (forwarded > 0)
                ParsekLog.Info("Optimizer",
                    "Forwarded " + forwarded.ToString(CultureInfo.InvariantCulture)
                    + " permanent state event(s) as seeds at UT="
                    + splitUT.ToString("F1", CultureInfo.InvariantCulture)
                    + ": " + FormatForwardedSeedList(forwardedSeeds));
        }

        /// <summary>
        /// Seeds <see cref="PartEventType.InventoryPartRemoved"/> at <paramref name="splitUT"/>
        /// for every part whose LAST inventory state in the first half is removed: the second
        /// half keeps the first half's starting snapshot, so a part a kerbal took off or moved
        /// (EVA construction) before the cut would show again after it. A part whose last state
        /// is placed gets no seed: the snapshot already carries it, and a Placed seed would hide
        /// it until the cut (<c>GhostPlaybackLogic.InitializeInventoryPlacementVisibility</c>).
        /// A part the second half re-states at the cut itself is left alone.
        /// </summary>
        internal static int SeedRemovedInventoryParts(
            List<PartEvent> firstHalf, List<PartEvent> secondHalf, double splitUT)
        {
            if (firstHalf == null || secondHalf == null) return 0;

            var removed = new List<PartEvent>();
            for (int i = 0; i < firstHalf.Count; i++)
            {
                PartEvent evt = firstHalf[i];
                if (!IsInventoryPartEvent(evt.eventType)) continue;
                removed.RemoveAll(e => e.partPersistentId == evt.partPersistentId);
                if (evt.eventType == PartEventType.InventoryPartRemoved)
                    removed.Add(evt);
            }
            removed.RemoveAll(e => secondHalf.Exists(s => s.partPersistentId == e.partPersistentId
                && IsInventoryPartEvent(s.eventType) && Math.Abs(s.ut - splitUT) <= SplitSeedTimeEpsilon));
            if (removed.Count == 0) return 0;

            for (int i = 0; i < removed.Count; i++)
            {
                PartEvent seed = removed[i];
                seed.ut = splitUT;
                removed[i] = seed;
            }
            secondHalf.InsertRange(0, removed);
            ParsekLog.Info("Optimizer",
                $"Seeded {removed.Count.ToString(CultureInfo.InvariantCulture)} removed part(s) at the cut " +
                $"UT={splitUT.ToString("F1", CultureInfo.InvariantCulture)}: {FormatForwardedSeedList(removed)}");
            return removed.Count;
        }

        /// <summary>
        /// Hides, from its start, every part the first half's ghost carries only because a kerbal
        /// attached it after the cut: both halves keep the one snapshot, and the Placed event that
        /// hid the part until then is in the second half now. A part with an event of its own in
        /// the first half was there already and is left alone.
        /// </summary>
        internal static int HidePartsPlacedAfterTheCut(Recording first, List<PartEvent> secondHalf)
        {
            if (first == null || first.PartEvents == null || secondHalf == null) return 0;

            ConfigNode[] ghostParts = null;
            var decided = new HashSet<uint>();
            var hidden = new List<PartEvent>();
            for (int i = 0; i < secondHalf.Count; i++)
            {
                PartEvent evt = secondHalf[i];
                if (!IsInventoryPartEvent(evt.eventType) || !decided.Add(evt.partPersistentId)
                    || evt.eventType != PartEventType.InventoryPartPlaced
                    || first.PartEvents.Exists(e => e.partPersistentId == evt.partPersistentId
                        && IsInventoryPartEvent(e.eventType)))
                    continue;
                if (ghostParts == null)
                    ghostParts = first.GhostVisualSnapshot != null
                        ? first.GhostVisualSnapshot.GetNodes("PART") : new ConfigNode[0];
                string pid = evt.partPersistentId.ToString(CultureInfo.InvariantCulture);
                if (!Array.Exists(ghostParts, p => p.GetValue("persistentId") == pid)) continue;
                evt.eventType = PartEventType.InventoryPartRemoved;
                evt.ut = first.StartUT;
                hidden.Add(evt);
            }
            if (hidden.Count == 0) return 0;

            first.PartEvents.InsertRange(0, hidden);
            ParsekLog.Info("Optimizer",
                $"Hid {hidden.Count.ToString(CultureInfo.InvariantCulture)} part(s) attached after the cut in the first piece " +
                $"rec={first.RecordingId}: {FormatForwardedSeedList(hidden)}");
            return hidden.Count;
        }

        private static bool IsInventoryPartEvent(PartEventType type)
            => type == PartEventType.InventoryPartPlaced || type == PartEventType.InventoryPartRemoved;

        /// <summary>
        /// The forwarded seed list as one bracketed, comma-separated run with one
        /// <c>Type:partName#pid</c> entry per seed, sorted by type name, then part name,
        /// then pid (all ordinal), so one seed set always prints the same text whatever
        /// order the first half recorded it in. The harness facet
        /// <c>logContracts.forwardedSeeds</c> (<c>hlib.parse_forwarded_seed_lines</c>)
        /// parses this exact shape to judge the seeds themselves rather than only their
        /// count, so the separators and the entry grammar must stay stable. A null part
        /// name prints as <c>?</c>.
        /// </summary>
        internal static string FormatForwardedSeedList(List<PartEvent> seeds)
        {
            if (seeds == null || seeds.Count == 0) return "[]";

            var entries = new List<KeyValuePair<string, PartEvent>>(seeds.Count);
            for (int i = 0; i < seeds.Count; i++)
                entries.Add(new KeyValuePair<string, PartEvent>(
                    seeds[i].eventType.ToString(), seeds[i]));

            entries.Sort((a, b) =>
            {
                int byType = string.CompareOrdinal(a.Key, b.Key);
                if (byType != 0) return byType;
                int byName = string.CompareOrdinal(a.Value.partName ?? "?", b.Value.partName ?? "?");
                if (byName != 0) return byName;
                return a.Value.partPersistentId.CompareTo(b.Value.partPersistentId);
            });

            var sb = new System.Text.StringBuilder();
            sb.Append('[');
            for (int i = 0; i < entries.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(entries[i].Key);
                sb.Append(':');
                sb.Append(entries[i].Value.partName ?? "?");
                sb.Append('#');
                sb.Append(entries[i].Value.partPersistentId.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(']');
            return sb.ToString();
        }

        internal static List<PartEvent> BuildTransientStateSeeds(List<PartEvent> partEvents, double splitUT)
        {
            var seeds = new List<PartEvent>();
            if (partEvents == null || partEvents.Count == 0) return seeds;

            var indexedEvents = new List<IndexedPartEvent>();
            for (int i = 0; i < partEvents.Count; i++)
            {
                var evt = partEvents[i];
                if (evt.ut - splitUT > SplitSeedTimeEpsilon) continue;
                if (!IsTransientVisualStateEvent(evt.eventType)) continue;

                indexedEvents.Add(new IndexedPartEvent
                {
                    Event = evt,
                    OriginalIndex = i
                });
            }

            if (indexedEvents.Count == 0) return seeds;

            indexedEvents.Sort((a, b) =>
            {
                int byTime = a.Event.ut.CompareTo(b.Event.ut);
                return byTime != 0 ? byTime : a.OriginalIndex.CompareTo(b.OriginalIndex);
            });

            var engineStates = new Dictionary<ulong, TransientPartState>();
            var rcsStates = new Dictionary<ulong, TransientPartState>();
            // The lit-nozzle mask an RCS module last recorded in its current firing span.
            var rcsMasks = new Dictionary<ulong, int>();
            var deployableStates = new Dictionary<ulong, TransientPartState>();
            var gearStates = new Dictionary<ulong, TransientPartState>();
            var cargoBayStates = new Dictionary<ulong, TransientPartState>();
            var lightPowerStates = new Dictionary<ulong, TransientPartState>();
            var lightBlinkStates = new Dictionary<ulong, TransientPartState>();
            var heatStates = new Dictionary<ulong, TransientPartState>();
            var parachuteStates = new Dictionary<ulong, TransientPartState>();
            var roboticStates = new Dictionary<ulong, TransientPartState>();
            var converterStates = new Dictionary<ulong, TransientPartState>();
            var wheelDamageStates = new Dictionary<ulong, TransientPartState>();
            var modSpinStates = new Dictionary<ulong, TransientPartState>();
            var modClipStates = new Dictionary<ulong, TransientPartState>();
            var modPoseStates = new Dictionary<ulong, TransientPartState>();
            var evaJetpackStates = new Dictionary<ulong, TransientPartState>();
            var evaRagdollStates = new Dictionary<ulong, TransientPartState>();
            var evaMotionStates = new Dictionary<ulong, TransientPartState>();
            var paintStates = new Dictionary<ulong, TransientPartState>();
            var deployLimitStates = new Dictionary<ulong, TransientPartState>();
            var helmetStates = new Dictionary<ulong, TransientPartState>();
            var drainValveStates = new Dictionary<ulong, TransientPartState>();

            for (int i = 0; i < indexedEvents.Count; i++)
            {
                var evt = indexedEvents[i].Event;
                ulong key = TransientVisualStateKey(evt);
                switch (evt.eventType)
                {
                    case PartEventType.EngineIgnited:
                        engineStates[key] = BuildTransientState(evt, active: true, value: evt.value);
                        break;
                    case PartEventType.EngineThrottle:
                        UpdateThrottleState(engineStates, key, evt, activeWhenUnseen: evt.value > 0f);
                        break;
                    case PartEventType.EngineShutdown:
                        engineStates[key] = BuildTransientState(evt, active: false, value: 0f);
                        break;
                    case PartEventType.RCSActivated:
                        rcsStates[key] = BuildTransientState(evt, active: true, value: evt.value);
                        break;
                    case PartEventType.RCSThrottle:
                        UpdateThrottleState(rcsStates, key, evt, activeWhenUnseen: evt.value > 0f);
                        break;
                    case PartEventType.RCSStopped:
                        rcsStates[key] = BuildTransientState(evt, active: false, value: 0f);
                        rcsMasks.Remove(key);
                        break;
                    case PartEventType.RCSNozzles:
                        if (evt.value > 0f) rcsMasks[key] = (int)evt.value;
                        break;
                    case PartEventType.DeployableExtended:
                        // value: a control surface's recorded signed deflection (0 for every other part).
                        deployableStates[key] = BuildTransientState(
                            evt, active: true, value: evt.value, seedEventType: PartEventType.DeployableExtended,
                            eventOrder: i);
                        break;
                    case PartEventType.DeployableRetracted:
                        deployableStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.DeployableRetracted,
                            eventOrder: i);
                        break;
                    // S6: the PARACHUTE-TRIO pattern. Retracted and Broken are both "panel not
                    // extended", but they are NOT interchangeable poses — retracted renders a
                    // folded panel, broken renders NO panel — so the seed carries evt.eventType
                    // VERBATIM rather than one shared inactive type. `active: false` only routes
                    // it past the active-direction emitter; AppendReversibleStateSeeds still
                    // emits it, because DeployableBroken is not an IsPermanentVisualStateEvent.
                    case PartEventType.DeployableBroken:
                        deployableStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: evt.eventType, eventOrder: i);
                        break;
                    case PartEventType.GearDeployed:
                        gearStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.GearDeployed);
                        break;
                    case PartEventType.GearRetracted:
                        gearStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.GearRetracted);
                        break;
                    case PartEventType.CargoBayOpened:
                        cargoBayStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.CargoBayOpened);
                        break;
                    case PartEventType.CargoBayClosed:
                        cargoBayStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.CargoBayClosed);
                        break;
                    case PartEventType.LightOn:
                        lightPowerStates[key] = BuildTransientState(
                            evt, active: true, value: ModPartModuleTable.IsNumberedLamp(evt.moduleIndex) ? evt.value : 0f,
                            seedEventType: PartEventType.LightOn);
                        break;
                    case PartEventType.LightOff:
                        lightPowerStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.LightOff);
                        break;
                    case PartEventType.LightBlinkEnabled:
                        lightBlinkStates[key] = BuildTransientState(
                            evt, active: true, value: evt.value, seedEventType: PartEventType.LightBlinkEnabled);
                        break;
                    case PartEventType.LightBlinkDisabled:
                        lightBlinkStates[key] = BuildTransientState(
                            evt, active: false, value: evt.value, seedEventType: PartEventType.LightBlinkDisabled);
                        break;
                    case PartEventType.LightBlinkRate:
                        UpdateLightBlinkRateState(lightBlinkStates, key, evt);
                        break;
                    case PartEventType.ThermalAnimationHot:
                        heatStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.ThermalAnimationHot);
                        break;
                    case PartEventType.ThermalAnimationMedium:
                        heatStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.ThermalAnimationMedium);
                        break;
                    case PartEventType.ThermalAnimationCold:
                        heatStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.ThermalAnimationCold);
                        break;
                    case PartEventType.ParachuteSemiDeployed:
                        parachuteStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.ParachuteSemiDeployed);
                        break;
                    case PartEventType.ParachuteDeployed:
                        parachuteStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.ParachuteDeployed);
                        break;
                    case PartEventType.ParachuteCut:
                    case PartEventType.ParachuteDestroyed:
                    // All three are "canopy not flying", but they are NOT interchangeable poses, so
                    // the seed carries `evt.eventType` verbatim rather than one shared inactive
                    // type: Cut renders canopy-gone-and-cap-hidden, Repacked renders
                    // canopy-gone-with-cap-on (stock Repack() restores the cap), Destroyed hides the
                    // whole part. `Active=false` only routes them past the active-direction emitter;
                    // AppendReversibleStateSeeds still emits Cut and Repacked, and skips only
                    // Destroyed (ForwardPermanentStateEvents owns that one).
                    case PartEventType.ParachuteRepacked:
                        parachuteStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: evt.eventType);
                        // A destroyed part takes every canopy with it: a RealChute part's other
                        // canopies (keyed by their own index) must not seed an open canopy later.
                        if (evt.eventType == PartEventType.ParachuteDestroyed)
                            DropOtherCanopyStates(parachuteStates, evt.partPersistentId, key);
                        break;
                    case PartEventType.EvaJetpackDeployed:
                        evaJetpackStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.EvaJetpackDeployed);
                        break;
                    case PartEventType.EvaJetpackStowed:
                        evaJetpackStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.EvaJetpackStowed);
                        break;
                    case PartEventType.EvaRagdollStarted:
                        evaRagdollStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.EvaRagdollStarted);
                        break;
                    case PartEventType.EvaRagdollEnded:
                        evaRagdollStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.EvaRagdollEnded);
                        break;
                    // The tail goes on with the motion where the head left it, not from its start.
                    case PartEventType.EvaMotionChanged:
                        TransientPartState motion = BuildTransientState(evt, active: true, value: evt.value);
                        motion.ModuleIndex = EvaMotionElapsed.Encode(
                            EvaMotionElapsed.Decode(evt.moduleIndex) + splitUT - evt.ut);
                        evaMotionStates[key] = motion;
                        break;
                    case PartEventType.PartRepainted:
                        paintStates[key] = BuildTransientState(evt, active: true, value: 0f);
                        break;
                    case PartEventType.DeployLimitSet:
                        deployLimitStates[key] = BuildTransientState(evt, active: true, value: evt.value);
                        break;
                    // Both directions: the tail's snapshot is the launch-time one.
                    case PartEventType.KerbalHelmetSet:
                        helmetStates[key] = BuildTransientState(evt, active: true, value: evt.value);
                        break;
                    // Below zero: the tail finds the valve open, nobody opened it there. A shut valve
                    // needs no seed: nothing but an event opens one on a ghost.
                    case PartEventType.DrainValveOpened:
                        drainValveStates[key] = BuildTransientState(evt, active: true, value: -DrainValveEvents.Rate(evt));
                        break;
                    case PartEventType.DrainValveClosed:
                        drainValveStates.Remove(key);
                        break;
                    // The THRUST pair follows the RCS RULE and is absent from this reducer on
                    // purpose: "not thrusting" is the prefab default, so only the ACTIVE direction
                    // could ever need a seed - and a thrust burst that was still running at a split
                    // is a momentary input the tail's own next frame re-establishes. See
                    // AppendActiveStateSeeds' call-site comment for the same argument on heat.
                    case PartEventType.ConverterActivated:
                        converterStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.ConverterActivated);
                        break;
                    case PartEventType.ConverterDeactivated:
                        converterStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.ConverterDeactivated);
                        break;
                    case PartEventType.WheelBroken:
                        wheelDamageStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.WheelBroken);
                        break;
                    case PartEventType.WheelRepaired:
                        wheelDamageStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.WheelRepaired);
                        break;
                    // Value 0: the tail's ghost turns at full rate (or stands) from its first frame.
                    case PartEventType.ModuleSpinStarted:
                        modSpinStates[key] = BuildTransientState(
                            evt, active: true, value: 0f, seedEventType: PartEventType.ModuleSpinStarted);
                        break;
                    case PartEventType.ModuleSpinStopped:
                        modSpinStates[key] = BuildTransientState(
                            evt, active: false, value: 0f, seedEventType: PartEventType.ModuleSpinStopped);
                        break;
                    // The level the clip holds at the cut; one played through once holds its end.
                    case PartEventType.ModuleClipPlayed:
                        modClipStates[key] = BuildTransientState(
                            evt, active: evt.value != 0f,
                            value: ModClipEvents.IsHeldLevel(evt.value) ? evt.value : 1f,
                            seedEventType: PartEventType.ModuleClipPlayed);
                        break;
                    case PartEventType.ModulePoseSet:
                        modPoseStates[key] = BuildTransientState(evt, active: evt.value != 0f, value: evt.value);
                        break;
                    // A servo turning without end goes on turning in the tail, from the angle a
                    // replay of the head has reached (GhostPlaybackLogic.SpinAngleAt).
                    case PartEventType.RoboticSpinRate:
                    {
                        bool known = roboticStates.TryGetValue(key, out TransientPartState before);
                        TransientPartState spin = BuildTransientState(
                            evt, active: true, value: evt.value, seedEventType: PartEventType.RoboticSpinRate);
                        spin.SpinFromUT = evt.ut;
                        spin.SpinFromAngle = !known ? double.NaN
                            : before.SeedEventType == PartEventType.RoboticSpinRate
                                ? GhostPlaybackLogic.SpinAngleAt(before.SpinFromAngle, before.Value, before.SpinFromUT, evt.ut)
                                : before.Value;
                        roboticStates[key] = spin;
                        break;
                    }
                    case PartEventType.RoboticMotionStarted:
                    case PartEventType.RoboticPositionSample:
                    case PartEventType.RoboticMotionStopped:
                        // Robotic state is "last sampled value", not on/off: the pose at the
                        // cut is whatever the newest event carried. `active` records whether
                        // the servo was still travelling, kept for the log only — the seed is
                        // emitted unconditionally (see AppendRoboticStateSeeds).
                        roboticStates[key] = BuildTransientState(
                            evt,
                            active: evt.eventType != PartEventType.RoboticMotionStopped,
                            value: evt.value,
                            seedEventType: PartEventType.RoboticMotionStopped);
                        break;
                }
            }

            int engineIgnitedSeeds = 0;
            int engineIdleSeeds = 0;
            int engineShutdownSeeds = 0;
            int rcsSeeds = 0;
            int rcsMaskSeeds = 0;
            var engineKeys = new List<ulong>(engineStates.Keys);
            engineKeys.Sort();
            for (int i = 0; i < engineKeys.Count; i++)
            {
                var state = engineStates[engineKeys[i]];
                if (state.Active && state.Value > 0f)
                {
                    seeds.Add(new PartEvent
                    {
                        ut = splitUT,
                        partPersistentId = state.PartPersistentId,
                        eventType = PartEventType.EngineIgnited,
                        partName = state.PartName,
                        value = state.Value,
                        moduleIndex = state.ModuleIndex
                    });
                    engineIgnitedSeeds++;
                }
                else if (state.Active)
                {
                    seeds.Add(new PartEvent
                    {
                        ut = splitUT,
                        partPersistentId = state.PartPersistentId,
                        eventType = PartEventType.EngineThrottle,
                        partName = state.PartName,
                        value = 0f,
                        moduleIndex = state.ModuleIndex
                    });
                    engineIdleSeeds++;
                }
                else
                {
                    seeds.Add(new PartEvent
                    {
                        ut = splitUT,
                        partPersistentId = state.PartPersistentId,
                        eventType = PartEventType.EngineShutdown,
                        partName = state.PartName,
                        value = 0f,
                        moduleIndex = state.ModuleIndex
                    });
                    engineShutdownSeeds++;
                }
            }

            var rcsKeys = new List<ulong>(rcsStates.Keys);
            rcsKeys.Sort();
            for (int i = 0; i < rcsKeys.Count; i++)
            {
                var state = rcsStates[rcsKeys[i]];
                if (!state.Active) continue;

                // The nozzle mask goes first, so the tail's activation draws the right nozzles.
                if (rcsMasks.TryGetValue(rcsKeys[i], out int mask) && mask > 0)
                {
                    seeds.Add(new PartEvent
                    {
                        ut = splitUT,
                        partPersistentId = state.PartPersistentId,
                        eventType = PartEventType.RCSNozzles,
                        partName = state.PartName,
                        value = mask,
                        moduleIndex = state.ModuleIndex
                    });
                    rcsMaskSeeds++;
                }
                seeds.Add(new PartEvent
                {
                    ut = splitUT,
                    partPersistentId = state.PartPersistentId,
                    eventType = PartEventType.RCSActivated,
                    partName = state.PartName,
                    value = state.Value,
                    moduleIndex = state.ModuleIndex
                });
                rcsSeeds++;
            }

            int visualStateSeeds = 0;
            int visualStateOffSeeds = 0;
            // Before the clips' opened / closed: a level poses its clip at the limit, and the state the head
            // left the clip in, shut included, then stands on it.
            visualStateSeeds += AppendActiveStateSeeds(deployLimitStates, seeds, splitUT);
            visualStateSeeds += AppendReversibleStateSeeds(
                deployableStates, seeds, splitUT, ref visualStateOffSeeds, eventOrderPerPart: true);
            visualStateSeeds += AppendReversibleStateSeeds(
                lightPowerStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                lightBlinkStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                gearStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                cargoBayStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                parachuteStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                converterStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                wheelDamageStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                modSpinStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                modClipStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                modPoseStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                evaJetpackStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendReversibleStateSeeds(
                evaRagdollStates, seeds, splitUT, ref visualStateOffSeeds);
            visualStateSeeds += AppendActiveStateSeeds(evaMotionStates, seeds, splitUT);
            visualStateSeeds += AppendActiveStateSeeds(paintStates, seeds, splitUT);
            visualStateSeeds += AppendActiveStateSeeds(helmetStates, seeds, splitUT);
            visualStateSeeds += AppendActiveStateSeeds(drainValveStates, seeds, splitUT);
            // Heat stays ACTIVE-ONLY on purpose. The inactive direction here is
            // ThermalAnimationCold, and cold is what the spawn pass already lays down
            // unconditionally (PopulateHeatInfos / step 3a of the loop-cycle re-apply) —
            // AND the M1 snapshot parser reads no heat key at all, so there is no stale
            // baseline for a cold seed to correct. Emitting one would be pure storage cost
            // per part per split for a state nothing can have got wrong.
            visualStateSeeds += AppendActiveStateSeeds(heatStates, seeds, splitUT);

            int roboticSeeds = AppendRoboticStateSeeds(roboticStates, seeds, splitUT);

            if (seeds.Count > 0)
                ParsekLog.Info("Optimizer",
                    $"Built {seeds.Count} transient state seed event(s) at UT={splitUT:F1} " +
                    $"(enginesOn={engineIgnitedSeeds} engineIdle={engineIdleSeeds} " +
                    $"engineSentinels={engineShutdownSeeds} rcsOn={rcsSeeds} rcsNozzles={rcsMaskSeeds} " +
                    $"visualStates={visualStateSeeds} visualStatesOff={visualStateOffSeeds} " +
                    $"robotics={roboticSeeds})");

            return seeds;
        }

        private static void InsertTransientStateSeeds(
            List<PartEvent> seeds, List<PartEvent> secondHalf, double splitUT)
        {
            if (seeds == null || seeds.Count == 0) return;
            if (secondHalf == null) return;

            int inserted = 0;
            int skipped = 0;
            for (int i = 0; i < seeds.Count; i++)
            {
                var seed = seeds[i];
                if (HasBoundaryTransientEvent(secondHalf, seed, splitUT))
                {
                    skipped++;
                    continue;
                }

                secondHalf.Insert(inserted, seed);
                inserted++;
            }

            if (inserted > 0 || skipped > 0)
                ParsekLog.Info("Optimizer",
                    $"Inserted {inserted} transient state seed event(s) at split UT={splitUT:F1} " +
                    $"(skippedExistingBoundary={skipped})");
        }

        private static bool HasBoundaryTransientEvent(
            List<PartEvent> events, PartEvent seed, double splitUT)
        {
            if (events == null) return false;

            ulong seedKey = TransientVisualStateKey(seed);
            for (int i = 0; i < events.Count; i++)
            {
                var evt = events[i];
                if (Math.Abs(evt.ut - splitUT) > SplitSeedTimeEpsilon) continue;
                if (!IsTransientVisualStateEvent(evt.eventType)) continue;
                if (!IsSameTransientVisualStateFamily(seed.eventType, evt.eventType))
                    continue;

                ulong eventKey = TransientVisualStateKey(evt);
                if (eventKey == seedKey && BoundaryTransientEventCoversSeed(seed, evt))
                    return true;
            }

            return false;
        }

        private static bool BoundaryTransientEventCoversSeed(PartEvent seed, PartEvent boundaryEvent)
        {
            switch (seed.eventType)
            {
                case PartEventType.EngineIgnited:
                    return boundaryEvent.eventType == PartEventType.EngineIgnited
                        || (boundaryEvent.eventType == PartEventType.EngineThrottle && boundaryEvent.value > 0f);
                case PartEventType.EngineShutdown:
                    return boundaryEvent.eventType == PartEventType.EngineShutdown
                        // A zero-throttle boundary event is enough to suppress an
                        // inactive-engine sentinel: both keep playback power at zero
                        // and both arm the orphan auto-start guard for this engine key.
                        || (boundaryEvent.eventType == PartEventType.EngineThrottle && boundaryEvent.value <= 0f);
                case PartEventType.RCSActivated:
                    return boundaryEvent.eventType == PartEventType.RCSActivated
                        || (boundaryEvent.eventType == PartEventType.RCSThrottle && boundaryEvent.value > 0f);
                case PartEventType.RCSStopped:
                    return boundaryEvent.eventType == PartEventType.RCSStopped
                        || (boundaryEvent.eventType == PartEventType.RCSThrottle && boundaryEvent.value <= 0f);
                case PartEventType.RCSNozzles:
                    // Only a boundary mask carries a mask; a boundary activation does not.
                    return boundaryEvent.eventType == PartEventType.RCSNozzles;
                case PartEventType.LightBlinkEnabled:
                    return boundaryEvent.eventType == PartEventType.LightBlinkEnabled;
                case PartEventType.RoboticSpinRate:
                    return boundaryEvent.eventType == PartEventType.RoboticSpinRate
                        || boundaryEvent.eventType == PartEventType.RoboticMotionStopped;
                case PartEventType.RoboticPositionSample:
                    // The angle of a spin at the cut: a boundary rate alone does not say it.
                    return IsRoboticVisualStateEvent(boundaryEvent.eventType)
                        && boundaryEvent.eventType != PartEventType.RoboticSpinRate;
                case PartEventType.RoboticMotionStopped:
                    // Any robotic event at the same key on the boundary already carries a
                    // pose for this servo, so the seed would only re-apply the same value
                    // (RoboticMotionStarted / PositionSample also re-arm the motion the
                    // seed deliberately parks). All three cover the seed.
                    return IsRoboticVisualStateEvent(boundaryEvent.eventType);
                default:
                    return boundaryEvent.eventType == seed.eventType;
            }
        }

        private static bool IsTransientVisualStateEvent(PartEventType type)
        {
            return IsEngineVisualStateEvent(type)
                || IsRcsVisualStateEvent(type)
                || IsReversibleVisualStateEvent(type);
        }

        private static bool IsEngineVisualStateEvent(PartEventType type)
        {
            return type == PartEventType.EngineIgnited
                || type == PartEventType.EngineShutdown
                || type == PartEventType.EngineThrottle;
        }

        private static bool IsRcsVisualStateEvent(PartEventType type)
        {
            return type == PartEventType.RCSActivated
                || type == PartEventType.RCSStopped
                || type == PartEventType.RCSThrottle
                || type == PartEventType.RCSNozzles;
        }

        private static bool IsReversibleVisualStateEvent(PartEventType type)
        {
            switch (type)
            {
                case PartEventType.DeployableExtended:
                case PartEventType.DeployableRetracted:
                // S6: reversible because stock repair (eventRepairExternal -> DoRepair) takes a
                // BROKEN panel back to RETRACTED. NOT a permanent state event.
                case PartEventType.DeployableBroken:
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted:
                case PartEventType.CargoBayOpened:
                case PartEventType.CargoBayClosed:
                case PartEventType.LightOn:
                case PartEventType.LightOff:
                case PartEventType.LightBlinkEnabled:
                case PartEventType.LightBlinkDisabled:
                case PartEventType.LightBlinkRate:
                case PartEventType.ThermalAnimationHot:
                case PartEventType.ThermalAnimationMedium:
                case PartEventType.ThermalAnimationCold:
                case PartEventType.ParachuteSemiDeployed:
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteCut:
                case PartEventType.ParachuteDestroyed:
                case PartEventType.ParachuteRepacked:
                // Robotic servo poses are many-valued AND reversible, so they belong to the
                // latest-state-wins reducer, never to ForwardPermanentStateEvents (which
                // copies every matching event verbatim and would dump every position sample
                // of the head span at the cut).
                case PartEventType.RoboticMotionStarted:
                case PartEventType.RoboticPositionSample:
                case PartEventType.RoboticMotionStopped:
                case PartEventType.RoboticSpinRate:
                // S7: the converter running loop is a plain reversible on/off pair - a player
                // toggle. The INACTIVE direction is not redundant: nothing else stops the loop, so
                // a tail whose head span ended with the drill switched off needs to be told, or the
                // tail's ghost would spin a drill the recording says is idle.
                case PartEventType.ConverterActivated:
                case PartEventType.ConverterDeactivated:
                // Wheel damage: reversible (an EVA repair undoes the break), and BOTH directions
                // seed. The repaired direction is not redundant: a split TIP's snapshot is a copy of
                // the parent's launch-time one, so a rover that launched with a broken wheel and was
                // repaired in the head span would otherwise spawn its tail ghost broken.
                case PartEventType.WheelBroken:
                case PartEventType.WheelRepaired:
                // A mod part's own spin: a switch, both directions seed (a tail's snapshot is the
                // launch-time one).
                case PartEventType.ModuleSpinStarted:
                case PartEventType.ModuleSpinStopped:
                case PartEventType.ModuleClipPlayed:
                case PartEventType.ModulePoseSet:
                // S4: the jetpack POSE and the ragdoll FLAG are both reversible two-state signals,
                // so both directions seed. The THRUST pair is deliberately absent - it follows the
                // RCS rule (active-direction only, and even that is momentary), so it is not a
                // transient VISUAL STATE a tail has to be told about.
                case PartEventType.EvaJetpackDeployed:
                case PartEventType.EvaJetpackStowed:
                case PartEventType.EvaRagdollStarted:
                case PartEventType.EvaRagdollEnded:
                case PartEventType.EvaMotionChanged:
                case PartEventType.PartRepainted:
                case PartEventType.DeployLimitSet:
                case PartEventType.KerbalHelmetSet:
                case PartEventType.DrainValveOpened:
                case PartEventType.DrainValveClosed:
                    return true;
                default:
                    return false;
            }
        }

        internal static bool IsRoboticVisualStateEvent(PartEventType type)
        {
            return type == PartEventType.RoboticMotionStarted
                || type == PartEventType.RoboticPositionSample
                || type == PartEventType.RoboticSpinRate
                || type == PartEventType.RoboticMotionStopped;
        }

        private static bool IsSameTransientVisualStateFamily(PartEventType a, PartEventType b)
        {
            return TransientVisualStateFamily(a) == TransientVisualStateFamily(b);
        }

        private static int TransientVisualStateFamily(PartEventType type)
        {
            if (IsEngineVisualStateEvent(type)) return 1;
            if (IsRcsVisualStateEvent(type)) return 2;

            switch (type)
            {
                case PartEventType.DeployableExtended:
                case PartEventType.DeployableRetracted:
                // S6: BROKEN joins the deployable family rather than getting its own, so the
                // reducer collapses a per-part run of extend/retract/break to its LAST state
                // and the boundary dedupe treats all three as one opinion about one pivot. The key
                // is per MODULE (TransientVisualStateKey): a part with two animation modules keeps
                // both states, and a ghost with one pose takes the last seed, so the seeds of a
                // part stand in the order their events did (AppendReversibleStateSeeds).
                case PartEventType.DeployableBroken:
                    return 3;
                case PartEventType.GearDeployed:
                case PartEventType.GearRetracted:
                    return 4;
                case PartEventType.CargoBayOpened:
                case PartEventType.CargoBayClosed:
                    return 5;
                case PartEventType.LightOn:
                case PartEventType.LightOff:
                    return 6;
                case PartEventType.LightBlinkEnabled:
                case PartEventType.LightBlinkDisabled:
                case PartEventType.LightBlinkRate:
                    return 7;
                case PartEventType.ThermalAnimationHot:
                case PartEventType.ThermalAnimationMedium:
                case PartEventType.ThermalAnimationCold:
                    return 8;
                case PartEventType.ParachuteSemiDeployed:
                case PartEventType.ParachuteDeployed:
                case PartEventType.ParachuteCut:
                case PartEventType.ParachuteDestroyed:
                case PartEventType.ParachuteRepacked:
                    return 9;
                case PartEventType.RoboticMotionStarted:
                case PartEventType.RoboticPositionSample:
                case PartEventType.RoboticMotionStopped:
                case PartEventType.RoboticSpinRate:
                    return 10;
                case PartEventType.ConverterActivated:
                case PartEventType.ConverterDeactivated:
                    return 11;
                case PartEventType.EvaJetpackDeployed:
                case PartEventType.EvaJetpackStowed:
                    return 12;
                case PartEventType.EvaRagdollStarted:
                case PartEventType.EvaRagdollEnded:
                    return 13;
                case PartEventType.WheelBroken:
                case PartEventType.WheelRepaired:
                    return 14;
                case PartEventType.ModuleSpinStarted:
                case PartEventType.ModuleSpinStopped:
                    return 15;
                case PartEventType.ModuleClipPlayed:
                    return 16;
                case PartEventType.ModulePoseSet:
                    return 17;
                case PartEventType.EvaMotionChanged:
                    return 18;
                case PartEventType.PartRepainted:
                    return 19;
                case PartEventType.DeployLimitSet:
                    return 20;
                case PartEventType.KerbalHelmetSet:
                    return 21;
                case PartEventType.DrainValveOpened:
                case PartEventType.DrainValveClosed:
                    return 22;
                default:
                    return 0;
            }
        }

        /// <summary>Removes every parachute state of <paramref name="pid"/> except <paramref name="keep"/>.</summary>
        private static void DropOtherCanopyStates(
            Dictionary<ulong, TransientPartState> states, uint pid, ulong keep)
        {
            if (states == null || states.Count == 0) return;
            List<ulong> drop = null;
            foreach (var kvp in states)
            {
                if (kvp.Key == keep) continue;
                FlightRecorder.DecodeEngineKey(kvp.Key, out uint keyPid, out _);
                if (keyPid != pid) continue;
                if (drop == null) drop = new List<ulong>();
                drop.Add(kvp.Key);
            }
            if (drop == null) return;
            for (int i = 0; i < drop.Count; i++)
                states.Remove(drop[i]);
        }

        private static ulong TransientVisualStateKey(PartEvent evt)
        {
            // Robotics are module-scoped like engines/RCS (one part can carry several
            // servos, each with its own robotic ordinal), not pid-collapsed like the
            // blink family. Deployables are too: each module of a part moves its own clip.
            // Parachutes are canopy-scoped: a RealChute part carries several canopies, each event
            // naming its canopy in moduleIndex (a stock chute's is always 0, so its key orders
            // exactly as the bare pid did).
            if (IsEngineVisualStateEvent(evt.eventType)
                || IsRcsVisualStateEvent(evt.eventType)
                || IsRoboticVisualStateEvent(evt.eventType)
                // One part can hold several clips, each event naming its slot in moduleIndex.
                || evt.eventType == PartEventType.ModuleClipPlayed
                || evt.eventType == PartEventType.ModulePoseSet
                || evt.eventType == PartEventType.DeployLimitSet
                // A part can hold several lamps, the stock one under module 0.
                || TransientVisualStateFamily(evt.eventType) == 6
                || TransientVisualStateFamily(evt.eventType) == 3
                || GhostPlaybackLogic.IsParachutePartEvent(evt.eventType))
                return FlightRecorder.EncodeEngineKey(evt.partPersistentId, evt.moduleIndex);

            return evt.partPersistentId;
        }

        private static void UpdateThrottleState(
            Dictionary<ulong, TransientPartState> states,
            ulong key,
            PartEvent evt,
            bool activeWhenUnseen)
        {
            TransientPartState state;
            if (!states.TryGetValue(key, out state))
                state = BuildTransientState(
                    evt, activeWhenUnseen, evt.value, stateKnown: false);
            else
            {
                state.PartPersistentId = evt.partPersistentId;
                state.ModuleIndex = evt.moduleIndex;
                state.PartName = evt.partName;
                state.Value = evt.value;
                if (!state.Active && evt.value > 0f)
                    state.Active = true;
            }

            states[key] = state;
        }

        private static void UpdateLightBlinkRateState(
            Dictionary<ulong, TransientPartState> states,
            ulong key,
            PartEvent evt)
        {
            TransientPartState state;
            if (!states.TryGetValue(key, out state))
                state = BuildTransientState(
                    evt, active: false, value: evt.value,
                    seedEventType: PartEventType.LightBlinkDisabled,
                    // A bare rate change says nothing about whether the lamp is blinking:
                    // the inactive emitter must not read this as "blink was off".
                    stateKnown: false);
            else
            {
                state.PartPersistentId = evt.partPersistentId;
                state.ModuleIndex = evt.moduleIndex;
                state.PartName = evt.partName;
                state.Value = evt.value;
                if (state.Active)
                    state.SeedEventType = PartEventType.LightBlinkEnabled;
            }

            states[key] = state;
        }

        /// <summary>
        /// ACTIVE-DIRECTION-ONLY emitter, kept for the ONE family whose inactive direction
        /// is genuinely redundant (heat — see the call site's comment). Every other
        /// reversible family goes through <see cref="AppendReversibleStateSeeds"/>.
        /// </summary>
        private static int AppendActiveStateSeeds(
            Dictionary<ulong, TransientPartState> states,
            List<PartEvent> seeds,
            double splitUT)
        {
            if (states == null || states.Count == 0) return 0;

            int added = 0;
            var keys = new List<ulong>(states.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                var state = states[keys[i]];
                if (!state.Active) continue;

                seeds.Add(new PartEvent
                {
                    ut = splitUT,
                    partPersistentId = state.PartPersistentId,
                    eventType = state.SeedEventType,
                    partName = state.PartName,
                    value = state.Value,
                    moduleIndex = state.ModuleIndex
                });
                added++;
            }

            return added;
        }

        /// <summary>
        /// Emits ONE seed per key in BOTH directions — the extension of the robotics rule
        /// (<see cref="AppendRoboticStateSeeds"/>) to the reversible on/off families.
        ///
        /// WHY THE INACTIVE DIRECTION IS NOT REDUNDANT. Pre-M1 it was: "inactive" meant the
        /// all-stowed prefab pose, which is exactly what the tail's ghost already spawned
        /// at, so a GearRetracted seed said nothing. Post-M1 the tail's ghost spawns at the
        /// pose its SNAPSHOT describes, and a split TIP's snapshot is a COPY of the parent's
        /// launch-time snapshot (<c>SplitAtSection</c> step 8). Gear down on the pad +
        /// GearRetracted during ascent + any routine env-boundary split then left the TIP
        /// rendering gear DOWN for its whole span, with no seed able to say otherwise — a
        /// regression against pre-M1 rather than a leftover of it.
        ///
        /// Two states deliberately get no inactive seed:
        /// <list type="bullet">
        /// <item><description><see cref="IsPermanentVisualStateEvent"/> types (only
        /// ParachuteDestroyed overlaps): <see cref="ForwardPermanentStateEvents"/> copies
        /// those verbatim, and it runs AFTER <c>InsertTransientStateSeeds</c>, so the
        /// boundary-dedupe cannot see the forwarded copy yet and we would emit a
        /// duplicate.</description></item>
        /// <item><description>States whose activeness was never OBSERVED
        /// (<c>StateKnown == false</c>): the light-blink reducer synthesises an inactive
        /// state from a bare LightBlinkRate event, and turning blink OFF off the back of a
        /// rate change would assert knowledge the head span never carried.</description></item>
        /// </list>
        ///
        /// Storage: one extra PartEvent per inactive family per part per split.
        /// </summary>
        private static int AppendReversibleStateSeeds(
            Dictionary<ulong, TransientPartState> states,
            List<PartEvent> seeds,
            double splitUT,
            ref int inactiveAdded,
            bool eventOrderPerPart = false)
        {
            if (states == null || states.Count == 0) return 0;

            int added = 0;
            var keys = new List<ulong>(states.Keys);
            keys.Sort();
            if (eventOrderPerPart)
                keys.Sort((a, b) =>
                {
                    TransientPartState x = states[a], y = states[b];
                    int order = x.PartPersistentId.CompareTo(y.PartPersistentId);
                    if (order == 0) order = x.EventOrder.CompareTo(y.EventOrder);
                    return order != 0 ? order : a.CompareTo(b);
                });
            for (int i = 0; i < keys.Count; i++)
            {
                var state = states[keys[i]];
                if (!state.Active)
                {
                    if (!state.StateKnown) continue;
                    if (IsPermanentVisualStateEvent(state.SeedEventType)) continue;
                }

                seeds.Add(new PartEvent
                {
                    ut = splitUT,
                    partPersistentId = state.PartPersistentId,
                    eventType = state.SeedEventType,
                    partName = state.PartName,
                    value = state.Value,
                    moduleIndex = state.ModuleIndex
                });
                added++;
                if (!state.Active)
                    inactiveAdded++;
            }

            return added;
        }

        /// <summary>
        /// Emits one <c>RoboticMotionStopped</c> seed per servo key, UNCONDITIONALLY —
        /// unlike <see cref="AppendActiveStateSeeds"/>, which only emits for `Active`
        /// states. A servo parked mid-stroke is not the default pose: without a seed the
        /// tail's ghost would render it at the prefab pose (gear up / arm folded) until the
        /// tail's own first robotic event fires, which on a rewind fork may be never.
        /// <c>RoboticMotionStopped</c> is the right carrier because
        /// <c>GhostPlaybackLogic.ApplyRoboticEvent</c> applies the pose and parks the
        /// motion; a still-travelling servo is re-armed by the tail's own next sample. A servo
        /// spinning without end (<c>RoboticSpinRate</c>) seeds its angle at the cut and its speed.
        /// </summary>
        private static int AppendRoboticStateSeeds(
            Dictionary<ulong, TransientPartState> states,
            List<PartEvent> seeds,
            double splitUT)
        {
            if (states == null || states.Count == 0) return 0;

            int added = 0;
            var keys = new List<ulong>(states.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                var state = states[keys[i]];
                if (state.SeedEventType == PartEventType.RoboticSpinRate && !double.IsNaN(state.SpinFromAngle))
                {
                    seeds.Add(new PartEvent
                    {
                        ut = splitUT,
                        partPersistentId = state.PartPersistentId,
                        eventType = PartEventType.RoboticPositionSample,
                        partName = state.PartName,
                        value = GhostPlaybackLogic.SpinAngleAt(
                            state.SpinFromAngle, state.Value, state.SpinFromUT, splitUT),
                        moduleIndex = state.ModuleIndex
                    });
                    added++;
                }
                seeds.Add(new PartEvent
                {
                    ut = splitUT,
                    partPersistentId = state.PartPersistentId,
                    eventType = state.SeedEventType == PartEventType.RoboticSpinRate
                        ? PartEventType.RoboticSpinRate
                        : PartEventType.RoboticMotionStopped,
                    partName = state.PartName,
                    value = state.Value,
                    moduleIndex = state.ModuleIndex
                });
                added++;
            }

            return added;
        }

        private static TransientPartState BuildTransientState(
            PartEvent evt,
            bool active,
            float value,
            PartEventType? seedEventType = null,
            bool stateKnown = true,
            int eventOrder = 0)
        {
            return new TransientPartState
            {
                PartPersistentId = evt.partPersistentId,
                ModuleIndex = evt.moduleIndex,
                PartName = evt.partName,
                Value = value,
                Active = active,
                StateKnown = stateKnown,
                EventOrder = eventOrder,
                SeedEventType = seedEventType.HasValue ? seedEventType.Value : evt.eventType
            };
        }

        private struct IndexedPartEvent
        {
            public PartEvent Event;
            public int OriginalIndex;
        }

        private struct TransientPartState
        {
            /// <summary>A RoboticSpinRate state only: the angle at its event, NaN when not recorded.</summary>
            public double SpinFromAngle;
            public double SpinFromUT;
            public uint PartPersistentId;
            public int ModuleIndex;
            public string PartName;
            public float Value;
            public bool Active;
            /// <summary>
            /// True when <see cref="Active"/> came from an event that actually STATES the
            /// on/off direction, false when it was synthesised by a value-only reducer
            /// (throttle / blink-rate) that saw no explicit state event for this key.
            /// <see cref="AppendReversibleStateSeeds"/> refuses to emit an inactive seed
            /// off an unobserved state; the engine / RCS loops ignore the flag entirely
            /// because they emit in both directions from their own explicit rules.
            /// </summary>
            public bool StateKnown;
            public PartEventType SeedEventType;
            /// <summary>
            /// The place of the state's last event in the replay order; set for the deployables. Not
            /// its UT: the seeds an earlier split wrote all stand at one UT.
            /// </summary>
            public int EventOrder;
        }
    }
}
