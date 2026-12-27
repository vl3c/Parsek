using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step A of docs/dev/done/plans/plan-route-loop-start-choice.md (logistics D13 revised): the
    /// version-4 commit pass cuts a launched miner at its orbit, landing and ascent boundaries
    /// and every harvest window survives, whole, on the row that holds its StartUT, while the
    /// run manifest is voided on every row the cuts made.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private static RouteHarvestWindow OreWindow(string id, double startUT, double endUT, double oreGain)
        {
            return new RouteHarvestWindow
            {
                WindowId = id,
                StartUT = startUT,
                EndUT = endUT,
                StartTransportResources = new Dictionary<string, ResourceAmount>
                {
                    { "Ore", new ResourceAmount { amount = 0.0, maxAmount = 1500.0 } },
                },
                EndTransportResources = new Dictionary<string, ResourceAmount>
                {
                    { "Ore", new ResourceAmount { amount = oreGain, maxAmount = 1500.0 } },
                },
            };
        }

        /// <summary>Launch through the air, park, transfer to the Mun, land, mine in two
        /// windows (the second still drilling when the ascent burn starts), ascend to orbit
        /// and run a converter there.</summary>
        private static RecordingTree LaunchLandMineAscend()
        {
            Recording rec = Build("miner", 0,
                Atmo(120), Lko(3000), Burn(60), MunArrival(3000), Burn(60, "Mun"), MunFalling(300),
                Ground(2000, "Mun"), Burn(60, "Mun"), MunOrbit(3000));
            rec.RouteRunManifest = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint> { 1u, 2u },
                StartTransportResources = new Dictionary<string, ResourceAmount>(),
                EndTransportResources = new Dictionary<string, ResourceAmount>(),
                EndCaptured = true,
            };
            rec.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                OreWindow("ascent-fuel-cell", 50, 400, 1.0),
                OreWindow("drill-1", 6600, 7500, 300.0),
                OreWindow("drill-2", 7600, 8570, 200.0),
                OreWindow("orbit-converter", 9000, 9500, 50.0),
            };
            return Shape(rec);
        }

        // catches: the version-4 commit pass (or any pass split it drives) dropping a miner's
        // harvest windows, putting one on a row that does not hold its StartUT, duplicating
        // one across rows, clipping one that straddles a cut, or leaving the run manifest on
        // a cut row; and a second pass moving any of it.
        [Fact]
        public void Version4Pass_LaunchLandMineAscend_KeepsEachHarvestWindowWholeOnTheRowHoldingItsStart()
        {
            RecordingTree tree = CommitAtVersion4(LaunchLandMineAscend());
            var expected = LaunchLandMineAscend().Recordings.Values.Single().RouteHarvestWindows
                .ToDictionary(w => w.WindowId, w => w, StringComparer.Ordinal);

            string afterFirst = null;
            for (int pass = 1; pass <= 2; pass++)
            {
                CommittedListOptimizer.RunOptimizationPass();
                RecordingTree stored = Stored(tree.Id);
                List<Recording> rows = stored.Recordings.Values.OrderBy(r => r.StartUT).ToList();
                string summary = RowSummary(stored) + "\n" + string.Join(",", rows.Select(r =>
                    r.RecordingId + "=" + string.Join("+", (r.RouteHarvestWindows ?? new List<RouteHarvestWindow>())
                        .Select(w => w.WindowId))));
                output.WriteLine("pass " + pass + ":\n" + summary);
                if (pass == 1) afterFirst = summary;
                else Assert.Equal(afterFirst, summary);

                // The landing and the ascent are row boundaries under every version.
                Assert.True(rows.Count >= 3, "expected the miner to be cut, rows=" + rows.Count);
                Assert.All(rows, r => Assert.Null(r.RouteRunManifest));

                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rows.Count; i++)
                {
                    double rowStart = rows[i].StartUT;
                    double nextStart = i + 1 < rows.Count ? rows[i + 1].StartUT : double.PositiveInfinity;
                    foreach (RouteHarvestWindow w in rows[i].RouteHarvestWindows ?? new List<RouteHarvestWindow>())
                    {
                        Assert.True(seen.Add(w.WindowId), w.WindowId + " on two rows");
                        Assert.True(w.StartUT >= rowStart && w.StartUT < nextStart,
                            w.WindowId + " start " + w.StartUT + " outside its row [" + rowStart + "," + nextStart + ")");
                        RouteHarvestWindow original = expected[w.WindowId];
                        Assert.Equal(original.StartUT, w.StartUT);
                        Assert.Equal(original.EndUT, w.EndUT);
                    }
                }
                Assert.Equal(new SortedSet<string>(expected.Keys, StringComparer.Ordinal),
                    new SortedSet<string>(seen, StringComparer.Ordinal));

                // Both drill windows sit on the landed row, the second whole although the ascent
                // burn cut the row before it closed.
                Recording landed = rows.Single(r => r.RouteHarvestWindows != null
                    && r.RouteHarvestWindows.Any(w => w.WindowId == "drill-1"));
                Assert.Equal(SegmentEnvironment.SurfaceMobile, landed.TrackSections[0].environment);
                Assert.Contains(landed.RouteHarvestWindows, w => w.WindowId == "drill-2");
                Assert.True(landed.EndUT < 8570, "the ascent cut should fall inside drill-2, row end=" + landed.EndUT);
            }

            Assert.Contains(logLines, l => l.Contains("[Optimizer]")
                && l.Contains("Split: run manifest voided on both halves (had=1)"));
        }
    }
}
