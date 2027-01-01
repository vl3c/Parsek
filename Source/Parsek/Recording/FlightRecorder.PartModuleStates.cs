using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KSP.UI.Screens;
using UnityEngine;

namespace Parsek
{
    // Per-module visual state polling: parachutes, jettisons, deployables, converters, EVA,
    // lights, ladders, animations, gear, cargo bays, aero / control surfaces, robot arms,
    // animate-heat and fairings.
    public partial class FlightRecorder
    {
        /// <summary>
        /// The active-vessel sink for <see cref="PartStatePoller"/>: events land in
        /// <see cref="PartEvents"/>, lines on the <c>Recorder</c> tag with the active wording.
        /// </summary>
        private sealed class ActivePartPollSink : PartPollSink
        {
            private readonly FlightRecorder owner;

            internal ActivePartPollSink(FlightRecorder owner)
            {
                this.owner = owner;
            }

            internal override string Tag => "Recorder";
            internal override List<PartEvent> Events => owner.PartEvents;
            internal override PartStateFlickerGate Flicker => owner.partStateFlicker;
            internal override Dictionary<uint, int> KerbalHelmets => owner.kerbalHelmets;
            internal override string EventSuffix() => "";
            internal override string DeployableBrokenSuffix(ModuleDeployablePart.DeployState ds) =>
                $" (deployable-broken edge, deployState={ds})";
            internal override string DeployableNoPoseRateKey() => "deployable-no-pose-animation";
            internal override string DeployableNoPoseNote() => "(deployable-no-pose-animation gate)";
            internal override string LabelSuffix(string label) => $" ({label})";
            internal override string VesselFirstLabelSuffix(string label) => $" ({label})";
            internal override string ConverterDepartureContext(Vessel v) => $"vessel pid={v.persistentId}";
            internal override string ClassificationMissDetail(PartModule module) =>
                $"; fields=[{DescribeModuleFields(module)}]";

            internal override string AnimateGenericMissDetail(ModuleAnimateGeneric module)
            {
                string fields = DescribeModuleFields(module);
                if (fields.Length > 200) fields = fields.Substring(0, 200) + "...";
                return $" anim='{module.animationName}'; fields=[{fields}]";
            }

            internal override string AnimateHeatEventSuffix(float normalizedHeat, string sourceField) =>
                $" heat={normalizedHeat.ToString("F2", CultureInfo.InvariantCulture)} src={sourceField ?? "<unknown>"}";

            internal override bool ShouldPollCachedModule(
                Part part, PartModule module, Vessel recordedVessel, ulong key, string family) =>
                owner.ShouldPollCachedModule(part, module, recordedVessel, key, family);
        }

        private ActivePartPollSink activePollSink;

        private PartPollSink ActivePollSink =>
            activePollSink ?? (activePollSink = new ActivePartPollSink(this));

        /// <summary>
        /// Detect parachute state transitions over the four states
        /// <see cref="ClassifyParachuteState"/> produces: 0=stowed/active, 1=semi-deployed,
        /// 2=deployed, 3=cut. Stowed is the map's implicit default and removes the entry.
        ///
        /// The four-state split exists so CUT -> STOWED (a stock EVA <c>Repack()</c>) is
        /// distinguishable from DEPLOYED -> CUT. Under the old three-state encoding both looked
        /// like "N -> 0" and both emitted ParachuteCut, so playback hid the cap forever and a
        /// repacked chute rendered as an empty can.
        ///
        /// Transition table:
        ///   Stowed        -> Semi/Deployed : ParachuteSemiDeployed / ParachuteDeployed
        ///   Semi          -> Deployed      : ParachuteDeployed
        ///   Semi/Deployed -> Cut           : ParachuteCut
        ///   Cut           -> Stowed        : ParachuteRepacked   (the fix)
        ///   Cut           -> Semi/Deployed : ParachuteSemiDeployed / ParachuteDeployed
        ///   Semi/Deployed -> Stowed        : ParachuteCut  (defensive; not a stock transition,
        ///                                    preserves the pre-split behaviour for that shape)
        ///   Stowed        -> Cut           : NO EVENT — see below
        ///   same -> same                   : null
        ///
        /// Stowed -> Cut is not a physical transition (stock reaches CUT only from SEMIDEPLOYED or
        /// DEPLOYED). It is what the FIRST observation of an already-cut chute looks like, because
        /// an unseen pid defaults to Stowed: a recording that starts mid-descent after a cut, or a
        /// background vessel that enters loaded state carrying a cut chute. Emitting ParachuteCut
        /// there would be a spurious event at segment start, so the state is recorded silently —
        /// which still leaves the later Cut -> Stowed repack detectable. The ghost's build-time
        /// pose is stowed-with-cap either way, so no visual is lost.
        /// </summary>
        internal static PartEvent? CheckParachuteTransition(
            uint partPersistentId, string partName, int newState, Dictionary<uint, int> stateMap, double ut)
        {
            int oldState;
            if (!stateMap.TryGetValue(partPersistentId, out oldState))
                oldState = ParachuteStateStowed;

            if (newState == oldState)
                return null;

            if (newState != ParachuteStateStowed)
                stateMap[partPersistentId] = newState;
            else
                stateMap.Remove(partPersistentId);

            PartEventType? eventType = ClassifyParachuteTransitionEvent(oldState, newState);
            if (!eventType.HasValue)
                return null;

            return new PartEvent
            {
                ut = ut,
                partPersistentId = partPersistentId,
                eventType = eventType.Value,
                partName = partName
            };
        }

        /// <summary>
        /// Pure transition-to-event-type half of <see cref="CheckParachuteTransition"/>, split out
        /// so the table above is testable without a dictionary. Returns null when the transition
        /// carries no visual (same state, or first sight of an already-cut chute).
        /// </summary>
        internal static PartEventType? ClassifyParachuteTransitionEvent(int oldState, int newState)
        {
            if (newState == oldState)
                return null;

            // Any arrival at a canopy-out state is a deploy, wherever it came from (including a
            // re-deploy straight out of Cut, which stock only allows after a Repack but which
            // costs nothing to tolerate here).
            if (newState == ParachuteStateSemiDeployed)
                return PartEventType.ParachuteSemiDeployed;
            if (newState == ParachuteStateDeployed)
                return PartEventType.ParachuteDeployed;

            if (newState == ParachuteStateCut)
            {
                // First observation of an already-cut chute — not a transition. See the remarks
                // on CheckParachuteTransition.
                if (oldState == ParachuteStateStowed)
                    return null;
                return PartEventType.ParachuteCut;
            }

            // newState == Stowed.
            if (oldState == ParachuteStateCut)
                return PartEventType.ParachuteRepacked;

            // Semi/Deployed -> Stowed: not a stock path, but keep the pre-split verdict.
            return PartEventType.ParachuteCut;
        }

        /// <summary>
        /// The per-canopy twin of <see cref="CheckParachuteTransition"/> for a RealChute module,
        /// whose part can carry several canopies that open and cut independently (RealChute's
        /// RC_cone_double: a main and a drogue). The map is keyed
        /// <see cref="EncodeEngineKey"/>(pid, canopy index) and holds only non-Stowed canopies;
        /// the transition table is the stock one (<see cref="ClassifyParachuteTransitionEvent"/>).
        /// The event carries the canopy index as <c>moduleIndex</c>, which playback routes to that
        /// canopy. An unknown state (<see cref="ParachuteStateUnknown"/>) changes nothing.
        /// </summary>
        internal static PartEvent? CheckRealChuteCanopyTransition(
            uint partPersistentId, int canopyIndex, string partName, int newState,
            Dictionary<ulong, int> stateMap, double ut)
        {
            if (stateMap == null || newState == ParachuteStateUnknown || canopyIndex < 0 || canopyIndex > 255)
                return null;
            ulong key = EncodeEngineKey(partPersistentId, canopyIndex);
            int oldState;
            if (!stateMap.TryGetValue(key, out oldState))
                oldState = ParachuteStateStowed;
            if (newState == oldState)
                return null;

            if (newState != ParachuteStateStowed)
                stateMap[key] = newState;
            else
                stateMap.Remove(key);

            PartEventType? eventType = ClassifyParachuteTransitionEvent(oldState, newState);
            if (!eventType.HasValue)
                return null;

            return new PartEvent
            {
                ut = ut,
                partPersistentId = partPersistentId,
                eventType = eventType.Value,
                partName = partName,
                moduleIndex = canopyIndex
            };
        }

