using System;
using System.Linq;
using System.Reflection;
using CommNet;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The settings a race fixes for every player (multiplayer R1-10, design 6.1).</summary>
    public class RaceDifficultyTests
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private static ConfigNode Read(Action<GameParameters.FlightParams, GameParameters.AdvancedParams, CommNetParams> change = null)
        {
            var flight = new GameParameters.FlightParams();
            var advanced = new GameParameters.AdvancedParams();
            var commNet = new CommNetParams();
            change?.Invoke(flight, advanced, commNet);
            return RaceInstallFacts.ReadDifficulty(flight, new GameParameters.DifficultyParams(),
                new GameParameters.CareerParams(), advanced, commNet);
        }

        private static string[] Fields(Type type, params string[] leftOut)
        {
            return type.GetFields(Declared).OrderBy(f => f.MetadataToken).Select(f => f.Name).Except(leftOut).ToArray();
        }

        // A setting a KSP version or a changed assembly adds must be decided here, not missed.
        [Fact]
        public void TheListsAreEveryStockSettingLessTheNamedExclusions()
        {
            Assert.Equal(Fields(typeof(GameParameters.DifficultyParams)), RaceDifficulty.DifficultyKeys);
            Assert.Equal(Fields(typeof(GameParameters.CareerParams), "TechTreeUrl"), RaceDifficulty.CareerKeys);
            Assert.Equal(Fields(typeof(CommNetParams)), RaceDifficulty.CommNetKeys);
            string[] properties = typeof(GameParameters.AdvancedParams).GetProperties(Declared)
                .Where(p => p.CanRead && p.CanWrite).Select(p => p.Name).ToArray();
            Assert.Equal(Fields(typeof(GameParameters.AdvancedParams), "PartUpgradesInMission", "EnableFullSASInMissions")
                .Concat(properties), RaceDifficulty.AdvancedKeys);
            foreach (string key in RaceDifficulty.FlightKeys)
                Assert.NotNull(typeof(GameParameters.FlightParams).GetField(key));
        }

        [Fact]
        public void TheCopyHoldsTheFortyThreeKeysInOrder()
        {
            string[] keys = RaceDifficulty.FlightKeys.Concat(RaceDifficulty.DifficultyKeys).Concat(RaceDifficulty.CareerKeys)
                .Concat(RaceDifficulty.AdvancedKeys).Concat(RaceDifficulty.CommNetKeys).ToArray();
            Assert.Equal(43, keys.Distinct().Count());
            Assert.Equal(keys, Read().values.Cast<ConfigNode.Value>().Select(v => v.name));
        }

        [Fact]
        public void AChangedSettingChangesTheDigest()
        {
            string before = RaceDifficulty.Digest(Read());
            Assert.Equal(before, RaceDifficulty.Digest(Read()));
            Assert.NotEqual(before, RaceDifficulty.Digest(Read((f, a, c) => a.GKerbalLimits = !a.GKerbalLimits)));
            Assert.NotEqual(before, RaceDifficulty.Digest(Read((f, a, c) => c.plasmaBlackout = !c.plasmaBlackout)));
            ConfigNode noReverts = Read((f, a, c) => f.CanQuickLoad = f.CanRestart = f.CanLeaveToEditor = false);
            foreach (string key in RaceDifficulty.FlightKeys)
                Assert.Equal("False", noReverts.GetValue(key));
            Assert.NotEqual(before, RaceDifficulty.Digest(noReverts));
        }

        [Fact]
        public void TheDigestIsPinned_InEveryCulture()
        {
            RaceCodecCells.InGerman(() =>
            {
                var node = new ConfigNode("DIFFICULTY");
                RaceDifficulty.AddTo(node, new[] { "a", "b" }, key => key == "a" ? (object)true : 0.1f);
                Assert.Equal("0.1", node.GetValue("b"));
                // printf 'a = True\nb = 0.1\n' | sha256sum
                Assert.Equal("cdb45acfb83eab9fcd356d7fe1239ce21fa52ea51fb456e2d4a5e597934cac82", RaceDifficulty.Digest(node));
            });
        }

        [Fact]
        public void AValueOfAnotherKind_IsNotGuessed()
        {
            Assert.Throws<InvalidOperationException>(() => RaceDifficulty.AddTo(new ConfigNode(), new[] { "a" }, key => null));
            Assert.Throws<InvalidOperationException>(() => RaceDifficulty.AddTo(new ConfigNode(), new[] { "a" }, key => "1"));
        }
    }
}
