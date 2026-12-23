using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The balance of one route run (<see cref="RouteRunCargo"/>, owner rulings 2026-12-23): what
    /// is aboard at each stop, what the origin pays there, what a pickup source gives, and that no
    /// stop ever receives more than the run took on. Stops are named in play order: origin S pays,
    /// P is a pickup source, B and C are stations.
    /// </summary>
    public class RouteRunCargoTests
    {
        private const string LF = "LiquidFuel";
        private const string Ox = "Oxidizer";
        private const string Run = "cycle-0";
        private const double Full = double.PositiveInfinity;

        // ------------------------------------------------------------------
        // Fixtures
        // ------------------------------------------------------------------

        private static Dictionary<string, double> M(params (string Name, double Amount)[] entries) =>
            entries.ToDictionary(e => e.Name, e => e.Amount, StringComparer.Ordinal);

        private static RouteStop Drop(params (string, double)[] cargo) => new RouteStop { DeliveryManifest = M(cargo) };

        private static RouteStop Load(params (string, double)[] cargo) => new RouteStop { PickupManifest = M(cargo) };

        private static Route VesselRoute(Dictionary<string, double> cost, params RouteStop[] stops) =>
            new Route { Id = "r", CostManifest = cost, Stops = stops.ToList() };

        private static InventoryPayloadItem Part(string hash, int quantity) =>
            new InventoryPayloadItem { IdentityHash = hash, PartName = "part-" + hash, Quantity = quantity };

        /// <summary>The room of a one-cargo route, per stop.</summary>
        private static RouteRunRoom Room(params double[] perStop) =>
            new RouteRunRoom(new[] { perStop }, new int[perStop.Length], 0);

        private static RouteEvent Row(RouteEventType type, int stop, Dictionary<string, double> cargo) =>
            new RouteEvent
            {
                Type = type, RouteId = "r", RouteCycleId = Run, RouteStopIndex = stop, RouteResourceManifest = cargo,
            };

        /// <summary>
        /// Flies the rest of a run through the pieces the orchestrator uses at each stop, with the
        /// room a stop has when the ship gets there: the pickup half, the origin's payment, the
        /// delivery capped by what is aboard. Returns what each stop received.
        /// </summary>
        private sealed class Flight
        {
            internal readonly Route Route;
            internal readonly List<RouteEvent> Rows = new List<RouteEvent>();
            internal double OriginStock = 1e9;
            internal double SourceStock = 1e9;
            internal readonly double[] Received;
            internal readonly double[] Given;
            internal readonly double[] Paid;

            internal Flight(Route route)
            {
                Route = route;
                Received = new double[route.Stops.Count];
                Given = new double[route.Stops.Count];
                Paid = new double[route.Stops.Count];
            }

            internal void Arrive(int stop, params double[] roomNow)
            {
                RouteRunCargo cargo = RouteRunCargo.FromRows(Route, Run, Rows);
                RouteCargoAmounts pickup = cargo.Forecast(stop, Room(roomNow)).PickupAt(stop);
                if (pickup.Resources.TryGetValue(LF, out double wanted))
                {
                    Given[stop] = Math.Min(wanted, SourceStock);
                    SourceStock -= Given[stop];
                    Rows.Add(Row(RouteEventType.RouteCargoPickedUp, stop, M((LF, Given[stop]))));
                }
                cargo = RouteRunCargo.FromRows(Route, Run, Rows);
                double Takes(RouteRunCargo.CargoLine line) =>
                    RouteRunCargo.AmountThatFits(line.Delivery[stop], roomNow[stop], false);
                double share = cargo.DeliveredShare(stop, Takes);
                RouteCargoAmounts due = cargo.Amounts(
                    (line, l) => RouteRunCargo.PaymentAt(line, stop, Takes(line), share));
                if (due.Resources.TryGetValue(LF, out double owed))
                {
                    Paid[stop] = Math.Min(owed, OriginStock);
                    OriginStock -= Paid[stop];
                    Rows.Add(Row(RouteEventType.RouteCargoDebited, stop, M((LF, Paid[stop]))));
                }
                cargo = RouteRunCargo.FromRows(Route, Run, Rows);
                Received[stop] = Math.Min(Takes(cargo.Lines[0]), cargo.AboardAt(LF, false, stop));
                Rows.Add(Row(RouteEventType.RouteCargoDelivered, stop,
                    Received[stop] > 0.0 ? M((LF, Received[stop])) : null));
            }
        }

        private static RouteRunForecast Forecast(Route route, params double[] room) =>
            RouteRunCargo.NewRun(route).Forecast(0, room.Length == 0 ? null : Room(room));

        // ------------------------------------------------------------------
        // The origin pays at each stop
        // ------------------------------------------------------------------

        // catches: the origin paying the recorded load instead of what the station takes
        // (cargo lost), or nothing for a partial stop (cargo created). S to B, 500 recorded.
        [Theory]
        [InlineData(1000.0, 500.0)]
        [InlineData(500.0, 500.0)]
        [InlineData(100.0, 100.0)]
        [InlineData(0.0, 0.0)]
        public void OneStop_OriginPaysExactlyWhatTheStationTakes(double room, double expected)
        {
            var flight = new Flight(VesselRoute(M((LF, 500.0)), Drop((LF, 500.0)))) { OriginStock = 2000.0 };

            flight.Arrive(0, room);

            Assert.Equal(expected, flight.Received[0], 9);
            Assert.Equal(2000.0 - expected, flight.OriginStock, 9);
        }

        // catches: S paying for the whole run at the first stop, a full B costing C its share,
        // or C's room at departure deciding instead of its room at arrival (S to B to C,
        // 200 and 300 recorded).
        [Theory]
        [InlineData(1000.0, 1000.0, 200.0, 300.0)]
        [InlineData(50.0, 1000.0, 50.0, 300.0)]
        [InlineData(0.0, 1000.0, 0.0, 300.0)]
        [InlineData(1000.0, 120.0, 200.0, 120.0)]
        [InlineData(1000.0, 0.0, 200.0, 0.0)]
        [InlineData(40.0, 70.0, 40.0, 70.0)]
        public void TwoStops_EachIsPaidForWhenTheShipArrives(
            double roomB, double roomC, double toB, double toC)
        {
            var flight = new Flight(VesselRoute(M((LF, 500.0)), Drop((LF, 200.0)), Drop((LF, 300.0))))
            {
                OriginStock = 500.0,
            };

            flight.Arrive(0, roomB, Full);
            Assert.Equal(500.0 - toB, flight.OriginStock, 9);
            flight.Arrive(1, roomB, roomC);

            Assert.Equal(new[] { toB, toC }, flight.Received);
            Assert.Equal(new[] { toB, toC }, flight.Paid);
            Assert.Equal(500.0, flight.OriginStock + toB + toC, 9);
        }

        // catches: cargo created when the player emptied S between the stops: C gets what S
        // still has, never the recorded amount.
        [Fact]
        public void OriginDrainedBetweenStops_TheLaterStopGetsWhatIsLeft()
        {
            var flight = new Flight(VesselRoute(M((LF, 500.0)), Drop((LF, 200.0)), Drop((LF, 300.0))))
            {
                OriginStock = 500.0,
            };
            flight.Arrive(0, Full, Full);
            flight.OriginStock = 80.0;
            flight.Arrive(1, Full, Full);

            Assert.Equal(80.0, flight.Received[1], 9);
            Assert.Equal(0.0, flight.OriginStock, 9);
        }

        // catches: a run an older build started, which took the whole 500 at the first stop,
        // paying again at the second. What it has aboard is delivered.
        [Fact]
        public void RunAnOlderBuildPaidInFull_PaysNothingMore()
        {
            Route route = VesselRoute(M((LF, 500.0)), Drop((LF, 200.0)), Drop((LF, 300.0)));
            var flight = new Flight(route) { OriginStock = 1000.0 };
            flight.Rows.Add(Row(RouteEventType.RouteCargoDebited, 0, M((LF, 500.0))));
            flight.Rows.Add(Row(RouteEventType.RouteCargoDelivered, 0, M((LF, 200.0))));

            Assert.True(RouteRunCargo.FromRows(route, Run, flight.Rows).AnythingAboard);
            flight.Arrive(1, Full, Full);

            Assert.Equal(300.0, flight.Received[1], 9);
            Assert.Equal(1000.0, flight.OriginStock, 9);
            Assert.False(RouteRunCargo.FromRows(route, Run, flight.Rows).AnythingAboard);
        }

        // catches: rows of another run or another route counted as this run's cargo.
        [Fact]
        public void FromRows_ReadsOnlyThisRunOfThisRoute()
        {
            Route route = VesselRoute(M((LF, 500.0)), Drop((LF, 200.0)), Drop((LF, 300.0)));
            RouteEvent otherRun = Row(RouteEventType.RouteCargoDebited, 0, M((LF, 500.0)));
            otherRun.RouteCycleId = "cycle-1";
            RouteEvent otherRoute = Row(RouteEventType.RouteCargoDebited, 0, M((LF, 500.0)));
            otherRoute.RouteId = "other";
            RouteEvent sent = Row(RouteEventType.RouteDispatched, 0, null);

            RouteRunCargo cargo = RouteRunCargo.FromRows(route, Run, new[] { otherRun, otherRoute, null, sent });

            Assert.Equal(0.0, cargo.AboardAt(LF, false, 0));
            Assert.False(cargo.AnythingAboard);
        }

        // catches: a Space Center or mining origin asked to pay, or its delivery capped at zero.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FreeOrigin_PaysNothing_StationStillFills(bool spaceCenter)
        {
            Route route = VesselRoute(spaceCenter ? M((LF, 500.0)) : M(), Drop((LF, 200.0)), Drop((LF, 300.0)));
            route.IsKscOrigin = spaceCenter;
            route.IsHarvestOrigin = !spaceCenter;
            var flight = new Flight(route) { OriginStock = 0.0 };

            flight.Arrive(0, 150.0, Full);
            flight.Arrive(1, Full, Full);

            Assert.Equal(new[] { 150.0, 300.0 }, flight.Received);
            Assert.Equal(new[] { 0.0, 0.0 }, flight.Paid);
        }

        // catches: cargo mined on the way charged to the origin, or the origin's own share
        // forgotten: 200 delivered, 120 of it from the origin, so 80 came aboard for free and
        // covers the first stop's need.
        [Fact]
        public void PartlyMinedRun_OriginPaysOnlyItsOwnShare()
        {
            var flight = new Flight(VesselRoute(M((LF, 120.0)), Drop((LF, 100.0)), Drop((LF, 100.0))));

            flight.Arrive(0, Full, Full);
            flight.Arrive(1, Full, Full);

            Assert.Equal(new[] { 100.0, 100.0 }, flight.Received);
            Assert.Equal(new[] { 20.0, 100.0 }, flight.Paid);
        }

        // ------------------------------------------------------------------
        // Going back to the origin (A to B to A), and cargo the run keeps
        // ------------------------------------------------------------------

        // catches: the recorded total not paid when the recorded run took cargo home, or paid
        // when nothing was left over. 300 loaded at A, 200 delivered: a run with room pays 300,
        // and one whose B takes 50 pays 50 and keeps nothing.
        [Theory]
        [InlineData(1000.0, 300.0)]
        [InlineData(50.0, 150.0)]
        public void SurplusTheRecordedRunTookHome_IsPaidAtTheLastDelivery(double roomB, double expectedPaid)
        {
            var flight = new Flight(VesselRoute(M((LF, 300.0)), Drop((LF, 200.0))));

            flight.Arrive(0, roomB);

            Assert.Equal(expectedPaid, flight.Paid[0], 9);
        }

        // catches: A to B to A reading A's tank as full although the run takes cargo out of A
        // first. A is full (no room) and is both the origin and the last stop; B takes 200 of
        // the 300, 100 goes back to A. Paying frees the room it needs.
        [Fact]
        public void LastStopIsTheOrigin_ItsOwnPaymentMakesTheRoom()
        {
            Route route = VesselRoute(M((LF, 300.0)), Drop((LF, 200.0)), Drop((LF, 100.0)));
            var room = new RouteRunRoom(new[] { new[] { 1000.0, 0.0 } }, new[] { 1, 2 }, originVessel: 2);

            RouteRunForecast forecast = RouteRunCargo.NewRun(route).Forecast(0, room);

            Assert.Equal(new[] { 200.0, 100.0 }, forecast.Delivered[0]);
            Assert.Equal(300.0, forecast.OriginFrom(0).Resources[LF], 9);
            Assert.Equal(100.0, forecast.OriginFrom(1).Resources[LF], 9);
        }

        // ------------------------------------------------------------------
        // Pickup sources
        // ------------------------------------------------------------------

        // catches: a pickup source emptied for cargo nobody has room for (P to C, 100
        // recorded), or a source giving less than the station has room for.
        [Theory]
        [InlineData(1000.0, 100.0)]
        [InlineData(40.0, 40.0)]
        [InlineData(0.0, 0.0)]
        public void PickupSource_GivesWhatTheLaterStopHasRoomFor(double roomC, double expected)
        {
            Route route = VesselRoute(M(), Load((LF, 100.0)), Drop((LF, 100.0)));
            var flight = new Flight(route) { SourceStock = 500.0 };

            flight.Arrive(0, Full, roomC);
            flight.Arrive(1, Full, roomC);

            Assert.Equal(expected, flight.Given[0], 9);
            Assert.Equal(expected, flight.Received[1], 9);
            Assert.Equal(500.0 - expected, flight.SourceStock, 9);
        }

        // catches: cargo the recorded run carried home no longer picked up because no stop
        // delivers it (a pickup-only route), or a carried-home surplus dropped when the
        // station has no room.
        [Fact]
        public void PickupTheRunTakesHome_IsStillTaken()
        {
            Assert.Equal(100.0, Forecast(VesselRoute(M(), Load((LF, 100.0))), 0.0)
                .PickupAt(0).Resources[LF], 9);
            // 100 picked up, 70 delivered, 30 taken home; the station is full.
            Assert.Equal(30.0, Forecast(VesselRoute(M(), Load((LF, 100.0)), Drop((LF, 70.0))), Full, 0.0)
                .PickupAt(0).Resources[LF], 9);
        }

        // catches: the first source giving what a later one brings, so that the wrong depot is
        // emptied and a run is held for cargo it does not need: 100 from A to B, then 50 loaded
        // at C, taken home or dropped at D. B has room for 30.
        [Theory]
        [InlineData(0.0, 30.0, 30.0, 50.0)]
        [InlineData(50.0, 30.0, 30.0, 50.0)]
        [InlineData(0.0, 0.0, 0.0, 50.0)]
        [InlineData(50.0, 1000.0, 100.0, 50.0)]
        public void EachSource_BringsItsOwnShare(double dropD, double roomB, double fromA, double fromC)
        {
            Route route = VesselRoute(M(), Load((LF, 100.0)), Drop((LF, 100.0)), Load((LF, 50.0)), Drop((LF, dropD)));
            var flight = new Flight(route);
            Assert.Equal(fromA, Forecast(route, Full, roomB, Full, Full).PickupAt(0).Resources
                .TryGetValue(LF, out double asked) ? asked : 0.0, 9);

            for (int i = 0; i < 4; i++)
                flight.Arrive(i, Full, roomB, Full, Full);

            Assert.Equal(new[] { fromA, 0.0, fromC, 0.0 }, flight.Given);
            Assert.Equal(new[] { 0.0, Math.Min(100.0, roomB), 0.0, dropD }, flight.Received);
        }

        // catches: a source asked for the origin's share of a later stop because the stop its own
        // cargo went to is full. P 50 and S 100 went to B, C 40 and S 20 to D (B full, D has room
        // for 30, then for all 60).
        [Theory]
        [InlineData(30.0, 30.0, 0.0)]
        [InlineData(60.0, 40.0, 20.0)]
        public void OriginsShareOfALaterStop_IsNotAskedOfAnEarlierSource(double roomD, double fromC, double fromS)
        {
            var flight = new Flight(VesselRoute(M((LF, 120.0)),
                Load((LF, 50.0)), Drop((LF, 150.0)), Load((LF, 40.0)), Drop((LF, 60.0))));
            for (int i = 0; i < 4; i++)
                flight.Arrive(i, Full, 0.0, Full, roomD);

            Assert.Equal(new[] { 0.0, 0.0, fromC, 0.0 }, flight.Given);
            Assert.Equal(new[] { 0.0, 0.0, 0.0, fromS }, flight.Paid);
            Assert.Equal(new[] { 0.0, 0.0, 0.0, roomD }, flight.Received);
        }

        // catches: the last stop starved in a run an older build started: S paid all 120 at B, so
        // the 20 aboard after it are D's, and C has to give its whole 40.
        [Fact]
        public void RunAnOlderBuildPaidInFull_LaterSourceStillGivesItsShare()
        {
            var flight = new Flight(VesselRoute(M((LF, 120.0)),
                Load((LF, 50.0)), Drop((LF, 150.0)), Load((LF, 40.0)), Drop((LF, 60.0))));
            flight.Rows.Add(Row(RouteEventType.RouteCargoPickedUp, 0, M((LF, 50.0))));
            flight.Rows.Add(Row(RouteEventType.RouteCargoDebited, 1, M((LF, 120.0))));
            flight.Rows.Add(Row(RouteEventType.RouteCargoDelivered, 1, M((LF, 150.0))));
            flight.Arrive(2, Full, Full, Full, Full);
            flight.Arrive(3, Full, Full, Full, Full);

            Assert.Equal(40.0, flight.Given[2], 9);
            Assert.Equal(60.0, flight.Received[3], 9);
            Assert.Equal(0.0, flight.Paid[3], 9);
        }

        // catches: a pickup source giving the surplus the depot's own cargo took home: 100 left
        // S and 50 came aboard at A, B got 120, so the 30 that came home are S's.
        [Fact]
        public void SurplusOfTheOrigin_IsNotAskedOfThePickup()
        {
            var flight = new Flight(VesselRoute(M((LF, 100.0)), Load((LF, 50.0)), Drop((LF, 120.0))));
            flight.Arrive(0, Full, 10.0);
            flight.Arrive(1, Full, 10.0);

            Assert.Equal(new[] { 10.0, 0.0 }, flight.Given);
            Assert.Equal(new[] { 0.0, 10.0 }, flight.Received);
            Assert.Equal(30.0, flight.Paid[1], 9);
        }

        // catches: S's surplus, aboard since the last delivery, counted as the cargo a later
        // source gives for the way home.
        [Fact]
        public void PickupAfterTheLastDelivery_IsTakenBesideTheOriginsSurplus()
        {
            var flight = new Flight(VesselRoute(M((LF, 100.0)), Drop((LF, 70.0)), Load((LF, 50.0))));
            flight.Arrive(0, Full, Full);
            flight.Arrive(1, Full, Full);

            Assert.Equal(100.0, flight.Paid[0], 9);
            Assert.Equal(50.0, flight.Given[1], 9);
        }

        // catches: a tank with room for the whole load, give or take float noise, read as partly
        // full.
        [Fact]
        public void RoomForTheWholeLoad_IgnoresFloatNoise()
        {
            Assert.Equal(97.6, RouteRunCargo.AmountThatFits(97.6, 400.0 - 302.4, false));
            Assert.Equal(97.6, RouteRunCargo.AmountThatFits(97.6, 97.6 - 1e-12, false));
            Assert.Equal(97.5, RouteRunCargo.AmountThatFits(97.6, 97.5, false));
        }

        // catches: a pickup that came up short delivered in full (cargo created), and the
        // origin asked to make up a pickup source's shortfall.
        [Fact]
        public void ShortPickup_CapsTheDelivery_OriginDoesNotMakeItUp()
        {
            var flight = new Flight(VesselRoute(M(), Load((LF, 100.0)), Drop((LF, 100.0)))) { SourceStock = 40.0 };
            flight.Arrive(0, Full, Full);
            flight.Arrive(1, Full, Full);

            Assert.Equal(40.0, flight.Received[1], 9);
            Assert.Equal(0.0, flight.Paid[1], 9);
        }

        // catches: the pickup covering an earlier stop's delivery: the ship drops 50 at B
        // before it loads 100 at C, so B's 50 is the origin's and C's 50 is the pickup's.
        [Fact]
        public void LaterPickup_DoesNotCoverAnEarlierStop()
        {
            var second = new RouteStop { PickupManifest = M((LF, 100.0)), DeliveryManifest = M((LF, 50.0)) };
            var flight = new Flight(VesselRoute(M((LF, 50.0)), Drop((LF, 50.0)), second)) { OriginStock = 0.0 };
            flight.Arrive(0, Full, Full);
            flight.Arrive(1, Full, Full);

            Assert.Equal(new[] { 0.0, 50.0 }, flight.Received);
        }

        // ------------------------------------------------------------------
        // Stored parts and cargo made on the way
        // ------------------------------------------------------------------

        // catches: a stored part delivered in fractions, counted without its quantity, or
        // mixed with a resource of the same name.
        [Fact]
        public void StoredParts_MoveInWholeUnits_ApartFromResources()
        {
            Route route = VesselRoute(M((LF, 10.0)), new RouteStop
            {
                DeliveryManifest = M((LF, 10.0)),
                InventoryDeliveryManifest = new List<InventoryPayloadItem> { Part(LF, 3) },
            });
            route.InventoryCostManifest = new List<InventoryPayloadItem> { Part(LF, 3) };
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            Assert.Equal(new[] { false, true }, cargo.Lines.Select(l => l.IsPart));

            RouteRunForecast forecast = cargo.Forecast(0, new RouteRunRoom(
                new[] { new[] { 4.5 }, new[] { 2.0 } }, new int[1], 0));

            Assert.Equal(4.5, forecast.Delivered[0][0], 9);
            Assert.Equal(2.0, forecast.Delivered[1][0], 9);
            InventoryPayloadItem due = Assert.Single(forecast.OriginFrom(0).Parts);
            Assert.Equal(2, due.Quantity);
        }

        // catches: an older build's delivered row, which names no stored parts, read as
        // "nothing delivered" (the parts would stay aboard and be delivered again).
        [Fact]
        public void DeliveredRowWithoutParts_CountsTheRecordedOnes()
        {
            Route route = VesselRoute(M(),
                new RouteStop { InventoryDeliveryManifest = new List<InventoryPayloadItem> { Part("h", 2) } },
                new RouteStop { InventoryDeliveryManifest = new List<InventoryPayloadItem> { Part("h", 1) } });
            route.InventoryCostManifest = new List<InventoryPayloadItem> { Part("h", 3) };
            RouteEvent paid = Row(RouteEventType.RouteCargoDebited, 0, null);
            paid.RouteInventoryManifest = new List<InventoryPayloadItem> { Part("h", 3) };
            RouteEvent old = Row(RouteEventType.RouteCargoDelivered, 0, null);

            Assert.Equal(1.0, RouteRunCargo.FromRows(route, Run, new[] { paid, old }).AboardAt("h", true, 1));

            // This build's row says what was stored.
            RouteEvent now = Row(RouteEventType.RouteCargoDelivered, 0, null);
            now.RouteInventoryManifest = new List<InventoryPayloadItem> { Part("h", 1) };
            Assert.Equal(2.0, RouteRunCargo.FromRows(route, Run, new[] { paid, now }).AboardAt("h", true, 1));
        }

        // catches: Ore the ship turns into fuel on the way charged in full although the
        // station took half the fuel, or never charged. 200 Ore in, 80 LF and 100 Ox out.
        [Fact]
        public void CargoConvertedOnTheWay_IsPaidByTheShareThatLands()
        {
            Route route = VesselRoute(M(("Ore", 200.0)), Drop((LF, 40.0), (Ox, 50.0)), Drop((LF, 40.0), (Ox, 50.0)));
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            Assert.Equal(new[] { LF, "Ore", Ox }, cargo.Lines.Select(l => l.Key));
            double[] some = { Full, Full };

            Assert.Equal(200.0, cargo.Forecast(0, null).OriginFrom(0).Resources["Ore"], 9);
            // B takes a quarter of the fuel; C takes none of it but all its Oxidizer.
            RouteRunForecast part = cargo.Forecast(0, new RouteRunRoom(
                new[] { new[] { 20.0, 0.0 }, some, new[] { 0.0, 50.0 } }, new int[2], 0));
            Assert.Equal(new[] { 50.0, 50.0 }, part.Paid[1]);
        }

        // ------------------------------------------------------------------
        // The whole recorded run, and conservation
        // ------------------------------------------------------------------

        // catches: any change to a run with room everywhere: it must take and deliver exactly
        // what was recorded, and pay exactly the recorded total.
        [Fact]
        public void RoomEverywhere_IsTheRecordedRun()
        {
            Route route = VesselRoute(M((LF, 90.0), ("Ore", 5.0)),
                new RouteStop { DeliveryManifest = M((LF, 50.0)), PickupManifest = M((Ox, 30.0)) },
                Load((LF, 25.0)), Drop((LF, 60.0), (Ox, 20.0)));

            RouteRunForecast forecast = Forecast(route);

            Assert.Equal(90.0, forecast.OriginFrom(0).Resources[LF], 9);
            Assert.Equal(5.0, forecast.OriginFrom(0).Resources["Ore"], 9);
            Assert.Equal(30.0, forecast.PickupAt(0).Resources[Ox], 9);
            Assert.Equal(25.0, forecast.PickupAt(1).Resources[LF], 9);
            RouteRunCargo cargo = forecast.Cargo;
            for (int l = 0; l < cargo.Lines.Count; l++)
                Assert.Equal(cargo.Lines[l].Delivery, forecast.Delivered[l]);
        }

        // catches: cargo the ship mines after a stop counted as if that stop could have it
        // already. 76 loaded and 5 dropped at the first stop, 17 mined on the way to the
        // second, which is full now: the first stop still gets its 5, and only 5 are loaded.
        [Fact]
        public void CargoMinedLater_DoesNotServeAnEarlierStop()
        {
            var both = new RouteStop { PickupManifest = M((LF, 76.0)), DeliveryManifest = M((LF, 5.0)) };
            var flight = new Flight(VesselRoute(M(), both, Drop((LF, 88.0))));

            flight.Arrive(0, 57.0, 0.0);
            flight.Arrive(1, 57.0, 0.0);

            Assert.Equal(5.0, flight.Received[0], 9);
            Assert.Equal(5.0, flight.Given[0], 9);
            Assert.Equal(0.0, flight.Received[1], 9);
        }

        // catches: any break of the balance over random routes, room and stock: a stop that
        // receives more than it has room for, more than was recorded or more than the run took
        // on; an origin that pays past the recorded total; and with the stock and room there,
        // a station left with room for cargo the route brings.
        [Fact]
        public void RandomRuns_NeverCreateCargo_AndFillWhatTheyCan()
        {
            int partial = 0, drained = 0;
            for (int seed = 0; seed < 4000; seed++)
            {
                var rng = new Random(seed);
                double Amount(int max) => rng.Next(3) == 0 ? 0.0 : Math.Round(rng.NextDouble() * max, 2);
                int n = 1 + rng.Next(4);
                var stops = new RouteStop[n];
                double net = 0.0, need = 0.0;
                for (int i = 0; i < n; i++)
                {
                    double load = rng.Next(3) == 0 ? Amount(100) : 0.0, drop = Amount(100);
                    stops[i] = new RouteStop
                    {
                        PickupManifest = load > 0.0 ? M((LF, load)) : null,
                        DeliveryManifest = drop > 0.0 ? M((LF, drop)) : null,
                    };
                    net += load - drop;
                    need = Math.Max(need, -net);
                }
                double cost = Math.Max(0.0, need + (rng.Next(3) - 1) * Amount(40));
                Route route = VesselRoute(cost > 0.0 ? M((LF, cost)) : M(), stops);
                if (RouteRunCargo.NewRun(route).Lines.Count == 0)
                    continue;
                var flight = new Flight(route)
                {
                    OriginStock = rng.Next(3) == 0 ? Amount(100) : 1e6,
                    SourceStock = rng.Next(4) == 0 ? Amount(100) : 1e6,
                };
                bool stocked = flight.OriginStock >= 1e6 && flight.SourceStock >= 1e6;
                double stockBefore = flight.OriginStock + flight.SourceStock;
                double free = RouteRunCargo.NewRun(route).Lines[0].Free.Sum();
                double[] room = Enumerable.Range(0, n).Select(_ => rng.Next(2) == 0 ? 1000.0 : Amount(120)).ToArray();

                for (int i = 0; i < n; i++)
                    flight.Arrive(i, room);

                string List(IEnumerable<double> xs) =>
                    string.Join(",", xs.Select(x => x.ToString("0.###", CultureInfo.InvariantCulture)));
                string ctx = "seed=" + seed.ToString(CultureInfo.InvariantCulture)
                    + " cost=" + List(new[] { cost })
                    + " load=" + List(stops.Select(x => x.PickupManifest?[LF] ?? 0.0))
                    + " drop=" + List(stops.Select(x => x.DeliveryManifest?[LF] ?? 0.0))
                    + " room=" + List(room) + " given=" + List(flight.Given) + " paid=" + List(flight.Paid)
                    + " received=" + List(flight.Received) + ":";
                double aboard = 0.0;
                for (int i = 0; i < n; i++)
                {
                    double recorded = stops[i].DeliveryManifest?[LF] ?? 0.0;
                    aboard += flight.Given[i] + flight.Paid[i];
                    Assert.True(flight.Received[i] <= Math.Min(room[i], recorded) + 1e-6, ctx + " over room or record");
                    if (stocked)
                        Assert.True(Math.Abs(flight.Received[i]
                            - RouteRunCargo.AmountThatFits(recorded, room[i], false)) < 1e-4, ctx + " left room");
                    aboard -= flight.Received[i];
                    if (flight.Received[i] > 0.0 && flight.Received[i] < recorded - 1e-6)
                        partial++;
                }
                Assert.True(flight.Paid.Sum() <= cost + 1e-6, ctx + " paid past the recorded total");
                Assert.True(aboard + free >= -1e-4, ctx + " delivered cargo it never took on");
                if (stocked && free <= 0.0 && RouteRunCargo.NewRun(route).Lines[0].LastDelivery >= 0)
                    Assert.True(Math.Abs(aboard - Math.Max(0.0, net + cost)) < 1e-4,
                        ctx + " came home with other cargo than recorded");
                Assert.True(Math.Abs(stockBefore - flight.OriginStock - flight.SourceStock
                    - flight.Paid.Sum() - flight.Given.Sum()) < 1e-3, ctx + " stock and rows disagree");
                if (!stocked)
                    drained++;
            }
            Assert.True(partial > 200, "partial deliveries=" + partial.ToString(CultureInfo.InvariantCulture));
            Assert.True(drained > 200, "short stocks=" + drained.ToString(CultureInfo.InvariantCulture));
        }
    }
}
