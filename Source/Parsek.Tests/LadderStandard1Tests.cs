using System;
using System.Collections.Generic;
using System.Linq;
using KSPAchievements;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The ladder <c>standard-1</c> as data (multiplayer R4-02, design 7.9).</summary>
    public class LadderStandard1Tests
    {
        // Points per step: flyby, orbit, landing, kerbal, return from orbit, return from the surface.
        // Once a game can name standard-1, its points are that game's for good: a retune is a new ladder id.
        private const string Golden = @"
            Mun     1 2  3 1 2  4
            Minmus  1 2  3 1 2  4
            Moho    3 6  9 3 6 12
            Eve     2 4  6 2 4 24
            Gilly   2 4  6 2 4  8
            Duna    2 4  6 2 4  8
            Ike     2 4  6 2 4  8
            Dres    3 6  9 3 6 12
            Jool    3 6  - - 6  -
            Laythe  3 6  9 3 6 12
            Vall    3 6  9 3 6 12
            Tylo    3 6  9 3 6 12
            Bop     3 6  9 3 6 12
            Pol     3 6  9 3 6 12
            Eeloo   4 8 12 4 8 16";

        private static readonly string[] Steps =
        {
            "Flyby", "Orbit", "Landing Splashdown", "SurfaceEVA FlagPlant", "ReturnFromOrbit", "ReturnFromSurface",
        };

        [Fact]
        public void TheTable()
        {
            var expected = new List<string> { "ReachedSpace = 1", "Kerbin/Orbit = 1" };
            foreach (string line in Golden.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] cells = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int step = 1; step < cells.Length; step++)
                    if (cells[step] != "-")
                        expected.Add(string.Join(" ", Steps[step - 1].Split(' ').Select(s => cells[0] + "/" + s)) + " = " + cells[step]);
            }
            Assert.Equal(expected, LadderStandard1.Rows.Select(r => string.Join(" ", r.StockIds) + " = " + r.Points));
            Assert.Equal(89, LadderStandard1.Rows.Count);
            Assert.Equal(488, LadderStandard1.Rows.Sum(r => r.Points));
        }

        [Fact]
        public void EachStockId_IsInOneRow_AndEachRowIsNamedByItsFirst()
        {
            List<string> ids = LadderStandard1.Rows.SelectMany(r => r.StockIds).ToList();
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
            Assert.All(LadderStandard1.Rows, r => Assert.Equal(r.StockIds[0], r.Id));
            Assert.All(LadderStandard1.Rows, r => Assert.True(r.Points > 0));
        }

        /// <summary>
        /// The ids against stock's own node classes: the class gives the text after the body, and a
        /// <c>body</c> field is what makes the ledger put the body before it.
        /// </summary>
        [Fact]
        public void EachStep_IsAnIdOfAStockNode_AsTheLedgerSpellsIt()
        {
            var nodes = new ProgressNode[]
            {
                new CelestialBodyFlyby(null), new CelestialBodyOrbit(null), new CelestialBodyLanding(null),
                new CelestialBodySplashdown(null), new SurfaceEVA(null), new FlagPlant(null),
                new CelestialBodyReturn(null, ReturnFrom.Orbit), new CelestialBodyReturn(null, ReturnFrom.Surface),
            };
            Assert.All(nodes, n => Assert.NotNull(GameStateRecorder.FindProgressNodeBodyField(n.GetType())));
            Assert.Equal(nodes.Select(n => n.Id).OrderBy(s => s, StringComparer.Ordinal),
                LadderStandard1.Rows.SelectMany(r => r.StockIds).Where(id => id.Contains("/"))
                    .Select(id => id.Substring(id.IndexOf('/') + 1)).Distinct().OrderBy(s => s, StringComparer.Ordinal));

            Assert.Equal("ReachedSpace", GameStateRecorder.QualifyMilestoneId(new ReachSpace()));
            Assert.Equal("ReachedSpace", LadderStandard1.Rows.Single(r => !r.Id.Contains("/")).Id);
        }

        [Fact]
        public void NoRowIsARecordThatRepeats()
        {
            Assert.All(LadderStandard1.Rows.SelectMany(r => r.StockIds),
                id => Assert.False(MilestonesModule.IsRepeatableWorldRecordMilestone(id)));
        }

        [Fact]
        public void OnlyTheShippedLadderIsKnown()
        {
            Assert.True(RaceLadder.IsKnown("standard-1"));
            foreach (string other in new[] { "standard-2", "Standard-1", "", null })
                Assert.False(RaceLadder.IsKnown(other));
        }

        [Fact]
        public void EveryStockIdFindsItsRow()
        {
            RaceLadder ladder;
            int row;
            Assert.True(RaceLadder.TryGet("standard-1", out ladder));
            Assert.Same(LadderStandard1.Rows, ladder.Rows);
            for (int i = 0; i < ladder.Rows.Count; i++)
            {
                Assert.All(ladder.Rows[i].StockIds, id => Assert.True(ladder.TryGetRow(id, out row) && row == i));
                Assert.Equal(ladder.Rows[i].Id == "ReachedSpace" ? null : ladder.Rows[i].Id.Split('/')[0], RaceLadder.BodyOf(ladder.Rows[i].Id));
            }
            Assert.False(ladder.TryGetRow("Mun/landing", out row));
        }
    }
}
