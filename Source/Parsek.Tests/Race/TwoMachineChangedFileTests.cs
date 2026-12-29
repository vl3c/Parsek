using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// Two PCs that saw a player's folder at different times, one of them while a file in it was not the player's own
    /// (multiplayer T-37; design 7.8, 7.10, 7.15, edge case 11): what each shows meanwhile, and that they have one board
    /// again, with no mark left, once the player's own game has put the file back. Ana is the player whose folder it is,
    /// Ben the one who saw it early, Cy the one who comes late.
    ///
    /// <para>Ben's receipt decides for Cy which of two standings is the real one. Without anybody's receipt a PC that took a
    /// changed one keeps it, marked (todo MP-WITNESS, known limits), so Ben has always shared after he saw it.</para>
    ///
    /// <para>The race of a number is drawn as in <see cref="SameFilesSameBoardPropertyTests"/>: the same number gives the
    /// same one, and a failure prints it with what happened.</para>
    /// </summary>
    [Collection("Sequential")]
    public class TwoMachineChangedFileTests : IDisposable
    {
        private const int RacesPerCase = 12;
        private const string Ana = "Ana", Ben = "Ben", Cy = "Cy";
        private static readonly string[] Names = { Ana, Ben, Cy };
        private static readonly string[] Firsts = { "Kerbin/Orbit", "Mun/Flyby", "Mun/Orbit", "Mun/Landing" };
        private static readonly DateTime Evening = RaceFolderBuilder.Utc("2026-12-22T18:00:00Z");

        /// <summary>Which of Ana's files is wrong for a while.</summary>
        public enum Wrong
        {
            /// <summary>One of the flight that only her newest standing names.</summary>
            FileOfTheNewest,
            /// <summary>One of an earlier flight, and she shares more while it is wrong: every later standing names it too.</summary>
            FileInTheMiddle,
            /// <summary>An earlier standing itself, to which the newest is chained.</summary>
            StandingInTheMiddle,
        }

        private SimSchedule schedule;
        private FakeSyncedStore store;
        private RaceFolderBuilder race;
        private DateTime now;
        private readonly Dictionary<string, RaceSimMachine> machines = new Dictionary<string, RaceSimMachine>();
        private readonly Dictionary<string, RacePlayerBuilder> players = new Dictionary<string, RacePlayerBuilder>();
        private readonly List<string> trace = new List<string>();
        /// <summary>What a defect does to Ben's PC after each of his looks; null: nothing.</summary>
        private Action plant;

        public TwoMachineChangedFileTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => { };
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            SettledSceneNotices.Clear();
            ParsekLog.ResetTestOverrides();
        }

        // ------------------------------------------------------------------ the changed standing

        [Theory]
        [InlineData(1, false)]
        [InlineData(2, false)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        public void AChangedStanding_IsNotTakenByWhoSawTheRealOne_AndTheBoardsAgreeOnceItIsPutBack(int part, bool endsMeanwhile)
        {
            int differed = 0;
            foreach (int seed in SeedsOf(part))
                AssertNothing(seed, ChangedStanding(seed, endsMeanwhile, ref differed));
            Assert.True(differed >= RacesPerCase / 2, "the changed standings hardly change a board: " + differed);
        }

        /// <summary>A PC that does not remember which standing it saw first takes the changed one like the late PC, and nobody disagrees.</summary>
        [Fact]
        public void APcThatForgetsWhatItSawFirst_IsFound()
        {
            int differed = 0;
            foreach (int seed in SeedsOf(1))
            {
                plant = ForgetWhatWasSeen;
                string problem = ChangedStanding(seed, false, ref differed);
                Assert.True(problem != null && problem.StartsWith("Ben took the changed standing"), "race " + seed + ": " + (problem ?? "nothing was found"));
            }
        }

        /// <summary>Null, or the first thing that is not as it should be.</summary>
        private string ChangedStanding(int seed, bool endsMeanwhile, ref int differed)
        {
            Begin(seed, endsMeanwhile ? Evening.AddHours(8) : (DateTime?)null);
            // From here on Cy does not look.
            if (OneIn(2))
                Fly(Cy);
            for (int n = 1 + Draw(3); n > 0; n--)
                Fly(Ana);
            store.RunUntilQuiet();
            Look(Ben);
            // The receipt: what Ben had seen when he shared.
            Fly(Ben, player => player.Saw(players[Ana]));
            int seq = players[Ana].Newest.Seq;
            string file = Of(Ana, "standings/" + RaceFileNames.Standing(seq));
            byte[] real = Bytes(file), changed = Changed(real, OneIn(2));
            store.ForeignEdit(file, changed);
            trace.Add("somebody changes " + file);
            store.RunUntilQuiet();

            // What was taken is read again once in a visit of the save.
            LoadSave(Ben);
            LookAFewTimes(Ben);
            LookAFewTimes(Cy);
            string right = BoardOfTheFiles(), wrong = BoardOfTheFiles(changed);
            differed += right != wrong ? 1 : 0;
            RivalStandingVerdict byBen = VerdictOf(Ben, Ana), byCy = VerdictOf(Cy, Ana);
            if (ProofAt(Ben, Ana, seq) != RaceHash.Proof256(real) || BoardOf(Ben) != right)
                return "Ben took the changed standing\n" + Difference(right, BoardOf(Ben));
            if (byBen.AppliedSeq != seq || string.Join(" ", byBen.Marks) != WitnessLog.Mark(WitnessLog.WordTwoVersions))
                return "Ben has standing " + byBen.AppliedSeq + " in effect and the marks " + string.Join(" ", byBen.Marks);
            if (ProofAt(Cy, Ana, seq) != RaceHash.Proof256(changed) || BoardOf(Cy) != wrong)
                return "Cy, who saw nothing else, did not take the changed standing\n" + Difference(wrong, BoardOf(Cy));
            string expected = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}", players[Ben].Id, players[Ana].Id, seq);
            string disagreements = string.Join(", ", VerdictOf(Cy, Ben).Disagreements);
            if (disagreements != expected || byCy.Marks.Count > 0)
                return "Cy shows the disagreements '" + disagreements + "' and the marks " + string.Join(" ", byCy.Marks);

            if (endsMeanwhile)
            {
                Pass(TimeSpan.FromHours(9));
                Fly(Ana);
                if (OneIn(2))
                    LookAFewTimes(Cy);
            }
            return PutBack(file, real) ?? ComeToOneBoard();
        }

        /// <summary>All that Ben's PC knows of Ana's standings is gone, as if he had never looked.</summary>
        private void ForgetWhatWasSeen()
        {
            Dictionary<string, byte[]> files = machines[Ben].Files.Files;
            string folder = VerdictOf(Ben, Ana).CacheDir + "/";
            foreach (string path in files.Keys.Where(p => p.StartsWith(folder, StringComparison.Ordinal)
                && (p == folder + RacePaths.WitnessFileName || p.EndsWith(RaceFileNames.StandingSuffix, StringComparison.Ordinal))).ToList())
                files.Remove(path);
            LoadSave(Ben);
        }

        // ------------------------------------------------------------------ the same files, another past

        [Theory]
        [InlineData(Wrong.FileOfTheNewest, 1)]
        [InlineData(Wrong.FileOfTheNewest, 2)]
        [InlineData(Wrong.FileInTheMiddle, 1)]
        [InlineData(Wrong.FileInTheMiddle, 2)]
        [InlineData(Wrong.StandingInTheMiddle, 1)]
        [InlineData(Wrong.StandingInTheMiddle, 2)]
        public void AFileThatWasWrongForAWhile_LeavesNoTraceOnThePcThatLookedMeanwhile(Wrong kind, int part)
        {
            foreach (int seed in SeedsOf(part))
                AssertNothing(seed, WrongForAWhile(seed, kind));
        }

        /// <summary>A PC whose refusals never end stays behind the one that never saw the wrong file.</summary>
        [Fact]
        public void APcWhoseRefusalsNeverEnd_IsFound()
        {
            foreach (int seed in SeedsOf(1))
            {
                plant = KeepRefusing;
                string problem = WrongForAWhile(seed, Wrong.FileOfTheNewest);
                Assert.True(problem != null && problem.StartsWith("the boards do not agree"), "race " + seed + ": " + (problem ?? "nothing was found"));
            }
        }

        private string WrongForAWhile(int seed, Wrong kind)
        {
            Begin(seed, null);
            for (int n = 1 + Draw(3); n > 0; n--)
            {
                Fly(Ana);
                // He may have looked before, but not since the flight with the wrong file.
                if (n > 1 && OneIn(2))
                    Look(Ben);
                else if (n > 1 && OneIn(2))
                    Fly(Ben);
            }
            store.RunUntilQuiet();
            Standing at = players[Ana].Newest;
            string file = Of(Ana, "standings/" + RaceFileNames.Standing(at.Seq));
            if (kind == Wrong.StandingInTheMiddle)
            {
                if (OneIn(2))
                    Look(Ben);
            }
            else
            {
                string flight = at.Recordings.OrderByDescending(r => r.EndUT).First().Id;
                List<RivalFile> files = RivalFile.Of(at).FindAll(f => f.IsTree ? f.Name.Contains(flight) || at.Recordings.Count == 1 : f.Name.StartsWith(flight + ".", StringComparison.Ordinal));
                RivalFile one = files[Draw(files.Count)];
                file = Of(Ana, (one.IsTree ? "payload/trees/" : "payload/") + one.Name);
            }
            byte[] real = Bytes(file);
            store.ForeignEdit(file, kind == Wrong.StandingInTheMiddle ? Changed(real, OneIn(2)) : Damaged(real));
            trace.Add("somebody changes " + file);
            store.RunUntilQuiet();
            if (kind == Wrong.FileInTheMiddle)
                LookAFewTimes(Ben);
            if (kind != Wrong.FileOfTheNewest)
                Fly(Ana);
            if (kind == Wrong.FileInTheMiddle && OneIn(2))
                Fly(Ana);
            store.RunUntilQuiet();
            if (kind == Wrong.StandingInTheMiddle || OneIn(2))
                LoadSave(Ben);
            LookAFewTimes(Ben);
            RivalStandingVerdict byBen = VerdictOf(Ben, Ana);
            if (byBen.Marks.Count == 0 || kind != Wrong.StandingInTheMiddle && byBen.AppliedSeq >= at.Seq)
                return "Ben has standing " + byBen.AppliedSeq + " in effect and the marks " + string.Join(" ", byBen.Marks) + ", with a wrong file since standing " + at.Seq;
            // One look counts for nothing yet.
            if (OneIn(2))
            {
                Look(Cy);
                RivalStandingVerdict byCy = VerdictOf(Cy, Ana);
                if (byCy.Marks.Count > 0 || byCy.AppliedSeq != players[Ana].Newest.Seq)
                    return "Cy has standing " + byCy.AppliedSeq + " in effect and the marks " + string.Join(" ", byCy.Marks) + " after one look";
            }
            return PutBack(file, real) ?? ComeToOneBoard();
        }

        /// <summary>What Ben's PC once refused it goes on refusing: no file is the one that would settle it.</summary>
        private void KeepRefusing()
        {
            Dictionary<string, byte[]> files = machines[Ben].Files.Files;
            string path = VerdictOf(Ben, Ana).CacheDir + "/" + RacePaths.WitnessFileName;
            byte[] bytes;
            if (!files.TryGetValue(path, out bytes))
                return;
            Assert.True(RaceCfgText.TryParse(bytes, out ConfigNode node, out string reason), reason);
            ConfigNode[] refused = node.GetNodes(WitnessLog.NodeRefused);
            if (refused.Length == 0)
                return;
            foreach (ConfigNode row in refused)
                row.SetValue(WitnessLog.KeyFileProof, RaceHash.Proof256(new byte[1]), true);
            files[path] = RaceFolderBuilder.Cfg(node);
            LoadSave(Ben);
        }

        // ------------------------------------------------------------------ after the end

        /// <summary>
        /// Ana shares so often after the end that her game deletes older standings, and the files of the one that counts are
        /// there only by the rule for it. The PC that looked all along and the one whose first look is weeks later have the same final board.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void WeeksAfterTheEnd_ALatePcHasTheSameFinalBoard(int part)
        {
            foreach (int seed in SeedsOf(part, 2))
                AssertNothing(seed, WeeksAfterTheEnd(seed, null));
        }

        [Theory]
        [InlineData(Wrong.FileOfTheNewest)]
        [InlineData(Wrong.StandingInTheMiddle)]
        public void AChangedFileOfTheLastBeforeTheEnd_IsPutBackToo(Wrong kind)
        {
            foreach (int seed in SeedsOf(1, 2))
                AssertNothing(seed, WeeksAfterTheEnd(seed, kind));
        }

        private string WeeksAfterTheEnd(int seed, Wrong? kind)
        {
            Begin(seed, Evening.AddHours(8));
            for (int n = 2 + Draw(3); n > 0; n--)
            {
                Fly(Ana);
                if (OneIn(2))
                    Look(Ben);
            }
            // The last one before the end reaches nothing, and later shares name other files: only the rule for it keeps it and them.
            FlyOn(Ana);
            Fly(Ben, player => player.Saw(players[Ana]));
            Standing last = players[Ana].Newest;
            Pass(TimeSpan.FromHours(9));
            for (int n = 0; n < KeepRule.StandingsKept + 3; n++)
            {
                // What she reaches after the end counts on the board, and not on the final one. A standing in which a
                // date first was is kept, so the others only say that one flight went on.
                if (n == 0)
                    Fly(Ana);
                else
                    FlyOn(Ana);
                if (n % 6 == 0)
                    Look(Ben);
            }
            store.RunUntilQuiet();
            Pass(TimeSpan.FromDays(20));
            DeleteOldFiles();
            store.RunUntilQuiet();
            string[] there = store.List(Cy, Of(Ana, "standings")).Select(f => f.Path.Substring(f.Path.LastIndexOf('/') + 1)).ToArray();
            if (there.Length >= players[Ana].Newest.Seq || !there.Contains(RaceFileNames.Standing(last.Seq)))
                return "Ana's game keeps " + string.Join(" ", there);
            trace.Add("left of Ana's: " + string.Join(" ", there));
            LoadSave(Ben);
            string file = null;
            byte[] real = null;
            if (kind != null)
            {
                RivalFile one = RivalFile.Of(last)[Draw(RivalFile.Of(last).Count)];
                file = Of(Ana, kind == Wrong.StandingInTheMiddle ? "standings/" + RaceFileNames.Standing(last.Seq) : (one.IsTree ? "payload/trees/" : "payload/") + one.Name);
                real = Bytes(file);
                store.ForeignEdit(file, kind == Wrong.StandingInTheMiddle ? Changed(real, false) : Damaged(real));
                store.RunUntilQuiet();
                LookAFewTimes(Ben);
                LookAFewTimes(Cy);
                if (kind == Wrong.StandingInTheMiddle ? BoardOf(Cy) == BoardOfTheFiles() : VerdictOf(Cy, Ana).Marks.Count == 0)
                    return "Cy did not notice " + file;
                string problem = PutBack(file, real);
                if (problem != null)
                    return problem;
            }
            return ComeToOneBoard();
        }

        /// <summary>
        /// Ana's game deletes there and here what the rule does not keep. A save that has none of the flights shares nothing
        /// and deletes nothing, so it is done for her; when a game does it is in <see cref="RaceSyncPruneTests"/>.
        /// </summary>
        private void DeleteOldFiles()
        {
            Dictionary<int, Standing> standings = SameFilesSameBoardPropertyTests.StandingsOf(players[Ana]);
            KeepRule kept = RaceFinals.Keep(standings.Keys, LastBeforeEnd(standings), seq => standings[seq]);
            foreach (string path in players[Ana].Files().Keys)
            {
                string file = path.Substring(path.LastIndexOf('/') + 1);
                if (file == RaceManifestCodec.PlayerFileName || kept.Names.Contains(file))
                    continue;
                machines[Ana].Files.Files.Remove("own/" + path);
                store.Delete(Ana, Of(Ana, path));
            }
        }

        // ------------------------------------------------------------------ one race

        private static IEnumerable<int> SeedsOf(int part, int races = RacesPerCase)
        {
            return Enumerable.Range((part - 1) * races + 1, races);
        }

        private int Draw(int bound)
        {
            return schedule.Next(SimDrawPurpose.Act, bound);
        }

        private bool OneIn(int n)
        {
            return Draw(n) == 0;
        }

        private void Begin(int seed, DateTime? end)
        {
            schedule = SimSchedule.FromSeed(seed);
            store = new FakeSyncedStore(schedule);
            race = new RaceFolderBuilder();
            race.Manifest.NoRetakes = OneIn(2);
            race.Manifest.EndRealTime = end;
            now = Evening;
            machines.Clear();
            players.Clear();
            trace.Clear();
            boards.Clear();
            foreach (string name in Names)
            {
                players[name] = race.Player(name);
                store.AddMachine(name, new FakeSyncPolicy
                {
                    MaxDelayTicks = Draw(3) * 4, ReorderPerMille = Draw(3) * 300, PartialPerMille = Draw(3) * 200,
                });
                machines[name] = new RaceSimMachine(store, name, players[name].Id, now) { Joined = true, Race = race.Manifest };
            }
            store.Write(Ana, RaceManifestCodec.RaceFileName, race.Files()[RaceManifestCodec.RaceFileName]);
            store.RunUntilQuiet();
            // The game of a player who has shared nothing shares that at its first look, under the number of his first flight here.
            Fly(Ben);
            Fly(Cy);
        }

        private void Pass(TimeSpan time)
        {
            now += time;
            foreach (RaceSimMachine m in machines.Values)
                m.Clock.AdvanceReal(time);
        }

        /// <summary>A flight with one or more firsts, that the player's own game shares at once. The dates of the players lie close together.</summary>
        private void Fly(string name, Action<RacePlayerBuilder> more = null)
        {
            RacePlayerBuilder player = players[name];
            string flight = name.ToLowerInvariant() + NextSeq(name).ToString(CultureInfo.InvariantCulture);
            double start = 1000 + 100 * NextSeq(name) + 10 * Draw(8);
            player.Fly(RaceFolderBuilder.Flight(flight, start, start + 20));
            int sure = Draw(Firsts.Length);
            for (int i = 0; i < Firsts.Length; i++)
            {
                if (i == sure || OneIn(3))
                    player.Reaches(Firsts[i], start + Draw(3) * 10, flight);
            }
            Share(name, more);
        }

        /// <summary>The same long flight goes on, and that is all there is to share.</summary>
        private void FlyOn(string name)
        {
            players[name].Fly(RaceFolderBuilder.Flight(name.ToLowerInvariant() + "-long", 9000, 9000 + 10 * NextSeq(name)));
            Share(name, null);
        }

        private int NextSeq(string name)
        {
            return (players[name].Newest?.Seq ?? 0) + 1;
        }

        private void Share(string name, Action<RacePlayerBuilder> more)
        {
            RacePlayerBuilder player = players[name];
            int seq = NextSeq(name);
            Pass(TimeSpan.FromMinutes(5 + Draw(30)));
            player.Share(RaceTimestamp.Format(now));
            more?.Invoke(player);
            SortedDictionary<string, byte[]> files = player.Files();
            foreach (KeyValuePair<string, byte[]> file in files)
                machines[name].Files.Files["own/" + file.Key] = file.Value;
            if (seq == 1)
                store.Write(name, Of(name, RaceManifestCodec.PlayerFileName), files[RaceManifestCodec.PlayerFileName]);
            trace.Add(name + " shares standing " + seq.ToString(CultureInfo.InvariantCulture));
            LoadSave(name);
            // The first scene of a race may still wait for the race's own file.
            for (int i = 0; i < 4 && !store.Exists(name, Of(name, "standings/" + RaceFileNames.Standing(seq))); i++)
                Look(name);
        }

        /// <summary>A scene of a player's game, stayed in until everything is done. A minute goes by, so its look at the shared folder counts.</summary>
        private void Look(string name)
        {
            RaceSimMachine m = machines[name];
            Pass(TimeSpan.FromMinutes(1));
            m.LeaveScene();
            m.EnterScene();
            for (int frame = 0; m.Frame(); frame++)
                Assert.True(frame < 5000, "it does not end");
            boards[name] = SameFilesSameBoardPropertyTests.BoardOf(m.Result.Board, m.Result.Final);
            trace.Add(name + " looks: " + string.Join(", ", players.Where(p => p.Key != name && m.VerdictOf(p.Value.Id) != null).Select(p =>
            {
                RivalStandingVerdict verdict = VerdictOf(name, p.Key);
                return p.Key + " " + verdict.AppliedSeq + string.Concat(verdict.Marks.Concat(verdict.Disagreements).Select(t => " [" + t + "]"));
            })));
            store.Advance(1 + Draw(3));
            if (name == Ben)
                plant?.Invoke();
        }

        /// <summary>So often that what is wrong counts.</summary>
        private void LookAFewTimes(string name)
        {
            for (int i = 0; i <= RivalImport.PatientPolls; i++)
                Look(name);
        }

        private void LoadSave(string name)
        {
            machines[name].LeaveScene();
            machines[name].NewGame();
            trace.Add(name + " loads the save");
        }

        /// <summary>Ana's own game puts the file back.</summary>
        private string PutBack(string file, byte[] real)
        {
            LoadSave(Ana);
            for (int i = 0; i < 4 && !Bytes(file).SequenceEqual(real); i++)
            {
                Look(Ana);
                store.RunUntilQuiet();
            }
            return Bytes(file).SequenceEqual(real) ? null : "Ana's game did not put back " + file;
        }

        /// <summary>
        /// Everybody loads his save and looks until all have the board of the files with nothing marked, or for so many
        /// looks that nothing can be on its way.
        /// </summary>
        private string ComeToOneBoard()
        {
            foreach (string name in Names)
                LoadSave(name);
            string right = BoardOfTheFiles(), problem = null;
            for (int round = 0; round < 12; round++)
            {
                problem = null;
                foreach (string name in Names)
                {
                    Look(name);
                    store.RunUntilQuiet();
                }
                foreach (string name in Names)
                {
                    if (BoardOf(name) != right)
                        problem = problem ?? "the boards do not agree: " + name + "\n" + Difference(right, BoardOf(name));
                    foreach (string rival in Names.Where(n => n != name))
                    {
                        RivalStandingVerdict verdict = VerdictOf(name, rival);
                        if (verdict.Marks.Count + verdict.Disagreements.Count > 0)
                            problem = problem ?? name + " still marks " + rival + ": " + string.Join(", ", verdict.Marks.Concat(verdict.Disagreements));
                    }
                }
                if (problem == null)
                    return null;
            }
            return problem;
        }

        // ------------------------------------------------------------------ the files

        private string Of(string name, string path)
        {
            return RacePaths.SharedPlayer(players[name].Id) + "/" + path;
        }

        private byte[] Bytes(string file)
        {
            Assert.True(store.TryReadCloud(file, out byte[] bytes), "not there: " + file);
            return bytes;
        }

        private static byte[] Damaged(byte[] bytes)
        {
            bytes = (byte[])bytes.Clone();
            bytes[bytes.Length / 2] ^= 1;
            return bytes;
        }

        /// <summary>A whole standing that says something better: all of it was earlier, or the newest flight did more.</summary>
        private static byte[] Changed(byte[] bytes, bool didMore)
        {
            Assert.True(StandingCodec.TryRead(bytes, out Standing standing, out string reason), reason);
            if (didMore)
            {
                StandingRecording flight = standing.Recordings.OrderByDescending(r => r.EndUT).First();
                standing.Milestones.Add(new StandingMilestone { MilestoneId = "Duna/Orbit", UT = flight.EndUT, RecordingId = flight.Id, Since = standing.Seq });
                return StandingCodec.Write(standing, standing.RaceFormat);
            }
            foreach (StandingRecording flight in standing.Recordings)
            {
                flight.StartUT -= 500;
                flight.EndUT -= 500;
            }
            for (int i = 0; i < standing.Milestones.Count; i++)
            {
                StandingMilestone first = standing.Milestones[i];
                first.UT -= 500;
                standing.Milestones[i] = first;
            }
            return StandingCodec.Write(standing, standing.RaceFormat);
        }

        // ------------------------------------------------------------------ the boards

        /// <summary>What the PC of a player showed after his last look.</summary>
        private string BoardOf(string name)
        {
            return boards[name];
        }

        private readonly Dictionary<string, string> boards = new Dictionary<string, string>();

        private RivalStandingVerdict VerdictOf(string name, string rival)
        {
            RivalStandingVerdict verdict = machines[name].VerdictOf(players[rival].Id) ?? default(RivalStandingVerdict);
            verdict.Marks = verdict.Marks ?? new List<string>();
            verdict.Disagreements = verdict.Disagreements ?? new List<string>();
            return verdict;
        }

        /// <summary>Of the standing that the PC keeps under a number; null without one.</summary>
        private string ProofAt(string name, string rival, int seq)
        {
            string path = RacePaths.RivalStandings(VerdictOf(name, rival).CacheDir) + "/" + RaceFileNames.Standing(seq);
            return machines[name].Files.Files.TryGetValue(path, out byte[] bytes) ? RaceHash.Proof256(bytes) : null;
        }

        private int LastBeforeEnd(Dictionary<int, Standing> standings)
        {
            return KeepRule.LastBeforeEnd(standings.Select(s => new KeyValuePair<int, DateTime>(s.Key, s.Value.ExportedRealTime)), race.Manifest.EndRealTime);
        }

        /// <param name="newestOfAna">Other bytes than her real newest standing; null: that one.</param>
        private string BoardOfTheFiles(byte[] newestOfAna = null)
        {
            List<RacePlayerRecord> records = Names.Where(name => players[name].Newest != null).Select(name =>
            {
                Dictionary<int, Standing> standings = SameFilesSameBoardPropertyTests.StandingsOf(players[name]);
                Standing newest = standings[standings.Keys.Max()], changed;
                if (name == Ana && newestOfAna != null && StandingCodec.TryRead(newestOfAna, out changed, out _))
                    standings[newest.Seq] = newest = changed;
                Func<int, Standing> of = seq => standings.TryGetValue(seq, out Standing standing) ? standing : null;
                return new RacePlayerRecord
                {
                    PlayerId = players[name].Id, DisplayName = newest.Look.DisplayName, Look = newest.Look.Look, SiteSlot = newest.Look.SiteSlot,
                    Applied = newest, Kept = of,
                    BeforeEnd = of(LastBeforeEnd(standings)),
                };
            }).OrderBy(p => p.PlayerId, StringComparer.Ordinal).ToList();
            return SameFilesSameBoardPropertyTests.BoardOf(RaceBoard.Compute(race.Manifest, records, null), RaceFinals.Only(race.Manifest, records, null, now));
        }

        private static string Difference(string expected, string actual)
        {
            string[] should = expected.Split('\n'), does = actual.Split('\n');
            return string.Join("\n", should.Except(does).Select(l => "  < " + l).Concat(does.Except(should).Select(l => "  > " + l)));
        }

        private void AssertNothing(int seed, string problem)
        {
            if (problem != null)
                Assert.Fail(string.Format(CultureInfo.InvariantCulture, "race {0}: {1}\nwhat happened:\n  {2}\n{3}", seed, problem, string.Join("\n  ", trace), schedule.Describe()));
        }
    }
}
