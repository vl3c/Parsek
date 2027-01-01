using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The scene calls of <see cref="RaceRuntime"/> (multiplayer R3W-08): when the rivals' flights are
    /// read and dropped, and whom the player has hidden.
    /// </summary>
    [Collection("Sequential")]
    public class RaceRuntimeTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder();
        private readonly RacePlayerBuilder ana, bo;

        public RaceRuntimeTests()
        {
            Reset();
            var race = new RaceFolderBuilder();
            ana = race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T18:30:00Z");
            bo = race.Player("Bo").Fly(RaceFolderBuilder.Flight("b1", 90, 120), RaceFolderBuilder.Flight("b2", 130, 170))
                .Share("2026-12-22T18:40:00Z");
            new RivalCacheBuilder(ana, bo).WriteTo(folder);
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceFreeze.ResetForTesting();
        }

        private RaceRuntime Open(params string[] showRows)
        {
            ConfigNode local = InMemoryRaceFolder.LocalCfg();
            ConfigNode show = local.AddNode("SHOW");
            foreach (string row in showRows)
            {
                ConfigNode rival = show.AddNode("RIVAL");
                foreach (string pair in row.Split(' '))
                    rival.AddValue(pair.Split('=')[0], pair.Split('=')[1]);
            }
            folder.With("local.cfg", local);
            return RaceSession.Open(RaceSessionTests.Link(), folder).Runtime;
        }

        private string[] StoreLines(string part)
        {
            return logLines.Where(l => l.Contains("[RivalStore] " + part)).ToArray();
        }

        [Fact]
        public void EachSceneReadsTheRivalsOnce_AndDropsThemAtItsEnd()
        {
            RaceRuntime race = Open();
            Assert.Null(RaceRuntime.Current);
            Assert.Null(race.Rivals);
            Assert.DoesNotContain(folder.Reads, r => r.StartsWith("rivals/"));

            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);

            RivalStore first = race.Rivals;
            Assert.Equal(3, first.Flights.Count);
            Assert.Single(StoreLines("built "));
            Assert.EndsWith("scene ready scene=FLIGHT flights=3 hiddenRivals=0", Assert.Single(StoreLines("scene ready")));
            Assert.Empty(RecordingStore.CommittedRecordings);

            race.SceneReady(GameScenes.TRACKSTATION, RivalFlightFlattenTests.Body);
            Assert.NotSame(first, race.Rivals);
            Assert.Equal(3, first.Flights.Count);
            Assert.Equal(2, StoreLines("built ").Length);

            race.SceneExit();
            race.SceneExit();
            Assert.Null(race.Rivals);
            Assert.EndsWith("dropped flights=3", Assert.Single(StoreLines("scene exit")));
        }

        // catches: the parts a flight scene found forgotten at the Space Center.
        [Fact]
        public void ThePartsThatARivalUsesAndThisGameLacks_AreKnownInTheNextScene()
        {
            var memory = new SyncMemory();
            Action<RaceRuntime> start = r => r.Session.StartSync(new FakePublicState(memory.Files), null, memory, null, default(StandingGame), false, false, null);
            RaceRuntime race = Open();
            Assert.Empty(race.MissingPartsOf(ana.Id));
            start(race);
            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
            Action<string, string[]> opened = (rec, parts) => race.Rivals.Flights.Single(f => f.Header.RecordingId == rec)
                .AttachPayload(new RivalFlightPayload { MissingParts = parts.ToList() }, name => null, out _);
            opened("b1", new[] { "wing.b", "wing.a" });
            Assert.Equal(new[] { "wing.a", "wing.b" }, race.MissingPartsOf(bo.Id));
            opened("b2", new[] { "tank", "wing.a" });
            race.SceneExit();

            race = Open();
            start(race);
            Assert.Null(race.Rivals);
            Assert.Equal(new[] { "tank", "wing.a", "wing.b" }, race.MissingPartsOf(bo.Id));
            Assert.Empty(race.MissingPartsOf(ana.Id));
        }

        private static StandingFlag FlagOf(string recordingId)
        {
            return new StandingFlag
            {
                RecordingId = recordingId, SiteName = "", PlacedBy = "", Plaque = "", FlagUrl = "", BodyName = "Mun",
                Latitude = 1.0, Longitude = 2.0, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 }, UT = 15.0,
            };
        }

        /// <summary>Multiplayer R3W-22: a flight its owner took back goes with what it left and its flags, and never in mid-scene.</summary>
        [Fact]
        public void ANewerStandingWithoutAFlight_ReplacesTheStoreAtTheNextScene()
        {
            RacePlayerBuilder cy = new RaceFolderBuilder().Player("Cy")
                .Fly(RaceFolderBuilder.Flight("kept", 10, 20))
                .Fly(RaceFolderBuilder.Flight("gone", 30, 40).WithTerminalState((int)TerminalState.Orbiting)
                    .WithTerminalOrbit("Kerbin", 700000, 0.01, 5, 0, 0, 0.2, 40))
                .Share("2026-12-22T19:20:00Z").Says(s =>
                {
                    s.Leftovers.Clear();
                    s.Leftovers.Add(new StandingLeftover { RecordingId = "gone", FromUT = 40, TypeName = "Ship" });
                    s.Flags.Clear();
                    s.Flags.Add(FlagOf("gone"));
                    s.Flags.Add(FlagOf("kept"));
                });
            new RivalCacheBuilder(cy).WriteTo(folder);
            RaceRuntime runtime = Open();
            runtime.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
            RivalStore flying = runtime.Rivals;

            // The import puts the next standing where the next scene looks, while this one goes on.
            cy.TakeBack("gone").Share("2026-12-22T19:30:00Z").Says(s =>
            {
                s.Leftovers.Clear();
                s.Flags.Clear();
                s.Flags.Add(FlagOf("kept"));
            });
            new RivalCacheBuilder(cy).WriteTo(folder);

            Assert.Same(flying, runtime.Rivals);
            Assert.Equal(new[] { "kept", "gone" }, flying.Flights.Select(f => f.Header.RecordingId));
            Assert.True(flying.Flights[1].Header.LeftoverUntilUT.HasValue);
            Assert.Equal(new[] { "gone", "kept" }, flying.Flags.Select(f => f.RecordingId));

            runtime.SceneExit();
            runtime.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);

            Assert.Equal("kept", Assert.Single(runtime.Rivals.Flights).Header.RecordingId);
            Assert.Equal("kept", Assert.Single(runtime.Rivals.Flags).RecordingId);
        }

        [Fact]
        public void ARivalThePlayerHasHidden_IsLeftOut_AndEveryOtherOneIsThere()
        {
            string cat = InMemoryRaceFolder.PlayerId('c'), dan = InMemoryRaceFolder.PlayerId('d');
            RaceRuntime race = Open("playerId=" + bo.Id + " show=False", "playerId=" + ana.Id + " show=True",
                "playerId=" + cat + " show=nonsense", "playerId=" + dan, "show=False");

            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);

            Assert.False(race.IsRivalShown(bo.Id));
            Assert.All(new[] { ana.Id, cat, dan, InMemoryRaceFolder.PlayerId('e') }, id => Assert.True(race.IsRivalShown(id)));
            Assert.Equal(ana.Id, Assert.Single(race.Rivals.Flights).Header.PlayerId);
            Assert.EndsWith("flights=1 hiddenRivals=1", Assert.Single(StoreLines("scene ready")));
            string[] trees = folder.Reads.Where(r => r.Contains("/trees/")).ToArray();
            List<RivalStandingVerdict> all = race.ReadRivals();
            Assert.Equal(2, all.Count);
            Assert.NotEmpty(trees);
            Assert.DoesNotContain(trees, r => r.StartsWith(all.Single(v => v.PlayerId == bo.Id).CacheDir + "/"));
        }

        [Fact]
        public void EveryRivalHasAFilterButton_TheHiddenOneToo_InTheOrderOfTheSpaceCenters()
        {
            RaceRuntime race = Open("playerId=" + bo.Id + " show=False");
            Assert.Empty(race.Seats);
            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
            Assert.Equal(new[] { ana.Id, bo.Id }.OrderBy(id => id, StringComparer.Ordinal), race.Seats.Select(s => s.PlayerId).OrderBy(id => id, StringComparer.Ordinal));
            Assert.Equal(race.Seats.OrderBy(s => s.SiteSlot).Select(s => s.PlayerId), race.Seats.Select(s => s.PlayerId));
            Assert.Equal("Ana", race.Seats.Single(s => s.PlayerId == ana.Id).Name);
        }

        [Fact]
        public void AFilteredRival_KeepsItsFlights_AndTheNextSceneRemembers()
        {
            RaceRuntime race = Open("playerId=" + bo.Id + " show=False");
            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
            int flights = race.Rivals.Flights.Count;
            Assert.True(race.IsRivalOnMap(ana.Id));
            race.FilterMap(new HashSet<string> { ana.Id });
            Assert.False(race.IsRivalOnMap(ana.Id));
            Assert.True(race.IsRivalShown(ana.Id));
            Assert.Contains(logLines, l => l.EndsWith("[Race] Rivals filtered: off=" + ana.Id));

            RaceRuntime next = RaceSession.Open(RaceSessionTests.Link(), folder).Runtime;
            next.SceneReady(GameScenes.TRACKSTATION, RivalFlightFlattenTests.Body);
            Assert.False(next.IsRivalOnMap(ana.Id));
            Assert.False(next.IsRivalShown(bo.Id));
            Assert.Equal(flights, next.Rivals.Flights.Count);
            next.FilterMap(new HashSet<string>());
            Assert.True(RaceSession.Open(RaceSessionTests.Link(), folder).Runtime.IsRivalOnMap(ana.Id));
        }

        [Fact]
        public void InAMissionRewatch_AFilterHoldsForTheScene_AndNothingIsWritten()
        {
            RaceRuntime race = Open();
            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
            object before = folder.Files["local.cfg"];
            RaceFreeze.Install(() => true);
            race.FilterMap(new HashSet<string> { ana.Id });
            Assert.False(race.IsRivalOnMap(ana.Id));
            Assert.Same(before, folder.Files["local.cfg"]);
            Assert.Contains(logLines, l => l.Contains("Rivals filtered: off=" + ana.Id + " not kept, reason="));
        }

        [Fact]
        public void WithNoLocalCfg_EveryRivalIsShown()
        {
            RaceRuntime race = RaceSession.Open(RaceSessionTests.Link(), folder).Runtime;
            Assert.True(race.IsRivalShown(ana.Id));
        }

        [Fact]
        public void HiddenRivals_SurviveARewriteOfLocalCfg()
        {
            Open("playerId=" + bo.Id + " show=False");
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out ConfigNode node, out string reason), reason);
            Assert.True(RaceManifestCodec.TryReadLocal(node, out RaceLocal local, out reason), reason);
            folder.With("local.cfg", RaceManifestCodec.WriteLocal(local));
            Assert.False(RaceSession.Open(RaceSessionTests.Link(), folder).Runtime.IsRivalShown(bo.Id));
        }
    }
}
