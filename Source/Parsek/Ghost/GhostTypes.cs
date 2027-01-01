using System.Collections.Generic;
using UnityEngine;

namespace Parsek
{
    internal class JettisonGhostInfo
    {
        public uint partPersistentId;
        public List<Transform> jettisonTransforms;
        // The subset stock hides when the part starts in flight (ModuleJettison.SetupJettisonState:
        // an empty bottom node with ignoreNodes off, or a jettisoned / hide-override shroud), read
        // from the snapshot. The build hides them, and a loop cycle restarts with them hidden, so
        // playback events layer over the same look the real part had. Null or empty when none.
        public List<Transform> spawnHiddenTransforms;
        public string partName;
        // Stock ModuleJettison.SetupJettisonState (flight) re-parents an isFairing +
        // decoupleEnabled shroud onto the part on its bottom node, so the shroud leaves with that
        // part. carrierAttachIndex is that part's index in the snapshot PART list (build-time,
        // -1 for none); carrierPartPersistentId its pid (0 for none); carriedTransforms the
        // shroud transforms it carries. Playback hides them when the carrier leaves the ghost
        // (a Decoupled or Destroyed event), which covers recordings that carry no
        // ShroudJettisoned event for it.
        public int carrierAttachIndex = -1;
        public uint carrierPartPersistentId;
        public List<Transform> carriedTransforms;
        public string carriedShroudNames;
        // True while the panels are hidden by a ShroudJettisoned event or the carry-off; cleared
        // when the loop reset re-attaches them.
        public bool shroudHidden;
    }

    internal class ParachuteGhostInfo
    {
        public uint partPersistentId;
        public Transform canopyTransform;
        public Transform capTransform;
        public Vector3 deployedCanopyScale;
        public Vector3 deployedCanopyPos;
        public Quaternion deployedCanopyRot;
        public Vector3 semiDeployedCanopyScale;
        public Vector3 semiDeployedCanopyPos;
        public Quaternion semiDeployedCanopyRot;
        public bool semiDeployedSampled;
        // The canopy's build-time (stowed) pose, captured by TryBuildParachuteInfo AFTER every
        // reparent/override branch has run, so it is the true spawn pose for EVA chutes and for
        // canopies that live outside modelRoot as well as for the ordinary case. Restored by
        // ParachuteRepacked and by the loop-cycle baseline reset. Scale is Vector3.zero for stock
        // prefabs (a stowed canopy mesh is scaled away rather than deactivated), but read it from
        // here rather than hardcoding zero so there is one source of truth.
        public Vector3 stowedCanopyScale;
        public Vector3 stowedCanopyPos;
        public Quaternion stowedCanopyRot;
        // Animated bones BELOW the canopy transform (a rigged canopy such as ReStock's, whose
        // deploy clips move child bones, not just the canopy root). Null when the deploy clips
        // animate nothing under the canopy (stock canopies), so those chutes keep the
        // root-only pose. Each entry carries the bone's own local pose per stage.
        public List<CanopyBonePose> canopyBones;

        // Stock aims an open canopy along the airflow every physics tick
        // (ModuleParachute.FixedUpdate: canopy.rotation = LookRotation(+-dragVectorDir, up),
        // then a spread tilt for a symmetry group), so the sampled clip rotation is never what
        // the player sees. These are that rule's inputs, read from the prefab module at build.
        // partTransform is the ghost stand-in for the part's own transform (stock base.transform).
        // aimCanopy is false for an EVA chute (ModuleEvaChute poses its canopy kerbal-relative)
        // and for a module that sets dontRotateParachute.
        public Transform partTransform;
        public bool aimCanopy;
        public bool invertCanopy = true;
        public float rotationSpeedDegPerSec = 90f;
        public float spreadAngleDeg;
        public int symmetryCount;
        // Runtime aim state: the stage being aimed (Stowed = not aiming), whether the world
        // rotation below holds a real aim, and the UT of that aim (NaN = snap on the next aim).
        public CanopyPoseStage canopyAimStage;
        public bool canopyAimSeeded;
        public Quaternion canopyAimWorldRot;
        public double canopyAimUT = double.NaN;
        public CanopyAimSource canopyAimLastSource;

        // Stock plays each stage's clip from its event at the module's speed
        // (ModuleParachute.PlayDeployAnimation: semiDeploymentSpeed, deploymentSpeed), so a
        // canopy grows over seconds. These are the two clips sampled along their length, the
        // root pose in the canopy's parent frame (bones carry their own curves). Null: the
        // stage was not sampled, so its event snaps to the end pose as before.
        public CanopyGrowthCurve semiGrowth;
        public CanopyGrowthCurve deployedGrowth;
        // Runtime growth state: the stage growing (Stowed = none) and the recorded event UT it
        // started at; the pose is a pure function of (UT - start) (GhostPlaybackLogic.CanopyGrowth.cs).
        public CanopyPoseStage growthStage;
        public double growthStartUT = double.NaN;
        // The last progress the growth wrote (0..1), read by the aim's spread ease; 1 when settled.
        public float growthProgress = 1f;

        // RealChute: one info per canopy of a RealChuteModule, keyed (pid, canopyIndex) on the
        // playback state, the canopy index being the recorded events' moduleIndex. A stock chute
        // is canopy 0 with isRealChute false.
        public int canopyIndex;
        public bool isRealChute;
        // The part's canopy count (RealChute's ManyDeployed tilt needs more than one) and the
        // canopy's forcedOrientation (deg).
        public int realChuteCanopiesOnPart;
        public float forcedOrientationDeg;
        // The stage the canopy shows now (Stowed after a cut, repack or re-stow): a RealChute
        // deploy reads it to play the pre-deployment clip first when the canopy was packed.
        public CanopyPoseStage shownStage;
        // RealChute plays the full clip only once the pre-deployment clip has finished
        // (Parachute.UpdateParachute), so a deploy during, or straight from packed, chains the
        // Deployed stage after the SemiDeployed one: the UT it starts (NaN when none pending).
        public double chainedDeployedStartUT = double.NaN;
    }

    /// <summary>
    /// One parachute stage's clip, sampled at evenly spaced normalized times from 0 to 1, and
    /// stock's time for it (clip length over the module's speed). Root pose arrays are
    /// index-parallel; empty position / rotation arrays mean the root keeps its end pose.
    /// </summary>
    internal sealed class CanopyGrowthCurve
    {
        public float durationSeconds;
        public Vector3[] scale;
        public Vector3[] pos;
        public Quaternion[] rot;
    }

    /// <summary>Where a ghost canopy's aim direction came from (see GhostPlaybackLogic.ResolveCanopyAimForward).</summary>
    internal enum CanopyAimSource
    {
        /// <summary>The ghost's own surface-relative velocity (stock's dragVectorDir).</summary>
        Airflow,
        /// <summary>No usable velocity: the part is taken to fall straight down the body's gravity.</summary>
        Gravity,
        /// <summary>No velocity and no body: the part is taken to fall along its own -Y.</summary>
        PartUp
    }

    internal enum CanopyPoseStage
    {
        Stowed,
        SemiDeployed,
        Deployed
    }

    /// <summary>
    /// One animated canopy bone's local pose (relative to its parent) at each parachute stage.
    /// Stowed is the ghost bone's build-time pose; the two deploy stages are sampled from the
    /// part's deploy animations at their end.
    /// </summary>
    internal class CanopyBonePose
    {
        public Transform bone;
        public Vector3 stowedPos;
        public Quaternion stowedRot;
        public Vector3 stowedScale;
        public bool semiDeployedSampled;
        public Vector3 semiPos;
        public Quaternion semiRot;
        public Vector3 semiScale;
        public Vector3 deployedPos;
        public Quaternion deployedRot;
        public Vector3 deployedScale;
        // The bone's local pose along each stage's clip (CanopyGrowthCurve sampling); null
        // when that stage was not sampled.
        public CanopyBoneCurve semiCurve;
        public CanopyBoneCurve deployedCurve;
    }

    /// <summary>A canopy bone's local pose at each sample of one stage's clip (index-parallel).</summary>
    internal sealed class CanopyBoneCurve
    {
        public Vector3[] pos;
        public Quaternion[] rot;
        public Vector3[] scale;
    }

    /// <summary>
    /// A canopy bone sampled from a prefab clone: the child-index path from the canopy
    /// transform to the bone, and its local pose at the end of each deploy animation.
    /// </summary>
    internal class CanopyBoneSample
    {
        public int[] childIndexPath;
        public bool semiDeployedSampled;
        public Vector3 semiPos;
        public Quaternion semiRot;
        public Vector3 semiScale;
        public Vector3 deployedPos;
        public Quaternion deployedRot;
        public Vector3 deployedScale;
        public CanopyBoneCurve semiCurve;
        public CanopyBoneCurve deployedCurve;
    }

    /// <summary>
    /// Per-part-type result of sampling a parachute's canopy deploy animations.
    /// </summary>
    internal class CanopySample
    {
        public Vector3 sdScale;
        public Vector3 sdPos;
        public Quaternion sdRot;
        public bool semiDeployedSampled;
        public Vector3 dScale;
        public Vector3 dPos;
        public Quaternion dRot;
        // True when dPos / dRot are the clip's end pose read in the sampled model's frame (the
        // sdPos / sdRot pair is in that frame whenever semiDeployedSampled). The builder moves
        // them into the ghost canopy's parent frame, which is what localPosition reads.
        public bool deployedInModelFrame;
        public List<CanopyBoneSample> bones;
        // Each stage's clip along its length (root pose in the sampled model's frame, like
        // sdPos / dPos when deployedInModelFrame); null when the stage was not sampled.
        public CanopyGrowthCurve semiCurve;
        public CanopyGrowthCurve deployedCurve;
        // The canopy root's local scale on the unplayed clone (its rest scale), read to tell a
        // clip that animates the root's scale from one that leaves it (RealChute's rescale).
        public Vector3 restScale;
    }

    internal struct KspEmitterRef
    {
        public MonoBehaviour emitter;
        public System.Reflection.FieldInfo emitField;
        // Stock's private accumulator, seeded when the emitter starts so the emitters of one
        // ghost do not pulse in step; null (no seed) when the field cannot be resolved.
        public System.Reflection.FieldInfo phaseField;
        // S1 (plume magnitude): the emitter's own particle-rate / velocity fields at BUILD time,
        // captured once by GhostVisualBuilder.CaptureFxMagnitudeBaselines AFTER every build-time
        // mutation has run (the #383 size boost, the per-part
        // overrides). Runtime throttle scaling writes `baseline * ratio` into these same fields,
        // so it composes with those fixes instead of fighting them and never drifts across
        // repeated events. FieldInfos are resolved once at capture: KSPParticleEmitter is
        // compile-time reachable but these particular fields are read reflectively so a KSP
        // version that renames one degrades to "no scaling" rather than failing the build.
        // magnitudeBaselineCaptured == false means every scaling write is skipped for this
        // emitter, which is exactly the pre-S1 boolean behaviour.
        public System.Reflection.FieldInfo minEmissionField;
        public System.Reflection.FieldInfo maxEmissionField;
        public System.Reflection.FieldInfo localVelocityField;
        public float baselineMinEmission;
        public float baselineMaxEmission;
        public Vector3 baselineLocalVelocity;
        public bool magnitudeBaselineCaptured;
        // A GhostEngineFxRule writes this emitter; the S1 ratio leaves it alone.
        public bool stockRuled;
    }

