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
        /// <summary>
        /// Followed by why a mission cannot be shared as it is now, and by the file and the fault for which
        /// it cannot be repeated as it was last shared either.
        /// </summary>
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
            if (inputs.Memory.CopyOf != null)
                return SaveCopyPrefix + inputs.Memory.CopyOf;
            if (inputs.RaceFormat == 0)
                return ReasonNoRaceFile;
            if (OwnMirror.ReadNewestAgain(ports.Local, inputs.PlayerId, inputs.Mirror))
                ParsekLog.Info("RaceSync", "own standing reads again: " + RaceFileNames.Standing(inputs.Mirror.HighestSeq));
            HashSet<string> payload, treeFiles;
            if (inputs.Mirror.ListReason != null)
                return OwnMirrorPrefix + inputs.Mirror.ListReason;
            if (!TryListOwn(ports.Local, RacePaths.OwnPayload, out payload, out reason)
                || !TryListOwn(ports.Local, RacePaths.OwnTrees, out treeFiles, out reason))
                return OwnMirrorPrefix + reason;
            // From here on a flight has a name only when its file is there, so no standing can name one
            // that is not.
            inputs.Memory.Files.KeepOnly(payload);

            PublicStateResult snapshot = ports.Own.Snapshot(inputs.Mirror.Latest?.Recordings.ConvertAll(r => r.Id));
            PublicState state = result.PublicState = snapshot.Shared;
            if (state == null)
                return snapshot.NotReadyReason;
            ForgetLoadedContent(ports, inputs.Memory);

            inputs.Memory.Rivals.StagesNow(ports, PlayerOf(inputs));
            DateTime now = ports.Clock.UtcNow;
            DateTime? later = SlowClockTime(inputs, now);
            now = later ?? now;
            Standing latest = inputs.Mirror.Latest;
            state = result.PublicState = KeepEnds(state, latest);
            CarriedRows carried = Carry(state, latest);
            int seq = NextSeq(inputs);
            MilestoneTable milestones = MilestoneTable.Build(state, carried.Milestones, inputs.Mirror.FirstShared, seq);
            List<StandingLoop> loops = NextLoops(state, carried, latest);
            List<string> changes = NoteChanges(state, milestones, loops, latest, carried, inputs, now);
            string hold = HoldForClock(ports, inputs);
            if (hold != null)
                return hold;
            foreach (PublicRecording rec in state.Recordings)
            {
                if (rec.PrecName != null && rec.GhostName != null)
                    continue;
                result.Outcome = SyncOutcome.Deriving;
                return null;
            }

            Standing next = Compose(state, inputs.Look, inputs.Game);
            next.SaveMarks.AddRange(state.SaveMarks);
            next.DebugCompletions.AddRange(state.DebugCompletions);
            AddCarried(next, carried, latest);
            next.Milestones.AddRange(milestones.Rows);
            next.Loops.AddRange(loops);
            int repeated = NextStats(next, state.Stats, carried, latest);
            next.Seq = seq;
            next.PlayerId = inputs.PlayerId;
            StampNext(next, changes, latest, inputs.Memory, now, later);
            if (latest != null)
            {
                next.PrevSeq = latest.Seq;
                next.PrevHash = inputs.Mirror.Standings[latest.Seq];
            }
            AddReceipts(ports, inputs, changes, next);
            AddStages(ports, inputs, next, now);
            if (changes.Count == 0 && next.Counts != null && latest?.Counts == null)
                next.ShareNote = NoteAfterEnd;
            // Read back before anything is written: a standing that no reader takes helps nobody.
            byte[] bytes = StandingCodec.Write(next, inputs.RaceFormat);
            Standing back;
            if (!StandingCodec.TryRead(bytes, out back, out reason))
                return StandingPrefix + reason;
            string digest = StandingCodec.Digest(back);
            bool unchanged = digest == DigestSharedLast(ports, inputs);
            bool setsClockRight = unchanged && latest != null && !inputs.Mirror.NewestIsUnread && latest.ExportedRealTime > now + MaxStampAhead;
            bool replaces = Replaces(inputs, seq);
            if (!unchanged || setsClockRight || replaces)
            {
                string missing = MissingCarriedFile(ports.Local, carried, payload, treeFiles, inputs.Memory.Verified);
                if (missing != null)
                    return missing;
            }
            result.Carried = Describe(carried);

            foreach (PublicTree tree in state.Trees)
            {
                string name = RaceFileNames.Payload(tree.Id, tree.Name64, RaceFileNames.TreeSuffix);
                bool known = treeFiles.Contains(name) && latest != null && latest.Trees.Exists(t => t.Proof == tree.Proof);
                if (!known && !KeepFile(ports.Local, RacePaths.OwnTrees + "/" + name, tree.Bytes, out reason))
                    return WritePrefix + reason;
            }

            result.Digest = digest;
            if (unchanged && !setsClockRight && !replaces)
            {
                result.Outcome = SyncOutcome.Unchanged;
                return null;
            }
            if (setsClockRight || replaces)
            {
                next.ShareNote = back.ShareNote = replaces ? NoteOfReplaced(inputs) : NoteClock;
                bytes = StandingCodec.Write(next, inputs.RaceFormat);
            }

            hold = HoldNewStanding(ports, inputs, state, next);
            if (hold != null)
                return hold;
            // Never over a file that is there: a number is given out once.
            if (!ports.Local.SafeWriteNew(RacePaths.OwnStanding(next.Seq), bytes, out reason))
                return WritePrefix + reason;
            if (replaces)
                TellReplaced(inputs, result);
            inputs.Mirror.Add(back, RaceHash.Proof256(bytes));
            inputs.Mirror.HighestSeq = next.Seq;
            inputs.Memory.HasWritten = true;
            inputs.Memory.Extension = null;
            inputs.Memory.WaitedWith = null;
            // They are in the standing now: the same kind of change later is a new one, with its own time.
            foreach (string change in changes)
                inputs.Memory.FirstSeenUtc.Remove(change);
            result.Outcome = SyncOutcome.Exported;
            // By the missions: a flight of one that was flown again has not left, and neither has one that waits
            // for its files.
            var there = new HashSet<string>(StringComparer.Ordinal);
            next.Trees.ForEach(t => there.Add(t.Id));
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
                there.Add(held.TreeId);
            if (latest != null)
                latest.Trees.ForEach(t => inputs.Memory.TakenBack.Add(t.Id));
            inputs.Memory.TakenBack.ExceptWith(there);
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture,
                "exported seq={0} flights={1} trees={2} bytes={3} digest={4} stamp={5} note={6} milestones={7} withoutFlight={8} leftOut={9} mods={10} leftovers={11} flags={12} loops={13}",
                next.Seq, next.Recordings.Count, next.Trees.Count, bytes.Length, result.Digest,
                RaceTimestamp.Format(next.ExportedRealTime), next.ShareNote ?? "none",
                next.Milestones.Count, milestones.WithoutFlight, milestones.LeftOut,
                next.Game.Mods != null ? next.Game.Mods.nodes.Count : 0,
                next.Leftovers.Count, next.Flags.Count, next.Loops.Count) + Choices(next));
            LogStats(next, repeated, state.Stats);
            return null;
        }

        private static string Choices(Standing next)
        {
            return (next.Stopped ? " stopped=true" : "")
                + (next.LastByClock.HasValue ? " clockSlow=true lastByClock=" + RaceTimestamp.Format(next.LastByClock.Value) : "");
        }

        /// <summary>
        /// Says how many missions are not shared any more. Not in a flight: its standings go to the shared folder after
        /// it, so nothing left the race yet, and what the player flies next can put a mission back.
        /// </summary>
        private static void TellWhatLeft(SyncInputs inputs, SyncResult result)
        {
            int left = inputs.Memory.TakenBack.Count;
            if (left == 0 || inputs.InFlight)
                return;
            result.Messages.Add(left == 1 ? "1 shared flight left the game"
                : left.ToString(CultureInfo.InvariantCulture) + " shared flights left the game");
            inputs.Memory.TakenBack.Clear();
        }

        /// <summary>
        /// What the newest own standing says of the player. One whose file is damaged is noted in
        /// <c>local.cfg</c>; null when it never went out either: nobody can get it any more, so its content is
        /// shared again under the next number.
        /// </summary>
        private static string DigestSharedLast(SyncPorts ports, SyncInputs inputs)
        {
            OwnMirrorState mirror = inputs.Mirror;
            if (mirror.NewestIsUnread)
                return CanBeOut(ports, inputs) ? inputs.LastStandingDigest : null;
            return mirror.Latest != null ? StandingCodec.Digest(mirror.Latest) : null;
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

        internal static StandingRecording RowOf(PublicRecording rec)
        {
            var row = new StandingRecording
            {
                Id = rec.Id, TreeId = rec.TreeId, StartUT = rec.StartUT, EndUT = rec.EndUT,
                Prec = rec.PrecName, Ghost = rec.GhostName, FormatVersion = rec.Format, SchemaGeneration = rec.Generation,
                LaunchSite = rec.LaunchSite,
            };
            row.Tools.AddRange(rec.Tools);
            row.Uncounted.AddRange(rec.Uncounted);
            return row;
        }

        /// <summary>What a standing of this state says of the player; its number, stamp and chain are the caller's.</summary>
        internal static Standing Compose(PublicState state, StandingLook look, StandingGame game)
        {
            var s = new Standing { FrontierUT = state.FrontierUT, Look = look, Game = game };
            foreach (PublicRecording rec in state.Recordings)
            {
                s.Recordings.Add(RowOf(rec));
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
        /// other or gone and one for all the rest, and notes when each was first seen. What is carried is no
        /// difference. A flight of a mission that cannot be shared as it is now is noted too, for the day it
        /// can, and is not in the list. Nor are the player's numbers (<see cref="Standing.Stats"/>): they follow from the flights, and one
        /// worked out later must not make a flight look later than it is.
        /// </summary>
        private static List<string> NoteChanges(PublicState state, MilestoneTable milestones, List<StandingLoop> loops, Standing latest, CarriedRows carried,
            SyncInputs inputs, DateTime now)
        {
            SyncMemory memory = inputs.Memory;
            var changes = new List<string>();
            var before = new Dictionary<string, StandingRecording>(StringComparer.Ordinal);
            var changedTrees = new HashSet<string>(StringComparer.Ordinal);
            if (latest != null)
                latest.Recordings.ForEach(r => before[r.Id] = r);
            carried.Recordings.ForEach(r => before.Remove(r.Id));
            bool other = latest != null && (!SameLook(latest.Look, inputs.Look)
                || TextOf(latest.Game.Mods) != TextOf(inputs.Game.Mods) || TextOf(latest.Game.Difficulty) != TextOf(inputs.Game.Difficulty)
                || latest.Game.TestTooling != inputs.Game.TestTooling || latest.Game.ContentDiffers != inputs.Game.ContentDiffers
                || !latest.SaveMarks.SequenceEqual(state.SaveMarks) || !latest.DebugCompletions.SequenceEqual(state.DebugCompletions));
            foreach (PublicRecording rec in state.Recordings)
            {
                StandingRecording was;
                if (before.TryGetValue(rec.Id, out was) && was.TreeId == rec.TreeId && was.Prec == rec.PrecName && was.Ghost == rec.GhostName
                    && was.StartUT == rec.StartUT && was.EndUT == rec.EndUT)
                    other |= NameOf(latest.VesselNames, rec.Id) != rec.VesselName || !was.Tools.SequenceEqual(rec.Tools)
                        || !was.Uncounted.SequenceEqual(rec.Uncounted) || was.LaunchSite != rec.LaunchSite;
                else
                {
                    changes.Add(ChangeOf(rec));
                    changedTrees.Add(rec.TreeId);
                }
                before.Remove(rec.Id);
            }
            var waiting = new List<string>();
            bool unread = false;
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
            {
                unread |= held.Recordings == null;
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
            if (other || (latest != null && !(SameMilestones(state, milestones, latest, changedTrees) && SameStands(state, latest, changedTrees)
                && SameLoops(loops, latest, changedTrees))))
                changes.Add("other");

            var seen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            waiting.AddRange(changes);
            foreach (string change in waiting)
            {
                DateTime first;
                seen[change] = memory.FirstSeenUtc.TryGetValue(change, out first) ? first : now;
            }
            // Its flights cannot be asked for now. One that waited before still does, with its time.
            if (unread)
                KeepUnseen(state, memory.FirstSeenUtc, seen);
            memory.FirstSeenUtc = seen;
            return changes;
        }

        /// <summary>Keeps the times of the flights that are in no mission of the state that could be read.</summary>
        private static void KeepUnseen(PublicState state, Dictionary<string, DateTime> old, Dictionary<string, DateTime> seen)
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (PublicRecording rec in state.Recordings)
                known.Add(rec.Id);
            foreach (PublicTreeNotReady held in state.NotReadyTrees)
            {
                foreach (PublicRecording rec in held.Recordings ?? new PublicRecording[0])
                    known.Add(rec.Id);
            }
            foreach (KeyValuePair<string, DateTime> change in old)
            {
                // The id is the second word (ChangeOf).
                if (change.Key.StartsWith(FlightChange, StringComparison.Ordinal) && !known.Contains(change.Key.Split(' ')[1]))
                    seen[change.Key] = change.Value;
            }
        }

        private const string FlightChange = "flight ";

        // With its dates: a flight that was flown on is a new difference, one whose files were not
        // ready the first time is not.
        private static string ChangeOf(PublicRecording rec)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0}{1} {2:R} {3:R}", FlightChange, rec.Id, rec.StartUT, rec.EndUT);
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
                        some.Add(StandingCodec.MilestoneText(row));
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

        /// <summary>The same for the loops of the flights that did not change themselves.</summary>
        private static bool SameLoops(List<StandingLoop> loops, Standing latest, HashSet<string> changedTrees)
        {
            Func<List<StandingLoop>, string> text = all => StandingCodec.LoopsText(all.FindAll(l => !changedTrees.Contains(l.TreeId)));
            return text(loops) == text(latest.Loops);
        }

        private static List<StandingLoop> NextLoops(PublicState state, CarriedRows carried, Standing latest)
        {
            var treeOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (PublicRecording rec in state.Recordings)
                treeOf[rec.Id] = rec.TreeId;
            carried.Recordings.ForEach(r => treeOf[r.Id] = r.TreeId);
            return LoopRows.Next(latest?.Loops, state.Loops, treeOf, new HashSet<string>(state.NotReadyTrees.Select(t => t.TreeId), StringComparer.Ordinal));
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
            return a.DisplayName == b.DisplayName && a.Look == b.Look && a.Wears == b.Wears && a.SiteSlot == b.SiteSlot;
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
