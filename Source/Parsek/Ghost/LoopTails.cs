using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// What a looped or route ship is drawn from past the end of a recording, up to its next one or to the end of the
    /// flight (owner ruling 2026-12-26: the ghost is always drawn, and a jump in its position is fine). The orbit the
    /// recording ends on is followed through patched conics, as the trajectory finalizer does for a ship left alone, and
    /// written as the finalizer writes it: predicted orbit segments, which every scene draws and no schedule times. A ship
    /// on the ground, or one with no orbit to follow, stands.
    ///
    /// A tail is a view of the recording for the rows ghosts are drawn by (<see cref="PlaybackRows.ShowTails"/>): never
    /// stored, spawned from or read as what happened.
    /// </summary>
    internal static class LoopTails
    {
        // One search for a moon on the way: a tail is made in a drawn frame, and the plain orbit does when it runs out.
        internal const int MaxEncounterSamples = 16384;

        internal static Func<string, UnrecordedCoastBridge.BridgeBody?> BridgeBodiesForTesting;
        internal static Func<Dictionary<string, ExtrapolationBody>> BodiesForTesting;

        /// <summary>
        /// <paramref name="rec"/> drawn on from its end to <paramref name="untilUT"/>, where <paramref name="next"/> takes
        /// over (null when nothing does). Null when it holds nothing a ghost could stand on.
        /// </summary>
        internal static Recording Of(Recording rec, double untilUT, Recording next, out string how)
        {
            how = "nothing-to-draw";
            double fromUT = rec.EndUT;
            if (!(untilUT > fromUT))
                return null;
            var orbits = new List<OrbitSegment>();
            double reachesUT = fromUT;
            bool onGround = rec.TerminalStateValue == TerminalState.Landed || rec.TerminalStateValue == TerminalState.Splashed;
            if (!onGround && RecordedEndOrbit.TryBuild(rec, out OrbitSegment end, out _, out how, BridgeBodiesForTesting))
                reachesUT = Follow(end, fromUT, untilUT, orbits, ref how);
            Recording view = rec.CreateReadViewWithTrackSections(rec.TrackSections);
            view.CoastBridgeCache = null;
            view.Tail = new DrawnTail(rec, fromUT, untilUT, orbits);
            if (orbits.Count > 0)
            {
                view.OrbitSegments = new List<OrbitSegment>(rec.OrbitSegments);
                view.OrbitSegments.AddRange(orbits);
                DrawnTail.Name(view.OrbitSegments, view.Tail);
            }
            if (reachesUT >= untilUT)
                return view;
            // It stands where it was left; one that came down in between, where its next recording finds it, or where it came down.
            bool cameDown = orbits.Count > 0;
            if (!(cameDown ? TryGetPose(next, atEnd: false, out TrajectoryPoint pose) || TryGetFoot(rec, orbits, reachesUT, out pose)
                    : TryGetPose(rec, atEnd: true, out pose)))
                return cameDown ? view : null;
            how = cameDown ? how + ", then stands" : "stands";
            Stand(view, rec, pose, reachesUT, untilUT);
            return view;
        }

        // The conics from fromUT on, one for each sphere of influence. Returns the UT they reach.
        private static double Follow(OrbitSegment end, double fromUT, double untilUT, List<OrbitSegment> orbits, ref string how)
        {
            Dictionary<string, ExtrapolationBody> bodies = null;
            if (BodiesForTesting != null)
                bodies = BodiesForTesting();
            else if (!IncompleteBallisticSceneExitFinalizer.TryBuildExtrapolationBodies("loop-tail", fromUT, out bodies))
                bodies = null;
            end.isPredicted = true;
            end.startUT = fromUT;
            end.endUT = untilUT;
            if (bodies == null)
            {
                orbits.Add(end);
                return untilUT;
            }
            EscapeSpawnConicResolution path = EscapeTrajectoryTerminal.ResolveAtUT(end, bodies, untilUT, fromUT, MaxEncounterSamples);
            bool comesDown = path.RefusalReason == EscapeTrajectoryTerminal.RefusalImpactsBeforeSpawn;
            double reachesUT = comesDown ? path.RefusalUT : untilUT;
            if (!path.Resolved)
                how += " " + path.RefusalReason;
            if (!(reachesUT > fromUT))
                return fromUT;
            // Refused for another reason, the ship stays on the orbit it was left on.
            if (path.Resolved || comesDown)
                foreach (OrbitSegment change in path.SphereChanges ?? new List<OrbitSegment>())
                {
                    if (!(change.startUT > end.startUT) || !(change.startUT < reachesUT))
                        continue;
                    end.endUT = change.startUT;
                    orbits.Add(end);
                    end = change;
                    end.isPredicted = true;
                }
            end.endUT = reachesUT;
            orbits.Add(end);
            return reachesUT;
        }

        private static void Stand(Recording view, Recording rec, TrajectoryPoint pose, double fromUT, double untilUT)
        {
            TrajectoryPoint until = pose;
            pose.ut = fromUT;
            until.ut = untilUT;
            pose.velocity = until.velocity = UnityEngine.Vector3.zero;
            var frames = new List<TrajectoryPoint> { pose, until };
            view.TrackSections = new List<TrackSection>(rec.TrackSections)
            {
                new TrackSection
                {
                    environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                    startUT = fromUT, endUT = untilUT, frames = frames, checkpoints = new List<OrbitSegment>(),
                },
            };
            view.Points = new List<TrajectoryPoint>(rec.Points);
            view.Points.AddRange(frames);
        }

        // Where the last of these orbits is at that moment, the ship held as at the end of its recording.
        private static bool TryGetFoot(Recording rec, List<OrbitSegment> orbits, double atUT, out TrajectoryPoint pose)
        {
            Func<string, UnrecordedCoastBridge.BridgeBody?> bodies = BridgeBodiesForTesting ?? CoastBridgePlayback.LiveBodies;
            if (!TryGetPose(rec, atEnd: true, out pose))
                pose.rotation = UnityEngine.Quaternion.identity;
            pose.recordedGroundClearance = double.NaN;
            return TrajectoryMath.BoundaryFrame.TryOrbitSegmentBodyFixedAtUT(orbits, atUT, name => bodies(name)?.Rotation,
                out pose.bodyName, out pose.latitude, out pose.longitude, out pose.altitude);
        }

        /// <summary>Where a recording starts or ends over its body. False when it has no sample that says so.</summary>
        internal static bool TryGetPose(Recording rec, bool atEnd, out TrajectoryPoint pose)
        {
            pose = default(TrajectoryPoint);
            if (rec == null)
                return false;
            List<TrackSection> sections = rec.TrackSections;
            for (int k = 0; sections != null && k < sections.Count; k++)
            {
                TrackSection s = sections[atEnd ? sections.Count - 1 - k : k];
                List<TrajectoryPoint> frames = s.referenceFrame == ReferenceFrame.Relative ? s.bodyFixedFrames
                    : s.referenceFrame == ReferenceFrame.Absolute ? s.frames : null;
                if (frames == null || frames.Count == 0)
                    continue;
                pose = frames[atEnd ? frames.Count - 1 : 0];
                return !string.IsNullOrEmpty(pose.bodyName);
            }
            if ((sections == null || sections.Count == 0) && rec.Points != null && rec.Points.Count > 0)
            {
                pose = rec.Points[atEnd ? rec.Points.Count - 1 : 0];
                return !string.IsNullOrEmpty(pose.bodyName);
            }
            return false;
        }

        /// <summary>
        /// Above this many metres the orbit of a tail is not reached by a slide from the recording's last sample: on a launch
        /// that is turned the two can lie far apart, and there the ship jumps (owner ruling 2026-12-26).
        /// </summary>
        internal const double MaxSlideMeters = 1000.0;

        /// <summary>Whether <paramref name="traj"/> jumps to its tail over <paramref name="meters"/>. Never for a recording's
        /// own predicted ending.</summary>
        internal static bool JumpsTo(IPlaybackTrajectory traj, double meters)
            => meters > MaxSlideMeters && (ReaimedTrajectory.UnwrapRecorded(traj) as Recording)?.Tail != null;

        private sealed class Made
        {
            internal Recording Of, Next, View;
            internal double UntilUT;
            internal object Points, Orbits, Sections;

            internal bool Holds(Recording of, double untilUT, Recording next)
                => ReferenceEquals(Of, of) && UntilUT == untilUT && ReferenceEquals(Next, next)
                    && ReferenceEquals(Points, of.Points) && ReferenceEquals(Orbits, of.OrbitSegments)
                    && ReferenceEquals(Sections, of.TrackSections);
        }

        private static Dictionary<string, Made> made = new Dictionary<string, Made>(StringComparer.Ordinal);

        internal static void Forget() => made = new Dictionary<string, Made>(StringComparer.Ordinal);

        /// <summary>Has the rows of a scene drawn as <paramref name="live"/>, the units that fly in this frame, needs
        /// them. Once a frame, before anything is drawn.</summary>
        internal static void Show(GhostPlaybackLogic.LoopUnitSet live)
        {
            shown.Clear();
            PlaybackRows.ShowTails(RowsOf(live, PlaybackRows.WithoutTails, shown));
        }

        // Filled anew in every frame.
        private static readonly Dictionary<int, Recording> shown = new Dictionary<int, Recording>();

        /// <summary>
        /// The rows of <paramref name="rows"/> that <paramref name="live"/> draws past their end, by row index: made once and
        /// handed out again as the same objects while the recording and its tail are the same. Null, or
        /// <paramref name="tails"/>, when there is none.
        /// </summary>
        internal static Dictionary<int, Recording> RowsOf(
            GhostPlaybackLogic.LoopUnitSet live, IReadOnlyList<Recording> rows, Dictionary<int, Recording> tails = null)
        {
            if (live == null)
                return null;
            foreach (GhostPlaybackLogic.LoopUnit unit in live.UnitsByOwner.Values)
                foreach (int i in unit.MemberIndices)
                {
                    if (i < 0 || i >= rows.Count || rows[i] == null
                        || !unit.TryGetDrawnTail(i, out double untilUT, out string nextId))
                        continue;
                    Recording view = Kept(rows[i], untilUT, Find(rows, unit.MemberIndices, nextId));
                    if (view == null)
                        continue;
                    tails = tails ?? new Dictionary<int, Recording>();
                    tails[i] = view;
                }
            return tails;
        }

        /// <summary><see cref="Of"/>, made once and handed out again as the same object while the recording and its tail are the
        /// same.</summary>
        internal static Recording Kept(Recording rec, double untilUT, Recording next)
        {
            if (made.TryGetValue(rec.RecordingId, out Made was) && was.Holds(rec, untilUT, next))
                return was.View;
            Recording view = Of(rec, untilUT, next, out string how);
            made[rec.RecordingId] = new Made
            {
                Of = rec, Next = next, UntilUT = untilUT, Points = rec.Points, Orbits = rec.OrbitSegments, Sections = rec.TrackSections, View = view,
            };
            ParsekLog.Info("LoopTail", string.Format(CultureInfo.InvariantCulture,
                "drawn past its end: recording={0} vessel={1} from={2:F1} to={3:F1} orbits={4} next={5} how={6}",
                rec.RecordingId, rec.VesselName, rec.EndUT, untilUT,
                view == null ? 0 : view.OrbitSegments.Count - rec.OrbitSegments.Count, next?.RecordingId ?? "none", how));
            return view;
        }

        private static Recording Find(IReadOnlyList<Recording> rows, int[] members, string id)
        {
            if (id != null)
                foreach (int i in members)
                    if (i >= 0 && i < rows.Count && string.Equals(rows[i]?.RecordingId, id, StringComparison.Ordinal))
                        return rows[i];
            return null;
        }
    }
}