    /// <summary>
    /// S1 per-<see cref="ParticleSystem"/> magnitude baseline, captured in the same pass as
    /// <see cref="KspEmitterRef"/>'s and stored INDEX-PARALLEL to
    /// <c>EngineGhostInfo.particleSystems</c> / <c>RcsGhostInfo.particleSystems</c>. Both lists are
    /// appended to only during the build and only through the same two sinks, so the indices stay
    /// aligned for the ghost's whole lifetime; the applier still bounds-checks.
    /// </summary>
    internal struct GhostFxMagnitudeBaseline
    {
        public float startSpeedMultiplier;
        public float startSizeMultiplier;
        public bool captured;
        // A GhostEngineFxRule writes this system; the S1 ratio leaves it alone.
        public bool stockRuled;
    }

    /// <summary>
    /// Where a ghost engine's particle systems came from, decided once at build time.
    /// <see cref="EffectsNode"/> means at least one system was cloned from the part's
    /// EFFECTS node (on-disk pristine EFFECTS included); <see cref="Supplement"/> means
    /// every system is a Parsek-injected fallback prefab; <see cref="Legacy"/> means the
    /// PART-level <c>fx_*</c> children path. Read only by the ignition witness line.
    /// </summary>
    internal enum EngineFxSource
    {
        None,
        Legacy,
        EffectsNode,
        Supplement,
        /// <summary>The module's Waterfall plume, with no particle system beside it.</summary>
        Waterfall,
        /// <summary>The emitters in the part's own model, which its pulse module switches (<see cref="PulseChargePlan"/>).</summary>
        ModelEmitters,
    }

    internal class EngineGhostInfo
    {
        public uint partPersistentId;
        public int moduleIndex;
        /// <summary>Runtime part name (dot form), carried for the ignition witness line.</summary>
        public string partName;
        /// <summary>The effect groups the module plays, the part's B9 choices applied.</summary>
        public GhostEngineEffectNames effectNames;
        public EngineFxSource fxSource;
        /// <summary>
        /// Systems cloned from EFFECTS-node entries. They are appended FIRST, so they are the
        /// leading <c>effectsNodeSystemCount</c> entries of <see cref="particleSystems"/>.
        /// </summary>
        public int effectsNodeSystemCount;
        public int supplementSystemCount;
        public int legacySystemCount;
        public List<ParticleSystem> particleSystems = new List<ParticleSystem>();
        public List<KspEmitterRef> kspEmitters = new List<KspEmitterRef>();
        /// <summary>S1 baselines, index-parallel to <see cref="particleSystems"/>. Empty until captured.</summary>
        public List<GhostFxMagnitudeBaseline> particleBaselines = new List<GhostFxMagnitudeBaseline>();
        // S1 fallback curves, of sources with no entry in fxRules.
        public FloatCurve emissionCurve;
        public FloatCurve speedCurve;
        public float currentPower;
        /// <summary>The emitters are the pulse engine's to switch (<see cref="PulseChargePlan"/>): the power
        /// neither starts nor sizes them, and what they left fades out by itself after a cutoff.</summary>
        public bool pulsed;
        /// <summary>The engine's last recorded start or stop, and what was known of it when the
        /// recording starts (kept only for a Waterfall ignition or flameout curve).</summary>
        public GhostEngineEdge edge = GhostEngineEdge.Unknown;
        public GhostEngineEdge startEdge = GhostEngineEdge.Unknown;
        /// <summary>The sources stock's own power rules size (<see cref="GhostPlaybackLogic.ApplyEngineFxRules"/>).</summary>
        public List<GhostEngineFxRule> fxRules = new List<GhostEngineFxRule>();
        /// <summary>The part PREFAB's engine module, read for its thrust curves only.</summary>
        public ModuleEngines engine;
        public bool usesThrustFraction;
        /// <summary><c>finalThrust / maxThrust</c> at full throttle in the ghost's air; 1 until known.</summary>
        public float thrustFraction = 1f;
        // The inputs thrustFraction was last computed from.
        public int thrustAirSerial;
        public float thrustThrottle = -1f;
        /// <summary>A plume of this engine is sized by the air itself (SmokeScreen).</summary>
        public bool usesAirFx;
        /// <summary>The air those plumes were last sized in; sea level until the ghost's is known
        /// (the KSC scene never reads it, and its ghosts fly low).</summary>
        public GhostEngineAir fxAir = GhostEngineAir.SeaLevel;
        public int fxAirSerial;
        /// <summary>The stock <c>SmokeTrailControl</c> and <c>FXFadeByPressure</c> fades of this
        /// engine's cloned FX, captured before the component is stripped (todo
        /// GHOST-SMOKE-IN-VACUUM). Empty for an engine whose FX carry none.</summary>
        public List<GhostSmokeTrailFade> smokeTrailFades = new List<GhostSmokeTrailFade>();
        /// <summary>The stock <c>ModuleSurfaceFX</c> this engine drives (launch dust); null when none.</summary>
        public GhostSurfaceFxSource surfaceFx;
    }

    /// <summary>
    /// One stock <c>SmokeTrailControl</c> transcribed onto a ghost renderer. Stock fades a smoke
    /// trail by air density every frame (decompiled <c>SmokeTrailControl.Update</c>, KSP 1.12.5):
    /// <c>airDensity = InverseLerp(fadeEndDns, fadeStartDns, ship_dns)</c>; above 0.001 it tints
    /// the material and enables the renderer, otherwise it disables the renderer, which is why no
    /// smoke draws in vacuum. The ghost keeps the component's own serialized values and drives the
    /// same rule from its playback altitude (<see cref="GhostPlaybackLogic.UpdateEngineSmokeTrailFades"/>).
    /// </summary>
    internal sealed class GhostSmokeTrailFade
    {
        public Renderer renderer;
        public float maxAlpha;
        public float fadeStartDns;
        public float fadeEndDns;
        public string shaderColorName;
        public Color fadedColor;
        public bool fadeToColor;
        /// <summary>The renderer's own material instance, made on the first tint write.</summary>
        public Material material;
        /// <summary>The quantized fade level last written (<see cref="GhostPlaybackLogic.QuantizeSmokeTrailAirDensity"/>):
        /// -1 never written, 0 hidden, 1..N drawn.</summary>
        public int appliedLevel = -1;
    }

    /// <summary>
    /// The part of a deploy motion one of its two clips takes, when a module plays two clips of
    /// different lengths with one deploy (<see cref="GhostPlaybackLogic.ClipFraction"/>). The
    /// default value is the whole motion.
    /// </summary>
    internal struct DeployClipSpan
    {
        /// <summary>The clip's length over the motion's; 0 (and 1) means all of it.</summary>
        public float share;
        /// <summary>On the way back the clip runs at once and then waits, instead of ending with the
        /// longer one.</summary>
        public bool backAtOnce;
    }

    internal struct DeployableTransformState
    {
        public Transform t;
        public Vector3 stowedPos;
        public Quaternion stowedRot;
        public Vector3 stowedScale;
        public Vector3 deployedPos;
        public Quaternion deployedRot;
        public Vector3 deployedScale;
        /// <summary>
        /// The clip's shape between the two ends, or null (the in-between pose is then the
        /// straight blend of the ends). Fraction keys along stowed(0) -&gt; deployed(1), shared by
        /// every transform of one clip and by every ghost of the part (read-only after build).
        /// The first and last keys are 0 and 1; the ends themselves always write the stowed /
        /// deployed fields above.
        /// </summary>
        public float[] curveFractions;
        public Vector3[] curvePos;
        public Quaternion[] curveRot;
        public Vector3[] curveScale;
        /// <summary>Which part of the motion the transform's clip takes.</summary>
        public DeployClipSpan span;
    }

    /// <summary>Where one transform of a deploy clip stands before the clip first plays.</summary>
    internal struct DeployStartPose
    {
        public Vector3 pos;
        public Quaternion rot;
        public Vector3 scale;
    }

    /// <summary>One material colour a deploy clip animates, at its stowed and deployed ends.</summary>
    internal struct DeployableColorState
    {
        public Material material;
        public string property;
        public Color stowed;
        public Color deployed;
        /// <summary>The colour at the clip's own end; <see cref="deployed"/> unless a deploy limit stops it.</summary>
        public Color clipEnd;
        public DeployClipSpan span;
    }

    internal class DeployableGhostInfo
    {
        public uint partPersistentId;
        public List<DeployableTransformState> transforms;
        /// <summary>
        /// The model's own pose of each transform, for a clip stock stops before it is drawn once
        /// (<see cref="GhostVisualBuilder.IsClipStoppedAtStart"/>): the part stands there from every load
        /// until the clip first plays. Null for every other clip.
        /// </summary>
        public DeployStartPose[] startPoses;
        /// <summary>True while the clip stands in <see cref="startPoses"/>: its fraction is 0 there, but
        /// it is not in its stowed pose until something writes one.</summary>
        public bool atStartPose;
        // S2 (deployable interpolation). The prefab animation clip's own length, read at build time
        // by GhostVisualBuilder.SampleAnimationStates and clamped by
        // GhostPlaybackLogic.ClampDeployableClipSeconds. Unreadable clip -> the 3 s default, which
        // still animates rather than snapping.
        public float clipLengthSeconds = 3f;
        /// <summary>The clip's length on the way back, for a module that folds at another speed; NaN
        /// when it is <see cref="clipLengthSeconds"/>.</summary>
        public float retractClipSeconds = float.NaN;
        /// <summary>The second clip of a module that deploys two (null for one), and the part of the
        /// motion each takes.</summary>
        public string secondClip;
        public DeployClipSpan firstClipSpan;
        public DeployClipSpan secondClipSpan;
        /// <summary>A start-marked mod deploy: an extend at the trajectory's start is its seed, a
        /// state, and shows the open pose at once (<see cref="GhostPlaybackLogic.IsDeployStartSeed"/>).</summary>
        public bool startSeedSnaps;
        /// <summary>Where the transforms are RIGHT NOW along stowed(0) -&gt; deployed(1).</summary>
        public float deployFraction;
        /// <summary>True once the family has reached / is heading to the deployed end. The sun-tracking gate reads this.</summary>
        public bool currentDeployed;
        /// <summary>True while an interpolated stow&lt;-&gt;deploy transition is in flight.</summary>
        public bool transitionActive;
        /// <summary>The RECORDED EVENT UT the in-flight transition started at — never wall time.</summary>
        public double transitionStartUT;
        /// <summary>The fraction the in-flight transition started FROM. Non-0/1 after a mid-clip reversal.</summary>
        public float transitionStartFraction;
        /// <summary>The fraction the in-flight transition is heading to (0 or 1).</summary>
        public float transitionTargetFraction;
        /// <summary>The part's FXModuleLookAtConstraint pairs, re-aimed after every pose write.</summary>
        public List<LookAtConstraintGhostInfo> lookAtConstraints;
        /// <summary>
        /// Material colours the deploy clip animates (ReStock's SurfaceScanner 'screenon' turns
        /// the screen on and moves nothing), written at the same fraction as the transforms.
        /// Null when the clip animates no colour.
        /// </summary>
        public List<DeployableColorState> colors;
        /// <summary>Lamps the deploy clip fades, written with the colours; null when it has none.</summary>
        public List<DeployClipLamp> lamps;
        /// <summary>
        /// The clip these transforms were sampled from, for a clip stock holds at clip time 0 stowed
        /// and 1 (or its deploy limit) deployed: the clip's own colours join the info by it
        /// (<see cref="GhostVisualBuilder.FindPoseClipInfo"/>). Null for every other family.
        /// </summary>
        public string poseClip;
        /// <summary>The clip time of the deployed end when a saved deploy limit stops the clip there;
        /// null for the clip's end. Read with <see cref="poseClip"/>.</summary>
        public float? poseClipStop;
        /// <summary>For a clip with a Deploy Limit slider: what a move of it in flight needs. Null for every
        /// other clip.</summary>
        public DeployLimitClip limit;

