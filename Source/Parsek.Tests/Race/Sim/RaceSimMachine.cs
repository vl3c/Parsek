using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Parsek.Tests.Generators;

namespace Parsek.Tests.Race.Sim
{
    /// <summary>The game was killed at a write. Nothing after it happens.</summary>
    internal sealed class SimKilled : Exception
    {
    }

    /// <summary>The race directory of a machine: a folder in memory that can be full, and at whose writes the game can end.</summary>
    internal sealed class SimDisk : IRaceFolder
    {
        private readonly InMemoryRaceFolder folder;

        internal SimDisk(InMemoryRaceFolder folder)
        {
            this.folder = folder;
        }

        internal bool IsFull;
        /// <summary>The write after this many is the last; negative: none is.</summary>
        internal int WritesUntilKilled = -1;
        /// <summary>The write at which the game ends still reaches the disk.</summary>
        internal bool LastWriteLands;
        internal bool Killed { get; private set; }

        private void Alive()
        {
            if (Killed)
                throw new SimKilled();
        }

        private bool Write(Func<bool> write, out string reason)
        {
            Alive();
            reason = null;
            if (WritesUntilKilled-- == 0)
            {
                Killed = true;
                if (LastWriteLands)
                    write();
                throw new SimKilled();
            }
            if (IsFull)
                reason = "io:IOException";
            return !IsFull;
        }

        public bool SafeWriteNew(string relativePath, byte[] bytes, out string reason)
        {
            return Write(() => folder.SafeWriteNew(relativePath, bytes, out _), out reason) && folder.SafeWriteNew(relativePath, bytes, out reason);
        }

        public bool Replace(string relativePath, byte[] bytes, out string reason)
        {
            return Write(() => folder.Replace(relativePath, bytes, out _), out reason) && folder.Replace(relativePath, bytes, out reason);
        }

        public bool Move(string fromPath, string toPath, out string reason)
        {
            return Write(() => folder.Move(fromPath, toPath, out _), out reason) && folder.Move(fromPath, toPath, out reason);
        }

        public bool Delete(string relativePath, out string reason)
        {
            Alive();
            return folder.Delete(relativePath, out reason);
        }

        public void RepairReplace(string relativePath)
        {
            Alive();
            folder.RepairReplace(relativePath);
        }

        public string PathOf(string relativePath)
        {
            return folder.PathOf(relativePath);
        }

        public bool TryRead(string relativePath, int maxBytes, out byte[] bytes, out string reason)
        {
            Alive();
            return folder.TryRead(relativePath, maxBytes, out bytes, out reason);
        }

        public bool TryList(string relativeDirectory, int maxEntries, out string[] names, out string reason)
        {
            Alive();
            return folder.TryList(relativeDirectory, maxEntries, out names, out reason);
        }

        public bool Exists(string relativePath)
        {
            Alive();
            return folder.Exists(relativePath);
        }
    }

    /// <summary>
    /// The player's flights as the exchange asks for them. The driver derives files for 2 ms a frame by the
    /// real time, so a frame that ends after so many files has to take that long, and one that has to do them
    /// all does them in one call: a scene cut off after so many frames is then the same cut at every run.
    /// </summary>
    internal sealed class SimPublicState : IPublicStateSource
    {
        private readonly FakePublicState own;
        internal int FilesPerFrame = int.MaxValue;
        /// <summary>Planted: a mission that cannot be read is not named.</summary>
        internal bool LeavesHeldOut;
        /// <summary>Planted: a mission whose files are still being written is said to be unreadable for good.</summary>
        internal bool GivesHeldUp;

        internal SimPublicState(FakePublicState own)
        {
            this.own = own;
        }

        public bool CountStats() => own.CountStats();

        public ulong ChangeToken()
        {
            return own.ChangeToken();
        }

        public bool HasPendingFlight()
        {
            return own.HasPendingFlight();
        }

        public bool HasVessel()
        {
            return own.HasVessel();
        }

        public bool HasUnsavedFlight()
        {
            return own.HasUnsavedFlight();
        }

