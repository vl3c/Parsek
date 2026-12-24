using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race.Sim
{
    /// <summary>
    /// The rules of the exchange that hold at every moment of a <see cref="RaceSim"/>, and what is true once it
    /// came to rest. Each has a one-word name, which its failure carries. What a person did to a file is left
    /// out of them until it is put back (<see cref="Touch"/>).
    /// </summary>
    internal sealed class RaceSimChecks
    {
        /// <summary>Lines of one scene: its start and end, each deriving and each way the share can be held.</summary>
        private const int LinesPerScene = 12;
        /// <summary>For each thing the player does in it.</summary>
        private const int LinesPerDoing = 4;
        /// <summary>For each standing that is written, goes out or comes in of a rival.</summary>
        private const int LinesPerStanding = 3;
        /// <summary>For a clash that is settled: who it is with, what comes of it, what the player is told, and the standing that says so.</summary>
        private const int LinesPerClash = 4;

        /// <summary>What one PC did so far.</summary>
        private sealed class Record
        {
            internal RaceSimMachine Machine;
            /// <summary>The files in its <c>own/standings/</c>, by number, and what they say.</summary>
            internal readonly SortedDictionary<int, KeyValuePair<byte[], Standing>> Own = new SortedDictionary<int, KeyValuePair<byte[], Standing>>();
            /// <summary>The files it put into the shared folder.</summary>
            internal readonly HashSet<string> Sent = new HashSet<string>(StringComparer.Ordinal);
            internal readonly HashSet<string> Lost = new HashSet<string>(StringComparer.Ordinal);
            internal bool EverLost;
            /// <summary>What the own standings said that got another number, and when: they keep it.</summary>
            internal readonly HashSet<string> Renumbered = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>The numbers in <see cref="Own"/> of what the other PC of the seat wrote.</summary>
            internal readonly HashSet<int> OfAnotherPc = new HashSet<int>();
            /// <summary>A game was killed on it, so what it sent last may not be noted.</summary>
            internal bool WasKilled;
            internal readonly Dictionary<string, int> TakenOfRival = new Dictionary<string, int>(StringComparer.Ordinal);
            /// <summary>The rivals' standings that lay on this PC at the last look; null before the first.</summary>
            internal HashSet<string> OfRivals;
            /// <summary>The rivals of whom a half file lay there for so long that it was taken for a wrong one.</summary>
            internal readonly Dictionary<string, int> Withdrawn = new Dictionary<string, int>(StringComparer.Ordinal);
            /// <summary>The standings of rivals that this game said it applied.</summary>
            internal readonly HashSet<string> Applied = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>The warnings since the game was started.</summary>
            internal readonly HashSet<string> Warnings = new HashSet<string>(StringComparer.Ordinal);
            internal int Lines, MayWrite;
            /// <summary>The highest number its shared folder has of this player as the scene begins.</summary>
            internal int HighestThere;
            /// <summary>The newest own standing is what another PC of the seat wrote: this one's says what its own save holds.</summary>
            internal bool GoesOnFromAnotherPc;
            /// <summary>Why this scene shares nothing, as it said last; null: it does, or has not said.</summary>
            internal string NotShared;

            /// <summary>The newest of <see cref="Own"/> that still reads; null with none.</summary>
            internal Standing Newest => Own.Values.LastOrDefault(o => !Lost.Contains(RacePaths.OwnStanding(o.Value.Seq))).Value;
        }

        /// <summary>The proofs of all standings any PC wrote. One that turns up again came back from the shared folder.</summary>
        private readonly HashSet<string> proofs = new HashSet<string>(StringComparer.Ordinal);
        private readonly FakeSyncedStore store;
        private readonly Func<RaceSimMachine, string, Standing> rivalAsTaken;
        private readonly List<Record> records = new List<Record>();
        /// <summary>Every standing a player ever wrote, by player, number and digest.</summary>
        private readonly HashSet<string> written = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>What a game put under each name of the shared folder.</summary>
        private readonly SortedDictionary<string, byte[]> right = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        /// <summary>What the cloud had first under each name.</summary>
        private readonly Dictionary<string, byte[]> inCloud = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        private readonly HashSet<string> touched = new HashSet<string>(StringComparer.Ordinal);
        private readonly Queue<string> lines = new Queue<string>();
        private readonly List<string> newLines = new List<string>();
        private int eventsSeen;
        private bool everTouched;

        /// <summary>How often a rival's standing was taken that was not the one before.</summary>
        internal int Taken { get; private set; }
        internal int Exported => written.Count;

        /// <summary>
        /// Files that are of no use are deleted in the course of the run: it lasts for weeks, or the clock of a PC went on by the
        /// three days that such a file is kept, which a wrong one can do in an evening.
        /// </summary>
        private bool deletes;

        internal RaceSimChecks(FakeSyncedStore store, Func<RaceSimMachine, string, Standing> rivalAsTaken, bool deletes)
        {
            this.deletes = deletes;
            this.store = store;
            this.rivalAsTaken = rivalAsTaken;
        }

        private Record Of(RaceSimMachine m)
        {
            return records.Find(r => r.Machine == m);
        }

        internal IEnumerable<string> LastLines => lines;

        internal void Hear(string line)
        {
            newLines.Add(line);
            lines.Enqueue(line);
            if (lines.Count > 15)
                lines.Dequeue();
        }

        // ------------------------------------------------------------------ what happens

        internal void Add(RaceSimMachine m)
        {
            records.Add(new Record { Machine = m });
        }

        internal void NewGame(RaceSimMachine m)
        {
            Of(m).Warnings.Clear();
            Of(m).Applied.Clear();
        }

        internal void NewScene(RaceSimMachine m, bool inFlight)
        {
            Record r = Of(m);
            r.Lines = 0;
            r.MayWrite = LinesPerScene;
            r.NotShared = null;
            // What the game is told when it asks, which it does not in a flight. What a person renamed or takes away does
            // not count.
            r.HighestThere = inFlight || m.FolderIsAway || m.SharedFileHeld != null || everTouched ? 0
                : OwnMirror.GivenOut(store.List(m.Name, RacePaths.SharedStandings(m.PlayerId))
                    .Select(f => f.Path.Substring(f.Path.LastIndexOf('/') + 1)).ToArray(), new List<string>()).LastOrDefault();
        }

        internal void NoteDoing(RaceSimMachine m)
        {
            Of(m).MayWrite += LinesPerDoing;
        }

        /// <summary>All of it once more, over the folder that a flight leaves alone.</summary>
        internal void NoteLeaving(RaceSimMachine m)
        {
            Of(m).MayWrite += LinesPerScene;
        }

        internal void NoteKilled(RaceSimMachine m)
        {
            Of(m).WasKilled = true;
        }

        internal void NoteLost(RaceSimMachine m, string ownPath)
        {
            Of(m).Lost.Add(ownPath);
            Of(m).EverLost = true;
        }

        internal void TakeOver(RaceSimMachine copy, RaceSimMachine from)
        {
            Record to = Of(copy), of = Of(from);
            foreach (KeyValuePair<int, KeyValuePair<byte[], Standing>> own in of.Own)
                to.Own.Add(own.Key, own.Value);
        }

        internal void LoseDirectory(RaceSimMachine m)
        {
            Record r = Of(m);
            r.Own.Clear();
            r.Lost.Clear();
            // With it went what it had of the others.
            r.TakenOfRival.Clear();
        }

        /// <summary>By the own standings that still read, which is all the game can know.</summary>
        internal bool AllWereShared(RaceSimMachine m, List<FakePublicState.Flight> flights)
        {
            Record r = Of(m);
            StandingRecording[] known = r.Own.Values.Where(o => !r.Lost.Contains(RacePaths.OwnStanding(o.Value.Seq)))
                .SelectMany(o => o.Value.Recordings).ToArray();
            return flights.All(f => known.Any(x => x.Id == f.Id && x.EndUT >= f.EndUT));
        }

        /// <summary>Its own standings are gone and not brought back yet, so it cannot tell what an older save lacks.</summary>
        internal bool KnowsNothingOfItsOwn(RaceSimMachine m)
        {
            return Of(m).Own.Count == 0 && Of(m).Sent.Count > 0;
        }

        internal bool LacksAShared(RaceSimMachine m, List<FakePublicState.Flight> flights)
        {
            Record r = Of(m);
            return r.Own.Count > 0 && r.Own.Values.Last().Value.Recordings.Exists(x => !flights.Exists(f => f.Id == x.Id && f.EndUT >= x.EndUT));
        }

        private const string NotSharedLine = "[RaceSync] not shared: reason=";

        /// <summary>In its last scene this PC waited for its player to do something.</summary>
        internal bool IsHeldUntilAFlight(RaceSimMachine m)
        {
            string reason = Of(m).NotShared;
            return reason != null && (reason == RaceSync.ReasonWithdrawal || reason.StartsWith(RaceSync.OwnNewestPrefix, StringComparison.Ordinal));
        }

        /// <summary>A person changes this file of the shared folder.</summary>
        internal void Touch(string path)
        {
            touched.Add(path);
            everTouched = true;
        }

        /// <summary>
        /// He puts back what no game can: a changed race file, and the files whose player lost his own copy of one. What
        /// was not there he takes away. All else the games put right.
        /// </summary>
        internal void PutBack()
        {
            foreach (string path in touched.OrderBy(p => p, StringComparer.Ordinal))
            {
                byte[] bytes, there;
                string[] parts = path.Split('/');
                if (!right.TryGetValue(path, out bytes))
                    store.ForeignDelete(path);
                // The race file is written again by any game that has files of its player there.
                else if (path == RaceManifestCodec.RaceFileName ? store.TryReadCloud(path, out there) || !right.Keys.Any(p => p != path && store.TryReadCloud(p, out there))
                    : records.Exists(r => r.EverLost && r.Machine.PlayerId == parts[1]))
                    store.ForeignEdit(path, bytes);
            }
            Look();
        }

        /// <summary>What a person changed or deleted and nobody put back yet; null with none. After it the rules hold for all files again.</summary>
        private string NotPutBack()
        {
            // What no kept standing names any more is of no use to anybody, and stays as it is.
            foreach (string path in touched.Where(p => right.ContainsKey(p) && IsOfUse(p)).OrderBy(p => p, StringComparer.Ordinal))
            {
                byte[] now;
                if (!store.TryReadCloud(path, out now))
                    return path + " is not there again";
                if (!right[path].SequenceEqual(now))
                    return path + " is still another file";
            }
            foreach (string path in touched)
                inCloud.Remove(path);
            touched.RemoveWhere(p => !p.StartsWith(RacePaths.SharedPlayers + "/", StringComparison.Ordinal) || IsOfUse(p));
            return null;
        }

        // ------------------------------------------------------------------ at every moment

        /// <summary>After something this PC did.</summary>
        internal void Look(RaceSimMachine m)
        {
            if (m.Clock.UtcNow < m.EarliestClock)
                m.EarliestClock = m.Clock.UtcNow;
            deletes |= m.Clock.UtcNow - m.EarliestClock >= RaceSync.DeletedAfter;
            LookAtOwn(Of(m));
            LookAtLog(Of(m));
            Look();
            if (!m.Joined)
                return;
            LookAtWhatCameIn(Of(m));
            LookAtCounts(m);
            foreach (string rival in records.Select(r => r.Machine.PlayerId).Distinct())
            {
                if (rival != m.PlayerId)
                    LookAtRival(Of(m), rival);
            }
        }

        /// <summary>After something that happened to the shared folder.</summary>
        internal void Look()
        {
            if (eventsSeen == store.Schedule.Events.Count)
                return;
            for (; eventsSeen < store.Schedule.Events.Count; eventsSeen++)
            {
                SimEvent e = store.Schedule.Events[eventsSeen];
                if (e.Path == null || touched.Contains(e.Path))
                    continue;
                if (e.Kind == SimEventKind.LocalWrite)
                    LookAtSent(e);
                byte[] first, now;
                if (!store.TryReadCloud(e.Path, out now))
                    now = null;
                if (!inCloud.TryGetValue(e.Path, out first))
                {
                    if (now != null)
                        inCloud.Add(e.Path, now);
                }
                else if (now == null && deletes && !IsOfUse(e.Path))
                    inCloud.Remove(e.Path);
                else if (IsSharedSeat(e.Path))
                    inCloud.Remove(e.Path);
                else if (now == null || !first.SequenceEqual(now))
                    throw new SimFailure("overwritten", e.Path + " in the shared folder is " + (now == null ? "gone" : "another file") + " now");
            }
            foreach (Record r in records)
                LookAtShared(r);
        }

        /// <summary>
        /// Whether a file of the shared folder has to be there still, by what its player put there: one of the last 20
        /// standings, or a file that one of the last 3 names. No milestone and no end is in these races.
        /// </summary>
        private bool IsOfUse(string path)
        {
            string name = path.Substring(path.LastIndexOf('/') + 1);
            RaceFileName file;
            if (!RaceFileNames.TryParse(name, out file, out _))
                return true;
            return IsOfUse(path, file, NewestShared(path.Split('/')[1], KeepRule.StandingsKept));
        }

        private static bool IsOfUse(string path, RaceFileName file, Standing[] newest)
        {
            return file.FileKind == RaceFileKind.Standing ? newest.Any(s => s.Seq == file.Seq)
                : newest.Take(KeepRule.StandingsWithFiles).Any(s => Named(s).Contains(path));
        }

        /// <summary>The last standings that the player's PC put into the shared folder, the newest first.</summary>
        private Standing[] NewestShared(string playerId, int count)
        {
            return records.Where(r => r.Machine.PlayerId == playerId)
                .SelectMany(r => r.Own.Where(o => r.Sent.Contains(RacePaths.SharedStandings(playerId) + "/" + RaceFileNames.Standing(o.Key))))
                .Select(o => o.Value.Value).OrderByDescending(s => s.Seq).Take(count).ToArray();
        }

        /// <summary>
        /// Its files may be gone. Without a week going by too when two PCs play the seat: one puts back a standing of the
        /// other that is too old to have its files kept.
        /// </summary>
        private bool IsOld(Standing s)
        {
            return (deletes || records.Count(r => r.Machine.PlayerId == s.PlayerId) > 1) && !NewestShared(s.PlayerId, KeepRule.StandingsWithFiles).Any(n => n.Seq <= s.Seq);
        }

        /// <summary>Nothing that is of no use is left after a week, in the shared folder and on every PC.</summary>
        internal void LookAtClutter()
        {
            foreach (Record r in records)
            {
                string old = store.List(r.Machine.Name, RacePaths.SharedPlayers).Select(f => f.Path).FirstOrDefault(p => !IsOfUse(p));
                if (old != null)
                    throw new SimFailure("clutter", old + " is still there on " + r.Machine.Name);
                foreach (string directory in r.Machine.Files.Files.Keys.Where(p => p.StartsWith("rivals/", StringComparison.Ordinal) && p.Split('/').Length > 2)
                    .Select(p => "rivals/" + p.Split('/')[1]).Distinct().Concat(new[] { "own" }).ToArray())
                    LookAtClutter(r.Machine, directory + "/");
            }
        }

        /// <summary>By the standings that this PC has: one that nobody looked at in time never came to a rival.</summary>
        private static void LookAtClutter(RaceSimMachine m, string directory)
        {
            var standings = new List<Standing>();
            foreach (KeyValuePair<string, byte[]> file in m.Files.Files.Where(f => f.Key.StartsWith(directory + "standings/", StringComparison.Ordinal)))
            {
                Standing standing;
                Assert.True(StandingCodec.TryRead(file.Value, out standing, out _), file.Key);
                standings.Add(standing);
            }
            Standing[] newest = standings.OrderByDescending(s => s.Seq).Take(KeepRule.StandingsKept).ToArray();
            foreach (string path in m.Files.Files.Keys.Where(p => p.StartsWith(directory, StringComparison.Ordinal)))
            {
                RaceFileName file;
                string rest = path.Substring(directory.Length);
                if (RaceFileNames.TryParse(rest.Substring(rest.LastIndexOf('/') + 1), out file, out _)
                    && !IsOfUse(RacePaths.SharedPlayer(newest[0].PlayerId) + "/" + rest, file, newest))
                    throw new SimFailure("clutter", path + " is still there on " + m.Name);
            }
        }

        /// <summary>A file that a game put into the shared folder is the own one of that name.</summary>
        private void LookAtSent(SimEvent e)
        {
            byte[] bytes;
            if (!store.TryPeek(e.Machine, e.Path, out bytes))
                return;
            string name = e.Path.Substring(e.Path.LastIndexOf('/') + 1);
            RaceFileName file;
            bool isRight = !RaceFileNames.TryParse(name, out file, out _) || (file.FileKind == RaceFileKind.Standing
                ? records.Exists(r => r.Machine.Name == e.Machine && r.Own.ContainsKey(file.Seq) && r.Own[file.Seq].Key.SequenceEqual(bytes))
                : RaceHash.Name64(bytes) == file.Hash);
            if (!isRight)
                throw new SimFailure("bytes", e.Machine + " put wrong bytes under " + e.Path);
            if (!right.ContainsKey(e.Path))
                right.Add(e.Path, bytes);
            Record writer = records.Find(r => r.Machine.Name == e.Machine);
            // One that waits for a damaged file is passed over and goes out later, and one that was out can go there again.
            if (file.FileKind == RaceFileKind.Standing && !writer.EverLost && !everTouched && !records.Exists(r => r.Machine.PlayerId == writer.Machine.PlayerId && r.Sent.Contains(e.Path))
                && writer.Sent.Any(p => p.EndsWith(RaceFileNames.StandingSuffix, StringComparison.Ordinal) && string.CompareOrdinal(p, e.Path) > 0))
                throw new SimFailure("turn", e.Machine + " shares " + name + " after a newer one");
            writer.Sent.Add(e.Path);
        }

        /// <summary>
        /// No standing is in the shared folder of the PC that wrote it before every file it names. On other PCs it
        /// can be: a sync program keeps to no order.
        /// </summary>
        private void LookAtShared(Record r)
        {
            foreach (KeyValuePair<int, KeyValuePair<byte[], Standing>> own in r.Own)
            {
                string path = RacePaths.SharedStandings(r.Machine.PlayerId) + "/" + RaceFileNames.Standing(own.Key);
                byte[] there;
                if (!r.Sent.Contains(path) || IsOld(own.Value.Value) || touched.Contains(path) || !store.TryPeek(r.Machine.Name, path, out there) || !there.SequenceEqual(own.Value.Key))
                    continue;
                string missing = PlainRivalReader.FirstMissing(store, r.Machine.Name, own.Value.Value, false,
                    // One that another PC of the seat sent may still be on its way to this one.
                    p => touched.Contains(p) || (!r.Sent.Contains(p) || store.IsPlaceholder(r.Machine.Name, p)) && store.Exists(r.Machine.Name, p));
                if (missing != null)
                    throw new SimFailure("order", r.Machine.Name + " shares " + RaceFileNames.Standing(own.Key) + " without its file " + missing);
            }
        }

        /// <summary>Two PCs play the seat whose file this is. Each writes over what the other wrote, until one of them stops.</summary>
        private bool IsSharedSeat(string path)
        {
            string[] parts = path.Split('/');
            return parts.Length > 2 && records.Count(r => r.Machine.PlayerId == parts[1]) > 1;
        }

        /// <summary>Forgets the own standings that got another number: only one that never went out may.</summary>
        private void ForgetRenumbered(Record r)
        {
            if (!newLines.Exists(l => l.Contains("own standings renumbered: ")))
                return;
            foreach (int seq in r.Own.Keys.ToArray())
            {
                string name = RaceFileNames.Standing(seq), path = RacePaths.SharedStandings(r.Machine.PlayerId) + "/" + name;
                if (r.Lost.Contains(RacePaths.OwnStanding(seq)) || r.Machine.Files.Files.ContainsKey(RacePaths.OwnStanding(seq))
                    || deletes && r.Sent.Contains(path) && !IsSharedSeat(path) && !IsOfUse(path))
                    continue;
                if (r.Sent.Contains(path) && !r.WasKilled)
                    throw new SimFailure("renumbered", r.Machine.Name + " took back " + name + ", which is out");
                r.Renumbered.Add(SaidWhen(r.Own[seq].Value));
                r.Own.Remove(seq);
            }
        }

        private void LookAtOwn(Record r)
        {
            ForgetRenumbered(r);
            foreach (string name in r.Machine.Files.Files.Keys.Where(p => p.StartsWith(RacePaths.OwnStandings + "/", StringComparison.Ordinal))
                .OrderBy(p => p, StringComparer.Ordinal).ToArray())
            {
                byte[] bytes = r.Machine.Files.Files[name];
                RaceFileName file;
                RaceFileNames.TryParse(name.Substring(RacePaths.OwnStandings.Length + 1), out file, out _);
                KeyValuePair<byte[], Standing> known;
                if (!r.Own.TryGetValue(file.Seq, out known))
                    LookAtNew(r, file.Seq, bytes);
                // It came back from the shared folder.
                else if (r.Lost.Contains(name) && known.Key.SequenceEqual(bytes))
                    r.Lost.Remove(name);
                else if (!r.Lost.Contains(name) && known.Key != bytes && !known.Key.SequenceEqual(bytes))
                    throw new SimFailure("number", r.Machine.Name + " gave the number " + file.Seq.ToString(CultureInfo.InvariantCulture) + " out twice");
            }
        }

        private void LookAtNew(Record r, int seq, byte[] bytes)
        {
            RaceSimMachine m = r.Machine;
            Standing s, before = r.Newest;
            string reason, name = m.Name + " " + RaceFileNames.Standing(seq);
            if (!StandingCodec.TryRead(bytes, out s, out reason))
                throw new SimFailure("whole", name + " does not read: " + reason);
            if (!proofs.Add(RaceHash.Proof256(bytes)))
            {
                r.Own.Add(seq, new KeyValuePair<byte[], Standing>(bytes, s));
                r.MayWrite += LinesPerStanding;
                r.GoesOnFromAnotherPc = records.Exists(o => o != r && o.Machine.PlayerId == m.PlayerId);
                if (r.GoesOnFromAnotherPc)
                    r.OfAnotherPc.Add(seq);
                return;
            }
            // Killed while it gave its standings other numbers: until it does so again it has some of them twice.
            if (r.WasKilled && !IsAlone(r) && r.Own.Values.Any(o => SaidWhen(o.Value) == SaidWhen(s)))
            {
                r.Own.Add(seq, new KeyValuePair<byte[], Standing>(bytes, s));
                r.MayWrite += LinesPerStanding;
                written.Add(KeyOf(s));
                return;
            }
            if (s.Seq != seq || s.PlayerId != m.PlayerId || (IsAlone(r) && !everTouched ? seq != LastOwn(r) + 1 : seq <= LastOwn(r))
                || s.PrevSeq != (before != null ? before.Seq : 0) || before != null && s.PrevHash != RaceHash.Proof256(r.Own[before.Seq].Key))
                throw new SimFailure("chain", name + " does not go on from " + (before != null ? before.Seq : 0).ToString(CultureInfo.InvariantCulture));
            if (seq <= r.HighestThere && !everTouched)
                throw new SimFailure("taken", name + " has a number that is in the shared folder already, up to "
                    + r.HighestThere.ToString(CultureInfo.InvariantCulture));
            bool isRenumbered = r.Renumbered.Contains(SaidWhen(s));
            if (s.ExportedRealTime > m.Clock.UtcNow && !isRenumbered)
                throw new SimFailure("stamp", name + " is dated ahead of its own clock");
            Standing said = r.GoesOnFromAnotherPc ? null : r.Own.Values.LastOrDefault().Value, sent = r.GoesOnFromAnotherPc ? null : NewestSent(r);
            r.GoesOnFromAnotherPc = false;
            // What has another number now was asked this under its first one, before the player may have flown it again.
            if (sent != null && !isRenumbered)
            {
                foreach (StandingRecording was in sent.Recordings)
                {
                    if (!s.Recordings.Exists(x => x.Id == was.Id) && !m.TakenBack.Contains(was.Id))
                        throw new SimFailure("vanished", was.Id + " is not in " + name + ", and its player never took it back");
                }
            }
            // One that is damaged and was never out nobody knows.
            if (said != null && !isRenumbered && said == before && m.Today != null && !m.LookIsNews && FlightsOf(s) != FlightsOf(said))
                throw new SimFailure("look", name + " says " + FlightsOf(s) + " after " + FlightsOf(said) + ", and its player only looks at an older save");
            foreach (string path in s.Recordings.SelectMany(x => new[] { RacePaths.OwnPayload + "/" + RaceFileNames.Payload(x.Id, x.Prec, RaceFileNames.TrajectorySuffix),
                RacePaths.OwnPayload + "/" + RaceFileNames.Payload(x.Id, x.Ghost, RaceFileNames.GhostSuffix) })
                .Concat(s.Trees.Select(t => RacePaths.OwnTrees + "/" + RaceFileNames.Payload(t.Id, t.Hash, RaceFileNames.TreeSuffix))))
            {
                byte[] file;
                if (!r.Lost.Contains(path) && (!m.Files.Files.TryGetValue(path, out file)
                    || RaceHash.Name64(file) != path.Substring(path.IndexOf('.') + 1, RaceHash.NameLength)))
                    throw new SimFailure("own-files", name + " names " + path + ", which is not there");
            }
            r.Own.Add(seq, new KeyValuePair<byte[], Standing>(bytes, s));
            r.MayWrite += LinesPerStanding;
            written.Add(KeyOf(s));
        }

        private static int LastOwn(Record r)
        {
            return r.Own.Count > 0 ? r.Own.Keys.Last() : 0;
        }

        private bool IsAlone(Record r)
        {
            return records.Count(o => o.Machine.PlayerId == r.Machine.PlayerId) == 1;
        }

        /// <summary>
        /// The newest of its own standings that a PC of its player put into the shared folder; null with none. A
        /// damaged own one that never got there showed no rival its flights, and the game cannot know them either.
        /// </summary>
        private Standing NewestSent(Record r)
        {
            string shared = RacePaths.SharedStandings(r.Machine.PlayerId) + "/";
            KeyValuePair<int, KeyValuePair<byte[], Standing>> sent = r.Own.LastOrDefault(own => records.Exists(o => o.Sent.Contains(shared + RaceFileNames.Standing(own.Key))));
            return r.OfAnotherPc.Contains(sent.Key) ? null : sent.Value.Value;
        }

        private static string SaidWhen(Standing s)
        {
            return RaceTimestamp.Format(s.ExportedRealTime) + " " + FlightsOf(s);
        }

        private static string FlightsOf(Standing s)
        {
            return string.Join(" ", s.Recordings.Select(x => x.Id + ":" + x.EndUT.ToString("R", CultureInfo.InvariantCulture)));
        }

        private static string KeyOf(Standing s)
        {
            return s.PlayerId + "/" + s.Seq.ToString(CultureInfo.InvariantCulture) + "/" + StandingCodec.Digest(s) + "/" + RaceTimestamp.Format(s.ExportedRealTime);
        }

        private void LookAtRival(Record r, string rival)
        {
            Standing taken = rivalAsTaken(r.Machine, rival);
            int before;
            r.TakenOfRival.TryGetValue(rival, out before);
            string name = r.Machine.Name + " goes by " + (taken != null ? RaceFileNames.Standing(taken.Seq) : "nothing") + " of " + rival;
            if (taken != null && !written.Contains(KeyOf(taken)))
                throw new SimFailure("invented", name + ", which he never shared");
            // A file that is changed, or stays cut off for days, can take a standing away again.
            if ((taken != null ? taken.Seq : 0) < before && !everTouched && !r.Withdrawn.ContainsKey(rival))
                throw new SimFailure("back", name + " after " + before.ToString(CultureInfo.InvariantCulture));
            // An older one that is taken instead does not end it.
            if (taken != null && taken.Seq > before && r.Withdrawn.TryGetValue(rival, out int withdrawn) && taken.Seq >= withdrawn)
                r.Withdrawn.Remove(rival);
            r.TakenOfRival[rival] = taken != null ? taken.Seq : 0;
            string says = MarksOn(r.Machine, rival);
            // Half a file that stays so for days passes for a changed one until the rest is there.
            if (says != null && !everTouched && !r.Withdrawn.ContainsKey(rival))
                throw new SimFailure("accused", r.Machine.Name + " says of " + rival + ", whose files nobody changed: " + says);
            if (taken == null)
                return;
            foreach (string path in IsOld(taken) ? new string[0] : Named(taken))
            {
                // A copied save brings the rival's files along, before the folder on that PC has them.
                if (!touched.Contains(path) && !store.Exists(r.Machine.Name, path) && !IsInTheSave(r.Machine, path))
                    throw new SimFailure("incomplete", name + ", whose file " + path + " is not there");
            }
            if (taken.Seq == before)
                return;
            Taken++;
        }

        /// <summary>
        /// This player's standings say what he had seen when he wrote them, so what comes in before a flight that he has flown is
        /// in one would pass for seen before it. What lies there already was seen, also when the game has yet to read it.
        /// </summary>
        private static void LookAtWhatCameIn(Record r)
        {
            string[] there = r.Machine.Files.Files.Keys.Where(IsRivalStanding).ToArray();
            string came = r.OfRivals != null ? there.FirstOrDefault(path => !r.OfRivals.Contains(path)) : null;
            r.OfRivals = new HashSet<string>(there, StringComparer.Ordinal);
            if (came == null)
                return;
            if (r.Machine.InFlight || r.Machine.Flies)
                throw new SimFailure("ahead", r.Machine.Name + " takes in " + came + " while a mission is flown");
            FakePublicState.Flight waits = r.Machine.Flights.Find(f => IsNotOut(r, f));
            if (waits != null)
                throw new SimFailure("ahead", r.Machine.Name + " takes in " + came + " while the own flight " + waits.Id + " is in no standing yet");
        }

        /// <summary>Whether the save has its own copy of a rival's shared file, whatever its folder is named.</summary>
        private static bool IsInTheSave(RaceSimMachine m, string path)
        {
            string name = path.Substring(path.LastIndexOf('/'));
            return m.Files.Files.Keys.Any(f => f.StartsWith("rivals/", StringComparison.Ordinal) && f.EndsWith(name, StringComparison.Ordinal));
        }

        private static bool IsRivalStanding(string path)
        {
            return path.StartsWith("rivals/", StringComparison.Ordinal) && path.Contains("/standings/");
        }

        /// <summary>
        /// A flight that cannot be read for good keeps nobody waiting.
        /// </summary>
        private static bool IsNotOut(Record r, FakePublicState.Flight flight)
        {
            string held;
            return !r.Own.Values.Any(o => o.Value.Recordings.Exists(x => x.Id == flight.Id && x.EndUT >= flight.EndUT))
                && (!r.Machine.Held.TryGetValue(flight.Tree, out held) || held == "files-dirty");
        }

        /// <summary>
        /// "Receiving: n of m files are here" (<see cref="RaceSettingsText"/>): of what each rival's standing names, those that are on
        /// this PC, and in all their sum.
        /// </summary>
        private static void LookAtCounts(RaceSimMachine m)
        {
            SyncResult result = m.Result;
            if (result == null)
                return;
            int done = 0;
            foreach (RivalStandingVerdict verdict in result.Verdicts.Where(v => v.Shared != null))
            {
                string shared = RacePaths.SharedPlayer(verdict.PlayerId);
                string[] named = Named(verdict.Shared).Distinct().ToArray();
                int here = named.Count(path => m.Files.Files.ContainsKey(verdict.CacheDir + path.Substring(shared.Length)));
                // What came in is counted in the next frame, which can be in the next scene.
                bool isRight = verdict.FilesDone == here || m.IsAtWork && verdict.FilesDone < here;
                if (!isRight || verdict.FilesTotal != named.Length)
                    throw new SimFailure("count", string.Format(CultureInfo.InvariantCulture, "{0} counts {1} of {2} files of {3}, and {4} of {5} are there",
                        m.Name, verdict.FilesDone, verdict.FilesTotal, verdict.PlayerId, here, named.Length));
                done += verdict.FilesDone;
            }
            // No game here has an end date, so no file is counted but those of the standings in effect.
            if (result.FilesDone != done || result.FilesDone > result.FilesTotal)
                throw new SimFailure("count", string.Format(CultureInfo.InvariantCulture, "{0} says {1} of {2}, and its rivals' files are {3}",
                    m.Name, result.FilesDone, result.FilesTotal, done));
        }

        /// <summary>
        /// What a PC holds against a rival's files; null when it is nothing. Two PCs on one seat do give one number to
        /// two files, so of theirs nothing is said here.
        /// </summary>
        private string MarksOn(RaceSimMachine m, string rival)
        {
            RivalStandingVerdict? verdict = m.VerdictOf(rival);
            if (verdict == null || records.Select(r => r.Machine.PlayerId).Distinct().Count() < records.Count)
                return null;
            string[] all = verdict.Value.Marks.Concat(verdict.Value.Disagreements).ToArray();
            return all.Length > 0 ? string.Join(", ", all) : null;
        }

        private static IEnumerable<string> Named(Standing s)
        {
            string payload = RacePaths.SharedPayload(s.PlayerId) + "/";
            return s.Recordings.SelectMany(x => new[] { payload + RaceFileNames.Payload(x.Id, x.Prec, RaceFileNames.TrajectorySuffix),
                payload + RaceFileNames.Payload(x.Id, x.Ghost, RaceFileNames.GhostSuffix) })
                .Concat(s.Trees.Select(t => RacePaths.SharedTrees(s.PlayerId) + "/" + RaceFileNames.Payload(t.Id, t.Hash, RaceFileNames.TreeSuffix)));
        }

        /// <summary>
        /// A scene says a handful of things, however many frames it lasts, a warning comes once in a game, and
        /// nothing fails but in a game that is killed.
        /// </summary>
        private void LookAtLog(Record r)
        {
            string[] heard = newLines.Where(l => l.Contains("[RaceSync]") || l.Contains("[RaceExport]")).ToArray();
            newLines.Clear();
            foreach (string line in heard)
            {
                r.Lines++;
                Match withdrawn = Regex.Match(line, "rival's standing withdrawn: player=(\\S+) seq=(\\d+)");
                if (withdrawn.Success)
                    r.Withdrawn[withdrawn.Groups[1].Value] = int.Parse(withdrawn.Groups[2].Value, CultureInfo.InvariantCulture);
                int reason = line.IndexOf(NotSharedLine, StringComparison.Ordinal);
                if (reason >= 0)
                    r.NotShared = line.Substring(reason + NotSharedLine.Length);
                else if (line.Contains("[RaceSync] exported seq=") || line.Contains("[RaceSync] nothing new: "))
                    r.NotShared = null;
                // One line for each standing that had the mark.
                if (line.Contains("rival's mark cleared: "))
                    r.MayWrite++;
                if (line.Contains("copied out seq=") || line.Contains("standing passed over")
                    || line.Contains("rival's standing applied: ") && r.Applied.Add(line))
                    r.MayWrite += LinesPerStanding;
                if (line.Contains("[RaceSync] Message posted: "))
                    r.MayWrite += LinesPerClash;
                if (line.Contains("[ERROR]") && !r.Machine.Disk.Killed)
                    throw new SimFailure("error", line);
                // That the folder is away is said each time it goes.
                if (line.Contains("[WARN]") && !line.Contains("state=Offline"))
                {
                    if (!r.Warnings.Add(line))
                        throw new SimFailure("log", r.Machine.Name + " warns again: " + line);
                    r.MayWrite++;
                }
            }
            if (r.Lines > r.MayWrite)
                throw new SimFailure("log", r.Machine.Name + " wrote " + r.Lines.ToString(CultureInfo.InvariantCulture)
                    + " lines in one scene, and it had things to say for " + r.MayWrite.ToString(CultureInfo.InvariantCulture));
        }

        // ------------------------------------------------------------------ at rest

        /// <summary>What is not as it has to be once nothing changes any more; null when all is.</summary>
        internal string WhatIsOpen(SimShape shape)
        {
            string wrong = NotPutBack();
            if (wrong != null)
                return wrong;
            foreach (Record r in records)
            {
                RaceSimMachine m = r.Machine;
                string held = m.Share ?? "nothing";
                // Of two PCs on one seat one goes on, or both have stopped. One that finds a history there that is not its
                // own shares nothing.
                bool isStopped = held.EndsWith(RaceSync.ReasonTwoComputers, StringComparison.Ordinal);
                if ((isStopped || held.Contains(RaceSync.SharedNewerPrefix)) && records.Exists(o => o != r && o.Machine.PlayerId == m.PlayerId
                    && (o.Machine.Share == "UpToDate" || isStopped && o.Machine.Share.EndsWith(RaceSync.ReasonTwoComputers, StringComparison.Ordinal))))
                    continue;
                if (held != "UpToDate")
                    return m.Name + " says " + held;
                if (m.Result != null && (m.Result.IsArriving || m.Result.FilesDone != m.Result.FilesTotal))
                    return string.Format(CultureInfo.InvariantCulture, "{0} says to be receiving, {1} of {2}", m.Name, m.Result.FilesDone, m.Result.FilesTotal);
                if (r.Own.Count == 0)
                    return m.Name + " has no standing";
                Standing newest = r.Own.Values.Last().Value;
                string differs = Differs(newest, m);
                if (differs != null)
                    return m.Name + " shares " + RaceFileNames.Standing(newest.Seq) + ", where " + differs;
                // Of a file that does not read any more nobody knows the date.
                if (newest == r.Newest && newest.ExportedRealTime > m.Clock.UtcNow.AddMinutes(5))
                    return m.Name + " is still dated by a wrong clock";
                byte[] there;
                if (!store.TryReadCloud(RacePaths.SharedStandings(m.PlayerId) + "/" + RaceFileNames.Standing(newest.Seq), out there) || !there.SequenceEqual(r.Own[newest.Seq].Key))
                    return RaceFileNames.Standing(newest.Seq) + " in the shared folder is not that of " + m.Name;
                foreach (Record other in records)
                {
                    // While the own share is held nothing of the rivals comes in.
                    if (other.Machine.PlayerId == m.PlayerId || shape == SimShape.TwoPcsOneSeat && other.Machine.Share != "UpToDate")
                        continue;
                    Standing seen = rivalAsTaken(other.Machine, m.PlayerId);
                    // A rival can have taken the other PC's file of a number. RaceSim.FlyOnAfterTheFight sees to those.
                    if (seen == null || IsAlone(r) && KeyOf(seen) != KeyOf(newest))
                        return other.Machine.Name + " goes by " + (seen != null ? RaceFileNames.Standing(seen.Seq) : "nothing") + " of " + m.Name
                            + ", whose newest is " + RaceFileNames.Standing(newest.Seq);
                    string says = MarksOn(other.Machine, m.PlayerId);
                    if (says != null)
                        return other.Machine.Name + " still says of " + m.Name + ", whose files are as they were: " + says;
                }
            }
            return (shape == SimShape.Race ? SameSiteOrLook() : null) ?? IncompleteAnywhere();
        }

        /// <summary>
        /// All but the first joined at one moment, on one site, and all in one look. No look is worn twice, and of two on one site
        /// the later has flown. Each says the site that his own game is played at.
        /// </summary>
        private string SameSiteOrLook()
        {
            Standing[] players = records.Select(r => r.Own.Values.Last().Value).OrderBy(s => s.PlayerId, StringComparer.Ordinal).ToArray();
            for (int i = 0; i < players.Length; i++)
            {
                Standing later = players[i];
                RaceSimMachine m = records.Find(r => r.Machine.PlayerId == later.PlayerId).Machine;
                if (later.Look.SiteSlot != m.Site)
                    return m.Name + " says another site than " + m.Site.ToString(CultureInfo.InvariantCulture) + ", where he plays";
                Standing earlier = players.Take(i).FirstOrDefault(p => p.Look.SiteSlot == later.Look.SiteSlot);
                if (earlier != null && later.Recordings.Count == 0)
                    return m.Name + " has not flown and stays on the site of " + earlier.Look.DisplayName;
                if (players.Take(i).Any(p => p.Look.Look == later.Look.Look))
                    return m.Name + " has a look that is taken";
            }
            return null;
        }

        /// <summary>The PC of a seat with two of them that goes on; null when both have stopped.</summary>
        internal RaceSimMachine GoesOn(string playerId)
        {
            return records.Where(r => r.Machine.PlayerId == playerId && r.Machine.Share == "UpToDate").OrderBy(r => LastOwn(r)).LastOrDefault()?.Machine;
        }

        /// <summary>The rivals go by the newest standing of this PC.</summary>
        internal bool IsKnownToAll(RaceSimMachine m)
        {
            return records.TrueForAll(o => o.Machine.PlayerId == m.PlayerId || rivalAsTaken(o.Machine, m.PlayerId) != null
                && KeyOf(rivalAsTaken(o.Machine, m.PlayerId)) == KeyOf(Of(m).Newest));
        }

        /// <summary>Every standing that anybody can see now has all its files, on every PC.</summary>
        private string IncompleteAnywhere()
        {
            foreach (Record r in records)
            {
                foreach (SyncedFileInfo file in store.List(r.Machine.Name, RacePaths.SharedPlayers))
                {
                    byte[] bytes;
                    Standing s;
                    if (!RaceFileNames.TryParse(file.Path.Substring(file.Path.LastIndexOf('/') + 1), out _, out _)
                        || !file.Path.EndsWith(RaceFileNames.StandingSuffix, StringComparison.Ordinal) || touched.Contains(file.Path))
                        continue;
                    string reason;
                    if (!store.TryOpen(r.Machine.Name, file.Path, out bytes, out _) || !StandingCodec.TryRead(bytes, out s, out reason))
                        return file.Path + " does not read on " + r.Machine.Name;
                    string missing = IsOld(s) ? null : PlainRivalReader.FirstMissing(store, r.Machine.Name, s, true, touched.Contains);
                    if (missing != null)
                        return file.Path + " is without " + missing + " on " + r.Machine.Name;
                }
            }
            return null;
        }

        /// <summary>What the standing says otherwise than the save; null when they are the same.</summary>
        private static string Differs(Standing s, RaceSimMachine m)
        {
            foreach (StandingRecording rec in s.Recordings)
            {
                if (!m.Flights.Exists(f => f.Id == rec.Id))
                    return rec.Id + " is still there";
            }
            foreach (FakePublicState.Flight f in m.Flights)
            {
                StandingRecording rec = s.Recordings.Find(x => x.Id == f.Id);
                if (rec.Id == null)
                    return f.Id + " is missing";
                string name;
                if (rec.Prec != RaceHash.Name64(f.Bytes("Prec")) || rec.Ghost != RaceHash.Name64(f.Bytes("Ghost")) || rec.EndUT != f.EndUT
                    || rec.TreeId != f.Tree || !s.VesselNames.TryGetValue(f.Id, out name) || name != f.Name)
                    return f.Id + " is an older one";
            }
            return null;
        }
    }
}
