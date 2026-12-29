using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// BonVoyage: a drive of an unloaded ship is logged and becomes part of the timeline with the next
    /// visit to the ship (docs/dev/mod-compatibility-notes.md, "BonVoyage").
    /// </summary>
    [Collection("Sequential")]
    public class AwayDriveTests : IDisposable
    {
        private const string Ship = "aaaaaaaa000000000000000000000001";
        private const string OtherShip = "aaaaaaaa000000000000000000000002";
        private const uint Pid = 4242;
        private readonly List<string> logLines = new List<string>();

        public AwayDriveTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            EffectiveState.ResetCachesForTesting();
            AwayDriveLog.ResetForTesting();
            BonVoyageBridge.ResetForTesting();
            BonVoyageBridge.UTOverrideForTesting = null;
        }

        // ------------------------------------------------------------------ builders

        // East along the equator, 0.01 degree is about 105 m on Kerbin.
        private static AwayDrivePoint At(double ut, double lon, double alt = 70.0)
            => new AwayDrivePoint { UT = ut, Latitude = 0.0, Longitude = lon, Altitude = alt, Clearance = 0.7 };

        private static AwayDrive Logged(string guid, params AwayDrivePoint[] points)
        {
            AwayDrive drive = AwayDriveLog.FindOrAdd(guid, Pid, "Kerbin");
            drive.Points.AddRange(points);
            return drive;
        }

        private static TrajectoryPoint Sample(double ut, double lon) => new TrajectoryPoint
        {
            ut = ut, latitude = 0.0, longitude = lon, altitude = 70.0, bodyName = "Kerbin",
            rotation = Quaternion.identity, funds = 1000.0, recordedGroundClearance = 0.7
        };

        private static TrackSection Parked(params TrajectoryPoint[] frames) => new TrackSection
        {
            environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
            startUT = frames[0].ut, endUT = frames[frames.Length - 1].ut, frames = frames.ToList(),
            checkpoints = new List<OrbitSegment>(), source = TrackSectionSource.Active
        };

        // Root rotated so that the control part's up axis is body-fixed +Z, east at longitude 0.
        private static ConfigNode Rover()
        {
            var ship = new ConfigNode("VESSEL");
            ship.AddValue("ref", "77");
            ConfigNode part = ship.AddNode("PART");
            part.AddValue("name", "probeCoreCube");
            part.AddValue("uid", "77");
            part.AddValue("persistentId", "100000");
            part.AddValue("rotation", "0.70710678,0,0,0.70710678");
            part.AddValue("crew", "Jebediah Kerman");
            return ship;
        }

        private static Recording Stay(string id, double from, double to, double lon)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = "tree", VesselName = "Rover", RecordedVesselName = "Rover", VesselPersistentId = Pid,
                RecordedVesselGuid = Ship, GhostVisualSnapshot = Rover(), VesselSnapshot = Rover(),
                ExplicitStartUT = from, ExplicitEndUT = to, TerminalStateValue = TerminalState.Landed
            };
            rec.TrackSections.Add(Parked(Sample(from, lon), Sample(to, lon)));
            rec.Points.Add(Sample(from, lon));
            rec.Points.Add(Sample(to, lon));
            return rec;
        }

        private static RecordingTree CommittedStay()
        {
            var tree = new RecordingTree { Id = "tree", TreeName = "Rover", RootRecordingId = "stay" };
            tree.AddOrReplaceRecording(Stay("stay", 100, 200, 10.0));
            Assert.True(TreeCommitService.CommitTree(tree));
            return RecordingStore.FindCommittedTreeById("tree");
        }

        /// <summary>The player flies the committed rover on, as the Tracking Station's Fly records it.</summary>
        private static RecordingTree Visit(RecordingTree committed, double from, double to, double lon)
        {
            RecordingTree live = RecordingTree.DeepClone(committed);
            Recording visit = Stay("visit", from, to, lon);
            visit.SwitchSegmentSessionId = "session";
            visit.PartEvents.Add(new PartEvent { ut = from, partPersistentId = 100000, eventType = PartEventType.LightOn });
            visit.PartEvents.Add(new PartEvent { ut = to, partPersistentId = 100000, eventType = PartEventType.LightOff });
            visit.ParentBranchPointId = "switch";
            live.Recordings["stay"].ChildBranchPointId = "switch";
            live.BranchPoints.Add(new BranchPoint
            {
                Id = "switch", UT = from, Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { "stay" }, ChildRecordingIds = new List<string> { "visit" }
            });
            live.AddOrReplaceRecording(visit);
            live.ActiveRecordingId = "visit";
            return live;
        }

        // ------------------------------------------------------------------ the log

        [Fact]
        public void Samples_KeepTheCornersTheStopsAndTheNewestPlace()
        {
            var drive = new AwayDrive { Guid = Ship, BodyName = "Kerbin" };
            AwayDrivePoint? Corner(int k) => k <= 4 ? At(0, k * 0.1) : (AwayDrivePoint?)null;
            drive.AddSample(At(100, 0.0), 0, 1000, Corner);
            drive.AddSample(At(110, 0.05), 500, 1000, Corner);
            // Time warp: three corners behind it at once, each at the time it was passed.
            drive.AddSample(At(210, 0.35), 3500, 1000, Corner);
            Assert.Equal(new[] { 100.0, 126.666, 160.0, 193.333, 210.0 }, drive.Points.Select(p => Math.Floor(p.UT * 1000) / 1000));
            // Night: it stands, and the two ends of the stop stay.
            drive.AddSample(At(300, 0.35), 3500, 1000, Corner);
            drive.AddSample(At(400, 0.35), 3500, 1000, Corner);
            drive.AddSample(At(410, 0.36), 3600, 1000, Corner);
            drive.AddSample(At(420, 0.37), 3700, 1000, Corner);
            Assert.Equal(new[] { 210.0, 400.0, 420.0 }, drive.Points.Skip(4).Select(p => p.UT));
            // The same step seen twice adds nothing.
            drive.AddSample(At(420, 0.37), 3700, 1000, Corner);
            Assert.Equal(7, drive.Points.Count);
        }

        [Fact]
        public void ALoadBackInTime_ForgetsTheLaterDrive()
        {
            Logged(Ship, At(100, 0), At(200, 0.1), At(300, 0.2));
            Logged(OtherShip, At(250, 0), At(260, 0.1));
            AwayDriveLog.DropAfter(200, "test");
            Assert.Equal(new[] { 100.0, 200.0 }, AwayDriveLog.Find(Ship).Points.Select(p => p.UT));
            Assert.Null(AwayDriveLog.Find(OtherShip));
        }

        [Fact]
        public void TheLog_GoesWithTheWorld()
        {
            foreach (LoadKind kind in Enum.GetValues(typeof(LoadKind)))
                Assert.Equal(kind == LoadKind.Cold ? LoadReconcileAction.Save : LoadReconcileAction.ReconcileAtCutoff,
                    LoadReconcilePolicy.Decide(kind, LoadStateCategory.AwayDrives).Action);
        }

        // catches: save A with an order and a drive, F9 or the Load menu to an older save, then A again:
        // the drive starting too late on the replay, the visit that gave the order dropped.
        [Fact]
        public void AnOlderSaveLoadedInBetween_LosesNothingOfTheNewer()
        {
            Assert.Equal(EarlyLoadKind.Cold, LoadReconcilePolicy.ClassifyEarly(true, false, false, false,
                saveFileLoadPending: true, revertPending: false));
            ConfigNode older = Saved();
            AwayDriveLog.NoteOrderChange(Ship, 7, 90);
            Logged(Ship, At(100, 0), At(200, 0.1), At(300, 0.2));
            ConfigNode newer = Saved();

            Loaded(older);
            Assert.Equal(0, AwayDriveLog.Count);
            Assert.False(AwayDriveLog.OrderChangedSince(Ship, 7, 0));
            // Another way driven in the older world is no part of the newer one.
            Logged(Ship, At(100, 0), At(150, 0.5));
            Loaded(newer);
            Assert.Equal(new[] { 100.0, 200.0, 300.0 }, AwayDriveLog.Find(Ship).Points.Select(p => p.UT));
            Assert.True(AwayDriveLog.OrderChangedSince(Ship, 7, 80));

            ConfigNode Saved()
            {
                var node = new ConfigNode();
                AwayDriveLog.SaveInto(node);
                return node;
            }
            void Loaded(ConfigNode node)
                => AwayDriveLog.Replace(AwayDriveLog.LoadFrom(node), AwayDriveLog.LoadOrdersFrom(node), "test");
        }

        [Fact]
        public void AnUnreadablePoint_IsLeftOut()
        {
            Logged(Ship, At(100, 0), At(200, 0.1));
            var node = new ConfigNode("SCENARIO");
            AwayDriveLog.SaveInto(node);
            node.GetNode(AwayDriveLog.NodeName).GetNode(AwayDriveLog.EntryNodeName).AddValue("p", "300 oops 0 0 0");
            AwayDrive back = Assert.Single(AwayDriveLog.LoadFrom(node));
            Assert.Equal(2, back.Points.Count);
            Assert.Contains(logLines, l => l.Contains("[AwayDrive]") && l.Contains("skipped 1 unreadable"));
        }

        // ------------------------------------------------------------------ a drive before a visit

        // The commit of the visit adds the drive between the two, and the committed stay is not changed.
        [Fact]
        public void AVisitAfterADrive_RecordsTheDriveBetweenTheTwo()
        {
            RecordingTree committed = CommittedStay();
            Recording stay = committed.Recordings["stay"];
            Logged(Ship, At(210, 10.0), At(400, 10.2), At(600, 10.4));
            Assert.True(TreeCommitService.CommitTree(Visit(committed, 1000, 1100, 10.4)));

            RecordingTree after = RecordingStore.FindCommittedTreeById("tree");
            Assert.Equal(3, after.Recordings.Count);
            Assert.Equal(200, after.Recordings["stay"].EndUT);
            Assert.Equal(2, after.Recordings["stay"].Points.Count);
            Recording drive = after.Recordings.Values.Single(r => r.RecordingId != "stay" && r.RecordingId != "visit");
            // No time without the rover: it stands from the end of the stay to the drive, and on to the visit.
            Assert.Equal(200, drive.StartUT);
            Assert.Equal(1000, drive.EndUT);
            Assert.Equal(new[] { 200.0, 209.0, 210.0, 400.0, 600.0, 1000.0 }, drive.Points.Select(p => p.ut));
            Assert.Equal(new[] { 10.0, 10.0, 10.0, 10.2, 10.4, 10.4 }, drive.Points.Select(p => p.longitude));
            Assert.Equal(1000, after.Recordings["visit"].StartUT);

            BranchPoint first = after.BranchPoints.Single(b => b.Id == "switch");
            Assert.Equal("switch", after.Recordings["stay"].ChildBranchPointId);
            Assert.Equal(new[] { drive.RecordingId }, first.ChildRecordingIds);
            Assert.Equal("switch", drive.ParentBranchPointId);
            BranchPoint second = after.BranchPoints.Single(b => b.Id == drive.ChildBranchPointId);
            Assert.Equal(new[] { "visit" }, second.ChildRecordingIds);
            Assert.Equal(second.Id, after.Recordings["visit"].ParentBranchPointId);
            Assert.True(RecordingTree.ChildFliesVesselOn(drive, after.Recordings["visit"]));
            Assert.True(RecordingTree.ChildFliesVesselOn(after.Recordings["stay"], drive));

            Assert.Equal(200, first.UT);
            Assert.Equal(1000, second.UT);
            Assert.Equal(new[] { SegmentEnvironment.SurfaceStationary, SegmentEnvironment.SurfaceMobile, SegmentEnvironment.SurfaceStationary },
                drive.TrackSections.Select(s => s.environment));
            Assert.Equal(new[] { 200.0, 210.0, 210.0, 600.0, 600.0, 1000.0 }, drive.TrackSections.SelectMany(s => new[] { s.startUT, s.endUT }));
            TrackSection section = drive.TrackSections[1];
            Assert.All(section.frames, p => Assert.Equal(1000.0, p.funds));
            Assert.All(section.frames, p => Assert.Equal(0.7, p.recordedGroundClearance));
            // Lit as it was found, and not switched off yet.
            Assert.Equal(PartEventType.LightOn, Assert.Single(drive.PartEvents).eventType);
            Assert.Equal(200, drive.PartEvents[0].ut);

            Assert.Equal(0, AwayDriveLog.Count);
        }

        // Parked as it was left until the drive, and as it arrived after it, however long that takes.
        [Fact]
        public void BeforeAndAfterTheDrive_TheRoverStandsStill()
        {
            RecordingTree committed = CommittedStay();
            Quaternion left = committed.Recordings["stay"].Points[1].rotation;
            Logged(Ship, At(9000, 10.0), At(9600, 10.4));
            Assert.True(TreeCommitService.CommitTree(Visit(committed, 500000, 500100, 10.4)));
            RecordingTree after = RecordingStore.FindCommittedTreeById("tree");
            Recording drive = after.Recordings.Values.Single(r => r.RecordingId != "stay" && r.RecordingId != "visit");
            Assert.Equal(new[] { 200.0, 8999.0, 9000.0, 9600.0, 500000.0 }, drive.Points.Select(p => p.ut));
            Assert.Equal(left, drive.Points[0].rotation);
            Assert.Equal(left, drive.Points[1].rotation);
            Assert.Equal(drive.Points[3].rotation, drive.Points[4].rotation);
        }

        // It was moved before the log began: nothing says where it stood until then.
        [Fact]
        public void AStayThatEndedElsewhere_LeavesTheTimeBeforeTheDriveOpen()
        {
            RecordingTree committed = CommittedStay();
            Logged(Ship, At(300, 11.0), At(600, 11.4));
            Assert.True(TreeCommitService.CommitTree(Visit(committed, 1000, 1100, 11.4)));
            RecordingTree after = RecordingStore.FindCommittedTreeById("tree");
            Recording drive = after.Recordings.Values.Single(r => r.RecordingId != "stay" && r.RecordingId != "visit");
            Assert.Equal(new[] { 300.0, 600.0, 1000.0 }, drive.Points.Select(p => p.ut));
        }

        // The drive is part of the way, never an ending: no ship to put back, no Fly or Stash button,
        // no crew answer.
        [Fact]
        public void TheDrive_EndsNothing()
        {
            RecordingTree committed = CommittedStay();
            Logged(Ship, At(210, 10.0), At(600, 10.4));
            TreeCommitService.CommitTree(Visit(committed, 1000, 1100, 10.4));
            RecordingTree after = RecordingStore.FindCommittedTreeById("tree");
            Recording drive = after.Recordings.Values.Single(r => r.RecordingId != "stay" && r.RecordingId != "visit");
            Assert.Null(drive.TerminalStateValue);
            Assert.Null(drive.VesselSnapshot);
            Assert.False(UnfinishedFlightClassifier.IsUnfinishedFlightCandidateShape(drive));
            Assert.False(UnfinishedFlightClassifier.TryResolveStashableRewindPointForRecording(drive, out _, out _, out _));
            Assert.Null(drive.CrewEndStates);
            Assert.True(drive.CrewEndStatesResolved);
            Assert.False(RecordingTree.IsVesselLineEnd(drive, after.Recordings, after.BranchPoints));
        }

        // The visit is dropped: nothing was committed, so the drive waits for the next one.
        [Fact]
        public void ADroppedVisit_LeavesTheDriveInTheLog()
        {
            RecordingTree committed = CommittedStay();
            Logged(Ship, At(210, 10.0), At(600, 10.4));
            Visit(committed, 1000, 1100, 10.4);
            Assert.Equal(2, AwayDriveLog.Find(Ship).Points.Count);
            Assert.Single(RecordingStore.FindCommittedTreeById("tree").Recordings);
        }

        [Fact]
        public void VisitedWhileItDrove_TheDriveReachesTheVisit()
        {
            RecordingTree committed = CommittedStay();
            Logged(Ship, At(210, 10.0), At(600, 10.4));
            RecordingTree live = Visit(committed, 601, 700, 10.42);
            AwayDriveInsert.AddDrives(live, committed, TreeCommitService.DescribeLaterFlightRemnant);
            Recording drive = live.Recordings.Values.Single(r => r.RecordingId != "stay" && r.RecordingId != "visit");
            Assert.Equal(601, drive.EndUT);
            Assert.Equal(10.42, drive.Points[drive.Points.Count - 1].longitude);
        }

        [Fact]
        public void AShipThatOnlyStood_GetsNoDrive()
        {
            RecordingTree committed = CommittedStay();
            Logged(Ship, At(210, 10.0), At(600, 10.0));
            RecordingTree live = Visit(committed, 1000, 1100, 10.0);
            Assert.NotEmpty(AwayDriveInsert.AddDrives(live, committed, TreeCommitService.DescribeLaterFlightRemnant));
            Assert.Equal(2, live.Recordings.Count);
        }

        [Fact]
        public void AnotherShipsDrive_StaysWhereItIs()
        {
            RecordingTree committed = CommittedStay();
            Logged(OtherShip, At(210, 10.0), At(600, 10.4));
            Assert.True(TreeCommitService.CommitTree(Visit(committed, 1000, 1100, 10.4)));
            Assert.Equal(2, RecordingStore.FindCommittedTreeById("tree").Recordings.Count);
            Assert.Equal(1, AwayDriveLog.Count);
        }

        // ------------------------------------------------------------------ a drive inside a flight that is still open

        [Fact]
        public void ADriveInsideAnOpenFlight_FillsTheHole()
        {
            Recording rec = Stay("open", 100, 200, 10.0);
            rec.ExplicitEndUT = 1000;
            rec.SurfacePos = new SurfacePosition { body = "Kerbin", longitude = 10.0, rotation = Quaternion.identity, rotationRecorded = true };
            rec.TerminalPosition = rec.SurfacePos;
            var tree = new RecordingTree { Id = "tree", TreeName = "Rover", RootRecordingId = "open" };
            tree.AddOrReplaceRecording(rec);
            Logged(Ship, At(210, 10.0), At(600, 10.4), At(1500, 10.8));
            Assert.True(TreeCommitService.CommitTree(tree));

            Recording after = Assert.Single(RecordingStore.FindCommittedTreeById("tree").Recordings.Values);
            Assert.Equal(new[] { 100.0, 200.0, 210.0, 600.0 }, after.Points.Select(p => p.ut));
            Assert.Equal(1000, after.EndUT);
            Assert.Equal(10.4, after.TerminalPosition.Value.longitude);
            // What it drove after the commit waits for the next visit.
            Assert.Equal(1500, Assert.Single(AwayDriveLog.Find(Ship).Points).UT);
        }

        [Fact]
        public void Holes_AreWhereNoSectionSampledTheShip()
        {
            var rec = new Recording();
            rec.TrackSections.Add(Parked(Sample(100, 0), Sample(200, 0)));
            rec.TrackSections.Add(Parked(Sample(300, 0), Sample(400, 0)));
            Assert.Equal(new[] { 200.0, 300.0, 400.0, 500.0 }, AwayDriveInsert.HoleEdges(rec, 100, 500));
            Assert.Empty(AwayDriveInsert.HoleEdges(rec, 350, 350));
        }

        // ------------------------------------------------------------------ attitude

        [Theory]
        [InlineData(0.0, 90.0)]
        [InlineData(40.0, 135.0)]
        [InlineData(-60.0, -20.0)]
        public void TheNose_PointsAlongTheDrive_AndTheWheelsStayDown(double lat, double lon)
        {
            // Parked at 0, 0: up is +X, the nose +Z.
            TrajectoryPoint parked = Sample(0, 0);
            Vector3 up = AwayDriveInsert.Up(lat, lon);
            Vector3 north = AwayDriveInsert.Up(lat + 90.0, lon);
            Quaternion q = AwayDriveInsert.DrivingAttitude(parked, up, north, Vector3.forward);
            Assert.True(Vector3.Dot(q * Vector3.right, up) > 0.9999f);
            Assert.True(Vector3.Dot(q * Vector3.forward, north) > 0.9999f);
            // A control part that points straight up keeps the way the ship was parked.
            Quaternion kept = AwayDriveInsert.DrivingAttitude(parked, up, north, Vector3.right);
            Assert.True(Vector3.Dot(kept * Vector3.right, up) > 0.9999f);
        }

        [Fact]
        public void TheNose_IsTheControlPartsUpAxis()
        {
            Vector3 nose = AwayDriveInsert.NoseAxis(Rover(), false);
            Assert.True(Vector3.Dot(nose, Vector3.forward) > 0.9999f);
            Assert.Equal(Vector3.forward, AwayDriveInsert.NoseAxis(Rover(), true));
        }

        // ------------------------------------------------------------------ the mod

        private static BonVoyageBridge.ControllerState Seen(double clock, double lon, bool active = true, bool loaded = false, double target = 20.0)
            => new BonVoyageBridge.ControllerState
            {
                Guid = Ship, Pid = Pid, BodyName = "Kerbin", Loaded = loaded, Active = active, Clock = clock,
                Driven = (lon - 10.0) * 10000.0, TargetLongitude = target, Position = At(clock, lon)
            };

        [Fact]
        public void TheDrive_IsLoggedFromTheFirstStepToTheArrival()
        {
            void Look(BonVoyageBridge.ControllerState s) => BonVoyageBridge.Note(s, 1000, k => At(0, 10.0 + k * 0.1));
            Look(Seen(0, 10.0));                     // the mod has not stepped yet
            Assert.Equal(0, AwayDriveLog.Count);
            Look(Seen(100, 10.0));
            Look(Seen(200, 10.15));
            Look(Seen(300, 10.25, active: false));   // arrived
            Look(Seen(300, 10.25, active: false));
            Assert.Equal(new[] { 10.0, 10.1, 10.2, 10.25 }, AwayDriveLog.Find(Ship).Points.Select(p => Math.Round(p.Longitude, 6)));
            Assert.Contains(logLines, l => l.Contains("[AwayDrive]") && l.Contains("Drive logged from UT 100.0"));
            Assert.Contains(logLines, l => l.Contains("[AwayDrive]") && l.Contains("Drive ended at UT 300.0"));
        }

        [Fact]
        public void AShipWithoutAnOrder_IsNotLogged()
        {
            BonVoyageBridge.Note(Seen(100, 10.0, active: false), 1000, null);
            BonVoyageBridge.Note(Seen(100, 10.0, loaded: true), 1000, null);
            Assert.Equal(0, AwayDriveLog.Count);
        }

        // A visit that only gives a drive order leaves nothing in the recording, and still matters.
        [Fact]
        public void AVisitThatGivesADriveOrder_IsKept()
        {
            double now = 1000;
            BonVoyageBridge.UTOverrideForTesting = () => now;
            Recording visit = Stay("visit", 1000, 1100, 10.0);
            BonVoyageBridge.Note(Seen(0, 10.0, active: false, loaded: true), 1000, null);
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out _));
            now = 1050;
            BonVoyageBridge.Note(Seen(0, 10.0, active: true, loaded: true), 1000, null);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out string reason));
            Assert.Equal("drive-order", reason);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(visit, 1000, out reason));
            Assert.Equal("drive-order", reason);
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpResumeTail(visit, 1060, out _));
            var other = Stay("other", 1000, 1100, 10.0);
            other.RecordedVesselGuid = OtherShip;
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(other, false, out _));

            // F5 / F9 and a restart: the ship comes back with its order, so nothing changes any more.
            BonVoyageBridge.ResetForLoad();
            BonVoyageBridge.Note(Seen(0, 10.0, active: true, loaded: true), 1000, null);
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out _));
            var save = new ConfigNode();
            AwayDriveLog.SaveInto(save);
            AwayDriveLog.ResetForTesting();
            AwayDriveLog.Replace(AwayDriveLog.LoadFrom(save), AwayDriveLog.LoadOrdersFrom(save), "test");
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out _));

            // A load back to before the order forgets it, a later one does not.
            AwayDriveLog.DropAfter(1050, "test");
            Assert.False(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out _));
            AwayDriveLog.DropAfter(1049, "test");
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(visit, false, out _));
        }

        // catches: the order of a committed visit asked for again, and the list growing for ever.
        [Fact]
        public void ACommittedVisit_TakesItsOrderChangeWithIt()
        {
            Recording visit = Stay("visit", 1000, 1100, 10.0);
            var tree = new RecordingTree { Id = "t" };
            tree.AddOrReplaceRecording(visit);
            AwayDriveLog.NoteOrderChange(visit.RecordedVesselGuid, visit.VesselPersistentId, 1050);
            AwayDriveLog.NoteOrderChange(visit.RecordedVesselGuid, visit.VesselPersistentId, 1200);
            AwayDriveLog.NoteOrderChange(OtherShip, 7, 1050);
            AwayDriveInsert.TakeOutOfLog(new List<AwayDriveInsert.Covered>(), tree);
            Assert.Equal(new[] { 1200.0, 1050.0 }, AwayDriveLog.OrderChanges.Select(c => c.UT));
        }

