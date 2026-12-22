using System;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// CONVERTER-LOOP-DRIVE-LOG-SHARED-KEY-2026-11-24: one rate-limit key covered every
    /// ghost's "Converter loops driven" line, so a deployed scanner's loop suppressed the
    /// drill and ISRU lines lanes S1.9 and MINE-6 read. The key is per vessel now.
    /// </summary>
    [Collection("Sequential")]
    public class ConverterLoopDriveLogKeyTests : IDisposable
    {
        public ConverterLoopDriveLogKeyTests()
        {
            ParsekLog.ResetTestOverrides();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void RateKey_IsPerVessel()
        {
            Assert.Equal("converter-loop-drive-Mining Rover RC",
                GhostPlaybackLogic.ConverterLoopDriveRateKey("Mining Rover RC"));
            Assert.NotEqual(
                GhostPlaybackLogic.ConverterLoopDriveRateKey("Part Showcase - Orbital Scanner"),
                GhostPlaybackLogic.ConverterLoopDriveRateKey("Part Showcase - Drill Junior"));
            Assert.Equal("converter-loop-drive-unknown", GhostPlaybackLogic.ConverterLoopDriveRateKey(null));
        }

        [Fact]
        public void TwoVesselsInsideOneWindow_BothLinesPrint()
        {
            var lines = new System.Collections.Generic.List<string>();
            double clock = 100.0;
            ParsekLog.ClockOverrideForTesting = () => clock;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => lines.Add(line);

            foreach (string vessel in new[] { "Part Showcase - Orbital Scanner", "Part Showcase - ISRU" })
            {
                ParsekLog.VerboseRateLimited("GhostVisual", GhostPlaybackLogic.ConverterLoopDriveRateKey(vessel),
                    "Converter loops driven: 1 (vessel='" + vessel + "')", 5.0);
                clock += 1.5;
            }

            Assert.Contains(lines, l => l.Contains("Converter loops driven: 1 (vessel='Part Showcase - Orbital Scanner')"));
            Assert.Contains(lines, l => l.Contains("Converter loops driven: 1 (vessel='Part Showcase - ISRU')"));
        }

        [Fact]
        public void DriveConverterLoops_LogsUnderThePerVesselKey()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string path = Path.Combine(root, "Source", "Parsek", "Ghost", "GhostPlaybackLogic.SynthesizedMotion.cs");
            Assert.True(File.Exists(path), "Source file not found at " + path);
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));

            Assert.Contains("ConverterLoopDriveRateKey(state.vesselName)", text);
            Assert.DoesNotContain("\"converter-loop-drive\",", text);
        }
    }
}
