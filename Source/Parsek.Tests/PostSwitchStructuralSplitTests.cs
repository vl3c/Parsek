using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using Decision = Parsek.ParsekFlightPostSwitchAutoRecord.PostSwitchStructuralSplitDecision;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo POST-SWITCH-WATCH-SPLIT-NOT-RECORDED (owner ruling 2026-11-18, RULE 2): after a `]`
    /// switch to a vessel Parsek does not record yet, the post-switch watch is armed and no
    /// recorder is bound, so OnVesselsUndocking dropped the undock ("not recording, ignoring").
    /// The watch's later start recorded the remaining vessel only; the separated piece got no
    /// recording and no ghost. The fix captures the separation for the watch, starts the watched
    /// vessel's recording on the next watch frame and feeds the separated vessel to the crash
    /// coalescer as its own child.
    /// </summary>
    public class PostSwitchStructuralSplitTests
    {
        [Fact]
        public void UndockOfTheWatchedVessel_WhileNothingRecords_IsCaptured()
        {
            Assert.Equal(Decision.Capture,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    watchArmed: true, watchedPid: 100u, recorderBound: false, splitInProgress: false,
                    originalPid: 100u, newPid: 200u));
        }

        [Fact]
        public void NoWatch_IsNotCaptured()
        {
            Assert.Equal(Decision.NoWatch,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    watchArmed: false, watchedPid: 0u, recorderBound: false, splitInProgress: false,
                    originalPid: 100u, newPid: 200u));
        }

        [Fact]
        public void BoundRecorderOrParkedSplit_OwnsTheSeparation()
        {
            Assert.Equal(Decision.RecorderBound,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    watchArmed: true, watchedPid: 100u, recorderBound: true, splitInProgress: false,
                    originalPid: 100u, newPid: 200u));
            Assert.Equal(Decision.RecorderBound,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    watchArmed: true, watchedPid: 100u, recorderBound: false, splitInProgress: true,
                    originalPid: 100u, newPid: 200u));
        }

        [Fact]
        public void SeparationOfAnotherVessel_OrDegeneratePids_IsNotCaptured()
        {
            Assert.Equal(Decision.NotWatchedVessel,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    true, 100u, false, false, originalPid: 300u, newPid: 400u));
            Assert.Equal(Decision.NotWatchedVessel,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    true, 100u, false, false, originalPid: 100u, newPid: 100u));
            Assert.Equal(Decision.NotWatchedVessel,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    true, 100u, false, false, originalPid: 100u, newPid: 0u));
        }

        // Todo SHIPS-LOST-UNPROVEN-SHAPES: a dock of the watched ship starts its recording too.
        [Theory]
        [InlineData(true, 100u, false, false, 100u, 200u, false, "Start")]                 // absorbed
        [InlineData(true, 200u, false, false, 100u, 200u, false, "Start")]                 // absorbs
        [InlineData(false, 0u, false, false, 100u, 200u, false, "NoWatch")]
        [InlineData(true, 100u, true, false, 100u, 200u, false, "RecorderBound")]
        [InlineData(true, 100u, false, true, 100u, 200u, false, "RecorderBound")]
        [InlineData(true, 300u, false, false, 100u, 200u, false, "NotWatchedVessel")]
        [InlineData(true, 100u, false, false, 100u, 100u, false, "NotWatchedVessel")]
        [InlineData(true, 100u, false, false, 100u, 0u, false, "NotWatchedVessel")]
        [InlineData(true, 100u, false, false, 0u, 100u, false, "NotWatchedVessel")]
        [InlineData(true, 100u, false, false, 100u, 200u, true, "BackgroundRecorderOwns")]
        public void DockOfTheWatchedVessel_StartsItsRecording(
            bool armed, uint watched, bool recorder, bool split, uint from, uint to, bool tracked, string expected)
        {
            Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchDock(
                armed, watched, recorder, split, from, to, tracked).ToString());
        }

        [Fact]
        public void NotRecordingUndock_RoutesToTheWatchBeforeIgnoring()
        {
            string body = MethodBody("ParsekFlightSplitBrancher.cs", "void OnVesselsUndocking(Vessel oldVessel, Vessel newVessel)");
            int capture = body.IndexOf("TryCapturePostSwitchStructuralSplit(", StringComparison.Ordinal);
            int notRecording = body.IndexOf("host.recorder == null || !host.recorder.IsRecording", StringComparison.Ordinal);
            Assert.True(notRecording >= 0 && capture > notRecording,
                "OnVesselsUndocking must offer a not-recording undock to the post-switch watch");
        }

        [Fact]
        public void WatchFrame_StartsTheRecordingThenFeedsTheCapturedSeparations()
        {
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "void OnPostSwitchAutoRecordPhysicsFrame(Vessel v)");
            int start = body.IndexOf("PostSwitchAutoRecordTrigger.StructuralSplit, currentUT)", StringComparison.Ordinal);
            int baseline = body.IndexOf("if (!state.BaselineCaptured)", StringComparison.Ordinal);
            Assert.True(start >= 0 && baseline > start,
                "a captured separation must start the recording before the baseline / settle gates");
            Assert.Contains("StartWithCapturedSplits(v, state, ParsekFlight.PostSwitchAutoRecordTrigger.StructuralSplit", body);

            string shared = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "bool StartWithCapturedSplits(");
            int copied = shared.IndexOf("(state.PendingStructuralSplits)", StringComparison.Ordinal);
            int started = shared.IndexOf("if (TryStartPostSwitchAutoRecord(", StringComparison.Ordinal);
            int fed = shared.IndexOf("FeedPostSwitchStructuralSplits(splits,", StringComparison.Ordinal);
            Assert.True(copied >= 0 && started > copied && fed > started,
                "the separations are taken off the watch, the recording starts, then they are fed");
        }

        // A ship that left the watched one in the frame of the dock, or earlier under physics warp.
        // catches: the dock's recorder start disarms the watch, and what it held is lost.
        [Fact]
        public void DockStart_FeedsTheCapturedSeparationsToo()
        {
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "bool TryStartAtDockOfWatchedVessel(Vessel from, Vessel to)");
            int drop = body.IndexOf("DropSplitOfDockPartner(state.PendingStructuralSplits, partnerPid)", StringComparison.Ordinal);
            int start = body.IndexOf("return StartWithCapturedSplits(", StringComparison.Ordinal);
            Assert.True(drop >= 0 && start > drop, "the dock partner is taken out before the separations are fed");
            Assert.DoesNotContain("TryStartPostSwitchAutoRecord(", body);
        }

        // Undock, then dock back to the same ship under physics warp.
        // catches: the joined ship, which keeps the partner's pid, gets a second recording.
        [Fact]
        public void DockPartner_IsTakenOutOfTheCapturedSeparations()
        {
            var splits = new List<ParsekFlight.PostSwitchStructuralSplit>
            {
                new ParsekFlight.PostSwitchStructuralSplit { ChildPid = 20u },
                new ParsekFlight.PostSwitchStructuralSplit { ChildPid = 30u },
            };
            Assert.Equal(0, ParsekFlightPostSwitchAutoRecord.DropSplitOfDockPartner(null, 20u));
            Assert.Equal(0, ParsekFlightPostSwitchAutoRecord.DropSplitOfDockPartner(splits, 0u));
            Assert.Equal(0, ParsekFlightPostSwitchAutoRecord.DropSplitOfDockPartner(splits, 40u));
            Assert.Equal(1, ParsekFlightPostSwitchAutoRecord.DropSplitOfDockPartner(splits, 20u));
            Assert.Equal(30u, Assert.Single(splits).ChildPid);
        }

        [Fact]
        public void StructuralSplitStart_RunsAheadOfThePassiveMotionTriggers()
        {
            // The passive-attitude baseline and the SOI follow live in the trigger evaluation;
            // a captured separation starts the recording before any of them is consulted.
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "void OnPostSwitchAutoRecordPhysicsFrame(Vessel v)");
            int start = body.IndexOf("PostSwitchAutoRecordTrigger.StructuralSplit, currentUT)", StringComparison.Ordinal);
            int settle = body.IndexOf("currentUT < state.ComparisonsReadyUt", StringComparison.Ordinal);
            int evaluate = body.IndexOf("EvaluatePostSwitchAutoRecordTrigger(v", StringComparison.Ordinal);
            Assert.True(start >= 0 && settle > start && evaluate > start,
                "the structural-split start must run ahead of the settle wait and the trigger evaluation");
        }

        // ---- a time jump under the armed watch (todo JUMP-STARTS-A-RECORDING) ----

        // catches: a jump that is over the settle wait at once, so the ship still settling after a
        // load reads as moved; a pose taken in the frames that mix both clocks; one jump that keeps
        // the watch waiting for good.
        [Fact]
        public void AJump_WaitsOutItsFrames_ThenTakesThePoseAgainOnce()
        {
            const int none = int.MinValue;
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.None,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(true, none, none, jumpStillSettling: false));
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.Wait,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(true, none, 400, jumpStillSettling: true));
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.Wait,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(false, none, 400, jumpStillSettling: true));
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.TakeAgain,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(true, none, 400, jumpStillSettling: false));
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.None,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(true, 400, 400, jumpStillSettling: false));
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.TakeAgain,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(true, 400, 900, jumpStillSettling: false));
            Assert.Equal(ParsekFlightPostSwitchAutoRecord.ClockJumpStep.None,
                ParsekFlightPostSwitchAutoRecord.StepClockJump(false, none, 400, jumpStillSettling: false));
        }

        // ---- SAS steadying the ship after a jump (todo WARP-STARTS-A-RECORDING-WITH-RCS-ON) ----

        // catches: SAS's own firing after a jump read as the player flying; the player's first push
        // ignored; a pause between two SAS pulses read as the end.
        [Fact]
        public void SteadyingAfterAJump_LastsWhileSasFires_AndEndsWhenThePlayerSteers()
        {
            Assert.Equal(446.5, ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(446.5, 442.0, false, true));
            Assert.Equal(446.5, ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(446.5, 446.5, false, false));
            Assert.Equal(447.2, ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(446.5, 446.2, false, true), 6);
            Assert.True(double.IsNaN(ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(446.5, 446.6, false, false)));
            Assert.True(double.IsNaN(ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(446.5, 442.0, true, true)));
            Assert.True(double.IsNaN(ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(double.NaN, 442.0, false, true)));
        }

        // catches: a jetpack push or a hop off the ground right after a jump taken for SAS's work.
        [Fact]
        public void SteadyingAfterAJump_IsOnlyForAShipOffTheGroundThatNoFlightFollows()
        {
            Assert.True(ParsekFlightPostSwitchAutoRecord.CanSasSteadyAfterJump(false, false, false));
            Assert.False(ParsekFlightPostSwitchAutoRecord.CanSasSteadyAfterJump(true, false, false));
            Assert.False(ParsekFlightPostSwitchAutoRecord.CanSasSteadyAfterJump(false, true, false));
            Assert.False(ParsekFlightPostSwitchAutoRecord.CanSasSteadyAfterJump(false, false, true));
        }

        [Theory]
        [InlineData(0f, 0f, 0f, 0f, false)]
        [InlineData(0.005f, 0f, -0.005f, 0f, false)]
        [InlineData(0f, 0f, -1f, 0f, true)]
        [InlineData(0.2f, 0f, 0f, 0f, true)]
        [InlineData(0f, 0f, 0f, 0.5f, true)]
        public void TranslationCommand_IsAPushOrAnOpenThrottle(float x, float y, float z, float throttle, bool expected)
            => Assert.Equal(expected, ParsekFlightPostSwitchAutoRecord.IsTranslationCommand(x, y, z, throttle));

        // catches: the monopropellant SAS burned starting the recording a moment later as a resource
        // change; a pickup or another resource hidden with it.
        [Fact]
        public void SteadyingAfterAJump_TakesOnlyTheBurnedPropellantIntoTheBaseline()
        {
            var baseline = new Dictionary<string, ResourceAmount>
            {
                ["MonoPropellant"] = new ResourceAmount { amount = 230, maxAmount = 750 },
                ["LiquidFuel"] = new ResourceAmount { amount = 100, maxAmount = 100 },
                ["Oxidizer"] = new ResourceAmount { amount = 50, maxAmount = 100 },
            };
            var current = new Dictionary<string, ResourceAmount>
            {
                ["MonoPropellant"] = new ResourceAmount { amount = 229.75, maxAmount = 750 },
                ["LiquidFuel"] = new ResourceAmount { amount = 90, maxAmount = 100 },
                ["Oxidizer"] = new ResourceAmount { amount = 60, maxAmount = 100 },
            };
            ParsekFlightPostSwitchAutoRecord.TakeBurnedRcsPropellant(
                baseline, current, new[] { "MonoPropellant", "Oxidizer", "XenonGas" });
            Assert.Equal(229.75, baseline["MonoPropellant"].amount);
            Assert.Equal(100, baseline["LiquidFuel"].amount);
            Assert.Equal(50, baseline["Oxidizer"].amount);
            Assert.False(baseline.ContainsKey("XenonGas"));
            ParsekFlightPostSwitchAutoRecord.TakeBurnedRcsPropellant(null, current, new[] { "MonoPropellant" });
        }

        // catches: the steadying not asked, asked for a ship the flight already follows, or its
        // thruster picture left behind, so the last pulse's stop starts the recording.
        [Fact]
        public void SteadyingAfterAJump_IsWired()
        {
            const string file = "ParsekFlightPostSwitchAutoRecord.cs";
            Assert.Contains("!steadying && EvaluatePostSwitchRcsActivity(",
                MethodBody(file, "PostSwitchAutoRecordTrigger EvaluatePostSwitchAutoRecordTrigger("));
            string frame = MethodBody(file, "void OnPostSwitchAutoRecordPhysicsFrame(Vessel v)");
            Assert.Contains("ArmSteadying(state, v, currentUT, SteadyingAfterJump);", frame);
            string arm = MethodBody(file, "void ArmSteadying(");
            Assert.Contains("state.JumpSteadyingUntilUt = can ? currentUT + JumpSteadyingSeconds : double.NaN;", arm);
            Assert.Contains("CanSasSteadyAfterJump(", arm);
            Assert.True(frame.IndexOf("TakeSteeringPicture(state, v)", StringComparison.Ordinal) > 0);
            string step = MethodBody(file, "bool StepJumpSteadying(");
            Assert.Contains("state.ActiveRcsKeys.Clear();", step);
            Assert.Contains("state.RcsFrameCountMap.Clear();", step);
            int burned = MethodBody(file, "void EvaluatePostSwitchManifestChanges(").IndexOf("TakeBurnedRcsPropellant(", StringComparison.Ordinal);
            int delta = MethodBody(file, "void EvaluatePostSwitchManifestChanges(").IndexOf("ComputeResourceDelta(", StringComparison.Ordinal);
            Assert.True(burned > 0 && delta > burned);
        }

        // catches: a load or the end of a warp with no steadying window, one that hides what the
        // player did under physics warp, or one armed over the player's own steering.
        [Fact]
        public void SteadyingAfterALoadAndAWarp_IsWired()
        {
            const string file = "ParsekFlightPostSwitchAutoRecord.cs";
            string source = MethodBody(file, "bool CapturePostSwitchAutoRecordBaseline(");
            Assert.Contains("ArmSteadying(state, v, currentUT, SteadyingAfterLoad);", source);
            Assert.Contains("CacheDockingPorts(state, v);", MethodBody(file, "void RefreshPostSwitchAutoRecordModuleCaches("));

            string frame = MethodBody(file, "void OnPostSwitchAutoRecordPhysicsFrame(Vessel v)");
            Assert.Contains("NoteWarpFrame(v, state, currentUT);", frame);
            int steers = frame.IndexOf("backFromWarp && IsPlayerSteering(v, state)", StringComparison.Ordinal);
            int prepare = frame.IndexOf("PrepareFirstComparisonAfterWarp(v, state, currentUT);", StringComparison.Ordinal);
            int compare = frame.IndexOf("EvaluatePostSwitchAutoRecordTrigger(v, state, currentUT)", StringComparison.Ordinal);
            int arm = frame.IndexOf("ArmSteadying(state, v, currentUT, SteadyingAfterWarp);", StringComparison.Ordinal);
            int shut = frame.IndexOf("if (steersAfterWarp)", StringComparison.Ordinal);
            Assert.True(steers > 0 && prepare > steers && compare > prepare && arm > compare && shut > arm);

            string first = MethodBody(file, "void PrepareFirstComparisonAfterWarp(");
            Assert.Contains("state.NextManifestEvaluationUt = currentUT;", first);
            Assert.Contains("state.JumpSteadyingUntilUt = double.NaN;", first);

            // A turn on reaction wheels under physics warp leaves nothing else to compare, and what
            // SAS burned just before the warp is not in the baseline yet.
            string warp = MethodBody(file, "void NoteWarpFrame(");
            Assert.Contains("LatchRotationCommand(", warp);
            int burned = warp.IndexOf("TakeBurnedRcsPropellant(", StringComparison.Ordinal);
            Assert.True(burned > 0 && warp.IndexOf("state.BackFromWarp = true;", StringComparison.Ordinal) > burned);
        }

        // catches: the ship's own saved SAS read as the player switching it on, a frame after a load.
        [Fact]
        public void SasState_IsReadFromTheActionGroup()
        {
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "bool ReadSasEnabled(Vessel v)");
            Assert.Contains("v.ActionGroups[KSPActionGroup.SAS]", body);
            Assert.DoesNotContain("Autopilot", body);
        }

        // catches: a magnet pull that starts a recording, or one that hides the player's own tap.
        [Fact]
        public void MagnetPull_KeepsTheWindowOpen_UntilThePlayerSteers()
        {
            Assert.True(double.IsNaN(ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(double.NaN, 442.0, false, false)));
            double opened = ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(double.NaN, 442.0, true, false);
            Assert.Equal(443.0, opened, 6);
            Assert.Equal(443.5, ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(opened, 442.5, true, false), 6);
            // The pull never shortens the window of a jump, and a stopped pull leaves the quiet time.
            Assert.Equal(446.5, ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(446.5, 442.0, true, false), 6);
            Assert.Equal(opened, ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(opened, 442.9, false, false), 6);
            // Shut by the player, it stays shut for the rest of this pull.
            Assert.True(double.IsNaN(ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(double.NaN, 442.0, true, true)));
        }

        // Flown in DKN-17: the ports hung in "Acquire" for 15 s and the window of the warp stayed open.
        // catches: a long pull that hides the player, or one that opens the window again over him.
        [Fact]
        public void LongMagnetPull_EndsInTheStepThePlayerSteers_AndStaysEnded()
        {
            double until = 429.0;
            bool steered = false;
            for (double ut = 424.0; ut < 470.0; ut += 0.02)
            {
                bool steersNow = ut >= 445.0 && ut < 445.1;
                until = ParsekFlightPostSwitchAutoRecord.NextMagnetPullUntil(until, ut, true, steered);
                if (double.IsNaN(until))
                    continue;
                until = ParsekFlightPostSwitchAutoRecord.NextJumpSteadyingUntil(until, ut, steersNow, false);
                if (double.IsNaN(until))
                {
                    Assert.InRange(ut, 445.0, 445.03);
                    steered = true;
                }
            }
            Assert.True(steered && double.IsNaN(until));
        }

        [Fact]
        public void MagnetPull_IsAskedBeforeTheSteadying()
        {
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs",
                "PostSwitchAutoRecordTrigger EvaluatePostSwitchAutoRecordTrigger(");
            int pull = body.IndexOf("StepMagnetPull(v, state, currentUT);", StringComparison.Ordinal);
            int steadying = body.IndexOf("StepJumpSteadying(v, state, currentUT);", StringComparison.Ordinal);
            Assert.True(pull > 0 && steadying > pull);
        }

        [Fact]
        public void WatchFrame_AsksAboutAJump_AfterASeparationAndBeforeTheSettleWait()
        {
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "void OnPostSwitchAutoRecordPhysicsFrame(Vessel v)");
            int start = body.IndexOf("PostSwitchAutoRecordTrigger.StructuralSplit, currentUT)", StringComparison.Ordinal);
            int jump = body.IndexOf("switch (StepClockJump(", StringComparison.Ordinal);
            int baseline = body.IndexOf("if (!state.BaselineCaptured)", StringComparison.Ordinal);
            int settle = body.IndexOf("currentUT < state.ComparisonsReadyUt", StringComparison.Ordinal);
            Assert.True(start >= 0 && jump > start && baseline > jump && settle > baseline);
            Assert.Contains("state.BaselineClockSetFrame = TimeJumpManager.LastClockSetFrame;",
                MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "void TakePostSwitchPose("));
        }

        [Fact]
        public void GraftGuard_DoesNotRefuseAnUntrackedUncommittedVessel()
        {
            // The separated vessel's fresh start under a live tree is a vessel no committed tree
            // holds: the committed-vessel graft guard must let it through.
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsPostSwitchGraftOfSeparateCommittedVessel(
                ParsekFlight.PostSwitchAutoRecordStartDecision.StartFreshRecording,
                hasActiveTree: true, matchedCommittedTree: false, matchedTreeId: null, activeTreeId: "live"));
            Assert.True(ParsekFlightPostSwitchAutoRecord.IsPostSwitchGraftOfSeparateCommittedVessel(
                ParsekFlight.PostSwitchAutoRecordStartDecision.StartFreshRecording,
                hasActiveTree: true, matchedCommittedTree: true, matchedTreeId: "other", activeTreeId: "live"));
        }

        // ---- tracked background member: the background recorder owns the split ----

        [Fact]
        public void TrackedBackgroundMember_IsLeftToTheBackgroundRecorder()
        {
            // A watch armed via ArmTrackedBackgroundMember: the BackgroundRecorder's own split
            // check records the child; a capture would record it twice.
            Assert.Equal(Decision.BackgroundRecorderOwns,
                ParsekFlightPostSwitchAutoRecord.EvaluatePostSwitchStructuralSplit(
                    watchArmed: true, watchedPid: 100u, recorderBound: false, splitInProgress: false,
                    originalPid: 100u, newPid: 200u, watchedTrackedInActiveTree: true));
        }

        [Fact]
        public void Capture_DecidesOnTheLiveBackgroundMapOnly()
        {
            // The arm-time flag goes stale when the background recorder drops the vessel (debris
            // TTL): a later split would be declined and nobody would record it.
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "bool TryCapturePostSwitchStructuralSplit(");
            Assert.DoesNotContain("state.TrackedInActiveTree", body);
            Assert.Contains("IsWatchedVesselTrackedInBackground(", body);
        }

        [Fact]
        public void TrackedAtArm_ButDroppedFromTheBackgroundMap_IsCapturedAgain()
        {
            var map = new Dictionary<uint, string> { { 555u, "rec-other" } };
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsWatchedVesselTrackedInBackground(map, 100u));
            map[100u] = "rec-w";
            Assert.True(ParsekFlightPostSwitchAutoRecord.IsWatchedVesselTrackedInBackground(map, 100u));
            Assert.False(ParsekFlightPostSwitchAutoRecord.IsWatchedVesselTrackedInBackground(null, 100u));
        }

        // ---- focus moves to the separated vessel: the captures follow the re-arm ----

        private static ParsekFlight.PostSwitchStructuralSplit Capture(uint watched, uint child)
        {
            return new ParsekFlight.PostSwitchStructuralSplit
            {
                ChildPid = child, HasController = true, Cause = "UNDOCK", UT = 50.0,
                ChildRootPartPid = child + 1u, Source = "OnVesselsUndocking",
                OriginalPid = watched, OriginalHasController = false, OriginalRootPartPid = watched + 1u,
            };
        }

        [Fact]
        public void Rearm_OnTheSeparatedVessel_TurnsTheCaptureAround()
        {
            // Undock, then stock moves focus to the departing tug (200): the watch re-arms on
            // it, and the depot (100) becomes the separated vessel of the tug's recording.
            var carried = Carry(
                new List<ParsekFlight.PostSwitchStructuralSplit> { Capture(100u, 200u) }, 100u, 200u);

            Assert.Single(carried);
            Assert.Equal(100u, carried[0].ChildPid);
            Assert.False(carried[0].HasController);
            Assert.Equal(101u, carried[0].ChildRootPartPid);
            Assert.Equal(200u, carried[0].OriginalPid);
            Assert.Equal("UNDOCK", carried[0].Cause);
            Assert.Equal(50.0, carried[0].UT);
        }

        [Fact]
        public void Rearm_OnTheSeparatedVessel_KeepsTheOtherSeparations()
        {
            var carried = Carry(
                new List<ParsekFlight.PostSwitchStructuralSplit> { Capture(100u, 200u), Capture(100u, 300u) },
                100u, 200u);

            Assert.Equal(new[] { 100u, 300u }, new[] { carried[0].ChildPid, carried[1].ChildPid });
        }

        [Fact]
        public void Rearm_OnTheSameVessel_KeepsEverything_OnAnUnrelatedVessel_KeepsNothing()
        {
            var captures = new List<ParsekFlight.PostSwitchStructuralSplit> { Capture(100u, 200u) };
            Assert.Equal(200u, Assert.Single(
                Carry(captures, 100u, 100u)).ChildPid);
            Assert.Empty(Carry(captures, 100u, 999u));
        }

        [Fact]
        public void TwoRearmsBeforeTheStart_CarryEveryOtherVesselOnce()
        {
            // W (100) lost C1 (200) and C2 (300); `]` to C1, then `]` to C2 before the watch
            // started (suppressed under warp). The C2 watch must record W and C1, once each.
            var hop1 = Carry(
                new List<ParsekFlight.PostSwitchStructuralSplit> { Capture(100u, 200u), Capture(100u, 300u) },
                100u, 200u);
            Assert.Equal(new[] { 100u, 300u }, ChildPids(hop1));

            var hop2 = Carry(hop1, 200u, 300u);
            Assert.Equal(new[] { 100u, 200u }, ChildPids(hop2));
            ParsekFlight.PostSwitchStructuralSplit c1 = hop2.Find(c => c.ChildPid == 200u);
            Assert.True(c1.HasController);              // C1's own split-time data
            Assert.Equal(201u, c1.ChildRootPartPid);
            ParsekFlight.PostSwitchStructuralSplit w = hop2.Find(c => c.ChildPid == 100u);
            Assert.False(w.HasController);
            Assert.Equal(101u, w.ChildRootPartPid);
        }

        [Fact]
        public void DuplicateCaptures_CollapseByChild_AndAreCounted()
        {
            var carried = ParsekFlightPostSwitchAutoRecord.CarryStructuralSplitsAcrossRearm(
                new List<ParsekFlight.PostSwitchStructuralSplit> { Capture(100u, 200u), Capture(100u, 200u) },
                100u, 100u, out int refused);
            Assert.Equal(new[] { 200u }, ChildPids(carried));
            Assert.Equal(1, refused);
        }

        [Fact]
        public void WatchReplace_WarnsOnlyWhenItDropsCaptures()
        {
            Assert.False(ParsekFlightPostSwitchAutoRecord.WatchReplaceDropsCaptures(capturedCount: 2, carriedCount: 2));
            Assert.False(ParsekFlightPostSwitchAutoRecord.WatchReplaceDropsCaptures(capturedCount: 0, carriedCount: 0));
            Assert.True(ParsekFlightPostSwitchAutoRecord.WatchReplaceDropsCaptures(capturedCount: 2, carriedCount: 0));
        }

        [Fact]
        public void Arm_CarriesTheCapturesBeforeItReplacesTheWatch()
        {
            string body = MethodBody("ParsekFlightPostSwitchAutoRecord.cs", "void ArmPostSwitchAutoRecord(");
            int carry = body.IndexOf("CarryStructuralSplitsAcrossRearm(", StringComparison.Ordinal);
            int drops = body.IndexOf("WatchReplaceDropsCaptures(", StringComparison.Ordinal);
            int replace = body.IndexOf("host.postSwitchAutoRecord = new", StringComparison.Ordinal);
            int add = body.IndexOf("PendingStructuralSplits.AddRange(carried)", StringComparison.Ordinal);
            Assert.True(carry >= 0 && drops > carry && replace > drops && add > replace,
                "ArmPostSwitchAutoRecord must carry the captures (and log the drop decision) before it replaces the watch");
        }

        // The production overload, with the duplicate count discarded.
        private static List<ParsekFlight.PostSwitchStructuralSplit> Carry(
            IReadOnlyList<ParsekFlight.PostSwitchStructuralSplit> captures, uint previousWatchedPid, uint newWatchedPid)
        {
            int refused;
            return ParsekFlightPostSwitchAutoRecord.CarryStructuralSplitsAcrossRearm(
                captures, previousWatchedPid, newWatchedPid, out refused);
        }

        private static uint[] ChildPids(List<ParsekFlight.PostSwitchStructuralSplit> splits)
        {
            var pids = new List<uint>();
            foreach (var s in splits) pids.Add(s.ChildPid);
            pids.Sort();
            return pids.ToArray();
        }

        private static string MethodBody(string file, string signature)
        {
            string repo = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string prepared = SourceScanText.StripCommentsAndMaskLiterals(File.ReadAllText(
                Path.Combine(repo, "Source", "Parsek", "Controllers", file)));
            int sig = prepared.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(sig >= 0, "signature not found: " + signature);
            return SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', sig));
        }
    }
}
