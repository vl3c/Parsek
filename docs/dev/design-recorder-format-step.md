# Recorder Format Step - Design Document

*Smaller recording files for every flight recorded from this step on, and compressed
Rewind-to-Launch saves, without touching a single file an earlier build wrote.*

**Status:** DESIGN, awaiting owner review (todo `RECORDER-FORMAT-STEP`). No production code
yet. Code citations are `path:line` in the tree this document was written against (main at
1dddb9ef2, 1.0.4 unreleased); `v1.0.3` was checked where the downgrade story depends on it.

**Settled before review (owner rulings, 2026-12-01):**

- R1. "We have to be backwards compatible and old recordings are immutable." No existing
  recording is ever converted or rewritten into the new layout, not opt-in, not one time; it
  stays readable by every later build.
- R2. An older Parsek build hides (keeps inert, never deletes) missions recorded in the new
  trajectory layout; they come back when the player updates.
- R3. New Rewind-to-Launch saves are compressed. Existing plain ones stay as they are and keep
  working (never rewritten). An older Parsek build cannot rewind to a launch saved after the
  update; that is accepted.
- R4. The 14-day hold on replaced recording copies (GC-15) stays exactly as it is: no
  shortening, no size cap. Retention is out of scope.
- R5. Recording fewer points for spinning vessels is a later, separate step (new recordings
  only, tolerance 0.25 m and 0.5 degree, proven by a lane first). This design stays lossless.

---

## 1. What the player gets (rules first)

1. **A flight recorded from this update on takes about a third of the disk space it took
   before** (measured on the owner's playtest save: 35.0% for the recording files, section
   12). Nothing about how it plays back changes: every recorded number comes back bit for bit.
2. **Everything recorded before the update stays exactly as it is on disk** (R1). The update
   never rewrites an old recording to make it smaller. Existing saves therefore do not shrink;
   only new flights are smaller.
3. **A save mixes old and new recordings freely.** A mission recorded before the update and one
   recorded after it load, play, Re-Fly, rewind and save side by side.
