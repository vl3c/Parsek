using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.RouteDestinationLockTests;
using T = Parsek.Tests.MissionTripTestSupport;

namespace Parsek.Tests
{
    /// <summary>
    /// Which stations time a mission's launches (TripTiming): the trip read from the recording, the
    /// one a route knows when that cannot be read, and the identity a station is followed by. The
    /// LSD-6 host's tug leaves Station A at 471.57 and docks at B at 633.95.
    /// </summary>
    [Collection("Sequential")]
    public class TripTimingTests : IDisposable
    {
        private const uint NewPid = 4242u;
        private readonly List<string> lines = new List<string>();

        public TripTimingTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionLoopUnitBuilder.SuppressLogging = false;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
        }

        private static GhostPlaybackLogic.LoopUnit Unit(F.Loaded f, Mission m) => Assert.Single(
            MissionLoopUnitBuilder.Build(new List<Mission> { m }, new[] { f.Tree }, f.Committed, 30.0, f.Source)
                .UnitsByOwner.Values);

        private static Mission Backing(F.Loaded f)
            => RouteBackingMission.BuildMission(RouteStationLadderFixtureTests.Lsd6Route(f), 4201.57);

        [Fact]
        public void Deciding_TheReadTrip_ElseTheKnownOne_AndNoneForALoop()
        {
            MissionTrip known = T.Trip(1u, 100.0, (2u, 200.0)), read = T.Trip(1u, 100.0, (2u, 200.0), (3u, 250.0));
            var route = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, "t", "Route") { KnownTrip = known };

