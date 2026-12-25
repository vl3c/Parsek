using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The paths of the trips of the simulator's tab "All trips", read from <c>trips.json</c>, which <see cref="SimulatorTripsTests"/>
    /// holds to the game: no launch may jump at the edge of a body's space, leave with a corner of more than 90 degrees or miss its
    /// dock. What the game gets wrong today is in <c>TripFaultsToday.txt</c>, a line for each trip and way of replaying it, so a new
    /// fault is red, and so is a line whose fault is gone. A PR that writes trips.json again runs this class with
    /// <c>PARSEK_TRIP_FAULTS_WRITE=1</c>: it takes out what is gone and lowers what is smaller. It never adds one; <c>=all</c>
    /// does, for a fault that is known and has a row in the todo file.
    /// </summary>
    public class SimulatorTripFaultsTests
    {
        /// <summary>A step at an edge, in radii of the body's space, a corner on the way out in degrees, and a miss at a dock in metres,
        /// that nobody sees or that the rules allow (docs/dev/route-and-loop-rules.md, "Moho").</summary>
        internal const double JumpSpheres = 0.05, CornerDeg = 90.0, MissMeters = 2500.0;
        // As the rule tables have it: a fault may grow by a quarter before it is a new one.
        private const double MayGrow = 1.25;

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly Regex Way = new Regex(",\"way\":.*(?=\\}$)");
        private static readonly Regex Miss = new Regex(@"\[""(?<kind>edge|dock|undock|landing|liftoff)"",""(?<body>\w+)"",(?<at>[^,\]]+),(?<size>[^,\]]+)(?:,(?<spheres>[^,\]]+))?\]");
        private static string TripsFile => Path.Combine(Path.GetDirectoryName(SimulatorExamplesTests.SourceFile), "trips.json");
        private static string ListFile => Path.Combine(MatrixTests.DocsDev, "..", "..", "Source", "Parsek.Tests", "LoopRules", "TripFaultsToday.txt");

        // The bodies whose space a place is in, from the body itself outward.
        private static List<string> Spaces(string body)
        {
            Dictionary<string, string> parent = LoopWorld.StockTable().ToDictionary(b => b.Name, b => b.Parent);
            var spaces = new List<string>();
            for (string b = body; !string.IsNullOrEmpty(b) && b != "Sun"; b = parent[b])
                spaces.Add(b);
            return spaces;
        }

        /// <summary>The faults of one line of trips.json: what, and the worst of all its launches. <paramref name="to"/>: the body it goes to.</summary>
        internal static SortedDictionary<string, double> Faults(string to, string json)
        {
            var faults = new SortedDictionary<string, double>(StringComparer.Ordinal);
            void Add(string what, double size)
            {
                if (!faults.TryGetValue(what, out double had) || size > had) faults[what] = size;
            }
            List<string> goal = Spaces(to);
            foreach (Match m in Miss.Matches(Way.Replace(json, "")))
            {
                string kind = m.Groups["kind"].Value, body = m.Groups["body"].Value;
                double size = double.Parse(m.Groups["size"].Value, IC);
                if (kind != "edge")
                {
                    if (size > MissMeters) Add(kind + " at " + body + ", km", size / 1e3);
                    continue;
                }
                bool into = goal.Contains(body);
                double jump = double.Parse(m.Groups["spheres"].Value, IC);
                // With a corner above 90 degrees on the way in the icon may jump to where the turned way begins: across that space at most.
                if (jump > JumpSpheres && !(into && size > CornerDeg && jump <= 2.0)) Add("jumps " + (into ? "into " : "out of ") + body + ", radii of its space", jump);
                if (!into && size > CornerDeg) Add("corner out of " + body + ", degrees", size);
            }
            return faults;
        }

        private static SortedDictionary<string, SortedDictionary<string, double>> Game()
        {
            var all = new SortedDictionary<string, SortedDictionary<string, double>>(StringComparer.Ordinal);
            foreach (Match m in SimulatorGameTests.Line.Matches(File.ReadAllText(TripsFile)))
            {
                string key = m.Groups["key"].Value;
                if (!key.Contains(" > "))
                    continue;
                string to = key.Split('>')[1].Trim().Split(' ')[0];
                SortedDictionary<string, double> faults = Faults(to == "KSC" ? "Kerbin" : to, m.Groups["json"].Value);
                if (faults.Count > 0) all[key] = faults;
            }
            return all;
        }

        // "trip | way: what: size; what: size"
        private static SortedDictionary<string, SortedDictionary<string, double>> Known()
        {
            var all = new SortedDictionary<string, SortedDictionary<string, double>>(StringComparer.Ordinal);
            if (File.Exists(ListFile))
                foreach (string line in File.ReadAllLines(ListFile).Where(l => l.Length > 0 && l[0] != '#'))
                {
                    int cut = line.IndexOf(": ", StringComparison.Ordinal);
                    var faults = new SortedDictionary<string, double>(StringComparer.Ordinal);
                    foreach (string f in line.Substring(cut + 2).Split(new[] { "; " }, StringSplitOptions.None))
                    {
                        int size = f.LastIndexOf(": ", StringComparison.Ordinal);
                        faults.Add(f.Substring(0, size), double.Parse(f.Substring(size + 2), IC));
                    }
                    all.Add(line.Substring(0, cut), faults);
                }
            return all;
        }

        private static string Text(double size) => size.ToString("G3", IC).Contains("E") ? size.ToString("F0", IC) : size.ToString("G3", IC);

        /// <summary>What is new or grew, and what is gone, of <paramref name="now"/> against <paramref name="known"/>.</summary>
        internal static (List<string> New, List<string> Gone) Compare(IDictionary<string, double> now, IDictionary<string, double> known)
            => (now.Where(f => !known.TryGetValue(f.Key, out double had) || f.Value > MayGrow * had).Select(f => f.Key + ": " + Text(f.Value)).ToList(),
                known.Where(f => !now.ContainsKey(f.Key)).Select(f => f.Key).ToList());

        // catches: a trip whose path got worse, and a fault of the list that is corrected.
        [Fact]
        public void NoTripJumpsBendsOrMisses_ButForTheFaultsOfTheList()
        {
            SortedDictionary<string, SortedDictionary<string, double>> game = Game(), known = Known();
            var none = new SortedDictionary<string, double>();
            string writes = Environment.GetEnvironmentVariable("PARSEK_TRIP_FAULTS_WRITE");
            if (!string.IsNullOrEmpty(writes))
            {
                var lines = new List<string>();
                foreach (string key in game.Keys)
                {
                    IDictionary<string, double> had = known.TryGetValue(key, out var k) ? k : none;
                    List<string> told = game[key].Where(f => writes == "all" || had.ContainsKey(f.Key))
                        .Select(f => f.Key + ": " + Text(writes == "all" ? f.Value : Math.Min(f.Value, had[f.Key]))).ToList();
                    if (told.Count > 0) lines.Add(key + ": " + string.Join("; ", told));
                }
                string head = string.Concat(File.Exists(ListFile) ? File.ReadAllLines(ListFile).TakeWhile(l => l.StartsWith("#", StringComparison.Ordinal)).Select(l => l + "\n") : new string[0]);
                File.WriteAllText(ListFile, head + string.Join("\n", lines) + "\n", new UTF8Encoding(false));
                known = Known();
            }
            var red = new List<string>();
            foreach (string key in game.Keys.Union(known.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                (List<string> added, List<string> gone) = Compare(game.TryGetValue(key, out var g) ? g : none, known.TryGetValue(key, out var k) ? k : none);
                red.AddRange(added.Select(f => "new or worse: " + key + ": " + f).Concat(gone.Select(f => "gone, take it out: " + key + ": " + f)));
            }
            Assert.True(red.Count == 0, red.Count + " differences from TripFaultsToday.txt (what is gone goes out with PARSEK_TRIP_FAULTS_WRITE=1):\n" + string.Join("\n", red.Take(60)));
        }

        // catches: a reading of the file that finds no fault in a flight that has one, or one where the rules allow it.
        [Theory]
        [InlineData("Pol", "[\"edge\",\"Eve\",100,30,0.04]", "")]
        [InlineData("Pol", "[\"edge\",\"Eve\",100,30,1.5]", "jumps out of Eve, radii of its space=1.5")]
        [InlineData("Pol", "[\"edge\",\"Eve\",100,95,3e-06]", "corner out of Eve, degrees=95")]
        [InlineData("Pol", "[\"edge\",\"Jool\",100,95,1.9]", "")]
        [InlineData("Pol", "[\"edge\",\"Jool\",100,95,260]", "jumps into Jool, radii of its space=260")]
        [InlineData("Pol", "[\"edge\",\"Jool\",100,85,1.9],[\"edge\",\"Pol\",100,85,2.5]", "jumps into Jool, radii of its space=1.9 jumps into Pol, radii of its space=2.5")]
        [InlineData("Pol", "[\"dock\",\"Pol\",100,101000]", "dock at Pol, km=101")]
        [InlineData("Pol", "[\"dock\",\"Pol\",100,2000]", "")]
        [InlineData("Pol", "[\"dock\",\"Pol\",100,3000]],[5,6,[],[[\"dock\",\"Pol\",100,9000]]", "dock at Pol, km=9")]
        public void TheFaultsOfALine_AreThoseTheRulesForbid(string to, string misses, string told)
            => Assert.Equal(told, string.Join(" ", Faults(to, "{\"launches\":[[1,2,[\"a\",0,1],[" + misses + "]]],\"way\":[[\"dock\",\"Pol\",1,99999]]}")
                .Select(f => f.Key + "=" + f.Value.ToString("G6", IC))));

        // catches: a comparison that lets a new fault, a bigger one or a corrected one through.
        [Fact]
        public void TheList_IsHeldBothWays()
        {
            var known = new Dictionary<string, double> { ["a"] = 4.0, ["b"] = 1.0 };
            Assert.Equal((0, 0), Count(Compare(new Dictionary<string, double> { ["a"] = 4.9, ["b"] = 0.2 }, known)));
            Assert.Equal((1, 0), Count(Compare(new Dictionary<string, double> { ["a"] = 5.1, ["b"] = 1.0 }, known)));
            Assert.Equal((1, 1), Count(Compare(new Dictionary<string, double> { ["a"] = 4.0, ["c"] = 1.0 }, known)));
            (int, int) Count((List<string> New, List<string> Gone) c) => (c.New.Count, c.Gone.Count);
        }
    }
}
