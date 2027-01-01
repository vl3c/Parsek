using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    // A standing in effect held against the player's own files (design 7.12, 7.15): once all of them are here, the
    // way of each flight is walked again over what they show, and a part that keeps a flight from scoring earlier than
    // the standing says is a file that was changed. Only what the files show counts: they lack what is stowed in a craft
    // and every flight that was replaced, so a part that is listed and not seen says nothing. The board does not
    // wait for it.
    internal sealed partial class RivalImport
    {
        /// <summary>What a frame gives to it. One step can take longer, and no frame begins a second file.</summary>
        private const double PartsStepMs = 2.0;
        /// <summary>
        /// Of a step that takes longer, what is above this counts against its rival, and once that comes to
        /// <see cref="MostSlowMs"/> no more of their files are read for this until the next visit of the save. No flight of a
        /// game comes near it; a file can be made to.
        /// </summary>
        private const double SlowStepMs = 20.0, MostSlowMs = 2000.0;
        /// <summary>
        /// The most that comparing one mission may cost, a unit being a tenth of a microsecond or so, and the units that
        /// one part or one change to a craft takes of it: a hundred thousand of them are a tenth of a second.
        /// </summary>
        private const long MaxCompareWork = 500 * 1000, WorkPerPart = 5;
        /// <summary>So many flights, parts and changes stay read; past it all are let go.</summary>
        private const int MostKept = 200 * 1000;
        /// <summary>The longest part name in the log.</summary>
        private const int MaxPartName = 100;

        /// <summary>One standing being checked.</summary>
        private sealed class PartsCheck
        {
            internal RivalState Rival;
            internal Standing Of;
            internal string Proof;
            internal IEnumerator<bool> Steps;
            internal readonly Stopwatch Spent = new Stopwatch();
            internal int Flights;
            /// <summary>Of those, how many had a part on the way that does not count, by the files.</summary>
            internal int Uncounted;
            /// <summary>Missions with a file that could not be used. Nothing is held against them.</summary>
            internal int NotRead;
            /// <summary>The first flight found that the standing says less of, and the part; null with none.</summary>
            internal string FlightId;
            internal StandingMark Part;
        }

        private PartsCheck partsCheck;
        /// <summary>There may be a standing whose files are all here now and that was not checked.</summary>
        private bool mayCheckParts;
        /// <summary>
        /// What was read of the files, by their path and proof: for as long as this visit of the save lasts none is
        /// taken apart twice, unless they hold more than <see cref="MostKept"/>.
        /// </summary>
        private readonly Dictionary<string, PayloadPaths> pathFiles = new Dictionary<string, PayloadPaths>(StringComparer.Ordinal);
        private int kept;
        /// <summary>By player id, against <see cref="MostSlowMs"/>.</summary>
        private readonly Dictionary<string, double> slowMs = new Dictionary<string, double>(StringComparer.Ordinal);
        /// <summary>
        /// The standings that were checked in this visit. One that has a file which could not be used is in no
        /// <c>witness.cfg</c>: a later build may read it.
        /// </summary>
        private readonly HashSet<string> partsChecked = new HashSet<string>(StringComparer.Ordinal);

        private bool HasPartsWork => isConcluded && ports.Payload != null && (partsCheck != null || mayCheckParts);

        private static string PartsKey(RivalState rival, int seq)
        {
            return rival.PlayerId + "|" + rival.Witness.ProofOf(seq);
        }

        private void CheckParts()
        {
            // It was withdrawn, or a newer one took its place.
            if (partsCheck != null && (!IsInEffect(partsCheck) || !partsCheck.Rival.Walked))
                partsCheck = null;
            if (partsCheck == null && (partsCheck = NextPartsCheck()) == null)
            {
                mayCheckParts = false;
                return;
            }
            PartsCheck check = partsCheck;
            double until = check.Spent.Elapsed.TotalMilliseconds + PartsStepMs;
            check.Spent.Start();
            bool isMore, isFileDone, isTooSlow;
            do
            {
                double before = check.Spent.Elapsed.TotalMilliseconds;
                isMore = check.Steps.MoveNext();
                isFileDone = isMore && check.Steps.Current;
                isTooSlow = NoteStep(check.Rival, check.Spent.Elapsed.TotalMilliseconds - before);
            }
            while (isMore && !isFileDone && !isTooSlow && check.Spent.Elapsed.TotalMilliseconds < until);
            check.Spent.Stop();
            if (isMore && !isTooSlow)
                return;
            if (isMore)
                check.NotRead++;
            partsCheck = null;
            FinishParts(check);
        }

        /// <summary>Whether the rival's files have now taken too long.</summary>
        private bool NoteStep(RivalState rival, double ms)
        {
            double slow;
            slowMs.TryGetValue(rival.PlayerId, out slow);
            if (ms <= SlowStepMs)
                return slow > MostSlowMs;
            slowMs[rival.PlayerId] = slow += ms - SlowStepMs;
            if (slow > MostSlowMs)
                ParsekLog.Warn("RaceSync", "rival's files are not read for their parts any more, they take too long: player=" + rival.PlayerId);
            return slow > MostSlowMs;
        }

        private bool IsInEffect(PartsCheck check)
        {
            foreach (Standing standing in new[] { check.Rival.Shared, check.Rival.BeforeEnd })
            {
                if (standing != null && standing.Seq == check.Of.Seq && check.Rival.Witness.ProofOf(standing.Seq) == check.Proof)
                    return true;
            }
            return false;
        }

        private PartsCheck NextPartsCheck()
        {
            foreach (RivalState rival in rivals.Values)
            {
                double slow;
                if (!rival.Walked || rival.Record == null || !HasPart(rival) || slowMs.TryGetValue(rival.PlayerId, out slow) && slow > MostSlowMs)
                    continue;
                foreach (Standing standing in new[] { rival.Shared, rival.BeforeEnd })
                {
                    SeenStanding seen;
                    if (standing == null || !rival.Witness.Seen.TryGetValue(standing.Seq, out seen) || seen.PartsChecked
                        || partsChecked.Contains(PartsKey(rival, standing.Seq)))
                        continue;
                    // The files come one by one, so most of the time a look at the first missing one is enough.
                    if (standing == rival.Shared && rival.NamedBy == standing
                        && rival.Named.FindIndex(0, rival.SharedFiles, file => !rival.Here.Contains(file.Name)) >= 0)
                        continue;
                    List<RivalFile> files = RivalFile.Of(standing);
                    if (!files.TrueForAll(file => IsProven(rival, file)))
                        continue;
                    var check = new PartsCheck { Rival = rival, Of = standing, Proof = seen.Proof };
                    check.Steps = PartsSteps(check, files);
                    return check;
                }
            }
            return null;
        }

        /// <summary>Whether the file is here with the right bytes; then it has its proof.</summary>
        private static bool IsProven(RivalState rival, RivalFile file)
        {
            string proof;
            if (!rival.Here.Contains(file.Name) || !rival.Proven.TryGetValue(file.Name, out proof) || file.IsTree && proof != file.Proof)
                return false;
            file.Proof = proof;
            return true;
        }

        /// <summary>Each step ends with whether a file was finished with it.</summary>
        private IEnumerator<bool> PartsSteps(PartsCheck check, List<RivalFile> files)
        {
            foreach (RivalFile tree in files.FindAll(file => file.IsTree))
            {
                PayloadPaths mission = null;
                var flights = new Dictionary<string, List<PayloadPaths>>(StringComparer.Ordinal);
                bool isRead = true;
                long parts = 0;
                foreach (RivalFile file in files.FindAll(file => file == tree || file.TreeName == tree.Name))
                {
                    string key = check.Rival.CacheDir + "/" + file.Name + "|" + file.Proof;
                    PayloadPaths read;
                    if (!pathFiles.TryGetValue(key, out read))
                    {
                        read = new PayloadPaths();
                        IEnumerator<string> steps = OpenParts(check.Rival, file, read);
                        while (read.Reason == null && StepParts(steps, read))
                            yield return false;
                        Keep(key, read);
                        if (read.Reason != null)
                            ParsekLog.Info("RaceSync", "rival's file not read for its parts: player=" + check.Rival.PlayerId + " file=" + file.Name + " reason=" + read.Reason);
                        yield return true;
                    }
                    // What Shown would refuse is not brought together first.
                    parts += read.Aboard.Count + read.Moves.Count;
                    isRead = read.Reason == null && parts * WorkPerPart <= MaxCompareWork;
                    if (!isRead)
                        break;
                    List<PayloadPaths> ofFlight;
                    if (file == tree)
                        mission = read;
                    else if (flights.TryGetValue(file.Id, out ofFlight))
                        ofFlight.Add(read);
                    else
                        flights[file.Id] = new List<PayloadPaths> { read };
                }
                if (isRead && !Compare(check, mission, flights))
                    isRead = false;
                if (!isRead)
                    check.NotRead++;
                if (check.FlightId != null)
                    yield break;
                yield return false;
            }
        }

        private void Keep(string key, PayloadPaths read)
        {
            if (read.Reason != null)
                read.Clear();
            int size = 1 + read.Flights.Count + read.Aboard.Count + read.Moves.Count;
            if (kept + size > MostKept)
            {
                pathFiles.Clear();
                kept = 0;
            }
            kept += size;
            pathFiles[key] = read;
        }

        private IEnumerator<string> OpenParts(RivalState rival, RivalFile file, PayloadPaths into)
        {
            byte[] bytes;
            string path = (file.IsTree ? RacePaths.RivalTrees(rival.CacheDir) : RacePaths.RivalPayload(rival.CacheDir)) + "/" + file.Name;
            if (!ports.Local.TryRead(path, file.MaxBytes, out bytes, out into.Reason))
                return null;
            // The flights' files have a sum in them. This one could have been damaged on the disk since it was proven.
            if (file.IsTree && RaceHash.Proof256(bytes) != file.Proof)
            {
                into.Reason = RaceReadReasons.OtherBytes;
                return null;
            }
            return ports.Payload.Read(file.FileKind, file.Id, bytes, into);
        }

        /// <summary>False when the file was read to its end, or is of no use.</summary>
        private static bool StepParts(IEnumerator<string> steps, PayloadPaths read)
        {
            try
            {
                if (!steps.MoveNext())
                    return false;
                read.Reason = steps.Current;
            }
            catch (Exception ex)
            {
                // What such a file holds is in the message of some.
                read.Reason = ex.GetType().Name;
            }
            return read.Reason == null;
        }

        /// <summary>Holds the standing's rows of one mission against it. False when that would take too long.</summary>
        private bool Compare(PartsCheck check, PayloadPaths mission, Dictionary<string, List<PayloadPaths>> files)
        {
            Dictionary<string, List<StandingMark>> shown = Shown(mission, files, ports.Payload.PathWalk);
            // The files' own lists are kept, no second copy of them.
            foreach (PathFlight flight in mission.Flights)
            {
                flight.Node.Parts.Clear();
                flight.Aboard = new OutsidePart[0];
                flight.Moves = new PartMove[0];
            }
            if (shown == null)
                return false;
            foreach (StandingRecording row in check.Of.Recordings)
            {
                List<StandingMark> marks;
                if (!files.ContainsKey(row.Id))
                    continue;
                check.Flights++;
                if (!shown.TryGetValue(row.Id, out marks))
                    continue;
                check.Uncounted++;
                // The board asks for the first date alone, and a list has only so many rows.
                if (check.FlightId == null && !row.Uncounted.Exists(mark => mark.UT <= marks[0].UT + PathDates.Slack))
                {
                    check.FlightId = row.Id;
                    check.Part = marks[0];
                }
            }
            return true;
        }

        /// <summary>
        /// What the files of one mission show on the way to its flights: nothing that its owner's game did not see, and
        /// nothing at an earlier date. Null when the walk would take too long, which it does for no mission of a game.
        /// </summary>
        /// <param name="files">By recording id, what was read of its files.</param>
        internal static Dictionary<string, List<StandingMark>> Shown(PayloadPaths mission, Dictionary<string, List<PayloadPaths>> files, UncountedPathWalk walk)
        {
            HashSet<string> whole = WholeChains(mission, files);
            var names = new HashSet<string>(StringComparer.Ordinal);
            long parts = 0;
            // Counted before anything is copied.
            foreach (PathFlight flight in mission.Flights)
            {
                List<PayloadPaths> read;
                if (!files.TryGetValue(flight.Node.Id, out read))
                    continue;
                foreach (PayloadPaths file in read)
                {
                    parts += file.Aboard.Count + file.Moves.Count;
                    if (parts * WorkPerPart > MaxCompareWork)
                        return null;
                    file.Aboard.ForEach(part => names.Add(part.Name));
                    file.Moves.ForEach(move => names.Add(move.Name ?? ""));
                }
            }
            if (parts * WorkPerPart + (long)names.Count * mission.Flights.Count > MaxCompareWork)
                return null;
            foreach (PathFlight flight in mission.Flights)
            {
                List<PayloadPaths> read;
                var moves = new List<PartMove>();
                var aboard = new List<OutsidePart>();
                // Of one that the standing does not list, only the way through it is known.
                if (files.TryGetValue(flight.Node.Id, out read))
                {
                    foreach (PayloadPaths file in read)
                    {
                        moves.AddRange(file.Moves);
                        // A part attached later is in the snapshot of every piece of the chain, and only the piece with
                        // the event says when. Without all of them it cannot be told from one that was there from the
                        // start.
                        if (whole.Contains(flight.Node.Id))
                            aboard.AddRange(file.Aboard);
                    }
                }
                flight.Moves = moves;
                flight.Aboard = aboard;
            }
            PathDates.Fill(mission.Flights, walk, PathDates.Slack);
            return walk.Run(mission.Flights.ConvertAll(flight => flight.Node));
        }

        /// <summary>
        /// The recordings whose whole chain is here: its numbers go from 0 without a hole or a double, each piece has its
        /// files, and nothing can follow the last one. One in no chain is whole.
        /// </summary>
        private static HashSet<string> WholeChains(PayloadPaths mission, Dictionary<string, List<PayloadPaths>> files)
        {
            var chains = new Dictionary<string, List<PathNode>>(StringComparer.Ordinal);
            var whole = new HashSet<string>(StringComparer.Ordinal);
            foreach (PathFlight flight in mission.Flights)
            {
                PathNode node = flight.Node;
                if (string.IsNullOrEmpty(node.ChainId))
                {
                    whole.Add(node.Id);
                    continue;
                }
                string key = node.ChainBranch.ToString(CultureInfo.InvariantCulture) + "|" + node.ChainId;
                List<PathNode> chain;
                if (!chains.TryGetValue(key, out chain))
                    chains[key] = chain = new List<PathNode>();
                chain.Add(node);
            }
            foreach (List<PathNode> chain in chains.Values)
            {
                chain.Sort((a, b) => a.ChainIndex.CompareTo(b.ChainIndex));
                bool isWhole = mission.Ended.Contains(chain[chain.Count - 1].Id);
                for (int i = 0; i < chain.Count; i++)
                    isWhole &= chain[i].ChainIndex == i && files.ContainsKey(chain[i].Id);
                if (isWhole)
                    whole.UnionWith(chain.ConvertAll(node => node.Id));
            }
            return whole;
        }

        private void FinishParts(PartsCheck check)
        {
            RivalState rival = check.Rival;
            ParsekLog.Info("RaceSync", string.Format(CultureInfo.InvariantCulture, "parts checked: player={0} seq={1} flights={2} uncounted={3} ms={4:F1}{5}",
                rival.PlayerId, check.Of.Seq, check.Flights, check.Uncounted, check.Spent.Elapsed.TotalMilliseconds,
                check.NotRead > 0 ? " missionsNotRead=" + check.NotRead.ToString(CultureInfo.InvariantCulture) : ""));
            if (check.FlightId == null)
            {
                partsChecked.Add(PartsKey(rival, check.Of.Seq));
                if (check.NotRead > 0)
                    return;
                SeenStanding seen = rival.Witness.Seen[check.Of.Seq];
                seen.PartsChecked = true;
                rival.Witness.See(check.Of.Seq, seen);
                wroteWitness = false;
                return;
            }
            ParsekLog.Warn("RaceSync", string.Format(CultureInfo.InvariantCulture,
                "rival's flight has a part that its standing does not say: player={0} seq={1} recording={2} part={3} ut={4:R}",
                rival.PlayerId, check.Of.Seq, check.FlightId, RaceText.Clean(check.Part.Detail, MaxPartName, 1), check.Part.UT));
            Withdraw(rival, check.Of, null, null, WitnessLog.WordParts);
            wroteWitness = false;
            WalkAgain(rival);
        }
    }
}
