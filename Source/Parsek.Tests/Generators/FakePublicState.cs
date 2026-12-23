using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// A player's public state made of flights a test names. It answers as <c>RaceExportSource</c> does:
    /// a file has a name once the index holds it, a tree file holds the proofs of its flights' files,
    /// and a flight whose file was refused holds its mission back.
    /// </summary>
    internal sealed class FakePublicState : IPublicStateSource
    {
        internal sealed class Flight
        {
            internal string Id;
            internal string Tree = "t1";
            internal double EndUT = 100;
            internal string Name = "Ship";
            internal StandingMark[] Tools = new StandingMark[0];
            /// <summary>Another number: other bytes, as after the flight was flown on.</summary>
            internal int Version = 1;

            internal string From(string kind)
            {
                return kind + ":" + RaceHash.Name64(Encoding.ASCII.GetBytes(Version.ToString(CultureInfo.InvariantCulture)));
            }

            internal byte[] Bytes(string kind)
            {
                return Encoding.ASCII.GetBytes(kind + " of " + Id + " version " + Version);
            }
        }

        private static readonly string[] Kinds = { "Prec", "Ghost" };
        private static readonly string[] Suffixes = { RaceFileNames.TrajectorySuffix, RaceFileNames.GhostSuffix };

        private readonly OwnMirrorIndex files;
        private readonly HashSet<string> refused = new HashSet<string>();
        internal readonly List<Flight> Flights;
        internal readonly List<PublicMilestone> Milestones = new List<PublicMilestone>();
        /// <summary>Of any flight; a mission that waits takes its own away, as the real one does.</summary>
        internal readonly List<StandingLeftover> Leftovers = new List<StandingLeftover>();
        internal readonly List<StandingFlag> Flags = new List<StandingFlag>();
        internal string NotReady;
        /// <summary>Why a mission cannot be shared now, by its id.</summary>
        internal readonly Dictionary<string, string> Held = new Dictionary<string, string>();
        internal int Derived;
        /// <summary>What deriving one file takes.</summary>
        internal int StepMs;

        internal FakePublicState(OwnMirrorIndex files, params Flight[] flights)
        {
            this.files = files;
            Flights = flights.ToList();
        }

        public PublicStateResult Snapshot()
        {
            if (NotReady != null)
                return new PublicStateResult { NotReadyReason = NotReady };
            var recs = new List<PublicRecording>();
            var trees = new List<PublicTree>();
            var held = new List<PublicTreeNotReady>();
            foreach (IGrouping<string, Flight> mission in Flights.GroupBy(f => f.Tree))
            {
                List<PublicRecording> rows = mission.Select(f => new PublicRecording(f.Id, f.Tree, 1, f.EndUT, f.Name, false,
                    f.From("Prec").Substring(5), NameOf(f, "Prec", out _), f.From("Ghost").Substring(6), false, NameOf(f, "Ghost", out _), 2, 4, f.Tools)).ToList();
                string reason;
                if (!Held.TryGetValue(mission.Key, out reason) && mission.Any(f => Kinds.Any(k => refused.Contains(f.Id + f.From(k)))))
                    reason = "refused";
                if (reason != null)
                {
                    held.Add(new PublicTreeNotReady { TreeId = mission.Key, Reason = reason, Recordings = rows });
                    continue;
                }
                var text = new StringBuilder(mission.Key);
                foreach (Flight f in mission)
                {
                    string prec, ghost;
                    NameOf(f, "Prec", out prec);
                    NameOf(f, "Ghost", out ghost);
                    text.Append(' ').Append(prec).Append(' ').Append(ghost);
                }
                trees.Add(new PublicTree(mission.Key, "Trip " + mission.Key, Encoding.ASCII.GetBytes(text.ToString())));
                recs.AddRange(rows);
            }
            return new PublicStateResult { Shared = new PublicState(recs, trees, held, Milestones.ToList(),
                Leftovers.Where(l => recs.Any(r => r.Id == l.RecordingId)).ToList(), Flags.Where(f => recs.Any(r => r.Id == f.RecordingId)).ToList()) };
        }

        private string NameOf(Flight f, string kind, out string proof)
        {
            string name;
            files.TryFind(f.Id, f.From(kind), out name, out proof);
            return name;
        }

        public Func<bool> Derive(PublicState state, Func<PublicFile, string> keep)
        {
            var left = new Queue<PublicFile>();
            foreach (PublicRecording rec in state.Recordings)
            {
                Flight f = Flights.Single(x => x.Id == rec.Id);
                for (int i = 0; i < Kinds.Length; i++)
                {
                    if ((i == 0 ? rec.PrecName : rec.GhostName) == null)
                        left.Enqueue(new PublicFile { Id = f.Id, Suffix = Suffixes[i], From = f.From(Kinds[i]),
                            Bytes = f.Bytes(Kinds[i]), Hash = RaceHash.Name64(f.Bytes(Kinds[i])) });
                }
            }
            return () =>
            {
                if (left.Count == 0)
                    return false;
                PublicFile file = left.Dequeue();
                Derived++;
                Thread.Sleep(StepMs);
                if (keep(file) != null)
                    refused.Add(file.Id + file.From);
                return true;
            };
        }

        public void RetryFailed()
        {
            refused.Clear();
        }
    }
}
