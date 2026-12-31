using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// The live check of two places where a replayed ship was missing: a ship recorded beside another one whose recording is
    /// gone, seconds past its last sample there (its replay and its map icon, todo LOOP-SHIP-FLASHES-AT-A-SECTION-EDGE), and a
    /// ship on the ground between two pieces of one flight when no replay of it reached the first one's end in this scene
    /// (todo SHIP-GONE-IN-A-CHAIN-PAUSE), which the scene's own engine and policy play from the committed list.
    /// </summary>
    public class ShipOverGapsInGameTest
    {
        private const double Start = 1000.0, FirstHole = 1010.0, FirstHoleEnd = 1014.0, Beside = 1020.0;
        private const double SecondHole = 1025.0, SecondHoleEnd = 1026.3;
        private const double LonPerSecond = 0.001;
        private const double PathLimitMeters = 1.0;
        private const double StandLimitMeters = 10.0;
        private const double PauseSeconds = 6.0, HandOverSeconds = 3.0;
        private const int MaxBuildFrames = 240;
        private const uint ShipPid = 999004;

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A ship recorded beside another one stays drawn, with its map icon on it, 4 s and 1.3 s past its last samples there")]
        public IEnumerator ShipBesideAnother_AndItsIcon_StayOverLongerHoles()
        {
            var ic = CultureInfo.InvariantCulture;
            Vessel active = FlightGlobals.ActiveVessel;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double lat = active.latitude, lon = active.longitude, alt = active.altitude + 400.0;
            Recording ship = BesideAGoneShip(PartFor(active), body.bodyName, lat, lon, alt);
            var trajectories = new IPlaybackTrajectory[] { ship };
            var engine = new GhostPlaybackEngine(flight.Positioner);
            var icons = new GhostMapPlacementResolver("TestRunner", "Icon over a hole", "icon-over-hole-", null);
            GameObject ghost = null;
            int cached = -1, frames = 0, inHoles = 0, hidden = 0, noIcon = 0;
            double worst = 0.0, worstIcon = 0.0;
            try
            {
                for (int i = 0; i < MaxBuildFrames && !IsShown(engine, 0); i++)
                {
                    Frame(engine, trajectories, Start + 1.0);
                    yield return null;
                }
                InGameAssert.IsTrue(IsShown(engine, 0), "the ship's ghost was never drawn");
                ghost = engine.ghostStates[0].ghost;
                for (double ut = FirstHole - 0.5; ut < SecondHoleEnd; ut += 0.1)
                {
                    Frame(engine, trajectories, ut);
                    frames++;
                    if ((ut > FirstHole && ut < FirstHoleEnd) || ut > SecondHole) inHoles++;
                    Vector3d on = body.GetWorldSurfacePosition(lat, lon + LonPerSecond * (ut - Start), alt);
                    if (IsShown(engine, 0))
                        worst = Math.Max(worst, ((Vector3d)engine.ghostStates[0].ghost.transform.position - on).magnitude);
                    else
                        hidden++;
                    if (icons.TryResolve(ship, 0, ut, 0.0, ref cached, out GhostMapPlacementResolver.GhostMapPlacement icon))
                        worstIcon = Math.Max(worstIcon, (icon.WorldPos - on).magnitude);
                    else
                        noIcon++;
                    yield return null;
                }
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "LongerHoles: frames={0} inHoles={1} hidden={2} noIcon={3} worstOffPathM={4:F3} worstIconOffPathM={5:F3}",
                    frames, inHoles, hidden, noIcon, worst, worstIcon));
                InGameAssert.IsTrue(inHoles >= 40, "only " + inHoles + " frames fell into the holes");
                InGameAssert.AreEqual(0, hidden, "the ghost was hidden in frames of the holes");
                InGameAssert.AreEqual(0, noIcon, "the map had no icon in frames of the holes");
                InGameAssert.IsLessThan(worst, PathLimitMeters, "the ghost left the ship's path");
                InGameAssert.IsLessThan(worstIcon, PathLimitMeters, "the icon left the ship's path");
            }
            finally
            {
                flight.Lane.ghostPosEntries.RemoveAll(e => e.ghost == ghost);
                engine.DestroyAllGhosts();
                engine.Dispose();
            }
        }

        [InGameTest(Category = "SectionTailHole", Scene = GameScenes.FLIGHT,
            Description = "A ship that landed stands there in a scene that begins between two pieces of its flight, until the next piece starts")]
        public IEnumerator LandedShip_StandsInASceneThatBeginsBetweenTwoPieces()
        {
            var ic = CultureInfo.InvariantCulture;
            Vessel active = FlightGlobals.ActiveVessel;
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null || active == null || active.mainBody == null)
            {
                InGameAssert.Skip("needs a FLIGHT scene with a ParsekFlight instance and an active vessel");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double lat = active.latitude, lon = active.longitude + 0.01;
            double alt = body.TerrainAltitude(lat, lon, true) + 2.0;
            double nextStart = Planetarium.GetUniversalTime() + PauseSeconds;
            string stamp = DateTime.UtcNow.Ticks.ToString(ic), part = PartFor(active);
            Recording Piece(string name, int at, double start, double end)
            {
                Recording rec = Ship("ingame-pause-" + name + "-" + stamp, part);
                rec.TreeId = "ingame-pause-tree-" + stamp;
                rec.ChainId = "ingame-pause-chain-" + stamp;
                rec.ChainIndex = at;
                rec.TerminalStateValue = TerminalState.Landed;
                rec.MergeState = MergeState.Immutable;
                rec.ExplicitStartUT = start;
                rec.ExplicitEndUT = end;
                var section = new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.SurfaceStationary,
                    startUT = start, endUT = end, frames = new List<TrajectoryPoint>(),
                };
                for (double ut = start; ut <= end; ut += 1.0)
                    section.frames.Add(Point(ut, body.bodyName, lat, lon, alt));
                rec.Points.AddRange(section.frames);
                rec.TrackSections.Add(section);
                return rec;
            }
            Recording first = Piece("first", 0, nextStart - PauseSeconds - 40.0, nextStart - PauseSeconds - 20.0);
            Recording next = Piece("next", 1, nextStart, nextStart + 60.0);
            GhostPlaybackEngine engine = flight.Engine;
            int Row(Recording rec) => RecordingStore.IndexOfRecordingId(RecordingStore.CommittedRecordings, rec.RecordingId);
            int standing = 0, hiddenAgain = 0;
            double worst = 0.0, until = nextStart + HandOverSeconds;
            // The first piece starts before now, so without a replay-scope mark it is a past flight and nothing of it is drawn.
            // The clock is noted before its start, as after a rewind to before it.
            var scopeBefore = new PlaybackScopeTracker.ScopeCopy();
            double firstStart = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(first);
            PlaybackScopeTracker.NotePlayhead(first.RecordingId, firstStart - 1.0, firstStart);
            try
            {
                var tree = new RecordingTree { Id = first.TreeId, TreeName = first.VesselName, RootRecordingId = first.RecordingId };
                tree.Recordings[first.RecordingId] = first;
                tree.Recordings[next.RecordingId] = next;
                RecordingStore.AddCommittedTreeForTesting(tree);
                RecordingStore.AddCommittedInternal(first);
                RecordingStore.AddCommittedInternal(next);
                while (Planetarium.GetUniversalTime() < until)
                {
                    yield return null;
                    if (!(Planetarium.GetUniversalTime() < nextStart - 0.1))
                        continue;
                    if (IsShown(engine, Row(first)))
                    {
                        standing++;
                        Vector3d on = body.GetWorldSurfacePosition(lat, lon, alt);
                        worst = Math.Max(worst, ((Vector3d)engine.ghostStates[Row(first)].ghost.transform.position - on).magnitude);
                    }
                    else if (standing > 0)
                    {
                        hiddenAgain++;
                    }
                }
                bool firstShown = IsShown(engine, Row(first)), nextShown = IsShown(engine, Row(next));
                ParsekLog.Info("TestRunner", string.Format(ic,
                    "GroundPause: framesStanding={0} hiddenAgain={1} worstOffPlaceM={2:F3} firstShownAfter={3} nextShown={4}",
                    standing, hiddenAgain, worst, firstShown ? "T" : "F", nextShown ? "T" : "F"));
                InGameAssert.IsTrue(standing >= 30, "the ship stood there in only " + standing + " frames of the pause");
                InGameAssert.AreEqual(0, hiddenAgain, "the ship went away again in the pause");
                InGameAssert.IsLessThan(worst, StandLimitMeters, "the ship stands elsewhere than it ended");
                InGameAssert.IsTrue(nextShown, "the next piece is not drawn after the pause");
                InGameAssert.IsFalse(firstShown, "the ship of the first piece is still drawn beside the next one");
            }
            finally
            {
                RecordingStore.RemoveCommittedTreeById(first.TreeId, "ShipOverGaps cleanup");
                PlaybackScopeTracker.RestoreAfterAbandonedRewind(scopeBefore);
            }
        }

        private static string PartFor(Vessel active) =>
            PartLoader.getPartInfoByName("mk1pod.v2") != null ? "mk1pod.v2" : active.rootPart.partInfo.name;

        private static bool IsShown(GhostPlaybackEngine engine, int row)
            => engine.ghostStates.TryGetValue(row, out GhostPlaybackState s) && s?.ghost != null && s.ghost.activeInHierarchy;

        private static void Frame(GhostPlaybackEngine engine, IPlaybackTrajectory[] trajectories, double ut)
            => engine.UpdatePlayback(trajectories,
                new[]
                {
                    new TrajectoryPlaybackFlags
                    {
                        recordingId = trajectories[0].RecordingId, chainEndUT = trajectories[0].EndUT, vesselPersistentId = ShipPid,
                    },
                },
                new FrameContext
                {
                    currentUT = ut, warpRate = 1f, warpRateIndex = 0,
                    activeVesselPos = FlightGlobals.ActiveVessel.transform.position,
                    protectedIndex = -1, protectedLoopCycleIndex = -1, autoLoopIntervalSeconds = 120.0,
                });

        private static Recording Ship(string id, string part)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("name", id);
            vessel.AddValue("persistentId", ShipPid.ToString(CultureInfo.InvariantCulture));
            vessel.AddValue("root", "0");
            ConfigNode node = vessel.AddNode("PART");
            node.AddValue("name", part);
            node.AddValue("persistentId", "100000");
            node.AddValue("parent", "0");
            node.AddValue("position", "0,0,0");
            node.AddValue("rotation", "0,0,0,1");
            return new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = ShipPid, PlaybackEnabled = true, GhostVisualSnapshot = vessel,
            };
        }

        // No ground clearance (NaN): the struct default 0 reads as "on the ground" and draws the ghost there.
        private static TrajectoryPoint Point(double ut, string body, double lat, double lon, double alt) => new TrajectoryPoint
        {
            ut = ut, latitude = lat, longitude = lon, altitude = alt,
            bodyName = body, rotation = Quaternion.identity, recordedGroundClearance = double.NaN,
        };

        // Beside a ship no recording holds: 4 s without a sample before its own way, and 1.3 s before an orbit.
        private static Recording BesideAGoneShip(string part, string body, double lat, double lon, double alt)
        {
            Recording rec = Ship("ingame-longer-holes", part);
            rec.ExplicitEndUT = SecondHoleEnd + 60.0;
            TrajectoryPoint At(double ut) => Point(ut, body, lat, lon + LonPerSecond * (ut - Start), alt);
            TrackSection Relative(double startUT, double lastUT, double endUT)
            {
                var section = new TrackSection
                {
                    referenceFrame = ReferenceFrame.Relative, startUT = startUT, endUT = endUT,
                    anchorRecordingId = "ingame-gone-ship",
                    frames = new List<TrajectoryPoint>(), bodyFixedFrames = new List<TrajectoryPoint>(),
                };
                for (int i = 0; i <= (int)Math.Round((lastUT - startUT) / 0.5); i++)
                {
                    double ut = startUT + 0.5 * i;
                    // Metres beside the ship: read as a latitude and a longitude they are far off the path.
                    TrajectoryPoint offset = Point(ut, body, 12.0 + ut - startUT, -40.0, 5.0);
                    section.frames.Add(offset);
                    section.bodyFixedFrames.Add(At(ut));
                    rec.Points.Add(offset);
                }
                return section;
            }
            rec.TrackSections.Add(Relative(Start, FirstHole, FirstHoleEnd));
            var own = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = FirstHoleEnd, endUT = Beside,
                frames = new List<TrajectoryPoint> { At(FirstHoleEnd), At(Beside) },
            };
            rec.TrackSections.Add(own);
            rec.Points.AddRange(own.frames);
            rec.TrackSections.Add(Relative(Beside, SecondHole, SecondHoleEnd));
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, startUT = SecondHoleEnd, endUT = SecondHoleEnd + 60.0,
            });
            return rec;
        }
    }
}
