# Recorder Format Step - Design Document

*Smaller recording files for every flight recorded from this step on, and compressed
Rewind-to-Launch saves and Re-Fly points, without touching a file an earlier build wrote.*

**Status:** BUILT. Steps 1 to 5 of section 11 merged together on 2026-12-09 in PR #2976, under
the 1.0.5 CHANGELOG section (R11); step 6 (DG-1) is not built by owner ruling (section 11). New
recordings are stamped recording format 2 (the column layout), and new Rewind-to-Launch saves and
Re-Fly points are written compressed. Design revision 3, every owner question answered (todo
`RECORDER-FORMAT-STEP`). Code citations are
`path:line` in the tree this document was written against (main at 1dddb9ef2, 1.0.4
unreleased); `v1.0.3` was checked where the downgrade story depends on it.
Revision 2 (2026-12-01) adds rulings R6 to R9 (questions Q1, Q2 and Q4 answered, Q3 superseded
by R8), rewrites the optimizer rule (section 4), traces and compresses the Re-Fly points
(section 8.6) and specifies the damaged-save message (sections 8.5, 8.6.7). Revision 3 (the same
day) settles Q5 as R10 (the plain-point predicate, 8.6.3), settles Q6 into R9 (the Re-Fly
message ships) and adds R11 (the step is held for 1.0.5).

**Settled (owner rulings, 2026-12-01):**

- R1. "We have to be backwards compatible and old recordings are immutable." An untouched
  recording is never converted or rewritten into the new layout, not opt-in, not one time; a
  segment the optimizer rebuilds by merging with a new-layout piece is written in the new layout
  (R8). Every recording stays readable by every later build.
- R2. An older Parsek build hides (keeps inert, never deletes) missions recorded in the new
  trajectory layout; they come back when the player updates.
- R3. New Rewind-to-Launch saves are compressed. Existing plain ones stay as they are and keep
  working (never rewritten). An older Parsek build cannot rewind to a launch saved after the
  update; that is accepted.
- R4. The 14-day hold on replaced recording copies (GC-15) stays exactly as it is: no
  shortening, no size cap. Retention is out of scope.
- R5. Recording fewer points for spinning vessels is a later, separate step (new recordings
  only, tolerance 0.25 m and 0.5 degree, proven by a lane first). This design stays lossless.
- R6 (was Q1, option A). A save made mid-flight on the new build and opened in an older Parsek
  loses the new-layout part of that unfinished flight. The CHANGELOG entry of the bump PR says
  so (section 9.1). There is no "old layout until commit" path.
- R7 (was Q2, option B). New Re-Fly points (`Parsek/RewindPoints/<rpId>.sfs`) are compressed
  too. Existing plain ones stay and keep working. The career-start snapshot stays plain.
  Accepted cost: an older Parsek cannot Re-Fly a separation saved after the update.
- R8 (replaces Q3). "Can't we regenerate (like the optimizer does) recording segments in the
  new format by using the old data? We have to keep optimizer logical compatibility so we don't
  break anything related to Mission Profile etc." The optimizer's decisions never read the
  layout: merge, split, role re-read and the fixed point are identical whatever the layouts. A
  merge writes the newer layout of its inputs; a split keeps the parent's (section 4).
- R9 (was Q4, option A, and Q6, option A). A damaged compressed Rewind-to-Launch save shows ONE
  on-screen message on that click: a one-shot `ParsekLog.ScreenMessage`, no new UI surface
  (section 8.5). A damaged compressed Re-Fly point shows the same kind of message on the Re-Fly
  click: "Cannot Re-Fly: the saved game for this separation is damaged" (section 8.6.7).
- R10 (was Q5, option B). A Re-Fly point is written plain when any of its slots names a
  recording in the old layout; otherwise it is compressed (section 8.6.3). The loud flag of
  section 8 explains why.
- R11 (2026-12-01). The whole step is held for 1.0.5. "Because of higher risk of new bugs, I
  would like to postpone merging this work on main so it goes in the next 1.0.5 release ... we
  can finish up and leave the PRs open till then." Every PR is finished, reviewed and
  lane-proven, then stays an open draft until 1.0.4 is released (section 11).

---

## 1. What the player gets (rules first)

1. **A flight recorded from this update on takes about a third of the disk space it took
   before** (measured on the owner's playtest save: 35.0% for the recording files, section
   12). Nothing about how it plays back changes: every recorded number comes back bit for bit.
2. **Everything recorded before the update stays exactly as it is on disk** (R1). The update
   never rewrites an old recording to make it smaller. Existing saves therefore do not shrink;
   only new flights are smaller. The one exception is the optimizer joining an old piece of a
   flight with a new piece: the joined recording is written in the new layout, losslessly, and
   the replaced file is kept in `_versions/` for 14 days (R4, R8). No ordinary play produces
   such a pair today (section 4.2).
3. **A save mixes old and new recordings freely.** A mission recorded before the update and one
   recorded after it load, play, Re-Fly, rewind and save side by side.
4. **The optimizer behaves exactly as before** (R8). Which recordings are joined, where they
   are cut, the role each row shows and the Mission Profile are the same whatever layout each
   recording is in.
5. **Opening a save in an older Parsek build** hides every committed mission that holds a new
   recording, with the existing load notice ("1 recorded mission was made by a different Parsek
   version. It is kept unchanged in this save but not loaded."); the mission is written back
   unchanged on every save and comes back after updating (R2). Missions recorded entirely
   before the update stay fully usable in the older build.
   **Exception, accepted (R6, section 9.1):** an unfinished flight inside a save made mid-flight
   by the new build loses its new-layout part in an older build. The CHANGELOG says so.
6. **New Rewind-to-Launch saves are about a tenth of their old size** (10.7% measured on the
   largest one, 1,350,819 -> 145,180 bytes). Older Rewind-to-Launch saves stay plain and keep
   working (R3). An older Parsek build shows the Rewind button of a launch saved after the
   update greyed out; in practice the whole mission is already hidden there (rule 5).
7. **New Re-Fly points are about a tenth of their old size** (8.7% measured over six real
   flight-harvested points, section 12). Older Re-Fly points stay plain and keep working (R7).
   An older Parsek cannot Re-Fly a separation saved after the update; in practice the mission
   is hidden there (rule 5). A point taken in a flight that began before the update stays plain,
   so an older build keeps it as it does today (R10, section 8).
8. **A damaged new file is detected, never half-read.** Each new file carries a checksum; a
   recording file that fails it is treated like any other unreadable recording file today. A
   damaged compressed Rewind-to-Launch save or Re-Fly point shows one on-screen message when the
   player clicks Rewind or Re-Fly (R9).

## 2. Scope and non-goals

In scope:

- A second trajectory sidecar layout (`.prec`, PSK0 format version 2) used for every recording
  created by the new build, and the rules that keep each recording in its own layout (section 4),
  including the one place a layout changes: an optimizer merge with a new-layout piece (R8).
- A compressed container for new Rewind-to-Launch saves (`Parsek/Saves/parsek_rw_*`) and new
  Re-Fly points (`Parsek/RewindPoints/<rpId>`), one container and one resolver family for both
  (section 8).
- The damaged-file messages for launch saves and Re-Fly points (R9, sections 8.5, 8.6.7).

Non-goals:

- **Lossless only.** No sample is dropped, rounded or re-timed. The later point-thinning step
  for spinning vessels (R5) is a separate tested step; the new layout assumes no sampling
  density (section 5.6) so that step needs no layout change.
- **Old files untouched** (R1): no converter, no background re-encode, no "compact my save"
  action. The optimizer merge of section 4.1 is the only write of old samples in the new layout.
- **Snapshot sidecars unchanged.** `_vessel.craft` / `_ghost.craft` are already Deflate + CRC32
  (PSN0, `Source/Parsek/Recording/SnapshotSidecarCodec.cs:33-45`, `:187-210`).
- **Retention unchanged** (R4): the `_versions/` hold, its quarantine and the collector rules
  are not touched.
- **The career-start snapshot** (`Parsek/Saves/parsek_career_start.sfs`) stays plain (R7).
- The `.pann` annotation cache, the readable `.txt` mirrors and the `.sfs` metadata are not
  re-encoded.

## 3. What the code does today, and where it differs from the brief

The decisions below rest on these facts; each was read from the tree, not from comments.

### 3.1 The PSK0 v1 layout

`Source/Parsek/Recording/TrajectorySidecarBinary.cs`:

- Header (`Write`, `:225-288`; `TryProbe`, `:91-158`): magic `PSK0`, int32 format version,
  int32 schema generation, int32 sidecar epoch, the recording id as a 7-bit-length-prefixed
  UTF-8 string, then one flag byte (bit 0 `FlagSectionAuthoritative`, `:33`).
- Body, uncompressed: string table; flat point list (count 0 when section-authoritative); flat
  orbit list (count 0 then too); part events (28 bytes a row), flag events (68), segment
  events (16); track sections, each a 53-byte header followed by `frames`, `bodyFixedFrames`
  and the checkpoint orbit list (`WriteTrackSections`, `:794-822`).
- A dense point row is 89 bytes: ut, lat, lon, alt (double), rotation (4 float), body (int32
  string index), velocity (3 float), funds (double), science, reputation (float), recorded
  ground clearance (double), flags (byte) (`WritePoint`, `:554-573`). The sparse row writes a
  per-point override byte and drops the four list-level defaults it does not override
  (`:855-957`, plan `:1079-1134`): 70 bytes when nothing is overridden.
- No payload checksum: `TryValidatePayload` (`:180-200`) re-parses the file; its own comment
  says a bit flip that still parses slips through.
- The `.prec` format number is the recording format number: `CurrentBinaryVersion =
  RecordingStore.CurrentRecordingFormatVersion` (`:32`), which forwards
  `RecordingSchema.CurrentRecordingFormatVersion = 1`. `SaveFormat` registers both rows
  (`Source/Parsek/Recording/SaveFormat.cs:95-97`, `:104-106`) and no upgrade step
  (`:128-131`).

Measured on the 30 recording heads of the owner's playtest save ("Parsek C1",
`logs/2026-12-01_1632_steam-playtest-2026-12-01`, 1,627,851 bytes): points are 97.0% of the
bytes; ground clearance is NaN (none captured) in 99.3% of points; 41 of 19,042 flat points
carry a nonzero flags byte.

### 3.2 Contradictions with the brief

1. **An older build does not hold a recording whose `.prec` alone is newer.** If only the
   `.prec` header moved to 2 and the metadata `recordingFormatVersion` stayed 1, v1.0.3 would
   pass the tree and recording gates, probe the `.prec` as unsupported
   (`TrajectorySidecarBinary.BuildUnsupportedReason`, `:483-493`), mark a sidecar load failure
   (`RecordingSidecarStore.LoadRecordingFilesResolved`, `:355-371` ->
   `MarkSidecarLoadFailure`, `:120-127`) and then prune the recording from its tree
   (`ParsekScenario.DropFailedSidecarHydrationRecordings`,
   `Source/Parsek/Controllers/ParsekScenario.TreeLoad.cs:196-260`; a failed root drops the
   whole tree). The next save would forget it. Only a moved metadata number reaches the
   whole-tree inert hold (section 6.4). So the step must move `recordingFormatVersion`, not
   only the `.prec` header.
2. **Today every save stamps the current number on every recording.**
   `RecordingTreeRecordCodec.SaveExistingRecordingMetadata` sets `rec.RecordingFormatVersion =
   Current` before writing it (`Source/Parsek/Recording/RecordingTreeRecordCodec.cs:124-126`),
   the load path upgrades and sets Current (`:583-592`), and the sidecar writer stamps Current
   again (`RecordingSidecarStore.WriteTrajectorySidecar`, `:2020-2033`, at `:2024`). Moving
   Current to 2 with that code would relabel every old recording as 2 on its first save.
3. **The save-time currency check would rewrite every old file.**
   `RecordingSidecarStore.AreRecordingFilesCurrentAtPaths` calls a `.prec` whose header is not
   the current format "trajectory-schema-mismatch" (`:1121-1126`), and
   `ParsekScenario.EnsureRecordingFilesCurrentForSave`
   (`Source/Parsek/Controllers/ParsekScenario.Save.cs:185-291`, rewrite at `:222-268`) then
   rewrites it from memory. With Current at 2 that is exactly the conversion R1 forbids.
   `SidecarStampsAgreeWithMetadata` (`RecordingSidecarStore.cs:551-560`) and
   `IsAcceptableSidecarVersionLag` (`:562-566`) assume the same "one current number" model.
4. **Relabelling old recordings would also break two unrelated systems.** A supply route's
   proof of source compares `RecordingFormatVersion` field by field
   (`Source/Parsek/Logistics/RouteStore.cs:2245-2246`, built from the live recording at
   `:2212`); a drift pauses the route (`RevalidateSources`, `:1986-1994`). The `.pann` cache
   records the source format version (`Source/Parsek/Rendering/PannotationsSidecarBinary.cs:22`,
   `:515`) and `SmoothingPipeline` invalidates on a mismatch (`:569-577`). So "each recording
   keeps its own number" is not only R1's requirement; it is also what keeps every pre-update
   route running and every `.pann` valid.
5. **The flat list equals the concatenated `bodyFixedFrames` in only 5 of 6 files** that have
   a Relative section. The rule that held in all 6, bit for bit, is the body-fixed primary
   rebuild: Absolute sections contribute `frames`, Relative sections `bodyFixedFrames`,
   checkpoint sections `frames`, adjacent duplicates dropped. Recording `6732413f` (Absolute and
   Relative sections mixed) fails plain concatenation. Today's writer already builds a flat list
   this way (`TrajectoryTextSidecarCodec.TryBuildBodyFixedPrimaryFlatPointsForRelativeSections`,
   `Source/Parsek/Recording/TrajectoryTextSidecarCodec.cs:759-816`) but then appends a tail read
   from `rec.Points` (`AppendSafeFlatFallbackTailOutsideFrameSections`, `:818-846`), so the new
   rule must be stated on the sections alone (section 5.5).
6. **Today's "flat equals frames" rule is not bit-exact.** It compares with
   `TrajectoryPointEquals` (`TrajectoryTextSidecarCodec.cs:1359-1375`), which uses `==` and
   ignores recorded ground clearance and flags (and reads NaN != NaN, +0 == -0). The new layout
   keeps that decision exactly as v1 makes it, so a v2 file decodes like the v1 file of the same
   recording; its own new rule compares bit patterns (section 5.5).
7. **Pieces cut from a recording already inherit its format number.** `SplitAtSection` copies
   `RecordingFormatVersion` to the second half (`Source/Parsek/Recording/RecordingOptimizer.cs:1882`),
   `SessionMerger` to its merged result (`Source/Parsek/Recording/SessionMerger.cs:125`) and
   `ApplyPersistenceArtifactsFrom` to a deep clone (`Source/Parsek/Recording/Recording.cs:1253`).
   The per-recording rule (section 4) therefore needs no new plumbing on those paths; it needs
   the three overwrites of item 2 removed.
8. **No decision reads the format number** (the basis of R8). Every read of
   `RecordingFormatVersion` in `Source/Parsek` outside persistence and the route proof is log
   text: the ghost positioner (`ParsekFlightGhostPositioner.RecordedRelative.cs:41`, `:54`;
   `.Loop.cs:338-343`; `.WorldPosition.cs:110`), `ParsekFlight.GhostPositioning.cs:717`,
   `:725`, `ParsekKSC.Playback.cs:770`, `GhostMapPresence.StateVectors.cs:922`, `:1122-1126`,
   `RecordingTree.cs:742`. The optimizer touches it once, the split copy (`:1882`);
   `CanAutoMerge`, `WouldSplitRulesCutJoin` (`RecordingOptimizer.SplitRules.cs:620`), the split
   candidate search, `CommittedListOptimizer.ReReadRowRoles` and
   `MissionProfileBuilder.BuildProfile` (`Missions/MissionProfileBuilder.cs:79`) do not read
   it. The recorders' Relative-anchor log lines print `RecordingStore.CurrentRecordingFormatVersion`,
   not the recording's own number (`FlightRecorder.RelativeAnchors.cs:695`, `:759`;
   `BackgroundRecorder.RelativeAnchors.cs:717`, `:809`); `SessionMerger` passes Current into two
   boundary helpers (`SessionMerger.cs:762`, `:945`) whose version parameter reaches only log
   text. Section 7 switches the log lines to the recording's own number.
9. **A chain holds one layout today, so the "two rows" question (old Q3) had a wrong premise.**
   A chain is made by exactly four producers: the optimizer split (chain stamped at
   `CommittedListOptimizer.cs:620-621`, halves inherit the layout at `:1882`), the Re-Fly
   splitter (`SplitAtUT`, `RecordingOptimizer.cs:2260`, same copy), the hydration-repair
   predecessor join (`ParsekScenario.HydrationRepair.cs:211-245`, which sets an existing
   recording's chain id and index from its successor), and the live-copy chain carry
   (`TreeCommitService.LiveFlownCopy.cs:436-452`, the same recording id taking its committed
   copy's chain id). `CanAutoMerge` merges only consecutive members of one chain on branch 0
   with no child branch point after the first (`RecordingOptimizer.cs:95-101`). A flight "in the
   air at the update" is an active tree in a save written before the update (updating Parsek
   means quitting KSP). Its active recording is v1 and keeps growing as v1: the recorder appends
   into the existing tree recording (`ParsekFlight.RecorderSession.cs:20-55`) and a split
   recorder's capture is appended by `AppendCapturedDataToRecording`
   (`ParsekFlight.SplitBranching.cs:259`), neither of which touches the target's number. A new
   v2 recording appears only behind a branch point (a split child, a switch continuation, an EVA)
   and is never a chain neighbour of the v1 one. So no flight in progress at the update ever
   became two rows. The only path to a v1 + v2 consecutive chain pair is the hydration-repair
   join (or a future chain producer); had the refusal of revision 1 shipped, such a pair would
   have stayed two member rows under one chain block of the Recordings table
   (`UI/RecordingsTableUI.TableRows.cs:896`, `DrawChainBlock`) where today's build shows one.
   R8 removes the refusal, so the pair merges exactly as today.

## 4. The rule that makes R1 and R8 hold: the layout follows the recording

### 4.1 The rule

- `Recording.RecordingFormatVersion` stops meaning "the build that last saved this" and means
  "the layout this recording is written in". It is set when the recording is created and
  changes in exactly one place: an optimizer merge with a newer-layout piece (below).
- A recording created by the new build gets 2: the field initializer (`Recording.cs:12`), the
  three creation sites that stamp it explicitly (`ParsekFlight.RecorderSession.cs:1300`,
  `ParsekFlightPostSwitchAutoRecord.cs:1060`, `SwitchSegmentBuilder.cs:598`), the transient
  capture recording (`FlightRecorder.StopAndFinalize.cs:28-31`) and
  `RecordingStore.CreateRecordingFromFlightData` when its caller names no number
  (`RecordingStore.cs:378`).
- A recording loaded from a save keeps the number the save gives it (1 or 2).
- Every write of a recording, for any reason, writes its own layout: v1 recordings are written
  by today's v1 writer, byte for byte as today; v2 recordings by the v2 writer.
- A recording derived from another one inherits its layout (3.2, item 7): an optimizer split, a
  Re-Fly HEAD/TIP split, a session merge, a deep clone.
- Samples appended to a live recording take that recording's layout (4.3).
- **Merge (R8):** `RecordingOptimizer.MergeInto(target, absorbed)` (`RecordingOptimizer.cs:1315`)
  leaves the target at the newer layout of its two inputs: v1 + v1 -> v1, v1 + v2 -> v2,
  v2 + v1 -> v2, v2 + v2 -> v2. One assignment after the refusals at the top of `MergeInto`
  (a refused merge returns null and changes nothing): `target.RecordingFormatVersion =
  Math.Max(target.RecordingFormatVersion, absorbed.RecordingFormatVersion)`. The pass already
  marks the target dirty (`CommittedListOptimizer.cs:184`), so the next sidecar write encodes
  the target's old samples in v2, losslessly (the contract of 5.5: every value the v1 writer
  would store, bit for bit), and the commit batch moves the replaced v1 head to `_versions/`,
  where GC-15 keeps it (R4). Verbose when the number moves:
  `MergeInto: layout lifted 1 -> 2 for '<target>' (absorbed '<absorbed>' is 2)`. This is the one
  place old data is written in the new layout.
