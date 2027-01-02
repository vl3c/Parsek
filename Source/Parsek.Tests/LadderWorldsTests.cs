using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The steps of the planets a planet mod adds (design 7.9, R7-17).</summary>
    [Collection("Sequential")]
    public class LadderWorldsTests : IDisposable
    {
        public LadderWorldsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RaceContentTables.ResetGamesForTesting();
        }

        public void Dispose()
        {
            RaceContentTables.ResetGamesForTesting();
            RaceContentTables.ExtraForTesting = null;
            ParsekLog.ResetTestOverrides();
        }

        internal static void Add(RaceContentSeen seen, RaceWorldReading world, string name, string parent, double orbit, float recovery, double air = 0,
            string ground = "0123456789abcdef")
        {
            seen.Bodies[name] = RaceContentTable.BodyValues(8, 1, 5, 5, 6, 5, recovery);
            world.Planets[name] = new[] { 280000, 0.3, 57906, air, 1, 0, orbit, 0.03, 9.4 };
            world.Places[name] = new RacePlanetPlace { Parent = parent, Terrain = ground };
        }

        /// <summary>A sun, Kerbin and the Mun, a gas giant with two moons, one of them with air, and an Eeloo that is one more.</summary>
        internal static RaceWorldReading Outer(RaceContentSeen seen)
        {
            RaceWorldReading world = SyntheticRaceContent.World();
            Add(seen, world, "Tekto", "Sarnus", 97355304, 8, 95000);
            Add(seen, world, "Hale", "Sarnus", 10488231, 8);
            Add(seen, world, "Sarnus", "Sun", 125798522368, 7, 580000, RacePlanetPlace.NoGround);
            Add(seen, world, "Eeloo", "Sarnus", 19105978, 8);
            Add(seen, world, "Sun", "", 0, 4, 600000, RacePlanetPlace.NoGround);
            return world;
        }

        internal static RaceContentTable Table(RaceContentSeen seen, RaceWorldReading world)
        {
            byte[] bytes = RaceGameTable.Build(SyntheticRaceContent.Table(), seen, world,
                new[] { new RaceGameMod { FolderName = "OPM", Title = "Outer Planets Mod", Version = "2.2.12" } });
            RaceContentTable table;
            string reason, id = RaceGameTable.IdOf(bytes);
            Assert.True(RaceContentTables.AddGame(id, bytes, out reason), reason);
            Assert.True(RaceContentTables.TryGet(id, out table));
            return table;
        }

        private static string Text(IEnumerable<LadderMilestone> rows) => string.Join(" ", rows.Select(r => r.Id + "=" + r.Points));

        [Fact]
        public void EachAddedPlanet_HasStocksStepsAndStocksPay()
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceContentTable table = Table(seen, Outer(seen));
            List<LadderMilestone> rows = LadderWorlds.Rows(table);
            // Sarnus first, then its moons from the inside; not the sun, and not Eeloo, which has its rows.
            Assert.Equal(new[] { "Sarnus", "Hale", "Tekto" }, rows.Select(r => RaceLadder.BodyOf(r.Id)).Distinct());
            // At 7: 20 * 2.8 and 19.2 * 2.8. A gas giant has nothing to stand on.
            Assert.Equal("Sarnus/Flyby=56 Sarnus/Orbit=54 Sarnus/ReturnFromOrbit=54", Text(rows.Where(r => r.Id.StartsWith("Sarnus/", StringComparison.Ordinal))));
            Assert.Equal("Hale/Flyby=62 Hale/Orbit=60 Hale/Landing=74 Hale/SurfaceEVA=30 Hale/ReturnFromOrbit=60 Hale/ReturnFromSurface=74",
                Text(rows.Where(r => r.Id.StartsWith("Hale/", StringComparison.Ordinal))));
            Assert.Equal(112, rows.Single(r => r.Id == "Tekto/ReturnFromSurface").Points);
        }

        /// <summary>The same sums as the rows of KSP's own planets, which were held to what careers were paid.</summary>
        [Fact]
        public void KspsOwnPlanets_WouldGetTheRowsTheyHave()
        {
            Dictionary<string, float> recovery = LadderStandard1Tests.RecoveryValues.ToDictionary(r => r.Key, r => (float)r.Value);
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceWorldReading world = SyntheticRaceContent.World();
            RaceContentTable shipped;
            Assert.True(RaceContentTables.TryGet(RaceContentTables.CurrentId, out shipped));
            foreach (string planet in RacePlanetPlace.Stock.Keys.Where(p => p != "Sun" && p != "Kerbin"))
            {
                Add(seen, world, planet + "2", "Sun", 1, recovery[planet], shipped.World.Planets[planet][3], RacePlanetPlace.Stock[planet].Terrain);
                string own = Text(LadderStandard1.Rows.Where(r => r.Id.StartsWith(planet + "/", StringComparison.Ordinal) && IsAStep(r)));
                List<LadderMilestone> rows = LadderWorlds.Rows(Table(seen, world));
                Assert.Equal(own, Text(rows).Replace(planet + "2/", planet + "/"));
                world.Planets.Remove(planet + "2");
                world.Places.Remove(planet + "2");
            }
        }

        /// <summary>The game's planets are the creator's, but for Kerbin; one that was not read whole is left out.</summary>
        [Fact]
        public void TheGamesPlanets_AreTheCreatorsButForKerbin()
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceWorldReading world = Outer(seen);
            double[] kerbin = SyntheticRaceContent.World().Planets["Kerbin"];
            world.Planets["Kerbin"] = kerbin.Select((v, i) => i == 0 ? v * 2.5 : v).ToArray();
            world.Planets["Mun"] = world.Planets["Mun"].Select((v, i) => i == 0 ? 123456 : v).ToArray();
            seen.Bodies.Remove("Hale");
            world.Places.Remove("Tekto");
            RaceContentTable table = Table(seen, world);
            Assert.Equal(kerbin[0], table.World.Planets["Kerbin"][0]);
            Assert.Equal(123456, table.World.Planets["Mun"][0]);
            Assert.Equal("Sarnus", table.World.Places["Eeloo"].Parent);
            Assert.Equal(new[] { "Eeloo", "Kerbin", "Mun", "Sarnus", "Sun" }, table.World.Planets.Keys.OrderBy(k => k, StringComparer.Ordinal));
        }

        private static bool IsAStep(LadderMilestone row) => row.StockIds.Count > 0 && row.StockIds[0] == row.Id;

        [Fact]
        public void ThatLadder_IsTheGamesAlone()
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceContentTable table = Table(seen, Outer(seen));
            RaceLadder standard, ladder, again;
            Assert.True(RaceLadder.TryGet(RaceFormat.LadderStandard1, out standard));
            var race = new RaceManifest { LadderId = RaceFormat.LadderStandard1, ContentTableId = table.Id };
            Assert.True(RaceLadder.TryGet(race, out ladder));
            Assert.Equal(standard.Rows.Count + 3 + 6 + 6, ladder.Rows.Count);
            // Behind the others, whose places in the board stay.
            Assert.Equal(standard.Rows, ladder.Rows.Take(standard.Rows.Count));
            int row;
            Assert.True(ladder.TryGetRow("Tekto/Landing", out row));
            Assert.False(standard.TryGetRow("Tekto/Landing", out row));
            Assert.True(RaceLadder.TryGet(race, out again));
            Assert.Same(ladder, again);

            // A game without a planet mod, and one whose table is not here.
            race.ContentTableId = RaceContentTables.CurrentId;
            Assert.True(RaceLadder.TryGet(race, out again));
            Assert.Same(standard, again);
            race.ContentTableId = "game-0000000000000000";
            Assert.True(RaceLadder.TryGet(race, out again));
            Assert.Same(standard, again);
            race.LadderId = "other";
            Assert.False(RaceLadder.TryGet(race, out again));
        }

        /// <summary>The table is another player's file.</summary>
        [Fact]
        public void PlanetsThatGoAroundEachOther_AndWildValues_MakeOrdinaryRows()
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceWorldReading world = SyntheticRaceContent.World();
            Add(seen, world, "A", "B", 1, float.MaxValue);
            Add(seen, world, "B", "A", 1, -5);
            Add(seen, world, "C", "C", 1, 0);
            Add(seen, world, "D", "Nowhere", 1, 1);
            List<LadderMilestone> rows = LadderWorlds.Rows(Table(seen, world));
            Assert.Equal(new[] { "A", "B", "C", "D" }, rows.Select(r => RaceLadder.BodyOf(r.Id)).Distinct());
            Assert.All(rows, r => Assert.InRange(r.Points, 1, 20000));
            Assert.Equal(20, rows.Single(r => r.Id == "B/Flyby").Points);
        }
    }
}
