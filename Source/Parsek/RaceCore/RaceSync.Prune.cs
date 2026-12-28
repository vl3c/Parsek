using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // Deletes this player's shared files that are of no use any more (design 6.3, "What is kept"): there,
    // and then in the own mirror. In that order, so that a file that is still there can always be
    // found again by the next look.
    internal static partial class RaceSync
    {
        /// <summary>A rival can be on the way to a file for that long.</summary>
        internal static readonly TimeSpan DeletedAfter = TimeSpan.FromDays(3);
        /// <summary>The deletions of one tick: the own ones happen in one frame.</summary>
        private const int MostDeleted = 100;

        /// <summary>
        /// Once per tick, when everything is out and nothing waits: notes what is of no use, and returns the
        /// files that have been for long enough. The notes must be on the disk before the first of them is
        /// deleted (<see cref="Prune"/>): they say what no standing says any more.
        /// </summary>
        internal static List<string> FindUnkept(SyncPorts ports, SyncInputs inputs, SyncResult result)
        {
            var none = new List<string>();
            SharedOwnFiles shared = inputs.Memory.Shared;
            // Without the race's rules it is not known whether it has an end.
            if (result.Share != ShareState.UpToDate || shared == null || shared.Pruned || inputs.InFlight || inputs.Leaving || inputs.Race == null
                || inputs.Memory.FilesReason != null)
                return none;
            shared.Pruned = true;
            var there = new HashSet<string>(shared.Names, StringComparer.Ordinal);
            foreach (string directory in new[] { RacePaths.OwnStandings, RacePaths.OwnPayload, RacePaths.OwnTrees })
            {
                HashSet<string> own;
                if (!TryListOwn(ports.Local, directory, out own, out _))
                    return none;
                there.UnionWith(own);
            }
            List<int> seqs = OwnMirror.GivenOut(new List<string>(there).ToArray(), new List<string>());
            KeepRule kept = WhatIsKept(ports, inputs, seqs);
            if (kept == null)
                return none;
            there.RemoveWhere(name => kept.Names.Contains(name) || !IsToGo(name, seqs));

            OwnMirrorIndex files = inputs.Memory.Files;
            DateTime now = ports.Clock.UtcNow;
            if (files.NoteUnkept(there, now))
                inputs.Memory.UnsavedFiles++;
            List<string> old = files.UnkeptFor(DeletedAfter, now);
            if (old.Count > MostDeleted)
                old.RemoveRange(MostDeleted, old.Count - MostDeleted);
            if (old.Count == 0)
                return none;
            files.History.Add(inputs.Mirror.History);
            inputs.Memory.UnsavedFiles++;
            return old;
        }

        /// <summary>Not a standing whose number no game gave out: it is somebody's stray file.</summary>
        private static bool IsToGo(string name, List<int> seqs)
        {
            RaceFileName file;
            return KeepRule.IsOurs(name, out _)
                && (!RaceFileNames.TryParse(name, out file, out _) || file.FileKind != RaceFileKind.Standing || seqs.Contains(file.Seq));
        }

        private static KeepRule WhatIsKept(SyncPorts ports, SyncInputs inputs, List<int> seqs)
        {
            OwnMirrorState mirror = inputs.Mirror;
            // The first thing that asks, in a save whose own files are still on their way back.
            RaceStages stages = inputs.Memory.Rivals.StagesNow(ports, PlayerOf(inputs));
            int beforeEnd = LastCounted(inputs);
            // One that does not read may be the last before the end.
            if (stages.CurrentEnd.HasValue && seqs.Exists(seq => seq > beforeEnd && !mirror.Stamps.ContainsKey(seq)))
                return null;
            // Standings never change, so the same ones give the same answer without being read again.
            List<int> counted = stages.CountedOf(inputs.PlayerId);
            int? keptAfter = stages.KeptAfter(inputs.PlayerId);
            string of = string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}/{3}", string.Join(" ", seqs), beforeEnd, string.Join(" ", counted), keptAfter);
            SyncMemory memory = inputs.Memory;
            if (memory.Kept == null || memory.KeptOf != of)
                memory.Kept = KeepRule.For(seqs, beforeEnd, counted, keptAfter, seq => KeptOwn(ports, inputs, seq));
            memory.KeptOf = of;
            return memory.Kept;
        }

        /// <summary>
        /// The own standing that counts at the race's end. Only one that is in the shared folder: the rivals
        /// go by no other (design 7.10).
        /// </summary>
        private static int LastCounted(SyncInputs inputs)
        {
            return KeepRule.LastBeforeEnd(inputs.Mirror.Stamps.Where(s => IsShared(inputs, s.Key)), EndOf(inputs));
        }

        /// <summary>An own standing by its number; null when it is not here or does not read. Each is read once in a visit of the save.</summary>
        private static Standing KeptOwn(SyncPorts ports, SyncInputs inputs, int seq)
        {
            OwnMirrorState mirror = inputs.Mirror;
            if (mirror.Latest != null && mirror.Latest.Seq == seq)
                return mirror.Latest;
            byte[] bytes;
            Standing standing;
            if (!mirror.Standings.ContainsKey(seq))
                return null;
            if (!inputs.Memory.OwnStandings.TryGetValue(seq, out standing)
                && ports.Local.TryRead(RacePaths.OwnStanding(seq), StandingCodec.MaxBytes, out bytes, out _)
                && StandingCodec.TryRead(bytes, out standing, out _))
                inputs.Memory.OwnStandings[seq] = standing;
            return standing;
        }

        internal static void Prune(SyncPorts ports, SyncInputs inputs, List<string> names)
        {
            if (!RaceFreeze.WritesAllowed(out _))
                return;
            SharedOwnFiles shared = inputs.Memory.Shared;
            int standings = 0;
            foreach (string name in names)
            {
                RaceFileKind kind;
                KeepRule.IsOurs(name, out kind);
                standings += kind == RaceFileKind.Standing ? 1 : 0;
                if (!shared.Names.Contains(name))
                {
                    DeleteOwn(ports, inputs, name);
                    continue;
                }
                string path = SharedFolderOf(inputs, kind) + "/" + name;
                shared.Open.Add(path);
                ports.Transport.RequestDeletion(path);
            }
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture,
                "deleting old shared files: standings={0} others={1} first={2}", standings, names.Count - standings, names[0]));
        }

        private static void TakeDeletion(SyncPorts ports, SyncInputs inputs, RaceArrival arrival)
        {
            string name = NameOf(arrival.SharedPath);
            // The next tick tries it again.
            if (arrival.Reason != null)
            {
                if (inputs.Memory.Warned.Add("delete " + arrival.Reason))
                    ParsekLog.Warn("RaceSync", "old shared file not deleted: file=" + name + " reason=" + arrival.Reason);
                return;
            }
            inputs.Memory.Shared.Names.Remove(name);
            DeleteOwn(ports, inputs, name);
        }

        private static void DeleteOwn(SyncPorts ports, SyncInputs inputs, string name)
        {
            RaceFileKind kind;
            string reason;
            KeepRule.IsOurs(name, out kind);
            if (!ports.Local.Delete(OwnFolderOf(kind) + "/" + name, out reason))
            {
                if (inputs.Memory.Warned.Add("delete own " + reason))
                    ParsekLog.Warn("RaceSync", "old own file not deleted: file=" + name + " reason=" + reason);
                return;
            }
            RaceFileName file;
            if (RaceFileNames.TryParse(name, out file, out _) && file.FileKind == RaceFileKind.Standing)
                inputs.Mirror.Forget(file.Seq);
            inputs.Memory.Files.Forget(name);
            inputs.Memory.UnsavedFiles++;
        }

        private static string SharedFolderOf(SyncInputs inputs, RaceFileKind kind)
        {
            return kind == RaceFileKind.Standing ? RacePaths.SharedStandings(inputs.PlayerId)
                : kind == RaceFileKind.Tree ? RacePaths.SharedTrees(inputs.PlayerId) : RacePaths.SharedPayload(inputs.PlayerId);
        }

        private static string OwnFolderOf(RaceFileKind kind)
        {
            return kind == RaceFileKind.Standing ? RacePaths.OwnStandings
                : kind == RaceFileKind.Tree ? RacePaths.OwnTrees : RacePaths.OwnPayload;
        }
    }
}