- A split (`SplitAtSection`, `:1882`) keeps the parent's layout, unchanged.
- A number that names no layout (0 or a negative number; only a hand-built test recording
  carries one, since every creation site stamps Current) is stamped Current at the first write
  that needs a layout, the metadata save or the sidecar write
  (`TrajectorySidecarBinary.EnsureWritableLayout`, one Verbose line). Every number a save or a
  creation site gives (1 or 2) is left as it is.
- The v1 writer stamps header 1 (`TrajectorySidecarBinary.V1FormatVersion`), never Current, so a
  v1 recording written after the bump still gets a header-1 file.

Why rewriting a v1 recording for its own reasons does not break R1: the paths that rewrite a
recording today (the optimizer's split and trim, the Re-Fly splitter, the quickload-resume trim,
the merge of a session, the hydration repairs, an optimizer merge of two v1 pieces) keep doing
exactly what they do today in exactly the v1 encoding today's build uses. No recorded value is
re-encoded into another layout, and the point rows a cut keeps are byte-identical to the rows it
read. The only re-encode is the merge with a v2 piece, which R1 as reworded names; its old
samples come back bit for bit, and the file they were in is kept for 14 days (R4).

### 4.2 Every place data is combined or moved between recordings

| Site | What moves | Resulting layout |
|---|---|---|
| Optimizer merge `MergeInto` (`RecordingOptimizer.cs:1315`; pass `CommittedListOptimizer.cs:147-200`, call `:173`) | absorbed points, events, sections, orbit segments appended to the target | newer of the two (4.1) |
| Optimizer split `SplitAtSection` (`RecordingOptimizer.cs:1647`, copy `:1882`) | tail sections to a new recording | parent's |
| Re-Fly HEAD / TIP `SplitAtUT` (`:2260`, from `RecordingTreeSplitter`) | same cut | origin's (HEAD is the original object, TIP the copy) |
| Optimizer tail trim (`TrimBoringTailsForOptimization`, `CommittedListOptimizer.cs:652`, call `:81`) | in place | own |
| Session merge (`SessionMerger.cs:95-135`, `:125`) | one source recording re-sectioned | source's |
| Recorder flush (`FlushRecorderToTreeRecording`, `ParsekFlight.RecorderSession.cs:20-55`) | live samples appended to the tree recording | target's |
| Split-recorder capture (`AppendCapturedDataToRecording`, `ParsekFlight.SplitBranching.cs:259`; callers `:493`, `:1453`, `ParsekFlightSplitBrancher.cs:308`) | a transient capture (stamped Current, `FlightRecorder.StopAndFinalize.cs:28-31`) appended to the target | target's; the transient's number is dropped with it and must stay so (test, 10.2) |
| Re-Fly provisional and in-place fork (`RewindInvoker.BuildProvisionalRecording`, `RewindInvoker.MarkerWrite.cs:605-627`) | new recording; copies the origin's pre-rewind anchor tail as new data | 2 |
| Fork migration (`MergeJournalOrchestrator.MigrateActiveReFlyForkIntoCommittedTree`, `Rewind/MergeJournalOrchestrator.cs:1203`, `AddOrReplaceRecording` of the same object) | the object moves between trees | fork's own (2) |
| Live flown copy (`RecordingTree.DeepClone`, `RecordingTree.cs:60-90`, from `ParsekFlight.TreeRestore.cs:2400` and `ParsekScenario.VesselLifecycle.cs:485`) and its commit union with the chain carry (`TreeCommitService.LiveFlownCopy.cs:436-452`) | per-recording clone, later a same-id replace | each recording's own |
| `Recording.DeepClone` / `ApplyPersistenceArtifactsFrom` (`Recording.cs:1237-1253`, `:1441-1446`; hydration repairs `ParsekScenario.HydrationRepair.cs:66`, `:419`, `:808-809`, `:995-996`; INV10 `Analyzer/Rules/Inv10CodecRoundtrip.cs:61`) | full copy | source's |
| Hydration-repair chain join (`ParsekScenario.HydrationRepair.cs:211-245`) | chain id and index only, no samples | each keeps its own; a later merge of the pair follows 4.1 |
| Quickload-resume trim (`ParsekScenario.TrimForQuickloadResume`) | in place | own |
| Pre-Re-Fly anchor snapshot (`Recording.cs:1667-1680`; `PRE_REFLY_ANCHOR`, `RecordingTreeRecordCodec.cs:1115-1130`) | detached copy, stored as text in the `.sfs` | own number; the node is text, layout-neutral |

### 4.3 A v1 recording still being flown keeps growing as v1 (recommendation)

The append paths of 4.2 (recorder flush, split-recorder capture) add samples to the existing
recording object and leave its number alone, so a v1 recording loaded from a mid-flight save
keeps recording in v1 until the flight ends. **Recommended: keep that.** It needs no code (only a
test that pins it), it is R1 (the untouched part is never re-encoded), and it shrinks the R6
loss: a save made mid-flight on the new build and opened in an older one keeps that recording,
because it is v1, and loses only the recordings created after the update. The cost is that the
continuation samples of a flight saved mid-flight across the update are stored v1 (larger).
Lifting it at a flush would mean a re-encode at an arbitrary frame and would move a recording
the older build could otherwise keep into the part R6 loses.

### 4.4 What a lifted merge costs an older build: nothing beyond the absorbed piece

- Both members of a merge pair are in one tree: a chain id is minted by a split of one recording
  (or carried within one tree by the repair and the live-copy union, 3.2 item 9). `CanAutoMerge`
  does not compare `TreeId` itself; nothing in this design relies on more than the producers.
- Before the merge that tree holds the v2 piece, so v1.0.3 holds the whole tree inert (6.4).
  After the merge it holds the v2 target: the same tree, the same hold. No mission becomes
  hidden that was not hidden already.
- Every reference to the absorbed id is handled by today's pass, unchanged and layout-blind:
  ledger rows retagged to the target (`RetagLedgerActionsAfterOptimizationMerge`,
  `CommittedListOptimizer.cs:788`), the awaiting stock payout moved
  (`InFlightRecoveryRequest.MoveAwaitingStockPayout`, `:188-189`), tree state
  (`UpdateTreeStateAfterOptimizationMerge`, `:1054`), anchors repointed
  (`RepointAnchorsAfterOptimizationMerge`, `:270`), the committed-list removal through
  `RemoveCommittedAt` (the index seam), the chain re-index and the absorbed files deleted.
  Supersede rows: `CanAutoMerge` refuses a recording on the old side of any row and any pair a
  live Re-Fly session or merge journal holds (`RecordingOptimizer.cs:66-92`). The lift adds no
  id, row or reference that v1.0.3 could act on.
- On v1.0.3 the target is a recording of an inert tree, so its id counts as known (6.4 step 5)
  and the collector keeps its files; ledger rows tagged to it are treated as rows of any inert
  recording (`Ledger.cs:961`, a comment, read by lane DG-1).
- Route proof: a route source is never merged (4.5).
- `.pann`: the absorbed recording's cache is deleted with its files; the target's cache key
  carries the source format version (`PannotationsSidecarBinary.cs:22`, `:515`), so a lifted
  target's cache is invalidated once and rebuilt (`SmoothingPipeline.cs:569-577`), the cost of
  a cold miss.
- A quicksave written before the merge names the target at format 1 with the v1 head's hash;
  loading it resolves that hash to the retained v1 file (`design-load-restores-the-save.md` 4.4)
  and the stamps agree (6.3). A save written after names format 2 and the v2 hash. Both are
  consistent.

### 4.5 Supply routes are never lifted

`RunOptimizationPass` collects every route source id and holds live copies
(`CommittedListOptimizer.cs:59-70`); `ChooseMergeCandidateIndex` (`:311-330`) skips any pair
that touches one; the split and trim passes take the same set (`:81`, `:128-129`). A Re-Fly of a
flight a route names is refused at the gate up to the route's last undock (owner ruling Q17, narrowed 2026-12-27, `RewindInvoker.Gate.cs:110-120`).
So no optimizer merge moves a route source's number, `RouteStore.FirstDifferingField`
(`RouteStore.cs:2229-2257`) never sees a format drift from it, and no route pauses. No fix is
needed; a test pins it (10.2).

### 4.6 The fixed point is unchanged

- No decision reads the layout (3.2 item 8), so `RunMergeSplitToFixedPoint`
  (`CommittedListOptimizer.cs:118-131`) takes the same merges, splits and role re-reads, in the
  same order, for any assignment of layouts; only the numbers stamped on rows differ.
- The lift is monotone (`max`) and idempotent; a split copies the parent's number. The number
  never feeds back into a decision, so it cannot start a re-glue / re-cut loop.
  `WouldSplitRulesCutJoin` (`RecordingOptimizer.SplitRules.cs:620`) is not touched.
- After a reload the v2 decode returns the same lists bit for bit (5.5), so the decisions taken
  on the reloaded save equal the decisions taken in memory.
- A later split of a lifted row gives two v2 halves, including samples that were v1 before the
  merge; they are the same values, written losslessly.

### 4.7 The rule the owner may prefer instead

The coordinator chose "the newer layout only when a new-layout piece is part of the merge". The
alternative is "every segment the optimizer rebuilds goes to the current layout": any merge, any
split and any trim writes v2. What it would change:

- Old missions the optimizer touches (a v1 + v1 merge, a split or tail trim of a v1 row on a cold
  load or a commit, the Re-Fly HEAD / TIP of an old recording) would be re-encoded, so an older
  build would hide them (6.4), where under the chosen rule it hides only missions that already
  hold a v2 recording.
- More of the save shrinks over time (old rows rewritten as the player plays).
- Splits would stop copying the parent's number, so a split of a v1 row gives two v2 rows; the
  decisions and rows stay the same (4.6), only the files differ.
- R1's wording would have to say "a segment the optimizer rewrites", not "merges with a
  new-layout piece".

## 5. The new trajectory layout (PSK0 format version 2)

### 5.1 File structure, byte level

All integers little-endian (as `BinaryWriter` writes them). Strings are `BinaryWriter.Write
(string)`: 7-bit length prefix, UTF-8.

**Plain header (not compressed):**

| Offset | Size | Field | Value / rule |
|---|---|---|---|
| 0 | 4 | magic | `PSK0` (unchanged) |
| 4 | 4 | formatVersion | `2` |
| 8 | 4 | schemaGeneration | `4` (unchanged) |
| 12 | 4 | sidecarEpoch | as today |
| 16 | 1 + n | recordingId | 7-bit length + UTF-8 (33 bytes for a 32-char id) |
| +0 | 1 | headerFlags | bit 0 section-authoritative, bit 1 flat-from-body-fixed-primary, bits 2-7 must be 0 |
| +1 | 1 | codec | `1` = raw Deflate (RFC 1951, the `DeflateStream` format PSN0 uses); anything else is unsupported |
| +2 | 4 | uncompressedLength | body length, 0 < n <= 32 MiB |
| +6 | 4 | compressedLength | must equal the bytes left in the file, exactly |
| +10 | 4 | crc32 | CRC-32 (IEEE 802.3, the shared `Core/Crc32.cs` table) of the headerFlags byte followed by the uncompressed body, so a flipped flag bit fails the check |
| +14 | m | body | one Deflate stream |

The first 16 bytes plus the id are byte-for-byte the v1 header, so every build's `TryProbe`
reads them unchanged: v1.0.3 sees format 2 and reports `format-version-mismatch` without
touching the body. The header is 63 bytes for a 32-character id; a v1 header, flag byte included, is 50.

**Body (after inflate), in v1 order:**

1. String table: int32 count, strings.
2. Flat point list (point-list encoding below). Its count is 0 when header bit 0 or bit 1 is
   set (the reader rebuilds it, 5.5), as v1 writes a 0 count when section-authoritative
   (`TrajectorySidecarBinary.cs:234-237`, `:259`).
3. Flat orbit list: int32 count + 105-byte rows as in v1; count 0 when bit 0 is set (v1 rule,
   `:260`).
4. Part events (28-byte rows), flag events (68), segment events (16): v1 rows, each list
   prefixed by its int32 count.
5. Track sections: int32 count, then per section the 53-byte v1 header, the `frames` point
   list, the `bodyFixedFrames` point list, the checkpoint orbit list (int32 count + 105-byte
   rows).

The body must be consumed exactly: a reader that finishes before `uncompressedLength`, or
needs more, rejects the file (`trailing-bytes` / `truncated-body`).

Why only points change: points are 97.0% of the measured bytes. Everything else (section
headers, orbit rows, events, the string table) is the other 3.0% before compression, so a second
encoding for it could gain at most that; it rides in the same Deflate stream as is.

### 5.2 Point-list encoding

```
int32 n                       (0 -> nothing follows)
byte  constMask               bit0 body, bit1 funds, bit2 science, bit3 reputation,
                              bit4 groundClearance, bit5 flags; bits 6-7 must be 0
      constants               for each set bit, in bit order: the value once
                              (body: int32 string index; funds: 8; science: 4;
                               reputation: 4; clearance: 8; flags: 1 byte)
      columns                 in this fixed order, each n values, skipping constant ones:
                              ut(8) lat(8) lon(8) alt(8) rotX rotY rotZ rotW(4 each)
                              velX velY velZ(4 each) body(4) funds(8) science(4)
                              reputation(4) clearance(8) flags(1)
```

A column is "constant" when every one of its n values has the same bit pattern; the writer sets
the bit, the reader repeats the value. No per-point override byte exists any more: a list that
varies in a field simply carries that column. The reader rejects a negative count, a count larger
than the bytes left allow (every point stores at least the 60 bytes of the never-elided columns
ut..velZ) and a mask with bit 6 or 7 set, each as an `InvalidDataException` (the bounded-count
checks of 5.3). Code: `Source/Parsek/Recording/TrajectoryColumnCodec.cs`.

**Every value is handled as its raw bit pattern** (double as uint64, float as uint32, int32 as
uint32), so NaN payloads, signed zero, infinities and denormals survive unchanged.

**Predictor per column** (all arithmetic modulo 2^w on the bit pattern, w = column width in
bits; the inverse is exact by construction):

| Column | Predictor | Stored value |
|---|---|---|
| ut | first-order delta | e0 = x0, ek = xk - x(k-1) |
| lat, lon, alt, rotX..rotW, velX..velZ | second-order delta | e0 = x0, e1 = x1 - x0, ek = xk - 2 x(k-1) + x(k-2) |
| body, funds, science, reputation, clearance, flags | none | ek = xk |

**Byte shuffle:** a column of n values w/8 bytes wide is stored as w/8 planes of n bytes,
plane j holding byte j (little-endian) of every stored value. A flags column (1 byte) is stored
as is.

Decode inverts in reverse order: unshuffle, then for second-order columns one prefix sum
starting at k = 2 followed by one starting at k = 1; for first-order columns one prefix sum
starting at k = 1.

Measured, per column, each deflated alone over the 30 heads (bytes):

| Column | raw | delta | xor | delta2 |
|---|---|---|---|---|
| ut | 78,070 | **27,106** | 65,875 | 30,180 |
| lat | 134,492 | 115,135 | 128,904 | **103,383** |
| lon | 130,224 | 105,049 | 123,342 | **92,957** |
| alt | 132,658 | 111,240 | 128,087 | **100,189** |
| rotX | 66,861 | 57,006 | 63,572 | **50,171** |
| velX | 60,515 | 39,956 | 55,422 | **33,971** |
| funds | **6,486** | 7,755 | 7,768 | 7,898 |
| clearance | **4,599** | 5,002 | 4,976 | 5,078 |
| flags | **1,364** | 1,396 | 1,395 | 1,427 |

(rotY..rotW and velY, velZ follow rotX and velX; science 3,767 and reputation 3,598 raw are
the smallest; body raw 1,833 versus xor 1,733 is a 100-byte difference not worth a fourth
predictor.)

Rejected simpler alternatives, all measured on the same 30 heads (1,627,851 bytes, percent of
original):

| Variant | Size |
|---|---|
| v1 file, deflated as is | 68.1% |
| columnar, no predictor, shuffled | 48.6% |
| first-order delta everywhere, no shuffle | 46.8% |
| first-order delta everywhere, shuffled | 38.7% |
| xor-with-previous everywhere, shuffled | 45.7% |
| chosen predictors, no shuffle | 39.9% |
| **chosen predictors, shuffled (this design)** | **35.0%** |
| this design without constant elision | 36.1% |
| this design without the body-fixed rule | 35.4% |
| this design without either | 37.6% |
| this design, columnar but stored without Deflate | 86.4% |

