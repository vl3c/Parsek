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
    /// that makes the change writes it again: run this class with <c>PARSEK_SIMULATOR_GAME_WRITE=1</c>, then build.py there.
    /// </summary>
    [Collection("Sequential")]
    public class SimulatorGameTests : IDisposable
    {
        private const int Parts = 70;
        private static string GameFile => Path.Combine(Path.GetDirectoryName(SimulatorExamplesTests.SourceFile), "game.json");
        private static bool Writes => Environment.GetEnvironmentVariable("PARSEK_SIMULATOR_GAME_WRITE") == "1";

        public void Dispose() => LoopFlight.ResetProduct();

        public static IEnumerable<object[]> EveryPart() => Enumerable.Range(0, Parts).Select(k => new object[] { k });

        private static IEnumerable<(SimulatorGame.Example Example, bool Route)> Of(int part)
            => SimulatorGame.Examples().SelectMany(e => new[] { (e, false), (e, true) }).Where((_, k) => k % Parts == part);

        // A line for each example and way of replaying it, so that a change of one shows as one.
        private static readonly Regex Line = new Regex("^\"(?<key>[^\"]+)\":(?<json>.*?),?\r?$", RegexOptions.Multiline);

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
            Assert.True(stale.Count == 0, "run this class with PARSEK_SIMULATOR_GAME_WRITE=1, then tools/route-simulator/build.py:\n" + string.Join("\n", stale));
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
        [InlineData("mun-station-minmus-station", true, 2395441.75, 3352874.99, 3543528.94)] // FFL-57
        [InlineData("mun-two-stations-tug", true, 182041.54)] // FFL-61
        [InlineData("kerbin-station-mun-station", true, 133698.46, 160396.8, 164799.3, 191866.7)] // FFL-63
        [InlineData("mun-station-kerbin-station", true, 241003.90, 274874.6, 379471.5, 413632.3)] // FFL-64
        [InlineData("kerbin-ground-station-mun-station", true, 225580.07, 265081.4, 266635.1, 306483.9)] // FFL-65
        [InlineData("kerbin-ground-minmus-station-base", false, 1162340.24, 2241798.14)] // FFL-67
        [InlineData("minmus-base-kerbin-station-and-back", false, 1146989.97, 2237062.07)] // FFL-68
        public void TheLaunches_AreThoseOfTheLanesFlownInKsp(string flight, bool route, params double[] flown)
        {
            List<(double Starts, double Delivers)> game = SimulatorGame.Times(flight, route, 4);
            Assert.All(flown, ut => Assert.True(game.Any(t => Math.Abs(t.Starts - ut) < 5.0 || Math.Abs(t.Delivers - ut) < 5.0),
                ut + " not in " + string.Join(", ", game.Select(t => t.Starts.ToString("F1") + " to " + t.Delivers.ToString("F1")))));
        }

        private static readonly Regex Number = new Regex(@"-?\d+(\.\d+)?");

        // The words the same, and the numbers but for the rounding of another machine. The game's text has the first launches only,
        // and the parts that they alone have need not be there.
        private static bool Same(string page, string game)
        {
            string[] a = Head(page), b = Head(game);
            for (int k = 0; k < a.Length; k++)
            {
                string all = Number.Replace(a[k], "#"), first = Number.Replace(b[k], "#");
                if (k == a.Length - 1 ? !all.StartsWith(first.TrimEnd('}', ']'), StringComparison.Ordinal) : all != first)
                    return false;
                double[] x = Values(a[k]), y = Values(b[k]);
                if (y.Where((v, n) => Math.Abs(v - x[n]) > 5.0 + 1e-6 * Math.Abs(v)).Any())
                    return false;
            }
            return true;
        }

        // What stands before the list of parts, and what stands after it.
        private static string[] Head(string s) => Regex.Split(s, "\"parts\":\\[\\[.*?\\]\\],");

        private static double[] Values(string s)
            => Number.Matches(s).Cast<Match>().Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
    }
}