        private void CheckParachuteState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            double ut = Planetarium.GetUniversalTime();
            PartStatePoller.PollParachutes(v, parachuteStates, ut, ActivePollSink);
            PartStatePoller.PollRealChuteCanopies(v, realChuteCanopyStates, ut, ActivePollSink);
        }

        internal static PartEvent? CheckJettisonTransition(
            uint partPersistentId, string partName, bool isJettisoned, HashSet<uint> jettisonedSet, double ut)
        {
            if (isJettisoned && jettisonedSet.Add(partPersistentId))
            {
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.ShroudJettisoned,
                    partName = partName
                };
            }

            return null;
        }

        internal static string[] ParseJettisonNames(string rawNames)
        {
            if (string.IsNullOrWhiteSpace(rawNames))
                return Array.Empty<string>();

            string[] split = rawNames.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (split.Length == 0)
                return Array.Empty<string>();

            var cleaned = new List<string>(split.Length);
            for (int i = 0; i < split.Length; i++)
            {
                string name = split[i].Trim();
                if (!string.IsNullOrEmpty(name))
                    cleaned.Add(name);
            }

            return cleaned.Count > 0 ? cleaned.ToArray() : Array.Empty<string>();
        }

        private void CheckJettisonState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollJettisons(v, jettisonedShrouds, jettisonNameRawCache,
                parsedJettisonNamesCache, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        /// <summary>
        /// S6: the BROKEN edge of the ModuleDeployablePart state machine, which the recorder
        /// skipped outright before P8 — a snapped solar panel replayed intact for the rest of
        /// the recording, forever, on every replay.
        ///
        /// WHAT STOCK DOES, decompiled (ModuleDeployablePart, KSP 1.12.5). On the live break,
        /// <c>breakPanels()</c> detaches the <c>panelBreakTransform</c> subtree into its own
        /// physics object and sets <c>deployState = BROKEN</c>: the panel flies off. On any
        /// later load, <c>startFSM()</c> simply does
        /// <c>panelBreakTransform.gameObject.SetActive(false)</c>. Either way the net look is
        /// the same and it is what playback reproduces: the subtree is GONE.
        /// <c>breakName</c> defaults to <c>pivotName</c> when the config leaves it empty.
        ///
        /// AND IT IS REVERSIBLE. <c>eventRepairExternal</c> is active exactly while BROKEN, and
        /// <c>DoRepair()</c> returns the part to RETRACTED (it re-instantiates a fresh subtree
        /// from the prefab; our ghost only ever hid its own, so a plain un-hide is the faithful
        /// inverse). That is why this is a reversible-family member rather than a permanent one.
        ///
        /// THE TWO ORDERING RULES, which are the whole reason this is a separate pure function
        /// with its own truth table:
        /// <list type="number">
        /// <item><description>ENTERING broken must SILENTLY drop the pid from
        /// <paramref name="extendedSet"/>. A panel breaks while extended — that is the only way
        /// it usually breaks — so leaving the set alone would make the NEXT poll of a
        /// no-longer-extended part emit a spurious <c>DeployableRetracted</c>, and playback
        /// would animate the panel politely folding up before hiding it.</description></item>
        /// <item><description>LEAVING broken (a repair) must emit <c>DeployableRetracted</c>
        /// EXPLICITLY. Stock lands on RETRACTED, and playback needs a positive instruction to
        /// un-hide the subtree and snap it stowed; without one the ghost would keep rendering
        /// the panel as missing even though the recording says it was repaired.</description></item>
        /// </list>
        ///
        /// Budget: 0-2 events per flight. A panel breaks at most once per mission in practice,
        /// and repairs need an EVA kerbal carrying repair kits.
        /// </summary>
        internal static PartEvent? CheckDeployableBrokenTransition(
            uint partPersistentId, string partName, bool isBroken,
            HashSet<uint> brokenSet, HashSet<uint> extendedSet, double ut)
        {
            bool wasBroken = brokenSet.Contains(partPersistentId);

            if (isBroken && !wasBroken)
            {
                brokenSet.Add(partPersistentId);
                // Rule 1: drop the extended flag WITHOUT emitting a retract for it.
                extendedSet?.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableBroken,
                    partName = partName
                };
            }

            if (!isBroken && wasBroken)
            {
                brokenSet.Remove(partPersistentId);
                // Rule 2: a repair lands on RETRACTED, and playback needs to be told so.
                // The pid is deliberately NOT added to extendedSet: RETRACTED is the
                // not-extended state, so the ordinary extended/retracted poll picks up from
                // here correctly on the next frame.
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableRetracted,
                    partName = partName
                };
            }

            return null;
        }

        internal static PartEvent? CheckDeployableTransition(
            uint partPersistentId, string partName, bool isExtended, HashSet<uint> extendedSet, double ut)
        {
            bool wasExtended = extendedSet.Contains(partPersistentId);

            if (isExtended && !wasExtended)
            {
                extendedSet.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableExtended,
                    partName = partName
                };
            }

            if (!isExtended && wasExtended)
            {
                extendedSet.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableRetracted,
                    partName = partName
                };
            }

            return null;
        }

        private void CheckDeployableState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollDeployables(v, brokenDeployables, extendedDeployables,
                Planetarium.GetUniversalTime(), ActivePollSink, cachedModPartModules);
        }

        /// <summary>
        /// S7: whether ANY <c>BaseConverter</c> on this part is currently running.
        ///
        /// Base-class keying, the same choice <see cref="RebuildHarvestConverterCache"/> makes and
        /// for the same reason: it covers <c>ModuleResourceHarvester</c>,
        /// <c>ModuleResourceConverter</c>, the asteroid / comet drills and modded derivatives with
        /// no module-name list to maintain. <c>BaseConverter.IsActivated</c> is a
        /// <c>[KSPField(isPersistant = true)] public bool</c> (verified by decompile, KSP 1.12.5),
        /// so it is readable, persistent and rails-safe.
        ///
        /// ANY rather than ALL because the visual is per-PART: one ModuleAnimationGroup drives one
        /// running animation on the part, so a single active converter is enough to make the drill
        /// spin. A Unity-destroyed module (a staged-away drill) counts as inactive.
        /// </summary>
        internal static bool IsAnyConverterActiveOnPart(Part p)
        {
            if (p?.Modules == null) return false;
            for (int m = 0; m < p.Modules.Count; m++)
            {
                if (p.Modules[m] is BaseConverter converter
                    && converter != null
                    && converter.IsActivated)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// S7: the per-part converter on/off edge, which produced NO PartEvent at all before P8 —
        /// so a mining base replayed with a dead-still drill and an ISRU that never moved, even
        /// though the recording knew the harvest was running (the vessel-scoped
        /// <see cref="PollHarvestActivity"/> window is a resource-attribution device and emits no
        /// part event).
        ///
        /// Playback turns these into the part's ModuleAnimationGroup RUNNING animation
        /// (RadialDrill's Drill_Running, the large ISRU's ProcessorLarge_running), driven as a pure
        /// function of elapsed recorded UT.
        ///
        /// Budget: 2 events per mining session. The state is a player toggle, not a continuous
        /// signal, so there is nothing to debounce.
        /// </summary>
        internal static PartEvent? CheckConverterTransition(
            uint partPersistentId, string partName, bool isActive,
            HashSet<uint> activeConverterParts, double ut)
        {
            bool wasActive = activeConverterParts.Contains(partPersistentId);

            if (isActive && !wasActive)
            {
                activeConverterParts.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.ConverterActivated,
                    partName = partName
                };
            }

            if (!isActive && wasActive)
            {
                activeConverterParts.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.ConverterDeactivated,
                    partName = partName
                };
            }

            return null;
        }

        /// <summary>
        /// Pure: the ConverterDeactivated stops for tracked running converter parts that are no
        /// longer on the recorded vessel. A running converter part that leaves by decouple,
        /// undock, EVA-construction detach or death gets no off edge from the poll (the poll
        /// walks only the vessel's own parts), so without a stop the recording reads the
        /// converter as running to its end and the tail-trim converter witness
        /// (<see cref="RecordingOptimizer.CountConvertersRunningAtEnd"/>) never lets the tail
        /// trim. The part's own new recording seeds its running state from the live part.
        ///
        /// Removes every departed pid from <paramref name="activeConverterParts"/>. The part
        /// name comes from the latest event in <paramref name="recordedEvents"/> naming that
        /// pid ("unknown" when none). Stops are returned in pid order so the output is
        /// deterministic. Returns an empty list when nothing departed or when
        /// <paramref name="presentPartPids"/> is empty (a vessel read with no parts proves
        /// nothing about departure).
        /// </summary>
        internal static List<PartEvent> CollectDepartedConverterStops(
            HashSet<uint> activeConverterParts, HashSet<uint> presentPartPids,
            List<PartEvent> recordedEvents, double ut)
        {
            var stops = new List<PartEvent>();
            if (activeConverterParts == null || activeConverterParts.Count == 0
                || presentPartPids == null || presentPartPids.Count == 0)
                return stops;

            List<uint> departed = null;
            foreach (uint pid in activeConverterParts)
            {
                if (presentPartPids.Contains(pid)) continue;
                if (departed == null) departed = new List<uint>();
                departed.Add(pid);
            }
            if (departed == null)
                return stops;

            departed.Sort();
            for (int d = 0; d < departed.Count; d++)
            {
                uint pid = departed[d];
                activeConverterParts.Remove(pid);

                string name = null;
                bool destroyed = false;
                if (recordedEvents != null)
                {
                    for (int i = recordedEvents.Count - 1; i >= 0; i--)
                    {
                        if (recordedEvents[i].partPersistentId != pid) continue;
                        if (recordedEvents[i].eventType == PartEventType.Destroyed)
                            destroyed = true;
                        // A repaint's name field holds the paint.
                        if (name == null && recordedEvents[i].eventType != PartEventType.PartRepainted
                            && !string.IsNullOrEmpty(recordedEvents[i].partName))
                            name = recordedEvents[i].partName;
                    }
                }

                // A destroyed part already ends its run (Destroyed is final for the tail-trim
                // witness); a second edge would only read as a player toggle to the idle-on-pad
                // veto (ParsekFlight.CountPlayerConverterToggles).
                if (destroyed)
                    continue;

                stops.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = pid,
                    eventType = PartEventType.ConverterDeactivated,
                    partName = name ?? "unknown"
                });
            }

            return stops;
        }

        /// <summary>
        /// Live half shared by the flight and background converter polls: when fewer tracked
        /// running converter pids were seen on the vessel this poll than the tracking set holds,
        /// collects the vessel's part pids and appends a stop for each departed one (see
        /// <see cref="CollectDepartedConverterStops"/>). The common case (nothing departed) costs
        /// one integer compare. Logs one Info line per departure poll (bounded: departures are
        /// rare structural events).
        /// </summary>
        internal static int AppendDepartedConverterStops(
            Vessel v, HashSet<uint> activeConverterParts, int presentActiveCount,
            List<PartEvent> recordedEvents, double ut, string logTag, string context)
        {
            if (activeConverterParts == null || presentActiveCount >= activeConverterParts.Count)
                return 0;
            if (v == null || v.parts == null || v.parts.Count == 0 || recordedEvents == null)
                return 0;

            var present = new HashSet<uint>();
            for (int i = 0; i < v.parts.Count; i++)
                if (v.parts[i] != null) present.Add(v.parts[i].persistentId);

            return AppendDepartedConverterStopsCore(
                activeConverterParts, present, recordedEvents, ut, logTag, context);
        }

        /// <summary>
        /// Testable core of <see cref="AppendDepartedConverterStops"/>: appends the stops from
        /// <see cref="CollectDepartedConverterStops"/> to <paramref name="recordedEvents"/> and
        /// logs one Info summary when any were written. Returns the number written.
        /// </summary>
        internal static int AppendDepartedConverterStopsCore(
            HashSet<uint> activeConverterParts, HashSet<uint> presentPartPids,
            List<PartEvent> recordedEvents, double ut, string logTag, string context)
        {
            if (recordedEvents == null)
                return 0;
            List<PartEvent> stops = CollectDepartedConverterStops(
                activeConverterParts, presentPartPids, recordedEvents, ut);
            if (stops.Count == 0)
                return 0;

            recordedEvents.AddRange(stops);
            var pids = new System.Text.StringBuilder();
            for (int i = 0; i < stops.Count; i++)
            {
                if (i > 0) pids.Append(',');
                pids.Append(stops[i].partPersistentId.ToString(CultureInfo.InvariantCulture));
            }
            ParsekLog.Info(logTag,
                $"Converter part(s) left the vessel while running: {context} " +
                $"stopped={stops.Count.ToString(CultureInfo.InvariantCulture)} pids=[{pids}] " +
                $"ut={ut.ToString("F2", CultureInfo.InvariantCulture)} " +
                $"(ConverterDeactivated written so this recording no longer reads them as running)");
            return stops.Count;
        }

        /// <summary>
        /// S7 flight-side poll. DELIBERATELY SEPARATE from the harvest-window machinery
        /// (<see cref="PollHarvestActivity"/>), which is vessel-scoped, owns rails-entry /
        /// rails-exit funnels and exists to attribute harvested resources. This one is per-PART and
        /// needs none of that: the background recorder gets the identical wrapper with no window
        /// bookkeeping to replicate.
        /// </summary>
        private void CheckConverterState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollConverters(
                v, activeConverterParts, runningConverters, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        /// <summary>
        /// Whether ANY stock <c>ModuleWheelDamage</c> on this part is broken. <c>isDamaged</c> is a
        /// <c>[KSPField(isPersistant = true)] public bool</c> (decompiled, KSP 1.12.5), so it is
        /// readable on any loaded part and rides the vessel snapshot too. Stock fires no GameEvent
        /// on the break itself (<c>SetDamaged(true)</c> fires <c>onPartRepaired</c>, oddly, and the
        /// repair fires <c>onWheelRepaired</c>), so the flag is POLLED, the same way the deployable
        /// BROKEN edge is. A Unity-destroyed module reads as intact.
        /// </summary>
        internal static bool IsAnyWheelDamagedOnPart(Part p)
        {
            if (p?.Modules == null) return false;
            for (int m = 0; m < p.Modules.Count; m++)
            {
                if (p.Modules[m] is ModuleWheels.ModuleWheelDamage damage
                    && damage != null
                    && damage.isDamaged)
                {
                    return true;
                }
                if (IsBrokenKspWheel(p.Modules[m])) return true;
            }
            return false;
        }

        /// <summary>By name, not stock's Modules.Contains, which reads a class id a module has only once it ran.</summary>
        internal static bool HasKspWheel(Part p)
        {
            if (p?.Modules == null) return false;
            for (int m = 0; m < p.Modules.Count; m++)
                if (p.Modules[m] != null && p.Modules[m].moduleName == KspWheelModule.BaseModuleName) return true;
            return false;
        }

        /// <summary>A KSPWheel wheel its own damage rules broke; its base module says so.</summary>
        private static bool IsBrokenKspWheel(PartModule module)
            => module != null && module.moduleName == KspWheelModule.BaseModuleName
                && KspWheelModule.IsBrokenState(module.Fields?[KspWheelModule.StateField]?.GetValue(module) as string);

        /// <summary>
        /// The wheel break / repair edge. A plain reversible two-state signal, per PART: stock
        /// swaps two named transforms (<c>undamagedTransformName</c> off, <c>damagedTransformName</c>
        /// on) and the EVA repair swaps them back. Nothing else in the recorder reads this set, so
        /// unlike the deployable BROKEN edge there is no precedence dance with another family.
        ///
        /// Budget: 0-2 events per wheel per flight. A wheel breaks from an over-stress or a hard
        /// landing, and a repair needs an engineer on EVA carrying repair kits.
        /// </summary>
        internal static PartEvent? CheckWheelDamageTransition(
            uint partPersistentId, string partName, bool isDamaged,
            HashSet<uint> damagedSet, double ut)
        {
            if (damagedSet == null) return null;
            bool wasDamaged = damagedSet.Contains(partPersistentId);

            if (isDamaged && !wasDamaged)
            {
                damagedSet.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.WheelBroken,
                    partName = partName
                };
            }

            if (!isDamaged && wasDamaged)
            {
                damagedSet.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.WheelRepaired,
                    partName = partName
                };
            }

            return null;
        }

        /// <summary>Flight-side wheel damage poll. The background recorder has the twin wrapper.</summary>
        private void CheckWheelDamageState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollWheelDamage(v, damagedWheelParts, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        /// <summary>
        /// S4: the EVA jetpack's deploy / stow edge.
        ///
        /// <c>KerbalEVA.JetpackDeployed</c> is a clean two-state player action, so this is a plain
        /// edge with no debounce. It IS a <c>[KSPField(isPersistant = true)]</c> — so it also rides
        /// the quicksave, which is why a ghost spawned from a snapshot can read the pose without an
        /// event. The event is what makes the CHANGE visible mid-recording.
        /// </summary>
        internal static PartEvent? CheckEvaJetpackTransition(
            uint partPersistentId, string partName, bool deployed,
            HashSet<uint> jetpackDeployedParts, double ut)
        {
            bool wasDeployed = jetpackDeployedParts.Contains(partPersistentId);

            if (deployed && !wasDeployed)
            {
                jetpackDeployedParts.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.EvaJetpackDeployed,
                    partName = partName
                };
            }

            if (!deployed && wasDeployed)
            {
                jetpackDeployedParts.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.EvaJetpackStowed,
                    partName = partName
                };
            }

            return null;
        }

        /// <summary>
        /// S4: the EVA ragdoll edge. <c>KerbalEVA.isRagdoll</c> is set in the FSM's ragdoll-enter
        /// state and cleared on the timed recover-complete event (decompiled, KSP 1.12.5), so it is
        /// a clean edge that needs no debounce either.
        ///
        /// EVENTS ONLY, and that asymmetry is deliberate rather than unfinished: the ragdoll POSE is
        /// a physics outcome with no animation clip to sample, so a replayed pose would be invention
        /// rather than recording. What the events buy is real: they gate the thrust plume (a
        /// tumbling kerbal is not flying) and they mark the timeline.
        /// </summary>
        internal static PartEvent? CheckEvaRagdollTransition(
            uint partPersistentId, string partName, bool ragdoll,
            HashSet<uint> ragdollParts, double ut)
        {
            bool wasRagdoll = ragdollParts.Contains(partPersistentId);

            if (ragdoll && !wasRagdoll)
            {
                ragdollParts.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.EvaRagdollStarted,
                    partName = partName
                };
            }

            if (!ragdoll && wasRagdoll)
            {
                ragdollParts.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.EvaRagdollEnded,
                    partName = partName
                };
            }

            return null;
        }

        /// <summary>
        /// S4: the EVA jetpack THRUST edge, debounced by run LENGTH in game time: a run is
        /// recorded only once it has lasted <see cref="EvaThrustMinRunSeconds"/> (0.2 s, owner
        /// ruling 2026-12-20).
        ///
        /// WHY THIS ONE NEEDS A DEBOUNCE WHILE THE OTHER TWO DO NOT.
        /// <c>KerbalEVA.JetpackIsThrusting</c> is not a state a player sets — it is RECOMPUTED every
        /// FixedUpdate as <c>fuelFlowRate &gt; PropellantConsumption / 2 * thrustPercentage * 0.01</c>
        /// (decompiled, KSP 1.12.5). A single tap of a translation key, or fuel flow hovering at the
        /// comparison boundary, flips it on and off across consecutive frames. Recorded raw, one
        /// kerbal nudging himself into a hatch would write dozens of start/stop pairs, which is
        /// exactly the noise the RCS debounce exists to filter. It used the RCS frame threshold (8
        /// frames, about 0.16 s at 50 Hz) until the owner set the limit at 0.2 s of game time
        /// instead, so it no longer depends on the physics step.
        ///
        /// A run counts on the thrusting frame whose UT is at least the minimum past the run's
        /// first frame (the start is emitted then), or, for a run that ends first, at its idle frame
        /// when the idle frame's UT is at least the minimum past the first frame (start and stop are
        /// emitted together). So a run of exactly 0.2 s is kept and a shorter one is dropped whole.
        ///
        /// Binary rather than power-valued: a jetpack has no throttle a player can set, so
        /// <c>value = 1.0</c> on the start event says "full", and the plume needs no magnitude.
        ///
        /// Budget: 2 events per sustained thrust burst.
        ///
        /// THE START IS STAMPED AT THE RUN'S FIRST THRUSTING FRAME, not at the frame the debounce
        /// confirms it (todo GHOST-EVA-JETPACK-PUFFS-INVISIBLE). The debounce decides WHETHER a run
        /// is a burst; it must not move WHEN the burst began. Stamping the confirming frame cut the
        /// first ~0.16 s off every burst, so a player's 0.2 to 0.3 s tap replayed as a 16 to 108 ms
        /// burst the ghost could not show. <paramref name="thrustRunStartUTs"/> holds the first
        /// frame's UT from the 0 -> 1 count edge until the run ends (or is filtered);
        /// <paramref name="thrustFrameCounts"/> marks the run as open. The backdated
        /// event lands before events appended during the run's first frames, which is safe: every
        /// stop, flush and append sorts the list stably by UT (<c>StableSortPartEventsByUT</c>), and
        /// the run cannot predate the recording, because the counts and run starts are cleared at
        /// every recording start, promotion and rails transition.
        /// </summary>
        internal static void ProcessEvaThrustDebounce(
            uint partPersistentId, string partName, bool thrusting, double ut,
            Dictionary<uint, int> thrustFrameCounts, Dictionary<uint, double> thrustRunStartUTs,
            HashSet<uint> thrustingParts, List<PartEvent> events)
        {
            if (thrusting)
            {
                int count;
                thrustFrameCounts.TryGetValue(partPersistentId, out count);
                count++;
                thrustFrameCounts[partPersistentId] = count;

                double runStartUT;
                if (count == 1 || !thrustRunStartUTs.TryGetValue(partPersistentId, out runStartUT))
                {
                    // The run's first frame (or a run whose start was never seen, which then starts
                    // here rather than nowhere).
                    runStartUT = ut;
                    thrustRunStartUTs[partPersistentId] = ut;
                }

                // Only the first frame past the minimum emits (the set Add fails after it). Past it
                // there is nothing to say: unlike RCS there is no continuous power to re-report.
                if (IsEvaThrustRunLongEnough(runStartUT, ut)
                    && thrustingParts.Add(partPersistentId))
                {
                    events.Add(new PartEvent
                    {
                        ut = runStartUT,
                        partPersistentId = partPersistentId,
                        eventType = PartEventType.EvaJetpackThrustStarted,
                        partName = partName,
                        value = 1f
                    });
                }
                return;
            }

            if (!thrustFrameCounts.ContainsKey(partPersistentId))
                return;

            double startUT;
            bool hasStart = thrustRunStartUTs.TryGetValue(partPersistentId, out startUT);
            thrustFrameCounts.Remove(partPersistentId);
            // The run is over either way (a burst's end or a filtered micro-tap), so the next run
            // is stamped at ITS first frame, never at this one's.
            thrustRunStartUTs.Remove(partPersistentId);

            if (thrustingParts.Remove(partPersistentId))
            {
                events.Add(EvaThrustStopEvent(partPersistentId, partName, ut));
                return;
            }

            // A run that reached the minimum only at its idle frame (exactly 0.2 s, or a frame
            // stretched past it): its start was never emitted, so both edges go in now.
            if (hasStart && IsEvaThrustRunLongEnough(startUT, ut))
            {
                events.Add(new PartEvent
                {
                    ut = startUT,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.EvaJetpackThrustStarted,
                    partName = partName,
                    value = 1f
                });
                events.Add(EvaThrustStopEvent(partPersistentId, partName, ut));
            }
            // Otherwise a filtered micro-tap: nothing is emitted.
        }

        /// <summary>True when a thrust run from <paramref name="runStartUT"/> has lasted at least
        /// <see cref="EvaThrustMinRunSeconds"/> of game time by <paramref name="ut"/>.</summary>
        internal static bool IsEvaThrustRunLongEnough(double runStartUT, double ut)
            => ut - runStartUT >= EvaThrustMinRunSeconds - EvaThrustMinRunToleranceSeconds;

        private static PartEvent EvaThrustStopEvent(uint partPersistentId, string partName, double ut)
            => new PartEvent
            {
                ut = ut,
                partPersistentId = partPersistentId,
                eventType = PartEventType.EvaJetpackThrustStopped,
                partName = partName
            };

        /// <summary>
        /// S4 flight-side poll for the three KerbalEVA signals.
        ///
        /// TYPED CASTS, not reflection, and the reason is measurable: of the three members only
        /// <c>JetpackDeployed</c> carries <c>[KSPField]</c> — <c>JetpackIsThrusting</c> and
        /// <c>isRagdoll</c> are plain public fields (decompiled, KSP 1.12.5). A
        /// <c>module.Fields</c> walk, which is how the recorder reads modules whose types it cannot
        /// reference, sees only KSPFields and would have silently missed two of the three.
        ///
        /// The <c>v.isEVA</c> gate is what keeps this free: a rocket pays one bool read per frame
        /// and never walks its parts. EVA vessels ARE recorded — the VesselType.EVA filters
        /// elsewhere in this file are docking-ANCHOR-candidate filters, not recording gates (they
        /// also exclude LANDED / SPLASHED / PRELAUNCH, which no recording gate would).
        /// </summary>
        private void CheckEvaState(Vessel v)
        {
            if (v == null || !v.isEVA || v.parts == null) return;

            double ut = Planetarium.GetUniversalTime();
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var eva = p.FindModuleImplementing<KerbalEVA>();
                if (eva == null) continue;

                string partName = p.partInfo?.name ?? "unknown";
                uint pid = p.persistentId;

                var jetpackEvt = CheckEvaJetpackTransition(
                    pid, partName, eva.JetpackDeployed, jetpackDeployedParts, ut);
                if (jetpackEvt.HasValue)
                {
                    PartEvents.Add(jetpackEvt.Value);
                    ParsekLog.Verbose("Recorder", $"Part event: {jetpackEvt.Value.eventType} '{partName}' pid={pid} (eva)");
                }

                var ragdollEvt = CheckEvaRagdollTransition(
                    pid, partName, eva.isRagdoll, ragdollParts, ut);
                if (ragdollEvt.HasValue)
                {
                    PartEvents.Add(ragdollEvt.Value);
                    ParsekLog.Verbose("Recorder", $"Part event: {ragdollEvt.Value.eventType} '{partName}' pid={pid} (eva)");
                }

                EvaMotionPoll.Poll(eva, pid, partName, ut, evaMotionTracks, PartEvents, "Recorder");

                CheckHeldPart(v, p, eva, ut);

                reusableEventBuffer.Clear();
                ProcessEvaThrustDebounce(
                    pid, partName, eva.JetpackIsThrusting, ut,
                    evaThrustFrameCounts, evaThrustRunStartUTs, thrustingJetpackParts,
                    reusableEventBuffer);
                for (int e = 0; e < reusableEventBuffer.Count; e++)
                {
                    PartEvents.Add(reusableEventBuffer[e]);
                    ParsekLog.Verbose("Recorder", $"Part event: {reusableEventBuffer[e].eventType} '{partName}' " +
                        $"pid={pid} ut={reusableEventBuffer[e].ut:F3} (eva thrust, minRun={EvaThrustMinRunSeconds:F1}s)");
                }
            }
        }

        internal static PartEvent? CheckLightTransition(
            uint partPersistentId, string partName, bool isOn, HashSet<uint> lightsOnSet, double ut)
        {
            bool wasOn = lightsOnSet.Contains(partPersistentId);

            if (isOn && !wasOn)
            {
                lightsOnSet.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.LightOn,
                    partName = partName
                };
            }

            if (!isOn && wasOn)
            {
                lightsOnSet.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.LightOff,
                    partName = partName
                };
            }

            return null;
        }

        internal static void CheckLightBlinkTransition(
            uint partPersistentId, string partName, bool isBlinking, float blinkRate,
            HashSet<uint> blinkingSet, Dictionary<uint, float> blinkRateMap, double ut,
            List<PartEvent> events)
        {
            bool wasBlinking = blinkingSet.Contains(partPersistentId);
            float safeBlinkRate = blinkRate > 0f ? blinkRate : 1f;

            if (isBlinking && !wasBlinking)
            {
                blinkingSet.Add(partPersistentId);
                blinkRateMap[partPersistentId] = safeBlinkRate;
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.LightBlinkEnabled,
                    partName = partName,
                    value = safeBlinkRate
                });
                return;
            }

            if (!isBlinking && wasBlinking)
            {
                blinkingSet.Remove(partPersistentId);
                blinkRateMap.Remove(partPersistentId);
                events.Add(new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.LightBlinkDisabled,
                    partName = partName
                });
                return;
            }

            if (isBlinking && wasBlinking)
            {
                float lastRate;
                if (!blinkRateMap.TryGetValue(partPersistentId, out lastRate))
                    lastRate = safeBlinkRate;

                if (Math.Abs(safeBlinkRate - lastRate) >= 0.01f)
                {
                    blinkRateMap[partPersistentId] = safeBlinkRate;
                    events.Add(new PartEvent
                    {
                        ut = ut,
                        partPersistentId = partPersistentId,
                        eventType = PartEventType.LightBlinkRate,
                        partName = partName,
                        value = safeBlinkRate
                    });
                }
            }
        }

        internal static PartEvent? CheckLadderTransition(
            ulong key, uint partPersistentId, string partName, bool isExtended,
            HashSet<ulong> deployedSet, double ut, int moduleIndex)
        {
            bool wasExtended = deployedSet.Contains(key);

            if (isExtended && !wasExtended)
            {
                deployedSet.Add(key);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableExtended,
                    partName = partName,
                    moduleIndex = moduleIndex
                };
            }

            if (!isExtended && wasExtended)
            {
                deployedSet.Remove(key);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableRetracted,
                    partName = partName,
                    moduleIndex = moduleIndex
                };
            }

            return null;
        }

        internal static PartEvent? CheckAnimationGroupTransition(
            ulong key, uint partPersistentId, string partName, bool isDeployed,
            HashSet<ulong> deployedSet, double ut, int moduleIndex)
        {
            bool wasDeployed = deployedSet.Contains(key);

            if (isDeployed && !wasDeployed)
            {
                deployedSet.Add(key);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableExtended,
                    partName = partName,
                    moduleIndex = moduleIndex
                };
            }

            if (!isDeployed && wasDeployed)
            {
                deployedSet.Remove(key);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.DeployableRetracted,
                    partName = partName,
                    moduleIndex = moduleIndex
                };
            }

            return null;
        }

        internal static PartEvent? CheckAnimateHeatTransition(
            ulong key, uint partPersistentId, string partName,
            float normalizedHeat,
            Dictionary<ulong, HeatLevel> levelMap, double ut, int moduleIndex)
        {
            HeatLevel current;
            if (!levelMap.TryGetValue(key, out current))
                current = HeatLevel.Cold;

            // Determine target level with hysteresis gaps:
            // Cold-Medium: rise at 0.40, fall at 0.35 (gap [0.35, 0.40) preserves current)
            // Medium-Hot:  rise at 0.80, fall at 0.75 (gap [0.75, 0.80) preserves current)
            HeatLevel target;
            if (normalizedHeat >= AnimateHeatHotThreshold)
                target = HeatLevel.Hot;
            else if (normalizedHeat >= AnimateHeatMediumThreshold)
            {
                // In the Medium zone — but check if falling from Hot with hysteresis
                if (current == HeatLevel.Hot && normalizedHeat >= AnimateHeatHotFallbackThreshold)
                    target = HeatLevel.Hot; // stay Hot in [0.75, 0.80) gap
                else
                    target = HeatLevel.Medium;
            }
            else if (normalizedHeat >= AnimateHeatMediumFallbackThreshold)
            {
                // In the hysteresis gap [0.35, 0.40) — keep current level
                target = current;
            }
            else
                target = HeatLevel.Cold;

            if (target == current)
                return null;

            levelMap[key] = target;

            PartEventType eventType;
            switch (target)
            {
                case HeatLevel.Hot:
                    eventType = PartEventType.ThermalAnimationHot;
                    break;
                case HeatLevel.Medium:
                    eventType = PartEventType.ThermalAnimationMedium;
                    break;
                default:
                    eventType = PartEventType.ThermalAnimationCold;
                    break;
            }

            return new PartEvent
            {
                ut = ut,
                partPersistentId = partPersistentId,
                eventType = eventType,
                partName = partName,
                value = normalizedHeat,
                moduleIndex = moduleIndex
            };
        }

        private void CheckLightState(Vessel v)
        {
            PartStatePoller.PollLights(v, lightsOn, blinkingLights, lightBlinkRates, reusableEventBuffer,
                Planetarium.GetUniversalTime(), ActivePollSink);
        }

        /// <summary>
        /// Reflection probe half: hands the module to the pure
        /// <see cref="TryClassifyRetractableLadderStateFromFieldValues{TFields}"/> core, which owns
        /// the probed field names and the fallback order.
        /// </summary>
        internal static bool TryClassifyRetractableLadderState(
            PartModule ladderModule, out bool isDeployed, out bool isRetracted)
        {
            isDeployed = false;
            isRetracted = false;
            if (ladderModule == null) return false;

            return TryClassifyRetractableLadderStateFromFieldValues(
                new LegacyPartModuleFieldValues(ladderModule), out isDeployed, out isRetracted);
        }

        /// <summary>
        /// Reflection probe half: hands the module to the pure
        /// <see cref="TryClassifyAnimationGroupStateFromFieldValues{TFields}"/> core.
        /// </summary>
        internal static bool TryClassifyAnimationGroupState(
            PartModule animationGroupModule, out bool isDeployed, out bool isRetracted)
        {
            isDeployed = false;
            isRetracted = false;
            if (animationGroupModule == null) return false;

            return TryClassifyAnimationGroupStateFromFieldValues(
                new LegacyPartModuleFieldValues(animationGroupModule),
                out isDeployed, out isRetracted);
        }

        /// <summary>
        /// Reflection probe half: reads the typed animTime off the module and hands both it and the
        /// module to the pure <see cref="TryClassifyAnimateGenericStateFromFieldValues{TFields}"/> core.
        /// </summary>
        internal static bool TryClassifyAnimateGenericState(
            ModuleAnimateGeneric animateModule, out bool isDeployed, out bool isRetracted)
        {
            isDeployed = false;
            isRetracted = false;
            if (animateModule == null) return false;

            return TryClassifyAnimateGenericStateFromFieldValues(
                new LegacyPartModuleFieldValues(animateModule), animateModule.animTime,
                out isDeployed, out isRetracted,
                ResolveAnimateGenericDeployLimitStop(animateModule.allowDeployLimit, animateModule.deployPercent,
                    animateModule.revClampPercent, animateModule.revClampSpeed));
        }

        /// <summary>
        /// Reflection probe half: hands the module to the pure
        /// <see cref="TryClassifyAeroSurfaceStateFromFieldValues{TFields}"/> core.
        /// </summary>
        internal static bool TryClassifyAeroSurfaceState(
            PartModule aeroSurfaceModule, out bool isDeployed, out bool isRetracted)
        {
            isDeployed = false;
            isRetracted = false;
            if (aeroSurfaceModule == null) return false;

            return TryClassifyAeroSurfaceStateFromFieldValues(
                new PartModuleFieldValues(aeroSurfaceModule), out isDeployed, out isRetracted);
        }

        internal static bool TryClassifyControlSurfaceState(
            PartModule controlSurfaceModule, out bool isDeployed, out bool isRetracted)
        {
            // ModuleControlSurface exposes similar fields/deflection semantics to ModuleAeroSurface.
            return TryClassifyAeroSurfaceState(controlSurfaceModule, out isDeployed, out isRetracted);
        }

        /// <summary>
        /// Reflection probe half: hands the module to the pure
        /// <see cref="TryClassifyRobotArmScannerStateFromFieldValues{TFields}"/> core.
        /// </summary>
        internal static bool TryClassifyRobotArmScannerState(
            PartModule robotArmScannerModule, out bool isDeployed, out bool isRetracted)
        {
            isDeployed = false;
            isRetracted = false;
            if (robotArmScannerModule == null) return false;

            return TryClassifyRobotArmScannerStateFromFieldValues(
                new PartModuleFieldValues(robotArmScannerModule), out isDeployed, out isRetracted);
        }

        /// <summary>
        /// Reflection probe half: hands the module to the pure
        /// <see cref="TryClassifyAnimateHeatFromFieldValues{TFields}"/> core.
        /// </summary>
        internal static bool TryClassifyAnimateHeatState(
            PartModule animateHeatModule, out float normalizedHeat, out string sourceField)
        {
            normalizedHeat = 0f;
            sourceField = null;
            if (animateHeatModule == null) return false;

            return TryClassifyAnimateHeatFromFieldValues(
                new PartModuleFieldValues(animateHeatModule), out normalizedHeat, out sourceField);
        }

        private static bool TryGetModuleBoolField(PartModule module, string fieldName, out bool value)
        {
            value = false;
            if (module == null || module.Fields == null || string.IsNullOrEmpty(fieldName))
                return false;

            try
            {
                BaseField field = module.Fields[fieldName];
                if (field == null)
                    return false;

                object raw = field.GetValue(module);
                if (raw == null)
                    return false;

                if (raw is bool)
                {
                    value = (bool)raw;
                    return true;
                }

                string text = raw.ToString();
                bool parsedBool;
                if (bool.TryParse(text, out parsedBool))
                {
                    value = parsedBool;
                    return true;
                }

                int parsedInt;
                if (int.TryParse(text, out parsedInt))
                {
                    value = parsedInt != 0;
                    return true;
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private static bool TryGetModuleStringField(PartModule module, string fieldName, out string value)
        {
            value = null;
            if (module == null || module.Fields == null || string.IsNullOrEmpty(fieldName))
                return false;

            try
            {
                BaseField field = module.Fields[fieldName];
                if (field == null)
                    return false;

                object raw = field.GetValue(module);
                if (raw == null)
                    return false;

                value = raw.ToString();
                return !string.IsNullOrWhiteSpace(value);
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("Recorder", $"string-field-{fieldName}",
                    $"TryGetModuleStringField exception for '{fieldName}' on {module.GetType().Name}: {ex.Message}");
                return false;
            }
        }

        internal static PartEvent? CheckGearTransition(
            uint partPersistentId, string partName, bool isDeployed, HashSet<uint> deployedSet, double ut)
        {
            bool wasDeployed = deployedSet.Contains(partPersistentId);

            if (isDeployed && !wasDeployed)
            {
                deployedSet.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.GearDeployed,
                    partName = partName
                };
            }

            if (!isDeployed && wasDeployed)
            {
                deployedSet.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.GearRetracted,
                    partName = partName
                };
            }

            return null;
        }

        private void CheckGearState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollGear(v, deployedGear, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        internal static PartEvent? CheckCargoBayTransition(
            uint partPersistentId, string partName, bool isOpen,
            HashSet<uint> openSet, double ut)
        {
            bool wasOpen = openSet.Contains(partPersistentId);

            if (isOpen && !wasOpen)
            {
                openSet.Add(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.CargoBayOpened,
                    partName = partName
                };
            }

            if (!isOpen && wasOpen)
            {
                openSet.Remove(partPersistentId);
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.CargoBayClosed,
                    partName = partName
                };
            }

            return null;
        }

        private void CheckCargoBayState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollCargoBays(v, openCargoBays, loggedCargoBayDeployIndexIssues,
                loggedCargoBayAnimationIssues, loggedCargoBayClosedPositionIssues,
                Planetarium.GetUniversalTime(), ActivePollSink, deployLimitPoll);
        }

        private void CheckLadderState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollLadders(v, deployedLadders, loggedLadderClassificationMisses,
                Planetarium.GetUniversalTime(), ActivePollSink);
        }

        private void CheckAnimationGroupState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollAnimationGroups(v, deployedAnimationGroups,
                loggedAnimationGroupClassificationMisses, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        private void CheckAeroSurfaceState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollAeroSurfaces(v, deployedAeroSurfaceModules,
                loggedAeroSurfaceClassificationMisses, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        private void CheckControlSurfaceState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollControlSurfaces(v, deployedControlSurfaceModules,
                loggedControlSurfaceClassificationMisses, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        private void CheckRobotArmScannerState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollRobotArmScanners(v, deployedRobotArmScannerModules,
                loggedRobotArmScannerClassificationMisses, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        /// <summary>
        /// Returns true if the part has a dedicated animation handler module (deployable, gear,
        /// cargo bay, ladder, animation group, aero/control surface, or robot arm).
        /// Parts with dedicated handlers are skipped by CheckAnimateGenericState to avoid duplicate events.
        /// ModuleAnimateHeat is deliberately NOT one: it is a ModuleAnimationSetter that drives its
        /// own heat clip (animName, set from ThermalAnim) and owns no ModuleAnimateGeneric, so a
        /// standalone ModuleAnimateGeneric beside it (the jet engines' thrust reversers,
        /// TF1ThrustReverser / TF2ThrustReverser next to TF1Heat / TF2Heat) is polled here while
        /// CheckAnimateHeatState keeps the heat clip (todo THRUST-REVERSER-NOT-RECORDED).
        /// </summary>
        internal static bool HasDedicatedAnimateHandler(Part p)
        {
            return p.FindModuleImplementing<ModuleCargoBay>() != null || HasDedicatedAnimateHandlerBesideBay(p);
        }

        /// <summary><see cref="HasDedicatedAnimateHandler"/> without the cargo bay.</summary>
        private static bool HasDedicatedAnimateHandlerBesideBay(Part p)
        {
            return p.FindModuleImplementing<ModuleDeployablePart>() != null || HasFixedDeployHandler(p);
        }

        /// <summary>
        /// A handler that always plays a clip: gear, ladder, animation group, arm. A control surface or
        /// airbrake is none (<see cref="HasDeploySurface"/>): it turns its own transform, and an animation
        /// beside it is another motion with a button of its own (a wing that folds).
        /// </summary>
        private static bool HasFixedDeployHandler(Part p)
        {
            if (p.FindModuleImplementing<ModuleWheels.ModuleWheelDeployment>() != null) return true;

            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module == null) continue;
                if (string.Equals(module.moduleName, "RetractableLadder", StringComparison.Ordinal)) return true;
                if (string.Equals(module.moduleName, "ModuleAnimationGroup", StringComparison.Ordinal)) return true;
                if (string.Equals(module.moduleName, "ModuleRobotArmScanner", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>Whether the part has a stock control surface or airbrake, by the names their pollers read.</summary>
        private static bool HasDeploySurface(Part p)
        {
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module == null) continue;
                if (string.Equals(module.moduleName, "ModuleAeroSurface", StringComparison.Ordinal)
                    || string.Equals(module.moduleName, "ModuleControlSurface", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a stock module moves the part's deploy pose, so a covered mod deploy module gives way
        /// to it. Not every <see cref="HasDedicatedAnimateHandler"/> does: a cargo bay moves only
        /// through a ModuleAnimateGeneric (a shroud section's bay names its decoupler), and a
        /// ModuleDeployablePart with no clip or a placeholder one only tracks.
        /// </summary>
        internal static bool StockPosesDeploy(Part p)
        {
            if (HasFixedDeployHandler(p) || HasDeploySurface(p)) return true;
            if (p.FindModuleImplementing<ModuleCargoBay>() != null
                && p.FindModuleImplementing<ModuleAnimateGeneric>() != null) return true;
            var deployable = p.FindModuleImplementing<ModuleDeployablePart>();
            return deployable != null && !PartStateSeeder.DeployableHasNoPoseAnimation(deployable.animationName)
                && !IsPlaceholderClip(deployable.animationName);
        }

        /// <summary>
        /// Pure: a clip that is there only because ModuleDeployablePart wants one to track with. The
        /// Bluedog scan platforms name theirs "dummy" and "dummy_animation", and in their models those
        /// turn one empty object. By name, so the live part and the prefab give one answer.
        /// </summary>
        internal static bool IsPlaceholderClip(string clip)
            => clip != null && clip.StartsWith("dummy", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Whether no ModuleAnimateGeneric of the part is recorded as a deploy of its own. False on
        /// a part with no dedicated handler, and on one whose only handler is a cargo bay that names
        /// one ModuleAnimateGeneric: the part's other ones (a second door, a lamp switch) are its
        /// own, and <paramref name="bayModuleIndex"/> is the one the bay's poll reads (-1 for none).
        /// </summary>
        internal static bool SkipsStandaloneAnimateGeneric(Part p, out int bayModuleIndex)
        {
            bayModuleIndex = -1;
            if (!HasDedicatedAnimateHandler(p)) return false;
            bayModuleIndex = FindBayModuleBesideStandaloneAnimations(p);
            return bayModuleIndex < 0;
        }

        private static int FindBayModuleBesideStandaloneAnimations(Part p)
        {
            var bay = p.FindModuleImplementing<ModuleCargoBay>();
            int door = BayDoorIndex(p, bay);
            if (door < 0 || door >= p.Modules.Count || !(p.Modules[door] is ModuleAnimateGeneric)) return -1;
            bool any = false;
            for (int m = 0; m < p.Modules.Count; m++)
                any |= m != door && p.Modules[m] is ModuleAnimateGeneric other
                    && !string.IsNullOrEmpty(other.animationName);
            return any && !HasDedicatedAnimateHandlerBesideBay(p) ? door : -1;
        }

        /// <summary>
        /// The module whose clip moves the bay's doors: the one <c>DeployModuleIndex</c> names, else the
        /// part's first ModuleAnimateGeneric when that one is no door at all. Stock takes only an
        /// IScalarModule there (decompiled ModuleCargoBay.findModule), so a part file that names a wrong
        /// module still opens in the game, by the animation's own button. The replay falls back the same
        /// way (GhostVisualBuilder.ResolvePrefabCargoAnimateGeneric). -1 without a bay.
        /// </summary>
        internal static int BayDoorIndex(Part p, ModuleCargoBay bay)
        {
            if (bay == null) return -1;
            int named = bay.DeployModuleIndex;
            if (p.Modules == null || named < 0 || named >= p.Modules.Count
                || p.Modules[named] == null || p.Modules[named] is IScalarModule) return named;
            for (int m = 0; m < p.Modules.Count; m++)
                if (p.Modules[m] is ModuleAnimateGeneric door && !string.IsNullOrEmpty(door.animationName)) return m;
            return named;
        }

        private void CheckAnimateGenericState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollAnimateGeneric(v, deployedAnimateGenericModules,
                loggedAnimateGenericClassificationMisses, Planetarium.GetUniversalTime(), ActivePollSink,
                cachedModPartModules, deployLimitPoll);
        }

        /// <summary>The mod part modules Parsek supports by name; nothing on a vessel without one.</summary>
        private void CheckModPartModuleState(Vessel v)
        {
            if (cachedModPartModules == null) return;
            ModPartModulePoll.Poll(v, cachedModPartModules, new ModPartStateSets
            {
                deployed = deployedAnimateGenericModules,
                jettisonedShrouds = jettisonedShrouds,
                lightsOn = lightsOn,
                spinningParts = spinningParts,
                heatLevels = animateHeatLevels,
                brokenDeployables = brokenDeployables,
                clipLevels = modClipLevels,
                poseTargets = modPoseTargets,
                lamps = modLamps,
            }, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        /// <summary>The Deploy Limit sliders; before the polls whose opened and closed it may hold.</summary>
        private void CheckDeployLimits(Vessel v)
        {
            if (deployLimitPoll.HasClips)
                deployLimitPoll.Poll(v, Planetarium.GetUniversalTime(), ActiveTreeRecording(), PartEvents,
                    openCargoBays, deployedAnimateGenericModules, "Recorder");
        }

        /// <summary>The recording ends or goes to the background, as <see cref="FinishPaint"/>.</summary>
        private void FinishDeployLimits(double stopUT)
        {
            if (!deployLimitPoll.HasClips) return;
            deployLimitPoll.Finish(FindVesselByPid(RecordingVesselId),
                double.IsNaN(stopUT) ? ReadUniversalTimeForHeldPart() : stopUT, ActiveTreeRecording(), PartEvents,
                openCargoBays, deployedAnimateGenericModules, "Recorder");
        }

        private void CheckPaint(Vessel v)
        {
            if (paintPoll.HasParts)
                paintPoll.Poll(v, Planetarium.GetUniversalTime(), ActiveTreeRecording(), PartEvents, "Recorder");
        }

        /// <summary>The recording ends (at <paramref name="stopUT"/>) or goes to the background (NaN, now): a
        /// repaint still settling is written.</summary>
        private void FinishPaint(double stopUT)
        {
            if (!paintPoll.HasParts) return;
            paintPoll.Finish(FindVesselByPid(RecordingVesselId),
                double.IsNaN(stopUT) ? ReadUniversalTimeForHeldPart() : stopUT, ActiveTreeRecording(), PartEvents, "Recorder");
        }

        /// <summary>What the player did to this ship's valves before the recording started
        /// (<see cref="DrainValvePoll.Acts"/>). Called before the first poll, which reads the events.</summary>
        internal void TakeDrainValveActs(List<PartEvent> acts)
        {
            if (acts.Count == 0) return;
            PartEvents.AddRange(acts);
            ParsekLog.Info("Recorder",
                $"Drain valve used before the recording started: pid={RecordingVesselId} events={acts.Count} first={acts[0].eventType} " +
                $"'{acts[0].partName}' last={acts[acts.Count - 1].eventType} - counted as the player's, dated at the start");
        }

        private void CheckDrainValves(Vessel v)
        {
            if (drainValvePoll.HasValves)
                drainValvePoll.Poll(v, Planetarium.GetUniversalTime(), ActiveTreeRecording(), PartEvents, "Recorder");
        }

        /// <summary>The recording ends or goes to the background, as <see cref="FinishPaint"/>: a valve still
        /// open is closed there, and the next recorder states it open again.</summary>
        private void FinishDrainValves(double stopUT)
        {
            if (!drainValvePoll.HasValves) return;
            drainValvePoll.Finish(FindVesselByPid(RecordingVesselId),
                double.IsNaN(stopUT) ? ReadUniversalTimeForHeldPart() : stopUT, ActiveTreeRecording(), PartEvents, "Recorder");
        }

        private Recording ActiveTreeRecording()
        {
            string id = ActiveTree?.ActiveRecordingId;
            return id != null && ActiveTree.Recordings != null
                && ActiveTree.Recordings.TryGetValue(id, out Recording rec) ? rec : null;
        }

        internal void WritePendingModPoses()
            => ModPartModulePoll.WritePendingPoses(cachedModPartModules, modPoseTargets, ActivePollSink);

        /// <summary>The recording ends or goes to the background: a state held while it swung is
        /// written as it now stands.</summary>
        internal void FinishPartStateFlicker()
        {
            if (partStateFlicker.Finish(ActivePollSink) > 0) KeepStandingPointsAtLastEvent();
        }

        /// <summary>Before a save takes the events: what a held part is in now is written with them.</summary>
        internal void SettlePartStateFlickerForSave()
        {
            if (partStateFlicker.SettleForSave(ActivePollSink) > 0) KeepStandingPointsAtLastEvent();
        }

        private void CheckAnimateHeatState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollAnimateHeat(v, animateHeatLevels,
                loggedAnimateHeatClassificationMisses, Planetarium.GetUniversalTime(), ActivePollSink);
        }

        internal static PartEvent? CheckFairingTransition(
            uint partPersistentId, string partName, bool isDeployed,
            HashSet<uint> deployedSet, double ut)
        {
            if (isDeployed && deployedSet.Add(partPersistentId))
            {
                return new PartEvent
                {
                    ut = ut,
                    partPersistentId = partPersistentId,
                    eventType = PartEventType.FairingJettisoned,
                    partName = partName
                };
            }
            return null;
        }

        private void CheckFairingState(Vessel v)
        {
            if (v == null || v.parts == null) return;
            PartStatePoller.PollFairings(v, deployedFairings, loggedFairingReadFailures,
                Planetarium.GetUniversalTime(), ActivePollSink);
        }
    }
}
