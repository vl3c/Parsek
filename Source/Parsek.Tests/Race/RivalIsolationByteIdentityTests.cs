using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// A rival is only seen (multiplayer design 7.7, 15.5; plan R3W-29): the same race save is written with no
    /// rival on this PC and with a cache full of them whose every file was opened and played over, and every byte of the
    /// save, the timeline the walk works out and the player's pools are the same.
    /// </summary>
    [Collection("Sequential")]
    public class RivalIsolationByteIdentityTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string raceDir = Path.Combine(Path.GetTempPath(), "parsek-rival-isolation-" + Guid.NewGuid().ToString("N"));
        private readonly GameScenes originalScene = HighLogic.LoadedScene;
        private const double Day = 21549.425183089825;
        private int flagsPlanted;

        public RivalIsolationByteIdentityTests()
        {
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            SaveWriterDriver.ResetAllStores();
            RaceFreeze.ResetForTesting();
            RaceGate.Apply(new RaceGateDecision(RaceSessionTests.Link(), false, "race"), out _);
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.SetSpawnFlagOverrideForTesting(_ =>
            {
                flagsPlanted++;
                return true;
            });
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetFlagReplayOverridesForTesting();
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            HighLogic.LoadedScene = originalScene;
            if (Directory.Exists(raceDir))
                Directory.Delete(raceDir, true);
        }

        // ------------------------------------------------------------------ the rivals

        private static RacePlayerBuilder[] Rivals()
        {
            return RaceFixtureFolders.All["rival-station"]().Players.Concat(RaceFixtureFolders.All["three-rivals"]().Players.Skip(1)).ToArray();
        }

        /// <summary>A rival whose save is a copy of this player's: his flights carry the ids of the own ones.</summary>
        private static RacePlayerBuilder Twin()
        {
            return new RaceFolderBuilder().Player("Twin")
                .Fly(RaceFolderBuilder.Flight(SaveWriterDriver.RootId, 100, 5000, "Not Mine")
                    .WithTerminalState((int)TerminalState.Orbiting).WithTerminalOrbit("Kerbin", 700000, 0.01, 5, 0, 0, 0.2, 5000))
                .Fly(RaceFolderBuilder.Flight(SaveWriterDriver.RoverId, 100, 5000, "Not Mine Either"))
                .Share("2026-12-22T19:20:00Z").Says(s =>
                {
                    s.Leftovers.Clear();
                    s.Leftovers.Add(new StandingLeftover { RecordingId = SaveWriterDriver.RootId, FromUT = 5000, TypeName = "Ship" });
                    s.Flags.Clear();
                    s.Flags.Add(new StandingFlag
                    {
                        RecordingId = SaveWriterDriver.RoverId, SiteName = "Hill", PlacedBy = SaveWriterDriver.Pilot, Plaque = "Mine", FlagUrl = "",
                        BodyName = "Mun", Latitude = 1.0, Longitude = 2.0, Rotation = new[] { 0.0, 0.0, 0.0, 1.0 }, UT = 200.0,
                    });
                });
        }

        /// <summary>What a flight scene does with the rivals that needs no running game, at many dates.</summary>
        private RivalStore PlayOver(RaceRuntime race)
        {
            race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
            RivalStore store = race.Rivals;
            foreach (RivalFlight flight in store.Flights)
                Assert.True(RivalFlightLoader.TryLoadPayload(flight, store.PathsOf(flight), RivalFlightFlattenTests.Body, name => true, out string reason),
                    flight.RecordingId + ": " + reason);
            var places = new RivalPlaces(store, RivalFlightFlattenTests.Body);
            var flags = new TrajectoryPlaybackFlags[places.Flights.Count];
            var verdicts = new RivalLaneVerdict[places.Flights.Count];
            int played = 0, onMap = 0, standing = 0, again = 0;
            foreach (double ut in store.Flights.SelectMany(f => new[] { f.StartUT, 0.5 * (f.StartUT + f.FlightEndUT), f.FlightEndUT, f.FlightEndUT + 100.0 })
                .Concat(store.Flags.Select(f => f.FromUT)).Concat(store.LoopShips.SelectMany(l => new[] { 1, 2, 50 }.Select(n => l.At(0).StartUT + n * Day + 300)))
                .Distinct().OrderBy(ut => ut))
            {
                foreach (RivalLoopShip ship in store.LoopShips)
                    places.Tick(ut, 60.0, (slot, before) => { });
                RivalLaneFrame.ComputeFlags(places.Flights, ut, 60.0, race.IsRivalShown, flags, verdicts);
                played += verdicts.Count(v => v == RivalLaneVerdict.Play);
                again += verdicts.Skip(store.Flights.Count).Count(v => v == RivalLaneVerdict.Play);
                foreach (RivalFlight flight in places.Flights)
                {
                    int sample = 0;
                    if (RivalMapPresence.Decide(flight, ut, true, ref sample).PlaceKind != default(RivalMapKind))
                        onMap++;
                }
                standing += store.Flags.Count(f => f.StandsAt(ut));
            }
            race.SceneExit();
            Assert.True(again > 0 || store.LoopShips.Count == 0, "no loop flew");
            // Not one of them, and the comparison would prove nothing.
            Assert.True(played > 0 && onMap > 0 && standing > 0, "played " + played + ", on the map " + onMap + ", flags " + standing);
            return store;
        }

        // ------------------------------------------------------------------ the own game

        /// <summary>The save after a scene with these rivals and the walk of the timeline, with what the walk worked out.</summary>
        private string SaveWith(RacePlayerBuilder[] rivals, Action alsoDo = null)
        {
            if (Directory.Exists(raceDir))
                Directory.Delete(raceDir, true);
            Directory.CreateDirectory(raceDir);
            var folder = new RaceFolder(raceDir);
            if (rivals.Length > 0)
                new RivalCacheBuilder(rivals).WriteTo(folder);
            string cache = SaveWriterDriver.SaveFolderText(raceDir);
            string pools = null;
            string save = SaveWriterDriver.Run(_ =>
            {
                RaceRuntime race = RaceSession.Open(RaceSessionTests.Link(), folder).Runtime;
                if (rivals.Length > 0)
                    PlayOver(race);
                else
                {
                    race.SceneReady(GameScenes.FLIGHT, RivalFlightFlattenTests.Body);
                    Assert.Empty(race.Rivals.Flights);
                    race.SceneExit();
                }
                alsoDo?.Invoke();
                LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(SaveWriterDriver.SaveUT, "rival-isolation");
                pools = string.Format(CultureInfo.InvariantCulture, "funds={0:R} science={1:R} reputation={2:R} own={3} rows={4}",
                    LedgerOrchestrator.Funds.GetRunningBalance(), LedgerOrchestrator.Science.GetRunningScience(),
                    LedgerOrchestrator.Reputation.GetRunningRep(), string.Join(",", EffectiveState.ComputeERS().Select(r => r.RecordingId)),
                    string.Join(",", EffectiveState.ComputeELS().Select(a => a.ActionId)));
            }).Second;
            Assert.Equal(cache, SaveWriterDriver.SaveFolderText(raceDir));
            return pools + "\n" + save;
        }

        private static void AssertSame(string expected, string actual)
        {
            string[] a = expected.Split('\n'), b = actual.Split('\n');
            for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
                Assert.True(a[i] == b[i], "line " + (i + 1) + ": '" + a[i] + "' without rivals, '" + b[i] + "' with them");
            Assert.Equal(expected, actual);
        }

        // ------------------------------------------------------------------ the cases

        [Fact]
        public void ThreeRivalsWithAStationALanderAndAFlag_ChangeNoByteOfTheSave()
        {
            RacePlayerBuilder[] rivals = Rivals();
            string alone = SaveWith(new RacePlayerBuilder[0]);
            logLines.Clear();

            string withRivals = SaveWith(rivals);

            Assert.Matches(@"\[RivalStore\] built rivals=3 flights=[1-9][0-9]* unplayable=0 .* leftovers=[1-9][0-9]* flags=[1-9][0-9]* loopShips=1",
                Assert.Single(logLines, l => l.Contains("[RivalStore] built ")));
            AssertSame(alone, withRivals);
            Assert.Equal(0, flagsPlanted);
        }

        [Fact]
        public void ARivalWithTheOwnRecordingsIds_ChangesNoByteOfTheSave()
        {
            RacePlayerBuilder[] rivals = { Twin() };
            string alone = SaveWith(new RacePlayerBuilder[0]);

            AssertSame(alone, SaveWith(rivals));

            Assert.Equal(0, flagsPlanted);
        }

        /// <summary>The comparison sees what it is there for: one rival's flight among the own recordings.</summary>
        [Fact]
        public void ARivalsFlightAmongTheOwn_WouldBeSeen()
        {
            RacePlayerBuilder[] rivals = Rivals();
            string alone = SaveWith(new RacePlayerBuilder[0]);

            string leaked = SaveWith(rivals, () =>
            {
                var tree = new RecordingTree { Id = "ada-leaked", TreeName = "Ada", RootRecordingId = "ada-station", ActiveRecordingId = "ada-station" };
                tree.AddOrReplaceRecording(new Recording { RecordingId = "ada-station", TreeId = "ada-leaked", VesselName = "Ada Station" });
                TreeCommitService.CommitTree(tree);
            });

            Assert.NotEqual(alone.Split('\n')[0], leaked.Split('\n')[0]);
            Assert.NotEqual(alone, leaked);
        }
    }
}
