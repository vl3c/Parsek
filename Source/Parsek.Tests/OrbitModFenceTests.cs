using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Mods that lower or remove the vessels of the map leave replays alone, and only Parsek
    /// removes a replay (todo ORBIT-DECAY-MODS-MOVE-REPLAYS). The stand-ins carry the method
    /// shapes of Space Weather and Atmospheric Orbital Decay 3.1.0, Orbital Keeper 2.3.3 and
    /// Orbital Decay - Next 1.0.0.
    /// </summary>
    [Collection("Sequential")]
    public class OrbitModFenceTests : IDisposable
    {
        private const uint GhostPid = 4100u;
        private const uint DronePid = 4200u;
        private const uint ShipPid = 4300u;

        private readonly List<string> logLines = new List<string>();
        private double clock = 1000.0;

        public OrbitModFenceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.ClockOverrideForTesting = () => clock;
            GhostMapPresence.ResetForTesting();
            CameraDroneIdentity.Clear("test");
            GhostMapPresence.ghostMapVesselPids.Add(GhostPid);
            CameraDroneIdentity.SetDrone(DronePid, Guid.NewGuid());
            logLines.Clear();
        }

        public void Dispose()
        {
            CameraDroneIdentity.Clear("test");
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Vessel VesselWithPid(uint pid)
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            v.persistentId = pid;
            return v;
        }

#pragma warning disable IDE0051, IDE0060
        private class SpaceWeatherShape { private bool IsValidVessel(Vessel v) => true; }

        private class KeeperModuleShape { public static bool IsValidOrbitForKeeping(Vessel vessel) => true; }

        private class KeeperListShape { private static bool IsFleetVesselEligible(Vessel vessel) => true; }

        private static class NextShape { private static bool ShouldExemptVessel(Vessel vessel) => false; }

        // A later version of the mod that answers something else.
        private class ChangedShape { private int IsValidVessel(Vessel v) => 1; }