        /// <summary>
        /// S6: the ghost-side clone of the part's <c>panelBreakTransform</c> subtree — what stock
        /// hides when a ModuleDeployablePart goes BROKEN. Resolved at build time from
        /// <c>breakName</c>, falling back to <c>pivotName</c> exactly as stock's own OnStart does
        /// (the prefab has not run OnStart, so the empty-breakName default has not been applied
        /// yet and we must apply it ourselves). Null when the part is not breakable or the
        /// transform could not be resolved onto the ghost — in which case a DeployableBroken
        /// event degrades to no visual rather than to a wrong one.
        /// </summary>
        public Transform breakSubtreeRoot;

        /// <summary>
        /// True while <see cref="breakSubtreeRoot"/> is hidden. Tracked rather than read back off
        /// the GameObject so the loop-cycle re-show and the sun-tracking gate are pure state
        /// reads, and so a null transform still carries a truthful "this part is broken" answer.
        /// </summary>
        public bool breakSubtreeHidden;

        /// <summary>
        /// A mod dish's objects its module hides while the part is broken, and from launch until the
        /// first deploy or shroud jettison (<see cref="ModPartModuleRow.hiddenObjects"/>). Null for
        /// every other part.
        /// </summary>
        public List<Transform> stowedObjects;
        public bool stowedObjectsHidden;
        /// <summary>What the start snapshot shows.</summary>
        public bool spawnStowedObjectsHidden;

        /// <summary>
        /// Stock's full stowed -&gt; deployed motion time in seconds, set only for a family whose
        /// recorder poller emits its event when stock's motion ENDS (ModuleDeployablePart, gear,
        /// RetractableLadder, cargo bay, standalone ModuleAnimateGeneric): the clip at the
        /// module's own speed over the travel it plays. NaN for every other family, whose event
        /// marks the START and which keeps the clip-from-the-event transition.
        /// </summary>
        public double extendMotionSeconds = double.NaN;
        /// <summary>The same for deployed -&gt; stowed (gear retracts at its own factor).</summary>
        public double retractMotionSeconds = double.NaN;
        /// <summary>
        /// The in-flight transition's own length when it ENDS at its event UT (an end-marked
        /// family); NaN for a transition that starts at its event and runs the clip.
        /// </summary>
        public double transitionDurationSeconds = double.NaN;
        /// <summary>The recorded event UT an end-marked transition ends at; NaN otherwise.</summary>
        public double transitionEventUT = double.NaN;

        /// <summary>
        /// How stock turns this part's control-surface transform (ModuleControlSurface /
        /// ModuleAeroSurface); None for every other family. A deploy event carrying a recorded
        /// signed deflection re-poses the deployed end through it
        /// (GhostPlaybackLogic.ApplyRecordedSurfaceDeflection).
        /// </summary>
        public SurfaceDeflectionComposition surfaceComposition;
        /// <summary>The deflection (degrees, unsigned) the current clip length was sized for.</summary>
        public float surfaceClipAngleDeg;
        // The three values above and below a recorded deflection rewrites, as built (null = none did).
        public Quaternion[] builtSurfaceDeployedRots;
        public float builtSurfaceClipLengthSeconds;
        public float builtSurfaceClipAngleDeg;
        /// <summary>
        /// True for a stock surface that reaches its deploy pose in one physics frame (a
        /// displaceVelocity prop / rotor blade, whose deploy angle is added straight onto the
        /// deflection): every deploy event of the part snaps.
        /// </summary>
        public bool snapsOnEvent;
        /// <summary>
        /// The clip follows the part's recorded engine instead of deploy events (a mod's engine
        /// shroud or mode clip, <see cref="ModEngineClipRow"/>).
        /// </summary>
        public EngineClipLink engineClip;
        /// <summary>For <see cref="EngineClipLink.EngineModule"/>: the engine whose ignition opens it.</summary>
        public int engineClipModuleIndex;
        /// <summary>For <see cref="EngineClipLink.AnyEngine"/>: the running engine modules, one bit each.</summary>
        public int engineRunMask;

        // A part with several recorded deploy modules (GhostPlaybackLogic.DeployClips.cs). Every
        // field below keeps its default on a part with one.
        /// <summary>
        /// The part's clips in module order, this one included and one list for all of them; null
        /// on a part with one deploy module.
        /// </summary>
        public List<DeployableGhostInfo> clips;
        /// <summary>The transforms more than one of <see cref="clips"/> carries, one list for all of
        /// them; null when they move separate ones.</summary>
        public List<DeploySharedTransform> sharedPoses;
        /// <summary>The module in part.Modules whose events move this clip; read only with <see cref="clips"/>.</summary>
        public int moduleIndex = -1;
        /// <summary>The clip a cargo bay names: the bay's own events move it, whatever index they carry.</summary>
        public bool cargoBay;
        /// <summary>Stock's animation layer of the clip (<c>ModuleAnimateGeneric.layer</c>).</summary>
        public int clipLayer;
        /// <summary>
        /// The UT at which a recorded motion of this clip ended and stock's Animation stopped
        /// writing its pose; NaN while the clip still holds it, as it does after a load.
        /// </summary>
        public double poseReleasedUT = double.NaN;
        /// <summary>Nothing enables the clip until its one motion (<see cref="ModPartModuleRow.clipStartsState"/>),
        /// so a loaded craft does not hold its pose.</summary>
        public bool notHeldOnLoad;
        /// <summary>Per transform: true when a sibling clip has it too, so the shared write poses it. Null when none.</summary>
        public bool[] sharedTransforms;
    }

    /// <summary>What a clip changes on a transform between its two ends.</summary>
    [System.Flags]
    internal enum DeployPoseChannels
    {
        None = 0,
        Position = 1,
        Rotation = 2,
        Scale = 4,
    }

    /// <summary>One transform several clips of a part carry, with what each of them moves on it.</summary>
    internal sealed class DeploySharedTransform
    {
        public Transform t;
        public readonly List<DeploySharedClip> clips = new List<DeploySharedClip>();
    }

    internal struct DeploySharedClip
    {
        /// <summary>Index into <see cref="DeployableGhostInfo.clips"/>.</summary>
        public int clip;
        /// <summary>Index into that clip's <see cref="DeployableGhostInfo.transforms"/>.</summary>
        public int transform;
        public DeployPoseChannels moves;
    }

    /// <summary>Which recorded engine state opens a <see cref="DeployableGhostInfo"/>'s clip.</summary>
    internal enum EngineClipLink
    {
        None = 0,
        /// <summary>Open while an engine of the part runs.</summary>
        AnyEngine = 1,
        /// <summary>Open from one engine module's ignition until another's.</summary>
        EngineModule = 2,
    }

    /// <summary>How stock composes a control surface's deflection onto its neutral rotation.</summary>
    internal enum SurfaceDeflectionComposition
    {
        None = 0,
        /// <summary>A fixed surface or an airbrake: <c>AngleAxis(d, right) * neutral</c>.</summary>
        Fixed = 1,
        /// <summary>A displaceVelocity blade: <c>neutral * AngleAxis(-d, right)</c>.</summary>
        Blade = 2,
    }


    /// <summary>
    /// The ghost side of a stock <c>ModuleWheelDamage</c> wheel: the cloned transforms stock
    /// toggles on a break (<c>damagedTransformName</c> shown, <c>undamagedTransformName</c>
    /// hidden) and on a repair (the reverse). Built only when the part's busted mesh actually
    /// cloned onto the ghost (or the part names no busted mesh at all, which is stock's own
    /// "hide the wheel" shape), so a WheelBroken event can never hide the intact wheel without
    /// something to show in its place. The busted transforms start HIDDEN at build time.
    /// </summary>
    internal class WheelDamageGhostInfo
    {
        public uint partPersistentId;
        /// <summary>Cloned transforms named by <c>damagedTransformName</c>: shown while broken.</summary>
        public List<Transform> damagedTransforms = new List<Transform>();
        /// <summary>Cloned transforms named by <c>undamagedTransformName</c>: shown while intact.</summary>
        public List<Transform> undamagedTransforms = new List<Transform>();
        /// <summary>True while the ghost shows the busted wheel. Tracked rather than read back off a GameObject.</summary>
        public bool damaged;
    }

    /// <summary>
    /// S3 gimbal synthesis: one engine gimbal ring driven from the ghost's own applied world-rotation
    /// derivative. Neutral is the ghost transform's build-time localRotation, so a part whose prefab
    /// ships a pre-canted gimbal deflects around ITS pose, not around identity.
    /// </summary>
    internal class GimbalGhostInfo
    {
        public uint partPersistentId;
        public List<Transform> gimbalTransforms = new List<Transform>();
        public List<Quaternion> neutralRotations = new List<Quaternion>();
        public float gimbalRangeDegrees;
        /// <summary>Smoothed applied deflection, degrees, about the two gimbal axes. Eased, not snapped.</summary>
        public Vector2 currentDeflection;
        /// <summary>The part's FXModuleLookAtConstraint pairs, re-aimed when the deflection changes.</summary>
        public List<LookAtConstraintGhostInfo> lookAtConstraints;
        /// <summary>The deflection the constraints were last aimed at; NaN = never.</summary>
        public Vector2 lookAtDeflection = new Vector2(float.NaN, float.NaN);
    }

