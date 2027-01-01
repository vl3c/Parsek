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
                FarWatchWarpCarry.RefusalSwitchPending);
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

        // catches: a refusal on an end that is not a switch elsewhere (the pending step would log
        // a refused carry instead of reaching the watch-end 1x), or a switch elsewhere that loses
        // its refusal (the rate would be carried onto the switch's vessel).
        [Theory]
        [InlineData(FarWatchEndReason.PlayerStop, false, null)]
        [InlineData(FarWatchEndReason.WatchExit, false, null)]
        [InlineData(FarWatchEndReason.GhostNearShip, false, null)]
        [InlineData(FarWatchEndReason.ReturnPoint, false, null)]
        [InlineData(FarWatchEndReason.DroneLost, false, null)]
        [InlineData(FarWatchEndReason.SwitchRequested, false, null)]
        [InlineData(FarWatchEndReason.SwitchRequested, true, FarWatchWarpCarry.RefusalSwitchPending)]
        [InlineData(FarWatchEndReason.EndSpawnSwitch, false, null)]   // owner ruling 2026-12-01 11:25Z: 1x
        public void HandBack_OnlyASwitchElsewhereHandsARefusal(object reasonBoxed, bool toOther, string want)
        {
            var reason = (FarWatchEndReason)reasonBoxed;
            Assert.Equal(want, FarWatchWarpCarry.HandBackRefusal(reason, toOther));
            Assert.Equal(want != null, WatchEndWarp.HandBackAction(reason, toOther) == WatchEndWarpAction.Leave);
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
                    FarWatchWarpCarry.RefusalSwitchPending);
                Assert.Equal(
                    "far watch warp carry: from=1 physics to=0 rails at=hand-back reason=refused limitedBy=none refusal=switch-pending fromRate=2 toRate=1",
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
                Step(false, FarWatchWarpCarryMoment.HandBack, 0, FarWatchWarpCarry.RefusalEndSpawn, false, true, 0, out r));
            Assert.Equal(FarWatchWarpCarry.RefusalEndSpawn, r);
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

        // catches: a takeover within a second of closing the map keeping the way stock parks the
        // camera with the map open (58 km in lane LP-17) as the watch's zoom.
        [Fact]
        public void SettledOffset_ACameraStillComingInFromTheMap_CountsAtItsSetDistance()
        {
            Vector3 line = new Vector3(0.6f, 0f, -0.8f);
            Vector3 settled = FarWatchCameraCarry.SettledOffset(line * 58015.2f, 30f);
            Close(30f, settled.magnitude, 3);
            Assert.True(FarWatchCameraCarry.AngleBetweenDeg(line, settled) < 0.05f);
        }

        // catches: a camera at or inside its set distance (a zoom out under way) moved by the read.
        [Theory]
        [InlineData(30f, 30f)]
        [InlineData(12f, 30f)]
        [InlineData(58015.2f, 0f)]
        [InlineData(58015.2f, float.NaN)]
        public void SettledOffset_OtherwiseKeepsTheOffset(float offsetM, float setDistance)
        {
            Vector3 offset = new Vector3(0f, 0f, -offsetM);
            Assert.Equal(offset, FarWatchCameraCarry.SettledOffset(offset, setDistance));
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

        // catches: V's Steam rewatch 2026-12-13 ("Minmus 9 - CL"): stock's AUTO mode re-read the
        // drone's orbit, so the view swung between the surface-north and world-axes frames at
        // segment cuts; and V's second test: in the star-fixed frame the ground turned under a
        // still camera, so the angles he set "kept changing randomly"; and V's third test: "for
        // horizon the horizon is horizontal, for free the horizon is vertical". The held frame is
        // the ghost's horizon in HorizonLocked and the star-fixed frame in Free, whatever stock picks.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void HeldAutoMode_IsThePlanetFrameInHorizon_AndTheStarFrameInFree(bool horizon)
        {
            var mode = horizon ? WatchCameraMode.HorizonLocked : WatchCameraMode.Free;
            Assert.True(FarWatchCameraCarry.TryResolveHeldAutoMode(true, true, true, mode, false, out var held));
            Assert.Equal(horizon ? FlightCamera.Modes.FREE : FlightCamera.Modes.ORBITAL, held);
            Assert.Equal(horizon ? FarWatchCameraFrame.SurfaceNorth : FarWatchCameraFrame.Absolute,
                FarWatchCameraCarry.ResolveFrame(FlightCamera.Modes.AUTO, held));
            // Near the ground both modes hold the horizon frame, as stock refuses ORBITAL there.
            Assert.True(FarWatchCameraCarry.TryResolveHeldAutoMode(true, true, true, mode, true, out held));
            Assert.Equal(FlightCamera.Modes.FREE, held);
        }

        // catches: Free showing a landing or the pad sideways in the star-fixed frame (Fable
        // review 2026-12-13: stock refuses ORBITAL below 2 km radar altitude), and a flip at
        // every metre around the line.
        [Theory]
        [InlineData(1999.0, false, true)]
        [InlineData(2001.0, false, false)]
        [InlineData(2400.0, true, true)]
        [InlineData(2501.0, true, false)]
        [InlineData(double.NaN, true, true)]
        [InlineData(double.NaN, false, false)]
        public void FreeNearGround_FollowsStocksTwoKilometreLine_WithHysteresis(double radarAlt, bool was, bool expected)
        {
            Assert.Equal(expected, FarWatchCameraCarry.IsNearGroundForFree(radarAlt, was));
        }

        // catches: the hold leaking onto the ship (near watch, hand-back), onto a far watch with
        // no ghost watched, or outside a far watch, where stock's own pick must stand.
        [Theory]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(false, false, false)]
        public void HeldAutoMode_LeavesStockOutsideAWatchedFarWatchDrone(bool running, bool watching, bool isDrone)
        {
            Assert.False(FarWatchCameraCarry.TryResolveHeldAutoMode(running, watching, isDrone, WatchCameraMode.Free, false, out _));
            Assert.False(FarWatchCameraCarry.TryResolveHeldAutoMode(running, watching, isDrone, WatchCameraMode.HorizonLocked, true, out _));
        }

        // catches: the patch or the controller hook dropping a guard or the stock fallback.
        [Fact]
        public void FramePatch_PostfixesStockAutoMode_ThroughTheDroneGuardedHook()
        {
            string patch = FarWatchSource.Strip(FarWatchSource.Read("Patches", "FarWatchCameraFramePatch.cs"));
            Assert.Contains("nameof(FlightCamera.GetAutoModeForVessel)", patch);
            string post = FarWatchSource.Body(patch, "static void Postfix(Vessel v, ref FlightCamera.Modes __result)");
            Assert.Contains("ParsekGameModeGate.CheckInert(", post);
            Assert.Contains("CameraDroneIdentity.Exists", post);
            Assert.Contains("__result = fw.ResolveDroneAutoMode(v, __result);", post);
            Assert.Contains("catch (Exception", post);

            string ctl = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string hook = FarWatchSource.Body(ctl, "internal FlightCamera.Modes ResolveDroneAutoMode(");
            Assert.Contains("droneFrameHoldStartFrame = stockMode;", hook);
            Assert.Contains("holdStartCarryPending = stockMode != startHeld;", hook);
            Assert.Contains("FarWatchCameraCarry.TryResolveHeldAutoMode(running, watching, isDrone, watchMode, freeNearGround, out held)", hook);
            Assert.Contains("FarWatchCameraCarry.IsNearGroundForFree(heightM, freeNearGround)", hook);
            Assert.DoesNotContain("radarAltitude", hook);
            Assert.Contains("FarWatchCameraCarry.HeightForFree(drone.radarAltitude, ghost.lastInterpolatedAltitude, maxTerrain)",
                FarWatchSource.Body(ctl, "private double ReadHeightForFree("));
            Assert.Contains("holdStartCarryPending = true;", hook);
            Assert.Contains("if (!isDrone)\n                return stockMode;", hook.Replace("\r\n", "\n"));
            Assert.Contains("return stockMode;", hook);
        }

        // catches: the star-fixed frame dropped and taken again every frame on the way out of
        // Kerbin's SOI (V's Steam rewatch 2026-12-15: the drone's radar altitude read -244564,
        // 119770, -19994, ... m at 20,000x and up, and the view jumped with each flip).
        [Theory]
        [InlineData(-244564.0, 80000000.0, 6768.0, false)]
        [InlineData(119770.0, 80000000.0, 6768.0, false)]
        [InlineData(1500.0, 1500.0, 6768.0, true)]
        [InlineData(1500.0, 7500.0, 6768.0, true)]
        [InlineData(1500.0, 9300.0, 6768.0, false)]
        [InlineData(1500.0, 0.0, 0.0, true)]
        [InlineData(1500.0, double.NaN, 6768.0, true)]
        public void FreeNearGround_AHighGhostIsNeverNearTheGround_WhateverTheRadarReads(
            double radar, double ghostAlt, double maxTerrain, bool near)
        {
            double h = FarWatchCameraCarry.HeightForFree(radar, ghostAlt, maxTerrain);
            Assert.Equal(near, FarWatchCameraCarry.IsNearGroundForFree(h, false));
            Assert.Equal(near, FarWatchCameraCarry.IsNearGroundForFree(h, true));
        }

        // catches: a mode ease cut short part way, so the camera stayed between two views (V's
        // Steam rewatch 2026-12-15: at a segment handoff the Horizon view stopped at -17 deg, and
        // a click on the F jump's window ended an ease). The next segment goes on with the ease;
        // only a turn of the camera ends it.
        [Fact]
        public void ModeEase_GoesOnOverASegmentHandoff_AndOnlyAPlayersTurnEndsIt()
        {
            foreach (string[] site in new[]
            {
                new[] { "FarWatchController.CameraCarry.cs", "private void TickModeEase()", "modeEaseTarget" },
                new[] { "WatchModeController.CameraFrame.cs", "private void TickNearModeEase()", "nearModeEaseTarget" },
            })
            {
                string tick = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", site[0])), site[1]);
                Assert.Contains("stop = cam.Target != " + site[2] + " ? \"retarget\" : \"moved\";", tick);
                Assert.Contains(site[2] + " = cam.Target;", tick);
                Assert.Contains("WatchCameraInput.IsPlayerTurning()", tick);
                Assert.DoesNotContain("IsPlayerTurningOrZooming", tick);
            }
            // The transfer's exit and re-target both end a near ease, so it is taken out before the
            // exit and put back after the re-target, before the mode's view is remembered.
            string transfer = FarWatchSource.Body(
                FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs")),
                "internal bool TransferWatchToNextSegment(");
            int last = -1;
            foreach (string step in new[]
            {
                "= TakeModeEaseForTransfer();", "ExitWatchMode(skipCameraRestore: true);",
                "TryApplySwitchedWatchCameraState(", "ResumeModeEaseAfterTransfer(easeCarry);",
                "RememberCurrentWatchCameraState();",
            })
            {
                int at = transfer.IndexOf(step, System.StringComparison.Ordinal);
                Assert.True(at > last, step);
                last = at;
            }
            string input = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchCameraInput.cs"));
            string turning = FarWatchSource.Body(input, "internal static bool IsPlayerTurning()");
            Assert.DoesNotContain("GetMouseButton(0)", turning);
            Assert.DoesNotContain("ScrollWheel", turning);
            Assert.Contains("CameraMouseLook.MouseLocked", turning);
        }

        // catches: the zoom lost at a map exit (stock sets its 30 m start distance).
        [Theory]
        [InlineData(30.0, 47.6f, true)]
        [InlineData(30.0, 30.0f, false)]
        [InlineData(double.NaN, 47.6f, true)]
        [InlineData(30.0, 0f, false)]
        [InlineData(30.0, float.NaN, false)]
        public void MapExit_RestoresTheZoomFromBeforeTheMap(double stock, float before, bool expected)
        {
            Assert.Equal(expected, WatchModeController.ShouldRestoreZoomAfterMap(stock, before));
            string track = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs")),
                "private void TrackWatchMapViewCamera()");
            Assert.Contains("RestoreZoomAfterMap(cam, live,", track);
            Assert.True(track.IndexOf("RestoreZoomAfterMap(cam, live,", System.StringComparison.Ordinal)
                < track.IndexOf("lastFlightViewCameraState = state;", System.StringComparison.Ordinal));
        }

        // catches: the near watch showing one frame for both modes (V 2026-12-13: "all this
        // applies to regular watch mode also"): the player's ship's frame is held only while a
        // near watch watches a ghost from it, never in a far watch or for another vessel.
        [Theory]
        [InlineData(true, false, true, true)]
        [InlineData(false, false, true, false)]
        [InlineData(true, true, true, false)]
        [InlineData(true, false, false, false)]
        public void NearWatch_HoldsTheShipFrame_OnlyWhileItWatchesAGhost(bool watching, bool far, bool active, bool expected)
        {
            Assert.Equal(expected, WatchModeController.NearWatchHoldsFrame(watching, far, active));
        }

        // catches: the near watch's hold not wired into the patch, the mode changes or the
        // per-frame carry, or reading another rule than the far watch's.
        [Fact]
        public void NearWatchFrame_IsWiredToThePatch_TheModeChanges_AndTheCarry()
        {
            string patch = FarWatchSource.Strip(FarWatchSource.Read("Patches", "FarWatchCameraFramePatch.cs"));
            string post = FarWatchSource.Body(patch, "static void Postfix(Vessel v, ref FlightCamera.Modes __result)");
            Assert.Contains("__result = flight.ResolveNearWatchAutoMode(v, __result);", post);

            string frame = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.CameraFrame.cs"));
            string resolve = FarWatchSource.Body(frame, "internal FlightCamera.Modes ResolveNearWatchAutoMode(");
            Assert.Contains("NearWatchHoldsFrame(IsWatchingGhost, farRunning, v != null && v.isActiveVessel)", resolve);
            Assert.Contains("FarWatchCameraCarry.IsNearGroundForFree(", resolve);
            Assert.Contains("nearFrameCarryPending = true;", resolve);
            Assert.Contains("FarWatchCameraCarry.TryResolveHeldAutoMode(true, true, true, currentCameraMode, nearFreeNearGround, out held);", frame);

            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            Assert.Contains("PlaceNearWatchViewAfterModeChange(remembered, hasViewOffset, viewOffset, previousMode, byPlayer ? \"toggle\" : \"orbit\", carryView, cut);", watch);
            Assert.Contains("UpdateHorizonProxy(state);\n            TickNearWatchFrameCarry();\n            TickNearModeEase();", watch.Replace("\r\n", "\n"));
        }

        // catches: the held far watch's camera turning by itself between set points (V's Steam
        // rewatch 2026-12-14: the HorizonLocked heading followed the ghost's direction of travel
        // and stepped about once a second during the ascent). Nothing in the camera tick writes
        // the heading; the still check runs after the view sample and every Parsek write is a
        // set point.
        [Fact]
        public void HeldCamera_HasNoHeadingFollow_AndEveryWriteIsASetPoint()
        {
            string ctl = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            Assert.DoesNotContain("TickTravelHeading", ctl);
            Assert.DoesNotContain("travelBearing", ctl);
            string sample = FarWatchSource.Body(ctl, "internal void SampleCameraCarry()");
            Assert.Contains("SampleCameraView();", sample);
            Assert.True(sample.IndexOf("SampleCameraView();", System.StringComparison.Ordinal)
                < sample.IndexOf("TickStillCheck();", System.StringComparison.Ordinal));
            string apply = FarWatchSource.Body(ctl, "internal bool ApplyWatchCameraModeToggle(");
            Assert.Contains("toggleViewLockedHdg = fromHdg;", apply);
            // The toggle's write, eased or not, is a set point; so is every frame of its ease.
            Assert.Contains("cam.camHdg = toHdg;\n            }\n            MarkCameraSetPoint();", apply.Replace("\r\n", "\n"));
            string ease = FarWatchSource.Body(ctl, "private void TickModeEase()");
            Assert.Contains("cam.camHdg = h;\n            MarkCameraSetPoint();", ease.Replace("\r\n", "\n"));
            string write = FarWatchSource.Body(ctl, "private bool TryWriteCarriedView(");
            Assert.Contains("MarkCameraSetPoint();", write);
            string still = FarWatchSource.Body(ctl, "private void TickStillCheck()");
            Assert.Contains("FarWatchCameraCarry.IsStillCheckSetPoint(stillRefValid, soiSwingActive,", still);
            Assert.Contains("holdStartCarryPending, modeEase.Active, frame - playerCameraInputFrame <= 1, frame, cameraSetPointFrame,", still);
            Assert.Contains("cam.Target != stillRefTarget || mode != stillRefMode", still);
            string sample2 = FarWatchSource.Body(ctl, "internal void SampleCameraCarry()");
            Assert.Contains("TickModeEase();", sample2);
            Assert.True(sample2.IndexOf("TickModeEase();", System.StringComparison.Ordinal)
                < sample2.IndexOf("TickStillCheck();", System.StringComparison.Ordinal));
        }

        [Theory]
        [InlineData(0f, 0f, false)]
        [InlineData(0.9f, -0.9f, false)]
        [InlineData(-1.1f, 0f, true)]
        [InlineData(8f, 0.5f, false)]
        [InlineData(0f, -5.5f, true)]
        [InlineData(float.NaN, 3f, false)]
        public void StillDrift_IsMoreThanOneDegree(float dPitch, float dHdg, bool want)
        {
            Assert.Equal(want, FarWatchCameraCarry.IsStillDrift(dPitch, dHdg));
        }

        // catches: V not bringing back the angles the player set in the other mode.
        [Fact]
        public void ToggleView_RestoresTheRememberedAnglesOfThatMode()
        {
            FarWatchCameraCarry.ToggleTargetAngles(true, 0.4f, -2.1f, 1.0f, out float p, out float h);
            Close(0.4f, p, 5);
            Close(-2.1f, h, 5);
        }

        // catches: the first V in a mode pointing the view somewhere unrelated: it keeps the
        // bearing and looks down past the ghost at the body below.
        [Theory]
        [InlineData(false, 0.4f, 1.0f)]
        [InlineData(true, float.NaN, 1.0f)]
        [InlineData(false, 0f, float.NaN)]
        public void ToggleView_WithNoRememberedView_KeepsTheBearing_AndLooksDownAtTheBody(bool remembered, float remPitch, float curHdg)
        {
            FarWatchCameraCarry.ToggleTargetAngles(remembered, remPitch, 0.2f, curHdg, out float p, out float h);
            Close(FarWatchCameraCarry.ToggleDefaultElevationDeg, p * 180f / (float)System.Math.PI, 3);
            Close(float.IsNaN(curHdg) ? 0f : curHdg, h, 5);
        }

        [Fact]
        public void ToggleView_IsAppliedAfterTheNearRestore_InTheFarWatch()
        {
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string press = FarWatchSource.Body(watch, "internal void ToggleCameraMode()");
            Assert.Contains("ChangeWatchCameraMode(state, nextMode, byPlayer: true);", press);
            string toggle = FarWatchSource.Body(watch, "private void ChangeWatchCameraMode(");
            int restore = toggle.IndexOf("TryRestoreRememberedWatchCameraState(", System.StringComparison.Ordinal);
            int far = toggle.IndexOf("host.ApplyFarWatchCameraModeToggle(previousMode, nextMode, carryView, cut);", System.StringComparison.Ordinal);
            Assert.True(restore >= 0);
            Assert.True(far > restore);
            string flight = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs"));
            string hop = FarWatchSource.Body(flight, "internal void ApplyFarWatchCameraModeToggle(");
            Assert.Contains("!farWatch.IsRunning", hop);
            Assert.Contains("farWatch.ApplyWatchCameraModeToggle(previousMode, nextMode, carryView, cut);", hop);

            string ctl = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string apply = FarWatchSource.Body(ctl, "internal bool ApplyWatchCameraModeToggle(");
            Assert.Contains("!droneFrameHoldActive", apply);
            Assert.Contains("CameraDrone.Is(active)", apply);
            Assert.Contains("toFrame == FarWatchCameraFrame.Unsupported", apply);
            // No view kept for the new mode: the view on screen read in its frame, no jump.
            Assert.Contains("soiLastOffsetValid ? soiLastOffset", apply);
            Assert.Contains("FarWatchCameraCarry.TryDecomposeOffset(", apply);
            Assert.Contains("toPitch = onScreenPitch;", apply);
            // The camera already carries the near watch's restore: the angles left are the last
            // LateUpdate's, and the zoom is the player's.
            Assert.Contains("bool sampled = viewSampleValid && viewSampleMode == from;", apply);
            Assert.Contains("float fromPitch = sampled ? viewSamplePitch : cam.camPitch;", apply);
            Assert.Contains("cam.SetDistance(dist);", apply);
            Assert.Contains("SetFrameBlendDone(cam);", apply);
            Assert.DoesNotContain("TryReadCameraHorizon", apply);

            string sample = FarWatchSource.Body(ctl, "private void SampleCameraView()");
            Assert.Contains("viewSampleMode = host.WatchCameraModeForFarWatch;", sample);
            Assert.Contains("viewSampleDist = cam.Distance;", sample);
            string reset = FarWatchSource.Body(ctl, "private void ResetCameraFrameHoldState()");
            Assert.Contains("viewSampleValid = false;", reset);
            Assert.Contains("holdStartCarryPending = false;", reset);
        }

        [Theory]
        [InlineData(0f, false)]
        [InlineData(0.01f, false)]
        [InlineData(0.05f, true)]
        [InlineData(90f, true)]
        [InlineData(float.NaN, false)]
        public void ReapplyCameraPivotKept_LogsOnlyARealTurn(float turnedDeg, bool expected)
        {
            Assert.Equal(expected, ParsekFlightPlaybackHost.ShouldLogCameraPivotKept(turnedDeg));
        }

        [Fact]
        public void GhostReapply_KeepsTheCameraPivotsWorldRotation()
        {
            string host = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlightPlaybackHost.cs"));
            string apply = FarWatchSource.Body(host, "private void ApplyGhostReapplyTransform(").Replace("\r\n", "\n");
            int read = apply.IndexOf("Transform cameraPivot = ReadCameraPivotUnder(entry.ghost.transform);", System.StringComparison.Ordinal);
            int keep = apply.IndexOf("Quaternion cameraPivotRotation = cameraPivot != null ? cameraPivot.rotation", System.StringComparison.Ordinal);
            int write = apply.IndexOf("entry.ghost.transform.rotation =", System.StringComparison.Ordinal);
            int restore = apply.IndexOf("cameraPivot.rotation = cameraPivotRotation;", System.StringComparison.Ordinal);
            Assert.True(read >= 0 && keep > read && write > keep && restore > write);

            string under = FarWatchSource.Body(host, "private static Transform ReadCameraPivotUnder(");
            Assert.Contains("pivot.IsChildOf(ghostRoot)", under);
        }

        [Fact]
        public void SoiTurn_EndsOnTheBearingRaisedAboveTheNewHorizon()
        {
            Vector3 from = new Vector3(0f, 0.2f, -1f);
            Vector3 to = FarWatchCameraCarry.RaiseToElevation(from, FarWatchCameraCarry.SoiSwingElevationDeg);
            FarWatchCameraCarry.HorizonAngles(to, out float p, out float hdg);
            Close(FarWatchCameraCarry.SoiSwingElevationDeg, p, 3);
            Close(180f, System.Math.Abs(hdg), 3);

            FarWatchCameraCarry.HorizonAngles(FarWatchCameraCarry.SoiSwingDir(from, to, 0f), out float p0, out _);
            FarWatchCameraCarry.HorizonAngles(from, out float pf, out _);
            Close(pf, p0, 3);
            Near(FarWatchCameraCarry.SoiSwingDir(from, to, 1f), to);
            Near(FarWatchCameraCarry.SoiSwingDir(from, to, 5f), to);
            Near(FarWatchCameraCarry.SoiSwingDir(from, to, float.NaN), FarWatchCameraCarry.SoiSwingDir(from, to, 0f));
        }

        [Fact]
        public void SoiTurn_RisesSteadily_AndStaysUnit()
        {
            Vector3 from = new Vector3(1f, -0.3f, 0f);
            Vector3 to = FarWatchCameraCarry.RaiseToElevation(from, FarWatchCameraCarry.SoiSwingElevationDeg);
            float last = -90f;
            for (int i = 0; i <= 20; i++)
            {
                Vector3 h = FarWatchCameraCarry.SoiSwingDir(from, to, i / 20f);
                Close(1f, h.magnitude, 4);
                FarWatchCameraCarry.HorizonAngles(h, out float p, out _);
                Assert.True(p >= last - 1e-3f);
                last = p;
            }
        }

        [Fact]
        public void SlerpUnit_OppositeAndEqualDirections_StayFinite()
        {
            Vector3 a = new Vector3(0f, 1f, 0f);
            Near(FarWatchCameraCarry.SlerpUnit(a, a, 0.5f), a);
            Vector3 m = FarWatchCameraCarry.SlerpUnit(a, new Vector3(0f, -1f, 0f), 0.5f);
            Assert.False(float.IsNaN(m.x) || float.IsNaN(m.y) || float.IsNaN(m.z));
        }

        [Fact]
        public void SoiTurn_IsTickedAfterTheWatchCamera_AndOnlyInAHeldFarWatch()
        {
            string ctl = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs"));
            string sample = FarWatchSource.Body(ctl, "internal void SampleCameraCarry()");
            Assert.StartsWith("{", sample);
            int carry = sample.IndexOf("TickHoldStartCarry();", System.StringComparison.Ordinal);
            int swing = sample.IndexOf("TickSoiCameraSwing();", System.StringComparison.Ordinal);
            int seen = sample.IndexOf("SampleCameraView();", System.StringComparison.Ordinal);
            Assert.True(carry >= 0 && swing > carry && seen > swing);
            string tick = FarWatchSource.Body(ctl, "private void TickSoiCameraSwing()");
            Assert.Contains("if (!IsRunning || !droneFrameHoldActive || !host.IsWatchingGhost)", tick);
            // The body the ghost is played back in, as the horizon on screen: a looped ghost's position
            // lies in the next body's sphere before its recording enters it (FW-40 2026-12-25_1459).
            Assert.Contains("CelestialBody body = host.WatchedGhostBodyForFarWatch", tick);
            Assert.DoesNotContain("getMainBody", tick);
            Assert.DoesNotContain("TryHorizonAt(pivot.position, out", tick);
            string watch = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "WatchModeController.cs"));
            string shown = FarWatchSource.Body(watch, "private void UpdateHorizonProxy(GhostPlaybackState state)");
            string read = FarWatchSource.Body(watch, "internal CelestialBody WatchedGhostBodyForFarWatch");
            Assert.Contains("CelestialBody body = ResolveBody(state);", shown);
            Assert.Contains("ResolveBody(state)", read);
            Assert.Contains("IsWatchBodyReadingCurrent(", read);
            Assert.Contains("FarWatchCameraCarry.SoiSwingDir(soiSwingFrom, soiSwingTo, t)", tick);
            // The turn starts from the view of the frame before the change, not this frame's.
            Assert.Contains("FarWatchCameraCarry.ToHorizon(soiLastOffset / dist, up, north, east)", tick);
            string hold = FarWatchSource.Body(ctl, "private void TickHoldStartCarry()");
            Assert.Contains("CameraDrone.Is(active)", hold);
            Assert.Contains("TryWriteCarriedView(cam, active, offset,", hold);
            Assert.Contains("CameraDrone.Is(active)", tick);
            string toggle = FarWatchSource.Body(ctl, "internal bool ApplyWatchCameraModeToggle(");
            Assert.Contains("soiSwingActive = false;", toggle);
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
            Assert.Contains("host.ReadWatchCameraFrame(", write);
            Assert.Contains("SetFrameBlendDone(cam);", write);
            int blend = write.IndexOf("SetFrameBlendDone(cam);", StringComparison.Ordinal);
            int frame = write.IndexOf("host.ReadWatchCameraFrame(", StringComparison.Ordinal);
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
                + "handbackWarpAnyFocus || IsActiveVesselCore(handbackWarpShip), ReadTimeWarpLockedCore(), handbackWarpLockWaits, out refusal);",
                StringComparison.Ordinal);
            int gate = body.IndexOf("if (step != FarWatchHandbackWarpStep.Go) {", StringComparison.Ordinal);
            int ret = body.IndexOf("return; }", gate < 0 ? 0 : gate, StringComparison.Ordinal);
            int resolve = body.IndexOf("WatchEndWarp.ResolveAtGo(handbackWarpAction, host.IsWatchingGhost, refusal, out leftBecause);",
                StringComparison.Ordinal);
            int clear = body.IndexOf("ClearHandbackWarpCarry();", StringComparison.Ordinal);
            int reset = body.IndexOf("if (action == WatchEndWarpAction.ResetTo1x) { ApplyWatchEndReset(from, at, endWhy, lockWaits); return; }",
                StringComparison.Ordinal);
            int plan = body.IndexOf("FarWatchWarpCarry.Plan(from, tw.current_rate_index, tw.warpRates, "
                + "tw.physicsWarpRates, ceiling, PhysicsWarpAllowedCore(), refusal);", StringComparison.Ordinal);
            Assert.True(decide >= 0, "the decision call with the live guards");
            Assert.True(gate > decide, "the non-Go branch after the decision");
            Assert.True(ret > gate && resolve > ret, "the non-Go branch returns before the watch-end action is read");
            Assert.True(clear > resolve, "the action is read before the pending step is cleared");
            Assert.True(reset > clear, "the watch-end 1x runs after the decision, before the carry plan");
            Assert.True(plan > reset, "the plan reads the decision's refusal");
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
            Assert.Contains("userModeOverride = userOverride; suppressAutoModeAfterChainTransfer = suppressAutoMode; watchOrbitFirstReadingKeepsMode = true;", body);

            string pf = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs")));
            Assert.Contains("internal bool WatchCameraAutoModeHeldForFarWatch => watchMode.SuppressAutoModeForFarWatch;", pf);
            Assert.Contains("=> watchMode.ApplyCarriedWatchCameraModeForFarWatch(mode, userOverride, suppressAutoMode);", pf);
        }

        // catches (EVA-30 PARSEK-FAIL 2026-12-29_0828): the hand-back ended the watch, which drops the
        // view chosen with V, and the near watch that resumed showed the normal view.
        [Fact]
        public void TheViewChosenWithV_GoesOnInTheWatchThatStartsAgain()
        {
            string carry = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.CameraCarry.cs")));
            string capture = FarWatchSource.Body(carry, "private void CaptureHandbackCamera()");
            int clear = capture.IndexOf("carriedMountedCamera = null;", StringComparison.Ordinal);
            int read = capture.IndexOf("if (endReason == FarWatchEndReason.GhostNearShip) carriedMountedCamera = "
                + "host.ReadMountedCameraForFarWatch(out carriedMountedFov);", StringComparison.Ordinal);
            int camera = capture.IndexOf("FlightCamera.fetch", StringComparison.Ordinal);
            Assert.True(clear >= 0 && read > clear && camera > read, "read before any return that is about the camera's pose");
            Assert.Contains("carriedMountedCamera = null;", FarWatchSource.Body(carry, "private void DropCameraCarry(string why)"));

            string ctl = Squash(Ctl());
            string back = FarWatchSource.Body(ctl, "private void BeginHandoverBack()");
            Assert.True(back.IndexOf("CaptureHandbackCamera();", StringComparison.Ordinal)
                < back.IndexOf("host.ExitWatchMode(", StringComparison.Ordinal), "read before the watch exits");
            string post = FarWatchSource.Body(Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Warp.cs"))),
                "private void RunPostTeardown()");
            int enter = post.IndexOf("host.EnterNearWatch(idx);", StringComparison.Ordinal);
            int mode = post.IndexOf("ApplyHandbackCameraToResumedWatch(idx, postTeardownShip);", StringComparison.Ordinal);
            int resume = post.IndexOf("ResumeCarriedMountedCamera(idx);", StringComparison.Ordinal);
            Assert.True(enter >= 0 && mode > enter && resume > mode, "the watch mode, then the view over it");

            string gaps = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "FarWatchController.Gaps.cs")));
            int copy = gaps.IndexOf("carriedMountedCamera = host.ReadMountedCameraForFarWatch(out carriedMountedFov); "
                + "if (host.IsWatchingGhost) host.ExitWatchMode(skipCameraRestore: true);", StringComparison.Ordinal);
            Assert.True(copy >= 0, "the mission's next copy keeps the view too");
            string entry = FarWatchSource.Body(ctl, "private void UpdateFollowingEntry()");
            Assert.True(entry.IndexOf("ResumeCarriedMountedCamera(idx);", StringComparison.Ordinal)
                > entry.IndexOf("host.EnterWatchModeForFarWatch(idx);", StringComparison.Ordinal));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            for (int k = text.IndexOf(needle, StringComparison.Ordinal); k >= 0; k = text.IndexOf(needle, k + 1, StringComparison.Ordinal))
                n++;
            return n;
        }
    }

    /// <summary>
    /// The watch-end warp rule (owner ruling 2026-12-01, V: "at the end of the watch, when the
    /// camera goes back to the original vessel anchor, exit time warp (go to 1x) no matter what
    /// the warp speed was during the ghost watch"). Every end path that returns the camera to the
    /// player's ship resets to 1x; a watch that goes on keeps its rate; a switch elsewhere is left.
    /// </summary>
    public class WatchEndWarpTests
    {
        private static readonly float[] StockRails = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        private static readonly float[] StockPhysics = { 1f, 2f, 3f, 4f };

        // ---- near watch exits

        // catches: a near watch that ends on the ship keeping the warp it had (the ruling's case).
        [Theory]
        [InlineData(null)]
        [InlineData(WatchEndWarp.ReasonPlayerStop)]
        [InlineData(WatchEndWarp.ReasonDistanceCutoff)]
        [InlineData(WatchEndWarp.ReasonEndHoldExpired)]
        [InlineData(WatchEndWarp.ReasonGhostEnded)]
        [InlineData(WatchEndWarp.ReasonGhostGone)]
        [InlineData(WatchEndWarp.ReasonTargetLost)]
        [InlineData(WatchEndWarp.ReasonHeldGhostReleased)]
        [InlineData(WatchEndWarp.ReasonGhostRetired)]
        [InlineData(WatchEndWarp.ReasonLoopUnitLeft)]
        [InlineData(WatchEndWarp.ReasonReFlySuppressed)]
        [InlineData(WatchEndWarp.ReasonSwitchFailed)]
        [InlineData(WatchEndWarp.ReasonGhostSpawned)]   // owner rulings 2026-12-01 11:25Z / 11:29Z
        public void NearExit_EndOnTheShip_ResetsTo1x(string reason)
        {
            Assert.True(WatchEndWarp.NearExitResetsWarp(true, false, false, reason));
        }

        // catches: a watch that goes on (a switch between ghosts, a segment or loop-copy
        // transfer, an FF transfer, a direct far start) or an end that leaves the ship (the end
        // spawn's switch, a scene exit, the ship destroyed) dropping the rate.
        [Theory]
        [InlineData(false, true, false, null)]                                  // switch / transfer between ghosts
        [InlineData(false, false, false, null)]                                 // camera not restored (ship destroyed, drone active)
        [InlineData(true, false, true, null)]                                   // a far watch's drone: its end owns the step
        [InlineData(true, false, false, WatchEndWarp.KeepSceneExit)]
        [InlineData(true, false, false, WatchEndWarp.KeepFastForwardTransfer)]
        [InlineData(true, false, false, WatchEndWarp.KeepFarWatchStart)]
        public void NearExit_NotAnEndOnTheShip_KeepsTheRate(bool toShip, bool switching, bool drone, string reason)
        {
            Assert.False(WatchEndWarp.NearExitResetsWarp(toShip, switching, drone, reason));
        }

        // catches (owner rulings 2026-12-01 11:25Z "every watch end lands at 1x" and 11:29Z, the
        // end for a spawn returns to the ship): the spawn end keeping its rate; its return to the
        // ship waiting for any focus (a 1x on whatever vessel); or the fallback switch to the
        // spawned vessel waiting for the ship, which does not get focus, so the write never runs.
        [Fact]
        public void SpawnEnd_Is1x_TheReturnWaitsForTheShip_TheFallbackForAnyFocus()
        {
            Assert.True(WatchEndWarp.EndSpawnSwitchResetsWarp);
            Assert.True(WatchEndWarp.NearExitResetsWarp(true, false, false, WatchEndWarp.ReasonGhostSpawned));
            Assert.Equal(WatchEndWarpAction.ResetTo1x, WatchEndWarp.HandBackAction(FarWatchEndReason.GhostSpawned, false));
            Assert.Equal(WatchEndWarpAction.ResetTo1x, WatchEndWarp.HandBackAction(FarWatchEndReason.EndSpawnSwitch, false));
            Assert.Null(FarWatchWarpCarry.HandBackRefusal(FarWatchEndReason.GhostSpawned, false));
            Assert.Null(FarWatchWarpCarry.HandBackRefusal(FarWatchEndReason.EndSpawnSwitch, false));
            Assert.False(WatchEndWarp.IsEndSpawnReason(WatchEndWarp.ReasonGhostSpawned));
            Assert.False(WatchEndWarp.IsEndSpawnReason(FarWatchEndReason.GhostSpawned.ToString()));
            Assert.True(WatchEndWarp.IsEndSpawnReason(WatchEndWarp.ReasonGhostSpawnedFallback));
            Assert.True(WatchEndWarp.IsEndSpawnReason(FarWatchEndReason.EndSpawnSwitch.ToString()));
            Assert.False(WatchEndWarp.IsEndSpawnReason(WatchEndWarp.ReasonPlayerStop));
            Assert.False(WatchEndWarp.IsEndSpawnReason(null));
        }

        [Fact]
        public void NearReasonToken_AnUnnamedExitIsAPlainWatchExit()
        {
            Assert.Equal(WatchEndWarp.ReasonWatchExit, WatchEndWarp.NearReasonToken(null));
            Assert.Equal(WatchEndWarp.ReasonWatchExit, WatchEndWarp.NearReasonToken(""));
            Assert.Equal(WatchEndWarp.ReasonPlayerStop, WatchEndWarp.NearReasonToken(WatchEndWarp.ReasonPlayerStop));
            Assert.True(WatchEndWarp.IsKeepReason(WatchEndWarp.KeepSceneExit));
            Assert.False(WatchEndWarp.IsKeepReason(WatchEndWarp.ReasonGhostSpawned));
            Assert.False(WatchEndWarp.IsKeepReason(WatchEndWarp.ReasonPlayerStop));
            Assert.False(WatchEndWarp.IsKeepReason(null));
        }

        // ---- far watch ends

        // catches: the #2909 carry-back surviving on an end that returns the camera to the ship
        // (V 2026-12-01), a hand-back to the near watch losing its rate, or a switch elsewhere
        // (the end spawn's vessel, Switch To another vessel) taking the 1x the ruling does not name.
        [Theory]
        [InlineData(FarWatchEndReason.PlayerStop, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.SeamStop, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.WatchExit, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.GhostGone, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.ReturnPoint, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.ShipUnsafe, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.SwitchRequested, false, WatchEndWarpAction.ResetTo1x)]  // alarm Jump to the ship
        [InlineData(FarWatchEndReason.DroneLost, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.CameraLost, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.BuildFailed, false, WatchEndWarpAction.ResetTo1x)]
        [InlineData(FarWatchEndReason.GhostNearShip, false, WatchEndWarpAction.Carry)]
        [InlineData(FarWatchEndReason.WatchNearGhost, false, WatchEndWarpAction.Carry)]
        [InlineData(FarWatchEndReason.SwitchRequested, true, WatchEndWarpAction.Leave)]
        [InlineData(FarWatchEndReason.EndSpawnSwitch, false, WatchEndWarpAction.ResetTo1x)]  // ruling 2026-12-01 11:25Z
        [InlineData(FarWatchEndReason.GhostSpawned, false, WatchEndWarpAction.ResetTo1x)]    // ruling 2026-12-01 11:29Z
        public void HandBack_EndOnTheShipIs1x_AWatchThatGoesOnCarries(object reasonBoxed, bool toOther, object wantBoxed)
        {
            Assert.Equal((WatchEndWarpAction)wantBoxed, WatchEndWarp.HandBackAction((FarWatchEndReason)reasonBoxed, toOther));
        }

        // catches: the step at Go keeping a carry whose near watch never resumed (the camera is on
        // the ship), resetting under a watch the player started meanwhile, or leaving the player
        // above 1x after the lock wait ran out.
        [Theory]
        [InlineData(WatchEndWarpAction.Carry, true, null, WatchEndWarpAction.Carry, null)]
        [InlineData(WatchEndWarpAction.Carry, true, FarWatchWarpCarry.RefusalShipNotActive, WatchEndWarpAction.Carry, null)]
        [InlineData(WatchEndWarpAction.Carry, false, null, WatchEndWarpAction.ResetTo1x, null)]
        [InlineData(WatchEndWarpAction.Carry, false, FarWatchWarpCarry.RefusalShipNotActive, WatchEndWarpAction.Leave, WatchEndWarp.LeftShipNotActive)]
        [InlineData(WatchEndWarpAction.ResetTo1x, false, null, WatchEndWarpAction.ResetTo1x, null)]
        [InlineData(WatchEndWarpAction.ResetTo1x, false, FarWatchWarpCarry.RefusalTimeWarpLocked, WatchEndWarpAction.ResetTo1x, null)]
        [InlineData(WatchEndWarpAction.ResetTo1x, false, FarWatchWarpCarry.RefusalShipNotActive, WatchEndWarpAction.Leave, WatchEndWarp.LeftShipNotActive)]
        [InlineData(WatchEndWarpAction.ResetTo1x, true, null, WatchEndWarpAction.Leave, WatchEndWarp.LeftSupersededByWatch)]
        [InlineData(WatchEndWarpAction.Leave, false, FarWatchWarpCarry.RefusalSwitchPending, WatchEndWarpAction.Leave, null)]
        [InlineData(WatchEndWarpAction.Leave, true, FarWatchWarpCarry.RefusalSwitchPending, WatchEndWarpAction.Leave, null)]
        public void AtGo_TheActionFollowsWhereTheCameraIs(object scheduledBoxed, bool watchRunning, string refusal,
            object wantBoxed, string wantLeft)
        {
            string left;
            Assert.Equal((WatchEndWarpAction)wantBoxed,
                WatchEndWarp.ResolveAtGo((WatchEndWarpAction)scheduledBoxed, watchRunning, refusal, out left));
            Assert.Equal(wantLeft, left);
        }

        // catches: the 1x write waiting on nothing (it must wait the settle check, the abort's
        // retry hold and a TIMEWARP lock like the carry) or the lock wait never ending.
        [Fact]
        public void A1xReset_WaitsLikeTheCarry_ThenGoesEvenUnderALock()
        {
            string r;
            Assert.Equal(FarWatchHandbackWarpStep.WaitSettle, FarWatchWarpCarry.DecideHandbackStep(true,
                FarWatchWarpCarryMoment.NearExit, 0, null, true, false, 0, out r));
            Assert.Equal(FarWatchHandbackWarpStep.WaitLock, FarWatchWarpCarry.DecideHandbackStep(false,
                FarWatchWarpCarryMoment.NearExit, 0, null, true, true, 0, out r));
            Assert.Equal(FarWatchHandbackWarpStep.Go, FarWatchWarpCarry.DecideHandbackStep(false,
                FarWatchWarpCarryMoment.Loss, 0, null, true, true, FarWatchWarpCarry.LockWaitMaxUpdates - 1, out r));
            WatchEndWarpAction a;
            string left;
            a = WatchEndWarp.ResolveAtGo(WatchEndWarpAction.ResetTo1x, false, r, out left);
            Assert.Equal(WatchEndWarpAction.ResetTo1x, a);
            Assert.Equal(FarWatchHandbackWarpStep.Go, FarWatchWarpCarry.DecideHandbackStep(false,
                FarWatchWarpCarryMoment.NearExit, 0, null, true, false, 0, out r));
            Assert.Null(r);
        }

        // catches: the reset line drifting from the token a lane asserts, or a culture's comma.
        [Fact]
        public void ResetLines_ArePinnedAndInvariant()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var from = FarWatchWarpCarry.Capture(3, false, StockRails, StockPhysics);
                Assert.Equal(
                    "watch end: time warp set to 1x reason=player-stop at=near-exit fromRate=50 fromIndex=3 rails beforeRate=50 toRate=1 toMode=rails lockWaits=0",
                    WatchEndWarp.FormatResetLine(WatchEndWarp.ReasonPlayerStop, FarWatchWarpCarryMoment.NearExit, from, 50f, 1f, false, 0));
                Assert.Equal(
                    "watch end: time warp set to 1x reason=ReturnPoint at=hand-back fromRate=2.5 fromIndex=1 physics beforeRate=1 toRate=1 toMode=rails lockWaits=7",
                    WatchEndWarp.FormatResetLine("ReturnPoint", FarWatchWarpCarryMoment.HandBack,
                        new FarWatchWarpSnapshot { Valid = true, RateIndex = 1, Physics = true, Rate = 2.5f }, 1f, 1f, false, 7));
                Assert.Equal("watch end: time warp left reason=watch-exit at=loss because=ship-not-active fromRate=10",
                    WatchEndWarp.FormatLeftLine(null, FarWatchWarpCarryMoment.Loss,
                        FarWatchWarpCarry.Capture(2, false, StockRails, StockPhysics), WatchEndWarp.LeftShipNotActive));
                Assert.Equal("watch end: time warp reset waiting for=timewarp-lock at=abort reason=PlayerStop lockWaits=3",
                    WatchEndWarp.FormatWaitLine(FarWatchHandbackWarpStep.WaitLock, FarWatchWarpCarryMoment.Abort, "PlayerStop", 3));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }
    }

    /// <summary>Source gates for the watch-end 1x wiring no headless cell can reach (the live TimeWarp).</summary>
    public class WatchEndWarpWiringGateTests
    {
        private static string Squash(string code) => System.Text.RegularExpressions.Regex.Replace(code, @"\s+", " ");

        private static string Src(string file) => Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", file)));

        // catches (the mutation the brief names): the 1x write deleted, or moved after the line
        // that claims it ran, or the physics ladder left selected.
        [Fact]
        public void TheReset_WritesRailsIndexZero_AndStocksRailsMode_BeforeItsLine()
        {
            string body = FarWatchSource.Body(Src("FarWatchController.WarpCarry.cs"),
                "private void ApplyWatchEndReset(FarWatchWarpSnapshot from, FarWatchWarpCarryMoment at, string reason, int lockWaits)");
            int write = body.IndexOf("TimeWarp.SetRate(0, true, false);", StringComparison.Ordinal);
            int mode = body.IndexOf("if (tw.Mode == TimeWarp.Modes.LOW && !InvokeStockSetMode(tw, TimeWarp.Modes.HIGH))", StringComparison.Ordinal);
            int line = body.IndexOf("ParsekLog.Info(WatchEndWarp.Tag, WatchEndWarp.FormatResetLine(", StringComparison.Ordinal);
            Assert.True(write >= 0, "the 1x write");
            Assert.True(mode > write, "the rails mode after the write");
            Assert.True(line > mode, "the line after both");
        }

        // catches: a near watch end that never schedules the reset, or schedules it before the
        // decision that reads the camera, the switch flag and the drone.
        [Fact]
        public void ANearWatchExit_SchedulesTheResetFromItsDecision()
        {
            string body = FarWatchSource.Body(Src("WatchModeController.cs"),
                "internal void ExitWatchMode(bool skipCameraRestore = false, bool preserveLineageProtection = false, string endReason = null)");
            int decide = body.IndexOf("bool resetWarp = WatchEndWarp.NearExitResetsWarp(!skipCameraRestore, exitingForWatchSwitch, droneExists, endReason);",
                StringComparison.Ordinal);
            int skip = body.IndexOf("skipCameraRestore = skipRestore;", StringComparison.Ordinal);
            int schedule = body.IndexOf("if (resetWarp) { if (host != null) host.ScheduleWatchEndWarpReset(WatchEndWarp.NearReasonToken(endReason)); }",
                StringComparison.Ordinal);
            Assert.True(skip >= 0 && decide > skip, "the decision reads the final camera-restore choice");
            Assert.True(schedule > decide, "the schedule follows the decision");
            string flight = Squash(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs")));
            string fwd = FarWatchSource.Body(flight, "internal void ScheduleWatchEndWarpReset(string reason)");
            Assert.Contains("farWatch.ScheduleNearWatchEndWarpReset(reason);", fwd);
        }

        // catches: a far watch end that keeps the #2909 carry-back (the action never decided at the
        // hand-back), a loss that ends on the ship never scheduling its 1x, or a new far watch
        // adopting an ended watch's rate through a pending reset.
        [Fact]
        public void FarEnds_DecideTheActionAtTheHandBack_ALossSchedulesA1x_ANewWatchDoesNotAdoptAReset()
        {
            string wc = Src("FarWatchController.WarpCarry.cs");
            string handback = FarWatchSource.Body(wc, "private void CaptureHandbackWarp()");
            Assert.Contains("handbackWarpAction = WatchEndWarp.HandBackAction(endReason, switchToOtherVessel);", handback);
            string loss = FarWatchSource.Body(wc, "private void ScheduleLossWarpReset()");
            Assert.Contains("handbackWarpAction = WatchEndWarpAction.ResetTo1x;", loss);
            string capture = FarWatchSource.Body(wc, "private void CaptureTakeoverWarp()");
            int reset = capture.IndexOf("if (handbackWarpPending && handbackWarpAction == WatchEndWarpAction.ResetTo1x)", StringComparison.Ordinal);
            int adopt = capture.IndexOf("FarWatchWarpCarry.AdoptsPendingCarry(live, carried)", StringComparison.Ordinal);
            Assert.True(reset >= 0 && adopt > reset, "a pending reset is dropped before the adoption reads the slot");
            string ctl = Src("FarWatchController.cs");
            string abort = FarWatchSource.Body(ctl, "private void ResolveAbort()");
            int toTeardown = abort.IndexOf("Transition(FarWatchTrigger.AbortToTeardown, endReason); ScheduleLossWarpReset();", StringComparison.Ordinal);
            Assert.True(toTeardown >= 0, "the loss's hand-off to the ship schedules the 1x");
        }

        // catches: a near watch exit that is not a watch end on the ship losing its keep reason
        // (a scene exit, a fast-forward transfer, a direct far start), or the end spawn's switch
        // losing its own reason (the one switch for the owner's 2026-12-01 11:25Z ruling).
        [Fact]
        public void TheKeepExits_NameTheirKeepReason()
        {
            string policy = Src("ParsekPlaybackPolicy.cs");
            Assert.Contains("ArmFarWatchEndSpawnSwitch(evt.Index, committed[evt.Index]); ExitWatchModeForHandoff(WatchEndWarp.ReasonGhostSpawned);", policy);
            Assert.Equal(3, CountOf(policy, "ExitWatchModeForHandoff(WatchEndWarp.ReasonGhostSpawned);"));
            // The watched end under warp drops to 1x before the warp branch reads isWarp (owner
            // ruling 2026-12-01 16:44Z): the 1x path above serves it.
            int drop = policy.IndexOf("if (ShouldExitWarpForWatchedEndSpawn(isWarp, isWatched)) isWarp = ExitWarpForWatchedEndSpawn(evt);", StringComparison.Ordinal);
            int retire = policy.IndexOf("var committedForRetire = RecordingStore.CommittedRecordings;", StringComparison.Ordinal);
            Assert.True(drop >= 0 && retire > drop, "the watched end's warp drop runs before the retire and defer branches");
            string flight = Src("ParsekFlight.cs");
            Assert.Equal(2, CountOf(flight, "watchMode.ExitWatchMode(endReason: WatchEndWarp.KeepSceneExit);"));
            Assert.Contains("host.ExitWatchMode(endReason: WatchEndWarp.KeepFastForwardTransfer);", Src("ParsekFlightSpawnHost.cs"));
            Assert.Contains("host.ExitWatchMode(endReason: WatchEndWarp.KeepFarWatchStart);", Src("FarWatchController.cs"));
        }

        private static int CountOf(string text, string needle)
        {
            int n = 0;
            for (int k = text.IndexOf(needle, StringComparison.Ordinal); k >= 0; k = text.IndexOf(needle, k + 1, StringComparison.Ordinal))
                n++;
            return n;
        }
    }

    /// <summary>
    /// The end of a watch whose ghost became a real vessel (owner ruling 2026-12-01 11:29Z, V: "i
    /// agree with fable and you; 2"): the watch ends on the player's original vessel with one
    /// screen message; the spawned vessel takes focus only when the original cannot.
    /// </summary>
    public class WatchEndSpawnTests
    {
        // catches: the far watch switching to the spawned vessel while the ship can take focus
        // back (the 2026-11-28 rule), or aborting when only the spawned vessel can.
        [Theory]
        [InlineData(true, true, null, FarWatchGhostSpawnedEnd.ReturnToShip)]
        [InlineData(true, false, null, FarWatchGhostSpawnedEnd.ReturnToShip)]
        [InlineData(true, true, "pending-tree", FarWatchGhostSpawnedEnd.ReturnToShip)]
        [InlineData(false, true, null, FarWatchGhostSpawnedEnd.SwitchToSpawned)]
        [InlineData(false, true, "refly", FarWatchGhostSpawnedEnd.HandBackNoVessel)]
        [InlineData(false, false, null, FarWatchGhostSpawnedEnd.HandBackNoVessel)]
        public void FarEnd_ReturnsToTheShip_TheSpawnOnlyAsFallback(bool shipUsable, bool spawnedFound, string block,
            object wantBoxed)
        {
            Assert.Equal((FarWatchGhostSpawnedEnd)wantBoxed, WatchEndSpawn.DecideFarEnd(shipUsable, spawnedFound, block));
        }

        // catches: a failed hand-back after a spawn end aborting instead of falling back, a
        // fallback onto a dead or gated vessel, or a fallback on an end that was not a spawn.
        [Theory]
        [InlineData(true, true, null, true)]
        [InlineData(true, false, null, false)]
        [InlineData(true, true, "merge-dialog", false)]
        [InlineData(false, true, null, false)]
        public void HandBackFailure_FallsBackToTheSpawn_OnlyForASpawnEnd(bool spawnEnd, bool alive, string block, bool want)
        {
            Assert.Equal(want, WatchEndSpawn.ShouldFallBackToSpawned(spawnEnd, alive, block));
        }

        // catches: the near watch switching to the spawned vessel while the player's vessel is
        // usable, or switching to an unloaded one (a scene reload).
        [Theory]
        [InlineData(true, true, true, NearGhostSpawnedFocus.StayOnShip)]
        [InlineData(true, false, false, NearGhostSpawnedFocus.StayOnShip)]
        [InlineData(false, true, true, NearGhostSpawnedFocus.SwitchToSpawned)]
        [InlineData(false, true, false, NearGhostSpawnedFocus.NoChange)]
        [InlineData(false, false, false, NearGhostSpawnedFocus.NoChange)]
        public void NearFocus_StaysOnTheShip_TheSpawnOnlyAsFallback(bool originalUsable, bool found, bool loaded,
            object wantBoxed)
        {
            Assert.Equal((NearGhostSpawnedFocus)wantBoxed, WatchEndSpawn.DecideNearFocus(originalUsable, found, loaded));
        }

        // catches: the message drifting from the owner's wording ("P1 is now a real vessel in Mun
        // orbit") or a situation read wrong.
        [Theory]
        [InlineData(Vessel.Situations.ORBITING, "Mun", "P1 is now a real vessel in Mun orbit")]
        [InlineData(Vessel.Situations.LANDED, "Mun", "P1 is now a real vessel, landed on Mun")]
        [InlineData(Vessel.Situations.PRELAUNCH, "Kerbin", "P1 is now a real vessel, landed on Kerbin")]
        [InlineData(Vessel.Situations.SPLASHED, "Kerbin", "P1 is now a real vessel, splashed down on Kerbin")]
        [InlineData(Vessel.Situations.ESCAPING, "Mun", "P1 is now a real vessel, escaping Mun")]
        [InlineData(Vessel.Situations.FLYING, "Duna", "P1 is now a real vessel, flying over Duna")]
        [InlineData(Vessel.Situations.SUB_ORBITAL, "Kerbin", "P1 is now a real vessel on a suborbital path over Kerbin")]
        [InlineData(Vessel.Situations.DOCKED, "Minmus", "P1 is now a real vessel near Minmus")]
        [InlineData(Vessel.Situations.ORBITING, null, "P1 is now a real vessel in its body orbit")]
        public void Message_NamesTheVesselWhereItIs(object sitBoxed, string body, string want)
        {
            Assert.Equal(want, WatchEndSpawn.FormatSpawnedMessage("P1", (Vessel.Situations)sitBoxed, body));
        }

        [Fact]
        public void SpawnedLine_IsPinnedAndInvariant()
        {
            CultureInfo prev = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(
                    "watch end: the watched ghost is now a real vessel pid=1234567 name='P1' sit=ORBITING body=Mun watch=far focus=ReturnToShip message='P1 is now a real vessel in Mun orbit'",
                    WatchEndSpawn.FormatSpawnedLine(1234567u, "P1", Vessel.Situations.ORBITING, "Mun", true, "ReturnToShip",
                        WatchEndSpawn.FormatSpawnedMessage("P1", Vessel.Situations.ORBITING, "Mun")));
                Assert.Equal("The vessel is now a real vessel near its body",
                    WatchEndSpawn.FormatSpawnedMessage(null, Vessel.Situations.DOCKED, ""));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prev;
            }
        }
    }
}
