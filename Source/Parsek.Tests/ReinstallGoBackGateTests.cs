using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 7 (2026-12-18): going back in time to before a reinstall is blocked like
    /// going back to before a first install. Every way back (Rewind to Launch, Re-Fly, Warp to
    /// time, warp to the career start, the Re-Fly Retry) refuses a target dated before the
    /// save's latest reinstall (<see cref="UninstallGapTakeover.LatestResumeUT"/>) with
    /// <see cref="UninstallGapTakeover.BeforeReinstallReason"/>; a Mission Rewatch, a visit
    /// that puts the save back, is the one exception. This makes the review's B1 / B2 holes
    /// (a ledger cut before ResumeUT) unreachable.
    /// </summary>
    [Collection("Sequential")]
    public class ReinstallGoBackGateTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;
        private readonly GameScenes previousScene;
        private readonly bool priorStoreSuppress;

        private const double LastSaveUT = 300.0;
        private const double ResumeUT = 500.0;

        public ReinstallGoBackGateTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RewindInvokeContext.Clear();
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = null;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            RewindInvoker.NowUtProviderForTesting = null;

            previousScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.FLIGHT;

            tempDir = Path.Combine(Path.GetTempPath(),
                "parsek-reinstall-gate-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = previousScene;
            RewindInvokeContext.Clear();
            RewindInvoker.PreconditionCache.InvalidateForTesting();
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = null;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = null;
            RewindInvoker.NowUtProviderForTesting = null;
            RewindContext.ResetForTesting();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
            catch { }
        }

        // ---------- helpers ----------------------------------------------

        private static void ArmGap(double lastSaveUT = LastSaveUT, double resumeUT = ResumeUT, string id = "gap_r7")
        {
            Ledger.AddGapTakeover(new GapTakeoverRecord(id, resumeUT, lastSaveUT));
        }

        /// <summary>A committed recording that owns its own launch save, launched at <paramref name="startUT"/>.</summary>
        private static Recording LaunchOwner(string id, double startUT)
        {
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = "Ship " + id,
                RewindSaveFileName = "parsek_rw_" + id,
                ExplicitStartUT = startUT,
                ExplicitEndUT = startUT + 100.0,
            };
            return rec;
        }

        private static RewindPoint Rp(string id, double ut)
        {
            return new RewindPoint
            {
                RewindPointId = id,
                BranchPointId = "bp_" + id,
                UT = ut,
                QuicksaveFilename = "Parsek/RewindPoints/" + id + ".sfs",
                SessionProvisional = false,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "rec_" + id, Controllable = true },
                },
            };
        }

        private void InstallInvokableQuicksave()
        {
            string path = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".sfs");
            File.WriteAllText(path, "GAME\n{\n  FLIGHTSTATE\n  {\n  }\n}\n");
            RewindInvoker.ResolveAbsoluteQuicksavePathOverrideForTesting = _ => path;
            RewindInvoker.PartLoaderPrecondition.PartExistsOverrideForTesting = _ => true;
        }

        private static void InstallEmptyScenario()
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
            });
            EffectiveState.ResetCachesForTesting();
        }

        // ---------- pure predicates --------------------------------------

        [Theory]
        [InlineData(100.0, 500.0, true)]          // before the reinstall
        [InlineData(499.998, 500.0, true)]        // beyond the slack
        [InlineData(499.9995, 500.0, false)]      // inside the slack: a save at the reinstall itself
        [InlineData(500.0, 500.0, false)]         // at the reinstall
        [InlineData(800.0, 500.0, false)]         // after it
        [InlineData(0.0, 500.0, true)]            // the career start lies before every reinstall
        [InlineData(100.0, double.NaN, false)]    // no gap ever seen
        [InlineData(double.NaN, 500.0, false)]    // unknown target
        [InlineData(double.PositiveInfinity, 500.0, false)]
        public void IsBeforeReinstall_Pure(double target, double latest, bool expected)
        {
            Assert.Equal(expected, UninstallGapTakeover.IsBeforeReinstall(target, latest));
        }

        [Theory]
        [InlineData(485.0, 500.0, 500.0, 500.0)]  // launch at the reinstall: the lead stops at it
        [InlineData(495.0, 510.0, 500.0, 500.0)]  // launch just after: held at the reinstall
        [InlineData(585.0, 600.0, 500.0, 585.0)]  // far enough after: the plain lead
        [InlineData(85.0, 100.0, 500.0, 85.0)]    // a save from before the reinstall (a rewatch): plain lead
        [InlineData(85.0, 100.0, double.NaN, 85.0)] // no gap
        public void ClampWindBackToReinstall_Pure(double woundBack, double saveOwn, double latest, double expected)
        {
            Assert.Equal(expected, UninstallGapTakeover.ClampWindBackToReinstall(woundBack, saveOwn, latest));
        }

        [Fact]
        public void LatestReinstallUT_ReadsTheLatestOfTheLedgersGaps()
        {
            Assert.True(double.IsNaN(Ledger.LatestReinstallUT));
            ArmGap(300.0, 500.0, "gap_a");
            ArmGap(900.0, 1200.0, "gap_b");
            Assert.Equal(1200.0, Ledger.LatestReinstallUT);
        }

        // ---------- Rewind to Launch ---------------------------------------

        [Fact]
        public void RewindPreCheck_BeforeReinstall_RefusesWithTheReason_AfterTheNoSaveCheck()
        {
            Assert.False(RewindLauncher.CanRewindPreFileCheck("save", out string reason,
                isRecording: true, flewBeforeRecording: false, beforeReinstall: true));
            Assert.Equal(UninstallGapTakeover.BeforeReinstallReason, reason);

            // No save at all still reads as "no save": there is nothing to go back to.
            Assert.False(RewindLauncher.CanRewindPreFileCheck(null, out string noSave,
                isRecording: false, flewBeforeRecording: false, beforeReinstall: true));
            Assert.NotEqual(UninstallGapTakeover.BeforeReinstallReason, noSave);
        }

        [Fact]
        public void CanRewind_LaunchSaveBeforeTheReinstall_Refused_AndLogged()
        {
            ArmGap();
            var rec = LaunchOwner("old", 100.0);

            Assert.False(RewindLauncher.CanRewind(rec, out string reason, isRecording: false));

            Assert.Equal(UninstallGapTakeover.BeforeReinstallReason, reason);
            Assert.Contains(logLines, l => l.Contains("[INFO][UninstallGap]")
                && l.Contains("refused going back to ut=100 (rewind-to-launch rec=old)")
                && l.Contains("before the latest reinstall at ut=500"));
        }

        [Fact]
        public void CanRewind_LaunchSaveAfterTheReinstall_NotRefusedForTheReinstall()
        {
            ArmGap();
            var rec = LaunchOwner("new", 600.0);

            RewindLauncher.CanRewind(rec, out string reason, isRecording: false);

            Assert.NotEqual(UninstallGapTakeover.BeforeReinstallReason, reason);
        }

        [Fact]
        public void CanRewind_NoGap_NeverRefusedForTheReinstall()
        {
            var rec = LaunchOwner("old", 100.0);

            RewindLauncher.CanRewind(rec, out string reason, isRecording: false);

            Assert.NotEqual(UninstallGapTakeover.BeforeReinstallReason, reason);
        }

        [Fact]
        public void CanRewind_MissionRewatch_MayShowALaunchFromBeforeTheReinstall()
        {
            ArmGap();
            var rec = LaunchOwner("old", 100.0);

            RewindLauncher.CanRewind(rec, out string reason, isRecording: false, allowBeforeReinstall: true);

            Assert.NotEqual(UninstallGapTakeover.BeforeReinstallReason, reason);
        }

        [Fact]
        public void InitiateRewind_LaunchSaveBeforeTheReinstall_RefusedBeforeArming()
        {
            ArmGap();
            var rec = LaunchOwner("old", 100.0);

            Assert.False(RewindLauncher.InitiateRewind(rec, out bool damaged));

            Assert.False(damaged);
            Assert.False(RewindContext.IsRewinding);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("InitiateRewind refused for 'Ship old' (id=old)")
                && l.Contains("dated before the latest reinstall"));
        }

        [Fact]
        public void InitiateRewindToCareerStart_WithAGap_Refused()
        {
            InstallEmptyScenario();
            ArmGap();

            Assert.False(RewindLauncher.InitiateRewindToCareerStart("parsek_start"));

            Assert.False(RewindContext.IsRewinding);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewind]")
                && l.Contains("InitiateRewindToCareerStart refused: the career start lies before the latest reinstall"));
        }

        [Fact]
        public void WindBack_LaunchSaveJustAfterTheReinstall_HeldAtTheReinstall_AndLogged()
        {
            ArmGap();
            var fs = new ConfigNode("FLIGHTSTATE");
            fs.AddValue("UT", "505");

            double adjusted = RewindLauncher.WindBackFlightStateUT(fs, 15.0, out double own);

            Assert.Equal(500.0, adjusted);
            Assert.Equal(505.0, own);
            Assert.Equal("500", fs.GetValue("UT"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewind]")
                && l.Contains("UT wind-back held at the latest reinstall: 490 -> 500"));
        }

        // ---------- Re-Fly -------------------------------------------------

        [Fact]
        public void CanInvoke_RewindPointBeforeTheReinstall_Refused()
        {
            InstallInvokableQuicksave();
            ArmGap();
            RewindInvoker.NowUtProviderForTesting = () => 700.0;

            Assert.False(RewindInvoker.CanInvoke(Rp("rp_old", 120.0), out string reason));

            Assert.Equal(UninstallGapTakeover.BeforeReinstallReason, reason);
        }

        [Fact]
        public void CanInvoke_RewindPointAfterTheReinstall_Allowed()
        {
            InstallInvokableQuicksave();
            ArmGap();
            RewindInvoker.NowUtProviderForTesting = () => 700.0;

            Assert.True(RewindInvoker.CanInvoke(Rp("rp_new", 620.0), out string reason));
            Assert.Null(reason);
        }

        // ---------- Warp to time -------------------------------------------

        [Fact]
        public void DecideWarpPlan_TargetBeforeTheReinstall_UnreachableWithTheReason_EvenWithALaunchSave()
        {
            var plan = WarpToTimeMath.DecideWarpPlan(400.0, 900.0, inFlight: false,
                hasRewindTarget: true, landsAtTimelineStart: false, latestResumeUT: ResumeUT);

            Assert.Equal(WarpToTimeMath.WarpPlanKind.Unreachable, plan.Kind);
            Assert.Equal(UninstallGapTakeover.BeforeReinstallReason, plan.Reason);
        }

        [Fact]
        public void DecideWarpPlan_TargetAfterTheReinstall_KeepsTheRewindPlan()
        {
            var plan = WarpToTimeMath.DecideWarpPlan(700.0, 900.0, inFlight: false,
                hasRewindTarget: true, landsAtTimelineStart: false, latestResumeUT: ResumeUT);

            Assert.Equal(WarpToTimeMath.WarpPlanKind.RewindThenForward, plan.Kind);
        }

        [Fact]
        public void DecideWarpPlan_ForwardTargetIsNeverRefused()
        {
            var plan = WarpToTimeMath.DecideWarpPlan(2000.0, 900.0, inFlight: false,
                hasRewindTarget: false, landsAtTimelineStart: false, latestResumeUT: 5000.0);

            Assert.Equal(WarpToTimeMath.WarpPlanKind.ForwardOnly, plan.Kind);
        }

        // ---------- B1 / B2 defensive -----------------------------------------

        // catches: a way back to before ResumeUT reopening. The review's B1 (a gap-completed
        // contract failed again by a ledger cut before ResumeUT) and B2 (zero-value takeover
        // rows and the anonymous leak defeating once-per-identity after a rewind across
        // ResumeUT) both need the clock moved back past the reinstall; every way to do that
        // must refuse a target inside or before the gap.
        [Fact]
        public void B1B2_EveryWayBackRefusesATargetInsideOrBeforeTheGap()
        {
            InstallEmptyScenario();
            InstallInvokableQuicksave();
            ArmGap();
            RewindInvoker.NowUtProviderForTesting = () => 900.0;

            foreach (double target in new[] { 0.0, 100.0, LastSaveUT, 400.0, ResumeUT - 1.0 })
            {
                var rec = LaunchOwner("rec_" + target.ToString(System.Globalization.CultureInfo.InvariantCulture), target);
                Assert.False(RewindLauncher.CanRewind(rec, out string rewindReason, isRecording: false));
                Assert.Equal(UninstallGapTakeover.BeforeReinstallReason, rewindReason);
                Assert.False(RewindLauncher.InitiateRewind(rec, out _));

                Assert.False(RewindInvoker.CanInvoke(Rp("rp_b", target), out string flyReason));
                Assert.Equal(UninstallGapTakeover.BeforeReinstallReason, flyReason);

                var plan = WarpToTimeMath.DecideWarpPlan(target, 900.0, inFlight: false,
                    hasRewindTarget: true, landsAtTimelineStart: false,
                    latestResumeUT: Ledger.LatestReinstallUT);
                Assert.Equal(WarpToTimeMath.WarpPlanKind.Unreachable, plan.Kind);
            }

            Assert.False(RewindLauncher.InitiateRewindToCareerStart("parsek_start"));
            Assert.False(RewindContext.IsRewinding);
        }
    }
}
