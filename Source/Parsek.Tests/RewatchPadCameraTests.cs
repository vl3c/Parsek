using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Mission Rewatch pad camera (design-mission-rewatch.md 11.16; owner approval 2026-12-01
    /// 17:14Z after V's Steam rewatch log 2026-12-01_1904): the entry curtain, stock's pad framing,
    /// the stationary ghost's surface-north horizon basis and the eased basis turns.
    /// </summary>
    public class RewatchEntryViewTests
    {
        // catches: the curtain never going up on the visit's flight (the parking-orbit flash).
        [Fact]
        public void Curtain_RaisesOnTheVisitFlight_BeforeTheFraming()
        {
            Assert.Equal(RewatchCurtainAction.Raise,
                RewatchEntryView.Decide(raised: false, lifted: false, visit: true, framed: false, 0, 0.0));
            Assert.True(RewatchEntryView.IsDrawn(RewatchCurtainAction.Raise));
        }

        // catches: a black screen in an ordinary flight.
        [Fact]
        public void Curtain_HiddenWithNoVisit()
        {
            Assert.Equal(RewatchCurtainAction.Hidden,
                RewatchEntryView.Decide(false, false, visit: false, framed: false, 0, 0.0));
            Assert.False(RewatchEntryView.IsDrawn(RewatchCurtainAction.Hidden));
        }

        // catches: the curtain lifting the frame of the write, before stock placed the camera.
        [Fact]
        public void Curtain_HoldsUntilTheLiftDelayAfterTheFraming()
        {
            Assert.Equal(RewatchCurtainAction.Hold,
                RewatchEntryView.Decide(true, false, true, framed: false, 0, 1.0));
            Assert.Equal(RewatchCurtainAction.Hold,
                RewatchEntryView.Decide(true, false, true, framed: true, RewatchEntryView.LiftDelayFrames - 1, 1.0));
            Assert.Equal(RewatchCurtainAction.LiftFramed,
                RewatchEntryView.Decide(true, false, true, framed: true, RewatchEntryView.LiftDelayFrames, 1.0));
        }

        // catches: a black screen forever when the framing never comes.
        [Fact]
        public void Curtain_LiftsAtTheBound()
        {
            Assert.Equal(RewatchCurtainAction.Hold,
                RewatchEntryView.Decide(true, false, true, false, 0, RewatchEntryView.CurtainTimeoutSeconds - 0.1));
            Assert.Equal(RewatchCurtainAction.LiftTimeout,
                RewatchEntryView.Decide(true, false, true, false, 0, RewatchEntryView.CurtainTimeoutSeconds));
        }

        // catches: the curtain staying up over a leave or an abort.
        [Fact]
        public void Curtain_LiftsWhenTheVisitEnds_AndNeverRaisesAgain()
        {
            Assert.Equal(RewatchCurtainAction.LiftLeft,
                RewatchEntryView.Decide(true, false, visit: false, framed: false, 0, 1.0));
            Assert.Equal(RewatchCurtainAction.Hidden,
                RewatchEntryView.Decide(false, lifted: true, visit: true, framed: false, 0, 0.0));
        }

        [Fact]
        public void VisitStates_AreEnteringAndWatching()
        {
            foreach (RewatchState s in Enum.GetValues(typeof(RewatchState)))
            {
                bool expected = s == RewatchState.Entering || s == RewatchState.Watching;
                Assert.Equal(expected, RewatchEntryView.IsVisitFlightState(s));
            }
        }

        // catches: the pad framing values drifting from stock's FlightCamera defaults.
        [Fact]
        public void StockPadValues_AreFlightCameraDefaults()
        {
            Assert.Equal(30f, RewatchEntryView.StockPadDistanceMeters);
            Assert.Equal(0.2f, RewatchEntryView.StockPadPitchRad);
            Assert.Equal(0.3f, RewatchEntryView.StockPadHeadingRad);
        }

        // catches: an offset that stock's own decomposition reads back as other angles.
        [Theory]
        [InlineData(0.2f, 0.3f, 30f)]
        [InlineData(0.5f, -1.2f, 80f)]
        [InlineData(-0.1f, 2.5f, 12f)]
        public void StockFrameOffset_RoundTripsThroughStocksDecomposition(float pitch, float hdg, float dist)
        {
            Vector3 offset = RewatchEntryView.StockFrameOffset(pitch, hdg, dist);
            Assert.True(FarWatchCameraCarry.TryDecomposeOffset(Quaternion.identity, offset,
                out float p, out float h, out float d));
            Assert.Equal(pitch, p, 1e-4f);
            Assert.Equal(hdg, h, 1e-4f);
            Assert.Equal(dist, d, 1e-3f);
        }

        // catches: the pad view placed in front of the rocket, or on the wrong side of north.
        [Fact]
        public void StockPadHorizonDirection_IsAboveAndSouthSouthWest()
        {
            Vector3 h = RewatchEntryView.StockPadHorizonDirection();
            FarWatchCameraCarry.HorizonAngles(h, out float pitchDeg, out float hdgDeg);
            Assert.Equal(0.2f * 57.29578f, pitchDeg, 0.01f);
            // The camera sits behind the frame's forward (north) turned by 0.3 rad: clockwise
            // heading -180 + 17.19 from north, i.e. south-south-west of the ghost.
            Assert.Equal(-180f + 0.3f * 57.29578f, hdgDeg, 0.01f);
        }

        [Fact]
        public void LiftLine_NamesTheReason()
        {
            string line = RewatchEntryView.FormatLiftLine(RewatchCurtainAction.LiftFramed, 2.5, 3);
            Assert.Equal("rewatch entry curtain lifted reason=framed shownS=2.50 framesAfterFraming=3", line);
        }
    }

    public class StationaryHorizonBasisTests
    {
        // catches: the arbitrary world-axis fallback (which read south on half the pad longitudes)
        // instead of stock's surface north for a stationary ghost.
        [Fact]
        public void Stationary_NoLastForward_FacesSurfaceNorth()
        {
            Vector3 up = new Vector3(-0.96f, 0f, 0.28f).normalized; // KSC-like: on the equator
            var (forward, _, source) = WatchModeController.ComputeWatchHorizonForward(
                up, Vector3.zero, Vector3.zero, Vector3.up);
            Assert.Equal(HorizonForwardSource.StationaryNorth, source);
            Assert.True(Vector3.Dot(forward, Vector3.up) > 0.999f, $"forward should be north, got {forward}");
        }

        [Fact]
        public void Stationary_OffTheEquator_NorthIsInTheHorizonPlane()
        {
            Vector3 up = new Vector3(0.5f, 0.6f, 0.62f).normalized;
            var (forward, _, source) = WatchModeController.ComputeWatchHorizonForward(
                up, Vector3.zero, Vector3.zero, Vector3.up);
            Assert.Equal(HorizonForwardSource.StationaryNorth, source);
            Assert.True(Mathf.Abs(Vector3.Dot(forward, up)) < 1e-4f);
            Assert.True(forward.y > 0f, $"north should climb toward the pole, got {forward}");
        }

        // catches: a pole (north undefined) producing a zero forward.
        [Fact]
        public void Stationary_AtThePole_KeepsTheArbitraryPerpendicular()
        {
            var (forward, _, source) = WatchModeController.ComputeWatchHorizonForward(
                Vector3.up, Vector3.zero, Vector3.zero, Vector3.up);
            Assert.Equal(HorizonForwardSource.ArbitraryPerpendicularFallback, source);
            Assert.True(forward.sqrMagnitude > 0.9f);
        }

        // catches: liftoff's first 0.1 m/s of noise taking the heading (the 67 deg turn).
        [Fact]
        public void BelowTheUsableSpeed_HoldsTheLastForward()
        {
            Vector3 north = Vector3.forward;
            var (forward, _, source) = WatchModeController.ComputeWatchHorizonForward(
                Vector3.up, new Vector3(-0.3f, 40f, -0.6f), north, Vector3.zero);
            Assert.Equal(HorizonForwardSource.LastForwardFallback, source);
            Assert.True(Vector3.Dot(forward, north) > 0.999f);
        }

        [Fact]
        public void AtTheUsableSpeed_FollowsTheVelocity()
        {
            var (forward, _, source) = WatchModeController.ComputeWatchHorizonForward(
                Vector3.up, new Vector3(1.5f, 40f, 0f), Vector3.forward, Vector3.zero);
            Assert.Equal(HorizonForwardSource.ProjectedVelocity, source);
            Assert.True(Vector3.Dot(forward, Vector3.right) > 0.999f);
        }

        // catches: a moving ghost's basis changed by the stationary rule.
        [Fact]
        public void Moving_IgnoresTheNorthAxis()
        {
            var (forward, _, source) = WatchModeController.ComputeWatchHorizonForward(
                Vector3.up, new Vector3(100f, 0f, 0f), Vector3.zero, Vector3.forward);
            Assert.Equal(HorizonForwardSource.ProjectedVelocity, source);
            Assert.True(Vector3.Dot(forward, Vector3.right) > 0.999f);
        }
    }

    public class WatchHorizonEaseTests
    {
        private static readonly Vector3 Up = Vector3.up;
        private static readonly Vector3 North = Vector3.forward;
        private static readonly Vector3 East = Vector3.right;

        private static WatchHorizonEaseState Shown(Vector3 v)
        {
            var s = default(WatchHorizonEaseState);
            WatchHorizonEase.Step(ref s, v, Up, 0.02f, immediate: true, out _);
            return s;
        }

        [Fact]
        public void FirstStep_Snaps()
        {
            var s = default(WatchHorizonEaseState);
            Vector3 r = WatchHorizonEase.Step(ref s, East, Up, 0.02f, immediate: false, out var ev);
            Assert.Equal(WatchHorizonEaseEvent.Snapped, ev);
            Assert.Equal(East, r);
        }

        // catches: a re-target or a mode change easing instead of jumping (the player's own action).
        [Fact]
        public void Immediate_SnapsEvenOnALargeTurn()
        {
            var s = Shown(North);
            Vector3 r = WatchHorizonEase.Step(ref s, East, Up, 0.02f, immediate: true, out var ev);
            Assert.Equal(WatchHorizonEaseEvent.Snapped, ev);
            Assert.Equal(East, r);
            Assert.False(s.Easing);
        }

        // catches: ordinary gradual heading changes lagging behind the ghost.
        [Fact]
        public void SmallTurn_IsFollowedAtOnce()
        {
            var s = Shown(North);
            Vector3 target = WatchHorizonEase.RotateOnHorizon(North, East, Up, 5f / 90f);
            Vector3 r = WatchHorizonEase.Step(ref s, target, Up, 0.02f, false, out var ev);
            Assert.Equal(WatchHorizonEaseEvent.None, ev);
            Assert.Equal(target, r);
        }

        // catches: the liftoff snap (a 67 deg basis turn in one frame).
        [Fact]
        public void LargeTurn_EasesOverTheDuration()
        {
            var s = Shown(North);
            Vector3 r = WatchHorizonEase.Step(ref s, East, Up, 0.02f, false, out var ev);
            Assert.Equal(WatchHorizonEaseEvent.Started, ev);
            Assert.Equal(North, r);
            Assert.Equal(90f, s.AngleDeg, 0.01f);

            r = WatchHorizonEase.Step(ref s, East, Up, WatchHorizonEase.DurationSeconds * 0.5f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.Easing, ev);
            // Smoothstep at the half: half the angle.
            Assert.Equal(45f, WatchHorizonEase.HorizonAngleDeg(North, r, Up), 0.1f);

            r = WatchHorizonEase.Step(ref s, East, Up, WatchHorizonEase.DurationSeconds * 0.6f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.Finished, ev);
            Assert.Equal(East, r);
            Assert.False(s.Easing);

            WatchHorizonEase.Step(ref s, East, Up, 0.02f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.None, ev);
        }

        [Fact]
        public void TargetTurningAgainDuringAnEase_RestartsFromTheShownForward()
        {
            var s = Shown(North);
            WatchHorizonEase.Step(ref s, East, Up, 0.02f, false, out _);
            Vector3 mid = WatchHorizonEase.Step(ref s, East, Up, WatchHorizonEase.DurationSeconds * 0.5f, false, out _);
            Vector3 west = -East;
            Vector3 r = WatchHorizonEase.Step(ref s, west, Up, 0.02f, false, out var ev);
            Assert.Equal(WatchHorizonEaseEvent.Started, ev);
            Assert.True(Vector3.Dot(mid, r) > 0.9999f);
            Assert.True(Vector3.Dot(mid, s.From) > 0.9999f);
            Assert.Equal(west, s.To);
        }

        // catches (review of 6e2b598c5): a target turning more than the threshold every call (an
        // inclined low orbit at high warp) restarting the ease every frame, so the shown forward
        // never moved and HorizonLocked froze on a stale vector.
        [Fact]
        public void TargetTurning15DegEveryCall_ShownForwardKeepsMoving()
        {
            var s = Shown(North);
            Vector3 target = North;
            Vector3 previous = North;
            int stuck = 0;
            for (int i = 0; i < 60; i++)
            {
                float a = 15f * Mathf.Deg2Rad;
                target = (target * Mathf.Cos(a) + Vector3.Cross(Up, target) * Mathf.Sin(a)).normalized;
                Vector3 r = WatchHorizonEase.Step(ref s, target, Up, 1f / 60f, false, out _);
                if (Vector3.Dot(r, previous) > 0.99999f)
                    stuck++;
                previous = r;
                Assert.True(Mathf.Abs(Vector3.Dot(r, Up)) < 1e-4f, "shown forward left the horizon plane");
            }
            // Only the first call (the ease start) may show the old forward.
            Assert.True(stuck <= 1, $"shown forward unmoved on {stuck} calls");
            Assert.True(Vector3.Dot(previous, target) > 0.9999f, "shown forward should be on the target");
        }

        [Fact]
        public void RapidTurns_SnapForTheCooldown_ThenEaseAgain()
        {
            var s = Shown(North);
            WatchHorizonEase.Step(ref s, East, Up, 0.02f, false, out var ev);
            Assert.Equal(WatchHorizonEaseEvent.Started, ev);
            Vector3 r = WatchHorizonEase.Step(ref s, -North, Up, 0.02f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.Snapped, ev);
            Assert.Equal(-North, r);
            r = WatchHorizonEase.Step(ref s, -East, Up, 0.02f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.Snapped, ev);
            Assert.Equal(-East, r);
            // A quiet second later a large turn eases again.
            WatchHorizonEase.Step(ref s, -East, Up, WatchHorizonEase.DurationSeconds + 0.1f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.None, ev);
            WatchHorizonEase.Step(ref s, North, Up, 0.02f, false, out ev);
            Assert.Equal(WatchHorizonEaseEvent.Started, ev);
        }

        // catches: a shown forward left off the horizon after the ghost moved over the curved body.
        [Fact]
        public void ShownForward_IsReprojectedOntoTheCurrentHorizon()
        {
            var s = Shown(North);
            WatchHorizonEase.Step(ref s, East, Up, 0.02f, false, out _);
            Vector3 tiltedUp = new Vector3(0f, 0.9f, 0.436f).normalized;
            Vector3 eastOnTilted = WatchHorizonEase.Reproject(East, tiltedUp, East);
            Vector3 r = WatchHorizonEase.Step(ref s, eastOnTilted, tiltedUp, 0.3f, false, out _);
            Assert.True(Mathf.Abs(Vector3.Dot(r, tiltedUp)) < 1e-4f, $"got {r}");
        }

        // catches: easing under time warp (a 10000x orbit turns the heading tens of degrees per frame).
        [Theory]
        [InlineData(1f, false)]
        [InlineData(2f, true)]
        [InlineData(10000f, true)]
        public void Warp_AboveOneX_Snaps(float warp, bool snap)
        {
            Assert.Equal(snap, WatchHorizonEase.ShouldSnap(false, false, warp, false, false));
        }

        // catches: a loop restart or a time jump back on the same ghost state easing from the old end.
        [Fact]
        public void LoopRestartOrJumpBack_Snaps()
        {
            Assert.True(WatchHorizonEase.ShouldSnap(false, false, 1f, loopCycleChanged: true, playbackIndexWentBack: false));
            Assert.True(WatchHorizonEase.ShouldSnap(false, false, 1f, loopCycleChanged: false, playbackIndexWentBack: true));
            Assert.True(WatchHorizonEase.ShouldSnap(ownerChanged: true, false, 1f, false, false));
            Assert.True(WatchHorizonEase.ShouldSnap(false, modeChanged: true, 1f, false, false));
            Assert.False(WatchHorizonEase.ShouldSnap(false, false, 1f, false, false));
        }

        // catches: the ease taking the long way round.
        [Fact]
        public void RotateOnHorizon_TakesTheShortWay()
        {
            Vector3 r = WatchHorizonEase.RotateOnHorizon(North, -East, Up, 0.5f);
            Vector3 expected = (North - East).normalized;
            Assert.True(Vector3.Dot(r, expected) > 0.999f, $"got {r}");
        }

        [Fact]
        public void Progress_AndSmoothStep_Clamp()
        {
            Assert.Equal(0f, WatchHorizonEase.Progress(-1f, 1f));
            Assert.Equal(1f, WatchHorizonEase.Progress(5f, 1f));
            Assert.Equal(1f, WatchHorizonEase.Progress(0.1f, 0f));
            Assert.Equal(0f, WatchHorizonEase.SmoothStep(0f));
            Assert.Equal(1f, WatchHorizonEase.SmoothStep(1f));
            Assert.Equal(0.5f, WatchHorizonEase.SmoothStep(0.5f), 1e-5f);
        }

        [Fact]
        public void StartLine_IsInvariant()
        {
            string line = WatchHorizonEase.FormatStartLine(106, "abc", "LastForwardFallback", "ProjectedVelocity",
                67.2f, "-162.8");
            Assert.Equal("Watch horizon ease: rec=#106 id=abc from=LastForwardFallback to=ProjectedVelocity "
                + "angleDeg=67.2 durationS=1.0 viewHdgDeg=-162.8", line);
        }
    }
}
