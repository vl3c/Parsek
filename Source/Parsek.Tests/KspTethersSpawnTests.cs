using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The safety line of a kerbal Parsek puts back (<see cref="KspTethersSpawn"/>).</summary>
    [Collection("Sequential")]
    public class KspTethersSpawnTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private static readonly Dictionary<uint, uint> None = new Dictionary<uint, uint>();

        public KspTethersSpawnTests() => ParsekLog.TestSinkForTesting = line => logLines.Add(line);

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Kerbal(out ConfigNode line, string held = "True")
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            ConfigNode other = part.AddNode("MODULE");
            other.AddValue("name", "KerbalEVA");
            other.AddValue("tethered", "True");
            line = part.AddNode("MODULE");
            line.AddValue("name", "ModuleKerbalTether");
            line.AddValue("tethered", held);
            if (held == "True")
            {
                line.AddValue("anchorPid", "11");
                line.AddValue("anchorFlightId", "500");
                line.AddValue("ropeLength", "4");
            }
            return vessel;
        }

        private static int Remap(ConfigNode vessel, Dictionary<uint, uint> world, Dictionary<uint, List<uint>> same = null,
            Dictionary<uint, uint> uids = null, Dictionary<uint, uint> pids = null)
            => KspTethersSpawn.RemapLines(vessel, uids ?? None, pids ?? None,
                uid => same != null && same.TryGetValue(uid, out List<uint> s) ? s : new List<uint>(),
                uid => world.TryGetValue(uid, out uint pid) ? pid : 0u);

        [Fact]
        public void TheRecordedShipIsStillThere_TheLineStaysOnItsPart()
        {
            // Its craft-baked persistentId was changed since (another launch took it): the flightID decides.
            ConfigNode vessel = Kerbal(out ConfigNode line);
            Assert.Equal(1, Remap(vessel, new Dictionary<uint, uint> { [500] = 77, [501] = 11 }));
            Assert.Equal("True", line.GetValue("tethered"));
            Assert.Equal("77", line.GetValue("anchorPid"));
            Assert.Equal("500", line.GetValue("anchorFlightId"));
            Assert.Equal("4", line.GetValue("ropeLength"));
            Assert.Contains(logLines, l => l.Contains("[KspTethers]") && l.Contains("is clipped to its part: pid=11->77 uid=500->500"));
        }

        [Fact]
        public void TheShipWasPutBackToo_TheLineGoesToThePartItBecame()
        {
            ConfigNode vessel = Kerbal(out ConfigNode line);
            Assert.Equal(1, Remap(vessel, new Dictionary<uint, uint> { [902] = 78 },
                new Dictionary<uint, List<uint>> { [500] = new List<uint> { 901, 902 } }));
            Assert.Equal("78", line.GetValue("anchorPid"));
            Assert.Equal("902", line.GetValue("anchorFlightId"));
        }

        [Fact]
        public void OnlyANewLaunchOfTheSameCraftIsThere_TheLineIsLetGo()
        {
            ConfigNode vessel = Kerbal(out ConfigNode line);
            Assert.Equal(0, Remap(vessel, new Dictionary<uint, uint> { [600] = 11 }));
            Assert.Equal("False", line.GetValue("tethered"));
            Assert.Equal("True", vessel.GetNodes("PART")[0].GetNodes("MODULE")[0].GetValue("tethered"));
            Assert.Contains(logLines, l => l.Contains("[KspTethers]") && l.Contains("is let go") && l.Contains("pid=11 uid=500"));
        }

        [Fact]
        public void APartOfTheSpawningVesselItselfTakesItsNewIds()
        {
            ConfigNode vessel = Kerbal(out ConfigNode line);
            Assert.Equal(1, Remap(vessel, None, null, new Dictionary<uint, uint> { [500] = 700 },
                new Dictionary<uint, uint> { [11] = 12 }));
            Assert.Equal("12", line.GetValue("anchorPid"));
            Assert.Equal("700", line.GetValue("anchorFlightId"));
        }

        [Fact]
        public void NoLineNoChange()
        {
            ConfigNode vessel = Kerbal(out ConfigNode line, "False");
            Assert.Equal(0, Remap(vessel, None));
            Assert.False(line.HasValue("anchorPid"));
            Assert.Equal(0, Remap(null, None));
            Assert.Empty(logLines);
        }
    }
}