"Deflate the v1 file" is the simplest change and costs 33.1 points against the chosen design
(about 539,000 more bytes for these 30 files).

### 5.3 Compression block boundary and integrity

**One Deflate stream per file, one CRC-32 over the flags byte and the whole uncompressed body.** Per-list
blocks, each with its own CRC, measured 35.8% (heads) and 45.2% (versions) against 35.0% and
42.1%: they would only let a reader skip a damaged list, and a recording with one list
missing is not playable anyway (section 9, scenario h). The 32 MiB cap is about 120 times
the largest measured file (274,604 bytes uncompressed v1 in `_versions/`) and bounds what a
crafted file of a few hundred KB can inflate to and then allocate as points; the writer refuses
a larger body with an Error and keeps the previous file, the reader rejects one
(`body-too-large`).

Integrity checks, in read order, each a distinct reason on the existing
`trajectory-payload-invalid: <reason>` / sidecar-failure path:
`header-flags-unknown`, `codec-unsupported`, `length-mismatch` (compressedLength versus bytes
left; also a header cut short before the body, and a compressed or uncompressed length that is
not positive), `body-too-large`, `inflate-failed`, `inflated-length-mismatch`, `crc-mismatch`, then
the structural parse (`truncated-body`, `trailing-bytes`, the existing bounded-count checks,
`TrajectorySidecarBinary.ReadBoundedCount`), then `header-flags-invalid` (5.5). Each is thrown as an
`InvalidDataException` whose message starts with the reason, so the save-time validation reads
`trajectory-payload-invalid: payload-data-invalid: InvalidDataException: <reason>: <detail>` and
the load path marks the sidecar failed with the same text in its Warn. Inflation never runs past
one chunk (64 KiB) beyond the declared length, so a crafted length allocates nothing up front.
Code: `Source/Parsek/Recording/TrajectorySidecarV2.cs`.

The compression level is `CompressionLevel.Optimal`, as PSN0 (`SnapshotSidecarCodec.cs:44-45`).
Under Mono 6.8, Optimal and Fastest produced the same bytes over the 30 bodies (567,185);
Unity's Mono in KSP has to be measured in game (risk R-3, open point P4).

### 5.4 Sections, checkpoints and events

Carried exactly as v1 orders them (5.1, item 5): `frames`, `bodyFixedFrames` and checkpoint
orbit segments stay per section; the section header and every event row keep their v1 bytes.
Only the point lists inside them use the column encoding. A Relative section's `frames` hold
anchor-local metre offsets in the lat / lon / alt fields; the codec is value-agnostic and the
second-order predictor applies to those offsets unchanged.

### 5.5 The two "flat list is derivable" rules

**The lossless contract, stated exactly:** a v2 file stores every value the v1 writer would
store for the same recording, bit for bit, and the v2 reader produces the same `Recording`
lists the v1 reader produces from that v1 file. The v2 writer therefore starts from the v1
writer's own choices: bit 0 = `ShouldWriteSectionAuthoritativeTrajectory(rec)`
(`TrajectoryTextSidecarCodec.cs:397-401`), the flat list `L` = `null` when bit 0 is set, else
`GetFlatFallbackPointsForWrite(rec)` (`:751-757`), the orbit list `O` = `null` when bit 0 is
set, else `rec.OrbitSegments` (`TrajectorySidecarBinary.cs:234-260`). It then elides a list
only when the reader can rebuild it exactly. The same contract is what makes the lifted merge
of 4.1 lossless for the old samples it re-encodes.

Both rebuilds are frozen copies inside the v2 codec, not calls into the shared
`TrajectoryTextSidecarCodec` helpers, so a later change to playback or to the v1 helpers cannot
change what an existing v2 file decodes to (guarded by a source gate, R-5).

**Bitwise point equality** (`PointBitsEqual`): every field by bit pattern: ut, lat, lon, alt,
funds, clearance as uint64; rotation, velocity, science, reputation as uint32; body by ordinal
string equality; flags byte equal.

**Rule A, header bit 0 (section-authoritative, carried from v1 unchanged).** Set exactly when
v1 sets it; `L` and `O` are written with count 0. The reader rebuilds with frozen copies of
today's `RebuildPointsFromTrackSections` (`TrajectoryTextSidecarCodec.cs:417-445`) and
`RebuildOrbitSegmentsFromTrackSections`, as the v1 branch does (`TrajectorySidecarBinary.cs:344-358`).
v2 neither tightens nor loosens this rule: v1's decision compares with `TrajectoryPointEquals`,
which ignores clearance and flags (3.2, item 6), and whether that ever dropped a differing
clearance or flags value in a real file is open point P5. Changing it would make a v2 file
decode differently from the v1 file of the same recording.

**Rule B, header bit 1 (flat from body-fixed primary, new).** Rebuild `RB(sections)`: a frozen
copy of `TryBuildBodyFixedPrimaryFlatPointsForRelativeSections` (`:759-816`) without its final
tail step (`AppendSafeFlatFallbackTailOutsideFrameSections`, `:818-846`, the step that reads
`rec.Points`): walk the sections in order, an Absolute section contributes `frames`, a Relative
section `bodyFixedFrames`, an OrbitalCheckpoint section `frames`, a payload-free section nothing,
adjacent duplicates dropped with the copied dedupe, and (as the copied function ends) a result
whose ut decreases anywhere is no rebuild. The writer sets bit 1 only when bit 0 is
clear, at least one section is Relative, `RB(sections)` is non-empty, and `RB(sections)` equals
`L` element by element under `PointBitsEqual`; `L` is then written with count 0, `O` is written
as usual.

**Reader:** bit 0 -> rule A rebuild; bit 1 -> `rec.Points = RB(sections)`; both set, bit 1 with
no Relative section or an empty rebuild, a flat point list stored under either bit, or a flat
orbit list stored under bit 0 -> `header-flags-invalid` (a correct writer cannot produce it; the
CRC already passed, so this is a writer defect, rejected rather than guessed).

**Mismatch handling:** the writer never guesses. If any point differs, bit 1 stays clear and `L`
is stored. A false negative costs bytes, never data. Measured: rule B applied to 6 of the 30
heads (all 6 with a Relative section), 1,421 flat points not stored. Measured by the step 1 code
(2026-12-09): the 114 heads of the same career save to 37.7% of their v1 bytes (2,589,357 ->
975,672; rule A 73, rule B 22), the 688 committed fixture `.prec` files to 41.0% (14,566,453 ->
5,965,482), and every one of them reads back through v2 bit for bit as through v1.

After either rebuild the reader runs the same heal and `DropNonMonotonicTrajectoryPoints` steps
the v1 branch runs, in the v1 order (the rule B rebuild stands where v1 reads the stored list, so
the heal sees the same list), so playback cannot tell which layout a recording came from.

Today's helpers never give the writer a flat list that equals the rule B rebuild in length but
differs in one point: `GetFlatFallbackPointsForWrite` returns that same walk plus a tail, or
`rec.Points` only when the walk fails. The one-clearance-bit cell of 10.2 therefore drives the
writer's decision function (`FlatListMatchesBodyFixedPrimaryRebuild`) directly.

### 5.6 No assumption about sampling density (R5)

Nothing in the layout reads time spacing: the ut column is a delta of bit patterns, valid for
any spacing, gaps and repeats included; the second-order predictor only compresses better when
motion is smooth and never fails when it is not; constants are found per list. The later
point-thinning step produces ordinary shorter point lists that this layout stores as they
are, with no new field and no format bump.

### 5.7 Decisions taken, with the measured reason

| Decision | Chosen | Rejected and its cost |
|---|---|---|
| Where to compress | whole body, one stream | Deflate the v1 file: 68.1% vs 35.0% |
| Layout | columns + predictors + shuffle | rows (v1) deflated: see above |
| Block boundary | one per file | one per list: +0.8 points (heads), +3.1 (versions) |
| Checksum | CRC-32 of the flags byte and the body | none (v1): a flip that parses is read as data |
| When to use v2 | every new recording, any size | size threshold: two writers for new recordings and a mode to test, with no measured reason for it |
| Level | Optimal | level 1 (zlib): 37.5% vs 35.0% (heads), 44.9% vs 42.1% (versions) |

## 6. Versioning

### 6.1 What bumps

The recording format and the trajectory sidecar share one constant today (3.1) and keep
sharing it: `RecordingSchema.CurrentRecordingFormatVersion` goes 1 -> 2, so
`SaveFormat.RecordingFormat` and `SaveFormat.TrajectoryBinary` both move to Current 2. Splitting
them would give the older build a metadata number it accepts and a sidecar it cannot read,
which loses the recording (3.2, item 1). The schema generation (4), the tree format (0) and
PSN0 (0) do not move: no node shape and no snapshot changes.

### 6.2 Registration and the policy amendment

- `SaveFormat.cs` registers one step `From = 1` for `recording-format` and one for
  `trajectory-binary`, both with a null node delegate (the RECORDING node keeps its shape; the
  trajectory difference is a decode branch in the reader, as the policy already allows for
  binary layouts, `design-save-format-policy.md` section 2 rule 3, and as
  `TrajectorySidecarBinary.IsSupportedBinaryVersion` already expects, `:468-474`).
  `SaveFormatTests.Registry_EveryFormatAtBaseline_HasNoProductionSteps` then counts 1 step for
  each (Current - Baseline = 1).
- **Policy amendment (owner review):** `design-save-format-policy.md` section 2 rule 4 says an
  Upgradable item "loads and writes current on the next save". For these two rows it must read:
  "A recording at an older registered layout is read through its decode branch and keeps that
  layout: it is written back in its own layout, never upgraded, except that an optimizer merge
  with a newer-layout recording writes the merged recording in the newer layout (owner rulings
  2026-12-01: old recordings are immutable; optimizer logical compatibility)." Section 1's table
  gains a note that `recordingFormatVersion` is the recording's own layout. The amendment ships
  in the same PR as the bump.
- **Golden folder (as built):** `Source/Parsek.Tests/Fixtures/FormatGolden/v3/`, written once by
  `FormatGoldenV1GeneratorTests.WriteV3` (`PARSEK_WRITE_FORMAT_GOLDEN=v3`). Not `v2`: golden
  folders take the next free number, not a format's number (`design-save-format-policy.md`
  section 5 step 3), and `FormatGolden/v2/` with `FormatGoldenV2Tests` already holds the
  save-format-2 (folders by id) save; naming the folder after the recording format would collide
  with it. The save is the frozen v1 golden loaded and saved by the new build, plus one new
  committed tree, "Golden Layout Probe", recorded through the generators: a root whose two
  Absolute sections carry its whole flat list (rule A) and a separated probe (not debris, so the
  parent-anchored debris path does not take the frames first) whose Absolute / Relative /
  Absolute sections rebuild its flat list from the Relative section's body-fixed frames (rule B).
  The commit's session merge rebuilds the probe's flat list from its frames, so the generator
  puts the body-fixed walk back after `CommitTree` (the flat list a load leaves for such a
  recording). It is the mixed-layout save. `formats.txt` names `recording-format=2` and
  `trajectory-binary=2`; `checksums.txt` gains its lines, older lines untouched. `v1` and `v2`
  stay frozen and must keep loading. `FormatGoldenV3Tests` pin the v1 `.prec` bytes against `v1/`
  (header 1), the new files' header 2 and both flat rules, a bit-for-bit read of the new tree and a
  load-save-reload that keeps each recording's layout.

### 6.3 Classify, per combination

| Metadata `recordingFormatVersion` | `.prec` header | New build | v1.0.3 |
|---|---|---|---|
| 1 | 1 | Upgradable with a registered step: loads through the v1 branch, kept 1 | Current: loads |
| 2 | 2 | Current: loads through the v2 branch | recording gate: `format-version-mismatch` (Newer) |
| 2 | 1 | stamps disagree: `trajectory-layout-mismatch`, the existing sidecar-failure path | (metadata 2 rejects first) |
| 1 | 2 | stamps disagree: same | the `.prec` probes unsupported and the recording is pruned (3.2, item 1) |
| 3+ | any | Newer: `format-version-mismatch`, tree held inert | same |
| missing / 0 | any | PreBaseline, as today | as today |

The disagreeing pairs cannot be produced by a correct writer (a recording is only ever written
in its own layout; a lifted merge writes the number and the file together at the next save).
Today's `SidecarStampsAgreeWithMetadata` accepts "metadata Current, sidecar Upgradable"
(`RecordingSidecarStore.cs:551-560`); under the new rule it requires equality, because
accepting a v1 file under a v2 recording would silently convert it on the next write.

### 6.4 How v1.0.3 treats a new-layout recording (traced; R2)

Gate code is identical between `v1.0.3` and main for `TrajectorySidecarBinary.cs`,
`RecordingStore.cs`, `InertRecordingTrees.cs`, `SaveFormat.cs` and
`ParsekScenario.TreeLoad.cs` (`git diff v1.0.3 HEAD` empty for them; the
`RecordingSidecarStore.cs` and codec diffs are additive debris / science-move fields).

**Committed tree** containing at least one v2 recording:

1. `ParsekScenario.LoadRecordingTrees` (`TreeLoad.cs:65-188`) calls `RecordingTree.Load`. Each
   RECORDING node is classified early by the codec (`RecordingTreeRecordCodec.cs:605-641`):
   format 2 is Newer for v1.0.3, `IsRecordingSchemaCompatible` returns
   `format-version-mismatch` (`RecordingStore.cs:103-125`), the codec sets the format to -1,
   and `RecordingTree.Load` skips the node with a `Codec` Warn (`RecordingTree.cs:292-305`).
2. `InertRecordingTrees.ClassifyCommittedTreeSchemaRejection`
   (`Source/Parsek/Rewind/InertRecordingTrees.cs:151-160`) counts the rejected RECORDING nodes
   from the raw node (`CountRejectedRecordings`, `:169+`, reading `recordingFormatVersion`) and
   returns `some-recordings-format-version-mismatch` (or `recordings-...` when all were
   rejected).
3. `InertRecordingTrees.SetAside` (`:220`) keeps the tree node; `LoadRecordingTrees` logs the
   Warn `was rejected by the schema gate (reason=...); kept inert, not loaded` (`TreeLoad.cs:113-120`)
   and skips the tree. Its v1 recordings are hidden with it (a partly rejected tree is set
   aside whole).
4. The player sees the one-shot screen message from `InertRecordingTrees.BuildLoadNotice`
   (`:442-452`, queued by `ParsekScenario.cs:2222`). The mission is absent from every window.
5. Every save re-emits the node verbatim (`InertRecordingTrees.AppendTo`, called from
   `ParsekScenario.Save.cs:144`). Its recording ids, tree ids and group names count as known
   (`RecordingStore.KnownRecordingIds.cs:22`, `:86`; `RouteStore.cs:180`, `:270`;
   `GroupHierarchyStore.cs:192`), so v1.0.3's collector never deletes its `.prec`, `.craft`,
   `.pann` or `_versions/` files.
6. Back on the new build, the node loads normally: the mission returns.

So the older build keeps the mission inert and deletes nothing, as R2 expects. Not traced here:
how the older build's ledger recalculation treats rows tagged to the inert recordings
(`Ledger.cs:961` says the reconcile skips them; a comment, so a hypothesis). The downgrade lane
DG-1 (10.4) reads it.

**Consequence worth stating:** a mission recorded before the update and then Re-Flown, or
continued into a new segment, on the new build now holds a v2 recording, so the older build
hides that whole old mission too. A lifted merge (4.1) hides nothing new (4.4).

### 6.5 All writes, no threshold

Every recording the new build creates is v2, whatever its size. A size threshold would keep
two layouts alive for new recordings (two writers to test on the hottest path), and nothing
measured argues for one: the v2 header is 13 bytes longer than v1's, and every one of the 30
measured heads came out smaller in v2 (16.9% to 54.6% of its v1 size; the smallest, 23,364
bytes, became 12,313). Decided, not an open question.

## 7. Mixed-version behaviour, path by path

| Path | What it writes | Why R1 holds |
|---|---|---|
| Save-time currency check (`AreRecordingFilesCurrentAtPaths`, `RecordingSidecarStore.cs:1084-1167`) | compares the `.prec` header with `rec.RecordingFormatVersion` and the recording's generation (was: with Current, `:1121-1126`); a v1 file under a v1 recording is current; a layout mismatch is `trajectory-layout-mismatch`, a generation mismatch keeps `trajectory-schema-mismatch`. The load-side stamp agreement (`SidecarStampsAgreeWithMetadata`) likewise requires the file's layout to equal the recording's | old files are never selected for rewrite by version alone |
| Its full-payload validation (`TryValidatePayload`, `:1139`) | v1 branch as today; v2 adds inflate + CRC | read only |
| Metadata save (`SaveExistingRecordingMetadata`, codec `:121-135`) | writes the recording's own number; the `= Current` assignment at `:124` goes | the number is never relabelled |
| Load (`codec :583-592`) | keeps the stored number after a successful classification; the `= Current` at `:592` goes | same |
| Sidecar write (`WriteTrajectorySidecar`, `:2020-2033`) | dispatches on `rec.RecordingFormatVersion`; the stamp at `:2024` goes | v1 recordings get today's writer |
| Content hashes, retained versions (`design-load-restores-the-save.md` 4.4) | hash of the raw file bytes, layout-neutral; a v2 head hashes its compressed bytes | unchanged (R4) |
| Save-time verified stamps (`SidecarVerifiedStamps`, captured in `RecordingSidecarStore.AreRecordingFilesCurrentAtPathsStamped`; landed on main after this doc was first written) | a stamp keys on the file sizes and write times and records the accepted format; that format is the recording's own number, never Current, so a lifted merge target (1 -> 2) misses the stamp its v1 file earned and is deep-checked, which rewrites it | a stamp never answers "current" for a file the deep check would rewrite |
| Readable `.txt` mirror (`WriteReadableTrajectoryMirror`, `:1850-1862`) | text from memory, `version` = the recording's own number | layout-neutral; harness readers (`samplingq`, `endingsq`) read no version |
| `.pann` cache | key includes `SourceRecordingFormatVersion` = the recording's own number | old `.pann` stay valid (3.2, item 4); a lifted merge target's is rebuilt once (4.4) |
| Route proof of source (`RouteStore.cs:2245`) | unchanged | old numbers never move, and route sources are never merged (4.5), so no route pauses |
| Optimizer split (`SplitAtSection`, `RecordingOptimizer.cs:1647-1890`) | both halves keep the parent's layout (`:1882`) | a v1 recording cut stays v1, rows byte-identical |
| Optimizer merge (`MergeInto`, `:1315`) | the target takes the newer layout of the pair (4.1); `CanAutoMerge` (`:26`) is unchanged and reads no layout | v1 + v1 stays v1; only a merge with a v2 piece writes the old samples in v2, losslessly, the replaced head retained (R4, R8) |
| Append into a live recording (`FlushRecorderToTreeRecording`, `AppendCapturedDataToRecording`) | the target's own layout | a v1 recording still being flown stays v1 (4.3) |
| Re-Fly split (`RecordingTreeSplitter` -> `SplitAtUT`) | HEAD and TIP keep the origin's layout; the provisional / fork is a new recording, v2 | the origin's samples keep their v1 bytes |
| Re-Fly provisional (`RewindInvoker.BuildProvisionalRecording`, `RewindInvoker.MarkerWrite.cs:605-627`) | new recording, v2; it copies the origin's pre-rewind anchor tail as new data | the origin's file is not written |
| Quickload-resume trim (`ParsekScenario.TrimForQuickloadResume`) | trims in place, writes in the recording's own layout on the next save | in-flight recordings only; layout kept |
| Session merge (`SessionMerger.cs:119-125`) | merged result keeps the source's layout | as today |
| Hydration repairs (`ParsekScenario.HydrationRepair.cs:809`, `:996`) | `ApplyPersistenceArtifactsFrom` copies the layout | as today |
| Recorder Relative-anchor log lines (`FlightRecorder.RelativeAnchors.cs:695`, `:759`; `BackgroundRecorder.RelativeAnchors.cs:717`, `:809`) | print the recording's own number instead of Current (3.2 item 8) | log text only; lanes RL-1 and LT-2 re-pinned (10.4) |
| Analyzer INV10 (`Analyzer/Rules/Inv10CodecRoundtrip.cs:108-125`) | round-trips each recording in its own layout | extended to assert `PointBitsEqual` on both layouts |
| Fixture builder `harness/tools/build_duna_one_recorded.py` (`:475-495`, a Python PSK0 v1 walker) | must refuse a format-2 file by name | its committed inputs are v1 |
| In-game cells `RuntimeTests.cs:8432`, `:8457` (step 2: `:8809`, `:8838`) | read "format == Current" | change to "a supported layout" |

