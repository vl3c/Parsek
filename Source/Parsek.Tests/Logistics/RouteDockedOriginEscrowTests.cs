using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// ROUTE-DOCKED-ORIGIN-IGNORES-ESCROW: the docked-origin gate nets OTHER routes' cargo
    /// escrow on the origin vessel
    /// (<see cref="RoutePickupSourceGate.OriginCoversNetOfOtherRoutes"/>), the same net the
    /// pickup-source gate applies, so route A whose docked origin is depot D cannot dispatch
    /// on cargo an in-flight multi-stop route B reserved at D for a later window. (Its other
    /// half, that a delivery never writes more than the run has aboard, is
    /// <see cref="RouteRunCargoTests"/>.)
    /// </summary>
    [Collection("Sequential")]
    public class RouteDockedOriginEscrowTests : IDisposable
    {
        private const string LF = "LiquidFuel";
        private const string Ox = "Oxidizer";
        private const uint DepotPid = 4242u;

        public RouteDockedOriginEscrowTests()
        {
            ParsekLog.ResetTestOverrides();
            RouteStore.ResetForTesting();
        }

        public void Dispose()
        {
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static Dictionary<string, double> M(params (string Name, double Amount)[] entries)
        {
            var d = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var e in entries) d[e.Name] = e.Amount;
            return d;
        }

        private static Func<string, double> Stored(Dictionary<string, double> stored)
            => name => stored.TryGetValue(name, out double v) ? v : 0.0;

        private static Func<string, double> OthersReservedOnDepot(string routeId)
            => name => RouteStore.OtherRoutesReservedFor(routeId, DepotPid, name);

        // catches: the defect itself. Depot D holds 100 LF, route B reserved 60 at D
        // for a later pickup window, docked-origin route A needs 50. The raw gate (the
        // pre-fix call) passes A on cargo B already claimed; the netted gate holds A,
        // names the resource, and classifies the short as escrow-caused.
        [Fact]
        public void OriginGate_OtherRouteReservedAtOrigin_HoldsWithEscrowCause()
        {
            RouteStore.ReserveCargo("route-B", DepotPid, LF, 60.0);
            var stored = M((LF, 100.0));
            var cost = M((LF, 50.0));

            Assert.True(RouteOriginCargoCheck.HasRequired(cost, Stored(stored), out _, out _));

            bool covered = RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                cost, Stored(stored), OthersReservedOnDepot("route-A"),
                out string lacking, out double shortfall,
                out bool escrowCaused, out double raw, out double netted);

            Assert.False(covered);
            Assert.Equal(LF, lacking);
            Assert.Equal(10.0, shortfall, 9);
            Assert.True(escrowCaused);
            Assert.Equal(100.0, raw, 9);
            Assert.Equal(40.0, netted, 9);
        }

        // catches: a net that subtracts the route's OWN reservation (it owns what it
        // reserved, the pickup gate's contract).
        [Fact]
        public void OriginGate_OwnReservation_IsNotNetted()
        {
            RouteStore.ReserveCargo("route-A", DepotPid, LF, 60.0);

            Assert.True(RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                M((LF, 50.0)), Stored(M((LF, 100.0))), OthersReservedOnDepot("route-A"),
                out _, out _, out bool escrowCaused, out _, out _));
            Assert.False(escrowCaused);
        }

        // catches: an escrow cause claimed for a depot that is short even with no
        // competitor (the hold must say "out of", not "reserved by").
        [Fact]
        public void OriginGate_PhysicallyShort_ClassifiesPhysical()
        {
            RouteStore.ReserveCargo("route-B", DepotPid, LF, 10.0);

            bool covered = RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                M((LF, 50.0)), Stored(M((LF, 30.0))), OthersReservedOnDepot("route-A"),
                out string lacking, out double shortfall,
                out bool escrowCaused, out double raw, out double netted);

            Assert.False(covered);
            Assert.Equal(LF, lacking);
            Assert.Equal(30.0, shortfall, 9);
            Assert.False(escrowCaused);
            Assert.Equal(30.0, raw, 9);
            Assert.Equal(20.0, netted, 9);
        }

        // catches: a reservation on ANOTHER vessel or another resource leaking into
        // the origin gate; with nothing reserved on the origin the netted gate is the
        // raw gate.
        [Fact]
        public void OriginGate_ReservationElsewhere_DoesNotHold()
        {
            RouteStore.ReserveCargo("route-B", DepotPid + 1u, LF, 1000.0);
            RouteStore.ReserveCargo("route-B", DepotPid, Ox, 1000.0);

            Assert.True(RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                M((LF, 50.0)), Stored(M((LF, 50.0))), OthersReservedOnDepot("route-A"),
                out string lacking, out _, out _, out _, out _));
            Assert.Equal(string.Empty, lacking);
        }

        // catches: the netted gate losing the all-or-nothing first-short naming
        // (ordinal order) of the raw gate.
        [Fact]
        public void OriginGate_TwoResources_NamesFirstShortInOrdinalOrder()
        {
            RouteStore.ReserveCargo("route-B", DepotPid, LF, 95.0);
            RouteStore.ReserveCargo("route-B", DepotPid, Ox, 95.0);

            bool covered = RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                M((Ox, 10.0), (LF, 10.0)), Stored(M((LF, 100.0), (Ox, 100.0))),
                OthersReservedOnDepot("route-A"),
                out string lacking, out double shortfall, out bool escrowCaused, out _, out _);

            Assert.False(covered);
            Assert.Equal(LF, lacking);
            Assert.Equal(5.0, shortfall, 9);
            Assert.True(escrowCaused);
        }

        // catches: a null reservation reader failing closed instead of netting nothing,
        // and a null stored reader passing.
        [Fact]
        public void OriginGate_NullReaders()
        {
            Assert.True(RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                M((LF, 5.0)), Stored(M((LF, 5.0))), null,
                out _, out _, out _, out _, out _));
            Assert.False(RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(
                M((LF, 5.0)), null, OthersReservedOnDepot("route-A"),
                out string lacking, out _, out bool escrowCaused, out _, out _));
            Assert.Equal("null-stored-reader", lacking);
            Assert.False(escrowCaused);
        }

        // catches: the live gate reverting to the raw origin probe (the pre-fix shape).
        // The live gate needs FlightGlobals, so this pins its wiring by source:
        // OriginProvenanceHasCargo calls the netted helper with the escrow reader.
        [Fact]
        public void LiveOriginGate_CallsTheNettedHelperWithTheEscrowReader()
        {
            string body = MethodBody(
                ReadSource("Source/Parsek/Logistics/LiveRouteRuntimeEnvironment.cs"),
                "private bool OriginProvenanceHasCargo(");
            Assert.Contains("RoutePickupSourceGate.OriginCoversNetOfOtherRoutes(", body);
            Assert.Contains("RouteStore.OtherRoutesReservedFor(routeId, originPid, name, runId)", body);
            Assert.DoesNotContain("RouteOriginCargoCheck.HasRequired(", body);
        }

        // ---- source helpers --------------------------------------------------------

        private static string ReadSource(string repoRelative)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, repoRelative)));
            // Line comments read as code to a substring scan; drop them.
            return Regex.Replace(text, @"//[^\n]*", string.Empty);
        }

        private static string MethodBody(string source, string signature)
        {
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "method not found: " + signature);
            int open = source.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(open, i - open + 1);
            }
            return source.Substring(open);
        }
    }
}
