using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The tab "All trips" of the supply route simulator shows what the game does with every trip between two places of the stock
    /// planets: <c>tools/route-simulator/src/trips.json</c>, written here from the game's own code. The test plays one trip in
    /// <see cref="Parts"/> again. A PR that changes timing writes all of them: run this class with
    /// <c>PARSEK_SIMULATOR_TRIPS_WRITE=1/1</c>, or four times at once with <c>1/4</c> to <c>4/4</c> (about ten minutes), then build.py there.
    /// </summary>
    [Collection("Sequential")]
    public class SimulatorTripsTests : IDisposable
    {
        private const int Parts = 29;
        private static readonly Regex Way = new Regex(",\"way\":.*(?=\\}$)");
        private static string TripsFile => Path.Combine(Path.GetDirectoryName(SimulatorExamplesTests.SourceFile), "trips.json");

        public void Dispose() => LoopFlight.ResetProduct();

        public static IEnumerable<object[]> EveryPart() => Enumerable.Range(0, Parts).Select(k => new object[] { k });

        private static SortedDictionary<string, string> Read()
        {
            var lines = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (File.Exists(TripsFile))
                foreach (Match m in SimulatorGameTests.Line.Matches(File.ReadAllText(TripsFile)))
                    lines[m.Groups["key"].Value] = m.Groups["json"].Value;
            return lines;
        }

        private static Dictionary<string, string> PlaceLines() => SimulatorGame.Places().ToDictionary(p => p.Name, p => p.Json);

        private static IEnumerable<string> Keys()
            => SimulatorGame.Trips().SelectMany(e => new[] { e.Key(false), e.Key(true) }).Concat(PlaceLines().Keys);

        // Several of these may write at once, each its own trips.
        private static void Write(Dictionary<string, string> told)
        {
            string gate = TripsFile + ".lock";
            for (int k = 0; ; k++)
                try
                {
                    using (new FileStream(gate, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                    {
                        SortedDictionary<string, string> page = Read();
                        foreach (KeyValuePair<string, string> l in told.Concat(PlaceLines()))
                            page[l.Key] = l.Value;
                        var keys = new HashSet<string>(Keys());
                        File.WriteAllText(TripsFile, "{\n" + string.Join(",\n", page.Where(l => keys.Contains(l.Key)).Select(l => "\"" + l.Key + "\":" + l.Value)) + "\n}\n", new UTF8Encoding(false));
                        return;
                    }
                }
                catch (IOException) when (k < 600)
                {
                    Thread.Sleep(50);
                }
        }

        // catches: a change of when loops or routes launch that the tab does not show.
        [Theory]
        [MemberData(nameof(EveryPart))]
        public void TheTab_ShowsWhatTheGameDoes(int part)
        {
            List<SimulatorGame.Example> all = SimulatorGame.Trips();
            string writes = Environment.GetEnvironmentVariable("PARSEK_SIMULATOR_TRIPS_WRITE");
            if (!string.IsNullOrEmpty(writes))
            {
                int[] share = writes.Split('/').Select(int.Parse).ToArray();
                Write(all.Where((_, k) => k % Parts == part && k / Parts % share[1] == share[0] - 1).SelectMany(e => new[] { (e, false), (e, true) })
                    .ToDictionary(x => x.e.Key(x.Item2), x => SimulatorGame.WriteTrip(x.e, x.Item2, true)));
                return;
            }
            SortedDictionary<string, string> page = Read();
            // Not all from one place, nor all to one: there are 31 places, and the steps share no factor with that.
            SimulatorGame.Example again = all[part * 32 + part % 2];
            foreach (bool route in new[] { false, true })
            {
                string game = SimulatorGame.WriteTrip(again, route, false);
                Assert.True(page.TryGetValue(again.Key(route), out string shown) && SimulatorGameTests.Same(Way.Replace(shown, ""), game),
                    "run this class with PARSEK_SIMULATOR_TRIPS_WRITE=1/1, then tools/route-simulator/build.py:\n" + again.Key(route) + "\n  page " + (shown ?? "nothing") + "\n  game " + game);
            }
        }

        // catches: a trip or a place that is not in the file, one too many, or a place that moved.
        [Fact]
        public void TheFile_HasEveryTripAndPlaceAndNoOther()
        {
            SortedDictionary<string, string> page = Read();
            Assert.Equal(Keys().OrderBy(k => k, StringComparer.Ordinal), page.Keys);
            Assert.All(PlaceLines(), p => Assert.Equal(p.Value, page[p.Key]));
        }
    }
}
