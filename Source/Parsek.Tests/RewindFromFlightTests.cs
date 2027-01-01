using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A Rewind and a Warp to time asked for in flight (owner ruling 2027-01-01): the flight goes on
    /// the timeline first, and where stock refuses a switch nothing starts.
    /// </summary>
    [Collection("Sequential")]
    public class RewindFromFlightTests : IDisposable
    {
        private const BindingFlags S = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        private readonly Harmony harmony = new Harmony("parsek.tests.rewindflight." + Guid.NewGuid().ToString("N"));
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();
        private static readonly List<string> Steps = new List<string>();
        private static FakeFlightBeingLeft live;
        private static string gateRefusal;
        private static bool writes;
        private static bool rewinds;
        private static Recording rewound;
        private readonly Func<string> refusedBefore = WarpToTimeController.RefusedBeforeLeaving;
        private readonly Func<string> savedFirstBefore = WarpToTimeController.SavedFirstText;
        private readonly Recording root = new Recording { RecordingId = "rec-target", VesselName = "Target" };

        public RewindFromFlightTests()
        {
            Reset();
            WarpToTimeController.InstallLeaveAnswers(ParsekFlight.WarpRefusedNow, ParsekFlight.WarpSavedFirstText);
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
            ParsekLog.ScreenMessageSinkForTesting = (m, _) => messages.Add(m);
            VesselIdTables.RefillForTesting = why => Steps.Add("refill");
            ParsekScenario.SetInstanceForTesting(new ParsekScenario());
            live = new FakeFlightBeingLeft
            {
                OnSave = t => Steps.Add("save"),
                Write = () => { Steps.Add("write"); return writes; },
            };
            Prefix(typeof(ParsekFlight).GetMethod("FlightBeingLeft", S), nameof(Live));
            Prefix(typeof(ParsekFlight).GetMethod("SavedFlightGoesOn", S), nameof(GoesOn));
            Prefix(typeof(RewindLauncher).GetMethod("CanRewind", S, null,
                new[] { typeof(Recording), typeof(string).MakeByRefType(), typeof(bool) }, null), nameof(Gate));
            Prefix(typeof(RewindLauncher).GetMethod("InitiateRewind", S, null, new[] { typeof(Recording) }, null),
                nameof(Rewinds));
        }

        public void Dispose()
        {
            harmony.UnpatchAll(harmony.Id);
            WarpToTimeController.InstallLeaveAnswers(refusedBefore, savedFirstBefore);
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            VesselIdTables.ResetForTesting();
            WarpToTimeRequest.ClearDeferredKscWarp();
            RewindContext.ResetForTesting();
            Steps.Clear();
            live = null;
            gateRefusal = null;
            writes = rewinds = true;
            rewound = null;
        }

        private void Prefix(MethodInfo target, string name)
        {
            Assert.NotNull(target);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(RewindFromFlightTests).GetMethod(name, S)));
        }

        internal static bool Live(ref IFlightBeingLeft __result) { __result = live; return false; }
        public static bool GoesOn() { Steps.Add("goes-on"); return false; }
        public static bool Gate(ref bool __result, ref string reason)
        {
            reason = gateRefusal ?? "";
            __result = gateRefusal == null;
            return false;
        }
        internal static bool Rewinds(Recording rec, ref bool __result)
        {
            Steps.Add("rewind");
            rewound = rec;
            __result = rewinds;
            return false;
        }

        // catches: the rewind splicing a Parsek node from before the save, in which the flight is still live.
        [Fact]
        public void TheFlight_IsSaved_ThenWritten_ThenTheRewindRuns()
        {
            Assert.True(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Equal(new[] { "save", "write", "rewind" }, Steps);
            Assert.Empty(messages);
        }

        [Fact]
        public void AnEmptyFlight_IsDropped_AndTheFileNoLongerHoldsIt()
        {
            live.Empty = true;
            Assert.True(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Equal(new[] { "write", "rewind" }, Steps);
        }

        [Fact]
        public void OutsideFlight_TheRewindRunsAsBefore()
        {
            live = null;
            Assert.True(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Equal(new[] { "rewind" }, Steps);
            Assert.Same(root, rewound);
        }

        [Theory]
        [InlineData("stock")]
        [InlineData("gate")]
        public void ARefusedRewind_TouchesNothing(string by)
        {
            if (by == "stock") live.StockRefusal = "Cannot rewind while flying in atmosphere.";
            else gateRefusal = "Rewind save file missing";
            Assert.False(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Empty(Steps);
            Assert.Empty(live.Calls);
            Assert.Equal(live.StockRefusal ?? gateRefusal, Assert.Single(messages));
        }

        [Fact]
        public void WhenTheGameIsNotWritten_TheShipFliesOnInItsSavedMission()
        {
            writes = false;
            Assert.False(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Equal(new[] { "save", "write", "goes-on" }, Steps);
            Assert.Equal(LeaveFlightSettle.GameNotWrittenMessage, Assert.Single(messages));
        }

        [Fact]
        public void WhenTheRewindDoesNotStart_TheShipFliesOnInItsSavedMission()
        {
            rewinds = false;
            Assert.False(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Equal(new[] { "save", "write", "rewind", "refill", "goes-on" }, Steps);
        }

        // catches: the recording the question was asked about, which the save replaced in the list.
        [Fact]
        public void TheRewind_ReadsTheListAfterTheSave()
        {
            var newer = new Recording { RecordingId = "rec-target", VesselName = "Target" };
            live.OnSave = t => RecordingStore.AddCommittedInternal(newer);
            RewindLauncher.LeaveFlightAndRewind(root);
            Assert.Same(newer, rewound);
        }

        // Operator ruling 2026-09-24: a rewind ends a crashed Re-Fly attempt, which is never saved.
        [Fact]
        public void DuringAReFly_TheAttemptIsNotSaved()
        {
            ParsekScenario.Instance.ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "s" };
            live.StockRefusal = "Cannot rewind while flying in atmosphere.";
            Assert.True(RewindLauncher.LeaveFlightAndRewind(root));
            Assert.Equal(new[] { "rewind" }, Steps);
            Assert.Null(RewindLauncher.DescribeFlightSavedFirst());
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void ARunningRecording_RefusesTheGateOnlyDuringAReFly(bool reFly, bool allowed)
        {
            if (reFly)
                ParsekScenario.Instance.ActiveReFlySessionMarker = new ReFlySessionMarker { SessionId = "s" };
            Assert.Equal(allowed, RewindLauncher.CanRewindPreFileCheck("save", out string reason, true));
            Assert.Equal(allowed ? "" : RewindLauncher.LeaveFlightFirstReason, reason);
        }

        // ----- Warp to time -----

        private static void Defer() => typeof(WarpToTimeController)
            .GetMethod("DeferWarpToSpaceCenter", S).Invoke(null, new object[] { 1, 2, 3, 4 });

        // catches: the warp saving the flight in the air, where its saved end is a crash.
        [Fact]
        public void AWarpConfirmedInTheAir_IsRefused_AndNothingIsArmed()
        {
            live.StockRefusal = "Cannot warp while flying in atmosphere.";
            Defer();
            Assert.False(WarpToTimeRequest.HasDeferredKscWarp);
            Assert.Equal(live.StockRefusal, Assert.Single(messages));
            Assert.Empty(live.Calls);
        }

        // catches: the two answers never reaching the controller, which then lets every warp through.
        [Fact]
        public void TheInstaller_GivesTheWarpTheFlightScenesAnswers()
        {
            string installer = FarWatchSource.Strip(FarWatchSource.Read("Patches", "ClaimedVesselJumpHoldInstaller.cs"));
            Assert.Contains("WarpToTimeController.InstallLeaveAnswers(ParsekFlight.WarpRefusedNow, ParsekFlight.WarpSavedFirstText);",
                installer);
        }

        [Fact]
        public void TheWarpButton_AsksStockBeforeItsQuestion()
        {
            string body = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers",
                "WarpToTimeController.cs")), "internal static void RequestWarp(");
            int refuse = body.IndexOf("if (inFlight && RefuseWarpFromFlightNow())", StringComparison.Ordinal);
            int ask = body.IndexOf("ShowConfirmation(", StringComparison.Ordinal);
            Assert.True(refuse >= 0 && refuse < ask, body);
        }

        [Fact]
        public void TheRewindButton_AsksStockBeforeItsQuestion_AndSavesFirst()
        {
            string body = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("UI",
                "RecordingsTableUI.RewindColumns.cs")), "internal void ShowRewindConfirmation(");
            int refuse = body.IndexOf("if (RewindLauncher.RefuseRewindFromFlightNow()) return;", StringComparison.Ordinal);
            int ask = body.IndexOf("PopupDialog.SpawnPopupDialog(", StringComparison.Ordinal);
            Assert.True(refuse >= 0 && refuse < ask, body);
            Assert.Contains("RewindLauncher.LeaveFlightAndRewind(capturedOwner);", body);
            Assert.DoesNotContain("InitiateRewind(", body);
        }
    }
}
