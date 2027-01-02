using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Parsek
{
    /// <summary>What a <see cref="ModPartModuleRow"/>'s state means, and so which existing part
    /// event family records it.</summary>
    internal enum ModPartStateFamily
    {
        /// <summary>A deploy clip: DeployableExtended / DeployableRetracted, written when the module's
        /// state flips: at the clip's end, or at its start for a <see cref="ModPartModuleRow.startMarked"/> row.</summary>
        Deploy,
        /// <summary>A shroud: ShroudJettisoned once.</summary>
        Shroud,
        /// <summary>A cabin light: LightOn / LightOff.</summary>
        Light,
        /// <summary>A 0..1 glow read through stock's IScalarModule: ThermalAnimationHot / Medium / Cold.</summary>
        HeatGlow,
        /// <summary>An engine of the mod's own that turns a rotor: ModuleSpinStarted / ModuleSpinStopped.</summary>
        Spin,
        /// <summary>Transforms the module moves by code to a target it keeps, no clip
        /// (<see cref="ModPartModuleRow.poses"/>): ModulePoseSet.</summary>
        Pose,
        /// <summary>No state of its own, only a held clip that follows a level
        /// (<see cref="ModPartModuleRow.clips"/>): ModuleClipPlayed.</summary>
        Level,
        /// <summary>A lamp beside the part's stock one, or of a mod's own kind: LightOn / LightOff with the
        /// lamp's number (<see cref="ModPartLamps"/>).</summary>
        Lamp,
    }

    /// <summary>One reading of a row's state.</summary>
    internal enum ModPartStateRead
    {
        /// <summary>The field is missing or empty: a version of the mod with another shape.</summary>
        Unreadable,
        /// <summary>Readable, but neither end (mid-travel, broken): the last state stands.</summary>
        NoOpinion,
        Off,
        On,
    }

    /// <summary>
    /// One mod part module Parsek records and replays by its name. Everything that differs
    /// between two modules of a family is here, so a new module is one row in
    /// <see cref="ModPartModuleTable"/> and no new recorder or ghost code.
    /// </summary>
    internal sealed class ModPartModuleRow
    {
        /// <summary>The module's cfg name, compared exactly.</summary>
        internal string moduleName;
        internal ModPartStateFamily family;

        /// <summary>
        /// The field holding the state. The same name is read on the live module (a field or a
        /// property) and in the saved MODULE node. Unused by <see cref="ModPartStateFamily.HeatGlow"/>.
        /// </summary>
        internal string stateField;
        /// <summary>The key the module saves <see cref="stateField"/> under, when it is not the field's name.</summary>
        internal string savedStateKey;

        /// <summary>The key of the state in the saved MODULE node.</summary>
        internal string SavedStateKey => savedStateKey ?? stateField;
        /// <summary>The state texts of the on end (deployed, jettisoned, lit), '|' between two; case is ignored.</summary>
        internal string onValue = "True";
        /// <summary>The state texts of the off end, '|' between two. Any other text is no opinion.</summary>
        internal string offValue = "False";
        /// <summary>The state is a number: above 0 is on, 0 is off.</summary>
        internal bool numericState;
        /// <summary>A second flag that turns the on state off while it is True. Read live only: null for
        /// none, and a saved module without it keeps its state.</summary>
        internal string vetoField;

        /// <summary>Shroud rows: a second flag that, when False, means the shroud is not there. Null for none.</summary>
        internal string presentField;

        /// <summary>Deploy rows: the module has no deploy state, only <see cref="clips"/>; no
        /// <see cref="stateField"/> and no deploy events.</summary>
        internal bool clipsOnly;

        /// <summary>Deploy rows: the config field naming the clip. Null when <see cref="clipName"/> is fixed.</summary>
        internal string clipField;
        /// <summary>Deploy rows: the clip when no field names it, or when that field is empty.</summary>
        internal string clipName;
        /// <summary>Deploy rows: the clip's normalized time at the DEPLOYED end, 0 or 1; the stowed end is the other.</summary>
        internal float deployedTime = 1f;

        /// <summary>Deploy rows: a bool field that is true while the part's spin parts turn
        /// (<see cref="ModPartModuleTable.TryGetSpinPart"/>). Null for none.</summary>
        internal string spinField;
        /// <summary>The saved field standing for <see cref="spinField"/>, which the module does not save
        /// itself. Null when it saves it.</summary>
        internal string savedSpinField;
        /// <summary>What <see cref="spinField"/> turns, by the module; null when it goes by part name
        /// (<see cref="ModPartModuleTable.TryGetSpinPart"/>).</summary>
        internal ModSpinBodyRow[] spinBodies;

        /// <summary>Deploy rows: the state flips when the motion STARTS (a button press), so the ghost
        /// plays the clip from the event on. False: the flip is the motion's end.</summary>
        internal bool startMarked;
        /// <summary>Start-marked rows: the module plays a clip no other module of the part plays, so it
        /// owns its row. False: every such module of the part plays one shared clip.</summary>
        internal bool ownClip;
        /// <summary>Own-clip rows: where the clip was last sent is the state, not the flag, which the
        /// module also clears without moving anything (<see cref="SentClipState"/>). A module of
        /// the row that names no clip has no deploy state at all.</summary>
        internal bool clipSpeedIsState;
        /// <summary>The module flips its state, which is also what it saves, only when a clip has ended. A
        /// recording that starts while one runs begins with the state, as its start snapshot does, and the
        /// first poll writes where the clip goes.</summary>
        internal bool stateLagsClip;
        /// <summary>Deploy rows: the config field with the clip's animation layer. Null for layer 0.</summary>
        internal string layerField;
        /// <summary>Deploy rows: the config field with the clip's playing speed. Null for 1.</summary>
        internal string speedField;
        /// <summary>Start-marked rows: how fast the clip runs back, as a multiple of its speed out.</summary>
        internal float retractSpeed = 1f;
        /// <summary>Deploy rows: a config bool; True means the module only ever plays its clip once and
        /// never deploys, so the clip is no deploy pose.</summary>
        internal string oneWayField;

        /// <summary>Deploy rows: a config field naming a second clip the deploy plays with the first (the
        /// door of a bay). One state moves both, so one event does, and the ghost writes both from
        /// one motion (<see cref="DeployClipSpan"/>). Null for none.</summary>
        internal string secondClipField;
        /// <summary>The config bool without which the module leaves <see cref="secondClipField"/> alone.</summary>
        internal string secondClipFlag;

        /// <summary>Deploy rows: a saved bool that is True while the part is broken: DeployableBroken,
        /// and no deploy opinion. Null for none.</summary>
        internal string brokenField;
        /// <summary>The text of <see cref="brokenField"/> that means broken when it is no bool.</summary>
        internal string brokenValue;
        /// <summary>The config field naming the object a break takes off the part
        /// (<see cref="DeployableGhostInfo.breakSubtreeRoot"/>). Null for none.</summary>
        internal string breakObjectField;

        /// <summary>Deploy rows: the saved percent of the clip the placed part opens to. Null for all of it.</summary>
        internal string limitField;
        /// <summary>Deploy rows: the module plays the clip on every animation of the model that holds it
        /// (one per shape the part can have), not on the first.</summary>
        internal bool everyAnimation;
        /// <summary>Start-marked rows: the module plays its clip first, for good, and sets the flag after a
        /// wait or never, so a clip once seen running is the on state too.</summary>
        internal bool clipStartsState;
        /// <summary>The objects not shown while broken, and not until the first deploy or shroud
        /// jettison (<see cref="DeployableGhostInfo.stowedObjects"/>).</summary>
        internal string[] hiddenObjects;

        /// <summary>Deploy rows: the module's own button (KSPEvent) that deploys the part, which the
        /// part ghost parity sweep presses (its family <c>mod-deploy</c>); a name ending in "()" is a method of
        /// a module without a button. Read by nothing else; null
        /// leaves the module out of the deployed and motion sweeps (exclusion <c>no-press</c>).</summary>
        internal string pressEvent;
        /// <summary>Parity sweep only: the modules whose button <see cref="pressEvent"/> is when the row's
        /// own module has none, '|' between two; the event is then one per module, in the same order.</summary>
        internal string pressModules;
        /// <summary>Parity sweep only, a row that names no clip: the state text that says the motion is
        /// over. Null for a row whose clip says it.</summary>
        internal string pressDoneValue;
        /// <summary>Parity sweep only: the clip has to have left its stowed end, because the module sets
        /// it off (speed above 0) only at its next physics tick.</summary>
        internal bool pressStartsLate;
        /// <summary>Parity sweep only: the saved values that stand the part stowed when a lone part starts
        /// deployed, each "Module.key=value". Null for none.</summary>
        internal string[] pressStowedValues;

        /// <summary>The module's other clips. The index is the recorded slot
        /// (<see cref="PartEventType.ModuleClipPlayed"/>), so a new one goes last.</summary>
        internal ModClipRow[] clips;

        /// <summary>Pose rows: the transforms the module moves. Their number and order are part of the
        /// recorded ordinal (<see cref="ModPartPoses.FirstOrdinal"/>), so a new one goes last.</summary>
        internal ModPoseRow[] poses;

        /// <summary>The row applies only to a part that also carries this module, or one of several
        /// ("A|B"). Null for any part.</summary>
        internal string requiresModule;

        internal bool AppliesTo(IList<string> moduleNames)
        {
            if (requiresModule == null) return true;
            foreach (string name in requiresModule.Split('|'))
                if (moduleNames.Contains(name)) return true;
            return false;
        }

        /// <summary>Light rows: the shader property lit and the transform whose renderers carry it.
        /// Shroud rows: the panels' transform.</summary>
        internal string shaderProperty;
        internal string transformName;
        /// <summary>Shroud rows: the config field naming the panels' transform instead of
        /// <see cref="transformName"/>. Null for none.</summary>
        internal string transformField;
        /// <summary>Shroud rows: the panels are made for the player's choice and most parts have none, so a
        /// ghost without one is no miss.</summary>
        internal bool builtPanels;
        /// <summary>Light rows with lamps of their own instead of one lit transform.</summary>
        internal ModLampRow[] lamps;
        /// <summary>Lamp rows: the only parts, by runtime name and '|' between two, whose modules of this name
        /// are lamps. Null for every part.</summary>
        internal string lampPartName;

        internal bool IsLampOf(string partName)
            => lampPartName == null || partName != null && Array.IndexOf(lampPartName.Split('|'), partName) >= 0;

        internal float StowedTime => deployedTime >= 0.5f ? 0f : 1f;

        /// <summary>Pure: classifies one state text.</summary>
        internal ModPartStateRead Classify(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return ModPartStateRead.Unreadable;
            string text = raw.Trim();
            if (text.Length == 0) return ModPartStateRead.Unreadable;
            if (numericState)
                return !float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    || float.IsNaN(number) ? ModPartStateRead.NoOpinion
                    : number > 0f ? ModPartStateRead.On : ModPartStateRead.Off;
            if (IsOneOf(text, onValue)) return ModPartStateRead.On;
            if (IsOneOf(text, offValue)) return ModPartStateRead.Off;
            return ModPartStateRead.NoOpinion;
        }

        private static bool IsOneOf(string text, string values)
        {
            if (values.IndexOf('|') < 0) return string.Equals(text, values, StringComparison.OrdinalIgnoreCase);
            foreach (string value in values.Split('|'))
                if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Pure: whether the text of <see cref="brokenField"/> says broken; null when unreadable.</summary>
        internal bool? ReadsBroken(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (brokenValue != null) return string.Equals(raw.Trim(), brokenValue, StringComparison.OrdinalIgnoreCase);
            return bool.TryParse(raw, out bool broken) ? broken : (bool?)null;
        }

        /// <summary>Pure: a module's turning flag, or the speed it turns at, which counts from 0.01 on (a
        /// rotor that runs down never quite reads 0). Null when unreadable.</summary>
        internal static bool? ReadsTurning(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            if (bool.TryParse(raw, out bool on)) return on;
            return float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float speed)
                ? speed > 0.01f : (bool?)null;
        }

        /// <summary>
        /// Pure: the state of one clip several start-marked modules play, each with a flag of its own.
        /// A module's retract folds the clip and clears only its own flag, and a reading can set a flag
        /// without playing anything, so the flags alone do not say it: the clip's speed keeps the last
        /// command (below 0 = a retract). An unreadable speed leaves the flags.
        /// </summary>
        internal static ModPartStateRead SharedClipState(bool anyFlagOn, float? clipSpeed)
            => anyFlagOn && !(clipSpeed < 0f) ? ModPartStateRead.On : ModPartStateRead.Off;

        /// <summary>
        /// Pure: the state of a clip whose module sends it out and back at a speed of its own sign
        /// and parks it at speed 0 when it loads stowed. An unreadable speed leaves the flag.
        /// </summary>
        internal static ModPartStateRead SentClipState(ModPartStateRead flag, float? clipSpeed)
            => !clipSpeed.HasValue ? flag : clipSpeed > 0f ? ModPartStateRead.On : ModPartStateRead.Off;

        /// <summary>
        /// Pure: the state of a saved MODULE node of this module. A shroud whose
        /// <see cref="presentField"/> is False reads On (gone), as its live twin does, and one the
        /// snapshot saw still in place (<see cref="PanelKeptKey"/>) reads Off.
        /// </summary>
        internal ModPartStateRead ReadSaved(ConfigNode module)
        {
            if (module == null || string.IsNullOrEmpty(stateField)) return ModPartStateRead.Unreadable;
            if (transformField != null && module.GetValue(PanelKeptKey) == "True") return ModPartStateRead.Off;
            return WithVeto(WithPresence(Classify(module.GetValue(SavedStateKey)),
                presentField != null ? module.GetValue(presentField) : null),
                vetoField != null ? module.GetValue(vetoField) : null);
        }

        /// <summary>
        /// The key a snapshot carries on a named shroud's MODULE whose flag says jettisoned while the
        /// panel is still on the part. <c>ModuleBdbJettison.OnStart</c> sets the flag when
        /// <c>OnAwake</c> found no panel of the name, and then leaves the panel in sight. The module's
        /// own loader ignores the key.
        /// </summary>
        internal const string PanelKeptKey = "parsekPanelKept";

        /// <summary>Pure: folds the veto flag into a state.</summary>
        internal ModPartStateRead WithVeto(ModPartStateRead state, string vetoRaw)
            => vetoField != null && state == ModPartStateRead.On && vetoRaw != null
                && string.Equals(vetoRaw.Trim(), "True", StringComparison.OrdinalIgnoreCase)
                ? ModPartStateRead.Off : state;

        /// <summary>Pure: folds the presence flag into a shroud's state.</summary>
        internal ModPartStateRead WithPresence(ModPartStateRead state, string presentRaw)
        {
            if (presentField == null || presentRaw == null) return state;
            return string.Equals(presentRaw.Trim(), "False", StringComparison.OrdinalIgnoreCase)
                ? ModPartStateRead.On : state;
        }
    }

    /// <summary>
    /// A module whose clip follows the part's engine, which Parsek already records, so nothing is
    /// recorded for it: the ghost plays the clip from the engine events.
    /// </summary>
    internal sealed class ModEngineClipRow
    {
        internal string moduleName;
        /// <summary>The config field naming the clip. Null for none; an empty one leaves
        /// <see cref="clipNames"/>.</summary>
        internal string clipField;
        /// <summary>The clip names the module uses; the first one the model holds is played.
        /// Normalized time 0 is the rest end.</summary>
        internal string[] clipNames;
        /// <summary>True when the far end is "the second engine mode runs" rather than "an engine runs".</summary>
        internal bool secondMode;
        /// <summary>The module plays the clip on every animation of the model that holds it, not on the first.</summary>
        internal bool everyAnimation;
        /// <summary>The config field with the clip's playing speed. Null for 1.</summary>
        internal string speedField;
    }

    /// <summary>What moves a <see cref="ModClipRow"/>'s clip.</summary>
    internal enum ModClipKind
    {
        /// <summary>Played through once per use, nothing saved: one event when it starts.</summary>
        PlayOnce,
        /// <summary>Holds a saved or readable level: an event when the level changes.</summary>
        Held,
        /// <summary>Loops while the part is deployed: follows the deploy events, nothing recorded.</summary>
        DeployLoop,
    }

    /// <summary>One clip of a mod module beside its deploy clip.</summary>
    internal sealed class ModClipRow
    {
        internal ModClipKind kind;
        /// <summary>The config field naming the clip. A part that leaves it empty has no such clip.</summary>
        internal string clipField;
        /// <summary>The clip when no field names it.</summary>
        internal string clipName;
        /// <summary>What the module puts behind the field's name: one clip per sample, "Sample1", "Sample2".</summary>
        internal string clipSuffix;
        internal float speed = 1f;
        /// <summary>The config field multiplying <see cref="speed"/>. Null for none.</summary>
        internal string speedField;
        /// <summary>Held: the speed back towards 0. Loops: the speed of the unfinished turn after a
        /// retract, and 0 stops the loop where it stands, from where the next deploy goes on. 0 on a
        /// Held clip means <see cref="speed"/>.</summary>
        internal float returnSpeed;

        /// <summary>Held: the level is <see cref="levelField"/> over <see cref="limitField"/>, or over
        /// <see cref="limit"/> where no field names it.</summary>
        internal string levelField;
        internal string limitField;
        internal float limit = 1f;
        /// <summary>Held: a level above 0 always runs on to the end by itself. Two events per run: the level it
        /// was first seen at, which the ghost goes on from, and 1 at the end.</summary>
        internal bool runsToEnd;
        /// <summary>Held: the config field with the seconds of a whole run, whatever the clip's own length.</summary>
        internal string secondsField;
        /// <summary>Held: moves the transforms of an earlier clip of the row, which it leaves alone at 0.</summary>
        internal bool takesOver;
        /// <summary>No clip of the model: the ghost's own builder poses it (<see cref="GhostRecoveryNet"/>).</summary>
        internal bool builtApart;
        /// <summary>Held: the level the clip starts at: the second sample's clip runs from 1 to 2.</summary>
        internal float levelStart;
        /// <summary>Held: the level is how full the part's own tanks are, all resources together. It
        /// drains without anyone's doing, so a new level counts from <see cref="ModClipEvents.FillStep"/> on.</summary>
        internal bool fillLevel;
        /// <summary>Held: a bool instead of a level (0 or 1); not read from a snapshot.</summary>
        internal string flagField;
        /// <summary>Held, with a flag: the saved percent of the clip the placed part opens to. Null for
        /// all of it.</summary>
        internal string flagPercentField;
        /// <summary>Held: shown only while deployed: out after the deploy clip, back with the retract.</summary>
        internal bool onlyWhileDeployed;

        /// <summary>PlayOnce: only on a module whose <see cref="ModPartModuleRow.oneWayField"/> is True
        /// (the same clip is a deploy clip on the others).</summary>
        internal bool oneWayOnly;
        /// <summary>DeployLoop: starts with the deploy clip instead of after it.</summary>
        internal bool startsWithDeploy;
        /// <summary>The config bool without which the module leaves the clip alone. Null for none.</summary>
        internal string flagGate;
    }

    /// <summary>One lamp of a Light row: a glowing object and a Unity light, by model name.</summary>
    internal sealed class ModLampRow
    {
        internal string glowTransform;
        internal float glowR, glowG, glowB;
        internal string lightTransform;
    }

    /// <summary>One turning transform of a part: degrees per second about its own Z, and its ramp.</summary>
    internal sealed class ModSpinBodyRow
    {
        internal string transformName;
        /// <summary>The config fields naming the transform and its axis, instead of <see cref="transformName"/>
        /// and Z.</summary>
        internal string transformField, axisField;
        /// <summary>Times the config fields <see cref="rateField"/> and <see cref="shareField"/> where there are any.</summary>
        internal float degreesPerSecond;
        internal string rateField, shareField;
        /// <summary>The config field with the share of the gap to its rate the module closes each second, times
        /// <see cref="shareField"/>. The ghost's even ramp has the slope at which the two come out at one
        /// angle: half that share of the rate.</summary>
        internal string closeField;
        /// <summary>Degrees per second gained or lost each second.</summary>
        internal float acceleration;
        /// <summary>Turns about its own Y instead of Z.</summary>
        internal bool aboutY;
        /// <summary>When the turning stops it goes on the SAME way at this rate to its rest angle.
        /// 0: it stops by <see cref="acceleration"/> where it is.</summary>
        internal float unwindRate;
        /// <summary>Above 0: turns to this angle and stands; the stop brings it back the way it came.</summary>
        internal float limitDegrees;
    }

    /// <summary>
    /// The mod part modules Parsek supports by name, with no reference to any mod assembly.
    /// A stock install has none of these modules, so the recorders cache nothing and the ghost
    /// builder builds nothing. To add a deploying part module (another mod's science part, say),
    /// add one Deploy row: module name, state field, clip field or clip name, deployed end.
    /// </summary>
    internal static class ModPartModuleTable
    {
        internal const string HabitatModuleName = "ModuleDeployableHabitat";
        internal const string CentrifugeModuleName = "ModuleDeployableCentrifuge";
        internal const string CurvedSolarPanelModuleName = "ModuleCurvedSolarPanel";
        internal const string MultiJettisonModuleName = "ModuleMultiJettison";
        internal const string MultiJettisonPanelTransformName = "AeroshellPanel";
        internal const string AdvancedColorChangerModuleName = "ModuleAdvancedColorChanger";
        internal const string SystemHeatColorAnimatorModuleName = "ModuleSystemHeatColorAnimator";
        internal const string SystemHeatRadiatorModuleName = "ModuleSystemHeatRadiator";
        internal const string BathymetryModuleName = "DMBathymetry";
        internal const string SigintModuleName = "DMSIGINT";
        internal const string PlanetaryModuleName = "PlanetaryModule";
        internal const string PlanetaryLightModuleName = "ModuleKPBSDependentLight";
        /// <summary>The engine shroud and nozzle extension module of Nertea's mods and Bluedog.</summary>
        internal const string DeployableEngineModuleName = "ModuleDeployableEngine";
        internal const string AdjustableFairingModuleName = "ModuleSimpleAdjustableFairing";
        /// <summary>KerBalloons' balloon. Its names stand here, not on KerBalloonModule: the table must stay
        /// free of a reference to what reads it (the dependency knot gate).</summary>
        internal const string KerBalloonModuleName = "ModuleKerBalloon";
        internal const string KerBalloonInflatedField = "isInflated";
        internal const string KerBalloonTransformField = "CFGballoonObject";
        internal const string FirespitterEngineModuleName = "FSengine";
        internal const string FirespitterRotorModuleName = "FSengineBladed";
        internal const string FirespitterWingModuleName = "FSwing";
        internal const string FirespitterAirBrakeModuleName = "FSairBrake";
        internal const string FirespitterTiltModuleName = "FSVTOLrotator";
        internal const string StarshipFlapModuleName = "ModuleSEPControlSurface";
        internal const string StarshipTowerModuleName = "ModuleSLEAnimate";
        /// <summary>The frame rate <c>FSwing</c>'s steps per frame are replayed at.</summary>
        internal const float WingFramesPerSecond = 60f;
        internal const string FerramSurfaceModuleName = "FARControllableSurface";
        internal const string ScanSatModuleName = "SCANsat";
        internal const string WindTurbineModuleName = "ModulePETTurbine";
        /// <summary>Aviation Lights' lamp, which flashes by a pattern of its own.</summary>
        internal const string NavLightModuleName = "ModuleNavLight";
        /// <summary>One of the four lamps of Surface Mounted Lights' 4-way lamp, a ModuleLight.</summary>
        internal const string MultiPointLightModuleName = "ModuleMultiPointSurfaceLight";
        /// <summary>Flexible Docking's tube, a subclass of stock's <c>ModuleDockingNode</c>.</summary>
        internal const string FlexoTubeModuleName = "FlexoTube";
        /// <summary>Orbital Material Science's exposure lab: a platform that folds out and a robot arm.</summary>
        internal const string MepLabModuleName = "MEP_Module";
        internal const string ElevatorModuleName = "WBIElevator";
        // Sunk Works Maritime. The engine and the RCS unit are subclasses of stock's, whose own recording they use.
        internal const string AquaticEngineModuleName = "WBIAquaticEngine";
        internal const string AquaticRcsModuleName = "WBIAquaticRCS";
        internal const string ScrewTransformField = "propellerTransformName", ScrewSpeedField = "propellerRPM";
        /// <summary>The nozzle power above which <c>WBIAquaticRCS.UpdatePowerFX</c> turns its screw.</summary>
        internal const float ScrewStartPower = 0.1f;
        internal const string SupercavitatorModuleName = "WBISupercavitator";
        internal const string BallastTankModuleName = "WBIBallastTank";

        internal const string LaunchErectorModuleName = "CZ10BLaunchErector";
        internal const string RecoveryNetModuleName = VesselSnapshotOps.NetControllerModuleName;
        /// <summary>How long a caught booster sinks into the cables (<c>BufferDuration</c>).</summary>
        internal const float RecoveryNetSeconds = 2.6f;

        internal static readonly ModPartModuleRow[] Rows =
        {
            // Station Parts Expansion Redux. The clip's time 0 is the DEPLOYED pose, and
            // Deployed flips only when the clip has ended.
            new ModPartModuleRow
            {
                moduleName = HabitatModuleName, family = ModPartStateFamily.Deploy,
                stateField = "Deployed", clipField = "DeployAnimationName", deployedTime = 0f,
            },
            new ModPartModuleRow
            {
                moduleName = CentrifugeModuleName, family = ModPartStateFamily.Deploy,
                stateField = "Deployed", clipField = "DeployAnimationName", deployedTime = 0f,
                spinField = "Rotating",
            },
            // Near Future Solar. EXTENDING / RETRACTING / BROKEN are no opinion.
            new ModPartModuleRow
            {
                moduleName = CurvedSolarPanelModuleName, family = ModPartStateFamily.Deploy,
                stateField = "SavedState", onValue = "EXTENDED", offValue = "RETRACTED",
                clipName = "PanelsExtend", deployedTime = 1f,
            },
            // Near Future Electrical's reactors.
            new ModPartModuleRow
            {
                moduleName = MultiJettisonModuleName, family = ModPartStateFamily.Shroud,
                stateField = "isJettisoned", presentField = "fairingEnabled",
                transformName = MultiJettisonPanelTransformName,
            },
            // Near Future Spacecraft's cabin lights.
            new ModPartModuleRow
            {
                moduleName = AdvancedColorChangerModuleName, family = ModPartStateFamily.Light,
                stateField = "animState", shaderProperty = "_EmissiveColor", transformName = "25mPodAdvanced",
            },
            // DMagic Orbital Science. IsDeployed flips at the press, before the clip plays.
            DMagicRow("DMModuleScienceAnimate", ScienceClips(new ModClipRow
            {
                kind = ModClipKind.DeployLoop, clipField = "looperAnimation", speed = 2.5f, speedField = "animSpeed",
                returnSpeed = 2.5f, startsWithDeploy = true, flagGate = "USScience",
            })),
            DMagicRow("DMXRayDiffract", ScienceClips()),
            DMagicRow("DMUniversalStorageScience", ScienceClips()),
            DMagicRow("DMBioDrill", ScienceClips(new ModClipRow
            {
                kind = ModClipKind.PlayOnce, clipField = "verticalDrill", speedField = "animSpeed",
            })),
            // The scope turns once its doors are open and ends its turn before they close.
            DMagicRow("DMReconScope", ScienceClips(new ModClipRow
            {
                kind = ModClipKind.DeployLoop, clipField = "loopingAnimName", returnSpeed = 4f,
            })),
            DMagicRow("DMSolarCollector", ScienceClips(CollectorLoop())),
            DMagicRow("DMUniversalStorageSolarCollector", ScienceClips(CollectorLoop())),
            DMagicRow("DMRoverGooMat", GooMatClips()),
            DMagicRow("DMSoilMoisture", ScienceClips(), SoilMoistureArm()),
            DMagicRow("DMUniversalStorageSoilMoisture", ScienceClips(), SoilMoistureArm()),
            DMagicRow("DMAnomalyScanner", ScienceClips(new ModClipRow
            {
                kind = ModClipKind.Held, clipField = "camAnimate", flagField = "camDeployed",
            }), new ModSpinBodyRow
            {
                transformName = "radarBaseArmNode0", degreesPerSecond = 40f, unwindRate = 60f, aboutY = true,
            }),
            DMagicSigintRow(),
            // One module, two states: the clip and the lamps.
            DMagicRow(BathymetryModuleName, ScienceClips()),
            new ModPartModuleRow
            {
                moduleName = BathymetryModuleName, family = ModPartStateFamily.Light,
                stateField = "lightsOn", shaderProperty = "_EmissiveColor", lamps = new[]
                {
                    // The glow is the colour the mod's 30-frame fade reaches, about 0.4 of its target.
                    new ModLampRow
                    {
                        glowTransform = "redLightMaterial", glowR = 0.32f, glowG = 0.033f, glowB = 0.033f,
                        lightTransform = "redLight",
                    },
                    new ModLampRow
                    {
                        glowTransform = "blueLightMaterial", glowR = 0.238f, glowG = 0.356f, glowB = 0.373f,
                        lightTransform = "blueLight",
                    },
                },
            },
            new ModPartModuleRow
            {
                moduleName = "DMAsteroidScanner", family = ModPartStateFamily.Deploy,
                stateField = "IsDeployed", clipField = "animationName", startMarked = true,
                secondClipField = "USBayAnimation", secondClipFlag = "USScience",
                spinField = "fullyDeployed", savedSpinField = "IsDeployed", spinBodies = new[]
                {
                    new ModSpinBodyRow { transformName = "DishArmTransform", degreesPerSecond = 20f, unwindRate = 20f },
                    new ModSpinBodyRow
                    {
                        transformName = "DishTransform", degreesPerSecond = 20f, limitDegrees = 45f, aboutY = true,
                    },
                },
                clips = new[]
                {
                    new ModClipRow
                    {
                        kind = ModClipKind.DeployLoop, clipField = "yellowLight", startsWithDeploy = true,
                        returnSpeed = 1f,
                    },
                },
            },
            new ModPartModuleRow
            {
                moduleName = "DMSeismicHammer", family = ModPartStateFamily.Deploy,
                stateField = "IsDeployed", clipField = "animationName", startMarked = true, speedField = "animSpeed",
                clips = new[]
                {
                    new ModClipRow { kind = ModClipKind.PlayOnce, clipField = "hammerAnimation", speed = 0.9f },
                },
            },
            // Kerbal Planetary Base Systems. nextIsReverse is where the clip was last sent, and it flips
            // at the press. The light goes out by itself when the module folds.
            PlanetaryBaseRow(PlanetaryModuleName),
            PlanetaryBaseRow(PlanetaryLightModuleName),
            // SCANsat's scanners. A scanner that runs out of charge clears "scanning" with its dish
            // still out, and sets it again a few ticks later (SCANsat 22.3, SCANsat.OnFixedUpdate),
            // so the dish goes by its clip. SCANsat's resource scanner module has no
            // clip and is no concern of this row.
            new ModPartModuleRow
            {
                moduleName = ScanSatModuleName, family = ModPartStateFamily.Deploy, stateField = "scanning",
                clipField = "animationName", startMarked = true, ownClip = true, clipSpeedIsState = true,
            },
            // SystemHeat's radiator glow. The same animator paints fuel lights on other parts,
            // hence the required module.
            new ModPartModuleRow
            {
                moduleName = SystemHeatColorAnimatorModuleName, family = ModPartStateFamily.HeatGlow,
                requiresModule = SystemHeatRadiatorModuleName,
            },
            // Bluedog Design Bureau. Its science parts carry DMagic's stand-alone class, whose sample
            // counters have other names; its own clips start from a saved position above 0.
            new ModPartModuleRow
            {
                moduleName = "DMModuleScienceAnimateGeneric", family = ModPartStateFamily.Deploy,
                stateField = "IsDeployed", clipField = "animationName", startMarked = true,
                speedField = "animSpeed", oneWayField = "oneWayAnimation", clips = GenericScienceClips(),
            },
            BluedogClipRow("ModuleBdbDecouplerAnimation", "animPosition", numeric: true, layerField: "layer"),
            BluedogClipRow("ModuleBdbMercuryLandingBag", "animPosition", numeric: true, layerField: "layer"),
            BluedogClipRow("ModuleBdbAnimatedEngine", "deployed", numeric: false, layerField: "Layer"),
            // The fairing goes before the scuppers: Bluedog's one part with both jettisons its fairing.
            new ModPartModuleRow
            {
                moduleName = AdjustableFairingModuleName, family = ModPartStateFamily.Shroud, stateField = "deployed",
            },
            NamedShroudRow("ModuleBdbJettison"),
            NamedShroudRow("ModuleBdbScuppers"),
            // Decoupler Shroud, on every stack decoupler of an install that has the mod. No presentField: a
            // decoupler without a shroud would then record one thrown off.
            new ModPartModuleRow
            {
                moduleName = ProceduralPartShape.ShroudModuleName, family = ModPartStateFamily.Shroud,
                stateField = "jettisoned", transformName = ProceduralPartShape.ShroudObjectName, builtPanels = true,
            },
            // Tundra Exploration.
            TundraDecouplerRow("ModuleTundraDecoupler"),
            TundraDecouplerRow("ModuleTundraAnchoredDecoupler"),
            // Firespitter. A wheel's clip is the retraction; an animation counts as deployed when it
            // was last sent to its far end.
            new ModPartModuleRow
            {
                moduleName = "FSwheel", family = ModPartStateFamily.Deploy, stateField = "deploymentState",
                onValue = "Deployed|Deploying", offValue = "Retracted|Retracting",
                clipField = "animationName", clipName = "Retract", deployedTime = 0f,
                layerField = "animationLayer", startMarked = true, ownClip = true,
            },
            new ModPartModuleRow
            {
                moduleName = "FSanimateGeneric", family = ModPartStateFamily.Deploy, stateField = "reverseAnimation",
                clipField = "animationName", layerField = "layer", speedField = "customAnimationSpeed",
                startMarked = true, ownClip = true,
            },
            // The Raidernick packs' copy of it (BDAnimationModules): the same code under another name.
            new ModPartModuleRow
            {
                moduleName = "BDFSanimateGeneric", family = ModPartStateFamily.Deploy, stateField = "reverseAnimation",
                clipField = "animationName", layerField = "layer", speedField = "customAnimationSpeed",
                startMarked = true, ownClip = true, pressEvent = "toggleEvent",
            },
            // BDAnimationModules. Pop-up thruster blocks (Critter Crawler): out while the vessel's RCS is on, in
            // while it is off. The flag is set every frame and never saved, so the start of a recording reads it live.
            new ModPartModuleRow
            {
                moduleName = AnimatedRcsModuleName, family = ModPartStateFamily.Deploy, stateField = "rcsIsOn",
                clipField = "AnimationName", startMarked = true, ownClip = true, everyAnimation = true,
            },
            // Decouplers that play a clip as they let go, or first the clip and then let go. An anchored
            // one plays it only in the second case, and only that sets animationComplete.
            AnimatedDecouplerRow("BDAnimatedDec", "isDecoupled"),
            AnimatedDecouplerRow("BDAnimDecAnchor", "animationComplete"),
            AnimatedDecouplerRow("ModuleAnimatedDecoupler", "isDecoupled"),
            AnimatedDecouplerRow("ModuleAnimatedAnchoredDecoupler", "animationComplete"),
            // StagedAnimation (the arms and hold-downs of Modular Launch Pads): one clip, played when the part
            // is staged. The module never sets hasPlayed, so a launch tower loaded again stands at rest.
            new ModPartModuleRow
            {
                moduleName = "ModuleStagedAnimation", family = ModPartStateFamily.Deploy, stateField = "hasPlayed",
                clipField = "animationName", layerField = "layer", startMarked = true, ownClip = true,
                clipStartsState = true, pressEvent = "PlayStagedAnim()",
            },
            FirespitterEngineRow(FirespitterEngineModuleName),
            FirespitterEngineRow(FirespitterRotorModuleName),
            // Impact! (kerbal-impact). Only its large spectrometer names a clip; the flag flips at the press.
            new ModPartModuleRow
            {
                moduleName = "Spectrometer", family = ModPartStateFamily.Deploy, stateField = "deployed",
                clipField = "animationName", speedField = "customAnimationSpeed",
                startMarked = true, ownClip = true, pressEvent = "DeployEvent",
            },
            // USITools (USI Exploration Pack, Karbonite). isDeployed flips at the press. An airbag
            // empties four times slower than it fills. A float's clip is played to its buoyancy
            // slider at its pump's speed; the ghost plays it whole at full speed.
            InflatableRow("ModuleAirbag", "Deploy", retractSpeed: 0.25f, pressEvent: "InflateAirbags"),
            InflatableRow("FloaterModule", "Deploy", retractSpeed: 1f, pressEvent: "DeployEvent", pressStartsLate: true),
            InflatableRow("LifeBoat", "InflatePod", retractSpeed: 1f, pressEvent: "InflateLifeboat"),
            new ModPartModuleRow
            {
                moduleName = "USIAnimation", family = ModPartStateFamily.Deploy, stateField = "isDeployed",
                clipField = "deployAnimationName", clipName = "Deploy", layerField = "PrimaryLayer",
                startMarked = true, ownClip = true, pressEvent = "DeployModule",
                // Paid for in advance: an MKS habitat takes its price from a warehouse, which a lone part has not.
                pressStowedValues = new[] { "USIAnimation.partialDeployCostPaid=1" },
                // The MKS habitat ring turns once it is out, and stands where it is from the retract on.
                clips = new[] { new ModClipRow { kind = ModClipKind.DeployLoop, clipField = "secondaryAnimationName" } },
            },
            // MKS's inflatable tank: the clip stands at the share the tank is filled to.
            new ModPartModuleRow
            {
                moduleName = "USIAnimatedFuelTank", family = ModPartStateFamily.Level,
                clips = new[] { new ModClipRow { kind = ModClipKind.Held, clipField = "inflateAnimationName", fillLevel = true } },
            },
            // Konstruction's orbital shipyards: each frame comes into sight at its share of the material paid.
            new ModPartModuleRow
            {
                moduleName = "USI_BasicDeployableModule", family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.ShowFrom, targetField = "PartialDeployPercentage",
                        showModule = "USI_DeployableMeshModule", showObject = "MeshName",
                        showFrom = "ShowAtPercentage", rate = 1000f,
                    },
                },
            },
            // KSPWheel (Kerbal Foundries and other wheel packs). A leg's state is its base module's; the
            // clip, its speed and the sliders are other modules' (KspWheelSpec), so the row names no clip.
            // Only a leg that stands can break, so a broken one is out.
            new ModPartModuleRow
            {
                moduleName = KspWheelModule.BaseModuleName, family = ModPartStateFamily.Deploy,
                stateField = KspWheelModule.StateField, onValue = "DEPLOYED|DEPLOYING|BROKEN", offValue = "RETRACTED|RETRACTING",
                startMarked = true, ownClip = true,
                requiresModule = KspWheelModule.DeploymentModuleName + "|" + KspWheelModule.GearModuleName,
                pressModules = KspWheelModule.DeploymentModuleName + "|" + KspWheelModule.GearModuleName,
                pressEvent = "toggleGearEvent|deploy", pressDoneValue = "DEPLOYED",
                pressStowedValues = new[]
                {
                    KspWheelModule.BaseModuleName + "." + KspWheelModule.StateField + "=RETRACTED",
                    KspWheelModule.GearModuleName + ".animationTime=0",
                },
            },
            // SpaceDust (Far Future Technologies brings it). A fan of the harvester turns while it works,
            // stops where it stands and goes on from there.
            SpaceDustRow("ModuleSpaceDustHarvester", "HarvestAnimationName", "EnableHarvester",
                new ModClipRow { kind = ModClipKind.DeployLoop, clipField = "LoopAnimationName", startsWithDeploy = true }),
            SpaceDustRow("ModuleSpaceDustScanner", "ScanAnimationName", "EnableScanner"),
            SpaceDustRow("ModuleSpaceDustTelescope", "ScanAnimationName", "EnableTelescope"),
            // Far Future Technologies' fusion reactors, alone and in an engine. The ghost builder of
            // their lamps is AppendFusionReactorLamps, so the rows name none.
            FusionReactorRow("FusionReactor"),
            FusionReactorRow("ModuleFusionEngine"),
            // Planetside Exploration Technologies' wind turbines. The state flips at the clip's end and
            // four of the eight have no clip. "isActive" stays True in a calm and on an airless body, so
            // the rotor goes by its speed.
            new ModPartModuleRow
            {
                moduleName = WindTurbineModuleName, family = ModPartStateFamily.Deploy,
                stateField = "deployState", onValue = "EXTENDED", offValue = "RETRACTED",
                clipField = "animationName", layerField = "animationLayer", spinField = "turbineSpeed",
                brokenField = "deployState", brokenValue = "BROKEN", breakObjectField = "breakName",
                pressEvent = "ExtendEvent",
            },
            // Universal Storage 2. Its bays have two clips with a flag each, both flipped at the press.
            new ModPartModuleRow
            {
                moduleName = "USAnimateGeneric", family = ModPartStateFamily.Deploy, stateField = "primaryDeployed",
                clipField = "primaryAnimationName", speedField = "customAnimationSpeed", limitField = "primaryDeployLimit",
                pressEvent = "toggleEventPrimary", startMarked = true, ownClip = true, everyAnimation = true, clips = new[]
                {
                    new ModClipRow
                    {
                        kind = ModClipKind.Held, clipField = "secondaryAnimationName",
                        speedField = "customAnimationSpeed", flagField = "secondaryDeployed",
                        flagPercentField = "secondaryDeployLimit",
                    },
                },
            },
            UniversalStorageScienceRow("USSimpleScience", null),
            // One clip per sample, out while the bay is open.
            UniversalStorageScienceRow("USAdvancedScience", new[] { UniversalSample(1), UniversalSample(2) }),
            new ModPartModuleRow
            {
                moduleName = "USDecouple", family = ModPartStateFamily.Deploy, stateField = "isDecoupled",
                clipField = "DecoupleAnimationName", speedField = "AnimationSpeed",
                pressEvent = "Decouple", startMarked = true, ownClip = true, everyAnimation = true, clipStartsState = true,
            },
            // Firespitter's parts moved by code. The wing steps 0.3 degrees and 0.01 of the slat's way a
            // frame, taken as 60 frames a second; the other two one degree a physics tick.
            new ModPartModuleRow
            {
                moduleName = FirespitterWingModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Euler, targetField = "flapTarget", transformField = "flapName",
                        restField = "controlSurfaceName", axisField = "controlSurfaceAxis",
                        rate = WingFramesPerSecond, rateField = "flapSpeed", offFlag = "FARActive",
                        leftFlag = "wingIsPointingLeft", leftKnownFlag = "positionOnVesselSet",
                        leftGate = "allowInvertOnLeft",
                    },
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Slide, targetField = "leadingEdgeExtended",
                        transformField = "leadingEdgeTopName", fromField = "leadingEdgeTopRetractedName",
                        toField = "leadingEdgeTopExtendedName", turnsFlag = "leadingEdgeCanRotate",
                        rate = WingFramesPerSecond, rateField = "leadingEdgeSpeed", offFlag = "FARActive",
                        leftFlag = "wingIsPointingLeft", leftKnownFlag = "positionOnVesselSet",
                        leftGate = "allowInvertOnLeft", leftTransformField = "leadingEdgeBottomName",
                        leftFromField = "leadingEdgeBottomRetractedName",
                        leftToField = "leadingEdgeBottomExtendedName",
                        // The module works them by speed and angle of attack, and flickers at the edge.
                        settleSeconds = 0.5, automaticFlag = "autoDeployLeadingEdge",
                    },
                },
            },
            new ModPartModuleRow
            {
                moduleName = FirespitterAirBrakeModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Turn, targetField = "targetAngle", transformField = "targetPartObject",
                        sign = -1f, rate = 50f,
                    },
                },
            },
            new ModPartModuleRow
            {
                moduleName = FirespitterTiltModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Euler, targetField = "targetAngle", transformField = "targetPartObject",
                        sign = -1f, rate = 50f,
                    },
                },
            },
            // Starship Expansion Project's flaps and Starship Launch Expansion's tower arms.
            new ModPartModuleRow
            {
                moduleName = StarshipFlapModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.TurnInParent, targetField = "deployAngle", onlyWhileFlag = "deploy",
                        transformField = "transformName", rangeField = "ctrlSurfaceRange",
                        steerField = "controlAuthority", rateField = "actuatorSpeed", spacingSeconds = 0.25,
                    },
                },
            },
            new ModPartModuleRow
            {
                moduleName = StarshipTowerModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.LimitClip, targetField = "ExtensionLimit", transformField = "AnimationName",
                        fullField = "MaxExtension", fullSpeedField = "AnimationMaxVelocity",
                        unitsFlag = "ConvertUnits", rateField = "AnimationSpeed", spacingSeconds = 0.25,
                    },
                    new ModPoseRow
                    {
                        kind = ModPoseKind.ClipSpeed, targetField = "ExtensionSpeed",
                        transformField = "AnimationName", spacingSeconds = 0.25,
                    },
                },
            },
            // Kerbetrotter's switches (Feline Utility Rovers 1.3.6): set in the editor, and in flight by an
            // engineer beside the part.
            ChoiceRow(KerbetrotterMeshToggle, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "transformsVisible", transformField = "transformNames",
                oneGroup = true,
            }),
            ChoiceRow(KerbetrotterMeshSwitch, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "numModel", transformField = "transforms",
            }),
            ChoiceRow(KerbetrotterMultiLight, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "numModel", transformField = "transforms",
            }),
            ChoiceRow(KerbetrotterResourceSwitch, new ModPoseRow
            {
                kind = ModPoseKind.Label, targetField = "selectedSetupID", transformField = "resourceConfiguration",
                groupField = "setupGroup",
            }),
            ChoiceRow(KerbetrotterDockingHeight, new ModPoseRow
            {
                kind = ModPoseKind.Clip, targetField = "dockPosition", transformField = "animationName",
                foldedField = "defaultposition", rateField = "animSpeed",
            }),
            // Aviation Lights: off, or one of four modes, which the ghost plays (GhostModLamps).
            new ModPartModuleRow
            {
                moduleName = NavLightModuleName, family = ModPartStateFamily.Lamp,
                stateField = "navLightSwitch", numericState = true,
            },
            // Surface Mounted Lights' 4-way lamp: four of these, each switched alone.
            new ModPartModuleRow
            {
                moduleName = MultiPointLightModuleName, family = ModPartStateFamily.Lamp, stateField = "isOn",
            },
            // Kerbetrotter's headlights and bay lamps, a ModuleColorChanger that lights Unity lights too.
            new ModPartModuleRow
            {
                moduleName = KerbetrotterLight, family = ModPartStateFamily.Lamp, stateField = "animState",
            },
            // A second lamp a stock module switches: the rover airlock's tail lamps beside its windows, the
            // Spyglass's windows beside its spotlight.
            new ModPartModuleRow
            {
                moduleName = ColorChangerModuleName, family = ModPartStateFamily.Lamp, stateField = "animState",
                lampPartName = "Lynx.RearAirlock|WBI.Spyglass",
            },
            // Wild Blue Industries (MOLE 1.31, Pathfinder 1.45, Mk-33 1.3), the same classes in two libraries.
            // Skins, engine mounts and hatches: one group of several, chosen in the editor or on the part.
            ChoiceRow(WildBlueMeshHelper, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "selectedObject", transformField = "objects",
                semicolonGroups = true, firstMatch = true,
            }),
            // Crew tubes, a depot's dome, logo panels: all of the listed objects or none.
            ChoiceRow(WildBlueMeshToggle, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "meshesVisible", transformField = "objects",
                oneGroup = true, semicolonGroups = true, firstMatch = true,
            }),
            ChoiceRow("WBIConvertibleStorage", LogoPanels()),
            ChoiceRow("WBIResourceSwitcher", LogoPanels()),
            // Name tags, deck numbers and mission patches.
            ChoiceRow(WildBlueNameTag, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "isVisible", transformField = "nameTagTransforms",
                oneGroup = true, semicolonGroups = true,
            }),
            // The flags and decals of the mod Decals, on Mk-33's parts and its own.
            ChoiceRow(DecalsDecal, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "isVisible", transformField = "decalTransforms",
                oneGroup = true, semicolonGroups = true,
            }),
            // A fuel tank that becomes a workshop, and back.
            ChoiceRow(WetWorkshop, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "isDeployed", transformField = "managedObjects",
                oneGroup = true, restObjectsField = "fuelTankMesh", moreObjectsField = "workshopMesh",
            }),
            // The Skylab solar panel, left or right handed. It opens as a stock panel does.
            ChoiceRow(MirroredSolarPanel, new ModPoseRow
            {
                kind = ModPoseKind.Show, targetField = "primaryPanelIndex", transformField = "panels",
                semicolonGroups = true,
            }),
            // Pathfinder's smoke pipe: the only one of its base class whose config lets it unfold.
            new ModPartModuleRow
            {
                moduleName = CoolingTower, family = ModPartStateFamily.Deploy, stateField = "isDeployed",
                clipField = "animationName", startMarked = true, ownClip = true,
                pressEvent = "ToggleInflation",
            },
            ChoiceRow(CoolingTower, new ModPoseRow
            {
                kind = ModPoseKind.Emit, targetField = "isCooling", onlyWhileFlag = "isDeployed",
                transformField = "animationName",
            }),
            WildBlueLampRow("WBILight"),
            WildBlueLampRow("WBIGaslight"),
            WildBlueLampRow("MOLEModuleLight"),
            // Mk-33's landing light without Wild Blue's own library: the switch is off once the clip was
            // sent to its lit end (ModuleAnimateGeneric.Toggle, decompiled). On any other part this module
            // is no lamp.
            new ModPartModuleRow
            {
                moduleName = "ModuleAnimateGeneric", family = ModPartStateFamily.Lamp, stateField = "animSwitch",
                onValue = "False", offValue = "True", clipField = "animationName", lampPartName = Mk33Gears,
            },
            // Its brake light, which stock lights while the brakes are pressed and does not save.
            new ModPartModuleRow
            {
                moduleName = StatusLight, family = ModPartStateFamily.Lamp, stateField = "IsOn",
                lampPartName = Mk33Gears,
            },
            // Ferram Aerospace Research's control surface, which its configs put in the place of
            // most parts' ModuleControlSurface. The target is a flap's step or a spoiler's brake angle with the side of
            // the ship worked in; it is a property the module does not save. The transform turns by
            // ctrlSurfFrac of it.
            new ModPartModuleRow
            {
                moduleName = FerramSurfaceModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Turn, targetField = "AoAdesiredFlap", transformField = "transformName",
                        sign = -1f, shareField = "ctrlSurfFrac", roundWhenXPointsBack = true,
                        reachField = "maxdeflectFlap", reachSecondsField = "timeConstantFlap",
                        otherReachFlag = "isSpoiler", otherReachSecondsField = "timeConstantSpoiler",
                        steerRangeField = "maxdeflect", steerPitchField = "pitchaxis",
                        steerYawField = "yawaxis", steerRollField = "rollaxis",
                        unsetFlag = "justStarted", unsetGate = "isFlap",
                        unsetMethods = new[] { "CalculateSurfaceFunctions", "AoAOffsetFromFlapDeflection" },
                    },
                },
            },
            // KIU Pack's CZ-10B launch tower (source read, commit 7466cc9). Each progress only ever runs
            // to 1 on its own; the release's two clips start in one tick, and BackRelease moves what
            // BackPrepare moved.
            new ModPartModuleRow
            {
                moduleName = LaunchErectorModuleName, family = ModPartStateFamily.Deploy, clipsOnly = true, clips = new[]
                {
                    ErectorClip("BottomArm", "bottomProgress", "bottomDuration"),
                    ErectorClip("TopArms", "topProgress", "topDuration"),
                    ErectorClip("BackPrepare", "prepareProgress", "prepareDuration"),
                    ErectorClip("BackRelease", "releaseProgress", "releaseDuration", takesOver: true),
                    ErectorClip("HoldClamps", "releaseProgress", "releaseDuration"),
                },
            },
            // Its recovery ship: the caught booster sinks into the cables (GhostRecoveryNet).
            new ModPartModuleRow
            {
                moduleName = RecoveryNetModuleName, family = ModPartStateFamily.Deploy, clipsOnly = true, clips = new[]
                {
                    new ModClipRow
                    {
                        kind = ModClipKind.Held, clipName = "net", levelField = "bufferElapsed",
                        limit = RecoveryNetSeconds, runsToEnd = true, builtApart = true,
                    },
                },
            },
            // Flexible Docking. IsDeployed flips at the press on the way out and when the clip starts on the
            // way in. Out, the head moves to the other port by itself and holds there while docked.
            new ModPartModuleRow
            {
                moduleName = FlexoTubeModuleName, family = ModPartStateFamily.Deploy, stateField = "IsDeployed",
                clipName = "Extend", startMarked = true, ownClip = true, pressEvent = "Deploy",
            },
            new ModPartModuleRow
            {
                moduleName = FlexoTubeModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    FlexoTubeAxis("targetYTransFrame", "lastYTransFrame", "TranslateYAxis", partner: 1),
                    FlexoTubeAxis("targetXTransFrame", "lastXTransFrame", "TranslateXAxis", partner: 0),
                    FlexoTubeAxis("targetYRotFrame", "lastYRotFrame", "RotateYAxis", partner: 3),
                    FlexoTubeAxis("targetXRotFrame", "lastXRotFrame", "RotateXAxis", partner: 2),
                },
            },
            // KerBalloons. Its size and its tilt follow the air and the ground below, so the state is all.
            new ModPartModuleRow
            {
                moduleName = KerBalloonModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Balloon, targetField = KerBalloonInflatedField,
                        transformField = KerBalloonTransformField,
                    },
                },
            },
            // Sunk Works Maritime. Reverse thrust turns the thrust transform, and the plume with it, at once.
            new ModPartModuleRow
            {
                moduleName = AquaticEngineModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Turn, targetField = "isReverseThrust",
                        transformField = "thrustVectorTransformName", aboutY = true, sign = 180f, rate = 1000f,
                    },
                },
            },
            // The bubble follows the speed and the angle of attack, so it is read while it changes.
            new ModPartModuleRow
            {
                moduleName = SupercavitatorModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Bubble, targetField = "CavityScale", transformField = "cavityTransformName",
                        step = 0.1f, settleSeconds = 0.5, spacingSeconds = 0.2, rate = 2f, backRate = 5f, automatic = true,
                    },
                },
            },
            // Only blowing the ballast shows; flooding is a sound.
            new ModPartModuleRow
            {
                moduleName = BallastTankModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Effect, targetField = "ventState", onText = "VentingBallast",
                        transformField = "ventBallastEffect",
                    },
                },
            },
            // Orbital Material Science's MEP-825 lab. Its clip names are fixed in its code, it saves its state
            // under another name than the field's, and the state flips when a clip has ENDED: the platform goes
            // by the way its clip was sent, the arm by the clip that runs (MepLabArm).
            new ModPartModuleRow
            {
                moduleName = MepLabModuleName, family = ModPartStateFamily.Deploy,
                stateField = MepLabStateField, savedStateKey = MepLabSavedStateKey,
                onValue = "READY|RUNNING|ERROR_ON_START|ERROR_ON_STOP", offValue = "NOT_READY",
                clipName = "Deploy", startMarked = true, ownClip = true, clipSpeedIsState = true, stateLagsClip = true,
            },
            new ModPartModuleRow
            {
                moduleName = MepLabModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        // Between the end of a clip and the flip of the state the old state still reads.
                        kind = ModPoseKind.LabArm, targetField = MepLabStateField, savedKey = MepLabSavedStateKey,
                        settleSeconds = 1.0,
                    },
                },
            },
            // KerbalActuators' joints (Buffalo 2, DSEV, Airships): engine pods, crane and arm. A held
            // button moves the target a little every frame, hence the step.
            new ModPartModuleRow
            {
                moduleName = "WBIRotationController", family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Euler, targetField = "targetAngle", standField = "currentRotationAngle",
                        movingField = "state", standingText = "Locked", transformField = "rotationMeshName",
                        axisField = "rotationMeshAxis", rateField = "rotationDegPerSec", leftFlag = "mirrorRotation",
                        round = true, roundMinField = "minRotateAngle", roundMaxField = "maxRotateAngle",
                        step = 10f, settleSeconds = 0.25,
                    },
                },
            },
            new ModPartModuleRow
            {
                moduleName = "WBITranslationController", family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Shift, targetField = "targetPosition", standField = "currentPosition",
                        movingField = "movementState", standingText = "Locked", transformField = "meshTransformName",
                        axisField = "movementAxis", rateField = "velocityMetersPerSec",
                        step = 0.25f, settleSeconds = 0.25,
                    },
                },
            },
            // Pathfinder's ground station and observatory. A new angle counts every 5 degrees, and where the
            // dish comes to stand.
            new ModPartModuleRow
            {
                moduleName = TrackingControllerModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    TrackingAxis("targetRotation", "rotationTransformName", "referenceRotationTransformName", "minRotationAngle"),
                    TrackingAxis("targetElevation", "elevationTransformName", "referenceElevationTransformName", "minElevationAngle"),
                },
            },
            // Airships' cargo lift. The floor keeps no target and does not save where it hangs. Its speed
            // follows a slider; the ghost goes at full speed from step to step.
            new ModPartModuleRow
            {
                moduleName = ElevatorModuleName, family = ModPartStateFamily.Pose, poses = new[]
                {
                    new ModPoseRow
                    {
                        kind = ModPoseKind.Shift, targetField = "travelDistance", transformField = "elevatorTransformName",
                        sign = -1f, rateField = "maxElevatorSpeed", step = 0.5f, settleSeconds = 0.25,
                    },
                },
            },
            // DSEV's rings. The counterweight turns the other way, and closes its gap faster, by the multiplier.
            new ModPartModuleRow
            {
                moduleName = "WBICentrifuge", family = ModPartStateFamily.Spin, stateField = "rotationState",
                onValue = "2|3", offValue = "0|1|4|5|6", spinBodies = new[]
                {
                    new ModSpinBodyRow
                    {
                        transformField = "centrifugeName", axisField = "rotationAxis", degreesPerSecond = 6f,
                        rateField = "rotationsPerMinute", closeField = "centrifugeAcceleration",
                    },
                    new ModSpinBodyRow
                    {
                        transformField = "counterTorqueName", axisField = "rotationAxis", degreesPerSecond = -6f,
                        rateField = "rotationsPerMinute", closeField = "centrifugeAcceleration",
                        shareField = "counterTorqueSpeedMultiplier",
                    },
                },
            },
            // Airships' gas turbine turns its fan by the field's degrees each physics tick: the lower of its
            // two rates here, since the throttle behind the other is not recorded for it.
            new ModPartModuleRow
            {
                moduleName = "WBIGasTurbine", family = ModPartStateFamily.Spin, stateField = "turbineStateID",
                onValue = "1|2|3", offValue = "0", spinBodies = new[]
                {
                    new ModSpinBodyRow
                    {
                        transformField = "turbineTransformName", axisField = "turbineAxis", degreesPerSecond = 50f,
                        rateField = "turbineMinRPS",
                    },
                },
            },
        };

        private static ModClipRow ErectorClip(string clip, string progress, string seconds, bool takesOver = false)
            => new ModClipRow
            {
                kind = ModClipKind.Held, clipName = clip, levelField = progress, secondsField = seconds,
                runsToEnd = true, takesOver = takesOver,
            };

        private const string MepLabStateField = "MEPlabState";
        private const string MepLabSavedStateKey = "Mep_State";

        private static readonly ModPartModuleRow[] NoRows = new ModPartModuleRow[0];
        private static readonly Dictionary<string, ModPartModuleRow[]> ByName = IndexRows();

        // Station Parts Expansion Redux's centrifuges: the turning ring and its counterweight, by
        // part name (runtime form). The ring ramps at 1, the counterweight at 2.
        private static readonly Dictionary<string, ModSpinBodyRow[]> SpinParts =
            new Dictionary<string, ModSpinBodyRow[]>(StringComparer.Ordinal)
            {
                { "sspx-inflatable-centrifuge-125-1", Spin("SpinCenter", 42f, "SpinCenterCounter", -84f) },
                { "sspx-inflatable-centrifuge-125-2", Spin("CompactSpinCentre", 35f, "CounterWeight", -70f) },
                { "sspx-inflatable-centrifuge-25-1", Spin("B_Rotation", 45f, "25mTorusCounterweight", -90f) },
                { "sspx-expandable-centrifuge-375-1", Spin("B_Center", 35f, "Counterweight", -70f) },
                { "sspx-expandable-centrifuge-375-2", Spin("SpinCenter", 25f, "Counterweights", -70f) },
                { "sspx-expandable-centrifuge-5-1", Spin("B_SpinCore", -35f, "B_Counterweight", 70f) },
                // Planetside: 200 degrees per second, times the part's factor, times wind and air density,
                // which are not recorded: about 1 in a normal wind at Kerbin, a tenth of it on Duna, where
                // the low density one belongs.
                { "Benjee10.MMSEV.baseTurbineGiant", Rotor(200f) },
                { "Benjee10.MMSEV.baseTurbineHighDensity", Rotor(1000f) },
                { "Benjee10.MMSEV.baseTurbineMedDensity", Rotor(200f) },
                { "Benjee10.MMSEV.baseTurbineLowDensity", Rotor(200f) },
                { "Benjee10.MMSEV.baseTurbineHelicalLarge1", Rotor(400f) },
                { "Benjee10.MMSEV.baseTurbineHelicalLarge2", Rotor(200f) },
                { "Benjee10.MMSEV.baseTurbineHelicalSmall", Rotor(400f) },
                { "Benjee10.MMSEV.baseTurbineHelicalTiny", Rotor(600f) },
            };

        internal const string KerbetrotterMeshToggle = "ModuleKerbetrotterMeshToggle";
        internal const string KerbetrotterMeshSwitch = "ModuleKerbetrotterMeshSwitch";
        internal const string KerbetrotterMultiLight = "ModuleKerbetrotterMultiLight";
        internal const string KerbetrotterLight = "ModuleKerbetrotterLight";
        internal const string ColorChangerModuleName = "ModuleColorChanger";
        internal const string KerbetrotterResourceSwitch = "ModuleKerbetrotterResourceSwitch";
        internal const string KerbetrotterDockingHeight = "ModuleKerbetrotterDockingAdjustment";
        /// <summary>Moves a label's texture to the place of the chosen contents (<see cref="ModPoseKind.Label"/>).</summary>
        internal const string KerbetrotterTextureShift = "ModuleKerbetrotterTextureShift";
        /// <summary>Turns a hover engine's rotors or a boat's propeller with the engine's power.</summary>
        internal const string KerbetrotterRotor = "ModuleKerbetrotterEngineAnimation";

        internal const string WildBlueMeshHelper = "WBIMeshHelper";
        internal const string WildBlueMeshToggle = "WBIMeshToggle";
        internal const string WildBlueNameTag = "WBINameTag";
        internal const string DecalsDecal = "WBIDecal";
        internal const string TrackingControllerModuleName = "WBITrackingController";
        internal const string WetWorkshop = "WBIWetWorkshop";
        internal const string MirroredSolarPanel = "WBIModuleMirroredSolarPanel";
        internal const string CoolingTower = "WBICoolingTower";
        internal const string StatusLight = "ModuleStatusLight";
        private const string Mk33Gears = "wbiMk33NoseGear|wbiMk33MainGear";

        // Near Future Aeronautics and Launch Vehicles.
        internal const string MultiStateEngineModuleName = "ModuleMultiStateEngine";
        internal const string AnimatedEngineModuleName = "AnimatedEngine";
        internal const string AnimatedRcsModuleName = "AnimatedRCS";
        internal const string PropSpinnerModuleName = "WBIPropSpinner";
        internal const string FirespitterPropellerModuleName = "FSplanePropellerSpinner";
        internal const string FirespitterTweakModuleName = "FSpropellerTweak";
        internal const string FirespitterSwivelModuleName = "FSanimateManually";
        /// <summary>Interstellar Fuel Switch's tanks whose clip shows how full they are.</summary>
        internal static readonly string[] FillClipModuleNames = { "AnimatedContainerContent", "InflatableStorageTank" };
        /// <summary>Station Parts Expansion Redux's adjustable base legs, posed from the snapshot.</summary>
        internal const string AdjustableLegModuleName = "ModuleAdjustableLeg";
        /// <summary>The emissive alpha of a HeatGlow row's Medium state (its events fire at 0.4 and 0.8).</summary>
        internal const float GlowMediumAlpha = 0.5f;
        /// <summary>The recorded engine power from which <c>WBIPropSpinner</c> shows the blurred disc, when its
        /// config names none.</summary>
        internal const float PropBlurPower = 0.3f;

        internal static readonly ModEngineClipRow[] EngineClipRows =
        {
            new ModEngineClipRow
            {
                moduleName = DeployableEngineModuleName, clipField = "EngineAnimationName",
                clipNames = new[] { "ShroudOpen" },
            },
            new ModEngineClipRow
            {
                moduleName = MultiStateEngineModuleName, clipField = "EngineAnimationName", speedField = "SpeedMultiplier",
                clipNames = new[] { "OpenJet", "ReverseThrust" }, secondMode = true, everyAnimation = true,
            },
            // BDAnimationModules. The engine lights once the clip has run WaitForAnimation of its way; the
            // events are the engine's, so the ghost's clip starts with the flame. It plays every animation of
            // that name: the IUS nozzle's bars have one, its bell another (Raidernick's ius_top).
            new ModEngineClipRow
            {
                moduleName = AnimatedEngineModuleName, clipField = "EngineAnimationName", clipNames = new string[0],
                everyAnimation = true,
            },
        };

        internal static bool TryGetEngineClipRow(string moduleName, out ModEngineClipRow row)
        {
            row = null;
            for (int i = 0; i < EngineClipRows.Length; i++)
                if (string.Equals(EngineClipRows[i].moduleName, moduleName, StringComparison.Ordinal))
                    row = EngineClipRows[i];
            return row != null;
        }

        internal const float SpinAcceleration = 1f;
        internal const float SpinCounterweightAcceleration = 2f;

        // One axis of the tube's head, in frames of its clip away from the middle. The module steps two frames
        // a drawn frame towards the other port and one on the way back, taken as 60 frames a second. Ten
        // frames are at most 6 cm of shift and 0.6 degrees of tilt.
        private static ModPoseRow FlexoTubeAxis(string saved, string live, string clip, int partner) => new ModPoseRow
        {
            kind = ModPoseKind.ClipPair, targetField = saved, liveField = live, clipName = clip, partner = partner,
            clipFrames = 401, restValue = 200f, onlyWhileFlag = "IsDeployed", busyFlag = "moving",
            savedStateField = "state", savedStateStart = "Docked", step = 10f, settleSeconds = 0.5,
            rate = 120f, backRate = 60f, automatic = true,
        };

        private static ModPoseRow TrackingAxis(string target, string transform, string reference, string limit) => new ModPoseRow
        {
            kind = ModPoseKind.Dish, targetField = target, transformField = transform, restField = reference,
            limitField = limit, round = true, step = 5f, settleSeconds = 2.0, automatic = true,
        };

        // A turbine closes a share of the gap to its speed each second: half way in 0.7 s.
        private static ModSpinBodyRow[] Rotor(float rate) => new[]
        {
            new ModSpinBodyRow { transformName = "pivot", degreesPerSecond = rate, acceleration = rate * 0.7f },
        };

        private static ModPartModuleRow ChoiceRow(string moduleName, ModPoseRow pose)
            => new ModPartModuleRow { moduleName = moduleName, family = ModPartStateFamily.Pose, poses = new[] { pose } };

        private static ModPoseRow LogoPanels() => new ModPoseRow
        {
            kind = ModPoseKind.Show, targetField = "decalsVisible", transformField = "logoPanelTransforms",
            oneGroup = true,
        };

        // On from the press; the clip then brightens the lens and, on some models, the lights.
        private static ModPartModuleRow WildBlueLampRow(string moduleName) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Lamp, stateField = "isDeployed",
            clipField = "animationName",
        };

        private static ModPartModuleRow UniversalStorageScienceRow(string moduleName, ModClipRow[] clips)
            => new ModPartModuleRow
            {
                moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = "IsDeployed",
                clipField = "deployAnimationName", speedField = "animSpeed", startMarked = true, clips = clips,
                pressEvent = "ToggleEvent",
            };

        private static ModClipRow UniversalSample(int number) => new ModClipRow
        {
            kind = ModClipKind.Held, clipField = "sampleAnimationName",
            clipSuffix = number.ToString(CultureInfo.InvariantCulture), levelField = "experimentsNumber",
            levelStart = number - 1, onlyWhileDeployed = true,
        };

        private static ModSpinBodyRow[] Spin(string ring, float ringRate, string counter, float counterRate)
        {
            return new[]
            {
                new ModSpinBodyRow { transformName = ring, degreesPerSecond = ringRate, acceleration = SpinAcceleration },
                new ModSpinBodyRow
                {
                    transformName = counter, degreesPerSecond = counterRate,
                    acceleration = SpinCounterweightAcceleration,
                },
            };
        }

        // Every DMModuleScienceAnimate class: the one-way clip in slot 0, the two sample clips after it.
        private static ModClipRow[] ScienceClips(params ModClipRow[] more)
        {
            var clips = new List<ModClipRow>
            {
                new ModClipRow
                {
                    kind = ModClipKind.PlayOnce, clipField = "animationName", speedField = "animSpeed",
                    oneWayOnly = true,
                },
                SampleClip("sampleAnim"),
                SampleClip("indicatorAnim"),
            };
            clips.AddRange(more);
            return clips.ToArray();
        }

        private static ModClipRow SampleClip(string field) => new ModClipRow
        {
            kind = ModClipKind.Held, clipField = field, speedField = "animSpeed",
            levelField = "experimentNumber", limitField = "experimentLimit",
        };

        private static ModClipRow[] GenericScienceClips() => new[]
        {
            new ModClipRow
            {
                kind = ModClipKind.PlayOnce, clipField = "animationName", speedField = "animSpeed", oneWayOnly = true,
            },
            new ModClipRow
            {
                kind = ModClipKind.Held, clipField = "sampleAnim", speedField = "animSpeed",
                levelField = "experimentsNumber", limitField = "experimentsLimit",
            },
        };

        private static ModPartModuleRow BluedogClipRow(
            string moduleName, string stateField, bool numeric, string layerField) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = stateField,
            numericState = numeric, clipField = "animationName", layerField = layerField,
            startMarked = true, ownClip = true,
        };

        private static ModPartModuleRow NamedShroudRow(string moduleName) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Shroud, stateField = "isJettisoned",
            transformField = "jettisonName",
        };

        private static ModPartModuleRow TundraDecouplerRow(string moduleName) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = "deployState",
            onValue = "EXTENDING|EXTENDED", offValue = "RETRACTED",
            clipField = "animationName", speedField = "animSpeed", startMarked = true, ownClip = true,
        };

        private static ModPartModuleRow AnimatedDecouplerRow(string moduleName, string stateField) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = stateField,
            clipField = "animationName", layerField = "layer", startMarked = true, ownClip = true,
            clipStartsState = true, pressEvent = "Decouple",
        };

        private static ModPartModuleRow InflatableRow(string moduleName, string clip, float retractSpeed,
            string pressEvent, bool pressStartsLate = false)
            => new ModPartModuleRow
            {
                moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = "isDeployed",
                clipField = "deployAnimationName", clipName = clip, retractSpeed = retractSpeed,
                startMarked = true, ownClip = true, pressEvent = pressEvent, pressStartsLate = pressStartsLate,
            };

        private static ModPartModuleRow FirespitterEngineRow(string moduleName) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Spin, stateField = "EngineIgnited",
            vetoField = "flameout",
        };

        private static ModPartModuleRow FusionReactorRow(string moduleName) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Light, stateField = "Enabled",
        };

        internal static bool IsFusionReactor(string moduleName)
            => moduleName == "FusionReactor" || moduleName == "ModuleFusionEngine";

        // Enabled turns the module on and sends its clip out, both at the press.
        private static ModPartModuleRow SpaceDustRow(
            string moduleName, string clipField, string pressEvent, params ModClipRow[] clips) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = "Enabled",
            clipField = clipField, startMarked = true, ownClip = true, pressEvent = pressEvent,
            clips = clips.Length > 0 ? clips : null,
        };

        // The rover Goo and Materials bays bring their samples out behind the doors.
        private static ModClipRow[] GooMatClips()
        {
            ModClipRow[] clips = ScienceClips();
            clips[1] = new ModClipRow
            {
                kind = ModClipKind.Held, clipField = "sampleAnim", speed = 1.5f, returnSpeed = 2f,
                levelField = "experimentNumber", limitField = "experimentLimit", onlyWhileDeployed = true,
            };
            return clips;
        }

        private static ModClipRow CollectorLoop() => new ModClipRow
        {
            kind = ModClipKind.DeployLoop, clipField = "loopingAnim", startsWithDeploy = true, returnSpeed = 1f,
        };

        private static ModSpinBodyRow SoilMoistureArm() => new ModSpinBodyRow
        {
            transformName = "armBase", degreesPerSecond = 20f, unwindRate = 50f,
        };

        private static ModPartModuleRow DMagicRow(
            string moduleName, ModClipRow[] clips, params ModSpinBodyRow[] spinBodies)
            => new ModPartModuleRow
            {
                moduleName = moduleName, family = ModPartStateFamily.Deploy,
                stateField = "IsDeployed", clipField = "animationName", startMarked = true,
                speedField = "animSpeed", oneWayField = "oneWayAnimation", clips = clips,
                secondClipField = "bayAnimation", secondClipFlag = "USScience",
                spinField = spinBodies.Length > 0 ? "fullyDeployed" : null,
                savedSpinField = spinBodies.Length > 0 ? "IsDeployed" : null,
                spinBodies = spinBodies.Length > 0 ? spinBodies : null,
            };

        private static ModPartModuleRow PlanetaryBaseRow(string moduleName) => new ModPartModuleRow
        {
            moduleName = moduleName, family = ModPartStateFamily.Deploy, stateField = "nextIsReverse",
            clipField = "animationName", layerField = "layer", startMarked = true, ownClip = true,
        };

        private static ModPartModuleRow DMagicSigintRow()
        {
            ModPartModuleRow row = DMagicRow(SigintModuleName, ScienceClips());
            row.brokenField = "broken";
            row.hiddenObjects = new[]
            {
                "dish_Mesh.000", "dish_Mesh.001", "dish_Mesh.002", "dish_Mesh.003",
                "focalColumn", "dishCenter", "focalHead",
            };
            return row;
        }

        private static Dictionary<string, ModPartModuleRow[]> IndexRows()
        {
            var index = new Dictionary<string, ModPartModuleRow[]>(StringComparer.Ordinal);
            for (int i = 0; i < Rows.Length; i++)
            {
                string name = Rows[i].moduleName;
                if (index.ContainsKey(name)) continue;
                index[name] = Array.FindAll(Rows, r => r.moduleName == name);
            }
            return index;
        }

        /// <summary>Whether the table covers the module; false for every stock module. A row for named parts
        /// alone (<see cref="ModPartModuleRow.lampPartName"/>) counts on those only, so no pod is looked at
        /// for it.</summary>
        internal static bool Covers(string moduleName, string partName = null)
            => Array.Exists(RowsOf(moduleName), r => r.lampPartName == null || r.IsLampOf(partName));

        /// <summary>Whether a covered module's stock state, if its class has one, is a row's to read:
        /// <c>WBIModuleMirroredSolarPanel</c> has a pose row and opens and breaks as a stock panel.</summary>
        internal static bool CoversMoreThanPoses(string moduleName)
            => Covers(moduleName) && Array.Exists(RowsOf(moduleName), r => r.family != ModPartStateFamily.Pose);

        /// <summary>The rows of a module name, one per family.</summary>
        internal static ModPartModuleRow[] RowsOf(string moduleName)
            => !string.IsNullOrEmpty(moduleName) && ByName.TryGetValue(moduleName, out ModPartModuleRow[] rows)
                ? rows : NoRows;

        /// <summary>
        /// Every member of the module that recording, the ghost and the snapshot read of it by name, each
        /// once: what <c>ModUpdateCheck</c> looks for. A new column that names a member is added here
        /// (<c>ModUpdateCheckTests</c> reds on one that is not).
        /// </summary>
        internal static List<string> MembersOf(string moduleName)
        {
            var members = new List<string>();
            foreach (ModPartModuleRow row in RowsOf(moduleName))
            {
                AddMembers(members, row.stateField, row.vetoField, row.presentField, row.clipField, row.spinField,
                    row.savedSpinField, row.layerField, row.speedField, row.oneWayField, row.secondClipField,
                    row.secondClipFlag, row.brokenField, row.breakObjectField, row.limitField, row.transformField);
                for (int i = 0; row.clips != null && i < row.clips.Length; i++)
                    AddMembers(members, row.clips[i].clipField, row.clips[i].speedField, row.clips[i].levelField,
                        row.clips[i].limitField, row.clips[i].secondsField, row.clips[i].flagField, row.clips[i].flagPercentField, row.clips[i].flagGate);
                for (int i = 0; row.poses != null && i < row.poses.Length; i++)
                    AddMembers(members, row.poses[i].targetField, row.poses[i].transformField, row.poses[i].restField,
                        row.poses[i].axisField, row.poses[i].fromField, row.poses[i].toField, row.poses[i].turnsFlag,
                        row.poses[i].leftFlag, row.poses[i].leftKnownFlag, row.poses[i].leftGate,
                        row.poses[i].leftTransformField, row.poses[i].leftFromField, row.poses[i].leftToField,
                        row.poses[i].rateField, row.poses[i].automaticFlag, row.poses[i].offFlag,
                        row.poses[i].rangeField, row.poses[i].steerField,
                        row.poses[i].fullField, row.poses[i].fullSpeedField, row.poses[i].unitsFlag,
                        row.poses[i].liveField, row.poses[i].onlyWhileFlag, row.poses[i].busyFlag,
                        row.poses[i].savedStateField,
                        row.poses[i].shareField, row.poses[i].reachField, row.poses[i].reachSecondsField,
                        row.poses[i].otherReachFlag, row.poses[i].otherReachSecondsField, row.poses[i].steerRangeField,
                        row.poses[i].steerPitchField, row.poses[i].steerYawField, row.poses[i].steerRollField,
                        row.poses[i].unsetFlag, row.poses[i].unsetGate,
                        row.poses[i].groupField, row.poses[i].foldedField,
                        row.poses[i].restObjectsField, row.poses[i].moreObjectsField,
                        row.poses[i].standField, row.poses[i].movingField, row.poses[i].roundMinField, row.poses[i].limitField,
                        row.poses[i].roundMaxField);
                for (int i = 0; row.spinBodies != null && i < row.spinBodies.Length; i++)
                    AddMembers(members, row.spinBodies[i].transformField, row.spinBodies[i].axisField,
                        row.spinBodies[i].rateField, row.spinBodies[i].shareField, row.spinBodies[i].closeField);
            }
            if (TryGetEngineClipRow(moduleName, out ModEngineClipRow engine)) AddMembers(members, engine.clipField, engine.speedField);
            return members;
        }

        private static void AddMembers(List<string> members, params string[] names)
        {
            foreach (string name in names)
                if (!string.IsNullOrEmpty(name) && !members.Contains(name)) members.Add(name);
        }

        internal const string StockLightModuleName = "ModuleLight";
        /// <summary>What Surface Mounted Lights makes of every stock lamp, and its own two single lamps: a
        /// ModuleLight with the same saved state, so lamp 0.</summary>
        internal const string EvaLightModuleName = "ModuleLightEva";

        /// <summary>Whether the snapshot reader reads this ModuleLight's saved state as the part's lamp 0.</summary>
        internal static bool IsSavedLight(string moduleName)
            => moduleName == StockLightModuleName || moduleName == EvaLightModuleName;

        /// <summary>Whether a LightOn / LightOff names a lamp switched by number (<see cref="ModPartLamps"/>),
        /// not the part's stock lamp.</summary>
        internal static bool IsNumberedLamp(int eventModuleIndex) => eventModuleIndex > 0;

        internal static bool TryGetRow(string moduleName, ModPartStateFamily family, out ModPartModuleRow row)
        {
            ModPartModuleRow[] rows = RowsOf(moduleName);
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].family != family) continue;
                row = rows[i];
                return true;
            }
            row = null;
            return false;
        }

        /// <summary>Whether the module's deploy row is a start-marked one that shares its clip with
        /// every other such module of the part that names the same clip.</summary>
        internal static bool SharesDeployClip(string moduleName)
            => TryGetRow(moduleName, ModPartStateFamily.Deploy, out ModPartModuleRow row)
                && row.startMarked && !row.ownClip;

        /// <summary>The turning transforms of a part, by its runtime name.</summary>
        internal static bool TryGetSpinPart(string partName, out ModSpinBodyRow[] bodies)
        {
            bodies = null;
            return !string.IsNullOrEmpty(partName) && SpinParts.TryGetValue(partName, out bodies);
        }

        /// <summary>
        /// The row of <paramref name="family"/> that applies to module <paramref name="moduleIndex"/> of
        /// a part, given the part's module names. Pure half of the one-owner rules the recorders, the snapshot
        /// reader and the ghost builder share: a family is a stock module's where the part has one.
        /// Every deploy, pose and lamp module owns its row, since each has its own state on the ghost; of the
        /// other families only the first does, because a part's ghost has one shroud state, one
        /// lamp, one glow and one spin. Several DMagic modules (<see cref="SharesDeployClip"/>) that
        /// play the same clip have one owner, the first, which answers for the others
        /// (<see cref="ModPartModuleRow.SharedClipState"/>).
        /// <paramref name="deployClips"/> is the clip each module names; without it (a saved part
        /// holds no clip names) they all count as playing the same one.
        /// </summary>
        internal static bool TryGetOwningRow(
            IList<string> moduleNames, int moduleIndex, ModPartStateFamily family, bool stockDeployFamily,
            out ModPartModuleRow row, IList<string> deployClips = null)
        {
            row = null;
            if (moduleNames == null || moduleIndex < 0 || moduleIndex >= moduleNames.Count
                || !TryGetRow(moduleNames[moduleIndex], family, out ModPartModuleRow found))
                return false;
            if (!found.AppliesTo(moduleNames)) return false;
            switch (family)
            {
                case ModPartStateFamily.Deploy:
                    if (stockDeployFamily) return false;
                    for (int i = 0; found.startMarked && !found.ownClip && i < moduleIndex; i++)
                        if (SharesDeployClip(moduleNames[i])
                            && (deployClips == null || deployClips[i] == deployClips[moduleIndex])) return false;
                    break;
                case ModPartStateFamily.Shroud:
                    if (moduleNames.Contains("ModuleJettison")) return false;
                    break;
                case ModPartStateFamily.Light:
                    if (moduleNames.Contains(StockLightModuleName) || moduleNames.Contains(EvaLightModuleName)
                        || moduleNames.Contains("ModuleColorChanger")) return false;
                    break;
                case ModPartStateFamily.HeatGlow:
                    if (moduleNames.Contains("ModuleAnimateHeat")) return false;
                    break;
            }
            bool onePerPart = family != ModPartStateFamily.Deploy && family != ModPartStateFamily.Pose
                && family != ModPartStateFamily.Lamp;
            for (int i = 0; onePerPart && i < moduleIndex; i++)
                if (TryGetRow(moduleNames[i], family, out _)) return false;
            row = found;
            return true;
        }
    }

    /// <summary>
    /// A field or property of a live mod module, resolved once by name. Takes <c>object</c>, so it
    /// is headless-testable over a stand-in type; no mod method runs but a property's getter.
    /// </summary>
    internal sealed class ModPartMember
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private readonly FieldInfo field;
        private readonly PropertyInfo property;

        private ModPartMember(FieldInfo field, PropertyInfo property)
        {
            this.field = field;
            this.property = property;
        }

        /// <summary>The member of that name on the instance's type or a base type; null when there is none.</summary>
        internal static ModPartMember Resolve(object instance, string name)
        {
            return instance != null ? ResolveOnType(instance.GetType(), name) : null;
        }

        /// <summary>The same for a type, before any instance of it exists.</summary>
        internal static ModPartMember ResolveOnType(Type type, string name)
        {
            if (string.IsNullOrEmpty(name) || IsForbidden(name)) return null;
            for (Type t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, Members);
                if (f != null) return new ModPartMember(f, null);
                PropertyInfo p = t.GetProperty(name, Members);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0) return new ModPartMember(null, p);
            }
            return null;
        }

        /// <summary>
        /// Never read: DMagic's DMSoilMoisture implements IScalarModule.OnStop with a getter that
        /// returns itself, and a stack overflow ends KSP (no catch sees it). Covers the explicit
        /// interface form too ("IScalarModule.OnStop").
        /// </summary>
        internal static bool IsForbidden(string name)
            => string.Equals(name, "OnStop", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".OnStop", StringComparison.OrdinalIgnoreCase);

        /// <summary>The value; null when it is null or cannot be read.</summary>
        internal object ReadValue(object instance)
        {
            try
            {
                return field != null ? field.GetValue(instance) : property.GetValue(instance, null);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>The value as invariant text; null when it is null or cannot be read.</summary>
        internal string ReadText(object instance)
        {
            object value = ReadValue(instance);
            if (value == null) return null;
            var formattable = value as IFormattable;
            return formattable != null && !(value is Enum)
                ? formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString();
        }

        /// <summary>Resolves and reads in one step; null when the member is missing.</summary>
        internal static string ReadText(object instance, string name)
            => Resolve(instance, name)?.ReadText(instance);

        /// <summary>A two-number config field, unrounded; false when it is missing or no such field.</summary>
        internal static bool TryReadRange(object instance, string name, out UnityEngine.Vector2 value)
        {
            value = default(UnityEngine.Vector2);
            ModPartMember member = Resolve(instance, name);
            if (member?.field == null || !(member.field.GetValue(instance) is UnityEngine.Vector2 read)) return false;
            value = read;
            return true;
        }

        /// <summary>A vector config field, unrounded, or a text field "x,y,z"; false when it is missing or
        /// neither.</summary>
        internal static bool TryReadVector(object instance, string name, out UnityEngine.Vector3 value)
        {
            value = default(UnityEngine.Vector3);
            ModPartMember member = Resolve(instance, name);
            object raw = member?.field?.GetValue(instance);
            if (raw is UnityEngine.Vector3 read)
            {
                value = read;
                return true;
            }
            string[] parts = (raw as string)?.Split(',');
            if (parts == null || parts.Length != 3) return false;
            var numbers = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i])) return false;
            value = new UnityEngine.Vector3(numbers[0], numbers[1], numbers[2]);
            return true;
        }

        /// <summary>Calls a method of the module that takes nothing; false when it has none or it threw.</summary>
        internal static bool Call(object instance, string method)
        {
            try
            {
                MethodInfo found = null;
                for (Type t = instance?.GetType(); t != null && found == null; t = t.BaseType)
                    found = t.GetMethod(method, Members, null, Type.EmptyTypes, null);
                found?.Invoke(instance, null);
                return found != null;
            }
            catch (Exception ex)
            {
                ParsekLog.VerboseRateLimited("Recorder", "mod-member-call-" + method,
                    $"{instance.GetType().Name}.{method} threw {(ex.InnerException ?? ex).GetType().Name}", 60.0);
                return false;
            }
        }

        internal static bool TryReadFloat(object instance, string name, out float value)
        {
            value = 0f;
            string text = ReadText(instance, name);
            return text != null
                && float.TryParse(text, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
