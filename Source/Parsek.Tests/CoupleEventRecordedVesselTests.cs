using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;
using static Parsek.Tests.BackgroundRecorderCharacterizationSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// What a couple event does to the flown recording, by which side of it is the recorded
    /// vessel (todo TWO-OTHER-SHIPS-DOCK-ENDS-RECORDING). Drives the real OnPartCouple with stub
    /// vessels and parts.
    /// </summary>
    [Collection("Sequential")]
    public class CoupleEventRecordedVesselTests : IDisposable
    {
        private const uint KerbalPid = 6001u;
        private const uint TugPid = 6002u;
        private const uint StationPid = 6003u;
        private readonly Planetarium savedPlanetarium;
        private readonly List<string> logLines = new List<string>();

        public CoupleEventRecordedVesselTests()
        {
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            savedPlanetarium = InstallPlanetarium(500.0);
        }

        public void Dispose()
        {
            Planetarium.fetch = savedPlanetarium;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static ParsekFlight Host()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            // The collection fields the constructor would have made.
            foreach (FieldInfo f in typeof(ParsekFlight).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.FieldType.IsGenericType && !f.FieldType.IsAbstract && f.GetValue(host) == null
                    && (f.FieldType.GetGenericTypeDefinition() == typeof(HashSet<>)
                        || f.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>)
                        || f.FieldType.GetGenericTypeDefinition() == typeof(List<>)))
                    f.SetValue(host, Activator.CreateInstance(f.FieldType));
            }
            return host;
        }

        private static RecordingTree Tree()
        {
            var tree = new RecordingTree { Id = "couple-tree", ActiveRecordingId = "kerbal", RootRecordingId = "kerbal" };
            tree.AddOrReplaceRecording(new Recording
            { RecordingId = "kerbal", TreeId = tree.Id, VesselName = "Bob", VesselPersistentId = KerbalPid, ExplicitStartUT = 400.0 });
            tree.AddOrReplaceRecording(new Recording
            { RecordingId = "tug", TreeId = tree.Id, VesselName = "Tug", VesselPersistentId = TugPid, ExplicitStartUT = 400.0 });
            tree.AddOrReplaceRecording(new Recording
            { RecordingId = "station", TreeId = tree.Id, VesselName = "Station", VesselPersistentId = StationPid, ExplicitStartUT = 400.0 });
            tree.BackgroundMap[TugPid] = "tug";
            tree.BackgroundMap[StationPid] = "station";
            return tree;
        }

        private static Part Port(uint partPid, Vessel vessel)
        {
            Part p = Alive<Part>();
            p.persistentId = partPid;
            p.vessel = vessel;
            var modules = (PartModuleList)FormatterServices.GetUninitializedObject(typeof(PartModuleList));
            typeof(PartModuleList).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(modules, new List<PartModule>());
            typeof(Part).GetField("modules", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, modules);
            return p;
        }

        private static GameEvents.FromToAction<Part, Part> TugDocksIntoStation()
            => Couple(TugPid, StationPid);

        private static GameEvents.FromToAction<Part, Part> Couple(uint fromPid, uint toPid)
        {
            CelestialBody body = Body("Kerbin", true, 70000.0);
            return new GameEvents.FromToAction<Part, Part>(
                Port(1u, Vessel(fromPid, true, body)), Port(2u, Vessel(toPid, true, body)));
        }

        private static ParsekFlight StoppedKerbalHost()
        {
            ParsekFlight host = Host();
            host.activeTree = Tree();
            host.recorder = KerbalRecorder();
            typeof(FlightRecorder).GetProperty("CaptureAtStop")
                .SetValue(host.recorder, new Recording { VesselName = "Bob" });
            return host;
        }

        private static FlightRecorder KerbalRecorder()
        {
            var recorder = new FlightRecorder();
            typeof(FlightRecorder).GetProperty("RecordingVesselId").SetValue(recorder, KerbalPid);
            return recorder;
        }

        [UnityEntryFact]
        public void TwoOtherVesselsDock_RecorderAlreadyStopped_ArmsNoDockMerge()
        {
            ParsekFlight host = StoppedKerbalHost();

            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());

            Assert.False(host.pendingTreeDockMerge,
                $"dock merge armed: merged={host.pendingDockMergedPid} absorbed={host.pendingDockAbsorbedPid}");
        }

        [UnityEntryFact]
        public void TwoOtherVesselsDock_DoesNotEndTheFlownRecordingAsDocked()
        {
            ParsekFlight host = StoppedKerbalHost();
            RecordingTree tree = host.activeTree;

            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());
            // The next Update. The recorder restart at its tail needs a live game; what is
            // written into the tree before it is what matters.
            Exception tail = Record.Exception(() => host.SplitBrancher.HandleTreeDockMerge());

            Assert.True(tree.Recordings["kerbal"].TerminalStateValue != TerminalState.Docked
                    && tree.ActiveRecordingId == "kerbal",
                $"kerbal terminal={tree.Recordings["kerbal"].TerminalStateValue} "
                + $"station terminal={tree.Recordings["station"].TerminalStateValue} "
                + $"tug terminal={tree.Recordings["tug"].TerminalStateValue?.ToString() ?? "null"} "
                + $"activeRecordingPid={tree.Recordings[tree.ActiveRecordingId].VesselPersistentId} "
                + $"tugStillBackground={tree.BackgroundMap.ContainsKey(TugPid)} tail={tail?.GetType().Name}");
        }

        [UnityEntryFact]
        public void TwoOtherVesselsDock_WhileRecording_LeavesTheRecorderRunning()
        {
            ParsekFlight host = Host();
            host.activeTree = Tree();
            host.recorder = KerbalRecorder();
            host.recorder.IsRecording = true;

            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());

            Assert.True(host.recorder.IsRecording);
            Assert.False(host.pendingTreeDockMerge);
            Assert.Empty(host.dockingInProgress);
            Assert.Contains(logLines, l => l.Contains("[Flight]") && l.Contains(
                "onPartCouple: neither ship is the recorded vessel (fromPid=6002, toPid=6003, recordedPid=6001)"));
        }

        // The mirrors: the recorded vessel is one side of the couple, so the merge is armed.
        [UnityEntryFact]
        public void RecordedVesselIsAbsorbed_StillArmsTheMerge()
        {
            ParsekFlight host = StoppedKerbalHost();

            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, StationPid));

            Assert.True(host.pendingTreeDockMerge);
            Assert.Equal(StationPid, host.pendingDockMergedPid);
            Assert.Equal(KerbalPid, host.pendingDockAbsorbedPid);
        }

        // A couples into B and B into C in one frame: the pending merge follows to C, though
        // the recorded vessel is no side of the second couple.
        [UnityEntryFact]
        public void SecondCoupleWhileAMergeIsPending_StillMovesTheMerge()
        {
            ParsekFlight host = StoppedKerbalHost();

            host.SplitBrancher.OnPartCouple(Couple(KerbalPid, TugPid));
            Assert.Equal(TugPid, host.pendingDockMergedPid);
            host.SplitBrancher.OnPartCouple(TugDocksIntoStation());

            Assert.True(host.pendingTreeDockMerge);
            Assert.Equal(StationPid, host.pendingDockMergedPid);
        }

        [Theory]
        [InlineData(2u, 3u, 1u, true)]
        [InlineData(1u, 3u, 1u, false)]   // the recorded vessel is absorbed
        [InlineData(2u, 1u, 1u, false)]   // the recorded vessel absorbs
        [InlineData(3u, 3u, 1u, false)]   // already on one vessel: the sides cannot be told apart
        [InlineData(0u, 3u, 1u, false)]
        [InlineData(2u, 0u, 1u, false)]
        [InlineData(2u, 3u, 0u, false)]
        public void IsCoupleBetweenOtherVessels_NeedsTwoKnownOtherShips(
            uint from, uint to, uint recorded, bool expected)
        {
            Assert.Equal(expected, ParsekFlight.IsCoupleBetweenOtherVessels(from, to, recorded));
        }
    }
}
