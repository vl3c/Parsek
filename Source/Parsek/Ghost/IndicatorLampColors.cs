using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>One lamp of the IndicatorLights mod: the renderers a ModuleControllableEmissive
    /// colours, by the name it looks for, and the colour they hold.</summary>
    internal struct IndicatorLamp
    {
        internal string targetName;
        /// <summary>The renderers of that name it takes, in model order; null for all.</summary>
        internal HashSet<int> indices;
        internal string shaderProperty;
        internal Color color;
    }

    /// <summary>
    /// The colours of the IndicatorLights mod's lamps on a ghost (decompiled 1.8.3). The lamp models
    /// carry a pure green placeholder, which the part's controller modules overwrite every frame; a
    /// ghost runs no module. A controller names its colour by a source id: a default colour
    /// (<c>$HighResource</c>), a literal (<c>#RRGGBB</c>), another controller of the part, or
    /// <c>blink</c> / <c>pulsate</c> / <c>dim</c> of one. A blinking lamp holds the colour it shows
    /// longer. What the snapshot does not hold (a dish sending, a converter running, science still to
    /// be had here) reads as the lamp at rest, and a controller unknown here as a dark lamp. Pure.
    /// </summary>
    internal sealed class IndicatorLampColors
    {
        internal const string EmissiveModule = "ModuleControllableEmissive";
        private const int MaxDepth = 12;

        private readonly ConfigNode[] modules;
        private readonly ConfigNode partNode;
        private readonly Func<string, string> traitOfKerbal;

        private IndicatorLampColors(ConfigNode[] modules, ConfigNode partNode, Func<string, string> traitOfKerbal)
        {
            this.modules = modules;
            this.partNode = partNode;
            this.traitOfKerbal = traitOfKerbal;
        }

        /// <summary>The lamps of a part with the colours of its snapshot; null for a part with none.</summary>
        internal static List<IndicatorLamp> Read(
            ConfigNode partConfig, ConfigNode partNode, Func<string, string> traitOfKerbal)
        {
            ConfigNode[] modules = partConfig?.GetNodes("MODULE");
            IndicatorLampColors colors = null;
            List<IndicatorLamp> lamps = null;
            for (int m = 0; modules != null && m < modules.Length; m++)
            {
                if (modules[m].GetValue("name") != EmissiveModule) continue;
                string target = modules[m].GetValue("target");
                if (string.IsNullOrEmpty(target)) continue;
                if (lamps == null)
                {
                    lamps = new List<IndicatorLamp>();
                    colors = new IndicatorLampColors(modules, partNode, traitOfKerbal);
                }
                lamps.Add(new IndicatorLamp
                {
                    targetName = SplitTarget(target, out HashSet<int> indices),
                    indices = indices,
                    shaderProperty = ShaderProperty(modules[m].GetValue("renderType")),
                    color = colors.ColorOfEmissive(modules[m].GetValue("emissiveName")),
                });
            }
            return lamps;
        }

        /// <summary>A target may end in the indices of the renderers it takes: <c>name:0,4</c>.</summary>
        internal static string SplitTarget(string target, out HashSet<int> indices)
        {
            indices = null;
            int colon = target.LastIndexOf(':');
            if (colon <= 0 || colon == target.Length - 1) return target;
            var found = new HashSet<int>();
            foreach (string part in target.Substring(colon + 1).Split(','))
            {
                if (part.Length == 0) continue;
                if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return target;
                found.Add(index);
            }
            if (found.Count > 0) indices = found;
            return target.Substring(0, colon);
        }

        private static string ShaderProperty(string renderType)
        {
            switch (renderType)
            {
                case "tint": return "_TintColor";
                case "main": return "_Color";
                default: return "_EmissiveColor";
            }
        }

        // The controllers of one lamp write in module order, so the last with a colour is seen.
        private Color ColorOfEmissive(string emissiveName)
        {
            Color color = Color.black;
            for (int m = 0; m < modules.Length; m++)
                if (!string.IsNullOrEmpty(emissiveName)
                    && modules[m].GetValue("name") != EmissiveModule
                    && modules[m].GetValue("emissiveName") == emissiveName
                    && TryController(m, 0, out Color written))
                    color = written;
            // Opaque whatever a dimmed colour's alpha came to.
            color.a = 1f;
            return color;
        }

        private Color Source(string id, string fallback, int depth)
        {
            string source = string.IsNullOrEmpty(id) ? fallback : id;
            return TrySource(source, depth + 1, out Color color) ? color : Color.black;
        }

        private bool TrySource(string id, int depth, out Color color)
        {
            color = Color.black;
            id = id?.Trim();
            if (string.IsNullOrEmpty(id) || depth > MaxDepth) return false;
            if (id[0] == '$') return DefaultColors.TryGetValue(id.Substring(1), out color);
            if (id[0] == '#') return TryLiteral(id, out color);
            if (TrySplitCall(id, out string name, out List<string> args))
                return TryCall(name, args, depth, out color);
            for (int m = 0; m < modules.Length; m++)
            {
                string own = modules[m].GetValue("controllerName");
                if ((string.IsNullOrEmpty(own) ? modules[m].GetValue("name") : own) == id)
                    return TryController(m, depth, out color);
            }
            return false;
        }

        private bool TryCall(string name, List<string> args, int depth, out Color color)
        {
            color = Color.black;
            switch (name)
            {
                case "dim":
                case "brightness":
                    if (args.Count < 2 || !TrySource(args[0], depth + 1, out color)) return false;
                    color *= Number(args[1], 1f);
                    return true;
                case "pulsate":
                    if (args.Count < 3 || !TrySource(args[0], depth + 1, out color)) return false;
                    float first = Number(args[2], 1f);
                    float second = args.Count > 3 ? Number(args[3], 1f) : 1f;
                    color *= (first + second) / 2f;
                    return true;
                case "blink":
                    if (args.Count < 4) return false;
                    bool mostlyOn = Number(args[1], 0f)
                        >= Number(args[3], 0f);
                    return TrySource(args[mostlyOn ? 0 : 2], depth + 1, out color);
                default:
                    return false;
            }
        }

        // False for a controller this class does not know: it leaves the lamp to the others.
        private bool TryController(int moduleIndex, int depth, out Color color)
        {
            color = Color.black;
            if (depth > MaxDepth) return false;
            ConfigNode module = modules[moduleIndex];
            switch (module.GetValue("name"))
            {
                case "ModuleResourceLevelIndicator":
                    color = ResourceLevel(module, depth);
                    return true;
                case "ModuleResourceEnabledIndicator":
                    color = Flag(ResourceNode(module)?.GetValue("flowState"), true)
                        ? Source(module.GetValue("enabledColor"), "$ToggleLED", depth)
                        : Source(module.GetValue("disabledColor"), "blink($ToggleLED,900,$Off,300)", depth);
                    return true;
                case "ModuleReactionWheelIndicator":
                    color = ReactionWheel(module, depth);
                    return true;
                case "ModuleDockingCrossfeedIndicator":
                    color = Flag(StockValue("ModuleDockingNode", "crossfeed"), true)
                        ? Source(module.GetValue("crossfeedOnSource"), "$DockingCrossfeedOn", depth)
                        : Source(module.GetValue("crossfeedOffSource"), "$DockingCrossfeedOff", depth);
                    return true;
                case "ModuleDockingStateIndicator":
                    string port = StockValue("ModuleDockingNode", "state") ?? "";
                    string field = port.StartsWith("Acquire", StringComparison.Ordinal) ? "acquireColor"
                        : port.StartsWith("Disengage", StringComparison.Ordinal) ? "disengageColor" : "readyColor";
                    color = Source(module.GetValue(field), "$Off", depth);
                    return true;
                case "ModuleToggleLED":
                    color = Flag(Saved(moduleIndex, "status"), false)
                        ? Source(module.GetValue("activeColor"), "$ToggleLED", depth)
                        : Source(module.GetValue("inactiveColor"), "$Off", depth);
                    return true;
                case "ModuleCustomColoredEmissive":
                    color = Source(Saved(moduleIndex, "color"), "$Off", depth);
                    return true;
                case "ModuleCustomBlink":
                    color = CustomBlinkOn(moduleIndex)
                        ? Source(module.GetValue("onColor"), "$Off", depth)
                        : Source(module.GetValue("offColor"), "$Off", depth);
                    return true;
                case "ModuleScienceDataIndicator":
                    color = HoldsScience("ModuleScienceExperiment", module.GetValue("experimentID"))
                        ? Source(module.GetValue("dataColor"), "$CrewScientist", depth)
                        : Source(module.GetValue("emptyColor"), "$Off", depth);
                    return true;
                case "ModuleScienceContainerIndicator":
                    color = HoldsScience("ModuleScienceContainer", null)
                        ? Source(module.GetValue("dataColor"), "$CrewScientist", depth)
                        : Source(module.GetValue("emptyColor"), "$Off", depth);
                    return true;
                case "ModuleScienceAvailabilityIndicator":
                    color = Source(module.GetValue("lowValueColor"), "$Off", depth);
                    return true;
                case "ModuleCrewIndicator":
                    color = CrewMember(moduleIndex, depth);
                    return true;
                case "ModuleDataTransmitterIndicator":
                    color = Source(module.GetValue("inactiveColor"), "$Off", depth);
                    return true;
                default:
                    return false;
            }
        }

        private Color ResourceLevel(ConfigNode module, int depth)
        {
            ConfigNode resource = ResourceNode(module);
            float amount = Number(resource?.GetValue("amount"), 0f);
            float max = Number(resource?.GetValue("maxAmount"), 0f);
            if (!(amount > 0f) || !(max > 0f)) return Source(module.GetValue("emptyColor"), "$Off", depth);
            float fill = amount / max;
            if (fill > Number(module.GetValue("highThreshold"), 0.7f))
                return Source(module.GetValue("highColor"), "$HighResource", depth);
            if (fill < Number(module.GetValue("criticalThreshold"), 0.03f))
                return Source(module.GetValue("criticalColor"), "pulsate($LowResource,1200,1,0.6)", depth);
            if (fill < Number(module.GetValue("lowThreshold"), 0.3f))
                return Source(module.GetValue("lowColor"), "$LowResource", depth);
            return Source(module.GetValue("mediumColor"), "$MediumResource", depth);
        }

        // Without a name the mod takes the part's first resource.
        private ConfigNode ResourceNode(ConfigNode module)
        {
            string name = module.GetValue("resourceName");
            ConfigNode[] nodes = partNode?.GetNodes("RESOURCE");
            for (int i = 0; nodes != null && i < nodes.Length; i++)
                if (string.IsNullOrEmpty(name) || nodes[i].GetValue("name") == name) return nodes[i];
            return null;
        }

        // Half as bright with the autopilot off, which the part does not say: a coasting ship's mostly is.
        private Color ReactionWheel(ConfigNode module, int depth)
        {
            string state = StockValue("ModuleReactionWheel", "WheelState");
            if (state == "Disabled") return Color.black;
            if (state == "Broken") return Source(module.GetValue("problemColor"), "$Warning", depth) * 0.5f;
            switch (StockValue("ModuleReactionWheel", "actuatorModeCycle"))
            {
                case "1": return Source(module.GetValue("sasOnlyColor"), "$ReactionWheelSASOnly", depth) * 0.5f;
                case "2": return Source(module.GetValue("pilotOnlyColor"), "$ReactionWheelPilotOnly", depth) * 0.5f;
                default: return Source(module.GetValue("normalColor"), "$ReactionWheelNormal", depth) * 0.5f;
            }
        }

        private bool CustomBlinkOn(int moduleIndex)
            => !Flag(Saved(moduleIndex, "blinkEnabled"), false)
                || Number(Saved(moduleIndex, "onMillis"), 500f)
                    >= Number(Saved(moduleIndex, "offMillis"), 500f);

        private bool HoldsScience(string moduleName, string experimentId)
        {
            int ordinal = 0;
            for (int m = 0; m < modules.Length; m++)
            {
                if (modules[m].GetValue("name") != moduleName) continue;
                ConfigNode saved = SavedNode(moduleName, ordinal++);
                if (string.IsNullOrEmpty(experimentId) || modules[m].GetValue("experimentID") == experimentId)
                    return saved != null && saved.HasNode("ScienceData");
            }
            return false;
        }

        // Each crew indicator without a slot of its own takes the next seat.
        private Color CrewMember(int moduleIndex, int depth)
        {
            ConfigNode module = modules[moduleIndex];
            string toggle = module.GetValue("toggleName");
            for (int m = 0; !string.IsNullOrEmpty(toggle) && m < modules.Length; m++)
            {
                if (modules[m].GetValue("toggleName") != toggle) continue;
                string name = modules[m].GetValue("name");
                if (name != "ModuleCrewIndicatorToggle" && name != "ModuleIndicatorToggle") continue;
                if (!Flag(Saved(m, "status"), name == "ModuleCrewIndicatorToggle"))
                    return Color.black;
                break;
            }
            int slot = (int)Number(Saved(moduleIndex, "slot"), -1f);
            if (slot < 0) slot = OrdinalOf(moduleIndex);
            string[] crew = partNode?.GetValues("crew");
            if (crew == null || slot >= crew.Length)
                return Source(module.GetValue("emptyColor"), "$Off", depth);
            switch (traitOfKerbal?.Invoke(crew[slot]))
            {
                // Not in the roster any more.
                case null: return Color.black;
                case "Pilot": return Source(module.GetValue("pilotColor"), "$CrewPilot", depth);
                case "Engineer": return Source(module.GetValue("engineerColor"), "$CrewEngineer", depth);
                case "Scientist": return Source(module.GetValue("scientistColor"), "$CrewScientist", depth);
                case "Tourist": return Source(module.GetValue("touristColor"), "$CrewTourist", depth);
                default: return Source(module.GetValue("otherColor"), "$Unknown", depth);
            }
        }

        private int OrdinalOf(int moduleIndex)
        {
            string name = modules[moduleIndex].GetValue("name");
            int ordinal = 0;
            for (int m = 0; m < moduleIndex; m++)
                if (modules[m].GetValue("name") == name) ordinal++;
            return ordinal;
        }

        private ConfigNode SavedNode(string moduleName, int ordinal)
        {
            ConfigNode[] saved = partNode?.GetNodes("MODULE");
            for (int i = 0; saved != null && i < saved.Length; i++)
                if (saved[i].GetValue("name") == moduleName && ordinal-- == 0) return saved[i];
            return null;
        }

        // The saved value of a module of the part, else its configured one.
        private string Saved(int moduleIndex, string field)
            => SavedNode(modules[moduleIndex].GetValue("name"), OrdinalOf(moduleIndex))?.GetValue(field)
                ?? modules[moduleIndex].GetValue(field);

        private string StockValue(string moduleName, string field)
        {
            for (int m = 0; m < modules.Length; m++)
                if (modules[m].GetValue("name") == moduleName) return Saved(m, field);
            return null;
        }

        /// <summary><c>name(a, b(c, d), e)</c> into its name and top-level arguments.</summary>
        internal static bool TrySplitCall(string id, out string name, out List<string> args)
        {
            name = null;
            args = null;
            int open = id.IndexOf('(');
            if (open <= 0 || id[id.Length - 1] != ')') return false;
            name = id.Substring(0, open).Trim();
            args = new List<string>();
            int depth = 0, start = open + 1;
            for (int i = start; i < id.Length - 1; i++)
            {
                if (id[i] == '(') depth++;
                else if (id[i] == ')') depth--;
                else if (id[i] == ',' && depth == 0)
                {
                    args.Add(id.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            args.Add(id.Substring(start, id.Length - 1 - start).Trim());
            return depth == 0;
        }

        private static bool TryLiteral(string text, out Color color)
        {
            color = Color.black;
            if ((text.Length != 7 && text.Length != 9)
                || !uint.TryParse(text.Substring(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb))
                return false;
            if (text.Length == 9) rgb >>= 8;
            color = Rgb((rgb >> 16 & 255) / 255f, (rgb >> 8 & 255) / 255f, (rgb & 255) / 255f);
            return true;
        }

        // DefaultColorExtensions.DefaultValue; the player's own choice in the mod's settings is not read.
        private static readonly Dictionary<string, Color> DefaultColors =
            new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
            {
                { "Off", Rgb(0f, 0f, 0f) },
                { "ToggleLED", Rgb(0f, 1f, 0f) },
                { "HighResource", Rgb(0f, 1f, 0f) },
                { "MediumResource", Rgb(0.7f, 0.644f, 0.011f) },
                { "LowResource", Rgb(0.5f, 0f, 0f) },
                { "ReactionWheelNormal", Rgb(0f, 1f, 0f) },
                { "ReactionWheelSASOnly", Rgb(0.7f, 0.644f, 0.011f) },
                { "ReactionWheelPilotOnly", Rgb(0f, 0f, 1f) },
                { "DockingCrossfeedOn", Rgb(0f, 0.7f, 0f) },
                { "DockingCrossfeedOff", Rgb(0.6f, 0f, 0f) },
                { "CrewPilot", Rgb(0.5f, 0.32f, 0.05f) },
                { "CrewEngineer", Rgb(0.05f, 0.59f, 0.05f) },
                { "CrewScientist", Rgb(0.05f, 0.05f, 0.95f) },
                { "CrewTourist", Rgb(0.5f, 0.5f, 0.5f) },
                { "ResourceLiquidFuel", Rgb(0f, 1f, 0f) },
                { "ResourceOxidizer", Rgb(0.1f, 0.4f, 1f) },
                { "ResourceLFO", Rgb(0.05f, 0.7f, 0.5f) },
                { "ResourceMonopropellant", Rgb(0.81f, 0.684f, 0f) },
                { "HighScience", Rgb(0f, 0.85f, 0.15f) },
                { "MediumScience", Rgb(0.6f, 0.553f, 0.01f) },
                { "LowScience", Rgb(0.45f, 0f, 0f) },
                { "Warning", Rgb(1f, 0f, 0f) },
                { "Unknown", Rgb(1f, 0f, 1f) },
            };

        private static float Number(string value, float fallback)
            => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed) ? parsed : fallback;

        private static bool Flag(string value, bool fallback) => bool.TryParse(value, out bool parsed) ? parsed : fallback;

        private static Color Rgb(float r, float g, float b) => new Color(r, g, b, 1f);
    }
}
