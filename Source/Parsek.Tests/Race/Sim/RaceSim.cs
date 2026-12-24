using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;

namespace Parsek.Tests.Race.Sim
{
    /// <summary>What a run is about.</summary>
    internal enum SimShape
    {
        /// <summary>Players on two to four PCs, and all that sync programs and games do.</summary>
        Race,
        /// <summary>And somebody changes, renames and deletes files of the race. In the end it is all put back.</summary>
        Meddled,
        /// <summary>One seat is played on two PCs, from copies of one save.</summary>
        TwoPcsOneSeat,
        /// <summary>A PC loses the save's race directory.</summary>
        LostDirectory,
        /// <summary>Weeks go by, so files that are of no use any more are deleted (design 6.3).</summary>
        LongRace,
    }

    /// <summary>One thing that happens.</summary>
    internal enum SimAct
    {
        Frames, WholeScene, LeaveScene, QuitGame, KillGame, Wait, Join,
        Fly, FlyOn, TakeBack, Replace, Rename, CannotRead, ReadAgain, ReFly,
        Launch, Discard, LookAtOlderSave, BackToToday, PlayOlderSave,
        Connection, SharedFolderAway, SharedFileHeld, DiskFull, Rewatch, WrongClock,
        OwnFileLost, Meddle,
    }

    /// <summary>A defect that a run is given, to see that its checks find it.</summary>
    internal enum SimPlant
    {
        None, StandingBeforeItsFiles, StandingKeptBack, HeldMissionLeftOut, SaysItAgain, NumberGivenTwice, OlderStandingShown, LookTakenForPlayingOn,
        HeldMissionKeepsNobodyWaiting, RivalFileGone,
    }

    /// <summary>A rule that did not hold.</summary>
    internal sealed class SimFailure : Exception
    {
        internal readonly string Rule;

        internal SimFailure(string rule, string message) : base(message)
        {
            Rule = rule;
        }
    }

    /// <summary>
    /// Several PCs that play one race over a synced folder in memory (multiplayer T-18). What happens, in which
    /// order, and what the sync programs do with it is drawn from one number, so a run is repeated from that
    /// number alone: <c>RaceSim.Run(shape, seed)</c>. After every frame of every game the rules of
    /// <see cref="RaceSimChecks"/> are asked. At the end everything comes to rest and the PCs have to agree.
    /// </summary>
    internal sealed class RaceSim
    {
        private const int Steps = 90;
        private const int MaxFrames = 2000;
        /// <summary>The scenes after which all have to agree. A file kept online is opened in the fourth, and a
        /// flight behind four of them (join record, standing, tree file, its own) after sixteen.</summary>
        private const int MaxRounds = 24;
        private const string RaceFile = RaceManifestCodec.RaceFileName;

        private readonly SimShape shape;
        private readonly SimSchedule schedule;
        private readonly FakeSyncedStore store;
        private readonly RaceSimChecks checks;
        private readonly List<RaceSimMachine> machines = new List<RaceSimMachine>();
        private readonly List<string> trace = new List<string>();
        private readonly SimPlant plant;
        private int step, flights;

        internal readonly Dictionary<SimAct, int> Acts = new Dictionary<SimAct, int>();
        internal SimSchedule Schedule => schedule;
        internal string Trace => string.Join("\n", trace);
        internal RaceSimChecks Checks => checks;

        private RaceSim(SimShape shape, long seed, SimPlant plant)
        {
            this.shape = shape;
            this.plant = plant;
            schedule = SimSchedule.FromSeed(seed);
            store = new FakeSyncedStore(schedule);
            checks = new RaceSimChecks(store, RivalAsTaken, shape == SimShape.LongRace);
        }

        /// <summary>
        /// The standing of a rival that a PC goes by, asked after each frame of its game: what its import has in
        /// effect, so every run is a test of that.
        /// </summary>
        internal static Standing Rival(RaceSimMachine machine, string rivalId)
        {
            return machine.VerdictOf(rivalId)?.Shared;
        }