## 8. Rewind file compression

> **LOUD FLAG, older build, Re-Fly points: why R10 exists (sections 8.6.3, 8.6.4).** Without R10,
> v1.0.3 would conclude an OLD recording for good and delete the record of a compressed Re-Fly
> point taken in a flight that began before the update, when that flight is saved mid-flight on
> the new build, opened in v1.0.3 and committed there. Path: `Source/Parsek/Rewind/LoadTimeSweep.cs:301-410`
> (`SweepMissingRewindPointQuicksaves`, identical at v1.0.3): the existence check at
> `:316-319` finds no `<rpId>.sfs`, the seal at `:353-369` sets the slot tip recording to
> `Immutable`, and `RewindPointReaper.ReapOrphanedRPs` (`:384` ->
> `Rewind/RewindPointReaper.cs:77-187`) removes the point. The slot tip is the old (v1) parent
> recording of a breakup (`Controllers/ParsekFlightSplitBrancher.cs:2180-2182`). A plain point
> would stay open on v1.0.3. It is inside R6 (a mid-flight save opened in an older build) but
> adds a durable change to an old recording that survives the update back. R10 (settled) closes
> it: a Re-Fly point whose slots name an old-layout recording is written plain, so v1.0.3 keeps
> it open exactly as today (8.6.4 re-traces the case). Every other older-build path for compressed rewind files hides the point or
> leaves it inert; none deletes a committed recording, a supersede row or a file (8.4, 8.6.4).

### 8.1 Rewind-to-Launch saves today

- Written by `FlightRecorder.CaptureRewindSave` (`Source/Parsek/Recording/FlightRecorder.StartRecording.cs:35-93`):
  `GamePersistence.SaveGame` writes `saves/<save>/parsek_rw_<6hex>.sfs` at the save root
  (`:47-52`), `File.Move` puts it in `Parsek/Saves/` (`:75`), the root `.loadmeta` is deleted
  (`:79`). The recording stores the base name only (`rewindSave = parsek_rw_<6hex>`,
  codec `:945`).
- Read by `RewindLauncher.CanRewind` (`Source/Parsek/Rewind/RewindLauncher.cs:232-262`,
  `File.Exists` of `Parsek/Saves/<name>.sfs`, else reason `Rewind save file missing`),
  `TimelineWindowUI.DoesRewindSaveExistUncached` (`UI/TimelineWindowUI.cs:3053-3058`) and
  `RewindLauncher.ExecuteRewindSaveLoad` (`:562-694`: `File.Copy` to the root temp
  `<name>.sfs`, `:585`; `PreProcessRewindSave`, `:603`; `GamePersistence.LoadGame`, `:611`;
  temp deleted, `:614`; a null game logs an Error and returns false, `:616-624`; an exception
  resets the flags, deletes the temp and returns false, `:681-693`). The same method serves
  Warp to game start from the career-start snapshot (its `messageLabel`).
- Collected by `ParsekFileCollector.CollectRewindSaves` (`Source/Parsek/Recording/ParsekFileCollector.cs:1246-1266`):
  only names that start `parsek_rw_` and end `.sfs` (`IsCollectableRewindSaveName`,
  `:1237-1243`), unreferenced by any save.
- A stale root temp is swept on the first load of a session
  (`ParsekScenario.LoadExternalFiles`, `Controllers/ParsekScenario.LoadSteps.cs:224-246`:
  `parsek_rw_*.sfs` at the save root only).
- The offline analyzer's INV9 (`Analyzer/Rules/Inv9RewindPoint.cs:100-135`, `:176`, `:205-213`)
  checks existence and parses the file as a ConfigNode. It reads launch saves only, never
  Re-Fly point files.
- `PreParsekBackup` copies only `persistent.sfs`, its `.loadmeta` and `Ships` /
  `Subassemblies` (`LogIO/PreParsekBackup.cs:51-53`, `:171`), and runs only for a save without
  a Parsek footprint, so it never meets a rewind save. The test-batch baseline copies the whole
  `Parsek/` directory as bytes (`InGameTests/InGameTestRunner.cs:2077`), and
  `TestCommandMemoryProbe` only sums sizes: both layout-neutral.
- KSP's own Load menu lists the save folders and the `.sfs` files at a folder's root;
  `Parsek/Saves/` is a subdirectory. That is a fact about stock behaviour this design relies on
  and has not decompiled: open point P1 (section 13).

### 8.2 The container: gzip

New Rewind-to-Launch saves are written as `Parsek/Saves/<name>.sfs.gz`, and new Re-Fly points as
`Parsek/RewindPoints/<rpId>.sfs.gz` (8.6): a standard gzip file (RFC 1952) holding the exact
bytes KSP's `SaveGame` wrote.

- Header written: `1f 8b 08 00` + mtime 0 + XFL 0 + OS 255 (10 bytes, no optional fields);
  body: one raw Deflate stream (`DeflateStream`, Optimal); trailer: CRC-32 of the plain bytes,
  then their length mod 2^32 (8 bytes).
