using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>What a joiner chose, as typed (design 7.2). The race's own choices come from its file.</summary>
    internal sealed class RaceJoinRequest
    {
        internal string SharedFolderPath;
        /// <summary>Not read when starting over: the seat's own name and look stay.</summary>
        internal string DisplayName;
        /// <summary>Null: the first free one.</summary>
        internal int? Look;
        /// <summary>Null: the suit of the color.</summary>
        internal int? Suit;
        /// <summary>The player to start over as; null for a new seat.</summary>
        internal string StartOverPlayerId;
        /// <summary>Join although a player's record is still arriving (<see cref="RaceSetupReasons.PlayersArriving"/>).</summary>
        internal bool JoinAnyway;
        /// <summary>Null: made from the two names. The automation seam names it in advance.</summary>
        internal string SaveName;
    }

    /// <summary>A race as its shared folder shows it to somebody about to join.</summary>
    internal sealed class RaceJoinView
    {
        internal readonly RaceManifest Race;
        /// <summary>The race file as it lies there: every player keeps the same bytes.</summary>
        internal readonly byte[] RaceFile;
        /// <summary>The game's own content table as it lies there; null when the race names a shipped one or none.</summary>
        internal readonly byte[] ContentFile;
        internal readonly RacePlayerFolders Folders;

        private RaceJoinView(RaceManifest race, byte[] raceFile, byte[] contentFile, RacePlayerFolders folders)
        {
            Race = race;
            RaceFile = raceFile;
            ContentFile = contentFile;
            Folders = folders;
        }

        /// <summary>When the game ends now: the players may have gone on from the end in its file.</summary>
        internal DateTime? EndRealTime => RaceStages.Of(Race.EndRealTime, Folders.Newest).CurrentEnd;

        /// <summary>The gameplay mods every player of the game has.</summary>
        internal ICollection<RaceGameMod> Mods => RaceModCheck.ModsOf(Race.ContentTableId);

        /// <summary>
        /// False with a <see cref="RaceSetupReasons"/> reason. The game's own content table is known from here on.
        /// </summary>
        internal static bool TryRead(IRaceSharedFolder shared, out RaceJoinView view, out string reason)
        {
            view = null;
            byte[] bytes;
            ConfigNode node;
            RaceManifest race = null;
            string why;
            if (!shared.TryRead(RaceManifestCodec.RaceFileName, RaceCfgText.MaxBytes, out bytes, out why)
                || !RaceCfgText.TryParse(bytes, out node, out why)
                || !RaceManifestCodec.TryReadRace(node, out race, out why))
            {
                reason = why == RaceReadReasons.NotFound ? RaceSetupReasons.FolderNoRace
                    : why == RaceLinkCodec.ReasonFormatNewer ? RaceSetupReasons.RaceFormatNewer
                    : RaceSetupReasons.With(RaceSetupReasons.RaceUnreadable, why);
                return false;
            }
            byte[] content = null;
            if (RaceGameTable.IsGameId(race.ContentTableId)
                && (!shared.TryRead(RaceGameTable.FileName, RaceGameTable.MaxBytes, out content, out why)
                    || !RaceContentTables.AddGame(race.ContentTableId, content, out why)))
            {
                reason = RaceSetupReasons.With(RaceSetupReasons.ContentTableMissing, why);
                return false;
            }
            RacePlayerFolders folders = RacePlayerFolders.Read(shared, race.RaceId);
            // No players/ yet is the creator's record still on its way, not an empty race.
            if (folders.ListReason != null && folders.ListReason != RaceReadReasons.NotFound)
            {
                reason = RaceSetupReasons.With(RaceSetupReasons.FolderUnreadable, folders.ListReason);
                return false;
            }
            view = new RaceJoinView(race, bytes, content, folders);
            reason = null;
            return true;
        }
    }

    /// <summary>
    /// A seat in a race about to be taken, checked and complete: a new one, or an existing player's
    /// with a fresh save. Building it touches no file.
    /// </summary>
    internal sealed class RaceJoinPlan : RaceSavePlan
    {
        /// <summary>An existing player's seat. His record is in the shared folder and stays as it is.</summary>
        internal readonly bool StartsOver;

        /// <summary>Somebody has already shared: the joiner sees dates to beat at once.</summary>
        internal readonly bool Late;

        /// <summary>Late in a race without retakes: only where nobody has been yet can one still be the first.</summary>
        internal bool OnlyUntouchedFirsts => Late && noRetakes;

        internal readonly RaceModDiff Mods;

        /// <summary>The counted part sets this install lacks; none where all parts count, and nobody says what the others have.</summary>
        internal readonly string[] MissingPartSets;

        /// <summary>The game's mods this install has in another version.</summary>
        internal readonly List<string> OtherModVersions;

        private readonly bool noRetakes;

        private RaceJoinPlan(RaceLink link, string saveName, string sharedFolderPath, int look, int suit, bool startsOver,
            RaceJoinView view, RaceInstall install)
            : base(link, saveName, sharedFolderPath, look, suit)
        {
            StartsOver = startsOver;
            Late = view.Folders.Players.Exists(p => p.HasShared && p.PlayerId != link.PlayerId);
            noRetakes = view.Race.NoRetakes;
            Mods = RaceModDiff.Compare(view.Race.ModList, install.ModList);
            OtherModVersions = RaceModCheck.OtherVersions(view.Mods, install.Mods);
            MissingPartSets = RacePartSets.Missing(link.PartSets, install.PartSets);
        }

        internal override string Action => StartsOver ? "StartOver" : "Join";

        internal override string LogTail =>
            " late=" + (Late ? "true" : "false") + " onlyUntouchedFirsts=" + (OnlyUntouchedFirsts ? "true" : "false")
            + " setsMissing=" + Names(MissingPartSets) + " modsMissing=" + Names(Mods.Missing)
            + " modsExtra=" + Names(Mods.Extra) + " modsChanged=" + Names(Mods.Changed)
            + " gameModsChanged=" + Names(OtherModVersions);

        /// <summary>The first twenty names and how many more there are; <c>none</c> for no name.</summary>
        internal static string Names(ICollection<string> names)
        {
            const int most = 20;
            if (names.Count == 0)
                return "none";
            return string.Join(",", names.Take(most))
                + (names.Count > most ? ",+" + (names.Count - most).ToString(CultureInfo.InvariantCulture) : "");
        }

        internal override KeyValuePair<string, byte[]>[] SharedFiles => StartsOver
            ? new KeyValuePair<string, byte[]>[0]
            : new[] { new KeyValuePair<string, byte[]>(SharedPlayerPath, PlayerFile) };

        /// <summary>
        /// By the rules every game uses, over the records that are there now, and nobody who was first or
        /// is flying from the site may have it: a joiner has nothing to lose yet, so he never starts as
        /// the second one at a site, also when no other is free. A folder a sync program fills shows a
        /// rival's record only later; the same rules then move the later of the two.
        /// </summary>
        internal override bool HasSeat(IRaceSharedFolder shared)
        {
            if (StartsOver)
                return true;
            List<PlayerManifest> ignored;
            List<PlayerManifest> seated = RaceSlots.RacePlayers(RacePlayerFolders.Read(shared, Link.RaceId).Players, out ignored);
            if (ignored.Exists(p => p.PlayerId == Link.PlayerId))
                return false;
            int own = seated.FindIndex(p => p.PlayerId == Link.PlayerId);
            return own < 0 || seated.FindIndex(p => p.SiteSlot == Link.SiteSlot && p.PlayerId != Link.PlayerId
                && (p.HasShared || seated.IndexOf(p) < own)) < 0;
        }

        /// <summary>
        /// False with a <see cref="RaceSetupReasons"/> reason. <paramref name="isSaveTaken"/> says whether
        /// a save folder's name is in use; only a start over asks, whose first save may still be there.
        /// </summary>
        internal static bool TryBuild(RaceJoinRequest request, RaceJoinView view, RaceInstall install,
            Func<string, bool> isSaveTaken, out RaceJoinPlan plan, out string reason)
        {
            plan = null;
            RaceManifest race = view.Race;
            string folder;
            string bad = CheckFolderPath(request.SharedFolderPath, out folder)
                ?? RaceInstallCheck.Check(race, install);
            if (bad != null)
                return Refuse(bad, out reason);

            bool startsOver = request.StartOverPlayerId != null;
            PlayerManifest player;
            if (!(startsOver
                    ? TryFindSeat(request.StartOverPlayerId, view.Folders, out player, out reason)
                    : TryTakeSeat(request, view, install.UtcNow, out player, out reason)))
                return false;

            int budget;
            if (!TryGetSaveNameBudget(install, request.SaveName, out budget))
                return Refuse(RaceSetupReasons.SavePathTooLong, out reason);
            string raceName = RaceText.CleanGameName(race.Name);
            string saveName = request.SaveName ?? (startsOver
                ? RaceNames.BuildFreshSaveName(raceName, player.DisplayName, budget, isSaveTaken)
                : RaceNames.BuildSaveName(raceName, player.DisplayName, budget));

            string[] partSets;
            RacePartSets.TryOrder(race.PartSets, out partSets);
            var built = new RaceJoinPlan(BuildLink(race, player, partSets), saveName, folder, player.Look, player.Suit, startsOver, view, install)
            {
                RaceFile = view.RaceFile,
                ContentFile = view.ContentFile,
            };
            var local = new RaceLocal
            {
                SharedFolderPath = folder,
                DisplayName = player.DisplayName,
                Look = player.Look,
                Suit = player.Suit,
                // This game shares nothing before it has read what the others shared (design 7.5).
                FirstImportDone = false,
            };
            if (!built.TryFormatLocal(local, out reason))
                return false;
            if (startsOver)
                built.PlayerFile = view.Folders.Files[player.PlayerId];
            else if (!built.TryFormatPlayer(player, out reason))
                return false;
            plan = built;
            return true;
        }

        private static bool TryTakeSeat(RaceJoinRequest request, RaceJoinView view, DateTime utcNow,
            out PlayerManifest player, out string reason)
        {
            RacePlayerFolders folders = view.Folders;
            player = null;
            string displayName;
            string bad = RaceNames.CheckPlayer(request.DisplayName, out displayName);
            if (bad != null)
                return Refuse(RaceSetupReasons.DisplayNamePrefix + bad, out reason);
            if (request.Look < 0 || request.Look >= RaceSlots.LookCount || request.Suit < 0 || request.Suit >= RaceSlots.LookCount)
                return Refuse(RaceSetupReasons.LookInvalid, out reason);
            // Before the seats: one who joined and never flew is offered his own seat back.
            PlayerManifest sameName = RaceSlots.WhoHasName(folders.Players, displayName, null);
            if (sameName != null)
                return Refuse(RaceSetupReasons.With(RaceSetupReasons.With(RaceSetupReasons.DisplayNameTaken, sameName.PlayerId),
                    sameName.HasShared ? null : RaceSetupReasons.NothingShared), out reason);
            if (folders.IsFull)
                return Refuse(RaceSetupReasons.RaceFull, out reason);
            if (folders.StillArriving && !request.JoinAnyway)
                return Refuse(RaceSetupReasons.With(RaceSetupReasons.PlayersArriving,
                    folders.Refused.Count > 0 ? folders.Refused[0] : null), out reason);

            // As they will be once the clashes among them are settled: whoever has to move goes to a
            // site this joiner must not take.
            List<PlayerManifest> seated = RaceSlots.Settle(folders.Players);
            int look = request.Look ?? RaceSlots.FirstFreeLook(seated);
            if (!RaceSlots.FreeLooks(seated).Contains(look))
                return Refuse(RaceSetupReasons.LookTaken, out reason);
            int slot = RaceSlots.FirstFreeSlot(seated);
            if (slot < 0)
                return Refuse(RaceSetupReasons.RaceFull, out reason);
            player = new PlayerManifest(RaceIds.NewPlayerId(), displayName, look, slot, utcNow, view.Race.RaceId, suit: request.Suit);
            reason = null;
            return true;
        }

        private static bool TryFindSeat(string playerId, RacePlayerFolders folders, out PlayerManifest player, out string reason)
        {
            player = folders.Players.Find(p => p.PlayerId == playerId);
            string refused = folders.Refused.Find(r => r.StartsWith(playerId + ":", StringComparison.Ordinal));
            if (player == null)
                return Refuse(refused != null
                    ? RaceSetupReasons.With(RaceSetupReasons.PlayerUnreadable, refused)
                    : RaceSetupReasons.PlayerUnknown, out reason);
            List<PlayerManifest> ignored;
            RaceSlots.RacePlayers(folders.Players, out ignored);
            if (ignored.Contains(player))
                return Refuse(RaceSetupReasons.RaceFull, out reason);
            reason = null;
            return true;
        }
    }
}
