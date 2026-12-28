using System;
using System.Collections.Generic;

namespace Parsek.Logistics
{
    /// <summary>
    /// Pure dispatch-time DESTINATION gate: a run flies when at least one of its stops has
    /// room for some of its recorded cargo, and is held as "destination full" only when nothing
    /// fits anywhere (owner ruling 2026-12-23: a run fills a station until it is full; each stop
    /// is checked again when the ship arrives, and the origin pays only for what a stop takes,
    /// see <see cref="RouteRunCargo"/>).
    ///
    /// <para><b>Fails open on an unresolvable destination:</b> a null probe for a stop means the
    /// caller could not resolve the stop's live vessel; the eligibility chain's earlier endpoint
    /// check owns that failure, so the stop reads as having room. No KSP statics, no logging,
    /// no mutation: callers own side effects.</para>
    /// </summary>
    internal static class RouteDestinationCapacityCheck
    {
        /// <summary>
        /// Token prefix for an inventory (stored-part) capacity shortfall, the
        /// sibling of the bare resource-name token. Consumed by
        /// <c>LogisticsHoldPresentation</c>.
        /// </summary>
        internal const string StoredPartTokenPrefix = "stored-part:";

        /// <summary>Token prefix of a cargo item the station still has room for, all of which ships
        /// already on the way will fill.</summary>
        internal const string OnTheWayTokenPrefix = "on-the-way:";

        /// <summary>Token prefix of a stored part whose type already fills the player's number of
        /// inventory spaces at the station (<see cref="RouteCargoSettings"/>).</summary>
        internal const string AtNumberTokenPrefix = "part-number:";

        /// <summary>The token of a route whose player leaves out everything it recorded delivering.</summary>
        internal const string AllLeftOutToken = "cargo-left-out";

        /// <summary>True for a token that names the player's cargo settings, not a full station.</summary>
        internal static bool IsPlayerSetting(string token) =>
            token == AllLeftOutToken
            || token?.StartsWith(AtNumberTokenPrefix, StringComparison.Ordinal) == true;

        /// <summary>
        /// The token of a launch held only for cargo under way: names the first cargo item that
        /// <paramref name="open"/>, the forecast without that cargo, still finds room for.
        /// </summary>
        internal static string OnTheWayToken(RouteRunForecast open)
        {
            IReadOnlyList<RouteRunCargo.CargoLine> lines = open.Cargo.Lines;
            for (int stop = 0; stop < open.Cargo.StopCount; stop++)
                for (int l = 0; l < lines.Count; l++)
                    if (open.Delivered[l][stop] > 0.0)
                        return OnTheWayTokenPrefix + TokenOf(lines[l]);
            return OnTheWayTokenPrefix;
        }

        private static string TokenOf(RouteRunCargo.CargoLine line, bool atItsNumber = false)
        {
            return line.IsPart
                ? (atItsNumber ? AtNumberTokenPrefix : StoredPartTokenPrefix)
                    + (string.IsNullOrEmpty(line.Part.PartName) ? "<unknown>" : line.Part.PartName)
                : line.Key;
        }

        /// <summary>
        /// <see cref="HasRoom(RouteRunForecast, out string, out int)"/> for a run of
        /// <paramref name="route"/> that starts now. The caller returns the SAME probe instance
        /// for stops on one vessel, so two deliveries to one station share its tanks.
        /// </summary>
        internal static bool HasRoom(
            Route route,
            Func<int, IDeliveryCapacityProbe> probeForStop,
            out string fullToken,
            out int fullStopIndex)
        {
            RouteRunCargo cargo = RouteRunCargo.NewRun(route);
            return HasRoom(
                cargo.Forecast(0, RouteRunRoom.Read(route, cargo, 0, probeForStop)),
                out fullToken, out fullStopIndex);
        }

        /// <summary>
        /// True when some stop of <paramref name="forecast"/> takes some of the run's cargo, or
        /// the route delivers nothing. Otherwise <paramref name="fullStopIndex"/> is the first
        /// stop the player still sends cargo to and <paramref name="fullToken"/> names its first
        /// cargo item that is not left out: the bare resource name,
        /// <c>stored-part:&lt;partName&gt;</c>, or <c>part-number:&lt;partName&gt;</c> for a part that
        /// fills its number of spaces. The items are in a fixed order (resources by name, then parts
        /// by identity hash), so the name is stable across ticks. With everything left out the token
        /// is <see cref="AllLeftOutToken"/> and the stop the first that recorded a delivery.
        /// </summary>
        internal static bool HasRoom(RouteRunForecast forecast, out string fullToken, out int fullStopIndex)
        {
            fullToken = string.Empty;
            fullStopIndex = -1;
            if (forecast == null || forecast.AnythingLands)
                return true;

            IReadOnlyList<RouteRunCargo.CargoLine> lines = forecast.Cargo.Lines;
            for (int stop = 0; stop < forecast.Cargo.StopCount; stop++)
            {
                for (int l = 0; l < lines.Count; l++)
                {
                    if (!(lines[l].Delivery[stop] > 0.0))
                        continue;
                    if (fullStopIndex < 0)
                        fullStopIndex = stop;
                    if (lines[l].LeftOut[stop])
                        continue;
                    fullStopIndex = stop;
                    fullToken = TokenOf(lines[l], forecast.Room?.AtItsNumber(l, stop) == true);
                    return false;
                }
            }
            if (fullStopIndex < 0)
                return true; // a pickup-only route has nothing to deliver
            fullToken = AllLeftOutToken;
            return false;
        }
    }
}