- The reader parses the header itself: `1f 8b 08`, then the optional FEXTRA, FNAME, FCOMMENT
  and FHCRC fields a standard gzip tool may write (skipped; FHCRC checked), refusing a reserved
  FLG bit (as built after todo EVE2-LAUNCH-SAVE-GZIP-FNAME: the first build accepted FLG 0 only,
  and a launch save a hand repair packed again with Python's gzip read as damaged). It inflates with `DeflateStream`, recomputes the CRC-32 with
  the shared table and compares the trailer's CRC and length. It does not rely on `GZipStream` checking anything, so Unity's Mono
  behaves the same as any other runtime.
- Why gzip and not a PSN0-style container: same compression, same CRC, but any tool opens it.
  A player stuck on an older build, or a developer reading a bug report, can `gunzip` the file
  to the plain `.sfs` that build reads (the base name does not change).
- Why the double extension: the old collector and the old existence checks look for names
  ending `.sfs`; `.sfs.gz` ends `.gz`, so an older build never treats it as a rewind file (8.4,
  8.6.4). An extension starting `sfs` (`.sfsz`) is avoided on purpose: Windows' three-character
  extension match lets `*.sfs` match it.

**One helper family serves both directories.** `RewindFileContainer` (new, pure over byte
arrays plus one thin file shell) works on a plain path and its `.gz` sibling and knows nothing
about which directory it is in:

- `ResolveExisting(plainPath)`: `plainPath + ".gz"` if it exists, else `plainPath` if it
  exists, else null.
- `TryWriteCompressedFromPlain(plainSource, plainDestination, out stats)`: reads the plain
  source, gzips it, `FileIOUtils.SafeWriteBytes` (`LogIO/FileIOUtils.cs:317-343`, `.tmp` then
  rename) to `plainDestination + ".gz"`; any exception before the rename returns false with the
  reason and leaves the destination untouched.
- `ExpandTo(storedPath, plainTarget)`: a plain stored file is copied as today; a `.gz` is
  inflated and verified fully in memory, then the plain bytes are written to the target.
  Throws `RewindFileDamagedException(reason)` on a container failure, so callers can tell
  damage from an I/O error.
- `ReadPlainBytes(storedPath)`: the same verify, returning the bytes (for the Re-Fly gate's
  deep parse, 8.6.3).

Damage reasons (the `RewindFileDamagedException.Reason` and the log token): `truncated` (under
18 bytes, or an optional header field running into the trailer), `bad-magic` (not `1f 8b 08`),
`unsupported-flags` (a reserved FLG bit set), `header-crc-mismatch` (FHCRC disagrees),
`inflate-error`, `crc-mismatch`, `length-mismatch` (the trailer length disagrees, or the body inflates past it;
the inflate stops there, so a forged trailer cannot make the reader allocate without bound).
As built (step 4): the family is `LogIO/RewindFileContainer.cs` (pure `Encode` / `TryDecode` /
`Decode` plus the file shell); `TryWriteCompressedFromPlain` also returns the failure reason,
and `ExpandTo` returns a `RewindFileStats` (container, stored and raw bytes) for the callers'
log lines. **Read-back before the plain copy goes:** every caller deletes the plain source once
the write returns true, so `TryWriteCompressedFromPlain` reads the written `.gz` back from disk,
decodes it with `TryDecode` (CRC and length) and compares it with the plain bytes it read; true
only when they are equal. On a decode failure or a difference it logs Warn
`Compressed copy failed its read-back (verify-failed: <decode reason|bytes-differ>); deleted:
file=<name>.gz`, deletes that `.gz` (only the file this call wrote: the name was free before the
write, so no save names it; the one delete site in the file, pinned in
`scripts/parsek-file-deletes-allowlist.txt`) and returns false with `verify-failed: <detail>`,
so the caller takes its plain fallback. The test seam `AfterCompressedWriteForTesting` damages
the written bytes before the read-back (`RewindSaveContainerTests`).

`RecordingPaths.ResolveRewindSavePath(name)` (8.3) and
`RecordingPaths.ResolveRewindPointQuicksavePath(rp.QuicksaveFilename)` (8.6.2) are one-line wrappers that build
the plain path and call `ResolveExisting`. Nothing else in the tree names the `.gz` extension.

**Versioning:** gzip carries no Parsek version; the extension names the container and the
payload is a stock KSP `.sfs`, whose shape is KSP's, not Parsek's. So no `SaveFormat` row is
added; a later change of container would use a new extension and add a row then. The policy
doc gains one sentence saying so (same PR). The rejected alternative and its cost: a
PSN0-style header with a registered `rewind-save-container` row gives a version field and loses
tool readability.

### 8.3 Rewind-to-Launch write and expand sites

- **Resolver** `RecordingPaths.ResolveRewindSavePath(name)`. `CanRewind`,
  `TimelineWindowUI.DoesRewindSaveExistUncached`, `ExecuteRewindSaveLoad` and INV9 all call it.
- **Write** (`CaptureRewindSave`, replacing the `File.Move` at `:75`):
  `TryWriteCompressedFromPlain` from the root `.sfs` to `Parsek/Saves/<name>.sfs`, then delete
  the root `.sfs` and `.loadmeta`. Info
  `Rewind save written compressed: name=<n> raw=<bytes> stored=<bytes>`. On false: Warn
  `Rewind save compression failed (<reason>); kept plain: name=<n>` and today's `File.Move` of
  the plain file, so the launch stays rewindable on every build. As built:
  `FlightRecorder.StoreRootRewindSave` (headless-testable); a failed delete of the root `.sfs`
  after the compressed write is a Warn, left to the first-load sweep. The root `.sfs` is deleted
  only after the compressed copy read back as its bytes (8.2); a copy that fails the read-back
  is deleted and the reason (`verify-failed: ...`) goes into the `kept plain` Warn.
- **Name collision:** the name is `parsek_rw_` + 6 random hex digits, so a new launch can draw
  the name of an older launch's save. Nothing overwrites it: when `<name>.sfs.gz` or
  `<name>.sfs` already exists, `StoreRootRewindSave` logs Warn
  `Rewind save name collides with an existing save, not overwritten: name=<n> existing=<file>`
  and throws, and `CaptureRewindSave` reports the capture failed (Error
  `Failed to capture rewind save: ...`, no rewind save for the new launch, the root copy left
  to the first-load sweep): the outcome the old `File.Move` gave when its destination existed.
  The check runs before both the compressed write and the plain fallback (a plain `<name>.sfs`
  beside an older `<name>.sfs.gz` would rewind into the older launch, the resolver preferring
  `.gz`). `TryWriteCompressedFromPlain` itself refuses an existing destination of either
  suffix (`ReasonDestinationExists`), so the Re-Fly point writer (8.6) cannot overwrite either.
- **Expand** (`ExecuteRewindSaveLoad`, replacing the `File.Copy` at `:585`): `ExpandTo` the
  resolved file into the same root temp path today's copy uses (`BuildRewindTempSavePath`,
  `:791-794`); everything after (`PreProcessRewindSave`, `LoadGame`, temp delete) is
  unchanged. Info `Rewind save expanded: name=<n> stored=<bytes> raw=<bytes> crc=ok`. A plain
  file takes today's copy. As built, the save folder comes from
  `RewindLauncher.ResolveRewindSavesDir` (the test save root when
  `RecordingPaths.SaveRootOverrideForTesting` is set, else the install's), so the expand, the
  R9 catch and the temp delete run headless.
- **Collector:** `IsCollectableRewindSaveName` accepts `parsek_rw_*.sfs` and
  `parsek_rw_*.sfs.gz`; the stem strips whichever suffix matched, so the reference check
  (`:1254-1256`) is unchanged. A `parsek_rw_*.sfs.gz.tmp` left by a crash is deleted as
  transient (counted in the summary's `transientDeleted`).
- **INV9** resolves the stored file the same way; a compressed one is decoded and parsed with
  `ConfigNode.Parse`, and a damaged one reports `unparsable-rewind-save ... damaged=<reason>`.
  The orphan inventory counts one per base name over both suffixes.
- **Other readers, traced at the build (main 2026-12-09):** every Rewind-to-Launch entry goes
  through `CanRewind` and `InitiateRewind` (the Recordings table, the Timeline's Warp to time and
  `WarpToTimeController`, the Mission Rewatch entry `RewatchSession`, the seam verb
  `InvokeRewindToLaunch`); the Mission Rewatch return point and the test-batch baseline copy the
  save folder byte for byte, layout-neutral.
- **Not compressed:** `CareerStartSnapshot` (`Harness/CareerStartSnapshot.cs:75-86`) keeps
  writing plain `.sfs` (R7). Re-Fly points are compressed (8.6).

### 8.4 What an older build does with a compressed Rewind-to-Launch save (traced; R3)

- **The mission is normally hidden already.** A `.sfs.gz` rewind save is only ever captured for
  a recording the new build created, which is v2, so its tree is held inert by v1.0.3 (6.4);
  no row, no Rewind button.
- **If its row were shown anyway** (any path that leaves the recording loaded):
  `CanRewind` finds no `<name>.sfs` and returns false with `Rewind save file missing`
  (`RewindLauncher.cs:240-257`); the Recordings table draws the Rewind button greyed with that
  tooltip (`UI/RecordingsTableUI.RewindColumns.cs:91-110`, `:177-190`); a Warp to time that
  needs it aborts with a screen message of that reason (`Controllers/WarpToTimeController.cs:342-350`).
  The word "missing" is inaccurate there, and v1.0.3 cannot be changed.
- **Nothing is deleted or corrupted:** v1.0.3's collector skips non-`.sfs` names
  (`ParsekFileCollector.cs:1237-1243`); its stale-temp sweep only globs the save root
  (`LoadSteps.cs:231`); nothing in it opens or writes `Parsek/Saves/*.gz`. The file waits, intact,
  for the new build.
- Verdict: not worse than "rewind unavailable for that mission". No loud flag needed here.

### 8.5 Rewind-to-Launch failure handling and the damaged-save message (R9)

- **Damaged or truncated `.sfs.gz`** (bad header, inflate error, CRC or length mismatch):
  `ExpandTo` throws `RewindFileDamagedException` before any temp file is written.
  `ExecuteRewindSaveLoad` catches it ahead of its general catch, resets the rewind flags as that
  catch does today, logs Error `Rewind save damaged: name=<n> reason=<crc-mismatch|...>`, posts
  the R9 message and returns false. The file is not deleted (the collector deletes only
  unreferenced names).
- **The R9 message, specified.** Wording: `Cannot rewind: the saved game for this launch is
  damaged`. Call site: the new `RewindFileDamagedException` catch in
  `RewindLauncher.ExecuteRewindSaveLoad` (`Rewind/RewindLauncher.cs:562-694`), as
  `ParsekLog.ScreenMessage(RewindSaveDamagedMessage, 5f)` (`LogIO/ParsekLog.cs:822-850`; it
  prefixes `[Parsek] ` like every Parsek screen message). One message per click: the method
  runs once per click and returns false, and nothing retries it. It fires for an event the
  player caused (a click that changed nothing it was asked to), never for a standing condition:
  the Rewind button itself stays as it is (enabled while the file exists), because telling
  damage apart would mean inflating every compressed rewind save while the table draws. Only a
  `.gz` file can raise it; a plain save that fails to load keeps today's log-only behaviour.
  Test: `RewindSaveContainerTests.DamagedSave_PostsOneMessage_AndKeepsTheFile` installs
  `ParsekLog.ScreenMessageSinkForTesting`, points a recording at a `.sfs.gz` with a flipped CRC
  byte, calls the load, and asserts exactly one message equal to the constant, the Error line,
  a false return, reset flags, no root temp and the `.gz` byte-identical. A Mission Rewatch
  whose rewind fails this way shows only the R9 message: `InitiateRewind(rec, out
  damagedSaveAnnounced)` tells `RewatchSession.TryStart` the message was posted, and it skips
  its own `Rewatch could not start: the launch save did not load` (kept for every other
  refused rewind; `RewatchSession.ShouldPostRewindRefusedMessage`). Since 2026-12-22 the out
  parameter is `refusalAnnounced`: a rewind stopped by a save file in use also posts its own
  message (`RewindLauncher.SaveFileInUseMessage`, or `SaveFileInUseReFlyEndedMessage` when the click had
  already ended a live Re-Fly, todo REWIND-FAILURE-LEFTOVERS). The GUI inventory
  (`docs/dev/design-gui-inventory.md`) counts the new message in the same PR (90 -> 91 when this
  was written; 99 -> 100 at the build, 2026-12-09).
- **Disk full on write:** `SafeWriteBytes` leaves the destination untouched and throws; the
  fallback keeps the plain file (8.3). Disk full on expand: the temp write throws an I/O
  exception (not the damaged one), the existing catch deletes the partial temp, the rewind does
  not start, no R9 message.
- **Crash after the compressed write, before deleting the root `.sfs`:** the root
  `parsek_rw_*.sfs` is swept on the next session's first load (`LoadSteps.cs:224-246`), as a
  crashed rewind temp is today.
- **Crash during a rewind** leaves the root temp, swept the same way.

### 8.6 Re-Fly points (R7)

#### 8.6.1 Today

- **Writer.** A split authors a point (`RewindPointAuthor.Begin`, callers
  `Controllers/ParsekFlightSplitBrancher.cs:907` and `Recording/BackgroundRecorder.SplitDetection.cs:557`;
  breakup `TryAuthorRewindPointForBreakup`, `ParsekFlightSplitBrancher.cs:916-941`, called at
  `:2264`). The record stores `quicksaveFilename = Parsek/RewindPoints/<rpId>.sfs`
  (`Rewind/RewindPointAuthor.cs:147-160`, at `:153`; persisted by `Rewind/RewindPoint.cs:90`,
  `:147`). One frame later (`RunDeferred`, `:358-363`) `ExecuteDeferredBody` (`:392+`) saves the
  game to the root temp `Parsek_TempRP_<rpId>` (`:489`, `RunSideSaveKeepingSaveStamp`), ensures
  the directory (`RecordingPaths.EnsureRewindPointsDirectory`, `Recording/RecordingPaths.cs:174-191`,
  via `:518`), moves the file with `FileIOUtils.SafeMove` (`:528-534`), deletes the root
  `.loadmeta` (`:540`) and logs `[RewindSave] Wrote rp=<id> path=Parsek/RewindPoints/<id>.sfs
  bytes=<n> ms=<n>` (`:550-552`). A failure rolls the point back (`RollbackBegin`, `:650`).
- **Path helpers.** `RecordingPaths.BuildRewindPointRelativePath` (`:160-165`),
  `RewindPointsSubdir` (`:167`).
- Every reader of the file is listed with its decision in 8.6.3.

#### 8.6.2 The record keeps the logical `.sfs` name

The record's `quicksaveFilename` stays `Parsek/RewindPoints/<rpId>.sfs` even when the file on
disk is `<rpId>.sfs.gz`; every reader resolves it through
`RecordingPaths.ResolveRewindPointQuicksavePath(rp.QuicksaveFilename)` (8.2). Why: writing `.sfs.gz` into the
record would let v1.0.3 pass its existence check (`RewindInvoker.Gate.cs:84-93` at v1.0.3),
run the deep parse on gzip bytes (`ConfigNode.Load`, v1.0.3 `:451`), fail it, and persist
`corrupted = True` (`MarkCorrupted`, today `RewindInvoker.Gate.cs:568-574`, read at `:75`),
which disables the point for good, after the update too. With the logical name v1.0.3 reports
the file missing and marks nothing (8.6.4). No new record field and no save-format change.

#### 8.6.3 Every reader and writer, decided

| Site | Decision | Why |
|---|---|---|
| Writer `RewindPointAuthor.ExecuteDeferredBody` (`RewindPointAuthor.cs:489`, `:518`, `:528-534`, `:540`, `:550-552`) | **writes compressed unless R10 says plain** (the predicate below): `SaveGame` to the root temp as today; then, when `RewindPointPlainRule.MustWritePlain` is true, today's `SafeMove` of the plain file with Info `Rewind point kept plain: rp=<id> reason=<old-layout-slot|unresolved-slot> slot=<i> rec=<id>`; otherwise `TryWriteCompressedFromPlain(root temp, Parsek/RewindPoints/<id>.sfs)`; delete the root temp and `.loadmeta`. On false: Warn `Rewind point compression failed (<reason>); kept plain` and today's `SafeMove`; if that also fails, today's `RollbackBegin` | R7; the fallback keeps the point re-flyable on every build |
| Its log line (`:550-552`) | `Wrote rp=<id> path=<the file written> bytes=<stored> raw=<plain> ms=<n>` | the path names the real file; ST-2 and STR-3 pin it (10.4) |
| Record `RewindPointAuthor.cs:153`, `RewindPoint.cs:90`, `:147` | **unchanged** (logical `.sfs` name) | 8.6.2 |
| Gate existence `RewindInvoker.Gate.cs:96-101` | **reads through the resolver** | otherwise every compressed point reads "Quicksave file missing on disk" |
| Gate deep parse `PartLoaderPrecondition.Check` (`:136-147`, `:487-530`, `ConfigNode.Load` at `:503`) | **reads through the helper**: `ReadPlainBytes`, then `ConfigNode.Parse` on the text if open point P6 confirms it parses like `ConfigNode.Load`, else expand to a private file under the system temp folder (never the save root), `ConfigNode.Load` it, delete it (P6 settled the second way, see the as-built notes). A container failure fails the check with `Quicksave file is damaged (<reason>)` and marks the point corrupted, as a parse failure does today. Cached per point (`PreconditionCache`, `:136-147`), so the inflate runs once per point per session, not per frame | `ConfigNode.Load` on gzip bytes fails and `MarkCorrupted` persists: a healthy point disabled for good |
| Copy to save root `RewindInvoker.CopyQuicksaveToSaveRoot` (`RewindInvoker.QuicksaveScrub.cs:33-68`, `File.Exists` `:41`, `File.Copy` `:63`) | **expands**: `ExpandTo` the resolved file into `Parsek_Rewind_<sess>.sfs`; the scrub (`:132`) works on that temp unchanged | the temp KSP loads must be plain |
| `RewindInvoker.StartInvoke` staging catch (`RewindInvoker.cs:196-209`) | a `RewindFileDamagedException` posts the R9 Re-Fly message (8.6.7); other exceptions keep "Rewind failed: could not stage quicksave (...)" | R9 |
| `HandleQuicksaveMissing` (`RewindInvoker.cs:370-382`), reached from the staging catch and a null `LoadGame` (`:240-252`) | **reads through the resolver** | otherwise any staging error on a compressed point clears `QuicksaveFilename` and marks the point corrupted, because the plain file never exists |
| Invoke temp delete (`RewindInvoker.cs:338-340`) | unchanged | plain temp |
| Discard Re-fly `RevertInterceptor.QuicksaveExists` (`Rewind/RevertInterceptor.cs:662-690`, step 8 at `:486-497`) | **reads through the resolver** | steps 3-7 (`:425-484`: prune, promote the origin point, end the session) run before this check, so a missed resolver would end every Discard Re-fly session of a compressed point and then refuse the load ("Discard Re-fly failed: rewind point quicksave missing") |
| Discard Re-fly staging (step 9, `:517-546`, `CopyQuicksaveToSaveRoot`) | **expands** (same method as above); a damaged file throws into the existing catch: "Discard Re-fly failed: could not stage rewind point" | already one message per click |
| `RevertInterceptor.WriteRewindPointGameAsPersistent` (`:570`, `:781`) | unchanged | writes persistent.sfs from the loaded `Game`, never from the point file |
| Discard Re-fly unresolvable point, prune, promote (`:397-462`), `TryDeletePriorSessionTemp` (`:692-718`) | unchanged | record and plain temps only |
| Load sweep `LoadTimeSweep.SweepMissingRewindPointQuicksaves` (`Rewind/LoadTimeSweep.cs:301-410`, call `:258`, existence `:316-319` on `RewindPointReaper.ResolveQuicksaveAbsolutePath`) | **reads through the resolver** | otherwise the new build itself seals every slot of every compressed point Immutable and reaps the point on the next load: the worst new-build defect available in this step |
| Reaper `RewindPointReaper.ReapOrphanedRPs` (`Rewind/RewindPointReaper.cs:77-187`), `IsReapEligible` (`:205-247`), `ReleaseQuicksaveFile` (`:292-314`) | unchanged | record only; the file is left to the collector |
| `RewindPointReaper.ResolveQuicksaveAbsolutePath` (`:316-333`) | kept (plain path); a resolving sibling is added beside it and the sweep calls the sibling | other callers want the logical path |
| Stock revert: `ParsekScenario.DeleteRevertedFlightRewindPointFiles` -> `ParsekFileCollector.DeleteRewindPointFilesDroppedByRevert` (`Recording/ParsekFileCollector.cs:1165-1232`, paths `:1216-1217`) | **deletes both names** (`<id>.sfs`, `<id>.sfs.gz`, and a `<id>.sfs.gz.tmp`) for a dropped point no save names; the referrer check by point id (`SaveReferenceScanner`, `:96`, `:234`, `:253-254`) unchanged | owner ruling 2026-11-21; a `.sfs`-only delete would leave the compressed file on disk until the next cold collection |
| Collector `CollectRewindPointFiles` (`:1135-1153`, `GetFiles("*.sfs")` + `EndsWith`) | **accepts both**: lists all files, a name ending `.sfs` or `.sfs.gz` yields the point id with the matched suffix stripped, the reference check by id unchanged (`rewindPointFilesDeleted` counts either); `<id>.sfs.gz.tmp` deleted as transient (`transientDeleted`) | otherwise unreferenced compressed points are never collected |
| Collector referrers `ListReferrers` / `AddSfsFiles` (`:281-300`), memory refs (`:415`) | unchanged | they read saves at the root and in `Backup`, and point ids, never point files |
| `TreeDiscardPurge.PurgeRewindPoints` (`Recording/TreeDiscardPurge.cs:323-360`) | unchanged | releases the record, no file touch |
| `RewindPointDiskUsage` (`Rewind/RewindPointDiskUsage.cs:182`) | unchanged | sums every file's size; it now reports the stored size |
| `DiscardSidecarReap` | unchanged | excludes `RewindPoints` |
| INV9 (`Analyzer/Rules/Inv9RewindPoint.cs:19`, `:176`) | unchanged for points | it checks launch saves only (8.3 covers those) |
| Re-Fly button (`UI/RecordingsTableUI.RewindColumns.cs:559`), seam verb (`TestCommands/ParsekTestCommandAddon.cs:2976`) | unchanged | both go through `CanInvoke` |
| Unfinished Flights (`UnfinishedFlightClassifier`) | unchanged | no file I/O |
| Test-batch baseline (`InGameTests/InGameTestRunner.cs:2062-2077`, `:3297-3333`) | unchanged | byte copy of the whole `Parsek/` tree |
| In-session handoff (`InSessionStagedStateHandoff.MergeRewindPointsByOwner`) | unchanged | records only, files untouched (owner ruling OQ-3); the stock-revert exception is the collector row above |
| Generators `ScenarioWriter.BuildRewindPointQuicksave` (`Source/Parsek.Tests/Generators/ScenarioWriter.cs:934`, `:954`), `RewindB9Fixture.cs:101` and the committed fixtures with points (`harness/fixtures/saves/*/Parsek/RewindPoints/`, the FormatGolden folders) | **stay plain**; one new generator option writes `.sfs.gz` for the compressed cells | they are pre-update files (R7: existing plain points keep working), so they keep testing the plain path |
| In-game tests `StorageRuntimeTests.cs:86`, `:217`, `IncompleteBallisticRuntimeTests.cs:864`, `ReFlyRecoveryBundleRuntimeTest.cs:269` | **read through the resolver** | they build the plain path today and would fail on a compressed point |
| Harness fixture check `harness/run.py:2002-2006` | accepts `<id>.sfs` or `<id>.sfs.gz` | fixtures are plain today; future harvested fixtures may not be |
| Harness `read_rewind_point_listing` (`harness/run.py:3360-3370`), `harness/tools/mutation_check.py:430-439` | unchanged (they list names and share the reader) | |
| `saveparse.with_rewind_point_files` / `unlisted_rewind_point_files` (`harness/lib/saveparse.py:1101-1131`; facets `:1633-1636`) | count `.sfs` and `.sfs.gz`; the unlisted test strips either suffix | STR-3 pins `rewindPointFiles = 0` and `unlistedRewindPointFiles = 0`: a reader blind to `.gz` would pass that gate vacuously if the revert stopped deleting the file. A blinded gate, not a red one |
| Stale root temp `Parsek_TempRP_<id>.sfs` (+ `.loadmeta`) after a crash between `SaveGame` and the final delete | **already swept, unchanged**: the first-load sweep `ParsekScenario.SweepStaleParsekTempSaves` deletes `Parsek_TempRP_*.sfs` and its `.loadmeta` from before this step (`StaleParsekTempSaveSweepTests`) | the compressed write lengthens the window by the gzip time; a root `.sfs` may show in the stock in-folder load list (P1) and counts as a collector referrer |

**The R10 predicate, exact.** `RewindPointPlainRule.MustWritePlain(slotIds, slotLayoutOf, ...)` (new, pure,
in `Rewind/`) returns true, and the point is written plain, when any of the point's
`ChildSlots` (every slot, a disabled one included) has an empty `OriginChildRecordingId`, or an
id `slotLayoutOf` cannot resolve, or an id whose layout is below
`RewindPointPlainRule.FirstLayoutOlderBuildsHoldInert` (2); otherwise it returns false and the
point is compressed. So a point whose slots are all layout 1 is plain on every build and one
whose slots are all layout 2 is compressed. Unresolvable reads plain on purpose: a plain point
works on every build, so the safe side costs bytes, never a point.

- **Why a fixed constant, never Current:** 2 is the first recording layout Parsek 1.0.4 and
  older set aside inert (they reject its tree, `format-version-mismatch`, so they never sweep
  or reap its points, 8.6.4); a layout-1 recording they load and play, so a compressed point of
  one would be swept as missing and its flight sealed. That is a fact about the older builds and
  does not move with this build's Current. Compared with
  `RecordingSchema.CurrentRecordingFormatVersion` instead, at Current 1 (step 5 merged before
  step 3) no recording reads as old and every point compresses, so a 1.0.4 build would seal
  every Unfinished Flight (review of PR 3100). Pinned by
  `RewindPointPlainRuleTests.AllLayout1Slots_StayPlain_AtEveryCurrent_IncludingCurrent1`.

- **Which recording it reads:** the slot's ORIGIN recording (`ChildSlot.OriginChildRecordingId`,
  `Rewind/ChildSlot.cs:22`), the recording the split handed the slot. At the write, one frame
  after the split, that is also the slot's effective tip, so no chain or supersede walk is
  needed; and a slot's layout only rises along its later walk (an optimizer split keeps the
  layout, a Re-Fly fork and a switch continuation are new v2 recordings, a merge lifts), so a
  point written compressed never later gains an old-layout tip that v1.0.3 could seal.
- **Through which resolver:** the same pattern the point's pid resolver already uses. Both
  authoring sites build the slots from the `(vessel, rec)` pairs they hold and capture a
  `recId -> pid` map for the deferred write (`ParsekFlightSplitBrancher.cs:866-907`,
  `BackgroundRecorder.SplitDetection.cs:530-557`). Each site also captures
  `recIdToLayout[rec.RecordingId] = rec.RecordingFormatVersion` in the same loop and passes it as
  a new `RewindPointAuthorContext.SlotRecordingLayoutResolver` (`Func<string, int?>`, beside
  `RecordingResolver`, `RewindPointAuthor.cs:891`). The deferred write
  (`ExecuteDeferredBody`, `RewindPointAuthor.cs:392+`, after `SaveGame` and before the move)
  calls `MustWritePlain(SlotOriginRecordingIds(rp), ctx.SlotRecordingLayoutResolver, ...)`. Nothing is looked up in a tree at
  write time, so the answer cannot depend on what the active tree or the committed list hold in
  that frame.
- **When the resolver is missing:** a context without `SlotRecordingLayoutResolver` (the unit
  tests that call `Begin` with no context, `RewindPointAuthorTests.cs:167` and others; any future
  caller that forgets it) resolves nothing, so every point it authors is plain: the safe side,
  and today's behaviour.
