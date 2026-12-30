using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What one science lab pays counts once, however often the player goes back to before it
    /// (S3-G1): a load to before the payout gives the lab its data back and stock pays it again.
    /// A payout a saved flight holds happens again on every timeline by itself, so what the lab
    /// pays beside it is new science.
    /// </summary>
    [Collection("Sequential")]
    public class LabPayoutCountedOnceTests : IDisposable
    {
        private const uint LabA = 7100u, LabB = 7200u;
        private readonly List<string> logLines = new List<string>();

        public LabPayoutCountedOnceTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            SpawnIdentityMap.Clear();
        }

        public void Dispose()
        {
            SpawnIdentityMap.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameAction Lab(double ut, long cseq, float science, uint lab = LabA, string flight = null)
            => new GameAction
            {
                UT = ut, CaptureSequence = cseq, Type = GameActionType.ScienceLabEarning,
                ScienceAwarded = science, LabPartId = lab, RecordingId = flight,
            };

        // What the career holds at the end, after rewinds at the given (high water, UT).
        private static double Credited((long hw, double ut)[] rewinds, params GameAction[] rows)
        {
            List<GameAction> sorted = RecalculationEngine.SortActions(rows.ToList());
            LiveOnlyIncome.ApplyAbsorb(sorted,
                rewinds.Select(b => new TimelineBreak { CaptureHighWater = b.hw, UT = b.ut, Kind = "PlainRewind" }).ToList(), 1);
            var module = new ScienceModule();
            module.Reset();
            foreach (GameAction a in sorted) module.ProcessAction(a);
            return module.GetRunningScience();
        }

        private static readonly (long, double)[] RewoundTo100 = { (10L, 100.0) };

        // MUTATION NOTE: without the lab id on the row this credits 80.
        [Theory]
        [InlineData(null)]
        [InlineData("second-visit")]
        public void AVisitNobodyKept_FlownAgainAfterARewind_CountsOnce(string flight)
        {
            GameAction again = Lab(180, 11, 40f, flight: flight);

            Assert.Equal(40.0, Credited(RewoundTo100, Lab(200, 5, 40f), again), 4);
            Assert.Contains(logLines, l => l.Contains("Counted once: reason=payout of lab 7100"));
        }

        [Fact]
        public void TheLargerPayoutStands_AndStocksSecondPaymentIsTakenBack()
        {
            GameAction less = Lab(250, 11, 30f), more = Lab(260, 11, 55f);

            Assert.Equal(40.0, Credited(RewoundTo100, Lab(200, 5, 40f), less), 4);
            Assert.Equal(30f, less.TakeBackScience);
            Assert.Equal(55.0, Credited(RewoundTo100, Lab(200, 5, 40f), more), 4);
            Assert.Equal(40f, more.TakeBackScience);
        }

        [Fact]
        public void APayoutFromBeforeTheRewindDate_IsNotPaidAgain_SoTheNextOneIsNew()
            => Assert.Equal(70.0, Credited(RewoundTo100, Lab(50, 5, 40f), Lab(180, 11, 30f)), 4);

        [Fact]
        public void AnotherLab_IsAnotherPayout()
            => Assert.Equal(70.0, Credited(RewoundTo100, Lab(200, 5, 40f), Lab(180, 11, 30f, LabB)), 4);

        // The saved flight gives the lab back emptied, so what it pays afterwards is new.
        [Fact]
        public void AfterASavedFlight_TheLabsNextPayoutIsNew()
            => Assert.Equal(70.0, Credited(RewoundTo100, Lab(200, 5, 40f, flight: "visit"), Lab(300, 11, 30f)), 4);

        // The same for a visit nobody kept that a saved flight of the lab came after.
        [Fact]
        public void AVisitBeforeASavedFlight_IsInWhatThatFlightGivesBack()
            => Assert.Equal(85.0, Credited(RewoundTo100, Lab(200, 5, 40f), Lab(250, 6, 15f, flight: "visit"),
                Lab(300, 11, 30f)), 4);

        // Nor did the saved flight have to be paid by the lab: it left the lab emptied all the same.
        // MUTATION NOTE: without the flights 40, the 30 taken back though the player never had them.
        [Theory]
        [InlineData(6L, 300.0, 70.0)]  // flown before the rewind, after the visit
        [InlineData(0L, 300.0, 70.0)]  // no ledger row dates it: never taken away on a guess
        [InlineData(11L, 300.0, 40.0)] // flown only on the new timeline: the lab had its data again
        [InlineData(4L, 150.0, 40.0)]  // over before the visit
        public void ASavedFlightThatLeftTheLab_CountsWithoutAPayoutOfItsOwn(long filed, double endUT, double held)
        {
            var rows = new List<GameAction> { Lab(200, 5, 40f), Lab(500, 12, 30f) };
            if (filed > 0)
                rows.Add(new GameAction
                {
                    UT = endUT, CaptureSequence = filed, Type = GameActionType.KerbalAssignment, RecordingId = "visit",
                });
            List<GameAction> sorted = RecalculationEngine.SortActions(rows);
            double absorbed = LiveOnlyIncome.DecideAbsorb(sorted,
                new List<TimelineBreak> { new TimelineBreak { CaptureHighWater = 10, UT = 100, Kind = "PlainRewind" } }, 1,
                lab => new List<LiveOnlyIncome.SavedLabFlight>
                {
                    new LiveOnlyIncome.SavedLabFlight { RecordingId = "visit", EndUT = endUT },
                }).Sum(d => d.Absorbed);

            Assert.Equal(held, 70.0 - absorbed, 4);
        }

        [Fact]
        public void TheFlightsThatLeftALab_AreReadFromTheShipsTheyEndedWith()
        {
            SpawnIdentityMap.Add(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), 1u,
                new Dictionary<uint, uint> { { LabA, 9900u } }, new Dictionary<uint, uint>());
            Recording Left(string id, params uint[] parts)
            {
                var ship = new ConfigNode("VESSEL");
                foreach (uint part in parts) ship.AddNode("PART").AddValue("uid", part.ToString());
                return new Recording { RecordingId = id, ExplicitStartUT = 1, ExplicitEndUT = 300, VesselSnapshot = ship };
            }

            List<LiveOnlyIncome.SavedLabFlight> flights = LiveOnlyIncome.FlightsThatLeftLab(
                new[] { Left("docked", 1u, LabA), Left("put-back", 9900u), Left("other", LabB), new Recording() }, LabA);

            Assert.Equal(new[] { ("docked", 300.0), ("put-back", 300.0) }, flights.Select(f => (f.RecordingId, f.EndUT)));
        }

        // A flight flown only after the rewind says nothing about the visit the rewind undid.
        [Fact]
        public void ASavedFlightOfTheNewTimeline_DoesNotVouchForTheUndoneVisit()
            => Assert.Equal(40.0, Credited(RewoundTo100, Lab(200, 5, 40f), Lab(250, 11, 40f, flight: "visit")), 4);

        [Fact]
        public void RowsFromBeforeTheKey_StayAsTheyAre()
            => Assert.Equal(80.0, Credited(RewoundTo100, Lab(200, 5, 40f, 0u), Lab(180, 11, 40f, 0u)), 4);

        [Fact]
        public void TheLab_IsSavedWithTheRow_AndAbsentFromEveryOther()
        {
            var node = new ConfigNode("ROOT");
            Lab(1, 1, 5f).SerializeInto(node);
            Lab(1, 1, 5f, 0u).SerializeInto(node);
            ConfigNode[] rows = node.GetNodes("GAME_ACTION");

            Assert.Equal(LabA, GameAction.DeserializeFrom(rows[0]).LabPartId);
            Assert.False(rows[1].HasValue(GameAction.LabPartIdKey));
        }

        [Fact]
        public void TheEvent_CarriesTheLab_AndTheRowReadsIt()
        {
            GameStateEvent evt = GameStateRecorder.BuildScienceLabCreditEvent(
                100, 10f, 25f, "ScienceTransmission", "Lab One", labPartId: LabA);

            GameAction row = GameStateEventConverter.ConvertEvent(evt, "rec");

            Assert.Equal(LabA, row.LabPartId);
            Assert.Null(row.ScanBodyName);
        }

        [Fact]
        public void ARecoveryOfTwoLabs_IsOnePayoutForEach()
        {
            var state = new ScienceLabCreditCapture.CallState
            {
                PoolBefore = 10f, Gross = 12f,
                Labs = new List<KeyValuePair<uint, float>>
                {
                    new KeyValuePair<uint, float>(LabA, 5f), new KeyValuePair<uint, float>(LabB, 7f),
                },
            };

            Assert.Equal(new[] { (LabA, 10f, 15f), (LabB, 15f, 22f) },
                ScienceLabCreditCapture.SplitByLab(state, 0u).Select(c => (c.LabPartId, c.Before, c.After)));
            state.Labs = null;
            Assert.Equal(new[] { (LabB, 10f, 22f) },
                ScienceLabCreditCapture.SplitByLab(state, LabB).Select(c => (c.LabPartId, c.Before, c.After)));
        }

        // Parsek gives the parts of a ship it puts back new ids.
        [Fact]
        public void ALabParsekPutBack_IsTheSameLab()
        {
            SpawnIdentityMap.Add(Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), 1u,
                new Dictionary<uint, uint> { { LabA, 9900u } }, new Dictionary<uint, uint>());

            Assert.Equal(LabA, ScienceLabCreditCapture.SplitByLab(
                new ScienceLabCreditCapture.CallState { Gross = 1f }, 9900u).Single().LabPartId);
        }
    }
}
