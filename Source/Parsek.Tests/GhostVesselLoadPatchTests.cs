using System;
using System.Collections.Generic;
using System.IO;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    [Collection("Sequential")]
    public class GhostVesselLoadPatchTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostVesselLoadPatchTests()
        {
            ParsekLog.ResetTestOverrides();
            GhostMapVessels.ResetForTesting();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostMapVessels.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>
        /// KSP retries Vessel.GoOffRails on every FixedUpdate while a ghost is in
        /// physics range, and the Harmony prefix returns false to keep it on rails.
        /// The 2026-04-26_2357_newest playtest captured 2941 raw Verbose lines for
        /// a single ghost PID in 25 seconds (~117 Hz). LogBlockedOffRails must
        /// coalesce the per-frame stream so the first block emits and identical
        /// repeats stay silent.
        /// </summary>
        [Fact]
        public void LogBlockedOffRails_RepeatedCallsSamePid_EmitOnceForStableName()
        {
            GhostVesselLoadPatch.LogBlockedOffRails(940887686u, "Ghost: Kerbal X");

            int initialCount = 0;
            for (int i = 0; i < logLines.Count; i++)
            {
                if (logLines[i].Contains("[GhostMap]")
                    && logLines[i].Contains("Blocked GoOffRails")
                    && logLines[i].Contains("pid=940887686"))
                    initialCount++;
            }
            Assert.Equal(1, initialCount);

            logLines.Clear();
            for (int i = 0; i < 100; i++)
                GhostVesselLoadPatch.LogBlockedOffRails(940887686u, "Ghost: Kerbal X");

            int respam = 0;
            foreach (var l in logLines)
            {
                if (l.Contains("[GhostMap]") && l.Contains("Blocked GoOffRails"))
                    respam++;
            }
            Assert.Equal(0, respam);
        }

        /// <summary>
        /// Each ghost PID gets its own VerboseOnChange identity slot. Two
        /// distinct ghosts must each emit on first block; cross-PID alternation
        /// must not ping-pong like a shared identity would.
        /// </summary>
        [Fact]
        public void LogBlockedOffRails_DistinctPids_EachEmitsOnceAndStaysSilent()
        {
            GhostVesselLoadPatch.LogBlockedOffRails(100u, "Ghost: A");
            GhostVesselLoadPatch.LogBlockedOffRails(200u, "Ghost: B");

            int firstA = 0, firstB = 0;
            foreach (var l in logLines)
            {
                if (!l.Contains("Blocked GoOffRails")) continue;
                if (l.Contains("pid=100")) firstA++;
                else if (l.Contains("pid=200")) firstB++;
            }
            Assert.Equal(1, firstA);
            Assert.Equal(1, firstB);

            logLines.Clear();
            for (int i = 0; i < 50; i++)
            {
                GhostVesselLoadPatch.LogBlockedOffRails(100u, "Ghost: A");
                GhostVesselLoadPatch.LogBlockedOffRails(200u, "Ghost: B");
            }

            int respam = 0;
            foreach (var l in logLines)
            {
                if (l.Contains("[GhostMap]") && l.Contains("Blocked GoOffRails"))
                    respam++;
            }
            Assert.Equal(0, respam);
        }

        /// <summary>
        /// The Vessel.Load postfix acts on ghost map vessels only, and only when the load
        /// really happened: a real vessel that loads keeps its colliders and stock
        /// tolerances, and a ghost load the never-load prefix refused (Harmony still runs
        /// the postfix) is not hardened or logged as a load.
        /// </summary>
        [Fact]
        public void LoadedInertGate_OnlyGhostMapPidsThatReallyLoaded()
        {
            const uint ghostPid = 3236074800u;
            const uint realPid = 2614652043u;
            GhostMapPresence.ghostMapVesselPids.Add(ghostPid);
            try
            {
                Assert.True(GhostVesselLoadedInertPatch.ShouldMakeInert(ghostPid, loaded: true));
                Assert.False(GhostVesselLoadedInertPatch.ShouldMakeInert(ghostPid, loaded: false));
                Assert.False(GhostVesselLoadedInertPatch.ShouldMakeInert(realPid, loaded: true));
                Assert.False(GhostVesselLoadedInertPatch.ShouldMakeInert(realPid, loaded: false));
            }
            finally
            {
                GhostMapPresence.ghostMapVesselPids.Remove(ghostPid);
            }
            Assert.False(GhostVesselLoadedInertPatch.ShouldMakeInert(ghostPid, loaded: true));
        }

        /// <summary>
        /// The Vessel.Load belt refuses exactly the ghost map vessels: a real vessel (and a
        /// pid that stopped being a ghost) loads as stock would.
        /// </summary>
        [Fact]
        public void NeverLoadBelt_RefusesOnlyGhostMapPids()
        {
            const uint ghostPid = 3236074800u;
            const uint realPid = 2614652043u;
            GhostMapPresence.ghostMapVesselPids.Add(ghostPid);
            try
            {
                Assert.True(GhostVesselNeverLoadPatch.ShouldRefuse(ghostPid));
                Assert.False(GhostVesselNeverLoadPatch.ShouldRefuse(realPid));
            }
            finally
            {
                GhostMapPresence.ghostMapVesselPids.Remove(ghostPid);
            }
            Assert.False(GhostVesselNeverLoadPatch.ShouldRefuse(ghostPid));
        }

        [Fact]
        public void LogGhostVesselMadeInert_NamesVesselPidAndCounts()
        {
            GhostMapVessels.LogGhostVesselMadeInert(
                3236074800u, "Ghost: Single Point Holder", 1, 2, 3, "Vessel.Load");

            Assert.Contains(logLines, l => l.Contains("[GhostMap]")
                && l.Contains("Ghost vessel made physics-inert on load: vessel='Ghost: Single Point Holder' pid=3236074800 parts=1 collidersDisabled=2 renderersDisabled=3 for Vessel.Load"));
        }

        // ---- P3-05: the foreign-lane branch of the map icon click and the switch block ----

        private int CountForeignLaneLines()
        {
            int n = 0;
            foreach (var l in logLines)
                if (l.Contains("foreign-lane ghost")) n++;
            return n;
        }

        [Fact]
        public void ARefusedAction_SaysWhoseGhostItIs_OnlyForARival()
        {
            GhostMapVessels.Register(4243u, GhostMapVesselOwner.OwnTimeline);
            GhostMapVessels.RegisterForeignForTesting(4242u, "lane-B", "rec-B7");

            Assert.Equal("<b>Ana - Kerbal X</b> is a rival's ghost and cannot be flown.",
                ForeignLaneGhostRefusal.RefusedText(4242u, "Ghost: Ana - Kerbal X", "flown", "own"));
            Assert.Equal("own", ForeignLaneGhostRefusal.RefusedText(4243u, "Ghost: Kerbal X", "flown", "own"));
            Assert.Null(ForeignLaneGhostRefusal.RefusedText(9999u, "Kerbal X", "renamed", null));
        }

        /// <summary>The own timeline's text about a ghost is a promise that a rival's ghost does not keep.</summary>
        [Fact]
        public void EveryScreenTextOfARefusedGhost_AsksWhoseItIsFirst()
        {
            string patches = Path.Combine(GrepAuditTests.ResolveRepoRoot(), "Source", "Parsek", "Patches");
            int found = 0;
            foreach (string file in Directory.GetFiles(patches, "*.cs"))
            {
                string source = File.ReadAllText(file);
                for (int at = source.IndexOf("</b> is a ghost vessel", StringComparison.Ordinal); at >= 0;
                    at = source.IndexOf("</b> is a ghost vessel", at + 1, StringComparison.Ordinal))
                {
                    found++;
                    int from = Math.Max(0, at - 1100);
                    Assert.Matches(@"RefusedText\(|ShouldRefuseForeignLaneGhost\(", source.Substring(from, at - from));
                }
            }
            Assert.Equal(4, found);
        }

        /// <summary>
        /// The switch block refuses a foreign-lane ghost with one line naming its own site; a
        /// foreign owner with no recording id prints the "(none)" placeholder.
        /// </summary>
        [Fact]
        public void VesselSwitch_ForeignLaneGhost_IsRefusedWithOneLine()
        {
            GhostMapVessels.RegisterForeignForTesting(5150u, "lane-C", null);

            Assert.True(GhostVesselSwitchPatch.ShouldRefuseForeignLaneGhost(5150u));

            Assert.Equal(1, CountForeignLaneLines());
            Assert.Contains(logLines, l => l.Contains("[VERBOSE][GhostMap]")
                && l.Contains("foreign-lane ghost vessel-switch pid=5150 lane=lane-C recording=(none)"));
        }

        [Fact]
        public void VesselSwitch_OwnTimelineGhostAndNonGhost_AreNotRefused()
        {
            GhostMapVessels.Register(5151u, GhostMapVesselOwner.OwnTimeline);
            GhostMapVessels.RegisterForeignForTesting(5150u, "lane-C", "rec-C1");

            Assert.False(GhostVesselSwitchPatch.ShouldRefuseForeignLaneGhost(5151u));
            Assert.False(GhostVesselSwitchPatch.ShouldRefuseForeignLaneGhost(9999u));
            Assert.Equal(0, CountForeignLaneLines());
        }

        /// <summary>
        /// The answer follows the owner record: once the foreign pid is unregistered (or the
        /// own-timeline teardown ran and kept it), the decision tracks the live record.
        /// </summary>
        [Fact]
        public void ForeignLaneDecision_FollowsTheOwnerRecord()
        {
            GhostMapVessels.RegisterForeignForTesting(6000u, "lane-D", "rec-D2");
            GhostMapVessels.UnregisterAllOwnTimeline();
            Assert.True(GhostVesselSwitchPatch.ShouldRefuseForeignLaneGhost(6000u));

            GhostMapVessels.Unregister(6000u);
            Assert.False(GhostVesselSwitchPatch.ShouldRefuseForeignLaneGhost(6000u));
        }

        /// <summary>The query itself: the owner of a foreign pid, nothing for an own or unknown pid.</summary>
        [Fact]
        public void TryGetForeignOwner_AnswersOnlyForAForeignPid()
        {
            GhostMapVessels.Register(7001u, GhostMapVesselOwner.OwnTimeline);
            GhostMapVessels.RegisterForeignForTesting(7002u, "lane-E", "rec-E3");

            Assert.False(GhostMapVessels.TryGetForeignOwner(7001u, out _));
            Assert.False(GhostMapVessels.TryGetForeignOwner(7003u, out _));
            Assert.True(GhostMapVessels.TryGetForeignOwner(7002u, out GhostMapVesselOwner owner));
            Assert.Equal("lane-E", owner.LaneId);
            Assert.Equal("rec-E3", owner.RecordingId);
            Assert.False(owner.IsOwnTimeline);
        }
    }
}
