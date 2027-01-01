using System;
using System.Collections.Generic;
using Parsek.Logistics;
using Xunit;

// Stand-ins with the names, members and value types of SpaceDust 0.5.5 that GasScoops reads.
namespace SpaceDust
{
    public class HarvestedResource
    {
        public string Name = "undefined";
        public float BaseEfficiency;
        public double density = 0.05;
    }

    public class ModuleSpaceDustHarvester
    {
        public bool Enabled;
        public List<HarvestedResource> resources;
        public double WorkedAt;
        public bool Throws;

        private void DoFocusedHarvesting(double scale)
        {
            if (Throws) throw new InvalidOperationException("no map");
            WorkedAt = scale;
        }
    }

    public class SpaceDustHarvesterBackground
    {
        public float Seconds;
        public void Process(float timeStep) { Seconds += timeStep; }
    }

    public class SpaceDustVessel
    {
        private List<SpaceDustHarvesterBackground> backgroundHarvesters;
        public SpaceDustVessel(List<SpaceDustHarvesterBackground> scoops) { backgroundHarvesters = scoops; }
    }
}

namespace SpaceDustWithoutSwitch
{
    public class ModuleSpaceDustHarvester { public string Enabled = "True"; }
}

namespace Parsek.Tests
{
    /// <summary>SpaceDust's gas scoops as mined cargo and over a time jump (<see cref="GasScoops"/>).</summary>
    [Collection("Sequential")]
    public class GasScoopTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GasScoopTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static SpaceDust.ModuleSpaceDustHarvester Scoop(params SpaceDust.HarvestedResource[] gases)
            => new SpaceDust.ModuleSpaceDustHarvester
            {
                resources = new List<SpaceDust.HarvestedResource>(gases)
            };

        private static List<GasScoops.Rate> Rates(params object[] pairs)
        {
            var rates = new List<GasScoops.Rate>();
            for (int i = 0; i < pairs.Length; i += 2)
                rates.Add(new GasScoops.Rate { Resource = (string)pairs[i], UnitsPerSecond = (double)pairs[i + 1] });
            return rates;
        }

        [Fact]
        public void IsOn_FollowsTheModulesSwitch()
        {
            SpaceDust.ModuleSpaceDustHarvester scoop = Scoop();
            Assert.True(GasScoops.IsScoop(scoop));
            Assert.False(GasScoops.IsOn(scoop));
            scoop.Enabled = true;
            Assert.True(GasScoops.IsOn(scoop));
            Assert.False(GasScoops.IsScoop(new SpaceDust.SpaceDustHarvesterBackground()));
            Assert.False(GasScoops.IsScoop(null));
            Assert.False(GasScoops.IsOn(null));
        }

        // A later SpaceDust that renames or retypes the switch reads as off, and says so once.
        [Fact]
        public void IsOn_WithoutABoolSwitch_IsOffAndWarnsOnce()
        {
            var scoop = new SpaceDustWithoutSwitch.ModuleSpaceDustHarvester();
            Assert.False(GasScoops.IsOn(scoop));
            Assert.False(GasScoops.IsOn(scoop));
            Assert.Single(logLines, l => l.Contains("[WARN]") && l.Contains("has no switch named Enabled"));
        }

        // SpaceDustNext's nitrogen in Kerbin's air (0.001 t/m3) through the 1.25 m processor at rest:
        // 10 m/s x 0.2 m2 = 2 m3/s, over 0.000807 t a unit.
        [Fact]
        public void ReadRates_UsesSpaceDustsOwnFormula()
        {
            double volume = GasScoops.IntakeVolume(0.0, 1.0, 10.0, 0.2);
            Assert.Equal(2.0, volume, 9);
            Assert.Equal(22.0, GasScoops.IntakeVolume(100.0, 1.0, 10.0, 0.2), 9);

            List<GasScoops.Rate> rates = GasScoops.ReadRates(
                Scoop(
                    new SpaceDust.HarvestedResource { Name = "LqdNitrogen", BaseEfficiency = 1f, density = 0.000807 },
                    new SpaceDust.HarvestedResource { Name = "XenonGas", BaseEfficiency = 0.25f, density = 0.0001 },
                    new SpaceDust.HarvestedResource { Name = "", BaseEfficiency = 1f }),
                volume, gas => gas == "LqdNitrogen" ? 0.001 : 0.0);

            Assert.Equal(2, rates.Count);
            Assert.Equal("LqdNitrogen", rates[0].Resource);
            Assert.Equal(0.002 / 0.000807, rates[0].UnitsPerSecond, 9);
            Assert.Equal("XenonGas", rates[1].Resource);
            Assert.Equal(0.0, rates[1].UnitsPerSecond);
        }

