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
    /// "Today's game" of the supply route simulator shows what the game does with its numbered examples:
    /// <c>tools/route-simulator/src/game.json</c>, written here from the game's own code. A change of timing changes it, so the PR
    /// that makes the change writes it again: run this class with <c>PARSEK_SIMULATOR_GAME_WRITE=1</c>, <see cref="SimulatorTripsTests"/>
    /// as it says, then build.py there.
    /// </summary>
    [Collection("Sequential")]
    public class SimulatorGameTests : IDisposable
    {
        private const int Parts = 140;
        private static string GameFile => Path.Combine(Path.GetDirectoryName(SimulatorExamplesTests.SourceFile), "game.json");
        private static bool Writes => Environment.GetEnvironmentVariable("PARSEK_SIMULATOR_GAME_WRITE") == "1";

        public void Dispose() => LoopFlight.ResetProduct();

        public static IEnumerable<object[]> EveryPart() => Enumerable.Range(0, Parts).Select(k => new object[] { k });

        private static IEnumerable<(SimulatorGame.Example Example, bool Route)> Of(int part)
            => SimulatorGame.Examples().SelectMany(e => new[] { (e, false), (e, true) }).Where((_, k) => k % Parts == part);

        // A line for each example and way of replaying it, so that a change of one shows as one.
        internal static readonly Regex Line = new Regex("^\"(?<key>[^\"]+)\":(?<json>.*?),?\r?$", RegexOptions.Multiline);

        private static SortedDictionary<string, string> Read()
        {
            var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (File.Exists(GameFile))
                foreach (Match m in Line.Matches(File.ReadAllText(GameFile)))
                    lines[m.Groups["key"].Value] = m.Groups["json"].Value;
            return lines;
        }

        // catches: a change of when loops or routes launch, or of what happens in a launch, that the simulator does not show.
        [Theory]
        [MemberData(nameof(EveryPart))]
        public void TheSimulator_ShowsWhatTheGameDoes(int part)
        {
            SortedDictionary<string, string> page = Read();
            var stale = new List<string>();
            foreach ((SimulatorGame.Example e, bool route) in Of(part))
            {
                (string launches, string ways) = SimulatorGame.Write(e, route, Writes ? SimulatorGame.Listed : SimulatorGame.Checked, Writes);
                if (Writes)
                {
                    page[e.Key(route)] = launches;
                    page[e.Key(route) + " | way"] = ways;
                }
                else if (!page.TryGetValue(e.Key(route), out string shown) || !Same(shown, launches))
                    stale.Add(e.Key(route) + "\n  page " + (shown ?? "nothing") + "\n  game " + launches);
            }
            if (Writes)
                File.WriteAllText(GameFile, "{\n" + string.Join(",\n", page.Where(l => Keys().Contains(l.Key)).Select(l => "\"" + l.Key + "\":" + l.Value)) + "\n}\n", new UTF8Encoding(false));
            Assert.True(stale.Count == 0, "run this class with PARSEK_SIMULATOR_GAME_WRITE=1 and " + nameof(SimulatorTripsTests) + " as it says, then tools/route-simulator/build.py:\n" + string.Join("\n", stale));
        }

        // catches: an example that was renamed or taken away and still stands in the file, or one that never came in.
        [Fact]
        public void TheFile_HasEveryExampleAndNoOther()
            => Assert.Equal(Keys().OrderBy(k => k, StringComparer.Ordinal), Read().Keys);

        private static IEnumerable<string> Keys()
            => SimulatorGame.Examples().SelectMany(e => new[] { e.Key(false), e.Key(true) }).SelectMany(k => new[] { k, k + " | way" });

        // catches: launches of the page that the running game does not make. The times are those of lanes that flew green in KSP.
        [Theory]
        [InlineData("mun-low-two-stations", true, 105830.72, 115992.16, 121650.18)] // FFL-2
        [InlineData("kerbin-ground-minmus-base", true, 475261.78, 647101.63, 651175.99, 823015.84)] // FFL-20
        [InlineData("kerbin-ground-duna-base", true, 24872709.84, 31081007.86, 44571767.58, 51271703.54)] // FFL-24
        [InlineData("kerbin-station-duna-station", true, 24754430.56, 44398555.26, 49984866.33)] // FFL-34
        [InlineData("mun-station-minmus-station", true, 488159.37, 678676.85, 809028.94, 1001135.44)] // FFL-57, timed again 2026-12-26
        [InlineData("mun-two-stations-tug", true, 182041.54)] // FFL-61
        [InlineData("kerbin-station-mun-station", true, 131306.1, 157249.8, 164799.3, 191866.7)] // FFL-63, its first launch since 2026-12-26
        [InlineData("mun-station-kerbin-station", true, 206387.02, 240790.7, 241003.90, 274870.6)] // as FFL-64, which goes on later and so leaves on other passes
        [InlineData("kerbin-ground-station-mun-station", true, 141055.02, 182110.0, 221091.2)] // FFL-65
        [InlineData("kerbin-ground-minmus-station-base", false, 1162340.24, 2241798.14)] // FFL-67
        [InlineData("minmus-base-kerbin-station-and-back", false, 1146989.97, 2237062.07)] // FFL-68
        public void TheLaunches_AreThoseOfTheLanesFlownInKsp(string flight, bool route, params double[] flown)
        {
            List<(double Starts, double Delivers)> game = SimulatorGame.Times(flight, route, 4);
            Assert.All(flown, ut => Assert.True(game.Any(t => Math.Abs(t.Starts - ut) < 5.0 || Math.Abs(t.Delivers - ut) < 5.0),
                ut + " not in " + string.Join(", ", game.Select(t => t.Starts.ToString("F1") + " to " + t.Delivers.ToString("F1")))));
        }

        private static readonly Regex Number = new Regex(@"-?\d+(\.\d+)?"), Key = new Regex("\"(from|stops|flown|parts|ships|starts|launches|refused|none)\":");

        // The words the same, and the numbers but for the rounding of another machine: a place to 0.01 degrees or km, a time to 5 s,
        // the number of ships exactly. The game's text has the first launches only, and may lack the parts of the later ones.
        internal static bool Same(string page, string game)
        {
            // How far it jumps is no time: to a third, and what nobody sees does not count.
            double[] was = Sizes(page), now = Sizes(game);
            if (now.Where((v, n) => n >= was.Length || Math.Abs(v - was[n]) > 0.3 * Math.Max(v, was[n]) + 0.02).Any())
                return false;
            string[] a = Key.Split(Jump.Replace(page, "")), b = Key.Split(Jump.Replace(game, ""));
            if (a.Length != b.Length)
                return false;
            string key = "";
            for (int k = 0; k < a.Length; k++)
            {
                string all = Number.Replace(a[k], "#"), first = Number.Replace(b[k], "#");
                if (key == "parts" || key == "launches" || key == "starts" ? !all.StartsWith(first.TrimEnd(',', '}', ']'), StringComparison.Ordinal) : all != first)
                    return false;
                double most = key == "stops" ? 0.01 : key == "ships" ? 0.0 : 5.0;
                double[] x = Values(a[k]), y = Values(b[k]);
                if (key == "starts" && y.Length < Math.Min(x.Length, SimulatorGame.Timed))
                    return false;
                if (y.Where((v, n) => Math.Abs(v - x[n]) > most + (key == "ships" ? 0.0 : 1e-6 * Math.Abs(v))).Any())
                    return false;
                key = k % 2 == 1 ? a[k] : "";
            }
            return true;
        }

        // The last number of a corner at an edge, and of a frame drawn elsewhere.
        private static readonly Regex Jump = new Regex(@"(?<=\[""(?:into|out)"",""\w+"",[^,\]]+,[^,\]]+,|\[""flash"",""\w+"",[^,\]]+,)[^,\]]+(?=\])");

        private static double[] Sizes(string s) => Jump.Matches(s).Cast<Match>().Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();

        private static double[] Values(string s)
            => Number.Matches(s).Cast<Match>().Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();

        // catches: a comparison that lets another flight through.
        [Theory]
        [InlineData("\"ships\":1", "\"ships\":2")]
        [InlineData("[\"b\",0,\"a\",9000", "[\"a\",0,\"a\",9000")]
        [InlineData("\"w on\"", "\"w edge\"")]
        [InlineData("20.5,3600", "20.6,3600")]
        [InlineData("[70000,", "[70020,")]
        [InlineData("99940", "99960")]
        [InlineData(",99940", "")]
        [InlineData("80,1.2", "80,0.01")]
        [InlineData("\"into\"", "\"out\"")]
        public void AnotherFlight_IsNotTheSame(string was, string now)
        {
            const string Shown = "{\"from\":100,\"stops\":[[\"Mun\",0,20.5,3600]],\"flown\":[\"a\",0,500],\"parts\":{\"a\":[\"u\",\"Kerbin\"],\"b\":[\"w on\",\"Mun\"]},"
                + "\"ships\":1,\"starts\":[140,69940,99940],\"launches\":[[200,300,[\"a\",0,300],[]],[70000,9500,[\"b\",0,\"a\",9000,9500],[[\"into\",\"Mun\",9000,80,1.2]]]]}";
            Assert.Contains(was, Shown);
            Assert.True(Same(Shown, Shown.Replace("9500", "9502")));
            Assert.False(Same(Shown, Shown.Replace(was, now)));
        }
    }
}
