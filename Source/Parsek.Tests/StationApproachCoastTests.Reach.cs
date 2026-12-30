using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // How far the ship of a recorded meeting follows a station that is not where the recording left it (StationReach), and
    // the way it slides over when no coast brings it there.
    public partial class StationApproachCoastTests
    {
        private static StationLiveOrbit Reading(in TwoBodyOrbit live) => new StationLiveOrbit
        {
            Found = true, Elements = Segment(live, Meeting, Meeting + 1.0), BodyRadius = Kerbin.Radius,
            BodyGravParameter = Kerbin.GravParameter, BodyHasAtmosphere = true, BodyAtmosphereDepth = 70000.0,
        };

        private TwoBodyOrbit Raised(double meters)
        {
            Vector3d at = station.GetPositionAtUT(Meeting);
            return Circular(at * (1.0 + meters / at.magnitude), 0.0);
        }

        private StationMeetingPoint Met(StationReach reach)
        {
            station.GetStateAtUT(Meeting, out Vector3d p, out Vector3d v);
            return new StationMeetingPoint { BodyName = "Kerbin", UT = Meeting, Inertial = p, HasVelocity = true, InertialVelocity = v, Reach = reach };
        }

        private static StationReach ReachOf(Recording ship, double fromUT = double.NaN, StationMeetingOrigin origin = default(StationMeetingOrigin))
        {
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>();
            if (!double.IsNaN(fromUT))
                windows[0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(fromUT, Dock);
            return StationReach.Of(new StationMeetingCandidate { Origin = origin, UT = Meeting, Carrier = ship },
                null, windows, new List<Recording> { ship }, default(SpeedLimits));
        }

        // catches: a route that stops at a station its ship could still reach, or one that goes on to a station it cannot.
        [Fact]
        public void AStationFartherThanAPush_IsFollowedAsFarAsTheLastCoastReaches()
        {
            StationOrbitMatchResult near = StationOrbitMatch.Classify(Met(ReachOf(Ship())), null, Reading(Raised(10000.0)));
            Assert.True(near.IsFollowed, near.Class + " " + near.MissDistanceMeters);
            Assert.InRange(near.FollowsForMetersPerSecond, 1.0, 100.0);
            Assert.Equal(StationOrbitClass.Moved, StationOrbitMatch.Classify(Met(null), null, Reading(Raised(10000.0))).Class);

            StationOrbitMatchResult far = StationOrbitMatch.Classify(Met(ReachOf(Ship())), null, Reading(Raised(80000.0)));
            Assert.Equal(StationOrbitClass.Moved, far.Class);
            Assert.False(far.IsFollowed);
            Assert.InRange(far.FarthestMeters, 10000.0, 79000.0);
            string said = StationLoopCancel.FormatHowFarOff(far);
            Assert.Contains("80.0 km off, the ship can follow it up to ", said);

            // The number it says is the edge: a little nearer it is followed, a little farther it is not.
            Assert.True(StationOrbitMatch.Classify(Met(ReachOf(Ship())), null, Reading(Raised(far.FarthestMeters * 0.97))).IsFollowed);
            Assert.False(StationOrbitMatch.Classify(Met(ReachOf(Ship())), null, Reading(Raised(far.FarthestMeters * 1.03))).IsFollowed);
        }

        // catches: a ship with nothing to change its path by that is said to follow a station farther than a push brings it.
        [Fact]
        public void AShipWithoutACoast_FollowsNoFartherThanAPush()
        {
            Recording ship = Ship();
            ship.OrbitSegments.Clear();
            StationOrbitMatchResult r = StationOrbitMatch.Classify(Met(ReachOf(ship)), null, Reading(Raised(12000.0)));
            Assert.Equal(StationOrbitClass.Moved, r.Class);
            Assert.Equal(r.MoveLimitMeters, r.FarthestMeters, 6);
            Assert.Null(ReachOf(null));
        }

        // catches: the start station of a flight judged by a coast to it that the flight does not have.
        [Fact]
        public void AShipThatStartsBesideTheStation_IsJudgedByTheCoastItLeavesOn()
        {
            Recording ship = Ship();
            ship.OrbitSegments.Add(Segment(Circular(station.GetPositionAtUT(Meeting) * 1.001, 0.0), Dock, Dock + 1500.0));
            ship.ExplicitEndUT = Dock + 1500.0;
            StationOrbitMatchResult r = StationOrbitMatch.Classify(Met(ReachOf(ship, fromUT: Meeting)), null, Reading(Raised(10000.0)));
            Assert.True(r.IsFollowed, r.Class + " " + r.MissDistanceMeters);
            Recording endsThere = Ship();
            Assert.False(StationOrbitMatch.Classify(Met(ReachOf(endsThere, fromUT: Meeting)), null, Reading(Raised(12000.0))).IsFollowed);
        }

        // catches: a slide straight across to a station a third of an orbit away, which leads through the ground.
        [Theory]
        [InlineData(1.0)]
        [InlineData(60.0)]
        [InlineData(150.0)]
        public void ALongSlide_GoesRoundTheBodyAtTheShipsOwnHeight(double degrees)
        {
            double r = Kerbin.Radius + 100000.0;
            Vector3d Round(double deg, double radius) => new Vector3d(Math.Cos(deg * Math.PI / 180.0), Math.Sin(deg * Math.PI / 180.0), 0) * radius;
            Vector3d then = Round(0.0, r + 50000.0), now = Round(degrees, r + 53000.0), ship = Round(-40.0, r);
            for (int k = 0; k <= 20; k++)
                Assert.InRange(StationApproachCoast.SlidOver(ship, then, now, k / 20.0).magnitude, r - 3100.0, r + 3100.0);
            Assert.True((StationApproachCoast.SlidOver(ship, then, now, 0.0) - ship).magnitude < 1e-6);
            // Beside it the ship keeps its side of the station: nothing turns while they are docked.
            Vector3d beside = then + new Vector3d(30.0, -40.0, 5.0);
            Assert.True((StationApproachCoast.SlidOver(beside, then, now, 1.0) - now - (beside - then)).magnitude < 0.01);
        }
    }
}
