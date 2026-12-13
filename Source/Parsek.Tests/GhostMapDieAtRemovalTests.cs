using System;
using System.Collections.Generic;
using System.Reflection;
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
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        [Fact]
        public void Decide_LiveFlightGlobals_CallsDie()
        {
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.CallDie,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: true, flightGlobalsAlive: true));
        }

        [Fact]
        public void Decide_FlightGlobalsGone_SkipsDie()
        {
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipFlightGlobalsGone,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: true, flightGlobalsAlive: false));
        }

        [Fact]
        public void Decide_NoVessel_SkipsDie_WhateverFlightGlobals()
        {
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipNoVessel,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: false, flightGlobalsAlive: true));
            Assert.Equal(GhostMapPresence.GhostDieAtRemoval.SkipNoVessel,
                GhostMapPresence.DecideGhostDieAtRemoval(vesselPresent: false, flightGlobalsAlive: false));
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
    }
}
