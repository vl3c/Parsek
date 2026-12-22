using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    // The in-game probe-lens dwell test reads the probe's own summary line; these pin the reader.
    public class ProbeLensSummaryParseTests
    {
        private const string Sampled =
            "faithful-parity summary sampled=2 overTolerance=0 skip.epoch-transition=1 | suppressed=40";

        [Fact]
        public void ReadsBothCounts()
        {
            Assert.Equal(2, ProbeLensSamplesLiveGhostTest.ReadSummaryCount(Sampled, "sampled="));
            Assert.Equal(0, ProbeLensSamplesLiveGhostTest.ReadSummaryCount(Sampled, "overTolerance="));
        }

        [Fact]
        public void ReadsMultiDigitCounts()
        {
            Assert.Equal(13, ProbeLensSamplesLiveGhostTest.ReadSummaryCount(
                "faithful-parity summary sampled=0 overTolerance=13", "overTolerance="));
        }

        [Theory]
        [InlineData(null, "sampled=")]
        [InlineData("", "sampled=")]
        [InlineData("faithful-parity summary overTolerance=0", "sampled=")]
        [InlineData("faithful-parity summary sampled=x overTolerance=0", "sampled=")]
        [InlineData("faithful-parity summary sampled=", "sampled=")]
        public void AbsentOrUnparsable_IsMinusOne(string summary, string key)
        {
            Assert.Equal(-1, ProbeLensSamplesLiveGhostTest.ReadSummaryCount(summary, key));
        }

        [Fact]
        public void TheMarkerIsTheProbesLiteral()
        {
            // MapRenderTrace.FormatFaithfulParitySummary (called by MapRenderProbe.LateUpdate) builds the line from this literal; a reword would leave the in-game
            // test waiting for a line that never comes.
            string probe = SourceScanText.StripCSharpComments(System.IO.File.ReadAllText(System.IO.Path.Combine(
                RepoRoot(), "Source", "Parsek", "MapRender", "MapRenderTrace.cs")));
            Assert.Contains("sb.Append(\"faithful-parity summary sampled=\")", probe);
            Assert.Contains(".Append(\" overTolerance=\")", probe);
        }

        private static string RepoRoot()
        {
            return System.IO.Path.GetFullPath(System.IO.Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
        }
    }
}
