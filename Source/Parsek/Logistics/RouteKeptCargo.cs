using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The cargo a depot keeps for a more important route (owner 2027-01-01, design 6.5 rule 9,
    /// docs/dev/route-and-loop-rules.md "Several routes at one depot"): one full load of each route with a
    /// higher number stays there, and a less important ship takes only what is above it. Pure: what each
    /// route takes and what the depot holds come in as amounts per cargo, a resource by its name and a
    /// stored part by <see cref="RouteOrchestrator.PartEscrowKey"/>.
    /// </summary>
    internal static class RouteKeptCargo
    {
        /// <summary>What a more important route takes at the depot, and when.</summary>
        internal sealed class ImportantLoad
        {
            internal string RouteId;
            internal string RouteName;
            /// <summary>One whole load of its next launch, the propellant it circles with in it.</summary>
            internal Dictionary<string, double> Load;
            /// <summary>The same with the room its stations have now, less what ships on their way bring
            /// there; null = not read, as <see cref="NeedsRoomNow"/> said it was not needed.</summary>
            internal Dictionary<string, double> LoadNow;
            /// <summary>The cargo alone of <see cref="LoadNow"/>: nothing of it = its stations are full of it. The
            /// propellant of <see cref="LoadNow"/> is burned while anything at all is brought.</summary>
            internal Dictionary<string, double> CargoNow;
            /// <summary>The wait for its next launch. NaN = not known, so it counts as soon.</summary>
            internal double WaitFromUT = double.NaN;
            internal double NextLaunchUT = double.NaN;
            /// <summary>Its last ship stayed home because this depot had too little.</summary>
            internal bool WasShort;
            /// <summary>The cargo that was too little then; null = not known, so all of it. A hold names one only.</summary>
            internal string WasShortOf;

            internal bool IsFirstHalf(double ut) => (ut - WaitFromUT) / (NextLaunchUT - WaitFromUT) < 0.5;

            /// <summary>Whether the depot may be used whole for <paramref name="cargo"/>: in the first half of the
            /// wait, but after a shortage not of the cargo that was short, nor of one that is still
            /// <paramref name="tooLittle"/>.</summary>
            internal bool IsFree(double ut, string cargo, bool tooLittle) => IsFirstHalf(ut)
                && !(WasShort && (tooLittle || WasShortOf == null || WasShortOf == cargo));
        }

        /// <summary>The depot as the asking run finds it, per cargo.</summary>
        internal sealed class DepotCargo
        {
            internal Func<string, double> Stored;
            /// <summary>The size of its tanks; for stored parts what it has plus what still fits.</summary>
            internal Func<string, double> Capacity;
            /// <summary>What ships on their way still take there.</summary>
            internal Func<string, double> Promised;
        }

        /// <summary>Why a run stays home.</summary>
        internal struct KeptHold
        {
            internal string Cargo;
            /// <summary>The route the largest part of it is kept for.</summary>
            internal ImportantLoad For;
            internal double Wants;
            internal double Free;
            internal double Kept;
            internal double Shortfall => Wants - Free;
        }

        /// <summary>Whether <see cref="ImportantLoad.LoadNow"/> decides anything for this claim at <paramref name="ut"/>.</summary>
        internal static bool NeedsRoomNow(ImportantLoad claim, double ut, Func<string, double> capacity) =>
            claim.IsFirstHalf(ut) || !Fits(claim.Load, capacity);

        /// <summary>
        /// Whether the depot keeps something from a run that wants <paramref name="wants"/> there. Each
        /// cargo counts on its own, resources before parts, in name order.
        /// </summary>
        /// <param name="takes">What a whole load of the asking route takes there.</param>
        /// <param name="brings">What a whole run of it brings there. Nothing is kept of a cargo it brings
        /// more of than it takes: it is the route that fills the depot.</param>
        internal static bool TryFindHold(
            double ut, Dictionary<string, double> wants, Dictionary<string, double> takes,
            Dictionary<string, double> brings, IReadOnlyList<ImportantLoad> above, DepotCargo depot, out KeptHold hold)
        {
            hold = default(KeptHold);
            if (wants == null || wants.Count == 0 || above == null || above.Count == 0)
                return false;
            var whole = new Dictionary<string, double>[above.Count];
            for (int i = 0; i < above.Count; i++)
                whole[i] = WholeLoad(above[i], depot.Capacity);

            var cargoes = new List<string>(wants.Keys);
            cargoes.Sort((a, b) => RouteOrchestrator.IsPartEscrowKey(a) != RouteOrchestrator.IsPartEscrowKey(b)
                ? (RouteOrchestrator.IsPartEscrowKey(a) ? 1 : -1) : string.CompareOrdinal(a, b));
            foreach (string cargo in cargoes)
            {
                double want = wants[cargo];
                if (!(want > RouteRunCargo.Epsilon) || Amount(brings, cargo) > Amount(takes, cargo))
                    continue;
                double all = 0.0;
                for (int i = 0; i < above.Count; i++)
                    all += Amount(whole[i], cargo);
                if (!(all > RouteRunCargo.Epsilon))
                    continue;

                double promised = depot.Promised(cargo);
                double there = depot.Stored(cargo) - promised;
                bool tight = promised + all + want > depot.Capacity(cargo) + RouteRunCargo.Epsilon;
                double kept = 0.0;
                double most = 0.0;
                ImportantLoad keeper = null;
                for (int i = 0; i < above.Count; i++)
                {
                    double load = Amount(whole[i], cargo);
                    if (load > RouteRunCargo.Epsilon && above[i].IsFree(ut, cargo, there < load - RouteRunCargo.Epsilon))
                        load = tight ? 0.0 : Amount(above[i].CargoNow, cargo) > RouteRunCargo.Epsilon ? load
                            : Math.Min(load, Amount(above[i].LoadNow, cargo));
                    if (!(load > RouteRunCargo.Epsilon))
                        continue;
                    kept += load;
                    if (load > most)
                    {
                        most = load;
                        keeper = above[i];
                    }
                }
                double free = Math.Max(0.0, there - kept);
                if (keeper == null || free >= want - RouteRunCargo.Epsilon)
                    continue;
                hold = new KeptHold { Cargo = cargo, For = keeper, Wants = want, Free = free, Kept = kept };
                return true;
            }
            return false;
        }

        // Its whole load; what its stations have room for now when the tanks cannot hold that; nothing when
        // they cannot hold that either. A load goes as a whole, so one cargo that does not fit frees the rest.
        private static Dictionary<string, double> WholeLoad(ImportantLoad claim, Func<string, double> capacity)
        {
            if (Fits(claim.Load, capacity))
                return claim.Load;
            return Fits(claim.LoadNow, capacity) ? claim.LoadNow : null;
        }

        private static bool Fits(Dictionary<string, double> load, Func<string, double> capacity)
        {
            if (load == null)
                return false;
            foreach (KeyValuePair<string, double> kv in load)
                if (kv.Value > capacity(kv.Key) + RouteRunCargo.Epsilon)
                    return false;
            return true;
        }

        private static double Amount(Dictionary<string, double> amounts, string cargo) =>
            amounts != null && amounts.TryGetValue(cargo, out double amount) ? amount : 0.0;

        // ------------------------------------------------------------------
        // The hold's token
        // ------------------------------------------------------------------

        internal const string TokenPrefix = "source-kept:";
        private const string PartMarker = "inventory:";

        /// <summary>
        /// The <c>OriginLacksCargo</c> detail of a kept load,
        /// <c>source-kept:&lt;pid&gt;:&lt;depot&gt;:&lt;resource&gt;:&lt;route&gt;</c>, a stored part as
        /// <c>inventory:&lt;part&gt;</c>. It carries no amount: Route History writes a row for each new token.
        /// </summary>
        internal static string BuildToken(uint depotPid, string depotName, string resourceOrPart, bool isPart, string routeName) =>
            TokenPrefix + depotPid.ToString(CultureInfo.InvariantCulture) + ":" + Plain(depotName) + ":"
                + (isPart ? PartMarker : string.Empty) + Plain(resourceOrPart) + ":" + Plain(routeName);

        private static string Plain(string name) =>
            string.IsNullOrEmpty(name) ? "<unnamed>" : name.Replace(':', '_');

        internal struct KeptToken
        {
            internal uint DepotPid;
            internal string Depot;
            internal string Cargo;
            internal bool IsPart;
            internal string Route;
        }

        internal static bool IsToken(string token) =>
            token != null && token.StartsWith(TokenPrefix, StringComparison.Ordinal);

        internal static bool TryReadToken(string token, out KeptToken told)
        {
            told = default(KeptToken);
            if (!IsToken(token))
                return false;
            string[] parts = token.Substring(TokenPrefix.Length).Split(new[] { ':' }, 3);
            if (parts.Length < 3 || !uint.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out told.DepotPid))
                return false;
            told.Depot = parts[1];
            told.IsPart = parts[2].StartsWith(PartMarker, StringComparison.Ordinal);
            string[] rest = (told.IsPart ? parts[2].Substring(PartMarker.Length) : parts[2]).Split(':');
            if (rest.Length != 2)
                return false;
            told.Cargo = rest[0];
            told.Route = rest[1];
            return true;
        }

        /// <summary>
        /// Whether a hold of a route that lacks cargo is about the depot <paramref name="pid"/>: a token of a
        /// source names its vessel, every other one is about the route's start (<paramref name="isStart"/>).
        /// A source that is none of the route's vessels now (<paramref name="isASource"/>) got another id when a
        /// ship docked there, so the token counts for each depot on the way.
        /// </summary>
        internal static bool IsAbout(string token, uint pid, bool isStart, Func<uint, bool> isASource)
        {
            if (string.IsNullOrEmpty(token))
                return isStart;
            if (!token.StartsWith("source", StringComparison.Ordinal) || token.IndexOf(':') < 0)
                return isStart && !token.StartsWith("pickup-source", StringComparison.Ordinal);
            return uint.TryParse(token.Split(':')[1], NumberStyles.None, CultureInfo.InvariantCulture, out uint named)
                && (named == pid || (!isStart && !isASource(named)));
        }

        /// <summary>The one of <paramref name="cargoes"/>, key and name, that a hold names; null when it names none.</summary>
        internal static string CargoNamed(string token, IEnumerable<KeyValuePair<string, string>> cargoes)
        {
            string[] words = (token ?? string.Empty).Split(':');
            // The cargo stands behind the vessel's name, which may be the same word.
            int first = token != null && token.StartsWith("source", StringComparison.Ordinal) ? 3 : 0;
            foreach (KeyValuePair<string, string> cargo in cargoes)
                if (first < words.Length && Array.IndexOf(words, Plain(cargo.Value), first) >= 0)
                    return cargo.Key;
            return null;
        }
    }
}
