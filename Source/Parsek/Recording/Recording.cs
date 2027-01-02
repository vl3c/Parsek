using System;
using System.Collections.Generic;

namespace Parsek
{
    public enum LoopTimeUnit { Sec, Min, Hour, Auto }
    public enum GhostSnapshotMode { Unspecified = 0, Separate = 1, AliasVessel = 2 }

    public class Recording : IOrbitsJoinPoints, IHeldPlayablePayloadBounds
    {
        public string RecordingId = Guid.NewGuid().ToString("N");
        public int RecordingFormatVersion = RecordingSchema.CurrentRecordingFormatVersion;
        public int RecordingSchemaGeneration = RecordingSchema.CurrentRecordingSchemaGeneration;
        public List<TrajectoryPoint> Points = new List<TrajectoryPoint>();
        public List<OrbitSegment> OrbitSegments = new List<OrbitSegment>();
        public bool HasOrbitSegments => OrbitSegments != null && OrbitSegments.Count > 0;
        public List<PartEvent> PartEvents = new List<PartEvent>();
        public List<FlagEvent> FlagEvents = new List<FlagEvent>();
        public List<SegmentEvent> SegmentEvents = new List<SegmentEvent>();
        public List<TrackSection> TrackSections = new List<TrackSection>();

        // Controller parts at segment start (for identity tracking)
        public List<ControllerInfo> Controllers;  // null = not set (no controller data)

        // Cheat, debug and test tools used while this recording was flown, each with its
        // first-use UT (design 7.12, A3). Null when none, which writes no TOOL_USE child.
        public List<ToolUse> ToolUses;

        // True if vessel has no controller parts (debris). Minimal recording only.
        public bool IsDebris;

        // The half with no command part and no kerbal that a docking port of the recorded ship let go
        // (ParsekFlightSplitBrancher.RecordUndockedHalf). Such an undock is no Undock branch of the ship's
        // recording, so supply routes and loops go on reading that flight as if the half had never been
        // recorded: it rides no loop, ends no docked stay and leaves the station a foreign one.
        // Only ever set together with IsDebris. Saved as the optional key undockedHalf, written only when true.
        public bool UndockedHalf;

        // Set on parent-anchored recordings to the parent recording's id; null when
        // the recording has no parent anchor. Stamped on debris, on
        // controlled-decoupled children, and on any other parent-anchored recording.
        // The parent-anchor contract uses this field to choose parent-owned recording
        // and playback paths.
        public string ParentAnchorRecordingId;

        // Cascade depth from primary recording. 0 = primary recording (active vessel),
        // 1 = primary debris (boosters/fairings decoupled by gen-0 vessel). Background
        // splits whose parent is plain debris at Generation >= MaxRecordingGeneration are
        // skipped entirely - fragments-of-fragments stay alive in KSP but Parsek does not
        // track them; a parent with crew or a probe core records every breakup. See bug
        // #284 and BackgroundRecorder.HandleBackgroundVesselSplit.
        // Persisted in .sfs (RecordingTree.SaveRecordingInto/LoadRecordingFrom) so the
        // cascade cap remains correct after F5/F9 — without persistence, a gen-1 booster
        // would reload as gen-0 and a subsequent breakup would slip past the cap.
        public int Generation;

        // Loop sync: debris follows parent recording's loop clock (-1 = independent).
        // Index into CommittedRecordings / engine trajectories list. Recomputed by every
        // RunOptimizationPass; between passes the committed-list primitives
        // (RecordingStore.RemoveCommittedAt / InsertCommittedAt) shift it like any other
        // index-keyed state. Not serialized.
        public int LoopSyncParentIdx { get; set; } = -1;

        public bool LoopPlayback;
        /// <summary>
        /// Launch-to-launch period in seconds (#381). Must be &gt;= LoopTiming.MinCycleDuration.
        /// When less than the recording duration, successive launches overlap (multi-ghost
        /// overlap path). When greater, there is a pause window between cycles.
        /// </summary>
        public double LoopIntervalSeconds = LoopTiming.UntouchedLoopIntervalSentinel;
        public LoopTimeUnit LoopTimeUnit = LoopTimeUnit.Sec;
        public double LoopStartUT = double.NaN;  // NaN = use StartUT (loop entire recording)
        public double LoopEndUT = double.NaN;    // NaN = use EndUT (loop entire recording)
        public uint LoopAnchorVesselId;  // Anchor vessel for relative loop playback (0 = no anchor, use absolute positioning)
        // Live vessels outside this recording's tree that the active recorder anchored a
        // Relative section to (pid + launch guid + name + first use); null = none. Saved as the
        // optional FOREIGN_ANCHOR child nodes (ForeignAnchors), written only when present.
        internal List<ForeignAnchorRecord> ForeignAnchors;
        public string LoopAnchorBodyName;  // Body the anchor was on when loop was configured (null = not set)

        // UI grouping tags (e.g. "Synthetic", "Part Showcase") — multi-group membership
        public List<string> RecordingGroups;
        public string AutoAssignedStandaloneGroupName;
        // Set when a load folded a hand-made folder away from this recording
        // (ManualFolderFoldBack): different folders used to keep RecordingOptimizer.CanAutoMerge
        // from joining it with a neighbour, so the fold must not let a merge happen that the
        // player's folders refused. Saved as the optional key folderMergeHold.
        public bool FolderMergeHold;
        // A row of split rules 1 to 3 whose player settings (loop, loop range, ghost off, hide,
        // loop interval or anchor) refused a merge, a trim or a split at an optimization pass:
        // the refusal stays when the setting is undone (RecordingOptimizer.SettingsHold.cs, todo
        // COMMITTED-ROW-IMMUTABILITY-GAPS gap 5). A RecordingOptimizer.SettingsHoldKind mask.
        // Saved as the optional key settingsHold, written only while non-zero.
        public int SettingsHold;

        // Dirty flag: true when sidecar file data (trajectory, events, sections) has changed
        // since last SaveRecordingFiles call. Checked in OnSave to skip unchanged recordings.
        [NonSerialized] public bool FilesDirty;

        // Sidecar epoch: monotonically increasing counter stamped into both .sfs metadata
        // and .prec sidecar file on each write. On load, if the .prec epoch doesn't match
        // the .sfs epoch, the sidecar is stale (written by a different save point) and
        // trajectory data is skipped. See bug #270.
        // Intentionally NOT [NonSerialized] — persists via ConfigNode in RecordingTree
        // Save/LoadRecordingInto so the epoch survives scene reloads.
        internal int SidecarEpoch;

        // Set when an out-of-band write (RecordingStore.FlushDirtyFiles) rewrote the
        // sidecars WITHOUT advancing SidecarEpoch, so the .prec content changed under an
        // epoch an older .sfs (a quicksave) may also carry. The next OnSave treats it like
        // FilesDirty and rewrites with incrementEpoch=true, putting .prec and .sfs on N+1
        // together; any epoch-advancing write clears it. Process-lifetime only: committed
        // recordings live in the static RecordingStore, so it survives scene changes, and
        // it is lost on quit, which is the accepted window (see the flush's docs).
        [NonSerialized] internal bool SidecarEpochAdvancePending;

        // Content hashes of the three hashed sidecars (design-load-restores-the-save.md 4.4):
        // per kind, the hash of the bytes memory holds - the bytes last written or read.
        // Null = unknown. Persisted (sparse) next to sidecarEpoch so a save names the exact
        // bytes it was written with. A recording whose hydration failed keeps the hash its
        // save named, so the next save names the same bytes again. sidecarEpoch keeps its
        // own meaning (route proof of source, the .pann cache key).
        internal string PrecHash;
        internal string VesselSnapshotHash;
        internal string GhostSnapshotHash;

        // Set when the recording was hydrated inside a Cold OnLoad, where a named hash
        // resolves to a retained version; a later lazy snapshot hydration follows the same rule.
        [NonSerialized] internal bool SidecarVersionsResolved;

        // Runtime-only hydration state: LoadRecordingFiles can fail because the current save
        // point does not have a compatible sidecar for this recording. These flags are used to
        // avoid destructive follow-on behavior (for example pruning an empty leaf that only
        // looks empty because sidecar hydration was rejected).
        [NonSerialized] internal bool SidecarLoadFailed;
        [NonSerialized] internal string SidecarLoadFailureReason;
        [NonSerialized] internal int LoadedTrajectorySchemaGeneration;
        [NonSerialized] internal string LoadedTrajectoryMagicTag;
        [NonSerialized] internal bool LoadedTrajectorySchemaCompatible;
        [NonSerialized] internal string LoadedTrajectorySchemaFailureReason;

        // Set when an active or pending tree restore kept this recording although its files
        // could not be read (todo LOAD-UNREADABLE-FILE-DROPS-RECORDING): memory names the
        // epoch and hashes its save named and holds only what did load. No sidecar write and
        // no optimizer pass touches it while set and nothing new was recorded into it, so a
        // later load reads those files again. SidecarUnreadableKeptPayloadSize is its payload
        // size at the keep (RecordingSidecarStore.PayloadSizeForUnreadableKeep): once something
        // is recorded into it, its next write first reads the named bytes again and keeps them
        // under the new data (RecordingSidecarStore.ResolveUnreadableKeepBeforeWrite).
        // SidecarUnreadableKeptCommittedCopy is a copy of the committed recording a merge replaced
        // with this one while its files were still held: the only holder of the committed data if
        // those files turn out to be torn.
        // All cleared with the hydration failure (RecordingSidecarStore.ClearSidecarLoadFailure).
        [NonSerialized] internal bool SidecarUnreadableKept;
        [NonSerialized] internal int SidecarUnreadableKeptPayloadSize;
        [NonSerialized] internal Recording SidecarUnreadableKeptCommittedCopy;

        // Playback-only conics over the recording's unrecorded coast holes (UnrecordedCoastBridge,
        // todo REWATCH-COAST-THROUGH-BODY). Never written: a bridge put in OrbitSegments or
        // TrackSections would be promoted into a sidecar section on the next write.
        [NonSerialized] internal UnrecordedCoastBridgeCache CoastBridgeCache;

        [NonSerialized] internal bool SegmentBodyDisplayLabelCacheValid;
        [NonSerialized] internal string SegmentBodyDisplayLabelCache;
        [NonSerialized] internal int SegmentBodyDisplayLabelCachePointCount;
        [NonSerialized] internal int SegmentBodyDisplayLabelCacheTrackSectionCount;
        [NonSerialized] internal string SegmentBodyDisplayLabelCacheSegmentBodyName;
        [NonSerialized] internal string SegmentBodyDisplayLabelCacheStartBodyName;
        [NonSerialized] internal string SegmentBodyDisplayLabelCacheLastPointBodyName;

        // T2.1 body-path sequence memo (RecordingSegmentLabels.GetBodyTransitionSequence): the walk is
        // O(Points) and reached from the Missions header's per-frame facts rebuild, so it is
        // cached behind the same content signature the display-label cache above uses. A null
        // cache list means "not computed"; callers must treat the returned list as read-only.
        [NonSerialized] internal List<string> BodyTransitionSequenceCache;
        [NonSerialized] internal int BodyTransitionSequenceCachePointCount;
        [NonSerialized] internal int BodyTransitionSequenceCacheTrackSectionCount;
        [NonSerialized] internal string BodyTransitionSequenceCacheSegmentBodyName;
        [NonSerialized] internal string BodyTransitionSequenceCacheStartBodyName;
        [NonSerialized] internal string BodyTransitionSequenceCacheLastPointBodyName;

        // Bug #572 follow-up (PR after #572). Transient marker set by
        // ParsekScenario.RestoreCommittedSidecarPayloadIntoActiveTreeRecording when
        // an active-tree record is repaired from the matching committed tree
        // because its sidecar hydration failed. The immediately-following
        // FinalizeTreeRecordings on scene exit must NOT infer Landed/Splashed
        // from this recording's last trajectory point — the trajectory came
        // from the same committed copy that already lacked a terminal state,
        // so the "vessel was alive when unloaded" assumption that justifies
        // surface inference does not apply. The Re-Fly strip path makes the
        // missing live vessel a deliberate kill, not an unload. See
        // ParsekFlight.FinalizeIndividualRecording / EnsureActiveRecordingTerminalState
        // and docs/dev/plans/refly-finalize-stripped-vessel-landed-fix.md for
        // rationale. NotSerialized so a fresh session always reads false.
        [NonSerialized] internal bool RestoredFromCommittedTreeThisFrame;

        /// <summary>
        /// Clears every end-of-recording spawn bookkeeping field as one set: the spawn claim
        /// (<see cref="VesselSpawned"/>, <see cref="SpawnedVesselPersistentId"/>), the attempt
        /// and death counters and the abandon family (<see cref="SpawnAbandoned"/>,
        /// <see cref="WalkbackExhausted"/>, <see cref="CollisionBlockCount"/>,
        /// <see cref="DuplicateBlockerRecovered"/>, <see cref="SpawnedDebrisGone"/>). The resets that put a recording back to
        /// "no vessel yet" (the in-session load, the Re-Fly strip reconcile, a rewind) all go
        /// through here, so none leaves a stale abandon behind: a stale
        /// <see cref="SpawnAbandoned"/> made the spawn core read a later failed attempt as
        /// spawned (<c>VesselSpawned = SpawnAbandoned || pid != 0</c>) and switched off the
        /// spawn-death check of a later successful one. The terminal-orbit safety verdict is
        /// the caller's (<c>TerminalOrbitSpawnSafety.Clear</c>), and recorded content
        /// (<see cref="VesselDestroyed"/>, the terminal state) is never touched here.
        /// </summary>
        /// <summary>
        /// Settles a spawned debris end vessel that has left the world: spawned, with no
        /// vessel, abandoned, and <see cref="SpawnedDebrisGone"/> so the settle survives a
        /// save. No spawn death is counted.
        /// </summary>
        internal void MarkSpawnedDebrisGone()
        {
            VesselSpawned = true;
            SpawnedVesselPersistentId = 0;
            SpawnAbandoned = true;
            SpawnedDebrisGone = true;
        }

        internal void ClearTransientSpawnState()
        {
            VesselSpawned = false;
            SpawnedVesselPersistentId = 0;
            SpawnAttempts = 0;
            SpawnDeathCount = 0;
            CollisionBlockCount = 0;
            SpawnAbandoned = false;
            WalkbackExhausted = false;
            DuplicateBlockerRecovered = false;
            SpawnedDebrisGone = false;
        }

        /// <summary>
        /// Marks this recording as needing its <c>.prec</c> sidecar file rewritten
        /// on the next <c>OnSave</c>. MUST be called after any mutation to
        /// <see cref="Points"/>, <see cref="PartEvents"/>, <see cref="OrbitSegments"/>,
        /// <see cref="FlagEvents"/>, or <see cref="TrackSections"/> — the sidecar is
        /// only written when <see cref="FilesDirty"/> is true, so without this call
        /// the data lives only in memory and is lost on scene reload
        /// (<see cref="TryRestoreActiveTreeNode"/> reads the stale file and
        /// produces a 0-point recording). See <c>docs/dev/todo-and-known-bugs.md</c>
        /// #273 for the 2026-04-09 data-loss bug this invariant closes.
        /// </summary>
        internal void MarkFilesDirty()
        {
            FilesDirty = true;
            InvalidateSegmentBodyDisplayLabelCache();
        }

        internal void InvalidateSegmentBodyDisplayLabelCache()
        {
            SegmentBodyDisplayLabelCacheValid = false;
            SegmentBodyDisplayLabelCache = null;
            SegmentBodyDisplayLabelCachePointCount = 0;
            SegmentBodyDisplayLabelCacheTrackSectionCount = 0;
            SegmentBodyDisplayLabelCacheSegmentBodyName = null;
            SegmentBodyDisplayLabelCacheStartBodyName = null;
            SegmentBodyDisplayLabelCacheLastPointBodyName = null;
        }

