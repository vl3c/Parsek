using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek.Tests
{
    /// <summary>Ends of a game that nobody went on from.</summary>
    internal static class RaceFinals
    {
        internal static List<RaceFinal> All(RaceManifest race, IReadOnlyList<RacePlayerRecord> players, ICollection<string> bodies, DateTime now)
        {
            foreach (RacePlayerRecord player in players.Where(p => p.Applied != null && p.Applied.Counts == null && race.EndRealTime.HasValue))
                player.Applied.Counts = new StandingCounts { At = race.EndRealTime.Value, Share = new CountingShare { Seq = player.BeforeEnd?.Seq ?? 0 } };
            return RaceFinal.ComputeAll(race, RaceStages.Of(race.EndRealTime, players.Select(p => p.Applied)), players, bodies, now);
        }

        /// <summary>The board at the one end; null before it.</summary>
        internal static RaceFinal Only(RaceManifest race, IReadOnlyList<RacePlayerRecord> players, ICollection<string> bodies, DateTime now)
        {
            return All(race, players, bodies, now).SingleOrDefault();
        }

        internal static KeepRule Keep(IEnumerable<int> seqs, int lastBeforeEnd, Func<int, Standing> read)
        {
            return KeepRule.For(seqs, lastBeforeEnd, new int[0], null, read);
        }
    }
}
