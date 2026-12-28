using System;
using System.Collections.Generic;
using Parsek.Patches;
using Xunit;

// The members of the mod Physics Range Extender 1.22.0 that Parsek reads, by its names and access.
// Another namespace than the mod's, so that a lookup by the mod's name still finds nothing in the
// test host.
namespace RangeExtenderShape
{
    internal static class Calls
    {
        internal static readonly List<string> Made = new List<string>();
        internal static bool RestoreThrows;
    }

    public class PreSettings
    {
        public static bool ModEnabled { get; set; }
    }

    public class PhysicsRangeExtender
    {
        public List<object> VesselToFreeze { get; set; } = new List<object>();

        public static void UpdateRanges(bool updatingFromUi = false)
        {
            Calls.Made.Add("UpdateRanges(" + updatingFromUi + ")");
        }

        public static void RestoreStockRanges()
        {
            Calls.Made.Add("RestoreStockRanges");
            if (Calls.RestoreThrows) throw new InvalidOperationException("no vessels");
        }
    }

    public class TerrainExtender
    {
        private object _focusedVessel;
        public static List<VesselLandedState> VesselsLandedToLoad { get; set; } = new List<VesselLandedState>();

        internal static void SetNoCrashDamage(object owner, bool active)
        {
            Calls.Made.Add("SetNoCrashDamage(" + owner.GetType().Name + "," + active + ")");
        }

        internal void Focus(object ship) { _focusedVessel = ship; }
        internal object Focused() => _focusedVessel;

        public class VesselLandedState
        {
            public object Vessel { get; set; }
        }
    }
}

namespace Parsek.Tests
{
    /// <summary>Physics Range Extender beside Parsek: its long range is off while the camera is away
    /// from the player's ship, and its focus jumps are no ship switches (owner request 2026-12-28).</summary>
    [Collection("Sequential")]
    public class PhysicsRangeExtenderTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly RangeExtenderShape.PhysicsRangeExtender mod = new RangeExtenderShape.PhysicsRangeExtender();
        private readonly PhysicsRangeExtenderHold hold = new PhysicsRangeExtenderHold(ShapeType);

        public PhysicsRangeExtenderTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            Clear();
            RangeExtenderShape.PreSettings.ModEnabled = true;
        }

        public void Dispose()
        {
            Clear();
            RangeExtenderShape.PreSettings.ModEnabled = false;
            ParsekLog.ResetTestOverrides();
        }

        private static void Clear()
        {
            RangeExtenderShape.Calls.Made.Clear();
            RangeExtenderShape.Calls.RestoreThrows = false;
            RangeExtenderShape.TerrainExtender.VesselsLandedToLoad.Clear();
            BorrowedFocus.Reset("test");
            BorrowedFocus.SetForTesting(isLent: false, insideModStep: false);
        }

        private static Type ShapeType(string name)
        {
            return typeof(RangeExtenderShape.PreSettings).Assembly.GetType(
                name.Replace("PhysicsRangeExtender.", "RangeExtenderShape."));
        }

        private int LinesWith(string text) => logLines.FindAll(l => l.Contains("[RangeExtender]") && l.Contains(text)).Count;

        // ---------------------------------------------------------- the range while the camera is away

        [Fact]
        public void TheRange_GoesOffOnce_AndComesBackOnce()
        {
            Assert.True(hold.AllowFrameStep(mod, cameraAway: false));
            Assert.Empty(RangeExtenderShape.Calls.Made);

            Assert.False(hold.AllowFrameStep(mod, cameraAway: true));
            Assert.False(hold.AllowFrameStep(mod, cameraAway: true));
            Assert.True(hold.RangeIsOff);
            Assert.Equal(new[] { "RestoreStockRanges", "SetNoCrashDamage(PhysicsRangeExtender,False)" },
                RangeExtenderShape.Calls.Made);

            RangeExtenderShape.Calls.Made.Clear();
            Assert.True(hold.AllowFrameStep(mod, cameraAway: false));
            Assert.True(hold.AllowFrameStep(mod, cameraAway: false));
            Assert.False(hold.RangeIsOff);
            // False: every ship, as at a scene start. True is the settings window's and leaves out orbiting ones.
            Assert.Equal(new[] { "UpdateRanges(False)" }, RangeExtenderShape.Calls.Made);
            Assert.Equal(1, LinesWith("Long range off"));
            Assert.Equal(1, LinesWith("Long range back"));
        }

        [Fact]
        public void APlayersSwitchedOffMod_StaysOff()
        {
            RangeExtenderShape.PreSettings.ModEnabled = false;
            hold.AllowFrameStep(mod, cameraAway: true);
            hold.AllowFrameStep(mod, cameraAway: false);
            Assert.DoesNotContain("RestoreStockRanges", RangeExtenderShape.Calls.Made);
            Assert.DoesNotContain("UpdateRanges(False)", RangeExtenderShape.Calls.Made);
            Assert.False(RangeExtenderShape.PreSettings.ModEnabled);
        }

        [Fact]
        public void TheSetting_IsNeverWritten()
        {
            hold.AllowFrameStep(mod, cameraAway: true);
            Assert.True(RangeExtenderShape.PreSettings.ModEnabled);
            // The player switches it off in the mod's window during the watch: it does not come back.
            RangeExtenderShape.PreSettings.ModEnabled = false;
            RangeExtenderShape.Calls.Made.Clear();
            hold.AllowFrameStep(mod, cameraAway: false);
            Assert.Empty(RangeExtenderShape.Calls.Made);
        }

        [Fact]
        public void ShipsTheModKeepsStill_AreLetGo()
        {
            mod.VesselToFreeze.Add(new object());
            hold.AllowFrameStep(mod, cameraAway: true);
            Assert.Empty(mod.VesselToFreeze);
        }

        [Fact]
        public void AFailingCall_IsLogged_AndTheRestStillRuns()
        {
            RangeExtenderShape.Calls.RestoreThrows = true;
            Assert.False(hold.AllowFrameStep(mod, cameraAway: true));
            Assert.Equal(1, LinesWith("call failed: RestoreStockRanges InvalidOperationException"));
            Assert.Contains("SetNoCrashDamage(PhysicsRangeExtender,False)", RangeExtenderShape.Calls.Made);
        }

        [Fact]
        public void AnotherShape_IsNamedInTheLog_AndNothingThrows()
        {
            var other = new PhysicsRangeExtenderHold(name => null);
            Assert.False(other.AllowFrameStep(mod, cameraAway: true));
            Assert.True(other.AllowFrameStep(mod, cameraAway: false));
            Assert.Null(other.ReadQueuedShips(s => 1u));
            Assert.Null(other.ReadFocusedShip(new object()));
            Assert.Equal(1, LinesWith("not found: RestoreStockRanges UpdateRanges VesselToFreeze"));
        }

        [Fact]
        public void TheShape_IsFoundWhole()
        {
            hold.AllowFrameStep(mod, cameraAway: false);
            Assert.Equal("", hold.Missing());
            Assert.Equal(1, LinesWith("Physics Range Extender found"));
        }

        // ---------------------------------------------------------- the ships waiting for their ground

        [Fact]
        public void TheQueue_IsReadByPid_WithoutThePlayersShip()
        {
            Assert.Null(hold.ReadQueuedShips(s => (uint)s));
            foreach (uint pid in new[] { 7u, 0u, 9u })
                RangeExtenderShape.TerrainExtender.VesselsLandedToLoad.Add(
                    new RangeExtenderShape.TerrainExtender.VesselLandedState { Vessel = pid });
            Assert.Equal(new[] { 7u, 9u }, hold.ReadQueuedShips(s => (uint)s));
        }

        [Fact]
        public void TheFocusedShip_IsReadFromTheGroundStep()
        {
            var step = new RangeExtenderShape.TerrainExtender();
            Assert.Null(hold.ReadFocusedShip(step));
            var ship = new object();
            step.Focus(ship);
            Assert.Same(ship, hold.ReadFocusedShip(step));
        }

        [Fact]
        public void HeldShips_AreHandedBackOnce_WhenTheModLetsGo()
        {
            Assert.Null(BorrowedFocus.SetHeldShips(null));
            Assert.False(BorrowedFocus.HoldsShips);

            Assert.Null(BorrowedFocus.SetHeldShips(new HashSet<uint> { 7u, 9u }));
            Assert.True(BorrowedFocus.HoldsShips);
            Assert.True(BorrowedFocus.IsHeldByMod(7u));
            Assert.False(BorrowedFocus.IsHeldByMod(8u));

            Assert.Equal(new[] { 7u }, BorrowedFocus.SetHeldShips(new HashSet<uint> { 9u }));
            Assert.Null(BorrowedFocus.SetHeldShips(new HashSet<uint> { 9u }));
            Assert.Equal(new[] { 9u }, BorrowedFocus.SetHeldShips(null));
            Assert.False(BorrowedFocus.IsHeldByMod(9u));
            Assert.Equal(3, LinesWith("Ships held for their ground"));
        }

        [Theory]
        [InlineData(false, true, BackgroundRecorder.ModHoldCatchUp.None)]
        [InlineData(true, false, BackgroundRecorder.ModHoldCatchUp.None)]
        [InlineData(true, true, BackgroundRecorder.ModHoldCatchUp.GoOnRails)]
        [InlineData(false, false, BackgroundRecorder.ModHoldCatchUp.GoOffRails)]
        internal void AfterTheHold_OnlyAMissedRailsChange_IsCaughtUp(bool packed, bool hasLoadedState,
            BackgroundRecorder.ModHoldCatchUp expected)
        {
            Assert.Equal(expected, BackgroundRecorder.DecideModHoldCatchUp(packed, hasLoadedState));
        }

        // ---------------------------------------------------------- the borrowed focus

        [Theory]
        // Without the mod every switch is the player's.
        [InlineData(false, false, false, BorrowedFocusSwitch.Ordinary)]
        // The mod's step: away, on to the next far ship, and back.
        [InlineData(true, false, false, BorrowedFocusSwitch.Borrowed)]
        [InlineData(true, true, false, BorrowedFocusSwitch.Borrowed)]
        [InlineData(true, true, true, BorrowedFocusSwitch.Returned)]
        // Between two steps only the player or stock moves the focus.
        [InlineData(false, true, false, BorrowedFocusSwitch.TakenByPlayer)]
        [InlineData(false, true, true, BorrowedFocusSwitch.Returned)]
        internal void AFocusChange_IsReadByWhoMadeIt(bool insideStep, bool lent, bool toFlownShip, BorrowedFocusSwitch expected)
        {
            Assert.Equal(expected, BorrowedFocus.Classify(insideStep, lent, toFlownShip));
        }

        [Theory]
        [InlineData(false, true, true, BorrowedFocusStepEnd.Idle)]
        [InlineData(true, true, true, BorrowedFocusStepEnd.Lent)]
        // The mod forgot the ship it took the focus from, or that ship is gone: the player flies the new one.
        [InlineData(true, true, false, BorrowedFocusStepEnd.BecameSwitch)]
        [InlineData(true, false, true, BorrowedFocusStepEnd.BecameSwitch)]
        internal void AFocusNotGivenBack_BecomesASwitch(bool lent, bool lenderUsable, bool modWillReturnIt,
            BorrowedFocusStepEnd expected)
        {
            Assert.Equal(expected, BorrowedFocus.DecideStepEnd(lent, lenderUsable, modWillReturnIt));
        }

        [Fact]
        public void ThePlayerSwitchingDuringALoan_EndsIt()
        {
            BorrowedFocus.SetForTesting(isLent: true, insideModStep: false);
            Assert.Equal(BorrowedFocusSwitch.TakenByPlayer, BorrowedFocus.OnFocusChanged(null));
            Assert.False(BorrowedFocus.IsLent);
            Assert.Equal(1, LinesWith("Focus taken by the player"));
            Assert.Equal(BorrowedFocusSwitch.Ordinary, BorrowedFocus.OnFocusChanged(null));
        }

        [Fact]
        public void TheEndOfAFlight_DropsLoanAndHeldShips()
        {
            BorrowedFocus.SetForTesting(isLent: true, insideModStep: true);
            BorrowedFocus.SetHeldShips(new HashSet<uint> { 5u });
            BorrowedFocus.Reset("flight-destroy");
            Assert.False(BorrowedFocus.IsLent);
            Assert.False(BorrowedFocus.HoldsShips);
            Assert.False(BorrowedFocus.IsModMove(null));
            Assert.Equal(1, LinesWith("Focus loan dropped: flight-destroy"));
        }

        // ---------------------------------------------------------- after a far watch

        [Theory]
        [InlineData(false, false, false, false, false)]
        [InlineData(true, false, false, false, true)]
        [InlineData(false, true, false, false, true)]
        [InlineData(false, false, true, false, true)]
        [InlineData(false, false, false, true, true)]
        public void TheLongRangeWaitsForEveryStepOfTheHandback(bool groundHeld, bool settleArmed, bool warpPending,
            bool switchPending, bool unfinished)
        {
            Assert.Equal(unfinished, FarWatchController.HandbackHasWorkLeft(groundHeld, settleArmed, warpPending, switchPending));
        }

        [Fact]
        public void TheRangeHoldAsksForTheHandback()
        {
            Assert.Contains("FarWatchHoldsPlayerShip",
                SourceScanText.ReadCode(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                    System.AppContext.BaseDirectory, "..", "..", "..", "..", "Parsek", "Patches", "PhysicsRangeExtenderPatches.cs"))));
        }

        // ---------------------------------------------------------- without the mod

        [Fact]
        public void WithoutTheMod_NoPatchIsApplied_AndNothingIsLogged()
        {
            logLines.Clear();
            Assert.False(PhysicsRangeExtenderCompat.Prepare(PhysicsRangeExtenderHold.MainTypeName, "x",
                PhysicsRangeExtenderHold.RangeStepNames));
            Assert.False(PhysicsRangeExtenderCompat.Prepare(PhysicsRangeExtenderHold.TerrainTypeName, "x",
                PhysicsRangeExtenderHold.GroundStepName));
            Assert.Empty(logLines);
        }

        [Fact]
        public void TheModsStepsWithOneName_AreAllFound()
        {
            Assert.Equal(2, PhysicsRangeExtenderCompat.Resolve(typeof(TwoSteps), "ApplyPhysRange").Count);
            Assert.Empty(PhysicsRangeExtenderCompat.Resolve(typeof(TwoSteps), "RestoreStockRanges"));
        }

        private sealed class TwoSteps
        {
            private void ApplyPhysRange(Vessel a) { }
            private void ApplyPhysRange(Vessel a, Vessel b) { }
        }
    }
}