        public int DiscardsByPlayer()
        {
            return own.DiscardsByPlayer();
        }

        public string LoopsToken(IReadOnlyList<StandingLoop> shared)
        {
            return own.LoopsToken(shared);
        }

        public bool Prepare()
        {
            return own.Prepare();
        }

        public PublicStateResult Snapshot(ICollection<string> sharedFlights)
        {
            PublicStateResult result = own.Snapshot(sharedFlights);
            if (LeavesHeldOut && result.Shared != null)
                result.Shared = WithHeld(result.Shared, new List<PublicTreeNotReady>());
            if (GivesHeldUp && result.Shared != null)
                result.Shared = WithHeld(result.Shared, result.Shared.NotReadyTrees.Select(GivenUp).ToList());
            return result;
        }

        private static PublicState WithHeld(PublicState of, List<PublicTreeNotReady> held)
        {
            return new PublicState(of.Recordings.ToList(), of.Trees.ToList(), held, of.Milestones.ToList(), null, null, of.SaveMarks, of.DebugCompletions, of.Loops).With(of.Stats);
        }

        private static PublicTreeNotReady GivenUp(PublicTreeNotReady held)
        {
            held.CanPass = false;
            return held;
        }

        public Func<bool> Derive(PublicState state, Func<PublicFile, string> keep)
        {
            Func<bool> next = own.Derive(state, keep);
            return () =>
            {
                Stopwatch frame = Stopwatch.StartNew();
                for (int i = 0; i < FilesPerFrame; i++)
                {
                    if (!next())
                        return false;
                }
                while (frame.Elapsed.TotalMilliseconds < 2.0)
                {
                }
                return true;
            };
        }

        public void RetryFailed()
        {
            own.RetryFailed();
        }
    }

    /// <summary>
    /// One PC with one race save: its race directory, its clock, its view of the shared folder and the flights
    /// of its player. The exchange on it is the real one, <see cref="RaceSyncDriver"/> with everything behind
    /// it. It is the one machine fake of the race tests.
    /// </summary>
    internal sealed class RaceSimMachine
    {
        internal readonly string Name;
        internal readonly string PlayerId;
        internal readonly FakeClock Clock;
        internal readonly InMemoryRaceFolder Files = new InMemoryRaceFolder().With(RaceManifestCodec.LocalFileName, InMemoryRaceFolder.LocalCfg());
        private readonly FakeSyncedStore store;
        /// <summary>The race as this PC reads it; without an end, unless a test says another one.</summary>
        internal RaceManifest Race;
        /// <summary>The bodies of this PC's game; null: not known.</summary>
        internal ICollection<string> KnownBodies;

        // The save.
        internal List<FakePublicState.Flight> Flights = new List<FakePublicState.Flight>();
        /// <summary><see cref="FakePublicState.FromFlights"/>.</summary>
        internal readonly List<StandingStat> Numbers = new List<StandingStat>();
        /// <summary>Why a mission cannot be read, by its id.</summary>
        internal readonly Dictionary<string, string> Held = new Dictionary<string, string>();
        internal readonly List<PublicMilestone> Milestones = new List<PublicMilestone>();
        internal bool InReFly;
        /// <summary>The flights the player took back: discarded, replaced, or not in the older save that is played on.</summary>
        internal readonly HashSet<string> TakenBack = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The flights of today, while an older save is looked at; null otherwise.</summary>
        internal List<FakePublicState.Flight> Today;
        internal List<FakePublicState.Flight> OlderSave;
        /// <summary>A mission is flown, or waits for its merge; in this save, today's and the older one.</summary>
        internal bool Flies, TodayFlies, OlderSaveFlies;
        /// <summary>
        /// While an older save is looked at: it holds a flight that was never shared, so the game shares it, by its
        /// one exception (design 7.5).
        /// </summary>
        internal bool LookIsNews;
        /// <summary>The earliest that this PC's clock ever said.</summary>
        internal DateTime EarliestClock = DateTime.MaxValue;
        /// <summary>How many missions the player threw away.</summary>
        internal int Discards;
        /// <summary>What the player did beside flying.</summary>
        internal int Booked;
        /// <summary>A craft of the player is in the world.</summary>
        internal bool Vessel;
        /// <summary>The race mark in the save. An older save can have an older one.</summary>
        internal ConfigNode Mark;

