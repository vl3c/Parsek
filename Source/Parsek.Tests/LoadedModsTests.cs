using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one lookup of a loaded mod by its name (todo MOD-UPDATE-CHECK-AT-START). KSP overwrites
    /// <c>LoadedAssembly.name</c> with the KSPAssembly name, so a mod answers to that one and to its DLL's.
    /// </summary>
    [Collection("Sequential")]
    public class LoadedModsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public LoadedModsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            LoadedMods.AllForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal static void Load(params (string name, string dll)[] mods)
            => LoadedMods.AllForTesting = () => mods.Select(m => new LoadedMod
            {
                name = m.name, dllName = m.dll, assembly = typeof(LoadedModsTests).Assembly,
            }).ToList();

        // name and dllName as the real DLLs give them (read 2026-12-26).
        public static IEnumerable<object[]> RealMods => new[]
        {
            new object[] { FlightRecorder.PersistentRotationAssemblyNames, "Persistent Rotation Upgraded", "PersistentRotationUpgraded", true },
            new object[] { FlightRecorder.PersistentRotationAssemblyNames, "SomethingElse", "PersistentRotationUpgraded", true },
            new object[] { FlightRecorder.PersistentRotationAssemblyNames, "PersistentRotation", "PersistentRotation", true },
            new object[] { FlightRecorder.PersistentRotationAssemblyNames, "PersistentRotationX", "XPersistentRotation", false },
            new object[] { FarWatchTerrainReset.ParallaxAssemblies, "Parallax", "ParallaxContinued", true },
            new object[] { FarWatchTerrainReset.ParallaxAssemblies, "SomethingElse", "ParallaxContinued", true },
            new object[] { FarWatchTerrainReset.ParallaxAssemblies, "Kopernicus", "Kopernicus", false },
            new object[] { GhostAeroFx.StockAeroFxReplacementAssemblies, "Firefly", "Firefly", true },
            new object[] { GhostAeroFx.StockAeroFxReplacementAssemblies, "firefly", null, true },
            new object[] { GhostAeroFx.StockAeroFxReplacementAssemblies, "FireflyAPI", "FireflyAPI", false },
            new object[] { GhostAeroFx.StockAeroFxReplacementAssemblies, "FireflyInstallChecker", "FireflyInstallChecker", false },
            new object[] { new[] { StageRecoveryCompat.AssemblyName }, "stagerecovery", "StageRecovery", true },
            new object[] { new[] { StageRecoveryCompat.AssemblyName }, "StageRecoveryPlus", "RecoveryController", false },
            new object[] { new[] { WaterfallCompat.AssemblyName }, "Something", "Waterfall", true },
            new object[] { new[] { ScanSatProgressAdapter.AssemblyName }, "SCANsat", "SCANsat", true },
            new object[] { new[] { ScanSatProgressAdapter.AssemblyName }, "SCANsat.Unity", "SCANsat.Unity", false },
            new object[] { new[] { ScanSatProgressAdapter.AssemblyName }, null, null, false },
        };

        [Theory]
        [MemberData(nameof(RealMods))]
        public void AMod_IsFoundByEitherOfItsNames(string[] names, string name, string dll, bool expected)
        {
            Load(("Assembly-CSharp", "Assembly-CSharp"), (name, dll));
            Assert.Equal(expected, LoadedMods.IsLoaded(names));
            Assert.Equal(expected ? name : null, LoadedMods.Find(names)?.name);
        }

        [Fact]
        public void StageRecovery_IsReadThroughIt()
        {
            Assert.False(StageRecoveryCompat.IsStageRecoveryLoaded());
            Load(("StageRecovery", "StageRecovery"));
            Assert.True(StageRecoveryCompat.IsStageRecoveryLoaded());
        }

        // catches: the old line, which said "not loaded" of a mod that is there and renamed a type.
        [Fact]
        public void AMissingType_IsNotAMissingMod()
        {
            Load();
            Assert.False(Parsek.Patches.ResearchBodiesCompat.IsLoaded("Hook"));
            Assert.Contains(logLines, l => l.Contains("ResearchBodies not loaded - Hook"));

            ParsekLog.ResetRateLimitsForTesting();
            Load(("ResearchBodies", "ResearchBodies"));
            Assert.False(Parsek.Patches.ResearchBodiesCompat.IsLoaded("Hook"));
            Assert.Contains(logLines, l => l.Contains(
                "ResearchBodies is loaded but has no type ResearchBodies.ResearchBodiesController - Hook"));
            Assert.Null(ResearchBodiesLive.TryBind());
            Assert.Contains(logLines, l => l.Contains("[WARN][ResearchBodies]") && l.Contains("missing: a type"));
        }

        // A second scan of the loaded assemblies matches names its own way again.
        [Fact]
        public void NothingElseScansTheLoadedAssemblies()
        {
            string root = Path.Combine(FixtureCorpus.RepoRoot(), "Source", "Parsek");
            string[] scans = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains("InGameTests") && SourceTextCache.ReadAllText(f).Contains("AssemblyLoader.loadedAssemblies")
                    && SourceScanText.ReadCode(f).Contains("AssemblyLoader.loadedAssemblies"))
                .Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            // ParsekHarmony reads where Parsek's own DLL sits. The first two race files read every plugin's
            // folder and version for the list the players compare, which LoadedMods does not hold;
            // the third looks for a planet mod by name.
            Assert.Equal(new[]
            {
                "LoadedMods.cs", "ParsekHarmony.cs", "RaceInstallFacts.cs", "RaceModProbe.cs", "RaceSitesWorld.Kerbin.cs",
            }, scans);
        }
    }
}
