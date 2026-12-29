using System.Collections.Generic;

namespace Parsek
{
    // The older launches of a falling loop member, on a unit whose cycles are not uniform. The newest launch is the
    // recording's one map vessel (vesselsByRecordingIndex); each older one still under way has a per-instance vessel
    // of its own (overlapInstanceVessels, keyed by its launch), so an owner ruling holds on the map too: a looped ship
    // is always drawn (docs/dev/route-and-loop-rules.md). Which launches there are is
    // GhostPlaybackLogic.CollectOlderLaunches; a uniform unit's copies are EnsureOverlapInstances'.
    internal static partial class GhostMapPresence
    {
        /// <summary>
        /// The launches of row <paramref name="recIdx"/> before its newest one that are under way, newest first, with
        /// the recorded moment each one's icon or marker stands at. False, and an empty buffer, when there is none,
        /// and for a row the map hides: its playback tick is off, or a running Re-Fly replaces it.
        /// </summary>
        internal static bool TryGetOlderLaunchHeadUTs(
            Recording rec, int recIdx, GhostPlaybackLogic.LoopUnitSet loopUnits, double currentUT,
            List<(long cycle, double headUT)> outBuffer)
        {
            outBuffer.Clear();
            if (!MayDrawOlderLaunches(rec, recIdx, loopUnits, out GhostPlaybackLogic.LoopUnit unit))
                return false;
            GhostPlaybackLogic.CollectOlderLaunches(
                loopUnits, unit, recIdx, unit.MemberStartUT(recIdx, rec.StartUT), unit.MemberEndUT(recIdx, rec.EndUT),
                currentUT, outBuffer);
            return outBuffer.Count > 0;
        }

        // Whether the row is one whose older launches the map draws at all, with its unit. The cheap question of
        // the sweep: it answers no for nearly every row, every frame.
        private static bool MayDrawOlderLaunches(
            Recording rec, int recIdx, GhostPlaybackLogic.LoopUnitSet loopUnits, out GhostPlaybackLogic.LoopUnit unit)
        {
            unit = default(GhostPlaybackLogic.LoopUnit);
            return rec != null && loopUnits != null && loopUnits.DrawsFallCopies
                && loopUnits.TryGetUnitForMember(recIdx, out unit)
                && GhostPlaybackLogic.DrawsOlderLaunches(unit, recIdx, unit.MemberEndUT(recIdx, rec.EndUT))
                && !IsMapPresenceHiddenByPlaybackToggle(rec) && !IsSuppressedByActiveSession(recIdx);
        }

        /// <summary>The recorded moment launch <paramref name="cycle"/> is at, when it is an older one that is under way;
        /// NaN otherwise.</summary>
        private static double ResolveOlderLaunchSampleUT(
            Recording rec, int recIdx, long cycle, double liveUT, GhostPlaybackLogic.LoopUnitSet units)
        {
            var heads = new List<(long cycle, double headUT)>();
            TryGetOlderLaunchHeadUTs(rec, recIdx, units, liveUT, heads);
            for (int i = 0; i < heads.Count; i++)
                if (heads[i].cycle == cycle)
                    return heads[i].headUT;
            return double.NaN;
        }

        /// <summary>
        /// One row's turn of the overlap sweep when it draws older launches: creates the missing map vessels (newest
        /// launch first, within the frame's spawn budget), keeps the live ones on their own orbits and removes those
        /// whose launch has ended or fallen past the cap. A launch whose recording has no orbit at its moment (a
        /// descent through air) has a marker and no vessel, and takes nothing of the budget. Returns true while any
        /// launch is under way, so that the sweep's reaper spares the row; false hands every leftover to it.
        ///
        /// <para>High warp never collapses these to one vessel: each stands on a tail that lasts many launches. While a
        /// sweep spans a launch, the vessel of an ended launch is moved to a new one instead of being destroyed beside
        /// a create, for the reason <see cref="ShouldCollapseOverlapToSingleInstance"/> names.</para>
        /// </summary>
        private static bool TryEnsureOlderLaunchInstances(
            int recIdx, Recording rec, double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
            ref int frameSpawnCount, float warpRate, double sweepGameSeconds)
        {
            if (!MayDrawOlderLaunches(rec, recIdx, loopUnits, out GhostPlaybackLogic.LoopUnit unit))
                return false;
            var heads = new List<(long cycle, double headUT)>();
            long newest = GhostPlaybackLogic.CollectOlderLaunches(
                loopUnits, unit, recIdx, unit.MemberStartUT(recIdx, rec.StartUT), unit.MemberEndUT(recIdx, rec.EndUT),
                currentUT, heads);
            if (heads.Count == 0)
                return false;

            var existing = new List<long>();
            foreach (var kvp in overlapInstanceVessels)
                if (kvp.Key.recIdx == recIdx)
                    existing.Add(kvp.Key.cycle);
            GhostPlaybackLogic.DecideOlderLaunchChanges(
                existing, heads, out List<(long cycle, double headUT)> missing, out List<long> over);

            // The live vessel this row stands for is docked to: no ghost beside it (EnsureOverlapInstances).
            bool liveAnchor = GhostPlaybackLogic.RealVesselExistsForRecording(rec)
                && RelativeAnchorResolver.WasLiveBoundThisOrLastFrame(rec.RecordingId);
            int underWay = heads.Count;
            for (int i = 0; i < underWay; i++)
            {
                var (cycle, headUT) = heads[i];
                if (!existing.Contains(cycle))
                    continue;
                MarkCompanionInstance(recIdx, cycle, true);
                RefreshOverlapCopyOrbit(recIdx, rec, cycle, headUT, currentUT - headUT, liveAnchor,
                    ResolveCopyWindowSegments(recIdx, rec, currentUT, loopUnits, cycle));
            }

            bool moveEnded = ShouldCollapseOverlapToSingleInstance(
                warpRate, sweepGameSeconds, GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit));
            int created = 0, moved = 0, deferred = 0, noOrbit = 0;
            for (int i = 0; i < missing.Count; i++)
            {
                var (cycle, headUT) = missing[i];
                bool throttled = GhostPlaybackLogic.ShouldThrottleSpawn(frameSpawnCount, GhostPlayback.MaxSpawnsPerFrame);
                bool canMove = moveEnded && over.Count > 0;
                if (throttled && !canMove)
                {
                    deferred++;
                    continue;
                }
                // Each launch flies its own window's orbits.
                List<OrbitSegment> ownSegments = ResolveCopyWindowSegments(recIdx, rec, currentUT, loopUnits, cycle);
                if (!HasOrbitAt(rec, ownSegments, headUT))
                {
                    noOrbit++;
                    continue;
                }
                if (canMove)
                {
                    long ended = over[over.Count - 1];
                    OverlapRepointOutcome outcome = TryRepointOverlapInstance(
                        recIdx, rec, ended, cycle, headUT, currentUT - headUT, liveAnchor, ownSegments);
                    if (outcome == OverlapRepointOutcome.Repointed)
                    {
                        over.RemoveAt(over.Count - 1);
                        MarkCompanionInstance(recIdx, cycle, true);
                        moved++;
                        continue;
                    }
                    if (outcome == OverlapRepointOutcome.NoSource || throttled)
                    {
                        noOrbit += outcome == OverlapRepointOutcome.NoSource ? 1 : 0;
                        deferred += outcome == OverlapRepointOutcome.NoSource ? 0 : 1;
                        continue;
                    }
                }
                Vessel vessel = CreateOverlapInstanceVessel(
                    recIdx, rec, cycle, headUT, currentUT - headUT, out _, out _, liveAnchor, ownSegments);
                if (vessel == null)
                {
                    noOrbit++;
                    continue;
                }
                MarkCompanionInstance(recIdx, cycle, true);
                frameSpawnCount++;
                created++;
            }