    /// <summary>How one transform constraint moves its movers (see <see cref="LookAtConstraintGhostInfo"/>).</summary>
    internal enum GhostTransformConstraintKind
    {
        /// <summary>Stock FXModuleLookAtConstraint: LookAt(target, part.transform.up).</summary>
        LookAtPartUp = 0,
        /// <summary>ReStock LookAtConstraint: rotation = LookRotation(target - mover, mover.up).</summary>
        LookAtSelfUp = 1,
        /// <summary>ReStock CopyRotationConstraint and stock FXModuleConstrainPosition's matchRotation:
        /// the mover takes the target's rotation.</summary>
        CopyRotation = 2,
        /// <summary>ReStock CopyPositionConstraint and stock FXModuleConstrainPosition's matchPosition:
        /// the mover takes the target's position.</summary>
        CopyPosition = 3,
        /// <summary>Bluedog's ModuleAdvancedLookAtConstraint: rotation = LookRotation(target - mover, target.up).</summary>
        LookAtTargetUp = 4,
        /// <summary>KSPWheelConstraints LOOKLOCK: the mover turns about one of its own axes until its
        /// main axis points at the target.</summary>
        LookLocked = 5,
    }

    /// <summary>
    /// One transform constraint on a ghost, re-applied in part-config order after every pose
    /// write on its part. Stock FXModuleLookAtConstraint CONSTRAINLOOKFX: every mover (the clones
    /// of <c>FindModelTransforms(rotatorsName)</c>) LookAt the target clone with the ghost part
    /// root's up. ReStock ModuleRestockConstraints (Restock.dll, decompiled): one mover (the
    /// first <c>FindModelTransform</c>) per LOOKATCONSTRAINT / CONSTRAINLOOKFX (aimed with its
    /// own current up), COPYROTATIONCONSTRAINT or COPYPOSITIONCONSTRAINT (world, or local when
    /// <c>isLocal</c>).
    /// </summary>
    internal class LookAtConstraintGhostInfo
    {
        public GhostTransformConstraintKind kind = GhostTransformConstraintKind.LookAtPartUp;
        /// <summary>Copy kinds only: copy the local value rather than the world one.</summary>
        public bool isLocal;
        public List<Transform> movers = new List<Transform>();
        public Transform target;
        /// <summary>LookAtPartUp only: the transform whose up is the aim's up hint.</summary>
        public Transform upReference;
        /// <summary>The target hangs under a mover that a later constraint of the list turns, so one pass aims at a stale point.</summary>
        public bool aimsAtLaterMover;
        /// <summary>LookLocked only: the axis the mover turns about (0 = X, 1 = Y, 2 = Z), and the angle
        /// from the axis the library measures to the mover's main one.</summary>
        public int lockedAxis;
        public float lockedOffsetDegrees;
    }

    /// <summary>
    /// S3 control-surface synthesis: an aero surface deflected from the same attitude derivative,
    /// gated on atmosphere. Suppressed while the part's deployable pose is DEPLOYED (an extended
    /// airbrake is a brake pose, and S2 owns that transform then — risk 4's explicit precedence).
    /// </summary>
    internal class ControlSurfaceGhostInfo
    {
        public uint partPersistentId;
        /// <summary>The surface's module in part.Modules, the key of its own deploy clip.</summary>
        public int moduleIndex = -1;
        public List<Transform> surfaceTransforms = new List<Transform>();
        public List<Quaternion> neutralRotations = new List<Quaternion>();
        /// <summary>A mod surface that is a flap or a spoiler too: the deflection goes on top of where this
        /// pose stands. Null for a stock surface.</summary>
        public ModPoseGhostInfo flap;
        public float rangeDegrees;
        public bool ignorePitch;
        public bool ignoreYaw;
        public bool ignoreRoll;
        public float currentDeflection;
    }

    /// <summary>
    /// S3 sun tracking: a deployed tracking solar panel / antenna pivot slewed toward the Sun.
    /// Only ever driven while the owning part's deployable pose is DEPLOYED and no S2 transition is
    /// running (transition &gt; tracking, risk 4).
    /// </summary>
    internal class SunTrackingGhostInfo
    {
        internal const int NoClip = -1;
        public uint partPersistentId;
        /// <summary>The deploy clip that lets this tracker turn, on a part with several deployables:
        /// its module's own, 0 for the first one's, <see cref="NoClip"/> for a module that names no
        /// clip and so is always out.</summary>
        public int moduleIndex;
        public Transform pivotTransform;
        public Quaternion neutralRotation;
        /// <summary>What the module turns to (<c>trackingMode</c>): the Sun, the home planet or the
        /// planet the ship is at.</summary>
        public ModuleDeployablePart.TrackingMode target;
        /// <summary>The module's <c>TrackingAlignmentOffset</c>, added to the angle to the target.</summary>
        public float alignmentOffsetDegrees;
        /// <summary>The model turns the pivot's local x around by a negative scale
        /// (<see cref="GhostPlaybackLogic.StockTrackingOffset"/>).</summary>
        public bool mirrored;
        /// <summary>Which axes the scales above the pivot turn around, 1 or -1 each
        /// (<see cref="GhostPlaybackLogic.MirroredTurn"/>).</summary>
        public Vector3 parentSigns = Vector3.one;
        /// <summary>The pivot's rotation axis, in the pivot's own local frame.</summary>
        public Vector3 axisLocal = Vector3.up;
        /// <summary>The second pivot of a mod's two-way tracker, tilted by the target's height; null on
        /// every other part.</summary>
        public SunPitchGhostInfo pitch;
        /// <summary>Current slewed angle in degrees about <see cref="axisLocal"/> from neutral.</summary>
        public float currentAngleDegrees;
        public bool hasAimed;
    }

    /// <summary>
    /// What stock's <c>ModuleSurfaceFX</c> raycast reports, in its own <c>SurfaceType</c> order
    /// (decompiled KSP 1.12.5): nothing, terrain, water, the launch pad.
    /// </summary>
    internal enum LaunchDustSurface
    {
        None = 0,
        Terrain = 1,
        Water = 2,
        Launchpad = 3,
    }

    /// <summary>
    /// Part parity P9 Y3: one engine's stock <c>ModuleSurfaceFX</c>, read off the part prefab at
    /// ghost build: the ghost's copy of the thrust transform it raycasts along and the module's
    /// reach, falloff and <c>fxMax</c> (stock defaults 50 m, 2 and 1).
    /// </summary>
    internal sealed class GhostSurfaceFxSource
    {
        public Transform thrustTransform;
        public string thrustTransformName;
        public float fxMax = 1f;
        public float maxDistance = 50f;
        public float falloff = 2f;
    }

    /// <summary>
    /// One built launch dust emitter: either a copy of stock's own <c>SurfaceFX</c> / <c>WaterFX</c>
    /// prefab with the stock component removed (its cloud, dust and wake systems kept), or the
    /// Parsek-built faint fallback disc in <see cref="dust"/> alone. Parsek owns every system, so
    /// the driver writes their colour and emission directly.
    /// </summary>
    internal sealed class LaunchDustEmitter
    {
        public GameObject root;
        public ParticleSystem cloud;
        public ParticleSystem dust;
        public ParticleSystem wake;
        /// <summary>The systems' own start colours, whose alpha the driver replaces (stock keeps the RGB).</summary>
        public Color cloudColor = Color.white;
        public Color dustColor = Color.white;
        public Color wakeColor = Color.white;
        /// <summary>The pushes each system's particles have not had yet.</summary>
        public readonly LaunchDustPush cloudPush = new LaunchDustPush();
        public readonly LaunchDustPush dustPush = new LaunchDustPush();
        /// <summary>True for a copy of stock's prefab, false for the Parsek-built fallback.</summary>
        public bool stockPrefab;
        /// <summary>Where it came from, for the logs ("SurfaceFX", "WaterFX", "built").</summary>
        public string source;
        /// <summary>The strength last driven (stock's clamped sum of ScaledFX); 0 while stopped.</summary>
        public float fxScale;
        /// <summary>Whether the systems are emitting, so a stopped emitter is not stopped again every frame.</summary>
        public bool emitting;
    }

    /// <summary>
    /// The push along the ground one dust system still owes its particles. Stock reads its live particles
    /// back, pushes them and writes them again on every frame, about 1,500 for one ship on its prefab and
    /// 350 in the cloud. A ghost adds the pushes up and gives them on every <see cref="everyFrames"/>th
    /// frame: each particle gains the same speed.
    /// </summary>
    internal sealed class LaunchDustPush
    {
        internal const int DefaultEveryFrames = 4;

        public int everyFrames = DefaultEveryFrames;
        /// <summary>Frames added up so far; starts apart from ghost to ghost, so they do not all push on one frame.</summary>
        public int frames;
        public Vector3 sum;
        /// <summary>The time and the number of the frames in <see cref="sum"/>.</summary>
        private float seconds;
        private int summed;

        /// <summary>
        /// Adds this frame's push; true on the frame that pushes, with the whole sum, the time it was
        /// added up over and the length of one frame in it (0 for a push of one frame, all of it due to every particle).
        /// </summary>
        public bool TryTake(Vector3 push, float frameSeconds, out Vector3 due, out float overSeconds, out float oneFrame)
        {
            sum += push;
            seconds += frameSeconds;
            summed++;
            due = Vector3.zero;
            overSeconds = oneFrame = 0f;
            if (++frames < everyFrames) return false;
            due = sum;
            if (summed > 1) { overSeconds = seconds; oneFrame = seconds / summed; }
            frames = 0;
            Clear();
            return due.sqrMagnitude > 0f;
        }

        /// <summary>Stock stops pushing with the emission: what is still owed is a few frames, and dropped.</summary>
        public void Clear()
        {
            sum = Vector3.zero;
            seconds = 0f;
            summed = 0;
        }
    }

    /// <summary>
    /// S3 launch dust: at most one terrain and one water emitter per ghost, built lazily on the
    /// first frame that draws that surface. A build that fails is never retried.
    /// </summary>
    internal class LaunchDustInfo
    {
        public LaunchDustEmitter terrain;
        public LaunchDustEmitter water;
        public bool terrainUnavailable;
        public bool waterUnavailable;
        public float lastIntensity;
        /// <summary>The terrain emitter's root, the object the dust cases and the visibility pass name.</summary>
        public GameObject dustObject => terrain?.root;
    }

    /// <summary>
    /// S4: the Parsek-owned puff a ghost kerbal's jetpack emits while thrusting.
    ///
    /// WHY PARSEK OWNS IT rather than cloning a stock system, verified by decompile: KerbalEVA's
    /// jetpack FX are <c>FXGroup</c>s resolved from <c>part.findFxGroup("X+")</c> and friends, and
    /// <c>kerbalEVA.cfg</c>'s EFFECTS node is AUDIO ONLY — there are no stock particles to clone,
    /// and no ModuleRCS to route through the engine/RCS FX path. Same situation as launch dust, so
    /// the same answer: author one system outright, which also means the driver may write emission
    /// and size multipliers directly rather than through the captured-baseline machinery a cloned
    /// KSP asset needs.
    /// </summary>
    internal class EvaJetpackPlumeInfo
    {
        public GameObject plumeObject;
        public ParticleSystem particles;
    }

