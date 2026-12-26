using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// The map's plain marker held to the ship of the flight scene over every row of the matrices, as a loop and
    /// as a route, on a launch that no longer stands where it was flown: the marker reads the committed recording and the
    /// flight the trajectory the launch in the air draws, so each turn, aim and lap the one takes the other has to take too.
    /// </summary>
    [Collection("Sequential")]
    public partial class MarkerMatrixTests : IDisposable
    {
        private const int Instants = 60;
        private const double OffMetres = 1000.0;
        private const double StepMetres = 200.0;
        // A ship led to its station along the station's orbit coasts there, and the map draws that coast on the ship's own
        // orbit (todo LOOP-MAP-MARKER-OFF-A-GUIDED-WAY-IN).
        private const double GuidedOffMetres = 15000.0;

        private static IEnumerable<MatrixRow> AllRows
            => SituationMatrixTests.AllRows.Concat(ForgedMatrixTests.AllRows).Concat(OuterPlanetsMatrixTests.AllRows)
                // One loop there starts its next copy before the last has landed: LiveAt needs a clock that only goes up.
                .Concat(MinorPlanetsMatrixTests.Rows.Where(r => r.Name != "crokslev-tilted-orbit-landing"))
                .Where(r => r.Refusal == null);

        public static IEnumerable<object[]> Keys => AllRows.Select(r => new object[] { r.Key });

        private readonly ITestOutputHelper output;

        public MarkerMatrixTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose() => LoopFlight.ResetProduct();

        // catches: a marker on the recorded path of a coast that is aimed again (up to 1.7e8 km off), on a copy
        // read with another launch's aim, on a relative stretch that the drawn piece reads over the ground, or at
        // the recorded place of a station that is elsewhere now (1,485 km off).
        [Theory]
        [MemberData(nameof(Keys))]
        public void TheMarker_StandsWithTheShip(string key)
        {
            MatrixRow row = AllRows.Single(r => r.Key == key);
            using (LoopWorld world = WorldOf(row))
            {
                LoopFlight f = row.Load(world);
                if (f.Refusal != null)
                    return;
                StandWithTheShip(world, f);
                // Of a flight that leaves at every window the second ship as well.
                if (f.Ships > 1)
                    StandWithTheShip(world, f.FurtherShip(1));
            }
        }

        private static LoopWorld WorldOf(MatrixRow row)
            => MinorPlanetsFlights.Names.Contains(row.Name) ? MinorPlanetsTable.World()
                : OuterPlanetsFlights.Names.Contains(row.Name) ? OuterPlanetsTable.World() : LoopWorld.Stock();

        private static void StandWithTheShip(LoopWorld world, LoopFlight f)
        {
            var probe = new ReplayProbe(f);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
            bool overlaps = GhostPlaybackLogic.UnitMemberOverlaps(f.Unit);
            int both = 0;
            double worst = 0.0;
            string where = "";
            double lo0 = launch.UT + 1e-3;
            foreach (double ut in Recorded(f))
            {
                double live = lo0 = LiveAt(f.Unit, ut, lo0, launch.EndUT - 1e-3);
                foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Placed))
                {
                    ProbeGhost m;
                    if (g.NextCopy || overlaps)
                        m = probe.Marker(g, live);
                    else if (!probe.Map(g.Member, live, out m))
                        continue;
                    if (!m.Placed)
                        continue;
                    both++;
                    double off = (m.Pos - g.Pos).magnitude;
                    string icon = "";
                    if (!g.NextCopy && !overlaps && probe.PlacedIcon(g.Member, m.ReplayUT, live, out ProbeGhost placed)
                        && (placed.Pos - g.Pos).magnitude > off)
                    {
                        off = (placed.Pos - g.Pos).magnitude;
                        icon = "placed icon, ";
                    }
                    if (off <= GuidedOffMetres && g.Approach != StationApproachStretch.None
                        && f.Unit.StationApproachOf(g.Member)?.FramesAlongOrbit == true)
                        continue;
                    if (g.Body != m.Body && off <= Situations.EdgeStepSpheres * world[g.Body].sphereOfInfluence && IsTheMomentAtAnEdge(f.Committed[g.Member], g.ReplayUT))
                        continue;
                    if (off <= worst)
                        continue;
                    worst = off;
                    where = icon + FormattableString.Invariant(
                        $"member {g.Member} launch {g.Cycle} live {live:R} replay {g.ReplayUT:R} map {m.ReplayUT:R} {g.Body}/{m.Body}");
                }
            }
            Assert.True(both > 0, "nothing compared");
            AssertNoShipStandsStillOrLeaps(world, f, probe, launch);
            AssertNoShipStandsStillOrLeaps(world, f, probe, launch);
            Assert.True(worst < OffMetres, FormattableString.Invariant($"{f.Name}: {worst:G6} m off: {where}"));
        }

        // The frame recorded between the orbit up to a sphere's edge and the one after it: the map still draws the first there,
        // so the step the path is allowed at the edge comes one frame later on it.
        private static bool IsTheMomentAtAnEdge(Recording rec, double ut)
            => rec.OrbitSegments.Any(from => ut >= from.endUT && ut - from.endUT <= ProximityRateSelector.MidInterval
                && rec.OrbitSegments.Any(to => to.bodyName != from.bodyName && to.startUT >= ut
                    && to.startUT - from.endUT <= ProximityRateSelector.MidInterval));

        // station-trio-recorded has 0.02 s recorded over the ground (6533.992 to 6534.012) between two stretches
        // beside the same station.
        // catches: a leap to the ship's own path, 13,841 m from the station, and back.
        [Fact]
        public void AMomentBetweenTwoStretches_StaysBesideTheStation()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = AllRows.Single(r => r.Key == "ground-to-station loop station-trio-recorded").Load(world);
                var probe = new ReplayProbe(f);
                LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
                int member = f.Unit.MemberIndices.First(i => StationLeaveBlend.IsDrawnByItsNeighbours(f.Committed[i].TrackSections, 1)
                    && f.Committed[i].TrackSections[1].startUT < 6534.0 && f.Committed[i].TrackSections[1].endUT > 6534.0);
                uint station = f.Committed.First(r => r.RecordingId == f.Committed[member].TrackSections[0].anchorRecordingId).VesselPersistentId;
                foreach (double ut in new[] { 6533.98, 6534.0, 6534.03 })
                {
                    double live = LiveAt(f.Unit, ut, launch.UT + 1e-3, launch.EndUT - 1e-3);
                    var shown = new List<ProbeGhost>();
                    probe.Member(member, live, shown);
                    ProbeGhost g = shown.Single(x => x.Placed);
                    Assert.Equal(station, g.Beside);
                    Assert.True((g.Pos - world.StationPos(station, live)).magnitude < 100.0, FormattableString.Invariant($"{ut}: leapt"));
                }
            }
        }

        // The map's line is made anew with every new path, so a path holds while the station flies its orbit.
        // catches: a key made of the time, which rebuilds the line on every frame.
        [Fact]
        public void ThePathBesideAStation_IsKeptFromFrameToFrame()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = AllRows.Single(r => r.Key == "ground-to-station loop station-trio-recorded").Load(world);
                var probe = new ReplayProbe(f);
                LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
                int member = f.Unit.MemberIndices.First(i => StationLeaveBlend.IsDrawnByItsNeighbours(f.Committed[i].TrackSections, 1));
                TrackSection stretch = f.Committed[member].TrackSections[2];
                double from = LiveAt(f.Unit, stretch.startUT + 1.0, launch.UT + 1e-3, launch.EndUT - 1e-3);
                var keys = new HashSet<long>();
                for (int k = 0; k < 200; k++)
                    keys.Add(probe.DrawnOnTheMap(member, from + 0.3 * k).ViewPathKey);
                Assert.InRange(keys.Count, 1, 10); // the ship is led to a dock meanwhile, in 0.25 s steps
                Assert.DoesNotContain(0L, keys);
            }
        }

        // While a ship circles before a station its clock stands still and its place moves on every frame. No line is
        // drawn of it then. catches: a key that moves with the place, so the unseen line is built on every frame.
        [Fact]
        public void ThePathOfACirclingShip_KeepsItsKey()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = AllRows.Single(r => r.Key == "long-wait route station-stay-recorded").Load(world);
                var probe = new ReplayProbe(f);
                LaunchTable.Launch launch = LaunchTable.First(f.Unit, 2).Last();
                int circled = 0, placed = 0, most = 0;
                for (int n = 0; n < 150; n++)
                {
                    double live = launch.UT + (n + 0.5) / 150.0 * (launch.EndUT - launch.UT);
                    foreach (int member in f.Unit.MemberIndices)
                    {
                        Recording rec = f.Committed[member];
                        double ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(
                            member, rec.StartUT, rec.EndUT, live, f.Units, out bool hidden);
                        if (hidden || !GhostPlaybackLogic.TryGetCirclingOrbit(member, rec, live, ut, f.Units, out _))
                            continue;
                        circled++;
                        var keys = new HashSet<long>();
                        for (int k = 0; k < 20; k++)
                        {
                            Recording drawn = probe.DrawnOnTheMap(member, live + 0.02 * k);
                            keys.Add(drawn.ViewPathKey);
                            if (ReferenceEquals(drawn, rec)) continue;
                            placed++;
                        }
                        most = Math.Max(most, keys.Count);
                        // The place it is carried to in the lists it has is the ship's.
                        ProbeGhost ship = probe.Flight(live + 0.38).FirstOrDefault(g => g.Member == member && g.Placed);
                        if (ship.Placed && probe.Map(member, live + 0.38, out ProbeGhost marker) && marker.Placed)
                            Assert.InRange((ship.Pos - marker.Pos).magnitude, 0.0, StepMetres);
                    }
                }
                Assert.True(circled > 10 && placed > 200, circled + " circling, " + placed + " placed");
                Assert.Equal(1, most);
            }
        }

        // The player sits at the station, whose orbit then trembles by metres, and the dock is many orbits ahead.
        // catches: a line that is made anew on every frame for it.
        [Fact]
        public void ThePathToAStationThatTrembles_IsNotMadeOnEveryFrame()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = LoopFlight.Fixture(world, "minmus-station-recorded").Loop();
                var probe = new ReplayProbe(f);
                LoopStationApproachPlan plan = f.Unit.StationApproach;
                double live = MissionsWindowUI.ComputeNextRelaunchUT(f.Unit, f.NowUT + 5.0)
                    + f.Committed[plan.CarrierIndex].StartUT - f.Unit.SpanStartUT + 100.0;
                StationLiveOrbit station = ((IStationGeometrySource)world.Bodies).ReadStationOrbit(plan.StationPid, plan.StationGuid);
                Assert.True(station.Found);
                var keys = new HashSet<long>();
                for (int k = 0; k < 200; k++)
                {
                    OrbitSegment orbit = station.Elements;
                    orbit.semiMajorAxis += k % 2 == 0 ? 3.0 : -3.0;
                    world.AddStation(station.VesselPid, station.LaunchGuid, station.VesselName, orbit);
                    keys.Add(probe.DrawnOnTheMap(plan.CarrierIndex, live + 0.02 * k).ViewPathKey);
                }
                Assert.Equal(1, keys.Count);
                Assert.DoesNotContain(0L, keys);
                keys.Add(probe.DrawnOnTheMap(plan.CarrierIndex, live + 60.0).ViewPathKey);
                Assert.Equal(2, keys.Count); // it does follow the station
            }
        }

        // Lane LSD-25 flown dry: in its slow stretch the map's path stands at the live station on the approach and after
        // the undock, and its patterns fit the lines the code writes.
        [Fact]
        public void Lane_Lsd25_SeesThePathBesideTheStation()
        {
            string spec = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), "..", "..", "scenarios", "LSD-25-looped-ship-beside-station-on-map.toml")));
            double[] stops = Regex.Matches(spec, @"\$\{slp\.relaunchUt\+([0-9.]+)\}").Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToArray();
            string[] patterns = Regex.Matches(spec, "(?m)^  \"(.*map path beside the station.*)\",\r?$").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\")).ToArray();
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight f = LoopFlight.Fixture(world, "minmus-station-recorded").Loop();
                double launch = MissionsWindowUI.ComputeNextRelaunchUT(f.Unit, f.NowUT + 5.0);
                // The loop is built again from the save, with the ship on its way.
                Assert.DoesNotContain("cmd = \"TimeJump\"", spec);
                f = f.Reload(launch + stops[stops.Length - 3]);
                Assert.Null(f.Refusal);
                var probe = new ReplayProbe(f);
                LoopStationApproachPlan plan = f.Unit.StationApproach;
                Assert.Equal(3, patterns.Length);
                double undock = double.NegativeInfinity;
                // The game writes the line once in 5 s, from an instant no one picks.
                for (int phase = 0; phase < 5; phase++)
                {
                    var lines = new List<string>();
                    double at = stops[stops.Length - 2];
                    ParsekLog.ResetRateLimitsForTesting();
                    ParsekLog.TestSinkForTesting = lines.Add;
                    ParsekLog.VerboseOverrideForTesting = true;
                    ParsekLog.ClockOverrideForTesting = () => at;
                    for (; at <= stops[stops.Length - 1]; at += 0.5)
                    {
                        probe.Map(plan.CarrierIndex, launch + at, out _);
                        if (at >= undock + phase)
                            probe.Map(plan.DockedHoldNextIndex, launch + at, out _);
                    }
                    ParsekLog.ResetTestOverrides();
                    foreach (string line in lines.Where(l => l.Contains("map path beside")))
                        output.WriteLine(line);
                    // catches: the ship's first sample, taken 0.02 s before its section starts, left on its own path.
                    List<double> leaving = lines.Where(l => l.Contains(f.Committed[plan.DockedHoldNextIndex].RecordingId))
                        .Select(l => Regex.Match(l, "fromStation=([0-9.]+)m")).Where(m => m.Success)
                        .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
                    if (phase == 0)
                        undock = lines.Where(l => l.Contains(f.Committed[plan.DockedHoldNextIndex].RecordingId))
                            .Select(l => double.Parse(Regex.Match(l, " ut=([0-9.]+)").Groups[1].Value, CultureInfo.InvariantCulture)).First() - launch;
                    Assert.True(leaving.Count >= 3 && (phase > 0 || leaving[0] < 10.0), string.Join(" ", leaving));
                    Assert.All(patterns, p => Assert.Contains(lines, l => Regex.IsMatch("MISSIONMARK label=lsd25-near " + l, p)));
                }
            }
        }

        // Recorded instants of every member's sections, their ends included, evenly thinned, and all between a
        // section's last sample and the next piece, where the ship is drawn on samples it borrows.
        private static List<double> Recorded(LoopFlight f)
        {
            var uts = new SortedSet<double>();
            foreach (int i in f.Unit.MemberIndices)
                foreach (TrackSection s in f.Committed[i].TrackSections ?? new List<TrackSection>())
                    foreach (double at in new[] { 0.001, 0.3, 0.6, 0.999 })
                        uts.Add(s.startUT + at * (s.endUT - s.startUT));
            List<double> all = uts.ToList();
            IEnumerable<double> some = all.Count <= Instants
                ? all : Enumerable.Range(0, Instants).Select(k => all[(int)((k + 0.5) * all.Count / Instants)]);
            return some.Concat(PastTheLastSample(f)).Concat(OnTheOrbitAfterTheSamples(f)).OrderBy(ut => ut).ToList();
        }

        // Early on the orbit a piece ends with, where fast warp still shows the placed icon, and halfway along it.
        private static IEnumerable<double> OnTheOrbitAfterTheSamples(LoopFlight f)
        {
            foreach (int i in f.Unit.MemberIndices)
            {
                Recording rec = f.Committed[i];
                if (rec.Points == null || rec.Points.Count == 0 || rec.OrbitSegments == null)
                    continue;
                double last = rec.Points[rec.Points.Count - 1].ut;
                foreach (OrbitSegment s in rec.OrbitSegments.Where(s => s.startUT >= last && s.endUT - s.startUT > 1.0).Take(2))
                {
                    yield return s.startUT + Math.Min(20.0, 0.1 * (s.endUT - s.startUT));
                    yield return 0.5 * (s.startUT + s.endUT);
                }
            }
        }

        private static IEnumerable<double> PastTheLastSample(LoopFlight f)
        {
            foreach (Tail t in Tails(f))
            {
                if (t.EndUT - t.Last.ut > 0.1)
                    yield return t.Last.ut + 0.95 * (t.EndUT - t.Last.ut);
                if (t.NextUT - t.EndUT > 0.1)
                    yield return 0.5 * (t.EndUT + t.NextUT);
            }
        }

        private struct Tail
        {
            public int Member;
            public TrajectoryPoint Last;
            public double EndUT, NextUT;
        }

        // Each body-fixed section of the unit that ends later than its last sample, or before the next piece begins.
        private static IEnumerable<Tail> Tails(LoopFlight f)
        {
            foreach (int i in f.Unit.MemberIndices)
            {
                List<TrackSection> sections = f.Committed[i].TrackSections;
                for (int k = 0; sections != null && k + 1 < sections.Count; k++)
                {
                    TrackSection s = sections[k];
                    if (s.referenceFrame != ReferenceFrame.Absolute || s.frames == null || s.frames.Count == 0
                        || sections[k + 1].startUT - s.frames[s.frames.Count - 1].ut >= UnrecordedCoastBridge.MinHoleSeconds)
                        continue;
                    var tail = new Tail
                    {
                        Member = i, Last = s.frames[s.frames.Count - 1], EndUT = s.endUT, NextUT = sections[k + 1].startUT,
                    };
                    if (tail.NextUT - tail.Last.ut > 0.1)
                        yield return tail;
                }
            }
        }

        // The marker has no place in some of these stretches, so the ship is held to the speed it comes in with, by half
        // of it for a burn.
        // catches: the next orbit's place taken into a section whose samples are not turned with it, 2,500 km off.
        private static void AssertNoShipStandsStillOrLeaps(LoopWorld world, LoopFlight f, ReplayProbe probe, LaunchTable.Launch launch)
        {
            foreach (Tail tail in Tails(f))
            {
                double before = double.NaN, beforeLive = 0.0, speed = double.NaN;
                Vector3d at = Vector3d.zero;
                foreach (double ut in new[] { tail.Last.ut - 0.1, tail.Last.ut, 0.5 * (tail.Last.ut + tail.NextUT), tail.NextUT - 0.01, tail.NextUT + 0.02 })
                {
                    double live = LiveAt(probe.Unit, ut, launch.UT + 1e-3, launch.EndUT - 1e-3);
                    var shown = new List<ProbeGhost>();
                    probe.Member(tail.Member, live, shown);
                    ProbeGhost g = shown.FirstOrDefault(x => x.Placed && !x.NextCopy && Math.Abs(x.ReplayUT - ut) < 1e-3);
                    if (!g.Placed || g.Body != tail.Last.bodyName || g.Beside != 0u || g.Approach != StationApproachStretch.None)
                    {
                        before = double.NaN;
                        continue;
                    }
                    Vector3d now = g.Pos - world.BodyPos(g.Body, live);
                    double seconds = g.ReplayUT - before;
                    if (!double.IsNaN(before) && Math.Abs(live - beforeLive - seconds) < 1e-3)
                    {
                        double step = (now - at).magnitude;
                        if (double.IsNaN(speed))
                            speed = step / seconds;
                        double off = Math.Abs(step - speed * seconds);
                        Assert.True(off < StepMetres + 0.5 * speed * seconds, FormattableString.Invariant(
                            $"{off:G6} m off its own speed: member {tail.Member} replay {before:R} to {g.ReplayUT:R}, launch {g.Cycle}"));
                    }
                    before = g.ReplayUT;
                    beforeLive = live;
                    at = now;
                }
            }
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