4. **Opening a save in an older Parsek build** hides every committed mission that holds a new
   recording, with the existing load notice ("1 recorded mission was made by a different Parsek
   version. It is kept unchanged in this save but not loaded."); the mission is written back
   unchanged on every save and comes back after updating (R2). Missions recorded entirely
   before the update stay fully usable in the older build.
   **Exception, flagged (section 9.1, question Q1):** an unfinished flight inside a save made
   mid-flight by the new build is not kept by an older build; that is today's rule for any
   Parsek version difference, and the older build cannot be changed.
5. **New Rewind-to-Launch saves are about a tenth of their old size** (10.7% measured on the
   largest one, 1,350,819 -> 145,180 bytes). Older Rewind-to-Launch saves stay plain and keep
   working (R3). An older Parsek build shows the Rewind button of a launch saved after the
   update greyed out; in practice the whole mission is already hidden there (rule 4).
6. **A damaged new-layout file is detected, never half-read.** Each new file carries a
   checksum; a file that fails it is treated like any other unreadable recording file today.

## 2. Scope and non-goals

In scope:

- A second trajectory sidecar layout (`.prec`, PSK0 format version 2) used for every recording
  created by the new build, and the rules that keep each recording in the layout it was born
  in.
- A compressed container for new Rewind-to-Launch saves (`Parsek/Saves/parsek_rw_*`).

Non-goals:

- **Lossless only.** No sample is dropped, rounded or re-timed. The later point-thinning step
  for spinning vessels (R5) is a separate tested step; the new layout assumes no sampling
  density (section 5.6) so that step needs no layout change.
- **Old files untouched** (R1): no converter, no background re-encode, no "compact my save"
  action.
- **Snapshot sidecars unchanged.** `_vessel.craft` / `_ghost.craft` are already Deflate + CRC32
  (PSN0, `Source/Parsek/Recording/SnapshotSidecarCodec.cs:33-45`, `:187-210`).
- **Retention unchanged** (R4): the `_versions/` hold, its quarantine and the collector rules
  are not touched.
- **Rewind-to-Separation quicksaves** (`Parsek/RewindPoints/<rp>.sfs`) and the career-start
  snapshot (`Parsek/Saves/parsek_career_start.sfs`) stay plain in this step (R3 names launch
  saves only; question Q2).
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

## 4. The rule that makes R1 hold: the layout follows the recording

- `Recording.RecordingFormatVersion` stops meaning "the build that last saved this" and means
  "the layout this recording is written in". It is set once, when the recording is created,
  and never changed.
- A recording created by the new build gets 2 (the field initializer, `Recording.cs:12`, and
  the three creation sites that stamp it explicitly: `ParsekFlight.RecorderSession.cs:1300`,
  `ParsekFlightPostSwitchAutoRecord.cs:1060`, `SwitchSegmentBuilder.cs:598`).
- A recording loaded from a save keeps the number the save gives it (1 or 2).
- Every write of a recording, for any reason, writes its own layout: v1 recordings are written
  by today's v1 writer, byte for byte as today; v2 recordings by the v2 writer.
- A recording derived from another one inherits its layout (item 7 above): an optimizer split,
  a Re-Fly HEAD/TIP split, a session merge, a deep clone.
- Two recordings of different layouts are never merged into one (section 7, question Q3).

Why rewriting a v1 recording for its own reasons does not break R1: the paths that rewrite a
recording today (the optimizer's split, the Re-Fly splitter, the quickload-resume trim, the
merge of a session, the hydration repairs) keep doing exactly what they do today in exactly the
v1 encoding today's build uses. No recorded value is re-encoded into another layout, and the
point rows a cut keeps are byte-identical to the rows it read. R1 forbids a layout conversion;
it does not freeze a recording against the player's own Re-Fly or against the commit-time
optimizer, which have always rewritten files and keep the replaced file in `_versions/` (R4,
unchanged).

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
| +2 | 4 | uncompressedLength | body length, 0 < n <= 256 MiB |
| +6 | 4 | compressedLength | must equal the bytes left in the file, exactly |
| +10 | 4 | crc32 | CRC-32 (IEEE 802.3, the PSN0 table, `SnapshotSidecarCodec.cs:414-432`) of the uncompressed body |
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
varies in a field simply carries that column.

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

**One Deflate stream per file, one CRC-32 over the whole uncompressed body.** Per-list
blocks, each with its own CRC, measured 35.8% (heads) and 45.2% (versions) against 35.0% and
42.1%: they would only let a reader skip a damaged list, and a recording with one list
missing is not playable anyway (section 9, scenario h). The 256 MiB cap is about 1,000 times
the largest measured file (274,604 bytes uncompressed v1 in `_versions/`); the writer refuses
a larger body with an Error and keeps the previous file, the reader rejects one
(`body-too-large`).

Integrity checks, in read order, each a distinct reason on the existing
`trajectory-payload-invalid: <reason>` / sidecar-failure path:
`header-flags-unknown`, `codec-unsupported`, `length-mismatch` (compressedLength versus bytes
left), `body-too-large`, `inflate-failed`, `inflated-length-mismatch`, `crc-mismatch`, then
the structural parse (`truncated-body`, `trailing-bytes`, the existing bounded-count checks,
`ReadBoundedCount`, `:520-538`).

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
only when the reader can rebuild it exactly.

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
adjacent duplicates dropped with the copied dedupe. The writer sets bit 1 only when bit 0 is
clear, at least one section is Relative, `RB(sections)` is non-empty, and `RB(sections)` equals
`L` element by element under `PointBitsEqual`; `L` is then written with count 0, `O` is written
as usual.

**Reader:** bit 0 -> rule A rebuild; bit 1 -> `rec.Points = RB(sections)`; both set, bit 1 with
no Relative section, or an empty rebuild -> `header-flags-invalid` (a correct writer cannot
produce it; the CRC already passed, so this is a writer defect, rejected rather than guessed).

**Mismatch handling:** the writer never guesses. If any point differs, bit 1 stays clear and `L`
is stored. A false negative costs bytes, never data. Measured: rule B applied to 6 of the 30
heads (all 6 with a Relative section), 1,421 flat points not stored.

After either rebuild the reader runs the same heal and `DropNonMonotonicTrajectoryPoints` steps
the v1 branch runs (`TrajectorySidecarBinary.cs:326-376`), so playback cannot tell which layout a
recording came from.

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
| Checksum | CRC-32 of the body | none (v1): a flip that parses is read as data |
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
  layout for life: it is written back in its own layout, never upgraded (owner ruling
  2026-12-01, old recordings are immutable)." Section 1's table gains a note that
  `recordingFormatVersion` is the recording's own layout. The amendment ships in the same PR as
  the bump.
- **Golden folder:** `Source/Parsek.Tests/Fixtures/FormatGolden/v2/`, written once by a new
  `FormatGoldenV2GeneratorTests.WriteV2` (`PARSEK_WRITE_FORMAT_GOLDEN=v2`): the v1 golden save
  loaded and saved by the new build, plus one new committed tree recorded through the
  generators (a Relative section, so rule B fires, and a section-authoritative recording, so rule
  A fires). It is the mixed-layout save. `formats.txt` names `recording-format=2` and
  `trajectory-binary=2`; `checksums.txt` gains its lines, older lines untouched. The `v1` folder
  stays frozen and must keep loading (`FormatGoldenV1Tests`).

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
in its own layout). Today's `SidecarStampsAgreeWithMetadata` accepts "metadata Current,
sidecar Upgradable" (`RecordingSidecarStore.cs:551-560`); under the new rule it requires
equality, because accepting a v1 file under a v2 recording would silently convert it on the
next write.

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
hides that whole old mission too.

