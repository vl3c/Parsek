using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests.Race.Sim
{
    /// <summary>
    /// The transport of one simulated machine (multiplayer R3E-16): between its view of a
    /// <see cref="FakeSyncedStore"/> and its race folder in memory, by the rules of the port. A file the
    /// store lists as a placeholder is read in the fourth poll that asks for it, as the real one does
    /// with a sync program that does not bring it by itself.
    /// </summary>
    internal sealed class FakeRaceTransport : IRaceTransport
    {
        private readonly FakeSyncedStore store;
        private readonly string machine;
        private readonly IRaceFolder local;
        /// <summary>In the order asked for.</summary>
        private readonly List<KeyValuePair<string, Action>> open = new List<KeyValuePair<string, Action>>();
        private readonly Dictionary<string, int> asleepSince = new Dictionary<string, int>(StringComparer.Ordinal);
        private List<RaceArrival> arrivals = new List<RaceArrival>();
        private int poll;

        /// <summary>The folder is not there: a drive that is not plugged in.</summary>
        internal bool Missing;
        /// <summary>How many requests a step answers.</summary>
        internal int PerStep = int.MaxValue;
        /// <summary>Why a request for a path fails.</summary>
        internal readonly Dictionary<string, string> Fails = new Dictionary<string, string>(StringComparer.Ordinal);
        /// <summary>Every file put into the shared folder, in order.</summary>
        internal readonly List<string> Sent = new List<string>();
        /// <summary>Every file compared with the one that is there.</summary>
        internal readonly List<string> Compared = new List<string>();

        internal FakeRaceTransport(FakeSyncedStore store, string machine, IRaceFolder local)
        {
            this.store = store;
            this.machine = machine;
            this.local = local;
        }

        public void BeginPoll()
        {
            poll++;
        }

        public bool HasWork => arrivals.Count > 0 || open.Any(o => !IsAsleep(o.Key));

        public void RequestListing(string directory, int maxEntries)
        {
            Add("list ", directory, () =>
            {
                string[] names = store.List(machine, directory).Select(f => f.Path.Substring(directory.Length + 1).Split('/')[0])
                    .Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Answer(new RaceArrival { SharedPath = directory, IsListing = true, Names = names.Length <= maxEntries ? names : null,
                    Reason = names.Length <= maxEntries ? null : RaceReadReasons.TooManyEntries });
            });
        }

        public void RequestCopy(RaceCopyRequest request)
        {
            Add(request.Direction == RaceCopyDirection.ToShared ? "out " : "in ", request.SharedPath, () => Copy(request));
        }

        private void Add(string kind, string path, Action answer)
        {
            if (!open.Any(o => o.Key == kind + path))
                open.Add(new KeyValuePair<string, Action>(kind + path, answer));
        }

        private void Copy(RaceCopyRequest request)
        {
            bool isThere = store.Exists(machine, request.SharedPath);
            byte[] bytes = null, there = null;
            string reason = null;
            if (isThere)
                Assert(store.TryOpen(machine, request.SharedPath, out there, out reason), reason);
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
            Answer(new RaceArrival { SharedPath = request.SharedPath, Reason = reason, Proof = reason == null ? RaceHash.Proof256(bytes) : null });
        }

        private static string Check(RaceCopyRequest request, byte[] bytes)
        {
            return bytes.Length > request.MaxBytes ? RaceReadReasons.TooLarge
                : request.Proof != null && request.Proof != RaceHash.Proof256(bytes) ? RaceReadReasons.OtherBytes : null;
        }

        private static void Assert(bool ok, string why)
        {
            if (!ok)
                throw new InvalidOperationException(why);
        }

        public void Step()
        {
            foreach (KeyValuePair<string, Action> request in open.Where(o => !IsAsleep(o.Key)).Take(PerStep).ToArray())
            {
                string key = request.Key;
                open.Remove(request);
                string path = key.Substring(key.IndexOf(' ') + 1), reason;
                if (Missing || Fails.TryGetValue(path, out reason))
                    Answer(new RaceArrival { SharedPath = path, IsListing = key.StartsWith("list "), Reason = Missing ? RaceReadReasons.Offline : Fails[path] });
                else
                    request.Value();
            }
        }

        private bool IsAsleep(string key)
        {
            string path = key.Substring(key.IndexOf(' ') + 1);
            if (Missing || key.StartsWith("list ") || !store.List(machine, "").Any(f => f.Path == path && f.IsPlaceholder))
                return false;
            if (!asleepSince.ContainsKey(path))
                asleepSince.Add(path, poll);
            return poll - asleepSince[path] < RaceMainThreadTransport.PinPolls;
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
            arrivals.Clear();
        }
    }
}
