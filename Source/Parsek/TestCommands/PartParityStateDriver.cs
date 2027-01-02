using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Parsek.InGameTests;
using UnityEngine;
using WaveCase = Parsek.TestCommands.PartParitySweepRunner.WaveCase;
using StepContext = Parsek.TestCommands.PartParitySweepRunner.StepContext;

namespace Parsek.TestCommands
{
    /// <summary>
    /// Where a state case's poll writes (design-part-ghost-parity.md Appendix D.3 step 4): the
    /// case's own event list, tag <c>PartParity</c>, the active recorder's wording. The shared
    /// pollers of <see cref="PartStatePoller"/> append exactly the events
    /// <see cref="FlightRecorder"/> would append for the case vessel.
    /// </summary>
    internal sealed class PartParityPollSink : PartPollSink
    {
        private readonly List<PartEvent> events = new List<PartEvent>();
        internal override string Tag => PartParitySweepRunner.Tag;
        internal override List<PartEvent> Events => events;
        internal override PartStateFlickerGate Flicker { get; } = new PartStateFlickerGate();
        internal override string EventSuffix() => " (part parity state poll)";
        internal override string DeployableBrokenSuffix(ModuleDeployablePart.DeployState ds) =>
            $" (deployable-broken edge, deployState={ds})";
        internal override string DeployableNoPoseRateKey() => "partparity-deployable-no-pose-animation";
        internal override string DeployableNoPoseNote() => "(deployable-no-pose-animation gate, part parity)";
        internal override string LabelSuffix(string label) => $" ({label})";
        internal override string VesselFirstLabelSuffix(string label) => $" ({label})";
        internal override string ConverterDepartureContext(Vessel v) => $"part parity case vessel pid={v.persistentId}";
        internal override string ClassificationMissDetail(PartModule module) => string.Empty;
        internal override string AnimateGenericMissDetail(ModuleAnimateGeneric module) => $" anim='{module.animationName}'";
        internal override string AnimateHeatEventSuffix(float normalizedHeat, string sourceField) =>
            $" heat={normalizedHeat.ToString("F2", CultureInfo.InvariantCulture)} src={sourceField ?? "<unknown>"}";
    }

    /// <summary>Everything one state or context case owns beyond a stowed case (design D.3
    /// to D.5), from the stowed inputs to the teardown. Null on a stowed case.</summary>
    internal sealed class PartParityStateRun
    {
        internal PartParityStateOption Option;

        /// <summary>The settle's held-animation line was considered (once per case).</summary>
        internal bool HeldReleaseLogged;

        /// <summary>The state control (<c>ctl-state-events-dropped</c>): the event-route
        /// ghost is built WITHOUT the polled events (design D.6).</summary>
        internal bool DropEvents;

        /// <summary>The prefab carries a sun tracker (a tracking deployable whose pivot
        /// resolves: solar panels and folding radiators; the tracking settle and the stepped
        /// primes apply).</summary>
        internal bool SunTracker;

        /// <summary>The slowest tracker's <c>trackingSpeed</c> (NaN for none) and the cap of the
        /// tracking settle it gives (<see cref="PartParityStateRules.SunTrackerCapSecondsFor"/>,
        /// 0 for none).</summary>
        internal double TrackingSpeed = double.NaN;
        internal double TrackerCapSeconds;

        /// <summary>A light's own <c>ModuleLight.lightBrightenSpeed</c> (the lens fade, game
        /// seconds); NaN when not a light case or unreadable.</summary>
        internal double LightBrightenSeconds = double.NaN;

        /// <summary>The game UT the done signal was read at (a light's fade runs in game time).</summary>
        internal double ReachedUT = double.NaN;

        // ----- context (stacked) -----
        internal readonly List<PartParityContextNode> Nodes = new List<PartParityContextNode>();
        internal readonly List<uint> FillerFlightIds = new List<uint>();
        internal readonly List<uint> FillerPids = new List<uint>();

        // ----- an FGV context (D.10 S8) -----

        /// <summary>The subject's attach node holding the part FGV's separation takes off;
        /// null for none.</summary>
        internal string SeparateNode;

        /// <summary>That part on the live case vessel (resolved with the stowed inputs).</summary>
        internal Part SeparatePart;

        /// <summary>The vessel the separation made, killed once the state is reached (and at
        /// teardown when the case stopped before).</summary>
        internal Vessel SeparatedVessel;

        // ----- stowed inputs (step 2) -----
        internal ConfigNode StowedSnapshot;
        internal List<PartEvent> StowedSeeds = new List<PartEvent>();
        internal double SeedUT;
        internal PartTrackingSets Sets;
        internal readonly PartParityPollSink Sink = new PartParityPollSink();
        internal readonly PollScratch Scratch = new PollScratch();

        /// <summary>The case vessel's modules of <see cref="ModPartModuleTable"/>, as a recorder
        /// caches them; null when it has none.</summary>
        internal List<ModPartModuleEntry> ModPartModules;
        internal readonly List<Transform> JettisonTransforms = new List<Transform>();
        internal string SignatureBefore;

        /// <summary>The done signal already read reached before the press: the authored
        /// stowed pose is the target, so a press would leave it (an <c>action-failed</c>).</summary>
        internal bool ReachedBeforePress;

        // ----- press and wait (steps 3, 4) -----
        internal bool Pressed;
        internal string ActionResult;
        internal bool? EventVisible;
        internal float PressRealtime;

        /// <summary>The game UT of the press: the done wait's timeout runs on the game clock,
        /// which the part's own motion runs on (<see cref="PartParityStateRules.WaitTimedOut"/>).</summary>
        internal double PressUT = double.NaN;
        internal int FramesSincePress;
        internal double TimeoutSeconds;
        internal double AnimRate = double.NaN;
        internal bool Reached;
        internal float ReachedRealtime;
        internal bool Done;
        internal double? WaitSeconds;
        internal string EndpointField;
        internal string EndpointValue;
        internal bool StillTracking;
        internal Transform RealPivot;

        /// <summary>The real part's transforms at the press of a deployable case, and whether the
        /// reached state holds any other than the tracker's pivot off them (null when not read).</summary>
        internal Dictionary<Transform, Vector3[]> RealRest;
        internal bool? RealPoseMoved;
        internal Transform AirbrakeSurface;
        internal readonly List<KeyValuePair<float, Quaternion>> Samples = new List<KeyValuePair<float, Quaternion>>();

        // ----- the ghosts (D.5) -----
        internal GhostCoOrbitalRig.LiveGhost StartGhost;
        internal GhostCoOrbitalRig.LiveGhost StowedGhost;
        internal readonly List<Renderer> EventShown = new List<Renderer>();
        internal readonly List<Renderer> StartShown = new List<Renderer>();
        internal readonly List<Renderer> StowedShown = new List<Renderer>();
        internal readonly List<Renderer> GhostHidden = new List<Renderer>();
        internal List<PartParityRendererRecord> StartRecords;
        internal List<PartParityRendererRecord> StowedRecords;
        internal readonly SortedSet<int> StartLayers = new SortedSet<int>();
        internal readonly SortedSet<int> StowedLayers = new SortedSet<int>();
        internal string GhostEvent;
        internal string GhostStart;
        internal bool? StartFirstFrameAtTarget;
        internal double? SunTargetDeg;
        internal double? SunEventDeg;
        internal double? SunStartFirstFrameDeg;
        internal int ContextHidden;
        internal int DebrisHidden;
        internal PartParityStructureDiff StructureStart;

        /// <summary>Four atlas rows (a state case) or two (the stacked stowed context case).</summary>
        internal bool FourRows;

        /// <summary>An FX case's own ghost-reach read (design E.2: the engine, RCS and heat infos),
        /// instead of P6's family rules; null for every P6 case.</summary>
        internal Func<GhostPlaybackState, uint, string> GhostOutcomeOverride;

        /// <summary><c>ctl-ghost-absent</c> of an FX run: no ghost of this case is built.</summary>
        internal bool NoGhosts;

        /// <summary>A <c>module-pose</c> case's module, transform and recorder entries; null for every other.</summary>
        internal PartParityPoseRun Pose;

        // ----- the air context (D.4, PartParityAirContext) -----

        /// <summary>A chute case in the air (context <c>air</c>).</summary>
        internal bool Air;

        /// <summary>The full case raised its <c>deployAltitude</c> after the semi done.</summary>
        internal bool FullRaised;
        internal double? SemiDoneSeconds;

        /// <summary>When the case was done (the canopy window starts there).</summary>
        internal float CanopyDoneRealtime;
        internal double? CanopyTiltDeg;
        internal double? CanopyWobbleDeg;
        internal string CanopyTransform;

        /// <summary>The real canopy transform's position in the real part's frame at the
        /// capture (the pivot the canopy cap's lever arms are measured from); null when not
        /// measured.</summary>
        internal double[] CanopyPivotLocal;

        /// <summary><c>canopy-wobble:&lt;deg&gt;</c> when the window's cap forced the capture.</summary>
        internal string CanopyWobbleTag;

        /// <summary>The per-vessel containers the shared pollers keep beside the tracking sets.</summary>
        internal sealed class PollScratch
        {
            internal readonly Dictionary<ulong, string> JettisonNameRaw = new Dictionary<ulong, string>();
            internal readonly Dictionary<ulong, string[]> JettisonNameParsed = new Dictionary<ulong, string[]>();
            internal readonly HashSet<uint> CargoDeployIndexIssues = new HashSet<uint>();
            internal readonly HashSet<uint> CargoAnimationIssues = new HashSet<uint>();
            internal readonly HashSet<uint> CargoClosedPositionIssues = new HashSet<uint>();
            internal readonly HashSet<uint> FairingReadFailures = new HashSet<uint>();
            internal readonly HashSet<ulong> LadderMisses = new HashSet<ulong>();
            internal readonly HashSet<ulong> AnimationGroupMisses = new HashSet<ulong>();
            internal readonly HashSet<ulong> AeroSurfaceMisses = new HashSet<ulong>();
            internal readonly HashSet<ulong> ControlSurfaceMisses = new HashSet<ulong>();
            internal readonly HashSet<ulong> RobotArmMisses = new HashSet<ulong>();
            internal readonly HashSet<ulong> AnimateHeatMisses = new HashSet<ulong>();
            internal readonly HashSet<ulong> AnimateGenericMisses = new HashSet<ulong>();
            internal readonly List<PartEvent> LightBuffer = new List<PartEvent>();
        }
    }

    /// <summary>
    /// The live orbit state engine of the part parity sweep (design-part-ghost-parity.md
    /// Appendix D.3 to D.5): the stacked context and the light's electric charge in the
    /// authored vessel, the stowed inputs, the stock press, the per-frame poll through the
    /// recorder's own shared pollers, the done / timeout / settle wait (sun tracker, airbrake,
    /// lights), the three ghosts per state case with their stepped primes, the N-side capture
    /// and the thrown debris (hidden for the capture, destroyed at teardown and in the step's
    /// cleanup). Every rule it reads is pure (<see cref="PartParityStateRules"/>,
    /// <see cref="PartParityStateWave"/>); this file only reads and drives the live game.
    /// </summary>
    internal static class PartParityStateDriver
    {
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private static string Tag => PartParitySweepRunner.Tag;

        /// <summary>The electric charge a light case's part carries (design D.3 step 1).</summary>
        internal const double LightChargeAmount = 50.0;

        /// <summary>A servo case's: HabTech2's mobile transporter draws 11 a second.</summary>
        internal const double ServoChargeAmount = 1000.0;

        // =====================================================================================
        // the state part (D.1 inputs)
        // =====================================================================================

        /// <summary>The live <see cref="PartParityStatePart"/> of a loaded part: its prefab
        /// modules in order (name, type chain up to <c>PartModule</c>, the matching MODULE node
        /// of the part config, the n-th node of that name for the n-th module of that name) and
        /// its stack attach node ids.</summary>
        internal static PartParityStatePart BuildStatePart(AvailablePart info)
        {
            var sp = new PartParityStatePart { Name = info?.name };
            Part prefab = info?.partPrefab;
            if (prefab == null || prefab.Modules == null) return sp;
            ConfigNode[] configs = info.partConfig != null ? info.partConfig.GetNodes("MODULE") : new ConfigNode[0];
            var used = new bool[configs.Length];
            for (int i = 0; i < prefab.Modules.Count; i++)
            {
                PartModule m = prefab.Modules[i];
                if (m == null) { sp.Modules.Add(null); continue; }
                var module = new PartParityStateModule { Index = i, Name = m.moduleName, Scalar = m is IScalarModule };
                for (Type t = m.GetType(); t != null; t = t.BaseType)
                {
                    module.TypeChain.Add(t.Name);
                    if (t == typeof(PartModule)) break;
                }
                for (int c = 0; c < configs.Length; c++)
                {
                    if (used[c] || configs[c].GetValue("name") != m.moduleName) continue;
                    used[c] = true;
                    module.Config = configs[c];
                    break;
                }
                if (m is ModuleAnimateGeneric mag && !string.IsNullOrEmpty(mag.animationName))
                    module.ClipMovesNoTransform = GhostVisualBuilder.ClipMovesTransforms(prefab, mag.animationName) == false;
                module.Live = m;
                // HabTech2's array and radiator joints: a lock that opens with nothing to see.
                if (m is ModuleDeployablePart dp && !string.IsNullOrEmpty(dp.animationName))
                    module.ClipMovesNoTransform = GhostVisualBuilder.ClipMovesTransforms(prefab, dp.animationName) == false;
                sp.Modules.Add(module);
            }
            foreach (ModPartModuleEntry e in ModPartModulePoll.DeployModules(prefab) ?? new List<ModPartModuleEntry>())
            {
                sp.Modules[e.moduleIndex].ModDeployRow = e.row;
                sp.Modules[e.moduleIndex].ModDeployClip = e.deployClip;
                sp.Modules[e.moduleIndex].ClipMovesNoTransform =
                    !string.IsNullOrEmpty(e.deployClip) && GhostVisualBuilder.ClipMovesTransforms(prefab, e.deployClip) == false;
                sp.Modules[e.moduleIndex].ModDeployNode = NodeThatShowsClip(prefab, configs, e.deployClip);
            }
            if (prefab.attachNodes != null)
                foreach (AttachNode n in prefab.attachNodes)
                    // A pack parks a node it does not use far away (SpaceY's adapter plates: 1 km).
                    if (n != null && n.nodeType == AttachNode.NodeType.Stack && !string.IsNullOrEmpty(n.id)
                        && n.position.magnitude < 100f)
                        sp.StackNodes.Add(n.id);
            sp.LightCount = prefab.GetComponentsInChildren<Light>(true).Length;
            sp.PowerEffectLights = prefab.findFxGroup("power")?.lights?.Count ?? 0;
            sp.IgnitionPlumeSeconds = GhostVisualBuilder.WaterfallIgnitionPlumeSeconds(prefab);
            sp.PlumeGrowthSeconds = throttle => GhostVisualBuilder.WaterfallPlumeGrowthSeconds(prefab, throttle);
            sp.HasTransform = name => !string.IsNullOrEmpty(name) && prefab.FindModelTransform(name) != null;
            return sp;
        }