### 6.5 All writes, no threshold

Every recording the new build creates is v2, whatever its size. A size threshold would keep
two layouts alive for new recordings (two writers to test on the hottest path), and nothing
measured argues for one: the v2 header is 13 bytes longer than v1's, and every one of the 30
measured heads came out smaller in v2 (16.9% to 54.6% of its v1 size; the smallest, 23,364
bytes, became 12,313). Decided, not an open question.

## 7. Mixed-version behaviour, path by path

| Path | What it writes | Why R1 holds |
|---|---|---|
| Save-time currency check (`AreRecordingFilesCurrentAtPaths`, `RecordingSidecarStore.cs:1084-1167`) | compares the `.prec` header with `rec.RecordingFormatVersion` and the recording's generation (was: with Current, `:1121-1126`); a v1 file under a v1 recording is current; a mismatch is `trajectory-layout-mismatch` | old files are never selected for rewrite by version alone |
| Its full-payload validation (`TryValidatePayload`, `:1139`) | v1 branch as today; v2 adds inflate + CRC | read only |
| Metadata save (`SaveExistingRecordingMetadata`, codec `:121-135`) | writes the recording's own number; the `= Current` assignment at `:124` goes | the number is never relabelled |
| Load (`codec :583-592`) | keeps the stored number after a successful classification; the `= Current` at `:592` goes | same |
| Sidecar write (`WriteTrajectorySidecar`, `:2020-2033`) | dispatches on `rec.RecordingFormatVersion`; the stamp at `:2024` goes | v1 recordings get today's writer |
| Content hashes, retained versions (`design-load-restores-the-save.md` 4.4) | hash of the raw file bytes, layout-neutral; a v2 head hashes its compressed bytes | unchanged (R4) |
| A future save-time validation cache (another thread's work; not in this tree) | must key on the file's hash and length, so a layout cannot change under a cached "valid" | interface note only |
| Readable `.txt` mirror (`WriteReadableTrajectoryMirror`, `:1850-1862`) | text from memory, `version` = the recording's own number | layout-neutral; harness readers (`samplingq`, `endingsq`) read no version |
| `.pann` cache | key includes `SourceRecordingFormatVersion` = the recording's own number | old `.pann` stay valid (3.2, item 4) |
| Route proof of source (`RouteStore.cs:2245`) | unchanged | old numbers never move, so no route pauses |
| Optimizer split (`SplitAtSection`, `RecordingOptimizer.cs:1647-1890`) | both halves keep the parent's layout (`:1882`) | a v1 recording cut stays v1, rows byte-identical |
| Optimizer merge (`CanAutoMerge`, `:26`) | new refusal: different `RecordingFormatVersion` -> no merge, Verbose `rejecting merge ... - layouts v1/v2` (next to `SplitRulesKeepApart`, `RecordingOptimizer.SplitRules.cs:108-134`) | a v2 recording's points are never folded into a v1 file and no v1 file is folded into a v2 one (question Q3) |
| Re-Fly split (`RecordingTreeSplitter` -> `SplitAtUT`) | HEAD and TIP keep the origin's layout; the provisional / fork is a new recording, v2 | the origin's samples keep their v1 bytes |
| Re-Fly provisional (`RewindInvoker.BuildProvisionalRecording`, `RewindInvoker.MarkerWrite.cs:605-627`) | new recording, v2; it copies the origin's pre-rewind anchor tail as new data | the origin's file is not written |
| Quickload-resume trim (`ParsekScenario.TrimForQuickloadResume`) | trims in place, writes in the recording's own layout on the next save | in-flight recordings only; layout kept |
| Session merge (`SessionMerger.cs:119-125`) | merged result keeps the source's layout | as today |
| Hydration repairs (`ParsekScenario.HydrationRepair.cs:809`, `:996`) | `ApplyPersistenceArtifactsFrom` copies the layout | as today |
| Analyzer INV10 (`Analyzer/Rules/Inv10CodecRoundtrip.cs:108-125`) | round-trips each recording in its own layout | extended to assert `PointBitsEqual` on both layouts |
| Fixture builder `harness/tools/build_duna_one_recorded.py` (`:475-495`, a Python PSK0 v1 walker) | must refuse a format-2 file by name | its committed inputs are v1 |
| In-game cells `RuntimeTests.cs:8432`, `:8457` | read "format == Current" | change to "a supported layout" |

## 8. Rewind-to-Launch save compression

### 8.1 Today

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
  resets the flags, deletes the temp and returns false, `:681-693`).