        [NonSerialized] internal string PreReFlyAnchorSessionId;
        [NonSerialized] internal List<TrajectoryPoint> PreReFlyAnchorPoints;
        [NonSerialized] internal List<OrbitSegment> PreReFlyAnchorOrbitSegments;
        [NonSerialized] internal List<TrackSection> PreReFlyAnchorTrackSections;
        [NonSerialized] private string cachedPreReFlyAnchorRecordingSessionId;
        [NonSerialized] private Recording cachedPreReFlyAnchorRecording;

        /// <summary>
        /// True on a transient, non-store-registered Recording built only to carry a
        /// trajectory through a serializer, which SHARES a real recording's
        /// <see cref="RecordingId"/> while holding a DIFFERENT section list (today the
        /// pre-Re-Fly anchor snapshot from
        /// <see cref="BuildPreReFlyAnchorTrajectoryRecording"/>).
        ///
        /// <para>
        /// Consumed by <c>OrbitSegmentCheckpointBridge.InvalidateSectionAnnotationsForOrdinalShift</c>:
        /// normalizing a detached snapshot's sections says nothing about the ordinals
        /// the REAL recording's derived annotations are keyed to, so the invalidation
        /// must not fire for it. Any future synthetic id-sharing Recording that gets
        /// run through the sidecar codecs must set this too.
        /// </para>
        /// </summary>
        [NonSerialized] internal bool IsDetachedSyntheticSnapshot;

        // Atmosphere segment metadata
        public string SegmentPhase;      // "atmo", "exo", "approach", or "surface" (null = untagged/legacy)
        public string SegmentBodyName;   // body name at split point (e.g., "Kerbin", "Duna")

        // The optimizer split rules this recording is judged by (owner ruling Q5, "freeze old
        // recordings"; RecordingOptimizer.SplitRules.cs). 0 = not committed yet (stamped with
        // the current version when it enters the committed list), 1 = the rules before
        // 2026-11-21 (what a recording saved without the key loads as), 2 = the current rules.
        // Persisted as `splitRuleVersion`, written only above 1 (an in-flight tree is stamped
        // before it is saved).
        public int SplitRuleVersion;

        // The row's mission-profile role, stamped by the optimizer split pass on version-2 and
        // later rows (RecordingOptimizer.SegmentRoles: ascent, space, aerobraking, reentry,
        // approach, surface, atmosphere; version 3 adds circularization, orbit, transfer,
        // injection, deorbit, descent). null = untagged (version 1, EVA, never split). Two rows with
        // different roles never merge back. Persisted as `segmentRole`.
        public string SegmentRole;

        // Split rule version 4 (docs/dev/design-split-rule-v4.md 1.6, 6.1; not wired while
        // version 3 is current, so nothing sets these yet). SplitPending: a version-4 row the
        // commit's optimization pass has not organized yet. SplitCommitEnd: on a pending row,
        // its end was its line's end at the commit that added it, so a later pass reads that
        // end as a commit end (3.9). Persisted as `splitPending` / `splitCommitEnd`, each
        // written only while true (additive optional keys, no format bump).
        public bool SplitPending;
        public bool SplitCommitEnd;

        // Location context (Phase 10) — body, biome, situation at recording start and end
        public string StartBodyName;     // body at recording start (null = not set / legacy)
        public string StartBiome;        // biome at recording start (null = not set / unavailable)
        public string StartSituation;    // vessel situation at recording start (null = not set)
        public string EndBiome;          // biome at recording end (null = not set / unavailable)
        public string LaunchSiteName;    // stock/mod launch site name (null = not launched from a site)
        // false = hide ghost during playback. Visual-only: does not affect ledger
        // actions, vessel spawn, crew reservations, or resource budget. (bug #433)
        public bool PlaybackEnabled = true;
        // The player's toggle plus the derived launch-site-only hide (LaunchSiteOnlyGhost):
        // what every ghost host reads. Same visual-only contract as PlaybackEnabled.
        internal bool GhostVisible => PlaybackEnabled && !IsHiddenByGhostRule();

        /// <summary>
        /// The derived ghost-hide rule <see cref="GhostVisible"/> consults, installed by its
        /// owner (<c>LaunchSiteOnlyGhost.EnsureGhostHiddenRuleInstalled</c>, run by that
        /// type's static constructor and by the committed store's type initialiser) so this
        /// data type does not reference the module that computes it. The rule can only
        /// answer true for a recording in a committed tree, and the store is initialised
        /// before any tree is committed, so it is always installed when it matters. Null
        /// reads as "not hidden".
        /// </summary>
        internal static Func<Recording, bool> GhostHiddenRule;

        private bool IsHiddenByGhostRule()
        {
            Func<Recording, bool> rule = GhostHiddenRule;
            return rule != null && rule(ShipRowOf ?? this);
        }
        public bool Hidden;                  // true = hidden from recordings list (unless Show Hidden is on)

        // EVA child recording linkage
        public string ParentRecordingId;
        public string EvaCrewName;

        // Chain linkage (multi-segment recording chains)
        public string ChainId;       // null = standalone; shared GUID for chain members
        public int ChainIndex = -1;  // -1 = not chained; 0-based position within chain
        public int ChainBranch;      // 0 = primary path; >0 = parallel continuation (ghost-only, no spawn)
        /// <summary>
        /// The DISPLAY name: the vessel identity's current name (a player decision held by
        /// <c>VesselNameStore</c>) when one covers this leg, else <see cref="RecordedName"/>.
        /// Memory only in that role: the save writes <see cref="RecordedName"/> under the
        /// <c>vesselName</c> key (owner rule 2026-12-07: a recording never changes after it is
        /// made). Change it for display through <see cref="SetDisplayVesselName"/>.
        /// </summary>
        public string VesselName = "";

        /// <summary>
        /// The name stock gave the vessel when this leg was recorded (design-vessel-and-mission-names.md
        /// 6.3, ruling 10). Null means "never set apart from <see cref="VesselName"/>": then
        /// <see cref="VesselName"/> still holds the recorded name, because every display write
        /// (<see cref="SetDisplayVesselName"/>) fills this field first. Read it through
        /// <see cref="RecordedName"/>.
        /// </summary>
        public string RecordedVesselName;

        /// <summary>The name this leg was recorded with: <see cref="RecordedVesselName"/>, else <see cref="VesselName"/>.</summary>
        internal string RecordedName => RecordedVesselName ?? VesselName;

        /// <summary>
        /// Sets the name at recording time (a leg captured from a live vessel, a codec read, an
        /// open leg taking stock's automatic name): both the recorded and the display name.
        /// </summary>
        internal void SetRecordedVesselName(string name)
        {
            VesselName = name;
            RecordedVesselName = name;
        }

        /// <summary>
        /// Sets the display name only (the vessel name apply pass, a revert undo): the recorded
        /// name is frozen first, so the save keeps writing what the leg was recorded with.
        /// </summary>
        internal void SetDisplayVesselName(string name)
        {
            if (RecordedVesselName == null) RecordedVesselName = VesselName;
            VesselName = name;
        }

        /// <summary>
        /// A new leg or copy made from <paramref name="source"/> (a clone, a split half, a fork, a
        /// merge, a repair): it takes both the source's display and recorded names.
        /// </summary>
        internal void CopyVesselNamesFrom(Recording source)
        {
            if (source == null) return;
            VesselName = source.VesselName;
            RecordedVesselName = source.RecordedVesselName;
        }

        // --- Tree linkage (null for legacy/standalone recordings) ---
        public string TreeId;                          // null = standalone (pre-tree recording)
        public int TreeOrder = -1;                    // persisted insertion / creation order within the tree
        public uint VesselPersistentId;                // 0 = not set

        // Launch-unique vessel identity (KSP Vessel.id Guid, "N" format; null/empty = unknown).
        // VesselPersistentId is craft-baked and reused across every launch of the same .craft,
        // so it cannot distinguish two launches of one craft. Vessel.id is assigned fresh per
        // launch (not stored in the .craft) and is therefore the launch-unique discriminator.
        // Captured at record-start; backfilled on load from the snapshot's `pid` value when empty.
        // Used as a positive disambiguator: a VesselPersistentId match is only an identity match
        // when this Guid also agrees (a known mismatch conclusively means a different launch;
        // an empty Guid on either side falls back to pid-only behavior). See VesselLaunchIdentity.
        public string RecordedVesselGuid;             // null/empty = unknown (legacy / not captured)

        // --- Terminal state ---
        public TerminalState? TerminalStateValue;      // null = not yet terminated (still recording or legacy)

        // True when the terminal is Parsek's own prediction, false when KSP or the player
        // reached it. Destroyed: an extrapolated crash stamped while KSP still had the vessel,
        // or one it never saw destroyed. It does NOT spare the crew: a Destroyed ending kills
        // them whether KSP destroyed the vessel or Parsek predicted the crash (owner ruling
        // Q6c); the takeover (Q1b) and the playback read it. Landed / Splashed: a chute
        // descent Parsek predicted to touchdown (owner ruling Q4), which keeps the separation
        // open for a Re-Fly (Q4c); the crew stay Aboard as on any landing. Orbiting /
        // SubOrbital: a final orbit a predicted tail reached (owner ruling Q8: an escape
        // followed to its last body, a coast past a patched-conic change); stock holds the
        // vessel on rails meanwhile and may still meet what the predictor missed, so the
        // reconciler squares it with stock (P-STOCK); the crew stay Aboard. Every other
        // terminal keeps it false (Recording.IsPredictableTerminal). Persisted sparse as
        // terminalPredicted (written only when true; absent = false). Decided only through
        // StampTerminalState (the codec and the copy sites carry it).
        public bool TerminalPredicted;

        // True when the Destroyed terminal sealed an identity loss over a remnant KSP still
        // keeps (a breakup wreck that lost the recorded controllers, MarkDestroyedAtTerminal
        // with vesselSurvives). The vessel itself was not destroyed, so its crew are decided
        // per part (owner ruling Q6b): only a kerbal whose part KSP destroyed, or who is no
        // longer aboard the remnant, dies. Only with a Destroyed terminal; persisted sparse as
        // terminalRemnantSurvives. Decided only through StampTerminalState.
        public bool TerminalRemnantSurvives;

        // True on a Destroyed ending whose replay ends without the destroyed-vessel explosion
        // (owner ruling 2026-11-21): a chuted craft stock deleted out of range is recorded as
        // stock decided (vessel gone, crew dead, no spawn), but its ghost comes down under its
        // canopies to the ground and ends there quietly. A marker, not derived: a chute descent
        // that ends Destroyed is otherwise a crash (too fast under its canopies, which explodes),
        // and the stock deletion that tells them apart is not visible in the recorded data.
        // Also a loaded vessel a mod removed whole, with no part exploding (KerbalFX BlastFX's
        // cleanup of a lone separator, BackgroundRecorder.IsRemovalWithoutExplosion).
        // Persisted sparse as quietEnd (written only when true). Decided only through
        // StampTerminalState (the codec and the copy sites carry it); kept only with Destroyed.
        public bool QuietDestroyedEnd;

        // True when the recorder saw a part of the vessel explode as the vessel ended: its
        // Destroyed end is a real explosion, so the shape that tells a removed separator in a
        // flight recorded before 2026-12-26 (RemovedPieceEnding.IsRemovedSeparatorEnd) does not
        // speak for it. Persisted sparse as explodedEnd; read only with a Destroyed ending.
        public bool ExplodedAtEnd;

        // True on a predicted Orbiting ending whose low point sits among the body's peaks and
        // whose ground scan found no crash in the passes it checked (owner ruling 2026-11-22):
        // the replay ends where Parsek stopped checking the ground and the stage spawns there on
        // its orbit with its crew aboard; from then on stock decides. The spawn safety check
        // lets this one ending through its periapsis floor; every other reader keeps the floor.
        // A marker, not derived: an Orbiting verdict below the floor is otherwise a defect.
        // Persisted sparse as groundScanEnd (written only when true). Decided only through
        // StampTerminalState (the codec and the copy sites carry it); kept only with a
        // predicted Orbiting ending.
        public bool GroundScanEndOrbit;

        // The latest UT at which Parsek saw stock hold this recording's own vessel (its launch
        // guid) in the current timeline: stamped when a predicted chute touchdown commits while
        // the vessel is still in the game, and on every reconciler pass that finds it. NaN =
        // not known in this timeline (an older recording, or a time-travel load to before the
        // stamp cleared it). PredictedTouchdownStockFate reads it to tell "stock deleted the
        // vessel" (it was here and is gone) from "this timeline has not reached it yet" (a
        // rewind: the replay spawns it at its touchdown). Bookkeeping, not recorded content.
        // Persisted sparse as stockHeldUT (written only when finite).
        public double StockHeldVesselUT = double.NaN;

        // The UT at which the vessel of a predicted ending stopped being one of its own in the
        // current timeline: another ship absorbed it in a dock or a grab (Part.Couple destroys
        // the absorbed Vessel, and an undock gives the piece a new Vessel.id), or its kerbal
        // boarded. No vessel carries its launch guid from then on, so its absence is not stock's
        // deletion. NaN = not merged. Cleared like StockHeldVesselUT by a time-travel load to
        // before it. Persisted sparse as mergedAwayUT (written only when finite).
        public double MergedAwayUT = double.NaN;

        // The kerbals stock actually recovered with the vessel, read from the recovered
        // ProtoVessel (or, for the flight-scene Recover, the live vessel when the request armed)
        // at the recovery, before the end snapshot is dropped. A kerbal named here is Recovered
        // whatever seat he started in (he may have moved by IVA out of a part that later
        // exploded); null = not known (an older recording, or a recovery stamped without the
        // vessel's crew), and the per-part rule then reads the start seat. Only with a Recovered
        // terminal; persisted sparse as a RECOVERED_CREW node. Decided only through
        // StampTerminalState (the codec and the copy sites carry it).
        public List<string> RecoveredCrewNames;

        // The stock ground-science cluster (DeployedScience SCIENCECLUSTER node) whose
        // controller part is in this recording's end vessel, saved at the tree commit so a
        // later end spawn can register it again with its progress kept
        // (GroundScienceClusterCopy). Written once, never refreshed; null = none. Persisted
        // sparse as a GROUND_SCIENCE_CLUSTER child node; travels with the end state.
        public ConfigNode GroundScienceClusterNode;

        // Terminal orbit (for Orbiting/SubOrbital terminal state)
        // Stored as Keplerian elements to avoid runtime Orbit object dependency in tests.
        public double TerminalOrbitInclination;
        public double TerminalOrbitEccentricity;
        public double TerminalOrbitSemiMajorAxis;
        public double TerminalOrbitLAN;
        public double TerminalOrbitArgumentOfPeriapsis;
        public double TerminalOrbitMeanAnomalyAtEpoch;
        public double TerminalOrbitEpoch;
        public string TerminalOrbitBody;

        /// <summary>The recorded terminal orbit as a zero-length segment at its epoch.</summary>
        internal OrbitSegment TerminalOrbitAsSegment()
        {
            return new OrbitSegment
            {
                startUT = TerminalOrbitEpoch,
                endUT = TerminalOrbitEpoch,
                inclination = TerminalOrbitInclination,
                eccentricity = TerminalOrbitEccentricity,
                semiMajorAxis = TerminalOrbitSemiMajorAxis,
                longitudeOfAscendingNode = TerminalOrbitLAN,
                argumentOfPeriapsis = TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = TerminalOrbitMeanAnomalyAtEpoch,
                epoch = TerminalOrbitEpoch,
                bodyName = TerminalOrbitBody,
                isPredicted = true
            };
        }