            for (int i = 0; i < over.Count; i++)
                RemoveOverlapInstance(recIdx, over[i], "older-launch-over");

            LogOlderLaunches(recIdx, rec, currentUT, newest, underWay, created, moved, over.Count, deferred, noOrbit);
            return true;
        }

        /// <summary>
        /// Whether a launch of <paramref name="rec"/> stands on an orbit at <paramref name="headUT"/>: on its own
        /// window's list, or, with <paramref name="ownSegments"/> null, on the recorded one.
        /// </summary>
        private static bool HasOrbitAt(Recording rec, List<OrbitSegment> ownSegments, double headUT)
        {
            OrbitSegment? at = TrajectoryMath.FindOrbitSegmentForMapDisplay(
                ownSegments ?? ResolveMapPresenceChainSegments(rec, ResolveLiveChainTipSegments, out _, out _), headUT);
            return at.HasValue && headUT >= at.Value.startUT && headUT <= at.Value.endUT;
        }

        /// <summary>
        /// Says whether a copy flies beside the recording's own map vessel (<see cref="companionInstancePids"/>).
        /// A copy outlives an edit that changes which path drives it, so each path says it for the copies it keeps.
        /// </summary>
        private static void MarkCompanionInstance(int recIdx, long cycle, bool companion)
        {
            if (!overlapInstanceVessels.TryGetValue((recIdx, cycle), out Vessel vessel) || ReferenceEquals(vessel, null))
                return;
            if (companion)
                companionInstancePids.Add(vessel.persistentId);
            else
                companionInstancePids.Remove(vessel.persistentId);
        }

        /// <summary>
        /// True when an older launch of row <paramref name="recIdx"/> has a map vessel of its own that replays at loop
        /// shift <paramref name="shift"/>: the launch the row's own vessel drew at that shift is still on the map.
        /// </summary>
        internal static bool AnOlderLaunchReplaysAtShift(int recIdx, double shift)
        {
            foreach (var kvp in overlapInstanceVessels)
                if (kvp.Key.recIdx == recIdx && !ReferenceEquals(kvp.Value, null)
                    && ghostOrbitEpochShift.TryGetValue(kvp.Value.persistentId, out double own)
                    && System.Math.Abs(own - shift) <= OverlapShiftRefreshToleranceSeconds)
                    return true;
            return false;
        }

        private static void LogOlderLaunches(
            int recIdx, Recording rec, double currentUT, long newest,
            int underWay, int created, int moved, int removed, int deferred, int noOrbit)
        {
            if (!ParsekLog.WritesVerbose)
                return;
            // A change prints under a key of its own, so the standing line cannot swallow it.
            bool changed = created + moved + removed > 0;
            ParsekLog.VerboseRateLimited(Tag,
                (changed ? "older-launches-changed-" : "older-launches-") + recIdx.ToString(ic),
                string.Format(ic,
                    "Older launches on the map: rec=#{0} \"{1}\" newest={2} underWay={3} live={4} created={5} moved={6} " +
                    "removed={7} deferred={8} noOrbit={9} UT={10:F1}",
                    recIdx, rec.VesselName ?? "(null)", newest, underWay, GetOverlapInstanceCount(recIdx),
                    created, moved, removed, deferred, noOrbit, currentUT),
                changed ? 1.0 : 10.0);
        }
    }
}
