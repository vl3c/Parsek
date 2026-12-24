using System;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>low-capture-orbit</c> injection preset: ONE committed recording of a flight from low
    /// Kerbin orbit to Dres that brakes 10 km over the ground, goes round 6.5 times, raises its low
    /// point at the top and stays in orbit (todo REAIM-AIRLESS-LOW-CAPTURE-ORBIT-JUMP). No recorded
    /// flight has the shape: a capture that low has to be over within seconds, which no committed
    /// transfer stage can do. Consumer: lane LCO-1.
    ///
    /// <para>The flight is <see cref="MoonLaunchFixture"/>'s, computed from the stock bodies, at the
    /// UTs it was computed for (a shift would move the planets from under it). The row is stamped
    /// organized, so a load never cuts it and its id stays.</para>
    /// </summary>
    internal static class LowCaptureOrbitFixture
    {
        internal const string RecordingId = "lowcaptureorbit0000000000000lco1";
        internal const string VesselName = "Low Capture Probe";
        internal const string GroupName = "Synthetic-LowCaptureOrbit";
        internal const string TreeId = "tree-" + RecordingId;
        internal const uint GhostRootPartPid = 100000u;

        /// <summary>Stock's rotation angle of Dres at UT 0 (the recorded flights stand on it:
        /// <c>ReaimTurnedArrivalBurnTests.TheRecordedSamples_StandOnTheRecordedOrbits</c>).</summary>
        internal const double DresGroundAtZeroDeg = 25.0;

        /// <summary><paramref name="lands"/>: the ship comes down from its orbit instead of raising it
        /// (<see cref="LowCaptureLandingFixture"/>).</summary>
        internal static MoonLaunchFixture.Chain BuildChain(bool lands = false)
        {
            MoonLaunchFixture.Chain c = MoonLaunchFixture.BuildChain(new MoonLaunchFixture.Options
            {
                Moon = "Mun", Target = "Dres", TargetGroundAtZeroDeg = DresGroundAtZeroDeg,
                StartFrom = MoonLaunchFixture.Start.MoonOrbit, KerbinParkRevs = 4.3,
                ArriveBy = MoonLaunchFixture.Arrival.Aerocapture, AirPasses = 0, ParkFirstRevs = 6.5,
                LandInTheEnd = lands, BrakesOverTheSite = lands,
            });
            // From the low Kerbin orbit on.
            c.Segments.RemoveRange(0, c.Segments.FindIndex(s => s.bodyName == "Kerbin" && s.eccentricity < 0.01));
            c.StartBody = "Kerbin";
            c.LaunchUT = c.Segments[0].startUT;
            return c;
        }

        internal static RecordingBuilder BuildRecording(MoonLaunchFixture.Chain c)
        {
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(RecordingId);
            RecordingBuilder b = MoonLaunchFixture.Record(c, RecordingId, VesselName)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup(GroupName)
                .WithSplitRuleVersion(SplitRuleV4.Version);
            b.AddPoint(c.LaunchUT, 0.0, 0.0, MoonLaunchFixture.KerbinParkRadius - SplitRuleV4.BodyOf("Kerbin").Radius, "Kerbin");
            TrajectoryPoint end = MoonLaunchFixture.OverTheGround(c, c.EndUT);
            b.AddPoint(end.ut, end.latitude, end.longitude, end.altitude, end.bodyName);
            // A ghost only: with no vessel snapshot nothing spawns at the end.
            return b.WithGhostVisualSnapshot(VesselSnapshotBuilder.ProbeShip(VesselName, GhostRootPartPid)
                .WithLaunchGuid(guid)
                .AsOrbiting(MoonLaunchFixture.KerbinParkRadius, 0.0, 0.0));
        }

        internal static void PopulateWriter(ScenarioWriter writer)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            writer.AddRecordingAsTree(BuildRecording(BuildChain()));
        }
    }
}