        /// <summary>
        /// True when the recording ends on an escape trajectory that spawns on its recorded
        /// path (owner ruling Q10, 2026-11-18): see <see cref="EscapeTrajectoryTerminal"/>.
        /// </summary>
        internal static bool IsEscapeTrajectoryTerminal(Recording rec)
        {
            return IsEscapeTrajectoryTerminal(rec, out _);
        }

        /// <summary>
        /// True when the recording could be an escape-trajectory terminal once its vessel
        /// snapshot is read: SubOrbital with a propagatable recorded terminal orbit. The
        /// closed-conic escape evidence is the snapshot's own situation, so a consumer that
        /// holds no snapshot (the lazy re-hydration) asks this, then the full test.
        /// </summary>
        internal static bool IsEscapeTrajectoryTerminalCandidate(Recording rec)
        {
            return rec != null
                && rec.TerminalStateValue == TerminalState.SubOrbital
                && EscapeTrajectoryTerminal.IsPropagatableTerminalOrbit(rec.TerminalOrbitAsSegment());
        }

        /// <inheritdoc cref="IsEscapeTrajectoryTerminal(Recording)"/>
        internal static bool IsEscapeTrajectoryTerminal(Recording rec, out string evidence)
        {
            evidence = null;
            // The terminal is the first thing the test reads: asked here, no other ending
            // composes its orbit or reads its snapshot (asked per recording on every frame).
            return rec != null
                && rec.TerminalStateValue == TerminalState.SubOrbital
                && EscapeTrajectoryTerminal.IsEscapeTerminal(
                    rec.TerminalStateValue,
                    rec.TerminalOrbitAsSegment(),
                    rec.VesselSnapshot?.GetValue("sit"),
                    out evidence);
        }

        // Terminal surface position (for Landed/Splashed terminal state)
        public SurfacePosition? TerminalPosition;      // null if not landed/splashed

        // Authoritative endpoint decision captured at finalize/load-heal time.
        // Phase = which persisted source drives endpoint resolution.
        // Body = body paired with that phase, so exact-boundary point/orbit cases
        // do not have to be re-inferred from timestamp epsilon checks later.
        public RecordingEndpointPhase EndpointPhase;
        public string EndpointBodyName;

        // Height above sea level of the ground under the recording's end, built grounds included
        // when read from a loaded ship (ghost tail lift, spawn corrections). NaN = not set
        // (non-surface terminal state). A landed end that builds up
        // to 1.0.5 finalized from the cache (a dropped booster) holds its height ABOVE GROUND
        // here; the tail lift detects it (TerrainCorrector.StoredTerrainIsHeightAboveGround).
        public double TerrainHeightAtEnd = double.NaN;

        // Per-crew end state (inferred at commit time from terminal state + snapshot)
        // null = not yet populated (legacy recording or pre-commit).
        public Dictionary<string, KerbalEndState> CrewEndStates;
        // True once PopulateCrewEndStates has reached a final answer for this
        // recording. This remains false for legacy/unprocessed recordings, and
        // becomes true even when the recording is confirmed to have no crew.
        public bool CrewEndStatesResolved;

        // Stock crew respawn policy (Difficulty.MissingCrewsRespawn / RespawnTimer) as it
        // stood when this recording's crew end states first recorded a death. Stamped once
        // and never re-read from the live difficulty, so a later difficulty edit does not
        // rewrite a recorded death. Null = not stamped (no death recorded, or a death
        // recorded before the stamp existed): the death is permanent.
        public bool? CrewDeathRespawns;
        // Seconds from the death to the respawn, stamped with CrewDeathRespawns. NaN when
        // unstamped.
        public double CrewDeathRespawnSeconds = double.NaN;

        // Resource manifests (Phase 11) — per-resource amount/capacity at recording start and end
        // null = no data (legacy recording or not yet captured)
        internal Dictionary<string, ResourceAmount> StartResources;
        internal Dictionary<string, ResourceAmount> EndResources;

        // Inventory manifests (Phase 11) — per-item count/slots at recording start and end
        // null = no data (legacy recording or no inventory items)
        internal Dictionary<string, InventoryItem> StartInventory;
        internal Dictionary<string, InventoryItem> EndInventory;
        public int StartInventorySlots;  // total inventory slot capacity at start (0 = no data / no inventory)
        public int EndInventorySlots;    // total inventory slot capacity at end

        // Crew manifests (Phase 11) — per-trait crew count at recording start and end
        // null = no data (legacy recording or no crew)
        internal Dictionary<string, int> StartCrew;
        internal Dictionary<string, int> EndCrew;

        // PID of vessel docked to at this segment's boundary (0 = not a dock segment)
        public uint DockTargetVesselPid;

        // Route-facing connection metadata. TransferTargetVesselPid is the
        // connected endpoint vessel PID at a logistics-relevant boundary;
        // TransferKind identifies the producer contract (DockingPort or Grapple; Unknown fails closed at route admission).
        public uint TransferTargetVesselPid;
        internal RouteConnectionKind TransferKind;

        // Logistics proof metadata. RouteConnectionWindows are completed
        // dock/undock windows with transport- and endpoint-scoped manifests;
        // RouteOriginProof proves non-KSC origin debit authority.
        internal List<RouteConnectionWindow> RouteConnectionWindows;
        internal RouteOriginProof RouteOriginProof;

        /// <summary>Root part id of the vessel the flight started docked to, 0 when it did not.</summary>
        internal uint StartDockedOriginRootPartUId => RouteOriginProof?.StartDockedOriginRootPartUId ?? 0u;

        /// <summary>
        /// For the piece a commit appends to a saved recording: takes the depot an undock of the later
        /// flight bound. A cut keeps the start-docked proof on the first half, and here that half is
        /// dropped for the committed row <paramref name="oldTip"/>, which was saved while docked and is
        /// not written. A row whose own undock named the depot keeps the only answer.
        /// </summary>
        internal void TakeBoundOriginProof(Recording oldTip, Recording live)
        {
            if (RouteOriginProof == null && live.StartDockedOriginRootPartUId != 0u
                && oldTip.StartDockedOriginRootPartUId == 0u)
                RouteOriginProof = live.RouteOriginProof.DeepClone();
        }

        // The game's own delta-v readout at launch, burns, staging, separations and the end
        // (design-mission-profile.md section 8.1), in UT order; null = none (an old flight,
        // a background-only recording, or the stock Delta-V calculation off). Display data
        // only: playback, spawning, the ledger and the optimizer's decisions never read it.
        // The focused recorder writes it straight into the tree recording; saved as the
        // optional DELTAV metadata node (DeltaVSnapshotCodec).
        internal List<DeltaVSnapshot> DeltaVSnapshots;

        // Where the vessel's science data went: each move of a subject into or out of one of
        // its holders (a part, or the kerbal on EVA), in UT order; null = none (an old flight,
        // or no data moved). Display data only (the vessel Log): playback, spawning, the ledger
        // and the optimizer's decisions never read it. The science data tracker writes it
        // straight into the tree recording; saved as the optional SCIENCE_DATA metadata node
        // (ScienceDataMoveCodec).
        internal List<ScienceDataMove> ScienceDataMoves;

        // Who sat in which seat, one entry per change, in UT order; null = none (an old flight, or
        // never a crew). Read by the cabin view of a watched ship alone (owner ruling 2026-12-24):
        // playback, the idle-visit check, the trims, the spawn at the end and the ledger never read
        // it. The crew seating tracker writes it straight into the tree recording; saved as the
        // optional CREW_SEATS metadata node (CrewSeatingCodec).
        internal List<CrewSeating> CrewSeatings;

        // The kerbals a crew mod took out of the ship alive and put nowhere else, in UT order;
        // null = none. Read by the crew end states and holds (KerbalsModule): such a kerbal is not
        // lost, and free once the recording is over. The idle-visit check keeps a visit that has one.
        // CrewTakenOutTracker writes it straight into the tree recording; saved as the optional
        // CREW_TAKEN_OUT metadata node (CrewTakenOutCodec).
        internal List<CrewTakenOut> CrewTakenOutAlive;

        /// <summary>
        /// What only the running game knew of the flown ship, by date (<see cref="FlightNoteList"/>): its weight and value at a few moments and
        /// the best of what its instruments read. Written in a multiplayer game only; null for none, and then the save has no node for it.
        /// </summary>
        internal List<FlightNote> FlightNotes;

        // Full-run transport-scoped cargo manifest (M2 / plan D3). null = no
        // data (pre-M2 recording, BG-voided leg, or optimizer-split half) -
        // the analysis presence gate degrades such trees to legacy behavior.
        // See RouteRunCargoManifest for the START/END lifecycle contract.
        internal RouteRunCargoManifest RouteRunManifest;

        // Sticky background-void tombstone (M2 review follow-up): set when this
        // leg transited background and its run manifest was voided. Without
        // it, a null manifest is indistinguishable from never-captured, so a
        // leg that voided before its first sample landed (still "at birth" by
        // the payload check) could re-capture a mid-life START baseline on
        // promotion. Checked by ShouldCaptureRunManifestStartHalf (voided ->
        // never re-capture, fail-closed to legacy analysis). Bookkeeping only:
        // deliberately EXCLUDED from RouteProofHasher - it is not part of the
        // witnessed transfer.
        public bool RunManifestVoided;

        // Witnessed harvest windows (M2 / plan D4): converter-activity spans
        // with start/end transport manifests. null = none witnessed (or pre-M2
        // recording / optimizer-split half). Windows live on the recorder side
        // during an active leg and land here via the active-stop capture.
        internal List<RouteHarvestWindow> RouteHarvestWindows;

        // Background recording: surface position for landed/splashed vessels
        public SurfacePosition? SurfacePos;            // null if not a background landed vessel

        // Rewind-to-Staging (design doc section 5.5)
        // MergeState tri-state replaces the binary committed/uncommitted flag.
        // Immutable is the legacy default: every recording reachable from a committed
        // tree was sealed pre-feature. NotCommitted/CommittedProvisional become possible
        // only once the Rewind-to-Staging feature is live.
        public MergeState MergeState = MergeState.Immutable;
        // Session GUID for recordings produced during an active re-fly session. Null
        // outside sessions. Used by the load-time spare-set logic when a session crashed.
        public string CreatingSessionId;
        // Transient: set only on NotCommitted provisional re-fly recordings to signal
        // the intended supersede target. Replaced by a concrete RecordingSupersedeRelation
        // at merge time and cleared. Non-empty values on Immutable/CommittedProvisional
        // recordings are treated as cleared at load with a Warn (legacy-write safety).
        public string SupersedeTargetId;
        // Rewind-Point back-pointer for provisional re-fly recordings. Null outside sessions.
        public string ProvisionalForRpId;
        /// <summary>
        /// Stamp identifying which <c>SwitchSegmentSession</c> owns this recording.
        /// Not to be confused with <see cref="CreatingSessionId"/>, which is owned by
        /// Re-Fly sessions. Discard, sidecar cleanup, and event purge for switch/Fly
        /// segments match by this field, not <see cref="CreatingSessionId"/>.
        /// <para>Visibility note (LOW 9, PR #876 review): the public modifier matches
        /// the public-field convention used by the peer ownership fields above
        /// (<see cref="CreatingSessionId"/>, <see cref="SupersedeTargetId"/>,
        /// <see cref="ProvisionalForRpId"/>). Do not narrow to internal without
        /// auditing reflective serialization callers (ScenarioWriter test
        /// generator, save/load ConfigNode round-trips).</para>
        /// </summary>
        public string SwitchSegmentSessionId = null;

        // Branch linkage
        public string ParentBranchPointId;             // null for root recording
        public string ChildBranchPointId;              // null for leaf recordings

        // Explicit UT range for the recording's outer semantic boundary
        // (background-only recordings, split/merge boundaries, etc.).
        // These values may extend the computed payload bounds, but must never shrink them:
        // StartUT only uses ExplicitStartUT when it is earlier than the actual trajectory
        // start, and EndUT only uses ExplicitEndUT when it is later than the actual
        // trajectory end. Ghost activation-start resolution depends on that ordering:
        // it probes first playable payload separately and falls back to StartUT only
        // when no playable payload exists at all.
        // Default is double.NaN (not set). 0.0 is a valid KSP UT.
        public double ExplicitStartUT = double.NaN;
        public double ExplicitEndUT = double.NaN;

        // Cached recording statistics (transient, recomputed on demand): the counts and peaks of
        // RecordingStatsCalculator.ComputePeakStats, the only figures the table shows.
        // Tracks point count at cache time so continuation (which appends
        // points after commit) automatically invalidates the cache.
        internal RecordingStats? CachedStats;
        internal int CachedStatsPointCount;

        // Transient (not serialized): where RecordingStore.FindCommittedTreeOf last found this
        // recording's tree. A guess, checked on every use; only that method reads or writes it.
        [NonSerialized] internal int CommittedTreePositionHint;

        // Pre-launch resource snapshot (captured before recording starts)
        public double PreLaunchFunds;
        public double PreLaunchScience;
        public float PreLaunchReputation;

        // Rewind save (quicksave captured at recording start, stored in Parsek/Saves/)
        public string RewindSaveFileName;
        public double RewindReservedFunds;
        public double RewindReservedScience;
        public float RewindReservedRep;

        // Tracks which point's resource deltas have been applied during playback.
        // -1 means no resources applied yet (start from point 0's delta).
        public int LastAppliedResourceIndex = -1;

        // Vessel persistence fields (transient — only needed between revert and merge dialog)
        public ConfigNode VesselSnapshot;       // ProtoVessel as ConfigNode (null if destroyed)
        public ConfigNode GhostVisualSnapshot;  // Snapshot used for ghost visuals (prefer recording-start state)
        public GhostSnapshotMode GhostSnapshotMode;
        public double DistanceFromLaunch;       // Meters from launch position
        public bool VesselDestroyed;            // Vessel was destroyed before revert
        public string VesselSituation;          // "Orbiting Kerbin", "Landed on Mun", etc.
        public double MaxDistanceFromLaunch;     // Peak distance reached during recording
        public bool VesselSpawned;              // True after deferred RespawnVessel has fired
        // Transient (not serialized): negative cache for spawn-time snapshot
        // re-hydration. Set once when the _vessel.craft sidecar is confirmed
        // absent/unusable so the per-frame spawn gate stops re-probing disk.
        // A null in-memory snapshot with no sidecar cannot gain one later, so
        // caching the failure is safe; reset implicitly each session (default false).
        public bool VesselSnapshotHydrationFailed;
        // Transient (not serialized): the recording gave its end snapshot away (an optimizer
        // split moved it to the second half), so the _vessel.craft sidecar on disk is stale.
        // The next sidecar write deletes it and lazy hydration never reads it back (todo
        // CHAIN-HEAD-DUPLICATE-SPAWN-AFTER-F9). Cleared once the file is gone.
        [NonSerialized] internal bool VesselSnapshotGivenAway;

        public uint SpawnedVesselPersistentId;  // persistentId of spawned vessel (0 = not yet spawned)
        public string TerminalSpawnSupersededByRecordingId; // Later continuation owns the real terminal spawn
        public int SpawnAttempts;               // Number of failed spawn attempts (give up after 3)
        public int CollisionBlockCount;         // Consecutive collision-blocked frames (give up after MaxCollisionBlocks)
        public bool SpawnAbandoned;              // True after collision/death limit reached — prevents vessel-gone check from resetting (transient)
        public bool WalkbackExhausted;           // True after TryWalkbackForEndOfRecordingSpawn scanned entire trajectory with no clear sub-step — distinct from SpawnAbandoned for diagnostics (transient, #264)
        public bool DuplicateBlockerRecovered;   // True after a same-name blocker was recovered once — prevents recovery loops (transient, #112)
        public int SpawnDeathCount;              // Spawn-then-die cycles: vessel spawned but immediately destroyed (persisted as spawnDeathCount so the cap binds across loads)

