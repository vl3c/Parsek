using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One first as the player was last told of it.</summary>
    internal sealed class RaceToldRow
    {
        internal double UT;
        /// <summary>Player ids, in their order.</summary>
        internal string[] Holders;
    }

    /// <summary>
    /// Who held each first when this player last heard of it (<c>local.cfg</c>, <c>TOLD</c>): what
    /// changes while the game is closed is told against this, once. It is a note of one PC, so a row that
    /// does not read is left out and costs a message, not the file.
    /// </summary>
    internal sealed class RaceTold
    {
        private const string NodeRow = "ROW";
        private const string KeyId = "id";
        private const string KeyUT = "ut";
        private const string KeyHolders = "holders";

        /// <summary>By the ladder row's id. Only the held rows.</summary>
        internal readonly Dictionary<string, RaceToldRow> Rows = new Dictionary<string, RaceToldRow>(StringComparer.Ordinal);

        internal RaceToldRow Of(string milestoneId)
        {
            RaceToldRow row;
            return Rows.TryGetValue(milestoneId, out row) ? row : null;
        }

        /// <param name="node">Null: the player was never told anything on this PC.</param>
        internal static RaceTold Read(ConfigNode node)
        {
            if (node == null)
                return null;
            var told = new RaceTold();
            foreach (ConfigNode row in node.GetNodes(NodeRow))
            {
                double ut;
                string id = row.GetValue(KeyId), holders = row.GetValue(KeyHolders);
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(holders)
                    && double.TryParse(row.GetValue(KeyUT), NumberStyles.Float, CultureInfo.InvariantCulture, out ut)
                    && RaceCalendar.IsValidDate(ut))
                    told.Rows[id] = new RaceToldRow { UT = ut, Holders = holders.Split(',') };
            }
            return told;
        }

        internal ConfigNode Write()
        {
            var node = new ConfigNode(RaceManifestCodec.NodeTold);
            foreach (KeyValuePair<string, RaceToldRow> told in Rows)
            {
                ConfigNode row = node.AddNode(NodeRow);
                row.AddValue(KeyId, told.Key);
                row.AddValue(KeyUT, told.Value.UT.ToString("R", CultureInfo.InvariantCulture));
                row.AddValue(KeyHolders, string.Join(",", told.Value.Holders));
            }
            return node;
        }
    }
}
