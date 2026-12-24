using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The map's plain marker held to the ship of the flight scene over every row of the matrices, as a loop and
    /// as a route, on a launch that no longer stands where it was flown: the marker reads the committed recording and the
    /// flight the trajectory the launch in the air draws, so each turn, aim and lap the one takes the other has to take too.
    /// </summary>
    [Collection("Sequential")]
    public class MarkerMatrixTests : IDisposable
    {
        private const int Instants = 60;
        private const double OffMetres = 1000.0;

        private static IEnumerable<MatrixRow> AllRows
            => SituationMatrixTests.AllRows.Concat(ForgedMatrixTests.AllRows).Concat(OuterPlanetsMatrixTests.AllRows)
                // One loop there starts its next copy before the last has landed: LiveAt needs a clock that only goes up.
                .Concat(MinorPlanetsMatrixTests.Rows.Where(r => r.Name != "crokslev-tilted-orbit-landing"))
                .Where(r => r.Refusal == null);

        public static IEnumerable<object[]> Keys => AllRows.Select(r => new object[] { r.Key });

        public MarkerMatrixTests() => LoopFlight.ResetProduct();

        public void Dispose() => LoopFlight.ResetProduct();

        // Beside a live station the ship is drawn from where that station is now, and on an approach the map
        // moves it by its own rule (ResolveStationApproachMapUT), so those places are left out.
        // catches: a marker on the recorded path of a coast that is aimed again (up to 1.7e8 km off), on a copy
        // read with another launch's aim, or on a relative stretch that the drawn piece reads over the ground.
        [Theory]
        [MemberData(nameof(Keys))]
        public void TheMarker_StandsWithTheShip(string key)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            using (LoopWorld world = MinorPlanetsFlights.Names.Contains(row.Name) ? MinorPlanetsTable.World()
                : OuterPlanetsFlights.Names.Contains(row.Name) ? OuterPlanetsTable.World() : LoopWorld.Stock())
            {
                LoopFlight f = row.Load(world);
                if (f.Refusal != null)
                    return;
                var probe = new ReplayProbe(f);
                LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
                bool overlaps = GhostPlaybackLogic.UnitMemberOverlaps(f.Unit);
                int both = 0, beside = 0;
                double worst = 0.0;
                string where = "";
                double lo0 = launch.UT + 1e-3;
                foreach (double ut in Recorded(f))
                {
                    double live = lo0 = LiveAt(f.Unit, ut, lo0, launch.EndUT - 1e-3);
                    foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Placed))
                    {
                        if (g.Beside != 0u || g.Approach != StationApproachStretch.None)
                        {
                            beside++;
                            continue;
                        }
                        ProbeGhost m;
                        if (g.NextCopy || overlaps)
                            m = probe.Marker(g, live);
                        else if (!probe.Map(g.Member, live, out m))
                            continue;
                        if (!m.Placed)
                            continue;
                        both++;
                        double off = (m.Pos - g.Pos).magnitude;
                        if (off <= worst)
                            continue;
                        worst = off;
                        where = FormattableString.Invariant(
                            $"member {g.Member} launch {g.Cycle} live {live:R} replay {g.ReplayUT:R} map {m.ReplayUT:R} {g.Body}/{m.Body}");
                    }
                }
                Assert.True(both > 0 || beside > 0, "nothing compared");
                Assert.True(worst < OffMetres, FormattableString.Invariant($"{worst:G6} m off: {where}"));
            }
        }

        // Recorded instants of every member's sections, their ends included, evenly thinned.
        private static List<double> Recorded(LoopFlight f)
        {
            var uts = new SortedSet<double>();
            foreach (int i in f.Unit.MemberIndices)
                foreach (TrackSection s in f.Committed[i].TrackSections ?? new List<TrackSection>())
                    foreach (double at in new[] { 0.001, 0.3, 0.6, 0.999 })
                        uts.Add(s.startUT + at * (s.endUT - s.startUT));
            List<double> all = uts.ToList();
            return all.Count <= Instants ? all : Enumerable.Range(0, Instants).Select(k => all[(int)((k + 0.5) * all.Count / Instants)]).ToList();
        }

        /// <summary>The live time at which the launch replays <paramref name="ut"/>.</summary>
        private static double LiveAt(GhostPlaybackLogic.LoopUnit unit, double ut, double lo, double hi)
        {
            for (int k = 0; k < 60; k++)
            {
                double mid = 0.5 * (lo + hi);
                if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, mid, out double head, out _) || head < ut)
                    lo = mid;
                else
                    hi = mid;
            }
            return hi;
        }
    }
}
