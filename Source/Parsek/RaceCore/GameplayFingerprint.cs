using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
                return RaceHash.Proof256(Encoding.UTF8.GetBytes(string.Join("\n", lines))).Substring(0, 16);
            }
        }

        internal readonly List<string> Part = new List<string>();
        /// <summary>In the part's order, one per <c>MODULE</c>, those of <see cref="GameplayFingerprint.NotCounted"/> left out.</summary>
        internal readonly List<ValueGroup> Modules = new List<ValueGroup>();
        /// <summary>Only the variants that change a value.</summary>
        internal readonly List<ValueGroup> Variants = new List<ValueGroup>();
        /// <summary>
        /// The resources it holds, burns, makes or takes, by name. They are in no hash: what a
        /// resource itself is (its density, say) stands in the table's own lines
        /// (<see cref="RaceContentTable.ChangedResources"/>).
        /// </summary>
        internal readonly HashSet<string> Resources = new HashSet<string>(StringComparer.Ordinal);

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
        // Each is a field of stock's Part under that name (decompiled PartLoader.ApplyPartValue), but
        // dragModelType, a second key for dragModel.
        private static readonly string[] PartKeys =
        {
            "mass", "CrewCapacity", "maxTemp", "skinMaxTemp", "crashTolerance",
            // Drag and lift: beside the two limits the size a drag cube is measured at, and whether the
            // part has a body of its own at all (without one it has no drag).
            "dragModelType", "dragModel", "maximum_drag", "minimum_drag", "angularDrag", "rescaleFactor",
            "PhysicsSignificance", "bodyLiftMultiplier", "bodyLiftOnlyUnattachedLift", "buoyancy",
            "CoMOffset", "CoPOffset", "CoLOffset",
            // How much heat gets in, is held and is given off: with these a heat limit is never reached.
            "thermalMassModifier", "skinThermalMassModifier", "skinMassPerArea", "heatConductivity",
            "heatConvectiveConstant", "emissiveConstant", "absorptiveConstant", "skinInternalConductionMult",
            "skinSkinConductionMult", "radiatorMax", "radiatorHeadroom",
            // What breaks it, and whether fuel flows through.
            "breakingForce", "breakingTorque", "gTolerance", "maxPressure", "fuelCrossFeed", "NoCrossFeedNodeKey",
        };

        private sealed class ModuleKeys
        {
            internal string[] Values = new string[0];
            /// <summary>
            /// Those of <see cref="Values"/> that the module's <c>OnLoad</c> asks for by name: of two lines
            /// it gets the first (<c>ConfigNode.GetValue</c>), where a <c>KSPField</c> ends as the last.
            /// </summary>
            internal string[] FirstLine = new string[0];
            internal string[] Curves = new string[0];
            /// <summary>Nodes that name a resource and how much of it: rates, or a mixture's shares.</summary>
            internal string[] Resources = new string[0];
            /// <summary>Its rates are <c>ResourceRatio</c>s, which have keys of their own, not <c>ModuleResource</c>s.</summary>
            internal bool Ratios;
            /// <summary>Nodes whose <see cref="PartStatKeys"/> change the part itself.</summary>
            internal string[] PartStats = new string[0];

            /// <summary>Its own keys and those of the module it derives from, which stock reads the same.</summary>
            internal static ModuleKeys Derived(ModuleKeys from, params string[] values)
            {
                return new ModuleKeys { Values = from.Values.Concat(values).ToArray(), Curves = from.Curves, Resources = from.Resources, Ratios = from.Ratios };
            }

            /// <summary>The values and the rates of what it uses.</summary>
            internal static ModuleKeys Using(params string[] values)
            {
                return new ModuleKeys { Values = values, Resources = RateNodes };
            }

            internal static ModuleKeys Of(params string[] values)
            {
                return new ModuleKeys { Values = values };
            }
        }

        private static readonly string[] RateNodes = { "INPUT_RESOURCE", "OUTPUT_RESOURCE", "REQUIRED_RESOURCE", "RESOURCE", "RESOURCE_PROCESS" };
        private static readonly string[] PropellantNodes = { "PROPELLANT" };
        // The keys of such a node: its resource's name, how much, and which tanks that is drawn from; of a
        // propellant also whether it weighs in the Isp or the thrust curve and what it leaves in the tanks
        // (Propellant.totalResourceAvailable). Each reader has names of its own and
        // takes the first line of a key (decompiled Propellant.Load, ModuleResource.Load, ResourceRatio.Load);
        // of a ModuleResource only the science lab uses the amount, everyone else the rate.
        private static readonly string[] PropellantKeys = { "name", "ratio", "ignoreForIsp", "ignoreForThrustCurve", "minResToLeave", "resourceFlowMode" };
        private static readonly string[] RateKeys = { "name", "rate", "resourceFlowMode" };
        private static readonly string[] ProcessKeys = { "name", "amount", "resourceFlowMode" };
        private static readonly string[] RatioKeys = { "ResourceName", "Ratio", "FlowMode" };
        // Without DumpExcess a converter stops when the tanks for what it makes are full, and with it goes on. Stock
        // asks it of the outputs only (decompiled ResourceConverter.ProcessRecipe).
        private static readonly string[] MadeRatioKeys = RatioKeys.Concat(new[] { "DumpExcess" }).ToArray();
        // The values above and below that are a resource's name.
        private static readonly string[] ResourceNameKeys = { "ablativeResource", "outputResource", "resourceName", "ResourceName", "propellantResourceName" };

        // What a PartStats node may set of the part's own list (decompiled PartStatsUpgradeModule.OnLoad).
        private static readonly string[] PartStatKeys = PartKeys.Concat(new[] { "cost", "massAdd", "costAdd" }).ToArray();

        // How an upgrade joins the ones before it, and the node that unlocks one no PARTUPGRADE names
        // (decompiled PartModule.FindUpgrades, ApplyUpgradeNode, PartUpgradeHandler.LinkUpgrades).
        private static readonly string[] UpgradeKeys = { "ExclusiveWith__", "IsExclusiveUpgrade__", "IsAdditiveUpgrade__", "techRequired__" };

        // An engine with two modes is two of these modules, so each mode has its own lines.
        private static readonly ModuleKeys Engine = new ModuleKeys
        {
            Values = new[]
            {
                "minThrust", "maxThrust", "useAtmCurve", "useVelCurve", "useAtmCurveIsp", "useVelCurveIsp",
                "useThrustCurve", "useThrottleIspCurve", "atmChangeFlow", "flowMultCap", "flowMultCapSharpness",
                "multFlow", "multIsp", "heatProduction", "CLAMP", "flameoutBar", "disableUnderwater",
                // Whether a solid booster can be throttled, put out and lit again.
                "throttleLocked", "allowShutdown", "allowRestart",
            },
            // No KSPFields (decompiled ModuleEngines.OnLoad).
            FirstLine = new[] { "minThrust", "maxThrust" },
            Curves = new[]
            {
                "atmosphereCurve", "atmCurve", "velCurve", "atmCurveIsp", "velCurveIsp", "thrustCurve",
                "throttleIspCurve", "throttleIspCurveAtmStrength",
            },
            Resources = PropellantNodes,
        };

        private static readonly ModuleKeys Thruster = new ModuleKeys
        {
            Values = new[] { "thrusterPower", "useThrustCurve", "requiresFuel" },
            Curves = new[] { "atmosphereCurve", "thrustCurve" },
            // One that names none by a node gets a node from stock as the part loads (decompiled ModuleRCS.OnLoad).
            Resources = PropellantNodes,
        };

        private static readonly ModuleKeys Wing = new ModuleKeys
        {
            Values = new[]
            {
                "deflectionLiftCoeff", "liftingSurfaceCurve", "useInternalDragModel", "omnidirectional", "perpendicularOnly",
                "disableBodyLift", "nodeEnabled", "displaceVelocity",
            },
            // Read by stock when the curve above is "Custom".
            Curves = new[] { "liftCurve", "liftMachCurve", "dragCurve", "dragMachCurve" },
        };

        private static readonly ModuleKeys Flap = ModuleKeys.Derived(Wing, "ctrlSurfaceRange", "ctrlSurfaceArea", "actuatorSpeed",
            "useExponentialSpeed");

        // The pressure and the height it opens at are the part's own: what a player sets is in his craft.
        private static readonly ModuleKeys Chute = new ModuleKeys
        {
            Values = new[]
            {
                "stowedDrag", "semiDeployedDrag", "fullyDeployedDrag", "clampMinAirPressure", "minAirPressureToOpen",
                "deployAltitude", "semiDeploymentSpeed", "deploymentSpeed", "deploymentCurve", "autoCutSpeed",
                "shieldedCanDeploy", "chuteMaxTemp", "chuteThermalMassPerArea", "chuteEmissivity", "machHeatMultBase",
                "machHeatMultScalar", "machHeatMultPow", "machHeatDensityFadeoutMult",
            },
        };

        private static readonly ModuleKeys Decoupler = ModuleKeys.Of("ejectionForce");
        private static readonly ModuleKeys Rates = ModuleKeys.Using();

        // What stock's BaseConverter multiplies the rates with; a drill is one too.
        private static readonly ModuleKeys Converter = new ModuleKeys
        {
            Values = new[]
            {
                "ConvertByMass", "EfficiencyBonus", "UseSpecialistBonus", "SpecialistBonusBase", "SpecialistEfficiencyFactor",
                "FillAmount", "TakeAmount", "GeneratesHeat",
            },
            Curves = new[] { "ThermalEfficiency", "TemperatureModifier" },
            Resources = RateNodes,
            Ratios = true,
        };

        private static readonly ModuleKeys Drill = ModuleKeys.Derived(Converter, "Efficiency", "PowerConsumption", "ResourceName",
            "HarvesterType", "HarvestThreshold");

        private static readonly ModuleKeys Servo = ModuleKeys.Using("maxMotorOutput", "efficiency", "baseResourceConsumptionRate",
            "servoMass", "motorizedMassPerKN", "traverseVelocityLimits");

        private static readonly ModuleKeys Wheel = new ModuleKeys
        {
            Values = new[] { "wheelSpeedMax", "driveResponse", "idleDrain" },
            Curves = new[] { "torqueCurve" },
            Resources = RateNodes,
        };

        /// <summary>
        /// Stock's effects-driven subclass of a module is that module: it overrides only how the flame and
        /// the sound are played (decompiled <c>ModuleEnginesFX</c>, <c>ModuleRCSFX</c>), and a visual
        /// mod may rename the one to the other, because only the second plays an <c>EFFECTS</c> flame.
        /// </summary>
        private static string KindOf(string module)
        {
            return module == "ModuleEnginesFX" ? "ModuleEngines" : module == "ModuleRCSFX" ? "ModuleRCS" : module;
        }

        // Stock's own modules; a mod's subclass has another name and reads as another module.
        private static readonly Dictionary<string, ModuleKeys> ByModule = new Dictionary<string, ModuleKeys>(StringComparer.Ordinal)
        {
            { "ModuleEngines", Engine },
            { "ModuleRCS", Thruster },
            { "ModuleGimbal", new ModuleKeys { Values = new[]
                {
                    "gimbalRange", "gimbalRangeXP", "gimbalRangeXN", "gimbalRangeYP", "gimbalRangeYN", "useGimbalResponseSpeed",
                    "gimbalResponseSpeed",
                } } },
            { "ModuleReactionWheel", ModuleKeys.Using("PitchTorque", "YawTorque", "RollTorque") },
            { "ModuleCommand", ModuleKeys.Using("minimumCrew", "requiresPilot", "remoteControl", "requiresTelemetry") },
            { "ModuleProbeControlPoint", ModuleKeys.Of("minimumCrew", "multiHop") },
            // One that stands alone holds the attitude only while its rates are met (decompiled ModuleSAS.FixedUpdate).
            // With RequireCrew it steers only while the command module is fully in control (ModuleSAS.GetValue).
            { "ModuleSAS", ModuleKeys.Using("SASServiceLevel", "standalone", "RequireCrew") },
            {
                "ModuleDataTransmitter", new ModuleKeys
                {
                    Values = new[] { "antennaType", "antennaPower", "antennaCombinable", "antennaCombinableExponent" },
                    Curves = new[] { "rangeCurve", "scienceCurve" },
                }
            },
            { "ModuleLiftingSurface", Wing },
            { "ModuleControlSurface", Flap },
            { "ModuleAeroSurface", ModuleKeys.Derived(Flap, "uncasedTemp", "casedTemp") },
            { "ModuleParachute", Chute },
            { "ModuleEvaChute", Chute },
            { "ModuleDecouple", Decoupler },
            { "ModuleAnchoredDecoupler", Decoupler },
            {
                "ModuleAblator", new ModuleKeys
                {
                    Values = new[]
                    {
                        "ablativeResource", "lossExp", "lossConst", "pyrolysisLossFactor", "ablationTempThresh",
                        "reentryConductivity", "useNode", "nodeName", "outputResource", "outputMult",
                    },
                }
            },
            { "PartStatsUpgradeModule", new ModuleKeys { PartStats = new[] { "PartStats" } } },
            { "ModuleGenerator", Rates },
            { "ModuleAlternator", Rates },
            {
                "ModuleDeployableSolarPanel", new ModuleKeys
                {
                    // "type" is a second key for panelType and "sunTracking" one for isTracking; each wins over the
                    // field (its OnLoad, and ModuleDeployablePart's).
                    Values = new[]
                    {
                        "chargeRate", "efficiencyMult", "resourceName", "useCurve", "type", "panelType", "sunTracking", "isTracking",
                        "isBreakable", "windResistance",
                    },
                    FirstLine = new[] { "type", "sunTracking" },
                    Curves = new[] { "powerCurve", "temperatureEfficCurve", "timeEfficCurve" },
                    Resources = RateNodes,
                }
            },
            {
                "ModuleResourceIntake", new ModuleKeys
                {
                    Values = new[]
                    {
                        "resourceName", "area", "intakeSpeed", "unitScalar", "kPaThreshold", "checkForOxygen", "disableUnderwater",
                        "underwaterOnly",
                    },
                    Curves = new[] { "machCurve" },
                }
            },
            { "ModuleActiveRadiator", ModuleKeys.Using("maxEnergyTransfer", "overcoolFactor", "energyTransferScale", "isCoreRadiator", "parentCoolingOnly") },
            { "ModuleDragModifier", ModuleKeys.Of("dragCubeName", "dragModifier") },
            { "ModuleDragAreaModifier", ModuleKeys.Of("dragCubeName", "areaModifier") },
            { "ModuleProceduralFairing", ModuleKeys.Of("UnitAreaMass", "UnitAreaCost", "baseRadius", "maxRadius") },
            // A shroud that takes its mass off the part when it goes.
            { "ModuleJettison", ModuleKeys.Of("modifyJettisonedMass", "useCalculatedMass", "jettisonedObjectMass") },
            { "ModuleInventoryPart", ModuleKeys.Of("InventorySlots", "packedVolumeLimit", "massLimit") },
            { "ModuleCargoPart", ModuleKeys.Of("packedVolume", "stackableQuantity") },
            {
                "ModuleRoboticServoRotor", ModuleKeys.Derived(Servo, "maxTorque", "brakeTorque", "rotorSpoolTime", "LFPerkN", "OxidizerPerkN")
            },
            { "ModuleRoboticServoHinge", Servo },
            { "ModuleRoboticServoPiston", Servo },
            { "ModuleRoboticRotationServo", Servo },
            { "ModuleWheelMotor", Wheel },
            { "ModuleWheelMotorSteering", Wheel },
            { "KerbalEVA", ModuleKeys.Of("linPower", "rotPower", "PropellantConsumption", "propellantResourceName", "propellantResourceDefaultAmount", "massMultiplier") },
            // How much of its science a transmitter gets home, what share of the subject's cap it can reach
            // (decompiled ResearchAndDevelopment.GetScienceValue), and how often it can be run.
            { "ModuleScienceExperiment", ModuleKeys.Of("experimentID", "xmitDataScalar", "scienceValueRatio", "rerunnable", "dataIsCollectable") },
            { "ModuleScienceLab", ModuleKeys.Using("crewsRequired", "SurfaceBonus", "ContextBonus", "homeworldMultiplier", "dataStorage") },
            { "ModuleResourceConverter", Converter },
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
            // Two lines of this one both count: the model takes the size of the first, the part's field, which
            // sizes a fairing's shell, is the last (decompiled PartLoader.ParsePart, CompileModel, ApplyPartValue).
            if (partConfig.GetValues("rescaleFactor").Length > 1)
                values.Part.Add("rescaleFactor.model=" + Normalize(partConfig.GetValue("rescaleFactor")));
            AddValues(values.Part, partConfig, PartKeys, "");
            foreach (ConfigNode resource in partConfig.GetNodes("RESOURCE").OrderBy(r => r.GetValue("name") ?? "", StringComparer.Ordinal))
            {
                string name = Clean(resource.GetValue("name"));
                values.Part.Add("RESOURCE." + name + "=" + Normalize(resource.GetValue("maxAmount") ?? ""));
                values.Resources.Add(name);
            }
            foreach (ConfigNode cube in partConfig.GetNodes("DRAG_CUBE"))
            {
                foreach (ConfigNode.Value value in cube.values)
                    values.Part.Add("DRAG_CUBE." + Clean(value.name) + "=" + Normalize(value.value));
            }

            foreach (ConfigNode module in partConfig.GetNodes("MODULE"))
            {
                string name = KindOf(Clean(module.GetValue("name")));
                if (name == "ModulePartVariants")
                {
                    // The part as it comes is a variant too, unless baseVariant names another; stock gives
                    // it a translated name when it has none (decompiled ModulePartVariants.OnLoad).
                    if (!module.HasValue("baseVariant"))
                        AddVariant(values.Variants, Clean(module.GetValue("baseName") ?? "base"), module, "baseMass", "baseCost");
                    AddVariants(values.Variants, module.GetNodes("VARIANT"), "", "mass", "cost");
                }
                else if (name == "ModuleB9PartSwitch")
                    AddVariants(values.Variants, module.GetNodes("SUBTYPE"), Clean(module.GetValue("moduleID")) + ":",
                        "addedMass", "addedCost", "tankType", "volumeMultiplier", "volumeAdded", "maxTemp", "skinMaxTemp", "crashTolerance");
                if (name.Length > 0 && Array.IndexOf(NotCounted, name) < 0)
                    values.Modules.Add(ReadModule(name, module, values.Resources));
            }
            return values;
        }

        private static GameplayValues.ValueGroup ReadModule(string name, ConfigNode module, HashSet<string> resources)
        {
            var group = new GameplayValues.ValueGroup(name);
            ModuleKeys keys;
            if (!ByModule.TryGetValue(name, out keys))
                return group;
            AddModuleValues(group.Lines, "", module, keys, resources);
            AddUpgrades(group.Lines, module, keys, resources);
            return group;
        }

        /// <param name="prefix">Of an upgrade's lines, its name; empty for the module's own.</param>
        private static void AddModuleValues(List<string> lines, string prefix, ConfigNode node, ModuleKeys keys, HashSet<string> resources)
        {
            AddValues(lines, node, keys.Values, prefix, keys.FirstLine);
            foreach (string key in keys.Values.Where(k => Array.IndexOf(ResourceNameKeys, k) >= 0 && node.HasValue(k)))
                resources.Add(Clean(node.GetValues(key).Last()));
            foreach (string curve in keys.Curves)
            {
                // Each node of the name replaces the curve (decompiled FloatCurve.Load), so the last one holds.
                ConfigNode last = node.GetNodes(curve).LastOrDefault();
                if (last != null)
                    lines.Add(prefix + curve + "=" + string.Join(";", last.GetValues("key").Select(Normalize)));
            }
            foreach (string kind in keys.Resources)
            {
                string[] of = kind == "PROPELLANT" ? PropellantKeys : keys.Ratios ? kind == "OUTPUT_RESOURCE" ? MadeRatioKeys : RatioKeys
                    : kind == "RESOURCE_PROCESS" ? ProcessKeys : RateKeys;
                // Stock passes over one that names no resource.
                ConfigNode[] named = node.GetNodes(kind).Where(r => !string.IsNullOrEmpty(r.GetValue(of[0]))).ToArray();
                resources.UnionWith(named.Select(r => Clean(r.GetValue(of[0]))));
                lines.AddRange(named.SelectMany(r => ReadResource(kind, r, of)).Select(l => prefix + l).OrderBy(l => l, StringComparer.Ordinal));
            }
            foreach (ConfigNode stats in keys.PartStats.SelectMany(node.GetNodes))
            {
                // In the part's order: a sum adds to what stands before it.
                foreach (ConfigNode.Value value in stats.values)
                {
                    if (Array.IndexOf(PartStatKeys, value.name) >= 0)
                        lines.Add(prefix + "PartStats." + value.name + "=" + Normalize(value.value));
                }
            }
        }

        /// <param name="keys">Its name's, its amount's and the others.</param>
        private static IEnumerable<string> ReadResource(string kind, ConfigNode resource, string[] keys)
        {
            string name = kind + "." + Clean(resource.GetValue(keys[0]));
            yield return name + "=" + Normalize(resource.GetValue(keys[1]) ?? "");
            foreach (string key in keys.Skip(2))
            {
                string value = resource.GetValue(key);
                if (value != null)
                    yield return name + "." + key + "=" + Normalize(value);
            }
        }

        /// <summary>
        /// An unlocked upgrade is laid over the module's own config and loaded again (decompiled
        /// <c>PartModule.ApplyUpgradeNode</c>), so in play it sets every value the module has. The
        /// children of the first <c>UPGRADES</c> count whatever they are called
        /// (<c>PartModule.LoadUpgrades</c>), and in their order.
        /// </summary>
        private static void AddUpgrades(List<string> lines, ConfigNode module, ModuleKeys keys, HashSet<string> resources)
        {
            ConfigNode upgrades = module.GetNode("UPGRADES");
            if (upgrades == null)
                return;
            AddValues(lines, module, new[] { "upgradesApply" }, "");
            foreach (ConfigNode upgrade in upgrades.nodes)
            {
                string name = "UPGRADE." + Clean(upgrade.GetValue("name__"));
                lines.Add(name);
                AddValues(lines, upgrade, UpgradeKeys, name + ".", UpgradeKeys);
                AddModuleValues(lines, name + ".", AsLaid(upgrade), keys, resources);
            }
        }

        /// <summary>
        /// The upgrade as it lies over the module: an additive or exclusive one is copied line by line,
        /// any other with stock's overwriting copy, which leaves one line of a key and one node of a
        /// name, the last (decompiled <c>PartModule.ApplyUpgradeNode</c>).
        /// </summary>
        private static ConfigNode AsLaid(ConfigNode upgrade)
        {
            if (IsTrue(upgrade.GetValue("IsExclusiveUpgrade__")) || IsTrue(upgrade.GetValue("IsAdditiveUpgrade__")))
                return upgrade;
            var laid = new ConfigNode();
            upgrade.CopyTo(laid, true);
            return laid;
        }

        private static bool IsTrue(string value)
        {
            bool yes;
            return bool.TryParse(value, out yes) && yes;
        }

        private static void AddVariants(List<GameplayValues.ValueGroup> into, ConfigNode[] variants, string prefix, params string[] keys)
        {
            foreach (ConfigNode variant in variants)
                AddVariant(into, prefix + Clean(variant.GetValue("name")), variant, keys);
        }

        // Each value is a change to the part's own, so a zero says nothing.
        private static void AddVariant(List<GameplayValues.ValueGroup> into, string name, ConfigNode variant, params string[] keys)
        {
            var group = new GameplayValues.ValueGroup(name);
            foreach (string key in keys)
            {
                string value = Normalize(variant.GetValue(key) ?? "0");
                if (value != "0")
                    group.Lines.Add(key + "=" + value);
            }
            if (group.Lines.Count > 0)
                into.Add(group);
        }

        /// <param name="firstLine">The keys stock asks for by name, so of two lines it gets the first.</param>
        private static void AddValues(List<string> lines, ConfigNode node, string[] keys, string prefix, string[] firstLine = null)
        {
            foreach (string key in keys)
            {
                // Stock sets a field once per line it finds, so of two lines the last one holds.
                string value = firstLine != null && Array.IndexOf(firstLine, key) >= 0 ? node.GetValue(key)
                    : node.GetValues(key).LastOrDefault();
                if (value != null)
                    lines.Add(prefix + key + "=" + Normalize(value));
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
