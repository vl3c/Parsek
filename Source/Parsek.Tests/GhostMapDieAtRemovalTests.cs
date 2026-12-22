using System;
using System.Collections.Generic;
using System.Reflection;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// GHOST-MAP-DIE-NRE-AT-QUIT: RemoveAllGhostVessels must not call stock Vessel.Die once stock's
    /// FlightGlobals is gone (Die reads FlightGlobals.fetch right after onVesselWillDestroy and
    /// throws there), and must not call it on an empty map entry.
    /// </summary>
    [Collection("Sequential")]
    public class GhostMapDieAtRemovalTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostMapDieAtRemovalTests()
        {
            ParsekProcess.ResetApplicationQuittingForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekProcess.ResetApplicationQuittingForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void Decide_LiveFlightGlobals_CallsDie()
        {
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.CallDie,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: true, flightGlobalsAlive: true, applicationQuitting: false));
        }

        [Fact]
        public void Decide_FlightGlobalsGone_SkipsDie()
        {
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipFlightGlobalsGone,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: true, flightGlobalsAlive: false, applicationQuitting: false));
        }

        [Fact]
        public void Decide_NoVessel_SkipsDie_WhateverFlightGlobals()
        {
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipNoVessel,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: false, flightGlobalsAlive: true, applicationQuitting: false));
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipNoVessel,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: false, flightGlobalsAlive: false, applicationQuitting: false));
        }

        [Fact]
        public void RemoveAll_EmptyEntry_NoDieThrowWarn_LogsTheSkipSummary_AndClearsTheMap()
        {
            var byIndex = (Dictionary<int, Vessel>)typeof(GhostMapPresence)
                .GetField("vesselsByRecordingIndex", BindingFlags.NonPublic | BindingFlags.Static)
                .GetValue(null);
            byIndex[3] = null;

            GhostMapPresence.RemoveAllGhostVessels("scene-cleanup", sceneTeardown: true);

            Assert.DoesNotContain(logLines, l => l.Contains("Die() threw"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][INFO][GhostMap]")
                && l.Contains("RemoveAllGhostVessels: Die() skipped (reason=scene-cleanup")
                && l.Contains("noVessel=1")
                && l.Contains("died=0"));
            Assert.Empty(byIndex);
        }

        [Fact]
        public void Decide_ApplicationQuitting_SkipsDie_EvenWithLiveFlightGlobals()
        {
            // TS-QUIT-BUILDVESSELSLIST-NRE: after the quit latch Unity is destroying the vessels.
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipApplicationQuitting,
                GhostMapPresence.DecideGhostDieAtRemoval(
                    vesselPresent: true, flightGlobalsAlive: true, applicationQuitting: true));
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipFlightGlobalsGone,
                GhostMapPresence.DecideGhostDieAtRemoval(
                    vesselPresent: true, flightGlobalsAlive: false, applicationQuitting: true));
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipNoVessel,
                GhostMapPresence.DecideGhostDieAtRemoval(
                    vesselPresent: false, flightGlobalsAlive: true, applicationQuitting: true));
        }

        [Fact]
        public void BuildVesselsListLeftVisible_AfterQuitLatch_LogsVerboseNotWarn()
        {
            ParsekProcess.MarkApplicationQuitting("test");
            var exception = new NullReferenceException("stock shutdown race");

            Exception result = GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 0,
                ghostVesselCount: 0,
                ghostMissingOrbitRendererCount: 0,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: false);

            Assert.Same(exception, result);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") && l.Contains("left visible"));
            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][VERBOSE][GhostMap]")
                && l.Contains("exception left visible")
                && l.Contains("applicationQuitting=1"));
        }

        [Fact]
        public void BuildVesselsListLeftVisible_BeforeQuitLatch_StillWarns()
        {
            var exception = new NullReferenceException("stock shutdown race");

            GhostTrackingBuildVesselsListPatch.FinalizeBuildVesselsListExceptionForTesting(
                exception,
                totalVessels: 0,
                ghostVesselCount: 0,
                ghostMissingOrbitRendererCount: 0,
                nonGhostMissingOrbitRendererCount: 0,
                firstMissingOrbitRendererIsGhost: false);

            Assert.Contains(logLines, l =>
                l.Contains("[Parsek][WARN][GhostMap]")
                && l.Contains("exception left visible")
                && !l.Contains("applicationQuitting"));
        }
    }
}
