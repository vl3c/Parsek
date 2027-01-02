using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// FW-14 (2026-11-28_1736): the camera died with the hold anchor at the hold end, and the
    /// hand-back retried a throwing switch every tick. FW-5 (2026-11-28_1725): the follow target's
    /// teleport at a looped Mun arrival read as follow error.
    /// </summary>
    public class FarWatchFix2Tests
    {
        private static string Read(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, Path.Combine(parts))));
        }

        private static string MethodBody(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "method not found: " + signature);
            int open = src.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0)
                    return src.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced body: " + signature);
        }

        private static int IndexOrFail(string body, string text, int from = 0)
        {
            int i = body.IndexOf(text, from, StringComparison.Ordinal);
            Assert.True(i >= 0, "not found: " + text);
            return i;
        }

        private static string Watch() => Read("Source", "Parsek", "Controllers", "WatchModeController.cs");

        // ---- camera rescue decision ----

        [Theory]
        // under, drone, activeUsable, savedUsable -> target
        [InlineData(false, true, true, true, "NotNeeded")]
        [InlineData(false, false, false, false, "NotNeeded")]
        [InlineData(true, true, true, true, "ActiveVessel")]
        [InlineData(true, true, false, true, "Unparent")]
        [InlineData(true, false, true, true, "SavedVessel")]
        [InlineData(true, false, true, false, "ActiveVessel")]
        [InlineData(true, false, false, true, "SavedVessel")]
        [InlineData(true, false, false, false, "Unparent")]
        public void ChooseCameraRescueTarget_Table(bool under, bool drone, bool active, bool saved,
            string expected)
        {
            Assert.Equal(expected, WatchModeController.ChooseCameraRescueTarget(under, drone, active, saved).ToString());
        }

        [Fact]
        public void ChooseCameraRescueTarget_WithTheDrone_NeverPicksTheSavedVessel()
        {
            // During a far watch the saved camera vessel can be the drone or the packed ship;
            // only the active vessel (the drone while it has focus) is a safe Vessel-mode target.
            foreach (bool active in new[] { true, false })
                Assert.NotEqual(WatchCameraRescueTarget.SavedVessel,
                    WatchModeController.ChooseCameraRescueTarget(true, true, active, true));
        }

        [Fact]
        public void FormatCameraRescueLine_IsInvariantAndComplete()
        {
            string line = WatchModeController.FormatCameraRescueLine(WatchCameraDoomedKind.HoldAnchor,
                "ParsekLoopCameraAnchor", WatchCameraRescueTarget.ActiveVessel, 8, true,
                "hold-ended-root-not-spawned", false);
            Assert.Equal("camera moved off a doomed object before its destroy kind=HoldAnchor "
                + "object='ParsekLoopCameraAnchor' target=ActiveVessel watched=#8 drone=True "
                + "context=hold-ended-root-not-spawned stillUnder=False", line);
            string nulls = WatchModeController.FormatCameraRescueLine(WatchCameraDoomedKind.Ghost,
                null, WatchCameraRescueTarget.Unparent, -1, false, null, true);
            Assert.Contains("object='(null)'", nulls);
            Assert.Contains("context=(none) stillUnder=True", nulls);
        }

        // ---- camera rescue wiring (order matters: the camera moves before the destroy) ----

        [Fact]
        public void HoldEnd_DoesNotDestroyTheAnchorBeforeTheCameraHasATarget()
        {
            string body = MethodBody(Watch(), "private bool TryResolveOverlapRetarget(");
            int transfer = IndexOrFail(body, "TransferWatchToNextSegment(rootIndex)");
            // No anchor destroy before the transfer (the FW-14 camera loss).
            Assert.DoesNotContain("DestroyOverlapCameraAnchor()", body.Substring(0, transfer));
            int held = IndexOrFail(body, "GameObject holdAnchor = overlapCameraAnchor;");
            Assert.True(held < transfer, "the hold anchor is taken before the transfer");
            Assert.True(IndexOrFail(body, "\"hold-ended-transfer\"") > transfer);
            Assert.True(IndexOrFail(body, "\"hold-ended-root-not-spawned\"") > transfer);
            // The primary branch retargets first and destroys the anchor after.
            int retarget = IndexOrFail(body, "TryRetargetWatchCameraPreservingState(primary);");
            Assert.True(IndexOrFail(body, "DestroyOverlapCameraAnchor(\"hold-ended-primary\")") > retarget);
            IndexOrFail(body, "DestroyOverlapCameraAnchor(\"hold-ended-no-primary\")");
        }

        [Fact]
        public void AnchorDestroys_RouteThroughTheCameraRescue()
        {
            string src = Watch();
            Assert.Contains("DestroyCameraAnchorObject(anchor, WatchCameraDoomedKind.HoldAnchor",
                MethodBody(src, "private void DestroyOverlapCameraAnchor("));
            Assert.Contains("DestroyCameraAnchorObject(bridge, WatchCameraDoomedKind.CycleBridge",
                MethodBody(src, "private void DestroyWatchCycleBridgeAnchor("));
            string place = MethodBody(src, "private void PlaceOverlapCameraAnchor(");
            int target = IndexOrFail(place, "SetTargetTransform(overlapCameraAnchor.transform)");
            Assert.True(IndexOrFail(place, "DestroyCameraAnchorObject(previous") > target,
                "the new anchor takes the camera before the old one is destroyed");
            string rescue = MethodBody(Read("Source", "Parsek", "Controllers", "WatchModeController.CameraRescue.cs"),
                "private void DestroyCameraAnchorObject(");
            Assert.True(IndexOrFail(rescue, "MoveCameraOffBeforeDestroy(") < IndexOrFail(rescue, "DestroyUnityObjectSafe("));
            // No anchor object is destroyed directly anywhere else in watch mode.
            foreach (string name in new[] { "overlapCameraAnchor", "watchCycleBridgeAnchor" })
                Assert.DoesNotContain("DestroyUnityObjectSafe(" + name + ")", src);
        }

        [Fact]
        public void LoopHolds_PlaceTheirAnchorsThroughTheReplacingHelper()
        {
            string body = MethodBody(Watch(), "HandleLoopCameraAction(");
            Assert.Contains("PlaceOverlapCameraAnchor(\"ParsekLoopCameraAnchor\", evt.AnchorPosition)", body);
            Assert.Contains("PlaceOverlapCameraAnchor(\"ParsekLoopCameraBridge\", evt.AnchorPosition)", body);
            Assert.DoesNotContain("new UnityEngine.GameObject(\"ParsekLoopCamera", body);
        }

        [Fact]
        public void GhostDestroy_RaisesTheHookBeforeTheObjectDestroy()
        {
            string body = MethodBody(Read("Source", "Parsek", "Ghost", "GhostPlaybackEngine.SpawnDestroy.cs"),
                "internal void DestroyGhostResources(");
            int hook = IndexOrFail(body, "RaiseGhostObjectDestroying(state);");
            Assert.True(hook < IndexOrFail(body, "UnityEngine.Object.Destroy(state.ghost);"));
        }

        [Fact]
        public void ParsekFlight_SubscribesAndUnsubscribesTheGhostDestroyHook()
        {
            string src = Read("Source", "Parsek", "Controllers", "ParsekFlight.cs");
            Assert.Contains("engine.OnGhostObjectDestroying += watchMode.HandleGhostObjectDestroying;", src);
            Assert.Contains("engine.OnGhostObjectDestroying -= watchMode.HandleGhostObjectDestroying;", src);
        }

        // ---- the bounded hand-back switch ----

        [Fact]
        public void HandbackSwitch_Decisions()
        {
            Assert.Equal(FarWatchHandbackSwitchStep.Attempt, FarWatchTransitions.DecideBeforeHandbackSwitch(false));
            Assert.Equal(FarWatchHandbackSwitchStep.Abort, FarWatchTransitions.DecideBeforeHandbackSwitch(true));
            Assert.Equal(FarWatchHandbackSwitchStep.Retry, FarWatchTransitions.DecideAfterFailedHandbackSwitch(false, false));
            Assert.Equal(FarWatchHandbackSwitchStep.Abort, FarWatchTransitions.DecideAfterFailedHandbackSwitch(false, true));
            Assert.Equal(FarWatchHandbackSwitchStep.Abort, FarWatchTransitions.DecideAfterFailedHandbackSwitch(true, false));
            Assert.Equal(FarWatchHandbackSwitchStep.Abort, FarWatchTransitions.DecideAfterFailedHandbackSwitch(true, true));
        }

        [Fact]
        public void HandbackSwitchFailed_IsLegalOnlyFromHandoverBack()
        {
            foreach (FarWatchState s in Enum.GetValues(typeof(FarWatchState)))
            {
                bool ok = FarWatchTransitions.TryTransition(s, FarWatchTrigger.HandbackSwitchFailed, out FarWatchState to);
                if (s == FarWatchState.HandoverBack)
                {
                    Assert.True(ok);
                    Assert.Equal(FarWatchState.Aborted, to);
                }
                else
                {
                    Assert.False(ok, "HandbackSwitchFailed legal from " + s);
                    Assert.Equal(s, to);
                }
            }
        }

        [Theory]
        [InlineData(null, "(no stack)")]
        [InlineData("", "(no stack)")]
        [InlineData("\n  \r\n", "(no stack)")]
        [InlineData("  at A.B () [0x0001]\n  at C.D ()", "at A.B () [0x0001]")]
        [InlineData("\r\n   at X.Y ()\r\n", "at X.Y ()")]
        public void FirstStackFrame_FirstNonEmptyLine(string trace, string expected)
        {
            Assert.Equal(expected, FarWatchTransitions.FirstStackFrame(trace));
        }

        [Fact]
        public void UpdateHandoverBack_ChecksTheCameraBeforeTheSwitch_AndRetriesOnce()
        {
            string body = MethodBody(Read("Source", "Parsek", "Controllers", "FarWatchController.cs"),
                "private void UpdateHandoverBack()");
            int before = IndexOrFail(body, "DecideBeforeHandbackSwitch(cameraLost)");
            int sw = IndexOrFail(body, "ForceSwitch(ship, \"ship\")");
            Assert.True(before < sw);
            int after = IndexOrFail(body, "DecideAfterFailedHandbackSwitch(cameraLost, handbackSwitchRetried)", sw);
            IndexOrFail(body, "handbackSwitchRetried = true;", after);
            IndexOrFail(body, "AbortHandbackSwitch(", after);
            string abort = MethodBody(Read("Source", "Parsek", "Controllers", "FarWatchController.cs"),
                "private void AbortHandbackSwitch(");
            Assert.True(IndexOrFail(abort, "Transition(FarWatchTrigger.HandbackSwitchFailed, reason);")
                < IndexOrFail(abort, "ResolveAbort();"));
        }

        // ---- follow target jumps (FW-5) ----

        [Fact]
        public void FollowTargetJumpMeters_IsTheMissFromConstantVelocity()
        {
            var prev = new Vector3d(1000, 0, 0);
            var v = new Vector3d(0, 100, 0);
            Assert.Equal(0.0, FarWatchDecisions.FollowTargetJumpMeters(new Vector3d(1000, 200, 0), prev, v, 2.0), 6);
            Assert.Equal(300.0, FarWatchDecisions.FollowTargetJumpMeters(new Vector3d(1300, 200, 0), prev, v, 2.0), 6);
            Assert.Equal(0.0, FarWatchDecisions.FollowTargetJumpMeters(new Vector3d(9e9, 0, 0), prev, v, 0.0));
            Assert.Equal(0.0, FarWatchDecisions.FollowTargetJumpMeters(new Vector3d(9e9, 0, 0), prev, v, -1.0));
            Assert.Equal(0.0, FarWatchDecisions.FollowTargetJumpMeters(new Vector3d(9e9, 0, 0), prev, v, double.NaN));
        }

        /// <summary>Lane V3S: from the launch pad to a ship 13.6 Gm out round the Sun. The first write stops Kerbin's
        /// frame, and the next tick's target lies where the ship's own speed puts it, not 79 km off.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFrameThatStopsOrStartsTurning_IsNoJumpOfTheTarget(bool stops)
        {
            const double dt = 0.02;
            var omega = new Vector3d(0, 2.0 * Math.PI / 21549.425, 0);
            var r = new Vector3d(13.6e9, 0, 0);
            var vObt = new Vector3d(0, 0, 9300.0);
            Vector3d turning = FarWatchDecisions.FrameRotationVelocity(true, omega, r);
            Vector3d before = stops ? turning : Vector3d.zero, now = stops ? Vector3d.zero : turning;
            Vector3d last = vObt - before, next = r + (vObt - now) * dt;
            double raw = FarWatchDecisions.FollowTargetJumpMeters(next, r, last, dt);
            Assert.InRange(raw, 79000.0, 79600.0);
            Assert.True(FarWatchDecisions.IsFollowTargetJump(raw, dt));
            Assert.Equal(0.0, FarWatchDecisions.FollowTargetJumpMeters(
                next, r, FarWatchDecisions.LastVelocityInFrame(last, vObt, now, true), dt), 3);
            Assert.Equal(last.z, FarWatchDecisions.LastVelocityInFrame(last, vObt, now, false).z);
        }

        [Theory]
        // jumpM, dt, jump?
        [InlineData(999.0, 0.02, false)]
        [InlineData(236802.4, 0.2, true)]     // FW-5's ghostDevM at a 10x warp tick
        [InlineData(1178785.5, 0.2, true)]    // FW-5's hop write
        [InlineData(1001.0, 0.0, true)]
        [InlineData(4000.0, 10.0, false)]     // bound 1000 + 0.5*100*100 = 6000
        [InlineData(6001.0, 10.0, true)]
        [InlineData(1.0e7, 1000.0, false)]    // high warp: a curving orbit is never a jump
        [InlineData(double.NaN, 0.2, false)]
        [InlineData(double.PositiveInfinity, 0.2, false)]
        public void IsFollowTargetJump_Bound(double jumpM, double dt, bool expected)
        {
            Assert.Equal(expected, FarWatchDecisions.IsFollowTargetJump(jumpM, dt));
        }

        /// <summary>
        /// Lane LP-17 (2026-12-26_1330): the watch starts on Kerbin's pad, the ghost stands by its real station at Duna,
        /// 25.6 Gm away, and a transform's position moves in steps of 2,048 m there. The velocity read before the camera
        /// moved is some 50 km/s off. It is read anew on the second jump in a row, not carried for the whole watch.
        /// </summary>
        [Fact]
        public void AWrongFirstVelocity_IsReadAnewOnTheSecondJumpInARow()
        {
            const double dt = 0.02;
            var speed = new Vector3d(900.0, 0, 0);
            var start = new Vector3d(1.2e6, 0, 0);
            Vector3d prev = start, velocity = new Vector3d(52000.0, 0, 0);
            bool jumped = false;
            int jumps = 0;
            for (int tick = 1; tick <= 50; tick++)
            {
                Vector3d r = start + speed * (tick * dt);
                bool jump = FarWatchDecisions.IsFollowTargetJump(FarWatchDecisions.FollowTargetJumpMeters(r, prev, velocity, dt), dt);
                if (!FarWatchDecisions.KeepsVelocityOverJump(jump, jumped))
                    velocity = (r - prev) / dt;
                jumps += jump ? 1 : 0;
                jumped = jump;
                prev = r;
            }
            Assert.Equal(2, jumps);
            Assert.Equal(speed.x, velocity.x, 3);
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, true)] // one teleport: not the ghost's speed
        [InlineData(true, true, false)]
        public void KeepsVelocityOverJump_OnlyOverTheFirst(bool jump, bool jumpedLastTick, bool keeps)
        {
            Assert.Equal(keeps, FarWatchDecisions.KeepsVelocityOverJump(jump, jumpedLastTick));
        }

        [Fact]
        public void IsFollowTargetJump_AGhostAtOrbitalSpeedIsNeverAJump()
        {
            // A ghost in a low Kerbin orbit: 2.3 km/s, 9.8 m/s^2. Constant-velocity miss over one
            // tick is 0.5*g*dt^2, far below the bound at every warp.
            foreach (double dt in new[] { 0.02, 0.2, 2.0, 20.0, 200.0 })
                Assert.False(FarWatchDecisions.IsFollowTargetJump(0.5 * 9.8 * dt * dt, dt));
        }

        [Theory]
        [InlineData(10, -1, false)]
        [InlineData(10, 12, true)]
        [InlineData(12, 12, true)]
        [InlineData(13, 12, false)]
        public void InFollowJumpSampleWindow_Table(int frame, int until, bool expected)
        {
            Assert.Equal(expected, FarWatchDecisions.InFollowJumpSampleWindow(frame, until));
        }

        [Fact]
        public void JumpLines_AreInvariantAndKeepTheLanePatterns()
        {
            string jump = FarWatchTransitions.FormatFollowTargetJumpLine("SameBody", 236802.44, 236000.0, 12.5, "Mun", 1, 2, 2);
            Assert.Equal("drone follow target jumped kind=SameBody droneMoveM=236802.4 targetJumpM=236000.0 "
                + "drawnToTargetM=12.5 body=Mun rec=#1 jump=2; kept out of maxDevM, ghost samples skipped for 2 frames", jump);
            string hop = FarWatchTransitions.FormatFollowTargetJumpLine("SoiHop", 1178785.5, double.NaN, double.NaN, "Mun", 1, 1, 2);
            Assert.Contains("targetJumpM=n/a drawnToTargetM=n/a", hop);
            string post = FarWatchTransitions.FormatPostJumpSampleLine("SoiHop", 9.5, 236802.4, 3, 1);
            Assert.Equal("ghost deviation after the follow target jump kind=SoiHop devM=9.5 windowMaxDevM=236802.4 jumpSkips=3 rec=#1", post);
            // The jump fields are appended at the end: the lanes' pins and forbids still read.
            string line = FarWatchTransitions.FormatGhostDeviationLine(9.5, 100, 2, "r")
                + FarWatchTransitions.FormatFollowJumpSuffix(1, 3);
            Assert.Matches(@"ghost deviation over the watch samples=[1-9][0-9]* skips=[0-9]+ maxGhostDevM=[0-9]{1,4}\.[0-9] ", line);
            Assert.EndsWith(" followJumps=1 jumpSkips=3", line);
            foreach (string l in new[] { jump, hop, post })
            {
                Assert.DoesNotMatch("ghostDevM=[0-9]{5,}", l);
                Assert.DoesNotMatch("maxGhostDevM=[0-9]{5,}", l);
            }
        }

        [Theory]
        [InlineData("FW-14-far-watch-loop-mission-end.toml")]
        [InlineData("FW-45-far-watch-supply-route-to-its-dock.toml")]
        public void ALaneThatFollowsAShipUnderWarp_FailsWhenTheShipJumps(string lane)
        {
            string spec = DepartureTurnLaneSyncTests.ReadSpec(lane);
            string jump = FarWatchTransitions.FormatFollowTargetJumpLine("SameBody", 11700.0, 11700.0, 11700.0, "Kerbin", 1, 1, 2);
            Assert.Contains(DepartureTurnLaneSyncTests.Patterns(spec, "forbidden"), p => Regex.IsMatch(jump, p));
            string end = "[FarWatch] " + FarWatchTransitions.FormatGhostDeviationLine(9.5, 100, 2, "8da7c2c2a6d84505b4bc121fdb9f528f");
            string witness = Assert.Single(DepartureTurnLaneSyncTests.Patterns(spec, "required"),
                p => Regex.IsMatch(end + FarWatchTransitions.FormatFollowJumpSuffix(0, 0), p));
            Assert.DoesNotMatch(witness, end + FarWatchTransitions.FormatFollowJumpSuffix(1, 3));
        }

        [Fact]
        public void TickFollow_KeepsJumpsOutOfMaxDev_AndOpensTheSampleWindow()
        {
            string src = Read("Source", "Parsek", "Controllers", "FarWatchController.cs");
            string body = MethodBody(src, "private void TickFollow()");
            Assert.Contains("bool targetMoved = !jump && (soiHop || targetJump);", body);
            Assert.Contains("if (!jump && !targetMoved && dev > winMaxDev) winMaxDev = dev;", body);
            int write = IndexOrFail(body, "CameraDrone.WriteState(");
            Assert.True(IndexOrFail(body, "NoteFollowTargetJump(", write) > write);
            // A same-body jump carries the last velocity, not the teleport's finite difference.
            Assert.Contains("if (canDifference && !keepVelocity)", body);
            Assert.Contains("followTargetJumpedLastTick = targetJump;", body);
            string sample = MethodBody(src, "internal void SampleGhostDeviation()");
            int window = IndexOrFail(sample, "InFollowJumpSampleWindow(ReadFrameCountCore(), ghostDevSkipUntilFrame)");
            Assert.True(window < IndexOrFail(sample, "ghostDevSamples++;"));
            Assert.Contains("ghostDevJumpSkips++;", sample);
        }

        /// <summary>
        /// The tick summary is rate limited, so a watch that ends within 5 s of the last one lost its
        /// final counts (FW-6 `2026-12-24_0317`: the landing fell after the last line). The hand-back
        /// prints them once, on a plain Verbose line, in the shape the lanes read.
        /// </summary>
        [Fact]
        public void HandBack_PrintsTheFinalTickSummaryOutsideTheRateLimit()
        {
            string src = Read("Source", "Parsek", "Controllers", "FarWatchController.cs");
            string body = MethodBody(src, "private void BeginHandoverBack()");
            int print = IndexOrFail(body,
                "ParsekLog.Verbose(DroneTag, FormatTickLine() + FarWatchTransitions.TickSummaryAtWatchEnd);");
            Assert.True(print < IndexOrFail(body, "followGhost = false;"));
            string line = FarWatchTransitions.FormatTickSummary(552, 552, 3, 31, 76.8, 552, 74.4, 640, 5)
                + FarWatchTransitions.FormatFollowJumpSuffix(0, 0)
                + FarWatchTransitions.FormatRecentreSuffix(6)
                + FarWatchTransitions.TickSummaryAtWatchEnd;
            Assert.Matches(@"^ticks=[0-9]+ writes=[0-9]+ skips=[0-9]+ floorClamps=[1-9][0-9]* ", line);
            Assert.Matches(@"ticks=[0-9]+ writes=[0-9]+ [^\n]* recentres=[1-9][0-9]* at=watch-end$", line);
        }
    }
}
