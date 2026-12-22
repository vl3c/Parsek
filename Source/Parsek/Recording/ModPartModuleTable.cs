using System;
using System.Collections.Generic;
using System.Reflection;

namespace Parsek
{
    /// <summary>What a <see cref="ModPartModuleRow"/>'s state means, and so which existing part
    /// event family records it.</summary>
    internal enum ModPartStateFamily
    {
        /// <summary>A deploy clip: DeployableExtended / DeployableRetracted, written when the clip has ended.</summary>
        Deploy,
        /// <summary>A shroud: ShroudJettisoned once.</summary>
        Shroud,
        /// <summary>A cabin light: LightOn / LightOff.</summary>
        Light,
        /// <summary>A 0..1 glow read through stock's IScalarModule: ThermalAnimationHot / Medium / Cold.</summary>
        HeatGlow,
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
        /// <summary>The state text of the on end (deployed, jettisoned, lit); case is ignored.</summary>
        internal string onValue = "True";
        /// <summary>The state text of the off end. Any other text is no opinion.</summary>
        internal string offValue = "False";

        /// <summary>Shroud rows: a second flag that, when False, means the shroud is not there. Null for none.</summary>
        internal string presentField;

        /// <summary>Deploy rows: the config field naming the clip. Null when <see cref="clipName"/> is fixed.</summary>
        internal string clipField;
        /// <summary>Deploy rows: the clip when no field names it, or when that field is empty.</summary>
        internal string clipName;
        /// <summary>Deploy rows: the clip's normalized time at the DEPLOYED end, 0 or 1; the stowed end is the other.</summary>
        internal float deployedTime = 1f;

        /// <summary>Deploy rows: a bool field that is true while the part's spin parts turn
        /// (<see cref="ModPartModuleTable.TryGetSpinPart"/>). Null for none.</summary>
        internal string spinField;

        /// <summary>The row applies only to a part that also carries this module. Null for any part.</summary>
        internal string requiresModule;

        /// <summary>Light rows: the shader property lit and the transform whose renderers carry it.</summary>
        internal string shaderProperty;
        internal string transformName;

        internal float StowedTime => deployedTime >= 0.5f ? 0f : 1f;

        /// <summary>Pure: classifies one state text.</summary>
        internal ModPartStateRead Classify(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return ModPartStateRead.Unreadable;
            string text = raw.Trim();
            if (text.Length == 0) return ModPartStateRead.Unreadable;
            if (string.Equals(text, onValue, StringComparison.OrdinalIgnoreCase)) return ModPartStateRead.On;
            if (string.Equals(text, offValue, StringComparison.OrdinalIgnoreCase)) return ModPartStateRead.Off;
            return ModPartStateRead.NoOpinion;
        }

        /// <summary>
        /// Pure: the state of a saved MODULE node of this module. A shroud whose
        /// <see cref="presentField"/> is False reads On (gone), as its live twin does.
        /// </summary>
        internal ModPartStateRead ReadSaved(ConfigNode module)
        {
            if (module == null || string.IsNullOrEmpty(stateField)) return ModPartStateRead.Unreadable;
            return WithPresence(Classify(module.GetValue(stateField)),
                presentField != null ? module.GetValue(presentField) : null);
        }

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
        /// <summary>The clip names the module uses; the first one the model holds is played.
        /// Normalized time 0 is the rest end.</summary>
        internal string[] clipNames;
        /// <summary>True when the far end is "the second engine mode runs" rather than "an engine runs".</summary>
        internal bool secondMode;
    }

    /// <summary>One turning transform of a part: degrees per second about its own Z, and its ramp.</summary>
    internal sealed class ModSpinBodyRow
    {
        internal string transformName;
        internal float degreesPerSecond;
        /// <summary>Degrees per second gained or lost each second.</summary>
        internal float acceleration;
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
            // SystemHeat's radiator glow. The same animator paints fuel lights on other parts,
            // hence the required module.
            new ModPartModuleRow
            {
                moduleName = SystemHeatColorAnimatorModuleName, family = ModPartStateFamily.HeatGlow,
                requiresModule = SystemHeatRadiatorModuleName,
            },
        };

