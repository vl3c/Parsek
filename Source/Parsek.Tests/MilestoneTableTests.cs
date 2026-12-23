using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The dates a player shares, each with its flight and since when (multiplayer R3E-11; design 7.8).</summary>
    public class MilestoneTableTests
    {
        private readonly Dictionary<string, int> firstShared = new Dictionary<string, int>();
        private readonly List<StandingMilestone> carried = new List<StandingMilestone>();

        private static PublicMilestone Row(string id, double ut, string flight = "")
        {
            return new PublicMilestone { MilestoneId = id, UT = ut, RecordingId = flight };
        }

        private static PublicRecording Flight(string id, double start, double end, string tree = "t")
        {
            return new PublicRecording(id, tree, start, end, "Ship", false, "", "p", "", false, "g", 2, 4, new StandingMark[0]);
        }

        private static PublicState State(PublicMilestone[] rows, PublicRecording[] flights, params PublicTreeNotReady[] held)
        {
            return new PublicState(flights.ToList(), new List<PublicTree>(), held.ToList(), rows.ToList());
        }

        private MilestoneTable Build(PublicState state, int seq)
        {
            return MilestoneTable.Build(state, carried, firstShared, seq);
        }

        /// <summary>As the export does it: what the standing says is remembered.</summary>
        private string Share(int seq, PublicMilestone[] rows, params PublicRecording[] flights)
        {
            MilestoneTable table = Build(State(rows, flights), seq);
            foreach (StandingMilestone row in table.Rows)
            {
                if (!firstShared.ContainsKey(MilestoneTable.KeyOf(row)))
                    firstShared[MilestoneTable.KeyOf(row)] = row.Since;
            }
            return Text(table);
        }

        private static string Text(MilestoneTable table)
        {
            return string.Join(" ", table.Rows.Select(r => FormattableString.Invariant($"{r.MilestoneId}@{r.UT:R}:{r.RecordingId}/{r.Since}")));
        }

        [Fact]
        public void EveryDate_IsThereOnce_ByIdAndDate_AlsoOffTheLadder()
        {
            Assert.Equal("Mun/Landing@50:a/3 Mun/Landing@90:b/3 Pack Moon/Orbit@20:a/3", Share(3,
                new[] { Row("Pack Moon/Orbit", 20, "a"), Row("Mun/Landing", 90, "b"), Row("Mun/Landing", 50, "a") },
                Flight("a", 0, 60), Flight("b", 80, 100)));
        }

        [Theory]
        [InlineData("a")]
        [InlineData("")]
        public void ADateOfAFlightThatStaysAsItWas_StaysToo_AndIsThereOnce(string bookedTo)
        {
            carried.Add(new StandingMilestone { MilestoneId = "Mun/Landing", UT = 50, RecordingId = "a", Since = 2 });
            MilestoneTable table = Build(State(new[] { Row("Mun/Landing", 50, bookedTo), Row("Mun/Orbit", 40, "a"), Row("Mun/Flyby", 95, "b") },
                new[] { Flight("b", 80, 100) }, new PublicTreeNotReady { TreeId = "t", Reason = "inert" }), 5);
            Assert.Equal("Mun/Flyby@95:b/5 Mun/Landing@50:a/2", Text(table));
            // The orbit: the flight that shows it is shared as it was, without it.
            Assert.Equal(1, table.LeftOut);
        }

        [Fact]
        public void ADate_KeepsItsFirstNumber_AlsoAfterItWasAway()
        {
            PublicMilestone landing = Row("Mun/Landing", 50.1, "a"), orbit = Row("Mun/Orbit", 40, "a");
            PublicRecording a = Flight("a", 0, 60), b = Flight("b", 0, 60);
            Assert.Equal("Mun/Landing@50.1:a/1", Share(1, new[] { landing }, a));
            Assert.Equal("Mun/Landing@50.1:a/1 Mun/Orbit@40:a/2", Share(2, new[] { landing, orbit }, a));
            Assert.Equal("", Share(3, new PublicMilestone[0]));
            Assert.Equal("", Share(4, new PublicMilestone[0]));
            Assert.Equal("Mun/Landing@50.1:a/1 Mun/Orbit@40:a/2", Share(5, new[] { landing, orbit }, a));
            Assert.Equal("Mun/Landing@50.1:b/6 Mun/Orbit@40.5:a/6", Share(6, new[] { Row("Mun/Landing", 50.1, "b"), Row("Mun/Orbit", 40.5, "a") }, a, b));
        }

        [Fact]
        public void OneDateInTwoFlights_NamesTheLowestId_InAnyOrder()
        {
            var rows = new[] { Row("Mun/Landing", 50, "b"), Row("Mun/Landing", 50, "a"), Row("Mun/Landing", 50, "c") };
            var flights = new[] { Flight("a", 0, 60), Flight("b", 0, 60), Flight("c", 0, 60) };
            Assert.Equal("Mun/Landing@50:a/1", Text(Build(State(rows, flights), 1)));
            Assert.Equal("Mun/Landing@50:a/1", Text(Build(State(rows.Reverse().ToArray(), flights), 1)));
        }

        [Fact]
        public void OneDateInTwoFlights_StaysWithTheOneSharedFirst()
        {
            PublicRecording a = Flight("a", 0, 60), b = Flight("b", 0, 60);
            Assert.Equal("Mun/Landing@50:b/1", Share(1, new[] { Row("Mun/Landing", 50, "b") }, b));
            Assert.Equal("Mun/Landing@50:b/1", Share(2, new[] { Row("Mun/Landing", 50, "a"), Row("Mun/Landing", 50, "b") }, a, b));
        }

        /// <summary>A mission may wait for good, so a date does not wait with it when a shared flight covers it too.</summary>
        [Theory]
        [InlineData(50, "a")]
        [InlineData(60.5, "")]
        public void ADateBookedToNoFlight_TakesASharedOneBeforeOneThatWaits(double ut, string flight)
        {
            MilestoneTable table = Build(State(new[] { Row("Mun/Flyby", ut) }, new[] { Flight("a", 40, 60) },
                new PublicTreeNotReady { TreeId = "t2", Recordings = new[] { Flight("waits", 30, 70, "t2") } }), 1);
            Assert.Equal(flight, table.Rows.Count == 0 ? "" : table.Rows[0].RecordingId);
        }

        /// <summary>A ship can coast past the Mun while the player is in the Tracking Station.</summary>
        [Theory]
        // The earliest start of those that cover it, then the id.
        [InlineData(50, "b")]
        // Only the end of one lies within a second of it.
        [InlineData(100.5, "d")]
        // One that covers it goes before an earlier one that ended just before.
        [InlineData(70.5, "d")]
        [InlineData(102, "")]
        public void ADateBookedToNoFlight_TakesTheOneThatWasFlown(double ut, string flight)
        {
            MilestoneTable table = Build(State(new[] { Row("Mun/Flyby", ut) },
                new[] { Flight("d", 45, 100), Flight("c", 10, 70), Flight("b", 10, 70) }), 1);
            Assert.Equal(flight, table.Rows.Single().RecordingId);
            Assert.Equal(flight == "" ? 1 : 0, table.WithoutFlight);
        }

        [Fact]
        public void ADateBookedToNoFlight_StaysWithTheFlightItWasSharedWith()
        {
            var rows = new[] { Row("Mun/Flyby", 50) };
            Assert.Equal("Mun/Flyby@50:b/1", Share(1, rows, Flight("b", 40, 60)));
            Assert.Equal("Mun/Flyby@50:b/1", Share(2, rows, Flight("b", 40, 60), Flight("a", 10, 60)));
        }

        [Fact]
        public void ARowThatNoFlightShows_NeverGetsOne()
        {
            var row = Row("Mun/Landing", 50);
            row.NeverShown = true;
            Assert.Equal("Mun/Landing@50:/1", Share(1, new[] { row }, Flight("a", 0, 60)));
            Assert.Equal("Mun/Landing@50:a/2", Share(2, new[] { row, Row("Mun/Landing", 50, "a") }, Flight("a", 0, 60)));
        }

        [Fact]
        public void ADateOfAFlightThatIsNotShared_ComesWithTheFlight()
        {
            PublicMilestone[] rows = { Row("Mun/Orbit", 20, "waits"), Row("Mun/Flyby", 10), Row("Kerbin/Orbit", 5, "superseded") };
            PublicRecording waits = Flight("waits", 9, 30, "t2");
            MilestoneTable table = Build(State(rows, new[] { Flight("a", 0, 8) },
                new PublicTreeNotReady { TreeId = "t2", Recordings = new[] { waits } }, new PublicTreeNotReady { TreeId = "unread" }), 1);
            Assert.Empty(table.Rows);
            Assert.Equal(3, table.LeftOut);
            Assert.Equal("Mun/Flyby@10:waits/2 Mun/Orbit@20:waits/2", Share(2, rows, waits));
        }

        [Fact]
        public void ARowNoFileCanHold_IsLeftOut()
        {
            MilestoneTable table = Build(State(new[]
            {
                Row("Bad//Landing", 1), Row("Bad{/Landing", 1), Row("Landing ", 1), Row(null, 1), Row("Mun/Landing", double.NaN),
                Row("Mun/Landing", double.PositiveInfinity), Row("Mun/Landing", 7),
            }, new PublicRecording[0]), 1);
            Assert.Equal("Mun/Landing@7:/1", Text(table));
            Assert.Equal(6, table.LeftOut);
        }
    }
}
