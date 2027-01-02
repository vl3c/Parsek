using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    /// <summary>
    /// Works out the numbers that ask what the flights did (<see cref="StatEntry.ReadsShips"/>), of one state of the game: it reads the
    /// flights that are new, puts them together as ships and asks one entry of the table after the other. All of it in small steps, because
    /// it runs in the frames of every scene, and a flight must not stutter for a number.
    /// </summary>
    internal sealed class OwnStatsPass
    {
        /// <summary>What the numbers hang on, as one text: with the same one they are the same.</summary>
        internal readonly string Key;
        /// <summary>Null while it is at work, and when it failed.</summary>
        internal OwnStats Done { get; private set; }

        private readonly FlightFactsPass reading;
        private readonly FlightFactsMemory memory;
        private readonly Func<IEnumerator<FlightLinks>> readLinks;
        private readonly OwnFacts facts;
        private readonly IReadOnlyList<StatWorld> worlds;
        private readonly GameCalendar calendar;
        private readonly Queue<StatEntry> left = new Queue<StatEntry>(StatTable.Entries.Where(e => e.ReadsShips));
        private readonly Stopwatch clock = new Stopwatch();
        private readonly Func<IReadOnlyList<ShipFacts>, IEnumerator<IReadOnlyList<FlightMeeting>>> readMeetings;
        private IEnumerator<FlightLinks> linking;
        private IEnumerator<IReadOnlyList<ShipTrip>> following;
        private IEnumerator<IReadOnlyList<FlightMeeting>> meeting;
        private FlightLinks links;
        private OwnStats made = OwnStats.Nothing;
        private bool isRead;
        private double readMs, linkMs, joinMs, tripsMs, pairsMs, rulesMs, longestRuleMs;
        private string longestRule;

        /// <param name="facts">All but the ships, which are made here.</param>
        /// <param name="readLinks">Of the missions as they are when it is asked: null for each step, and the links for the last one.</param>
        /// <param name="readMeetings">Looks at the flights in pairs, in steps as <paramref name="readLinks"/>; null for no answer.</param>
        internal OwnStatsPass(string key, FlightFactsPass reading, FlightFactsMemory memory, Func<IEnumerator<FlightLinks>> readLinks, OwnFacts facts,
            IReadOnlyList<StatWorld> worlds, GameCalendar calendar, Func<IReadOnlyList<ShipFacts>, IEnumerator<IReadOnlyList<FlightMeeting>>> readMeetings = null)
        {
            this.readMeetings = readMeetings;
            Key = key;
            this.reading = reading;
            this.memory = memory;
            this.readLinks = readLinks;
            this.facts = facts;
            this.worlds = worlds;
            this.calendar = calendar;
        }

        /// <summary>One step; false when the numbers are there, or none will come.</summary>
        internal bool Step()
        {
            if (Done != null)
                return false;
            clock.Restart();
            if (!isRead)
            {
                isRead = !reading.Step();
                readMs += clock.Elapsed.TotalMilliseconds;
            }
            else if (links == null)
            {
                linking = linking ?? readLinks();
                links = linking.MoveNext() ? linking.Current : throw new InvalidOperationException("no links");
                linkMs += clock.Elapsed.TotalMilliseconds;
            }
            else if (facts.Ships == null)
            {
                facts.Ships = ShipJoin.Make(links, memory.Of, facts.CountsUntil);
                joinMs = clock.Elapsed.TotalMilliseconds;
                following = ShipTrips.Steps(facts.Ships, facts.StartWorld);
                meeting = readMeetings?.Invoke(facts.Ships);
            }
            else if (following != null)
            {
                following.MoveNext();
                if (following.Current != null)
                {
                    facts.Trips = following.Current;
                    following = null;
                }
                tripsMs += clock.Elapsed.TotalMilliseconds;
            }
            else if (meeting != null)
            {
                meeting.MoveNext();
                if (meeting.Current != null)
                {
                    facts.Meetings = meeting.Current;
                    meeting = null;
                }
                pairsMs += clock.Elapsed.TotalMilliseconds;
            }
            else if (left.Count > 0)
                AskNext();
            else
            {
                Done = made;
                Log();
                return false;
            }
            return true;
        }

        private void AskNext()
        {
            StatEntry entry = left.Dequeue();
            made = made.With(OwnStats.Ask(facts, worlds, calendar, new[] { entry }));
            double ms = clock.Elapsed.TotalMilliseconds;
            rulesMs += ms;
            if (ms < longestRuleMs)
                return;
            longestRuleMs = ms;
            longestRule = entry.Id;
        }

        private void Log()
        {
            ParsekLog.Verbose("RaceStats", string.Format(CultureInfo.InvariantCulture,
                "flights counted: flights={0} ships={1} rows={2} readMs={3:F1} linkMs={4:F1} joinMs={5:F1} tripsMs={9:F1} pairsMs={10:F1} rulesMs={6:F1} longestRule={7} longestRuleMs={8:F1}",
                links.Flights.Count, facts.Ships.Count, made.Rows.Count, readMs, linkMs, joinMs, rulesMs, longestRule, longestRuleMs, tripsMs, pairsMs));
        }
    }
}
