using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // Loop turn-back (owner ruling 2026-12-09, "Burn stays with its orbit"; todo
    // LOOP-BODY-FIXED-PHASE-MISMATCH; design-mission-periodicity.md, dead end 3's exception).
    //
    // A looped replay draws a recorded on-rails conic where it was in space at the recorded
    // UT, and an off-rails (Absolute, body-fixed lat/lon/alt) stretch against the body's
    // CURRENT rotation. Unless the body turned whole days over the replay offset the two sit
    // apart. For a body the replayed set never lands on and never flies through the air or a
    // low (Approach) pass of, the body-fixed stretch is turned back by the body's rotation over
    // the replay offset (live UT minus the drawn UT), so it is drawn where it was relative to its
    // orbit; only the ground passing below differs from the original flight. Every other body
    // keeps today's rules (body-fixed, with the M4b phasing knob's own derotation).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>Below this replay offset no turn-back applies (float dust).</summary>
        internal const double LoopTurnBackMinSeconds = 1e-3;

        /// <summary>
        /// The bodies of one loop replay set that a body-fixed stretch must stay coupled to: a
        /// body with a surface, atmospheric or Approach section in any member, or a member that
        /// ended Landed, Splashed or Destroyed on it. Every other body is "orbit-only" for the
        /// set and its Absolute stretches are turned back with the conics. Immutable once built.
        /// </summary>
        internal sealed class LoopTurnBackBodies
        {
            private readonly HashSet<string> surfaceCoupled;
            private readonly string[] memberIds;
            private readonly object[] memberSections;

            internal LoopTurnBackBodies(HashSet<string> surfaceCoupled, string[] memberIds, object[] memberSections)
            {
                this.surfaceCoupled = surfaceCoupled ?? new HashSet<string>(StringComparer.Ordinal);
                this.memberIds = memberIds ?? Array.Empty<string>();
                this.memberSections = memberSections ?? Array.Empty<object>();
            }

            /// <summary>The surface-coupled bodies (read-only view, for logs and tests).</summary>
            internal IEnumerable<string> SurfaceCoupledBodies => surfaceCoupled;

            /// <summary>The recording ids of the replay set this was built from.</summary>
            internal IReadOnlyList<string> MemberIds => memberIds;

            /// <summary>
            /// True when a body-fixed stretch on <paramref name="bodyName"/> is turned back in a
            /// loop: the set never lands on it nor flies through its air. A null or empty name is
            /// never orbit-only. Pure.
            /// </summary>
            internal bool IsOrbitOnly(string bodyName)
            {
                return !string.IsNullOrEmpty(bodyName) && !surfaceCoupled.Contains(bodyName);
            }

            private Dictionary<(string, string, string), string> logKeys;

            /// <summary>The composed rate-limit key of one turn-back log triple (cached).</summary>
            internal string LogKey(string surface, string recordingId, string bodyName)
            {
                var k = (surface, recordingId, bodyName);
                if (logKeys == null)
                    logKeys = new Dictionary<(string, string, string), string>();
                if (!logKeys.TryGetValue(k, out string key))
                {
                    key = ParsekLog.ComposeKey("Playback", "loop-turn-back|" + (surface ?? "?")
                        + "|" + (recordingId ?? "(none)") + "|" + (bodyName ?? "(none)"));
                    logKeys[k] = key;
                }
                return key;
            }

            /// <summary>
            /// True when this set was built from the same member trajectories (ids and section
            /// lists) <paramref name="members"/> names now, so a cached answer is still good. Pure.
            /// </summary>
            internal bool Matches(IReadOnlyList<int> members, IReadOnlyList<IPlaybackTrajectory> trajectories)
            {
                if (members == null || trajectories == null || members.Count != memberIds.Length)
                    return false;
                for (int k = 0; k < members.Count; k++)
                {
                    int idx = members[k];
                    if (idx < 0 || idx >= trajectories.Count)
                        return false;
                    IPlaybackTrajectory t = UnwrapForTurnBack(trajectories[idx]);
                    if (t == null
                        || !string.Equals(t.RecordingId, memberIds[k], StringComparison.Ordinal)
                        || !ReferenceEquals(t.TrackSections, memberSections[k]))
                        return false;
                }
                return true;
            }
        }

        /// <summary>
        /// A loop placement's turn-back inputs: the replay offset (live UT minus the drawn UT,
        /// 0 outside a loop) and the replay set's surface-coupled bodies (null outside a loop).
        /// <c>default</c> turns nothing back.
        /// </summary>
        internal struct LoopTurnBack
        {
            public double ReplayOffsetSeconds;
            public LoopTurnBackBodies Bodies;

            internal LoopTurnBack(double replayOffsetSeconds, LoopTurnBackBodies bodies)
            {
                ReplayOffsetSeconds = replayOffsetSeconds;
                Bodies = bodies;
            }

            /// <summary>True when some body-fixed point could be turned back. Pure.</summary>
            internal bool IsActive => Bodies != null && IsUsableTurnBackOffset(ReplayOffsetSeconds);

            /// <summary>
            /// The longitude shift (the <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/>
            /// argument) for an Absolute body-fixed point on <paramref name="bodyName"/>
            /// (<see cref="ResolveLoopBodyFixedShiftSeconds"/>). Pure.
            /// </summary>
            internal double ShiftFor(string bodyName, double knobShiftSeconds)
            {
                return ResolveLoopBodyFixedShiftSeconds(
                    bodyName, knobShiftSeconds, ReplayOffsetSeconds, Bodies);
            }

            /// <summary>
            /// The turn-back alone (no knob): the replay offset for an orbit-only body, else 0.
            /// For placements the phasing knob never shifted (checkpoint frames, a tail's
            /// continuity anchor), so knob loops keep today's behaviour there. Pure.
            /// </summary>
            internal double TurnBackOnlyFor(string bodyName)
            {
                return ResolveLoopBodyFixedShiftSeconds(bodyName, 0.0, ReplayOffsetSeconds, Bodies);
            }
        }

        private static bool IsUsableTurnBackOffset(double offsetSeconds)
        {
            return !double.IsNaN(offsetSeconds) && !double.IsInfinity(offsetSeconds)
                && Math.Abs(offsetSeconds) >= LoopTurnBackMinSeconds;
        }

        /// <summary>
        /// The longitude shift for an Absolute body-fixed point on <paramref name="bodyName"/>
        /// drawn by a loop: the whole replay offset <paramref name="loopReplayOffsetSeconds"/>
        /// (live UT minus the drawn UT) when the body is orbit-only for the replay set, otherwise
        /// the phasing knob's <paramref name="knobShiftSeconds"/> (today's rule, 0 without the
        /// knob). The two never add: the knob shift is the part of the replay offset the knob
        /// moved past the schedule's rotation-aligned time
        /// (<c>knob = (live - launch) - (loopUT - spanStart)</c>, so
        /// <c>offset = live - loopUT = knob + (launch - spanStart)</c>), and the turn-back undoes
        /// the body's whole turn since the recorded instant, the knob's part included. Identity
        /// (the knob shift) for a null set, an offset under <see cref="LoopTurnBackMinSeconds"/>
        /// (every non-loop placement passes 0) or a body that is not orbit-only. Pure.
        /// </summary>
        internal static double ResolveLoopBodyFixedShiftSeconds(
            string bodyName, double knobShiftSeconds, double loopReplayOffsetSeconds,
            LoopTurnBackBodies bodies)
        {
            if (bodies == null || !IsUsableTurnBackOffset(loopReplayOffsetSeconds))
                return knobShiftSeconds;
            return bodies.IsOrbitOnly(bodyName) ? loopReplayOffsetSeconds : knobShiftSeconds;
        }

        /// <summary>
        /// The state's turn-back for an Absolute point on <paramref name="bodyName"/>
        /// (<see cref="ResolveLoopBodyFixedShiftSeconds"/> over the fields the engine stamps).
        /// The knob shift for a null state's 0. Pure.
        /// </summary>
        internal static double ResolveStateBodyFixedShiftSeconds(GhostPlaybackState state, string bodyName)
        {
            if (state == null)
                return 0.0;
            return ResolveLoopBodyFixedShiftSeconds(
                bodyName, state.bodyFixedShiftSeconds, state.loopReplayOffsetSeconds, state.loopTurnBackBodies);
        }

        /// <summary>
        /// A positioner entry drawing <paramref name="state"/> at <paramref name="drawnUT"/>:
        /// writes the placement's replay offset (the engine-stamped live UT minus the drawn UT;
        /// 0 outside a loop, where the engine stamps no bodies) on the state and returns the
        /// turn-back inputs. Pure over the state.
        /// </summary>
        internal static LoopTurnBack BeginLoopTurnBackPlacement(GhostPlaybackState state, double drawnUT)
        {
            if (state == null)
                return default(LoopTurnBack);
            double offset = 0.0;
            if (state.loopTurnBackBodies != null
                && !double.IsNaN(drawnUT) && !double.IsInfinity(drawnUT))
                offset = state.loopTurnBackLiveUT - drawnUT;
            state.loopReplayOffsetSeconds = offset;
            return new LoopTurnBack(offset, state.loopTurnBackBodies);
        }

        /// <summary>
        /// The engine's stamp of one driven ghost: the loop's surface-coupled bodies (null for a
        /// ghost that is not looping this frame) and the frame's live UT. A null state is a no-op.
        /// </summary>
        internal static void StampLoopTurnBack(GhostPlaybackState state, LoopTurnBackBodies bodies, double liveUT)
        {
            if (state == null)
                return;
            state.loopTurnBackBodies = bodies;
            state.loopTurnBackLiveUT = liveUT;
            if (bodies == null)
                state.loopReplayOffsetSeconds = 0.0;
        }

        /// <summary>The state's stamped turn-back inputs (default for a null state). Pure.</summary>
        internal static LoopTurnBack StateLoopTurnBack(GhostPlaybackState state)
        {
            return state == null
                ? default(LoopTurnBack)
                : new LoopTurnBack(state.loopReplayOffsetSeconds, state.loopTurnBackBodies);
        }

        /// <summary>
        /// Environments that keep a body-fixed stretch on its ground: the same four the
        /// scheduler's rotation rule reads (MissionPeriodicity.IsRotationConstrainingEnvironment):
        /// surface (mobile or stationary), atmospheric, and an airless-body Approach pass. Pure.
        /// </summary>
        internal static bool IsSurfaceCoupledEnvironment(SegmentEnvironment env)
        {
            return env == SegmentEnvironment.Atmospheric
                || env == SegmentEnvironment.SurfaceMobile
                || env == SegmentEnvironment.SurfaceStationary
                || env == SegmentEnvironment.Approach;
        }

        /// <summary>A re-aim window carries no sections; its recorded data is its inner trajectory's.</summary>
        internal static IPlaybackTrajectory UnwrapForTurnBack(IPlaybackTrajectory traj)
        {
            int guard = 0;
            while (traj is Parsek.Reaim.ReaimedTrajectory window && window.Inner != null && guard++ < 8)
                traj = window.Inner;
            return traj;
        }

        /// <summary>
        /// Adds to <paramref name="into"/> every body <paramref name="traj"/> is surface-coupled
        /// to: the body of each surface, atmospheric or Approach section (its body-fixed frames,
        /// its frames, or its checkpoints name it), the body it ended Landed, Splashed or
        /// Destroyed on, and, for a trajectory with points but no sections (nothing classifies
        /// them), every body its points name. Conservative: an unknown reads as coupled. Pure.
        /// </summary>
        internal static void CollectSurfaceCoupledBodies(IPlaybackTrajectory traj, HashSet<string> into)
        {
            traj = UnwrapForTurnBack(traj);
            if (traj == null || into == null)
                return;

            List<TrackSection> sections = traj.TrackSections;
            if (sections != null && sections.Count > 0)
            {
                for (int s = 0; s < sections.Count; s++)
                {
                    TrackSection section = sections[s];
                    if (!IsSurfaceCoupledEnvironment(section.environment))
                        continue;
                    AddFrameBodies(section.bodyFixedFrames, into);
                    AddFrameBodies(section.frames, into);
                    if (section.checkpoints != null)
                        for (int c = 0; c < section.checkpoints.Count; c++)
                            AddBody(section.checkpoints[c].bodyName, into);
                }
            }
            else if (traj.Points != null)
            {
                for (int p = 0; p < traj.Points.Count; p++)
                    AddBody(traj.Points[p].bodyName, into);
            }

            TerminalState? terminal = traj.TerminalStateValue;
            if (terminal == TerminalState.Landed
                || terminal == TerminalState.Splashed
                || terminal == TerminalState.Destroyed)
            {
                AddBody(traj.EndpointBodyName, into);
                if (traj.SurfacePos.HasValue)
                    AddBody(traj.SurfacePos.Value.body, into);
                if (string.IsNullOrEmpty(traj.EndpointBodyName)
                    && traj.Points != null && traj.Points.Count > 0)
                    AddBody(traj.Points[traj.Points.Count - 1].bodyName, into);
            }
        }

        // A section's frames are single-body in practice; reading the first and the last keeps
        // the scan O(sections) and still catches a boundary sample on the other side.
        private static void AddFrameBodies(List<TrajectoryPoint> frames, HashSet<string> into)
        {
            if (frames == null || frames.Count == 0)
                return;
            AddBody(frames[0].bodyName, into);
            AddBody(frames[frames.Count - 1].bodyName, into);
        }

        private static void AddBody(string bodyName, HashSet<string> into)
        {
            if (!string.IsNullOrEmpty(bodyName))
                into.Add(bodyName);
        }

        /// <summary>
        /// The committed indices that loop together with <paramref name="index"/>: the members
        /// of its loop unit (a mission loop, the scheduler's included set), or the recording
        /// alone for a standalone (Recordings-tab) loop; plus every loop-synced debris riding one
        /// of them. A loop-synced debris resolves through its parent, so a parent and its debris
        /// always read the same set (a debris that crashes on a body keeps the parent's stretches
        /// near it on the ground too, and the separation point stays shared). Pure.
        /// </summary>
        internal static void CollectLoopReplayedSet(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units, List<int> into)
        {
            CollectLoopReplayedSet(index, trajectories, units, into, null);
        }

        /// <summary>
        /// <see cref="CollectLoopReplayedSet(int, IReadOnlyList{IPlaybackTrajectory}, LoopUnitSet, List{int})"/>
        /// with the loop-synced children read from <paramref name="childrenByParent"/> (parent
        /// index -> the indices whose LoopSyncParentIdx names it, built over the same list) instead
        /// of a scan of the whole list. Null scans. Pure.
        /// </summary>
        internal static void CollectLoopReplayedSet(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units, List<int> into,
            Dictionary<int, List<int>> childrenByParent)
        {
            if (into == null)
                return;
            into.Clear();
            if (trajectories == null || index < 0 || index >= trajectories.Count)
                return;

            int root = index;
            IPlaybackTrajectory self = trajectories[index];
            if (self != null && self.LoopSyncParentIdx >= 0 && self.LoopSyncParentIdx < trajectories.Count)
                root = self.LoopSyncParentIdx;

            if (units != null && units.TryGetUnitForMember(root, out LoopUnit unit)
                && unit.MemberIndices != null && unit.MemberIndices.Length > 0)
            {
                for (int m = 0; m < unit.MemberIndices.Length; m++)
                {
                    int idx = unit.MemberIndices[m];
                    if (idx >= 0 && idx < trajectories.Count && !into.Contains(idx))
                        into.Add(idx);
                }
                if (!into.Contains(root))
                    into.Add(root);
            }
            else
            {
                into.Add(root);
            }

            int baseCount = into.Count;
            if (childrenByParent != null)
            {
                for (int k = 0; k < baseCount; k++)
                {
                    if (!childrenByParent.TryGetValue(into[k], out List<int> children))
                        continue;
                    for (int c = 0; c < children.Count; c++)
                        if (!into.Contains(children[c]))
                            into.Add(children[c]);
                }
                return;
            }
            for (int j = 0; j < trajectories.Count; j++)
            {
                IPlaybackTrajectory t = trajectories[j];
                if (t == null || t.LoopSyncParentIdx < 0)
                    continue;
                bool ridesMember = false;
                for (int k = 0; k < baseCount; k++)
                {
                    if (into[k] == t.LoopSyncParentIdx) { ridesMember = true; break; }
                }
                if (ridesMember && !into.Contains(j))
                    into.Add(j);
            }
        }

        /// <summary>
        /// Builds the surface-coupled body set of the replay set <paramref name="members"/>
        /// (indices into <paramref name="trajectories"/>). Pure.
        /// </summary>
        internal static LoopTurnBackBodies BuildLoopTurnBackBodies(
            IReadOnlyList<int> members, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            var coupled = new HashSet<string>(StringComparer.Ordinal);
            int count = members != null ? members.Count : 0;
            var ids = new string[count];
            var sections = new object[count];
            for (int k = 0; k < count; k++)
            {
                int idx = members[k];
                IPlaybackTrajectory t = trajectories != null && idx >= 0 && idx < trajectories.Count
                    ? UnwrapForTurnBack(trajectories[idx])
                    : null;
                ids[k] = t?.RecordingId;
                sections[k] = t?.TrackSections;
                CollectSurfaceCoupledBodies(t, coupled);
            }
            return new LoopTurnBackBodies(coupled, ids, sections);
        }

        /// <summary>
        /// Per-consumer cache of <see cref="LoopTurnBackBodies"/> by committed index, so a
        /// per-frame loop placement reads a dictionary instead of walking sections. An entry is
        /// re-validated against its replay set's ids and section lists on every read (a member
        /// that changed rebuilds it); the loop-synced children map is rebuilt once per
        /// <see cref="BeginFrame"/> on the first read. Cleared when the unit set or the list
        /// changes. Not thread-safe (main thread).
        /// </summary>
        internal sealed class LoopTurnBackBodiesCache
        {
            private IReadOnlyList<IPlaybackTrajectory> source;
            private int sourceCount = -1;
            private LoopUnitSet sourceUnits;
            private bool childrenStale = true;
            private readonly Dictionary<int, LoopTurnBackBodies> byIndex = new Dictionary<int, LoopTurnBackBodies>();
            private readonly Dictionary<int, List<int>> childrenByParent = new Dictionary<int, List<int>>();
            private readonly List<int> scratch = new List<int>();

            /// <summary>Number of cached entries (tests).</summary>
            internal int Count => byIndex.Count;

            /// <summary>Marks the loop-synced children map stale (once per playback frame).</summary>
            internal void BeginFrame()
            {
                childrenStale = true;
            }

            /// <summary>
            /// The turn-back bodies of the loop replay set <paramref name="index"/> belongs to
            /// (<see cref="CollectLoopReplayedSet(int, IReadOnlyList{IPlaybackTrajectory}, LoopUnitSet, List{int})"/>);
            /// null for an index outside the list.
            /// </summary>
            internal LoopTurnBackBodies Resolve(
                int index, IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units)
            {
                if (trajectories == null || index < 0 || index >= trajectories.Count)
                    return null;
                if (!ReferenceEquals(trajectories, source) || trajectories.Count != sourceCount
                    || !ReferenceEquals(units, sourceUnits))
                {
                    byIndex.Clear();
                    source = trajectories;
                    sourceCount = trajectories.Count;
                    sourceUnits = units;
                    childrenStale = true;
                }
                if (childrenStale)
                {
                    RebuildChildren(trajectories);
                    childrenStale = false;
                }

                CollectLoopReplayedSet(index, trajectories, units, scratch, childrenByParent);
                if (byIndex.TryGetValue(index, out LoopTurnBackBodies cached)
                    && cached.Matches(scratch, trajectories))
                    return cached;
                LoopTurnBackBodies built = BuildLoopTurnBackBodies(scratch, trajectories);
                byIndex[index] = built;
                return built;
            }

            private void RebuildChildren(IReadOnlyList<IPlaybackTrajectory> trajectories)
            {
                foreach (var list in childrenByParent.Values)
                    list.Clear();
                for (int j = 0; j < trajectories.Count; j++)
                {
                    IPlaybackTrajectory t = trajectories[j];
                    int parent = t != null ? t.LoopSyncParentIdx : -1;
                    if (parent < 0 || parent >= trajectories.Count)
                        continue;
                    if (!childrenByParent.TryGetValue(parent, out List<int> children))
                    {
                        children = new List<int>();
                        childrenByParent[parent] = children;
                    }
                    children.Add(j);
                }
            }

            internal void Clear()
            {
                byIndex.Clear();
                childrenByParent.Clear();
                source = null;
                sourceCount = -1;
                sourceUnits = null;
                childrenStale = true;
            }
        }

        /// <summary>
        /// The turn-back of a map / Tracking Station / KSC sample: a recording the sample seam
        /// mapped onto a loop clock (<paramref name="sampleUT"/> differs from
        /// <paramref name="liveUT"/>, ResolveTrackingStationSampleUT) replays with offset
        /// <c>liveUT - sampleUT</c> over its replay set's bodies; every other recording is
        /// sampled at the live UT and gets the default (nothing turned). Pure apart from the cache.
        /// </summary>
        internal static LoopTurnBack ResolveSampleLoopTurnBack(
            int index, double liveUT, double sampleUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, LoopUnitSet units,
            LoopTurnBackBodiesCache cache)
        {
            double offset = liveUT - sampleUT;
            if (cache == null || !IsUsableTurnBackOffset(offset))
                return default(LoopTurnBack);
            LoopTurnBackBodies bodies = cache.Resolve(index, trajectories, units);
            return bodies == null ? default(LoopTurnBack) : new LoopTurnBack(offset, bodies);
        }

        /// <summary>
        /// The turn-back angle in degrees within [0, 360) for <paramref name="shiftSeconds"/> of
        /// a body turning once per <paramref name="rotationPeriodSeconds"/>; NaN for a degenerate
        /// period. For logs and tests. Pure.
        /// </summary>
        internal static double LoopTurnBackDegrees(double shiftSeconds, double rotationPeriodSeconds)
        {
            if (double.IsNaN(rotationPeriodSeconds) || double.IsInfinity(rotationPeriodSeconds)
                || Math.Abs(rotationPeriodSeconds) <= double.Epsilon
                || double.IsNaN(shiftSeconds) || double.IsInfinity(shiftSeconds))
                return double.NaN;
            double deg = (shiftSeconds * 360.0 / rotationPeriodSeconds) % 360.0;
            if (deg < 0.0) deg += 360.0;
            return deg;
        }

        private struct LoopTurnBackLog
        {
            public string Surface;
            public string RecordingId;
            public string BodyName;
            public double ShiftSeconds;
            public double Degrees;
        }

        private static readonly Func<LoopTurnBackLog, string> LoopTurnBackFormatter = FormatLoopTurnBackLine;

        internal static string FormatLoopTurnBackLine(string surface, string recordingId, string bodyName,
            double shiftSeconds, double degrees)
        {
            return FormatLoopTurnBackLine(new LoopTurnBackLog
            {
                Surface = surface,
                RecordingId = recordingId,
                BodyName = bodyName,
                ShiftSeconds = shiftSeconds,
                Degrees = degrees,
            });
        }

        private static string FormatLoopTurnBackLine(LoopTurnBackLog s)
        {
            var ic = CultureInfo.InvariantCulture;
            return "Loop turn-back: rec=" + (s.RecordingId ?? "(none)")
                + " body=" + (s.BodyName ?? "(none)")
                + " surface=" + (s.Surface ?? "?")
                + " shiftSeconds=" + s.ShiftSeconds.ToString("F1", ic)
                + " deg=" + s.Degrees.ToString("F1", ic)
                + " (orbit-only body: the body-fixed stretch is drawn with its orbit)";
        }

        /// <summary>
        /// One Verbose line (rate-limited per surface, recording and body) when a loop placement
        /// turns a body-fixed stretch back: the recording, the body, the shift in seconds and in
        /// degrees. The composed keys are cached on <paramref name="bodies"/> (bounded by its
        /// members x bodies x surfaces), so a call that does not emit allocates nothing after the
        /// first per triple. No-op for a null set.
        /// </summary>
        internal static void LogLoopTurnBackApplied(LoopTurnBackBodies bodies,
            string surface, string recordingId, string bodyName, double shiftSeconds, double degrees)
        {
            if (bodies == null || !ParsekLog.IsVerboseEnabled)
                return;
            ParsekLog.VerboseRateLimitedComposed("Playback",
                bodies.LogKey(surface, recordingId, bodyName),
                new LoopTurnBackLog
                {
                    Surface = surface,
                    RecordingId = recordingId,
                    BodyName = bodyName,
                    ShiftSeconds = shiftSeconds,
                    Degrees = degrees,
                },
                LoopTurnBackFormatter,
                5.0);
        }
    }
}
