using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek.TestCommands
{
    /// <summary>What an FX case drives and how (design Appendix E.1, E.2): not part of the
    /// case identity; the case id reads the key's State and Context.</summary>
    internal sealed class PartParityFxOption
    {
        /// <summary>One of <see cref="PartParityFxRules.Families"/>.</summary>
        internal string Family;

        /// <summary>The <c>moduleName</c> of the module the case drives.</summary>
        internal string Module;

        /// <summary>That module's prefab index (the same-word tiebreak and the case id read it).</summary>
        internal int ModuleIndex;

        /// <summary>The module index the recorder keys the case's events by: for a plume or
        /// rcs case the module's position among the part's <c>as ModuleEngines</c> /
        /// <c>as ModuleRCS</c> modules (<c>FlightRecorder</c>'s engine and RCS caches,
        /// <c>EncodeEngineKey</c>'s <c>midx</c>); for a heat or light case the prefab index
        /// (<c>PollAnimateHeat</c> and the light check key on it).</summary>
        internal int RecorderKeyIndex;

        /// <summary>The state word, without the same-word tiebreak.</summary>
        internal string State;

        /// <summary>The case context: <c>alone</c>, <c>plate</c> or <c>air</c>.</summary>
        internal string Context;

        /// <summary>A plume case's requested throttle (1.0 or 0.3); NaN for every other family.</summary>
        internal double Throttle = double.NaN;

        /// <summary>A heat case's target scalar (0.5 or 0.999); NaN for every other family.</summary>
        internal double HeatScalar = double.NaN;

        /// <summary>The engine breathes air (a <c>PROPELLANT</c> named one of
        /// <see cref="PartParityFxRules.AirPropellants"/>).</summary>
        internal bool AirBreathing;

        /// <summary>The engine or thruster burns sea water
        /// (<see cref="PartParityFxRules.WaterPropellant"/>): its case is an air-run case held under
        /// the sea off the KSC (<see cref="PartParityAirPlan.SeaHoldAltitudeM"/>).</summary>
        internal bool NeedsWater;

        /// <summary>The engine's <c>throttleLocked</c> (every solid booster).</summary>
        internal bool ThrottleLocked;

        /// <summary>The engine's <c>useEngineResponseTime</c> (a spooling engine).</summary>
        internal bool UseEngineResponseTime;

        /// <summary>The engine's <c>engineAccelerationSpeed</c> (1/s; a spooling engine's throttle
        /// closes on its request at this rate), NaN when it names none.</summary>
        internal double EngineAccelerationSpeed = double.NaN;

        /// <summary>The engine's <c>engineID</c>; null when it names none.</summary>
        internal string EngineId;

        /// <summary>The part carries a <c>MultiModeEngine</c> (the press picks this module's mode).</summary>
        internal bool MultiMode;

        /// <summary>The engine runs on the vessel's main throttle (a <c>main-*</c> case), as in
        /// ordinary play; every other plume case runs on the independent throttle with the main
        /// throttle at 0.</summary>
        internal bool MainThrottle;

        /// <summary>A glow of the part reads the vessel's main throttle while this engine runs
        /// (<see cref="PartParityFxRules.GlowReadsMainThrottle"/>).</summary>
        internal bool MainThrottleGlow;

        /// <summary>How long the part's slowest propeller runs up before its disc stands for its
        /// blades (<see cref="PartParityFxRules.DiscSwapSecondsFor"/>); 0 without such a disc.</summary>
        internal double DiscSwapSeconds;

        /// <summary>How long the plume grows after the ignition to the case's throttle
        /// (<see cref="WaterfallPlumePlan.GrowthSeconds"/>); 0 for a plume without Waterfall.</summary>
        internal double PlumeGrowthSeconds;

        /// <summary>How long the plume shows after the ignition, when an ignition curve alone draws it
        /// (a separation motor of Avalanche); 0 for a plume that follows the engine. Such a case runs
        /// alone in its wave and is photographed at once, with no wait for a steady plume.</summary>
        internal double IgnitionPlumeSeconds;

        // ----- P9 burst and dust cases (design Appendix G); unset on every P8 case -----

        /// <summary>A burst case's <c>explosionPotential</c> (an explode, decouple or
        /// joint-break case: its part's; a custom stand-in: Parsek's power for its length); NaN otherwise.</summary>
        internal double ExplosionPotential = double.NaN;

        /// <summary>A vessel-explode case's stack size; 0 otherwise.</summary>
        internal int StackSize;

        /// <summary>A burst-custom case's stand-in (<see cref="PartParityFxRules.StandInCustom"/>);
        /// null otherwise.</summary>
        internal string StandIn;

        /// <summary>A custom explosion's vessel length, metres; NaN otherwise.</summary>
        internal double StandInLengthM = double.NaN;

        /// <summary>A decouple case's FX group (the decoupler's <c>fxGroupName</c>); null otherwise.</summary>
        internal string FxGroup;

        /// <summary>A burst case's window, seconds (<see cref="PartParityFxRules.BurstWindowFor"/>); NaN otherwise.</summary>
        internal double BurstWindowSeconds = double.NaN;

        /// <summary>A dust case's <c>thrustProviderModuleIndex</c> (the engine's prefab index); -1 otherwise.</summary>
        internal int ThrustProviderModuleIndex = -1;

        /// <summary>A dust case's engine module name (the thrust provider); null otherwise.</summary>
        internal string EngineModule;

        /// <summary>A dust case's slot surface (<c>terrain</c> / <c>water</c>); null otherwise.</summary>
        internal string Surface;

        /// <summary>A dust case's slot height as a fraction of <see cref="SurfaceFxMaxDistanceM"/>, and in metres.</summary>
        internal double SlotFraction = double.NaN;
        internal double SlotHeightM = double.NaN;

        /// <summary>A dust case's <c>ModuleSurfaceFX</c> fields (stock defaults where the config names none).</summary>
        internal double SurfaceFxMaxDistanceM = double.NaN;
        internal double SurfaceFxFalloff = double.NaN;
        internal double SurfaceFxFxMax = double.NaN;
        internal string ThrustTransformName;

        /// <summary>The same option in another context.</summary>
        internal PartParityFxOption InContext(string context)
        {
            var o = (PartParityFxOption)MemberwiseClone();
            o.Context = context;
            return o;
        }
    }

    /// <summary>A module (or part) an FX run leaves out, and why (design E.1).</summary>
    internal sealed class PartParityFxExclusion
    {
        internal string Part;

        /// <summary>The family the module would belong to; null for a family-less exclusion.</summary>
        internal string Family;

        internal string Module;
        internal int ModuleIndex = -1;

        /// <summary>One of <see cref="PartParityFxRules.ExclusionReasons"/>.</summary>
        internal string Reason;

        /// <summary>The context of the case the exclusion stands for (<c>air</c> for an air-breathing
        /// engine's cases), so a run lists only its own (<see cref="PartParityFxRules.ExclusionApplies"/>).</summary>
        internal string Context = PartParityStateRules.ContextAlone;
    }

    /// <summary>The FX cases of one part (or several) and what was left out.</summary>
    internal sealed class PartParityFxEnumeration
    {
        internal readonly List<PartParityCaseKey> Cases = new List<PartParityCaseKey>();
        internal readonly List<PartParityFxExclusion> Exclusions = new List<PartParityFxExclusion>();

        internal void AddRange(PartParityFxEnumeration other)
        {
            if (other == null) return;
            Cases.AddRange(other.Cases);
            Exclusions.AddRange(other.Exclusions);
        }
    }

    /// <summary>One RCS thruster transform as <see cref="PartParityFxRules.ChooseRcsInput"/>
    /// reads it: the axis stock dots with the input (the thruster's <c>up</c>, or
    /// <c>forward</c> with <c>useZaxis</c>), in the case vessel's <c>ReferenceTransform</c>
    /// frame, and whether stock fires it at all.</summary>
    internal sealed class PartParityRcsThruster
    {
        internal double[] Axis;

        /// <summary>The thruster's GameObject is active in the hierarchy.</summary>
        internal bool Active = true;

        /// <summary>The transform sits at the world origin (stock skips such a thruster).</summary>
        internal bool AtOrigin;
    }

    /// <summary>The RCS input a case presses (design E.2): the direction in the reference
    /// frame, each nozzle's predicted force and the nozzles stock fires.</summary>
    internal sealed class PartParityRcsChoice
    {
        internal double[] Direction;
        internal double[] Forces;

        /// <summary>Nozzles with a predicted force above <see cref="PartParityFxRules.RcsFireEpsilon"/>.</summary>
        internal readonly List<int> Fired = new List<int>();

        /// <summary>Nozzles at <see cref="PartParityFxRules.RcsEvenFraction"/> of the strongest or more.</summary>
        internal int Counted;
        internal double Spread;
        internal double Mean;
    }

    /// <summary>What one install says about a candidate control subject (design E.5).</summary>
    internal sealed class PartParityFxSubjectFacts
    {
        internal bool Present;

        /// <summary>The prefab carries a <c>ModuleWaterfallFX</c>.</summary>
        internal bool HasWaterfall;

        /// <summary>The <c>UnityEngine.LightType</c> names of the prefab's <c>Light</c> components
        /// that reach anything (<see cref="PartParityFxRules.CanLightThePlate"/>).</summary>
        internal List<string> LightTypes = new List<string>();

        /// <summary>The prefab's model carries the <c>ModuleAnimateHeat</c> clip the module names.</summary>
        internal bool HasHeatClip;

        /// <summary>The prefab carries a <c>ModuleSurfaceFX</c> (a dust control's subject must, design G.4).</summary>
        internal bool HasSurfaceFx;
    }

    /// <summary>The subject an FX control runs on, or why it has none.</summary>
    internal sealed class PartParityFxSubjectChoice
    {
        internal string ControlId;

        /// <summary>The chosen part; null when none is eligible.</summary>
        internal string Subject;

        /// <summary>Null when a subject was chosen, else <c>bad</c> (a required control) or
        /// <c>n/a</c> (<see cref="TestCommandPartParitySweep.OptionalControlIds"/>).</summary>
        internal string Outcome;
        internal string Detail;
    }

    /// <summary>What an FX control's judge reads (design E.5): the setup status, the
    /// measures that failed (names of <see cref="PartParityFxRules.Measures"/>) and the facts
    /// each control's required outcome names.</summary>
    internal sealed class PartParityFxControlEvidence
    {
        internal string SetupStatus = TestCommandPartParitySweep.SetupOk;
        internal readonly HashSet<string> FailingMeasures = new HashSet<string>(StringComparer.Ordinal);
        internal bool RealCorePresent;
        internal int EventsRecorded;
        internal bool AllCoverageZero;
        internal bool GhostCoverageZero;
        internal bool RealCoverageNonZero;
        internal bool RealPlateLit;
        internal bool PlateViewsFail;
    }

    /// <summary>Which wait an FX wave admits against (design E.2, E.8).</summary>
    internal enum PartParityFxBucket
    {
        /// <summary>A plume with no spool: the 10 s press timeout.</summary>
        Burn,

        /// <summary>A plume of an engine with <c>useEngineResponseTime</c>: 45 s.</summary>
        Spool,

        /// <summary>An RCS puff.</summary>
        Rcs,

        /// <summary>A heat level (deterministic, P6's rate).</summary>
        Heat,

        /// <summary>A lamp on the plate (deterministic, P6's rate).</summary>
        Plate,
    }

    /// <summary>
    /// The pure FX rules of the part parity sweep (design-part-ghost-parity.md Appendix E,
    /// piece F1): the four FX families, each matched with the SAME predicate as its recorder
    /// poller (<c>FlightRecorder</c>'s engine and RCS caches, <c>PartStatePoller.PollAnimateHeat</c>,
    /// the light check); the <c>fx=</c> words, the state words and the <c>plate</c> context;
    /// the exclusions; the RCS input rule; the control subjects; the renderer layer rule;
    /// the timeouts and the wave bound; every measure constant and threshold default of E.4;
    /// the FX control judges. P6's tables (<see cref="PartParityStateRules.Families"/>,
    /// <see cref="PartParityStateRules.OrbitContexts"/>, its exclusions) do not change: heat
    /// and <c>plate</c> live here only.
    /// </summary>
    internal static partial class PartParityFxRules
    {
        // ----- families (E.1 table order) -----

        internal const string FamilyPlume = "plume";
        internal const string FamilyRcs = "rcs";
        internal const string FamilyHeat = "heat";
        internal const string FamilyLight = PartParityStateRules.FamilyLight;

        /// <summary>Every FX family, in the E.1 table order (after the P6 families in the viewer).</summary>
        internal static readonly string[] Families = { FamilyPlume, FamilyRcs, FamilyHeat, FamilyLight };

        /// <summary>The stochastic families (the E.4 instrument); the others are P6 state cases.</summary>
        internal static readonly string[] StochasticFamilies = { FamilyPlume, FamilyRcs };

        // ----- the fx= words (E.5) -----

        internal const string ArgPlume = "plume";
        internal const string ArgRcs = "rcs";
        internal const string ArgHeat = "heat";
        internal const string ArgPlate = "plate";

        /// <summary>Every engine's main-throttle cases. <c>plume</c> plans them only for the
        /// engines whose throttle a glow does not follow by itself
        /// (<see cref="GlowReadsMainThrottle"/>).</summary>
        internal const string ArgPlumeMain = "plume-main";

        /// <summary>The orbit plume cases of every rocket engine, held burning in the air instead
        /// (<see cref="TakenIntoAir"/>). An air run plans only the engines that need air, and a plume
        /// that reads the density (SmokeScreen, RealPlume) looks nothing alike at the pad and in
        /// orbit. It stands alone, on an air run.</summary>
        internal const string ArgPlumeAir = "plume-air";

        /// <summary><c>fx=all</c>: every word of <see cref="ArgWords"/>.</summary>
        internal const string ArgAllToken = "all";

        /// <summary>The words <c>fx=all</c> stands for, in canonical order.</summary>
        internal static readonly string[] ArgWords = { ArgPlume, ArgRcs, ArgHeat, ArgPlate };

        /// <summary>Every word an <c>fx=</c> csv may name, in canonical order: those of
        /// <c>fx=all</c>, then the ones a run asks for by name.</summary>
        internal static readonly string[] ArgKnownWords = { ArgPlume, ArgRcs, ArgHeat, ArgPlate, ArgPlumeMain, ArgPlumeAir };

        /// <summary>The family an <c>fx=</c> word selects (<c>plate</c> selects the lamps); null
        /// for an unknown word.</summary>
        internal static string FamilyForArg(string word)
        {
            switch (word)
            {
                case ArgPlume: return FamilyPlume;
                case ArgRcs: return FamilyRcs;
                case ArgHeat: return FamilyHeat;
                case ArgPlate: return FamilyLight;
                case ArgPlumeMain: return FamilyPlume;
                case ArgPlumeAir: return FamilyPlume;
                case ArgExplode: return FamilyExplode;
                case ArgVesselExplode: return FamilyVesselExplode;
                case ArgBurstCustom: return FamilyBurstCustom;
                case ArgDecouple: return FamilyDecouple;
                case ArgDust: return FamilyDust;
                default: return null;
            }
        }

        // ----- state words and contexts (E.1, E.5) -----

        internal const string StateBurnFull = "burn-full";
        internal const string StateBurnLow = "burn-low";
        internal const string StateMainFull = "main-full";
        internal const string StateMainLow = "main-low";
        internal const string StateRcsFire = "rcs-fire";
        internal const string StateHeatMedium = "heat-medium";
        internal const string StateHeatHot = "heat-hot";
        internal const string StateLit = PartParityStateRules.StateLit;

        /// <summary>Every FX state word, in canonical order.</summary>
        internal static readonly string[] States =
            { StateBurnFull, StateBurnLow, StateMainFull, StateMainLow, StateRcsFire, StateHeatMedium, StateHeatHot, StateLit };

        /// <summary>A lamp's context: the light it casts on a matte plate.</summary>
        internal const string ContextPlate = "plate";

        /// <summary>The contexts an orbit FX run plans (<c>contexts=none</c>).</summary>
        internal static readonly string[] OrbitContexts = { PartParityStateRules.ContextAlone, ContextPlate };

        // ----- the type and module names the predicates match -----

        internal const string TypeEngines = PartParityStateRules.TypeEngines;
        internal const string TypeRcs = PartParityStateRules.TypeRcs;
        internal const string ModuleAnimateHeat = PartParityStateRules.ModuleAnimateHeat;
        internal const string TypeLight = PartParityStateRules.TypeLight;
        internal const string TypeAblator = PartParityStateRules.TypeAblator;
        internal const string ModuleMultiModeEngine = "MultiModeEngine";
        internal const string ModuleWaterfallFx = "ModuleWaterfallFX";
        internal const string TypeThrottleGlow = "FXModuleAnimateThrottle";
        internal const string TypeThrottleEffects = "FXModuleThrottleEffects";

        // Config keys and their stock defaults (decompiled KSP 1.12.5 ModuleEngines field initializers).
        internal const string KeyThrottleLocked = "throttleLocked";              // default false
        internal const string KeyUseEngineResponseTime = "useEngineResponseTime"; // default false
        internal const string KeyEngineAccelerationSpeed = "engineAccelerationSpeed";
        internal const string KeyEngineId = "engineID";
        internal const string KeyDependOnEngineState = "dependOnEngineState";    // default false
        internal const string KeyDependOnOutput = "dependOnOutput";              // default false
        internal const string KeyDependOnThrottle = "dependOnThrottle";          // default false
        internal const string KeyPreferMultiMode = "preferMultiMode";            // default false
        internal const string KeyEngineName = "engineName";
        internal const string KeyEngineIndex = "engineIndex";                    // default 0
        internal const string NodePropellant = "PROPELLANT";
        internal const string KeyPropellantName = "name";

        /// <summary>The propellant that makes an engine air-breathing.</summary>
        internal const string AirPropellant = "IntakeAir";

        /// <summary>Every propellant that makes an engine air-breathing: stock's, and Community
        /// Resource Pack's <c>IntakeAtm</c> (Karbonite's jets, Freight Transport's fans).</summary>
        internal static readonly string[] AirPropellants = { AirPropellant, "IntakeAtm" };

        /// <summary>Community Resource Pack's sea water. An engine on it has stock's
        /// <c>atmChangeFlow</c>, and <c>ModuleAquaticEngine</c> (USITools) shuts it down every
        /// physics step its vessel does not touch water.</summary>
        internal const string WaterPropellant = "IntakeLqd";

        /// <summary>The <c>fx.reference</c> of a plume or rcs case of a part with a
        /// <c>ModuleWaterfallFX</c>, in sweeps from before ghosts drew the Waterfall plume (E.6).
        /// The sweep writes none any more; the analyzer still reads it.</summary>
        internal const string ReferenceWaterfall = "waterfall";

        // ----- exclusions (E.1) -----

        internal const string ExcludeReentryCamera = "fx-reentry-camera";
        internal const string ExcludeBlackbody = "fx-blackbody";
        internal const string ExcludeAblatorChar = "fx-ablator-char";
        internal const string ExcludeNeedsAir = "fx-needs-air";
        internal const string ExcludeThrottleLocked = "fx-throttle-locked";

        /// <summary>An orbit run leaves out an engine or RCS that burns sea water: it runs in the
        /// air run, held under the sea.</summary>
        internal const string ExcludeNeedsWater = "fx-needs-water";

        /// <summary>A <c>ModuleLight</c> on a part with no <c>Light</c> component: nothing to
        /// photograph on a plate (ReStock's <c>telescopicLadderBay</c>).</summary>
        internal const string ExcludeNoLight = "fx-no-light";

        /// <summary>A plain <c>ModuleEngines</c> that stock cannot start
        /// (<see cref="PartParityStatePart.PowerEffectLights"/>): nothing burns to compare with.</summary>
        internal const string ExcludeCannotStart = "fx-engine-cannot-start";

        /// <summary>Every FX exclusion reason. The enumeration writes the last six per
        /// module; reentry fire and blackbody glow are out of every part case (R1 covers
        /// them), so no part names them.</summary>
        internal static readonly string[] ExclusionReasons =
        {
            ExcludeReentryCamera, ExcludeBlackbody, ExcludeAblatorChar, ExcludeNeedsAir,
            ExcludeThrottleLocked, ExcludeNoLight, ExcludeNeedsWater, ExcludeCannotStart,
        };

        // ----- drive (E.2) -----

        internal const double BurnFullThrottle = 1.0;
        internal const double BurnLowThrottle = 0.3;

        /// <summary>How long a case of an engine whose glow reads the main throttle burns, from its
        /// press, before its ghosts are built. Both stock clips (<c>TRJ_Heat</c>,
        /// <c>TurboJetHeat</c>, responseSpeed 0.0005) close on the throttle by 1/80 a second, so the
        /// bell is half hot by then; at the end of a spool it is a fifth to a third.</summary>
        internal const double MainThrottleGlowBurnSeconds = 60.0;

        /// <summary>The margin after a propeller's disc swap, and the longest swap a case waits
        /// for (a slower propeller is photographed on its blades).</summary>
        internal const double DiscSwapPadSeconds = 2.0;
        internal const double MaxDiscSwapSeconds = 30.0;

        /// <summary>The margin after a Waterfall plume has grown to its case's throttle, and the
        /// longest such wait. The ghosts are built at the full plume, so a case built earlier compares
        /// it with one still growing (PP-141).</summary>
        internal const double PlumeGrowthPadSeconds = 1.0;
        internal const double MaxPlumeGrowthSeconds = 30.0;

        /// <summary>The <c>currentThrottle</c> a plume's done signal reads within this of the request.</summary>
        internal const double ThrottleDoneTolerance = 0.01;

        internal const double PlumeTimeoutSeconds = 10.0;

        /// <summary>A spooling engine (<c>useEngineResponseTime</c>): a jet's spool has a
        /// time constant of about 8 s, so it reaches 0.99 of the request after about 38 s (E0 U1).</summary>
        internal const double SpoolTimeoutSeconds = 45.0;

        /// <summary>The margin over stock's own spool time and the longest press timeout a slow
        /// spool may ask for (<see cref="SpoolPressTimeoutSeconds"/>).</summary>
        internal const double SpoolTimeoutMargin = 1.1;
        internal const double SpoolTimeoutCapSeconds = 120.0;

        internal const double RcsTimeoutSeconds = 10.0;
        internal const double HeatTimeoutSeconds = 5.0;
        internal const double PlateTimeoutSeconds = PartParityStateRules.QuickStateTimeoutSeconds;

        /// <summary>The heat scalars the ghost samples its heat clip at (<c>SampleHeatAnimation3State</c>):
        /// medium at 0.5, hot at 0.999 (1.0 would overheat the part).</summary>
        internal const double HeatMediumScalar = 0.5;
        internal const double HeatHotScalar = 0.999;
        internal const double HeatDoneTolerance = 0.01;

        /// <summary>The hold's render-time drift gate (E0 U3); the per-step displacement is logged only.</summary>
        internal const double HoldMaxDriftM = 0.001;

        // ----- RCS (E.2, E0 U2) -----

        /// <summary>A nozzle counts toward the even-firing score at this fraction of the strongest.</summary>
        internal const double RcsEvenFraction = 0.5;

        /// <summary>A nozzle fires when its force is above this.</summary>
        internal const double RcsFireEpsilon = 0.01;

        /// <summary>Stock gives a nozzle no force at or under this share of the input (decompiled
        /// <c>ModuleRCS.CalculateThrust</c>: <c>totalForce &gt; EPSILON</c>, 0.05).</summary>
        internal const double RcsStockDeadband = 0.05;

        // ----- warm-up and plateau (E.2) -----

        internal const double PlateauWindowSeconds = 0.5;
        internal const double PlateauMaxChange = 0.10;
        internal const double PlateauCapSeconds = 8.0;

        /// <summary>A side whose particles outlive <see cref="PlateauCapSeconds"/> cannot settle
        /// under it (<see cref="PlateauSettled"/> waits for the longest lifetime), so the cap
        /// follows that lifetime: this much past it (the window and its ticks), at most
        /// <see cref="PlateauLifetimeCapSeconds"/>. Measured longest lifetimes: 17.5 s on stock
        /// booster smoke, 15 s on the Twin-Boar's, 10 s on ReStock's Pollux, 7.5 s or less
        /// elsewhere.</summary>
        internal const double PlateauLifetimeMarginSeconds = 1.0;
        internal const double PlateauLifetimeCapSeconds = 20.0;

        /// <summary>The coverage signal of a side with no readable particles: one flame render
        /// of this many pixels per <see cref="PlateauCoveragePeriodSeconds"/>.</summary>
        internal const int PlateauCoverageTilePx = 128;
        internal const double PlateauCoveragePeriodSeconds = 0.25;

        internal const string PlateauSignalParticles = "particles";
        internal const string PlateauSignalCoverage = "coverage";

        // ----- capture (E.3) -----

        /// <summary>Samples per FX view (N); a tile's alpha encodes k of N exactly for N up to 255.</summary>
        internal const int Samples = 16;
        internal const int MaxSamples = 255;

        internal const string ViewFxSideA = "fx-side-a";
        internal const string ViewFxSideB = "fx-side-b";
        internal const string ViewFxBottom = "fx-bottom";
        internal const string ViewFxFar = "fx-far";

        /// <summary>The four FX views, the FX atlas's columns.</summary>
        internal static readonly string[] Views = { ViewFxSideA, ViewFxSideB, ViewFxBottom, ViewFxFar };

        internal const string LayerBody = "body";
        internal const string LayerFlame = "flame";
        internal const string LayerSmoke = "smoke";

        /// <summary>The renderer layers (<see cref="ClassifyFxRenderer"/>).</summary>
        internal static readonly string[] RendererLayers = { LayerBody, LayerFlame, LayerSmoke };

        /// <summary>The two FX layers the instrument measures.</summary>
        internal static readonly string[] FxLayers = { LayerFlame, LayerSmoke };

        internal const string SideReal = "real";
        internal const string SideGhost = "ghost";
        internal const string SideGhostStart = "ghostStart";
        internal const string SideGhostAll = "ghostAll";

        /// <summary>Every side an FX case may capture (<c>ghostAll</c> on an rcs case only).</summary>
        internal static readonly string[] Sides = { SideReal, SideGhost, SideGhostStart, SideGhostAll };

        /// <summary>The strip: frames of <c>fx-side-a</c> per side, one every second sample frame.</summary>
        internal const int StripFrames = 12;
        internal const int StripEverySampleFrames = 2;

        internal const double FramingNearParticleM = 200.0;
        internal const double FramingClampM = 80.0;
        internal const double FramingPercentile = 0.95;
        internal const double FramingBodyLengths = 3.0;
        internal const double FramingBottomWiden = 2.0;

        internal const double PlateSpotDistanceM = 3.0;
        internal const double PlatePointDistanceM = 1.0;
        internal const double PlateShortRangeShare = 0.4;
        internal const double PlateFootprintMargin = 1.3;
        internal const double PlateMinSizeM = 2.0;
        internal const double PlateFixedSizeM = 3.0;
        internal const double PlateLitMinPct = 0.02;
        internal const int PlateLitMinLum = 8;

        internal const string LightTypeSpot = "Spot";
        internal const string LightTypePoint = "Point";

        // ----- the measures (E.4) -----

        /// <summary>CORE is k at least N times this; ENVELOPE is k at least 1.</summary>
        internal const double CoreFraction = 0.5;

        /// <summary>A smoke sample covers a pixel at this alpha byte or more.</summary>
        internal const int AlphaCovered = 128;

        /// <summary>
        /// A dust sample (P9, the <c>dust</c> layer's matte) covers a pixel at this alpha byte or
        /// more: the same 16 of 255 a flame sample needs over black. Stock's launch dust is a faint
        /// haze (start alpha <c>0.5 * ScaledFX</c>, 0.27 on the LV-T45 at 0.2 of its reach), whose
        /// matte stays far under the smoke line: on the 2026-11-28 flight `_1839` every LV-T45 dust
        /// case and both dust controls read no dust core at 128 while the warm-up's colour count
        /// saw 41k to 52k px of stock cloud.
        /// </summary>
        internal const int DustAlphaCovered = 16;

        /// <summary>A flame sample covers a pixel when its max channel is this or more.</summary>
        internal const int FlameValueMin = 16;

        /// <summary>A channel at this value is clipped (colour and brightness skip the pixel).</summary>
        internal const int SaturatedValue = 255;

        internal const int HueBins = 12;
        internal const double LuminanceR = 0.2126;
        internal const double LuminanceG = 0.7152;
        internal const double LuminanceB = 0.0722;

        internal const int PresenceMinPx = 64;
        internal const int SmokeMinPx = 256;
        internal const double SplitHalfPct = 0.10;

        // Fail defaults (starting guesses, re-pinned from the reading runs); warn is the stated fraction.
        internal const double OriginFailMinPx = 4.0;
        internal const double OriginFailLengthFraction = 0.10;
        internal const double LateralFailMinPx = 4.0;
        internal const double LateralFailLengthFraction = 0.05;
        internal const double OffsetWarnFraction = 0.75;
        internal const double LengthFailFraction = 0.25;
        internal const double LengthWarnFraction = 0.1875;
        internal const double WidthFailFraction = 0.30;
        internal const double WidthWarnFraction = 0.225;
        internal const double DirectionFailDeg = 10.0;
        internal const double DirectionWarnDeg = 7.5;
        internal const double CrossSectionAreaFailMin = 0.6;
        internal const double CrossSectionAreaFailMax = 1.6;
        internal const double CrossSectionAreaWarnMin = 0.7;
        internal const double CrossSectionAreaWarnMax = 1.4;
        internal const double CrossSectionOffsetFail = 0.1;
        internal const double ChromaFail = 0.06;
        internal const double HueL1Fail = 0.5;
        internal const double ColourWarnFraction = 0.5;
        internal const double BrightnessWarnMin = 0.5;
        internal const double BrightnessWarnMax = 2.0;
        internal const double CoreIouWarnMin = 0.35;

        internal const string MeasurePresence = "presence";
        internal const string MeasureOrigin = "origin";
        internal const string MeasureLateral = "lateral";
        internal const string MeasureLength = "length";
        internal const string MeasureWidth = "width";
        internal const string MeasureDirection = "direction";
        internal const string MeasureCrossSection = "cross-section";
        internal const string MeasureColour = "colour";
        internal const string MeasureBrightness = "brightness";
        internal const string MeasureSmoke = "smoke";
        internal const string MeasureCoreIou = "core-iou";

        /// <summary>Every FX measure, in the E.4 table order.</summary>
        internal static readonly string[] Measures =
        {
            MeasurePresence, MeasureOrigin, MeasureLateral, MeasureLength, MeasureWidth,
            MeasureDirection, MeasureCrossSection, MeasureColour, MeasureBrightness, MeasureSmoke,
            MeasureCoreIou,
        };

        /// <summary>The measures an rcs case reports and never judges (R4: they depend on the
        /// power the ghost's all-nozzle firing sets).</summary>
        internal static readonly string[] RcsReportOnlyMeasures = { MeasureLength, MeasureWidth, MeasureBrightness };

        internal const string ReasonFxMissing = "fx-missing";
        internal const string ReasonFxExtra = "fx-extra";
        internal const string ReasonSmokeMissing = "smoke-missing";
        internal const string ReasonSmokeExtra = "smoke-extra";

        // ----- flags, tags and caps (E.2 to E.5) -----

        internal const string TagFxNotPlateauedPrefix = "fx-not-plateaued:";
        internal const string CapFxUnsettled = "fx-unsettled";
        internal const string FlagFxFramingClamped = "fx-framing-clamped";
        internal const string FlagRcsKnownDifferencePrefix = "rcs-known-difference:";

        // ----- waves (E.8) -----

        internal const int MaxFxWaveCases = 4;

        /// <summary>One plume or rcs case's accumulation: 16 sample frames on each of four
        /// views of about 35 ms each (E0 U6), plus the strip.</summary>
        internal const double FxCaptureSecondsPerCase = 3.0;

        /// <summary>One plate case's capture: four views, two renders.</summary>
        internal const double PlateCaptureSecondsPerCase = 0.5;

        /// <summary>The literal the per-step FX count line starts with.</summary>
        internal const string FxCountsLiteral = "fx cases:";

        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

        // =====================================================================================
        // enumeration (E.1)
        // =====================================================================================

        /// <summary>
        /// The FX cases of one part and what it leaves out (E.1), at <paramref name="baseKey"/>'s
        /// part, source and base skin (ruling R2). Plume: every <c>as ModuleEngines</c> module
        /// (<c>FlightRecorder.CheckEngineState</c>), <c>burn-full</c> and <c>burn-low</c> (a
        /// throttle-locked engine: <c>burn-full</c> only, <c>fx-throttle-locked</c>), and the same
        /// two on the vessel's main throttle (<c>main-full</c>, <c>main-low</c>; none for a
        /// throttle-locked engine, which ignores it), in the
        /// <c>air</c> context when it breathes air or burns sea water (<c>fx-needs-air</c>,
        /// <c>fx-needs-water</c> for an orbit run). RCS: every <c>as ModuleRCS</c> module,
        /// <c>rcs-fire</c>, in the <c>air</c> context when it burns sea water. Heat: every module named
        /// <c>ModuleAnimateHeat</c> (<c>PollAnimateHeat</c>), <c>heat-medium</c> and
        /// <c>heat-hot</c>. A lamp: the first <c>ModuleLight</c> (the recorder's light check),
        /// <c>lit</c> in the <c>plate</c> context (<c>fx-no-light</c> when the prefab has no
        /// <c>Light</c>). A <c>ModuleAblator</c> is <c>fx-ablator-char</c>.
        /// </summary>
        internal static PartParityFxEnumeration Enumerate(PartParityStatePart part, PartParityCaseKey baseKey)
        {
            var r = new PartParityFxEnumeration();
            if (part == null || part.Modules == null) return r;
            string name = part.Name ?? baseKey?.Part;
            bool multiMode = false;
            foreach (PartParityStateModule m in part.Modules)
            {
                if (m == null) continue;
                if (m.Named(ModuleMultiModeEngine)) multiMode = true;
            }
            var cases = new List<PartParityFxOption>();
            int engineKey = 0, rcsKey = 0;
            foreach (PartParityStateModule m in part.Modules)
            {
                if (m == null) continue;
                if (m.Implements(TypeEngines)) AddPlume(part, name, m, engineKey++, multiMode, cases, r);
                if (m.Implements(TypeRcs))
                {
                    bool water = HasPropellant(m, WaterPropellant);
                    PartParityFxOption rcs = Option(FamilyRcs, m, StateRcsFire,
                        water ? PartParityStateRules.ContextAir : PartParityStateRules.ContextAlone);
                    rcs.RecorderKeyIndex = rcsKey++;
                    rcs.NeedsWater = water;
                    cases.Add(rcs);
                    if (water) r.Exclusions.Add(NotInOrbit(name, FamilyRcs, m, ExcludeNeedsWater));
                }
                if (m.Named(ModuleAnimateHeat))
                {
                    cases.Add(HeatOption(m, StateHeatMedium, HeatMediumScalar));
                    cases.Add(HeatOption(m, StateHeatHot, HeatHotScalar));
                }
                if (m.Implements(TypeAblator))
                    r.Exclusions.Add(new PartParityFxExclusion
                        { Part = name, Module = m.Name, ModuleIndex = m.Index, Reason = ExcludeAblatorChar });
            }
            foreach (PartParityStateModule m in part.Modules)
            {
                if (m == null || !m.Implements(TypeLight)) continue;
                if (part.LightCount == 0)
                    r.Exclusions.Add(new PartParityFxExclusion
                    {
                        Part = name, Family = FamilyLight, Module = m.Name, ModuleIndex = m.Index,
                        Reason = ExcludeNoLight, Context = ContextPlate,
                    });
                else cases.Add(Option(FamilyLight, m, StateLit, ContextPlate));
                break;
            }
            BuildKeys(cases, baseKey, name, r);
            return r;
        }

        private static void AddPlume(PartParityStatePart statePart, string part, PartParityStateModule m, int keyIndex,
            bool multiMode, List<PartParityFxOption> cases, PartParityFxEnumeration r)
        {
            bool air = BreathesAir(m), water = HasPropellant(m, WaterPropellant);
            bool locked = PartParityStateRules.ParseBool(m.Value(KeyThrottleLocked), false);
            string context = air || water ? PartParityStateRules.ContextAir : PartParityStateRules.ContextAlone;
            if (m.Named(TypeEngines) && statePart.PowerEffectLights > 0)
            {
                r.Exclusions.Add(new PartParityFxExclusion
                {
                    Part = part, Family = FamilyPlume, Module = m.Name, ModuleIndex = m.Index,
                    Reason = ExcludeCannotStart, Context = context,
                });
                return;
            }
            int first = cases.Count;
            PartParityFxOption full = PlumeOption(m, StateBurnFull, BurnFullThrottle, context, air, locked, multiMode);
            full.RecorderKeyIndex = keyIndex;
            cases.Add(full);
            if (locked)
                r.Exclusions.Add(new PartParityFxExclusion
                {
                    Part = part, Family = FamilyPlume, Module = m.Name, ModuleIndex = m.Index,
                    Reason = ExcludeThrottleLocked, Context = context,
                });
            else
            {
                PartParityFxOption low = PlumeOption(m, StateBurnLow, BurnLowThrottle, context, air, locked, multiMode);
                low.RecorderKeyIndex = keyIndex;
                cases.Add(low);
                bool glow = GlowReadsMainThrottle(statePart, keyIndex);
                foreach (PartParityFxOption main in new[]
                {
                    PlumeOption(m, StateMainFull, BurnFullThrottle, context, air, locked, multiMode),
                    PlumeOption(m, StateMainLow, BurnLowThrottle, context, air, locked, multiMode),
                })
                {
                    main.RecorderKeyIndex = keyIndex;
                    main.MainThrottle = true;
                    main.MainThrottleGlow = glow;
                    cases.Add(main);
                }
            }
            for (int i = first; i < cases.Count; i++)
            {
                cases[i].NeedsWater = water;
                cases[i].DiscSwapSeconds = DiscSwapSecondsFor(statePart, cases[i].EngineAccelerationSpeed);
                cases[i].IgnitionPlumeSeconds = statePart.IgnitionPlumeSeconds;
                if (!(statePart.IgnitionPlumeSeconds > 0.0))
                    cases[i].PlumeGrowthSeconds = statePart.PlumeGrowthSeconds?.Invoke(cases[i].Throttle) ?? 0.0;
            }
            if (air || water)
                r.Exclusions.Add(NotInOrbit(part, FamilyPlume, m, water ? ExcludeNeedsWater : ExcludeNeedsAir));
        }

        private static PartParityFxExclusion NotInOrbit(string part, string family, PartParityStateModule m, string reason)
            => new PartParityFxExclusion
            {
                Part = part, Family = family, Module = m.Name, ModuleIndex = m.Index,
                Reason = reason, Context = PartParityStateRules.ContextAlone,
            };

        /// <summary>Whether the engine burns one of <see cref="AirPropellants"/>.</summary>
        internal static bool BreathesAir(PartParityStateModule m)
        {
            foreach (string p in AirPropellants) if (HasPropellant(m, p)) return true;
            return false;
        }

        private static PartParityFxOption PlumeOption(PartParityStateModule m, string state, double throttle,
            string context, bool air, bool locked, bool multiMode)
        {
            PartParityFxOption o = Option(FamilyPlume, m, state, context);
            o.Throttle = throttle;
            o.AirBreathing = air;
            o.ThrottleLocked = locked;
            o.UseEngineResponseTime = PartParityStateRules.ParseBool(m.Value(KeyUseEngineResponseTime), false);
            if (double.TryParse(m.Value(KeyEngineAccelerationSpeed), NumberStyles.Float, Ic, out double accel))
                o.EngineAccelerationSpeed = accel;
            o.EngineId = m.Value(KeyEngineId);
            o.MultiMode = multiMode;
            return o;
        }

        private static PartParityFxOption HeatOption(PartParityStateModule m, string state, double scalar)
        {
            PartParityFxOption o = Option(FamilyHeat, m, state, PartParityStateRules.ContextAlone);
            o.HeatScalar = scalar;
            return o;
        }

        private static PartParityFxOption Option(string family, PartParityStateModule m, string state,
            string context)
            => new PartParityFxOption
            {
                Family = family, Module = m.Name, ModuleIndex = m.Index, RecorderKeyIndex = m.Index,
                State = state, Context = context,
            };

        /// <summary>
        /// Whether a glow of the part reads the vessel's main throttle while the engine at
        /// <paramref name="engineKey"/> (its position among the part's engine modules) runs.
        /// Decompiled <c>FXModuleAnimateThrottle</c> / <c>FXModuleThrottleEffects</c>: with
        /// <c>dependOnEngineState</c> the target is the named engine's output
        /// (<c>dependOnOutput</c>) or throttle (<c>dependOnThrottle</c>), and
        /// <c>vessel.ctrlState.mainThrottle</c> with neither; without it, always the main throttle.
        /// A module whose config nothing read counts as no such glow.
        /// </summary>
        internal static bool GlowReadsMainThrottle(PartParityStatePart part, int engineKey)
        {
            if (part?.Modules == null) return false;
            var engineIds = new List<string>();
            bool multiMode = false;
            foreach (PartParityStateModule m in part.Modules)
            {
                if (m == null) continue;
                if (m.Implements(TypeEngines)) engineIds.Add(m.Value(KeyEngineId) ?? string.Empty);
                if (m.Named(ModuleMultiModeEngine)) multiMode = true;
            }
            foreach (PartParityStateModule m in part.Modules)
            {
                if (m?.Config == null || (!m.Implements(TypeThrottleGlow) && !m.Implements(TypeThrottleEffects))) continue;
                if (!PartParityStateRules.ParseBool(m.Value(KeyDependOnEngineState), false)) return true;
                if (PartParityStateRules.ParseBool(m.Value(KeyDependOnOutput), false)
                    || PartParityStateRules.ParseBool(m.Value(KeyDependOnThrottle), false)) continue;
                // The part's MultiModeEngine is whichever of its engines runs; with none, stock's
                // lookup (PartModuleList.FindEngineInterface) goes on to the name, then the index.
                if (multiMode && PartParityStateRules.ParseBool(m.Value(KeyPreferMultiMode), false)) return true;
                string named = m.Value(KeyEngineName);
                int engine = string.IsNullOrEmpty(named)
                    ? (int.TryParse(m.Value(KeyEngineIndex), NumberStyles.Integer, Ic, out int i) ? i : 0)
                    : engineIds.IndexOf(named);
                if (engine == engineKey) return true;
            }
            return false;
        }

        /// <summary>Whether the module's MODULE node has a <c>PROPELLANT</c> child of that name.</summary>
        internal static bool HasPropellant(PartParityStateModule m, string propellant)
        {
            if (m?.Config == null) return false;
            foreach (ConfigNode p in m.Config.GetNodes(NodePropellant))
                if (string.Equals(p.GetValue(KeyPropellantName), propellant, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>The case keys, the same-word tiebreak of D.1 applied over (word, context).</summary>
        private static void BuildKeys(List<PartParityFxOption> cases, PartParityCaseKey baseKey, string name,
            PartParityFxEnumeration r)
        {
            string part = baseKey?.Part ?? name;
            string source = baseKey?.Source;
            string skin = baseKey?.Skin ?? TestCommandPartParitySweep.DefaultSkinName;
            foreach (PartParityFxOption o in cases)
            {
                int same = 0;
                foreach (PartParityFxOption other in cases)
                    if (other.State == o.State && other.Context == o.Context) same++;
                r.Cases.Add(new PartParityCaseKey
                {
                    Part = part, Source = source, Skin = skin, SkinOrdinal = 0,
                    State = same > 1 ? PartParityStateRules.TiebreakWord(o.State, o.ModuleIndex) : o.State,
                    Context = o.Context, FxOption = o,
                });
            }
        }

        /// <summary>Whether an exclusion belongs in a run's list: an air run lists only the
        /// exclusions of air cases, an orbit run every other one.</summary>
        internal static bool ExclusionApplies(PartParityFxExclusion e, bool airRun)
            => e != null && (string.Equals(e.Context, PartParityStateRules.ContextAir, StringComparison.Ordinal) == airRun);

        /// <summary>Whether an FX key belongs to a run: its family is one the run's <c>fx=</c>
        /// words select, and its context is the air context exactly when the run is an air run. A
        /// main-throttle case is selected by <c>plume-main</c>, or by <c>plume</c> when a glow reads
        /// that throttle; <c>plume-main</c> selects nothing else.</summary>
        internal static bool KeySelected(PartParityCaseKey key, IList<string> fxWords, bool airRun)
        {
            PartParityFxOption o = key?.FxOption;
            if (o == null || fxWords == null) return false;
            bool family = false;
            foreach (string w in fxWords)
            {
                if (!string.Equals(FamilyForArg(w), o.Family, StringComparison.Ordinal)
                    || string.Equals(w, ArgPlumeAir, StringComparison.Ordinal)) continue;
                bool wantsMain = string.Equals(w, ArgPlumeMain, StringComparison.Ordinal);
                if (wantsMain ? o.MainThrottle : !o.MainThrottle || o.MainThrottleGlow) { family = true; break; }
            }
            if (!family) return false;
            bool air = string.Equals(o.Context, PartParityStateRules.ContextAir, StringComparison.Ordinal);
            return air == airRun;
        }

        /// <summary>The case an FX run plans for a key: the key itself when it is selected
        /// (<see cref="KeySelected"/>), the same burn taken into the air for a rocket engine's orbit
        /// plume under <c>plume-air</c>, else null.</summary>
        internal static PartParityCaseKey PlannedKey(PartParityCaseKey key, IList<string> fxWords, bool airRun)
        {
            if (KeySelected(key, fxWords, airRun)) return key;
            PartParityFxOption o = key?.FxOption;
            return airRun && o != null && fxWords != null && fxWords.Contains(ArgPlumeAir)
                   && o.Family == FamilyPlume && !o.MainThrottle && o.Context == PartParityStateRules.ContextAlone
                ? TakenIntoAir(key) : null;
        }

        /// <summary>An orbit case held in the air. The key it came from keeps its context.</summary>
        internal static PartParityCaseKey TakenIntoAir(PartParityCaseKey orbit)
            => new PartParityCaseKey
            {
                Part = orbit.Part, Source = orbit.Source, Skin = orbit.Skin, SkinOrdinal = orbit.SkinOrdinal,
                SkinOption = orbit.SkinOption, State = orbit.State, StateOption = orbit.StateOption,
                Context = PartParityStateRules.ContextAir,
                FxOption = orbit.FxOption.InContext(PartParityStateRules.ContextAir),
            };

        // =====================================================================================
        // counts (the per-step Info line)
        // =====================================================================================

        /// <summary>
        /// <c>fx cases: fx=&lt;..&gt; contexts=&lt;..&gt; install=&lt;n&gt; (&lt;family&gt;=&lt;n&gt; ...)
        /// planned=&lt;n&gt; excluded=&lt;n&gt; (&lt;reason&gt;=&lt;n&gt; ...)</c>, families and reasons in
        /// their table order, zero counts left out.
        /// </summary>
        internal static string FormatCounts(string fx, string contexts, IEnumerable<PartParityCaseKey> install,
            int planned, IEnumerable<PartParityFxExclusion> excluded)
        {
            var byFamily = new Dictionary<string, int>(StringComparer.Ordinal);
            int total = 0;
            if (install != null)
                foreach (var k in install)
                {
                    if (k?.FxOption == null) continue;
                    total++;
                    Bump(byFamily, k.FxOption.Family);
                }
            var byReason = new Dictionary<string, int>(StringComparer.Ordinal);
            int ex = 0;
            if (excluded != null)
                foreach (var e in excluded)
                {
                    if (e == null) continue;
                    ex++;
                    Bump(byReason, e.Reason);
                }
            var sb = new StringBuilder(FxCountsLiteral);
            sb.Append(" fx=").Append(fx ?? TestCommandPartParitySweep.ArgNoneToken)
                .Append(" contexts=").Append(contexts ?? TestCommandPartParitySweep.ArgNoneToken)
                .Append(" install=").Append(total.ToString(Ic)).Append(" (");
            AppendCounts(sb, Families, BuiltFamilies, byFamily);
            sb.Append(") planned=").Append(planned.ToString(Ic))
                .Append(" excluded=").Append(ex.ToString(Ic)).Append(" (");
            AppendCounts(sb, ExclusionReasons, BuiltExclusionReasons, byReason);
            return sb.Append(')').ToString();
        }

        private static void Bump(Dictionary<string, int> d, string key)
        {
            d.TryGetValue(key ?? string.Empty, out int n);
            d[key ?? string.Empty] = n + 1;
        }

        private static void AppendCounts(StringBuilder sb, string[] order, string[] then, Dictionary<string, int> counts)
        {
            bool first = true;
            foreach (string[] list in new[] { order, then })
                foreach (string k in list)
                {
                    if (!counts.TryGetValue(k, out int n) || n == 0) continue;
                    if (!first) sb.Append(' ');
                    sb.Append(k).Append('=').Append(n.ToString(Ic));
                    first = false;
                }
        }

        // =====================================================================================
        // drive (E.2)
        // =====================================================================================

        /// <summary>The <c>requestedThrottle</c> stock gives an engine on the main throttle of a
        /// vessel under control (decompiled <c>ModuleEngines.UpdateThrottle</c>:
        /// <c>ctrlState.mainThrottle * (thrustPercentage * 0.01f)</c>). A lone engine has no command
        /// module, so stock skips that assignment and keeps the value the engine holds; a
        /// main-throttle case writes it every physics step.</summary>
        internal static float RequestedThrottleFor(float mainThrottle, float thrustPercentage)
            => mainThrottle * (thrustPercentage * 0.01f);

        /// <summary>A main-throttle case's vessel holds its throttle and its engine follows it.</summary>
        internal static bool MainThrottleHeld(double vesselMainThrottle, bool independentThrottle, double requested)
            => !independentThrottle && !double.IsNaN(vesselMainThrottle) && !double.IsNaN(requested)
               && Math.Abs(vesselMainThrottle - requested) <= ThrottleDoneTolerance;

        /// <summary>The least time a case burns from its press before its ghosts are built (0 for
        /// none).</summary>
        internal static double MinBurnSeconds(PartParityFxOption o)
        {
            if (o == null) return 0.0;
            double glow = o.MainThrottle && o.MainThrottleGlow ? MainThrottleGlowBurnSeconds : 0.0;
            double disc = o.DiscSwapSeconds > 0.0 && o.DiscSwapSeconds <= MaxDiscSwapSeconds
                ? o.DiscSwapSeconds + DiscSwapPadSeconds : 0.0;
            double growth = o.PlumeGrowthSeconds > 0.0
                ? Math.Min(o.PlumeGrowthSeconds, MaxPlumeGrowthSeconds) + PlumeGrowthPadSeconds : 0.0;
            return Math.Max(Math.Max(glow, disc), growth);
        }

        /// <summary>
        /// The longest run-up to the disc among the part's Firespitter propellers, beside an engine
        /// of this acceleration. The module closes its share of full speed on 1 by
        /// <c>engineAccelerationSpeed / spinUpTime</c> a second and shows the disc above
        /// <c>rotorDiscFadeInStart</c> (decompiled <c>FSplanePropellerSpinner.Update</c>, with its
        /// field defaults). A case built before the swap compares blades with a disc.
        /// </summary>
        internal static double DiscSwapSecondsFor(PartParityStatePart part, double engineAccelerationSpeed)
        {
            double longest = 0.0;
            if (part?.Modules == null || !(engineAccelerationSpeed > 0.0)) return longest;
            foreach (PartParityStateModule m in part.Modules)
            {
                if (m == null || m.Name != ModPartModuleTable.FirespitterPropellerModuleName
                    || ParseDouble(m.Value("useRotorDiscSwap"), 0.0) != 1.0) continue;
                double from = ParseDouble(m.Value("rotorDiscFadeInStart"), 0.5);
                double seconds = ParseDouble(m.Value("spinUpTime"), 10.0);
                if (!(from > 0.0) || !(from < 1.0) || !(seconds > 0.0)) continue;
                longest = Math.Max(longest, -Math.Log(1.0 - from) * seconds / engineAccelerationSpeed);
            }
            return longest;
        }

        /// <summary>The <c>independentThrottlePercentage</c> a plume case authors: 100 or 30.</summary>
        internal static int IndependentThrottlePercentageFor(PartParityFxOption o)
            => o != null && o.State == StateBurnLow ? 30 : 100;

        /// <summary>The press timeout of a case before <c>state-timeout</c>.</summary>
        internal static double PressTimeoutSeconds(PartParityFxOption o)
        {
            switch (BucketFor(o))
            {
                case PartParityFxBucket.Spool: return SpoolPressTimeoutSeconds(o.Throttle, o.EngineAccelerationSpeed);
                case PartParityFxBucket.Rcs: return RcsTimeoutSeconds;
                case PartParityFxBucket.Heat: return HeatTimeoutSeconds;
                case PartParityFxBucket.Plate: return PlateTimeoutSeconds;
                default: return PlumeTimeoutSeconds;
            }
        }

        /// <summary>
        /// A spooling engine's press timeout: 45 s, or the time stock's own spool needs to come
        /// within <see cref="ThrottleDoneTolerance"/> of the request, with its margin, when that is
        /// longer (the Goliath's 0.06 /s needs 77 s; the Wheesley's 0.12 /s 38 s), capped. Stock
        /// moves the throttle by <c>Lerp(current, requested, engineAccelerationSpeed * dt)</c>
        /// (decompiled <c>ModuleEngines.UpdateThrottle</c>), so it closes on the request
        /// exponentially.
        /// </summary>
        internal static double SpoolPressTimeoutSeconds(double requested, double accelerationSpeed)
        {
            if (double.IsNaN(requested) || double.IsNaN(accelerationSpeed) || accelerationSpeed <= 0.0
                || requested <= ThrottleDoneTolerance)
                return SpoolTimeoutSeconds;
            double needed = SpoolTimeoutMargin * Math.Log(requested / ThrottleDoneTolerance) / accelerationSpeed;
            return Math.Min(SpoolTimeoutCapSeconds, Math.Max(SpoolTimeoutSeconds, needed));
        }

        /// <summary>The wave bucket of a case.</summary>
        internal static PartParityFxBucket BucketFor(PartParityFxOption o)
        {
            switch (o?.Family)
            {
                case FamilyRcs: return PartParityFxBucket.Rcs;
                case FamilyHeat: return PartParityFxBucket.Heat;
                case FamilyLight: return PartParityFxBucket.Plate;
                default: return o != null && o.UseEngineResponseTime ? PartParityFxBucket.Spool : PartParityFxBucket.Burn;
            }
        }

        /// <summary>
        /// A plume's done signal (E.2): the recorder's ignition predicate holds
        /// (<c>FlightRecorder.ShouldRecordEngineAsIgnited</c>), <c>currentThrottle</c> is within
        /// <see cref="ThrottleDoneTolerance"/> of the request, and the event route has recorded
        /// <c>EngineIgnited</c>.
        /// </summary>
        internal static bool PlumeReached(bool recorderIgnited, double currentThrottle, double requested, bool ignitedRecorded)
            => recorderIgnited && ignitedRecorded && !double.IsNaN(currentThrottle) && !double.IsNaN(requested)
               && Math.Abs(currentThrottle - requested) <= ThrottleDoneTolerance;

        /// <summary>
        /// The temperature a heat case writes for <paramref name="scalar"/>, inverting stock's
        /// <c>(T + lerpOffset) * lerpDivRecip</c> over the module's LIVE lerp fields
        /// (decompiled <c>ModuleAnimateHeat.HeatEffectStartup</c> / <c>UpdateHeatEffect</c>);
        /// NaN when the reciprocal cannot be inverted.
        /// </summary>
        internal static double HeatTemperatureFor(double scalar, double lerpOffset, double lerpDivRecip)
        {
            if (double.IsNaN(lerpDivRecip) || double.IsInfinity(lerpDivRecip) || lerpDivRecip <= 0.0
                || double.IsNaN(scalar) || double.IsNaN(lerpOffset))
                return double.NaN;
            return scalar / lerpDivRecip - lerpOffset;
        }

        /// <summary>A heat case is done when the recorder's heat reader reads the target within
        /// <see cref="HeatDoneTolerance"/> and <c>PollAnimateHeat</c> emitted the level's event.</summary>
        internal static bool HeatReached(double readScalar, double target, bool levelEventEmitted)
            => levelEventEmitted && !double.IsNaN(readScalar) && Math.Abs(readScalar - target) <= HeatDoneTolerance;

        /// <summary>The hold kept the case still at render time (E0 U3).</summary>
        internal static bool HoldOk(double maxRenderDriftM)
            => !double.IsNaN(maxRenderDriftM) && maxRenderDriftM < HoldMaxDriftM;

        // =====================================================================================
        // RCS input (E.2, E0 U2)
        // =====================================================================================

        /// <summary>The 26 directions of the unit cube in their fixed tie order: 6 faces, 12
        /// edges, 8 corners, each normalised.</summary>
        internal static List<double[]> RcsCandidateDirections()
        {
            var dirs = new List<double[]>();
            for (int axis = 0; axis < 3; axis++)
                for (int s = 1; s >= -1; s -= 2)
                {
                    var d = new double[3];
                    d[axis] = s;
                    dirs.Add(d);
                }
            int[][] pairs = { new[] { 0, 1 }, new[] { 0, 2 }, new[] { 1, 2 } };
            double e = 1.0 / Math.Sqrt(2.0);
            foreach (int[] p in pairs)
                foreach (int sa in new[] { 1, -1 })
                    foreach (int sb in new[] { 1, -1 })
                    {
                        var d = new double[3];
                        d[p[0]] = sa * e;
                        d[p[1]] = sb * e;
                        dirs.Add(d);
                    }
            double c = 1.0 / Math.Sqrt(3.0);
            foreach (int sx in new[] { 1, -1 })
                foreach (int sy in new[] { 1, -1 })
                    foreach (int sz in new[] { 1, -1 })
                        dirs.Add(new[] { sx * c, sy * c, sz * c });
            return dirs;
        }

        /// <summary>
        /// The RCS input that fires the most nozzles evenly (E.2), over the prefab's thrusters
        /// in the reference frame, before the spawn (so no trial input fires). Stock fires nozzle
        /// i at <c>Dot(axis_i, input)</c> above its deadband (<see cref="RcsStockDeadband"/>) and skips an inactive thruster or one at the
        /// world origin (decompiled <c>ModuleRCS.FixedUpdate</c>, E0 U2). A direction with a
        /// component on an axis the module disables (<paramref name="enableX"/> gates the
        /// reference x, <paramref name="enableZ"/> y, <paramref name="enableY"/> z, as
        /// <c>inputLin = (X, Z, Y)</c>) is not a candidate. Ranked by the nozzles at
        /// <see cref="RcsEvenFraction"/> of the strongest or more, then the smallest spread
        /// between the forces of every nozzle that fires (above <see cref="RcsFireEpsilon"/>, so
        /// a weak extra nozzle counts against a direction), then the largest mean of those
        /// forces; a tie keeps the earlier direction. Null when no direction fires any nozzle.
        /// </summary>
        internal static PartParityRcsChoice ChooseRcsInput(IList<PartParityRcsThruster> thrusters,
            bool enableX = true, bool enableY = true, bool enableZ = true)
        {
            if (thrusters == null || thrusters.Count == 0) return null;
            PartParityRcsChoice best = null;
            foreach (double[] d in RcsCandidateDirections())
            {
                if ((!enableX && d[0] != 0.0) || (!enableZ && d[1] != 0.0) || (!enableY && d[2] != 0.0)) continue;
                PartParityRcsChoice c = ScoreRcsDirection(thrusters, d);
                if (c == null) continue;
                if (best == null || RcsBetter(c, best)) best = c;
            }
            return best;
        }

        /// <summary>One candidate direction's score (null when it fires no nozzle).</summary>
        internal static PartParityRcsChoice ScoreRcsDirection(IList<PartParityRcsThruster> thrusters, double[] d)
        {
            var forces = new double[thrusters.Count];
            double strongest = 0.0;
            for (int i = 0; i < thrusters.Count; i++)
            {
                forces[i] = RcsNozzleForce(thrusters[i], d);
                strongest = Math.Max(strongest, forces[i]);
            }
            if (strongest <= RcsFireEpsilon) return null;
            var c = new PartParityRcsChoice { Direction = (double[])d.Clone(), Forces = forces };
            double min = double.MaxValue, max = 0.0, sum = 0.0;
            for (int i = 0; i < forces.Length; i++)
            {
                if (forces[i] >= RcsEvenFraction * strongest) c.Counted++;
                if (forces[i] <= RcsFireEpsilon) continue;
                c.Fired.Add(i);
                sum += forces[i];
                min = Math.Min(min, forces[i]);
                max = Math.Max(max, forces[i]);
            }
            c.Spread = max - min;
            c.Mean = sum / c.Fired.Count;
            return c;
        }

        /// <summary>One nozzle's force for a unit input direction: 0 for a thruster stock skips or
        /// leaves under its deadband (<see cref="RcsStockDeadband"/>).</summary>
        internal static double RcsNozzleForce(PartParityRcsThruster t, double[] d)
        {
            if (t == null || !t.Active || t.AtOrigin || t.Axis == null || t.Axis.Length != 3 || d == null) return 0.0;
            double n = Math.Sqrt(t.Axis[0] * t.Axis[0] + t.Axis[1] * t.Axis[1] + t.Axis[2] * t.Axis[2]);
            if (n <= 0.0 || double.IsNaN(n)) return 0.0;
            double dot = (t.Axis[0] * d[0] + t.Axis[1] * d[1] + t.Axis[2] * d[2]) / n;
            return dot > RcsStockDeadband ? dot : 0.0;
        }

        private const double RcsScoreEpsilon = 1e-9;

        private static bool RcsBetter(PartParityRcsChoice a, PartParityRcsChoice b)
        {
            if (a.Counted != b.Counted) return a.Counted > b.Counted;
            if (Math.Abs(a.Spread - b.Spread) > RcsScoreEpsilon) return a.Spread < b.Spread;
            return a.Mean > b.Mean + RcsScoreEpsilon;
        }

        /// <summary>The <c>ctrlState</c> the press feeds for a reference-frame direction:
        /// <c>{X, Y, Z}</c> with <c>X = d.x</c>, <c>Z = d.y</c>, <c>Y = d.z</c>, the inverse of
        /// <c>ModuleRCS.Update</c>'s <c>inputLin = (X, Z, Y)</c>.</summary>
        internal static double[] RcsCtrlStateFor(double[] direction)
            => direction == null || direction.Length != 3 ? null : new[] { direction[0], direction[2], direction[1] };

        /// <summary>
        /// The press check (E0 U2): the nozzles stock fired (force above
        /// <see cref="RcsFireEpsilon"/>) are exactly the predicted ones; else
        /// <paramref name="detail"/> names both sets and the case is <c>rcs-input-mismatch</c>.
        /// </summary>
        internal static bool RcsFiredMatches(IList<int> predicted, IList<double> observedForces, out string detail)
        {
            var fired = new List<int>();
            if (observedForces != null)
                for (int i = 0; i < observedForces.Count; i++)
                    if (observedForces[i] > RcsFireEpsilon) fired.Add(i);
            var want = predicted != null ? new List<int>(predicted) : new List<int>();
            want.Sort();
            bool same = want.Count == fired.Count;
            for (int i = 0; same && i < want.Count; i++) same = want[i] == fired[i];
            detail = same ? null : "predicted=" + Join(want) + " fired=" + Join(fired);
            return same;
        }

        private static string Join(List<int> v)
        {
            var parts = new string[v.Count];
            for (int i = 0; i < v.Count; i++) parts[i] = v[i].ToString(Ic);
            return "[" + string.Join(",", parts) + "]";
        }

        /// <summary><c>rcsPowerRatio</c>: the recorded mean power over the mean fired-nozzle
        /// force; NaN when nothing fired.</summary>
        internal static double RcsPowerRatio(double recordedPower, IList<double> firedForces)
        {
            if (firedForces == null || firedForces.Count == 0 || double.IsNaN(recordedPower)) return double.NaN;
            double sum = 0.0;
            foreach (double f in firedForces) sum += f;
            double mean = sum / firedForces.Count;
            return mean > 0.0 ? recordedPower / mean : double.NaN;
        }

        /// <summary>
        /// One route's ghost RCS nozzles beside the nozzles stock fired (todo
        /// GHOST-RCS-ANGLED-PUFF-DIRECTION): the recorded mask (<c>none</c> for -1), whether the
        /// module can use it, the nozzles the ghost built a puff for, the nozzles it draws
        /// (<paramref name="drawnMask"/> -1 = every built one) and the one power each drawn
        /// nozzle runs at. <c>firedNotDrawn</c> names a fired nozzle with no drawn puff (stock
        /// lights emitter i for nozzle i, and every emitter for an index past its list:
        /// decompiled <c>ModelMultiParticleFX.OnEvent</c>); <c>drawnNotFired</c> a drawn nozzle
        /// stock did not fire, which lowers the shared power of the others.
        /// </summary>
        internal static string FormatRcsGhostNozzles(string route, int nozzleMask, bool maskUsable,
            int mappedMask, int drawnMask, double recordedPower, double nozzlePower, IList<int> fired)
        {
            int effective = drawnMask < 0 ? mappedMask : drawnMask;
            var firedSet = new HashSet<int>();
            var firedNotDrawn = new List<int>();
            if (fired != null)
                foreach (int i in fired)
                {
                    firedSet.Add(i);
                    if (i < 0 || i >= 31 || (effective & (1 << i)) == 0) firedNotDrawn.Add(i);
                }
            var drawnNotFired = new List<int>();
            for (int i = 0; i < 31; i++)
                if ((effective & (1 << i)) != 0 && !firedSet.Contains(i)) drawnNotFired.Add(i);
            int lit = 0;
            for (int i = 0; i < 31; i++) if ((effective & (1 << i)) != 0) lit++;
            var sb = new StringBuilder();
            sb.Append("RCS ghost route=").Append(route ?? "-")
              .Append(" mask=").Append(nozzleMask < 0 ? "none" : FormatHexMask(nozzleMask))
              .Append(" usable=").Append(maskUsable ? "true" : "false")
              .Append(" mapped=").Append(FormatHexMask(mappedMask))
              .Append(" drawn=").Append(drawnMask < 0 ? "all" : FormatHexMask(drawnMask))
              .Append(" lit=").Append(lit.ToString(Ic))
              .Append(" recorded=").Append(recordedPower.ToString("0.000", Ic))
              .Append(" nozzlePower=").Append(nozzlePower.ToString("0.000", Ic))
              .Append(" fired=").Append(Join(fired != null ? new List<int>(fired) : new List<int>()))
              .Append(" firedNotDrawn=").Append(Join(firedNotDrawn))
              .Append(" drawnNotFired=").Append(Join(drawnNotFired));
            return sb.ToString();
        }

        private static string FormatHexMask(int mask) => "0x" + mask.ToString("X", Ic);

        /// <summary>The R4 known-difference flag: <c>rcs-known-difference:nozzles=&lt;fired&gt;/&lt;total&gt;,power=&lt;ratio&gt;</c>.</summary>
        internal static string FormatRcsKnownDifference(int fired, int total, double powerRatio)
            => FlagRcsKnownDifferencePrefix + "nozzles=" + fired.ToString(Ic) + "/" + total.ToString(Ic)
               + ",power=" + (double.IsNaN(powerRatio) || double.IsInfinity(powerRatio) ? "null" : powerRatio.ToString("0.000", Ic));

        // =====================================================================================
        // plateau (E.2)
        // =====================================================================================

        /// <summary>The signal a side plateaus on: its live particle count, or its flame
        /// coverage when it has no particle system or its flame systems read 0 particles while
        /// they draw (E0 U5).</summary>
        internal static string PlateauSignalFor(bool hasParticleSystems, bool flameReadsZeroWhileDrawing)
            => hasParticleSystems && !flameReadsZeroWhileDrawing ? PlateauSignalParticles : PlateauSignalCoverage;

        /// <summary>
        /// A side has plateaued once it ran at least its longest particle lifetime since its
        /// prime and its signal moved less than <see cref="PlateauMaxChange"/> of its largest
        /// value over the last <see cref="PlateauWindowSeconds"/> (a signal at 0 throughout is
        /// settled: a side that draws nothing is judged as missing, not waited on).
        /// </summary>
        internal static bool PlateauSettled(double runSeconds, double longestLifetimeSeconds,
            double windowMin, double windowMax)
        {
            if (double.IsNaN(runSeconds) || double.IsNaN(windowMin) || double.IsNaN(windowMax)) return false;
            double life = double.IsNaN(longestLifetimeSeconds) || longestLifetimeSeconds < 0.0 ? 0.0 : longestLifetimeSeconds;
            if (runSeconds < life) return false;
            if (windowMax <= 0.0) return true;
            return windowMax - windowMin < PlateauMaxChange * windowMax;
        }

        /// <summary>How long after the last prime a case waits for its plateau: the flat cap, or
        /// past its longest particle lifetime (over its sides) when that is later.</summary>
        internal static double PlateauCapFor(double longestLifetimeSeconds)
        {
            if (double.IsNaN(longestLifetimeSeconds)) return PlateauCapSeconds;
            return Math.Min(PlateauLifetimeCapSeconds,
                Math.Max(PlateauCapSeconds, longestLifetimeSeconds + PlateauLifetimeMarginSeconds));
        }

        /// <summary>Whether a case's warm-up is over with its sides still moving: at the cap, or at
        /// once for a plume that an ignition curve draws and that never stands still.</summary>
        internal static bool WarmUpOver(PartParityFxOption o, double sinceLastPrimeSeconds, double longestLifetimeSeconds)
            => (o != null && o.IgnitionPlumeSeconds > 0.0) || sinceLastPrimeSeconds >= PlateauCapFor(longestLifetimeSeconds);

        /// <summary>The seconds between the first recorded ignition of an engine and
        /// <paramref name="ut"/>; NaN without one.</summary>
        internal static double SecondsSinceIgnition(IList<PartEvent> events, uint pid, int moduleIndex, double ut)
        {
            for (int i = 0; events != null && i < events.Count; i++)
                if (events[i].eventType == PartEventType.EngineIgnited && events[i].partPersistentId == pid
                    && events[i].moduleIndex == moduleIndex) return ut - events[i].ut;
            return double.NaN;
        }

        /// <summary>The line that tells whether an ignition plume was photographed while it showed;
        /// PP-141 requires <c>inside=true</c>.</summary>
        internal static string FormatIgnitionPlume(double curveSeconds, double lastSampleSeconds)
            => "ignition plume: curveS=" + curveSeconds.ToString("0.00", CultureInfo.InvariantCulture)
               + " lastSampleS=" + lastSampleSeconds.ToString("0.00", CultureInfo.InvariantCulture)
               + " inside=" + (lastSampleSeconds >= 0.0 && lastSampleSeconds <= curveSeconds ? "true" : "false");

        /// <summary>The <c>fx-not-plateaued:&lt;side&gt;</c> tag.</summary>
        internal static string NotPlateauedTag(string side) => TagFxNotPlateauedPrefix + (side ?? string.Empty);

        // =====================================================================================
        // layers (E.3)
        // =====================================================================================

        /// <summary>
        /// The layer of one renderer (E.3), over its type name and shader name: a mesh or
        /// skinned mesh renderer is <c>body</c>, unless its shader is a <c>Waterfall/</c> one
        /// (<c>flame</c>; a <c>Waterfall/Distortion</c> renderer refracts the frame and emits
        /// nothing, so it is in no layer, E0 U7); a particle renderer is <c>flame</c> with an
        /// additive shader and <c>smoke</c> with any other; every other renderer type is in no
        /// layer (null). A disabled renderer keeps its layer and draws nothing (E0 U8).
        /// </summary>
        internal static string ClassifyFxRenderer(string rendererType, string shaderName)
        {
            string shader = shaderName ?? string.Empty;
            switch (rendererType)
            {
                case "MeshRenderer":
                case "SkinnedMeshRenderer":
                    if (shader.StartsWith("Waterfall/Distortion", StringComparison.Ordinal)) return null;
                    return shader.StartsWith("Waterfall/", StringComparison.Ordinal) ? LayerFlame : LayerBody;
                case "ParticleSystemRenderer":
                    return shader.IndexOf("Additive", StringComparison.OrdinalIgnoreCase) >= 0 ? LayerFlame : LayerSmoke;
                default:
                    return null;
            }
        }

        // =====================================================================================
        // the 8-bit tile rule (E.4): every measure reads these, so Python recomputes exactly
        // =====================================================================================

        /// <summary>A pixel covered in <paramref name="k"/> of <paramref name="n"/> samples
        /// writes alpha <c>floor(255 k / n + 0.5)</c>, in integers.</summary>
        internal static int TileAlpha(int k, int n)
            => n <= 0 || k <= 0 ? 0 : (510 * k + n) / (2 * n);

        /// <summary>The covered-sample count a tile's alpha encodes: <c>round(alpha n / 255)</c>,
        /// exact for n up to 255.</summary>
        internal static int CoveredSamples(int alpha, int n)
            => n <= 0 || alpha <= 0 ? 0 : (2 * alpha * n + 255) / 510;

        /// <summary>A tile channel: the covered samples' mean, <c>floor(sum / k + 0.5)</c>, in integers.</summary>
        internal static int TileChannel(long sum, int k)
            => k <= 0 ? 0 : (int)((2 * sum + k) / (2L * k));

        /// <summary>CORE: covered in at least <see cref="CoreFraction"/> of the samples.</summary>
        internal static bool IsCore(int k, int n) => n > 0 && k > 0 && 2 * k >= n;

        /// <summary>ENVELOPE: covered in at least one sample.</summary>
        internal static bool IsEnvelope(int k) => k >= 1;

        /// <summary>Whether one sample covers a pixel: a flame sample by its max channel (an
        /// additive render leaves alpha 0, E0 U4), a dust sample by its alpha byte at
        /// <see cref="DustAlphaCovered"/>, a smoke sample by its alpha byte.</summary>
        internal static bool SampleCovered(string layer, int r, int g, int b, int a)
            => string.Equals(layer, LayerFlame, StringComparison.Ordinal)
                ? Math.Max(r, Math.Max(g, b)) >= FlameValueMin
                : string.Equals(layer, LayerDust, StringComparison.Ordinal)
                    ? a >= DustAlphaCovered
                    : a >= AlphaCovered;

        /// <summary>A pixel with a clipped channel (colour and brightness skip it).</summary>
        internal static bool IsSaturated(int r, int g, int b)
            => r >= SaturatedValue || g >= SaturatedValue || b >= SaturatedValue;

        /// <summary>Rec. 709 luminance of an 8-bit colour.</summary>
        internal static double Luminance(int r, int g, int b)
            => LuminanceR * r + LuminanceG * g + LuminanceB * b;

        /// <summary><c>ctl-fx-plume-hue</c>'s rotation of a rendered flame pixel,
        /// (r, g, b) -> (b, r, g): max-channel coverage is unchanged exactly.</summary>
        internal static void RotateHueControl(ref byte r, ref byte g, ref byte b)
        {
            byte r0 = r, g0 = g;
            r = b;
            g = r0;
            b = g0;
        }

        /// <summary>How many samples a case takes per view: <see cref="Samples"/>, twice that for
        /// a real-vs-real control, whose two sides take alternate samples, so each side holds as
        /// many as a judged side does and the noise floor is read at the judged sample count.</summary>
        internal static int SampleRounds(string controlId)
            => string.Equals(controlId, TestCommandPartParitySweep.ControlFxRealVsReal, StringComparison.Ordinal)
               || string.Equals(controlId, TestCommandPartParitySweep.ControlFxRealVsRealAir, StringComparison.Ordinal)
                ? 2 * Samples : Samples;

        /// <summary>
        /// Frames left unsampled after a sample round, so a view's successive shots do not all fall
        /// on one frame parity. A stock emitter below one particle a frame emits on a fixed frame
        /// cycle (every second frame at the capture's frame time); a view shot every fourth frame
        /// would photograph one phase of it only, and read a one-frame particle age as a moved
        /// plume. One idle frame after every second round puts both parities in every side's set,
        /// a real-vs-real control's alternate rounds included.
        /// </summary>
        internal static int IdleFramesAfterRound(int round) => round >= 0 && round % 2 == 1 ? 1 : 0;

        /// <summary>A plate case's floor (E.2): the real side lit at least
        /// <see cref="PlateLitMinPct"/> of the plate.</summary>
        internal static bool PlateLit(double litFraction)
            => !double.IsNaN(litFraction) && litFraction >= PlateLitMinPct;

        /// <summary>The plate's distance along the light's forward: 3 m for a spot, 1 m for a point light;
        /// nearer for a light that hardly reaches that far, which left the plate dark
        /// (<c>W485.Surface4WayLight</c>, range 3 m).</summary>
        internal static double PlateDistanceM(string lightType, double rangeM)
        {
            double usual = string.Equals(lightType, LightTypePoint, StringComparison.Ordinal)
                ? PlatePointDistanceM : PlateSpotDistanceM;
            return rangeM < 1.5 * usual ? PlateShortRangeShare * rangeM : usual;
        }

        /// <summary>
        /// The side of the plate at <paramref name="distanceM"/> in front of the light, metres: a
        /// spot's footprint with a margin, at least <see cref="PlateMinSizeM"/>, or a fixed plate
        /// for any other light. The footprint's radius is the smaller of the cone's and the range
        /// sphere's: a 170 degree spot with a 15 m range has a 34 m cone but lights nothing past
        /// 14.7 m, and the lit share of a cone-sized plate read under the floor
        /// (<c>stripLight1</c>).
        /// </summary>
        internal static double PlateSizeM(string lightType, double spotAngleDeg, double rangeM, double distanceM)
        {
            if (!string.Equals(lightType, LightTypeSpot, StringComparison.Ordinal)) return PlateFixedSizeM;
            double radius = distanceM * Math.Tan(spotAngleDeg * 0.5 * Math.PI / 180.0);
            double reach = rangeM > distanceM ? Math.Sqrt(rangeM * rangeM - distanceM * distanceM) : 0.0;
            return Math.Max(PlateMinSizeM, 2.0 * Math.Min(radius, reach) * PlateFootprintMargin);
        }

        /// <summary>A judged reason's name: <c>&lt;route&gt;:&lt;view&gt;:&lt;layer&gt;:&lt;reason&gt;</c>.</summary>
        internal static string FormatReason(string route, string view, string layer, string reason)
            => (route ?? string.Empty) + ":" + (view ?? string.Empty) + ":" + (layer ?? string.Empty) + ":" + (reason ?? string.Empty);

        // =====================================================================================
        // waves (E.8)
        // =====================================================================================

        /// <summary>
        /// The worst-case wall time of one FX wave, the bound a wave is admitted against: the
        /// spawn cap, the slowest case's press timeout (or its <see cref="MinBurnSeconds"/> when
        /// longer), then for a stochastic wave the longest
        /// plateau cap and <see cref="FxCaptureSecondsPerCase"/> per case, for a heat wave the minimum
        /// settle and P6's capture, for a plate wave the light settle cap and the plate capture;
        /// then the teardown.
        /// </summary>
        internal static double WaveWorstCaseSeconds(IList<PartParityFxOption> wave)
        {
            int n = wave?.Count ?? 0;
            double press = 0.0;
            bool stochastic = false, plate = false;
            if (wave != null)
                foreach (PartParityFxOption o in wave)
                {
                    press = Math.Max(press, Math.Max(PressTimeoutSeconds(o), MinBurnSeconds(o)));
                    PartParityFxBucket b = BucketFor(o);
                    if (b == PartParityFxBucket.Burn || b == PartParityFxBucket.Spool || b == PartParityFxBucket.Rcs)
                        stochastic = true;
                    if (b == PartParityFxBucket.Plate) plate = true;
                }
            double tail;
            if (stochastic) tail = PlateauLifetimeCapSeconds + FxCaptureSecondsPerCase * n;
            else if (plate) tail = PartParityStateRules.LightSettleCapSeconds + PlateCaptureSecondsPerCase * n;
            else tail = PartParitySweepPlan.MinSettleSeconds + PartParitySweepPlan.StateCaptureSecondsPerCase * n;
            return PartParitySweepPlan.SpawnTimeoutSeconds + press + tail + PartParitySweepPlan.StateTeardownSeconds;
        }

        // =====================================================================================
        // controls (E.5)
        // =====================================================================================

        /// <summary>The plume controls' preference (stock-minimal and modded-restock: the LV-T45;
        /// modded-compat, where the liquids carry Waterfall: the separation motor, which draws no
        /// smoke). A solid booster last: in orbit a ReStock booster's smoke is noise against itself
        /// (the Krakensbane shear), so it cannot prove the noise floor.</summary>
        internal static readonly string[] PlumeControlParts = { "liquidEngine2.v2", "liquidEngine", "sepMotor1", "solidBooster.sm.v2" };

        /// <summary>The smoke control's subject.</summary>
        internal static readonly string[] SmokeControlParts = { "solidBooster.sm.v2" };

        /// <summary>The air controls' preference: the Flea, then the plume controls' liquid engines,
        /// held in the air, for an install whose solid boosters carry Waterfall (modded-avalanche).</summary>
        internal static readonly string[] AirControlParts = { "solidBooster.sm.v2", "liquidEngine2.v2", "liquidEngine" };

        /// <summary>The heat control's preference. Stock's two nose cones name a clip
        /// (<c>Cone_Heat</c>) their models do not carry, so the real part never glows there
        /// (F3 flight); a candidate with no clip is skipped.</summary>
        internal static readonly string[] HeatControlParts =
            { "standardNoseCone", "pointyNoseConeA", "noseConeAdapter", "avionicsNoseCone" };

        /// <summary>The spot-light plate control's preference: the lamps first, then the parts
        /// whose light is a spot too (E0 U9: every light part checked is a spot light).</summary>
        internal static readonly string[] SpotPlateControlParts =
        {
            "spotLight1", "spotLight2", "spotLight3", "spotLight1.v2", "spotLight2.v2", "groundLight1",
            "groundLight2", "navLight1", "domeLight1", "stripLight1", "B9.Utility.Light.A1.White",
        };

        /// <summary>A lamp the model authors with range 0 (Ven's spot lights) stays dark on the real
        /// part, so it cannot be a plate control's subject. A point light must also reach well past
        /// its plate, <see cref="PlatePointDistanceM"/> away: FASA's gear bay lamp has a range of
        /// 0.2 m, and lamps of 1.0 to 1.3 m lit nothing of it either.</summary>
        internal static bool CanLightThePlate(float range, string lightType)
            => string.Equals(lightType, LightTypePoint, StringComparison.Ordinal)
                ? range >= 2.0 * PlatePointDistanceM
                : range > 0.001f;

        /// <summary>A control's preference list, or null for the point-light control (any part
        /// of the install whose prefab light is a point light, in the stable part order).</summary>
        internal static string[] ControlPreference(string controlId, bool airRun)
        {
            string[] built = BuiltControlPreference(controlId);
            if (built != null) return built;
            if (airRun) return AirControlParts;
            switch (controlId)
            {
                case TestCommandPartParitySweep.ControlFxSmokeDropped: return SmokeControlParts;
                case TestCommandPartParitySweep.ControlHeatEventsDropped: return HeatControlParts;
                case TestCommandPartParitySweep.ControlPlateLightOff: return SpotPlateControlParts;
                case TestCommandPartParitySweep.ControlPlateLightOffPoint: return null;
                default: return PlumeControlParts;
            }
        }

        /// <summary>
        /// The key a plume control stands for among its subject's cases: the burn-full plume of the
        /// run's own context. An air run's subject is a rocket engine, whose plumes are orbit cases
        /// (it breathes no air), so there it is that case taken into the air; null when the subject
        /// has no plume.
        /// </summary>
        internal static PartParityCaseKey ControlPlumeKey(IEnumerable<PartParityCaseKey> cases, bool airRun)
        {
            if (cases == null) return null;
            string context = airRun ? PartParityStateRules.ContextAir : PartParityStateRules.ContextAlone;
            PartParityCaseKey orbit = null;
            foreach (PartParityCaseKey k in cases)
            {
                PartParityFxOption o = k?.FxOption;
                if (o == null || o.Family != FamilyPlume || o.State != StateBurnFull) continue;
                if (o.Context == context) return k;
                if (airRun && orbit == null && o.Context == PartParityStateRules.ContextAlone) orbit = k;
            }
            return orbit != null ? TakenIntoAir(orbit) : null;
        }

        /// <summary>The light type a control's subject must carry, or null for none.</summary>
        internal static string ControlLightType(string controlId)
        {
            switch (controlId)
            {
                case TestCommandPartParitySweep.ControlPlateLightOff: return LightTypeSpot;
                case TestCommandPartParitySweep.ControlPlateLightOffPoint: return LightTypePoint;
                default: return null;
            }
        }

        /// <summary>
        /// The subject of one FX control on this install (E.5): the first part of the
        /// control's preference (for the point-light control, of <paramref name="installParts"/>
        /// in ordinal order) that is present, carries no <c>ModuleWaterfallFX</c> and, for a
        /// plate control, has a prefab <c>Light</c> of the wanted type. None eligible: <c>bad</c>
        /// (INVALID(parity-controls)), or <c>n/a</c> for an optional control. Every candidate's
        /// verdict is in the detail, so the choice is logged in full.
        /// </summary>
        internal static PartParityFxSubjectChoice ChooseControlSubject(string controlId, bool airRun,
            IEnumerable<string> installParts, Func<string, PartParityFxSubjectFacts> facts)
        {
            var choice = new PartParityFxSubjectChoice { ControlId = controlId };
            string[] pref = ControlPreference(controlId, airRun);
            var candidates = new List<string>();
            if (pref != null) candidates.AddRange(pref);
            else if (installParts != null)
            {
                foreach (string p in installParts) if (p != null) candidates.Add(p);
                candidates.Sort(string.CompareOrdinal);
            }
            string light = airRun ? null : ControlLightType(controlId);
            var notes = new List<string>();
            foreach (string part in candidates)
            {
                string why = SubjectRefusal(facts?.Invoke(part), light, controlId == TestCommandPartParitySweep.ControlHeatEventsDropped && !airRun,
                    Array.IndexOf(TestCommandPartParitySweep.DustControlIds, controlId) >= 0);
                if (why == null)
                {
                    choice.Subject = part;
                    break;
                }
                if (pref != null) notes.Add(part + ":" + why);
            }
            if (choice.Subject == null)
            {
                bool optional = Array.IndexOf(TestCommandPartParitySweep.OptionalControlIds, controlId) >= 0;
                choice.Outcome = optional ? TestCommandPartParitySweep.ControlsNotApplicable : TestCommandPartParitySweep.ControlsBad;
            }
            choice.Detail = "subject=" + (choice.Subject ?? "none")
                            + (notes.Count > 0 ? " skipped=" + string.Join(",", notes.ToArray()) : string.Empty)
                            + (pref == null ? " candidates=" + candidates.Count.ToString(Ic) : string.Empty);
            return choice;
        }

        private static string SubjectRefusal(PartParityFxSubjectFacts f, string lightType, bool needsHeatClip, bool needsSurfaceFx)
        {
            if (f == null || !f.Present) return "absent";
            if (f.HasWaterfall) return "waterfall";
            if (lightType != null && (f.LightTypes == null || !f.LightTypes.Contains(lightType))) return "no-" + lightType.ToLowerInvariant() + "-light";
            if (needsHeatClip && !f.HasHeatClip) return "no-heat-clip";
            if (needsSurfaceFx && !f.HasSurfaceFx) return "no-surface-fx";
            return null;
        }

        /// <summary>A control's subject in words.</summary>
        internal static string ControlSubjectWords(string controlId, bool airRun)
        {
            string built = BuiltControlSubjectWords(controlId);
            if (built != null) return built;
            string plume = string.Join(" / ", PlumeControlParts) + " (first with no ModuleWaterfallFX)";
            string air = string.Join(" / ", AirControlParts) + " (first with no ModuleWaterfallFX) held burning in the air";
            if (airRun && (controlId == TestCommandPartParitySweep.ControlEmpty || controlId == TestCommandPartParitySweep.ControlGhostAbsent))
                return air + ", " + (controlId == TestCommandPartParitySweep.ControlEmpty ? "both sides hidden" : "ghost not built");
            switch (controlId)
            {
                case TestCommandPartParitySweep.ControlEmpty: return plume + " inside a burning wave, both sides hidden";
                case TestCommandPartParitySweep.ControlGhostAbsent: return plume + " burning, ghost not built";
                case TestCommandPartParitySweep.ControlFxRealVsReal: return plume + " burning, real against itself in alternate samples";
                case TestCommandPartParitySweep.ControlFxPlumeOff: return plume + ", event-route ghost built without the polled events";
                case TestCommandPartParitySweep.ControlFxPlumeShort: return plume + ", intact ghost vs a ghost whose FX roots are scaled to 0.4 (Hierarchy scaling)";
                case TestCommandPartParitySweep.ControlFxPlumeHue: return plume + ", intact ghost vs a ghost whose rendered flame channels are rotated (r,g,b)->(b,r,g)";
                case TestCommandPartParitySweep.ControlFxPlumeShift: return plume + ", intact ghost vs a ghost whose FX roots are moved 10 % across and along the axis";
                case TestCommandPartParitySweep.ControlFxSmokeDropped: return SmokeControlParts[0] + ", intact ghost vs a ghost with its smoke renderers hidden";
                case TestCommandPartParitySweep.ControlHeatEventsDropped: return string.Join(" / ", HeatControlParts) + " at heat-hot, event-route ghost built without the polled event";
                case TestCommandPartParitySweep.ControlPlateLightOff: return "a spot light (" + SpotPlateControlParts[0] + ", ...), the ghost's Lights disabled";
                case TestCommandPartParitySweep.ControlPlateLightOffPoint: return "a part whose prefab Light is a point light, the ghost's Lights disabled";
                case TestCommandPartParitySweep.ControlFxRealVsRealAir: return air + ", real against itself in alternate samples";
                case TestCommandPartParitySweep.ControlFxPlumeOffAir: return air + ", event-route ghost built without the polled events";
                default: return null;
            }
        }

        /// <summary>A control's required outcome in words.</summary>
        internal static string ControlRequiredWords(string controlId)
        {
            string built = BuiltControlRequiredWords(controlId);
            if (built != null) return built;
            switch (controlId)
            {
                case TestCommandPartParitySweep.ControlEmpty: return "zero coverage on every layer";
                case TestCommandPartParitySweep.ControlGhostAbsent: return "ghost layers zero, real covered";
                case TestCommandPartParitySweep.ControlFxRealVsReal:
                case TestCommandPartParitySweep.ControlFxRealVsRealAir: return "passes every FX measure (the noise floor)";
                case TestCommandPartParitySweep.ControlFxPlumeOff:
                case TestCommandPartParitySweep.ControlFxPlumeOffAir: return "fails presence, real core present, EngineIgnited recorded";
                case TestCommandPartParitySweep.ControlFxPlumeShort: return "fails length, passes presence and colour";
                case TestCommandPartParitySweep.ControlFxPlumeHue: return "fails colour, passes presence and length";
                case TestCommandPartParitySweep.ControlFxPlumeShift: return "fails origin and lateral offset, passes length and colour";
                case TestCommandPartParitySweep.ControlFxSmokeDropped: return "fails smoke, passes presence";
                case TestCommandPartParitySweep.ControlHeatEventsDropped: return "the press reached heat-hot, an event recorded, the event-route views fail on colour";
                case TestCommandPartParitySweep.ControlPlateLightOff:
                case TestCommandPartParitySweep.ControlPlateLightOffPoint: return "fails on the plate, the real side passes the plate floor";
                default: return null;
            }
        }

        /// <summary>
        /// Judges one stochastic or plate FX control (E.5) from its evidence: <c>ok</c> when the
        /// required outcome holds, else <c>bad</c> with the reason in <paramref name="detail"/>.
        /// A setup fault is <c>bad</c>. <c>ctl-heat-events-dropped</c> is judged by
        /// <see cref="JudgeHeatEventsDroppedControl"/> on its P6 views.
        /// </summary>
        internal static string JudgeFxControl(string controlId, PartParityFxControlEvidence e, out string detail)
        {
            detail = null;
            if (e == null) { detail = "no evidence"; return TestCommandPartParitySweep.ControlsBad; }
            if (TestCommandPartParitySweep.IsSetupFault(e.SetupStatus))
            {
                detail = "setup " + (e.SetupStatus ?? "<none>");
                return TestCommandPartParitySweep.ControlsBad;
            }
            switch (controlId)
            {
                case TestCommandPartParitySweep.ControlEmpty:
                    return Require(e.AllCoverageZero, "a layer is covered", out detail);
                case TestCommandPartParitySweep.ControlGhostAbsent:
                    return Require(e.GhostCoverageZero && e.RealCoverageNonZero,
                        e.GhostCoverageZero ? "the real side is not covered" : "a ghost layer is covered", out detail);
                case TestCommandPartParitySweep.ControlFxRealVsReal:
                case TestCommandPartParitySweep.ControlFxRealVsRealAir:
                    return Require(e.FailingMeasures.Count == 0, "fails " + Names(e.FailingMeasures), out detail);
                case TestCommandPartParitySweep.ControlFxPlumeOff:
                case TestCommandPartParitySweep.ControlFxPlumeOffAir:
                    if (!e.RealCorePresent) return Require(false, "no real core", out detail);
                    if (e.EventsRecorded < 1) return Require(false, "no EngineIgnited recorded", out detail);
                    return RequireMeasures(e, new[] { MeasurePresence }, null, out detail);
                case TestCommandPartParitySweep.ControlFxPlumeShort:
                    return RequireMeasures(e, new[] { MeasureLength }, new[] { MeasurePresence, MeasureColour }, out detail);
                case TestCommandPartParitySweep.ControlFxPlumeHue:
                    return RequireMeasures(e, new[] { MeasureColour }, new[] { MeasurePresence, MeasureLength }, out detail);
                case TestCommandPartParitySweep.ControlFxPlumeShift:
                    return RequireMeasures(e, new[] { MeasureOrigin, MeasureLateral }, new[] { MeasureLength, MeasureColour }, out detail);
                case TestCommandPartParitySweep.ControlFxSmokeDropped:
                    return RequireMeasures(e, new[] { MeasureSmoke }, new[] { MeasurePresence }, out detail);
                case TestCommandPartParitySweep.ControlPlateLightOff:
                case TestCommandPartParitySweep.ControlPlateLightOffPoint:
                    if (!e.RealPlateLit) return Require(false, "the real side is under the plate floor", out detail);
                    return Require(e.PlateViewsFail, "the plate views pass", out detail);
                default:
                    detail = "not an FX control: " + (controlId ?? "<none>");
                    return TestCommandPartParitySweep.ControlsBad;
            }
        }

        private static string Require(bool ok, string why, out string detail)
        {
            detail = ok ? null : why;
            return ok ? TestCommandPartParitySweep.ControlsOk : TestCommandPartParitySweep.ControlsBad;
        }

        private static string RequireMeasures(PartParityFxControlEvidence e, string[] mustFail, string[] mustPass, out string detail)
        {
            foreach (string m in mustFail)
                if (!e.FailingMeasures.Contains(m)) return Require(false, m + " passes", out detail);
            if (mustPass != null)
                foreach (string m in mustPass)
                    if (e.FailingMeasures.Contains(m)) return Require(false, m + " fails", out detail);
            detail = null;
            return TestCommandPartParitySweep.ControlsOk;
        }

        private static string Names(HashSet<string> set)
        {
            var list = new List<string>();
            foreach (string m in Measures) if (set.Contains(m)) list.Add(m);
            return string.Join(",", list.ToArray());
        }

        /// <summary>
        /// Judges <c>ctl-heat-events-dropped</c> (E.5): P6's state control at <c>heat-hot</c>
        /// with a colour requirement instead of shape: the press reached the level, an event was
        /// recorded, and at least one event-route view fails on colour.
        /// </summary>
        internal static string JudgeHeatEventsDroppedControl(bool reached, int eventsRecorded,
            IList<PartParityViewRecord> views, string setupStatus, out string detail)
        {
            detail = null;
            if (TestCommandPartParitySweep.IsSetupFault(setupStatus))
            {
                detail = "setup " + (setupStatus ?? "<none>");
                return TestCommandPartParitySweep.ControlsBad;
            }
            if (!reached) return Require(false, "the press never reached heat-hot", out detail);
            if (eventsRecorded < 1) return Require(false, "no event recorded", out detail);
            if (views == null || views.Count == 0) return Require(false, "no views", out detail);
            foreach (PartParityViewRecord v in views)
                if (v != null && PartParitySweepPlan.ColorFails(v.Measures)) return TestCommandPartParitySweep.ControlsOk;
            return Require(false, "the event-route views pass on colour", out detail);
        }
    }
}
