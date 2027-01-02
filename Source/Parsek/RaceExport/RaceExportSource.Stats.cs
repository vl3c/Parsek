using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Logistics;

namespace Parsek
{
    // The player's own numbers (plan R9, section 2). What the shared rows say is counted with every snapshot. What the flights did is read
    // beside it, in steps of its own (CountStats), and nothing waits for it: a snapshot before it is done names those entries as not asked,
    // and the first one after it has them.
    internal sealed partial class RaceExportSource
    {
        private static readonly IReadOnlyList<StatEntry> EntriesOfRows = StatTable.Entries.Where(e => !e.ReadsShips).ToList();

        private readonly IReadOnlyList<StatWorld> worlds;
        private GameCalendar calendar = GameCalendar.StockKerbin;
        private bool isTestGame;

        // As long as this source: a flight that did not change is read once, over every scene and rewind.
        private readonly FlightFactsMemory factsOfFlights = new FlightFactsMemory();
        private readonly FlightMeetings meetingsOfFlights = new FlightMeetings();
        private OwnStatsPass counting;
        // The numbers of the last pass that ended, by its key; null numbers when it failed.
        private string countedKey;
        private OwnStats counted;

        /// <summary>A body of the running game by its name. Null where no flight is read, as in a test: then the numbers of the flights never come.</summary>
        internal Func<string, FlightBody?> BodyOf { private get; set; }
        /// <summary><see cref="FlightRead.DensityOf"/>; a resource does not change while the game runs.</summary>
        internal Func<string, double> DensityOf { private get; set; }
        /// <summary>Whether this save's ground holds its ore where every player's does; null where nobody can say, as in a test.</summary>
        internal Func<bool> HasSharedOre { private get; set; }
        /// <summary><see cref="FlagsOfRivals"/> now; null where there are no rivals, as in a test.</summary>
        internal Func<List<StandingFlag>> TheirFlags { private get; set; }

        /// <summary>Takes the game's calendar, in which a length of time is rounded, and whether Parsek's test tools count in it.</summary>
        /// <param name="race">Null when the race's file did not read: nothing is shared then.</param>
        internal void ReadRace(RaceManifest race)
        {
            GameCalendar read;
            if (race != null && RaceCalendar.TryRead(race.Calendar, out read))
                calendar = read;
            isTestGame = race != null && race.TestGame;
        }

        /// <summary>The flags of all players but one, as the board has them.</summary>
        /// <param name="board">Null before the first one: then they are not known, and neither is the answer.</param>
        internal static List<StandingFlag> FlagsOfRivals(RaceBoard board, string ownPlayerId)
        {
            return board == null ? null
                : board.Players.Where(p => p.PlayerId != ownPlayerId && p.Applied != null).SelectMany(p => p.Applied.Flags).ToList();
        }

        private PublicState WithStats(PublicState state, Reading reading)
        {
            OwnFacts facts = OwnFacts.Of(state, worlds, isTestGame);
            facts.TheirFlags = TheirFlags == null ? new List<StandingFlag>() : TheirFlags();
            facts.Routes = RouteStore.CommittedRoutes.Count;
            facts.HasSharedOre = HasSharedOre?.Invoke() == true;
            OwnStats ofFlights = null;
            try
            {
                ofFlights = StatsOfFlights(facts, state, reading);
            }
            // Flights are shared whatever goes wrong with the numbers.
            catch (Exception fault)
            {
                ParsekLog.WarnRateLimited("RaceStats", "flights not counted", "flights not counted: fault=" + fault);
            }
            return state.With(ofFlights == null ? OwnStats.Ask(facts, worlds, calendar) : OwnStats.Ask(facts, worlds, calendar, EntriesOfRows).With(ofFlights));
        }

        /// <summary>
        /// Null while they are not there for just this state; then it has begun to work them out. Without a flight there is nothing to read and
        /// no reason for a second share, so a new game's first one has them.
        /// </summary>
        private OwnStats StatsOfFlights(OwnFacts facts, PublicState state, Reading reading)
        {
            // Before the game has its planets every flight would be one that cannot be read.
            if (BodyOf == null || BodyOf(RacePlanetPlace.Home) == null)
                return null;
            string key = KeyOf(facts, state, reading);
            if (key == countedKey)
                counting = null;
            else if (counting?.Key != key)
                counting = new OwnStatsPass(key, new FlightFactsPass(reading.Visible, factsOfFlights, BodyOf, DensityOf), factsOfFlights,
                    () => FlightLinkReader.Steps(reading.Missions.Keys, EffectiveState.Supersedes, VesselNameStore.GuidLinks()), facts, worlds, calendar,
                    ships => meetingsOfFlights.Steps(ships, reading.Visible, BodyOf));
            while (reading.Visible.Count == 0 && CountStats())
            {
            }
            return key == countedKey ? counted : null;
        }

        public bool CountStats()
        {
            if (counting == null)
                return false;
            try
            {
                if (counting.Step())
                    return true;
            }
            // The flights are shared all the same, with the numbers shared last. It is tried again when something changes.
            catch (Exception fault)
            {
                ParsekLog.Warn("RaceStats", "flights not counted: fault=" + fault);
            }
            countedKey = counting.Key;
            counted = counting.Done;
            counting = null;
            return false;
        }

        /// <summary>
        /// Everything the numbers of the flights hang on. By content, because a scene change renews every list: the numbers then stay, and no
        /// rule is asked again.
        /// </summary>
        private string KeyOf(OwnFacts facts, PublicState state, Reading reading)
        {
            var ic = CultureInfo.InvariantCulture;
            var text = new StringBuilder();
            foreach (Recording rec in reading.Visible)
                text.Append(rec.RecordingId).Append('=').Append(FlightFactsMemory.KeyOf(rec)).Append(rec.FilesDirty ? "|unwritten\n" : "\n");
            foreach (RecordingTree tree in reading.Missions.Keys)
                text.Append(tree.Id).Append(' ').Append((tree.BranchPoints?.Count ?? 0).ToString(ic)).Append('\n');
            text.Append(reading.NamesVersion.ToString(ic)).Append(' ').Append(EffectiveState.Supersedes.Count.ToString(ic)).Append(isTestGame ? " test\n" : "\n");
            foreach (StandingRecording rec in facts.Recordings)
                text.Append(rec.Id).Append(' ').Append(facts.CountsUntil(rec.Id).ToString("R", ic)).Append('\n');
            foreach (StandingLeftover left in state.Leftovers)
                text.Append(left.RecordingId).Append(left.UntilUT == null ? " stands\n" : " gone\n");
            foreach (StandingMilestone find in StatRules.FirstFinds(facts))
                text.Append(find.MilestoneId).Append(' ').Append(find.RecordingId).Append(' ').Append(find.UT.ToString("R", ic)).Append('\n');
            text.Append(facts.TheirFlags == null ? "no board\n" : "").Append(facts.HasSharedOre ? "ore\n" : "");
            foreach (StandingFlag flag in facts.TheirFlags ?? new StandingFlag[0])
                text.Append(flag.BodyName).Append(' ').Append(flag.Latitude.ToString("R", ic)).Append(' ').Append(flag.Longitude.ToString("R", ic)).Append(' ')
                    .Append(flag.UT.ToString("R", ic)).Append(' ').Append(flag.PickupUT?.ToString("R", ic)).Append('\n');
            return RaceHash.Name64(Encoding.UTF8.GetBytes(text.ToString()));
        }
    }
}
