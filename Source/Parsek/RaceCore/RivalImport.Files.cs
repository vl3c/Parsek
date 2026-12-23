using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The files of the flights in a rival's standing: tree files first, then the newest flights. Each is
    // copied under a name that ends in the part suffix and gets its own only with the right bytes, so
    // whatever has a name in the cache is as its owner proved it, and is never fetched again.
    internal sealed partial class RivalImport
    {
        /// <summary>Two files for every version of every flight a rival shared, until they are pruned.</summary>
        private const int MaxPayloadEntries = 100000;
        /// <summary>
        /// Files asked for at a time. The transport works in the order it was asked, so this is what a new
        /// poll and this player's own share wait for.
        /// </summary>
        internal const int MaxOpenFiles = 64;

        /// <summary>A file of a rival that did not have the right bytes, and in how many polls it had the same wrong ones.</summary>
        private sealed class WrongFile
        {
            internal string Bytes;
            internal int Polls;
        }

        private readonly Dictionary<string, WrongFile> wrongFiles = new Dictionary<string, WrongFile>(StringComparer.Ordinal);
        private int openFiles;
        /// <summary>Something changed since the wanted files were last gone through.</summary>
        private bool mayAsk;

        private void PlanFiles(RivalState rival)
        {
            NameFiles(rival);
            rival.Wanted = new List<RivalFile>();
            foreach (RivalFile file in rival.Named)
            {
                if (!rival.Here.Contains(file.Name) && !rival.Asked.Contains(file.Name) && rival.Listed.Contains(file.Name))
                    rival.Wanted.Add(file);
            }
            mayAsk = isChanged = isIndexDue = true;
        }

        private static void NameFiles(RivalState rival)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            rival.Named.Clear();
            if (rival.Shared != null)
                rival.Named.AddRange(RivalFile.Of(rival.Shared).FindAll(f => names.Add(f.Name)));
            rival.SharedFiles = rival.Named.Count;
            if (rival.BeforeEnd != null)
                rival.Named.AddRange(RivalFile.Of(rival.BeforeEnd).FindAll(f => names.Add(f.Name)));
            rival.NamedBy = rival.Shared;
        }

        /// <summary>A frame's part of the work that is not the transport's.</summary>
        private void AskForFiles()
        {
            if (!mayAsk || offline)
                return;
            mayAsk = false;
            bool openedTree = false;
            foreach (RivalState rival in rivals.Values)
            {
                List<RivalFile> wanted = rival.Wanted;
                rival.Wanted = new List<RivalFile>();
                for (int i = 0; i < wanted.Count; i++)
                {
                    RivalFile file = wanted[i];
                    // When all that is open is kept online, what is on this PC does not wait for it.
                    bool isFull = openFiles >= MaxOpenFiles && ports.Transport.HasWork;
                    bool needsTree = !file.IsTree && file.TreeName != null && rival.Here.Contains(file.TreeName) && !rival.OpenedTrees.Contains(file.TreeName);
                    if (isFull || needsTree && openedTree)
                    {
                        mayAsk = true;
                        rival.Wanted.AddRange(wanted.GetRange(i, wanted.Count - i));
                        break;
                    }
                    if (needsTree)
                    {
                        OpenTree(rival, file.TreeName);
                        openedTree = true;
                    }
                    if (file.IsTree || file.TreeName != null && rival.OpenedTrees.Contains(file.TreeName))
                        AskProven(rival, file);
                    else if (file.TreeName != null)
                        rival.Wanted.Add(file);
                }
            }
        }

        private void AskProven(RivalState rival, RivalFile file)
        {
            if (!file.IsTree && !rival.Proofs.TryGetValue(file.Name, out file.Proof))
                Warn("rival's file not used: player=" + rival.PlayerId + " file=" + file.Name + " reason=no-proof");
            else if (!rival.Asked.Contains(file.Name))
                AskFile(rival, file, null);
        }

        private void OpenTree(RivalState rival, string name)
        {
            byte[] bytes;
            string reason;
            Dictionary<string, string> proofs = null;
            rival.OpenedTrees.Add(name);
            if (ports.Local.TryRead(RacePaths.RivalTrees(rival.CacheDir) + "/" + name, StandingCodec.MaxBytes, out bytes, out reason))
                proofs = RivalFile.ReadProofs(bytes, rival.Named, name, out reason);
            if (proofs == null)
            {
                Warn("rival's tree file not read: player=" + rival.PlayerId + " file=" + name + " reason=" + reason);
                return;
            }
            foreach (KeyValuePair<string, string> proof in proofs)
                rival.Proofs[proof.Key] = proof.Value;
        }

        /// <param name="then">What the answer was asked for, if not for the ghosts alone: told whether the file is right.</param>
        private void AskFile(RivalState rival, RivalFile file, Action<bool> then)
        {
            string shared = file.IsTree ? RacePaths.SharedTrees(rival.PlayerId) : RacePaths.SharedPayload(rival.PlayerId);
            string kept = file.IsTree ? RacePaths.RivalTrees(rival.CacheDir) : RacePaths.RivalPayload(rival.CacheDir);
            rival.Asked.Add(file.Name);
            openFiles++;
            Copy(shared + "/" + file.Name, kept + "/" + file.Name, file.MaxBytes, file.Proof, arrival =>
            {
                openFiles--;
                mayAsk = isChanged = true;
                if (arrival.Reason == null)
                    rival.Here.Add(file.Name);
                else if (arrival.Reason == RaceReadReasons.OtherBytes || arrival.Reason == RaceReadReasons.TooLarge)
                    NoteWrong(rival, file, arrival);
                else if (arrival.Reason != RaceReadReasons.NotFound)
                    Warn("rival's file not copied: player=" + rival.PlayerId + " file=" + file.Name + " reason=" + arrival.Reason);
                if (then != null)
                    then(arrival.Reason == null);
            });
        }

        /// <summary>
        /// A sync program can still be writing a file under its own name. Only the same wrong bytes in a row
        /// of polls are a changed file (design 7.15): then no standing that names it is in effect.
        /// </summary>
        private void NoteWrong(RivalState rival, RivalFile file, RaceArrival arrival)
        {
            string bytes = arrival.Proof ?? arrival.Reason;
            WrongFile wrong;
            if (!wrongFiles.TryGetValue(arrival.SharedPath, out wrong) || wrong.Bytes != bytes)
                wrongFiles[arrival.SharedPath] = wrong = new WrongFile { Bytes = bytes };
            wrong.Polls++;
            Warn("rival's file is wrong: player=" + rival.PlayerId + " file=" + file.Name + " reason=" + arrival.Reason);
            if (wrong.Polls < PatientPolls)
                return;
            bool any = false;
            Standing standing;
            while ((standing = Names(rival.Shared, file) ? rival.Shared : Names(rival.BeforeEnd, file) ? rival.BeforeEnd : null) != null)
            {
                any = true;
                string path = RacePaths.RivalStandings(rival.CacheDir) + "/" + RaceFileNames.Standing(standing.Seq);
                byte[] kept;
                ports.Local.TryRead(path, StandingCodec.MaxBytes, out kept, out _);
                rival.Withdrawn[standing.Seq] = new WithdrawnStanding { File = file, Proof = kept != null ? RaceHash.Proof256(kept) : null };
                string reason = Discard(path);
                ParsekLog.Warn("RaceSync", string.Format(CultureInfo.InvariantCulture, "rival's standing withdrawn: player={0} seq={1} file={2} reason={3}",
                    rival.PlayerId, standing.Seq, file.Name, reason ?? "changed"));
                rival.CacheRead = false;
                ReadCache(rival);
            }
            if (!any || !rival.Walked)
                return;
            // An older one that nobody asked for while this one was in effect.
            rival.Walked = rival.Settled = isConcluded = false;
            Next(rival);
        }

        private static bool Names(Standing standing, RivalFile file)
        {
            return standing != null && RivalFile.Of(standing).Exists(f => f.Name == file.Name);
        }
    }
}