        // The PC.
        internal bool Joined;
        internal bool IsRewatching;
        internal bool FolderIsAway;
        internal bool DiskIsFull;
        /// <summary>A path of the shared folder that another program holds; null: none.</summary>
        internal string SharedFileHeld;
        internal int CopiesPerFrame = int.MaxValue;
        internal int FilesPerFrame = int.MaxValue;
        internal SimPlant Plant;

        // The game that runs.
        private SyncMemory memory;
        /// <summary>What the save's SHARED node says: every save has what the game knew then or earlier.</summary>
        internal int SharedThrough;
        private FakePublicState own;
        private SimPublicState source;
        private RaceSyncDriver driver;
        /// <summary>By player id, as the game last had them. The next game has them from the cache.</summary>
        private readonly Dictionary<string, RivalStandingVerdict> rivals = new Dictionary<string, RivalStandingVerdict>(StringComparer.Ordinal);
        internal SimDisk Disk { get; private set; }
        internal FakeRaceTransport Transport { get; private set; }

        internal RaceSimMachine(FakeSyncedStore store, string name, string playerId, DateTime now)
        {
            this.store = store;
            Name = name;
            PlayerId = playerId;
            Clock = new FakeClock(now);
            RaceManifestCodec.TryReadRace(InMemoryRaceFolder.RaceCfg(), out Race, out _);
            Race.EndRealTime = null;
            Mark = RaceLinkCodecTests.BuildLinkNode();
            Mark.SetValue(RaceLinkCodec.KeyPlayerId, playerId);
            Mark = RaceLinkCodec.WithSlot(Mark, Seat);
            NewGame();
        }

        /// <summary>The space center the last scene was entered at.</summary>
        internal int Site => int.Parse(Mark.GetValue(RaceLinkCodec.KeySiteSlot), CultureInfo.InvariantCulture);

        /// <summary>A look and a space center of the player's own: one of each to every player, so no two share one.</summary>
        private int Seat => Math.Max(0, "1234".IndexOf(PlayerId[PlayerId.Length - 1]));

        /// <summary>He joined where others are, in the look they all wear, and what is settled holds.</summary>
        internal bool Settles;

        /// <summary>Joins in the first look, as everybody does who joins at that moment, on site
        /// <paramref name="slot"/>; without one on his own <see cref="Seat"/>.</summary>
        internal void Join(int? slot = null)
        {
            Settles = slot != null;
            Mark = RaceLinkCodec.WithSlot(Mark, slot ?? Seat);
            byte[] record = System.Text.Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(
                InMemoryRaceFolder.PlayerCfg(PlayerId, Name, Settles ? 1 : Seat, slot ?? Seat)));
            store.Write(Name, RacePaths.SharedPlayer(PlayerId) + "/" + RaceManifestCodec.PlayerFileName, record);
            Files.Files[RacePaths.OwnPlayer] = record;
            Joined = true;
        }

        internal bool InScene => driver != null;
        /// <summary>The scene's; null outside one.</summary>
        internal RaceSyncDriver Driver => driver;
        internal bool InFlight { get; private set; }
        /// <summary>The save is loaded, and its scenes follow each other.</summary>
        internal bool IsLoaded { get; private set; }
        /// <summary>What the scene's last run of the exchange came to; null outside a scene.</summary>
        internal SyncResult Result => driver != null ? ResultOf(driver) : null;
        /// <summary>How the copy to the shared folder stands, as the game last said it.</summary>
        internal string Share => memory.LoggedShare;

        internal bool IsHindered => IsRewatching || InReFly || FolderIsAway || DiskIsFull || SharedFileHeld != null || Held.Count > 0;

