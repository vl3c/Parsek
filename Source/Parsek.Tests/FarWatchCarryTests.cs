using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The far watch's warp carry (design-far-watch.md 8.4). V's in-game test 2026-11-29: at 10x
    /// in the near watch, the first follow tick after the takeover read 1x. The takeover drops to
    /// 1x for its switch (<c>FarWatchController.TryStart</c>'s <c>TimeWarp.SetRate(0, true)</c>, and
    /// the hand-back's in <c>BeginHandoverBack</c>) and nothing put the rate back. Stock's own
    /// vessel switch does not touch the warp (decompiled 1.12.5 <c>FlightGlobals.setActiveVessel</c>
    /// has no TimeWarp call), so the reset was Parsek's own drop.
    /// </summary>
    public class FarWatchWarpCarryTests
    {
        // Stock 1.12.5 ladders.
        private static readonly float[] StockRails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        private static readonly float[] StockPhysics = { 1f, 2f, 3f, 4f };
        // A BetterTimeWarp-style replacement table: more rungs, other rates at the same indices.
        private static readonly float[] BtwRails = { 1f, 2f, 5f, 10f, 25f, 50f, 100f, 1000f, 10000f, 100000f, 1000000f };

        private static FarWatchWarpSnapshot Snap(int idx, bool physics, float[] rails, float[] phys)
            => FarWatchWarpCarry.Capture(idx, physics, rails, phys);

        // catches: the takeover leaving the near watch's 10x at 1x (V's report).
        [Fact]
        public void Takeover_10xRails_IsCarried()
        {
            var from = Snap(2, false, StockRails, StockPhysics);
            Assert.Equal(10f, from.Rate);
            var plan = FarWatchWarpCarry.Plan(from, 0, StockRails, StockPhysics, StockRails.Length - 1, true, null);
            Assert.True(plan.Apply);
            Assert.Equal(2, plan.RateIndex);
            Assert.False(plan.Physics);
            Assert.Equal(FarWatchWarpCarry.ReasonCarried, plan.Reason);
            Assert.Equal(FarWatchWarpCarry.LimitNone, plan.LimitedBy);
        }

        // catches: a mod's rate table read as stock's (restoring "index 2 = 10x" on a table
        // where index 2 is 5x, or the reverse).
        [Fact]
        public void BetterTimeWarpTable_SameTable_RestoresTheSameRung()
        {
            var from = Snap(3, false, BtwRails, StockPhysics);
            Assert.Equal(10f, from.Rate);
            var plan = FarWatchWarpCarry.Plan(from, 0, BtwRails, StockPhysics, -1, true, null);
            Assert.True(plan.Apply);
            Assert.Equal(3, plan.RateIndex);
            Assert.Equal(FarWatchWarpCarry.LimitNone, plan.LimitedBy);
        }

        [Fact]
        public void ChangedTable_MatchesByRate_NeverFaster()
        {
            bool byRate;
            // 10x captured on stock (index 2) restored on the BTW table: index 3 there is 10x.
            Assert.Equal(3, FarWatchWarpCarry.ResolveIndexOnLadder(2, 10f, BtwRails, out byRate));
            Assert.True(byRate);
            // 10x captured on BTW (index 3) restored on stock: index 2.
            Assert.Equal(2, FarWatchWarpCarry.ResolveIndexOnLadder(3, 10f, StockRails, out byRate));
            Assert.True(byRate);
            // 25x (BTW only) on stock: the highest rung not above it, 10x.
            Assert.Equal(2, FarWatchWarpCarry.ResolveIndexOnLadder(4, 25f, StockRails, out byRate));
            // An index past the table's end.
            Assert.Equal(7, FarWatchWarpCarry.ResolveIndexOnLadder(10, 1000000f, StockRails, out byRate));
            Assert.Equal(-1, FarWatchWarpCarry.ResolveIndexOnLadder(2, 10f, null, out byRate));

            var plan = FarWatchWarpCarry.Plan(Snap(4, false, BtwRails, StockPhysics), 0, StockRails, StockPhysics, -1, true, null);
            Assert.True(plan.Apply);
            Assert.Equal(2, plan.RateIndex);
            Assert.Equal(FarWatchWarpCarry.LimitRateTable, plan.LimitedBy);
        }

        // catches: the carry warping past Parsek's return-point ceiling (8.4).
        [Fact]
        public void ReturnPointCeiling_LowersTheCarriedRate()
        {
            var plan = FarWatchWarpCarry.Plan(Snap(6, false, StockRails, StockPhysics), 0, StockRails, StockPhysics, 3, true, null);
            Assert.True(plan.Apply);
            Assert.Equal(3, plan.RateIndex);
            Assert.Equal(FarWatchWarpCarry.LimitCeiling, plan.LimitedBy);
            var low = FarWatchWarpCarry.Plan(Snap(6, false, StockRails, StockPhysics), 0, StockRails, StockPhysics, 0, true, null);
            Assert.False(low.Apply);
            Assert.Equal(FarWatchWarpCarry.ReasonLimitedTo1x, low.Reason);
            Assert.Equal(FarWatchWarpCarry.LimitCeiling, low.LimitedBy);
        }

        // catches: physics warp carried as the rails rung of the same index (3 = 50x rails, 4x physics).
        [Fact]
        public void PhysicsWarp_IsCarriedOnThePhysicsLadder_AndTheCeilingDoesNotRead()
        {
            var from = Snap(3, true, StockRails, StockPhysics);
            Assert.Equal(4f, from.Rate);
            var plan = FarWatchWarpCarry.Plan(from, 0, StockRails, StockPhysics, 0, true, null);
            Assert.True(plan.Apply);
            Assert.True(plan.Physics);
            Assert.Equal(3, plan.RateIndex);
            var refused = FarWatchWarpCarry.Plan(from, 0, StockRails, StockPhysics, -1, false, null);
            Assert.False(refused.Apply);
            Assert.Equal(FarWatchWarpCarry.RefusalPhysicsNotAllowed, refused.Refusal);
        }

        [Fact]
        public void NothingToCarry_AtOneX_EvenWhenRefused()
        {
            var plan = FarWatchWarpCarry.Plan(Snap(0, false, StockRails, StockPhysics), 0, StockRails, StockPhysics, -1, true,
                FarWatchWarpCarry.RefusalForcedReturn);
            Assert.False(plan.Apply);
            Assert.Equal(FarWatchWarpCarry.ReasonNothing, plan.Reason);
            Assert.Null(plan.Refusal);
        }

        // catches: the carry overwriting a rate the player set after the switch's 1x.
        [Fact]
        public void PlayerChangedTheRate_TheCarryStandsAside()
        {
            var plan = FarWatchWarpCarry.Plan(Snap(2, false, StockRails, StockPhysics), 4, StockRails, StockPhysics, -1, true, null);
            Assert.False(plan.Apply);
            Assert.Equal(FarWatchWarpCarry.RefusalPlayerChanged, plan.Refusal);
            Assert.False(FarWatchWarpCarry.Plan(default(FarWatchWarpSnapshot), 0, StockRails, StockPhysics, -1, true, null).Apply);
        }

        // catches: a forced return (the ship's danger) handing the player back at 1000x.
        [Theory]
        [InlineData(FarWatchEndReason.PlayerStop, null)]
        [InlineData(FarWatchEndReason.SeamStop, null)]
        [InlineData(FarWatchEndReason.WatchExit, null)]
        [InlineData(FarWatchEndReason.GhostNearShip, null)]
        [InlineData(FarWatchEndReason.WatchNearGhost, null)]
        [InlineData(FarWatchEndReason.GhostGone, null)]
        [InlineData(FarWatchEndReason.ReturnPoint, FarWatchWarpCarry.RefusalForcedReturn)]
        [InlineData(FarWatchEndReason.ShipUnsafe, FarWatchWarpCarry.RefusalForcedReturn)]
        [InlineData(FarWatchEndReason.SwitchRequested, FarWatchWarpCarry.RefusalSwitchPending)]
        [InlineData(FarWatchEndReason.EndSpawnSwitch, FarWatchWarpCarry.RefusalEndSpawn)]
        [InlineData(FarWatchEndReason.DroneLost, FarWatchWarpCarry.RefusalLoss)]
        [InlineData(FarWatchEndReason.ShipLost, FarWatchWarpCarry.RefusalLoss)]
        public void HandBack_CarriesOnlyWhereSafe(object reasonBoxed, string want)
        {
            var reason = (FarWatchEndReason)reasonBoxed;
            Assert.Equal(want, FarWatchWarpCarry.HandBackRefusal(reason));
            var plan = FarWatchWarpCarry.Plan(Snap(5, false, StockRails, StockPhysics), 0, StockRails, StockPhysics, -1, true,
                FarWatchWarpCarry.HandBackRefusal(reason));
            Assert.Equal(want == null, plan.Apply);
        }

        // catches: the carry line drifting from the token a lane asserts, or a culture's comma.
        [Fact]
        public void CarryLine_IsPinnedAndInvariant()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var from = Snap(2, false, StockRails, StockPhysics);
                var plan = FarWatchWarpCarry.Plan(from, 0, StockRails, StockPhysics, -1, true, null);
                Assert.Equal(
                    "far watch warp carry: from=2 rails to=2 rails at=takeover reason=carried limitedBy=none refusal=none fromRate=10 toRate=10",
                    FarWatchWarpCarry.FormatCarryLine(from, 2, false, 10f, FarWatchWarpCarryMoment.Takeover, plan));
                var p2 = FarWatchWarpCarry.Plan(Snap(1, true, StockRails, StockPhysics), 0, StockRails, StockPhysics, -1, true,
                    FarWatchWarpCarry.RefusalForcedReturn);
                Assert.Equal(
                    "far watch warp carry: from=1 physics to=0 rails at=hand-back reason=refused limitedBy=none refusal=forced-return fromRate=2 toRate=1",
                    FarWatchWarpCarry.FormatCarryLine(Snap(1, true, StockRails, StockPhysics), 0, false, 1f,
                        FarWatchWarpCarryMoment.HandBack, p2));
                Assert.Contains("fromRate=2.5", FarWatchWarpCarry.FormatCarryLine(
                    new FarWatchWarpSnapshot { Valid = true, RateIndex = 1, Rate = 2.5f }, 0, false, 1f,
                    FarWatchWarpCarryMoment.Abort, p2));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        [Fact]
        public void CarryLine_GoesThroughTheLogSinkOnTheWarpTag()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            try
            {
                var from = Snap(2, false, StockRails, StockPhysics);
                var plan = FarWatchWarpCarry.Plan(from, 0, StockRails, StockPhysics, -1, true, null);
                ParsekLog.Info("FarWatchWarp", FarWatchWarpCarry.FormatCarryLine(from, 2, false, 10f, FarWatchWarpCarryMoment.Takeover, plan));
                Assert.Contains(lines, l => l.Contains("[FarWatchWarp]") && l.Contains("far watch warp carry: from=2 rails to=2 rails at=takeover reason=carried"));
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
        }

        // ---- the hand-back carry's idle step (review of 07abe4334: the guards had no cell)

        private static FarWatchHandbackWarpStep Step(bool settle, FarWatchWarpCarryMoment at, double held,
            string refusal, bool active, bool locked, int waits, out string refusalOut)
            => FarWatchWarpCarry.DecideHandbackStep(settle, at, held, refusal, active, locked, waits, out refusalOut);

        // catches: the settle wait deleted or moved after a branch that goes; the rate would go
        // back onto a landed ship before it unpacked and settled (the hand-back bounce), whatever
        // else holds, a decided refusal included.
        [Theory]
        [InlineData(null, true, false)]
        [InlineData(null, false, true)]
        [InlineData("forced-return", true, false)]
        [InlineData(null, true, true)]
        public void HandBackStep_TheSettleCheckWaitsFirst(string refusal, bool active, bool locked)
        {
            string r;
            Assert.Equal(FarWatchHandbackWarpStep.WaitSettle,
                Step(true, FarWatchWarpCarryMoment.HandBack, 100, refusal, active, locked, 0, out r));
            Assert.Equal(FarWatchHandbackWarpStep.WaitSettle,
                Step(true, FarWatchWarpCarryMoment.Abort, 100, refusal, active, locked, 0, out r));
            Assert.Equal(refusal, r);
        }

        // catches: the ship-not-active refusal dropped (the rate would go onto whatever vessel
        // holds focus) or read before a refusal already decided.
        [Fact]
        public void HandBackStep_AShipWithoutFocusRefuses_ADecidedRefusalWins()
        {
            string r;
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, null, false, false, 0, out r));
            Assert.Equal(FarWatchWarpCarry.RefusalShipNotActive, r);
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, FarWatchWarpCarry.RefusalLoss, false, true, 0, out r));
            Assert.Equal(FarWatchWarpCarry.RefusalLoss, r);
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, null, true, false, 0, out r));
            Assert.Null(r);
        }

        // catches: the TIMEWARP lock wait dropped (a carry under a lock) or never ending.
        [Fact]
        public void HandBackStep_ALockWaitsUntilTheCapThenRefuses()
        {
            string r;
            Assert.Equal(FarWatchHandbackWarpStep.WaitLock,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, null, true, true, 0, out r));
            Assert.Null(r);
            Assert.Equal(FarWatchHandbackWarpStep.WaitLock,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, null, true, true, FarWatchWarpCarry.LockWaitMaxUpdates - 2, out r));
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, null, true, true, FarWatchWarpCarry.LockWaitMaxUpdates - 1, out r));
            Assert.Equal(FarWatchWarpCarry.RefusalTimeWarpLocked, r);
        }

        // catches: an aborted start's carry put back at once, so a drone that keeps failing to
        // load flips the rate 1x, carried, 1x on every retry (review of 07abe4334); and the hold
        // shorter than the retry pace, so the retry could never adopt it.
        [Fact]
        public void HandBackStep_AnAbortWaitsForTheTakeoversRetry()
        {
            Assert.True(FarWatchWarpCarry.AbortRetryHoldSeconds > FarWatchTakeoverGate.RetrySeconds);
            string r;
            Assert.Equal(FarWatchHandbackWarpStep.WaitRetry,
                Step(false, FarWatchWarpCarryMoment.Abort, 0.5, null, true, false, 0, out r));
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.Abort, FarWatchWarpCarry.AbortRetryHoldSeconds, null, true, false, 0, out r));
            Assert.Null(r);
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.HandBack, 0.5, null, true, false, 0, out r));
            Assert.Equal(FarWatchHandbackWarpStep.Go,
                Step(false, FarWatchWarpCarryMoment.Takeover, 0.5, null, true, false, 0, out r));
        }

        // catches: a retry that does not adopt the waiting rate (the flip comes back), or adopts
        // over a rate the player set meanwhile.
        [Fact]
        public void ANewWatch_AdoptsAWaitingRate_OnlyOverTheSwitchs1x()
        {
            var tenX = Snap(2, false, StockRails, StockPhysics);
            var oneX = Snap(0, false, StockRails, StockPhysics);
            var fiftyX = Snap(3, false, StockRails, StockPhysics);
            Assert.True(FarWatchWarpCarry.AdoptsPendingCarry(oneX, tenX));
            Assert.False(FarWatchWarpCarry.AdoptsPendingCarry(fiftyX, tenX));
            Assert.False(FarWatchWarpCarry.AdoptsPendingCarry(oneX, oneX));
            Assert.False(FarWatchWarpCarry.AdoptsPendingCarry(default(FarWatchWarpSnapshot), tenX));
        }

        // catches: an end before the takeover's carry ran (HandoverOut) carrying the live 1x,
        // which loses the near watch's rate.
        [Fact]
        public void HandBackFrom_UsesTheTakeoverSnapshotUntilItsCarryRan()
        {
            var tenX = Snap(2, false, StockRails, StockPhysics);
            var oneX = Snap(0, false, StockRails, StockPhysics);
            var fiftyX = Snap(3, false, StockRails, StockPhysics);
            bool fromTakeover;
            Assert.Equal(2, FarWatchWarpCarry.HandBackFrom(true, tenX, oneX, out fromTakeover).RateIndex);
            Assert.True(fromTakeover);
            Assert.Equal(3, FarWatchWarpCarry.HandBackFrom(false, tenX, fiftyX, out fromTakeover).RateIndex);
            Assert.False(fromTakeover);
            Assert.Equal(0, FarWatchWarpCarry.HandBackFrom(true, default(FarWatchWarpSnapshot), oneX, out fromTakeover).RateIndex);
            Assert.False(fromTakeover);
        }

        [Fact]
        public void WaitLine_IsPinnedAndInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string line = FarWatchWarpCarry.FormatWaitLine(FarWatchHandbackWarpStep.WaitLock,
                    FarWatchWarpCarryMoment.HandBack, Snap(2, false, StockRails, StockPhysics), 1234);
                Assert.Equal("far watch warp carry waiting for=timewarp-lock at=hand-back rateIndex=2 rails lockWaits=1234", line);
                Assert.Equal("settle", FarWatchWarpCarry.StepToken(FarWatchHandbackWarpStep.WaitSettle));
                Assert.Equal("takeover-retry", FarWatchWarpCarry.StepToken(FarWatchHandbackWarpStep.WaitRetry));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }

    /// <summary>
    /// The far watch's camera carry (design-far-watch.md 7.7). Stock's FlightCamera reads its frame
    /// from the ACTIVE vessel (<c>FlightGlobals.GetFoR</c> -> <c>ActiveVessel.ReferenceTransform</c>),
    /// so at the takeover the frame moves from the ship to the drone at the ghost, 290 km away, and
    /// the old placement (stock's <c>SetCamCoordsFromPosition</c>, which decomposes against the
    /// frame still current at the switch, the ship's) left the same angles to be read in the
    /// drone's frame on the next LateUpdate: another view.
    /// </summary>
    public class FarWatchCameraCarryTests
    {
        private static Quaternion AxisAngle(Vector3 axis, float deg)
        {
            float l = (float)Math.Sqrt(axis.x * axis.x + axis.y * axis.y + axis.z * axis.z);
            double half = deg * Math.PI / 360.0;
            float s = (float)Math.Sin(half) / l;
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(half));
        }

        private static Vector3 Rot(Quaternion q, Vector3 v) => WatchModeController.RotateVectorByQuaternion(q, v);

        // Stock's camera placement (decompiled 1.12.5 FlightCamera.LateUpdate): the pivot at
        // frame * Yaw(hdg) * Pitch(pitch) with the camera at (0, 0, -distance) in it.
        private static Vector3 LocalOffsetDirection(float pitchRad, float hdgRad)
        {
            float cp = (float)Math.Cos(pitchRad);
            return new Vector3(-cp * (float)Math.Sin(hdgRad), (float)Math.Sin(pitchRad), -cp * (float)Math.Cos(hdgRad));
        }

        private static Vector3 ComposeOffset(Quaternion frame, float pitchRad, float hdgRad, float distance)
        {
            return FarWatchCameraCarry.Rotate(frame, LocalOffsetDirection(pitchRad, hdgRad)) * distance;
        }

        // catches: the pure type's local rotation drifting from the watch camera's helper.
        [Fact]
        public void Rotate_MatchesTheWatchCameraHelper()
        {
            var qs = new[]
            {
                new Quaternion(0.1f, 0.7f, -0.2f, 0.6f),
                new Quaternion(0f, 0f, 0f, 1f),
                new Quaternion(2f, -1f, 0.5f, 3f),
            };
            var v = new Vector3(0.3f, -1.2f, 2.5f);
            foreach (var q in qs)
                Near(WatchModeController.RotateVectorByQuaternion(q, v), FarWatchCameraCarry.Rotate(q, v), 1e-4f);
        }

        private static void Close(float want, float got, int digits)
        {
            Assert.Equal((double)want, (double)got, digits);
        }

        private static void Near(Vector3 a, Vector3 b, float tol = 1e-3f)
        {
            Assert.True(Math.Abs(a.x - b.x) < tol && Math.Abs(a.y - b.y) < tol && Math.Abs(a.z - b.z) < tol,
                string.Format(CultureInfo.InvariantCulture, "({0},{1},{2}) vs ({3},{4},{5})", a.x, a.y, a.z, b.x, b.y, b.z));
        }

        // catches: the local direction not matching stock's pivot rotation frame * Yaw(hdg) * Pitch(pitch)
        // with the camera at (0, 0, -distance) (decompiled FlightCamera.LateUpdate / getRotation).
        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(30f, 0f)]
        [InlineData(52.8f, -42.9f)]
        [InlineData(-20f, 135f)]
        [InlineData(80f, 270f)]
        public void LocalDirection_IsStocksYawThenPitchOfBack(float pitchDeg, float hdgDeg)
        {
            float p = pitchDeg * Mathf.Deg2Rad, h = hdgDeg * Mathf.Deg2Rad;
            Vector3 stock = Rot(AxisAngle(Vector3.up, hdgDeg), Rot(AxisAngle(Vector3.right, pitchDeg), new Vector3(0f, 0f, -1f)));
            Near(stock, LocalOffsetDirection(p, h));
        }

        // catches: the decomposition not being stock's SetCamCoordsFromPosition inverse.
        [Theory]
        [InlineData(52.8f, -42.9f, 24.9f)]
        [InlineData(10f, 170f, 120f)]
        [InlineData(-30f, -170f, 3000f)]
        [InlineData(0f, 0f, 75f)]
        public void ComposeThenDecompose_RoundTrips(float pitchDeg, float hdgDeg, float dist)
        {
            Quaternion frame = AxisAngle(new Vector3(0.3f, 1f, -0.2f), 47f);
            Vector3 off = ComposeOffset(frame, pitchDeg * Mathf.Deg2Rad, hdgDeg * Mathf.Deg2Rad, dist);
            Assert.True(FarWatchCameraCarry.TryDecomposeOffset(frame, off, out float p, out float h, out float d));
            Close(dist, d, 2);
            Close(pitchDeg, p * Mathf.Rad2Deg, 2);
            float dh = Mathf.DeltaAngle(hdgDeg, h * Mathf.Rad2Deg);
            Assert.True(Math.Abs(dh) < 0.01f, "heading " + dh.ToString(CultureInfo.InvariantCulture));
            Assert.False(FarWatchCameraCarry.TryDecomposeOffset(frame, Vector3.zero, out _, out _, out _));
        }

        // catches: the takeover keeping the ship-frame angles for the drone's frame (the old
        // placement): the view moves by the angle between the two frames. With the carry the
        // world offset after the switch equals the one before.
        [Fact]
        public void Takeover_TheViewKeepsItsWorldOffset_AcrossAFrameChange()
        {
            // The ship's SRF_NORTH at one place, the drone's 290 km away on Kerbin (~27.7 deg of arc).
            Quaternion shipFrame = AxisAngle(new Vector3(0f, 0f, 1f), 5f);
            Quaternion droneFrame = AxisAngle(new Vector3(0f, 0f, 1f), 5f + 27.7f);
            float p0 = 52.8f * Mathf.Deg2Rad, h0 = -42.9f * Mathf.Deg2Rad;
            Vector3 before = ComposeOffset(shipFrame, p0, h0, 24.9f);

            Vector3 naive = ComposeOffset(droneFrame, p0, h0, 24.9f);
            Assert.True(FarWatchCameraCarry.AngleBetweenDeg(before, naive) > 5f);

            Assert.True(FarWatchCameraCarry.TryDecomposeOffset(droneFrame, before, out float p1, out float h1, out float d1));
            Vector3 after = ComposeOffset(droneFrame, p1, h1, d1);
            Assert.True(FarWatchCameraCarry.AngleBetweenDeg(before, after) < 0.05f);
            Close(24.9f, d1, 2);
        }

        [Theory]
        [InlineData(FlightCamera.Modes.AUTO, FlightCamera.Modes.FREE, FarWatchCameraFrame.SurfaceNorth)]
        [InlineData(FlightCamera.Modes.AUTO, FlightCamera.Modes.ORBITAL, FarWatchCameraFrame.Absolute)]
        [InlineData(FlightCamera.Modes.FREE, FlightCamera.Modes.ORBITAL, FarWatchCameraFrame.SurfaceNorth)]
        [InlineData(FlightCamera.Modes.ORBITAL, FlightCamera.Modes.FREE, FarWatchCameraFrame.Absolute)]
        [InlineData(FlightCamera.Modes.CHASE, FlightCamera.Modes.FREE, FarWatchCameraFrame.Unsupported)]
        [InlineData(FlightCamera.Modes.LOCKED, FlightCamera.Modes.FREE, FarWatchCameraFrame.Unsupported)]
        public void Frame_IsTheOneStockReadsNext(FlightCamera.Modes mode, FlightCamera.Modes auto, object wantBoxed)
        {
            var want = (FarWatchCameraFrame)wantBoxed;
            Assert.Equal(want, FarWatchCameraCarry.ResolveFrame(mode, auto));
        }

        [Fact]
        public void HorizonBasis_IsOrthonormal_AndAnglesReadNorthAndEast()
        {
            Vector3 body = new Vector3(100f, -50f, 20f);
            Vector3 pivot = body + new Vector3(0f, 0f, 600000f);   // on the "equator" along +z
            Assert.True(FarWatchCameraCarry.TryHorizonBasis(pivot, body, Vector3.up, out var up, out var north, out var east));
            Near(up, new Vector3(0f, 0f, 1f));
            Near(north, new Vector3(0f, 1f, 0f));
            Close(0f, Vector3.Dot(up, east), 4);
            Close(0f, Vector3.Dot(north, east), 4);

            FarWatchCameraCarry.HorizonAngles(FarWatchCameraCarry.ToHorizon(north, up, north, east), out float p, out float h);
            Close(0f, p, 3);
            Close(0f, h, 3);
            FarWatchCameraCarry.HorizonAngles(FarWatchCameraCarry.ToHorizon(east, up, north, east), out p, out h);
            Close(90f, h, 3);
            FarWatchCameraCarry.HorizonAngles(FarWatchCameraCarry.ToHorizon(up, up, north, east), out p, out h);
            Close(90f, p, 3);

            // On the axis line there is no north.
            Assert.False(FarWatchCameraCarry.TryHorizonBasis(body + new Vector3(0f, 600000f, 0f), body, Vector3.up, out _, out _, out _));
        }

        // catches: the hand-back carrying a world direction across seconds in which the ghost
        // moved round the body (the view would tilt by the arc it flew).
        [Fact]
        public void HandBack_TheViewIsCarriedRelativeToTheGhostsHorizon()
        {
            Vector3 body = Vector3.zero;
            Vector3 pivotThen = new Vector3(0f, 0f, 700000f);
            Quaternion arc = AxisAngle(Vector3.up, 10f);                  // the ghost flew 10 deg of longitude
            Vector3 pivotNow = Rot(arc, pivotThen);
            Assert.True(FarWatchCameraCarry.TryHorizonBasis(pivotThen, body, Vector3.up, out var u0, out var n0, out var e0));
            Assert.True(FarWatchCameraCarry.TryHorizonBasis(pivotNow, body, Vector3.up, out var u1, out var n1, out var e1));
            Vector3 viewThen = (u0 * 0.5f + e0 * 0.8f + n0 * 0.3f).normalized;
            Vector3 h = FarWatchCameraCarry.ToHorizon(viewThen, u0, n0, e0);
            Vector3 viewNow = FarWatchCameraCarry.FromHorizon(h, u1, n1, e1);
            Near(viewNow, Rot(arc, viewThen));
            Near(FarWatchCameraCarry.ToHorizon(viewNow, u1, n1, e1), h);
        }

        [Fact]
        public void CarryAndCheckLines_ArePinnedAndInvariant()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(
                    "far watch camera carry: at=takeover stockMode=AUTO autoMode=ORBITAL frame=OBT_ABS watchMode=HorizonLocked "
                    + "beforePitchDeg=52.8 beforeHdgDeg=-42.9 afterPitchDeg=30.5 afterHdgDeg=10.0 distM=24.9 "
                    + "horizonPitchDeg=40.2 horizonHdgDeg=-120.5 applied=True",
                    FarWatchCameraCarry.FormatCarryLine("takeover", "AUTO", "ORBITAL", FarWatchCameraFrame.Absolute,
                        "HorizonLocked", 52.8f * Mathf.Deg2Rad, -42.9f * Mathf.Deg2Rad, 30.5f * Mathf.Deg2Rad,
                        10f * Mathf.Deg2Rad, 24.9f, 40.2f, -120.5f, true));
                Assert.Equal(
                    "far watch camera carry check: at=hand-back frames=3 horizonPitchDeg=40.2 horizonHdgDeg=-120.5 distM=24.9 deltaDeg=0.35",
                    FarWatchCameraCarry.FormatCheckLine("hand-back", 3, 40.2f, -120.5f, 24.9f, 0.35f));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }
    }

    /// <summary>Source gates for the carry wiring no headless cell can reach (the live TimeWarp / camera).</summary>
    public class FarWatchCarryWiringGateTests
    {
        private static string Ctl() => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.cs"));

        // catches: the capture moved after the 1x drop (it would read 1x and carry nothing).
        [Fact]
        public void TryStart_CapturesTheRateBeforeTheDrop()
        {
            string body = FarWatchSource.Body(Ctl(), "internal bool TryStart(");
            int cap = body.IndexOf("CaptureTakeoverWarp();", StringComparison.Ordinal);
            int drop = body.IndexOf("TimeWarp.SetRate(0, true);", StringComparison.Ordinal);
            Assert.True(cap >= 0 && drop > cap);
        }

        [Fact]
        public void BeginHandoverBack_CapturesTheRateAndViewBeforeTheDropAndTheWatchExit()
        {
            string body = FarWatchSource.Body(Ctl(), "private void BeginHandoverBack()");
            int cap = body.IndexOf("CaptureHandbackWarp();", StringComparison.Ordinal);
            int cam = body.IndexOf("CaptureHandbackCamera();", StringComparison.Ordinal);
            int drop = body.IndexOf("TimeWarp.SetRate(0, true);", StringComparison.Ordinal);
            int exit = body.IndexOf("host.ExitWatchMode(", StringComparison.Ordinal);
            Assert.True(cap >= 0 && cam >= 0 && drop > cap && drop > cam && exit > cam);
        }

        // catches: the takeover's rate restored before the drone holds focus (stock's limits
        // would read the ship and the far watch's any-rate rule would not apply yet).
        [Fact]
        public void TheTakeoverCarry_RunsOnTheTransitionToFollowing()
        {
            string body = FarWatchSource.Body(Ctl(), "private void UpdateHandoverOut()");
            int t = body.IndexOf("FarWatchTrigger.SwitchedToDrone", StringComparison.Ordinal);
            int c = body.IndexOf("ApplyTakeoverWarpCarry();", StringComparison.Ordinal);
            Assert.True(t >= 0 && c > t);
        }

        [Fact]
        public void TheHandBackCarry_TicksWhileIdle_AndAnAbortBeforeTheSwitchSchedulesOne()
        {
            string update = FarWatchSource.Body(Ctl(), "internal void Update()");
            Assert.Contains("TickHandbackWarpCarry();", update);
            string abort = FarWatchSource.Body(Ctl(), "private void ResolveAbort()");
            int s = abort.IndexOf("ScheduleAbortWarpCarry();", StringComparison.Ordinal);
            int clear = abort.IndexOf("ClearRefs();", StringComparison.Ordinal);
            Assert.True(s >= 0 && clear > s);
        }

        // catches: the takeover placement regressing to stock's SetCamCoordsFromPosition only.
        [Fact]
        public void TheTakeoverPlacement_WritesTheViewInTheDronesFrame()
        {
            string body = FarWatchSource.Body(Ctl(), "private void RestoreSwitchCamera()");
            Assert.Contains("PlaceSwitchCameraCarried(cam, pivot);", body);
            string carry = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string write = FarWatchSource.Body(carry, "private bool TryWriteCarriedView(");
            Assert.Contains("FlightGlobals.GetFoR(", write);
            Assert.Contains("SetFrameBlendDone(cam);", write);
            int blend = write.IndexOf("SetFrameBlendDone(cam);", StringComparison.Ordinal);
            int frame = write.IndexOf("FlightGlobals.GetFoR(", StringComparison.Ordinal);
            Assert.True(blend < frame);
        }

        // catches: the takeover view written only at the switch, while the drone still sits
        // beside the ship: its first follow write moves the frame to the ghost and turns the view
        // (V's owner watch 2026-11-29); the view must be read before that write and written after.
        [Fact]
        public void TheTakeoverView_IsWrittenAgainAfterTheDronesFirstFollowWrite()
        {
            string body = FarWatchSource.Body(Ctl(), "private void TickFollow()");
            int read = body.IndexOf("TryReadViewBeforeDroneJump(jump, out heldView)", StringComparison.Ordinal);
            int write = body.IndexOf("CameraDrone.WriteState(drone, body, world, vObt, recordingBody, attitude)", StringComparison.Ordinal);
            int first = body.IndexOf("drone first follow write at the ghost", StringComparison.Ordinal);
            int replace = body.IndexOf("ReplaceViewAfterDroneJump(holdView, heldView, dev);", StringComparison.Ordinal);
            Assert.True(read >= 0 && write > read && first > write && replace > first);
            string carry = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string place = FarWatchSource.Body(carry, "private void PlaceSwitchCameraCarried(");
            Assert.Contains("takeoverViewHoldPending = applied && followGhost && followJumpPending;", place);
            Assert.Contains("!takeoverViewHoldPending", place);
        }

        private static string Squash(string code) => System.Text.RegularExpressions.Regex.Replace(code, @"\s+", " ");

        private static string WarpCarrySrc()
            => FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.WarpCarry.cs"));

        // catches (the review blocker on 07abe4334): the hand-back carry's guards bypassed. The
        // settle check is all that keeps the rate off a landed ship before it unpacked and settled
        // (the bounce); the ship-focus and TIMEWARP lock reads feed the same decision. Each must be
        // the live read, the decision must run before the carry is cleared, and every step but Go
        // must return.
        [Fact]
        public void TheHandBackCarryTick_FeedsTheLiveGuardsToTheDecision_AndReturnsUntilGo()
        {
            string body = Squash(FarWatchSource.Body(WarpCarrySrc(), "private void TickHandbackWarpCarry()"));
            int decide = body.IndexOf("FarWatchWarpCarry.DecideHandbackStep(settleWatch.Armed, handbackWarpMoment, "
                + "Time.realtimeSinceStartup - handbackWarpScheduledRealTime, handbackWarpRefusal, "
                + "IsActiveVesselCore(handbackWarpShip), ReadTimeWarpLockedCore(), handbackWarpLockWaits, out refusal);",
                StringComparison.Ordinal);
            int gate = body.IndexOf("if (step != FarWatchHandbackWarpStep.Go) {", StringComparison.Ordinal);
            int ret = body.IndexOf("return; }", gate < 0 ? 0 : gate, StringComparison.Ordinal);
            int clear = body.IndexOf("ClearHandbackWarpCarry();", StringComparison.Ordinal);
            int plan = body.IndexOf("FarWatchWarpCarry.Plan(from, tw.current_rate_index, tw.warpRates, "
                + "tw.physicsWarpRates, ceiling, PhysicsWarpAllowedCore(), refusal);", StringComparison.Ordinal);
            Assert.True(decide >= 0, "the decision call with the live guards");
            Assert.True(gate > decide, "the non-Go branch after the decision");
            Assert.True(ret > gate && clear > ret, "the non-Go branch returns before the carry is cleared");
            Assert.True(plan > clear, "the plan reads the decision's refusal");
            Assert.Equal(1, CountOf(body, "ClearHandbackWarpCarry();"));
        }

        // catches: an aborted start's hold measured from a stale time, or the retry's adoption
        // logged at Info on every failed attempt.
        [Fact]
        public void TheAbortCarry_StampsItsHold_AndARetrysAdoptionIsRateLimited()
        {
            string src = WarpCarrySrc();
            string schedule = FarWatchSource.Body(src, "private void ScheduleAbortWarpCarry()");
            Assert.Contains("handbackWarpScheduledRealTime = Time.realtimeSinceStartup;", schedule);
            string capture = Squash(FarWatchSource.Body(src, "private void CaptureTakeoverWarp()"));
            Assert.Contains("if (handbackWarpMoment == FarWatchWarpCarryMoment.Abort) ParsekLog.VerboseRateLimited(WarpTag, "
                + "\"far-watch-warp-carry-retry-adopted\", line, 5.0); else ParsekLog.Info(WarpTag, line);", capture);
            string handback = FarWatchSource.Body(src, "private void CaptureHandbackWarp()");
            int from = handback.IndexOf("FarWatchWarpCarry.HandBackFrom(takeoverWarpPending, takeoverWarp,", StringComparison.Ordinal);
            int clear = handback.IndexOf("takeoverWarpPending = false;", StringComparison.Ordinal);
            Assert.True(from >= 0 && clear > from, "the takeover snapshot is read before its pending flag clears");
        }

        // catches: an idle watch's scene exit or test-runner reset leaving a waiting carry to run
        // in the next scene or the next test.
        [Fact]
        public void AnIdleSceneExitOrReset_DropsTheWaitingCarries()
        {
            string ctl = Squash(Ctl());
            string end = FarWatchSource.Body(Squash(Ctl()), "internal void RequestEnd(FarWatchEndReason reason)");
            int exit = end.IndexOf("if (reason == FarWatchEndReason.SceneExit) { OnSceneExit(); return; }", StringComparison.Ordinal);
            int idle = end.IndexOf("if (!IsRunning)", StringComparison.Ordinal);
            Assert.True(exit >= 0 && idle > exit, "a scene exit reaches OnSceneExit before the idle return");
            foreach (string sig in new[] { "internal void OnSceneExit()", "internal bool EndForTestRunnerReset(string reason)" })
            {
                string body = FarWatchSource.Body(ctl, sig);
                int idleBranch = body.IndexOf("if (!IsRunning) {", StringComparison.Ordinal);
                int drop = body.IndexOf("DropWarpCarries(", StringComparison.Ordinal);
                int cam = body.IndexOf("DropCameraCarry(", StringComparison.Ordinal);
                int firstReturn = body.IndexOf("return", StringComparison.Ordinal);
                Assert.True(idleBranch >= 0 && drop > idleBranch && cam > idleBranch && firstReturn > drop && firstReturn > cam, sig);
            }
        }

        // catches (FW-2 PARSEK-FAIL 2026-11-29_2349, deltaDeg=88.29): the hand-back carried the
        // far watch's Free mode with no override but not its automatic-mode hold after the chain
        // transfer; the resumed near watch's fresh entry had cleared the hold, so its first frame
        // auto-switched to HorizonLocked at 52 km and restored the fresh entry's 12/0/50 framing
        // over the carried view. The hold is read before the watch exits and set with the mode.
        [Fact]
        public void TheHandBackCarry_CarriesTheAutoModeHold_WithTheMode()
        {
            string carry = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs")));
            string capture = FarWatchSource.Body(carry, "private void CaptureHandbackCamera()");
            Assert.Contains("handbackWatchAutoModeHeld = host.WatchCameraAutoModeHeldForFarWatch;", capture);
            string apply = FarWatchSource.Body(carry, "private void ApplyHandbackCameraToResumedWatch(int idx, Vessel shipNow)");
            int mode = apply.IndexOf("host.ApplyCarriedWatchCameraModeForFarWatch(handbackWatchMode, handbackWatchModeOverride, "
                + "handbackWatchAutoModeHeld);", StringComparison.Ordinal);
            int write = apply.IndexOf("TryWriteCarriedView(", StringComparison.Ordinal);
            Assert.True(mode >= 0 && write > mode, "the mode and its hold are set before the view is written");

            string wmc = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs")));
            Assert.Contains("internal bool SuppressAutoModeForFarWatch => suppressAutoModeAfterChainTransfer;", wmc);
            string body = FarWatchSource.Body(wmc, "internal void ApplyCarriedWatchCameraModeForFarWatch(WatchCameraMode mode, bool userOverride, bool suppressAutoMode)");
            Assert.Contains("userModeOverride = userOverride; suppressAutoModeAfterChainTransfer = suppressAutoMode;", body);

            string pf = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs")));
            Assert.Contains("internal bool WatchCameraAutoModeHeldForFarWatch => watchMode.SuppressAutoModeForFarWatch;", pf);
            Assert.Contains("=> watchMode.ApplyCarriedWatchCameraModeForFarWatch(mode, userOverride, suppressAutoMode);", pf);
        }

        // The hold the carry sets keeps the per-frame altitude choice off, as it did in the far watch.
        [Theory]
        [InlineData(false, false, true)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        public void TheCarriedHold_KeepsTheAltitudeChoiceOff(bool userOverride, bool held, bool runs)
        {
            Assert.Equal(runs, WatchModeController.ShouldRunAutomaticWatchCameraModeSelection(userOverride, held));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            for (int k = text.IndexOf(needle, StringComparison.Ordinal); k >= 0; k = text.IndexOf(needle, k + 1, StringComparison.Ordinal))
                n++;
            return n;
        }
    }
}
