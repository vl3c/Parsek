using System;
using System.Collections.Generic;

namespace Parsek
{
    // What a standing says of the ends of the game (design 6.1, 7.10): what counts for its player at the last one, that the
    // player chose another stage, the extensions, and that the player stopped. All of it is left out of a standing that has nothing to say of it.
    internal static partial class StandingCodec
    {
        internal const string KeyStopped = "stopped";
        internal const string NodeCounts = "COUNTS";
        internal const string NodeNext = "NEXT";
        internal const string NodeStages = "STAGES";
        internal const string NodeStage = "STAGE";
        internal const string NodeCounted = "COUNTED";
        internal const string KeyTo = "to";
        internal const string KeyBy = "by";
        internal const string KeyMadeAt = "madeAt";
        /// <summary>The game's line and the one its player adds; each with who counts and that player.</summary>
        internal const int MaxStages = RaceStages.MostExtensions + 1, MaxCounted = RaceStages.MostCounted + 1;

        private static bool TryReadStages(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            s.Stopped = node.GetValue(KeyStopped) == bool.TrueString;
            ConfigNode counts = node.GetNode(NodeCounts);
            if (counts != null)
            {
                s.Counts = new StandingCounts();
                if (!TryReadStamp(counts, KeyAt, out s.Counts.At, out reason)
                    || Optional(counts, KeySeq) != null && !TryReadShare(counts, out s.Counts.Share, out reason))
                    return false;
                // It is an older one of the same player.
                if (s.Counts.Share.Seq >= s.Seq)
                    return Bad(KeySeq, out reason);
            }
            ConfigNode next = node.GetNode(NodeNext);
            if (next != null)
            {
                s.Next = new StageChoice();
                if (!TryReadEnds(next, out s.Next.From, out s.Next.To, out reason))
                    return false;
            }
            foreach (ConfigNode child in Rows(node.GetNode(NodeStages), NodeStage))
            {
                if (s.Stages.Count == MaxStages)
                    return Refuse(ReasonTooManyRows, out reason);
                var row = new StageRow();
                if (!TryReadEnds(child, out row.From, out row.To, out reason)
                    || !TryReadStamp(child, KeyMadeAt, out row.MadeAt, out reason) || !TryReadPlayer(child, KeyBy, out row.By, out reason))
                    return false;
                foreach (ConfigNode counted in child.GetNodes(NodeCounted))
                {
                    string id;
                    CountingShare share;
                    if (!TryReadPlayer(counted, RaceLinkCodec.KeyPlayerId, out id, out reason) || !TryReadShare(counted, out share, out reason))
                        return false;
                    if (row.Counted.ContainsKey(id))
                        return Refuse(DuplicatePrefix + NodeCounted, out reason);
                    if (row.Counted.Count == MaxCounted)
                        return Refuse(ReasonTooManyRows, out reason);
                    row.Counted.Add(id, share);
                }
                s.Stages.Add(row);
            }
            return true;
        }

        private static bool TryReadEnds(ConfigNode node, out DateTime from, out DateTime to, out string reason)
        {
            to = default(DateTime);
            return TryReadStamp(node, KeyFrom, out from, out reason) && TryReadStamp(node, KeyTo, out to, out reason) && (to > from || Bad(KeyTo, out reason));
        }

        private static bool TryReadStamp(ConfigNode node, string key, out DateTime utc, out string reason)
        {
            string text;
            utc = default(DateTime);
            return RaceLinkCodec.TryReadString(node, key, out text, out reason) && (RaceTimestamp.TryParse(text, out utc) || Bad(key, out reason));
        }

        private static bool TryReadPlayer(ConfigNode node, string key, out string id, out string reason)
        {
            return RaceLinkCodec.TryReadString(node, key, out id, out reason) && (RaceIds.IsPlayerId(id) || Refuse(UnsafeIdPrefix + key, out reason));
        }

        private static bool TryReadShare(ConfigNode node, out CountingShare share, out string reason)
        {
            share = new CountingShare();
            return RaceLinkCodec.TryReadInt(node, KeySeq, out share.Seq, out reason)
                && (share.Seq >= 1 && share.Seq <= RaceFileNames.MaxSeq || Bad(KeySeq, out reason))
                && TryReadHash(node, KeyProof, RaceHash.IsProof256, out share.Proof, out reason);
        }

        private static void AddStages(ConfigNode node, Standing s)
        {
            if (s.Stopped)
                node.AddValue(KeyStopped, bool.TrueString);
            if (s.Counts != null)
            {
                ConfigNode counts = node.AddNode(NodeCounts);
                counts.AddValue(KeyAt, RaceTimestamp.Format(s.Counts.At));
                if (s.Counts.Share.Seq != 0)
                    AddShare(counts, s.Counts.Share);
            }
            if (s.Next != null)
            {
                ConfigNode next = node.AddNode(NodeNext);
                next.AddValue(KeyFrom, RaceTimestamp.Format(s.Next.From));
                next.AddValue(KeyTo, RaceTimestamp.Format(s.Next.To));
            }
            if (s.Stages.Count == 0)
                return;
            ConfigNode stages = node.AddNode(NodeStages);
            foreach (StageRow row in s.Stages)
            {
                ConfigNode stage = stages.AddNode(NodeStage);
                stage.AddValue(KeyFrom, RaceTimestamp.Format(row.From));
                stage.AddValue(KeyTo, RaceTimestamp.Format(row.To));
                stage.AddValue(KeyBy, row.By);
                stage.AddValue(KeyMadeAt, RaceTimestamp.Format(row.MadeAt));
                foreach (KeyValuePair<string, CountingShare> counted in row.Counted)
                {
                    ConfigNode player = stage.AddNode(NodeCounted);
                    player.AddValue(RaceLinkCodec.KeyPlayerId, counted.Key);
                    AddShare(player, counted.Value);
                }
            }
        }

        private static void AddShare(ConfigNode row, CountingShare share)
        {
            row.AddValue(KeySeq, Number(share.Seq));
            row.AddValue(KeyProof, share.Proof);
        }
    }
}