        private Standing RivalAsTaken(RaceSimMachine machine, string rivalId)
        {
            return plant == SimPlant.OlderStandingShown && step > Steps
                ? PlainRivalReader.Newest(store, machine.Name, rivalId, 1)
                : Rival(machine, rivalId);
        }

        /// <summary>One run. Its failure says the shape, the number and what happened last.</summary>
        internal static RaceSim Run(SimShape shape, long seed, SimPlant plant = SimPlant.None)
        {
            var sim = new RaceSim(shape, seed, plant);
            RaceSimMachine playing = null;
            Action<string> before = ParsekLog.TestSinkForTesting;
            Func<bool> rewatch = RaceFreeze.Install(() => playing != null && playing.IsRewatching);
            // The one number of a run that the computer decides.
            ParsekLog.TestSinkForTesting = line => sim.checks.Hear(Regex.Replace(line, "tookMs=[0-9]+", "tookMs=n"));
            try
            {
                sim.onTurn = m => playing = m;
                sim.SetUp();
                for (sim.step = 1; sim.step <= Steps; sim.step++)
                    sim.DrawStep();
                sim.ComeToRest();
                return sim;
            }
            catch (SimFailure failure)
            {
                throw new SimFailure(failure.Rule, sim.Describe(failure.Message));
            }
            catch (Exception ex) when (!(ex is SimFailure))
            {
                throw new SimFailure("run", sim.Describe(ex.ToString()));
            }
            finally
            {
                ParsekLog.TestSinkForTesting = before;
                RaceFreeze.Install(rewatch);
            }
        }

        private Action<RaceSimMachine> onTurn;

        private string Describe(string what)
        {
            var text = new StringBuilder();
            text.AppendFormat(CultureInfo.InvariantCulture, "RaceSim.Run(SimShape.{0}, {1}{2}) step {3}: {4}\n", shape, schedule.Seed,
                plant == SimPlant.None ? "" : ", SimPlant." + plant, step, what);
            text.Append("what happened last:\n");
            foreach (string line in trace.Skip(trace.Count - 25))
                text.Append("  ").Append(line).Append('\n');
            text.Append("the last deliveries:\n");
            foreach (SimEvent e in schedule.Events.Skip(schedule.Events.Count - 25))
                text.Append("  ").Append(e.ToText()).Append('\n');
            text.Append("the last lines of the log:\n");
            foreach (string line in checks.LastLines)
                text.Append("  ").Append(line).Append('\n');
            return text.ToString();
        }

        private int Draw(int bound)
        {
            return schedule.Next(SimDrawPurpose.Act, bound);
        }

        private bool OneIn(int n)
        {
            return Draw(n) == 0;
        }

        private T Pick<T>(IReadOnlyList<T> of)
        {
            return of[Draw(of.Count)];
        }

        // ------------------------------------------------------------------ the start

        private static readonly DateTime Eight = new DateTime(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);

