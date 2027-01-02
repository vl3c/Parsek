using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>The PC's clock, which dates what is shared (design 6.5).</summary>
    internal interface IRaceClock
    {
        DateTime UtcNow { get; }
    }

    /// <summary>What <see cref="RaceSync"/> reaches the world through (design 15.3).</summary>
    internal sealed class SyncPorts
    {
        /// <summary>The save's own race directory.</summary>
        internal IRaceFolder Local;
        internal IRaceClock Clock;
        internal IPublicStateSource Own;
        /// <summary>To the shared folder; null while the player has named none that can be used.</summary>
        internal IRaceTransport Transport;
        /// <summary>For the check of the parts a rival's flights had; null in a race without a content table.</summary>
        internal IPayloadPathNodes Payload;
    }

    /// <summary>
    /// What the exchange of one save remembers for as long as the game stays in it, across its scenes.
    /// All of it can be found again without it: it saves work, and it dates a change by when it was
    /// first seen and not by when it could be shared.
    /// </summary>
    internal sealed class SyncMemory
    {
        internal readonly OwnMirrorIndex Files = new OwnMirrorIndex();
        /// <summary><see cref="Files"/> holds what <c>own/index.cfg</c> says.</summary>
        internal bool FilesRead;
        /// <summary>
        /// Why <c>own/index.cfg</c> could not be opened; null once it was, or when there is none. It is asked again at
        /// every run. Until then it is not written, or what the deleted standings said would be lost, and
        /// nothing new is shared: a date they had would seem to be new.
        /// </summary>
        internal string FilesReason;
        /// <summary>Files that <c>own/index.cfg</c> does not name yet.</summary>
        internal int UnsavedFiles;
        /// <summary>When each difference to the newest own standing was first seen, by the PC's clock.</summary>
        internal Dictionary<string, DateTime> FirstSeenUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        /// <summary>
        /// As the last run worked it out, in this scene or an earlier one. Null before the first run, and when the race's rules are not known.
        /// </summary>
        internal RaceBoard Board;
        /// <summary>Who holds which record, as the last run worked it out; null before the first run, and when the race's rules are not known.</summary>
        internal StatBoard Stats;
        /// <summary>The board at the last end, as the last run worked it out; null while a stage runs.</summary>
        internal RaceFinal Final;
        /// <summary>One for every end that has passed, the first one first (<see cref="RaceFinal.ComputeAll"/>); null before the first run.</summary>
        internal List<RaceFinal> Finals;
        /// <summary><see cref="SyncResult.WaitsFor"/> of the last run.</summary>
        internal List<string> WaitsFor;
        /// <summary><see cref="SyncResult.CanChoose"/> of the last run.</summary>
        internal bool CanChoose;
        /// <summary>The player chose in this visit of the save what comes after the end; until then the newest own standing says it.</summary>
        internal bool ChoiceMade;
        /// <summary>That choice: another stage; null for none.</summary>
        internal StageChoice Chosen;
        /// <summary>The extension this player made, until it is in a standing.</summary>
        internal StageRow Extension;
        /// <summary>The player chose to stop, in this visit of the save: the standings say so until it is left.</summary>
        internal bool Stopping;
        /// <summary>What the player was told in this visit of the save; null before the first time.</summary>
        internal RaceTold Told;
        /// <summary>What was said of the game's end; null before the first scene of this visit.</summary>
        internal RaceEndNotices EndNotices;
        /// <summary>What the shared folder holds of this player. Null: the next run asks it, which every tick but one after a commit does once.</summary>
        internal SharedOwnFiles Shared;
        /// <summary>
        /// The own mirror held everything that the shared folder has of this player, once in this visit of the save.
        /// </summary>
        internal bool HistoryIsHere;
        /// <summary>The highest own number here or known to the save before the first look of this visit. What comes late goes on from there; null before that look.</summary>
        internal int? HighestAtFirst;
        /// <summary>This game wrote a standing in this visit of the save, or gave one another number.</summary>
        internal bool HasWritten;
        /// <summary>The highest number of this player's standings that were in the shared folder, by the save (<see cref="RaceSharedMark"/>) and by this visit of it.</summary>
        internal int SharedThrough;
        /// <summary>The older own standings that were asked for, by number. A standing never changes.</summary>
        internal readonly Dictionary<int, Standing> OwnStandings = new Dictionary<int, Standing>();
        /// <summary>Which own files are kept, and the standings that this was worked out from.</summary>
        internal KeepRule Kept;
        internal string KeptOf;
        /// <summary>The missions that an own standing took back, by id, until the player is told.</summary>
        internal readonly HashSet<string> TakenBack = new HashSet<string>(StringComparer.Ordinal);
        /// <summary><see cref="IPublicStateSource.LoopsToken"/> of the last run in a scene that had one: a plan made again in the next scene is no news.</summary>
        internal string SharedLoops;
        /// <summary>What was warned of in this visit of the save, each once.</summary>
        internal readonly HashSet<string> Warned = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>The state of the copy to the shared folder as it was last logged.</summary>
        internal string LoggedShare;
        /// <summary>The files of missions that cannot be read whose bytes were found to be right.</summary>
        internal readonly HashSet<string> Verified = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>
        /// The <see cref="IPublicStateSource.ChangeToken"/> of the save as it was loaded, until the player does
        /// something in it. While it stands, a state whose flights were all shared before is a look at another
        /// save, not news (design 7.5). A scene change must not move it.
        /// </summary>
        internal ulong? LoadedContent;
        /// <summary>
        /// The save was loaded with a mission that is flown or waits for its merge, and it has not ended yet. When
        /// the player discards it the content is the same again, and yet he has done something.
        /// </summary>
        internal bool LoadedPending;
        /// <summary><see cref="IPublicStateSource.DiscardsByPlayer"/> as the save was loaded.</summary>
        internal int LoadedDiscards;
        internal readonly RivalImport Rivals = new RivalImport();
        /// <summary>The rivals' newest results were taken in from the shared folder, since the save was loaded and since the clock is unsure (<see cref="RaceSync.ReasonClockUnsure"/>).</summary>
        internal bool RivalsSeen;
        /// <summary>What was seen of the rivals while <see cref="RaceSync.ReasonClockUnsure"/> held the export, and the changes that were there then; null when nothing waited.</summary>
        internal Standing WaitedWith;
        internal HashSet<string> Waited;
        internal OwnHeal Heal = new OwnHeal();
        /// <summary>
        /// The folder name of the save that this one is a copy of, which is still there: then nothing is shared from here.
        /// Null when it is none. Asked once in a visit of the save.
        /// </summary>
        internal string CopyOf;
        internal bool CopyAsked;
        /// <summary>
        /// By rival, the parts of their ships that this install lacks: of the flights that were opened in this visit
        /// of the save, so that a scene that draws no rivals knows what the ones before it found.
        /// </summary>
        internal readonly Dictionary<string, SortedSet<string>> MissingParts = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
    }

    /// <summary>What one session of the exchange starts from.</summary>
    internal sealed class SyncInputs
    {
        internal string PlayerId;
        internal string RaceId;
        /// <summary><see cref="SyncMemory.SharedThrough"/> as the save has it.</summary>
        internal int SharedThrough;
        /// <summary>This scene came from loading a save, not from another scene of the game.</summary>
        internal bool LoadedSave;
        /// <summary>
        /// A mission is being flown: the shared folder is left alone, because an open file of it can hold the
        /// game up, and nothing of a rival is taken in.
        /// </summary>
        internal bool InFlight;
        /// <summary>The player goes to the main menu: this is the last run, and nothing of a rival is taken in.</summary>
        internal bool Leaving;
        /// <summary>The race's own format (its <c>race.cfg</c>), which it keeps for life; 0 when that file did not read.</summary>
        internal int RaceFormat;
        /// <summary>The race's own file, which has its rules; null when it did not read. Without it there is no board.</summary>
        internal RaceManifest Race;
        /// <summary>The names of the bodies of the running game; null when they could not be read.</summary>
        internal ICollection<string> KnownBodies;
        internal StandingLook Look;
        internal StandingGame Game;
        /// <summary>
        /// The digest of the last standing this PC wrote. Asked only when that one does not read, else it says for
        /// itself what was shared. Null: this player never shared (<see cref="RaceSync.DigestNotKnown"/>).
        /// </summary>
        internal string LastStandingDigest;
        /// <summary>What the player was told before this visit of the save; null when nothing ever was on this PC.</summary>
        internal RaceTold Told;
        /// <summary>What was said of the game's end before this visit of the save.</summary>
        internal RaceEndNotices EndNotices;
        /// <summary>The save's folder name.</summary>
        internal string SaveFolder;
        /// <summary>The same, when <c>local.cfg</c> has to be told as the scene begins; else null.</summary>
        internal string NewSaveFolder;
        /// <summary>False: this game joined and does not know yet what its rivals shared. Null for a race's creator.</summary>
        internal bool? FirstImportDone;
        /// <summary>The scan of the own mirror; <see cref="RaceSync.Run"/> keeps it true to what it writes.</summary>
        internal OwnMirrorState Mirror;
        internal SyncMemory Memory;
    }

    internal enum SyncOutcome
    {
        /// <summary>Nothing is shared now; <see cref="SyncResult.Reason"/> says why.</summary>
        NotShared,
        /// <summary>The shared folder was asked what it holds. Run again when the transport has answered.</summary>
        Asking,
        /// <summary>Some flights have no shared files yet. The caller derives them and runs again.</summary>
        Deriving,
        /// <summary>The newest own standing says it all.</summary>
        Unchanged,
        /// <summary>A standing was written.</summary>
        Exported,
    }

    /// <summary>Where this player's standings are on their way to the shared folder.</summary>
    internal enum ShareState
    {
        /// <summary>No shared folder is named.</summary>
        NoFolder,
        /// <summary>It is named and not there. Everything goes out when it is back.</summary>
        Offline,
        /// <summary>Something waits, and <see cref="SyncResult.ShareReason"/> says for what.</summary>
        Held,
        /// <summary><see cref="SyncResult.ShareLeft"/> standings are on their way.</summary>
        Sending,
        UpToDate,
    }

    /// <summary>What one run of the exchange did.</summary>
    internal sealed class SyncResult
    {
        internal SyncOutcome Outcome;
        internal string Reason;
        /// <summary>What this player shares now; null when nothing could be read.</summary>
        internal PublicState PublicState;
        /// <summary>Of the standing in effect; null unless the state is shared.</summary>
        internal string Digest;
        internal ShareState Share;
        internal string ShareReason;
        internal int ShareLeft;
        /// <summary>Which missions went in as they were last shared, and why; null with none.</summary>
        internal string Carried;
        /// <summary>
        /// Why nothing of a rival may be taken in now; null when it may. A flight this player flew before the
        /// rival's result could be seen must be out before it is (design 7.5).
        /// </summary>
        internal string ImportHold;
        /// <summary>
        /// One per rival with a seat, as this PC has them now, also while the shared folder is away. Their
        /// names are as the files have them: whoever shows one cleans it (<see cref="RaceText"/>).
        /// </summary>
        internal readonly List<RivalStandingVerdict> Verdicts = new List<RivalStandingVerdict>();
        /// <summary>Of the rivals' files: how many are here, and how many there are with those still to come ("receiving n of m").</summary>
        internal int FilesDone;
        internal int FilesTotal;
        /// <summary>
        /// A rival's newest share is not in effect because it is not all there, or a file of the one that is lacks here.
        /// What was refused, or written by a newer Parsek, is no part of it: nothing more comes of it.
        /// </summary>
        internal bool IsArriving;
        /// <summary>The player's missions with a flight that is in no share and will not be: its files are missing or cannot be used.</summary>
        internal int NeverOut;
        /// <summary>The look this player gets from the next load on, because an earlier joiner has the chosen one; -1 when it stays.</summary>
        internal int NewLook = -1;
        /// <summary>The space center this player moves to, as the later joiner at his own who has not launched; -1 when he stays.</summary>
        internal int NewSlot = -1;
        /// <summary>What he is told once the move is noted.</summary>
        internal string NewSlotMessage;
        /// <summary>Null when the race's file did not read or names a ladder of a newer build.</summary>
        internal RaceBoard Board;
        /// <summary>The Statistics and Records tabs over the same standings; null when the race's file did not read.</summary>
        internal StatBoard Stats;
        /// <summary>The board at the last end; null while a stage runs.</summary>
        internal RaceFinal Final;
        /// <summary><see cref="SyncMemory.Finals"/>; null with <see cref="Board"/>.</summary>
        internal List<RaceFinal> Finals;
        /// <summary>The ends as this run knew them; null with <see cref="Board"/>.</summary>
        internal RaceStages Stages;
        /// <summary><see cref="RaceFinal.WaitsFor"/> of <see cref="Final"/>; null while a stage runs.</summary>
        internal List<string> WaitsFor;
        /// <summary>The player can choose another stage: the last one is over, and what counts for the player in it is said.</summary>
        internal bool CanChoose;
        /// <summary>The race's screen messages, for one poster to say.</summary>
        internal readonly List<RaceMessage> Messages = new List<RaceMessage>();
        /// <summary>What the player knows once <see cref="Messages"/> are said; null when this run could not tell.</summary>
        internal RaceTold Told;
    }
}
