using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Moves the kerbals of a ghost (design: docs/parsek-flight-recorder-design.md section 4.16): each
    /// visible frame, what each one was doing at the playback UT (<see cref="KerbalMotionTimeline"/>) becomes
    /// the pose of his own clips (<see cref="KerbalPoseResolver"/>) on his ghost bones
    /// (<see cref="GhostKerbalRig"/>), with the prop in his hand. A pure function of the UT. Visual only.
    /// </summary>
    internal static class GhostKerbalAnimator
    {
        /// <summary>Beyond this a kerbal, 0.8 m tall, is a pixel or two high and keeps his last pose.</summary>
        internal const double MaxDistanceMeters = 1000.0;

        private static readonly List<KerbalClipSample> samples = new List<KerbalClipSample>();

        /// <param name="wouldPlant">Does the replay itself plant this flag at its moment? Then he is shown doing it.</param>
        internal static void Apply(GhostPlaybackState state, IPlaybackTrajectory traj, double ut, Func<FlagEvent, bool> wouldPlant)
        {
            if (state?.ghost == null || traj == null) return;
            FindKerbals(state);
            if (state.ghostKerbals.Length == 0 || state.lastRenderDistance > MaxDistanceMeters) return;

            for (int i = 0; i < state.ghostKerbals.Length; i++)
            {
                GhostKerbal kerbal = state.ghostKerbals[i];
                if (kerbal == null || !kerbal.gameObject.activeInHierarchy) continue;
                GhostKerbalRig rig = kerbal.rig;
                KerbalMotionTimeline timeline = TimelineFor(kerbal, traj, ut, state.kerbalAlone);
                KerbalPoseResolver.Resolve(timeline, ut, state.evaJetpackDeployed, rig.lengths, samples);
                if (samples.Count == 0) continue;
                rig.Pose(samples, ut - traj.StartUT);
                kerbal.props.Apply(timeline, ut, timeline.JetpackOutAt(ut, state.evaJetpackDeployed, out _));
                kerbal.flag.Apply(timeline, traj.FlagEvents, ut, wouldPlant);
                LogMotion(kerbal, traj, timeline, ut);
            }
        }

        /// <summary>The ghost's kerbals, looked for once.</summary>
        internal static void FindKerbals(GhostPlaybackState state)
        {
            if (state.ghostKerbals != null) return;
            state.ghostKerbals = GhostKerbal.AllOf(state.ghost);
            state.kerbalAlone = state.ghostKerbals.Length == 1
                && OwnParts(state.ghost) == 1;
        }

        /// <summary>The parts of the ghost itself: what a kerbal holds in front of him is none of them.</summary>
        private static int OwnParts(GameObject ghost)
        {
            int count = 0;
            foreach (GhostPartTag tag in ghost.GetComponentsInChildren<GhostPartTag>(true))
                if (tag.name != GhostPartTag.HeldPartObjectName) count++;
            return count;
        }

        private static KerbalMotionTimeline TimelineFor(GhostKerbal kerbal, IPlaybackTrajectory traj, double ut, bool alone)
        {
            // A re-aimed loop holds no samples of its own where it flies what was recorded.
            IPlaybackTrajectory flown = Reaim.ReaimedTrajectory.DrawnSourceAt(traj, ut) ?? traj;
            List<PartEvent> events = traj.PartEvents;
            List<TrajectoryPoint> points = flown.Points;
            int eventCount = events?.Count ?? 0, pointCount = points?.Count ?? 0;
            if (kerbal.timeline != null && ReferenceEquals(kerbal.timelineEvents, events) && kerbal.timelineEventCount == eventCount
                && (!kerbal.timeline.Inferred || (ReferenceEquals(kerbal.timelinePoints, points) && kerbal.timelinePointCount == pointCount)))
                return kerbal.timeline;

            string bodyName = pointCount > 0 ? points[0].bodyName : traj.EndpointBodyName;
            KerbalBodyFacts body = BodyFacts(bodyName);
            KerbalMotionTimeline timeline = KerbalMotionTimeline.FromEvents(events, kerbal.rig.partPid);
            timeline.Gee = body.gee;
            if (timeline.Spans.Count == 0)
            {
                if (alone)
                    timeline = KerbalMotionInference.Build(timeline, points, flown.TrackSections, events, traj.FlagEvents,
                        kerbal.rig.partPid, kerbal.rig.evaScienceModule, body);
                timeline.Inferred = true;
                // A kerbal aboard something sits in its seat; one with no samples at all floats.
                if (timeline.Spans.Count == 0)
                    timeline.Add(traj.StartUT, alone ? EvaMotion.Float : EvaMotion.Seated, traj.StartUT);
            }
            kerbal.timeline = timeline;
            kerbal.timelineEvents = events;
            kerbal.timelineEventCount = eventCount;
            kerbal.timelinePoints = points;
            kerbal.timelinePointCount = pointCount;
            ParsekLog.VerboseRateLimited(GhostKerbalRig.Tag, "timeline-" + traj.RecordingId + "-" + kerbal.rig.partPid,
                string.Format(CultureInfo.InvariantCulture,
                    "Kerbal motions: rec={0} pid={1} source={2} spans={3} jetpackEdges={4} body={5} gee={6:F2}",
                    traj.RecordingId ?? "?", kerbal.rig.partPid, timeline.Inferred ? "worked-out" : "recorded",
                    timeline.Spans.Count, timeline.JetpackEdges.Count, bodyName ?? "?", body.gee), 30.0);
            return timeline;
        }

        private static KerbalBodyFacts BodyFacts(string bodyName)
        {
            CelestialBody body = string.IsNullOrEmpty(bodyName) ? null : FlightGlobals.GetBodyByName(bodyName);
            if (body == null) return KerbalBodyFacts.Kerbin;
            return new KerbalBodyFacts
            {
                radius = body.Radius,
                gee = body.GeeASL,
                ocean = body.ocean,
                atmosphere = body.atmosphere,
                temperature = body.bodyTemperature,
            };
        }

        private static void LogMotion(GhostKerbal kerbal, IPlaybackTrajectory traj, KerbalMotionTimeline timeline, double ut)
        {
            KerbalMotionSpan span = timeline.Spans[timeline.IndexAt(ut)];
            if (kerbal.loggedMotion == span.motion) return;
            kerbal.loggedMotion = span.motion;
            ParsekLog.VerboseRateLimited(GhostKerbalRig.Tag, "motion-" + traj.RecordingId + "-" + kerbal.rig.partPid + "-" + span.motion,
                string.Format(CultureInfo.InvariantCulture,
                    "Kerbal motion shown: rec={0} pid={1} motion={2} ut={3:F2} clips={4} source={5}",
                    traj.RecordingId ?? "?", kerbal.rig.partPid, span.motion, ut, samples.Count,
                    timeline.Inferred ? "worked-out" : "recorded"), 5.0);
        }
    }
}