#pragma warning restore IDE0051, IDE0060

        private static Type AllMods(string name)
        {
            switch (name)
            {
                case OrbitModFence.SpaceWeatherType: return typeof(SpaceWeatherShape);
                case OrbitModFence.OrbitalKeeperModuleType: return typeof(KeeperModuleShape);
                case OrbitModFence.OrbitalKeeperListType: return typeof(KeeperListShape);
                case "OrbitalDecay.DecayCalculator": return typeof(NextShape);
                default: return null;
            }
        }

        [Fact]
        public void EveryGateResolves_OnTheHookThatLeavesAVesselAlone()
        {
            Assert.Equal(new[] { "IsValidVessel", "IsValidOrbitForKeeping", "IsFleetVesselEligible" },
                OrbitModFence.Resolve(false, AllMods).Select(m => m.Name).ToArray());
            Assert.Equal(new[] { "ShouldExemptVessel" },
                OrbitModFence.Resolve(true, AllMods).Select(m => m.Name).ToArray());
            Assert.DoesNotContain(logLines, l => l.Contains("was not found"));
        }

        [Fact]
        public void WithoutTheMods_NothingIsHooked_AndNothingIsLogged()
        {
            Assert.Empty(OrbitModFence.Resolve(false, _ => null));
            Assert.Empty(OrbitModFence.Resolve(true, _ => null));
            Assert.Empty(logLines);
        }

        [Fact]
        public void AChangedMod_IsNamedInTheLog_AndNotHooked()
        {
            Assert.Empty(OrbitModFence.Resolve(false,
                n => n == OrbitModFence.SpaceWeatherType ? typeof(ChangedShape) : null));
            Assert.Contains(logLines, l => l.Contains("[WARN][OrbitMods]")
                && l.Contains(OrbitModFence.SpaceWeather) && l.Contains("IsValidVessel was not found"));
        }

        [Theory]
        [InlineData(GhostPid, true)]
        [InlineData(DronePid, true)]
        [InlineData(ShipPid, false)]
        public void AReplayIsLeftAlone_ARealShipIsTheMods(uint pid, bool parseks)
        {
            Vessel v = VesselWithPid(pid);
            bool refused = true;
            Assert.Equal(!parseks, GhostOrbitModRefusePatch.Prefix(v, ref refused));
            Assert.Equal(!parseks, refused);
            bool exempt = false;
            Assert.Equal(!parseks, GhostOrbitModExemptPatch.Prefix(v, ref exempt));
            Assert.Equal(parseks, exempt);
        }

        [Fact]
        public void NoVessel_GoesToTheMod()
        {
            bool answer = true;
            Assert.True(GhostOrbitModRefusePatch.Prefix(null, ref answer));
            Assert.True(answer);
        }

        [Theory]
        // ghost, drone, Parsek removing, root part dying -> refused
        [InlineData(true, false, false, false, true)]
        [InlineData(true, false, true, false, false)]
        [InlineData(false, true, false, false, true)]
        [InlineData(false, true, true, false, false)]
        [InlineData(false, true, false, true, false)]
        [InlineData(false, false, false, false, false)]
        [InlineData(false, false, true, false, false)]
        public void Die_IsRefusedOnlyForAReplayAndOnlyToOthers(
            bool ghost, bool drone, bool removing, bool rootDying, bool refused)
        {
            Assert.Equal(refused, GhostVesselDiePatch.ShouldRefuse(ghost, drone, removing, rootDying));
        }

        [Fact]
        public void ARefusedCall_IsLoggedOncePerMod_AndLooksTheCallerUpRarely()
        {
            int lookups = 0;
            Func<string> decay = () => { lookups++; return "DecayMod"; };
            for (int i = 0; i < 1000; i++)
            {
                GhostVesselDiePatch.NoteRefused(GhostPid, "Station", decay);
                clock += 0.02;
            }
            Assert.Equal(1, lookups);
            clock += 1000.0;
            GhostVesselDiePatch.NoteRefused(GhostPid, "Station", decay);
            clock += 1000.0;
            GhostVesselDiePatch.NoteRefused(GhostPid, "Station", () => "OtherMod");

            string[] refused = logLines.Where(l => l.Contains("Vessel.Die refused")).ToArray();
            Assert.Equal(2, refused.Length);
            Assert.Contains("[INFO][GhostMap]", refused[0]);
            Assert.Contains("pid=4100 'Station' caller=DecayMod", refused[0]);
            Assert.Contains("caller=OtherMod", refused[1]);
        }

        [Fact]
        public void TheCaller_IsTheFirstAssemblyOutsideTheRuntime()
        {
            Assert.Equal(typeof(OrbitModFenceTests).Assembly.GetName().Name,
                GhostVesselDiePatch.CallerAssembly(new StackTrace(false)));
            Assert.Null(GhostVesselDiePatch.CallerAssembly(null));
        }

        // Without the row for Vessel.Die itself every mod is logged as Assembly-CSharp, once for all of them.
        [Fact]
        public void TheRefusedCallsOwnFrames_AreNotTheCaller()
        {
            Assert.True(GhostVesselDiePatch.IsOwnFrame(typeof(Vessel), "Die"));
            Assert.True(GhostVesselDiePatch.IsOwnFrame(typeof(Vessel), "DMD<Vessel::Die>"));
            Assert.True(GhostVesselDiePatch.IsOwnFrame(typeof(GhostVesselDiePatch), "Prefix"));
            Assert.True(GhostVesselDiePatch.IsOwnFrame(null, null));
            Assert.False(GhostVesselDiePatch.IsOwnFrame(typeof(Vessel), "CheckKill"));
            Assert.False(GhostVesselDiePatch.IsOwnFrame(typeof(OrbitModFenceTests), "Die"));
        }

        // A Die() of our own outside the scope would be refused and the markers would pile up.
        [Fact]
        public void EveryRemovalOfAReplayRunsInsideTheTeardownScope()
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek");
            string[] files = Directory.GetFiles(Path.Combine(root, "Ghost"), "GhostMapPresence*.cs")
                .Concat(new[] { Path.Combine(root, "Controllers", "CameraDrone.cs") }).ToArray();
            int checkedSites = 0;
            foreach (string file in files)
            {
                string code = SourceScanText.ReadCode(file);
                // The one removal whose scope its caller opens.
                code = Regex.Replace(code, @"\bDieGhostVesselsForRemoveAll\(vessels, reason\)", "vessels.Die()");
                foreach (Match m in Regex.Matches(code, @"\.Die\(\)"))
                {
                    int open = code.LastIndexOf("BeginGhostTeardown();", m.Index, StringComparison.Ordinal);
                    int close = code.LastIndexOf("EndGhostTeardown();", m.Index, StringComparison.Ordinal);
                    int method = code.LastIndexOf(" static ", m.Index, StringComparison.Ordinal);
                    bool inHelper = code.IndexOf("DieGhostVesselsForRemoveAll(", method, StringComparison.Ordinal) is int h
                        && h >= 0 && h < m.Index;
                    Assert.True(inHelper || (open > close && open > method),
                        Path.GetFileName(file) + ": a Die() outside BeginGhostTeardown at offset " + m.Index);
                    checkedSites++;
                }
            }
            Assert.Equal(8, checkedSites);
        }
    }
}
