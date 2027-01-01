using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Logistics;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// The record of mining and the run manifest at the stops that build no capture: a forced stop
    /// (a commit by a vessel switch or a scene exit), a hand-over to the background and a save made
    /// while the recorder runs (todo MINER-ROUTE-NOT-OFFERED).
    /// </summary>
    [Collection("Sequential")]
    public class ForcedStopMiningRecordTests : IDisposable
    {
        private const uint VesselPid = 42;
        private const uint TankPid = 100;
        private const uint ForeignPid = 200;

        private readonly List<string> logLines = new List<string>();
        private readonly Planetarium savedPlanetarium;

        public ForcedStopMiningRecordTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            FlightRecorder.StopUTProviderForTesting = () => 500.0;
            savedPlanetarium = InstallPlanetarium(500.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = savedPlanetarium;
            FlightRecorder.StopUTProviderForTesting = null;
            Patches.PhysicsFramePatch.ActiveRecorder = null;
            ResourceTransferability.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static FieldInfo Field(Type type, string name)
        {
            FieldInfo f = type.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.True(f != null, "field not found: " + name);
            return f;
        }

        private static Dictionary<string, ResourceAmount> Ore(double amount)
            => new Dictionary<string, ResourceAmount>
            {
                ["Ore"] = new ResourceAmount { amount = amount, maxAmount = 300.0 }
            };

        private static RouteHarvestWindow Window(double startUT, double startOre)
            => RouteHarvestCapture.OpenWindow(
                startUT, Ore(startOre), "Minmus", 1.0, 2.0, 3.0, (int)global::Vessel.Situations.LANDED,
                new List<string> { "100:ModuleResourceHarvester:Drill" }, atRecordingStart: false);

        private static RouteRunCargoManifest StartOnly(double ore, params uint[] pids)
            => new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(pids),
                StartTransportResources = Ore(ore)
            };

        // One closed window (Ore 0 to 40) and one still open since UT 300 at Ore 40.
        private static FlightRecorder MiningRecorder(RouteRunCargoManifest manifest = null)
        {
            var rec = new FlightRecorder { IsRecording = true };
            Patches.PhysicsFramePatch.ActiveRecorder = rec;
            RouteHarvestWindow closed = Window(100.0, 0.0);
            RouteHarvestCapture.CloseWindow(closed, 200.0, Ore(40.0), atRecordingStop: false);
            RouteHarvestWindow open = Window(300.0, 40.0);
            var windows = (List<RouteHarvestWindow>)Field(typeof(FlightRecorder), "recorderHarvestWindows").GetValue(rec);
            windows.Add(closed);
            windows.Add(open);
            Field(typeof(FlightRecorder), "openHarvestWindow").SetValue(rec, open);
            Field(typeof(FlightRecorder), "pendingRouteRunManifest").SetValue(rec, manifest);
            return rec;
        }

        private static Part TankPart(uint pid, double ore)
        {
            Part p = Alive<Part>();
            p.persistentId = pid;
            var list = new PartResourceList(p);
            var res = (PartResource)FormatterServices.GetUninitializedObject(typeof(PartResource));
            res.resourceName = "Ore";
            res.amount = ore;
            res.maxAmount = 300.0;
            list.dict.Add(1, res);
            Field(typeof(Part), "_resources").SetValue(p, list);
            return p;
        }

        private static void Capture(FlightRecorder rec, Vessel vessel, bool legEnds, string trigger = "forced-stop")
        {
            MethodInfo m = typeof(FlightRecorder).GetMethod("CaptureLogisticsAtForcedStop",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(m);
            m.Invoke(rec, new object[] { vessel, 500.0, legEnds, trigger });
        }

        private static Vessel MiningShip(params Part[] parts)
        {
            Vessel v = BackgroundRecorderCharacterizationSupport.Vessel(VesselPid, alive: true, body: null);
            v.parts = new List<Part>(parts);
            return v;
        }

        // catches: the open window lost at a commit, or its end read off the whole vessel's
        // manifest where the run manifest wants only the parts the leg started with.
        [Fact]
        public void LegEnds_ReadableVessel_ClosesTheOpenWindowAndCompletesTheManifest()
        {
            FlightRecorder rec = MiningRecorder(StartOnly(0.0, TankPid));

            Capture(rec, MiningShip(TankPart(TankPid, 90.0), TankPart(ForeignPid, 7.0)), legEnds: true);

            Recording kept = rec.LogisticsAtForcedStop;
            Assert.NotNull(kept);
            Assert.Equal(2, kept.RouteHarvestWindows.Count);
            RouteHarvestWindow last = kept.RouteHarvestWindows[1];
            Assert.Equal(500.0, last.EndUT);
            Assert.True(last.ClosedAtRecordingStop);
            Assert.Equal(97.0, last.EndTransportResources["Ore"].amount);
            Assert.True(kept.RouteRunManifest.IsComplete);
            Assert.Equal(90.0, kept.RouteRunManifest.EndTransportResources["Ore"].amount);
            Assert.Contains(logLines, l => l.Contains("[Recorder]")
                && l.Contains("Harvest window closed:") && l.Contains("trigger=forced-stop"));
            Assert.Contains(logLines, l => l.Contains("[Recorder]")
                && l.Contains("Route bookkeeping kept at forced-stop:")
                && l.Contains("harvestWindows=2 runManifest=complete"));
        }

        // catches: a leg that goes on (in the background, or as the same recording in the next
        // scene) given an end it did not have.
        [Fact]
        public void LegGoesOn_KeepsTheWindowsAndNoManifestEnd()
        {
            FlightRecorder rec = MiningRecorder(StartOnly(0.0, TankPid));

            Capture(rec, MiningShip(TankPart(TankPid, 90.0)), legEnds: false, trigger: "background-transition");

            Assert.Equal(2, rec.LogisticsAtForcedStop.RouteHarvestWindows.Count);
            Assert.Null(rec.LogisticsAtForcedStop.RouteRunManifest);
            Assert.Contains(logLines, l => l.Contains("Route bookkeeping kept at background-transition:")
                && l.Contains("harvestWindows=2 runManifest=none"));
        }

        // catches: a window with an end nobody measured, and an end from an earlier stop of a
        // resumed recording standing for this one.
        [Fact]
        public void ForceStop_VesselGone_KeepsTheClosedWindowDropsTheOpenOneAndTheStaleEnd()
        {
            RouteRunCargoManifest manifest = StartOnly(0.0, TankPid);
            manifest.EndTransportResources = Ore(12.0);
            manifest.EndCaptured = true;
            FlightRecorder rec = MiningRecorder(manifest);

            rec.ForceStop();

            Recording kept = rec.LogisticsAtForcedStop;
            Assert.Single(kept.RouteHarvestWindows);
            Assert.Equal(200.0, kept.RouteHarvestWindows[0].EndUT);
            Assert.False(kept.RouteRunManifest.EndCaptured);
            Assert.Null(kept.RouteRunManifest.EndTransportResources);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("[Recorder]")
                && l.Contains("Harvest window dropped:") && l.Contains("trigger=forced-stop"));
        }

        [Fact]
        public void ForceStop_NothingMinedAndNoManifest_KeepsNothing()
        {
            var rec = new FlightRecorder { IsRecording = true };
            Patches.PhysicsFramePatch.ActiveRecorder = rec;

            rec.ForceStop();

            Assert.Null(rec.LogisticsAtForcedStop);
            Assert.DoesNotContain(logLines, l => l.Contains("Route bookkeeping kept"));
        }

        // An empty tank at the end is a measured end: null is how the codec stores it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ManifestEnd_EmptyTanks_IsStoredAsNull(bool measured)
        {
            var logistics = new Recording();
            RouteProofCapture.CompleteRunCargoManifestAtForcedStop(
                logistics, StartOnly(0.0, TankPid), measured, new Dictionary<string, ResourceAmount>());

            Assert.Equal(measured, logistics.RouteRunManifest.EndCaptured);
            Assert.Null(logistics.RouteRunManifest.EndTransportResources);
        }

        // catches: the flush reading only the capture, which a forced stop does not build.
        [Fact]
        public void FlushAfterAForcedStop_PutsTheMiningRecordOnTheTreeRecording()
        {
            var treeRec = new Recording { RecordingId = "rec_miner", VesselPersistentId = VesselPid };
            var tree = new RecordingTree { Id = "t1", RootRecordingId = "rec_miner", ActiveRecordingId = "rec_miner" };
            tree.Recordings[treeRec.RecordingId] = treeRec;
            FlightRecorder rec = MiningRecorder(StartOnly(0.0, TankPid));
            rec.ActiveTree = tree;
            Capture(rec, MiningShip(TankPart(TankPid, 90.0)), legEnds: true);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.FlushRecorderToTreeRecording(rec, tree);

            Assert.Equal(2, treeRec.RouteHarvestWindows.Count);
            Assert.True(treeRec.RouteRunManifest.IsComplete);
        }

        // catches: a quicksave without the mining record, or one that closes the running
        // recorder's own window, or the later stop adding the same window a second time.
        [Fact]
        public void SaveThenStop_WritesTheClosedWindowOnceAndLeavesTheRecorderOpen()
        {
            var treeRec = new Recording { RecordingId = "rec_miner", VesselPersistentId = VesselPid };
            var tree = new RecordingTree { Id = "t1", RootRecordingId = "rec_miner", ActiveRecordingId = "rec_miner" };
            tree.Recordings[treeRec.RecordingId] = treeRec;
            FlightRecorder rec = MiningRecorder();
            rec.ActiveTree = tree;
            object open = Field(typeof(FlightRecorder), "openHarvestWindow").GetValue(rec);

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            Field(typeof(ParsekFlight), "activeTree").SetValue(host, tree);
            Field(typeof(ParsekFlight), "recorder").SetValue(host, rec);
            host.FlushRecorderIntoActiveTreeForSerialization();

            // No live vessel here: the open window is left out, the closed one is saved.
            Assert.Single(treeRec.RouteHarvestWindows);
            Assert.Same(open, Field(typeof(FlightRecorder), "openHarvestWindow").GetValue(rec));
            Assert.NotSame(
                ((List<RouteHarvestWindow>)Field(typeof(FlightRecorder), "recorderHarvestWindows").GetValue(rec))[0],
                treeRec.RouteHarvestWindows[0]);

            Capture(rec, MiningShip(TankPart(TankPid, 90.0)), legEnds: true);
            host.FlushRecorderToTreeRecording(rec, tree);

            Assert.Equal(new[] { 100.0, 300.0 }, treeRec.RouteHarvestWindows.Select(w => w.StartUT).ToArray());
        }

        // catches: MergeHarvestWindowsInto touching a recording that mined nothing.
        [Fact]
        public void MergeHarvestWindowsInto_NothingToMerge_LeavesTheTarget()
        {
            var target = new Recording { RecordingId = "r" };
            Assert.False(ParsekFlight.MergeHarvestWindowsInto(target, null, "recorder", "test"));
            Assert.False(ParsekFlight.MergeHarvestWindowsInto(
                target, new List<RouteHarvestWindow>(), "recorder", "test"));
            Assert.Null(target.RouteHarvestWindows);
        }
    }
}