        // Terminal-orbit spawn safety. The soft altitude-deferred hold is transient
        // and re-evaluated against the propagated orbit on the next spawn attempt;
        // the hard "cannot spawn safely" abandon (+ its reason) is persisted via
        // RecordingTreeRecordCodec so a known-dead terminal-orbit vessel is not
        // re-materialized after a scene reload (BUG-C, 2026-06-07 career playtest).
        public bool TerminalSpawnSafetyDeferred;  // True while terminal-orbit real spawn is waiting for a safe propagated UT (transient)
        /// <summary>
        /// A debris end vessel Parsek spawned has since left the world (stock's debris limit,
        /// a clean-up, a crash): debris is the player's to clear, so it is never spawned back
        /// until a rewind (todo REPLAY-ORBITING-DEBRIS-NOT-RESTORED). Persisted as
        /// <c>spawnedDebrisGone</c>; cleared with the rest of the spawn state.
        /// </summary>
        public bool SpawnedDebrisGone;
        public bool TerminalSpawnCannotSpawnSafely; // True when terminal orbit cannot be materialized safely as an on-rails vessel (persisted: durable abandon)
        public string TerminalSpawnSafetyReasonCode; // Persisted alongside TerminalSpawnCannotSpawnSafely
        public string TerminalSpawnSafetyReason;
        public double TerminalSpawnSafetyDecisionUT = double.NaN;
        public double TerminalSpawnNextAttemptUT = double.NaN;
        public double TerminalSpawnSafetyAltitude = double.NaN;
        public double TerminalSpawnSafetySafeAltitude = double.NaN;
        public double TerminalSpawnSafetyPeriapsisAltitude = double.NaN;
        public double TerminalSpawnSafetyApoapsisAltitude = double.NaN;
        public double TerminalSpawnSafetyPressure = double.NaN;
        public int SceneExitSituation = -1;     // Vessel.Situations at scene exit (-1 = still in flight/unknown)
        public bool SpawnSuppressedByRewind;     // True only for the active/source recording protected by plain Rewind-to-Launch strip cleanup (#573). Scoped to that one recording (#589): the only marker reason produced is same-recording, persisted with the scoped metadata below.
        public string SpawnSuppressedByRewindReason;
        public double SpawnSuppressedByRewindUT = double.NaN;

        public double StartUT
        {
            get
            {
                if (TryGetActualTrajectoryBounds(out double startUT, out _))
                {
                    if (!double.IsNaN(ExplicitStartUT) && ExplicitStartUT < startUT)
                        return ExplicitStartUT;
                    return startUT;
                }

                return !double.IsNaN(ExplicitStartUT) ? ExplicitStartUT : 0.0;
            }
        }

        public double EndUT
        {
            get
            {
                if (TryGetActualTrajectoryBounds(out _, out double endUT))
                {
                    if (!double.IsNaN(ExplicitEndUT) && ExplicitEndUT > endUT)
                        return ExplicitEndUT;
                    return endUT;
                }

                return !double.IsNaN(ExplicitEndUT) ? ExplicitEndUT : 0.0;
            }
        }

        internal bool TryGetGhostActivationStartUT(out double startUT)
        {
            if (PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBounds(this, out startUT, out _))
                return true;

            if (!double.IsNaN(ExplicitStartUT))
            {
                startUT = ExplicitStartUT;
                return true;
            }

            startUT = 0.0;
            return false;
        }

        /// <summary>
        /// True when the recording carries at least one trajectory anchor (a Point, an
        /// OrbitSegment, or a playable TrackSection). When false, <see cref="StartUT"/>
        /// is either <see cref="ExplicitStartUT"/> or the literal 0.0 fallback — neither
        /// of which can be distinguished from a legitimate sandbox-epoch start, so
        /// callers that need to know "is this recording actually populated?" must use
        /// this predicate instead of comparing StartUT against 0.
        /// </summary>
        internal bool HasActualTrajectoryBounds => TryGetActualTrajectoryBounds(out _, out _);

        /// <summary>
        /// Returns the UT bounds derived strictly from sampled trajectory content
        /// (Points, OrbitSegments, playable TrackSections), ignoring
        /// <see cref="ExplicitStartUT"/> / <see cref="ExplicitEndUT"/>. Use this
        /// when a caller's decision depends on the data the recording actually
        /// carries — for example,
        /// <c>RecordingTreeSplitter.SplitOriginAtRewindUT</c>'s strict-span check,
        /// where a stale <see cref="ExplicitStartUT"/> would otherwise lure the
        /// splitter into producing an empty HEAD half.
        /// </summary>
        internal bool TryGetActualTrajectoryBounds(out double startUT, out double endUT)
        {
            if (!TrajectoryBoundsMemo.Usable)
                return TryGetActualTrajectoryBoundsWalk(out startUT, out endUT);
            TrajectoryBoundsMemo memo = CurrentBounds();
            startUT = memo.ActualStartUT;
            endUT = memo.ActualEndUT;
            return memo.HasActual;
        }

        // Read on every ask through StartUT, EndUT, the ghost activation start and the predicted
        // section start: TrajectoryBoundsMemo.
        [NonSerialized] private TrajectoryBoundsMemo boundsMemo;

        private TrajectoryBoundsMemo CurrentBounds()
        {
            if (boundsMemo != null && boundsMemo.IsCurrent(Points, OrbitSegments, TrackSections))
                return boundsMemo;
            bool hasActual = TryGetActualTrajectoryBoundsWalk(out double actualStartUT, out double actualEndUT);
            bool hasPlayable = PlaybackTrajectoryBoundsResolver.TryGetGhostPlayablePayloadBoundsWalk(
                this, out double playableStartUT, out double playableEndUT);
            bool hasPredicted = PlaybackTrajectoryBoundsResolver.TryGetPredictedSectionStartUT(
                TrackSections, out double predictedStartUT);
            TrajectoryBoundsMemo memo = boundsMemo ?? new TrajectoryBoundsMemo();
            memo.Hold(Points, OrbitSegments, TrackSections);
            memo.HasActual = hasActual;
            memo.ActualStartUT = actualStartUT;
            memo.ActualEndUT = actualEndUT;
            memo.HasPlayable = hasPlayable;
            memo.PlayableStartUT = playableStartUT;
            memo.PlayableEndUT = playableEndUT;
            memo.HasPredictedSection = hasPredicted;
            memo.PredictedSectionStartUT = predictedStartUT;
            return boundsMemo = memo;
        }

        /// <inheritdoc/>
        bool IHeldPlayablePayloadBounds.TryGetHeldPlayablePayloadBounds(out bool found, out double startUT, out double endUT)
        {
            if (!TrajectoryBoundsMemo.Usable)
            {
                found = false;
                startUT = endUT = 0.0;
                return false;
            }
            TrajectoryBoundsMemo memo = CurrentBounds();
            found = memo.HasPlayable;
            startUT = memo.PlayableStartUT;
            endUT = memo.PlayableEndUT;
            return true;
        }

        /// <summary>Where the predicted section starts (NaN and false when there is none).</summary>
        internal bool TryGetPredictedSectionStartUT(out double startUT)
        {
            if (!TrajectoryBoundsMemo.Usable)
                return PlaybackTrajectoryBoundsResolver.TryGetPredictedSectionStartUT(TrackSections, out startUT);
            TrajectoryBoundsMemo memo = CurrentBounds();
            startUT = memo.PredictedSectionStartUT;
            return memo.HasPredictedSection;
        }

        /// <summary><see cref="TryGetActualTrajectoryBounds"/> worked out from the lists.</summary>
        internal bool TryGetActualTrajectoryBoundsWalk(out double startUT, out double endUT)
        {
            startUT = 0.0;
            endUT = 0.0;
            bool found = false;

            if (Points != null && Points.Count > 0)
            {
                startUT = Points[0].ut;
                endUT = Points[Points.Count - 1].ut;
                found = true;
            }

            if (OrbitSegments != null && OrbitSegments.Count > 0)
            {
                double orbitStartUT = OrbitSegments[0].startUT;
                // The segment that ends last, not [Count-1]: a rails span closed twice can sort
                // its shorter copy last (todo ORBIT-SEGMENT-DUPLICATE-RAILS-SPAN). Inline, so this
                // plain data type references no resolver.
                double orbitEndUT = OrbitSegments[OrbitSegments.Count - 1].endUT;
                for (int i = OrbitSegments.Count - 2; i >= 0; i--)
                {
                    if (OrbitSegments[i].endUT > orbitEndUT)
                        orbitEndUT = OrbitSegments[i].endUT;
                }
                if (!found || orbitStartUT < startUT)
                    startUT = orbitStartUT;
                if (!found || orbitEndUT > endUT)
                    endUT = orbitEndUT;
                found = true;
            }

            if (TryGetPlayableTrackSectionBounds(out double sectionStartUT, out double sectionEndUT))
            {
                if (!found || sectionStartUT < startUT)
                    startUT = sectionStartUT;
                if (!found || sectionEndUT > endUT)
                    endUT = sectionEndUT;
                found = true;
            }

            return found;
        }

        private bool TryGetPlayableTrackSectionBounds(out double startUT, out double endUT)
        {
            startUT = 0.0;
            endUT = 0.0;
            if (TrackSections == null || TrackSections.Count == 0)
                return false;

            int firstPlayable = -1;
            for (int i = 0; i < TrackSections.Count; i++)
            {
                if (PlaybackTrajectoryBoundsResolver.HasPlayablePayload(TrackSections[i]))
                {
                    firstPlayable = i;
                    break;
                }
            }

            if (firstPlayable < 0)
                return false;

            int lastPlayable = -1;
            for (int i = TrackSections.Count - 1; i >= firstPlayable; i--)
            {
                if (PlaybackTrajectoryBoundsResolver.HasPlayablePayload(TrackSections[i]))
                {
                    lastPlayable = i;
                    break;
                }
            }

            if (lastPlayable < 0)
                return false;

            startUT = TrackSections[firstPlayable].startUT;
            endUT = TrackSections[lastPlayable].endUT;
            return true;
        }

        /// <summary>
        /// Compact, grep-friendly identity string for diagnostic logs:
        /// <c>rec[abc12345|KerbalX|tree|0]</c>. Format is
        /// <c>rec[&lt;id8&gt;|&lt;vesselName&gt;|&lt;mode&gt;|&lt;chainIdx&gt;]</c> where
        /// <c>id8</c> is the first 8 chars of the recording id (or <c>-</c>),
        /// <c>mode</c> is <c>tree</c> if the recording belongs to a tree else <c>sa</c>,
        /// and <c>chainIdx</c> is the chain index or <c>-</c> for unchained recordings.
        /// Used inline in free-text log lines that reference a single recording so
        /// the reader gets full identity context without cross-referencing other lines.
        /// </summary>
        internal string DebugName
        {
            get
            {
                string idShort;
                if (string.IsNullOrEmpty(RecordingId))
                    idShort = "-";
                else if (RecordingId.Length <= 8)
                    idShort = RecordingId;
                else
                    idShort = RecordingId.Substring(0, 8);

                string mode = IsTreeRecording ? "tree" : "sa";
                string chain = ChainIndex >= 0
                    ? ChainIndex.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : "-";
                string vessel = string.IsNullOrEmpty(VesselName) ? "-" : VesselName;
                return "rec[" + idShort + "|" + vessel + "|" + mode + "|" + chain + "]";
            }
        }

        /// <summary>True if this recording belongs to a RecordingTree.</summary>
        // In always-tree mode (post-T56), this is expected to be true for all committed recordings.
        internal bool IsTreeRecording => TreeId != null;

        /// <summary>True if this recording belongs to a chain (has ChainId and valid ChainIndex).</summary>
        internal bool IsChainRecording => !string.IsNullOrEmpty(ChainId);

        // Phase F: ManagesOwnResources removed. The standalone resource applier
        // (per-recording lump-sum replay via ApplyResourceDeltas) and the tree-level
        // applier (ApplyTreeLumpSum) are both gone — the ledger drives funds/science/
        // reputation directly, and there are no remaining callers gating on
        // standalone-vs-tree.

        /// <summary>
        /// Forwards a list of start-of-recording controllers onto this Recording,
        /// but only if it does not already carry an identity. Used by the
        /// recorder-start backstop and the flush-time defensive copy to make sure
        /// the always-tree root has <see cref="Controllers"/> populated before it
        /// can be backgrounded, so the BG go-on-rails identity-loss override has
        /// something to compare against. Returns <c>true</c> when a forward
        /// actually happened (caller can log it).
        ///
        /// <para>
        /// Controller-capture pattern: factory sites (anywhere a fresh
        /// <see cref="Recording"/> is allocated paired with a live <see cref="Vessel"/> —
        /// always-tree root, <c>BuildSplitBranchData</c> callers, fresh-post-switch
        /// root, <c>CreateBreakupChildRecording</c>, BG parent continuation,
        /// <c>RegisterChildRecordingsFromSplit</c>, <c>FlightRecorder.BuildCaptureRecording</c>)
        /// directly assign <see cref="Controllers"/> from <see cref="ControllerInfo.CaptureFromVessel"/>
        /// because the Recording is brand new and has no prior identity to preserve.
        /// Forwarding sites (anywhere an already-built Recording's identity is being
        /// propagated — <c>StartRecording</c>'s recorder-start backstop and
        /// <c>FlushRecorderToTreeRecording</c>) call this helper to respect the
        /// no-overwrite contract: once a Recording carries an identity, no later
        /// capture replaces it.
        /// </para>
        /// </summary>
        internal bool AdoptControllersIfEmpty(IReadOnlyList<ControllerInfo> source)
        {
            if (source == null || source.Count == 0)
                return false;
            if (Controllers != null && Controllers.Count > 0)
                return false;

            var copy = new List<ControllerInfo>(source.Count);
            for (int i = 0; i < source.Count; i++)
                copy.Add(source[i]);
            Controllers = copy;
            return true;
        }

        internal bool HasStartAmounts => StartResources != null || StartInventory != null || StartCrew != null;

        internal bool HasEndAmounts => EndResources != null || EndInventory != null || EndCrew != null;

        /// <summary>
        /// Reads the end resources, stored parts and crew from a snapshot taken at this
        /// recording's end (the caller decides whether it was). Returns the counts, for its log.
        /// </summary>
        internal string TakeEndAmounts(ConfigNode endSnapshot, Func<ConfigNode, Dictionary<string, int>> crewOf)
        {
            EndResources = VesselSnapshotOps.ExtractResourceManifest(endSnapshot);
            EndInventory = VesselSnapshotOps.ExtractInventoryManifest(endSnapshot, out int slots);
            EndInventorySlots = slots;
            EndCrew = crewOf(endSnapshot);
            return $"resources={EndResources?.Count ?? 0} inventory={EndInventory?.Count ?? 0} " +
                $"slots={slots} crew={EndCrew?.Count ?? 0}";
        }

        /// <summary>
        /// Drops the end biome and amounts together with the ending they belong to: the ship flies
        /// on, or a predicted landing turned into a loss.
        /// </summary>
        internal void ClearEndFacts()
        {
            EndBiome = null;
            EndResources = null;
            EndInventory = null;
            EndInventorySlots = 0;
            EndCrew = null;
        }

