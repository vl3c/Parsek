using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What the lane RACE-6 (T-39) found where the ticks and the import meet: a flight flown before the first
    /// import, an import that a scene cut off, the board of a run with no import, and what is said in a flight.
    /// </summary>
    public partial class RaceSyncImportTests
    {
        private static FakePublicState.Flight Own(int i)
        {
            return new FakePublicState.Flight { Id = "v" + i, Tree = "t" + i };
        }

        private static void Finish(RaceSyncDriver driver)
        {
            for (int i = 0; driver.Step(); i++)
                Assert.True(i < 5000, "it does not end");
        }

        /// <summary>The seconds of a flight that has nothing else to do.</summary>
        private void Seconds(RaceSyncDriver driver, int count)
        {
            for (int i = 0; i < count; i++)
            {
                clock.AdvanceReal(TimeSpan.FromSeconds(1));
                Finish(driver);
            }
        }

        private int CopiedOut()
        {
            return store.List(Pc, "players/" + Me + "/standings").Count();
        }

        /// <summary>
        /// His flight waits for the import and the import for his flight, unless one of them goes first. He flies
        /// before the folder was ever looked at, and it is committed in the flight scene.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ANewcomerWhoFliesFirst_GetsTheRivals_AndThenHisFlightGoesOut(bool cutOff)
        {
            WriteShared();
            if (cutOff)
            {
                transport.PerStep = 1;
                RaceSyncDriver center = Begin();
                for (int i = 0; i < 4; i++)
                    center.Step();
                center.Stop();
                transport.PerStep = int.MaxValue;
            }
            RaceSyncDriver driver = Begin(inFlight: true);
            source.Flights.Add(Own(1));
            Seconds(driver, 5);
            driver.Stop();
            Assert.Equal(0, CopiedOut());

            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal("Applied 2 6/6", Said(Bo));
            Assert.Equal(1, CopiedOut());
            Assert.Equal(new[] { "v1" }, OwnMirror.Scan(folder, Me).Latest.Recordings.Select(r => r.Id));
        }

        /// <summary>The fifth player's flight is never shared, and does not keep the others' from him.</summary>
        [Fact]
        public void TheFifthPlayer_WhoHasFlown_StillGetsWhatIsNew()
        {
            race = new RaceFolderBuilder();
            foreach (string name in new[] { "Ana", "Bo", "Cy", "Dan" })
                race.Player(name).Fly(RaceFolderBuilder.Flight("f-" + name, 100, 150)).Share("2026-12-22T19:00:00Z");
            WriteShared();
            Poll();
            RaceSyncDriver driver = Begin(inFlight: true);
            source.Flights.Add(Own(1));
            Seconds(driver, 5);
            driver.Stop();
            race.Players[0].Fly(RaceFolderBuilder.Flight("a5", 500, 600)).Share("2026-12-22T19:45:00Z");
            WriteShared();
            Poll();
            Assert.Equal("Applied 2 6/6", Said(Ana));
            Assert.Equal(0, CopiedOut());
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] not shared: reason=no-seat"));
        }

        /// <summary>
        /// The Space Center's import is cut off wherever it is, a flight follows in the same game, and the player
        /// leaves it for the main menu: only the own flight is work then.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void AnImportThatASceneCutOff_DoesNotKeepLeavingBusy(int perStep)
        {
            Joined(true);
            WriteShared();
            var cutOffIn = new HashSet<int>();
            for (int frames = 1; frames < 40; frames += 3)
            {
                foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray())
                    folder.Files.Remove(path);
                StartGame();
                transport.PerStep = perStep;
                RaceSyncDriver driver = Begin();
                bool more = true;
                for (int i = 0; i < frames && more; i++)
                    more = driver.Step();
                if (more)
                    cutOffIn.Add(frames);
                driver.Stop();

                // Each scene has its own.
                transport = new FakeRaceTransport(store, Pc, folder);
                driver = Begin(inFlight: true);
                Finish(driver);
                source.Flights.Add(Own(frames));
                string[] rivals = folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray();
                int shared = CopiedOut();
                logLines.Clear();
                driver.Leave();
                Assert.Contains(logLines, l => l.Contains("left the flight: tookMs=") && l.EndsWith(" finished=True"));
                Assert.Equal(shared + 1, CopiedOut());
                Assert.Equal(rivals, folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray());
                Assert.False(transport.HasWork);
            }
            Assert.True(cutOffIn.Count > 2, "the import was never cut off");
        }

        /// <summary>Every run fills a new board, and most of them take nothing in.</summary>
        [Fact]
        public void EveryRunWithoutAnImport_HasTheRivalsOnTheBoard()
        {
            WriteShared();
            Poll();
            string[] everybody = new[] { Ana, Bo, Me }.OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Action<RaceSyncDriver, string> check = (driver, when) => Assert.True(everybody.SequenceEqual(
                driver.Board.Players.Select(p => p.PlayerId).OrderBy(p => p, StringComparer.Ordinal)), when);

            RaceSyncDriver scene = Begin(inFlight: true);
            source.Flights.Add(Own(1));
            Seconds(scene, 3);
            check(scene, "a commit in the flight");
            scene.Stop();

            // Merged later: the import waits for it.
            source.Pending = true;
            logLines.Clear();
            scene = Begin();
            Finish(scene);
            Assert.Contains(logLines, l => l.Contains("import held: reason=not-merged"));
            check(scene, "a flight that waits for its merge");
            scene.Stop();

            source.Pending = false;
            transport.Missing = true;
            scene = Begin();
            Finish(scene);
            check(scene, "a folder that is away");
            source.Flights.Add(Own(2));
            Seconds(scene, 3);
            check(scene, "a commit while the folder is away");
            scene.Leave();
        }

        /// <summary>
        /// What the code does today, and not what it should: a player who loads a quicksave in a flight reads
        /// in that flight that shared flights left the game, while the shared folder still has them
        /// (todo MP-RACE6-FINDINGS). Turn it round with the fix.
        /// </summary>
        [Fact]
        public void Today_WhatLeftTheRace_IsSaidInTheFlight_BeforeItLeft()
        {
            Joined(true);
            source.Flights.AddRange(new[] { Own(1), Own(2) });
            WriteShared();
            Poll();
            Assert.Equal(1, CopiedOut());
            source.Flights.RemoveAt(1);
            RaceSyncDriver driver = Begin(inFlight: true);
            source.Flights.Add(Own(3));
            Seconds(driver, 3);
            Assert.Equal(new[] { "1 shared flight left the game" }, messages);
            Assert.Equal(1, CopiedOut());
            driver.Stop();
        }

        /// <summary>
        /// What the code does today, and not what it should: the token does not know that a flight's files
        /// were saved, so what was held for them is not shared before the scene ends, or outside a flight before the
        /// next poll (todo MP-RACE6-FINDINGS). Turn it round with the fix.
        /// </summary>
        [Fact]
        public void Today_AFlightWhoseFilesAreSavedLater_WaitsForTheNextScene()
        {
            var flight = new Recording { RecordingId = "v1", ExplicitStartUT = 10, ExplicitEndUT = 20, FilesDirty = true };
            ulong unsaved = EffectiveState.ContentToken(new[] { flight }, new GameAction[0]);
            flight.FilesDirty = false;
            Assert.Equal(unsaved, EffectiveState.ContentToken(new[] { flight }, new GameAction[0]));

            Joined(true);
            WriteShared();
            Poll();
            RaceSyncDriver driver = Begin(inFlight: true);
            source.Held["t1"] = "files-dirty";
            source.Flights.Add(Own(1));
            Seconds(driver, 2);
            int before = Exported();
            // The game saves, as at every quicksave.
            source.Held.Clear();
            Seconds(driver, 200);
            Assert.Equal(before, Exported());
            driver.Stop();
            Poll();
            Assert.Equal(before + 1, Exported());
        }
    }
}
