using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// The race of the loaded save, for one scene (design 15.7): the race mark, this PC's settings
    /// and the local copy of the race file. The race scenario opens and attaches it when the race
    /// is active and detaches it as the scene ends; a single-player save never has one.
    ///
    /// <para>Opening reads small files of the LOCAL race directory; all it changes there is to put
    /// back a <c>local.cfg</c> that a cut-off save left aside. Whatever is
    /// wrong with a file, the session opens without it and says why once: with no
    /// <c>local.cfg</c> there is no shared folder until the player names it again, and the name and
    /// look come from this player's own join record.</para>
    /// </summary>
    internal sealed class RaceSession
    {
        internal const string Tag = "Race";

        /// <summary>This player's own copy of the join record.</summary>
        internal const string OwnPlayerPath = RacePaths.OwnPlayer;

        internal const string ReasonOtherRace = "other-race";
        internal const string ReasonOtherPlayer = "other-player";
        internal const string ReasonOtherDifficulty = "other-difficulty";

        /// <summary>The attached session, or null. Written by <see cref="Attach"/> and <see cref="Detach"/> only.</summary>
        internal static RaceSession Current { get; private set; }

        internal readonly RaceLink Link;
        internal readonly RaceRuntime Runtime;
        internal readonly RaceSyncDriver Sync;

        /// <summary>Null when <c>local.cfg</c> did not read.</summary>
        internal RaceLocal Local { get; private set; }

        /// <summary>The local copy of <c>race.cfg</c>; null when it did not read or is another race's.</summary>
        internal readonly RaceManifest Manifest;

        /// <summary>Null when neither <c>local.cfg</c> nor the join record says it.</summary>
        internal string DisplayName { get; private set; }

        /// <summary>-1 when neither <c>local.cfg</c> nor the join record says it.</summary>
        internal int Look { get; private set; } = -1;
        /// <summary>The suit of his kerbals; below 0 while no file names a look.</summary>
        internal int Suit { get; private set; } = -1;

        /// <summary>The shared folder is named and its location is safe to use; it may still not be there.</summary>
        internal bool HasFolder { get; private set; }

        /// <summary>
        /// What the last look at the shared folder in this scene found: null before any,
        /// <see cref="RaceStatus.FolderOk"/>, or the reason it cannot be used.
        /// </summary>
        internal string FolderSeen { get; private set; }

        /// <summary>What the loaded save's <see cref="RaceSharedMark"/> says; set by the race scenario as it loads.</summary>
        internal int SharedThrough;

        /// <summary>The same of its <see cref="RaceFactsNode"/>.</summary>
        internal bool TestToolingInSave;
        internal IReadOnlyList<StandingMark> SaveMarksInSave = new StandingMark[0];
        /// <summary>The milestones a debug button completed, as the loaded save holds them.</summary>
        internal IReadOnlyList<StandingDebugCompletion> DebugCompletionsInSave = new StandingDebugCompletion[0];
        internal IReadOnlyList<FlybyFact> FlybysInSave = new FlybyFact[0];

        /// <summary>
        /// How this install's tech tree and parts differ from the race's: what the player accepted to
        /// play with, since no other game with a difference starts. Asked of the install in every process,
        /// so no save holds it.
        /// </summary>
        internal RaceContentDiff ContentDiff => ContentProbe.DiffFor(Link, EntryPurchaseBypassed());

        // A race's settings are its creator's, but the save's own are what this game goes by.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EntryPurchaseBypassed()
        {
            return HighLogic.CurrentGame.Parameters.Difficulty.BypassEntryPurchaseAfterResearch;
        }

        /// <summary>Set once, by <see cref="Open"/>.</summary>
        internal RaceLooks Looks { get; private set; }

        private readonly UncountedPartsWarning partsWarning;
        private readonly IRaceFolder folder;

        /// <summary>The way to the shared folder; null when there is none to go to. Touches no file.</summary>
        internal IRaceTransport OpenTransport()
        {
            RaceFolder local = folder as RaceFolder;
            return HasFolder && local != null ? RaceMainThreadTransport.Open(Local.SharedFolderPath, local) : null;
        }

        private bool isSharing;
        private string sharesIn;

        /// <summary>
        /// A folder was named, or another one, since this scene's exchange began. That one stays with the folder it
        /// began with, so the new one waits for the next scene.
        /// </summary>
        internal bool FolderWaitsForNextScene => isSharing && HasFolder && Local.SharedFolderPath != sharesIn;

        /// <summary>
        /// Starts this session's exchange; <see cref="RaceSyncDriver.OnSessionStart"/> says when.
        /// </summary>
        /// <param name="transport">Null: nothing leaves this PC.</param>
        /// <param name="memory">Of this save and player.</param>
        /// <param name="knownBodies"><see cref="SyncInputs.KnownBodies"/>.</param>
        /// <param name="game"><see cref="SyncInputs.Game"/>.</param>
        /// <param name="inFlight">The scene is a flight.</param>
        /// <param name="loadedSave"><see cref="SyncInputs.LoadedSave"/>.</param>
        /// <param name="saveFolder">The loaded save's folder name.</param>
        /// <param name="payload"><see cref="SyncPorts.Payload"/>.</param>
        internal void StartSync(IPublicStateSource source, IRaceTransport transport, SyncMemory memory, ICollection<string> knownBodies,
            StandingGame game, bool inFlight, bool loadedSave, string saveFolder, IPayloadPathNodes payload = null)
        {
            string newSaveFolder = RaceSaveCopy.Check(folder, Link, Local, saveFolder, memory, RaceSaveScan.Read);
            isSharing = true;
            sharesIn = transport != null ? Local.SharedFolderPath : null;
            Sync.OnSessionStart(source, new RaceClock(), transport, new SyncInputs
            {
                PlayerId = Link.PlayerId,
                RaceId = Link.RaceId,
                InFlight = inFlight,
                SharedThrough = SharedThrough,
                LoadedSave = loadedSave,
                SaveFolder = saveFolder,
                NewSaveFolder = newSaveFolder,
                RaceFormat = Manifest != null ? Manifest.RaceFormat : 0,
                Race = Manifest,
                KnownBodies = knownBodies,
                Look = new StandingLook { DisplayName = DisplayName ?? "", Look = Look, Suit = Suit, SiteSlot = Link.SiteSlot },
                Game = game,
                LastStandingDigest = Local != null ? Local.LastStandingDigest : RaceSync.DigestNotKnown,
                Told = RaceTold.Read(Local?.Told),
                EndNotices = new RaceEndNotices { SoonOf = Local?.EndSoonTold, PassedOf = Local?.EndPassedTold, AskedOf = Local?.EndAsked },
                FirstImportDone = Local?.FirstImportDone,
                Memory = memory,
            }, payload);
        }

        private RaceSession(RaceLink link, IRaceFolder folder)
        {
            Link = link;
            this.folder = folder;
            Runtime = new RaceRuntime(this, folder);
            Sync = new RaceSyncDriver(folder);
            partsWarning = new UncountedPartsWarning(link, () => ContentDiff);

            RaceLocal local = null;
            RaceManifest manifest = null;
            PlayerManifest own;
            ConfigNode node;
            string reason;
            folder.RepairReplace(RaceManifestCodec.LocalFileName);
            if (TryReadNode(folder, RaceManifestCodec.LocalFileName, out node, out reason))
                RaceManifestCodec.TryReadLocal(node, out local, out reason);
            LogRefused(RaceManifestCodec.LocalFileName, reason);
            Local = local;

            if (TryReadNode(folder, RaceManifestCodec.RaceFileName, out node, out reason)
                && RaceManifestCodec.TryReadRace(node, out manifest, out reason)
                && manifest.RaceId != link.RaceId)
            {
                manifest = null;
                reason = ReasonOtherRace;
            }
            LogRefused(RaceManifestCodec.RaceFileName, reason);
            Manifest = manifest;

            if (local != null)
            {
                DisplayName = local.DisplayName;
                Look = local.Look;
                Suit = local.Suit ?? local.Look;
                HasFolder = RacePathRules.CheckRoot(local.SharedFolderPath);
                if (!HasFolder && local.SharedFolderPath != null)
                    LogRefused(RaceManifestCodec.KeySharedFolderPath, RaceReadReasons.UnsafePath);
                if (DisplayName != null && Look >= 0)
                    return;
            }
            TryReadOwnRecord(folder, link, out own, out reason);
            LogRefused(OwnPlayerPath, reason);
            if (own != null)
            {
                DisplayName = DisplayName ?? own.DisplayName;
                Look = Look >= 0 ? Look : own.Look;
                Suit = local?.Suit ?? (local != null && local.Look >= 0 ? local.Look : own.Suit);
            }
        }

        internal static RaceSession Open(RaceLink link, IRaceFolder folder)
        {
            // A load in a running game does not go through the check that makes it known at the main menu.
            RaceGameTableFile.MakeKnown(link.ContentTableId, folder, RaceSharedFolder.Open);
            var session = new RaceSession(link, folder);
            session.Looks = new RaceLooks(session.Suit);
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Session: raceId={0} folder={1} name={2} look={3} suit={4}",
                link.RaceId, session.HasFolder ? "set" : "missing", session.DisplayName ?? "", session.Look, session.Suit));
            return session;
        }

        /// <summary>
        /// <c>local.cfg</c> was written again with <paramref name="local"/>. The race mark is fixed for the scene, and the
        /// player's own kerbals keep the old look until the next one (design 7.4).
        /// </summary>
        internal void UseLocal(RaceLocal local)
        {
            Local = local;
            DisplayName = local.DisplayName;
            Look = local.Look;
            Suit = local.Suit ?? local.Look;
            HasFolder = RacePathRules.CheckRoot(local.SharedFolderPath);
        }

        /// <param name="problem">Null: the folder holds this race.</param>
        internal void NoteFolder(string problem)
        {
            FolderSeen = problem ?? RaceStatus.FolderOk;
        }

        /// <summary>The save's own copy of this player's join record; false with a reason for anybody else's.</summary>
        internal static bool TryReadOwnRecord(IRaceFolder folder, RaceLink link, out PlayerManifest own, out string reason)
        {
            own = null;
            ConfigNode node;
            if (TryReadNode(folder, OwnPlayerPath, out node, out reason)
                && RaceManifestCodec.TryReadPlayer(node, out own, out reason)
                && (own.PlayerId != link.PlayerId || !RaceSlots.IsOfRace(own, link.RaceId)))
            {
                reason = own.PlayerId != link.PlayerId ? ReasonOtherPlayer : ReasonOtherRace;
                own = null;
            }
            return own != null;
        }

        /// <summary>Makes this the running session. Its scene's kerbals are in the roster by now.</summary>
        internal void Attach()
        {
            Current?.Looks.Stop();
            Current?.partsWarning.Stop();
            Current = this;
            Looks.Start();
            partsWarning.Start();
        }

        /// <summary>Drops this session if it is still the attached one; a later one stays.</summary>
        internal void Detach()
        {
            Looks.Stop();
            partsWarning.Stop();
            if (Current == this)
                Current = null;
        }

        /// <summary>
        /// The race mark as it counts now: <paramref name="raceNode"/> itself, or a copy with the space center
        /// the player moved to before the first launch (<see cref="RaceManifestCodec.NodeMoved"/>). The one
        /// place that changes a mark. Every reader of a game's mark asks here, so a save from before the move
        /// opens at the new site too. Null for null, which touches no file.
        /// </summary>
        internal static ConfigNode MarkNow(ConfigNode raceNode, IRaceFolder folder)
        {
            RaceLink link;
            if (raceNode == null || !RaceLinkCodec.TryRead(raceNode, out link, out _))
                return raceNode;
            folder.RepairReplace(RaceManifestCodec.LocalFileName);
            ConfigNode node;
            RaceLocal local;
            if (!TryReadNode(folder, RaceManifestCodec.LocalFileName, out node, out _)
                || !RaceManifestCodec.TryReadLocal(node, out local, out _))
                return raceNode;
            int slot = RaceManifestCodec.ReadMovedSlot(local.Moved, link.PlayerId);
            if (slot < 0 && local.Moved != null)
                ParsekLog.Info(Tag, "Mark: " + RaceManifestCodec.NodeMoved + " not used, player=" + link.PlayerId);
            if (slot < 0 || slot == link.SiteSlot)
                return raceNode;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture, "Mark: moved before the first launch, slot={0} was={1}",
                slot, link.SiteSlot));
            return RaceLinkCodec.WithSlot(raceNode, slot);
        }

        internal static bool TryReadNode(IRaceFolder folder, string relativePath, out ConfigNode node, out string reason)
        {
            node = null;
            byte[] bytes;
            return folder.TryRead(relativePath, RaceCfgText.MaxBytes, out bytes, out reason)
                && RaceCfgText.TryParse(bytes, out node, out reason);
        }

        private static void LogRefused(string what, string reason)
        {
            if (reason != null)
                ParsekLog.Info(Tag, "Session: " + what + " not used, reason=" + reason);
        }

        /// <summary>
        /// The difficulty settings the race was created with, from the local copy of <c>race.cfg</c>. Null
        /// with a reason when it does not read or is not what the race mark stands for: an edited copy must
        /// not unlock a setting. Needs no open session, so it answers while Parsek is inert too.
        /// </summary>
        internal static ConfigNode ReadDifficulty(RaceLink link, IRaceFolder folder, out string reason)
        {
            ConfigNode node;
            RaceManifest race;
            if (!TryReadNode(folder, RaceManifestCodec.RaceFileName, out node, out reason)
                || !RaceManifestCodec.TryReadRace(node, out race, out reason))
                return null;
            reason = race.RaceId != link.RaceId ? ReasonOtherRace
                : RaceDifficulty.Digest(race.Difficulty) != link.DifficultyDigest ? ReasonOtherDifficulty : null;
            return reason == null ? race.Difficulty : null;
        }
    }
}
