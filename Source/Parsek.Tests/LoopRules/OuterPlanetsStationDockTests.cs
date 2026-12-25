using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Whether the live station of another planet is where a launch meets it. A flight kept in one recording is not drawn for
    /// the last 150 s before that dock, so the matrix has no miss to read there and names only the unseen ship. Its last
    /// orbit is drawn, 1000 m from the station as recorded, so the place is read on that.
    /// </summary>
    [Collection("Sequential")]
    public class OuterPlanetsStationDockTests : IDisposable
    {
        private const double SecondsBefore = 175.0, RecordedMeters = 1000.0;
        private readonly ITestOutputHelper output;

        public OuterPlanetsStationDockTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // How far from its recorded place beside the live station the ship is, at each of the first docks.
        private double[] Misses(string preset, bool route)
        {
            LoopFlight.ResetStores();
            using (LoopWorld world = ForgedSave.World(preset))
            {
                ForgedFlight made = ForgedSave.Flight(preset, world);
                LoopFlight f = ForgedFlights.Play(world, made, route);
                Assert.True(f.Refusal == null, f.Refusal);
                List<AuditRow> docks = RuleAudit.Run(f, 4).Of(LoopEventKind.Dock).ToList();
                uint station = made.Stations.Last().Pid;
                docks = docks.Where(d => d.Event.StationPid == station).ToList();
                Assert.Equal(4, docks.Count);
                var probe = new ReplayProbe(f);
                double[] misses = docks.Select(d =>
                {
                    ProbeGhost ship = probe.Flight(d.LiveUT - SecondsBefore).First(g => g.Placed);
                    return Math.Abs((ship.Pos - world.StationPos(station, d.LiveUT - SecondsBefore)).magnitude - RecordedMeters);
                }).ToArray();
                output.WriteLine(preset + (route ? " route: " : " loop: ") + string.Join(" ", misses.Select(m => m.ToString("G4"))));
                return misses;
            }
        }

        // Lane OPM-3 flies the first, FFL-34 the last.
        [Theory]
        [InlineData("forged-opm-kerbin-ground-sarnus-station")]
        [InlineData("forged-opm-kerbin-ground-urlum-station")]
        [InlineData("forged-kerbin-ground-duna-station")]
        [InlineData("forged-opm-jool-station-sarnus-station")]
        [InlineData("forged-opm-kerbin-station-sarnus-station")]
        [InlineData("forged-kerbin-station-duna-station")]
        public void TheStationIsThere_OnEveryLaunch(string preset)
        {
            foreach (bool route in new[] { false, true })
                Assert.All(Misses(preset, route), m => Assert.InRange(m, 0.0, 5.0));
        }
    }
}
