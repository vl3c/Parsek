using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Logistics;
using Parsek.Tests.Generators;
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
            Assert.Equal(new[] { "long-wait", "ground-on-the-way", "both-stations", "ground-between-stations", "longer-low-orbit", "turned-ground-launch", "station-to-ground", "moon-station", "turned-to-moon", "tour", "each-stop", "whole-periods", "between-planets", "direct-tour" },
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
            Assert.Empty(known.Except(MissionLoopUnitBuilder.LaunchMethods.SelectMany(m => m.Situations)));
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
            Assert.Contains("method=both-stations refused=[long-wait: no-long-wait; ground-on-the-way: no-ground-between-its-stations]", Line());
            lines.Clear();
            BuildPadRoute();
            Assert.Contains("method=turned-ground-launch refused=[long-wait: no-long-wait; ground-on-the-way: no-ground-between-its-stations; both-stations: starts-at-no-station; ground-between-stations: starts-at-no-station; longer-low-orbit: no-sooner-by-a-longer-low-orbit]", Line());
            lines.Clear();
            StationLadder.GroundLaunchesTurnForTesting = false;
            BuildPadRoute();
            Assert.Contains("method=whole-periods refused=[long-wait: no-long-wait; ground-on-the-way: no-ground-between-its-stations; both-stations: starts-at-no-station; ground-between-stations: starts-at-no-station; longer-low-orbit: ground-launch-not-turned; "
                + "turned-ground-launch: ground-launch-not-turned; station-to-ground: starts-at-no-station; moon-station: no-destination-station; turned-to-moon: not-a-planet-and-its-moon; tour: no-ship-flies-round-the-sun; each-stop: waits-at-one-stop-only]", Line());
            lines.Clear();
            BuildMunLoop();
            Assert.Contains("method=turned-to-moon refused=[long-wait: no-common-parent; ground-on-the-way: no-ground-between-its-stations; both-stations: no-destination-station; ground-between-stations: starts-at-no-station; longer-low-orbit: ground-launch-not-turned; "
                + "turned-ground-launch: ground-launch-not-turned; station-to-ground: starts-at-no-station; moon-station: no-destination-station]", Line());
            lines.Clear();
            StationLadder.GroundLaunchesTurnForTesting = true;
            BuildPlanetLoop();
            Assert.Contains("method=between-planets refused=[long-wait: no-ship-flies-round-the-sun; ground-on-the-way: no-ground-between-its-stations; both-stations: no-destination-station; ground-between-stations: starts-at-no-station; longer-low-orbit: not-ground-to-one-station; "
                + "turned-ground-launch: not-ground-to-one-station; station-to-ground: starts-at-no-station; moon-station: no-destination-station; turned-to-moon: not-a-planet-and-its-moon; tour: no-ship-flies-round-the-sun; each-stop: no-ship-flies-round-the-sun; whole-periods: to-another-planet]", Line());
            lines.Clear();
            MissionLoopUnitBuilderTests.BuildFlownDunaDirectUnit(forceFaithful: true);
            Assert.Contains("method=none", Line());
            Assert.Contains("; between-planets: forced-faithful; direct-tour: forced-faithful]", Line());
        }

        // ---- what each method refuses, one change to a request it takes ----

        internal delegate void Change(ref LaunchPlanRequest request);

        internal static void Refuses(LaunchMethod method, LaunchPlanRequest request, string token, Change change)
        {
            change(ref request);
            Assert.Equal(token, method.Apply(request, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
        }

        [Fact]
        public void GroundOnTheWay_Refuses()
        {
            LaunchMethod method = Method("ground-on-the-way");
            LaunchPlanRequest taken = RequestOf(BuildStationRoute);
            Assert.Equal("no-ground-between-its-stations", method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            Refuses(method, taken, "no-ground-between-its-stations", (ref LaunchPlanRequest r) => r.Trip = null);
        }

        [Fact]
        public void BothStations_Refuses()
        {
            LaunchMethod method = Method("both-stations");
            LaunchPlanRequest taken = RequestOf(BuildStationRoute);
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            Refuses(method, taken, "no-destination-station", (ref LaunchPlanRequest r) => r.Trip = null);
            Refuses(method, taken, "starts-at-no-station", (ref LaunchPlanRequest r) => r.OriginRead = false);
            Refuses(method, taken, "stations-not-timed", (ref LaunchPlanRequest r) => r.OriginLock = default);
            Refuses(method, taken, "no-schedule", (ref LaunchPlanRequest r) => r.ReferenceUT = double.NaN);
            Refuses(method, taken, "base-deferred", (ref LaunchPlanRequest r) => r.Mission.RouteLadderBaseDeferred = true);
        }

        [Fact]
        public void LongerLowOrbit_Refuses()
        {
            LaunchMethod method = Method("longer-low-orbit");
            LaunchPlanRequest taken = RequestOf(BuildPadRoute);
            Refuses(method, taken, "ground-launch-not-turned", (ref LaunchPlanRequest r) => r.Settings = default);
            Refuses(method, taken, "timed-as-before", (ref LaunchPlanRequest r) =>
                r.Settings = LaunchSettings.For(r.Mission, UnitTiming.Earlier()));
            Refuses(method, taken, "not-ground-to-one-station",
                (ref LaunchPlanRequest r) => r.Extraction.LaunchBodyName = "Mun");
            Refuses(method, taken, "station-not-locked",
                (ref LaunchPlanRequest r) => r.StationLock.State = StationLockState.NotMatched);
            Refuses(method, taken, "docked-time-left-out",
                (ref LaunchPlanRequest r) => r.DockedCuts = new List<GhostPlaybackLogic.LoopCut> { default });
            Refuses(method, taken, "no-sooner-by-a-longer-low-orbit", (ref LaunchPlanRequest r) => { });
            Refuses(method, taken, "no-low-orbit-to-wait-in", (ref LaunchPlanRequest r) =>
            {
                foreach (int m in r.MemberIndices)
                    r.Committed[m].OrbitSegments.Clear();
            });
            Refuses(method, taken, "base-deferred", (ref LaunchPlanRequest r) => r.Mission.RouteLadderBaseDeferred = true);
        }

        [Fact]
        public void TurnedGroundLaunch_Refuses()
        {
            LaunchMethod method = Method("turned-ground-launch");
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

        // A docking ship, a direct flight and a flight round one planet go on to the rows after it.
        [Fact]
        public void Tour_Refuses()
        {
            LaunchMethod method = Method("tour");
            MissionTrip docks = RequestOf(BuildStationRoute).Trip;
            using (LoopRules.LoopWorld world = LoopRules.LoopWorld.Stock())
            {
                LaunchPlanRequest Of(string flight) => RequestOf(() =>
                {
                    LoopRules.LoopFlight.ResetProduct();
                    LoopRules.ForgedFlights.Make(world, flight).PutInStore();
                    LoopRules.LoopFlight.FromStore(world, flight).Loop();
                });
                LaunchPlanRequest taken = Of("kerbin-duna-and-back");
                LaunchPlan plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
                Assert.Null(method.Apply(taken, plan));
                Assert.True(plan.RelaunchSchedule.DrawsEachLaunch && plan.ReaimSchedule == null && !plan.PhaseLocked);
                Refuses(method, taken, "forced-faithful", (ref LaunchPlanRequest r) => r.ForceFaithful = true);
                Refuses(method, taken, "meets-a-station", (ref LaunchPlanRequest r) => r.Trip = docks);
                Refuses(method, taken, "meets-a-station", (ref LaunchPlanRequest r) => r.OriginRead = true);
                Refuses(method, taken, "meets-a-station", (ref LaunchPlanRequest r) => r.StationLock.HaveCandidate = true);
                Refuses(method, taken, "meets-a-station",
                    // A loop's are played; a supply route's own switch decides about its cuts.
                    (ref LaunchPlanRequest r) => { r.DockedCuts = new List<GhostPlaybackLogic.LoopCut> { default }; r.Settings = LaunchSettings.For(new Mission("route-backing", r.Mission.TreeId, "route")); });
                Refuses(method, taken, "finishes-earlier-run",
                    (ref LaunchPlanRequest r) => r.Settings = LaunchSettings.For(r.Mission, UnitTiming.Earlier()));
                Refuses(method, Of("kerbin-duna-orbit"), "direct", (ref LaunchPlanRequest r) => { });
                Refuses(method, Of("sun-orbit-duna"), "starts-round-the-sun", (ref LaunchPlanRequest r) => { });
                Refuses(method, Of("kerbin-mun-and-back"), "no-ship-flies-round-the-sun", (ref LaunchPlanRequest r) => { });
            }
        }

        // A flight with nothing to wait for between its launch and its end goes on to the rows after it.
        [Fact]
        public void EachStop_Refuses()
        {
            LaunchMethod method = Method("each-stop");
            using (LoopRules.LoopWorld world = LoopRules.LoopWorld.Stock())
            {
                LaunchPlanRequest Of(string flight) => RequestOf(() =>
                {
                    LoopRules.LoopFlight.ResetProduct();
                    LoopRules.ForgedFlights.Play(world, flight, false);
                });
                LaunchPlanRequest taken = Of("kerbin-two-mun-stations");
                LaunchPlan plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
                Assert.Null(method.Apply(taken, plan));
                Assert.True(plan.RelaunchSchedule.DrawsEachLaunch);
                Refuses(method, taken, "forced-faithful", (ref LaunchPlanRequest r) => r.ForceFaithful = true);
                Refuses(method, taken, "waits-at-one-stop-only",
                    (ref LaunchPlanRequest r) => r.Settings = LaunchSettings.For(r.Mission, default(UnitTiming).AsOf106()));
                Refuses(method, Of("kerbin-orbit"), "no-stop-to-wait-at", (ref LaunchPlanRequest r) => { });
            }
        }

        [Fact]
        public void TurnedToMoon_Refuses()
        {
            LaunchMethod method = Method("turned-to-moon");
            LaunchPlanRequest taken = RequestOf(BuildMunLoop);
            LaunchPlan plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
            Assert.Null(method.Apply(taken, plan));
            Assert.True(plan.PhaseLocked && plan.RelaunchSchedule != null && plan.CadenceSeconds >= taken.Span);
            Refuses(method, taken, "timed-as-before", (ref LaunchPlanRequest r) =>
                r.Settings = LaunchSettings.For(r.Mission, UnitTiming.Earlier()));
            Refuses(method, taken, "starts-at-a-station", (ref LaunchPlanRequest r) =>
                r.Trip = RequestOf(BuildStationRoute).Trip);
            Refuses(method, taken, "meets-a-station-in-orbit", (ref LaunchPlanRequest r) =>
                r.StationLock.State = StationLockState.MultipleStations);
            Refuses(method, taken, "not-a-planet-and-its-moon", (ref LaunchPlanRequest r) =>
                r.Bodies = new ChangedStations(r.Bodies));
            Refuses(method, taken, "no-schedule", (ref LaunchPlanRequest r) => r.ReferenceUT = double.NaN);
            Refuses(method, taken, "several-at-once", (ref LaunchPlanRequest r) =>
            {
                // One place to wait for, so the windows are an even step.
                r.Extraction.Constraints = r.Extraction.Constraints.Take(1).ToList();
                r.Periods.P = r.OverlapCadenceSeconds = 0.4 * r.Span;
            });
            // A chain counts its launches from its base, unless a hand-over starts it over.
            taken.Mission.RouteCarriesLaunchChain = true;
            taken.Mission.RouteLadderBaseDeferred = true;
            Refuses(method, taken, "base-deferred", (ref LaunchPlanRequest r) => r.Settings = LaunchSettings.For(r.Mission));
            taken.Settings = LaunchSettings.For(taken.Mission, UnitTiming.From(10.0));
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            Refuses(method, RequestOf(BuildMunLoop), "moon-out-of-place", (ref LaunchPlanRequest r) =>
                r.Bodies = new MoonSystemBodies { KnowsMoonOrbits = false });
        }

        [Fact]
        public void StationToGround_Refuses()
        {
            LaunchMethod method = Method("station-to-ground");
            using (LoopRules.LoopWorld world = LoopRules.LoopWorld.Stock())
            {
                LaunchPlanRequest Of(string flight, bool route) => RequestOf(() =>
                {
                    LoopRules.LoopFlight.ResetProduct();
                    LoopRules.ForgedFlights.Play(world, flight, route);
                });
                LaunchPlanRequest taken = Of("mun-station-mun-base", false);
                LaunchPlan plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
                Assert.Null(method.Apply(taken, plan));
                Assert.True(plan.PhaseLocked && plan.RelaunchSchedule.CarriesStayCuts && plan.CadenceSeconds < 2.0 * taken.Span);
                Refuses(method, taken, "trip-not-read", (ref LaunchPlanRequest r) => r.ReadTrip = null);
                Refuses(method, taken, "timed-as-before", (ref LaunchPlanRequest r) =>
                    r.Settings = LaunchSettings.For(r.Mission, UnitTiming.Earlier()));
                Refuses(method, taken, "not-ground-to-one-station", (ref LaunchPlanRequest r) =>
                    r.Extraction.Constraints = r.Extraction.Constraints.Take(1).ToList());
                Refuses(method, taken, "station-not-locked", (ref LaunchPlanRequest r) => r.OriginRead = true);
                Refuses(method, taken, "no-schedule", (ref LaunchPlanRequest r) => r.ReferenceUT = double.NaN);
                // A stay that is not after everything that is timed is played in full.
                LaunchPlanRequest lead = taken;
                lead.LeadCuts = 1;
                plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
                Assert.Null(method.Apply(lead, plan));
                Assert.False(plan.RelaunchSchedule.CarriesStayCuts);
                Refuses(method, Of("mun-station-mun-base-and-back", false), "meets-a-station-later", (ref LaunchPlanRequest r) => { });
                Refuses(method, Of("kerbin-ground-base", false), "starts-at-no-station", (ref LaunchPlanRequest r) => { });
                Refuses(method, Of("mun-station-mun-base", true), "base-deferred",
                    (ref LaunchPlanRequest r) => r.Mission.RouteLadderBaseDeferred = true);
            }
        }

        [Fact]
        public void WholePeriods_Refuses()
        {
            LaunchMethod method = Method("whole-periods");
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
            LaunchMethod method = Method("between-planets");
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
            Assert.True(loop.Settings.TimesLoneStation);
            Assert.True(loop.Settings.CountsFromItsAnchor && loop.Settings.TurnsGroundLaunch);
            Assert.False(route.Settings.CountsFromItsAnchor);
            // The one switch that gives a loop its timing from before 1.0.6; a route's stations time it either way.
            LaunchSettings before = LaunchSettings.For(loop.Mission, UnitTiming.Earlier());
            Assert.False(before.TurnsGroundLaunch || before.UsesTripStations || before.LoopsFollowStations);
            Assert.True(before.TimesLoneStation);
            LaunchSettings routeBefore = LaunchSettings.For(route.Mission, UnitTiming.Earlier());
            Assert.True(routeBefore.TurnsGroundLaunch && routeBefore.UsesTripStations);
            Assert.True(route.Settings.MayCircle && route.Settings.OneShipAtATime && route.Settings.TurnsGroundLaunch);
            Assert.False(route.Settings.TimesLoneStation);
            // What 1.0.7 changed: for loops all of it, for a route from its date on what is about the path flown; nothing for a
            // run that left on the clock of 1.0.6.
            bool[] PathOf107(LaunchSettings s) => new[] { s.KeepsEarlyBurns, s.LeavesOutStagesNotDrawn, s.KnowsLoneStands, s.CountsLapsAsFlown };
            bool[] LoopOf107(LaunchSettings s) => new[] { s.UntouchedFliesOneShip, s.LeavesOutOwnShips, s.LeavesOutPassedShips };
            Assert.All(PathOf107(loop.Settings).Concat(LoopOf107(loop.Settings)), Assert.True);
            route.Mission.LoopRules107FromUT = 1.0;
            LaunchSettings dated = LaunchSettings.For(route.Mission);
            Assert.All(PathOf107(dated), Assert.True);
            Assert.All(LoopOf107(dated), Assert.False);
            route.Mission.LoopRules107FromUT = double.NaN;
            foreach (LaunchSettings s in new[] { LaunchSettings.For(route.Mission), before, LaunchSettings.For(loop.Mission, default(UnitTiming).AsOf106()) })
                Assert.All(PathOf107(s).Concat(LoopOf107(s)), Assert.False);
            foreach (LaunchPlanRequest r in new[] { loop, route })
            {
                Assert.True(r.Settings.UsesTripStations);
                Assert.False(r.Settings.FollowsEarlierRules);
                Assert.True(r.Settings.ReservesLandingRoom && r.Settings.AnnouncesLaunches);
                LaunchSettings earlier = LaunchSettings.For(r.Mission, UnitTiming.Earlier().AsTrial());
                Assert.True(earlier.FollowsEarlierRules);
                Assert.False(earlier.ReservesLandingRoom || earlier.AnnouncesLaunches);
                Assert.True(LaunchSettings.For(r.Mission, UnitTiming.Earlier(reserve: true)).ReservesLandingRoom);
            }
            LaunchSettings none = LaunchSettings.For(null);
            Assert.False(none.UsesTripStations || none.MayCircle || none.OneShipAtATime || none.TurnsGroundLaunch
                || none.TimesLoneStation || none.CountsFromItsAnchor || none.FollowsEarlierRules || none.ReservesLandingRoom || none.AnnouncesLaunches);
        }

        // ---- helpers ----

        private void Capture()
        {
            ParsekLog.TestSinkForTesting = l => { if (l.Contains("Launch plan: ")) lines.Add(l); };
            ParsekLog.VerboseOverrideForTesting = true;
        }

        private string Line() => Assert.Single(lines);

        private static LaunchMethod Method(string name) => MissionLoopUnitBuilder.LaunchMethods.Single(m => m.Name == name);

        internal static void BuildStationRoute()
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

        private static void BuildMunLoop()
        {
            const string fixture = "mun-orbit-recorded";
            RecordingStore.ResetForTesting();
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture)) > 0);
            RecordingTree tree = RecordingStore.CommittedTrees[0];
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                new Mission("m", tree.Id, fixture) { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto },
                RecordingStore.CommittedTrees.ToList(), RecordingStore.CommittedRecordings.ToList(), 30.0,
                new MoonSystemBodies(), TransitedBodyRotationMode.Loose, false, out _));
        }

        private static void BuildPlanetLoop() => MissionLoopUnitBuilderTests.BuildFlownDunaDirectUnit(forceFaithful: false);

        // The request a real build makes, taken by a first row that refuses.
        internal static LaunchPlanRequest RequestOf(Action build)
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

        internal class ChangedStations : IBodyInfo, IStationGeometrySource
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
