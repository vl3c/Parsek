using System;
using Parsek.InGameTests;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>outer-planets</c> injection preset: three committed single-recording trees on
    /// <c>gloops-airshow</c>, one craft in orbit of Sarnus, one of Urlum and one of Eeloo (a moon
    /// of Sarnus with Outer Planets Mod). Consumer: lane <c>OPM-1-outer-planets-replays</c> on the
    /// <c>modded-planets</c> install, and its in-game <c>OuterPlanetsReplay</c> category. The bodies
    /// exist only with the mod, so no other install can fly it.
    ///
    /// <para><b>Shape.</b> A second of two samples, then one orbit segment to the end. The orbit is
    /// circular and polar with its periapsis at the north pole (inc 90, argPe 90, mean anomaly 0 at
    /// the segment's start), so the samples sit at latitude 90 whatever the body's rotation and
    /// whatever its gravity: the radius is the only body fact the fixture needs, and it comes, with
    /// the orbit's size, from <see cref="OuterPlanetsReplayPreset"/> (offline numbers, see there).
    /// One ControllerChange event at the end keeps the load-time tail trim off the orbit (the FRM
    /// presets' shape). A ghost-visual snapshot and no vessel snapshot: nothing spawns.</para>
    ///
    /// <para><b>Rewatch.</b> The Sarnus recording is added first and is the only one with a launch
    /// save (the host save as it stood before the injection, copied by
    /// <c>ScenarioWriter.WriteRewindSaveFiles</c>), so it is the one a Mission Rewatch can open. Its
    /// window is short so the lane can wait past its end; the other two outlast the whole run.</para>
    /// </summary>
    internal static class OuterPlanetsFixture
    {
        internal const string GroupName = "Synthetic-OuterPlanets";
        internal const string SarnusRewindSave = "parsek_rw_opmsar";

        /// <summary><c>gloops-airshow</c>'s own clock (persistent.sfs FLIGHTSTATE UT).</summary>
        internal const double HostSaveUT = 21.16;

        /// <summary>Every recording opens this long after the host save's clock: a Mission Rewatch
        /// starts its flight <c>RewatchDecisions.CountdownUT</c> (10 s) before the root's start,
        /// which must not lie before the launch save's own clock.</summary>
        internal const double StartAfterSaveSeconds = 15.0;

        /// <summary>The sampled stretch before the orbit segment.</summary>
        internal const double SampledSeconds = 1.0;

        internal const double InclinationDegrees = 90.0;
        internal const double ArgumentOfPeriapsisDegrees = 90.0;

        internal static double StartUTFor(double saveUT)
        {
            return saveUT + StartAfterSaveSeconds;
        }

        internal static RecordingBuilder BuildRecording(OuterPlanetsReplayPreset.Entry e, double saveUT)
        {
            double t0 = StartUTFor(saveUT);
            double segStart = t0 + SampledSeconds;
            double end = t0 + e.DurationSeconds;
            double alt = e.SemiMajorAxis - e.OfflineRadius;
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(e.RecordingId);

            var b = new RecordingBuilder(e.VesselName)
                .WithRecordingId(e.RecordingId)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup(GroupName)
                .WithLaunchIdentity("LaunchPad");
            if (e.RecordingId == OuterPlanetsReplayPreset.SarnusRecordingId)
                b.WithRewindSave(SarnusRewindSave);
            b.AddPoint(t0, 90.0, 0.0, alt, body: e.BodyName);
            b.AddPoint(segStart, 90.0, 0.0, alt, body: e.BodyName);
            b.AddOrbitSegment(segStart, end,
                inc: InclinationDegrees, ecc: 0.0, sma: e.SemiMajorAxis, lan: 0.0,
                argPe: ArgumentOfPeriapsisDegrees, mna: 0.0, epoch: segStart, body: e.BodyName);
            b.AddSegmentEvent(SegmentEventType.ControllerChange, end, "opm-keep-orbit-tail");
            b.WithTerminalState((int)TerminalState.Orbiting);
            b.WithTerminalOrbit(e.BodyName, e.SemiMajorAxis, 0.0, InclinationDegrees, 0.0,
                ArgumentOfPeriapsisDegrees, 0.0, segStart);
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.ProbeShip(e.VesselName,
                        ScenarioWriter.DeriveVesselPersistentId(e.RecordingId))
                    .WithLaunchGuid(guid));
            return b;
        }

        internal static void PopulateWriter(ScenarioWriter writer, double saveUT)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            foreach (OuterPlanetsReplayPreset.Entry e in OuterPlanetsReplayPreset.Entries)
                writer.AddRecordingAsTree(BuildRecording(e, saveUT));
        }
    }
}