- **What it costs:** only points of flights that began before the update (the breakup case,
  slot 0 the parent's own v1 recording, `ParsekFlightSplitBrancher.cs:2180-2182`) stay plain;
  every point of a flight recorded on the new build has only v2 slots and is compressed. Before
  step 3 every new recording is layout 1, so every point stays plain: step 5 alone stores
  nothing compressed, it only reads compressed points correctly.

**As built (step 5, 2026-12-09, branch `claude/recorder-refly-points`).** The table holds, with
these corrections and additions:

- **Sites the table missed** (found by the R-6 grep, all now resolver-routed):
  `ParsekFlightPlaybackHost.ReadRewindPointFlightState` (production: the Re-Fly invoke hold
  reload reads the point's FLIGHTSTATE after the reload; on the plain path it would have read
  nothing for a compressed point and restored no held vessel), and four in-game tests
  (`CaptureRPOnStagingTest`, `SavePathRootThenMoveTest`, `ReFlyWorldPreservationTests`,
  `InvokeRPStripAndActivateTest`). `IncompleteBallisticRuntimeTests.cs:864` and
  `ReFlyRecoveryBundleRuntimeTest.cs:269` only set the record's logical name and read no file:
  unchanged.
- **Gate deep parse (P6 settled):** decompiled, `ConfigNode.Load(path)` checks the file exists,
  reads it with `File.ReadAllLines` and parses with the private `LoadFromStringArray(lines,
  bypassLocalization: true)` (returning null for an empty file), while `ConfigNode.Parse(s)`
  splits on `'\n'` and `'\r'` (so a CRLF file yields empty lines and a BOM is kept) and never
  returns null. They are not the same parse, so the build expands to a private file under the
  system temp folder (never the save folder: neither the Load menu nor the collector sees it),
  runs the same `ConfigNode.Load` and deletes it: `RewindPointQuicksaveReader.LoadStoredQuicksaveNode`, used by
  the gate, the hold reload and the in-game tests. The gate marks the point corrupted only for
  damage (`RewindFileDamagedException`, a null parse, anything else the parse throws); missing
  parts are refused without the mark (todo MISSING-MOD-DISABLES-REWIND-POINT). An `IOException` or `UnauthorizedAccessException`
  (`RewindPointQuicksaveReader.IsReadEnvironmentFailure`: the stored file unreadable, or the
  expanded copy not written because the temp folder is full or read-only) fails the check with
  `Quicksave file could not be read (<message>)` and one Warn `Precondition failed: rp=<id>
  reason='...' (<type>; not marked Corrupted)`, and the cache's 60 s TTL retries it; marking it
  would disable a healthy point for good. Test seam `WriteExpandedCopyForTesting`.
- **Stale root temp:** the first-load sweep already deleted `Parsek_TempRP_*.sfs` and its
  `.loadmeta` before this step (`ParsekScenario.SweepStaleParsekTempSaves`,
  `StaleParsekTempSaveSweepTests`); the table row says so and nothing was added there. A crashed compressed write's `<id>.sfs.gz.tmp` in `RewindPoints` is
  deleted by the collector as transient.
- **Writer:** `RewindPointAuthor.TryStoreRootQuicksave` (the store half of `ExecuteDeferredBody`)
  writes through step 4's `TryWriteCompressedFromPlain`, so the compressed copy is read back and
  decoded before the root copy is deleted (8.2), and one that fails is deleted and the point
  written plain (`Rewind point compression failed (verify-failed: ...); kept plain`,
  `RewindPointPlainRuleTests.Writer_CompressedCopyFailsReadBack_DeletesItAndFallsBackToPlain`). It
  first refuses a destination standing under either name (Error `Failed rp=<id>
  reason=destination-exists`, rollback, the root copy left to the sweep), as the step 4 helper
  does. The log line is `Wrote rp=<id> path=<stored relative path> bytes=<stored> raw=<plain>
  ms=<save> storeMs=<store>`. The two authoring sites build their slots and both resolvers through
  one helper, `RewindPointAuthor.BuildSlotsFromRecordings`.
- **Revert delete** returns the number of POINTS whose files went (a point with both a `.gz` and
  a `.gz.tmp` counts once) and logs one Info line per deleted file.
- **Grep gate (R-6):** `scripts/grep-audit-rewind-file-paths.ps1` with
  `scripts/rewind-file-paths-allowlist.txt`, run by `GrepAuditTests` (managed mirror where pwsh is
  absent). Over comment-stripped `Source/Parsek`, a line that names a point or launch save path
  (`BuildRewindPointRelativePath`, `RewindPointsSubdir`, `QuicksaveFilename`,
  `BuildRewindSaveRelativePath`, `ResolveAbsoluteQuicksavePath`, `ResolveQuicksaveAbsolutePath`,
  `"RewindPoints"`) and reads it plainly (`File.Exists(`, `File.Copy(`, `ConfigNode.Load(`) is a
  hit; `RewindFileContainer.cs` owns the stored-file reads; every other hit is pinned per file
  with a count (21 today, each re-read: logical-path existence probes of a resolved path, plain
  temps, the rewind-save copy inside `RewindLauncher`). A new hit or a moved count reds.
- **Harness readers of point CONTENT** (the table listed only the name readers): the fixture
  harvest's privacy scrub (`harness/tools/harvest_bdock_station.py`, `strip_rewind_point_hints`:
  dangling `parsek_rw_*` values and each `envInfo` line's `Args:`, which carries the operator's
  install path) decodes a `.gz` point, scrubs it and writes it back as a standard gzip of the
  scrubbed bytes with the writer's header (`1f 8b 08 00`, mtime 0, XFL 0, OS 255;
  `encode_point_gzip`), and refuses the harvest before writing on a `.gz` it cannot decode, so a
  compressed point is never committed unscrubbed. The committed-fixture cells decode `.sfs.gz`
  too: `CommittedFixtureRewindSaveTests` (`test_hlib.py`, an undecodable one is an offender), the
  launch-path corpus cell (`test_harvest.py`), the stock-loadability sweep (`test_saveparse.py`),
  and `build_refly_autopilot_recorded.py`'s point check accepts either name.
- **Generator option:** `ScenarioWriter.CompressRewindPointQuicksaves` stores each injected
  point quicksave as `<rpId>.sfs.gz` (the same plain bytes, gzipped); off on every existing
  fixture, which stay plain (`RewindB9FixtureTests.Inject_CompressedOption_WritesTheSameSidecarAsSfsGz`).
- **R9 call site** as 8.6.7, with the gate refusal `Quicksave file is damaged (<reason>)` from
  `RewindInvoker.PartLoaderPrecondition.DamagedQuicksaveReason`.
- **Type shapes kept out of the dependency knot** (`scripts/arch` canaries): the R10 rule takes
  the slots' origin recording ids (`RewindPointAuthor.SlotOriginRecordingIds(rp)`), not the
  point; the `RecordingPaths` resolver takes the record's quicksave name, not the point; and the
  stored-quicksave read is its own type, `RewindPointQuicksaveReader`, so the gate's nested
  part-loader check does not call back into `RewindInvoker`. Each of the three point-typed
  shapes grew the text knot or the semantic cut residue by one or more types.

#### 8.6.4 What v1.0.3 does with a compressed Re-Fly point (traced)

The relevant v1.0.3 code is identical to main: `LoadTimeSweep.cs`, `RewindPointReaper.cs`, the
collector's point paths (`ParsekFileCollector.cs:1139-1143`, `:1216-1217` at v1.0.3) and the
commit-time promotion of session-provisional points (`TreeCommitService.cs:655` at v1.0.3).

- **Committed tree (the normal case): kept, inert.** Every point the new build authors has at
  least two slots, and at least one is a recording created at that split, so v2 (a breakup's
  slot 0 can be the parent's own recording, `ParsekFlightSplitBrancher.cs:2180-2182`; the other
  slots are new). Its committed tree is therefore inert on v1.0.3 (6.4): no row, no Re-Fly
  button. The sweep finds no `<rpId>.sfs`, but the point is neither the marker's nor
  session-provisional, so it tries the seal: the slot tips are not loaded (inert), so nothing is
  sealed; `ReapOrphanedRPs` -> `IsReapEligible` returns false on a tip held inert
  (`RewindPointReaper.cs:226-231`), so the point is kept and saved back. Back on the new build
  it is re-flyable.
- **If a row were shown anyway:** `CanInvoke` stops at "Quicksave file missing on disk:
  Parsek/RewindPoints/<id>.sfs" (v1.0.3 `RewindInvoker.Gate.cs:84-93`), before the deep parse,
  so no `corrupted` mark; `HandleQuicksaveMissing` is not reachable.
- **Collector:** `GetFiles("*.sfs")` plus `EndsWith(".sfs")` never matches `.sfs.gz`, so the
  file is never collected. A stock revert on v1.0.3 that drops a compressed point deletes only
  `<id>.sfs` (`:1216-1217`), so the `.gz` stays on disk until the new build collects it as
  unreferenced: disk only, no record or recording touched.
- **A save made during a Re-Fly on the new build:** v1.0.3's `MarkerValidator` invalidates a
  marker whose active or origin recording is not loaded (`Rewind/MarkerValidator.cs`, about
  `:114-150`); the provisional is v2, so the session ends at load and v1.0.3's Discard Re-fly
  is never reached for it. That is R6 (any version difference behaves so today), plain or
  compressed.
- **In-flight tree (R6): the loud case, as it would go without R10.** (1) A flight saved
  mid-flight before the update (its active recording is v1, 4.3) is loaded by the new build and
  continued; a breakup splits it. The point's slot 0 is the parent's v1 recording, the other
  slots new v2 recordings; without R10 the point would be written `.sfs.gz`. (2) The player saves mid-flight and opens the save in v1.0.3: the active
  tree loads without its v2 recordings (9.1); the point is session-provisional, so the sweep and
  the reaper skip it. (3) v1.0.3 commits the flight: the commit promotes the point
  (`SessionProvisional = false`, `TreeCommitService.cs:655` at v1.0.3) and the v1 parent is
  committed, an Unfinished Flight while its tip is `CommittedProvisional`. (4) The next load on
  v1.0.3: the sweep finds no `<rpId>.sfs`, sets the v1 tip to `Immutable` (`:353-369`, Verbose
  `Missing rewind-point quicksave concluded slot=...`) and reaps the point (record, branch-point
  back-reference, contract snapshots). (5) Back on the new build the Unfinished Flight is
  concluded for good and the point is gone; the collector then deletes the orphaned `.gz`. With
  a plain point, v1.0.3 keeps it: the v1 tip reads open (`IsReapEligible`, `:238-242`).
- **The same case with R10 (what ships).** (1) At the breakup the authoring site captures slot
  0's layout as 1, so `MustWritePlain` is true and the point is written `<rpId>.sfs` (Info `Rewind
  point kept plain: ... reason=old-layout-slot slot=0`). (2) Opened in v1.0.3 mid-flight: as
  above, the point is session-provisional and skipped. (3) v1.0.3 commits the flight and
  promotes the point. (4) The next load on v1.0.3: the sweep finds `<rpId>.sfs` and does nothing
  (`:316-319`); the reaper reads slot 0's v1 tip as open (`CommittedProvisional`, `:238-242`), so
  the point is kept; the v2 slots read closed (their recordings were dropped, R6). The player can
  Re-Fly slot 0 on v1.0.3 exactly as with any plain point today. (5) Back on the new build the
  point and the v1 recording are as v1.0.3 left them: nothing durable happened that a plain
  point would not have caused. The only loss left is R6's own (the v2 recordings of that
  flight).
- **Not caused by compression, for the record:** in the same in-flight case, a point whose
  slots are ALL v2 is reaped by v1.0.3's reaper whether plain or compressed (its slot recordings
  were dropped, not held inert, so every slot reads closed, `:226-235`). That is R6.

#### 8.6.5 Interaction with R2

When a point's tree is inert on the older build, the point is kept whether plain or compressed
(the reaper's inert guard); compression changes nothing there. A point whose tree is NOT inert
on the older build exists only in the in-flight case of R6 (an in-flight tree is never held
inert, 9.1); that is the loud case of 8.6.4, which R10 closes by writing such a point plain
whenever one of its slots is a layout-1 recording (below the fixed
`FirstLayoutOlderBuildsHoldInert`, so the rule holds whatever Current is). A committed tree with a
compressed point and no v2 recording cannot be produced (every point has a new slot recording, and a lifted merge only
raises numbers).

#### 8.6.6 Failure handling and crash windows

- **Write failure** (exception before the rename, disk full): plain fallback, Warn; if the
  fallback also fails, today's rollback (`RollbackBegin`).
- **Crash before `SaveGame` finished:** as today (the record, if a save captured it, names a
  missing file; the next load's sweep concludes and reaps it, today's behaviour).
- **Crash after `SaveGame`, before the rename:** root `Parsek_TempRP_<id>.sfs` left (swept by
  the extended first-load sweep), possibly `<id>.sfs.gz.tmp` in `RewindPoints` (deleted as
  transient); no point file, so as above.
- **Crash after the rename, before deleting the root temp:** the point is complete; the root
  temp is swept.
- **Damaged `.gz` found by the gate:** the button greys with `Quicksave file is damaged
  (<reason>)` and the point is marked corrupted (as a parse failure is today); the file is kept.
- **Damaged `.gz` found at the click** (the gate's cached check passed earlier this session):
  the R9 Re-Fly message (8.6.7); the record is kept (the resolver finds the file).
- **Disk full on expand:** an I/O exception into the existing staging catch ("Rewind failed:
  could not stage quicksave (...)"); `HandleQuicksaveMissing` keeps the record.

#### 8.6.7 The Re-Fly damaged-point message (R9)

Wording: `Cannot Re-Fly: the saved game for this separation is damaged`. Call site: the staging
catch of `RewindInvoker.StartInvoke` (`Rewind/RewindInvoker.cs:196-209`), when the exception is
`RewindFileDamagedException`, instead of the generic "Rewind failed: could not stage quicksave
(...)" text; posted through `ParsekLog.ScreenMessage(..., 5f)`, not `ShowUserError`, because
`ShowUserError` calls `ScreenMessages.PostScreenMessage` directly (`RewindInvoker.cs:355-367`)
and has no test sink. One per click. In most sessions the gate's deep parse finds the damage
first and the button is already greyed with the reason as its tooltip (a stock-control state,
not a new surface); the message covers a file damaged after the cached check. Test:
`RewindPointContainerTests.DamagedPoint_AtClick_PostsOneMessage_AndKeepsTheRecord` (sink
installed, cached gate result passing, `.gz` corrupted, one message equal to the constant,
`QuicksaveFilename` unchanged, file byte-identical). Discard Re-fly needs nothing new: its
staging failure already posts one message. The GUI inventory counts it in the Re-Fly point PR
(as built: 100 -> 101 screen messages, on top of the launch-save PR's 99 -> 100).

#### 8.6.8 Scenarios, traced

- **Re-Fly from a compressed point.** The table row draws: `CanInvoke` -> the resolver finds
  `<id>.sfs.gz` -> the deep parse inflates, verifies and parses once (cached) -> enabled. Click
  -> `StartInvoke` re-runs `CanInvoke` (`:152`) -> `CopyQuicksaveToSaveRoot` expands into
  `Parsek_Rewind_<sess>.sfs` -> scrub -> `LoadGame` -> temp deleted (`:338-340`) -> post-load
  as today. On disk afterwards: the `.gz` unchanged, no root temp.
- **Discard Re-fly of a compressed point.** Steps 1-7 as today; step 8 `QuicksaveExists` ->
  resolver -> true; step 9 expands into a temp, `LoadGame`; `WriteRewindPointGameAsPersistent`
  writes persistent.sfs from the loaded game as today; temp deleted; the `.gz` unchanged.
- **Stock revert dropping points.** `DeleteRevertedFlightRewindPointFiles` -> for each dropped
  point no save names, both names deleted; one Info count as today.
- **Cold-load sweep.** `SweepMissingRewindPointQuicksaves` resolves the `.gz`, finds it,
  concludes nothing; the collector keeps referenced `.gz` files, deletes unreferenced ones and
  any `.sfs.gz.tmp`.
- **An old plain point on the new build.** The resolver finds `<id>.sfs`; every path is today's;
  the file is never rewritten.

#### 8.6.9 Measured

The playtest save holds no Re-Fly points (no `RewindPoints` folder; its KSP.log reads
`RewindPoints saved: 0`), so the ratio was measured on the committed flight-harvested point
quicksaves under `harness/fixtures/saves/` (gzip level 6, Python zlib; section 12): six real points, 2,747,507 -> 239,478
bytes, 8.7% (8.4% to 9.4% per file). Two synthetic points compress worse (12.8%, 17.6%) and are
not used for the projection.

## 9. Scenarios, traced

**(a) A 1.0.3 save loaded by the new build, played, saved.** Cold `OnLoad`: every RECORDING
node has format 1; the gate returns Upgradable with a registered step; the codec keeps
`RecordingFormatVersion = 1`; `LoadRecordingFilesResolved` probes `.prec` version 1, agrees
with the metadata, reads through the v1 branch. The player records a new flight: its recordings
are created at 2 and written as v2 `.prec` at the commit / save. On save,
`EnsureRecordingFilesCurrentForSave` finds every v1 file current against its own number and
does not touch it; `SaveExistingRecordingMetadata` writes `recordingFormatVersion = 1` for the
old recordings and `2` for the new. One summary Info per save:
`Recording layouts: v1=<n> v2=<n> rewritten=<n>`. On disk: every pre-update `.prec`,
`.craft`, `.pann` byte-identical; new `.prec` files v2; a new launch's rewind save is
`parsek_rw_<6hex>.sfs.gz`; a new separation's Re-Fly point is `<rpId>.sfs.gz`.

**(b) That save loaded again by 1.0.3.** Trees made only of v1 recordings load as before. Trees
holding a v2 recording are held inert (6.4), one load notice, written back verbatim on every
save, files kept. The compressed rewind save of the new launch is ignored (8.4); the compressed
Re-Fly points of the new flight are kept with their inert tree (8.6.4). If the save was written
while a flight recorded on the new build was in progress: section 9.1 (R6) and the loud flag of
section 8.

**(c) A flight recorded and committed on the new build.** `FlightRecorder` builds recordings at
2; splits create children at 2 (the creation sites in section 4.1); the commit-time optimizer
pass takes exactly today's decisions (R8, 4.6), and every row it produces from v2 pieces is v2;
`SaveRecordingFiles` writes each `.prec` through the v2 writer (staged write,
`SidecarFileCommitBatch` replace, the replaced head retained in `_versions/` per R4). Verbose per
file: `WriteBinaryTrajectoryFile: ... version=2 flatRule=<none|section-authoritative|...> rawBytes=<bytes> storedBytes=<bytes>` (as built).

**(d) F5 mid-flight, then F9.** F5: `ParsekScenario.OnSave` writes the in-flight tree as
`isActive=True`, each recording in its own layout; the quicksave names their hashes. F9 is a
cold load (`docs/dev/design-load-restores-the-save.md` 4.1): the committed recordings and the
active tree are read from the quicksave and from the file versions its hashes name; the next save
writes each recording in its own layout. A flight that started before the update and was F5-saved on the new build keeps its old
recordings at v1 (still growing as v1, 4.3) and its new segments at v2.

**(e) Rewind-to-Launch from a compressed rewind save.** `CanRewind` -> resolver finds
`<name>.sfs.gz` -> button enabled. Click -> `InitiateRewind` -> `ExecuteRewindSaveLoad`:
inflate + verify in memory, write the plain bytes to the root temp `<name>.sfs`,
`PreProcessRewindSave` strips the owner and winds the clock back, `LoadGame`, temp deleted,
Space Center loads. On disk afterwards: `.sfs.gz` unchanged, no root temp. An old plain
`<name>.sfs` takes today's path unchanged. A damaged `.gz`: one R9 message, nothing else
changes (8.5).

**(f) A Re-Fly that splits an old-layout recording.** `RewindInvoker` loads the Re-Fly point
(plain if it predates the update, compressed otherwise, 8.6.8); `BuildProvisionalRecording`
creates the provisional at 2. At merge, `RecordingTreeSplitter` cuts the origin at the rewind
UT through `SplitAtUT` -> `SplitAtSection`: HEAD (the original object) and TIP (`second`,
`:1882`) both stay 1 and are written by the v1 writer; the replaced origin file is retained in
`_versions/` (R4). The fork is v2. The tree is now mixed; v1.0.3 would hide it whole (6.4).
`CanAutoMerge` refuses HEAD + TIP through the supersede guard (`:26-90`), as today; the fork is
not in their chain, so no merge lifts HEAD.

**(g) Power loss while a new-layout `.prec` is being written.** The bytes go through
`SafeWriteBytes` (temp file, then rename; no flush-to-disk call) inside the commit batch, which
moves the replaced head to `_versions/<id>.prec.incoming.<guid>`. Cases: lost before the rename
-> the head is the old file and the save names its hash (or the save was not written) -> read as
before. Lost after the rename with the data not on disk -> the head is short or garbage: when
the save names a hash the head does not match, the cold load resolves the named version from
`_versions/` (including an unfiled `.incoming.` file whose bytes carry that hash,
`design-load-restores-the-save.md` 4.4 step 3); when no version matches, the existing failure
route applies (scenario h). What v2 adds: a garbage head can no longer parse as plausible data,
because the CRC rejects it; v1 could read a structurally valid garbage file as a trajectory.

**(h) A truncated or bit-flipped new-layout file on load.** `TryProbe` reads the plain header.
`Read` checks the lengths, inflates, checks the CRC and parses to the exact end. Any failure ->
`MarkSidecarLoadFailure(rec, "trajectory-invalid: <reason>")` and a Warn naming file, reason
and sizes -> the whole committed mission is set aside through `InertRecordingTrees` (reason
`sidecar-unreadable-*`), written back verbatim and read again at the next cold load, for both
layouts (`docs/dev/design-save-format-policy.md` 4.1, which also covers a flight in progress; until
2026-12-05 the recording was pruned). What v2 changes, as a risk (R-2 below): a single flipped bit anywhere
in a v2 body fails the whole file, where in v1 it changed one value or one count.

**(i) The optimizer meets a v1 and a v2 neighbour of one chain** (today only after a
hydration-repair join, 3.2 item 9). `FindMergeCandidates` offers the pair exactly as it would
for two v1 pieces; `MergeInto` appends the v2 piece's samples to the v1 target and lifts the
target to 2 (Verbose `layout lifted 1 -> 2`); the pass retags, repoints and removes the absorbed
recording as today. At the next save the target is written v2: its old samples re-encoded
losslessly, the replaced v1 head moved to `_versions/` (R4). The split pass then sees the same
row it would have seen with two v1 pieces and takes the same decision; roles and the Mission
Profile are unchanged.

### 9.1 The in-flight downgrade (accepted, R6)

`LoadRecordingTrees` never holds an active or pending tree inert: it logs
`is an uncommitted flight from a different Parsek version and is not kept (only committed trees
are kept inert)` and skips the node (`InertRecordingTrees.NoteDroppedParkedNode`,
`InertRecordingTrees.cs:277-288`, called from `TreeLoad.cs:95-105`).
`TryRestoreActiveTreeNode` loads the active tree through `RecordingTree.Load`, which drops the
rejected v2 recordings and prunes references to them (`RecordingTree.cs:292-317`); if none is
left it abandons the tree (`ParsekScenario.TreeRestore.cs:216-223`, `:388-396`), otherwise it
resumes the flight without them. So a save made mid-flight on the new build and opened in
v1.0.3 loses the new-layout part of the unfinished flight once v1.0.3 saves. Accepted by the
owner (R6); there is no path that keeps a flight in the old layout until its commit. Recordings
still being flown that were v1 before the update stay v1 (4.3), so they are kept.

**The CHANGELOG line of the bump PR** (build step 3; at most 100 characters a line,
`ChangelogEntryLengthTests`; under the 1.0.5 section, R11):

```
- **Flights recorded from now on take about a third of the disk space.** An older Parsek hides
  them, and loses the new part of a flight saved mid-flight. (RECORDER-FORMAT-STEP)
