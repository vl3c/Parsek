using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The size of a part resized with TweakScale (<see cref="GhostPartScale"/>), read from saved
    /// modules of the shape each of the two mods writes, and what each mod does to the part's plumes.
    /// </summary>
    [Collection("Sequential")]
    public class GhostPartScaleTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostPartScaleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static ConfigNode Module(params string[] keysAndValues)
        {
            var m = new ConfigNode("MODULE");
            m.AddValue("name", "TweakScale");
            m.AddValue("isEnabled", "True");
            for (int i = 0; i < keysAndValues.Length; i += 2) m.AddValue(keysAndValues[i], keysAndValues[i + 1]);
            return m;
        }

        // Every key TweakScale 2.4.8.9 (Lisias) saves.
        private static ConfigNode Lisias(string size, string byDefault, string transformScale = "1.25,1.25,1.25")
            => Module("type", "stack", "active", "True", "available", "True", "currentScale", size, "defaultScale", byDefault,
                "defaultTransformScale", transformScale, "DryCost", "150", "OriginalCrewCapacity", "0");

        // Every key TweakScale Rescaled 3.3.2.1 saves.
        private static ConfigNode Rescaled(string factor, string size = "2.5", string byDefault = "1.25",
            string transformScale = "1.25,1.25,1.25")
            => Module("currentScaleFactor", factor, "defaultTransformScale", transformScale, "extraCost", "0", "extraMass", "0",
                "type", "stack", "defaultScale", byDefault, "currentScale", size);

        private static ConfigNode Part(params ConfigNode[] modules)
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "fuelTankSmall");
            part.AddValue("persistentId", "4242");
            part.AddValue("position", "0,1,0");
            part.AddNode("MODULE").AddValue("name", "ModuleOther");
            foreach (ConfigNode m in modules) part.AddNode(m);
            return part;
        }

        private static void AssertSize(ConfigNode module, GhostPartScaleStatus status, float factor, GhostPartScaleFork fork)
        {
            GhostPartScaleResult r = GhostPartScale.Resolve(Part(module));
            Assert.Equal(status, r.Status);
            Assert.Equal(factor, r.Factor, 1e-6f);
            Assert.Equal(fork, r.Fork);
        }

        [Theory]
        [InlineData("2.5", "1.25", 2f)]
        [InlineData("0.625", "1.25", 0.5f)]
        [InlineData("50", "100", 0.5f)]
        [InlineData("3.75", "2.5", 1.5f)]
        public void Lisias_TheFactorIsTheSizeOverTheDefaultSize(string size, string byDefault, float expected)
        {
            AssertSize(Lisias(size, byDefault), GhostPartScaleStatus.Applied, expected, GhostPartScaleFork.Lisias);
            Assert.Empty(logLines);
        }

        [Theory]
        [InlineData("2", 2f)]
        [InlineData("0.5", 0.5f)]
        public void Rescaled_TheFactorIsSavedAndWinsOverTheSizes(string factor, float expected)
        {
            AssertSize(Rescaled(factor), GhostPartScaleStatus.Applied, expected, GhostPartScaleFork.Rescaled);
            AssertSize(Rescaled(factor, size: "10", byDefault: "1"), GhostPartScaleStatus.Applied, expected, GhostPartScaleFork.Rescaled);
            Assert.Empty(logLines);
        }

        [Fact]
        public void OnlyTheOldFields_GiveTheSizeButNotWhichModWroteThem()
        {
            AssertSize(Module("type", "stack", "currentScale", "2.5", "defaultScale", "1.25"),
                GhostPartScaleStatus.Applied, 2f, GhostPartScaleFork.Unknown);
            Assert.Empty(logLines);
        }

        [Fact]
        public void AnUnscaledPartKeepsThePrefabSizeWithoutALine()
        {
            AssertSize(Module(), GhostPartScaleStatus.None, 1f, GhostPartScaleFork.Unknown);
            AssertSize(Lisias("-1", "-1"), GhostPartScaleStatus.None, 1f, GhostPartScaleFork.Lisias);
            AssertSize(Lisias("-1", "1.25"), GhostPartScaleStatus.None, 1f, GhostPartScaleFork.Lisias);
            AssertSize(Lisias("1.25", "1.25"), GhostPartScaleStatus.None, 1f, GhostPartScaleFork.Lisias);
            AssertSize(Rescaled("1", "1.25"), GhostPartScaleStatus.None, 1f, GhostPartScaleFork.Rescaled);
            AssertSize(Rescaled("1.000001", "1.25"), GhostPartScaleStatus.None, 1f, GhostPartScaleFork.Rescaled);
            foreach (ConfigNode part in new[] { null, new ConfigNode("PART"), Part() })
                Assert.Equal(1f, GhostPartScale.ResolveFactor(part));
            Assert.Empty(logLines);
        }

        [Theory]
        [InlineData("0")]
        [InlineData("-2")]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("")]
        [InlineData("bogus")]
        public void ABadValueIsNeverApplied(string bad)
        {
            // A bad factor falls back to the sizes beside it.
            AssertSize(Rescaled(bad), GhostPartScaleStatus.Applied, 2f, GhostPartScaleFork.Rescaled);
            Assert.Empty(logLines);
            AssertSize(Rescaled(bad, size: bad), GhostPartScaleStatus.Rejected, 1f, GhostPartScaleFork.Rescaled);
            AssertSize(Lisias(bad, "1.25"), GhostPartScaleStatus.Rejected, 1f, GhostPartScaleFork.Lisias);
            AssertSize(Lisias("2.5", bad), GhostPartScaleStatus.Rejected, 1f, GhostPartScaleFork.Lisias);
            // One line per part, whichever value was bad first.
            string line = Assert.Single(logLines);
            Assert.Contains("[GhostVisual]", line);
            Assert.Contains("Part 'fuelTankSmall' pid=4242: saved TweakScale size rejected (unusable currentScaleFactor='"
                + bad + "' currentScale='" + bad + "' defaultScale='1.25'); the ghost keeps the prefab size", line);
        }

        [Theory]
        [InlineData("1E+300", "non-finite")]
        [InlineData("1E-300", "non-positive")]
        public void AFactorTheTransformCannotHoldIsRejected(string factor, string reason)
        {
            AssertSize(Rescaled(factor), GhostPartScaleStatus.Rejected, 1f, GhostPartScaleFork.Rescaled);
            Assert.Contains("rejected (" + reason + ")", Assert.Single(logLines));
        }

        [Fact]
        public void OfTwoModulesTheFirstCounts()
        {
            Assert.Equal(2f, GhostPartScale.ResolveFactor(Part(Rescaled("2"), Rescaled("0.5"))));
            // Lisias renames a duplicate, so it is not a TweakScale module at all.
            ConfigNode rogue = Lisias("0.625", "1.25");
            rogue.SetValue("name", "TweakScaleRogueDuplicate");
            Assert.Equal(2f, GhostPartScale.ResolveFactor(Part(rogue, Lisias("2.5", "1.25"))));
            Assert.Equal(1f, GhostPartScale.ResolveFactor(Part(rogue)));
        }

        [Fact]
        public void AMirroredPartKeepsItsAxisSigns()
        {
            var mirrored = new Vector3(-1.25f, 1.25f, 1.25f);
            foreach (ConfigNode module in new[]
                { Lisias("2.5", "1.25", "-1.25,1.25,1.25"), Rescaled("2", transformScale: "-1.25,1.25,1.25") })
            {
                ConfigNode part = Part(module);
                part.AddValue("mirror", "-1,1,1");
                Assert.Equal(new Vector3(-2.5f, 2.5f, 2.5f),
                    GhostVisualBuilder.ScaledModelScale(mirrored, GhostPartScale.ResolveFactor(part)));
            }
        }

        [Theory]
        [InlineData((int)GhostPartScaleFork.Lisias, 0.5f)]
        [InlineData((int)GhostPartScaleFork.Lisias, 2f)]
        [InlineData((int)GhostPartScaleFork.Rescaled, 0.5f)]
        [InlineData((int)GhostPartScaleFork.Rescaled, 2f)]
        public void TryAuthorIsTheInverseOfReadSaved(int forkValue, float factor)
        {
            var fork = (GhostPartScaleFork)forkValue;
            ConfigNode m = Module();
            Assert.True(GhostPartScaleFields.TryAuthor(m, fork, 1.25, factor));
            Assert.Equal((double)factor, GhostPartScaleFields.ReadSaved(m).Factor);
            Assert.Equal(fork == GhostPartScaleFork.Rescaled, m.HasValue("currentScaleFactor"));
            Assert.Equal("1.25", m.GetValue("defaultScale"));
            // Lisias has no factor of its own: without the part's default size there is no answer.
            ConfigNode bare = Module();
            Assert.Equal(fork == GhostPartScaleFork.Rescaled, GhostPartScaleFields.TryAuthor(bare, fork, -1.0, factor));
            Assert.Equal(fork == GhostPartScaleFork.Rescaled ? factor : 1f, GhostPartScale.ResolveFactor(Part(bare)));
            foreach (float bad in new[] { 0f, -2f, float.NaN, float.PositiveInfinity })
                Assert.False(GhostPartScaleFields.TryAuthor(Module(), fork, 1.25, bad));
        }

        [Fact]
        public void PlumeRulesOfEachMod()
        {
            const float f = 2f;
            float Local(GhostPartScaleFork fork, GhostPartScalePlume p) => GhostPartScaleFields.LocalEmitterScale(fork, p, f);
            float Values(GhostPartScaleFork fork, GhostPartScalePlume p) => GhostPartScaleFields.EmitterValueScale(fork, p, f);
            Assert.Equal(f, Local(GhostPartScaleFork.Rescaled, GhostPartScalePlume.ModelMultiParticle));
            Assert.Equal(f, Local(GhostPartScaleFork.Rescaled, GhostPartScalePlume.LegacyGroup));
            Assert.Equal(f * f, Local(GhostPartScaleFork.Rescaled, GhostPartScalePlume.PrefabParticle));
            Assert.Equal(1f, Local(GhostPartScaleFork.Rescaled, GhostPartScalePlume.ModelParticle));
            Assert.Equal(f, Values(GhostPartScaleFork.Lisias, GhostPartScalePlume.ModelMultiParticle));
            Assert.Equal(f, Values(GhostPartScaleFork.Lisias, GhostPartScalePlume.ModelParticle));
            Assert.Equal(1f, Values(GhostPartScaleFork.Lisias, GhostPartScalePlume.PrefabParticle));
            Assert.Equal(1f, Values(GhostPartScaleFork.Lisias, GhostPartScalePlume.LegacyGroup));
            Assert.Equal(f, GhostPartScaleFields.WaterfallScale(GhostPartScaleFork.Rescaled, f));
            Assert.Equal(1f, GhostPartScaleFields.WaterfallScale(GhostPartScaleFork.Lisias, f));
            foreach (GhostPartScalePlume p in Enum.GetValues(typeof(GhostPartScalePlume)))
            {
                Assert.Equal(1f, Local(GhostPartScaleFork.Lisias, p));
                Assert.Equal(1f, Values(GhostPartScaleFork.Rescaled, p));
                // Neither mod's rule is applied to a part whose saved module does not name the mod.
                Assert.Equal(1f, Local(GhostPartScaleFork.Unknown, p));
                Assert.Equal(1f, Values(GhostPartScaleFork.Unknown, p));
            }
            Assert.Equal(1f, Local(GhostPartScaleFork.Rescaled, GhostPartScalePlume.SmokeScreen));
            Assert.Equal(1f, Values(GhostPartScaleFork.Lisias, GhostPartScalePlume.SmokeScreen));
            Assert.Equal(1f, GhostPartScaleFields.WaterfallScale(GhostPartScaleFork.Unknown, f));
        }

        [Fact]
        public void ALegacyPlumeInheritsTheSizeOnlyWhenItWasParentedBeforeTheResize()
        {
            Assert.True(GhostPartScaleFields.LegacyPlumeInherits(GhostPartScaleFork.Rescaled, 0, 5));
            Assert.False(GhostPartScaleFields.LegacyPlumeInherits(GhostPartScaleFork.Rescaled, 5, 0));
            Assert.False(GhostPartScaleFields.LegacyPlumeInherits(GhostPartScaleFork.Rescaled, 0, -1));
            Assert.False(GhostPartScaleFields.LegacyPlumeInherits(GhostPartScaleFork.Lisias, 0, 5));
            Assert.False(GhostPartScaleFields.LegacyPlumeInherits(GhostPartScaleFork.Unknown, 0, 5));
        }

        [Theory]
        [InlineData("MODEL_MULTI_PARTICLE", (int)GhostPartScalePlume.ModelMultiParticle)]
        [InlineData("MODEL_PARTICLE", (int)GhostPartScalePlume.ModelParticle)]
        [InlineData("MODEL_MULTI_PARTICLE_PERSIST", (int)GhostPartScalePlume.SmokeScreen)]
        public void AnEffectNodeNamesItsPlumeRule(string node, int plume)
            => Assert.Equal((GhostPartScalePlume)plume, EngineFxBuilder.PlumeOfNodeType(node));

        [Theory]
        [InlineData(0.5f)]
        [InlineData(2f)]
        public void AnEffectIsNestedAtItsLiveScaleHoweverItWasParented(float f)
        {
            // World scale under the scaled model node: the nest scale times the node's factor when
            // the local scale was kept, the nest scale alone when the world scale was.
            Assert.Equal(1f, GhostPartScale.FxNestFactor(f, worldScaleKept: true, inherits: false));
            Assert.Equal(f, GhostPartScale.FxNestFactor(f, worldScaleKept: true, inherits: true));
            Assert.Equal(1f, f * GhostPartScale.FxNestFactor(f, worldScaleKept: false, inherits: false), 1e-5f);
            Assert.Equal(f, f * GhostPartScale.FxNestFactor(f, worldScaleKept: false, inherits: true), 1e-5f);
            // Stock nests a model plume under the already resized mount, keeping its world scale.
            Vector3 mount = Vector3.one * (1.25f * f);
            Vector3 nested = GhostVisualBuilder.NestedModelFxScale(Vector3.one * 1.6f, mount, mount, true, Vector3.one);
            Assert.Equal(1.6f, nested.x * mount.x, 1e-4f);
        }

        /// <summary>Stock's own code decides these (GhostPartScale): the line and the piston take no
        /// factor of their own under the scaled model, the wheel radius takes it.</summary>
        [Fact]
        public void StrutPistonAndWheelFollowStocksOwnRules()
        {
            string Source(string file) => SourceScanText.ReadCode(Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", file));
            Assert.Contains("distance * prefab.scaleFactor);", Source("GhostVisualBuilder.cs"));
            Assert.Contains("info.stowedPos + (axis * value);", Source("GhostPlaybackLogic.Robotics.cs"));
            Assert.Contains("ResolveWheelRadius(prefab, module, partName) * partScale", Source("GhostVisualBuilder.SynthesizedMotion.cs"));
        }

        [Fact]
        public void TheSplashBoxGrowsWithThePartAndTheDefaultBoxDoesNot()
        {
            var cube = new GhostPlaybackLogic.GhostSplashBox
            { center = new Vector3(0f, 0.5f, 0f), size = new Vector3(1f, 2f, 3f), found = true };
            GhostPlaybackLogic.GhostSplashBox big = GhostPlaybackLogic.ScaleSplashBox(cube, new Vector3(2f, 2f, 2f));
            Assert.Equal(new Vector3(0f, 1f, 0f), big.center);
            Assert.Equal(new Vector3(2f, 4f, 6f), big.size);
            Assert.True(big.found);
            GhostPlaybackLogic.GhostSplashBox byDefault = GhostPlaybackLogic.DefaultSplashBox();
            Assert.Equal(byDefault.size, GhostPlaybackLogic.ScaleSplashBox(byDefault, new Vector3(2f, 2f, 2f)).size);
        }

        [Fact]
        public void TheSpawnBoundsGrowWithAPartAndNeverShrink()
        {
            Assert.Equal(1.25f, GhostPartScale.SpawnHalfExtent(1.25f, 1f));
            Assert.Equal(5f, GhostPartScale.SpawnHalfExtent(1.25f, 4f));
            Assert.Equal(1.25f, GhostPartScale.SpawnHalfExtent(1.25f, 0.25f));
        }

        /// <summary>The strut end, the canopy samples and the effects read the model node's scale, so
        /// the factor has to be on it before they are built.</summary>
        [Fact]
        public void TheBuilderScalesTheModelNodeBeforeAnythingReadsIt()
        {
            string text = SourceScanText.ReadCode(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostVisualBuilder.cs"));
            int body = text.IndexOf("private static bool AddPartVisuals(", StringComparison.Ordinal);
            int at = text.IndexOf("ApplyPartScale(modelNode.transform, partSize", body, StringComparison.Ordinal);
            Assert.True(body > 0 && at > body);
            foreach (string reader in new[]
            {
                "MirrorTransformChain(mr.transform", "ApplyB9TransformModifiers(", "= TryFixupCompoundPartVisuals(",
                "= TryBuildParachuteInfo(", "EngineFxBuilder.TryBuildEngineFX(", "= TryBuildRcsFX(", "= BuildLightGhostInfo(",
            })
                Assert.True(text.IndexOf(reader, body, StringComparison.Ordinal) > at, reader);
        }
    }
}
