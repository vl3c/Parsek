using System;
using System.Collections.Generic;
using UnityEngine;

namespace Parsek.Tests.Generators
{
    /// <summary>
    /// The <c>standalone-loop-ends</c> injection preset: TWO committed single-recording trees,
    /// each looped on its OWN toggle (the Recordings tab loop, not a Mission loop unit), which
    /// together reach both ways a pass hides its ghost before the next one reuses it. Consumer:
    /// the <c>SLE-1-standalone-loop-shows-every-pass</c> lane (todo
    /// LOOPED-RECORDING-GHOST-INVISIBLE-AFTER-A-HIDDEN-END).
    ///
    /// <para><b>The crash.</b> <see cref="CrashRecordingId"/> ends Destroyed and its period equals
    /// its duration, so the cycle boundary itself plays the explosion, hides the ghost
    /// (<c>GhostPlaybackLogic.HideAllGhostParts</c>) and hands it to the next pass.</para>
    ///
    /// <para><b>The wait.</b> <see cref="WaitRecordingId"/> ends Landed and its period is longer
    /// than its duration, so the pause window hides the ghost.</para>
    ///
    /// <para><b>Shape.</b> A three-part Jumping Flea coming straight down beside the pad over
    /// <see cref="DurationSeconds"/>, one Absolute Atmospheric section (never a boring tail the
    /// optimizer could trim). Both runs lie before the host save's clock, so both loops are
    /// already going when the scene loads. No vessel snapshot: nothing spawns.</para>
    /// </summary>
    internal static class StandaloneLoopEndsFixture
    {
        internal const string CrashRecordingId = "standaloneloopcrash0000000000sle1";
        internal const string CrashVesselName = "Loop Crash Flea";
        internal const string WaitRecordingId = "standaloneloopwait00000000000sle1";
        internal const string WaitVesselName = "Loop Wait Flea";
        internal const string GroupName = "Synthetic-StandaloneLoopEnds";

        /// <summary><c>pad-runway-pair</c>'s own clock (persistent.sfs FLIGHTSTATE UT).</summary>
        internal const double HostSaveUT = 25.25999999999955;

        internal const double DurationSeconds = 20.0;

        /// <summary>Whole seconds, so the crash's period and duration compare equal as doubles: a
        /// duration one bit longer than the period would make the loop overlap itself and leave the
        /// path under test.</summary>
        internal const double StartUT = 3.0;
        internal const double CrashPeriodSeconds = DurationSeconds;
        internal const double WaitPeriodSeconds = DurationSeconds + 10.0;

        /// <summary>The launch pad, and how far north of it each ghost comes down (about 200 m and
        /// 300 m: well inside the full-fidelity range, clear of the vessel on the pad).</summary>
        internal const double PadLatitude = -0.0972;
        internal const double PadLongitude = -74.5577;
        internal const double CrashLatitudeOffset = 0.019;
        internal const double WaitLatitudeOffset = 0.029;

        internal const double StartAltitude = 400.0;
        internal const double EndAltitude = 72.0;
        internal const double SampleSeconds = 2.0;

        internal const uint GhostRootPartPid = 100000u;
        internal const int GhostPartCount = 3;

        internal static RecordingBuilder BuildCrashRecording()
        {
            return Build(CrashRecordingId, CrashVesselName, CrashLatitudeOffset,
                CrashPeriodSeconds, TerminalState.Destroyed);
        }

        internal static RecordingBuilder BuildWaitRecording()
        {
            return Build(WaitRecordingId, WaitVesselName, WaitLatitudeOffset,
                WaitPeriodSeconds, TerminalState.Landed);
        }

        internal static void PopulateWriter(ScenarioWriter writer)
        {
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            writer.AddRecordingAsTree(BuildCrashRecording());
            writer.AddRecordingAsTree(BuildWaitRecording());
        }

        private static RecordingBuilder Build(string recordingId, string vesselName,
            double latitudeOffset, double periodSeconds, TerminalState terminal)
        {
            double t0 = StartUT;
            double end = t0 + DurationSeconds;
            double lat = PadLatitude + latitudeOffset;
            string guid = ScenarioWriter.DeriveVesselLaunchGuid(recordingId);
            double fallRate = (StartAltitude - EndAltitude) / DurationSeconds;

            var frames = new List<TrajectoryPoint>();
            int steps = (int)Math.Round(DurationSeconds / SampleSeconds);
            for (int i = 0; i <= steps; i++)
            {
                double ut = i == steps ? end : t0 + i * SampleSeconds;
                frames.Add(new TrajectoryPoint
                {
                    ut = ut,
                    latitude = lat,
                    longitude = PadLongitude,
                    altitude = StartAltitude - fallRate * (ut - t0),
                    rotation = Quaternion.identity,
                    velocity = Vector3.zero,
                    bodyName = "Kerbin",
                    recordedGroundClearance = double.NaN,
                });
            }

            var b = new RecordingBuilder(vesselName)
                .WithRecordingId(recordingId)
                .WithRecordedVesselGuid(guid)
                .WithRecordingGroup(GroupName)
                .WithSegmentBodyName("Kerbin")
                .WithLaunchIdentity("LaunchPad")
                .WithLoopPlayback(true, periodSeconds)
                .WithTerminalState((int)terminal);
            foreach (TrajectoryPoint p in frames)
                b.AddPoint(p.ut, p.latitude, p.longitude, p.altitude, p.bodyName);
            b.AddTrackSection(
                SegmentEnvironment.Atmospheric, ReferenceFrame.Absolute, TrackSectionSource.Active,
                t0, end, frames: frames, sampleRateHz: (float)(1.0 / SampleSeconds));
            b.WithGhostVisualSnapshot(
                VesselSnapshotBuilder.FleaRocket(vesselName, null, GhostRootPartPid)
                    .WithLaunchGuid(guid)
                    .AsLanded(lat, PadLongitude, EndAltitude));
            return b;
        }
    }
}
