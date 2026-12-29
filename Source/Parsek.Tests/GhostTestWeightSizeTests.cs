using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The size of a resized NRAP test weight (<see cref="GhostTestWeightSize"/>): what the ghost
    /// builder, the splash box, the spawn bounds and the parity sweep make of the saved module.</summary>
    [Collection("Sequential")]
    public class GhostTestWeightSizeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostTestWeightSizeTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Part(string diameter, string height, string pid = "7")
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "kerbnraptest");
            part.AddValue("persistentId", pid);
            ConfigNode m = part.AddNode("MODULE");
            m.AddValue("name", "ModuleTestWeight");
            if (diameter != null) m.AddValue("baseDiameter", diameter);
            if (height != null) m.AddValue("height", height);
            m.AddValue("top", "1.75");
            return part;
        }

        [Theory]
        [InlineData("2.5", "1", 1f, 1f)]
        [InlineData("5", "0.5", 2f, 0.5f)]
        [InlineData("1.25", "2.5", 0.5f, 2.5f)]
        [InlineData("3.75", null, 1.5f, 1f)]
        [InlineData(null, "3", 1f, 3f)]
        public void TheWidthFollowsTheDiameterAndTheHeightItsOwnNumber(string diameter, string height, float width, float high)
        {
            Vector3 size = GhostTestWeightSize.Resolve(Part(diameter, height));
            Assert.Equal(width, size.x, 1e-5f);
            Assert.Equal(high, size.y, 1e-5f);
            Assert.Equal(width, size.z, 1e-5f);
            Assert.DoesNotContain(logLines, l => l.Contains("rejected"));
        }

        [Theory]
        [InlineData("0", "1")]
        [InlineData("-5", "1")]
        [InlineData("2.5", "NaN")]
        [InlineData("Infinity", "1")]
        [InlineData("1E-45", "1")]
        [InlineData("wide", "1")]
        [InlineData("2.5", "")]
        public void ASizeNoWeightCanHaveKeepsThePrefabSizeAndIsLoggedOnce(string diameter, string height)
        {
            ConfigNode part = Part(diameter, height);
            Assert.Equal(1f, GhostTestWeightSize.LargestFactor(GhostTestWeightSize.Resolve(part)));
            GhostTestWeightSize.Resolve(part);
            Assert.Single(logLines, l => l.Contains("[GhostVisual]") && l.Contains("'kerbnraptest' pid=7")
                && l.Contains("ModuleTestWeight size rejected"));
        }

        [Fact]
        public void APartWithoutTheModuleIsLeftAlone()
        {
            var part = new ConfigNode("PART");
            part.AddNode("MODULE").AddValue("name", "ModuleCommand");
            Assert.Equal(1f, GhostTestWeightSize.LargestFactor(GhostTestWeightSize.Resolve(part)));
            Assert.Equal(1f, GhostTestWeightSize.LargestFactor(GhostTestWeightSize.Resolve(null)));
            Assert.Empty(logLines);
        }

        [Fact]
        public void TheSplashBoxTakesEachAxisAndTheSpawnBoundsTheLargest()
        {
            GhostPlaybackLogic.GhostSplashBox box = GhostPlaybackLogic.ScaleSplashBox(
                new GhostPlaybackLogic.GhostSplashBox { center = new Vector3(1f, 1f, 1f), size = new Vector3(2.5f, 3.5f, 2.5f), found = true },
                GhostTestWeightSize.Resolve(Part("5", "0.5")));
            Assert.Equal(5f, box.size.x, 1e-4f);
            Assert.Equal(1.75f, box.size.y, 1e-4f);
            Assert.Equal(5f, box.size.z, 1e-4f);
            Assert.Equal(0.5f, box.center.y, 1e-4f);

            float Extent(ConfigNode part) => SpawnCollisionDetector.ResolvePartHalfExtent(part, null, out _);
            Assert.Equal(5f * Extent(Part("2.5", "1")), Extent(Part("5", "5")), 1e-3f);
            Assert.Equal(Extent(Part("2.5", "1")), Extent(Part("0.625", "0.2")), 1e-3f);
        }

        [Fact]
        public void TheSweepWritesAWeightsSizeAndReadsItBack()
        {
            ConfigNode config = Part("2.5", null);
            List<PartParitySkinOption> options = PartParityShapeRules.EnumerateOptions(config, 1);
            Assert.Equal(new[] { "shape=wide-low", "shape=narrow-tall" }, options.Select(o => o.Skin).ToArray());

            ConfigNode part = Part("2.5", "1");
            PartParitySkinProof proof = PartParitySkinRules.NewProof(options[0], null, null);
            Assert.NotEqual("wide-low", PartParitySkinRules.SnapshotSkin(part, proof));
            Assert.True(PartParityShapeRules.Author(part, config, options[0]));
            Assert.Equal("wide-low", PartParitySkinRules.SnapshotSkin(part, proof));
            Vector3 size = GhostTestWeightSize.Resolve(part);
            Assert.Equal(2f, size.x, 1e-5f);
            Assert.Equal(0.5f, size.y, 1e-5f);

            proof.Real = proof.Requested;
            proof.Ghost = PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin { testWeightSize = true });
            Assert.Empty(PartParitySkinRules.GhostFlags(proof));
            proof.Ghost = PartParitySkinRules.GhostSkin(proof, new GhostAppliedSkin());
            Assert.Equal(new[] { PartParitySkinRules.FlagSkinMismatch }, PartParitySkinRules.GhostFlags(proof));
        }
    }
}
