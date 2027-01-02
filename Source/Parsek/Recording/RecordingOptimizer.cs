using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Pure static logic for recording optimization: merge redundant segments,
    /// split monolithic recordings at TrackSection boundaries.
    /// All methods are internal static for direct testability.
    /// </summary>
    internal static partial class RecordingOptimizer
    {
        internal const double MaxEvaBoundaryGapSeconds = 2.0;
        internal const double MaxEvaBoundaryOverlapSeconds = 2.0;
        private const double SplitSeedTimeEpsilon = 1e-6;

        /// <summary>
        /// Can two consecutive chain segments be auto-merged?
        /// Returns false if any user-intent signal differs from defaults,
        /// if they have different phases/bodies (except continuous EVA atmo/surface),
        /// if a branch point separates them,
        /// or if either has ghosting-trigger part events (snapshot would be wrong).
        /// </summary>
        internal static bool CanAutoMerge(Recording a, Recording b,
            IReadOnlyDictionary<string, string> heldByLiveReFlyMerge = null)
        {
            // NOTE: Two defenses prevent HEAD+TIP from being re-merged after Re-Fly's
            // SplitOriginAtRewindUT splits them:
            //
            //   1. Explicit supersede-row guard (below): rejects merging if either
            //      `a` or `b` appears as `OldRecordingId` in scenario.RecordingSupersedes.
            //      TIP is on the OldRecordingId side of the `TIP -> fork` row written
            //      by SupersedeCommit.AppendRelations. Robust, by-design defense.
            //
            //   2. Incidental ghosting-trigger defense (further down): the rewindUT BP
            //      is at a CRASH/DECOUPLE/STAGING/BREAKUP point, so TIP gets a
            //      ghosting-trigger PartEvent (Decoupled/Destroyed) at UT==rewindUT
            //      and HasGhostingTriggerEvents(TIP) returns true. This defends the
            //      typical case even without defense (1), but a future PartEvent-type
            //      refactor that removed a trigger type would silently re-open the bug.
            //      Defense (1) is the load-bearing one — keep it.
            if (a == null || b == null) return false;

            // Guard against re-merging HEAD/TIP across a supersede boundary.
            //
            // Background: Re-Fly's SplitOriginAtRewindUT (RecordingTreeSplitter) splits
            // the origin recording into HEAD (visible, kept on the timeline) and TIP
            // (superseded by the fork) at the rewind UT. After the merge commits, HEAD
            // and TIP are two adjacent chain siblings sharing a ChainId. Without this
            // guard, the optimizer's next pass could see HEAD+TIP as merge candidates,
            // glue them back together, and silently undo the split.
            //
            // In practice the rewindUT BP is at a CRASH/DECOUPLE/STAGING/BREAKUP point,
            // so TIP gets a Decoupled/Destroyed PartEvent at UT==rewindUT and
            // HasGhostingTriggerEvents(TIP) returns true → CanAutoMerge already rejects.
            // But that defense is incidental — a future PartEvent-type refactor that
            // removed a trigger type from the list at GhostingTriggerClassifier.cs
            // would silently re-open the bug. The explicit supersede-row check below
            // makes the defense robust.
            //
            // Uses ReferenceEquals(null, scenario) (not `scenario != null`) to bypass
            // Unity's overloaded == operator that produces false positives in unit-test
            // fixtures where no scenario is installed. Same pattern as EffectiveState /
            // MergeJournalOrchestrator.
            var scenario = ParsekScenario.Instance;
            if (!object.ReferenceEquals(null, scenario))
            {
                var supersedes = scenario.RecordingSupersedes;
                if (supersedes != null && supersedes.Count > 0)
                {
                    if (EffectiveState.IsSupersededByRelation(a, supersedes)
                        || EffectiveState.IsSupersededByRelation(b, supersedes))
                    {
                        ParsekLog.Verbose("Optimizer",
                            $"CanAutoMerge: rejecting merge of '{a.RecordingId}' + '{b.RecordingId}' " +
                            "— at least one is on the OldRecordingId side of a supersede row " +
                            "(post-split HEAD/TIP invariant)");
                        return false;
                    }
                }
            }

            // A merge in flight (journal) or a live Re-Fly session (marker) has not
            // written the supersede rows above yet when the cold OnLoad's pass runs ahead of
            // the journal finisher (a crash between the split save and Durable Save #1), so
            // the HEAD + TIP the split produced would be glued back. Refuse any pair naming
            // a recording the session owns: TIP is the marker's SupersedeTargetId, so this
            // also covers HEAD + TIP. The caller hands the ids in.
            if (PairIsHeldByLiveReFlyMerge(a, b, heldByLiveReFlyMerge))
                return false;

            // Must be in the same chain, consecutive, primary branch
            if (string.IsNullOrEmpty(a.ChainId) || a.ChainId != b.ChainId) return false;
            if (a.ChainIndex < 0 || b.ChainIndex < 0) return false;
            if (b.ChainIndex != a.ChainIndex + 1) return false;
            if (a.ChainBranch != 0 || b.ChainBranch != 0) return false;

            // No branch point between them
            if (!string.IsNullOrEmpty(a.ChildBranchPointId)) return false;

            // A destroyed recording is sealed at its terminal UT: nothing can be absorbed
            // into it (MergeInto refuses), so it is never a merge target.
            if (a.VesselDestroyed)
            {
                ParsekLog.Verbose("Optimizer",
                    $"CanAutoMerge: rejecting merge of '{a.RecordingId}' + '{b.RecordingId}' " +
                    "- the target is destroyed (sealed at its terminal)");
                return false;
            }

            bool samePhase = a.SegmentPhase == b.SegmentPhase;
            if (samePhase)
            {
                if (a.SegmentBodyName != b.SegmentBodyName) return false;
            }
            else if (!CanMergeContinuousEvaAtmoSurfaceBoundary(a, b))
            {
                return false;
            }

            // Owner ruling Q5: rows cut under different rules never merge (a merge would mix a
            // row the old rules froze with one the new rules made), and two rows with
            // different profile roles were cut apart on purpose: the split pass runs after
            // this one on every pass and would only cut them again.
            if (SplitRulesKeepApart(a, b))
                return false;

            // Version 4 (design 3.9): an organized row, a join at a commit end, or one at a
            // UT of the pass's cut set; the version-2 join view above still applies.
            string v4Refusal = SplitRuleV4.MergeRefusal(a, b, SplitRuleV4.PassCutSet(a));
            if (v4Refusal != null)
            {
                ParsekLog.Verbose("Optimizer",
                    $"CanAutoMerge: rejecting merge of '{a.RecordingId}' + '{b.RecordingId}' - split rules v4 {v4Refusal}");
                return false;
            }

            // Neither has ghosting-trigger events (snapshot would be wrong for merged recording)
            if (GhostingTriggerClassifier.HasGhostingTriggerEvents(a)) return false;
            if (GhostingTriggerClassifier.HasGhostingTriggerEvents(b)) return false;

            // User intent: any non-default setting blocks merge
            if (a.LoopPlayback || b.LoopPlayback) return false;
            if (!double.IsNaN(a.LoopStartUT) || !double.IsNaN(a.LoopEndUT)) return false;
            if (!double.IsNaN(b.LoopStartUT) || !double.IsNaN(b.LoopEndUT)) return false;
            if (!a.PlaybackEnabled || !b.PlaybackEnabled) return false;
            if (a.Hidden || b.Hidden) return false;
            // Sentinel == Recording.LoopIntervalSeconds field initializer. Any value
            // other than the sentinel signals the user explicitly configured this recording's
            // loop interval — in that case auto-merge is blocked. Deliberately NOT comparing
            // against DefaultLoopIntervalSeconds, which is the UI default and may differ.
            if (a.LoopIntervalSeconds != LoopTiming.UntouchedLoopIntervalSentinel
                || b.LoopIntervalSeconds != LoopTiming.UntouchedLoopIntervalSentinel) return false;
            if (a.LoopAnchorVesselId != 0 || b.LoopAnchorVesselId != 0) return false;
            // A setting the player undid keeps its refusal on a row of split rules 1 to 3
            // (RecordingOptimizer.SettingsHold.cs, todo COMMITTED-ROW-IMMUTABILITY-GAPS gap 5).
            if (HoldsSettings(a, SettingsHoldKind.Merge) || HoldsSettings(b, SettingsHoldKind.Merge))
            {
                ParsekLog.Verbose("Optimizer",
                    $"CanAutoMerge: rejecting merge of '{a.RecordingId}' + '{b.RecordingId}' " +
                    "- a settings hold keeps the rows apart (a player setting refused this merge before)");
                return false;
            }

            // M2 (plan D13, narrowed by round-2 correction 3): refuse ONLY when
            // either side carries harvest WINDOWS - they are the bridge
            // witnesses for the boundary-bridging rule (plan D5) and a merge
            // would destroy the leg-boundary operands. Blocking on ANY run
            // manifest instead would disable the merge pass for every post-M2
            // recording (RunOptimizationPass runs on every cold load and commit) - a
            // silent global regression. Window-less run manifests COMPOSE in
            // MergeInto on matching pid scope and void on mismatch.
            int harvestWindowsA = a.RouteHarvestWindows?.Count ?? 0;
            int harvestWindowsB = b.RouteHarvestWindows?.Count ?? 0;
            if (harvestWindowsA > 0 || harvestWindowsB > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"Merge refused: harvest windows present " +
                    $"(a={harvestWindowsA.ToString(CultureInfo.InvariantCulture)} " +
                    $"b={harvestWindowsB.ToString(CultureInfo.InvariantCulture)}) " +
                    $"recordings='{a.RecordingId}'+'{b.RecordingId}'");
                return false;
            }

            // PR 3b: contract-corruption defenses. Auto-merge only operates on
            // consecutive chain segments of the same vessel, so these mismatches
            // shouldn't normally arise — but if a previously-split debris recording
            // ever loses the contract on one half, do not silently glue the halves
            // back together with a partially-set contract. Two debris with different
            // parents cannot auto-merge either.
            if (a.IsDebris != b.IsDebris) return false;
            if (!string.Equals(a.ParentAnchorRecordingId, b.ParentAnchorRecordingId, StringComparison.Ordinal))
                return false;

            // Different recording groups = user organized them differently
            if (!GroupsEqual(a.RecordingGroups, b.RecordingGroups)) return false;
            // A row whose hand-made folder a load folded away stays apart: its folders used to
            // refuse this merge (ManualFolderFoldBack, Recording.FolderMergeHold).
            if (a.FolderMergeHold || b.FolderMergeHold) return false;

            return true;
        }

        /// <summary>
        /// True when <paramref name="heldByLiveReFlyMerge"/> (recording id -> why, built by
        /// the caller that runs the pass from the live Re-Fly marker and merge journal,
        /// <see cref="CommittedListOptimizer.CollectLiveReFlyMergeHeldIds"/>) names either
        /// recording. Takes the ids rather than reading the session itself: this model-layer
        /// type must not name Rewind types.
        /// </summary>
        private static bool PairIsHeldByLiveReFlyMerge(
            Recording a, Recording b, IReadOnlyDictionary<string, string> heldByLiveReFlyMerge)
        {
            if (heldByLiveReFlyMerge == null || heldByLiveReFlyMerge.Count == 0) return false;
            string namedBy;
            if (!TryGetHeldReason(a, heldByLiveReFlyMerge, out namedBy)
                && !TryGetHeldReason(b, heldByLiveReFlyMerge, out namedBy))
                return false;
            ParsekLog.Verbose("Optimizer",
                $"CanAutoMerge: rejecting merge of '{a.RecordingId}' + '{b.RecordingId}' " +
                $"- {namedBy} (Re-Fly merge not finished)");
            return true;
        }

        /// <summary>
        /// True when a supersede row names <paramref name="rec"/>: the optimizer never splits,
        /// merges or trims such a recording (it is not played, and the row names its id).
        /// </summary>
        internal static bool IsSupersededForOptimizer(
            Recording rec, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            return supersedes != null && supersedes.Count > 0
                && EffectiveState.IsSupersededByRelation(rec, supersedes);
        }

        private static bool TryGetHeldReason(
            Recording rec, IReadOnlyDictionary<string, string> held, out string reason)
        {
            reason = null;
            return rec != null && !string.IsNullOrEmpty(rec.RecordingId)
                && held.TryGetValue(rec.RecordingId, out reason);
        }

        /// <summary>
        /// Can a recording be auto-split at the given TrackSection boundary?
        /// Returns false if ghosting-trigger events exist anywhere (snapshot
        /// would be invalid for the second half), if the split would create
        /// too-short halves, or if the section index is out of range.
        /// </summary>
        internal static bool CanAutoSplit(Recording rec, int sectionIndex)
        {
            if (rec == null) return false;
            if (rec.TrackSections == null || rec.TrackSections.Count < 2) return false;
            if (sectionIndex < 1 || sectionIndex >= rec.TrackSections.Count) return false;
            if (ShouldKeepContinuousEvaAtmoSurfaceTogether(rec, sectionIndex)) return false;

            // No ghosting triggers anywhere — snapshot is valid for both halves
            if (GhostingTriggerClassifier.HasGhostingTriggerEvents(rec)) return false;

            // Both halves must be longer than 5 seconds
            double splitUT = rec.TrackSections[sectionIndex].startUT;
            double firstHalfDuration = splitUT - rec.StartUT;
            double secondHalfDuration = rec.EndUT - splitUT;
            if (firstHalfDuration < 5.0 || secondHalfDuration < 5.0) return false;
            if (!SplitHalvesCarryPayload(rec, sectionIndex, splitUT)) return false;

            return true;
        }

        /// <summary>
        /// Same as CanAutoSplit but without the ghosting-trigger check.
        /// Used by the optimizer split pass: both halves inherit the GhostVisualSnapshot
        /// and part events are correctly partitioned by SplitAtSection, so ghosting
        /// triggers do not block splitting (they DO block merging, where the snapshot
        /// would be wrong for the merged recording).
        /// </summary>
        internal static bool CanAutoSplitIgnoringGhostTriggers(Recording rec, int sectionIndex)
        {
            if (rec == null) return false;
            if (rec.TrackSections == null || rec.TrackSections.Count < 2) return false;
            if (sectionIndex < 1 || sectionIndex >= rec.TrackSections.Count) return false;
            if (ShouldKeepContinuousEvaAtmoSurfaceTogether(rec, sectionIndex)) return false;

            // Both halves must be longer than 5 seconds
            double splitUT = rec.TrackSections[sectionIndex].startUT;
            double firstHalfDuration = splitUT - rec.StartUT;
            double secondHalfDuration = rec.EndUT - splitUT;
            if (firstHalfDuration < 5.0 || secondHalfDuration < 5.0) return false;
            if (!SplitHalvesCarryPayload(rec, sectionIndex, splitUT)) return false;

            return true;
        }

        /// <summary>
        /// Whether both halves of a cut at <paramref name="splitUT"/> would hold trajectory
        /// payload: the recording's ACTUAL sampled bounds
        /// (<see cref="Recording.TryGetActualTrajectoryBounds"/>: points, orbit segments,
        /// playable track sections; never the explicit or terminal bound) must strictly
        /// straddle the cut. The 5 s floor above reads <see cref="Recording.StartUT"/> /
        /// <see cref="Recording.EndUT"/>, which an explicit bound can carry past the samples
        /// (a crash UT after the last sample, a record start before the first), so a cut
        /// there passed it and left a half with no sample: its StartUT then read the 0.0
        /// fallback and <see cref="ReindexChain"/> put it first, so every reader that takes
        /// the highest chain index as the chain's end landed on the other half
        /// (OPTIMIZER-SPLIT-EMPTY-TAIL-INDEXED-FIRST). Refusals are logged once per state.
        /// </summary>
        internal static bool SplitHalvesCarryPayload(Recording rec, int sectionIndex, double splitUT)
        {
            if (rec == null) return false;

            string emptyHalf = null;
            double actualStartUT;
            double actualEndUT;
            bool hasPayload = rec.TryGetActualTrajectoryBounds(out actualStartUT, out actualEndUT);
            if (!hasPayload)
                emptyHalf = "either half";
            else if (!(actualStartUT < splitUT))
                emptyHalf = "first half";
            else if (!(actualEndUT > splitUT))
                emptyHalf = "second half";
            if (emptyHalf == null)
                return true;

            var ic = CultureInfo.InvariantCulture;
            string actualBounds = hasPayload
                ? string.Format(ic, "[{0:F2},{1:F2}]", actualStartUT, actualEndUT)
                : "<no sampled content>";
            ParsekLog.VerboseOnChange("Optimizer",
                identity: string.Format(ic, "split-empty-half|{0}|{1}", rec.RecordingId, sectionIndex),
                stateKey: string.Format(ic, "{0:R}|{1}|{2}", splitUT, emptyHalf, actualBounds),
                message: string.Format(ic,
                    "Optimizer split refused: rec={0} sec={1} splitUT={2:F2} - the {3} would hold no " +
                    "trajectory payload (actual bounds {4}, StartUT={5:F2} EndUT={6:F2})",
                    rec.RecordingId, sectionIndex, splitUT, emptyHalf, actualBounds,
                    rec.StartUT, rec.EndUT));
            return false;
        }

        /// <summary>
        /// Scans committed recordings for consecutive chain segments that can be merged.
        /// Returns pairs of indices (a, b) where b can be merged into a.
        /// </summary>
        internal static List<(int, int)> FindMergeCandidates(IReadOnlyList<Recording> committed,
            IReadOnlyDictionary<string, string> heldByLiveReFlyMerge = null)
        {
            var candidates = new List<(int, int)>();
            if (committed == null || committed.Count < 2) return candidates;

            // Build chain index: chainId → list of (commitIndex, chainIndex) sorted by chainIndex
            var chainMembers = new Dictionary<string, List<(int commitIdx, int chainIdx)>>();
            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                if (string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0) continue;
                if (rec.ChainBranch != 0) continue;

                List<(int, int)> members;
                if (!chainMembers.TryGetValue(rec.ChainId, out members))
                {
                    members = new List<(int, int)>();
                    chainMembers[rec.ChainId] = members;
                }
                members.Add((i, rec.ChainIndex));
            }

            foreach (var kvp in chainMembers)
            {
                var members = kvp.Value;
                members.Sort((x, y) => x.chainIdx.CompareTo(y.chainIdx));

                for (int m = 0; m < members.Count - 1; m++)
                {
                    int idxA = members[m].commitIdx;
                    int idxB = members[m + 1].commitIdx;
                    if (CanAutoMerge(committed[idxA], committed[idxB], heldByLiveReFlyMerge))
                        candidates.Add((idxA, idxB));
                }
            }

            return candidates;
        }

        /// <summary>
        /// Scans committed recordings for monolithic recordings that can be split
        /// at TrackSection boundaries where the environment changes, or at non-Exo
        /// body changes that would otherwise collapse distinct gameplay phases.
        /// Returns (commitIndex, sectionIndex) pairs.
        /// </summary>
        internal static List<(int, int)> FindSplitCandidates(List<Recording> committed)
        {
            var candidates = new List<(int, int)>();
            if (committed == null) return candidates;

            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                if (rec.TrackSections == null || rec.TrackSections.Count < 2) continue;

                for (int s = 1; s < rec.TrackSections.Count; s++)
                {
                    int nextClass = SplitEnvironmentClass(rec.TrackSections[s].environment);
                    int prevClass = SplitEnvironmentClass(rec.TrackSections[s - 1].environment);
                    // Split where coarse environment class changes OR where a body change
                    // should still split. Coasting ExoBallistic body changes intentionally
                    // stay cohesive so transfer coasts render as one loopable recording.
                    bool envChanged = nextClass != prevClass;
                    bool bodyChanged = SectionBodyChanged(rec.TrackSections[s - 1], rec.TrackSections[s]);
                    bool bodyChangeSplits = bodyChanged
                        && !ShouldKeepCohesiveCrossBodyExoCoast(
                            rec.TrackSections[s - 1], rec.TrackSections[s], prevClass, nextClass);
                    if (!envChanged && !bodyChangeSplits)
                        continue;

                    if (CanAutoSplit(rec, s))
                    {
                        candidates.Add((i, s));
                        break; // One split per recording per pass (re-scan after split)
                    }
                }
            }

            return candidates;
        }

        /// <summary>
        /// Cumulative duration threshold (seconds) below which a `SplitEnvironmentClass` run is
        /// considered "brief" and therefore eligible to be treated as a graze pattern by the
        /// persistence predicate. A run shorter than this — when bracketed by the same env
        /// class on the other side — collapses into the surrounding chain segment instead of
        /// producing its own split. Aerobrake passes, eccentric Pe dips, and Karman-line
        /// tourist hops all fall under this threshold; sustained suborbital arcs, real
        /// ascents, and reentries do not.
        ///
        /// 120 s is a starting point grounded in the §3.1 calibration table (Karman hop Exo
        /// dwell crosses K at ~150 km apogee on Kerbin; LKO orbital periods are ~30 min so
        /// grazing exits never bracket-match across orbits). See
        /// docs/dev/plans/optimizer-persistence-split.md §3.1 for the rationale and
        /// docs/dev/done/research/optimizer-meaningful-split-rule.md for the historical
        /// PartEvent-window dead end (the reverted PR #625) that this threshold replaces.
        /// </summary>
        internal const double BriefSectionMaxSeconds = 120.0;

        private const int AtmosphericSplitClass = 0;
        private const int ExoSplitClass = 1;
        private const int SurfaceSplitClass = 2;
        private const int ApproachSplitClass = 3;

        /// <summary>
        /// Result of the optimizer's per-boundary classification, used for diagnostic logging.
        /// The accept reasons (BodyChange / SurfaceInvolved / ExoPropulsiveAtCrossing /
        /// PersistedPhaseChange) drive the Verbose accept log; the suppress reasons
        /// (SuppressedGrazeForward / SuppressedGrazeBackward / SuppressedSurfaceGrazeForward /
        /// SuppressedSurfaceGrazeBackward / SuppressedBoundarySeam / SuppressedExoCoastBodyChange /
        /// SuppressedLaunchSiteLeadingRun)
        /// feed the per-recording
        /// aggregate suppression-counter log. NotABoundary is the case
        /// where env class is unchanged AND body is unchanged — not a decision to log.
        /// See docs/dev/done/plans/optimizer-persistence-split.md §8.
        /// </summary>
        internal enum SplitBoundaryReason
        {
            NotABoundary = 0,
            BodyChange,
            SurfaceInvolved,
            ExoPropulsiveAtCrossing,
            PersistedPhaseChange,
            SuppressedGrazeForward,
            SuppressedGrazeBackward,
            SuppressedSurfaceGrazeForward,
            SuppressedSurfaceGrazeBackward,
            SuppressedBoundarySeam,
            SuppressedExoCoastBodyChange,
            SuppressedLaunchSiteLeadingRun,
            // Version-2 rules (RecordingOptimizer.SplitRules.cs).
            FinalDescentEntry,
            BrakingPassEntry,
            SuppressedInsidePass,
            SuppressedBrakingPassExit,
            SuppressedLaterBrakingPass,
            SuppressedOwnPassEntry,
            SuppressedBriefTouchdown,
            // Version-3 rules (RecordingOptimizer.BurnCuts.cs).
            OrbitInsertionBurnEnd,
            CaptureBurnEnd,
            CaptureToAtmosphereBurnEnd,
            InjectionBurnEnd,
            DepartureBurnStart,
            DeorbitBurnStart,
            DirectDescentBurnStart,
            SuppressedBurnShortRow,
            SuppressedInterplanetaryTransfer,
            // Version-4 rules (SplitRuleV4.Pass.cs): a boundary in the pass's cut set.
            ManeuverCut
        }

        /// <summary>
        /// Boundary predicate for the optimizer split pass. Encodes the §3 ordering from
        /// docs/dev/plans/optimizer-persistence-split.md:
        ///   1. Seam short-circuit (hard "always wins" override — Producer-C boundary seam).
        ///   2. Not a boundary (env unchanged AND body unchanged) — caller skips.
        ///   3. Same-class ExoBallistic body change — keep as one cohesive transfer coast.
        ///   4. Other body change (#251) — always meaningful.
        ///   5. Surface involved — split unless the boundary is a brief Atmo/Approach run
        ///      bracketed by Surface on both sides (surface graze), or it is the departure
        ///      from the LEADING Surface run of a launch-site start (owner ruling 2026-10-07,
        ///      <see cref="IsLaunchSiteDepartureBoundary"/>).
        ///   6. ExoPropulsive at the crossing — engine firing, direct gameplay event.
        ///   7. Persistence predicate (graze-pattern detection via collapse-walk).
        /// </summary>
        /// <param name="reason">
        /// Set on every call where env or body changed (i.e., the function inspected the
        /// boundary). NotABoundary when env class is the same and body did not change —
        /// caller treats this as "skip without counting." Seam-flagged sections also return
        /// false but with reason = SuppressedBoundarySeam, which the caller tallies.
        /// </param>
        /// <remarks>
        /// `internal`, not `private`, so the §3 ordering can be asserted directly
        /// (CLAUDE.md: "Pure/static methods should be internal static for direct
        /// testability"). Behaviour is unchanged by the accessibility widening;
        /// `OptimizerTransferCohesionTests` is the caller.
        /// </remarks>
        internal static bool IsSplittableEnvOrBodyBoundary(
            Recording rec, int s, out SplitBoundaryReason reason)
        {
            // Owner ruling Q5: a recording is judged by the rules it was committed under.
            if (UsesCurrentSplitRules(rec))
                return IsSplittableBoundaryV2(rec, s, null, out reason);

            var prev = rec.TrackSections[s - 1];
            var next = rec.TrackSections[s];

            // Step 1: seam short-circuit. Hard "always wins" override regardless of env class
            // or body. The contract: "this section is a recorder bookkeeping artifact, never
            // a split candidate, full stop." Producer-C today only emits seams on a
            // loaded->on-rails transition where body and Surface state cannot change at the
            // seam, but the ordering must hold for future producers.
            if (prev.isBoundarySeam || next.isBoundarySeam)
            {
                reason = SplitBoundaryReason.SuppressedBoundarySeam;
                return false;
            }

            // Step 2: not a boundary at all.
            int prevClass = SplitEnvironmentClass(prev.environment);
            int nextClass = SplitEnvironmentClass(next.environment);
            bool envChanged = prevClass != nextClass;
            bool bodyChanged = SectionBodyChanged(prev, next);
            if (!envChanged && !bodyChanged)
            {
                reason = SplitBoundaryReason.NotABoundary;
                return false;
            }

            // Step 3: same-class ExoBallistic body changes stay cohesive. Orbit/map renderers still
            // read body names from OrbitSegments/points at runtime, while UI display builds a
            // multi-body label from the recorded payload.
            if (bodyChanged && ShouldKeepCohesiveCrossBodyExoCoast(prev, next, prevClass, nextClass))
            {
                reason = SplitBoundaryReason.SuppressedExoCoastBodyChange;
                return false;
            }

            // Step 4: other body changes (#251) remain meaningful, never gated.
            if (bodyChanged)
            {
                reason = SplitBoundaryReason.BodyChange;
                return true;
            }

            // Step 5: Surface (class 2) on either side — meaningful unless the non-surface
            // side is a brief Atmospheric/Approach run bracketed by Surface. Body changes
            // that should split have already returned above this branch.
            if (prevClass == SurfaceSplitClass || nextClass == SurfaceSplitClass)
            {
                if (IsSurfaceGrazePattern(rec, s, out var surfaceGrazeDirection))
                {
                    reason = surfaceGrazeDirection;
                    return false;
                }

                // Step 5b: the departure from a launch-site start's leading Surface run is
                // never split (owner ruling 2026-10-07). Checked AFTER the surface graze, and
                // the departure walk never names a graze boundary, so every boundary that rule
                // suppresses keeps its reason and counter; this one fires only where step 5
                // would otherwise split.
                if (IsLaunchSiteDepartureBoundary(rec, s))
                {
                    reason = SplitBoundaryReason.SuppressedLaunchSiteLeadingRun;
                    return false;
                }

                reason = SplitBoundaryReason.SurfaceInvolved;
                return true;
            }

            // Step 6: ExoPropulsive at the crossing. EnvironmentDetector.Classify only
            // assigns ExoPropulsive when ModuleEngines thrust is positive, so this directly
            // encodes "engines were firing across the boundary."
            if (prev.environment == SegmentEnvironment.ExoPropulsive
                || next.environment == SegmentEnvironment.ExoPropulsive)
            {
                reason = SplitBoundaryReason.ExoPropulsiveAtCrossing;
                return true;
            }

            // Step 7: persistence predicate. Atmospheric <-> ExoBallistic and
            // Approach <-> ExoBallistic (the noise cluster) — split iff this isn't a graze
            // pattern.
            if (IsGrazePattern(rec, s, out var grazeDirection))
            {
                reason = grazeDirection;
                return false;
            }

            reason = SplitBoundaryReason.PersistedPhaseChange;
            return true;
        }

        /// <summary>
        /// Persistence predicate: returns true when the boundary at index <paramref name="s"/>
        /// is a graze pattern (one side is a brief run that's bracketed by the same env class
        /// on the other side, i.e. <c>A → [brief run of B] → A'</c>). Walks
        /// <see cref="SplitEnvironmentClass"/> runs on both sides to handle same-split-class
        /// adjacent sections (raw <see cref="SegmentEnvironment"/> transitions within a class,
        /// or forced section breaks that restart the same env). See §3.1 / §3.2 of
        /// docs/dev/plans/optimizer-persistence-split.md.
        /// </summary>
        /// <remarks>
        /// The walks have a built-in upper bound: as soon as cumulative duration crosses
        /// <see cref="BriefSectionMaxSeconds"/>, the run is "long enough to be a phase" and
        /// no bracket check is needed. Cumulative cost across all boundaries in a recording
        /// is O(N) (each section visited at most twice — once forward from a left-side
        /// boundary, once backward from a right-side boundary).
        /// </remarks>
        internal static bool IsGrazePattern(
            Recording rec, int s, out SplitBoundaryReason direction)
        {
            var sections = rec.TrackSections;
            var prev = sections[s - 1];
            var next = sections[s];
            int prevClass = SplitEnvironmentClass(prev.environment);
            int nextClass = SplitEnvironmentClass(next.environment);

            // (A) Forward bracket: walk forward through next's split-class run; if cumulative
            // duration is brief AND the section after the run is in prev's class, suppress.
            int nextRunEndIdx = s;
            while (nextRunEndIdx + 1 < sections.Count
                && SplitEnvironmentClass(sections[nextRunEndIdx + 1].environment) == nextClass)
            {
                nextRunEndIdx++;
            }
            double nextRunCumDur = sections[nextRunEndIdx].endUT - next.startUT;
            int forwardBracketIdx = nextRunEndIdx + 1;
            if (nextRunCumDur < BriefSectionMaxSeconds
                && forwardBracketIdx < sections.Count
                && SplitEnvironmentClass(sections[forwardBracketIdx].environment) == prevClass)
            {
                direction = SplitBoundaryReason.SuppressedGrazeForward;
                return true;
            }

            // (B) Backward bracket: walk backward through prev's split-class run; if
            // cumulative duration is brief AND the section before the run is in next's class,
            // suppress.
            int prevRunStartIdx = s - 1;
            while (prevRunStartIdx - 1 >= 0
                && SplitEnvironmentClass(sections[prevRunStartIdx - 1].environment) == prevClass)
            {
                prevRunStartIdx--;
            }
            double prevRunCumDur = prev.endUT - sections[prevRunStartIdx].startUT;
            int backwardBracketIdx = prevRunStartIdx - 1;
            if (prevRunCumDur < BriefSectionMaxSeconds
                && backwardBracketIdx >= 0
                && SplitEnvironmentClass(sections[backwardBracketIdx].environment) == nextClass)
            {
                direction = SplitBoundaryReason.SuppressedGrazeBackward;
                return true;
            }

            direction = SplitBoundaryReason.PersistedPhaseChange; // unused on false return
            return false;
        }

        /// <summary>
        /// Surface-specific graze predicate: suppresses a brief Atmospheric/Approach run
        /// bracketed by Surface on both sides. Deliberately does not suppress a brief
        /// Surface run bracketed by Atmospheric/Approach; a first touchdown/bounce remains
        /// a meaningful Surface boundary and the subsequent brief descent can be folded into it.
        /// </summary>
        internal static bool IsSurfaceGrazePattern(
            Recording rec, int s, out SplitBoundaryReason direction)
        {
            var sections = rec.TrackSections;
            var prev = sections[s - 1];
            var next = sections[s];
            int prevClass = SplitEnvironmentClass(prev.environment);
            int nextClass = SplitEnvironmentClass(next.environment);

            // (A) Forward surface bracket: Surface -> [brief Atmo/Approach run] -> Surface.
            int nextRunEndIdx = s;
            while (nextRunEndIdx + 1 < sections.Count
                && SplitEnvironmentClass(sections[nextRunEndIdx + 1].environment) == nextClass)
            {
                nextRunEndIdx++;
            }
            double nextRunCumDur = sections[nextRunEndIdx].endUT - next.startUT;
            int forwardBracketIdx = nextRunEndIdx + 1;
            if (prevClass == SurfaceSplitClass
                && IsSurfaceGrazeBriefClass(nextClass)
                && nextRunCumDur < BriefSectionMaxSeconds
                && forwardBracketIdx < sections.Count
                && SplitEnvironmentClass(sections[forwardBracketIdx].environment)
                    == SurfaceSplitClass)
            {
                direction = SplitBoundaryReason.SuppressedSurfaceGrazeForward;
                return true;
            }

            // (B) Backward surface bracket: Surface -> [brief Atmo/Approach run] -> Surface.
            int prevRunStartIdx = s - 1;
            while (prevRunStartIdx - 1 >= 0
                && SplitEnvironmentClass(sections[prevRunStartIdx - 1].environment) == prevClass)
            {
                prevRunStartIdx--;
            }
            double prevRunCumDur = prev.endUT - sections[prevRunStartIdx].startUT;
            int backwardBracketIdx = prevRunStartIdx - 1;
            if (nextClass == SurfaceSplitClass
                && IsSurfaceGrazeBriefClass(prevClass)
                && prevRunCumDur < BriefSectionMaxSeconds
                && backwardBracketIdx >= 0
                && SplitEnvironmentClass(sections[backwardBracketIdx].environment)
                    == SurfaceSplitClass)
            {
                direction = SplitBoundaryReason.SuppressedSurfaceGrazeBackward;
                return true;
            }

            direction = SplitBoundaryReason.PersistedPhaseChange; // unused on false return
            return false;
        }

        private static bool IsSurfaceGrazeBriefClass(int splitClass)
        {
            return splitClass == AtmosphericSplitClass || splitClass == ApproachSplitClass;
        }

        /// <summary>
        /// True when the recording starts on a launch site: <see cref="Recording.LaunchSiteName"/>
        /// is set, or <see cref="Recording.StartSituation"/> is Prelaunch. The site name is the
        /// recorder's launch-start proof (<c>FlightRecorder.ShouldCaptureLaunchSite</c>: the
        /// vessel is PRELAUNCH, the start was the PRELAUNCH -> flight transition, it is this
        /// scene's fresh rollout, or it stands on a stock launch site such as the runway; never
        /// an EVA, a promotion or continuation, or an optimizer second half, which leaves both
        /// fields empty). A Prelaunch start with no site name is a promoted or continued vessel
        /// still standing on its site, which KSP's PRELAUNCH situation means by definition.
        /// </summary>
        internal static bool IsLaunchSiteStart(Recording rec)
        {
            if (rec == null) return false;
            if (!string.IsNullOrEmpty(rec.LaunchSiteName)) return true;
            return string.Equals(rec.StartSituation, "Prelaunch", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Owner ruling 2026-10-07 (todo OPTIMIZER-PAD-SPLIT-AT-FIVE-SECOND-THRESHOLD): the
        /// section index where a launch-site start leaves its LEADING Surface run, or -1. The
        /// leading run is sections 0.. while they are Surface class; a surface graze inside it
        /// (a brief Atmospheric/Approach run bracketed by Surface, a bounce the optimizer
        /// already folds) belongs to it. The departure is the first Surface -> non-Surface
        /// boundary that is not such a graze. -1 when the recording is not a launch-site start
        /// (<see cref="IsLaunchSiteStart"/>), its first section is not Surface, the leading run
        /// changes body, the vessel never leaves the surface, or the leading run is not on the
        /// recording's own start body (a Re-Fly fork copies its origin's start fields, so a
        /// fork whose rewind point sits on another body can carry the origin's launch site).
        /// </summary>
        internal static int FindLaunchSiteDepartureSection(Recording rec)
        {
            if (!IsLaunchSiteStart(rec)) return -1;
            var sections = rec.TrackSections;
            if (sections == null || sections.Count < 2) return -1;
            if (SplitEnvironmentClass(sections[0].environment) != SurfaceSplitClass) return -1;

            if (!string.IsNullOrEmpty(rec.StartBodyName))
            {
                string leadingBody = GetSectionBody(rec, sections[0]);
                if (!string.IsNullOrEmpty(leadingBody)
                    && !string.Equals(leadingBody, rec.StartBodyName, StringComparison.Ordinal))
                    return -1;
            }

            int i = 1;
            while (i < sections.Count)
            {
                if (SectionBodyChanged(sections[i - 1], sections[i])) return -1;
                int prevClass = SplitEnvironmentClass(sections[i - 1].environment);
                int nextClass = SplitEnvironmentClass(sections[i].environment);
                if (prevClass == nextClass)
                {
                    i++;
                    continue;
                }
                // The walk only ever stands on a Surface section here: it starts on one and
                // skips every graze run back onto one.
                if (prevClass != SurfaceSplitClass) return -1;
                if (IsSurfaceGrazePattern(rec, i, out var grazeDirection)
                    && grazeDirection == SplitBoundaryReason.SuppressedSurfaceGrazeForward)
                {
                    int runEnd = i;
                    while (runEnd + 1 < sections.Count
                        && SplitEnvironmentClass(sections[runEnd + 1].environment) == nextClass)
                    {
                        runEnd++;
                    }
                    // sections[runEnd + 1] is Surface (the forward graze bracket); resume on it.
                    for (int k = i + 1; k <= runEnd + 1; k++)
                    {
                        if (SectionBodyChanged(sections[k - 1], sections[k])) return -1;
                    }
                    i = runEnd + 2;
                    continue;
                }
                return i;
            }
            return -1;
        }

        /// <summary>
        /// True when boundary <paramref name="s"/> is the departure from a launch-site start's
        /// leading Surface run (<see cref="FindLaunchSiteDepartureSection"/>). Step 5b of
        /// <see cref="IsSplittableEnvOrBodyBoundary"/>: such a boundary is never split, so a
        /// launch keeps its pad (or runway) time with the flight instead of splitting it off
        /// whenever ignition-to-liftoff reaches the 5.0 s both-halves floor.
        /// </summary>
        internal static bool IsLaunchSiteDepartureBoundary(Recording rec, int s)
        {
            var sections = rec?.TrackSections;
            if (sections == null || s < 1 || s >= sections.Count) return false;
            // Only a Surface -> non-Surface boundary can be the departure; a touchdown never is.
            if (SplitEnvironmentClass(sections[s - 1].environment) != SurfaceSplitClass
                || SplitEnvironmentClass(sections[s].environment) == SurfaceSplitClass)
                return false;
            return FindLaunchSiteDepartureSection(rec) == s;
        }

        /// <summary>
        /// Owner ruling Q18: an optimizer split never lands inside a time jump or a teleport.
        /// When section <paramref name="s"/>'s start lies strictly inside one of
        /// <paramref name="windows"/>, the split moves to the section boundary at the nearest
        /// edge outside it (the window's start on a tie, then the other edge); with no such
        /// boundary (or only one beside a seam, or one the split guard refuses) the split is
        /// refused. Returns false on refusal; <paramref name="placed"/> is the section index
        /// to split at otherwise. Logs every move and refusal.
        /// </summary>
        private static int PlaceSplitOutsideDiscontinuity(
            Recording rec, int s, ref List<DiscontinuityWindow> windows)
        {
            if (windows == null)
                windows = RecordingDiscontinuities.Collect(new[] { (rec.SegmentEvents, rec.TrackSections) });
            int placed;
            return TryPlaceSplitOutsideDiscontinuity(rec, s, windows, out placed) ? placed : -1;
        }

        internal static bool TryPlaceSplitOutsideDiscontinuity(
            Recording rec, int s, IReadOnlyList<DiscontinuityWindow> windows, out int placed)
        {
            placed = s;
            if (rec == null || rec.TrackSections == null || s < 1 || s >= rec.TrackSections.Count)
                return true;
            double boundaryUT = rec.TrackSections[s].startUT;
            string movedOutOf;
            double nearest = RecordingDiscontinuities.MoveCutOutside(
                windows, boundaryUT, earlierEdgeOnly: false, out movedOutOf);
            if (movedOutOf == null)
                return true;

            var ic = CultureInfo.InvariantCulture;
            double other = double.NaN;
            for (int w = 0; w < windows.Count; w++)
            {
                if (!windows[w].StrictlyContains(boundaryUT)) continue;
                other = nearest == windows[w].StartUT ? windows[w].EndUT : windows[w].StartUT;
                break;
            }
            int k = FindUsableSplitSectionAt(rec, nearest);
            if (k < 0 && !double.IsNaN(other)
                && RecordingDiscontinuities.MoveCutOutside(windows, other, false, out _) == other)
                k = FindUsableSplitSectionAt(rec, other);
            if (k < 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"Split refused: rec={rec.RecordingId} sec={s} " +
                    $"splitUT={boundaryUT.ToString("F2", ic)} lies inside {movedOutOf} and no " +
                    "section boundary sits at its edges");
                return false;
            }
            placed = k;
            ParsekLog.Verbose("Optimizer",
                $"Split moved out of {movedOutOf}: rec={rec.RecordingId} sec={s}->{k} " +
                $"splitUT={boundaryUT.ToString("F2", ic)}->" +
                $"{rec.TrackSections[k].startUT.ToString("F2", ic)}");
            return true;
        }

        private static int FindUsableSplitSectionAt(Recording rec, double ut)
        {
            const double edgeEpsilon = 1e-3;
            for (int k = 1; k < rec.TrackSections.Count; k++)
            {
                if (Math.Abs(rec.TrackSections[k].startUT - ut) > edgeEpsilon) continue;
                if (rec.TrackSections[k].isBoundarySeam || rec.TrackSections[k - 1].isBoundarySeam)
                    return -1;
                return CanAutoSplitIgnoringGhostTriggers(rec, k) ? k : -1;
            }
            return -1;
        }

        /// <summary>
        /// Same as FindSplitCandidates but uses CanAutoSplitIgnoringGhostTriggers and applies
        /// the §3 / §3.1 boundary predicate (seam short-circuit, body hard split,
        /// Surface default split with surface-graze suppression, ExoPropulsive short-circuit,
        /// persistence predicate). Used by the optimizer split pass.
        /// </summary>
        /// <remarks>
        /// Splits are driven by `rec.TrackSections`. Legacy top-level non-predicted
        /// `rec.OrbitSegments` are first normalized into OrbitalCheckpoint sections so
        /// split/save paths cannot drop packed coasts. On-rails BG vessels still never emit
        /// env-classified per-frame TrackSections (see `BackgroundRecorder.BackgroundOnRailsState`),
        /// so an eccentric grazing-Pe orbit coasted for thousands of orbits cannot produce
        /// Atmospheric<->ExoBallistic toggle candidates. The invariant is guarded by
        /// `EccentricOrbitOptimizerInvariantTests`.
        /// Producer-C boundary seams (`TrackSection.isBoundarySeam == true`) are skipped at
        /// step 1 of the predicate — see `BackgroundRecorder.FlushLoadedStateForOnRailsTransition`.
        ///
        /// The normalization Ensure runs with `markDirty: true`. Ensure is NOT read-only —
        /// it adds / clips / reconciles / re-sorts sections and can rebuild the flat orbit
        /// cache — so running it under `markDirty: false` left the in-memory model diverged
        /// from disk until some unrelated later write silently persisted a state nobody
        /// deliberately saved. Marking dirty makes the mutation honest: `RunOptimizationPass`
        /// already ends in `FlushDirtyFiles`, so the normalization this pass performed is the
        /// state written, and the write is logged. Ensure is idempotent, so the second and
        /// later iterations of the split pass's while-loop report no mutation and dirty
        /// nothing. Marking dirty (rather than computing candidates on a COPY) is also what
        /// keeps the returned `(recordingIndex, sectionIndex)` pairs valid: `SplitAtSection`
        /// reads `original.TrackSections[sectionIndex].startUT` off the SAME live list before
        /// running its own Ensure, so analysis and split must see one section list.
        ///
        /// <paramref name="reasons"/> (parallel to the result; may be null) receives why each
        /// candidate's boundary splits. A candidate the discontinuity rule moved keeps the reason
        /// of the boundary it was moved from, which is what the split pass names the new row by.
        /// </remarks>
        internal static List<(int, int)> FindSplitCandidatesForOptimizer(
            IReadOnlyList<Recording> committed, List<SplitBoundaryReason> reasons = null)
        {
            var candidates = new List<(int, int)>();
            if (committed == null) return candidates;

            // Batch counters (CLAUDE.md "Batch counting convention"): a save can hold
            // hundreds of committed recordings, and the first pass over a save written
            // before a bridge change can normalize many of them at once.
            int normalizedRecordings = 0;
            int normalizedOrdinalShifts = 0;
            int skippedSuperseded = 0;
            int skippedLoopRange = 0;
            int skippedSettingsHold = 0;
            int skippedNewerRules = 0;
            int skippedNotCommitted = 0;
            int skippedOrganized = 0;

            // A superseded recording is never split (mirror of CanAutoMerge's supersede
            // guard). The supersede relation names it by RecordingId, so a fresh-id second
            // half would be named by no relation and re-enter ERS: the retired flight's
            // tail would play again, and its crew rows would be re-derived outside the
            // tombstones on the next load. It is not played, so a split buys nothing.
            // ReferenceEquals(null, ...) bypasses Unity's overloaded == (see CanAutoMerge).
            var scenario = ParsekScenario.Instance;
            IReadOnlyList<RecordingSupersedeRelation> supersedes =
                !object.ReferenceEquals(null, scenario) ? scenario.RecordingSupersedes : null;
            Dictionary<string, List<Recording>> burnChains = null;

            for (int i = 0; i < committed.Count; i++)
            {
                var rec = committed[i];
                // Cut by a newer build under rules this one does not know: held verbatim, not
                // even normalized (IsSplitRuleVersionNewerThanBuild).
                if (IsSplitRuleVersionNewerThanBuild(rec))
                {
                    skippedNewerRules++;
                    continue;
                }
                // An organized version-4 row is never touched again (design 1.6).
                if (SplitRuleV4.IsOrganizedRow(rec))
                {
                    skippedOrganized++;
                    continue;
                }
                var ensureStats = RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                    rec,
                    markDirty: true,
                    context: "RecordingOptimizer.FindSplitCandidatesForOptimizer");
                if (ensureStats.AnyMutation)
                {
                    normalizedRecordings++;
                    if (ensureStats.SectionOrdinalsShifted)
                        normalizedOrdinalShifts++;
                }
                if (rec.TrackSections == null || rec.TrackSections.Count < 2) continue;
                if (supersedes != null && supersedes.Count > 0
                    && EffectiveState.IsSupersededByRelation(rec, supersedes))
                {
                    skippedSuperseded++;
                    continue;
                }
                if (HasPlayerLoopRange(rec))
                {
                    skippedLoopRange++;
                    continue;
                }
                if (HoldsSettings(rec, SettingsHoldKind.Split))
                {
                    skippedSettingsHold++;
                    continue;
                }
                // A NotCommitted recording is a live Re-Fly attempt, not a committed row (mirror
                // of MergeInto's NotCommitted refusal). The session marker and the supersede
                // commit name it by RecordingId and read its terminal state, and a split moves
                // the terminal onto a fresh-id second half nothing names. It is cut on a later
                // pass, once the merge has committed it.
                if (rec.MergeState == MergeState.NotCommitted)
                {
                    skippedNotCommitted++;
                    continue;
                }

                // Per-recording aggregate counters (CLAUDE.md "Batch counting convention" -
                // an eccentric grazing recording can present hundreds of suppressed boundaries,
                // exactly the spam this gate is meant to avoid).
                var tally = new SplitScanTally();
                List<DiscontinuityWindow> discontinuities = null;
                bool currentRules = UsesCurrentSplitRules(rec);
                PassMap passMap = currentRules ? BuildPassMap(rec) : null;
                AttachBurnMapForScan(committed, rec, passMap, ref burnChains);

                for (int s = 1; s < rec.TrackSections.Count; s++)
                {
                    SplitBoundaryReason reason;
                    bool isSplittable = currentRules
                        ? IsSplittableBoundaryV2(rec, s, passMap, out reason)
                        : IsSplittableEnvOrBodyBoundary(rec, s, out reason);
                    // Version 4 (design 3.9): only where version 2 found no boundary, never an OR.
                    if (!isSplittable && reason == SplitBoundaryReason.NotABoundary
                        && SplitRuleV4.IsPassCut(rec, s, out _))
                    {
                        isSplittable = true;
                        reason = SplitBoundaryReason.ManeuverCut;
                    }

                    if (isSplittable)
                    {
                        if (CanAutoSplitIgnoringGhostTriggers(rec, s))
                        {
                            int placed = PlaceSplitOutsideDiscontinuity(rec, s, ref discontinuities);
                            if (reason == SplitBoundaryReason.ManeuverCut
                                && !SplitRuleV4.PlacePassCut(rec, s, placed))
                            {
                                tally.Evaluated++;
                                tally.Discontinuity++;
                                continue;
                            }
                            if (placed < 0)
                            {
                                tally.Evaluated++;
                                tally.Discontinuity++;
                                continue;
                            }
                            // Per-candidate accept log, bounded by the `break` after one split
                            // per recording per scan.
                            ParsekLog.Verbose("Optimizer",
                                $"Split candidate ({reason}): rec={rec.RecordingId} sec={placed} " +
                                $"splitUT={rec.TrackSections[placed].startUT.ToString("F2", CultureInfo.InvariantCulture)} " +
                                $"prev={rec.TrackSections[placed - 1].environment} next={rec.TrackSections[placed].environment}");
                            candidates.Add((i, placed));
                            if (reasons != null) reasons.Add(reason);
                            break; // One split per recording per pass (re-scan after split).
                        }
                        // Splittable boundary that CanAutoSplit rejects (e.g. too-short halves,
                        // EVA atmo/surface continuous gate). Counted as evaluated and as
                        // "splittable-but-rejected" so the summary log surfaces a recording
                        // where every boundary is rejected for the same downstream reason.
                        if (reason == SplitBoundaryReason.ManeuverCut)
                            SplitRuleV4.DropPassCut(rec, s, "halves");
                        tally.Evaluated++;
                        tally.SplittableButRejected++;
                        continue;
                    }

                    // NotABoundary: env unchanged + body unchanged. Not a decision to count.
                    if (reason == SplitBoundaryReason.NotABoundary) continue;

                    // Suppression cases (env or body changed but the predicate said no).
                    tally.Evaluated++;
                    tally.CountSuppressed(reason);
                }

                tally.LogSummary(rec.RecordingId, currentRules, passMap?.Burns);
            }

            if (normalizedRecordings > 0)
            {
                ParsekLog.Info("Optimizer",
                    $"FindSplitCandidatesForOptimizer: normalization Ensure mutated " +
                    $"{normalizedRecordings.ToString(CultureInfo.InvariantCulture)} of " +
                    $"{committed.Count.ToString(CultureInfo.InvariantCulture)} committed recordings " +
                    $"(ordinalShifts={normalizedOrdinalShifts.ToString(CultureInfo.InvariantCulture)}); " +
                    "marked dirty so RunOptimizationPass's FlushDirtyFiles persists the " +
                    "normalized sections instead of leaving memory diverged from disk");
            }

            if (skippedSuperseded > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"FindSplitCandidatesForOptimizer: skipped {skippedSuperseded.ToString(CultureInfo.InvariantCulture)} " +
                    "superseded recording(s) (a split half would escape the supersede relation)");
            }

            if (skippedNotCommitted > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"FindSplitCandidatesForOptimizer: kept {skippedNotCommitted.ToString(CultureInfo.InvariantCulture)} " +
                    "NotCommitted recording(s) whole: a live Re-Fly attempt is cut only after its merge commits it");
            }

            if (skippedLoopRange > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"FindSplitCandidatesForOptimizer: kept {skippedLoopRange.ToString(CultureInfo.InvariantCulture)} " +
                    "recording(s) whole: the player set a loop range on them");
            }

            if (skippedSettingsHold > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"FindSplitCandidatesForOptimizer: kept {skippedSettingsHold.ToString(CultureInfo.InvariantCulture)} " +
                    "recording(s) whole: a settings hold (a loop range the player set before) keeps them as they are");
            }

            if (skippedOrganized > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"FindSplitCandidatesForOptimizer: kept {skippedOrganized.ToString(CultureInfo.InvariantCulture)} " +
                    "organized version-4 recording(s) as they are");
            }

            if (skippedNewerRules > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"FindSplitCandidatesForOptimizer: held {skippedNewerRules.ToString(CultureInfo.InvariantCulture)} " +
                    $"recording(s) whole: split rules newer than this build " +
                    $"(v{SplitRuleVersionNewest.ToString(CultureInfo.InvariantCulture)}), kept verbatim");
            }

            return candidates;
        }

        /// <summary>
        /// Per-recording counters of the optimizer's split scan and its one summary line. The
        /// line covers both predicate-suppressed boundaries (graze patterns, coasting
        /// cross-body Exo transitions, seam short-circuits) AND splittable boundaries
        /// CanAutoSplit later rejected, hence "Split summary". Every later token is appended
        /// LAST so each committed token over the earlier fields stays a substring; the
        /// version-2 tokens appear only on a version-2 row.
        /// </summary>
        private sealed class SplitScanTally
        {
            internal int Evaluated;
            internal int GrazeForward;
            internal int GrazeBackward;
            internal int SurfaceGrazeForward;
            internal int SurfaceGrazeBackward;
            internal int BoundarySeam;
            internal int ExoCoastBodyChange;
            internal int SplittableButRejected;
            internal int LaunchSiteLeadingRun;
            internal int Discontinuity;
            internal int Pass;
            internal int BriefTouchdown;
            internal int BurnShortRow;
            internal int TransferWhole;

            internal void CountSuppressed(SplitBoundaryReason reason)
            {
                switch (reason)
                {
                    case SplitBoundaryReason.SuppressedGrazeForward: GrazeForward++; break;
                    case SplitBoundaryReason.SuppressedGrazeBackward: GrazeBackward++; break;
                    case SplitBoundaryReason.SuppressedSurfaceGrazeForward: SurfaceGrazeForward++; break;
                    case SplitBoundaryReason.SuppressedSurfaceGrazeBackward: SurfaceGrazeBackward++; break;
                    case SplitBoundaryReason.SuppressedBoundarySeam: BoundarySeam++; break;
                    case SplitBoundaryReason.SuppressedExoCoastBodyChange: ExoCoastBodyChange++; break;
                    case SplitBoundaryReason.SuppressedLaunchSiteLeadingRun: LaunchSiteLeadingRun++; break;
                    case SplitBoundaryReason.SuppressedInsidePass:
                    case SplitBoundaryReason.SuppressedBrakingPassExit:
                    case SplitBoundaryReason.SuppressedLaterBrakingPass:
                    case SplitBoundaryReason.SuppressedOwnPassEntry:
                        Pass++;
                        break;
                    case SplitBoundaryReason.SuppressedBriefTouchdown: BriefTouchdown++; break;
                    case SplitBoundaryReason.SuppressedBurnShortRow: BurnShortRow++; break;
                    case SplitBoundaryReason.SuppressedInterplanetaryTransfer: TransferWhole++; break;
                }
            }

            private bool AnyKept()
            {
                return GrazeForward > 0 || GrazeBackward > 0
                    || SurfaceGrazeForward > 0 || SurfaceGrazeBackward > 0
                    || BoundarySeam > 0 || ExoCoastBodyChange > 0
                    || SplittableButRejected > 0 || LaunchSiteLeadingRun > 0
                    || Discontinuity > 0 || Pass > 0 || BriefTouchdown > 0
                    || BurnShortRow > 0 || TransferWhole > 0;
            }

            internal void LogSummary(string recordingId, bool currentRules, BurnMap burns)
            {
                if (!AnyKept() && (burns == null || burns.Burns.Count == 0)) return;
                string currentRuleTokens = currentRules
                    ? $" passKept={Pass} touchdownKept={BriefTouchdown} rules=v{(burns != null ? 3 : 2)}"
                    : "";
                if (burns != null)
                    currentRuleTokens +=
                        $" burns={burns.Burns.Count} burnsUnjudged={burns.Unjudged} " +
                        $"burnKindKept={burns.KindKept} burnShortRowKept={BurnShortRow} " +
                        $"transferWholeKept={TransferWhole}";
                ParsekLog.Verbose("Optimizer",
                    $"Split summary: rec={recordingId} " +
                    $"evaluated={Evaluated} " +
                    $"grazeForward={GrazeForward} " +
                    $"grazeBackward={GrazeBackward} " +
                    $"surfaceGrazeForward={SurfaceGrazeForward} " +
                    $"surfaceGrazeBackward={SurfaceGrazeBackward} " +
                    $"seamSkipped={BoundarySeam} " +
                    $"exoCoastBodyChangeKept={ExoCoastBodyChange} " +
                    $"splittableButRejected={SplittableButRejected} " +
                    $"launchSiteRunKept={LaunchSiteLeadingRun} " +
                    $"discontinuityKept={Discontinuity}" + currentRuleTokens);
            }
        }

        /// <summary>
        /// Pure: true when <paramref name="rec"/> carries a spawn stamp, i.e. a real vessel
        /// already stands for the recording's end (<see cref="Recording.VesselSpawned"/> or a
        /// non-zero <see cref="Recording.SpawnedVesselPersistentId"/>).
        /// </summary>
        internal static bool HasSpawnStamp(Recording rec)
        {
            return rec != null && (rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0);
        }

        /// <summary>
        /// A spawn stamp belongs on the chain piece that holds the recording's end: the one
        /// with the terminal state and the vessel snapshot. A split moves those to the later
        /// half but left the stamp on the earlier one, so the tip looked like a vessel that
        /// never spawned: the load-time crew pass then marked it spawned with no pid, and the
        /// committed-spawned restore matched the live vessel to no recording and started a
        /// fresh tree (todo LOAD-SPLIT-SPAWN-STAMP-ON-HEAD). For each chain whose tip has a
        /// terminal state and no stamp, moves the stamp of the one earlier non-terminal piece
        /// of the same launch onto the tip. Skips a chain with a superseded piece (the Re-Fly
        /// HEAD / TIP pair keeps its own shape) and a chain with more than one stamped piece.
        /// Runs on every optimization pass, so a save whose split already happened is healed
        /// on load. Returns the number of stamps moved.
        /// </summary>
        internal static int MoveChainSpawnStampsToTip(
            IReadOnlyList<Recording> recordings,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            if (recordings == null || recordings.Count == 0)
                return 0;

            var chains = new Dictionary<string, List<Recording>>(StringComparer.Ordinal);
            for (int i = 0; i < recordings.Count; i++)
            {
                Recording rec = recordings[i];
                if (rec == null || string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0)
                    continue;
                string key = rec.ChainId + "|" + rec.ChainBranch.ToString(CultureInfo.InvariantCulture);
                if (!chains.TryGetValue(key, out List<Recording> pieces))
                {
                    pieces = new List<Recording>();
                    chains[key] = pieces;
                }
                pieces.Add(rec);
            }

            int moved = 0;
            int skippedAmbiguous = 0;
            int skippedSuperseded = 0;
            foreach (List<Recording> pieces in chains.Values)
            {
                if (pieces.Count < 2)
                    continue;

                Recording tip = null;
                bool tieAtTip = false;
                for (int i = 0; i < pieces.Count; i++)
                {
                    if (tip == null || pieces[i].ChainIndex > tip.ChainIndex)
                    {
                        tip = pieces[i];
                        tieAtTip = false;
                    }
                    else if (pieces[i].ChainIndex == tip.ChainIndex)
                    {
                        tieAtTip = true;
                    }
                }
                if (tip == null || tieAtTip || HasSpawnStamp(tip) || !tip.TerminalStateValue.HasValue)
                    continue;

                Recording holder = null;
                int holders = 0;
                for (int i = 0; i < pieces.Count; i++)
                {
                    Recording piece = pieces[i];
                    if (ReferenceEquals(piece, tip) || !HasSpawnStamp(piece))
                        continue;
                    holders++;
                    holder = piece;
                }
                if (holders == 0)
                    continue;
                // A version-4 old tip a later flight extended keeps its terminal fields as commit
                // evidence (design-split-rule-v4.md 5.4); it reads as a chain middle here, so its
                // stamp moves to the new tip at the link.
                if (holders > 1
                    || (holder.TerminalStateValue.HasValue && !SplitRuleV4.IsLinkedOldTip(holder, pieces))
                    || !VesselLaunchIdentity.RecordingsShareLaunch(holder, tip))
                {
                    skippedAmbiguous++;
                    continue;
                }

                bool superseded = false;
                for (int i = 0; i < pieces.Count && !superseded; i++)
                    superseded = EffectiveState.IsSupersededByRelation(pieces[i], supersedes);
                if (superseded)
                {
                    skippedSuperseded++;
                    continue;
                }

                // Same move as the in-flight commit's InFlightCommitOptimization.CarrySpawnStampToTip
                // (which this pass now does first): a spawned tip has applied all its resources.
                tip.VesselSpawned = holder.VesselSpawned;
                tip.SpawnedVesselPersistentId = holder.SpawnedVesselPersistentId;
                tip.LastAppliedResourceIndex = tip.Points.Count - 1;
                holder.VesselSpawned = false;
                holder.SpawnedVesselPersistentId = 0;
                moved++;
                ParsekLog.Info("Optimizer",
                    $"Chain spawn stamp moved to the tip: chain={tip.ChainId} " +
                    $"from '{holder.RecordingId}' (chain index {holder.ChainIndex.ToString(CultureInfo.InvariantCulture)}) " +
                    $"to '{tip.RecordingId}' (chain index {tip.ChainIndex.ToString(CultureInfo.InvariantCulture)}) " +
                    $"spawnedPid={tip.SpawnedVesselPersistentId.ToString(CultureInfo.InvariantCulture)} " +
                    $"vessel='{tip.VesselName}'");
            }

            if (moved > 0 || skippedAmbiguous > 0 || skippedSuperseded > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"MoveChainSpawnStampsToTip: moved={moved.ToString(CultureInfo.InvariantCulture)} " +
                    $"skippedAmbiguous={skippedAmbiguous.ToString(CultureInfo.InvariantCulture)} " +
                    $"skippedSuperseded={skippedSuperseded.ToString(CultureInfo.InvariantCulture)}");
            }
            return moved;
        }

        /// <summary>
        /// The merge leaves the target at the newer trajectory layout of its two inputs
        /// (design-recorder-format-step.md 4.1, owner ruling R8): v1 + v1 stays v1, any pair
        /// holding a v2 piece becomes v2, so a newer-layout piece is never written back in an
        /// older layout. The pass marks the target dirty, so the next sidecar write encodes the
        /// target's old samples in the newer layout, losslessly. No decision reads the number:
        /// <see cref="CanAutoMerge"/> compares no layout. Returns true when the number moved.
        /// </summary>
        internal static bool LiftMergeTargetLayout(Recording target, Recording absorbed)
        {
            if (target == null || absorbed == null)
                return false;
            int was = target.RecordingFormatVersion;
            int lifted = Math.Max(was, absorbed.RecordingFormatVersion);
            if (lifted == was)
                return false;
            target.RecordingFormatVersion = lifted;
            ParsekLog.Verbose("Optimizer",
                $"MergeInto: layout lifted {was.ToString(CultureInfo.InvariantCulture)} -> " +
                $"{lifted.ToString(CultureInfo.InvariantCulture)} for '{target.RecordingId}' " +
                $"(absorbed '{absorbed.RecordingId}' is {absorbed.RecordingFormatVersion.ToString(CultureInfo.InvariantCulture)})");
            return true;
        }

        /// <summary>
        /// Merges recording B into recording A (A absorbs B).
        /// Points, events, sections, and orbit segments are concatenated.
        /// Returns B's RecordingId (caller deletes files + removes from store).
        /// </summary>
        internal static string MergeInto(Recording target, Recording absorbed)
        {
            // Destroyed recordings carry a sealed terminal verdict — VesselDestroyed,
            // TerminalStateValue=Destroyed, ExplicitEndUT=terminalUT, and cleared
            // landed/orbital metadata (see Recording.MarkDestroyedAtTerminal). The
            // unconditional ExplicitEndUT/ExplicitStartUT clear at the bottom of this
            // method would break the seal, and the per-event/section concatenations
            // would extend Recording.EndUT past the destruction UT. Skip the merge
            // entirely — there is nothing to absorb into a sealed recording.
            // Returns null, never the absorbed id: the caller deletes whatever id comes back
            // (the recording, its ledger tags and its sidecars), and nothing was absorbed.
            // CanAutoMerge refuses this pair up front.
            if (target != null && target.VesselDestroyed)
            {
                ParsekLog.Warn("Optimizer",
                    $"MergeInto: refused - target is already destroyed " +
                    $"(target={target.RecordingId}, absorbed={absorbed?.RecordingId ?? "(null)"}); " +
                    "nothing merged, nothing removed");
                return null;
            }

            LiftMergeTargetLayout(target, absorbed);

            bool normalizeEvaBoundaryMerge = CanMergeContinuousEvaAtmoSurfaceBoundary(target, absorbed);

            // 1. Concatenate Points (already UT-ordered within each recording)
            if (absorbed.Points != null && absorbed.Points.Count > 0)
                target.Points.AddRange(absorbed.Points);

            // 2. Merge + re-sort PartEvents by UT.
            // STABLE sort: same-UT events preserve insertion order so terminal Shutdowns
            // stay before continuation seed EngineIgnited events (#287).
            if (absorbed.PartEvents != null && absorbed.PartEvents.Count > 0)
            {
                target.PartEvents.AddRange(absorbed.PartEvents);
                var sortedMerge = FlightRecorder.StableSortPartEventsByUT(target.PartEvents);
                target.PartEvents.Clear();
                target.PartEvents.AddRange(sortedMerge);
            }

            // 3. Merge + re-sort SegmentEvents by UT with STABLE semantics for consistency
            // with the PartEvents path (#287) — same-UT events keep their insertion order.
            if (absorbed.SegmentEvents != null && absorbed.SegmentEvents.Count > 0)
            {
                target.SegmentEvents.AddRange(absorbed.SegmentEvents);
                var sortedSegs = FlightRecorder.StableSortByUT(target.SegmentEvents, e => e.ut);
                target.SegmentEvents.Clear();
                target.SegmentEvents.AddRange(sortedSegs);
            }

            // 3b. Delta-v snapshots ride along in UT order (display data; no merge decision
            // reads them).
            if (absorbed.DeltaVSnapshots != null && absorbed.DeltaVSnapshots.Count > 0)
                target.DeltaVSnapshots = DeltaVSnapshotList.Concat(
                    target.DeltaVSnapshots, absorbed.DeltaVSnapshots);

            // 3c. Science data moves, the same way.
            if (absorbed.ScienceDataMoves != null && absorbed.ScienceDataMoves.Count > 0)
                target.ScienceDataMoves = ScienceDataMoveList.Concat(
                    target.ScienceDataMoves, absorbed.ScienceDataMoves);

            // 3d. Who sat where, the same way.
            if (absorbed.CrewSeatings != null && absorbed.CrewSeatings.Count > 0)
                target.CrewSeatings = CrewSeatingList.Concat(target.CrewSeatings, absorbed.CrewSeatings);
            if (absorbed.CrewTakenOutAlive != null && absorbed.CrewTakenOutAlive.Count > 0)
                target.CrewTakenOutAlive = CrewTakenOutList.Concat(target.CrewTakenOutAlive, absorbed.CrewTakenOutAlive);
            if (absorbed.FlightNotes != null && absorbed.FlightNotes.Count > 0)
                target.FlightNotes = FlightNoteList.Concat(target.FlightNotes, absorbed.FlightNotes);

            // 4. Concatenate TrackSections
            if (absorbed.TrackSections != null && absorbed.TrackSections.Count > 0)
                target.TrackSections.AddRange(absorbed.TrackSections);

            // 5. Merge OrbitSegments
            if (absorbed.HasOrbitSegments)
                target.OrbitSegments.AddRange(absorbed.OrbitSegments);

            // 6. Union FlagEvents
            if (absorbed.FlagEvents != null && absorbed.FlagEvents.Count > 0)
            {
                if (target.FlagEvents == null)
                    target.FlagEvents = new List<FlagEvent>();
                target.FlagEvents.AddRange(absorbed.FlagEvents);
            }

            // 6b. Union tool uses, one per (kind, detail) at its least first-use UT (A3)
            if (absorbed.ToolUses != null && absorbed.ToolUses.Count > 0)
            {
                target.ToolUses = ToolUseFacts.Union(target.ToolUses, absorbed.ToolUses);
                ParsekLog.Verbose("Optimizer",
                    $"MergeInto: tool uses unioned target={target.RecordingId ?? "<no-id>"} " +
                    $"absorbed={absorbed.RecordingId ?? "<no-id>"} " +
                    $"count={target.ToolUses.Count.ToString(CultureInfo.InvariantCulture)}");
            }

            // 7. VesselSnapshot: if absorbed was chain tip (non-null), target inherits it
            if (absorbed.VesselSnapshot != null)
                target.VesselSnapshot = absorbed.VesselSnapshot;
            // The merged recording ends where absorbed ended: its own file is stale only when
            // absorbed had given its snapshot away to a later split half too.
            target.VesselSnapshotGivenAway =
                absorbed.VesselSnapshot == null && absorbed.VesselSnapshotGivenAway;
            // The spawn stamp (a real vessel already stands for this recording's end) travels
            // with the end the snapshot describes.
            if (HasSpawnStamp(absorbed))
            {
                target.VesselSpawned = absorbed.VesselSpawned;
                target.SpawnedVesselPersistentId = absorbed.SpawnedVesselPersistentId;
            }
            if (!string.IsNullOrEmpty(absorbed.ChildBranchPointId))
                target.ChildBranchPointId = absorbed.ChildBranchPointId;

            // Resource manifests: absorbed recording's end resources win (later segment)
            if (absorbed.EndResources != null)
                target.EndResources = absorbed.EndResources;
            // target.StartResources intentionally unchanged — represents the earlier start

            // M2 (plan D13): compose window-less run manifests on matching pid
            // scope (first's START + second's END, scope kept); void on scope
            // mismatch or a one-sided manifest. CanAutoMerge already refused
            // any pair carrying harvest windows, so the bridge witnesses are
            // never destroyed here; the compose is verdict-preserving (a
            // positive boundary delta is unaccounted both pre-merge - no window
            // at the seam - and post-merge - inside fullRunGain, uncovered).
            target.RouteRunManifest = ComposeRunManifestsForMerge(
                target.RouteRunManifest,
                absorbed.RouteRunManifest,
                target.RecordingId,
                absorbed.RecordingId);

            // Inventory manifests: same pattern — absorbed end wins
            if (absorbed.EndInventory != null)
                target.EndInventory = absorbed.EndInventory;
            if (absorbed.EndInventorySlots != 0)
                target.EndInventorySlots = absorbed.EndInventorySlots;
            // target.StartInventory intentionally unchanged — represents the earlier start

            // Crew manifests: same pattern — absorbed end wins
            if (absorbed.EndCrew != null)
                target.EndCrew = absorbed.EndCrew;
            // target.StartCrew intentionally unchanged — represents the earlier start

            // Dock target PID: absorbed wins if non-zero (dock may be in later segment)
            if (absorbed.DockTargetVesselPid != 0)
                target.DockTargetVesselPid = absorbed.DockTargetVesselPid;
            CarryAbsorbedEndFields(target, absorbed);

            // 8. TerminalState: absorbed is the later segment, inherit its terminal state.
            // Routed through the stamp seam: unlike the split/merge sites that build a
            // FRESH recording, `target` is a live recording that keeps its own crew end
            // states, so a verdict change here can leave them stale. No-op in the normal
            // pre-commit case where nothing has populated them yet.
            // The absorbed segment's crew death respawn stamp comes first: the terminal
            // stamp below re-infers the target's end states, and a death it re-derives
            // keeps the policy stamped when that death was first recorded.
            if (absorbed.CrewDeathRespawns.HasValue)
            {
                target.CrewDeathRespawns = absorbed.CrewDeathRespawns;
                target.CrewDeathRespawnSeconds = absorbed.CrewDeathRespawnSeconds;
                ParsekLog.Verbose("Optimizer",
                    $"MergeInto: crew death respawn stamp carried (respawn={absorbed.CrewDeathRespawns.Value} " +
                    $"timer={absorbed.CrewDeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture)}) " +
                    $"target={target.RecordingId ?? "<no-id>"} absorbed={absorbed.RecordingId ?? "<no-id>"}");
            }
            if (absorbed.TerminalStateValue.HasValue)
            {
                // The predicted-crash flag is part of the verdict and travels with it.
                target.StampTerminalState(
                    absorbed.TerminalStateValue, "RecordingOptimizer.AbsorbInto",
                    predicted: absorbed.TerminalPredicted,
                    remnantSurvives: absorbed.TerminalRemnantSurvives,
                    quietEnd: absorbed.QuietDestroyedEnd,
                    recoveredCrew: absorbed.RecoveredCrewNames,
                    groundScanEnd: absorbed.GroundScanEndOrbit);
                target.ExplodedAtEnd = absorbed.ExplodedAtEnd;
                target.StockHeldVesselUT = absorbed.StockHeldVesselUT;
                target.MergedAwayUT = absorbed.MergedAwayUT;
                if (absorbed.GroundScienceClusterNode != null)
                    target.GroundScienceClusterNode = absorbed.GroundScienceClusterNode.CreateCopy();

                // Mirror of the split's MergeState carry (see
                // TransferTerminalFieldsToSecondHalf): open/closed for a Re-Fly slot is
                // read from the slot's effective chain TIP and is terminal-keyed, so a
                // merge that moves the terminal onto `target` must not leave `target`
                // more closed than the tip it absorbed. Take the MORE OPEN of the two.
                // One direction only: an open target is never demoted by absorbing a
                // sealed segment, and NotCommitted is not "more open" here - it means a
                // live recorder, which a committed target must not claim to be.
                if (absorbed.MergeState == MergeState.CommittedProvisional
                    && target.MergeState == MergeState.Immutable)
                {
                    target.MergeState = MergeState.CommittedProvisional;
                    ParsekLog.Verbose("Optimizer",
                        $"MergeInto: MergeState carried with terminal=" +
                        $"{absorbed.TerminalStateValue.Value} - target={target.RecordingId ?? "<no-id>"} " +
                        $"Immutable -> CommittedProvisional (absorbed=" +
                        $"{absorbed.RecordingId ?? "<no-id>"})");
                }
            }
            if (absorbed.TerminalOrbitBody != null)
            {
                target.TerminalOrbitInclination = absorbed.TerminalOrbitInclination;
                target.TerminalOrbitEccentricity = absorbed.TerminalOrbitEccentricity;
                target.TerminalOrbitSemiMajorAxis = absorbed.TerminalOrbitSemiMajorAxis;
                target.TerminalOrbitLAN = absorbed.TerminalOrbitLAN;
                target.TerminalOrbitArgumentOfPeriapsis = absorbed.TerminalOrbitArgumentOfPeriapsis;
                target.TerminalOrbitMeanAnomalyAtEpoch = absorbed.TerminalOrbitMeanAnomalyAtEpoch;
                target.TerminalOrbitEpoch = absorbed.TerminalOrbitEpoch;
                target.TerminalOrbitBody = absorbed.TerminalOrbitBody;
            }
            if (absorbed.TerminalPosition.HasValue)
                target.TerminalPosition = absorbed.TerminalPosition;
            if (!double.IsNaN(absorbed.TerrainHeightAtEnd))
                target.TerrainHeightAtEnd = absorbed.TerrainHeightAtEnd;
            if (absorbed.SurfacePos.HasValue)
                target.SurfacePos = absorbed.SurfacePos;

            // 9. Clear explicit UT ranges (Points now cover the full range)
            target.ExplicitStartUT = double.NaN;
            target.ExplicitEndUT = double.NaN;

            // 10. Controllers: keep target's if present, else inherit (defensive
            // copy to match every other Recording.Controllers propagation site).
            if (target.Controllers == null && absorbed.Controllers != null)
                target.Controllers = new List<ControllerInfo>(absorbed.Controllers);

            if (normalizeEvaBoundaryMerge)
                NormalizeContinuousEvaBoundaryMerge(target);

            // Merged recordings inherit later terminal/body state from the absorbed segment.
            // Re-resolve the authoritative endpoint from the merged payload before persistence.
            RecordingEndpointResolver.RefreshEndpointDecision(target, "RecordingOptimizer.MergeInto");

            // 12. Invalidate cached stats
            target.CachedStats = null;
            target.CachedStatsPointCount = 0;

            ParsekLog.Info("Optimizer",
                $"MergeInto: absorbed {absorbed.RecordingId} into {target.RecordingId} " +
                $"(target now has {target.Points.Count} points, {target.TrackSections.Count} sections)");

            return absorbed.RecordingId;
        }

        /// <summary>
        /// The end-of-flight fields <see cref="MergeInto"/> takes from the absorbed (later) row,
        /// the mirror of what a split moves to its second half
        /// (<see cref="TransferTerminalFieldsToSecondHalf"/>,
        /// <see cref="Recording.MoveEndOfFlightFieldsTo"/>). The end biome and situation text
        /// name the end itself, so the absorbed row's value replaces the target's even when it
        /// is blank: the target's own describes the seam.
        /// </summary>
        private static void CarryAbsorbedEndFields(Recording target, Recording absorbed)
        {
            target.EndBiome = absorbed.EndBiome;
            target.VesselSituation = absorbed.VesselSituation;
            if (absorbed.VesselDestroyed)
                target.VesselDestroyed = true;
            if (absorbed.SceneExitSituation != -1)
                target.SceneExitSituation = absorbed.SceneExitSituation;
            target.MaxDistanceFromLaunch = Math.Max(target.MaxDistanceFromLaunch, absorbed.MaxDistanceFromLaunch);
            if (!string.IsNullOrEmpty(absorbed.TerminalSpawnSupersededByRecordingId))
                target.TerminalSpawnSupersededByRecordingId = absorbed.TerminalSpawnSupersededByRecordingId;
            if (absorbed.TransferTargetVesselPid != 0)
            {
                target.TransferTargetVesselPid = absorbed.TransferTargetVesselPid;
                target.TransferKind = absorbed.TransferKind;
            }
            int windows = target.AppendRouteConnectionWindowsFrom(absorbed);
            ParsekLog.Verbose("Optimizer",
                $"MergeInto: end fields carried target={target.RecordingId} absorbed={absorbed.RecordingId} " +
                $"endBiome='{target.EndBiome ?? "<none>"}' situation='{target.VesselSituation ?? "<none>"}' " +
                $"destroyed={target.VesselDestroyed} " +
                $"transferTarget={absorbed.TransferTargetVesselPid.ToString(CultureInfo.InvariantCulture)} " +
                $"routeWindows=+{windows.ToString(CultureInfo.InvariantCulture)}");
        }

        /// <summary>
        /// M2 (plan D13): merge-time composition of two window-less run
        /// manifests. Returns the composed manifest (first's START half +
        /// second's END half, scope set kept) when both sides are present with
        /// MATCHING pid scope (set equality - the same physical transport);
        /// returns null (void, Verbose-logged) on scope mismatch or when only
        /// one side carries a manifest (the merged span cannot be described
        /// honestly). Pure / static / testable.
        /// </summary>
        internal static RouteRunCargoManifest ComposeRunManifestsForMerge(
            RouteRunCargoManifest first,
            RouteRunCargoManifest second,
            string firstRecordingId,
            string secondRecordingId)
        {
            if (first == null && second == null)
                return null;

            if (first == null || second == null)
            {
                ParsekLog.Verbose("Optimizer",
                    $"RouteRunManifest voided: recording={firstRecordingId ?? "<none>"} " +
                    $"reason=merge-one-sided " +
                    $"(first={(first != null ? "present" : "absent")} " +
                    $"second={(second != null ? "present" : "absent")} " +
                    $"absorbed={secondRecordingId ?? "<none>"})");
                return null;
            }

            if (!PartPidScopesMatch(first.TransportPartPersistentIds, second.TransportPartPersistentIds))
            {
                ParsekLog.Verbose("Optimizer",
                    $"RouteRunManifest voided: recording={firstRecordingId ?? "<none>"} " +
                    $"reason=merge-scope-mismatch " +
                    $"(firstParts={first.TransportPartPersistentIds?.Count ?? 0} " +
                    $"secondParts={second.TransportPartPersistentIds?.Count ?? 0} " +
                    $"absorbed={secondRecordingId ?? "<none>"})");
                return null;
            }

            var composed = new RouteRunCargoManifest
            {
                TransportPartPersistentIds = first.TransportPartPersistentIds != null
                    ? new List<uint>(first.TransportPartPersistentIds)
                    : null,
                StartTransportResources =
                    RouteProofMetadata.CloneResourceManifest(first.StartTransportResources),
                EndTransportResources =
                    RouteProofMetadata.CloneResourceManifest(second.EndTransportResources),
                EndCaptured = second.EndCaptured
            };

            ParsekLog.Verbose("Optimizer",
                $"Merge: run manifests composed (scope match) " +
                $"target={firstRecordingId ?? "<none>"} absorbed={secondRecordingId ?? "<none>"} " +
                $"parts={composed.TransportPartPersistentIds?.Count ?? 0} " +
                $"endCaptured={(composed.EndCaptured ? "1" : "0")}");
            return composed;
        }

        /// <summary>
        /// Order-insensitive part-pid set equality (capture order is authored
        /// by part-tree walks, not load-bearing for scope identity).
        /// </summary>
        internal static bool PartPidScopesMatch(List<uint> a, List<uint> b)
        {
            int countA = a?.Count ?? 0;
            int countB = b?.Count ?? 0;
            if (countA == 0 || countB == 0)
                return false;

            var setA = new HashSet<uint>(a);
            var setB = new HashSet<uint>(b);
            return setA.SetEquals(setB);
        }

        /// <summary>
        /// Re-locates the split-boundary section after an Ensure pass mutated the
        /// section list: exact startUT match first, then the first section starting
        /// at or after the requested boundary, then (fail-safe, warned) the last
        /// section. Never out of range for a non-empty list.
        /// </summary>
        internal static int RelocateSectionIndexForSplit(
            List<TrackSection> sections,
            double requestedSplitUT)
        {
            const double epsilon = EffectiveState.PidPeerStartUtEpsilonSeconds;
            int firstAtOrAfter = -1;
            for (int i = 0; i < sections.Count; i++)
            {
                if (Math.Abs(sections[i].startUT - requestedSplitUT) < epsilon)
                    return i;
                if (firstAtOrAfter < 0 && sections[i].startUT >= requestedSplitUT)
                    firstAtOrAfter = i;
            }

            if (firstAtOrAfter >= 0)
            {
                ParsekLog.Warn("Optimizer",
                    $"RelocateSectionIndexForSplit: exact boundary at UT=" +
                    $"{requestedSplitUT.ToString("F2", CultureInfo.InvariantCulture)} gone after Ensure; " +
                    $"anchoring split at the next section start (index {firstAtOrAfter.ToString(CultureInfo.InvariantCulture)})");
                return firstAtOrAfter;
            }

            ParsekLog.Warn("Optimizer",
                $"RelocateSectionIndexForSplit: no section starts at or after UT=" +
                $"{requestedSplitUT.ToString("F2", CultureInfo.InvariantCulture)} after Ensure; " +
                "anchoring split at the last section (fail-safe)");
            return sections.Count - 1;
        }

        /// <summary>
        /// Whether the samples either side of a cut can be blended into one on the cut: they
        /// must hold numbers of the same kind. Two bodies' lat/lon/alt, a Relative offset
        /// (metres) beside a body-fixed sample (degrees), and offsets from two anchors blend
        /// into a place that belongs to neither.
        /// </summary>
        internal static bool CanBlendSamplesAcrossCut(
            IList<TrackSection> sections, TrajectoryPoint before, TrajectoryPoint after, out string reason)
        {
            reason = null;
            if (!string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
            {
                reason = $"samples of two bodies ({before.bodyName ?? "(none)"} -> {after.bodyName ?? "(none)"})";
                return false;
            }

            FlatPointFrameDispatch.Classify(sections, before, out _, out int beforeSection);
            FlatPointFrameDispatch.Classify(sections, after, out _, out int afterSection);
            if (beforeSection == afterSection)
                return true;
            if (beforeSection < 0 || afterSection < 0)
            {
                reason = "one sample is an offset from another vessel, the other a place on the body";
                return false;
            }
            TrackSection a = sections[beforeSection];
            TrackSection b = sections[afterSection];
            if (string.Equals(a.anchorRecordingId, b.anchorRecordingId, StringComparison.Ordinal)
                && a.anchorVesselId == b.anchorVesselId)
                return true;
            reason = "the samples are offsets from two different vessels";
            return false;
        }

        /// <summary>
        /// The sample on a cut between two neighbouring samples of the same kind
        /// (<see cref="CanBlendSamplesAcrossCut"/>). A Relative offset is in metres, so its
        /// longitude field does not wrap.
        /// </summary>
        private static TrajectoryPoint BlendSamplesAtCut(
            TrajectoryPoint before, TrajectoryPoint after, double cutUT, bool relativeOffsets)
        {
            double t = (cutUT - before.ut) / (after.ut - before.ut);
            float tf = (float)t;
            return new TrajectoryPoint
            {
                ut = cutUT,
                latitude = before.latitude + (after.latitude - before.latitude) * t,
                longitude = relativeOffsets
                    ? before.longitude + (after.longitude - before.longitude) * t
                    : TrajectoryMath.LerpLongitudeDegrees(before.longitude, after.longitude, t),
                altitude = before.altitude + (after.altitude - before.altitude) * t,
                rotation = TrajectoryMath.PureSlerp(before.rotation, after.rotation, tf),
                velocity = UnityEngine.Vector3.Lerp(before.velocity, after.velocity, tf),
                bodyName = after.bodyName,
                funds = before.funds + (after.funds - before.funds) * t,
                science = before.science + (after.science - before.science) * tf,
                reputation = before.reputation + (after.reputation - before.reputation) * tf,
                // NaN on either side (legacy or not on the surface) stays NaN, and playback
                // then takes the altitude path.
                recordedGroundClearance = before.recordedGroundClearance
                    + (after.recordedGroundClearance - before.recordedGroundClearance) * t
            };
        }

        /// <summary>
        /// Closes a half's sample list at the cut with the sample blended from its two
        /// neighbours there: the last one of the head list and the first one of the tail list.
        /// Playback draws a parent-anchored piece from two body-fixed samples, and a Re-Fly's
        /// rewind point is saved about half a second after the separation, so the piece kept
        /// before it may hold only one. False (nothing added) when either neighbour is missing,
        /// they belong to two bodies, or the half already has a sample on the cut.
        /// </summary>
        internal static bool TryAddSampleAtCut(
            List<TrajectoryPoint> head, List<TrajectoryPoint> tail, double cutUT,
            bool relativeOffsets, bool toHead)
        {
            if (head == null || head.Count == 0 || tail == null || tail.Count == 0)
                return false;
            TrajectoryPoint before = head[head.Count - 1];
            TrajectoryPoint after = tail[0];
            if (!(before.ut < after.ut) || before.ut > cutUT || after.ut < cutUT
                || !string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
                return false;
            if (toHead ? !(before.ut < cutUT) : !(after.ut > cutUT))
                return false;
            TrajectoryPoint atCut = BlendSamplesAtCut(before, after, cutUT, relativeOffsets);
            if (toHead)
                head.Add(atCut);
            else
                tail.Insert(0, atCut);
            return true;
        }

        // The same at a section's edge: a parent-anchored piece that ends there with one
        // body-fixed sample is closed at the cut from the next section's first one, whose
        // place on the body is in bodyFixedFrames (Relative) or frames (Absolute).
        private static void CloseHeadAtSectionEdge(Recording original, int sectionIndex, double cutUT)
        {
            if (sectionIndex <= 0 || sectionIndex >= original.TrackSections.Count)
                return;
            TrackSection head = original.TrackSections[sectionIndex - 1];
            TrackSection next = original.TrackSections[sectionIndex];
            if (head.referenceFrame != ReferenceFrame.Relative || head.bodyFixedFrames == null
                || head.bodyFixedFrames.Count != 1 || Math.Abs(head.endUT - cutUT) > EffectiveState.PidPeerStartUtEpsilonSeconds)
                return;
            CloseHeadFromNextSection(original.RecordingId, head, next, cutUT);
        }

        private static bool CloseHeadFromNextSection(string recordingId, TrackSection head, TrackSection next, double cutUT)
        {
            List<TrajectoryPoint> nextOnBody = next.referenceFrame == ReferenceFrame.Relative ? next.bodyFixedFrames
                : next.referenceFrame == ReferenceFrame.Absolute ? next.frames : null;
            if (!TryAddSampleAtCut(head.bodyFixedFrames, nextOnBody, cutUT, relativeOffsets: false, toHead: true))
                return false;
            bool sameAnchor = head.referenceFrame == ReferenceFrame.Relative
                && next.referenceFrame == ReferenceFrame.Relative
                && next.anchorVesselId == head.anchorVesselId
                && string.Equals(next.anchorRecordingId, head.anchorRecordingId, StringComparison.Ordinal);
            bool offsetToo = sameAnchor
                && TryAddSampleAtCut(head.frames, next.frames, cutUT, relativeOffsets: true, toHead: true);
            ParsekLog.Verbose("Optimizer",
                $"SplitAtUT: closed the one-sample head of {recordingId} at the section edge " +
                $"UT={cutUT.ToString("F2", CultureInfo.InvariantCulture)} (offsetToo={(offsetToo ? "true" : "false")})");
            return true;
        }

        /// <summary>
        /// The recorder opens a section with the last sample of the one before it, so the second half's
        /// first section can begin with a sample from before the cut. The flat lists are rebuilt from the
        /// sections: without this the second half would start before the cut, in a moment none of its
        /// sections covers, and the first half would end at its last sample, short of the cut (todo
        /// SECOND-PIECE-STARTS-BEFORE-ITS-SECTION). The borrowed samples give way to one on the cut,
        /// and the first half ends with the same one. A section with no sample past the cut keeps what it has.
        /// </summary>
        private static void MeetAtCut(Recording original, Recording second, double cutUT)
        {
            if (original.TrackSections.Count == 0 || second.TrackSections.Count == 0)
                return;
            TrackSection head = original.TrackSections[original.TrackSections.Count - 1];
            TrackSection tail = second.TrackSections[0];
            bool headRelative = head.referenceFrame == ReferenceFrame.Relative;
            bool tailRelative = tail.referenceFrame == ReferenceFrame.Relative;
            if ((!tailRelative && tail.referenceFrame != ReferenceFrame.Absolute)
                || tail.frames == null || tail.frames.Count == 0 || !(tail.frames[0].ut < cutUT))
                return;

            bool onBodyOpened = StartAtCut(tailRelative ? tail.bodyFixedFrames : tail.frames, cutUT,
                relativeOffsets: false, out TrajectoryPoint onBody);
            TrajectoryPoint offset = default(TrajectoryPoint);
            bool offsetOpened = tailRelative && StartAtCut(tail.frames, cutUT, relativeOffsets: true, out offset);

            bool headClosed = false;
            if (Math.Abs(head.endUT - cutUT) <= EffectiveState.PidPeerStartUtEpsilonSeconds)
            {
                bool sameAnchor = headRelative && tailRelative
                    && head.anchorVesselId == tail.anchorVesselId
                    && string.Equals(head.anchorRecordingId, tail.anchorRecordingId, StringComparison.Ordinal);
                if (onBodyOpened && head.referenceFrame != ReferenceFrame.OrbitalCheckpoint)
                    headClosed = EndAtCut(headRelative ? head.bodyFixedFrames : head.frames, onBody);
                if (offsetOpened && sameAnchor)
                    headClosed |= EndAtCut(head.frames, offset);
            }
            ParsekLog.Verbose("Optimizer",
                $"SplitAtSection: both halves of {original.RecordingId} meet at the cut UT=" +
                $"{cutUT.ToString("F2", CultureInfo.InvariantCulture)} (tailOpened={(onBodyOpened || offsetOpened ? "true" : "false")}, " +
                $"headClosed={(headClosed ? "true" : "false")})");
        }

        private static bool StartAtCut(
            List<TrajectoryPoint> samples, double cutUT, bool relativeOffsets, out TrajectoryPoint atCut)
        {
            atCut = default(TrajectoryPoint);
            int next = samples == null ? -1 : samples.FindIndex(p => p.ut >= cutUT);
            if (next <= 0)
                return false;
            TrajectoryPoint before = samples[next - 1];
            TrajectoryPoint after = samples[next];
            if (!string.Equals(before.bodyName, after.bodyName, StringComparison.Ordinal))
                return false;
            samples.RemoveRange(0, next);
            if (after.ut > cutUT)
                samples.Insert(0, BlendSamplesAtCut(before, after, cutUT, relativeOffsets));
            atCut = samples[0];
            return true;
        }

        private static bool EndAtCut(List<TrajectoryPoint> samples, TrajectoryPoint atCut)
        {
            if (samples == null || samples.Count == 0 || !(samples[samples.Count - 1].ut < atCut.ut)
                || !string.Equals(samples[samples.Count - 1].bodyName, atCut.bodyName, StringComparison.Ordinal))
                return false;
            samples.Add(atCut);
            return true;
        }

        /// <summary>
        /// Splits a recording at the given TrackSection boundary index.
        /// Returns the new Recording (second half). The original is mutated to keep the first half.
        /// Caller must assign chain linkage, save files, and add to store.
        /// </summary>
        internal static Recording SplitAtSection(Recording original, int sectionIndex)
        {
            // Capture the requested boundary BEFORE Ensure: its reconcile/clip passes
            // can remove or insert sections, so a pre-computed index may not name the
            // same section afterwards. Re-anchor by startUT after the call.
            double requestedSplitUT = original.TrackSections[sectionIndex].startUT;

            RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                original,
                markDirty: false,
                context: "RecordingOptimizer.SplitAtSection");

            int relocatedIndex = RelocateSectionIndexForSplit(
                original.TrackSections, requestedSplitUT);
            if (relocatedIndex != sectionIndex)
            {
                ParsekLog.Verbose("Optimizer",
                    $"SplitAtSection: boundary section re-anchored after Ensure for " +
                    $"{original.RecordingId}: index {sectionIndex.ToString(CultureInfo.InvariantCulture)} -> " +
                    $"{relocatedIndex.ToString(CultureInfo.InvariantCulture)} " +
                    $"(requestedSplitUT={requestedSplitUT.ToString("F2", CultureInfo.InvariantCulture)})");
                sectionIndex = relocatedIndex;
            }
            return SplitBeforeSection(original, sectionIndex, original.TrackSections[sectionIndex].startUT);
        }

        // The cut itself. sectionIndex names the second half's first section and splitUT is its
        // start, or sectionIndex is the section count: every section then stays in the first
        // half, and what lies past splitUT is flat samples, a predicted orbit tail or both.
        private static Recording SplitBeforeSection(Recording original, int sectionIndex, double splitUT)
        {
            bool pastSections = sectionIndex >= original.TrackSections.Count;
            List<PartEvent> transientStateSeeds = BuildTransientStateSeeds(original.PartEvents, splitUT);

            var second = new Recording();

            // 1-2. Partition Points by UT
            int splitPointIdx = 0;
            for (int i = 0; i < original.Points.Count; i++)
            {
                if (original.Points[i].ut >= splitUT) { splitPointIdx = i; break; }
            }
            // Guard: if no point >= splitUT, keep all points in original (nothing to split)
            if (splitPointIdx == 0 && original.Points.Count > 0 && original.Points[0].ut < splitUT)
            {
                splitPointIdx = original.Points.Count;
            }

            // If there's a gap at the split boundary (no point at exactly splitUT),
            // interpolate a synthetic boundary point so both halves have continuous coverage.
            TrajectoryPoint? boundaryPoint = null;
            if (splitPointIdx > 0 && splitPointIdx < original.Points.Count)
            {
                var before = original.Points[splitPointIdx - 1];
                var after = original.Points[splitPointIdx];
                if (before.ut < splitUT && after.ut > splitUT
                    && !CanBlendSamplesAcrossCut(original.TrackSections, before, after, out string noBlendReason))
                {
                    // Each half then ends (or starts) at its own sample.
                    ParsekLog.Verbose("Optimizer",
                        $"SplitAtSection: no boundary point at UT={splitUT.ToString("F2", CultureInfo.InvariantCulture)} " +
                        $"for {original.RecordingId}: {noBlendReason}");
                }
                else if (before.ut < splitUT && after.ut > splitUT)
                {
                    double t = (splitUT - before.ut) / (after.ut - before.ut);
                    // A Relative section's flat point holds metres, not degrees: no wrap there.
                    bool relative = (!pastSections
                            && original.TrackSections[sectionIndex].referenceFrame == ReferenceFrame.Relative)
                        || (sectionIndex > 0
                            && original.TrackSections[sectionIndex - 1].referenceFrame == ReferenceFrame.Relative);
                    boundaryPoint = BlendSamplesAtCut(before, after, splitUT, relative);
                    // Insert as last point of first half (at splitPointIdx, before the second half starts)
                    original.Points.Insert(splitPointIdx, boundaryPoint.Value);
                    splitPointIdx++; // Advance so second half still starts at the original after-point

                    ParsekLog.Verbose("Optimizer",
                        $"SplitAtSection: interpolated boundary point at UT={splitUT:F2} " +
                        $"(between UT={before.ut:F2} and UT={after.ut:F2}, t={t:F4})");
                }
            }

            second.Points = new List<TrajectoryPoint>(
                original.Points.GetRange(splitPointIdx, original.Points.Count - splitPointIdx));
            original.Points.RemoveRange(splitPointIdx, original.Points.Count - splitPointIdx);

            // If we interpolated a boundary point, prepend it to the second half as well
            // so it starts exactly at splitUT with no gap
            if (boundaryPoint.HasValue && (second.Points.Count == 0 || second.Points[0].ut > splitUT))
            {
                second.Points.Insert(0, boundaryPoint.Value);
            }

            // 3. Partition PartEvents by UT
            MoveEventsFromCut(original.PartEvents, second.PartEvents, splitUT, e => e.ut);

            // 3b. Seed visual state at the split boundary. Permanent one-way events
            // come first, followed by transient engine/RCS state at the same UT.
            // Events like ShroudJettisoned/FairingJettisoned in the first half represent
            // state at the split point — the second half's ghost needs them to render correctly.
            // ForwardPermanentStateEvents inserts at the front, so run it after
            // transient insertion to preserve permanent -> transient seed order.
            InsertTransientStateSeeds(transientStateSeeds, second.PartEvents, splitUT);
            ForwardPermanentStateEvents(original.PartEvents, second.PartEvents, splitUT);
            SeedRemovedInventoryParts(original.PartEvents, second.PartEvents, splitUT);
            HidePartsPlacedAfterTheCut(original, second.PartEvents);

            // 4. Partition SegmentEvents by UT. A part the kerbal still holds at the cut is
            // re-stated at the cut on the second piece (HeldPartTrack, design section 4.14), and so
            // is every cable that still hangs there (CableTrack, section 4.17).
            MoveEventsFromCut(original.SegmentEvents, second.SegmentEvents, splitUT, e => e.ut);
            HeldPartTrack.SeedSecondPieceAtSplit(original.SegmentEvents, second.SegmentEvents, splitUT);
            CableTrack.SeedSecondPieceAtSplit(original.SegmentEvents, second.SegmentEvents, splitUT);

            // 5. Partition FlagEvents by UT
            if (original.FlagEvents != null)
            {
                second.FlagEvents = new List<FlagEvent>();
                MoveEventsFromCut(original.FlagEvents, second.FlagEvents, splitUT, e => e.ut);
            }

            // 5b. Partition tool uses by first-use UT (A3)
            if (original.ToolUses != null && original.ToolUses.Count > 0)
                ToolUseFacts.PartitionAtUT(original, second, splitUT);

            // 5c. Delta-v snapshots go to the half that holds their UT, like the events.
            second.DeltaVSnapshots = DeltaVSnapshotList.SplitAtUT(ref original.DeltaVSnapshots, splitUT);
            second.ScienceDataMoves = ScienceDataMoveList.SplitAtUT(ref original.ScienceDataMoves, splitUT);
            second.CrewSeatings = CrewSeatingList.SplitAtUT(ref original.CrewSeatings, splitUT);
            second.CrewTakenOutAlive = CrewTakenOutList.SplitAtUT(ref original.CrewTakenOutAlive, splitUT);
            second.FlightNotes = FlightNoteList.SplitAtUT(ref original.FlightNotes, splitUT);

            // 6. Partition TrackSections
            second.TrackSections = new List<TrackSection>(
                original.TrackSections.GetRange(sectionIndex, original.TrackSections.Count - sectionIndex));
            original.TrackSections.RemoveRange(sectionIndex, original.TrackSections.Count - sectionIndex);
            TrimFirstHalfTrackSectionsAtSplit(original.TrackSections, splitUT);
            MeetAtCut(original, second, splitUT);

            // 7. Partition OrbitSegments by UT.
            //    Whole post-split segments (startUT >= splitUT) move to TIP.
            //    A straddler (startUT < splitUT < endUT) is HEAD-trimmed by
            //    TrimFirstHalfOrbitSegmentsAtSplit (endUT clamped to splitUT) AND
            //    tail-cloned into TIP so the post-split portion of the orbit is
            //    preserved. The orbit's Kepler elements describe the WHOLE conic
            //    (inclination, eccentricity, semiMajorAxis, LAN, AoP,
            //    meanAnomalyAtEpoch, epoch, bodyName, isPredicted,
            //    orbitalFrameRotation, angularVelocity) and remain valid for both
            //    halves — only startUT / endUT differ.
            if (original.HasOrbitSegments)
            {
                second.OrbitSegments = new List<OrbitSegment>();

                // Build tail-clones for any straddling segment BEFORE the
                // whole-segment moves, so the clones can be inserted at the
                // front of TIP's list in UT-ascending order.
                List<OrbitSegment> tailClones = CreateTailHalfOrbitSegmentsAtSplit(
                    original.OrbitSegments, splitUT);

                int wholeMoved = 0;
                for (int i = original.OrbitSegments.Count - 1; i >= 0; i--)
                {
                    if (original.OrbitSegments[i].startUT >= splitUT)
                    {
                        second.OrbitSegments.Insert(0, original.OrbitSegments[i]);
                        original.OrbitSegments.RemoveAt(i);
                        wholeMoved++;
                    }
                }

                // Tail-clones precede every wholly-post-split segment in UT
                // order because each clone's startUT == splitUT, which is by
                // definition <= the startUT of any wholly-post-split segment.
                for (int i = 0; i < tailClones.Count; i++)
                {
                    second.OrbitSegments.Insert(i, tailClones[i]);
                }

                TrimFirstHalfOrbitSegmentsAtSplit(original.OrbitSegments, splitUT);

                if (wholeMoved > 0 || tailClones.Count > 0)
                {
                    ParsekLog.Verbose("Optimizer",
                        $"SplitAtSection: partitioned OrbitSegments at UT=" +
                        $"{splitUT.ToString("F2", CultureInfo.InvariantCulture)} " +
                        $"(whole moved={wholeMoved.ToString(CultureInfo.InvariantCulture)}, " +
                        $"tail-clones={tailClones.Count.ToString(CultureInfo.InvariantCulture)})");
                }
            }

            // 8. Clone GhostVisualSnapshot (safe: CanAutoSplit ensures no ghosting triggers).
            // Bug #271 safety net: if GhostVisualSnapshot is null but VesselSnapshot exists,
            // create GhostVisualSnapshot from VesselSnapshot before transferring. Without this,
            // the original half ends up with both fields null after step 10 transfers
            // VesselSnapshot to the second half.
            if (original.GhostVisualSnapshot == null && original.VesselSnapshot != null)
                original.GhostVisualSnapshot = original.VesselSnapshot.CreateCopy();
            if (original.GhostVisualSnapshot != null)
                second.GhostVisualSnapshot = original.GhostVisualSnapshot.CreateCopy();

            // 9. Tag SegmentPhase from environment
            if (second.TrackSections.Count > 0)
            {
                var env = second.TrackSections[0].environment;
                second.SegmentPhase = SegmentPhaseClassifier.EnvironmentToPhase(env);
            }
            else
            {
                second.SegmentPhase = original.SegmentPhase;
            }
            if (original.TrackSections.Count > 0)
            {
                int labelSection = ResolveHeadPhaseSection(original);
                var env = original.TrackSections[labelSection].environment;
                original.SegmentPhase = SegmentPhaseClassifier.EnvironmentToPhase(env);
            }

            second.SegmentBodyName = original.SegmentBodyName;

            // 9b. Propagate location context (Phase 10)
            // First half keeps original Start* fields.
            // Second half derives start from its first point; keeps original EndBiome.
            second.EndBiome = original.EndBiome;
            original.EndBiome = null;

            if (second.Points.Count > 0)
            {
                // The flat list can open with the first half's closing sample (an equal-UT
                // body seam) or with a Relative offset; the second half's own first section
                // frame is the authoritative start.
                var firstPt = ResolveSecondHalfStartPoint(second);
                second.StartBodyName = firstPt.bodyName;
                second.StartBiome = LiveVesselSnapshot.TryResolveBiome(firstPt.bodyName, firstPt.latitude, firstPt.longitude);
                // StartSituation left null — ambiguous from environment alone
            }

            if (original.Points.Count > 0)
            {
                var lastPt = original.Points[original.Points.Count - 1];
                original.EndBiome = LiveVesselSnapshot.TryResolveBiome(lastPt.bodyName, lastPt.latitude, lastPt.longitude);
            }

            // 10. Transfer terminal-state fields to second half (represents end-of-recording state)
            TransferTerminalFieldsToSecondHalf(original, second, splitUT);

            // 11. Copy shared fields to both halves
            second.Controllers = original.Controllers != null
                ? new List<ControllerInfo>(original.Controllers) : null;
            second.IsDebris = original.IsDebris;
            second.UndockedHalf = original.UndockedHalf;
            // PR 3b: propagate the debris parent-anchor contract to both halves of
            // a SplitAtSection split. The `original` half retains its field by virtue of
            // in-place mutation; the `second` (newly-allocated) half needs the explicit copy.
            second.ParentAnchorRecordingId = original.ParentAnchorRecordingId;
            // Each half keeps the foreign anchors its own sections name.
            List<ForeignAnchorRecord> foreignAnchors = original.ForeignAnchors;
            second.ForeignAnchors = ForeignAnchorList.RetainReferencedBy(
                foreignAnchors, second.TrackSections, original.LoopAnchorVesselId);
            original.ForeignAnchors = ForeignAnchorList.RetainReferencedBy(
                foreignAnchors, original.TrackSections, original.LoopAnchorVesselId);
            second.RecordingFormatVersion = original.RecordingFormatVersion;
            // Both halves are judged by the rules the recording was committed under (Q5); the
            // role is the original's until the optimizer pass names the new row.
            second.SplitRuleVersion = original.SplitRuleVersion;
            // Version 4 (design 1.5): both halves stay pending; the commit marker goes with the
            // end, to the second half, as the terminal fields do.
            second.SplitPending = original.SplitPending;
            second.SplitCommitEnd = original.SplitCommitEnd;
            original.SplitCommitEnd = false;
            second.SegmentRole = original.SegmentRole;
            // Both halves are the same vessel — share Generation. (#284)
            second.Generation = original.Generation;
            // EVA linkage: both halves represent the same EVA kerbal
            second.EvaCrewName = original.EvaCrewName;
            second.ParentRecordingId = original.ParentRecordingId;
            // The player's row settings stay on both halves (owner RULE 1, "always keep
            // them"): a hidden or disabled flight stays hidden or disabled in full, and a
            // whole-recording loop keeps looping on both rows on the same period. A loop
            // RANGE cannot be divided, so the optimizer never splits a recording that has
            // one (HasPlayerLoopRange).
            CopyPlayerRowSettings(original, second);

            var secondFlatTailSource = new Recording
            {
                Points = second.Points != null
                    ? new List<TrajectoryPoint>(second.Points)
                    : null,
                OrbitSegments = second.OrbitSegments != null
                    ? new List<OrbitSegment>(second.OrbitSegments)
                    : null
            };

            // Past the sections the first half's flat lists hold more than its sections do, and a
            // rebuild from the sections would drop it.
            bool syncedOriginalFlatTrajectory = !pastSections
                && TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(
                    original, allowRelativeSections: true);
            string originalFlatSyncMode = syncedOriginalFlatTrajectory
                ? "track-sections"
                : "unchanged";

            bool preservedSecondFlatTail =
                TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSectionsPreservingFlatTail(
                    second,
                    secondFlatTailSource,
                    second.TrackSections,
                    allowRelativeSections: true);
            string secondFlatSyncMode;
            if (preservedSecondFlatTail)
            {
                secondFlatSyncMode = "track-sections-preserved-flat-tail:" +
                    CountPredictedOrbitSegments(second.OrbitSegments).ToString(CultureInfo.InvariantCulture);
            }
            else if (TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSectionsPreservingPredictedOrbitTail(
                second, secondFlatTailSource, allowRelativeSections: true, out int preservedPredictedTail))
            {
                // The flat list does not match the sections sample for sample (a section
                // whose first frame precedes its start, an equal-UT seam sample, an
                // interpolated boundary), but the finalizer's predicted orbit tail past the
                // sections is the recording's ending and must not be rebuilt away.
                secondFlatSyncMode = "track-sections-preserved-predicted-orbit-tail:" +
                    preservedPredictedTail.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                bool syncedSecondFlatTrajectory = TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(
                    second, allowRelativeSections: true);
                secondFlatSyncMode = syncedSecondFlatTrajectory
                    ? "track-sections"
                    : "unchanged";
            }

            // Both halves now have their final trajectory/terminal payloads. Refresh the
            // persisted endpoint decision so optimizer outputs do not save stale or unknown data.
            RecordingEndpointResolver.RefreshEndpointDecision(original, "RecordingOptimizer.SplitAtSection.FirstHalf");
            RecordingEndpointResolver.RefreshEndpointDecision(second, "RecordingOptimizer.SplitAtSection.SecondHalf");

            // 12. Invalidate cached stats
            original.CachedStats = null;
            original.CachedStatsPointCount = 0;
            second.CachedStats = null;
            second.CachedStatsPointCount = 0;

            // Persist exact payload bounds as a metadata fallback. If a future
            // load cannot hydrate the sidecar, the .sfs still carries the split
            // half's real time window instead of a stale finalize-time range.
            StampExplicitBoundsFromPayload(original, "RecordingOptimizer.SplitAtSection.FirstHalf");
            StampExplicitBoundsFromPayload(second, "RecordingOptimizer.SplitAtSection.SecondHalf");

            ParsekLog.Info("Optimizer",
                $"SplitAtSection: split {original.RecordingId} at UT={splitUT:F1} " +
                $"(first: {original.Points.Count} pts/{original.TrackSections.Count} sections, " +
                $"second: {second.Points.Count} pts/{second.TrackSections.Count} sections, " +
                $"flatSync={originalFlatSyncMode}/{secondFlatSyncMode})");

            return second;
        }

        /// <summary>
        /// TOMBSTONED-DEATH-RESURRECTS-ON-RELOAD-AFTER-A-RP-SPLIT, cause (b), ruling of
        /// 2026-09-23 (the Recovered handoff). <see cref="Recording.CrewEndStates"/> are
        /// the crew's fate at the END of the recording, inferred against its terminal
        /// state and end snapshot, so they move to the second half together with those.
        /// The first half's end states and its <see cref="Recording.CrewEndStatesResolved"/>
        /// flag are cleared, so the next population reaches the chain-handoff rule
        /// (<see cref="KerbalsModule.ShouldUseGhostOnlyChainHandoffEndState"/>: chain
        /// segment, no terminal vessel snapshot, no terminal) and marks the first half's
        /// crew Recovered: a finite reservation to the cut that later segments extend.
        /// Left in place, a Dead inferred for the whole flight made the first half derive
        /// a death it never had (a RP split's HEAD, or an optimizer split of a recording
        /// whose end states were already populated). A split of a recording whose end
        /// states are not populated yet (the fresh-commit order: optimize, then derive)
        /// moves nothing. The merge direction needs no counterpart: <c>MergeInto</c>
        /// stamps the absorbed terminal through <see cref="Recording.StampTerminalState"/>,
        /// whose invalidation seam re-infers the target's end states.
        /// </summary>
        internal static void MoveCrewEndStatesToSecondHalf(Recording original, Recording second)
        {
            if (original == null || second == null) return;
            if (original.CrewEndStates == null && !original.CrewEndStatesResolved)
            {
                ParsekLog.Verbose("Optimizer",
                    $"Split: crew end states not populated on {original.RecordingId ?? "<no-id>"} - nothing to move");
                return;
            }

            int moved = original.CrewEndStates != null ? original.CrewEndStates.Count : 0;
            second.CrewEndStates = original.CrewEndStates;
            second.CrewEndStatesResolved = original.CrewEndStatesResolved;
            original.CrewEndStates = null;
            original.CrewEndStatesResolved = false;
            // The respawn stamp qualifies the death those end states carry, so it moves
            // with them; the first half re-derives without a death and needs none.
            second.CrewDeathRespawns = original.CrewDeathRespawns;
            second.CrewDeathRespawnSeconds = original.CrewDeathRespawnSeconds;
            original.CrewDeathRespawns = null;
            original.CrewDeathRespawnSeconds = double.NaN;
            ParsekLog.Verbose("Optimizer",
                $"Split: moved {moved.ToString(CultureInfo.InvariantCulture)} crew end state(s) " +
                $"from {original.RecordingId ?? "<no-id>"} onto the second half with the terminal; " +
                "first half cleared for the chain-handoff re-derivation" +
                (second.CrewDeathRespawns.HasValue
                    ? " (crew death respawn stamp moved: respawn=" + second.CrewDeathRespawns.Value +
                      " timer=" + second.CrewDeathRespawnSeconds.ToString("R", CultureInfo.InvariantCulture) + ")"
                    : ""));
        }

        /// <summary>
        /// The section a split's first half takes its <see cref="Recording.SegmentPhase"/>
        /// from: its first section, except for a launch-site start, whose leading pad or runway
        /// run stays with the flight (step 5b) and so must not name the row; that half is
        /// labelled by the section where the vessel leaves the site
        /// (<see cref="FindLaunchSiteDepartureSection"/>). A launch that never leaves its site
        /// inside the half keeps section 0.
        /// </summary>
        internal static int ResolveHeadPhaseSection(Recording head)
        {
            if (head?.TrackSections == null || head.TrackSections.Count == 0) return 0;
            int departure = FindLaunchSiteDepartureSection(head);
            if (departure <= 0) return 0;
            ParsekLog.Verbose("Optimizer",
                $"Split: head {head.RecordingId ?? "<no-id>"} labelled by its launch-site departure " +
                $"section {departure.ToString(CultureInfo.InvariantCulture)} " +
                $"({head.TrackSections[departure].environment}), not its pad run");
            return departure;
        }

        /// <summary>
        /// Copies the player's row settings from <paramref name="original"/> onto the split's
        /// second half: <see cref="Recording.Hidden"/>, <see cref="Recording.PlaybackEnabled"/>
        /// and the whole-recording loop (<see cref="Recording.LoopPlayback"/>, its period, unit
        /// and anchor). The seal (<see cref="Recording.MergeState"/>) and the groups travel
        /// through their own copies. Logs one line when any non-default setting moved.
        /// </summary>
        internal static void CopyPlayerRowSettings(Recording original, Recording second)
        {
            if (original == null || second == null) return;
            second.Hidden = original.Hidden;
            second.PlaybackEnabled = original.PlaybackEnabled;
            second.LoopPlayback = original.LoopPlayback;
            second.LoopIntervalSeconds = original.LoopIntervalSeconds;
            second.LoopTimeUnit = original.LoopTimeUnit;
            second.LoopAnchorVesselId = original.LoopAnchorVesselId;
            second.LoopAnchorBodyName = original.LoopAnchorBodyName;
            if (original.Hidden || !original.PlaybackEnabled || original.LoopPlayback
                || original.LoopAnchorVesselId != 0
                || original.LoopIntervalSeconds != LoopTiming.UntouchedLoopIntervalSentinel)
            {
                ParsekLog.Verbose("Optimizer",
                    $"Split: player row settings kept on both halves (original={original.RecordingId ?? "<no-id>"} " +
                    $"hidden={original.Hidden} playbackEnabled={original.PlaybackEnabled} " +
                    $"loop={original.LoopPlayback} loopAnchor={original.LoopAnchorVesselId.ToString(CultureInfo.InvariantCulture)})");
            }
        }

        /// <summary>
        /// True when the player set a loop RANGE on <paramref name="rec"/>
        /// (<see cref="Recording.LoopStartUT"/> or <see cref="Recording.LoopEndUT"/>). Such a
        /// recording is never split or tail-trimmed by the optimizer: the range names UTs of
        /// the whole flight, and no division of it keeps the loop the player chose.
        /// </summary>
        internal static bool HasPlayerLoopRange(Recording rec)
        {
            return rec != null && (!double.IsNaN(rec.LoopStartUT) || !double.IsNaN(rec.LoopEndUT));
        }

        /// <summary>
        /// SplitAtSection step 10: transfer terminal-state fields from the original
        /// (first half) to the newly-allocated second half (which represents the
        /// end-of-recording state). The first half keeps its start-state fields.
        /// <paramref name="splitUT"/> is the cut, which partitions the harvest windows.
        /// </summary>
        private static void TransferTerminalFieldsToSecondHalf(Recording original, Recording second, double splitUT)
        {
            // The first half's _vessel.craft describes the second half's end once the snapshot
            // moves: the next sidecar write deletes it, so no load hands the head a snapshot
            // back. Only when memory held the snapshot: an evicted one (null here, still on
            // disk) is not moved, and its file stays rather than being lost.
            bool movedSnapshot = original.VesselSnapshot != null;
            second.VesselSnapshot = original.VesselSnapshot;
            original.VesselSnapshot = null;
            if (movedSnapshot)
                original.VesselSnapshotGivenAway = true;
            second.VesselSnapshotGivenAway = false;

            // Resource manifests: first half keeps start, second half gets end (moved with VesselSnapshot)
            second.EndResources = original.EndResources;
            original.EndResources = null;
            // original.StartResources unchanged (keeps the recording-start resources)
            // second.StartResources stays null (no snapshot at environment boundary)

            // Logistics D13: a split run manifest would leave an END describing the original
            // FULL span on the first half, so the run manifest is voided on BOTH halves and
            // the harvest presence gate (every lineage leg needs a complete run manifest)
            // degrades the tree to the legacy analysis. The harvest windows are measured
            // spans of their own, so they survive: each goes to the half that holds its
            // StartUT, whole (Recording.MoveRouteHarvestWindowsTo). With the run manifest
            // gone the analysis never reads them on these halves, so no route verdict moves.
            bool voidedRunManifest = original.RouteRunManifest != null;
            original.RouteRunManifest = null;
            second.RouteRunManifest = null;
            original.MoveRouteHarvestWindowsTo(second, splitUT,
                out int harvestWindowsMoved, out int harvestWindowsKept, out int harvestWindowsStraddling);
            if (voidedRunManifest || harvestWindowsMoved > 0 || harvestWindowsKept > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"Split: run manifest voided on both halves (had={(voidedRunManifest ? "1" : "0")}), " +
                    $"harvest windows kept by start UT first={harvestWindowsKept.ToString(CultureInfo.InvariantCulture)} " +
                    $"second={harvestWindowsMoved.ToString(CultureInfo.InvariantCulture)} " +
                    $"straddling={harvestWindowsStraddling.ToString(CultureInfo.InvariantCulture)} " +
                    $"(recording={original.RecordingId}, splitUT={splitUT.ToString("R", CultureInfo.InvariantCulture)})");
            }

            // Inventory manifests: same pattern — second half gets end
            second.EndInventory = original.EndInventory;
            second.EndInventorySlots = original.EndInventorySlots;
            original.EndInventory = null;
            original.EndInventorySlots = 0;
            // original.StartInventory unchanged (keeps the recording-start inventory)
            // second.StartInventory stays null (no snapshot at environment boundary)

            // Crew manifests: same pattern — second half gets end
            second.EndCrew = original.EndCrew;
            original.EndCrew = null;
            // original.StartCrew unchanged (keeps the recording-start crew)
            // second.StartCrew stays null (no snapshot at environment boundary)

            MoveCrewEndStatesToSecondHalf(original, second);

            TerminalState? carriedTerminal = original.TerminalStateValue;
            second.TerminalStateValue = original.TerminalStateValue;
            original.TerminalStateValue = null;
            second.TerminalPredicted = original.TerminalPredicted;
            original.TerminalPredicted = false;
            second.TerminalRemnantSurvives = original.TerminalRemnantSurvives;
            original.TerminalRemnantSurvives = false;
            second.QuietDestroyedEnd = original.QuietDestroyedEnd;
            original.QuietDestroyedEnd = false;
            second.ExplodedAtEnd = original.ExplodedAtEnd;
            original.ExplodedAtEnd = false;
            second.GroundScanEndOrbit = original.GroundScanEndOrbit;
            original.GroundScanEndOrbit = false;
            second.RecoveredCrewNames = original.RecoveredCrewNames;
            original.RecoveredCrewNames = null;
            second.GroundScienceClusterNode = original.GroundScienceClusterNode;
            original.GroundScienceClusterNode = null;
            second.StockHeldVesselUT = original.StockHeldVesselUT;
            second.MergedAwayUT = original.MergedAwayUT;

            // The destroyed flag is part of the terminal verdict and travels with it: left on
            // the first half it would read destroyed with no terminal, and the merge pass
            // treats a destroyed recording as sealed (never a merge target).
            if (original.VesselDestroyed)
            {
                second.VesselDestroyed = true;
                original.VesselDestroyed = false;
                ParsekLog.Verbose("Optimizer",
                    $"Split: VesselDestroyed moved with the terminal onto the second half " +
                    $"(original={original.RecordingId ?? "<no-id>"})");
            }

            // A Re-Fly slot's open/closed bit is read from the slot's effective chain
            // TIP (UnfinishedFlightClassifier.IsSlotEffectiveTipOpen), and the terminal
            // move above just made `second` that tip. The bit is terminal-keyed by
            // construction, so it must travel with the terminal: leaving `second` at
            // Recording.MergeState's Immutable default closes a slot nobody sealed and
            // RewindPointReaper then deletes its quicksave permanently.
            // COPY, not move: a stale CommittedProvisional left on the first half is
            // inert, because TryQualify accepts Immutable and CommittedProvisional
            // alike and every open/closed read goes through the tip.
            // The copy is UNCONDITIONAL (no terminal-carry gate, unlike MergeInto) and
            // carries NotCommitted too: CopySplitIdentityFields already gives the second
            // half its head's session and RP ids, so it must stay on the same
            // load-time-sweep terms as its head rather than become an Immutable orphan;
            // MergeInto refuses NotCommitted because a committed target must not claim
            // a live recorder.
            second.MergeState = original.MergeState;
            ParsekLog.Verbose("Optimizer",
                $"Split: MergeState={original.MergeState} carried with terminal=" +
                $"{(carriedTerminal.HasValue ? carriedTerminal.Value.ToString() : "<none: unconditional copy>")} " +
                $"onto the second half (original={original.RecordingId ?? "<no-id>"}; " +
                "the second half's id is assigned by the caller)");

            second.TerminalOrbitInclination = original.TerminalOrbitInclination;
            second.TerminalOrbitEccentricity = original.TerminalOrbitEccentricity;
            second.TerminalOrbitSemiMajorAxis = original.TerminalOrbitSemiMajorAxis;
            second.TerminalOrbitLAN = original.TerminalOrbitLAN;
            second.TerminalOrbitArgumentOfPeriapsis = original.TerminalOrbitArgumentOfPeriapsis;
            second.TerminalOrbitMeanAnomalyAtEpoch = original.TerminalOrbitMeanAnomalyAtEpoch;
            second.TerminalOrbitEpoch = original.TerminalOrbitEpoch;
            second.TerminalOrbitBody = original.TerminalOrbitBody;
            original.TerminalOrbitInclination = 0;
            original.TerminalOrbitEccentricity = 0;
            original.TerminalOrbitSemiMajorAxis = 0;
            original.TerminalOrbitLAN = 0;
            original.TerminalOrbitArgumentOfPeriapsis = 0;
            original.TerminalOrbitMeanAnomalyAtEpoch = 0;
            original.TerminalOrbitEpoch = 0;
            original.TerminalOrbitBody = null;

            second.TerminalPosition = original.TerminalPosition;
            original.TerminalPosition = null;

            second.TerrainHeightAtEnd = original.TerrainHeightAtEnd;
            original.TerrainHeightAtEnd = double.NaN;

            second.SurfacePos = original.SurfacePos;
            original.SurfacePos = null;

            MoveEndOfFlightFieldsToSecondHalf(original, second, splitUT);
        }

        /// <summary>
        /// The end-of-flight fields that describe the recording's END go to the second half
        /// with the terminal: the end situation text (<see cref="Recording.VesselSituation"/>,
        /// read by the timeline's spawn wording), the dock and route-transfer partner at the
        /// end boundary (<see cref="Recording.DockTargetVesselPid"/>,
        /// <see cref="Recording.TransferTargetVesselPid"/> and its
        /// <see cref="Recording.TransferKind"/>), and every route connection window that is
        /// not complete before the cut (its undock at or after the split, or not undocked).
        /// A window that closed inside the first half stays there.
        /// </summary>
        internal static void MoveEndOfFlightFieldsToSecondHalf(Recording original, Recording second, double splitUT)
        {
            if (original == null || second == null) return;
            int windowsMoved;
            int windowsKept;
            original.MoveEndOfFlightFieldsTo(second, splitUT, out windowsMoved, out windowsKept);

            if (second.VesselSituation != null || second.DockTargetVesselPid != 0
                || second.TransferTargetVesselPid != 0 || windowsMoved > 0 || windowsKept > 0)
            {
                ParsekLog.Verbose("Optimizer",
                    $"Split: end-of-flight fields moved onto the second half (original={original.RecordingId ?? "<no-id>"} " +
                    $"situation='{second.VesselSituation ?? "<none>"}' dockTarget={second.DockTargetVesselPid.ToString(CultureInfo.InvariantCulture)} " +
                    $"transferTarget={second.TransferTargetVesselPid.ToString(CultureInfo.InvariantCulture)} " +
                    $"windowsMoved={windowsMoved.ToString(CultureInfo.InvariantCulture)} windowsKept={windowsKept.ToString(CultureInfo.InvariantCulture)})");
            }
        }

        /// <summary>
        /// Splits a recording at an arbitrary UT (typically the Re-Fly rewind-point UT)
        /// into HEAD (in-place, covers [original.StartUT, splitUT]) and TIP (returned,
        /// covers [splitUT, original.EndUT]). If the splitUT falls inside an existing
        /// TrackSection the section is cloned into a head/tail pair at splitUT before
        /// delegating to <see cref="SplitAtSection"/>. The returned Recording has a
        /// fresh-but-blank state: callers must assign <c>RecordingId</c>, chain linkage,
        /// tree wiring, and sidecar files.
        ///
        /// Returns null (without mutating <paramref name="original"/>) only for bad input
        /// (null, NaN, bounds that do not strictly span splitUT) and when nothing recorded
        /// lies before splitUT. Every other shape is cut: a half with too few body-fixed
        /// samples keeps the ones it has, a cut past the last TrackSection divides the flat
        /// samples and the predicted orbit tail, and a straddling OrbitSegment is cloned into
        /// both halves (its elements describe the whole conic). The seam case logs a Warn and
        /// cuts too.
        /// </summary>
        internal static Recording SplitAtUT(Recording original, double splitUT)
        {
            // 1. Pre-conditions (fail-loud Warn + null on violation)
            if (original == null)
            {
                ParsekLog.Warn("Optimizer",
                    "SplitAtUT: precondition violation — original recording is null");
                return null;
            }
            if (double.IsNaN(splitUT))
            {
                ParsekLog.Warn("Optimizer",
                    $"SplitAtUT: precondition violation — splitUT is NaN " +
                    $"(recording={original.RecordingId})");
                return null;
            }
            double recStart = original.StartUT;
            double recEnd = original.EndUT;
            if (!(recStart < splitUT) || !(recEnd > splitUT))
            {
                ParsekLog.Warn("Optimizer",
                    $"SplitAtUT: precondition violation — recording {original.RecordingId} " +
                    $"UT bounds [{recStart.ToString("F2", CultureInfo.InvariantCulture)}," +
                    $"{recEnd.ToString("F2", CultureInfo.InvariantCulture)}] do not strictly span " +
                    $"splitUT={splitUT.ToString("F2", CultureInfo.InvariantCulture)}");
                return null;
            }

            // 2. (Removed) Orbit-segment-straddle guard. Straddling OrbitSegments are
            //    now handled in SplitAtSection's partition step by tail-cloning the
            //    straddler into TIP at startUT=splitUT (Kepler elements describe the
            //    whole conic — a value-copy plus startUT update is sufficient). See
            //    SplitAtSection step 7 and CreateTailHalfOrbitSegmentsAtSplit.

            // 3. Ensure checkpoint sections (mirrors SplitAtSection's call at line 776-779).
            //
            // Pass 2 review Opus-H2 (byte-identical contract): Ensure may
            // clip checkpoint sections, append new sections, re-sort
            // TrackSections, rebuild the flat orbit cache, and reset
            // CachedStats — all in place on `original`. The plan §r4
            // mutation-ordering rule requires "a guarded return leaves
            // the input recording byte-identical." Snapshot the affected
            // fields BEFORE Ensure so the debris guard / gap-fallback /
            // boundary-search guarded-return paths below can restore.
            //
            // Cheap on the happy path: list shallow-copies of structs,
            // never used unless we hit a guarded return. TrackSection and
            // OrbitSegment are value types; Ensure replaces struct values
            // in list slots and (for OrbitSegments rebuild) assigns a
            // fresh list reference — the snapshot captures the old
            // contents either way.
            List<TrackSection> trackSectionsPreEnsure = original.TrackSections != null
                ? new List<TrackSection>(original.TrackSections)
                : null;
            List<OrbitSegment> orbitSegmentsPreEnsure = original.OrbitSegments != null
                ? new List<OrbitSegment>(original.OrbitSegments)
                : null;
            var cachedStatsPreEnsure = original.CachedStats;
            int cachedStatsPointCountPreEnsure = original.CachedStatsPointCount;

            // invalidateSectionAnnotations: false — the derived-annotation drop is
            // part of the state RestorePreEnsureSnapshot below is supposed to undo,
            // and it cannot be undone (RemoveRecording is destructive). Every guarded
            // return here puts the sections back byte-identically, so the ordinals the
            // annotations are keyed to are unchanged and a drop would be a pure false
            // invalidation with no rewrite behind it to refit from. The committed path
            // owns the drop explicitly, after SplitAtSection lands.
            var ensureStats = RecordingStore.EnsureCheckpointSectionsForTopLevelOrbitSegments(
                original,
                markDirty: false,
                context: "RecordingOptimizer.SplitAtUT",
                invalidateSectionAnnotations: false);

            // Pass 3 review subtle gap: the prior gate keyed on
            // `ensureStats.Changed`, which is true only when sections were
            // Added / Clipped / reconciled or the flat orbit list changed. But
            // Ensure's cleanup block at OrbitSegmentCheckpointBridge.cs:188 also fires its CachedStats
            // wipe under `Changed || sorted` — a pure-re-sort case
            // (sorted=true, Changed=false) wipes CachedStats but the
            // Changed flag stays false. Restoration is cheap (list-clear +
            // AddRange of struct values), and this is only reached on
            // guarded null returns (off the hot path). Drop the gate and
            // always restore.
            void RestorePreEnsureSnapshot()
            {
                if (trackSectionsPreEnsure != null)
                {
                    if (original.TrackSections == null)
                        original.TrackSections = new List<TrackSection>(trackSectionsPreEnsure);
                    else
                    {
                        original.TrackSections.Clear();
                        original.TrackSections.AddRange(trackSectionsPreEnsure);
                    }
                }
                else
                {
                    original.TrackSections = null;
                }
                if (orbitSegmentsPreEnsure != null)
                {
                    if (original.OrbitSegments == null)
                        original.OrbitSegments = new List<OrbitSegment>(orbitSegmentsPreEnsure);
                    else
                    {
                        original.OrbitSegments.Clear();
                        original.OrbitSegments.AddRange(orbitSegmentsPreEnsure);
                    }
                }
                original.CachedStats = cachedStatsPreEnsure;
                original.CachedStatsPointCount = cachedStatsPointCountPreEnsure;
                ParsekLog.Verbose("Optimizer",
                    $"SplitAtUT: restored pre-Ensure snapshot on guarded return for " +
                    $"{original.RecordingId} (Ensure stats added={ensureStats.Added} " +
                    $"clipped={ensureStats.Clipped} changed={ensureStats.Changed})");
            }

            // 4. Find or insert TrackSection boundary at splitUT.
            //    All work happens in LOCAL variables; original.TrackSections is mutated
            //    only after every guard below passes (mutation-ordering invariant).
            const double epsilon = EffectiveState.PidPeerStartUtEpsilonSeconds;
            int sectionIndex = -1;
            bool syntheticBoundaryInserted = false;
            int straddleIndex = -1;

            if (original.TrackSections != null && original.TrackSections.Count > 0)
            {
                for (int i = 0; i < original.TrackSections.Count; i++)
                {
                    var s = original.TrackSections[i];
                    if (s.startUT <= splitUT && splitUT < s.endUT)
                    {
                        straddleIndex = i;
                        break;
                    }
                }
            }

            if (straddleIndex >= 0)
            {
                var straddle = original.TrackSections[straddleIndex];
                if (Math.Abs(straddle.startUT - splitUT) < epsilon)
                {
                    // splitUT aligns within epsilon to an existing section boundary.
                    // Use that section's index directly; no synthetic insertion.
                    sectionIndex = straddleIndex;
                }
                else
                {
                    sectionIndex = SplitStraddlingSectionAtUT(
                        original, splitUT, straddle, straddleIndex);
                    syntheticBoundaryInserted = true;
                }
            }
            else
            {
                // splitUT lies in a gap between sections (no straddling section).
                // Pick the index of the first section whose startUT >= splitUT.
                if (original.TrackSections != null)
                {
                    for (int i = 0; i < original.TrackSections.Count; i++)
                    {
                        if (original.TrackSections[i].startUT >= splitUT)
                        {
                            sectionIndex = i;
                            break;
                        }
                    }
                }
                else
                {
                    original.TrackSections = new List<TrackSection>();
                }
                if (sectionIndex < 0)
                    sectionIndex = original.TrackSections.Count;
            }

            // A cut with nothing recorded before it would leave an empty first half. A section that
            // starts within epsilon before splitUT goes to the second half whole.
            double headEndUT = sectionIndex < original.TrackSections.Count
                ? Math.Min(splitUT, original.TrackSections[sectionIndex].startUT)
                : splitUT;
            if (!HoldsAnythingBefore(original, headEndUT))
            {
                ParsekLog.Warn("Optimizer",
                    $"SplitAtUT: nothing recorded in {original.RecordingId} before splitUT=" +
                    $"{splitUT.ToString("F2", CultureInfo.InvariantCulture)}; skipping split");
                RestorePreEnsureSnapshot();
                return null;
            }

            // 5. The cut. SplitAtSection re-anchors on a section start, so a cut past the last
            //    section goes to the shared body with its own UT.
            Recording tip;
            if (sectionIndex >= original.TrackSections.Count)
            {
                ParsekLog.Verbose("Optimizer",
                    $"SplitAtUT: no section of {original.RecordingId} reaches splitUT=" +
                    $"{splitUT.ToString("F2", CultureInfo.InvariantCulture)} " +
                    $"(sectionCount={original.TrackSections.Count.ToString(CultureInfo.InvariantCulture)}); " +
                    "cutting its flat samples and orbit segments there");
                tip = SplitBeforeSection(original, sectionIndex, splitUT);
            }
            else
            {
                if (!syntheticBoundaryInserted)
                    CloseHeadAtSectionEdge(original, sectionIndex, original.TrackSections[sectionIndex].startUT);
                tip = SplitAtSection(original, sectionIndex);
            }

            // 5b. Committed path: the cut itself renumbers (and truncates) the head's
            //     sections, so the head's ordinal-keyed derived annotations are stale
            //     regardless of what the step-3 Ensure did. This is the drop the
            //     `invalidateSectionAnnotations: false` above deferred; taking it here
            //     means the guarded returns keep their annotations and the committed
            //     split loses them exactly once. The tip is a new recording id with no
            //     annotations of its own, and both halves are marked dirty by the
            //     callers, so the next sidecar write refits.
            OrbitSegmentCheckpointBridge.InvalidateSectionAnnotationsForOrdinalShift(
                original, "RecordingOptimizer.SplitAtUT");

            // 6. Success log.
            ParsekLog.Info("Optimizer",
                $"SplitAtUT: split {original.RecordingId} at UT=" +
                $"{splitUT.ToString("F2", CultureInfo.InvariantCulture)} (head=[" +
                $"{original.StartUT.ToString("F2", CultureInfo.InvariantCulture)}.." +
                $"{original.EndUT.ToString("F2", CultureInfo.InvariantCulture)}], tail=[" +
                $"{tip.StartUT.ToString("F2", CultureInfo.InvariantCulture)}.." +
                $"{tip.EndUT.ToString("F2", CultureInfo.InvariantCulture)}], " +
                $"syntheticBoundaryInserted={(syntheticBoundaryInserted ? "true" : "false")})");

            return tip;
        }

        /// <summary>
        /// Whether <paramref name="rec"/> holds a sample or an orbit from before
        /// <paramref name="cutUT"/>. Reads the payload, never a section's own start: a section can
        /// start before its first sample. The Re-Fly splitter asks the same question when a cut was
        /// refused, so the two never disagree on whether older history is at stake.
        /// </summary>
        internal static bool HoldsAnythingBefore(Recording rec, double cutUT)
        {
            if (AnyPointBefore(rec.Points, cutUT) || AnySegmentBefore(rec.OrbitSegments, cutUT))
                return true;
            if (rec.TrackSections != null)
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection section = rec.TrackSections[i];
                    if (AnyPointBefore(section.frames, cutUT) || AnyPointBefore(section.bodyFixedFrames, cutUT)
                        || AnySegmentBefore(section.checkpoints, cutUT))
                        return true;
                }
            return false;
        }

        private static bool AnyPointBefore(List<TrajectoryPoint> points, double cutUT)
        {
            if (points != null)
                for (int i = 0; i < points.Count; i++)
                    if (points[i].ut < cutUT)
                        return true;
            return false;
        }

        private static bool AnySegmentBefore(List<OrbitSegment> segments, double cutUT)
        {
            if (segments != null)
                for (int i = 0; i < segments.Count; i++)
                    if (segments[i].startUT < cutUT)
                        return true;
            return false;
        }

        private static bool HasAnyPayload(TrackSection section)
        {
            return (section.frames != null && section.frames.Count > 0)
                || (section.bodyFixedFrames != null && section.bodyFixedFrames.Count > 0)
                || (section.checkpoints != null && section.checkpoints.Count > 0);
        }

        // Interior-straddle arm of SplitAtUT: splitUT falls in the interior of an existing
        // TrackSection, which becomes a head and a tail half. Returns the tail's index.
        private static int SplitStraddlingSectionAtUT(
            Recording original,
            double splitUT,
            TrackSection straddle,
            int straddleIndex)
        {
            // splitUT falls in the interior of a section. Build head + tail
            // clones in LOCAL variables before mutating original.TrackSections.
            if (straddle.isBoundarySeam)
            {
                ParsekLog.Warn("Optimizer",
                    $"SplitAtUT: synthetic rewindUT split overriding seam protection " +
                    $"on section {straddleIndex} of recording {original.RecordingId} — " +
                    "single one-off override for re-fly commit");
            }

            // Partition straddle.checkpoints by UT (mirrors SplitAtSection
            // step 7's top-level OrbitSegment partition). Without this,
            // both halves would inherit the full pre-split checkpoints list
            // verbatim, and TrySyncFlatTrajectoryFromTrackSectionsPreservingFlatTail
            // (called downstream by SplitAtSection) could rebuild TIP's
            // OrbitSegments from those un-partitioned checkpoints via
            // RebuildOrbitSegmentsFromTrackSections, silently undoing the
            // tail-clone work A7 added to SplitAtSection. The same logic also
            // protects HEAD's `TrimFirstHalfTrackSectionsAtSplit` pass — because
            // headSection.endUT is already set to splitUT below, that pass would
            // not re-trim the head's checkpoints either. Whole pre-split
            // checkpoints go to head; whole post-split go to tail; straddlers
            // are head-trimmed (endUT clamped to splitUT) into head AND
            // tail-cloned (startUT set to splitUT) into tail. Kepler elements
            // describe the whole conic so a struct value-copy is sufficient.
            List<OrbitSegment> headCheckpoints = null;
            List<OrbitSegment> tailCheckpoints = null;
            if (straddle.checkpoints != null)
            {
                headCheckpoints = new List<OrbitSegment>();
                tailCheckpoints = new List<OrbitSegment>();
                for (int ci = 0; ci < straddle.checkpoints.Count; ci++)
                {
                    OrbitSegment cp = straddle.checkpoints[ci];
                    if (cp.endUT <= splitUT)
                    {
                        headCheckpoints.Add(cp);
                    }
                    else if (cp.startUT >= splitUT)
                    {
                        tailCheckpoints.Add(cp);
                    }
                    else
                    {
                        OrbitSegment headClone = cp;
                        headClone.endUT = splitUT;
                        headCheckpoints.Add(headClone);

                        OrbitSegment tailClone = cp;
                        tailClone.startUT = splitUT;
                        tailCheckpoints.Add(tailClone);
                    }
                }
            }

            TrackSection headSection = new TrackSection
            {
                environment = straddle.environment,
                referenceFrame = straddle.referenceFrame,
                startUT = straddle.startUT,
                endUT = splitUT,
                anchorVesselId = straddle.anchorVesselId,
                anchorRecordingId = straddle.anchorRecordingId,
                sampleRateHz = straddle.sampleRateHz,
                source = straddle.source,
                // boundaryDiscontinuityMeters: preserve the head's pre-existing value
                boundaryDiscontinuityMeters = straddle.boundaryDiscontinuityMeters,
                minAltitude = straddle.minAltitude,
                maxAltitude = straddle.maxAltitude,
                // Synthetic rewind-UT split is NOT a recorder bookkeeping artifact.
                isBoundarySeam = false,
                frames = straddle.frames != null
                    ? new List<TrajectoryPoint>() : null,
                bodyFixedFrames = straddle.bodyFixedFrames != null
                    ? new List<TrajectoryPoint>() : null,
                checkpoints = headCheckpoints,
            };
            TrackSection tailSection = new TrackSection
            {
                environment = straddle.environment,
                referenceFrame = straddle.referenceFrame,
                startUT = splitUT,
                endUT = straddle.endUT,
                anchorVesselId = straddle.anchorVesselId,
                anchorRecordingId = straddle.anchorRecordingId,
                sampleRateHz = straddle.sampleRateHz,
                source = straddle.source,
                // Tail synthetic boundary is continuous in world space.
                boundaryDiscontinuityMeters = 0f,
                minAltitude = straddle.minAltitude,
                maxAltitude = straddle.maxAltitude,
                isBoundarySeam = false,
                frames = straddle.frames != null
                    ? new List<TrajectoryPoint>() : null,
                bodyFixedFrames = straddle.bodyFixedFrames != null
                    ? new List<TrajectoryPoint>() : null,
                checkpoints = tailCheckpoints,
            };

            // Partition the section's per-section frames by UT.
            if (straddle.frames != null)
            {
                for (int fi = 0; fi < straddle.frames.Count; fi++)
                {
                    var frame = straddle.frames[fi];
                    if (frame.ut < splitUT)
                        headSection.frames.Add(frame);
                    else
                        tailSection.frames.Add(frame);
                }
            }

            // Partition body-fixed primary surface samples by UT.
            bool hadBodyFixedFrames = straddle.bodyFixedFrames != null
                && straddle.bodyFixedFrames.Count > 0;
            if (straddle.bodyFixedFrames != null)
            {
                for (int fi = 0; fi < straddle.bodyFixedFrames.Count; fi++)
                {
                    var frame = straddle.bodyFixedFrames[fi];
                    if (frame.ut < splitUT)
                        headSection.bodyFixedFrames.Add(frame);
                    else
                        tailSection.bodyFixedFrames.Add(frame);
                }
            }

            // A parent-anchored half is drawn from two body-fixed samples, so a half that is one
            // short gets the sample on the cut. A half with none keeps what it has: its stretch
            // was not drawn from the body-fixed samples before the cut either.
            if (hadBodyFixedFrames)
            {
                bool headShort = headSection.bodyFixedFrames.Count == 1;
                bool tailShort = tailSection.bodyFixedFrames.Count == 1;
                bool headClosed = headShort && TryAddSampleAtCut(headSection.bodyFixedFrames,
                    tailSection.bodyFixedFrames, splitUT, relativeOffsets: false, toHead: true);
                bool tailOpened = tailShort && TryAddSampleAtCut(headSection.bodyFixedFrames,
                    tailSection.bodyFixedFrames, splitUT, relativeOffsets: false, toHead: false);
                bool offsets = straddle.referenceFrame == ReferenceFrame.Relative;
                if (headClosed)
                    TryAddSampleAtCut(headSection.frames, tailSection.frames, splitUT, offsets, toHead: true);
                // The section ends just after the cut with no sample left in it (lane SWL-4: a cut
                // 0.04 s before the edge): its neighbour is the first sample of the section that
                // follows without a gap.
                else if (headShort && tailSection.bodyFixedFrames.Count == 0
                    && straddleIndex + 1 < original.TrackSections.Count
                    && Math.Abs(original.TrackSections[straddleIndex + 1].startUT - straddle.endUT)
                        <= EffectiveState.PidPeerStartUtEpsilonSeconds)
                    headClosed = CloseHeadFromNextSection(
                        original.RecordingId, headSection, original.TrackSections[straddleIndex + 1], splitUT);
                if (tailOpened)
                    TryAddSampleAtCut(headSection.frames, tailSection.frames, splitUT, offsets, toHead: false);
                if (headClosed || tailOpened || headSection.bodyFixedFrames.Count < 2
                    || tailSection.bodyFixedFrames.Count < 2)
                {
                    ParsekLog.Verbose("Optimizer",
                        $"SplitAtUT: {(headClosed || tailOpened ? "added the" : "added no")} sample on the cut at UT=" +
                        $"{splitUT.ToString("F2", CultureInfo.InvariantCulture)} to section {straddleIndex} of " +
                        $"{original.RecordingId} (head={(headClosed ? "true" : "false")}, " +
                        $"tail={(tailOpened ? "true" : "false")}); body-fixed samples " +
                        $"head={headSection.bodyFixedFrames.Count.ToString(CultureInfo.InvariantCulture)} " +
                        $"tail={tailSection.bodyFixedFrames.Count.ToString(CultureInfo.InvariantCulture)}");
                }
            }

            // A first half that starts before its first sample holds nothing: the section then
            // belongs to the second half alone.
            if (!HasAnyPayload(headSection) && HasAnyPayload(tailSection))
            {
                original.TrackSections[straddleIndex] = tailSection;
                ParsekLog.Verbose("Optimizer",
                    $"SplitAtUT: section {straddleIndex} of {original.RecordingId} has no sample before UT=" +
                    $"{splitUT.ToString("F2", CultureInfo.InvariantCulture)}; it starts at the cut");
                return straddleIndex;
            }

            original.TrackSections[straddleIndex] = headSection;
            original.TrackSections.Insert(straddleIndex + 1, tailSection);
            return straddleIndex + 1;
        }

        private static void TrimFirstHalfTrackSectionsAtSplit(
            List<TrackSection> trackSections,
            double splitUT)
        {
            if (trackSections == null || trackSections.Count == 0)
                return;

            for (int i = trackSections.Count - 1; i >= 0; i--)
            {
                TrackSection section = trackSections[i];
                if (section.startUT >= splitUT)
                {
                    trackSections.RemoveAt(i);
                    continue;
                }

                if (section.endUT > splitUT)
                {
                    if (TryTrimTrackSectionPayload(ref section, splitUT))
                        trackSections[i] = section;
                    else
                        trackSections.RemoveAt(i);
                }
            }
        }

        private static void TrimFirstHalfOrbitSegmentsAtSplit(
            List<OrbitSegment> orbitSegments,
            double splitUT)
        {
            if (orbitSegments == null || orbitSegments.Count == 0)
                return;

            for (int i = orbitSegments.Count - 1; i >= 0; i--)
            {
                OrbitSegment segment = orbitSegments[i];
                if (segment.startUT >= splitUT)
                {
                    orbitSegments.RemoveAt(i);
                    continue;
                }

                if (segment.endUT > splitUT)
                {
                    segment.endUT = splitUT;
                    if (segment.endUT > segment.startUT)
                        orbitSegments[i] = segment;
                    else
                        orbitSegments.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Returns tail clones of every OrbitSegment in <paramref name="originalSegments"/>
        /// that straddles <paramref name="splitUT"/> (i.e., <c>seg.startUT &lt; splitUT
        /// &lt; seg.endUT</c>). Each clone is a value-copy of the original struct with
        /// <c>startUT</c> set to <paramref name="splitUT"/> and <c>endUT</c> unchanged.
        ///
        /// All other fields (inclination, eccentricity, semiMajorAxis, LAN, AoP,
        /// meanAnomalyAtEpoch, epoch, bodyName, isPredicted, orbitalFrameRotation,
        /// angularVelocity) are preserved because the Kepler elements describe the
        /// WHOLE conic — only the UT range slices it. Non-straddling segments are
        /// NOT included in the output; those are partitioned by the caller's
        /// whole-segment moves and head-half trim. Symmetric counterpart to
        /// <see cref="TrimFirstHalfOrbitSegmentsAtSplit"/>.
        ///
        /// Output ordering mirrors input ordering: clones are emitted in the order
        /// their originals appear in <paramref name="originalSegments"/>.
        /// </summary>
        private static List<OrbitSegment> CreateTailHalfOrbitSegmentsAtSplit(
            List<OrbitSegment> originalSegments,
            double splitUT)
        {
            var clones = new List<OrbitSegment>();
            if (originalSegments == null || originalSegments.Count == 0)
                return clones;

            for (int i = 0; i < originalSegments.Count; i++)
            {
                OrbitSegment seg = originalSegments[i];
                if (seg.startUT < splitUT && seg.endUT > splitUT)
                {
                    // Value-copy of the struct duplicates every Kepler element.
                    OrbitSegment tail = seg;
                    tail.startUT = splitUT;
                    // tail.endUT unchanged.
                    clones.Add(tail);
                }
            }
            return clones;
        }

        /// <summary>
        /// Re-indexes ChainIndex for all branch-0 recordings with the given ChainId.
        /// Sorts by <see cref="ChainOrderUT"/> (StartUT, except for a member whose StartUT is
        /// only the 0.0 fallback), then by the previous ChainIndex and the recording id for a
        /// deterministic order on ties, and assigns sequential indices starting from 0.
        /// </summary>
        internal static void ReindexChain(IReadOnlyList<Recording> committed, string chainId)
        {
            if (committed == null || string.IsNullOrEmpty(chainId)) return;

            var members = new List<Recording>();
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i].ChainId == chainId && committed[i].ChainBranch == 0)
                    members.Add(committed[i]);
            }

            int fallbackOrdered = 0;
            var keys = new Dictionary<Recording, double>(members.Count);
            for (int i = 0; i < members.Count; i++)
            {
                bool usedFallback;
                keys[members[i]] = ChainOrderUT(members[i], out usedFallback);
                if (usedFallback)
                    fallbackOrdered++;
            }

            members.Sort((a, b) =>
            {
                int cmp = keys[a].CompareTo(keys[b]);
                if (cmp != 0) return cmp;
                cmp = a.ChainIndex.CompareTo(b.ChainIndex);
                if (cmp != 0) return cmp;
                return string.CompareOrdinal(a.RecordingId ?? "", b.RecordingId ?? "");
            });
            for (int i = 0; i < members.Count; i++)
                members[i].ChainIndex = i;

            ParsekLog.Verbose("Optimizer",
                $"ReindexChain: chainId={chainId}, {members.Count} branch-0 members re-indexed" +
                (fallbackOrdered > 0
                    ? $" ({fallbackOrdered.ToString(CultureInfo.InvariantCulture)} with no trajectory payload " +
                      "or explicit start, ordered by first track section start, else last)"
                    : ""));
        }

        /// <summary>
        /// The UT a chain member is ordered by in <see cref="ReindexChain"/>. A member with
        /// trajectory payload or an explicit start orders by <see cref="Recording.StartUT"/>
        /// as always. A member with neither has a StartUT that is only the 0.0 fallback, not a
        /// time, so ordering by it put a payload-less segment FIRST
        /// (OPTIMIZER-SPLIT-EMPTY-TAIL-INDEXED-FIRST); it orders by its first track section's
        /// start instead, and with no section it goes last
        /// (<paramref name="usedFallback"/> true for both).
        /// </summary>
        internal static double ChainOrderUT(Recording rec, out bool usedFallback)
        {
            usedFallback = false;
            if (rec == null)
            {
                usedFallback = true;
                return double.PositiveInfinity;
            }
            if (rec.HasActualTrajectoryBounds || !double.IsNaN(rec.ExplicitStartUT))
                return rec.StartUT;

            usedFallback = true;
            if (rec.TrackSections != null && rec.TrackSections.Count > 0)
                return rec.TrackSections[0].startUT;
            return double.PositiveInfinity;
        }

        #region Private helpers

        private static int CountPredictedOrbitSegments(List<OrbitSegment> orbitSegments)
        {
            if (orbitSegments == null)
                return 0;

            int count = 0;
            for (int i = 0; i < orbitSegments.Count; i++)
            {
                if (orbitSegments[i].isPredicted)
                    count++;
            }

            return count;
        }

        /// <summary>
        /// Returns a coarse environment class for split decisions. ExoPropulsive and
        /// ExoBallistic are treated as the same class ("exo") — engine on/off cycles
        /// happen too frequently to be meaningful split boundaries. The optimizer splits
        /// at Atmospheric↔Exo, Exo↔Approach, Approach↔Surface transitions.
        /// Approach is its own class so landing/takeoff on airless bodies can be looped.
        /// </summary>

        /// <summary>
        /// Returns true if two adjacent TrackSections have different celestial bodies.
        /// Detects SOI transitions. Same-class ExoBallistic coast transitions are kept
        /// cohesive by the optimizer split predicate and surfaced through display labels
        /// instead; ExoPropulsive body boundaries still split.
        /// Uses orbit segment body if available, otherwise first trajectory point body.
        /// </summary>
        /// <summary>
        /// The body-fixed point a split's second half starts from: its first section's first
        /// Absolute frame, or a Relative section's first body-fixed shadow, else the first
        /// flat point. Pure.
        /// </summary>
        internal static TrajectoryPoint ResolveSecondHalfStartPoint(Recording second)
        {
            if (second.TrackSections != null && second.TrackSections.Count > 0)
            {
                TrackSection first = second.TrackSections[0];
                if (first.referenceFrame == ReferenceFrame.Absolute
                    && first.frames != null && first.frames.Count > 0)
                    return first.frames[0];
                if (first.referenceFrame == ReferenceFrame.Relative
                    && first.bodyFixedFrames != null && first.bodyFixedFrames.Count > 0)
                    return first.bodyFixedFrames[0];
            }
            return second.Points[0];
        }

        internal static bool SectionBodyChanged(TrackSection prev, TrackSection next)
        {
            string prevBody = GetSectionBody(prev);
            string nextBody = GetSectionBody(next);
            if (string.IsNullOrEmpty(prevBody) || string.IsNullOrEmpty(nextBody))
                return false;
            return prevBody != nextBody;
        }

        /// <summary>
        /// Rule 3 of the §3 ordering: a body change that is really one cohesive
        /// transfer coast must not split the recording.
        ///
        /// TWO WAYS TO QUALIFY, and the second one was added 2026-08-12 by
        /// OPTIMIZER-SPLIT-DEFEATS-REAIM-CLASSIFIER (plan:
        /// docs/dev/done/plans/optimizer-split-transfer-cohesion.md, Design A):
        ///
        ///   (a) both sides raw ExoBallistic — the original rule, unchanged;
        ///   (b) both sides Exo CLASS *and* both sections OrbitalCheckpoint-framed
        ///       — an ON-RAILS SOI traversal.
        ///
        /// WHY (b) IS SOUND, measured rather than argued. A packed/on-rails vessel
        /// cannot thrust: stock KSP does not run engines on rails. So an
        /// ExoPropulsive label on a checkpoint-framed section is recorder
        /// bookkeeping, not "engine firing at the crossing". The measured instance
        /// that motivated this: on the committed dres-orbit-recorded fixture,
        /// section 28 is env=ExoPropulsive ref=OrbitalCheckpoint and its single
        /// ORBIT_SEGMENT payload is BYTE-IDENTICAL to its ExoBallistic
        /// predecessor's (the same Kerbin escape hyperbola, ecc 2.3601122370442775)
        /// — no burn altered the conic. Rule 3's raw-env test nonetheless declined,
        /// the boundary fell through to rule 4, the interplanetary recording split
        /// at its Kerbin→Sun handoff, and the re-aim classifier then found no
        /// member holding parking + heliocentric coast + arrival, so a real
        /// Kerbin→Dres transfer replayed FAITHFUL instead of re-aimed.
        ///
        /// THE PREMISE IS STOCK-ONLY, and worth naming: "packed means coasting" holds
        /// because stock KSP does not run engines on rails. A mod that thrusts while
        /// packed (PersistentThrust and friends) would make a genuinely POWERED
        /// on-rails traversal read as cohesive here. That is an accepted limit rather
        /// than an oversight -- the alternative is splitting every real on-rails SOI
        /// crossing on a stock install to guard a modded case -- but it is the first
        /// thing to re-read if a modded-install report ever describes a transfer that
        /// should have split and did not.
        ///
        /// WHAT THIS DELIBERATELY DOES NOT CHANGE: a genuine physics-frame burn
        /// straddling an SOI crossing (ReferenceFrame.Absolute on either side)
        /// still splits, because that is a real gameplay event at the boundary.
        /// That contract is pinned by
        /// RecordingOptimizerTests.Persistence_BodyChange_ExoPropulsiveCrossing_Splits
        /// and by the §3 calibration row "SOI traversal while burning → split";
        /// OptimizerTransferCohesionTests.E3_PhysicsFramedExoBodyChange_* asserts it
        /// from the other side. The reason vocabulary is unchanged
        /// (SuppressedExoCoastBodyChange), so no log or analyzer surface moves.
        /// </summary>
        private static bool ShouldKeepCohesiveCrossBodyExoCoast(
            TrackSection prev,
            TrackSection next,
            int prevClass,
            int nextClass)
        {
            if (prevClass != ExoSplitClass || nextClass != ExoSplitClass)
                return false;

            // (a) The original rule: a ballistic coast across the boundary.
            if (prev.environment == SegmentEnvironment.ExoBallistic
                && next.environment == SegmentEnvironment.ExoBallistic)
                return true;

            // (b) An on-rails traversal. Checkpoint-framed on BOTH sides means the
            // vessel was packed across the handoff, so whatever env label the
            // recorder stamped, it was coasting.
            return prev.referenceFrame == ReferenceFrame.OrbitalCheckpoint
                && next.referenceFrame == ReferenceFrame.OrbitalCheckpoint;
        }

        private static string GetSectionBody(TrackSection section)
        {
            if (section.checkpoints != null && section.checkpoints.Count > 0)
                return section.checkpoints[0].bodyName;
            if (section.frames != null && section.frames.Count > 0)
                return section.frames[0].bodyName;
            return null;
        }

        private static bool IsEvaRecording(Recording rec)
        {
            return rec != null && !string.IsNullOrEmpty(rec.EvaCrewName);
        }

        internal static bool CanMergeContinuousEvaAtmoSurfaceBoundary(Recording a, Recording b)
        {
            if (!HasSameEvaIdentity(a, b)) return false;
            if (!TryGetCommonRecordingBody(a, b, out _)) return false;
            if (!IsAtmoSurfacePhasePair(a.SegmentPhase, b.SegmentPhase)) return false;
            if (!HasContinuousBoundaryTiming(a.EndUT, b.StartUT)) return false;
            return true;
        }

        private static bool HasSameEvaIdentity(Recording a, Recording b)
        {
            if (!IsEvaRecording(a) || !IsEvaRecording(b)) return false;
            if (a.EvaCrewName != b.EvaCrewName) return false;

            if ((!string.IsNullOrEmpty(a.ParentRecordingId) || !string.IsNullOrEmpty(b.ParentRecordingId))
                && a.ParentRecordingId != b.ParentRecordingId)
                return false;

            if (a.VesselPersistentId != 0 && b.VesselPersistentId != 0
                && a.VesselPersistentId != b.VesselPersistentId)
                return false;

            return true;
        }

        private static bool TryGetCommonRecordingBody(Recording a, Recording b, out string bodyName)
        {
            bodyName = null;
            string bodyA = GetRecordingBody(a);
            string bodyB = GetRecordingBody(b);
            if (string.IsNullOrEmpty(bodyA) || string.IsNullOrEmpty(bodyB) || bodyA != bodyB)
                return false;
            bodyName = bodyA;
            return true;
        }

        private static string GetRecordingBody(Recording rec)
        {
            if (rec == null) return null;
            if (!string.IsNullOrEmpty(rec.SegmentBodyName))
                return rec.SegmentBodyName;
            if (rec.Points != null)
            {
                for (int i = 0; i < rec.Points.Count; i++)
                {
                    if (!string.IsNullOrEmpty(rec.Points[i].bodyName))
                        return rec.Points[i].bodyName;
                }
            }
            if (!string.IsNullOrEmpty(rec.StartBodyName))
                return rec.StartBodyName;
            return null;
        }

        private static bool ShouldKeepContinuousEvaAtmoSurfaceTogether(Recording rec, int sectionIndex)
        {
            if (!IsEvaRecording(rec)) return false;
            var prev = rec.TrackSections[sectionIndex - 1];
            var next = rec.TrackSections[sectionIndex];
            if (!IsAtmoSurfaceEnvironmentPair(prev.environment, next.environment)) return false;
            if (!TryGetCommonSectionBody(rec, prev, next, out _)) return false;
            if (!HasContinuousBoundaryTiming(prev.endUT, next.startUT)) return false;
            return true;
        }

        private static bool TryGetCommonSectionBody(
            Recording rec, TrackSection prev, TrackSection next, out string bodyName)
        {
            bodyName = null;
            string prevBody = GetSectionBody(rec, prev);
            string nextBody = GetSectionBody(rec, next);
            if (string.IsNullOrEmpty(prevBody) || string.IsNullOrEmpty(nextBody) || prevBody != nextBody)
                return false;
            bodyName = prevBody;
            return true;
        }

        private static string GetSectionBody(Recording rec, TrackSection section)
        {
            string body = GetSectionBody(section);
            if (!string.IsNullOrEmpty(body))
                return body;

            if (rec?.Points != null)
            {
                for (int i = 0; i < rec.Points.Count; i++)
                {
                    if (rec.Points[i].ut >= section.startUT && !string.IsNullOrEmpty(rec.Points[i].bodyName))
                        return rec.Points[i].bodyName;
                }

                for (int i = rec.Points.Count - 1; i >= 0; i--)
                {
                    if (!string.IsNullOrEmpty(rec.Points[i].bodyName))
                        return rec.Points[i].bodyName;
                }
            }

            return null;
        }

        private static bool IsAtmoSurfacePhasePair(string phaseA, string phaseB)
        {
            return (phaseA == "atmo" && phaseB == "surface")
                || (phaseA == "surface" && phaseB == "atmo");
        }

        private static bool IsAtmoSurfaceEnvironmentPair(SegmentEnvironment a, SegmentEnvironment b)
        {
            int classA = SplitEnvironmentClass(a);
            int classB = SplitEnvironmentClass(b);
            return (classA == 0 && classB == 2) || (classA == 2 && classB == 0);
        }

        private static bool HasContinuousBoundaryTiming(double earlierEndUT, double laterStartUT)
        {
            double delta = laterStartUT - earlierEndUT;
            if (delta > MaxEvaBoundaryGapSeconds) return false;
            if (delta < -MaxEvaBoundaryOverlapSeconds) return false;
            return true;
        }

        private static void NormalizeContinuousEvaBoundaryMerge(Recording target)
        {
            if (target.TrackSections != null && target.TrackSections.Count > 1)
            {
                target.TrackSections = FlightRecorder.StableSortByUT(target.TrackSections, s => s.startUT);
                TrimOverlappingSectionFrames(target.TrackSections);
            }

            bool rebuilt = TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(
                target, allowRelativeSections: true);

            if (!rebuilt && target.Points != null && target.Points.Count > 1)
                target.Points = FlightRecorder.StableSortByUT(target.Points, p => p.ut);
        }

        private static void TrimOverlappingSectionFrames(List<TrackSection> trackSections)
        {
            double? previousEndUT = null;

            for (int i = 0; i < trackSections.Count; i++)
            {
                var section = trackSections[i];
                if ((section.referenceFrame == ReferenceFrame.Absolute
                        || section.referenceFrame == ReferenceFrame.Relative)
                    && section.frames != null
                    && section.frames.Count > 0)
                {
                    section.frames = FlightRecorder.StableSortByUT(section.frames, p => p.ut);

                    if (previousEndUT.HasValue)
                    {
                        int firstKeep = 0;
                        while (firstKeep < section.frames.Count
                            && section.frames[firstKeep].ut <= previousEndUT.Value)
                        {
                            firstKeep++;
                        }

                        if (firstKeep >= section.frames.Count)
                            section.frames = new List<TrajectoryPoint>();
                        else if (firstKeep > 0)
                            section.frames = section.frames.GetRange(firstKeep, section.frames.Count - firstKeep);
                    }

                    TrimRelativeBodyFixedPrimaryForLeadingOverlap(ref section, previousEndUT);

                    if (section.frames.Count > 0)
                    {
                        section.startUT = section.frames[0].ut;
                        section.endUT = section.frames[section.frames.Count - 1].ut;
                        previousEndUT = section.endUT;
                    }
                }

                trackSections[i] = section;
            }
        }

        internal static int SplitEnvironmentClass(SegmentEnvironment env)
        {
            switch (env)
            {
                case SegmentEnvironment.Atmospheric: return AtmosphericSplitClass;
                case SegmentEnvironment.ExoPropulsive: return ExoSplitClass;
                case SegmentEnvironment.ExoBallistic: return ExoSplitClass;
                case SegmentEnvironment.SurfaceMobile: return SurfaceSplitClass;
                case SegmentEnvironment.SurfaceStationary: return SurfaceSplitClass;
                case SegmentEnvironment.Approach: return ApproachSplitClass;
                default: return (int)env;
            }
        }

        /// <summary>
        /// Moves every event at or past the cut from <paramref name="source"/> to the front of
        /// <paramref name="target"/>, keeping the order on both sides. One walk over the list:
        /// a recording can hold over 100,000 part events, and moving them one by one shifts
        /// the whole list each time (todo WARP-FLICKER-SPLIT-FREEZE). An event whose UT is not
        /// a number stays with the first half.
        /// </summary>
        internal static void MoveEventsFromCut<T>(
            List<T> source, List<T> target, double splitUT, Func<T, double> utOf)
        {
            if (source == null) return;
            List<T> moved = null;
            int kept = 0;
            for (int i = 0; i < source.Count; i++)
            {
                T evt = source[i];
                if (utOf(evt) >= splitUT)
                    (moved ?? (moved = new List<T>())).Add(evt);
                else
                    source[kept++] = evt;
            }
            if (moved == null) return;
            source.RemoveRange(kept, source.Count - kept);
            target.InsertRange(0, moved);
        }

        private static void StripEventsPastUT(List<PartEvent> events, double ut)
        {
            if (events == null) return;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                if (events[i].ut > ut) events.RemoveAt(i);
                else break;
            }
        }

        private static void StripEventsPastUT(List<SegmentEvent> events, double ut)
        {
            if (events == null) return;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                if (events[i].ut > ut) events.RemoveAt(i);
                else break;
            }
        }

        private static void StripEventsPastUT(List<FlagEvent> events, double ut)
        {
            if (events == null) return;
            for (int i = events.Count - 1; i >= 0; i--)
            {
                if (events[i].ut > ut) events.RemoveAt(i);
                else break;
            }
        }

        private static bool GroupsEqual(List<string> a, List<string> b)
        {
            bool aEmpty = a == null || a.Count == 0;
            bool bEmpty = b == null || b.Count == 0;
            if (aEmpty && bEmpty) return true;
            if (aEmpty != bEmpty) return false;

            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        #endregion
    }
}
