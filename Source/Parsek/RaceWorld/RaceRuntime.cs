using System.Collections.Generic;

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
        internal string Folder = FolderMissing;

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

        internal RaceRuntime(RaceSession session)
        {
            Session = session;
        }

        /// <summary>As the last run of the exchange worked it out, in this scene or an earlier one of this save.</summary>
        internal RaceBoard Board => Session.Sync.Board;

        /// <summary>The local player sees this rival's flights: unless he said otherwise.</summary>
        internal bool IsRivalShown(string playerId)
        {
            return RaceShow.IsShown(Session.Local?.Show, playerId);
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
            status.Folder = ReadFolderState(shared);
            // Another race's players say nothing about this one's seats.
            if (status.Folder == RaceSession.ReasonOtherRace)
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
                Session.Link.SiteSlot, record.HasShared);
        }

        /// <summary>What <see cref="RaceStatus.Folder"/> says of a folder that has a usable location.</summary>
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
