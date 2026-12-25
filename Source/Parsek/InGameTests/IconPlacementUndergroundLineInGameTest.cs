using System.Collections.Generic;
using System.Globalization;
using Parsek.Display;
using Parsek.MapRender;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    // Map icons step 7: the stock line of a ghost map vessel is shown only when its conic's low point
    // is above the surface or the arc clip is computed this frame. Two ghosts on the same suborbital
    // conic (periapsis 300 km from Kerbin's centre, 300 km under the ground), inside ONE synchronous
    // body, over the real placement pass, the real arc Prefix and the real line Postfix:
    //  1. clipped: a segment ghost the Director drives on that conic; the clip runs, so the line shows
    //     the recorded window only (Conic, lineRule clipped), and the forward pass leaves the current
    //     arc to stock;
    //  2. held: a ghost seeded on the same conic as its terminal orbit, past its recording, with no
    //     bounds for a clip: step 6 drew stock's whole conic through the planet here; now the line is
    //     held (lineRule held-underground, drawMode OFF, the frame off the conic) and the forward
    //     pass's current-arc key reads "draw".
    // At every step: the stock line draws exactly on a Conic frame, never the stock icon and the plain
    // marker together, and never a drawn line through the ground.
    public class IconPlacementUndergroundLineInGameTest
    {
        private const string KerbinBodyName = "Kerbin";
        // Apoapsis 850 km and periapsis 300 km from the centre: a coast that tops out at 250 km
        // altitude and whose conic dives 300 km under the ground.
        private const double Sma = 575000.0;
        private const double Ecc = 0.4782608695652174;

        [InGameTest(Category = "MapRender", Scene = GameScenes.FLIGHT,
            Description = "A ghost's stock line on a conic that dips under the ground shows only when the arc clip draws the recorded window this frame; otherwise it is held and the forward pass draws the arc")]
        public void UndergroundConic_ShowsOnlyAClippedLine()
        {
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == KerbinBodyName);
            if (kerbin == null)
            {
                InGameAssert.Skip("Kerbin not found in FlightGlobals.Bodies (non-stock pack)");
                return;
            }

            double liveUT = Planetarium.GetUniversalTime();
            OrbitSegment seg = BuildSegment(liveUT);
            InGameAssert.IsFalse(
                GhostIconPlacement.IsLowPointAboveSurface(seg.semiMajorAxis, seg.eccentricity, kerbin.Radius),
                "the test conic must dip under the ground");

            System.Func<double> prevUTNow = GhostMapPresence.CurrentUTNow;
            List<Recording> prevRecordings = RecordingStore.CommittedRecordings != null
                ? new List<Recording>(RecordingStore.CommittedRecordings)
                : new List<Recording>();
            List<RecordingTree> prevTrees = RecordingStore.CommittedTrees != null
                ? new List<RecordingTree>(RecordingStore.CommittedTrees)
                : new List<RecordingTree>();

            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            GhostMapPresence.CurrentUTNow = () => liveUT;
            GhostMapPresence.RemoveAllGhostVessels("icon-underground-line-test-start");
            ShadowRenderDriver.Reset();

            uint pid = 0u;
            try
            {
                // 1. Clipped: the Director drives a segment ghost on the conic.
                Recording coast = BuildRecording("coast", seg, withSegment: true, seg.startUT, seg.endUT);
                RecordingStore.AddCommittedInternal(coast);
                int coastIndex = RecordingStore.CommittedRecordings.Count - 1;
                Vessel ghost = GhostMapPresence.CreateGhostVesselFromSource(
                    coastIndex, coast, GhostMapPresence.TrackingStationGhostSource.Segment,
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
                InGameAssert.IsTrue(StockLineOpacity.TrySetForTesting(renderer, 1f),
                    "the renderer's line opacity must be readable");
                int frame = Time.frameCount;
                ShadowRenderDriver.SetStockConicSeedForTesting(pid, frame, seg, KerbinBodyName);

                GhostIconMode clippedMode = Step(ghost, renderer, liveUT, "clipped", runPrefix: true,
                    out GhostIconPlacement clipped);
                InGameAssert.IsTrue(clippedMode == GhostIconMode.Conic,
                    "a driven conic whose clip runs must be Conic, was " + clippedMode);
                InGameAssert.IsTrue(clipped.LineRule == GhostStockLineRule.Clipped,
                    "the rule must read the clip, was " + clipped.LineRule);
                InGameAssert.IsTrue(GhostOrbitArcPatch.WasClippedOnFrame(pid, frame),
                    "the arc Prefix must have clipped the line this frame");
                InGameAssert.IsTrue(renderer.OrbitLine.active, "the clipped line shows");
                InGameAssert.IsFalse(ForwardKey(pid, frame),
                    "with the stock line shown the forward pass leaves the current arc to stock");

                // 2. Held: a ghost seeded on the same conic as its terminal orbit, past its recording,
                //    with no recorded conic to clip to.
                pid = 0u;
                ShadowRenderDriver.Reset();
                GhostMapPresence.RemoveAllGhostVessels("icon-underground-line-test-terminal");
                Recording seeded = BuildRecording("seeded", seg, withSegment: false,
                    liveUT - 400.0, liveUT - 300.0);
                RecordingStore.AddCommittedInternal(seeded);
                int seededIndex = RecordingStore.CommittedRecordings.Count - 1;
                Vessel terminal = GhostMapPresence.CreateGhostVesselFromSource(
                    seededIndex, seeded, GhostMapPresence.TrackingStationGhostSource.TerminalOrbit,
                    seg, default(TrajectoryPoint), liveUT, loopEpochShiftSeconds: 0.0);
                InGameAssert.IsTrue(terminal != null && terminal.orbitDriver != null
                    && terminal.orbitDriver.orbit != null && terminal.orbitRenderer != null,
                    "the terminal-orbit ghost must build where the segment ghost did");
                pid = terminal.persistentId;
                OrbitRenderer terminalRenderer = terminal.orbitRenderer;
                IconRevealDriveInGameTest.EnsureOrbitLine(terminalRenderer);
                StockLineOpacity.TrySetForTesting(terminalRenderer, 1f);
                Orbit live = terminal.orbitDriver.orbit;
                InGameAssert.IsFalse(
                    GhostIconPlacement.IsLowPointAboveSurface(live.semiMajorAxis, live.eccentricity, kerbin.Radius),
                    "the seeded conic must dip under the ground");

                GhostIconMode heldMode = Step(terminal, terminalRenderer, liveUT, "held", runPrefix: false,
                    out GhostIconPlacement held);
                InGameAssert.IsTrue(held.Branch == "terminal-visible",
                    "the held ghost must be on the terminal branch (step 6 drew it Conic), was " + held.Branch);
                InGameAssert.IsTrue(held.LineRule == GhostStockLineRule.HeldUnderground,
                    "with no clip the rule must hold the line, was " + held.LineRule);
                // Past its recording the ghost has no recorded or tail pose, so the held frame takes
                // the pose rule of any frame off the conic: Fallback (the plain marker where the
                // resolver can place it), never the stock icon on a conic whose line is held.
                InGameAssert.IsTrue(heldMode == GhostIconMode.Fallback,
                    "a held line past the recording falls back, was " + heldMode);
                InGameAssert.IsFalse(terminalRenderer.OrbitLine.active, "the held line does not show");
                InGameAssert.IsTrue(terminalRenderer.drawMode == OrbitRendererBase.DrawMode.OFF,
                    "the held line is hidden by drawMode, never by opacity");
                InGameAssert.IsTrue(ForwardKey(pid, frame),
                    "with the stock line held the forward pass draws the current arc");
            }
            finally
            {
                ShadowRenderDriver.Reset();
                if (pid != 0u)
                    GhostIconPlacement.Forget(pid);
                GhostMapPresence.RemoveAllGhostVessels("icon-underground-line-test-cleanup");
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
                GhostMapPresence.CurrentUTNow = prevUTNow;
            }
        }

        // One frame: the placement pass, stock's spline step when asked (the arc Prefix), the line
        // Postfix, and the checks both steps share.
        private static GhostIconMode Step(Vessel ghost, OrbitRenderer renderer, double ut, string label,
            bool runPrefix, out GhostIconPlacement record)
        {
            uint pid = ghost.persistentId;
            InGameAssert.IsTrue(GhostIconPlacementPass.TryPlaceOneForTesting(ghost, ut, out GhostIconMode mode),
                "the placement pass addon must be running");
            InGameAssert.IsTrue(GhostIconPlacement.TryGetThisFrame(pid, Time.frameCount, out record),
                "the pass must record the placement");
            if (runPrefix && renderer.drawMode == OrbitRendererBase.DrawMode.REDRAW_AND_RECALCULATE)
                GhostOrbitArcPatch.RunPrefixForTesting(renderer);
            GhostOrbitLinePatch.Postfix(renderer);
            bool stockIcon = renderer.drawIcons != OrbitRendererBase.DrawIcons.NONE;
            bool marker = GhostMapPresence.ShouldDrawNonProtoMarkerForGhost(pid);

            ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                "IconPlacementUnderground: step={0} pid={1} mode={2} branch={3} lineRule={4} lineActive={5} "
                + "drawMode={6} drawIcons={7} marker={8} forwardArcKey={9}",
                label, pid, mode, record.Branch ?? "-", GhostIconPlacement.LineRuleToken(record.LineRule),
                renderer.OrbitLine.active, renderer.drawMode, renderer.drawIcons, marker,
                ForwardKey(pid, Time.frameCount)));

            InGameAssert.IsFalse(stockIcon && marker, "step " + label + " drew the stock icon and the plain marker");
            InGameAssert.IsTrue(stockIcon || marker || mode == GhostIconMode.Hidden,
                "step " + label + " drew no icon for a ghost that is not Hidden");
            InGameAssert.IsTrue(renderer.OrbitLine.active == (mode == GhostIconMode.Conic),
                "step " + label + ": the stock line must draw exactly on a Conic frame");
            InGameAssert.IsFalse(renderer.OrbitLine.active
                    && !GhostOrbitArcPatch.WasClippedOnFrame(pid, Time.frameCount),
                "step " + label + ": a line on an underground conic shows only when clipped this frame");
            return mode;
        }

        // The forward pass's current-arc key, read in its draw pass from this frame's record.
        private static bool ForwardKey(uint pid, int frame)
        {
            bool has = GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement p);
            return GhostTrajectoryPolylineRenderer.ShouldForwardDrawCurrentArc(pid, null,
                GhostIconPlacement.IsStockLineShownByPlacement(has, p.Mode, p.LineRule));
        }

        // The coast near its apoapsis at liveUT (mean anomaly pi there): 250 km up, above the
        // atmosphere, so no below-atmosphere hide decides the frame first.
        private static OrbitSegment BuildSegment(double liveUT)
        {
            return new OrbitSegment
            {
                startUT = liveUT - 100.0,
                endUT = liveUT + 100.0,
                inclination = 0.0,
                eccentricity = Ecc,
                semiMajorAxis = Sma,
                longitudeOfAscendingNode = 0.0,
                argumentOfPeriapsis = 0.0,
                meanAnomalyAtEpoch = System.Math.PI,
                epoch = liveUT,
                bodyName = KerbinBodyName,
                isPredicted = false,
                orbitalFrameRotation = Quaternion.identity,
                angularVelocity = Vector3.zero,
            };
        }

        private static Recording BuildRecording(
            string tag, OrbitSegment seg, bool withSegment, double startUT, double endUT)
        {
            var rec = new Recording
            {
                RecordingId = "icon-underground-" + tag + "-" + System.Guid.NewGuid().ToString("N"),
                VesselName = "Parsek Icon Underground Line Test",
                TerminalStateValue = null,
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = KerbinBodyName,
                TerminalOrbitBody = KerbinBodyName,
                TerminalOrbitSemiMajorAxis = seg.semiMajorAxis,
                TerminalOrbitEccentricity = seg.eccentricity,
                TerminalOrbitInclination = seg.inclination,
                TerminalOrbitLAN = seg.longitudeOfAscendingNode,
                TerminalOrbitArgumentOfPeriapsis = seg.argumentOfPeriapsis,
                TerminalOrbitMeanAnomalyAtEpoch = seg.meanAnomalyAtEpoch,
                TerminalOrbitEpoch = seg.epoch,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                PlaybackEnabled = true,
            };
            rec.Points.Add(BuildPoint(startUT, 0.0));
            rec.Points.Add(BuildPoint(endUT, 5.0));
            if (withSegment)
                rec.OrbitSegments.Add(seg);
            rec.MarkFilesDirty();
            return rec;
        }

        private static TrajectoryPoint BuildPoint(double ut, double longitude)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                latitude = 0.0,
                longitude = longitude,
                altitude = 250000.0,
                rotation = Quaternion.identity,
                velocity = new Vector3(0f, 1500f, 0f),
                bodyName = KerbinBodyName,
            };
        }
    }
}
