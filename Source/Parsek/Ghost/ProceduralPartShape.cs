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
        /// <summary>Decoupler Shroud: a decoupler with a shroud around the engine above it, and the mod's
        /// own decoupler, which the player sizes.</summary>
        DecouplerShroud,
        /// <summary>Sunk Works Maritime: a boat hull.</summary>
        BoatHull,
    }

    /// <summary>
    /// What a saved PART node says about a procedural part. Pure: the mods' module and field names live
    /// here, their methods in <see cref="ProceduralPartCopy"/>. Read from Procedural Parts 2.8.0,
    /// Procedural Fairings 6.8.1.0, B9-PWings-Modified 0.46.1, Decoupler Shroud 0.9.2 and Sunk Works Maritime 1.4.4
    /// (docs/dev/mod-compatibility-notes.md, "Procedural Parts", "Decoupler Shroud" and "Sunk Works Maritime"). Every shape is a function of the fields those modules save on the part, so a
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
        internal const string ShroudModuleName = "ModuleDecouplerShroud";
        internal const string DecouplerSizeModuleName = "ModuleDecouplerScaler";
        internal const string HullModuleName = "WBIModuleProceduralHull";

        /// <summary>The module of Textures Unlimited that holds a part's skin and colours.</summary>
        internal const string PaintModuleName = "KSPTextureSwitch";

        /// <summary>The object a hidden copy's shroud hangs under; the shroud row of
        /// <see cref="ModPartModuleTable"/> finds it by this. It is the mod's own name in English, by which
        /// the parity sweep pairs the shells with the real ones. The mod's name follows the game's language,
        /// so nothing may look for this one on a live part.</summary>
        internal const string ShroudObjectName = "DecouplerShroud";

        internal const string ShapeNameKey = "shapeName";
        internal const string MirroredKey = "isClone";
        internal const string LegacyTexturesKey = "forceLegacyTextures";

        // Saved beside the shape and not part of it: the wing's shadow copies of its own fields, the
        // cost, mass and staging numbers, and the hull's buoyancy and measured sizes.
        private const string WingShadowSuffix = "Cached";
        private static readonly string[] NotShapeKeys =
        {
            "name", "isEnabled", "persistentId", "stagingEnabled", "stagingToggleEnabledEditor",
            "stagingToggleEnabledFlight", "moduleCost", "moduleMass", "upgradesApplied", "mass", "aeroUIMass",
            "stockLiftCoefficient", "aeroIsLiftingSurface", "fuelSelectedTankSetup",
            "adjustedBuoyancy", "showWireframe", "generatedVolume", "generatedArea",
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
                case ShroudModuleName:
                case DecouplerSizeModuleName: return ProceduralPartKind.DecouplerShroud;
                case HullModuleName: return ProceduralPartKind.BoatHull;
                default: return ProceduralPartKind.None;
            }
        }

        /// <summary>The kind of a saved part (<see cref="KindOfModules"/>).</summary>
        internal static ProceduralPartKind KindOf(ConfigNode partNode)
        {
            ConfigNode[] modules = partNode?.GetNodes("MODULE");
            return KindOfModules(modules?.Length ?? 0, i => modules[i].GetValue("name"));
        }

        /// <summary>The kind of a part, from the first of its modules that has one. Decoupler Shroud adds its
        /// module to every decoupler, a procedural one too, so any other kind goes before it.</summary>
        internal static ProceduralPartKind KindOfModules(int count, Func<int, string> moduleName)
        {
            var found = ProceduralPartKind.None;
            for (int i = 0; i < count; i++)
            {
                ProceduralPartKind kind = KindOfModule(moduleName(i));
                if (kind == ProceduralPartKind.None) continue;
                if (kind != ProceduralPartKind.DecouplerShroud) return kind;
                found = kind;
            }
            return found;
        }

        /// <summary>
        /// Whether a saved decoupler has a shroud to draw: it is switched on, not hidden (the editor hides it
        /// while there is nothing to cover) and not thrown off. The mod throws a shroud of two or more shells
        /// a frame after the decoupler let go of the part above, so a snapshot taken in between
        /// says it is still there: fired and with nothing on its top node, it counts as thrown.
        /// </summary>
        internal static bool ShowsShroud(ConfigNode partNode)
        {
            ConfigNode shroud = GhostPartScale.FindModule(partNode, ShroudModuleName);
            if (!IsTrue(shroud, "shroudEnabled") || IsTrue(shroud, "jettisoned") || IsTrue(shroud, "invisibleShroud"))
                return false;
            if (Number(shroud, "segments") < 2f) return true;
            return !((IsTrue(GhostPartScale.FindModule(partNode, "ModuleDecouple"), "isDecoupled")
                    || IsTrue(GhostPartScale.FindModule(partNode, "USDecouple"), "isDecoupled"))
                && (VesselSnapshotOps.IsAttachNodeEmptyInSnapshot(partNode, "top")
                    || VesselSnapshotOps.IsAttachNodeEmptyInSnapshot(partNode, "InnerNode")));
        }

        /// <summary>Whether a saved part is the mod's own decoupler with a size of its own.</summary>
        internal static bool IsSizedDecoupler(ConfigNode partNode) => DecouplerDiameter(partNode) > 0f;

        private static float DecouplerDiameter(ConfigNode partNode)
            => Number(GhostPartScale.FindModule(partNode, DecouplerSizeModuleName), "diameter");

        private static bool IsTrue(ConfigNode module, string key)
            => string.Equals(module?.GetValue(key), "True", StringComparison.OrdinalIgnoreCase);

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
        /// key look the same. Null when no module of <paramref name="kind"/> is saved on the part, and for a
        /// decoupler that has neither a shroud to draw nor a size of its own. A part of another kind that
        /// has a shroud too (<see cref="ShowsShroud"/>) has it in its key, and one that Textures Unlimited
        /// paints its skins and colours, because the hidden copy wears them.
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
            bool shroud = ShowsShroud(partNode);
            for (int i = 0; i < modules.Length; i++)
            {
                string moduleName = modules[i].GetValue("name");
                if (moduleName == ShroudModuleName ? !shroud
                    : moduleName != PaintModuleName && !ShapesPart(kind, moduleName)) continue;
                any |= KindOfModule(moduleName) == kind;
                key.Append('|').Append(moduleName);
                foreach (ConfigNode.Value v in modules[i].values)
                    if (IsShapeField(v.name)) key.Append(';').Append(v.name).Append('=').Append(v.value);
            }
            // The shroud stays the player's size on a part resized with a resize mod.
            if (shroud) key.Append("|size=").Append(GhostPartScale.ResolveFactor(partNode).ToString("R", CultureInfo.InvariantCulture));
            return any ? key.ToString() : null;
        }

        /// <summary>Whether a saved Procedural Parts part draws the mod's own textures over the paint of Textures
        /// Unlimited: its "Legacy Textures" switch, which the mod takes as on for a part saved without it
        /// (<c>ProceduralPart.OnLoad</c>).</summary>
        internal static bool DrawsOverPaint(ConfigNode partNode)
        {
            ConfigNode tank = GhostPartScale.FindModule(partNode, PartModuleName);
            return tank != null && (!tank.HasValue(LegacyTexturesKey) || IsTrue(tank, LegacyTexturesKey));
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
                case ProceduralPartKind.DecouplerShroud:
                    // The shroud itself touches nothing: the mod gives it no colliders.
                    reach = DecouplerDiameter(partNode) / 2f;
                    break;
                case ProceduralPartKind.BoatHull:
                    if (TryReadHullHalfSize(partNode, out float halfWidth, out float halfLength, out float depth))
                        reach = Math.Max(halfLength, Math.Max(halfWidth, depth));
                    break;
            }
            return reach > 0f && !float.IsInfinity(reach);
        }

        /// <summary>
        /// How far a boat hull reaches from its own origin, the middle of its deck: to each side, to the bow
        /// (which leans out past the hull's length) and down to the keel. False for any other part.
        /// </summary>
        internal static bool TryReadHullHalfSize(ConfigNode partNode, out float halfWidth, out float halfLength, out float depth)
        {
            ConfigNode hull = GhostPartScale.FindModule(partNode, HullModuleName);
            depth = Number(hull, "hullDepth");
            halfLength = Number(hull, "hullLength") / 2f + Number(hull, "bowRake");
            halfWidth = Number(hull, "beam") / 2f
                + (float)Math.Tan(Number(hull, "sideFlare") * Math.PI / 180.0) * depth;
            return depth > 0f && Number(hull, "hullLength") > 0f && Number(hull, "beam") > 0f
                && !float.IsInfinity(depth + halfLength + halfWidth);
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
