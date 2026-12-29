using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The helmet lamp of a replayed kerbal (design: docs/parsek-flight-recorder-design.md section 4.16): where the
    /// snapshot says it starts, and how far off it still casts its light. The lamp itself: in-game category KerbalMotions.
    /// </summary>
    public class KerbalHelmetLampTests
    {
        private static ConfigNode Kerbal(string lampOn, string suitColor)
        {
            var part = new ConfigNode("PART");
            if (suitColor != null)
            {
                ConfigNode changer = part.AddNode("MODULE");
                changer.AddValue("name", "ModuleColorChanger");
                changer.AddValue("animState", suitColor);
            }
            ConfigNode kerbal = part.AddNode("MODULE");
            kerbal.AddValue("name", "KerbalEVA");
            if (lampOn != null) kerbal.AddValue("lampOn", lampOn);
            return part;
        }

        [Theory]
        [InlineData("True", null, true)]
        [InlineData("False", null, false)]
        // The suit's coloured rings follow the lamp in stock, so the lamp's own word goes first.
        [InlineData("True", "False", true)]
        [InlineData("False", "True", false)]
        // A snapshot without the lamp says nothing about it.
        [InlineData(null, null, null)]
        public void TheSnapshotSaysWhetherTheLampStartsLit(string lampOn, string suitColor, bool? expected)
        {
            SnapshotPartBaseline baseline = GhostVisualBuilder.TryParseSnapshotPartBaseline(Kerbal(lampOn, suitColor));
            Assert.Equal(expected, baseline?.lightOn);
            Assert.Equal(expected == true, GhostPlaybackLogic.LightBaselineSaysSomething(baseline) && baseline.lightOn == true);
        }

        // The key as KSP itself wrote it: KerbalEVA reads an old name too, which nothing saves.
        [Fact]
        public void AKerbalKspSavedOnEvaCarriesTheLamp()
        {
            ConfigNode save = FixtureCorpus.LoadNode(
                Path.Combine(FixtureCorpus.HarnessSavesRoot(), "duna-one-recorded", "persistent.sfs"));
            ConfigNode kerbal = (save.GetNode("GAME") ?? save).GetNode("FLIGHTSTATE").GetNodes("VESSEL")
                .SelectMany(v => v.GetNodes("PART"))
                .First(p => p.GetNodes("MODULE").Any(m => m.GetValue("name") == "KerbalEVA"));
            Assert.Equal(false, GhostVisualBuilder.TryParseSnapshotPartBaseline(kerbal).lightOn);
        }

        [Theory]
        [InlineData(true, 0.0, true)]
        [InlineData(true, GhostKerbalAnimator.MaxDistanceMeters, true)]
        [InlineData(true, GhostKerbalAnimator.MaxDistanceMeters + 1.0, false)]
        [InlineData(false, 0.0, false)]
        // A scene that measures no distance (the Space Center) keeps the light.
        [InlineData(true, double.NaN, true)]
        public void OnlyALampNearEnoughCastsItsLight(bool on, double distance, bool expected)
            => Assert.Equal(expected, GhostPlaybackLogic.KerbalLampLights(on, distance));
    }
}
