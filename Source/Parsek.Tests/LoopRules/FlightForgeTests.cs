using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// <see cref="FlightForge"/>: every catalogue flight is one a ship could have flown (its parts meet in place, time and
    /// speed, it lifts off, lands and docks where it says), its recordings hold that flight, and the product takes them as it
    /// takes recorded ones. The world is turned by an arbitrary Zup angle, so a frame mistake shows as thousands of kilometres.
    /// </summary>
    [Collection("Sequential")]
    public class FlightForgeTests : IDisposable
    {
        private const double ZupDeg = 137.0;

        // A flight is only read by these tests, and forging it is their whole cost.
        private static readonly Dictionary<string, ForgedFlight> made = new Dictionary<string, ForgedFlight>();

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly ForgedFlightCheck check;

        public FlightForgeTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock(ZupDeg);
            check = new ForgedFlightCheck(world, ZupDeg, output);
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        public static IEnumerable<object[]> Flights => ForgedFlights.Names.Select(n => new object[] { n });

        private ForgedFlight Flight(string name)
        {
            if (!made.TryGetValue(name, out ForgedFlight f)) made[name] = f = ForgedFlights.Make(world, name);
            f.AddStationsTo(world);
            return f;
        }

        private static string S(FormattableString s) => FormattableString.Invariant(s);

        // catches: arcs that miss the next body, a jump at a sphere's edge, a turn of the engine nobody recorded, a coast
        // through ground or air.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheParts_MeetInPlaceTimeAndSpeed(string name)
        {
            check.PartsMeet(Flight(name));
        }

        // catches: recordings that part from the flight they are made of, in any of the frames a section is written in.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheRecordings_HoldTheTrueFlight(string name)
        {
            check.RecordingsHoldTheFlight(Flight(name));
        }

        // catches: a landing beside the asked place, a dock where the station is not.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheItinerary_IsWhereItWasAsked(string name)
        {
            check.ItineraryIsAsAsked(Flight(name), ForgedFlights.Get(name).Stops());
        }

        private static string Rows(ForgedFlight f) => string.Join("\n", f.Committed.SelectMany(r => r.TrackSections.SelectMany(s =>
            (s.checkpoints ?? new List<OrbitSegment>()).Select(o => S($"{o.bodyName} {o.startUT:R} {o.endUT:R} {o.semiMajorAxis:R} {o.eccentricity:R} {o.inclination:R} {o.longitudeOfAscendingNode:R} {o.argumentOfPeriapsis:R} {o.meanAnomalyAtEpoch:R}"))
            .Concat((s.frames ?? new List<TrajectoryPoint>()).Select(p => S($"{p.bodyName} {p.ut:R} {p.latitude:R} {p.longitude:R} {p.altitude:R}"))))));

        // catches: a Zup angle that leaks into what is recorded. A save's numbers do not change with the angle the game stood at.
        [Theory]
        [InlineData("kerbin-ground-station")]
        [InlineData("kerbin-ground-mun-station")]
        [InlineData("kerbin-duna-landing")]
        public void TheRecordings_DoNotDependOnTheZupAngle(string name)
        {
            string turned = Rows(ForgedFlights.Make(world, name)), straight;
            using (LoopWorld w = LoopWorld.Stock()) straight = Rows(ForgedFlights.Make(w, name));
            Assert.True(turned.Length > 1000);
            Assert.Equal(straight, turned);
        }

        // ------------------------------------------------------------------ the product

        // The product makes a route only of a flight that starts on the launch pad or takes its cargo on at a station and
        // brings it to another one.
        private static readonly string[] NoRouteOrigin =
            { "mun-ground-station", "mun-station-landing", "mun-station-kerbin-landing", "kerbin-station-landing", "kerbin-station-duna-direct-landing",
                "mun-ground-duna-station", "mun-orbit-duna-station-landing" };
        // One that only comes back to the station it left delivers nothing.
        private static readonly string[] NoRouteBack =
            { "kerbin-station-mun-ground-and-back", "kerbin-station-mun-orbit-and-back", "kerbin-station-minmus-ground-and-back" };

        // Reads: the same calls the game makes for a looped mission and a supply route of a recorded flight.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheProduct_TakesTheFlight(string name)
        {
            ForgedFlight f = Flight(name);
            ForgedFlights.Entry entry = ForgedFlights.Get(name);
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, name);

            bool lifts = f.Itinerary.Any(e => e.Kind == ForgedEventKind.Liftoff), lands = f.Itinerary.Any(e => e.Kind == ForgedEventKind.Landing);
            int loopable = f.Committed.Count(Recording.IsLoopableRecording);
            if (lifts || lands) Assert.True(loopable > 0, "no row the player could loop");

            LoopFlight looped = l.Loop(m => m.ExcludedIntervalKeys.UnionWith(f.AsLoopMission().ExcludedIntervalKeys));
            Assert.True(looped.Refusal == null, "loop: " + looped.Refusal);
            string line = name + ": loopable rows " + loopable + ", loop " + LaunchTable.Kind(looped.Unit);
            CheckTrip(f, looped.Trip());

            ReaimMissionPlan c = Classify(f.Committed, f.Tree);
            line += ", classify " + (c.Supported ? "yes" : "no (" + c.Reason + ")");
            if ((entry.Sections.Contains("planet-to-planet") || entry.Sections.Contains("station-to-planet") || entry.Sections.Contains("planet-to-far-moon"))
                // One that goes on or comes back is planet-to-planet only as far as its route goes, and one past another
                // planet on the way has two arcs round the Sun.
                && !entry.Sections.Contains("moon-to-planet") && !entry.Sections.Contains("fits-no-rule")
                && !entry.Stops().Any(s => s.Kind == StopKind.FlyBy && ((Parsek.Reaim.ITourBodies)world.Bodies).Find(s.Body).Parent == "Sun"))
                Assert.True(c.Supported, "classify: " + c.Reason);

            LoopFlight route = LoopFlight.FromStore(world, name).AsRoute();
            f.AsRoute(out string refusal);
            if (f.Stations.Count == 0) Assert.StartsWith("MissingRouteProof", refusal);
            else if (NoRouteOrigin.Contains(name)) Assert.StartsWith("UndockedStartOrigin", refusal);
            else if (NoRouteBack.Contains(name)) Assert.StartsWith("MidRecordingStartTrimUnsupported", refusal);
            else
            {
                Assert.True(route.Refusal == null, "route: " + route.Refusal);
                Assert.Null(refusal);
                CheckTrip(f, route.Trip());
            }
            output.WriteLine(line + ", route " + (refusal == null ? LaunchTable.Kind(route.Unit) : "no (" + refusal.Trim() + ")"));
        }

        private static void CheckTrip(ForgedFlight f, MissionTrip trip)
        {
            Assert.True(trip.Problem == null, "trip: " + trip.Problem);
            var flown = f.Itinerary.Where(e => e.Kind == ForgedEventKind.Dock).Select(e => e.StationPid).ToList();
            var read = trip.Stops.Select(s => s.StationPid).ToList();
            foreach (MissionTripStop s in trip.Stops)
                Assert.Equal(f.Stations.Single(x => x.Pid == s.StationPid).OnGround, s.OnGround);
            if (f.Itinerary[0].Kind == ForgedEventKind.Dock)
            {
                Assert.Equal(flown[0], trip.StartStationPid);
                Assert.Equal(f.Stations[0].OnGround, trip.StartOnGround);
                flown.RemoveAt(0);
            }
            // A route of a flight that begins in space starts at the station it leaves last before its delivery.
            else if (trip.StartStation != null)
                flown.RemoveRange(0, flown.LastIndexOf(trip.StartStationPid) + 1);
            // A second visit with a landing between reads as one more dock at the same stop.
            Assert.Equal(Distinct(flown), Distinct(read));
        }

        private static List<uint> Distinct(List<uint> pids) => pids.Where((p, i) => i == 0 || pids[i - 1] != p).ToList();

        private ReaimMissionPlan Classify(List<Recording> rows, RecordingTree tree)
        {
            var stations = new HashSet<string>(tree.BranchPoints.Where(b => b.TargetVesselGuid != null).Select(b => VesselLaunchIdentity.NormalizeGuid(b.TargetVesselGuid)));
            return ReaimClassifier.Classify(rows.Where(r => r.TreeId == tree.Id && !r.IsDebris && !stations.Contains(VesselLaunchIdentity.NormalizeGuid(r.RecordedVesselGuid)))
                .OrderBy(r => r.StartUT).SelectMany(r => r.OrbitSegments).ToList(), world.Bodies);
        }

        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);

        public static IEnumerable<object[]> Twins => new[]
        {
            new object[] { "duna-direct-recorded", null, false },
            new object[] { "mun-orbit-recorded", null, false },
            new object[] { "bdock-recorded", "8c677bba", false },
            new object[] { "station-phasing-recorded", null, true },
        };

        private static Stop[] TwinOf(string fixture)
        {
            switch (fixture)
            {
                case "duna-direct-recorded": return new[] { Pad(), Stop.Orbit("Kerbin", 100e3), Stop.Orbit("Duna", 718e3) };
                case "mun-orbit-recorded": return new[] { Pad(), Stop.Orbit("Kerbin", 80e3), Stop.Orbit("Mun", 139.5e3) };
                case "bdock-recorded": return new[] { Pad(), Stop.Orbit("Kerbin", 90e3), Stop.Station("A", "Kerbin", 109e3) };
                default: return new[] { Stop.Station("A", "Kerbin", 105e3), Stop.Station("B", "Kerbin", 91e3) };
            }
        }

        // catches: a forged flight the product would time by another rule than the recorded flight of the same shape.
        [Theory]
        [MemberData(nameof(Twins))]
        public void AForgedTwin_IsTimedAsTheRecordedFlight(string fixture, string tree, bool asRoute)
        {
            string Read(LoopFlight l)
            {
                l = asRoute ? l.AsRoute() : l.Loop();
                Assert.True(l.Refusal == null, l.Name + ": " + l.Refusal);
                MissionTrip t = l.Trip();
                return (asRoute ? "route " : "loop ") + LaunchTable.Kind(l.Unit) + ", classify " + Classify(l.Committed, l.Tree).Supported
                    + ", from " + t.Start + ", stops " + string.Join(" ", t.Stops.Select(s => s.OnGround ? "ground" : "station")) + ", problem " + (t.Problem ?? "none");
            }

            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, TwinOf(fixture));
            f.AddStationsTo(world);
            f.PutInStore();
            string forged = Read(LoopFlight.FromStore(world, "forged " + fixture));

            LoopFlight.ResetProduct();
            foreach (ForgedStation s in f.Stations) world.RemoveStation(s.Pid);
            string recorded = Read(LoopFlight.Fixture(world, fixture, tree));
            output.WriteLine("recorded: " + recorded);
            output.WriteLine("forged:   " + forged);
            Assert.Equal(recorded, forged);
        }

        // catches: a situation of the rules file without a flight to test it with, or a flight named for a section that is gone.
        [Fact]
        public void EverySituationOfTheRules_HasAFlight()
        {
            string root = Path.GetFullPath(Path.Combine(FixtureCorpus.HarnessSavesRoot(), "..", "..", ".."));
            string text = File.ReadAllText(Path.Combine(root, "docs", "dev", "route-and-loop-rules.md"));
            var sections = Regex.Matches(text, @"^## \d+\. `([a-z-]+)`", RegexOptions.Multiline).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(16, sections.Count);
            Assert.Equal(sections.OrderBy(x => x, StringComparer.Ordinal),
                ForgedFlights.All.SelectMany(e => e.Sections).Distinct().OrderBy(x => x, StringComparer.Ordinal));
            Assert.Equal(ForgedFlights.All.Count, ForgedFlights.Names.Distinct().Count());
        }

        // catches: a trip nobody can fly forged as if it could be.
        [Fact]
        public void WhatCannotBeFlown_IsRefused()
        {
            var e = Assert.Throws<InvalidOperationException>(() => FlightForge.Forge(world, 0.0, Pad(), Stop.FlyBy("Gilly", 5e3), Stop.Orbit("Mun", 50e3)));
            Assert.StartsWith("this flight cannot be forged: ", e.Message);
        }
    }
}
