using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using HarmonyLib;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live checks for ScrapYard, used parts and build counts (todo
    /// SCRAPYARD-PARTS-LOST-AFTER-A-REWIND), on the <c>modded-scrapyard</c> install (lane PP-170).
    /// The xUnit layer runs the rules on a stand-in; only the real mod proves that a part survives
    /// its own node as text and that the counts it keeps take a raise. Each cell works within one
    /// frame, so the keeper sees none of it, and leaves the mod as it was.
    /// </summary>
    public class ScrapYardInGameTests
    {
        private const string Category = "ScrapYard";
        private const string Tag = "ScrapYardTest";
        private const string ProbePart = "parsek.scrapyard.probe";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "A used part taken out of ScrapYard's store and put back from its own node as text is the same part: id, recoveries and saved modules")]
        public void UsedPartSurvivesItsNode()
        {
            object scenario;
            ScrapYardLive live = RequireLive(out scenario);
            Dictionary<uint, ScrapYardPart> before = RequireParts(live, scenario);
            foreach (KeyValuePair<uint, ScrapYardPart> kv in before)
            {
                string node = live.ReadNode(kv.Value.Source);
                InGameAssert.IsTrue(live.Take(scenario, kv.Key), "part " + kv.Key.ToString(IC) + " could not be taken");
                InGameAssert.IsFalse(live.ReadParts(scenario).ContainsKey(kv.Key), "part " + kv.Key.ToString(IC) + " is still in the store");
                InGameAssert.IsTrue(live.Store(scenario, node), "part " + kv.Key.ToString(IC) + " could not be put back from: " + node);
                ScrapYardPart back;
                InGameAssert.IsTrue(live.ReadParts(scenario).TryGetValue(kv.Key, out back),
                    "part " + kv.Key.ToString(IC) + " came back under another id");
                InGameAssert.AreEqual(kv.Value.Times, back.Times, "recoveries of part " + kv.Key.ToString(IC));
                InGameAssert.AreEqual(node, live.ReadNode(back.Source), "the node of part " + kv.Key.ToString(IC));
            }
            InGameAssert.AreEqual(before.Count, live.ReadParts(scenario).Count, "parts in the store");
            ParsekLog.Info(Tag, "used part live check passed: parts=" + before.Count.ToString(IC));
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "ScrapYard's build counts take a raise for a part type it never saw, keep the higher number, and read back")]
        public void BuildCountsAreRaisedNeverLowered()
        {
            object scenario;
            ScrapYardLive live = RequireLive(out scenario);
            object tracker = AccessTools.Property(scenario.GetType(), "PartTracker").GetValue(scenario, null);
            var tracked = (IDictionary)AccessTools.Field(tracker.GetType(), "_buildTracker").GetValue(tracker);
            int types = tracked.Count;
            try
            {
                InGameAssert.AreEqual(0, live.RaiseCounts(scenario, live.ReadCounts(scenario)), "the counts it has change nothing");
                InGameAssert.AreEqual(1, live.RaiseCounts(scenario, Counts(3)), "a part type it never saw");
                InGameAssert.AreEqual(0, live.RaiseCounts(scenario, Counts(2)), "a lower count must change nothing");
                int[] read;
                InGameAssert.IsTrue(live.ReadCounts(scenario).TryGetValue(ProbePart, out read), "the raised part type is not listed");
                InGameAssert.IsTrue(read.All(n => n == 3), "the raised counts read back");
            }
            finally
            {
                foreach (object key in tracked.Keys.Cast<object>()
                             .Where(k => (string)AccessTools.Property(k.GetType(), "Name").GetValue(k, null) == ProbePart).ToList())
                    tracked.Remove(key);
            }
            InGameAssert.AreEqual(types, tracked.Count, "part types counted");
            ParsekLog.Info(Tag, "build counts live check passed: types=" + types.ToString(IC));
        }

        [InGameTest(Category = Category, Scene = GameScenes.SPACECENTER,
            Description = "ScrapYard's store holds exactly the used parts, and its counts exactly the builds, that the timeline's rows add up to")]
        public void StoreAgreesWithTheTimeline()
        {
            object scenario;
            ScrapYardLive live = RequireLive(out scenario);
            Dictionary<uint, ScrapYardPart> parts = RequireParts(live, scenario);
            ModProgressKeeper.Flush("in-game check");
            double now = LedgerHeldWindow.ResolveLedgerNowUT(Planetarium.GetUniversalTime());

            Dictionary<uint, ScrapYardPart> known = ScrapYardParts.Of(Fold(ScrapYardPartsAdapter.Instance, now)[ScrapYardPartsAdapter.Subject]);
            string expected = string.Join(",", known.Where(kv => !kv.Value.Out)
                .Select(kv => kv.Key.ToString(IC) + "x" + kv.Value.Times.ToString(IC)).OrderBy(t => t, StringComparer.Ordinal).ToArray());
            string stored = string.Join(",", parts
                .Select(kv => kv.Key.ToString(IC) + "x" + kv.Value.Times.ToString(IC)).OrderBy(t => t, StringComparer.Ordinal).ToArray());
            InGameAssert.AreEqual(expected, stored, "parts in the store (id x recoveries)");

            Dictionary<string, int[]> builds =
                ((ScrapYardBuilds)Fold(ScrapYardBuildsAdapter.Instance, now)[ScrapYardBuildsAdapter.Subject]).Total();
            Dictionary<string, int[]> counted = live.ReadCounts(scenario);
            InGameAssert.AreEqual(Text(builds), Text(counted), "build counts (total/new/used, then uses)");
            ParsekLog.Info(Tag, "timeline agrees live check passed: parts=" + parts.Count.ToString(IC)
                + " recoveries=" + parts.Values.Sum(p => p.Times).ToString(IC) + " counts=" + Text(counted));
        }

        // ------------------------------------------------------------------------------

        private static ScrapYardLive RequireLive(out object scenario)
        {
            scenario = null;
            ScrapYardLive live = ScrapYardPartsAdapter.Instance.Live;
            if (live == null)
            {
                InGameAssert.IsFalse(LoadedMods.IsLoaded(ScrapYardLive.AssemblyName), "Parsek could not bind to the loaded ScrapYard");
                InGameAssert.Skip("needs the modded-scrapyard install (ScrapYard)");
            }
            scenario = live.Scenario();
            InGameAssert.IsNotNull(scenario, "ScrapYard is loaded but not live in this scene");
            return live;
        }

        private static Dictionary<uint, ScrapYardPart> RequireParts(ScrapYardLive live, object scenario)
        {
            Dictionary<uint, ScrapYardPart> parts = live.ReadParts(scenario);
            if (parts.Count == 0)
                InGameAssert.Skip("needs used parts in the store (recover a ship first)");
            return parts;
        }

        private static Dictionary<string, object> Fold(IModProgressAdapter adapter, double nowUT)
        {
            int unreadable;
            Dictionary<string, object> states = ModProgressRows.Fold(adapter,
                ModProgressRows.CollectRows(EffectiveState.ComputeELS(), adapter.ModId, double.NegativeInfinity, nowUT, null),
                out unreadable);
            InGameAssert.AreEqual(0, unreadable, adapter.ModId + " rows that cannot be read");
            InGameAssert.IsTrue(states.Count > 0, adapter.ModId + " has no row on the timeline");
            return states;
        }

        private static Dictionary<string, int[]> Counts(int value)
        {
            return new Dictionary<string, int[]>
                { [ProbePart] = Enumerable.Repeat(value, ScrapYardBuilds.CounterNames.Length).ToArray() };
        }

        private static string Text(Dictionary<string, int[]> counts)
        {
            return string.Join(";", counts.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => kv.Key + "=" + string.Join("/", kv.Value.Select(n => n.ToString(IC)).ToArray())).ToArray());
        }
    }
}
