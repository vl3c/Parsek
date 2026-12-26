using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The owner's ruling of 2026-12-26 over the rows of the matrices: from the moment a ship of the flight is there, it is drawn
    /// until the launch is over, with no gap (docs/dev/route-and-loop-rules.md, "The ship is always drawn"). One that was
    /// destroyed, recovered, docked or boarded is drawn until then. The moments between two recordings, too short for the
    /// instants read here, are asked for by <see cref="SeamHoldMatrixTests.Check"/>.
    /// </summary>
    [Collection("Sequential")]
    public class AlwaysDrawnTests : IDisposable
    {
        private const int Instants = 60;

        private static IEnumerable<MatrixRow> AllRows
            => SituationMatrixTests.AllRows.Concat(ProbesToJoolMatrixTests.Rows).Concat(ForgedMatrixTests.AllRows).Concat(OuterPlanetsMatrixTests.AllRows)
                .Where(r => r.Refusal == null);

        public static IEnumerable<object[]> Keys => AllRows.Select(r => new object[] { r.Key });

        private readonly ITestOutputHelper output;

        public AlwaysDrawnTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose() => LoopFlight.ResetProduct();

        [Theory]
        [MemberData(nameof(Keys))]
        public void EveryShip_IsDrawnUntilTheLaunchIsOver(string key)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            using (LoopWorld world = OuterPlanetsFlights.Names.Contains(row.Name) ? OuterPlanetsTable.World() : LoopWorld.Stock())
            {
                LoopFlight f = row.Load(world);
                if (f.Refusal != null)
                    return;
                List<string> gaps = Gaps(f);
                SeamHoldMatrixTests.Check(f, gaps);
                Assert.True(gaps.Count == 0, string.Join("\n", gaps));
            }
        }

        // The recording of the ship that leaves the station round Duna ends 45 s after the undock, beside the station, which is
        // 5.7 to 9.7 km off its recorded place: the ship went that far aside in one frame there (lane LP-17).
        [Fact]
        public void AShipDrawnOnFromBesideItsStation_IsOnItsOwnPathByThen()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = AllRows.Single(r => r.Name == "ike-station-recorded" && r.Mode == MatrixRow.Loop).Load(world);
                int ship = f.Committed.FindIndex(r => r.RecordingId == "1331a21bddfb49418be6ebec99dabf98");
                double endUT = f.Committed[ship].EndUT;
                var probe = new ReplayProbe(f);
                foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
                {
                    double live = LandingCompanionTests.LiveAt(f, launch.Cycle, endUT);
                    Vector3d Drawn(double at)
                    {
                        ProbeGhost g = probe.Flight(at).Single(s => s.Member == ship && s.Cycle == launch.Cycle);
                        Assert.True(g.Placed, g.Reason);
                        output.WriteLine(FormattableString.Invariant($"launch {launch.Cycle}: replay {g.ReplayUT - endUT:F3} beside={g.Beside}"));
                        return g.Pos - world.BodyPos(g.Body, at);
                    }
                    double step = (Drawn(live + 0.05) - Drawn(live - 0.05)).magnitude; // 74 m of flight
                    Assert.True(step < 200.0, FormattableString.Invariant($"launch {launch.Cycle}: {step:F0} m in 0.1 s"));
                }
            }
        }

        private static List<string> Gaps(LoopFlight f)
        {
            var probe = new ReplayProbe(f);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
            var units = f.Units.UnitsByOwner.Values.ToList();
            bool IsMember(int i) => units.Exists(u => u.MemberIndices.Contains(i));
            var indexById = new Dictionary<string, int>();
            for (int i = 0; i < f.Committed.Count; i++)
                indexById[f.Committed[i].RecordingId] = i;
            List<List<int>> ships = MissionThroughLineBuilder.Build(MissionStructureBuilder.Build(f.Tree)).ByHeadId.Values
                .Select(line => line.MemberLegIds.Where(id => id != null && indexById.ContainsKey(id)).Select(id => indexById[id])
                    .Where(i => IsMember(i) && !f.Committed[i].IsDebris).OrderBy(i => f.Committed[i].StartUT).ToList())
                .Where(s => s.Count > 0).ToList();
            var lives = Enumerable.Range(0, Instants).Select(k => launch.UT + 1e-3 + (launch.EndUT - launch.UT - 2e-3) * k / (Instants - 1)).ToList();
            var gaps = new List<string>();
            List<HashSet<int>> drawn = lives.ConvertAll(live =>
            {
                List<ProbeGhost> now = probe.Flight(live).Where(g => g.Placed && g.Cycle == launch.Cycle).ToList();
                gaps.AddRange(now.Where(g => !IsOnTheSameOrbitOnTheMap(f, probe, g, live)).Select(g => FormattableString.Invariant(
                    $"{f.Committed[g.Member].VesselName} row {g.Member}: another orbit on the map {live - launch.UT:F0} s after the launch")));
                return new HashSet<int>(now.Select(g => g.Member));
            });
            int last = drawn.FindLastIndex(d => ships.Exists(s => s.Exists(d.Contains)));
            List<(uint Pid, string Guid)> stations = MissionLoopUnitBuilder.StationsOfOtherMissions(f.Trip(), f.Tree, f.Windows(), f.Committed);
            foreach (GhostPlaybackLogic.LoopUnit unit in units)
                for (LoopStationApproachPlan plan = unit.StationApproach; plan != null; plan = plan.Next)
                    stations.Add((plan.StationPid, plan.StationGuid));
            bool IsStation(int i) => stations.Exists(s => MissionPeriodicity.IsSameAnchorIdentity(
                s.Pid, s.Guid, f.Committed[i].VesselPersistentId, f.Committed[i].RecordedVesselGuid));
            // A station of the world is there itself: a ship that docks with one is drawn until it does.
            foreach (List<int> ship in ships.Select(line => line.TakeWhile(i => !IsStation(i)).ToList()).Where(line => line.Count > 0))
            {
                Recording end = f.Committed[ship[ship.Count - 1]];
                TerminalState? t = end.TerminalStateValue;
                bool fliesOn = t == TerminalState.Orbiting || t == TerminalState.SubOrbital || t == TerminalState.Landed || t == TerminalState.Splashed;
                int from = drawn.FindIndex(d => ship.Exists(d.Contains)), to = fliesOn ? last : drawn.FindLastIndex(d => ship.Exists(d.Contains));
                if (from < 0)
                    continue;
                List<int> none = Enumerable.Range(from, Math.Max(0, to - from + 1)).Where(k => !ship.Exists(drawn[k].Contains)).ToList();
                if (none.Count > 0)
                    gaps.Add(FormattableString.Invariant($"{end.VesselName} pid {end.VesselPersistentId}: not drawn at {none.Count} of {to - from + 1} instants, first {lives[none[0]] - launch.UT:F0} s after the launch, last piece ends {t}, rows {string.Join(",", ship)}"));
            }
            return gaps;
        }

        // Past the end of its recording a ship is on an orbit nobody recorded there: the map has to find the same one.
        private static bool IsOnTheSameOrbitOnTheMap(LoopFlight f, ReplayProbe probe, ProbeGhost g, double live)
        {
            Recording row = PlaybackRows.Drawn(f.Committed[g.Member]);
            if (row.Tail == null || g.ReplayUT <= f.Committed[g.Member].EndUT)
                return true;
            OrbitSegment At(List<OrbitSegment> orbits) => orbits.Find(s => s.startUT <= g.ReplayUT && g.ReplayUT < s.endUT);
            OrbitSegment flight = At(probe.Trajectory(g.Member, live).OrbitSegments);
            OrbitSegment map = At(GhostMapPresence.ResolveEffectiveMapOrbitSegments(g.Member, row.RecordingId, row.OrbitSegments, live, f.Units));
            return flight.bodyName == map.bodyName && flight.semiMajorAxis == map.semiMajorAxis && flight.eccentricity == map.eccentricity;
        }
    }
}
