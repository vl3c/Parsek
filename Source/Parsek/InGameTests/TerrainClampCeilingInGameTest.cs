using System.Collections.Generic;
using System.Globalization;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check of the height up to which a ghost is kept above the ground: no ground of any body of
    /// the install may stand above it, or a ship recorded on that ground is drawn under it (todo
    /// RESCALED-SYSTEMS-SUPPORT). The ceiling comes from the terrain's own <c>radiusMax</c>, which only
    /// the running game fills in; this reads it for bodies near and far and compares it with sampled
    /// heights. Stock's Bop has ground above 10 km, a rescaled system has more.
    /// </summary>
    public class TerrainClampCeilingInGameTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Tag = "TerrainCorrect";
        private const int StepDegrees = 5;

        [InGameTest(Category = "TerrainClearance", Scene = GameScenes.FLIGHT,
            Description = "The height up to which ghosts are kept above the ground is over the highest ground of every body of the install (todo RESCALED-SYSTEMS-SUPPORT)")]
        public void TerrainClampCeiling_IsAboveTheHighestGroundOfEveryBody()
        {
            var problems = new List<string>();
            int bodies = 0, aboveTheLeastCeiling = 0, groundAboveMaxTerrain = 0;
            foreach (CelestialBody body in FlightGlobals.Bodies)
            {
                if (body == null || body.pqsController == null)
                    continue;
                bodies++;
                double highest = double.MinValue;
                for (int lat = -85; lat <= 85; lat += StepDegrees)
                    for (int lon = -180; lon < 180; lon += StepDegrees)
                        highest = System.Math.Max(highest, body.TerrainAltitude(lat, lon, true));

                double maxTerrain = OrbitClearance.ResolveMaxTerrainAltitude(body);
                double ceiling = DistanceThresholds.GhostFlight.ResolveTerrainClampCeiling(maxTerrain);
                if (highest > DistanceThresholds.GhostFlight.TerrainClampLeastCeilingMeters)
                    aboveTheLeastCeiling++;
                if (highest > maxTerrain)
                    groundAboveMaxTerrain++;
                string line = string.Format(IC,
                    "Terrain clamp ceiling: body={0} highestSampled={1:F0}m maxTerrain={2:F0}m ceiling={3:F0}m",
                    body.name, highest, maxTerrain, ceiling);
                ParsekLog.Info(Tag, line);
                if (!(ceiling >= highest))
                    problems.Add(line);
            }
            InGameAssert.IsTrue(bodies > 0, "no body with terrain");
            InGameAssert.IsTrue(problems.Count == 0, string.Join("; ", problems.ToArray()));
            ParsekLog.Info(Tag, string.Format(IC,
                "Terrain clamp ceilings PASS: bodies={0} groundAboveLeastCeiling={1} groundAboveMaxTerrain={2}",
                bodies, aboveTheLeastCeiling, groundAboveMaxTerrain));
        }
    }
}
