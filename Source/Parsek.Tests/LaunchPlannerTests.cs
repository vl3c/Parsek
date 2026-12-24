using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The table that chooses how a loop or a supply route is launched (<see cref="LaunchPlanner"/>):
    /// its order, the situations its rows name, what each method refuses and that a refusal leaves
    /// nothing behind. The requests are the ones real builds of recorded flights make.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchPlannerTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();

        public LaunchPlannerTests()
        {
            Reset();
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            StationLadder.GroundLaunchesTurnForTesting = true;
        }

        public void Dispose()
        {
            Reset();
            StationLadder.GroundLaunchesTurnForTesting = null;
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.SuppressLogging = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        // ---- the table ----

        [Fact]
        public void TheTable_IsInThisOrder()
        {
            Assert.Equal(new[] { "both-stations", "turned-ground-launch", "whole-periods", "between-planets" },
                MissionLoopUnitBuilder.LaunchMethods.Select(m => m.Name));
        }

        [Fact]
        public void EveryRow_NamesSituationsOfTheRulesFile()
        {
            string rules = File.ReadAllText(Path.Combine(FixtureCorpus.HarnessSavesRoot(),
                "..", "..", "..", "docs", "dev", "route-and-loop-rules.md"));
            var known = new HashSet<string>(Regex.Matches(rules, @"^## \d+\. `([a-z-]+)`:", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value));
            Assert.True(known.Count >= 16);
            foreach (LaunchMethod method in MissionLoopUnitBuilder.LaunchMethods)
            {
                Assert.NotEmpty(method.Situations);
                Assert.Empty(method.Situations.Where(s => !known.Contains(s)));
            }
            // The two situations no way to time a launch is for: they are not looped as such, or a
            // rule about the waits and not about the launch.
            Assert.Equal(new[] { "fits-no-rule", "long-wait" },
                known.Except(MissionLoopUnitBuilder.LaunchMethods.SelectMany(m => m.Situations)).OrderBy(s => s, StringComparer.Ordinal));
        }

        // ---- choosing ----

        private static LaunchPlanRequest AnyRequest() => new LaunchPlanRequest
        {
            Mission = new Mission("m", "t", "Any"),
        };

        // catches: a method that wrote half a plan and then refused, its values reaching the unit.
        [Fact]
        public void ARefusingMethod_LeavesThePlanAsItWas()
        {
            LaunchPlan asRecorded = LaunchPlan.AsRecorded(10.0, 20.0, 30.0);
            string before = MissionTripTestSupport.Describe(asRecorded);
            LaunchPlan seen = null;
            var spoils = new LaunchMethod("spoils", (in LaunchPlanRequest r, LaunchPlan l) =>
            {
                l.PhaseAnchorUT = 1.0;
                l.PhaseLocked = true;
                l.TransferMemberIndex = 3;
                l.LoiterCuts = new List<GhostPlaybackLogic.LoopCut>();
                l.LaunchHold.Engaged = true;
                l.Descent.EndUT = 5.0;
                l.Unreserved.CadenceSeconds = 6.0;
                return "no";
            });
            var looks = new LaunchMethod("looks", (in LaunchPlanRequest r, LaunchPlan l) =>
            {
                seen = l;
                return "no";
            });
            LaunchPlan chosen = LaunchPlanner.Choose(new[] { spoils, looks }, AnyRequest(), asRecorded, false);
            Assert.Equal(before, MissionTripTestSupport.Describe(seen));
            Assert.Same(asRecorded, chosen);
            Assert.Equal(before, MissionTripTestSupport.Describe(chosen));
        }

        [Fact]
        public void TheFirstMethodThatApplies_Wins_AndTheLineNamesTheRefusals()
        {
            Capture();
            int asked = 0;
            LaunchMethod Refuses(string name, string why) => new LaunchMethod(name, (in LaunchPlanRequest r, LaunchPlan l) => why);
            LaunchMethod Takes(string name, double anchor) => new LaunchMethod(name, (in LaunchPlanRequest r, LaunchPlan l) =>
            {
                asked++;
                l.PhaseAnchorUT = anchor;
                return null;
            });
            LaunchPlan plan = LaunchPlanner.Choose(
                new[] { Refuses("a", "x"), Refuses("b", "y"), Takes("c", 7.0), Takes("d", 8.0) },
                AnyRequest(), LaunchPlan.AsRecorded(1.0, 2.0, 3.0), true);
            Assert.Equal(7.0, plan.PhaseAnchorUT);
            Assert.Equal(1, asked);
            Assert.EndsWith("Launch plan: mission='Any' method=c refused=[a: x; b: y]", Assert.Single(lines));

            lines.Clear();
            LaunchPlanner.Choose(new[] { Refuses("a", "x") }, AnyRequest(), LaunchPlan.AsRecorded(1.0, 2.0, 3.0), true);
            Assert.EndsWith("Launch plan: mission='Any' method=none refused=[a: x]", Assert.Single(lines));
        }

        [Fact]
        public void ABuildWithItsLogOff_WritesNoLine()
        {
            Capture();
            MissionLoopUnitBuilder.SuppressLogging = true;
            BuildPadRoute();
            BuildPlanetLoop();
            Assert.Empty(lines);
        }

        // ---- which method times which flight ----

        [Fact]
        public void ARealBuild_SaysOnceWhichMethodTimedIt()
        {
            Capture();
            BuildStationRoute();
            Assert.Contains("method=both-stations refused=[]", Line());
            lines.Clear();
            BuildPadRoute();
            Assert.Contains("method=turned-ground-launch refused=[both-stations: starts-at-no-station]", Line());
            lines.Clear();
            StationLadder.GroundLaunchesTurnForTesting = false;
            BuildPadRoute();
            Assert.Contains("method=whole-periods refused=[both-stations: starts-at-no-station; "
                + "turned-ground-launch: ground-launch-not-turned]", Line());
            lines.Clear();
            StationLadder.GroundLaunchesTurnForTesting = true;
            BuildPlanetLoop();
            Assert.Contains("method=between-planets refused=[both-stations: no-destination-station; "
                + "turned-ground-launch: not-ground-to-one-station; whole-periods: to-another-planet]", Line());
            lines.Clear();
            MissionLoopUnitBuilderTests.BuildFlownDunaDirectUnit(forceFaithful: true);
            Assert.Contains("method=none", Line());
            Assert.Contains("; between-planets: forced-faithful]", Line());
        }

        // ---- what each method refuses, one change to a request it takes ----

        private delegate void Change(ref LaunchPlanRequest request);

        private static void Refuses(LaunchMethod method, LaunchPlanRequest request, string token, Change change)
        {
            change(ref request);
            Assert.Equal(token, method.Apply(request, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
        }

        [Fact]
        public void BothStations_Refuses()
        {
            LaunchMethod method = MissionLoopUnitBuilder.LaunchMethods[0];
            LaunchPlanRequest taken = RequestOf(BuildStationRoute);
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            Refuses(method, taken, "no-destination-station", (ref LaunchPlanRequest r) => r.Trip = null);
            Refuses(method, taken, "starts-at-no-station", (ref LaunchPlanRequest r) => r.OriginRead = false);
            Refuses(method, taken, "stations-not-timed", (ref LaunchPlanRequest r) => r.OriginLock = default);
            Refuses(method, taken, "no-schedule", (ref LaunchPlanRequest r) => r.ReferenceUT = double.NaN);
            Refuses(method, taken, "base-deferred", (ref LaunchPlanRequest r) => r.Mission.RouteLadderBaseDeferred = true);
        }

        [Fact]
        public void TurnedGroundLaunch_Refuses()
        {
            LaunchMethod method = MissionLoopUnitBuilder.LaunchMethods[1];
            LaunchPlanRequest taken = RequestOf(BuildPadRoute);
            var source = new ChangedStations(taken.Bodies);
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            Refuses(method, taken, "ground-launch-not-turned", (ref LaunchPlanRequest r) => r.Settings = default);
            Refuses(method, taken, "not-ground-to-one-station",
                (ref LaunchPlanRequest r) => r.Extraction.LaunchBodyName = "Mun");
            Refuses(method, taken, "station-not-locked",
                (ref LaunchPlanRequest r) => r.StationLock.State = StationLockState.NotMatched);
            Refuses(method, taken, "docked-time-left-out",
                (ref LaunchPlanRequest r) => r.DockedCuts = new List<GhostPlaybackLogic.LoopCut> { default });
            Refuses(method, taken, "body-turning-unknown", (ref LaunchPlanRequest r) =>
                r.Bodies = new ChangedStations(source) { NoTurning = true });
            Refuses(method, taken, "no-pass-over-the-site", (ref LaunchPlanRequest r) =>
                r.Bodies = new ChangedStations(source) { Orbit = o => default });
            Refuses(method, taken, "rarer-than-waiting", (ref LaunchPlanRequest r) =>
            {
                r.StationLock.LeadSeconds = 0.0;
                r.Bodies = new ChangedStations(source)
                {
                    Orbit = o => { o.Elements.inclination = 60.0; return o; },
                };
            });
            Refuses(method, taken, "no-schedule", (ref LaunchPlanRequest r) => r.ReferenceUT = double.NaN);
            Refuses(method, taken, "leaves-the-body", (ref LaunchPlanRequest r) =>
                r.Committed[r.MemberIndices[0]].OrbitSegments.Add(new OrbitSegment { bodyName = "Mun" }));
            Refuses(method, taken, "base-deferred", (ref LaunchPlanRequest r) => r.Mission.RouteLadderBaseDeferred = true);
        }

        [Fact]
        public void WholePeriods_Refuses()
        {
            LaunchMethod method = MissionLoopUnitBuilder.LaunchMethods[2];
            StationLadder.GroundLaunchesTurnForTesting = false;
            LaunchPlanRequest taken = RequestOf(BuildPadRoute);
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            void With(string token, Support support) => Refuses(method, taken, token, (ref LaunchPlanRequest r) =>
                r.Periods = new PeriodicitySolution { Support = support, P = double.NaN, NextWindowUT = double.NaN });
            With("to-another-planet", Support.UnsupportedCrossParent);
            With("station-not-usable", Support.UnsupportedRendezvous);
            With("no-common-period", Support.Supported);
        }

        [Fact]
        public void BetweenPlanets_Refuses()
        {
            LaunchMethod method = MissionLoopUnitBuilder.LaunchMethods[3];
            LaunchPlanRequest taken = RequestOf(BuildPlanetLoop);
            LaunchPlan plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
            Assert.Null(method.Apply(taken, plan));
            Assert.True(plan.Reaim.HasValue && plan.ReaimSchedule.HasValue && !plan.PhaseLocked);
            Refuses(method, taken, "forced-faithful", (ref LaunchPlanRequest r) => r.ForceFaithful = true);
            Refuses(method, taken, "no-transfer-windows", (ref LaunchPlanRequest r) => r.SpanEndUT = double.NaN);
            Refuses(method, RequestOf(BuildPadRoute), "no-planet-transfer", (ref LaunchPlanRequest r) => { });
        }

        // ---- the settings ----

        [Fact]
        public void TheSettings_TellALoopFromARoute()
        {
            LaunchPlanRequest loop = RequestOf(BuildPlanetLoop), route = RequestOf(BuildPadRoute);
            Assert.False(loop.Settings.MayCircle || loop.Settings.OneShipAtATime);
            Assert.True(loop.Settings.TimesLoneStation && loop.Settings.LeavesWithItsMoon);
            Assert.True(loop.Settings.CountsFromItsAnchor && loop.Settings.TurnsGroundLaunch);
            Assert.False(route.Settings.CountsFromItsAnchor);
            // The one switch that gives a loop its timing from before 1.0.6; a route does not read it.
            LaunchSettings before = LaunchSettings.For(loop.Mission, loopsFollowStations: false);
            Assert.False(before.TurnsGroundLaunch || before.UsesTripStations);
            Assert.True(before.TimesLoneStation && before.LeavesWithItsMoon);
            LaunchSettings routeBefore = LaunchSettings.For(route.Mission, loopsFollowStations: false);
            Assert.True(routeBefore.TurnsGroundLaunch && routeBefore.UsesTripStations);
            Assert.True(route.Settings.MayCircle && route.Settings.OneShipAtATime && route.Settings.TurnsGroundLaunch);
            Assert.False(route.Settings.TimesLoneStation || route.Settings.LeavesWithItsMoon);
            foreach (LaunchPlanRequest r in new[] { loop, route })
            {
                Assert.Equal(TripTiming.UsesTripStations(r.Mission), r.Settings.UsesTripStations);
                Assert.Equal(r.Mission.LoopFliesTrueWindows, r.Settings.FliesTrueWindows);
            }
            LaunchSettings none = LaunchSettings.For(null);
            Assert.False(none.UsesTripStations || none.MayCircle || none.OneShipAtATime || none.TurnsGroundLaunch
                || none.TimesLoneStation || none.LeavesWithItsMoon || none.FliesTrueWindows || none.CountsFromItsAnchor);
        }

        // ---- helpers ----

        private void Capture()
        {
            ParsekLog.TestSinkForTesting = l => { if (l.Contains("Launch plan: ")) lines.Add(l); };
            ParsekLog.VerboseOverrideForTesting = true;
        }

        private string Line() => Assert.Single(lines);

        private static void BuildStationRoute()
        {
            F.Loaded f = F.Load();
            Mission mission = RouteBackingMission.BuildMission(RouteStationLadderFixtureTests.Lsd6Route(f), 5000.0);
            Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner);
        }

        private static void BuildPadRoute()
        {
            RecordingStore.ResetForTesting();
            StationOverheadTests.Schedule(out _, out _);
        }

        private static void BuildPlanetLoop() => MissionLoopUnitBuilderTests.BuildFlownDunaDirectUnit(forceFaithful: false);

        // The request a real build makes, taken by a first row that refuses.
        private static LaunchPlanRequest RequestOf(Action build)
        {
            LaunchPlanRequest taken = default;
            LaunchMethod first = MissionLoopUnitBuilder.LaunchMethods[0];
            MissionLoopUnitBuilder.LaunchMethods[0] = new LaunchMethod("spy", (in LaunchPlanRequest r, LaunchPlan l) =>
            {
                taken = r;
                return "no";
            });
            try
            {
                build();
            }
            finally
            {
                MissionLoopUnitBuilder.LaunchMethods[0] = first;
            }
            Assert.NotNull(taken.Mission);
            return taken;
        }

        private sealed class ChangedStations : IBodyInfo, IStationGeometrySource
        {
            private readonly IBodyInfo b;
            private readonly IStationGeometrySource s;
            public Func<StationLiveOrbit, StationLiveOrbit> Orbit = o => o;
            public bool NoTurning;

            public ChangedStations(IBodyInfo of)
            {
                b = of;
                s = (IStationGeometrySource)of;
            }

            public double RotationPeriod(string n) => b.RotationPeriod(n);
            public double OrbitPeriod(string n) => b.OrbitPeriod(n);
            public string ReferenceBodyName(string n) => b.ReferenceBodyName(n);
            public double SoiRadius(string n) => b.SoiRadius(n);
            public double OrbitalVelocity(string n) => b.OrbitalVelocity(n);
            public double GravParameter(string n) => b.GravParameter(n);
            public double Radius(string n) => b.Radius(n);
            public bool TryGetVesselOrbit(uint pid, string g, out double p, out string body) => b.TryGetVesselOrbit(pid, g, out p, out body);
            public TrajectoryMath.BoundaryFrame.BodyRotation? BodyRotationOf(string n) => NoTurning ? null : s.BodyRotationOf(n);
            public StationLiveOrbit ReadStationOrbit(uint pid, string g) => Orbit(s.ReadStationOrbit(pid, g));
        }
    }
}
