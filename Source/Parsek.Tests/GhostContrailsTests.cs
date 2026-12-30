using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Xunit;

// Stand-ins under the mod's own names: what Parsek reads of Contrails, found by name in this assembly.
namespace Contrails
{
#pragma warning disable CS0649
    public class ModeSettings
    {
        public float lifetime = 50f;
    }

    public class Settings
    {
        public float minAltitude = 8000f, maxAltitude = 13000f, fadeBand = 300f, emitInterval = 0.1f;
        public ModeSettings Cur { get; } = new ModeSettings();
    }

    public class Trail
    {
        public Transform source;
        public readonly List<int> pts = new List<int>();
        public readonly float width;
        public double lastUT;
        public bool lastShadow;

        public Trail(CelestialBody body, Transform source, float width0)
        {
            this.source = source;
            width = width0;
        }

        public void Emit(double now, float strength, bool castShadow)
        {
            pts.Add(1);
            lastUT = now;
            lastShadow = castShadow;
        }
    }

    public class ContrailManager : MonoBehaviour
    {
        public static ContrailManager Instance;
        public static Settings S;
        public readonly List<Trail> trails = new List<Trail>();
    }
#pragma warning restore CS0649
}

namespace Parsek.Tests
{
    /// <summary>
    /// The trails of the mod Contrails behind replayed jets (design-part-ghost-parity.md "Contrails
    /// behind replayed jets"): the rules, and what Parsek reads of the mod. The trails themselves are the
    /// in-game category GhostContrails.
    /// </summary>
    public class GhostContrailsTests
    {
        private static readonly ContrailSettings Default = new ContrailSettings
        { minAltitude = 8000f, maxAltitude = 13000f, fadeBand = 300f, emitInterval = 0.1f };

        // ------------------------------------------------------------- the height band

        [Theory]
        [InlineData(1000f, 0f)]
        [InlineData(7700f, 0f)]
        [InlineData(7850f, 0.5f)]
        [InlineData(8000f, 1f)]
        [InlineData(10000f, 1f)]
        [InlineData(13000f, 1f)]
        [InlineData(13150f, 0.5f)]
        [InlineData(13300f, 0f)]
        [InlineData(50000f, 0f)]
        public void Strength_FollowsTheModsBand(float altitude, float expected)
            => Assert.Equal(expected, GhostContrails.Strength(Default, altitude), 0.001f);

        // catches: a player's band without a soft edge dividing by zero, which emits a NaN trail.
        [Fact]
        public void ABandWithoutASoftEdge_IsStillABand()
        {
            ContrailSettings hard = Default;
            hard.fadeBand = 0f;
            Assert.Equal(0f, GhostContrails.Strength(hard, 7999f));
            Assert.Equal(1f, GhostContrails.Strength(hard, 8001f));
            Assert.Equal(1f, GhostContrails.Strength(hard, 13000f));
            Assert.Equal(0f, GhostContrails.Strength(hard, 13001f));
        }

        // ------------------------------------------------------------- when a trail runs on

        [Theory]
        [InlineData(0.02, 0.02, 5.0, true)]        // an ordinary frame
        [InlineData(2.0, 2.0, 500.0, true)]        // 100x
        [InlineData(0.02, -362.0, 9000.0, false)]  // a loop starts over
        [InlineData(0.02, 25.0, 3000.0, false)]    // a cut out of the flight
        [InlineData(0.02, 0.02, 4000.0, false)]    // the same clock, another place
        [InlineData(0.02, 0.0, 0.0, true)]         // a clock that stands for one frame at 1x
        [InlineData(2.0, 0.0, 0.0, false)]         // a replay held while the game goes on
        [InlineData(double.NaN, 0.02, 5.0, false)] // the first frame, or one after a time jump
        public void FlewOn_OnlyWhenTheReplaysClockRanWithTheGames(double live, double playback, double moved, bool expected)
            => Assert.Equal(expected, GhostContrails.FlewOn(live, playback, moved));

        [Theory]
        [InlineData(0.02, 1f, 0.016f, true)]
        [InlineData(1.6, 100f, 0.016f, true)]
        [InlineData(20.0, 100f, 0.2f, true)]       // a slow frame at 100x
        [InlineData(3.0, 1f, 0.016f, false)]       // a jump at 1x
        [InlineData(600.0, 100f, 0.016f, false)]
        [InlineData(-5.0, 1f, 0.016f, false)]
        [InlineData(0.0, 1f, 0.016f, false)]
        [InlineData(double.NaN, 1f, 0.016f, false)]
        public void ALiveStep_IsSteadyWithinTheWarpRate(double step, float rate, float frame, bool expected)
            => Assert.Equal(expected, GhostContrails.IsSteadyLiveStep(step, rate, frame));

        // ------------------------------------------------------------- the places