```

A Re-Fly point taken in that flight is written plain when a slot names an old-layout recording
(R10), so the older build keeps it; the loud flag of section 8 shows what R10 prevents.

## 10. Risks and tests

### 10.1 Risks

- **R-1, a v1 file relabelled or rewritten.** The three overwrites (3.2, item 2) and the
  currency check (item 3) are the only routes; each gets a test that fails if it returns. The
  lift of 4.1 is the one intended move, pinned by its own cell.
- **R-2, error amplification.** One flipped bit makes a whole v2 recording unreadable, and its
  mission does not load. Mitigation: the hash resolve to a retained copy, and since 2026-12-05 the
  mission is kept inert instead of pruned (todo UNREADABLE-SIDECAR-DROPS-MISSION-FOR-GOOD, done).
- **R-3, Unity Mono Deflate.** PSN0 already uses `DeflateStream` with `CompressionLevel` in
  game, so the API exists; output size and speed under KSP's Mono are measured in the first
  lane flight, not assumed from Mono 6.8.
- **R-4, save time.** Every save validates every recording's `.prec` in full
  (`AreRecordingFilesCurrentAtPaths` -> `TryValidatePayload`); v2 adds inflate + CRC. Measured
  below: +16% decode time.
- **R-5, frozen rebuild drift.** If someone edits the frozen rule A / rule B rebuilds inside the
  codec, existing v2 files decode differently. A golden pin (the v2 folder) and a source gate on
  the frozen functions' bodies guard it.
- **R-6, a Re-Fly point reader left on the plain path.** The table in 8.6.3 names the sites
  whose miss costs data on the new build itself (the sweep seals and reaps, the gate marks
  corrupted, `HandleQuicksaveMissing` clears the record, Discard Re-fly ends a session and then
  refuses). Each gets a cell and a mutation check (10.3), and a grep gate
  (`scripts/grep-audit-rewind-file-paths.ps1`, run by `GrepAuditTests`, comment-stripped) reds
  a `File.Exists` / `File.Copy` / `ConfigNode.Load` in `Source/Parsek` on a path built from
  `BuildRewindPointRelativePath`, `RewindPointsSubdir`, `QuicksaveFilename` or
  `BuildRewindSaveRelativePath` outside `RewindFileContainer` and an allowlist.
- **R-7, the lifted re-encode.** A merge with a v2 piece writes old samples through the v2
  writer; a defect there changes old data. Guarded by the lossless contract cells (5.5) and the
  merge cell (10.2), which compare the decoded points bit for bit with the v1 concatenation.

### 10.2 Unit tests (xUnit)

- `TrajectoryColumnCodecTests`: round trip bit-exact for random lists, every predictor, every
  constant-mask combination, NaN payloads, +0/-0, infinities, denormals, n = 0, 1, 2, 3, a single
  repeated value, unsorted and repeated ut (no density assumption, R5).
- `TrajectorySidecarV2Tests`: the lossless contract of 5.5 as one cell per generator recording
  (write v1 and v2 of the same recording, read both, every list equal under `PointBitsEqual` and
  every orbit row byte-equal); rule A set exactly when v1 sets it; rule B set only when exact (a
  recording whose flat list differs from the rebuild by one clearance bit stores the list); every
  integrity reason in 5.3 produced by a crafted file; 32 MiB cap; trailing bytes.
- `RecordingLayoutKeptTests`: load a v1 tree, save three times: every `.prec` byte-identical,
  `recordingFormatVersion = 1` in every save; a new recording in the same tree is 2; a split of
  a v1 recording gives two v1 recordings; `FlushRecorderToTreeRecording` and
  `AppendCapturedDataToRecording` into a v1 target (the capture stamped 2) leave the target at 1
  (4.3).
- `OptimizerLayoutEquivalenceTests` (R8): one generator tree run through
  `RunMergeSplitToFixedPoint` twice, once with every recording at 1 and once with a mixed
  assignment (every second recording at 2, and the reverse); asserts the same row count, the
  same row boundaries (start / end UT per row), the same `SegmentRole`, `SegmentPhase` and
  `SplitRuleVersion` per row, the same chain ids and indices, and an equal
  `MissionProfileBuilder.BuildProfile` (phase, burn and event lists compared field by field).
  The tree includes a merge pair, a version-3 burn cut and a version-2 graze so every pass acts.
- `MergeLayoutLiftTests` (R8): `MergeInto` v1 + v2 -> target 2, and the decoded points of the
  written v2 file are bit-identical (`PointBitsEqual`) to the in-memory concatenation the v1 + v1
  merge of the same two pieces produces (written v1, read back); v2 + v1 -> 2; v1 + v1 -> 1 with
  the file written by the v1 writer byte for byte as today; v2 + v2 -> 2; a refused merge (target
  destroyed) leaves both numbers unchanged; a route-source pair (v1 source + v2 neighbour) is
  never merged by `RunOptimizationPass` and the source keeps format 1 and an unchanged
  `RouteSourceRef` comparison (4.5).
- `SaveFormatTests`: registry pins (Current 2, one step each), Classify table 6.3,
  `SidecarStampsAgreeWithMetadata` equality.
- `RewindSaveContainerTests`: gzip round trip; `gunzip`-compatible bytes (the test decodes with
  `GZipStream` as an independent reader); resolver order; damaged-file reasons; fallback to
  plain on a write failure; collector recognises both suffixes, keeps referenced ones and deletes
  a `.sfs.gz.tmp`; the R9 message cell of 8.5.
- `RewindPointContainerTests`: the writer stores `.sfs.gz` with the record still naming `.sfs`
  and falls back to plain on a forced failure; `CanInvoke` passes for a compressed point and
  fails with `Quicksave file is damaged (crc-mismatch)` for a flipped one (and marks it
  corrupted, as a parse failure does); `CopyQuicksaveToSaveRoot` expands byte-identically;
  `HandleQuicksaveMissing` keeps the record of a present compressed point;
  `RevertInterceptor`'s existence check finds a compressed point; the load sweep concludes
  nothing for a compressed point and seals as today for a missing one;
  `DeleteRewindPointFilesDroppedByRevert` deletes both names; the collector keeps a referenced
  `.gz`, deletes an unreferenced one, deletes a `.sfs.gz.tmp`; the extended first-load sweep
  deletes a root `Parsek_TempRP_*.sfs`; the R9 Re-Fly message cell (8.6.7).
- `RewindPointPlainRuleTests` (R10): `MustWritePlain` is false when every slot resolves to
  layout 2; true when any slot (first, middle, last, a disabled one) resolves to 1; true
  for an empty origin id, for an id the resolver does not know, and for a null resolver; a point
  whose slots are all layout-1 recordings (through `BuildSlotsFromRecordings`) is plain at every
  Current, Current 1 included. The cells use the real layouts 1 and 2, never `Current - 1`. Wiring
  cells: `ExecuteDeferredBody` with a context mapping slot 0 to 1 writes `<id>.sfs` (byte-equal
  to the root temp) and logs `Rewind point kept plain: ... reason=old-layout-slot`; with every
  slot at 2 it writes `<id>.sfs.gz`; the breakup authoring site's context maps the parent's own
  recording to its real layout (a v1 parent gives a plain point). A replay of the 8.6.4 case
  headless: the plain point survives `SweepMissingRewindPointQuicksaves` and `ReapOrphanedRPs`
  with slot 0's v1 tip `CommittedProvisional`, and the tip's MergeState is unchanged.
- `FormatGoldenV2Tests` + the gate: the v2 folder loads, decodes to the generator's points
  bit for bit, and the v1 folder still loads.
- INV10 extended to both layouts.
- Harness (Python): `test_saveparse` cells for `rewindPointFiles` / `unlistedRewindPointFiles`
  over a listing with `.sfs.gz` names; `run.py` fixture check accepting either name.

### 10.3 Mutation checks (each must turn a named test red)

1. `PointBitsEqual` always true -> rule B set on a non-equal list -> `TrajectorySidecarV2Tests` red.
2. CRC comparison removed -> the bit-flip cell red.
3. `= Current` restored in `SaveExistingRecordingMetadata` -> `RecordingLayoutKeptTests` red.
4. Currency check back to `== Current` -> byte-identity cell red (the file is rewritten).
5. Lift removed from `MergeInto` (or `Math.Min` in place of `Math.Max`) -> `MergeLayoutLiftTests`
   red.
6. Any layout comparison added to `CanAutoMerge` (the refusal of revision 1) ->
   `OptimizerLayoutEquivalenceTests` red.
7. The append paths stamping the source's number on the target -> the append cell of
   `RecordingLayoutKeptTests` red.
8. Launch-save resolver plain-only -> compressed rewind cell red; launch collector `.sfs`-only ->
   orphan cell red. (Done at the build: `RecordingPaths.ResolveRewindSavePath` plain-only reds
   five `RewindSaveContainerTests` cells including `Rewind_FromACompressedSave_ExpandsItBeforeTheLoad`;
   `ResolveExisting` plain-only reds eight; the collector stem `.sfs`-only reds
   `Collector_KeepsReferencedCompressedSaves_DeletesTheOrphanAndTheWriteTemp` and the name cell.)
9. Load sweep on the plain path -> the sweep cell of `RewindPointContainerTests` red (a compressed
   point sealed and reaped).
10. Gate existence or deep parse on the plain path -> the `CanInvoke` cell red (missing, or
    marked corrupted).
11. `HandleQuicksaveMissing` on the plain path -> the record cell red.
12. Point collector `.sfs`-only, or the revert delete `.sfs`-only -> the collector / revert cells
    red.
13. `saveparse` counting `.sfs` only -> the Python cell red.
14. `MustWritePlain` reduced to `false` (always compress) -> the old-layout-slot cell and the
    8.6.4 replay cell red; the unresolved branch returning false (compress on an unknown id) ->
    the unresolved-slot and null-resolver cells red; `<=` / `<` swapped so layout 2 reads old
    -> the all-layout-2 cell red; `FirstLayoutOlderBuildsHoldInert` replaced by
    `RecordingSchema.CurrentRecordingFormatVersion` -> at Current 1 the
    `AllLayout1Slots_StayPlain_AtEveryCurrent_IncludingCurrent1` cell red.

Done at the build for 9-14 (step 5, 2026-12-09; each applied by hand, the named cells read red,
reverted): (9) the sweep's resolver replaced by `File.Exists` on the logical path reds
`RewindPointContainerTests.LoadTimeSweep_CompressedPoint_ConcludesNothing_MissingPoint_Seals`;
(10) the gate's existence check on the logical path reds the three `CanInvoke` cells of
`RewindPointContainerTests` and the click cell; the deep parse back on `ConfigNode.Load` of the
stored path reds `CanInvoke_CompressedPointWithAMissingPart_RefusesNamingThePart` and
`CanInvoke_DamagedCompressedPoint_RefusesAsDamaged_KeepsTheFile` (headless, `ConfigNode.Load`
of the gzip bytes finds no PART node and no damage, so the plain pass cell alone stays green); (11)
`HandleQuicksaveMissing` on `File.Exists` reds
`HandleQuicksaveMissing_CompressedPoint_KeepsTheRecord_MissingPoint_ClearsIt` and the click cell;
(12) the collector stem `.sfs`-only reds
`Collector_ReferencedGzKept_UnreferencedGzAndWriteTempCollected` and the `.sfs.gz` row of
`RewindPointFileId_StemsEitherStoredName`; the revert delete `.sfs`-only reds
`InSessionStagedListsCarryTests.StockRevert_RevertedFlightCompressedRpFiles_EveryStoredNameDeleted`;
(13) `with_rewind_point_files` `.sfs`-only, and `unlisted_rewind_point_files` matching the bare
name, each red `test_saveparse.RewindPointFileFacetTests.test_compressed_point_files_are_counted_and_matched_by_either_suffix`;
(14) always compress reds the old-layout cells of `RewindPointPlainRuleTests` (any position, a
disabled slot, the writer and the 8.6.4 replay) and
`RewindPointAuthorTests.DeferredRun_StoresCompressedUnlessASlotHasAnOldLayout(slotZeroOld: True)`;
an unresolved slot skipped reds `UnresolvedSlot_EmptyId_UnknownId_NullResolver_AllPlain`, and a
null resolver read as compress reds it too (and two `RewindPointAuthorTests` cells that author
with no context); `<=` in place of `<` reds `AllSlotsCurrent_Compressed`,
`LayoutComparison_IsStrictlyBelowCurrent`, the all-current writer cells and the `slotZeroOld:
False` deferred-run cell (those cells were renamed to the layout-2 wording when the rule moved to
the fixed constant: `AllSlotsLayout2_Compressed`,
`LayoutComparison_IsStrictlyBelowTheFirstInertLayout`, `Writer_AllSlotsLayout2_...`). The fixed
constant: `RecordingSchema.CurrentRecordingFormatVersion` in place of
`FirstLayoutOlderBuildsHoldInert` (Current 1 on the step 5 branch) reds ten cells: `AllLayout1Slots_StayPlain_AtEveryCurrent_IncludingCurrent1`, the four
`OneOldLayoutSlot_AnywhereInTheList_KeepsThePointPlain` rows,
`Writer_SlotZeroOldLayout_StoresPlainBytes_AndLogsWhy`,
`Replay_OldLayoutSlotPoint_AnOlderBuildKeepsItOpen`,
`BuildSlotsFromRecordings_CarriesEachSlotsLayout_AndPid`,
`LayoutComparison_IsStrictlyBelowTheFirstInertLayout` and
`RewindPointAuthorTests.DeferredRun_StoresCompressedUnlessASlotHasAnOldLayout(slotZeroOld: True)`.

### 10.4 Harness lanes

Every committed fixture save under `harness/fixtures/saves/` carries v1 recordings and plain
Re-Fly points, so after the bump every lane that loads one and records a flight is a
mixed-layout lane by construction. Named lanes and what each adds:

- `RR-1-relaunch-rewind-keeps-earlier-launch` (corrected at the build, 2026-12-09):
  logContract on `Rewind save written compressed: name=<n>` before the relaunch's
  `Captured rewind save ... (save: <n>)`, then `Rewind save expanded: name=<n> ... crc=ok`;
  forbids `Rewind save compression failed` and `Rewind save damaged: `. Revision 3 named
  `RFF-3-c1-rewind-to-launch` here, but RFF-3 records no launch: it rewinds to its host's own
  launch save `parsek_rw_7e007d`, written plain by an older build, so neither line can appear
  there. RFF-3 instead forbids `Rewind save expanded: ` and `Rewind save damaged: `, the live
  proof that an older plain launch save still rewinds (R3), and its existing gates show the
  rewind still restores the career.
- `RW-3-save-reload-takeback`, `QL-13-resumed-flight-survives-f5-f9`,
  `QL-4c-quickload-after-in-flight-save`: save / F5 / F9 / reload round trips with v2
  recordings; logContract on `Recording layouts: v1=` and zero `trajectory-invalid`.
- `RF-13R-split-merge-cold-reload` (corrected at the build, 2026-12-09): revision 3 named it the
  Re-Fly lane for the compressed-point contract, but it neither authors nor re-flies a point: it
  cold-loads `refly-split-crewed-merged`, whose one point is a plain `.sfs` written by an older
  build. It now forbids `Missing rewind-point quicksave` and `Rewind point expanded: `, the live
  proof that a cold load still finds an older plain point (R3).
- `RF-14-rtl-refly-load-sweep` (carries the compressed-point contract revision 3 put on RF-13R):
  authors its point in the run and re-flies it across a cold F9; logContract on `RewindPoint
  begin: rp=(id) ... Wrote rp=\1 path=Parsek/RewindPoints[\\/]\1\.sfs\.gz bytes= raw=` and on
  `StartInvoke ... rp=(id) ... Rewind point expanded: rp=\1 stored= raw= crc=ok`; forbids
  `Missing rewind-point quicksave concluded` and `Rewind point damaged: `.
- `QL-5-discard-refly-keeps-unfinished-flight` (corrected at the build): its point `rp_b9_root`
  is injected plain by the `rewind-b9` preset, so no expand line can appear. It forbids
  `Rewind point expanded: ` and `Rewind point damaged: `: the Discard Re-fly of an older plain
  point (R3). The Discard Re-fly of a compressed point moved to `IR-3-route-refly-discard-merge`
  (nightly), which authors its point in the run: the `.sfs.gz` write, an expand line inside
  Re-Fly 1's start and another between Re-Fly 1's delivery and the discard mark; forbids
  `Missing rewind-point quicksave`, `Rewind point damaged: ` and `Rewind point compression
  failed`.
- `ST-2-rewind-point-quicksave`: its `Wrote rp=` regex (`:89`) re-pinned to `\.sfs\.gz` with a
  `raw=` token (this lane proves compression happens), and it forbids `Rewind point kept plain: `
  and `Rewind point compression failed`; its `Storage` in-game cells read through the resolver.
- ST-2, RF-14 and IR-3 record their point's slots in the run, so they need recording layout 2
  (step 3, PR 3103) under them: on the step 5 branch alone (Current 1) R10 keeps the point plain
  and their `.sfs.gz` pins red. Each spec says so beside the pin; they are flown on main, where
  step 3 lands first.
- `STR-3-revert-takes-back-strategy-share`: its `Wrote rp=` regex (`:157`) re-pinned to
  `\.sfs(\.gz)?`; its `rewindPointFiles = 0` / `unlistedRewindPointFiles = 0` facets now see
  `.gz` names (8.6.3). `QL-16-f5-in-refly-discard-then-f9` reads the same facets. ASR-8, ASR-8b,
  EVA-3 and GS-1 pin only the `Wrote rp=` prefix or a comment: unchanged.
- `RL-1-relative-loop-live-anchor` (`:115-118`) and `LT-2-long-tail-spacecenter` (`:274`) pin
  `version=1` in Relative playback lines; a recording created at Current (a runtime probe, a
  synthetic injection) reads `version=2` after the bump, so both re-pin to `version=[12]` in the
  bump PR.
- `QR-1-recording-quarantine-grace-and-expiry` pins `bytesFreed=28738` and `transientDeleted=0`
  in its collection line (`:154`); if any purged file is written by the new build the byte count
  moves; re-derive it from the first flight after the bump.
- `B1-pad-hop`: smallest fresh flight; `WriteBinaryTrajectoryFile: ... version=2` (as built; read on run 2026-12-09_1321, final write `flatRule=section-authoritative`).
- New report-only `saveParse` facet `[expectations.recordings.layout]`: counts heads by header
  version and lists any fixture `.prec` whose header changed version (must be none).
- New operator lane `DG-1-older-build-holds-new-missions`: provision the `v1.0.3` release DLL
  (`provision.py --parsek-dll`) on a save the new build produced, assert the load notice and
  `some-recordings-format-version-mismatch`, save, then re-provision the new build and assert
  the missions and their compressed Re-Fly points are back. Needs a two-DLL lane shape the
  harness does not have yet (open point P2).
  NOT BUILT, by owner ruling 2026-12-09: an older build opening a newer save is a rare case and
  the CHANGELOG states the cost; the inert hold it relies on is the one older builds already use
  for any newer-format recording, so the risk is accepted rather than tested.

### 10.5 Performance

Measured (Mono 6.8 in this cloud container, C# micro-benchmark over the 30 heads, mean of 20
iterations, two rounds): v1 decode 21.8 ms per full set; v2 decode (inflate + CRC + unshuffle +
predictor inverse) 25.3 ms; v2 Deflate Optimal of the 30 bodies 35.5 ms. Neither number includes
building `Recording` objects or the rule A/B rebuild. Not measured: allocations, anything under
Unity's Mono, and the time to gzip a Re-Fly point at split time (one frame after the split, on
the main thread). The PR adds a report-only xUnit perf cell (time and
`GC.GetAllocatedBytesForCurrentThread` where the runtime has it, else total memory delta) over
the v2 golden and a synthetic 100,000-point recording, and the first in-game flight reads the
save timing the run index already records and the `ms=` of the `Wrote rp=` line.

## 11. Build order (each PR leaves main shippable)

**Held for 1.0.5 (R11), now merged.** Steps 1 to 5 landed together after 1.0.4 in PR #2976
(2026-12-09); the plan below is kept as the record of how they were held. Every PR below was
finished, reviewed (one clean-context review per PR) and lane-proven on its branch, then stayed
an open DRAFT until 1.0.4 was released. Stacked PRs target the branch they build on, as today. CHANGELOG entries go under the
1.0.5 section once it exists; until then each PR carries its entry under the current section
with a line in the PR body saying it moves to 1.0.5 at the rebase. When the PRs are finally
rebased onto a later main, re-check before merging:

- every `path:line` citation in this doc and in the code comments the PRs add, against the new
  main (a moved site is re-traced, not re-numbered by guess);
- the frozen copies of the rule A / rule B rebuilds (5.5) against any change on main to
  `TrajectoryTextSidecarCodec` (`RebuildPointsFromTrackSections`,
  `RebuildOrbitSegmentsFromTrackSections`, `TryBuildBodyFixedPrimaryFlatPointsForRelativeSections`
  and its dedupe): a change there is deliberately NOT carried into the frozen copies, but the
  v1-versus-v2 lossless cells must still pass, and the source gate's pinned bodies stay as they
  are;
- that main has added no recording creation site, chain producer, combine site or Re-Fly point
  reader / writer that section 4.2, 8.6.3 or the R-6 grep gate does not cover;
- the GUI inventory's screen-message count (`docs/dev/design-gui-inventory.md`, 90 today): add
  this step's two messages to whatever main counts then;
- lane pins: the `Wrote rp=` regexes (ST-2, STR-3), the `version=` pins (RL-1, LT-2), QR-1's
  collection line, the saveparse facets, and every lane main added since that pins a `.prec`
  header, a point file name or a recording format number;
- `SaveFormat` rows and the golden folders: if main bumped another format, the v2 golden folder
  is regenerated on the rebased tree before it is frozen.

1. **Codec, unreachable data path.** The shared `Crc32` helper (PSN0 switches to it; its golden
   bytes unchanged), the column codec, the v2 writer and reader behind a dispatch on
   `rec.RecordingFormatVersion == 2`, which no recording has yet. Unit tests, mutation checks
   1-2, perf cell. The dispatch keeps the code reachable for the IL code-facts ratchet.
2. **Layout follows the recording, at Current 1.** Remove the three `= Current` overwrites,
   compare the currency check and the stamp agreement with the recording's own number, add the
   `MergeInto` lift (a no-op while every recording is 1; its cells construct in-memory
   recordings stamped 2), switch the recorder log lines to the recording's own number, fix the
   two in-game cells, the Python fixture walker's refusal. No behaviour change while every
   recording is 1; tests and mutation checks 3-7, including the equivalence cell. Built
   2026-12-09 on branch `claude/recorder-layout` (stacked on step 1); it also keys
   `SidecarVerifiedStamps` on the recording's own number (section 7).
3. **The bump.** Current 2, two registered steps, the v2 golden folder and generator, the
   policy amendment, INV10, the save-format paragraph of `.claude/CLAUDE.md` (recording format
   2, PSK0 trajectory 2, the kept layout and the merge lift; then `AGENTS.md`), the lanes in
   10.4 that concern recordings (RL-1 / LT-2 re-pin included; DG-1 excepted), and the CHANGELOG
   entry of 9.1, which states the R6 loss. This is the PR a player notices. Built 2026-12-09 on
   branch `claude/recorder-bump` (stacked on step 2). As built: the two steps are decode
   branches (null node delegate), so `SaveFormat.TryUpgradeNode` changes no node and logs Verbose
   `Kept recording-format <context> at 1 (current 2): 1 decode-branch step(s), no node change`
   instead of `Upgraded`; the golden folder is `v3` (6.2); INV10 round-trips each recording in its
   own layout (a `layout-drift` finding when the file's header differs) and cross-checks the two
   layouts bit for bit on a copy (`INV10 layouts ... v1-v2-*`); the per-save summary of 9 (a) is
   the Info line `Recording layouts: v1=<n> v2=<n> rewritten=<n>` from the save gate's counters;
   `RecordingLayoutFixtureSweepTests` loads every committed fixture recording (all format 1
   except the v3 golden's new tree), runs it through the save gate and asserts it stays 1 with
   its `.prec` bytes unchanged. Lanes: RL-1 and LT-2 re-pinned to `version=[12]`; the logContracts
   10.4 names for RW-3, QL-13, QL-4c and B1 and QR-1's `bytesFreed` re-derivation wait for the
   first flight on the built DLL (a never-flown pin is not added blind).
4. **Rewind-to-Launch container.** `RewindFileContainer`, the launch resolver, write, expand,
   collector, Timeline, INV9, the R9 message and the GUI inventory count, tests, mutation check
   8, the `RFF-3` contract. CHANGELOG: `- **Rewind-to-Launch saves made from now on take about a
   tenth of the space.** An older Parsek` / `  cannot rewind to a launch saved after the update.
   (RECORDER-FORMAT-STEP)`. Independent of 1-3; may land before them.
5. **Re-Fly points, in their own PR after 4.** Reuses 4's helper family; adds the point resolver,
   the writer, every site of 8.6.3, the extended stale-temp sweep, the grep gate of R-6, the
   harness `saveparse` / `run.py` changes, the R10 plain-point predicate, the R9 Re-Fly message
   and its GUI inventory count, tests, mutation checks 9-14 and the lanes ST-2, RF-13R, RF-14, QL-5, STR-3, QL-16. CHANGELOG:
   `- **Re-Fly points saved from now on take about a tenth of the space.** An older Parsek cannot`
   / `  Re-Fly a separation saved after the update. (RECORDER-FORMAT-STEP)`. Why its own PR: it
   touches the Re-Fly bookkeeping (the sweep, the gate's corrupted mark, Discard Re-fly, the
   revert deletes), where one missed site seals or disables points on the new build itself; it
   needs its own review and its own lane set, while PR 4 stays small. It does not depend on
   1-3 for safety: R10 compares a slot's layout with the fixed
   `FirstLayoutOlderBuildsHoldInert` (2), never with Current, so at Current 1 every point stays
   plain and an older build keeps it. Still merge it after 3, so points actually compress (and
   ST-2, RF-14 and IR-3, which pin the compressed write, see layout-2 slots).
6. **DG-1**: not built (owner ruling 2026-12-09, accepted risk; see 10.4).

The order is the merge order once 1.0.4 is out; the drafts can be built and reviewed in any
order that respects the dependencies (5 after 4, 2 after 1, 3 after 2).

## 12. Expected results

**Measured** on the owner's playtest save (Python prototype with zlib level 6 as the Deflate;
the Mono 6.8 `DeflateStream` gave the same body total, 567,185 bytes, plus 30 headers):

| Item | Before | After | Ratio |
|---|---|---|---|
| 30 recording heads (`.prec`) | 1,627,851 | 569,075 | 35.0% |
| 4 retained versions (`_versions/`), had they been v2 | 953,409 | 401,017 | 42.1% |
| largest head (`0ac0422aeac9`) | 165,078 | 50,830 | 30.8% |
| `parsek_rw_4e3237.sfs` | 1,350,819 | 145,180 (+18 gzip) | 10.7% |
| `parsek_rw_34351f.sfs` | 118,398 | 14,521 (+18) | 12.3% |
| `parsek_career_start.sfs` | 53,686 | unchanged (kept plain) | 100% |
| round trip | 22,134 stored points, 13,135 in versions | bit-exact | |

**Measured, Re-Fly points** (the playtest save has none; the committed flight-harvested point
quicksaves under `harness/fixtures/saves/*/Parsek/RewindPoints/`, gzip level 6, gzip framing included):

| Point quicksave (fixture) | Before | After | Ratio |
|---|---|---|---|
| bdock `rp_1df6...` | 556,079 | 47,479 | 8.5% |
| bdock `rp_72eb...` | 274,263 | 25,758 | 9.4% |
| bdock `rp_f4ed...` | 540,826 | 45,506 | 8.4% |
| bdock-second `rp_91b2...` | 785,775 | 66,494 | 8.5% |
| refly-autopilot `rp_404e...` | 295,324 | 27,175 | 9.2% |
| refly-split-crewed `rp_4788...` | 295,240 | 27,066 | 9.2% |
| **six real points** | **2,747,507** | **239,478** | **8.7%** |
| synthetic `rp_b9_root` / FormatGolden `rp_c30a...` | 62,007 / 127,849 | 7,930 / 22,481 | 12.8% / 17.6% |

The same `SaveGame` writer's output on the owner's career compresses to 11.4% (`quicksave.sfs`,
1,293,055 -> 146,872) and 11.3% (`persistent.sfs`, 1,303,713 -> 147,964), so a Re-Fly point taken
in that career would land near 11%, not 8.7%; that is a proxy, not a measured point.

**Projected**, not measured: the same play recorded on the new build, using the playtest save's
own composition (4,391,316 bytes in `Parsek/`: heads 37.1%, `_versions/` 21.7%, rewind saves
34.7%, game state 4.6%, `.craft` and `.pann` 2.0%) and the measured ratios per kind: 1,470,668
bytes, 33.5%. The playtest save holds no Re-Fly points, so this projection includes none; a
career that keeps points would add about 8.7% to 11% of their plain size instead of 100%.
Scaled to the 34 MB default-player folder the brief names, **if** it has the same composition:
about 11.4 MB. Its real composition is not known here (open point P3). An existing folder
shrinks by nothing on update (R1, R3, R4, R7); only what is recorded afterwards is smaller, and
the old `_versions/` copies age out on their own 14-day clock (R4).

## 13. Questions

### Settled

- **Q1** (mid-flight save opened in an older build) -> **R6**, option A: accepted, said in the
  bump PR's CHANGELOG entry (9.1); no "old layout until commit" path.
- **Q2** (which other rewind files are compressed) -> **R7**, option B: Re-Fly points too, the
  career-start snapshot stays plain (8.6).
- **Q3** (two rows for a flight in progress at the update) -> **superseded by R8**. The
  optimizer reads no layout and a merge takes the newer one (section 4). The premise was wrong
  anyway: no flight in progress at the update becomes two rows (3.2 item 9).
- **Q4** (damaged compressed Rewind-to-Launch save) -> **R9**, option A: one message on that
  click (8.5).
- **Q5** (a Re-Fly point of a flight that began before the update, downgraded mid-flight) ->
  **R10**, option B: such a point is written plain (8.6.3, re-traced in 8.6.4).
- **Q6** (the Re-Fly damaged-point message) -> folded into **R9**, option A: it ships (8.6.7).
- **Hold** -> **R11**: the step is held for 1.0.5; its PRs stay open drafts until 1.0.4 is
  released (section 11).

No owner question is open.

### Open points (engineering, not owner questions)

- P1. Confirm by decompiling `SaveGame` / the load dialogs that KSP lists no subdirectory files
  (the plain and compressed rewind files stay out of the Load menu), and whether the in-folder
  load list shows a root `Parsek_TempRP_*.sfs` left by a crash (8.6.3).
- P2. A harness lane shape that provisions two Parsek DLLs in sequence (DG-1).
- P3. The composition of the 34 MB default-player folder, to turn the projection into a
  measurement.
- P4. Unity Mono's `DeflateStream` output size and speed (first lane flight, R-3).
- P5. Whether v1's section-authoritative decision (which compares with `TrajectoryPointEquals`,
  blind to clearance and flags) ever dropped a differing value from a real file: a one-off scan
  of the committed fixtures and the playtest save. v2 keeps the decision as v1 makes it either
  way (5.5); a fix, if one is needed, would be a separate change for new recordings.
- P6. SETTLED at step 5 (2026-12-09, decompiled): `ConfigNode.Parse(string)` does not parse as
  `ConfigNode.Load(path)` does (it splits on `'\n'` / `'\r'` instead of reading lines, keeps a
  BOM and never returns null), so the gate expands to a temp file and uses `ConfigNode.Load`
  (8.6.3, "As built").
- P7. Discard Re-fly ends the session (steps 3-7) before it checks that the point file exists
  (step 8, `RevertInterceptor.cs:486-497`). That order is today's and not changed here; a
  missing or unreadable point therefore leaves the session ended without the load. Worth a
  separate todo if the owner wants the check first.
