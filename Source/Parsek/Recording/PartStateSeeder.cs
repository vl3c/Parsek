using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Shared static helpers for seeding part-event tracking sets with current
    /// part state. Eliminates duplication between FlightRecorder.SeedExistingPartStates
    /// and BackgroundRecorder.SeedBackgroundPartStates.
    /// </summary>
    internal static partial class PartStateSeeder
    {
        /// <summary>
        /// Pre-populates all part-event tracking sets with the current state of
        /// every part on the vessel. Prevents spurious events on the first
        /// physics-frame poll when recording starts mid-flight.
        /// </summary>
        /// <param name="v">The vessel to seed from.</param>
        /// <param name="sets">The tracking set collections to populate.</param>
        /// <param name="cachedEngines">Pre-cached engine module list (may be null).</param>
        /// <param name="cachedRcsModules">Pre-cached RCS module list (may be null).</param>
        /// <param name="logTag">Log subsystem tag ("Recorder" or "BgRecorder").</param>
        internal static void SeedPartStates(
            Vessel v,
            PartTrackingSets sets,
            List<(Part part, ModuleEngines engine, int moduleIndex)> cachedEngines,
            List<(Part part, ModuleRCS rcs, int moduleIndex)> cachedRcsModules,
            string logTag)
        {
            if (v == null || v.parts == null) return;

            // Batch counter for the pose-animation gate below: one summary line after the
            // loop rather than one line per static panel (most craft carry several).
            int poselessDeployables = 0;

            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;

                SeedFairings(p, sets, logTag);
                SeedJettisons(p, v, sets, logTag);
                SeedParachutes(p, sets, logTag);
                SeedRealChuteCanopies(p, sets, logTag);
                if (!SeedDeployables(p, sets, logTag)) poselessDeployables++;
                SeedLights(p, sets, logTag);
                SeedGear(p, sets, logTag);

                var cargo = p.FindModuleImplementing<ModuleCargoBay>();
                SeedCargoBays(p, cargo, sets, logTag);
                SeedLadders(p, sets, logTag);
                SeedAnimationGroupsAndSurfaces(p, sets, logTag);
                SeedAnimateGeneric(p, cargo, sets, logTag);
                ModPartModulePoll.SeedPart(p, sets, logTag);
                SeedConverters(p, sets, logTag);
                SeedWheelDamage(p, sets, logTag);
                // The v.isEVA gate MIRRORS both pollers (FlightRecorder.CheckEvaState and the BG
                // wrapper). Without it a kerbal riding an external command seat on a rocket would
                // seed an EvaJetpackDeployed off his persisted flag that no poll could ever pair or
                // retract, because neither poller looks at a non-EVA vessel.
                if (v.isEVA) SeedEvaState(p, sets, logTag);
            }

            SeedEngines(cachedEngines, sets, logTag);
            SeedRcs(cachedRcsModules, sets, logTag);
            SeedAnimateHeat(v, sets, logTag);

            if (poselessDeployables > 0)
                ParsekLog.Verbose(logTag,
                    $"Deployable seeding skipped {poselessDeployables} pose-animation-less module(s) " +
                    "(deployable-no-pose-animation gate)");

            ParsekLog.Verbose(logTag,
                $"Initial state seeding complete: fairings={sets.deployedFairings.Count} shrouds={sets.jettisonedShrouds.Count} " +
                $"parachutes={sets.parachuteStates.Count} realChuteCanopies={(sets.realChuteCanopyStates != null ? sets.realChuteCanopyStates.Count : 0)} deployables={sets.extendedDeployables.Count} " +
                $"brokenDeployables={sets.brokenDeployables.Count} lights={sets.lightsOn.Count} " +
                $"blinks={sets.blinkingLights.Count} gear={sets.deployedGear.Count} cargo={sets.openCargoBays.Count} " +
                $"ladders={sets.deployedLadders.Count} animGroups={sets.deployedAnimationGroups.Count} " +
                $"animGeneric={sets.deployedAnimateGenericModules.Count} heat={sets.animateHeatLevels.Count} " +
                $"engines={sets.activeEngineKeys.Count} rcs={sets.activeRcsKeys.Count} " +
                $"converters={sets.activeConverterParts.Count} damagedWheels={sets.damagedWheelParts.Count} spinning={(sets.spinningParts != null ? sets.spinningParts.Count : 0)} " +
                $"modClips={(sets.modClipLevels != null ? sets.modClipLevels.Count : 0)} " +
                (sets.modPoseTargets != null && sets.modPoseTargets.Count > 0 ? $"modPoses={sets.modPoseTargets.Count} " : "") +
                (sets.modLamps != null && sets.modLamps.Count > 0 ? $"modLamps={sets.modLamps.Count} " : "") +
                $"evaJetpack={sets.jetpackDeployedParts.Count} evaRagdoll={sets.ragdollParts.Count}");
        }

        private static void SeedFairings(Part p, PartTrackingSets sets, string logTag)
        {
            var fairing = p.FindModuleImplementing<ModuleProceduralFairing>();
            if (fairing == null) return;

            try
            {
                if (fairing.GetScalar >= 0.5f)
                {
                    sets.deployedFairings.Add(p.persistentId);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-deployed fairing: '{p.partInfo?.name}' pid={p.persistentId}");
                }
            }
            catch { }
        }

        internal static void SeedJettisons(Part p, Vessel v, PartTrackingSets sets, string logTag)
        {
            int leftOff = 0, intact = 0;
            for (int m = 0; m < p.Modules.Count; m++)
            {
                var jettison = p.Modules[m] as ModuleJettison;
                if (jettison == null) continue;
                if (jettison.shroudHideOverride)
                {
                    leftOff++;
                    continue;
                }

                // The poll's rule (PartStatePoller.IsShroudGone): a shroud stock carried off
                // with its bottom-node part keeps isJettisoned false, so a recording that
                // starts after that decouple seeds it here, at its start, rather than emit it
                // on its first poll (which a switch segment's no-op test reads as activity).
                PartStatePoller.JettisonCarrierState carrier = jettison.isJettisoned
                    ? PartStatePoller.JettisonCarrierState.NoReference
                    : PartStatePoller.ReadJettisonCarrier(p, v, jettison, out _);
                if (PartStatePoller.IsShroudGone(jettison.isJettisoned, carrier))
                {
                    sets.jettisonedShrouds.Add(p.persistentId);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-jettisoned shroud: '{p.partInfo?.name}' pid={p.persistentId}" +
                        (jettison.isJettisoned ? "" : $" (carried off: carrier={carrier})"));
                    return; // One jettison per part is enough for the set
                }
                intact++;
            }
            if (!PartStatePoller.HiddenCoverIsThrown(leftOff, intact)) return;
            sets.jettisonedShrouds.Add(p.persistentId);
            ParsekLog.Verbose(logTag,
                $"Seeded shroud left off in the editor: '{p.partInfo?.name}' pid={p.persistentId}");
        }

        private static void SeedParachutes(Part p, PartTrackingSets sets, string logTag)
        {
            var chute = p.FindModuleImplementing<ModuleParachute>();
            if (chute == null) return;

            // Four-state classifier, so a chute that is already CUT at recording start primes the
            // map as Cut rather than being left absent (= Stowed). PartTrackingSets.parachuteStates
            // is the SAME dictionary instance the recorder polls against, not a copy, so this write
            // sets the recorder's `oldState` for the very first poll. Two things depend on it:
            //   - the first poll of an already-cut chute reads Cut -> Cut and emits nothing, rather
            //     than Stowed -> Cut (which ClassifyParachuteTransitionEvent also suppresses, so
            //     this is belt-and-braces on that side);
            //   - a later EVA repack reads Cut -> Stowed and emits ParachuteRepacked. Without the
            //     priming the repack would read Stowed -> Stowed and emit nothing at all.
            // EmitSeedEvents only turns states 1 and 2 into seed events; Cut deliberately produces
            // no seed, because the ghost's build-time pose (canopy hidden, cap on) is already what
            // a stowed chute looks like and there is no "cut" seed event type.
            int chuteState = FlightRecorder.ClassifyParachuteState(chute.deploymentState);
            if (chuteState != FlightRecorder.ParachuteStateStowed)
            {
                sets.parachuteStates[p.persistentId] = chuteState;
                ParsekLog.Verbose(logTag,
                    $"Seeded non-stowed parachute: '{p.partInfo?.name}' pid={p.persistentId} state={chuteState}");
            }
        }

        /// <summary>
        /// The per-canopy twin of <see cref="SeedParachutes"/> for a RealChute module: each canopy
        /// not stowed primes its entry, so the first poll emits nothing for a canopy already open
        /// at recording start (the seed event below shows it) and a canopy already cut still
        /// reads a later repack. A module whose canopies cannot be read seeds nothing (the poll
        /// warns).
        /// </summary>
        private static void SeedRealChuteCanopies(Part p, PartTrackingSets sets, string logTag)
        {
            if (sets.realChuteCanopyStates == null) return;
            PartModule module = PartStatePoller.FindRealChuteModule(p);
            if (module == null) return;
            var states = new List<string>();
            if (!RealChuteLiveRead.TryReadCanopyStates(module, states, out _)) return;
            int seeded = SeedRealChuteCanopyStates(p.persistentId, states, sets.realChuteCanopyStates);
            if (seeded > 0)
                ParsekLog.Verbose(logTag,
                    $"Seeded {seeded} non-stowed RealChute canopy(ies): '{p.partInfo?.name}' pid={p.persistentId}");
        }

        /// <summary>
        /// Pure: writes each canopy state that is not Stowed (and is known) into
        /// <paramref name="map"/> under (pid, canopy index). Returns the count written.
        /// </summary>
        internal static int SeedRealChuteCanopyStates(
            uint pid, List<string> canopyDepStates, Dictionary<ulong, int> map)
        {
            if (canopyDepStates == null || map == null) return 0;
            int seeded = 0;
            for (int c = 0; c < canopyDepStates.Count && c <= 255; c++)
            {
                int state = FlightRecorder.ClassifyRealChuteCanopyState(canopyDepStates[c]);
                if (state == FlightRecorder.ParachuteStateUnknown
                    || state == FlightRecorder.ParachuteStateStowed)
                    continue;
                map[FlightRecorder.EncodeEngineKey(pid, c)] = state;
                seeded++;
            }
            return seeded;
        }

        /// <summary>
        /// THE ONE CONVENTION for "this ModuleDeployablePart cannot be posed". A module with no
        /// <c>animationName</c> has no stowed/deployed transform pair, so
        /// <see cref="GhostVisualBuilder"/> samples nothing for it and the ghost's
        /// <c>DeployableGhostInfo</c> (if one exists at all) carries an EMPTY transform list -
        /// which is exactly the condition <c>GhostPlaybackLogic.ApplyDeployableStateWithOutcome</c>
        /// reports as <c>no-resolved-visual</c>. An OX-STAT (`solarPanels5`) is the canonical
        /// population: permanently EXTENDED, permanently static, four per typical craft.
        ///
        /// Both ends read this predicate rather than each spelling the condition out, so the
        /// recorder's "do not record what cannot be rendered" gate and the ghost builder's
        /// sampling gate cannot drift apart. It deliberately screens only the EXTEND/RETRACT
        /// opinion: a static panel can still BREAK, and the break subtree IS resolved onto the
        /// ghost independently of the animation cascade, so DeployableBroken stays recorded.
        /// </summary>
        internal static bool DeployableHasNoPoseAnimation(string animationName)
            => string.IsNullOrEmpty(animationName);

        /// <summary>
        /// Which deploy events of a part say whether its antenna is out: the module index they carry,
        /// or null (every one of them) on a part without a further deployable. The antenna waits
        /// for module <paramref name="gateModule"/> (stock <c>DeployFxModules</c>), and a second panel
        /// folding on the same part must not switch it off.
        /// </summary>
        internal static int? DeployEventModule(PartModuleList modules, int gateModule)
        {
            bool several = false;
            for (int m = 1; m < modules.Count && !several; m++) several = IsFurtherDeployable(modules, m);
            if (!several || gateModule < 0 || gateModule >= modules.Count) return null;
            if (IsFurtherDeployable(modules, gateModule)) return gateModule;
            return modules[gateModule] is ModuleDeployablePart ? 0 : gateModule;
        }

        /// <summary>
        /// Whether module <paramref name="index"/> is a second (or later) ModuleDeployablePart of the
        /// part that moves something of its own: it names a clip no earlier deployable plays. The
        /// first deployable keeps the per-part state and its events of module 0; a further one is
        /// recorded by its module index beside the ModuleAnimateGeneric deploys (todo
        /// SECOND-DEPLOYABLE-NOT-RECORDED). The live part and the ghost's prefab ask the same
        /// question. A part a mod's module poses (<see cref="ModPartModulePoll.OwnsDeploy(Part)"/>)
        /// is the caller's to leave out.
        /// </summary>
        internal static bool IsFurtherDeployable(PartModuleList modules, int index)
        {
            if (index <= 0 || !(modules[index] is ModuleDeployablePart own)
                || DeployableHasNoPoseAnimation(own.animationName)
                || own.moduleName == "ModuleRobotArmScanner") return false;
            bool isFurther = false;
            for (int i = 0; i < index; i++)
            {
                if (!(modules[i] is ModuleDeployablePart earlier)) continue;
                if (earlier.animationName == own.animationName) return false;
                isFurther = true;
            }
            return isFurther;
        }

        /// <summary>A deployable at the end of its motion; mid-travel and broken are neither.</summary>
        internal static bool TryClassifyDeployable(ModuleDeployablePart deployable, out bool extended)
        {
            extended = deployable.deployState == ModuleDeployablePart.DeployState.EXTENDED;
            return extended || deployable.deployState == ModuleDeployablePart.DeployState.RETRACTED;
        }

        private static void SeedFurtherDeployables(Part p, PartTrackingSets sets, string logTag)
        {
            for (int m = 1; m < p.Modules.Count; m++)
            {
                if (!IsFurtherDeployable(p.Modules, m) || ModPartModulePoll.OwnsDeploy(p)
                    || !TryClassifyDeployable((ModuleDeployablePart)p.Modules[m], out bool extended) || !extended) continue;
                sets.deployedAnimateGenericModules.Add(FlightRecorder.EncodeEngineKey(p.persistentId, m));
                ParsekLog.Verbose(logTag,
                    $"Seeded already-extended further deployable: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
            }
        }

        /// <summary>
        /// Seeds the extended/broken deployable sets for one part.
        /// Returns false when the part carries a ModuleDeployablePart that the
        /// <see cref="DeployableHasNoPoseAnimation"/> gate screened out, so the caller can
        /// tally it into one summary line; true in every other case (including "no module").
        /// </summary>
        private static bool SeedDeployables(Part p, PartTrackingSets sets, string logTag)
        {
            var deployable = p.FindModuleImplementing<ModuleDeployablePart>();
            if (deployable == null) return true;

            // Visual & recording design principle: a permanently-extended static panel has no
            // motion to replay, so seeding a DeployableExtended for it stores an event that every
            // later replay of the craft must carry and can never render. The BROKEN branch below
            // is deliberately NOT gated.
            if ((DeployableHasNoPoseAnimation(deployable.animationName) || ModPartModulePoll.OwnsDeploy(p))
                && deployable.deployState != ModuleDeployablePart.DeployState.BROKEN)
                return false;

            if (deployable.deployState == ModuleDeployablePart.DeployState.EXTENDED)
            {
                sets.extendedDeployables.Add(p.persistentId);
                ParsekLog.Verbose(logTag,
                    $"Seeded already-extended deployable: '{p.partInfo?.name}' pid={p.persistentId}");
            }
            // S6: a panel that is ALREADY BROKEN when recording starts. Without this the broken
            // set would be empty on the first poll, read the live BROKEN state as an ENTERING
            // edge, and emit a DeployableBroken the recording never witnessed — the break would
            // appear to happen at the start of every later recording of that craft. The two
            // states are mutually exclusive, hence the else.
            else if (deployable.deployState == ModuleDeployablePart.DeployState.BROKEN)
            {
                sets.brokenDeployables.Add(p.persistentId);
                ParsekLog.Verbose(logTag,
                    $"Seeded already-broken deployable: '{p.partInfo?.name}' pid={p.persistentId}");
            }

            return true;
        }

        /// <summary>
        /// S7: a drill / ISRU already RUNNING when recording starts. Without this the first poll
        /// would read the live active state as an activation edge and emit a spurious
        /// ConverterActivated - so a base that had been mining for an hour would look like it
        /// started the moment the recording did. (The precedent is
        /// FlightRecorder.InitializeHarvestWindowAtStart, which opens the resource window at start
        /// for the same reason.)
        /// </summary>
        private static void SeedConverters(Part p, PartTrackingSets sets, string logTag)
        {
            int byThemselves = ConverterSet.ReadSwitchedByThemselves(p);
            if (byThemselves != 0) sets.convertersSwitchedByThemselves[p.persistentId] = byThemselves;
            if (!FlightRecorder.IsAnyConverterActiveOnPart(p)) return;

            sets.activeConverterParts.Add(p.persistentId);
            sets.runningConverters[p.persistentId] = ConverterSet.Read(p);
            ParsekLog.Verbose(logTag,
                $"Seeded already-running converter: '{p.partInfo?.name}' pid={p.persistentId}");
        }

        /// <summary>
        /// A wheel that is ALREADY broken when recording starts. Without this the first poll would
        /// read the live flag as a break edge and write a WheelBroken the recording never
        /// witnessed, so the wheel would appear to break the moment every later recording of that
        /// rover started.
        /// </summary>
        private static void SeedWheelDamage(Part p, PartTrackingSets sets, string logTag)
        {
            if (!FlightRecorder.IsAnyWheelDamagedOnPart(p)) return;

            sets.damagedWheelParts.Add(p.persistentId);
            ParsekLog.Verbose(logTag,
                $"Seeded already-broken wheel: '{p.partInfo?.name}' pid={p.persistentId}");
        }

        /// <summary>
        /// S4: a kerbal who is ALREADY on EVA with his jetpack out, or already ragdolled, when
        /// recording starts. Same argument as every other seeder: without it the first poll reads
        /// the live state as an entering edge and writes an event the recording never witnessed.
        ///
        /// TYPED cast, matching FlightRecorder.CheckEvaState - only JetpackDeployed is a KSPField,
        /// so a Fields walk would miss isRagdoll entirely. THRUST is deliberately not seeded: it is
        /// a momentary input, and a kerbal caught mid-burst at recording start has the debounce
        /// window ahead of him anyway.
        /// </summary>
        private static void SeedEvaState(Part p, PartTrackingSets sets, string logTag)
        {
            var eva = p.FindModuleImplementing<KerbalEVA>();
            if (eva == null) return;

            if (eva.JetpackDeployed)
            {
                sets.jetpackDeployedParts.Add(p.persistentId);
                ParsekLog.Verbose(logTag,
                    $"Seeded already-deployed EVA jetpack: '{p.partInfo?.name}' pid={p.persistentId}");
            }
            if (eva.isRagdoll)
            {
                sets.ragdollParts.Add(p.persistentId);
                ParsekLog.Verbose(logTag,
                    $"Seeded already-ragdolled kerbal: '{p.partInfo?.name}' pid={p.persistentId}");
            }
        }

        private static void SeedLights(Part p, PartTrackingSets sets,
            string logTag)
        {
            bool hasModuleLight = false;
            var light = p.FindModuleImplementing<ModuleLight>();
            if (light != null)
            {
                hasModuleLight = true;
                if (light.isOn)
                {
                    sets.lightsOn.Add(p.persistentId);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-on light: '{p.partInfo?.name}' pid={p.persistentId}");
                }
                if (light.isBlinking)
                {
                    sets.blinkingLights.Add(p.persistentId);
                    float safeBlinkRate = light.blinkRate > 0f ? light.blinkRate : 1f;
                    sets.lightBlinkRates[p.persistentId] = safeBlinkRate;
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-blinking light: '{p.partInfo?.name}' pid={p.persistentId} rate={safeBlinkRate:F2}");
                }
            }

            KerbalEVA kerbal = hasModuleLight ? null : p.FindModuleImplementing<KerbalEVA>();
            if (kerbal != null)
            {
                if (!kerbal.lampOn) return;
                sets.lightsOn.Add(p.persistentId);
                ParsekLog.Verbose(logTag, $"Seeded already-on helmet lamp: '{p.partInfo?.name}' pid={p.persistentId}");
                return;
            }

            // ColorChanger-based cabin lights (only if no ModuleLight to avoid double-counting)
            if (!hasModuleLight)
            {
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    var cc = p.Modules[m] as ModuleColorChanger;
                    if (cc == null || !cc.toggleInFlight) continue;
                    if (cc.animState)
                    {
                        sets.lightsOn.Add(p.persistentId);
                        ParsekLog.Verbose(logTag,
                            $"Seeded already-on ColorChanger light: '{p.partInfo?.name}' pid={p.persistentId}");
                    }
                    break;
                }
            }
        }

        private static void SeedGear(Part p, PartTrackingSets sets, string logTag)
        {
            for (int m = 0; m < p.Modules.Count; m++)
            {
                var wheel = p.Modules[m] as ModuleWheels.ModuleWheelDeployment;
                if (wheel == null) continue;
                FlightRecorder.ClassifyGearState(wheel.stateString, out bool isDeployed, out bool isRetracted);
                if (isDeployed)
                {
                    sets.deployedGear.Add(p.persistentId);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-deployed gear: '{p.partInfo?.name}' pid={p.persistentId}");
                }
                break; // one deployment module per part
            }
        }

        private static void SeedCargoBays(Part p, ModuleCargoBay cargo,
            PartTrackingSets sets, string logTag)
        {
            if (cargo == null) return;

            int deployIdx = cargo.DeployModuleIndex;
            if (deployIdx >= 0 && deployIdx < p.Modules.Count)
            {
                var anim = p.Modules[deployIdx] as ModuleAnimateGeneric;
                if (anim != null)
                {
                    FlightRecorder.ClassifyCargoBayState(anim.animTime, cargo.closedPosition,
                        FlightRecorder.ResolveCargoBayDeployLimitStop(anim, cargo.closedPosition),
                        out bool isOpen, out bool isClosed);
                    if (isOpen)
                    {
                        sets.openCargoBays.Add(p.persistentId);
                        ParsekLog.Verbose(logTag,
                            $"Seeded already-open cargo bay: '{p.partInfo?.name}' pid={p.persistentId}");
                    }
                }
            }
        }

        private static void SeedLadders(Part p, PartTrackingSets sets, string logTag)
        {
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module == null) continue;
                if (!string.Equals(module.moduleName, "RetractableLadder", System.StringComparison.Ordinal))
                    continue;

                bool ladderDeployed, ladderRetracted;
                if (FlightRecorder.TryClassifyRetractableLadderState(module, out ladderDeployed, out ladderRetracted) && ladderDeployed)
                {
                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    sets.deployedLadders.Add(key);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-deployed ladder: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
                }
                break;
            }
        }

        private static void SeedAnimationGroupsAndSurfaces(Part p, PartTrackingSets sets, string logTag)
        {
            for (int m = 0; m < p.Modules.Count; m++)
            {
                PartModule module = p.Modules[m];
                if (module == null) continue;

                if (string.Equals(module.moduleName, "ModuleAnimationGroup", System.StringComparison.Ordinal))
                {
                    bool agDeployed, agRetracted;
                    if (FlightRecorder.TryClassifyAnimationGroupState(module, out agDeployed, out agRetracted) && agDeployed)
                    {
                        ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        sets.deployedAnimationGroups.Add(key);
                        ParsekLog.Verbose(logTag,
                            $"Seeded already-deployed animation group: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
                    }
                }
                else if (string.Equals(module.moduleName, "ModuleAeroSurface", System.StringComparison.Ordinal))
                {
                    bool asDeployed, asRetracted;
                    if (FlightRecorder.TryClassifyAeroSurfaceState(module, out asDeployed, out asRetracted) && asDeployed)
                    {
                        ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        sets.deployedAeroSurfaceModules.Add(key);
                        ParsekLog.Verbose(logTag,
                            $"Seeded already-deployed aero surface: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
                    }
                }
                else if (string.Equals(module.moduleName, "ModuleControlSurface", System.StringComparison.Ordinal))
                {
                    bool csDeployed, csRetracted;
                    if (FlightRecorder.TryClassifyControlSurfaceState(module, out csDeployed, out csRetracted) && csDeployed)
                    {
                        ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        sets.deployedControlSurfaceModules.Add(key);
                        ParsekLog.Verbose(logTag,
                            $"Seeded already-deployed control surface: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
                    }
                }
                else if (string.Equals(module.moduleName, "ModuleRobotArmScanner", System.StringComparison.Ordinal))
                {
                    bool rasDeployed, rasRetracted;
                    if (FlightRecorder.TryClassifyRobotArmScannerState(module, out rasDeployed, out rasRetracted) && rasDeployed)
                    {
                        ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        sets.deployedRobotArmScannerModules.Add(key);
                        ParsekLog.Verbose(logTag,
                            $"Seeded already-deployed robot arm scanner: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
                    }
                }
            }
        }

        /// <summary>
        /// Seeds AnimateGeneric modules, using the same exclusion logic as
        /// FlightRecorder.CheckAnimateGenericState / SkipsStandaloneAnimateGeneric.
        /// Parts with dedicated handlers (deployables, gear, cargo bays, ladders,
        /// animation groups, aero/control surfaces, robot arm scanners) are skipped to
        /// avoid duplicate state tracking; a ModuleAnimateHeat part (a jet engine's thrust
        /// reverser) is seeded like any other, as the poll reads it.
        /// </summary>
        private static void SeedAnimateGeneric(Part p, ModuleCargoBay cargo,
            PartTrackingSets sets, string logTag)
        {
            SeedFurtherDeployables(p, sets, logTag);
            // Delegate to FlightRecorder's canonical exclusion check (avoids duplication)
            if (FlightRecorder.SkipsStandaloneAnimateGeneric(p, out int bayModuleIndex)) return;

            for (int m = 0; m < p.Modules.Count; m++)
            {
                var animGeneric = p.Modules[m] as ModuleAnimateGeneric;
                if (animGeneric == null || m == bayModuleIndex) continue;
                if (string.IsNullOrEmpty(animGeneric.animationName)
                    || ModPartModulePoll.OwnsClip(p, animGeneric.animationName)) continue;

                bool agDeployed, agRetracted;
                if (FlightRecorder.TryClassifyAnimateGenericState(animGeneric, out agDeployed, out agRetracted) && agDeployed)
                {
                    ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                    sets.deployedAnimateGenericModules.Add(key);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-deployed AnimateGeneric: '{p.partInfo?.name}' pid={p.persistentId} midx={m}");
                }
            }
        }

        private static void SeedEngines(
            List<(Part part, ModuleEngines engine, int moduleIndex)> cachedEngines,
            PartTrackingSets sets, string logTag)
        {
            if (cachedEngines == null) return;

            if (sets.allEngineKeys == null)
                sets.allEngineKeys = new HashSet<ulong>();

            for (int i = 0; i < cachedEngines.Count; i++)
            {
                var (part, engine, moduleIndex) = cachedEngines[i];
                if (part == null || engine == null) continue;
                ulong key = FlightRecorder.EncodeEngineKey(part.persistentId, moduleIndex);
                sets.allEngineKeys.Add(key);
                if (FlightRecorder.ShouldRecordEngineAsIgnited(
                        engine.EngineIgnited, engine.isOperational, engine.finalThrust))
                {
                    sets.activeEngineKeys.Add(key);
                    float power = FlightRecorder.ComputeRecordedEnginePower(
                        engine.currentThrottle, engine.finalThrust, engine.maxThrust);
                    sets.lastThrottle[key] = power;
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-active engine: '{part.partInfo?.name}' pid={part.persistentId} midx={moduleIndex} recordedPower={power:F2} finalThrust={engine.finalThrust:F2}");
                }
            }
        }

        private static void SeedRcs(
            List<(Part part, ModuleRCS rcs, int moduleIndex)> cachedRcsModules,
            PartTrackingSets sets, string logTag)
        {
            if (cachedRcsModules == null) return;

            for (int i = 0; i < cachedRcsModules.Count; i++)
            {
                var (part, rcs, moduleIndex) = cachedRcsModules[i];
                if (part == null || rcs == null) continue;
                // Seed only a module whose thrusters fire: the recorder records firing, not the
                // RCS toggle (FlightRecorder.IsRcsFiring), so a toggled-on silent module starts
                // unseeded and its first sustained burst records RCSActivated.
                float power = FlightRecorder.ComputeRcsPower(rcs.thrustForces, rcs.thrusterPower);
                if (FlightRecorder.IsRcsFiring(rcs.rcs_active && rcs.rcsEnabled, power))
                {
                    ulong key = FlightRecorder.EncodeEngineKey(part.persistentId, moduleIndex);
                    sets.activeRcsKeys.Add(key);
                    sets.lastRcsThrottle[key] = power;
                    int mask = SeedRcsNozzleMask(sets, key, rcs.thrustForces);
                    ParsekLog.Verbose(logTag,
                        $"Seeded already-active RCS: '{part.partInfo?.name}' pid={part.persistentId} midx={moduleIndex} power={power:F2}" +
                        (mask != 0 ? " nozzles=" + FlightRecorder.FormatRcsNozzleMask(mask) : ""));
                }
            }
        }

        /// <summary>
        /// The lit-nozzle mask a module seeded as firing starts with: the window the recorder
        /// already tracks for it, else this firing frame's nozzles (a seed is only taken on a
        /// frame that fires, so this is never a quiet frame's empty mask). Marked as written,
        /// so the recorder's next poll writes only a change. 0 when the module's nozzles are not
        /// recorded or no nozzle fires.
        /// </summary>
        internal static int SeedRcsNozzleMask(PartTrackingSets sets, ulong key, float[] thrustForces)
        {
            if (sets?.rcsNozzleStates == null || thrustForces == null) return 0;
            int nozzleCount = thrustForces.Length;
            if (!FlightRecorder.IsRcsNozzleMaskRecordable(nozzleCount))
            {
                sets.rcsNozzleStates.Remove(key);
                return 0;
            }
            int mask = FlightRecorder.ComputeRcsFrameNozzleMask(thrustForces);
            if (sets.rcsNozzleStates.TryGetValue(key, out RcsNozzleMaskState state)
                && state != null && state.nozzleCount == nozzleCount)
                mask |= state.litMask;
            else
            {
                state = new RcsNozzleMaskState(nozzleCount);
                sets.rcsNozzleStates[key] = state;
            }
            if (mask == 0) return 0;
            state.SeedWritten(mask);
            return mask;
        }

        /// <summary>The mask a seeded firing module's seed event carries; 0 for none.</summary>
        internal static int SeededRcsNozzleMask(PartTrackingSets sets, ulong key)
        {
            if (sets?.rcsNozzleStates == null) return 0;
            return sets.rcsNozzleStates.TryGetValue(key, out RcsNozzleMaskState state) && state != null
                ? state.lastWrittenMask
                : 0;
        }

        private static void SeedAnimateHeat(Vessel v, PartTrackingSets sets, string logTag)
        {
            for (int i = 0; i < v.parts.Count; i++)
            {
                Part p = v.parts[i];
                if (p == null) continue;
                for (int m = 0; m < p.Modules.Count; m++)
                {
                    PartModule module = p.Modules[m];
                    if (module == null) continue;
                    if (!string.Equals(module.moduleName, "ModuleAnimateHeat", System.StringComparison.Ordinal))
                        continue;
                    if (!FlightRecorder.TryClassifyAnimateHeatState(module, out float normalizedHeat, out _))
                        continue;
                    HeatLevel level;
                    if (normalizedHeat >= FlightRecorder.AnimateHeatHotThreshold)
                        level = HeatLevel.Hot;
                    else if (normalizedHeat >= FlightRecorder.AnimateHeatMediumThreshold)
                        level = HeatLevel.Medium;
                    else
                        level = HeatLevel.Cold;
                    if (level != HeatLevel.Cold)
                    {
                        ulong key = FlightRecorder.EncodeEngineKey(p.persistentId, m);
                        sets.animateHeatLevels[key] = level;
                        ParsekLog.Verbose(logTag,
                            $"Seeded AnimateHeat: '{p.partInfo?.name}' pid={p.persistentId} midx={m} level={level} heat={normalizedHeat:F3}");
                    }
                }
            }
        }

        /// <summary>
        /// Gives each DeployableExtended event of a control surface or airbrake the signed deflection
        /// a polled one carries (<see cref="PartStatePoller.WithSurfaceDeployDeflection"/>). The
        /// tracking sets hold no angle, and an event without one leaves the ghost to guess the side.
        /// </summary>
        internal static void StampSurfaceDeflections(List<PartEvent> events, Vessel vessel, string logTag)
        {
            if (events == null || ReferenceEquals(vessel, null) || vessel.parts == null) return;
            for (int i = 0; i < events.Count; i++)
                events[i] = StampSurfaceDeflection(events[i], vessel, logTag);
        }

        private static PartEvent StampSurfaceDeflection(PartEvent evt, Vessel vessel, string logTag)
        {
            if (evt.eventType != PartEventType.DeployableExtended
                || ReferenceEquals(vessel, null) || vessel.parts == null) return evt;
            uint pid = evt.partPersistentId;
            Part part = vessel.parts.Find(p => !ReferenceEquals(p, null) && p.persistentId == pid);
            int index = evt.moduleIndex;
            return ReferenceEquals(part, null) || part.Modules == null || index < 0 || index >= part.Modules.Count
                ? evt : PartStatePoller.WithSurfaceDeployDeflection(evt, part.Modules[index], vessel, logTag);
        }

        /// <summary>
        /// Emits seed PartEvents for all non-default initial part states found in
        /// the tracking sets. These events are inserted at recording start so that
        /// ghost playback can reconstruct the correct visual state even when playback
        /// begins at the start of the recording (before any transition events).
        ///
        /// Pure static method — no Unity dependency beyond the data already captured
        /// in the tracking sets. Directly testable.
        /// </summary>
        /// <param name="sets">The populated tracking sets (after SeedPartStates).</param>
        /// <param name="partNamesByPid">Map from part persistentId to part name for event logging.</param>
        /// <param name="startUT">The UT to stamp on all seed events.</param>
        /// <param name="logTag">Log subsystem tag ("Recorder" or "BgRecorder").</param>
        /// <param name="vessel">The vessel the sets were seeded from, for the values its surfaces'
        /// events carry (<see cref="StampSurfaceDeflections"/>).</param>
        /// <returns>List of seed PartEvents (may be empty, never null).</returns>
        internal static List<PartEvent> EmitSeedEvents(
            PartTrackingSets sets,
            Dictionary<uint, string> partNamesByPid,
            double startUT,
            string logTag,
            Vessel vessel = null)
        {
            var events = new List<PartEvent>();
            if (sets == null) return events;

            // Helper to look up part name by pid
            string NameFor(uint pid)
            {
                string n;
                return partNamesByPid != null && partNamesByPid.TryGetValue(pid, out n) ? n : "unknown";
            }

            // Helper to emit a seed event for each pid in a uint-keyed set (value=0, moduleIndex=0)
            void EmitFromUintSet(HashSet<uint> set, PartEventType evtType, Dictionary<uint, int> running = null)
            {
                if (set == null) return;
                foreach (uint pid in set)
                {
                    events.Add(new PartEvent
                    {
                        ut = startUT,
                        partPersistentId = pid,
                        eventType = evtType,
                        partName = NameFor(pid),
                        value = ConverterSet.SeedValue(running, pid),
                        moduleIndex = 0
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: {evtType} pid={pid} part='{NameFor(pid)}'");
                }
            }

            // --- uint-keyed sets (pid only, moduleIndex = 0) ---

            EmitFromUintSet(sets.extendedDeployables, PartEventType.DeployableExtended);
            // S6: a recording that STARTS with a broken panel needs the ghost told so at UT0 —
            // the ghost is built from the prefab (intact) and nothing else would hide the subtree.
            EmitFromUintSet(sets.brokenDeployables, PartEventType.DeployableBroken);
            // S7: a recording that starts with the drill already turning needs the running loop
            // started at UT0 rather than at the recording's first toggle (which may never come).
            EmitFromUintSet(sets.activeConverterParts, PartEventType.ConverterActivated, sets.runningConverters);
            // A recording that starts with a wheel already broken. The snapshot baseline shows the
            // busted mesh at spawn too; the seed keeps the split reducer and the loop-cycle replay
            // honest, exactly like the broken-deployable seed above.
            EmitFromUintSet(sets.damagedWheelParts, PartEventType.WheelBroken);
            // Value 0: already at full rate, so the ghost does not ramp up at the start.
            EmitFromUintSet(sets.spinningParts, PartEventType.ModuleSpinStarted);
            // S4: a recording that starts with the kerbal's pack already out, or already tumbling.
            EmitFromUintSet(sets.jetpackDeployedParts, PartEventType.EvaJetpackDeployed);
            EmitFromUintSet(sets.ragdollParts, PartEventType.EvaRagdollStarted);
            EmitFromUintSet(sets.jettisonedShrouds, PartEventType.ShroudJettisoned);
            EmitFromUintSet(sets.deployedFairings, PartEventType.FairingJettisoned);
            EmitFromUintSet(sets.lightsOn, PartEventType.LightOn);

            // blinkingLights → LightBlinkEnabled (value = blink rate from lightBlinkRates)
            // NOTE: must emit BEFORE deployedGear/openCargoBays to preserve original ordering
            if (sets.blinkingLights != null)
            {
                foreach (uint pid in sets.blinkingLights)
                {
                    float blinkRate = 1f;
                    if (sets.lightBlinkRates != null)
                        sets.lightBlinkRates.TryGetValue(pid, out blinkRate);
                    events.Add(new PartEvent
                    {
                        ut = startUT,
                        partPersistentId = pid,
                        eventType = PartEventType.LightBlinkEnabled,
                        partName = NameFor(pid),
                        value = blinkRate,
                        moduleIndex = 0
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: LightBlinkEnabled pid={pid} part='{NameFor(pid)}' rate={blinkRate.ToString("F2", CultureInfo.InvariantCulture)}");
                }
            }

            // deployedGear and openCargoBays (after blinkingLights to preserve original ordering)
            EmitFromUintSet(sets.deployedGear, PartEventType.GearDeployed);
            EmitFromUintSet(sets.openCargoBays, PartEventType.CargoBayOpened);

            // parachuteStates → ParachuteSemiDeployed (state 1) or ParachuteDeployed (state 2).
            // States 0 (stowed) and 3 (cut) emit nothing: both render as the ghost's build-time
            // pose, and there is no seed event type that would reproduce a cut chute's missing cap.
            if (sets.parachuteStates != null)
            {
                foreach (var kvp in sets.parachuteStates)
                {
                    uint pid = kvp.Key;
                    int chuteState = kvp.Value;
                    PartEventType eventType;
                    if (chuteState == FlightRecorder.ParachuteStateDeployed)
                        eventType = PartEventType.ParachuteDeployed;
                    else if (chuteState == FlightRecorder.ParachuteStateSemiDeployed)
                        eventType = PartEventType.ParachuteSemiDeployed;
                    else
                        continue; // stowed or cut — no seed event needed
                    events.Add(new PartEvent
                    {
                        ut = startUT,
                        partPersistentId = pid,
                        eventType = eventType,
                        partName = NameFor(pid),
                        value = 0f,
                        moduleIndex = 0
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: {eventType} pid={pid} part='{NameFor(pid)}'");
                }
            }

            // modClipLevels: the clip slot as moduleIndex, the level held as value.
            if (sets.modClipLevels != null && sets.modClipLevels.Count > 0)
            {
                var clipKeys = new List<ulong>(sets.modClipLevels.Keys);
                clipKeys.Sort();
                for (int k = 0; k < clipKeys.Count; k++)
                {
                    FlightRecorder.DecodeEngineKey(clipKeys[k], out uint pid, out int slot);
                    float level = sets.modClipLevels[clipKeys[k]];
                    events.Add(new PartEvent
                    {
                        ut = startUT, partPersistentId = pid, eventType = PartEventType.ModuleClipPlayed,
                        partName = NameFor(pid), value = level, moduleIndex = slot,
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: ModuleClipPlayed pid={pid} slot={slot} " +
                        $"part='{NameFor(pid)}' level={level.ToString("F2", CultureInfo.InvariantCulture)}");
                }
            }

            // modPoseTargets: the pose ordinal as moduleIndex, the target as value.
            if (sets.modPoseTargets != null && sets.modPoseTargets.Count > 0)
            {
                var poseKeys = new List<ulong>(sets.modPoseTargets.Keys);
                poseKeys.Sort();
                for (int k = 0; k < poseKeys.Count; k++)
                {
                    FlightRecorder.DecodeEngineKey(poseKeys[k], out uint pid, out int ordinal);
                    float target = sets.modPoseTargets[poseKeys[k]];
                    events.Add(new PartEvent
                    {
                        ut = startUT, partPersistentId = pid, eventType = PartEventType.ModulePoseSet,
                        partName = NameFor(pid), value = target, moduleIndex = ordinal,
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: ModulePoseSet pid={pid} pose={ordinal} " +
                        $"part='{NameFor(pid)}' target={target.ToString("F2", CultureInfo.InvariantCulture)}");
                }
            }

            // modLamps: the lamp's number as moduleIndex, its LightOn value.
            if (sets.modLamps != null && sets.modLamps.Count > 0)
            {
                var lampKeys = new List<ulong>(sets.modLamps.Keys);
                lampKeys.Sort();
                for (int k = 0; k < lampKeys.Count; k++)
                {
                    FlightRecorder.DecodeEngineKey(lampKeys[k], out uint pid, out int lamp);
                    float value = sets.modLamps[lampKeys[k]];
                    events.Add(new PartEvent
                    {
                        ut = startUT, partPersistentId = pid, eventType = PartEventType.LightOn,
                        partName = NameFor(pid), value = value, moduleIndex = lamp,
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: LightOn pid={pid} lamp={lamp} " +
                        $"part='{NameFor(pid)}' value={value.ToString("0.##", CultureInfo.InvariantCulture)}");
                }
            }

            // realChuteCanopyStates: the same rule per canopy, the canopy index as moduleIndex.
            if (sets.realChuteCanopyStates != null && sets.realChuteCanopyStates.Count > 0)
            {
                var canopyKeys = new List<ulong>(sets.realChuteCanopyStates.Keys);
                canopyKeys.Sort();
                for (int k = 0; k < canopyKeys.Count; k++)
                {
                    int chuteState = sets.realChuteCanopyStates[canopyKeys[k]];
                    PartEventType eventType;
                    if (chuteState == FlightRecorder.ParachuteStateDeployed)
                        eventType = PartEventType.ParachuteDeployed;
                    else if (chuteState == FlightRecorder.ParachuteStateSemiDeployed)
                        eventType = PartEventType.ParachuteSemiDeployed;
                    else
                        continue;
                    FlightRecorder.DecodeEngineKey(canopyKeys[k], out uint pid, out int canopy);
                    events.Add(new PartEvent
                    {
                        ut = startUT,
                        partPersistentId = pid,
                        eventType = eventType,
                        partName = NameFor(pid),
                        value = 0f,
                        moduleIndex = canopy
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: {eventType} pid={pid} canopy={canopy} part='{NameFor(pid)}' (RealChute)");
                }
            }

            // --- ulong-keyed deployable sets (all emit DeployableExtended with decoded moduleIndex) ---

            void EmitDeployableFromUlongSet(HashSet<ulong> set, string source)
            {
                if (set == null) return;
                foreach (ulong key in set)
                {
                    uint pid; int midx;
                    FlightRecorder.DecodeEngineKey(key, out pid, out midx);
                    events.Add(new PartEvent
                    {
                        ut = startUT,
                        partPersistentId = pid,
                        eventType = PartEventType.DeployableExtended,
                        partName = NameFor(pid),
                        value = 0f,
                        moduleIndex = midx
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: DeployableExtended ({source}) pid={pid} midx={midx} part='{NameFor(pid)}'");
                }
            }

            EmitDeployableFromUlongSet(sets.deployedLadders, "ladder");
            EmitDeployableFromUlongSet(sets.deployedAnimationGroups, "animGroup");
            EmitDeployableFromUlongSet(sets.deployedAnimateGenericModules, "animGeneric");
            EmitDeployableFromUlongSet(sets.deployedAeroSurfaceModules, "aeroSurface");
            EmitDeployableFromUlongSet(sets.deployedControlSurfaceModules, "controlSurface");
            EmitDeployableFromUlongSet(sets.deployedRobotArmScannerModules, "robotArmScanner");

            EmitHeatSeedEvents(sets, events, startUT, logTag, NameFor);
            EmitEngineSeedEvents(sets, events, startUT, logTag, NameFor);
            EmitRcsSeedEvents(sets, events, startUT, logTag, NameFor);
            StampSurfaceDeflections(events, vessel, logTag);

            ParsekLog.Info(logTag, $"Seed events emitted: {events.Count} events at UT={startUT.ToString("F2", CultureInfo.InvariantCulture)}");
            return events;
        }

        /// <summary>
        /// Emits ThermalAnimationHot/Medium seed events from animateHeatLevels.
        /// </summary>
        private static void EmitHeatSeedEvents(
            PartTrackingSets sets, List<PartEvent> events,
            double startUT, string logTag, System.Func<uint, string> NameFor)
        {
            if (sets.animateHeatLevels == null) return;

            foreach (var kvp in sets.animateHeatLevels)
            {
                ulong key = kvp.Key;
                HeatLevel level = kvp.Value;
                if (level == HeatLevel.Cold) continue; // no seed event for cold
                uint pid; int midx;
                FlightRecorder.DecodeEngineKey(key, out pid, out midx);
                PartEventType eventType = level == HeatLevel.Hot
                    ? PartEventType.ThermalAnimationHot
                    : PartEventType.ThermalAnimationMedium;
                events.Add(new PartEvent
                {
                    ut = startUT,
                    partPersistentId = pid,
                    eventType = eventType,
                    partName = NameFor(pid),
                    value = 0f,
                    moduleIndex = midx
                });
                ParsekLog.Verbose(logTag, $"Seed event: {eventType} pid={pid} midx={midx} part='{NameFor(pid)}'");
            }
        }

        /// <summary>
        /// Emits one ConverterActivated seed per part in <c>activeConverterParts</c> (value = which run,
        /// moduleIndex 0, the same shape <see cref="EmitSeedEvents"/> writes). Used by the
        /// chain-promotion path, which skips the full seed set. Returns the count emitted.
        /// </summary>
        internal static int EmitConverterSeedEvents(
            PartTrackingSets sets, List<PartEvent> events,
            double startUT, string logTag, System.Func<uint, string> NameFor)
        {
            if (sets == null || sets.activeConverterParts == null || events == null)
                return 0;
            int emitted = 0;
            foreach (uint pid in sets.activeConverterParts)
            {
                string name = NameFor != null ? NameFor(pid) : "unknown";
                events.Add(new PartEvent
                {
                    ut = startUT,
                    partPersistentId = pid,
                    eventType = PartEventType.ConverterActivated,
                    partName = name,
                    value = ConverterSet.SeedValue(sets.runningConverters, pid),
                    moduleIndex = 0
                });
                emitted++;
                ParsekLog.Verbose(logTag, $"Seed event: ConverterActivated pid={pid} part='{name}' (promotion)");
            }
            return emitted;
        }

        /// <summary>
        /// Emits the EVA seeds of a chain promotion: what a kerbal's jetpack and ragdoll state is
        /// now, wherever the recording's own events do not already say so. Nothing polls a kerbal
        /// between the switch to him and the promotion, so a pack deployed in that window has no
        /// edge, and the ghost's plume gate (deployed, thrusting, not ragdoll) would stay shut for
        /// the whole EVA.
        /// <list type="bullet">
        /// <item>pack out now, last recorded jetpack edge not a deploy: EvaJetpackDeployed;</item>
        /// <item>ragdoll now, last recorded ragdoll edge not a start: EvaRagdollStarted;</item>
        /// <item>not ragdoll now, last recorded ragdoll edge a start: EvaRagdollEnded (the mirror;
        /// a ragdoll left open shuts the plume for the rest of the recording).</item>
        /// </list>
        /// A stowed pack needs no closing edge: the plume needs thrust, and stock does not thrust
        /// on a stowed pack.
        ///
        /// The UT keeps a seed inert for the tail trim and the no-op checks without changing what
        /// the recording already shows. A part with no EVA event gets <paramref name="seedUT"/>
        /// (the recording's start, like the engine and converter promotion seeds). A part that has
        /// some gets the UT of its last one; the stable event sort keeps the seed after it. Either
        /// way no thrust edge lies between the seed and the promotion, so no recorded plume moves.
        /// </summary>
        /// <param name="evaPartPids">Every part pid on the EVA vessel being promoted.</param>
        /// <param name="recordedEvents">The promoted recording's own events (may be null).</param>
        internal static int EmitEvaStateSeedEvents(
            PartTrackingSets sets, IEnumerable<uint> evaPartPids, List<PartEvent> recordedEvents,
            List<PartEvent> events, double seedUT, string logTag,
            System.Func<uint, string> NameFor)
        {
            if (sets == null || evaPartPids == null || events == null)
                return 0;

            int emitted = 0;
            foreach (uint pid in evaPartPids)
            {
                FindLastEvaEdges(recordedEvents, pid, out double lastEvaUT,
                    out PartEventType? lastJetpack, out PartEventType? lastRagdoll);
                double ut = double.IsNaN(lastEvaUT) ? seedUT : lastEvaUT;

                if (sets.jetpackDeployedParts != null && sets.jetpackDeployedParts.Contains(pid)
                    && lastJetpack != PartEventType.EvaJetpackDeployed)
                {
                    Emit(pid, PartEventType.EvaJetpackDeployed, ut);
                }

                bool ragdoll = sets.ragdollParts != null && sets.ragdollParts.Contains(pid);
                if (ragdoll && lastRagdoll != PartEventType.EvaRagdollStarted)
                    Emit(pid, PartEventType.EvaRagdollStarted, ut);
                else if (!ragdoll && lastRagdoll == PartEventType.EvaRagdollStarted)
                    Emit(pid, PartEventType.EvaRagdollEnded, ut);
            }
            return emitted;

            void Emit(uint pid, PartEventType type, double emitUT)
            {
                string name = NameFor != null ? NameFor(pid) : "unknown";
                events.Add(new PartEvent
                {
                    ut = emitUT,
                    partPersistentId = pid,
                    eventType = type,
                    partName = name,
                    value = 0f,
                    moduleIndex = 0
                });
                emitted++;
                ParsekLog.Verbose(logTag,
                    $"Seed event: {type} pid={pid} part='{name}' " +
                    $"ut={emitUT.ToString("F2", CultureInfo.InvariantCulture)} (promotion)");
            }
        }

        /// <summary>
        /// The last jetpack edge (deployed / stowed) and the last ragdoll edge (started / ended) a
        /// recording carries for one part, and the UT of its last EVA event of any kind (NaN when
        /// it has none). The list is not assumed sorted; the later list entry wins a UT tie.
        /// </summary>
        private static void FindLastEvaEdges(
            List<PartEvent> recordedEvents, uint pid, out double lastEvaUT,
            out PartEventType? lastJetpack, out PartEventType? lastRagdoll)
        {
            lastEvaUT = double.NaN;
            lastJetpack = null;
            lastRagdoll = null;
            if (recordedEvents == null) return;

            double jetpackUT = double.NegativeInfinity;
            double ragdollUT = double.NegativeInfinity;
            for (int i = 0; i < recordedEvents.Count; i++)
            {
                PartEvent evt = recordedEvents[i];
                if (evt.partPersistentId != pid) continue;
                switch (evt.eventType)
                {
                    case PartEventType.EvaJetpackDeployed:
                    case PartEventType.EvaJetpackStowed:
                        if (evt.ut >= jetpackUT)
                        {
                            jetpackUT = evt.ut;
                            lastJetpack = evt.eventType;
                        }
                        break;
                    case PartEventType.EvaRagdollStarted:
                    case PartEventType.EvaRagdollEnded:
                        if (evt.ut >= ragdollUT)
                        {
                            ragdollUT = evt.ut;
                            lastRagdoll = evt.eventType;
                        }
                        break;
                    case PartEventType.EvaJetpackThrustStarted:
                    case PartEventType.EvaJetpackThrustStopped:
                        break;
                    default:
                        continue;
                }
                if (double.IsNaN(lastEvaUT) || evt.ut > lastEvaUT)
                    lastEvaUT = evt.ut;
            }
        }

        /// <summary>
        /// Emits EngineIgnited seed events from activeEngineKeys with throttle values.
        /// Engines with throttle=0 are skipped — they are staged but not yet producing
        /// thrust, so no plume should be shown at playback start. The first real
        /// EngineThrottle or EngineIgnited transition event from per-frame polling will
        /// correctly start the plume when the player actually throttles up. (#165)
        /// </summary>
        internal static void EmitEngineSeedEvents(
            PartTrackingSets sets, List<PartEvent> events,
            double startUT, string logTag, System.Func<uint, string> NameFor)
        {
            if (sets.activeEngineKeys == null) return;

            int skippedZeroThrottle = 0;
            int idleSentinels = 0;
            foreach (ulong key in sets.activeEngineKeys)
            {
                uint pid; int midx;
                FlightRecorder.DecodeEngineKey(key, out pid, out midx);
                float throttle = 0f;
                if (sets.lastThrottle != null)
                    sets.lastThrottle.TryGetValue(key, out throttle);

                // Skip engines with zero throttle — they are staged but idle.
                // Emitting EngineIgnited(0) causes a visible plume flash-off at
                // playback start because playback briefly shows a plume then
                // immediately suppresses it. (#165)
                if (ShouldSkipZeroThrottleEngineSeed(throttle))
                {
                    skippedZeroThrottle++;
                    ParsekLog.Verbose(logTag, $"Seed event skipped: EngineIgnited pid={pid} midx={midx} throttle={throttle.ToString("F2", CultureInfo.InvariantCulture)} (idle engine, #165) part='{NameFor(pid)}'");
                    EmitEngineShutdownSentinel(events, startUT, pid, midx, NameFor, logTag,
                        "idle engine — prevents orphan auto-start");
                    idleSentinels++;
                    continue;
                }

                events.Add(new PartEvent
                {
                    ut = startUT,
                    partPersistentId = pid,
                    eventType = PartEventType.EngineIgnited,
                    partName = NameFor(pid),
                    value = throttle,
                    moduleIndex = midx
                });
                ParsekLog.Verbose(logTag, $"Seed event: EngineIgnited pid={pid} midx={midx} throttle={throttle.ToString("F2", CultureInfo.InvariantCulture)} part='{NameFor(pid)}'");
            }

            if (skippedZeroThrottle > 0)
                ParsekLog.Info(logTag, $"Skipped {skippedZeroThrottle} zero-throttle engine seed event(s) (#165)");
            if (idleSentinels > 0)
                ParsekLog.Info(logTag,
                    $"Emitted {idleSentinels} EngineShutdown sentinel(s) for idle zero-throttle engines (#165/#298)");

            // Emit EngineShutdown sentinels for engines present on the vessel but NOT
            // active. This prevents the playback Count==0 auto-start heuristic from
            // incorrectly showing flames on debris with depleted-fuel engines (#298).
            // The sentinel gives the recording at least one engine event, so Count > 0.
            if (sets.allEngineKeys != null)
            {
                int sentinels = 0;
                foreach (ulong key in sets.allEngineKeys)
                {
                    if (sets.activeEngineKeys != null && sets.activeEngineKeys.Contains(key))
                        continue; // active engine — already handled above
                    uint pid; int midx;
                    FlightRecorder.DecodeEngineKey(key, out pid, out midx);
                    EmitEngineShutdownSentinel(events, startUT, pid, midx, NameFor, logTag,
                        "engine present but not operational — prevents orphan auto-start");
                    sentinels++;
                }
                if (sentinels > 0)
                    ParsekLog.Info(logTag, $"Emitted {sentinels} EngineShutdown sentinel(s) for dead engines (#298)");
            }
        }

        /// <summary>
        /// Returns true if an engine seed event with the given throttle should be
        /// skipped (not emitted). Engines at zero throttle are staged but idle —
        /// emitting EngineIgnited(0) causes a visible plume flash-off at playback
        /// start. Pure static method for testability. (#165)
        /// </summary>
        internal static bool ShouldSkipZeroThrottleEngineSeed(float throttle)
        {
            return throttle <= 0f;
        }

        private static void EmitEngineShutdownSentinel(
            List<PartEvent> events, double startUT, uint pid, int midx,
            System.Func<uint, string> NameFor, string logTag, string reason)
        {
            events.Add(new PartEvent
            {
                ut = startUT,
                partPersistentId = pid,
                eventType = PartEventType.EngineShutdown,
                partName = NameFor(pid),
                value = 0f,
                moduleIndex = midx
            });
            ParsekLog.Verbose(logTag,
                $"Seed event: EngineShutdown sentinel pid={pid} midx={midx} ({reason})");
        }

        /// <summary>
        /// Emits RCSActivated seed events from activeRcsKeys with power values, each after the
        /// module's RCSNozzles seed when its lit-nozzle mask is known.
        /// </summary>
        private static void EmitRcsSeedEvents(
            PartTrackingSets sets, List<PartEvent> events,
            double startUT, string logTag, System.Func<uint, string> NameFor)
        {
            if (sets.activeRcsKeys == null) return;

            foreach (ulong key in sets.activeRcsKeys)
            {
                uint pid; int midx;
                FlightRecorder.DecodeEngineKey(key, out pid, out midx);
                float power = 0f;
                if (sets.lastRcsThrottle != null)
                    sets.lastRcsThrottle.TryGetValue(key, out power);
                int mask = SeededRcsNozzleMask(sets, key);
                if (mask != 0)
                {
                    events.Add(new PartEvent
                    {
                        ut = startUT,
                        partPersistentId = pid,
                        eventType = PartEventType.RCSNozzles,
                        partName = NameFor(pid),
                        value = mask,
                        moduleIndex = midx
                    });
                    ParsekLog.Verbose(logTag, $"Seed event: RCSNozzles pid={pid} midx={midx} mask={FlightRecorder.FormatRcsNozzleMask(mask)} part='{NameFor(pid)}'");
                }
                events.Add(new PartEvent
                {
                    ut = startUT,
                    partPersistentId = pid,
                    eventType = PartEventType.RCSActivated,
                    partName = NameFor(pid),
                    value = power,
                    moduleIndex = midx
                });
                ParsekLog.Verbose(logTag, $"Seed event: RCSActivated pid={pid} midx={midx} power={power.ToString("F2", CultureInfo.InvariantCulture)} part='{NameFor(pid)}'");
            }
        }
    }

    /// <summary>
    /// Parameter object bundling all part-event tracking collections needed by
    /// PartStateSeeder.SeedPartStates. Both FlightRecorder (instance fields) and
    /// BackgroundRecorder (BackgroundVesselState fields) create one of these,
    /// pointing at their respective collections.
    /// </summary>
    internal class PartTrackingSets
    {
        public HashSet<uint> deployedFairings = new HashSet<uint>();
        public HashSet<uint> jettisonedShrouds = new HashSet<uint>();
        public Dictionary<uint, int> parachuteStates = new Dictionary<uint, int>();
        /// <summary>
        /// The <see cref="parachuteStates"/> encoding per RealChute canopy, keyed
        /// <see cref="FlightRecorder.EncodeEngineKey"/>(pid, canopy index); only non-Stowed canopies.
        /// </summary>
        public Dictionary<ulong, int> realChuteCanopyStates = new Dictionary<ulong, int>();
        public HashSet<uint> extendedDeployables = new HashSet<uint>();
        /// <summary>S6: pids whose ModuleDeployablePart is BROKEN. Disjoint from extendedDeployables.</summary>
        public HashSet<uint> brokenDeployables = new HashSet<uint>();
        /// <summary>S7: pids with at least one running BaseConverter (ISRU / drill / harvester).</summary>
        public HashSet<uint> activeConverterParts = new HashSet<uint>();
        /// <summary>Which converters of those parts run (<see cref="ConverterSet"/>).</summary>
        public Dictionary<uint, int> runningConverters = new Dictionary<uint, int>();
        /// <summary>Converters that stand as they do by their own doing
        /// (<see cref="ConverterSet.ReadSwitchedByThemselves"/>). Read from the live part each time, kept by
        /// no recorder.</summary>
        public Dictionary<uint, int> convertersSwitchedByThemselves = new Dictionary<uint, int>();
        /// <summary>Pids with a broken ModuleWheelDamage (stock isDamaged).</summary>
        public HashSet<uint> damagedWheelParts = new HashSet<uint>();
        /// <summary>S4: pids whose KerbalEVA has its jetpack extended.</summary>
        public HashSet<uint> jetpackDeployedParts = new HashSet<uint>();
        /// <summary>
        /// S4: pids whose KerbalEVA is ragdolled. Seeded and diffed for the same reason as the
        /// jetpack pose - a kerbal can be knocked over across a rails span - even though the ghost
        /// renders no ragdoll POSE (events only; see PartEventType.EvaRagdollStarted).
        /// </summary>
        public HashSet<uint> ragdollParts = new HashSet<uint>();
        public HashSet<uint> lightsOn = new HashSet<uint>();
        public HashSet<uint> blinkingLights = new HashSet<uint>();
        public Dictionary<uint, float> lightBlinkRates = new Dictionary<uint, float>();
        public HashSet<uint> deployedGear = new HashSet<uint>();
        public HashSet<uint> openCargoBays = new HashSet<uint>();
        public HashSet<ulong> deployedLadders = new HashSet<ulong>();
        public HashSet<ulong> deployedAnimationGroups = new HashSet<ulong>();
        public HashSet<ulong> deployedAnimateGenericModules = new HashSet<ulong>();
        public HashSet<ulong> deployedAeroSurfaceModules = new HashSet<ulong>();
        public HashSet<ulong> deployedControlSurfaceModules = new HashSet<ulong>();
        public HashSet<ulong> deployedRobotArmScannerModules = new HashSet<ulong>();
        /// <summary>Pids whose own spin module turns (<see cref="PartEventType.ModuleSpinStarted"/>).</summary>
        public HashSet<uint> spinningParts = new HashSet<uint>();
        /// <summary>The held level of each mod clip not at rest (<see cref="PartEventType.ModuleClipPlayed"/>),
        /// keyed <see cref="FlightRecorder.EncodeEngineKey"/>(pid, clip slot).</summary>
        public Dictionary<ulong, float> modClipLevels = new Dictionary<ulong, float>();
        /// <summary>The target of each mod pose away from its rest (<see cref="PartEventType.ModulePoseSet"/>),
        /// keyed <see cref="FlightRecorder.EncodeEngineKey"/>(pid, pose ordinal).</summary>
        public Dictionary<ulong, float> modPoseTargets = new Dictionary<ulong, float>();
        /// <summary>The numbered lamps that are lit (<see cref="ModPartLamps"/>), keyed
        /// <see cref="FlightRecorder.EncodeEngineKey"/>(pid, lamp number), with their LightOn value.</summary>
        public Dictionary<ulong, float> modLamps = new Dictionary<ulong, float>();
        public Dictionary<ulong, HeatLevel> animateHeatLevels = new Dictionary<ulong, HeatLevel>();
        public HashSet<ulong> activeEngineKeys = new HashSet<ulong>();
        public Dictionary<ulong, float> lastThrottle = new Dictionary<ulong, float>();
        public HashSet<ulong> activeRcsKeys = new HashSet<ulong>();
        public Dictionary<ulong, float> lastRcsThrottle = new Dictionary<ulong, float>();
        /// <summary>
        /// The recorder's lit-nozzle window per RCS module key
        /// (<see cref="FlightRecorder.ProcessRcsDebounce"/>). A seed of a firing module marks its
        /// mask as written here, and the seed event carries it.
        /// </summary>
        public Dictionary<ulong, RcsNozzleMaskState> rcsNozzleStates = new Dictionary<ulong, RcsNozzleMaskState>();
        /// <summary>
        /// All engine keys present on the vessel (active + inactive). Populated by
        /// SeedEngines. Used by EmitEngineSeedEvents to emit EngineShutdown sentinels
        /// for dead or idle-zero-throttle engines, preventing the playback Count==0
        /// auto-start heuristic from incorrectly firing on debris engines that
        /// should start visually off (#165/#298).
        /// </summary>
        public HashSet<ulong> allEngineKeys = new HashSet<ulong>();
    }
}