- Collected by `ParsekFileCollector.CollectRewindSaves` (`Source/Parsek/Recording/ParsekFileCollector.cs:1246-1266`):
  only names that start `parsek_rw_` and end `.sfs` (`IsCollectableRewindSaveName`,
  `:1237-1243`), unreferenced by any save.
- A stale root temp is swept on the first load of a session
  (`ParsekScenario.LoadExternalFiles`, `Controllers/ParsekScenario.LoadSteps.cs:224-246`:
  `parsek_rw_*.sfs` at the save root only).
- The offline analyzer's INV9 (`Analyzer/Rules/Inv9RewindPoint.cs:100-135`, `:176`, `:205-213`)
  checks existence and parses the file as a ConfigNode.
- `PreParsekBackup` copies only `persistent.sfs`, its `.loadmeta` and `Ships` /
  `Subassemblies` (`LogIO/PreParsekBackup.cs:51-53`, `:171`), and runs only for a save without
  a Parsek footprint, so it never meets a rewind save. The test-batch baseline copies the whole
  `Parsek/` directory as bytes (`InGameTests/InGameTestRunner.cs:2077`), and
  `TestCommandMemoryProbe` only sums sizes: both layout-neutral.
- KSP's own Load menu lists the save folders and the `.sfs` files at a folder's root;
  `Parsek/Saves/` is a subdirectory. That is a fact about stock behaviour this design relies on
  and has not decompiled: open point P1 (section 13).

### 8.2 The container: gzip

New Rewind-to-Launch saves are written as `Parsek/Saves/<name>.sfs.gz`: a standard gzip file
(RFC 1952) holding the exact bytes KSP's `SaveGame` wrote.

- Header written: `1f 8b 08 00` + mtime 0 + XFL 0 + OS 255 (10 bytes, no optional fields);
  body: one raw Deflate stream (`DeflateStream`, Optimal); trailer: CRC-32 of the plain bytes,
  then their length mod 2^32 (8 bytes).
- The reader parses the 10-byte header itself (rejects anything but `1f 8b 08` with FLG 0),
  inflates with `DeflateStream`, recomputes the CRC-32 with the shared table and compares the
  trailer's CRC and length. It does not rely on `GZipStream` checking anything, so Unity's Mono
  behaves the same as any other runtime.
- Why gzip and not a PSN0-style container: same compression, same CRC, but any tool opens it.
  A player stuck on an older build, or a developer reading a bug report, can `gunzip` the file
  to the plain `.sfs` that build reads (the base name does not change).
- Why the double extension: the old collector and the old existence check look for names ending
  `.sfs`; `.sfs.gz` ends `.gz`, so an older build never treats it as a rewind save (8.4). An
  extension starting `sfs` (`.sfsz`) is avoided on purpose: Windows' three-character extension
  match lets `*.sfs` match it.

**Versioning:** gzip carries no Parsek version; the extension names the container and the
payload is a stock KSP `.sfs`, whose shape is KSP's, not Parsek's. So no `SaveFormat` row is
added; a later change of container would use a new extension and add a row then. The policy
doc gains one sentence saying so (same PR). The rejected alternative and its cost: a
PSN0-style header with a registered `rewind-save-container` row gives a version field and loses
tool readability.

### 8.3 Write and expand sites

- **Resolver** `RecordingPaths.ResolveRewindSavePath(name)`: `<name>.sfs.gz` if it exists, else
  `<name>.sfs`, else null. `CanRewind`, `TimelineWindowUI.DoesRewindSaveExistUncached`,
  `ExecuteRewindSaveLoad` and INV9 all call it; nothing else names the extension.
