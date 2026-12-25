using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// What the game does with a trip between any two places of the stock planets, for the page's tab "All trips"
    /// (<c>tools/route-simulator/src/trips.json</c>).
    /// </summary>
    internal static partial class SimulatorGame
    {
        /// <summary>How many launches of a trip the page has, how many of them with the way they fly, and how many the test plays again.</summary>
        internal const int TripsShown = 5, TripsDrawn = 1, TripsAgain = 2;

        /// <summary>A place a trip starts from or goes to: the ground of a body, at a place, or a station round it at a height in km (the
        /// second one, <see cref="High"/>, is where a trip goes that starts at the first).</summary>
        internal struct Place
        {
            internal string Name, Body;
            internal bool Ground;
            internal double Lat, Lon, Low, High;

            internal string Json => Ground ? "[" + G(Lat, 6) + "," + G(Lon, 6) + "]" : "[" + G(Low, 6) + "," + G(High, 6) + "]";
        }

        // Where the bases of the page's examples stand; one of another body at (5, 40).
        private static readonly Dictionary<string, (double Lat, double Lon)> Bases = new Dictionary<string, (double, double)>
        {
            ["Mun"] = (10, 20), ["Minmus"] = (0, 10), ["Duna"] = (10, 40), ["Ike"] = (0, 0), ["Gilly"] = (0, 30), ["Laythe"] = (5, 60),
        };

        private static readonly Regex Body = new Regex(@"""(?<body>\w+)"": \{""par"": ""\w+"".*?""low"": (?<low>[\d.]+), ""mid"": (?<mid>[\d.]+)(?<gas>, ""gas"")?");

        /// <summary>The ground and a station of every stock planet and moon, at the heights the page gives them.</summary>
        internal static List<Place> Places()
        {
            string all = File.ReadAllText(Path.Combine(Path.GetDirectoryName(SimulatorExamplesTests.SourceFile), "bodies.json"));
            string stock = all.Substring(0, all.IndexOf("\"opm\": {", StringComparison.Ordinal));
            double Km(Group g) => double.Parse(g.Value, CultureInfo.InvariantCulture);
            var places = new List<Place>();
            foreach (Match m in Body.Matches(stock))
            {
                string b = m.Groups["body"].Value;
                bool home = b == "Kerbin";
                (double Lat, double Lon) at = home ? (-0.1, -74.6) : Bases.TryGetValue(b, out (double, double) known) ? known : (5.0, 40.0);
                if (!m.Groups["gas"].Success)
                    places.Add(new Place { Name = home ? "KSC" : b + " base", Body = b, Ground = true, Lat = at.Lat, Lon = at.Lon });
                // 150 km: the Kerbin station of the page's examples.
                places.Add(new Place { Name = b + " station", Body = b, Low = home ? 150.0 : Km(m.Groups["low"]), High = Km(m.Groups["mid"]) });
            }
            return places;
        }

        /// <summary>Every trip from one place to another; from a station to itself is to one in a higher orbit.</summary>
        internal static List<Example> Trips()
        {
            List<Place> places = Places();
            // A base that the ship starts from needs a place. One that it goes to stands where the way in comes down.
            Stop From(Place p) => !p.Ground ? St(p.Body, p.Low) : p.Body == "Kerbin" ? Pad() : Stop.AtBase(p.Body + " Base", p.Body, p.Lat, p.Lon);
            Stop To(Place p, bool higher, bool pad) => !p.Ground ? Stop.Station(p.Body + (higher ? " 2" : ""), p.Body, 1e3 * (higher ? p.High : p.Low))
                : p.Body != "Kerbin" ? Base(p.Body) : pad ? Pad() : Stop.Ground("Kerbin");
            return places.SelectMany(a => places.Where(z => !z.Ground || z.Name != a.Name).Select(z => new Example
            {
                Name = a.Name + " > " + z.Name,
                Stops = () => new[] { From(a), To(z, a.Name == z.Name, true) },
                // Not every way home comes down at the Space Center: then it lands elsewhere on Kerbin.
                Else = z.Name == "KSC" ? () => new[] { From(a), To(z, false, false) } : (Func<Stop[]>)null,
            })).ToList();
        }

        /// <summary>One trip as a loop or as a route, as <see cref="Write(Example, bool, int, bool)"/> has an example, with the ways of the
        /// first launches inside as <c>way</c>; or <c>none</c>, why no test flight of it can be made.</summary>
        internal static string WriteTrip(Example e, bool route, bool all)
        {
            (string launches, string ways) = ("", "[]");
            try
            {
                (launches, ways) = Write(e, route, all ? TripsShown : TripsAgain, all ? Listed : Timed, all ? TripsDrawn : 0);
            }
            catch (InvalidOperationException) when (e.Else != null)
            {
                return WriteTrip(new Example { Name = e.Name, Stops = e.Else }, route, all);
            }
            catch (InvalidOperationException x)
            {
                return "{\"none\":\"" + x.Message.Replace("\"", "'").Trim() + "\"}";
            }
            return ways == "[]" ? launches : launches.Substring(0, launches.Length - 1) + ",\"way\":" + ways + "}";
        }
    }
}