        private static readonly Dictionary<string, ModPartModuleRow> ByName = IndexRows();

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
            };

        // Near Future Aeronautics and Launch Vehicles.
        internal const string MultiStateEngineModuleName = "ModuleMultiStateEngine";
        internal const string PropSpinnerModuleName = "WBIPropSpinner";
        /// <summary>Station Parts Expansion Redux's adjustable base legs, posed from the snapshot.</summary>
        internal const string AdjustableLegModuleName = "ModuleAdjustableLeg";
        /// <summary>The emissive alpha of a HeatGlow row's Medium state (its events fire at 0.4 and 0.8).</summary>
        internal const float GlowMediumAlpha = 0.5f;
        /// <summary>The recorded engine power from which <c>WBIPropSpinner</c> shows the blurred disc.</summary>
        internal const float PropBlurPower = 0.3f;

        internal static readonly ModEngineClipRow[] EngineClipRows =
        {
            new ModEngineClipRow { moduleName = "ModuleDeployableEngine", clipNames = new[] { "ShroudOpen" } },
            new ModEngineClipRow
            {
                moduleName = MultiStateEngineModuleName, clipNames = new[] { "OpenJet", "ReverseThrust" },
                secondMode = true,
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

        private static Dictionary<string, ModPartModuleRow> IndexRows()
        {
            var index = new Dictionary<string, ModPartModuleRow>(StringComparer.Ordinal);
            for (int i = 0; i < Rows.Length; i++) index[Rows[i].moduleName] = Rows[i];
            return index;
        }

        /// <summary>The row of a module name; false for every stock module.</summary>
        internal static bool TryGetRow(string moduleName, out ModPartModuleRow row)
        {
            row = null;
            return !string.IsNullOrEmpty(moduleName) && ByName.TryGetValue(moduleName, out row);
        }

        internal static bool TryGetRow(string moduleName, ModPartStateFamily family, out ModPartModuleRow row)
            => TryGetRow(moduleName, out row) && row.family == family;

        /// <summary>The turning transforms of a part, by its runtime name.</summary>
        internal static bool TryGetSpinPart(string partName, out ModSpinBodyRow[] bodies)
        {
            bodies = null;
            return !string.IsNullOrEmpty(partName) && SpinParts.TryGetValue(partName, out bodies);
        }

        /// <summary>
        /// The row that applies to module <paramref name="moduleIndex"/> of a part, given the
        /// part's module names. Pure half of the one-owner rules the recorders, the snapshot
        /// reader and the ghost builder share: a family is a stock module's where the part has one.
        /// Every deploy module owns its row, since each clip has its own pose on the ghost; of the
        /// other families only the first does, because a part's ghost has one shroud state, one
        /// lamp and one glow.
        /// </summary>
        internal static bool TryGetOwningRow(
            IList<string> moduleNames, int moduleIndex, bool stockDeployFamily, out ModPartModuleRow row)
        {
            row = null;
            if (moduleNames == null || moduleIndex < 0 || moduleIndex >= moduleNames.Count
                || !TryGetRow(moduleNames[moduleIndex], out ModPartModuleRow found))
                return false;
            if (found.requiresModule != null && !moduleNames.Contains(found.requiresModule)) return false;
            switch (found.family)
            {
                case ModPartStateFamily.Deploy:
                    if (stockDeployFamily) return false;
                    break;
                case ModPartStateFamily.Shroud:
                    if (moduleNames.Contains("ModuleJettison")) return false;
                    break;
                case ModPartStateFamily.Light:
                    if (moduleNames.Contains("ModuleLight") || moduleNames.Contains("ModuleColorChanger")) return false;
                    break;
                case ModPartStateFamily.HeatGlow:
                    if (moduleNames.Contains("ModuleAnimateHeat")) return false;
                    break;
            }
            for (int i = 0; found.family != ModPartStateFamily.Deploy && i < moduleIndex; i++)
                if (TryGetRow(moduleNames[i], found.family, out _)) return false;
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
        private const BindingFlags InstanceMembers =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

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
            if (instance == null || string.IsNullOrEmpty(name)) return null;
            for (Type t = instance.GetType(); t != null && t != typeof(object); t = t.BaseType)
            {
                FieldInfo f = t.GetField(name, InstanceMembers);
                if (f != null) return new ModPartMember(f, null);
                PropertyInfo p = t.GetProperty(name, InstanceMembers);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0) return new ModPartMember(null, p);
            }
            return null;
        }

        /// <summary>The value as invariant text; null when it is null or cannot be read.</summary>
        internal string ReadText(object instance)
        {
            object value;
            try
            {
                value = field != null ? field.GetValue(instance) : property.GetValue(instance, null);
            }
            catch (Exception)
            {
                return null;
            }
            if (value == null) return null;
            var formattable = value as IFormattable;
            return formattable != null && !(value is Enum)
                ? formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString();
        }

        /// <summary>Resolves and reads in one step; null when the member is missing.</summary>
        internal static string ReadText(object instance, string name)
            => Resolve(instance, name)?.ReadText(instance);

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
