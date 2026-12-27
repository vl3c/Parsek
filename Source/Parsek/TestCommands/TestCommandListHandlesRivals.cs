using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.TestCommands
{
    /// <summary>One rival as this PC knows it.</summary>
    internal struct RivalRow
    {
        internal string PlayerId;

        /// <summary>From the standing in effect, else from the join record; -1 with neither.</summary>
        internal int SiteSlot;
        internal int Look;

        /// <summary>The share number of the standing in effect; 0 with none.</summary>
        internal int AppliedSeq;

        /// <summary>The recordings the standing in effect lists.</summary>
        internal int Recordings;

        /// <summary>Of the files that standing names: how many are on this PC, and how many there are.</summary>
        internal int FilesDone;
        internal int FilesTotal;
    }

    /// <summary>One rival flight that has a ghost in the flight scene.</summary>
    internal struct RivalGhostRow
    {
        internal string PlayerId;
        internal string RecordingId;

        /// <summary>Null when the ghost has not been placed yet.</summary>
        internal string BodyName;

        /// <summary>Metres above sea level; not a number when the ghost has not been placed yet. A ghost too far
        /// to be drawn is not placed in every frame, so this can be where it was some time ago.</summary>
        internal double Altitude;

        /// <summary>The body its icon stands at on the map now, null without an icon (debris has none).</summary>
        internal string IconBodyName;

        /// <summary>Metres above sea level of that icon.</summary>
        internal double IconAltitude;

        /// <summary>What the rival lane decided about the flight this frame.</summary>
        internal string Verdict;

        /// <summary>The ghost has its mesh, drawn or not (a far ghost loses it, some seconds after a warp at the earliest).</summary>
        internal bool HasMesh;

        /// <summary>A vessel hangs on the ghost, or a vessel of the game that is no map marker of
        /// Parsek's own stands exactly where it is. Must never be true.</summary>
        internal bool IsVessel;

        /// <summary>Shapes that touch other things. Must be 0.</summary>
        internal int Colliders;

        /// <summary>The ghost relays for the player's CommNet. Must never be true.</summary>
        internal bool InCommNet;

        /// <summary>Metres from the player's ship to the ghost as both stand in the scene; null without a mesh or a ship.</summary>
        internal double? FromShip;
    }

    /// <summary>Everything <c>ListHandles kind=rivals</c> reads from the live game.</summary>
    internal struct RivalsReading
    {
        /// <summary>A race runs in the loaded save.</summary>
        internal bool RaceRuns;

        /// <summary>The flight scene's rival lane: exists, and has not stopped itself.</summary>
        internal bool LaneExists;
        internal bool LaneStopped;

        internal List<RivalRow> Rivals;
        internal List<RivalGhostRow> Ghosts;
    }

    /// <summary>
    /// Pure half of <c>ListHandles kind=rivals</c> (multiplayer T-20): which rivals this PC knows, how
    /// much of each is here, and what stands in the flight scene for them. The applier
    /// (<c>ParsekTestCommandAddon.ListHandlesRivals.cs</c>) fills a <see cref="RivalsReading"/>; the wire
    /// keys, the order, the formats and the log lines live here.
    /// </summary>
    internal static class TestCommandRivalsReadback
    {
        internal const string RivalLogLinePrefix = "listhandles rival";
        internal const string RivalGhostLogLinePrefix = "listhandles rivalGhost";

        internal const string NoneValue = "none";

        /// <summary>The save is no running race.</summary>
        internal const string LaneNoRace = "no-race";
        /// <summary>A race runs and this scene draws no rivals.</summary>
        internal const string LaneNone = NoneValue;
        internal const string LaneOn = "on";
        /// <summary>The lane ran into a fault and draws nothing for the rest of the scene.</summary>
        internal const string LaneStopped = "stopped";

        /// <summary>Most rivals and most ghosts listed; <c>count</c> and <c>ghosts</c> are the full totals.</summary>
        internal const int MaxRivals = 8;
        internal const int MaxGhosts = 16;

        /// <summary>The keys of a rival's line after <c>index=</c> and <c>player=</c> (each is
        /// <c>rival&lt;i&gt;</c> + key in the payload, the player's short id being <c>rival&lt;i&gt;</c>).</summary>
        internal static readonly string[] RivalLogLineKeys = { "slot", "look", "seq", "recs", "files", "ghosts" };

        /// <summary>The keys of a ghost's line after <c>index=</c> and <c>rec=</c>, in the same way.</summary>
        internal static readonly string[] RivalGhostLogLineKeys =
        {
            "player", "body", "alt", "verdict", "mesh", "vessel", "colliders", "commNet", "iconBody", "iconAlt", "fromShip",
        };

        /// <summary>
        /// <c>kind=rivals count= truncated= lane= rival&lt;i&gt;= rival&lt;i&gt;slot= ...</c>, then
        /// <c>ghosts=</c> and per ghost <c>ghost&lt;j&gt;=&lt;recording id&gt; ghost&lt;j&gt;player= ...</c>.
        /// Rivals by player id, ghosts by player id and then recording id.
        /// </summary>
        internal static List<KeyValuePair<string, string>> BuildPayload(RivalsReading r)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            var rivals = new List<RivalRow>(r.Rivals ?? new List<RivalRow>());
            var ghosts = new List<RivalGhostRow>(r.Ghosts ?? new List<RivalGhostRow>());
            rivals.Sort((a, b) => string.CompareOrdinal(a.PlayerId, b.PlayerId));
            ghosts.Sort((a, b) =>
            {
                int byPlayer = string.CompareOrdinal(a.PlayerId, b.PlayerId);
                return byPlayer != 0 ? byPlayer : string.CompareOrdinal(a.RecordingId, b.RecordingId);
            });

            var payload = new List<KeyValuePair<string, string>>
            {
                Kv("kind", TestCommandListHandles.RivalsKindToken),
                Kv("count", rivals.Count.ToString(ic)),
                Kv("truncated", Bool(rivals.Count > MaxRivals || ghosts.Count > MaxGhosts)),
                Kv("lane", LaneToken(r)),
            };
            for (int i = 0; i < Math.Min(rivals.Count, MaxRivals); i++)
            {
                RivalRow row = rivals[i];
                string prefix = "rival" + i.ToString(ic);
                payload.Add(Kv(prefix, Short(row.PlayerId)));
                payload.Add(Kv(prefix + "slot", row.SiteSlot < 0 ? NoneValue : row.SiteSlot.ToString(ic)));
                payload.Add(Kv(prefix + "look", row.Look < 0 ? NoneValue : row.Look.ToString(ic)));
                payload.Add(Kv(prefix + "seq", row.AppliedSeq.ToString(ic)));
                payload.Add(Kv(prefix + "recs", row.Recordings.ToString(ic)));
                payload.Add(Kv(prefix + "files", row.FilesDone.ToString(ic) + "/" + row.FilesTotal.ToString(ic)));
                payload.Add(Kv(prefix + "ghosts", ghosts.FindAll(g => g.PlayerId == row.PlayerId).Count.ToString(ic)));
            }
            payload.Add(Kv("ghosts", ghosts.Count.ToString(ic)));
            for (int j = 0; j < Math.Min(ghosts.Count, MaxGhosts); j++)
            {
                RivalGhostRow row = ghosts[j];
                string prefix = "ghost" + j.ToString(ic);
                bool placed = !string.IsNullOrEmpty(row.BodyName) && !double.IsNaN(row.Altitude);
                payload.Add(Kv(prefix, row.RecordingId));
                payload.Add(Kv(prefix + "player", Short(row.PlayerId)));
                payload.Add(Kv(prefix + "body", placed ? row.BodyName : NoneValue));
                payload.Add(Kv(prefix + "alt", placed ? row.Altitude.ToString("F0", ic) : NoneValue));
                payload.Add(Kv(prefix + "verdict", row.Verdict));
                payload.Add(Kv(prefix + "mesh", Bool(row.HasMesh)));
                payload.Add(Kv(prefix + "vessel", Bool(row.IsVessel)));
                payload.Add(Kv(prefix + "colliders", row.Colliders.ToString(ic)));
                payload.Add(Kv(prefix + "commNet", Bool(row.InCommNet)));
                bool hasIcon = !string.IsNullOrEmpty(row.IconBodyName);
                payload.Add(Kv(prefix + "iconBody", hasIcon ? row.IconBodyName : NoneValue));
                payload.Add(Kv(prefix + "iconAlt", hasIcon ? row.IconAltitude.ToString("F0", ic) : NoneValue));
                payload.Add(Kv(prefix + "fromShip", row.FromShip.HasValue ? row.FromShip.Value.ToString("F0", ic) : NoneValue));
            }
            return payload;
        }

        /// <summary>
        /// One Info line per listed rival (<c>listhandles rival index=&lt;i&gt; player=.. slot=.. ...</c>)
        /// and per listed ghost (<c>listhandles rivalGhost index=&lt;j&gt; rec=.. player=.. ...</c>), read
        /// out of the built payload. Empty for every other family.
        /// </summary>
        internal static List<string> LogLines(
            IReadOnlyList<KeyValuePair<string, string>> payload, ListHandlesKind kind)
        {
            var lines = new List<string>();
            if (kind != ListHandlesKind.Rivals)
                return lines;
            AddLines(lines, payload, "rival", RivalLogLinePrefix, "player", RivalLogLineKeys);
            AddLines(lines, payload, "ghost", RivalGhostLogLinePrefix, "rec", RivalGhostLogLineKeys);
            return lines;
        }

        private static void AddLines(List<string> lines, IReadOnlyList<KeyValuePair<string, string>> payload,
            string family, string linePrefix, string nameKey, string[] keys)
        {
            for (int i = 0; ; i++)
            {
                string prefix = family + i.ToString(CultureInfo.InvariantCulture);
                string name = ValueOf(payload, prefix);
                if (name == null)
                    return;
                string line = linePrefix + " index=" + i.ToString(CultureInfo.InvariantCulture)
                    + " " + nameKey + "=" + name;
                foreach (string key in keys)
                    line += " " + key + "=" + ValueOf(payload, prefix + key);
                lines.Add(line);
            }
        }

        private static string LaneToken(RivalsReading r)
        {
            if (!r.RaceRuns)
                return LaneNoRace;
            if (!r.LaneExists)
                return LaneNone;
            return r.LaneStopped ? LaneStopped : LaneOn;
        }

        // Enough to tell four players apart, and what the rival's folder is called.
        private static string Short(string playerId)
            => playerId.Length > RaceIds.ShortLength ? playerId.Substring(0, RaceIds.ShortLength) : playerId;

        private static string Bool(bool value) => value ? "true" : "false";

        private static string ValueOf(IReadOnlyList<KeyValuePair<string, string>> payload, string key)
        {
            for (int i = 0; i < payload.Count; i++)
                if (payload[i].Key == key)
                    return payload[i].Value;
            return null;
        }

        private static KeyValuePair<string, string> Kv(string key, string value)
            => new KeyValuePair<string, string>(key, value);
    }
}
