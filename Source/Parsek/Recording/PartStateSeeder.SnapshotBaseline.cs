using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// One part's build-time module baseline, read out of its snapshot PART node.
    /// Every field is nullable / empty by default: "no opinion" means the existing
    /// spawn baseline (all-stowed prefab pose) stands, so a snapshot that carries none
    /// of these keys reproduces today's behaviour byte for byte.
    ///
    /// Precedence contract: this is a BUILD-TIME baseline only. It is applied at the
    /// tail of <c>GhostPlaybackLogic.PopulateGhostInfoDictionaries</c>, i.e. AFTER the
    /// existing stow/cold baselines and BEFORE the prefix replay in
    /// <c>ApplyPartEvents</c> — so any seed or recorded event at or before the playback
    /// cursor overrides it.
    ///
    /// HOW FAR THAT ACTUALLY GOES on a split TIP, whose snapshot is a COPY of the
    /// parent's launch-time one (<c>RecordingOptimizer.SplitAtSection</c> step 8) and so
    /// stale by construction. A seed exists only for a family the HEAD SPAN emitted at
    /// least one event for. For those, <c>BuildTransientStateSeeds</c> now seeds BOTH
    /// directions of the reversible families (<c>AppendReversibleStateSeeds</c>), so a
    /// stale baseline is corrected either way — that inactive direction was added
    /// precisely because it is not redundant post-M1. For a family the head span emitted
    /// NOTHING for there is no seed and the stale baseline stands; that is normally right,
    /// because "no event" means the state did not change during the head span and the
    /// launch-time value is still the value at the cut. It is wrong only where the
    /// recorder cannot SEE a change at all (the dead-probe families: ladders, robot-arm
    /// scanners), which is the same blind spot pre-M1 had.
    /// </summary>
    internal sealed class SnapshotPartBaseline
    {
        /// <summary>ModuleDeployablePart subclass — EXTENDED / RETRACTED; null for mid-travel or BROKEN.</summary>
        public bool? deployableExtended;
        /// <summary>
        /// S6: the part's ModuleDeployablePart persisted as BROKEN, so the ghost must spawn with
        /// its break subtree hidden. Deliberately a plain bool rather than a nullable: there is no
        /// "snapshot says NOT broken" opinion to carry — an intact panel is the prefab default and
        /// <see cref="deployableExtended"/> already covers its pose. Mutually exclusive with a
        /// deployableExtended value: broken is not a point on the stowed&lt;-&gt;deployed axis.
        /// </summary>
        public bool deployableBroken;
        /// <summary>
        /// The part's ModuleWheelDamage persisted <c>isDamaged = True</c>, so the ghost must spawn
        /// showing the busted wheel. A plain bool for the same reason as
        /// <see cref="deployableBroken"/>: an intact wheel is the build-time default, so there is
        /// no "not broken" opinion to carry.
        /// </summary>
        public bool wheelDamaged;
        /// <summary>ModuleWheelDeployment.stateString — Deployed / Retracted; null otherwise.</summary>
        public bool? gearDeployed;
        /// <summary>Cargo/service bay open state, resolved from the paired ModuleAnimateGeneric animTime against the prefab's closedPosition.</summary>
        public bool? cargoBayOpen;
        /// <summary>
        /// RetractableLadder.StateName (persisted by stock): Extended / Retracted; null for
        /// the mid-travel Extending / Retracting states or an unreadable value.
        /// </summary>
        public bool? ladderExtended;
        /// <summary>Standalone ModuleAnimateGeneric animTime endpoint (mid-travel → null). Only read when the part has no dedicated animate handler.</summary>
        public bool? animateGenericDeployed;
        /// <summary>
        /// On a part with several recorded deploy modules, the saved state of each one that stands
        /// at an end, by its index among the part's MODULE nodes; null on a part with one.
        /// </summary>
        public List<KeyValuePair<int, bool>> deployModuleStates;
        /// <summary>ModuleAnimationGroup.isDeployed.</summary>
        public bool? animationGroupDeployed;
        /// <summary>
        /// ModuleAeroSurface / ModuleControlSurface persisted <c>deploy</c> (airbrakes, deployed
        /// flaps), vetoed to stowed when the persisted deploy angle is below the visible
        /// threshold, the same reading the live recorder's classifier makes.
        /// </summary>
        public bool? surfaceDeployed;
        /// <summary>ModuleParachute.persistentState, verbatim and upper-cased (STOWED / ACTIVE / SEMIDEPLOYED / DEPLOYED / CUT).</summary>
        public string parachutePersistentState;
        /// <summary>
        /// RealChute <c>RealChuteModule</c>: each canopy's persisted <c>depState</c>, verbatim and
        /// upper-cased, one entry per <c>PARACHUTE</c> node in order (the canopy index); null
        /// for a canopy with no state. Null when the part carries no RealChute module.
        /// </summary>
        public List<string> realChuteCanopyStates;
        /// <summary>ModuleLight.isOn; on a kerbal the helmet lamp, <c>KerbalEVA.lampOn</c>.</summary>
        public bool? lightOn;
        /// <summary>What a kerbal wore (<see cref="KerbalHelmet"/>), read off his saved module.</summary>
        public int? kerbalHelmet;
        /// <summary>ModuleLight.isBlinking.</summary>
        public bool? lightBlinking;
        /// <summary>ModuleLight.blinkRate (only when strictly positive).</summary>
        public float? lightBlinkRate;
        /// <summary>ModuleColorChanger.animState — only read when the part carries no ModuleLight, mirroring PartStateSeeder.SeedLights.</summary>
        public bool? colorChangerOn;
        /// <summary>A covered mod module's spin flag (<see cref="ModPartModuleRow.spinField"/>): the
        /// centrifuge was turning when the snapshot was taken.</summary>
        public bool? modSpinning;
        /// <summary>A covered mod module's saved clip levels (<see cref="ModClipRow.levelField"/>), as
        /// (slot, saved number): the number that means the clip's end is the part prefab's. Null for none.</summary>
        public List<KeyValuePair<int, float>> modClipNumbers;
        /// <summary>The saved targets of the covered modules' poses (<see cref="ModPartModuleRow.poses"/>), as
        /// (ordinal, target), rests included. Null for none.</summary>
        public List<KeyValuePair<int, float>> modPoseTargets;
        /// <summary>The numbered lamps saved lit (<see cref="ModPartLamps"/>), as (number, LightOn value). A
        /// saved part does not say which of them is its stock lamp, so that one may be listed too: the
        /// ghost and the live part know their own numbers. Null for none.</summary>
        public List<KeyValuePair<int, float>> modLamps;
        /// <summary>Per-servo poses in robotic-ordinal order. Null when the part carries no readable robotic pose.</summary>
        public List<SnapshotRoboticPose> roboticPoses;

        internal bool HasAnyBaseline =>
            deployableExtended.HasValue
            || deployableBroken
            || wheelDamaged
            || gearDeployed.HasValue
            || ladderExtended.HasValue
            || cargoBayOpen.HasValue
            || animateGenericDeployed.HasValue
            || (deployModuleStates != null && deployModuleStates.Count > 0)
            || animationGroupDeployed.HasValue
            || surfaceDeployed.HasValue
            || !string.IsNullOrEmpty(parachutePersistentState)
            || (realChuteCanopyStates != null && realChuteCanopyStates.Count > 0)
            || lightOn.HasValue
            || kerbalHelmet.HasValue
            || lightBlinking.HasValue
            || lightBlinkRate.HasValue
            || colorChangerOn.HasValue
            || modSpinning.HasValue
            || (modClipNumbers != null && modClipNumbers.Count > 0)
            || (modPoseTargets != null && modPoseTargets.Count > 0)
            || (modLamps != null && modLamps.Count > 0)
            || (roboticPoses != null && roboticPoses.Count > 0);
    }

    /// <summary>
    /// One servo's snapshot pose. <paramref name="ordinal"/> is the per-part ROBOTIC
    /// ordinal (only robotic-classified modules counted), which is the same key the
    /// recorder stamps on robotic PartEvents (<c>FlightRecorder.CacheRoboticModules</c>)
    /// and the builder assigns to <c>RoboticGhostInfo.moduleIndex</c>
    /// (<c>TryBuildRoboticInfos</c>). <paramref name="moduleName"/> is carried so the
    /// application site can verify both sides agree at that ordinal and degrade to
    /// no-baseline on a mod-set drift instead of posing the wrong servo.
    /// </summary>
    internal struct SnapshotRoboticPose
    {
        public int ordinal;
        public string moduleName;
        public float value;
    }

    // The snapshot reader: what a part's ghost spawns as, read out of its snapshot PART node. It
    // lives with the recorder because two sides read it: the ghost builder poses the spawned ghost
    // from it (through its GhostVisualBuilder forwarders), and a promotion compares it with the
    // live part (BuildShownStates), so the two cannot drift.
    internal static partial class PartStateSeeder
    {
        /// <summary>
        /// Parses the persisted module state of one snapshot PART node into a
        /// <see cref="SnapshotPartBaseline"/>. Pure method — ConfigNode in, POCO out, no
        /// Unity access, directly testable (mirrors the
        /// <see cref="GhostVisualBuilder.TryParseCompoundPartData"/> pattern).
        ///
        /// Returns null when the node carries nothing readable, so the caller's
        /// dictionary only holds informative entries.
        ///
        /// <paramref name="cargoBayClosedPosition"/> and
        /// <paramref name="cargoDeployModuleIndex"/> come from the part PREFAB
        /// (<c>ModuleCargoBay.closedPosition</c> / <c>DeployModuleIndex</c>) because the
        /// animTime→open/closed mapping is per-part config, not snapshot data. Passing no
        /// closedPosition means "this part has no cargo bay", which is also what routes
        /// its ModuleAnimateGeneric to the standalone family.
        ///
        /// <paramref name="cargoAllowDeployLimit"/> / <paramref name="cargoRevClampPercent"/>
        /// are the prefab's paired <c>ModuleAnimateGeneric</c> config flags (not persisted);
        /// with the snapshot's own <c>deployPercent</c> they give a deploy-limited bay's open
        /// stop, the same stop the ghost's open pose is sampled at
        /// (<see cref="ResolveSnapshotCargoBayDeployLimitStop"/>), so a bay recorded open at
        /// its limit spawns open and posed at that limit.
        ///
        /// <paramref name="modPosesInStockPlace"/> (<see cref="ModPartModulePoll.PosesInStockPlace"/>,
        /// from the prefab too): the part's cargo bay or deployable moves nothing and a covered mod
        /// module poses it, so their saved state is no opinion and the mod module's is.
        ///
        /// <paramref name="animateGenericStop"/> (<see cref="AnimateGenericStops"/>, from the prefab
        /// too): the deploy-limit stop of a standalone <c>ModuleAnimateGeneric</c>, by its MODULE index
        /// and saved node; null on a part with no limited one.
        /// </summary>
        internal static SnapshotPartBaseline TryParseSnapshotPartBaseline(
            ConfigNode partNode,
            float? cargoBayClosedPosition = null,
            int cargoDeployModuleIndex = -1,
            bool cargoAllowDeployLimit = false,
            bool cargoRevClampPercent = false,
            bool modPosesInStockPlace = false,
            Func<int, ConfigNode, float?> animateGenericStop = null)
        {
            if (partNode == null)
                return null;

            ConfigNode[] modules = partNode.GetNodes("MODULE");
            if (modules == null || modules.Length == 0)
                return null;

            var baseline = new SnapshotPartBaseline();
            bool hasModuleLight = false;
            bool hasHandlerBesideBay = false;
            ConfigNode firstAnimateGeneric = null;
            ConfigNode cargoPairedAnimateGeneric = null;
            int roboticOrdinal = 0;
            // The ghost builder gives a part ONE DeployableGhostInfo, and an aero / control
            // surface gets it only when no deployable panel, gear, ladder, cargo bay or
            // animation group took it first (and the aero surface before the control surface),
            // so the surface opinion is kept only when it will pose the surface's own info.
            bool? aeroSurfaceDeployed = null;
            List<KeyValuePair<int, bool>> surfaceStates = null;
            bool? controlSurfaceDeployed = null;
            bool hasEarlierDeployableFamily = cargoBayClosedPosition.HasValue;
            int surfaces = 0;
            int firstDeployable = -1;
            List<KeyValuePair<int, bool>> furtherDeployables = null;

            for (int i = 0; i < modules.Length; i++)
            {
                ConfigNode module = modules[i];
                if (module == null) continue;
                string moduleName = module.GetValue("name");
                if (string.IsNullOrEmpty(moduleName)) continue;

                // --- Robotics: the ordinal advances for EVERY robotic-classified module,
                //     including the wheel families whose poses we deliberately do not read
                //     (continuous-motion, no meaningful persisted pose scalar). Skipping
                //     them silently would shift every later servo's ordinal off the
                //     recorder's numbering. ---
                if (FlightRecorder.IsRoboticModuleName(moduleName))
                {
                    int ordinal = roboticOrdinal;
                    roboticOrdinal++;
                    if (TryParseSnapshotRoboticPose(module, moduleName,
                            partNode.GetValue("name"), partNode.GetValue("persistentId"), ordinal,
                            out float pose))
                    {
                        if (baseline.roboticPoses == null)
                            baseline.roboticPoses = new List<SnapshotRoboticPose>();
                        baseline.roboticPoses.Add(new SnapshotRoboticPose
                        {
                            ordinal = ordinal,
                            moduleName = moduleName,
                            value = pose,
                        });
                    }
                    continue;
                }

                if (IsAnimateGenericName(moduleName))
                {
                    if (firstAnimateGeneric == null)
                        firstAnimateGeneric = module;
                    if (i == cargoDeployModuleIndex)
                        cargoPairedAnimateGeneric = module;
                    continue;
                }

                switch (moduleName)
                {
                    case "ModuleWheelDeployment":
                        hasHandlerBesideBay = true;
                        hasEarlierDeployableFamily = true;
                        if (!baseline.gearDeployed.HasValue)
                        {
                            FlightRecorder.ClassifyGearState(
                                module.GetValue("stateString"),
                                out bool gearDeployed, out bool gearRetracted);
                            if (gearDeployed || gearRetracted)
                                baseline.gearDeployed = gearDeployed;
                        }
                        continue;
                    case "ModuleWheelDamage":
                        if (TryParseSnapshotBool(module.GetValue("isDamaged"), out bool wheelDamaged)
                            && wheelDamaged)
                            baseline.wheelDamaged = true;
                        continue;
                    case KspWheelModule.BaseModuleName:
                        if (KspWheelModule.IsBrokenState(module.GetValue(KspWheelModule.StateField)))
                            baseline.wheelDamaged = true;
                        continue;
                    case "ModuleParachute":
                    case ParachuteProtoModuleRead.ParafoilModuleName:
                        if (string.IsNullOrEmpty(baseline.parachutePersistentState))
                        {
                            string chuteState = module.GetValue("persistentState");
                            if (!string.IsNullOrEmpty(chuteState))
                                baseline.parachutePersistentState =
                                    chuteState.Trim().ToUpperInvariant();
                        }
                        continue;
                    case ParachuteProtoModuleRead.RealChuteModuleName:
                        if (baseline.realChuteCanopyStates == null)
                            baseline.realChuteCanopyStates = ReadSnapshotRealChuteCanopyStates(module);
                        continue;
                    case FerramChuteRead.ModuleName:
                        if (baseline.realChuteCanopyStates == null)
                            baseline.realChuteCanopyStates = ReadSnapshotRealChuteCanopyStates(
                                FerramChuteRead.BuildSavedNode(module, null));
                        continue;
                    case ModPartModuleTable.StockLightModuleName:
                    case ModPartModuleTable.EvaLightModuleName:
                        hasModuleLight = true;
                        if (!baseline.lightOn.HasValue
                            && TryParseSnapshotBool(module.GetValue("isOn"), out bool isOn))
                            baseline.lightOn = isOn;
                        if (!baseline.lightBlinking.HasValue
                            && TryParseSnapshotBool(module.GetValue("isBlinking"), out bool isBlinking))
                            baseline.lightBlinking = isBlinking;
                        if (!baseline.lightBlinkRate.HasValue
                            && TryParseSnapshotFloat(module.GetValue("blinkRate"), out float blinkRate)
                            && blinkRate > 0f)
                            baseline.lightBlinkRate = blinkRate;
                        continue;
                    case "KerbalEVA":
                        if (TryParseSnapshotBool(module.GetValue("lampOn"), out bool lampOn))
                            baseline.lightOn = lampOn;
                        baseline.kerbalHelmet = KerbalHelmet.FromSaved(module);
                        continue;
                    case "ModuleColorChanger":
                        if (!baseline.colorChangerOn.HasValue
                            && TryParseSnapshotBool(module.GetValue("animState"), out bool ccOn))
                            baseline.colorChangerOn = ccOn;
                        continue;
                    case "ModuleAnimationGroup":
                        hasHandlerBesideBay = true;
                        hasEarlierDeployableFamily = true;
                        if (!baseline.animationGroupDeployed.HasValue
                            && TryParseSnapshotBool(module.GetValue("isDeployed"), out bool agDeployed))
                            baseline.animationGroupDeployed = agDeployed;
                        continue;
                    // The dedicated-handler families whose own baselines are deferred
                    // (see the audit's dead-probe / unverified-key lists) still have to
                    // suppress the standalone ModuleAnimateGeneric read, exactly as
                    // FlightRecorder.HasDedicatedAnimateHandler does on the live side.
                    case "RetractableLadder":
                        hasHandlerBesideBay = true;
                        hasEarlierDeployableFamily = true;
                        if (!baseline.ladderExtended.HasValue
                            && FlightRecorder.TryClassifyRetractableLadderStateName(
                                module.GetValue("StateName"), out bool ladderDeployed, out bool ladderRetracted))
                            baseline.ladderExtended = ladderDeployed && !ladderRetracted;
                        continue;
                    case "ModuleAeroSurface":
                        surfaces++;
                        AddSnapshotSurfaceState(ref surfaceStates, i, module);
                        if (!aeroSurfaceDeployed.HasValue
                            && TryClassifySnapshotSurfaceDeploy(module, out bool aeroDeployed))
                            aeroSurfaceDeployed = aeroDeployed;
                        continue;
                    case "ModuleControlSurface":
                        surfaces++;
                        AddSnapshotSurfaceState(ref surfaceStates, i, module);
                        if (!controlSurfaceDeployed.HasValue
                            && TryClassifySnapshotSurfaceDeploy(module, out bool controlDeployed))
                            controlSurfaceDeployed = controlDeployed;
                        continue;
                    case "ModuleRobotArmScanner":
                        hasHandlerBesideBay = true;
                        continue;
                    // ModuleAnimateHeat drives only its own heat clip and is not in
                    // HasDedicatedAnimateHandler either, so a thrust reverser beside it keeps
                    // its standalone read.
                    case "ModuleAnimateHeat":
                        continue;
                }

                // ModuleDeployablePart is abstract: the persisted node names are the
                // concrete subclasses (ModuleDeployableSolarPanel / Antenna / Radiator,
                // plus any mod subclass). Match on the KEY rather than the class name so
                // a differently-named subclass still resolves. A covered mod module that saves the
                // same key is read by its own row, but a row for poses alone reads another field.
                if (ModPartModuleTable.CoversMoreThanPoses(moduleName)) continue;
                if (firstDeployable < 0)
                {
                    string deployState = module.GetValue("deployState");
                    if (!string.IsNullOrEmpty(deployState))
                    {
                        firstDeployable = i;
                        hasHandlerBesideBay = true;
                        hasEarlierDeployableFamily = true;
                        string trimmed = deployState.Trim();
                        if (string.Equals(trimmed, "EXTENDED", System.StringComparison.OrdinalIgnoreCase))
                            baseline.deployableExtended = true;
                        else if (string.Equals(trimmed, "RETRACTED", System.StringComparison.OrdinalIgnoreCase))
                            baseline.deployableExtended = false;
                        else if (string.Equals(trimmed, "BROKEN", System.StringComparison.OrdinalIgnoreCase))
                        {
                            // S6 fills the slot this comment used to defer. A ghost spawning from
                            // a snapshot whose panel was already broken must spawn with the break
                            // subtree HIDDEN — the prefab pose is intact, and before P8 nothing
                            // corrected it, so a station recorded after losing a panel replayed
                            // with the panel back.
                            //
                            // deployableExtended is deliberately left with NO value: broken is not
                            // a point on the stowed<->deployed axis, and giving it one would make
                            // the resolver pose the panel (folded or open) as well as hiding it.
                            baseline.deployableBroken = true;
                        }
                        // EXTENDING / RETRACTING remain mid-travel: no opinion, prefab stow stands.
                    }
                }
                else if (module.GetValue("deployState") is string furtherState)
                {
                    bool extended = string.Equals(furtherState.Trim(), "EXTENDED", StringComparison.OrdinalIgnoreCase);
                    if (!extended && !string.Equals(furtherState.Trim(), "RETRACTED", StringComparison.OrdinalIgnoreCase)) continue;
                    if (furtherDeployables == null) furtherDeployables = new List<KeyValuePair<int, bool>>();
                    furtherDeployables.Add(new KeyValuePair<int, bool>(i, extended));
                }
            }

            bool hasDedicatedAnimateHandler = hasHandlerBesideBay || cargoBayClosedPosition.HasValue;
            if (!hasEarlierDeployableFamily)
                baseline.surfaceDeployed = aeroSurfaceDeployed ?? controlSurfaceDeployed;

            // Cargo/service bay: the paired animation's animTime resolves open/closed
            // against the prefab's closedPosition (which end of the animation is "shut"
            // is per-part config).
            if (cargoBayClosedPosition.HasValue)
            {
                ConfigNode cargoAnim = cargoPairedAnimateGeneric ?? firstAnimateGeneric;
                if (cargoAnim != null
                    && TryParseSnapshotFloat(cargoAnim.GetValue("animTime"), out float cargoAnimTime))
                {
                    float? limitStop = ResolveSnapshotCargoBayDeployLimitStop(
                        cargoAnim, cargoAllowDeployLimit, cargoRevClampPercent,
                        cargoBayClosedPosition.Value);
                    FlightRecorder.ClassifyCargoBayState(
                        cargoAnimTime, cargoBayClosedPosition.Value, limitStop,
                        out bool isOpen, out bool isClosed);
                    if (isOpen || isClosed)
                        baseline.cargoBayOpen = isOpen;
                }
            }
            else if (!hasDedicatedAnimateHandler && firstAnimateGeneric != null
                && TryParseSnapshotFloat(firstAnimateGeneric.GetValue("animTime"), out float animTime))
            {
                FlightRecorder.ClassifyAnimateGenericTime(animTime,
                    animateGenericStop?.Invoke(Array.IndexOf(modules, firstAnimateGeneric), firstAnimateGeneric),
                    out bool agExtended, out bool agRetracted);
                if (agExtended || agRetracted)
                    baseline.animateGenericDeployed = agExtended;
            }
            if (!hasDedicatedAnimateHandler)
                ReadSnapshotAnimateGenericModules(modules, baseline, animateGenericStop, surfaces);
            else if (!hasHandlerBesideBay && cargoDeployModuleIndex >= 0 && cargoDeployModuleIndex < modules.Length
                && IsSavedAnimateGeneric(modules[cargoDeployModuleIndex]))
                // The part's animations beside the one its bay names
                // (FlightRecorder.SkipsStandaloneAnimateGeneric).
                ReadSnapshotAnimateGenericModules(modules, baseline, animateGenericStop, surfaces, cargoDeployModuleIndex);

            // Mirror PartStateSeeder.SeedLights: a ColorChanger only stands in for a
            // cabin light on parts that carry no ModuleLight, so the two never
            // double-count the same lamp.
            if (hasModuleLight)
                baseline.colorChangerOn = null;

            if (modPosesInStockPlace)
            {
                baseline.deployableExtended = null;
                baseline.cargoBayOpen = null;
            }
            ReadSnapshotModPartModules(
                partNode, modules, (hasDedicatedAnimateHandler || surfaces > 0) && !modPosesInStockPlace,
                !hasDedicatedAnimateHandler,
                baseline);
            ReadSnapshotEngineModeClip(modules, baseline);
            // Surfaces beside the part's own animations, or several of them: each starts where its own
            // module was saved.
            if (surfaceStates != null && baseline.deployModuleStates != null)
            {
                baseline.deployModuleStates.AddRange(surfaceStates);
                baseline.deployModuleStates.Sort((a, b) => a.Key.CompareTo(b.Key));
            }
            else if (!hasEarlierDeployableFamily && baseline.deployModuleStates == null && surfaceStates?.Count > 1)
                baseline.deployModuleStates = surfaceStates;
            // Several deployables on one part: the first under module 0, the index its events carry.
            if (furtherDeployables != null && baseline.deployModuleStates == null && !modPosesInStockPlace)
            {
                if (baseline.deployableExtended.HasValue)
                    furtherDeployables.Insert(0, new KeyValuePair<int, bool>(0, baseline.deployableExtended.Value));
                baseline.deployModuleStates = furtherDeployables;
            }

            return baseline.HasAnyBaseline ? baseline : null;
        }

        private static void AddSnapshotSurfaceState(
            ref List<KeyValuePair<int, bool>> states, int moduleIndex, ConfigNode module)
        {
            if (!TryClassifySnapshotSurfaceDeploy(module, out bool deployed)) return;
            if (states == null) states = new List<KeyValuePair<int, bool>>();
            states.Add(new KeyValuePair<int, bool>(moduleIndex, deployed));
        }

        /// <summary>
        /// Every saved ModuleAnimateGeneric of a part that has several, or one beside
        /// <paramref name="surfaces"/> control surfaces or airbrakes. A subclass is saved under
        /// its own name and is known by the keys the base class persists. The one a cargo bay names
        /// (<paramref name="bayModuleIndex"/>) is left to the bay.
        /// </summary>
        private static void ReadSnapshotAnimateGenericModules(
            ConfigNode[] modules, SnapshotPartBaseline baseline, Func<int, ConfigNode, float?> stop,
            int surfaces, int bayModuleIndex = -1)
        {
            int count = 0;
            for (int i = 0; i < modules.Length; i++)
                if (IsSavedAnimateGeneric(modules[i])) count++;
            if (count == 0 || (count == 1 && (surfaces == 0 || bayModuleIndex >= 0))) return;
            baseline.deployModuleStates = new List<KeyValuePair<int, bool>>(count);
            for (int i = 0; i < modules.Length; i++)
            {
                if (i == bayModuleIndex || !IsSavedAnimateGeneric(modules[i])
                    || !TryParseSnapshotFloat(modules[i].GetValue("animTime"), out float animTime)) continue;
                FlightRecorder.ClassifyAnimateGenericTime(
                    animTime, stop?.Invoke(i, modules[i]), out bool extended, out bool retracted);
                if (extended || retracted)
                    baseline.deployModuleStates.Add(new KeyValuePair<int, bool>(i, extended));
            }
        }

        private const string AnimateGenericName = "ModuleAnimateGeneric";
        /// <summary>StagedAnimation's subclass (Modular Launch Pads): the same clip, the same saved keys, only
        /// its button can be hidden.</summary>
        internal const string AnimateGenericExtraName = "ModuleAnimateGenericExtra";

        /// <summary>The classes that only add sounds, buttons or mass to stock's module. The last three are
        /// Wild Blue's (DSEV 3.35.2, Airships 2.22.0, Buffalo 2 1.12.1).</summary>
        private static readonly HashSet<string> AnimateGenericNames = new HashSet<string>(StringComparer.Ordinal)
        {
            AnimateGenericName, AnimateGenericExtraName,
            "WBIModuleDSEVAnimated", "ModuleAnimateGenericSFX", "WBIModuleAnimateGenericExtended",
        };

        /// <summary>Pure: whether a module of this cfg name works and saves as stock's ModuleAnimateGeneric.</summary>
        internal static bool IsAnimateGenericName(string moduleName)
            => moduleName != null && AnimateGenericNames.Contains(moduleName);

        private static bool IsSavedAnimateGeneric(ConfigNode module)
            => module != null && (IsAnimateGenericName(module.GetValue("name"))
                || (module.HasValue("animTime") && module.HasValue("animSwitch")));

        /// <summary>
        /// The covered mod modules of a snapshot PART node (<see cref="ModPartModuleTable"/>), read
        /// into the baseline of the family each one records as: a deploy module stands for the part
        /// before a standalone ModuleAnimateGeneric, a light module stands where the colour changer does.
        /// </summary>
        private static void ReadSnapshotModPartModules(
            ConfigNode partNode, ConfigNode[] modules, bool stockDeployFamily, bool readsGenerics,
            SnapshotPartBaseline baseline)
        {
            string partName = partNode.GetValue("name");
            if (!HasTableModule(modules, partName)) return;
            List<string> names = SnapshotModuleNames(modules);
            bool deploys = false;
            for (int i = 0; i < modules.Length; i++)
            {
                ModPartModuleRow[] rows = ModPartModuleTable.RowsOf(names[i]);
                for (int r = 0; r < rows.Length; r++)
                    if (ModPartModuleTable.TryGetOwningRow(
                        names, i, rows[r].family, stockDeployFamily, out ModPartModuleRow row))
                    {
                        ReadSnapshotModPartModule(modules[i], row, baseline, ref deploys);
                        if (row.family == ModPartStateFamily.Level) ReadSnapshotFillLevels(partNode, row, baseline);
                        ReadSnapshotModPoses(modules[i], row, ModPartPoses.FirstOrdinal(names, i), baseline);
                        if (row.family == ModPartStateFamily.Lamp && row.IsLampOf(partName)
                            && row.ReadSaved(modules[i]) == ModPartStateRead.On)
                        {
                            if (baseline.modLamps == null) baseline.modLamps = new List<KeyValuePair<int, float>>();
                            baseline.modLamps.Add(new KeyValuePair<int, float>(ModPartLamps.Number(i),
                                ModPartLamps.Value(row, modules[i].GetValue(row.stateField))));
                        }
                        // Modules that share the clip and disagree do not say where it stands: no
                        // opinion, and the recording's start seed, read live, decides.
                        if (row.startMarked && !row.ownClip && !SharersAgree(modules, names, i, row))
                            baseline.animateGenericDeployed = null;
                    }
            }
            if (deploys) baseline.deployModuleStates = ReadSnapshotDeployStates(modules, names, readsGenerics);
        }

        /// <summary>
        /// The saved state of every deploy module of a part with a covered one, by module index; null
        /// for fewer than two. A saved part names no clips, so modules that may play one clip are all
        /// listed, and the ghost reads only those it built a clip for.
        /// </summary>
        private static List<KeyValuePair<int, bool>> ReadSnapshotDeployStates(
            ConfigNode[] modules, List<string> names, bool readsGenerics)
        {
            int count = 0;
            var states = new List<KeyValuePair<int, bool>>();
            for (int i = 0; i < modules.Length; i++)
            {
                bool on, off = false;
                if (ModPartModuleTable.TryGetRow(names[i], ModPartStateFamily.Deploy, out ModPartModuleRow row))
                {
                    ModPartStateRead read = row.ReadSaved(modules[i]);
                    on = read == ModPartStateRead.On;
                    off = read == ModPartStateRead.Off;
                }
                else if (readsGenerics && IsSavedAnimateGeneric(modules[i])
                    && TryParseSnapshotFloat(modules[i].GetValue("animTime"), out float animTime))
                    FlightRecorder.ClassifyLadderState(animTime, out on, out off);
                else continue;
                count++;
                if (on || off) states.Add(new KeyValuePair<int, bool>(i, on));
            }
            return count < 2 ? null : states;
        }

        private static bool SharersAgree(
            ConfigNode[] modules, List<string> names, int owner, ModPartModuleRow row)
        {
            ModPartStateRead state = row.ReadSaved(modules[owner]);
            for (int i = owner + 1; i < modules.Length; i++)
                if (ModPartModuleTable.SharesDeployClip(names[i]) && row.ReadSaved(modules[i]) != state)
                    return false;
            return true;
        }

        private static void ReadSnapshotModPartModule(
            ConfigNode module, ModPartModuleRow row, SnapshotPartBaseline baseline,
            ref bool deploys)
        {
            ModPartStateRead read = row.ReadSaved(module);
            bool? state = read == ModPartStateRead.On ? true
                : read == ModPartStateRead.Off ? false : (bool?)null;
            if (row.family == ModPartStateFamily.Light)
                baseline.colorChangerOn = state;
            if (row.family == ModPartStateFamily.Spin)
                baseline.modSpinning = state;
            if (row.family != ModPartStateFamily.Deploy) return;

            // The first one stands for the part; with a second, each is also kept by its index.
            if (!deploys) baseline.animateGenericDeployed = state;
            deploys = true;
            if (row.brokenField != null && row.ReadsBroken(module.GetValue(row.brokenField)) == true)
                baseline.deployableBroken = true;
            string spinField = row.savedSpinField ?? row.spinField;
            if (spinField != null && !baseline.modSpinning.HasValue
                && TryParseSnapshotBool(module.GetValue(spinField), out bool spinning))
                baseline.modSpinning = spinning;
            for (int c = 0; row.clips != null && c < row.clips.Length; c++)
            {
                if (row.clips[c].levelField == null
                    || !TryParseSnapshotFloat(module.GetValue(row.clips[c].levelField), out float number)) continue;
                if (baseline.modClipNumbers == null) baseline.modClipNumbers = new List<KeyValuePair<int, float>>();
                baseline.modClipNumbers.Add(new KeyValuePair<int, float>(c, number - row.clips[c].levelStart));
            }
        }

        /// <summary>A clip that follows the tank stands where the saved RESOURCE nodes say.</summary>
        private static void ReadSnapshotFillLevels(ConfigNode partNode, ModPartModuleRow row, SnapshotPartBaseline baseline)
        {
            double amount = 0.0, most = 0.0;
            foreach (ConfigNode resource in partNode.GetNodes("RESOURCE"))
            {
                if (!TryParseSnapshotFloat(resource.GetValue("amount"), out float held)
                    || !TryParseSnapshotFloat(resource.GetValue("maxAmount"), out float max)) continue;
                amount += held;
                most += max;
            }
            float? level = ModPartModulePoll.FillLevel(amount, most);
            for (int c = 0; level.HasValue && c < row.clips.Length; c++)
            {
                if (!row.clips[c].fillLevel) continue;
                if (baseline.modClipNumbers == null) baseline.modClipNumbers = new List<KeyValuePair<int, float>>();
                baseline.modClipNumbers.Add(new KeyValuePair<int, float>(c, level.Value));
            }
        }

        private static void ReadSnapshotModPoses(
            ConfigNode module, ModPartModuleRow row, int firstOrdinal, SnapshotPartBaseline baseline)
        {
            for (int i = 0; row.poses != null && i < row.poses.Length; i++)
            {
                float? target = ModPartPoses.ReadSaved(row.poses[i], module);
                if (!target.HasValue) continue;
                if (baseline.modPoseTargets == null) baseline.modPoseTargets = new List<KeyValuePair<int, float>>();
                baseline.modPoseTargets.Add(new KeyValuePair<int, float>(firstOrdinal + i, target.Value));
            }
        }

        /// <summary>
        /// A mode clip (<see cref="ModPartModuleTable.MultiStateEngineModuleName"/>) saves nothing,
        /// but stock's <c>MultiModeEngine</c> saves <c>runningPrimary</c>: False is the clip's far end.
        /// </summary>
        private static void ReadSnapshotEngineModeClip(ConfigNode[] modules, SnapshotPartBaseline baseline)
        {
            if (baseline.animateGenericDeployed.HasValue) return;
            bool modeClip = false, second = false;
            for (int i = 0; i < modules.Length; i++)
            {
                string name = modules[i]?.GetValue("name");
                if (name == ModPartModuleTable.MultiStateEngineModuleName) modeClip = true;
                else if (name == "MultiModeEngine")
                    second = TryParseSnapshotBool(modules[i].GetValue("runningPrimary"), out bool primary) && !primary;
            }
            if (modeClip && second) baseline.animateGenericDeployed = true;
        }

        private static bool HasTableModule(ConfigNode[] modules, string partName = null)
        {
            for (int i = 0; i < modules.Length; i++)
                if (ModPartModuleTable.Covers(modules[i]?.GetValue("name"), partName)) return true;
            return false;
        }

        private static List<string> SnapshotModuleNames(ConfigNode[] modules)
        {
            var names = new List<string>(modules.Length);
            for (int i = 0; i < modules.Length; i++)
                names.Add(modules[i]?.GetValue("name") ?? string.Empty);
            return names;
        }

        /// <summary>
        /// Pure: the saved state of the covered module of <paramref name="family"/> on a snapshot
        /// PART node; Unreadable when the part has none.
        /// </summary>
        internal static ModPartStateRead ReadSavedModPartState(
            ConfigNode partNode, ModPartStateFamily family, bool stockDeployFamily)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            if (modules == null || !HasTableModule(modules)) return ModPartStateRead.Unreadable;
            List<string> names = SnapshotModuleNames(modules);
            for (int i = 0; i < modules.Length; i++)
                if (ModPartModuleTable.TryGetOwningRow(names, i, family, stockDeployFamily, out ModPartModuleRow row))
                    return row.ReadSaved(modules[i]);
            return ModPartStateRead.Unreadable;
        }

        /// <summary>
        /// The snapshot MODULE node holding a cargo bay's paired animation: the node at the
        /// prefab's <c>DeployModuleIndex</c> when it is a <c>ModuleAnimateGeneric</c>, else the
        /// first <c>ModuleAnimateGeneric</c> on the part. The same pick
        /// <see cref="TryParseSnapshotPartBaseline"/> makes, so the baseline's open/closed read
        /// and the ghost's open-pose sample read one node. Pure.
        /// </summary>
        internal static ConfigNode FindSnapshotCargoAnimateGenericNode(
            ConfigNode partNode, int deployModuleIndex)
        {
            if (partNode == null)
                return null;
            ConfigNode[] modules = partNode.GetNodes("MODULE");
            if (modules == null)
                return null;
            ConfigNode first = null;
            for (int i = 0; i < modules.Length; i++)
            {
                ConfigNode module = modules[i];
                if (module == null) continue;
                if (!IsAnimateGenericName(module.GetValue("name"))) continue;
                if (i == deployModuleIndex)
                    return module;
                if (first == null)
                    first = module;
            }
            return first;
        }

        /// <summary>
        /// A deploy-limited bay's open stop from its snapshot MODULE node: the persisted
        /// <c>deployPercent</c> (stock default 100 when absent) with the prefab's config-only
        /// <c>allowDeployLimit</c> / <c>revClampPercent</c>, through the same
        /// <see cref="FlightRecorder.ResolveCargoBayDeployLimitStop(bool, float, bool, float)"/>
        /// the recorder classifies with. Null means "no limit: the ordinary open end". Pure.
        /// </summary>
        internal static float? ResolveSnapshotCargoBayDeployLimitStop(
            ConfigNode cargoAnimNode, bool allowDeployLimit, bool revClampPercent,
            float closedPosition)
        {
            if (cargoAnimNode == null || !allowDeployLimit)
                return null;
            if (!TryParseSnapshotFloat(cargoAnimNode.GetValue("deployPercent"), out float deployPercent))
                return null;
            return FlightRecorder.ResolveCargoBayDeployLimitStop(
                allowDeployLimit, deployPercent, revClampPercent, closedPosition);
        }

        /// <summary>
        /// The deploy-limit stops of a part's standalone <c>ModuleAnimateGeneric</c> modules, asked by
        /// MODULE index and saved node: the persisted <c>deployPercent</c> with the config-only flags of
        /// <paramref name="part"/>'s own module. Null when no module of the part has a limit.
        /// </summary>
        internal static Func<int, ConfigNode, float?> AnimateGenericStops(Part part)
        {
            if (part == null || part.Modules == null) return null;
            bool limited = false;
            for (int i = 0; i < part.Modules.Count && !limited; i++)
                limited = part.Modules[i] is ModuleAnimateGeneric g && g.allowDeployLimit;
            if (!limited) return null;
            return (index, saved) =>
                index >= 0 && index < part.Modules.Count && part.Modules[index] is ModuleAnimateGeneric g
                    ? ResolveSnapshotAnimateGenericStop(saved, g.allowDeployLimit, g.revClampPercent, g.revClampSpeed)
                    : null;
        }

        /// <summary>Pure half of <see cref="AnimateGenericStops"/>, for one saved module.</summary>
        internal static float? ResolveSnapshotAnimateGenericStop(
            ConfigNode saved, bool allowDeployLimit, bool revClampPercent, bool revClampSpeed)
            => saved != null && TryParseSnapshotFloat(saved.GetValue("deployPercent"), out float deployPercent)
                ? FlightRecorder.ResolveAnimateGenericDeployLimitStop(
                    allowDeployLimit, deployPercent, revClampPercent, revClampSpeed)
                : null;

        /// <summary>
        /// The two animation times a cargo bay's ghost poses are sampled at: stowed at the
        /// closed end, deployed at the open end - or, for a deploy-limited bay, at its limit
        /// stop, so the ghost's "open" pose is where the real doors stopped. False for a
        /// non-standard <paramref name="closedPosition"/> (modded part: no sample). Pure.
        /// </summary>
        internal static bool TryResolveCargoBaySampleTimes(
            float closedPosition, float? deployLimitStop,
            out float closedTime, out float openTime)
        {
            if (closedPosition > 0.9f)
            {
                closedTime = 1f;
                openTime = 0f;
            }
            else if (closedPosition < 0.1f)
            {
                closedTime = 0f;
                openTime = 1f;
            }
            else
            {
                closedTime = 0f;
                openTime = 0f;
                return false;
            }
            if (deployLimitStop.HasValue)
                openTime = deployLimitStop.Value;
            return true;
        }

        /// <summary>
        /// The SNAPSHOT-side robotic pose key, per family. Deliberately NOT
        /// <see cref="FlightRecorder.ResolveRoboticFieldPlan"/>: that is the LIVE probe
        /// plan, which reads a running <c>PartModule</c> through <c>module.Fields</c> and
        /// so can see every <c>[KSPField]</c>. A snapshot MODULE node carries only the
        /// <c>isPersistant = true</c> subset, and for all three posed families the live
        /// plan's primary key is NOT in it — so reusing the live plan silently fell through
        /// to whatever persisted key happened to sit further down the list, which is a
        /// SETTING rather than a pose.
        ///
        /// Verified by decompiling Assembly-CSharp (KSP 1.12.5,
        /// <c>Expansions.Serenity.*</c>) and against the stock Breaking Ground craft files:
        /// <list type="bullet">
        /// <item><description>Hinge / rotation servo — <c>currentAngle</c> is a plain
        /// <c>[KSPField]</c> (NOT persisted); <c>targetAngle</c> is
        /// <c>[KSPAxisField(isPersistant = true)]</c> and <c>KSPAxisField : KSPField</c>, so
        /// it does persist. Val-Thopter.craft's hinge node carries
        /// <c>targetAngle = -45</c> and no <c>currentAngle</c>. Both are degrees from the
        /// servo's zero, which is the unit <c>ApplyRoboticPose</c> wants.</description></item>
        /// <item><description>Piston — the live plan is
        /// <c>currentPosition / position / targetPosition / traverseVelocity</c> and
        /// <c>ModuleRoboticServoPiston</c> declares NONE of the first three publicly
        /// (its fields are <c>currentExtension</c>, non-persisted, and <c>targetExtension</c>,
        /// persisted; <c>targetPosition</c> exists but is a private non-KSPField). The only
        /// persisted plan key was <c>traverseVelocity</c> — a SPEED in m/s, default 1 — so
        /// every piston posed to ~1 m. <c>targetExtension</c> is metres of extension
        /// (<c>targetPosition = targetExtension</c>, and <c>currentExtension</c> is measured
        /// along the same axis), which is what the Linear applier wants.</description></item>
        /// <item><description>Rotor — NO KEY. <c>currentRPM</c> is non-persisted;
        /// <c>rpmLimit</c> is persisted with a 230 default, and every stock Breaking Ground
        /// helicopter craft ships it at 460. Reading it made every rotor ghost spin at its
        /// LIMIT from spawn and re-arm on every loop cycle, parked or not. No persisted key
        /// reflects actual spin (<c>servoMotorIsEngaged</c> says the motor is switched on,
        /// not that the rotor is turning; brakes, resource starvation and a zero motor limit
        /// all park an engaged rotor), so rotors get no baseline at all — which is exactly
        /// the pre-M1 behaviour and far better than a confident wrong spin.</description></item>
        /// </list>
        ///
        /// NOTE for whoever reads the piston case and reaches for the live plan: the live
        /// piston probe lands on <c>traverseVelocity</c> too, for the same
        /// name-mismatch reason. That is a separate recorder-side defect, out of scope here;
        /// this method fixes only what the ghost SPAWNS at.
        /// </summary>
        internal static bool TryResolveSnapshotRoboticPoseKey(
            string moduleName, out string persistedKey)
        {
            persistedKey = null;
            if (string.IsNullOrEmpty(moduleName))
                return false;

            // Wheel robotics (suspension / steering / motor) are continuous-motion
            // families with no meaningful persisted pose: deliberately no baseline.
            // An Infernal Robotics servo's pose is a sum of saved fields, read by
            // InfernalRoboticsServo.TryReadSaved, so it has no one key either; a Konstruction servo's
            // is the first number in a list.
            if (!FlightRecorder.IsRoboticModuleName(moduleName)
                || FlightRecorder.IsWheelRoboticModuleName(moduleName)
                || InfernalRoboticsServo.IsServoModuleName(moduleName)
                || KonstructionServo.IsServoModuleName(moduleName))
                return false;

            if (string.Equals(moduleName, "ModuleRoboticServoRotor", System.StringComparison.Ordinal))
                return false;

            persistedKey =
                string.Equals(moduleName, "ModuleRoboticServoPiston", System.StringComparison.Ordinal)
                    ? "targetExtension"
                    : "targetAngle";
            return true;
        }

        /// <summary>
        /// Reads one servo's persisted pose scalar through
        /// <see cref="TryResolveSnapshotRoboticPoseKey"/>. A servo whose snapshot node does
        /// not carry that key — or carries an unparseable / non-finite value — degrades to
        /// no-baseline (pre-M1 behaviour) rather than guessing at units.
        ///
        /// CAVEAT, deliberately accepted for the angular families: <c>targetAngle</c> is the
        /// COMMANDED target, not the achieved angle. It is wrong for a servo captured
        /// mid-travel, and for one locked or power-starved short of its target. Neither
        /// <c>servoIsLocked</c> nor <c>servoMotorIsEngaged</c> is used to gate it, because
        /// the alternative is 0 (the prefab pose), which is not a safer guess — it is the
        /// guess M1 exists to stop making — and because locking is what a player does to
        /// HOLD a servo at the target it just reached, so gating on it would suppress the
        /// baseline exactly where it is most likely right. Any recorded robotic event
        /// overrides it anyway.
        /// </summary>
        internal static bool TryParseSnapshotRoboticPose(
            ConfigNode moduleNode, string moduleName, string partName, string partPid, int ordinal,
            out float pose)
        {
            pose = 0f;
            if (moduleNode == null)
                return false;

            if (InfernalRoboticsServo.IsServoModuleName(moduleName))
            {
                if (!InfernalRoboticsServo.TryReadSaved(moduleNode, out InfernalRoboticsServoState ir))
                    return false;
                pose = ir.JointValue;
                return true;
            }

            if (KonstructionServo.IsServoModuleName(moduleName))
                return KonstructionServo.TryReadDeltas(moduleNode.GetValue(KonstructionServo.DeltasField), out pose);

            if (!TryResolveSnapshotRoboticPoseKey(moduleName, out string persistedKey))
                return false;

            if (!TryParseSnapshotFloat(moduleNode.GetValue(persistedKey), out float rawPose))
                return false;

            // A missing or malformed flag reads as false, stock's own default.
            TryParseSnapshotBool(moduleNode.GetValue("mirrorRotation"), out bool mirrorRotation);
            TryParseSnapshotBool(moduleNode.GetValue("inverted"), out bool inverted);
            pose = ResolveSnapshotDisplayedServoAngle(moduleName, rawPose, mirrorRotation, inverted);
            if (pose != rawPose)
            {
                ParsekLog.Verbose("GhostVisual",
                    "Servo snapshot pose mirrored for '" + (partName ?? "?") + "' pid=" + (partPid ?? "?")
                    + " ordinal=" + ordinal.ToString(CultureInfo.InvariantCulture)
                    + " module=" + moduleName
                    + ": targetAngle=" + rawPose.ToString("F1", CultureInfo.InvariantCulture)
                    + " mirrorRotation=" + (mirrorRotation ? "True" : "False")
                    + " inverted=" + (inverted ? "True" : "False")
                    + " displayed=" + pose.ToString("F1", CultureInfo.InvariantCulture));
            }
            return true;
        }

        /// <summary>
        /// Pure: a servo's snapshot <c>targetAngle</c> in the DISPLAYED convention every other
        /// recorded angle uses (the live read and the part menu's <c>currentAngle</c>: the
        /// moving transform's angle, plus <c>modelInitialAngle</c> on the hinge). Stock poses
        /// the moving transform at <c>AngleAxis(JointTargetAngle, mainAxis)</c> (decompiled KSP
        /// 1.12.5, <c>OnVisualizeServo</c>; in flight restored from the persisted
        /// <c>servoTransformRotation</c>), where
        /// <c>ModuleRoboticServoHinge.JointTargetAngle = (mirrorRotation ? -targetAngle :
        /// targetAngle) - modelInitialAngle</c> and
        /// <c>ModuleRoboticRotationServo.JointTargetAngle</c> is the same without the offset,
        /// negated once more when <c>inverted</c>. So a mirrored hinge displays
        /// <c>-targetAngle</c>, and a rotation servo displays <c>targetAngle</c> negated when
        /// exactly one of <c>mirrorRotation</c> / <c>inverted</c> is set. The hinge declares no
        /// <c>inverted</c>; a piston or rotor value is not an angle and passes through.
        /// The base turn stock gives a mirrored servo happens only in the editor
        /// (<c>VisualizeServo</c> runs in the editor alone) and is baked into the part's saved
        /// rotation, which the ghost already places the part at.
        /// </summary>
        internal static float ResolveSnapshotDisplayedServoAngle(
            string moduleName, float targetAngle, bool mirrorRotation, bool inverted)
        {
            if (string.Equals(moduleName, "ModuleRoboticServoHinge", System.StringComparison.Ordinal))
                return mirrorRotation ? -targetAngle : targetAngle;
            if (string.Equals(moduleName, "ModuleRoboticRotationServo", System.StringComparison.Ordinal))
                return (mirrorRotation != inverted) ? -targetAngle : targetAngle;
            return targetAngle;
        }

        /// <summary>
        /// Pure: the deploy state an aero / control surface's snapshot MODULE node persists.
        /// Stock <c>ModuleControlSurface.deploy</c> is <c>isPersistant</c> and
        /// <c>ModuleAeroSurface.OnSave</c> writes it again (KSP 1.12.5, decompiled), so a craft
        /// saved with its airbrakes out carries <c>deploy = True</c>. Mirrors
        /// <see cref="FlightRecorder.TryClassifyAeroSurfaceStateFromFieldValues{TFields}"/>: the
        /// <c>deploy</c> bool decides, and a deploy whose first finite deploy angle
        /// (<c>aeroDeployAngle</c>, then <c>deployAngle</c>) is under
        /// <see cref="FlightRecorder.AeroSurfaceVisibleDeployAngleDegrees"/> reads stowed, since
        /// it moves nothing. False (no opinion) when <c>deploy</c> is absent or unparseable.
        /// </summary>
        internal static bool TryClassifySnapshotSurfaceDeploy(ConfigNode module, out bool deployed)
        {
            deployed = false;
            if (module == null
                || !TryParseSnapshotBool(module.GetValue("deploy"), out bool deploy))
                return false;
            deployed = deploy;
            if (!deploy) return true;
            string[] angleNames = FlightRecorder.AeroSurfaceDeployAngleFieldNames;
            for (int i = 0; i < angleNames.Length; i++)
            {
                if (!TryParseSnapshotFloat(module.GetValue(angleNames[i]), out float angle))
                    continue;
                if (System.Math.Abs(angle) < FlightRecorder.AeroSurfaceVisibleDeployAngleDegrees)
                    deployed = false;
                break;
            }
            return true;
        }

        /// <summary>
        /// Pure: each <c>PARACHUTE</c> child's <c>depState</c> of a persisted RealChute module,
        /// trimmed and upper-cased, in node order (null for a canopy with none). Null when the
        /// module has no canopy node.
        /// </summary>
        internal static List<string> ReadSnapshotRealChuteCanopyStates(ConfigNode module)
        {
            if (module == null) return null;
            ConfigNode[] canopies = module.GetNodes(ParachuteProtoModuleRead.RealChuteCanopyNodeName);
            if (canopies == null || canopies.Length == 0) return null;
            var states = new List<string>(canopies.Length);
            for (int i = 0; i < canopies.Length; i++)
            {
                string raw = canopies[i]?.GetValue("depState");
                states.Add(string.IsNullOrEmpty(raw) ? null : raw.Trim().ToUpperInvariant());
            }
            return states;
        }

        private static bool TryParseSnapshotBool(string raw, out bool value)
        {
            value = false;
            if (string.IsNullOrEmpty(raw))
                return false;
            return bool.TryParse(raw.Trim(), out value);
        }

        private static bool TryParseSnapshotFloat(string raw, out float value)
        {
            value = 0f;
            if (string.IsNullOrEmpty(raw))
                return false;
            if (!float.TryParse(
                    raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return false;
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                value = 0f;
                return false;
            }
            return true;
        }
    }
}
