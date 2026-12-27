using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// What one run of a route has aboard at each stop, and so who pays what there
    /// (owner rulings 2026-12-23: a run fills a station until it is full, checked when the
    /// ship arrives; the origin pays at each stop, on arrival, only what that stop takes).
    /// Pure: the route's recorded cargo plus the cargo rows the run has written so far.
    ///
    /// <para><b>The recorded run.</b> Per resource and per stored-part kind a route records
    /// what each stop received and gave, and one total its origin vessel pays
    /// (<see cref="Route.CostManifest"/>). Cargo picked up on the way is used first, as the
    /// depot draw attributes it (<see cref="RouteProvenanceDrawOrder.OriginLast"/>); what is
    /// left of a delivery is the origin's share there. When the shares add up to more than the
    /// recorded total, the difference came aboard for free (mined on the way, or a Space Center
    /// origin, which pays nothing) and covers the earliest needs. When the total is larger, the
    /// surplus is paid at the last delivering stop: cargo the recorded run took home. So a run
    /// with room everywhere pays exactly the recorded total.</para>
    ///
    /// <para><b>The run so far</b> is read from its rows in the route event log, so a save and
    /// load between two stops changes nothing, and a run an older build started, which paid its
    /// whole total at the first stop, has that cargo aboard and pays nothing more.</para>
    ///
    /// <para>A stop never receives more than is aboard, so no short payment or pickup can
    /// create cargo.</para>
    /// </summary>
    internal sealed class RouteRunCargo
    {
        /// <summary>Below this an amount is float noise.</summary>
        internal const double Epsilon = 1e-6;

        /// <summary>One resource, or one stored-part kind (<see cref="Part"/> set, amounts in whole units).</summary>
        internal sealed class CargoLine
        {
            /// <summary>Resource name, or the stored part's identity hash.</summary>
            internal string Key;
            /// <summary>The stored part's payload (its Quantity is not read); null for a resource.</summary>
            internal InventoryPayloadItem Part;
            /// <summary>Recorded amount per stop.</summary>
            internal double[] Pickup;
            internal double[] Delivery;
            /// <summary>Cargo that came aboard for free before each stop's delivery.</summary>
            internal double[] Free;
            /// <summary>The part of each stop's <see cref="Delivery"/> that recorded pickups covered,
            /// the cargo loaded first going out first.</summary>
            internal double[] FromPickups;
            /// <summary>What the origin vessel pays for the whole recorded run.</summary>
            internal double Cost;
            /// <summary>The part of <see cref="Cost"/> no stop needed (paid at the last delivery).</summary>
            internal double Surplus;
            /// <summary>What the recorded run still had aboard after its last stop.</summary>
            internal double TakenHome;
            /// <summary>The last stop that receives this cargo, -1 when none does.</summary>
            internal int LastDelivery = -1;
            /// <summary>The stops the player leaves this cargo out at (<see cref="RouteCargoSettings"/>).</summary>
            internal bool[] LeftOut;

            // The run so far, per stop.
            internal double[] PickedUp;
            internal double[] Paid;
            internal double[] Delivered;

            internal bool IsPart => Part != null;
            internal double PaidSoFar => Sum(Paid, 0, Paid.Length);
        }

        private readonly List<CargoLine> lines = new List<CargoLine>();

        internal IReadOnlyList<CargoLine> Lines => lines;
        internal int StopCount { get; private set; }

        // The last stop with a cargo row, -1 when the run has moved nothing yet.
        private int lastStopWithRow = -1;

        /// <summary>True when something is left aboard after the run's last cargo row.</summary>
        internal bool AnythingAboard
        {
            get
            {
                if (lastStopWithRow < 0)
                    return false;
                foreach (CargoLine line in lines)
                    if (AboardAt(line, lastStopWithRow) - line.Delivered[lastStopWithRow] > Epsilon)
                        return true;
                return false;
            }
        }

        /// <summary>The run of <paramref name="route"/> with nothing moved yet.</summary>
        internal static RouteRunCargo NewRun(Route route)
        {
            var cargo = new RouteRunCargo { StopCount = route?.Stops?.Count ?? 0 };
            if (cargo.StopCount == 0)
                return cargo;
            for (int i = 0; i < cargo.StopCount; i++)
            {
                RouteStop stop = route.Stops[i];
                if (stop == null)
                    continue;
                cargo.AddRecorded(stop.PickupManifest, i, pickup: true);
                cargo.AddRecorded(stop.DeliveryManifest, i, pickup: false);
                cargo.AddRecorded(stop.InventoryPickupManifest, i, pickup: true);
                cargo.AddRecorded(stop.InventoryDeliveryManifest, i, pickup: false);
            }
            if (OriginPays(route))
            {
                if (route.CostManifest != null)
                    foreach (KeyValuePair<string, double> kv in route.CostManifest)
                        if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0.0)
                            cargo.LineOf(kv.Key, null).Cost += kv.Value;
                if (route.InventoryCostManifest != null)
                    foreach (InventoryPayloadItem item in route.InventoryCostManifest)
                        if (IsUsable(item))
                            cargo.LineOf(item.IdentityHash, item).Cost += item.Quantity;
            }
            foreach (CargoLine line in cargo.lines)
            {
                Settle(line);
                for (int i = 0; i < cargo.StopCount; i++)
                    line.LeftOut[i] = !RouteCargoSettings.Delivers(
                        route.Stops[i], line.IsPart ? line.Part.PartName : line.Key, line.IsPart);
            }
            cargo.lines.Sort((a, b) => a.IsPart != b.IsPart
                ? (a.IsPart ? 1 : -1)
                : string.CompareOrdinal(a.Key, b.Key));
            return cargo;
        }

        /// <summary>
        /// The run of <paramref name="route"/> with id <paramref name="cycleId"/> as its rows
        /// tell it. <paramref name="rows"/> may hold other routes' and other cycles' rows.
        /// </summary>
        internal static RouteRunCargo FromRows(Route route, string cycleId, IReadOnlyList<RouteEvent> rows)
        {
            RouteRunCargo cargo = NewRun(route);
            if (cargo.StopCount == 0 || rows == null || string.IsNullOrEmpty(cycleId))
                return cargo;
            for (int i = 0; i < rows.Count; i++)
            {
                RouteEvent e = rows[i];
                if (e == null
                    || !string.Equals(e.RouteId, route.Id, StringComparison.Ordinal)
                    || !string.Equals(e.RouteCycleId, cycleId, StringComparison.Ordinal))
                    continue;
                cargo.AddRow(e);
            }
            foreach (CargoLine line in cargo.lines)
                for (int i = 0; line.IsPart && i < cargo.StopCount; i++)
                    line.Delivered[i] = Math.Min(line.Delivered[i], AboardAt(line, i));
            return cargo;
        }

        /// <summary>Counts one more cargo row of this run.</summary>
        internal void AddRow(RouteEvent e)
        {
            // A one-stop run's sent and paid rows carry no stop index (-1).
            int stop = e.RouteStopIndex >= 0 ? e.RouteStopIndex : 0;
            // Propellant a circling run burned is no cargo aboard.
            if (stop >= StopCount || e.Type == RouteEventType.RouteFuelDebited
                || !RetiredRouteCargoStore.IsCargoRowType(e.Type))
                return;
            lastStopWithRow = Math.Max(lastStopWithRow, stop);
            foreach (CargoLine line in lines)
            {
                switch (e.Type)
                {
                    case RouteEventType.RouteCargoPickedUp:
                        line.PickedUp[stop] += AmountOf(line, e);
                        break;
                    case RouteEventType.RouteCargoDebited:
                        line.Paid[stop] += AmountOf(line, e);
                        break;
                    case RouteEventType.RouteCargoDelivered:
                        // A row an older build wrote names no stored parts: read it as
                        // the recorded parts, as far as they were aboard.
                        line.Delivered[stop] += line.IsPart && !e.RoutePartsCounted
                            && e.RouteInventoryManifest == null && e.RouteRequestedInventoryManifest == null
                                ? line.Delivery[stop]
                                : AmountOf(line, e);
                        break;
                }
            }
        }

        /// <summary>True when the route's origin is a vessel that pays for its cargo: a Space
        /// Center is free and a mining origin has no vessel.</summary>
        internal static bool OriginPays(Route route)
        {
            return route != null && !route.IsKscOrigin && !route.IsHarvestOrigin;
        }

        /// <summary>
        /// What is aboard when the delivery at <paramref name="stop"/> begins: everything that
        /// came aboard up to and including this stop, less what earlier stops received. Counts
        /// what the origin already paid at this stop.
        /// </summary>
        internal static double AboardAt(CargoLine line, int stop)
        {
            double aboard = Sum(line.PickedUp, 0, stop + 1) + Sum(line.Free, 0, stop + 1)
                + Sum(line.Paid, 0, stop + 1) - Sum(line.Delivered, 0, stop);
            return aboard > Epsilon ? aboard : 0.0;
        }

        /// <summary><see cref="AboardAt(CargoLine, int)"/> of the cargo named <paramref name="key"/>,
        /// a stored part's identity hash when <paramref name="isPart"/>.</summary>
        internal double AboardAt(string key, bool isPart, int stop)
        {
            foreach (CargoLine line in lines)
                if (line.IsPart == isPart && string.Equals(line.Key, key, StringComparison.Ordinal))
                    return AboardAt(line, stop);
            return 0.0;
        }

        /// <summary>
        /// Plain-ASCII "Name=amount" list, for the log, of what <paramref name="stop"/> would
        /// take (<paramref name="taken"/>) but is not aboard; null when nothing is missing.
        /// </summary>
        internal string DescribeMissing(int stop, Func<CargoLine, double> taken)
        {
            string text = null;
            foreach (CargoLine line in lines)
            {
                double missing = taken(line) - AboardAt(line, stop);
                if (missing > Epsilon)
                    text += (text == null ? string.Empty : " ") + (line.IsPart ? line.Part.PartName : line.Key)
                        + "=" + missing.ToString("R", CultureInfo.InvariantCulture);
            }
            return text;
        }

        /// <summary>
        /// What the origin has to pay at <paramref name="stop"/> so that the stop receives
        /// <paramref name="taken"/>. <paramref name="deliveredShare"/> (<see cref="DeliveredShare"/>,
        /// this stop included) decides a cost no stop receives.
        /// </summary>
        internal static double PaymentAt(CargoLine line, int stop, double taken, double deliveredShare)
        {
            return Clean(line, line.LastDelivery < 0
                ? UndeliveredCostDue(line, deliveredShare, line.PaidSoFar)
                : OriginShare(line, stop, taken, AboardAt(line, stop), line.PaidSoFar));
        }

        // What is not aboard of the cargo a stop takes, and at the last delivering stop also the
        // surplus the recorded run took home (of a stored part only where it is not left out: a part
        // left out stays in the depot); never past the recorded total for the whole run.
        private static double OriginShare(CargoLine line, int stop, double taken, double aboard, double paidSoFar)
        {
            double left = Math.Max(0.0, line.Cost - paidSoFar);
            double pay = Math.Min(Math.Max(0.0, taken - aboard), left);
            if (stop == line.LastDelivery && line.Surplus > 0.0 && !(line.IsPart && line.LeftOut[stop]))
            {
                double keptAboard = Math.Max(0.0, aboard + pay - taken);
                double surplus = Math.Min(line.Surplus, line.TakenHome - keptAboard);
                pay += Math.Min(Math.Max(0.0, surplus), left - pay);
            }
            return pay;
        }

        // A cost no stop receives (what a converter on the ship uses up) follows the share of
        // the run's cargo that has landed.
        private static double UndeliveredCostDue(CargoLine line, double deliveredShare, double paidSoFar)
        {
            double due = deliveredShare >= 1.0 - 1e-9 ? line.Cost : line.Cost * deliveredShare;
            return Math.Max(0.0, due - paidSoFar);
        }

        /// <summary>
        /// The share of the run's recorded deliveries that has landed after the delivery at
        /// <paramref name="stop"/>, the largest over its cargo lines (cargo one converter makes
        /// together needs the whole input for its largest part). <paramref name="takenHere"/>
        /// gives what this stop receives of a line.
        /// </summary>
        internal double DeliveredShare(int stop, Func<CargoLine, double> takenHere)
        {
            double best = 0.0;
            foreach (CargoLine line in lines)
            {
                double recorded = Sum(line.Delivery, 0, StopCount);
                if (!(recorded > 0.0))
                    continue;
                double share = (Sum(line.Delivered, 0, stop) + takenHere(line)) / recorded;
                if (share > best)
                    best = share;
            }
            return Math.Min(best, 1.0);
        }

        /// <summary>
        /// The positive amounts <paramref name="amountOf"/> gives over the run's lines (called
        /// with the line and its index).
        /// </summary>
        internal RouteCargoAmounts Amounts(Func<CargoLine, int, double> amountOf)
        {
            var amounts = new RouteCargoAmounts();
            for (int l = 0; l < lines.Count; l++)
            {
                double amount = Clean(lines[l], amountOf(lines[l], l));
                if (!(amount > 0.0))
                    continue;
                if (!lines[l].IsPart)
                {
                    amounts.Resources[lines[l].Key] = amount;
                    continue;
                }
                InventoryPayloadItem item = lines[l].Part.DeepClone();
                item.Quantity = (int)amount;
                amounts.Parts.Add(item);
            }
            return amounts;
        }

        /// <summary>True when the recorded run received or gave anything at <paramref name="stop"/>.</summary>
        internal bool MovesCargoAt(int stop)
        {
            foreach (CargoLine line in lines)
                if (line.Pickup[stop] > 0.0 || line.Delivery[stop] > 0.0)
                    return true;
            return false;
        }

        /// <summary>
        /// How the rest of the run goes from <paramref name="fromStop"/> on with the room every
        /// stop has now: what each source gives and each stop receives. A pickup source gives no
        /// more than its own stop and the later ones still need beyond what is aboard, what comes
        /// aboard for free and what a later source brings, plus what the recorded run took home of
        /// it; the origin pays last. Cargo the run takes out of a vessel makes room on that same
        /// vessel (a route back to its own origin).
        /// </summary>
        internal RouteRunForecast Forecast(int fromStop, RouteRunRoom room)
        {
            var forecast = new RouteRunForecast(this, fromStop) { Room = room };
            // The room a payment frees is known only once the payments are: the second pass
            // counts what the first one takes out.
            Walk(forecast, fromStop, room, null);
            if (room != null && room.HasSharedVessels)
            {
                var second = new RouteRunForecast(this, fromStop) { Room = room };
                Walk(second, fromStop, room, forecast);
                return second;
            }
            return forecast;
        }

        private void Walk(RouteRunForecast into, int fromStop, RouteRunRoom room, RouteRunForecast freed)
        {
            // What each stop takes, then what each source gives for it.
            for (int l = 0; l < lines.Count; l++)
            {
                CargoLine line = lines[l];
                for (int k = fromStop; k < StopCount; k++)
                {
                    double wants = line.LeftOut[k] ? 0.0 : line.Delivery[k];
                    if (!(wants > 0.0))
                        continue;
                    double free = room?.RoomFor(l, k) ?? double.PositiveInfinity;
                    if (!double.IsPositiveInfinity(free) && !line.IsPart && room.HasSharedVessels)
                    {
                        for (int e = fromStop; e < k; e++)
                            if (room.SameVessel(e, k))
                                free -= into.Delivered[l][e];
                        if (freed != null)
                            for (int e = fromStop; e <= k; e++)
                            {
                                if (room.SameVessel(e, k))
                                    free += freed.PickedUp[l][e];
                                if (room.OriginIs(k))
                                    free += freed.Paid[l][e];
                            }
                    }
                    into.Delivered[l][k] = AmountThatFits(wants, free, line.IsPart);
                }

                double aboard = Sum(line.PickedUp, 0, fromStop) + Sum(line.Free, 0, fromStop)
                    + Sum(line.Paid, 0, fromStop) - Sum(line.Delivered, 0, fromStop);
                double paid = line.PaidSoFar;
                for (int k = fromStop; k < StopCount; k++)
                {
                    if (line.Pickup[k] > 0.0)
                    {
                        double give = Math.Min(line.Pickup[k],
                            Math.Max(0.0, NeededFrom(line, into.Delivered[l], k, line.Cost - paid > Epsilon) - aboard));
                        into.PickedUp[l][k] = line.Pickup[k] - give <= Epsilon ? line.Pickup[k] : Clean(line, give);
                    }
                    aboard += into.PickedUp[l][k] + line.Free[k];
                    if (line.LastDelivery < 0)
                        continue;
                    double taken = into.Delivered[l][k];
                    double pay = Clean(line, OriginShare(line, k, taken, Math.Max(0.0, aboard), paid));
                    into.Paid[l][k] = pay;
                    paid += pay;
                    aboard += pay;
                    into.Delivered[l][k] = Clean(line, Math.Min(taken, aboard));
                    aboard -= into.Delivered[l][k];
                }
            }

            // A cost no stop receives follows the share of the cargo that lands.
            for (int l = 0; l < lines.Count; l++)
            {
                CargoLine line = lines[l];
                if (line.LastDelivery >= 0 || !(line.Cost > 0.0))
                    continue;
                double paid = line.PaidSoFar;
                for (int k = fromStop; k < StopCount; k++)
                {
                    double share = 0.0;
                    for (int d = 0; d < lines.Count; d++)
                    {
                        double recorded = Sum(lines[d].Delivery, 0, StopCount);
                        if (recorded > 0.0)
                            share = Math.Max(share, (Sum(lines[d].Delivered, 0, fromStop)
                                + Sum(into.Delivered[d], fromStop, k + 1)) / recorded);
                    }
                    into.Paid[l][k] = Clean(line, UndeliveredCostDue(line, Math.Min(share, 1.0), paid));
                    paid += into.Paid[l][k];
                }
            }
        }

        // What has to be aboard at a stop's pickup for that stop and the later ones to receive
        // their share and for what the recorded run took home of the cargo loaded by then. What a
        // later stop received from a pickup after this one is that pickup's to bring, and the
        // origin's share is the origin's as long as it has not paid for the whole run, so one
        // source is never emptied, or a run held, for another's cargo. Free cargo helps only from
        // the stop where it comes aboard, so each later stop is looked at on its own.
        private double NeededFrom(CargoLine line, double[] delivered, int stop, bool originStillPays)
        {
            double loaded = Sum(line.Pickup, 0, stop + 1);
            double givenOut = Sum(line.FromPickups, 0, stop);
            double most = 0.0;
            double running = 0.0;
            for (int k = stop; k < StopCount; k++)
            {
                double loadedByNow = Math.Min(line.FromPickups[k], Math.Max(0.0, loaded - givenOut));
                double notFromHere = originStillPays
                    ? line.Delivery[k] - line.Free[k] - loadedByNow
                    : line.FromPickups[k] - loadedByNow;
                givenOut += line.FromPickups[k];
                running += Math.Min(delivered[k], line.Delivery[k] - notFromHere) - line.Free[k];
                most = Math.Max(most, running);
            }
            double home = Math.Max(0.0, loaded - givenOut);
            // The origin's surplus came aboard at the last delivery and goes home as well.
            if (stop > line.LastDelivery)
                home += line.Surplus;
            return Math.Max(most, running + home);
        }

        /// <summary>
        /// What a stop takes of <paramref name="wanted"/> with <paramref name="room"/> free. Less
        /// than <see cref="SmallestDelivery"/> of a resource, or a whole part, counts as full.
        /// </summary>
        internal static double AmountThatFits(double wanted, double room, bool isPart)
        {
            if (!(wanted > 0.0) || !(room > 0.0))
                return 0.0;
            if (room >= wanted - Epsilon)
                return wanted;
            if (isPart)
                return Math.Floor(room + 1e-9);
            return room >= SmallestDelivery ? room : 0.0;
        }

        /// <summary>The least a delivery is worth making: KSP shows amounts to two decimals, so
        /// a tank with less room than this reads full.</summary>
        internal const double SmallestDelivery = 0.01;

        // Recorded amounts to schedule: the origin's share per stop, free cargo, surplus.
        private static void Settle(CargoLine line)
        {
            int n = line.Pickup.Length;
            var share = new double[n];
            line.FromPickups = new double[n];
            double aboard = 0.0;
            double shares = 0.0;
            for (int i = 0; i < n; i++)
            {
                aboard += line.Pickup[i];
                double need = line.Delivery[i] - aboard;
                line.FromPickups[i] = Math.Min(line.Delivery[i], aboard);
                if (need > Epsilon)
                {
                    share[i] = need;
                    shares += need;
                    aboard = 0.0;
                }
                else
                {
                    aboard = Math.Max(0.0, aboard - line.Delivery[i]);
                }
                if (line.Delivery[i] > 0.0)
                    line.LastDelivery = i;
            }
            double free = shares - line.Cost;
            for (int i = 0; i < n && free > Epsilon; i++)
            {
                line.Free[i] = Math.Min(share[i], free);
                free -= line.Free[i];
            }
            line.Surplus = line.LastDelivery >= 0 && line.Cost - shares > Epsilon ? line.Cost - shares : 0.0;
            line.TakenHome = aboard + line.Surplus;
        }

        private static double AmountOf(CargoLine line, RouteEvent e)
        {
            if (!line.IsPart)
                return e.RouteResourceManifest != null
                    && e.RouteResourceManifest.TryGetValue(line.Key, out double v) && v > 0.0 ? v : 0.0;
            double units = 0.0;
            if (e.RouteInventoryManifest != null)
                foreach (InventoryPayloadItem item in e.RouteInventoryManifest)
                    if (IsUsable(item) && string.Equals(item.IdentityHash, line.Key, StringComparison.Ordinal))
                        units += item.Quantity;
            return units;
        }

        private void AddRecorded(Dictionary<string, double> manifest, int stop, bool pickup)
        {
            if (manifest == null)
                return;
            foreach (KeyValuePair<string, double> kv in manifest)
            {
                if (string.IsNullOrEmpty(kv.Key) || !(kv.Value > 0.0))
                    continue;
                CargoLine line = LineOf(kv.Key, null);
                (pickup ? line.Pickup : line.Delivery)[stop] += kv.Value;
            }
        }

        private void AddRecorded(List<InventoryPayloadItem> manifest, int stop, bool pickup)
        {
            if (manifest == null)
                return;
            foreach (InventoryPayloadItem item in manifest)
            {
                if (!IsUsable(item))
                    continue;
                CargoLine line = LineOf(item.IdentityHash, item);
                (pickup ? line.Pickup : line.Delivery)[stop] += item.Quantity;
            }
        }

        private CargoLine LineOf(string key, InventoryPayloadItem part)
        {
            foreach (CargoLine line in lines)
                if (line.IsPart == (part != null) && string.Equals(line.Key, key, StringComparison.Ordinal))
                    return line;
            var added = new CargoLine
            {
                Key = key,
                Part = part,
                Pickup = new double[StopCount],
                Delivery = new double[StopCount],
                Free = new double[StopCount],
                LeftOut = new bool[StopCount],
                PickedUp = new double[StopCount],
                Paid = new double[StopCount],
                Delivered = new double[StopCount],
            };
            lines.Add(added);
            return added;
        }

        private static bool IsUsable(InventoryPayloadItem item)
        {
            return item != null && !string.IsNullOrEmpty(item.IdentityHash) && item.Quantity > 0;
        }

        internal static double Sum(double[] values, int from, int to)
        {
            double sum = 0.0;
            for (int i = from; i < to; i++)
                sum += values[i];
            return sum;
        }

        private static double Clean(CargoLine line, double amount)
        {
            if (!(amount > Epsilon))
                return 0.0;
            return line.IsPart ? Math.Round(amount) : amount;
        }
    }

    /// <summary>Cargo to move at one place: resources by name and stored parts in units.</summary>
    internal sealed class RouteCargoAmounts
    {
        internal readonly Dictionary<string, double> Resources =
            new Dictionary<string, double>(StringComparer.Ordinal);
        internal readonly List<InventoryPayloadItem> Parts = new List<InventoryPayloadItem>();

        internal bool IsEmpty => Resources.Count == 0 && Parts.Count == 0;

        /// <summary>These amounts plus <paramref name="more"/> (null = nothing), as a new object.</summary>
        internal RouteCargoAmounts With(Dictionary<string, double> more)
        {
            var sum = new RouteCargoAmounts();
            sum.Parts.AddRange(Parts);
            foreach (KeyValuePair<string, double> kv in Resources)
                sum.Resources[kv.Key] = kv.Value;
            if (more != null)
                foreach (KeyValuePair<string, double> kv in more)
                    sum.Resources[kv.Key] = (sum.Resources.TryGetValue(kv.Key, out double had) ? had : 0.0) + kv.Value;
            return sum;
        }
    }

    /// <summary>
    /// The room the stops of a run have now, read once: per cargo line and stop, infinite when
    /// the stop's vessel could not be read (the endpoint checks own that case). Stops, and the
    /// origin, that are one vessel share its tanks.
    /// </summary>
    internal sealed class RouteRunRoom
    {
        private readonly double[][] room;
        private readonly int[] vesselOfStop;
        private readonly int originVessel;
        // The stored-part lines whose type already fills its number of spaces at a stop; null when none does.
        private HashSet<KeyValuePair<int, int>> atNumber;

        /// <param name="room">Per line (<see cref="RouteRunCargo.Lines"/> order) and stop.
        /// Earlier stops on the same vessel are not taken off a resource's room here
        /// (<see cref="RouteRunCargo.Forecast"/> does), but they are off a stored part's.</param>
        /// <param name="vesselOfStop">Per stop a number that names its vessel, 0 when unknown.</param>
        /// <param name="originVessel">The origin's number, 0 when it is no vessel or unknown.</param>
        internal RouteRunRoom(double[][] room, int[] vesselOfStop, int originVessel)
        {
            this.room = room;
            this.vesselOfStop = vesselOfStop;
            this.originVessel = originVessel;
            for (int i = 0; i < vesselOfStop.Length; i++)
            {
                if (vesselOfStop[i] == 0)
                    continue;
                HasSharedVessels |= vesselOfStop[i] == originVessel;
                for (int k = 0; k < i; k++)
                    HasSharedVessels |= vesselOfStop[i] == vesselOfStop[k];
            }
        }

        /// <summary>
        /// Reads the room of the stops from <paramref name="fromStop"/> on.
        /// <paramref name="probeForStop"/> returns the SAME probe for stops on one vessel and
        /// null for a stop that cannot be read; <paramref name="originProbe"/> is the origin's,
        /// the same instance again when a stop is the origin. Stored parts are placed with the
        /// delivery's own planner, so the forecast and the delivery agree on what fits.
        /// </summary>
        internal static RouteRunRoom Read(
            Route route, RouteRunCargo cargo, int fromStop,
            Func<int, IDeliveryCapacityProbe> probeForStop, IDeliveryCapacityProbe originProbe = null)
        {
            var room = new double[cargo.Lines.Count][];
            for (int l = 0; l < room.Length; l++)
            {
                room[l] = new double[cargo.StopCount];
                for (int k = 0; k < cargo.StopCount; k++)
                    room[l][k] = double.PositiveInfinity;
            }
            var vesselOfStop = new int[cargo.StopCount];
            var probes = new List<IDeliveryCapacityProbe>();
            HashSet<KeyValuePair<int, int>> atNumber = null;
            for (int k = fromStop; k < cargo.StopCount; k++)
            {
                IDeliveryCapacityProbe probe = cargo.MovesCargoAt(k) ? probeForStop?.Invoke(k) : null;
                if (probe == null)
                    continue;
                vesselOfStop[k] = NumberOf(probes, probe);
                Dictionary<string, double> parts = null;
                DeliveryPlan plan = default(DeliveryPlan);
                for (int l = 0; l < room.Length; l++)
                {
                    RouteRunCargo.CargoLine line = cargo.Lines[l];
                    if (!(line.Delivery[k] > 0.0))
                        continue;
                    if (!line.IsPart)
                    {
                        room[l][k] = Math.Max(0.0, probe.ProbeResourceFreeCapacity(line.Key));
                        continue;
                    }
                    if (parts == null)
                    {
                        plan = RouteDeliveryPlanner.PrepareDelivery(route, k, probe);
                        parts = RouteDeliveryPlanner.PlacedParts(plan);
                    }
                    parts.TryGetValue(line.Key, out room[l][k]);
                    if (RouteDeliveryPlanner.IsAtItsNumber(plan, line.Key))
                        (atNumber ?? (atNumber = new HashSet<KeyValuePair<int, int>>()))
                            .Add(new KeyValuePair<int, int>(l, k));
                }
            }
            return new RouteRunRoom(room, vesselOfStop, originProbe != null ? NumberOf(probes, originProbe) : 0)
            {
                atNumber = atNumber,
            };
        }

        private static int NumberOf(List<IDeliveryCapacityProbe> probes, IDeliveryCapacityProbe probe)
        {
            int index = probes.IndexOf(probe);
            if (index < 0)
            {
                index = probes.Count;
                probes.Add(probe);
            }
            return index + 1;
        }

        internal bool HasSharedVessels { get; }

        internal double RoomFor(int line, int stop) => room[line][stop];

        /// <summary>True when the stop takes none of this stored part because its type already fills
        /// the player's number of inventory spaces there.</summary>
        internal bool AtItsNumber(int line, int stop) =>
            atNumber != null && atNumber.Contains(new KeyValuePair<int, int>(line, stop));

        internal bool SameVessel(int a, int b) => vesselOfStop[a] != 0 && vesselOfStop[a] == vesselOfStop[b];

        internal bool OriginIs(int stop) => originVessel != 0 && vesselOfStop[stop] == originVessel;
    }

    /// <summary>
    /// What the stops from <see cref="FromStop"/> on would take and give, per cargo line
    /// (<see cref="RouteRunCargo.Lines"/> order) and stop.
    /// </summary>
    internal sealed class RouteRunForecast
    {
        internal readonly RouteRunCargo Cargo;
        internal readonly int FromStop;
        internal readonly double[][] PickedUp;
        internal readonly double[][] Paid;
        internal readonly double[][] Delivered;
        /// <summary>The room the forecast was made with; null when none was read.</summary>
        internal RouteRunRoom Room;

        internal RouteRunForecast(RouteRunCargo cargo, int fromStop)
        {
            Cargo = cargo;
            FromStop = fromStop;
            PickedUp = NewTable(cargo);
            Paid = NewTable(cargo);
            Delivered = NewTable(cargo);
        }

        /// <summary>True when some stop receives something.</summary>
        internal bool AnythingLands
        {
            get
            {
                foreach (double[] stops in Delivered)
                    if (RouteRunCargo.Sum(stops, 0, stops.Length) > 0.0)
                        return true;
                return false;
            }
        }

        /// <summary>What <paramref name="stop"/> receives.</summary>
        internal RouteCargoAmounts DeliveredAt(int stop) =>
            Cargo.Amounts((line, l) => Delivered[l][stop]);

        /// <summary>What the source at <paramref name="stop"/> gives.</summary>
        internal RouteCargoAmounts PickupAt(int stop) =>
            Cargo.Amounts((line, l) => PickedUp[l][stop]);

        /// <summary>What the origin still pays from <paramref name="fromStop"/> on.</summary>
        internal RouteCargoAmounts OriginFrom(int fromStop) =>
            Cargo.Amounts((line, l) => RouteRunCargo.Sum(Paid[l], fromStop, Cargo.StopCount));

        private static double[][] NewTable(RouteRunCargo cargo)
        {
            var table = new double[cargo.Lines.Count][];
            for (int i = 0; i < table.Length; i++)
                table[i] = new double[cargo.StopCount];
            return table;
        }
    }
}
