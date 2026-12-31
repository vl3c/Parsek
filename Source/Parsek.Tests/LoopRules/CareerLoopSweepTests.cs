using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// <see cref="LoopCheck"/> over every mission of a whole save, each looped alone as the player's click does it. The save is
    /// somebody's own game and no part of the repository: without its folder in <see cref="SaveVar"/> this does nothing.
    /// <code>
    /// PARSEK_LOOP_SWEEP_SAVE  the folder of the save, only read
    /// PARSEK_LOOP_SWEEP_OUT   the folder for part-i-of-n.jsonl and part-i-of-n.txt
    /// PARSEK_LOOP_SWEEP_PART  i/n, i from 0: every n-th mission from the i-th on (default 0/1)
    /// PARSEK_LOOP_SWEEP_ONLY  mission numbers, comma separated (default all)
    /// PARSEK_LOOP_SWEEP_LAUNCHES how many launches of each loop are checked (default 3)
    /// PARSEK_LOOP_SWEEP_TRACE from,to,step[,body[,ship]]: instead of the checks, every ghost of the first launch in that recorded time,
    ///                         with its height over its own body or over the one named
    /// PARSEK_LOOP_SWEEP_PARTINGS 1: every parting with the orbits of both ships goes to partings-(mission).txt, without names
    /// PARSEK_LOOP_SWEEP_LOG   1: the product's own log of the build goes into the text too
    /// PARSEK_LOOP_SWEEP_OLDRULES 1: without the stamp of the timing rules of 1.0.7, to compare
    /// </code>
    /// A folder of fixtures (<c>harness/fixtures/saves</c>) as the save checks the longest flight of each of them instead.
    /// </summary>
    [Collection("Sequential")]
    public class CareerLoopSweepTests : IDisposable
    {
        internal const string SaveVar = "PARSEK_LOOP_SWEEP_SAVE";

        public CareerLoopSweepTests() => LoopFlight.ResetProduct();

        public void Dispose() => LoopFlight.ResetProduct();

        private static string Var(string name) => Environment.GetEnvironmentVariable("PARSEK_LOOP_SWEEP_" + name);

        [Fact]
        public void EveryMissionOfTheSave_IsHeldToTheChecks()
        {
            string save = Environment.GetEnvironmentVariable(SaveVar);
            if (string.IsNullOrEmpty(save))
                return;
            string[] part = (Var("PART") ?? "0/1").Split('/');
            int i = int.Parse(part[0], CultureInfo.InvariantCulture), n = int.Parse(part[1], CultureInfo.InvariantCulture);
            string[] only = Var("ONLY")?.Split(',');
            Directory.CreateDirectory(Var("OUT"));
            string name = Path.Combine(Var("OUT"), "part-" + i + "-of-" + n);
            bool many = !File.Exists(Path.Combine(save, "persistent.sfs"));
            using (var json = new StreamWriter(name + ".jsonl"))
            using (var text = new StreamWriter(name + ".txt") { AutoFlush = true })
            {
                text.WriteLine(LoopCheckReport.Header);
                if (many)
                {
                    List<string> saves = Directory.GetDirectories(save).Select(Path.GetFileName).OrderBy(s => s, StringComparer.Ordinal).ToList();
                    for (int k = i; k < saves.Count; k += n)
                    {
                        if (only != null && !only.Contains(saves[k]))
                            continue;
                        int number = k;
                        LoopFlight.ResetProduct();
                        using (LoopWorld world = LoopWorld.Stock())
                            One(number, json, text, () => LoopFlight.Fixture(world, saves[number]).Loop(SwitchedOn));
                    }
                    return;
                }
                using (LoopWorld world = LoopWorld.Stock())
                {
                    Dictionary<string, Mission> missions = Load(save, world, out double now);
                    List<string> trees = RecordingStore.CommittedTrees.Select(t => t.Id).ToList();
                    for (int k = i; k < trees.Count; k += n)
                    {
                        if (only != null && !only.Contains(k.ToString(CultureInfo.InvariantCulture)))
                            continue;
                        string tree = trees[k];
                        One(k, json, text, () => Looped(world, tree, missions, now));
                    }
                }
            }
        }

        private static void One(int number, TextWriter json, TextWriter text, Func<LoopFlight> looped)
        {
            var took = Stopwatch.StartNew();
            string key = number.ToString(CultureInfo.InvariantCulture);
            try
            {
                if (Var("LOG") == "1")
                {
                    ParsekLog.TestSinkForTesting = l => text.WriteLine("LOG " + l);
                    ParsekLog.SuppressLogging = MissionLoopUnitBuilder.SuppressLogging = false;
                    ParsekLog.VerboseOverrideForTesting = true;
                }
                LoopFlight flight = looped();
                ParsekLog.SuppressLogging = MissionLoopUnitBuilder.SuppressLogging = true;
                if (Var("TRACE") != null)
                {
                    LoopCheck.Trace(flight, Var("TRACE"), text);
                    return;
                }
                LoopCheckReport report;
                using (LoopCheck.PartingsText = Var("PARTINGS") == "1" ? new StreamWriter(Path.Combine(Var("OUT"), "partings-" + key + ".txt")) : null)
                    report = LoopCheck.Run(flight, int.Parse(Var("LAUNCHES") ?? "3", CultureInfo.InvariantCulture));
                LoopCheck.PartingsText = null;
                report.WriteJson(json, number);
                text.WriteLine(report.Row(key) + string.Format(CultureInfo.InvariantCulture, ", {0:F1} s", took.Elapsed.TotalSeconds));
                text.Write(report.Details());
            }
            catch (InvalidOperationException) when (RecordingStore.CommittedTrees.Count == 0)
            {
                // A fixture with no flight in it.
            }
            catch (Exception e) when (!(e is OutOfMemoryException))
            {
                // One mission the checker cannot read must not hide the others; it is no answer either.
                text.WriteLine("{0,-4}CHECKER FAILED {1}", key, e);
                json.WriteLine("{\"kind\":\"failed\",\"mission\":" + key + "}");
            }
        }

        // The save's own clock, stations, names and mission settings. `parts`: the start of the id of a tree whose ships are asked
        // for their parts; of the others only one that undocks has its craft files read.
        internal static Dictionary<string, Mission> Load(string save, LoopWorld world, out double now, string parts = null)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(save);
            foreach (RecordingTree tree in RecordingStore.CommittedTrees.Where(t => t.BranchPoints.Exists(b => b.Type == BranchPointType.Undock)
                || parts != null && t.Id.StartsWith(parts, StringComparison.Ordinal)))
                UndockStationHalfTests.LoadSnapshots(save, tree);
            // As the game does with every save it loads: it cuts the minutes a ship only stands at the end of its recording, and
            // cuts a recording in two where its split rules say. A second half has a new id at every load and no craft file of its
            // own: it gets its ship from the first one here, so the files are read before.
            CommittedListOptimizer.RunOptimizationPass();
            ConfigNode scenario = FixtureCorpus.ScenarioNode(save);
            VesselNameStore.Load(scenario);
            ConfigNode root = FixtureCorpus.LoadTextNode(Path.Combine(save, "persistent.sfs"));
            world.AddStationsFromSave(root);
            ConfigNode flight = (root.GetNode("GAME") ?? root).GetNode("FLIGHTSTATE");
            now = double.Parse(flight.GetValue("UT"), CultureInfo.InvariantCulture);
            var missions = new Dictionary<string, Mission>(StringComparer.Ordinal);
            foreach (ConfigNode node in AllNodes(scenario, "MISSION"))
            {
                Mission m = Mission.Load(node);
                if (m.TreeId.Length > 0 && !missions.ContainsKey(m.TreeId))
                    missions[m.TreeId] = m;
            }
            return missions;
        }

        private static IEnumerable<ConfigNode> AllNodes(ConfigNode under, string name)
            => under.GetNodes().SelectMany(c => c.name == name ? new[] { c } : AllNodes(c, name));

        internal static LoopFlight Looped(LoopWorld world, string tree, Dictionary<string, Mission> missions, double now)
        {
            LoopFlight f = LoopFlight.FromStore(world, "career", tree);
            f.NowUT = now;
            f.Mission = missions.TryGetValue(tree, out Mission own) ? own
                : new Mission("m-" + tree, tree, f.Tree.TreeName) { LoopTimeUnit = LoopTimeUnit.Sec, LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel };
            MissionStore.SetLoopEnabled(f.Mission, true, now, f.Trees);
            SwitchedOn(f.Mission);
            return f.Build();
        }

        private static void SwitchedOn(Mission m) => m.LoopRules107FromUT = Var("OLDRULES") == "1" ? double.NaN : m.LoopAnchorUT;
    }
}
