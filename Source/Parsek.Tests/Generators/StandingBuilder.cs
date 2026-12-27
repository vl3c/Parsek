using System.Globalization;
using System.Text;

namespace Parsek.Tests.Generators
{
    /// <summary>Standing files as a writer of this format makes them (design 6.1), by hand, so that the writer is not proved by itself.</summary>
    internal static class StandingBuilder
    {
        internal const string TreeId = "0123456789abcdef0123456789abcdef";
        internal static readonly string Name = new string('a', 16);
        internal static readonly string Proof = new string('b', 64);

        internal static string RecId(int i)
        {
            return i.ToString("x32", CultureInfo.InvariantCulture);
        }

        /// <summary>A whole standing with one tree and two recordings; <paramref name="before"/> are the bytes it follows.</summary>
        internal static ConfigNode Node(int seq = 1, byte[] before = null, string stamp = "2026-12-22T10:00:00Z",
            string playerId = InMemoryRaceFolder.LocalPlayerId)
        {
            var file = new ConfigNode();
            ConfigNode s = file.AddNode("STANDING");
            s.AddValue("raceFormat", "1");
            s.AddValue("seq", seq.ToString(CultureInfo.InvariantCulture));
            s.AddValue("playerId", playerId);
            s.AddValue("exportedRealTime", stamp);
            if (before != null)
            {
                s.AddValue("prevSeq", (seq - 1).ToString(CultureInfo.InvariantCulture));
                s.AddValue("prevHash", RaceHash.Proof256(before));
            }
            s.AddValue("frontierUT", "1234.5");
            ConfigNode look = s.AddNode("LOOK");
            look.AddValue("displayName", "Vera");
            look.AddValue("look", "1");
            look.AddValue("siteSlot", "2");
            ConfigNode recs = s.AddNode("RECORDINGS");
            AddRec(recs, RecId(1)).AddValue("ghost", Name);
            ConfigNode second = AddRec(recs, RecId(2));
            Mark(second.AddNode("TOOL"), "kind", "cheat", "detail", "infinite-fuel");
            Mark(second.AddNode("UNCOUNTED"), "why", "clipping", "name", "mun-landing");
            ConfigNode tree = s.AddNode("TREES").AddNode("TREE");
            tree.AddValue("id", TreeId);
            tree.AddValue("hash", Name);
            tree.AddValue("proof", Proof);
            ConfigNode milestones = s.AddNode("MILESTONES");
            AddMilestone(milestones, "Mun/Landing", "99.5", 1).AddValue("recordingId", RecId(1));
            AddMilestone(milestones, "ReachedSpace", "0.30000000000000004", seq);
            AddLeftover(s.AddNode("LEFTOVERS"), RecId(1), "1234.5", "", "Lander");
            AddFlag(s.AddNode("FLAGS"), RecId(1));
            ConfigNode names = s.AddNode("NAMES");
            ConfigNode vessel = names.AddNode("VESSEL");
            vessel.AddValue("id", RecId(1));
            vessel.AddValue("name", "Mun Rocket");
            ConfigNode mission = names.AddNode("MISSION");
            mission.AddValue("id", TreeId);
            mission.AddValue("name", "First Mun flight");
            Mark(s.AddNode("DISCLOSURE").AddNode("SAVE_MARK"), "kind", "unwatched", "detail", null);
            return file;
        }

        internal static ConfigNode AddRec(ConfigNode recs, string id)
        {
            ConfigNode rec = recs.AddNode("REC");
            rec.AddValue("id", id);
            rec.AddValue("tree", TreeId);
            rec.AddValue("startUT", "10.25");
            rec.AddValue("endUT", "1234.5");
            rec.AddValue("prec", Name);
            rec.AddValue("recordingFormatVersion", "2");
            rec.AddValue("recordingSchemaGeneration", "1");
            return rec;
        }

        internal static ConfigNode AddMilestone(ConfigNode milestones, string id, string ut, int since)
        {
            ConfigNode row = milestones.AddNode("M");
            row.AddValue("id", id);
            row.AddValue("ut", ut);
            row.AddValue("since", since.ToString(CultureInfo.InvariantCulture));
            return row;
        }

        internal static ConfigNode AddLeftover(ConfigNode leftovers, string flight, string from, string until, string type)
        {
            ConfigNode row = leftovers.AddNode("L");
            row.AddValue("recordingId", flight);
            row.AddValue("fromUT", from);
            row.AddValue("untilUT", until);
            row.AddValue("vtype", type);
            return row;
        }

        internal static ConfigNode AddFlag(ConfigNode flags, string flight, string pickUp = "1300")
        {
            ConfigNode row = flags.AddNode("F");
            row.AddValue("recordingId", flight);
            row.AddValue("site", "Landing site");
            row.AddValue("placedBy", "Bill Kerman");
            row.AddValue("plaque", "Two lines%000Aof text");
            row.AddValue("flagUrl", "Squad/Flags/default");
            row.AddValue("body", "Mun");
            row.AddValue("lat", "-1.5");
            row.AddValue("lon", "20.25");
            row.AddValue("alt", "1200");
            row.AddValue("rot", "0,0.5,-0.5,1");
            row.AddValue("ut", "1200");
            row.AddValue("pickupUT", pickUp);
            return row;
        }

        /// <summary>The mission of <see cref="Node"/> in a loop: its first flight whole, and a stage of it that is drawn on for 300 s.</summary>
        internal static ConfigNode AddLoop(ConfigNode loops, string from = "2000", string until = "")
        {
            ConfigNode row = loops.AddNode("LOOP");
            row.AddValue("kind", "even");
            row.AddValue("tree", TreeId);
            row.AddValue("firstUT", "2000.5");
            row.AddValue("everyS", "21549.425");
            row.AddValue("startUT", "10.25");
            row.AddValue("fromUT", from);
            row.AddValue("untilUT", until);
            ConfigNode whole = row.AddNode("SHIP");
            whole.AddValue("recordingId", RecId(1));
            whole.AddValue("startUT", "10.25");
            whole.AddValue("endUT", "1234.5");
            ConfigNode stage = row.AddNode("SHIP");
            stage.AddValue("recordingId", RecId(2));
            stage.AddValue("startUT", "300");
            stage.AddValue("endUT", "1200");
            stage.AddValue("drawnUntilUT", "1500");
            return row;
        }

        private static void Mark(ConfigNode row, string kindKey, string kind, string detailKey, string detail)
        {
            row.AddValue(kindKey, kind);
            if (detail != null)
                row.AddValue(detailKey, detail);
            row.AddValue("ut", "99.5");
        }

        internal static byte[] Bytes(ConfigNode file)
        {
            return StandingCodec.WithProof(Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(file)));
        }
    }
}