- **Write** (`CaptureRewindSave`, replacing the `File.Move` at `:75`): read the root `.sfs`
  bytes, gzip them, `FileIOUtils.SafeWriteBytes` (`LogIO/FileIOUtils.cs:317-343`, temp +
  rename) to `Parsek/Saves/<name>.sfs.gz`, then delete the root `.sfs` and `.loadmeta`. Info
  `Rewind save written compressed: name=<n> raw=<bytes> stored=<bytes>`. Any exception before
  the rename: Warn `Rewind save compression failed (<type>: <msg>); kept plain` and fall back to
  today's `File.Move` of the plain file, so the launch stays rewindable on every build.
- **Expand** (`ExecuteRewindSaveLoad`, replacing the `File.Copy` at `:585`): when the resolver
  returns the `.gz`, inflate and verify it fully in memory, then write the plain bytes to the
  same root temp path today's copy uses (`BuildRewindTempSavePath`, `:791-794`); everything
  after (`PreProcessRewindSave`, `LoadGame`, temp delete) is unchanged. Info
  `Rewind save expanded: name=<n> stored=<bytes> raw=<bytes> crc=ok`. A plain file takes
  today's `File.Copy`.
- **Collector:** `IsCollectableRewindSaveName` accepts `parsek_rw_*.sfs` and
  `parsek_rw_*.sfs.gz`; the stem strips whichever suffix matched, so the reference check
  (`:1254-1256`) is unchanged.
- **Not compressed:** `CareerStartSnapshot` (`Harness/CareerStartSnapshot.cs:75-86`) and
  `RewindPointAuthor` (`Rewind/RewindPointAuthor.cs:528-534`) keep writing plain `.sfs`
  (section 2; question Q2).

### 8.4 What an older build does with a compressed rewind save (traced; R3)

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

### 8.5 Failure handling

- **Damaged or truncated `.sfs.gz`** (bad header, inflate error, CRC or length mismatch): no
  temp file is written, `ExecuteRewindSaveLoad` resets the rewind flags as its catch does today,
  logs Error `Rewind save damaged: name=<n> reason=<crc-mismatch|...>` and returns false. The
  file is not deleted (the collector deletes only unreferenced names). Today a failed load shows
  the player nothing (Error log only); question Q4 proposes one screen message.
- **Disk full on write:** `SafeWriteBytes` leaves the destination untouched and throws; the
  fallback keeps the plain file (8.3). Disk full on expand: the temp write throws, the existing
  catch deletes the partial temp, the rewind does not start.
- **Crash after the compressed write, before deleting the root `.sfs`:** the root
  `parsek_rw_*.sfs` is swept on the next session's first load (`LoadSteps.cs:224-246`), as a
  crashed rewind temp is today.
- **Crash during a rewind** leaves the root temp, swept the same way.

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
`parsek_rw_<6hex>.sfs.gz`.

**(b) That save loaded again by 1.0.3.** Trees made only of v1 recordings load as before. Trees
holding a v2 recording are held inert (6.4), one load notice, written back verbatim on every
save, files kept. The compressed rewind save of the new launch is ignored (8.4). If the save
was written while a flight recorded on the new build was in progress: section 9.1, question Q1.

**(c) A flight recorded and committed on the new build.** `FlightRecorder` builds recordings at
2; splits create children at 2 (the creation sites in section 4); the commit-time optimizer pass
splits within v2 and refuses any merge with a v1 neighbour; `SaveRecordingFiles` writes each
`.prec` through the v2 writer (staged write, `SidecarFileCommitBatch` replace, the replaced head
retained in `_versions/` per R4). Verbose per file:
`WriteBinaryTrajectoryFile: ... layout=2 raw=<bytes> stored=<bytes> flatRule=<none|A|B>`.

**(d) F5 mid-flight, then F9.** F5: `ParsekScenario.OnSave` writes the in-flight tree as
`isActive=True`, each recording in its own layout; the quicksave names their hashes. F9: an
in-session `QuickloadFlight` load keeps memory's recordings; `TryRestoreActiveTreeNode`
restores the active tree from the quicksave node; `TrimForQuickloadResume` cuts the
trajectories at the resume UT in memory; the next save writes each trimmed recording in its own
layout. A flight that started before the update and was F5-saved on the new build keeps its old
recordings at v1 and its new segments at v2.

