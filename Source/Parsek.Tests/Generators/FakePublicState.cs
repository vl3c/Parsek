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
            internal string LaunchSite = "LaunchPad";
            internal StandingMark[] Tools = new StandingMark[0];
            internal StandingMark[] Uncounted = new StandingMark[0];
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
        /// <summary>The game's date and what it loops; no date in a scene that knows neither, no list in one that plans none.</summary>
        internal double? NowUT;
        internal List<StandingLoop> Loops;
        /// <summary>The player's numbers; null: as the real source works them out from the rest.</summary>
        internal OwnStats Stats;
        /// <summary>Numbers that the flights would say, beside those this one works out.</summary>
        internal IReadOnlyList<StandingStat> FromFlights = new StandingStat[0];
        /// <summary>What this one can answer: it has no samples and no routes.</summary>
        private static readonly StatEntry[] Counted = StatTable.Entries.Where(e => !e.ReadsShips && e.Id != "routes").ToArray();
        internal string NotReady;
        /// <summary>
        /// Why a mission cannot be shared now, by its id. Of one that is <c>inert</c> only the ids of its
        /// flights are known, and of one that is <c>not-merged</c> nothing.
        /// </summary>
        internal readonly Dictionary<string, string> Held = new Dictionary<string, string>();
        /// <summary>Held missions beside those of <see cref="Flights"/>.</summary>
        internal readonly List<PublicTreeNotReady> AlsoHeld = new List<PublicTreeNotReady>();
        internal int Derived;
        /// <summary>What deriving one file takes.</summary>
        internal int StepMs;
        /// <summary>A fault: files are wanted, and none is ever made.</summary>
        internal bool DerivesNothing;

        internal FakePublicState(OwnMirrorIndex files, params Flight[] flights)
        {
            this.files = files;
            Flights = flights.ToList();
        }

        /// <summary>What the player did beside flying: hired, built, bought.</summary>
        internal int Booked;
        internal StandingMark[] SaveMarks = new StandingMark[0];
        internal StandingDebugCompletion[] DebugCompletions = new StandingDebugCompletion[0];
        /// <summary>A mission is flown, or waits for its merge.</summary>
        internal bool Pending;
        /// <summary>A craft of the player is in the world.</summary>
        internal bool Vessel;
        /// <summary>How many of them the player threw away.</summary>
        internal int Discards;
        /// <summary>How many calls of <see cref="Prepare"/> a snapshot needs before it, and how many it had.</summary>
        internal int PrepareSteps, Prepared;
        internal int PrepareMs;
        internal int Snapshots, TokensAsked;
        /// <summary>So many snapshots more fail with an exception.</summary>
        internal int Faults;
        /// <summary>Of the last <see cref="Snapshot"/>.</summary>
        internal ICollection<string> AskedWith;

        public ulong ChangeToken()
        {
            TokensAsked++;
            ulong token = (ulong)Booked;
            foreach (Flight f in Flights)
                token += (ulong)(uint)(f.Id + " " + f.EndUT.ToString("R", CultureInfo.InvariantCulture)).GetHashCode() << 8;
            return token;
        }

        public string LoopsToken(IReadOnlyList<StandingLoop> shared)
        {
            return NowUT.HasValue && Loops != null ? StandingCodec.LoopsText(Loops) : null;
        }

        public bool HasPendingFlight()
        {
            return Pending;
        }

        public bool HasVessel()
        {
            return Vessel;
        }

        public bool HasUnsavedFlight()
        {
            return Held.ContainsValue("files-dirty");
        }

        public int DiscardsByPlayer()
        {
            return Discards;
        }

        public bool Prepare()
        {
            Thread.Sleep(PrepareMs);
            return ++Prepared % Math.Max(PrepareSteps, 1) != 0;
        }

        public PublicStateResult Snapshot(ICollection<string> sharedFlights)
        {
            Snapshots++;
            AskedWith = sharedFlights;
            if (Faults > 0)
            {
                Faults--;
                throw new InvalidOperationException("planted fault");
            }
            if (NotReady != null)
                return new PublicStateResult { NotReadyReason = NotReady };
            var recs = new List<PublicRecording>();
            var trees = new List<PublicTree>();
            var held = new List<PublicTreeNotReady>(AlsoHeld);
            foreach (IGrouping<string, Flight> mission in Flights.GroupBy(f => f.Tree))
            {
                List<PublicRecording> rows = mission.Select(f => new PublicRecording(f.Id, f.Tree, 1, f.EndUT, f.Name, false,
                    f.From("Prec").Substring(5), NameOf(f, "Prec", out _), f.From("Ghost").Substring(6), false, NameOf(f, "Ghost", out _), 2, 4, f.Tools, f.Uncounted, f.LaunchSite)).ToList();
                string reason;
                if (!Held.TryGetValue(mission.Key, out reason) && mission.Any(f => Kinds.Any(k => refused.Contains(f.Id + f.From(k)))))
                    reason = "refused";
                if (reason != null)
                {
                    held.Add(new PublicTreeNotReady
                    {
                        TreeId = mission.Key, Reason = reason, Recordings = reason == "inert" || reason == "not-merged" ? null : rows,
                        FlightIds = reason == "not-merged" ? null : rows.ConvertAll(r => r.Id),
                        CanPass = reason == "not-merged" || reason == "files-dirty" || reason == "refused",
                    });
                    continue;
                }
                trees.Add(new PublicTree(mission.Key, "Trip " + mission.Key, TreeFile(mission)));
                recs.AddRange(rows);
            }
            var state = new PublicState(recs, trees, held, Milestones.ToList(),
                Leftovers.Where(l => recs.Any(r => r.Id == l.RecordingId)).ToList(), Flags.Where(f => recs.Any(r => r.Id == f.RecordingId)).ToList(),
                SaveMarks, DebugCompletions, NowUT.HasValue ? new PublicLoops(NowUT.Value, Loops) : null);
            return new PublicStateResult { Shared = state.With(Stats ?? OwnStats.Ask(OwnFacts.Of(state, new StatWorld[0], false), new StatWorld[0], GameCalendar.StockKerbin, Counted)
                .With(new OwnStats(FromFlights, new string[0]))) };
        }

        /// <summary>The mission and, once all its flights' files are there, their proofs.</summary>
        private byte[] TreeFile(IGrouping<string, Flight> mission)
        {
            var file = new ConfigNode();
            file.AddNode(RaceTreeFile.NodeTree).AddValue("id", mission.Key);
            var proofs = new ConfigNode(RaceTreeFile.NodeProofs);
            foreach (Flight f in mission)
            {
                string prec, ghost;
                NameOf(f, "Prec", out prec);
                NameOf(f, "Ghost", out ghost);
                if (prec == null || ghost == null)
                    return Bytes(file);
                ConfigNode row = proofs.AddNode(RaceTreeFile.NodeProof);
                row.AddValue(StandingCodec.KeyId, f.Id);
                row.AddValue(StandingCodec.KeyPrec, prec);
                row.AddValue(StandingCodec.KeyGhost, ghost);
            }
            file.AddNode(proofs);
            return Bytes(file);
        }

        private static byte[] Bytes(ConfigNode file)
        {
            byte[] bytes;
            string reason;
            if (!RaceCfgText.TryFormat(file, out bytes, out reason))
                throw new InvalidOperationException(reason);
            return bytes;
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
                if (left.Count == 0 || DerivesNothing)
                    return false;
                PublicFile file = left.Dequeue();
                Derived++;
                Thread.Sleep(StepMs);
                if (keep(file) != null)
                    refused.Add(file.Id + file.From);
                return true;
            };
        }

        /// <summary>So many calls of <see cref="CountStats"/> are left until <see cref="Stats"/> are these.</summary>
        internal int CountSteps;
        internal OwnStats WhenCounted;

        public bool CountStats()
        {
            if (CountSteps == 0)
                return false;
            if (--CountSteps > 0)
                return true;
            Stats = WhenCounted;
            return false;
        }

        public void RetryFailed()
        {
            refused.Clear();
        }
    }
}
