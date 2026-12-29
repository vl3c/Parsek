using System;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo WATCH-PROXIMITY-TOAST (owner request 2026-12-01 20:10Z): during a watch or a rewatch
    /// the nearby-spawn proximity scan measured from the camera's vessel (a far watch's drone
    /// parked on the watched ghost), so the ghost's own end spawn posted "a vessel is close".
    /// The scan, its notice and its Real Spawn Control candidates stand down while any watch runs.
    /// </summary>
    public class WatchProximityStandDownTests
    {
        [Theory]
        [InlineData(false, false, false)]   // no watch: the scan runs
        [InlineData(true, false, true)]     // near watch
        [InlineData(true, true, true)]      // far watch (the watch and its drone)
        [InlineData(false, true, true)]     // the drone alone (a far watch between watch states)
        public void ShouldSkipProximityForWatch_TruthTable(bool watching, bool drone, bool expected)
        {
            Assert.Equal(expected, ParsekFlightSpawnHost.ShouldSkipProximityForWatch(watching, drone));
        }

        [Fact]
        public void TheScan_StandsDownBeforeItReadsTheActiveVesselOrNotifies()
        {
            string src = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlightSpawnHost.cs"));
            string body = FarWatchSource.Body(src, "internal void UpdateProximityCheck()");
            int clear = body.IndexOf("host.nearbySpawnCandidates.Clear();", StringComparison.Ordinal);
            int skip = body.IndexOf("if (SkipProximityForWatch()) return;", StringComparison.Ordinal);
            int active = body.IndexOf("BorrowedFocus.FlownVessel()", StringComparison.Ordinal);
            Assert.DoesNotContain("FlightGlobals.ActiveVessel", body);
            int notify = body.IndexOf("NotifyNewProximityCandidates(", StringComparison.Ordinal);
            Assert.True(clear >= 0 && skip > clear, "the candidates are cleared, so Real Spawn Control lists none during a watch");
            Assert.True(active > skip && notify > skip, "the stand-down precedes the active-vessel read and the notice");
            string helper = FarWatchSource.Body(src, "private bool SkipProximityForWatch()");
            Assert.Contains("ShouldSkipProximityForWatch(watching, drone)", helper);
            Assert.Contains("host.IsWatchingGhost", helper);
            Assert.Contains("CameraDroneIdentity.Exists", helper);
        }
    }
}
