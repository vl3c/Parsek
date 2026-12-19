using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The ghost-beside-a-real-vessel measuring line ([GhostNearVessel]).</summary>
    [Collection("Sequential")]
    public class GhostNearVesselTraceTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostNearVesselTraceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void NearVesselTrace_SplitsTheOffset_AndFormatsInvariant()
        {
            Assert.True(GhostNearVesselTrace.TrySplit(new Vector3d(3, 2, 1), new Vector3d(0, 230000, 0),
                new Vector3d(500, 40, 0), out double radial, out double along, out double cross));
            Assert.Equal(2.0, radial, 9);
            Assert.Equal(3.0, along, 9);
            Assert.Equal(1.0, Math.Abs(cross), 9);
            Assert.False(GhostNearVesselTrace.TrySplit(Vector3d.up, Vector3d.zero, Vector3d.up, out _, out _, out _));
            Assert.False(GhostNearVesselTrace.TrySplit(Vector3d.up, Vector3d.up, Vector3d.up, out _, out _, out _));
            Assert.Equal(
                "sample ghostRec=abc vesselPid=7 packed=False ut=12.5000 frame=3 radialM=-1.3170 alongM=2.0000 crossM=0.0000",
                GhostNearVesselTrace.FormatLine("abc", 7, false, 12.5, 3, -1.317, 2.0, 0.0));
        }

        [Fact]
        public void NearVesselTrace_IsSilentWithoutTheDiagnostic()
        {
            new GhostNearVesselTrace().Sample(
                new Dictionary<int, GhostPlaybackState> { { 0, new GhostPlaybackState() } }, 1.0, 1);
            Assert.DoesNotContain(logLines, l => l.Contains("[" + GhostNearVesselTrace.Tag + "]"));
        }
    }
}