        /// <summary>
        /// Adopts a captured per-trait start-crew manifest only when this recording does not
        /// already carry one. Mirrors <see cref="AdoptControllersIfEmpty"/>'s no-overwrite
        /// contract: the StartRecording backstop forwards the just-captured start crew onto the
        /// always-tree-root recording (which is created before the crew snapshot exists), without
        /// clobbering a manifest a recording already captured directly. Returns true if adopted.
        /// </summary>
        internal bool AdoptStartCrewIfEmpty(Dictionary<string, int> source)
        {
            if (source == null || source.Count == 0)
                return false;
            if (StartCrew != null && StartCrew.Count > 0)
                return false;
            StartCrew = new Dictionary<string, int>(source);
            return true;
        }

        /// <summary>
        /// Adopts the captured launch Guid only when this recording does not already carry one.
        /// Mirrors <see cref="AdoptStartCrewIfEmpty"/>'s no-overwrite contract: the StartRecording
        /// backstop forwards the just-captured <see cref="RecordedVesselGuid"/> onto the
        /// always-tree-root recording (created before the vessel snapshot exists). Returns true if adopted.
        /// </summary>
        internal bool AdoptRecordedVesselGuidIfEmpty(string source)
        {
            if (string.IsNullOrEmpty(source))
                return false;
            if (!string.IsNullOrEmpty(RecordedVesselGuid))
                return false;
            RecordedVesselGuid = source;
            return true;
        }

        /// <summary>
        /// Adopts the captured start-location fields (body / biome / situation / launch site),
        /// each only when this recording does not already carry that field. Mirrors
        /// <see cref="AdoptStartCrewIfEmpty"/>'s no-overwrite contract: the StartRecording backstop
        /// forwards the just-captured location onto the always-tree-root recording. Without this the
        /// root of a multi-recording tree (launch, then dock / continue) keeps NO LaunchSiteName /
        /// StartBodyName, because the OnSave flush forwards those to whichever recording is active at
        /// save time (a mid-flight child), not the root. That left KSC-origin supply routes
        /// unresolvable ("origin unresolvable") even though the launch site WAS captured at launch.
        /// Each field is set independently so a mid-flight child (launchSite == null) still adopts
        /// its body without claiming a launch site it never had. Returns true if any field changed.
        /// </summary>
        internal bool AdoptStartLocationIfEmpty(string body, string biome, string situation, string launchSite)
        {
            bool changed = false;
            if (string.IsNullOrEmpty(StartBodyName) && !string.IsNullOrEmpty(body))
            {
                StartBodyName = body;
                changed = true;
            }
            if (string.IsNullOrEmpty(StartBiome) && !string.IsNullOrEmpty(biome))
            {
                StartBiome = biome;
                changed = true;
            }
            if (string.IsNullOrEmpty(StartSituation) && !string.IsNullOrEmpty(situation))
            {
                StartSituation = situation;
                changed = true;
            }
            if (string.IsNullOrEmpty(LaunchSiteName) && !string.IsNullOrEmpty(launchSite))
            {
                LaunchSiteName = launchSite;
                changed = true;
            }
            return changed;
        }

        /// <summary>
        /// Observer signature for <see cref="StampTerminalState"/>. Returns true when the
        /// observer actually invalidated (and re-inferred) crew end states.
        /// </summary>
        internal delegate bool TerminalStampObserver(
            Recording recording,
            TerminalState? previous,
            TerminalState? updated,
            string context,
            bool predictedChanged);

        /// <summary>
        /// The single installed terminal-stamp observer. Owned by the crew-end-state
        /// module rather than by this type: a data type 160+ files depend on must not
        /// reference the modules that consume it. Installed by
        /// <c>KerbalsModule.EnsureTerminalStampObserverInstalled</c> (and by that type's
        /// static constructor). Tests may null it to exercise the uninstalled branch.
        /// </summary>
        internal static TerminalStampObserver OnTerminalStamped;

        /// <summary>
        /// The endings a prediction can write: a crash (Destroyed), a chute touchdown
        /// (Landed / Splashed, owner ruling Q4) and a final orbit a predicted tail reached
        /// (Orbiting / SubOrbital, owner ruling Q8). <see cref="TerminalPredicted"/> is kept
        /// only with one of them.
        /// </summary>
        internal static bool IsPredictableTerminal(TerminalState? value)
        {
            return value == TerminalState.Destroyed
                || value == TerminalState.Landed
                || value == TerminalState.Splashed
                || value == TerminalState.Orbiting
                || value == TerminalState.SubOrbital;
        }

        /// <summary>
        /// THE seam every production site that DECIDES a terminal verdict for a
        /// recording goes through. Assigns <see cref="TerminalStateValue"/> and hands
        /// the (previous -> updated) transition to <see cref="OnTerminalStamped"/>, the
        /// observer the crew-end-state owner installs
        /// (<c>KerbalsModule.InvalidateCrewEndStatesForTerminalStamp</c>): it retires
        /// crew end states inferred against the OLD verdict and re-infers them against
        /// this one. See that method for the transition guard, the deliberate retraction
        /// carve-out, why re-inference is immediate, and why the invalidation is
        /// non-lossy. The indirection exists so this data type does not reference the
        /// modules that read it; installation is
        /// <c>KerbalsModule.EnsureTerminalStampObserverInstalled</c>.
        ///
        /// <para>With no observer installed the verdict is still assigned (the stamp is
        /// never silently dropped) but crew end states go un-invalidated, so the method
        /// warns once and returns false.</para>
        ///
        /// <para>Structural copy sites are deliberately NOT routed through here, because
        /// none of them can leave a populated crew-end-state surface sitting under a
        /// changed verdict. <c>RecordingTreeRecordCodec</c>'s load and
        /// <see cref="DeepClone"/> restore both surfaces together;
        /// <c>SessionMerger</c> and <c>RecordingOptimizer.SplitAtUT</c> move the verdict
        /// onto a FRESH recording whose end states are still null (the split's HEAD keeps
        /// its end states with a nulled terminal, which is exactly the retraction
        /// carve-out); and <see cref="ApplyPersistenceArtifactsFrom"/> copies the verdict
        /// plus the resolved FLAG but not the states dictionary — safe only because its
        /// callers copy from still-unresolved sources, which is why that field carries its
        /// own warning comment.</para>
        ///
        /// Returns true when crew end states were invalidated by this stamp.
        /// </summary>
        /// <para><paramref name="predicted"/> says whether a Destroyed (or chute-touchdown
        /// Landed / Splashed) verdict is Parsek's own prediction (see
        /// <see cref="TerminalPredicted"/>). Every stamp sets the flag, so a site that does not
        /// pass it (every confirmed destruction, every other terminal, a retraction) leaves it
        /// false; it is kept only with a value <see cref="IsPredictableTerminal"/> accepts. A
        /// change of the flag alone (a predicted crash later confirmed, or the reverse) is
        /// handed to the observer too, because the crew end states read it.</para>
        /// <para><paramref name="remnantSurvives"/> says whether a Destroyed verdict sealed an
        /// identity loss over a remnant KSP keeps (see <see cref="TerminalRemnantSurvives"/>);
        /// kept only with a Destroyed value, and a change of it alone is handed to the observer
        /// as well, because the per-part crew answer reads it.</para>
        /// <para><paramref name="quietEnd"/> says whether a Destroyed replay ends without the
        /// explosion (see <see cref="QuietDestroyedEnd"/>); kept only with a Destroyed value.
        /// It does not touch the crew answer, so a change of it alone is only logged.</para>
        /// <para><paramref name="recoveredCrew"/> names the kerbals stock recovered with the vessel
        /// (see <see cref="RecoveredCrewNames"/>); kept only with a Recovered value, null when
        /// not known. A change of it alone is handed to the observer, because the crew answer
        /// reads it.</para>
        internal bool StampTerminalState(TerminalState? value, string context, bool predicted = false,
            bool remnantSurvives = false, bool quietEnd = false, IEnumerable<string> recoveredCrew = null,
            bool groundScanEnd = false)
        {
            TerminalState? previous = TerminalStateValue;
            bool previousPredicted = TerminalPredicted;
            bool previousRemnant = TerminalRemnantSurvives;
            List<string> previousRecoveredCrew = RecoveredCrewNames;
            RecoveredCrewNames = value == TerminalState.Recovered && recoveredCrew != null
                ? CopyRecoveredCrew(recoveredCrew)
                : null;
            bool recoveredCrewChanged = !SameRecoveredCrew(previousRecoveredCrew, RecoveredCrewNames);
            if (recoveredCrewChanged)
            {
                ParsekLog.Verbose("Recording",
                    "terminal recovered crew " + FormatRecoveredCrew(previousRecoveredCrew) + "->"
                    + FormatRecoveredCrew(RecoveredCrewNames) + " rec=" + (RecordingId ?? "(null)")
                    + " context=" + (context ?? "null"));
            }
            TerminalStateValue = value;
            TerminalPredicted = predicted && IsPredictableTerminal(value);
            TerminalRemnantSurvives = remnantSurvives && value == TerminalState.Destroyed;
            bool previousQuietEnd = QuietDestroyedEnd;
            QuietDestroyedEnd = quietEnd && value == TerminalState.Destroyed;
            if (previousQuietEnd != QuietDestroyedEnd)
            {
                ParsekLog.Verbose("Recording",
                    "terminal quiet-end flag " + (previousQuietEnd ? "true" : "false") + "->"
                    + (QuietDestroyedEnd ? "true" : "false") + " rec=" + (RecordingId ?? "(null)")
                    + " context=" + (context ?? "null"));
            }
            bool previousGroundScanEnd = GroundScanEndOrbit;
            GroundScanEndOrbit = groundScanEnd && TerminalPredicted && value == TerminalState.Orbiting;
            if (previousGroundScanEnd != GroundScanEndOrbit)
            {
                ParsekLog.Verbose("Recording",
                    "terminal ground-scan-end flag " + (previousGroundScanEnd ? "true" : "false") + "->"
                    + (GroundScanEndOrbit ? "true" : "false") + " rec=" + (RecordingId ?? "(null)")
                    + " context=" + (context ?? "null"));
            }
            bool predictedChanged = previousPredicted != TerminalPredicted;
            bool remnantChanged = previousRemnant != TerminalRemnantSurvives;
            if (predictedChanged || remnantChanged)
            {
                ParsekLog.Verbose("Recording",
                    "terminal predicted flag " + (previousPredicted ? "true" : "false") + "->"
                    + (TerminalPredicted ? "true" : "false")
                    + (remnantChanged
                        ? " remnantSurvives " + (previousRemnant ? "true" : "false") + "->"
                            + (TerminalRemnantSurvives ? "true" : "false")
                        : "")
                    + " rec=" + (RecordingId ?? "(null)")
                    + " terminal=" + (value.HasValue ? value.Value.ToString() : "null")
                    + " context=" + (context ?? "null"));
            }
            TerminalStampObserver observer = OnTerminalStamped;
            if (observer == null)
            {
                // Rate-limited on a constant key so this costs one line per thread (one
                // line on KSP's main thread) even if a load path stamps thousands of
                // recordings uninstalled. Deliberately no self-install here: reaching for
                // the installer would restore the reference to the crew module this
                // seam exists to remove. A headless host that stamps without installing
                // gets the warning on the WRN surface the log validator reads.
                ParsekLog.WarnRateLimited(
                    "Recording",
                    "terminal-stamp-observer-missing",
                    "terminal stamp observer not installed; crew end states not invalidated context="
                        + (context ?? "null"),
                    double.MaxValue);
                return false;
            }
            return observer(this, previous, value, context,
                predictedChanged || remnantChanged || recoveredCrewChanged);
        }

        /// <summary>A copy of a recovered-crew list without empty names (never null).</summary>
        internal static List<string> CopyRecoveredCrew(IEnumerable<string> names)
        {
            var copy = new List<string>();
            if (names == null)
                return copy;
            foreach (string name in names)
                if (!string.IsNullOrEmpty(name) && !copy.Contains(name))
                    copy.Add(name);
            return copy;
        }

        private static bool SameRecoveredCrew(List<string> a, List<string> b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            if (a.Count != b.Count)
                return false;
            for (int i = 0; i < a.Count; i++)
                if (!b.Contains(a[i]))
                    return false;
            return true;
        }

        private static string FormatRecoveredCrew(List<string> names)
        {
            return names == null ? "unknown" : "[" + string.Join(",", names.ToArray()) + "]";
        }

