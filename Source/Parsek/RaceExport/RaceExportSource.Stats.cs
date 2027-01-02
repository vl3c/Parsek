using System.Collections.Generic;

namespace Parsek
{
    // The player's own numbers (plan R9, section 2). They are worked out from the state that is shared, and nothing of it waits for them.
    internal sealed partial class RaceExportSource
    {
        private readonly IReadOnlyList<StatWorld> worlds;
        private GameCalendar calendar = GameCalendar.StockKerbin;

        /// <summary>Takes the game's calendar, in which a length of time is rounded.</summary>
        /// <param name="race">Null when the race's file did not read: nothing is shared then.</param>
        internal void ReadRace(RaceManifest race)
        {
            GameCalendar read;
            if (race != null && RaceCalendar.TryRead(race.Calendar, out read))
                calendar = read;
        }

        private PublicState WithStats(PublicState state)
        {
            // R9-02 MERGE: the joined facts of the flights come in the place of null, once they are read.
            OwnFacts facts = OwnFacts.Of(state, null, StatWorld.NamesOf(worlds));
            return state.With(OwnStats.Ask(facts, worlds, calendar));
        }
    }
}
