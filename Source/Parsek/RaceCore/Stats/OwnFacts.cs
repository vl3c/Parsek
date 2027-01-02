using System;
using System.Collections.Generic;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Everything a rule of <see cref="StatTable"/> may read of this PC's player: the rows that are shared anyway, and what the flights
    /// say beside them. A mission that cannot be shared now is not in it.
    /// </summary>
    internal sealed class OwnFacts
    {
        internal IReadOnlyList<StandingRecording> Recordings = new StandingRecording[0];
        /// <summary>Each with the flight that shows it, and without those that the debug menu made.</summary>
        internal IReadOnlyList<StandingMilestone> Milestones = new StandingMilestone[0];
        internal IReadOnlyList<StandingFlag> Flags = new StandingFlag[0];
        internal IReadOnlyList<StandingLeftover> Leftovers = new StandingLeftover[0];
        /// <summary>Null while the flights are still being read.</summary>
        internal IReadOnlyList<ShipFacts> Ships;
        /// <summary>The names of the game's own worlds.</summary>
        internal IReadOnlyCollection<string> Worlds = new string[0];
        /// <summary>By recording: the date from which on nothing of it scores, as the board judges it; +Infinity for none.</summary>
        internal Func<string, double> CountsUntil = recordingId => double.PositiveInfinity;

        /// <summary>Whether what a flight did at a date counts. What no flight shows does not.</summary>
        internal bool Counts(string recordingId, double ut) => !string.IsNullOrEmpty(recordingId) && ut < CountsUntil(recordingId);

        internal static OwnFacts Of(PublicState state, IReadOnlyList<ShipFacts> ships, IReadOnlyCollection<string> worlds)
        {
            Func<StandingMilestone, bool> isFromDebugMenu = RaceBoard.FromDebugMenu(state.DebugCompletions);
            return new OwnFacts
            {
                Recordings = state.Recordings.Select(RaceSync.RowOf).ToList(),
                // The numbers of the standings they were shared in do not matter here.
                Milestones = MilestoneTable.Build(state, new List<StandingMilestone>(), new Dictionary<string, int>(), 1).Rows
                    .FindAll(m => !isFromDebugMenu(m)),
                Flags = state.Flags,
                Leftovers = state.Leftovers,
                Ships = ships,
                Worlds = worlds,
                // R9-02 MERGE: CountsUntil = ScoresUntil over Recordings and state.SaveMarks. Until then a flight with a tool,
                // an uncounted part or a save mark is in the totals; of a record the board still judges the flight.
            };
        }
    }
}
