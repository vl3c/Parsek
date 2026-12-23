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
            + " MODULE { name = ModuleEnginesFX; minThrust = 0; maxThrust = 215; useVelCurve = True; EngineType = LiquidFuel; atmosphereCurve { key = 0 320; key = 1 270 } velCurve { key = 0 1 } PROPELLANT { name = LiquidFuel; ratio = 0.9; DrawGauge = True } PROPELLANT { name = Oxidizer; ratio = 1.1 } }"
            + " MODULE { name = ModuleEnginesFX; engineID = Second; maxThrust = 80; PROPELLANT { name = IntakeAir; ratio = 6 } }"
            + " MODULE { name = ModuleGimbal; gimbalRange = 4; gimbalResponseSpeed = 10 }"
            + " MODULE { name = ModuleGimbal; gimbalRange = 3; gimbalRangeXP = 3.1; gimbalRangeXN = 3.2; gimbalRangeYP = 3.3; gimbalRangeYN = 3.4 }"
            + " MODULE { name = ModuleRCSFX; thrusterPower = 1; atmosphereCurve { key = 0 240 } PROPELLANT { name = MonoPropellant; ratio = 1 } }"
            + " MODULE { name = ModuleReactionWheel; PitchTorque = 5; YawTorque = 6; RollTorque = 7; RESOURCE { name = ElectricCharge; rate = 0.4 } }"
            + " MODULE { name = ModuleDataTransmitter; antennaType = DIRECT; antennaPower = 500000 }"
            + " MODULE { name = ModuleGenerator; OUTPUT_RESOURCE { name = ElectricCharge; rate = 0.75 } }"
            + " MODULE { name = ModuleDeployableSolarPanel; chargeRate = 1.64 }"
            + " MODULE { name = ModuleResourceConverter; INPUT_RESOURCE { ResourceName = Ore; Ratio = 0.5 } OUTPUT_RESOURCE { ResourceName = Oxidizer; Ratio = 0.55 } }"
            + " MODULE { name = ModuleResourceHarvester; Efficiency = 1.5 }"
            + " MODULE { name = ModuleScienceConverter; researchTime = 7 }"
            + " MODULE { name = ModulePartVariants; VARIANT { name = Grey } VARIANT { name = Bare; mass = -0.5; cost = -100 } }"
            + " MODULE { name = ModuleB9PartSwitch; moduleID = tank; SUBTYPE { name = LF; addedMass = 0.1; tankType = LF } }"
            + " MODULE { name = FXModuleAnimateThrottle; animationName = glow } MODULE { name = ModuleCommand; minimumCrew = 0 }";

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
        [InlineData("name = ModuleCommand", "name = ModuleOther")]
        // A patch that forgot the @: stock takes the last line of a field and the last node of a curve.
        [InlineData("maxThrust = 215", "maxThrust = 215; maxThrust = 900")]
        [InlineData("key = 1 270 }", "key = 1 270 } atmosphereCurve { key = 0 900 }")]
        public void EachListedValueCounts(string from, string to)
        {
            Assert.Contains(from, Part);
            Assert.NotEqual(Print(Part), Print(Part.Replace(from, to)));
        }

        [Theory]
        [InlineData("title = A", "title = B")]
        [InlineData("model = a/b", "model = c/d")]
        [InlineData("{ y = 1 }", "{ y = 2 }")]
        [InlineData("; amount = 90", "; amount = 10")]
        [InlineData("node_stack_top = 0, 1, 0, 0, 1, 0", "node_stack_top = 0, 2, 0, 0, 1, 0")]
        [InlineData("EngineType = LiquidFuel", "EngineType = Generic")]
        [InlineData("VARIANT { name = Grey }", "")]
        [InlineData("MODULE { name = FXModuleAnimateThrottle; animationName = glow }", "")]
        [InlineData("minimumCrew = 0", "minimumCrew = 3")]
        [InlineData("rate = 0.4", "rate = 0.1")]
        [InlineData("DrawGauge = True", "DrawGauge = False")]
        [InlineData("gimbalResponseSpeed = 10", "gimbalResponseSpeed = 1")]
        [InlineData("PROPELLANT { name = LiquidFuel; ratio = 0.9; DrawGauge = True } PROPELLANT { name = Oxidizer; ratio = 1.1 }",
            "PROPELLANT { name = Oxidizer; ratio = 1.1 } PROPELLANT { name = LiquidFuel; ratio = 0.9 }")]
        // One value has one spelling.
        [InlineData("mass = 1.5", "mass = 1.50")]
        [InlineData("key = 1 270", "key =  1\t270.0")]
        [InlineData("useVelCurve = True", "useVelCurve = true")]
        [InlineData("maxThrust = 215", "maxThrust = 1; maxThrust = 215")]
        [InlineData("atmosphereCurve { key = 0 320", "atmosphereCurve { key = 0 900 } atmosphereCurve { key = 0 320")]
        // Inside a resource or a variant stock takes the first line.
        [InlineData("maxAmount = 90", "maxAmount = 90; maxAmount = 900")]
        [InlineData("Ratio = 0.5 ", "Ratio = 0.5; Ratio = 9 ")]
        [InlineData("ratio = 1.1", "ratio = 1.1; ratio = 9")]
        [InlineData("cost = -100", "cost = -100; cost = -900")]
        public void NothingElseDoes(string from, string to)
        {
            Assert.Contains(from, Part);
            Assert.Equal(Print(Part), Print(Part.Replace(from, to)));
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
            Assert.Equal("ModuleCommand", v.Modules.Last().Entry);
            Assert.Matches("^ModuleEnginesFX/[0-9a-f]{16}$", v.Modules[0].Entry);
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