        [Fact]
        public void TheWatchedJetComesFirst_ThenTheNearest_AndATrailKeepsItsPlace()
        {
            float[] rank =
            {
                GhostContrails.RankOf(false, 100f, false), GhostContrails.RankOf(true, 9000f, false),
                GhostContrails.RankOf(false, 1000f, false), GhostContrails.RankOf(false, 1050f, true),
                GhostContrails.RankOf(false, float.NaN, false),
            };
            var chosen = new int[3];
            Assert.Equal(3, GhostAeroFx.SelectNearest(rank, rank.Length, 3, chosen));
            Assert.Equal(new[] { 1, 0, 3 }, chosen);
        }

        // catches: a look or a setting with longer or denser trails that takes a frame's whole time.
        [Theory]
        [InlineData(50f, 0.1f, 4)]                 // the look "arcade"
        [InlineData(120f, 0.1f, 1)]                // "realistic"
        [InlineData(100f, 0.1f, 2)]
        [InlineData(10f, 0.1f, 4)]
        [InlineData(1000f, 0.1f, 1)]
        [InlineData(50f, 0f, 1)]
        [InlineData(0f, 0f, 1)]
        [InlineData(0f, 0.1f, 4)]
        public void Places_ByThePointsOfAFullTrail(float lifetime, float interval, int expected)
            => Assert.Equal(expected, GhostContrails.PlacesFor(new ContrailSettings { lifetime = lifetime, emitInterval = interval }));

        // ------------------------------------------------------------- which engines, how wide

        [Theory]
        [InlineData("LiquidFuel,IntakeAir", "ModuleEnginesFX", null, true)]
        [InlineData("IntakeAtm", "ModuleEngines", null, true)]
        [InlineData("LiquidFuel,Oxidizer", "ModuleEnginesFX", null, false)]
        [InlineData("LiquidFuel", "ModuleEnginesAJEJet", null, true)]
        [InlineData("LiquidFuel", "ModuleEnginesAJEPropeller", true, true)]
        [InlineData("ElectricCharge", "ModuleEnginesAJEPropeller", false, false)]
        [InlineData("", "ModuleEngines", null, false)]
        public void AnEngineThatBurnsAir_ByTheModsTest(string propellants, string type, bool? useOxygen, bool expected)
            => Assert.Equal(expected, GhostContrails.BurnsAir(propellants.Split(','), type, useOxygen));

        [Theory]
        [InlineData(0f, 1.5f, 1, false, 1.5f)]
        [InlineData(0f, 0.1f, 1, false, 0.3f)]
        [InlineData(0f, 9f, 2, false, 6f)]
        [InlineData(0f, 3f, 4, false, 1.5f)]            // four nozzles share the model's width
        [InlineData(0f, 5f, 1, true, 1.2f)]             // the blades are no exhaust
        [InlineData(0f, float.NaN, 1, false, 1.25f)]    // no mesh
        [InlineData(2.5f, 1f, 4, true, 2.5f)]           // a part cfg's own number wins
        public void TheWidth_ByTheModsRule(float cfg, float across, int nozzles, bool propeller, float expected)
            => Assert.Equal(expected, GhostContrails.WidthOf(cfg, across, nozzles, propeller), 0.0001f);

        [Fact]
        public void AGhostWithoutANozzle_HasNoTrailState()
        {
            Assert.Null(GhostContrailSet.From(null));
            Assert.Null(GhostContrailSet.From(new List<GhostContrailNozzle>()));
            Assert.NotNull(GhostContrailSet.From(new List<GhostContrailNozzle> { new GhostContrailNozzle() }));
        }

        // ------------------------------------------------------------- the mod

        [Fact]
        public void TheModAsParsekKnowsIt_TakesATrailItsPointsAndLetsGo()
        {
            var binding = new ContrailsBinding(typeof(Contrails.Trail).Assembly);
            Assert.Null(binding.Missing);
            var trail = (Contrails.Trail)binding.NewTrail(null, null, 1.5f);
            Assert.Equal(1.5f, trail.width);
            Assert.Empty(binding.PointsOf(trail));
            binding.Emit(trail, 42.0, 1f, castShadow: true);
            Assert.Single(binding.PointsOf(trail));
            Assert.Equal(42.0, trail.lastUT);
            Assert.True(trail.lastShadow);
            binding.LetGo(trail);
            Assert.Null(binding.SourceOf(trail));
        }

        [Fact]
        public void AnotherVersionOfTheMod_NamesWhatIsGone()
            => Assert.Equal("ContrailManager.Instance", new ContrailsBinding(typeof(GhostContrails).Assembly).Missing);

        // catches: a member the binding needs that the check at startup does not look at.
        [Fact]
        public void TheCheckAtStartup_KnowsEveryMemberTheBindingReads()
        {
            SupportedMod mod = Array.Find(SupportedMods.All, m => m.name == "Contrails");
            var listed = new HashSet<string>();
            foreach (SupportedModType type in mod.types)
                foreach (string member in type.members) listed.Add(member.Split(':')[0]);
            foreach (string member in new[] { "Instance", "S", "trails", "minAltitude", "maxAltitude", "fadeBand",
                "emitInterval", "Cur", "lifetime", "source", "pts", "Emit", ContrailsBinding.DiameterField })
                Assert.Contains(member, listed);
        }
    }
}
