using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    /// <summary>Which mod gives a part the shape its player chose.</summary>
    internal enum ProceduralPartKind
    {
        None,
        /// <summary>Procedural Parts: tanks, boosters, heat shields, batteries, decouplers.</summary>
        ProceduralPart,
        /// <summary>Procedural Fairings: a fairing base, adapter or plate.</summary>
        FairingBase,
        /// <summary>Procedural Fairings: one side shell.</summary>
        FairingSide,
        /// <summary>B9 Procedural Wings: a wing or a control surface.</summary>
        Wing,
        /// <summary>A KSPWheel part with a model for each side of the craft, showing its mirrored one.</summary>
        SidedModel,
    }

    /// <summary>
    /// What a saved PART node says about a procedural part. Pure: the mods' module and field names live
    /// here, their methods in <see cref="ProceduralPartCopy"/>. Read from Procedural Parts 2.8.0,
    /// Procedural Fairings 6.8.1.0 and B9-PWings-Modified 0.46.1 (docs/dev/mod-compatibility-notes.md,
    /// "Procedural parts"). Every shape is a function of the fields those modules save on the part, so a
    /// recording made before this support carries all of it.
    /// </summary>
    internal static class ProceduralPartShape
    {
        internal const string PartModuleName = "ProceduralPart";
        internal const string ShapeModulePrefix = "ProceduralShape";
        internal const string BoosterModuleName = "ProceduralSRB";
        internal const string HeatShieldModuleName = "ProceduralHeatshield";
        internal const string FairingBaseModuleName = "ProceduralFairingBase";
        internal const string FairingSideModuleName = "ProceduralFairingSide";
        internal const string WingModuleName = "WingProcedural";

        internal const string ShapeNameKey = "shapeName";
        internal const string MirroredKey = "isClone";

        // Saved beside the shape and not part of it: the wing's shadow copies of its own fields, and the
        // cost, mass and staging numbers.
        private const string WingShadowSuffix = "Cached";
        private static readonly string[] NotShapeKeys =
        {
            "name", "isEnabled", "persistentId", "stagingEnabled", "stagingToggleEnabledEditor",
            "stagingToggleEnabledFlight", "moduleCost", "moduleMass", "upgradesApplied", "mass", "aeroUIMass",
            "stockLiftCoefficient", "aeroIsLiftingSurface", "fuelSelectedTankSetup",
        };

        internal static ProceduralPartKind KindOfModule(string moduleName)
        {
            switch (moduleName)
            {
                case PartModuleName: return ProceduralPartKind.ProceduralPart;
                case FairingBaseModuleName: return ProceduralPartKind.FairingBase;
                case FairingSideModuleName: return ProceduralPartKind.FairingSide;
                case WingModuleName: return ProceduralPartKind.Wing;
                case KspWheelModule.SidedModelModuleName: return ProceduralPartKind.SidedModel;
                default: return ProceduralPartKind.None;
            }
        }

        /// <summary>The kind of a saved part, from the first of its modules that has one.</summary>
        internal static ProceduralPartKind KindOf(ConfigNode partNode)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            for (int i = 0; modules != null && i < modules.Length; i++)
            {
                ProceduralPartKind kind = KindOfModule(modules[i].GetValue("name"));
                if (kind != ProceduralPartKind.None) return kind;
            }
            return ProceduralPartKind.None;
        }

        /// <summary>Whether a module's saved fields shape a part of this kind, so the hidden copy loads
        /// them and the shape key holds them.</summary>
        internal static bool ShapesPart(ProceduralPartKind kind, string moduleName)
        {
            if (string.IsNullOrEmpty(moduleName) || kind == ProceduralPartKind.None) return false;
            if (kind != ProceduralPartKind.ProceduralPart) return KindOfModule(moduleName) == kind;
            return moduleName == PartModuleName || moduleName == BoosterModuleName || moduleName == HeatShieldModuleName
                || moduleName.StartsWith(ShapeModulePrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// Names one built shape: the part and every saved field that shapes it, so two parts with one
        /// key look the same. Null when no module of <paramref name="kind"/> is saved on the part.
        /// </summary>
        internal static string ShapeKey(ProceduralPartKind kind, string partName, ConfigNode partNode)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            if (modules == null || kind == ProceduralPartKind.None) return null;
            // The prefab carries the plain side's model already.
            if (kind == ProceduralPartKind.SidedModel
                && GhostPartScale.FindModule(partNode, KspWheelModule.SidedModelModuleName)?.GetValue(MirroredKey) != "True")
                return null;
            var key = new StringBuilder(partName).Append('|').Append(kind);
            bool any = false;
            for (int i = 0; i < modules.Length; i++)
            {
                string moduleName = modules[i].GetValue("name");
                if (!ShapesPart(kind, moduleName)) continue;
                any |= KindOfModule(moduleName) == kind;
                key.Append('|').Append(moduleName);
                foreach (ConfigNode.Value v in modules[i].values)
                    if (IsShapeField(v.name)) key.Append(';').Append(v.name).Append('=').Append(v.value);
            }
            return any ? key.ToString() : null;
        }

        internal static bool IsShapeField(string field)
            => Array.IndexOf(NotShapeKeys, field) < 0 && !field.EndsWith(WingShadowSuffix, StringComparison.Ordinal);

        /// <summary>The <paramref name="occurrence"/>-th saved MODULE of a name, null when there is none.</summary>
        internal static ConfigNode SavedModule(ConfigNode partNode, string moduleName, int occurrence)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            for (int i = 0; modules != null && i < modules.Length; i++)
                if (modules[i].GetValue("name") == moduleName && occurrence-- == 0) return modules[i];
            return null;
        }

        /// <summary>
        /// The farthest a procedural part reaches from its own origin, in metres, for the spawn check's
        /// box. False for any other part and when the saved sizes do not read.
        /// </summary>
        internal static bool TryReadReach(ConfigNode partNode, out float reach)
        {
            reach = 0f;
            switch (KindOf(partNode))
            {
                case ProceduralPartKind.ProceduralPart:
                    reach = TankReach(partNode);
                    break;
                case ProceduralPartKind.FairingBase:
                    reach = Number(GhostPartScale.FindModule(partNode, FairingBaseModuleName), "baseSize") / 2f;
                    break;
                case ProceduralPartKind.FairingSide:
                    ConfigNode side = GhostPartScale.FindModule(partNode, FairingSideModuleName);
                    float radius = Number(side, "maxRad");
                    float inline = Number(side, "inlineHeight");
                    // The shell stands on its base's edge: an interstage ends at inlineHeight, any other in a nose.
                    reach = Math.Max(2f * radius,
                        inline > 0f ? inline : Number(side, "cylEnd") + radius * Number(side, "noseHeightRatio"));
                    break;
                case ProceduralPartKind.Wing:
                    ConfigNode wing = GhostPartScale.FindModule(partNode, WingModuleName);
                    reach = Math.Max(Number(wing, "sharedBaseLength"),
                        Math.Max(Number(wing, "sharedBaseWidthRoot") / 2f,
                            Number(wing, "sharedBaseWidthTip") / 2f + Math.Abs(Number(wing, "sharedBaseOffsetTip"))));
                    break;
            }
            return reach > 0f && !float.IsInfinity(reach);
        }

        // The chosen shape is the one module of ProceduralPart.InitializeShapes that stays enabled; the
        // others are saved with their own last sizes. Centred on the part origin.
        private static float TankReach(ConfigNode partNode)
        {
            float reach = 0f;
            foreach (ConfigNode m in partNode.GetNodes("MODULE"))
            {
                string name = m.GetValue("name");
                if (name == null || !name.StartsWith(ShapeModulePrefix, StringComparison.Ordinal)
                    || !string.Equals(m.GetValue("isEnabled"), "True", StringComparison.OrdinalIgnoreCase))
                    continue;
                foreach (ConfigNode.Value v in m.values)
                    if (v.name == "length" || v.name.EndsWith("iameter", StringComparison.Ordinal))
                        reach = Math.Max(reach, Number(m, v.name) / 2f);
            }
            return reach;
        }

        private static float Number(ConfigNode module, string key)
            => float.TryParse(module?.GetValue(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
                && !float.IsNaN(v) ? v : 0f;
    }
}
