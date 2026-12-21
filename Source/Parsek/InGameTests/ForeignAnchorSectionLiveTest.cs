using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live check of looped station dock step 4 (the active recorder's foreign anchor). With
    /// a second loaded vessel within the 2300 m entry range that is outside the recording
    /// tree (another mission's station), the recorder's own live scan must offer it as a
    /// <see cref="AnchorCandidateSource.ForeignLive"/> candidate with its launch guid, resolve
    /// its pose from the live vessel transform, open a pid-anchored Relative section, and the
    /// section's two surfaces must agree with the live poses: the anchor-local offset put
    /// back through the anchor's pose lands on the active vessel, and the body-fixed sample
    /// is the vessel's own lat / lon / alt. A transient recorder over a scratch tree holding
    /// only the active vessel; nothing reaches the store or the save.
    /// </summary>
    public class ForeignAnchorSectionLiveTest
    {
        private const string Tag = "TestRunner";
        private const double EntryRangeMeters = 2300.0;

        [InGameTest(Category = "ForeignAnchor", Scene = GameScenes.FLIGHT,
            Description = "A loaded vessel outside the tree within 2300 m becomes a ForeignLive anchor: pid-anchored Relative section, FOREIGN_ANCHOR entry, both surfaces agree with the live poses")]
        public void ForeignAnchorSectionLive()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !active.loaded)
            {
                InGameAssert.Skip("needs a loaded active vessel");
                return;
            }

            Vessel foreign = FindNearestEligibleVessel(active, out double distance);
            if (foreign == null)
            {
                InGameAssert.Skip("needs a second loaded vessel (a ship, station, base, probe or lander, not landed) within "
                    + EntryRangeMeters.ToString("F0", CultureInfo.InvariantCulture)
                    + " m of the active vessel, e.g. after a rendezvous with a vessel of another launch");
                return;
            }

            double ut = Planetarium.GetUniversalTime();
            var rec = new Recording
            {
                RecordingId = "foreign-anchor-live-probe",
                TreeId = "foreign-anchor-live-tree",
                VesselName = active.vesselName,
                VesselPersistentId = active.persistentId,
            };
            var tree = new RecordingTree
            {
                Id = rec.TreeId,
                RootRecordingId = rec.RecordingId,
                ActiveRecordingId = rec.RecordingId,
            };
            tree.AddOrReplaceRecording(rec);
            var recorder = new FlightRecorder { ActiveTree = tree };

            List<RecordingAnchorCandidate> candidates =
                recorder.CollectForeignAnchorCandidatesForTesting(active, ut);
            RecordingAnchorCandidate candidate = default;
            bool found = false;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].DiagnosticPid == foreign.persistentId)
                {
                    candidate = candidates[i];
                    found = true;
                    break;
                }
            }
            InGameAssert.IsTrue(found,
                $"the live scan offered no foreign candidate for pid={foreign.persistentId} ({foreign.vesselName}); foreign candidates={candidates.Count}");
            InGameAssert.IsTrue(candidate.IsForeign, "candidate source is not ForeignLive");
            InGameAssert.IsNull(candidate.RecordingId, "a foreign candidate names no recording");
            InGameAssert.AreEqual(
                VesselLaunchIdentity.NormalizeGuid(AnchorDetector.TryReadLiveVesselGuid(foreign)),
                VesselLaunchIdentity.NormalizeGuid(candidate.ForeignGuid),
                "candidate guid is not the live vessel's launch guid");

            InGameAssert.IsTrue(
                recorder.TryResolveAnchorPoseForCandidateForTesting(candidate, ut, out AnchorPose pose,
                    out RelativeAnchorResolveFailure failure),
                "the foreign pose did not resolve: reason=" + failure.Reason);
            Vector3d anchorPos = (Vector3d)foreign.transform.position;
            Vector3d activePos = (Vector3d)active.transform.position;
            double tolerance = InGameFixtureMath.SceneFloatGridToleranceMeters(
                System.Math.Max(MaxAbsAxis(anchorPos), MaxAbsAxis(activePos)));
            InGameAssert.IsLessThan((pose.WorldPos - anchorPos).magnitude, tolerance,
                "the foreign pose is not the anchor vessel's transform position");

            // Anchor-local surface: offset out, pose back, lands on the active vessel.
            Vector3d offset = TrajectoryMath.ComputeRelativeLocalOffset(activePos, pose.WorldPos, pose.WorldRotation);
            Vector3d back = TrajectoryMath.ApplyRelativeLocalOffset(
                pose.WorldPos, pose.WorldRotation, offset.x, offset.y, offset.z);
            InGameAssert.IsLessThan((back - activePos).magnitude, 2.0 * tolerance + 1e-3,
                "the anchor-local offset does not reproduce the active vessel position");

            // The section the recorder stamps: pid only, both surfaces, FOREIGN_ANCHOR noted.
            recorder.StartNewTrackSection(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, ut);
            recorder.SetCurrentRecordingAnchorForTesting(candidate, distance);
            recorder.ApplyCurrentRecordingAnchorToCurrentTrackSectionForTesting();
            TrackSection section = recorder.CurrentTrackSectionForTesting;
            InGameAssert.AreEqual(foreign.persistentId, section.anchorVesselId, "section anchorVesselId");
            InGameAssert.IsTrue(string.IsNullOrEmpty(section.anchorRecordingId), "section names an anchor recording");
            InGameAssert.IsNotNull(section.frames, "section has no anchor-local frames list");
            InGameAssert.IsNotNull(section.bodyFixedFrames, "section has no body-fixed frames list");
            InGameAssert.IsTrue(ForeignAnchorSection.IsForeignAnchored(section, rec.LoopAnchorVesselId),
                "the stamped section is not the foreign-anchored shape");
            InGameAssert.IsTrue(rec.ForeignAnchors == null || rec.ForeignAnchors.Count == 0,
                "the recording noted a FOREIGN_ANCHOR entry before the section persisted");

            // The entry is noted when the section persists with payload: two samples, closed.
            TrajectoryPoint relSample = new TrajectoryPoint
            {
                ut = ut, latitude = offset.x, longitude = offset.y, altitude = offset.z,
                bodyName = active.mainBody.bodyName, rotation = Quaternion.identity,
            };
            TrajectoryPoint relSample2 = relSample;
            relSample2.ut = ut + 1.0;
            TrajectoryPoint bfSample = new TrajectoryPoint
            {
                ut = ut, latitude = active.latitude, longitude = active.longitude, altitude = active.altitude,
                bodyName = active.mainBody.bodyName, rotation = Quaternion.identity,
            };
            TrajectoryPoint bfSample2 = bfSample;
            bfSample2.ut = ut + 1.0;
            section.frames.Add(relSample);
            section.frames.Add(relSample2);
            section.bodyFixedFrames.Add(bfSample);
            section.bodyFixedFrames.Add(bfSample2);
            recorder.CloseCurrentTrackSection(ut + 1.0);
            InGameAssert.AreEqual(1, recorder.TrackSections.Count, "the foreign-anchored section did not persist");
            InGameAssert.IsTrue(rec.ForeignAnchors != null && rec.ForeignAnchors.Count == 1
                && rec.ForeignAnchors[0].Pid == foreign.persistentId,
                "the recording did not note one FOREIGN_ANCHOR entry for the anchor pid once the section persisted");

            // Body-fixed surface: the vessel's own lat / lon / alt put back on its body.
            CelestialBody body = active.mainBody;
            Vector3d bodyFixedWorld = body.GetWorldSurfacePosition(active.latitude, active.longitude, active.altitude);
            double bodyFixedErr = (bodyFixedWorld - activePos).magnitude;
            InGameAssert.IsLessThan(bodyFixedErr, 1.0 + tolerance,
                "the vessel's body-fixed lat/lon/alt does not land on its transform");

            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "ForeignAnchorSectionLive: anchorPid={0} anchor=\"{1}\" dist={2:F1}m offset=({3:F2},{4:F2},{5:F2}) bodyFixedErr={6:F3}m tol={7:F4}m",
                foreign.persistentId, foreign.vesselName, distance, offset.x, offset.y, offset.z, bodyFixedErr, tolerance));
        }

        private static double MaxAbsAxis(Vector3d v)
        {
            return System.Math.Max(System.Math.Abs(v.x), System.Math.Max(System.Math.Abs(v.y), System.Math.Abs(v.z)));
        }

        private static Vessel FindNearestEligibleVessel(Vessel active, out double distance)
        {
            distance = double.MaxValue;
            Vessel best = null;
            List<Vessel> vessels = FlightGlobals.Vessels;
            if (vessels == null)
                return null;
            Vector3d activePos = active.GetWorldPos3D();
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v == active)
                    continue;
                if (!ForeignAnchorSelection.IsLiveAnchorVesselShapeEligible(
                        v.loaded,
                        false,
                        GhostMapPresence.IsGhostOrDroneVessel(v.persistentId),
                        v.vesselType,
                        v.situation))
                    continue;
                double d = (v.GetWorldPos3D() - activePos).magnitude;
                if (d < EntryRangeMeters && d < distance)
                {
                    distance = d;
                    best = v;
                }
            }
            return best;
        }
    }
}