        [Fact]
        public void ReadRates_KeepsTheNames_WhereNothingCanBeGatheredOrRead()
        {
            SpaceDust.ModuleSpaceDustHarvester scoop = Scoop(
                new SpaceDust.HarvestedResource { Name = "XenonGas", BaseEfficiency = 1f, density = 0.0 });
            Assert.Equal(0.0, Assert.Single(GasScoops.ReadRates(scoop, 0.0, gas => 1.0)).UnitsPerSecond);
            Assert.Equal(0.0, Assert.Single(GasScoops.ReadRates(scoop, 2.0, null)).UnitsPerSecond);
            Assert.True(double.IsNaN(Assert.Single(GasScoops.ReadRates(scoop, 2.0, gas => 1.0)).UnitsPerSecond));
            scoop.resources = null;
            Assert.Empty(GasScoops.ReadRates(scoop, 2.0, gas => 1.0));
        }

        // The scoop lifts the limit of its own gases only: a drill beside it keeps its own.
        [Fact]
        public void AddRates_LiftsTheLimitOfTheScoopsGasesOnly()
        {
            var plausible = new Dictionary<string, double> { ["Ore"] = 0.2, ["Oxidizer"] = 0.5 };
            var uncapped = new Dictionary<string, double>();
            GasScoops.AddRates(Rates("Oxidizer", 2.0, "XenonGas", double.NaN), plausible, uncapped);
            GasScoops.AddRates(Rates("Oxidizer", 1.0), plausible, uncapped);

            Assert.Equal(0.2, plausible["Ore"]);
            Assert.True(double.IsPositiveInfinity(plausible["Oxidizer"]));
            Assert.True(double.IsPositiveInfinity(plausible["XenonGas"]));
            Assert.Equal(3.5, uncapped["Oxidizer"], 9);
            Assert.Equal(0.0, uncapped["XenonGas"]);
            Assert.False(uncapped.ContainsKey("Ore"));

            // A converter without a limit aboard: the window has none at all, as before.
            GasScoops.AddRates(Rates("XenonGas", 1.0), null, uncapped);
            Assert.Equal(1.0, uncapped["XenonGas"], 9);
        }

