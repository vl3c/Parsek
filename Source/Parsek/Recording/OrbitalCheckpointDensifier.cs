using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    internal delegate bool TryResolveOrbitalCheckpointBody(
        string bodyName,
        out double bodyRadius,
        out double gravParameter);

    internal delegate bool TryBuildOrbitalCheckpointPoint(
        OrbitSegment segment,
        double ut,
        double bodyRadius,
        double gravParameter,
        out TrajectoryPoint point);

    internal struct OrbitalCheckpointDensifyResult
    {
        public int AddedPoints;
        public int ExistingPoints;
        public int FinalPoints;
        public int SegmentCount;
        public double AnomalySpanDegrees;
        public string Reason;
        public bool Capped;
    }

    internal static class OrbitalCheckpointDensifier
    {
        internal const double MinDensifyDurationSeconds = 600.0;
        internal const double TrueAnomalyStepDegrees = 5.0;
        internal const int MaxAddedPointsPerSection = 360;
        internal const string PolicyDescription = "trueAnomalyStep=5deg minDuration=600s maxAdded=360 endpoints=true lonFrame=sampleUT";

        private const double TwoPi = 2.0 * Math.PI;
        private const double DuplicateUtTolerance = 0.001;
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        internal static int DensifyRecording(Recording rec)
        {
            return DensifyRecording(
                rec,
                TryResolveKspBodyConstants,
                TryBuildKspOrbitalCheckpointPoint,
                syncFlatTrajectory: true,
                logDecisions: true);
        }

        internal static int DensifyRecording(
            Recording rec,
            TryResolveOrbitalCheckpointBody resolveBody,
            TryBuildOrbitalCheckpointPoint buildPoint,
            bool syncFlatTrajectory,
            bool logDecisions)
        {
            if (rec == null || rec.TrackSections == null || rec.TrackSections.Count == 0)
                return 0;

            int totalAdded = 0;
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection section = rec.TrackSections[i];
                if (section.referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                    continue;

                OrbitalCheckpointDensifyResult result = DensifySection(
                    ref section,
                    resolveBody,
                    buildPoint);
                rec.TrackSections[i] = section;
                totalAdded += result.AddedPoints;

                if (logDecisions)
                    LogDecision(rec, i, section, result);
            }

            if (totalAdded > 0)
            {
                if (syncFlatTrajectory)
                    TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec, allowRelativeSections: true);
                rec.CachedStats = null;
                rec.CachedStatsPointCount = 0;
            }

            return totalAdded;
        }

        internal static OrbitalCheckpointDensifyResult DensifySection(
            ref TrackSection section,
            TryResolveOrbitalCheckpointBody resolveBody,
            TryBuildOrbitalCheckpointPoint buildPoint)
        {
            if (section.frames == null)
                section.frames = new List<TrajectoryPoint>();

            var result = new OrbitalCheckpointDensifyResult
            {
                ExistingPoints = section.frames.Count,
                FinalPoints = section.frames.Count,
                SegmentCount = section.checkpoints != null ? section.checkpoints.Count : 0,
                Reason = "not-eligible"
            };

            if (section.referenceFrame != ReferenceFrame.OrbitalCheckpoint)
            {
                result.Reason = "not-orbital-checkpoint";
                return result;
            }

            if (section.checkpoints == null || section.checkpoints.Count == 0)
            {
                result.Reason = "no-orbit-segments";
                return result;
            }

            if (resolveBody == null || buildPoint == null)
            {
                result.Reason = "missing-callback";
                return result;
            }

            for (int s = 0; s < section.checkpoints.Count; s++)
            {
                int remainingPointBudget = MaxAddedPointsPerSection - result.AddedPoints;
                if (remainingPointBudget <= 0)
                {
                    result.Capped = true;
                    break;
                }

                OrbitSegment segment = section.checkpoints[s];
                if (!IsSegmentDensifiable(section, segment, out double startUT, out double endUT, out string rejectReason))
                {
                    if (rejectReason == "below-duration-threshold")
                    {
                        if (result.Reason == "not-eligible")
                            result.Reason = rejectReason;
                    }
                    else
                    {
                        result.Reason = rejectReason;
                    }
                    continue;
                }

                if (!resolveBody(segment.bodyName, out double bodyRadius, out double gravParameter)
                    || bodyRadius <= 0.0
                    || gravParameter <= 0.0)
                {
                    result.Reason = "missing-body";
                    continue;
                }

                int remainingEligibleSegments = CountRemainingDensifiableSegments(section, s, resolveBody);
                int segmentPointBudget = AllocateSegmentPointBudget(remainingPointBudget, remainingEligibleSegments);
                if (segmentPointBudget <= 0)
                {
                    result.Capped = true;
                    continue;
                }

                List<double> sampleUTs = BuildTrueAnomalySampleUTs(
                    segment,
                    startUT,
                    endUT,
                    gravParameter,
                    segmentPointBudget,
                    out double anomalySpanDegrees,
                    out bool capped);
                result.AnomalySpanDegrees += anomalySpanDegrees;
                result.Capped = result.Capped || capped;

                for (int p = 0; p < sampleUTs.Count; p++)
                {
                    if (result.AddedPoints >= MaxAddedPointsPerSection)
                    {
                        result.Capped = true;
                        break;
                    }

                    double sampleUT = sampleUTs[p];
                    if (HasPointAtUT(section.frames, sampleUT))
                        continue;

                    if (!buildPoint(segment, sampleUT, bodyRadius, gravParameter, out TrajectoryPoint point))
                    {
                        result.Reason = "sample-build-failed";
                        continue;
                    }

                    point.ut = sampleUT;
                    if (string.IsNullOrEmpty(point.bodyName))
                        point.bodyName = segment.bodyName;
                    // OrbitalCheckpoint section frames are the persistence marker for derived samples.
                    section.frames.Add(point);
                    UpdateAltitudeRange(ref section, point.altitude);
                    result.AddedPoints++;
                }
            }

            if (result.AddedPoints > 0)
            {
                section.frames.SortCounted((a, b) => a.ut.CompareTo(b.ut));
                double duration = section.endUT - section.startUT;
                if (duration > 0.0)
                    section.sampleRateHz = (float)(section.frames.Count / duration);
                result.Reason = "densified";
            }

            result.FinalPoints = section.frames.Count;
            return result;
        }

        private static bool IsSegmentDensifiable(
            TrackSection section,
            OrbitSegment segment,
            out double startUT,
            out double endUT,
            out string rejectReason)
        {
            startUT = Math.Max(section.startUT, segment.startUT);
            endUT = Math.Min(section.endUT, segment.endUT);
            if (endUT - startUT < MinDensifyDurationSeconds)
            {
                rejectReason = "below-duration-threshold";
                return false;
            }

            if (segment.eccentricity < 0.0 || segment.eccentricity >= 1.0 || segment.semiMajorAxis <= 0.0)
            {
                rejectReason = "unsupported-orbit";
                return false;
            }

            rejectReason = null;
            return true;
        }

        private static int CountRemainingDensifiableSegments(
            TrackSection section,
            int startIndex,
            TryResolveOrbitalCheckpointBody resolveBody)
        {
            int count = 0;
            if (section.checkpoints == null)
                return 0;

            for (int i = startIndex; i < section.checkpoints.Count; i++)
            {
                OrbitSegment segment = section.checkpoints[i];
                if (!IsSegmentDensifiable(section, segment, out _, out _, out _))
                    continue;

                if (resolveBody != null
                    && (!resolveBody(segment.bodyName, out double bodyRadius, out double gravParameter)
                        || bodyRadius <= 0.0
                        || gravParameter <= 0.0))
                    continue;

                count++;
            }

            return count;
        }

        private static int AllocateSegmentPointBudget(int remainingPointBudget, int remainingEligibleSegments)
        {
            if (remainingPointBudget <= 0 || remainingEligibleSegments <= 0)
                return 0;

            if (remainingEligibleSegments == 1)
                return remainingPointBudget;

            int averageBudget = remainingPointBudget / remainingEligibleSegments;
            if (averageBudget > 1)
                return averageBudget;

            // Keep enough budget for the final eligible segment to include both boundary samples.
            return remainingPointBudget > remainingEligibleSegments ? 1 : 0;
        }

        private static List<double> BuildTrueAnomalySampleUTs(
            OrbitSegment segment,
            double startUT,
            double endUT,
            double gravParameter,
            int maxSamples,
            out double anomalySpanDegrees,
            out bool capped)
        {
            capped = false;
            anomalySpanDegrees = 0.0;
            var samples = new List<double>();
            if (endUT <= startUT || segment.semiMajorAxis <= 0.0 || gravParameter <= 0.0 || maxSamples <= 0)
                return samples;

            double meanMotion = Math.Sqrt(gravParameter / (segment.semiMajorAxis * segment.semiMajorAxis * segment.semiMajorAxis));
            if (double.IsNaN(meanMotion) || double.IsInfinity(meanMotion) || meanMotion <= 0.0)
                return samples;

            double epochMeanAnomaly = NormalizeRadians(segment.meanAnomalyAtEpoch);
            double startMeanRaw = epochMeanAnomaly + meanMotion * (startUT - segment.epoch);
            double endMeanRaw = epochMeanAnomaly + meanMotion * (endUT - segment.epoch);
            double startNu = TrueAnomalyUnwrapped(startMeanRaw, segment.eccentricity);
            double endNu = TrueAnomalyUnwrapped(endMeanRaw, segment.eccentricity);
            if (endNu <= startNu)
                return samples;

            double step = TrueAnomalyStepDegrees * Math.PI / 180.0;
            anomalySpanDegrees = (endNu - startNu) * 180.0 / Math.PI;
            int firstStep = (int)Math.Floor(startNu / step) + 1;
            int lastStep = (int)Math.Floor(endNu / step);
            while (firstStep <= lastStep)
            {
                double targetNu = firstStep * step;
                double sampleUT = UTAtTrueAnomaly(segment, targetNu, meanMotion, epochMeanAnomaly);
                if (sampleUT > startUT + DuplicateUtTolerance)
                    break;
                firstStep++;
            }

            while (lastStep >= firstStep)
            {
                double targetNu = lastStep * step;
                double sampleUT = UTAtTrueAnomaly(segment, targetNu, meanMotion, epochMeanAnomaly);
                if (sampleUT < endUT - DuplicateUtTolerance)
                    break;
                lastStep--;
            }

            int candidateCount = Math.Max(0, lastStep - firstStep + 1);
            int interiorLimit = Math.Max(0, maxSamples - 2);
            int interiorSampleCount = candidateCount;
            if (candidateCount > interiorLimit)
            {
                capped = true;
                interiorSampleCount = interiorLimit;
            }

            samples.Add(startUT);
            if (maxSamples == 1)
                return samples;

            if (interiorSampleCount > 0)
            {
                if (candidateCount <= interiorSampleCount)
                {
                    for (int k = firstStep; k <= lastStep; k++)
                    {
                        double targetNu = k * step;
                        samples.Add(UTAtTrueAnomaly(segment, targetNu, meanMotion, epochMeanAnomaly));
                    }
                }
                else
                {
                    for (int n = 0; n < interiorSampleCount; n++)
                    {
                        int sourceOffset = interiorSampleCount == 1
                            ? candidateCount / 2
                            : (int)Math.Round(n * (candidateCount - 1) / (double)(interiorSampleCount - 1));
                        int sourceStep = firstStep + sourceOffset;
                        double targetNu = sourceStep * step;
                        samples.Add(UTAtTrueAnomaly(segment, targetNu, meanMotion, epochMeanAnomaly));
                    }
                }
            }
            samples.Add(endUT);

            return samples;
        }

        private static double TrueAnomalyUnwrapped(double meanAnomalyRaw, double eccentricity)
        {
            double orbitIndex = Math.Floor(meanAnomalyRaw / TwoPi);
            double meanAnomaly = NormalizeRadians(meanAnomalyRaw);
            double eccentricAnomaly = SolveKepler(meanAnomaly, eccentricity);
            double trueAnomaly = TrueAnomalyFromEccentricAnomaly(eccentricAnomaly, eccentricity);
            return orbitIndex * TwoPi + trueAnomaly;
        }

        private static double UTAtTrueAnomaly(
            OrbitSegment segment,
            double trueAnomalyUnwrapped,
            double meanMotion,
            double epochMeanAnomaly)
        {
            double orbitIndex = Math.Floor(trueAnomalyUnwrapped / TwoPi);
            double trueAnomaly = NormalizeRadians(trueAnomalyUnwrapped);
            double eccentricAnomaly = EccentricAnomalyFromTrueAnomaly(trueAnomaly, segment.eccentricity);
            double meanAnomaly = NormalizeRadians(eccentricAnomaly - segment.eccentricity * Math.Sin(eccentricAnomaly));
            double rawMeanAnomaly = orbitIndex * TwoPi + meanAnomaly;
            return segment.epoch + (rawMeanAnomaly - epochMeanAnomaly) / meanMotion;
        }

        private static double EccentricAnomalyFromTrueAnomaly(double trueAnomaly, double eccentricity)
        {
            double sinHalf = Math.Sin(trueAnomaly * 0.5);
            double cosHalf = Math.Cos(trueAnomaly * 0.5);
            double eccentricAnomaly = 2.0 * Math.Atan2(
                Math.Sqrt(1.0 - eccentricity) * sinHalf,
                Math.Sqrt(1.0 + eccentricity) * cosHalf);
            return NormalizeRadians(eccentricAnomaly);
        }

        private static double TrueAnomalyFromEccentricAnomaly(double eccentricAnomaly, double eccentricity)
        {
            double sinHalfNu = Math.Sqrt(1.0 + eccentricity) * Math.Sin(eccentricAnomaly * 0.5);
            double cosHalfNu = Math.Sqrt(1.0 - eccentricity) * Math.Cos(eccentricAnomaly * 0.5);
            return NormalizeRadians(2.0 * Math.Atan2(sinHalfNu, cosHalfNu));
        }

        private static double SolveKepler(double meanAnomaly, double eccentricity)
        {
            double eccentricAnomaly = meanAnomaly;
            for (int i = 0; i < 12; i++)
            {
                double denominator = 1.0 - eccentricity * Math.Cos(eccentricAnomaly);
                if (Math.Abs(denominator) < 1e-12)
                    break;
                double delta = (eccentricAnomaly - eccentricity * Math.Sin(eccentricAnomaly) - meanAnomaly) / denominator;
                eccentricAnomaly -= delta;
                if (Math.Abs(delta) < 1e-12)
                    break;
            }
            return eccentricAnomaly;
        }

        private static double NormalizeRadians(double value)
        {
            value %= TwoPi;
            if (value < 0.0)
                value += TwoPi;
            return value;
        }

        private static bool HasPointAtUT(List<TrajectoryPoint> frames, double ut)
        {
            for (int i = 0; i < frames.Count; i++)
            {
                if (Math.Abs(frames[i].ut - ut) <= DuplicateUtTolerance)
                    return true;
            }
            return false;
        }

        private static void UpdateAltitudeRange(ref TrackSection section, double altitude)
        {
            if (double.IsNaN(altitude) || double.IsInfinity(altitude))
                return;

            float alt = (float)altitude;
            section.minAltitude = float.IsNaN(section.minAltitude) ? alt : Math.Min(section.minAltitude, alt);
            section.maxAltitude = float.IsNaN(section.maxAltitude) ? alt : Math.Max(section.maxAltitude, alt);
        }

        private static void LogDecision(
            Recording rec,
            int sectionIndex,
            TrackSection section,
            OrbitalCheckpointDensifyResult result)
        {
            ParsekLog.Info("Recorder",
                string.Format(ic,
                    "OrbitalCheckpoint densified: rec={0} section[{1}] UT={2:F1}-{3:F1} addedPoints={4} density={5} segments={6} existingPoints={7} finalPoints={8} anomalySpanDeg={9:F1} reason={10} capped={11}",
                    rec?.RecordingId ?? "(null)",
                    sectionIndex,
                    section.startUT,
                    section.endUT,
                    result.AddedPoints,
                    PolicyDescription,
                    result.SegmentCount,
                    result.ExistingPoints,
                    result.FinalPoints,
                    result.AnomalySpanDegrees,
                    result.Reason ?? "(none)",
                    result.Capped));
        }

        private static bool TryResolveKspBodyConstants(
            string bodyName,
            out double bodyRadius,
            out double gravParameter)
        {
            bodyRadius = 0.0;
            gravParameter = 0.0;
            CelestialBody body = FindBody(bodyName);
            if (body == null)
                return false;

            bodyRadius = body.Radius;
            gravParameter = body.gravParameter;
            return bodyRadius > 0.0 && gravParameter > 0.0;
        }

        /// <summary>
        /// The body-fixed latitude / longitude / altitude of <paramref name="segment"/>'s conic at
        /// <paramref name="ut"/>, lowered with the body's rotation of THAT instant (CLAUDE.md
        /// "Orbit frames"): the conic is propagated in the segment's stored element frame
        /// (<c>TwoBodyOrbit.TryCreateFromSegmentStoredFrame</c>, z = the body's polar axis) and its
        /// longitude becomes <c>inertial longitude - rotationAngle(ut)</c>
        /// (<see cref="TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed"/>), so a frame
        /// raised back through the rotation of its own UT lies on its conic. Not every reader
        /// raises it that way: the flight checkpoint positioner raises the two frames around the
        /// playback UT with the body's CURRENT rotation (<c>GetWorldSurfacePosition</c>) and lerps
        /// between them, and a loop copy raises with the current rotation too, so a drawn point is
        /// off its conic by up to one sample step of body rotation (open in the todo). A live
        /// <c>Orbit.getPositionAtUT</c> + <c>CelestialBody.GetLongitude</c> reads the body's
        /// current rotation at the LOWERING (the moment the recorder stopped), which turned every
        /// densified frame about the spin axis by the whole rotation between its UT and the stop
        /// (todo COAST-CHECKPOINT-FRAME-ROTATION-RECORDER). Latitude and altitude do not depend on
        /// the rotation. Altitude below sea level is clamped to 0. Pure: no Unity or KSP call.
        /// </summary>
        internal static bool TryLowerCheckpointSampleToBodyFixed(
            OrbitSegment segment,
            double ut,
            in TrajectoryMath.BoundaryFrame.BodyRotation body,
            out double latitude,
            out double longitude,
            out double altitude)
        {
            latitude = longitude = altitude = double.NaN;
            if (!TrajectoryMath.BoundaryFrame.IsUsable(body))
                return false;
            if (!BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                    segment, body.GravParameter, out BallisticExtrapolator.TwoBodyOrbit orbit))
                return false;

            Vector3d relativePosition = orbit.GetPositionAtUT(ut);
            if (!TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(
                    relativePosition, body, ut, out latitude, out longitude, out altitude))
                return false;
            if (altitude < 0.0)
                altitude = 0.0;
            return true;
        }

        private static bool TryBuildKspOrbitalCheckpointPoint(
            OrbitSegment segment,
            double ut,
            double bodyRadius,
            double gravParameter,
            out TrajectoryPoint point)
        {
            point = default(TrajectoryPoint);
            CelestialBody body = FindBody(segment.bodyName);
            if (body == null)
                return false;

            try
            {
                TrajectoryMath.BoundaryFrame.BodyRotation rotation = ReadBodyRotationCore(body);
                if (!TryLowerCheckpointSampleToBodyFixed(
                        segment, ut, rotation, out double latitude, out double longitude, out double altitude))
                {
                    // Every sample of a section on that body fails the same way, so one line per
                    // body per interval, not one per sample (the suffix counts the ones held back).
                    ParsekLog.WarnRateLimited("Recorder",
                        "checkpoint-densify-lowering-failed|" + (segment.bodyName ?? "(null)"),
                        string.Format(ic,
                            "OrbitalCheckpoint densify sample failed: body={0} UT={1:F1} err=stored-frame-lowering-failed rotates={2} rotationPeriod={3:R}",
                            segment.bodyName ?? "(null)",
                            ut,
                            rotation.Rotates,
                            rotation.RotationPeriod));
                    return false;
                }

                Vector3 velocity = CheckpointSampleVelocity(segment, ut, body);
                point = new TrajectoryPoint
                {
                    ut = ut,
                    latitude = latitude,
                    longitude = longitude,
                    altitude = altitude,
                    rotation = Quaternion.identity,
                    velocity = velocity,
                    bodyName = body.name,
                    // Densified checkpoints are derived at capture finalization, so economy
                    // fields reflect the build-time snapshot rather than a historical per-UT sample.
                    funds = Funding.Instance != null ? Funding.Instance.Funds : 0.0,
                    science = ResearchAndDevelopment.Instance != null ? ResearchAndDevelopment.Instance.Science : 0f,
                    reputation = Reputation.Instance != null ? Reputation.CurrentRep : 0f,
                    // Phase 7: orbital checkpoints are exo-atmospheric - never SurfaceMobile.
                    recordedGroundClearance = double.NaN
                };
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Recorder",
                    string.Format(ic,
                        "OrbitalCheckpoint densify sample failed: body={0} UT={1:F1} err={2}",
                        segment.bodyName ?? "(null)",
                        ut,
                        ex.Message));
                return false;
            }
        }

        // The same read as AnchorPropagator.ReadBodyRotationCore (and the Missions copy in
        // FlightGlobalsBodyInfo.StationGeometry). Calling AnchorPropagator from here would add a
        // new backward Recording -> Rendering pair (model -> features), which the pinned layer
        // ratchet (scripts/arch/layer_pins.toml) refuses, and the shared home below both,
        // Trajectory, is a headless module where a CelestialBody read is a pinned leak.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static TrajectoryMath.BoundaryFrame.BodyRotation ReadBodyRotationCore(CelestialBody body)
        {
            return new TrajectoryMath.BoundaryFrame.BodyRotation
            {
                BodyName = body.bodyName,
                Radius = body.Radius,
                GravParameter = body.gravParameter,
                RotationPeriod = body.rotationPeriod,
                InitialRotationDeg = body.initialRotation,
                Rotates = body.rotates,
                FixedRotationAngleDeg = body.rotationAngle,
            };
        }

        /// <summary>
        /// A densified sample's velocity: the segment's orbital velocity at the UT as a world
        /// (Y-up) vector, the frame of every other packed sample
        /// (<c>v.obt_velocity == orbit.vel.xzy</c>) and the one every reader of
        /// <c>TrajectoryPoint.velocity</c> takes it in (<see cref="OrbitReseed"/>). Stock's
        /// <c>Orbit.getOrbitalVelocityAtUT</c> returns the Zup frame. The recordings written
        /// before 1.0.6 carry the Zup vector; nothing marks them.
        /// </summary>
        internal static Vector3 CheckpointSampleVelocity(OrbitSegment segment, double ut, CelestialBody body)
        {
            var orbit = new Orbit(
                segment.inclination,
                segment.eccentricity,
                segment.semiMajorAxis,
                segment.longitudeOfAscendingNode,
                segment.argumentOfPeriapsis,
                segment.meanAnomalyAtEpoch,
                segment.epoch,
                body);
            return TrajectoryMath.SwizzleZupBodyRelativeToWorld(orbit.getOrbitalVelocityAtUT(ut));
        }

        private static CelestialBody FindBody(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (body != null)
                return body;
            return FlightGlobals.Bodies != null
                ? FlightGlobals.Bodies.Find(b => b != null && b.name == bodyName)
                : null;
        }
    }
}