        /// <summary>
        /// Centralized "mark this recording as destroyed at <paramref name="terminalUT"/>"
        /// hygiene helper. Sets the terminal verdict (<see cref="TerminalStateValue"/>,
        /// <see cref="VesselDestroyed"/>, <see cref="ExplicitEndUT"/>) AND clears every
        /// surface-terminal field that would otherwise leave the recording in mixed
        /// state (Destroyed terminal alongside a stale landed surface position,
        /// terrain height, or endpoint phase). Used by the BG go-on-rails identity-loss
        /// override (and available to any future destruction-detection seam that needs
        /// the same hygiene). Idempotent.
        /// <para><paramref name="vesselSurvives"/>: KSP still has the vessel (a breakup remnant
        /// that lost the recorded controllers). The ending is then stamped as one KSP did not
        /// carry out (<see cref="TerminalPredicted"/>) over a surviving remnant
        /// (<see cref="TerminalRemnantSurvives"/>), so the crew still sitting in it are not
        /// killed by it (owner ruling Q6b); only a kerbal whose part KSP destroyed dies.</para>
        /// <para><paramref name="quietEnd"/>: the vessel was removed with no explosion
        /// (<see cref="QuietDestroyedEnd"/>).</para>
        /// </summary>
        internal void MarkDestroyedAtTerminal(double terminalUT, string source, bool vesselSurvives = false,
            bool quietEnd = false)
        {
            bool wasAlreadyDestroyed = VesselDestroyed
                && TerminalStateValue == TerminalState.Destroyed
                && TerminalPredicted == vesselSurvives
                && TerminalRemnantSurvives == vesselSurvives;

            VesselDestroyed = true;
            StampTerminalState(TerminalState.Destroyed, "MarkDestroyedAtTerminal:" + (source ?? "(none)"),
                predicted: vesselSurvives, remnantSurvives: vesselSurvives, quietEnd: quietEnd);
            ExplicitEndUT = terminalUT;

            // Clear surface-terminal data — leaving these set produces contradictory
            // persisted state (Destroyed + landed SurfacePos) that downstream readers
            // do not expect.
            TerminalPosition = null;
            SurfacePos = null;
            TerrainHeightAtEnd = double.NaN;
            EndpointPhase = RecordingEndpointPhase.Unknown;
            EndpointBodyName = null;

            // Clear terminal-orbit data too. The codec at
            // `RecordingTreeRecordCodec.cs:41` gates the entire orbital persistence
            // block on `!string.IsNullOrEmpty(TerminalOrbitBody)`, so nulling the
            // body field is load-bearing; the numeric resets are belt-and-suspenders.
            TerminalOrbitBody = null;
            TerminalOrbitInclination = 0.0;
            TerminalOrbitEccentricity = 0.0;
            TerminalOrbitSemiMajorAxis = 0.0;
            TerminalOrbitLAN = 0.0;
            TerminalOrbitArgumentOfPeriapsis = 0.0;
            TerminalOrbitMeanAnomalyAtEpoch = 0.0;
            TerminalOrbitEpoch = 0.0;

            // Clear the human-readable situation strings — leaving stale values like
            // "Landed on Kerbin" alongside a Destroyed terminal would surface in the
            // recordings UI (Timeline/TimelineBuilder reads VesselSituation directly).
            // SceneExitSituation is similarly out-of-date for a vessel that never
            // reached scene exit cleanly.
            VesselSituation = null;
            SceneExitSituation = -1;

            MarkFilesDirty();

            if (!wasAlreadyDestroyed)
            {
                ParsekLog.Info("Recording",
                    $"MarkDestroyedAtTerminal: rec={RecordingId ?? "(null)"} " +
                    $"terminalUT={terminalUT.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"source={source ?? "(none)"} vesselSurvives={vesselSurvives}");
            }
        }

        /// <summary>
        /// Copies persistence/capture artifacts from a stop-time captured recording.
        /// Intentionally does NOT copy Points/OrbitSegments/VesselName, which are
        /// set by CreateRecordingFromFlightData from the current recorder buffers.
        /// </summary>
        public void ApplyPersistenceArtifactsFrom(Recording source)
        {
            if (source == null) return;

            VesselSnapshot = source.VesselSnapshot != null
                ? source.VesselSnapshot.CreateCopy()
                : null;
            GhostVisualSnapshot = source.GhostVisualSnapshot != null
                ? source.GhostVisualSnapshot.CreateCopy()
                : null;
            GhostSnapshotMode = source.GhostSnapshotMode;
            RecordingId = source.RecordingId;
            DistanceFromLaunch = source.DistanceFromLaunch;
            VesselDestroyed = source.VesselDestroyed;
            VesselSituation = source.VesselSituation;
            MaxDistanceFromLaunch = source.MaxDistanceFromLaunch;
            RecordingFormatVersion = source.RecordingFormatVersion;
            RecordingSchemaGeneration = source.RecordingSchemaGeneration;
            ParentRecordingId = source.ParentRecordingId;
            EvaCrewName = source.EvaCrewName;
            ChainId = source.ChainId;
            ChainIndex = source.ChainIndex;
            ChainBranch = source.ChainBranch;
            LoopPlayback = source.LoopPlayback;
            LoopIntervalSeconds = source.LoopIntervalSeconds;
            LoopTimeUnit = source.LoopTimeUnit;
            LoopStartUT = source.LoopStartUT;
            LoopEndUT = source.LoopEndUT;
            LoopAnchorVesselId = source.LoopAnchorVesselId;
            LoopAnchorBodyName = source.LoopAnchorBodyName;
            PreLaunchFunds = source.PreLaunchFunds;
            PreLaunchScience = source.PreLaunchScience;
            PreLaunchReputation = source.PreLaunchReputation;
            RewindSaveFileName = source.RewindSaveFileName;
            RewindReservedFunds = source.RewindReservedFunds;
            RewindReservedScience = source.RewindReservedScience;
            RewindReservedRep = source.RewindReservedRep;
            SegmentPhase = source.SegmentPhase;
            SegmentBodyName = source.SegmentBodyName;
            SplitRuleVersion = source.SplitRuleVersion;
            SplitPending = source.SplitPending;
            SplitCommitEnd = source.SplitCommitEnd;
            SegmentRole = source.SegmentRole;
            PlaybackEnabled = source.PlaybackEnabled;
            Hidden = source.Hidden;
            EndBiome = source.EndBiome;
            // Note: Start location fields intentionally NOT copied here.
            // This method copies end-state from a previous segment onto a new one at chain
            // boundaries. Start fields are captured fresh per segment in StartRecording.
            // Use CopyStartLocationFrom for explicit start-field propagation.
            TreeId = source.TreeId;
            TreeOrder = source.TreeOrder;
            VesselPersistentId = source.VesselPersistentId;
            RecordedVesselGuid = source.RecordedVesselGuid;
            TerminalStateValue = source.TerminalStateValue;
            TerminalPredicted = source.TerminalPredicted;
            TerminalRemnantSurvives = source.TerminalRemnantSurvives;
            QuietDestroyedEnd = source.QuietDestroyedEnd;
            ExplodedAtEnd = source.ExplodedAtEnd;
            GroundScanEndOrbit = source.GroundScanEndOrbit;
            StockHeldVesselUT = source.StockHeldVesselUT;
            MergedAwayUT = source.MergedAwayUT;
            RecoveredCrewNames = source.RecoveredCrewNames != null
                ? new List<string>(source.RecoveredCrewNames)
                : null;
            GroundScienceClusterNode = source.GroundScienceClusterNode?.CreateCopy();
            TerminalOrbitInclination = source.TerminalOrbitInclination;
            TerminalOrbitEccentricity = source.TerminalOrbitEccentricity;
            TerminalOrbitSemiMajorAxis = source.TerminalOrbitSemiMajorAxis;
            TerminalOrbitLAN = source.TerminalOrbitLAN;
            TerminalOrbitArgumentOfPeriapsis = source.TerminalOrbitArgumentOfPeriapsis;
            TerminalOrbitMeanAnomalyAtEpoch = source.TerminalOrbitMeanAnomalyAtEpoch;
            TerminalOrbitEpoch = source.TerminalOrbitEpoch;
            TerminalOrbitBody = source.TerminalOrbitBody;
            TerminalPosition = source.TerminalPosition;
            EndpointPhase = source.EndpointPhase;
            EndpointBodyName = source.EndpointBodyName;
            TerrainHeightAtEnd = source.TerrainHeightAtEnd;
            SurfacePos = source.SurfacePos;
            ParentBranchPointId = source.ParentBranchPointId;
            ChildBranchPointId = source.ChildBranchPointId;
            ExplicitStartUT = source.ExplicitStartUT;
            ExplicitEndUT = source.ExplicitEndUT;
            RecordingGroups = source.RecordingGroups != null
                ? new List<string>(source.RecordingGroups) : null;
            FolderMergeHold = source.FolderMergeHold;
            SettingsHold = source.SettingsHold;
            StartResources = source.StartResources;
            EndResources = source.EndResources;
            StartInventory = source.StartInventory;
            EndInventory = source.EndInventory;
            StartInventorySlots = source.StartInventorySlots;
            EndInventorySlots = source.EndInventorySlots;
            StartCrew = source.StartCrew;
            EndCrew = source.EndCrew;
            DockTargetVesselPid = source.DockTargetVesselPid;
            TransferTargetVesselPid = source.TransferTargetVesselPid;
            TransferKind = source.TransferKind;
            RouteConnectionWindows = RouteProofMetadata.CloneConnectionWindows(source.RouteConnectionWindows);
            RouteOriginProof = source.RouteOriginProof != null ? source.RouteOriginProof.DeepClone() : null;
            // M2 run-manifest + harvest-window forwarding (plan D14): rides the
            // chain-commit / persistence-artifact path like the other
            // route-proof fields. Null stays null - the codec/hasher
            // null-preservation contract.
            RouteRunManifest = source.RouteRunManifest != null ? source.RouteRunManifest.DeepClone() : null;
            RunManifestVoided = source.RunManifestVoided;
            RouteHarvestWindows = RouteProofMetadata.CloneHarvestWindows(source.RouteHarvestWindows);
            // Snapshots are immutable, so a list copy is a full copy.
            DeltaVSnapshots = source.DeltaVSnapshots != null && source.DeltaVSnapshots.Count > 0
                ? new List<DeltaVSnapshot>(source.DeltaVSnapshots)
                : null;
            ScienceDataMoves = ScienceDataMoveList.Copy(source.ScienceDataMoves);
            CrewSeatings = CrewSeatingList.Copy(source.CrewSeatings);
            CrewTakenOutAlive = CrewTakenOutList.Copy(source.CrewTakenOutAlive);
            FlightNotes = FlightNoteList.Copy(source.FlightNotes);
            // The foreign anchors name the pids the copied track sections carry.
            // Value-type entries: a new list is an independent copy (empty -> null, as the codec reads it).
            ForeignAnchors = source.ForeignAnchors != null && source.ForeignAnchors.Count > 0
                ? new List<ForeignAnchorRecord>(source.ForeignAnchors)
                : null;
            // WARNING: this copies the resolved FLAG but NOT the CrewEndStates dictionary
            // (only DeepClone carries both). Today's callers copy from sources whose end
            // states are still unresolved, so nothing is transferred; a future consumer
            // copying from a RESOLVED source would import the one-shot skip flag without
            // the states behind it and leave the target reading as crewless forever.
            // Copy the dictionary too, or leave this field alone, if that changes.
            CrewEndStatesResolved = source.CrewEndStatesResolved;
            // The respawn stamp travels with the end states it qualifies (the hydration
            // repair copies the dictionary right after this call).
            CrewDeathRespawns = source.CrewDeathRespawns;
            CrewDeathRespawnSeconds = source.CrewDeathRespawnSeconds;
            TerminalSpawnSupersededByRecordingId = source.TerminalSpawnSupersededByRecordingId;

            // Copy segment events and tracks if source has them
            if (source.SegmentEvents != null && source.SegmentEvents.Count > 0)
                SegmentEvents = new List<SegmentEvent>(source.SegmentEvents);
            if (source.TrackSections != null && source.TrackSections.Count > 0)
                TrackSections = DeepCopyTrackSections(source.TrackSections);
            if (source.Controllers != null)
                Controllers = new List<ControllerInfo>(source.Controllers);
            ToolUses = source.ToolUses != null ? new List<ToolUse>(source.ToolUses) : null;
            IsDebris = source.IsDebris;
            UndockedHalf = source.UndockedHalf;
            // Propagate the parent-anchor contract alongside IsDebris.
            // Without this, every cloned parent-anchored recording would silently
            // lose the contract — see plan §"`IsDebris` propagation surface" site #4.
            ParentAnchorRecordingId = source.ParentAnchorRecordingId;
            // Generation is transient, but copied so the cascade-depth state is
            // preserved across recording creation/commit boundaries within a tree session.
            // Loaded recordings reset to 0 since the field is [NonSerialized].
            Generation = source.Generation;
        }

        /// <summary>
        /// Split step: moves the end-of-flight fields onto <paramref name="second"/>, the later
        /// half of a cut at <paramref name="splitUT"/>: <see cref="VesselSituation"/>,
        /// <see cref="DockTargetVesselPid"/>, <see cref="TransferTargetVesselPid"/> with its
        /// <see cref="TransferKind"/>, and every route connection window not closed (undocked)
        /// before the cut. A window closed before the cut stays here.
        /// </summary>
        internal void MoveEndOfFlightFieldsTo(
            Recording second, double splitUT, out int windowsMoved, out int windowsKept)
        {
            windowsMoved = 0;
            windowsKept = 0;
            if (second == null) return;
            second.VesselSituation = VesselSituation;
            VesselSituation = null;
            second.DockTargetVesselPid = DockTargetVesselPid;
            DockTargetVesselPid = 0;
            second.TransferTargetVesselPid = TransferTargetVesselPid;
            second.TransferKind = TransferKind;
            TransferTargetVesselPid = 0;
            TransferKind = default(RouteConnectionKind);

            if (RouteConnectionWindows == null || RouteConnectionWindows.Count == 0) return;
            var kept = new List<RouteConnectionWindow>();
            var moved = new List<RouteConnectionWindow>();
            for (int i = 0; i < RouteConnectionWindows.Count; i++)
            {
                var w = RouteConnectionWindows[i];
                bool closedBeforeCut = w != null && w.IsComplete
                    && !double.IsNaN(splitUT) && w.UndockUT < splitUT;
                if (closedBeforeCut) kept.Add(w); else moved.Add(w);
            }
            windowsKept = kept.Count;
            windowsMoved = moved.Count;
            RouteConnectionWindows = kept.Count > 0 ? kept : null;
            second.RouteConnectionWindows = moved.Count > 0 ? moved : null;
        }

        /// <summary>Appends a later piece's route windows (a merge); returns how many.</summary>
        internal int AppendRouteConnectionWindowsFrom(Recording later)
        {
            int count = later?.RouteConnectionWindows?.Count ?? 0;
            if (count == 0) return 0;
            if (RouteConnectionWindows == null)
                RouteConnectionWindows = new List<RouteConnectionWindow>();
            RouteConnectionWindows.AddRange(later.RouteConnectionWindows);
            return count;
        }

        /// <summary>
        /// True when this recording's ship took cargo from the ground between two instants: a drill
        /// or converter that filled a tank, or one that never
        /// stopped (what it made is unknown).
        /// </summary>
        internal bool MinedBetween(double fromUT, double toUT)
        {
            for (int i = 0; RouteHarvestWindows != null && i < RouteHarvestWindows.Count; i++)
            {
                RouteHarvestWindow w = RouteHarvestWindows[i];
                if (w != null && w.StartUT < toUT && (w.IsOpen
                    || (w.EndUT > fromUT && w.GainedCargo)))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Split step: partitions <see cref="RouteHarvestWindows"/> between this recording
        /// (the earlier half) and <paramref name="second"/> (the later half of a cut at
        /// <paramref name="splitUT"/>) by each window's <see cref="RouteHarvestWindow.StartUT"/>:
        /// a window that opened before the cut stays here, every other window (opened at or
        /// after the cut, or with no valid start) moves. A window that straddles the cut is
        /// kept WHOLE on this half and never clipped: its start and end manifests were measured
        /// on the live vessel at its own edges, and a clipped window would claim a
        /// measurement nobody took. The route harvest analysis filters windows by StartUT
        /// too (<c>RouteHarvestAnalysis.ComputeHarvestedTotals</c>), so the half that holds a
        /// window's start is the half whose span credits it. Window objects move, they are
        /// not copied. <paramref name="straddling"/> counts the kept windows still open or
        /// closed after the cut.
        /// </summary>
        internal void MoveRouteHarvestWindowsTo(
            Recording second, double splitUT,
            out int windowsMoved, out int windowsKept, out int straddling)
        {
            windowsMoved = 0;
            windowsKept = 0;
            straddling = 0;
            if (second == null) return;
            if (RouteHarvestWindows == null || RouteHarvestWindows.Count == 0)
            {
                RouteHarvestWindows = null;
                second.RouteHarvestWindows = null;
                return;
            }

            var kept = new List<RouteHarvestWindow>();
            var moved = new List<RouteHarvestWindow>();
            for (int i = 0; i < RouteHarvestWindows.Count; i++)
            {
                RouteHarvestWindow w = RouteHarvestWindows[i];
                bool startsBeforeCut = w != null && !double.IsNaN(w.StartUT)
                    && !double.IsNaN(splitUT) && w.StartUT < splitUT;
                if (startsBeforeCut)
                {
                    kept.Add(w);
                    if (w.IsOpen || w.EndUT > splitUT)
                        straddling++;
                }
                else
                {
                    moved.Add(w);
                }
            }
            windowsKept = kept.Count;
            windowsMoved = moved.Count;
            RouteHarvestWindows = kept.Count > 0 ? kept : null;
            second.RouteHarvestWindows = moved.Count > 0 ? moved : null;
        }

        /// <summary>
        /// Whether the start shows no launch: no launch site was captured, and the start situation is known and is
        /// not Prelaunch. A launch start always carries its site (<c>FlightRecorder.ShouldCaptureLaunchSite</c>), so
        /// a launch whose save was lost or pruned is not claimed, nor is an unknown situation (a recording written
        /// before start locations were captured) or an EVA start.
        /// </summary>
        internal bool StartsWithoutLaunch =>
            string.IsNullOrEmpty(LaunchSiteName) && !string.IsNullOrEmpty(StartSituation)
            && !string.Equals(StartSituation, "Prelaunch", StringComparison.Ordinal)
            && !string.Equals(StartSituation, "EVA", StringComparison.Ordinal);

        /// <summary>
        /// Copies start location fields from a source recording.
        /// Used at commit paths where ApplyPersistenceArtifactsFrom intentionally
        /// excludes start fields (they're end-state artifacts, not start-state).
        /// </summary>
        public void CopyStartLocationFrom(Recording source)
        {
            if (source == null) return;
            StartBodyName = source.StartBodyName;
            StartBiome = source.StartBiome;
            StartSituation = source.StartSituation;
            LaunchSiteName = source.LaunchSiteName;
        }

        /// <summary>
        /// A READ-ONLY view of this recording whose <see cref="TrackSections"/> is
        /// <paramref name="trackSections"/>. Every other field, list and dictionary is
        /// shared with this recording (a member-wise copy), so the view must never be
        /// mutated, stored, or handed to a writer: it exists for a side-effect-free
        /// reader that needs sections a recorder has not flushed yet.
        /// </summary>
        internal Recording CreateReadViewWithTrackSections(List<TrackSection> trackSections)
        {
            var view = (Recording)MemberwiseClone();
            view.TrackSections = trackSections ?? new List<TrackSection>();
            view.CachedStats = null;
            view.CachedStatsPointCount = 0;
            view.boundsMemo = null;
            return view;
        }

        /// <summary>
        /// A READ-ONLY view of this recording with other branch links; as for
        /// <see cref="CreateReadViewWithTrackSections"/>, all else is shared (<c>JoinedFlight</c>).
        /// </summary>
        internal Recording CreateReadViewWithLinks(string parentBranchPointId, string childBranchPointId)
        {
            var view = (Recording)MemberwiseClone();
            view.ParentBranchPointId = parentBranchPointId;
            view.ChildBranchPointId = childBranchPointId;
            return view;
        }

        /// <summary>The recording this one is a further ship's row of (<see cref="PlaybackRows"/>); null on
        /// every recording. A row is drawn and nothing else: never spawned, saved or recorded into.</summary>
        [NonSerialized] internal Recording ShipRowOf;

        /// <summary>Set on a view that is drawn past the end of its recording, null on every recording
        /// (<see cref="PlaybackRows.ShowTails"/>).</summary>
        [NonSerialized] internal DrawnTail Tail;

        /// <summary>The recording behind a drawn row: what was flown and what became of it. A row drawn past its
        /// end is a view, and what is written on a view is lost.</summary>
        internal Recording Flown => Tail?.Of ?? this;

        double IOrbitsJoinPoints.LastFlownUT => Tail?.FromUT ?? EndUT;

        // The orbits a loop draws behind its recording (LoopTails).
        bool IOrbitsJoinPoints.IsPastItsEnd(in OrbitSegment segment)
            => Tail != null && segment.isPredicted && segment.startUT >= Tail.FromUT - 1e-6;

        ShipAside? IOrbitsJoinPoints.BeginsAside => null;

        /// <summary>
        /// The row ship <paramref name="ship"/> of this flight is drawn by: this recording's own data under
        /// the ship's ids. Its anchors keep the recorded ids, because an anchor's recorded path is the same
        /// for every ship.
        /// </summary>
        internal Recording CreateShipRow(int ship)
        {
            var row = (Recording)MemberwiseClone();
            row.ShipRowOf = this;
            row.RecordingId = ShipRowId.Of(RecordingId, ship);
            row.ChainId = ShipRowId.Of(ChainId, ship);
            row.ParentRecordingId = ShipRowId.Of(ParentRecordingId, ship);
            row.LoopPlayback = false;
            row.LoopSyncParentIdx = -1;
            row.FilesDirty = false;
            row.boundsMemo = null;
            return row;
        }

        /// <summary>Takes over what changes on a recording without the committed list changing: its tick
        /// boxes, its name and data loaded later.</summary>
        internal void TakeLiveStateFrom(Recording recorded)
        {
            TakeLiveStateOfTailFrom(recorded);
            Points = recorded.Points;
            OrbitSegments = recorded.OrbitSegments;
            TrackSections = recorded.TrackSections;
        }

        /// <summary><see cref="TakeLiveStateFrom"/> for a view with a <see cref="Tail"/>, which has a path of its own: with
        /// what became of the real ship, and the place of its parent in the list.</summary>
        internal void TakeLiveStateOfTailFrom(Recording recorded)
        {
            PlaybackEnabled = recorded.PlaybackEnabled;
            Hidden = recorded.Hidden;
            VesselName = recorded.VesselName;
            PartEvents = recorded.PartEvents;
            VesselSnapshot = recorded.VesselSnapshot;
            GhostVisualSnapshot = recorded.GhostVisualSnapshot;
            if (Tail == null)
                return;
            LoopSyncParentIdx = recorded.LoopSyncParentIdx;
            LoopPlayback = recorded.LoopPlayback;
            VesselSpawned = recorded.VesselSpawned;
            SpawnedVesselPersistentId = recorded.SpawnedVesselPersistentId;
            SpawnAbandoned = recorded.SpawnAbandoned;
            SpawnedDebrisGone = recorded.SpawnedDebrisGone;
            TerminalSpawnSupersededByRecordingId = recorded.TerminalSpawnSupersededByRecordingId;
            MergeState = recorded.MergeState;
        }

        /// <summary>Not 0 on a <see cref="CreateReadViewWithPath"/> view: names the path it holds, so that
        /// whoever keeps something made from the samples can tell two views apart.</summary>
        [NonSerialized] internal long ViewPathKey;

        /// <summary>On such a view of a launch whose ways down begin beside their recorded places, the orbits they begin on
        /// (<see cref="OrbitAcrossShortHole.LeftOnOf"/>).</summary>
        [NonSerialized] internal List<OrbitSegment> ViewLeftOn;

        /// <summary>
        /// <see cref="CreateReadViewWithTrackSections"/> with the samples and orbits of another path as well: what a
        /// launch flies that is aimed again (<see cref="IAimedLaunch"/>). <paramref name="bridges"/> is kept
        /// by the owner of the path, which outlives the view; <paramref name="leftOn"/> is <see cref="ViewLeftOn"/>.
        /// </summary>
        internal Recording CreateReadViewWithPath(
            List<TrajectoryPoint> points, List<OrbitSegment> segments, List<TrackSection> trackSections,
            UnrecordedCoastBridgeCache bridges, long pathKey, List<OrbitSegment> leftOn = null)
        {
            Recording view = CreateReadViewWithTrackSections(trackSections);
            view.Points = points;
            view.OrbitSegments = segments;
            view.CoastBridgeCache = bridges;
            view.ViewPathKey = pathKey;
            view.ViewLeftOn = leftOn;
            return view;
        }

        internal static Recording DeepClone(Recording source)
        {
            if (source == null) return null;

            var clone = new Recording();
            clone.ApplyPersistenceArtifactsFrom(source);
            clone.CopyStartLocationFrom(source);
            clone.CopyVesselNamesFrom(source);
            clone.MergeState = source.MergeState;
            clone.CreatingSessionId = source.CreatingSessionId;
            clone.SupersedeTargetId = source.SupersedeTargetId;
            clone.ProvisionalForRpId = source.ProvisionalForRpId;
            clone.SwitchSegmentSessionId = source.SwitchSegmentSessionId;
            clone.AutoAssignedStandaloneGroupName = source.AutoAssignedStandaloneGroupName;
            clone.FolderMergeHold = source.FolderMergeHold;

            clone.Points = source.Points != null
                ? new List<TrajectoryPoint>(source.Points)
                : new List<TrajectoryPoint>();
            clone.OrbitSegments = source.OrbitSegments != null
                ? new List<OrbitSegment>(source.OrbitSegments)
                : new List<OrbitSegment>();
            clone.PartEvents = source.PartEvents != null
                ? new List<PartEvent>(source.PartEvents)
                : new List<PartEvent>();
            clone.FlagEvents = source.FlagEvents != null
                ? new List<FlagEvent>(source.FlagEvents)
                : new List<FlagEvent>();
            clone.SegmentEvents = source.SegmentEvents != null
                ? new List<SegmentEvent>(source.SegmentEvents)
                : new List<SegmentEvent>();
            clone.TrackSections = source.TrackSections != null
                ? DeepCopyTrackSections(source.TrackSections)
                : new List<TrackSection>();
            clone.Controllers = source.Controllers != null
                ? new List<ControllerInfo>(source.Controllers)
                : null;
            clone.CrewEndStates = source.CrewEndStates != null
                ? new Dictionary<string, KerbalEndState>(source.CrewEndStates)
                : null;
            clone.CrewEndStatesResolved = source.CrewEndStatesResolved;
            clone.CrewDeathRespawns = source.CrewDeathRespawns;
            clone.CrewDeathRespawnSeconds = source.CrewDeathRespawnSeconds;
            clone.StartResources = source.StartResources != null
                ? new Dictionary<string, ResourceAmount>(source.StartResources)
                : null;
            clone.EndResources = source.EndResources != null
                ? new Dictionary<string, ResourceAmount>(source.EndResources)
                : null;
            clone.StartInventory = source.StartInventory != null
                ? new Dictionary<string, InventoryItem>(source.StartInventory)
                : null;
            clone.EndInventory = source.EndInventory != null
                ? new Dictionary<string, InventoryItem>(source.EndInventory)
                : null;
            clone.StartCrew = source.StartCrew != null
                ? new Dictionary<string, int>(source.StartCrew)
                : null;
            clone.EndCrew = source.EndCrew != null
                ? new Dictionary<string, int>(source.EndCrew)
                : null;
            clone.TransferTargetVesselPid = source.TransferTargetVesselPid;
            clone.TransferKind = source.TransferKind;
            clone.RouteConnectionWindows = RouteProofMetadata.CloneConnectionWindows(source.RouteConnectionWindows);
            clone.RouteOriginProof = source.RouteOriginProof != null
                ? source.RouteOriginProof.DeepClone()
                : null;
            clone.RouteRunManifest = source.RouteRunManifest != null
                ? source.RouteRunManifest.DeepClone()
                : null;
            clone.RunManifestVoided = source.RunManifestVoided;
            clone.RouteHarvestWindows = RouteProofMetadata.CloneHarvestWindows(source.RouteHarvestWindows);
            clone.FilesDirty = source.FilesDirty;
            clone.SidecarEpoch = source.SidecarEpoch;
            clone.SidecarEpochAdvancePending = source.SidecarEpochAdvancePending;
            clone.PrecHash = source.PrecHash;
            clone.VesselSnapshotHash = source.VesselSnapshotHash;
            clone.VesselSnapshotGivenAway = source.VesselSnapshotGivenAway;
            clone.GhostSnapshotHash = source.GhostSnapshotHash;
            clone.SidecarVersionsResolved = source.SidecarVersionsResolved;
            clone.SidecarLoadFailed = source.SidecarLoadFailed;
            clone.SidecarLoadFailureReason = source.SidecarLoadFailureReason;
            clone.SidecarUnreadableKept = source.SidecarUnreadableKept;
            clone.SidecarUnreadableKeptPayloadSize = source.SidecarUnreadableKeptPayloadSize;
            clone.SidecarUnreadableKeptCommittedCopy = source.SidecarUnreadableKeptCommittedCopy;
            clone.LoopSyncParentIdx = source.LoopSyncParentIdx;
            clone.CachedStats = source.CachedStats;
            clone.CachedStatsPointCount = source.CachedStatsPointCount;
            clone.LastAppliedResourceIndex = source.LastAppliedResourceIndex;
            clone.VesselSpawned = source.VesselSpawned;
            clone.SpawnedVesselPersistentId = source.SpawnedVesselPersistentId;
            clone.TerminalSpawnSupersededByRecordingId = source.TerminalSpawnSupersededByRecordingId;
            clone.SpawnAttempts = source.SpawnAttempts;
            clone.CollisionBlockCount = source.CollisionBlockCount;
            clone.SpawnAbandoned = source.SpawnAbandoned;
            clone.WalkbackExhausted = source.WalkbackExhausted;
            clone.DuplicateBlockerRecovered = source.DuplicateBlockerRecovered;
            clone.SpawnedDebrisGone = source.SpawnedDebrisGone;
            clone.SpawnDeathCount = source.SpawnDeathCount;
            clone.TerminalSpawnSafetyDeferred = source.TerminalSpawnSafetyDeferred;
            clone.TerminalSpawnCannotSpawnSafely = source.TerminalSpawnCannotSpawnSafely;
            clone.TerminalSpawnSafetyReasonCode = source.TerminalSpawnSafetyReasonCode;
            clone.TerminalSpawnSafetyReason = source.TerminalSpawnSafetyReason;
            clone.TerminalSpawnSafetyDecisionUT = source.TerminalSpawnSafetyDecisionUT;
            clone.TerminalSpawnNextAttemptUT = source.TerminalSpawnNextAttemptUT;
            clone.TerminalSpawnSafetyAltitude = source.TerminalSpawnSafetyAltitude;
            clone.TerminalSpawnSafetySafeAltitude = source.TerminalSpawnSafetySafeAltitude;
            clone.TerminalSpawnSafetyPeriapsisAltitude = source.TerminalSpawnSafetyPeriapsisAltitude;
            clone.TerminalSpawnSafetyApoapsisAltitude = source.TerminalSpawnSafetyApoapsisAltitude;
            clone.TerminalSpawnSafetyPressure = source.TerminalSpawnSafetyPressure;
            clone.SceneExitSituation = source.SceneExitSituation;
            clone.SpawnSuppressedByRewind = source.SpawnSuppressedByRewind;
            clone.SpawnSuppressedByRewindReason = source.SpawnSuppressedByRewindReason;
            clone.SpawnSuppressedByRewindUT = source.SpawnSuppressedByRewindUT;

            // Preserve the active Re-Fly anchor trajectory snapshot across
            // recording clones. Repair / splice paths that DeepClone a
            // recording (e.g. the active-tree refresh in ParsekScenario)
            // would otherwise silently drop the snapshot, breaking the
            // per-frame anchor for every other ghost in the active Re-Fly
            // tree. The lists are cloned to keep the clone independent of
            // the source. ApplyPersistenceArtifactsFrom intentionally does
            // NOT copy these (they're [NonSerialized] live-session state),
            // so the explicit copy here is the only way the snapshot
            // survives a clone.
            clone.PreReFlyAnchorSessionId = source.PreReFlyAnchorSessionId;
            clone.PreReFlyAnchorPoints = source.PreReFlyAnchorPoints != null
                ? new List<TrajectoryPoint>(source.PreReFlyAnchorPoints)
                : null;
            clone.PreReFlyAnchorOrbitSegments = source.PreReFlyAnchorOrbitSegments != null
                ? new List<OrbitSegment>(source.PreReFlyAnchorOrbitSegments)
                : null;
            clone.PreReFlyAnchorTrackSections = source.PreReFlyAnchorTrackSections != null
                ? DeepCopyTrackSections(source.PreReFlyAnchorTrackSections)
                : null;

            return clone;
        }

        internal void CapturePreReFlyAnchorTrajectory(string sessionId)
        {
            CapturePreReFlyAnchorTrajectoryFrom(this, sessionId);
        }

        /// <summary>
        /// Captures the pre-Re-Fly anchor trajectory snapshot from
        /// <paramref name="source"/>'s position-history lists onto this
        /// recording. Used by the in-place Re-Fly fork
        /// (issue #734): the new active recording stores the origin's
        /// frozen trajectory under its own session id so resolver paths keyed by
        /// <see cref="ReFlySessionMarker.ActiveReFlyRecordingId"/>
        /// see the original trajectory data without reading the origin
        /// recording directly.
        /// </summary>
        internal void CapturePreReFlyAnchorTrajectoryFrom(Recording source, string sessionId)
        {
            cachedPreReFlyAnchorRecordingSessionId = null;
            cachedPreReFlyAnchorRecording = null;
            PreReFlyAnchorSessionId = sessionId;
            PreReFlyAnchorPoints = source != null && source.Points != null
                ? new List<TrajectoryPoint>(source.Points)
                : new List<TrajectoryPoint>();
            PreReFlyAnchorOrbitSegments = source != null && source.OrbitSegments != null
                ? new List<OrbitSegment>(source.OrbitSegments)
                : new List<OrbitSegment>();
            PreReFlyAnchorTrackSections = source != null && source.TrackSections != null
                ? DeepCopyTrackSections(source.TrackSections)
                : new List<TrackSection>();
        }

        internal bool HasPreReFlyAnchorTrajectory(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId))
                return false;
            if (!string.Equals(PreReFlyAnchorSessionId, sessionId, StringComparison.Ordinal))
                return false;
            return (PreReFlyAnchorPoints != null && PreReFlyAnchorPoints.Count > 0)
                || (PreReFlyAnchorTrackSections != null && PreReFlyAnchorTrackSections.Count > 0)
                || (PreReFlyAnchorOrbitSegments != null && PreReFlyAnchorOrbitSegments.Count > 0);
        }

        /// <summary>
        /// Clears the captured pre-Re-Fly anchor trajectory snapshot so the
        /// transient bulk lists do not linger past the session that captured
        /// them. Called from <see cref="SupersedeCommit"/> after the merge
        /// commit transitions the recording to its final committed state,
        /// from the rewind-rollback path on a failed session, and from
        /// <see cref="ParsekScenario"/> revert-on-load. Safe to call when no
        /// snapshot is present (idempotent no-op).
        /// </summary>
        internal void ClearPreReFlyAnchorTrajectory()
        {
            PreReFlyAnchorSessionId = null;
            PreReFlyAnchorPoints = null;
            PreReFlyAnchorOrbitSegments = null;
            PreReFlyAnchorTrackSections = null;
            cachedPreReFlyAnchorRecordingSessionId = null;
            cachedPreReFlyAnchorRecording = null;
        }

        /// <summary>
        /// Returns a cached synthetic <see cref="Recording"/> populated with the
        /// captured snapshot's trajectory data (Points / OrbitSegments /
        /// TrackSections) plus a minimal identity (recording id, vessel
        /// name, tree / chain refs) so callers can drive the existing
        /// trajectory codecs against the snapshot without leaking the
        /// original recording's mutable post-trim live data. The synthetic
        /// recording is rebuilt when a new snapshot is captured or cleared;
        /// resolver hot paths must not deep-copy the lists every frame.
        /// <see cref="PartEvents"/>, <see cref="FlagEvents"/>,
        /// <see cref="SegmentEvents"/> are intentionally left at their
        /// default-empty initialisers — only position-history data matters
        /// for the Re-Fly recorded-coordinate resolver, and emitting events from the
        /// snapshot would re-fire structural events at every save. Returns
        /// null when no snapshot is captured for <paramref name="sessionId"/>.
        /// </summary>
        internal Recording BuildPreReFlyAnchorTrajectoryRecording(string sessionId)
        {
            if (!HasPreReFlyAnchorTrajectory(sessionId))
                return null;

            if (cachedPreReFlyAnchorRecording != null
                && string.Equals(
                    cachedPreReFlyAnchorRecordingSessionId,
                    sessionId,
                    StringComparison.Ordinal))
            {
                return cachedPreReFlyAnchorRecording;
            }

            cachedPreReFlyAnchorRecordingSessionId = sessionId;
            cachedPreReFlyAnchorRecording = new Recording
            {
                // Shares this recording's id but carries the PRE-Re-Fly section list,
                // and is serialized through the same codec seam real recordings use.
                // Flag it so the checkpoint bridge's ordinal-shift annotation
                // invalidation does not fire against the REAL recording's annotations.
                IsDetachedSyntheticSnapshot = true,
                RecordingId = RecordingId,
                RecordingFormatVersion = RecordingFormatVersion,
                RecordingSchemaGeneration = RecordingSchemaGeneration,
                Points = PreReFlyAnchorPoints != null
                    ? new List<TrajectoryPoint>(PreReFlyAnchorPoints)
                    : new List<TrajectoryPoint>(),
                OrbitSegments = PreReFlyAnchorOrbitSegments != null
                    ? new List<OrbitSegment>(PreReFlyAnchorOrbitSegments)
                    : new List<OrbitSegment>(),
                TrackSections = PreReFlyAnchorTrackSections != null
                    ? DeepCopyTrackSections(PreReFlyAnchorTrackSections)
                    : new List<TrackSection>(),
                VesselPersistentId = VesselPersistentId,
                RecordedVesselGuid = RecordedVesselGuid,
                VesselName = VesselName,
                RecordedVesselName = RecordedVesselName,
                TreeId = TreeId,
                ChainId = ChainId,
                ChainIndex = ChainIndex,
                ChainBranch = ChainBranch,
            };
            return cachedPreReFlyAnchorRecording;
        }

        /// <summary>
        /// Deep copies a list of TrackSection structs, creating new list instances for
        /// the mutable frames and checkpoints fields. Prevents shared references between
        /// original and copy (Bug #81).
        /// </summary>
        internal static List<TrackSection> DeepCopyTrackSections(List<TrackSection> source)
        {
            var result = new List<TrackSection>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                var s = source[i];
                var copy = s;
                copy.frames = s.frames != null ? new List<TrajectoryPoint>(s.frames) : null;
                copy.bodyFixedFrames = s.bodyFixedFrames != null ? new List<TrajectoryPoint>(s.bodyFixedFrames) : null;
                copy.checkpoints = s.checkpoints != null ? new List<OrbitSegment>(s.checkpoints) : null;
                result.Add(copy);
            }
            return result;
        }

