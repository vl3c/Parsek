using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo KOE-STRIPS-GHOST-PART-TEXTURES: before a ghost takes a part's materials, Parsek asks the game
    /// database for the textures a mod unloaded. When it asks, for which, and what it says.
    /// </summary>
    [Collection("Sequential")]
    public class EmptiedPartTexturesTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> asked = new List<string>();

        public EmptiedPartTexturesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
        }

        public void Dispose()
        {
            LoadedMods.AllForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        private static void Load(string dllName)
            => LoadedMods.AllForTesting = () => new List<LoadedMod> { new LoadedMod { name = dllName, dllName = dllName } };

        [Theory]
        [InlineData("0_KOE.RuntimeRouter", true)]
        [InlineData("KOE.StockTextureResidency", true)]
        [InlineData("KSPCommunityFixes", false)]
        [InlineData("KOE.PotatoFxaa", false)]
        public void TheUnloaderIsKnownByItsDll(string dllName, bool expected)
        {
            Load(dllName);
            Assert.Equal(expected, EmptiedPartTextures.IsUnloaderLoaded());
        }

        [Fact]
        public void WithoutTheModNothingIsRead()
        {
            Load("KSPCommunityFixes");
            EmptiedPartTextures.ReadIfUnloaderLoaded();
            Assert.Contains(logLines, l => l.Contains("[PartTextures]") && l.Contains("nothing read"));
        }

        [Fact]
        public void EachEmptyTextureIsAskedForOnce()
        {
            string[] urls = { "a", "b", "a", "c" };
            var empty = new HashSet<int> { 0, 2, 3 };
            int count = EmptiedPartTextures.AskForEmptied(urls.Length, i => empty.Contains(i), i => urls[i],
                url =>
                {
                    asked.Add(url);
                    empty.RemoveWhere(i => urls[i] == url);
                }, "part", out int left);
            Assert.Equal(new[] { "a", "c" }, asked);
            Assert.Equal(2, count);
            Assert.Equal(0, left);
        }

        [Fact]
        public void APartWithAllItsTexturesAsksForNothing()
        {
            int count = EmptiedPartTextures.AskForEmptied(3, i => false, i => "a", asked.Add, "part", out int left);
            Assert.Empty(asked);
            Assert.Equal(0, count);
            Assert.Equal(0, left);
        }

        [Fact]
        public void ASlotThatStaysEmptyIsCounted()
        {
            string[] urls = { "a", "a", "b" };
            int count = EmptiedPartTextures.AskForEmptied(urls.Length, i => i < 2, i => urls[i], asked.Add, "part", out int left);
            Assert.Equal(new[] { "a" }, asked);
            Assert.Equal(1, count);
            Assert.Equal(2, left);
        }

        [Fact]
        public void ARequestThatThrowsCostsOnlyItsTexture()
        {
            string[] urls = { "bad", "good" };
            var empty = new HashSet<int> { 0, 1 };
            int count = EmptiedPartTextures.AskForEmptied(urls.Length, i => empty.Contains(i), i => urls[i], url =>
            {
                if (url == "bad") throw new InvalidOperationException("changed on disk");
                empty.Remove(1);
            }, "mk1pod", out int left);
            Assert.Equal(2, count);
            Assert.Equal(1, left);
            Assert.Contains(logLines, l => l.Contains("[WARN][PartTextures]") && l.Contains("'bad'") && l.Contains("mk1pod")
                && l.Contains("changed on disk"));
        }

        [Fact]
        public void BeforeAnythingWasReadAGhostBuildAsksForNothing()
        {
            EmptiedPartTextures.Forget();
            EmptiedPartTextures.AskFor(null, "part");
            Assert.DoesNotContain(logLines, l => l.Contains("[PartTextures]"));
        }

        [Fact]
        public void TheGhostBuildAsksBeforeItReadsThePrefab()
        {
            string code = SourceScanText.ReadCode(GhostBuilderPath());
            int method = code.IndexOf("private static bool AddPartVisuals(", StringComparison.Ordinal);
            int ask = code.IndexOf("EmptiedPartTextures.AskFor(prefab", method, StringComparison.Ordinal);
            int procedural = code.IndexOf("ProceduralPartCopy.ResolveForGhost(prefab", method, StringComparison.Ordinal);
            Assert.True(method > 0 && ask > method && ask < procedural);
        }

        private static string GhostBuilderPath() => System.IO.Path.GetFullPath(System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
            "Source", "Parsek", "Ghost", "GhostVisualBuilder.cs"));
    }
}
