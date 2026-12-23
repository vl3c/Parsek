using System;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one pin class for the race formats. RaceCore may not name <c>SaveFormat</c>, nor
    /// <c>SaveFormat</c> RaceCore, so the constants, the classifier and the registry's two race rows
    /// are pinned to each other here.
    /// </summary>
    public class RaceFormatPinTests
    {
        [Fact]
        public void ScenarioModuleName_IsTheModuleTypeName()
        {
            string expected = nameof(ParsekRaceScenario);
            Assert.Equal(expected, RaceFormat.ScenarioModuleName);
            Assert.Equal(typeof(ParsekRaceScenario).Name, expected);
        }

        [Fact]
        public void Constants_AreTheFirstBuildsValues()
        {
            Assert.Equal(1, RaceFormat.Baseline);
            Assert.Equal(1, RaceFormat.LinkCurrent);
            Assert.Equal(1, RaceFormat.Current);
            Assert.Equal("SECOND", RaceFormat.DateUnitSecond);
            Assert.Equal("kerbin-equator-1", RaceFormat.SiteTableKerbinEquator1);
            Assert.Equal("standard-1", RaceFormat.LadderStandard1);
        }

        [Fact]
        public void TheRegistryRows_AreTheseConstants()
        {
            Assert.Contains(SaveFormat.RaceMarkFormat, SaveFormat.All);
            Assert.Contains(SaveFormat.RaceExchangeFormat, SaveFormat.All);
            Assert.Equal("race-link", SaveFormat.RaceMarkFormat.Name);
            Assert.Equal("race-exchange", SaveFormat.RaceExchangeFormat.Name);
            Assert.Equal(RaceFormat.ScenarioModuleName + "/" + RaceLinkCodec.KeyRaceLinkFormat, SaveFormat.RaceMarkFormat.Key);
            Assert.EndsWith(" " + RaceManifestCodec.KeyRaceFormat, SaveFormat.RaceExchangeFormat.Key);
            Assert.Equal(RaceFormat.Baseline, SaveFormat.RaceMarkFormat.Baseline);
            Assert.Equal(RaceFormat.Baseline, SaveFormat.RaceExchangeFormat.Baseline);
            Assert.Equal(RaceFormat.LinkCurrent, SaveFormat.RaceMarkFormat.Current);
            Assert.Equal(RaceFormat.Current, SaveFormat.RaceExchangeFormat.Current);
        }

        [Fact]
        public void ClassEnum_HasSaveFormatsMembers_InTheSameOrder()
        {
            Assert.Equal(Enum.GetNames(typeof(SaveFormatClass)), Enum.GetNames(typeof(RaceFormatClass)));
            foreach (SaveFormatClass c in Enum.GetValues(typeof(SaveFormatClass)))
                Assert.Equal((int)c, (int)Enum.Parse(typeof(RaceFormatClass), c.ToString()));
        }

        [Theory]
        [InlineData(null, 1)]
        [InlineData(-5, 1)]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(2, 1)]
        [InlineData(int.MaxValue, 1)]
        [InlineData(null, 3)]
        [InlineData(0, 3)]
        [InlineData(1, 3)]
        [InlineData(2, 3)]
        [InlineData(3, 3)]
        [InlineData(4, 3)]
        public void Classify_AgreesWithSaveFormatClassify(int? stored, int current)
        {
            SaveFormatClass expected = SaveFormat.Classify(stored, RaceFormat.Baseline, current);
            RaceFormatClass actual = RaceFormat.Classify(stored, current);
            Assert.Equal(expected.ToString(), actual.ToString());
        }

        [Theory]
        [InlineData(null, "Missing")]
        [InlineData(0, "PreBaseline")]
        [InlineData(1, "Current")]
        [InlineData(2, "Newer")]
        public void Classify_LinkFormat_Table(int? stored, string expected)
        {
            Assert.Equal(expected, RaceFormat.Classify(stored, RaceFormat.LinkCurrent).ToString());
        }

        /// <summary>A race keeps the format it was made with; a build writes what it is handed and reads every one it knows.</summary>
        [Fact]
        public void AStanding_IsWrittenInTheFormatHanded_AndOneOfALaterBuildReadsAsNewer()
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(StandingBuilder.Bytes(StandingBuilder.Node()), out standing, out reason), reason);
            for (int format = RaceFormat.Baseline; format <= RaceFormat.Current + 1; format++)
            {
                byte[] bytes = StandingCodec.Write(standing, format);
                Assert.StartsWith("STANDING\n{\n\traceFormat = " + format + "\n", System.Text.Encoding.UTF8.GetString(bytes));
                Standing back;
                Assert.True(StandingCodec.TryRead(bytes, out back, out reason), reason);
                Assert.Equal(RaceFormat.Classify(format, RaceFormat.Current), back.FormatClass);
            }
        }

        [Fact]
        public void Classify_Upgradable_BetweenBaselineAndCurrent()
        {
            Assert.Equal(RaceFormatClass.Upgradable, RaceFormat.Classify(2, 3));
        }
    }
}
