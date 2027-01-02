using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Reads a standing from the bytes of a <c>.pstd</c> file (design 6.1, 6.3). A standing is used
    /// whole or not at all: anything wrong in a part this build reads refuses the file, with one
    /// reason. Keys and blocks it does not know are passed over, and so are a loop and a number it cannot use. It never throws.
    ///
    /// <para>The last line proves the rest. A standing half arrived can read as a whole one with fewer
    /// flights, so a file that does not prove itself is still arriving, whatever it looks like.</para>
    /// </summary>
    internal static partial class StandingCodec
    {
        internal const int MaxBytes = 16 * 1024 * 1024;
        /// <summary>The most nodes in the file, of any block.</summary>
        internal const int MaxRows = 20000;
        /// <summary>Room for <see cref="MaxRows"/> rows of the longest kind; the text is checked before the rows are counted.</summary>
        internal const int MaxLines = MaxRows * 16;

        internal const string NodeStanding = "STANDING";
        internal const string KeySeq = "seq";
        internal const string KeyExportedRealTime = "exportedRealTime";
        internal const string KeyPrevSeq = "prevSeq";
        internal const string KeyPrevHash = "prevHash";
        internal const string KeyNote = "note";
        internal const string KeyLastByClock = "lastByClock";
        internal const string KeyFrontierUT = "frontierUT";
        internal const string KeySignature = "signature";
        internal const string NodeLook = "LOOK";
        internal const string NodeRecordings = "RECORDINGS";
        internal const string NodeRecording = "REC";
        internal const string NodeTool = "TOOL";
        internal const string NodeUncounted = "UNCOUNTED";
        internal const string NodeTrees = "TREES";
        internal const string NodeTree = "TREE";
        internal const string NodeMilestones = "MILESTONES";
        internal const string NodeMilestone = "M";
        internal const string NodeNames = "NAMES";
        internal const string NodeVesselName = "VESSEL";
        internal const string NodeMissionName = "MISSION";
        internal const string NodeDisclosure = "DISCLOSURE";
        internal const string NodeSaveMark = "SAVE_MARK";
        internal const string NodeDebugCompletion = "DEBUG_COMPLETION";
        internal const string KeyTestTooling = "testTooling";
        internal const string KeyContentDiffers = "contentDiffers";
        internal const string NodeSeen = "SEEN";
        internal const string NodeSeenRival = "RIVAL";
        internal const string KeyId = "id";
        internal const string KeyTree = "tree";
        internal const string KeyStartUT = "startUT";
        internal const string KeyEndUT = "endUT";
        internal const string KeyPrec = "prec";
        internal const string KeyGhost = "ghost";
        internal const string KeyRecordingFormatVersion = "recordingFormatVersion";
        internal const string KeyRecordingSchemaGeneration = "recordingSchemaGeneration";
        /// <summary>Written for a flight that begins at a launch alone.</summary>
        internal const string KeyLaunchSite = "launchSite";
        internal const string KeyHash = "hash";
        internal const string KeyProof = "proof";
        internal const string KeyKind = "kind";
        internal const string KeyDetail = "detail";
        internal const string KeyWhy = "why";
        internal const string KeyName = "name";
        internal const string KeyUT = "ut";
        internal const string KeyRecordingId = "recordingId";
        internal const string KeySince = "since";
        /// <summary>Written for a docking in orbit alone.</summary>
        internal const string KeyInOrbit = "inOrbit";
        internal const string NodeCoast = "COAST";
        internal const string NodeReached = "REACHED";
        internal const string KeyGravParameter = "gravParameter";
        internal const string KeySphereRadius = "sphereRadius";
        private const string KeySma = "sma", KeyEcc = "ecc", KeyInc = "inc", KeyLan = "lan", KeyArgPe = "argPe", KeyMna = "mna", KeyEpoch = "epoch";

        /// <summary>The file does not prove itself: it is half there, or somebody changed it.</summary>
        internal const string ReasonArriving = "still-arriving";
        /// <summary>Far more than its words take. It is split at every new board and read out in the window.</summary>
        internal const int MaxContentDiffers = 200;
        internal const string ReasonTooManyRows = "too-many-rows";
        /// <summary>Followed by the key: a number that is not finite.</summary>
        internal const string BadNumberPrefix = "bad-number:";
        /// <summary>Followed by the key: an id that may not name a file here.</summary>
        internal const string UnsafeIdPrefix = "unsafe-id:";
        /// <summary>Followed by the row's name: two rows with one id.</summary>
        internal const string DuplicatePrefix = "duplicate:";

        internal static bool TryRead(byte[] bytes, out Standing standing, out string reason)
        {
            standing = null;
            if (!ProvesItself(bytes))
                return Refuse(ReasonArriving, out reason);
            ConfigNode file;
            if (!RaceCfgText.TryParse(bytes, MaxLines, out file, out reason))
                return false;
            if (CountRows(file) > MaxRows)
            {
                reason = ReasonTooManyRows;
                return false;
            }
            ConfigNode node = file.GetNode(NodeStanding);
            var read = new Standing();
            if (node == null)
            {
                reason = RaceLinkCodec.MissingPrefix + NodeStanding;
                return false;
            }
            if (!TryReadHeader(node, read, out reason)
                || !TryReadLook(node, read, out reason)
                || !TryReadTrees(node, read, out reason)
                || !TryReadRecordings(node, read, out reason)
                || !TryReadMilestones(node, read, out reason)
                || !TryReadLeftovers(node, read, out reason)
                || !TryReadFlags(node, read, out reason)
                || !TryReadNames(node, NodeVesselName, read.VesselNames, out reason)
                || !TryReadNames(node, NodeMissionName, read.MissionNames, out reason)
                || !TryReadMarks(node.GetNode(NodeDisclosure), NodeSaveMark, KeyKind, KeyDetail, read.SaveMarks, out reason)
                || !TryReadDebugCompletions(node, read, out reason)
                || !TryReadSeen(node, read, out reason)
                || !TryReadStages(node, read, out reason))
            {
                // What a newer format may hold is not known here, so a value is not bad for it.
                if (read.FormatClass == RaceFormatClass.Newer)
                    reason = RaceLinkCodec.ReasonFormatNewer;
                return false;
            }
            ReadLoops(node, read);
            ReadStats(node, read);
            ConfigNode disclosure = node.GetNode(NodeDisclosure);
            read.Game.Mods = disclosure?.GetNode(RaceManifestCodec.NodeModList);
            read.Game.Difficulty = disclosure?.GetNode(RaceManifestCodec.NodeDifficulty);
            read.Game.TestTooling = disclosure?.GetValue(KeyTestTooling) == bool.TrueString;
            string differs = disclosure?.GetValue(KeyContentDiffers);
            if (differs?.Length > MaxContentDiffers)
                return Bad(KeyContentDiffers, out reason);
            read.Game.ContentDiffers = string.IsNullOrEmpty(differs) ? null : differs;
            standing = read;
            return true;
        }

        private static int CountRows(ConfigNode node)
        {
            int rows = 0;
            foreach (ConfigNode child in node.nodes)
                rows += 1 + CountRows(child);
            return rows;
        }

        private static bool TryReadHeader(ConfigNode node, Standing s, out string reason)
        {
            // First, so that nothing a newer format changed is judged by this one's rules unnamed.
            if (!RaceLinkCodec.TryReadInt(node, RaceManifestCodec.KeyRaceFormat, out s.RaceFormat, out reason))
                return false;
            s.FormatClass = Parsek.RaceFormat.Classify(s.RaceFormat, Parsek.RaceFormat.Current);
            if (s.FormatClass != RaceFormatClass.Current && s.FormatClass != RaceFormatClass.Newer)
            {
                reason = RaceLinkCodec.ReasonFormatOlder;
                return false;
            }
            string stamp;
            if (!RaceLinkCodec.TryReadInt(node, KeySeq, out s.Seq, out reason)
                || !RaceLinkCodec.TryReadString(node, RaceLinkCodec.KeyPlayerId, out s.PlayerId, out reason)
                || !RaceLinkCodec.TryReadString(node, KeyExportedRealTime, out stamp, out reason)
                || !TryReadNumber(node, KeyFrontierUT, out s.FrontierUT, out reason))
                return false;
            if (s.Seq < 1 || s.Seq > RaceFileNames.MaxSeq)
                return Bad(KeySeq, out reason);
            if (!RaceIds.IsPlayerId(s.PlayerId))
                return Refuse(UnsafeIdPrefix + RaceLinkCodec.KeyPlayerId, out reason);
            if (!RaceTimestamp.TryParse(stamp, out s.ExportedRealTime))
                return Bad(KeyExportedRealTime, out reason);
            string last = Optional(node, KeyLastByClock);
            DateTime lastByClock = default(DateTime);
            if (last != null && !RaceTimestamp.TryParse(last, out lastByClock))
                return Bad(KeyLastByClock, out reason);
            s.LastByClock = last != null ? lastByClock : (DateTime?)null;
            // Both or neither: a player's first standing names none before it.
            s.PrevHash = Optional(node, KeyPrevHash);
            if (Optional(node, KeyPrevSeq) != null
                && (!RaceLinkCodec.TryReadInt(node, KeyPrevSeq, out s.PrevSeq, out reason)
                    || s.PrevSeq < 1 || s.PrevSeq >= s.Seq))
                return Bad(KeyPrevSeq, out reason);
            if (s.PrevHash != null ? s.PrevSeq == 0 || !RaceHash.IsProof256(s.PrevHash) : s.PrevSeq != 0)
                return Bad(KeyPrevHash, out reason);
            s.ShareNote = Optional(node, KeyNote);
            s.Signature = Optional(node, KeySignature);
            return true;
        }

        private static bool TryReadLook(ConfigNode node, Standing s, out string reason)
        {
            ConfigNode look = node.GetNode(NodeLook);
            if (look == null)
                return Refuse(RaceLinkCodec.MissingPrefix + NodeLook, out reason);
            return RaceManifestCodec.TryReadPlayerName(look, out s.Look.DisplayName, out reason)
                && RaceManifestCodec.TryReadIndex(look, RaceManifestCodec.KeyLook, RaceSlots.LookCount, out s.Look.Look, out reason)
                && RaceManifestCodec.TryReadSuit(look, out s.Look.Suit, out reason)
                && RaceManifestCodec.TryReadIndex(look, RaceLinkCodec.KeySiteSlot, RaceSlots.SeatCount, out s.Look.SiteSlot, out reason);
        }

        private static bool TryReadTrees(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode row in Rows(node.GetNode(NodeTrees), NodeTree))
            {
                var tree = new StandingTree();
                if (!TryReadId(row, KeyId, out tree.Id, out reason)
                    || !TryReadHash(row, KeyHash, RaceHash.IsName64, out tree.Hash, out reason)
                    || !TryReadHash(row, KeyProof, RaceHash.IsProof256, out tree.Proof, out reason))
                    return false;
                if (!ids.Add(tree.Id))
                    return Refuse(DuplicatePrefix + NodeTree, out reason);
                s.Trees.Add(tree);
            }
            return true;
        }

        private static bool TryReadRecordings(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode row in Rows(node.GetNode(NodeRecordings), NodeRecording))
            {
                var rec = new StandingRecording();
                if (!TryReadId(row, KeyId, out rec.Id, out reason)
                    || !TryReadId(row, KeyTree, out rec.TreeId, out reason)
                    || !TryReadNumber(row, KeyStartUT, out rec.StartUT, out reason)
                    || !TryReadNumber(row, KeyEndUT, out rec.EndUT, out reason)
                    || !TryReadHash(row, KeyPrec, RaceHash.IsName64, out rec.Prec, out reason)
                    || (Optional(row, KeyGhost) != null
                        && !TryReadHash(row, KeyGhost, RaceHash.IsName64, out rec.Ghost, out reason))
                    || !RaceLinkCodec.TryReadInt(row, KeyRecordingFormatVersion, out rec.FormatVersion, out reason)
                    || !RaceLinkCodec.TryReadInt(row, KeyRecordingSchemaGeneration, out rec.SchemaGeneration, out reason)
                    || !TryReadMarks(row, NodeTool, KeyKind, KeyDetail, rec.Tools, out reason)
                    || !TryReadMarks(row, NodeUncounted, KeyWhy, KeyName, rec.Uncounted, out reason))
                    return false;
                rec.LaunchSite = Optional(row, KeyLaunchSite);
                if (!ids.Add(rec.Id))
                    return Refuse(DuplicatePrefix + NodeRecording, out reason);
                s.Recordings.Add(rec);
            }
            return true;
        }

        private static bool TryReadMilestones(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            var dates = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode row in Rows(node.GetNode(NodeMilestones), NodeMilestone))
            {
                StandingMilestone milestone;
                if (!TryReadMilestone(row, out milestone, out reason))
                    return false;
                if (milestone.Since < 1 || milestone.Since > s.Seq)
                    return Bad(KeySince, out reason);
                if (!dates.Add(MilestoneTable.DateOf(milestone)))
                    return Refuse(DuplicatePrefix + NodeMilestone, out reason);
                s.Milestones.Add(milestone);
            }
            return true;
        }

        internal static bool TryReadMilestone(ConfigNode row, out StandingMilestone milestone, out string reason)
        {
            milestone = new StandingMilestone { RecordingId = "", InOrbit = row.GetValue(KeyInOrbit) == bool.TrueString };
            return RaceLinkCodec.TryReadString(row, KeyId, out milestone.MilestoneId, out reason)
                && TryReadNumber(row, KeyUT, out milestone.UT, out reason)
                && RaceLinkCodec.TryReadInt(row, KeySince, out milestone.Since, out reason)
                && (Optional(row, KeyRecordingId) == null || TryReadId(row, KeyRecordingId, out milestone.RecordingId, out reason))
                && (row.GetNode(NodeCoast) == null || TryReadCoast(row.GetNode(NodeCoast), out milestone.Coast, out reason));
        }

        private static bool TryReadCoast(ConfigNode row, out CoastToBody coast, out string reason)
        {
            coast = null;
            double gravParameter, sphereRadius;
            OrbitSegment ship, body;
            ConfigNode reached = row.GetNode(NodeReached);
            if (reached == null)
                return Refuse(RaceLinkCodec.MissingPrefix + NodeReached, out reason);
            if (!TryReadNumber(row, KeyGravParameter, out gravParameter, out reason) || !TryReadOrbit(row, out ship, out reason)
                || !TryReadNumber(reached, KeySphereRadius, out sphereRadius, out reason) || !TryReadOrbit(reached, out body, out reason))
                return false;
            coast = new CoastToBody(ship, body, gravParameter, sphereRadius);
            return true;
        }

        private static bool TryReadOrbit(ConfigNode row, out OrbitSegment orbit, out string reason)
        {
            orbit = new OrbitSegment();
            return RaceLinkCodec.TryReadString(row, KeyBody, out orbit.bodyName, out reason)
                && TryReadNumber(row, KeySma, out orbit.semiMajorAxis, out reason)
                && TryReadNumber(row, KeyEcc, out orbit.eccentricity, out reason)
                && TryReadNumber(row, KeyInc, out orbit.inclination, out reason)
                && TryReadNumber(row, KeyLan, out orbit.longitudeOfAscendingNode, out reason)
                && TryReadNumber(row, KeyArgPe, out orbit.argumentOfPeriapsis, out reason)
                && TryReadNumber(row, KeyMna, out orbit.meanAnomalyAtEpoch, out reason)
                && TryReadNumber(row, KeyEpoch, out orbit.epoch, out reason);
        }

        private static bool TryReadNames(ConfigNode node, string rowName, Dictionary<string, string> names, out string reason)
        {
            reason = null;
            foreach (ConfigNode row in Rows(node.GetNode(NodeNames), rowName))
            {
                string id;
                if (!TryReadId(row, KeyId, out id, out reason))
                    return false;
                names[id] = row.GetValue(KeyName) ?? "";
            }
            return true;
        }

        private static bool TryReadMarks(ConfigNode parent, string rowName, string kindKey, string detailKey,
            List<StandingMark> marks, out string reason)
        {
            reason = null;
            foreach (ConfigNode row in Rows(parent, rowName))
            {
                var mark = new StandingMark { Detail = Optional(row, detailKey) };
                if (!RaceLinkCodec.TryReadString(row, kindKey, out mark.MarkKind, out reason)
                    || !TryReadNumber(row, KeyUT, out mark.UT, out reason))
                    return false;
                marks.Add(mark);
            }
            return true;
        }

        private static bool TryReadDebugCompletions(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            foreach (ConfigNode row in Rows(node.GetNode(NodeDisclosure), NodeDebugCompletion))
            {
                var completion = new StandingDebugCompletion();
                if (!RaceLinkCodec.TryReadString(row, KeyId, out completion.MilestoneId, out reason)
                    || !TryReadNumber(row, KeyUT, out completion.UT, out reason))
                    return false;
                s.DebugCompletions.Add(completion);
            }
            return true;
        }

        private static bool TryReadSeen(ConfigNode node, Standing s, out string reason)
        {
            reason = null;
            foreach (ConfigNode row in Rows(node.GetNode(NodeSeen), NodeSeenRival))
            {
                string id, proof;
                int seq;
                if (!RaceLinkCodec.TryReadString(row, RaceLinkCodec.KeyPlayerId, out id, out reason)
                    || !RaceLinkCodec.TryReadInt(row, KeySeq, out seq, out reason)
                    || !TryReadHash(row, KeyHash, RaceHash.IsProof256, out proof, out reason))
                    return false;
                // Nobody is his own rival.
                if (!RaceIds.IsPlayerId(id) || id == s.PlayerId)
                    return Refuse(UnsafeIdPrefix + RaceLinkCodec.KeyPlayerId, out reason);
                if (seq < 1 || seq > RaceFileNames.MaxSeq)
                    return Bad(KeySeq, out reason);
                if (s.Seen.ContainsKey(id))
                    return Refuse(DuplicatePrefix + NodeSeenRival, out reason);
                s.Seen.Add(id, seq);
                s.SeenProofs.Add(id, proof);
            }
            return true;
        }

        private static ConfigNode[] Rows(ConfigNode block, string rowName)
        {
            return block != null ? block.GetNodes(rowName) : new ConfigNode[0];
        }

        private static bool TryReadId(ConfigNode node, string key, out string id, out string reason)
        {
            return RaceLinkCodec.TryReadString(node, key, out id, out reason)
                && (RaceFileNames.IsSafeSharedId(id) || Refuse(UnsafeIdPrefix + key, out reason));
        }

        private static bool TryReadHash(ConfigNode node, string key, Func<string, bool> isHash, out string hash, out string reason)
        {
            return RaceLinkCodec.TryReadString(node, key, out hash, out reason)
                && (isHash(hash) || Bad(key, out reason));
        }

        private static bool TryReadNumber(ConfigNode node, string key, out double value, out string reason)
        {
            value = 0;
            string text;
            if (!RaceLinkCodec.TryReadString(node, key, out text, out reason))
                return false;
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                return Bad(key, out reason);
            return !double.IsNaN(value) && !double.IsInfinity(value) || Refuse(BadNumberPrefix + key, out reason);
        }

        private static string Optional(ConfigNode node, string key)
        {
            string text = node.GetValue(key);
            return string.IsNullOrEmpty(text) ? null : text;
        }

        private static bool Bad(string key, out string reason)
        {
            return Refuse(RaceLinkCodec.BadValuePrefix + key, out reason);
        }

        private static bool Refuse(string why, out string reason)
        {
            reason = why;
            return false;
        }
    }
}
