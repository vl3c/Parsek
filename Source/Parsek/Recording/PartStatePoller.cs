using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Where a shared part-state poll writes: the event list, the log tag, and the wording of
    /// each log line that differs between the active-vessel recorder and the background
    /// recorder. <see cref="FlightRecorder"/> and <see cref="BackgroundRecorder"/> each own one;
    /// the loops in <see cref="PartStatePoller"/> never name either recorder's state type.
    /// </summary>
    internal abstract class PartPollSink
    {
        /// <summary>The <c>ParsekLog</c> subsystem tag for every line the poll writes.</summary>
        internal abstract string Tag { get; }

        /// <summary>The list a new part event is appended to (read at each append).</summary>
        internal abstract List<PartEvent> Events { get; }

        /// <summary>Holds back a state of the polled vessel that swings back and forth.</summary>
        internal abstract PartStateFlickerGate Flicker { get; }

        /// <summary>Writes a polled event, or keeps it back; true when it was written and the caller
        /// logs it.</summary>
        internal bool Write(PartEvent evt) => Flicker.Offer(evt, this);

        /// <summary>What each kerbal of the polled vessel last wore (<see cref="KerbalHelmet"/>); null for a
        /// poll that does not follow it.</summary>
        internal virtual Dictionary<uint, int> KerbalHelmets => null;

        /// <summary>Text after <c>pid=N</c> on a plain part-event line.</summary>
        internal abstract string EventSuffix();

        /// <summary>Text after <c>pid=N</c> on a deployable-broken edge line.</summary>
        internal abstract string DeployableBrokenSuffix(ModuleDeployablePart.DeployState ds);

        /// <summary>Rate-limit key of the pose-less deployable summary line.</summary>
        internal abstract string DeployableNoPoseRateKey();

        /// <summary>Closing note of the pose-less deployable summary line.</summary>
        internal abstract string DeployableNoPoseNote();

        /// <summary>Text after <c>pid=N</c> when the family label leads the vessel note.</summary>
        internal abstract string LabelSuffix(string label);

        /// <summary>Text after <c>pid=N</c> when the vessel note leads the family label.</summary>
        internal abstract string VesselFirstLabelSuffix(string label);

        /// <summary>The vessel context of the departed-converter summary line.</summary>
        internal abstract string ConverterDepartureContext(Vessel v);

        /// <summary>
        /// Text after <c>midx=N</c> on a once-per-module "unable to classify" line. Evaluated only
        /// when the line is written.
        /// </summary>
        internal abstract string ClassificationMissDetail(PartModule module);

        /// <summary>The same for a <c>ModuleAnimateGeneric</c> miss.</summary>
        internal abstract string AnimateGenericMissDetail(ModuleAnimateGeneric module);

        /// <summary>Text after <c>midx=N</c> on an animate-heat event line.</summary>
        internal abstract string AnimateHeatEventSuffix(float normalizedHeat, string sourceField);

        /// <summary>
        /// The ownership guard of a cached-module poll (<see cref="PartStatePoller.PollRobotics"/>):
        /// true when the entry is live and its part is still on <paramref name="recordedVessel"/>
        /// (a live instance comparison, the rule of <c>FlightRecorder.DecideCachedModulePoll</c>).
        /// The active recorder overrides it with its own guard, which logs a dropped foreign
        /// module once per key; the default skips silently. It does not call the recorder, so
        /// the sink stays out of the recorder's type knot.
        /// </summary>
        internal virtual bool ShouldPollCachedModule(
            Part part, PartModule module, Vessel recordedVessel, ulong key, string family)
        {
            if (part == null || module == null) return false;
            Vessel partVessel = part.vessel;
            return partVessel != null && ReferenceEquals(partVessel, recordedVessel);
        }
    }

    /// <summary>
    /// The per-part polling loops both recorders share. Each method walks a vessel's parts,
    /// classifies one module family, runs the family's transition helper against the caller's
    /// per-vessel tracking containers, and appends any event to the sink. Sampling policy
    /// (when and whether a vessel is polled) stays with the recorders.
    /// </summary>
    internal static class PartStatePoller
    {
        internal static void PollParachutes(Vessel v, Dictionary<uint, int> parachuteStates,
            double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var chute = p.FindModuleImplementing<ModuleParachute>();
                if (chute == null) continue;

                // Four-state classifier, so a repack emits ParachuteRepacked rather than
                // ParachuteCut. Stock ModuleParachute.Repack is externalToEVAOnly, so a repack is
                // performed BY an EVA kerbal ON another craft: on the background side that craft
                // is a loaded background vessel, which is why both recorders poll this.
                int state = FlightRecorder.ClassifyParachuteState(chute.deploymentState);

                var evt = FlightRecorder.CheckParachuteTransition(
                    p.persistentId, p.partInfo?.name ?? "unknown", state, parachuteStates, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                }
            }
        }

        /// <summary>
        /// The first module of <paramref name="p"/> whose <c>moduleName</c> is RealChute's
        /// <c>RealChuteModule</c> or Ferram's <c>RealChuteFAR</c> (read as one canopy,
        /// <see cref="FerramChuteRead"/>), or null. Matched by name: Parsek references neither mod,
        /// and a stock install has no such module, so this is two string compares per module.
        /// </summary>
        internal static PartModule FindRealChuteModule(Part p)
        {
            if (p == null || p.Modules == null) return null;
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module != null && ParachuteProtoModuleRead.IsCanopyModuleName(module.moduleName))
                    return module;
            }
            return null;
        }

        /// <summary>
        /// The RealChute twin of <see cref="PollParachutes"/>: every canopy of every
        /// <c>RealChuteModule</c> on the vessel, read by reflection
        /// (<see cref="RealChuteLiveRead.TryReadCanopyStates"/>), runs the stock transition table
        /// against the per-canopy map (<see cref="FlightRecorder.CheckRealChuteCanopyTransition"/>),
        /// so each canopy of a two-canopy part opens, cuts and repacks on its own event. A module
        /// whose canopies cannot be read is skipped with a rate-limited Warn. A stock install
        /// carries no RealChuteModule, so this appends nothing there.
        /// </summary>
        internal static void PollRealChuteCanopies(Vessel v, Dictionary<ulong, int> canopyStates,
            double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null || canopyStates == null) return;

            List<string> states = null;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                PartModule module = FindRealChuteModule(p);
                if (module == null) continue;

                if (states == null) states = new List<string>();
                if (!RealChuteLiveRead.TryReadCanopyStates(module, states, out string failure))
                {
                    ParsekLog.WarnRateLimited(sink.Tag, "realchute-canopies-unreadable-" + failure,
                        $"RealChute canopies unreadable on '{p.partInfo?.name ?? "unknown"}' " +
                        $"pid={p.persistentId}: {failure} (RealChute version with another shape?); " +
                        "its canopies are not recorded", 60.0);
                    continue;
                }

                string partName = p.partInfo?.name ?? "unknown";
                for (int c = 0; c < states.Count; c++)
                {
                    int state = FlightRecorder.ClassifyRealChuteCanopyState(states[c]);
                    if (state == FlightRecorder.ParachuteStateUnknown)
                    {
                        ParsekLog.WarnRateLimited(sink.Tag, "realchute-canopy-state-unknown",
                            $"RealChute canopy state '{states[c] ?? "<unreadable>"}' not known on " +
                            $"'{partName}' pid={p.persistentId} canopy={c}; canopy left as it was", 60.0);
                        continue;
                    }
                    var evt = FlightRecorder.CheckRealChuteCanopyTransition(
                        p.persistentId, c, partName, state, canopyStates, ut);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId} canopy={c} (RealChute){sink.EventSuffix()}");
                    }
                }
            }
        }

        // Component.gameObject and GameObject.activeInHierarchy are Unity ECalls: a method
        // that calls one directly cannot be JIT-compiled under the Windows .NET test host
        // (SecurityException on entry), so the read lives here, never inlined into the loop.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsTransformActiveInHierarchy(Transform t)
        {
            return t.gameObject.activeInHierarchy;
        }

        // Part.FindModelTransform calls Transform.Find, whose callee is a Unity ECall; a
        // Release JIT may inline both into the caller, which would then fail to JIT-compile
        // under the Windows .NET test host. Kept out of the loop for the same reason as above.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Transform FindModelTransformNotInlined(Part p, string name)
        {
            return p.FindModelTransform(name);
        }

        /// <summary>
        /// Whether a switched-off jettison object is still drawn as a copy on the bottom-node
        /// part, which the hidden-shroud fallback of <see cref="PollJettisons"/> must not read
        /// as thrown. Asked only for an object that is off.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool HasShroudCopyOnBottomPart(Part p, ModuleJettison jettison)
        {
            return FindShroudCopyOnBottomPart(p, jettison) != null;
        }

        /// <summary>The name Unity gives an instantiated copy of a shroud object.</summary>
        internal static string ShroudCopyName(string shroudName)
        {
            return shroudName + "(Clone)";
        }

        /// <summary>The shroud object's own name, for a copy or the original.</summary>
        internal static string ShroudNameOf(string objectName)
        {
            string suffix = ShroudCopyName(string.Empty);
            return objectName != null && objectName.EndsWith(suffix, StringComparison.Ordinal)
                ? objectName.Substring(0, objectName.Length - suffix.Length) : objectName;
        }

        /// <summary>
        /// The drawn copy of a stacked shroud, or null. B9PartSwitch's
        /// <c>PartExtensions.FixModuleJettison</c> (run at the start of a part whose switch
        /// recalculates drag cubes) instantiates the shroud stock re-parented onto the
        /// bottom-node part as that part's direct child, then takes the original back under the
        /// engine's model and switches it off while <c>isJettisoned</c> stays false. The copy
        /// leaves with the bottom-node part, whose attach node then reads empty.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static Transform FindShroudCopyOnBottomPart(Part p, ModuleJettison jettison)
        {
            Transform own = jettison.jettisonTransform;
            if (own == null || !jettison.isFairing || !jettison.decoupleEnabled) return null;
            AttachNode node = p.FindAttachNode(jettison.bottomNodeName);
            Part below = node != null ? node.attachedPart : null;
            if (below == null) return null;
            Transform copy = below.transform.Find(ShroudCopyName(own.name));
            return copy != null && copy.gameObject.activeInHierarchy ? copy : null;
        }

        /// <summary>
        /// Parsed <c>jettisonName</c> list for one jettison module, re-parsed only when the raw
        /// string changes. The two caches are the caller's per-vessel ones.
        /// </summary>
        internal static string[] GetCachedJettisonNames(Dictionary<ulong, string> rawCache,
            Dictionary<ulong, string[]> parsedCache, ulong moduleKey, string rawNames)
        {
            rawNames = rawNames ?? string.Empty;
            string cachedRaw;
            if (rawCache.TryGetValue(moduleKey, out cachedRaw) &&
                string.Equals(cachedRaw, rawNames, StringComparison.Ordinal) &&
                parsedCache.TryGetValue(moduleKey, out string[] cachedNames))
            {
                return cachedNames;
            }

            string[] parsedNames = FlightRecorder.ParseJettisonNames(rawNames);
            rawCache[moduleKey] = rawNames;
            parsedCache[moduleKey] = parsedNames;
            return parsedNames;
        }

        /// <summary>
        /// Whether a part whose jettison flags are all clear has lost its cover, from the covers it hides and
        /// draws, one per ModuleJettison. An engine with a cover for each size hides the ones its mesh switch did
        /// not choose, or has them left off (shroudHideOverride, which stock's OnStart writes into isJettisoned),
        /// so a hidden cover beside a drawn one was never thrown.
        /// </summary>
        internal static bool HiddenCoverIsThrown(int hiddenCovers, int drawnCovers)
        {
            return hiddenCovers > 0 && drawnCovers == 0;
        }

        internal static void PollJettisons(Vessel v, HashSet<uint> jettisonedShrouds,
            Dictionary<ulong, string> jettisonNameRawCache,
            Dictionary<ulong, string[]> parsedJettisonNamesCache, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                bool hasJettisonModule = false;
                bool isJettisoned = false;
                JettisonCarrierState carriedOffState = JettisonCarrierState.NoReference;
                string carriedOffBy = null;
                int jettisonModuleIndex = 0;
                int hiddenCovers = 0, drawnCovers = 0;
                // Parts with ModulePartVariants legitimately hide non-selected transforms
                // (e.g. Poodle DoubleBell hides Shroud2). The transform-visibility fallback
                // would misinterpret those as jettisoned, so skip it for variant parts.
                bool skipTransformFallback = p.FindModuleImplementing<ModulePartVariants>() != null;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    var jettison = p.Modules[m] as ModuleJettison;
                    if (jettison == null) continue;
                    hasJettisonModule = true;
                    ulong moduleKey = FlightRecorder.EncodeEngineKey(p.persistentId, jettisonModuleIndex);
                    jettisonModuleIndex++;

                    // Left off in the editor: hidden from the start, whatever its flag says.
                    if (jettison.shroudHideOverride)
                    {
                        hiddenCovers++;
                        continue;
                    }

                    // Primary state flag.
                    if (jettison.isJettisoned)
                    {
                        isJettisoned = true;
                        break;
                    }

                    // Carried off: stock ModuleJettison.SetupJettisonState re-parents an
                    // isFairing + decoupleEnabled shroud onto the part on its bottom node, so
                    // the shroud leaves with that part on a decouple while isJettisoned stays
                    // false (a checkBottomNode module refuses the decouple-driven Jettison:
                    // "Checked bottom node and found an attached part"). The 1.25 m heat
                    // shield's fairing is the stock case. The module's own transform reference
                    // is read, so variant parts are covered too.
                    JettisonCarrierState carrier = ReadJettisonCarrier(
                        p, v, jettison, out string carrierName);
                    if (IsJettisonCarriedOff(carrier))
                    {
                        isJettisoned = true;
                        carriedOffState = carrier;
                        carriedOffBy = carrierName;
                        break;
                    }

                    // Fallback: a configured jettison object that is already hidden reads as
                    // jettisoned, unless another cover of the part is drawn
                    // (HiddenCoverIsThrown). Skip for variant parts (see above).
                    // A cover no object is found for counts as drawn: stock hangs a stacked cover
                    // under the part below, where FindModelTransform does not look.
                    bool hidden = false;
                    string jettisonNames = jettison.jettisonName;
                    if (!skipTransformFallback && !string.IsNullOrWhiteSpace(jettisonNames))
                    {
                        string[] names = GetCachedJettisonNames(
                            jettisonNameRawCache, parsedJettisonNamesCache, moduleKey, jettisonNames);
                        for (int n = 0; n < names.Length && !hidden; n++)
                        {
                            Transform jt = FindModelTransformNotInlined(p, names[n]);
                            hidden = jt != null && !IsTransformActiveInHierarchy(jt)
                                && !HasShroudCopyOnBottomPart(p, jettison);
                        }
                    }
                    if (hidden) hiddenCovers++;
                    else drawnCovers++;
                }

                if (!hasJettisonModule) continue;
                isJettisoned |= HiddenCoverIsThrown(hiddenCovers, drawnCovers);

                var evt = FlightRecorder.CheckJettisonTransition(
                    p.persistentId, p.partInfo?.name ?? "unknown", isJettisoned, jettisonedShrouds, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                    if (carriedOffBy != null || carriedOffState != JettisonCarrierState.NoReference)
                        ParsekLog.Verbose(sink.Tag, FormatJettisonCarriedOff(
                            evt.Value.partName, evt.Value.partPersistentId, carriedOffState, carriedOffBy));
                }
            }
        }

        /// <summary>Where a ModuleJettison's live shroud transform sits relative to its part.</summary>
        internal enum JettisonCarrierState
        {
            /// <summary>The module holds no transform (no mesh matched, never set up).</summary>
            NoReference,
            /// <summary>The shroud is under its own part.</summary>
            OwnPart,
            /// <summary>Re-parented onto another part of the same vessel (still attached).</summary>
            OtherPartSameVessel,
            /// <summary>Under a part that is no longer on this vessel (it left on a decouple).</summary>
            OtherVessel,
            /// <summary>Under no part at all.</summary>
            NoCarrier,
            /// <summary>The referenced transform was destroyed with its carrier.</summary>
            Destroyed,
        }

        /// <summary>
        /// True when the shroud is no longer drawn on this vessel: it went away with the part
        /// stock re-parented it onto, that part was destroyed, or it hangs under no part.
        /// </summary>
        internal static bool IsJettisonCarriedOff(JettisonCarrierState state)
        {
            return state == JettisonCarrierState.OtherVessel
                || state == JettisonCarrierState.NoCarrier
                || state == JettisonCarrierState.Destroyed;
        }

        /// <summary>
        /// True when a jettison module's shroud is no longer drawn on its vessel: stock's own
        /// flag, or the shroud carried off (<see cref="IsJettisonCarriedOff"/>). The poll and
        /// the start-of-recording seed (<c>PartStateSeeder.SeedJettisons</c>) both read it, so a
        /// fresh recording on a vessel whose shroud already left seeds it at its start instead
        /// of emitting it on its first poll.
        /// </summary>
        internal static bool IsShroudGone(bool isJettisoned, JettisonCarrierState carrier)
        {
            return isJettisoned || IsJettisonCarriedOff(carrier);
        }

        /// <summary>
        /// Where <paramref name="jettison"/>'s shroud sits. The null check is managed code here,
        /// in the caller of the native-reading helper, so a module with no transform (every
        /// headless test stub) never enters that helper: the Windows .NET host throws on entry
        /// to a method that names a Unity internalcall.
        /// </summary>
        internal static JettisonCarrierState ReadJettisonCarrier(
            Part p, Vessel v, ModuleJettison jettison, out string carrierName)
        {
            carrierName = null;
            Transform jt = jettison.jettisonTransform;
            if (ReferenceEquals(jt, null))
                return JettisonCarrierState.NoReference;
            return ClassifyJettisonCarrierNotInlined(p, v, jt, out carrierName);
        }

        internal static string FormatJettisonCarriedOff(
            string partName, uint partPid, JettisonCarrierState state, string carrierName)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Jettison shroud of '{0}' pid={1} carried off: carrier={2} carrierPart='{3}' " +
                "(stock re-parented it onto the bottom-node part; isJettisoned stays false)",
                partName ?? "unknown", partPid, state, carrierName ?? "(none)");
        }

        // Unity null checks, Transform.IsChildOf / GetComponent and Part.vessel reads stay out of
        // the poll loop for the same JIT reason as the helpers above.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static JettisonCarrierState ClassifyJettisonCarrierNotInlined(
            Part p, Vessel v, Transform jt, out string carrierName)
        {
            carrierName = null;
            if (jt == null)
                return JettisonCarrierState.Destroyed;
            if (jt.IsChildOf(p.transform))
                return JettisonCarrierState.OwnPart;
            // Walked by hand: GetComponentInParent skips inactive objects, and a hidden
            // shroud is inactive.
            Part carrier = null;
            for (Transform t = jt; t != null && carrier == null; t = t.parent)
                carrier = t.GetComponent<Part>();
            if (carrier == null)
                return JettisonCarrierState.NoCarrier;
            if (carrier == p)
                return JettisonCarrierState.OwnPart;
            carrierName = carrier.partInfo?.name ?? carrier.name;
            return carrier.vessel == v
                ? JettisonCarrierState.OtherPartSameVessel
                : JettisonCarrierState.OtherVessel;
        }

        /// <summary>
        /// Converter on / off per part, and which run when that changes on a running part, then a stop for every running converter part that left
        /// the vessel (decouple, undock, death), or the recording reads it as running to its end.
        /// </summary>
        internal static void PollConverters(Vessel v, HashSet<uint> activeConverterParts,
            Dictionary<uint, int> runningConverters, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            int presentActive = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                int running = ConverterSet.Read(p);
                string partName = p.partInfo?.name ?? "unknown";
                runningConverters.TryGetValue(p.persistentId, out int ranBefore);
                bool byItself = ranBefore != running && ConverterSet.AllSwitchedThemselves(
                    ranBefore, running, ConverterSet.ReadSwitchedByThemselves(p));
                string bySelf = byItself ? ConverterSet.DescribeSwitchedByThemselves(p, ranBefore ^ running) : "";
                PartEvent? changed = ConverterSet.CheckChange(p.persistentId, partName, running, runningConverters, ut);
                if (changed.HasValue)
                {
                    if (sink.Write(byItself
                        ? ConverterSet.MarkSwitchedThemselves(changed.Value, running) : changed.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: ConvertersChanged '{partName}' " +
                            $"pid={p.persistentId} running={running}{bySelf}{sink.VesselFirstLabelSuffix("converter")}");
                }
                var evt = FlightRecorder.CheckConverterTransition(
                    p.persistentId, partName, running != 0, activeConverterParts, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(byItself
                        ? ConverterSet.MarkSwitchedThemselves(evt.Value, running) : evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{bySelf}{sink.VesselFirstLabelSuffix("converter")}");
                }
                if (activeConverterParts.Contains(p.persistentId))
                    presentActive++;
            }

            FlightRecorder.AppendDepartedConverterStops(v, activeConverterParts, presentActive,
                sink.Events, ut, sink.Tag, sink.ConverterDepartureContext(v));
        }

        /// <summary>
        /// Wheel break / repair per part. On the background side this is the path an EVA repair
        /// takes: the engineer is the active vessel, so the rover he fixes is a loaded background
        /// vessel and only its poll can see <c>isDamaged</c> clear.
        /// </summary>
        internal static void PollWheelDamage(Vessel v, HashSet<uint> damagedWheelParts,
            double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var evt = FlightRecorder.CheckWheelDamageTransition(
                    p.persistentId, p.partInfo?.name ?? "unknown",
                    FlightRecorder.IsAnyWheelDamagedOnPart(p), damagedWheelParts, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{sink.VesselFirstLabelSuffix("wheel damage")}");
                }
            }
        }

        internal static void PollCargoBays(Vessel v, HashSet<uint> openCargoBays,
            HashSet<uint> loggedDeployIndexIssues, HashSet<uint> loggedAnimationIssues,
            HashSet<uint> loggedClosedPositionIssues, double ut, PartPollSink sink, DeployLimitPoll limits = null)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var cargo = p.FindModuleImplementing<ModuleCargoBay>();
                if (cargo == null) continue;

                // Resolve the linked ModuleAnimateGeneric via DeployModuleIndex
                int deployIdx = FlightRecorder.BayDoorIndex(p, cargo);
                if (deployIdx < 0 || deployIdx >= p.Modules.Count)
                {
                    if (loggedDeployIndexIssues.Add(p.persistentId))
                    {
                        ParsekLog.Verbose(sink.Tag, $"CargoBay: invalid DeployModuleIndex for '{p.partInfo?.name}' " +
                            $"pid={p.persistentId} deployIdx={deployIdx} modules={p.Modules.Count}");
                    }
                    continue;
                }
                var animModule = p.Modules[deployIdx] as ModuleAnimateGeneric;
                if (animModule == null)
                {
                    if (loggedAnimationIssues.Add(p.persistentId))
                    {
                        PartModule moduleAtIndex = p.Modules[deployIdx];
                        string moduleName = moduleAtIndex?.moduleName ?? "<null>";
                        ParsekLog.Verbose(sink.Tag, $"CargoBay: DeployModuleIndex did not resolve to ModuleAnimateGeneric for " +
                            $"'{p.partInfo?.name}' pid={p.persistentId} deployIdx={deployIdx} module='{moduleName}'");
                    }
                    continue;
                }

                if (limits != null && limits.Holds(p.persistentId, deployIdx)) continue;

                FlightRecorder.ClassifyCargoBayState(animModule.animTime, cargo.closedPosition,
                    FlightRecorder.ResolveCargoBayDeployLimitStop(animModule, cargo.closedPosition),
                    out bool isOpen, out bool isClosed);

                if (!isOpen && !isClosed)
                {
                    if (cargo.closedPosition >= 0.1f && cargo.closedPosition <= 0.9f &&
                        loggedClosedPositionIssues.Add(p.persistentId))
                    {
                        ParsekLog.Verbose(sink.Tag, $"CargoBay: unsupported closedPosition for '{p.partInfo?.name}' " +
                            $"pid={p.persistentId} closedPosition={cargo.closedPosition.ToString("F3", CultureInfo.InvariantCulture)} " +
                            $"animTime={animModule.animTime.ToString("F3", CultureInfo.InvariantCulture)}");
                    }
                    continue; // mid-transition or non-standard closedPosition
                }

                var evt = FlightRecorder.CheckCargoBayTransition(
                    p.persistentId, p.partInfo?.name ?? "unknown", isOpen, openCargoBays, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                }
            }
        }

        internal static void PollFairings(Vessel v, HashSet<uint> deployedFairings,
            HashSet<uint> loggedReadFailures, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var fairing = p.FindModuleImplementing<ModuleProceduralFairing>();
                if (fairing == null) continue;

                bool isDeployed;
                try
                {
                    float scalar = fairing.GetScalar;
                    if (float.IsNaN(scalar) || float.IsInfinity(scalar)) continue;
                    isDeployed = scalar >= 0.5f;
                }
                catch (Exception ex)
                {
                    if (loggedReadFailures.Add(p.persistentId))
                    {
                        ParsekLog.Verbose(sink.Tag, $"Fairing: unable to read GetScalar for '{p.partInfo?.name}' " +
                            $"pid={p.persistentId} ({ex.GetType().Name}: {ex.Message})");
                    }
                    continue;
                }

                var evt = FlightRecorder.CheckFairingTransition(
                    p.persistentId, p.partInfo?.name ?? "unknown", isDeployed, deployedFairings, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                }
            }
        }

        internal static void PollLadders(Vessel v, HashSet<ulong> deployedLadders,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "RetractableLadder", StringComparison.Ordinal))
                        continue;

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    bool isDeployed;
                    bool isRetracted;
                    if (!FlightRecorder.TryClassifyRetractableLadderState(module, out isDeployed, out isRetracted))
                    {
                        if (loggedClassificationMisses.Add(key))
                        {
                            ParsekLog.Verbose(sink.Tag, $"Ladder: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.ClassificationMissDetail(module)}");
                        }
                        continue;
                    }

                    var evt = FlightRecorder.CheckLadderTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        isDeployed, deployedLadders, ut, m);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId}{sink.LabelSuffix("ladder")}");
                    }

                    break; // one RetractableLadder module per ladder part
                }
            }
        }

        internal static void PollAnimationGroups(Vessel v, HashSet<ulong> deployedAnimationGroups,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "ModuleAnimationGroup", StringComparison.Ordinal))
                        continue;

                    bool isDeployed;
                    bool isRetracted;
                    if (!FlightRecorder.TryClassifyAnimationGroupState(module, out isDeployed, out isRetracted))
                    {
                        ulong diagnosticKey = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        if (loggedClassificationMisses.Add(diagnosticKey))
                        {
                            ParsekLog.Verbose(sink.Tag, $"AnimationGroup: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.ClassificationMissDetail(module)}");
                        }
                        continue;
                    }
                    if (!isDeployed && !isRetracted)
                        continue;

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    var evt = FlightRecorder.CheckAnimationGroupTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        isDeployed, deployedAnimationGroups, ut, m);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex}{sink.LabelSuffix("animation-group")}");
                    }
                }
            }
        }

        internal static void PollAeroSurfaces(Vessel v, HashSet<ulong> deployedModules,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "ModuleAeroSurface", StringComparison.Ordinal))
                        continue;

                    bool isDeployed;
                    bool isRetracted;
                    if (!FlightRecorder.TryClassifyAeroSurfaceState(module, out isDeployed, out isRetracted))
                    {
                        ulong diagnosticKey = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        if (loggedClassificationMisses.Add(diagnosticKey))
                        {
                            ParsekLog.Verbose(sink.Tag, $"AeroSurface: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.ClassificationMissDetail(module)}");
                        }
                        continue;
                    }
                    if (!isDeployed && !isRetracted)
                        continue;

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    var evt = FlightRecorder.CheckAnimationGroupTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        isDeployed, deployedModules, ut, m);
                    if (evt.HasValue)
                    {
                        PartEvent surfaceEvt = WithSurfaceDeployDeflection(evt.Value, module, v, sink.Tag);
                        if (sink.Write(surfaceEvt))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {surfaceEvt.eventType} '{surfaceEvt.partName}' " +
                                $"pid={surfaceEvt.partPersistentId} midx={surfaceEvt.moduleIndex}{sink.LabelSuffix("aero-surface")}");
                    }
                }
            }
        }

        /// <summary>
        /// A surface's DeployableExtended event carries the signed deflection stock deploys it to
        /// (SurfaceDeployDeflection), so the ghost turns it the same way; a retract and an
        /// unreadable module keep value 0.
        /// </summary>
        internal static PartEvent WithSurfaceDeployDeflection(PartEvent evt, PartModule module, Vessel v, string tag)
        {
            if (evt.eventType != PartEventType.DeployableExtended) return evt;
            if (SurfaceDeployDeflection.TryRead(module, v, out float deflection, out string detail))
            {
                evt.value = deflection;
                ParsekLog.Verbose(tag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Surface deploy deflection: '{0}' pid={1} midx={2} deflection={3:F2}deg ({4})",
                    evt.partName, evt.partPersistentId, evt.moduleIndex, deflection, detail));
            }
            else if (detail != null)
            {
                ParsekLog.Verbose(tag, $"Surface deploy deflection: '{evt.partName}' pid={evt.partPersistentId} " +
                    $"midx={evt.moduleIndex} not recorded ({detail})");
            }
            return evt;
        }

        internal static void PollControlSurfaces(Vessel v, HashSet<ulong> deployedModules,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "ModuleControlSurface", StringComparison.Ordinal))
                        continue;

                    bool isDeployed;
                    bool isRetracted;
                    if (!FlightRecorder.TryClassifyControlSurfaceState(module, out isDeployed, out isRetracted))
                    {
                        ulong diagnosticKey = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        if (loggedClassificationMisses.Add(diagnosticKey))
                        {
                            ParsekLog.Verbose(sink.Tag, $"ControlSurface: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.ClassificationMissDetail(module)}");
                        }
                        continue;
                    }
                    if (!isDeployed && !isRetracted)
                        continue;

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    var evt = FlightRecorder.CheckAnimationGroupTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        isDeployed, deployedModules, ut, m);
                    if (evt.HasValue)
                    {
                        PartEvent surfaceEvt = WithSurfaceDeployDeflection(evt.Value, module, v, sink.Tag);
                        if (sink.Write(surfaceEvt))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {surfaceEvt.eventType} '{surfaceEvt.partName}' " +
                                $"pid={surfaceEvt.partPersistentId} midx={surfaceEvt.moduleIndex}{sink.LabelSuffix("control-surface")}");
                    }
                }
            }
        }

        internal static void PollRobotArmScanners(Vessel v, HashSet<ulong> deployedModules,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "ModuleRobotArmScanner", StringComparison.Ordinal))
                        continue;

                    bool isDeployed;
                    bool isRetracted;
                    if (!FlightRecorder.TryClassifyRobotArmScannerState(module, out isDeployed, out isRetracted))
                    {
                        ulong diagnosticKey = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        if (loggedClassificationMisses.Add(diagnosticKey))
                        {
                            ParsekLog.Verbose(sink.Tag, $"RobotArmScanner: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.ClassificationMissDetail(module)}");
                        }
                        continue;
                    }
                    if (!isDeployed && !isRetracted)
                        continue;

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    var evt = FlightRecorder.CheckAnimationGroupTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        isDeployed, deployedModules, ut, m);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex}{sink.LabelSuffix("robot-arm-scanner")}");
                    }
                }
            }
        }

        internal static void PollAnimateHeat(Vessel v, Dictionary<ulong, HeatLevel> animateHeatLevels,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "ModuleAnimateHeat", StringComparison.Ordinal))
                        continue;

                    if (!FlightRecorder.TryClassifyAnimateHeatState(
                        module, out float normalizedHeat, out string sourceField))
                    {
                        ulong diagnosticKey = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        if (loggedClassificationMisses.Add(diagnosticKey))
                        {
                            ParsekLog.Verbose(sink.Tag, $"AnimateHeat: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.ClassificationMissDetail(module)}");
                        }
                        continue;
                    }

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    var evt = FlightRecorder.CheckAnimateHeatTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        normalizedHeat, animateHeatLevels, ut, m);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex}" +
                                sink.AnimateHeatEventSuffix(normalizedHeat, sourceField));
                    }
                }
            }
        }

        internal static void PollAnimateGeneric(Vessel v, HashSet<ulong> deployedAnimateGenericModules,
            HashSet<ulong> loggedClassificationMisses, double ut, PartPollSink sink,
            List<ModPartModuleEntry> modPartModules = null, DeployLimitPoll limits = null)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                PollFurtherDeployables(p, deployedAnimateGenericModules, ut, sink, modPartModules);

                // Avoid duplicate events for modules already tracked via dedicated handlers.
                if (FlightRecorder.SkipsStandaloneAnimateGeneric(p, out int bayModuleIndex)) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    ModuleAnimateGeneric animateModule = p.Modules[m] as ModuleAnimateGeneric;
                    if (animateModule == null || m == bayModuleIndex) continue;
                    if (string.IsNullOrEmpty(animateModule.animationName)) continue;
                    if (ModPartModulePoll.OwnsClip(modPartModules, p, animateModule.animationName)) continue;
                    if (limits != null && limits.Holds(p.persistentId, m)) continue;

                    bool isDeployed;
                    bool isRetracted;
                    if (!FlightRecorder.TryClassifyAnimateGenericState(animateModule, out isDeployed, out isRetracted))
                    {
                        ulong diagnosticKey = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        if (loggedClassificationMisses.Add(diagnosticKey))
                        {
                            ParsekLog.Verbose(sink.Tag, $"AnimateGeneric: unable to classify '{p.partInfo?.name}' pid={p.persistentId} " +
                                $"midx={m}{sink.AnimateGenericMissDetail(animateModule)}");
                        }
                        continue;
                    }
                    if (!isDeployed && !isRetracted)
                        continue;

                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    var evt = FlightRecorder.CheckAnimationGroupTransition(
                        key, p.persistentId, p.partInfo?.name ?? "unknown",
                        isDeployed, deployedAnimateGenericModules, ut, m);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex}{sink.LabelSuffix("anim-generic")}");
                    }
                }
            }
        }

        /// <summary>
        /// The deployables of a part after its first (<see cref="PartStateSeeder.IsFurtherDeployable"/>):
        /// a deploy of its own module index in the ModuleAnimateGeneric set. Its break is not recorded.
        /// </summary>
        private static void PollFurtherDeployables(Part p, HashSet<ulong> deployedModules, double ut,
            PartPollSink sink, List<ModPartModuleEntry> modPartModules)
        {
            for (int m = 1; m < p.Modules.Count; m++)
            {
                if (!PartStateSeeder.IsFurtherDeployable(p.Modules, m)
                    || ModPartModulePoll.OwnsDeploy(modPartModules, p)
                    || !PartStateSeeder.TryClassifyDeployable((ModuleDeployablePart)p.Modules[m], out bool extended))
                    continue;
                PartEvent? evt = FlightRecorder.CheckAnimationGroupTransition(
                    FlightRecorder.EncodeEngineKey(p.persistentId, m), p.persistentId,
                    p.partInfo?.name ?? "unknown", extended, deployedModules, ut, m);
                if (!evt.HasValue) continue;
                if (sink.Write(evt.Value))
                    ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                        $"pid={evt.Value.partPersistentId} midx={evt.Value.moduleIndex}{sink.LabelSuffix("further-deployable")}");
            }
        }

        internal static void PollDeployables(Vessel v, HashSet<uint> brokenDeployables,
            HashSet<uint> extendedDeployables, double ut, PartPollSink sink,
            List<ModPartModuleEntry> modPartModules = null)
        {
            if (v == null || v.parts == null) return;

            int poselessDeployables = 0;
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                var deployable = p.FindModuleImplementing<ModuleDeployablePart>();
                if (deployable == null) continue;

                var ds = deployable.deployState;
                string partName = p.partInfo?.name ?? "unknown";
                bool isBroken = ds == ModuleDeployablePart.DeployState.BROKEN;

                // S6: BROKEN is a RECORDED state rather than a skipped one. This runs first
                // and owns both edges of it: entering (emit DeployableBroken, silently clear the
                // extended flag) and leaving via repair (emit DeployableRetracted). A background
                // station's panel snapping off is one of the visible cases, so both recorders
                // poll this edge.
                var brokenEvt = FlightRecorder.CheckDeployableBrokenTransition(
                    p.persistentId, partName, isBroken, brokenDeployables, extendedDeployables, ut);
                if (brokenEvt.HasValue)
                {
                    if (sink.Write(brokenEvt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {brokenEvt.Value.eventType} '{brokenEvt.Value.partName}' " +
                            $"pid={brokenEvt.Value.partPersistentId}{sink.DeployableBrokenSuffix(ds)}");
                }

                // While BROKEN there is no extended/retracted opinion to form: the subtree is
                // gone, and the ordinary check would read "not extended" and emit a retract.
                if (isBroken) continue;

                // MIRROR of PartStateSeeder.SeedDeployables' pose-animation gate, and load-bearing
                // rather than cosmetic: with the seed removed, a pose-less module's first poll
                // would read EXTENDED against an empty set and emit the very DeployableExtended
                // the seed no longer writes, one frame later. Both ends read the same predicate.
                if (PartStateSeeder.DeployableHasNoPoseAnimation(deployable.animationName)
                    || ModPartModulePoll.OwnsDeploy(modPartModules, p))
                {
                    poselessDeployables++;
                    continue;
                }

                // Transitional states: only fire on completed transitions.
                if (ds == ModuleDeployablePart.DeployState.EXTENDING) continue;
                if (ds == ModuleDeployablePart.DeployState.RETRACTING) continue;

                bool isExtended = ds == ModuleDeployablePart.DeployState.EXTENDED;

                var evt = FlightRecorder.CheckDeployableTransition(
                    p.persistentId, partName, isExtended, extendedDeployables, ut);
                if (evt.HasValue)
                {
                    if (sink.Write(evt.Value))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                            $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                }
            }

            // Per-frame poll, so rate-limited and aggregated: one line, never one per panel.
            if (poselessDeployables > 0)
                ParsekLog.VerboseRateLimited(sink.Tag, sink.DeployableNoPoseRateKey(),
                    $"Deployable poll skipped {poselessDeployables} pose-animation-less module(s) " +
                    sink.DeployableNoPoseNote(), 60.0);
        }

        internal static void PollGear(Vessel v, HashSet<uint> deployedGear, double ut, PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                for (int m = 0; m < p.Modules.Count; m++)
                {
                    var wheel = p.Modules[m] as ModuleWheels.ModuleWheelDeployment;
                    if (wheel == null) continue;

                    FlightRecorder.ClassifyGearState(wheel.stateString, out bool isDeployed, out bool isRetracted);

                    // Skip transitional states ("Deploying"/"Retracting"); only fire on endpoints
                    if (!isDeployed && !isRetracted) continue;

                    var evt = FlightRecorder.CheckGearTransition(
                        p.persistentId, p.partInfo?.name ?? "unknown", isDeployed, deployedGear, ut);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                    }
                    break; // one deployment module per part
                }
            }
        }

        /// <summary>
        /// The light poll of both recorders: ModuleLight on / off and blink edges, and on a part
        /// with no ModuleLight the first toggleable ModuleColorChanger (cabin lights) as
        /// LightOn / LightOff; on a kerbal his helmet lamp. A lamp whose module was removed goes dark
        /// (<see cref="PollRemovedLamp"/>).
        /// <paramref name="eventBuffer"/> is the caller's scratch list for the blink edges.
        /// </summary>
        internal static void PollLights(Vessel v, HashSet<uint> lightsOn, HashSet<uint> blinkingLights,
            Dictionary<uint, float> lightBlinkRates, List<PartEvent> eventBuffer, double ut,
            PartPollSink sink)
        {
            if (v == null || v.parts == null) return;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                bool hasModuleLight = false;
                var light = p.FindModuleImplementing<ModuleLight>();
                if (light != null)
                {
                    hasModuleLight = true;
                    var evt = FlightRecorder.CheckLightTransition(
                        p.persistentId, p.partInfo?.name ?? "unknown", light.isOn, lightsOn, ut);
                    if (evt.HasValue)
                    {
                        if (sink.Write(evt.Value))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                                $"pid={evt.Value.partPersistentId}{sink.EventSuffix()}");
                    }

                    eventBuffer.Clear();
                    FlightRecorder.CheckLightBlinkTransition(
                        p.persistentId, p.partInfo?.name ?? "unknown",
                        light.isBlinking, light.blinkRate,
                        blinkingLights, lightBlinkRates, ut, eventBuffer);
                    for (int e = 0; e < eventBuffer.Count; e++)
                    {
                        if (sink.Write(eventBuffer[e]))
                            ParsekLog.Verbose(sink.Tag, $"Part event: {eventBuffer[e].eventType} '{eventBuffer[e].partName}' " +
                                $"pid={eventBuffer[e].partPersistentId} val={eventBuffer[e].value.ToString("F2", CultureInfo.InvariantCulture)}{sink.EventSuffix()}");
                    }
                }

                // Also check ModuleColorChanger with toggleInFlight=true (cabin lights).
                // Parts with both ModuleLight and ModuleColorChanger toggle together via the
                // Light action group, so the lightsOn HashSet deduplicates via partPersistentId.
                // For parts with ONLY ModuleColorChanger, this produces the LightOn/LightOff events.
                if (!hasModuleLight)
                {
                    if (PollKerbalLamp(p, lightsOn, ut, sink.Events, sink.Tag, sink.KerbalHelmets)) continue;
                    bool foundToggleableColorChanger = false;
                    var modules = p.Modules;
                    for (int mi = 0; mi < modules.Count; mi++)
                    {
                        var cc = modules[mi] as ModuleColorChanger;
                        if (cc == null) continue;
                        if (!cc.toggleInFlight) continue;

                        foundToggleableColorChanger = true;
                        var ccEvt = FlightRecorder.CheckLightTransition(
                            p.persistentId, p.partInfo?.name ?? "unknown", cc.animState, lightsOn, ut);
                        if (ccEvt.HasValue)
                        {
                            if (sink.Write(ccEvt.Value))
                                ParsekLog.Verbose(sink.Tag,
                                    $"ColorChanger state change: pid={p.persistentId} animState={cc.animState} " +
                                    $"event={ccEvt.Value.eventType} '{ccEvt.Value.partName}'");
                        }
                        break; // Only one toggleable ColorChanger per part matters
                    }

                    if (!foundToggleableColorChanger)
                        PollRemovedLamp(p, lightsOn, blinkingLights, lightBlinkRates, eventBuffer, ut, sink);
                }
            }
        }

        /// <summary>
        /// The helmet lamp of a kerbal, on foot or in a command seat, as LightOn / LightOff of his part, and
        /// with it the helmet itself (<see cref="KerbalHelmet.Poll"/>).
        /// False for a part that is no kerbal. A suit's own ModuleColorChanger is not read beside it: stock's
        /// <c>KerbalEVA.ToggleLamp</c> (KSP 1.12.5, decompiled) switches both together.
        /// </summary>
        internal static bool PollKerbalLamp(
            Part p, HashSet<uint> lightsOn, double ut, List<PartEvent> events, string logTag,
            Dictionary<uint, int> helmets = null)
        {
            KerbalEVA kerbal = p.FindModuleImplementing<KerbalEVA>();
            if (kerbal == null) return false;
            KerbalHelmet.Poll(kerbal, p, ut, helmets, events, logTag);
            var evt = FlightRecorder.CheckLightTransition(
                p.persistentId, p.partInfo?.name ?? "unknown", kerbal.lampOn, lightsOn, ut);
            if (evt.HasValue)
            {
                events.Add(evt.Value);
                ParsekLog.Verbose(logTag, $"Part event: {evt.Value.eventType} '{evt.Value.partName}' " +
                    $"pid={evt.Value.partPersistentId} (helmet lamp)");
            }
            return true;
        }

        /// <summary>
        /// Ends the light of a lit part whose ModuleLight was taken off it in flight, as Dang It!
        /// does with a failed lamp: no module is left to read "off" from. Only for a part whose
        /// prefab has the module, because <paramref name="lightsOn"/> also holds parts lit by a
        /// mod's own module or a colour changer, which never had one.
        /// </summary>
        internal static void PollRemovedLamp(Part p, HashSet<uint> lightsOn, HashSet<uint> blinkingLights,
            Dictionary<uint, float> lightBlinkRates, List<PartEvent> eventBuffer, double ut, PartPollSink sink)
        {
            uint pid = p.persistentId;
            if (!lightsOn.Contains(pid) && !blinkingLights.Contains(pid)) return;
            Part prefab = p.partInfo?.partPrefab;
            if (prefab == null || prefab.FindModuleImplementing<ModuleLight>() == null) return;
            if (ModPartModulePoll.OwnsFamily(p, ModPartStateFamily.Light)) return;
            EndLampLight(pid, p.partInfo.name, lightsOn, blinkingLights, lightBlinkRates, eventBuffer, ut, sink);
        }

        /// <summary>Writes LightOff and LightBlinkDisabled for whichever of the two the part still has.</summary>
        internal static void EndLampLight(uint pid, string partName, HashSet<uint> lightsOn,
            HashSet<uint> blinkingLights, Dictionary<uint, float> lightBlinkRates,
            List<PartEvent> eventBuffer, double ut, PartPollSink sink)
        {
            eventBuffer.Clear();
            var off = FlightRecorder.CheckLightTransition(pid, partName, false, lightsOn, ut);
            if (off.HasValue) eventBuffer.Add(off.Value);
            FlightRecorder.CheckLightBlinkTransition(
                pid, partName, false, 0f, blinkingLights, lightBlinkRates, ut, eventBuffer);
            for (int e = 0; e < eventBuffer.Count; e++)
            {
                if (sink.Write(eventBuffer[e]))
                    ParsekLog.Verbose(sink.Tag, $"Part event: {eventBuffer[e].eventType} '{partName}' " +
                        $"pid={pid} (light module removed){sink.EventSuffix()}");
            }
        }

        /// <summary>
        /// The active recorder's robotic poll over its cached robotic modules
        /// (<see cref="FlightRecorder.CacheRoboticModules"/>): the ownership guard
        /// (<see cref="PartPollSink.ShouldPollCachedModule"/>), the emission gate
        /// (<see cref="FlightRecorder.ShouldEmitRoboticEvents"/>), the moving signal and position
        /// reads, and the shared transition machine (<see cref="FlightRecorder.EvaluateRoboticPoll"/>)
        /// at <paramref name="sampleIntervalSeconds"/>. The containers are the caller's per-vessel
        /// robotic state. The background recorder keeps its own loop.
        /// </summary>
        internal static void PollRobotics(Vessel v,
            List<(Part part, PartModule module, int moduleIndex, string moduleName)> cachedRoboticModules,
            HashSet<ulong> activeRoboticKeys, Dictionary<ulong, float> lastRoboticPosition,
            Dictionary<ulong, double> lastRoboticSampleUT,
            Dictionary<ulong, FlightRecorder.RoboticMotionWindow> roboticMotionWindows,
            HashSet<ulong> loggedRoboticModuleKeys, double sampleIntervalSeconds, double ut,
            PartPollSink sink)
        {
            if (cachedRoboticModules == null) return;

            for (int i = 0; i < cachedRoboticModules.Count; i++)
            {
                var (part, module, moduleIndex, moduleName) = cachedRoboticModules[i];
                if (part == null || module == null) continue;

                ulong key = FlightRecorder.EncodeEngineKey(part.persistentId, moduleIndex);
                if (!sink.ShouldPollCachedModule(part, module, v, key, "robotic")) continue;

                // Wheel motor spin and wheel steering deflection are derived from the ghost's own
                // ground motion at playback, and wheel suspension travel is not recorded at all. The
                // module stays in the cached list so moduleIndex numbering matches the ghost
                // builder's; only the emission is skipped. See IsRoboticEmissionSkippedModuleName.
                if (!FlightRecorder.ShouldEmitRoboticEvents(sink.Tag, moduleName, key, loggedRoboticModuleKeys,
                        part.partInfo?.name, part.persistentId, moduleIndex, null))
                    continue;

                bool hasMovingSignal = FlightRecorder.TryGetRoboticMovingState(module, out bool movingSignal);
                bool hasPosition = FlightRecorder.TryGetRoboticPositionValue(
                    module, moduleName, out float positionValue, out float deadband, out string sourceField);

                if (!hasPosition)
                {
                    if (loggedRoboticModuleKeys.Add(key))
                    {
                        ParsekLog.Verbose(sink.Tag, $"Robotics: unable to sample '{part.partInfo?.name}' pid={part.persistentId} " +
                            $"midx={moduleIndex} module={moduleName}{sink.ClassificationMissDetail(module)}");
                    }
                    continue;
                }

                var events = FlightRecorder.EvaluateRoboticPoll(
                    key, part.persistentId, moduleIndex,
                    part.partInfo?.name ?? "unknown", moduleName, sourceField,
                    hasMovingSignal, movingSignal, positionValue, deadband, ut,
                    activeRoboticKeys, lastRoboticPosition, lastRoboticSampleUT,
                    roboticMotionWindows, sampleIntervalSeconds,
                    out string movingSource, out _,
                    FlightRecorder.TurnsWithoutEnd(module, moduleName));

                if (loggedRoboticModuleKeys.Add(key))
                {
                    ParsekLog.Verbose(sink.Tag, FlightRecorder.FormatRoboticTrackingLine(
                        part.partInfo?.name, part.persistentId, moduleIndex, moduleName, sourceField,
                        deadband, movingSource, sampleIntervalSeconds, null));
                }

                for (int e = 0; e < events.Count; e++)
                {
                    if (sink.Write(events[e]))
                        ParsekLog.Verbose(sink.Tag, $"Part event: {events[e].eventType} '{events[e].partName}' " +
                            $"pid={events[e].partPersistentId} midx={events[e].moduleIndex} " +
                            $"val={events[e].value:F3}{sink.EventSuffix()}");
                }
            }
        }
    }
}
