using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What <see cref="RaceSlots.ResolveClashes"/> says about one player.</summary>
    internal sealed class RaceClash
    {
        /// <summary>The first other race player with the same site; null when the site is this player's alone.</summary>
        internal string SameSiteAs;
        /// <summary>This player is the later joiner of the two at that site.</summary>
        internal bool LaterAtSite;
        /// <summary>The look this player has once every look clash is settled.</summary>
        internal int Look;
        /// <summary><see cref="Look"/> is not the one the player chose.</summary>
        internal bool LookChanged;
    }

    /// <summary>
    /// Seats, sites, looks and names (design 7.3, 7.4). A race always has four seats and nobody is
    /// ever taken out of one. Every PC runs these rules over the same player records and has to
    /// reach the same answer, so nothing here depends on the order the records arrive in.
    ///
    /// <para>The records are the players as they are NOW: a caller that has a player's newest
    /// standing puts its name, look and site in the record first, because <c>player.cfg</c> keeps
    /// only what was chosen at the join.</para>
    /// </summary>
    internal static class RaceSlots
    {
        internal const int SeatCount = RaceLinkCodec.MaxSiteSlot + 1;
        internal const int LookCount = 4;

        /// <summary>
        /// Whether a record in the race's folder is of this race. One that names another race has no
        /// seat here; one that names none is this race's.
        /// </summary>
        internal static bool IsOfRace(PlayerManifest player, string raceId)
        {
            return player.RaceId == null || player.RaceId == raceId;
        }

        /// <summary>By join time, ties by player id. The one order every seat rule uses.</summary>
        internal static List<PlayerManifest> OrderPlayers(IEnumerable<PlayerManifest> players)
        {
            var ordered = new List<PlayerManifest>(players);
            ordered.Sort((a, b) =>
            {
                int byTime = a.JoinedRealTime.CompareTo(b.JoinedRealTime);
                return byTime != 0 ? byTime : string.CompareOrdinal(a.PlayerId, b.PlayerId);
            });
            return ordered;
        }

        /// <summary>
        /// The race's players, the first four in order. Whoever comes after them joined a full race
        /// at the same moment as others and goes to <paramref name="ignored"/>.
        /// </summary>
        internal static List<PlayerManifest> RacePlayers(IEnumerable<PlayerManifest> players, out List<PlayerManifest> ignored)
        {
            List<PlayerManifest> ordered = OrderPlayers(players);
            int seated = Math.Min(SeatCount, ordered.Count);
            ignored = ordered.GetRange(seated, ordered.Count - seated);
            return ordered.GetRange(0, seated);
        }

        /// <summary>The lowest site nobody has; -1 when all four are taken.</summary>
        internal static int FirstFreeSlot(IList<PlayerManifest> racePlayers)
        {
            List<int> free = FreeOf(racePlayers, SeatCount, p => p.SiteSlot);
            return free.Count > 0 ? free[0] : -1;
        }

        /// <summary>The looks nobody has, lowest first.</summary>
        internal static List<int> FreeLooks(IList<PlayerManifest> racePlayers)
        {
            return FreeOf(racePlayers, LookCount, p => p.Look);
        }

        /// <summary>The lowest look nobody has; -1 when all four are taken.</summary>
        internal static int FirstFreeLook(IList<PlayerManifest> racePlayers)
        {
            List<int> free = FreeLooks(racePlayers);
            return free.Count > 0 ? free[0] : -1;
        }

        /// <summary>
        /// The clashes of <paramref name="localPlayerId"/> with the other race players, or null when
        /// that player is not one of them. Two players on one site is only reported: neither moves.
        /// On one look the later joiner gets the first free one. Later joiners are settled in
        /// order and a look somebody chose is never handed out, so a mover takes nobody else's look.
        /// </summary>
        internal static RaceClash ResolveClashes(IEnumerable<PlayerManifest> racePlayers, string localPlayerId)
        {
            List<PlayerManifest> settled = OrderPlayers(racePlayers);
            RaceClash clash = null;
            for (int i = 0; i < settled.Count; i++)
            {
                PlayerManifest player = settled[i];
                int look = player.Look;
                if (settled.FindIndex(p => p.Look == look) < i)
                {
                    int free = FirstFreeLook(settled);
                    if (free >= 0)
                    {
                        look = free;
                        settled[i] = new PlayerManifest(player.PlayerId, player.DisplayName, look,
                            player.SiteSlot, player.JoinedRealTime, player.RaceId);
                    }
                }
                if (player.PlayerId != localPlayerId)
                    continue;
                int other = settled.FindIndex(p => p.SiteSlot == player.SiteSlot && p.PlayerId != localPlayerId);
                clash = new RaceClash
                {
                    SameSiteAs = other >= 0 ? settled[other].PlayerId : null,
                    LaterAtSite = other >= 0 && other < i,
                    Look = look,
                    LookChanged = look != player.Look,
                };
            }
            return clash;
        }

        /// <summary>
        /// Whether a player other than <paramref name="exceptPlayerId"/> has this display name:
        /// trimmed, upper and lower case the same, in every culture.
        /// </summary>
        internal static bool IsNameTaken(IEnumerable<PlayerManifest> racePlayers, string name, string exceptPlayerId)
        {
            string wanted = (name ?? "").Trim();
            foreach (PlayerManifest player in racePlayers)
            {
                if (player.PlayerId != exceptPlayerId
                    && string.Equals(player.DisplayName.Trim(), wanted, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static List<int> FreeOf(IList<PlayerManifest> players, int count, Func<PlayerManifest, int> value)
        {
            var free = new List<int>();
            for (int v = 0; v < count; v++)
            {
                bool taken = false;
                for (int i = 0; i < players.Count && !taken; i++)
                    taken = value(players[i]) == v;
                if (!taken)
                    free.Add(v);
            }
            return free;
        }
    }
}
