using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which values of a part count, and that they hash the same on every PC (multiplayer R1-19, design 7.2).</summary>
    public class GameplayFingerprintTests
    {
        private const string Part =
            "mass = 1.5; CrewCapacity = 1; maxTemp = 2000; skinMaxTemp = 2400; crashTolerance = 7; dragModelType = default; maximum_drag = 0.2;"
            + " minimum_drag = 0.15; angularDrag = 2; rescaleFactor = 1; title = A; node_stack_top = 0, 1, 0, 0, 1, 0;"
            + " MODEL { model = a/b } EFFECTS { x { y = 1 } } RESOURCE { name = LiquidFuel; amount = 90; maxAmount = 90 }"
            + " DRAG_CUBE { cube = Default, 1.2,0.9,0.7 }"
            + " MODULE { name = ModuleEnginesFX; minThrust = 0; maxThrust = 215; useVelCurve = True; EngineType = LiquidFuel; exhaustDamage = True; atmChangeFlow = True; flowMultCap = 1.2; flowMultCapSharpness = 2; multFlow = 1; multIsp = 1.01; heatProduction = 100; allowRestart = True; allowShutdown = True; throttleLocked = False; CLAMP = 0.01; flameoutBar = 0.07; disableUnderwater = False; atmosphereCurve { key = 0 320; key = 1 270 } velCurve { key = 0 1 } PROPELLANT { name = LiquidFuel; ratio = 0.9; DrawGauge = True } PROPELLANT { name = Oxidizer; ratio = 1.1 } }"
            + " MODULE { name = ModuleEnginesFX; engineID = Second; maxThrust = 80; PROPELLANT { name = IntakeAir; ratio = 6; ignoreForIsp = True; ignoreForThrustCurve = True; resourceFlowMode = STACK_PRIORITY_SEARCH } }"
            + " MODULE { name = ModuleGimbal; gimbalRange = 4; useGimbalResponseSpeed = True; gimbalResponseSpeed = 10; xMult = 1 }"
            + " MODULE { name = ModuleGimbal; gimbalRange = 3; gimbalRangeXP = 3.1; gimbalRangeXN = 3.2; gimbalRangeYP = 3.3; gimbalRangeYN = 3.4 }"
            + " MODULE { name = ModuleRCSFX; thrusterPower = 1; requiresFuel = True; atmosphereCurve { key = 0 240 } PROPELLANT { name = MonoPropellant; ratio = 1 } }"
            + " MODULE { name = ModuleReactionWheel; PitchTorque = 5; YawTorque = 6; RollTorque = 7; RESOURCE { name = ElectricCharge; rate = 0.4 } }"
            + " MODULE { name = ModuleDataTransmitter; antennaType = DIRECT; antennaPower = 500000; antennaCombinable = True; antennaCombinableExponent = 0.7; packetSize = 2; rangeCurve { key = 0 0 0 0 } scienceCurve { key = 1 0.4 0 0 } }"
            + " MODULE { name = ModuleGenerator; OUTPUT_RESOURCE { name = ElectricCharge; rate = 0.75 } }"
            + " MODULE { name = ModuleDeployableSolarPanel; chargeRate = 1.64 }"
            + " MODULE { name = ModuleResourceConverter; INPUT_RESOURCE { ResourceName = Ore; Ratio = 0.5 } OUTPUT_RESOURCE { ResourceName = Oxidizer; Ratio = 0.55 } }"
            + " MODULE { name = ModuleResourceHarvester; Efficiency = 1.5 }"
            + " MODULE { name = ModuleScienceConverter; researchTime = 7 }"
            + " MODULE { name = ModulePartVariants; VARIANT { name = Grey } VARIANT { name = Bare; mass = -0.5; cost = -100 } }"
            + " MODULE { name = ModuleB9PartSwitch; moduleID = tank; SUBTYPE { name = LF; addedMass = 0.1; tankType = LF } }"
            + " MODULE { name = ModuleLiftingSurface; deflectionLiftCoeff = 1.41; liftingSurfaceCurve = Custom; useInternalDragModel = False; omnidirectional = False; perpendicularOnly = False; disableBodyLift = True; nodeEnabled = False; displaceVelocity = False; transformName = w; liftCurve { key = 0 0.1 } liftMachCurve { key = 0 0.2 } dragCurve { key = 0 0.3 } dragMachCurve { key = 0 0.4 } }"
            + " MODULE { name = ModuleControlSurface; deflectionLiftCoeff = 0.65; ctrlSurfaceRange = 21; ctrlSurfaceArea = 0.8; actuatorSpeed = 26; useExponentialSpeed = False }"
            + " MODULE { name = ModuleAeroSurface; deflectionLiftCoeff = 0.38; ctrlSurfaceRange = 71; uncasedTemp = 2501; casedTemp = 1201 }"
            + " MODULE { name = ModuleParachute; stowedDrag = 0.22; semiDeployedDrag = 1.1; fullyDeployedDrag = 510; clampMinAirPressure = 0.03; minAirPressureToOpen = 0.04; deployAltitude = 1000; semiDeploymentSpeed = 0.51; deploymentSpeed = 0.12; deploymentCurve = 2.6; autoCutSpeed = 0.55; shieldedCanDeploy = False; chuteMaxTemp = 650; chuteThermalMassPerArea = 0.07; chuteEmissivity = 0.21; machHeatMultBase = 1.1; machHeatMultScalar = 1.7; machHeatMultPow = 1.6; machHeatDensityFadeoutMult = 1.3; spreadAngle = 7; canopyName = c }"
            + " MODULE { name = ModuleEvaChute; fullyDeployedDrag = 35 }"
            + " MODULE { name = ModuleDecouple; ejectionForce = 251; explosiveNodeID = top } MODULE { name = ModuleAnchoredDecoupler; ejectionForce = 261 }"
            + " MODULE { name = ModuleAblator; ablativeResource = Ablator; lossExp = -7500; lossConst = 0.11; pyrolysisLossFactor = 6000; ablationTempThresh = 501; reentryConductivity = 0.012; useNode = True; nodeName = bottom; outputResource = Smoke; outputMult = 0.9; charMax = 0.85 }"
            + " MODULE { name = FXModuleAnimateThrottle; animationName = glow } MODULE { name = ModuleDockingNode; acquireRange = 1 }";

        private const string Upgradable =
            "MODULE { name = ModuleEngines; maxThrust = 60; upgradesApply = True; UPGRADES {"
            + " UPGRADE { name__ = moreThrust; techRequired__ = heavy; IsAdditiveUpgrade__ = False; description__ = A; maxThrust = 70; exhaustDamage = True; atmosphereCurve { key = 0 330 } PROPELLANT { name = LiquidFuel; ratio = 0.9 } }"
            + " BETTER { name__ = evenMore; ExclusiveWith__ = moreThrust; IsExclusiveUpgrade__ = True; maxThrust = 80 } } }"
            + " MODULE { name = PartStatsUpgradeModule; PartStats { massAdd = 0.1 } UPGRADES { UPGRADE { name__ = lighter; PartStats { mass = -0.2; maxTemp = 2100; costAdd = 50; title = A } } } }"
            + " MODULE { name = ModuleDockingNode; UPGRADES { UPGRADE { name__ = smart; acquireRange = 0 } } }";

        private static string Print(string config, float cost = 100)
        {
            GameplayValues v = GameplayFingerprint.Read(SyntheticRaceContent.Cfg(config), cost);
            return v.Hash + " " + string.Join(" ", v.Modules.Select(m => m.Entry)) + " " + string.Join(" ", v.Variants.Select(m => m.Entry));
        }

        [Theory]
        [InlineData("mass = 1.5", "mass = 1.4")]
        [InlineData("CrewCapacity = 1", "CrewCapacity = 2")]
        [InlineData("; maxTemp = 2000", "; maxTemp = 2001")]
        [InlineData("skinMaxTemp = 2400", "skinMaxTemp = 2401")]
        [InlineData("crashTolerance = 7", "crashTolerance = 70")]
        [InlineData("dragModelType = default", "dragModelType = none")]
        [InlineData("maximum_drag = 0.2", "maximum_drag = 0.1")]
        [InlineData("minimum_drag = 0.15", "minimum_drag = 0.1")]
        [InlineData("angularDrag = 2", "angularDrag = 1")]
        [InlineData("rescaleFactor = 1", "rescaleFactor = 1.25")]
        [InlineData("maxAmount = 90", "maxAmount = 91")]
        [InlineData("1.2,0.9,0.7", "1.2,0.9,0.6")]
        [InlineData("minThrust = 0", "minThrust = 10")]
        [InlineData("maxThrust = 215", "maxThrust = 216")]
        [InlineData("useVelCurve = True", "useVelCurve = False")]
        [InlineData("key = 1 270", "key = 1 280")]
        [InlineData("velCurve { key = 0 1", "velCurve { key = 0 2")]
        [InlineData("thrusterPower = 1", "thrusterPower = 2")]
        [InlineData("key = 0 240", "key = 0 260")]
        [InlineData("name = Oxidizer; ratio", "name = MonoPropellant; ratio")]
        [InlineData("ratio = 1.1", "ratio = 0.1")]
        [InlineData("PROPELLANT { name = Oxidizer; ratio = 1.1 }", "")]
        // The second mode of an engine, and the thrusters.
        [InlineData("name = IntakeAir", "name = LiquidFuel")]
        [InlineData("ratio = 6", "ratio = 1")]
        [InlineData("name = MonoPropellant; ratio", "name = LiquidFuel; ratio")]
        [InlineData("gimbalRange = 4", "gimbalRange = 40")]
        [InlineData("gimbalRange = 3", "gimbalRange = 30")]
        [InlineData("gimbalRangeXP = 3.1", "gimbalRangeXP = 9")]
        [InlineData("gimbalRangeXN = 3.2", "gimbalRangeXN = 9")]
        [InlineData("gimbalRangeYP = 3.3", "gimbalRangeYP = 9")]
        [InlineData("gimbalRangeYN = 3.4", "gimbalRangeYN = 9")]
        [InlineData("atmChangeFlow = True", "atmChangeFlow = False")]
        [InlineData("flowMultCap = 1.2", "flowMultCap = 9")]
        [InlineData("flowMultCapSharpness = 2", "flowMultCapSharpness = 9")]
        [InlineData("multFlow = 1;", "multFlow = 9;")]
        [InlineData("multIsp = 1.01", "multIsp = 9")]
        [InlineData("heatProduction = 100", "heatProduction = 0")]
        [InlineData("requiresFuel = True", "requiresFuel = False")]
        [InlineData("ignoreForIsp = True", "ignoreForIsp = False")]
        [InlineData("ignoreForThrustCurve = True", "ignoreForThrustCurve = False")]
        [InlineData("ratio = 6", "ratio = 6; minResToLeave = 5")]
        [InlineData("STACK_PRIORITY_SEARCH", "ALL_VESSEL")]
        [InlineData("useGimbalResponseSpeed = True", "useGimbalResponseSpeed = False")]
        [InlineData("; gimbalResponseSpeed = 10", "; gimbalResponseSpeed = 1")]
        [InlineData("deflectionLiftCoeff = 1.41", "deflectionLiftCoeff = 9")]
        [InlineData("liftingSurfaceCurve = Custom", "liftingSurfaceCurve = Default")]
        [InlineData("useInternalDragModel = False", "useInternalDragModel = True")]
        [InlineData("omnidirectional = False", "omnidirectional = True")]
        [InlineData("perpendicularOnly = False", "perpendicularOnly = True")]
        [InlineData("disableBodyLift = True", "disableBodyLift = False")]
        [InlineData("nodeEnabled = False", "nodeEnabled = True")]
        [InlineData("displaceVelocity = False", "displaceVelocity = True")]
        [InlineData("liftCurve { key = 0 0.1", "liftCurve { key = 0 9")]
        [InlineData("liftMachCurve { key = 0 0.2", "liftMachCurve { key = 0 9")]
        [InlineData("dragCurve { key = 0 0.3", "dragCurve { key = 0 9")]
        [InlineData("dragMachCurve { key = 0 0.4", "dragMachCurve { key = 0 9")]
        [InlineData("deflectionLiftCoeff = 0.65", "deflectionLiftCoeff = 9")]
        [InlineData("ctrlSurfaceRange = 21", "ctrlSurfaceRange = 9")]
        [InlineData("ctrlSurfaceArea = 0.8", "ctrlSurfaceArea = 9")]
        [InlineData("actuatorSpeed = 26", "actuatorSpeed = 9")]
        [InlineData("useExponentialSpeed = False", "useExponentialSpeed = True")]
        [InlineData("deflectionLiftCoeff = 0.38", "deflectionLiftCoeff = 9")]
        [InlineData("ctrlSurfaceRange = 71", "ctrlSurfaceRange = 9")]
        [InlineData("uncasedTemp = 2501", "uncasedTemp = 9")]
        [InlineData("casedTemp = 1201", "casedTemp = 9")]
        [InlineData("stowedDrag = 0.22", "stowedDrag = 9")]
        [InlineData("semiDeployedDrag = 1.1", "semiDeployedDrag = 9")]
        [InlineData("fullyDeployedDrag = 510", "fullyDeployedDrag = 9")]
        [InlineData("clampMinAirPressure = 0.03", "clampMinAirPressure = 9")]
        [InlineData("minAirPressureToOpen = 0.04", "minAirPressureToOpen = 9")]
        [InlineData("deployAltitude = 1000", "deployAltitude = 9")]
        [InlineData("semiDeploymentSpeed = 0.51", "semiDeploymentSpeed = 9")]
        [InlineData("deploymentSpeed = 0.12", "deploymentSpeed = 9")]
        [InlineData("deploymentCurve = 2.6", "deploymentCurve = 9")]
        [InlineData("autoCutSpeed = 0.55", "autoCutSpeed = 9")]
        [InlineData("shieldedCanDeploy = False", "shieldedCanDeploy = True")]
        [InlineData("chuteMaxTemp = 650", "chuteMaxTemp = 9")]
        [InlineData("chuteThermalMassPerArea = 0.07", "chuteThermalMassPerArea = 9")]
        [InlineData("chuteEmissivity = 0.21", "chuteEmissivity = 9")]
        [InlineData("machHeatMultBase = 1.1", "machHeatMultBase = 9")]
        [InlineData("machHeatMultScalar = 1.7", "machHeatMultScalar = 9")]
        [InlineData("machHeatMultPow = 1.6", "machHeatMultPow = 9")]
        [InlineData("machHeatDensityFadeoutMult = 1.3", "machHeatDensityFadeoutMult = 9")]
        [InlineData("fullyDeployedDrag = 35", "fullyDeployedDrag = 9")]
        [InlineData("ejectionForce = 251", "ejectionForce = 9")]
        [InlineData("ejectionForce = 261", "ejectionForce = 9")]
        [InlineData("ablativeResource = Ablator", "ablativeResource = other")]
        [InlineData("lossExp = -7500", "lossExp = 9")]
        [InlineData("lossConst = 0.11", "lossConst = 9")]
        [InlineData("pyrolysisLossFactor = 6000", "pyrolysisLossFactor = 9")]
        [InlineData("ablationTempThresh = 501", "ablationTempThresh = 9")]
        [InlineData("reentryConductivity = 0.012", "reentryConductivity = 9")]
        [InlineData("useNode = True", "useNode = False")]
        [InlineData("nodeName = bottom", "nodeName = other")]
        [InlineData("outputResource = Smoke", "outputResource = other")]
        [InlineData("outputMult = 0.9", "outputMult = 9")]
        [InlineData("antennaCombinable = True", "antennaCombinable = False")]
        [InlineData("antennaCombinableExponent = 0.7", "antennaCombinableExponent = 1")]
        [InlineData("rangeCurve { key = 0 0 0 0", "rangeCurve { key = 0 1 0 0")]
        [InlineData("scienceCurve { key = 1 0.4", "scienceCurve { key = 1 4")]
        [InlineData("PitchTorque = 5", "PitchTorque = 50")]
        [InlineData("YawTorque = 6", "YawTorque = 60")]
        [InlineData("RollTorque = 7", "RollTorque = 70")]
        [InlineData("antennaType = DIRECT", "antennaType = RELAY")]
        [InlineData("antennaPower = 500000", "antennaPower = 500001")]
        [InlineData("rate = 0.75", "rate = 75")]
        [InlineData("chargeRate = 1.64", "chargeRate = 2")]
        [InlineData("Ratio = 0.5 ", "Ratio = 0.4 ")]
        [InlineData("Ratio = 0.55", "Ratio = 0.6")]
        [InlineData("Efficiency = 1.5", "Efficiency = 2")]
        [InlineData("researchTime = 7", "researchTime = 1")]
        [InlineData("mass = -0.5", "mass = -1")]
        [InlineData("cost = -100", "cost = -101")]
        [InlineData("addedMass = 0.1", "addedMass = 0.2")]
        [InlineData("tankType = LF", "tankType = LFO")]
        [InlineData("name = ModuleDockingNode", "name = ModuleOther")]
        [InlineData("rate = 0.4", "rate = 0.1")]
        [InlineData("allowRestart = True", "allowRestart = False")]
        [InlineData("allowShutdown = True", "allowShutdown = False")]
        [InlineData("throttleLocked = False", "throttleLocked = True")]
        [InlineData("CLAMP = 0.01", "CLAMP = 1")]
        [InlineData("flameoutBar = 0.07", "flameoutBar = 0")]
        [InlineData("disableUnderwater = False", "disableUnderwater = True")]
        // A rate says which tanks it draws from under one of two names.
        [InlineData("rate = 0.75", "rate = 0.75; resourceFlowMode = ALL_VESSEL")]
        [InlineData("Ratio = 0.55", "Ratio = 0.55; FlowMode = ALL_VESSEL")]
        // Whether a converter goes on when the tanks are full; nobody asks it of what goes in.
        [InlineData("Ratio = 0.55", "Ratio = 0.55; DumpExcess = True")]
        // The part as it comes is a variant as well.
        [InlineData("name = ModulePartVariants;", "name = ModulePartVariants; baseMass = -1;")]
        [InlineData("name = ModulePartVariants;", "name = ModulePartVariants; baseName = Plain; baseCost = -50;")]
        // A patch that forgot the @: stock takes the last line of a field and the last node of a curve, but
        // the first line of what it asks for by name (an engine's thrust, a panel's type).
        [InlineData("heatProduction = 100", "heatProduction = 100; heatProduction = 900")]
        [InlineData("maxThrust = 215", "maxThrust = 900; maxThrust = 215")]
        [InlineData("minThrust = 0", "minThrust = 9; minThrust = 0")]
        // The model takes the size of the first line, the part's own field that of the last.
        [InlineData("rescaleFactor = 1", "rescaleFactor = 1; rescaleFactor = 2")]
        [InlineData("rescaleFactor = 1", "rescaleFactor = 2; rescaleFactor = 1")]
        [InlineData("key = 1 270 }", "key = 1 270 } atmosphereCurve { key = 0 900 }")]
        public void EachListedValueCounts(string from, string to)
        {
            Assert.Contains(from, Part);
            Assert.NotEqual(Print(Part), Print(Part.Replace(from, to)));
        }

        [Theory]
        [InlineData("title = A", "title = B")]
        [InlineData("model = a/b", "model = c/d")]
        // How the editor prints a rate (decompiled ModuleResource.PrintRate).
        [InlineData("rate = 0.75", "rate = 0.75; varyTime = False")]
        [InlineData("{ y = 1 }", "{ y = 2 }")]
        [InlineData("; amount = 90", "; amount = 10")]
        [InlineData("node_stack_top = 0, 1, 0, 0, 1, 0", "node_stack_top = 0, 2, 0, 0, 1, 0")]
        [InlineData("EngineType = LiquidFuel", "EngineType = Generic")]
        [InlineData("VARIANT { name = Grey }", "")]
        [InlineData("MODULE { name = FXModuleAnimateThrottle; animationName = glow }", "")]
        [InlineData("acquireRange = 1", "acquireRange = 3")]
        [InlineData("name = ModulePartVariants;", "name = ModulePartVariants; baseVariant = Grey; baseMass = -1;")]
        [InlineData("name = ModulePartVariants;", "name = ModulePartVariants; baseName = Plain; baseMass = 0;")]
        // The two differ in how the flame is played, nothing else.
        [InlineData("name = ModuleEnginesFX; minThrust", "name = ModuleEngines; minThrust")]
        [InlineData("name = ModuleRCSFX", "name = ModuleRCS")]
        [InlineData("DrawGauge = True", "DrawGauge = False")]
        [InlineData("xMult = 1", "xMult = -1")]
        [InlineData("exhaustDamage = True", "exhaustDamage = False")]
        [InlineData("packetSize = 2", "packetSize = 20")]
        [InlineData("transformName = w", "transformName = v")]
        [InlineData("spreadAngle = 7", "spreadAngle = 9")]
        [InlineData("canopyName = c", "canopyName = d")]
        [InlineData("explosiveNodeID = top", "explosiveNodeID = bottom")]
        [InlineData("charMax = 0.85", "charMax = 0.1")]
        [InlineData("PROPELLANT { name = LiquidFuel; ratio = 0.9; DrawGauge = True } PROPELLANT { name = Oxidizer; ratio = 1.1 }",
            "PROPELLANT { name = Oxidizer; ratio = 1.1 } PROPELLANT { name = LiquidFuel; ratio = 0.9 }")]
        // One value has one spelling.
        [InlineData("mass = 1.5", "mass = 1.50")]
        [InlineData("key = 1 270", "key =  1\t270.0")]
        [InlineData("useVelCurve = True", "useVelCurve = true")]
        [InlineData("heatProduction = 100", "heatProduction = 900; heatProduction = 100")]
        [InlineData("maxThrust = 215", "maxThrust = 215; maxThrust = 900")]
        [InlineData("minThrust = 0", "minThrust = 0; minThrust = 9")]
        [InlineData("atmosphereCurve { key = 0 320", "atmosphereCurve { key = 0 900 } atmosphereCurve { key = 0 320")]
        // Inside a resource or a variant stock takes the first line.
        [InlineData("maxAmount = 90", "maxAmount = 90; maxAmount = 900")]
        [InlineData("Ratio = 0.5 ", "Ratio = 0.5; Ratio = 9 ")]
        [InlineData("ratio = 1.1", "ratio = 1.1; ratio = 9")]
        [InlineData("cost = -100", "cost = -100; cost = -900")]
        // A rate's key under the name another module has for it, and a node without a resource, are read by nobody.
        [InlineData("rate = 0.75", "rate = 0.75; amount = 9; Ratio = 9; FlowMode = ALL_VESSEL")]
        [InlineData("Ratio = 0.5 ", "Ratio = 0.5; DumpExcess = True ")]
        [InlineData("rate = 0.75", "rate = 0.75; DumpExcess = True")]
        [InlineData("Ratio = 0.55", "Ratio = 0.55; rate = 9; name = Water; resourceFlowMode = ALL_VESSEL")]
        [InlineData("name = ModuleGenerator;", "name = ModuleGenerator; OUTPUT_RESOURCE { ResourceName = Ore; rate = 9 }")]
        public void NothingElseDoes(string from, string to)
        {
            Assert.Contains(from, Part);
            Assert.Equal(Print(Part), Print(Part.Replace(from, to)));
        }

        /// <summary>Of a panel's two second keys, which are no fields, the first line holds; of its fields the last.</summary>
        [Theory]
        [InlineData("type", "FLAT", "CYLINDRICAL", true)]
        [InlineData("sunTracking", "False", "True", true)]
        [InlineData("panelType", "FLAT", "CYLINDRICAL", false)]
        [InlineData("isTracking", "False", "True", false)]
        public void OfAPanelsTwoLinesOneHolds(string key, string first, string last, bool firstHolds)
        {
            string of = "MODULE { name = ModuleDeployableSolarPanel; chargeRate = 1.64; " + key + " = ";
            string both = Print(of + first + "; " + key + " = " + last + " }");
            string onlyFirst = Print(of + first + " }"), onlyLast = Print(of + last + " }");
            Assert.NotEqual(onlyFirst, onlyLast);
            Assert.Equal(firstHolds ? onlyFirst : onlyLast, both);
        }

        // An unlocked upgrade sets the module's values in play, so an edited one is an edited part.
        [Theory]
        [InlineData("maxThrust = 70", "maxThrust = 700")]
        [InlineData("maxThrust = 80", "maxThrust = 800")]
        [InlineData("key = 0 330", "key = 0 900")]
        [InlineData("ratio = 0.9", "ratio = 0.1")]
        [InlineData("name__ = moreThrust", "name__ = free")]
        [InlineData("techRequired__ = heavy", "techRequired__ = start")]
        [InlineData("IsAdditiveUpgrade__ = False", "IsAdditiveUpgrade__ = True")]
        [InlineData("ExclusiveWith__ = moreThrust", "ExclusiveWith__ = other")]
        [InlineData("IsExclusiveUpgrade__ = True", "IsExclusiveUpgrade__ = False")]
        [InlineData("upgradesApply = True", "upgradesApply = False")]
        [InlineData("massAdd = 0.1", "massAdd = -0.1")]
        [InlineData("mass = -0.2", "mass = -2")]
        [InlineData("maxTemp = 2100", "maxTemp = 9000")]
        [InlineData("costAdd = 50", "costAdd = -500")]
        // Which of two lines: the first of what stock asks for by name. An exclusive upgrade is copied as it
        // is, so its thrust is the first line too; any other keeps the last line of a key and the last node of a name.
        [InlineData("techRequired__ = heavy", "techRequired__ = start; techRequired__ = heavy")]
        [InlineData("name__ = moreThrust; techRequired__", "name__ = free; name__ = moreThrust; techRequired__")]
        [InlineData("maxThrust = 80", "maxThrust = 800; maxThrust = 80")]
        [InlineData("maxThrust = 70", "maxThrust = 70; maxThrust = 700")]
        [InlineData("PROPELLANT { name = LiquidFuel; ratio = 0.9 }", "PROPELLANT { name = LiquidFuel; ratio = 0.9 } PROPELLANT { name = Ore; ratio = 9 }")]
        public void AnUpgradesListedValuesCount(string from, string to)
        {
            Assert.Contains(from, Upgradable);
            Assert.NotEqual(Print(Upgradable), Print(Upgradable.Replace(from, to)));
        }

        [Theory]
        [InlineData("description__ = A", "description__ = B")]
        [InlineData("exhaustDamage = True", "exhaustDamage = False")]
        [InlineData("title = A", "title = B")]
        [InlineData("BETTER {", "UPGRADE {")]
        [InlineData("acquireRange = 0", "acquireRange = 1")]
        [InlineData("techRequired__ = heavy", "techRequired__ = heavy; techRequired__ = start")]
        [InlineData("maxThrust = 80", "maxThrust = 80; maxThrust = 800")]
        [InlineData("maxThrust = 70", "maxThrust = 700; maxThrust = 70")]
        [InlineData("PROPELLANT { name = LiquidFuel; ratio = 0.9 }", "PROPELLANT { name = Ore; ratio = 9 } PROPELLANT { name = LiquidFuel; ratio = 0.9 }")]
        public void AnUpgradesOtherValuesDoNot(string from, string to)
        {
            Assert.Contains(from, Upgradable);
            Assert.Equal(Print(Upgradable), Print(Upgradable.Replace(from, to)));
        }

        [Fact]
        public void AnUpgradeIsReadInItsPlace()
        {
            GameplayValues v = GameplayFingerprint.Read(SyntheticRaceContent.Cfg(Upgradable), 100);
            Assert.Equal(new[]
            {
                "maxThrust=60", "upgradesApply=True",
                "UPGRADE.moreThrust", "UPGRADE.moreThrust.IsAdditiveUpgrade__=False", "UPGRADE.moreThrust.techRequired__=heavy",
                "UPGRADE.moreThrust.maxThrust=70", "UPGRADE.moreThrust.atmosphereCurve=0 330", "UPGRADE.moreThrust.PROPELLANT.LiquidFuel=0.9",
                "UPGRADE.evenMore", "UPGRADE.evenMore.ExclusiveWith__=moreThrust", "UPGRADE.evenMore.IsExclusiveUpgrade__=True",
                "UPGRADE.evenMore.maxThrust=80",
            }, v.Modules[0].Lines);
            Assert.Equal(new[]
            {
                "PartStats.massAdd=0.1", "UPGRADE.lighter", "UPGRADE.lighter.PartStats.mass=-0.2", "UPGRADE.lighter.PartStats.maxTemp=2100",
                "UPGRADE.lighter.PartStats.costAdd=50",
            }, v.Modules[1].Lines);
            Assert.Equal("ModuleDockingNode", v.Modules[2].Entry);
        }

        // The part's own keys and those of the modules above that are not spelled out there.
        [Theory]
        [InlineData("", "dragModel PhysicsSignificance bodyLiftMultiplier bodyLiftOnlyUnattachedLift buoyancy CoMOffset CoPOffset CoLOffset"
            + " thermalMassModifier skinThermalMassModifier skinMassPerArea heatConductivity heatConvectiveConstant emissiveConstant"
            + " absorptiveConstant skinInternalConductionMult skinSkinConductionMult radiatorMax radiatorHeadroom breakingForce"
            + " breakingTorque gTolerance maxPressure fuelCrossFeed NoCrossFeedNodeKey")]
        [InlineData("ModuleCommand", "minimumCrew requiresPilot remoteControl requiresTelemetry")]
        [InlineData("ModuleProbeControlPoint", "minimumCrew multiHop")]
        [InlineData("ModuleSAS", "SASServiceLevel standalone RequireCrew")]
        [InlineData("ModuleDeployableSolarPanel", "efficiencyMult resourceName useCurve type panelType sunTracking isTracking isBreakable windResistance")]
        [InlineData("ModuleResourceIntake", "resourceName area intakeSpeed unitScalar kPaThreshold checkForOxygen disableUnderwater underwaterOnly")]
        [InlineData("ModuleActiveRadiator", "maxEnergyTransfer overcoolFactor energyTransferScale isCoreRadiator parentCoolingOnly")]
        [InlineData("ModuleDragModifier", "dragCubeName dragModifier")]
        [InlineData("ModuleDragAreaModifier", "dragCubeName areaModifier")]
        [InlineData("ModuleProceduralFairing", "UnitAreaMass UnitAreaCost baseRadius maxRadius")]
        [InlineData("ModuleJettison", "modifyJettisonedMass useCalculatedMass jettisonedObjectMass")]
        [InlineData("ModuleInventoryPart", "InventorySlots packedVolumeLimit massLimit")]
        [InlineData("ModuleCargoPart", "packedVolume stackableQuantity")]
        [InlineData("ModuleRoboticServoRotor", "maxMotorOutput efficiency baseResourceConsumptionRate servoMass motorizedMassPerKN"
            + " traverseVelocityLimits maxTorque brakeTorque rotorSpoolTime LFPerkN OxidizerPerkN")]
        [InlineData("ModuleRoboticServoHinge", "maxMotorOutput")]
        [InlineData("ModuleRoboticServoPiston", "maxMotorOutput")]
        [InlineData("ModuleRoboticRotationServo", "maxMotorOutput")]
        [InlineData("ModuleWheelMotor", "wheelSpeedMax driveResponse idleDrain")]
        [InlineData("ModuleWheelMotorSteering", "wheelSpeedMax")]
        [InlineData("KerbalEVA", "linPower rotPower PropellantConsumption propellantResourceName propellantResourceDefaultAmount massMultiplier")]
        [InlineData("ModuleScienceExperiment", "experimentID xmitDataScalar scienceValueRatio rerunnable dataIsCollectable")]
        [InlineData("ModuleScienceLab", "crewsRequired SurfaceBonus ContextBonus homeworldMultiplier dataStorage")]
        [InlineData("ModuleResourceConverter", "ConvertByMass EfficiencyBonus UseSpecialistBonus SpecialistBonusBase SpecialistEfficiencyFactor"
            + " FillAmount TakeAmount GeneratesHeat")]
        [InlineData("ModuleResourceHarvester", "ConvertByMass Efficiency PowerConsumption ResourceName HarvesterType HarvestThreshold")]
        [InlineData("ModuleAsteroidDrill", "PowerConsumption")]
        [InlineData("ModuleCometDrill", "PowerConsumption")]
        public void EachKeyOfTheOtherModulesCounts(string module, string keys)
        {
            foreach (string key in keys.Split(' '))
            {
                string of = module == "" ? key + " = {0}" : "MODULE {{ name = " + module + "; " + key + " = {0} }}";
                Assert.True(Print(string.Format(of, 1)) != Print(string.Format(of, 2)), module + " " + key);
            }
        }

        [Theory]
        [InlineData("ModuleDeployableSolarPanel", "powerCurve temperatureEfficCurve timeEfficCurve")]
        [InlineData("ModuleResourceIntake", "machCurve")]
        [InlineData("ModuleWheelMotor", "torqueCurve")]
        [InlineData("ModuleResourceConverter", "ThermalEfficiency TemperatureModifier")]
        [InlineData("ModuleCometDrill", "ThermalEfficiency")]
        public void EachCurveOfTheOtherModulesCounts(string module, string curves)
        {
            foreach (string curve in curves.Split(' '))
            {
                string of = "MODULE {{ name = " + module + "; " + curve + " {{ key = 0 {0} }} }}";
                Assert.True(Print(string.Format(of, 1)) != Print(string.Format(of, 2)), module + " " + curve);
            }
        }

        [Theory]
        [InlineData("ModuleReactionWheel", "RESOURCE", "name", "rate")]
        [InlineData("ModuleSAS", "RESOURCE", "name", "rate")]
        [InlineData("ModuleCommand", "INPUT_RESOURCE", "name", "rate")]
        [InlineData("ModuleActiveRadiator", "RESOURCE", "name", "rate")]
        [InlineData("ModuleRoboticServoRotor", "RESOURCE", "name", "rate")]
        [InlineData("ModuleWheelMotor", "RESOURCE", "name", "rate")]
        [InlineData("ModuleScienceLab", "RESOURCE_PROCESS", "name", "amount")]
        [InlineData("ModuleResourceHarvester", "REQUIRED_RESOURCE", "ResourceName", "Ratio")]
        [InlineData("ModuleCometDrill", "OUTPUT_RESOURCE", "ResourceName", "Ratio")]
        public void WhatTheOtherModulesUseCounts(string module, string node, string name, string amount)
        {
            string of = "MODULE {{ name = " + module + "; " + node + " {{ " + name + " = Fuel; " + amount + " = {0} }} }}";
            Assert.NotEqual(Print(string.Format(of, 1)), Print(string.Format(of, 2)));
            Assert.Equal(new[] { "Fuel" }, GameplayFingerprint.Read(SyntheticRaceContent.Cfg(string.Format(of, 1)), 1).Resources);
        }

        [Fact]
        public void TheResourcesAreThoseItHoldsAndUses()
        {
            Assert.Equal(new[] { "Ablator", "ElectricCharge", "IntakeAir", "LiquidFuel", "MonoPropellant", "Ore", "Oxidizer", "Smoke" },
                GameplayFingerprint.Read(SyntheticRaceContent.Cfg(Part), 100).Resources.OrderBy(r => r, StringComparer.Ordinal));
            Assert.Equal(new[] { "LiquidFuel" }, GameplayFingerprint.Read(SyntheticRaceContent.Cfg(Upgradable), 100).Resources);
        }

        [Fact]
        public void TheCostIsTheGames()
        {
            Assert.NotEqual(Print(Part), Print(Part, 101));
        }

        [Fact]
        public void OnlyAVariantWithValuesOfItsOwnIsRead()
        {
            GameplayValues v = GameplayFingerprint.Read(SyntheticRaceContent.Cfg(Part), 100);
            Assert.Equal(new[] { "Bare", "tank:LF" }, v.Variants.Select(x => x.Name));
            Assert.Equal(new[] { "mass=-0.5", "cost=-100" }, v.Variants[0].Lines);
            Assert.Equal(new[] { "mass=1.5", "CrewCapacity=1" }, v.Part.Skip(1).Take(2));
        }

        [Fact]
        public void AModuleWithNoListedValueIsItsNameAlone()
        {
            GameplayValues v = GameplayFingerprint.Read(SyntheticRaceContent.Cfg(Part), 100);
            Assert.Equal("ModuleDockingNode", v.Modules.Last().Entry);
            Assert.Matches("^ModuleEngines/[0-9a-f]{16}$", v.Modules[0].Entry);
        }

        // Frozen with the first table: another hash would make every part of every race read as changed.
        [Fact]
        public void TheHashIsPinnedUnderAnyCulture()
        {
            Assert.Equal("9f86d081884c7d65", GameplayValues.ValueGroup.HashOf(new[] { "test" }));
            string here = Print(Part);
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(here, Print(Part));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }
    }
}
