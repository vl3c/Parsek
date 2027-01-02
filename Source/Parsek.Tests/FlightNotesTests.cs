using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The notes of the watch over the flown ship (multiplayer R9-03) as a list by date, and in the save.</summary>
    [Collection("Sequential")]
    public class FlightNotesTests : IDisposable
    {
        private readonly List<string> log = new List<string>();

        public FlightNotesTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static List<FlightNote> Notes(FlightNoteKind kind, params double[] values)
        {
            List<FlightNote> list = null;
            for (int i = 0; i < values.Length; i++)
                FlightNoteList.Insert(ref list, FlightNote.Of(kind, 100 + i, values[i], "Mun"));
            return list;
        }

        private static string Text(IEnumerable<FlightNote> notes) => string.Join(" ", (notes ?? new FlightNote[0]).Select(n => FormattableString.Invariant($"{n.Value}@{n.UT}")));

        [Theory]
        [InlineData(1234.56789, 1234.57)]
        [InlineData(0.0123456789, 0.0123457)]
        [InlineData(12345678, 12345700)]
        [InlineData(-3.00000049, -3)]
        [InlineData(0, 0)]
        public void ANoteIsKeptToSixDigits(double value, double kept)
        {
            FlightNote note = FlightNote.Of(FlightNoteKind.Thrust, 1000.019, value, "");
            Assert.Equal(kept, note.Value);
            Assert.Equal(1000.01, note.UT);
            Assert.Null(note.World);
        }

        [Fact]
        public void NotesAreInTheOrderOfTheirDates()
        {
            List<FlightNote> list = null;
            foreach (double ut in new[] { 20.0, 10, 30, 20 })
                FlightNoteList.Insert(ref list, FlightNote.Of(FlightNoteKind.Touchdown, ut, ut + list?.Count ?? 0, null));
            Assert.Equal(new[] { 10.0, 20, 20, 30 }, list.Select(n => n.UT));
        }

        /// <summary>A full best loses every second note and keeps its range and its last one; the other kinds stay as they are.</summary>
        [Fact]
        public void AFullBestIsThinned()
        {
            List<FlightNote> list = Notes(FlightNoteKind.Coldest, 50);
            for (int i = 0; i < FlightNoteList.MaxOfAKind; i++)
                Assert.False(FlightNoteList.Insert(ref list, FlightNote.Of(FlightNoteKind.Hottest, 200 + i, 300 + i, null)));
            Assert.True(FlightNoteList.Insert(ref list, FlightNote.Of(FlightNoteKind.Hottest, 300, 400, null)));
            Assert.Equal(17, FlightNoteList.Count(list, FlightNoteKind.Hottest));
            Assert.Equal(1, FlightNoteList.Count(list, FlightNoteKind.Coldest));
            Assert.Equal(300, list.First(n => n.Kind == FlightNoteKind.Hottest).Value);
            Assert.Equal(400, FlightNoteList.Best(list, FlightNoteKind.Hottest).Value.Value);
        }

        /// <summary>Of a full moment the lowest goes, but never the first one.</summary>
        [Fact]
        public void AFullMomentLosesItsLowest()
        {
            List<FlightNote> list = Notes(FlightNoteKind.OrbitWeight, 1);
            for (int i = 0; i < FlightNoteList.MaxOfAKind; i++)
                FlightNoteList.Insert(ref list, FlightNote.Of(FlightNoteKind.OrbitWeight, 200 + i, 50 - i, null));
            Assert.Equal(FlightNoteList.MaxOfAKind, list.Count);
            Assert.Equal(1, list[0].Value);
            Assert.DoesNotContain(list, n => n.Value == 50 - 31);
            Assert.Contains(list, n => n.Value == 50 - 30);
        }

        [Fact]
        public void TheBestOfAKind()
        {
            List<FlightNote> list = Notes(FlightNoteKind.Coldest, 90, 40, 60);
            Assert.Equal(40, FlightNoteList.Best(list, FlightNoteKind.Coldest).Value.Value);
            Assert.Null(FlightNoteList.Best(list, FlightNoteKind.Hottest));
            Assert.Null(FlightNoteList.Best(null, FlightNoteKind.Hottest));
        }

        [Fact]
        public void ACutDividesThem_AndAJoinPutsThemBack()
        {
            List<FlightNote> first = Notes(FlightNoteKind.Thrust, 10, 20, 30, 40);
            string whole = Text(first);
            List<FlightNote> second = FlightNoteList.SplitAtUT(ref first, 102);
            Assert.Equal("10@100 20@101", Text(first));
            Assert.Equal("30@102 40@103", Text(second));
            Assert.Equal(whole, Text(FlightNoteList.Concat(first, second)));
            Assert.Equal("30@102 40@103", Text(FlightNoteList.Concat(null, second)));

            Assert.Null(FlightNoteList.SplitAtUT(ref first, 500));
            Assert.Equal("10@100 20@101", Text(first));
            List<FlightNote> all = FlightNoteList.SplitAtUT(ref first, 50);
            Assert.Null(first);
            Assert.Equal(2, all.Count);
            Assert.Null(FlightNoteList.SplitAtUT(ref first, 50));
        }

        /// <summary>Of two full flights that become one, the notes that are no longer a best go first.</summary>
        [Fact]
        public void AJoinOfTwoFullLists_KeepsTheBest()
        {
            List<FlightNote> first = null, second = null;
            for (int i = 0; i < 30; i++)
            {
                FlightNoteList.Insert(ref first, FlightNote.Of(FlightNoteKind.Thrust, i, 100 + i, null));
                FlightNoteList.Insert(ref second, FlightNote.Of(FlightNoteKind.Thrust, 50 + i, 101 + i, null));
            }
            List<FlightNote> joined = FlightNoteList.Concat(first, second);
            Assert.InRange(joined.Count, 16, FlightNoteList.MaxOfAKind);
            Assert.Equal(130, FlightNoteList.Best(joined, FlightNoteKind.Thrust).Value.Value);
            Assert.Equal(30, first.Count);
        }

        [Fact]
        public void TheClockWentBack_OrTheRecordingLostItsTail()
        {
            List<FlightNote> list = Notes(FlightNoteKind.Thrust, 10, 20, 30);
            FlightNoteList.ClampPastUT(list, 101.5);
            Assert.Equal("10@100 20@101 30@101.5", Text(list));
            Assert.True(FlightNoteList.TrimPastUT(list, 101));
            Assert.Equal("10@100 20@101", Text(list));
            Assert.False(FlightNoteList.TrimPastUT(list, 101));
            Assert.False(FlightNoteList.TrimPastUT(list, double.NaN));
            Assert.False(FlightNoteList.TrimPastUT(null, 1));
            FlightNoteList.ClampPastUT(null, 1);
        }

        [Fact]
        public void TheSaveHasOneLineForEach_InEveryCulture()
        {
            var rec = new ConfigNode("RECORDING");
            List<FlightNote> list = Notes(FlightNoteKind.Thrust, 10.5);
            FlightNoteList.Insert(ref list, FlightNote.Of(FlightNoteKind.Gravity, 1e9 + 0.25, 1.63, "Outer World"));
            FlightNoteList.Insert(ref list, FlightNote.Of(FlightNoteKind.Signal, 5, 84e6, null));
            SaveRoundTrip.FieldRoundTrip.UnderCommaCulture(() => FlightNotesCodec.Serialize(rec, list));
            Assert.Equal(new[] { "Signal 5 84000000", "Thrust 100 10.5 Mun", "Gravity 1000000000.25 1.63 Outer World" }, rec.GetNode("FLIGHT_NOTES").GetValues("n"));
            List<FlightNote> read = null;
            SaveRoundTrip.FieldRoundTrip.UnderCommaCulture(() => read = FlightNotesCodec.Deserialize(rec, "r"));
            Assert.Equal(list, read);
            Assert.Empty(log);
        }

        /// <summary>A single player save, and one of a flight without notes, has not one byte more.</summary>
        [Fact]
        public void WithoutNotes_TheSaveIsAsItWas()
        {
            var none = new Recording { RecordingId = "r", VesselName = "Ship" };
            var empty = new Recording { RecordingId = "r", VesselName = "Ship", FlightNotes = new List<FlightNote>() };
            var some = new Recording { RecordingId = "r", VesselName = "Ship", FlightNotes = Notes(FlightNoteKind.Thrust, 10) };
            string bare = Saved(none).ToString();
            Assert.Equal(bare, Saved(empty).ToString());
            ConfigNode noted = Saved(some);
            noted.RemoveNode(FlightNotesCodec.NodeName);
            Assert.Equal(bare, noted.ToString());
            Assert.DoesNotContain("FLIGHT_NOTES", bare);
            Assert.Null(FlightNotesCodec.Deserialize(Saved(none), "r"));
            FlightNotesCodec.Serialize(null, some.FlightNotes);
        }

        private static ConfigNode Saved(Recording rec)
        {
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, rec);
            return node;
        }

        [Fact]
        public void ADamagedLineIsDropped_AndTheOthersStay()
        {
            var rec = new ConfigNode("RECORDING");
            ConfigNode node = rec.AddNode("FLIGHT_NOTES");
            foreach (string line in new[] { "Thrust 100", "Thrust abc 5 Mun", "Thrust 100 NaN Mun", "", "Thrust 100 5 Mun" })
                node.AddValue("n", line);
            Assert.Equal("5@100", Text(FlightNotesCodec.Deserialize(rec, "r")));
            Assert.Contains(log, l => l.Contains("[WARN][FlightNotes] Recording r: dropped 4 of 5 note(s), the first for too few words 'Thrust 100'"));
        }

        /// <summary>A note that a newer Parsek wrote goes back into the save as it was, and with its flight wherever that is cut.</summary>
        [Theory]
        [InlineData("SpinRate 100 7.25 Mun")]
        [InlineData("12 100 7 Mun")]
        [InlineData("Unknown 100 7")]
        [InlineData("Thrust,Ore 100 7")]
        public void AKindOfANewerParsek_Stays(string line)
        {
            var rec = new ConfigNode("RECORDING");
            rec.AddNode("FLIGHT_NOTES").AddValue("n", line);
            List<FlightNote> read = FlightNotesCodec.Deserialize(rec, "r");
            Assert.Equal(FlightNoteKind.Unknown, Assert.Single(read).Kind);
            Assert.Empty(log);
            var again = new ConfigNode("RECORDING");
            FlightNotesCodec.Serialize(again, read);
            Assert.Equal(line, again.GetNode("FLIGHT_NOTES").GetValue("n"));
        }
    }
}
