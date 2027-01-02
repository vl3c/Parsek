using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Characterization and unit tests for ParsekFlightSurfaceCapture: the flag pick-up routing
    /// (foreground recorder, background tree member, nobody), the ground-part retrieval-death
    /// seam, the null guards of the stock handlers, the foreign-transfer append to a member that
    /// went missing, and the slot / ground-part readers on what a headless host can hand them.
    /// </summary>
    [Collection("Sequential")]
    public class SurfaceCaptureUnitTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SurfaceCaptureUnitTests()
        {
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
        }

        // --- builders ---

        private static ParsekFlight Flight(RecordingTree tree)
        {
            var flight = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            flight.activeTree = tree;
            return flight;
        }

        private static RecordingTree Tree(params Recording[] recs)
        {
            var tree = new RecordingTree { Id = "tree-1", TreeName = "Tree One" };
            foreach (var r in recs)
            {
                r.TreeId = tree.Id;
                tree.Recordings[r.RecordingId] = r;
            }
            if (recs.Length > 0)
            {
                tree.RootRecordingId = recs[0].RecordingId;
                tree.ActiveRecordingId = recs[0].RecordingId;
            }
            return tree;
        }

        private static Vessel FakeVessel(uint pid, string name)
        {
            var v = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            v.persistentId = pid;
            v.vesselName = name;
            v.latitude = 1.25;
            v.longitude = 2.5;
            v.altitude = 3.75;
            return v;
        }

        private static FlightRecorder RecordingRecorder(uint pid)
        {
            var recorder = new FlightRecorder();
            recorder.IsRecording = true;
            typeof(FlightRecorder).GetProperty("RecordingVesselId",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).SetValue(recorder, pid);
            return recorder;
        }

        // ================= characterization: flag pick-up =================

        [Fact]
        public void FlagPickUp_NoFlagOrNoPicker_RecordsNothing()
        {
            var flight = Flight(Tree(new Recording { RecordingId = "act" }));
            flight.SurfaceCapture.TryCaptureFlagPickUp(null, 5);
            flight.SurfaceCapture.TryCaptureFlagPickUp(FakeVessel(9, "Flag"), 0);
            Assert.Empty(flight.activeTree.Recordings["act"].SegmentEvents);
            Assert.DoesNotContain(logLines, l => l.Contains("Flag pick-up") || l.Contains("picked up"));
        }

        [Fact]
        public void PickUpOfAFlagThatIsPartOfAShip_IsRefusedWithAMessage()
        {
            var messages = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => messages.Add(m);
            try
            {
                // A flag in the ground is a vessel of its own, of one part.
                Assert.False(FlagPickUp.RefuseAsPartOfShip(1, "Flag One", 9));
                Assert.Empty(messages);
                Assert.DoesNotContain(logLines, l => l.Contains("Flag pick-up refused"));

                Assert.True(FlagPickUp.RefuseAsPartOfShip(2, "Kerbal X", 7));
                Assert.Equal("Flag not taken down: it is part of Kerbal X, and KSP would delete the whole ship with it",
                    Assert.Single(messages));
                Assert.Contains(logLines, l => l.Contains("[INFO][FlagReplay]")
                    && l.Contains("Flag pick-up refused: the flag is part of 'Kerbal X' pid=7 parts=2"));
            }
            finally
            {
                ParsekLog.ScreenMessageSinkForTesting = null;
            }
        }

        [UnityEntryFact]
        public void FlagPlanted_NoSite_DoesNothing()
        {
            Flight(null).SurfaceCapture.OnAfterFlagPlanted(null);
            Assert.DoesNotContain(logLines, l => l.Contains("Flag"));
        }

        // ================= characterization: ground parts =================

        [Fact]
        public void GroundScienceSignals_WithoutAPart_DoNothing()
        {
            var capture = Flight(null).SurfaceCapture;
            capture.OnGroundSciencePartDeployed(null);
            capture.OnGroundSciencePartRemoved(null);
            Assert.Empty(logLines);
        }

        [Fact]
        public void RetrievalDeath_NotAPlacedMember_IsFalseAndConsumesThePendingEntry()
        {
            var rec = new Recording { RecordingId = "r1", VesselPersistentId = 9 };
            var flight = Flight(Tree(rec));
            flight.SurfaceCapture.groundPartRetrievalPending.Add(9);

            Assert.False(flight.SurfaceCapture.IsGroundPartRetrievalDeath(FakeVessel(9, "RTG"), rec));
            Assert.Empty(flight.SurfaceCapture.groundPartRetrievalPending);
        }

        [Fact]
        public void RetrievalDeath_PlacedMember_TrueOnlyWhenTheRemovalWasSeen()
        {
            var parent = new Recording { RecordingId = "kerbal" };
            var member = new Recording { RecordingId = "rtg", VesselPersistentId = 9, ParentBranchPointId = "bp-1" };
            var tree = Tree(parent, member);
            tree.BranchPoints.Add(new BranchPoint { Id = "bp-1", Type = BranchPointType.GroundPartPlaced });
            var flight = Flight(tree);

            // No removal signal and the root part cannot be read: not a retrieval.
            Assert.False(flight.SurfaceCapture.IsGroundPartRetrievalDeath(FakeVessel(9, "RTG"), member));

            flight.SurfaceCapture.groundPartRetrievalPending.Add(9);
            Assert.True(flight.SurfaceCapture.IsGroundPartRetrievalDeath(FakeVessel(9, "RTG"), member));
            // The entry is single-use.
            Assert.False(flight.SurfaceCapture.IsGroundPartRetrievalDeath(FakeVessel(9, "RTG"), member));
        }

        [Fact]
        public void DeployedOnGroundRead_NoVesselOrNoRoot_IsUnknown()
        {
            Assert.Null(ParsekFlightSurfaceCapture.TryReadDeployedOnGroundCore(null));
            Assert.Null(ParsekFlightSurfaceCapture.TryReadDeployedOnGroundCore(FakeVessel(9, "RTG")));
        }

        // ================= characterization: foreign inventory =================

        [Fact]
        public void ForeignTransferAppend_MemberMissing_RecordsNothing()
        {
            var tree = Tree(new Recording { RecordingId = "act" });
            tree.BackgroundMap[8] = "gone";
            var flight = Flight(tree);
            var transfer = new SegmentEvent { ut = 10, type = SegmentEventType.PartRemoved };

            flight.SurfaceCapture.AppendForeignTransfer(FakeVessel(9, "Box"), transfer);
            flight.SurfaceCapture.AppendForeignTransfer(FakeVessel(8, "Crate"), transfer);

            Assert.Contains(logLines, l => l.Contains("[WARN][Flight]")
                && l.Contains("Foreign inventory transfer: cargo partner vesselPid=9 lost its member recording before the append, nothing recorded"));
            Assert.Contains(logLines, l => l.Contains("[WARN][Flight]")
                && l.Contains("cargo partner vesselPid=8 lost its member recording"));
        }

        [Fact]
        public void SlotKey_PacksThePartPidAboveTheSlot()
        {
            Assert.Equal(1L << 20, ParsekFlightSurfaceCapture.ForeignInventorySlotKey(1, 0));
            Assert.Equal((1L << 20) ^ 3, ParsekFlightSurfaceCapture.ForeignInventorySlotKey(1, 3));
            Assert.Equal(((long)uint.MaxValue << 20) ^ 1, ParsekFlightSurfaceCapture.ForeignInventorySlotKey(uint.MaxValue, 1));
            Assert.NotEqual(ParsekFlightSurfaceCapture.ForeignInventorySlotKey(2, 0),
                ParsekFlightSurfaceCapture.ForeignInventorySlotKey(1, 0));
        }

        [Fact]
        public void SlotReaders_NoModule_ReadNothing()
        {
            ParsekFlightSurfaceCapture.ReadLiveSlot(null, 2, out string name, out int quantity);
            Assert.Null(name);
            Assert.Equal(0, quantity);

            Assert.False(ParsekFlightSurfaceCapture.TryReadSavedSlotCore(null, 2, out string savedName, out int savedQuantity));
            Assert.Null(savedName);
            Assert.Equal(0, savedQuantity);
        }

        // ================= extracted helpers =================

        [Fact]
        public void ActiveTreeRecording_ResolvesOrNull()
        {
            var act = new Recording { RecordingId = "act" };
            var tree = Tree(act);
            Assert.Same(act, ParsekFlightSurfaceCapture.TryGetActiveTreeRecording(tree));
            Assert.Null(ParsekFlightSurfaceCapture.TryGetActiveTreeRecording(null));
            tree.ActiveRecordingId = "";
            Assert.Null(ParsekFlightSurfaceCapture.TryGetActiveTreeRecording(tree));
            tree.ActiveRecordingId = "gone";
            Assert.Null(ParsekFlightSurfaceCapture.TryGetActiveTreeRecording(tree));
        }

        [Fact]
        public void CreatedVesselTreeMember_BackgroundOrTheActiveRecordingsVessel()
        {
            var act = new Recording { RecordingId = "act", VesselPersistentId = 5 };
            var tree = Tree(act);
            tree.BackgroundMap[7] = "bg";
            Assert.True(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, act, 7));
            Assert.True(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, act, 5));
            Assert.False(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, null, 5));
            Assert.False(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, act, 9));
            Assert.False(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, act, 0));
            Assert.False(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(null, act, 5));
        }

        [Fact]
        public void CreatedVesselTreeMember_PidZeroIsNeverAMemberEvenWhenSomethingCarriesZero()
        {
            // A zero created pid is refused by its own check, not only by a miss: here both
            // membership arms would match a zero (a background entry keyed 0 and an active
            // recording whose vessel pid is still 0).
            var act = new Recording { RecordingId = "act", VesselPersistentId = 0 };
            var tree = Tree(act);
            tree.BackgroundMap[0] = "bg-zero";
            Assert.False(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, act, 0));
            Assert.False(ParsekFlightSurfaceCapture.IsCreatedVesselTreeMember(tree, null, 0));
        }

        private static SegmentEvent PickUpEvent() =>
            FlagPickUp.BuildEvent(42.5, "Mun", 1, 2, 3, "Flag One");

        [Fact]
        public void FlagPickUpRoute_ForegroundRecorderWithTree_GoesOnTheActiveRecording()
        {
            var act = new Recording { RecordingId = "act", VesselPersistentId = 5 };
            var flight = Flight(Tree(act));
            flight.recorder = RecordingRecorder(5);

            flight.SurfaceCapture.RouteFlagPickUp(PickUpEvent(), 5, "Flag One", "Mun", 42.5);

            var evt = Assert.Single(act.SegmentEvents);
            Assert.Equal(SegmentEventType.FlagPickedUp, evt.type);
            Assert.Empty(flight.recorder.SegmentEvents);
            Assert.Contains(logLines, l => l.Contains("[INFO][Flight]")
                && l.Contains("Flag pick-up captured (foreground recorder pid=5 rec=act): 'Flag One' on Mun ut=42.5"));
        }

        [Fact]
        public void FlagPickUpRoute_ForegroundRecorderWithoutTreeRecording_StaysInTheBuffer()
        {
            var tree = Tree(new Recording { RecordingId = "act", VesselPersistentId = 5 });
            tree.ActiveRecordingId = "gone";
            var flight = Flight(tree);
            flight.recorder = RecordingRecorder(5);

            flight.SurfaceCapture.RouteFlagPickUp(PickUpEvent(), 5, "Flag One", "?", 42.5);

            Assert.Single(flight.recorder.SegmentEvents);
            // The line names the active id even though the event went to the buffer.
            Assert.Contains(logLines, l => l.Contains("Flag pick-up captured (foreground recorder pid=5 rec=gone): 'Flag One' on ? ut=42.5"));

            var noTree = Flight(null);
            noTree.recorder = RecordingRecorder(5);
            noTree.SurfaceCapture.RouteFlagPickUp(PickUpEvent(), 5, "Flag One", "Mun", 42.5);
            Assert.Single(noTree.recorder.SegmentEvents);
            Assert.Contains(logLines, l => l.Contains("Flag pick-up captured (foreground recorder pid=5 rec=(recorder buffer)): 'Flag One' on Mun ut=42.5"));
        }

        [Fact]
        public void FlagPickUpRoute_BackgroundTreeMember_GoesOnItsRecording()
        {
            var act = new Recording { RecordingId = "act", VesselPersistentId = 5 };
            var bg = new Recording { RecordingId = "bg", VesselPersistentId = 7 };
            var tree = Tree(act, bg);
            tree.BackgroundMap[7] = "bg";
            var flight = Flight(tree);
            // A recorder on another vessel, or one that is not recording, does not own the picker.
            flight.recorder = RecordingRecorder(7);
            flight.recorder.IsRecording = false;

            flight.SurfaceCapture.RouteFlagPickUp(PickUpEvent(), 7, "Flag One", "Mun", 42.5);

            Assert.Single(bg.SegmentEvents);
            Assert.Empty(act.SegmentEvents);
            Assert.Empty(flight.recorder.SegmentEvents);
            Assert.Contains(logLines, l => l.Contains("Flag pick-up captured (background tree member pid=7 rec=bg): 'Flag One' ut=42.5"));
        }

        [Fact]
        public void FlagPickUpRoute_NoOwner_IsNotRecorded()
        {
            var tree = Tree(new Recording { RecordingId = "act", VesselPersistentId = 5 });
            tree.BackgroundMap[7] = "missing";
            var flight = Flight(tree);
            flight.recorder = RecordingRecorder(5);

            flight.SurfaceCapture.RouteFlagPickUp(PickUpEvent(), 7, "Flag One", "Mun", 42.5);
            Flight(null).SurfaceCapture.RouteFlagPickUp(PickUpEvent(), 7, "Flag Two", "Mun", 42.5);

            Assert.Contains(logLines, l => l.Contains("[VERBOSE][Flight]")
                && l.Contains("Flag 'Flag One' picked up by pid=7 but no foreground or background recording owns the kerbal")
                && l.Contains("recorderPid=5, hasTree=True"));
            Assert.Contains(logLines, l => l.Contains("Flag 'Flag Two' picked up by pid=7")
                && l.Contains("recorderPid=0, hasTree=False"));
            Assert.Empty(flight.recorder.SegmentEvents);
        }

        [Fact]
        public void PriorSlotReading_RecordedReadingElseUnknown()
        {
            var capture = Flight(null).SurfaceCapture;
            capture.foreignInventorySlotReadings[ParsekFlightSurfaceCapture.ForeignInventorySlotKey(11, 2)] =
                new KeyValuePair<string, int>("evaRepairKit", 3);

            capture.ResolvePriorSlotReading(null, 11, 2, out string name, out int? quantity);
            Assert.Equal("evaRepairKit", name);
            Assert.Equal(3, quantity);

            // No reading and no saved state to fall back on.
            capture.ResolvePriorSlotReading(null, 11, 1, out string unknownName, out int? unknownQuantity);
            Assert.Null(unknownName);
            Assert.Null(unknownQuantity);
        }
    }
}
