using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Parsek
{
    /// <summary>
    /// The gameplay values one part has in this install, as <see cref="GameplayFingerprint.Read"/>
    /// found them: <c>key=value</c> lines of the part itself, of each module and of each variant.
    /// </summary>
    internal sealed class GameplayValues
    {
        /// <summary>A module or a variant: its name and its lines, none for a module of which only the presence counts.</summary>
        internal sealed class ValueGroup
        {
            internal readonly string Name;
            internal readonly List<string> Lines = new List<string>();

            internal ValueGroup(string name)
            {
                Name = name;
            }

            /// <summary>The name, and behind a slash the hash of the lines when there are any.</summary>
            internal string Entry => Lines.Count == 0 ? Name : Name + "/" + Hash;

            internal string Hash => HashOf(Lines);

            /// <summary>The first 16 hex digits of the lines' SHA-256.</summary>
            internal static string HashOf(IEnumerable<string> lines)
            {
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", lines)));
                    return string.Concat(hash.Take(8).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
                }
            }
        }

        internal readonly List<string> Part = new List<string>();
        /// <summary>In the part's order, one per <c>MODULE</c>, those of <see cref="GameplayFingerprint.NotCounted"/> left out.</summary>
        internal readonly List<ValueGroup> Modules = new List<ValueGroup>();
        /// <summary>Only the variants that change a value.</summary>
        internal readonly List<ValueGroup> Variants = new List<ValueGroup>();

        internal string Hash => ValueGroup.HashOf(Part);
    }

    /// <summary>
    /// The fixed list of values that change how a part flies (design 7.2), read from a part's config
    /// as ModuleManager left it, and their hash. What is not on the list is never read: looks, texts,
    /// attach points. The list is frozen with the first content table: a
    /// key added later would make every older table read as changed.
    /// </summary>
    internal static class GameplayFingerprint
    {
        // Angular drag, the drag model and the size a drag cube is measured at, beside the two limits.
        private static readonly string[] PartKeys =
        {
            "mass", "CrewCapacity", "maxTemp", "skinMaxTemp", "crashTolerance",
            "dragModelType", "maximum_drag", "minimum_drag", "angularDrag", "rescaleFactor",
        };

        private sealed class ModuleKeys
        {
            internal string[] Values = new string[0];
            internal string[] Curves = new string[0];
            /// <summary>Nodes that name a resource and how much of it: rates, or a mixture's shares.</summary>
            internal string[] Resources = new string[0];
        }

        private static readonly string[] RateNodes = { "INPUT_RESOURCE", "OUTPUT_RESOURCE", "REQUIRED_RESOURCE", "RESOURCE" };
        private static readonly string[] PropellantNodes = { "PROPELLANT" };

        // An engine with two modes is two of these modules, so each mode has its own lines.
        private static readonly ModuleKeys Engine = new ModuleKeys
        {
            Values = new[]
            {
                "minThrust", "maxThrust", "useAtmCurve", "useVelCurve", "useAtmCurveIsp", "useVelCurveIsp",
                "useThrustCurve", "useThrottleIspCurve",
            },
            Curves = new[]
            {
                "atmosphereCurve", "atmCurve", "velCurve", "atmCurveIsp", "velCurveIsp", "thrustCurve",
                "throttleIspCurve", "throttleIspCurveAtmStrength",
            },
            Resources = PropellantNodes,
        };

        private static readonly ModuleKeys Thruster = new ModuleKeys
        {
            Values = new[] { "thrusterPower", "useThrustCurve" },
            Curves = new[] { "atmosphereCurve", "thrustCurve" },
            // One that names none by a node gets a node from stock as the part loads (decompiled ModuleRCS.OnLoad).
            Resources = PropellantNodes,
        };

        private static readonly ModuleKeys Rates = new ModuleKeys { Resources = RateNodes };
        private static readonly ModuleKeys Drill = new ModuleKeys { Values = new[] { "Efficiency", "PowerConsumption" }, Resources = RateNodes };

        // Stock's own modules; a mod's subclass has another name and reads as another module.
        private static readonly Dictionary<string, ModuleKeys> ByModule = new Dictionary<string, ModuleKeys>(StringComparer.Ordinal)
        {
            { "ModuleEngines", Engine },
            { "ModuleEnginesFX", Engine },
            { "ModuleRCS", Thruster },
            { "ModuleRCSFX", Thruster },
            { "ModuleGimbal", new ModuleKeys { Values = new[] { "gimbalRange", "gimbalRangeXP", "gimbalRangeXN", "gimbalRangeYP", "gimbalRangeYN" } } },
            { "ModuleReactionWheel", new ModuleKeys { Values = new[] { "PitchTorque", "YawTorque", "RollTorque" } } },
            { "ModuleDataTransmitter", new ModuleKeys { Values = new[] { "antennaType", "antennaPower" } } },
            { "ModuleGenerator", Rates },
            { "ModuleAlternator", Rates },
            { "ModuleDeployableSolarPanel", new ModuleKeys { Values = new[] { "chargeRate", "efficiencyMult" }, Curves = new[] { "powerCurve" }, Resources = RateNodes } },
            { "ModuleResourceConverter", Rates },
            { "ModuleResourceHarvester", Drill },
            { "ModuleAsteroidDrill", Drill },
            { "ModuleCometDrill", Drill },
            {
                "ModuleScienceConverter", new ModuleKeys
                {
                    Values = new[]
                    {
                        "scientistBonus", "researchTime", "scienceMultiplier", "scienceCap", "dataProcessingMultiplier",
                        "powerRequirement",
                    },
                }
            },
        };

        /// <summary>
        /// Stock modules that change nothing about how a part flies: looks, lights, editor help, contract
        /// tests. A visual mod removes and replaces them, so they are no part of a module list.
        /// Variants are read on their own.
        /// </summary>
        internal static readonly string[] NotCounted =
        {
            "FXModuleAnimateRCS", "FXModuleAnimateThrottle", "FXModuleConstrainPosition", "FXModuleLookAtConstraint",
            "FXModuleThrottleEffects", "FlagDecal", "FlagDecalBackground", "ModuleAnimateHeat", "ModuleColorChanger",
            "ModuleEffectTest", "ModuleHeatEffects", "ModuleLight", "ModuleMirrorPlacement", "ModuleOverheatDisplay",
            "ModulePartVariants", "ModuleSeeThroughObject", "ModuleStatusLight", "ModuleSurfaceFX", "ModuleTestSubject",
            "ModuleTripLogger", "PartModuleFXSetter",
        };

        /// <param name="cost">
        /// <c>AvailablePart.cost</c>: stock's loader takes the value out of the config
        /// (decompiled <c>PartLoader.ParsePart</c>, <c>LoadObjectFromConfig(..., removeAfterUse: true)</c>).
        /// </param>
        internal static GameplayValues Read(ConfigNode partConfig, float cost)
        {
            var values = new GameplayValues();
            values.Part.Add("cost=" + ((double)cost).ToString("R", CultureInfo.InvariantCulture));
            AddValues(values.Part, partConfig, PartKeys);
            foreach (ConfigNode resource in partConfig.GetNodes("RESOURCE").OrderBy(r => r.GetValue("name") ?? "", StringComparer.Ordinal))
                values.Part.Add("RESOURCE." + Clean(resource.GetValue("name")) + "=" + Normalize(resource.GetValue("maxAmount") ?? ""));
            foreach (ConfigNode cube in partConfig.GetNodes("DRAG_CUBE"))
            {
                foreach (ConfigNode.Value value in cube.values)
                    values.Part.Add("DRAG_CUBE." + Clean(value.name) + "=" + Normalize(value.value));
            }

            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
            {
                string name = Clean(module.GetValue("name"));
                if (name == "ModulePartVariants")
                    AddVariants(values.Variants, module.GetNodes("VARIANT"), "", "mass", "cost");
                else if (name == "ModuleB9PartSwitch")
                    AddVariants(values.Variants, module.GetNodes("SUBTYPE"), Clean(module.GetValue("moduleID")) + ":",
                        "addedMass", "addedCost", "tankType", "volumeMultiplier", "volumeAdded");
                if (name.Length > 0 && Array.IndexOf(NotCounted, name) < 0)
                    values.Modules.Add(ReadModule(name, module));
            }
            return values;
        }

        private static GameplayValues.ValueGroup ReadModule(string name, ConfigNode module)
        {
            var group = new GameplayValues.ValueGroup(name);
            ModuleKeys keys;
            if (!ByModule.TryGetValue(name, out keys))
                return group;
            AddValues(group.Lines, module, keys.Values);
            foreach (string curve in keys.Curves)
            {
                // Each node of the name replaces the curve (decompiled FloatCurve.Load), so the last one holds.
                ConfigNode node = module.GetNodes(curve).LastOrDefault();
                if (node != null)
                    group.Lines.Add(curve + "=" + string.Join(";", node.GetValues("key").Select(Normalize)));
            }
            foreach (string kind in keys.Resources)
            {
                group.Lines.AddRange(module.GetNodes(kind).Select(r => kind + "." + Clean(r.GetValue("name") ?? r.GetValue("ResourceName"))
                    + "=" + Normalize(r.GetValue("rate") ?? r.GetValue("Ratio") ?? r.GetValue("ratio") ?? r.GetValue("amount") ?? ""))
                    .OrderBy(l => l, StringComparer.Ordinal));
            }
            return group;
        }

        // Each value is a change to the part's own, so a zero says nothing.
        private static void AddVariants(List<GameplayValues.ValueGroup> into, ConfigNode[] variants, string prefix, params string[] keys)
        {
            foreach (ConfigNode variant in variants)
            {
                var group = new GameplayValues.ValueGroup(prefix + Clean(variant.GetValue("name")));
                foreach (string key in keys)
                {
                    string value = Normalize(variant.GetValue(key) ?? "0");
                    if (value != "0")
                        group.Lines.Add(key + "=" + value);
                }
                if (group.Lines.Count > 0)
                    into.Add(group);
            }
        }

        private static void AddValues(List<string> lines, ConfigNode node, string[] keys)
        {
            foreach (string key in keys)
            {
                // Stock sets a field once per line it finds, so of two lines the last one holds. (What it
                // asks for by name, as in a resource or a variant, is the first.)
                string value = node.GetValues(key).LastOrDefault();
                if (value != null)
                    lines.Add(key + "=" + Normalize(value));
            }
        }

        /// <summary>One spelling per value: the numbers and yes/no words in it as .NET writes them, one blank between two.</summary>
        internal static string Normalize(string value)
        {
            string[] tokens = value.Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < tokens.Length; i++)
            {
                double number;
                bool yes;
                if (double.TryParse(tokens[i], NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                    tokens[i] = number == 0 ? "0" : number.ToString("R", CultureInfo.InvariantCulture);
                else if (bool.TryParse(tokens[i], out yes))
                    tokens[i] = yes ? "True" : "False";
                else
                    tokens[i] = Clean(tokens[i]);
            }
            return string.Join(" ", tokens);
        }

        /// <summary>A name as a table line can hold it: no <c>|</c>, <c>,</c> or <c>/</c>, no brace.</summary>
        internal static string Clean(string name)
        {
            return RaceCfgText.CleanValue(name ?? "").Replace('|', '_').Replace(',', '_');
        }
    }
}