        internal void ClearHindrances()
        {
            IsRewatching = InReFly = FolderIsAway = DiskIsFull = false;
            SharedFileHeld = null;
            Held.Clear();
        }

        /// <summary>What <c>local.cfg</c> has of what the player was told; null before the first.</summary>
        private ConfigNode told;

        /// <summary>From the main menu: what the last game remembered is gone, but for what the save's files say.</summary>
        internal void NewGame()
        {
            told = memory?.Told?.Write() ?? told;
            IsLoaded = false;
            driver = null;
            memory = new SyncMemory();
            own = new FakePublicState(memory.Files);
            source = new SimPublicState(own);
            Disk = new SimDisk(Files);
            Transport = new FakeRaceTransport(store, Name, Disk);
        }

        internal void EnterScene(bool inFlight = false)
        {
            InFlight = inFlight;
            TakeSave();
            own.Held.Clear();
            foreach (KeyValuePair<string, string> held in Held)
                own.Held.Add(held.Key, held.Value);
            own.NotReady = InReFly ? "re-fly" : null;
            source.FilesPerFrame = FilesPerFrame;
            source.LeavesHeldOut = Plant == SimPlant.HeldMissionLeftOut;
            source.GivesHeldUp = Plant == SimPlant.HeldMissionKeepsNobodyWaiting;
            Disk.IsFull = DiskIsFull;
            Transport.Missing = FolderIsAway;
            Transport.PerStep = CopiesPerFrame;
            Transport.Fails.Clear();
            if (SharedFileHeld != null)
                Transport.Fails[SharedFileHeld] = "io:IOException";
            if (Plant == SimPlant.SaysItAgain)
                memory.Warned.Clear();
            if (Plant == SimPlant.NumberGivenTwice && OwnMirror.Scan(Files, PlayerId).HighestSeq > 1)
                Files.Files.Remove(RacePaths.OwnStanding(OwnMirror.Scan(Files, PlayerId).HighestSeq));

            ConfigNode node;
            RaceLocal local = null;
            string reason;
            if (!RaceCfgText.TryParse(Files.Files[RaceManifestCodec.LocalFileName], out node, out reason)
                || !RaceManifestCodec.TryReadLocal(node, out local, out reason))
                throw new InvalidOperationException(RaceManifestCodec.LocalFileName + ": " + reason);
            IRaceTransport transport = Transport;
            if (Plant == SimPlant.StandingBeforeItsFiles || Plant == SimPlant.StandingKeptBack)
                transport = new PlantedTransport(Transport, Plant);
            Mark = RaceSession.MarkNow(Mark, Files);
            driver = new RaceSyncDriver(Disk);
            // As RaceSession.StartSync does.
            driver.OnSessionStart(source, Clock, transport, new SyncInputs
            {
                SharedThrough = SharedThrough,
                PlayerId = PlayerId, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Race = Race, Told = RaceTold.Read(told), KnownBodies = KnownBodies, Memory = memory, InFlight = inFlight, LoadedSave = !IsLoaded,
                Look = new StandingLook { DisplayName = Name, Look = Settles ? local.Look : Seat, Suit = Settles ? local.Suit : null, SiteSlot = Site }, LastStandingDigest = local.LastStandingDigest,
            });
            IsLoaded = true;
            NoteRivals();
        }

