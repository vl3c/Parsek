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
        private const string Jeb = "Jebediah Kerman", Bill = "Bill Kerman", Bob = "Bob Kerman", Tom = "Tomlock Kerman";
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

        // A layout from before the stand-ins were named has them under the name of the kerbal they stand in for.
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

        private static CabinSeat StandIn(uint part, int seat, string kerbal, string standsInFor) =>
            new CabinSeat { PartPid = part, Seat = seat, Kerbal = kerbal, StandsInFor = standsInFor };

        private static string[] Both(CrewSeating layout) =>
            layout.Seats.Select(s => s.PartPid + "/" + s.Seat + "/" + s.Kerbal + "/" + (s.StandsInFor ?? "-")).ToArray();

        // catches: a kerbal and the stand-in who holds his place, both aboard, read as one of them twice.
        [Fact]
        public void AStandInIsNotedByHisOwnName_BesideTheKerbalHeStandsInFor()
        {
            List<CabinSeat> seats = Crew(Seat(Pod, 1, Jeb), Seat(Pod, 0, Tom), Seat(Cabin, 0, Bill));
            CrewSeatingTracker.NoteStandIns(seats, seats.Select(s => s.Kerbal).ToList(),
                new Dictionary<string, string> { { Jeb, Tom } });
            var rec = new Recording { RecordingId = "both" };
            Assert.Equal(CrewSeatingChange.Added, CrewSeatingTracker.Note(rec, 10, seats));
            Assert.Equal(new[] { "11/0/" + Tom + "/" + Jeb, "11/1/" + Jeb + "/-", "13/0/" + Bill + "/-" }, Both(rec.CrewSeatings[0]));
            Assert.Contains(logLines, l => l.Contains(Tom + " part=11 seat=0 for='" + Jeb + "'; " + Jeb + " part=11 seat=1; "));
            // The two trade seats.
            Assert.Equal(CrewSeatingChange.Added, CrewSeatingTracker.Note(rec, 11,
                Crew(Seat(Pod, 0, Jeb), StandIn(Pod, 1, Tom, Jeb), Seat(Cabin, 0, Bill))));

            // The seat lines have the snapshots' names, which is what an older build reads.
            var node = new ConfigNode("RECORDING");
            CrewSeatingCodec.Serialize(node, rec.CrewSeatings);
            ConfigNode first = node.GetNode("CREW_SEATS").GetNodes("LAYOUT")[0];
            Assert.Equal(new[] { "11,0," + Jeb, "11,1," + Jeb, "13,0," + Bill }, first.GetValues("seat"));
            Assert.Equal("1", first.GetValue("standIns"));
            Assert.Equal(new[] { "0," + Tom }, first.GetValues("standIn"));
            List<CrewSeating> read = CrewSeatingCodec.Deserialize(node, "both");
            Assert.Equal(rec.CrewSeatings.Select(Both), read.Select(Both));
            Assert.All(read, layout => Assert.True(layout.NamesStandIns));

            // A cut keeps them for the later piece.
            CrewSeating opens = CrewSeatingList.SplitAtUT(ref read, 20)[0];
            Assert.True(opens.NamesStandIns);
            Assert.Equal(Both(rec.CrewSeatings[1]), Both(opens));
        }

        [Theory]
        [InlineData("1")]
        [InlineData("1", "1," + Tom)]
        [InlineData("1", "x," + Tom)]
        [InlineData("1", "0,")]
        [InlineData("2", "0," + Tom, "0," + Bill)]
        [InlineData(null, "0," + Tom)]
        public void StandInsThatDoNotFitTheSeats_AreHeldAsTheyAre(string count, params string[] standIns)
        {
            var node = new ConfigNode("RECORDING");
            ConfigNode layout = node.AddNode("CREW_SEATS").AddNode("LAYOUT");
            layout.AddValue("ut", "10");
            layout.AddValue("seat", "11,0," + Jeb);
            if (count != null) layout.AddValue("standIns", count);
            foreach (string standIn in standIns) layout.AddValue("standIn", standIn);
            List<CrewSeating> read = CrewSeatingCodec.Deserialize(node, "rec");
            Assert.True(read[0].IsRaw);
            var again = new ConfigNode("RECORDING");
            CrewSeatingCodec.Serialize(again, read);
            Assert.Equal(node.ToString(), again.ToString());
        }

        private static ConfigNode With(ConfigNode ship, params string[] seated)
        {
            ConfigNode record = ship.AddNode(KerbalsModule.SeatedStandInNodeName);
            foreach (string pair in seated) record.AddValue("seat", pair);
            return ship;
        }

        // A layout written before 1.0.7 does not say who sat there: the flight's snapshots do, without the seat.
        [Fact]
        public void AnOlderLayout_TakesTheStandInsFromTheSnapshots()
        {
            var node = new ConfigNode("RECORDING");
            ConfigNode written = node.AddNode("CREW_SEATS").AddNode("LAYOUT");
            written.AddValue("ut", "10");
            written.AddValue("seat", "11,0," + Jeb);
            written.AddValue("seat", "13,0," + Jeb);
            List<CrewSeating> old = CrewSeatingCodec.Deserialize(node, "old");
            Assert.False(old[0].NamesStandIns);
            var again = new ConfigNode("RECORDING");
            CrewSeatingCodec.Serialize(again, old);
            Assert.Equal(node.ToString(), again.ToString());

            string[] tomFirst = { "11/0/" + Tom + "/" + Jeb, "13/0/" + Jeb + "/-" };
            Assert.Equal(tomFirst, Both(CrewOwnNames.Seatings(old, With(Ship(Jeb), Jeb + "|" + Tom), null)[0]));
            Assert.Equal(tomFirst, Both(CrewOwnNames.Seatings(old, Ship(Jeb), With(Ship(Jeb), Jeb + "|" + Tom))[0]));
            Assert.Equal(new[] { "11/0/" + Jeb + "/-", "13/0/" + Jeb + "/-" }, Both(old[0]));
            Assert.Same(old, CrewOwnNames.Seatings(old, Ship(Jeb), null));
            // Seats with own names are the word on it.
            var named = new List<CrewSeating> { new CrewSeating { UT = 10, NamesStandIns = true, Seats = Crew(Seat(Pod, 0, Jeb)) } };
            Assert.Same(named, CrewOwnNames.Seatings(named, With(Ship(Jeb), Jeb + "|" + Tom), null));
        }

        // catches: the moment before the first entry falling back to the snapshot's seats because both are
        // in one part under one name.
        [Fact]
        public void TheCabinViewNamesThemApart()
        {
            ConfigNode ship = With(Ship(Jeb, Jeb), Jeb + "|" + Tom);
            var list = new List<CrewSeating>
            {
                new CrewSeating { UT = 10, NamesStandIns = true, Seats = Crew(Seat(Pod, 0, Jeb), StandIn(Pod, 2, Tom, Jeb)) }
            };
            GhostCabinSpec pod = Assert.Single(Cabins(ship, GhostCabinRules.SeatingAt(list, 9.5, ship)));
            Assert.Equal(new[] { Jeb, null, Tom }, pod.Crew);
            Assert.Equal(new[] { "IVA, " + Jeb, "IVA, " + Tom }, GhostCabinRules.ViewsOf(pod).Select(GhostCabinRules.ViewName));
            // A flight without recorded seats has the snapshot's word alone.
            Assert.Equal(new[] { Tom, Jeb }, Assert.Single(Cabins(ship, null)).Crew);
            Assert.Equal(new[] { Jeb, Jeb }, ship.GetNode("PART").GetValues("crew"));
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
