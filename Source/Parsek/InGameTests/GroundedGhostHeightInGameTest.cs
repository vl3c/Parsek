using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check that a ghost played from a sample recorded on the ground stands where the
    /// recorded vessel stood: its origin's height above the PQS terrain, read after the frame
    /// rendered (so after the LateUpdate terrain floor), equals the recorded ground clearance
    /// (todo GHOST-GROUNDED-LIFTED-BY-TERRAIN-FLOOR: an EVA kerbal stood 0.25 m and a deployed
    /// ground part 0.5 m above the ground). Samples every live non-loop primary ghost on an
    /// Absolute section whose bracketing samples both carry a recorded clearance, on
    /// consecutive frames for up to <see cref="MaxWaitSeconds"/> of real time; it skips when
    /// no such ghost is on screen.
    /// </summary>
    public class GroundedGhostHeightInGameTest
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string Tag = "GroundedGhostHeight";

        internal const float MaxWaitSeconds = 6f;
        internal const int TargetComparisons = 40;
        private const int NoGhostGiveUpFrames = 60;

        [InGameTest(Category = "GroundedGhostHeight", Scene = GameScenes.FLIGHT,
            Description = "Every live ghost played from a sample recorded on the ground (an EVA kerbal, a placed ground part, a landed vessel) is drawn at its recorded height above the terrain, not lifted by the terrain floor (todo GHOST-GROUNDED-LIFTED-BY-TERRAIN-FLOOR)")]
        public IEnumerator GroundedGhostsStandAtTheirRecordedHeight()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            if (flight == null || flight.Engine == null)
            {
                InGameAssert.Skip("needs a ParsekFlight instance with a playback engine (FLIGHT scene)");
                yield break;
            }

            int frames = 0, ghostsMax = 0, compared = 0, ok = 0, bad = 0, eva = 0, vessel = 0;
            int noClearance = 0, otherSurface = 0, skipped = 0, framesWithoutGhost = 0;
            double worst = 0.0;
            var firstLogged = new HashSet<int>();
            var failures = new List<string>();
            float started = Time.realtimeSinceStartup;

            while (Time.realtimeSinceStartup - started < MaxWaitSeconds && compared < TargetComparisons)
            {
                yield return new WaitForEndOfFrame();
                if (ParsekFlight.Instance != flight || flight.Engine == null)
                    break;
                frames++;

                GhostPlaybackEngine engine = flight.Engine;
                // [ERS-exempt] (folder allowlisted): engine ghost slots are raw committed-list indices.
                IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
                Dictionary<int, GameObject> ghosts = engine.GetGhostGameObjects();
                int ghostCount = ghosts != null ? ghosts.Count : 0;
                if (ghostCount > ghostsMax) ghostsMax = ghostCount;
                framesWithoutGhost = ghostCount == 0 ? framesWithoutGhost + 1 : 0;
                if (ghostsMax == 0 && framesWithoutGhost >= NoGhostGiveUpFrames)
                    break;
                if (ghostCount == 0 || committed == null)
                    continue;

                double ut = Planetarium.GetUniversalTime();
                foreach (int idx in ghosts.Keys)
                {
                    if (idx < 0 || idx >= committed.Count || committed[idx] == null) { skipped++; continue; }
                    Recording rec = committed[idx];
                    if (!engine.TryGetGhostState(idx, out GhostPlaybackState state) || state == null
                        || state.ghost == null || !state.ghost.activeInHierarchy
                        || !state.positionedThisFrame)
                    { skipped++; continue; }
                    // Loop clocks and loop units play another UT; only live, non-loop ghosts.
                    if (rec.LoopPlayback
                        || (flight.Lane.cachedLoopUnits != null && flight.Lane.cachedLoopUnits.TryGetUnitForMember(idx, out _)))
                    { skipped++; continue; }
                    if (!FlightGhostPosition.InsideRecording(ut, rec.StartUT, rec.EndUT)) { skipped++; continue; }

                    bool parentAnchored = !string.IsNullOrEmpty(rec.ParentAnchorRecordingId);
                    bool classified = FlightGhostPosition.TryClassify(rec.TrackSections, rec.Points,
                        parentAnchored, false, ut, out FlightGhostPosition.SurfaceKind kind,
                        out IList<TrajectoryPoint> samples, out _);
                    if (!classified || kind != FlightGhostPosition.SurfaceKind.Absolute)
                    { otherSurface++; continue; }
                    if (!RouteGhostPlacement.TryInterpolate(samples, ut,
                            out RouteGhostPlacement.BodyFixedSample sample, out _))
                    { otherSurface++; continue; }
                    if (double.IsNaN(sample.Clearance) || double.IsInfinity(sample.Clearance))
                    { noClearance++; continue; }

                    CelestialBody body = FlightGlobals.Bodies?.Find(b => b.name == sample.Body);
                    if (body == null || body.pqsController == null) { otherSurface++; continue; }

                    Vector3d world = state.ghost.transform.position;
                    double lat = body.GetLatitude(world);
                    double lon = body.GetLongitude(world);
                    double rendered = body.GetAltitude(world) - body.TerrainAltitude(lat, lon, true);
                    double maxAxis = System.Math.Max(System.Math.Abs(world.x),
                        System.Math.Max(System.Math.Abs(world.y), System.Math.Abs(world.z)));
                    double grid = InGameFixtureMath.SceneFloatGridToleranceMeters(maxAxis);
                    bool sampleOk = GroundedGhostHeight.IsOnTheGround(rendered, sample.Clearance, grid);
                    // A recording started on EVA carries no EvaCrewName; its snapshot type says EVA.
                    GroundedGhostHeight.GhostKind ghostKind =
                        VesselSpawner.IsEvaKerbalRecordingForRetirement(rec)
                            ? GroundedGhostHeight.GhostKind.Eva
                            : GroundedGhostHeight.GhostKind.Vessel;

                    compared++;
                    if (ghostKind == GroundedGhostHeight.GhostKind.Eva) eva++; else vessel++;
                    double delta = System.Math.Abs(rendered - GroundedGhostHeight.ExpectedClearance(sample.Clearance));
                    if (delta > worst) worst = delta;
                    string line = GroundedGhostHeight.FormatSampleLine(ghostKind, idx, rec.RecordingId,
                        rec.VesselName, body.name, ut, sample.Clearance, rendered, sampleOk);
                    if (sampleOk)
                    {
                        ok++;
                        if (firstLogged.Add(idx))
                            ParsekLog.Info(Tag, line);
                    }
                    else
                    {
                        bad++;
                        if (failures.Count < 5)
                        {
                            failures.Add(line);
                            ParsekLog.Warn(Tag, line);
                        }
                    }
                }
            }

            ParsekLog.Info(Tag, GroundedGhostHeight.FormatSummary(HighLogic.LoadedScene.ToString(),
                frames, ghostsMax, compared, ok, bad, eva, vessel, noClearance, otherSurface, skipped, worst));

            switch (FlightGhostPosition.DecideOutcome(compared, bad))
            {
                case FlightGhostPosition.CellOutcome.Fail:
                    InGameAssert.Fail(bad.ToString(IC) + " grounded ghost sample(s) off the ground: "
                        + string.Join(" | ", failures.ToArray()));
                    yield break;
                case FlightGhostPosition.CellOutcome.Skip:
                    InGameAssert.Skip("no live ghost played from a sample recorded on the ground (frames="
                        + frames.ToString(IC) + " ghosts=" + ghostsMax.ToString(IC)
                        + " noClearance=" + noClearance.ToString(IC)
                        + " otherSurface=" + otherSurface.ToString(IC)
                        + " skipped=" + skipped.ToString(IC) + ")");
                    yield break;
            }
        }
    }
}
