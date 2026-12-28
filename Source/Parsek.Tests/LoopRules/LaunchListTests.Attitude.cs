using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    public partial class LaunchListTests
    {
        // catches: a friend's ship that points anywhere on the long way in to its station, where the recording has an orbit and no samples:
        // it has the attitude to its path there that the orbit was recorded with, as the scenes turn a ghost on an orbit.
        [Theory]
        [InlineData("duna-station-ike-recorded")]
        [InlineData("duna-station-landing-recorded")]
        [InlineData("duna-two-stations-recorded")]
        [InlineData("ike-station-recorded")]
        [InlineData("duna-depot-undocked")]
        public void OnItsWayInToAStation_AShipPointsAsItsRecordedOrbitSays(string fixture)
        {
            Fly(fixture);
            Share(flight.NowUT);
            int seen = 0;
            double worst = 0.0;
            foreach (StandingLoop loop in ThroughAFile(out _).Where(l => l.IsListed))
            {
                foreach (string id in loop.RecordingIds().Distinct())
                {
                    var ship = new RivalLoopShip(FriendsOf(id), loop.Number);
                    ship.AddListed(loop);
                    StandingLoopLaunch launch = loop.Launches[0];
                    StandingLoopWayShip way = loop.LoopWays[launch.Way].Ships.FirstOrDefault(s => s.RecordingId == id);
                    if (way == null)
                        continue;
                    RivalFlight copy = ship.AsFlown.MovedCopy(ship.At(launch.UT + way.Parts[0].AfterSeconds + 1.0).Move, world.BridgeBodyOf, null, loop.Number);
                    foreach (StandingLoopPart part in way.Parts.Where(p => p.Beside > 0 && p.Orbit >= 0))
                    {
                        double from = launch.WhenAt(way, part.AfterSeconds);
                        List<TrajectoryPoint> told = copy.Points.Where(p => p.ut > from + 1e-3 && p.ut < from + part.Seconds - 1e-3).ToList();
                        StandingLoopBeside beside = way.Besides[part.Beside - 1];
                        for (int i = 1; i < told.Count - 1; i++)
                        {
                            double recorded = part.RecordedUT + (told[i].ut - from);
                            OrbitSegment on = ship.AsFlown.OrbitSegments.FirstOrDefault(s => s.startUT <= recorded && s.endUT >= recorded && s.bodyName == told[i].bodyName);
                            if (on.bodyName == null || launch.HurriesOf(id) != null || (beside.Places.Count > 0 && recorded > beside.Places[0].RecordedUT))
                                continue;
                            double degrees = DegreesApart(OnItsWay(told[i - 1], told[i], told[i + 1], on.orbitalFrameRotation), told[i].rotation);
                            worst = Math.Max(worst, degrees);
                            seen++;
                        }
                    }
                }
            }
            output.WriteLine(FormattableString.Invariant($"{fixture} samples={seen} worst={worst:F3}"));
            Assert.True(seen > 1000, "too little of the way in was looked at: " + seen);
            // The way in is led to the station bit by bit, so that it bends off the orbit by less than a degree.
            Assert.InRange(worst, 0.0, 1.5);
        }

        // From three places over the ground, one after the other: in space it moves on by as much as the ground turns.
        private Quaternion OnItsWay(TrajectoryPoint before, TrajectoryPoint at, TrajectoryPoint after, Quaternion toItsPath)
        {
            TrajectoryMath.BoundaryFrame.BodyRotation turns = world.BridgeBodyOf(at.bodyName).Value.Rotation;
            Vector3d InSpace(TrajectoryPoint p)
            {
                double lat = p.latitude * Math.PI / 180.0, r = turns.Radius + p.altitude;
                double lon = (p.longitude + TrajectoryMath.BoundaryFrame.RotationAngleDegAt(turns, p.ut) - TrajectoryMath.BoundaryFrame.RotationAngleDegAt(turns, at.ut)) * Math.PI / 180.0;
                return new Vector3d(r * Math.Cos(lat) * Math.Cos(lon), r * Math.Sin(lat), r * Math.Cos(lat) * Math.Sin(lon));
            }
            Vector3d a = InSpace(before), b = InSpace(at), c = InSpace(after);
            double h = at.ut - before.ut, k = after.ut - at.ut;
            Vector3d speed = (b - a) * (k / (h * (h + k))) + (c - b) * (h / (k * (h + k)));
            return TrajectoryMath.PureMultiply(TrajectoryMath.PureLookRotation((Vector3)speed.normalized, (Vector3)b.normalized), toItsPath);
        }

        private static double DegreesApart(Quaternion a, Quaternion b)
            => 2.0 * Math.Acos(Math.Min(1.0, Math.Abs((double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z + (double)a.w * b.w))) * (180.0 / Math.PI);
    }
}
