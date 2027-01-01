using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommNet;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// A whole shared race folder (multiplayer T-16; design 4.1, 6.1): <c>race.cfg</c> and one folder per
    /// player with the join record, the standings and the files they name. Every byte comes out of the
    /// production writers, and the same calls give the same bytes on every machine, so a test names the
    /// ids of its flights (<see cref="RecordingBuilder"/> makes up one that it is not given).
    ///
    /// <para>A player's share runs the real export, which reads the whole own model. A test that has one
    /// of its own builds the folder first, and every user is in the collection <c>Sequential</c>.</para>
    /// </summary>
    internal sealed class RaceFolderBuilder
    {
        internal const string CreatedAt = "2026-12-22T17:55:00Z";
        private const string PlayerDigits = "123456789abcdef";

        /// <summary>What <c>race.cfg</c> is written from; a test may set any of it before the first share.</summary>
        internal readonly RaceManifest Manifest;
        internal readonly List<RacePlayerBuilder> Players = new List<RacePlayerBuilder>();
        private readonly Dictionary<IRaceFolder, List<string>> written = new Dictionary<IRaceFolder, List<string>>();
        private bool withoutRaceFile;
        /// <summary>What counts in the race, for the shares after it is set; null as in a race without a content table.</summary>
        internal RaceContentTable Content;

        internal RaceFolderBuilder()
        {
            ConfigNode difficulty = RaceInstallFacts.ReadDifficulty(new GameParameters.FlightParams(), new GameParameters.DifficultyParams(),
                new GameParameters.CareerParams(), new GameParameters.AdvancedParams(), new CommNetParams());
            Manifest = new RaceManifest
            {
                RaceFormat = RaceFormat.Current,
                RaceId = InMemoryRaceFolder.RaceId,
                Name = "Mun or Bust",
                CreatedRealTime = Utc(CreatedAt),
                GameMode = "CAREER",
                Difficulty = difficulty,
                DifficultyDigest = RaceDifficulty.Digest(difficulty),
                LadderId = RaceFormat.LadderStandard1,
                DateUnit = RaceFormat.DateUnitSecond,
                Calendar = RaceCalendar.Kerbin,
                SiteTableId = RaceFormat.SiteTableKerbinEquator1,
                PartSets = new string[0],
                ParsekVersion = "1.0.3",
                ModList = new ConfigNode(),
            };
        }

        /// <summary>A new game has the communication network; the difficulty this builder starts from has none.</summary>
        internal RaceFolderBuilder WithCommNet()
        {
            Manifest.Difficulty.SetValue("EnableCommNet", "True");
            Manifest.DifficultyDigest = RaceDifficulty.Digest(Manifest.Difficulty);
            return this;
        }

        internal RaceFolderBuilder NoRetakes()
        {
            Manifest.NoRetakes = true;
            return this;
        }

        internal RaceFolderBuilder EndsAt(string stamp)
        {
            Manifest.EndRealTime = Utc(stamp);
            return this;
        }

        /// <summary>The mark of the test tools (design 6.1).</summary>
        internal RaceFolderBuilder TestGame()
        {
            Manifest.TestGame = true;
            return this;
        }

        /// <summary>Somebody deleted <c>race.cfg</c> (R3E-20).</summary>
        internal RaceFolderBuilder WithoutRaceFile(bool without = true)
        {
            withoutRaceFile = without;
            return this;
        }

        /// <summary>
        /// The next player to join. Left alone, players join a minute apart on sites and with looks of
        /// their own; the first is the creator.
        /// </summary>
        /// <param name="site">A taken one: two joined at the same moment (R1-27).</param>
        /// <param name="joined">For a fifth player, a time before the others': the record that arrived late (R1-09).</param>
        internal RacePlayerBuilder Player(string name, int? site = null, int? look = null, string joined = null)
        {
            int n = Players.Count;
            var player = new RacePlayerBuilder(this, new PlayerManifest(InMemoryRaceFolder.PlayerId(PlayerDigits[n]), name,
                look ?? n % RaceSlots.LookCount, site ?? (n < RaceSlots.SeatCount ? n : 1),
                joined != null ? Utc(joined) : Utc(CreatedAt).AddMinutes(n + 5), Manifest.RaceId));
            Players.Add(player);
            return player;
        }

        /// <summary>A probe in the air over Kerbin with one sample every ten seconds: the shortest flight that a rival's game plays.</summary>
        internal static RecordingBuilder Flight(string id, double startUT, double endUT, string vessel = "Probe")
        {
            RecordingBuilder flight = new RecordingBuilder(vessel).WithRecordingId(id)
                .WithGhostVisualSnapshot(VesselSnapshotBuilder.ProbeShip(vessel, 7));
            for (double ut = startUT; ut < endUT; ut += 10)
                flight.AddPoint(ut, 0, -74.5 + (ut - startUT) * 0.001, 1000 + (ut - startUT));
            return flight.AddPoint(endUT, 0, -74.5 + (endUT - startUT) * 0.001, 1000 + (endUT - startUT));
        }

        /// <summary>Every file of the folder by its path, with the faults asked for.</summary>
        internal SortedDictionary<string, byte[]> Files()
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            if (!withoutRaceFile)
                files[RaceManifestCodec.RaceFileName] = Cfg(RaceManifestCodec.WriteRace(Manifest));
            foreach (RacePlayerBuilder player in Players)
            {
                foreach (KeyValuePair<string, byte[]> file in player.Files())
                    files[PathOf(player, file.Key)] = file.Value;
            }
            return files;
        }

        /// <summary>The files a sync program lists and has not brought yet (<see cref="RaceFault.Placeholder"/>).</summary>
        internal string[] Placeholders()
        {
            return Players.SelectMany(p => p.Placeholders().Select(path => PathOf(p, path))).ToArray();
        }

        private static string PathOf(RacePlayerBuilder player, string path)
        {
            return RacePaths.SharedPlayers + "/" + player.Id + "/" + path;
        }

        /// <summary>
        /// Makes the folder hold <see cref="Files"/>. A second call for the same folder also takes away
        /// what is no longer one of them, so a repaired or longer race goes over the one before.
        /// </summary>
        internal void WriteTo(IRaceFolder folder)
        {
            SortedDictionary<string, byte[]> files = Files();
            string reason;
            List<string> before;
            if (written.TryGetValue(folder, out before))
            {
                foreach (string path in before.Where(p => !files.ContainsKey(p)))
                {
                    if (!folder.Delete(path, out reason))
                        throw new InvalidOperationException(path + ": " + reason);
                }
            }
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                if (!folder.Replace(file.Key, file.Value, out reason))
                    throw new InvalidOperationException(file.Key + ": " + reason);
            }
            written[folder] = files.Keys.ToList();
        }

        internal static DateTime Utc(string stamp)
        {
            DateTime utc;
            if (!RaceTimestamp.TryParse(stamp, out utc))
                throw new ArgumentException("no stamp of the race: " + stamp);
            return utc;
        }

        internal static byte[] Cfg(ConfigNode node)
        {
            byte[] bytes;
            string reason;
            if (!RaceCfgText.TryFormat(node, StandingCodec.MaxBytes, StandingCodec.MaxLines, out bytes, out reason))
                throw new InvalidOperationException(reason);
            return bytes;
        }
    }

    /// <summary>One player of a <see cref="RaceFolderBuilder"/>: what they flew, when they shared it, and what then happened to their files.</summary>
    internal sealed class RacePlayerBuilder
    {
        private const string Own = "own/";
        // Linux only: a folder in memory.
        private const string InMemory = "/dev/shm";

        private readonly RaceFolderBuilder race;
        private readonly PlayerManifest joined;
        private readonly List<RecordingBuilder[]> missions = new List<RecordingBuilder[]>();
        private readonly Dictionary<string, BranchPoint[]> joints = new Dictionary<string, BranchPoint[]>();
        private readonly List<RecordingSupersedeRelation> replaced = new List<RecordingSupersedeRelation>();
        private readonly InMemoryRaceFolder mirror = new InMemoryRaceFolder();
        private readonly SyncMemory memory = new SyncMemory();
        private readonly List<RaceFault> faults = new List<RaceFault>();
        private readonly List<GameAction> milestones = new List<GameAction>();

        private DateTime? endOfTheGame;

        /// <summary>The name, look and site of the next standing; the join record keeps the first ones.</summary>
        internal StandingLook Look;

        internal RacePlayerBuilder(RaceFolderBuilder race, PlayerManifest joined)
        {
            this.race = race;
            this.joined = joined;
            Look = new StandingLook { DisplayName = joined.DisplayName, Look = joined.Look, SiteSlot = joined.SiteSlot };
        }

        internal string Id => joined.PlayerId;

        /// <summary>The newest standing as it was shared, before any fault; null before the first.</summary>
        internal Standing Newest => OwnMirror.Scan(mirror, Id).Latest;

        /// <summary>
        /// A mission of one or more flights, in the next standing. One that begins with the same flight as
        /// a mission before takes its place: it was flown on or again.
        /// </summary>
        internal RacePlayerBuilder Fly(params RecordingBuilder[] mission)
        {
            string first = mission[0].GetRecordingId();
            int at = missions.FindIndex(m => m[0].GetRecordingId() == first);
            if (at >= 0)
                missions[at] = mission;
            else
                missions.Add(mission);
            return this;
        }

        /// <summary>The branch points of a mission, by its first flight. They are the same in every share after it.</summary>
        internal RacePlayerBuilder Joined(string firstRecordingId, params BranchPoint[] points)
        {
            joints[firstRecordingId] = points;
            return this;
        }

        /// <summary>The first flight was flown again as the other: from the next standing on it is not shared.</summary>
        internal RacePlayerBuilder Replaces(string oldRecordingId, string newRecordingId)
        {
            replaced.Add(new RecordingSupersedeRelation { RelationId = "r" + replaced.Count, OldRecordingId = oldRecordingId, NewRecordingId = newRecordingId });
            return this;
        }

        /// <summary>The mission that holds the flight is in no standing from the next one on.</summary>
        internal RacePlayerBuilder TakeBack(string recordingId)
        {
            RecordingBuilder[] mission = missions.Find(m => m.Any(f => f.GetRecordingId() == recordingId));
            if (mission == null)
                throw new ArgumentException("no such flight: " + recordingId);
            missions.Remove(mission);
            milestones.RemoveAll(row => mission.Any(f => f.GetRecordingId() == row.RecordingId));
            return this;
        }

        /// <summary>
        /// A flight of a mission reached a milestone, as the ledger spells it (<c>Kerbin/Orbit</c>): in the next
        /// standing, until the mission is taken back.
        /// </summary>
        internal RacePlayerBuilder Reaches(string milestoneId, double ut, string recordingId)
        {
            if (!missions.Any(m => m.Any(f => f.GetRecordingId() == recordingId)))
                throw new ArgumentException("no such flight: " + recordingId);
            milestones.Add(new GameAction
            {
                Type = GameActionType.MilestoneAchievement, ActionId = recordingId + "-" + milestoneId, MilestoneId = milestoneId,
                UT = ut, RecordingId = recordingId,
            });
            return this;
        }

        /// <summary>
        /// Shares what was flown, at that time by this player's clock, which may go back: the real export
        /// over the real files of a save. Something has to be new since the standing before.
        /// </summary>
        internal RacePlayerBuilder Share(string stamp)
        {
            if (RecordingStore.CommittedRecordings.Count + RecordingStore.CommittedTrees.Count + Ledger.Actions.Count > 0)
                throw new InvalidOperationException("the export reads the whole model: build the race folder before the test's own model");
            // The mod flushes every file it writes to the device. In memory, where there is such a folder, that costs nothing:
            // on a busy disk the thousand files of the largest race took 14 s.
            string save = Path.Combine(Directory.Exists(InMemory) ? InMemory : Path.GetTempPath(), "parsek-race-folder-" + Path.GetRandomFileName());
            string rootBefore = RecordingPaths.SaveRootOverrideForTesting;
            bool quietBefore = ParsekLog.SuppressLogging;
            ParsekLog.SuppressLogging = true;
            RecordingPaths.SaveRootOverrideForTesting = save;
            Directory.CreateDirectory(save);
            try
            {
                missions.ForEach(mission => Commit(mission, save));
                Ledger.AddActions(milestones);
                if (replaced.Count > 0)
                {
                    ParsekScenario.SetInstanceForTesting(new ParsekScenario
                    {
                        RecordingSupersedes = replaced, RecordingRewindRetirements = new List<RecordingRewindRetirement>(),
                        LedgerTombstones = new List<LedgerTombstone>(), RewindPoints = new List<RewindPoint>(),
                    });
                    ParsekScenario.Instance.BumpSupersedeStateVersion();
                    EffectiveState.ResetCachesForTesting();
                }
                Export(new RaceExportSource(memory.Files, PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false, race.Content,
                    race.Manifest.PartSets), RaceFolderBuilder.Utc(stamp));
            }
            finally
            {
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                Ledger.Clear();
                if (replaced.Count > 0)
                    ParsekScenario.ResetInstanceForTesting();
                EffectiveState.ResetCachesForTesting();
                RecordingPaths.SaveRootOverrideForTesting = rootBefore;
                ParsekLog.SuppressLogging = quietBefore;
                Directory.Delete(save, true);
            }
            return this;
        }

        /// <summary>
        /// Every share from now on is from after the end of the game, and says that the player chose another stage (design 7.10). The
        /// folder's own <c>race.cfg</c> gets no end: staging writes it.
        /// </summary>
        internal RacePlayerBuilder Chooses(string end, string to)
        {
            endOfTheGame = RaceFolderBuilder.Utc(end);
            memory.ChoiceMade = true;
            memory.Chosen = new StageChoice { From = endOfTheGame.Value, To = RaceFolderBuilder.Utc(to) };
            return this;
        }

        /// <summary>
        /// Shares what is in the model now, with the loops the scene plans, by the real export over the files of that
        /// save: the caller loaded it and takes it away again.
        /// </summary>
        internal RacePlayerBuilder ShareModel(string saveRoot, string stamp)
        {
            string rootBefore = RecordingPaths.SaveRootOverrideForTesting;
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            try
            {
                foreach (Recording rec in RecordingStore.CommittedRecordings)
                {
                    rec.PrecHash = HashOf(saveRoot, RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
                    rec.VesselSnapshotHash = HashOf(saveRoot, RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
                    rec.GhostSnapshotHash = HashOf(saveRoot, RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
                }
                var source = new RaceExportSource(memory.Files, PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false, race.Content,
                    race.Manifest.PartSets) { DrawnOn = LoopTails.Kept };
                // A look a second, as the exchange has it, until every launch is read.
                do
                    source.LoopsToken(Newest?.Loops);
                while (source.Loops() != null && source.Loops().NotRead.Count > 0);
                Export(source, RaceFolderBuilder.Utc(stamp));
            }
            finally
            {
                EffectiveState.ResetCachesForTesting();
                RecordingPaths.SaveRootOverrideForTesting = rootBefore;
            }
            return this;
        }

        /// <summary>Puts a mission into the model as a load leaves it, with its files in the save.</summary>
        private void Commit(RecordingBuilder[] mission, string save)
        {
            BranchPoint[] points;
            joints.TryGetValue(mission[0].GetRecordingId(), out points);
            new ScenarioWriter().WithV3Format().AddRecordingsAsTree(mission, branchPoints: points).WriteSidecarFiles(save);
            RecordingTree tree = ScenarioWriter.MaterializeTree(mission, branchPoints: points);
            foreach (RecordingBuilder flight in mission)
            {
                Recording rec = tree.Recordings[flight.GetRecordingId()];
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(flight.BuildTrajectoryNode(), rec);
                rec.PrecHash = HashOf(save, RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
                rec.VesselSnapshotHash = HashOf(save, RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId));
                rec.GhostSnapshotHash = HashOf(save, RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId));
                RecordingStore.AddCommittedInternal(rec);
            }
            RecordingStore.AddCommittedTreeInternal(tree);
        }

        private static string HashOf(string save, string relativePath)
        {
            string path = Path.Combine(save, relativePath);
            return File.Exists(path) ? SidecarContentHash.ComputeFile(path) : null;
        }

        private void Export(IPublicStateSource source, DateTime now)
        {
            // Every change counts as seen now, so the standing has the stamp that the test names.
            memory.FirstSeenUtc = new Dictionary<string, DateTime>();
            var ports = new SyncPorts { Local = mirror, Clock = new Race.Sim.FakeClock(now), Own = source };
            var inputs = new SyncInputs
            {
                PlayerId = Id, RaceFormat = race.Manifest.RaceFormat, Look = Look, Memory = memory, Mirror = OwnMirror.Scan(mirror, Id),
                Race = endOfTheGame.HasValue ? new RaceManifest { EndRealTime = endOfTheGame } : null,
            };
            SyncResult result = RaceSync.Run(ports, inputs);
            if (result.Outcome == SyncOutcome.Deriving)
            {
                Func<bool> step = source.Derive(result.PublicState, file => RaceSync.KeepPayload(mirror, memory.Files, file));
                while (step()) { }
                result = RaceSync.Run(ports, inputs);
            }
            string held = string.Join(" ", (result.PublicState?.NotReadyTrees ?? new PublicTreeNotReady[0]).Select(t => t.TreeId + ":" + t.Reason));
            if (result.Outcome != SyncOutcome.Exported || held.Length > 0)
                throw new InvalidOperationException(Look.DisplayName + " did not share: " + result.Outcome + " " + result.Reason + " " + held);
        }

        /// <summary>
        /// Lets the newest standing say more than the export can yet (a tool's mark, an uncounted part, a
        /// note). The next one is chained to it and is the export's alone again.
        /// </summary>
        internal RacePlayerBuilder Says(Action<Standing> more)
        {
            Standing newest = Newest;
            more(newest);
            mirror.Files[RacePaths.OwnStanding(newest.Seq)] = StandingCodec.Write(newest, newest.RaceFormat);
            return this;
        }

        /// <summary>The newest standing says that this player's game had the other's newest one when it was shared.</summary>
        internal RacePlayerBuilder Saw(RacePlayerBuilder other)
        {
            OwnMirrorState theirs = OwnMirror.Scan(other.mirror, other.Id);
            return Says(standing =>
            {
                standing.Seen[other.Id] = theirs.Latest.Seq;
                standing.SeenProofs[other.Id] = theirs.Standings[theirs.Latest.Seq];
            });
        }

        /// <summary>What happens to this player's shared files after the last share. Several are done in the order they are given.</summary>
        internal RacePlayerBuilder With(RaceFault fault)
        {
            faults.Add(fault);
            return this;
        }

        /// <summary>Undoes every fault: the sync program finished, or the player's own game put its files back.</summary>
        internal RacePlayerBuilder Repair()
        {
            faults.Clear();
            return this;
        }

        /// <summary>Every file of the player's folder by its path in it, with the faults.</summary>
        internal SortedDictionary<string, byte[]> Files()
        {
            return Damaged().Files;
        }

        internal List<string> Placeholders()
        {
            return Damaged().Placeholders;
        }

        private RaceDamage Damaged()
        {
            var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
            {
                { RaceManifestCodec.PlayerFileName, RaceFolderBuilder.Cfg(RaceManifestCodec.WritePlayer(joined)) },
            };
            foreach (KeyValuePair<string, byte[]> file in mirror.Files)
                files[file.Key.Substring(Own.Length)] = file.Value;
            var damage = new RaceDamage(files);
            faults.ForEach(damage.Do);
            return damage;
        }
    }
}
