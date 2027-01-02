using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>What the race's shared folder holds, seen from one session.</summary>
    internal sealed class RaceStatus
    {
        internal const string FolderMissing = "missing";
        internal const string FolderOk = "ok";
        /// <summary>Followed by why its <c>race.cfg</c> does not read.</summary>
        internal const string FolderNoRacePrefix = "no-race:";

        /// <summary>
        /// <see cref="FolderMissing"/> (no usable location), <see cref="FolderOk"/>,
        /// <see cref="RaceSession.ReasonOtherRace"/>, or <see cref="FolderNoRacePrefix"/> and a reason.
        /// </summary>
        internal string FolderName = FolderMissing;

        /// <summary>Why <c>players/</c> could not be listed; null when it could or was not asked for.</summary>
        internal string PlayersReason;

        /// <summary>The race's players in order, at most four. The session's own has the name and look of its <c>local.cfg</c>.</summary>
        internal List<PlayerManifest> Seats = new List<PlayerManifest>();

        internal List<PlayerManifest> Ignored = new List<PlayerManifest>();

        /// <summary><see cref="RacePlayerFolders.Refused"/>.</summary>
        internal List<string> Refused = new List<string>();

        /// <summary><see cref="RacePlayerFolders.OtherRace"/>.</summary>
        internal List<string> OtherRace = new List<string>();

        /// <summary><see cref="RacePlayerFolders.StillArriving"/>.</summary>
        internal bool StillArriving;

        internal int FreeSlot = -1;
        internal List<int> FreeLooks = new List<int>();

        /// <summary>Null when this player is not one of <see cref="Seats"/>.</summary>
        internal RaceClash Clash;

        internal bool NameTaken;
    }

    /// <summary>
    /// The race as the rest of Parsek sees it: the facade over the attached <see cref="RaceSession"/>.
    /// Null outside a running race.
    /// </summary>
    internal sealed class RaceRuntime
    {
        internal static RaceRuntime Current => RaceSession.Current?.Runtime;

        internal readonly RaceSession Session;

        private readonly IRaceFolder folder;
        private HashSet<string> hiddenRivals;
        /// <summary>What <see cref="hiddenRivals"/> was read from; a change of the player's choice brings a new one.</summary>
        private ConfigNode hiddenOf;
        private HashSet<string> offMap;

        /// <param name="folder">The save's race directory, the one the session was opened with.</param>
        internal RaceRuntime(RaceSession session, IRaceFolder folder)
        {
            Session = session;
            this.folder = folder;
        }

        /// <summary>
        /// The rivals' flights this scene can draw; null before <see cref="SceneReady"/> and after
        /// <see cref="SceneExit"/>. A store never changes, so whoever draws from it keeps the one it took.
        /// </summary>
        internal RivalStore Rivals { get; private set; }

        /// <summary>
        /// The rivals a scene began with, the hidden ones too, in the order of their space centers; the ones of whom
        /// nothing has arrived are not among them. At most one for each other seat of a game.
        /// </summary>
        internal IReadOnlyList<RivalSeat> Seats { get; private set; } = new RivalSeat[0];

        /// <summary>
        /// A scene that draws rivals begins: builds <see cref="Rivals"/> from what this PC keeps of them.
        /// It reads local files only, never the shared folder, and writes nothing, so a Mission Rewatch
        /// shows the rivals as they were known when it began. A rival the player hides is left out, so he
        /// costs nothing; one shown again during the scene is back in the next.
        /// </summary>
        /// <param name="bodies">The install's bodies (<see cref="CoastBridgePlayback.LiveBodies"/>).</param>
        internal void SceneReady(GameScenes scene, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies)
        {
            List<RivalStandingVerdict> rivals = RivalCache.ReadVerdicts(folder);
            Seats = rivals.Where(r => r.Shared != null)
                .Select(r => new RivalSeat { PlayerId = r.PlayerId, Name = r.Shared.Look.DisplayName, Look = r.Shared.Look.Look, SiteSlot = r.Shared.Look.SiteSlot })
                .OrderBy(r => r.SiteSlot).ThenBy(r => r.PlayerId, StringComparer.Ordinal).Take(RaceSlots.SeatCount - 1).ToList();
            int hidden = rivals.RemoveAll(r => !IsRivalShown(r.PlayerId));
            GameCalendar calendar;
            RaceCalendar.TryRead(Session.Link.Calendar, out calendar);
            Rivals = RivalStore.Build(rivals, folder, bodies, calendar);
            ParsekLog.Info(RivalFlightLoader.StoreLogTag, string.Format(CultureInfo.InvariantCulture,
                "scene ready scene={0} flights={1} hiddenRivals={2}", scene, Rivals.Flights.Count, hidden));
        }

        /// <summary>What this PC keeps of every rival, read from the disk now: for the automation seam.</summary>
        internal List<RivalStandingVerdict> ReadRivals()
        {
            return RivalCache.ReadVerdicts(folder);
        }

        /// <summary>
        /// When the shared folder was last asked, as <c>local.cfg</c> has it now and not as the session was
        /// opened with it; null when it never was or the file does not read. For the automation seam.
        /// </summary>
        internal string ReadLastSync()
        {
            ConfigNode node;
            RaceLocal local;
            return RaceSession.TryReadNode(folder, RaceManifestCodec.LocalFileName, out node, out _)
                && RaceManifestCodec.TryReadLocal(node, out local, out _) ? local.LastSyncRealTime : null;
        }

        /// <summary>This player's newest standing on this PC, read from the disk now; null with none. For the automation seam.</summary>
        internal Standing ReadOwnStanding()
        {
            return OwnMirror.Scan(folder, Session.Link.PlayerId).Latest;
        }

        /// <summary>
        /// The parts of a rival's ships that this install lacks, each once, as far as it is known
        /// (<see cref="SyncMemory.MissingParts"/>). The list grows as flights are opened.
        /// </summary>
        internal IReadOnlyList<string> MissingPartsOf(string playerId)
        {
            Dictionary<string, SortedSet<string>> known = Session.Sync.MissingParts;
            if (known == null)
                return new string[0];
            SortedSet<string> found;
            if (!known.TryGetValue(playerId, out found))
                known[playerId] = found = new SortedSet<string>(StringComparer.Ordinal);
            if (Rivals != null)
            {
                foreach (RivalFlight flight in Rivals.Flights)
                {
                    if (flight.MissingParts.Count > 0 && flight.Header.PlayerId == playerId)
                        found.UnionWith(flight.MissingParts);
                }
            }
            return new List<string>(found);
        }

        // The parts of an install do not change while the game runs, nor what counts in a race.
        private IReadOnlyList<string> uncountedInstalled;

        /// <summary>
        /// The titles of the installed parts that keep a flight from scoring, in the order of the title: those outside
        /// the race's part sets and those with changed values. Empty in a race without a content table.
        /// </summary>
        internal IReadOnlyList<string> UncountedInstalledParts
        {
            get { return uncountedInstalled ?? (uncountedInstalled = UncountedOf(Session.Link.ContentTableId, Session.Link.PartSets, InstalledParts, () => Session.ContentDiff)); }
        }

        internal static IReadOnlyList<string> UncountedOf(string tableId, ICollection<string> partSets,
            Func<List<FlownPart>> installed, Func<RaceContentDiff> diff)
        {
            RaceContentTable table;
            if (tableId == null || !RaceContentTables.TryGet(tableId, out table))
                return new string[0];
            List<FlownPart> uncounted, changed;
            UncountedParts.Classify(installed(), table, partSets, diff().Changed, out uncounted, out changed);
            var titles = uncounted.Concat(changed).Select(p => RaceText.CleanTitle(p.Title)).ToList();
            titles.Sort(StringComparer.Ordinal);
            return titles;
        }

        /// <summary>
        /// What the player can build with. Stock has kerbals, flags, asteroids and retired parts in the same list
        /// under the category <c>none</c>, for which the editor has no tab (decompiled KSP 1.12.5,
        /// <c>PartCategorizer</c>), and it leaves out what is under no tech node (<c>EditorLogic</c>).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<FlownPart> InstalledParts()
        {
            var parts = new List<FlownPart>();
            foreach (AvailablePart part in PartLoader.LoadedPartsList)
            {
                if (part?.name == null || part.category == PartCategories.none || part.TechRequired == "Unresearcheable")
                    continue;
                parts.Add(new FlownPart
                {
                    Name = part.name, Title = string.IsNullOrEmpty(part.title) ? part.name : part.title,
                    IsClamp = part.partPrefab != null && part.partPrefab.FindModuleImplementing<LaunchClamp>() != null,
                });
            }
            return parts;
        }

        /// <summary>The scene that asked for the rivals ends.</summary>
        internal void SceneExit()
        {
            if (Rivals == null)
                return;
            ParsekLog.Verbose(RivalFlightLoader.StoreLogTag, string.Format(CultureInfo.InvariantCulture,
                "scene exit, dropped flights={0}", Rivals.Flights.Count));
            // Keeps what this store found.
            foreach (string playerId in Rivals.Looks.Keys)
                MissingPartsOf(playerId);
            Rivals = null;
        }

        /// <summary>False for a rival this player has hidden in <c>local.cfg</c>.</summary>
        internal bool IsRivalShown(string playerId)
        {
            ConfigNode show = Session.Local?.Show;
            if (hiddenRivals == null || hiddenOf != show)
                hiddenRivals = RaceManifestCodec.ReadHiddenRivals(hiddenOf = show);
            return !hiddenRivals.Contains(playerId);
        }

        /// <summary>The rivals whose filter button is off.</summary>
        internal ICollection<string> RivalsOffMap
            => offMap ?? (offMap = RaceManifestCodec.ReadRivalsOffMap(Session.Local?.Show));

        /// <summary>False for a rival whose ships the player has taken off the map and the Tracking Station.</summary>
        internal bool IsRivalOnMap(string playerId) => !RivalsOffMap.Contains(playerId);

        /// <summary>
        /// The player clicked a filter button. It holds at once; in a Mission Rewatch, when nothing is written,
        /// for this scene.
        /// </summary>
        internal void FilterMap(HashSet<string> off)
        {
            offMap = off;
            string reason;
            RacePlayerSettings.TryStoreOffMap(Session, Seats.Select(s => s.PlayerId), off, folder, out reason);
            ParsekLog.Info(RaceSession.Tag, "Rivals filtered: off=" + (off.Count == 0 ? "none" : string.Join(",", off.OrderBy(id => id, StringComparer.Ordinal)))
                + (reason != null ? " not kept, reason=" + reason : ""));
        }

        /// <summary>As the last run of the exchange worked it out, in this scene or an earlier one of this save.</summary>
        internal RaceBoard Board => Session.Sync.Board;

        /// <summary>The boards at the ends that have passed, worked out with <see cref="Board"/>; null before it.</summary>
        internal IReadOnlyList<RaceFinal> Finals => Session.Sync.Finals;

        /// <summary>What the Space Race window shows; null without a board.</summary>
        /// <param name="stage"><see cref="RaceBoardPresentation.Build"/>.</param>
        internal SpaceRaceView View(int? stage = null)
        {
            return Board == null || Session.Manifest == null ? null
                : RaceBoardPresentation.Build(Board, Session.Manifest, Session.Link.PlayerId, IsRivalShown, Finals, Session.Sync.CurrentEnd, stage, Session.Sync.Stats);
        }

        /// <summary>
        /// Reads the shared folder now, on the calling thread. For the automation seam only: a folder
        /// a sync program keeps online can hold the read for seconds (design 15.9).
        /// </summary>
        /// <param name="hasLaunched">
        /// This player has launched in the loaded save, so he does not move any more. No other PC knows
        /// it before he shares, so it changes nobody's seat.
        /// </param>
        internal RaceStatus ReadStatus(bool hasLaunched)
        {
            return ReadStatus(Session.HasFolder ? RaceSharedFolder.Open(Session.Local.SharedFolderPath) : null, hasLaunched);
        }

        internal RaceStatus ReadStatus(IRaceSharedFolder shared, bool hasLaunched = false)
        {
            var status = new RaceStatus();
            if (shared == null)
                return status;
            status.FolderName = ReadFolderState(shared);
            // Another race's players say nothing about this one's seats.
            if (status.FolderName == RaceSession.ReasonOtherRace)
                return status;

            RacePlayerFolders folders = RacePlayerFolders.Read(shared, Session.Link.RaceId);
            status.PlayersReason = folders.ListReason;
            status.Refused = folders.Refused;
            status.OtherRace = folders.OtherRace;
            status.StillArriving = folders.StillArriving;
            // The seats by what lies in the folder alone, as every PC reads it.
            status.Seats = RaceSlots.RacePlayers(folders.Players, out status.Ignored);
            int own = status.Seats.FindIndex(p => p.PlayerId == Session.Link.PlayerId);
            if (own >= 0)
                status.Seats[own] = OwnNow(status.Seats[own]);
            if (!folders.IsFull)
            {
                List<PlayerManifest> settled = RaceSlots.Settle(status.Seats);
                status.FreeSlot = RaceSlots.FirstFreeSlot(settled);
                status.FreeLooks = RaceSlots.FreeLooks(settled);
            }
            status.Clash = RaceSlots.ResolveClashes(status.Seats, Session.Link.PlayerId, hasLaunched);
            status.NameTaken = Session.DisplayName != null
                && RaceSlots.WhoHasName(status.Seats, Session.DisplayName, Session.Link.PlayerId) != null;
            return status;
        }

        /// <summary>
        /// This player's join record brought up to date: the site is the save's own (the race mark),
        /// the name and look are the ones chosen last.
        /// </summary>
        private PlayerManifest OwnNow(PlayerManifest record)
        {
            return record.AsNow(Session.DisplayName ?? record.DisplayName,
                Session.Look >= 0 ? Session.Look : record.Look,
                Session.Link.SiteSlot, record.HasShared, record.HasFlown);
        }

        /// <summary>What <see cref="RaceStatus.FolderName"/> says of a folder that has a usable location.</summary>
        internal string ReadFolderState(IRaceSharedFolder shared)
        {
            byte[] bytes;
            ConfigNode node;
            RaceManifest manifest = null;
            string reason;
            if (!shared.TryRead(RaceManifestCodec.RaceFileName, RaceCfgText.MaxBytes, out bytes, out reason)
                || !RaceCfgText.TryParse(bytes, out node, out reason)
                || !RaceManifestCodec.TryReadRace(node, out manifest, out reason))
                return RaceStatus.FolderNoRacePrefix + reason;
            return manifest.RaceId == Session.Link.RaceId ? RaceStatus.FolderOk : RaceSession.ReasonOtherRace;
        }
    }
}
