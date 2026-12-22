using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live proof of the OrbitalCheckpoint placement rule (todo COAST-CHECKPOINT-SINGLE-FRAME-HOLD):
    /// a checkpoint section that holds frames is drawn from its recorded orbit segment whenever a
    /// segment covers the playback UT, and from its frames only in a segment gap. Each cell builds
    /// one synthetic recording around the active vessel's body (one OrbitalCheckpoint section over
    /// an elliptic conic), drives the real flight positioner's draw
    /// (<see cref="IGhostPositioner.InterpolateAndPosition"/>) and world-position read
    /// (<see cref="ParsekFlightGhostPositioner.TryResolvePlaybackWorldPosition"/>), and compares
    /// both with an independent stock <see cref="Orbit"/> built from the segment's elements. The
    /// frames of every cell are placed where the wrong surface would put the ghost far from the
    /// right one, so a regression cannot pass by accident. No flown lane reached a framed section
    /// (every logged placement read frames=none), so these cells are the deterministic proof;
    /// lane CKP-1 runs them.
    /// </summary>
    public class CheckpointPlacementInGameTests
    {
        private const string Category = "CheckpointPlacement";
        private const string Tag = "CheckpointPlacement";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // The section and its conic: one 1200 s stretch, starting a little after the live UT.
        private const double SectionLeadSeconds = 100.0;
        private const double SectionSeconds = 1200.0;
        private const double Eccentricity = 0.05;
        // The D2 shape: frames turned off the conic by this much longitude (frames wrong, conic right).
        private const double FrameTurnDegrees = 30.0;
        // A loop's replay offset (live UT minus the drawn UT) for the loop turn cells.
        private const double LoopReplayOffsetSeconds = 1800.0;
        // The wrong surface must sit at least this share of the semi-major axis away from the
        // right one, so the comparison discriminates (about 86 km on the Kerbin conic).
        private const double MinDiscriminationFractionOfSma = 0.1;
        // Recording indices outside any committed list: the orbit cache keys the cells use can
        // never alias a live ghost's.
        private const int IndexOffsetPastCommitted = 10000;

        private static int runCounter;

        private enum FramesShape
        {
            SingleAtEnd,
            CoverTurned,
            EarlyThree,
            AroundGapTurned,
            CoverCorrect,
        }

        private sealed class CaseSpec
        {
            public string Name;
            public FramesShape Frames;
            public bool SplitSegmentWithGap;
            public double PlaybackOffsetSeconds;
            // null: not in a loop. Otherwise the loop's surface-coupled bodies include the body
            // (true) or not (false, an orbit-only loop).
            public bool? LoopSurfaceCoupled;
            public string ExpectedSurface;
            public string ExpectedReason;
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A checkpoint section holding only its closing frame is drawn from its conic mid-section, not held at that frame (frames=single)")]
        public void SingleClosingFrame_DrawnFromConic()
        {
            Run(new CaseSpec
            {
                Name = "single",
                Frames = FramesShape.SingleAtEnd,
                PlaybackOffsetSeconds = SectionSeconds * 0.5,
                ExpectedSurface = "Orbit",
                ExpectedReason = "segment-covers frames=single",
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A checkpoint section whose frames bracket the UT but sit 30 deg of longitude off the conic is drawn from the conic (frames=cover, the D2 shape)")]
        public void CoveringTurnedFrames_DrawnFromConic()
        {
            Run(new CaseSpec
            {
                Name = "cover",
                Frames = FramesShape.CoverTurned,
                PlaybackOffsetSeconds = 450.0,
                ExpectedSurface = "Orbit",
                ExpectedReason = "segment-covers frames=cover",
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "A checkpoint section played past its last frame but inside its segment is drawn from the conic, not held at the last frame (frames=after-last)")]
        public void AfterLastFrame_DrawnFromConic()
        {
            Run(new CaseSpec
            {
                Name = "after-last",
                Frames = FramesShape.EarlyThree,
                PlaybackOffsetSeconds = 900.0,
                ExpectedSurface = "Orbit",
                ExpectedReason = "segment-covers frames=after-last",
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "In a gap between a checkpoint section's orbit segments the ghost is drawn from the section's frames (no-covering-segment)")]
        public void SegmentGap_DrawnFromFrames()
        {
            Run(new CaseSpec
            {
                Name = "gap",
                Frames = FramesShape.AroundGapTurned,
                SplitSegmentWithGap = true,
                PlaybackOffsetSeconds = 600.0,
                ExpectedSurface = "Frames",
                ExpectedReason = "no-covering-segment frames=cover",
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "In a loop over a surface-coupled body the checkpoint conic is turned with the planet by the replay offset, in the draw and the read alike")]
        public void LoopSurfaceCoupled_ConicTurnedWithPlanet()
        {
            Run(new CaseSpec
            {
                Name = "loop-surface",
                Frames = FramesShape.CoverCorrect,
                PlaybackOffsetSeconds = 450.0,
                LoopSurfaceCoupled = true,
                ExpectedSurface = "Orbit",
                ExpectedReason = "segment-covers frames=cover",
            });
        }

        [InGameTest(Category = Category, Scene = GameScenes.FLIGHT,
            Description = "In a loop over an orbit-only body the checkpoint conic is not turned (its turn-back cancels the replay offset)")]
        public void LoopOrbitOnly_ConicNotTurned()
        {
            Run(new CaseSpec
            {
                Name = "loop-orbit-only",
                Frames = FramesShape.CoverCorrect,
                PlaybackOffsetSeconds = 450.0,
                LoopSurfaceCoupled = false,
                ExpectedSurface = "Orbit",
                ExpectedReason = "segment-covers frames=cover",
            });
        }

        private static void Run(CaseSpec spec)
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Positioner == null || flight.Lane.orbitCache == null)
            {
                InGameAssert.Skip("needs a ParsekFlight instance with its ghost positioner (FLIGHT scene)");
                return;
            }
            Vessel active = FlightGlobals.ActiveVessel;
            CelestialBody body = active != null ? active.mainBody : FlightGlobals.GetHomeBody();
            if (body == null)
            {
                InGameAssert.Skip("needs a main body for the synthetic conic");
                return;
            }
            if (spec.LoopSurfaceCoupled.HasValue
                && !(Math.Abs(body.rotationPeriod) > 1.0))
            {
                InGameAssert.Skip("the loop turn cells need a rotating body (rotationPeriod="
                    + body.rotationPeriod.ToString("R", IC) + ")");
                return;
            }

            double liveUT = Planetarium.GetUniversalTime();
            double startUT = Math.Floor(liveUT) + SectionLeadSeconds;
            double endUT = startUT + SectionSeconds;
            double playbackUT = startUT + spec.PlaybackOffsetSeconds;
            int serial = ++runCounter;
            string recId = "ckp-" + spec.Name + "-" + serial.ToString(IC);
            // [ERS-exempt] (folder allowlisted): the index only has to lie past the raw committed list.
            int index = RecordingStore.CommittedRecordings.Count + IndexOffsetPastCommitted + serial;

            OrbitSegment conic = BuildConic(body, startUT, endUT);
            // The independent reference: the stock conic from the segment's own elements.
            var reference = new Orbit(
                conic.inclination, conic.eccentricity, conic.semiMajorAxis,
                conic.longitudeOfAscendingNode, conic.argumentOfPeriapsis,
                conic.meanAnomalyAtEpoch, conic.epoch, body);

            List<OrbitSegment> checkpoints = BuildCheckpoints(conic, spec.SplitSegmentWithGap);
            List<TrajectoryPoint> frames = BuildFrames(spec.Frames, reference, body, startUT);
            Recording rec = BuildRecording(recId, body, startUT, endUT, frames, checkpoints);

            Vector3d conicPos = reference.getPositionAtUT(playbackUT);
            InGameAssert.IsTrue(IsFinite(conicPos) && body.GetAltitude(conicPos) > 0.0,
                "the reference conic must lie above the surface at the playback UT (alt="
                + body.GetAltitude(conicPos).ToString("F0", IC) + ")");

            ComputeExpectation(spec, body, reference, frames, playbackUT, conicPos,
                out Vector3d expected, out Vector3d wrongSurface, out string wrongLabel);

            var ghost = new GameObject("Parsek CheckpointPlacement test ghost " + recId);
            var state = new GhostPlaybackState { ghost = ghost, recordingId = recId };
            if (spec.LoopSurfaceCoupled.HasValue)
            {
                var coupled = new HashSet<string>(StringComparer.Ordinal);
                if (spec.LoopSurfaceCoupled.Value)
                {
                    coupled.Add(body.bodyName);
                    coupled.Add(body.name);
                }
                state.loopTurnBackBodies = new LoopTurnBackBodies(coupled, null, null);
                state.loopTurnBackLiveUT = playbackUT + LoopReplayOffsetSeconds;
            }

            var captured = new List<string>();
            Action<string> priorObserver = ParsekLog.TestObserverForTesting;
            bool? priorVerbose = ParsekLog.VerboseOverrideForTesting;
            string marker = "rec=" + recId + " ";
            Vector3d drawn;
            bool readOk;
            Vector3d read;
            try
            {
                ParsekLog.VerboseOverrideForTesting = true;
                ParsekLog.TestObserverForTesting = line =>
                {
                    if (line != null && line.Contains(marker))
                        captured.Add(line);
                    priorObserver?.Invoke(line);
                };

                ((IGhostPositioner)flight.Positioner).InterpolateAndPosition(index, rec, state, playbackUT, true);
                drawn = ghost.transform.position;
                readOk = flight.Positioner.TryResolvePlaybackWorldPosition(
                    index, rec, spec.LoopSurfaceCoupled.HasValue ? state : null, playbackUT, out read);
            }
            finally
            {
                ParsekLog.TestObserverForTesting = priorObserver;
                ParsekLog.VerboseOverrideForTesting = priorVerbose;
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                for (int k = 0; k < checkpoints.Count; k++)
                    flight.Lane.orbitCache.Remove(ParsekFlightGhostPositioner.BuildCheckpointOrbitCacheKey(index, 0, k));
                UnityEngine.Object.Destroy(ghost);
            }

            double tolerance = InGameFixtureMath.SceneFloatGridToleranceMeters(MaxAbsAxis(expected));
            double drawErr = (drawn - expected).magnitude;
            double readErr = readOk ? (read - expected).magnitude : double.NaN;
            double wrongDistance = (wrongSurface - expected).magnitude;
            double minDiscrimination = MinDiscriminationFractionOfSma * conic.semiMajorAxis;
            string placementLine = captured.Find(l => l.Contains("OrbitalCheckpoint placement: "));
            string expectedTokens = "surface=" + spec.ExpectedSurface
                + " decided=" + spec.ExpectedSurface
                + " reason=" + spec.ExpectedReason + " ";
            bool lineOk = placementLine != null && placementLine.Contains(expectedTokens);
            bool drawOk = drawErr <= tolerance;
            bool readMatches = readOk && readErr <= tolerance;
            bool discriminates = wrongDistance > minDiscrimination
                && InGameFixtureMath.ToleranceResolvesSignal(tolerance, wrongDistance);
            bool pass = lineOk && drawOk && readMatches && discriminates;

            ParsekLog.Info(Tag, string.Format(IC,
                "case={0} rec={1} body={2} playbackUT={3:F1} frames={4} checkpoints={5} expectedSurface={6} " +
                "drawErrM={7:F4} readErrM={8} tolM={9:F4} {10}M={11:F0} minM={12:F0} line={13} verdict={14}",
                spec.Name, recId, body.name, playbackUT, frames.Count, checkpoints.Count, spec.ExpectedSurface,
                drawErr, readOk ? readErr.ToString("F4", IC) : "unresolved", tolerance,
                wrongLabel, wrongDistance, minDiscrimination,
                placementLine != null ? (lineOk ? "ok" : "mismatch") : "missing",
                pass ? "ok" : "bad"));

            InGameAssert.IsNotNull(placementLine,
                "the draw must log an OrbitalCheckpoint placement line for " + recId);
            InGameAssert.IsTrue(lineOk,
                "placement line must carry '" + expectedTokens.Trim() + "': " + placementLine);
            InGameAssert.IsTrue(drawOk, string.Format(IC,
                "the drawn ghost must sit at the expected place: drawErr={0:F4} m > tol={1:F4} m", drawErr, tolerance));
            InGameAssert.IsTrue(readOk, "the world-position read must resolve the section");
            InGameAssert.IsTrue(readMatches, string.Format(IC,
                "the world-position read must agree with the draw: readErr={0:F4} m > tol={1:F4} m", readErr, tolerance));
            InGameAssert.IsTrue(discriminates, string.Format(IC,
                "the {0} must lie far from the expected place for the cell to discriminate: {1:F0} m <= {2:F0} m",
                wrongLabel, wrongDistance, minDiscrimination));
        }

        private static void ComputeExpectation(
            CaseSpec spec, CelestialBody body, Orbit reference, List<TrajectoryPoint> frames,
            double playbackUT, Vector3d conicPos,
            out Vector3d expected, out Vector3d wrongSurface, out string wrongLabel)
        {
            switch (spec.Name)
            {
                case "single":
                    expected = conicPos;
                    wrongSurface = SurfacePosition(body, frames[0]);
                    wrongLabel = "heldFrame";
                    return;
                case "cover":
                {
                    expected = conicPos;
                    int i = BracketIndex(frames, playbackUT);
                    double t = (playbackUT - frames[i].ut) / (frames[i + 1].ut - frames[i].ut);
                    wrongSurface = Vector3d.Lerp(
                        SurfacePosition(body, frames[i]), SurfacePosition(body, frames[i + 1]), t);
                    wrongLabel = "turnedFrames";
                    return;
                }
                case "after-last":
                    expected = conicPos;
                    wrongSurface = SurfacePosition(body, frames[frames.Count - 1]);
                    wrongLabel = "lastFrame";
                    return;
                case "gap":
                {
                    int i = frames.FindIndex(f => f.ut == playbackUT);
                    InGameAssert.IsTrue(i >= 0, "the gap cell needs a frame at the playback UT");
                    expected = SurfacePosition(body, frames[i]);
                    wrongSurface = conicPos;
                    wrongLabel = "conicOutsideItsSegments";
                    return;
                }
                case "loop-surface":
                    expected = TurnWithPlanet(body, conicPos, LoopReplayOffsetSeconds);
                    wrongSurface = conicPos;
                    wrongLabel = "unturnedConic";
                    return;
                case "loop-orbit-only":
                    expected = conicPos;
                    wrongSurface = TurnWithPlanet(body, conicPos, LoopReplayOffsetSeconds);
                    wrongLabel = "turnedConic";
                    return;
                default:
                    throw new InvalidOperationException("unknown case " + spec.Name);
            }
        }

        /// <summary>
        /// The conic point carried eastward with the planet's spin for <paramref name="seconds"/>:
        /// the same latitude and altitude, the longitude plus the angle the body turns in that time.
        /// </summary>
        private static Vector3d TurnWithPlanet(CelestialBody body, Vector3d worldPos, double seconds)
        {
            double lat = body.GetLatitude(worldPos);
            double lon = body.GetLongitude(worldPos);
            double alt = body.GetAltitude(worldPos);
            double turnDeg = seconds * 360.0 / body.rotationPeriod;
            return body.GetWorldSurfacePosition(lat, lon + turnDeg, alt);
        }

        private static OrbitSegment BuildConic(CelestialBody body, double startUT, double endUT)
        {
            // Periapsis well above the atmosphere (and any terrain), apoapsis well inside the SOI.
            double atmosphere = body.atmosphere ? body.atmosphereDepth : 0.0;
            double margin = Math.Max(20000.0, 0.25 * body.Radius);
            double sma = (body.Radius + atmosphere + margin) / (1.0 - Eccentricity);
            return new OrbitSegment
            {
                startUT = startUT,
                endUT = endUT,
                inclination = 30.0,
                eccentricity = Eccentricity,
                semiMajorAxis = sma,
                longitudeOfAscendingNode = 40.0,
                argumentOfPeriapsis = 20.0,
                meanAnomalyAtEpoch = 0.5,
                epoch = startUT,
                bodyName = body.name,
            };
        }

        private static List<OrbitSegment> BuildCheckpoints(OrbitSegment conic, bool splitWithGap)
        {
            if (!splitWithGap)
                return new List<OrbitSegment> { conic };
            // The same conic in two segments with a 200 s hole around the middle of the section.
            OrbitSegment first = conic;
            first.endUT = conic.startUT + 500.0;
            OrbitSegment second = conic;
            second.startUT = conic.startUT + 700.0;
            return new List<OrbitSegment> { first, second };
        }

        private static List<TrajectoryPoint> BuildFrames(
            FramesShape shape, Orbit reference, CelestialBody body, double startUT)
        {
            var frames = new List<TrajectoryPoint>();
            switch (shape)
            {
                case FramesShape.SingleAtEnd:
                    frames.Add(FrameAt(reference, body, startUT + SectionSeconds, 0.0));
                    break;
                case FramesShape.CoverTurned:
                    for (int i = 0; i <= 4; i++)
                        frames.Add(FrameAt(reference, body, startUT + 300.0 * i, FrameTurnDegrees));
                    break;
                case FramesShape.EarlyThree:
                    for (int i = 0; i <= 2; i++)
                        frames.Add(FrameAt(reference, body, startUT + 100.0 * i, 0.0));
                    break;
                case FramesShape.AroundGapTurned:
                    for (int i = 0; i <= 2; i++)
                        frames.Add(FrameAt(reference, body, startUT + 550.0 + 50.0 * i, FrameTurnDegrees));
                    break;
                case FramesShape.CoverCorrect:
                    for (int i = 0; i <= 4; i++)
                        frames.Add(FrameAt(reference, body, startUT + 300.0 * i, 0.0));
                    break;
            }
            return frames;
        }

        private static TrajectoryPoint FrameAt(Orbit reference, CelestialBody body, double ut, double lonTurnDeg)
        {
            Vector3d pos = reference.getPositionAtUT(ut);
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = body.GetLatitude(pos),
                longitude = body.GetLongitude(pos) + lonTurnDeg,
                altitude = body.GetAltitude(pos),
                rotation = Quaternion.identity,
                velocity = Vector3.zero,
                bodyName = body.name,
                recordedGroundClearance = double.NaN,
            };
        }

        private static Recording BuildRecording(
            string recId, CelestialBody body, double startUT, double endUT,
            List<TrajectoryPoint> frames, List<OrbitSegment> checkpoints)
        {
            float minAlt = float.MaxValue, maxAlt = float.MinValue;
            for (int i = 0; i < frames.Count; i++)
            {
                minAlt = Mathf.Min(minAlt, (float)frames[i].altitude);
                maxAlt = Mathf.Max(maxAlt, (float)frames[i].altitude);
            }
            var rec = new Recording
            {
                RecordingId = recId,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                VesselName = "CheckpointPlacement " + recId,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                TerminalStateValue = TerminalState.Orbiting,
            };
            // Points and OrbitSegments stay empty: the orbit-tail and flat-point fallbacks read
            // the recording-level lists, so with them empty only the section can answer.
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = startUT,
                endUT = endUT,
                frames = frames,
                checkpoints = checkpoints,
                minAltitude = minAlt,
                maxAltitude = maxAlt,
            });
            return rec;
        }

        private static Vector3d SurfacePosition(CelestialBody body, TrajectoryPoint p)
        {
            return body.GetWorldSurfacePosition(p.latitude, p.longitude, p.altitude);
        }

        private static int BracketIndex(List<TrajectoryPoint> frames, double ut)
        {
            for (int i = 0; i < frames.Count - 1; i++)
            {
                if (ut >= frames[i].ut && ut <= frames[i + 1].ut)
                    return i;
            }
            throw new InvalidOperationException("no frame pair brackets UT " + ut.ToString("R", IC));
        }

        private static double MaxAbsAxis(Vector3d v)
        {
            return Math.Max(Math.Abs(v.x), Math.Max(Math.Abs(v.y), Math.Abs(v.z)));
        }

        private static bool IsFinite(Vector3d v)
        {
            return !double.IsNaN(v.x) && !double.IsInfinity(v.x)
                && !double.IsNaN(v.y) && !double.IsInfinity(v.y)
                && !double.IsNaN(v.z) && !double.IsInfinity(v.z);
        }
    }
}
