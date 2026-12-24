using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;
using static Parsek.Tests.RetiredStandInTests;

namespace Parsek.Tests
{
    /// <summary>
    /// S4-G1 (design 9.2 / 9.3): a flight holds the kerbal who flew it. The crew row of a flight
    /// whose recording says who sat in the seat is filed under him for every ending, a row an older
    /// build filed under the owner of the seat is read the same way and never rewritten, and a
    /// flight with no seat record stays the owner's.
    /// </summary>
    [Collection("Sequential")]
    public class FlightHoldsWhoFlewItTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Hanley = "Hanley Kerman";
        private const string Bill = "Bill Kerman";
        private const string Bob = "Bob Kerman";
        private const string Val = "Valentina Kerman";
        private const string Jane = "Jane Kerman";
        private const string Sizon = "Sizon Kerman";
        private const string Kathdan = "Kathdan Kerman";

        private const string FirstShip = "a32f62f52dc84d6a94daf93460ec6548";
        private const string SecondShip = "5157d6555bd3499592c46d8508dbedf4";
        private const string Docked = "f049901e1f4641ffae490b2f52b1d55e";
        private const string FirstAfterUndock = "37d0dc074351408ba0374230793abb1c";
        private const string SecondAfterUndock = "4af6cfd725d646ccbac9ef2f7749667e";
        private const uint FirstShipPid = 3620499050u;
        private const string FirstShipGuid = "97813bb6fd9b462288d98258fcff0bbd";
        private const uint SecondAfterUndockPid = 1223410921u;
        private const string SecondAfterUndockGuid = "270d1da540774c93926d6193080883a7";

        private readonly List<string> logLines = new List<string>();

        public FlightHoldsWhoFlewItTests()
        {
            ResetAll();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            KerbalsModule.LiveClockUTProviderForTesting = null;
        }

        private static KerbalsModule Kerbals => LedgerOrchestrator.Kerbals;

        // ---------------- the committed career: two ships in orbit, no rewind ----------------

        /// <summary>
        /// The fixture <c>bdock-recorded-career</c>: Bill, Bob and Valentina flew the first ship and
        /// are still up there; Jane, Sizon and Kathdan stood in for them on the second one. It was
        /// recorded before the seat record existed, so the second ship's snapshots get the names
        /// stock had in those seats and go through the recorder's own rename.
        /// </summary>
        /// <param name="untilTheDock">Only the two launches, before the ships met.</param>
        /// <param name="rowsAsSaved">Keep the save's own crew rows, all filed under the owners; the
        /// load files the ones it lacks. False: every row is this build's.</param>
        private static void LoadTwoShipCareer(bool untilTheDock, bool rowsAsSaved)
        {
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "bdock-recorded-career");
            ConfigNode scenario = FixtureCorpus.ScenarioNode(dir);
            LedgerOrchestrator.Initialize();
            CrewReservationManager.LoadCrewReplacements(scenario);
            Kerbals.LoadSlots(scenario);

            foreach (ConfigNode treeNode in scenario.GetNodes("RECORDING_TREE"))
            {
                RecordingTree tree = RecordingTree.Load(treeNode);
                foreach (Recording rec in tree.Recordings.Values.ToList())
                {
                    if (untilTheDock && rec.RecordingId != FirstShip && rec.RecordingId != SecondShip)
                    {
                        tree.Recordings.Remove(rec.RecordingId);
                        continue;
                    }
                    string sidecar = Path.Combine(dir, "Parsek", "Recordings", rec.RecordingId);
                    FixtureCorpus.LoadSnapshotSidecars(rec, sidecar + "_vessel.craft", sidecar + "_ghost.craft");
                    if (rec.RecordingId == SecondShip || rec.RecordingId == Docked || rec.RecordingId == SecondAfterUndock)
                        RecordTheStandInsSeats(rec);
                    // Recorded before every recording got the launch id a recovery is matched by.
                    if (rec.RecordingId == SecondAfterUndock)
                        rec.RecordedVesselGuid = SecondAfterUndockGuid;
                }
                if (tree.Recordings.Count == 0) continue;
                RecordingStore.AddCommittedTreeForTesting(tree);
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
            }

