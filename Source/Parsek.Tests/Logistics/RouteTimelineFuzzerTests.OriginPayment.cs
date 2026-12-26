using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A route timeline whose station fills up and is drained again, and whose origin pays SHORT
    /// on some runs (owner ruling 2026-12-23: a run fills the station until it is full, and the
    /// origin pays on arrival only what the station takes).
    ///
    /// <para>A vessel-origin loop route delivers through the PRODUCTION <c>ApplyDelivery</c> into
    /// an unloaded outpost tank. The payment seam takes a per-dock-cycle fraction of what the
    /// delivery asks the origin for (the shape of a depot that moved or was drained between the
    /// gate and the arrival), so the delivery's cap is what this run's own rows say is aboard.
    /// The timeline mixes warps, the player using outpost fuel, saves, Re-Fly starts and Discard
    /// Re-fly loads.</para>
    ///
    /// <para>An independent model (the loop clock in closed form, the outpost's room, one
    /// fraction per dock cycle) predicts every run. After every operation: the outpost and the
    /// counters equal the model's, and every delivered row equals (a) its own run's paid amount
    /// (a full-scan join on the cycle id), (b) what a full scan of the whole log says is aboard
    /// for that run, and (c) the model's amount for the dock cycle its UT falls in.</para>
    /// </summary>
    public partial class RouteTimelineFuzzerTests
    {
        private const string PaymentRouteId = "route-payment";
        private const double PaymentOutpostCapacity = 1000.0;

        // Per dock cycle, the fraction of what it is asked for that the origin actually pays.
        // Neighbouring cycles differ, so a delivery capped by another cycle's rows disagrees.
        private static readonly double[] PaidFractions = { 1.0, 0.25, 1.0, 0.5, 0.9, 0.75, 1.0, 0.4 };

        private int paymentSeed;

        private double PaidFractionFor(long dockCycle)
        {
            long k = Math.Max(0L, dockCycle);
            return PaidFractions[(int)((k * 3 + paymentSeed) % PaidFractions.Length)];
        }

        private void InstallPaymentRoute(int seed, double outpostFill)
        {
            paymentSeed = seed;
            depotVessel = BuildUnloadedTankVessel(DepotPid, "Payment Depot", 1.0e6, 1.0e7, out depotTank);
            outpostVessel = BuildUnloadedTankVessel(
                OutpostPid, "Payment Outpost", outpostFill, PaymentOutpostCapacity, out outpostTank);
            RouteStore.AddRoute(BuildChainRoute(
                PaymentRouteId, Cadence, DockOffset, Manifest,
                origin: new RouteEndpoint { VesselPersistentId = DepotPid, RootPartUId = 1u },
                destinationPid: OutpostPid, priority: 0));
            var unit = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: Anchor, spanEndUT: Anchor + Cadence,
                cadenceSeconds: Cadence, phaseAnchorUT: Anchor);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            // The origin pays the dock cycle's fraction of what the stop takes (the depot itself
            // is not touched: the gate saw enough, the apply did not get it).
            RouteOrchestrator.OriginDebitApplierForTesting = (route, ut, env, due) =>
            {
                // The run being flown is the cycle after the cursor (the cursor moves after
                // the run; ut is the tick's write UT, which several runs of a warp share).
                double asked = due.Resources["LiquidFuel"];
                double actual = asked * PaidFractionFor(route.LastObservedLoopCycleIndex + 1);
                bool isShort = actual < asked - 1e-9;
                return new RouteOrchestrator.OriginDebitOutcome
                {
                    ActualDebited = new Dictionary<string, double>(StringComparer.Ordinal) { { "LiquidFuel", actual } },
                    RequestedOnShortfall = isShort
                        ? new Dictionary<string, double>(StringComparer.Ordinal) { { "LiquidFuel", asked } }
                        : null,
                    OriginVesselPid = DepotPid,
                    Short = isShort,
                    Unresolved = false,
                };
            };
        }

        private sealed class PaymentModel
        {
            internal double UT;
            internal long LastFired = -1;
            // Launches are checked too; the first one is in the air when the first tick runs.
            internal long LastLaunched;
            internal HashSet<long> HeldAtLaunch = new HashSet<long>();
            internal int Delivered;
            internal int Blocked;
            internal int ShortDelivered;
            internal int PartialDelivered;
            internal double Outpost;
            internal double Drained;
            // Per dock cycle that delivered, the amount.
            internal Dictionary<long, double> Amounts = new Dictionary<long, double>();
            internal PaymentModel Clone()
            {
                var copy = (PaymentModel)MemberwiseClone();
                copy.Amounts = new Dictionary<long, double>(Amounts);
                copy.HeldAtLaunch = new HashSet<long>(HeldAtLaunch);
                return copy;
            }
        }

        private sealed class PaymentSave
        {
            internal PaymentModel Model;
            internal double Outpost;
            internal List<Route> Routes;
        }

        private void PaymentModelTick(PaymentModel m, double ut)
        {
            m.UT = ut;
            long dock = ModelDockCycle(ut);
            long launched = (long)Math.Floor((ut - Anchor) / Cadence);
            // Every launch and every owed cycle, oldest first (warp catch-up): a launch comes before
            // its own dock and after the dock of the cycle before it.
            while (m.LastFired < dock || m.LastLaunched < launched)
            {
                double room = PaymentOutpostCapacity - m.Outpost;
                if (m.LastLaunched < launched && m.LastLaunched <= m.LastFired)
                {
                    m.LastLaunched++;
                    if (room < RouteRunCargo.SmallestDelivery)
                        m.HeldAtLaunch.Add(m.LastLaunched);
                    continue;
                }
                long cycle = ++m.LastFired;
                // Held only when the outpost is full, as the ship leaves or as it arrives; otherwise
                // it takes what it has room for.
                if (m.HeldAtLaunch.Contains(cycle) || room < RouteRunCargo.SmallestDelivery)
                {
                    m.Blocked++;
                    continue;
                }
                double takes = Math.Min(Manifest, room);
                double got = takes * PaidFractionFor(cycle);
                m.Outpost += got;
                m.Delivered++;
                m.Amounts[cycle] = got;
                if (got < takes - 1e-9)
                    m.ShortDelivered++;
                if (takes < Manifest - 1e-9)
                    m.PartialDelivered++;
            }
        }

        private static double LiquidFuelIn(Dictionary<string, double> manifest) =>
            manifest != null && manifest.TryGetValue("LiquidFuel", out double v) ? v : 0.0;

        private void AssertPaymentInvariants(PaymentModel m, double outpost0, string trace)
        {
            Assert.True(RouteEventLog.IndexMatchesFullScanForTesting(out string indexMismatch),
                $"route event log index out of step: {indexMismatch}\n{trace}");
            Route r = LiveRoute(PaymentRouteId);
            Assert.True(r.CompletedCycles == m.Delivered && r.SkippedCycles == m.Blocked,
                $"completed/skipped {r.CompletedCycles}/{r.SkippedCycles} != model {m.Delivered}/{m.Blocked}\n{trace}");
            Assert.True(r.LastObservedLoopCycleIndex == m.LastFired,
                $"cursor {r.LastObservedLoopCycleIndex} != model {m.LastFired}\n{trace}");
            Assert.True(Math.Abs(outpostTank.amount - m.Outpost) < 1e-6,
                $"outpost {outpostTank.amount} != model {m.Outpost}\n{trace}");
            Assert.True(outpostTank.amount <= PaymentOutpostCapacity + 1e-6,
                $"outpost {outpostTank.amount} over capacity\n{trace}");

            var events = RouteEventLog.Events;
            var delivered = events.Where(e => e != null && e.RouteId == PaymentRouteId
                && e.Type == RouteEventType.RouteCargoDelivered).ToList();
            var debited = events.Where(e => e != null && e.RouteId == PaymentRouteId
                && e.Type == RouteEventType.RouteCargoDebited).ToList();
            Assert.True(delivered.Count == r.CompletedCycles && debited.Count == r.CompletedCycles,
                $"rows delivered={delivered.Count} debited={debited.Count} != completed {r.CompletedCycles}\n{trace}");

            double deliveredSum = 0.0;
            foreach (RouteEvent d in delivered)
            {
                double got = LiquidFuelIn(d.RouteResourceManifest);
                deliveredSum += got;
                // (a) its own cycle's debit, joined on the cycle id over the whole log.
                var ownDebit = debited.Where(e => e.RouteCycleId == d.RouteCycleId).ToList();
                Assert.True(ownDebit.Count == 1,
                    $"cycle {d.RouteCycleId} has {ownDebit.Count} debit rows\n{trace}");
                double debit = LiquidFuelIn(ownDebit[0].RouteResourceManifest);
                Assert.True(Math.Abs(got - debit) < 1e-6,
                    $"cycle {d.RouteCycleId} delivered {got} but its own debit took {debit}\n{trace}");
                // (b) what a FULL scan of the log says was aboard for that run.
                double aboard = RouteRunCargo.FromRows(r, d.RouteCycleId, events)
                    .AboardAt("LiquidFuel", isPart: false, stop: 0);
                Assert.True(Math.Abs(got - aboard) < 1e-6,
                    $"cycle {d.RouteCycleId} delivered {got}, the full scan has {aboard} aboard\n{trace}");
                // (c) the model's amount for the dock cycle its fire UT falls in.
                Assert.True(m.Amounts.TryGetValue(ModelDockCycle(d.HistoryUT), out double model),
                    $"cycle {d.RouteCycleId} at ut={d.UT} delivered, the model did not\n{trace}");
                Assert.True(Math.Abs(got - model) < 1e-6,
                    $"cycle {d.RouteCycleId} at ut={d.UT} delivered {got}, model {model}\n{trace}");
            }
            Assert.True(Math.Abs(outpost0 + deliveredSum - m.Drained - outpostTank.amount) < 1e-6,
                $"outpost {outpostTank.amount} != start {outpost0} + delivered {deliveredSum} - used {m.Drained}\n{trace}");
        }

        // catches: a delivery capped by the wrong rows (another run's, none, or a later
        // window's) over warps, saves, Re-Fly starts and Discard Re-fly loads: a short run
        // delivering more than its origin paid (cargo created), a full run capped by a
        // neighbour's shortfall (cargo lost), a nearly full outpost skipped instead of filled,
        // or an origin asked for more than the outpost has room for.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        public void RandomTimeline_FillsTheOutpost_PaysOnlyWhatLands(int seed)
        {
            RunPaymentTimeline(seed);
        }

        private void RunPaymentTimeline(int seed)
        {
            var rng = new Random(seed);
            double outpost0 = 100.0 * rng.Next(0, 4);
            InstallPaymentRoute(seed, outpost0);
            var env = new ChainEnv(this);

            var model = new PaymentModel { UT = Anchor, Outpost = outpost0 };
            RouteOrchestrator.Tick(Anchor, env);
            PaymentModelTick(model, Anchor);

            var saves = new List<PaymentSave>();
            int loads = 0;
            int shortDelivered = 0;
            int partialDelivered = 0;
            var trace = new StringBuilder("seed=" + seed.ToString(IC) + " outpost0=" + outpost0.ToString(IC));
            // Steps under the cadence dominate so most cycles fire on their own tick.
            double[] steps = { 1.0, 5.0, 20.0, 50.0, 97.0, 200.0, 299.0, 450.0 };

            for (int op = 0; op < 80; op++)
            {
                int pick = rng.Next(100);
                if (pick < 14)
                {
                    // The player burns some of the outpost's fuel.
                    double used = Math.Min(outpostTank.amount, 10.0 * rng.Next(1, 40) + 0.5);
                    trace.Append(" use(").Append(used.ToString("R", IC)).Append(')');
                    outpostTank.amount -= used;
                    model.Outpost -= used;
                    model.Drained += used;
                }
                else if (pick < 72)
                {
                    double step = steps[rng.Next(steps.Length)];
                    int count = 1 + rng.Next(30);
                    trace.Append(" warp(").Append(step.ToString(IC)).Append('x')
                        .Append(count.ToString(IC)).Append(')');
                    for (int i = 0; i < count; i++)
                    {
                        double ut = model.UT + step;
                        RouteOrchestrator.Tick(ut, env);
                        int shortBefore = model.ShortDelivered;
                        int partialBefore = model.PartialDelivered;
                        PaymentModelTick(model, ut);
                        shortDelivered += model.ShortDelivered - shortBefore;
                        partialDelivered += model.PartialDelivered - partialBefore;
                    }
                }
                else if (pick < 84 || saves.Count == 0)
                {
                    trace.Append(" save@").Append(model.UT.ToString("R", IC));
                    saves.Add(new PaymentSave
                    {
                        Model = model.Clone(),
                        Outpost = outpostTank.amount,
                        Routes = new List<Route> { SnapshotAsSaved(LiveRoute(PaymentRouteId)) },
                    });
                }
                else
                {
                    PaymentSave s = saves[rng.Next(saves.Count)];
                    bool reFly = pick < 92;
                    loads++;
                    trace.Append(reFly ? " reflyStart@" : " discardReFly@")
                        .Append(s.Model.UT.ToString("R", IC));
                    var savedRoutes = s.Routes.Select(SnapshotAsSaved).ToList();
                    if (reFly)
                    {
                        ReconciliationBundle bundle = ReconciliationBundle.Capture();
                        ReconciliationBundle.Restore(bundle, s.Model.UT, savedRoutes, s.Model.UT);
                    }
                    else
                    {
                        RouteLoadReconcile.ReconcileAtInSessionLoad(
                            LoadKind.DiscardReFly, s.Model.UT, s.Model.UT, savedRoutes);
                    }
                    outpostTank.amount = s.Outpost;
                    model = s.Model.Clone();
                    saves.RemoveAll(x => x.Model.UT > s.Model.UT);
                    RouteOrchestrator.Tick(model.UT, env);
                }

                AssertPaymentInvariants(model, outpost0, trace.ToString());
            }

            Assert.True(shortDelivered > 0, "no short run delivered: " + trace);
            Assert.True(partialDelivered > 0, "no run met a nearly full outpost: " + trace);
            Assert.True(loads > 0, "no load-back drawn: " + trace);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("supply short this cycle - capping delivery to what is aboard"));
        }
    }
}