        private static RouteHarvestWindow ScoopWindow() => new RouteHarvestWindow
        {
            WindowId = "s", StartUT = 100.0, EndUT = 200.0,
            StartTransportResources = new Dictionary<string, ResourceAmount>
            {
                ["Ore"] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 },
                ["XenonGas"] = new ResourceAmount { amount = 0.0, maxAmount = 1000.0 },
            },
            EndTransportResources = new Dictionary<string, ResourceAmount>
            {
                ["Ore"] = new ResourceAmount { amount = 500.0, maxAmount = 1000.0 },
                ["XenonGas"] = new ResourceAmount { amount = 500.0, maxAmount = 1000.0 },
            },
            PlausibleRates = new Dictionary<string, double> { ["Ore"] = 0.2, ["XenonGas"] = double.PositiveInfinity },
            UncappedRates = new Dictionary<string, double> { ["XenonGas"] = 0.5 },
        };

        [Fact]
        public void ScoopedGasIsCreditedWhole_TheDrillsOreUpToItsRate()
        {
            Dictionary<string, double> credited = RouteHarvestCapture.ComputeWindowPlausibleHarvest(ScoopWindow());
            Assert.Equal(500.0, credited["XenonGas"], 9);
            Assert.Equal(0.2 * 100.0 * RouteHarvestCapture.PlausibilityMargin, credited["Ore"], 9);
        }

        // The first frame of a scoop can land before the window's first tank reading, like a drill's.
        [Fact]
        public void EdgeSlack_OfAScoop_IsItsReadRate_NeverInfinite()
        {
            Dictionary<string, double> slack = RouteHarvestCapture.ComputeWindowEdgeSlack(ScoopWindow());
            double frames = RouteHarvestCapture.PlausibilityMargin * RouteHarvestCapture.HarvestEdgeFrameSeconds
                * RouteHarvestCapture.HarvestWindowEdges;
            Assert.Equal(0.5 * frames, slack["XenonGas"], 12);
            Assert.Equal(0.2 * frames, slack["Ore"], 12);
        }

        [Fact]
        public void SecondSample_KeepsTheLargerRate_AndAShipWithoutAScoopAddsNothing()
        {
            var open = new Dictionary<string, double> { ["XenonGas"] = 0.5 };
            var close = new Dictionary<string, double> { ["XenonGas"] = 0.9, ["Oxidizer"] = 0.1 };
            Dictionary<string, double> merged = RouteHarvestCapture.MergeUncappedRates(open, close);
            Assert.Equal(0.9, merged["XenonGas"]);
            Assert.Equal(0.1, merged["Oxidizer"]);
            Assert.Same(open, RouteHarvestCapture.MergeUncappedRates(open, null));
            Assert.Same(close, RouteHarvestCapture.MergeUncappedRates(null, close));
            Assert.Null(RouteHarvestCapture.MergeUncappedRates(null, null));

            Dictionary<string, double> limits = RouteHarvestCapture.MergePlausibleRates(
                new Dictionary<string, double> { ["Ore"] = 0.2 },
                new Dictionary<string, double> { ["Ore"] = 0.1, ["XenonGas"] = double.PositiveInfinity });
            Assert.True(double.IsPositiveInfinity(limits["XenonGas"]));
            Assert.Equal(0.2, limits["Ore"]);
        }

        [Fact]
        public void ScoopWindow_SurvivesASave_AndKeepsTheRouteProof()
        {
            var rec = new Recording
            {
                RecordingId = "scoop",
                RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    ScoopWindow(), new RouteHarvestWindow { WindowId = "b", StartUT = 300.0, EndUT = 400.0 }
                }
            };
            var node = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingResourceAndState(node, rec);
            var loaded = new Recording { RecordingId = "scoop" };
            RecordingTree.LoadRecordingResourceAndState(node, loaded);

            RouteHarvestWindow window = loaded.RouteHarvestWindows[0];
            Assert.True(double.IsPositiveInfinity(window.PlausibleRates["XenonGas"]));
            Assert.Equal(0.2, window.PlausibleRates["Ore"]);
            Assert.Equal(0.5, window.UncappedRates["XenonGas"]);
            Assert.Null(loaded.RouteHarvestWindows[1].UncappedRates);

            string hash = RouteProofHasher.ComputeRouteProofHashFromRecording(rec);
            rec.RouteHarvestWindows[0].UncappedRates = null;
            Assert.Equal(hash, RouteProofHasher.ComputeRouteProofHashFromRecording(rec));
        }

        [Fact]
        public void DeepClone_CopiesTheUncappedRates()
        {
            RouteHarvestWindow window = ScoopWindow();
            RouteHarvestWindow clone = window.DeepClone();
            window.UncappedRates["XenonGas"] = 9.0;
            Assert.Equal(0.5, clone.UncappedRates["XenonGas"]);
        }

        // A time jump of 1000 s at a 0.02 s step and a scoop at 80% for its heat.
        [Fact]
        public void TimeJump_LoadedScoop_WorksOneStepAsLongAsTheJump()
        {
            SpaceDust.ModuleSpaceDustHarvester scoop = Scoop();
            Assert.True(GasScoops.WorkLoaded(scoop, 1000.0, 0.02, 0.8));
            Assert.Equal(0.8 * 1000.0 / 0.02, scoop.WorkedAt, 6);
            Assert.False(GasScoops.WorkLoaded(scoop, 1000.0, 0.0, 1.0));
        }

        [Fact]
        public void TimeJump_ScoopThatThrows_IsLoggedAndNotCounted()
        {
            SpaceDust.ModuleSpaceDustHarvester scoop = Scoop();
            scoop.Throws = true;
            Assert.False(GasScoops.WorkLoaded(scoop, 1000.0, 0.02, 1.0));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("InvalidOperationException: no map"));
            Assert.False(GasScoops.WorkLoaded(new SpaceDust.SpaceDustHarvesterBackground(), 1000.0, 0.02, 1.0));
        }

        [Fact]
        public void TimeJump_UnloadedShip_RunsTheModsBackgroundWork()
        {
            var scoops = new List<SpaceDust.SpaceDustHarvesterBackground>
            {
                new SpaceDust.SpaceDustHarvesterBackground(), new SpaceDust.SpaceDustHarvesterBackground()
            };
            Assert.Equal(2, GasScoops.WorkUnloaded(
                new object[] { null, new object(), new SpaceDust.SpaceDustVessel(scoops) }, 5000.0));
            Assert.All(scoops, s => Assert.Equal(5000f, s.Seconds));
            Assert.Equal(0, GasScoops.WorkUnloaded(new object[] { new SpaceDust.SpaceDustVessel(null) }, 5000.0));
            Assert.Equal(0, GasScoops.WorkUnloaded(null, 5000.0));
        }
    }
}
