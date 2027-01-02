using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>The committed fixture saves as the reading of flights sees them, and every rule asked over one of them.</summary>
    internal static class FlightFactsCorpus
    {
        internal static readonly IReadOnlyList<StatWorld> Worlds = StatWorld.AllOf((RaceContentTable)null);

        /// <param name="flights">Looked at in pairs too; null for not.</param>
        private static OwnFacts FactsOf(IReadOnlyList<ShipFacts> ships, IEnumerable<Recording> flights = null)
        {
            return new OwnFacts { Ships = ships, Worlds = FlightFactsBodies.Names, StartWorld = "Kerbin", Meetings = flights == null ? new FlightMeeting[0] : MeetingsOf(new FlightMeetings(), ships, flights) };
        }

        internal static IReadOnlyList<FlightMeeting> MeetingsOf(FlightMeetings memory, IReadOnlyList<ShipFacts> ships, IEnumerable<Recording> flights)
        {
            IEnumerator<IReadOnlyList<FlightMeeting>> steps = memory.Steps(ships, flights, FlightFactsBodies.Of);
            while (steps.MoveNext() && steps.Current == null)
            {
            }
            return steps.Current;
        }

        /// <summary>The committed missions of a save, with their samples and craft.</summary>
        internal static List<RecordingTree> Load(string saveDir)
        {
            var trees = new List<RecordingTree>();
            ConfigNode scenario = FixtureCorpus.ScenarioNode(saveDir);
            foreach (ConfigNode node in scenario?.GetNodes("RECORDING_TREE") ?? new ConfigNode[0])
            {
                if (node.HasValue("isActive") || node.HasValue("isPending"))
                    continue;
                RecordingTree tree;
                try
                {
                    tree = RecordingTree.Load(node);
                }
                // A few fixtures hold a mission that no build reads.
                catch (Exception)
                {
                    continue;
                }
                if (tree?.Recordings == null)
                    continue;
                foreach (Recording rec in tree.Recordings.Values)
                    LoadFiles(Path.Combine(saveDir, "Parsek", "Recordings"), rec);
                trees.Add(tree);
            }
            return trees;
        }

        internal static void LoadFiles(string folder, Recording rec)
        {
            string path = Path.Combine(folder, rec.RecordingId + ".prec"), text = File.Exists(path + ".txt") ? path + ".txt" : path;
            TrajectorySidecarProbe probe;
            if (File.Exists(path) && TrajectorySidecarBinary.HasBinaryMagic(path) && TrajectorySidecarBinary.TryProbe(path, out probe))
                TrajectorySidecarBinary.Read(path, rec, probe);
            else if (File.Exists(text))
            {
                ConfigNode node = FixtureCorpus.LoadTextNode(text);
                if (node != null)
                    TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, rec);
            }
            FixtureCorpus.LoadSnapshotSidecars(rec, Path.Combine(folder, rec.RecordingId + "_vessel.craft"), Path.Combine(folder, rec.RecordingId + "_ghost.craft"));
            rec.FilesDirty = false;
        }

        internal static List<Recording> FlightsOf(IEnumerable<RecordingTree> trees)
        {
            return trees.SelectMany(t => t.Recordings.Values).GroupBy(r => r.RecordingId).Select(g => g.First()).ToList();
        }

        internal static FlightFactsMemory Read(IEnumerable<Recording> flights)
        {
            var memory = new FlightFactsMemory();
            var pass = new FlightFactsPass(flights, memory, FlightFactsBodies.Of);
            while (pass.Step())
            {
            }
            return memory;
        }

        internal static List<RecordingSupersedeRelation> SupersedesOf(string saveDir)
        {
            return (FixtureCorpus.ScenarioNode(saveDir)?.GetNode("RECORDING_SUPERSEDES")?.GetNodes("ENTRY") ?? new ConfigNode[0]).Select(RecordingSupersedeRelation.LoadFrom).ToList();
        }

        internal static FlightLinks LinksOf(string saveDir, IEnumerable<RecordingTree> trees) => FlightLinkReader.Of(trees, SupersedesOf(saveDir));

        internal static List<ShipFacts> ShipsOf(FlightLinks links, FlightFactsMemory memory, Func<string, double> countsUntil = null)
        {
            return ShipJoin.Make(links, memory.Of, countsUntil ?? (id => double.PositiveInfinity));
        }

        internal static StatValue? Ask(string entry, string name, IReadOnlyList<ShipFacts> ships, IEnumerable<Recording> flights = null)
        {
            return StatTable.Entries.Single(e => e.Id == entry).Answer(FactsOf(ships, flights), name);
        }

        /// <summary>Every answer of every entry that asks the flights, by the id of its row.</summary>
        internal static Dictionary<string, StatValue> AskAll(IReadOnlyList<ShipFacts> ships, IEnumerable<Recording> flights = null)
        {
            OwnFacts facts = FactsOf(ships, flights);
            var answers = new Dictionary<string, StatValue>();
            foreach (StatEntry entry in StatTable.Entries.Where(e => e.ReadsShips))
            {
                foreach (string name in entry.ForWorld != null ? Worlds.Where(entry.ForWorld).Select(w => w.Name) : entry.Names?.Invoke(facts) ?? new string[] { null })
                {
                    StatValue? answer = entry.Answer(facts, name);
                    if (answer != null)
                        answers[entry.RowId(name)] = answer.Value;
                }
            }
            return answers;
        }

        /// <param name="share">How far apart two numbers may be, as a part of them, and <paramref name="least"/> units.</param>
        internal static List<string> Differences(Dictionary<string, StatValue> a, Dictionary<string, StatValue> b, double share, double least)
        {
            var found = new List<string>();
            var ic = CultureInfo.InvariantCulture;
            foreach (string id in a.Keys.Union(b.Keys).OrderBy(k => k, StringComparer.Ordinal))
            {
                StatValue x, y;
                bool inA = a.TryGetValue(id, out x), inB = b.TryGetValue(id, out y);
                if (!inA || !inB ? Math.Abs(x.Value + y.Value) > least : Math.Abs(x.Value - y.Value) > least + share * Math.Abs(x.Value))
                    found.Add(id + ": " + (inA ? x.Value.ToString("R", ic) + " at " + x.UT.ToString("F1", ic) : "none") + " -> " + (inB ? y.Value.ToString("R", ic) + " at " + y.UT.ToString("F1", ic) : "none"));
            }
            return found;
        }

        /// <summary>The same flights with every one cut once, by the optimizer's own cut, at the section nearest to its middle.</summary>
        internal static int CutAll(FlightLinks links, List<Recording> flights)
        {
            int cuts = 0;
            foreach (Recording rec in flights.ToList())
            {
                int sections = rec.TrackSections?.Count ?? 0;
                if (sections < 2)
                    continue;
                double middle = (rec.StartUT + rec.EndUT) / 2;
                int at = Enumerable.Range(1, sections - 1).OrderBy(i => Math.Abs(rec.TrackSections[i].startUT - middle)).First();
                // The optimizer leaves no piece under 5 s either.
                if (!(rec.TrackSections[at].startUT - rec.StartUT >= 5 && rec.EndUT - rec.TrackSections[at].startUT >= 5))
                    continue;
                Recording second = RecordingOptimizer.SplitAtSection(rec, at);
                if (second == null)
                    continue;
                second.RecordingId = rec.RecordingId + "-2";
                rec.FilesDirty = second.FilesDirty = false;
                FlightLink link = links.Flights.Find(f => f.RecordingId == rec.RecordingId);
                // A replaced flight is in no ship.
                if (link.CraftKey == null)
                    continue;
                link.RecordingId = second.RecordingId;
                link.IsLaunch = false;
                links.Flights.Add(link);
                flights.Add(second);
                cuts++;
            }
            return cuts;
        }
    }
}
