using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The folded runs of a warp catch-up (<see cref="RouteRunTable"/>,
    /// docs/dev/done/plans/plan-route-warp-catch-up.md 4.7) and the Route History rows made from them
    /// (owner ruling R8, 2026-12-16). Every test keeps an unfolded copy of the rows beside the log
    /// (<see cref="reference"/>) and asserts that a reader of the log sees exactly those.
    /// </summary>
    [Collection("Sequential")]
    public class RouteRunTableTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string RouteA = "route-a";
        private const string RouteB = "route-b";
        private const double Period = 300.0;

        private readonly List<string> logLines = new List<string>();
        private readonly List<RouteEvent> reference = new List<RouteEvent>();
        private readonly Dictionary<string, int> nextCycle = new Dictionary<string, int>();

        public RouteRunTableTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteEventLog.ResetForTesting();
        }

        public void Dispose()
        {
            RouteEventLog.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ==================================================================
        // Fixture: rows written the way a tick writes them
        // ==================================================================

        private static Dictionary<string, double> Fuel(double amount) =>
            new Dictionary<string, double> { { "LiquidFuel", amount } };

        private void Write(RouteEvent e)
        {
            RouteEventLog.Add(e);
            reference.Add(e.CopyRow());
        }

        private int NextCycle(string route) => nextCycle.TryGetValue(route, out int n) ? n : 0;

        private void Held(string route, double instant, double writeUT)
        {
            RouteEventLog.BeginRunStamp(route, instant);
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteHeld, UT = writeUT, RouteId = route,
                RouteCycleId = "cycle-" + NextCycle(route).ToString(IC),
                RouteHoldKind = RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull,
                RouteEndpointReason = "LiquidFuel",
            });
            RouteEventLog.EndRunStamp();
            nextCycle[route] = NextCycle(route) + 1;
        }

        // One whole run at its instant: sent, the origin's debit, delivered; then the fold the
        // run queue asks for after every window.
        private void Run(string route, double instant, double writeUT, double amount = 100.0, bool sendOnce = false)
        {
            string cycle = "cycle-" + NextCycle(route).ToString(IC);
            RouteEventLog.BeginRunStamp(route, instant);
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = writeUT, RouteId = route,
                RouteCycleId = cycle, Sequence = 0, RouteSendOnce = sendOnce,
            });
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteCargoDebited, UT = writeUT, RouteId = route,
                RouteCycleId = cycle, Sequence = 1, RouteOriginVesselPid = 77u, RouteResourceManifest = Fuel(amount),
            });
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteCargoDelivered, UT = writeUT, RouteId = route,
                RouteCycleId = cycle, Sequence = 2, RouteStopIndex = 0, RouteResourceManifest = Fuel(amount),
            });
            RouteEventLog.EndRunStamp();
            nextCycle[route] = NextCycle(route) + 1;
            if (RouteEventLog.IsCatchUpOpen)
                RouteEventLog.FoldFinishedRun(route, "cycle-" + NextCycle(route).ToString(IC));
        }

        // `count` even runs, `perTick` of them written by each tick.
        private void Runs(string route, int count, double firstInstant = 1000.0, int perTick = 1, double amount = 100.0)
        {
            for (int i = 0; i < count; i++)
            {
                int lastOfTick = Math.Min(count - 1, i / perTick * perTick + perTick - 1);
                Run(route, firstInstant + Period * i, firstInstant + Period * lastOfTick + 7.0, amount);
            }
        }

        private static List<string> Text(IEnumerable<RouteEvent> rows, string route)
        {
            return rows.Where(e => e.RouteId == route).Select(e =>
            {
                var n = new ConfigNode("X");
                e.SerializeInto(n);
                return n.ToString();
            }).ToList();
        }

        private static ConfigNode Save()
        {
            var node = new ConfigNode("PARSEK");
            RouteEventLog.SaveInto(node);
            return node;
        }

        // A route's rows keep their order; the rows of two routes may change places (a table
        // stands where its first run stood).
        private void AssertReadsLikeTheReference(string step, IEnumerable<RouteEvent> expected = null)
        {
            List<RouteEvent> all = (expected ?? reference).ToList();
            Assert.Equal(all.Count, RouteEventLog.Events.Count);
            Assert.DoesNotContain(RouteEventLog.Events, e => e.RunTable != null);
            foreach (string route in new[] { RouteA, RouteB })
            {
                List<string> rows = Text(all, route);
                Assert.True(rows.SequenceEqual(Text(RouteEventLog.Events, route)), step + ": Events of " + route);
                Assert.True(rows.SequenceEqual(
                    Text(RouteEventRows.Of(RouteEventLog.StoredRowsForRoute(route)), route)),
                    step + ": StoredRowsForRoute " + route);
                foreach (string cycle in all.Select(e => e.RouteCycleId).Distinct().Where(c => c != null))
                {
                    List<string> ofCycle = Text(all.Where(e => e.RouteCycleId == cycle), route);
                    Assert.True(ofCycle.SequenceEqual(Text(RouteEventLog.RowsForCycle(route, cycle), route)),
                        step + ": RowsForCycle " + route + " " + cycle);
                }
                Assert.True(History(all, route).SequenceEqual(History(RouteEventLog.StoredRows, route)),
                    step + ": Route History of " + route + "\n" + string.Join("\n", History(all, route))
                    + "\n-- stored --\n" + string.Join("\n", History(RouteEventLog.StoredRows, route)));
            }
            Assert.True(RouteEventLog.IndexMatchesFullScanForTesting(out string mismatch), step + ": " + mismatch);
        }

        private static List<string> History(IReadOnlyList<RouteEvent> rows, string route) =>
            RouteHistoryBuilder.Build(rows, route, "KSC", null, stop => "Mun", stop => "Depot", pid => "Tanker")
                .Select(r => r.UT.ToString("F0", IC) + " " + r.Label + " @" + r.Location + "/" + r.VesselName).ToList();

        private static int Tables => RouteEventLog.StoredRows.Count(e => e.RunTable != null);

        // ==================================================================
        // Folding
        // ==================================================================

        // catches: folding that starts early (three runs keep their rows), loses a row, or never
        // joins the fourth run.
        [Fact]
        public void FourthEvenRunFolds_AndEveryReaderStillSeesEveryRow()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 3);
            Assert.Equal(9, RouteEventLog.StoredRows.Count);
            Assert.Equal(0, Tables);

            Run(RouteA, 1000.0 + 3 * Period, 1907.0);
            Assert.Single(RouteEventLog.StoredRows);
            Assert.Equal(4, RouteEventLog.StoredRows[0].RunTable.RunCount);
            AssertReadsLikeTheReference("four runs");

            Run(RouteA, 1000.0 + 4 * Period, 2207.0);
            Assert.Single(RouteEventLog.StoredRows);
            Assert.Equal(5, RouteEventLog.StoredRows[0].RunTable.RunCount);
            AssertReadsLikeTheReference("five runs");
            Assert.Contains(logLines, l => l.Contains("[RouteEventLog]") && l.Contains("Run table: route")
                && l.Contains("opened runs=4 rowsPerRun=3 period=300 cycleStep=1"));
        }

        // catches: runs flown at 1x losing their own rows.
        [Fact]
        public void RunsAtNormalSpeed_AreNeverFolded()
        {
            Runs(RouteA, 12);
            Assert.False(RouteEventLog.FoldFinishedRun(RouteA, "cycle-12"));
            Assert.Equal(36, RouteEventLog.StoredRows.Count);
            Assert.All(RouteEventLog.Events, e => Assert.True(double.IsNaN(e.CatchUpUT)));
        }

        // catches: a run still under way (its later stops unfired) folded with the finished ones;
        // its later rows would then stand outside the table that holds the start of the run.
        [Fact]
        public void TheRunUnderWay_IsNotFolded()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 5);
            RouteRunTable before = RouteEventLog.StoredRows[0].RunTable;
            RouteEventLog.BeginRunStamp(RouteA, 1000.0 + 5 * Period);
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = 2600.0, RouteId = RouteA, RouteCycleId = "cycle-5",
            });
            RouteEventLog.EndRunStamp();
            Assert.False(RouteEventLog.FoldFinishedRun(RouteA, "cycle-5"));
            Assert.Same(before, RouteEventLog.StoredRows[0].RunTable);
            AssertReadsLikeTheReference("run under way");
        }

        // catches: a table that averages different cargo; a short run in the middle must stay
        // readable as what it moved.
        [Fact]
        public void OtherCargo_OpensAnotherTable()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 6);
            Run(RouteA, 1000.0 + 6 * Period, 2900.0, amount: 40.0);
            Runs(RouteA, 5, 1000.0 + 7 * Period);
            Assert.Equal(new[] { 6, 5 }, RouteEventLog.StoredRows.Where(e => e.RunTable != null)
                .Select(e => e.RunTable.RunCount).ToArray());
            AssertReadsLikeTheReference("a short run between");
        }

        // catches: runs off the even spacing (a transfer window schedule) given a wrong instant.
        [Fact]
        public void UnevenRuns_KeepTheirOwnRows()
        {
            RouteEventLog.BeginCatchUp(990.0);
            double instant = 1000.0;
            for (int i = 0; i < 8; i++)
            {
                Run(RouteA, instant, instant + 5.0);
                instant += Period + i;
            }
            Assert.Equal(0, Tables);
            AssertReadsLikeTheReference("uneven");
        }

        // catches: folding the held rows away, or a held run breaking the table when holds repeat
        // evenly (a linked partner that flies every other turn).
        [Fact]
        public void EvenHolds_FoldWithTheirRuns()
        {
            RouteEventLog.BeginCatchUp(990.0);
            for (int i = 0; i < 6; i++)
            {
                double at = 1000.0 + 2 * Period * i;
                Held(RouteA, at, at + 5.0);
                Run(RouteA, at + Period, at + Period + 5.0);
            }
            Assert.Single(RouteEventLog.StoredRows);
            Assert.Equal(4, RouteEventLog.StoredRows[0].RunTable.RowsPerRun);
            Assert.Equal(2, RouteEventLog.StoredRows[0].RunTable.CycleStep);
            AssertReadsLikeTheReference("every other cycle held");
        }

        // catches: a new warp's runs joined to the table of the previous one, which the player
        // reads as one catch-up.
        [Fact]
        public void TheNextWarp_StartsItsOwnTable()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 5);
            RouteEventLog.EndCatchUp("clock at 1x");
            RouteEventLog.BeginCatchUp(2450.0);
            Runs(RouteA, 5, 1000.0 + 5 * Period);
            Assert.Equal(2, Tables);
            Assert.Equal(new[] { 990.0, 2450.0 },
                RouteEventLog.StoredRows.Select(e => e.CatchUpUT).ToArray());
            AssertReadsLikeTheReference("two warps");
        }

        // ==================================================================
        // Loads
        // ==================================================================

        // catches: a cutoff inside a table that drops or keeps the whole table. The cut keeps the
        // rows written up to it and hands the later ones back one by one (the chain-tip cargo
        // capture reads them).
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void LoadBackInTime_CutsATableAtTheCutoff(int perTick)
        {
            for (int kept = 0; kept <= 12; kept++)
            {
                RouteEventLog.ResetForTesting();
                reference.Clear();
                nextCycle.Clear();
                RouteEventLog.BeginCatchUp(990.0);
                Runs(RouteA, 12, perTick: perTick);
                double cutoff = 1000.0 + Period * kept;

                int retired = RouteEventLog.RetireFutureRouteActionsAtRewind(
                    cutoff, out IReadOnlyList<RouteEvent> keptRows);

                List<RouteEvent> expected = reference.Where(e => e.UT <= cutoff).ToList();
                Assert.Equal(reference.Count - expected.Count, retired);
                Assert.Equal(Text(expected, RouteA), Text(keptRows, RouteA));
                Assert.False(RouteEventLog.IsCatchUpOpen);
                AssertReadsLikeTheReference("cutoff " + cutoff.ToString(IC), expected);

                // The runs flown again after the load are a catch-up of their own.
                RouteEventLog.BeginCatchUp(cutoff);
                nextCycle[RouteA] = expected.Count / 3;
                reference.RemoveAll(e => e.UT > cutoff);
                Runs(RouteA, 5, 1000.0 + Period * nextCycle[RouteA]);
                AssertReadsLikeTheReference("flown again after " + cutoff.ToString(IC));
            }
        }

        [Fact]
        public void RetiredRowsOfATable_ComeBackOneByOne()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 10);
            RouteEventRetire.RetireFutureEvents(RouteEventLog.StoredRows, 2300.0, out int retired,
                out List<RouteEvent> rows);
            Assert.Equal(15, retired);
            Assert.Equal(Text(reference.Where(e => e.UT > 2300.0), RouteA), Text(rows, RouteA));
        }

        // catches: the go-back lead window comparing a whole table with the save's rows: the rows
        // the loaded save lacks go, the ones it holds stay.
        [Fact]
        public void SaveWindowRetire_ComparesTheRowsInsideATable()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 10);
            const double saveUT = 1900.0;
            const double floorUT = 2600.0;
            List<RouteEvent> saved = reference.Where(e => e.UT <= 2210.0).ToList();

            var plain = new List<RouteEvent>(reference);
            List<RouteEvent> expectedGone = RouteEventRetire.SelectUnheldWindowRows(plain, saveUT, floorUT, saved);
            Assert.NotEmpty(expectedGone);
            int count = RouteEventLog.RetireUnheldWindowRows(saveUT, floorUT, saved, out List<RouteEvent> gone);

            Assert.Equal(expectedGone.Count, count);
            Assert.Equal(Text(expectedGone, RouteA), Text(gone, RouteA));
            AssertReadsLikeTheReference("window", reference.Where(e => !expectedGone.Contains(e)));
        }

        // catches: a held snapshot of the log (the Re-Fly bundle) growing with the runs flown
        // after it was taken.
        [Fact]
        public void ASnapshotOfTheLog_DoesNotGrowWithIt()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 6);
            List<RouteEvent> snapshot = RouteEventLog.StoredRows.ToList();
            List<string> then = Text(RouteEventRows.Of(snapshot), RouteA);
            Runs(RouteA, 6, 1000.0 + 6 * Period);

            Assert.Equal(then, Text(RouteEventRows.Of(snapshot), RouteA));
            RouteEventLog.ReplaceAll(snapshot, "test");
            reference.RemoveRange(18, 18);
            nextCycle[RouteA] = 6;
            AssertReadsLikeTheReference("restored");

            // Growing the restored table must not touch the longer one it once became.
            RouteEventLog.BeginCatchUp(990.0);
            Run(RouteA, 1000.0 + 6 * Period, 9000.0);
            AssertReadsLikeTheReference("grown after the restore");
        }

        // catches: a load back in time cutting a table one tick early: the rows written at the
        // cutoff itself stay.
        [Fact]
        public void LoadBackInTime_KeepsTheRowsWrittenAtTheCutoff()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 10);
            double cutoff = 1000.0 + 5 * Period + 7.0;
            Assert.Equal(12, RouteEventLog.RetireFutureRouteActionsAtRewind(cutoff, out _));
            Assert.Equal(6, Assert.Single(RouteEventLog.StoredRows).RunTable.RunCount);
            AssertReadsLikeTheReference("written at the cutoff", reference.Where(e => e.UT <= cutoff));
        }

        // catches: every appended run copying the write marks of all runs before it (a 10,000 run
        // warp would copy them 10,000 times). Only a table grown from an older one copies.
        [Fact]
        public void AppendingARun_SharesTheWriteMarks()
        {
            object MarksOf(RouteRunTable table) => typeof(RouteRunTable)
                .GetField("marks", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(table);

            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 5);
            RouteEvent five = RouteEventLog.StoredRows[0];
            Run(RouteA, 1000.0 + 5 * Period, 2507.0);
            Assert.Same(MarksOf(five.RunTable), MarksOf(RouteEventLog.StoredRows[0].RunTable));

            RouteEventLog.ReplaceAll(new[] { five }, "test");
            nextCycle[RouteA] = 5;
            RouteEventLog.BeginCatchUp(990.0);
            Run(RouteA, 1000.0 + 5 * Period, 9000.0);
            RouteRunTable grown = Assert.Single(RouteEventLog.StoredRows).RunTable;
            Assert.Equal(6, grown.RunCount);
            Assert.NotSame(MarksOf(five.RunTable), MarksOf(grown));
        }

        // catches: a cycle whose rows are not all in one place read as only its ordinary row, or
        // only one table: the replay backstop then flies a run that is already logged.
        [Fact]
        public void ACycleInMoreThanOnePlace_GivesAllItsRowsInLogOrder()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteHeld, UT = 990.0, RouteId = RouteA, RouteCycleId = "cycle-1",
                RouteHoldKind = RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull,
            });
            Runs(RouteA, 5);
            Write(new RouteEvent
            {
                Type = RouteEventType.RouteCargoDelivered, UT = 2300.0, RouteId = RouteA,
                RouteCycleId = "cycle-3", RouteStopIndex = 1, RouteResourceManifest = Fuel(5.0),
            });
            Assert.Equal(1, Tables);
            Assert.Equal(4, RouteEventLog.RowsForCycle(RouteA, "cycle-3").Count);
            Assert.True(RouteOrchestrator.IsDispatchAlreadyLogged(RouteA, "cycle-3", -1));
            Assert.True(RouteOrchestrator.IsDispatchAlreadyLogged(RouteA, "cycle-1", -1));
            AssertReadsLikeTheReference("an ordinary row beside a folded one");

            nextCycle[RouteA] = 2;
            Runs(RouteA, 5, 9000.0);
            Assert.Equal(2, Tables);
            List<string> expected = Text(reference.Where(e => e.RouteCycleId == "cycle-3"), RouteA);
            Assert.Equal(7, expected.Count);
            Assert.Equal(expected, Text(RouteEventLog.RowsForCycle(RouteA, "cycle-3"), RouteA));
        }

        // catches: a load inside a go-back's window that retires nothing leaving the folded runs
        // unfolded, and one that retires rows unfolding a table that lost none.
        [Fact]
        public void SaveWindowRetire_LeavesATableThatLosesNothingFolded()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 10);
            Runs(RouteB, 10);
            RouteEvent[] stored = RouteEventLog.StoredRows.ToArray();
            Assert.Equal(2, stored.Length);

            Assert.Equal(0, RouteEventLog.RetireUnheldWindowRows(1900.0, 2600.0, reference, out _));
            Assert.Equal(stored, RouteEventLog.StoredRows);

            List<RouteEvent> saved = reference.Where(e => e.RouteId == RouteA || e.UT <= 2210.0).ToList();
            Assert.Equal(3, RouteEventLog.RetireUnheldWindowRows(1900.0, 2600.0, saved, out _));
            Assert.Same(stored[0], RouteEventLog.StoredRows[0]);
            Assert.Equal(5, RouteEventLog.StoredRows[1].RunTable.RunCount);
            AssertReadsLikeTheReference("one route cut",
                reference.Where(e => e.RouteId == RouteA || e.UT <= 2210.0 || e.UT > 2600.0));
        }

        // Hands out the rows and counts how many were read.
        private sealed class CountedRows : IReadOnlyList<RouteEvent>
        {
            private readonly IReadOnlyList<RouteEvent> rows;
            internal int Read;

            internal CountedRows(IReadOnlyList<RouteEvent> rows)
            {
                this.rows = rows;
            }

            public int Count => rows.Count;

            public RouteEvent this[int index]
            {
                get { Read++; return rows[index]; }
            }

            public IEnumerator<RouteEvent> GetEnumerator()
            {
                foreach (RouteEvent e in rows)
                {
                    Read++;
                    yield return e;
                }
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        // catches: the rewind reconcile walking every row of every route's folded runs once per
        // kept route, or giving a route the state another route's rows describe.
        [Fact]
        public void RewindReconcile_ReadsEachRowOnce_AndDerivesWhatTheUnfoldedRowsDo()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 12);
            Held(RouteB, 1000.0, 1007.0);
            Runs(RouteB, 7, 1000.0 + Period);
            Write(new RouteEvent
            {
                Type = RouteEventType.RoutePaused, UT = 4000.0, RouteId = RouteB,
                RouteEndpointReason = "player-pause",
            });
            Assert.Equal(2, Tables);

            List<string> Reconcile(IReadOnlyList<RouteEvent> rows)
            {
                RouteStore.ResetForTesting();
                var routes = new[] { RouteA, RouteB, "route-without-rows" }.Select(id => new Route
                {
                    Id = id, Name = id, Status = RouteStatus.Active, CreatedUT = 10.0, CompletedCycles = 99,
                }).ToList();
                RouteRewindClassifier.ReconcileStoreAtRewind(
                    routes, new List<Route>(), 5000.0, rows, "Test", "test");
                return RouteStore.CommittedRoutes.Select(r =>
                    r.Id + " " + r.Status + " " + r.CompletedCycles + "+" + r.SkippedCycles).ToList();
            }

            try
            {
                var counted = new CountedRows(RouteEventLog.Events);
                List<string> folded = Reconcile(counted);
                Assert.Equal(new[] { "route-a Active 12+0", "route-b Paused 7+1", "route-without-rows Active 0+0" },
                    folded);
                Assert.Equal(Reconcile(reference), folded);
                Assert.Equal(reference.Count, counted.Read);
            }
            finally
            {
                RouteStore.ResetForTesting();
            }
        }

        [Fact]
        public void SaveAndLoad_KeepTheTable()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 40, perTick: 3);
            ConfigNode saved = Save();
            Assert.Equal(Text(reference, RouteA), Text(RouteEventLog.ReadSavedEvents(saved), RouteA));
            RouteEventLog.ResetForTesting();
            Assert.Equal(1, RouteEventLog.LoadFrom(saved));
            Assert.Equal(1, Tables);
            Assert.Equal(saved.ToString(), Save().ToString());
            AssertReadsLikeTheReference("loaded");
        }

        // catches: a damaged table read as fewer or other runs; it is dropped with its reason.
        [Theory]
        [InlineData("runs", "0")]
        [InlineData("runs", "41")]
        [InlineData("cycleStep", "0")]
        [InlineData("period", "NaN")]
        [InlineData("period", "-300")]
        [InlineData("writes", "1007*3;900")]
        [InlineData("writes", "1007*0")]
        public void ADamagedTable_IsDroppedWithAReason(string key, string value)
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 40, perTick: 3);
            ConfigNode saved = Save();
            ConfigNode table = saved.GetNode(RouteEventLog.NodeName).GetNode(RouteEvent.NodeName);
            table.SetValue(key, value);
            RouteEventLog.ResetForTesting();
            Assert.Equal(0, RouteEventLog.LoadFrom(saved));
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("dropped 1 unreadable route event(s)")
                && l.Contains("first reason=run-table-"));
        }

        // catches: the save growing with every run of a long warp again.
        [Fact]
        public void TenThousandRuns_SaveUnder100Kilobytes()
        {
            ParsekLog.SuppressLogging = true;
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 10000, perTick: 3);
            Assert.Single(RouteEventLog.StoredRows);
            Assert.Equal(30000, RouteEventLog.Events.Count);
            int bytes = Save().ToString().Length;
            Assert.True(bytes < 100000, "save node is " + bytes.ToString(IC) + " characters");
        }

        // ==================================================================
        // Parity over random logs
        // ==================================================================

        // Two routes, ticks of 0 to 4 windows, now and then other cargo, a hold, a skewed
        // instant, a pause, a new warp or 1x, then a load back into it or a save and load.
        // Every reader must see the unfolded rows after each.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void RandomLogs_ReadLikeTheUnfoldedOnes(int seed)
        {
            ParsekLog.SuppressLogging = true;
            var rng = new Random(seed);
            var instant = new Dictionary<string, double> { { RouteA, 1000.0 }, { RouteB, 1040.0 } };
            double now = 1000.0;
            int tablesSeen = 0;
            for (int step = 0; step < 120; step++)
            {
                now += rng.Next(1, 4) * Period;
                if (rng.Next(12) == 0)
                    RouteEventLog.EndCatchUp("test");
                if (rng.Next(3) != 0)
                    RouteEventLog.BeginCatchUp(now);
                while (true)
                {
                    string route = instant[RouteA] <= instant[RouteB] ? RouteA : RouteB;
                    double at = instant[route];
                    if (at > now)
                        break;
                    if (rng.Next(12) == 0)
                        Held(route, at, now);
                    else
                        Run(route, at, now, rng.Next(20) == 0 ? 40.0 : 100.0, rng.Next(40) == 0);
                    instant[route] = at + Period + (rng.Next(25) == 0 ? 11.0 : 0.0);
                    if (rng.Next(40) == 0)
                    {
                        Write(new RouteEvent { Type = RouteEventType.RoutePaused, UT = now, RouteId = route });
                        Write(new RouteEvent { Type = RouteEventType.RouteResumed, UT = now, RouteId = route });
                    }
                }
                tablesSeen = Math.Max(tablesSeen, Tables);
                switch (rng.Next(15))
                {
                    case 0:
                        double cutoff = now - rng.Next(0, 6) * Period;
                        RouteEventLog.RetireFutureRouteActionsAtRewind(cutoff, out _);
                        reference.RemoveAll(e => e.UT > cutoff);
                        break;
                    case 1:
                        ConfigNode saved = Save();
                        RouteEventLog.ResetForTesting();
                        RouteEventLog.LoadFrom(saved);
                        break;
                }
                if (step % 10 == 9)
                    AssertReadsLikeTheReference("seed " + seed + " step " + step);
            }
            Assert.True(tablesSeen > 2, "the random log never folded: " + tablesSeen);
        }

        // ==================================================================
        // Route History
        // ==================================================================

        private static List<string> Labels(string route) =>
            RouteHistoryBuilder.Build(RouteEventLog.StoredRows, route, "KSC", null,
                stop => "Mun", stop => "Depot", pid => "Tanker").Select(r => r.Label).ToList();

        // catches: a long warp filling the history with a row per event; the runs before and
        // after it at 1x keep theirs.
        [Fact]
        public void History_ALongCatchUp_IsOneRowPerStop()
        {
            Runs(RouteA, 2);
            RouteEventLog.BeginCatchUp(1590.0);
            Runs(RouteA, 48, 1000.0 + 2 * Period);
            RouteEventLog.EndCatchUp("clock at 1x");
            Runs(RouteA, 1, 1000.0 + 50 * Period);

            Assert.Equal(new[]
            {
                "Run 1: Sent, cost 100.0 LiquidFuel", "Run 1: Delivered 100.0 LiquidFuel",
                "Run 2: Sent, cost 100.0 LiquidFuel", "Run 2: Delivered 100.0 LiquidFuel",
                "Runs 3 to 50: Delivered 4,800.0 LiquidFuel (cost 4,800.0 LiquidFuel)",
                "Run 51: Sent, cost 100.0 LiquidFuel", "Run 51: Delivered 100.0 LiquidFuel",
            }, Labels(RouteA));
            StructureStep row = RouteHistoryBuilder.Build(RouteEventLog.StoredRows, RouteA, "KSC", null,
                stop => "Mun", stop => "Depot", pid => "Tanker")[4];
            Assert.Equal(1000.0 + 49 * Period, row.UT);
            Assert.Equal("Mun", row.Location);
            Assert.Equal("Depot", row.VesselName);
            AssertReadsLikeTheReference("history");
        }

        // catches: three runs of a short warp summarized (R8 keeps them), or four not.
        [Fact]
        public void History_ThreeRunsOfAWarp_KeepTheirRows()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 3);
            Assert.Equal(6, Labels(RouteA).Count);
            Runs(RouteA, 1, 1000.0 + 3 * Period);
            Assert.Equal("Runs 1 to 4: Delivered 400.0 LiquidFuel (cost 400.0 LiquidFuel)", Assert.Single(Labels(RouteA)));
        }

        // catches: a hold between two runs shown as its own row or not counted, and the hold the
        // route ends the warp in swallowed by the summary: that one says why it stands now.
        [Fact]
        public void History_HoldsBetweenRunsAreCounted_TheLastOneKeepsItsRow()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 5);
            Held(RouteA, 1000.0 + 5 * Period, 2507.0);
            Runs(RouteA, 4, 1000.0 + 6 * Period);
            List<string> one = Labels(RouteA);
            Assert.Equal("Runs 1 to 9: Delivered 900.0 LiquidFuel, held once (cost 900.0 LiquidFuel)", Assert.Single(one));

            Held(RouteA, 1000.0 + 10 * Period, 4007.0);
            List<string> two = Labels(RouteA);
            Assert.Equal(2, two.Count);
            Assert.Equal(one[0], two[0]);
            Assert.StartsWith("Held", two[1]);
            AssertReadsLikeTheReference("holds");
        }

        // catches: the holds counted by their rows. A hold writes one row however many runs it holds
        // back (here a full depot stops 40 in a row, then 2), but each takes a cycle number.
        [Fact]
        public void History_CountsEveryHeldRun_NotTheHoldRows()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 5);
            Held(RouteA, 1000.0 + 5 * Period, 2507.0);
            nextCycle[RouteA] += 39;
            Runs(RouteA, 4, 1000.0 + 45 * Period);
            Held(RouteA, 1000.0 + 49 * Period, 15707.0);
            nextCycle[RouteA] += 1;
            Runs(RouteA, 1, 1000.0 + 51 * Period);
            Assert.Equal("Runs 1 to 10: Delivered 1,000.0 LiquidFuel, held 42 times (cost 1,000.0 LiquidFuel)",
                Assert.Single(Labels(RouteA)));
            AssertReadsLikeTheReference("held runs");
        }

        // catches: a pause inside a warp hidden inside one summary: the runs before and after it
        // are two rows with the pause between them.
        [Fact]
        public void History_APauseEndsTheSummary()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 5);
            Write(new RouteEvent { Type = RouteEventType.RoutePaused, UT = 2300.0, RouteId = RouteA });
            Write(new RouteEvent { Type = RouteEventType.RouteResumed, UT = 2400.0, RouteId = RouteA });
            Runs(RouteA, 6, 1000.0 + 5 * Period);
            List<string> rows = Labels(RouteA);
            Assert.Equal(4, rows.Count);
            Assert.StartsWith("Runs 1 to 5: Delivered 500.0", rows[0]);
            Assert.StartsWith("Runs 6 to 11: Delivered 600.0", rows[3]);
            AssertReadsLikeTheReference("pause");
        }

        // catches: the delivered total of the route's detail block counting a folded table once.
        [Fact]
        public void DeliveredTotal_CountsEveryFoldedRun()
        {
            RouteEventLog.BeginCatchUp(990.0);
            Runs(RouteA, 25);
            Run(RouteA, 1000.0 + 25 * Period, 9000.0, amount: 40.0);
            RouteEventLog.ComputeWalkSummary(RouteEventLog.StoredRows, out int routes, out _, out _,
                out int dispatched, out int delivered, out int debits, out _);
            Assert.Equal(1, routes);
            Assert.Equal(26, dispatched);
            Assert.Equal(26, delivered);
            Assert.Equal(26, debits);

            var rows = new List<LogisticsDeliveryPresentation.DeliveryRow>();
            LogisticsFlowPresentation.CollectRows(RouteEventLog.StoredRows, RouteA, rows, null);
            Assert.Equal(2, rows.Count);
            var unfolded = new List<LogisticsDeliveryPresentation.DeliveryRow>();
            LogisticsFlowPresentation.CollectRows(reference, RouteA, unfolded, null);
            Assert.Equal(26, unfolded.Count);
            LogisticsDeliveryPresentation.RouteDeliverySummary one =
                LogisticsDeliveryPresentation.SummarizeRouteDeliveries(rows);
            LogisticsDeliveryPresentation.RouteDeliverySummary all =
                LogisticsDeliveryPresentation.SummarizeRouteDeliveries(unfolded);
            Assert.Equal(26, one.RowCount);
            Assert.Equal(all.RowCount, one.RowCount);
            Assert.Equal(all.CumulativeTotal["LiquidFuel"], one.CumulativeTotal["LiquidFuel"], 6);
            Assert.Equal(all.LastUt, one.LastUt);
            Assert.Equal(40.0, one.LastActual["LiquidFuel"]);
        }
    }
}