    /// <summary>
    /// The three S3 synthesis families a single part can contribute. One container so the ghost
    /// build's already-14-wide out-parameter list grows by one rather than by three.
    /// </summary>
    internal class SynthesizedMotionGhostInfos
    {
        public List<GimbalGhostInfo> gimbals;
        public List<ControlSurfaceGhostInfo> controlSurfaces;
        public List<SunTrackingGhostInfo> sunTrackers;
        /// <summary>
        /// S7: the ModuleAnimationGroup RUNNING loops (drill spinning, ISRU churning). Rides this
        /// container rather than a fifteenth <c>AddPartVisuals</c> out-parameter, and it belongs
        /// here on merit: like the other three it is DRIVEN per frame from recorded state rather
        /// than applied once by an event, so it shares the same per-frame walk.
        /// </summary>
        public List<ConverterLoopGhostInfo> converterLoops;
        /// <summary>ReStock's converters, which unfold, run and fold by their own module.</summary>
        public List<ConverterClipGhostInfo> converterClips;
        /// <summary>Parts a mod's own module turns: centrifuges and propellers.</summary>
        public List<ModSpinGhostInfo> modSpins;
        /// <summary>The mod modules' clips beside their deploy clip.</summary>
        public List<ModClipGhostInfo> modClips;
        /// <summary>The transforms mod modules move by code: flaps, slats, air brakes, tilting engines.</summary>
        public List<ModPoseGhostInfo> modPoses;
        /// <summary>The lamps switched by number, each on its own.</summary>
        public List<ModLampGhostInfo> modLamps;
        /// <summary>The light each engine throws, with Engine Lighting Relit.</summary>
        public List<EngineLightGhostInfo> engineLights;
        /// <summary>Parts whose connecting pieces follow the neighbours still on the ghost.</summary>
        public List<AttachedMeshGhostInfo> attachedMeshes;
        /// <summary>The parts whose wheels are KSPWheel's (Kerbal Foundries).</summary>
        public KspWheelGhostSet kspWheels;

        internal bool IsEmpty =>
            (gimbals == null || gimbals.Count == 0)
            && (controlSurfaces == null || controlSurfaces.Count == 0)
            && (sunTrackers == null || sunTrackers.Count == 0)
            && (converterLoops == null || converterLoops.Count == 0)
            && (converterClips == null || converterClips.Count == 0)
            && (modSpins == null || modSpins.Count == 0)
            && (modClips == null || modClips.Count == 0)
            && (modPoses == null || modPoses.Count == 0)
            && (modLamps == null || modLamps.Count == 0)
            && (engineLights == null || engineLights.Count == 0)
            && (attachedMeshes == null || attachedMeshes.Count == 0)
            && (kspWheels == null || kspWheels.parts.Count == 0);
    }

    /// <summary>One transform's pose at one sampled phase of a looping animation clip.</summary>
    internal struct ConverterLoopPose
    {
        public Vector3 pos;
        public Quaternion rot;
        public Vector3 scale;
    }

    /// <summary>What of a transform's pose a looping clip writes.</summary>
    [System.Flags]
    internal enum LoopChannels
    {
        None = 0,
        Position = 1,
        Rotation = 2,
        Scale = 4,
    }

    /// <summary>
    /// One ghost transform animated by a running loop, with its pose sampled at each phase.
    /// <c>phases</c> has the same length for every transform in a
    /// <see cref="ConverterLoopGhostInfo"/> (the sampler fills all of them or drops the transform).
    /// </summary>
    internal class ConverterLoopTransformState
    {
        public Transform t;
        public ConverterLoopPose[] phases;
        /// <summary>What the clip writes. The rest stays where the deploy clip left it: a radar's dish is
        /// raised by one clip and turned by another that has rotation curves alone (DSEV's AE-35).</summary>
        public LoopChannels written;
    }

    /// <summary>
    /// S7: one part's ModuleAnimationGroup RUNNING animation, replayed as a continuous loop while
    /// the part's converter is active.
    ///
    /// WHY N SAMPLED PHASES rather than the two-pose interpolation the deployable family uses: a
    /// running loop is CYCLIC, so its two endpoints are the SAME pose. Sampling only the ends would
    /// produce a delta of zero and no motion at all — a drill that "runs" by standing perfectly
    /// still. N phases around the cycle give a piecewise-linear traversal that reads correctly at
    /// playback speed, which is all the design principle asks for.
    ///
    /// The phase is a pure function of <c>(playbackUT - activeSinceUT) / clipLengthSeconds</c>,
    /// exactly the S2 argument: no wall-clock time anywhere, so scrubbing, time warp and looping
    /// replays all land on the same pose for the same recorded moment.
    ///
    /// Built INDEPENDENTLY of <c>TryGetAnimationGroupDeployAnimation</c>, which requires a non-empty
    /// deployAnimationName — the large ISRU's ModuleAnimationGroup has an EMPTY deploy name and only
    /// a running one (<c>ProcessorLarge_running</c>), so anything gated on the deploy name would
    /// silently skip the single biggest ISRU part in the game.
    /// </summary>
    internal class ConverterLoopGhostInfo
    {
        public uint partPersistentId;
        public List<ConverterLoopTransformState> transforms;
        /// <summary>The colours the running clip animates, on the loop's phase; null with none.</summary>
        public ModClipGhostInfo colorClip;
        /// <summary>Which ModuleAnimationGroup of the part this is.</summary>
        public int groupOrdinal;
        /// <summary>The running clip's own length, clamped by ClampDeployableClipSeconds.</summary>
        public float clipLengthSeconds = 3f;
        /// <summary>
        /// True when the loop runs while the ModuleAnimationGroup is DEPLOYED rather than while a
        /// converter runs: stock's <c>CheckForActivity</c> plays the active clip whenever the
        /// group is deployed and any <c>IAnimatedModule</c> on the part reports active, and every
        /// non-converter one (ModuleResourceScanner, ModuleGPS, ModuleOrbitalSurveyor) reports
        /// active as soon as the deploy enables it; <c>alwaysActive</c> does the same. Driven by
        /// the DeployableExtended / Retracted events and the snapshot's isDeployed instead of the
        /// converter edges (the M4435 orbital scanner's 'miniscanner' / ReStock 'Spin'), and only
        /// from the end of the deploy motion on, as stock waits for its deploy clip to stop.
        /// </summary>
        public bool followsDeploy;
        /// <summary>True while the part's converter is running and the loop should advance.</summary>
        public bool active;
        /// <summary>
        /// The RECORDED UT the loop started at — never wall time. Phase is measured from here, so
        /// the same recorded moment always renders the same pose.
        /// </summary>
        public double activeSinceUT;
    }

    internal struct HeatTransformState
    {
        public Transform t;
        public Vector3 coldPos, mediumPos, hotPos;
        public Quaternion coldRot, mediumRot, hotRot;
        public Vector3 coldScale, mediumScale, hotScale;
    }

    internal struct HeatMaterialState
    {
        public Material material;
        public string colorProperty;
        public Color coldColor;
        public Color mediumColor;
        public Color hotColor;
        public string emissiveProperty;
        public Color coldEmission;
        public Color mediumEmission;
        public Color hotEmission;
    }

    internal class HeatGhostInfo
    {
        public uint partPersistentId;
        public List<HeatTransformState> transforms;
        public List<HeatMaterialState> materialStates;
        // Engine / RCS nozzle glow clips of the part (driven by recorded power, not by heat events).
        public List<NozzleGlowInfo> nozzleGlows;
        // Created for glows on materials of their own (NozzleGlowInfo.isColorChanger) or clips that
        // only move transforms: no heat visual, so the part keeps the reentry glow (which leaves those materials' property to them).
        public bool throttleGlowsOnly;
        // The part's ModuleAnimateHeat names a clip its model lacks, or one that animates nothing of
        // the model: stock drives nothing, so a heat event draws nothing here and the part counts as
        // any other for the reentry glow.
        public bool heatClipMissing;
    }

    internal class LightGhostInfo
    {
        public uint partPersistentId;
        public List<Light> lights;
        // Stock ModuleLight drives its lens renderer's _EmissiveColor (lightColor on, black off)
        // and its flare renderer's _TintColor (white on, black off); per-ghost material clones.
        public List<Material> lensMaterials;
        public Color lensOnColor;
        public List<Material> flareMaterials;
        // Last lens / flare write, so the every-frame light driver skips unchanged writes.
        public bool lensFlareWritten;
        public bool lensFlareWrittenOn;
        // Stock ModuleLight's fade (decompiled FixedUpdate): its own lights (stockDriven) move
        // toward their on intensity at brightenSpeed and toward 0 at dimSpeed, and an
        // animationDim lamp stays lit while it dims. onIntensities is each light's level-1 value.
        public List<bool> stockDriven;
        public List<float> onIntensities;
        public float brightenSpeed;
        public float dimSpeed;
        public bool animationDim;
        // The fade level last written to the module's lights (0 off, 1 on).
        public float level;
        // A kerbal's helmet lamp: stock switches the whole object, its flares with its light.
        public GameObject kerbalLamp;
        // The Waterfall light effects (flare, beam) built on the ghost from the part's
        // ModuleWaterfallFX config; null on a part without them (every stock install).
        public WaterfallLightFxSet waterfallFx;
    }

    /// <summary>One frame of a ghost lamp's stock fade (<see cref="GhostPlaybackLogic.ResolveLightFade"/>).</summary>
    internal struct LightFadeFrame
    {
        // Fraction of each module light's on intensity.
        public float level;
        // Whether the module's lights draw.
        public bool lightsEnabled;
        // How far the lens / flare colour has gone from the old state to the new, 0 to 1.
        public float lensFraction;
        public bool settled;
    }

    internal struct ColorChangerMaterialState
    {
        public Material material;
        public Color offColor;
        public Color onColor;
    }

    internal class ColorChangerGhostInfo
    {
        public uint partPersistentId;
        // Its module's place among the part's colour changers, from 1; 0 when no such module made it.
        public int changerNumber;
        public string shaderProperty;      // "_EmissiveColor" or "_BurnColor"
        public bool isCabinLight;          // true = Pattern A (toggle), false = Pattern B (reentry)
        // True only for a colour changer a ModuleAblator drives (the reentry char); a
        // rest-state colour changer (isCabinLight and isAblationChar both false) is written
        // once at build and never again.
        public bool isAblationChar;
        // Pattern B: highest char fraction reached (permanent, never decreases).
        // NOTE: Rewind past reentry won't reset this value — a reset mechanism
        // will be needed when rewind/scrub support is added.
        public float peakCharIntensity;
        public List<ColorChangerMaterialState> materials;
        // Set on a colour changer an FXModuleThrottleEffects drives (ReStock's nozzle glow): the
        // colours BuildNozzleGlows plays by the recorded engine power.
        public ThrottleGlowCurve throttleGlow;
        // The throttle-driven colour changers that write the same property of these materials
        // before throttleGlow in a frame, in frame order; null when it is the only one.
        public List<ThrottleGlowCurve> throttleGlowUnder;
        // The throttle-driven colour changers that bring throttleGlow's colour to these materials
        // when it does not list them itself; null when it does.
        public List<ThrottleGlowCurve> throttleGlowCarriers;
    }