            Assert.True(Ledger.LoadFromFile(Path.Combine(dir, "Parsek", "GameState", "ledger.pgld")));
            var kept = new HashSet<string>(RecordingStore.CommittedRecordings.Select(r => r.RecordingId));
            Ledger.RemoveWhere(a => a.Type == GameActionType.KerbalAssignment
                && (!rowsAsSaved || !kept.Contains(a.RecordingId)), "test");
            MigrateOnLoad();
        }

        /// <summary>The step of a load that files the crew rows the ledger lacks.</summary>
        private static void MigrateOnLoad()
        {
            typeof(LedgerOrchestrator).GetMethod("MigrateKerbalAssignments",
                BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        }

        /// <summary>The seats the stand-ins flew, as the recorder stores them today: his name in the
        /// live seat, the owner's in the snapshot, the seat record beside it.</summary>
        private static void RecordTheStandInsSeats(Recording rec)
        {
            var standIns = new Dictionary<string, string> { { Bill, Jane }, { Bob, Sizon }, { Val, Kathdan } };
            foreach (ConfigNode snapshot in new[] { rec.GhostVisualSnapshot, rec.VesselSnapshot })
            {
                if (snapshot == null) continue;
                // The docked ship carries both crews: the stand-ins sat in the second three seats.
                bool both = CrewReservationManager.ExtractCrewFromSnapshot(snapshot).Count == 6;
                var seen = new HashSet<string>();
                int put = 0;
                foreach (ConfigNode part in snapshot.GetNodes("PART"))
                {
                    string[] crew = part.GetValues("crew");
                    for (int i = 0; i < crew.Length; i++)
                        if (standIns.TryGetValue(crew[i], out string standIn) && (seen.Add(crew[i]) ? !both : true))
                        {
                            part.SetValue("crew", standIn, i);
                            put++;
                        }
                }
                Assert.Equal(3, put);
                Assert.Equal(3, KerbalsModule.ReverseMapCrewNamesInSnapshot(
                    snapshot, CrewReservationManager.CrewReplacements, "test"));
            }
        }

        /// <summary>The ship is recovered in the game: the entry point stock's event reaches.</summary>
        private static int Recover(double ut, uint pid, string guid, params string[] liveCrew)
        {
            KerbalsModule.LiveClockUTProviderForTesting = () => ut;
            return LedgerOrchestrator.OnRealVesselCrewRecovered(ut, pid, guid, "Kerbal X", liveCrew);
        }

        private static void AssertFree(params string[] names)
        {
            foreach (string name in names)
            {
                Assert.False(Kerbals.IsReservedNow(name), name + " is home and must be free");
                Assert.False(Kerbals.ShouldFilterFromCrewDialog(name), name + " must be offered in the crew dialog");
            }
        }

        private static void AssertHeld(params string[] names)
        {
            foreach (string name in names)
                Assert.True(Kerbals.IsReservedNow(name), name + " is still up there");
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheFirstShipIsRecovered_ItsCrewIsFree_WhileTheirStandInsAreStillUp(bool rowsAsSaved)
        {
            LoadTwoShipCareer(untilTheDock: true, rowsAsSaved: rowsAsSaved);
            var rowsBefore = Ledger.Actions.Where(a => a.Type == GameActionType.KerbalAssignment)
                .Select(a => a.ActionId + a.KerbalName).ToList();

            Assert.Equal(3, Recover(9000, FirstShipPid, FirstShipGuid, Bill, Bob, Val));

            AssertFree(Bill, Bob, Val);
            AssertHeld(Jane, Sizon, Kathdan);
            Assert.Equal(Bill, Kerbals.GetActiveOccupant(Bill));
            Assert.Equal(new[] { Bill, Bob, Val }, Kerbals.Slots.Keys.OrderBy(n => n, StringComparer.Ordinal));
            // Whatever the names of the stored rows are, no recalculation touches them.
            Assert.Equal(rowsBefore, Ledger.Actions.Where(a => a.Type == GameActionType.KerbalAssignment)
                .Select(a => a.ActionId + a.KerbalName));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AfterTheDockAndUndock_EachShipHoldsItsOwnCrew(bool rowsAsSaved)
        {
            LoadTwoShipCareer(untilTheDock: false, rowsAsSaved: rowsAsSaved);

            // The stand-ins' ship comes down first: they are home, the owners are not.
            Assert.Equal(3, Recover(9000, SecondAfterUndockPid, SecondAfterUndockGuid, Jane, Sizon, Kathdan));
            AssertHeld(Bill, Bob, Val);
            AssertFree(Jane, Sizon, Kathdan);
            Assert.Equal(Jane, Kerbals.GetActiveOccupant(Bill));

            Assert.True(Recover(9100, FirstShipPid, FirstShipGuid, Bill, Bob, Val) > 0);
            AssertFree(Bill, Bob, Val);
            // They flew and are not needed any more: retired (owner ruling 2026-12-22).
            Assert.Equal(new[] { Jane, Kathdan, Sizon }, Kerbals.RetiredKerbals.OrderBy(n => n, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AfterTheUndock_TheOwnersComeHomeFirst_AndTheirStandInsStayHeld(bool rowsAsSaved)
        {
            LoadTwoShipCareer(untilTheDock: false, rowsAsSaved: rowsAsSaved);
            Assert.True(Recover(9000, FirstShipPid, FirstShipGuid, Bill, Bob, Val) > 0);
            AssertFree(Bill, Bob, Val);
            AssertHeld(Jane, Sizon, Kathdan);
        }

        // ---------------- one flight of a stand-in, every way a row can name him ----------------

        /// <summary>Jeb flew A to UT 480. Back before it, Hanley filled in and flew B, which
        /// left him aboard.</summary>
        private static Recording HanleyFlewB(KerbalEndState end = KerbalEndState.Aboard)
        {
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Flight("A", 410, 480, Jeb);
            return Flight("B", 411, 425, Jeb, flownBy: Hanley, end: end);
        }

        /// <summary>The crew row of a flight as this build files it, or as an older build did:
        /// under the owner of the seat.</summary>
        private static List<GameAction> FileRows(string recordingId, params string[] filedUnder)
        {
            Recording rec = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == recordingId);
            List<GameAction> rows = LedgerOrchestrator.CreateKerbalAssignmentActions(recordingId, rec.StartUT, rec.EndUT);
            for (int i = 0; i < rows.Count; i++)
            {
                if (i < filedUnder.Length) rows[i].KerbalName = filedUnder[i];
                Ledger.AddAction(rows[i]);
            }
            return rows;
        }

        private static void Recalculate(double nowUT)
        {
            KerbalsModule.LiveClockUTProviderForTesting = () => nowUT;
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(nowUT, "test");
        }

        [Theory]
        [InlineData(null)]
        [InlineData(Jeb)]
        public void TheOwnerWhoIsHome_IsFree_AlsoWhileHisStandInIsStillUp(string filedUnder)
        {
            HanleyFlewB();
            FileRows("A");
            string stored = FileRows("B", filedUnder == null ? new string[0] : new[] { filedUnder }).Single().KerbalName;
            Assert.Equal(filedUnder ?? Hanley, stored);

            // Before both flights each is held by his own.
            Recalculate(409);
            Assert.Equal(480, Kerbals.Reservations[Jeb].ReservedUntilUT);
            Assert.Equal(double.PositiveInfinity, Kerbals.Reservations[Hanley].ReservedUntilUT);

            Recalculate(481);
            AssertFree(Jeb);
            AssertHeld(Hanley);
            Assert.Equal(Jeb, Kerbals.GetActiveOccupant(Jeb));
            Assert.Equal(new[] { Jeb }, Kerbals.Slots.Keys);
            Assert.Equal(stored, Ledger.Actions.Single(a => a.RecordingId == "B").KerbalName);

            // The stock screens' index says the same: the flight ahead is Hanley's.
            Assert.Empty(CommittedFutureIndexCache.Current.AssignmentsOf(Jeb).Where(a => a.RecordingId == "B"));
            Assert.Single(CommittedFutureIndexCache.Current.AssignmentsOf(Hanley));
        }

        [Fact]
        public void TheRowIsFiledUnderWhoFlew_ForEveryEnding_AndAFlightThatDoesNotSayStaysTheOwners()
        {
            Recording rec = HanleyFlewB();
            foreach (KerbalEndState end in Enum.GetValues(typeof(KerbalEndState)))
            {
                rec.CrewEndStates[Jeb] = end;
                Assert.Equal(Hanley, LedgerOrchestrator.ExtractCrewFromRecording(rec).Single().Name);
            }

            // An older build's flight names the stand-in in the seat and has no seat record.
            CrewReservationManager.SetReplacement(Jeb, Hanley);
            Recording old = Flight("old", 100, 200, Hanley);
            old.CrewEndStates = new Dictionary<string, KerbalEndState> { { Jeb, KerbalEndState.Aboard } };
            Assert.Equal(Jeb, LedgerOrchestrator.ExtractCrewFromRecording(old).Single().Name);
        }

        [Fact]
        public void ALoad_LeavesARowFiledUnderTheOwnerAsItIs_AndFilesNoSecondOne()
        {
            HanleyFlewB();
            GameAction stored = FileRows("B", Jeb).Single();
            FileRows("A");
            string id = stored.ActionId;

            MigrateOnLoad();
            MigrateOnLoad();

            GameAction after = Ledger.Actions.Single(a => a.RecordingId == "B");
            Assert.Equal(Jeb, after.KerbalName);
            Assert.Equal(id, after.ActionId);
            Assert.DoesNotContain(logLines, l => l.Contains("MigrateKerbalAssignments: re-derived recording 'B'"));
        }

        [Fact]
        public void OwnerAndStandInAboardTheSameShip_AreBothHeld_WhicheverWayTheRowsAreFiled()
        {
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Recording both = Flight("B", 411, 425, Jeb, flownBy: Hanley, end: KerbalEndState.Aboard);
            both.GhostVisualSnapshot.AddNode("PART").AddValue("crew", Jeb);
            both.VesselSnapshot.AddNode("PART").AddValue("crew", Jeb);

            Assert.Equal(new[] { Hanley, Jeb }, FileRows("B").Select(r => r.KerbalName).OrderBy(n => n, StringComparer.Ordinal));
            Recalculate(500);
            AssertHeld(Jeb, Hanley);

            // One row for the two of them, as an older build filed it.
            Ledger.RemoveWhere(a => true, "test");
            GameAction oneRow = FileRows("B", Jeb).First();
            Ledger.RemoveWhere(a => a.ActionId != oneRow.ActionId, "test");
            Assert.Equal(Jeb, Ledger.Actions.Single().KerbalName);
            Recalculate(500);
            AssertHeld(Jeb, Hanley);
        }

        [Fact]
        public void OnlyCrewRowsAreReadAsWhoFlew_ExperienceAndRosterRowsStayWithTheirKerbal()
        {
            HanleyFlewB();
            GameAction assigned = FileRows("B", Jeb).Single();
            var rows = new List<GameAction>
            {
                new GameAction { Type = GameActionType.KerbalExperience, KerbalName = Jeb, RecordingId = "B", UT = 425 },
                assigned,
                new GameAction { Type = GameActionType.KerbalRecovered, KerbalName = Jeb, RecordingId = "B", UT = 450 },
                new GameAction { Type = GameActionType.KerbalHire, KerbalName = Jeb, RecordingId = "B", UT = 420 }
            };

            var read = KerbalsModule.RowsByWhoFlew(rows, RecordingStore.CommittedRecordings);

            Assert.Equal(new[] { Jeb, Hanley, Hanley, Jeb }, read.Select(r => r.KerbalName));
            Assert.Same(rows[0], read[0]);
            Assert.Equal(assigned.ActionId, read[1].ActionId);
            Assert.All(rows, r => Assert.Equal(Jeb, r.KerbalName));
            Assert.Same(read, KerbalsModule.RowsByWhoFlew(read, RecordingStore.CommittedRecordings));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStandInWhoWentOutside_AndCameBackAboard_IsHeldByTheShipHeIsIn(bool rowsAsSaved)
        {
            // Hanley flies up, steps out, and climbs back in; Jeb is home all along.
            LedgerOrchestrator.Initialize();
            LoadSlot(Kerbals, Jeb, Hanley);
            Recording up = Flight("up", 411, 425, Jeb, flownBy: Hanley, end: KerbalEndState.Unknown);
            var eva = new Recording
            {
                RecordingId = "eva", VesselName = Hanley, EvaCrewName = Hanley, TreeId = up.TreeId,
                ExplicitStartUT = 425, ExplicitEndUT = 430,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { Jeb, KerbalEndState.Unknown } }
            };
            RecordingStore.AddRecordingWithTreeForTesting(eva);
            Recording back = Flight("back", 430, 440, Jeb, flownBy: Hanley, end: KerbalEndState.Recovered);
            eva.TreeId = back.TreeId = up.TreeId;
            up.ChildBranchPointId = eva.ParentBranchPointId = "out";
            eva.ChildBranchPointId = back.ParentBranchPointId = "in";
            foreach (string id in new[] { "up", "eva", "back" })
                Assert.Single(rowsAsSaved && id != "back" ? FileRows(id, Jeb) : FileRows(id));

            Recalculate(409);
            Assert.Equal(440, Kerbals.Reservations[Hanley].ReservedUntilUT);
            Assert.False(Kerbals.Reservations.ContainsKey(Jeb));
            Recalculate(441);
            AssertFree(Jeb);
            Assert.False(Kerbals.IsReservedNow(Hanley));
        }

        [Fact]
        public void AStandInWhoseSeatAQuicksaveForgot_IsHeld_AndGetsNoStandInOfHisOwn()
        {
            HanleyFlewB();
            FileRows("A");
            FileRows("B");
            // F9 to a quicksave from before he was made: the chain it holds does not list him.
            LoadSlot(Kerbals, Jeb);
            Recalculate(409);
            AssertHeld(Hanley);
            Assert.Equal(new[] { Jeb }, Kerbals.Slots.Keys);
        }
    }
}
