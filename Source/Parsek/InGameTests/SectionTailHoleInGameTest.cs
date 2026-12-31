using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todo REWATCH-ENDS-IN-SECTION-TAIL-HOLE: the real engine with the real flight
    /// positioner plays a made-up probe that came off its ship, through two sections recorded beside
    /// the ship that end after their last sample (0.04 s with samples next, 1 s on a coast sampled every
    /// 3 s with an orbit next). The ghost is drawn in every frame and stays on the probe's straight
    /// path; one hidden frame ended a watch, and with it a Mission Rewatch.
    /// </summary>
    public class SectionTailHoleInGameTest
    {
        private const double Start = 1000.0, ShortHole = 1010.0, SecondStart = 1010.04;
        private const double LongHole = 1022.04, SecondEnd = 1023.04;
        private const double LonPerSecond = 0.001;
        private const double SplitGap = 0.52;
        private const double PathLimitMeters = 1.0;
        private const int MaxBuildFrames = 240;

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A probe's ghost stays drawn, on its path, where a section recorded beside its ship ends after its last sample (0.04 s and 1 s)")]
        public IEnumerator ProbeGhost_StaysDrawnThroughTheHoles()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            string part = PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;
            CelestialBody body = active.mainBody;
            double lat = active.latitude, lon = active.longitude, alt = active.altitude + 400.0;
            Recording probe = Probe(part, body.bodyName, lat, lon, alt);
            var trajectories = new IPlaybackTrajectory[] { probe };
            var engine = new GhostPlaybackEngine(flight.Positioner);
            GameObject ghost = null;
            int frames = 0, inHoles = 0, hidden = 0;
            double worst = 0.0, worstUT = Start;
            string firstHidden = null;
            try
            {
                for (int i = 0; i < MaxBuildFrames && !IsShown(engine); i++)
                {
                    Frame(engine, trajectories, Start + 1.0);
                    yield return null;
                }
                InGameAssert.IsTrue(IsShown(engine), "the probe's ghost was never drawn");
                ghost = engine.ghostStates[0].ghost;
                foreach (double ut in FrameTimes())
                {
                    Frame(engine, trajectories, ut);
                    frames++;
                    bool hole = (ut > ShortHole && ut < SecondStart) || (ut > LongHole && ut < SecondEnd);
                    if (hole) inHoles++;
                    if (!IsShown(engine))
                    {
                        hidden++;
                        firstHidden = firstHidden ?? ut.ToString("F3", ic);
                    }
                    else
                    {
                        Vector3d on = body.GetWorldSurfacePosition(lat, lon + LonPerSecond * (ut - Start), alt);
                        double off = ((Vector3d)engine.ghostStates[0].ghost.transform.position - on).magnitude;
                        if (off > worst) { worst = off; worstUT = ut; }
                    }
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "SectionTailHole: frames={0} inHoles={1} hidden={2} firstHiddenUT={3} worstOffPathM={4:F3} worstUT={5:F3}",
                    frames, inHoles, hidden, firstHidden ?? "none", worst, worstUT));
                InGameAssert.IsTrue(inHoles >= 10, "only " + inHoles + " frames fell into the holes");
                InGameAssert.AreEqual(0, hidden, "the ghost was hidden, first at ut=" + firstHidden);
                InGameAssert.IsLessThan(worst, PathLimitMeters, "the ghost left the probe's path");
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A probe that comes off its ship is drawn from the split on, on its path, though its next sample comes 0.52 s later")]
        public IEnumerator SplitProbeGhost_IsDrawnFromItsFirstMoment()
        {
            var ic = CultureInfo.InvariantCulture;
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            string part = PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;
            CelestialBody body = active.mainBody;
            double lat = active.latitude, lon = active.longitude, alt = active.altitude + 400.0;
            var trajectories = new IPlaybackTrajectory[] { Probe(part, body.bodyName, lat, lon, alt, fromTheSplit: true) };
            var engine = new GhostPlaybackEngine(flight.Positioner);
            GameObject ghost = null;
            int buildFrames = 0, frames = 0, hidden = 0;
            double worst = 0.0;
            try
            {
                // The clock stands at the split while the ghost is built, so its first frame is that moment.
                for (; buildFrames < MaxBuildFrames && !IsShown(engine); buildFrames++)
                {
                    Frame(engine, trajectories, Start);
                    yield return null;
                }
                bool shownAtSplit = IsShown(engine);
                for (double ut = Start; ut < Start + 2.0 * SplitGap; ut += 0.02)
                {
                    Frame(engine, trajectories, ut);
                    frames++;
                    if (!IsShown(engine))
                    {
                        hidden++;
                    }
                    else
                    {
                        ghost = engine.ghostStates[0].ghost;
                        Vector3d on = body.GetWorldSurfacePosition(lat, lon + LonPerSecond * (ut - Start), alt);
                        worst = Math.Max(worst, ((Vector3d)ghost.transform.position - on).magnitude);
                    }
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "SplitProbe: shownAtSplit={0} buildFrames={1} frames={2} hidden={3} worstOffPathM={4:F3}",
                    shownAtSplit ? "T" : "F", buildFrames, frames, hidden, worst));
                InGameAssert.IsTrue(shownAtSplit, "the probe's ghost was not drawn at the moment of the split");
                InGameAssert.AreEqual(0, hidden, "the ghost was hidden in frames after the split");
                InGameAssert.IsLessThan(worst, PathLimitMeters, "the ghost left the probe's path");
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A ship of a chain and the preview of a recording fly on along the orbit where its samples end 0.2 s before it")]
        public void ChainAndPreview_FlyOnOverAShortHoleBesideAnOrbit()
        {
            const double HoleEnd = ShortHole + 0.2;
            ParsekFlight flight = ParsekFlight.Instance;
            CelestialBody body = FlightGlobals.ActiveVessel?.mainBody;
            if (flight == null || body == null)
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
            var segment = new OrbitSegment
            {
                startUT = HoleEnd, endUT = HoleEnd + 600.0, bodyName = body.bodyName, inclination = 5.0, eccentricity = 0.01,
                semiMajorAxis = body.Radius + 100000.0, epoch = HoleEnd,
            };
            var orbit = new Orbit(segment.inclination, segment.eccentricity, segment.semiMajorAxis, 0.0, 0.0, 0.0, HoleEnd, body);
            TrajectoryPoint Sample(double ut)
            {
                Vector3d at = orbit.getPositionAtUT(ut);
                return new TrajectoryPoint
                {
                    ut = ut, latitude = body.GetLatitude(at), longitude = body.GetLongitude(at), altitude = body.GetAltitude(at),
                    bodyName = body.bodyName, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
                };
            }
            var rec = new Recording { RecordingId = "ingame-hole-beside-orbit", VesselName = "Hole beside an orbit" };
            for (double ut = Start; ut <= ShortHole; ut += 0.5) rec.Points.Add(Sample(ut));
            rec.OrbitSegments.Add(segment);
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = Start, endUT = ShortHole, frames = new List<TrajectoryPoint>(rec.Points),
            });
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic,
                startUT = HoleEnd, endUT = segment.endUT, checkpoints = new List<OrbitSegment> { segment },
            });
            var ghost = new GameObject("ParsekTest_HoleBesideOrbit");
            int cached = 0;
            double Off(double ut, bool over)
            {
                flight.Positioner.InterpolateAndPosition(ghost, rec.Points, rec.OrbitSegments, ref cached, ut, 999003 * 100, out _,
                    recordingId: rec.RecordingId, pointFrameSource: "test-flat-points", flatPointSections: rec.TrackSections,
                    coastTrajectory: rec, overShortHoles: over);
                return ((Vector3d)ghost.transform.position - orbit.getPositionAtUT(ut)).magnitude;
            }
            try
            {
                double worst = 0.0;
                int inHole = 0;
                for (double ut = ShortHole + 0.02; ut < HoleEnd; ut += 0.02, inHole++)
                    worst = Math.Max(worst, Off(ut, over: true));
                double after = Off(HoleEnd + 0.02, over: true), held = Off(HoleEnd - 0.01, over: false);
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "HoleBesideOrbit: inHole={0} worstOffOrbitM={1:F3} afterM={2:F3} heldOnSampleM={3:F1}", inHole, worst, after, held));
                InGameAssert.IsLessThan(worst, PathLimitMeters, "the ghost left the orbit in the hole");
                InGameAssert.IsLessThan(after, PathLimitMeters, "the ghost left the orbit after the hole");
                InGameAssert.IsTrue(held > 50.0, "without the rule the ghost is held on its last sample: " + held.ToString("F1", CultureInfo.InvariantCulture));
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                UnityEngine.Object.Destroy(ghost);
            }
        }

        // Close together in and around the holes, a second apart elsewhere.
        private static IEnumerable<double> FrameTimes()
        {
            for (double ut = Start + 1.0; ut < ShortHole - 0.05; ut += 1.0) yield return ut;
            for (double ut = ShortHole - 0.05; ut < SecondStart + 0.05; ut += 0.005) yield return ut;
            for (double ut = SecondStart + 0.05; ut < LongHole - 0.1; ut += 1.0) yield return ut;
            for (double ut = LongHole - 0.1; ut < SecondEnd; ut += 0.04) yield return ut;
        }

        private static bool IsShown(GhostPlaybackEngine engine)
            => engine.ghostStates.TryGetValue(0, out GhostPlaybackState s) && s?.ghost != null && s.ghost.activeInHierarchy;

        private static void Frame(GhostPlaybackEngine engine, IPlaybackTrajectory[] trajectories, double ut)
            => engine.UpdatePlayback(trajectories,
                new[]
                {
                    new TrajectoryPlaybackFlags
                    {
                        recordingId = trajectories[0].RecordingId, chainEndUT = trajectories[0].EndUT,
                        vesselPersistentId = 999002,
                    },
                },
                new FrameContext
                {
                    currentUT = ut, warpRate = 1f, warpRateIndex = 0,
                    activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                    protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 120.0,
                });

        private static Recording Probe(
            string part, string body, double lat, double lon, double alt, bool fromTheSplit = false)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("name", "ParsekTest_TailHole");
            vessel.AddValue("persistentId", "999002");
            vessel.AddValue("root", "0");
            ConfigNode node = vessel.AddNode("PART");
            node.AddValue("name", part);
            node.AddValue("persistentId", "100000");
            node.AddValue("parent", "0");
            node.AddValue("position", "0,0,0");
            node.AddValue("rotation", "0,0,0,1");
            var rec = new Recording
            {
                RecordingId = "ingame-tail-hole-probe", VesselName = "Tail hole probe", VesselPersistentId = 999002,
                ParentAnchorRecordingId = "ingame-tail-hole-ship", PlaybackEnabled = true, GhostVisualSnapshot = vessel,
                ExplicitEndUT = SecondEnd + 60.0,
            };
            // No ground clearance (NaN): the struct default 0 reads as "on the ground" and draws the ghost there.
            TrajectoryPoint At(double ut) => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon + LonPerSecond * (ut - Start), altitude = alt,
                bodyName = body, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
            };
            // Metres beside the ship: read as a latitude and a longitude they are far off the path.
            TrajectoryPoint Offset(double ut) => new TrajectoryPoint
            {
                ut = ut, latitude = 12.0 + ut - Start, longitude = -40.0, altitude = 5.0,
                bodyName = body, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
            };
            TrackSection Beside(double startUT, double endUT, params double[] uts)
            {
                var section = new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative, startUT = startUT, endUT = endUT,
                    anchorRecordingId = "ingame-tail-hole-ship",
                    frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(),
                };
                foreach (double ut in uts)
                {
                    section.frames.Add(Offset(ut));
                    section.bodyFixedFrames.Add(At(ut));
                    rec.Points.Add(Offset(ut));
                }
                return section;
            }
            if (fromTheSplit)
            {
                rec.ExplicitEndUT = SecondEnd;
                rec.TrackSections.Add(Beside(Start, Start + SplitGap, Start));
                var own = new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, startUT = Start + SplitGap, endUT = SecondEnd,
                    frames = new List<TrajectoryPoint> { At(Start + SplitGap), At(Start + 5.0), At(SecondEnd) },
                };
                rec.TrackSections.Add(own);
                rec.Points.AddRange(own.frames);
                return rec;
            }
            rec.TrackSections.Add(Beside(Start, SecondStart, Start, Start + 5.0, ShortHole - 0.5, ShortHole));
            rec.TrackSections.Add(Beside(SecondStart, SecondEnd, SecondStart, LongHole - 9.0, LongHole - 6.0, LongHole - 3.0, LongHole));
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = SecondEnd, endUT = SecondEnd + 60.0,
            });
            return rec;
        }
    }
}
