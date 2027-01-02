using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The proof of a supply run that has mined, through a far watch (design-far-watch.md 7.4, todo
    /// MINED-RUN-PROOF-THROUGH-FAR-WATCH): given back only to the recorder that goes on with the same
    /// recording on the same ship, with the harvest window open over the whole watch.
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchRunCarryTests : IDisposable
    {
        private const uint Ship = 4711;
        private static readonly uint[] Parts = { 11, 12, 13 };
        private readonly List<string> logLines = new List<string>();

        public FarWatchRunCarryTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static Dictionary<string, ResourceAmount> Ore(double amount)
        {
            return new Dictionary<string, ResourceAmount> { { "Ore", new ResourceAmount { amount = amount, maxAmount = 1500 } } };
        }

        private static RouteHarvestWindow OpenDrillWindow()
        {
            RouteHarvestWindow w = RouteHarvestCapture.OpenWindow(
                1000, Ore(40), "Minmus", 1, 2, 3, 1, new List<string> { "drill" }, atRecordingStart: false);
            w.PlausibleRates = new Dictionary<string, double> { { "Ore", 1.0 } };
            return w;
        }

        private static Recording MinedRun()
        {
            return new Recording
            {
                RecordingId = "run",
                RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint>(Parts),
                    StartTransportResources = Ore(40),
                },
            };
        }

        // The hand-over at UT 1100 with 90 Ore aboard: the proof is taken, then voided, and the closed
        // window goes to the recording, in the order FlightRecorder.TransitionToBackground runs.
        private static FarWatchRunCarry HandOver(Recording rec, RouteHarvestWindow open, int windows = 1)
        {
            var tree = new RecordingTree { Id = "t", ActiveRecordingId = rec.RecordingId };
            tree.AddOrReplaceRecording(rec);
            FarWatchRunCarry carry = FarWatchRunCarry.Take(rec, Ship, Parts, open,
                voids: RouteProofCapture.FarWatchVoidsForMining(tree, rec.RecordingId, windows, open != null));
            RouteProofCapture.ApplyRunManifestOnBackgroundTransition(tree, rec.RecordingId, true, windows, open != null);
            if (open != null)
            {
                RouteHarvestCapture.CloseWindow(open, 1100, Ore(90), atRecordingStop: true);
                ParsekFlight.MergeHarvestWindowsInto(rec, new List<RouteHarvestWindow> { open }, "r", "test");
            }
            return carry;
        }

        [Fact]
        public void TheSameShipGetsItsProofBack_WithOneWindowOverTheWholeWatch()
        {
            Recording rec = MinedRun();
            FarWatchRunCarry carry = HandOver(rec, OpenDrillWindow());
            Assert.Null(rec.RouteRunManifest);
            Assert.True(rec.RunManifestVoided);

            Assert.True(carry.Restore(rec, Ship, Parts, out RouteHarvestWindow window));

            Assert.False(rec.RunManifestVoided);
            Assert.Equal(40, rec.RouteRunManifest.StartTransportResources["Ore"].amount);
            Assert.True(rec.FilesDirty);
            Assert.False(RouteProofCapture.ShouldCaptureRunManifestStartHalf(rec, out string reason));
            Assert.Equal("start-half-already-captured", reason);
            Assert.True(window.IsOpen);
            Assert.Null(window.EndTransportResources);

            // The drill worked off 400 s of the watch after the return, and ran on to UT 1600.
            RouteHarvestCapture.CloseWindow(window, 1600, Ore(540), atRecordingStop: false);
            ParsekFlight.MergeHarvestWindowsInto(rec, new List<RouteHarvestWindow> { window }, "r", "test");
            RouteHarvestWindow only = Assert.Single(rec.RouteHarvestWindows);
            Assert.Equal(1000, only.StartUT);
            Assert.Equal(500, RouteHarvestCapture.ComputeWindowHarvestedManifest(only)["Ore"]);
            Assert.Equal(500, RouteHarvestCapture.ComputeWindowPlausibleHarvest(only)["Ore"]);
        }

        [Fact]
        public void NoDrillRunningAtTheHandOver_GivesBackTheProofAndNoWindow()
        {
            Recording rec = MinedRun();
            FarWatchRunCarry carry = HandOver(rec, null);
            Assert.True(carry.Restore(rec, Ship, Parts, out RouteHarvestWindow window));
            Assert.Null(window);
            Assert.NotNull(rec.RouteRunManifest);
        }

        // The first thing done after the watch is starting a drill. The recording goes on only when its ore
        // shows, so the window opened there starts at the return, also in a run that had not mined before.
        [Theory]
        [InlineData(1)]
        [InlineData(0)]
        public void ADrillStartedAfterTheReturn_IsCountedFromTheReturn(int windowsBefore)
        {
            Recording rec = MinedRun();
            FarWatchRunCarry carry = HandOver(rec, null, windowsBefore);
            Assert.Equal(windowsBefore > 0, rec.RunManifestVoided);
            carry.NoteReturn(1400, Ore(90));
            carry.NoteReturn(1500, Ore(999));
            Assert.True(carry.Restore(rec, Ship, Parts, out _));
            Assert.NotNull(rec.RouteRunManifest);
            Assert.False(rec.RunManifestVoided);

            RouteHarvestWindow opened = RouteHarvestCapture.OpenWindow(
                1410, Ore(95), "Minmus", 1, 2, 3, 1, new List<string> { "drill" }, atRecordingStart: true);
            Assert.True(carry.StartAtTheReturn(opened));
            Assert.Equal(1400, opened.StartUT);
            Assert.Equal("harvest-1400", opened.WindowId);
            Assert.Equal(90, opened.StartTransportResources["Ore"].amount);
        }

        [Fact]
        public void WithAWindowOpenAtTheHandOver_TheReturnIsNotRead()
        {
            FarWatchRunCarry carry = HandOver(MinedRun(), OpenDrillWindow());
            carry.NoteReturn(1400, Ore(90));
            Assert.False(carry.StartAtTheReturn(OpenDrillWindow()));
        }

        // Every other end of the watch, or a change meanwhile, leaves the run as the hand-over left it.
        [Theory]
        [InlineData("other-ship")]
        [InlineData("other-recording")]
        [InlineData("parts-changed")]
        [InlineData("docked-meanwhile")]
        [InlineData("manifest-changed")]
        public void AnythingElse_LeavesTheRunUnproven(string reason)
        {
            Recording rec = MinedRun();
            FarWatchRunCarry carry = HandOver(rec, OpenDrillWindow());
            Recording resumed = rec;
            uint ship = Ship;
            var parts = new List<uint>(Parts);
            switch (reason)
            {
                case "other-ship": ship = 99; break;
                case "other-recording": resumed = new Recording { RecordingId = "other", RunManifestVoided = true }; break;
                case "parts-changed": parts.Remove(12); break;
                case "docked-meanwhile": rec.RouteConnectionWindows = new List<RouteConnectionWindow> { new RouteConnectionWindow() }; break;
                case "manifest-changed": rec.RunManifestVoided = false; break;
            }
            bool voidedBefore = resumed.RunManifestVoided;

            Assert.False(carry.Restore(resumed, ship, parts, out RouteHarvestWindow window));

            Assert.Null(window);
            Assert.Null(resumed.RouteRunManifest);
            Assert.Equal(voidedBefore, resumed.RunManifestVoided);
            Assert.Contains(logLines, l => l.Contains("RouteRunManifest not given back after the far watch: recording=run")
                && l.Contains("reason=" + reason));
        }

        [Fact]
        public void APartAddedCountsAsAChange()
        {
            Recording rec = MinedRun();
            FarWatchRunCarry carry = HandOver(rec, OpenDrillWindow());
            Assert.Equal("parts-changed", carry.RefuseReason(rec, Ship, new List<uint> { 11, 12, 13, 14 }));
        }

        [Fact]
        public void NothingToCarry_Null()
        {
            Assert.Null(FarWatchRunCarry.Take(null, Ship, Parts, null, true));
            Assert.Null(FarWatchRunCarry.Take(new Recording { RecordingId = "n" }, Ship, Parts, null, true));
            Assert.Null(FarWatchRunCarry.Take(MinedRun(), Ship, new uint[0], null, true));
            Recording voided = MinedRun();
            voided.RunManifestVoided = true;
            Assert.Null(FarWatchRunCarry.Take(voided, Ship, Parts, null, true));
        }

        [Fact]
        public void ACheatDuringTheWatchMarksTheWindow()
        {
            Recording rec = MinedRun();
            FarWatchRunCarry carry = HandOver(rec, OpenDrillWindow());
            carry.NoteFreeInputsCheat(true);
            carry.NoteFreeInputsCheat(false);
            Assert.True(carry.Restore(rec, Ship, Parts, out RouteHarvestWindow window));
            Assert.True(window.FreeInputsCheat);
        }

        [Fact]
        public void SourceGate_TakenBeforeTheVoid_HeldByTheFlight_GivenBackBeforeTheRecorderStarts()
        {
            string toBackground = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Recording", "FlightRecorder.cs")),
                "public void TransitionToBackground(");
            int take = toBackground.IndexOf("TakeRunCarryForFarWatch(v)", StringComparison.Ordinal);
            int voids = toBackground.IndexOf("ApplyRunManifestOnBackgroundTransition(", StringComparison.Ordinal);
            int close = toBackground.IndexOf("CaptureLogisticsAtForcedStop(", StringComparison.Ordinal);
            Assert.True(take >= 0 && voids > take && close > voids);

            string switching = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.SwitchContinuation.cs"));
            Assert.Contains("HoldFarWatchRunCarry();", FarWatchSource.Body(switching, "private void MoveLiveRecorderToBackground("));
            string complete = FarWatchSource.Body(switching, "internal void OnVesselSwitchComplete(Vessel newVessel)");
            Assert.Contains("HoldFarWatchRunCarry();", complete);
            Assert.Contains("DropFarWatchRunCarry(\"another-ship\");", complete);
            Assert.Contains("farWatchRunCarry.NoteReturn(", complete);

            string promote = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.RecorderSession.cs")),
                "internal void PromoteRecordingFromBackground(");
            int back = promote.IndexOf("carry.Restore(promotedRec", StringComparison.Ordinal);
            int start = promote.IndexOf("recorder.StartRecording(isPromotion: true);", StringComparison.Ordinal);
            Assert.True(back >= 0 && start > back);

            string flight = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekFlight.cs"));
            Assert.Contains("DropFarWatchRunCarry(", FarWatchSource.Body(flight, "internal void VoidShipRunManifestForFarWatch("));
            Assert.Contains("DropFarWatchRunCarry(", FarWatchSource.Body(flight, "internal void VoidShipRunManifestForEndSpawnSwitch("));
        }
    }
}
