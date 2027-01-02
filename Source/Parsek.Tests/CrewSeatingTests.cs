using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Who sits where on a recorded ship (Recording.CrewSeatings): how it is noted, carried and read
    /// by the cabin view, and that nothing else reads it (owner ruling 2026-12-24).
    /// </summary>
    [Collection("Sequential")]
    public class CrewSeatingTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman", Bill = "Bill Kerman", Bob = "Bob Kerman";
        private const uint Pod = 11, Cabin = 13;

        private readonly List<string> logLines = new List<string>();

        public CrewSeatingTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static CabinSeat Seat(uint part, int seat, string kerbal) =>
            new CabinSeat { PartPid = part, Seat = seat, Kerbal = kerbal };

        private static List<CabinSeat> Crew(params CabinSeat[] seats) => new List<CabinSeat>(seats);

        private static CrewSeating Layout(double ut, params CabinSeat[] seats) =>
            new CrewSeating { UT = ut, Seats = Crew(seats) };

        private static string[] Words(CrewSeating layout) =>
            layout.Seats.Select(s => s.PartPid + "/" + s.Seat + "/" + s.Kerbal).ToArray();

        // ---- noting ----

        [Fact]
        public void OnlyAChangeIsNoted()
        {
            var rec = new Recording { RecordingId = "seats", VesselName = "Ship" };
            Assert.Equal(CrewSeatingChange.None, CrewSeatingTracker.Note(rec, 5, Crew()));
            Assert.Null(rec.CrewSeatings);

            Assert.Equal(CrewSeatingChange.Added, CrewSeatingTracker.Note(rec, 10, Crew(Seat(Pod, 1, Bill), Seat(Pod, 0, Jeb))));
            // The same crew read in another order of parts and seats.
            Assert.Equal(CrewSeatingChange.None, CrewSeatingTracker.Note(rec, 11, Crew(Seat(Pod, 0, Jeb), Seat(Pod, 1, Bill))));
            Assert.Equal(CrewSeatingChange.Added, CrewSeatingTracker.Note(rec, 20, Crew(Seat(Pod, 0, Jeb), Seat(Cabin, 1, Bill))));
            // Everyone out: an empty ship is a layout of its own.
            Assert.Equal(CrewSeatingChange.Added, CrewSeatingTracker.Note(rec, 30, Crew()));
            Assert.Equal(CrewSeatingChange.None, CrewSeatingTracker.Note(rec, 31, Crew()));

            Assert.Equal(new[] { 10.0, 20.0, 30.0 }, rec.CrewSeatings.Select(s => s.UT));
            Assert.Equal(new[] { "11/0/" + Jeb, "11/1/" + Bill }, Words(rec.CrewSeatings[0]));
            Assert.Empty(rec.CrewSeatings[2].Seats);
            Assert.Equal(3, logLines.Count(l => l.Contains("[CrewSeats]") && l.Contains("Crew seats recorded: rec=seats")));
            Assert.Contains(logLines, l => l.Contains("ut=20.00 layouts=2 crew=2 [" + Jeb + " part=11 seat=0; " + Bill + " part=13 seat=1]"));
        }

        // Stock gives the seat out a frame after the move, and takes it back while it rebuilds the
        // interiors: neither is a kerbal changing seats.
        [Fact]
        public void ASeatNotGivenOutYet_CompletesTheEntry_AndNeverMakesOne()
        {
            List<CrewSeating> list = null;
            CrewSeatingList.Record(ref list, 10, Crew(Seat(Pod, 0, Jeb), Seat(Cabin, -1, Bill)));
            CrewSeating first = list[0];
            Assert.Equal(CrewSeatingChange.None, CrewSeatingList.Record(ref list, 11, Crew(Seat(Pod, -1, Jeb), Seat(Cabin, -1, Bill))));
            Assert.Equal(CrewSeatingChange.Completed, CrewSeatingList.Record(ref list, 12, Crew(Seat(Pod, 0, Jeb), Seat(Cabin, 2, Bill))));
            Assert.Equal(CrewSeatingChange.None, CrewSeatingList.Record(ref list, 13, Crew(Seat(Pod, -1, Jeb), Seat(Cabin, -1, Bill))));
            Assert.Single(list);
            Assert.Equal(10, list[0].UT);
            Assert.Equal(new[] { "11/0/" + Jeb, "13/2/" + Bill }, Words(list[0]));
            Assert.Equal(-1, first.Seats[1].Seat); // an entry another copy of the list holds never changes
            Assert.Equal(CrewSeatingChange.Added, CrewSeatingList.Record(ref list, 14, Crew(Seat(Pod, 1, Jeb), Seat(Cabin, 2, Bill))));
        }

        // A stand-in is written under the name of the kerbal they stand in for, and both can be aboard.
        [Theory]
        [InlineData(Pod, 0, Cabin, 0)]
        [InlineData(Pod, 0, Pod, 1)]
        public void TwoOfOneName_AreNotedOnce_AndOneOfThemMoving_IsAChange(uint partA, int seatA, uint partB, int seatB)
        {
            var rec = new Recording { RecordingId = "twins" };
            Assert.Equal(CrewSeatingChange.Added,
                CrewSeatingTracker.Note(rec, 10, Crew(Seat(partA, seatA, Jeb), Seat(partB, seatB, Jeb))));
            Assert.Equal(CrewSeatingChange.None,
                CrewSeatingTracker.Note(rec, 11, Crew(Seat(partA, seatA, Jeb), Seat(partB, seatB, Jeb))));
            Assert.Equal(CrewSeatingChange.None,
                CrewSeatingTracker.Note(rec, 12, Crew(Seat(partB, seatB, Jeb), Seat(partA, seatA, Jeb))));
            Assert.Equal(CrewSeatingChange.Added,
                CrewSeatingTracker.Note(rec, 20, Crew(Seat(partA, seatA, Jeb), Seat(partB, 2, Jeb))));
            Assert.Equal(CrewSeatingChange.None,
                CrewSeatingTracker.Note(rec, 21, Crew(Seat(partA, seatA, Jeb), Seat(partB, 2, Jeb))));
            Assert.Equal(2, rec.CrewSeatings.Count);
        }

        [Fact]
        public void TwoOfOneName_InOnePart_CompleteTheirSeats()
        {
            var rec = new Recording { RecordingId = "twins" };
            CrewSeatingTracker.Note(rec, 10, Crew(Seat(Pod, 0, Jeb), Seat(Pod, -1, Jeb)));
            Assert.Equal(CrewSeatingChange.None,
                CrewSeatingTracker.Note(rec, 11, Crew(Seat(Pod, -1, Jeb), Seat(Pod, 0, Jeb))));
            Assert.Equal(CrewSeatingChange.Completed,
                CrewSeatingTracker.Note(rec, 12, Crew(Seat(Pod, 1, Jeb), Seat(Pod, 0, Jeb))));
            Assert.Equal(CrewSeatingChange.None,
                CrewSeatingTracker.Note(rec, 13, Crew(Seat(Pod, 0, Jeb), Seat(Pod, 1, Jeb))));
            Assert.Single(rec.CrewSeatings);
        }

        [Fact]
        public void AFullList_TakesNoMore_AndSaysSo()
        {
            var rec = new Recording { RecordingId = "full", CrewSeatings = new List<CrewSeating>() };
            for (int i = 0; i < CrewSeatingList.MaxLayoutsPerRecording; i++) rec.CrewSeatings.Add(Layout(i, Seat(Pod, 0, Jeb)));
            Assert.Equal(CrewSeatingChange.Full, CrewSeatingTracker.Note(rec, 5000, Crew(Seat(Pod, 1, Jeb))));
            Assert.Equal(CrewSeatingList.MaxLayoutsPerRecording, rec.CrewSeatings.Count);
            Assert.Contains(logLines, l => l.Contains("[WARN][CrewSeats]") && l.Contains("Crew seats not recorded: rec=full"));
        }

        // ---- carrying ----

        [Fact]
        public void ACut_OpensTheLaterPieceWithTheSeatsInForce_AndTheJoinForgetsThatEntry()
        {
            CrewSeating start = Layout(10, Seat(Pod, 0, Jeb)), late = Layout(50, Seat(Cabin, 0, Jeb));
            var first = new List<CrewSeating> { start, late };
            List<CrewSeating> second = CrewSeatingList.SplitAtUT(ref first, 34);
            Assert.Equal(new[] { start }, first);
            Assert.Equal(new[] { 34.0, 50.0 }, second.Select(s => s.UT));
            Assert.Equal(Words(start), Words(second[0]));

            Assert.Equal(new[] { start, late }, CrewSeatingList.Concat(first, second));

            // A change at the cut itself opens the later piece.
            var atCut = new List<CrewSeating> { start, Layout(34, Seat(Cabin, 0, Jeb)) };
            Assert.Single(CrewSeatingList.SplitAtUT(ref atCut, 34));
            List<CrewSeating> none = null;
            Assert.Null(CrewSeatingList.SplitAtUT(ref none, 34));
            Assert.Null(CrewSeatingList.Concat(null, null));
        }

        [Fact]
        public void GoingBackInTime_AndTheTailTrim_DropTheLaterSeats()
        {
            Recording rec = Flight();
            CrewSeating early = Layout(12, Seat(Pod, 0, Jeb));
            rec.CrewSeatings = new List<CrewSeating> { early, Layout(25, Seat(Pod, 1, Jeb)) };
            Assert.True(ParsekScenario.TrimRecordingPastUT(rec, 20));
            Assert.Equal(new[] { early }, rec.CrewSeatings);
        }

        // ---- saving ----

        [Fact]
        public void TheSaveNode_ReadsBack_AndHoldsWhatItCannotRead()
        {
            var list = new List<CrewSeating> { Layout(10.123456789, Seat(Pod, 0, "Comma, Kerman"), Seat(Pod, -1, Bill)), Layout(20) };
            var node = new ConfigNode("RECORDING");
            CrewSeatingCodec.Serialize(node, list);
            node.GetNode("CREW_SEATS").AddNode("LAYOUT").AddValue("ut", "30");
            node.GetNode("CREW_SEATS").GetNodes("LAYOUT")[2].AddValue("seat", "from a later build");

            List<CrewSeating> read = CrewSeatingCodec.Deserialize(node, "rec");
            Assert.Equal(3, read.Count);
            Assert.Equal(10.123456789, read[0].UT);
            Assert.Equal(Words(list[0]), Words(read[0]));
            Assert.Empty(read[1].Seats);
            Assert.True(read[2].IsRaw);
            Assert.Equal(1, CrewSeatingList.IndexAt(read, 35)); // nobody reads the held one
            Assert.Contains(logLines, l => l.Contains("[CrewSeats]") && l.Contains("holding 1 unreadable LAYOUT node(s) of 3"));

            var again = new ConfigNode("RECORDING");
            CrewSeatingCodec.Serialize(again, read);
            Assert.Equal(node.ToString(), again.ToString());
        }

        [Fact]
        public void NoList_WritesNoNode()
        {
            var node = new ConfigNode("RECORDING");
            CrewSeatingCodec.Serialize(node, null);
            CrewSeatingCodec.Serialize(node, new List<CrewSeating>());
            Assert.False(node.HasNode("CREW_SEATS"));
            Assert.Null(CrewSeatingCodec.Deserialize(node, "rec"));
        }

        // ---- the cabin view ----

        private static ConfigNode Ship(params string[] podCrew)
        {
            var ship = new ConfigNode("VESSEL");
            foreach (uint pid in new[] { Pod, Cabin })
            {
                ConfigNode part = ship.AddNode("PART");
                part.AddValue("name", pid == Pod ? "pod" : "cabin");
                part.AddValue("persistentId", pid.ToString());
                if (pid == Pod)
                    foreach (string kerbal in podCrew) part.AddValue("crew", kerbal);
            }
            return ship;
        }

        private static List<GhostCabinSpec> Cabins(ConfigNode ship, CrewSeating seating) =>
            GhostCabinRules.ReadCabins(ship, name => name, name => name + "Internal", seating);

        [Fact]
        public void TheCabinViewFollowsAKerbalToTheOtherCabin()
        {
            var list = new List<CrewSeating>
            {
                Layout(10, Seat(Pod, 0, Bill), Seat(Pod, 2, Jeb)),
                Layout(20, Seat(Pod, 2, Jeb), Seat(Cabin, 1, Bill)),
            };
            ConfigNode ship = Ship(Jeb, Bill);

            // Before the first entry it holds already: it is written a moment after the start.
            foreach (double ut in new[] { 9.5, 10.0, 19.9 })
            {
                GhostCabinSpec pod = Assert.Single(Cabins(ship, GhostCabinRules.SeatingAt(list, ut, ship)));
                Assert.Equal(new[] { Bill, null, Jeb }, pod.Crew);
                Assert.Equal("IVA, " + Bill, GhostCabinRules.ViewName(pod));
            }
            List<GhostCabinSpec> after = Cabins(ship, GhostCabinRules.SeatingAt(list, 20, ship));
            Assert.Equal(new[] { Pod, Cabin }, after.Select(c => c.PartPid));
            Assert.Equal(new[] { null, null, Jeb }, after[0].Crew);
            Assert.Equal(2, after[0].Viewer);
            Assert.Equal("IVA, " + Jeb, GhostCabinRules.ViewName(after[0]));
            Assert.Equal(new[] { null, Bill }, after[1].Crew);
        }

        // A flight that was already recorded when Parsek learned the seats: before the first entry the
        // snapshot stands, unless both have the same kerbals in the same parts.
        [Fact]
        public void BeforeALateFirstEntry_TheSnapshotStands()
        {
            var list = new List<CrewSeating> { Layout(500, Seat(Cabin, 0, Jeb)) };
            Assert.Null(GhostCabinRules.SeatingAt(list, 100, Ship(Jeb)));
            Assert.Null(GhostCabinRules.SeatingAt(new List<CrewSeating> { Layout(500, Seat(Pod, 0, Jeb)) }, 100, Ship(Jeb, Bill)));
            Assert.Same(list[0], GhostCabinRules.SeatingAt(list, 500, Ship(Jeb)));
            Assert.Null(GhostCabinRules.SeatingAt(null, 100, Ship(Jeb)));
        }

        [Fact]
        public void AnOldFlight_AndAnEmptyCabin()
        {
            Assert.Equal(new[] { Jeb, Bill }, Assert.Single(Cabins(Ship(Jeb, Bill), null)).Crew);
            Assert.Empty(Cabins(Ship(Jeb), Layout(10)));
        }

        [Fact]
        public void AKerbalWithNoKnownSeat_TakesTheNextFreeOne()
        {
            Assert.Equal(new[] { Bill, Jeb, Bob }, GhostCabinRules.CrewBySeat(
                Crew(Seat(Pod, -1, Bill), Seat(Pod, 1, Jeb), Seat(Pod, 1, Bob), Seat(Cabin, 0, "Val")), Pod));
            Assert.Equal(new[] { Jeb }, GhostCabinRules.CrewBySeat(Crew(Seat(Pod, 2000000000, Jeb)), Pod));
        }

        [Fact]
        public void AnotherInteriorWithFewerSeats_StillSeatsThem()
        {
            var cabin = new GhostCabinSpec { Viewer = 1 };
            cabin.Crew.AddRange(new[] { null, Jeb, null, Bill, Bob });
            Assert.Equal(cabin.Crew, GhostCabinRules.FitToInterior(cabin, 7, out int viewer));
            Assert.Equal(1, viewer);
            Assert.Equal(new[] { Bill, Jeb }, GhostCabinRules.FitToInterior(cabin, 2, out viewer));
            Assert.Equal(1, viewer);
            Assert.Equal(new[] { Jeb }, GhostCabinRules.FitToInterior(cabin, 1, out viewer));
            Assert.Equal(0, viewer);
            Assert.Empty(GhostCabinRules.FitToInterior(cabin, 0, out viewer));
            Assert.Equal(-1, viewer);
        }

        // ---- nothing else ----

        private static Recording Flight()
        {
            var rec = new Recording { RecordingId = "flight", VesselName = "Ship" };
            for (double ut = 10; ut <= 30; ut += 10)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin" });
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, startUT = 10, endUT = 30,
                frames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
            });
            return rec;
        }

        // Owner ruling 2026-12-24: a visit on which a kerbal only changed seats is still an idle visit.
        [Fact]
        public void AVisitWithOnlyASeatChange_IsStillIdle_AndNoLonger()
        {
            Recording rec = Flight();
            CrewSeatingTracker.Note(rec, 10, Crew(Seat(Pod, 0, Jeb)));
            CrewSeatingTracker.Note(rec, 29, Crew(Seat(Cabin, 0, Jeb)));
            Assert.True(SwitchSegmentNoOpClassifier.IsNoOpSegment(rec, false, out _));
            Assert.Empty(rec.SegmentEvents);
            Assert.Empty(rec.PartEvents);
            Assert.Equal(Flight().EndUT, rec.EndUT);
        }

        // Only the carriers and the cabin view may name the list: a new reader would give a seat
        // change a say in what is kept, how long a ship is replayed or what it becomes.
        [Fact]
        public void OnlyTheCarriersAndTheCabinViewNameTheList()
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            var allowed = new[]
            {
                "CrewSeatingTracker.cs", "FlightCraft.cs", "FlightFactsPass.cs", "ParsekScenario.Trim.cs", "Recording.cs", "RecordingOptimizer.TailTrim.cs",
                "RecordingOptimizer.cs", "RecordingTreeRecordCodec.cs", "WatchKerbalItinerary.cs",
                "WatchModeController.MountedCamera.cs",
            };
            string[] naming = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(path => SourceTextCache.IsCacheable(path) && SourceTextCache.ReadAllText(path)
                    .Split('\n').Any(line => !line.TrimStart().StartsWith("//") && line.Contains("CrewSeatings")))
                .Select(Path.GetFileName).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            Assert.Equal(allowed.OrderBy(name => name, StringComparer.Ordinal), naming);
        }
    }
}
