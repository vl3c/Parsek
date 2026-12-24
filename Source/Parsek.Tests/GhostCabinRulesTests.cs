using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure rules of the cabin (IVA) view (docs/dev/design-far-watch.md 7.9).</summary>
    public class GhostCabinRulesTests
    {
        private static ConfigNode Ship(params ConfigNode[] parts)
        {
            var ship = new ConfigNode("VESSEL");
            foreach (ConfigNode part in parts) ship.AddNode(part);
            return ship;
        }

        private static ConfigNode PartNode(string name, string pid, params string[] crew)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", name);
            if (pid != null) part.AddValue("persistentId", pid);
            foreach (string kerbal in crew) part.AddValue("crew", kerbal);
            return part;
        }

        // Every part but the EVA kerbal has an interior named after it.
        private static string Interior(string part) => part == "kerbalEVA" ? null : part + "Internal";

        [Fact]
        public void OnlyCrewedPartsWithAnInteriorAreCabins_InShipOrder()
        {
            List<GhostCabinSpec> cabins = GhostCabinRules.ReadCabins(Ship(
                PartNode("mk1pod.v2", "11", "Jebediah Kerman"),
                PartNode("fuelTank", "12"),
                PartNode("crewCabin", "13", "Bill Kerman", "Bob Kerman"),
                PartNode("kerbalEVA", "14", "Valentina Kerman"),
                PartNode("mk1pod.v2", null, "No Pid"),
                PartNode("mk1pod.v2", "15", "")), name => name, Interior);
            Assert.Equal(2, cabins.Count);
            Assert.Equal(11u, cabins[0].PartPid);
            Assert.Equal("mk1pod.v2Internal", cabins[0].InteriorName);
            Assert.Equal(new[] { "Jebediah Kerman" }, cabins[0].Crew);
            Assert.Equal(13u, cabins[1].PartPid);
            Assert.Equal(new[] { "Bill Kerman", "Bob Kerman" }, cabins[1].Crew);
        }

        [Fact]
        public void NoSnapshot_NoCabin()
        {
            Assert.Empty(GhostCabinRules.ReadCabins(null, name => name, Interior));
        }

        [Fact]
        public void TheKeyChangesWithThePartAndTheCrew()
        {
            GhostCabinSpec One(string pid, params string[] crew) =>
                GhostCabinRules.ReadCabins(Ship(PartNode("pod", pid, crew)), name => name, Interior)[0];
            Assert.Equal(One("1", "A", "B").Key, One("1", "A", "B").Key);
            Assert.NotEqual(One("1", "A", "B").Key, One("2", "A", "B").Key);
            Assert.NotEqual(One("1", "A", "B").Key, One("1", "A").Key);
        }

        [Fact]
        public void ACabinIsAnEntryOfVsRound_AfterTheHullCamerasOfItsPart()
        {
            GhostCabinSpec cabin = GhostCabinRules.ReadCabins(
                Ship(PartNode("pod", "7", "Jebediah Kerman", "Bill Kerman")), name => name, Interior)[0];
            WatchMountedCamera entry = WatchCabinView.EntryOf(cabin, 60f);
            Assert.Equal("IVA, Jebediah Kerman", entry.Name);
            Assert.Equal(60f, entry.FovStart);
            Assert.Equal(19.98f, entry.FovMin, 0.01f);
            Assert.Equal(120f, entry.FovMax);
            var hull = new WatchMountedCamera { PartPid = 7, ModuleIndex = 0, Name = "NavCam" };
            Assert.False(entry.SameCameraAs(hull));
            Assert.True(entry.SameCameraAs(WatchCabinView.EntryOf(cabin, 60f)));
            Assert.Equal(1, WatchMountedCameraRules.IndexOf(new List<WatchMountedCamera> { hull, entry }, entry));
            // The lens opens in the middle and zooms both ways.
            Assert.Equal(48f, WatchMountedCameraRules.ZoomedFov(entry.FovStart, 1, entry), 0.001f);
            Assert.Equal(75f, WatchMountedCameraRules.ZoomedFov(entry.FovStart, -1, entry), 0.001f);
        }

        // Kerbin's own numbers: radius 600 km, up at 0.06 radii (36 km), down at 0.055 (33 km).
        [Theory]
        [InlineData(false, 35000.0, false)]
        [InlineData(false, 37000.0, true)]
        [InlineData(true, 34000.0, true)]
        [InlineData(true, 32000.0, false)]
        public void TheSpeedSwitchesBetweenSurfaceAndOrbitWithAGap(bool now, double altitude, bool expected)
        {
            Assert.Equal(expected, GhostCabinRules.OrbitSpeedShown(now, altitude, 600000.0, 0.06, 0.055));
        }

        [Theory]
        [InlineData(0.0, 0.0, "F2", 0)]
        [InlineData(99.0, 99.0, "F2", 0)]
        [InlineData(174.6, 174.6, "F1", 0)]
        [InlineData(2287.0, 2287.0, "N0", 0)]
        [InlineData(12500.0, 12.5, "F2", 1)]
        [InlineData(25000000.0, 25.0, "F2", 2)]
        public void TheSpeedReadsAsStockWritesIt(double speed, double number, string format, int unit)
        {
            Assert.Equal(number, GhostCabinRules.SpeedNumber(speed, out string f, out GhostCabinRules.SpeedUnit u), 9);
            Assert.Equal(format, f);
            Assert.Equal(unit, (int)u);
        }

        [Theory]
        [InlineData(0.0, 1000.0, 0f)]
        [InlineData(250.0, 1000.0, 90f)]
        [InlineData(1250.0, 1000.0, 90f)]
        [InlineData(75000.0, 100000.0, 270f)]
        [InlineData(-250.0, 1000.0, 270f)]
        public void TheAltimeterHandsGoRound(double altitude, double turn, float degrees)
        {
            Assert.Equal(degrees, GhostCabinRules.AltimeterHandDegrees(altitude, turn), 0.001f);
        }

        [Fact]
        public void TheAirGaugeRunsFromNoAirToSeaLevel()
        {
            Assert.Equal(0f, GhostCabinRules.AirGauge(0.0, 1.2));
            Assert.Equal(0f, GhostCabinRules.AirGauge(double.NaN, 1.2));
            Assert.Equal(0f, GhostCabinRules.AirGauge(1.0, 0.0));
            Assert.Equal(0.5f, GhostCabinRules.AirGauge(1.2 / 16.0, 1.2), 0.0001f);
            Assert.Equal(1f, GhostCabinRules.AirGauge(1.3, 1.2));
        }

        [Theory]
        [InlineData(1000.0, 300.0, 700.0)]
        [InlineData(1000.0, -500.0, 1000.0)]
        public void TheRadarHeightStopsAtTheSea(double altitude, double terrain, double expected)
        {
            Assert.Equal(expected, GhostCabinRules.RadarHeight(altitude, terrain));
        }

        [Fact]
        public void TheHeadTurnsBetweenStocksLimits()
        {
            float pitch = 0f, yaw = 0f;
            GhostCabinRules.StepLook(ref pitch, ref yaw, 20f, -30f, -30f, 60f, 60f);
            Assert.Equal(20f, pitch);
            Assert.Equal(-30f, yaw);
            GhostCabinRules.StepLook(ref pitch, ref yaw, 90f, -90f, -30f, 60f, 60f);
            Assert.Equal(60f, pitch);
            Assert.Equal(-60f, yaw);
            GhostCabinRules.StepLook(ref pitch, ref yaw, -200f, 200f, -30f, 60f, 60f);
            Assert.Equal(-30f, pitch);
            Assert.Equal(60f, yaw);
        }
    }
}
