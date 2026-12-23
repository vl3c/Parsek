using System;
using System.Collections;
using System.Globalization;
using System.IO;

namespace Parsek.InGameTests
{
    /// <summary>Scratch flight branch only, never merged (spike S1b): stock Kerbin's heights around the four
    /// places, for harness/tools/kerbin_equator_scan.py --rescore.</summary>
    public class ScratchTerrainScan
    {
        [InGameTest(Category = "ScratchTerrainScan", Scene = GameScenes.SPACECENTER, Description = "Writes the height bands.")]
        public IEnumerator Bands()
        {
            if (RaceGate.HasRaceMark)
                InGameAssert.Skip("requires a single-player save");
            string dir = Path.Combine(KSPUtil.ApplicationRootPath, "TerrainBands");
            Directory.CreateDirectory(dir);
            yield return Band(dir, "stock", -74.64, 1.3);
            yield return Band(dir, "site1", 105.36, 4.8);
            yield return Band(dir, "site2", 15.36, 4.8);
            yield return Band(dir, "site3", -164.64, 4.8);
        }

        private static IEnumerator Band(string dir, string name, double centre, double half)
        {
            const double step = 0.004, latHalf = 1.3, centreLat = -0.074;
            CelestialBody world = FlightGlobals.GetHomeBody();
            PQS terrain = world.pqsController;
            int rows = (int)Math.Round(2 * latHalf / step) + 1, columns = (int)Math.Round(2 * half / step) + 1;
            double lat0 = centreLat - latHalf, lon0 = centre - half;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            double min = double.MaxValue, max = double.MinValue;
            using (var file = new BinaryWriter(File.Create(Path.Combine(dir, "band_" + name + ".f32"))))
            {
                file.Write(System.Text.Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture,
                    "{0:R} {1:R} {2:R} {3} {4}\n", lat0, lon0, step, rows, columns)));
                long last = 0;
                for (int row = 0; row < rows; row++)
                {
                    for (int column = 0; column < columns; column++)
                    {
                        double h = terrain.GetSurfaceHeight(
                            world.GetRelSurfaceNVector(lat0 + row * step, lon0 + column * step)) - world.Radius;
                        min = Math.Min(min, h);
                        max = Math.Max(max, h);
                        file.Write((float)h);
                    }
                    if (clock.ElapsedMilliseconds - last > 200)
                    {
                        last = clock.ElapsedMilliseconds;
                        yield return null;
                    }
                }
            }
            ParsekLog.Info("ScratchScan", string.Format(CultureInfo.InvariantCulture,
                "band {0}: rows={1} columns={2} min={3:F1} max={4:F1} seconds={5:F1}", name, rows, columns, min, max,
                clock.ElapsedMilliseconds / 1000.0));
        }
    }
}
