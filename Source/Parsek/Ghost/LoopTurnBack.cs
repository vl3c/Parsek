using System;
using System.Collections.Generic;

namespace Parsek
{
    // The loop turn-back's data types (owner ruling 2026-12-09, "Burn stays with its orbit";
    // todo LOOP-BODY-FIXED-PHASE-MISMATCH). The decisions that read the replay set (loop units,
    // sections, endings) live in GhostPlaybackLogic.LoopTurnBack.cs; these types name no
    // playback type, so the ghost state and every surface can hold them without depending on
    // GhostPlaybackLogic.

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

        /// <summary>A re-aim window carries no sections; its recorded data is its inner
        /// trajectory's. Pure.</summary>
        internal static IPlaybackTrajectory Unwrap(IPlaybackTrajectory traj)
        {
            int guard = 0;
            while (traj is Parsek.Reaim.ReaimedTrajectory window && window.Inner != null && guard++ < 8)
                traj = window.Inner;
            return traj;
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
                IPlaybackTrajectory t = Unwrap(trajectories[idx]);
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

        /// <summary>Below this replay offset no turn-back applies (float dust).</summary>
        internal const double MinSeconds = 1e-3;

        /// <summary>True for a finite offset of at least <see cref="MinSeconds"/>. Pure.</summary>
        internal static bool IsUsableOffset(double offsetSeconds)
        {
            return !double.IsNaN(offsetSeconds) && !double.IsInfinity(offsetSeconds)
                && Math.Abs(offsetSeconds) >= MinSeconds;
        }

        /// <summary>
        /// The longitude shift for an Absolute body-fixed point on <paramref name="bodyName"/>
        /// drawn by a loop: the whole replay offset when the body is orbit-only for the replay
        /// set, otherwise the phasing knob's shift (today's rule). The two never add: the knob
        /// shift is the part of the replay offset the knob moved past the schedule's
        /// rotation-aligned time (<c>knob = (live - launch) - (loopUT - spanStart)</c>, so
        /// <c>offset = live - loopUT = knob + (launch - spanStart)</c>). Identity (the knob
        /// shift) for a null set, an offset under <see cref="MinSeconds"/> or a body that is
        /// not orbit-only. Pure.
        /// </summary>
        internal static double ResolveShiftSeconds(
            string bodyName, double knobShiftSeconds, double loopReplayOffsetSeconds,
            LoopTurnBackBodies bodies)
        {
            if (bodies == null || !IsUsableOffset(loopReplayOffsetSeconds))
                return knobShiftSeconds;
            return bodies.IsOrbitOnly(bodyName) ? loopReplayOffsetSeconds : knobShiftSeconds;
        }

        /// <summary>True when some body-fixed point could be turned back. Pure.</summary>
        internal bool IsActive => Bodies != null && IsUsableOffset(ReplayOffsetSeconds);

        /// <summary>
        /// The longitude shift (the <see cref="TrajectoryMath.FrameTransform.ShiftLongitudeDegrees"/>
        /// argument) for an Absolute body-fixed point on <paramref name="bodyName"/>
        /// (<see cref="ResolveShiftSeconds"/>). Pure.
        /// </summary>
        internal double ShiftFor(string bodyName, double knobShiftSeconds)
        {
            return ResolveShiftSeconds(bodyName, knobShiftSeconds, ReplayOffsetSeconds, Bodies);
        }

        /// <summary>
        /// The turn-back alone (no knob): the replay offset for an orbit-only body, else 0.
        /// For placements the phasing knob never shifted (checkpoint frames, a tail's
        /// continuity anchor), so knob loops keep today's behaviour there. Pure.
        /// </summary>
        internal double TurnBackOnlyFor(string bodyName)
        {
            return ResolveShiftSeconds(bodyName, 0.0, ReplayOffsetSeconds, Bodies);
        }
    }

    /// <summary>
    /// Per-consumer cache of <see cref="LoopTurnBackBodies"/> by committed index, so a
    /// per-frame loop placement reads a dictionary instead of walking sections; read through
    /// <c>GhostPlaybackLogic.ResolveLoopTurnBackBodies</c>, which owns the replay-set rule.
    /// The loop-synced children map is rebuilt once per <see cref="BeginFrame"/> on the first
    /// read. Cleared when the unit set or the list changes. Not thread-safe (main thread).
    /// </summary>
    internal sealed class LoopTurnBackBodiesCache
    {
        private IReadOnlyList<IPlaybackTrajectory> source;
        private int sourceCount = -1;
        private object sourceUnits;
        private bool childrenStale = true;
        private readonly Dictionary<int, LoopTurnBackBodies> byIndex = new Dictionary<int, LoopTurnBackBodies>();
        private readonly Dictionary<int, List<int>> childrenByParent = new Dictionary<int, List<int>>();
        private readonly List<int> scratch = new List<int>();

        /// <summary>The replay-set scratch list the resolver fills.</summary>
        internal List<int> Scratch => scratch;

        /// <summary>Marks the loop-synced children map stale (once per playback frame).</summary>
        internal void BeginFrame()
        {
            childrenStale = true;
        }

        /// <summary>Clears every entry when the list (reference or count) or the unit set
        /// (reference) differs from the last read.</summary>
        internal void Validate(IReadOnlyList<IPlaybackTrajectory> trajectories, object units)
        {
            if (!ReferenceEquals(trajectories, source) || (trajectories?.Count ?? -1) != sourceCount
                || !ReferenceEquals(units, sourceUnits))
            {
                byIndex.Clear();
                source = trajectories;
                sourceCount = trajectories?.Count ?? -1;
                sourceUnits = units;
                childrenStale = true;
            }
        }

        /// <summary>Parent index -> the indices whose LoopSyncParentIdx names it, rebuilt on
        /// the first read after <see cref="BeginFrame"/>.</summary>
        internal Dictionary<int, List<int>> ChildrenByParent(IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            if (childrenStale && trajectories != null)
            {
                RebuildChildren(trajectories);
                childrenStale = false;
            }
            return childrenByParent;
        }

        internal bool TryGet(int index, out LoopTurnBackBodies bodies) => byIndex.TryGetValue(index, out bodies);

        internal void Store(int index, LoopTurnBackBodies bodies) => byIndex[index] = bodies;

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
}
