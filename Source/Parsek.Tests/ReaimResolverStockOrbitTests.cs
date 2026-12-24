using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Parsek.Display;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The real window build (<see cref="ReaimPlaybackResolver"/>) headless, on KSP's own
    /// <c>Orbit</c> and <c>PatchedConics</c>: stock planets built without the engine, a non-identity
    /// <c>Planetarium.Zup</c>, the committed recordings' own loop units. It proves the folded
    /// transfer (docs/dev/plans/plan-reaim-transfer-plane.md) as playback stores and reads it: the
    /// segments a window ends up with, read back through <c>new Orbit(elements)</c> the way the
    /// ghost, the map icon and the lines read them.
    /// </summary>
    [Collection("Sequential")]
    public partial class ReaimResolverStockOrbitTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly Planetarium.CelestialFrame originalZup;
        private readonly Planetarium originalPlanetarium = Planetarium.fetch;
        private readonly CelestialBody sun;

        public ReaimResolverStockOrbitTests(ITestOutputHelper output)
        {
            this.output = output;
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.Shared.BuilderOverrideForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = true;
            originalZup = Planetarium.Zup;
            // Planetarium's frame at 230 degrees: a turn about the pole, as in flight.
            double a = 230.0 * Math.PI / 180.0;
            Planetarium.Zup = new Planetarium.CelestialFrame
            {
                X = new Vector3d(Math.Cos(a), Math.Sin(a), 0.0),
                Y = new Vector3d(-Math.Sin(a), Math.Cos(a), 0.0),
                Z = new Vector3d(0.0, 0.0, 1.0),
            };
            sun = Alive(TestBodyRegistry.CreateBody("Sun", 2.616e8, OrbitArrivalTurnFixtureTests.SunMu));
        }

        public void Dispose()
        {
            OrbitDepartureTurn.SwitchOffForTesting = false;
            ReaimPlaybackResolver.BodyLookupForTesting = null;
            ReaimPlaybackResolver.FoldPolicyForTesting = null;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            Planetarium.Zup = originalZup;
            Planetarium.fetch = originalPlanetarium;
            OptimizerRepeatPassSweepTests.Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // Unity reads an object with no native half as destroyed (== null).
        private static T Alive<T>(T o) where T : UnityEngine.Object
        {
            typeof(UnityEngine.Object).GetField("m_CachedPtr", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(o, new IntPtr(1));
            return o;
        }

        private CelestialBody StockBody(string name)
        {
            OrbitArrivalTurnFixtureTests.Planet p = OrbitArrivalTurnFixtureTests.Body(name);
            CelestialBody body = Alive(TestBodyRegistry.CreateBody(name, 1.0, p.Mu));
            body.sphereOfInfluence = p.Soi;
            var driver = Alive((OrbitDriver)FormatterServices.GetUninitializedObject(typeof(OrbitDriver)));
            const double deg = 180.0 / Math.PI;
            driver.orbit = new Orbit(p.IncDeg, p.Orbit.Eccentricity, p.Orbit.SemiMajorAxis,
                p.Orbit.LongitudeOfAscendingNode * deg, p.Orbit.ArgumentOfPeriapsis * deg,
                p.Orbit.MeanAnomalyAtEpoch, p.Orbit.Epoch, sun);
            body.orbitDriver = driver;
            return body;
        }

        private sealed class Subject
        {
            internal OrbitArrivalTurnFixtureTests.LoadedUnit Unit;
            internal CelestialBody Launch, Target;
            internal Recording Member;
            internal ReaimMissionPlan Plan => Unit.Plan;
        }

        private Subject Load(string fixture, IBodyInfo bodies = null)
            => Load(OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed), bodies, optimized: true));

        private Subject Load(OrbitArrivalTurnFixtureTests.LoadedUnit unit)
        {
            var s = new Subject { Unit = unit };
            s.Launch = StockBody(s.Plan.LaunchBody);
            s.Target = StockBody(s.Plan.TargetBody);
            s.Member = s.Unit.Committed[s.Unit.TransferMemberIndex];
            var planets = new List<CelestialBody> { s.Launch, s.Target };
            sun.orbitingBodies = planets;
            foreach (CelestialBody b in planets) b.orbitingBodies = new List<CelestialBody>();
            var planetarium = Alive((Planetarium)FormatterServices.GetUninitializedObject(typeof(Planetarium)));
            planetarium.orbits = planets.Select(b => b.orbitDriver).ToList();
            Planetarium.fetch = planetarium;
            ReaimPlaybackResolver.BodyLookupForTesting = n => planets.Concat(new[] { sun }).FirstOrDefault(b => b.bodyName == n);
            return s;
        }

        // One window through the public resolver call, with the lines it logged.
        private static List<OrbitSegment> Build(Subject s, long window, TransferFoldPolicy? policy, List<string> lines)
        {
            ReaimPlaybackResolver.FoldPolicyForTesting = policy;
            lines.Clear();
            ParsekLog.TestSinkForTesting = lines.Add;
            Assert.True(new ReaimPlaybackResolver().TryResolveWindowSegments(s.Member.RecordingId, s.Member.OrbitSegments,
                s.Plan, s.Unit.Schedule, window, out List<OrbitSegment> segs, out _), "window " + window + " fell back faithful");
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            return segs;
        }

        // Field value of a "name=value" token on the one line holding marker.
        private static string Token(List<string> lines, string marker, string name)
        {
            string line = Assert.Single(lines, l => l.Contains(marker));
            Match m = Regex.Match(line, @"\b" + name + @"=(\S+)");
            Assert.True(m.Success, name + " missing: " + line);
            return m.Groups[1].Value;
        }

        // The stored segment as every reader places it: relative to its own body, .xzy frame.
        private Vector3d Read(OrbitSegment seg, CelestialBody body, double ut, out Vector3d velocity)
        {
            var o = new Orbit(seg.inclination, seg.eccentricity, seg.semiMajorAxis, seg.longitudeOfAscendingNode,
                seg.argumentOfPeriapsis, seg.meanAnomalyAtEpoch, seg.epoch, body);
            velocity = o.getOrbitalVelocityAtUT(ut).xzy;
            return o.getRelativePositionAtUT(ut).xzy;
        }

        private static string Bits(List<OrbitSegment> segs)
        {
            return string.Join("\n", segs.Select(x => x.bodyName + " " + x.isPredicted + " " + string.Join(" ", new[]
            {
                x.startUT, x.endUT, x.inclination, x.eccentricity, x.semiMajorAxis, x.longitudeOfAscendingNode,
                x.argumentOfPeriapsis, x.meanAnomalyAtEpoch, x.epoch,
            }.Select(v => BitConverter.DoubleToInt64Bits(v).ToString(IC)))));
        }

        // Windows 0 to 20 of each recorded flight, built with one arc and with option A: arrivals one
        // arc leaves at the planet's centre (none with option A), windows with two arcs, windows whose
        // largest corner is at most 10 degrees. Option B folds the first number and nothing else. The fold
        // alone, with the launch end on the planet's centre: JointTransferResolverTests holds both ends.
        [Theory]
        [InlineData("duna-direct-recorded", 0, 0, 21)]
        [InlineData("eve-orbit-recorded", 17, 20, 19)]
        [InlineData("eve3-landing-stock", 0, 21, 20)]
        [InlineData("moho-orbit-recorded", 8, 20, 20)]
        [InlineData("eeloo-orbit-recorded", 0, 15, 11)]
        [InlineData("jool-orbit-recorded", 7, 19, 21)]
        [InlineData("dres-orbit-recorded", 0, 19, 19)]
        public void RecordedFlights_AsPlaybackStoresThem(string fixture, int oneArcDeclines, int twoArcs, int smallCorners)
        {
            OrbitDepartureTurn.SwitchOffForTesting = true;
            Subject s = Load(fixture);
            ReaimMissionPlan p = s.Plan;
            var lines = new List<string>();
            int declines = 0, two = 0, small = 0;
            double worstFold = 0.0, worstEnd = 0.0, worstInc = 0.0;
            for (long w = 0; w <= 20; w++)
            {
                List<OrbitSegment> one = Build(s, w, TransferFoldPolicy.Never, lines);
                bool declined = Token(lines, "re-aimed transfer ready", "arriveAnchor") != OrbitArrivalTurn.AnchorShell;
                if (declined) declines++;
                Assert.Equal("one", Token(lines, "transfer plane:", "legs"));
                Assert.Equal(OrbitArrivalTurn.PlaneFoldOff, Token(lines, "transfer plane:", "reason"));

                List<OrbitSegment> optionB = Build(s, w, TransferFoldPolicy.WhereArrivalWouldJump, lines);
                Assert.Equal(declined ? "two" : "one", Token(lines, "transfer plane:", "legs"));
                if (!declined) Assert.Equal(Bits(one), Bits(optionB));

                List<OrbitSegment> segs = Build(s, w, TransferFoldPolicy.WhereSmaller, lines);
                output.WriteLine("w" + w + " " + lines.Single(l => l.Contains("transfer plane:")));
                Assert.Equal(OrbitArrivalTurn.AnchorShell, Token(lines, "re-aimed transfer ready", "arriveAnchor"));
                if (new[] { "mid", "arrive", "depart" }.All(n => double.Parse(Token(lines, "transfer plane:", n), IC) <= 10.0))
                    small++;
                int sunIndex = segs.FindIndex(x => x.bodyName == "Sun");
                double shift = p.RecordedDepartureUT - s.Unit.Schedule.DepartureUTForWindow(w);
                double arrivalUT = p.RecordedArrivalUT - shift;
                OrbitSegment last = segs[sunIndex];
                if (Token(lines, "transfer plane:", "legs") == "one")
                {
                    Assert.Equal(Bits(one), Bits(segs));
                }
                else
                {
                    two++;
                    OrbitSegment first = segs[sunIndex];
                    last = segs[sunIndex + 1];
                    Assert.Equal(one.Count + 1, segs.Count);
                    double fold = first.endUT;
                    Assert.Equal(fold, last.startUT);
                    Assert.Equal(p.RecordedDepartureUT, first.startUT);
                    Assert.Equal(p.RecordedArrivalUT, last.endUT);
                    Assert.InRange(double.Parse(Token(lines, "transfer plane:", "foldUT"), IC) - (fold - shift), -0.1, 0.1);

                    // The two read back meet at the fold with one speed and the stated corner. The
                    // first lies in Kerbin's plane, where the node is not defined.
                    Vector3d a = Read(first, sun, fold, out Vector3d va), b = Read(last, sun, fold, out Vector3d vb);
                    worstFold = Math.Max(worstFold, (a - b).magnitude);
                    worstInc = Math.Max(worstInc, first.inclination);
                    Assert.InRange(va.magnitude - vb.magnitude, -0.1, 0.1);
                    Assert.InRange(double.Parse(Token(lines, "transfer plane:", "mid"), IC)
                        - Math.Atan2(Vector3d.Cross(va, vb).magnitude, Vector3d.Dot(va, vb)) * 180.0 / Math.PI, -0.02, 0.02);
                    AssertReadersSeeBothArcs(s, segs, sunIndex, fold);
                }

                // The leg ends where the turned recorded arrival starts, a landing's as its place comes round.
                double later = lines.Any(l => l.Contains(" later=")) ? double.Parse(Token(lines, "landing place:", "later"), IC) : 0.0;
                OrbitSegment arrival = segs.First(x => x.bodyName == p.TargetBody && x.startUT >= p.RecordedArrivalUT - 1.0);
                Vector3d end = Read(last, sun, p.RecordedArrivalUT + later, out _);
                Vector3d start = s.Target.orbit.getRelativePositionAtUT(arrivalUT + later).xzy
                    + Read(arrival, s.Target, p.RecordedArrivalUT, out _);
                worstEnd = Math.Max(worstEnd, (end - start).magnitude);
            }
            output.WriteLine(string.Format(IC, "{0}: declines {1} two {2} worst gap at the fold {3:F1} m, at the arrival {4:F1} m, first arc inclination {5:R}",
                fixture, declines, two, worstFold, worstEnd, worstInc));
            Assert.True(worstFold < 1.0 && worstEnd < 100.0);
            Assert.True(worstInc < 1.0e-6);
            Assert.Equal(oneArcDeclines, declines);
            Assert.Equal(twoArcs, two);
            Assert.Equal(smallCorners, small);
        }

        // The map's readers over a folded window: nothing merges the arcs, the run ahead of a head on
        // the first arc holds the second and stops at the target, and every recorded burn leg between
        // the recorded Sun coasts stays hidden.
        private static void AssertReadersSeeBothArcs(Subject s, List<OrbitSegment> segs, int sunIndex, double fold)
        {
            Assert.Same(segs, TrajectoryMath.CoalesceSameOrbitFragments(segs));
            double head = segs[sunIndex].startUT + 1.0;
            ForwardRenderWindow.ForwardWindow run = ForwardRenderWindow.ComputeForwardWindow(
                segs, head, b => b == "Sun" ? OrbitArrivalTurnFixtureTests.SunMu : double.NaN);
            Assert.Equal(ForwardRenderWindow.ForwardStopReason.BodyChange, run.Reason);
            Assert.Equal(s.Plan.RecordedArrivalUT, run.StopUT, 3);
            Assert.Contains(sunIndex + 1, GhostTrajectoryPolylineRenderer.SelectForwardArcSegmentIndices(
                segs, head, run.StopUT, head, null));
            Assert.Equal(sunIndex, ForwardRenderWindow.LocateCurrentIndex(segs, fold - 0.001));
            Assert.Equal(sunIndex + 1, ForwardRenderWindow.LocateCurrentIndex(segs, fold));

            List<OrbitSegment> recorded = s.Member.OrbitSegments;
            for (int n = 1; n < recorded.Count; n++)
            {
                if (recorded[n - 1].bodyName != "Sun" || recorded[n].bodyName != "Sun"
                    || recorded[n].startUT <= recorded[n - 1].endUT) continue;
                Assert.True(ReaimedLegFilter.IsLegSupersededByReaimedConic(
                    segs, recorded, "Sun", "Sun", recorded[n - 1].endUT, recorded[n].startUT));
            }
        }

        // What playback ships: an arrival that stays in orbit and a landing both fold where the corner of
        // one arc is large, and a small one (Duna) keeps one arc.
        [Theory]
        [InlineData("moho-orbit-recorded", true, OrbitArrivalTurn.PlaneFoldTurnsArrival)]
        [InlineData("eve3-landing-stock", false, OrbitArrivalTurn.PlaneFoldSmaller)]
        [InlineData("duna-direct-landing-recorded", false, OrbitArrivalTurn.PlaneCornersSmall)]
        public void TheShippedPolicy_FoldsOrbitArrivalsAndLandings(string fixture, bool orbitArrival, string reason)
        {
            Subject s = Load(fixture);
            Assert.Equal(orbitArrival, s.Plan.OrbitArrivalTurnEligible);
            Assert.Equal(!orbitArrival, ReaimPlaybackResolver.ShouldSolveLandingTurn(s.Plan));
            var lines = new List<string>();
            List<OrbitSegment> shipped = Build(s, 0, null, lines);
            output.WriteLine(lines.Single(l => l.Contains("transfer plane:")));
            Assert.Equal(reason, Token(lines, "transfer plane:", "reason"));
            Assert.Equal(reason == OrbitArrivalTurn.PlaneCornersSmall ? "one" : "two", Token(lines, "transfer plane:", "legs"));
            Assert.Equal(Bits(Build(s, 0, TransferFoldPolicy.WhereSmaller, lines)), Bits(shipped));
        }

        // The lanes that loop these recordings, against the lines the code writes: every fold or arrival
        // regex a lane requires matches its window-0 line, every tilt line one of launch 0 or 1, and the lane's clock stands on the second arc
        // after the fold (V11A plays the fold itself).
        [Theory]
        [InlineData("V8-eve-player-loop", "eve-orbit-recorded", 2)]
        [InlineData("V10-dres-loop-arrival", "dres-orbit-recorded", 1)]
        [InlineData("V11A-moho-loop-arrival", "moho-orbit-recorded", 2)]
        [InlineData("V12A-eeloo-loop-arrival", "eeloo-orbit-recorded", 1)]
        [InlineData("V13A-jool-loop-arrival", "jool-orbit-recorded", 1)]
        public void TheLanesPins_MatchTheLinesTheCodeWrites(string lane, string fixture, int pinned)
        {
            string spec = ReadLane(lane);
            Assert.Matches("(?m)^saveTemplate\\s*=\\s*\"fixtures/saves/" + fixture + "\"", spec);
            var lines = new List<string>();
            var tilts = new List<string>();
            double fold, arrival;
            // The bodies with their orbits, as the game has them: the window flies its own path.
            using (LoopWorld world = LoopWorld.StockAsTheGameReadsIt())
            {
                OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                    committed => CommittedListOptimizer.PopulateLoopSyncParentIndices(committed), world.Bodies, optimized: true);
                Assert.NotNull(u.Unit.PathClock);
                ParsekLog.VerboseOverrideForTesting = true;
                var subject = new Subject { Unit = u, Member = u.Committed[u.TransferMemberIndex] };
                Build(subject, 1, null, lines);
                tilts.AddRange(lines.Where(l => l.Contains("tilt-correction ")));
                ParsekLog.VerboseOverrideForTesting = true;
                Build(subject, 0, null, lines);
                tilts.AddRange(lines.Where(l => l.Contains("tilt-correction ")));
                fold = double.Parse(Token(lines, "transfer plane:", "foldUT"), IC);
                arrival = u.Schedule.DepartureUTForWindow(0) + u.Schedule.TofForWindow(0);
            }
            List<string> pins = LanePins(spec, "transfer plane:", "arriveAnchor");
            Assert.Equal(pinned, pins.Count);
            foreach (string pin in pins)
                Assert.True(lines.Any(l => Regex.IsMatch(l, pin)), pin + "\nagainst\n" + string.Join("\n", lines));
            List<string> tiltPins = LanePins(spec, "tilt-correction ");
            foreach (string pin in tiltPins)
                Assert.True(tilts.Any(l => Regex.IsMatch(l, pin)), pin + "\nagainst\n" + string.Join("\n", tilts));
            if (lane == "V10-dres-loop-arrival") // its headline: a plane out of Dres's reach is kept, seen on launch 1
                Assert.Contains(tiltPins, p => p.Contains("state=retained reason=unreachable-plane"));

            List<double> jumps = Regex.Matches(spec, "(?m)^  \\{ cmd = \"TimeJump\", args = \\{ ut = \"([0-9.]+)\"").Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, IC)).ToList();
            Assert.Contains(jumps, ut => ut > fold && ut < arrival);
            if (lane != "V11A-moho-loop-arrival") return;
            // Its warps before this one cross the departure.
            double warp = Regex.Matches(spec, "(?m)^  \\{ cmd = \"WarpToUT\", args = \\{ ut = \"([0-9.]+)\"").Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, IC)).Last();
            Assert.InRange(warp - fold, 200.0, 400.0);
            Assert.Contains(jumps, ut => ut < fold && fold - ut < 400.0);
        }

        [Fact]
        public void LaneM2sFoldPin_MatchesTheInGameLine()
        {
            Subject s = Load("moho-orbit-recorded");
            string line = InGameTests.OrbitArrivalTurnInGameTest.FormatFoldLine("Kerbin", "Moho",
                InGameTests.OrbitArrivalTurnInGameTest.ReadFoldedMohoTransfer(s.Launch, s.Target));
            output.WriteLine(line);
            Assert.Matches(Assert.Single(LanePins(ReadLane("M2-periodicity-solver"), "folded transfer")), line);
        }

        private static string ReadLane(string lane) => System.IO.File.ReadAllText(System.IO.Path.GetFullPath(System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "harness", "scenarios", lane + ".toml"))).Replace("\r\n", "\n");

        // The uncommented one-line regexes of a lane that name one of the marks, unescaped from TOML.
        private static List<string> LanePins(string spec, params string[] marks)
            => Regex.Matches(spec, "(?m)^  \"(.*)\",$").Cast<Match>().Select(m => m.Groups[1].Value)
                .Where(v => marks.Any(v.Contains)).Select(v => v.Replace("\\\\", "\\")).ToList();

        // The map's stored arc window, widened over the recorded coast's equal fragments, stops at the
        // fold: the recorded coast starts with the first arc and runs on past it.
        [Theory]
        [InlineData("eve-orbit-recorded")]
        [InlineData("moho-orbit-recorded")]
        [InlineData("eeloo-orbit-recorded")]
        [InlineData("jool-orbit-recorded")]
        [InlineData("dres-orbit-recorded")]
        public void TheFirstArcsLine_StopsAtTheFold(string fixture)
        {
            Subject s = Load(fixture);
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            // Fragments of one coast, as the recorder leaves them at a mode change.
            List<OrbitSegment> recorded = s.Member.OrbitSegments;
            int sunStart = recorded.FindIndex(x => x.bodyName == "Sun" && x.startUT == s.Plan.RecordedDepartureUT);
            Assert.True(sunStart >= 0);
            RecordingStore.AddCommittedInternal(s.Member);
            const uint pid = 812345u;
            const double shift = 4096.0;
            int overrun = 0, two = 0;
            for (long w = 0; w <= 20; w++)
            {
                ReaimPlaybackResolver.Shared.ResetForTesting();
                double Bound(double start, double end)
                {
                    GhostMapPresence.TrackEndpointTailGhostBoundsForTesting(pid, 0, s.Member.RecordingId, "Sun",
                        start + shift, end + shift);
                    GhostMapPresence.ghostOrbitEpochShift[pid] = shift;
                    GhostMapPresence.ghostOrbitLoopShiftedPids.Add(pid);
                    Assert.True(GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(pid, start + shift + 1.0, out _, out double e));
                    return e - shift;
                }
                Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(s.Member.RecordingId, recorded,
                    s.Plan, s.Unit.Schedule, w, out List<OrbitSegment> segs, out _));
                int first = segs.FindIndex(x => x.bodyName == "Sun");
                if (segs[first + 1].bodyName != "Sun") continue;
                two++;
                AssertReadersSeeBothArcs(s, segs, first, segs[first].endUT);
                Assert.Equal(segs[first].endUT, Bound(segs[first].startUT, segs[first].endUT), 3);
                Assert.Equal(segs[first + 1].endUT, Bound(segs[first + 1].startUT, segs[first + 1].endUT), 3);
                ReaimPlaybackResolver.Shared.ResetForTesting(); // the widening with no window to ask
                if (Bound(segs[first].startUT, segs[first].endUT) > segs[first].endUT + 1.0) overrun++;
            }
            output.WriteLine(fixture + " two=" + two + " would overrun=" + overrun + " recorded: "
                + string.Join(" ", recorded.Select(x => x.bodyName + "[" + x.startUT.ToString("F0", IC) + "," + x.endUT.ToString("F0", IC) + "]")));
            Assert.True(two > 0);
        }

        // catches: the fold's stop taking two touching pieces of one orbit for a change of orbit. A recording
        // that ends in the game's own prediction can hold that coast in two pieces, and the line drawn on the
        // first must run on over the second.
        [Theory]
        [InlineData("dres-orbit-recorded", false)]
        [InlineData("dres-orbit-recorded", true)]
        [InlineData("eeloo-orbit-recorded", false)]
        [InlineData("eeloo-orbit-recorded", true)]
        public void ALineIntoASplitPredictedTail_RunsOnOverTheSplit(string fixture, bool folded)
        {
            Subject s = Load(fixture);
            GhostMapPresence.ResetForTesting();
            RecordingStore.ResetForTesting();
            List<OrbitSegment> recorded = s.Member.OrbitSegments;
            OrbitSegment flown = recorded[recorded.Count - 1], tail = flown;
            Assert.Equal(s.Plan.TargetBody, flown.bodyName);
            flown.endUT = tail.startUT = 0.5 * (flown.startUT + flown.endUT);
            flown.isPredicted = tail.isPredicted = true;
            recorded[recorded.Count - 1] = flown;
            recorded.Add(tail);
            RecordingStore.AddCommittedInternal(s.Member);
            ReaimPlaybackResolver.FoldPolicyForTesting = folded ? (TransferFoldPolicy?)null : TransferFoldPolicy.Never;
            ReaimPlaybackResolver.Shared.ResetForTesting();
            Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(s.Member.RecordingId, recorded,
                s.Plan, s.Unit.Schedule, 0, out List<OrbitSegment> segs, out _));
            Assert.Equal(folded ? 2 : 1, segs.Count(x => x.bodyName == "Sun"));
            output.WriteLine(string.Join(" ", segs.Select(x => x.bodyName + "[" + x.startUT.ToString("F0", IC) + "," + x.endUT.ToString("F0", IC) + (x.isPredicted ? "p]" : "]"))));

            const uint pid = 812346u;
            const double shift = 4096.0;
            GhostMapPresence.TrackEndpointTailGhostBoundsForTesting(pid, 0, s.Member.RecordingId, flown.bodyName,
                flown.startUT + shift, flown.endUT + shift);
            GhostMapPresence.ghostOrbitEpochShift[pid] = shift;
            GhostMapPresence.ghostOrbitLoopShiftedPids.Add(pid);
            Assert.True(GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(pid, flown.startUT + shift + 1.0, out _, out double end));
            Assert.Equal(tail.endUT, end - shift, 3);
        }

        // A fold the stock conics do not confirm is solved again as one arc: the window keeps its turn
        // and the very conic it has without folds. The Dres folds end up to 13 m off the shell point,
        // the one arc under 1 m, so a planet with a 1 km sphere of influence (1 m tolerance) tells them apart.
        [Fact]
        public void AFoldTheStockConicsMiss_IsSolvedAgainAsOneArc()
        {
            Subject s = Load("dres-orbit-recorded");
            ReaimMissionPlan p = s.Plan;
            Vector3d entry = Read(p.ArrivalLeg, s.Target, p.RecordedArrivalUT, out Vector3d entryVel);
            Vector3d Exit()
            {
                Read(p.ParkingOrbit, s.Launch, p.RecordedSoiExitUT, out Vector3d v);
                return v;
            }
            s.Target.sphereOfInfluence = 1000.0;
            int refused = 0;
            for (long w = 0; w <= 20; w++)
            {
                double dep = s.Unit.Schedule.DepartureUTForWindow(w);
                string Solve(TransferFoldPolicy policy, out ReaimPlaybackResolver.LiveShell live)
                    => ReaimPlaybackResolver.SolveShellLive(s.Launch, s.Target, dep, s.Unit.Schedule.TofSeconds, true,
                        entry, entryVel, Exit(), false, policy, out live);
                string reason = Solve(TransferFoldPolicy.WhereSmaller, out ReaimPlaybackResolver.LiveShell on);
                if (on.Shell.PlaneReason != "fold-" + OrbitArrivalTurn.ReasonEndpoint) continue;
                refused++;
                Assert.Null(Solve(TransferFoldPolicy.Never, out ReaimPlaybackResolver.LiveShell off));
                Assert.Null(reason);
                Assert.False(on.Shell.Folded);
                Assert.Null(on.Second);
                Assert.Equal(off.Detail, on.Detail);
                Assert.Equal(Bits(new List<OrbitSegment> { ReaimOrbitSegmentConverter.ToSegment(off.First, "Sun") }),
                    Bits(new List<OrbitSegment> { ReaimOrbitSegmentConverter.ToSegment(on.First, "Sun") }));
            }
            output.WriteLine("refused " + refused);
            Assert.True(refused > 0);
        }

        // The in-game cell's folded Moho solve, before it flies.
        [Fact]
        public void TheInGameFoldedMohoCell_Passes()
        {
            Subject s = Load("moho-orbit-recorded");
            InGameTests.OrbitArrivalTurnInGameTest.FoldReading r =
                InGameTests.OrbitArrivalTurnInGameTest.ReadFoldedMohoTransfer(s.Launch, s.Target);
            output.WriteLine(string.Format(IC, "fold gap {0:R} m, end gap {1:R} m, mid {2:F2}, first inclination {3:R}",
                r.FoldGapMeters, r.EndGapMeters, r.MidDeg, r.FirstIncDeg));
            Assert.Null(r.Reason);
            Assert.True(r.FoldGapMeters < 1.0 && r.EndGapMeters < 100.0);
            Assert.InRange(r.MidDeg, 1.0, 10.0);
            Assert.True(r.FirstIncDeg < 1.0e-6);
        }

        // An arrival no turn covers never reaches the solve: one arc, its own reason, no numbers.
        [Fact]
        public void AnArrivalTheTurnDoesNotCover_SaysSo()
        {
            Subject s = Load("duna-one-recorded");
            Assert.False(s.Plan.OrbitArrivalTurnEligible || s.Plan.LandingTurnEligible);
            var lines = new List<string>();
            List<OrbitSegment> on = Build(s, 0, TransferFoldPolicy.WhereSmaller, lines);
            Assert.Equal("one", Token(lines, "transfer plane:", "legs"));
            Assert.Equal(s.Plan.OrbitArrivalTurnDecline, Token(lines, "transfer plane:", "reason"));
            Assert.Equal("NaN", Token(lines, "transfer plane:", "mid"));
            Assert.Equal(Bits(on), Bits(Build(s, 0, TransferFoldPolicy.Never, lines)));
        }
    }
}
