using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The numbered examples of the supply route simulator (tools/route-simulator) against the made-up flights: every stock
    /// example is flown by a flight of <see cref="ForgedFlights"/>, which <see cref="ForgedMatrixTests"/> holds to the rules as a
    /// loop and as a route, or says here why not. The list is read from the source the page is built from, as text. Heights
    /// and places on the ground may differ from the example's; the bodies, their order and what is there may not.
    /// </summary>
    public class SimulatorExamplesTests
    {
        /// <summary>One example: its number, its name on the page and the flights that have its shape, or why none has.</summary>
        private struct Example
        {
            internal string Name, NotFlown;
            internal string[] Flights;
        }

        private static Example Flown(string name, params string[] flights) => new Example { Name = name, Flights = flights };
        private static Example NotFlown(string name, string why) => new Example { Name = name, NotFlown = why, Flights = new string[0] };

        // In the order of the page, without those of another planet system. A new example goes to the end of the list there, and of this one.
        private static readonly Example[] Table =
        {
            Flown("KSC to Kerbin station", "kerbin-ground-station"),
            Flown("KSC to Kerbin base", "kerbin-ground-base"),
            Flown("KSC to Mun station", "kerbin-ground-mun-station"),
            Flown("KSC to Mun base", "kerbin-ground-mun-base"),
            Flown("KSC to Minmus station", "kerbin-ground-minmus-station"),
            Flown("KSC to Minmus base", "kerbin-ground-minmus-base"),
            Flown("KSC to Duna station", "kerbin-ground-duna-station"),
            Flown("KSC to Duna base", "kerbin-ground-duna-base"),
            Flown("KSC to Ike station", "kerbin-ground-ike-station"),
            Flown("Kerbin station to a higher station", "kerbin-two-stations"),
            Flown("Kerbin station to a lower station", "kerbin-two-stations-down"),
            Flown("Kerbin station to KSC", "kerbin-station-landing"),
            Flown("Kerbin station to Mun station", "kerbin-station-mun-station", "kerbin-station-low-mun-station"),
            Flown("Kerbin station to Mun base", "kerbin-station-mun-base"),
            Flown("Kerbin station to Minmus station", "kerbin-station-minmus-station"),
            Flown("Kerbin station to Minmus base", "kerbin-station-minmus-base"),
            Flown("Kerbin station to Duna station", "kerbin-station-duna-station"),
            Flown("Kerbin station to Duna base", "kerbin-station-duna-base"),
            Flown("Mun base to Mun station", "mun-base-mun-station"),
            Flown("Mun station to Mun base", "mun-station-mun-base"),
            Flown("Mun station to Kerbin station", "mun-station-kerbin-station"),
            Flown("Mun station to Minmus station", "mun-station-minmus-station"),
            Flown("Minmus base to Kerbin station", "minmus-base-kerbin-station"),
            Flown("Minmus station to Duna station", "minmus-station-duna-station"),
            Flown("Laythe base to Vall station", "laythe-base-vall-station"),
            Flown("KSC, Kerbin station, higher station", "kerbin-ground-two-stations"),
            Flown("Three Kerbin stations", "kerbin-three-stations"),
            Flown("KSC, Kerbin station, Mun station", "kerbin-ground-station-mun-station"),
            Flown("KSC, Mun station, Mun base", "kerbin-ground-mun-station-base"),
            Flown("KSC, Minmus station, Minmus base", "kerbin-ground-minmus-station-base"),
            Flown("KSC, Kerbin station, Mun station, Mun base", "kerbin-ground-station-mun-station-base"),
            Flown("KSC, Duna station, Duna base", "kerbin-ground-duna-station-base"),
            Flown("KSC, Kerbin station, Duna station, Duna base", "kerbin-ground-station-duna-station-base"),
            Flown("KSC, Kerbin station, Duna station, Ike base", "kerbin-ground-station-duna-station-ike-base"),
            Flown("Mun station to Ike station", "mun-station-ike-station"),
            Flown("KSC to a station round the Sun", "kerbin-ground-sun-station"),
            Flown("KSC, Mun base and back, with a mother ship round the Mun", "kerbin-mun-lander-mother-ship-and-back"),
            Flown("KSC past Tylo to Jool station", "kerbin-past-tylo-jool-station"),
            Flown("KSC past Eve to Duna station", "kerbin-past-eve-duna-station"),
            NotFlown("KSC past Eve, Duna and Ike to Jool station",
                "the forge finds no way past Ike: it looks for the place of one moon beside its planet, not on a pass of both on the way on"),
            NotFlown("KSC past Vall and Laythe to Tylo station",
                "the forge finds no way past Laythe: it looks for the place of one moon at a time, and this way needs two of them at once"),
            Flown("KSC, Jool station, Eeloo station", "kerbin-ground-jool-station-eeloo-station"),
            Flown("KSC to Moho base", "kerbin-ground-moho-base"),
            Flown("Minmus station to Bop station", "minmus-station-bop-station"),
            Flown("KSC to a relay station at 2,863 km, by a low orbit", "kerbin-ground-orbit-synchronous-station"),
            Flown("Minmus base to Kerbin station and back", "minmus-base-kerbin-station-and-back"),
            Flown("KSC to Mun base and back", "kerbin-mun-base-and-back"),
            Flown("KSC to Kerbin station and back", "kerbin-ground-orbit-station-landing"),
            Flown("KSC to Duna base and back", "kerbin-duna-base-and-back"),
            Flown("Kerbin station, Duna station, Ike base, Duna station", "kerbin-duna-station-ike-base-duna-station"),
            Flown("KSC, Laythe station, Vall station, Tylo station", "kerbin-ground-laythe-vall-tylo-stations"),
            Flown("KSC straight to Duna base, without any orbit", "kerbin-duna-direct-base"),
            Flown("KSC straight down to Moho base", "kerbin-moho-direct-base"),
            Flown("Moho base straight to Kerbin station", "moho-base-kerbin-station"),
            Flown("KSC to Ike station, by an orbit round Duna", "kerbin-duna-orbit-ike-station"),
            Flown("KSC to Gilly base", "kerbin-ground-gilly-base"),
            Flown("Minmus station to Mun base", "minmus-station-mun-base"),
            Flown("KSC to Mun station, by a low orbit", "kerbin-ground-orbit-mun-station"),
            Flown("KSC, two Duna stations", "kerbin-two-duna-stations"),
            Flown("KSC, Duna station, Ike station", "kerbin-duna-station-ike-station"),
            Flown("KSC past Ike straight to Duna base", "kerbin-past-ike-duna-base"),
        };

        /// <summary>The stock examples that have a flight: the name on the page, the first flight of it, and the heights of the
        /// page's stations in metres, in order; NaN for the station round the Sun, which has none there.</summary>
        internal static IEnumerable<(string Name, string Flight, double[] Heights)> FlownExamples()
        {
            List<KeyValuePair<string, string>> page = Stock(File.ReadAllText(SourceFile));
            for (int k = 0; k < Table.Length; k++)
                if (Table[k].Flights.Length > 0)
                    yield return (Table[k].Name, Table[k].Flights[0], Height.Matches(page[k].Value).Cast<Match>().Select(HeightOf).ToArray());
        }

        // The heights the short ways to write a station have when they say none.
        private static readonly Dictionary<string, double> UsualKm = new Dictionary<string, double> { ["KS"] = 150, ["MS"] = 20, ["NS"] = 20, ["DS"] = 60 };
        private static readonly Regex Height = new Regex(@"OR\(""\w+"", (?<km>[\d.]+)|\b(?<short>KS|MS|NS|DS)\((?<km>[\d.]*)|(?<sun>DOT)");

        private static double HeightOf(Match m) => m.Groups["sun"].Success ? double.NaN
            : 1e3 * (m.Groups["km"].Value.Length > 0 ? double.Parse(m.Groups["km"].Value, CultureInfo.InvariantCulture) : UsualKm[m.Groups["short"].Value]);

        internal static string SourceFile => Path.Combine(MatrixTests.DocsDev, "..", "..", "tools", "route-simulator", "src", "examples.js");

        // An example is ["name", () => [ its stops ], "the planets it needs", "a note"], on one line or on several; a heading has no stops.
        private static readonly Regex Entry = new Regex(
            @"^    \[\s*""(?<name>(?:[^""\\]|\\.)*)"",\s*\(\)\s*=>\s*(?<stops>\[.*?\])(?:,\s*(?<planets>""\w+""|undefined)(?:,.*?)?)?,?\s*\],\r?$",
            RegexOptions.Multiline | RegexOptions.Singleline);

        /// <summary>The names of the examples of the stock planets and what they stop at, in the order of the page.</summary>
        internal static List<KeyValuePair<string, string>> Stock(string source)
        {
            int start = source.IndexOf("EXR = [", StringComparison.Ordinal);
            Assert.True(start > 0, "the list of examples has moved");
            int end = source.IndexOf("\n  ]", start, StringComparison.Ordinal);
            Assert.True(end > start, "the end of the list of examples is not found");
            string list = source.Substring(start, end - start);
            MatchCollection found = Entry.Matches(list);
            // Every line that opens an entry is an example or a heading: nothing slips through unread.
            int thunks = Regex.Matches(list, @"\(\)\s*=>").Count;
            Assert.True(thunks == found.Count, "read " + found.Count + " of " + thunks + " examples");
            // Those of another planet system stand between them: their numbers are not counted here.
            return found.Cast<Match>().Where(m => !m.Groups["planets"].Value.StartsWith("\"", StringComparison.Ordinal)).Select(m => new KeyValuePair<string, string>(m.Groups["name"].Value, m.Groups["stops"].Value)).ToList();
        }

        // catches: an example added to the simulator, renamed or moved without a flight or a reason here.
        [Fact]
        public void EveryStockExample_HasAFlightOrAReason()
        {
            List<string> page = Stock(File.ReadAllText(SourceFile)).Select(e => e.Key).ToList();
            for (int k = 0; k < Math.Max(page.Count, Table.Length); k++)
                Assert.True(k < page.Count && k < Table.Length && page[k] == Table[k].Name,
                    "stock example " + (k + 1) + " is \"" + (k < page.Count ? page[k] : "gone") + "\" in the simulator and \""
                    + (k < Table.Length ? Table[k].Name : "missing") + "\" in the table");
        }

        // catches: a row that names a flight nobody made, or one that no row of the matrix holds to the rules.
        [Fact]
        public void EveryFlightOfTheTable_IsHeldToTheRulesAsALoopAndAsARoute()
        {
            Assert.All(Table, e => Assert.True(e.Flights.Length > 0 != !string.IsNullOrEmpty(e.NotFlown), e.Name));
            Assert.All(Table.SelectMany(e => e.Flights), flight =>
                Assert.Equal(new[] { MatrixRow.Loop, MatrixRow.Route },
                    ForgedMatrixTests.AllRows.Where(r => r.Name == flight).Select(r => r.Mode).OrderBy(m => m, StringComparer.Ordinal)));
        }

        // catches: a flight that goes to other bodies than its example, in another order, or stands where the example orbits.
        [Fact]
        public void EveryFlight_HasTheStopsOfItsExample()
        {
            List<KeyValuePair<string, string>> page = Stock(File.ReadAllText(SourceFile));
            for (int k = 0; k < Table.Length; k++)
                foreach (string flight in Table[k].Flights)
                    Assert.True(StopsOf(page[k].Value) == StopsOf(WithTheMotherShip(ForgedFlights.Get(flight))),
                        "stock example " + (k + 1) + " " + page[k].Key + " stops at " + StopsOf(page[k].Value) + ", " + flight + " at "
                        + StopsOf(WithTheMotherShip(ForgedFlights.Get(flight))));
        }

        // The page writes the mother ship as a station before and after the lander's stop.
        private static Stop[] WithTheMotherShip(ForgedFlights.Entry flight)
        {
            Stop[] stops = flight.Stops();
            for (int k = flight.LanderStop - 1; flight.LanderStop > 0 && k <= flight.LanderStop + 1; k += 2)
                stops[k] = Stop.Station("mother ship", stops[k].Body, stops[k].Altitude);
            return stops;
        }

        // The short ways to write a stop at the head of the file.
        private static readonly Dictionary<string, string> Short = new Dictionary<string, string>
        {
            ["ksc"] = "Kerbin ground", ["KS"] = "Kerbin orbit", ["MS"] = "Mun orbit", ["MB"] = "Mun ground", ["NS"] = "Minmus orbit",
            ["NB"] = "Minmus ground", ["DS"] = "Duna orbit", ["DB"] = "Duna ground", ["{ b: DOT"] = "Sun orbit",
        };

        private static string StopsOf(string stops) => string.Join(", ", Regex.Matches(stops, @"(?<how>OR|GD)\(""(?<body>\w+)""|(?<short>\b(?:ksc|KS|MS|MB|NS|NB|DS|DB)\(|\{ b: DOT)")
            .Cast<Match>().Select(m => m.Groups["short"].Success ? Short[m.Groups["short"].Value.TrimEnd('(')]
                : m.Groups["body"].Value + (m.Groups["how"].Value == "GD" ? " ground" : " orbit")));

        // Orbits and passes on the way are no stops: the page has them as a mark on a stop.
        private static string StopsOf(Stop[] stops) => string.Join(", ", stops.Where(s =>
                s.Kind == StopKind.Ground || s.Kind == StopKind.Station || s.Kind == StopKind.Base)
            // A stop that is come back to is written with its name alone.
            .Select(s => (s.Body ?? stops.First(x => x.Name == s.Name).Body) + (s.Kind == StopKind.Station ? " orbit" : " ground")));

        // catches: a way to write an example that the reading here would pass over.
        [Fact]
        public void TheReader_SeesEveryWayAnExampleIsWritten()
        {
            const string page = "  EXR = [\n    [\"A heading\"],\n    [\"One\", () => [ksc(), OR(\"Ike\", 20)]],\n    [\n      \"Two, on lines\",\n"
                + "      () => [ksc(), { ...MS(), own: 1 }],\n    ],\n    [\"Three\", () => [KS()], undefined, `A note ${ex(3)}.`],\n"
                + "    [\"With mods\", null, \"opm\"],\n    [\"Four\", () => [KS()], \"opm\"],\n    [\"Five\", () => [KS()]],\n  ],\n";
            Assert.Equal(new[] { "One", "Two, on lines", "Three", "Five" }, Stock(page).Select(e => e.Key));
            Assert.Equal("Kerbin ground, Mun orbit", StopsOf(Stock(page)[1].Value));
            Assert.ThrowsAny<Exception>(() => Stock(page.Replace("\"Four\", () => [KS()], \"opm\"", "Four: () => [KS()]")));
        }
    }
}
