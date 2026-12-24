using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Reaim;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>moho-direct-landing</c> injection preset: ONE committed recording of a flight from the
    /// Kerbin pad to Moho that lands without an orbit there first. No committed flight can prove the
    /// turned way in (<see cref="LandingAim"/>): the one recorded Moho landing drops a stage that leaves
    /// Moho, so its turn is declined (<c>debris-leaves-target</c>). Consumer: lane V3M.
    ///
    /// <para>Up to its last coast before the capture burn the flight is the recorded one of
    /// <c>moho-orbit-recorded</c>: its own track sections, at their own UTs (a shift would move the
    /// planets from under it). From there it is computed: 600 s of braking that leave the coast at its
    /// place and speed over the ground and set down where the recorded Moho 2 lander stands, the one
    /// place on Moho whose ground height a committed flight tells, then a stay. The row is stamped
    /// organized, so a load never cuts it and its id stays.</para>
    /// </summary>
    internal static class MohoDirectLandingFixture
    {
        internal const string RecordingId = "mohodirectlanding000000000000v3m";
        internal const string VesselName = "Moho Direct Lander";
        internal const string GroupName = "Synthetic-MohoDirectLanding";
        internal const string TreeId = "tree-" + RecordingId;
        internal const uint GhostRootPartPid = 100000u;

        internal const string FlownFixture = "moho-orbit-recorded";
        internal const string FlownRecordingId = "2d99b581c9e942acb8519233a9fbd64b";

        /// <summary>Stock's rotation angle of Moho at UT 0; the recorded Moho samples stand on the recorded
        /// orbits with it (<c>ReaimTurnedArrivalBurnTests.TheRecordedSamples_StandOnTheRecordedOrbits</c>).</summary>
        internal const double MohoGroundAtZeroDeg = 190.0;

        internal const double DescentSeconds = 600.0;
        internal const double StaySeconds = 60.0;
        private const double DescentStepSeconds = 5.0;
        private const double TouchdownSpeed = 5.0;

        // Where the Moho 2 lander stands (moho2-landing-stock, the TERMINAL_POSITION and terrainHeightAtEnd
        // of recording bbdc6f08533a40fe864720396083cfcb).
        internal const double SiteLatitude = 22.814947189582607;
        internal const double SiteLongitude = 13.90142662262666;
        internal const double SiteAltitude = 136.45002469237079;
        internal const double SiteTerrainHeight = 135.36778041537036;
        private static readonly UnityEngine.Quaternion SiteRotation =
            new UnityEngine.Quaternion(0.418486536f, 0.735614657f, 0.35513863f, -0.3970097f);

        private static SplitRuleV4.Body Moho => SplitRuleV4.BodyOf("Moho");

        /// <summary>The recorded flight's track sections up to the end of its last coast at Moho, that coast last.</summary>
        internal static List<TrackSection> FlownSections()
        {
            var flown = new Recording();
            TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(FixtureCorpus.LoadTextNode(Path.Combine(
                FixtureCorpus.HarnessSavesRoot(), FlownFixture, "Parsek", "Recordings", FlownRecordingId + ".prec.txt")), flown);
            int last = flown.TrackSections.FindLastIndex(s => s.checkpoints != null && s.checkpoints.Count > 0);
            return flown.TrackSections.Take(last + 1).ToList();
        }

        internal static OrbitSegment LastCoast(List<TrackSection> flown) => flown[flown.Count - 1].checkpoints.Last();

        internal static double TouchdownUT(OrbitSegment lastCoast) => lastCoast.endUT + DescentSeconds;

        private static Vector3d OverGround(OrbitSegment coast, double ut) => OverGround(coast, ut, ut);

        /// <summary>The place <paramref name="coast"/> has at <paramref name="ut"/>, metres on the axes fixed to
        /// Moho's ground as it stands at <paramref name="groundUT"/> (a loop flies the coast at another time).</summary>
        internal static Vector3d OverGround(OrbitSegment coast, double ut, double groundUT)
        {
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(coast, Moho.GravParameter, out var orbit))
                throw new InvalidOperationException("the recorded coast is no orbit");
            Vector3d r = orbit.GetPositionAtUT(ut);
            double a = -(MohoGroundAtZeroDeg + 360.0 * (groundUT / Moho.RotationPeriod % 1.0)) * Math.PI / 180.0;
            return new Vector3d(r.x * Math.Cos(a) - r.y * Math.Sin(a), r.x * Math.Sin(a) + r.y * Math.Cos(a), r.z);
        }

        internal static TrajectoryPoint Sample(double ut, Vector3d r)
        {
            double radius = r.magnitude;
            return new TrajectoryPoint
            {
                ut = ut, bodyName = "Moho", latitude = Math.Asin(r.z / radius) * 180.0 / Math.PI,
                longitude = Math.Atan2(r.y, r.x) * 180.0 / Math.PI, altitude = radius - Moho.Radius,
                // The game draws a sample that has a clearance at the ground plus that much.
                rotation = SiteRotation, recordedGroundClearance = double.NaN,
            };
        }

        /// <summary>The braking descent: a cubic from the coast's end, place and speed over the ground, to the
        /// site at a walking pace.</summary>
        internal static List<TrajectoryPoint> Descent(OrbitSegment coast)
        {
            double lat = SiteLatitude * Math.PI / 180.0, lon = SiteLongitude * Math.PI / 180.0;
            var up = new Vector3d(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
            Vector3d p0 = OverGround(coast, coast.endUT), p1 = up * (Moho.Radius + SiteAltitude);
            Vector3d v0 = (OverGround(coast, coast.endUT + 0.5) - OverGround(coast, coast.endUT - 0.5)) * DescentSeconds;
            Vector3d v1 = up * (-TouchdownSpeed * DescentSeconds);
            var frames = new List<TrajectoryPoint>();
            int n = (int)(DescentSeconds / DescentStepSeconds);
            for (int i = 0; i < n; i++)
            {
                double s = (double)i / n, s2 = s * s, s3 = s2 * s;
                frames.Add(Sample(coast.endUT + i * DescentStepSeconds,
                    p0 * (2 * s3 - 3 * s2 + 1) + v0 * (s3 - 2 * s2 + s) + p1 * (3 * s2 - 2 * s3) + v1 * (s3 - s2)));
            }
            frames.Add(OnTheSite(coast.endUT + DescentSeconds));
            return frames;
        }

        private static TrajectoryPoint OnTheSite(double ut) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Moho", latitude = SiteLatitude, longitude = SiteLongitude, altitude = SiteAltitude,
            rotation = SiteRotation, recordedGroundClearance = SiteAltitude - SiteTerrainHeight,
        };

        internal static RecordingBuilder BuildRecording()
        {
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(RecordingId);
            List<TrackSection> flown = FlownSections();
            OrbitSegment coast = LastCoast(flown);
            double down = TouchdownUT(coast);
            RecordingBuilder b = new RecordingBuilder(VesselName)
                .WithRecordingId(RecordingId)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup(GroupName)
                .WithSegmentBodyName("Kerbin")
                .WithLaunchIdentity("Launch Pad")
                .WithSplitRuleVersion(SplitRuleV4.Version)
                .WithTerminalState((int)TerminalState.Landed)
                .WithTerrainHeightAtEnd(SiteTerrainHeight)
                .WithTerminalPosition("Moho", SiteLatitude, SiteLongitude, SiteAltitude);
            foreach (TrackSection s in flown)
                b.AddTrackSection(s);
            b.AddTrackSection(SegmentEnvironment.Approach, ReferenceFrame.Absolute, TrackSectionSource.Active,
                coast.endUT, down, Descent(coast), sampleRateHz: (float)(1.0 / DescentStepSeconds));
            b.AddTrackSection(SegmentEnvironment.SurfaceStationary, ReferenceFrame.Absolute, TrackSectionSource.Active,
                down, down + StaySeconds, new List<TrajectoryPoint> { OnTheSite(down), OnTheSite(down + StaySeconds) },
                sampleRateHz: (float)(1.0 / StaySeconds));
            // A ghost only: with no vessel snapshot nothing spawns at the end.
            return b.WithGhostVisualSnapshot(VesselSnapshotBuilder.FlatProbeLander(VesselName, GhostRootPartPid)
                .WithLaunchGuid(guid)
                .AsLanded(SiteLatitude, SiteLongitude, SiteAltitude));
        }

        internal static void PopulateWriter(ScenarioWriter writer)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            writer.AddRecordingAsTree(BuildRecording());
        }
    }
}
