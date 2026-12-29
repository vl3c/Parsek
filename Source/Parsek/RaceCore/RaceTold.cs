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

    /// <summary>The board at an end of the game as the player was last told of it.</summary>
    internal sealed class RaceToldEnd
    {
        /// <summary>Which end, as its UTC stamp (<see cref="RaceTimestamp"/>).</summary>
        internal string At;
        /// <summary>Player ids, in their order; empty when nobody won.</summary>
        internal string[] Winners;
        /// <summary>Every player on it.</summary>
        internal string[] Players;
        /// <summary>The hash of who holds what and of everybody's points.</summary>
        internal string Held;
        /// <summary>The player knows that nobody was missing any more, so that those are the winners for good.</summary>
        internal bool IsSettled;
    }

    /// <summary>
    /// Who held each first when this player last heard of it, and which milestones of the others they have heard of
    /// (<c>local.cfg</c>, <c>TOLD</c>): what changes while the game is closed is told against this, once. It is a
    /// note of one PC, so a row that does not read is left out and costs a message, not the file.
    /// </summary>
    internal sealed class RaceTold
    {
        private const string NodeRow = "ROW";
        private const string KeyId = "id";
        private const string KeyUT = "ut";
        private const string KeyHolders = "holders";
        private const string NodeEnd = "END";
        private const string KeyWinners = "winners";
        private const string KeyPlayers = "players";
        private const string KeyHeld = "held";
        private const string KeyAt = "at";
        private const string KeySettled = "settled";
        private const string KeyGoesOnTo = "goesOnTo";
        private const string KeyOffer = "offer";
        private const string NodeWon = "WON";
        private const string NodeReached = "REACHED";
        private const string NodePlayer = "PLAYER";
        private const string KeyRows = "rows";

        /// <summary>By the ladder row's id. Only the held rows.</summary>
        internal readonly Dictionary<string, RaceToldRow> Rows = new Dictionary<string, RaceToldRow>(StringComparer.Ordinal);

        /// <summary>The last end that the player was told the result of; null before the first.</summary>
        internal RaceToldEnd End;

        /// <summary>The end of the last extension that the player knows of, as its stamp; null before the first.</summary>
        internal string GoesOnTo;

        /// <summary>By the stamp of an end that the game went on from: who won there, as the player knows it; ids with a comma between them.</summary>
        internal readonly SortedDictionary<string, string> Won = new SortedDictionary<string, string>(StringComparer.Ordinal);

        /// <summary>The last choice of a rival for another stage that the player was told: the end it follows, the rival's id and the new end.</summary>
        internal string Offered;

        /// <summary>
        /// By player id: the ladder rows in which this player knows the other one's date. A row stays when the date
        /// is taken back, so that each is told once. Null in a note of a build that did not keep it.
        /// </summary>
        internal Dictionary<string, HashSet<string>> Reached;

        /// <summary>False when it was noted before.</summary>
        internal bool NoteReached(string playerId, string milestoneId)
        {
            HashSet<string> rows;
            if (!Reached.TryGetValue(playerId, out rows))
                Reached[playerId] = rows = new HashSet<string>(StringComparer.Ordinal);
            return rows.Add(milestoneId);
        }

        /// <summary>A copy to add to; empty when there is none.</summary>
        internal static Dictionary<string, HashSet<string>> CopyOf(Dictionary<string, HashSet<string>> reached)
        {
            var copy = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, HashSet<string>> player in reached ?? copy)
                copy[player.Key] = new HashSet<string>(player.Value, StringComparer.Ordinal);
            return copy;
        }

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
            var told = new RaceTold { GoesOnTo = node.GetValue(KeyGoesOnTo), Offered = node.GetValue(KeyOffer) };
            foreach (ConfigNode row in node.GetNodes(NodeRow))
            {
                double ut;
                string id = row.GetValue(KeyId), holders = row.GetValue(KeyHolders);
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(holders)
                    && double.TryParse(row.GetValue(KeyUT), NumberStyles.Float, CultureInfo.InvariantCulture, out ut)
                    && RaceCalendar.IsValidDate(ut))
                    told.Rows[id] = new RaceToldRow { UT = ut, Holders = holders.Split(',') };
            }
            ConfigNode end = node.GetNode(NodeEnd);
            if (end != null)
                told.End = new RaceToldEnd
                {
                    At = end.GetValue(KeyAt), Winners = List(end, KeyWinners), Players = List(end, KeyPlayers), Held = end.GetValue(KeyHeld),
                    IsSettled = end.GetValue(KeySettled) == bool.TrueString,
                };
            foreach (ConfigNode won in node.GetNodes(NodeWon))
            {
                if (won.HasValue(KeyAt))
                    told.Won[won.GetValue(KeyAt)] = won.GetValue(KeyWinners) ?? "";
            }
            ConfigNode reached = node.GetNode(NodeReached);
            if (reached == null)
                return told;
            told.Reached = CopyOf(null);
            foreach (ConfigNode player in reached.GetNodes(NodePlayer))
            {
                string id = player.GetValue(KeyId);
                foreach (string row in string.IsNullOrEmpty(id) ? new string[0] : List(player, KeyRows))
                    told.NoteReached(id, row);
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
            if (End != null)
            {
                ConfigNode end = node.AddNode(NodeEnd);
                end.AddValue(KeyAt, End.At);
                end.AddValue(KeyWinners, string.Join(",", End.Winners));
                end.AddValue(KeyPlayers, string.Join(",", End.Players));
                end.AddValue(KeyHeld, End.Held);
                if (End.IsSettled)
                    end.AddValue(KeySettled, bool.TrueString);
            }
            if (GoesOnTo != null)
                node.AddValue(KeyGoesOnTo, GoesOnTo);
            if (Offered != null)
                node.AddValue(KeyOffer, Offered);
            foreach (KeyValuePair<string, string> stage in Won)
            {
                ConfigNode won = node.AddNode(NodeWon);
                won.AddValue(KeyAt, stage.Key);
                won.AddValue(KeyWinners, stage.Value);
            }
            if (Reached != null)
            {
                ConfigNode reached = node.AddNode(NodeReached);
                foreach (KeyValuePair<string, HashSet<string>> known in Reached)
                {
                    ConfigNode player = reached.AddNode(NodePlayer);
                    player.AddValue(KeyId, known.Key);
                    player.AddValue(KeyRows, string.Join(",", known.Value));
                }
            }
            return node;
        }

        private static string[] List(ConfigNode node, string key)
        {
            string value = node.GetValue(key);
            return string.IsNullOrEmpty(value) ? new string[0] : value.Split(',');
        }
    }
}
