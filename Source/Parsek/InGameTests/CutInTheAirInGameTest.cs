using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todo SECOND-PIECE-STARTS-BEFORE-ITS-SECTION: the real engine with the real flight positioner plays
    /// a made-up probe that came off another ship and whose recording is cut in two where it leaves the air, 0.14 s
    /// after its last sample there. It is drawn in every frame and on its path: as the optimizer cuts it now, and as a
    /// recording saved before that holds it, whose second piece begins with the sample from before the cut.
    /// </summary>
    public class CutInTheAirInGameTest
    {
        private const double Start = 1000.0, LastSample = 1009.86, Cut = 1010.0, NextSample = 1010.08, End = 1020.0;
        private const double LonPerSecond = 0.05;
        private const double PathLimitMeters = 1.0;
        private const int MaxBuildFrames = 240;

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A probe whose recording is cut where it leaves the air is drawn in every frame, on its path, in new and in saved recordings")]
        public IEnumerator ProbeCutWhereItLeavesTheAir_FliesOnThroughTheCut()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            foreach (bool saved in new[] { false, true })
            {
                IEnumerator run = Play(flight, active, saved);
                while (run.MoveNext()) yield return run.Current;
            }
        }

        private static IEnumerator Play(ParsekFlight flight, Vessel active, bool saved)
        {
            var ic = CultureInfo.InvariantCulture;
            string part = PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;
            CelestialBody body = active.mainBody;
            double lat = active.latitude, lon = active.longitude, alt = active.altitude + 400.0;
            TrajectoryPoint At(double ut) => new TrajectoryPoint
            {
                // No ground clearance (NaN): the struct default 0 reads as "on the ground" and draws the ghost there.
                ut = ut, latitude = lat, longitude = lon + LonPerSecond * (ut - Start), altitude = alt,
                bodyName = body.bodyName, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
            };
            List<Recording> recordings = Pieces(part, At, saved);
            // Row 1 is the next piece of row 0, as the flight scene tells the engine.
            var engine = new GhostPlaybackEngine(flight.Positioner) { ResolveChainNextIndex = i => i == 0 ? 1 : -1 };
            double seam = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(recordings[1]);
            var ghosts = new HashSet<GameObject>();
            var table = new SeamCarryTable();
            int frames = 0, inHole = 0, none = 0, twice = 0;
            double worst = 0.0, worstUT = Start;
            string firstNone = null;
            bool Shown(int row) => engine.ghostStates.TryGetValue(row, out GhostPlaybackState s)
                && s?.ghost != null && s.ghost.activeInHierarchy;
            void Frame(double ut)
            {
                var flags = new TrajectoryPlaybackFlags[recordings.Count];
                for (int i = 0; i < flags.Length; i++)
                    flags[i] = new TrajectoryPlaybackFlags
                    {
                        recordingId = recordings[i].RecordingId, isMidChain = i == 0, chainEndUT = recordings[1].EndUT,
                        vesselPersistentId = recordings[i].VesselPersistentId,
                        isChainSeamSuccessor = i == 1 && ut >= seam - 1e-6 && engine.ghostStates.ContainsKey(0),
                    };
                table.Stamp(flags, recordings, 1);
                engine.UpdatePlayback(recordings, flags, new FrameContext
                {
                    currentUT = ut, warpRate = 1f, warpRateIndex = 0,
                    activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                    protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 120.0,
                });
                foreach (GhostPlaybackState s in engine.ghostStates.Values)
                    if (s?.ghost != null) ghosts.Add(s.ghost);
            }
            try
            {
                for (int i = 0; i < MaxBuildFrames && !Shown(0); i++)
                {
                    Frame(Start + 5.0);
                    yield return null;
                }
                InGameAssert.IsTrue(Shown(0), "the probe's ghost was never drawn, saved=" + saved);
                // Steps of 0.02 s that do not fall on the cut itself.
                for (double ut = LastSample - 0.11; ut < Cut + 1.0; ut += 0.02)
                {
                    Frame(ut);
                    frames++;
                    if (ut > LastSample && ut < Cut) inHole++;
                    if (!Shown(0) && !Shown(1))
                    {
                        none++;
                        firstNone = firstNone ?? ut.ToString("F3", ic);
                    }
                    if (Shown(0) && Shown(1) && ut < Cut) twice++;
                    Vector3d on = body.GetWorldSurfacePosition(lat, lon + LonPerSecond * (ut - Start), alt);
                    for (int row = 0; row < recordings.Count; row++)
                    {
                        // The first piece has ended at the cut; whoever holds its ghost a moment longer is not judged.
                        if (!Shown(row) || (row == 0 && ut > Cut)) continue;
                        double off = ((Vector3d)engine.ghostStates[row].ghost.transform.position - on).magnitude;
                        if (off > worst) { worst = off; worstUT = ut; }
                    }
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "CutInTheAir: saved={0} frames={1} inHole={2} noShip={3} firstNoShipUT={4} twice={5} worstOffPathM={6:F3} worstUT={7:F3}",
                    saved ? "T" : "F", frames, inHole, none, firstNone ?? "none", twice, worst, worstUT));
                InGameAssert.IsTrue(inHole >= 3, "only " + inHole + " frames fell between the last sample and the cut");
                InGameAssert.AreEqual(0, none, "no probe was drawn, first at ut=" + firstNone + ", saved=" + saved);
                InGameAssert.AreEqual(0, twice, "the probe was drawn twice before the cut, saved=" + saved);
                InGameAssert.IsLessThan(worst, PathLimitMeters, "the probe left its path at ut="
                    + worstUT.ToString("F3", ic) + ", saved=" + saved);
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => ghosts.Contains(e.ghost));
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        // The recorder opens the section outside the air with the last sample from inside it.
        private static List<Recording> Pieces(string part, System.Func<double, TrajectoryPoint> at, bool saved)
        {
            var air = new List<TrajectoryPoint>();
            for (double ut = Start; ut < LastSample - 0.05; ut += 0.1) air.Add(at(ut));
            air.Add(at(LastSample));
            var space = new List<TrajectoryPoint> { at(LastSample) };
            for (double ut = NextSample; ut < End - 0.05; ut += 0.1) space.Add(at(ut));
            space.Add(at(End));
            TrackSection Section(SegmentEnvironment environment, double startUT, double endUT, List<TrajectoryPoint> frames) =>
                new TrackSection
                {
                    environment = environment, referenceFrame = ReferenceFrame.Absolute, startUT = startUT, endUT = endUT,
                    frames = frames, source = TrackSectionSource.Background,
                };
            TrackSection inAir = Section(SegmentEnvironment.Atmospheric, Start, Cut, air);
            TrackSection inSpace = Section(SegmentEnvironment.ExoBallistic, Cut, End, space);
            Recording first = Probe("ingame-cut-first", part, 0);
            Recording second;
            first.TrackSections.Add(inAir);
            first.Points.AddRange(air);
            if (saved)
            {
                second = Probe("ingame-cut-second", part, 1);
                second.TrackSections.Add(inSpace);
                second.Points.AddRange(space);
                first.ExplicitStartUT = Start;
                first.ExplicitEndUT = second.ExplicitStartUT = LastSample;
                second.ExplicitEndUT = End;
            }
            else
            {
                first.TrackSections.Add(inSpace);
                first.Points.AddRange(space.GetRange(1, space.Count - 1));
                second = RecordingOptimizer.SplitAtSection(first, 1);
                second.RecordingId = "ingame-cut-second";
                second.VesselName = first.VesselName;
                second.VesselPersistentId = first.VesselPersistentId;
                second.TreeId = first.TreeId;
                second.ChainId = first.ChainId;
                second.ChainIndex = 1;
                second.PlaybackEnabled = true;
            }
            return new List<Recording> { first, second };
        }

        private static Recording Probe(string id, string part, int chainIndex)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("name", id);
            vessel.AddValue("persistentId", "999004");
            vessel.AddValue("root", "0");
            ConfigNode node = vessel.AddNode("PART");
            node.AddValue("name", part);
            node.AddValue("persistentId", "100000");
            node.AddValue("parent", "0");
            node.AddValue("position", "0,0,0");
            node.AddValue("rotation", "0,0,0,1");
            return new Recording
            {
                RecordingId = id, VesselName = "ingame-cut", VesselPersistentId = 999004, TreeId = "ingame-cut-tree",
                ChainId = "ingame-cut-chain", ChainIndex = chainIndex, ParentAnchorRecordingId = "ingame-cut-carrier",
                PlaybackEnabled = true, GhostVisualSnapshot = vessel,
            };
        }
    }
}
