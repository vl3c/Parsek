using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.Race.Sim
{
    /// <summary>
    /// The transport of one simulated machine (multiplayer R3E-16): between its view of a
    /// <see cref="FakeSyncedStore"/> and its race folder in memory, by the rules of the port. A file the
    /// store lists as a placeholder is read from the fourth poll on, counted from the one in which a step
    /// first looked at it, as the real one does with a sync program that does not bring it by itself.
    /// </summary>
    internal sealed class FakeRaceTransport : IRaceTransport
    {
        private readonly FakeSyncedStore store;
        private readonly string machine;
        private readonly IRaceFolder local;
        /// <summary>In the order asked for.</summary>
        private readonly List<KeyValuePair<string, Action>> open = new List<KeyValuePair<string, Action>>();
        private readonly Dictionary<string, int> asleepSince = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>The open requests for a placeholder that a step looked at in this poll.</summary>
        private readonly HashSet<string> looked = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The proof of the file that is on this machine already, of every open request for one that is.</summary>
        private readonly Dictionary<string, string> kept = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, RaceCopyRequest> unlooked = new Dictionary<string, RaceCopyRequest>(StringComparer.Ordinal);
        private List<RaceArrival> arrivals = new List<RaceArrival>();
        private int poll;

        /// <summary>The folder is not there: a drive that is not plugged in.</summary>
        internal bool Missing;
        /// <summary>How often the folder was asked anew.</summary>
        internal int Polls => poll;
        /// <summary>What a step waits for the disk, in milliseconds.</summary>
        internal int StepMs;
        /// <summary>How many requests a step answers.</summary>
        internal int PerStep = int.MaxValue;
        /// <summary>Why a request for a path fails.</summary>
        internal readonly Dictionary<string, string> Fails = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Every file put into the shared folder, in order.</summary>
        internal readonly List<string> Sent = new List<string>();
        /// <summary>Every file deleted there.</summary>
        internal readonly List<string> Deleted = new List<string>();
        /// <summary>Every file compared with the one that is there.</summary>
        internal readonly List<string> Compared = new List<string>();
        /// <summary>Every file whose bytes were asked for, in order.</summary>
        internal readonly List<string> Proven = new List<string>();
        /// <summary>Every shared file that was asked for, in order.</summary>
        internal readonly List<string> AskedFor = new List<string>();
        /// <summary>The most of those that were open at a time.</summary>
        internal int MostOpen;

        internal FakeRaceTransport(FakeSyncedStore store, string machine, IRaceFolder local)
        {
            this.store = store;
            this.machine = machine;
            this.local = local;
        }

        public void BeginPoll()
        {
            poll++;
            looked.Clear();
        }

        public bool HasWork => arrivals.Count > 0 || open.Any(o => !IsAsleep(o.Key) || !looked.Contains(o.Key));

        public void RequestListing(string directory, int maxEntries, bool withStamps = false)
        {
            Add("list ", directory, () =>
            {
                IReadOnlyList<SyncedFileInfo> files = store.List(machine, directory);
                string[] names = files.Select(f => f.Path.Substring(directory.Length + 1).Split('/')[0])
                    .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Answer(new RaceArrival { SharedPath = directory, IsListing = true, Names = names.Length <= maxEntries ? names : null,
                    Stamps = withStamps && names.Length <= maxEntries
                        ? Array.ConvertAll(names, n => files.FirstOrDefault(f => f.Path == directory + "/" + n).Stamp ?? "") : null,
                    Reason = names.Length <= maxEntries ? null : RaceReadReasons.TooManyEntries });
            });
        }

        public void RequestCopy(RaceCopyRequest request)
        {
            string kind = request.Direction == RaceCopyDirection.ToShared ? "out " : "in ";
            if (request.Direction == RaceCopyDirection.ToLocal)
            {
                AskedFor.Add(request.SharedPath);
                kept.Remove(request.SharedPath);
                if (request.Proof != null)
                    unlooked[kind + request.SharedPath] = request;
            }
            Add(kind, request.SharedPath, () => Copy(request));
            MostOpen = Math.Max(MostOpen, open.Count(o => o.Key.StartsWith("in ")));
        }

        public void RequestProof(RaceCopyRequest request)
        {
            Add("proof ", request.SharedPath, () =>
            {
                byte[] bytes = null;
                string reason = !store.Exists(machine, request.SharedPath) ? RaceReadReasons.NotFound
                    : store.IsPlaceholder(machine, request.SharedPath) ? RaceReadReasons.KeptOnline : null;
                if (reason == null)
                {
                    Proven.Add(request.SharedPath);
                    store.TryOpen(machine, request.SharedPath, out bytes, out _);
                    reason = Check(request, bytes);
                }
                Answer(new RaceArrival { SharedPath = request.SharedPath, IsProof = true, Reason = reason,
                    Proof = bytes != null && reason != RaceReadReasons.TooLarge ? RaceHash.Proof256(bytes) : null });
            });
        }

        public void Forget(string sharedPath)
        {
            open.RemoveAll(o => o.Key == "in " + sharedPath || o.Key == "list " + sharedPath);
            unlooked.Remove("in " + sharedPath);
            kept.Remove(sharedPath);
        }

        public void RequestDeletion(string path)
        {
            Add("delete ", path, () =>
            {
                store.Delete(machine, path);
                Deleted.Add(path);
                Answer(new RaceArrival { SharedPath = path, IsDeletion = true });
            });
        }

        private void Add(string kind, string path, Action answer)
        {
            if (!open.Any(o => o.Key == kind + path))
                open.Add(new KeyValuePair<string, Action>(kind + path, answer));
        }

        private void Copy(RaceCopyRequest request)
        {
            string proof;
            bool isOut = request.Direction == RaceCopyDirection.ToShared;
            if (isOut && request.IfThere == RaceIfThere.Leave && store.Exists(machine, request.SharedPath))
            {
                Answer(new RaceArrival { SharedPath = request.SharedPath, Reason = RaceReadReasons.AlreadyExists });
                return;
            }
            if (request.Direction == RaceCopyDirection.ToLocal && kept.TryGetValue(request.SharedPath, out proof))
            {
                kept.Remove(request.SharedPath);
                Answer(new RaceArrival { SharedPath = request.SharedPath, Proof = proof });
                return;
            }
            bool isThere = !(isOut && request.IfThere == RaceIfThere.Replace) && store.Exists(machine, request.SharedPath);
            byte[] bytes = null, there = null;
            string reason = null;
            // A file kept online that is opened while the sync program has no connection.
            if (isThere && !store.TryOpen(machine, request.SharedPath, out there, out reason))
            {
                Answer(new RaceArrival { SharedPath = request.SharedPath, Reason = "io:IOException" });
                return;
            }
            if (request.Direction == RaceCopyDirection.ToLocal)
            {
                bytes = there;
                reason = !isThere ? RaceReadReasons.NotFound : Check(request, bytes);
                if (reason == null)
                    local.Replace(request.LocalPath, bytes, out reason);
            }
            else if (local.TryRead(request.LocalPath, request.MaxBytes, out bytes, out reason))
            {
                reason = Check(request, bytes);
                if (reason == null && isThere)
                {
                    Compared.Add(request.SharedPath);
                    reason = RaceHash.Proof256(there) == RaceHash.Proof256(bytes) ? null : RaceReadReasons.AlreadyExists;
                }
                else if (reason == null)
                {
                    store.Write(machine, request.SharedPath, bytes);
                    Sent.Add(request.SharedPath);
                }
            }
            Answer(new RaceArrival { SharedPath = request.SharedPath, Reason = reason, Proof = reason == null || reason == RaceReadReasons.OtherBytes ? RaceHash.Proof256(bytes) : null });
        }

        private static string Check(RaceCopyRequest request, byte[] bytes)
        {
            return bytes.Length > request.MaxBytes ? RaceReadReasons.TooLarge
                : (request.Proof != null ? request.Proof != RaceHash.Proof256(bytes)
                    : request.Name64 != null && request.Name64 != RaceHash.Name64(bytes)) ? RaceReadReasons.OtherBytes : null;
        }

        public void Step()
        {
            System.Threading.Thread.Sleep(StepMs);
            foreach (KeyValuePair<string, Action> request in open)
                Look(request.Key);
            // What is on this PC goes first, as in RaceMainThreadTransport.
            foreach (KeyValuePair<string, Action> request in open.Where(o => !IsAsleep(o.Key)).OrderBy(o => IsPlaceholder(o.Key)).Take(PerStep).ToArray())
            {
                string key = request.Key;
                open.Remove(request);
                string path = PathOf(key), reason;
                if (Missing || Fails.TryGetValue(path, out reason))
                    Answer(new RaceArrival { SharedPath = path, IsListing = key.StartsWith("list "), IsDeletion = key.StartsWith("delete "), IsProof = key.StartsWith("proof "), Reason = Missing ? RaceReadReasons.Offline : Fails[path] });
                else
                    request.Value();
            }
        }

        private void Look(string key)
        {
            string path = PathOf(key);
            if (!Missing)
                LookHere(key);
            if (!IsPlaceholder(key))
                return;
            looked.Add(key);
            if (!asleepSince.ContainsKey(path))
                asleepSince.Add(path, poll);
        }

        /// <summary>What is here with the right bytes stays, and what is damaged goes, before the shared file is looked at.</summary>
        private void LookHere(string key)
        {
            RaceCopyRequest request;
            byte[] bytes;
            if (!unlooked.TryGetValue(key, out request))
                return;
            unlooked.Remove(key);
            if (!local.Exists(request.LocalPath) || !local.TryRead(request.LocalPath, int.MaxValue, out bytes, out _))
                return;
            if (RaceHash.Proof256(bytes) == request.Proof)
                kept[request.SharedPath] = request.Proof;
            else
                local.Delete(request.LocalPath, out _);
        }

        private bool IsAsleep(string key)
        {
            int since;
            return IsPlaceholder(key) && (!asleepSince.TryGetValue(PathOf(key), out since) || poll - since < RaceMainThreadTransport.PinPolls);
        }

        private bool IsPlaceholder(string key)
        {
            return !Missing && !key.StartsWith("list ") && !key.StartsWith("delete ") && !key.StartsWith("proof ") && !(key.StartsWith("in ") && kept.ContainsKey(PathOf(key)))
                && store.IsPlaceholder(machine, PathOf(key));
        }

        private static string PathOf(string key)
        {
            return key.Substring(key.IndexOf(' ') + 1);
        }

        private void Answer(RaceArrival arrival)
        {
            arrivals.Add(arrival);
        }

        public List<RaceArrival> Drain()
        {
            List<RaceArrival> done = arrivals;
            arrivals = new List<RaceArrival>();
            return done;
        }

        public void Stop()
        {
            open.Clear();
            unlooked.Clear();
            kept.Clear();
            looked.Clear();
            arrivals.Clear();
        }
    }
}
