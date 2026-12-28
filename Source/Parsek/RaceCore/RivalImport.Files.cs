using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The files of the flights in a rival's standing: tree files first, then the newest flights. Each is
    // copied under a name that ends in the part suffix and gets its own only with the right bytes. A disk can
    // still lose them, so what is here already is proven again, once in a visit of the save and after
    // everything that is not here; the transport reads it in parts and takes a damaged one again.
    internal sealed partial class RivalImport
    {
        /// <summary>Two files for every version of every flight a rival shared, until they are pruned.</summary>
        private const int MaxPayloadEntries = 100000;
        /// <summary>
        /// Files asked for at a time. The transport works in the order it was asked, so this is what a new
        /// poll and this player's own share wait for.
        /// </summary>
        internal const int MaxOpenFiles = 64;

        /// <summary>A file of a rival that did not have the right bytes, and how often it had the same wrong ones.</summary>
        private sealed class WrongFile
        {
            internal string Bytes;
            internal int Times;
            /// <summary>The poll in which it was last counted.</summary>
            internal DateTime CountedAt;
        }

        private readonly Dictionary<string, WrongFile> wrongFiles = new Dictionary<string, WrongFile>(StringComparer.Ordinal);
        private int openFiles;
        /// <summary>Of those, the ones that are here and only proven again.</summary>
        private int openChecks;
        /// <summary>Something changed since the wanted files were last gone through.</summary>
        private bool mayAsk;

        private void PlanFiles(RivalState rival)
        {
            NameFiles(rival);
            ForgetOtherTrees(rival);
            rival.StopAsking();
            foreach (RivalFile file in rival.Named)
            {
                bool isHere = rival.Here.Contains(file.Name);
                if (rival.Asked.Contains(file.Name) || (isHere ? rival.Proven.ContainsKey(file.Name) : !rival.Listed.Contains(file.Name)))
                    continue;
                if (isHere && !file.IsTree)
                    rival.Unproven.Add(file);
                else
                    rival.Wanted.Add(file);
            }
            mayAsk = mayCheckParts = isChanged = isIndexDue = true;
        }

        /// <summary>
        /// A standing that was refused since can have wanted other bytes of a tree file than the one in effect does. What
        /// was found right by that file is not right by this one.
        /// </summary>
        private static void ForgetOtherTrees(RivalState rival)
        {
            foreach (RivalFile tree in rival.Named)
            {
                string proof;
                if (tree.IsTree && rival.Proven.TryGetValue(tree.Name, out proof) && proof != tree.Proof)
                    rival.Proven.Remove(tree.Name);
                if (!tree.IsTree || !rival.OpenedTrees.TryGetValue(tree.Name, out proof) || proof == tree.Proof)
                    continue;
                rival.OpenedTrees.Remove(tree.Name);
                foreach (RivalFile flight in rival.Named)
                {
                    if (flight.TreeName != tree.Name)
                        continue;
                    rival.Proven.Remove(flight.Name);
                    rival.Proofs.Remove(flight.Name);
                }
            }
        }

        private static void NameFiles(RivalState rival)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            rival.Named.Clear();
            if (rival.Shared != null)
                rival.Named.AddRange(RivalFile.Of(rival.Shared).FindAll(f => names.Add(f.Name)));
            rival.SharedFiles = rival.Named.Count;
            if (rival.BeforeEnd != null)
                rival.Named.AddRange(RivalFile.Of(rival.BeforeEnd).FindAll(f =>
                    // It counts by itself, so nothing waits for a file that is gone from the rival's folder.
                    (rival.BeforeEnd.Seq != rival.Shared?.Counts?.Share.Seq || rival.Listed.Contains(f.Name) || rival.Here.Contains(f.Name)) && names.Add(f.Name)));
            rival.NamedBy = rival.Shared;
        }

        /// <summary>A frame's part of the work that is not the transport's.</summary>
        private void AskForFiles()
        {
            if (!mayAsk || offline)
                return;
            mayAsk = false;
            bool openedTree = false;
            bool isMoreToCome = !IsSettled;
            foreach (RivalState rival in rivals.Values)
            {
                rival.Wanted = AskFor(rival, rival.Wanted, ref openedTree);
                isMoreToCome |= rival.Wanted.Count > 0;
            }
            // What is new goes before what is only proven again, as long as it can still come in this poll.
            mayAsk |= isMoreToCome && ports.Transport.HasWork;
            foreach (RivalState rival in rivals.Values)
            {
                if (!mayAsk)
                    rival.Unproven = AskFor(rival, rival.Unproven, ref openedTree);
            }
        }

        /// <summary>The files that were not asked for yet: there is no room, or their tree file is still to come.</summary>
        private List<RivalFile> AskFor(RivalState rival, List<RivalFile> files, ref bool openedTree)
        {
            var left = new List<RivalFile>();
            for (int i = 0; i < files.Count; i++)
            {
                RivalFile file = files[i];
                // When all that is open is kept online, what is on this PC does not wait for it.
                bool isFull = openFiles >= MaxOpenFiles && ports.Transport.HasWork;
                bool needsTree = !file.IsTree && file.TreeName != null && rival.Here.Contains(file.TreeName)
                    && rival.Proven.ContainsKey(file.TreeName) && !rival.OpenedTrees.ContainsKey(file.TreeName);
                if (isFull || needsTree && openedTree)
                {
                    mayAsk = true;
                    left.AddRange(files.GetRange(i, files.Count - i));
                    break;
                }
                if (needsTree)
                {
                    OpenTree(rival, file.TreeName);
                    openedTree = true;
                }
                if (file.IsTree || file.TreeName != null && rival.OpenedTrees.ContainsKey(file.TreeName))
                    AskProven(rival, file);
                else if (file.TreeName != null)
                    left.Add(file);
            }
            return left;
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
            rival.OpenedTrees[name] = rival.Proven[name];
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
            bool wasHere = rival.Here.Contains(file.Name);
            rival.Asked.Add(file.Name);
            openFiles++;
            if (wasHere)
                openChecks++;
            Copy(shared + "/" + file.Name, kept + "/" + file.Name, file.MaxBytes, file.Proof, arrival =>
            {
                openFiles--;
                if (wasHere)
                    openChecks--;
                mayAsk = mayCheckParts = isChanged = true;
                // Had the one that was here been right, nobody had looked at the shared one.
                if (!IsFailure(arrival.Reason))
                    rival.Here.Remove(file.Name);
                if (arrival.Reason == null)
                {
                    rival.Here.Add(file.Name);
                    rival.Proven[file.Name] = file.Proof;
                }
                else if (arrival.Reason == RaceReadReasons.OtherBytes || arrival.Reason == RaceReadReasons.TooLarge)
                    NoteWrong(rival, file, arrival);
                else if (arrival.Reason != RaceReadReasons.NotFound)
                    Warn("rival's file not copied: player=" + rival.PlayerId + " file=" + file.Name + " reason=" + arrival.Reason);
                if (then != null)
                    then(arrival.Reason == null);
            });
        }

        /// <summary>
        /// A sync program can still be writing a file under its own name. Only the same wrong bytes for a while
        /// (<see cref="IsWrongForGood"/>) are a changed file (design 7.15): then no standing that names it is in effect.
        /// </summary>
        private void NoteWrong(RivalState rival, RivalFile file, RaceArrival arrival)
        {
            Warn("rival's file is wrong: player=" + rival.PlayerId + " file=" + file.Name + " reason=" + arrival.Reason);
            if (!IsWrongForGood(arrival.SharedPath, arrival.Proof ?? arrival.Reason))
                return;
            bool any = false;
            Standing standing;
            while ((standing = Names(rival, rival.Shared, file) ? rival.Shared : Names(rival, rival.BeforeEnd, file) ? rival.BeforeEnd : null) != null)
            {
                any = true;
                Withdraw(rival, standing, file.Name, file.Proof, WitnessLog.WordChanged);
            }
            // There can be an older one that nobody asked for while this one was in effect.
            if (any)
                WalkAgain(rival);
        }

        /// <summary>Whether the standing wants these bytes of the file; one that wants others is not at fault for them.</summary>
        private bool Names(RivalState rival, Standing standing, RivalFile file)
        {
            if (standing == null)
                return false;
            List<RivalFile> files = RivalFile.Of(standing);
            RivalFile named = files.Find(f => f.Name == file.Name), open;
            return named != null && (ProofIn(rival, files, named, out open) == file.Proof || open != null);
        }
    }
}
