using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // The player's own numbers in his standings (multiplayer R9-02): they go out with the flights, and what cannot be worked out now
    // stays as it was last shared.
    public partial class RaceSyncExportTests
    {
        private const string Anomaly = "POIMunRandolith", Another = "POIMunUFO";

        private static string Numbers(Standing s)
        {
            return string.Join(" ", s.Stats.Select(r => FormattableString.Invariant($"{r.Id}={r.Value}") + (r.RecordingId != null ? FormattableString.Invariant($"@{r.UT}:{r.RecordingId}") : "")));
        }

        private static StandingStat Record(double value, double ut, string flight, int rule = 1)
        {
            return new StandingStat { Id = "most-anomalies", RuleNumber = rule, Value = value, UT = ut, RecordingId = flight };
        }

        private void Answers(ICollection<string> notAsked, params StandingStat[] rows)
        {
            source.Stats = new OwnStats(rows, notAsked ?? new string[0]);
        }

        [Fact]
        public void TheNumbers_GoOutWithTheFlights_AndNothingNewIsNothingNew()
        {
            race = new RaceManifest { LadderId = RaceFormat.LadderStandard1 };
            Reach(Anomaly, 50, "a");
            Session();
            Assert.Equal("anomalies=1 flags=0 launches=1 most-anomalies=1@50:a", Numbers(Newest()));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceStats] own numbers: seq=1 rows=4 repeated=0 notAsked=none"));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceStats] Records compared: players=1 ") && l.EndsWith("held most-anomalies=" + Me + "@1"));
            for (int i = 0; i < 2; i++)
            {
                Session();
                Assert.Contains(logLines, l => l.Contains("nothing new: digest="));
                Assert.Equal(1, Newest().Seq);
                Assert.DoesNotContain(logLines, l => l.Contains("own numbers: "));
                StartGame();
                Reach(Anomaly, 50, "a");
            }
        }

        /// <summary>A Parsek of before the numbers shared it, or one that had another rule: one more standing, and no flight of it is late.</summary>
        [Fact]
        public void NumbersAlone_AreSharedOnce_AndMoveNoDate()
        {
            Answers(null);
            Reach("Mun/Landing", 50, "a");
            SessionAt(At(18, 0));
            Assert.Empty(Newest().Stats);
            source.Stats = null;
            Standing s = SessionAt(At(19, 0));
            Assert.Equal("anomalies=0 flags=0 launches=1", Numbers(s));
            Assert.Equal(2, s.Seq);
            Assert.Equal(1, s.Milestones.Single().Since);
            SessionAt(At(20, 0));
            AssertNothingWritten("nothing new: digest=");
            // The next flight has its own time.
            source.Flights.Add(b);
            Assert.Equal(At(21, 0), SessionAt(At(21, 0)).ExportedRealTime);
        }

        /// <summary>Of a mission that waits nothing is known, so what it brought stays; what the others bring is counted.</summary>
        [Theory]
        [InlineData("files-dirty")]
        [InlineData("inert")]
        [InlineData("not-merged")]
        public void WhileAMissionIsHeld_ItsNumbersStay(string reason)
        {
            source.Flights.Add(b);
            Reach(Anomaly, 50, "a");
            Reach(Another, 60, "b");
            const string all = "anomalies=2 flags=0 launches=2 most-anomalies=2@60:b";
            Session();
            Assert.Equal(all, Numbers(Newest()));

            source.Held["t2"] = reason;
            source.Milestones.RemoveAt(1);
            Session();
            AssertNothingWritten("nothing new: digest=");
            // Something else is new: the standing that says so still has them.
            look = new StandingLook { DisplayName = "Ada", Look = 1, SiteSlot = 2 };
            Session();
            Assert.Equal(2, Newest().Seq);
            Assert.Equal(all, Numbers(Newest()));
            Assert.Contains(logLines, l => l.Contains("own numbers: seq=2 rows=4 repeated=3 "));

            // More than it was with the held one is more, and when that one is back all are counted.
            source.Flights.Add(c);
            source.Flights.Add(new FakePublicState.Flight { Id = "d", Tree = "t4" });
            Session();
            Assert.Equal("anomalies=2 flags=0 launches=3 most-anomalies=2@60:b", Numbers(Newest()));
            source.Held.Clear();
            Reach(Another, 60, "b");
            Session();
            Assert.Equal("anomalies=2 flags=0 launches=4 most-anomalies=2@60:b", Numbers(Newest()));
        }

        /// <summary>A mission that is discarded takes its numbers along, also while another one waits.</summary>
        [Fact]
        public void ARecordOfAFlightThatIsGone_Goes()
        {
            source.Flights.Add(b);
            source.Flights.Add(c);
            Answers(null, Record(3, 60, "c"));
            Session();
            source.Flights.Remove(c);
            source.Held["t2"] = "files-dirty";
            Answers(null, Record(1, 50, "a"));
            Session();
            Assert.Equal("most-anomalies=1@50:a", Numbers(Newest()));
        }

        /// <summary>The flights are still being read: the last number stays while its flight is there with its date.</summary>
        [Fact]
        public void AnEntryThatIsNotAskedYet_KeepsItsLastNumber()
        {
            source.Flights.Add(b);
            string[] later = { "most-anomalies" };
            Answers(null, Record(3, 60, "b"));
            Session();
            Answers(later);
            StartGame();
            Answers(later);
            Session();
            AssertNothingWritten("nothing new: digest=");
            Assert.Equal("most-anomalies=3@60:b", Numbers(Newest()));

            source.Flights.Add(c);
            Session();
            Assert.Equal("most-anomalies=3@60:b", Numbers(Newest()));
            Assert.Contains(logLines, l => l.Contains("own numbers: seq=2 rows=1 repeated=1 notAsked=1 (most-anomalies)"));

            source.Flights.Remove(b);
            Session();
            Assert.Equal("", Numbers(Newest()));
        }

        /// <summary>A number by another rule is no better and no worse one, so a held mission does not bring it back.</summary>
        [Fact]
        public void ANumberByAnOlderRule_IsNotKept_WhenThereIsANewOne()
        {
            source.Flights.Add(b);
            Answers(null, Record(9, 60, "b"));
            Session();
            source.Held["t2"] = "files-dirty";
            Answers(null, Record(2, 50, "a", 2));
            Session();
            Assert.Equal("most-anomalies=2@50:a", Numbers(Newest()));
            Assert.Equal(2, Newest().Stats.Single().RuleNumber);
        }

        /// <summary>A newer Parsek of the same player wrote an entry that this one lacks: it cannot stand for it.</summary>
        [Fact]
        public void AnEntryThisBuildLacks_IsNotRepeated()
        {
            Answers(null, new StandingStat { Id = "of-a-later-parsek", RuleNumber = 1, Value = 5, UT = double.NaN });
            Session();
            Assert.Equal("of-a-later-parsek=5", Numbers(Newest()));
            source.Stats = null;
            source.AlsoHeld.Add(new PublicTreeNotReady { TreeId = "t9", Reason = "not-merged" });
            Session();
            Assert.Equal("anomalies=0 flags=0 launches=1", Numbers(Newest()));
        }
    }
}
