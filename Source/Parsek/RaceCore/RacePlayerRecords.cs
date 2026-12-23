using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One player as the board sees them, this PC's own included.</summary>
    internal sealed class RacePlayerRecord
    {
        internal string PlayerId;
        internal string DisplayName;
        /// <summary>The place of the player's look in <see cref="RaceLookTable"/>; -1 when nothing says it.</summary>
        internal int Look;
        /// <summary>The player's space center in the race's <see cref="SiteTable"/>; -1 when nothing says it.</summary>
        internal int SiteSlot;
        /// <summary>The standing the board reads; null for a player who has shared none that can be used.</summary>
        internal Standing Applied;
        /// <summary>
        /// False when a newer Parsek wrote <see cref="Applied"/>. Its milestones were read, and count as
        /// they are stated; what else it says of a flight may mean something this build does not know.
        /// </summary>
        internal bool CheckedHere;
    }

    internal static class RacePlayerRecords
    {
        /// <summary>
        /// In the order of the player ids, which is the same on every PC of the race.
        /// </summary>
        /// <param name="rivals">Of the players with a seat, this PC's own not among them.</param>
        /// <param name="ownLook">This player's name, look and site as they are now.</param>
        /// <param name="own">This player's newest standing; null before the first share.</param>
        internal static List<RacePlayerRecord> Build(IEnumerable<RivalStandingVerdict> rivals, string ownPlayerId,
            StandingLook ownLook, Standing own)
        {
            var players = new List<RacePlayerRecord> { Of(ownPlayerId, ownLook, own) };
            foreach (RivalStandingVerdict rival in rivals)
                players.Add(Of(rival.PlayerId, rival.Shared?.Look ?? AtJoin(rival.Manifest), rival.Shared));
            players.Sort((a, b) => string.CompareOrdinal(a.PlayerId, b.PlayerId));
            return players;
        }

        private static StandingLook AtJoin(PlayerManifest record)
        {
            return record != null
                ? new StandingLook { DisplayName = record.DisplayName, Look = record.Look, SiteSlot = record.SiteSlot }
                : new StandingLook { Look = -1, SiteSlot = -1 };
        }

        private static RacePlayerRecord Of(string playerId, StandingLook look, Standing applied)
        {
            return new RacePlayerRecord
            {
                PlayerId = playerId,
                DisplayName = look.DisplayName ?? "",
                Look = look.Look,
                SiteSlot = look.SiteSlot,
                Applied = applied,
                CheckedHere = applied != null && applied.FormatClass != RaceFormatClass.Newer,
            };
        }
    }
}