    /// <summary>What BuildNozzleGlows needs of a throttle-driven ModuleColorChanger.</summary>
    internal class ThrottleGlowCurve
    {
        public string moduleId;
        public float animRate;
        public bool useRate;
        public bool animState;
        // The module's colour curves, evenly sampled from 0 to 1.
        public Color[] samples;
    }

    internal class RcsGhostInfo
    {
        public uint partPersistentId;
        public int moduleIndex;
        public List<ParticleSystem> particleSystems = new List<ParticleSystem>();
        public List<KspEmitterRef> kspEmitters = new List<KspEmitterRef>();
        /// <summary>S1 baselines, index-parallel to <see cref="particleSystems"/>. Empty until captured.</summary>
        public List<GhostFxMagnitudeBaseline> particleBaselines = new List<GhostFxMagnitudeBaseline>();
        public FloatCurve emissionCurve;
        public FloatCurve speedCurve;
        public float emissionScale = 1f;
        public float speedScale = 1f;
        public float currentPower;
        /// <summary>The emitters stock's <c>ModelMultiParticleFX</c> rule sizes
        /// (<see cref="GhostPlaybackLogic.ApplyRcsFxRules"/>).</summary>
        public List<GhostEngineFxRule> fxRules = new List<GhostEngineFxRule>();
        /// <summary>A drain valve's plume, not a thruster: its power is stock's own, with no faint end that
        /// is drawn dark and no floor.</summary>
        public bool plainPower;
        /// <summary>The thruster transforms the recorded power is the mean over.</summary>
        public int recordedNozzles = 1;
        /// <summary>Those of them the recorded part variant leaves active: the ones that can fire.</summary>
        public int activeNozzles = 1;
        /// <summary>
        /// The lit-nozzle mask the recording last gave this module (<see cref="PartEventType.RCSNozzles"/>);
        /// -1 = unknown: every nozzle draws at the mean, as before the mask was recorded. Back to
        /// -1 whenever the module's power goes to 0.
        /// </summary>
        public int nozzleMask = -1;
        /// <summary>
        /// Whether this module's FX map one to one onto the recorded nozzles: every FX transform
        /// is the module's <c>thrusterTransformName</c> and the walk finds as many as stock's
        /// thruster list holds. False: the module ignores the mask (every nozzle at the mean).
        /// </summary>
        public bool maskUsable;
        /// <summary>The nozzle indices that carry FX on this ghost, as a bit mask.</summary>
        public int mappedNozzleMask;
        /// <summary>The nozzle index of each <see cref="kspEmitters"/> entry, index-parallel; -1 unknown.</summary>
        public List<int> kspEmitterNozzles = new List<int>();
        /// <summary>The nozzle index of each <see cref="fxRules"/> entry, index-parallel; -1 unknown.</summary>
        public List<int> fxRuleNozzles = new List<int>();
        /// <summary>
        /// Index-parallel to <see cref="particleSystems"/> as built: the FX transform each system
        /// was built under. Playback reads it to draw only the recorded lit nozzles
        /// (<see cref="nozzleMask"/>); the part parity FX sweep hides the systems of the nozzles
        /// stock did not fire. Teardown clears <see cref="particleSystems"/> but not this list, so
        /// read it only through <see cref="TryGetParticleThruster"/>.
        /// </summary>
        public List<RcsParticleThruster> particleThrusters = new List<RcsParticleThruster>();

        /// <summary>
        /// The FX transform particle system <paramref name="particleIndex"/> was built under;
        /// false when the index is out of range or the two lists no longer line up (teardown).
        /// </summary>
        internal bool TryGetParticleThruster(int particleIndex, out RcsParticleThruster thruster)
        {
            thruster = default(RcsParticleThruster);
            if (particleSystems == null || particleThrusters == null) return false;
            if (particleThrusters.Count != particleSystems.Count) return false;
            if (particleIndex < 0 || particleIndex >= particleThrusters.Count) return false;
            thruster = particleThrusters[particleIndex];
            return true;
        }
    }

    /// <summary>
    /// Where one ghost RCS particle system came from: the EFFECTS model node's transform name
    /// and the transform's position among every transform of that name under the part prefab,
    /// in depth-first pre-order and before the variant filter. Stock builds
    /// <c>ModuleRCS.thrusterTransforms</c> with the same walk (<c>Part.FindHeirarchyTransforms</c>
    /// from the part's <c>model</c> child), so when the FX transform name is the module's
    /// <c>thrusterTransformName</c> and every match sits under <c>model</c>, the index is stock's
    /// thruster index i (the one <c>thrustForces[i]</c> is read for).
    /// </summary>
    internal struct RcsParticleThruster
    {
        public string transformName;
        public int thrusterIndex;
    }

    internal enum GhostAudioPriorityClass
    {
        Explosion,
        RocketEngine,
        QuietEngine,
        JetEngine
    }

    internal class AudioGhostInfo
    {
        public uint partPersistentId;
        public int moduleIndex;
        public int selectionOrder; // stable build-order tie-break for runtime playback cap
        public GhostAudioPriorityClass priorityClass;
        public AudioSource audioSource;
        public AudioClip clip;
        public FloatCurve volumeCurve;
        public FloatCurve pitchCurve;
        public float currentPower;
    }

    internal enum RoboticVisualMode
    {
        Rotational,
        Linear,
        RotorRpm,
        // Wheel motor spin: continuous rotation whose rate is DERIVED from the ghost's own
        // horizontal ground speed each frame, not read from a recorded event. Recorded wheel-motor
        // events (old recordings still carry them) are ignored in this mode. See
        // FlightRecorder.IsWheelMotorSpinModuleName and GhostPlaybackLogic.UpdateActiveRobotics.
        WheelGroundSpeed,
        // S3 wheel steering: caliper heading DERIVED from the rate of change of the ghost's own
        // ground-track heading, not read from a recorded event. Recorded ModuleWheelSteering
        // scalars (LEGACY recordings only — the recorder stopped emitting them, see
        // FlightRecorder.IsDerivedWheelVisualModuleName; and they were an unsigned steering INPUT
        // rather than an angle) are ignored in this mode, the same contract WheelGroundSpeed has.
        WheelSteeringHeading
    }

    internal class RoboticGhostInfo
    {
        public uint partPersistentId;
        public int moduleIndex;
        public string moduleName;
        public Transform servoTransform;
        public Vector3 axisLocal = Vector3.up;
        /// <summary>Where the recorded value is measured from: a piston's parent zero, else the
        /// prefab position (<c>GhostVisualBuilder.ServoZeroPosition</c>).</summary>
        public Vector3 stowedPos;
        public Quaternion stowedRot;
        public RoboticVisualMode visualMode;
        public float currentValue;
        /// <summary>The number the part prefab's module held at build, which
        /// <see cref="currentValue"/> starts from when the snapshot names no pose. The mesh does not
        /// stand at it (<see cref="spawnValue"/> says where that stands); a seam hand-over reads it.</summary>
        public float builtValue;
        public bool active;
        public double lastUpdateUT = double.NaN;
        /// <summary>
        /// Rotational servos: the displayed angle of the prefab rest (the hinge's
        /// <c>modelInitialAngle</c>, else 0), taken off every recorded angle before posing
        /// (<see cref="GhostPlaybackLogic.ComputeRoboticPoseAngleDegrees"/>).
        /// </summary>
        public float poseAngleOffsetDegrees;
        /// <summary>
        /// The pose this servo starts every playback cycle from: the M1 snapshot value
        /// when one was read, else the prefab pose, which the builder sets to
        /// <see cref="poseAngleOffsetDegrees"/> for a Rotational servo and 0 otherwise
        /// (<c>stowedPos</c>/<c>stowedRot</c> are captured from the prefab-mirrored ghost
        /// transform, so that value poses the identity offset). Never seeded from the
        /// prefab's own scalar field: the transform already embodies it, so applying it
        /// again would double-count.
        /// </summary>
        public float spawnValue;
        /// <summary>True when <see cref="spawnValue"/> came from the snapshot rather than defaulting to the prefab pose.</summary>
        public bool hasSnapshotBaseline;
        // WheelGroundSpeed mode only: the wheel's rolling radius in metres, read at build time from
        // ModuleWheelBase.radius (a [KSPField]) times the part's rescaleFactor, matching how stock
        // sizes the wheel collider. Falls back to
        // GhostPlaybackLogic.DefaultWheelRadiusMeters when the module or field is unreachable.
        public float wheelRadius;
        // WheelSteeringHeading mode only: the eased steering angle currently APPLIED, in degrees
        // about axisLocal from stowedRot. Eased rather than snapped so a noisy heading derivative
        // cannot make the calipers judder. Reset to 0 on a loop cycle alongside currentValue.
        public float steeringAngleDegrees;
        /// <summary>
        /// Breaking Ground servos only: the moving-side attach config read from the prefab
        /// module (null for every other robotic family). Feeds ServoFollowerPlanner.
        /// </summary>
        public ServoAttachConfig servoAttachConfig;
        /// <summary>
        /// The moving transform's local pose the snapshot was saved at (stock persists
        /// BaseServo.servoTransformPosition / servoTransformRotation in the same OnSave that
        /// refreshes the attached parts' positions), so the followers' snapshot poses are
        /// captured against it. False when the snapshot carries no usable pose.
        /// </summary>
        public bool hasSnapshotGeometryPose;
        public Vector3 snapshotGeometryPos;
        public Quaternion snapshotGeometryRot;
        /// <summary>
        /// Ghost parts riding this servo's moving half; re-posed by
        /// GhostPlaybackLogic.PropagateServoFollowers whenever the servo transform is written.
        /// Null when nothing rides it.
        /// </summary>
        public List<ServoFollower> followers;
        /// <summary>
        /// The part's transform constraints (ReStock wheel linkages follow the steering caliper
        /// and the spinning wheel), re-applied after every write of this servo's transform.
        /// Shared by every robotic info of the part; null when the part has none.
        /// </summary>
        public List<LookAtConstraintGhostInfo> transformConstraints;
        /// <summary>
        /// Servos whose part rides this servo (they are among <see cref="followers"/>); their
        /// own followers are re-posed after this servo's followers move. Null when none.
        /// </summary>
        public List<RoboticGhostInfo> nestedServos;
        /// <summary>
        /// False from each bind until the first time playback re-poses this servo's followers;
        /// that first re-pose writes one Verbose line (GhostPlaybackLogic.ConsumeFirstFollowerRepose).
        /// </summary>
        public bool followerReposeLogged;
        /// <summary>
        /// RotorRpm mode only: false from each ghost build until playback first turns this
        /// rotor; that first spin writes one Verbose line (GhostPlaybackLogic.ConsumeFirstRotorSpin).
        /// </summary>
        public bool rotorSpinLogged;
        /// <summary>
        /// Linear / Rotational servos: the recorded motion segment the pose is interpolated over,
        /// from the last consumed Started / Sample event to the next event of the same module
        /// (GhostPlaybackLogic.ArmRoboticInterpolation). False holds the last applied value.
        /// </summary>
        public bool hasSegment;
        public double segStartUT;
        public float segStartValue;
        public double segEndUT;
        public float segEndValue;
        /// <summary>
        /// Rotational servos: the recorded speed of one that turns without end, in RPM of its value
        /// (<c>PartEventType.RoboticSpinRate</c>); 0 for one that is posed by its recorded angles.
        /// </summary>
        public float spinRpm;
        /// <summary>Where that spin counts from: the UT of its last recorded event and the angle then.
        /// Read only while <see cref="spinRpm"/> is not 0.</summary>
        public double spinFromUT;
        public double spinFromAngle;
        /// <summary>False from each build until the first interpolated pose writes one Verbose line.</summary>
        public bool interpolationLogged;
        /// <summary>
        /// Telescoping pistons only: the sleeves stock's <c>ModuleRoboticServoPiston.LateUpdate</c>
        /// spreads evenly between the moving and the base transform (<c>slaveTransformNames</c>),
        /// siblings of <see cref="servoTransform"/>. Null for every other servo.
        /// </summary>
        public Transform[] pistonSlaves;
        /// <summary>The base transform's local position (<c>baseTransformName</c>), the far end of the sleeve spread.</summary>
        public Vector3 pistonBaseLocalPos;
        /// <summary>
        /// Infernal Robotics servos only (null for every other): the joint this part turns or
        /// slides on. <see cref="servoTransform"/> is then not a mesh of the part but the
        /// joint's moving frame, a child of <see cref="InfernalJointGhostInfo.pivot"/>, and the
        /// part itself is one of <see cref="followers"/>.
        /// </summary>
        public InfernalJointGhostInfo infernalJoint;
        /// <summary>Konstruction servos only (null for every other): the transforms the servo moves,
        /// of which <see cref="servoTransform"/> is the first.</summary>
        public KonstructionServoGhostInfo konstructionServo;
        /// <summary>Docked parts that turn (JointTurn): the still frame at the node, whose child
        /// <see cref="servoTransform"/> is; null for every other servo and for a port's ring.</summary>
        public Transform turnPivot;
        /// <summary>The part that moves when it is not the one the events name (JointTurn: the events
        /// name the part with the turning node); 0 = <see cref="partPersistentId"/>.</summary>
        public uint movingPartPid;
        /// <summary>A trailer hitch: the bend its three channels share; null for every other servo.</summary>
        public HitchGhostInfo hitch;
        /// <summary>The one of a hitch's three channels that has the <see cref="followers"/>.</summary>
        public RoboticGhostInfo hitchLead;

