using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    // The per-frame probe lens samples a live faithful ghost (todo S16-PARITY-SAMPLES-NOTHING).
    //
    // Every other GhostMap parity test calls ComputeFaithfulOrbitParity itself inside one synchronous
    // call, so MapRenderProbe.LateUpdate never sees its ghost: the probe's own pass (the ghost-pid walk,
    // the icon-suppression gate, the Director seed gate, the sample / over-tolerance accounting and its
    // rate-limited summary line) is never reached. On the S1.6 host the only map ghost the probe met was
    // a corpus ghost with no orbit segments, so every summary read `sampled=0` and the lane's
    // overTolerance forbid could not match.
    //
    // This test keeps one faithful orbital ghost alive across frames and waits for the probe's own
    // `faithful-parity summary` line to report it sampled, with no sample over tolerance. The committed
    // list holds only the test recording while it waits (the sibling tests' swap, held for longer), and
    // every other ghost map vessel is removed first, so the sampled ghost is this one. The summary is
    // VerboseRateLimited on a 5 s wall window, so the wait is bounded by a few windows; the first summary
    // after creation can still read the ghost's creation frames (renderer not started, icon not yet
    // driven), so a sampled=0 summary in between is read and waited past, not failed on.
    //
    // Fails (never skips) when no sampled summary arrives: a lens that stopped reaching a live ghost is
    // exactly the regression this exists to catch.
    public class ProbeLensSamplesLiveGhostTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private const string KerbinBodyName = "Kerbin";
        private const double Sma = 800000.0;
        private const double Ecc = 0.0;
        private const double Inc = 0.0;
        private const double SegmentLeadSeconds = 60.0;
        private const double SegmentSpanSeconds = 3600.0;

        // Three summary windows (5 s each) plus slack: the window active at creation, one that may read the
        // ghost's creation frames, and one that must read it sampled.
        private const float SummaryWaitWallSeconds = 20.0f;

        private const string SummaryMarker = "faithful-parity summary sampled=";

        [InGameTest(Category = "GhostMap", Scene = GameScenes.FLIGHT,
            Description = "The per-frame MapRenderProbe lens samples a live faithful orbital ghost across "
                + "frames: its own faithful-parity summary reports sampled>=1 and overTolerance=0 (the probe "
                + "pass the synchronous parity tests never reach)")]
        public IEnumerator ProbeLens_SamplesLiveFaithfulGhostAcrossFrames()
        {
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == KerbinBodyName);
            if (kerbin == null)
                InGameAssert.Skip("Kerbin not found in FlightGlobals.Bodies (non-stock pack)");

            double liveUT = Planetarium.GetUniversalTime();
            double startUT = liveUT - SegmentLeadSeconds;
            OrbitSegment seg = BuildSegment(startUT);
            Recording rec = BuildRecording(seg);

            List<Recording> prevRecordings = RecordingStore.CommittedRecordings != null
                ? new List<Recording>(RecordingStore.CommittedRecordings)
                : new List<Recording>();
            List<RecordingTree> prevTrees = RecordingStore.CommittedTrees != null
                ? new List<RecordingTree>(RecordingStore.CommittedTrees)
                : new List<RecordingTree>();
            bool tracingPrev = MapRenderTrace.ForceEnabledForTesting;
            bool? verbosePrev = ParsekLog.VerboseOverrideForTesting;
            Action<string> observerPrev = ParsekLog.TestObserverForTesting;

            var summaries = new List<string>();
            string sampledSummary = null;
            bool observing = false;
            uint pid = 0u;

            try
            {
                // The probe returns at its first line unless the tracer is on; verbose carries its summary.
                MapRenderTrace.ForceEnabledForTesting = true;
                ParsekLog.VerboseOverrideForTesting = true;
                ParsekLog.TestObserverForTesting = line =>
                {
                    observerPrev?.Invoke(line);
                    if (!observing || string.IsNullOrEmpty(line))
                        return;
                    int at = line.IndexOf(SummaryMarker, StringComparison.Ordinal);
                    if (at < 0 || line.IndexOf("[" + MapRenderTrace.Tag + "]", StringComparison.Ordinal) < 0)
                        return;
                    string summary = line.Substring(at);
                    summaries.Add(summary);
                    if (sampledSummary == null && ReadSummaryCount(summary, "sampled=") > 0)
                        sampledSummary = summary;
                };

                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                GhostMapPresence.RemoveAllGhostVessels("probe-lens-dwell-start");
                RecordingStore.AddCommittedInternal(rec);
                int recordingIndex = RecordingStore.CommittedRecordings.Count - 1;

                Vessel ghost = GhostMapPresence.CreateGhostVesselFromSource(
                    recordingIndex, rec, GhostMapPresence.TrackingStationGhostSource.Segment,
                    seg, default(TrajectoryPoint), liveUT, loopEpochShiftSeconds: 0.0);
                if (ghost == null || ghost.orbitDriver == null || ghost.orbitDriver.orbit == null)
                    InGameAssert.Skip("Faithful ghost did not create in this context (no proto)");
                pid = ghost.persistentId;
                InGameAssert.IsTrue(GhostMapPresence.IsGhostMapVessel(pid),
                    "the test ghost must be registered as a ghost map vessel");

                observing = true;
                float deadline = Time.realtimeSinceStartup + SummaryWaitWallSeconds;
                int frames = 0;
                while (sampledSummary == null && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                    frames++;
                    if (!GhostMapPresence.IsGhostMapVessel(pid))
                        break;
                }
                observing = false;

                int ghostCount = GhostMapPresence.ghostMapVesselPids != null
                    ? GhostMapPresence.ghostMapVesselPids.Count
                    : 0;
                bool stillRegistered = GhostMapPresence.IsGhostMapVessel(pid);
                string seen = summaries.Count == 0 ? "(none)" : string.Join(" || ", summaries.ToArray());

                InGameAssert.IsTrue(stillRegistered, string.Format(IC,
                    "the test ghost pid={0} left the ghost map set during the wait (frames={1}); "
                    + "something tore it down. summaries seen: {2}",
                    pid, frames, seen));
                InGameAssert.IsNotNull(sampledSummary, string.Format(IC,
                    "the MapRenderProbe lens never sampled the live faithful ghost pid={0} within {1:F0} s "
                    + "(frames={2} ghosts={3} iconSuppressed={4}); summaries seen: {5}",
                    pid, SummaryWaitWallSeconds, frames, ghostCount,
                    GhostMapPresence.IsIconSuppressed(pid), seen));

                int sampled = ReadSummaryCount(sampledSummary, "sampled=");
                int over = ReadSummaryCount(sampledSummary, "overTolerance=");
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ProbeLens_SamplesLiveFaithfulGhostAcrossFrames: pid={0} frames={1} ghosts={2} "
                    + "summaries={3} sampled={4} overTolerance={5}",
                    pid, frames, ghostCount, summaries.Count, sampled, over));

                InGameAssert.AreEqual(1, ghostCount, string.Format(IC,
                    "only the test ghost may be on the map while the probe is read, so the sampled count is "
                    + "its own; ghosts={0}", ghostCount));
                InGameAssert.AreEqual(0, over, string.Format(IC,
                    "a faithful ghost drawn from its own recorded segment must read no sample over tolerance; "
                    + "summary: {0}", sampledSummary));
            }
            finally
            {
                observing = false;
                ParsekLog.TestObserverForTesting = observerPrev;
                ParsekLog.VerboseOverrideForTesting = verbosePrev;
                MapRenderTrace.ForceEnabledForTesting = tracingPrev;
                GhostMapPresence.RemoveAllGhostVessels("probe-lens-dwell-cleanup");
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
            }
        }

        // Reads "<key><int>" out of a summary line; -1 when absent or unparsable.
        internal static int ReadSummaryCount(string summary, string key)
        {
            if (string.IsNullOrEmpty(summary) || string.IsNullOrEmpty(key))
                return -1;
            int at = summary.IndexOf(key, StringComparison.Ordinal);
            if (at < 0)
                return -1;
            int start = at + key.Length;
            int end = start;
            while (end < summary.Length && char.IsDigit(summary[end]))
                end++;
            if (end == start)
                return -1;
            return int.TryParse(summary.Substring(start, end - start), NumberStyles.None, IC, out int value)
                ? value
                : -1;
        }

        private static OrbitSegment BuildSegment(double startUT)
        {
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = startUT + SegmentSpanSeconds,
                inclination = Inc,
                eccentricity = Ecc,
                semiMajorAxis = Sma,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = 0.0,
                epoch = startUT,
                bodyName = KerbinBodyName,
                isPredicted = false,
                orbitalFrameRotation = Quaternion.identity,
                angularVelocity = Vector3.zero,
            };
        }

        // No MarkFilesDirty: the recording is committed for several frames, and a save in that window must
        // not write a sidecar for it (the lane pins the corpus sidecar count).
        private static Recording BuildRecording(OrbitSegment seg)
        {
            var rec = new Recording
            {
                RecordingId = "probe-lens-dwell-" + Guid.NewGuid().ToString("N"),
                VesselName = "Parsek Probe Lens Dwell Test",
                TerminalStateValue = null,
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = KerbinBodyName,
                TerminalOrbitBody = KerbinBodyName,
                TerminalOrbitSemiMajorAxis = Sma,
                TerminalOrbitEccentricity = Ecc,
                TerminalOrbitInclination = Inc,
                TerminalOrbitLAN = 0.0,
                TerminalOrbitArgumentOfPeriapsis = 0.0,
                TerminalOrbitMeanAnomalyAtEpoch = 0.0,
                TerminalOrbitEpoch = seg.startUT,
                ExplicitStartUT = seg.startUT,
                ExplicitEndUT = seg.endUT,
                PlaybackEnabled = true,
            };
            rec.Points.Add(BuildPoint(seg.startUT, 0.0));
            rec.Points.Add(BuildPoint(seg.endUT, 5.0));
            rec.OrbitSegments.Add(seg);
            return rec;
        }

        private static TrajectoryPoint BuildPoint(double ut, double longitude)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = 0.0,
                longitude = longitude,
                altitude = Sma - 600000.0,
                rotation = Quaternion.identity,
                velocity = new Vector3(0f, 2200f, 0f),
                bodyName = KerbinBodyName,
            };
        }
    }
}