**(e) Rewind-to-Launch from a compressed rewind save.** `CanRewind` -> resolver finds
`<name>.sfs.gz` -> button enabled. Click -> `InitiateRewind` -> `ExecuteRewindSaveLoad`:
inflate + verify in memory, write the plain bytes to the root temp `<name>.sfs`,
`PreProcessRewindSave` strips the owner and winds the clock back, `LoadGame`, temp deleted,
Space Center loads. On disk afterwards: `.sfs.gz` unchanged, no root temp. An old plain
`<name>.sfs` takes today's path unchanged.

**(f) A Re-Fly that splits an old-layout recording.** `RewindInvoker` loads the rewind point;
`BuildProvisionalRecording` creates the provisional at 2. At merge, `RecordingTreeSplitter`
cuts the origin at the rewind UT through `SplitAtUT` -> `SplitAtSection`: HEAD (the original
object) and TIP (`second`, `:1882`) both stay 1 and are written by the v1 writer; the replaced
origin file is retained in `_versions/` (R4). The fork is v2. The tree is now mixed; v1.0.3 would
hide it whole (6.4). `CanAutoMerge` already refuses HEAD + TIP (supersede guard, `:26-90`);
the layout guard would refuse a v1 + v2 pair too.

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
and sizes -> `DropFailedSidecarHydrationRecordings` (`TreeLoad.cs:196-260`) prunes the
recording from its tree for this load (its whole tree when it is the root), exactly as for an
unreadable v1 file today. What v2 changes, as a risk (R-2 below): a single flipped bit anywhere
in a v2 body fails the whole file, where in v1 it changed one value or one count.

### 9.1 The in-flight downgrade (flagged)

`LoadRecordingTrees` never holds an active or pending tree inert: it logs
`is an uncommitted flight from a different Parsek version and is not kept (only committed trees
are kept inert)` and skips the node (`InertRecordingTrees.NoteDroppedParkedNode`,
`InertRecordingTrees.cs:277-288`, called from `TreeLoad.cs:95-105`).
`TryRestoreActiveTreeNode` loads the active tree through `RecordingTree.Load`, which drops the
rejected v2 recordings and prunes references to them (`RecordingTree.cs:292-317`); if none is
left it abandons the tree (`ParsekScenario.TreeRestore.cs:216-223`, `:388-396`), otherwise it
resumes the flight without them. So a save made mid-flight on the new build and opened in
v1.0.3 loses the new-layout part of the unfinished flight once v1.0.3 saves. This is today's
rule for any version difference, and v1.0.3 cannot be changed, but it is worse than "hidden"
and outside the letter of R2 ("never deletes"). Question Q1.

## 10. Risks and tests

### 10.1 Risks

- **R-1, a v1 file relabelled or rewritten.** The three overwrites (3.2, item 2) and the
  currency check (item 3) are the only routes; each gets a test that fails if it returns.