        /// <summary>
        /// Stamps the parent-anchor contract on <paramref name="child"/>:
        /// sets <see cref="ParentAnchorRecordingId"/> to the supplied parent's
        /// recording id when a parent is provided. The helper is caller-decides:
        /// the caller is responsible for not stamping populations that do not
        /// want the contract (e.g. top-level launch recordings). Both genuine
        /// debris (IsDebris=true) and controlled-decoupled children (IsDebris=false)
        /// use this helper.
        /// </summary>
        internal static void ApplyParentAnchorContract(Recording child, Recording parent)
        {
            if (child == null) return;
            if (parent == null) return;
            if (string.IsNullOrEmpty(parent.RecordingId)) return;
            child.ParentAnchorRecordingId = parent.RecordingId;
        }

        /// <summary>
        /// String overload of <see cref="ApplyParentAnchorContract(Recording, Recording)"/>
        /// for the pure-static factory path (`BuildBackgroundSplitBranchData`) where the
        /// caller has the parent's recording id but no Recording object in scope.
        /// </summary>
        internal static void ApplyParentAnchorContract(Recording child, string parentRecordingId)
        {
            if (child == null) return;
            if (string.IsNullOrEmpty(parentRecordingId)) return;
            child.ParentAnchorRecordingId = parentRecordingId;
        }

