using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Runs the exchange of one session (design 15.3): it shares what is new into the own mirror and copies
    /// to the shared folder what is not there yet. That takes longer than a frame, so the caller asks
    /// <see cref="Step"/> in every frame of the scene, and may stop at any point (<see cref="Stop"/>): what
    /// is written by then is used the next time.
    ///
    /// <para>It does so at once when a scene begins, after the player committed something, and once a minute
    /// (a poll). In a flight only the first two, and only into the own mirror: a file of the shared
    /// folder can hold the game up while it is opened. No tick begins while a poll is at work.</para>
    /// </summary>
    internal sealed class RaceSyncDriver
    {
        internal const string Tag = "RaceSync";
        /// <summary>What is read from the own model, by whoever reads it.</summary>
        internal const string ExportTag = "RaceExport";
        internal const string BoardTag = "RaceBoard";
        internal const string StatsTag = "RaceStats";

        /// <summary>File names listed in one log line.</summary>
        private const int MaxListed = 5;

        /// <summary>How often the shared folder is looked at (design 7.6).</summary>
        internal static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(60);
        /// <summary>How often the driver asks whether there is anything to do.</summary>
        private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(1);
        /// <summary>How long a player who leaves a flight for the main menu may be kept waiting.</summary>
        internal const double LeaveMs = 2000;

        /// <summary>What a frame gives to deriving.</summary>
        private const double StepMs = 2.0;
        /// <summary>A game that ends derives at most this many files a second time, and compares as many with the shared ones.</summary>
        private const int FilesPerSave = 64;
        /// <summary>How long a message stays: long enough to read a player, a first and two dates.</summary>
        private const float MessageSeconds = 10f;

        private readonly IRaceFolder folder;
        private readonly Stopwatch frame = new Stopwatch();
        private SyncPorts ports;
        private SyncInputs inputs;
        private SyncResult last;
        /// <summary>The deriving under way; null when there is none.</summary>
        private Func<bool> derive;
        /// <summary>A flight's run comes when the source is prepared for it.</summary>
        private bool preparing;
        /// <summary>The own index could not be written in this scene.</summary>
        private bool indexFailed;
        private bool stopped;
        /// <summary>No race file could be written when it was last asked.</summary>
        private bool frozen;
        /// <summary>The player asked for a poll now.</summary>
        private bool requested;
        private DateTime lastLook, lastPoll, lastEndLook, stopAsked;
        /// <summary>A slow folder does not hold the player who wants to stop for longer.</summary>
        private static readonly TimeSpan MostStopWait = TimeSpan.FromSeconds(30);
        /// <summary><see cref="IPublicStateSource.ChangeToken"/> at the last run; null when it failed in a flight.</summary>
        private ulong? sharedToken;
        /// <summary><see cref="IPublicStateSource.HasPendingFlight"/> at the last run.</summary>
        private bool sharedPending;
        /// <summary>A flight's files were not saved yet then.</summary>
        private bool sharedUnsaved;
        /// <summary>The player's numbers are being counted, or were counted since the last run.</summary>
        private bool numbersWait;
        /// <summary>They are not counted to the end yet.</summary>
        private bool counting;
        /// <summary>What the last run could not share for want of files; null when it wanted none.</summary>
        private ulong? derivedToken;
        /// <summary>The shared folder is being asked, and local.cfg does not say so yet.</summary>
        private bool noteSync;
        /// <summary>A stage that this player started is on its way out already.</summary>
        private bool startSaid;
        /// <summary>The last line said of each kind: a poll a minute repeats most of them.</summary>
        private readonly Dictionary<string, string> said = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary><see cref="SyncMemory.Board"/>.</summary>
        internal RaceBoard Board => inputs?.Memory.Board;
        /// <summary><see cref="SyncMemory.Stats"/>.</summary>
        internal StatBoard Stats => inputs?.Memory.Stats;
        /// <summary><see cref="SyncMemory.Finals"/>.</summary>
        internal IReadOnlyList<RaceFinal> Finals => inputs?.Memory.Finals;
        /// <summary>The end that counts now (<see cref="RaceStages.CurrentEnd"/>); null when there is none.</summary>
        internal DateTime? CurrentEnd => inputs == null ? null : RaceEndNotices.CurrentEnd(inputs.Race, inputs.Memory.Rivals.Stages);

        /// <summary><see cref="SyncMemory.WaitsFor"/>; never null.</summary>
        internal List<string> WaitsFor => inputs?.Memory.WaitsFor ?? new List<string>();
        /// <summary><see cref="SyncMemory.CanChoose"/>.</summary>
        internal bool CanChoose => inputs != null && inputs.Memory.CanChoose;
        /// <summary>The end of the next stage that this player chose, while it has not started; null when not.</summary>
        internal DateTime? OwnChoice => inputs == null ? null : RaceSync.OwnChoice(inputs, inputs.Memory.Rivals.Stages)?.To;
        /// <summary><see cref="RaceStages.OfferTo"/>; null while a stage runs.</summary>
        internal StageOffer Offered => inputs?.Memory.Final == null || Board == null ? null
            : inputs.Memory.Rivals.Stages.OfferTo(inputs.PlayerId, Board.Players, Now);

        /// <summary>The time that the ends of the game go by (<see cref="RaceSync.GameTime"/>).</summary>
        internal DateTime Now => inputs == null ? DateTime.UtcNow : RaceSync.GameTime(ports.Clock, inputs);

        /// <summary><see cref="RaceSync.Choose"/>, and out with it.</summary>
        internal bool Choose(DateTime? to)
        {
            if (inputs == null || stopped || !RaceSync.Choose(inputs, to, Now))
                return false;
            RequestSyncNow();
            return true;
        }

        /// <summary>The player is to be asked what next (<see cref="RaceEndNotices.IsAskDue"/>).</summary>
        internal bool IsAskDue => inputs != null && !stopped && inputs.Memory.EndNotices.IsAskDue(CurrentEnd);

        internal void NoteAsked()
        {
            inputs.Memory.EndNotices.NoteAsked(CurrentEnd);
        }

        /// <summary>Whether the dialog about the result can open now, so that no message has to say it; null: it cannot.</summary>
        internal Func<bool> TakesResult;

        /// <summary>The player stops, or stays after all: the next standing says so, and goes out at once.</summary>
        internal void StopPlaying(bool stops)
        {
            if (inputs == null || stopped)
                return;
            inputs.Memory.Stopping = stops;
            stopAsked = ports.Clock.UtcNow;
            RequestSyncNow();
        }

        /// <summary>
        /// The standing that says the player stopped lies in the shared folder, or nothing more is done about it now: the folder is
        /// away, or something holds the sharing.
        /// </summary>
        internal bool IsStopDone
        {
            get
            {
                if (inputs == null || stopped || frozen || IsPast(stopAsked, MostStopWait))
                    return true;
                if (requested || last == null)
                    return false;
                Standing latest = inputs.Mirror.Latest;
                return latest != null && latest.Stopped && RaceSync.IsShared(inputs, latest.Seq) || !HasWork;
            }
        }

        /// <summary><see cref="SyncMemory.MissingParts"/>; null before the scene's exchange began.</summary>
        internal Dictionary<string, SortedSet<string>> MissingParts => inputs?.Memory.MissingParts;

        /// <summary><see cref="SyncMemory.SharedThrough"/>; 0 before the scene's exchange began.</summary>
        internal int SharedThrough => inputs?.Memory.SharedThrough ?? 0;

        internal RaceSyncReport Report
        {
            get
            {
                string freeze;
                bool may = RaceFreeze.WritesAllowed(out freeze);
                return RaceSyncReport.Of(last, inputs != null && inputs.InFlight, lastPoll, may ? null : freeze,
                    last == null ? RivalsLook.UnderWay : inputs.Memory.Rivals.LookAt(inputs.Memory.Shared, HasFolderWork));
            }
        }

        /// <summary>
        /// Looks at the shared folder as soon as nothing is at work any more, instead of within a minute. In a flight it
        /// takes in what the save holds and leaves the folder alone, as every tick there. It also ends a pause that
        /// waits for the player's word.
        /// </summary>
        internal void RequestSyncNow()
        {
            requested = true;
            ParsekLog.Info(Tag, "Sync now requested");
        }

        /// <summary><see cref="RequestSyncNow"/> was called and its poll has not begun.</summary>
        internal bool IsSyncRequested => requested;

        internal RaceSyncDriver(IRaceFolder folder)
        {
            this.folder = folder;
        }

        /// <summary>
        /// The race host's call once the scene's load is over; a second call does nothing. Not
        /// earlier: stock loads the scenario modules in the save's own order, so while the race's
        /// loads the recordings may still be the last game's.
        /// </summary>
        /// <param name="start">All but <see cref="SyncInputs.Mirror"/>, which is read here.</param>
        /// <param name="transport">To the shared folder; null when none is named.</param>
        /// <param name="payload"><see cref="SyncPorts.Payload"/>.</param>
        internal void OnSessionStart(IPublicStateSource source, IRaceClock clock, IRaceTransport transport, SyncInputs start,
            IPayloadPathNodes payload = null)
        {
            if (inputs != null)
                return;
            inputs = start;
            ports = new SyncPorts { Local = folder, Clock = clock, Own = source, Transport = transport, Payload = payload };
            inputs.Memory.SharedThrough = Math.Max(inputs.Memory.SharedThrough, inputs.SharedThrough);
            // Who opens the game again plays again.
            inputs.Memory.Stopping = false;
            inputs.Memory.RivalsSeen &= !inputs.LoadedSave;
            inputs.Memory.EndNotices = inputs.Memory.EndNotices ?? inputs.EndNotices ?? new RaceEndNotices();
            Guarded(() =>
            {
                if (inputs.LoadedSave)
                    RaceSync.NoteLoadedContent(source, inputs.Memory);
                inputs.Mirror = OwnMirror.Scan(folder, inputs.PlayerId);
                LogOwnMirror(inputs.Mirror);
                ReadFiles();
                inputs.Mirror.History.Add(inputs.Memory.Files.History);
                if (inputs.NewSaveFolder != null)
                    NoteLocal(RaceManifestCodec.KeySaveFolder, inputs.NewSaveFolder);
                Poll();
            });
        }

        private bool IsAsking => last != null && last.Outcome == SyncOutcome.Asking;

        /// <summary>The shared folder is at work for this player, or for what is taken in of the rivals. Never in a flight.</summary>
        private bool HasFolderWork => last != null && !inputs.InFlight && ports.Transport != null
            && (ports.Transport.HasWork || RaceSync.HasImportWork(ports, inputs, last));

        private bool HasWork => preparing || derive != null || HasFolderWork;

        /// <summary>The player's numbers are not all in a share yet. No work: nothing of the game waits for them, only a test that wants the last share.</summary>
        internal bool HasNumbersToShare => numbersWait;

        /// <summary>A frame's worth of the work. False when there is none now; a later call may find some.</summary>
        internal bool Step()
        {
            if (inputs == null || stopped)
                return false;
            if (IsPast(lastEndLook, LookEvery))
                Guarded(TellTheEnd);
            if (!HasWork && !frozen && !requested && !IsTimeToLook())
            {
                CountSome();
                return false;
            }
            Guarded(() =>
            {
                string reason;
                if (!RaceFreeze.WritesAllowed(out reason))
                {
                    if (HasWork)
                        ParsekLog.Info(Tag, "stopped, reason=" + RaceReadReasons.FrozenPrefix + reason);
                    LetGo();
                    frozen = true;
                    return;
                }
                if (frozen)
                {
                    // What waited comes at once.
                    frozen = false;
                    Poll();
                    return;
                }
                if (requested && !HasWork && !inputs.Leaving)
                    Poll();
                else if (!inputs.Leaving && IsTimeToLook())
                    Look();
                if (preparing)
                    PrepareSome();
                else if (derive != null)
                    DeriveSome();
                if (HasFolderWork)
                    CopySome();
                if (noteSync && !HasWork)
                    NoteSync();
            });
            if (!preparing && derive == null)
                CountSome();
            return HasWork;
        }

        /// <summary>
        /// The player's numbers, while nothing that is shared is being made. It is no <see cref="HasWork"/>: a share never waits for them, and
        /// when they are there the next look shares them.
        /// </summary>
        private void CountSome()
        {
            if (frozen || inputs.Leaving)
                return;
            frame.Restart();
            while ((counting = ports.Own.CountStats()) && frame.Elapsed.TotalMilliseconds < StepMs)
                numbersWait = true;
            numbersWait |= counting;
        }

        /// <summary>
        /// The messages about the game's end, by the real clock and in every scene. Also while no race file may be written:
        /// the note that they were said follows when it may.
        /// </summary>
        private void TellTheEnd()
        {
            lastEndLook = ports.Clock.UtcNow;
            if (inputs.Leaving)
                return;
            RaceEndNotices notices = inputs.Memory.EndNotices;
            string text = notices.Look(CurrentEnd, Now, inputs.InFlight);
            if (text != null)
                PostOne(text);
            if (!notices.IsUnsaved || !RaceFreeze.WritesAllowed(out _))
                return;
            // A file that cannot be written now is no reason to try each second.
            notices.IsUnsaved = false;
            NoteLocal("END", node =>
            {
                if (notices.SoonOf != null)
                    node.SetValue(RaceManifestCodec.KeyEndSoonTold, notices.SoonOf, true);
                if (notices.PassedOf != null)
                    node.SetValue(RaceManifestCodec.KeyEndPassedTold, notices.PassedOf, true);
                if (notices.AskedOf != null)
                    node.SetValue(RaceManifestCodec.KeyEndAsked, notices.AskedOf, true);
            });
        }

        private bool IsTimeToLook()
        {
            return IsPast(lastLook, LookEvery);
        }

        // A clock that was set back must not stop the exchange until it is past the old time again.
        private bool IsPast(DateTime then, TimeSpan wait)
        {
            DateTime now = ports.Clock.UtcNow;
            return now < then || now - then >= wait;
        }

        /// <summary>Begins a tick when there is a reason for one and none is at work that covers it.</summary>
        private void Look()
        {
            lastLook = ports.Clock.UtcNow;
            // These two end in a run, which reads the newest state.
            if (preparing || derive != null || IsAsking)
                return;
            // The end of a mission and a save can leave the content as it was, and they free what waited for them.
            string loops = ports.Own.LoopsToken(inputs.Mirror.Latest?.Loops);
            if (ports.Own.ChangeToken() != sharedToken || loops != null && loops != inputs.Memory.SharedLoops || sharedPending && !ports.Own.HasPendingFlight()
                || sharedUnsaved && !ports.Own.HasUnsavedFlight())
                BeginRun();
            // In a flight they stay with the source, and the next scene begins with a run.
            else if (numbersWait && !counting && !inputs.InFlight && !HasWork)
                BeginRun();
            else if (!inputs.InFlight && !HasWork && IsPast(lastPoll, PollEvery))
                Poll();
        }

        /// <summary>A poll begins: the folder is asked anew, and what failed is tried again.</summary>
        private void Poll()
        {
            if (requested)
                EndPauses();
            requested = false;
            lastLook = lastPoll = ports.Clock.UtcNow;
            ports.Own.RetryFailed();
            if (!inputs.InFlight)
                inputs.Memory.Shared = null;
            noteSync = !inputs.InFlight && ports.Transport != null;
            BeginRun();
        }

        /// <summary>
        /// The two pauses that wait for the player's word: two computers wrote as this player, and the save is a copy
        /// of another. Sync now says that this is the game to go on with (design 7.15).
        /// </summary>
        private void EndPauses()
        {
            SyncMemory memory = inputs.Memory;
            if (memory.Heal.IsStopped)
            {
                memory.Heal = new OwnHeal();
                // Should it stop once more, that is news again.
                memory.Warned.Remove(RaceSync.ReasonTwoComputers);
                ParsekLog.Info(Tag, "sharing goes on after the stop for two computers");
            }
            if (memory.CopyOf == null)
                return;
            ParsekLog.Info(Tag, "this save is no copy any more: of=" + memory.CopyOf);
            memory.CopyOf = null;
            NoteLocal(RaceManifestCodec.KeySaveFolder, inputs.SaveFolder);
        }

        private void BeginRun()
        {
            if (inputs.InFlight)
                preparing = true;
            else
                Run();
        }

        private void PrepareSome()
        {
            frame.Restart();
            while (ports.Own.Prepare())
            {
                if (frame.Elapsed.TotalMilliseconds >= StepMs)
                    return;
            }
            preparing = false;
            Run();
        }

        private void DeriveSome()
        {
            frame.Restart();
            while (derive())
            {
                if (frame.Elapsed.TotalMilliseconds >= StepMs)
                    return;
            }
            derive = null;
            SaveFiles();
            BeginRun();
        }

        private void CopySome()
        {
            ports.Transport.Step();
            if (last.Outcome == SyncOutcome.Asking)
            {
                Run();
                if (last.Outcome == SyncOutcome.Asking && !ports.Transport.HasWork)
                {
                    RaceSync.StopAsking(ports, inputs);
                    Run();
                }
            }
            else
            {
                RaceSync.CopyOut(ports, inputs, last);
                Prune();
            }
            ImportSome();
            LogShare();
            if (inputs.Memory.UnsavedFiles >= FilesPerSave || !ports.Transport.HasWork)
                SaveFiles();
        }

        private void ImportSome()
        {
            bool isDone = RaceSync.ImportSome(ports, inputs, last);
            if (isDone)
            {
                KeepBoard(last);
            }
            bool wasFirst = isDone && inputs.FirstImportDone == false;
            if (wasFirst)
            {
                inputs.FirstImportDone = true;
                NoteLocal(RaceManifestCodec.KeyFirstImportDone, "True");
            }
            int look = last.NewLook;
            last.NewLook = -1;
            if (look >= 0)
            {
                // He gets another color and keeps his suit; without its key the file would give him the new color's.
                // The file may be newer than the inputs: what he picked in Settings since this visit began stays.
                string was = inputs.Look.Look.ToString(CultureInfo.InvariantCulture);
                string suit = inputs.Look.Wears.ToString(CultureInfo.InvariantCulture);
                inputs.Look.Suit = inputs.Look.Wears;
                inputs.Look.Look = look;
                NoteLocal(RaceManifestCodec.KeyLook, node =>
                {
                    string picked = node.GetValue(RaceManifestCodec.KeyLook);
                    if (!string.IsNullOrEmpty(picked) && picked != was)
                        return;
                    node.SetValue(RaceManifestCodec.KeyLook, look.ToString(CultureInfo.InvariantCulture), true);
                    if (string.IsNullOrEmpty(node.GetValue(RaceManifestCodec.KeySuit)))
                        node.SetValue(RaceManifestCodec.KeySuit, string.IsNullOrEmpty(picked) ? suit : picked, true);
                });
            }
            bool moved = Move(last);
            Post(last);
            // What a newcomer flew waited for this, or what has no sure date, and a new look or site is in the next standing.
            if (wasFirst || look >= 0 || moved || isDone && last.Reason == RaceSync.ReasonClockUnsure)
                Run();
        }

        /// <summary>
        /// Notes the move to another space center, which every later scene goes by (<see cref="RaceSession.MarkNow"/>).
        /// This scene stays as it was built. What could not be noted has not happened: nobody is told, and the
        /// next poll finds the clash again.
        /// </summary>
        private bool Move(SyncResult result)
        {
            int slot = result.NewSlot;
            result.NewSlot = -1;
            if (slot < 0 || !NoteLocal(RaceManifestCodec.NodeMoved, node =>
                {
                    node.RemoveNodes(RaceManifestCodec.NodeMoved);
                    node.AddNode(RaceManifestCodec.WriteMoved(inputs.PlayerId, slot));
                }))
                return false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "space center moved: from={0} to={1}", inputs.Look.SiteSlot, slot));
            inputs.Look.SiteSlot = slot;
            result.Messages.Add(result.NewSlotMessage);
            return true;
        }

        /// <summary>
        /// The scene ends. No file of the shared folder stays open: the next scene may be a flight, and the
        /// player may pull the drive out.
        /// </summary>
        internal void Stop()
        {
            if (inputs == null || stopped)
                return;
            bool writes = RaceFreeze.WritesAllowed(out _);
            if (noteSync && writes)
                NoteSync();
            LetGo();
            stopped = true;
            indexFailed = false;
            if (!writes)
                return;
            SaveFiles();
            inputs.Memory.Rivals.WriteWitness();
        }

        /// <summary>
        /// The scene ends for the main menu. A player who merges a flight and quits would share nothing until
        /// they play again, so after a flight as much goes out as there is time for. The standing is
        /// copied last, so what is cut off is no half share.
        /// </summary>
        internal void Leave(double maxMs = LeaveMs)
        {
            if (inputs != null && !stopped && inputs.InFlight)
            {
                Stopwatch clock = Stopwatch.StartNew();
                LetGo();
                inputs.InFlight = false;
                inputs.Leaving = true;
                if (RaceFreeze.WritesAllowed(out _))
                    Guarded(Poll);
                while (HasWork && clock.Elapsed.TotalMilliseconds < maxMs)
                    Step();
                ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "left the flight: tookMs={0:F0} finished={1}",
                    clock.Elapsed.TotalMilliseconds, !HasWork));
            }
            Stop();
        }

        private void LetGo()
        {
            preparing = false;
            derivedToken = null;
            derive = null;
            last = null;
            // Before the transport: its import would wait for answers that nobody gives.
            inputs.Memory.Rivals.Pause();
            ports.Transport?.Stop();
        }

        /// <summary>The whole model is behind these calls. A fault in it costs a share, not the scene.</summary>
        private void Guarded(Action work)
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                LetGo();
                // There is no poll in a flight that would try it again.
                if (inputs.InFlight)
                    sharedToken = null;
                // The next look comes in a second, and may well fail again.
                if (inputs.Memory.Warned.Add("failed " + ex.Message))
                    ParsekLog.Error(Tag, "failed: " + ex);
            }
        }

        private void Run()
        {
            numbersWait = false;
            sharedToken = ports.Own.ChangeToken();
            inputs.Memory.SharedLoops = ports.Own.LoopsToken(inputs.Mirror.Latest?.Loops) ?? inputs.Memory.SharedLoops;
            sharedPending = ports.Own.HasPendingFlight();
            if (inputs.Memory.FilesReason != null)
            {
                ReadFiles();
                inputs.Mirror.History.Add(inputs.Memory.Files.History);
            }
            sharedUnsaved = ports.Own.HasUnsavedFlight();
            SyncResult result = last = RaceSync.Run(ports, inputs);
            if (result.Outcome == SyncOutcome.Asking)
                return;
            frozen = !RaceFreeze.WritesAllowed(out _);
            KeepBoard(result);
            Post(result);
            // Not before the files are tried: one that fails at every poll would be news twice each time.
            if (result.Outcome != SyncOutcome.Deriving)
            {
                if (result.PublicState != null)
                    LogPublicState(result.PublicState);
                Say("carried", result.Carried);
                Say("outcome", result.Outcome == SyncOutcome.NotShared ? "not shared: reason=" + result.Reason
                    : result.Outcome == SyncOutcome.Unchanged ? "nothing new: digest=" + result.Digest : null);
            }
            // Not of a standing that was held or could not be written: with an empty mirror the next game
            // would take it for shared.
            if ((result.Outcome == SyncOutcome.Unchanged || result.Outcome == SyncOutcome.Exported)
                && inputs.LastStandingDigest != result.Digest && NoteLocal(RaceManifestCodec.KeyLastStandingDigest, result.Digest))
                inputs.LastStandingDigest = result.Digest;
            LogShare();
            if (result.Outcome != SyncOutcome.Deriving)
            {
                derivedToken = null;
                Say("import", result.ImportHold != null ? "import held: reason=" + result.ImportHold : said.ContainsKey("import") ? "import free" : null);
                Prune();
                return;
            }
            if (derivedToken == sharedToken)
            {
                // Each file is there or has failed, and a failed one holds its mission back. So a save wrote a
                // recording anew while its files were made.
                derivedToken = null;
                // There is no poll in a flight that would try it again.
                if (inputs.InFlight)
                    sharedToken = null;
                // The next look comes in a second.
                if (inputs.Memory.Warned.Add("missing files"))
                    ParsekLog.Warn(Tag, "not shared: files are missing after deriving them");
                return;
            }
            derivedToken = sharedToken;
            derive = ports.Own.Derive(result.PublicState, Keep);
        }

        /// <summary>Deletes what is of no use any more, when nothing else is left to do in this tick.</summary>
        private void Prune()
        {
            List<string> names = RaceSync.FindUnkept(ports, inputs, last);
            if (names.Count == 0)
                return;
            SaveFiles();
            if (inputs.Memory.UnsavedFiles == 0)
                RaceSync.Prune(ports, inputs, names);
        }

        /// <summary>
        /// The one place where a race speaks on the screen. The note of what was said comes after it: a game that
        /// ends between the two says it twice, which is better than never. One that comes while a scene loads waits for
        /// the scene, and is dropped in the main menu: the next game can be another one.
        /// </summary>
        internal void Post(SyncResult result)
        {
            foreach (RaceMessage message in result.Messages)
            {
                if (message.IsResult && TakesResult != null && TakesResult())
                    ParsekLog.Info(Tag, "Message left to the dialog: " + message.ForLog());
                else
                    PostOne(message);
            }
            result.Messages.Clear();
            if (result.Told == null)
                return;
            if (result.Final != null)
                inputs.Memory.EndNotices.NoteResult(CurrentEnd);
            bool isNew = result.Told != (inputs.Memory.Told ?? inputs.Told);
            inputs.Memory.Told = result.Told;
            if (isNew)
            {
                NoteLocal(RaceManifestCodec.NodeTold, node =>
                {
                    node.RemoveNodes(RaceManifestCodec.NodeTold);
                    node.AddNode(result.Told.Write());
                });
            }
        }

        private static void PostOne(RaceMessage message)
        {
            SettledSceneNotices.Post(message.ForScreen(), MessageSeconds, scene => scene != GameScenes.MAINMENU,
                () => ParsekLog.Info(Tag, "Message posted: " + message.ForLog()));
        }

        private void Say(string kind, string line)
        {
            if (IsNews(kind, line))
                ParsekLog.Info(Tag, line);
        }

        /// <summary>Whether a line of this kind says something else than the last one; null says nothing.</summary>
        private bool IsNews(string kind, string line)
        {
            string before;
            said.TryGetValue(kind, out before);
            if (before == line)
                return false;
            said[kind] = line;
            return line != null;
        }

        /// <summary>One line per change, over all scenes of a visit: a folder that is away stays away for long.</summary>
        private void LogShare()
        {
            // While it derives it is not known yet how many standings wait.
            if (last.Outcome == SyncOutcome.Asking || last.Outcome == SyncOutcome.Deriving || last.Share == ShareState.NoFolder)
                return;
            string state = last.Share + (last.ShareReason != null ? " reason=" + last.ShareReason : "");
            if (state == inputs.Memory.LoggedShare)
                return;
            inputs.Memory.LoggedShare = state;
            state = "shared folder: state=" + state + " left=" + last.ShareLeft.ToString(CultureInfo.InvariantCulture);
            if (last.Share == ShareState.Offline)
                ParsekLog.Warn(Tag, state);
            else
                ParsekLog.Info(Tag, state);
        }

        private string Keep(PublicFile file)
        {
            string reason = RaceSync.KeepPayload(folder, inputs.Memory.Files, file);
            if (reason == null && ++inputs.Memory.UnsavedFiles >= FilesPerSave)
                SaveFiles();
            return reason;
        }

        private void ReadFiles()
        {
            SyncMemory memory = inputs.Memory;
            if (memory.FilesRead)
                return;
            byte[] bytes;
            string reason;
            bool read = folder.TryRead(RacePaths.OwnIndex, StandingCodec.MaxBytes, out bytes, out reason);
            // Another program holds it for a moment. What it says is not lost.
            memory.FilesReason = !read && reason.StartsWith(RaceReadReasons.IoPrefix, StringComparison.Ordinal) ? reason : null;
            if (memory.FilesReason != null)
            {
                if (memory.Warned.Add("index " + reason))
                    ParsekLog.Warn(Tag, "own index not opened, reason=" + reason);
                return;
            }
            memory.FilesRead = true;
            read = read && memory.Files.TryRead(bytes, out reason);
            if (!read && reason != RaceReadReasons.NotFound)
                ParsekLog.Info(Tag, "own index not used, reason=" + reason);
        }

        /// <summary>
        /// A failure is left alone until the scene ends: this is asked in every frame, and the index only
        /// saves work.
        /// </summary>
        private void SaveFiles()
        {
            SyncMemory memory = inputs.Memory;
            if (memory.UnsavedFiles == 0 || indexFailed || memory.FilesReason != null)
                return;
            memory.Files.NoteFlights(inputs.Mirror);
            byte[] bytes;
            string reason;
            if (memory.Files.TryWrite(out bytes, out reason) && folder.Replace(RacePaths.OwnIndex, bytes, out reason))
            {
                memory.UnsavedFiles = 0;
                return;
            }
            indexFailed = true;
            reason = "own index not written, reason=" + reason;
            if (memory.Warned.Add(reason))
                ParsekLog.Warn(Tag, reason);
        }

        /// <summary>
        /// Notes in <c>local.cfg</c> that the shared folder was looked at. Not when it is away, or is no
        /// folder of this race.
        /// </summary>
        private void NoteSync()
        {
            noteSync = false;
            SharedOwnFiles shared = inputs.Memory.Shared;
            if (shared != null && shared.Answered && shared.Stop != RaceReadReasons.Offline
                && shared.Stop != RaceSync.ReasonNoRace && shared.Stop != RaceSync.ReasonOtherRace)
                NoteLocal(RaceManifestCodec.KeyLastSyncRealTime, RaceTimestamp.Format(ports.Clock.UtcNow));
        }

        /// <summary>Notes one value in <c>local.cfg</c>. Whatever else the file holds stays.</summary>
        private bool NoteLocal(string key, string value)
        {
            return NoteLocal(key, node => node.SetValue(key, value, true));
        }

        private bool NoteLocal(string what, Action<ConfigNode> change)
        {
            byte[] bytes;
            string reason;
            ConfigNode node;
            if (folder.TryRead(RaceManifestCodec.LocalFileName, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason)
                && RaceManifestCodec.TryReadLocal(node, out _, out reason))
            {
                change(node);
                if (RaceCfgText.TryFormat(node, out bytes, out reason))
                    folder.Replace(RaceManifestCodec.LocalFileName, bytes, out reason);
            }
            if (reason != null && inputs.Memory.Warned.Add(what + " " + reason))
                ParsekLog.Info(Tag, what + " not noted, reason=" + reason);
            return reason == null;
        }

        private void KeepBoard(SyncResult result)
        {
            inputs.Memory.Board = result.Board;
            LogStats(result.Stats);
            inputs.Memory.Stats = result.Stats;
            inputs.Memory.Final = result.Final;
            inputs.Memory.Finals = result.Finals;
            inputs.Memory.WaitsFor = result.WaitsFor;
            inputs.Memory.CanChoose = result.CanChoose;
            // A stage that this run started is for the others to know at once.
            if (inputs.Memory.Extension != null && !startSaid)
                RequestSyncNow();
            startSaid = inputs.Memory.Extension != null;
            LogBoard(result);
        }

        private void LogBoard(SyncResult result)
        {
            bool isNew = IsNews("board", Board == null ? "" : "held " + Board.StateText());
            if (Board == null && isNew)
                ParsekLog.Verbose(BoardTag, "No board: the race's file did not read or its ladder is not known");
            if (Board == null)
                return;
            string line = string.Format(CultureInfo.InvariantCulture, "Board computed: players={0} rows={1} held={2}",
                Board.Players.Count, Board.Rows.Length, Array.FindAll(Board.Rows, r => r.Holders.Count > 0).Length);
            if (inputs.Race.NoRetakes)
                line += string.Format(CultureInfo.InvariantCulture, " seenFirst={0} historyIncomplete={1}",
                    Board.CountOf(ClaimStatus.SeenFirst), Board.CountOf(ClaimStatus.HistoryIncomplete));
            if (isNew)
                ParsekLog.Info(BoardTag, line);
            else
                ParsekLog.Verbose(BoardTag, line);
            LogPartsAndSaveMarks(isNew);
            foreach (RaceFinal final in result.Finals)
            {
                line = "Final board: " + final.Describe() + " held " + final.Board.HoldersText();
                if (IsNews("final " + final.Stage.ToString(CultureInfo.InvariantCulture), line))
                    ParsekLog.Info(BoardTag, line);
            }
            if (result.Final == null && result.Stages.CurrentStage > 1)
            {
                line = "Stage running: stage=" + result.Stages.CurrentStage.ToString(CultureInfo.InvariantCulture)
                    + " ends=" + RaceTimestamp.Format(result.Stages.CurrentEnd.Value);
                if (IsNews("stage", line))
                    ParsekLog.Info(BoardTag, line);
            }
        }

        /// <summary>Once for each new set of standings: with the same ones it is the same board.</summary>
        private void LogStats(StatBoard stats)
        {
            if (stats == null || stats == inputs.Memory.Stats)
                return;
            string line = stats.Describe();
            if (IsNews("stats", line))
                ParsekLog.Info(StatsTag, line);
            else
                ParsekLog.Verbose(StatsTag, line);
            foreach (string passedOver in stats.PassedOver())
                ParsekLog.Verbose(StatsTag, passedOver);
        }

        private void LogPartsAndSaveMarks(bool isNew)
        {
            for (int player = 0; isNew && player < Board.Players.Count; player++)
            {
                int uncounted = Board.CountOf(ClaimStatus.UncountedParts, player), saveMarked = Board.CountOf(ClaimStatus.AfterSaveMark, player);
                if (Board.DebugDrops[player] > 0)
                    ParsekLog.Verbose(BoardTag, "Debug completions dropped: player=" + Board.Players[player].PlayerId
                        + " count=" + Board.DebugDrops[player].ToString(CultureInfo.InvariantCulture));
                if (uncounted + saveMarked > 0)
                    ParsekLog.Verbose(BoardTag, string.Format(CultureInfo.InvariantCulture,
                        "Parts and save marks: player={0} uncounted={1} saveMarked={2}", Board.Players[player].PlayerId, uncounted, saveMarked));
            }
        }

        private void LogPublicState(PublicState state)
        {
            string line = string.Format(CultureInfo.InvariantCulture,
                "public state: recordings={0} trees={1} frontierUT={2:R} heldTrees={3}",
                state.Recordings.Count, state.Trees.Count, state.FrontierUT, state.NotReadyTrees.Count);
            if (!IsNews("state", line))
                return;
            ParsekLog.Info(ExportTag, line);
            var held = new List<string>();
            foreach (PublicTreeNotReady tree in state.NotReadyTrees)
                held.Add(tree.TreeId + ":" + tree.Reason);
            if (held.Count > 0)
                ParsekLog.Verbose(ExportTag, "public state held trees: " + Listed(held));
        }

        private static void LogOwnMirror(OwnMirrorState mirror)
        {
            if (mirror.ListReason != null)
            {
                ParsekLog.Warn(Tag, "own mirror: not read, reason=" + mirror.ListReason);
                return;
            }
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info(Tag, string.Format(ic,
                "own mirror: standings={0} latest={1} chain={2} gaps={3} ignored={4} refused={5}",
                mirror.Standings.Count, mirror.Latest != null ? mirror.Latest.Seq : 0,
                mirror.ChainBrokenAt == 0 ? "ok" : "broken at=" + mirror.ChainBrokenAt.ToString(ic),
                mirror.Gaps, mirror.Ignored.Count, mirror.Refused.Count));
            if (mirror.Ignored.Count > 0)
                ParsekLog.Verbose(Tag, "own mirror ignored: " + Listed(mirror.Ignored));
            if (mirror.Refused.Count > 0)
                ParsekLog.Verbose(Tag, "own mirror refused: " + Listed(mirror.Refused));
        }

        private static string Listed(List<string> names)
        {
            return string.Join(", ", names.GetRange(0, Math.Min(MaxListed, names.Count)))
                + (names.Count > MaxListed ? ", ..." : "");
        }
    }
}