        private static readonly FieldInfo LastResult = typeof(RaceSyncDriver).GetField("last", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>Of the driver's last run; null once it has let go.</summary>
        internal static SyncResult ResultOf(RaceSyncDriver driver)
        {
            return (SyncResult)LastResult.GetValue(driver);
        }

        private void NoteRivals()
        {
            foreach (RivalStandingVerdict verdict in ResultOf(driver)?.Verdicts ?? new List<RivalStandingVerdict>())
                rivals[verdict.PlayerId] = verdict;
        }

        /// <summary>What the import says of a rival; null before it said anything.</summary>
        internal RivalStandingVerdict? VerdictOf(string rivalId)
        {
            RivalStandingVerdict verdict;
            return rivals.TryGetValue(rivalId, out verdict) ? verdict : (RivalStandingVerdict?)null;
        }

        /// <summary>What was said of the rivals is of files that are gone.</summary>
        internal void LoseRivals()
        {
            rivals.Clear();
        }

        private void TakeSave()
        {
            own.Flights.Clear();
            own.Flights.AddRange(Flights);
            own.FromFlights = Numbers;
            own.Milestones.Clear();
            own.Milestones.AddRange(Milestones);
            own.Pending = Flies;
            own.Vessel = Vessel;
            own.Discards = Discards;
            // Planted: a scene change counts as something the player did.
            own.Booked = Booked + (Plant == SimPlant.LookTakenForPlayingOn && IsLoaded ? 1 : 0);
        }

        /// <summary>The player did something in the scene that goes on, and a second has gone by.</summary>
        internal void ChangeInScene()
        {
            TakeSave();
            Clock.AdvanceReal(TimeSpan.FromSeconds(1));
        }

        /// <summary>The last frame left work for the next one; the scene can have ended there.</summary>
        internal bool IsAtWork { get; private set; }

        /// <summary>False when there is no work left in this scene.</summary>
        internal bool Frame()
        {
            bool goesOn = driver.Step();
            IsAtWork = goesOn;
            SharedThrough = driver.SharedThrough;
            NoteRivals();
            string file = Plant == SimPlant.RivalFileGone
                ? Files.Files.Keys.FirstOrDefault(p => p.StartsWith("rivals/", StringComparison.Ordinal) && p.Contains("/payload/")) : null;
            if (file != null)
                Files.Files.Remove(file);
            return goesOn;
        }

        internal void LeaveScene(bool toMainMenu = false)
        {
            if (driver == null)
                return;
            try
            {
                // Not cut off by the real time, which no run would repeat.
                if (toMainMenu)
                    driver.Leave(60000);
                else
                    driver.Stop();
            }
            catch (SimKilled)
            {
                // At the last write of the scene.
            }
            driver = null;
        }

        /// <summary>
        /// A transport with a defect. It answers for a file that it does not send: every flight's file is said to
        /// be out before it is, or no standing after the first ever goes.
        /// </summary>
        private sealed class PlantedTransport : IRaceTransport
        {
            private readonly FakeRaceTransport real;
            private readonly SimPlant plant;
            private readonly List<RaceArrival> lies = new List<RaceArrival>();

            internal PlantedTransport(FakeRaceTransport real, SimPlant plant)
            {
                this.real = real;
                this.plant = plant;
            }

            public void RequestCopy(RaceCopyRequest request)
            {
                bool isStanding = request.SharedPath.EndsWith(RaceFileNames.StandingSuffix, StringComparison.Ordinal);
                if (request.Direction == RaceCopyDirection.ToShared && (plant == SimPlant.StandingBeforeItsFiles ? !isStanding
                    : isStanding && !request.SharedPath.EndsWith(RaceFileNames.Standing(1), StringComparison.Ordinal)))
                    lies.Add(new RaceArrival { SharedPath = request.SharedPath, Proof = request.Proof });
                else
                    real.RequestCopy(request);
            }

            public void RequestDeletion(string sharedPath)
            {
                real.RequestDeletion(sharedPath);
            }

            public void Forget(string sharedPath)
            {
                real.Forget(sharedPath);
            }

            public List<RaceArrival> Drain()
            {
                List<RaceArrival> all = real.Drain();
                all.AddRange(lies);
                lies.Clear();
                return all;
            }

            public bool HasWork => lies.Count > 0 || real.HasWork;

            public void BeginPoll()
            {
                real.BeginPoll();
            }

            public void RequestListing(string sharedDirectory, int maxEntries, bool withStamps)
            {
                real.RequestListing(sharedDirectory, maxEntries, withStamps);
            }

            public void RequestProof(RaceCopyRequest request)
            {
                real.RequestProof(request);
            }

            public void Step()
            {
                real.Step();
            }

            public void Stop()
            {
                lies.Clear();
                real.Stop();
            }
        }
    }
}
