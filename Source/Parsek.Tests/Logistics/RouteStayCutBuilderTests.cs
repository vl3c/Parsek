using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The loop builder taking a supply route's docked time out of its loop
    /// (<see cref="Mission.DockedStayCuts"/>, plan-route-instant-docks.md 9.2) on the committed
    /// ground relay <c>rover-relay-c-recorded</c>: what the unit then repeats at, where the ghost
    /// stands either side of the cut, and that nothing at all changes while no cut is set. The
    /// scheduled, re-aimed and phase-locked units are in <c>MissionPeriodicityTests</c>
    /// (<c>Build_RouteStayCuts_*</c>).
    /// </summary>
    [Collection("Sequential")]
    public class RouteStayCutBuilderTests : IDisposable
    {
        private const double AutoInterval = 30.0;
        private const double Enabled = 5000.0;
        private readonly List<string> logLines = new List<string>();

        public RouteStayCutBuilderTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            GhostPlaybackLogic.ResetForTesting();
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private sealed class Relay
        {
            public RecordingTree Tree;
            public List<Recording> Committed;
            public Route Route;
            public List<LoopCut> PlannedCuts;
            public RouteStayCutPlan Plan;

            public Mission NewMission(double? interval = null, IReadOnlyList<LoopCut> cuts = null)
            {
                Route.LoopAnchorUT = Enabled;
                Mission mission = RouteBackingMission.BuildMission(Route, Enabled);
                if (interval.HasValue)
                    mission.LoopIntervalSeconds = interval.Value;
                mission.DockedStayCuts = cuts;
                return mission;
            }

            public LoopUnit Build(Mission mission)
            {
                GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                    new[] { mission }, new[] { Tree }, Committed, AutoInterval);
                return Assert.Single(set.UnitsByOwner).Value;
            }

            public string Signature(Mission mission)
            {
                return MissionLoopUnitBuilder.BuildSignature(new[] { mission }, new[] { Tree }, Committed, AutoInterval);
            }
        }

        private static Relay LoadRelay(Action<RecordingTree> change = null)
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                .Single(t => t.Id == RoverRelayCOracleTests.TreeId);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Route route = RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "relay-c", initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            change?.Invoke(tree);
            RouteStayCutPlan plan = RouteStayCuts.Plan(
                RouteBackingMission.ReadDockedStays(route, tree, route.ExcludedIntervalKeys,
                    b => double.NaN, b => double.NaN, b => 600000.0, out double from, out double to), from, to);
            return new Relay
            {
                Tree = tree,
                Committed = new List<Recording>(tree.Recordings.Values),
                Route = route,
                Plan = plan,
                PlannedCuts = plan.Cuts
                    .Select(c => new LoopCut { StartUT = c.StartUT, LengthSeconds = c.LengthSeconds }).ToList()
            };
        }

        private static string Describe(LoopUnit u)
        {
            return string.Join("|", new[]
            {
                u.SpanStartUT, u.SpanEndUT, u.CadenceSeconds, u.OverlapCadenceSeconds, u.PhaseAnchorUT, u.RenderSpanEndUT
            }.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)))
                + "|members=" + string.Join(",", u.MemberIndices) + "|cuts=" + (u.LoiterCuts?.Count ?? 0);
        }

        // catches: a route, loop or lane changing while the switch is off. BuildMission sets no
        // cut, so the unit reads its recorded length everywhere and the signature that keys every
        // scene's cached units holds no new token; an empty list is the same as none.
        [Fact]
        public void NoCutsSet_NothingChanges()
        {
            Relay relay = LoadRelay();
            Assert.Single(relay.PlannedCuts); // the fixture has a stay the switch-on would cut
            Mission today = RouteBackingMission.BuildMission(relay.Route, Enabled);
            Assert.Null(today.DockedStayCuts);
            Assert.Null(new Mission("m", "t", "n").DockedStayCuts);
            Assert.DoesNotContain("SC:", relay.Signature(today));

            LoopUnit unit = relay.Build(relay.NewMission());
            Assert.Null(unit.LoiterCuts);
            Assert.False(GhostPlaybackLogic.CarriesStaticCuts(unit));
            double span = unit.SpanEndUT - unit.SpanStartUT;
            Assert.Equal(162.74, span, 3);
            Assert.Equal(span, GhostPlaybackLogic.PlayedSpanSeconds(unit));
            Assert.Equal(unit.CadenceSeconds, Math.Max(relay.Route.DispatchInterval, span));
            double dock = relay.Route.RecordedDockUT;
            for (long cycle = 0; cycle < 5; cycle++)
                Assert.Equal(unit.PhaseAnchorUT + cycle * unit.CadenceSeconds + (dock - unit.SpanStartUT),
                    RouteLoopClock.ComputeClosedFormDockInstant(unit, dock, cycle));

            Mission empty = relay.NewMission(cuts: new List<LoopCut>());
            Assert.Equal(relay.Signature(relay.NewMission()), relay.Signature(empty));
            Assert.Equal(Describe(unit), Describe(relay.Build(empty)));
            Assert.DoesNotContain(logLines, l => l.Contains("stay cuts taken") || l.Contains("stay cuts refused"));
        }

        // catches: docked time left out of a route's run while another ship of the launch, a kerbal or a
        // probe the run draws, drives or flies: all of them play on one clock, so it would jump.
        [Theory]
        [InlineData("stands", null)]
        [InlineData("drives", MissionStayCuts.KeptOtherMoves)]
        [InlineData("orbits", MissionStayCuts.KeptOtherInFlight)]
        [InlineData("leaves", MissionStayCuts.KeptOtherComesOrGoes)]
        public void AnotherShipDuringTheStay_KeepsItWhole(string what, string reason)
        {
            LoopCut cut = Assert.Single(LoadRelay().PlannedCuts);
            // A flight that is also there before or after the stay keeps it for the run's own rows.
            double edge = what == "orbits" ? 5.0 : -20.0;
            double from = cut.StartUT + edge, to = cut.StartUT + cut.LengthSeconds - edge;
            Relay relay = LoadRelay(tree =>
            {
                TrajectoryPoint place = tree.Recordings[tree.RootRecordingId].Points[0];
                var other = new Recording
                {
                    RecordingId = "other", TreeId = tree.Id, VesselName = "Other", VesselPersistentId = 77u,
                    ExplicitStartUT = from, ExplicitEndUT = what == "leaves" ? cut.StartUT + 10.0 : to
                };
                if (what == "orbits")
                    other.OrbitSegments.Add(new OrbitSegment
                    {
                        bodyName = "Kerbin", semiMajorAxis = 700000.0, eccentricity = 0.01, startUT = from, endUT = to
                    });
                else
                    other.TrackSections.Add(OnTheGround(place, from, other.ExplicitEndUT, what == "drives" ? 100.0 : 0.0));
                tree.AddOrReplaceRecording(other);
            });

            if (reason == null)
            {
                Assert.Equal(cut.LengthSeconds, Assert.Single(relay.PlannedCuts).LengthSeconds, 6);
                return;
            }
            Assert.Empty(relay.PlannedCuts);
            RouteKeptStay kept = Assert.Single(relay.Plan.Kept);
            Assert.Equal(reason + "/other", kept.Reason + "/" + kept.Stay.OtherShipRecordingId);
            Assert.Contains(reason + " ship=other]", RouteStayCuts.FormatLogLine("r", 0.0, 1000.0, relay.Plan));
        }

        private static TrackSection OnTheGround(TrajectoryPoint place, double startUT, double endUT, double metresNorth)
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 10; i++)
            {
                TrajectoryPoint p = place;
                p.ut = startUT + (endUT - startUT) * i / 10.0;
                p.latitude += metresNorth * i / 10.0 / (600000.0 * Math.PI / 180.0);
                frames.Add(p);
            }
            return new TrackSection
            {
                environment = SegmentEnvironment.SurfaceMobile, referenceFrame = ReferenceFrame.Absolute,
                startUT = startUT, endUT = endUT, frames = frames
            };
        }

        // catches: the shortest repeat still floored at the recorded 162.74 s, a chosen longer
        // interval lost, or a cut unit that overlaps itself (its copies are placed without the
        // cuts). The interval of the last row is under the cut run and is raised to it.
        [Theory]
        [InlineData(116.02, 116.02)]
        [InlineData(348.06, 348.06)]
        [InlineData(162.74, 162.74)]
        [InlineData(40.0, 116.02)]
        public void CutRun_RepeatsAsFastAsItPlays(double interval, double cadence)
        {
            Relay relay = LoadRelay();
            LoopUnit unit = relay.Build(relay.NewMission(interval, relay.PlannedCuts));

            Assert.True(GhostPlaybackLogic.CarriesStaticCuts(unit));
            Assert.Equal(116.02, GhostPlaybackLogic.PlayedSpanSeconds(unit), 3);
            Assert.Equal(cadence, unit.CadenceSeconds, 3);
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(unit));
            Assert.Equal(162.74, unit.SpanEndUT - unit.SpanStartUT, 3);
            // Second dock 116.02 s after a launch.
            Assert.Equal(unit.PhaseAnchorUT + unit.CadenceSeconds + 116.02,
                RouteLoopClock.ComputeClosedFormDockInstant(unit, relay.Route.RecordedDockUT, 1), 3);
            Assert.Contains(logLines, l => l.Contains("[Mission]") && l.Contains("stay cuts taken cuts=1 cut=46.72s"));
        }

        // catches: a set of cached units outliving a change of its cuts.
        [Fact]
        public void Signature_FollowsTheCuts()
        {
            Relay relay = LoadRelay();
            string none = relay.Signature(relay.NewMission());
            string planned = relay.Signature(relay.NewMission(cuts: relay.PlannedCuts));
            LoopCut c = relay.PlannedCuts[0];
            string longer = relay.Signature(relay.NewMission(cuts: new List<LoopCut>
                { new LoopCut { StartUT = c.StartUT, LengthSeconds = c.LengthSeconds + 1.0 } }));
            Assert.Equal(3, new HashSet<string> { none, planned, longer }.Count);
            Assert.Equal(none, planned.Replace("SC:" + c.StartUT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                + "+" + c.LengthSeconds.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ",|", ""));
        }

        // catches: cuts the clock cannot walk put on a unit, or a unit that refused them left on
        // the shorter cadence (it would play 162.74 s every 116 s, two ghosts).
        [Theory]
        [InlineData(160.0, 40.0, 190.0, 20.0)]
        [InlineData(180.0, 10.0, 160.0, 10.0)]
        [InlineData(90.0, 40.0, 180.0, 10.0)]
        [InlineData(160.0, 10.0, 270.0, 20.0)]
        [InlineData(160.0, 0.0, 180.0, 10.0)]
        [InlineData(double.NaN, 10.0, 180.0, 10.0)]
        [InlineData(160.0, double.NaN, 180.0, 10.0)]
        public void CutsTheClockCannotWalk_AreRefused_AndTheUnitKeepsItsRecordedRun(
            double start1, double length1, double start2, double length2)
        {
            Relay relay = LoadRelay();
            var cuts = new List<LoopCut>
            {
                new LoopCut { StartUT = start1, LengthSeconds = length1 },
                new LoopCut { StartUT = start2, LengthSeconds = length2 }
            };
            LoopUnit refused = relay.Build(relay.NewMission(116.02, cuts));

            Assert.Equal(Describe(relay.Build(relay.NewMission(116.02))), Describe(refused));
            Assert.Equal(162.74, refused.CadenceSeconds, 3);
            Assert.Contains(logLines, l => l.Contains("stay cuts refused: " + MissionRelaunchSchedule.StayCuts.RefusalInvalid));
        }

        // catches: a cut that leaves nothing of the run.
        [Fact]
        public void ACutOfTheWholeRun_IsRefused()
        {
            var whole = new List<LoopCut> { new LoopCut { StartUT = 100.0, LengthSeconds = 50.0 } };
            Assert.Equal(MissionRelaunchSchedule.StayCuts.RefusalInvalid,
                MissionLoopUnitBuilder.RefuseRouteStayCuts(whole, 0, null, false, false, 100.0, 150.0));
            Assert.Null(MissionLoopUnitBuilder.RefuseRouteStayCuts(whole, 0, null, false, false, 100.0, 150.1));
        }

        // ------------------------------------------------------------------
        // Where the ghost stands either side of a cut
        // ------------------------------------------------------------------

        // The recorded UT the unit plays just before and just after its one cut, live 20 ms apart.
        private static void AroundTheCut(LoopUnit unit, out double before, out double after)
        {
            double live = unit.PhaseAnchorUT + 3 * unit.CadenceSeconds + (unit.LoiterCuts[0].StartUT - unit.SpanStartUT);
            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, live - 0.01, out before, out _, out _));
            Assert.True(RouteLoopClock.TryGetRouteLoopState(unit, live + 0.01, out after, out _, out _));
            Assert.Equal(unit.LoiterCuts[0].LengthSeconds + 0.02, after - before, 6);
        }

        private static double GroundMetres(Recording rec, double utA, double utB)
        {
            At(rec, utA, out double latA, out double lonA);
            At(rec, utB, out double latB, out double lonB);
            const double metresPerDegree = 600000.0 * Math.PI / 180.0;
            double north = (latB - latA) * metresPerDegree;
            double east = (lonB - lonA) * metresPerDegree * Math.Cos(latA * Math.PI / 180.0);
            return Math.Sqrt(north * north + east * east);
        }

        private static void At(Recording rec, double ut, out double lat, out double lon)
        {
            int cached = 0;
            Assert.True(TrajectoryMath.InterpolatePoints(rec.Points, ref cached, ut,
                out TrajectoryPoint a, out TrajectoryPoint b, out float t));
            lat = a.latitude + (b.latitude - a.latitude) * t;
            lon = a.longitude + (b.longitude - a.longitude) * t;
        }

        // The member drawn at a recorded UT. The fixture's own points there are body-fixed.
        private static Recording DrawnAt(Relay relay, LoopUnit unit, double ut)
        {
            foreach (int i in unit.MemberIndices)
            {
                Recording rec = relay.Committed[i];
                if (ut < unit.MemberStartUT(i, rec.StartUT) || ut > unit.MemberEndUT(i, rec.EndUT) || rec.Points.Count < 2
                    || rec.Points[0].ut > ut || rec.Points[rec.Points.Count - 1].ut < ut)
                    continue;
                Assert.DoesNotContain(rec.TrackSections, s => s.startUT <= ut && s.endUT >= ut
                    && s.referenceFrame != ReferenceFrame.Absolute);
                return rec;
            }
            throw new InvalidOperationException("no member at " + ut);
        }

        // catches: the ghost jumping where the docked time is left out. Control: the same length
        // taken from the drive to the depot moves it many metres in one frame, so the measure sees
        // a jump when there is one.
        [Fact]
        public void GroundStay_TheGhostStandsStillAcrossTheCut()
        {
            Relay relay = LoadRelay();
            LoopUnit unit = relay.Build(relay.NewMission(116.02, relay.PlannedCuts));
            AroundTheCut(unit, out double before, out double after);
            Assert.Equal(160.81, before, 2);
            Assert.Equal(207.55, after, 2);
            Recording docked = DrawnAt(relay, unit, before);
            Assert.Same(docked, DrawnAt(relay, unit, after));
            double metres = GroundMetres(docked, before, after);
            // The recorded rover itself settles 0.18 m on its wheels over the 46.7 s left out.
            Assert.True(metres < 0.25, $"the docked rover moved {metres} m across the cut");

            LoopUnit wrong = relay.Build(relay.NewMission(200.0, new List<LoopCut>
                { new LoopCut { StartUT = 115.0, LengthSeconds = 30.0 } }));
            AroundTheCut(wrong, out before, out after);
            double jump = GroundMetres(DrawnAt(relay, wrong, before), before, after);
            Assert.True(jump > 20.0, $"the control moved only {jump} m");
        }

        // catches: the clock landing off the orbit's phase after a station cut (step 3's cuts are
        // whole laps): two whole laps leave the ship in place, one and a half put it on the other
        // side of the planet.
        [Fact]
        public void StationCut_OnlyWholeLapsLeaveTheShipInPlace()
        {
            const double mu = 3.5316e12;
            const double sma = 700000.0;
            double lap = DockedOrbitReader.OrbitalPeriod(sma, mu);
            var orbit = new OrbitSegment
            {
                bodyName = "Kerbin", semiMajorAxis = sma, eccentricity = 0.01, inclination = 5.0,
                epoch = 0.0, startUT = 0.0, endUT = 20000.0
            };
            Assert.True(JumpMetres(orbit, mu, 2.0 * lap) < 100.0);
            Assert.True(JumpMetres(orbit, mu, 1.5 * lap) > 1.3e6);
        }

        private static double JumpMetres(OrbitSegment orbit, double mu, double cut)
        {
            var unit = new LoopUnit(0, new[] { 0 }, 0.0, 20000.0, 20000.0, 50000.0, 20000.0, null, null, null, null,
                new List<LoopCut> { new LoopCut { StartUT = 3000.0, LengthSeconds = cut } });
            AroundTheCut(unit, out double before, out double after);
            Assert.True(BallisticExtrapolator.TryPropagate(orbit, mu, before, out Vector3d a, out _));
            Assert.True(BallisticExtrapolator.TryPropagate(orbit, mu, after, out Vector3d b, out _));
            return (b - a).magnitude;
        }
    }
}