        private void SetUp()
        {
            int count = shape == SimShape.Race ? 2 + Draw(3) : 2;
            for (int i = 0; i < count; i++)
                AddMachine(((char)('A' + i)).ToString(), InMemoryRaceFolder.PlayerId((char)('1' + i)));
            store.Write("A", RaceFile, Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg())));
            Join(machines[0]);
            checks.Look();
        }

        private RaceSimMachine AddMachine(string name, string playerId)
        {
            store.AddMachine(name, new FakeSyncPolicy
            {
                MaxDelayTicks = Draw(3) * 4, ReorderPerMille = Draw(3) * 300, PartialPerMille = Draw(3) * 200, PlaceholderPerMille = Draw(3) * 150,
            });
            // No two clocks agree.
            var machine = new RaceSimMachine(store, name, playerId, Eight.AddSeconds(Draw(240) - 120)) { Plant = plant };
            machine.CopiesPerFrame = OneIn(2) ? int.MaxValue : 1 + Draw(3);
            machine.FilesPerFrame = OneIn(3) ? 1 + Draw(2) : int.MaxValue;
            machines.Add(machine);
            checks.Add(machine);
            return machine;
        }

        /// <summary>A player joins once the race has arrived. The Join page takes no race file that somebody damaged.</summary>
        private bool Join(RaceSimMachine m)
        {
            byte[] race;
            ConfigNode node;
            if (m.Joined || !store.TryOpen(m.Name, RaceFile, out race, out _) || !RaceCfgText.TryParse(race, out node, out _)
                || !RaceManifestCodec.TryReadRace(node, out _, out _))
                return false;
            m.Files.Files[RaceFile] = race;
            // Two looks or sites that are one get settled in the runs that are about nothing else: there the first has
            // the creator's site, all others join on one, and all wear one look.
            m.Join(shape == SimShape.Race ? m == machines[0] ? RaceSlots.CreatorSlot : 2 : (int?)null);
            return true;
        }

        // ------------------------------------------------------------------ what happens

        private static readonly KeyValuePair<SimAct, int>[] Weights =
        {
            W(SimAct.Frames, 26), W(SimAct.WholeScene, 14), W(SimAct.LeaveScene, 5), W(SimAct.QuitGame, 3), W(SimAct.KillGame, 5), W(SimAct.Wait, 24),
            W(SimAct.Fly, 13), W(SimAct.FlyOn, 5), W(SimAct.TakeBack, 2), W(SimAct.Replace, 3), W(SimAct.Rename, 2), W(SimAct.CannotRead, 8),
            W(SimAct.ReadAgain, 10), W(SimAct.ReFly, 2), W(SimAct.LookAtOlderSave, 8), W(SimAct.BackToToday, 4), W(SimAct.PlayOlderSave, 4), W(SimAct.Connection, 5),
            W(SimAct.Launch, 8), W(SimAct.Discard, 2),
            W(SimAct.SharedFolderAway, 3), W(SimAct.SharedFileHeld, 4), W(SimAct.DiskFull, 2), W(SimAct.Rewatch, 2), W(SimAct.WrongClock, 2),
            W(SimAct.Join, 5), W(SimAct.OwnFileLost, 3), W(SimAct.Meddle, 6),
        };

        private static readonly int AllWeights = Weights.Sum(w => w.Value);

        private static KeyValuePair<SimAct, int> W(SimAct act, int weight)
        {
            return new KeyValuePair<SimAct, int>(act, weight);
        }

        private void DrawStep()
        {
            if (step == Steps / 3 && shape == SimShape.TwoPcsOneSeat)
                CopySave();
            if (step == Steps / 2 && shape == SimShape.LostDirectory)
                LoseDirectory(machines[0]);
            if (step % 6 == 0 && shape == SimShape.LongRace)
                LaterThisWeek(1 + Draw(3));
            foreach (RaceSimMachine held in machines.Where(x => x.IsHindered))
            {
                if (OneIn(9))
                    trace.Add(step.ToString(CultureInfo.InvariantCulture) + " " + held.Name + " is hindered by nothing any more");
                else
                    continue;
                Leave(held);
                held.ClearHindrances();
            }
            int at = Draw(AllWeights), i = 0;
            while (at >= Weights[i].Value)
                at -= Weights[i++].Value;
            SimAct act = Weights[i].Key;
            RaceSimMachine m = Pick(machines);
            string what = Do(act, m);
            checks.Look();
            if (what == null)
                return;
            int count;
            Acts.TryGetValue(act, out count);
            Acts[act] = count + 1;
            trace.Add(string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}{3}", step, m.Name, act, what == "" ? "" : ": " + what));
        }

        /// <summary>What was done, in words; null when it could not be.</summary>
        private string Do(SimAct act, RaceSimMachine m)
        {
            switch (act)
            {
                case SimAct.Wait:
                    int ticks = 1 + Draw(4);
                    Wait(ticks);
                    return ticks.ToString(CultureInfo.InvariantCulture);
                case SimAct.Join:
                    return Join(m) ? "" : null;
                case SimAct.Connection:
                    store.SetOnline(m.Name, !store.IsOnline(m.Name));
                    return store.IsOnline(m.Name) ? "on" : "off";
                case SimAct.Meddle:
                    return shape == SimShape.Meddled ? Meddle(m) : null;
                case SimAct.WrongClock:
                    m.Clock.AdvanceReal(TimeSpan.FromHours(Draw(121) - 48));
                    return m.Clock.UtcNow.ToString("s", CultureInfo.InvariantCulture);
            }
            // The rest is played, and only by one who has joined.
            if (!m.Joined)
                return null;
            switch (act)
            {
                case SimAct.Frames:
                    int frames = 1 + Draw(6);
                    return Play(m, frames).ToString(CultureInfo.InvariantCulture);
                case SimAct.WholeScene:
                    Leave(m);
                    return Play(m, MaxFrames).ToString(CultureInfo.InvariantCulture);
                case SimAct.LeaveScene:
                    if (!m.InScene)
                        return null;
                    Leave(m);
                    return "";
                case SimAct.QuitGame:
                    Leave(m);
                    StartGame(m);
                    return "";
                case SimAct.KillGame:
                    return Kill(m);
                case SimAct.Rewatch:
                    m.IsRewatching = !m.IsRewatching;
                    return m.IsRewatching ? "begins" : "ends";
            }
            // What the player does is found by the next look of the scene he is in, or by the next scene. All else
            // is found by the next scene.
            bool inScene = m.InScene && IsDoing(act) && OneIn(2);
            if (!inScene)
                Leave(m);
            string what = ChangeSave(act, m);
            if (!inScene || what == null)
                return what;
            m.ChangeInScene();
            checks.NoteDoing(m);
            return what + " (in the scene)";
        }

        private static bool IsDoing(SimAct act)
        {
            return act == SimAct.Fly || act == SimAct.FlyOn || act == SimAct.TakeBack || act == SimAct.Replace || act == SimAct.Rename
                || act == SimAct.Discard || act == SimAct.PlayOlderSave;
        }

        private void Wait(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                store.Advance();
                foreach (RaceSimMachine m in machines)
                    m.Clock.AdvanceReal(TimeSpan.FromMinutes(7));
            }
            checks.Look();
        }

        private void LaterThisWeek(int days)
        {
            machines.ForEach(m => m.Clock.AdvanceReal(TimeSpan.FromDays(days)));
            Wait(1);
            trace.Add(days.ToString(CultureInfo.InvariantCulture) + " days later");
        }

        private void StartGame(RaceSimMachine m)
        {
            m.NewGame();
            checks.NewGame(m);
        }

        /// <summary>Goes on with the scene the player is in, or enters one. Returns the frames that had work.</summary>
        private int Play(RaceSimMachine m, int frames)
        {
            onTurn(m);
            if (!m.InScene)
            {
                bool inFlight = m.Flies && OneIn(2);
                checks.NewScene(m, inFlight);
                m.EnterScene(inFlight);
                checks.Look(m);
            }
            int done = 0;
            while (done < frames && !m.Disk.Killed && m.Frame())
            {
                checks.Look(m);
                if (++done == MaxFrames)
                    throw new SimFailure("ends", m.Name + " still has work after " + MaxFrames + " frames of one scene");
            }
            checks.Look(m);
            if (m.Disk.Killed)
                StartGame(m);
            return done;
        }

        private void Leave(RaceSimMachine m)
        {
            onTurn(m);
            bool toMainMenu = m.InScene && m.InFlight && OneIn(3);
            if (toMainMenu)
                checks.NoteLeaving(m);
            m.LeaveScene(toMainMenu);
            checks.Look(m);
            if (m.Disk.Killed || toMainMenu)
                StartGame(m);
        }

        private string Kill(RaceSimMachine m)
        {
            checks.NoteKilled(m);
            if (OneIn(3))
            {
                StartGame(m);
                return "between two frames";
            }
            int writes = Draw(8);
            m.Disk.WritesUntilKilled = writes;
            m.Disk.LastWriteLands = OneIn(2);
            return string.Format(CultureInfo.InvariantCulture, "after {0} more writes{1}", writes, m.Disk.LastWriteLands ? "" : ", in the last");
        }

        // ------------------------------------------------------------------ what the player does

        private string ChangeSave(SimAct act, RaceSimMachine m)
        {
            bool looks = m.Today != null;
            switch (act)
            {
                case SimAct.Fly:
                    return looks ? null : Fly(m);
                case SimAct.Launch:
                    if (m.Flies)
                        return null;
                    m.Flies = true;
                    if (!looks && OneIn(2))
                        KeepSave(m);
                    return "";
                case SimAct.Discard:
                    if (!m.Flies || looks)
                        return null;
                    m.Flies = false;
                    m.Discards++;
                    return "";
                case SimAct.ReFly:
                    m.InReFly = !m.InReFly;
                    return m.InReFly ? "begins" : "ends";
                case SimAct.ReadAgain:
                    if (m.Held.Count == 0)
                        return null;
                    m.Held.Clear();
                    return "";
                case SimAct.BackToToday:
                    return looks ? BackToToday(m) : null;
                case SimAct.PlayOlderSave:
                    return looks ? PlayOlderSave(m) : null;
                case SimAct.LookAtOlderSave:
                    return looks ? null : LookAtOlderSave(m);
                case SimAct.SharedFolderAway:
                    m.FolderIsAway = !m.FolderIsAway;
                    return m.FolderIsAway ? "away" : "back";
                case SimAct.SharedFileHeld:
                    string next = RacePaths.SharedStandings(m.PlayerId) + "/" + RaceFileNames.Standing(OwnMirror.Scan(m.Files, m.PlayerId).HighestSeq + 1);
                    m.SharedFileHeld = m.SharedFileHeld != null ? null
                        : Pick(new[] { RaceFile, RacePaths.SharedStandings(m.PlayerId), RacePaths.SharedPayload(m.PlayerId), next, next });
                    return m.SharedFileHeld ?? "let go";
                case SimAct.DiskFull:
                    m.DiskIsFull = !m.DiskIsFull;
                    return m.DiskIsFull ? "full" : "has room";
                case SimAct.OwnFileLost:
                    return shape == SimShape.Meddled ? LoseOwnFile(m) : null;
            }
            if (looks || m.Flights.Count == 0)
                return null;
            FakePublicState.Flight flight = Pick(m.Flights);
            switch (act)
            {
                case SimAct.FlyOn:
                    flight.Version++;
                    flight.EndUT += 10;
                    break;
                case SimAct.Rename:
                    flight.Name = "Ship " + (++flights).ToString(CultureInfo.InvariantCulture);
                    break;
                case SimAct.CannotRead:
                    m.Held[flight.Tree] = Pick(new[] { "inert", "files-dirty", "not-merged", "no-trajectory" });
                    return flight.Tree + " " + m.Held[flight.Tree];
                case SimAct.TakeBack:
                    m.Flights.Remove(flight);
                    m.TakenBack.Add(flight.Id);
                    break;
                case SimAct.Replace:
                    m.Flights.Remove(flight);
                    m.TakenBack.Add(flight.Id);
                    return flight.Id + " by " + Fly(m, flight.Tree);
                default:
                    throw new InvalidOperationException("not handled: " + act);
            }
            return flight.Id;
        }

        private string Fly(RaceSimMachine m, string mission = null)
        {
            string id = m.Name + "f" + (++flights).ToString(CultureInfo.InvariantCulture);
            mission = mission ?? (m.Flights.Count > 0 && OneIn(3) ? Pick(m.Flights).Tree : m.Name + "m" + flights.ToString(CultureInfo.InvariantCulture));
            m.Flights.Add(new FakePublicState.Flight { Id = id, Tree = mission, EndUT = 100 + flights });
            m.Flies = false;
            // The game is saved now and then.
            if (OneIn(2))
                KeepSave(m);
            return id;
        }

        private static void KeepSave(RaceSimMachine m)
        {
            m.OlderSave = Copy(m.Flights);
            m.OlderSaveFlies = m.Flies;
        }

        private static List<FakePublicState.Flight> Copy(List<FakePublicState.Flight> of)
        {
            return of.ConvertAll(f => new FakePublicState.Flight { Id = f.Id, Tree = f.Tree, EndUT = f.EndUT, Name = f.Name, Version = f.Version });
        }

        /// <summary>
        /// Not at one that holds a flight that was never shared and lacks one that was: the game takes it for one
        /// that is played on. It cannot tell it from the save of a game that ended before it could share.
        /// </summary>
        private string LookAtOlderSave(RaceSimMachine m)
        {
            if (m.OlderSave == null || checks.KnowsNothingOfItsOwn(m))
                return null;
            m.LookIsNews = !checks.AllWereShared(m, m.OlderSave);
            if (m.LookIsNews && checks.LacksAShared(m, m.OlderSave))
                return null;
            StartGame(m);
            m.Today = m.Flights;
            m.TodayFlies = m.Flies;
            m.Flights = Copy(m.OlderSave);
            m.Flies = m.OlderSaveFlies;
            return "with " + string.Join(" ", m.Flights.Select(f => f.Id)) + (m.Flies ? " in flight" : "");
        }

        private string BackToToday(RaceSimMachine m)
        {
            StartGame(m);
            m.Flights = m.Today;
            m.Flies = m.TodayFlies;
            m.Today = null;
            return "";
        }

        private string PlayOlderSave(RaceSimMachine m)
        {
            foreach (FakePublicState.Flight flight in m.Today)
                m.TakenBack.Add(flight.Id);
            foreach (FakePublicState.Flight flight in m.Flights)
                m.TakenBack.Remove(flight.Id);
            List<FakePublicState.Flight> today = Copy(m.Today);
            bool flew = m.TodayFlies;
            m.Today = null;
            string what;
            // Without a flight it is playing on only for a game that saw the save as it was loaded.
            if (m.IsLoaded && m.Flies && OneIn(2))
            {
                m.Flies = false;
                m.Discards++;
                what = "and discards";
            }
            else if (m.IsLoaded && !m.Flies && OneIn(2))
            {
                m.Booked++;
                what = "and hires";
            }
            else
                what = "and flies " + Fly(m);
            // The save of today is an older one now.
            if (OneIn(2))
            {
                m.OlderSave = today;
                m.OlderSaveFlies = flew;
            }
            return what;
        }

        private string LoseOwnFile(RaceSimMachine m)
        {
            string[] files = m.Files.Files.Keys.Where(p => p.StartsWith("own/", StringComparison.Ordinal) && p != RacePaths.OwnIndex)
                .OrderBy(p => p, StringComparer.Ordinal).ToArray();
            if (files.Length == 0)
                return null;
            string path = Pick(files);
            checks.NoteLost(m, path);
            // Without the name of a standing its number is given out again, which is LostDirectory's subject.
            if (OneIn(2) && !path.StartsWith(RacePaths.OwnStandings, StringComparison.Ordinal))
                m.Files.Files.Remove(path);
            else
                m.Files.Files[path] = m.Files.Files[path].Take(3).ToArray();
            return path;
        }

        // ------------------------------------------------------------------ the other shapes

        /// <summary>A person or another program changes a file of the race, on the web or on one of the PCs.</summary>
        private string Meddle(RaceSimMachine m)
        {
            string[] files = store.List(m.Name, "").Select(f => f.Path).ToArray();
            if (files.Length == 0)
                return null;
            string path = Pick(files);
            bool onWeb = OneIn(2);
            checks.Touch(path);
            switch (Draw(4))
            {
                case 0:
                    bool gone = onWeb ? store.ForeignDelete(path) : store.Delete(m.Name, path);
                    return "delete " + path + (gone ? "" : ", not there");
                case 1:
                    int slash = path.LastIndexOf('/') + 1;
                    string to = path.Substring(0, slash) + Pick(new[] { "Copy of " + path.Substring(slash), "000040.pstd", path.Substring(slash) + ".tmp" });
                    checks.Touch(to);
                    bool renamed = onWeb ? store.ForeignRename(path, to) : store.Rename(m.Name, path, to);
                    return "rename " + path + " to " + to + (renamed ? "" : ", not there");
                default:
                    byte[] bytes = Pick(new[] { new byte[0], new byte[] { 1, 2, 3 }, Encoding.ASCII.GetBytes("playerId = p_1\n") });
                    if (onWeb)
                        store.ForeignEdit(path, bytes);
                    else
                        store.Write(m.Name, path, bytes);
                    return "edit " + path;
            }
        }

        private void CopySave()
        {
            RaceSimMachine a = machines[0];
            Leave(a);
            RaceSimMachine b = AddMachine("A2", a.PlayerId);
            foreach (KeyValuePair<string, byte[]> file in a.Files.Files)
                b.Files.Files[file.Key] = file.Value;
            b.Flights = Copy(a.Today ?? a.Flights);
            b.Flies = a.Today != null ? a.TodayFlies : a.Flies;
            b.TakenBack.UnionWith(a.TakenBack);
            b.SharedThrough = a.SharedThrough;
            b.Joined = true;
            b.Mark = a.Mark;
            b.Settles = a.Settles;
            // The folder's files come to the new PC.
            store.SetOnline(b.Name, false);
            store.SetOnline(b.Name, true);
            checks.TakeOver(b, a);
            trace.Add("the save of A is copied to A2");
        }

        private void LoseDirectory(RaceSimMachine m)
        {
            Leave(m);
            if (m.Today != null)
                BackToToday(m);
            StartGame(m);
            bool all = OneIn(2);
            foreach (string path in m.Files.Files.Keys.Where(p => all || p != RaceManifestCodec.LocalFileName).ToArray())
                m.Files.Files.Remove(path);
            if (all)
            {
                // As Settings makes it anew, once the player has named the folder again.
                ConfigNode local = InMemoryRaceFolder.LocalCfg();
                local.SetValue(RaceManifestCodec.KeyLastStandingDigest, RaceSync.DigestNotKnown, true);
                m.Files.With(RaceManifestCodec.LocalFileName, local);
            }
            m.LoseRivals();
            checks.LoseDirectory(m);
            trace.Add("the race directory of " + m.Name + " is gone" + (all ? "" : ", but for local.cfg"));
        }

        // ------------------------------------------------------------------ the end

        /// <summary>
        /// Everything works again. The files get to where they belong, and then every PC has to know all there is;
        /// one more scene of each changes nothing. Only a player who took flights back has to fly once more
        /// before that is shared.
        /// </summary>
        private void ComeToRest()
        {
            trace.Add("everything comes to rest");
            foreach (RaceSimMachine m in machines)
            {
                store.SetOnline(m.Name, true);
                m.Disk.WritesUntilKilled = -1;
                m.Clock.SetUtc(Eight.AddMinutes(7 * store.Tick));
                Leave(m);
                m.ClearHindrances();
                if (m.Today != null)
                    BackToToday(m);
                m.Flies = false;
            }
            store.RunUntilQuiet();
            checks.Look();
            if (shape == SimShape.Meddled)
            {
                checks.PutBack();
                store.RunUntilQuiet();
                checks.Look();
            }
            string open = null;
            for (int round = 0; round < MaxRounds; round++)
            {
                foreach (RaceSimMachine m in machines)
                {
                    // What is wrong in the shared folder has to be so for a while, and nothing that is kept online is looked at.
                    machines.ForEach(x => x.Clock.AdvanceReal(TimeSpan.FromMinutes(1)));
                    foreach (SyncedFileInfo file in store.List(m.Name, RacePaths.SharedPlayer(m.PlayerId)).Where(f => f.IsPlaceholder))
                        store.TryOpen(m.Name, file.Path, out _, out _);
                    // Not before the race file is back.
                    if (!m.Joined && !Join(m))
                        continue;
                    Leave(m);
                    if (checks.IsHeldUntilAFlight(m))
                        Fly(m);
                    Play(m, MaxFrames);
                    store.RunUntilQuiet();
                    checks.Look();
                }
                open = checks.WhatIsOpen(shape);
                if (open == null)
                    break;
            }
            if (open != null)
                throw new SimFailure("agree", open);
            // Once to see what is of no use, and once to delete it; and then the rivals.
            for (int round = 0; round < 3 && shape == SimShape.LongRace; round++)
            {
                LaterThisWeek(4);
                foreach (RaceSimMachine m in machines)
                {
                    Leave(m);
                    Play(m, MaxFrames);
                }
                store.RunUntilQuiet();
                checks.Look();
            }
            if (shape == SimShape.LongRace)
                checks.LookAtClutter();
            foreach (RaceSimMachine m in machines)
            {
                // An own file that was found damaged is made again in the next scene, and an older standing that
                // waited for it goes out in that one.
                string changed = null;
                for (int scene = 0; scene < 3 && (scene == 0 || changed != ""); scene++)
                {
                    changed = WhatAnotherSceneChanges(m);
                    store.RunUntilQuiet();
                    checks.Look();
                }
                if (changed != "")
                    throw new SimFailure("rest", m.Name + " writes with nothing new: " + changed);
            }
            if (shape == SimShape.TwoPcsOneSeat)
                FlyOnAfterTheFight(checks.GoesOn(machines[0].PlayerId));
        }

        /// <summary>The other PC is closed now. What this one shares counts for the rivals.</summary>
        private void FlyOnAfterTheFight(RaceSimMachine m)
        {
            if (m == null)
            {
                m = machines[0];
                Leave(m);
                StartGame(m);
                trace.Add("both have stopped, and the save is loaded again on " + m.Name);
            }
            // One who had taken the other PC's file of the last number refuses what comes after this one's, and not what
            // comes after that. A file kept online is opened in the fourth scene.
            for (int flight = 0; flight < 2; flight++)
            {
                Leave(m);
                Fly(m);
                Play(m, MaxFrames);
                store.RunUntilQuiet();
                checks.Look();
                for (int scene = 0; scene < 5 && (scene == 0 || flight == 1 && !checks.IsKnownToAll(m)); scene++)
                {
                    foreach (RaceSimMachine rival in machines.Where(x => x.PlayerId != m.PlayerId))
                    {
                        Leave(rival);
                        Play(rival, MaxFrames);
                    }
                }
            }
            if (!checks.IsKnownToAll(m))
                throw new SimFailure("agree", "the rivals do not go by the newest of " + m.Name + ", which plays on alone");
        }

        private string WhatAnotherSceneChanges(RaceSimMachine m)
        {
            Leave(m);
            var before = new Dictionary<string, byte[]>(m.Files.Files);
            int sent = m.Transport.Sent.Count;
            Play(m, MaxFrames);
            Leave(m);
            // The race file of the folder is fetched and the time is noted at every poll, and here no time goes by. So are
            // own standings that this PC does not know, and they stay there while the folder does not say whose it is.
            return string.Join(" ", m.Files.Files.Where(f => !f.Key.StartsWith("incoming/own/", StringComparison.Ordinal)).Where(f => !before.ContainsKey(f.Key) || before[f.Key] != f.Value
                    && (f.Key != RacePaths.SharedRaceCopy && f.Key != RaceManifestCodec.LocalFileName || !before[f.Key].SequenceEqual(f.Value)))
                .Select(f => f.Key).Concat(m.Transport.Sent.Skip(sent)));
        }
    }
}
