using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek.Logistics;
using Parsek.Tests.Race;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The numbers of the player's flights beside what he shares (multiplayer R9-02): a snapshot never waits for them, each flight is read
    /// once, and the same state asks no rule again.
    /// </summary>
    [Collection("Sequential")]
    public class OwnStatsWiringTests : IDisposable
    {
        private static readonly string[] OfFlights = StatTable.Entries.Where(e => e.ReadsShips).Select(e => e.Id).ToArray();

        private readonly List<string> log = new List<string>();
        private List<StandingFlag> rivalFlags = new List<StandingFlag>();
        private readonly RaceExportSource source;
        private Func<string, FlightBody?> bodies = FlightFactsBodies.Of;

        public OwnStatsWiringTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            source = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false)
            {
                BodyOf = name => bodies(name), TheirFlags = () => rivalFlags?.ToList(),
            };
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            MissionStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        // ------------------------------------------------------------------ the player

        private static string HashOf(string text) => RaceHash.Name64(Encoding.ASCII.GetBytes(text));

        /// <summary>A mission of one launch.</summary>
        private static RecordingTree Commit(FlightMaker flight, params Recording[] more)
        {
            Recording rec = flight.Rec;
            rec.LaunchSiteName = "LaunchPad";
            var tree = new RecordingTree { Id = "t-" + rec.RecordingId, TreeName = rec.RecordingId, RootRecordingId = rec.RecordingId };
            foreach (Recording one in new[] { rec }.Concat(more))
            {
                one.TreeId = tree.Id;
                one.PrecHash = one.GhostSnapshotHash = HashOf(one.RecordingId);
                one.MergeState = MergeState.Immutable;
                tree.AddOrReplaceRecording(one);
                RecordingStore.AddCommittedInternal(one);
            }
            RecordingStore.AddCommittedTreeInternal(tree);
            EffectiveState.ResetCachesForTesting();
            return tree;
        }

        /// <summary>Up, around the world and down again on the other side of it.</summary>
        private static FlightMaker Hop(string id, double startUT = 1000) => new FlightMaker(id, startUT).Stand(3).Air(600, 0, 20, 69000).Air(600, 0, 30, 100).Roll(20, 0, 30.001, 90).Stand(20);

        private OwnStats Share()
        {
            PublicStateResult result = source.Snapshot(new string[0]);
            Assert.Null(result.NotReadyReason);
            return result.Shared.Stats;
        }

        /// <summary>As the driver does it, frame by frame; how many steps it took.</summary>
        private int Count()
        {
            int steps = 1;
            while (source.CountStats())
                Assert.True(++steps < 10000, "it does not end");
            return steps;
        }

        private static double? Number(OwnStats stats, string id) => stats.Rows.Where(r => r.Id == id).Select(r => (double?)r.Value).SingleOrDefault();

        private int Said(string text) => log.Count(l => l.Contains("[RaceStats] " + text));

        // ------------------------------------------------------------------ when

        [Fact]
        public void WhatIsShared_DoesNotWait_AndTheNumbersFollow()
        {
            Commit(Hop("a"));
            OwnStats first = Share();
            Assert.Equal(1, Number(first, "launches"));
            Assert.Equal(OfFlights, first.NotAsked);
            // Halfway through it is the same.
            Assert.True(source.CountStats());
            Assert.Equal(OfFlights, Share().NotAsked);

            Assert.True(Count() > OfFlights.Length, "one entry a step");
            OwnStats next = Share();
            Assert.Empty(next.NotAsked);
            Assert.Equal(1, Number(next, "launches"));
            Assert.Equal(1, Number(next, "landings"));
            Assert.Equal(98, Number(next, "peak/Kerbin"));
            Assert.Equal(1, Said("flights read: read=1 failed=0 known=0"));
            Assert.Equal(1, Said("flights counted: flights=1 ships=1 "));

            // A scene change renews every list, and what is in them is the same.
            for (int i = 0; i < 3; i++)
            {
                EffectiveState.ResetCachesForTesting();
                OwnStats again = Share();
                Assert.False(source.CountStats());
                Assert.Equal(next.Rows.Select(r => r.Id + r.Value + r.UT), again.Rows.Select(r => r.Id + r.Value + r.UT));
            }
            Assert.Equal(1, Said("flights counted: "));
        }

        /// <summary>A new game's first share has every number, so no second one follows it.</summary>
        [Fact]
        public void WithoutAFlight_TheyAreThereAtOnce()
        {
            OwnStats first = Share();
            Assert.Empty(first.NotAsked);
            Assert.Equal(0, Number(first, "landings"));
            Assert.False(source.CountStats());
            Assert.Equal(1, Said("flights counted: flights=0 "));
        }

        [Fact]
        public void ACommit_ReadsTheNewFlightAlone()
        {
            Commit(Hop("a"));
            Commit(Hop("b", 5000));
            Share();
            Count();
            Assert.Equal(1, Said("flights read: read=2 failed=0 known=0"));
            Commit(Hop("c", 9000));
            Assert.Equal(OfFlights, Share().NotAsked);
            // Another one before it is done: it begins anew with what it has read.
            Assert.True(source.CountStats());
            Commit(Hop("d", 13000));
            Share();
            Count();
            Assert.Equal(1, Said("flights read: read=2 failed=0 known=2"));
            Assert.Equal(2, Said("flights counted: "));
            Assert.Equal(4, Number(Share(), "landings"));
        }

        [Fact]
        public void WhatChangesTheNumbers_AsksAgain_AndReadsNothing()
        {
            Commit(Hop("a"));
            source.ReadRace(new RaceManifest());
            Share();
            Count();
            Assert.Equal(0, Number(Share(), "rival-flags"));
            log.Clear();

            rivalFlags.Add(new StandingFlag { BodyName = "Mun", UT = 5, RecordingId = "x", Rotation = new double[4] });
            Assert.Equal(OfFlights, Share().NotAsked);
            Count();
            rivalFlags.Clear();
            Share();
            Count();
            source.ReadRace(new RaceManifest { TestGame = true });
            Share();
            Count();
            Assert.Empty(Share().NotAsked);
            Assert.Equal(3, Said("flights counted: "));
            Assert.Equal(0, Said("flights read: "));
        }

        /// <summary>In the first share after a start the rivals' files are not read yet: the number shared last stays, and the others are there.</summary>
        [Fact]
        public void WithoutTheRivalsFiles_TheirFlagsWait()
        {
            List<StandingFlag> known = rivalFlags;
            rivalFlags = null;
            Commit(Hop("a"));
            Share();
            Count();
            Assert.Equal(new[] { "rival-flags" }, Share().NotAsked);
            rivalFlags = known;
            Share();
            Count();
            Assert.Empty(Share().NotAsked);
        }

        /// <summary>Before the game has its planets every flight would read as a broken one.</summary>
        [Fact]
        public void WithoutTheGamesPlanets_ItWaits()
        {
            bodies = name => null;
            Commit(Hop("a"));
            Assert.Equal(OfFlights, Share().NotAsked);
            Assert.False(source.CountStats());
            bodies = FlightFactsBodies.Of;
            Share();
            Count();
            Assert.Empty(Share().NotAsked);
        }

        // ------------------------------------------------------------------ what goes wrong

        [Fact]
        public void AFault_KeepsNothingFromBeingShared()
        {
            bodies = name => { throw new InvalidOperationException("planted"); };
            RecordingTree tree = Commit(Hop("a"));
            OwnStats stats = Share();
            Assert.Equal(1, Number(stats, "launches"));
            Assert.Equal(OfFlights, stats.NotAsked);
            Assert.Equal(1, Said("flights not counted: fault=System.InvalidOperationException: planted"));

            bodies = FlightFactsBodies.Of;
            Share();
            tree.Recordings["broken"] = null;
            Count();
            Assert.True(tree.Recordings.Remove("broken"));
            Assert.Equal(1, Said("flights not counted: fault=System.ArgumentNullException"));
            // Told once: it is tried again when something changes.
            Assert.Equal(OfFlights, Share().NotAsked);
            Assert.False(source.CountStats());
            Commit(Hop("b", 5000));
            Share();
            Count();
            Assert.Equal(2, Number(Share(), "landings"));
        }

        // ------------------------------------------------------------------ what it is given

        [Fact]
        public void TheRoutesThatThePlayerHas_AreCounted()
        {
            Assert.Equal(0, Number(Share(), "routes"));
            RouteStore.AddRoute(new Route { Id = "r1" });
            RouteStore.AddRoute(new Route { Id = "r2" });
            Assert.Equal(2, Number(Share(), "routes"));
        }

        /// <summary>A stage that was let go and never flown has the ship it hung on as its anchor; one that was undocked has none.</summary>
        [Fact]
        public void AStageThatWasLetGo_IsToldFromAShip()
        {
            Recording stage = new FlightMaker("stage", 1100).At("Kerbin", 0, 0, 900).Air(20, 0, 0, 72).Ends(TerminalState.Destroyed).Rec;
            Commit(Hop("a"), stage);
            Share();
            Count();
            Assert.Equal(1, Number(Share(), "ships-crashed"));
            stage.ParentAnchorRecordingId = "a";
            stage.PrecHash = HashOf("anew");
            Share();
            Count();
            Assert.Equal(0, Number(Share(), "ships-crashed"));
        }

        [Fact]
        public void TheFlagsOfTheRivals_AreThoseOfAllOthers()
        {
            Assert.Null(RaceExportSource.FlagsOfRivals(null, BoardFixture.Ana));
            var race = new BoardFixture();
            foreach (string player in new[] { BoardFixture.Ana, BoardFixture.Bogdan, BoardFixture.Carol })
                race.Of(player).Flags.Add(new StandingFlag { BodyName = player });
            Assert.Equal(new[] { BoardFixture.Bogdan, BoardFixture.Carol }, RaceExportSource.FlagsOfRivals(race.Board(), BoardFixture.Ana).Select(f => f.BodyName).OrderBy(n => n));
        }
    }
}