        /// <summary><see cref="PartParityStateModule.ModDeployNode"/>: every animation of the clip stands
        /// inside the details of a <c>USModuleGreeble</c> that checks its bottom node.</summary>
        private static string NodeThatShowsClip(Part prefab, ConfigNode[] modules, string clip)
        {
            if (string.IsNullOrEmpty(clip)) return null;
            foreach (ConfigNode module in modules)
            {
                if (module.GetValue("name") != GhostMeshSwitches.UsGreeble) continue;
                string node = GhostMeshSwitches.CheckedBottomNode(module);
                string details = module.GetValue("GreebleTransform");
                if (node == null || string.IsNullOrEmpty(details) || prefab.FindAttachNode(node) == null) continue;
                int inside = 0, outside = 0;
                foreach (Animation a in prefab.GetComponentsInChildren<Animation>(true))
                {
                    if (a == null || a.GetClip(clip) == null) continue;
                    Transform t = a.transform;
                    while (t != null && t != prefab.transform && t.name != details) t = t.parent;
                    if (t != null && t.name == details) inside++; else outside++;
                }
                if (inside > 0 && outside == 0) return node;
            }
            return null;
        }

        /// <summary>The prefab carries a sun tracker: the ghost's own rule
        /// (<c>GhostVisualBuilder.TryBuildSunTrackingInfo</c>), any
        /// <see cref="ModuleDeployablePart"/> with <c>isTracking</c> whose <c>pivotName</c>
        /// transform resolves (stock tracks only then, <c>hasPivot</c>): the 9 tracking solar
        /// panels and the 3 folding radiators per install.</summary>
        internal static bool HasSunTracker(AvailablePart info) => !double.IsNaN(SlowestTrackingSpeed(info));

        /// <summary>The smallest <c>trackingSpeed</c> of the prefab's trackers; NaN for none.</summary>
        internal static double SlowestTrackingSpeed(AvailablePart info)
        {
            Part prefab = info?.partPrefab;
            double slowest = double.NaN;
            if (prefab == null) return slowest;
            foreach (PartModule m in prefab.Modules)
            {
                if (!(m is ModuleDeployablePart dp) || !dp.isTracking || string.IsNullOrEmpty(dp.pivotName)) continue;
                if (prefab.FindModelTransform(dp.pivotName) == null) continue;
                double speed = dp.trackingSpeed;
                if (double.IsNaN(slowest) || speed < slowest) slowest = speed;
            }
            return slowest;
        }

        internal static PartParityStateRun NewRun(PartParityCaseKey key, PartParityPartEntry entry, bool dropEvents)
        {
            var run = new PartParityStateRun
            {
                Option = key.StateOption,
                DropEvents = dropEvents,
                TrackingSpeed = entry != null ? SlowestTrackingSpeed(entry.Info) : double.NaN,
                FourRows = TestCommandPartParitySweep.IsStateCase(key),
                Air = key.Context == PartParityStateRules.ContextAir,
            };
            run.SunTracker = !double.IsNaN(run.TrackingSpeed);
            run.TrackerCapSeconds = run.SunTracker ? PartParityStateRules.SunTrackerCapSecondsFor(run.TrackingSpeed) : 0.0;
            return run;
        }

        // =====================================================================================
        // authoring (D.3 step 1)
        // =====================================================================================

        /// <summary>
        /// The vessel node of a state or context case: the subject part as the root, every
        /// prefab module in order; a light case's part with <c>ElectricCharge</c> (stock
        /// <c>ModuleLight</c> switches itself off when its draw fails); a stacked context with
        /// one <see cref="PartParityStateWave.FillerPartName"/> on each node the option names,
        /// meeting it by the filler's opposite stack node. Null with a reason when the filler
        /// or a node is missing.
        /// </summary>
        internal static ConfigNode AuthorVesselNode(WaveCase wc, Vessel anchor, out string failReason)
        {
            failReason = null;
            PartParityStateRun run = wc.State;
            if (run.Option.Fgv != null) return AuthorFgvVesselNode(wc, anchor, out failReason);
            AvailablePart info = wc.Entry.Info;
            List<string> nodes = run.Option.NodeNames ?? new List<string>();
            AvailablePart filler = nodes.Count > 0 ? PartLoader.getPartInfoByName(PartParityStateWave.FillerPartName) : null;
            if (nodes.Count > 0 && filler == null)
            {
                failReason = "context filler part " + PartParityStateWave.FillerPartName + " not loaded";
                return null;
            }
            List<uint> ids = GhostCoOrbitalRig.UniqueFlightIds(1 + nodes.Count);
            var attachments = new Dictionary<string, int>();
            for (int i = 0; i < nodes.Count; i++) attachments[nodes[i]] = i + 1;
            bool light = run.Option.Family == PartParityStateRules.FamilyLight
                         || run.Option.Family == PartParityStateRules.FamilyCabinLight;
            var parts = new List<ConfigNode>();
            ConfigNode subject = GhostCoOrbitalRig.AuthorPartNode(info, ids[0], 0, Vector3.zero,
                attachments.Count > 0 ? attachments : null, wc.RealVariant, null);
            // A mod's scanner or scoop may switch itself off without power, as a light does.
            if (light || run.Option.Family == PartParityStateRules.FamilyModDeploy) AddCharge(subject);
            PartParityCaseAuthoring.AuthorSize(subject, info, wc.SkinOption, wc.CaseId);
            AuthorStowedPose(subject, info, run.Option);
            parts.Add(subject);
            for (int i = 0; i < nodes.Count; i++)
            {
                AttachNode at = info.partPrefab.FindAttachNode(nodes[i]);
                if (at == null) { failReason = "subject node " + nodes[i] + " missing"; return null; }
                string fillerNodeId = PartParityStateWave.FillerAttachNode(at.position.y);
                AttachNode fn = filler.partPrefab.FindAttachNode(fillerNodeId);
                if (fn == null) { failReason = "filler node " + fillerNodeId + " missing"; return null; }
                parts.Add(GhostCoOrbitalRig.AuthorPartNode(filler, ids[i + 1], 0, at.position - fn.position,
                    new Dictionary<string, int> { { fillerNodeId, 0 } }, null, null));
                run.Nodes.Add(new PartParityContextNode { Node = nodes[i], Part = filler.name });
                run.FillerFlightIds.Add(ids[i + 1]);
            }
            Orbit src = anchor.orbit;
            var placeholder = new Orbit(src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN,
                src.argumentOfPeriapsis, src.meanAnomalyAtEpoch, src.epoch, src.referenceBody);
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: authored state vessel family={run.Option.Family} " +
                $"state={run.Option.State} parts={parts.Count.ToString(Ic)} nodes=[{string.Join(",", nodes.ToArray())}] " +
                $"charge={(light ? LightChargeAmount.ToString("0", Ic) : "none")}");
            return ProtoVessel.CreateVesselNode(PartParityCaseRules.VesselName(wc.CaseId), VesselType.Probe,
                placeholder, 0, parts.ToArray());
        }