- **R-2, error amplification.** One flipped bit loses a whole v2 recording on that load (and
  today's failure route forgets it on the next save). Mitigation inside this design: none beyond
  the hash resolve to a retained copy. A follow-up todo is proposed: keep a recording whose
  sidecar failed as inert instead of pruning it, for every layout.
- **R-3, Unity Mono Deflate.** PSN0 already uses `DeflateStream` with `CompressionLevel` in
  game, so the API exists; output size and speed under KSP's Mono are measured in the first
  lane flight, not assumed from Mono 6.8.
- **R-4, save time.** Every save validates every recording's `.prec` in full
  (`AreRecordingFilesCurrentAtPaths` -> `TryValidatePayload`); v2 adds inflate + CRC. Measured
  below: +16% decode time.
- **R-5, frozen rebuild drift.** If someone edits the frozen rule A / rule B rebuilds inside the
  codec, existing v2 files decode differently. A golden pin (the v2 folder) and a source gate on
  the frozen functions' bodies guard it.

### 10.2 Unit tests (xUnit)

- `TrajectoryColumnCodecTests`: round trip bit-exact for random lists, every predictor, every
  constant-mask combination, NaN payloads, +0/-0, infinities, denormals, n = 0, 1, 2, 3, a single
  repeated value, unsorted and repeated ut (no density assumption, R5).
- `TrajectorySidecarV2Tests`: the lossless contract of 5.5 as one cell per generator recording
  (write v1 and v2 of the same recording, read both, every list equal under `PointBitsEqual` and
  every orbit row byte-equal); rule A set exactly when v1 sets it; rule B set only when exact (a
  recording whose flat list differs from the rebuild by one clearance bit stores the list); every
  integrity reason in 5.3 produced by a crafted file; 256 MiB cap; trailing bytes.
- `RecordingLayoutKeptTests`: load a v1 tree, save three times: every `.prec` byte-identical,
  `recordingFormatVersion = 1` in every save; a new recording in the same tree is 2; a split
  of a v1 recording gives two v1 recordings; `CanAutoMerge` refuses v1 + v2.
- `SaveFormatTests`: registry pins (Current 2, one step each), Classify table 6.3,
  `SidecarStampsAgreeWithMetadata` equality.
- `RewindSaveContainerTests`: gzip round trip; `gunzip`-compatible bytes (the test decodes with
  `GZipStream` as an independent reader); resolver order; damaged-file reasons; fallback to
  plain on a write failure; collector recognises both suffixes and keeps referenced ones.
- `FormatGoldenV2Tests` + the gate: the v2 folder loads, decodes to the generator's points
  bit for bit, and the v1 folder still loads.
- INV10 extended to both layouts.

### 10.3 Mutation checks (each must turn a named test red)

1. `PointBitsEqual` always true -> rule B set on a non-equal list -> `TrajectorySidecarV2Tests` red.
2. CRC comparison removed -> the bit-flip cell red.
3. `= Current` restored in `SaveExistingRecordingMetadata` -> `RecordingLayoutKeptTests` red.
4. Currency check back to `== Current` -> byte-identity cell red (the file is rewritten).
5. Layout guard dropped from `CanAutoMerge` -> merge cell red.
6. Resolver plain-only -> compressed rewind cell red; collector `.sfs`-only -> orphan cell red.

### 10.4 Harness lanes

Every committed fixture save under `harness/fixtures/saves/` carries v1 recordings, so after the
bump every lane that loads one and records a flight is a mixed-layout lane by construction.
Named lanes and what each adds:

- `RFF-3-c1-rewind-to-launch` (owner career fixture): logContract on
  `Rewind save written compressed:` and `Rewind save expanded: ... crc=ok`; the rewind still
  restores the career (its existing gates).
- `RW-3-save-reload-takeback`, `QL-13-resumed-flight-survives-f5-f9`,
  `QL-4c-quickload-after-in-flight-save`: save / F5 / F9 / reload round trips with v2
  recordings; logContract on `Recording layouts: v1=` and zero `trajectory-invalid`.
- `RF-13R-split-merge-cold-reload`, `RF-14-rtl-refly-load-sweep`: Re-Fly split of a fixture
  (v1) recording plus a cold reload; logContract on `layouts v1/v2` only where a merge is
  attempted.
- `B1-pad-hop`: smallest fresh flight; `WriteBinaryTrajectoryFile: ... layout=2`.
- New report-only `saveParse` facet `[expectations.recordings.layout]`: counts heads by header
  version and lists any fixture `.prec` whose header changed version (must be none).
- New operator lane `DG-1-older-build-holds-new-missions`: provision the `v1.0.3` release DLL
  (`provision.py --parsek-dll`) on a save the new build produced, assert the load notice and
  `some-recordings-format-version-mismatch`, save, then re-provision the new build and assert
  the missions are back. Needs a two-DLL lane shape the harness does not have yet (open point P2).

### 10.5 Performance

Measured (Mono 6.8 in this cloud container, C# micro-benchmark over the 30 heads, mean of 20
iterations, two rounds): v1 decode 21.8 ms per full set; v2 decode (inflate + CRC + unshuffle +
predictor inverse) 25.3 ms; v2 Deflate Optimal of the 30 bodies 35.5 ms. Neither number includes
building `Recording` objects or the rule A/B rebuild. Not measured: allocations, and anything
under Unity's Mono. The PR adds a report-only xUnit perf cell (time and
`GC.GetAllocatedBytesForCurrentThread` where the runtime has it, else total memory delta) over
the v2 golden and a synthetic 100,000-point recording, and the first in-game flight reads the
save timing the run index already records.

## 11. Build order (each PR leaves main shippable)

1. **Codec, unreachable data path.** The shared `Crc32` helper (PSN0 switches to it; its golden
   bytes unchanged), the column codec, the v2 writer and reader behind a dispatch on
   `rec.RecordingFormatVersion == 2`, which no recording has yet. Unit tests, mutation checks
   1-2, perf cell. The dispatch keeps the code reachable for the IL code-facts ratchet.
