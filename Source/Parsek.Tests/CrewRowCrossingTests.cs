using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The flight clock passes crew assignment rows with no recalculation
    /// (<see cref="LedgerOrchestrator.ClockPassesCrewRowsOnly"/>, todo
    /// LEDGER-CLOCK-CROSSING-STALL). Each career here is flown twice over the same clocks, once
    /// recalculating at every row and once passing the crew rows, and the whole career state is
    /// compared after every frame: a difference is a thing that needed the recalculation.
    /// </summary>
    [Collection("Sequential")]
    public class CrewRowCrossingTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Bill = "Bill Kerman";
        private const string Val = "Valentina Kerman";
        private const string StandIn = "Leia Kerman";
        private const double Far = 9000.0;

        private readonly ITestOutputHelper output;

        public CrewRowCrossingTests(ITestOutputHelper output)
        {
            this.output = output;
            CareerSaveFixture.Reset();
        }

        public void Dispose()
        {
            ParsekFlight.RewatchVisitForLedgerWalksOverrideForTesting = null;
            CareerSaveFixture.Reset();
        }

        // ---- a small career ----

        // Fixed ids: two builds of one career must be the same career.
        private static void Add(GameAction row)
        {
            row.ActionId = "act_" + Ledger.Actions.Count;
            Ledger.AddAction(row);
        }

        private static void Flight(string id, string kerbal, double startUT, double endUT,
            KerbalEndState end)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("crew", kerbal);
            var rec = new Recording
            {
                TreeId = "tree-" + id,
                RecordingId = id,
                VesselName = id,
                VesselSnapshot = snapshot,
                GhostVisualSnapshot = snapshot,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { kerbal, end } },
                CrewEndStatesResolved = true
            };
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = id, RootRecordingId = id };
            tree.AddOrReplaceRecording(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Add(new GameAction
            {
                UT = startUT,
                Type = GameActionType.KerbalAssignment,
                RecordingId = id,
                KerbalName = kerbal,
                KerbalRole = "Pilot",
                StartUT = (float)startUT,
                EndUT = (float)endUT,
                KerbalEndStateField = end,
                Sequence = 1
            });
        }

        private static void Funds(double ut, float amount) => Add(new GameAction
        {
            UT = ut,
            Type = GameActionType.FundsEarning,
            FundsAwarded = amount,
            FundsSource = FundsEarningSource.Other
        });

        private static void Career(Action rows)
        {
            Add(new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 25000f });
            rows();
            Funds(Far, 100f);
        }

        // ---- flying it both ways ----

        private static FlightClockRun Fly(bool passCrewRows, Action career, double[] clocks, Action<int, FlightClockRun> atFrame)
        {
            CareerSaveFixture.Reset();
            career();
            var run = new FlightClockRun { PassCrewRows = passCrewRows };
            run.LoadAt(clocks[0]);
            atFrame(0, run);
            for (int i = 1; i < clocks.Length; i++)
            {
                run.Frame(clocks[i]);
                atFrame(i, run);
            }
            return run;
        }

        private static string Digest(List<string> lines)
        {
            using (var sha = SHA256.Create())
            {
                foreach (string line in lines)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(line + "\n");
                    sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return BitConverter.ToString(sha.Hash);
            }
        }

        /// <summary>Flies the career both ways, asserts the state is the same after every frame,
        /// and returns the run that passes crew rows. Only a digest of each frame is kept (one
        /// state of a long career is many megabytes); a differing frame is flown to again.</summary>
        private static FlightClockRun SameCareer(Action career, params double[] clocks) =>
            SameCareer(career, clocks, ut => true);

        private static FlightClockRun SameCareer(Action career, double[] clocks, Func<double, bool> compareAt)
        {
            var walked = new string[clocks.Length];
            Fly(false, career, clocks, (i, r) => walked[i] = compareAt(clocks[i]) ? Digest(r.Career()) : null);
            int differs = -1;
            FlightClockRun passed = Fly(true, career, clocks, (i, r) =>
            {
                if (differs < 0 && compareAt(clocks[i]) && Digest(r.Career()) != walked[i])
                    differs = i;
            });
            if (differs >= 0)
            {
                double[] upTo = clocks.Take(differs + 1).ToArray();
                List<string> before = null, after = null;
                Fly(false, career, upTo, (i, r) => { if (i == differs) before = r.Career(); });
                Fly(true, career, upTo, (i, r) => { if (i == differs) after = r.Career(); });
                Assert.True(false, "the career differs at UT " + clocks[differs] + ":\n"
                    + string.Join("\n", CareerStateDump.Diff(before, after).Take(30)));
            }
            return passed;
        }

        [Fact]
        public void OverlappingAssignmentsOfOneKerbal_ArePassed_AndLeaveTheSameCareer()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 400.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 200.0, 300.0, KerbalEndState.Recovered);
                Flight("c", Jeb, 350.0, 600.0, KerbalEndState.Recovered);
            }), 50, 100, 150, 200, 250, 300, 350, 399, 400, 500, 600, 700);
            Assert.Equal(new[] { 100.0, 200.0, 350.0 }, run.Passed);
            Assert.Empty(run.Recalculated);
            Assert.Equal(new[] { 600.0 }, run.Released);
        }

        [Fact]
        public void AnOpenEndedReservation_IsPassed_AndNeverReleased()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
                Flight("a", Jeb, 100.0, 200.0, KerbalEndState.Aboard)), 50, 100, 200, 5000);
            Assert.Equal(new[] { 100.0 }, run.Passed);
            // At 200 his last saved flight is over, so his stand-in is judged again (design
            // 9.4.1); he himself stays held.
            Assert.Equal(new[] { 200.0 }, run.Released);
            Assert.True(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
        }

        [Fact]
        public void AStandInReleasedAndNeededAgainAtTheCrossedMoment()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered);
                Flight("b", StandIn, 200.0, 300.0, KerbalEndState.Recovered);
                Flight("c", Bill, 300.0, 500.0, KerbalEndState.Recovered);
                SeatStandIn(Jeb, StandIn);
            }), 50, 100, 200, 250, 300, 301, 500, 600);
            Assert.Equal(new[] { 100.0, 200.0, 300.0 }, run.Passed);
            Assert.Contains(300.0, run.Released);
            Assert.Contains(500.0, run.Released);
        }

        [Fact]
        public void AStandInHeldForTheFlightHeFlewInTheOwnersSeat_IsPassed_AndReleasedAtItsEnd()
        {
            // The recorder's shape: the row names the owner, the seat record names who flew.
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 120.0, 250.0, KerbalEndState.Recovered);
                RecordingStore.CommittedRecordings[1].GhostVisualSnapshot
                    .AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", Jeb + "|" + StandIn);
                SeatStandIn(Jeb, StandIn);
            }), 50, 100, 120, 200, 250, 251, 300, 400);
            Assert.Equal(new[] { 100.0, 120.0 }, run.Passed);
            Assert.Equal(new[] { 250.0, 300.0 }, run.Released);
        }

        private static void SeatStandIn(string owner, string standIn)
        {
            var node = new ConfigNode("PARSEK");
            ConfigNode slot = node.AddNode("KERBAL_SLOTS").AddNode("SLOT");
            slot.AddValue("owner", owner);
            slot.AddValue("trait", "Pilot");
            slot.AddNode("CHAIN_ENTRY").AddValue("name", standIn);
            LedgerOrchestrator.Initialize();
            LedgerOrchestrator.Kerbals.LoadSlots(node);
        }

        [Fact]
        public void AKerbalACommittedFlightLosesLater_KeepsTheRecalculation_AndItsSlot()
        {
            // Jeb is at home and booked at 50, so somebody stands in for him until his last
            // flight ends at 350; from there the slot reads gone, and it is saved with the game.
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 200.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 300.0, 350.0, KerbalEndState.Dead);
            }), 50, 100, 200, 300, 350, 400);
            Assert.Equal(new[] { 100.0, 300.0 }, run.Recalculated);
            Assert.Empty(run.Passed);
            Assert.True(LedgerOrchestrator.Kerbals.Slots[Jeb].OwnerPermanentlyGone);
        }

        [Fact]
        public void AStandInForAKerbalLostLater_KeepsTheRecalculation_AndNobodyCoversTheStandIn()
        {
            // The stand-in is away on a flight of his own while Jeb is held: nobody is given in
            // his place (design 9.4.1 rule 4).
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 400.0, KerbalEndState.Recovered);
                Flight("b", StandIn, 200.0, 800.0, KerbalEndState.Recovered);
                Flight("c", Jeb, 500.0, 550.0, KerbalEndState.Dead);
                SeatStandIn(Jeb, StandIn);
            }), 50, 100, 200, 300, 500, 600, 800);
            Assert.Contains(200.0, run.Recalculated);
            Assert.Equal(new[] { StandIn }, LedgerOrchestrator.Kerbals.Slots[Jeb].Chain);
        }

        [Fact]
        public void ARecoveryNextToTheRow_TakesTheRecalculation_AndTheHoldEndsThere()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 200.0, KerbalEndState.Aboard);
                Flight("b", Bill, 399.5, 600.0, KerbalEndState.Recovered);
                Add(new GameAction
                {
                    UT = 400.0, Type = GameActionType.KerbalRecovered, RecordingId = "a", KerbalName = Jeb
                });
            }), 50, 100, 399.5, 400, 450, 600, 700);
            Assert.Equal(new[] { 400.0 }, run.Recalculated);
        }

        [Fact]
        public void ACrewHold_EndsAtItsTime_WithNoRowNearIt()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered)), 50, 100, 299, 300, 400);
            Assert.Empty(run.Recalculated);
            Assert.Equal(new[] { 300.0 }, run.Released);
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
        }

        [Fact]
        public void AReleaseWhoseWalkThrows_IsTriedOnce_AndAgainAtTheNextCrewRow()
        {
            CareerSaveFixture.Reset();
            Career(() =>
            {
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered);
                Flight("b", Bill, 400.0, 900.0, KerbalEndState.Recovered);
                Flight("c", Bill, 500.0, 900.0, KerbalEndState.Recovered);
            });
            var run = new FlightClockRun();
            run.LoadAt(50.0);
            run.Frame(100.0);
            bool broken = true;
            int attempts = 0;
            ParsekLog.TestSinkForTesting = line =>
            {
                if (line.Contains("Kerbal reservation release due"))
                    attempts++;
                if (broken && line.Contains("RecalculateAndPatch:"))
                    throw new InvalidOperationException("the walk is broken");
            };
            ParsekLog.VerboseOverrideForTesting = true;
            for (int i = 0; i < 20; i++)
                run.Frame(300.0 + i);
            Assert.Equal(1, attempts);
            Assert.True(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));

            broken = false;
            run.Frame(400.0);
            run.Frame(500.0);
            Assert.Equal(new[] { 400.0 }, run.Recalculated);
            Assert.Equal(new[] { 100.0, 500.0 }, run.Passed);
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARescuedKerbal_GetsAStandIn_WhenTheRescueFlightEnds_NotAtHisRow(bool passCrewRows)
        {
            double[] clocks = { 50, 100, 200, 250, 300, 400 };
            var chain = new List<int>();
            FlightClockRun run = Fly(passCrewRows, () => Career(() =>
            {
                Flight("v", Val, 100.0, 300.0, KerbalEndState.Recovered);
                Add(new GameAction
                {
                    UT = 200.0, Type = GameActionType.KerbalRescue, RecordingId = "v", KerbalName = Val, KerbalRole = "Pilot"
                });
                Flight("w", Val, 400.0, 800.0, KerbalEndState.Recovered);
            }), clocks, (i, r) => chain.Add(LedgerOrchestrator.Kerbals.Slots.ContainsKey(Val)
                ? LedgerOrchestrator.Kerbals.Slots[Val].Chain.Count : 0));
            // At home from 300 with a flight at 400 ahead (design 9.4.1).
            Assert.Equal(new[] { 0, 0, 0, 0, 1, 1 }, chain);
            Assert.Equal(passCrewRows, run.Passed.Contains(100.0));
        }

        [Fact]
        public void AnotherRowInTheSameFrame_Recalculates_OverTheWholeStretchSinceTheLastOne()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
            {
                Flight("a", Jeb, 100.0, 900.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 200.0, 800.0, KerbalEndState.Recovered);
                Funds(200.5, 500f);
            }), 50, 100, 150, 201, 250);
            Assert.Equal(new[] { 100.0 }, run.Passed);
            Assert.Equal(new[] { 201.0 }, run.Recalculated);
            // The building hook's window starts at the last recalculation, not at the passed row.
            Assert.Equal(new KeyValuePair<double, double>(50.0, 201.0), run.Windows.Single());
        }

        [Fact]
        public void TheClockMovingBackBehindAPassedRow_Recalculates()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered)), 50, 100, 150, 90, 100, 110);
            Assert.Equal(new[] { 90.0 }, run.Recalculated);
            Assert.Equal(new[] { 100.0, 100.0 }, run.Passed);
        }

        [Fact]
        public void TheClockMovingBackBehindAnEndedHold_HoldsTheKerbalAgain()
        {
            FlightClockRun run = SameCareer(() => Career(() =>
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered)), 50, 100, 300, 250);
            Assert.Equal(new[] { 250.0 }, run.Recalculated);
            Assert.True(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
        }

        [Theory]
        [InlineData(150.0)] // a scene change or a save loaded at the same clock
        [InlineData(60.0)]  // a rewind to before the passed row
        [InlineData(350.0)] // a warp past the end of the hold
        public void ASceneLoadedAfterAPassedRow_StartsFromTheSameCareer(double loadUT)
        {
            List<string>[] careers = new[] { false, true }.Select(passCrewRows =>
            {
                FlightClockRun run = Fly(passCrewRows, () => Career(() =>
                    Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered)), new[] { 50.0, 100.0, 150.0 }, (i, r) => { });
                var saved = new ConfigNode("PARSEK");
                LedgerOrchestrator.Kerbals.SaveSlots(saved);
                LedgerOrchestrator.Kerbals.LoadSlots(saved);
                run.LoadAt(loadUT);
                List<string> career = run.Career();
                career.Add("saved slots " + saved);
                return career;
            }).ToArray();
            Assert.Empty(CareerStateDump.Diff(careers[0], careers[1]));
        }

        [Fact]
        public void TheLastRowOfTheLedger_KeepsTheRecalculation()
        {
            FlightClockRun run = SameCareer(() =>
            {
                Add(new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 25000f });
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 200.0, 300.0, KerbalEndState.Recovered);
            }, 50, 100, 200, 250, 300);
            Assert.Equal(new[] { 100.0 }, run.Passed);
            Assert.Equal(new[] { 200.0 }, run.Recalculated);
        }

        [Fact]
        public void AStockPoolThatMoved_KeepsTheRecalculation_UnlessAFlightTreeDefersThePatch()
        {
            Action career = () => Career(() => Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered));
            CareerSaveFixture.Reset();
            career();
            var run = new FlightClockRun();
            run.LoadAt(50.0);
            KspStatePatcher.LivePoolsMovedProviderForTesting = () => true;
            Assert.False(LedgerOrchestrator.ClockPassesCrewRowsOnly(50.0, 100.0));
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => true;
            Assert.True(LedgerOrchestrator.ClockPassesCrewRowsOnly(50.0, 100.0));
        }

        [Fact]
        public void APatchAFlightTreeDeferred_IsMadeAtTheFirstRowAfterTheTreeIsGone()
        {
            CareerSaveFixture.Reset();
            Career(() =>
            {
                Funds(90.0, 500f);
                Flight("a", Jeb, 100.0, 400.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 200.0, 400.0, KerbalEndState.Recovered);
                Flight("c", Jeb, 300.0, 400.0, KerbalEndState.Recovered);
            });
            bool recording = true;
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => recording;
            var run = new FlightClockRun();
            run.LoadAt(50.0);
            run.Frame(90.0);
            run.Frame(100.0);
            recording = false;
            run.Frame(200.0);
            run.Frame(300.0);
            Assert.Equal(new[] { 90.0, 200.0 }, run.Recalculated);
            Assert.Equal(new[] { 100.0, 300.0 }, run.Passed);
        }

        [Fact]
        public void PoolMoved_ReadsTheLastPatch()
        {
            var reference = new StockPoolReferenceState(StockPool.Funds);
            Assert.True(KspStatePatcher.PoolMoved(reference, 100.0, 0.01));
            reference.Initialized = true;
            reference.LastWritten = 100.0;
            Assert.False(KspStatePatcher.PoolMoved(reference, 100.0, 0.01));
            Assert.True(KspStatePatcher.PoolMoved(reference, 101.0, 0.01));
        }

        // ---- a row its own live event already recalculated (a deployed experiment's result) ----

        /// <summary>One flight or scene in which the result of a deployed experiment arrives at
        /// <paramref name="resultUT"/>, before the frame at <paramref name="frameUT"/>.</summary>
        private static List<string> FlyWithResults(
            bool passes, bool sceneCursor, Action career, double[] results, double frameUT,
            double[] later, out FlightClockRun run, out int walksInTheFrame,
            Func<double, double, bool> rule = null)
        {
            CareerSaveFixture.Reset();
            career();
            run = new FlightClockRun { PassCrewRows = passes };
            if (sceneCursor)
                UseSceneRule(run);
            if (rule != null)
                run.PassRule = rule;
            run.LoadAt(50.0);
            int walks = 0;
            LedgerTimelineSignal.OnTimelineDataChanged = () => walks++;
            for (int i = 0; i < results.Length; i++)
            {
                run.Clock = results[i];
                Assert.True(LedgerOrchestrator.TryRecordKscScienceSubject(new PendingScienceSubject
                {
                    subjectId = "deployedSeismicSensor@MunSrfLandedMidlands" + i,
                    science = 1.5f + i,
                    subjectMaxValue = 40f,
                    captureUT = results[i],
                    reasonKey = "ScienceTransmission",
                    recordingId = "",
                    captureActionId = "act_result_" + i,
                }, vesselName: null));
            }
            run.Frame(frameUT);
            walksInTheFrame = walks;
            foreach (double ut in later)
                run.Frame(ut);
            return run.Career();
        }

        private static void UseSceneRule(FlightClockRun run) =>
            run.PassRule = LedgerOrchestrator.ClockPassesRecalculatedRowsOnly;

        [Theory]
        [InlineData(false, false)] // nothing committed ahead: the result is the last row
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ADeployedExperimentResult_RecalculatesOnce_AndLeavesTheSameCareer(
            bool committedAhead, bool sceneCursor)
        {
            Action career = () =>
            {
                Add(new GameAction { UT = 0.0, Type = GameActionType.FundsInitial, InitialFunds = 25000f });
                Add(new GameAction { UT = 0.0, Type = GameActionType.ScienceInitial, InitialScience = 3f });
                Funds(40.0, 300f);
                if (committedAhead)
                    Funds(400.0, 700f);
            };
            double[] later = committedAhead ? new[] { 150.0, 401.0, 450.0 } : new[] { 150.0 };
            FlightClockRun walked, passed;
            int before, after;
            List<string> twice = FlyWithResults(
                false, sceneCursor, career, new[] { 100.0 }, 100.02, later, out walked, out before);
            List<string> once = FlyWithResults(
                true, sceneCursor, career, new[] { 100.0 }, 100.02, later, out passed, out after);
            Assert.Equal(2, before);
            Assert.Equal(1, after);
            Assert.Equal(new[] { 100.02 }, passed.Passed);
            Assert.Equal(committedAhead ? new[] { 401.0 } : new double[0], passed.Recalculated);
            Assert.Empty(CareerStateDump.Diff(twice, once));
        }

        [Fact]
        public void TwoResultsInOneFrame_RecalculateOnceEach()
        {
            int walks;
            FlightClockRun run;
            FlyWithResults(true, false, () => Career(() => { }), new[] { 100.0, 100.0 }, 100.02,
                new double[0], out run, out walks);
            Assert.Equal(2, walks);
            Assert.Equal(new[] { 100.02 }, run.Passed);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ACommittedRowBesideTheResult_KeepsTheClocksRecalculation(bool sceneCursor)
        {
            int walks;
            FlightClockRun run;
            FlyWithResults(true, sceneCursor, () => Career(() => Funds(99.0, 700f)), new[] { 100.0 }, 100.02,
                new double[0], out run, out walks);
            Assert.Equal(2, walks);
            Assert.Empty(run.Passed);
            Assert.Equal(new[] { 100.02 }, run.Recalculated);
            Assert.Equal(new KeyValuePair<double, double>(50.0, 100.02), run.Windows.Single());
        }

        [Fact]
        public void ACrewRowBesideTheResult_IsPassedInFlight_AndRecalculatesAtTheSpaceCenter()
        {
            Action career = () => Career(() =>
            {
                Flight("a", Jeb, 99.0, 900.0, KerbalEndState.Recovered);
                Flight("b", Jeb, 200.0, 800.0, KerbalEndState.Recovered);
            });
            int walks;
            FlightClockRun run;
            FlyWithResults(true, false, career, new[] { 100.0 }, 100.02, new double[0], out run, out walks);
            Assert.Equal(new[] { 100.02 }, run.Passed);
            FlyWithResults(true, true, career, new[] { 100.0 }, 100.02, new double[0], out run, out walks);
            Assert.Equal(new[] { 100.02 }, run.Recalculated);
        }

        [Fact]
        public void TheClockMovingBackBehindTheResult_TakesItsRecalculationAgain()
        {
            int walks;
            FlightClockRun run;
            FlyWithResults(true, false, () => Career(() => { }), new[] { 100.0 }, 100.02,
                new[] { 80.0, 101.0 }, out run, out walks);
            Assert.Equal(new[] { 100.02 }, run.Passed);
            // Back to 80 leaves the result ahead of the clock; reaching it again applies it.
            Assert.Equal(new[] { 80.0, 101.0 }, run.Recalculated);
        }

        [Fact]
        public void AResultHeldByAnOpenBatch_OrBehindAHeldLedgerFloor_KeepsTheClocksRecalculation()
        {
            CareerSaveFixture.Reset();
            Career(() => { });
            var run = new FlightClockRun();
            run.LoadAt(50.0);
            var row = new GameAction
            {
                ActionId = "act_result", UT = 100.0, Type = GameActionType.ScienceEarning,
                SubjectId = "deployedSeismicSensor@MunSrfLandedMidlands", ScienceAwarded = 2f, SubjectMaxValue = 40f
            };
            Ledger.AddAction(row);
            LiveBookedRows.Note(new[] { row });
            // Booked, its recalculation not run yet.
            Assert.False(LedgerOrchestrator.ClockPassesCrewRowsOnly(50.0, 100.0));
            LedgerOrchestrator.RecalculateAndPatchForLiveTimelineEvent(100.0, "ksc-science");
            Assert.True(LedgerOrchestrator.ClockPassesCrewRowsOnly(50.0, 100.0));
            LedgerHeldWindow.InstallAfterLoad(20.0, 60.0, "test");
            Assert.True(LedgerHeldWindow.IsSet);
            Assert.False(LedgerOrchestrator.ClockPassesCrewRowsOnly(60.0, 100.0));
        }

        // ---- a rewatch visit leaves the rows that only move a pool to its next recalculation ----

        private static FlightClockRun FlyVisit(bool inVisit, Action career, double[] clocks)
        {
            ParsekFlight.RewatchVisitForLedgerWalksOverrideForTesting = () => inVisit;
            CareerSaveFixture.Reset();
            career();
            var run = new FlightClockRun { PassRule = ParsekFlight.FlightClockPassesWithoutRecalculation };
            run.LoadAt(clocks[0]);
            for (int i = 1; i < clocks.Length; i++)
                run.Frame(clocks[i]);
            return run;
        }

        private static void Pool(double ut, GameActionType type) => Add(new GameAction
        {
            UT = ut,
            Type = type,
            FundsAwarded = 100f,
            ScienceAwarded = 2f,
            SubjectId = "crewReport@DunaInSpaceHigh" + ut,
            SubjectMaxValue = 40f,
            MilestoneId = type == GameActionType.MilestoneAchievement ? "Duna/Flyby" : null,
            MilestoneFundsAwarded = 1000f,
            NominalRep = 3f,
            NominalPenalty = 1f,
        });

        private static void DunaMission() => Career(() =>
        {
            Pool(100.0, GameActionType.ScienceEarning);
            Pool(110.0, GameActionType.FundsEarning);
            Pool(110.0, GameActionType.ReputationPenalty);
            Pool(120.0, GameActionType.MilestoneAchievement);
            Flight("a", Jeb, 130.0, 100000.0, KerbalEndState.Recovered);
            Pool(140.0, GameActionType.ReputationEarning);
            Add(new GameAction { UT = 200.0, Type = GameActionType.FacilityUpgrade, FacilityId = "SpaceCenter/LaunchPad", ToLevel = 2, FacilityCost = 500f });
            Pool(300.0, GameActionType.ScienceEarning);
        });

        [Fact]
        public void InARewatchVisit_ThePoolRowsWaitForTheNextRecalculation_WhichLeavesTheSameCareer()
        {
            double[] toTheBuilding = { 50, 100, 110, 120, 130, 140, 200 };
            FlightClockRun play = FlyVisit(false, DunaMission, toTheBuilding);
            List<string> walkedAtEachRow = play.Career();
            FlightClockRun visit = FlyVisit(true, DunaMission, toTheBuilding);

            Assert.Equal(new[] { 100.0, 110.0, 120.0, 140.0, 200.0 }, play.Recalculated);
            Assert.Equal(new[] { 200.0 }, visit.Recalculated);
            Assert.Equal(new[] { 100.0, 110.0, 120.0, 130.0, 140.0 }, visit.Passed);
            Assert.Empty(CareerStateDump.Diff(walkedAtEachRow, visit.Career()));
            // The building hook still gets the whole stretch since the last recalculation.
            Assert.Equal(new KeyValuePair<double, double>(50.0, 200.0), visit.Windows.Single());
        }

        [Fact]
        public void InARewatchVisit_TheLastRowOfTheLedger_AndAClockThatMovesBack_StillRecalculate()
        {
            FlightClockRun run = FlyVisit(true, DunaMission, new[] { 210.0, 300.0, 250.0, 301.0, Far });
            Assert.Equal(new[] { 250.0, Far }, run.Recalculated);
            Assert.Equal(new[] { 300.0, 301.0 }, run.Passed);
        }

        [Fact]
        public void InARewatchVisit_AMovedPoolIsExpected_ElsewhereItRecalculates()
        {
            // Set by the career: the fixture's reset clears it.
            Action<Action> moved = career =>
            {
                career();
                KspStatePatcher.LivePoolsMovedProviderForTesting = () => true;
            };
            FlightClockRun run = FlyVisit(true, () => moved(DunaMission), new[] { 50.0, 100.0 });
            Assert.Equal(new[] { 100.0 }, run.Passed);
            run = FlyVisit(false, () => moved(() => Career(() =>
                Flight("a", Jeb, 100.0, 900.0, KerbalEndState.Recovered))), new[] { 50.0, 100.0 });
            Assert.Equal(new[] { 100.0 }, run.Recalculated);
        }

        [Theory]
        [InlineData(false, 2)]
        [InlineData(true, 0)]
        public void AStationsResult_InARewatchVisit_IsBooked_AndWaitsForTheNextRecalculation(bool inVisit, int walksExpected)
        {
            Func<bool> installed = RewatchHooks.IsInVisitFlight;
            RewatchHooks.IsInVisitFlight = () => inVisit;
            ParsekFlight.RewatchVisitForLedgerWalksOverrideForTesting = () => inVisit;
            try
            {
                int walks;
                FlightClockRun run;
                FlyWithResults(true, false, () => Career(() => { }), new[] { 100.0, 101.0 }, 101.02,
                    new double[0], out run, out walks, ParsekFlight.FlightClockPassesWithoutRecalculation);
                Assert.Equal(walksExpected, walks);
                Assert.Equal(new[] { 101.02 }, run.Passed);
                Assert.Equal(2, Ledger.Actions.Count(a => a.Type == GameActionType.ScienceEarning));
                run.Frame(Far);
                Assert.Equal(new[] { Far }, run.Recalculated);
                Assert.Equal(4.0, LedgerOrchestrator.Science.GetRunningScience(), 3);
            }
            finally
            {
                RewatchHooks.IsInVisitFlight = installed;
            }
        }

        [Fact]
        public void OnlyRowsThatChangeNothingButAPoolOrAWorldFirst_AreLeftToTheNextRecalculation()
        {
            var left = Enum.GetValues(typeof(GameActionType)).Cast<GameActionType>()
                .Where(LedgerOrchestrator.IsPoolOrWorldFirstRow).ToArray();
            Assert.Equal(new[]
            {
                GameActionType.ScienceEarning, GameActionType.FundsEarning, GameActionType.MilestoneAchievement,
                GameActionType.ReputationEarning, GameActionType.ReputationPenalty,
                GameActionType.ScienceLabEarning, GameActionType.StockPoolAdjustment,
                GameActionType.MilestoneKindAchieved, GameActionType.MilestoneRecordReached,
            }, left);
        }

        // ---- the decision over rows alone ----

        private static GameAction Row(GameActionType type, double ut) =>
            new GameAction { Type = type, UT = ut, KerbalName = Jeb, DeadlineUT = double.NaN };

        private static string Why(params GameAction[] rows) =>
            LedgerOrchestrator.WhyCrossingRecalculates(rows, 100.0, 200.0, r => 180.0, r => true);

        [Fact]
        public void OnlyCrewAssignments_MayBePassed()
        {
            GameAction ahead = Row(GameActionType.FundsEarning, 300.0);
            foreach (GameActionType type in Enum.GetValues(typeof(GameActionType)))
            {
                string why = Why(Row(type, 150.0), ahead);
                if (type == GameActionType.KerbalAssignment || RecalculationEngine.IsSeedType(type))
                    Assert.Null(why);
                else
                    Assert.NotNull(why);
            }
            // The stock pool reference, which the game saves, never counts one either.
            foreach (StockPool pool in Enum.GetValues(typeof(StockPool)))
                Assert.False(StockPoolReference.IsPoolRow(pool, Row(GameActionType.KerbalAssignment, 150.0)));
        }

        [Fact]
        public void AContractDeadlineInTheStretch_KeepsTheRecalculation()
        {
            GameAction assignment = Row(GameActionType.KerbalAssignment, 150.0);
            GameAction ahead = Row(GameActionType.FundsEarning, 300.0);
            foreach (var cell in new[] { (99.0, false), (100.0, true), (150.0, true), (200.0, true), (201.0, false) })
            {
                GameAction accept = Row(GameActionType.ContractAccept, 10.0);
                accept.DeadlineUT = cell.Item1;
                Assert.Equal(cell.Item2, Why(accept, assignment, ahead) == "contract deadline");
            }
        }

        private static GameAction ContractRow(GameActionType type, double ut, string contractId = "c1") =>
            new GameAction { Type = type, UT = ut, ContractId = contractId, DeadlineUT = double.NaN };

        // The stretch is (100, 200]; the contract was accepted at 10 with its deadline at 150.
        [Theory]
        [InlineData(GameActionType.ContractComplete, 50.0, "c1", false, null)]        // completed on time, long before
        [InlineData(GameActionType.ContractFail, 50.0, "c1", false, null)]            // failed before
        [InlineData(GameActionType.ContractCancel, 50.0, "c1", false, null)]          // cancelled before
        [InlineData(GameActionType.ContractComplete, 250.0, "c1", false, "contract deadline")] // resolved in the future
        [InlineData(GameActionType.ContractComplete, 10.0, "c1", false, "contract deadline")]  // at the accept's UT: order unread
        [InlineData(GameActionType.ContractComplete, 50.0, "c2", false, "contract deadline")]  // another contract
        [InlineData(GameActionType.ContractComplete, 50.0, "c1", true, "contract deadline")]   // tombstoned
        [InlineData(GameActionType.ContractParameterComplete, 50.0, "c1", false, "contract deadline")]
        public void AContractDeadlineInTheStretch_OfAContractResolvedBeforeIt_IsPassed(
            GameActionType resolution, double resolutionUT, string contractId, bool tombstoned, string expected)
        {
            GameAction accept = ContractRow(GameActionType.ContractAccept, 10.0);
            accept.DeadlineUT = 150.0;
            GameAction resolved = ContractRow(resolution, resolutionUT, contractId);
            resolved.ActionId = "resolution";
            GameAction[] rows =
            {
                accept, resolved, Row(GameActionType.KerbalAssignment, 150.0), Row(GameActionType.FundsEarning, 300.0)
            };
            // A resolution in the future lies ahead of the stretch: the row itself is not crossed.
            int passedDeadlines;
            string why = LedgerOrchestrator.WhyCrossingRecalculates(rows, 100.0, 200.0, r => 180.0, r => true,
                r => tombstoned && r.ActionId == "resolution", out passedDeadlines);
            Assert.Equal(expected, why);
            Assert.Equal(expected == null ? 1 : 0, passedDeadlines);
            // The overload without tombstones reads the same rows the same way.
            if (!tombstoned)
                Assert.Equal(expected, Why(rows));
        }

        [Fact]
        public void ACompletionAtTheDeadline_IsLate_UnlessItIsAGapTakeoverRow()
        {
            // The walk reads a completion at the deadline as late: the deadline still fails it.
            GameAction accept = ContractRow(GameActionType.ContractAccept, 10.0);
            accept.DeadlineUT = 50.0;
            GameAction complete = ContractRow(GameActionType.ContractComplete, 50.0);
            Assert.False(LedgerOrchestrator.IsContractResolvedForDeadlineByClock(
                new[] { accept, complete }, accept, 200.0, null));
            complete.TakeoverId = "gap-1";
            Assert.True(LedgerOrchestrator.IsContractResolvedForDeadlineByClock(
                new[] { accept, complete }, accept, 200.0, null));
            // A resolution after the clock resolves nothing yet.
            Assert.False(LedgerOrchestrator.IsContractResolvedForDeadlineByClock(
                new[] { accept, complete }, accept, 40.0, null));
        }

        private static void Contract(double acceptUT, double deadlineUT, GameActionType? resolution, double resolutionUT)
        {
            Add(new GameAction
            {
                UT = acceptUT, Type = GameActionType.ContractAccept, ContractId = "c1", ContractType = "PartTest",
                AdvanceFunds = 1000f, DeadlineUT = deadlineUT, FundsPenalty = 4000f, RepPenalty = 5f
            });
            if (resolution.HasValue)
                Add(new GameAction
                {
                    UT = resolutionUT, Type = resolution.Value, ContractId = "c1", ContractType = "PartTest",
                    FundsReward = 3000f, RepReward = 4f, FundsPenalty = 4000f, RepPenalty = 5f
                });
        }

        private static void CareerWithAContract(GameActionType? resolution) => Career(() =>
        {
            Contract(20.0, 250.0, resolution, 60.0);
            Flight("a", Jeb, 100.0, 900.0, KerbalEndState.Recovered);
            Flight("b", Jeb, 300.0, 800.0, KerbalEndState.Recovered);
        });

        [Theory]
        [InlineData(GameActionType.ContractComplete)]
        [InlineData(GameActionType.ContractFail)]
        [InlineData(GameActionType.ContractCancel)]
        public void TheDeadlineOfAContractResolvedLongBefore_IsPassed_AndLeavesTheSameCareer(GameActionType resolution)
        {
            // The rewatch of 2026-12-19 (todo REWATCH-ATMO-ENTRY-RECALC): the clock reached two
            // crew rows at the atmosphere entry, and the deadline of a contract completed years
            // before lay in the stretch since the last recalculation.
            FlightClockRun run = SameCareer(() => CareerWithAContract(resolution),
                70, 100, 200, 260, 300, 400, 800, 900, 1000);
            Assert.Equal(new[] { 100.0, 300.0 }, run.Passed);
            Assert.Empty(run.Recalculated);
        }

        [Fact]
        public void TheDeadlineOfAnOpenContract_KeepsTheRecalculation()
        {
            FlightClockRun run = SameCareer(() => CareerWithAContract(null), 70, 100, 200, 260, 300, 400);
            Assert.Equal(new[] { 100.0 }, run.Passed);
            Assert.Equal(new[] { 300.0 }, run.Recalculated);
            Assert.Equal(new[] { "flight-clock" }, run.Reasons);
        }

        [Fact]
        public void APassedResolvedDeadline_IsLogged()
        {
            CareerSaveFixture.Reset();
            CareerWithAContract(GameActionType.ContractComplete);
            var run = new FlightClockRun();
            run.LoadAt(70.0);
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            run.Frame(100.0);
            run.Frame(300.0);
            Assert.Contains(lines, l => l.Contains("[LedgerOrchestrator]")
                && l.Contains("Flight clock crossing: window=(100, 300] passed, crew assignments only")
                && l.Contains("deadlines of contracts resolved before the stretch read as nothing due: 1"));
        }

        // ---- the same walks inside a Mission Rewatch visit, with their Verbose lines off ----

        private static List<string> FlyRewatch(bool inVisit, Action career, double[] clocks, List<string> lines)
        {
            ParsekFlight.RewatchVisitForLedgerWalksOverrideForTesting = () => inVisit;
            CareerSaveFixture.Reset();
            career();
            var run = new FlightClockRun { ThroughFlightWrapper = true };
            run.LoadAt(clocks[0]);
            if (lines != null)
            {
                ParsekLog.TestSinkForTesting = line => lines.Add(line);
                ParsekLog.VerboseOverrideForTesting = true;
            }
            var digests = new List<string>();
            for (int i = 1; i < clocks.Length; i++)
            {
                run.Frame(clocks[i]);
                // The warp exit's walk, through the flight scene's own wrapper.
                ParsekFlight.RecalculateLedgerAfterWarpExit(clocks[i],
                    ut => LedgerOrchestrator.RecalculateAndPatchForTimeJump(ut));
                digests.Add(clocks[i] + " " + Digest(run.Career()));
            }
            ParsekLog.TestSinkForTesting = null;
            return digests;
        }

        [Fact]
        public void InARewatchVisit_TheFlightClockWalks_LeaveTheSameCareer_WithTheirVerboseLinesOff()
        {
            Action career = () => Career(() =>
            {
                Funds(150.0, 500f);
                Flight("a", Jeb, 100.0, 300.0, KerbalEndState.Recovered);
                Funds(250.0, 300f);
                Flight("b", Bill, 350.0, 600.0, KerbalEndState.Recovered);
            });
            double[] clocks = { 50, 100, 160, 260, 300, 350, 700 };
            var normalLines = new List<string>();
            var quietLines = new List<string>();
            // With ledgerTracing on, so only the rewatch scope can turn the row lines off.
            List<string> normal, quiet;
            LedgerTrace.ForceEnabledForTesting = true;
            try
            {
                normal = FlyRewatch(false, career, clocks, normalLines);
                quiet = FlyRewatch(true, career, clocks, quietLines);
            }
            finally
            {
                LedgerTrace.ForceEnabledForTesting = false;
            }
            Assert.Equal(normal, quiet);

            Assert.Contains(normalLines, l => l.Contains("[VERBOSE][Funds]"));
            Assert.DoesNotContain(quietLines, l => l.Contains("[VERBOSE][Funds]"));
            // The headline Info lines and one summary per walk still write.
            Assert.Contains(quietLines, l => l.Contains("[INFO][LedgerOrchestrator] Flight clock reached a committed ledger row"));
            Assert.Contains(quietLines, l => l.Contains("[INFO][LedgerOrchestrator] Warp exit ledger recalculation complete"));
            // Each quiet walk is bounded by an Info start and end line (the ledger audit's
            // walk boundaries, since its Verbose boundaries are off), in that order.
            foreach (string reason in new[] { "flight-clock", "time-jump", "flight-reservation-release" })
            {
                int first = quietLines.FindIndex(l => l.Contains(
                    "[INFO][LedgerOrchestrator] Mission Rewatch visit: ledger walk starts reason=" + reason + " "));
                Assert.True(first >= 0, reason);
                int end = quietLines.FindIndex(first, l => l.Contains(
                    "[INFO][LedgerOrchestrator] Mission Rewatch visit: ledger walk ended reason=" + reason + " in "));
                Assert.True(end > first, reason);
                Assert.DoesNotContain(quietLines.GetRange(first + 1, end - first - 1),
                    l => l.Contains("Mission Rewatch visit: ledger walk starts"));
            }
            int releaseDue = quietLines.FindIndex(l => l.Contains("Kerbal reservation release due:"));
            Assert.True(releaseDue >= 0 && quietLines[releaseDue + 1].Contains(
                "ledger walk starts reason=flight-reservation-release"));
            Assert.DoesNotContain(normalLines, l => l.Contains("Mission Rewatch visit:"));
            Assert.True(quietLines.Count * 2 < normalLines.Count,
                "quiet=" + quietLines.Count + " normal=" + normalLines.Count);
        }

        [Fact]
        public void TheQuietScope_DropsVerboseOnly_AndNests()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            using (ParsekLog.VerboseQuietScope())
            {
                ParsekLog.EnterVerboseQuiet();
                ParsekLog.Verbose("T", "inner verbose");
                ParsekLog.ExitVerboseQuiet();
                ParsekLog.Verbose("T", "outer verbose");
                ParsekLog.VerboseRateLimited("T", "key", "rate limited verbose");
                ParsekLog.Info("T", "info");
                ParsekLog.Warn("T", "warn");
            }
            ParsekLog.Verbose("T", "after");
            Assert.Equal(new[] { "[Parsek][INFO][T] info", "[Parsek][WARN][T] warn", "[Parsek][VERBOSE][T] after" }, lines);
        }

        [Fact]
        public void TheEndOfARescueFlightInTheStretch_KeepsTheRecalculation()
        {
            GameAction[] rows =
            {
                Row(GameActionType.KerbalRescue, 50.0),
                Row(GameActionType.KerbalAssignment, 150.0),
                Row(GameActionType.FundsEarning, 300.0)
            };
            Assert.Equal("end of a rescue flight", Why(rows));
            Assert.Null(LedgerOrchestrator.WhyCrossingRecalculates(rows, 100.0, 200.0, r => 250.0, r => true));
            Assert.Null(LedgerOrchestrator.WhyCrossingRecalculates(rows, 100.0, 200.0, r => 90.0, r => true));
        }

        // ---- real careers ----

        [Theory]
        [InlineData("C1Career", 0, 2)]
        [InlineData("C1Career", 1, 2)]
        [InlineData("C2Career", 0, 1)]
        [InlineData("C2CareerPostFix", 0, 1)]
        public void ACommittedCareer_IsTheSameAfterEveryRow(string fixture, int half, int of)
        {
            CompareSave(Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "Fixtures", fixture)), everyFrame: false, half, of);
        }

        /// <summary>The same over copies of other saves: PARSEK_CREW_ROW_SAVES, separated by ';'.</summary>
        [Fact]
        [Trait("Category", "Manual")]
        public void NamedSaves_AreTheSameAfterEveryRow()
        {
            string saves = Environment.GetEnvironmentVariable("PARSEK_CREW_ROW_SAVES");
            if (string.IsNullOrEmpty(saves))
            {
                output.WriteLine("PARSEK_CREW_ROW_SAVES not set - skipped");
                return;
            }
            foreach (string save in saves.Split(';'))
                CompareSave(save, everyFrame: true);
        }

        // Comparing is the slow part: the committed careers are compared at each assignment row,
        // at the frame after it and at the end, a long one in two halves that take every other of these.
        private void CompareSave(string save, bool everyFrame, int half = 0, int of = 1)
        {
            CareerSaveFixture.Load(save);
            double[] clocks = FlightClockRun.ClocksOverTheLedger().ToArray();
            if (clocks.Length == 0)
            {
                output.WriteLine(Path.GetFileName(save) + ": no rows= to cross");
                return;
            }
            int assignments = Ledger.Actions.Count(a => a.Type == GameActionType.KerbalAssignment);
            var rows = new HashSet<double>(Ledger.Actions.Where(a => a.Type == GameActionType.KerbalAssignment).Select(a => a.UT));
            var compared = new HashSet<double>(clocks.Where((ut, i) => everyFrame || rows.Contains(ut)
                || (i > 0 && rows.Contains(clocks[i - 1])) || i == clocks.Length - 1)
                .Where((ut, n) => n % of == half));
            Assert.NotEmpty(compared);
            FlightClockRun run = SameCareer(() => CareerSaveFixture.Load(save), clocks, compared.Contains);
            output.WriteLine($"{Path.GetFileName(save)}: rows={Ledger.Actions.Count} assignments={assignments} " +
                $"clocks={clocks.Length} compared={compared.Count} passed={run.Passed.Count} recalculated={run.Recalculated.Count} " +
                $"released={run.Released.Count} peakMB={Process.GetCurrentProcess().PeakWorkingSet64 >> 20} "
                + $"heapMB={GC.GetTotalMemory(true) >> 20}");
        }
    }
}
