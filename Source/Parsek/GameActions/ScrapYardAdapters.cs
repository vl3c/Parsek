using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// ScrapYard's store of used parts for <see cref="ModProgressKeeper"/> (todo
    /// SCRAPYARD-PARTS-LOST-AFTER-A-REWIND; game actions design 3.16). Game rule: after a rewind
    /// a used part returns to the store on the date it was recovered, and a part a later flight
    /// takes is held back until that flight has it, as reserved money is, so no part is ever in
    /// two places. One subject holds every part, so one recovery is one row.
    /// </summary>
    internal sealed class ScrapYardPartsAdapter : IModTimelineAdapter
    {
        internal const string Id = "ScrapYard";
        internal const string Subject = "parts";

        internal static readonly ScrapYardPartsAdapter Instance = new ScrapYardPartsAdapter(ScrapYardLive.TryBind);

        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // The mod's types are looked up once: that lookup walks every loaded assembly.
        private readonly Lazy<ScrapYardLive> live;

        /// <summary>What the store showed at the last look, taken parts included; the mod's own
        /// load starts it (<see cref="NoteLoaded"/>), so a part taken before the keeper's first
        /// look after a load reads as taken, not as one to put back.</summary>
        private Dictionary<uint, ScrapYardPart> seen = new Dictionary<uint, ScrapYardPart>();
        private object seenOf;

        /// <summary>The states the rows after the clock lead to.</summary>
        private Dictionary<uint, ScrapYardPart> ahead = new Dictionary<uint, ScrapYardPart>();

        internal ScrapYardPartsAdapter(Func<ScrapYardLive> bind)
        {
            live = new Lazy<ScrapYardLive>(bind);
        }

        /// <summary>The binding both ScrapYard adapters share.</summary>
        internal ScrapYardLive Live => live.Value;

        public string ModId => Id;

        /// <summary>The mod read a save: its store is the one the look at this load starts from.</summary>
        internal void NoteLoaded(object scenario)
        {
            if (Live == null || scenario == null)
                return;
            seen = ScrapYardParts.Observe(new Dictionary<uint, ScrapYardPart>(), Live.ReadParts(scenario));
            seenOf = scenario;
            int recoveries = 0;
            foreach (ScrapYardPart part in seen.Values)
                recoveries += part.Times;
            ParsekLog.Verbose(ScrapYardLive.Tag, "store read with the save: parts=" + seen.Count.ToString(IC)
                + " recoveries=" + recoveries.ToString(IC));
        }

        private object Scenario()
        {
            object scenario = Live?.Scenario();
            if (scenario == null || !Live.InventoryEnabled(scenario))
                return null;
            if (!ReferenceEquals(scenario, seenOf))
            {
                seen = new Dictionary<uint, ScrapYardPart>();
                seenOf = scenario;
            }
            return scenario;
        }

        public bool TryReadLive(out Dictionary<string, object> state)
        {
            state = null;
            object scenario = Scenario();
            if (scenario == null)
                return false;
            seen = ScrapYardParts.Observe(seen, Live.ReadParts(scenario));
            state = new Dictionary<string, object>(StringComparer.Ordinal) { [Subject] = seen };
            return true;
        }

        public void Begin(double clockUT, bool first) { }

        public int SetAhead(IDictionary<string, object> states)
        {
            object parts;
            ahead = states.TryGetValue(Subject, out parts)
                ? ScrapYardParts.Of(parts) : new Dictionary<uint, ScrapYardPart>();
            object scenario = ahead.Count > 0 ? Scenario() : null;
            if (scenario == null)
                return 0;
            var held = new List<uint>();
            foreach (KeyValuePair<uint, ScrapYardPart> kv in Live.ReadParts(scenario))
            {
                ScrapYardPart later, now;
                if (!ahead.TryGetValue(kv.Key, out later))
                    continue;
                if (!seen.TryGetValue(kv.Key, out now) || now.Out)
                    now = kv.Value;
                if (later.IsAfter(now) && Live.Take(scenario, kv.Key))
                    held.Add(kv.Key);
            }
            // Forgotten, not taken: no row says it left the store today.
            for (int i = 0; i < held.Count; i++)
                seen.Remove(held[i]);
            if (held.Count > 0)
                ParsekLog.Info(ScrapYardLive.Tag, "held back " + held.Count.ToString(IC)
                    + " used part(s) that a later flight or sale on the timeline takes: " + Ids(held));
            return held.Count;
        }

        public int MergeIntoLive(IDictionary<string, object> states)
        {
            object parts;
            object scenario = states.TryGetValue(Subject, out parts) ? Scenario() : null;
            if (scenario == null)
                return 0;
            Dictionary<uint, ScrapYardPart> present = Live.ReadParts(scenario);
            var stored = new List<uint>();
            var taken = new List<uint>();
            int held = 0, failed = 0;
            foreach (KeyValuePair<uint, ScrapYardPart> kv in ScrapYardParts.Of(parts))
            {
                ScrapYardPart now, later;
                bool inStore = present.ContainsKey(kv.Key);
                seen.TryGetValue(kv.Key, out now);
                if (now != null && !kv.Value.IsAfter(now))
                    continue;
                bool keep = !kv.Value.Out;
                if (keep && ahead.TryGetValue(kv.Key, out later) && later.IsAfter(kv.Value))
                {
                    held++;
                    keep = false;
                }
                // The same part back from another recovery is not the one in the store.
                bool same = keep && inStore && now != null && now.Times == kv.Value.Times;
                if (inStore && !same && Live.Take(scenario, kv.Key))
                    taken.Add(kv.Key);
                if (keep && !same)
                {
                    if (!Live.Store(scenario, kv.Value.Node))
                    {
                        failed++;
                        continue;
                    }
                    stored.Add(kv.Key);
                }
                seen[kv.Key] = kv.Value.Out || keep ? kv.Value : kv.Value.Taken();
                if (!kv.Value.Out && !keep)
                    seen.Remove(kv.Key);
            }
            if (stored.Count + taken.Count + held + failed > 0)
                ParsekLog.Info(ScrapYardLive.Tag, "the timeline put back " + stored.Count.ToString(IC)
                    + " used part(s) [" + Ids(stored) + "], took " + taken.Count.ToString(IC) + " [" + Ids(taken)
                    + "], held back " + held.ToString(IC) + ", not restored " + failed.ToString(IC));
            return stored.Count + taken.Count;
        }

        private static string Ids(List<uint> ids)
        {
            const int most = 10;
            var text = new List<string>();
            for (int i = 0; i < ids.Count && i < most; i++)
                text.Add(ids[i].ToString(IC));
            if (ids.Count > most) text.Add("...");
            return string.Join(",", text.ToArray());
        }

        public object Diff(string subject, object known, object live, bool everything)
        {
            Dictionary<uint, ScrapYardPart> diff = ScrapYardParts.Diff(
                known != null ? ScrapYardParts.Of(known) : null, ScrapYardParts.Of(live));
            if (diff == null)
                return null;
            // One row is read back only up to a size (ModProgressRows.MaxUnpackedBytes): what is
            // over it waits for the next look.
            var row = new Dictionary<uint, ScrapYardPart>();
            long chars = 0;
            foreach (KeyValuePair<uint, ScrapYardPart> kv in diff)
            {
                ScrapYardPart part = kv.Value;
                if (!part.Out && part.Node == null && part.Source != null)
                    part.Node = Live.ReadNode(part.Source);
                row[kv.Key] = part;
                chars += part.Node != null ? part.Node.Length : 0;
                if (chars > ModProgressRows.MaxUnpackedBytes / 4)
                    break;
            }
            return row;
        }

        public bool IsCleared(string subject, object known, object live) => false;

        public object Merge(object a, object b) => ScrapYardParts.Merge(
            a != null ? ScrapYardParts.Of(a) : null, b != null ? ScrapYardParts.Of(b) : null);

        public string Encode(object state) => ScrapYardParts.Encode(ScrapYardParts.Of(state));

        public bool TryDecode(string text, out object state)
        {
            Dictionary<uint, ScrapYardPart> parts;
            bool ok = ScrapYardParts.TryDecode(text, out parts);
            state = parts;
            return ok;
        }

        // A take and a sale belong to no flight, as a launch's price does; a recovery is given
        // its flight by the look around it (ScrapYardPatches).
        public ModProgressOwner Owner(string subject, object delta) => ModProgressOwner.NoFlight;

        public string Label(string subject, object delta) => null;
    }

    /// <summary>
    /// ScrapYard's build counts for <see cref="ModProgressKeeper"/>. Game rule: after a rewind
    /// a build counts again from the date it was launched, on top of what was built since.
    /// </summary>
    internal sealed class ScrapYardBuildsAdapter : IModTimelineAdapter
    {
        internal const string Id = "ScrapYardBuilds";
        internal const string Subject = "builds";

        internal static readonly ScrapYardBuildsAdapter Instance =
            new ScrapYardBuildsAdapter(() => ScrapYardPartsAdapter.Instance.Live);

        private readonly Func<ScrapYardLive> bind;

        // The counts of the last full read, good while the uses of all parts add up the same.
        private object readOf;
        private long readUses;
        private Dictionary<string, int[]> read;

        // The last pair Diff found nothing in. Neither object is changed in place, so the same
        // pair needs no second look; adding up every build of a long career at each poll is slow.
        private object sameKnown;
        private object sameLive;

        private double clockUT;
        private bool first;

        internal ScrapYardBuildsAdapter(Func<ScrapYardLive> bind)
        {
            this.bind = bind;
        }

        public string ModId => Id;

        private object Scenario()
        {
            object scenario = bind()?.Scenario();
            return scenario != null && bind().TrackerEnabled(scenario) ? scenario : null;
        }

        public void Begin(double clockUT, bool first)
        {
            this.clockUT = clockUT;
            this.first = first;
        }

        public bool TryReadLive(out Dictionary<string, object> state)
        {
            state = null;
            object scenario = Scenario();
            if (scenario == null)
                return false;
            long uses = bind().ReadUses(scenario);
            if (read == null || uses != readUses || !ReferenceEquals(scenario, readOf))
            {
                read = bind().ReadCounts(scenario);
                readUses = uses;
                readOf = scenario;
            }
            state = new Dictionary<string, object>(StringComparer.Ordinal) { [Subject] = read };
            return true;
        }

        public int SetAhead(IDictionary<string, object> states) => 0;

        public int MergeIntoLive(IDictionary<string, object> states)
        {
            object builds;
            object scenario = states.TryGetValue(Subject, out builds) ? Scenario() : null;
            if (scenario == null)
                return 0;
            // At the first look the mod's counts already hold the builds before the save it was
            // read from; later the rows are only the ones the clock just passed.
            Dictionary<string, int[]> start = first ? null : bind().ReadCounts(scenario);
            int changed = bind().RaiseCounts(scenario, ((ScrapYardBuilds)builds).Total(start));
            read = null;
            return changed;
        }

        public object Diff(string subject, object known, object live, bool everything)
        {
            if (live != null && ReferenceEquals(live, sameLive) && ReferenceEquals(known, sameKnown))
                return null;
            ScrapYardBuilds diff = ScrapYardBuilds.Diff((ScrapYardBuilds)known, (Dictionary<string, int[]>)live,
                clockUT, first, Guid.NewGuid().ToString("N").Substring(0, 12));
            sameKnown = diff == null ? known : null;
            sameLive = diff == null ? live : null;
            return diff;
        }

        public bool IsCleared(string subject, object known, object live) => false;

        public object Merge(object a, object b) => ScrapYardBuilds.Merge((ScrapYardBuilds)a, (ScrapYardBuilds)b);

        public string Encode(object state) => ((ScrapYardBuilds)state).Encode();

        public bool TryDecode(string text, out object state)
        {
            ScrapYardBuilds builds;
            bool ok = ScrapYardBuilds.TryDecode(text, out builds);
            state = builds;
            return ok;
        }

        public ModProgressOwner Owner(string subject, object delta) => ModProgressOwner.NoFlight;

        public string Label(string subject, object delta) => null;
    }
}
