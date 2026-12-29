using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo GHOST-MAP-VESSEL-NEVER-LOADED: a ghost map vessel is a real Owned Vessel, and stock
    /// Vessel.Update loads any unloaded vessel inside its own load range. The policy zeroes that
    /// range on every situation (stock's own "Distance &lt; load" is then false at every
    /// distance), a Vessel.Load prefix refuses a ghost as the belt, the inert postfix runs only
    /// for a load that really happened, and the career fences and the award belt refuse a ghost
    /// map vessel's events and awards with the drone's behaviour unchanged.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapLoadPolicyTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostMapLoadPolicyTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostMapPresence.ResetForTesting();
            CameraDroneIdentity.ResetForTesting();
            FarWatchAwardScope.ResetForTesting();
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            CameraDroneIdentity.ResetForTesting();
            FarWatchAwardScope.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // ---- stock's load test and the zeroed range ----

        [Theory]
        [InlineData(0f, 2250f, true)]
        [InlineData(2249f, 2250f, true)]
        [InlineData(2250f, 2250f, false)]
        [InlineData(100f, 0f, false)]
        [InlineData(0f, 0f, false)]
        [InlineData(-1f, 0f, true)] // a negative distance cannot occur (Vector3.Distance)
        [InlineData(float.NaN, 2250f, false)]
        [InlineData(float.NaN, 0f, false)]
        [InlineData(float.PositiveInfinity, 0f, false)]
        public void StockWouldLoad_IsStocksStrictLessThan(float distance, float load, bool expected)
        {
            Assert.Equal(expected, GhostMapLoadPolicy.StockWouldLoad(distance, load));
        }

        [Fact]
        public void ZeroRange_NeverLoadsAtAnyRealDistance()
        {
            float[] distances = { 0f, 0.001f, 1f, 100f, 2250f, 1e6f, float.MaxValue, float.NaN };
            foreach (float d in distances)
                Assert.False(GhostMapLoadPolicy.StockWouldLoad(d, GhostMapLoadPolicy.NeverLoadRange),
                    "distance " + d.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }

        [Fact]
        public void ApplyNeverLoadRanges_ZeroesEveryLoadAndKeepsTheRest()
        {
            var ranges = new VesselRanges();
            float unloadBefore = ranges.orbit.unload;
            float packBefore = ranges.landed.pack;
            float unpackBefore = ranges.flying.unpack;
            Assert.False(GhostMapLoadPolicy.IsNeverInLoadRange(ranges));

            int written = GhostMapLoadPolicy.ApplyNeverLoadRanges(ranges);

            Assert.Equal(GhostMapLoadPolicy.SituationCount, written);
            foreach (VesselRanges.Situation s in new[] { ranges.prelaunch, ranges.landed, ranges.splashed,
                         ranges.flying, ranges.subOrbital, ranges.orbit, ranges.escaping })
                Assert.Equal(0f, s.load);
            Assert.Equal(unloadBefore, ranges.orbit.unload);
            Assert.Equal(packBefore, ranges.landed.pack);
            Assert.Equal(unpackBefore, ranges.flying.unpack);
            Assert.True(GhostMapLoadPolicy.IsNeverInLoadRange(ranges));
        }

        [Fact]
        public void ApplyNeverLoadRanges_OnACopy_LeavesTheDefaultsAlone()
        {
            // Vessel.Awake gives each vessel new VesselRanges(PhysicsGlobals.VesselRangesDefault):
            // zeroing the ghost's copy must not move any other vessel's ranges.
            var defaults = new VesselRanges();
            float defaultOrbitLoad = defaults.orbit.load;
            var ghostCopy = new VesselRanges(defaults);

            GhostMapLoadPolicy.ApplyNeverLoadRanges(ghostCopy);

            Assert.Equal(defaultOrbitLoad, defaults.orbit.load);
            Assert.False(GhostMapLoadPolicy.IsNeverInLoadRange(defaults));
            Assert.True(GhostMapLoadPolicy.IsNeverInLoadRange(ghostCopy));
        }

        [Fact]
        public void RangesAModWroteAgain_AreZeroedOnce()
        {
            var ranges = new VesselRanges();
            Assert.True(GhostMapLoadPolicy.RestoreNeverLoadRanges(ranges));
            Assert.True(GhostMapLoadPolicy.IsNeverInLoadRange(ranges));
            Assert.False(GhostMapLoadPolicy.RestoreNeverLoadRanges(ranges));
            Assert.False(GhostMapLoadPolicy.RestoreNeverLoadRanges(null));
        }

        [Fact]
        public void OneSituationLeftLoading_IsNotNeverInRange()
        {
            var ranges = new VesselRanges();
            GhostMapLoadPolicy.ApplyNeverLoadRanges(ranges);
            ranges.escaping.load = 10f;
            Assert.False(GhostMapLoadPolicy.IsNeverInLoadRange(ranges));
        }

        [Fact]
        public void NullRanges_WriteNothing()
        {
            Assert.Equal(0, GhostMapLoadPolicy.ApplyNeverLoadRanges((VesselRanges)null));
            Assert.False(GhostMapLoadPolicy.IsNeverInLoadRange(null));
            GhostMapLoadPolicy.ApplyNeverLoadRanges((Vessel)null, "test");
            Assert.DoesNotContain(logLines, l => l.Contains("load range zeroed"));
        }

        [Fact]
        public void FormatNeverLoadRanges_NamesVesselPidAndSituations()
        {
            string line = GhostMapLoadPolicy.FormatNeverLoadRanges(3236074800u, "Ghost: CS Orbiter", 7, "rec-1");
            Assert.Equal("Ghost vessel load range zeroed: vessel='Ghost: CS Orbiter' pid=3236074800 " +
                "situations=7/7 for rec-1 (stock never loads it)", line);
        }

        // ---- the Vessel.Load belt and the inert postfix ----

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void ShouldRefuseLoad_IsTheGhostSet(bool isGhost, bool expected)
        {
            Assert.Equal(expected, GhostMapLoadPolicy.ShouldRefuseLoad(isGhost));
        }

        [Theory]
        [InlineData(true, true, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        public void ShouldMakeInertAfterLoad_OnlyARealGhostLoad(bool isGhost, bool loaded, bool expected)
        {
            Assert.Equal(expected, GhostMapLoadPolicy.ShouldMakeInertAfterLoad(isGhost, loaded));
        }

        [Fact]
        public void LogRefusedLoad_OncePerGhost_AgainAfterTheGhostIsForgotten()
        {
            const uint a = 3236074800u;
            const uint b = 1111111111u;
            for (int i = 0; i < 5; i++)
                GhostMapLoadPolicy.LogRefusedLoad(a, "Ghost: A");
            GhostMapLoadPolicy.LogRefusedLoad(b, "Ghost: B");

            Assert.Equal(1, Count("[GhostMap]", "Refused Vessel.Load for ghost map vessel 'Ghost: A' pid=3236074800"));
            Assert.Equal(1, Count("[GhostMap]", "Refused Vessel.Load for ghost map vessel 'Ghost: B' pid=1111111111"));

            GhostMapPresence.ForgetGhostPidLogKeys(a, "test");
            GhostMapLoadPolicy.LogRefusedLoad(a, "Ghost: A");
            Assert.Equal(2, Count("[GhostMap]", "pid=3236074800 - a ghost map vessel is never loaded"));
        }

        // ---- the career fences ----

        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        public void ShouldFenceGhostEvent_IsTheGhostSet(bool isGhost, bool expected)
        {
            Assert.Equal(expected, FarWatchFencePolicy.ShouldFenceGhostEvent(isGhost));
        }

        [Fact]
        public void FenceEventVessel_NullVessel_RunsStock()
        {
            Assert.False(FarWatchFenceTargets.FenceEventVessel(null, "ReachSituation.OnVesselSituationChange"));
            Assert.False(GhostMapCareerFenceTargets.FenceGhostEvent(null, "EnterOrbit.OnEnterOrbit"));
            Assert.DoesNotContain(logLines, l => l.Contains("fenced "));
        }

        [Fact]
        public void LogGhostFenced_NamesSiteAndPid()
        {
            FarWatchFencePolicy.LogGhostFenced("EnterOrbit.OnEnterOrbit", 3236074800u);
            Assert.Equal(1, Count("[FarWatchFence]",
                "fenced EnterOrbit.OnEnterOrbit vessel=3236074800 for a ghost map vessel"));
        }

        private static string FencePatchSource()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Patches", "FarWatchCareerFencePatches.cs");
            return SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
        }

        [Fact]
        public void FenceEventVessel_AsksTheDroneBeforeTheGhost()
        {
            string src = FencePatchSource();
            int start = src.IndexOf("internal static bool FenceEventVessel(", StringComparison.Ordinal);
            Assert.True(start >= 0);
            int drone = src.IndexOf("ShouldFenceEvent(EventVesselIsDrone(v))", start, StringComparison.Ordinal);
            int ghost = src.IndexOf("ShouldFenceGhostEvent(EventVesselIsGhostMapVessel(v", start, StringComparison.Ordinal);
            Assert.True(drone > start, "the drone's fence is asked");
            Assert.True(ghost > drone, "the ghost fence comes after the drone's, so the drone is unchanged");
        }

        [Theory]
        [InlineData("ReachDestination.OnVesselSOIChange")]
        [InlineData("ReachSituation.OnVesselSituationChange")]
        [InlineData("ReachFlightEnvelope.OnVesselChange")]
        [InlineData("VesselDestinationParameter.CheckFlightLog")]
        [InlineData("CelestialBodyReturn.OnVesselSituationChange")]
        public void EveryEventFence_RoutesThroughTheSharedFence(string site)
        {
            Assert.Contains("FarWatchFenceTargets.FenceEventVessel(", FencePatchSource());
            Assert.Contains("\"" + site + "\");", FencePatchSource());
            Assert.DoesNotContain("LogFenced(\"" + site + "\"", FencePatchSource());
        }

        // ---- the award belt ----

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public void ShouldStamp_DroneOrGhostHost(bool droneExists, bool hostIsGhost, bool expected)
        {
            Assert.Equal(expected, FarWatchAwardScope.ShouldStamp(droneExists, hostIsGhost));
        }

        [Theory]
        [InlineData(true, true, true, true)]
        [InlineData(true, true, false, false)]
        [InlineData(true, false, true, false)]
        [InlineData(false, true, true, false)]
        public void IsGhostAttributed_Table(bool node, bool frame, bool ghost, bool expected)
        {
            Assert.Equal(expected, FarWatchAwardScope.IsGhostAttributed(node, frame, ghost));
        }

        [Fact]
        public void ShouldRefuseAward_GhostStampOnThisNode_RefusedWithNoDrone()
        {
            var node = new ProgressNode("Orbit", false);
            FarWatchAwardScope.Stamp(node, 3236074800u, Guid.NewGuid(),
                FarWatchAwardScope.ReadFrameCountForStamp(), hostIsGhostMapVessel: true);

            Assert.True(FarWatchAwardScope.ShouldRefuseAward(node, "OnProgressComplete", "Kerbin/Orbit"));
            Assert.Equal(1, Count("[FarWatchFence]",
                "award not booked: OnProgressComplete node=Kerbin/Orbit is a ghost map vessel's (pid=3236074800)"));
        }

        [Fact]
        public void ShouldRefuseAward_GhostStampOnAnotherNode_Booked()
        {
            var stamped = new ProgressNode("Orbit", false);
            var other = new ProgressNode("Landing", false);
            FarWatchAwardScope.Stamp(stamped, 3236074800u, Guid.NewGuid(),
                FarWatchAwardScope.ReadFrameCountForStamp(), hostIsGhostMapVessel: true);

            Assert.False(FarWatchAwardScope.ShouldRefuseAward(other, "OnProgressComplete", "Kerbin/Landing"));
            Assert.DoesNotContain(logLines, l => l.Contains("award not booked"));
        }

        [Fact]
        public void ShouldRefuseAward_RealHostStamp_Booked()
        {
            var node = new ProgressNode("Orbit", false);
            FarWatchAwardScope.Stamp(node, 2614652043u, Guid.NewGuid(),
                FarWatchAwardScope.ReadFrameCountForStamp(), hostIsGhostMapVessel: false);

            Assert.False(FarWatchAwardScope.ShouldRefuseAward(node, "OnProgressComplete", "Kerbin/Orbit"));
            Assert.DoesNotContain(logLines, l => l.Contains("award not booked"));
        }

        [Fact]
        public void Clear_DropsTheGhostStamp()
        {
            var node = new ProgressNode("Orbit", false);
            FarWatchAwardScope.Stamp(node, 3236074800u, Guid.NewGuid(),
                FarWatchAwardScope.ReadFrameCountForStamp(), hostIsGhostMapVessel: true);
            FarWatchAwardScope.Clear();

            Assert.False(FarWatchAwardScope.ShouldRefuseAward(node, "OnProgressComplete", "Kerbin/Orbit"));
        }

        private int Count(string tag, string text)
        {
            int n = 0;
            foreach (string l in logLines)
                if (l.Contains(tag) && l.Contains(text))
                    n++;
            return n;
        }
    }
}