        /// <summary>
        /// An FGV context's vessel (D.10 S8): FGV's own authoring of the configuration
        /// (<see cref="FairingGhostAuthoring"/>), with the case part as the vessel's root (the
        /// engine shroud configuration authored engine-rooted: the same craft, the tank on the
        /// engine's top node and the lower part on its bottom node), renamed to the case's
        /// vessel name. Every other part is the context, hidden on every side like a stacked
        /// filler. A colour-variant configuration's chosen variant becomes the case's real
        /// variant, so the skin proof requests it.
        /// </summary>
        private static ConfigNode AuthorFgvVesselNode(WaveCase wc, Vessel anchor, out string failReason)
        {
            PartParityStateRun run = wc.State;
            PartParityFgvContext c = run.Option.Fgv;
            FairingGhostConfig cfg = FairingGhostAuthoring.ByNumber(c.Number);
            if (cfg == null)
            {
                failReason = "no FGV configuration " + c.Number.ToString(Ic);
                return null;
            }
            FairingAuthoredVessel v = FairingGhostAuthoring.Build(cfg, anchor, Tag, wc.Entry.Info, true, wc.RealVariant, out failReason);
            if (v == null || v.Node == null)
            {
                failReason = "FGV " + c.Id + ": " + (failReason ?? "not authored");
                return null;
            }
            ConfigNode[] parts = v.Node.GetNodes("PART");
            string root = parts.Length > 0 ? parts[0].GetValue("name") : null;
            if (root != wc.Entry.Info.name)
            {
                failReason = "FGV " + c.Id + ": the authored root is " + (root ?? "<none>") + ", not the case part " + wc.Entry.Info.name;
                return null;
            }
            v.Node.SetValue("name", PartParityCaseRules.VesselName(wc.CaseId), true);
            if (v.VariantName != null) wc.RealVariant = v.VariantName;
            for (int i = 0; i < v.ContextParts.Count; i++)
            {
                run.Nodes.Add(new PartParityContextNode { Node = v.ContextParts[i].Key, Part = v.ContextParts[i].Value });
                run.FillerFlightIds.Add(v.ContextFlightIds[i]);
            }
            run.SeparateNode = run.Option.State == PartParityStateRules.StateSeparated ? v.SeparatingNode : null;
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: authored FGV context {c.Id} family={run.Option.Family} " +
                $"state={run.Option.State} parts={parts.Length.ToString(Ic)} variant={v.VariantName ?? "<base>"} " +
                $"separates={run.SeparateNode ?? "-"}");
            return v.Node;
        }

        /// <summary>The stowed pose of the pressed module of a gear or cargo bay case
        /// (<see cref="PartParityCaseAuthoring.AuthorStowedPose"/> restricted to it), and the rest of a
        /// module pose case (<see cref="PartParityPoseDriver.AuthorRest"/>).</summary>
        private static void AuthorStowedPose(ConfigNode subject, AvailablePart info, PartParityStateOption opt)
        {
            if (opt.Family == PartParityStateRules.FamilyModDeploy)
            {
                foreach (string d in PartParityCaseAuthoring.AuthorStowedValues(subject, info.partPrefab, opt.Module))
                    ParsekLog.Verbose(Tag, $"authored stowed pose {info.name}: {d}");
                return;
            }
            if (opt.Pose != null)
            {
                PartParityPoseDriver.AuthorRest(subject, info.partPrefab, opt);
                return;
            }
            if (opt.Family == PartParityStateRules.FamilyAnimateGeneric)
            {
                string limit = PartParityCaseAuthoring.AuthorDeployLimit(subject, info.partPrefab, opt.ModuleIndex);
                if (limit != null) ParsekLog.Verbose(Tag, $"authored deploy limit {info.name}: {limit}");
                return;
            }
            if (opt.Family != PartParityStateRules.FamilyGear && opt.Family != PartParityStateRules.FamilyCargoBay) return;
            foreach (string d in PartParityCaseAuthoring.AuthorStowedPose(subject, info.partPrefab, opt.ModuleIndex))
                ParsekLog.Verbose(Tag, $"authored stowed pose {info.name}: {d}");
        }

        internal static void AddCharge(ConfigNode part, double amount = LightChargeAmount)
            => AddResource(part, "ElectricCharge", amount);

        internal static void AddResource(ConfigNode part, string name, double amount)
        {
            ConfigNode r = part.AddNode("RESOURCE");
            r.AddValue("name", name);
            r.AddValue("amount", amount.ToString("R", Ic));
            r.AddValue("maxAmount", amount.ToString("R", Ic));
            r.AddValue("flowState", "True");
            r.AddValue("isTweakable", "True");
            r.AddValue("hideFlow", "False");
            r.AddValue("isVisible", "True");
            r.AddValue("flowMode", "Both");
        }

        // =====================================================================================
        // the state phase of a wave (D.3 steps 2 to 4)
        // =====================================================================================

        /// <summary>
        /// Runs a settled state wave to its states: stowed inputs, the press, then every frame
        /// the poll, the done signal, the settle, the refused and timeout checks, until every
        /// case is done or faulted. A case's fault is its own setup status; the host guard
        /// stops the wave.
        /// </summary>
        internal static IEnumerator RunPhase(StepContext ctx, List<WaveCase> wave, Func<string, bool> hostDamaged,
            Action<WaveCase, string, Action> guard)
        {
            foreach (var wc in wave)
            {
                if (!Healthy(wc)) continue;
                guard(wc, "state-inputs", () => CaptureStowedInputs(wc));
            }
            foreach (var wc in wave)
            {
                if (!Healthy(wc)) continue;
                guard(wc, "state-press", () => Press(wc));
            }
            while (true)
            {
                if (hostDamaged("state wait")) yield break;
                bool pending = false;
                foreach (var wc in wave)
                {
                    if (!Healthy(wc) || wc.State.Done) continue;
                    guard(wc, "state-wait", () => Step(wc));
                    if (Healthy(wc) && !wc.State.Done) pending = true;
                }
                IEnumerator probe = PartParitySettleProbe.CaptureDue(ctx, wave);
                try { while (probe.MoveNext()) yield return probe.Current; }
                finally { PartParitySweepRunner.DisposeNested(probe); }
                if (!pending) break;
                yield return null;
            }
            int reached = 0, faults = 0;
            foreach (var wc in wave)
            {
                if (wc.State == null) continue;
                if (wc.State.Reached) reached++;
                if (wc.Status != null) faults++;
            }
            ParsekLog.Info(Tag, $"state wave: cases={wave.Count.ToString(Ic)} reached={reached.ToString(Ic)} " +
                $"faults={faults.ToString(Ic)}");
        }

        private static bool Healthy(WaveCase wc)
            => wc.State != null && wc.Status == null && wc.Real != null && wc.Real.rootPart != null;

        /// <summary>Step 2: the stowed snapshot, the case's own tracking sets seeded from the
        /// live vessel, the stowed seed events at <c>t0</c>, the jettison transforms the press
        /// may throw off, and the pressed module's state signature.</summary>
        internal static void CaptureStowedInputs(WaveCase wc)
        {
            PartParityStateRun run = wc.State;
            Vessel v = wc.Real;
            Part part = v.rootPart;
            foreach (Part p in v.parts)
                if (p != null && p != part) run.FillerPids.Add(p.persistentId);
            run.StowedSnapshot = FlightRecorder.TryBackupSnapshot(v);
            run.Sets = new PartTrackingSets();
            PartStateSeeder.SeedPartStates(v, run.Sets, FlightRecorder.CacheEngineModules(v),
                FlightRecorder.CacheRcsModules(v), logTag: Tag);
            run.SeedUT = Planetarium.GetUniversalTime();
            run.StowedSeeds = PartStateSeeder.EmitSeedEvents(run.Sets, PartNames(v), run.SeedUT, Tag, v);
            foreach (PartModule m in part.Modules)
            {
                if (m is ModuleJettison j && j.jettisonTransform != null && !run.JettisonTransforms.Contains(j.jettisonTransform))
                    run.JettisonTransforms.Add(j.jettisonTransform);
                // B9PartSwitch leaves a copy of a stacked shroud on the part below and switches
                // the module's own one off: the copy is what the player sees.
                if (m is ModuleJettison b)
                {
                    Transform copy = PartStatePoller.FindShroudCopyOnBottomPart(part, b);
                    if (copy != null && !run.JettisonTransforms.Contains(copy))
                    {
                        run.JettisonTransforms.Add(copy);
                        ParsekLog.Verbose(Tag, $"case {wc.CaseId}: shroud copy '{copy.name}' on the part below is read as the shroud (B9PartSwitch)");
                    }
                }
                // A deployed fairing's panels leave as free physical objects (D.3, thrown
                // parts): kept with the jettison transforms, hidden once thrown, destroyed at
                // teardown.
                if (m is ModuleProceduralFairing f && f.Panels != null)
                    foreach (var panel in f.Panels)
                        if (panel?.go != null && !run.JettisonTransforms.Contains(panel.go.transform))
                            run.JettisonTransforms.Add(panel.go.transform);
            }
            if (run.SeparateNode != null)
            {
                AttachNode sn = part.FindAttachNode(run.SeparateNode);
                run.SeparatePart = sn != null ? sn.attachedPart : null;
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: FGV separation part " +
                    $"{(run.SeparatePart != null ? "'" + run.SeparatePart.partInfo?.name + "' pid=" + run.SeparatePart.persistentId.ToString(Ic) : "<not found>")} " +
                    $"node={run.SeparateNode}");
            }
            run.ModPartModules = ModPartModulePoll.Cache(v, Tag);
            run.SignatureBefore = Signature(part, run.Option);
            run.ReachedBeforePress = run.Option.Action != null
                && PartParityStateRules.StateReached(run.Option, Observe(part, run.Option, out _, out _));
            ReadAnimation(part, out double clip, out double speed);
            // An animation group's done signal waits for its own deploy clip, which plays
            // forward at speed 1 (decompiled SetDeployedState); the part's longest clip may be
            // another one, or this one parked at a snap speed (-1000 on the drills).
            if (run.Option.Family == PartParityStateRules.FamilyAnimationGroup
                && run.Option.ModuleIndex >= 0 && run.Option.ModuleIndex < part.Modules.Count)
            {
                AnimationState deploy = DeployClipState(part.Modules[run.Option.ModuleIndex] as ModuleAnimationGroup);
                if (deploy != null && deploy.length > 0f) { clip = deploy.length; speed = 1.0; }
            }
            if (run.Option.Family == PartParityStateRules.FamilyModDeploy)
            {
                ModPartModuleEntry mod = FindModDeploy(part, run.Option);
                AnimationState deploy = ModDeployClipState(part, mod);
                if (deploy != null && deploy.length > 0f)
                {
                    clip = deploy.length;
                    speed = mod.row.speedField != null
                        && ModPartMember.TryReadFloat(mod.module, mod.row.speedField, out float s) && s != 0f ? s : 1.0;
                }
                // No clip of its own: the part's longest one says nothing about it.
                else if (mod?.row.pressDoneValue != null) clip = double.NaN;
            }
            // A gear or leg plays its clip at its own duration factor (decompiled
            // ModuleWheelDeployment st_deploying: speed = extendDurationFactor, 0.5 on the stock
            // legs, so a 3.07 s clip takes 6.13 s); the clip read at rest carries speed 1.
            if (run.Option.Family == PartParityStateRules.FamilyGear
                && run.Option.ModuleIndex >= 0 && run.Option.ModuleIndex < part.Modules.Count
                && part.Modules[run.Option.ModuleIndex] is ModuleWheels.ModuleWheelDeployment wd)
                speed = PartParityStateRules.GearClipSpeed(run.Option.State, wd.extendDurationFactor, wd.retractDurationFactor, speed);
            if (run.Option.Pose != null)
            {
                // No clip of the part's plays this motion: the unknown clip's timeout.
                PartParityPoseDriver.Begin(wc, part);
                clip = double.NaN;
            }
            run.TimeoutSeconds = PartParityStateRules.StateTimeoutSeconds(run.Option, clip, speed);
            if (run.Option.Family == PartParityStateRules.FamilyCabinLight
                && run.Option.ModuleIndex >= 0 && run.Option.ModuleIndex < part.Modules.Count
                && part.Modules[run.Option.ModuleIndex] is ModuleColorChanger cc)
                run.AnimRate = cc.animRate;
            if (run.Option.Family == PartParityStateRules.FamilyLight)
            {
                ModuleLight light = run.Option.ModuleIndex >= 0 && run.Option.ModuleIndex < part.Modules.Count
                    ? part.Modules[run.Option.ModuleIndex] as ModuleLight : null;
                if (light == null) light = part.FindModuleImplementing<ModuleLight>();
                if (light != null) run.LightBrightenSeconds = light.lightBrightenSpeed;
            }
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: stowed inputs snapshot={(run.StowedSnapshot != null ? "true" : "false")} " +
                $"seeds={run.StowedSeeds.Count.ToString(Ic)} t0={run.SeedUT.ToString("0.00", Ic)} " +
                $"jettisonTransforms={run.JettisonTransforms.Count.ToString(Ic)} fillers={run.FillerPids.Count.ToString(Ic)} " +
                $"clip={clip.ToString("0.00", Ic)}s speed={speed.ToString("0.00", Ic)} timeout={run.TimeoutSeconds.ToString("0.0", Ic)}s " +
                $"sunTracker={(run.SunTracker ? "true" : "false")}" +
                (run.SunTracker ? $" trackingSpeed={run.TrackingSpeed.ToString("0.###", Ic)} trackerCap={run.TrackerCapSeconds.ToString("0.0", Ic)}s" : string.Empty) +
                (!double.IsNaN(run.LightBrightenSeconds) ? $" lightBrightenSpeed={run.LightBrightenSeconds.ToString("0.###", Ic)}" : string.Empty));
        }

        private static Dictionary<uint, string> PartNames(Vessel v)
        {
            var names = new Dictionary<uint, string>();
            foreach (Part p in v.parts)
                if (p != null && !names.ContainsKey(p.persistentId)) names[p.persistentId] = p.partInfo?.name ?? "unknown";
            return names;
        }

        /// <summary>Step 3: the module's own stock event (or KSPAction, Activate), what a PAW
        /// click or an action group does; on every jettison module for the jettison family.
        /// A context case with no action has reached its state at once.</summary>
        internal static void Press(WaveCase wc)
        {
            PartParityStateRun run = wc.State;
            Part part = wc.Real.rootPart;
            if (PartParityFxDriver.TryPress(wc)) return;
            run.PressRealtime = Time.realtimeSinceStartup;
            run.PressUT = Planetarium.GetUniversalTime();
            if (run.Option.Action == null)
            {
                run.Reached = true;
                run.ReachedRealtime = run.PressRealtime;
                run.WaitSeconds = 0.0;
                run.EndpointField = "context";
                run.EndpointValue = run.Option.State;
                // The recorder's own first poll: a shroud that is still drawn must not be
                // recorded as thrown. Stamped at the seed UT, so a wrong event is applied to
                // the ghost and the picture shows the missing shroud.
                if (run.Sets != null)
                    PartStatePoller.PollJettisons(wc.Real, run.Sets.jettisonedShrouds, run.Scratch.JettisonNameRaw,
                        run.Scratch.JettisonNameParsed, run.SeedUT, run.Sink);
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: context case, nothing pressed, " +
                    $"shroudEvents={run.Sink.Events.Count.ToString(Ic)}");
                return;
            }
            if (run.ReachedBeforePress)
            {
                // Pressing would leave the target (every toggle the sweep presses flips it).
                Observe(part, run.Option, out string f0, out string v0);
                run.ActionResult = PartParityStateRules.ActionRefused;
                run.Done = true;
                wc.Status = TestCommandPartParitySweep.SetupActionFailed;
                wc.Detail = wc.Detail ?? "already " + run.Option.State + " before the press (" + f0 + "=" + v0 +
                    "): the authored stowed pose reads as the target";
                ParsekLog.Warn(Tag, $"case {wc.CaseId}: {wc.Detail}; not pressed");
                return;
            }
            AnimateUnseen(wc, part);
            WaiveDeployCosts(wc, part);
            if (run.Option.Family == PartParityStateRules.FamilyDeployable) run.RealRest = LocalPoses(part);
            run.Pressed = true;
            string result = PartParityStateRules.ActionInvoked;
            string detail = null;
            if (run.Option.PreAction != null)
                result = InvokeEvent(run, part, run.Option.ModuleIndex, run.Option.PreAction, out detail);
            if (result == PartParityStateRules.ActionInvoked)
            {
                if (run.Option.Action == PartParityStateRules.ActionSeparate)
                    result = PressSeparate(wc, run, part, out detail);
                else if (run.Option.Canopy >= 0)
                    result = PartParityRealChute.PressPreDeploy(part, run.Option.Canopy, out detail);
                else if (run.Option.Pose != null)
                    result = PartParityPoseDriver.Press(run, out detail);
                else
                    result = PressModules(run, part, out detail);
            }
            run.ActionResult = result;
            ParsekLog.Info(Tag, $"case {wc.CaseId}: pressed {run.Option.Module}.{run.Option.Action} " +
                (run.Option.PreAction != null ? "pre=" + run.Option.PreAction + " " : string.Empty) +
                $"modules=[{string.Join(",", run.Option.ModuleIndices.ConvertAll(i => i.ToString(Ic)).ToArray())}] " +
                (run.Option.Canopy >= 0 ? "canopy=" + run.Option.Canopy.ToString(Ic) + " " : string.Empty) +
                $"kspAction={(run.Option.ActionIsKspAction ? "true" : "false")} " +
                $"eventVisible={(run.EventVisible.HasValue ? (run.EventVisible.Value ? "true" : "false") : "-")} " +
                $"result={result}{(detail != null ? " detail=" + detail : string.Empty)}");
            if (result != PartParityStateRules.ActionInvoked)
            {
                wc.Status = TestCommandPartParitySweep.SetupActionFailed;
                wc.Detail = wc.Detail ?? "press " + result + (detail != null ? ": " + detail : string.Empty);
                run.Done = true;
            }
            if (run.Option.Family == PartParityStateRules.FamilyAirbrake)
                run.AirbrakeSurface = FindNamedTransform(part, part.Modules[run.Option.ModuleIndex], "transformName");
            if (run.SunTracker)
            {
                ModuleDeployablePart dep = null;
                // The pressed panel's own pivot on a part with several; the part's first one otherwise.
                int own = run.Option.ModuleIndex;
                if (own >= 0 && own < part.Modules.Count && part.Modules[own] is ModuleDeployablePart pressed
                    && pressed.isTracking && pressed.panelRotationTransform != null) dep = pressed;
                else foreach (PartModule pm in part.Modules)
                    if (pm is ModuleDeployablePart dp && dp.isTracking && dp.panelRotationTransform != null) { dep = dp; break; }
                run.RealPivot = dep != null ? dep.panelRotationTransform : null;
            }
        }

        /// <summary>
        /// Lets the part's clips run while no camera shows it: Universal Storage's USAnimateGeneric
        /// sets its animations to BasedOnRenderers, and Unity then holds a clip still while the part
        /// is out of view, where a case vessel beside the camera's host stands.
        /// </summary>
        private static void AnimateUnseen(WaveCase wc, Part part)
        {
            int changed = 0;
            foreach (Animation an in part.GetComponentsInChildren<Animation>(true))
            {
                if (an == null || an.cullingType == AnimationCullingType.AlwaysAnimate) continue;
                an.cullingType = AnimationCullingType.AlwaysAnimate;
                changed++;
            }
            if (changed > 0)
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: {changed.ToString(Ic)} animation(s) that stop out of view set to always run");
        }

        private static readonly string[] DeployCostFields = { "startEventRequiresResources", "startEventRequiresSkillCheck" };

        /// <summary>
        /// Lets Pathfinder's bases unfold on a case vessel with no crew and no Equipment:
        /// <c>WBIManagedAnimation.Toggle</c> answers a press with a message alone while these two are on
        /// (<c>canToggleAnimation</c>; its OnStart takes them from the mod's settings).
        /// </summary>
        private static void WaiveDeployCosts(WaveCase wc, Part part)
        {
            foreach (PartModule m in part.Modules)
                foreach (string name in DeployCostFields)
                {
                    BaseField field = m.Fields[name];
                    if (field == null || !(field.GetValue(m) is bool on) || !on) continue;
                    field.SetValue(false, m);
                    ParsekLog.Verbose(Tag, $"case {wc.CaseId}: {m.moduleName}.{name} set to false, the case vessel can't pay");
                }
        }

        private static Dictionary<Transform, Vector3[]> LocalPoses(Part part)
        {
            var poses = new Dictionary<Transform, Vector3[]>();
            foreach (Transform t in part.FindModelComponents<Transform>())
                if (t != null && !poses.ContainsKey(t))
                    poses[t] = new[] { t.localPosition, t.localRotation * Vector3.forward, t.localRotation * Vector3.up, t.localScale };
            return poses;
        }

        /// <summary>Whether anything on the real part but the tracker's own pivot stands off its
        /// pose at the press: a tracker's lock clip (HabTech2's SARJ_unlock) moves nothing.</summary>
        private static bool? ReadRealPoseMoved(PartParityStateRun run)
        {
            if (run.RealRest == null || run.RealPivot == null) return null;
            foreach (KeyValuePair<Transform, Vector3[]> kv in run.RealRest)
            {
                Transform t = kv.Key;
                if (t == null || t == run.RealPivot) continue;
                if (PartParityStateRules.PoseMoved(kv.Value[0], t.localPosition)
                    || PartParityStateRules.PoseMoved(kv.Value[1], t.localRotation * Vector3.forward)
                    || PartParityStateRules.PoseMoved(kv.Value[2], t.localRotation * Vector3.up)
                    || PartParityStateRules.PoseMoved(kv.Value[3], t.localScale)) return true;
            }
            return false;
        }

        /// <summary>The option's action on each of its modules: the KSPAction (Activate) or
        /// the KSPEvent, stopping at the first that is missing or throws.</summary>
        private static string PressModules(PartParityStateRun run, Part part, out string detail)
        {
            detail = null;
            int shroudOwner = run.Option.Family == PartParityStateRules.FamilyJettison ? FindShroudOwner(part) : -1;
            if (shroudOwner >= 0) return InvokeEvent(run, part, shroudOwner, SigintJettisonEvent, out detail);
            int lightsOwner = run.Option.Family == PartParityStateRules.FamilyAnimateGeneric ? FindLightsOwner(part) : -1;
            if (lightsOwner >= 0) return InvokeEvent(run, part, lightsOwner, StationScienceLightsEvent, out detail);
            foreach (int idx in run.Option.ModuleIndices)
            {
                PartModule m = idx >= 0 && idx < part.Modules.Count ? part.Modules[idx] : null;
                if (m == null) { detail = "no module at " + idx.ToString(Ic); return PartParityStateRules.ActionMissing; }
                try
                {
                    if (run.Option.ActionIsKspAction)
                    {
                        BaseAction a = m.Actions[run.Option.Action];
                        if (a == null) { detail = "no KSPAction " + run.Option.Action; return PartParityStateRules.ActionMissing; }
                        a.Invoke(new KSPActionParam(KSPActionGroup.None, KSPActionType.Activate));
                    }
                    else
                    {
                        string r = InvokeEvent(run, part, run.Option.PressModuleIndex >= 0 ? run.Option.PressModuleIndex : idx,
                            run.Option.Action, out detail);
                        if (r != PartParityStateRules.ActionInvoked) return r;
                    }
                }
                catch (Exception ex)
                {
                    detail = ex.GetType().Name + ": " + ex.Message;
                    return PartParityStateRules.ActionThrew;
                }
            }
            return PartParityStateRules.ActionInvoked;
        }

        private const string SigintJettisonEvent = "jettison";

        /// <summary>
        /// The DMagic signals dish on this part whose own button throws the shroud, or -1. The mod
        /// switches the button of <c>ModuleJettison</c> off (decompiled <c>DMSIGINT.OnStart</c>),
        /// and its own (<c>DMSIGINT.jettison</c>) also shows the dish it hides under the shroud:
        /// pressing the stock event leaves the dish hidden, which no player can do.
        /// </summary>
        private static int FindShroudOwner(Part part)
        {
            for (int i = 0; i < part.Modules.Count; i++)
                if (part.Modules[i].moduleName == ModPartModuleTable.SigintModuleName
                    && part.Modules[i].Events[SigintJettisonEvent]?.active == true) return i;
            return -1;
        }

        private const string StationScienceLightsEvent = "LightsMode";

        /// <summary>
        /// The Station Science module whose own button switches this lab's lights, or -1. The labs'
        /// <c>ModuleAnimateGeneric</c> has <c>allowManualControl = false</c>, and stock's
        /// <c>Toggle</c> then returns at once (decompiled); one press takes the lights from
        /// "auto" to "on".
        /// </summary>
        private static int FindLightsOwner(Part part)
        {
            for (int i = 0; i < part.Modules.Count; i++)
                if (Array.IndexOf(PartParityStateRules.LightsOwnerModules, part.Modules[i].GetType().Name) >= 0
                    && part.Modules[i].Events[StationScienceLightsEvent]?.active == true) return i;
            return -1;
        }

        /// <summary>One module's stock KSPEvent, recording whether the event was visible (the
        /// first one pressed).</summary>
        private static string InvokeEvent(PartParityStateRun run, Part part, int idx, string eventName, out string detail)
        {
            detail = null;
            PartModule m = idx >= 0 && idx < part.Modules.Count ? part.Modules[idx] : null;
            if (m == null) { detail = "no module at " + idx.ToString(Ic); return PartParityStateRules.ActionMissing; }
            try
            {
                if (eventName.EndsWith("()", StringComparison.Ordinal))
                {
                    var method = m.GetType().GetMethod(eventName.Substring(0, eventName.Length - 2), Type.EmptyTypes);
                    if (method == null) { detail = "no method " + eventName; return PartParityStateRules.ActionMissing; }
                    method.Invoke(m, null);
                    return PartParityStateRules.ActionInvoked;
                }
                BaseEvent e = m.Events[eventName];
                if (e == null) { detail = "no KSPEvent " + eventName; return PartParityStateRules.ActionMissing; }
                if (!run.EventVisible.HasValue) run.EventVisible = e.guiActive && e.active;
                e.Invoke();
                return PartParityStateRules.ActionInvoked;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return PartParityStateRules.ActionThrew;
            }
        }

        /// <summary>
        /// FGV's separation (D.10 S8): the engine plate's own <c>ModuleDecouple.Decouple</c>,
        /// else the leaving part's <c>Part.decouple</c> (the interstage's upper stage, the part
        /// below the engine shroud), exactly the call FGV makes. The new vessel is killed once
        /// the state is reached (<see cref="KillSeparatedVessel"/>).
        /// </summary>
        private static string PressSeparate(WaveCase wc, PartParityStateRun run, Part part, out string detail)
        {
            detail = null;
            if (run.SeparatePart == null || run.SeparatePart.vessel != wc.Real)
            {
                detail = "no part on the subject's node " + (run.SeparateNode ?? "<none>") + " of the case vessel";
                return PartParityStateRules.ActionMissing;
            }
            try
            {
                ModuleDecouple dec = run.Option.Fgv != null && run.Option.Fgv.SeparateWithDecoupler
                    ? part.FindModuleImplementing<ModuleDecouple>() : null;
                if (run.Option.Fgv != null && run.Option.Fgv.SeparateWithDecoupler && dec == null)
                {
                    detail = "no ModuleDecouple on " + part.partInfo?.name;
                    return PartParityStateRules.ActionMissing;
                }
                if (dec != null) dec.Decouple();
                else run.SeparatePart.decouple();
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: FGV separation by {(dec != null ? "ModuleDecouple.Decouple" : "Part.decouple")} " +
                    $"of '{run.SeparatePart.partInfo?.name}' pid={run.SeparatePart.persistentId.ToString(Ic)}");
                return PartParityStateRules.ActionInvoked;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return PartParityStateRules.ActionThrew;
            }
        }

        /// <summary>Kills the vessel an FGV separation made (FGV's <c>Die</c>), once. Idempotent.</summary>
        internal static void KillSeparatedVessel(WaveCase wc, PartParityStateRun run, string why)
        {
            if (run == null || run.SeparatePart == null) return;
            Vessel sv = run.SeparatePart != null ? run.SeparatePart.vessel : null;
            if (sv == null || sv == wc.Real || sv.state == Vessel.State.DEAD) return;
            run.SeparatedVessel = sv;
            try
            {
                sv.Die();
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: separated vessel '{sv.vesselName}' pid={sv.persistentId.ToString(Ic)} killed ({why})");
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, $"case {wc.CaseId}: separated vessel Die threw {ex.GetType().Name}: {ex.Message} ({why})");
            }
        }

        /// <summary>One frame of step 4 for one case: poll, then the done signal, the refused
        /// check, the timeout, and once reached the settle.</summary>
        internal static void Step(WaveCase wc)
        {
            if (PartParityFxDriver.TryStep(wc)) return;
            PartParityStateRun run = wc.State;
            Part part = wc.Real.rootPart;
            float now = Time.realtimeSinceStartup;
            if (run.Pressed) Poll(wc.Real, run);
            run.FramesSincePress++;
            bool animating = PartParitySweepRunner.AnyAnimationPlaying(part);
            bool moving = PartParitySweepRunner.AnimationMoves(wc, part, animating);
            if (run.Air && run.Pressed) PartParityAirContext.StepFull(wc, run, part, now, moving);
            if (!run.Reached)
            {
                PartParityStateObservation o = Observe(part, run.Option, out string field, out string value, run);
                // A clip held at speed 0 beside the canopy's (a docking port's bumper) plays for good.
                o.AnimationPlaying = moving;
                if (PartParityStateRules.StateReached(run.Option, o))
                {
                    KillSeparatedVessel(wc, run, "reached");
                    run.Reached = true;
                    run.ReachedRealtime = now;
                    run.ReachedUT = Planetarium.GetUniversalTime();
                    run.WaitSeconds = now - run.PressRealtime;
                    run.EndpointField = field;
                    run.EndpointValue = value;
                    ParsekLog.Verbose(Tag, $"case {wc.CaseId}: reached {run.Option.State} after " +
                        $"{run.WaitSeconds.Value.ToString("0.00", Ic)}s ({field}={value}) events={run.Sink.Events.Count.ToString(Ic)}");
                    PartParityPoseDriver.ReportFrameRate(wc);
                    PartParityPoseDriver.StandAtTarget(wc);
                }
                else if (run.FramesSincePress == PartParityStateWave.RefuseCheckFrames
                         && PartParityStateWave.PressRefused(run.SignatureBefore, Signature(part, run.Option), animating, false))
                {
                    run.ActionResult = PartParityStateRules.ActionRefused;
                    wc.Status = TestCommandPartParitySweep.SetupActionFailed;
                    wc.Detail = wc.Detail ?? "press refused: module state unchanged " +
                        PartParityStateWave.RefuseCheckFrames.ToString(Ic) + " frames later (" + field + "=" + value + ")";
                    run.Done = true;
                    ParsekLog.Warn(Tag, $"case {wc.CaseId}: {wc.Detail}");
                    return;
                }
                else if (PartParityStateRules.WaitTimedOut(Planetarium.GetUniversalTime() - run.PressUT,
                             now - run.PressRealtime, run.TimeoutSeconds))
                {
                    wc.Status = TestCommandPartParitySweep.SetupStateTimeout;
                    wc.Detail = wc.Detail ?? "never reached " + run.Option.State + " in " +
                        run.TimeoutSeconds.ToString("0.0", Ic) + " s (" + field + "=" + value + ")";
                    run.WaitSeconds = now - run.PressRealtime;
                    run.EndpointField = field;
                    run.EndpointValue = value;
                    run.Done = true;
                    ParsekLog.Warn(Tag, $"case {wc.CaseId}: {wc.Detail}");
                    return;
                }
                if (!run.Reached) return;
            }
            Settle(wc, run, part, now, animating, moving);
        }

        /// <summary>The settle after the done signal (D.1, D.3): the family's minimum (lights
        /// its lens fade lightBrightenSpeed + 0.5 s in game time, cabin lights 1 / animRate + 0.5 s,
        /// else 0.5 s) with no Animation moving the part (<see cref="PartParityAnimationHold"/>; capped at the stowed settle cap, tagged
        /// still-animating); a sun tracker's pivot still for 0.5 s (cap from its trackingSpeed,
        /// 25 s at 0.25, tagged still-tracking); an airbrake's surface still for 0.5 s (cap 5 s).</summary>
        private static void Settle(WaveCase wc, PartParityStateRun run, Part part, float now, bool animating, bool moving)
        {
            double since = now - run.ReachedRealtime;
            Transform still = run.SunTracker ? run.RealPivot : run.AirbrakeSurface;
            if (still != null) run.Samples.Add(new KeyValuePair<float, Quaternion>(now, still.localRotation));
            double min = PartParityStateRules.PostDoneSettleSeconds(run.Option.Family, run.AnimRate, run.LightBrightenSeconds);
            if (since < min) return;
            // A light's lens fades in over GAME seconds: a physics frame that runs slow must
            // not cut it short (bounded by the light settle cap the wave bound reads).
            if (run.Option.Family == PartParityStateRules.FamilyLight && !double.IsNaN(run.ReachedUT)
                && Planetarium.GetUniversalTime() - run.ReachedUT < min
                && since < PartParityStateRules.LightSettleCapSeconds) return;
            bool ends = !moving || since >= PartParitySweepPlan.MaxSettleSeconds;
            wc.Probe?.Note(wc, PartParitySettleProbe.WaitState, since, ends);
            if (!ends) return;
            if (moving) wc.StillAnimating = true;
            if (!run.HeldReleaseLogged)
            {
                run.HeldReleaseLogged = true;
                PartParitySweepRunner.LogHeldRelease(wc, PartParitySettleProbe.WaitState, animating, !moving, since);
            }
            if (still != null)
            {
                double window = run.SunTracker ? PartParityStateRules.SunTrackerWindowSeconds : PartParityStateRules.AirbrakeWindowSeconds;
                double cap = run.SunTracker ? run.TrackerCapSeconds : PartParityStateRules.AirbrakeCapSeconds;
                double delta = WindowDelta(run.Samples, now, window);
                bool settled = run.SunTracker ? PartParityStateRules.SunTrackerSettled(delta, run.TrackingSpeed) : PartParityStateRules.AirbrakeSettled(delta);
                if (!settled && since < cap) return;
                if (!settled && run.SunTracker) run.StillTracking = true;
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: {(run.SunTracker ? "sun tracker" : "airbrake surface")} " +
                    $"{(settled ? "still" : "still moving at the cap")} delta={(double.IsNaN(delta) ? "-" : delta.ToString("0.000", Ic))}deg " +
                    $"over {window.ToString("0.0", Ic)}s after {since.ToString("0.0", Ic)}s");
            }
            run.Done = true;
        }

        private static double[] Q(Quaternion q) => new double[] { q.x, q.y, q.z, q.w };

        /// <summary>The rotation in degrees between the newest sample and the newest sample at
        /// least <paramref name="window"/> s older; NaN until the window is covered.</summary>
        private static double WindowDelta(List<KeyValuePair<float, Quaternion>> samples, float now, double window)
        {
            if (samples.Count < 2) return double.NaN;
            Quaternion latest = samples[samples.Count - 1].Value;
            for (int i = samples.Count - 2; i >= 0; i--)
                if (now - samples[i].Key >= window) return PartParityStateRules.PreciseAngleDeg(Q(samples[i].Value), Q(latest));
            return double.NaN;
        }

        /// <summary>
        /// The shared pollers over the case vessel into the case's sink (D.3 step 4): every
        /// family <see cref="PartStatePoller"/> holds, with the case's own tracking sets, at the
        /// live UT, so the events are the ones the active recorder would append. Of the mod modules
        /// (<see cref="ModPartModulePoll"/>) only a module pose case polls any, its own part's poses.
        /// </summary>
        internal static void Poll(Vessel v, PartParityStateRun run)
        {
            if (v == null || run.Sets == null) return;
            double ut = Planetarium.GetUniversalTime();
            PartTrackingSets s = run.Sets;
            PartParityStateRun.PollScratch x = run.Scratch;
            PartParityPollSink sink = run.Sink;
            PartStatePoller.PollParachutes(v, s.parachuteStates, ut, sink);
            PartStatePoller.PollRealChuteCanopies(v, s.realChuteCanopyStates, ut, sink);
            PartStatePoller.PollJettisons(v, s.jettisonedShrouds, x.JettisonNameRaw, x.JettisonNameParsed, ut, sink);
            PartStatePoller.PollDeployables(v, s.brokenDeployables, s.extendedDeployables, ut, sink, run.ModPartModules);
            PartStatePoller.PollLights(v, s.lightsOn, s.blinkingLights, s.lightBlinkRates, x.LightBuffer, ut, sink);
            PartStatePoller.PollGear(v, s.deployedGear, ut, sink);
            PartStatePoller.PollCargoBays(v, s.openCargoBays, x.CargoDeployIndexIssues, x.CargoAnimationIssues,
                x.CargoClosedPositionIssues, ut, sink);
            PartStatePoller.PollLadders(v, s.deployedLadders, x.LadderMisses, ut, sink);
            PartStatePoller.PollAnimationGroups(v, s.deployedAnimationGroups, x.AnimationGroupMisses, ut, sink);
            PartStatePoller.PollAeroSurfaces(v, s.deployedAeroSurfaceModules, x.AeroSurfaceMisses, ut, sink);
            PartStatePoller.PollControlSurfaces(v, s.deployedControlSurfaceModules, x.ControlSurfaceMisses, ut, sink);
            PartStatePoller.PollRobotArmScanners(v, s.deployedRobotArmScannerModules, x.RobotArmMisses, ut, sink);
            PartStatePoller.PollAnimateHeat(v, s.animateHeatLevels, x.AnimateHeatMisses, ut, sink);
            PartStatePoller.PollAnimateGeneric(v, s.deployedAnimateGenericModules, x.AnimateGenericMisses, ut, sink,
                run.ModPartModules);
            ModPartModulePoll.Poll(v, run.ModPartModules, ModPartStateSets.From(s), ut, sink);
            PartStatePoller.PollFairings(v, s.deployedFairings, x.FairingReadFailures, ut, sink);
            PartParityPoseDriver.Follow(run, ut);
        }

        /// <summary>The stock values the family's done signal reads (D.1), plus the field and
        /// value named in the proof's endpoint.</summary>
        internal static PartParityStateObservation Observe(Part part, PartParityStateOption opt,
            out string field, out string value, PartParityStateRun run = null)
        {
            var o = new PartParityStateObservation { AnimationPlaying = PartParitySweepRunner.AnyAnimationPlaying(part) };
            field = null;
            value = null;
            if (opt.State == PartParityStateRules.StateSeparated && run != null)
            {
                o.SeparatedPartGone = run.SeparatePart == null || run.SeparatePart.vessel != part.vessel;
                field = "separated";
                value = o.SeparatedPartGone == true ? "gone" : "attached";
                return o;
            }
            PartModule m = opt.ModuleIndex >= 0 && opt.ModuleIndex < part.Modules.Count ? part.Modules[opt.ModuleIndex] : null;
            switch (opt.Family)
            {
                case PartParityStateRules.FamilyDeployable:
                    var dep = m as ModuleDeployablePart;
                    o.DeployState = dep != null ? dep.deployState.ToString() : null;
                    field = "deployState"; value = o.DeployState;
                    break;
                case PartParityStateRules.FamilyGear:
                    o.GearState = (m as ModuleWheels.ModuleWheelDeployment)?.stateString;
                    field = "stateString"; value = o.GearState;
                    break;
                case PartParityStateRules.FamilyLadder:
                case PartParityStateRules.FamilyAnimationGroup:
                case PartParityStateRules.FamilyAnimateGeneric:
                case PartParityStateRules.FamilyAirbrake:
                    o.ClassifierDeployed = Classify(opt.Family, m);
                    field = "classifier";
                    value = o.ClassifierDeployed.HasValue ? (o.ClassifierDeployed.Value ? "deployed" : "not-deployed") : "unclassified";
                    if (opt.Family == PartParityStateRules.FamilyAnimationGroup)
                    {
                        o.DeployClipDone = DeployClipDone(m as ModuleAnimationGroup);
                        if (o.DeployClipDone == false) value += "+clip-playing";
                    }
                    break;
                case PartParityStateRules.FamilyModDeploy:
                    ModPartModuleEntry mod = FindModDeploy(part, opt);
                    ModPartStateRead read = mod != null ? mod.ReadState() : ModPartStateRead.Unreadable;
                    o.ClassifierDeployed = read == ModPartStateRead.On ? true
                        : read == ModPartStateRead.Off ? false : (bool?)null;
                    o.DeployClipDone = ModDeployClipDone(part, mod);
                    field = mod?.row.stateField ?? "state";
                    value = read.ToString() + (o.DeployClipDone == false ? "+clip-playing" : string.Empty);
                    break;
                case PartParityStateRules.FamilyCargoBay:
                    var cargo = part.FindModuleImplementing<ModuleCargoBay>();
                    var anim = m as ModuleAnimateGeneric;
                    if (cargo != null && anim != null)
                    {
                        o.CargoAnimTime = anim.animTime;
                        o.CargoClosedPosition = cargo.closedPosition;
                        o.CargoDeployLimitStop = FlightRecorder.ResolveCargoBayDeployLimitStop(anim, cargo.closedPosition);
                    }
                    field = "animTime";
                    value = o.CargoAnimTime.HasValue ? o.CargoAnimTime.Value.ToString("0.000", Ic) : null;
                    break;
                case PartParityStateRules.FamilyLight:
                    var light = part.FindModuleImplementing<ModuleLight>();
                    o.LightOn = light != null ? (bool?)light.isOn : null;
                    field = "isOn"; value = o.LightOn.HasValue ? (o.LightOn.Value ? "True" : "False") : null;
                    break;
                case PartParityStateRules.FamilyCabinLight:
                    var cc = m as ModuleColorChanger;
                    o.LightOn = cc != null ? (bool?)cc.animState : null;
                    field = "animState"; value = o.LightOn.HasValue ? (o.LightOn.Value ? "True" : "False") : null;
                    break;
                case PartParityStateRules.FamilyParachute:
                    if (opt.Canopy >= 0)
                    {
                        // A RealChute canopy: its own depState (RealChute's DeploymentState).
                        o.ParachuteState = PartParityRealChute.CanopyState(part, opt.Canopy);
                        field = "depState[" + opt.Canopy.ToString(Ic) + "]"; value = o.ParachuteState;
                        break;
                    }
                    var chute = part.FindModuleImplementing<ModuleParachute>();
                    o.ParachuteState = chute != null ? chute.deploymentState.ToString() : null;
                    field = "deploymentState"; value = o.ParachuteState;
                    break;
                case PartParityStateRules.FamilyJettison:
                    foreach (int idx in opt.ModuleIndices)
                    {
                        if (!(idx >= 0 && idx < part.Modules.Count && part.Modules[idx] is ModuleJettison j)) continue;
                        o.JettisonModules++;
                        if (j.isJettisoned) o.JettisonedModules++;
                    }
                    field = "isJettisoned";
                    value = o.JettisonedModules.ToString(Ic) + "/" + o.JettisonModules.ToString(Ic);
                    break;
                case PartParityStateRules.FamilyFairing:
                    var fairing = part.FindModuleImplementing<ModuleProceduralFairing>();
                    if (fairing != null) o.FairingScalar = fairing.GetScalar;
                    field = "GetScalar";
                    value = o.FairingScalar.HasValue ? o.FairingScalar.Value.ToString("0.000", Ic) : null;
                    break;
                case PartParityStateRules.FamilyModulePose:
                    o.PoseAtTarget = PartParityPoseDriver.AtTarget(run);
                    field = opt.Pose.Press.CurrentField;
                    value = PartParityPoseRules.F(PartParityPoseDriver.Current(m, opt.Pose));
                    break;
            }
            return o;
        }

        /// <summary>An animation group's deploy clip has finished: not playing (a clip with
        /// wrap mode Once stops and rewinds) or at or past its end (ClampForever keeps
        /// playing there). Null when the module has no deploy clip.</summary>
        internal static bool? DeployClipDone(ModuleAnimationGroup ag)
        {
            AnimationState st = DeployClipState(ag);
            if (st == null) return null;
            return !ag.DeployAnimation.IsPlaying(ag.deployAnimationName) || st.normalizedTime >= 1f;
        }

        private static AnimationState DeployClipState(ModuleAnimationGroup ag)
        {
            if (ag == null || string.IsNullOrEmpty(ag.deployAnimationName) || ag.DeployAnimation == null) return null;
            return ag.DeployAnimation[ag.deployAnimationName];
        }

        /// <summary>The entry of the case's own mod module, read as the recorders read it; null when
        /// the live part has none at that index.</summary>
        private static ModPartModuleEntry FindModDeploy(Part part, PartParityStateOption opt)
            => ModPartModulePoll.DeployModules(part)?.Find(e => e.moduleIndex == opt.ModuleIndex);

        internal static string ModDeployClipName(Part part, int moduleIndex)
            => ModPartModulePoll.DeployModules(part)?.Find(e => e.moduleIndex == moduleIndex)?.deployClip;

        private static AnimationState ModDeployClipState(Part part, ModPartModuleEntry e)
        {
            if (e == null || string.IsNullOrEmpty(e.deployClip)) return null;
            // A part with several shapes has the clip on each, and the mod plays it on the shown ones only.
            AnimationState hidden = null;
            foreach (Animation an in part.FindModelAnimators(e.deployClip))
            {
                if (an == null || an[e.deployClip] == null) continue;
                if (an.gameObject.activeInHierarchy) return an[e.deployClip];
                hidden = hidden ?? an[e.deployClip];
            }
            return hidden;
        }

        /// <summary>A mod module's deploy clip stands at the row's deployed end: not playing, or
        /// playing on past it. Null when the model has no such clip.</summary>
        private static bool? ModDeployClipDone(Part part, ModPartModuleEntry e)
        {
            if (e == null) return null;
            AnimationState st = ModDeployClipState(part, e);
            return PartParityStateRules.ModDeployDone(e.row,
                e.row.pressDoneValue != null ? e.state?.ReadText(e.module) : null, st != null,
                st != null && st.enabled, st != null ? st.speed : 0f, st != null ? st.normalizedTime : 0f);
        }

        private static bool? Classify(string family, PartModule m)
        {
            if (m == null) return null;
            bool ok, deployed;
            switch (family)
            {
                case PartParityStateRules.FamilyLadder:
                    ok = FlightRecorder.TryClassifyRetractableLadderState(m, out deployed, out _);
                    break;
                case PartParityStateRules.FamilyAnimationGroup:
                    ok = FlightRecorder.TryClassifyAnimationGroupState(m, out deployed, out _);
                    break;
                case PartParityStateRules.FamilyAirbrake:
                    ok = FlightRecorder.TryClassifyAeroSurfaceState(m, out deployed, out _);
                    break;
                default:
                    var ag = m as ModuleAnimateGeneric;
                    if (ag == null) return null;
                    ok = FlightRecorder.TryClassifyAnimateGenericState(ag, out deployed, out _);
                    break;
            }
            return ok ? (bool?)deployed : null;
        }

        /// <summary>The pressed modules' KSPField values and the part's Animation play state,
        /// one string (the refused-press check compares two of them).</summary>
        internal static string Signature(Part part, PartParityStateOption opt)
        {
            var sb = new StringBuilder();
            foreach (int idx in opt.ModuleIndices)
            {
                PartModule m = idx >= 0 && idx < part.Modules.Count ? part.Modules[idx] : null;
                if (m == null || m.Fields == null) continue;
                sb.Append('[').Append(idx.ToString(Ic)).Append(']');
                for (int i = 0; i < m.Fields.Count; i++)
                {
                    BaseField f = m.Fields[i];
                    object v = null;
                    try { v = f.GetValue(m); } catch (Exception) { v = "<throws>"; }
                    sb.Append(f.name).Append('=').Append(v != null ? Convert.ToString(v, Ic) : "null").Append(';');
                }
            }
            foreach (Animation an in part.GetComponentsInChildren<Animation>(true))
            {
                if (an == null) continue;
                foreach (AnimationState st in an)
                    if (st != null) sb.Append(st.name).Append('@').Append(st.normalizedTime.ToString("0.000", Ic)).Append(';');
            }
            // A RealChute canopy's state lives on its Parachute object, not in a KSPField.
            if (opt.Canopy >= 0)
                sb.Append("depState[").Append(opt.Canopy.ToString(Ic)).Append("]=")
                  .Append(PartParityRealChute.CanopyState(part, opt.Canopy) ?? "null").Append(';');
            // Ferram keeps its spoiler's target and its brake flag outside the KSPFields.
            if (opt.Pose != null && opt.ModuleIndex < part.Modules.Count)
                sb.Append(PartParityPoseRules.DescribeTarget(part.Modules[opt.ModuleIndex], opt.Pose));
            return sb.ToString();
        }

        /// <summary>The longest Animation clip of the part and its play speed (the state
        /// timeout reads them); NaN when the part has none.</summary>
        private static void ReadAnimation(Part part, out double clip, out double speed)
        {
            clip = double.NaN;
            speed = 1.0;
            foreach (Animation an in part.GetComponentsInChildren<Animation>(true))
            {
                if (an == null) continue;
                foreach (AnimationState st in an)
                {
                    if (st == null || !(st.length > 0f)) continue;
                    if (double.IsNaN(clip) || st.length > clip)
                    {
                        clip = st.length;
                        speed = st.speed != 0f ? st.speed : 1.0;
                    }
                }
            }
        }

        private static Transform FindNamedTransform(Part part, PartModule m, string fieldName)
        {
            string name = m != null ? PartParitySkinRules.ReadStringMember(m, fieldName) : null;
            return string.IsNullOrEmpty(name) ? null : part.FindModelTransform(name);
        }

        // =====================================================================================
        // the ghosts (D.5) and the case's renderers
        // =====================================================================================

        /// <summary>
        /// The state half of the case preparation (design 4.2 with D.5): the real renderer
        /// records read AFTER the state is reached (the context fillers and, once jettisoned,
        /// the thrown shroud left out and hidden), then the three ghosts: the event route (the
        /// stowed snapshot, the stowed seeds and the polled events, primed past the clip, then
        /// stepped for a sun tracker), the start route (the deployed snapshot, its start seeds,
        /// primed at its first frame and read there, then stepped) and the stowed reference;
        /// each placed at the real part, kept out of physics and read back through
        /// <see cref="PartParityStateRules.GhostStateReached"/>. A context case with no press
        /// builds only its one ghost (two atlas rows).
        /// </summary>
        internal static void Prepare(StepContext ctx, WaveCase wc)
        {
            PartParityStateRun run = wc.State;
            Part part = wc.Real.rootPart;
            Transform partT = part.transform;
            wc.Skin = PartParitySkinRules.NewProof(wc.SkinOption, wc.RealVariant, wc.Entry?.B9Modules);
            wc.Skin.Real = PartParityCaseAuthoring.LiveSkinName(part, wc.Skin, out string realMember);
            wc.SkinRealMember = realMember;

            ClassifyReal(wc, null, out List<Renderer> realShown, out List<Renderer> realHidden);
            run.ContextHidden = 0;
            run.DebrisHidden = 0;
            foreach (Renderer r in realHidden)
            {
                if (IsUnderAny(r.transform, run.JettisonTransforms)) run.DebrisHidden++;
                else run.ContextHidden++;
            }
            var recordRenderers = new List<Renderer>();
            wc.RealRecords = PartParityCaseCapture.Records(partT, realShown, wc.RealLayers, recordRenderers,
                GhostVisualBuilder.GetDepthMaskTransformNames(part.partInfo?.partConfig));
            int rehomed = RehomeJettisonPaths(part, run.JettisonTransforms, wc.RealRecords, recordRenderers);
            if (rehomed > 0)
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: {rehomed.ToString(Ic)} real record path(s) of a reparented shroud read at their prefab path");

            uint subjectPid = part.persistentId;
            if (run.NoGhosts)
            {
                // ctl-ghost-absent of an FX run: the real side only.
                wc.GhostRecords = new List<PartParityRendererRecord>();
                FrameState(wc, run);
                ParsekLog.Verbose(Tag, $"case {wc.CaseId}: no ghost built (ctl-ghost-absent) realRenderers={wc.RealRecords.Count.ToString(Ic)}");
                return;
            }
            var events = new List<PartEvent>(run.StowedSeeds);
            var eventUTs = new List<double>();
            if (!run.DropEvents)
                foreach (PartEvent e in run.Sink.Events) { events.Add(e); eventUTs.Add(e.ut); }

            // The event route: the stowed snapshot after the real part moved on.
            string name = "ParsekPartParity_" + wc.CaseId;
            if (!GhostCoOrbitalRig.TryBuildGhostFromSnapshot(run.StowedSnapshot?.CreateCopy(), NewRecId(), name,
                    events, wc.Real.vesselName, wc.Real.persistentId, run.SeedUT, out GhostCoOrbitalRig.LiveGhost evGhost, out string fail))
            {
                wc.Flags.Add(PartParityCaseCapture.FlagGhostNotBuilt);
                wc.Detail = wc.Detail ?? "event route: " + fail;
            }
            else
            {
                wc.Ghost = evGhost;
                double clip = run.Option?.Pose != null
                    ? PartParityPoseDriver.GhostRunSeconds(evGhost.State, subjectPid, run.Option.Pose)
                    : ClampedClip(evGhost.State, subjectPid, run.Option?.ModuleIndex ?? 0);
                List<double> primes = run.FourRows
                    ? PartParityStateWave.EventRoutePrimeUTs(run.SeedUT, eventUTs, clip, run.SunTracker,
                        wc.Fx?.Option != null && wc.Fx.Option.DiscSwapSeconds > 0.0 ? Planetarium.GetUniversalTime() : double.NaN)
                    : new List<double> { run.SeedUT };
                Place(evGhost, partT);
                TellPlanet(wc, run, evGhost);
                wc.SeedEvents = events.Count;
                foreach (double ut in primes) wc.SeedApplied = GhostCoOrbitalRig.ApplySeedPrefix(evGhost, ut);
                run.GhostEvent = run.FourRows ? OutcomeOf(run, evGhost.State, subjectPid) : null;
                if (run.Option != null && run.Option.Canopy >= 0 && GhostPlaybackLogic.TryGetParachuteInfo(
                        evGhost.State.parachuteInfos, subjectPid, run.Option.Canopy, out ParachuteGhostInfo canopyInfo))
                    PartParityRealChute.LogCanopyPoses(wc.CaseId, part, run.Option.Canopy, canopyInfo);
                ConfigNode snapPart = evGhost.Snapshot != null ? evGhost.Snapshot.GetNode("PART") : null;
                PartParityCaseCapture.RecordSkinProof(wc, snapPart, evGhost.Build);
                SplitGhost(evGhost, run.FillerPids, run.EventShown, run.GhostHidden);
                wc.GhostRenderers = new List<Renderer>(run.EventShown);
                wc.GhostRecords = PartParityCaseCapture.Records(partT, run.EventShown, wc.GhostLayers, null);
                wc.GhostRootOffsetM = GhostPartOffset(evGhost.Build.root.transform, subjectPid, partT);
                if (wc.GhostRootOffsetM.HasValue && wc.GhostRootOffsetM.Value > PartParityCaseCapture.GhostRootOffsetToleranceM)
                    wc.Flags.Add(PartParityCaseCapture.FlagGhostRootOffset);
            }
            if (wc.GhostRecords == null) wc.GhostRecords = new List<PartParityRendererRecord>();

            if (run.FourRows)
            {
                BuildStartGhost(wc, run, partT, subjectPid, name);
                BuildStowedGhost(wc, run, partT, subjectPid, name);
                ReadSunTracker(wc, run, part);
            }
            FrameState(wc, run);
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: state ghosts event={run.GhostEvent ?? "-"} start={run.GhostStart ?? "-"} " +
                $"stowed={(run.StowedGhost != null ? "built" : "-")} startFirstFrame={(run.StartFirstFrameAtTarget.HasValue ? (run.StartFirstFrameAtTarget.Value ? "at-target" : "not-at-target") : "-")} " +
                $"events={(run.DropEvents ? "dropped" : run.Sink.Events.Count.ToString(Ic))} contextHidden={run.ContextHidden.ToString(Ic)} " +
                $"debrisHidden={run.DebrisHidden.ToString(Ic)} realRenderers={wc.RealRecords.Count.ToString(Ic)} " +
                $"ghostRenderers={wc.GhostRecords.Count.ToString(Ic)}");
        }

        private static void BuildStartGhost(WaveCase wc, PartParityStateRun run, Transform partT, uint subjectPid, string name)
        {
            Vessel v = wc.Real;
            ConfigNode deployed = FlightRecorder.TryBackupSnapshot(v);
            var sets = new PartTrackingSets();
            PartStateSeeder.SeedPartStates(v, sets, FlightRecorder.CacheEngineModules(v),
                FlightRecorder.CacheRcsModules(v), logTag: Tag);
            double t1 = Planetarium.GetUniversalTime();
            List<PartEvent> seeds = PartStateSeeder.EmitSeedEvents(sets, PartNames(v), t1, Tag, v);
            if (!GhostCoOrbitalRig.TryBuildGhostFromSnapshot(deployed, NewRecId(), name + "_start", seeds,
                    v.vesselName, v.persistentId, t1, out GhostCoOrbitalRig.LiveGhost g, out string fail))
            {
                wc.Flags.Add(PartParityCaseCapture.FlagGhostNotBuilt + ":start");
                wc.Detail = wc.Detail ?? "start route: " + fail;
                return;
            }
            run.StartGhost = g;
            // The seeds say that an engine burns, not since when: as after a separation, the row before
            // (the event route's own events) holds the ignition.
            var before = new Recording { RecordingId = NewRecId(), ExplicitStartUT = run.SeedUT, ExplicitEndUT = t1 };
            before.PartEvents.AddRange(run.StowedSeeds);
            before.PartEvents.AddRange(run.Sink.Events);
            GhostPlaybackLogic.BindEngineEdges(g.State, g.Recording, null, r => r == g.Recording ? before : null);
            Place(g, partT);
            TellPlanet(wc, run, g);
            List<double> primes = PartParityStateWave.StartRoutePrimeUTs(t1, run.SunTracker);
            GhostCoOrbitalRig.ApplySeedPrefix(g, primes[0]);
            run.StartFirstFrameAtTarget = OutcomeOf(run, g.State, subjectPid) == PartParityStateRules.GhostApplied;
            Transform pivot = GhostPivot(g.State, subjectPid, run.Option.ModuleIndex);
            if (pivot != null) run.SunStartFirstFrameDeg = PivotAngle(g.State, subjectPid, run.Option.ModuleIndex, pivot.localRotation);
            for (int i = 1; i < primes.Count; i++) GhostCoOrbitalRig.ApplySeedPrefix(g, primes[i]);
            run.GhostStart = OutcomeOf(run, g.State, subjectPid);
            SplitGhost(g, run.FillerPids, run.StartShown, run.GhostHidden);
            run.StartRecords = PartParityCaseCapture.Records(partT, run.StartShown, run.StartLayers, null);
            run.StructureStart = PartParityStructure.Diff(wc.RealRecords, run.StartRecords);
            StampCanopy(wc, run.StructureStart, "start");
        }

        /// <summary>An air case's canopy lever arms on one route's structure (design D.4).</summary>
        internal static void StampCanopy(WaveCase wc, PartParityStructureDiff diff, string route)
        {
            PartParityStateRun run = wc?.State;
            if (run == null || !run.Air || diff == null || run.CanopyPivotLocal == null) return;
            int n = PartParityStructure.StampCanopyPivotDistances(diff, wc.RealRecords, run.CanopyTransform, run.CanopyPivotLocal);
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: canopy lever arms route={route} transform={run.CanopyTransform} " +
                $"entries={n.ToString(Ic)} of transformDiffers={diff.TransformDiffers.Count.ToString(Ic)}");
        }

        private static void BuildStowedGhost(WaveCase wc, PartParityStateRun run, Transform partT, uint subjectPid, string name)
        {
            if (!GhostCoOrbitalRig.TryBuildGhostFromSnapshot(run.StowedSnapshot?.CreateCopy(), NewRecId(), name + "_stowed",
                    new List<PartEvent>(run.StowedSeeds), wc.Real.vesselName, wc.Real.persistentId, run.SeedUT,
                    out GhostCoOrbitalRig.LiveGhost g, out string fail))
            {
                wc.Flags.Add(PartParityCaseCapture.FlagGhostNotBuilt + ":stowed");
                wc.Detail = wc.Detail ?? "stowed reference: " + fail;
                return;
            }
            run.StowedGhost = g;
            Place(g, partT);
            GhostCoOrbitalRig.ApplySeedPrefix(g, run.SeedUT);
            SplitGhost(g, run.FillerPids, run.StowedShown, run.GhostHidden);
            run.StowedRecords = PartParityCaseCapture.Records(partT, run.StowedShown, run.StowedLayers, null);
        }

        /// <summary>The sun tracker's angles from its neutral pose (the stowed reference
        /// ghost's pivot neutral rotation), degrees: the real pivot, the event route's pivot
        /// after its steps (the start route's first frame is read in its build).</summary>
        private static void ReadSunTracker(WaveCase wc, PartParityStateRun run, Part part)
        {
            if (!run.SunTracker || run.StowedGhost == null) return;
            uint pid = part.persistentId;
            SunTrackingGhostInfo neutral = SunInfo(run.StowedGhost.State, pid, run.Option.ModuleIndex);
            if (neutral == null || neutral.pivotTransform == null) return;
            Transform realPivot = run.RealPivot ?? part.FindModelTransform(neutral.pivotTransform.name);
            if (realPivot != null) run.SunTargetDeg = Quaternion.Angle(neutral.neutralRotation, realPivot.localRotation);
            Transform evPivot = wc.Ghost != null ? GhostPivot(wc.Ghost.State, pid, run.Option.ModuleIndex) : null;
            if (evPivot != null) run.SunEventDeg = Quaternion.Angle(neutral.neutralRotation, evPivot.localRotation);
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: sun tracker targetDeg={Fmt(run.SunTargetDeg)} eventDeg={Fmt(run.SunEventDeg)} " +
                $"startFirstFrameDeg={Fmt(run.SunStartFirstFrameDeg)}");
        }

        private static string Fmt(double? d) => d.HasValue ? d.Value.ToString("0.0", Ic) : "-";

        private static double? PivotAngle(GhostPlaybackState state, uint pid, int moduleIndex, Quaternion local)
        {
            SunTrackingGhostInfo s = SunInfo(state, pid, moduleIndex);
            return s != null ? (double?)Quaternion.Angle(s.neutralRotation, local) : null;
        }

        /// <summary>The tracker of the pressed module, else the part's first one.</summary>
        private static SunTrackingGhostInfo SunInfo(GhostPlaybackState state, uint pid, int moduleIndex)
        {
            List<SunTrackingGhostInfo> list = state?.synthesizedMotionInfos?.sunTrackers;
            if (list == null) return null;
            SunTrackingGhostInfo first = null;
            foreach (var s in list)
            {
                if (s == null || s.partPersistentId != pid) continue;
                if (s.moduleIndex == moduleIndex) return s;
                if (first == null) first = s;
            }
            return first;
        }

        private static Transform GhostPivot(GhostPlaybackState state, uint pid, int moduleIndex)
            => SunInfo(state, pid, moduleIndex)?.pivotTransform;

        internal static string NewRecId() => "pp-" + Guid.NewGuid().ToString("N").Substring(0, 8);

        /// <summary>Names the planet on the ghost of a part with a tracker, as playback does every
        /// frame: a tracker that turns to the planet the ship is at holds still without it
        /// (<c>GhostPlaybackLogic.ResolveTrackingBody</c>).</summary>
        private static void TellPlanet(WaveCase wc, PartParityStateRun run, GhostCoOrbitalRig.LiveGhost g)
        {
            if (run.SunTracker && wc.Real.mainBody != null) g.State.lastInterpolatedBodyName = wc.Real.mainBody.name;
        }

        internal static void Place(GhostCoOrbitalRig.LiveGhost g, Transform partT)
        {
            GameObject root = g.Build.root;
            root.transform.SetParent(partT, false);
            root.transform.localPosition = Vector3.zero;
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;
            root.SetActive(true);
            GhostCoOrbitalRig.NeutralisePhysics(root, out int _, out int _);
        }

        /// <summary>The ghost's deployable clip for the subject part, clamped the way playback
        /// clamps it (the 3 s default when the ghost has no deployable info). A part with several
        /// deploy modules answers for the option's own module.</summary>
        internal static double ClampedClip(GhostPlaybackState state, uint pid, int moduleIndex)
        {
            if (GhostPlaybackLogic.FindDeployableClip(state, pid, moduleIndex) is DeployableGhostInfo d)
                return GhostPlaybackLogic.ClampDeployableClipSeconds(d.clipLengthSeconds);
            // A chute grows each stage from its event over stock's clip time, so the event route
            // is primed after the longer stage has opened (a RealChute part: its slowest canopy).
            double fallback = GhostPlaybackLogic.ClampDeployableClipSeconds(0f);
            if (state?.parachuteInfos == null) return fallback;
            double longest = double.NaN;
            for (int c = 0; c < MaxCanopiesRead; c++)
            {
                if (!GhostPlaybackLogic.TryGetParachuteInfo(state.parachuteInfos, pid, c, out ParachuteGhostInfo pc) || pc == null)
                    break;
                double s = GhostPlaybackLogic.ParachuteSettleSeconds(pc, fallback);
                if (double.IsNaN(longest) || s > longest) longest = s;
                if (!pc.isRealChute) break;
            }
            return double.IsNaN(longest) ? fallback : longest;
        }

        /// <summary>The canopies of one part the ghost reads look at (RealChute parts carry one
        /// or two; the info key holds up to 256).</summary>
        private const int MaxCanopiesRead = 16;

        private static string OutcomeOf(PartParityStateRun run, GhostPlaybackState state, uint pid)
        {
            if (run.GhostOutcomeOverride != null) return run.GhostOutcomeOverride(state, pid);
            PartParityGhostStateInput g = ReadGhostInput(run.Option, state, pid);
            if (!run.RealPoseMoved.HasValue) run.RealPoseMoved = ReadRealPoseMoved(run);
            g.PoseSampled = PartParityStateRules.DeployablePoseShown(run.Option, g.PoseSampled, run.RealPoseMoved,
                GhostPivot(state, pid, run.Option.ModuleIndex) != null);
            return PartParityStateRules.GhostStateReached(run.Option, g);
        }

        /// <summary>The ghost's own playback state for the case's family, read-only (D.5).</summary>
        internal static PartParityGhostStateInput ReadGhostInput(PartParityStateOption opt, GhostPlaybackState state, uint pid)
        {
            var g = new PartParityGhostStateInput();
            if (state == null || opt == null) return g;
            switch (opt.Family)
            {
                case PartParityStateRules.FamilyLight:
                case PartParityStateRules.FamilyCabinLight:
                    ModLampGhostInfo lamp = GhostPlaybackLogic.ModLampOf(state, pid, 0);
                    if (lamp != null)
                    {
                        g.HasInfo = true;
                        g.On = lamp.on;
                        break;
                    }
                    bool has = opt.Family == PartParityStateRules.FamilyLight
                        ? state.lightInfos != null && state.lightInfos.ContainsKey(pid)
                        : HasCabinLight(state, pid);
                    g.HasInfo = has;
                    if (state.lightPlaybackStates != null && state.lightPlaybackStates.TryGetValue(pid, out LightPlaybackState lp) && lp != null)
                        g.On = lp.isOn;
                    else
                        g.On = false;
                    break;
                case PartParityStateRules.FamilyParachute:
                    if (state.parachuteInfos != null && GhostPlaybackLogic.TryGetParachuteInfo(state.parachuteInfos, pid,
                            Math.Max(0, opt.Canopy), out ParachuteGhostInfo pc) && pc != null)
                    {
                        g.HasInfo = true;
                        g.PoseSampled = pc.canopyTransform != null && (opt.State != PartParityStateRules.StateSemi || pc.semiDeployedSampled);
                        g.ParachuteApplied = CanopyWord(pc);
                    }
                    break;
                case PartParityStateRules.FamilyJettison:
                    if (state.jettisonInfos != null && state.jettisonInfos.TryGetValue(pid, out JettisonGhostInfo j) && j?.jettisonTransforms != null)
                    {
                        g.HasInfo = true;
                        foreach (Transform t in j.jettisonTransforms)
                        {
                            if (t == null) continue;
                            g.JettisonTransforms++;
                            if (!t.gameObject.activeSelf) g.JettisonHidden++;
                        }
                        g.PoseSampled = g.JettisonTransforms > 0;
                    }
                    break;
                case PartParityStateRules.FamilyFairing:
                    if (state.fairingInfos != null && state.fairingInfos.TryGetValue(pid, out FairingGhostInfo fi) && fi != null)
                    {
                        // The shell: gone (built from a deployed snapshot) or hidden by the
                        // jettison applier reads as deployed.
                        g.HasInfo = true;
                        g.On = fi.fairingMeshObject == null || !fi.fairingMeshObject.activeSelf;
                    }
                    break;
                case PartParityStateRules.FamilyModulePose:
                    return PartParityPoseDriver.ReadGhost(state, pid, opt.Pose);
                default:
                    if (GhostPlaybackLogic.FindDeployableClip(state, pid, opt.ModuleIndex) is DeployableGhostInfo d)
                    {
                        g.HasInfo = true;
                        // A KSPWheel gear folds by its own pose, with no clip to sample.
                        g.PoseSampled = GhostPlaybackLogic.HasDeployablePose(d)
                            || GhostPlaybackLogic.FindFoldingKspWheel(state, pid) != null;
                        g.DeployFraction = d.deployFraction;
                        g.CurrentDeployed = d.currentDeployed;
                        g.TransitionActive = d.transitionActive;
                    }
                    else if (GhostPlaybackLogic.HasDeployDrivenLoop(state, pid))
                    {
                        // An animation group with no deploy clip (the orbital scanner): its
                        // deployed state is its running loop.
                        bool running = DeployDrivenLoopRunning(state, pid);
                        g.HasInfo = true;
                        g.PoseSampled = true;
                        g.DeployFraction = running ? 1f : 0f;
                        g.CurrentDeployed = running;
                        g.TransitionActive = false;
                    }
                    break;
            }
            return g;
        }

        private static bool DeployDrivenLoopRunning(GhostPlaybackState state, uint pid)
        {
            List<ConverterLoopGhostInfo> loops = state?.synthesizedMotionInfos?.converterLoops;
            if (loops == null) return false;
            foreach (var l in loops)
                if (l != null && l.followsDeploy && l.partPersistentId == pid && l.active) return true;
            return false;
        }

        private static bool HasCabinLight(GhostPlaybackState state, uint pid)
        {
            if (state.colorChangerInfos == null || !state.colorChangerInfos.TryGetValue(pid, out List<ColorChangerGhostInfo> list) || list == null)
                return false;
            foreach (var c in list) if (c != null && c.isCabinLight) return true;
            return false;
        }

        private static string CanopyWord(ParachuteGhostInfo pc)
        {
            if (pc.canopyTransform == null) return null;
            Vector3 s = pc.canopyTransform.localScale;
            bool fullScale = (s - pc.deployedCanopyScale).sqrMagnitude < 1e-6f;
            bool fullBones = CanopyBonesAt(pc, CanopyPoseStage.Deployed);
            bool semiScale = (s - pc.semiDeployedCanopyScale).sqrMagnitude < 1e-6f;
            bool semiBones = CanopyBonesAt(pc, CanopyPoseStage.SemiDeployed);
            string word = ClassifyCanopyStage(fullScale, fullBones, pc.semiDeployedSampled, semiScale, semiBones);
            return pc.isRealChute
                ? ResolveRealChuteCanopyTie(word, fullScale && fullBones,
                    pc.semiDeployedSampled && semiScale && semiBones, pc.shownStage)
                : word;
        }

        /// <summary>
        /// A RealChute canopy whose semi and full poses are the same scale (RealChute's module
        /// scale sets both, and a clip that moves no bone leaves nothing else to tell them
        /// apart) matches both stages; the stage the ghost applied
        /// (<c>ParachuteGhostInfo.shownStage</c>) then names it. Any other reading keeps
        /// <paramref name="classified"/> (<see cref="ClassifyCanopyStage"/>'s word).
        /// </summary>
        internal static string ResolveRealChuteCanopyTie(string classified, bool matchesFull, bool matchesSemi,
            CanopyPoseStage shownStage)
        {
            if (!(matchesFull && matchesSemi)) return classified;
            switch (shownStage)
            {
                case CanopyPoseStage.SemiDeployed: return PartParityStateRules.StateSemi;
                case CanopyPoseStage.Deployed: return PartParityStateRules.StateFull;
                default: return classified;
            }
        }

        /// <summary>
        /// The canopy stage a ghost canopy shows, from whether its root scale and its animated
        /// bones (a rigged canopy such as ReStock's, whose root keeps one scale while the bones
        /// open it) sit at each stage's sampled pose. A stage matches only when both do; when
        /// both stages match (no bones and one scale), the deployed reading wins.
        /// </summary>
        internal static string ClassifyCanopyStage(bool fullScale, bool fullBones,
            bool semiSampled, bool semiScale, bool semiBones)
        {
            bool full = fullScale && fullBones;
            bool semi = semiSampled && semiScale && semiBones;
            if (full) return PartParityStateRules.StateFull;
            if (semi) return PartParityStateRules.StateSemi;
            return PartParityStateRules.StateStowed;
        }

        /// <summary>True when every animated canopy bone sits at its pose for
        /// <paramref name="stage"/> (none to check reads true).</summary>
        private static bool CanopyBonesAt(ParachuteGhostInfo pc, CanopyPoseStage stage)
        {
            if (pc.canopyBones == null) return true;
            foreach (CanopyBonePose b in pc.canopyBones)
            {
                if (b?.bone == null) continue;
                if (!GhostPlaybackLogic.TrySelectCanopyBonePose(b, stage, out Vector3 pos, out Quaternion rot, out Vector3 scale))
                    continue;
                if ((b.bone.localPosition - pos).sqrMagnitude > 1e-6f) return false;
                if ((b.bone.localScale - scale).sqrMagnitude > 1e-6f) return false;
                if (Mathf.Abs(Quaternion.Dot(b.bone.localRotation, rot)) < 0.99999f) return false;
            }
            return true;
        }

        /// <summary>A ghost's renderers, split: the subject's shown, a context filler's
        /// (<c>ghost_part_&lt;fillerPid&gt;</c>) hidden.</summary>
        internal static void SplitGhost(GhostCoOrbitalRig.LiveGhost g, List<uint> fillerPids, List<Renderer> shown, List<Renderer> hidden)
        {
            var fillerRoots = new List<Transform>();
            Transform root = g.Build.root.transform;
            foreach (uint pid in fillerPids)
            {
                Transform t = FindChildNamed(root, PartParityStructure.GhostPartSegmentPrefix + pid.ToString(Ic));
                if (t != null) fillerRoots.Add(t);
            }
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                if (IsUnderAny(r.transform, fillerRoots)) hidden.Add(r);
                else shown.Add(r);
            }
        }

        internal static Transform FindChildNamed(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private static bool IsUnderAny(Transform t, List<Transform> roots)
        {
            foreach (Transform r in roots)
                if (r != null && t.IsChildOf(r)) return true;
            return false;
        }

        private static double? GhostPartOffset(Transform ghostRoot, uint subjectPid, Transform partT)
        {
            Transform t = FindChildNamed(ghostRoot, PartParityStructure.GhostPartSegmentPrefix + subjectPid.ToString(Ic));
            return t != null ? (double?)(t.position - partT.position).magnitude : null;
        }

        /// <summary>
        /// The real side's renderers for a state case: the subject part's own (a context
        /// filler's left out), plus its jettison transforms wherever stock parented them (a
        /// fairing shroud moves to the part below it, a thrown one is free). Once jettisoned,
        /// those are hidden (thrown debris); before, they are part of the subject. Everything
        /// left out is returned in <paramref name="hidden"/>, so the capture forces it off.
        /// </summary>
        internal static void ClassifyReal(WaveCase wc, List<Transform> excludeRoots, out List<Renderer> shown, out List<Renderer> hidden)
        {
            PartParityStateRun run = wc.State;
            Part part = wc.Real.rootPart;
            bool jettisoned = PartParityStateRules.ThrowsJettisonTransforms(run.Option);
            shown = new List<Renderer>();
            hidden = new List<Renderer>();
            var seen = new HashSet<Renderer>();
            var candidates = new List<Renderer>(part.GetComponentsInChildren<Renderer>(true));
            foreach (Part p in wc.Real.parts)
                if (p != null && p != part) candidates.AddRange(p.GetComponentsInChildren<Renderer>(true));
            foreach (Transform jt in run.JettisonTransforms)
                if (jt != null) candidates.AddRange(jt.GetComponentsInChildren<Renderer>(true));
            foreach (Renderer r in candidates)
            {
                if (r == null || !seen.Add(r)) continue;
                if (excludeRoots != null && IsUnderAny(r.transform, excludeRoots)) continue;
                bool underJettison = IsUnderAny(r.transform, run.JettisonTransforms);
                Part owner = r.GetComponentInParent<Part>();
                bool keep = underJettison ? !jettisoned : owner == part;
                if (keep) shown.Add(r); else hidden.Add(r);
            }
        }

        /// <summary>
        /// Stock parents a fairing-type shroud to the part on its bottom node
        /// (<c>ModuleJettison.SetupJettisonState</c>), so the real record path of a stacked
        /// shroud runs through the filler (<c>fuelTankSmallFlat/fairing</c>) while the ghost keeps
        /// it at its prefab place (<c>model/liquidEngine/fairing</c>): every record under a
        /// jettison transform that left the subject is given the transform's prefab path plus
        /// its own remainder, so the structural diff pairs it. Returns how many were rewritten.
        /// </summary>
        private static int RehomeJettisonPaths(Part part, List<Transform> jettison,
            List<PartParityRendererRecord> records, List<Renderer> renderers)
        {
            int n = 0;
            Part prefab = part.partInfo?.partPrefab;
            if (prefab == null || records == null || renderers == null) return 0;
            foreach (Transform jt in jettison)
            {
                if (jt == null || jt.GetComponentInParent<Part>() == part) continue;
                Transform home = prefab.FindModelTransform(PartStatePoller.ShroudNameOf(jt.name));
                if (home == null) continue;
                string prefix = PartParityCaseCapture.RelativePath(prefab.transform, home);
                for (int i = 0; i < records.Count && i < renderers.Count; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null || !r.transform.IsChildOf(jt)) continue;
                    string rest = PartParityCaseCapture.RelativePath(jt, r.transform);
                    records[i].Path = PartParityStructure.NormalizePath(
                        string.IsNullOrEmpty(rest) ? prefix : prefix + "/" + rest);
                    n++;
                }
            }
            return n;
        }

        /// <summary>The framing of a state case: the stowed rule over real and the event-route
        /// ghost, the shared box widened to every built ghost's rendered bounds, the culling
        /// mask over every side's layers.</summary>
        private static void FrameState(WaveCase wc, PartParityStateRun run)
        {
            PartParityCaseCapture.Frame(wc);
            bool grown = false;
            foreach (var recs in new[] { run.StartRecords, run.StowedRecords })
            {
                if (recs == null) continue;
                foreach (var r in recs)
                    if (r != null && r.Rendered) { wc.Shared.Encapsulate(PartParityFramingRule.BoundsOf(r)); grown = true; }
            }
            if (grown) wc.OrthoSize = PartParityCaptureMath.OrthoSize(wc.Shared.Extents());
            int mask = wc.CullingMask;
            foreach (int l in run.StartLayers) mask |= 1 << l;
            foreach (int l in run.StowedLayers) mask |= 1 << l;
            wc.CullingMask = mask;
        }

        // =====================================================================================
        // one view (D.5: N sides)
        // =====================================================================================

        /// <summary>One view of a state case: four sides (real, event route, start route,
        /// stowed reference) or two for a context case, every other renderer forced off, the
        /// context fillers and the thrown debris forced off on every side.</summary>
        internal static void CaptureView(StepContext ctx, WaveCase wc, string view)
        {
            PartParityStateRun run = wc.State;
            Part part = wc.Real.rootPart;
            var ghostRoots = new List<Transform>();
            foreach (var g in new[] { wc.Ghost, run.StartGhost, run.StowedGhost, wc.Fx?.BrokenGhost })
                if (g?.Build?.root != null) ghostRoots.Add(g.Build.root.transform);
            ClassifyReal(wc, ghostRoots, out List<Renderer> realShown, out List<Renderer> realHidden);
            var all = new List<Renderer>(realShown);
            all.AddRange(realHidden);
            all.AddRange(run.EventShown);
            all.AddRange(run.StartShown);
            all.AddRange(run.StowedShown);
            all.AddRange(run.GhostHidden);
            var sides = new List<IList<Renderer>> { realShown, run.EventShown };
            if (run.FourRows) { sides.Add(run.StartShown); sides.Add(run.StowedShown); }
            if (wc.Fx != null)
            {
                // The body picture of an FX case: effects hidden (they are measured alone), and
                // every other renderer in the scene, so no neighbour's plume or host shows (E.3).
                all.AddRange(PartParityFxDriver.HideSet());
                bool empty = wc.Fx.Control == TestCommandPartParitySweep.ControlEmpty;
                for (int i = 0; i < sides.Count; i++)
                    sides[i] = empty ? new List<Renderer>() : PartParityFxDriver.BodyOnly(sides[i]);
            }

            PartParityViewShot shot = ctx.Capture.CaptureSides(part.transform, wc.Shared, wc.OrthoSize, view,
                all, sides, wc.CullingMask);
            if (shot.Error != null)
            {
                wc.Flags.Add(PartParityCaseCapture.FlagCaptureErrorPrefix + view);
                wc.Detail = wc.Detail ?? view + ": " + shot.Error;
                ParsekLog.Warn(Tag, $"case {wc.CaseId} view {view}: capture error {shot.Error}");
                return;
            }
            int tile = ctx.Capture.Tile;
            PartParityViewMeasures m = PartParityMetrics.Measure(shot.Real, shot.Ghost, tile, tile, shot.ProjectedBoxAreaPx);
            bool border = m.TouchesBorderReal || m.TouchesBorderGhost;
            var record = new PartParityViewRecord
            {
                View = view, Measures = m, RealMatte = shot.RealMatte, GhostMatte = shot.GhostMatte,
            };
            if (run.FourRows)
            {
                PartParityViewMeasures start = PartParityMetrics.Measure(shot.Sides[0], shot.Sides[2], tile, tile, shot.ProjectedBoxAreaPx);
                PartParityViewMeasures stowed = PartParityMetrics.Measure(shot.Sides[0], shot.Sides[3], tile, tile, shot.ProjectedBoxAreaPx);
                record.Start = new PartParityViewRecord
                {
                    Measures = start, RealMatte = shot.SideMattes[0], GhostMatte = shot.SideMattes[2],
                };
                record.StowedRef = stowed;
                border |= start.TouchesBorderGhost || stowed.TouchesBorderGhost;
                wc.GhostStartTiles.Add(shot.Sides[2]);
                wc.GhostStowedTiles.Add(shot.Sides[3]);
            }
            if (border && !wc.Flags.Contains(PartParityCaseCapture.FlagClippedAtBorder))
                wc.Flags.Add(PartParityCaseCapture.FlagClippedAtBorder);
            wc.CapturedViews.Add(view);
            wc.RealTiles.Add(shot.Real);
            wc.GhostTiles.Add(shot.Ghost);
            wc.ViewRecords.Add(record);
        }

        /// <summary>One view's start pair again, the real part as a load leaves its glow
        /// (<see cref="PartParityRampHold"/>): real and start-route ghost in one frame, body
        /// renderers only, everything else forced off; null when the capture failed.</summary>
        internal static PartParityStartPair CaptureStartPair(StepContext ctx, WaveCase wc, string view)
        {
            PartParityStateRun run = wc.State;
            var ghostRoots = new List<Transform>();
            foreach (var g in new[] { wc.Ghost, run.StartGhost, run.StowedGhost, wc.Fx?.BrokenGhost })
                if (g?.Build?.root != null) ghostRoots.Add(g.Build.root.transform);
            ClassifyReal(wc, ghostRoots, out List<Renderer> realShown, out List<Renderer> realHidden);
            var all = new List<Renderer>(realShown);
            all.AddRange(realHidden);
            all.AddRange(run.EventShown);
            all.AddRange(run.StartShown);
            all.AddRange(run.StowedShown);
            all.AddRange(run.GhostHidden);
            all.AddRange(PartParityFxDriver.HideSet());
            var sides = new List<IList<Renderer>> { PartParityFxDriver.BodyOnly(realShown), PartParityFxDriver.BodyOnly(run.StartShown) };
            PartParityViewShot shot = ctx.Capture.CaptureSides(wc.Real.rootPart.transform, wc.Shared, wc.OrthoSize, view,
                all, sides, wc.CullingMask);
            if (shot.Error != null)
            {
                ParsekLog.Warn(Tag, $"case {wc.CaseId} view {view}: start reload capture error {shot.Error}");
                return null;
            }
            int tile = ctx.Capture.Tile;
            return new PartParityStartPair
            {
                View = view, RealTile = shot.Real, GhostTile = shot.Ghost,
                Record = new PartParityViewRecord
                {
                    Measures = PartParityMetrics.Measure(shot.Real, shot.Ghost, tile, tile, shot.ProjectedBoxAreaPx),
                    RealMatte = shot.RealMatte, GhostMatte = shot.GhostMatte,
                },
            };
        }

        /// <summary>The re-photographed start pairs, one per captured view in order, replace the
        /// views' start blocks and start-route tiles; their real tiles are atlas row 5.</summary>
        internal static void CommitStartPairs(WaveCase wc, IList<PartParityStartPair> pairs)
        {
            for (int v = 0; v < pairs.Count; v++)
            {
                wc.RealStartTiles.Add(pairs[v].RealTile);
                wc.GhostStartTiles[v] = pairs[v].GhostTile;
                wc.ViewRecords[v].Start = pairs[v].Record;
                PartParityViewMeasures m = pairs[v].Record.Measures;
                if ((m.TouchesBorderReal || m.TouchesBorderGhost) && !wc.Flags.Contains(PartParityCaseCapture.FlagClippedAtBorder))
                    wc.Flags.Add(PartParityCaseCapture.FlagClippedAtBorder);
            }
        }

        // =====================================================================================
        // the sidecar half (D.2)
        // =====================================================================================

        /// <summary>The state proof, the start-route structure, the stowed case id and the
        /// state flags of a state or context case.</summary>
        internal static void FillSidecar(WaveCase wc, PartParityCaseSidecar s)
        {
            PartParityStateRun run = wc.State;
            PartParityStateOption o = run.Option;
            s.StateProof = new PartParityStateProof
            {
                Family = o.Family, Module = o.Module, ModuleIndex = o.ModuleIndex,
                State = wc.Key?.State ?? o.State,
                Action = o.Action, EventVisible = run.EventVisible,
                ActionResult = run.ActionResult,
                Reached = run.Reached,
                WaitS = run.WaitSeconds,
                EndpointField = run.EndpointField, EndpointValue = run.EndpointValue,
                Events = run.Pressed ? PartParityStateWave.ProofEvents(run.Sink.Events) : null,
                GhostEvent = run.GhostEvent, GhostStart = run.GhostStart,
                StartFirstFrameAtTarget = run.StartFirstFrameAtTarget,
                StartFirstFrameTrackerDeg = run.SunStartFirstFrameDeg,
                SunTargetDeg = run.SunTargetDeg, SunEventDeg = run.SunEventDeg,
                SunStartFirstFrameDeg = run.SunStartFirstFrameDeg,
                CanopyTiltDeg = run.CanopyTiltDeg, CanopyWobbleDeg = run.CanopyWobbleDeg,
                CanopyTransform = run.CanopyTransform,
                Nodes = run.Nodes.Count > 0 ? new List<PartParityContextNode>(run.Nodes) : null,
            };
            s.StructureStart = run.StructureStart;
            s.StowedCaseId = PartParityStateWave.StowedCaseId(wc.Key);
            double? sunDelta = run.SunTargetDeg.HasValue && run.SunStartFirstFrameDeg.HasValue
                ? (double?)Math.Abs(run.SunTargetDeg.Value - run.SunStartFirstFrameDeg.Value) : null;
            foreach (string f in PartParityStateWave.StateFlags(new PartParityStateWave.FlagInputs
            {
                Pressed = run.Pressed, Reached = run.Reached, EventsRecorded = run.Sink.Events.Count,
                GhostEvent = run.GhostEvent, GhostStart = run.GhostStart,
                StartFirstFrameAtTarget = run.StartFirstFrameAtTarget, SunFirstFrameDeltaDeg = sunDelta,
                StillTracking = run.StillTracking, ContextHidden = run.ContextHidden, DebrisHidden = run.DebrisHidden,
                CanopyWobbleTag = run.CanopyWobbleTag,
            }))
                if (!s.Flags.Contains(f)) s.Flags.Add(f);
            ParsekLog.Verbose(Tag, PartParityStateWave.DescribeState(wc.CaseId, s.StateProof, s.Setup?.Status));
        }

        // =====================================================================================
        // teardown (D.3 step 6)
        // =====================================================================================

        /// <summary>
        /// Destroys what a state case owns beyond a stowed case: its start-route and stowed
        /// reference ghosts, and every jettison object the press threw off that is no longer
        /// part of a vessel (a free physical object destroys itself only beyond 1000 m, so it
        /// would pile up at the slots). Idempotent; runs in the wave teardown and the step's
        /// cleanup alike.
        /// </summary>
        internal static void DestroyStateParts(WaveCase wc)
        {
            PartParityStateRun run = wc?.State;
            if (run == null) return;
            PartParityPoseDriver.Release(run);
            try { GhostCoOrbitalRig.DestroyLiveGhost(run.StartGhost); }
            catch (Exception ex) { ParsekLog.Warn(Tag, $"case {wc.CaseId}: start ghost destroy threw {ex.GetType().Name}: {ex.Message}"); }
            run.StartGhost = null;
            try { GhostCoOrbitalRig.DestroyLiveGhost(run.StowedGhost); }
            catch (Exception ex) { ParsekLog.Warn(Tag, $"case {wc.CaseId}: stowed ghost destroy threw {ex.GetType().Name}: {ex.Message}"); }
            run.StowedGhost = null;
            KillSeparatedVessel(wc, run, "teardown");
            int destroyed = 0, kept = 0;
            foreach (Transform t in run.JettisonTransforms)
            {
                if (t == null) continue;
                if (t.GetComponentInParent<Part>() != null) { kept++; continue; }
                try { UnityEngine.Object.Destroy(t.gameObject); destroyed++; }
                catch (Exception ex) { ParsekLog.Warn(Tag, $"case {wc.CaseId}: debris destroy threw {ex.GetType().Name}: {ex.Message}"); }
            }
            run.JettisonTransforms.Clear();
            ParsekLog.Verbose(Tag, $"case {wc.CaseId}: debris destroyed n={destroyed.ToString(Ic)} " +
                $"stillOnAPart={kept.ToString(Ic)} (go with their vessel)");
        }
    }
}