        /// <summary>The still frame of a joint on which the whole part moves, or null.</summary>
        public Transform JointPivot => infernalJoint != null ? infernalJoint.pivot : turnPivot;
        public uint MovingPartPid => movingPartPid != 0u ? movingPartPid : partPersistentId;
    }

    /// <summary>
    /// The ghost side of one Infernal Robotics joint: the pivot its part moves against and the
    /// two halves of its own mesh (InfernalRoboticsServo has the mod's rules).
    /// </summary>
    internal sealed class InfernalJointGhostInfo
    {
        /// <summary>What the snapshot says of the joint; its value is the pose every part's snapshot position is in.</summary>
        public InfernalRoboticsServoState snapshot;
        /// <summary>The joint axis in the part's frame, unit length.</summary>
        public Vector3 axis;
        /// <summary>The joint's fixed frame: a child of the ghost part container standing at the servo part's snapshot pose; rides the servo that carries this one.</summary>
        public Transform pivot;
        /// <summary>The half drawn with the part this servo hangs on, moved back as the part moves.</summary>
        public InfernalMeshHalf parentHalf;
        /// <summary>The half drawn with the servo part; posed once.</summary>
        public InfernalMeshHalf ownHalf;
    }

    internal struct InfernalMeshHalf
    {
        public Transform mesh;
        public Vector3 restPos;
        public Quaternion restRot;
        /// <summary>The scale of the mesh's parent chain up to the part: a slide is in metres.</summary>
        public float parentScale;
    }

    /// <summary>
    /// One ghost part that follows a servo's moving transform. The part stays a direct child
    /// of the ghost part container (every pid lookup, visibility walk and pivot pass keeps
    /// working); only its local pose is recomputed from the servo chain.
    /// </summary>
    internal class ServoFollower
    {
        public uint partPersistentId;
        public Transform part;
        /// <summary>The part's pose in the servo transform's frame, taken at the snapshot geometry pose.</summary>
        public Vector3 relPos;
        public Quaternion relRot;
    }

    internal struct FxModelDefinition
    {
        public string transformName;
        public string modelName;
        public Vector3 localOffset;
        public Quaternion localRotation;
        public Vector3 localScale;
        // A stock MODEL_MULTI_PARTICLE node, whose instances take stock's nested scale.
        public bool stockNested;
        // The stock node's emission / energy / speed curves; null for another node type.
        public GhostEngineFxCurves curves;
    }

    internal class FairingGhostInfo
    {
        public uint partPersistentId;
        // The fairing shell. In FLIGHT it is a container holding the panels stock's own
        // ProceduralFairings.FairingPanel builder made from the snapshot's XSECTIONs; in
        // other scenes (or when that builder declines) it is the legacy generated cone.
        // Null when the snapshot already shows the fairing deployed.
        public GameObject fairingMeshObject;
        public bool shellBuiltByStockPanels;
        // Stock ModuleStructuralNode objects of this part (the interstage truss and cap
        // plates), driven by the stock visibility rule. Null when the part has none.
        public List<FairingStructureNodeGhostInfo> structureNodes;
    }

    /// <summary>
    /// One stock ModuleStructuralNode of a fairing part on a ghost. Mirrors the inputs of
    /// ModuleStructuralNode.CheckDisplay: the structure is shown when visibilityState is on
    /// and (spawnManually ? spawnState : a part is attached at one of attachNodeNames),
    /// inverted by reverseVisibility, with attachment read from the snapshot's attN rows.
    /// Stock evaluates that rule only at load and from DecoupleAction, which a separating
    /// stage fires before it clears the attach node, so a live truss stays shown after its
    /// stage leaves until the craft reloads. The snapshot then records the live state
    /// (recordedShown, from GhostFairingStructureStamp) and the ghost shows that instead;
    /// the ghost never re-evaluates during playback, as stock does not in flight.
    /// </summary>
    internal class FairingStructureNodeGhostInfo
    {
        public string rootObject;
        public GameObject structureObject;
        public bool visibilityState;
        public bool spawnManually;
        public bool spawnState;
        public bool reverseVisibility;
        public int[] attachedPartIndices;
        public bool? recordedShown;
    }

    /// <summary>One ghost mesh the reentry sheath redraws through stock's FX shaders.</summary>
    internal struct FireShellMesh
    {
        public Mesh mesh;
        public Transform transform;
        // The mesh's renderer: its materials pick the replacement subshader, as stock's do.
        public Renderer renderer;
    }

    internal class ReentryFxInfo
    {
        public List<FireShellMesh> fireShellMeshes; // the ghost meshes GhostAeroFxRenderer redraws
        public List<HeatMaterialState> glowMaterials = new List<HeatMaterialState>();
        // Smoothed stock FxScalar, clamped to 0..1 (0 = no effect).
        public float lastIntensity;
        // Stock's thermal blend for the drive: 0 = condensation, 1 = reentry heat.
        public float aeroState;
        // What the last drive computed the scalar from (logged on the rig's shot frames).
        public AeroFxInputs lastInputs;
        public float vesselLength;
        // The last sheath decision GhostAeroFxRenderer logged for this ghost.
        public GhostAeroSheathDecision? lastSheathDecision;
        // The renderer frame this ghost last won a full-sheath slot (the cap's hysteresis reads
        // it); int.MinValue until it first does.
        public int fullFireFrame = int.MinValue;
        // GhostAeroFxRenderer logged this build's sheath materials (once per info, so the
        // renderer holds no reference that would keep a destroyed ghost's info alive).
        public bool sheathMaterialsLogged;
        // Per-ghost rate-limit keys of the two per-frame log lines, composed once per recording
        // index (GhostAeroFxLogKeys.CachedLogKey), so a suppressed line builds no string.
        public string sheathLogKey;
        public int sheathLogKeyIdx = -1;
        public string intensityLogKey;
        public int intensityLogKeyIdx = -1;
        // The aero regime (none / condensation / mixed / flames) of the last drive, the one last
        // written to the log, the changes since that line and the line's cached key
        // (GhostAeroFx.NoteRegime).
        public GhostAeroRegime lastSeenAeroRegime;
        public GhostAeroRegime lastLoggedAeroRegime;
        public int aeroRegimeChangesUnlogged;
        public string regimeLogKey;
        public int regimeLogKeyIdx = -1;
        // Test-only isolation frame (GhostPlaybackEngine.ArmReentryIsolationForOneFrame): the
        // mode the next DriveReentryLayers of this ghost applies, consumed by that drive; None
        // unless a test or the parity rig armed it.
        public ReentryIsolation isolationArmed;
        // True while an isolation frame keeps the sheath off; the next drive that does not
        // isolate offers it again.
        public bool fireHiddenForIsolation;
        // Firefly's entry strength before the planet's multiplier, smoothed (GhostFireflyFx).
        public float fireflyStrength;
        // The ghost's heat shield tiles, which glow and soot with the same heat; null without any.
        public GhostTiledShip tiledShip;
        // Counts the times this ghost started its flight over: smoke of the last run is dropped.
        public int fireRestarts;
    }

    /// <summary>
    /// What a test-only reentry isolation frame leaves out of one ghost's reentry drive: the sheath
    /// (and its light; the member names keep the earlier fire-and-shell wording the rig arms), or
    /// that and Layer A's glow (the char stays: it is the body).
    /// </summary>
    internal enum ReentryIsolation
    {
        None = 0,
        FireAndShell = 1,
        FireShellAndGlow = 2,
    }

    internal enum VariantPropertyType { Texture, Color, Float, Skip }

    internal struct VariantTextureRule
    {
        public string materialName;
        public string shaderName;
        public string transformName;
        public List<(string key, string value)> properties;
    }

    internal struct CompoundPartData
    {
        public Vector3 targetPos;
        public Quaternion targetRot;
        public uint targetPersistentId;
        public string lineObjName;
        public string targetAnchorName;
        public string targetCapName;
        // ReStock's ModuleRestockLinkedMesh texture stretch: the shader texture properties it
        // rescales (null when the module is not ReStock's) and the stretched axis (0 = x, 1 = y).
        public string[] stretchTextures;
        public int stretchAxisIndex;
    }

    internal class CompoundPartGhostInfo
    {
        public uint partPersistentId;
        public uint targetPersistentId;
        public Transform partTransform;
        /// <summary>What stock hides when the far end leaves (<c>CModuleLinkedMesh.OnTargetLost</c>): the line,
        /// the far anchor and both caps, those of them this ghost shows. The part itself stays.</summary>
        public List<GameObject> linkPieces = new List<GameObject>();
    }

