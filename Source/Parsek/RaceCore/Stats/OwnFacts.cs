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
        /// <summary>Of every rival, as he shares them; null while they are not known.</summary>
        internal IReadOnlyList<StandingFlag> TheirFlags = new StandingFlag[0];
        /// <summary>How many supply routes the player has now.</summary>
        internal int Routes;
        /// <summary>The ground of this save holds its ore where the ground of every player of the game does. Not so in a game that was made before
        /// Parsek saw to it: KSP draws the places for each save by itself.</summary>
        internal bool HasSharedOre;
        /// <summary>Null while the flights are still being read.</summary>
        internal IReadOnlyList<ShipFacts> Ships;
        /// <summary>When own ships flew near each other in the air; none until the flights were looked at in pairs.</summary>
        internal IReadOnlyList<FlightMeeting> Meetings = new FlightMeeting[0];
        /// <summary>What each launch did until it was home. <see cref="OwnStatsPass"/> makes them in steps; who did not is given them all at once.</summary>
        internal IReadOnlyList<ShipTrip> Trips
        {
            get { return trips ?? (trips = ShipTrips.Of(Ships, StartWorld)); }
            set { trips = value; }
        }
        private IReadOnlyList<ShipTrip> trips;
        /// <summary>The names of the game's own worlds.</summary>
        internal IReadOnlyCollection<string> Worlds = new string[0];
        /// <summary>The one the players start from; null when it is not known.</summary>
        internal string StartWorld;
        /// <summary>By recording: the date from which on nothing of it scores, as the board judges it; +Infinity for none.</summary>
        internal Func<string, double> CountsUntil = recordingId => double.PositiveInfinity;

        /// <summary>Whether what a flight did at a date counts. What no flight shows does not.</summary>
        internal bool Counts(string recordingId, double ut) => !string.IsNullOrEmpty(recordingId) && ut < CountsUntil(recordingId);

        /// <summary>Without <see cref="Ships"/>, <see cref="TheirFlags"/> and <see cref="Routes"/>, which the shared state does not have.</summary>
        /// <param name="testGame"><see cref="RaceManifest.TestGame"/>.</param>
        internal static OwnFacts Of(PublicState state, IReadOnlyList<StatWorld> worlds, bool testGame)
        {
            List<StandingRecording> recordings = state.Recordings.Select(RaceSync.RowOf).ToList();
            Func<StandingMilestone, bool> isFromDebugMenu = RaceBoard.FromDebugMenu(state.DebugCompletions);
            return new OwnFacts
            {
                Recordings = recordings,
                // The numbers of the standings they were shared in do not matter here.
                Milestones = MilestoneTable.Build(state, new List<StandingMilestone>(), new Dictionary<string, int>(), 1).Rows
                    .FindAll(m => !isFromDebugMenu(m)),
                Flags = state.Flags,
                Leftovers = state.Leftovers,
                Worlds = StatWorld.NamesOf(worlds),
                StartWorld = worlds.FirstOrDefault(w => w.IsHome)?.Name,
                CountsUntil = new ScoresUntil(recordings, state.SaveMarks, testGame).Of,
            };
        }
    }
}