2. **Layout follows the recording, at Current 1.** Remove the three `= Current` overwrites,
   compare the currency check and the stamp agreement with the recording's own number, add the
   `CanAutoMerge` layout guard, fix the two in-game cells, the Python fixture walker's refusal.
   No behaviour change while every recording is 1; tests 3-5.
3. **The bump.** Current 2, two registered steps, the v2 golden folder and generator, the
   policy amendment, INV10, CHANGELOG, the save-format paragraph of `.claude/CLAUDE.md` (recording
   format 2, PSK0 trajectory 2, the kept layout; then `AGENTS.md`), the lanes in 10.4 (except
   DG-1). This is the only PR a player notices.
4. **Rewind-to-Launch container.** Resolver, write, expand, collector, Timeline, INV9, tests,
   the `RFF-3` contract. Independent of 1-3; may land before them.
5. **DG-1** once the harness can fly two DLLs in one lane.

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

**Projected**, not measured: the same play recorded on the new build, using the playtest save's
own composition (4,391,316 bytes in `Parsek/`: heads 37.1%, `_versions/` 21.7%, rewind saves
34.7%, game state 4.6%, `.craft` and `.pann` 2.0%) and the measured ratios per kind: 1,470,668
bytes, 33.5%. Scaled to the 34 MB default-player folder the brief names, **if** it has the same
composition: about 11.4 MB. Its real composition is not known here (open point P3). An existing
folder shrinks by nothing on update (R1, R3, R4); only what is recorded afterwards is smaller,
and the old `_versions/` copies age out on their own 14-day clock (R4).

## 13. Open questions (owner)

**Q1. A save made mid-flight on the new build, opened in an older Parsek build, loses the
new-recorded part of that unfinished flight.** (9.1; committed missions are safe.)
- A. Accept and say so in the CHANGELOG entry ("open a save made during a flight in an older
  Parsek only after landing or returning to the Space Center"). Nothing to build.
- B. While a flight is unfinished, write its new recordings in the old layout and switch them
  to the new layout when the mission is committed (a one-time re-encode of a recording no older
  build ever committed). The older build then keeps the unfinished flight; costs a second code
  path at commit, the riskiest moment.
- Recommendation: A. Downgrading a mid-flight save is rare, the rule already applies to every
  version difference, and B puts a conversion inside the commit.

**Q2. Which other rewind files are compressed?**
- A. Launch saves only (R3), Re-Fly points and the career-start snapshot stay plain.
- B. Also the Re-Fly points (`Parsek/RewindPoints/`): smaller saves for players who separate
  often; an older build then cannot Re-Fly a separation saved after the update.
- C. Also the career-start snapshot: saves about 45 KB once per career; an older build loses
  Warp to game start for careers started after the update.
- Recommendation: A for this step.

**Q3. A flight that was in the air when the player updated may show as two rows** in the
Recordings table, because the part recorded before the update and the part recorded after it
are never merged into one.
- A. Accept: the split is rare (only flights in progress at the update) and both rows play.
- B. Merge them into the old recording's layout (lossless; the new part is stored the old way).
- Recommendation: A. B is lossless but writes new data into an old file's layout forever, and
  any merge into an old recording edges toward what R1 forbids.

**Q4. Rewinding to a launch whose compressed save is damaged:** today a failed rewind load
shows the player nothing.
- A. One screen message on that click ("The rewind save for this launch is damaged; it cannot
  be loaded"), as Warp to time already does for its refusals.
- B. Log only, as today.
- Recommendation: A (an event the player caused, shown once).

### Open points (engineering, not owner questions)

- P1. Confirm by decompiling `SaveGame` / the load dialog that KSP lists no subdirectory files
  (the plain and compressed rewind saves stay out of the Load menu).
- P2. A harness lane shape that provisions two Parsek DLLs in sequence (DG-1).
- P3. The composition of the 34 MB default-player folder, to turn the projection into a
  measurement.
- P4. Unity Mono's `DeflateStream` output size and speed (first lane flight, R-3).
- P5. Whether v1's section-authoritative decision (which compares with `TrajectoryPointEquals`,
  blind to clearance and flags) ever dropped a differing value from a real file: a one-off scan
  of the committed fixtures and the playtest save. v2 keeps the decision as v1 makes it either
  way (5.5); a fix, if one is needed, would be a separate change for new recordings.