    internal enum PendingSpawnLifecycle : byte
    {
        None = 0,
        StandardEnter = 1,
        LoopEnter = 2,
        OverlapPrimaryEnter = 3
    }

    /// <summary>
    /// Incremental timeline-ghost build state for bug #450 B2. The expensive
    /// part-instantiation loop advances across multiple UpdatePlayback ticks
    /// instead of monopolizing one frame.
    /// </summary>
    internal class PendingGhostVisualBuild
    {
        public string rootName;
        public GameObject root;
        public Transform visualsRoot;
        /// <summary>Lays the heat shield tiles of a ship that has some, null for any other.</summary>
        public GhostTiledShip tiledShip;
        public ConfigNode snapshotNode;
        public ConfigNode[] partNodes;
        public int nextPartIndex;
        public bool addedAnyVisual;
        public int visualCount;
        public int skippedName;
        public int skippedPrefab;
        public int skippedMesh;
        public int substitutedParts;
        public GhostBuildOptions options;
        /// <summary>Null with no dresser: the parts then keep the model's materials.</summary>
        public GhostPartDressing dressing;
        public bool raiseLightVisualOnly;
        public bool raiseRcsVisualOnly;
        public bool hasLoggedSplitYield;
        public HeaviestSpawnBuildType buildType;
        public List<ParachuteGhostInfo> parachuteInfos = new List<ParachuteGhostInfo>();
        public List<JettisonGhostInfo> jettisonInfos = new List<JettisonGhostInfo>();
        public List<EngineGhostInfo> engineInfos = new List<EngineGhostInfo>();
        public List<DeployableGhostInfo> deployableInfos = new List<DeployableGhostInfo>();
        public List<WheelDamageGhostInfo> wheelDamageInfos = new List<WheelDamageGhostInfo>();
        public List<HeatGhostInfo> heatInfos = new List<HeatGhostInfo>();
        public List<LightGhostInfo> lightInfos = new List<LightGhostInfo>();
        public List<FairingGhostInfo> fairingInfos = new List<FairingGhostInfo>();
        public List<RcsGhostInfo> rcsInfos = new List<RcsGhostInfo>();
        public List<RoboticGhostInfo> roboticInfos = new List<RoboticGhostInfo>();
        /// <summary>Breaking Ground servo parts by PART index, for ServoFollowerPlanner.</summary>
        /// <summary>Parts whose docking port can turn (GhostVisualBuilder.NoteTurningPort).</summary>
        public readonly List<int> turningPortIndices = new List<int>();
        /// <summary>PART indices of the trailer hitches (<see cref="HitchBend"/>).</summary>
        public readonly List<int> hitchIndices = new List<int>();
        public Dictionary<int, ServoAttachConfig> servoAttachConfigsByPartIndex =
            new Dictionary<int, ServoAttachConfig>();
        /// <summary>S3: accumulated across parts, merged into one container at CompleteTimelineGhostBuild.</summary>
        public SynthesizedMotionGhostInfos synthesizedMotionInfos = new SynthesizedMotionGhostInfos();
        public List<ColorChangerGhostInfo> colorChangerInfos = new List<ColorChangerGhostInfo>();
        public List<CompoundPartGhostInfo> compoundPartInfos = new List<CompoundPartGhostInfo>();
        public List<AudioGhostInfo> audioInfos = new List<AudioGhostInfo>();
        public List<WaterfallPlumeSet> waterfallPlumeSets = new List<WaterfallPlumeSet>();
        public List<GhostPulseEngine> pulseEngines = new List<GhostPulseEngine>();
        public List<GhostContrailNozzle> contrailNozzles = new List<GhostContrailNozzle>();
        /// <summary>The fold of each net hook, by part, for the net that may hold it.</summary>
        internal Dictionary<uint, ModClipGhostInfo> netHookClips = new Dictionary<uint, ModClipGhostInfo>();
        /// <summary>The skin each variant part's visuals were built with, keyed by persistentId.</summary>
        public Dictionary<uint, GhostAppliedSkin> appliedSkins = new Dictionary<uint, GhostAppliedSkin>();
        /// <summary>
        /// Per-part module state read out of the snapshot PART nodes as the build walks
        /// them (M1). Keyed by persistentId; only parts with something readable get an
        /// entry. Consumed once by <c>GhostPlaybackLogic.ApplySnapshotBaselines</c> and
        /// kept on the playback state so a loop cycle can restore the same baseline.
        /// </summary>
        public Dictionary<uint, SnapshotPartBaseline> snapshotBaselines =
            new Dictionary<uint, SnapshotPartBaseline>();
        /// <summary>Engine push / command up sums for the aligned-attitude nose axis.</summary>
        public GhostAttitudeAxisAccumulator attitudeAxes = new GhostAttitudeAxisAccumulator();
    }

    /// <summary>
    /// Bundles all output from BuildTimelineGhostFromSnapshot: the root GameObject
    /// plus per-module-type ghost info lists. Replaces the previous 10 out-parameters.
    /// Null list fields mean that module type had no matching parts in the snapshot.
    /// </summary>
    internal class GhostBuildResult
    {
        public GameObject root;
        public List<ParachuteGhostInfo> parachuteInfos;
        public List<JettisonGhostInfo> jettisonInfos;
        public List<EngineGhostInfo> engineInfos;
        public List<DeployableGhostInfo> deployableInfos;
        public List<WheelDamageGhostInfo> wheelDamageInfos;
        public List<HeatGhostInfo> heatInfos;
        public List<LightGhostInfo> lightInfos;
        public List<FairingGhostInfo> fairingInfos;
        public List<RcsGhostInfo> rcsInfos;
        public List<RoboticGhostInfo> roboticInfos;
        /// <summary>S3: the per-part gimbal / control-surface / sun-tracking containers, flattened.</summary>
        public SynthesizedMotionGhostInfos synthesizedMotionInfos;
        public List<ColorChangerGhostInfo> colorChangerInfos;
        public List<CompoundPartGhostInfo> compoundPartInfos;
        public List<AudioGhostInfo> audioInfos;
        /// <summary>The Waterfall engine and thruster plumes; null when the ghost has none.</summary>
        public GhostWaterfallPlumes waterfallPlumes;
        /// <summary>The nozzles that leave a trail of the mod Contrails; null when the ghost has none.</summary>
        public GhostContrailSet contrails;
        /// <summary>
        /// Per-part snapshot module baselines (M1), keyed by persistentId. Null when the
        /// snapshot carried nothing readable — which is also the pre-M1 behaviour.
        /// </summary>
        public Dictionary<uint, SnapshotPartBaseline> snapshotBaselines;
        /// <summary>Which ghost parts ride which servo's moving half. Null when the ghost has no servo.</summary>
        public ServoFollowerPlan servoFollowerPlan;
        /// <summary>
        /// The skin the builder applied to each part that has a <c>ModulePartVariants</c> or a
        /// <c>ModuleB9PartSwitch</c>, keyed by persistentId. A read-only record of what
        /// <c>AddPartVisuals</c> resolved; nothing in the build or in playback reads it. Null when
        /// no part of the snapshot has a variant or B9 module.
        /// Read it through <see cref="TryGetAppliedSkin"/>.
        /// </summary>
        public Dictionary<uint, GhostAppliedSkin> appliedSkins;

        /// <summary>The skin the builder applied to part <paramref name="persistentId"/>; false
        /// when the part has neither a variant module nor a B9PartSwitch module, or the build drew
        /// no visuals for it. The builder models no other part switcher, so a false here for such
        /// a part is the answer, not a missing record.</summary>
        internal bool TryGetAppliedSkin(uint persistentId, out GhostAppliedSkin skin)
        {
            skin = null;
            return appliedSkins != null && appliedSkins.TryGetValue(persistentId, out skin) && skin != null;
        }
    }

    /// <summary>
    /// What <c>GhostVisualBuilder.AddPartVisuals</c> resolved for one part's
    /// <c>ModulePartVariants</c> skin: the VARIANT whose GAMEOBJECTS and TEXTURE rules it used and
    /// how it found it (<c>GhostVisualBuilder.MatchVariantNode</c>'s resolution path).
    /// </summary>
    internal sealed class GhostAppliedSkin
    {
        /// <summary>The variant name; on the <c>base-implicit</c> path the snapshot's name, for
        /// which the builder keeps the prefab's default look. Null when the part config has no
        /// variant module node or no VARIANT.</summary>
        public string variantName;

        /// <summary><c>snapshot</c>, <c>runtime</c>, <c>base</c>, <c>first-fallback</c>,
        /// <c>snapshot-unknown-first</c>,
        /// <c>base-implicit</c>, or null when no variant was resolved.</summary>
        public string variantResolutionPath;

        /// <summary>The variant name of each <c>ModulePartVariants</c> module of a part with more than
        /// one, in config order (null for a module at its implicit base); null for any other part.</summary>
        public List<string> variantNames;

        /// <summary>The subtype the builder applied for each <c>ModuleB9PartSwitch</c> module of the
        /// part, in config order; null when the part has no B9 module.</summary>
        public List<GhostAppliedB9Subtype> b9Subtypes;

        /// <summary>The size factor the builder applied to the part's model
        /// (<see cref="GhostPartScale"/>); 1 is the prefab size.</summary>
        public float partScale = 1f;

        /// <summary>The visuals were built from a hidden copy in the shape the player gave a procedural
        /// part (<see cref="ProceduralPartCopy"/>), not from the prefab, or its tank was built at the saved
        /// length (<see cref="GhostConfigurableTank"/>).</summary>
        public bool proceduralShape;

        /// <summary>The model was drawn at the width and height a player gave a test weight
        /// (<see cref="GhostTestWeightSize"/>).</summary>
        public bool testWeightSize;

        /// <summary>The paint the ghost carries (<see cref="IGhostPaintReader.LookKey"/>); null for a part no
        /// paint mod handles, or when the paint could not be made.</summary>
        public string paint;

        /// <summary>The colours of Technicolor the ghost carries (<see cref="TechnicolorPaint.LookKey"/>); null
        /// for a part that mod does not paint, or when they reached no mesh.</summary>
        public string technicolor;
    }

    /// <summary>One <c>ModuleB9PartSwitch</c> module's subtype as the ghost builder resolved it
    /// (<see cref="GhostB9Subtypes.Resolve"/>).</summary>
    internal sealed class GhostAppliedB9Subtype
    {
        /// <summary>The module's <c>moduleID</c>; null for a lone unnamed module.</summary>
        public string moduleId;
        /// <summary>The subtype shown; null when the module has no SUBTYPE.</summary>
        public string subtype;
        /// <summary><c>snapshot</c>, <c>default</c> or <c>snapshot-unknown</c>.</summary>
        public string resolutionPath;
        /// <summary>False when the subtype also carries texture, material or module rules the
        /// ghost does not model, so the ghost shows it only in part.</summary>
        public bool modelled;
    }
}
