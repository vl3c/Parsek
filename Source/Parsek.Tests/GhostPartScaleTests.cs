using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The size of a part resized with TweakScale (<see cref="GhostPartScale"/>): which saved values
    /// give a factor, which are refused and logged once, and the sizes that do not follow from the
    /// scaled model node. The readers here use a made-up key (<see cref="FakeKey"/>): the mod's real
    /// fields are read in <see cref="GhostPartScaleFields"/> only.
    /// </summary>
    [Collection("Sequential")]
    public class GhostPartScaleTests : IDisposable
    {
        private const string FakeKey = "parsekTestFactor";
        private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public GhostPartScaleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static GhostPartScaleRead Read(double factor)
            => new GhostPartScaleRead { HasFactor = true, Factor = factor };

        private static GhostPartScaleRead FakeReader(ConfigNode saved, ConfigNode config)
        {
            string raw = saved.GetValue(FakeKey);
            if (raw == null) return GhostPartScaleRead.Nothing;
            if (!double.TryParse(raw, NumberStyles.Float, Ic, out double v)) return new GhostPartScaleRead { Problem = "not-a-number" };
            string byDefault = config?.GetValue(FakeKey);
            return Read(byDefault != null ? v / double.Parse(byDefault, Ic) : v);
        }

        private static ConfigNode Part(string factor, bool withModule = true, string pid = "4242")
        {
            var part = new ConfigNode("PART");
            part.AddValue("name", "fuelTankSmall");
            part.AddValue("persistentId", pid);
            part.AddValue("position", "0,1,0");
            part.AddNode("MODULE").AddValue("name", "ModuleOther");
            if (withModule)
            {
                ConfigNode m = part.AddNode("MODULE");
                m.AddValue("name", GhostPartScaleFields.ModuleName);
                if (factor != null) m.AddValue(FakeKey, factor);
            }
            return part;
        }

        private static float Factor(ConfigNode part, ConfigNode config = null)
            => GhostPartScale.ResolveFactor(config, part, "fuelTankSmall", 4242, FakeReader);

        [Theory]
        [InlineData("2", 2f)]
        [InlineData("0.5", 0.5f)]
        [InlineData("1.25", 1.25f)]
        public void AUsableFactorIsApplied(string saved, float expected)
        {
            GhostPartScaleResult r = GhostPartScale.Resolve(null, Part(saved), FakeReader);
            Assert.Equal(GhostPartScaleStatus.Applied, r.Status);
            Assert.Equal(expected, r.Factor);
            Assert.Null(r.Reason);
            Assert.Equal(expected, Factor(Part(saved)));
            Assert.Empty(logLines);
        }

        [Fact]
        public void TheReaderGetsThePartConfigsModuleOfTheSameName()
        {
            Assert.Equal(2f, Factor(Part("2.5"), Part("1.25")));
            Assert.Equal(2.5f, Factor(Part("2.5"), Part(null, withModule: false)));
        }

        [Fact]
        public void NoModuleNoValueOrThePrefabSizeLeavesTheGhostAsItIs()
        {
            foreach (ConfigNode part in new[]
                { null, new ConfigNode("PART"), Part("3", withModule: false), Part(null), Part("1"), Part("1.000001") })
            {
                GhostPartScaleResult r = GhostPartScale.Resolve(null, part, FakeReader);
                Assert.Equal(GhostPartScaleStatus.None, r.Status);
                Assert.Equal(1f, r.Factor);
            }
            Assert.Empty(logLines);
        }

        [Theory]
        [InlineData(double.NaN, "non-finite")]
        [InlineData(double.PositiveInfinity, "non-finite")]
        [InlineData(double.NegativeInfinity, "non-finite")]
        [InlineData(1e300, "non-finite")]
        [InlineData(0.0, "non-positive")]
        [InlineData(1e-300, "non-positive")]
        [InlineData(-2.0, "non-positive")]
        public void AValueNoPartCanHaveIsRejected(double value, string reason)
        {
            GhostPartScaleResult r = GhostPartScale.Classify(Read(value));
            Assert.Equal(GhostPartScaleStatus.Rejected, r.Status);
            Assert.Equal(1f, r.Factor);
            Assert.Equal(reason, r.Reason);
        }

        [Fact]
        public void ARejectedValueLogsOncePerPart()
        {
            for (int i = 0; i < 5; i++)
                Assert.Equal(1f, Factor(Part("-3")));
            Assert.Equal(1f, Factor(Part("bogus")));
            string line = Assert.Single(logLines);
            Assert.Contains("[GhostVisual]", line);
            Assert.Contains("'fuelTankSmall' pid=4242", line);
            Assert.Contains("rejected (non-positive)", line);

            // Another part, and the snapshot-only entry point, share the rule.
            Assert.Equal(1f, GhostPartScale.ResolveSnapshotFactor(Part("bogus", pid: "77"), FakeReader));
            Assert.Equal(1f, GhostPartScale.ResolveSnapshotFactor(Part("bogus", pid: "77"), FakeReader));
            Assert.Equal(2, logLines.Count);
            Assert.Contains("pid=77", logLines[1]);
            Assert.Contains("rejected (not-a-number)", logLines[1]);
        }

        [Fact]
        public void ResolveSnapshotFactor_ReadsAPartNodeAlone()
        {
            Assert.Equal(2f, GhostPartScale.ResolveSnapshotFactor(Part("2"), FakeReader));
            Assert.Equal(1f, GhostPartScale.ResolveSnapshotFactor(Part("2", withModule: false), FakeReader));
            Assert.Equal(1f, GhostPartScale.ResolveSnapshotFactor(null, FakeReader));
        }

        /// <summary>Fails when the pending fields are filled in: replace it with tests over real
        /// saved modules of both mods, and the exact inverse check of TryAuthor.</summary>
        [Fact]
        public void WhileTheFieldsArePending_NoGhostChangesSizeAndNoScaledCaseIsPlanned()
        {
            Assert.False(GhostPartScaleFields.FieldsKnown);
            Assert.Equal(1f, GhostPartScale.ResolveFactor(Part("2"), Part("2"), "fuelTankSmall", 4242));
            Assert.False(GhostPartScaleFields.TryAuthor(new ConfigNode("MODULE"), null, 2f));
            Assert.Empty(logLines);
        }

        [Theory]
        [InlineData(0.5f)]
        [InlineData(2f)]
        public void AnEffectEndsAtItsLiveSizeHoweverItWasParented(float f)
        {
            // World size under the scaled model node: the nest scale times the node's factor when
            // the local scale was kept, the nest scale alone when the world scale was.
            Assert.Equal(1f, GhostPartScale.FxNestFactor(f, worldScaleKept: true, follows: false));
            Assert.Equal(f, GhostPartScale.FxNestFactor(f, worldScaleKept: true, follows: true));
            Assert.Equal(1f, f * GhostPartScale.FxNestFactor(f, worldScaleKept: false, follows: false), 1e-5f);
            Assert.Equal(f, f * GhostPartScale.FxNestFactor(f, worldScaleKept: false, follows: true), 1e-5f);
        }

        [Theory]
        [InlineData(0.5f)]
        [InlineData(2f)]
        public void AModelPlumeNestsAsStockNestsItUnderTheResizedMount(float f)
        {
            var asset = new Vector3(1.6f, 1.6f, 1.6f);
            Vector3 mount = Vector3.one * 1.25f;
            Vector3 kept = GhostVisualBuilder.NestedModelFxScale(asset, mount * GhostPartScale.FxMountFactor(f, false),
                mount * GhostPartScale.FxMountFactor(f, false), true, Vector3.one);
            Assert.Equal(asset.x, kept.x * mount.x * f, 1e-4f);
            Vector3 follows = GhostVisualBuilder.NestedModelFxScale(asset, mount * GhostPartScale.FxMountFactor(f, true),
                mount * GhostPartScale.FxMountFactor(f, true), true, Vector3.one);
            Assert.Equal(asset.x * f, follows.x * mount.x * f, 1e-4f);
        }

        [Theory]
        [InlineData(0.5f)]
        [InlineData(1f)]
        [InlineData(2f)]
        public void ALinkedMeshLineReachesItsTargetUnderAScaledModel(float f)
        {
            const float rescale = 1.25f;
            float z = GhostPartScale.LinkedMeshLineScaleZ(7f, 1f / rescale, f);
            Assert.Equal(7f, z * rescale * f, 1e-4f);
        }

        [Theory]
        [InlineData(0.5f)]
        [InlineData(2f)]
        public void APistonTravelsItsRecordedMetresUnderAScaledModel(float f)
            => Assert.Equal(1.6f, 1.6f * GhostPartScale.LinearTravelFactor(f) * f, 1e-5f);

        [Fact]
        public void TheSplashBoxGrowsWithThePartAndTheDefaultBoxDoesNot()
        {
            var cube = new GhostPlaybackLogic.GhostSplashBox
            { center = new Vector3(0f, 0.5f, 0f), size = new Vector3(1f, 2f, 3f), found = true };
            GhostPlaybackLogic.GhostSplashBox big = GhostPlaybackLogic.ScaleSplashBox(cube, 2f);
            Assert.Equal(new Vector3(0f, 1f, 0f), big.center);
            Assert.Equal(new Vector3(2f, 4f, 6f), big.size);
            Assert.True(big.found);
            GhostPlaybackLogic.GhostSplashBox byDefault = GhostPlaybackLogic.DefaultSplashBox();
            Assert.Equal(byDefault.size, GhostPlaybackLogic.ScaleSplashBox(byDefault, 2f).size);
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
            string text = SourceTextCache.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Ghost", "GhostVisualBuilder.cs"));
            int body = text.IndexOf("private static bool AddPartVisuals(", StringComparison.Ordinal);
            int at = text.IndexOf("ApplyPartScale(modelNode.transform, partScale", body, StringComparison.Ordinal);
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
