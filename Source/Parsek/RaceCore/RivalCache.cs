using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Reads what this PC keeps of the rivals (<c>rivals/</c>, design 6.3), with no shared folder at
    /// hand: a scene load has nothing else to ask. The import puts a standing there only when it is
    /// whole and every file it names was in the shared folder, so the newest one that was not refused is in
    /// effect. It writes nothing, and no content of the folder stops it.
    /// </summary>
    internal static class RivalCache
    {
        internal const int IndexVersion = 1;
        internal const string KeyIndexVersion = "indexVersion";
        internal const string NodeRival = "RIVAL";
        /// <summary>The rival's folder under <c>rivals/</c>, a <see cref="RaceIds.ShortId"/>.</summary>
        internal const string KeyFolder = "folder";

        /// <summary>
        /// In <c>witness.cfg</c>: a standing that is not used, by its number and the proof of its bytes,
        /// with the reason that is the player's mark. Other bytes under the number are judged anew.
        /// </summary>
        internal const string NodeRefused = "REFUSED";
        internal const string KeyReason = "reason";

        internal const string ReasonOtherVersion = "other-version";
        internal const string ReasonBadRow = "bad-row";

        private const string LogTag = "RivalStore";

        private struct RefusedStanding
        {
            internal int Seq;
            internal string Proof;
            internal string Reason;
        }

        /// <summary>
        /// One verdict per rival of <c>rivals/index.cfg</c>, in its order. A rival of whom nothing has
        /// arrived whole and nothing was refused has <see cref="RivalStandingOutcome.KeptPrevious"/>
        /// without a standing. A file that is damaged on this PC is passed over and logged; that is
        /// no fault of the rival, so it leaves no mark.
        /// </summary>
        internal static List<RivalStandingVerdict> ReadVerdicts(IRaceFolder folder)
        {
            var verdicts = new List<RivalStandingVerdict>();
            var passedOver = new List<string>();
            foreach (KeyValuePair<string, string> rival in ReadIndex(folder, passedOver))
                verdicts.Add(ReadRival(folder, rival.Key, RacePaths.RivalFolder(rival.Value), passedOver));
            if (passedOver.Count > 0)
                ParsekLog.Warn(LogTag, "rival cache: passed over " + passedOver.Count.ToString(CultureInfo.InvariantCulture)
                    + " files: " + string.Join(" ", passedOver.GetRange(0, Math.Min(10, passedOver.Count)).ToArray()));
            return verdicts;
        }

        /// <summary>Player ids with their folder's name.</summary>
        private static List<KeyValuePair<string, string>> ReadIndex(IRaceFolder folder, List<string> passedOver)
        {
            var rivals = new List<KeyValuePair<string, string>>();
            ConfigNode node;
            int version;
            string reason;
            if (!TryReadCfg(folder, RacePaths.RivalIndex, RaceCfgText.MaxBytes, RaceCfgText.MaxLines, out node, passedOver))
                return rivals;
            if (!RaceLinkCodec.TryReadInt(node, KeyIndexVersion, out version, out reason) || version != IndexVersion)
            {
                passedOver.Add(RacePaths.RivalIndex + ":" + (reason ?? ReasonOtherVersion));
                return rivals;
            }
            var taken = new HashSet<string>(StringComparer.Ordinal);
            foreach (ConfigNode row in node.GetNodes(NodeRival))
            {
                string id = row.GetValue(RaceLinkCodec.KeyPlayerId), name = row.GetValue(KeyFolder);
                // The start of a player id cannot leave the folder it is put in.
                if (!RaceIds.IsPlayerId(id) || name == null || name.Length < RaceIds.ShortLength
                    || !id.StartsWith(name, StringComparison.Ordinal) || !taken.Add(id) || !taken.Add(name))
                    passedOver.Add(RacePaths.RivalIndex + ":" + ReasonBadRow);
                else
                    rivals.Add(new KeyValuePair<string, string>(id, name));
            }
            return rivals;
        }

        private static RivalStandingVerdict ReadRival(IRaceFolder folder, string playerId, string rival, List<string> passedOver)
        {
            var verdict = new RivalStandingVerdict
            {
                PlayerId = playerId,
                CacheDir = rival,
                Outcome = RivalStandingOutcome.KeptPrevious,
                Manifest = ReadManifest(folder, playerId, rival, passedOver),
                Marks = new List<string>(),
                Disagreements = new List<string>(),
            };
            List<RefusedStanding> refused = ReadRefusals(folder, rival, passedOver);
            List<int> seqs = ListStandings(folder, rival, passedOver);
            bool newerFormat = false;
            for (int i = seqs.Count - 1; i >= 0 && verdict.Shared == null; i--)
            {
                string path = RacePaths.RivalStandings(rival) + "/" + RaceFileNames.Standing(seqs[i]), reason;
                byte[] bytes;
                Standing standing = null;
                if (folder.TryRead(path, StandingCodec.MaxBytes, out bytes, out reason))
                {
                    if (IsRefused(refused, seqs[i], bytes))
                        continue;
                    if (StandingCodec.TryRead(bytes, out standing, out reason))
                        reason = standing.PlayerId != playerId ? OwnMirror.ReasonOtherPlayer
                            : standing.Seq != seqs[i] ? OwnMirror.ReasonOtherSeq
                            : standing.FormatClass == RaceFormatClass.Newer ? RaceLinkCodec.ReasonFormatNewer : null;
                }
                if (reason == RaceLinkCodec.ReasonFormatNewer)
                    newerFormat = true;
                else if (reason != null)
                    passedOver.Add(path + ":" + reason);
                else
                    verdict.Shared = Cleaned(standing);
            }

            verdict.AppliedSeq = verdict.Shared?.Seq ?? 0;
            // Every row that is there marks the player, whatever its number: an old standing whose bytes were
            // changed is refused while the good copy of it here stays in effect. Whoever writes the rows
            // takes one away when it is settled.
            foreach (RefusedStanding row in refused)
                if (!verdict.Marks.Contains(row.Reason))
                    verdict.Marks.Add(row.Reason);
            if (newerFormat)
                verdict.Outcome = RivalStandingOutcome.NewerFormat;
            else if (verdict.Shared == null)
                verdict.Outcome = verdict.Marks.Count > 0 ? RivalStandingOutcome.Refused : RivalStandingOutcome.KeptPrevious;
            else if (verdict.Marks.Count == 0 && verdict.AppliedSeq == seqs[seqs.Count - 1])
                verdict.Outcome = RivalStandingOutcome.Applied;
            if (verdict.Shared != null)
                CountFiles(folder, ref verdict);
            return verdict;
        }

        private static bool IsRefused(List<RefusedStanding> refused, int seq, byte[] bytes)
        {
            List<RefusedStanding> rows = refused.FindAll(r => r.Seq == seq);
            if (rows.Count == 0)
                return false;
            string proof = RaceHash.Proof256(bytes);
            return rows.Exists(r => r.Proof == proof);
        }

        private static List<RefusedStanding> ReadRefusals(IRaceFolder folder, string rival, List<string> passedOver)
        {
            var refused = new List<RefusedStanding>();
            string path = rival + "/" + RacePaths.WitnessFileName, reason;
            ConfigNode node;
            if (!TryReadCfg(folder, path, StandingCodec.MaxBytes, StandingCodec.MaxLines, out node, passedOver))
                return refused;
            foreach (ConfigNode row in node.GetNodes(NodeRefused))
            {
                var refusal = new RefusedStanding { Proof = row.GetValue(StandingCodec.KeyProof), Reason = row.GetValue(KeyReason) };
                if (!RaceLinkCodec.TryReadInt(row, StandingCodec.KeySeq, out refusal.Seq, out reason)
                    || !RaceHash.IsProof256(refusal.Proof) || string.IsNullOrEmpty(refusal.Reason))
                    passedOver.Add(path + ":" + ReasonBadRow);
                else
                    refused.Add(refusal);
            }
            return refused;
        }

        /// <summary>The numbers of the standings there are, the lowest first.</summary>
        private static List<int> ListStandings(IRaceFolder folder, string rival, List<string> passedOver)
        {
            var seqs = new List<int>();
            string[] names;
            string reason, directory = RacePaths.RivalStandings(rival);
            if (!folder.TryList(directory, OwnMirror.MaxEntries, out names, out reason))
            {
                if (reason != RaceReadReasons.NotFound)
                    passedOver.Add(directory + ":" + reason);
                return seqs;
            }
            foreach (string name in names)
            {
                RaceFileName file;
                if (RaceFileNames.TryParse(name, out file, out _) && file.FileKind == RaceFileKind.Standing)
                    seqs.Add(file.Seq);
            }
            seqs.Sort();
            return seqs;
        }

        private static PlayerManifest ReadManifest(IRaceFolder folder, string playerId, string rival, List<string> passedOver)
        {
            ConfigNode node;
            PlayerManifest player;
            string path = rival + "/" + RaceManifestCodec.PlayerFileName, reason;
            if (!TryReadCfg(folder, path, RaceCfgText.MaxBytes, RaceCfgText.MaxLines, out node, passedOver))
                return null;
            if (RaceManifestCodec.TryReadPlayer(node, out player, out reason) && player.PlayerId == playerId)
                return player.AsNow(RaceText.CleanName(player.DisplayName), player.Look, player.SiteSlot, player.HasShared, player.HasFlown);
            passedOver.Add(path + ":" + (reason ?? OwnMirror.ReasonOtherPlayer));
            return null;
        }

        /// <summary>
        /// Everything another player wrote that ends up on the screen, made safe to show. The one place
        /// for it: whoever reads a verdict has clean names.
        /// </summary>
        private static Standing Cleaned(Standing standing)
        {
            standing.Look.DisplayName = RaceText.CleanName(standing.Look.DisplayName);
            CleanAll(standing.VesselNames);
            CleanAll(standing.MissionNames);
            return standing;
        }

        private static void CleanAll(Dictionary<string, string> names)
        {
            foreach (string id in new List<string>(names.Keys))
            {
                // An empty one is no name of its own; its reader takes the recorded one.
                if (names[id].Length > 0)
                    names[id] = RaceText.Clean(names[id], RaceText.MaxVesselNameLength, 1);
            }
        }

        private static void CountFiles(IRaceFolder folder, ref RivalStandingVerdict verdict)
        {
            RivalPayloadFiles here = RivalPayloadFiles.List(folder, verdict.CacheDir);
            foreach (StandingTree tree in verdict.Shared.Trees)
                Count(here.HasTree(tree), ref verdict);
            foreach (StandingRecording rec in verdict.Shared.Recordings)
            {
                Count(here.HasTrajectory(rec), ref verdict);
                if (rec.Ghost != null)
                    Count(here.HasGhost(rec), ref verdict);
            }
        }

        private static void Count(bool isHere, ref RivalStandingVerdict verdict)
        {
            verdict.FilesTotal++;
            if (isHere)
                verdict.FilesDone++;
        }

        /// <summary>False when the file is not there, which is no fault, or is damaged, which is noted.</summary>
        private static bool TryReadCfg(IRaceFolder folder, string path, int maxBytes, int maxLines, out ConfigNode node, List<string> passedOver)
        {
            byte[] bytes;
            string reason;
            node = null;
            if (folder.TryRead(path, maxBytes, out bytes, out reason) && RaceCfgText.TryParse(bytes, maxLines, out node, out reason))
                return true;
            if (reason != RaceReadReasons.NotFound)
                passedOver.Add(path + ":" + reason);
            return false;
        }
    }

    /// <summary>
    /// Which files of a rival's flights are on this PC, by one listing of their folder: hundreds of
    /// flights are asked for at a scene load, and none of their files is opened for it.
    /// </summary>
    internal sealed class RivalPayloadFiles
    {
        /// <summary>Two files for every version of every flight a rival shared, until they are pruned.</summary>
        internal const int MaxEntries = 100000;

        private readonly HashSet<string> payload, trees;

        private RivalPayloadFiles(HashSet<string> payload, HashSet<string> trees)
        {
            this.payload = payload;
            this.trees = trees;
        }

        /// <param name="rival"><see cref="RivalStandingVerdict.CacheDir"/>.</param>
        internal static RivalPayloadFiles List(IRaceFolder folder, string rival)
        {
            return new RivalPayloadFiles(NamesIn(folder, RacePaths.RivalPayload(rival)), NamesIn(folder, RacePaths.RivalTrees(rival)));
        }

        internal static string NameOf(StandingTree tree)
        {
            return RaceFileNames.Payload(tree.Id, tree.Hash, RaceFileNames.TreeSuffix);
        }

        internal static string TrajectoryOf(StandingRecording rec)
        {
            return RaceFileNames.Payload(rec.Id, rec.Prec, RaceFileNames.TrajectorySuffix);
        }

        internal static string GhostOf(StandingRecording rec)
        {
            return RaceFileNames.Payload(rec.Id, rec.Ghost, RaceFileNames.GhostSuffix);
        }

        internal bool HasTree(StandingTree tree)
        {
            return trees.Contains(NameOf(tree));
        }

        internal bool HasTrajectory(StandingRecording rec)
        {
            return payload.Contains(TrajectoryOf(rec));
        }

        /// <summary>False too for a flight whose standing names no ghost: it cannot be drawn.</summary>
        internal bool HasGhost(StandingRecording rec)
        {
            return rec.Ghost != null && payload.Contains(GhostOf(rec));
        }

        private static HashSet<string> NamesIn(IRaceFolder folder, string directory)
        {
            string[] names;
            string reason;
            if (!folder.TryList(directory, MaxEntries, out names, out reason) && reason != RaceReadReasons.NotFound)
                ParsekLog.Warn("RivalStore", "rival cache: cannot list " + directory + ": " + reason);
            return new HashSet<string>(names ?? new string[0], StringComparer.Ordinal);
        }
    }
}
