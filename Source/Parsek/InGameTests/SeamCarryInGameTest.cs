using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of todo SHIPS-BLINK-AT-DOCK-SEAM: the real engine with the real flight positioner plays a
    /// made-up ship at 0.05 degrees a second that undocks into two. No recording covers the 0.12 s between the last sample before the
    /// split and the first ones after it, and the two new ghosts need frames to be built. A ship is drawn in
    /// every frame, on the straight path, and never both the old one and the two new ones. Played once as a
    /// plain flight and once as a mission loop's second round.
    /// </summary>
    public class SeamCarryInGameTest
    {
        private const double Start = 1000.0, LastSample = 1009.98, Split = 1010.0, NextStart = 1010.1, End = 1020.0;
        private const double Round = 40.0;
        private const double LonPerSecond = 0.05;
        private const double PathLimitMeters = 1.0;
        private const int MaxBuildFrames = 240;

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A ship that undocks is drawn in every frame, on its path, until the two ships after it are, in a plain flight and in a mission loop")]
        public IEnumerator UndockingShip_StaysDrawnUntilTheNextTwoAre()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel active = FlightGlobals.ActiveVessel;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            foreach (bool loop in new[] { false, true })
            {
                IEnumerator run = Play(flight, active, loop);
                while (run.MoveNext()) yield return run.Current;
            }
        }

        private static IEnumerator Play(ParsekFlight flight, Vessel active, bool loop)
        {
            var ic = CultureInfo.InvariantCulture;
            string part = PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;
            CelestialBody body = active.mainBody;
            double lat = active.latitude, lon = active.longitude, alt = active.altitude + 400.0;
            Recording Ship(string id, double start, double lastSample, double end) =>
                Flying(id, part, body.bodyName, lat, lon, alt, start, lastSample, end);
            Recording stack = Ship("ingame-seam-stack", Start, LastSample, Split);
            Recording one = Ship("ingame-seam-one", NextStart, End, End);
            Recording two = Ship("ingame-seam-two", NextStart, End, End);
            stack.ChildBranchPointId = one.ParentBranchPointId = two.ParentBranchPointId = "ingame-seam-undock";
            var recordings = new[] { stack, one, two };

            var engine = new GhostPlaybackEngine(flight.Positioner);
            var ghosts = new HashSet<GameObject>();
            if (loop)
                engine.SetLoopUnits(new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit>
                    {
                        {
                            0, new GhostPlaybackLogic.LoopUnit(ownerIndex: 0, memberIndices: new[] { 0, 1, 2 },
                                spanStartUT: Start, spanEndUT: End, cadenceSeconds: Round, phaseAnchorUT: Start)
                        },
                    },
                    new Dictionary<int, int> { { 0, 0 }, { 1, 0 }, { 2, 0 } }));
            double shift = loop ? Round : 0.0;
            var table = new SeamCarryTable();
            int frames = 0, inGap = 0, none = 0, twice = 0;
            double worst = 0.0, worstUT = Start;
            string firstNone = null, firstTwice = null;
            bool Shown(int row) => engine.ghostStates.TryGetValue(row, out GhostPlaybackState s)
                && s?.ghost != null && s.ghost.activeInHierarchy;
            void Frame(double ut)
            {
                var flags = new TrajectoryPlaybackFlags[recordings.Length];
                for (int i = 0; i < flags.Length; i++)
                    flags[i] = new TrajectoryPlaybackFlags
                    {
                        recordingId = recordings[i].RecordingId, chainEndUT = recordings[i].EndUT,
                        vesselPersistentId = recordings[i].VesselPersistentId,
                    };
                table.Stamp(flags, recordings, 1);
                engine.UpdatePlayback(recordings, flags, new FrameContext
                {
                    currentUT = ut + shift, warpRate = 1f, warpRateIndex = 0,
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
                InGameAssert.IsTrue(Shown(0), "the ship's ghost was never drawn, loop=" + loop);
                for (double ut = Split - 0.1; ut < NextStart + 1.0; ut += 0.02)
                {
                    Frame(ut);
                    frames++;
                    if (ut > Split && ut < NextStart) inGap++;
                    if (!Shown(0) && !(Shown(1) && Shown(2)))
                    {
                        none++;
                        firstNone = firstNone ?? ut.ToString("F3", ic);
                    }
                    if (Shown(0) && Shown(1) && Shown(2))
                    {
                        twice++;
                        firstTwice = firstTwice ?? ut.ToString("F3", ic);
                    }
                    Vector3d on = body.GetWorldSurfacePosition(lat, lon + LonPerSecond * (ut - Start), alt);
                    for (int row = 0; row < recordings.Length; row++)
                    {
                        if (!Shown(row)) continue;
                        double off = ((Vector3d)engine.ghostStates[row].ghost.transform.position - on).magnitude;
                        if (off > worst) { worst = off; worstUT = ut; }
                    }
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "SeamCarry: loop={0} frames={1} inGap={2} noShip={3} firstNoShipUT={4} twice={5} firstTwiceUT={6} worstOffPathM={7:F3} worstUT={8:F3} oldShown={9}",
                    loop ? "T" : "F", frames, inGap, none, firstNone ?? "none", twice, firstTwice ?? "none",
                    worst, worstUT, Shown(0) ? "T" : "F"));
                InGameAssert.IsTrue(inGap >= 3, "only " + inGap + " frames fell into the gap");
                InGameAssert.AreEqual(0, none, "no ship was drawn, first at ut=" + firstNone + ", loop=" + loop);
                InGameAssert.AreEqual(0, twice, "the old ship and both new ones were drawn, first at ut=" + firstTwice + ", loop=" + loop);
                InGameAssert.IsFalse(Shown(0), "the old ship is still drawn a second later, loop=" + loop);
                InGameAssert.IsLessThan(worst, PathLimitMeters, "a ship left the path at ut="
                    + worstUT.ToString("F3", ic) + ", loop=" + loop);
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => ghosts.Contains(e.ghost));
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        private static Recording Flying(string id, string part, string body, double lat, double lon, double alt,
            double start, double lastSample, double end)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("name", id);
            vessel.AddValue("persistentId", "999003");
            vessel.AddValue("root", "0");
            ConfigNode node = vessel.AddNode("PART");
            node.AddValue("name", part);
            node.AddValue("persistentId", "100000");
            node.AddValue("parent", "0");
            node.AddValue("position", "0,0,0");
            node.AddValue("rotation", "0,0,0,1");
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = 999003, TreeId = "ingame-seam-tree",
                PlaybackEnabled = true, GhostVisualSnapshot = vessel, ExplicitStartUT = start, ExplicitEndUT = end,
            };
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = start, endUT = end,
                frames = new List<TrajectoryPoint>(),
            };
            void At(double ut)
            {
                // No ground clearance (NaN): the struct default 0 reads as "on the ground" and draws the ghost there.
                var point = new TrajectoryPoint
                {
                    ut = ut, latitude = lat, longitude = lon + LonPerSecond * (ut - Start), altitude = alt,
                    bodyName = body, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
                };
                section.frames.Add(point);
                rec.Points.Add(point);
            }
            for (double ut = start; ut < lastSample - 0.05; ut += 0.1) At(ut);
            At(lastSample);
            rec.TrackSections.Add(section);
            return rec;
        }
    }
}
