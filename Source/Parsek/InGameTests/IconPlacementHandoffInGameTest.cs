using System.Collections.Generic;
using System.Globalization;
using Parsek.MapRender;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    // Map icons step 6: one placement record per ghost per frame decides the stock line, the stock
    // icon and the plain marker together. This test stages the handoff the record exists for, inside
    // ONE synchronous body (no physics step between its steps), over a real ghost ProtoVessel, the
    // real placement pass, the real drive Prefix and the real line Postfix:
    //  1. the Director drives the ghost on its conic: Conic, the stock line and icon, no marker;
    //  2. the Director hands the leg to the polyline: Placed, the line off, the stock icon at the
    //     resolver's pose (the recorded samples), no marker, and the drive keeps it there;
    //  3. back on the conic: Conic again, the line back, the icon on the conic at the live clock;
    //  4. the Mun 4 report's shape: a ghost seeded on the recording's terminal orbit, early in its
    //     flight: Placed at the recording's pose, not on the seed conic, one icon;
    //  5. the same ghost past the recording's end: Conic, on its terminal orbit.
    // At every step: never the stock icon and the plain marker together, and the orbit stays finite
    // (stock never sees a NaN orbit to remove the driver for).
    public class IconPlacementHandoffInGameTest
    {
        private const string KerbinBodyName = "Kerbin";
        private const double MaxPlacedMeters = 50.0;
        private const double MaxConicMeters = 10.0;
        private const double MinSeedOffsetMeters = 1000.0;

        [InGameTest(Category = "MapRender", Scene = GameScenes.FLIGHT,
            Description = "A ghost handed from its conic to Parsek's line and back shows one icon at each step: the stock icon on the conic, the stock icon at the recorded pose while the line owns the leg, never the plain marker beside it")]
        public void ConicLineConic_OneIconAtEachStep()
        {
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == KerbinBodyName);
            if (kerbin == null)
            {
                InGameAssert.Skip("Kerbin not found in FlightGlobals.Bodies (non-stock pack)");
                return;
            }

            double liveUT = Planetarium.GetUniversalTime();
            OrbitSegment seg = IconRevealDriveInGameTest.BuildSegment(liveUT);

            System.Func<double> prevUTNow = GhostMapPresence.CurrentUTNow;
            List<Recording> prevRecordings = RecordingStore.CommittedRecordings != null
                ? new List<Recording>(RecordingStore.CommittedRecordings)
                : new List<Recording>();
            List<RecordingTree> prevTrees = RecordingStore.CommittedTrees != null
                ? new List<RecordingTree>(RecordingStore.CommittedTrees)
                : new List<RecordingTree>();

            Recording rec = IconRevealDriveInGameTest.BuildRecording(seg);
            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            RecordingStore.AddCommittedInternal(rec);
            int recordingIndex = RecordingStore.CommittedRecordings.Count - 1;
            GhostMapPresence.CurrentUTNow = () => liveUT;
            GhostMapPresence.RemoveAllGhostVessels("icon-placement-handoff-test-start");
            ShadowRenderDriver.Reset();

            uint pid = 0u;
            try
            {
                Vessel ghost = GhostMapPresence.CreateGhostVesselFromSource(
                    recordingIndex, rec, GhostMapPresence.TrackingStationGhostSource.Segment,
                    seg, default(TrajectoryPoint), liveUT, loopEpochShiftSeconds: 0.0);
                if (ghost == null || ghost.orbitDriver == null || ghost.orbitDriver.orbit == null
                    || ghost.orbitRenderer == null)
                {
                    InGameAssert.Skip("Ghost / orbit renderer did not resolve in this context (no proto)");
                    return;
                }
                pid = ghost.persistentId;
                OrbitRenderer renderer = ghost.orbitRenderer;
                IconRevealDriveInGameTest.EnsureOrbitLine(renderer);
                int frame = Time.frameCount;
                Vector3d onConic = MapRenderProbe.OrbitRelativePositionYup(
                    MapRenderProbe.BuildPhaseMatchedReferenceOrbit(seg, kerbin, 0.0), liveUT);

                // 1. On the conic.
                ShadowRenderDriver.SetStockConicSeedForTesting(pid, frame, seg, KerbinBodyName);
                GhostIconMode mode1 = Step(ghost, renderer, liveUT, "conic-1");
                InGameAssert.IsTrue(mode1 == GhostIconMode.Conic, "step 1 must be Conic, was " + mode1);
                InGameAssert.IsTrue(renderer.OrbitLine.active, "on the conic the stock line draws");
                InGameAssert.IsTrue(renderer.drawIcons != OrbitRendererBase.DrawIcons.NONE,
                    "on the conic the stock icon draws");
                InGameAssert.IsLessThan(Offset(ghost, kerbin, onConic), MaxConicMeters,
                    "on the conic the icon sits on the conic at the live clock");

                // 2. Parsek's line owns the leg.
                ShadowRenderDriver.SetTracedPathIntentStampForTesting(pid, frame);
                GhostIconMode mode2 = Step(ghost, renderer, liveUT, "line");
                InGameAssert.IsTrue(mode2 == GhostIconMode.Placed,
                    "while the line owns the leg the icon must be Placed, was " + mode2);
                InGameAssert.IsTrue(GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement placed),
                    "the pass must record the placement");
                InGameAssert.IsTrue(placed.HasPose, "a Placed record carries its pose");
                InGameAssert.IsFalse(renderer.OrbitLine.active, "while the line owns the leg the stock line is off");
                InGameAssert.IsTrue(renderer.drawMode == OrbitRendererBase.DrawMode.OFF,
                    "a Placed frame hides the line by drawMode, never by opacity");
                InGameAssert.IsTrue(renderer.drawIcons == OrbitRendererBase.DrawIcons.OBJ,
                    "a Placed frame shows the stock icon");
                InGameAssert.IsLessThan(Offset(ghost, kerbin, placed.BodyRelative), MaxPlacedMeters,
                    "the Placed icon sits at the resolver's pose");
                // A physics step on this frame must keep the pose (the drive re-applies it).
                ghost.orbitDriver.updateFromParameters();
                InGameAssert.IsLessThan(Offset(ghost, kerbin, placed.BodyRelative), MaxPlacedMeters,
                    "the drive must re-apply the Placed pose, not propagate the conic");

                // 3. Back on the conic.
                ShadowRenderDriver.SetTracedPathIntentStampForTesting(pid, -1);
                ShadowRenderDriver.SetStockConicSeedForTesting(pid, frame, seg, KerbinBodyName);
                GhostIconMode mode3 = Step(ghost, renderer, liveUT, "conic-2");
                InGameAssert.IsTrue(mode3 == GhostIconMode.Conic, "step 3 must be Conic again, was " + mode3);
                InGameAssert.IsTrue(renderer.drawMode != OrbitRendererBase.DrawMode.OFF,
                    "back on the conic the draw mode is restored");
                InGameAssert.IsTrue(renderer.OrbitLine.active, "back on the conic the stock line draws");
                InGameAssert.IsLessThan(Offset(ghost, kerbin, onConic), MaxConicMeters,
                    "back on the conic the icon sits on the conic, not at the last Placed pose");

                // 4 and 5, the Mun 4 report's shape: a ghost vessel seeded on the recording's
                // terminal orbit (no recorded bounds: the terminal-visible branch, every icon on)
                // early in its flight shows one icon, at the recording's own pose, not on the seed;
                // past the recording's end it is back on its terminal orbit.
                pid = 0u;
                ShadowRenderDriver.Reset();
                GhostMapPresence.RemoveAllGhostVessels("icon-placement-handoff-test-terminal");
                Vessel seeded = GhostMapPresence.CreateGhostVesselFromSource(
                    recordingIndex, rec, GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                    seg, default(TrajectoryPoint), liveUT, loopEpochShiftSeconds: 0.0);
                InGameAssert.IsTrue(seeded != null && seeded.orbitDriver != null
                    && seeded.orbitDriver.orbit != null && seeded.orbitRenderer != null,
                    "the terminal-orbit ghost must build where the segment ghost did");
                pid = seeded.persistentId;
                OrbitRenderer seededRenderer = seeded.orbitRenderer;
                IconRevealDriveInGameTest.EnsureOrbitLine(seededRenderer);
                Vector3d onSeed = seeded.orbitDriver.orbit.getRelativePositionAtUT(liveUT).xzy;

                GhostIconMode mode4 = Step(seeded, seededRenderer, liveUT, "terminal-early");
                InGameAssert.IsTrue(mode4 == GhostIconMode.Placed,
                    "a terminal-orbit ghost early in its flight must be Placed, was " + mode4);
                InGameAssert.IsTrue(GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement early)
                    && early.HasPose, "the terminal step must record its pose");
                double staleMeters = (onSeed - early.BodyRelative).magnitude;
                double placedMeters = Offset(seeded, kerbin, early.BodyRelative);
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "IconPlacementHandoff: terminal pid={0} branch={1} pose={2} staleMeters={3:F0} placedMeters={4:F3}",
                    pid, early.Branch, early.PoseKind, staleMeters, placedMeters));
                InGameAssert.IsTrue(staleMeters > MinSeedOffsetMeters,
                    "the seed conic must be away from the recorded pose for the step to prove anything ("
                    + staleMeters.ToString("F0", CultureInfo.InvariantCulture) + " m)");
                InGameAssert.IsLessThan(placedMeters, MaxPlacedMeters,
                    "the stock icon sits at the recording's pose, not on the seed conic");

                double pastEndUT = seg.endUT + 200.0;
                GhostIconMode mode5 = Step(seeded, seededRenderer, pastEndUT, "terminal-past-end");
                InGameAssert.IsTrue(mode5 == GhostIconMode.Conic,
                    "past the recording's end the terminal-orbit ghost must be Conic, was " + mode5);
                InGameAssert.IsLessThan(Offset(seeded, kerbin, onSeed), MaxConicMeters,
                    "past the end the icon is back on its terminal orbit at the live clock");
                // Todo GHOST-ORBIT-NODE-MARKERS: the terminal orbit shows the vessel icon alone,
                // as stock draws an unselected vessel (no Ap / Pe / AN / DN).
                InGameAssert.IsTrue(seededRenderer.drawIcons == GhostMapPresence.GhostConicDrawIcons,
                    "past the end the terminal orbit must show the vessel icon alone, was "
                    + seededRenderer.drawIcons);
            }
            finally
            {
                ShadowRenderDriver.Reset();
                if (pid != 0u)
                {
                    GhostIconPlacement.Forget(pid);
                    GhostMapPresence.RemoveAllGhostVessels("icon-placement-handoff-test-cleanup");
                }
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
                GhostMapPresence.CurrentUTNow = prevUTNow;
            }
        }

        // One frame of the handoff: the pass, stock's renderer step (the line Postfix), and the
        // checks every step shares.
        private static GhostIconMode Step(Vessel ghost, OrbitRenderer renderer, double ut, string label)
        {
            uint pid = ghost.persistentId;
            InGameAssert.IsTrue(GhostIconPlacementPass.TryPlaceOneForTesting(ghost, ut, out GhostIconMode mode),
                "the placement pass addon must be running");
            GhostOrbitLinePatch.Postfix(renderer);
            bool stockIcon = renderer.drawIcons != OrbitRendererBase.DrawIcons.NONE;
            bool marker = GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(pid);
            Orbit o = ghost.orbitDriver != null ? ghost.orbitDriver.orbit : null;
            bool finite = o != null && !double.IsNaN(o.semiMajorAxis) && !double.IsNaN(o.inclination)
                && !double.IsNaN(o.eccentricity) && !double.IsNaN(o.meanAnomalyAtEpoch);

            ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                "IconPlacementHandoff: step={0} pid={1} mode={2} lineActive={3} drawMode={4} drawIcons={5} "
                + "marker={6} orbitFinite={7}",
                label, pid, mode, renderer.OrbitLine.active, renderer.drawMode, renderer.drawIcons,
                marker, finite));

            InGameAssert.IsFalse(stockIcon && marker, "step " + label + " drew the stock icon and the plain marker");
            InGameAssert.IsTrue(stockIcon || marker || mode == GhostIconMode.Hidden,
                "step " + label + " drew no icon for a ghost that is not Hidden");
            InGameAssert.IsTrue(renderer.OrbitLine.active == (mode == GhostIconMode.Conic),
                "step " + label + ": the stock line must draw exactly on a Conic frame");
            InGameAssert.IsTrue(finite, "step " + label + " left a non-finite orbit on the ghost");
            return mode;
        }

        private static double Offset(Vessel ghost, CelestialBody body, Vector3d expectedBodyRelative)
        {
            return (ghost.GetWorldPos3D() - body.position - expectedBodyRelative).magnitude;
        }
    }
}