            Assert.Same(read, TripTiming.Deciding(route, read));
            Assert.Same(known, TripTiming.Deciding(route, null));
            read.Problem = MissionTripReader.ProblemUndockSides;
            Assert.Same(known, TripTiming.Deciding(route, read));
            route.KnownTrip = null;
            Assert.Null(TripTiming.Deciding(route, read));
            Assert.Null(TripTiming.Deciding(new Mission("m", "t", "Loop") { KnownTrip = known }, T.Trip(1u, 100.0)));
            Assert.Null(TripTiming.Deciding(null, known));
        }

        // catches: a launch timed to a station the route does not deliver to, or to none: a first
        // dock without cargo, a destination without a Dock branch point (a claw, an old recording) or
        // launched in the same flight, a stop in orbit on the way to a delivery on the ground.
        [Fact]
        public void Deciding_TheKnownTrip_WhenTheRecordingShowsAnotherStartOrDestination()
        {
            MissionTrip known = T.Trip(1u, 100.0, (2u, 200.0));
            var route = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, "t", "Route") { KnownTrip = known };
            void KnownDecides(MissionTrip read, string verdict)
            {
                Assert.Same(route.KnownTrip, TripTiming.Deciding(route, read));
                Assert.EndsWith(" route=used: " + verdict, TripTiming.FormatLine(route, read, out _));
            }

            KnownDecides(T.Trip(1u, 100.0, (3u, 150.0), (2u, 200.0)), "destination route=2@200.00");
            KnownDecides(T.Trip(1u, 100.0), "destination route=2@200.00");
            KnownDecides(T.Trip(0u, double.NaN, (2u, 200.0)), "start route=1@100.00");
            KnownDecides(T.Trip(1u, 90.0, (2u, 200.0)), "start route=1@100.00");
            route.KnownTrip = T.Trip(1u, 100.0);
            KnownDecides(T.Trip(1u, 100.0, (2u, 200.0)), "destination route=none");
            route.KnownTrip = null;
            KnownDecides(T.Trip(0u, double.NaN, (2u, 200.0)), "destination route=none");
            KnownDecides(T.Trip(1u, 100.0), "start route=none");

            // A new identity at the same undock and dock is no other visit.
            route.KnownTrip = T.Trip(11u, 100.4, (12u, 200.4));
            Assert.Equal(12u, TripTiming.Deciding(route, T.Trip(1u, 100.0, (2u, 200.0))).DestinationFocus.StationPid);
        }

        // catches: the two trips merged, or the cargo's stations preferred, where both can be read.
        [Fact]
        public void BothReadable_ButDifferent_TheReadTripTimesTheRoute_AndTheLogSaysSo()
        {
            F.Loaded f = F.Load();
            Mission mission = Backing(f);
            string expected = T.Describe(Unit(f, mission));
            Assert.Contains(lines, l => l.Contains("[VERBOSE][Mission] Mission trip:") && l.EndsWith("route=same"));
            Reset();

            double dockUT = mission.KnownTrip.DestinationFocus.DockUT;
            mission.KnownTrip = T.Trip(F.StationAPid, 471.57, (F.StationBPid, dockUT), (F.StationAPid, 800.0));
            Assert.Equal(expected, T.Describe(Unit(f, mission)));
            Assert.Contains(lines, l => l.Contains("[INFO][Mission] Mission trip:")
                && l.EndsWith("route=differs: return dock route=800.00"));
        }

        // catches: a route that loses its start station when that station has a new pid and guid after
        // the recorded undock. The reader names it as it was first met; only the route's identity
        // finds the live vessel, and nothing else of the known trip may come with it.
        [Fact]
        public void ARekeyedStartStation_IsReadLiveByTheRoutesIdentity()
        {
            F.Loaded f = F.Load();
            Mission mission = Backing(f);
            StationLiveOrbit live = f.Source.Live[F.StationAPid];
            live.LaunchGuid = mission.KnownTrip.StartStationGuid = "99999999999999999999999999999999";
            mission.KnownTrip.StartStationPid = NewPid;
            f.Source.Live.Remove(F.StationAPid);
            f.Source.Live[NewPid] = live;
            f.Source.Vessels.RemoveAll(v => v.Pid == F.StationAPid);
            f.Source.Vessels.Add(TestLiveVessel.Of(NewPid, live.LaunchGuid));

            Assert.True(Unit(f, mission).RelaunchSchedule.IsStationLadder);

            Assert.True(StationLoopCancel.TryGetRouteBackingOriginReading(mission.Id, out StationLoopReading start));
            Assert.Equal(NewPid, start.StationPid);
            Assert.False(start.NotMatched);
            Assert.DoesNotContain(lines, l => l.Contains(" route=used"));
        }

        [Fact]
        public void WithIdentitiesOf_TakesOnlyWhoAStationIs_AtTheSameUndockOrDock()
        {
            MissionTrip read = T.Trip(1u, 100.0, (2u, 200.0), (3u, 300.0), (1u, 400.0));
            Assert.Same(read, read.WithIdentitiesOf(null));
            Assert.Same(read, read.WithIdentitiesOf(T.Trip(1u, 100.0, (2u, 200.0))));

            // The station of the stop at 300 is met by the route at another time: not taken.
            MissionTrip known = T.Trip(11u, 100.4, (12u, 200.4), (13u, 350.0));
            MissionTrip trip = read.WithIdentitiesOf(known);

            Assert.Equal(11u, trip.StartFocus.StationPid);
            Assert.Equal(100.0, trip.StartFocus.DockUT);
            Assert.Equal(12u, trip.DestinationFocus.StationPid);
            Assert.Equal(200.0, trip.DestinationFocus.DockUT);
            Assert.Equal(3u, trip.FocusAt(300.0).StationPid);
            Assert.Equal(11u, trip.ReturnFocus.StationPid);
            Assert.Equal(400.0, trip.ReturnFocus.DockUT);
            Assert.Equal(1u, read.StartStationPid);

            // Another start: neither its undock nor who it is agrees.
            Assert.Equal(1u, read.WithIdentitiesOf(T.Trip(11u, 150.0, (12u, 200.0))).StartStationPid);
        }

        // catches: the wait at B given to another station than the one the route flies on to: D between
        // two visits at B, also when no docked wait is known (a stay at B without a coast on rails).
        [Fact]
        public void NextStation_IsTheOneOfTheRoutesLastDock()
        {
            MissionTrip Trip(bool toC)
            {
                MissionTrip trip = T.Trip(1u, 100.0);
                trip.AddStop(2u, null, 200.0, false);
                trip.AddStop(4u, null, 300.0, false);
                trip.AddStop(2u, null, 400.0, false);
                if (toC)
                    trip.AddStop(3u, null, 500.0, false);
                return trip;
            }
            var route = new Mission("r" + StationLoopCancel.RouteBackingIdSuffix, "t", "Route") { KnownTrip = Trip(true) };

            Assert.False(StationNextLock.FocusFor(route, Trip(true)).IsSet);
            route.RouteNextDockUT = 500.4;
            Assert.Equal(3u, StationNextLock.FocusFor(route, Trip(true)).StationPid);
            Assert.False(StationNextLock.FocusFor(route, null).IsSet);

            // C launched by the mission itself is no stop of the read trip: the route's own trip decides.
            MissionTrip read = Trip(false);
            Assert.Same(route.KnownTrip, TripTiming.Deciding(route, read));
            Assert.EndsWith(" route=used: next station route=3@500.00", TripTiming.FormatLine(route, read, out _));
            route.RouteNextDockUT = double.NaN;
            Assert.Same(read, TripTiming.Deciding(route, read));
            route.RouteNextDockUT = 500.0;
            Assert.NotSame(route.KnownTrip, TripTiming.Deciding(route, Trip(true)));
        }

        // catches: the station the run flies on to lost because the route does not deliver there, or
        // named twice because it does.
        [Fact]
        public void KnownTrip_StartsAtTheDestination_AndEndsWithTheNextStation()
        {
            RouteStop Stop(uint pid, double dockUT, bool surface = false) => new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = pid, IsSurface = surface }, RecordedDockUT = dockUT,
            };
            var route = new Route
            {
                Origin = new RouteEndpoint { VesselPersistentId = 1u, LaunchGuid = "a" }, RecordedOriginUndockUT = 100.0,
                Stops = new List<RouteStop>
                {
                    Stop(9u, 150.0, true), Stop(2u, 200.0), null, Stop(0u, 250.0), Stop(8u, double.NaN), Stop(7u, 280.0, true),
                    Stop(3u, 300.0),
                },
            };
            RouteBackingMission.RouteDestinationStation destination = RouteBackingMission.ResolveDestinationStation(route);
            string Stops(MissionTrip t) => string.Join(" ", t.Stops.Select(s => s.StationPid + (s.OnGround ? "g" : "s")));

            Assert.Equal("2s 7g 3s", Stops(RouteBackingMission.KnownTripFor(route, true, destination, null)));
            var next = new RouteDockedNext { StationPid = 3u, StationGuid = "c", DockUT = 300.5 };
            MissionTrip trip = RouteBackingMission.KnownTripFor(route, true, destination, next);
            Assert.Equal("2s 7g 3s", Stops(trip));
            Assert.Equal("c", trip.FocusAt(300.5).StationGuid);
            Assert.Equal(300.5, trip.FocusAt(300.5).DockUT);
            route.Stops.RemoveAt(route.Stops.Count - 1);
            Assert.Equal("2s 7g 3s", Stops(RouteBackingMission.KnownTripFor(route, true, destination, next)));

            Assert.Empty(RouteBackingMission.KnownTripFor(route, true, default, null).Stops);
            Assert.False(RouteBackingMission.KnownTripFor(route, false, destination, null).StartFocus.IsSet);
            Assert.Null(RouteBackingMission.KnownTripFor(route, false, default, null));
        }

        // catches: a reader that fails taking the unit down with it (the whole build throws).
        [Fact]
        public void AReaderThatThrows_IsAProblem_WithOneWarning()
        {
            F.Loaded f = F.Load();
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
            {
                [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(0.0, 1.0),
            };
            for (int i = 0; i < 2; i++)
                Assert.Equal(MissionTripReader.ProblemThrew,
                    TripTiming.Read(Backing(f), f.Tree, windows, new Broken()).Problem);
            Assert.Single(lines, l => l.Contains("[WARN]") && l.Contains("reading failed: InvalidOperationException"));
        }

        private sealed class Broken : IReadOnlyList<Recording>
        {
            public Recording this[int index] => throw new InvalidOperationException("broken");
            public int Count => 1;
            public IEnumerator<Recording> GetEnumerator() => throw new InvalidOperationException("broken");
            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
