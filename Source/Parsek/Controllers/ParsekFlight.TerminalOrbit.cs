using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    public partial class ParsekFlight
    {
        internal struct TerminalOrbitMetadataSnapshot
        {
            public string body;
            public double inclination;
            public double eccentricity;
            public double semiMajorAxis;
            public double lan;
            public double argumentOfPeriapsis;
            public double meanAnomalyAtEpoch;
            public double epoch;

            public bool HasMetadata => !string.IsNullOrEmpty(body);
        }

        private static TerminalOrbitMetadataSnapshot CaptureTerminalOrbitMetadataSnapshot(Recording rec)
        {
            if (rec == null)
                return default(TerminalOrbitMetadataSnapshot);

            return new TerminalOrbitMetadataSnapshot
            {
                body = rec.TerminalOrbitBody,
                inclination = rec.TerminalOrbitInclination,
                eccentricity = rec.TerminalOrbitEccentricity,
                semiMajorAxis = rec.TerminalOrbitSemiMajorAxis,
                lan = rec.TerminalOrbitLAN,
                argumentOfPeriapsis = rec.TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = rec.TerminalOrbitMeanAnomalyAtEpoch,
                epoch = rec.TerminalOrbitEpoch
            };
        }

        /// <summary>
        /// True when a terminal orbit tuple differs between two snapshots (body, or any element
        /// compared exactly): the write between them changed the stored orbit.
        /// </summary>
        internal static bool TerminalOrbitTupleChanged(
            TerminalOrbitMetadataSnapshot before, TerminalOrbitMetadataSnapshot after)
        {
            return !string.Equals(before.body, after.body, StringComparison.Ordinal)
                || !before.inclination.Equals(after.inclination)
                || !before.eccentricity.Equals(after.eccentricity)
                || !before.semiMajorAxis.Equals(after.semiMajorAxis)
                || !before.lan.Equals(after.lan)
                || !before.argumentOfPeriapsis.Equals(after.argumentOfPeriapsis)
                || !before.meanAnomalyAtEpoch.Equals(after.meanAnomalyAtEpoch)
                || !before.epoch.Equals(after.epoch);
        }

        /// <summary>
        /// Removes zero-point leaf recordings from the tree (#173). These empty leaves have no
        /// trajectory data, no orbit segments, and no surface position. They can be same-frame
        /// debris fragments or transient placeholders left behind by split/finalize edge cases.
        /// </summary>
        internal static void PruneZeroPointLeaves(RecordingTree tree)
        {
            ClearStaleReFlyHandOverIfProvisionalValidates(tree, "PruneZeroPointLeaves");

            var toPrune = CollectZeroPointLeafIds(tree);
            if (toPrune == null || toPrune.Count == 0)
                return;

            PruneLeafRecordings(
                tree,
                toPrune,
                "PruneZeroPointLeaves",
                "zero-point leaf recording(s)");
        }

        /// <summary>
        /// Drops a stale Re-Fly hand-over note when the marker's own provisional is
        /// alive in this tree AND validates as a supersede target.
        /// <para>
        /// <c>TryTake</c>'s session gate cannot see an F9 that re-arms a marker with the
        /// SAME SessionId, so a note describing a pre-quickload object could otherwise
        /// be adopted as this session's conclusion. A prune pass finding the recording
        /// alive and validating is proof the note is stale.
        /// </para>
        /// <para>
        /// This proof used to be an emergent SIDE EFFECT of the in-loop keep-guard: it
        /// only fired when the provisional was first COLLECTED as a zero-point leaf.
        /// Once <see cref="IsZeroPointLeaf"/> learned to count playable sections, a
        /// section-authoritative provisional stopped being collected at all — the right
        /// outcome for the prune, but it silently took the staleness proof with it and
        /// let a stale note survive. The proof never actually depended on collection,
        /// only on "alive and validating", so it is now its own explicit step that runs
        /// before the collect / early-return. Keep the in-loop
        /// <c>Clear</c> too: it is idempotent and covers the guard path directly.
        /// </para>
        /// </summary>
        private static void ClearStaleReFlyHandOverIfProvisionalValidates(
            RecordingTree tree, string logTag)
        {
            if (tree == null || tree.Recordings == null)
                return;

            var marker = ResolveActiveReFlySessionMarkerForPrune();
            if (marker == null || string.IsNullOrEmpty(marker.ActiveReFlyRecordingId))
                return;

            Recording provisional;
            if (!tree.Recordings.TryGetValue(marker.ActiveReFlyRecordingId, out provisional)
                || provisional == null)
                return;

            // The merge's own predicate (walks an EVA / switch continuation), so
            // "alive and validating" means what the conclusion will decide.
            string ignoredReason;
            if (!SupersedeCommit.ValidateReFlySessionSupersedeSource(
                    provisional, tree, marker, out ignoredReason, out _, out _))
                return;

            ReFlyProvisionalRetirement.Clear("provisional-alive-and-validating:" + logTag);
        }

        internal static void PruneSinglePointDebrisLeaves(RecordingTree tree)
        {
            ClearStaleReFlyHandOverIfProvisionalValidates(
                tree, "PruneSinglePointDebrisLeaves");

            var toPrune = CollectSinglePointDebrisLeafIds(tree);
            if (toPrune == null || toPrune.Count == 0)
                return;

            // Same-frame breakup debris can die inside the coalescing window and only retain
            // the split seed point. These stubs are non-playable, fail the data-health
            // contract, and never contribute a meaningful ghost or spawn path. #447 widened
            // this beyond Destroyed, but only for debris that has already fully ended
            // (the set is IsTerminalSinglePointDebrisStubState: Landed / Splashed /
            // Destroyed / Recovered / Disassembled). Scene-exit commits can still
            // produce one-point SubOrbital / Orbiting debris leaves; keep those for
            // diagnosis instead of silently deleting non-terminal recordings.

            // Terminal-state breakdown for the summary log (#447 follow-up): aggregate before
            // PruneLeafRecordings removes the recordings from the tree.
            var breakdown = new Dictionary<TerminalState, int>();
            for (int i = 0; i < toPrune.Count; i++)
            {
                if (!tree.Recordings.TryGetValue(toPrune[i], out var rec) || rec == null) continue;
                var state = rec.TerminalStateValue.Value;
                breakdown[state] = (breakdown.TryGetValue(state, out var n) ? n : 0) + 1;
            }
            string summarySuffix = FormatTerminalStateBreakdown(breakdown);

            PruneLeafRecordings(
                tree,
                toPrune,
                "PruneSinglePointDebrisLeaves",
                "single-point debris stub(s)",
                summarySuffix);
        }

        // #447 follow-up: render a "(Landed=2, Destroyed=1)" suffix for the prune summary
        // log. Returns empty string when nothing to break out.
        internal static string FormatTerminalStateBreakdown(
            Dictionary<TerminalState, int> breakdown)
        {
            if (breakdown == null || breakdown.Count == 0)
                return string.Empty;
            var parts = new List<string>();
            // Iterate enum values in their declared order so the suffix is deterministic
            // regardless of dictionary insertion order.
            foreach (TerminalState state in Enum.GetValues(typeof(TerminalState)))
            {
                if (breakdown.TryGetValue(state, out var count) && count > 0)
                    parts.Add($"{state}={count}");
            }
            return parts.Count == 0 ? string.Empty : " (" + string.Join(", ", parts) + ")";
        }

        private static void PruneLeafRecordings(
            RecordingTree tree,
            List<string> toPrune,
            string logTag,
            string description,
            string summarySuffix = null)
        {
            // REFLY-CONCLUSION-SKIPS-APPENDRELATIONS: the live Re-Fly session's
            // provisional is a leaf whose durable marker names it by id. Deleting
            // it here behind the session's back is what turned a designed,
            // grep-stable refusal into a WARN cascade plus a cross-load zombie
            // sweep (S4.2's first flight, 2026-08-11). Two cases, decided by the
            // pure ReFlyConclusionRoute.ClassifyProvisionalPrune:
            //   - the provisional would validate as a supersede target: KEEP it,
            //     the session's own conclusion owns its fate;
            //   - it would not: prune exactly as before, but hand the object to
            //     ReFlyProvisionalRetirement so MergeDialog.TryCommitReFlySupersede
            //     can conclude through SupersedeCommit.AppendRelations' named
            //     refusal in-session instead of leaving a zombie marker behind.
            var reFlyMarker = ResolveActiveReFlySessionMarkerForPrune();
            int keptProvisional = 0;
            int retiredProvisional = 0;

            for (int i = 0; i < toPrune.Count; i++)
            {
                string id = toPrune[i];

                Recording candidate;
                tree.Recordings.TryGetValue(id, out candidate);
                // Identity first, payload second: ValidateSupersedeTarget walks
                // TrackSections, and only the one id the marker names can ever
                // change this loop's behaviour.
                if (candidate != null
                    && ReFlyConclusionRoute.ClassifyProvisionalPrune(reFlyMarker, id, false)
                        != ReFlyProvisionalPruneAction.NotTheProvisional)
                {
                    string ignoredReason;
                    var action = ReFlyConclusionRoute.ClassifyProvisionalPrune(
                        reFlyMarker,
                        id,
                        SupersedeCommit.ValidateSupersedeTarget(candidate, out ignoredReason));

                    if (action == ReFlyProvisionalPruneAction.KeepOwesSupersede)
                    {
                        keptProvisional++;
                        // Any note from an earlier prune of this same id is now
                        // provably stale: the recording is alive and validating,
                        // so the conclusion must resolve it normally, never adopt
                        // a hand-over describing a pre-quickload object.
                        ReFlyProvisionalRetirement.Clear("provisional-kept-owes-supersede");
                        ParsekLog.Info("Flight",
                            $"{logTag}: keeping active Re-Fly provisional rec={id} " +
                            $"sess={reFlyMarker.SessionId ?? "<no-id>"} " +
                            "outcome=refly-provisional-prune-kept reason=owes-supersede " +
                            "— it validates as a supersede target, so the session's own " +
                            "conclusion decides its fate, not this hygiene pass");
                        continue;
                    }

                    if (action == ReFlyProvisionalPruneAction.RetireEmpty)
                    {
                        retiredProvisional++;
                        ReFlyProvisionalRetirement.Note(reFlyMarker, candidate, logTag);
                        ParsekLog.Info("ReFlySession",
                            $"outcome=retired-empty-provisional rec={id} " +
                            $"sess={reFlyMarker.SessionId ?? "<no-id>"} " +
                            $"origin={reFlyMarker.OriginChildRecordingId ?? "<none>"} " +
                            $"prune={logTag} — the session's provisional carries no payload " +
                            "the merge could accept; handing it to the conclusion so it " +
                            "concludes in-session instead of leaving a zombie marker");
                    }
                }

                tree.Recordings.Remove(id);

                // Remove from parent branch point's children list
                for (int b = 0; b < tree.BranchPoints.Count; b++)
                {
                    tree.BranchPoints[b].ChildRecordingIds.Remove(id);
                }
            }

            int removedCount = toPrune.Count - keptProvisional;

            // Clean up branch points with no remaining children
            int prunedBPs = 0;
            for (int b = tree.BranchPoints.Count - 1; b >= 0; b--)
            {
                if (tree.BranchPoints[b].ChildRecordingIds.Count == 0)
                {
                    // Clear the parent recording's ChildBranchPointId reference
                    string bpId = tree.BranchPoints[b].Id;
                    foreach (var kvp in tree.Recordings)
                    {
                        if (kvp.Value.ChildBranchPointId == bpId)
                            kvp.Value.ChildBranchPointId = null;
                    }
                    tree.BranchPoints.RemoveAt(b);
                    prunedBPs++;
                }
            }

            ParsekLog.Info("Flight",
                $"{logTag}: removed {removedCount} {description}" +
                (string.IsNullOrEmpty(summarySuffix) ? "" : summarySuffix) +
                (prunedBPs > 0 ? $" and {prunedBPs} empty branch point(s)" : "") +
                $" from tree '{tree.TreeName}'" +
                (keptProvisional > 0 || retiredProvisional > 0
                    ? $" (reFlyProvisionalKept={keptProvisional} " +
                      $"reFlyProvisionalRetired={retiredProvisional})"
                    : string.Empty));
        }

        /// <summary>
        /// Resolves the live Re-Fly session marker for the prune guard, tolerating
        /// the no-scenario case (unit tests, non-flight callers). ReferenceEquals
        /// bypasses Unity's Object == null override so a plain-CLR test scenario
        /// still resolves.
        /// </summary>
        private static ReFlySessionMarker ResolveActiveReFlySessionMarkerForPrune()
        {
            var scenario = ParsekScenario.Instance;
            if (object.ReferenceEquals(null, scenario))
                return null;
            return scenario.ActiveReFlySessionMarker;
        }

        /// <summary>
        /// Pure static helper: collects IDs of empty leaf recordings with no playback data.
        /// A leaf has no ChildBranchPointId and zero points + zero orbit segments + no surface pos.
        /// </summary>
        internal static List<string> CollectZeroPointLeafIds(RecordingTree tree)
        {
            List<string> result = null;
            foreach (var kvp in tree.Recordings)
            {
                var rec = kvp.Value;
                if (IsZeroPointLeaf(rec))
                {
                    if (result == null) result = new List<string>();
                    result.Add(kvp.Key);
                }
            }
            return result;
        }

        internal static List<string> CollectSinglePointDebrisLeafIds(RecordingTree tree)
        {
            List<string> result = null;
            foreach (var kvp in tree.Recordings)
            {
                if (kvp.Key == tree.RootRecordingId || kvp.Key == tree.ActiveRecordingId)
                    continue;

                var rec = kvp.Value;
                if (IsSinglePointDebrisLeaf(rec))
                {
                    if (result == null) result = new List<string>();
                    result.Add(kvp.Key);
                }
            }
            return result;
        }

        /// <summary>
        /// Returns true if a recording is a leaf with no playback data (zero points,
        /// no orbit segments, no playable track section, no surface position).
        /// <para>
        /// The playable-section term closes the section-blind half of the documented
        /// divergence against <c>SupersedeCommit.HasPlayableSupersedePayload</c>: a
        /// section-authoritative recording (its trajectory lives in
        /// <c>TrackSection.frames</c> / <c>checkpoints</c> / <c>bodyFixedFrames</c>
        /// rather than the flat <c>Points</c> list) is renderable payload the merge
        /// predicate accepts, so judging it empty here would prune a recording the
        /// merge would keep. Payload is tested with the SAME per-section notion the
        /// merge uses
        /// (<see cref="PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload"/>)
        /// — one shared definition, not a third one.
        /// </para>
        /// <para>
        /// That shared notion CHANGED when
        /// BODYFIXEDFRAMES-INVISIBLE-TO-BOTH-EMPTINESS-PREDICATES was fixed: a
        /// parent-anchored section whose only authored surface is
        /// <c>bodyFixedFrames</c> (>= 2 samples) is now payload to the prune AND to
        /// the merge, where before it was payload to neither. Both moved together, on
        /// purpose — the invariant is that they agree, not that either stands still.
        /// </para>
        /// </summary>
        internal static bool IsZeroPointLeaf(Recording rec)
        {
            if (rec.ChildBranchPointId != null) return false; // not a leaf
            if (rec.SidecarLoadFailed) return false; // keep explicit hydration failures for later recovery/inspection
            return rec.Points.Count == 0
                && rec.OrbitSegments.Count == 0
                && !HasPlayableTrackSection(rec)
                && !rec.SurfacePos.HasValue;
        }

        /// <summary>
        /// True when any track section carries renderable payload, per the merge
        /// predicate's own per-section notion. Conservative: a null / empty section
        /// list is no payload.
        ///
        /// <para>
        /// Reads <see cref="PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload"/>,
        /// which counts a parent-anchored section's <c>bodyFixedFrames</c> primary
        /// surface (>= 2 samples) as payload alongside <c>frames</c> / <c>checkpoints</c>
        /// — BODYFIXEDFRAMES-INVISIBLE-TO-BOTH-EMPTINESS-PREDICATES. The merge's
        /// <c>SupersedeCommit.HasPlayableSupersedePayload</c> reads the SAME predicate,
        /// so prune and merge continue to agree on sections.
        /// </para>
        /// </summary>
        private static bool HasPlayableTrackSection(Recording rec)
        {
            if (rec.TrackSections == null) return false;
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                if (PlaybackTrajectoryBoundsResolver.HasAuthoredRenderablePayload(rec.TrackSections[i]))
                    return true;
            }
            return false;
        }

        internal static bool IsSinglePointDebrisLeaf(Recording rec)
        {
            return IsSinglePointDebrisLeafForState(rec, IsTerminalSinglePointDebrisStubState);
        }

        internal static bool IsStopMetricsExemptSinglePointDebrisLeaf(Recording rec)
        {
            return IsSinglePointDebrisLeafForState(rec, IsPreservedSinglePointInFlightDebrisState);
        }

        private static bool IsSinglePointDebrisLeafForState(
            Recording rec, Func<TerminalState, bool> statePredicate)
        {
            if (rec == null || rec.ChildBranchPointId != null) return false;
            if (rec.SidecarLoadFailed) return false;
            if (!rec.IsDebris) return false;
            if (rec.Points.Count != 1) return false;
            if (!rec.TerminalStateValue.HasValue
                || !statePredicate(rec.TerminalStateValue.Value))
                return false;
            if (rec.OrbitSegments.Count > 0 || rec.SurfacePos.HasValue) return false;
            return HasOnlyMirroredSinglePointTrackSection(rec);
        }

        /// <summary>
        /// The terminal verdicts under which a ONE-SAMPLE debris leaf is a stub worth
        /// pruning: the object's story ends where that sample sits, so the single point
        /// is not a trajectory anything can play back.
        ///
        /// <para>Disassembled belongs here and is in fact the shape the EVA-construction
        /// pocket produces most often - a DroppedPart vessel picked back up shortly
        /// after it was dropped ends with one sample and nothing else.</para>
        ///
        /// <para>With <see cref="IsPreservedSinglePointInFlightDebrisState"/>
        /// (SubOrbital / Orbiting, kept because that debris is still moving and REC-002
        /// must keep seeing it) this covers seven of the nine <see cref="TerminalState"/>
        /// members. Docked and Boarded are deliberately in NEITHER set: they are join
        /// transitions, not endings - the physical object continues inside another
        /// recording - so a one-sample leaf carrying either is the junction sample and
        /// pruning it would drop the only record of the join.</para>
        /// </summary>
        private static bool IsTerminalSinglePointDebrisStubState(TerminalState state)
        {
            switch (state)
            {
                case TerminalState.Landed:
                case TerminalState.Splashed:
                case TerminalState.Destroyed:
                case TerminalState.Recovered:
                case TerminalState.Disassembled:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsPreservedSinglePointInFlightDebrisState(TerminalState state)
        {
            switch (state)
            {
                case TerminalState.SubOrbital:
                case TerminalState.Orbiting:
                    return true;
                default:
                    return false;
            }
        }

        private static bool HasOnlyMirroredSinglePointTrackSection(Recording rec)
        {
            // #447: accept section-backed single-point debris only when the section is just
            // the mirrored seed point with no checkpoints. Anything richer than that is real
            // data and must stay visible to either pruning or REC-002.
            if (rec.TrackSections == null || rec.TrackSections.Count == 0) return true;
            if (rec.TrackSections.Count > 1) return false;
            var section = rec.TrackSections[0];
            int frames = section.frames?.Count ?? 0;
            int checkpoints = section.checkpoints?.Count ?? 0;
            return checkpoints == 0
                && frames == 1
                && TrajectoryPointEquals(section.frames[0], rec.Points[0]);
        }

        private static bool TrajectoryPointEquals(TrajectoryPoint a, TrajectoryPoint b)
        {
            return a.ut == b.ut
                && a.latitude == b.latitude
                && a.longitude == b.longitude
                && a.altitude == b.altitude
                && a.rotation.x == b.rotation.x
                && a.rotation.y == b.rotation.y
                && a.rotation.z == b.rotation.z
                && a.rotation.w == b.rotation.w
                && a.velocity.x == b.velocity.x
                && a.velocity.y == b.velocity.y
                && a.velocity.z == b.velocity.z
                && a.bodyName == b.bodyName
                && a.funds == b.funds
                && a.science == b.science
                && a.reputation == b.reputation;
        }

        /// <summary>
        /// Captures terminal orbit parameters from a vessel's current orbit.
        /// </summary>
        internal static void CaptureTerminalOrbit(Recording rec, Vessel vessel)
        {
            if (vessel == null || vessel.orbit == null) return;

            var sit = RecordingTree.ResolveTerminalSituation(vessel, "CaptureTerminalOrbit");
            if (sit == Vessel.Situations.ORBITING || sit == Vessel.Situations.SUB_ORBITAL
                || sit == Vessel.Situations.FLYING || sit == Vessel.Situations.ESCAPING)
            {
                var orb = vessel.orbit;
                string bodyName = orb.referenceBody?.name;
                if (string.IsNullOrEmpty(bodyName))
                {
                    ParsekLog.Warn("Flight",
                        $"CaptureTerminalOrbit: skipped '{rec?.RecordingId ?? "(null)"}' " +
                        $"because orbit reference body was null (vessel='{vessel.vesselName}')");
                    return;
                }

                rec.TerminalOrbitInclination = orb.inclination;
                rec.TerminalOrbitEccentricity = orb.eccentricity;
                rec.TerminalOrbitSemiMajorAxis = orb.semiMajorAxis;
                rec.TerminalOrbitLAN = orb.LAN;
                rec.TerminalOrbitArgumentOfPeriapsis = orb.argumentOfPeriapsis;
                rec.TerminalOrbitMeanAnomalyAtEpoch = orb.meanAnomalyAtEpoch;
                rec.TerminalOrbitEpoch = orb.epoch;
                rec.TerminalOrbitBody = bodyName;
            }
        }

        private const double TerminalOrbitNumericTolerance = 1e-6;

        private static bool TerminalOrbitScalarMatches(double cachedValue, double segmentValue)
            => Math.Abs(cachedValue - segmentValue) <= TerminalOrbitNumericTolerance;

        private static bool CachedTerminalOrbitMatchesSegment(Recording rec, OrbitSegment seg)
        {
            if (rec == null || string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return false;

            return string.Equals(rec.TerminalOrbitBody, seg.bodyName, StringComparison.Ordinal)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitInclination, seg.inclination)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitEccentricity, seg.eccentricity)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitSemiMajorAxis, seg.semiMajorAxis)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitLAN, seg.longitudeOfAscendingNode)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitArgumentOfPeriapsis, seg.argumentOfPeriapsis)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitMeanAnomalyAtEpoch, seg.meanAnomalyAtEpoch)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitEpoch, seg.epoch);
        }

        /// <summary>
        /// True when the cached terminal orbit has the segment's body and shape (semi-major axis,
        /// eccentricity, inclination, node and periapsis argument) and differs from it at most in
        /// its epoch and mean anomaly: a heal of it re-dates the same orbit. The semi-major axis
        /// compares to one part in 1e9 (a re-derived heliocentric orbit moves it by millimetres).
        /// </summary>
        internal static bool CachedTerminalOrbitShapeMatchesSegment(Recording rec, OrbitSegment seg)
        {
            if (rec == null || string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return false;

            return string.Equals(rec.TerminalOrbitBody, seg.bodyName, StringComparison.Ordinal)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitInclination, seg.inclination)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitEccentricity, seg.eccentricity)
                && Math.Abs(rec.TerminalOrbitSemiMajorAxis - seg.semiMajorAxis)
                    <= Math.Max(TerminalOrbitNumericTolerance, Math.Abs(seg.semiMajorAxis) * 1e-9)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitLAN, seg.longitudeOfAscendingNode)
                && TerminalOrbitScalarMatches(rec.TerminalOrbitArgumentOfPeriapsis, seg.argumentOfPeriapsis);
        }

        /// <summary>
        /// True when the cached terminal orbit is on the segment's body, is a finite, plausible
        /// orbit, and its epoch is at or after the segment's end (a capture taken after the
        /// segment closed). Epoch 0 (never captured live) and an epoch before the segment's end
        /// stay stale and are healed.
        /// </summary>
        internal static bool CachedTerminalOrbitIsNewerThanSegment(Recording rec, OrbitSegment seg)
        {
            if (rec == null || string.IsNullOrEmpty(rec.TerminalOrbitBody))
                return false;
            if (!string.Equals(rec.TerminalOrbitBody, seg.bodyName, StringComparison.Ordinal))
                return false;
            double epoch = rec.TerminalOrbitEpoch;
            double sma = rec.TerminalOrbitSemiMajorAxis;
            double ecc = rec.TerminalOrbitEccentricity;
            if (double.IsNaN(epoch) || double.IsInfinity(epoch) || epoch <= 0.0)
                return false;
            if (double.IsNaN(sma) || double.IsInfinity(sma) || sma == 0.0)
                return false;
            if (double.IsNaN(ecc) || double.IsInfinity(ecc) || ecc < 0.0)
                return false;
            if (double.IsNaN(seg.endUT) || double.IsInfinity(seg.endUT))
                return false;
            if (epoch < seg.endUT - TerminalOrbitNumericTolerance)
                return false;
            // A capture dated well after the recording's own end is not its end: a later
            // recording of the same vessel stamped it (todo
            // TERMINAL-ORBIT-RESTAMPED-BY-LATER-RECORDING; saves written before that fix).
            // The recording's own last segment is its evidence, so the cache is healed.
            if (IsTerminalOrbitEpochAfterOwnEnd(epoch, rec.EndUT))
            {
                ParsekLog.Info("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "CachedTerminalOrbitIsNewerThanSegment: cached terminal orbit for '{0}' is dated " +
                        "after the recording's own end (cachedEpoch={1:F2} endUT={2:F2} " +
                        "tolerance={3:F0}s) - not this recording's end, the last segment wins",
                        rec.RecordingId ?? "(null)",
                        epoch,
                        rec.EndUT,
                        TerminalOrbitEpochAfterEndToleranceSeconds));
                return false;
            }
            return true;
        }

        /// <summary>
        /// How far past a recording's own end a live terminal-orbit capture may be dated and
        /// still be that recording's end. A capture is taken at the commit, after the last
        /// sample (an unpacked vessel's sampler waits up to its max interval for motion), so a
        /// few seconds is normal; a later recording's re-stamp is minutes or more.
        /// </summary>
        internal const double TerminalOrbitEpochAfterEndToleranceSeconds = 60.0;

        /// <summary>
        /// Pure: a cached terminal orbit epoch later than <paramref name="endUT"/> by more than
        /// <see cref="TerminalOrbitEpochAfterEndToleranceSeconds"/>. NaN / infinite inputs never
        /// qualify.
        /// </summary>
        internal static bool IsTerminalOrbitEpochAfterOwnEnd(double epoch, double endUT)
        {
            if (double.IsNaN(epoch) || double.IsInfinity(epoch)
                || double.IsNaN(endUT) || double.IsInfinity(endUT))
                return false;
            return epoch > endUT + TerminalOrbitEpochAfterEndToleranceSeconds;
        }

        /// <summary>
        /// Pure: whether flight that changes the orbit comes after <paramref name="segmentEndUT"/>:
        /// a track section that ends after it in which the vessel burned above the atmosphere
        /// (<see cref="SegmentEnvironment.ExoPropulsive"/>), flew in the atmosphere or sat on the
        /// ground. <paramref name="lastChangeEndUT"/> is the end of the last such section.
        /// Approach sections are not counted: they hide thrust, and a coast through the band is
        /// Keplerian. A recording without sections never qualifies.
        /// </summary>
        internal static bool TryGetOrbitChangeAfterSegment(
            Recording rec, double segmentEndUT, out double lastChangeEndUT)
        {
            lastChangeEndUT = double.NaN;
            if (rec?.TrackSections == null || double.IsNaN(segmentEndUT)
                || double.IsInfinity(segmentEndUT))
                return false;

            bool found = false;
            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                TrackSection s = rec.TrackSections[i];
                if (!IsOrbitChangingEnvironment(s.environment))
                    continue;
                if (double.IsNaN(s.endUT) || s.endUT <= segmentEndUT + TerminalOrbitNumericTolerance)
                    continue;
                if (!found || s.endUT > lastChangeEndUT)
                    lastChangeEndUT = s.endUT;
                found = true;
            }
            return found;
        }

        private static bool IsOrbitChangingEnvironment(SegmentEnvironment env)
        {
            return env == SegmentEnvironment.ExoPropulsive
                || env == SegmentEnvironment.Atmospheric
                || env == SegmentEnvironment.SurfaceMobile
                || env == SegmentEnvironment.SurfaceStationary;
        }

        private static void CopyTerminalOrbitFromSegment(Recording rec, OrbitSegment seg)
        {
            rec.TerminalOrbitInclination = seg.inclination;
            rec.TerminalOrbitEccentricity = seg.eccentricity;
            rec.TerminalOrbitSemiMajorAxis = seg.semiMajorAxis;
            rec.TerminalOrbitLAN = seg.longitudeOfAscendingNode;
            rec.TerminalOrbitArgumentOfPeriapsis = seg.argumentOfPeriapsis;
            rec.TerminalOrbitMeanAnomalyAtEpoch = seg.meanAnomalyAtEpoch;
            rec.TerminalOrbitEpoch = seg.epoch;
            rec.TerminalOrbitBody = seg.bodyName;
        }

        private static bool TryGetSameUtPointAnchoredTerminalOrbitBody(
            Recording rec,
            OrbitSegment seg,
            out string pointBody,
            out double pointUT)
        {
            pointBody = null;
            pointUT = 0.0;

            if (rec?.Points == null || rec.Points.Count == 0
                || string.IsNullOrEmpty(rec.TerminalOrbitBody))
            {
                return false;
            }

            // Only the terminal point is authoritative for this finalize-only
            // same-UT check; earlier points may legitimately belong to a prior SOI.
            TrajectoryPoint lastPoint = rec.Points[rec.Points.Count - 1];
            pointBody = lastPoint.bodyName;
            pointUT = lastPoint.ut;
            if (string.IsNullOrEmpty(pointBody)
                || !string.Equals(pointBody, rec.TerminalOrbitBody, StringComparison.Ordinal)
                || string.Equals(pointBody, seg.bodyName, StringComparison.Ordinal))
            {
                return false;
            }

            return Math.Abs(seg.startUT - pointUT) <= TerminalOrbitNumericTolerance;
        }

        private static bool TryGetLastMatchingBodyOrbitSegment(
            Recording rec,
            string bodyName,
            out OrbitSegment matchingSeg)
        {
            matchingSeg = default;
            if (rec?.OrbitSegments == null || string.IsNullOrEmpty(bodyName))
                return false;

            // Skip the conflicting last segment and walk backward through earlier
            // orbit evidence on the point-anchored body.
            for (int i = rec.OrbitSegments.Count - 2; i >= 0; i--)
            {
                OrbitSegment candidate = rec.OrbitSegments[i];
                if (candidate.semiMajorAxis > 0.0
                    && string.Equals(candidate.bodyName, bodyName, StringComparison.Ordinal))
                {
                    matchingSeg = candidate;
                    return true;
                }
            }

            return false;
        }

        private static void LogPreservedSameUtPointAnchor(
            Recording rec,
            OrbitSegment conflictingSeg,
            string pointBody,
            double pointUT)
        {
            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "FinalizeIndividualRecording: preserved same-UT point-anchored terminal orbit for '{0}' pointBody={1} conflictingSegmentBody={2} conflictingSegmentStartUT={3:F3} pointUT={4:F3}",
                    rec?.RecordingId ?? "(null)",
                    pointBody,
                    conflictingSeg.bodyName,
                    conflictingSeg.startUT,
                    pointUT));
        }

        private static void LogSuspiciousSameUtPointAnchorPreserve(
            Recording rec,
            OrbitSegment conflictingSeg,
            string pointBody,
            double pointUT)
        {
            ParsekLog.Warn("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "FinalizeIndividualRecording: preserved same-UT point-anchored terminal orbit for '{0}' without matching-body heal evidence despite cachedSma={1:F1} pointBody={2} conflictingSegmentBody={3} conflictingSegmentStartUT={4:F3} pointUT={5:F3}",
                    rec?.RecordingId ?? "(null)",
                    rec?.TerminalOrbitSemiMajorAxis ?? double.NaN,
                    pointBody,
                    conflictingSeg.bodyName,
                    conflictingSeg.startUT,
                    pointUT));
        }

        private static bool TryHandleFinalizeSameUtPointAnchoredTerminalOrbit(Recording rec)
        {
            if (rec?.OrbitSegments == null || rec.OrbitSegments.Count == 0)
                return false;

            RecordingEndpointResolver.TryGetLastEndingOrbitSegment(rec.OrbitSegments, out OrbitSegment conflictingSeg);
            if (!TryGetSameUtPointAnchoredTerminalOrbitBody(
                rec,
                conflictingSeg,
                out string pointBody,
                out double pointUT))
            {
                return false;
            }

            if (TryGetLastMatchingBodyOrbitSegment(rec, pointBody, out OrbitSegment matchingSeg))
            {
                if (CachedTerminalOrbitMatchesSegment(rec, matchingSeg))
                {
                    LogPreservedSameUtPointAnchor(rec, conflictingSeg, pointBody, pointUT);
                }
                else
                {
                    string previousBody = rec.TerminalOrbitBody;
                    double previousSemiMajorAxis = rec.TerminalOrbitSemiMajorAxis;
                    CopyTerminalOrbitFromSegment(rec, matchingSeg);
                    ParsekLog.Warn("Flight",
                        string.Format(CultureInfo.InvariantCulture,
                            "FinalizeIndividualRecording: healed same-UT point-anchored terminal orbit for '{0}' previousBody={1} previousSma={2:F1} healedBody={3} healedSma={4:F1} matchingSegmentEndUT={5:F3} conflictingSegmentBody={6} conflictingSegmentStartUT={7:F3} pointUT={8:F3}",
                            rec.RecordingId ?? "(null)",
                            previousBody ?? "(empty)",
                            previousSemiMajorAxis,
                            matchingSeg.bodyName,
                            matchingSeg.semiMajorAxis,
                            matchingSeg.endUT,
                            conflictingSeg.bodyName,
                            conflictingSeg.startUT,
                            pointUT));
                }

                return true;
            }

            if (rec.TerminalOrbitSemiMajorAxis <= 0.0)
                LogSuspiciousSameUtPointAnchorPreserve(rec, conflictingSeg, pointBody, pointUT);
            else
                LogPreservedSameUtPointAnchor(rec, conflictingSeg, pointBody, pointUT);
            return true;
        }

        /// <summary>
        /// Returns whether the last endpoint-aligned OrbitSegment should repopulate
        /// terminal orbit fields, either for unloaded/destroyed vessels or to heal
        /// a stale cached terminal-orbit tuple on finalize/load. Explicit point/surface
        /// endpoint data keeps already-populated terminal orbit fields authoritative;
        /// otherwise, already-populated values are preserved only when the full cached
        /// tuple already matches the endpoint-aligned segment.
        /// (#219/#475/#484)
        /// An Orbiting recording whose last segment is followed by a burn never takes it
        /// (<see cref="IsLastSegmentOlderThanOrbitChange"/>): its cache is left as stored, an
        /// empty one stays unknown, and one Info line on the TerminalOrbit tag says so.
        /// </summary>
        internal static bool ShouldPopulateTerminalOrbitFromLastSegment(Recording rec)
        {
            if (!ShouldPopulateTerminalOrbitFromLastSegmentIgnoringLaterFlight(rec))
                return false;

            RecordingEndpointResolver.TryGetLastEndingOrbitSegment(rec.OrbitSegments, out OrbitSegment seg);
            if (!IsLastSegmentOlderThanOrbitChange(rec, seg, out double lastBurnEndUT))
                return true;

            bool cacheEmpty = string.IsNullOrEmpty(rec.TerminalOrbitBody);
            ParsekLog.Info("TerminalOrbit",
                string.Format(CultureInfo.InvariantCulture,
                    "Last orbit segment not taken as the terminal orbit of '{0}': flight after it " +
                    "changed the orbit (terminal={1} segmentBody={2} segmentEpoch={3:F2} " +
                    "segmentEndUT={4:F2} lastBurnEndUT={5:F2} endUT={6:F2} cachedBody={7} " +
                    "cachedEpoch={8:F2}) - terminal orbit {9}",
                    rec.RecordingId ?? "(null)",
                    rec.TerminalStateValue?.ToString() ?? "(none)",
                    seg.bodyName ?? "(none)",
                    seg.epoch,
                    seg.endUT,
                    lastBurnEndUT,
                    rec.EndUT,
                    cacheEmpty ? "(empty)" : rec.TerminalOrbitBody,
                    rec.TerminalOrbitEpoch,
                    cacheEmpty ? "left unknown" : "left as stored"));
            return false;
        }

        /// <summary>
        /// Pure: the last orbit segment is older than the recording's end orbit because flight
        /// that changes the orbit (<see cref="TryGetOrbitChangeAfterSegment"/>) follows it, so
        /// copying it as the terminal orbit would date the end before the last burn (todo
        /// TERMINAL-ORBIT-OLDER-THAN-LAST-BURN). Applies to an Orbiting ending only. A cached
        /// orbit dated after the recording's own end (another recording's stamp, todo
        /// TERMINAL-ORBIT-RESTAMPED-BY-LATER-RECORDING) is not this recording's at all and keeps
        /// that fix's heal to the own segment.
        /// </summary>
        internal static bool IsLastSegmentOlderThanOrbitChange(
            Recording rec, OrbitSegment seg, out double lastBurnEndUT)
        {
            lastBurnEndUT = double.NaN;
            if (rec == null || rec.TerminalStateValue != TerminalState.Orbiting)
                return false;
            if (string.IsNullOrEmpty(seg.bodyName))
                return false;
            if (!string.IsNullOrEmpty(rec.TerminalOrbitBody)
                && IsTerminalOrbitEpochAfterOwnEnd(rec.TerminalOrbitEpoch, rec.EndUT))
                return false;
            return TryGetOrbitChangeAfterSegment(rec, seg.endUT, out lastBurnEndUT);
        }

        /// <summary>
        /// Pure: <see cref="IsLastSegmentOlderThanOrbitChange"/> for the recording's own last
        /// ending orbit segment (no log). Lets a caller tell a terminal orbit left unknown on
        /// purpose from a refresh that found nothing.
        /// </summary>
        internal static bool IsLastOrbitSegmentOlderThanOrbitChange(Recording rec)
        {
            if (rec?.OrbitSegments == null || rec.OrbitSegments.Count == 0)
                return false;
            RecordingEndpointResolver.TryGetLastEndingOrbitSegment(rec.OrbitSegments, out OrbitSegment seg);
            return IsLastSegmentOlderThanOrbitChange(rec, seg, out _);
        }

        private static bool ShouldPopulateTerminalOrbitFromLastSegmentIgnoringLaterFlight(Recording rec)
        {
            if (rec?.OrbitSegments == null || rec.OrbitSegments.Count == 0)
                return false;

            RecordingEndpointResolver.TryGetLastEndingOrbitSegment(rec.OrbitSegments, out OrbitSegment seg);
            if (string.IsNullOrEmpty(seg.bodyName))
                return false;

            bool hasEndpointBody = RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out string endpointBody);
            bool endpointAligned = hasEndpointBody
                && string.Equals(seg.bodyName, endpointBody, StringComparison.Ordinal);
            if (string.IsNullOrEmpty(rec.TerminalOrbitBody))
            {
                return !hasEndpointBody || endpointAligned;
            }

            bool hasExplicitEndpointBody = RecordingEndpointResolver.TryGetExplicitEndpointBodyName(
                rec,
                out string explicitEndpointBody);
            // The cache on the explicit endpoint body stays authoritative. The one exception is
            // a recording that ends on points flown on past a last segment on that same body
            // (todo FLIGHT-END-SEGMENT-BEFORE-POINTS, the shape the terminal-orbit-aligned
            // decision used to call an orbit endpoint): there the cache is judged as before,
            // kept when it matches or is newer, healed from the segment when it is stale.
            bool judgeExplicitCacheAgainstSegment = hasExplicitEndpointBody
                && string.Equals(seg.bodyName, explicitEndpointBody, StringComparison.Ordinal)
                && RecordingEndpointResolver.PointsContinuePastLastOrbitSegmentOnBody(rec, explicitEndpointBody);
            if (hasExplicitEndpointBody
                && string.Equals(rec.TerminalOrbitBody, explicitEndpointBody, StringComparison.Ordinal)
                && !judgeExplicitCacheAgainstSegment)
            {
                ParsekLog.Info("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "ShouldPopulateTerminalOrbitFromLastSegment: preserved cached terminal orbit for '{0}' because explicit endpoint body={1} keeps cached orbit authoritative over later segment body={2} sma={3:F1}",
                        rec.RecordingId ?? "(null)",
                        explicitEndpointBody,
                        seg.bodyName,
                        seg.semiMajorAxis));
                return false;
            }

            bool cachedTupleMatchesLastSegment = CachedTerminalOrbitMatchesSegment(rec, seg);
            if (cachedTupleMatchesLastSegment)
            {
                if (endpointAligned)
                {
                    ParsekLog.Info("Flight",
                        string.Format(CultureInfo.InvariantCulture,
                            "ShouldPopulateTerminalOrbitFromLastSegment: preserved cached terminal orbit for '{0}' because cached tuple already matches endpoint-aligned segment body={1} sma={2:F1}",
                            rec.RecordingId ?? "(null)",
                            seg.bodyName,
                            seg.semiMajorAxis));
                }

                return false;
            }

            // A live capture of an unpacked vessel is reseeded every frame (epoch = now), so its
            // epoch and mean anomaly never equal the segment's even when the orbit is the same.
            // A same-body tuple whose epoch is at or after the segment's end is newer evidence
            // than the segment, not a stale cache: keep it.
            if (CachedTerminalOrbitIsNewerThanSegment(rec, seg))
            {
                ParsekLog.Info("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "ShouldPopulateTerminalOrbitFromLastSegment: preserved cached terminal orbit for '{0}' because it is newer than the last segment body={1} cachedEpoch={2:F2} segmentEndUT={3:F2} cachedSma={4:F1} segmentSma={5:F1}",
                        rec.RecordingId ?? "(null)",
                        seg.bodyName,
                        rec.TerminalOrbitEpoch,
                        seg.endUT,
                        rec.TerminalOrbitSemiMajorAxis,
                        seg.semiMajorAxis));
                return false;
            }

            if (hasExplicitEndpointBody)
            {
                return string.Equals(seg.bodyName, explicitEndpointBody, StringComparison.Ordinal)
                    && (judgeExplicitCacheAgainstSegment
                        || !string.Equals(rec.TerminalOrbitBody, explicitEndpointBody, StringComparison.Ordinal));
            }

            if (!hasEndpointBody)
                return false;

            return endpointAligned;
        }

        /// <summary>
        /// Copies the last ending orbit segment into the terminal orbit when
        /// <see cref="ShouldPopulateTerminalOrbitFromLastSegment"/> says it is the recording's end.
        /// <paramref name="replacingSameCallLiveCapture"/>: the tuple being replaced was written
        /// moments earlier by the same finalize from the live vessel (a vessel still on its
        /// escape hyperbola whose recording already carries the orbit it escapes to), so the
        /// replacement is the designed outcome, logged at Info, not a stale cache.
        /// </summary>
        internal static void PopulateTerminalOrbitFromLastSegment(
            Recording rec,
            bool replacingSameCallLiveCapture = false)
        {
            if (!ShouldPopulateTerminalOrbitFromLastSegment(rec)) return;

            RecordingEndpointResolver.TryGetLastEndingOrbitSegment(rec.OrbitSegments, out OrbitSegment seg);
            string previousBody = rec.TerminalOrbitBody;
            double previousSemiMajorAxis = rec.TerminalOrbitSemiMajorAxis;
            double previousEpoch = rec.TerminalOrbitEpoch;
            bool healingStaleCachedTuple = !string.IsNullOrEmpty(previousBody)
                && !CachedTerminalOrbitMatchesSegment(rec, seg);
            bool sameOrbitShape = healingStaleCachedTuple && CachedTerminalOrbitShapeMatchesSegment(rec, seg);
            CopyTerminalOrbitFromSegment(rec, seg);

            if (sameOrbitShape)
            {
                // Only the epoch and mean anomaly change: the same orbit, re-dated. Not a fault.
                ParsekLog.Info("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "PopulateTerminalOrbitFromLastSegment: healed stale cached terminal orbit for '{0}' previousBody={1} previousSma={2:F1} newBody={3} newSma={4:F1} (same orbit shape, epoch {5:F2} -> {6:F2})",
                        rec.RecordingId ?? "(null)",
                        previousBody ?? "(empty)",
                        previousSemiMajorAxis,
                        seg.bodyName,
                        seg.semiMajorAxis,
                        previousEpoch,
                        seg.epoch));
                return;
            }

            if (healingStaleCachedTuple && replacingSameCallLiveCapture)
            {
                ParsekLog.Info("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "PopulateTerminalOrbitFromLastSegment: replaced the live-vessel capture for '{0}' with the recording's own later segment liveBody={1} liveSma={2:F1} newBody={3} newSma={4:F1}",
                        rec.RecordingId ?? "(null)",
                        previousBody ?? "(empty)",
                        previousSemiMajorAxis,
                        seg.bodyName,
                        seg.semiMajorAxis));
                return;
            }

            if (healingStaleCachedTuple)
            {
                ParsekLog.Warn("Flight",
                    string.Format(CultureInfo.InvariantCulture,
                        "PopulateTerminalOrbitFromLastSegment: healed stale cached terminal orbit for '{0}' previousBody={1} previousSma={2:F1} newBody={3} newSma={4:F1}",
                        rec.RecordingId ?? "(null)",
                        previousBody ?? "(empty)",
                        previousSemiMajorAxis,
                        seg.bodyName,
                        seg.semiMajorAxis));
                return;
            }

            ParsekLog.Info("Flight",
                string.Format(CultureInfo.InvariantCulture,
                    "PopulateTerminalOrbitFromLastSegment: recovered orbit for '{0}' from segment body={1} sma={2:F1}",
                    rec.RecordingId ?? "(null)",
                    seg.bodyName,
                    seg.semiMajorAxis));
        }

        /// <summary>
        /// Captures terminal surface position from a vessel's current state.
        /// </summary>
        internal static void CaptureTerminalPosition(Recording rec, Vessel vessel)
        {
            if (vessel == null) return;

            var sit = RecordingTree.ResolveTerminalSituation(vessel, "CaptureTerminalPosition");
            if (sit == Vessel.Situations.LANDED || sit == Vessel.Situations.SPLASHED
                || sit == Vessel.Situations.PRELAUNCH)
            {
                rec.TerminalPosition = new SurfacePosition
                {
                    body = vessel.mainBody?.name ?? "Kerbin",
                    latitude = vessel.latitude,
                    longitude = vessel.longitude,
                    altitude = vessel.altitude,
                    rotation = vessel.srfRelRotation,
                    rotationRecorded = true,
                    situation = sit == Vessel.Situations.SPLASHED
                        ? SurfaceSituation.Splashed
                        : SurfaceSituation.Landed,
                    // Taken now, while the ships stand there: nothing recorded tells later
                    // whether this one stood on another (todo SHIP-STANDING-ON-A-SHIP-MOVED-OFF).
                    standingShips = StandingShipCapture.Capture(vessel)
                };

                // Capture TRUE surface height (including buildings/mesh objects like
                // the Island Airfield, launchpad, KSC facilities). vessel.terrainAltitude
                // is computed by KSP from Physics.Raycast in CheckGroundCollision, so it
                // accounts for placed colliders — unlike body.TerrainAltitude() which is
                // PQS-only and returns the raw planetary surface UNDER any mesh object.
                //
                // CAVEAT (review finding): KSP's Vessel.UpdatePosVel sets
                //   terrainAltitude = altitude - heightFromTerrain   // raycast path, includes buildings
                // only when vessel.heightFromTerrain != -1f, which requires the vessel to
                // be loaded AND unpacked. For a packed vessel it falls through to
                //   terrainAltitude = pqsAltitude                     // PQS-only path
                // which is exactly the value we're trying to escape. So if the vessel is
                // packed at capture time (commit-tree-later flow with a backgrounded
                // airfield vessel), fall back to our own down ray onto the scenery, as the
                // unpacked reading is (stock GetHeightFromTerrain asks layer 15 alone). It must
                // not see ships: it would read the vessel's own top, or the deck of the ship it
                // stands on, for the ground, and the ghost tail lift would sink the ghost by that.
                if (vessel.mainBody != null)
                {
                    double captured;
                    string source;
                    if (!vessel.packed)
                    {
                        captured = vessel.terrainAltitude;
                        source = "vessel.terrainAltitude";
                    }
                    else
                    {
                        double startAlt = vessel.altitude + VesselSpawner.SceneryRayStartAboveMeters;
                        double bareTerrain = LiveGround.ReadAltitude(
                            vessel.mainBody, vessel.latitude, vessel.longitude);
                        double raycastSurface = VesselSpawner.CastDownOntoScenery(
                            vessel.mainBody, vessel.latitude, vessel.longitude, startAlt,
                            startAlt - bareTerrain + VesselSpawner.SceneryRayStartAboveMeters, out _);
                        if (!double.IsNaN(raycastSurface))
                        {
                            captured = raycastSurface;
                            source = "packed-vessel raycast";
                        }
                        else
                        {
                            // Last-resort fallback: PQS terrain. Logs a warning so it's visible
                            // if the mesh-object fix silently degrades on a future recording.
                            captured = LiveGround.ReadAltitude(
                                vessel.mainBody, vessel.latitude, vessel.longitude);
                            source = "PQS fallback";
                            ParsekLog.Warn("TerrainCorrect",
                                $"CaptureTerminalPosition: vessel '{vessel.vesselName}' is packed and " +
                                $"raycast missed — falling back to PQS terrain (may bury mesh-object spawns)");
                        }
                    }

                    rec.TerrainHeightAtEnd = captured;
                    double pqs = LiveGround.ReadAltitude(
                        vessel.mainBody, vessel.latitude, vessel.longitude);
                    ParsekLog.Verbose("TerrainCorrect",
                        $"Captured surface height at recording end: {rec.TerrainHeightAtEnd:F1}m " +
                        $"(source={source}, vessel alt={vessel.altitude:F1}m, " +
                        $"clearance={vessel.altitude - rec.TerrainHeightAtEnd:F1}m, " +
                        $"pqsTerrain={pqs:F1}m, meshOffset={rec.TerrainHeightAtEnd - pqs:F1}m)");
                }
            }
        }
    }
}