#pragma warning disable 649, 169
        private class FakeMod
        {
            public static FakeMod Instance { get; private set; }
            internal readonly Dictionary<Guid, FakeController> BVControllers = new Dictionary<Guid, FakeController>();
        }

        private class FakeController
        {
            internal Vessel vessel;
            protected bool active;
            protected double distanceTravelled, lastTimeUpdated, targetLatitude, targetLongitude;
            internal List<FakeCorner> path;
        }

        private class FakeRover : FakeController
        {
            internal static FakeController Create(Vessel vessel, ConfigNode module) => new FakeRover();
        }

        private struct FakeCorner { internal readonly double latitude; internal readonly double longitude; }
        private class FakePath { internal const double StepSize = 1000; }
#pragma warning restore 649, 169

        private static Type FakeType(string name)
        {
            switch (name)
            {
                case BonVoyageBridge.ModTypeName: return typeof(FakeMod);
                case BonVoyageBridge.ControllerTypeName: return typeof(FakeController);
                case BonVoyageBridge.CornerTypeName: return typeof(FakeCorner);
                case BonVoyageBridge.PathTypeName: return typeof(FakePath);
                default: return typeof(FakeRover);
            }
        }

        [Fact]
        public void TheModsMembers_AreReadInItsShape()
        {
            BonVoyageBridge.Members m = BonVoyageBridge.Members.Read(FakeType);
            Assert.True(m.Complete);
            Assert.Equal(1000.0, m.CornerSpacing);
            Assert.False(BonVoyageBridge.Members.Read(n => n == BonVoyageBridge.PathTypeName ? null : FakeType(n)).Complete);
            Assert.False(BonVoyageBridge.Members.Read(n => null).Complete);
        }

        [Fact]
        public void WithoutTheMod_NothingHappens()
        {
            Assert.False(BonVoyageBridge.Available);
            BonVoyageBridge.Tick(10f);
            Assert.False(BonVoyageBridge.StartController((Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel)), "test"));
            Assert.False(BonVoyageBridge.OrderChangedSince(Stay("a", 0, 1, 0), 0));
        }
    }
}
