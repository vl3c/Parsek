using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    // The writing half, the line that proves a file, and what two standings are compared by.
    internal static partial class StandingCodec
    {
        /// <summary>
        /// What begins the last line. It is a comment to every reader of a cfg, stock's included. After
        /// it stand the number of bytes before the line and their SHA-256.
        /// </summary>
        internal const string ProofLinePrefix = "// parsek-proof ";

        /// <summary>
        /// The file of a standing, in the race's own format: a race keeps the one it was made with,
        /// whatever later one a build knows. The build that raises <see cref="RaceFormat.Current"/> keeps
        /// this as the writer of format 1. One standing has one text on every PC.
        /// </summary>
        internal static byte[] Write(Standing s, int raceFormat)
        {
            var file = new ConfigNode();
            ConfigNode node = file.AddNode(NodeStanding);
            node.AddValue(RaceManifestCodec.KeyRaceFormat, Number(raceFormat));
            node.AddValue(KeySeq, Number(s.Seq));
            node.AddValue(RaceLinkCodec.KeyPlayerId, s.PlayerId);
            node.AddValue(KeyExportedRealTime, RaceTimestamp.Format(s.ExportedRealTime));
            if (s.LastByClock.HasValue)
                node.AddValue(KeyLastByClock, RaceTimestamp.Format(s.LastByClock.Value));
            if (s.PrevSeq != 0)
            {
                node.AddValue(KeyPrevSeq, Number(s.PrevSeq));
                node.AddValue(KeyPrevHash, s.PrevHash);
            }
            AddIfSet(node, KeyNote, s.ShareNote);
            AddIfSet(node, KeySignature, s.Signature);
            AddPublicState(node, s, true);
            AddSeen(node, s);
            return WithProof(Encoding.UTF8.GetBytes(RaceCfgText.Text(file, "\n")));
        }

        /// <summary>
        /// One SHA-256 over what a standing says of its player, so that an unchanged state is not shared
        /// again (design 7.5). Not in it is what differs between two standings of one state: the number,
        /// the stamp, the chain, the note, since when a date is shared, what was seen of the others and the numbers that a rival's
        /// doing changes.
        ///
        /// <para>Taken of standings that were read, never of one still to be written: reading trims
        /// a name, and a state that reads back otherwise than it was made would be shared anew each time.</para>
        /// </summary>
        internal static string Digest(Standing s)
        {
            var node = new ConfigNode();
            AddPublicState(node, s, false);
            return RaceHash.Proof256(Encoding.UTF8.GetBytes(RaceCfgText.Text(node, "\n")));
        }

        internal static byte[] WithProof(byte[] text)
        {
            byte[] line = ProofLine(text, text.Length);
            var file = new byte[text.Length + line.Length];
            Buffer.BlockCopy(text, 0, file, 0, text.Length);
            Buffer.BlockCopy(line, 0, file, text.Length, line.Length);
            return file;
        }

        private static byte[] ProofLine(byte[] bytes, int count)
        {
            return Encoding.UTF8.GetBytes(ProofLinePrefix + Number(count) + " " + RaceHash.Proof256(bytes, count) + "\n");
        }

        /// <summary>Whether the file ends with the one line that proves everything before it.</summary>
        private static bool ProvesItself(byte[] bytes)
        {
            // The lengths are asked first: they cost nothing, and most files that are no standing fail here.
            int shortest = ProofLinePrefix.Length + RaceHash.ProofLength;
            if (bytes == null || bytes.Length <= shortest)
                return false;
            int start = Array.LastIndexOf(bytes, (byte)'\n', bytes.Length - 2) + 1;
            if (bytes.Length - start <= shortest)
                return false;
            byte[] line = ProofLine(bytes, start);
            if (bytes.Length - start != line.Length)
                return false;
            for (int i = 0; i < line.Length; i++)
            {
                if (bytes[start + i] != line[i])
                    return false;
            }
            return true;
        }

        /// <summary>Everything a standing says of its player. A block a later task adds goes here.</summary>
        private static void AddPublicState(ConfigNode node, Standing s, bool withSince)
        {
            node.AddValue(KeyFrontierUT, Number(s.FrontierUT));
            AddStages(node, s);
            ConfigNode look = node.AddNode(NodeLook);
            look.AddValue(RaceManifestCodec.KeyDisplayName, s.Look.DisplayName);
            look.AddValue(RaceManifestCodec.KeyLook, Number(s.Look.Look));
            RaceManifestCodec.WriteSuit(look, s.Look.Look, s.Look.Wears);
            look.AddValue(RaceLinkCodec.KeySiteSlot, Number(s.Look.SiteSlot));
            ConfigNode recordings = node.AddNode(NodeRecordings);
            foreach (StandingRecording rec in s.Recordings)
            {
                ConfigNode row = recordings.AddNode(NodeRecording);
                row.AddValue(KeyId, rec.Id);
                row.AddValue(KeyTree, rec.TreeId);
                row.AddValue(KeyStartUT, Number(rec.StartUT));
                row.AddValue(KeyEndUT, Number(rec.EndUT));
                row.AddValue(KeyPrec, rec.Prec);
                AddIfSet(row, KeyGhost, rec.Ghost);
                row.AddValue(KeyRecordingFormatVersion, Number(rec.FormatVersion));
                row.AddValue(KeyRecordingSchemaGeneration, Number(rec.SchemaGeneration));
                AddIfSet(row, KeyLaunchSite, rec.LaunchSite);
                AddMarks(row, NodeTool, KeyKind, KeyDetail, rec.Tools);
                AddMarks(row, NodeUncounted, KeyWhy, KeyName, rec.Uncounted);
            }
            ConfigNode trees = node.AddNode(NodeTrees);
            foreach (StandingTree tree in s.Trees)
            {
                ConfigNode row = trees.AddNode(NodeTree);
                row.AddValue(KeyId, tree.Id);
                row.AddValue(KeyHash, tree.Hash);
                row.AddValue(KeyProof, tree.Proof);
            }
            if (s.Milestones.Count > 0)
            {
                ConfigNode milestones = node.AddNode(NodeMilestones);
                foreach (StandingMilestone milestone in s.Milestones)
                    WriteMilestone(milestones.AddNode(NodeMilestone), milestone, withSince);
            }
            AddStands(node, s);
            AddLoops(node, s.Loops);
            AddStats(node, s.Stats, withSince ? null : (Func<string, bool>)StatTable.IsNoNews);
            ConfigNode names = node.AddNode(NodeNames);
            AddNames(names, NodeVesselName, s.VesselNames);
            AddNames(names, NodeMissionName, s.MissionNames);
            ConfigNode disclosure = new ConfigNode(NodeDisclosure);
            s.Game.Mods?.CopyTo(disclosure.AddNode(RaceManifestCodec.NodeModList));
            s.Game.Difficulty?.CopyTo(disclosure.AddNode(RaceManifestCodec.NodeDifficulty));
            AddMarks(disclosure, NodeSaveMark, KeyKind, KeyDetail, s.SaveMarks);
            foreach (StandingDebugCompletion completion in s.DebugCompletions)
            {
                ConfigNode row = disclosure.AddNode(NodeDebugCompletion);
                row.AddValue(KeyId, completion.MilestoneId);
                row.AddValue(KeyUT, Number(completion.UT));
            }
            if (s.Game.TestTooling)
                disclosure.AddValue(KeyTestTooling, bool.TrueString);
            if (!string.IsNullOrEmpty(s.Game.ContentDiffers))
                disclosure.AddValue(KeyContentDiffers, s.Game.ContentDiffers);
            if (disclosure.nodes.Count + disclosure.values.Count > 0)
                node.AddNode(disclosure);
        }

        internal static void WriteMilestone(ConfigNode row, StandingMilestone milestone, bool withSince = true)
        {
            row.AddValue(KeyId, milestone.MilestoneId);
            row.AddValue(KeyUT, Number(milestone.UT));
            AddIfSet(row, KeyRecordingId, string.IsNullOrEmpty(milestone.RecordingId) ? null : milestone.RecordingId);
            if (withSince)
                row.AddValue(KeySince, Number(milestone.Since));
            if (milestone.InOrbit)
                row.AddValue(KeyInOrbit, bool.TrueString);
            if (milestone.Coast == null)
                return;
            ConfigNode coast = row.AddNode(NodeCoast);
            coast.AddValue(KeyGravParameter, Number(milestone.Coast.GravParameter));
            WriteOrbit(coast, milestone.Coast.LastOrbit);
            ConfigNode reached = coast.AddNode(NodeReached);
            reached.AddValue(KeySphereRadius, Number(milestone.Coast.SphereRadius));
            WriteOrbit(reached, milestone.Coast.Reached);
        }

        /// <summary>All that a standing says of a date but the number it was first shared under.</summary>
        internal static string MilestoneText(StandingMilestone milestone)
        {
            var row = new ConfigNode(NodeMilestone);
            WriteMilestone(row, milestone, false);
            return RaceCfgText.Text(row, "\n");
        }

        private static void WriteOrbit(ConfigNode row, OrbitSegment orbit)
        {
            row.AddValue(KeyBody, orbit.bodyName);
            row.AddValue(KeySma, Number(orbit.semiMajorAxis));
            row.AddValue(KeyEcc, Number(orbit.eccentricity));
            row.AddValue(KeyInc, Number(orbit.inclination));
            row.AddValue(KeyLan, Number(orbit.longitudeOfAscendingNode));
            row.AddValue(KeyArgPe, Number(orbit.argumentOfPeriapsis));
            row.AddValue(KeyMna, Number(orbit.meanAnomalyAtEpoch));
            row.AddValue(KeyEpoch, Number(orbit.epoch));
        }

        private static void AddSeen(ConfigNode node, Standing s)
        {
            if (s.Seen.Count == 0)
                return;
            ConfigNode seen = node.AddNode(NodeSeen);
            var ids = new List<string>(s.Seen.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                ConfigNode row = seen.AddNode(NodeSeenRival);
                row.AddValue(RaceLinkCodec.KeyPlayerId, id);
                row.AddValue(KeySeq, Number(s.Seen[id]));
                row.AddValue(KeyHash, s.SeenProofs[id]);
            }
        }

        private static void AddNames(ConfigNode parent, string rowName, Dictionary<string, string> names)
        {
            var ids = new List<string>(names.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                ConfigNode row = parent.AddNode(rowName);
                row.AddValue(KeyId, id);
                row.AddValue(KeyName, names[id]);
            }
        }

        private static void AddMarks(ConfigNode parent, string rowName, string kindKey, string detailKey, List<StandingMark> marks)
        {
            foreach (StandingMark mark in marks)
            {
                ConfigNode row = parent.AddNode(rowName);
                row.AddValue(kindKey, mark.MarkKind);
                AddIfSet(row, detailKey, mark.Detail);
                row.AddValue(KeyUT, Number(mark.UT));
            }
        }

        private static void AddIfSet(ConfigNode node, string key, string value)
        {
            if (value != null)
                node.AddValue(key, value);
        }

        private static string Number(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }
}
