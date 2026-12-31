using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Tests.LoopRules;
using UnityEngine;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship that flew to a station of its own flight was recorded on its own path, and the station relative to it.
    /// A loop or route reads the approach the other way round (<see cref="StationApproachInversion"/>), so the ship
    /// comes in to the live station.
    /// </summary>
    [Collection("Sequential")]
    public class StationApproachInversionTests : IDisposable
    {
        private const double Dock = 1000.0;
        private const uint StationPid = 2u;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> logLines = new List<string>();

        public StationApproachInversionTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            MissionLoopUnitBuilder.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the recorded flights

        // catches: a flight turned on the ground, or one whose ship was recorded beside the station already.
        [Fact]
        public void RecordedFlights_OnlyThoseInSpaceWithTheShipFlownAreTurned()
        {
            var turned = new SortedSet<string>(StringComparer.Ordinal);
            var refusals = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
                OptimizerRepeatPassSweepTests.LoadFixture(dir);
                foreach (RecordingTree tree in RecordingStore.CommittedTrees)
                    foreach (BranchPoint dock in tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock && b.ParentRecordingIds != null))
                        foreach (Recording ship in Parents(tree, dock))
                            foreach (Recording station in Parents(tree, dock).Where(s => s != ship))
                            {
                                if (!StationApproachInversion.TryBuild(tree, ship, dock.Id, station.VesselPersistentId,
                                        station.RecordedVesselGuid, dock.UT, out StationApproachInversion.Run run, out string refusal))
                                {
                                    refusals.Add(refusal);
                                    continue;
                                }
                                turned.Add(string.Format(CultureInfo.InvariantCulture, "{0}: {1} to {2} {3:F2}..{4:F2} from {5:F0} m",
                                    Path.GetFileName(dir), ship.VesselName, station.VesselName, run.StartUT, dock.UT, At(run.Frames[0]).magnitude));
                                Assert.InRange(At(run.Frames[run.Frames.Count - 1]).magnitude, 0.0, 20.0);
                            }
            }
            output.WriteLine(string.Join("\n", turned) + "\n--\n" + string.Join("\n", refusals));
            Assert.Equal(Expected, turned);
            Assert.Contains(StationApproachInversion.NotRecordedBesideShip, refusals);
        }

        private static readonly string[] Expected =
        {
            "bdock-origin-redock-recorded: Station A to LSD5 Tug 475.19..563.61 from 1 m",
            "depot-route-ground-stop-derived: Kerbal X to Depot 17470.41..17478.25 from 11 m",
            "depot-route-recorded-career: Kerbal X to Depot 17470.41..17478.25 from 11 m",
            "depot-route-recorded: Kerbal X to Depot 17470.41..17478.25 from 11 m",
            "depot-route-two-missions: Kerbal X to Depot 17470.41..17478.25 from 11 m",
            "duna-depot-undocked: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "duna-second-station: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "duna-station-ike-recorded: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "duna-station-landing-recorded: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "duna-two-stations-recorded: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "ike-first-station: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "ike-station-recorded: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "interbody-route-recorded: Duna Supply 1 to Depot Station Duna I 72353190.38..72353218.82 from 49 m",
            "interbody-route-recorded: Kerbal X to Kerbal X 6738218.54..6738239.52 from 65 m",
            "station-stay-recorded: Station A to LSD5 Tug 12458.57..12638.23 from 111 m",
        };

        private static IEnumerable<Recording> Parents(RecordingTree tree, BranchPoint dock)
            => dock.ParentRecordingIds.Where(id => id != null && tree.Recordings.ContainsKey(id)).Select(id => tree.Recordings[id]);

        // Every frame of the last 30 s, for the first launches: beside the live station, no step, at the recorded place at
        // the dock, and held there while a loop is docked.
        // catches: a coast that is not led to where the turned stretch begins (7 km sideways in 20 s at the Mun, 9 km at
        // Duna), a dock beside the station (up to 1.2 km).
        [Theory]
        [InlineData("interbody-route-recorded", "02382fcd", false, false)]
        [InlineData("interbody-route-recorded", "02382fcd", true, false)]
        [InlineData("depot-route-recorded", null, false, false)]
        [InlineData("depot-route-recorded", null, true, false)]
        [InlineData("interbody-route-recorded", "3daf0cff", false, true)]
        [InlineData("interbody-route-recorded", "3daf0cff", true, true)]
        [InlineData("duna-two-stations-recorded", null, true, true)]
        public void TheShipDocksAtTheLiveStation(string fixture, string tree, bool route, bool betweenPlanets)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture, tree);
            string before = StationLeaveInversionTests.Describe(f.Committed);
            f = route ? f.AsRoute() : f.Loop();
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            output.WriteLine(plan.Describe());
            Assert.Equal(StationApproachMode.LiveApproach, plan.Mode);
            Assert.True(plan.IsReanchored);
            Assert.Equal(betweenPlanets, plan.FramesAlongOrbit && plan.BesideFrames != null);
            Assert.Equal(betweenPlanets, !plan.IsTurnedRound);
            Assert.Contains(logLines, l => l.Contains("[StationApproach]") && l.Contains("mode=LiveApproach")
                && l.Contains(betweenPlanets ? " reanchoredFrom=its own path, then station recording " : " reanchoredFrom=station recording ")
                && l.Contains(" turned round from "));
            Assert.True(world.TryFindStation(plan.StationPid, plan.StationGuid, out uint station));
            Assert.True(GhostPlaybackLogic.TryGetDockOffset(plan, f.Committed[plan.CarrierIndex], out Vector3d port, out _));
            Assert.InRange(port.magnitude, 1.0, 5.0);

            List<double> docks = RuleAudit.Run(f, 3).Rows
                .Where(r => r.Event.Kind == LoopEventKind.Dock && Math.Abs(r.Event.UT - plan.DockUT) < 1.0).Select(r => r.LiveUT).ToList();
            Assert.Equal(3, docks.Count);
            foreach (double dock in docks)
            {
                var probe = new ReplayProbe(f);
                double Away(double live)
                {
                    ProbeGhost ship = Assert.Single(probe.Flight(live), g => g.Member == plan.CarrierIndex && !g.NextCopy);
                    Assert.True(ship.Placed, "not drawn at " + live);
                    Assert.Equal(live > dock, ship.Held);
                    return (ship.Pos - world.StationPos(station, live)).magnitude;
                }
                double farthest = 0.0, step = 0.0, last = double.NaN;
                for (int k = -300; k < 0; k++)
                {
                    double away = Away(dock + 0.1 * k);
                    step = double.IsNaN(last) ? 0.0 : Math.Max(step, Math.Abs(away - last));
                    farthest = Math.Max(farthest, last = away);
                }
                output.WriteLine($"dock at {dock:F2}: from {farthest:F1} m, worst step in 0.1 s {step:F2} m, docked {last:F2} m, recorded {port.magnitude:F2} m");
                Assert.InRange(last, port.magnitude - 0.2, port.magnitude + 0.2); // 0.1 s before the dock
                Assert.True(farthest < 200.0, farthest + " m");
                Assert.True(step < 3.0, step + " m");
                for (int k = 1; k < 50 && !route; k++)
                    Assert.InRange(Away(dock + 0.1 * k), port.magnitude - 0.01, port.magnitude + 0.01);
            }
            Assert.Equal(before, StationLeaveInversionTests.Describe(f.Committed));
        }

        // A route that stops beside the pad first: every launch changes the laps of its low orbit, so its last coast is not
        // aimed, and its station is 10 km from the recorded place.
        // catches: that way crossed in the 8 s it was beside the station, the ship on the port seconds too early.
        [Fact]
        public void ALaunchThatChangesItsLaps_IsGuidedInFromFarOut()
        {
            LoopFlight f = LoopFlight.Fixture(world, "depot-route-ground-stop-derived", null).AsRoute();
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            while (plan != null && plan.StationPid != 3620499050u)
                plan = plan.Next;
            output.WriteLine(plan.Describe());
            Assert.True(plan.FramesAlongOrbit && plan.BesideFrames != null && plan.Coast == null);
            Assert.True(world.TryFindStation(plan.StationPid, plan.StationGuid, out uint station));
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock && Math.Abs(r.Event.UT - plan.DockUT) < 1.0).LiveUT;
            var probe = new ReplayProbe(f);
            double fastest = 0.0, last = double.NaN;
            for (double live = dock - 1200.0; live < dock; live += 1.0)
            {
                ProbeGhost ship = probe.Flight(live).FirstOrDefault(g => g.Member == plan.CarrierIndex && !g.NextCopy);
                Assert.True(ship.Placed && ship.Body == "Kerbin", "not drawn at " + (live - dock));
                double away = (ship.Pos - world.StationPos(station, live)).magnitude;
                if (!double.IsNaN(last))
                    fastest = Math.Max(fastest, Math.Abs(away - last));
                last = away;
                if ((int)Math.Round(dock - live) % 50 == 0 || dock - live < 20.5)
                    output.WriteLine($"{live - dock:F0} {away:F1} beside {ship.Beside} at {ship.ReplayUT:F2} moved {fastest:F1}");
            }
            Assert.InRange(last, 2.9, 5.0);
            Assert.True(fastest < 100.0, fastest + " m/s");
        }

        // The map shows the ship where the flight view draws it.
        // catches: the turned stretch left on the recorded path in the map.
        [Fact]
        public void TheMapMarkerStandsWithTheShip()
        {
            LoopFlight f = LoopFlight.Fixture(world, "interbody-route-recorded", "02382fcd").AsRoute();
            LoopStationApproachPlan plan = f.Unit.StationApproach;
            double dock = RuleAudit.Run(f, 1).Rows.First(r => r.Event.Kind == LoopEventKind.Dock).LiveUT;
            var probe = new ReplayProbe(f);
            double worst = 0.0;
            for (double live = dock - 19.0; live < dock - 0.5; live += 0.5)
            {
                ProbeGhost ship = Assert.Single(probe.Flight(live), g => g.Member == plan.CarrierIndex && !g.NextCopy);
                Assert.True(probe.Map(plan.CarrierIndex, live, out ProbeGhost marker) && marker.Placed, "no marker at " + live);
                worst = Math.Max(worst, (marker.Pos - ship.Pos).magnitude);
            }
            output.WriteLine("worst " + worst + " m");
            Assert.True(worst < 30.0, worst + " m");
        }

        // ------------------------------------------------------------------ made-up flights

        private static Vector3d At(TrajectoryPoint p) => new Vector3d(p.latitude, p.longitude, p.altitude);

        private static TrackSection Section(ReferenceFrame frame, double from, double to, double step, string anchor = null,
            SegmentEnvironment env = SegmentEnvironment.ExoBallistic)
        {
            var points = new List<TrajectoryPoint>();
            for (double ut = from; ut <= to + 1e-6; ut += step)
                points.Add(frame == ReferenceFrame.Absolute
                    ? new TrajectoryPoint
                    { ut = ut, bodyName = "Kerbin", longitude = (ut - Dock) * 0.01, altitude = 100000.0, rotation = Quaternion.identity }
                    : new TrajectoryPoint
                    { ut = ut, bodyName = "Kerbin", latitude = 3.0, altitude = Dock - ut, rotation = Quaternion.identity });
            return new TrackSection
            {
                referenceFrame = frame, startUT = from, endUT = to, frames = points, anchorRecordingId = anchor, environment = env,
                checkpoints = new List<OrbitSegment>(), source = TrackSectionSource.Active,
            };
        }

        private sealed class Flight
        {
            internal readonly RecordingTree Tree = new RecordingTree { Id = "t", TreeName = "made up", RootRecordingId = "ship", ActiveRecordingId = "ship" };
            internal Recording Ship, Station;

            internal Recording Add(string id, uint pid, params TrackSection[] sections)
            {
                var rec = new Recording
                { RecordingId = id, TreeId = "t", VesselName = id, VesselPersistentId = pid, TrackSections = sections.ToList() };
                Tree.AddOrReplaceRecording(rec);
                return rec;
            }

            internal bool TryBuild(out StationApproachInversion.Run run, out string refusal)
                => StationApproachInversion.TryBuild(Tree, Ship, "dock", StationPid, null, Dock, out run, out refusal);
        }

        private static Flight MadeUp(TrackSection[] ship = null, TrackSection[] station = null)
        {
            var f = new Flight();
            f.Ship = f.Add("ship", 1u, ship ?? new[] { Section(ReferenceFrame.Absolute, 700.0, Dock, 2.0) });
            f.Station = f.Add("station", StationPid, station ?? new[] { Section(ReferenceFrame.Relative, 900.0, Dock - 0.5, 0.5, "ship") });
            f.Tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dock", UT = Dock, Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "station", "ship" }, ChildRecordingIds = new List<string>(),
            });
            return f;
        }

        [Fact]
        public void TheStationsSamples_SayWhereTheShipWas()
        {
            Flight f = MadeUp();
            Assert.True(f.TryBuild(out StationApproachInversion.Run run, out _));
            Assert.Same(f.Station, run.Station);
            Assert.Equal(0, run.FirstSection);
            Assert.Equal(0, run.LastSection);
            Assert.Equal(900.0, run.StartUT); // inside the ship's section
            Assert.Equal(200, run.Frames.Count);
            for (int k = 0; k < run.Frames.Count; k++)
            {
                Assert.Equal(900.0 + 0.5 * k, run.Frames[k].ut, 6);
                Assert.True((At(run.Frames[k]) + At(f.Station.TrackSections[0].frames[k])).magnitude < 1e-3); // seen the other way, same attitude
            }
            Assert.Equal("station recording station turned round from 900.00", StationApproachInversion.Describe(run));
        }

        // The optimizer cuts a flight into a chain; the station's samples name the piece of the ship they were taken from.
        [Fact]
        public void AFlightCutIntoPieces_IsReadAcrossThem()
        {
            Flight f = MadeUp(
                new[] { Section(ReferenceFrame.Absolute, 940.0, 970.0, 2.0), Section(ReferenceFrame.Absolute, 970.0, Dock, 2.0) },
                new[] { Section(ReferenceFrame.Relative, 960.0, Dock - 0.5, 0.5, "earlier") });
            Recording earlier = f.Add("earlier", 1u, Section(ReferenceFrame.Absolute, 700.0, 940.0, 2.0));
            Recording first = f.Add("station-first", StationPid, Section(ReferenceFrame.Relative, 930.0, 959.5, 0.5, "earlier"));
            Chain("a", earlier, f.Ship);
            Chain("b", first, f.Station);
            Assert.True(f.TryBuild(out StationApproachInversion.Run run, out _));
            Assert.Equal(930.0, run.Frames[0].ut);
            Assert.Equal(940.0, run.StartUT); // what this piece of the ship flew
            Assert.Equal(0, run.FirstSection);
            Assert.Equal(1, run.LastSection);
        }

        private static void Chain(string id, params Recording[] pieces)
        {
            for (int k = 0; k < pieces.Length; k++)
            {
                pieces[k].ChainId = id;
                pieces[k].ChainIndex = k;
            }
        }

        [Fact]
        public void AGapInTheStationsSamples_EndsTheRunThere()
        {
            Flight f = MadeUp(null, new[]
            {
                Section(ReferenceFrame.Relative, 900.0, 940.0, 0.5, "ship"), Section(ReferenceFrame.Relative, 950.0, Dock - 0.5, 0.5, "ship"),
            });
            Assert.True(f.TryBuild(out StationApproachInversion.Run run, out _));
            Assert.Equal(950.0, run.StartUT);
            Assert.Equal(950.0, run.Frames[0].ut);
        }

        // catches: a guess where the recording says nothing, or a base moved off the ground.
        [Theory]
        [InlineData("no dock", StationApproachInversion.NoStationHalf)]
        [InlineData("another station", StationApproachInversion.NoStationHalf)]
        [InlineData("on its own path", StationApproachInversion.NotRecordedBesideShip)]
        [InlineData("beside another ship", StationApproachInversion.NotRecordedBesideShip)]
        [InlineData("lost 5 s before the dock", StationApproachInversion.NotRecordedBesideShip)]
        [InlineData("one sample", StationApproachInversion.TooFewSamples)]
        [InlineData("base", StationApproachInversion.NotInSpace)]
        [InlineData("ship beside another", StationApproachInversion.ShipNotOnItsOwnPath)]
        [InlineData("ship lost 5 s before the dock", StationApproachInversion.ShipNotOnItsOwnPath)]
        [InlineData("debris", StationApproachInversion.NoStationHalf)]
        public void NothingIsGuessed(string what, string expected)
        {
            TrackSection[] ship = null, station = null;
            switch (what)
            {
                case "on its own path": station = new[] { Section(ReferenceFrame.Absolute, 900.0, Dock, 0.5) }; break;
                case "beside another ship": station = new[] { Section(ReferenceFrame.Relative, 900.0, Dock, 0.5, "tug") }; break;
                case "lost 5 s before the dock": station = new[] { Section(ReferenceFrame.Relative, 900.0, Dock - 5.0, 0.5, "ship") }; break;
                case "one sample": station = new[] { Section(ReferenceFrame.Relative, Dock - 0.2, Dock - 0.1, 0.5, "ship") }; break;
                case "base": station = new[] { Section(ReferenceFrame.Relative, 900.0, Dock, 0.5, "ship", SegmentEnvironment.SurfaceStationary) }; break;
                case "ship beside another": ship = new[] { Section(ReferenceFrame.Relative, 900.0, Dock, 0.5, "tug") }; break;
                case "ship lost 5 s before the dock": ship = new[] { Section(ReferenceFrame.Absolute, 900.0, Dock - 5.0, 0.5) }; break;
            }
            Flight f = MadeUp(ship, station);
            if (what == "no dock")
                f.Tree.BranchPoints.Clear();
            if (what == "another station")
                f.Station.VesselPersistentId = 9u;
            f.Ship.IsDebris = what == "debris";
            Assert.False(f.TryBuild(out _, out string refusal));
            Assert.Equal(expected, refusal);
        }
    }
}
