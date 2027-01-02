using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    // Past-end completion, loop first-run spawn and the spawn-at-recording-end decision.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// Bug #433: decide whether a skipped-ghost trajectory should still fire
        /// PlaybackCompleted at past-end. Only the PlaybackEnabled=false cause is
        /// career-neutral (visibility toggle) and must drive the policy's spawn
        /// branch; !hasData / externalVesselSuppressed are structural and must
        /// silently skip as before.
        ///
        /// Mirrors the visible-path contract in GhostPlaybackEngine at two points:
        ///   - "has renderable data" matches HasRenderableGhostData (Points OR
        ///     OrbitSegments OR SurfacePos) so orbit-only and surface-only
        ///     recordings still complete when hidden.
        ///   - past-end comparisons are strict (`&gt;`), same as the visible path
        ///     at GhostPlaybackEngine.cs `pastEnd = ctx.currentUT &gt; traj.EndUT`
        ///     and `pastEffectiveEnd = ctx.currentUT &gt; f.chainEndUT`, so the
        ///     toggle does not shift completion timing by a frame.
        ///
        /// Pure predicate — accepts pre-collected set-membership booleans so the
        /// engine can pass `HashSet.Contains` results without exposing the set.
        /// </summary>
        internal static bool ShouldFireHiddenPastEndCompletion(
            IPlaybackTrajectory traj,
            TrajectoryPlaybackFlags flags,
            double currentUT,
            bool completionAlreadyFired,
            bool earlyDebrisCompletion)
        {
            if (traj == null) return false;
            if (completionAlreadyFired || earlyDebrisCompletion) return false;
            if (traj.PlaybackEnabled) return false; // only the visibility-hidden cause
            if (!GhostPlaybackEngine.HasRenderableGhostData(traj)) return false;
            bool pastEnd = currentUT > traj.EndUT;
            bool pastEffectiveEnd = currentUT > flags.chainEndUT;
            return pastEnd || pastEffectiveEnd;
        }

        /// <summary>
        /// Loop first-run-is-real (design 2.2 principle 9, 12.7; operator ruling
        /// 2026-09-23 on LOOP-ARMED-REWIND-LEAVES-ZERO-VESSELS): the first chronological
        /// run of a looping recording is the real run, so when the live playhead crosses
        /// the recording's own EndUT its terminal vessel spawns exactly as a non-looping
        /// recording's would. A looping index (a mission loop-unit member, or a
        /// per-recording LoopPlayback) is routed to its loop renderer ABOVE the ordinary
        /// past-end completion in flight and at the Space Center, so this is the only
        /// spawn seam it has, and loop cycles never reach it.
        ///
        /// "First" is the recording's timeline position, not a cycle count: the check
        /// keys on the real UT against the recording's EndUT, never on a loop clock.
        /// Every other gate is the normal one, folded into <paramref name="spawnEligible"/>
        /// by the caller (VesselSpawned, the replay-scope history gate, the chain rules,
        /// the #573 rewind block), so after the one spawn
        /// VesselSpawned=true keeps every later cycle ghost-only, and a Rewind-to-Launch
        /// strip (which resets VesselSpawned) re-arms exactly one spawn.
        /// <paramref name="alreadyAttempted"/> is the caller's one-shot latch, cleared
        /// when the playhead returns before the recording.
        ///
        /// Returns false for a non-looping index: the ordinary past-end completion owns it.
        /// </summary>
        internal static bool ShouldAttemptLoopFirstRunSpawn(
            bool loopDriven,
            bool spawnEligible,
            double currentUT,
            double recordingEndUT,
            bool alreadyAttempted)
        {
            if (!loopDriven) return false;
            if (alreadyAttempted) return false;
            if (!spawnEligible) return false;
            return currentUT > recordingEndUT;
        }

        /// <summary>
        /// The one Info line for a chain-with-a-looped-phase tip spawn (design 12.7, operator
        /// ruling 2026-09-27 on LOOPING-CHAIN-FIRST-RUN-TIP-NEVER-SPAWNS): the chain's first
        /// run is real, so its tip spawns once and later loop replays stay ghost-only.
        /// Returns null when <paramref name="chainLooping"/> is false (an ordinary spawn,
        /// which its scene logs on its own). Invariant culture: tests read it.
        /// </summary>
        internal static string FormatChainLoopFirstRunSpawn(
            string scene, int index, Recording rec, double currentUT, bool chainLooping)
        {
            if (!chainLooping || rec == null) return null;
            var ic = CultureInfo.InvariantCulture;
            return "Chain loop first-run spawn: #" + index.ToString(ic)
                + " \"" + (rec.VesselName ?? "?") + "\" id=" + (rec.RecordingId ?? "(none)")
                + " chain=" + (rec.ChainId ?? "(none)")
                + " tipLooping=" + (rec.LoopPlayback ? "true" : "false")
                + " scene=" + (scene ?? "?")
                + " UT=" + currentUT.ToString("F2", ic)
                + " endUT=" + rec.EndUT.ToString("F2", ic)
                + " (a chain with a looped phase keeps its first run real: the tip spawns once,"
                + " later loop replays stay ghost-only)";
        }

        /// <summary>
        /// Logs <see cref="FormatChainLoopFirstRunSpawn"/> when it applies. Rate-limited per
        /// recording so a spawn that retries (a blocked or deferred spawn) prints once.
        /// </summary>
        internal static void LogChainLoopFirstRunSpawn(
            string subsystem, string scene, int index, Recording rec, double currentUT, bool chainLooping)
        {
            string line = FormatChainLoopFirstRunSpawn(scene, index, rec, currentUT, chainLooping);
            if (line == null) return;
            ParsekLog.InfoRateLimited(
                subsystem, "chain-loop-first-run|" + (rec.RecordingId ?? "(none)"), line);
        }

        /// <summary>
        /// BUG-B replay-scope gate, split by purpose. A loop member (explicit live-replay
        /// opt-in) RENDERS regardless of replay scope, but its terminal SPAWN is the first
        /// run's real spawn and obeys the same scope gate as any recording
        /// (<see cref="ShouldAttemptLoopFirstRunSpawn"/>). A recording of the active re-fly
        /// session's own tree (<see cref="IsInReFlySessionTree"/>) is exempt from both; every
        /// other recording keeps the gate while a re-fly is active, exactly as after a plain
        /// rewind. <paramref name="scopeHistorical"/> is
        /// <c>PlaybackScopeTracker.IsHistoricalNeverReplayed</c> for the recording.
        /// </summary>
        internal static bool ResolveHistoricalNeverReplayed(
            bool loopingLike,
            bool inReFlySessionTree,
            bool scopeHistorical,
            bool forSpawn)
        {
            if (inReFlySessionTree) return false;
            if (loopingLike && !forSpawn) return false;
            return scopeHistorical;
        }

        /// <summary>
        /// True when <paramref name="rec"/> belongs to the tree the active re-fly session
        /// <paramref name="marker"/> re-flies. Only that tree's recordings straddle the rewind
        /// point with their vessels stripped from the loaded world (the post-load strip touches
        /// the rewind point's slots only), so only they must replay and spawn although the
        /// replay-scope latch never saw their start. Any other committed recording is gated
        /// as after a plain rewind: its vessel is either live in the loaded save or long gone.
        /// A marker with no tree id (never written by a current build) keeps the old
        /// whole-world exemption rather than suppressing the session's own siblings.
        /// </summary>
        internal static bool IsInReFlySessionTree(ReFlySessionMarker marker, Recording rec)
        {
            if (marker == null || rec == null) return false;
            if (string.IsNullOrEmpty(marker.TreeId)) return true;
            return string.Equals(rec.TreeId, marker.TreeId, StringComparison.Ordinal);
        }

        #region Spawn-at-Recording-End Decision

        /// <summary>
        /// Determines whether spawn should be suppressed because the recording
        /// is an intermediate link in a ghost chain (not the chain tip).
        /// Returns (suppressed, reason). Called BEFORE ShouldSpawnAtRecordingEnd
        /// by the playback controller (Phase 6b).
        ///
        /// A terminated chain's tip needs no arm here: a chain is terminated only when
        /// its tip's terminal is one <see cref="GhostChainWalker.IsChainTerminatingTerminal"/>
        /// names, and none of those is spawnable, so ShouldSpawnAtRecordingEnd already
        /// refuses that tip by its own terminal (the two sets are pinned disjoint by
        /// ChainSpawnSuppressionTests).
        /// </summary>
        internal static (bool suppressed, string reason) ShouldSuppressSpawnForChain(
            Dictionary<uint, GhostChain> chains, Recording rec)
        {
            if (chains == null || chains.Count == 0)
                return (false, "");

            if (GhostChainWalker.IsIntermediateChainLink(chains, rec))
            {
                // Per-frame per-recording — rate-limit to avoid log spam
                ParsekLog.VerboseRateLimited("ChainWalker", $"chain-suppress-{rec.RecordingId}",
                    $"Intermediate spawn suppressed: rec={rec.RecordingId} vessel={rec.VesselName}");
                return (true, "intermediate ghost chain link");
            }

            return (false, "");
        }

        /// <summary>
        /// Terminal states that produce a real vessel via ShouldSpawnAtRecordingEnd
        /// when no other suppression applies. The set is intentionally narrow:
        /// every other terminal (SubOrbital, Destroyed, Recovered, Docked, Boarded,
        /// and any future addition) means the ghost playback is the final visible
        /// trajectory — nothing replaces it.
        ///
        /// Used both here (gating spawn) and in
        /// RecordingOptimizer.TailPreservesTerminalSpawnState (gating tail trim):
        /// trimming the boring tail is only safe when a spawned vessel takes over
        /// from the trim UT onward. For non-spawnable terminals the tail IS the
        /// playback the player sees, so it must be preserved.
        /// </summary>
        /// <summary>
        /// The recording-level spawnable-terminal test: a spawnable terminal state
        /// (<see cref="IsSpawnableTerminal(TerminalState)"/>), or a SubOrbital that is an
        /// escape trajectory (<see cref="Recording.IsEscapeTrajectoryTerminal(Recording)"/>,
        /// owner ruling Q10). Every consumer that asks "does this recording end in a vessel
        /// that spawns" reads this, so an escape is never treated as a crash or a ghost-only.
        /// </summary>
        internal static bool HasSpawnableTerminal(Recording rec)
        {
            return rec != null
                && rec.TerminalStateValue.HasValue
                && (IsSpawnableTerminal(rec.TerminalStateValue.Value)
                    || Recording.IsEscapeTrajectoryTerminal(rec));
        }

        internal static bool IsSpawnableTerminal(TerminalState ts)
        {
            switch (ts)
            {
                case TerminalState.Orbiting:
                case TerminalState.Landed:
                case TerminalState.Splashed:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Maps a snapshot's <c>sit</c> value (a KSP <c>Vessel.Situations</c> NAME, which
        /// is what <c>ProtoVessel.Save</c> writes) to the <see cref="TerminalState"/> the
        /// finalize path would have stamped for that situation. Returns false when the
        /// value is missing or is not a situation this build knows.
        ///
        /// <para><b>This table is a MIRROR of
        /// <c>RecordingTree.DetermineTerminalState(int)</c> and must not drift from it.</b>
        /// That method is the one the Finalized route runs, keyed by the situation's
        /// integer value; this one is keyed by the NAME because an un-finalized recording
        /// has no live vessel left to ask — only its snapshot. The tie is enforced
        /// MECHANICALLY rather than by this comment:
        /// <c>SpawnSafetyNetTests.SituationNameMapping_MirrorsDetermineTerminalState</c>
        /// walks every <c>Vessel.Situations</c> value and asserts the two agree, so adding
        /// a situation to one and not the other reds. The int-keyed method additionally
        /// Warn-logs its unknown default; this one stays silent and returns false, because
        /// it is called from a per-frame spawn predicate.</para>
        ///
        /// <para>The caller decides what an unmappable value means.
        /// <see cref="ShouldSpawnAtRecordingEnd"/> treats it as NO EVIDENCE and leaves
        /// its answer unchanged — see the scope-boundary comment there. Note this
        /// differs from the int-keyed method, which Warn-logs and defaults unknown to
        /// <c>SubOrbital</c>; it has a live vessel and so a real reading to fall back
        /// on, where an absent snapshot field is the absence of a reading.</para>
        /// </summary>
        internal static bool TryMapSituationNameToTerminalState(
            string situationName, out TerminalState terminal)
        {
            terminal = TerminalState.SubOrbital;
            if (string.IsNullOrEmpty(situationName))
                return false;

            // Stock writes the names exactly as below, so the spelling clean-up (a string per
            // call, on a per-frame predicate) runs only for a name that is not one of them.
            return TryMapStockSituationName(situationName, out terminal)
                || TryMapStockSituationName(situationName.Trim().ToUpperInvariant(), out terminal);
        }

        private static bool TryMapStockSituationName(string situationName, out TerminalState terminal)
        {
            terminal = TerminalState.SubOrbital;
            switch (situationName)
            {
                case "ORBITING":
                    terminal = TerminalState.Orbiting;
                    return true;
                case "LANDED":
                case "PRELAUNCH":
                    terminal = TerminalState.Landed;
                    return true;
                case "SPLASHED":
                    terminal = TerminalState.Splashed;
                    return true;
                case "FLYING":
                case "SUB_ORBITAL":
                case "ESCAPING":
                    terminal = TerminalState.SubOrbital;
                    return true;
                case "DOCKED":
                    terminal = TerminalState.Docked;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Pure decision logic for whether a recording's vessel should be spawned
        /// at the end of its ghost playback (the "spawn-at-recording-end" feature).
        /// Extracted from ParsekFlight.UpdateTimelinePlayback for testability.
        ///
        /// Returns (needsSpawn, reason) where reason explains why spawn was suppressed.
        /// Empty reason means spawn is allowed.
        /// </summary>
        /// <param name="rec">The recording to evaluate.</param>
        /// <param name="isActiveChainMember">True if the recording belongs to the chain currently being built.</param>
        internal static (bool needsSpawn, string reason) ShouldSpawnAtRecordingEnd(
            Recording rec,
            bool isActiveChainMember)
        {
            return ShouldSpawnAtRecordingEnd(
                rec,
                isActiveChainMember,
                treeContext: null);
        }

        /// <param name="liveSameLaunchVesselPresent">
        /// True when the ship this recording captured is itself in the world
        /// (<see cref="ResolveRewindSuppressionLiveLaunchPresence"/>). It defaults to true
        /// (the conservative value that keeps the #573 same-recording block absolute) for a
        /// caller that does not ask. It gates the standalone Rewind-to-Launch
        /// target lift in <see cref="ShouldBlockSpawnForRewindSuppression"/>.
        /// </param>
        /// <param name="nowUT">
        /// The clock of a scene that would spawn now: a ship another flight damages later waits for
        /// the last hit (<see cref="TryRejectSpawnBeforeDamage"/>). NaN asks whether the ship is ever
        /// put back, and then that wait does not count.
        /// </param>
        internal static (bool needsSpawn, string reason) ShouldSpawnAtRecordingEnd(
            Recording rec,
            bool isActiveChainMember,
            RecordingTree treeContext,
            bool liveSameLaunchVesselPresent = true,
            double nowUT = double.NaN)
        {
            string rejectReason;
            if (TryRejectSpawnForRecordingState(rec, liveSameLaunchVesselPresent, out rejectReason))
                return (false, rejectReason);
            if (TryRejectSpawnForTreeShape(rec, isActiveChainMember, treeContext, out rejectReason))
                return (false, rejectReason);
            if (TryRejectSpawnForTerminalAndSituation(rec, out rejectReason))
                return (false, rejectReason);

            // PID dedup: if vessel was already spawned (PID recorded), never re-spawn.
            // On revert, SpawnedVesselPersistentId resets to 0 from quicksave so reverts still work.
            if (rec.SpawnedVesselPersistentId != 0)
            {
                return (false, SpawnRejectReasonText.AlreadySpawned(rec.SpawnedVesselPersistentId));
            }

            if (TryRejectSpawnBeforeDamage(rec, nowUT, out rejectReason))
                return (false, rejectReason);

            return (true, "");
        }

        internal const string DamagedLaterSpawnReason =
            "another flight damages the ship later: a ghost until the last hit, then put back without the lost parts";

        internal const string HeldForDamageSpawnReason =
            "the ship is held back until another flight's hit: the hold puts it back, not the end spawn";

        internal const string HeldForPlaceSpawnReason =
            "the ship is held back until its place is free: the hold puts it back, not the end spawn";

        /// <summary>
        /// Refuses the end spawn while the ship still waits for the last hit another flight does to it
        /// (<see cref="DamagedLaterAtUT"/>), or while a rewind's hold names it: that hold brings the ship
        /// back at the same moment, so without this both would (flight recorder design 12.9.6); the same for a
        /// hold that waits only for the ship's place. It passes
        /// by itself later, so a caller that latches one attempt asks this first. False with no clock.
        /// Separate from <see cref="TryRejectSpawnForTerminalAndSituation"/>, which the restored-world
        /// stale-copy pass reads as "never spawns".
        /// </summary>
        internal static bool TryRejectSpawnBeforeDamage(Recording rec, double nowUT, out string reason)
        {
            reason = "";
            if (rec == null || double.IsNaN(nowUT))
                return false;
            if (RewindVesselHold.HoldsDamagedShipOf(rec))
            {
                reason = HeldForDamageSpawnReason;
                return true;
            }
            if (RewindVesselHold.HoldsUnusedShipOf(rec))
            {
                reason = HeldForPlaceSpawnReason;
                return true;
            }
            double hitUT = DamagedLaterAtUT(rec);
            if (double.IsNaN(hitUT))
                return false;
            // Past the hit the ship can still be held, for a later flight that docks to it and is lost with it.
            if (!(nowUT < hitUT))
            {
                if (!RewindVesselHold.HoldsShipForAUseAfter(rec, hitUT))
                    return false;
                reason = HeldForDamageSpawnReason;
                return true;
            }
            reason = DamagedLaterSpawnReason;
            return true;
        }

        /// <summary>
        /// <see cref="ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/> gates on the
        /// recording's own spawn state, in order: a superseding continuation owns the terminal spawn, the
        /// #573 rewind block, already spawned, destroyed, and no (re-hydratable) vessel snapshot. True with
        /// the rejection reason when a gate refuses; false (reason empty) when every gate passes.
        /// </summary>
        internal static bool TryRejectSpawnForRecordingState(
            Recording rec,
            bool liveSameLaunchVesselPresent,
            out string reason)
        {
            reason = "";
            string takenOverBy = JoinedFlight.TakenOverBy(rec);
            if (takenOverBy != null)
            {
                reason = SpawnRejectReasonText.SupersededBy(takenOverBy);
                return true;
            }

            // Plain Rewind-to-Launch source protection (#573). The same-recording
            // marker blocks the rewound target so its ship is never in the world twice.
            // The block lifts for a STANDALONE target when that ship is not live, so the
            // recorded vessel still materializes at its terminal, a relaunch of the same
            // craft or not. Future same-tree recordings are never marked (#589); chain
            // targets stay blocked.
            if (ShouldBlockSpawnForRewindSuppression(
                    rec, liveSameLaunchVesselPresent, out string rewindSuppressionReason))
            {
                reason = rewindSuppressionReason;
                return true;
            }

            // A spawned debris piece that has since left the world stays gone until a
            // rewind (todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED): debris is the player's to clear.
            if (rec.SpawnedDebrisGone)
            {
                reason = SpawnedDebrisGoneReason;
                return true;
            }

            // Preserve the existing "already spawned" precedence, but make destroyed
            // recordings win over the generic missing-snapshot diagnostic.
            if (rec.VesselSpawned)
            {
                reason = "already spawned (VesselSpawned=true)";
                return true;
            }
            if (rec.VesselDestroyed)
            {
                reason = "vessel destroyed";
                return true;
            }
            // Base condition: must have a vessel snapshot to materialize a real
            // vessel. The in-memory copy is a transient cache that several sites
            // null out in-session (vessel-gone debris, the crew-unreserve pass, the
            // ghost-only commit of a debris recording a build before todo
            // REPLAY-ORBITING-DEBRIS-NOT-RESTORED made); the durable copy lives in
            // the _vessel.craft sidecar. Re-hydrate it from disk for genuinely
            // spawnable recordings only, debris included (a debris recording that
            // ends Orbiting / Landed / Splashed spawns like any other). The checks
            // below reject non-spawnable terminals / branch > 0 / non-leaf
            // recordings regardless, so they skip the disk probe and keep the cheap
            // early-out (no per-frame I/O). Without this, a spawnable leaf whose
            // snapshot was dropped (e.g. an orbital payload re-flown after a
            // Rewind-to-Launch) would silently fail to re-materialize.
            if (rec.VesselSnapshot == null)
            {
                // An escape candidate is hydrated too: its closed-conic escape evidence
                // lives in the snapshot, so the full escape test runs after the read.
                bool worthHydrating = rec.TerminalStateValue.HasValue
                    && (IsSpawnableTerminal(rec.TerminalStateValue.Value)
                        || Recording.IsEscapeTrajectoryTerminalCandidate(rec));
                if (!worthHydrating
                    || !RecordingSidecarStore.TryHydrateVesselSnapshotFromSidecar(rec))
                {
                    reason = "no vessel snapshot";
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// <see cref="ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/> gates on where the
        /// recording sits in its chain and tree, in order: branch &gt; 0, the chain being built, a non-leaf
        /// tree recording (the #224 breakup-continuous effective leaf excepted), the #114 safety net, and
        /// debris. True with the rejection reason when a gate refuses; false (reason empty) otherwise.
        /// </summary>
        internal static bool TryRejectSpawnForTreeShape(
            Recording rec,
            bool isActiveChainMember,
            RecordingTree treeContext,
            out string reason)
        {
            reason = "";
            // Branch > 0 recordings are ghost-only (undock continuations) — never spawn
            if (rec.ChainBranch > 0)
            {
                reason = "branch > 0 (ghost-only)";
                return true;
            }

            // A non-tip chain segment never spawns: the vessel goes on in the next segment,
            // and only the chain tip spawns. Every scene and path reads this one answer, so a
            // completion that first fires past the chain end (a load past it) refuses too
            // (todo CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9).
            if (!string.IsNullOrEmpty(rec.ChainId) && RecordingChainQueries.IsChainMidSegment(rec))
            {
                reason = IntermediateChainSegmentSpawnReason;
                return true;
            }

            // Suppress spawning for recordings belonging to a chain currently being built
            if (isActiveChainMember)
            {
                reason = "active chain being built";
                return true;
            }

            // Looping recordings: first playthrough spawns the vessel (so it exists in the world),
            // subsequent loops are visual-only. The VesselSpawned/SpawnedVesselPersistentId checks
            // above handle this — after first spawn, VesselSpawned=true prevents re-spawning.
            // No blanket LoopPlayback suppression needed here. The looping render paths
            // reach this decision through ShouldAttemptLoopFirstRunSpawn.
            //
            // The same holds for a chain with a looped phase (design 12.7, operator ruling
            // 2026-09-27): its first run is real, so its tip spawns once at the end of that
            // run and later loop replays stay ghost-only. There is deliberately no
            // "chain looping" refusal here; which segment spawns is the tip rule (a mid-chain
            // segment is refused by the chain-tip gate above).

            // Breakup-continuous check: the foreground recording continued past a breakup
            // (ProcessBreakupEvent sets ChildBranchPointId without creating a same-PID
            // continuation). If no child shares this vessel's PID, the recording IS the
            // effective leaf and should be spawnable. Only applies to non-debris recordings
            // with a spawnable terminal state (Landed/Splashed/Orbiting). (#224)
            bool hasSpawnableTerminal = HasSpawnableTerminal(rec);
            bool effectiveLeaf = rec.ChildBranchPointId != null
                && hasSpawnableTerminal
                && IsEffectiveLeafForVessel(rec, treeContext);

            // Non-leaf tree recordings should never spawn — they branched into a
            // same-vessel continuation that carries the correct snapshot.
            if (rec.ChildBranchPointId != null && !effectiveLeaf)
            {
                reason = "non-leaf tree recording";
                return true;
            }

            // Safety net: even if ChildBranchPointId is null, check the resolved tree
            // for recordings that are parents of a branch point. Covers edge cases where
            // ChildBranchPointId was not set (e.g., serialization gaps). (#114)
            // Skip for effective-leaf recordings — the branch point exists but the recording
            // is still the leaf for its vessel.
            if (!effectiveLeaf && IsNonLeafInTree(rec, treeContext))
            {
                reason = "non-leaf in tree (safety net)";
                return true;
            }

            // Debris left in orbit, landed or splashed comes back as a real vessel at the
            // end of its recording, like any other vessel (owner ruling 2026-12-01, todo
            // REPLAY-ORBITING-DEBRIS-NOT-RESTORED): the live game kept it, so a rewind and
            // fast-forward must too; clearing it up is the player's job. The terminal gates
            // below refuse a debris piece that was falling or destroyed. The one debris-only
            // gate is the player's stock debris setting.
            if (TryRejectDebrisSpawnForStockSetting(
                    rec, StockDebrisSettings.MaxPersistentDebris(), out reason))
                return true;

            return false;
        }

        /// <summary>
        /// The debris-only spawn gate: a debris recording (<see cref="Recording.IsDebris"/>) does
        /// not spawn when the player's stock "Max Persistent Debris" is 0
        /// (<paramref name="maxPersistentDebris"/>, <see cref="StockDebrisSettings"/>), because
        /// that game keeps no debris vessel past a save. Any other value spawns it, and stock's
        /// own save-time debris limit then applies to the spawned piece (it keeps the
        /// <c>Debris</c> type). A debris piece that ends on KSC ground is retired by the KSC
        /// end-of-flight retirement like every vessel, which matches stock's own KSC clean-up.
        /// Pure; true with the reason when it refuses.
        /// </summary>
        internal static bool TryRejectDebrisSpawnForStockSetting(
            Recording rec,
            int maxPersistentDebris,
            out string reason)
        {
            reason = "";
            if (rec == null || !rec.IsDebris)
                return false;
            if (!StockDebrisSettings.KeepsNoDebris(maxPersistentDebris))
                return false;
            reason = DebrisNotKeptByStockSettingReason;
            return true;
        }

        /// <summary>
        /// The reason every spawn decision gives for a non-tip chain segment: the vessel goes on
        /// in the next segment of its chain, so only the chain tip spawns.
        /// </summary>
        internal const string IntermediateChainSegmentSpawnReason = "intermediate chain segment (not tip)";

        internal const string DamagedShipSpawnReason =
            "damaged, a piece of it with crew or a command part stands";

        internal const string SpawnedDebrisGoneReason =
            "spawned debris gone (the player's to clear; comes back only after a rewind)";

        internal const string DebrisNotKeptByStockSettingReason =
            "debris recording, stock Max Persistent Debris is 0 (the game keeps no debris)";

        /// <summary>
        /// <see cref="ShouldSpawnAtRecordingEnd(Recording, bool, RecordingTree, bool)"/> gates on how the
        /// flight ended, in order: a non-spawnable terminal, a recovery ledger row after commit, a
        /// termination ledger row after commit, an unsafe
        /// snapshot situation, and an un-finalized snapshot situation that maps to a non-spawnable terminal.
        /// Requires a non-null <see cref="Recording.VesselSnapshot"/> (the recording-state gates run first).
        /// True with the rejection reason when a gate refuses; false (reason empty) otherwise.
        /// </summary>
        internal static bool TryRejectSpawnForTerminalAndSituation(
            Recording rec,
            out string reason)
        {
            reason = "";
            // A SubOrbital that is an escape trajectory with a recorded terminal orbit
            // spawns on that path (owner ruling Q10, 2026-11-18): the live spawn carries
            // the orbit to the spawn UT and runs the terminal-orbit safety check on it.
            bool escapeTerminal = Recording.IsEscapeTrajectoryTerminal(rec, out string escapeEvidence);
            if (escapeTerminal)
                LogEscapeTerminalAdmitted(rec, escapeEvidence);

            // Terminal states: destroyed/recovered/docked/boarded/suborbital should not spawn.
            // SubOrbital includes FLYING (would materialize mid-air and crash, #45); its
            // ESCAPING half spawns only as an escape terminal (above).
            if (rec.TerminalStateValue.HasValue
                && !IsSpawnableTerminal(rec.TerminalStateValue.Value)
                && !escapeTerminal)
            {
                reason = SpawnRejectReasonText.TerminalState(rec.TerminalStateValue.Value);
                return true;
            }

            // Recovered after commit (operator ruling 2026-10-01): a recording whose
            // vessel was recovered ends with NO vessel, exactly like a Recovered
            // terminal, even when it was committed before the recovery fired and so
            // still reads Landed / Splashed / Orbiting (a Tracking Station or KSC-marker
            // recovery of an older flight, or a save from before the in-flight Recover
            // committed Recovered). The recovery row credits the payout once at its UT;
            // spawning the vessel too would let the player recover it a second time.
            if (EffectiveState.IsRecoveredByLedgerRowLive(rec))
            {
                reason = SpawnRejectReasonText.RecoveredAfterCommit(rec.TerminalStateValue);
                return true;
            }

            // Terminated after commit: the player removed the vessel this recording left in
            // the world (Tracking Station Terminate / Delete, a VesselTerminated ledger row), or
            // another flight destroyed it (a VesselDestroyed row). Like a recovery, it is never
            // spawned back.
            if (EffectiveState.IsTerminatedByLedgerRowLive(rec))
            {
                reason = SpawnRejectReasonText.TerminatedAfterCommit(rec.TerminalStateValue);
                return true;
            }

            // Damaged: the ship died but a piece of it with crew or a command part stands. It is
            // never put back beside its own piece, also when its spawn claim is gone.
            if (DamagedShips.IsShipOf(rec))
            {
                reason = DamagedShipSpawnReason;
                return true;
            }

            // A predicted chute touchdown (or a predicted final orbit, Q8) whose craft stock held
            // in this timeline and then deleted (Vessel.CheckKill or a crash on rails: no
            // terminal event reaches the committed recording):
            // never spawned or re-spawned (owner rulings P-STOCK / Q4d). After a rewind to
            // before the flight the stamp is cleared and the replay spawns it as usual.
            // A vessel a ghost chain holds out of the world was despawned by Parsek, not deleted
            // by stock: the chain decides its spawn.
            if (IsVesselOfRecordingHeldByGhostChain(rec))
            {
                ParsekLog.VerboseRateLimited("Spawner",
                    "stock-fate-held-by-chain|" + (rec.RecordingId ?? "(null)"),
                    $"Stock-fate gate skipped: rec={rec.RecordingId ?? "(null)"} vessel='{rec.VesselName ?? ""}' " +
                    "is held by a ghost chain (Parsek despawned it; stock did not delete it)");
            }
            else if (PredictedTouchdownStockFate.ShouldRefuseSpawnAsStockDeleted(rec, out string stockDeletedReason))
            {
                reason = stockDeletedReason;
                return true;
            }

            // Snapshot situation check: if the snapshot's sit field is FLYING or SUB_ORBITAL,
            // KSP's on-rails aero check (101.3 kPa) immediately destroys spawned vessels.
            // This catches cases where TerminalState is null/Landed but the snapshot was
            // captured mid-flight. (#114)
            // Override: if the terminal is spawnable (Landed/Splashed/Orbiting), the
            // vessel DID reach a safe state — the snapshot's sit field may be stale
            // from recording start. Orbiting: vessel captured during ascent (FLYING)
            // but achieved orbit. The spawn path corrects the snapshot situation
            // before spawning. (#169, #EVA-spawn)
            bool terminalOverridesUnsafe = escapeTerminal
                || (rec.TerminalStateValue.HasValue
                    && IsSpawnableTerminal(rec.TerminalStateValue.Value));
            if (!terminalOverridesUnsafe && IsSnapshotSituationUnsafe(rec.VesselSnapshot))
            {
                reason = "snapshot situation unsafe (FLYING/SUB_ORBITAL)";
                return true;
            }

            // COMPLETING the check above for un-finalized recordings. The
            // IsSpawnableTerminal rejection ~30 lines up sits inside
            // `rec.TerminalStateValue.HasValue`, so a recording with NO terminal state
            // never reaches it — and the only other situation gate is the one above,
            // which knows FLYING/SUB_ORBITAL and nothing else. That left ESCAPING and
            // DOCKED (and an unreadable `sit`) reading as spawnable on the un-finalized
            // path while the Finalized route ghost-onlys them by design: ESCAPING maps
            // to SubOrbital, DOCKED to Docked, neither of which IsSpawnableTerminal
            // admits. Un-finalized recordings became a live population when the
            // outside-FLIGHT auto-commit started committing Limbo resume-stashes at
            // fidelity (ParsekScenario.ClassifyAutoCommitFidelity), so the gap is
            // reachable: an interplanetary probe on an escape trajectory, quickloaded
            // and then left in FLIGHT, would otherwise be spawn-eligible.
            //
            // The snapshot's own situation is the only evidence left of what the
            // finalize path would have decided, so mirror that decision exactly rather
            // than inventing a second policy. NOT REACHED for FLYING/SUB_ORBITAL (the
            // check above already returned, keeping its pinned reason string) — those
            // stay in the mapping table only so the table is complete and can be
            // drift-guarded against RecordingTree.DetermineTerminalState.
            //
            // This rejects SPAWNING, not the snapshot: the auto-commit's promise is
            // that a silent commit never DESTROYS a snapshot that exists, not that
            // every snapshot spawns. A ghost-only'd leaf keeps its GhostVisualSnapshot
            // and can still be spawned deliberately later.
            //
            // DELIBERATE SCOPE BOUNDARY: an ABSENT or unrecognised `sit` is left on
            // today's behaviour (allowed) rather than tightened to "reject on no
            // evidence". Every real snapshot carries the field — they are written by
            // FlightRecorder.TryBackupSnapshot -> ProtoVessel.Save — so the population
            // without one is synthetic test fixtures, of which 16 cells across 5 files
            // pin the current answer, `MergeDialogVesselTests.CanPersistVessel_-
            // NullTerminalState_ReturnsTrue` by name. Tightening it is a separable
            // change with its own blast radius and no demonstrated reachable case;
            // folding it in here would flip a named contract as a side effect of a
            // targeted fix. Pinned as unchanged-by-design by
            // SpawnSafetyNetTests.UnfinalizedRecording_AbsentSit_IsUnchangedByDesign.
            if (!rec.TerminalStateValue.HasValue)
            {
                TerminalState mirroredTerminal;
                if (TryMapSituationNameToTerminalState(
                        rec.VesselSnapshot.GetValue("sit"), out mirroredTerminal)
                    && !IsSpawnableTerminal(mirroredTerminal))
                {
                    reason = SpawnRejectReasonText.UnfinalizedSituation(mirroredTerminal);
                    return true;
                }
            }

            return false;
        }

        private static void LogEscapeTerminalAdmitted(Recording rec, string evidence)
        {
            ParsekLog.VerboseRateLimited("Spawner",
                "escape-terminal-admitted." + (rec.RecordingId ?? "(null)"),
                string.Format(CultureInfo.InvariantCulture,
                    "Escape-trajectory terminal admitted for spawn: rec={0} vessel=\"{1}\" " +
                    "evidence={2} body={3} sma={4:F1} ecc={5:F5}",
                    rec.RecordingId ?? "(null)",
                    rec.VesselName ?? "(null)",
                    evidence,
                    rec.TerminalOrbitBody ?? "(null)",
                    rec.TerminalOrbitSemiMajorAxis,
                    rec.TerminalOrbitEccentricity),
                minIntervalSeconds: 30.0);
        }

        internal const string LiveFlownRecordingSpawnReason =
            "live-flown recording (re-fly session / live recorder)";

        /// <summary>
        /// True when <paramref name="recordingId"/> names the recording the player is
        /// flying right now: the active Re-Fly session's recording
        /// (<c>ReFlySessionMarker.ActiveReFlyRecordingId</c>) or the recording the live
        /// recorder writes. That recording's vessel IS the live vessel, so its terminal
        /// spawn must never fire. A save during a Re-Fly flushes the live points into the
        /// session's committed provisional, which then reads as ended, and the hidden
        /// past-end completion would otherwise spawn a real duplicate of the vessel being
        /// flown (todo REFLY-FORK-SELF-SPAWN-AFTER-QUICKSAVE). Null / empty ids never match.
        /// </summary>
        internal static bool IsLiveFlownRecording(
            string recordingId,
            string activeReFlyRecordingId,
            string liveRecorderRecordingId)
        {
            if (string.IsNullOrEmpty(recordingId))
                return false;
            return string.Equals(recordingId, activeReFlyRecordingId, StringComparison.Ordinal)
                || string.Equals(recordingId, liveRecorderRecordingId, StringComparison.Ordinal);
        }

        /// <summary>
        /// Spawner-side decision over <see cref="IsLiveFlownRecording"/>: refuse the
        /// end-of-recording spawn of the recording being flown, naming which id matched.
        /// </summary>
        internal static bool ShouldRefuseLiveFlownSpawn(
            string recordingId,
            string activeReFlyRecordingId,
            string liveRecorderRecordingId,
            out string reason)
        {
            reason = null;
            if (!IsLiveFlownRecording(recordingId, activeReFlyRecordingId, liveRecorderRecordingId))
                return false;
            bool reFly = string.Equals(recordingId, activeReFlyRecordingId, StringComparison.Ordinal);
            bool recorder = string.Equals(recordingId, liveRecorderRecordingId, StringComparison.Ordinal);
            reason = "recording is being flown (" +
                (reFly && recorder ? "re-fly session + live recorder"
                    : reFly ? "re-fly session" : "live recorder") +
                ") - its vessel is the live vessel, not spawning a duplicate";
            return true;
        }

        /// <summary>
        /// The flight scene's final terminal-spawn answer for one committed recording:
        /// <see cref="ShouldSpawnAtRecordingEnd"/>'s verdict
        /// (<paramref name="spawnEligible"/>) minus every scene-level hold. Pure so the
        /// composition, the live-flown hold included, is pinned by unit tests.
        /// <paramref name="reFlySuppressedDebris"/>: the recording is debris inside the active
        /// Re-Fly session's suppressed subtree. Such a piece can still be drawn (the pre-rewind
        /// companion debris carve-out) and so reach its end, but the session is replacing that
        /// part of the timeline, so it never spawns while the session runs; the Space Center
        /// and the Tracking Station already skip every suppressed recording.
        /// </summary>
        internal static bool ComposeFlightFinalNeedsSpawn(
            bool spawnEligible,
            bool chainSuppressed,
            bool supersededByRelation,
            bool rewindRetired,
            bool spawnHistoricalNeverReplayed,
            bool liveFlownRecording,
            bool reFlySuppressedDebris = false)
        {
            return spawnEligible
                && !chainSuppressed
                && !supersededByRelation
                && !rewindRetired
                && !spawnHistoricalNeverReplayed
                && !liveFlownRecording
                && !reFlySuppressedDebris;
        }

        /// <summary>
        /// Structural "this recording is where its vessel ends its WHOLE flight" test: the
        /// segment-shape gates of <see cref="ShouldSpawnAtRecordingEnd"/> without its
        /// spawn-STATE gates (already spawned, destroyed, snapshot presence, rewind
        /// suppression, PID dedup), so the answer is stable before, during and after the
        /// end-of-recording spawn is settled. False for a recording whose terminal spawn a
        /// later continuation owns, a debris / branch &gt; 0 recording, an
        /// intermediate chain segment, and a non-leaf tree
        /// recording (it branched into a same-vessel continuation: a later chain or
        /// switch-continuation segment carries the flight on). A breakup-continuous
        /// recording that is the effective leaf for its vessel counts as final. Used by the
        /// crew side of the KSC retirement ruling so it and the spawn side agree on which
        /// stop is the final one.
        /// </summary>
        internal static bool IsFinalSpawnSegment(Recording rec, RecordingTree treeContext = null)
        {
            if (rec == null)
                return false;
            if (JoinedFlight.TakenOverBy(rec) != null)
                return false;
            if (rec.IsDebris || rec.ChainBranch > 0)
                return false;
            // A looped phase does not make the chain's tip non-final: the first run is
            // real (design 12.7), the same answer ShouldSpawnAtRecordingEnd gives.
            if (!string.IsNullOrEmpty(rec.ChainId) && RecordingChainQueries.IsChainMidSegment(rec))
                return false;

            bool hasSpawnableTerminal = HasSpawnableTerminal(rec);
            bool effectiveLeaf = rec.ChildBranchPointId != null
                && hasSpawnableTerminal
                && IsEffectiveLeafForVessel(rec, treeContext);
            if (rec.ChildBranchPointId != null && !effectiveLeaf)
                return false;
            if (!effectiveLeaf && IsNonLeafInTree(rec, treeContext))
                return false;
            return true;
        }

        /// <summary>
        /// Pure predicate: returns true when a recording must NOT spawn at its
        /// terminal end because plain Rewind-to-Launch scoped a #573 active/source
        /// suppression marker onto it. The only marker reason produced today is
        /// <see cref="ParsekScenario.RewindSpawnSuppressionReasonSameRecording"/>
        /// (the rewind-target recording stripped during rewind).
        ///
        /// The block exists so the rewound ship is never in the world twice (#573). It is
        /// NOT unconditional: it lifts for a STANDALONE target
        /// (<see cref="Recording.ChainId"/> empty) when
        /// <paramref name="liveSameLaunchVesselPresent"/> is false: the recorded ship itself
        /// is not in the world, so it materializes at its terminal, also beside a relaunch of
        /// the same craft, which is another ship. Chain targets stay blocked (a continuation
        /// tip can resurrect via the chain-tip spawn path, which is the #573 phantom class),
        /// and so does any target whose own ship is live.
        /// Other clearing paths remain: the explicit watch-entry lift
        /// (<see cref="ParsekScenario.TryClearSpawnSuppressionOnWatchEntry"/>) and the
        /// next rewind/revert reset. This is a query: it does not mutate the recording
        /// or log.
        /// </summary>
        internal static bool ShouldBlockSpawnForRewindSuppression(
            Recording rec,
            bool liveSameLaunchVesselPresent,
            out string reason)
        {
            reason = "";
            if (rec == null || !rec.SpawnSuppressedByRewind)
                return false;

            if (string.Equals(rec.SpawnSuppressedByRewindReason,
                    ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                    StringComparison.Ordinal))
            {
                // Lift for a standalone rewind target whose ship is not in the world:
                // spawning the recorded terminal cannot duplicate it. Fall through to the
                // normal spawn gates.
                bool standalone = string.IsNullOrEmpty(rec.ChainId);
                if (standalone && !liveSameLaunchVesselPresent)
                    return false;

                reason = "spawn suppressed post-rewind (same-recording active/source protection, #573)";
                return true;
            }

            return false;
        }

        internal static void SetLiveVesselsOverrideForTesting(
            Func<IReadOnlyList<(uint pid, string guid)>> liveVessels)
        {
            liveVesselsOverride = liveVessels;
        }

        internal static void ResetLiveVesselsOverrideForTesting()
        {
            liveVesselsOverride = null;
        }

        /// <summary>
        /// True when the ship the recording captured is itself in the world: a live, non-ghost
        /// vessel with the recording's craft-baked persistentId whose launch Guid does not name
        /// another launch (<see cref="VesselLaunchIdentity.LiveGuidIsRecordedLaunchOrLinked"/>:
        /// equal, unknown on either side, or continuing it through an identity link). The end
        /// spawn would put a second copy of that ship beside it. A relaunch of the same craft
        /// file carries the same persistentId (stock <c>ShipConstruction.AssembleForLaunch</c>)
        /// and a fresh Guid: it is another ship, counted in
        /// <paramref name="otherLaunchesOfCraft"/> and never a reason to hold the recorded one
        /// (the timeline is append-only: a relaunch adds a flight, it replaces none; todo
        /// DESIGN-REVIEW-2026-12-23, S12-G1). Scans <c>FlightGlobals.Vessels</c>, uncached; it
        /// runs at most once per frame because
        /// <see cref="ResolveRewindSuppressionLiveLaunchPresence"/> short-circuits before
        /// calling it for every non-marked recording. A null list reports no such ship.
        /// </summary>
        internal static bool AnyLiveRealVesselIsRecordedShip(Recording rec, out int otherLaunchesOfCraft)
        {
            otherLaunchesOfCraft = 0;
            if (rec == null || rec.VesselPersistentId == 0)
                return false;
            if (liveVesselsOverride == null)
                return ScanLiveVesselsForRecordedShip(rec, ref otherLaunchesOfCraft);
            IReadOnlyList<(uint pid, string guid)> vessels = liveVesselsOverride();
            for (int i = 0; i < vessels.Count; i++)
                if (vessels[i].pid == rec.VesselPersistentId
                    && IsRecordedShipNotAnotherLaunch(rec, vessels[i].guid, ref otherLaunchesOfCraft))
                    return true;
            return false;
        }

        // Its own method: mono runs FlightGlobals' failing initializer when it compiles the caller.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool ScanLiveVesselsForRecordedShip(Recording rec, ref int otherLaunchesOfCraft)
        {
            var vessels = FlightGlobals.Vessels;
            if (vessels == null)
                return false;
            for (int i = 0; i < vessels.Count; i++)
            {
                Vessel v = vessels[i];
                if (v == null || v.persistentId != rec.VesselPersistentId)
                    continue;
                if (GhostMapPresence.IsGhostMapVessel(v.persistentId))
                    continue;
                if (IsRecordedShipNotAnotherLaunch(
                        rec, v.id != Guid.Empty ? v.id.ToString("N") : null, ref otherLaunchesOfCraft))
                    return true;
            }
            return false;
        }

        private static bool IsRecordedShipNotAnotherLaunch(
            Recording rec, string liveGuid, ref int otherLaunchesOfCraft)
        {
            if (VesselLaunchIdentity.LiveGuidIsRecordedLaunchOrLinked(rec.RecordedVesselGuid, liveGuid))
                return true;
            otherLaunchesOfCraft++;
            return false;
        }

        /// <summary>
        /// Scene-agnostic resolver for whether the #573 same-recording spawn-suppression
        /// block should stay absolute for <paramref name="rec"/>. Returns true
        /// (conservative: keep blocking) for everything except a standalone
        /// Rewind-to-Launch target whose recorded ship is not in the world; for that
        /// case it returns false to authorize the lift in
        /// <see cref="ShouldSpawnAtRecordingEnd"/> so the recorded vessel materializes at
        /// its terminal, also while a relaunch of the same craft is flying. The Flight,
        /// Tracking Station and Space Center spawn-at-end paths
        /// all route through this so they behave identically (the original fix was
        /// flight-only). The marker rides at most one recording, so the FlightGlobals scan
        /// runs only for that recording. Never mutates the recording; emits one
        /// VerboseRateLimited line per answer so it is observable in every scene's KSP.log.
        /// </summary>
        internal static bool ResolveRewindSuppressionLiveLaunchPresence(Recording rec)
        {
            if (rec == null
                || !rec.SpawnSuppressedByRewind
                || !string.Equals(
                        rec.SpawnSuppressedByRewindReason,
                        ParsekScenario.RewindSpawnSuppressionReasonSameRecording,
                        StringComparison.Ordinal)
                || !string.IsNullOrEmpty(rec.ChainId))
            {
                // Not a liftable standalone same-recording target — the predicate does
                // not consult the value (no block, or a non-liftable block), so keep it
                // conservative without paying for a vessel scan.
                return true;
            }

            bool present = AnyLiveRealVesselIsRecordedShip(rec, out int otherLaunchesOfCraft);
            if (!present)
            {
                string others = otherLaunchesOfCraft.ToString(CultureInfo.InvariantCulture);
                ParsekLog.VerboseRateLimited(
                    "Rewind",
                    "suppression-lifted|" + (rec.RecordingId ?? "(none)") + "|" + others,
                    $"same-recording spawn suppression lifted for standalone rewind target " +
                    $"rec={rec.RecordingId} vessel=\"{rec.VesselName}\" pid={rec.VesselPersistentId} — " +
                    $"the recorded ship is not in the world (otherLaunchesOfCraft={others}); " +
                    "recorded terminal will materialize (#573/#589)");
            }
            else
            {
                ParsekLog.VerboseRateLimited(
                    "Rewind",
                    "suppression-held|" + (rec.RecordingId ?? "(none)"),
                    $"same-recording spawn suppression HELD for standalone rewind target " +
                    $"rec={rec.RecordingId} vessel=\"{rec.VesselName}\" pid={rec.VesselPersistentId} — " +
                    $"a live vessel is this recording's own ship (same number, " +
                    $"recordedGuid={rec.RecordedVesselGuid ?? "(none)"} not another launch); " +
                    "recorded terminal stays unspawned so the ship is never there twice (#573)",
                    5.0);
            }
            return present;
        }

        /// <summary>
        /// Spawn eligibility for Real Spawn Control's nearby-candidate list: the ghost's
        /// recording has not ended yet, it would spawn at its end, and no ghost chain
        /// suppresses it. The #573 rewind lift is resolved the same way as the playback
        /// spawn (<see cref="ResolveRewindSuppressionLiveLaunchPresence"/>), so a standalone
        /// Rewind-to-Launch target whose ship is not in the world is listed, not only spawned
        /// once its ghost runs out. Debris (<see cref="Recording.IsDebris"/>, no controller
        /// part) is never listed: the window is for controllable vessels only (owner,
        /// 2026-12-05, DEBRIS-APPEAR-NO-TOAST); debris still spawns at its end as before.
        /// </summary>
        internal static bool IsNearbySpawnCandidateEligible(
            Recording rec, double currentUT, Dictionary<uint, GhostChain> chains)
        {
            double realAtUT = rec != null ? BecomesRealAtUT(rec) : double.NaN;
            if (!(realAtUT > currentUT))
                return false;
            if (rec.IsDebris)
                return false;
            // The spawner skips these outright (VesselSpawner.SpawnOrRecoverIfTooClose), so a
            // Warp to them could only move the clock.
            if (IsSpawnSettledUnspawnable(rec))
                return false;
            var (needsSpawn, _) = ShouldSpawnAtRecordingEnd(
                rec, isActiveChainMember: false, treeContext: null,
                ResolveRewindSuppressionLiveLaunchPresence(rec), nowUT: realAtUT);
            if (!needsSpawn)
                return false;
            // Held for missing parts (VesselSpawner.TryHoldEndSpawnForMissingParts): same reason.
            if (RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(rec.VesselSnapshot, out _))
                return false;
            var (suppressed, _) = ShouldSuppressSpawnForChain(chains, rec);
            return !suppressed;
        }

        /// <summary>
        /// True when the spawner will refuse the recording before trying: the terminal orbit
        /// is latched as unable to spawn safely, or the load already failed
        /// <see cref="VesselSpawner.MaxSpawnAttempts"/> times. Neither is part of
        /// <see cref="ShouldSpawnAtRecordingEnd"/>, which keeps them out of the list.
        /// </summary>
        internal static bool IsSpawnSettledUnspawnable(Recording rec)
        {
            return rec != null
                && (rec.TerminalSpawnCannotSpawnSafely
                    || rec.SpawnAttempts >= VesselSpawner.MaxSpawnAttempts);
        }

        /// <summary>
        /// KSC-specific spawn eligibility check. Simplified version of the Flight scene's
        /// spawn decision: at KSC there is no active chain being built, so isActiveChainMember
        /// is always false. Chain looping/disabled state is derived from RecordingStore.
        /// Returns (needsSpawn, reason) — same semantics as ShouldSpawnAtRecordingEnd.
        /// </summary>
        internal static (bool needsSpawn, string reason) ShouldSpawnAtKscEnd(
            Recording rec, Dictionary<uint, GhostChain> chains)
        {
            // During rewind, Planetarium UT is still the pre-rewind future value until
            // the deferred coroutine fires. Block all spawns to prevent future vessels
            // from being re-created before the clock is wound back.
            if (RecordingStore.RewindUTAdjustmentPending)
                return (false, "rewind UT adjustment pending — Planetarium UT not yet corrected");

            return ShouldSpawnAtKscEnd(rec, Planetarium.GetUniversalTime(), chains);
        }

        /// <summary>
        /// The reason <c>ShouldSpawnAtKscEnd</c>
        /// gives when a later committed flight continues the vessel (an intermediate ghost chain
        /// link, <see cref="ShouldSuppressSpawnForChain"/>): the chain tip spawns instead.
        /// </summary>
        internal const string KscSpawnSkipIntermediateGhostChainLink = "intermediate ghost chain link";

        /// <param name="chains">
        /// <c>GhostChainWalker.ComputeAllGhostChains</c> over the committed trees at
        /// <paramref name="currentUT"/>, as the Tracking Station passes it; null or empty means
        /// no chain claims a vessel.
        /// </param>
        internal static (bool needsSpawn, string reason) ShouldSpawnAtKscEnd(
            Recording rec, double currentUT, Dictionary<uint, GhostChain> chains = null)
        {
            // Don't spawn vessels whose recording hasn't finished yet at the current UT (#rewind-persistence)
            if (currentUT < rec.EndUT)
                return (false, $"current UT {currentUT:F0} before recording end {rec.EndUT:F0}");

            // Orbiting/Docked vessels cannot survive pv.Load() in the Space Center scene —
            // KSP crashes them through terrain within frames. Defer to flight scene spawn
            // where SpawnAtPosition can place them correctly. (#171)
            if (rec.TerminalStateValue == TerminalState.Orbiting
                || rec.TerminalStateValue == TerminalState.Docked)
                return (false, $"orbital vessel deferred to flight scene (terminal={rec.TerminalStateValue})");

            // At KSC, no chain is being built → isActiveChainMember = false
            // Intermediate chain segments should not spawn — only the chain tip spawns.
            // In Flight, ShouldSuppressSpawnForChain handles this via runtime GhostChain
            // state, but at KSC there are no GhostChain objects. Use the committed data.
            if (RecordingChainQueries.IsChainMidSegment(rec))
                return (false, IntermediateChainSegmentSpawnReason);

            // Scene-agnostic #573 rewind lift: a standalone Rewind-to-Launch target the
            // player did not re-fly (no live same-craft vessel present) still spawns its
            // recorded terminal at KSC, identical to Flight and the Tracking Station.
            var result = ShouldSpawnAtRecordingEnd(
                rec, false,
                treeContext: null,
                ResolveRewindSuppressionLiveLaunchPresence(rec),
                nowUT: currentUT);

            // The ghost-chain hold-back the Tracking Station and flight apply: a vessel a
            // later committed flight docks to or boards (an intermediate chain link) is
            // continued by the chain tip, so spawning it here too would leave a duplicate.
            if (result.needsSpawn && ShouldSuppressSpawnForChain(chains, rec).suppressed)
                return (false, KscSpawnSkipIntermediateGhostChainLink);

            // An escape trajectory spawns on its recorded orbit like an Orbiting terminal,
            // so it defers to the flight scene the same way (#171).
            if (result.needsSpawn && Recording.IsEscapeTrajectoryTerminal(rec))
                return (false, "orbital vessel deferred to flight scene "
                    + "(terminal=SubOrbital on an escape trajectory)");

            // The #171 deferral for an un-finalized recording: with no terminal state the
            // snapshot's own situation is what the finalize path would have decided (the
            // same mirror ShouldSpawnAtRecordingEnd applies), so an ORBITING snapshot defers
            // to the flight scene like an Orbiting terminal. Read after the spawn decision,
            // which re-hydrates the snapshot.
            if (result.needsSpawn && IsUnfinalizedOrbitalSnapshot(rec))
                return (false, "orbital vessel deferred to flight scene "
                    + "(unfinalized, snapshot situation maps to terminal Orbiting)");
            return result;
        }

        /// <summary>
        /// True when the recording has no terminal state and its vessel snapshot's situation
        /// maps to <see cref="TerminalState.Orbiting"/> through
        /// <see cref="TryMapSituationNameToTerminalState"/>.
        /// </summary>
        internal static bool IsUnfinalizedOrbitalSnapshot(Recording rec)
        {
            return rec != null
                && !rec.TerminalStateValue.HasValue
                && rec.VesselSnapshot != null
                && TryMapSituationNameToTerminalState(rec.VesselSnapshot.GetValue("sit"), out TerminalState mirrored)
                && mirrored == TerminalState.Orbiting;
        }

        /// <summary>
        /// Safety-net check: determines whether a recording is a non-leaf node in a
        /// committed tree by scanning the tree's branch points for parent references.
        /// This catches cases where ChildBranchPointId was not set on the recording
        /// (e.g., serialization gaps, edge-case commit paths) but the tree structure
        /// shows the recording has children. (#114)
        /// Static method, testable via RecordingStore.CommittedTrees setup.
        /// </summary>
        internal static bool IsNonLeafInCommittedTree(Recording rec)
        {
            return IsNonLeafInTree(rec, treeContext: null);
        }

        internal static bool IsNonLeafInTree(Recording rec, RecordingTree treeContext)
        {
            RecordingTree tree;
            if (!TryResolveTreeContext(rec, treeContext, out tree))
                return false;

            // Check if any branch point lists this recording as a parent. A kerbal side
            // branch (a ground-part placement, a foreign vessel's inventory transfer) is
            // skipped: its parent (the kerbal) keeps recording past it and stays the leaf of
            // its own flight (design sections 4.11 and 4.12).
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                var bp = tree.BranchPoints[b];
                if (bp == null || RecordingTree.IsKerbalSideBranch(bp.Type))
                    continue;
                // A branch point a split moved onto a later chain segment that the vessel flew
                // on past does not end the segment either.
                if (ListsId(bp.ParentRecordingIds, rec.RecordingId)
                    && !SplitParentLinks.IsFlownPastOnLaterSegment(rec, bp))
                {
                    string treeLabel = !string.IsNullOrEmpty(tree.Id) ? tree.Id : (tree.TreeName ?? "(pending)");
                    ParsekLog.VerboseRateLimited("Spawner",
                        $"safety-net-{rec.RecordingId}",
                        $"IsNonLeafInTree: recording {rec.RecordingId} is parent of branch point {bp.Id} " +
                        $"in tree {treeLabel} (ChildBranchPointId was null — safety net triggered)", 30.0);
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// <c>ids.Contains(id)</c> without the comparer call per entry (false for a null list): the
        /// safety net above asks it of every branch point of the tree, for every recording, on
        /// every flight frame.
        /// </summary>
        internal static bool ListsId(List<string> ids, string id)
        {
            if (ids == null)
                return false;
            for (int i = 0; i < ids.Count; i++)
                if (string.Equals(ids[i], id))
                    return true;
            return false;
        }

        /// <summary>
        /// Returns true when a recording with ChildBranchPointId is the effective leaf
        /// for its vessel — no child recording of that branch point flies the same vessel on
        /// (<see cref="RecordingTree.ChildFliesVesselOn(BranchPoint, Recording, Recording)"/>:
        /// the same VesselPersistentId, or a vessel-switch continuation, whose child can carry
        /// another one). This happens for breakup-continuous foreground recordings
        /// where ProcessBreakupEvent sets ChildBranchPointId without creating a same-PID
        /// continuation (debris-only breakups on splashdown/landing). (#224)
        /// </summary>
        internal static bool IsEffectiveLeafForVessel(Recording rec)
        {
            return IsEffectiveLeafForVessel(rec, treeContext: null);
        }

        internal static bool IsEffectiveLeafForVessel(Recording rec, RecordingTree treeContext)
        {
            if (string.IsNullOrEmpty(rec.ChildBranchPointId))
                return false;

            RecordingTree tree;
            if (!TryResolveTreeContext(rec, treeContext, out tree))
                return false;

            // Find the branch point
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                var bp = tree.BranchPoints[b];
                if (bp.Id != rec.ChildBranchPointId) continue;

                // Check if any child recording flies this vessel on
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    Recording childRec;
                    if (tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out childRec))
                    {
                        if (RecordingTree.ChildFliesVesselOn(bp, rec, childRec))
                            return false; // The vessel goes on in the child — NOT effective leaf
                    }
                }

                // No child shares this vessel PID — recording IS the effective leaf
                ParsekLog.VerboseRateLimited("Spawner",
                    rec.RecordingId,
                    $"IsEffectiveLeafForVessel: recording {rec.RecordingId} vessel={rec.VesselPersistentId} is effective leaf " +
                    $"(breakup-continuous, no same-PID continuation child)");
                return true;
            }
            return false;
        }

        /// <summary>
        /// The leaf test of continuation ownership (<see cref="GhostCommNetMath.ContinuationOwnsTerminalSpawn"/>,
        /// read by the watch's continuation coast and CommNet's gap hold): a recording with no
        /// child branch point, a breakup-continuous one (<see cref="IsEffectiveLeafForVessel(Recording, RecordingTree)"/>),
        /// or one whose child branch point is a <see cref="BranchPointType.VesselSwitchContinuation"/>
        /// none of whose children is another launch that reuses the craft's PID
        /// (<see cref="VesselLaunchIdentity.RecordingsShareLaunch"/>). A switch continuation is a
        /// later recording of the same vessel linked into the tree (a Tracking Station Fly or a
        /// Switch-To onto a vessel left coasting), not a split: the vessel coasts on rails from
        /// the parent's end until the child starts, exactly as it does for an unlinked later
        /// recording. Whether there is a gap at all is the takeover's question
        /// (<see cref="GhostCommNetMath.ResolveContinuationTakeover(double, IList{double}, IList{KeyValuePair{double, double}})"/>:
        /// a child already running at the end is CarriedAtEnd, so nothing coasts or holds).
        /// </summary>
        internal static bool IsContinuationOwnershipLeaf(Recording rec, RecordingTree treeContext = null)
        {
            if (rec == null)
                return false;
            if (string.IsNullOrEmpty(rec.ChildBranchPointId))
                return true;
            string why;
            if (IsSwitchContinuationParentOfSameLaunch(rec, treeContext, out why))
            {
                ParsekLog.VerboseRateLimited("Spawner", "switch-continuation-owner-leaf-" + rec.RecordingId,
                    string.Format(CultureInfo.InvariantCulture,
                        "IsContinuationOwnershipLeaf: recording {0} vessel={1} is its vessel's leaf for the " +
                        "continuation: {2}",
                        rec.RecordingId, rec.VesselPersistentId, why), 30.0);
                return true;
            }
            return IsEffectiveLeafForVessel(rec, treeContext);
        }

        /// <summary>
        /// True when <paramref name="rec"/>'s child branch point is a vessel-switch continuation
        /// and every child recording of it is the same launch (at least one exists): the same
        /// vessel PID and a launch guid that does not differ, or another PID, which the ship has
        /// after Parsek put it back. False for any other branch type, an unresolvable tree or
        /// branch point, or a same-PID child of another launch.
        /// </summary>
        internal static bool IsSwitchContinuationParentOfSameLaunch(Recording rec, RecordingTree treeContext,
            out string detail)
        {
            detail = null;
            if (!TryFindSwitchContinuationOfSameLaunch(rec, treeContext, out string branchId, out string firstChild,
                    out int sameLaunch))
                return false;
            detail = string.Format(CultureInfo.InvariantCulture,
                "switch-continuation branch point {0} child={1} sameLaunchChildren={2}",
                branchId, firstChild, sameLaunch);
            return true;
        }

        // The test of IsSwitchContinuationParentOfSameLaunch, without its log text: asked per frame.
        private static bool TryFindSwitchContinuationOfSameLaunch(Recording rec, RecordingTree treeContext,
            out string branchId, out string firstChild, out int sameLaunch)
        {
            branchId = null;
            firstChild = null;
            sameLaunch = 0;
            if (rec == null || string.IsNullOrEmpty(rec.ChildBranchPointId))
                return false;
            RecordingTree tree;
            if (!TryResolveTreeContext(rec, treeContext, out tree) || tree.BranchPoints == null)
                return false;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                var bp = tree.BranchPoints[b];
                if (bp == null || bp.Id != rec.ChildBranchPointId)
                    continue;
                if (bp.Type != BranchPointType.VesselSwitchContinuation || bp.ChildRecordingIds == null)
                    return false;
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    Recording child;
                    if (tree.Recordings == null
                        || !tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out child) || child == null)
                        continue;
                    if (child.VesselPersistentId == rec.VesselPersistentId
                        && !VesselLaunchIdentity.RecordingsShareLaunch(rec, child))
                        return false;
                    sameLaunch++;
                    if (firstChild == null)
                        firstChild = child.RecordingId;
                }
                if (sameLaunch == 0)
                    return false;
                branchId = bp.Id;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Does a later flight own the end of <paramref name="rec"/>, so that no real vessel comes there and
        /// the ship waits as a ghost until that flight takes it on? Either the end spawn carries the mark
        /// (<see cref="Recording.TerminalSpawnSupersededByRecordingId"/>), or its flight was saved as several missions and
        /// goes on in the next (<see cref="JoinedFlight.TakenOverBy"/>), or the recording's own switch link
        /// names the later flight. The link alone is what a ship has that was flown on before Parsek ever took
        /// a real vessel for the one it left (<see cref="TreeCommitService.ShouldMarkSupersededTerminalSpawn"/>
        /// marks inside one tree only by that vessel's PID); its end spawn is refused as a non-leaf's. The
        /// ghost's wait, CommNet's gap hold and the flight map all ask this.
        /// </summary>
        internal static bool LaterFlightOwnsTheEnd(Recording rec)
        {
            return rec != null
                && (JoinedFlight.TakenOverBy(rec) != null
                    || TryFindSwitchContinuationOfSameLaunch(rec, null, out _, out _, out _));
        }

        /// <summary>
        /// When the player recovers or terminates, or another flight destroys, the ship <paramref name="rec"/> left
        /// in the world after its end; NaN when the timeline holds no such day or it is the end itself. Until then the
        /// ship is there, so it waits as a ghost, relays and is on the map as one a later flight takes on does (owner
        /// ruling Q2 of 2026-12-11). No end spawn comes for it at any time.
        /// </summary>
        internal static double LeavesTheWorldLaterAtUT(Recording rec)
        {
            double ut = EffectiveState.EarliestVesselRemovalRowUTLive(rec);
            return rec != null && ut > rec.EndUT + GhostCommNetMath.ContinuationTakeoverToleranceSeconds ? ut : double.NaN;
        }

        /// <summary>
        /// When another flight does its last damage to the ship <paramref name="rec"/> left in the world after its
        /// end; NaN when none does. Until then the ship waits as a ghost, and then its end spawn puts it back without
        /// the lost parts (flight recorder design 12.9.6). NaN too when the ship leaves the world on any day, or a
        /// later flight or docking takes it on: that flight's own recording shows and brings back the ship.
        /// </summary>
        internal static double DamagedLaterAtUT(Recording rec)
        {
            double ut = rec != null ? EffectiveState.LastDamageUTLive(rec) : double.NaN;
            if (double.IsNaN(ut) || !(ut > rec.EndUT + GhostCommNetMath.ContinuationTakeoverToleranceSeconds))
                return double.NaN;
            if (!double.IsNaN(EffectiveState.EarliestVesselRemovalRowUTLive(rec)) || LaterFlightOwnsTheEnd(rec)
                || GhostChainWalker.LiveChainHoldingTheEndOf(rec)?.IsTerminated == false)
                return double.NaN;
            return ut;
        }

        /// <summary>
        /// When the end spawn of <paramref name="rec"/> puts its ship into the world: its end, or the last hit another
        /// flight does to the ship after that (<see cref="DamagedLaterAtUT"/>). The date a Warp to Real goes to.
        /// </summary>
        internal static double BecomesRealAtUT(Recording rec)
        {
            double hitUT = DamagedLaterAtUT(rec);
            return double.IsNaN(hitUT) ? rec.EndUT : hitUT;
        }

        /// <summary>
        /// When the ghost that waits where <paramref name="rec"/> left its ship ends although no later flight takes
        /// it over: the day the ship leaves the world (<see cref="LeavesTheWorldLaterAtUT"/>), or the last hit, after
        /// which the real ship stands there (<see cref="DamagedLaterAtUT"/>). NaN for never.
        /// </summary>
        internal static double RemovedLaterAtUT(Recording rec)
        {
            double ut = LeavesTheWorldLaterAtUT(rec);
            return double.IsNaN(ut) ? DamagedLaterAtUT(rec) : ut;
        }

        /// <summary>
        /// Does the ship wait as a ghost where <paramref name="rec"/> left it: a later flight owns its end
        /// (<see cref="LaterFlightOwnsTheEnd"/>), it leaves the world on a later day, or another flight damages it
        /// later (<see cref="RemovedLaterAtUT"/>)? With <paramref name="ut"/> a hit already past counts no more: the
        /// real ship is due.
        /// </summary>
        internal static bool WaitsPastItsEnd(Recording rec, double ut = double.NaN)
        {
            return LaterFlightOwnsTheEnd(rec) || !double.IsNaN(LeavesTheWorldLaterAtUT(rec))
                || (double.IsNaN(ut) ? !double.IsNaN(DamagedLaterAtUT(rec)) : ut < DamagedLaterAtUT(rec));
        }

        /// <summary>
        /// True when <paramref name="rec"/> is the last recording of its vessel even though it
        /// carries <c>ChildBranchPointId</c>: the branch point is in <paramref name="tree"/>, no
        /// child of it shares the recording's vessel PID, and the recording kept recording past
        /// the split (<see cref="RecordingContinuedPastBranchPoint"/>). That is the
        /// breakup-continuous shape <c>ParsekFlight.WireBreakupIntoTree</c> writes for a focused
        /// breakup or decouple, and the post-switch Launch branch whose parent kept recording in
        /// the background. A split that closes its parent (same-PID child, or a parent trimmed to
        /// the branch UT) answers false, as does any branch type other than Breakup /
        /// JointBreak / Launch (<see cref="RecordingTree.BranchTypeCanLeaveParentRecording"/>)
        /// and anything unresolvable.
        /// </summary>
        internal static bool RecordingContinuesPastChildBranch(Recording rec, RecordingTree tree)
        {
            BranchPoint bp;
            return TryGetContinuedPastChildBranch(rec, tree, out bp);
        }

        internal static bool TryGetContinuedPastChildBranch(
            Recording rec, RecordingTree tree, out BranchPoint childBranchPoint)
        {
            childBranchPoint = null;
            if (rec == null || tree == null || tree.BranchPoints == null
                || string.IsNullOrEmpty(rec.ChildBranchPointId)
                || rec.VesselPersistentId == 0)
                return false;

            BranchPoint bp = null;
            for (int b = 0; b < tree.BranchPoints.Count; b++)
            {
                if (tree.BranchPoints[b] != null && tree.BranchPoints[b].Id == rec.ChildBranchPointId)
                {
                    bp = tree.BranchPoints[b];
                    break;
                }
            }
            if (bp == null || !RecordingTree.BranchTypeCanLeaveParentRecording(bp.Type))
                return false;

            if (bp.ChildRecordingIds != null && tree.Recordings != null)
            {
                for (int c = 0; c < bp.ChildRecordingIds.Count; c++)
                {
                    Recording childRec;
                    if (tree.Recordings.TryGetValue(bp.ChildRecordingIds[c], out childRec)
                        && childRec != null
                        && childRec.VesselPersistentId == rec.VesselPersistentId)
                        return false;
                }
            }

            if (!RecordingContinuedPastBranchPoint(rec, bp))
                return false;

            childBranchPoint = bp;
            return true;
        }

        private static bool TryResolveTreeContext(
            Recording rec,
            RecordingTree treeContext,
            out RecordingTree tree)
        {
            tree = null;
            if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || !rec.IsTreeRecording)
                return false;

            if (treeContext != null)
            {
                bool sameTreeId = !string.IsNullOrEmpty(treeContext.Id) && treeContext.Id == rec.TreeId;
                bool containsRecording = treeContext.Recordings != null
                    && treeContext.Recordings.ContainsKey(rec.RecordingId);
                if (sameTreeId || containsRecording)
                {
                    tree = treeContext;
                    return true;
                }
            }

            tree = RecordingStore.FindCommittedTreeOf(rec);
            return tree != null;
        }

        /// <summary>
        /// Checks whether a vessel snapshot's situation is unsafe for spawning.
        /// FLYING and SUB_ORBITAL vessels are immediately killed by KSP's on-rails
        /// atmospheric pressure check (101.3 kPa at sea level). (#114)
        /// Pure static method for testability.
        /// </summary>
        internal static bool IsSnapshotSituationUnsafe(ConfigNode vesselSnapshot)
        {
            if (vesselSnapshot == null) return false;

            string sit = vesselSnapshot.GetValue("sit");
            if (string.IsNullOrEmpty(sit)) return false;

            // KSP situation strings: LANDED, SPLASHED, PRELAUNCH, FLYING,
            // SUB_ORBITAL, ORBITING, ESCAPING, DOCKED
            return sit.Equals("FLYING", System.StringComparison.OrdinalIgnoreCase)
                || sit.Equals("SUB_ORBITAL", System.StringComparison.OrdinalIgnoreCase);
        }

        #endregion
    }
}
