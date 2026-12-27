using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A rewind point whose ship was stored with an orbit stock cannot use (todo
    /// REFLY-PAD-SPLIT-NAN-ORBIT). The values are those of the MRW-26 flight's rewind point.
    /// </summary>
    [Collection("Sequential")]
    public sealed class RewindPointOrbitRepairTests : IDisposable
    {
        private const uint PadShipPid = 3615170000u;
        private const uint StandPid = 3072729675u;
        private const uint StationPid = 777u;

        private readonly string tempDir;
        private readonly string tempPath;
        private readonly List<string> logLines = new List<string>();

        public RewindPointOrbitRepairTests()
        {
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_orbitrepair_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            tempPath = Path.Combine(tempDir, "Parsek_Rewind_probe.sfs");
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            try { Directory.Delete(tempDir, true); } catch (IOException) { }
        }

        private static ConfigNode Vessel(uint pid, string sit, bool landed, string lat, string lon, string alt,
            string sma, string ecc, string body = "1")
        {
            var v = new ConfigNode("VESSEL");
            v.AddValue("persistentId", pid.ToString());
            v.AddValue("name", "probe " + pid);
            v.AddValue("sit", sit);
            v.AddValue("landed", landed ? "True" : "False");
            v.AddValue("splashed", "False");
            v.AddValue("skipGroundPositioning", "False");
            v.AddValue("skipGroundPositioningForDroppedPart", "False");
            v.AddValue("vesselSpawning", "True");
            v.AddValue("root", "0");
            v.AddValue("lat", lat);
            v.AddValue("lon", lon);
            v.AddValue("alt", alt);
            ConfigNode orbit = v.AddNode("ORBIT");
            orbit.AddValue("SMA", sma);
            orbit.AddValue("ECC", ecc);
            orbit.AddValue("INC", "90.097340562180804");
            orbit.AddValue("LPE", "90");
            orbit.AddValue("LAN", "149.3909733418659");
            orbit.AddValue("MNA", "0");
            orbit.AddValue("EPH", "185800.8550176268");
            orbit.AddValue("REF", body);
            v.AddNode("PART").AddValue("persistentId", (pid + 9u).ToString());
            return v;
        }

        private static ConfigNode PadShip(string sma = "300818.070529658", string ecc = "0.99479854921927835") =>
            Vessel(PadShipPid, "PRELAUNCH", true, "-0.097208245946975858", "-74.557610942552813",
                "72.106915123644285", sma, ecc);

        private static ConfigNode Stand(string sma = "NaN", string ecc = "1") =>
            Vessel(StandPid, "FLYING", false, "-0.09726842034753734", "-74.557611270858473",
                "70.8258364564972", sma, ecc);

        private static ConfigNode Station() =>
            Vessel(StationPid, "ORBITING", false, "0.2", "12", "100000", "700000", "0.01");

        private RewindInvoker.ReFlySaveScrubResult Scrub(int slot, params ConfigNode[] vessels)
        {
            var root = new ConfigNode("GAME");
            ConfigNode flightState = root.AddNode("FLIGHTSTATE");
            flightState.AddValue("UT", "185800.8550176268");
            flightState.AddValue("activeVessel", "0");
            foreach (ConfigNode v in vessels)
                flightState.AddNode(v);
            root.Save(tempPath);
            return RewindInvoker.ScrubQuicksaveToSelectedSlotForReFly(tempPath, new RewindPoint
            {
                RewindPointId = "rp_pad",
                PidSlotMap = new Dictionary<uint, int> { { PadShipPid, 0 }, { StandPid, 1 } },
                RootPartPidMap = new Dictionary<uint, int>(),
            }, slot);
        }

        private ConfigNode Loaded(uint pid) =>
            Array.Find(ConfigNode.Load(tempPath).GetNode("FLIGHTSTATE").GetNodes("VESSEL"),
                v => v.GetValue("persistentId") == pid.ToString());

        private static void AssertHeldWhereItWas(ConfigNode ship, ConfigNode stored)
        {
            Assert.Equal("LANDED", ship.GetValue("sit"));
            Assert.Equal("True", ship.GetValue("landed"));
            Assert.Equal("True", ship.GetValue("skipGroundPositioning"));
            Assert.Equal("True", ship.GetValue("skipGroundPositioningForDroppedPart"));
            foreach (string key in new[] { "lat", "lon", "alt" })
                Assert.Equal(stored.GetValue(key), ship.GetValue(key));
            Assert.True(VesselSnapshotOps.TryValidateFiniteOrbitMetadata(ship, out string reason), reason);
            Assert.Equal("1", ship.GetNode("ORBIT").GetValue("REF"));
        }

        // NaN is what the flight stored; the second row is the same split with the eccentricity
        // rounded just below 1, which loads and then flies west at the ground's speed.
        [Theory]
        [InlineData("NaN", "1")]
        [InlineData("300035.41", "0.99999999999999989")]
        public void ShipReleasedOnThePad_IsHeldWhereItWasReleased(string sma, string ecc)
        {
            RewindInvoker.ReFlySaveScrubResult result = Scrub(1, Station(), PadShip(), Stand(sma, ecc));

            Assert.True(result.Applied);
            Assert.Equal(1, result.OrbitsRepaired);
            Assert.Null(Loaded(PadShipPid));
            AssertHeldWhereItWas(Loaded(StandPid), Stand());
            Assert.Equal("300818.070529658", Loaded(StandPid).GetNode("ORBIT").GetValue("SMA"));
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains("[Rewind]")
                && l.Contains("ship held in place as LANDED") && l.Contains("pid=3072729675"));
            Assert.Contains(logLines, l => l.Contains("Re-Fly save scrub applied") && l.Contains("orbitsRepaired=1"));
        }

        [Fact]
        public void PadShipStoredWithANaNOrbit_IsLeftAlone_AndTheStandGetsTheSurfaceOrbit()
        {
            Scrub(0, PadShip("NaN", "1"), Stand());
            Assert.Equal("PRELAUNCH", Loaded(PadShipPid).GetValue("sit"));
            Assert.Equal("NaN", Loaded(PadShipPid).GetNode("ORBIT").GetValue("SMA"));

            Scrub(1, PadShip("NaN", "1"), Stand());
            AssertHeldWhereItWas(Loaded(StandPid), Stand());
            Assert.True(VesselSnapshotOps.HasCanonicalSurfaceOrbitForBody(Loaded(StandPid), 1));
        }

        [Fact]
        public void ShipsWithAUsableOrbit_AreNotTouched()
        {
            RewindInvoker.ReFlySaveScrubResult result = Scrub(1, Station(), PadShip(), Stand("310000", "0.95"));

            Assert.Equal(0, result.OrbitsRepaired);
            Assert.Equal("FLYING", Loaded(StandPid).GetValue("sit"));
            Assert.Equal("310000", Loaded(StandPid).GetNode("ORBIT").GetValue("SMA"));
            Assert.Equal("ORBITING", Loaded(StationPid).GetValue("sit"));
        }

        // Debris of the split is in no slot, so the scrub keeps it as an unrelated vessel.
        [Fact]
        public void DebrisOfTheSplit_IsRepairedToo_WhenTheShipIsReFlown()
        {
            ConfigNode debris = Vessel(901u, "FLYING", false, "-0.0973", "-74.5576", "71", "NaN", "1");
            RewindInvoker.ReFlySaveScrubResult result = Scrub(0, PadShip(), Stand(), debris);

            Assert.True(result.Applied);
            Assert.Equal(1, result.OrbitsRepaired);
            Assert.Equal("LANDED", Loaded(901u).GetValue("sit"));
        }

        [Theory]
        [InlineData("-0.0973", "-72.0", "1")]  // far from the pad
        [InlineData("-0.0973", "-74.5576", "2")] // on another body
        public void AShipThatIsNotPartOfTheSplit_IsNeverHeld(string lat, string lon, string body)
        {
            ConfigNode other = Vessel(902u, "FLYING", false, lat, lon, "5000", "NaN", "1", body);
            RewindInvoker.ReFlySaveScrubResult result = Scrub(0, PadShip(), Stand(), other);

            Assert.True(result.Applied);
            Assert.Equal(0, result.OrbitsRepaired);
            Assert.Equal("FLYING", Loaded(902u).GetValue("sit"));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("pid=902"));
        }

        // A split of a packed ship in flight: the ground's velocity would be wrong for it, and
        // stock would remove the ship, so the Re-Fly is refused before the load.
        [Fact]
        public void SelectedShipThatCannotBeRepaired_RefusesTheReFlyBeforeTheLoad()
        {
            ConfigNode parent = Vessel(PadShipPid, "FLYING", false, "-0.0973", "-74.5576", "9000", "310000", "0.95");
            Assert.False(Scrub(1, parent, Stand()).Applied);
            Assert.Equal("NaN", Loaded(StandPid).GetNode("ORBIT").GetValue("SMA"));

            Assert.True(Scrub(1, parent, Stand("300035.41", "0.99999999999999989")).Applied);
            Assert.Equal("FLYING", Loaded(StandPid).GetValue("sit"));
        }

        [Fact]
        public void AMissingOrbitOrKey_IsNotJudged()
        {
            Assert.Null(RewindPointOrbitRepair.DescribeUnusableOrbit(null, out bool nonFinite));
            Assert.False(nonFinite);
            Assert.Null(RewindPointOrbitRepair.DescribeUnusableOrbit(new ConfigNode("ORBIT"), out nonFinite));
            Assert.False(nonFinite);
        }

        [Theory]
        [InlineData("300818.070529658", "0.99479854921927835", null)] // at rest on Kerbin
        [InlineData("-2500000", "1.3", null)]                         // an escape
        [InlineData("0", "1", "through-the-centre")]
        [InlineData("Infinity", "1", "non-finite(SMA)")]
        public void DescribeUnusableOrbit_ReadsTheConic(string sma, string ecc, string expected)
        {
            Assert.Equal(expected, RewindPointOrbitRepair.DescribeUnusableOrbit(
                Stand(sma, ecc).GetNode("ORBIT"), out bool nonFinite));
            Assert.Equal(sma == "Infinity", nonFinite);
        }
    }
}
