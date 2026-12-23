using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // Writes this player's public state into the own mirror (design 6.3, 7.5): the files of the flights
    // as they are derived, then the tree files, then the standing that names them all. A game that ends
    // in between leaves files that the next export uses.
    internal static partial class RaceSync
    {
        /// <summary>The race's own <c>race.cfg</c> did not read, so the format to write is not known.</summary>
        internal const string ReasonNoRaceFile = "no-race-file";
        /// <summary>Followed by why the own mirror could not be listed: without its numbers no standing gets one.</summary>
        internal const string OwnMirrorPrefix = "own-mirror:";
        /// <summary>Followed by why a mission the newest standing lists cannot be shared as it is now.</summary>
        internal const string SharedTreePrefix = "shared-tree:";
        /// <summary>Followed by why the standing just made does not read back.</summary>
        internal const string StandingPrefix = "standing:";
        /// <summary>Followed by why a file could not be written.</summary>
        internal const string WritePrefix = "write:";

        /// <summary>The note of a standing that says nothing new and only carries a right stamp.</summary>
        internal const string NoteClock = "clock-set-right";
        /// <summary>
        /// A newest standing stamped further ahead of the clock than this was written while the clock was
        /// wrong. Left as it is, the race's end date would go by that stamp until the next flight.
        /// </summary>
        private static readonly TimeSpan MaxStampAhead = TimeSpan.FromMinutes(5);

        /// <summary>Two files for every version of every flight ever shared, in one folder.</summary>
        private const int MaxPayloadEntries = 100000;

        /// <summary>Null, or why nothing is shared now.</summary>
        private static string Export(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            string reason;
            if (!RaceFreeze.WritesAllowed(out reason))
                return RaceReadReasons.FrozenPrefix + reason;
            if (inputs.RaceFormat == 0)
                return ReasonNoRaceFile;
            HashSet<string> payload, treeFiles;
            if (inputs.Mirror.ListReason != null)
                return OwnMirrorPrefix + inputs.Mirror.ListReason;
            if (!TryListOwn(ports.Local, RacePaths.OwnPayload, out payload, out reason)
                || !TryListOwn(ports.Local, RacePaths.OwnTrees, out treeFiles, out reason))
                return OwnMirrorPrefix + reason;
            // From here on a flight has a name only when its file is there, so no standing can name one
            // that is not.
            inputs.Memory.Files.KeepOnly(payload);

            PublicStateResult snapshot = ports.Own.Snapshot();
            PublicState state = result.PublicState = snapshot.Shared;
            if (state == null)
                return snapshot.NotReadyReason;

            DateTime now = ports.Clock.UtcNow;
            Standing latest = inputs.Mirror.Latest;
            MilestoneTable milestones = MilestoneTable.Build(state, inputs.Mirror.FirstShared, inputs.Mirror.HighestSeq + 1);
            List<string> changes = NoteChanges(state, milestones, latest, inputs, now);
            foreach (PublicRecording rec in state.Recordings)
            {
                if (rec.PrecName != null && rec.GhostName != null)
                    continue;
                result.Outcome = SyncOutcome.Deriving;
                return null;
            }
            // Left out, it would read as a mission the player took back (R3E-27 shares it as it was).
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
            {
                if (latest != null && latest.Trees.Exists(t => t.Id == held.TreeId))
                    return SharedTreePrefix + held.Reason;
            }

            Standing next = Compose(state, inputs.Look, inputs.Game);
            next.Milestones.AddRange(milestones.Rows);
            next.Seq = inputs.Mirror.HighestSeq + 1;
            next.PlayerId = inputs.PlayerId;
            next.ExportedRealTime = Stamp(changes, latest, inputs.Memory, now);
            if (latest != null)
            {
                next.PrevSeq = latest.Seq;
                next.PrevHash = inputs.Mirror.Standings[latest.Seq];
            }
            // Read back before anything is written: a standing that no reader takes helps nobody.
            byte[] bytes = StandingCodec.Write(next, inputs.RaceFormat);
            Standing back;
            if (!StandingCodec.TryRead(bytes, out back, out reason))
                return StandingPrefix + reason;

            foreach (PublicTree tree in state.Trees)
            {
                string name = RaceFileNames.Payload(tree.Id, tree.Name64, RaceFileNames.TreeSuffix);
                bool known = treeFiles.Contains(name) && latest != null && latest.Trees.Exists(t => t.Proof == tree.Proof);
                if (!known && !KeepFile(ports.Local, RacePaths.OwnTrees + "/" + name, tree.Bytes, out reason))
                    return WritePrefix + reason;
            }

            result.Digest = StandingCodec.Digest(back);
            if (result.Digest == (latest != null ? StandingCodec.Digest(latest) : inputs.LastStandingDigest))
            {
                if (latest == null || latest.ExportedRealTime <= now + MaxStampAhead)
                {
                    result.Outcome = SyncOutcome.Unchanged;
                    return null;
                }
                next.ShareNote = back.ShareNote = NoteClock;
                bytes = StandingCodec.Write(next, inputs.RaceFormat);
            }

            // Never over a file that is there: a number is given out once.
            if (!ports.Local.SafeWriteNew(RacePaths.OwnStanding(next.Seq), bytes, out reason))
                return WritePrefix + reason;
            inputs.Mirror.Add(back, RaceHash.Proof256(bytes));
            inputs.Mirror.HighestSeq = next.Seq;
            // They are in the standing now: the same kind of change later is a new one, with its own time.
            foreach (string change in changes)
                inputs.Memory.FirstSeenUtc.Remove(change);
            result.Outcome = SyncOutcome.Exported;
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture,
                "exported seq={0} flights={1} trees={2} bytes={3} digest={4} stamp={5} note={6} milestones={7} withoutFlight={8} leftOut={9} mods={10} leftovers={11} flags={12}",
                next.Seq, next.Recordings.Count, next.Trees.Count, bytes.Length, result.Digest,
                RaceTimestamp.Format(next.ExportedRealTime), next.ShareNote ?? "none",
                next.Milestones.Count, milestones.WithoutFlight, milestones.LeftOut,
                next.Game.Mods != null ? next.Game.Mods.nodes.Count : 0,
                next.Leftovers.Count, next.Flags.Count));
            return null;
        }

        /// <summary>
        /// Puts one derived file into the own mirror and notes what it was derived from. Null, or why it
        /// is not there.
        /// </summary>
        internal static string KeepPayload(IRaceFolder folder, OwnMirrorIndex files, PublicFile file)
        {
            string name = RaceFileNames.Payload(file.Id, file.Hash, file.Suffix), reason;
            if (!KeepFile(folder, RacePaths.OwnPayload + "/" + name, file.Bytes, out reason))
                return WritePrefix + reason;
            files.Add(name, RaceHash.Proof256(file.Bytes), file.From);
            return null;
        }

        /// <summary>
        /// Writes a file whose name is the hash of its bytes. One that is there already, from an export
        /// that was cut off, is used; other bytes under the name are a damaged copy, and are replaced.
        /// </summary>
        private static bool KeepFile(IRaceFolder folder, string path, byte[] bytes, out string reason)
        {
            if (folder.SafeWriteNew(path, bytes, out reason))
                return true;
            if (reason != RaceReadReasons.AlreadyExists)
                return false;
            byte[] there;
            if (folder.TryRead(path, bytes.Length, out there, out reason))
            {
                if (RaceHash.Proof256(there) == RaceHash.Proof256(bytes))
                    return true;
            }
            else if (reason != RaceReadReasons.TooLarge)
                return false;
            return folder.Delete(path, out reason) && folder.SafeWriteNew(path, bytes, out reason);
        }

        private static bool TryListOwn(IRaceFolder folder, string directory, out HashSet<string> present, out string reason)
        {
            string[] names;
            present = null;
            if (!folder.TryList(directory, MaxPayloadEntries, out names, out reason) && reason != RaceReadReasons.NotFound)
                return false;
            present = new HashSet<string>(names ?? new string[0], StringComparer.Ordinal);
            return true;
        }

        /// <summary>What a standing of this state says of the player; its number, stamp and chain are the caller's.</summary>
        internal static Standing Compose(PublicState state, StandingLook look, StandingGame game)
        {
            var s = new Standing { FrontierUT = state.FrontierUT, Look = look, Game = game };
            foreach (PublicRecording rec in state.Recordings)
            {
                var row = new StandingRecording
                {
                    Id = rec.Id, TreeId = rec.TreeId, StartUT = rec.StartUT, EndUT = rec.EndUT,
                    Prec = rec.PrecName, Ghost = rec.GhostName, FormatVersion = rec.Format, SchemaGeneration = rec.Generation,
                };
                row.Tools.AddRange(rec.Tools);
                s.Recordings.Add(row);
                s.VesselNames[rec.Id] = rec.VesselName;
            }
            foreach (PublicTree tree in state.Trees)
            {
                s.Trees.Add(new StandingTree { Id = tree.Id, Hash = tree.Name64, Proof = tree.Proof });
                s.MissionNames[tree.Id] = tree.Name;
            }
            s.Leftovers.AddRange(state.Leftovers);
            s.Flags.AddRange(state.Flags);
            return s;
        }

        /// <summary>
        /// Names every difference between the state and the newest standing, one per flight that is new,
        /// other or gone and one for all the rest, and notes when each was first seen. A flight of a mission
        /// that cannot be shared yet is noted too, for the day it can, and is not in the list.
        /// </summary>
        private static List<string> NoteChanges(PublicState state, MilestoneTable milestones, Standing latest, SyncInputs inputs,
            DateTime now)
        {
            SyncMemory memory = inputs.Memory;
            var changes = new List<string>();
            var before = new Dictionary<string, StandingRecording>(StringComparer.Ordinal);
            var changedTrees = new HashSet<string>(StringComparer.Ordinal);
            if (latest != null)
                latest.Recordings.ForEach(r => before[r.Id] = r);
            bool other = latest != null && (!SameLook(latest.Look, inputs.Look)
                || TextOf(latest.Game.Mods) != TextOf(inputs.Game.Mods) || TextOf(latest.Game.Difficulty) != TextOf(inputs.Game.Difficulty));
            foreach (PublicRecording rec in state.Recordings)
            {
                StandingRecording was;
                if (before.TryGetValue(rec.Id, out was) && was.TreeId == rec.TreeId && was.Prec == rec.PrecName && was.Ghost == rec.GhostName
                    && was.StartUT == rec.StartUT && was.EndUT == rec.EndUT)
                    other |= NameOf(latest.VesselNames, rec.Id) != rec.VesselName || !was.Tools.SequenceEqual(rec.Tools);
                else
                {
                    changes.Add(ChangeOf(rec));
                    changedTrees.Add(rec.TreeId);
                }
                before.Remove(rec.Id);
            }
            var waiting = new List<string>();
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
            {
                foreach (PublicRecording rec in held.Recordings ?? new PublicRecording[0])
                {
                    waiting.Add(ChangeOf(rec));
                    before.Remove(rec.Id);
                }
            }
            foreach (StandingRecording gone in before.Values)
            {
                changes.Add("gone " + gone.Id);
                changedTrees.Add(gone.TreeId);
            }
            foreach (PublicTree tree in state.Trees)
                other |= latest != null && !changedTrees.Contains(tree.Id)
                    && (NameOf(latest.MissionNames, tree.Id) != tree.Name || !latest.Trees.Exists(t => t.Proof == tree.Proof));
            if (other || (latest != null && !(SameMilestones(state, milestones, latest, changedTrees) && SameStands(state, latest, changedTrees))))
                changes.Add("other");

            var seen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            waiting.AddRange(changes);
            foreach (string change in waiting)
            {
                DateTime first;
                seen[change] = memory.FirstSeenUtc.TryGetValue(change, out first) ? first : now;
            }
            memory.FirstSeenUtc = seen;
            return changes;
        }

        // With its dates: a flight that was flown on is a new difference, one whose files were not
        // ready the first time is not.
        private static string ChangeOf(PublicRecording rec)
        {
            return string.Format(CultureInfo.InvariantCulture, "flight {0} {1:R} {2:R}", rec.Id, rec.StartUT, rec.EndUT);
        }

        /// <summary>
        /// Whether the dates are the ones of the newest standing. One that comes or goes with its flight is no
        /// change of its own: it is as old as the flight, whose files may have taken a minute. Nor is one that
        /// is away while its mission waits.
        /// </summary>
        private static bool SameMilestones(PublicState state, MilestoneTable milestones, Standing latest, HashSet<string> changedTrees)
        {
            Dictionary<string, string> treeOf;
            HashSet<string> apart = TreesApart(state, latest, changedTrees, out treeOf);
            var differ = new HashSet<string>(StringComparer.Ordinal);
            foreach (List<StandingMilestone> rows in new[] { milestones.Rows, latest.Milestones })
            {
                var some = new HashSet<string>(StringComparer.Ordinal);
                foreach (StandingMilestone row in rows)
                {
                    string tree;
                    if (!treeOf.TryGetValue(row.RecordingId, out tree) || !apart.Contains(tree))
                        some.Add(MilestoneTable.KeyOf(row));
                }
                differ.SymmetricExceptWith(some);
            }
            return differ.Count == 0;
        }

        /// <summary>The same for what the flights left standing: one of an unchanged flight can go or be taken.</summary>
        private static bool SameStands(PublicState state, Standing latest, HashSet<string> changedTrees)
        {
            Dictionary<string, string> treeOf;
            HashSet<string> apart = TreesApart(state, latest, changedTrees, out treeOf);
            Func<string, bool> counts = id => !treeOf.TryGetValue(id, out string tree) || !apart.Contains(tree);
            Func<IEnumerable<StandingLeftover>, IEnumerable<StandingFlag>, string> text = (leftovers, flags) =>
                StandingCodec.StandsText(leftovers.Where(l => counts(l.RecordingId)), flags.Where(f => counts(f.RecordingId)));
            return text(state.Leftovers, state.Flags) == text(latest.Leftovers, latest.Flags);
        }

        /// <summary>The missions whose rows are not compared: those that changed and those that wait.</summary>
        private static HashSet<string> TreesApart(PublicState state, Standing latest, HashSet<string> changedTrees,
            out Dictionary<string, string> treeOf)
        {
            treeOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (StandingRecording rec in latest.Recordings)
                treeOf[rec.Id] = rec.TreeId;
            foreach (PublicRecording rec in state.Recordings)
                treeOf[rec.Id] = rec.TreeId;
            var apart = new HashSet<string>(changedTrees, StringComparer.Ordinal);
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
                apart.Add(held.TreeId);
            return apart;
        }

        private static bool SameLook(StandingLook a, StandingLook b)
        {
            return a.DisplayName == b.DisplayName && a.Look == b.Look && a.SiteSlot == b.SiteSlot;
        }

        private static string TextOf(ConfigNode node)
        {
            return node == null ? null : RaceCfgText.Text(node, "\n");
        }

        private static string NameOf(Dictionary<string, string> names, string id)
        {
            string name;
            return names.TryGetValue(id, out name) ? name : null;
        }

        /// <summary>
        /// When the newest of the changes was first seen (design 6.5), so that files that took a minute
        /// make no flight late and nothing is dated before it was there. Never before the standing whose
        /// content it repeats, unless that one is ahead of the clock: a wrong evening must not spread.
        /// </summary>
        private static DateTime Stamp(List<string> changes, Standing latest, SyncMemory memory, DateTime now)
        {
            DateTime stamp = DateTime.MinValue;
            foreach (string change in changes)
            {
                DateTime first = memory.FirstSeenUtc[change];
                if (first > stamp)
                    stamp = first;
            }
            // Later than now: it was seen before the clock was set back.
            if (changes.Count == 0 || stamp > now)
                stamp = now;
            return latest != null && latest.ExportedRealTime > stamp && latest.ExportedRealTime <= now ? latest.ExportedRealTime : stamp;
        }
    }
}