        /// <summary>
        /// True when <paramref name="earlier"/> is an earlier segment of the same chain and
        /// branch as <paramref name="later"/> (same non-empty <c>ChainId</c> and
        /// <c>ChainBranch</c>, lower <c>ChainIndex</c>). Pure.
        /// </summary>
        internal static bool IsEarlierChainSegment(Recording earlier, Recording later)
        {
            return earlier != null && later != null
                && !string.IsNullOrEmpty(later.ChainId)
                && string.Equals(earlier.ChainId, later.ChainId, StringComparison.Ordinal)
                && earlier.ChainBranch == later.ChainBranch
                && earlier.ChainIndex >= 0
                && earlier.ChainIndex < later.ChainIndex;
        }

        /// <summary>
        /// Returns true if this recording is "logically loopable" — meaning it is
        /// actually viewable by the player as a flying ghost: a launch, atmospheric
        /// descent, airless-body approach, surface departure/landing, a docking
        /// segment, or a valid relative track (an orbital rendezvous / flyby
        /// approaching a base or station). Recordings that are only a pure orbital
        /// coast (a map line, with no watchable flying phase) return false. Used by
        /// the Recordings table to decide which rows get a loop toggle + period cell
        /// (see <c>RecordingsTableUI.ShouldSuppressRowLoopUi</c> and the loop
        /// aggregate / bulk-write helpers, which exclude non-loopable rows the same
        /// way they exclude debris).
        /// </summary>
        internal static bool IsLoopableRecording(Recording rec)
        {
            if (rec == null || rec.IsDebris)
                return false;

            // Launch from pad/runway
            if (!string.IsNullOrEmpty(rec.LaunchSiteName))
                return true;

            // Prelaunch start (e.g. pad without a named site)
            if (rec.StartSituation == "Prelaunch")
                return true;

            // Atmospheric entry/exit, airless-body approach, or surface departure/landing
            if (rec.SegmentPhase == "atmo" || rec.SegmentPhase == "approach" || rec.SegmentPhase == "surface")
                return true;

            // Actual docking segments record the other vessel's PID at the boundary.
            // A plain Docked terminal state is too broad: some recordings simply stay
            // docked in orbit and should not get the loop toggle.
            if (rec.DockTargetVesselPid != 0)
                return true;

            // A valid relative track toward a separately-recorded anchor — e.g. an
            // orbital rendezvous or flyby approaching a base or station that never
            // ends in a hard dock (so DockTargetVesselPid stays 0). Parent-anchored
            // children and debris also carry RELATIVE sections, but those track their
            // own parent rather than an independent base/station; they are excluded
            // here (debris returns false above, and a controlled child that actually
            // lands is already covered by its surface/approach/atmo phase).
            if (rec.ParentAnchorRecordingId == null && HasViewableRelativeTrack(rec))
                return true;

            return false;
        }

        /// <summary>
        /// Returns true if this recording carries at least one RELATIVE TrackSection
        /// with a resolvable anchor (a recorded anchor trajectory, a live anchor
        /// vessel, or a loop anchor). Such a section is a watchable approach toward
        /// the anchor (a base or station); a RELATIVE section with no anchor at all
        /// cannot be positioned and does not count. Pure/static for testability.
        /// </summary>
        internal static bool HasViewableRelativeTrack(Recording rec)
        {
            if (rec == null || rec.TrackSections == null)
                return false;

            // Recording-level loop anchor is invariant across sections, so any
            // RELATIVE section is renderable when it is set; read it once.
            bool hasLoopAnchor = rec.LoopAnchorVesselId != 0;

            for (int i = 0; i < rec.TrackSections.Count; i++)
            {
                var s = rec.TrackSections[i];
                if (s.referenceFrame != ReferenceFrame.Relative)
                    continue;
                if (hasLoopAnchor
                    || !string.IsNullOrEmpty(s.anchorRecordingId)
                    || s.anchorVesselId != 0)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Resolves KSP localization keys (e.g., "#autoLOC_501220") to human-readable text
        /// via KSP.Localization.Localizer. Returns the input unchanged if it is not a
        /// localization key or if the Localizer is unavailable (e.g., unit tests).
        /// </summary>
        internal static string ResolveLocalizedName(string name)
        {
            if (string.IsNullOrEmpty(name) || name[0] != '#')
                return name;
            try
            {
                string resolved = KSP.Localization.Localizer.Format(name);
                if (!string.IsNullOrEmpty(resolved) && resolved != name)
                {
                    ParsekLog.Info("Recording", $"Resolved localized name: '{name}' -> '{resolved}'");
                    return resolved;
                }
            }
            catch (System.Exception ex)
            {
                ParsekLog.Verbose("Recording", $"Localizer unavailable for '{name}': {ex.GetType().Name}");
            }
            return name;
        }

        #region IPlaybackTrajectory explicit implementation

        // Fields don't satisfy interface properties in C#, so we forward explicitly.
        // StartUT and EndUT are already expression-bodied properties — they satisfy the interface implicitly.
        List<TrajectoryPoint> IPlaybackTrajectory.Points => Points;
        List<OrbitSegment> IPlaybackTrajectory.OrbitSegments => OrbitSegments;
        List<TrackSection> IPlaybackTrajectory.TrackSections => TrackSections;
        int IPlaybackTrajectory.RecordingFormatVersion => RecordingFormatVersion;
        List<PartEvent> IPlaybackTrajectory.PartEvents => PartEvents;
        List<FlagEvent> IPlaybackTrajectory.FlagEvents => FlagEvents;
        ConfigNode IPlaybackTrajectory.GhostVisualSnapshot => GhostVisualSnapshot;
        ConfigNode IPlaybackTrajectory.VesselSnapshot => VesselSnapshot;
        string IPlaybackTrajectory.VesselName => VesselName;
        string IPlaybackTrajectory.RecordedVesselGuid => RecordedVesselGuid;
        string IPlaybackTrajectory.RecordingId => RecordingId;
        // Model-layer guard: parent-anchored debris rides its parent's loop
        // clock (GhostPlaybackEngine.TryUpdateLoopSyncedDebris) and never
        // dispatches its own loop. ParsekScenario.OnLoad's
        // RecordingStore.SanitizeNonLoopableLoopPlayback already clears any
        // stale LoopPlayback=true on non-loopable recordings (debris and pure
        // orbital coasts) at load, so in practice this expression collapses to
        // LoopPlayback. The masking stays for defense in depth: any future path
        // that ever sets LoopPlayback=true on a debris recording without going
        // through the table UI's BulkSetLoopPlayback (which skips non-loopable
        // rows) still surfaces as a false at the engine boundary, so
        // GhostPlaybackEngine.ShouldLoopPlayback(traj) can remain debris-naive.
        bool IPlaybackTrajectory.LoopPlayback => !IsDebris && LoopPlayback;
        double IPlaybackTrajectory.LoopIntervalSeconds => LoopIntervalSeconds;
        LoopTimeUnit IPlaybackTrajectory.LoopTimeUnit => LoopTimeUnit;
        uint IPlaybackTrajectory.LoopAnchorVesselId => LoopAnchorVesselId;
        double IPlaybackTrajectory.LoopStartUT => LoopStartUT;
        double IPlaybackTrajectory.LoopEndUT => LoopEndUT;
        TerminalState? IPlaybackTrajectory.TerminalStateValue => TerminalStateValue;
        bool IPlaybackTrajectory.QuietDestroyedEnd => QuietDestroyedEnd
            || (!ExplodedAtEnd && RemovedPieceEnding.IsRemovedSeparatorEnd(this));
        SurfacePosition? IPlaybackTrajectory.SurfacePos => SurfacePos;
        double IPlaybackTrajectory.TerrainHeightAtEnd => TerrainHeightAtEnd;
        bool IPlaybackTrajectory.PlaybackEnabled => GhostVisible;
        bool IPlaybackTrajectory.IsDebris => IsDebris;
        string IPlaybackTrajectory.ParentAnchorRecordingId => ParentAnchorRecordingId;
        string IPlaybackTrajectory.StartSituation => StartSituation;
        string IPlaybackTrajectory.TerminalOrbitBody => TerminalOrbitBody;
        double IPlaybackTrajectory.TerminalOrbitSemiMajorAxis => TerminalOrbitSemiMajorAxis;
        double IPlaybackTrajectory.TerminalOrbitEccentricity => TerminalOrbitEccentricity;
        double IPlaybackTrajectory.TerminalOrbitInclination => TerminalOrbitInclination;
        double IPlaybackTrajectory.TerminalOrbitLAN => TerminalOrbitLAN;
        double IPlaybackTrajectory.TerminalOrbitArgumentOfPeriapsis => TerminalOrbitArgumentOfPeriapsis;
        double IPlaybackTrajectory.TerminalOrbitMeanAnomalyAtEpoch => TerminalOrbitMeanAnomalyAtEpoch;
        double IPlaybackTrajectory.TerminalOrbitEpoch => TerminalOrbitEpoch;
        RecordingEndpointPhase IPlaybackTrajectory.EndpointPhase => EndpointPhase;
        string IPlaybackTrajectory.EndpointBodyName => EndpointBodyName;

        #endregion
    }
}
