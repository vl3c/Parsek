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
        /// <summary>How far two parts of a flight may be from meeting, and a recorded place from the true one.</summary>
        private const double MetresApart = 1.0;
        /// <summary>The speed change that needs no engine (a sphere's edge, the end of a climb).</summary>
        private const double SpeedApart = 0.5;
        private const double ZupDeg = 137.0;

        // A flight is only read by these tests, and forging it is their whole cost.
        private static readonly Dictionary<string, ForgedFlight> made = new Dictionary<string, ForgedFlight>();

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public FlightForgeTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock(ZupDeg);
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

        // The stored frame seen from the world of the KSP objects.
        private static Vector3d Seen(Vector3d stored)
        {
            double a = -ZupDeg * Math.PI / 180.0;
            return new Vector3d(stored.x * Math.Cos(a) - stored.y * Math.Sin(a), stored.x * Math.Sin(a) + stored.y * Math.Cos(a), stored.z);
        }

        private Vector3d Place(FlightForge.Piece p, double ut) => world.BodyPos(p.Body, ut) + Seen(Local(p, ut));

        private Vector3d Local(FlightForge.Piece p, double ut)
        {
            if (p.Path != null) return p.Path(ut);
            if (p.Kind != FlightForge.PieceKind.Ground) return p.Conic.Pos(ut);
            // World to stored: the turn the other way.
            Vector3d g = world.SurfaceOffset(p.Body, p.Lat, p.Lon, p.Alt, ut);
            double a = ZupDeg * Math.PI / 180.0;
            return new Vector3d(g.x * Math.Cos(a) - g.y * Math.Sin(a), g.x * Math.Sin(a) + g.y * Math.Cos(a), g.z);
        }

        private Vector3d Speed(FlightForge.Piece p, double ut)
            => world.BodyVel(p.Body, ut) + Seen((Local(p, ut + 0.05) - Local(p, ut - 0.05)) / 0.1);

        // catches: arcs that miss the next body, a jump at a sphere's edge, a turn of the engine nobody recorded, a coast
        // through ground or air.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheParts_MeetInPlaceTimeAndSpeed(string name)
        {
            ForgedFlight f = Flight(name);
            var wrong = new List<string>();
            double worst = 0.0, worstSpeed = 0.0;
            for (int i = 0; i < f.Pieces.Count; i++)
            {
                FlightForge.Piece p = f.Pieces[i];
                if (!(p.EndUT > p.StartUT)) wrong.Add(S($"part {i} {p.Kind} takes no time"));
                if (p.Kind == FlightForge.PieceKind.Coast)
                {
                    double floor = world[p.Body].Radius + (world[p.Body].atmosphere ? world[p.Body].atmosphereDepth : 0.0) - 1.0;
                    double low = Enumerable.Range(0, 400).Min(k => p.Conic.Pos(p.StartUT + (p.EndUT - p.StartUT) * k / 399.0).magnitude);
                    if (low < floor) wrong.Add(S($"part {i} coasts {floor - low:F0} m too low by {p.Body}"));
                }
                if (i == 0) continue;
                FlightForge.Piece q = f.Pieces[i - 1];
                if (Math.Abs(p.StartUT - q.EndUT) > 1e-6) wrong.Add(S($"part {i} starts {p.StartUT - q.EndUT:R} s after the one before"));
                double apart = (Place(p, p.StartUT) - Place(q, p.StartUT)).magnitude;
                worst = Math.Max(worst, apart);
                if (apart > MetresApart) wrong.Add(S($"part {i} {p.Kind} starts {apart:F3} m from the end of {q.Kind}"));
                double jump = (Speed(p, p.StartUT) - Speed(q, p.StartUT)).magnitude;
                if (p.BurnAtStart > 0.0) jump = Math.Abs(jump - p.BurnAtStart);
                worstSpeed = Math.Max(worstSpeed, jump);
                if (jump > SpeedApart) wrong.Add(S($"part {i} {p.Kind} by {p.Body} changes the speed by {jump:F2} m/s unasked after {q.Kind}, burn {p.BurnAtStart:F1}"));
            }
            output.WriteLine(S($"{name}: {f.Pieces.Count} parts, at most {worst:E1} m and {worstSpeed:F3} m/s apart"));
            Assert.True(wrong.Count == 0, name + ": " + string.Join("; ", wrong));
        }

        // catches: recordings that part from the flight they are made of, in any of the frames a section is written in.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheRecordings_HoldTheTrueFlight(string name)
        {
            ForgedFlight f = Flight(name);
            var wrong = new List<string>();
            double worst = 0.0;
            int read = 0;
            void At(string what, double ut, string body, Vector3d offset, ForgedStation left = null)
            {
                Vector3d truth = f.TruePlace(ut, out string there);
                // After the undock the station's own row is where the station is, not the ship.
                if (left != null) { truth = left.Conic.Pos(ut); there = left.Body; }
                // The edge between two spheres belongs to both.
                double off = (world.BodyPos(body, ut) + offset - world.BodyPos(there, ut) - Seen(truth)).magnitude;
                worst = Math.Max(worst, off);
                read++;
                if (off > MetresApart) wrong.Add(S($"{what} {body} UT {ut:F2} is {off:F2} m off"));
            }

            foreach (Recording r in f.Committed)
            {
                double end = double.NegativeInfinity;
                ForgedStation own = f.Stations.Find(x => x.Pid == r.VesselPersistentId);
                foreach (TrackSection s in r.TrackSections)
                {
                    if (s.startUT < end - 1e-6) wrong.Add(S($"{r.VesselName} section at {s.startUT:F2} starts before {end:F2}"));
                    end = s.endUT;
                    if (s.checkpoints != null)
                        foreach (OrbitSegment o in s.checkpoints)
                            for (int k = 0; k <= 4; k++)
                            {
                                double ut = o.startUT + (o.endUT - o.startUT) * k / 4.0;
                                At("orbit", ut, o.bodyName, world.OrbitPos(o, ut), own);
                            }
                    if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint) continue;
                    foreach (TrajectoryPoint p in s.bodyFixedFrames ?? s.frames)
                        At("sample", p.ut, p.bodyName, world.SurfaceOffset(p.bodyName, p.latitude, p.longitude, p.altitude, p.ut), own);
                    if (s.referenceFrame != ReferenceFrame.Relative) continue;
                    ForgedStation by = f.Stations.OrderBy(x => (world.OrbitPos(x.Orbit, s.startUT) - Seen(f.TruePlace(s.startUT, out _))).magnitude)
                        .First(x => x.Body == s.bodyFixedFrames[0].bodyName);
                    foreach (TrajectoryPoint p in s.frames)
                    {
                        // The offset is along the axes of the stored frame, north second.
                        Vector3d turned = Seen(new Vector3d(p.latitude, p.altitude, p.longitude));
                        At("beside " + by.Name, p.ut, by.Body, world.OrbitPos(by.Orbit, p.ut) + turned);
                    }
                }
            }
            output.WriteLine(S($"{name}: {f.Committed.Count} rows, {read} places, at most {worst:E1} m off"));
            Assert.True(read > 0 && wrong.Count == 0, name + ": " + string.Join("; ", wrong.Take(12)));
        }

        // catches: a landing beside the asked place, a dock where the station is not.
        [Theory]
        [MemberData(nameof(Flights))]
        public void TheItinerary_IsWhereItWasAsked(string name)
        {
            ForgedFlight f = Flight(name);
            var wrong = new List<string>();
            double last = f.StartUT;
            foreach (ForgedEvent e in f.Itinerary)
            {
                if (e.UT < last - 1e-6 || e.UT > f.EndUT + 1e-6) wrong.Add(e + " is out of order");
                last = e.UT;
                double from = (Named(f, e) - Seen(f.TruePlace(e.UT, out _))).magnitude;
                switch (e.Kind)
                {
                    case ForgedEventKind.Dock:
                    case ForgedEventKind.Undock:
                        if (from > MetresApart) wrong.Add(S($"{e} is {from:F2} m from the station"));
                        break;
                    case ForgedEventKind.Liftoff:
                    case ForgedEventKind.Landing:
                        if (from > MetresApart) wrong.Add(S($"{e} is {from:F2} m from the ground it names"));
                        break;
                    case ForgedEventKind.SoiEntry:
                    case ForgedEventKind.SoiExit:
                        double edge = world[e.Body].sphereOfInfluence, off = Math.Abs(e.Place.magnitude - edge);
                        if (off > MetresApart) wrong.Add(S($"{e} is {off:F2} m from the edge"));
                        break;
                }
            }
            Stop[] grounds = ForgedFlights.Get(name).Stops().Where(s => s.Kind == StopKind.Ground).ToArray();
            ForgedEvent[] touched = f.Itinerary.Where(e => e.Kind == ForgedEventKind.Landing).ToArray();
            if (f.Pieces[0].Kind == FlightForge.PieceKind.Ground)
            {
                ForgedEvent off = f.Itinerary.First(e => e.Kind == ForgedEventKind.Liftoff);
                CheckGround(grounds[0], off, wrong);
                grounds = grounds.Skip(1).ToArray();
            }
            Assert.Equal(grounds.Length, touched.Length);
            for (int i = 0; i < grounds.Length; i++) CheckGround(grounds[i], touched[i], wrong);
            foreach (ForgedEvent e in f.Itinerary) output.WriteLine(e.ToString());
            Assert.True(wrong.Count == 0, name + ": " + string.Join("; ", wrong));
        }

        // Where the event says it is, by the world's own station and ground.
        private Vector3d Named(ForgedFlight f, ForgedEvent e)
            => e.StationPid != 0 ? world.OrbitPos(world.StationOrbit(e.StationPid), e.UT)
                : e.Kind == ForgedEventKind.Liftoff || e.Kind == ForgedEventKind.Landing ? world.SurfaceOffset(e.Body, e.Lat, e.Lon, e.Alt, e.UT)
                : Seen(e.Place);

        // A named longitude is hit within a fifth of a degree. A latitude is hit as near as the plane the ship comes in on
        // goes, so it is held only for an orbit tilted enough.
        private static void CheckGround(Stop asked, ForgedEvent e, List<string> wrong)
        {
            if (asked.Body != e.Body) wrong.Add(e + " is not on " + asked.Body);
            else if (!double.IsNaN(asked.Lon) && Math.Abs(Math.IEEERemainder(asked.Lon - e.Lon, 360.0)) > 0.2)
                wrong.Add(e + S($" was asked for longitude {asked.Lon:F2}"));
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
            { "mun-ground-station", "mun-station-landing", "kerbin-station-duna-direct-landing" };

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
            string line = name + ": loopable rows " + loopable + ", loop " + Kind(looped.Unit);
            CheckTrip(f, looped.Trip());

            ReaimMissionPlan c = Classify(f.Committed, f.Tree);
            line += ", classify " + (c.Supported ? "yes" : "no (" + c.Reason + ")");
            if ((entry.Sections.Contains("planet-to-planet") || entry.Sections.Contains("station-to-planet") || entry.Sections.Contains("planet-to-far-moon"))
                && !entry.Sections.Contains("moon-to-planet"))
                Assert.True(c.Supported, "classify: " + c.Reason);

            LoopFlight route = LoopFlight.FromStore(world, name).AsRoute();
            f.AsRoute(out string refusal);
            if (f.Stations.Count == 0) Assert.StartsWith("MissingRouteProof", refusal);
            else if (NoRouteOrigin.Contains(name)) Assert.StartsWith("UndockedStartOrigin", refusal);
            else
            {
                Assert.True(route.Refusal == null, "route: " + route.Refusal);
                Assert.Null(refusal);
                CheckTrip(f, route.Trip());
            }
            output.WriteLine(line + ", route " + (refusal == null ? Kind(route.Unit) : "no (" + refusal.Trim() + ")"));
        }

        private static void CheckTrip(ForgedFlight f, MissionTrip trip)
        {
            Assert.True(trip.Problem == null, "trip: " + trip.Problem);
            var flown = f.Itinerary.Where(e => e.Kind == ForgedEventKind.Dock).Select(e => e.StationPid).ToList();
            var read = trip.Stops.Where(s => !s.OnGround).Select(s => s.StationPid).ToList();
            if (f.Itinerary[0].Kind == ForgedEventKind.Dock)
            {
                Assert.Equal(flown[0], trip.StartStationPid);
                flown.RemoveAt(0);
            }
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

        private static string Kind(GhostPlaybackLogic.LoopUnit u)
            => u.IsReaim ? "reaim" : u.RelaunchSchedule == null ? "plain" : u.RelaunchSchedule.IsStationLadder ? "ladder"
                : u.RelaunchSchedule.IsStationLocked ? "station" : "schedule";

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
                return (asRoute ? "route " : "loop ") + Kind(l.Unit) + ", classify " + Classify(l.Committed, l.Tree).Supported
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
