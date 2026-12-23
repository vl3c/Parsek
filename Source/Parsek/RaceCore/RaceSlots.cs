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
        /// <summary>The site this player moves to, as the later joiner who has not launched yet; -1 when he stays.</summary>
        internal int MoveToSlot = -1;
        /// <summary>The look this player has once every look clash is settled.</summary>
        internal int Look;
        /// <summary><see cref="Look"/> is not the one the player chose.</summary>
        internal bool LookChanged;
    }

    /// <summary>
    /// Seats, sites, looks and names (design 7.3, 7.4). A race always has four seats and nobody is
    /// ever taken out of one. Every PC runs these rules over the same player records and has to
    /// reach the same answer, so nothing here depends on the order the records arrive in, and what
    /// only one PC knows (its player has launched and not shared yet) decides about his own move alone.
    ///
    /// <para>The records are the players as they are NOW: a caller that has a player's newest
    /// standing puts its name, look and site in the record first, because <c>player.cfg</c> keeps
    /// only what was chosen at the join.</para>
    /// </summary>
    internal static class RaceSlots
    {
        internal const int SeatCount = RaceLinkCodec.MaxSiteSlot + 1;
        internal const int LookCount = 4;

        /// <summary>The site of the race's creator, the stock space center. No rule here gives it to anybody else.</summary>
        internal const int CreatorSlot = 0;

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
        /// The race's players, at most four, in order. The player at <see cref="CreatorSlot"/> always has
        /// a seat, whatever his clock said, and it is kept for him while his record is not there. The
        /// other three go first to those who have shared, then by join time: a record that arrives late
        /// with an early join time never pushes out somebody whose flights are on the board. Whoever is
        /// left over joined a full race at the same moment as others and goes to <paramref name="ignored"/>.
        /// </summary>
        internal static List<PlayerManifest> RacePlayers(IEnumerable<PlayerManifest> players, out List<PlayerManifest> ignored)
        {
            List<PlayerManifest> ordered = OrderPlayers(players);
            List<PlayerManifest> seated = ordered.FindAll(p => p.HasShared);
            seated.AddRange(ordered.FindAll(p => !p.HasShared));
            PlayerManifest creator = seated.Find(p => p.SiteSlot == CreatorSlot);
            seated.Remove(creator);
            if (seated.Count > SeatCount - 1)
                seated.RemoveRange(SeatCount - 1, seated.Count - (SeatCount - 1));
            if (creator != null)
                seated.Add(creator);
            ignored = ordered.FindAll(p => !seated.Contains(p));
            return ordered.FindAll(seated.Contains);
        }

        /// <summary>The lowest site nobody has, the creator's left out; -1 when there is none.</summary>
        internal static int FirstFreeSlot(IList<PlayerManifest> racePlayers)
        {
            List<int> free = FreeOf(racePlayers, SeatCount, p => p.SiteSlot);
            free.Remove(CreatorSlot);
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
        /// The race players in order, with every clash settled. On one site the later joiner moves to
        /// the first free one, unless he has flown: then both stay (owner, 2026-12-22). A standing without a
        /// flight holds no site: whoever shares first cannot know yet who joined with him. On one look
        /// the later joiner gets the first free one. Later joiners are settled in order, and a site or
        /// look somebody chose is never handed out, so a mover takes nobody else's.
        /// </summary>
        internal static List<PlayerManifest> Settle(IEnumerable<PlayerManifest> racePlayers)
        {
            List<PlayerManifest> settled = OrderPlayers(racePlayers);
            for (int i = 0; i < settled.Count; i++)
            {
                PlayerManifest player = settled[i];
                int look = player.Look, slot = player.SiteSlot;
                if (settled.FindIndex(p => p.Look == player.Look) < i)
                    look = FirstFreeLook(settled);
                if (!player.HasFlown && settled.FindIndex(p => p.SiteSlot == player.SiteSlot) < i)
                    slot = FirstFreeSlot(settled);
                settled[i] = player.AsNow(player.DisplayName, look >= 0 ? look : player.Look,
                    slot >= 0 ? slot : player.SiteSlot, player.HasShared, player.HasFlown);
            }
            return settled;
        }

        /// <summary>
        /// What <see cref="Settle"/> means for <paramref name="localPlayerId"/>, or null when that
        /// player is not one of the race players.
        /// </summary>
        /// <param name="hasLaunched">He has launched in his own save, shared or not, so he stays where he is.</param>
        internal static RaceClash ResolveClashes(IEnumerable<PlayerManifest> racePlayers, string localPlayerId, bool hasLaunched)
        {
            List<PlayerManifest> chosen = OrderPlayers(racePlayers);
            int own = chosen.FindIndex(p => p.PlayerId == localPlayerId);
            if (own < 0)
                return null;
            PlayerManifest settled = Settle(chosen)[own];
            int other = chosen.FindIndex(p => p.SiteSlot == chosen[own].SiteSlot && p.PlayerId != localPlayerId);
            return new RaceClash
            {
                SameSiteAs = other >= 0 ? chosen[other].PlayerId : null,
                LaterAtSite = other >= 0 && other < own,
                MoveToSlot = !hasLaunched && settled.SiteSlot != chosen[own].SiteSlot ? settled.SiteSlot : -1,
                Look = settled.Look,
                LookChanged = settled.Look != chosen[own].Look,
            };
        }

        /// <summary>
        /// The player other than <paramref name="exceptPlayerId"/> who has this display name, or null:
        /// compared by <see cref="RaceText.CleanName"/>, upper and lower case the same, in
        /// every culture.
        /// </summary>
        internal static PlayerManifest WhoHasName(List<PlayerManifest> players, string name, string exceptPlayerId)
        {
            string wanted = RaceText.CleanName(name);
            return players.Find(p => p.PlayerId != exceptPlayerId
                && string.Equals(RaceText.CleanName(p.DisplayName), wanted, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The player other than <paramref name="exceptPlayerId"/> who is drawn in this look, clashes settled, or null.</summary>
        internal static PlayerManifest WhoHasLook(IEnumerable<PlayerManifest> racePlayers, int look, string exceptPlayerId)
        {
            return Settle(racePlayers).Find(p => p.PlayerId != exceptPlayerId && p.Look == look);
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
