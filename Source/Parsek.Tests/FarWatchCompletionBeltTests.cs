using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Contracts;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The far-watch completion belt (todo FAR-WATCH-MOD-CONTRACT-GOALS-ON-THE-DRONE,
    /// design-far-watch.md 10.1): while the camera drone is the active vessel a parameter
    /// completes only when its class is on the stock allowlist.
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchCompletionBeltTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public FarWatchCompletionBeltTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
        }

        private const string ModGroup = "ContractConfigurator.Parameters.VesselParameterGroup";

        [Fact]
        public void TheTwoListsClassifyAllFortyNineStockClassesOnce()
        {
            var allowed = FarWatchFencePolicy.CompletionWithoutActiveVesselTypeNames;
            var polled = FarWatchFencePolicy.PolledParameterTypeNames;
            Assert.Equal(31, allowed.Length);
            Assert.Equal(allowed.Length, new HashSet<string>(allowed).Count);
            Assert.Empty(allowed.Intersect(polled));
            Assert.Equal(FarWatchFencePolicy.StockParameterClassCount, allowed.Length + polled.Length);
        }

        [Fact]
        public void EveryStockSubclassInTheGameAssemblyIsOnExactlyOneList()
        {
            Type[] types;
            try
            {
                types = typeof(ContractParameter).Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t != null).ToArray();
            }
            var stock = types
                .Where(DerivesFromContractParameter)
                .Select(t => t.FullName)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToList();
            var listed = new HashSet<string>(FarWatchFencePolicy.CompletionWithoutActiveVesselTypeNames
                .Concat(FarWatchFencePolicy.PolledParameterTypeNames));
            Assert.Equal(FarWatchFencePolicy.StockParameterClassCount, stock.Count);
            Assert.Empty(stock.Where(n => !listed.Contains(n)));
            Assert.Empty(listed.Where(n => !stock.Contains(n)));
        }

        // Walks the base chain per type: a type whose base or fields name an assembly the
        // reference set lacks (KSPTrackIR) throws on load and cannot be a parameter class.
        private static bool DerivesFromContractParameter(Type t)
        {
            try
            {
                for (Type b = t.BaseType; b != null; b = b.BaseType)
                    if (b == typeof(ContractParameter))
                        return true;
            }
            catch (TypeLoadException) { }
            catch (System.IO.FileNotFoundException) { }
            return false;
        }

        [Fact]
        public void NoDrone_AllowsEveryClass()
        {
            Assert.Equal(FarWatchCompletionVerdict.AllowNoDrone,
                FarWatchFencePolicy.DecideParameterCompletion(ModGroup, false, false));
            Assert.Equal(FarWatchCompletionVerdict.AllowNoDrone,
                FarWatchFencePolicy.DecideParameterCompletion("Contracts.Parameters.ReachBiome", false, false));
        }

        [Theory]
        [InlineData("Contracts.Parameters.AcquireCrew")]
        [InlineData("Contracts.Parameters.AcquirePart")]
        [InlineData("Contracts.Parameters.ReachSituation")]
        [InlineData("Contracts.Parameters.RecoverKerbal")]
        [InlineData("Contracts.Parameters.OR")]
        [InlineData("FinePrint.Contracts.Parameters.ProgressTrackingParameter")]
        [InlineData("FinePrint.Contracts.Parameters.CometDetectionParameter")]
        [InlineData("SentinelMission.SentinelParameter")]
        [InlineData("Expansions.Serenity.Contracts.CollectDeployedScience")]
        public void DroneActive_AllowsStockClassesJudgedWithoutTheActiveVessel(string typeName)
        {
            Assert.Equal(FarWatchCompletionVerdict.AllowStockWithoutActiveVessel,
                FarWatchFencePolicy.DecideParameterCompletion(typeName, true, false));
        }

        [Theory]
        [InlineData("Contracts.Parameters.ReachBiome")]
        [InlineData("FinePrint.Contracts.Parameters.SpecificOrbitParameter")]
        [InlineData("FinePrint.Contracts.Parameters.StationaryPointParameter")]
        public void DroneActive_RefusesStockPolledClasses(string typeName)
        {
            Assert.Equal(FarWatchCompletionVerdict.RefuseStockPolled,
                FarWatchFencePolicy.DecideParameterCompletion(typeName, true, false));
        }

        [Theory]
        [InlineData(ModGroup)]
        [InlineData("ContractConfigurator.Parameters.ReachState")]
        [InlineData("MyMod.ReachSituationExtended")]
        [InlineData("contracts.parameters.reachsituation")]
        [InlineData("")]
        [InlineData(null)]
        public void DroneActive_RefusesAnyUnknownClass(string typeName)
        {
            Assert.Equal(FarWatchCompletionVerdict.RefuseUnknownClass,
                FarWatchFencePolicy.DecideParameterCompletion(typeName, true, false));
        }

        [Fact]
        public void AlreadyComplete_IsLeftToStock()
        {
            Assert.Equal(FarWatchCompletionVerdict.AllowAlreadyComplete,
                FarWatchFencePolicy.DecideParameterCompletion(ModGroup, true, true));
        }

        [Fact]
        public void OnlyTheTwoRefusalsRefuse()
        {
            foreach (FarWatchCompletionVerdict v in Enum.GetValues(typeof(FarWatchCompletionVerdict)))
            {
                bool expected = v == FarWatchCompletionVerdict.RefuseStockPolled
                    || v == FarWatchCompletionVerdict.RefuseUnknownClass;
                Assert.Equal(expected, FarWatchFencePolicy.IsRefused(v));
            }
        }

        [Fact]
        public void RefusedUnknownClass_LogsInfoNamingTheClass()
        {
            FarWatchFencePolicy.LogCompletionRefused(ModGroup, FarWatchCompletionVerdict.RefuseUnknownClass, 4242u);
            Assert.Contains(logLines, l => l.Contains("[INFO][FarWatchFence]")
                && l.Contains("contract parameter completion refused class=" + ModGroup)
                && l.Contains("verdict=RefuseUnknownClass") && l.Contains("dronePid=4242")
                && l.Contains("not failed"));
        }

        [Fact]
        public void RefusedStockPolledClass_LogsWarn()
        {
            FarWatchFencePolicy.LogCompletionRefused("Contracts.Parameters.ReachBiome",
                FarWatchCompletionVerdict.RefuseStockPolled, 7u);
            Assert.Contains(logLines, l => l.Contains("[WARN][FarWatchFence]")
                && l.Contains("class=Contracts.Parameters.ReachBiome") && l.Contains("verdict=RefuseStockPolled"));
        }

        [Fact]
        public void Lines_AreInvariant()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                string line = FarWatchFencePolicy.FormatCompletionRefused(ModGroup,
                    FarWatchCompletionVerdict.RefuseUnknownClass, 1234567u);
                Assert.Contains("dronePid=1234567:", line);
                Assert.Contains("class=?", FarWatchFencePolicy.FormatCompletionRefused(null,
                    FarWatchCompletionVerdict.RefuseUnknownClass, 1u));
                Assert.Contains("class=" + ModGroup, FarWatchFencePolicy.FormatCompletionAllowed(ModGroup));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }
    }

    /// <summary>The belt's prefix keeps its wiring (read as source: the prefix needs live KSP).</summary>
    public class FarWatchCompletionBeltWiringTests
    {
        private static string Source()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(root,
                "Source", "Parsek", "Patches", "FarWatchCareerFencePatches.cs")));
        }

        [Fact]
        public void ThePrefixTargetsSetCompleteAndAsksThePolicy()
        {
            string src = Source();
            int start = src.IndexOf("internal static class FarWatchParameterCompletionBeltPatch", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = src.IndexOf("internal static class FarWatchFenceTargets", start, StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            Assert.Contains("typeof(ContractParameter), \"SetComplete\", Type.EmptyTypes", body);
            Assert.Contains("FarWatchFencePolicy.DecideParameterCompletion(", body);
            Assert.Contains("__instance.State == ParameterState.Complete", body);
            Assert.Contains("FarWatchFencePolicy.LogCompletionRefused(", body);
            Assert.Contains("return false;", body);
            Assert.DoesNotContain("SetFailed", body);
        }
    }
}
