using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo LOG-RATE-KEYS-GROW-PER-REWIND-CYCLE (lane RFF-8 `2026-11-30_1451`): every
    /// rewind + Warp to time cycle rebuilt three ghost map ProtoVessels with fresh pids and
    /// handed them off to spawned vessels, leaving six log keys per cycle behind: per pid the
    /// rate keys `MapRender|shadow-locate-PID` and `GhostMap|dominant-body-suppressed-PID`, and
    /// the on-change identities `GhostMap|visible-window-none|PID` and
    /// `GhostMapSituation|ghost-situation|PID`. Removing a ghost now forgets them.
    /// </summary>
    [Collection("Sequential")]
    public class GhostPidLogKeyForgetTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public GhostPidLogKeyForgetTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ClockOverrideForTesting = () => 1000.0;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // The four per-ghost-pid key shapes the RFF-8 log carried, written as the sites write
        // them. The situation line goes through the real GhostMapSituationPolicy.Apply.
        private static void LogLikeOneGhostFrame(uint pid)
        {
            string p = pid.ToString(CultureInfo.InvariantCulture);
            ParsekLog.VerboseRateLimited("MapRender", "shadow-locate-" + p, "shadow pid=" + p, 2.0);
            ParsekLog.VerboseRateLimited("GhostMap", "dominant-body-suppressed-" + p,
                () => "Suppressed KSP on-rails dominant-body SOI transition for ghost pid=" + p, 5.0);
            ParsekLog.VerboseOnChange("GhostMap", "visible-window-none|" + p, "none|rec=38",
                "Map-visible orbit window unavailable pid=" + p);
            Vessel.Situations situation = Vessel.Situations.ORBITING;
            Vessel.Situations lastSituation = Vessel.Situations.SUB_ORBITAL;
            GhostMapSituationPolicy.Apply(pid, "Ghost: P1", Vessel.Situations.ORBITING,
                Vessel.Situations.ORBITING, false, false, null, "create",
                ref situation, ref lastSituation);
        }

        [Fact]
        public void TenRewindCycles_ThreeFreshGhostsEach_KeyTablesStayFlat()
        {
            // Stable keys present before the soak (a ghost that is never removed).
            LogLikeOneGhostFrame(42u);
            int rateBase = ParsekLog.RateLimitKeyCount;
            int onChangeBase = ParsekLog.OnChangeKeyCount;
            Assert.Equal(2, rateBase);
            Assert.Equal(2, onChangeBase);

            uint nextPid = 3516295790u;
            for (int cycle = 0; cycle < 10; cycle++)
            {
                var pids = new uint[] { nextPid++, nextPid++, nextPid++ };
                int rateBefore = ParsekLog.RateLimitKeyCount;
                foreach (uint pid in pids)
                    LogLikeOneGhostFrame(pid);
                // The six keys a cycle adds (RFF-8 measured exactly +6 on each table).
                Assert.Equal(rateBefore + 6, ParsekLog.RateLimitKeyCount);
                Assert.Equal(onChangeBase + 6, ParsekLog.OnChangeKeyCount);

                // The tracking-station handoff removes each ghost through its own path.
                foreach (uint pid in pids)
                    Assert.Equal(4, GhostMapPresence.ForgetGhostPidLogKeys(pid, "tracking-station-spawn-handoff"));
            }

            // The forget is silent and adds no key of its own: both tables are back to base.
            Assert.Equal(rateBase, ParsekLog.RateLimitKeyCount);
            Assert.Equal(onChangeBase, ParsekLog.OnChangeKeyCount);
        }

        [Fact]
        public void BatchForget_RemovesEveryRemovedGhost_KeepsOthers()
        {
            LogLikeOneGhostFrame(42u);
            LogLikeOneGhostFrame(1001u);
            LogLikeOneGhostFrame(1002u);
            int removed = GhostMapPresence.ForgetGhostPidLogKeys(new List<uint> { 1001u, 1002u }, "scene-teardown");
            Assert.Equal(8, removed);
            Assert.Equal(2, ParsekLog.RateLimitKeyCount); // 42's two; the forget adds none
            Assert.Equal(2, ParsekLog.OnChangeKeyCount);
        }

        [Theory]
        [InlineData("MapRender|shadow-locate-1001", true)]
        [InlineData("GhostMap|visible-window-stored-bounds|1001|expired", true)]
        [InlineData("GhostMap|visible-window-none|10011", false)]
        [InlineData("GhostMap|visible-window-none|21001", false)]
        [InlineData("GhostMap|rec-1001x", true)]
        [InlineData("GhostMap|remove-all-empty|scene", false)]
        [InlineData("", false)]
        public void KeyNamesAnyToken_MatchesWholeDigitRunsOnly(string key, bool expected)
        {
            var tokens = new HashSet<string>(StringComparer.Ordinal) { "1001" };
            Assert.Equal(expected, ParsekLog.KeyNamesAnyToken(key, tokens));
        }

        // The removal paths need a live Vessel, so the wiring is pinned on the source: every
        // production ghost removal (single, per recording, overlap instance, ProtoVessel strip, foreign lane)
        // forgets the pid right where it leaves the ghost set, and the remove-all forgets the
        // pids it collected. The between-test-run reset in GhostMapPresence.cs is not wired.
        [Fact]
        public void EveryProductionGhostRemoval_ForgetsThePidLogKeys()
        {
            string ghostDir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost");
            int removals = 0;
            foreach (string name in new[] { "GhostMapVessels.cs", "GhostMapPresence.ProtoVesselLifecycle.cs", "GhostMapPresence.OverlapInstances.cs" })
            {
                string[] lines = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(
                    System.IO.Path.Combine(ghostDir, name))).Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i].Trim();
                    if (!code.StartsWith("GhostMapVessels.Unregister(", StringComparison.Ordinal)
                        && !code.StartsWith("Unregister(", StringComparison.Ordinal))
                        continue;
                    removals++;
                    Assert.True(i + 1 < lines.Length && lines[i + 1].Contains("ForgetGhostPidLogKeys("),
                        name + ":" + (i + 1) + " removes a ghost pid without forgetting its log keys");
                }
            }
            Assert.Equal(5, removals);

            string lifecycle = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(
                System.IO.Path.Combine(ghostDir, "GhostMapPresence.ProtoVesselLifecycle.cs")));
            Assert.Contains("ForgetGhostPidLogKeys(removedGhostPids, reason);", lifecycle);
        }

        [Fact]
        public void ForgetGhostPidLogKeys_PidZero_RemovesNothing()
        {
            ParsekLog.VerboseRateLimited("GhostMap", "x-0", "zero");
            Assert.Equal(0, GhostMapPresence.ForgetGhostPidLogKeys(0u, "test"));
            Assert.Equal(1, ParsekLog.RateLimitKeyCount);
        }
    }
}
