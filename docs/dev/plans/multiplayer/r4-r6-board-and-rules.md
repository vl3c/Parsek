# The board and the rules (R4, R6) - implementation plan

Status: IN PROGRESS (2026-11-14, reviewed 2026-12-22). By 2026-12-23 phase R4 is merged but for R4-07,
Sync now of R4-09 and the camera half of R4-11 (deferred); of R6, R6-01 and R6-05 are in review (#3541). Design sections covered: 6.5, 6.6, 7.8, 7.9, 7.10, 7.11, 7.12 (the scoring and display
half), 7.13, 7.14, section 8 cases 7, 10, 11, 12, 14, 19, 20, 21, 28, section 11 (board,
verification, no retakes, end date, two dates), 15.10 (checks pipeline, house rules as functions),
15.12, 15.14 (the GUI gates and the uncalled ratchet), addition A6, and the 2026-11-15 rulings on
counted parts and save marks (R6-12). Inputs captured by other slices: A1, A3. Phases: R4 "have a
race" and R6 (end date, disclosure, no retakes, notes, poll tuning).

## 1. Goal and scope

Built here:

- **R4.** In `RaceCore` (headless, model layer): the race calendar (display only) and the
  exact-second comparison of dates (extending R1-10's date-unit check; owner, 2026-11-15: dates
  compare to the exact second, replacing ruling D1's whole days); the ladder table `standard-1`; the
  ladder filter that maps the stock ids of R3E-11's milestone table onto ladder rows when the board
  is built; the claim-check pipeline with its first check ("the replay is the proof"); the board
  (holders, co-holders, shares counted in twelfths, scores, every date kept with its status) and the
  per-player records it reads, built from R3E-18's verdicts and R1-08's manifests; the holder-change
  events and their message text, appended to `SyncResult.Messages`; the window's row model. In `UI`:
  the shared table-window chrome (A6) and `SpaceRaceWindowUI` (Flight and Space Center), its
  launcher in the main window (race saves only), its hover text, the "where to see this flight"
  hover of a cell (the click comes with P3b and R3W-26), its gallery mock states and every GUI
  registration a new window trips; the Sync now button and sync status text in R1-18's Settings
  section. On R1-08's `RaceRuntime` facade: `CurrentBoard`, the SHOW setter, `KnownBodies`.
- **R6.** The tool-mark check (a tool marks every milestone its flight reaches afterwards,
  across the recordings of its tree) and the debug-completion drop (OV-34); the "no
  retakes" house rule over `SEEN` receipts and `since`; the end date (last complete standing
  stamped before it, the final board, joint winners, "after the end", "arrived late");
  disclosure marks (mods digest, difficulty digest, test tooling); the missing-parts,
  newer-version and cannot-be-watched notes; the end-of-race messages; the no-retakes
  preview the Join dialog shows; poll tuning.

Almost all of it is pure rules over plain values, so it is built and unit-tested headless
against hand-written standings, in parallel with the rest of the feature.

Not built here: capturing the facts in the player's own game (A1 reach rows and the
milestone table `RaceCore/MilestoneTable.cs`: R3E-11; A3 tool use: R3E-07 to R3E-10; the
debug-completion fact: R3E-09; test tooling: R3E-15), the standing codec (R3E-01, R3E-04),
the chain, the witness log and the receipts as files (R3E-19), `RaceSync.Run` (R3E-04), the
import (R3E-18) and its verdict type (declared by R3E-04), the driver that posts messages
(R3E-22) and the sync ticks (R3E-17), ghosts, leftovers, flags, the SHOW reader (R3W-13) and
the watch camera's lane support (R3W-26), the setup dialog (R1-14, R1-17), the manifests,
`RaceSession` and the `RaceRuntime` facade (R1-08), the race mark and gate (R1-03, R1-04),
slots (R1-09), the look table (R5-07), the site table (R2-01), the Settings section (R1-18).
Nothing here writes to the save, the ledger, or any file, except the SHOW setter (R4-10),
which writes `local.cfg` through the `RaceLocal` codec (read side R1-08, write side R1-10).

## 2. Starts after

- **Prerefactors:** P11-01, P11-02 (harness specs derive the window count; the two `ParsekUI`
  constructors share one helper) before R4-09. P12-01 and R1-03 (which registers the `RaceCore`
  module with its first file: its rule, layer, headless entry and forbidden edges; R1-01 is dropped)
  before any `RaceCore` file here. P3b (lane-qualified watch target, P3b-04) is deferred out of R0b
  and built when watching a rival flight is scheduled; the camera half of R4-11 waits with it (and
  with R3W-26), and R4-11 ships the hover half only.
- **Additions:** A1 (reach rows over the effective ledger, every row, earliest first, and
  the milestone table with covering resolution and `since`) is R3E-11; A3 (per-flight tool
  fact) is R3E-07, R3E-08, R3E-09, R3E-10. R4-03 and R6-01 read what they produce through
  the standing codec. A6 is R4-08 of this plan.
- **Other plans' artifacts:**
  - R1: `RaceCore` module, `RaceLink` and the race scenario (R1-03);
    `RaceGate.IsRaceActive` (R1-04; the window and its launcher ask it, so they are off while
    Parsek is off in the save); `RaceManifest`, `PlayerManifest`, `RaceLocal`,
    `RaceSession` and the `RaceRuntime` facade with its one static (R1-08, OV-26);
    `RaceInstallCheck`, its refusal list and the minimal `date-unit-not-second` check created
    under R4-01's name and reason (R1-10, OV-30); the Join dialog (R1-17); the Settings
    section (R1-18); the CLAUDE.md UI exception naming the Space Race window (R1-14,
    OV-42); `RaceFormat.Current` (R1-03, OV-16);
  - R2 and R5: `SiteTable` (R2-01); `RaceLookTable`, look index to UI color (R5-07, OV-41);
  - R3 export and exchange: the standing value types the codec produces (`Standing` and its
    child records, section 4 "Input shapes"; R3E-01, R3E-04), `RaceSync.Run` and
    `SyncResult` (R3E-04), the `MILESTONES` block and `MilestoneTable.cs` (R3E-11, OV-29),
    the `TOOL` children (R3E-10), the debug-completion fact (R3E-09, OV-34), the
    `DISCLOSURE` block (R3E-15), the poll (R3E-17; `RequestSyncNow` is specified there and
    lands with R4-09), the verdict `RivalStandingVerdict` (declared by R3E-04, filled by
    R3E-18), the witness first-seen times (R3E-19), the kept older
    standings (6.3, R3E-21); R3E-22's driver site posts `SyncResult.Messages` (OV-38);
    A standing's recording rows are in the standing itself (`StandingRows`, R3E-01), so the board
    is built from one whole file per player and never waits for a ghost file (R3E-18);
  - R3 rival world: the scene calls on the facade (R3W-08), the SHOW reader (R3W-13), the
    watch call, if it is ever scheduled (R3W-26).
- **Look of the window:** owner ruling 2026-12-22, the multiplayer screens must look like stock KSP.
  The setup pages are stock popups (R1-14); the Space Race window stays an IMGUI window on
  Parsek's table chrome, drawn with a skin copied from stock (R4-09).
- **Spikes:** S6 is done (2026-12-22): the skin copy of R4-09 works. S3 (the four look colors) before R4-10
  draws final colors (final since 2026-12-23, R5-07's table); S8a, S8b before R6-10 (all
  three run last, after the end-to-end race T-28); S9 is done (2026-12-23): R3E-09 has the tool
  list, and every debug completion can be observed.

## 3. What the code looks like today

Milestones and stock ids:

- The ledger keys a milestone by a body-qualified id: `GameStateRecorder.QualifyMilestoneId`
  returns `body.name + "/" + node.Id` for a node class with a `body` field and the bare id
  otherwise (`Source/Parsek/GameActions/GameStateRecorder.Handlers.cs:1882-1904`); the body field
  may be public or private (`:1913-1921`).
- Main now also files rows for a milestone kind and for each record level
  (`MilestoneKindAchieved`, `MilestoneRecordReached`). They do not reach the board:
  `IsOnceEverMilestoneRow` accepts only `MilestoneAchievement` rows and leaves out the four records
  (checked 2026-12-22).
- `GameAction` carries `RecordingId` (`Source/Parsek/GameActions/GameAction.cs:537`) and
  `MilestoneId` (`:899`). No query returns every reach row of a milestone with its date and
  flight: the nearest is `CommittedMilestoneReach.CollectRowsAtOrBefore`
  (`Source/Parsek/GameActions/CommittedMilestoneReach.cs:177`), and once-ever rows are
  told from the four repeatable records by `IsOnceEverMilestoneRow` (`:101`) and
  `MilestonesModule.IsRepeatableWorldRecordMilestone`
  (`Source/Parsek/GameActions/MilestonesModule.cs:401-407`). A1 adds the query.
- Stock node ids (decompiled `Assembly-CSharp.dll`, KSP 1.12.5, read today with `ikdasm`):
  `KSPAchievements.CelestialBodySubtree::.ctor` builds the same nodes for every body:
  `Orbit`, `Escape`, `Landing`, `Splashdown`, `Science`, `Rendezvous`, `Docking`,
  `Spacewalk`, `SurfaceEVA`, `FlagPlant`, `BaseConstruction`, `StationConstruction`,
  `CelestialBodyTransfer`, `Flight`, `Suborbit`, `Flyby`, and three `CelestialBodyReturn`
  nodes whose id is `"ReturnFrom" + ReturnFrom` (enum `FlyBy`, `Orbit`, `SubOrbit`,
  `Flight`, `Surface`; the subtree builds `FlyBy`, `Orbit` and `Surface`). So the qualified
  ids are `Mun/Flyby`, `Mun/Orbit`, `Mun/Landing`, `Mun/Splashdown`, `Mun/SurfaceEVA`,
  `Mun/FlagPlant`, `Mun/ReturnFromFlyBy`, `Mun/ReturnFromOrbit`, `Mun/ReturnFromSurface`.
  `KSPAchievements.ReachSpace::.ctor` passes `"ReachedSpace"` and the class has no `body`
  field, so its id is the bare `ReachedSpace`. `CelestialBodyOrbit.body` is public,
  `CelestialBodyLanding.body` private (both found by the lookup above).

Dates:

- `ParsekTimeFormat` reads the player's own `GameSettings.KERBIN_TIME` and gives 21600 or
  86400 seconds a day (`Source/Parsek/UI/ParsekTimeFormat.cs:19-22`); it sits in `UI/`, the
  `UI` module. Every window formats a date with `KSPUtil.PrintDateCompact(ut, true)`, which
  follows the same per-player setting (for
  example `Source/Parsek/UI/StructureListWindowUI.cs:675-678`). Neither can serve a race,
  whose calendar is the manifest's (6.6), and `RaceCore` may not name `UI`.
- `ParsekTimeFormat.FormatDuration` is a game-time formatter (`ParsekTimeFormat.cs:43-70`);
  real-time "left until the end" needs its own 24-hour formatter.

Windows:

- `StructureListWindowUI` is one concrete window with four fixed columns
  (`Source/Parsek/UI/StructureListWindowUI.cs:122-125`). Its chrome is inline: first-open
  rect (`:517-518`), resize (`:520-521`), opaque style and GUI colour reset (`:523-542`),
  `ParsekUiScale.Window` keyed by a window-id key hash (`:529-537`), position logging
  (`:543`), the camera input lock (`:545-564`), the tooltip strip and full-width Close
  (`:592-596`), resize handle and drag (`:598-599`). This is what A6 extracts.
- `ParsekWindowSet` builds every sub-window once (`Source/Parsek/UI/ParsekWindowSet.cs:28-40`)
  and hands typed getters out (`:70-81`); `ParsekUI` reaches each window only through the
  interfaces of `Source/Parsek/UI/ParsekUIWindowContracts.cs` (`IParsekUIWindows`,
  `:90-101`). Both `ParsekUI` constructors copy every window field
  (`Source/Parsek/UI/ParsekUI.cs:127-147`, `:149-169`; P11 merges them).
- The main window's launchers are drawn in `ParsekUI.DrawWindow` (`ParsekUI.cs:672`), each
  gated by a `UiSurface` key (Kerbals at `:751-767`). The sub-windows are drawn by
  `ParsekFlight.DrawFlightWindows` (`Source/Parsek/Controllers/ParsekFlight.cs:1456-1487`) and
  `ParsekKSC.DrawKscWindows` (`Source/Parsek/Controllers/ParsekKSC.cs:266-292`), both inside a
  `ParsekUiScale.BeginHost` scope. `ParsekUI.Cleanup` releases every window's lock
  (`ParsekUI.cs:1838-1862`).
- Source gates: every window draws through `ParsekUiScale.Window`
  (`Source/Parsek.Tests/ParsekUiScaleTests.cs:258-268`); the number of draw calls in each
  host is pinned (`Source/Parsek.Tests/ParsekUIWindowSetCharacterizationTests.cs:243`, 8 in
  flight; `:252`, 7 at the Space Center); the hover strip text is budgeted per window
  (`Source/Parsek.Tests/TooltipEchoBudgetTests.cs:72`, `StripWindows`).
- Seam and harness: window tokens are constants in
  `Source/Parsek/TestCommands/TestCommandUiAction.cs:307-317` with a spec table (the Route
  History row at `:657`); hlib mirrors them (`harness/lib/hlib.py:3154-3165`), the mockable
  windows (`:3258`) and the tab vocabularies (`:3521-3526`). The gallery's supported
  windows are `GuiMockCatalogue.SupportedWindows`
  (`Source/Parsek/UI/Gallery/GuiMockCatalogue.cs:31-35`), its builders are registered in
  `EnsureBuilt` (`:136-138`). 100 `windows=11` literals sit in 25 specs (grep today; P11
  removes them).
- `docs/dev/design-gui-inventory.md` holds the window index (3.0, line 373) and the screen
  message census (3.14, line 1473: 88 producers).

Messages:

- `ParsekLog.ScreenMessage` (`Source/Parsek/LogIO/ParsekLog.cs:605`) forwards to
  `TryScreenMessage` (`:615`), which tests capture through `ScreenMessageSinkForTesting`
  (`:82`). There is no count gate on producers; the census is the inventory doc.

Gates the rules must satisfy:

- Layers and headless modules: `scripts/arch/modules.toml:162-170` and `:182-187`;
  forbidden edges `:213-217` (two today; the race module registrations R1-03, R3W-02 and
  R3E-02 add the race ones in P12-01's list form).
- The uncalled-method ratchet: `[uncalledInAssembly] bound = 374`
  (`scripts/arch/facts_pins.toml:74-75`; quote the pin file, since `docs/dev/arch/README.md` still
  prints the older 491). Tooling modules (`InGameTests`, `TestCommands`) are roots, so their calls
  make a method live (`docs/dev/arch/README.md:292-296`); a method only the unit tests call counts
  as uncalled (`:513-516`).
- Static lifetimes count reassignable statics and static readonly collections mutated
  outside a static constructor (`docs/dev/arch/README.md:536-540`). This plan adds none:
  the ladder is built in a static initializer and exposed read-only; the previous board for
  messages lives on the session instance.

## 4. Tasks

### Input shapes (agreed with R3E-01, R3E-04, R3E-18)

The rules read only these values. They are the codec's own `RaceCore` value types (one
definition, no parallel view types); member names are binding, type names follow the codec.
R4 adds nothing to the wire (OV-32): `ToolsFromUT` and `ToolIds` are a view the codec
derives from R3E-10's `TOOL { kind detail ut }` children (the view lands with R6-01, its
first caller), `TestToolingUsed` is R3E-15's key `testTooling`, and `DebugCompletions` reads
R3E-09's `DISCLOSURE` rows `DEBUG_COMPLETION`. `SaveMarks` reads R3E-09's `SAVE_MARK` rows,
`Uncounted` R3E-25's `UNCOUNTED` children and `ContentDiffers` R3E-25's `contentDiffers`
key (owner rulings of 2026-11-15; R6-12 is their first reader).

```
Standing                         (one parsed, complete standing; immutable)
  string   PlayerId
  int      Seq
  DateTime ExportedRealTimeUtc   (6.5)
  int      RaceFormat
  double   FrontierUT
  IReadOnlyList<StandingRecording> Recordings
  IReadOnlyList<StandingMilestone> Milestones
  IReadOnlyDictionary<string, StandingSeen> Seen        (key: rival player id)
  StandingDisclosure Disclosure
  IReadOnlyList<StandingDebugCompletion> DebugCompletions
                            (R3E-09's save-level debug-completion fact; empty if none;
                             wire form: `DISCLOSURE` rows `DEBUG_COMPLETION { id ut
                             action }`)
  IReadOnlyList<StandingSaveMark> SaveMarks
                            (save-wide dated marks, R3E-09 and R3E-25; empty if none;
                             wire form: `DISCLOSURE` rows `SAVE_MARK { kind detail ut }`)

StandingDebugCompletion     string MilestoneId; double UT   (the row's `action` is not read)
StandingSaveMark            string Kind; string Detail; double UT
                            (Kind: `debug-progression` or `research-under-other-tree`)

StandingRecording
  string RecordingId, TreeId
  double StartUT, EndUT
  double ToolsFromUT        (derived: NaN when the recording has no TOOL child; else the
                             least `ut` of its TOOL children, R3E-10; section 9 item 4)
  IReadOnlyList<string> ToolIds   (derived: the sorted `kind`s of its TOOL children, from
                                   the fixed list of 7.12; empty if none)
  IReadOnlyList<StandingUncounted> Uncounted
                            (R3E-25's UNCOUNTED children: every part outside the counted
                             sets, or counted with changed values, on the path to this
                             recording's vessel; empty if none)

StandingUncounted  string Name; double UT; string Why   (Why: `outside` or `changed`)

StandingMilestone
  string MilestoneId        (the stock qualified id: "Mun/Landing", "ReachedSpace")
  double UT                 (exact, written "R")
  string RecordingId        ("" when the exporter found no covering flight, case 12)
  int    Since              (seq of this player's standing where this exact date first
                             appeared)

StandingSeen     int Seq; string Hash
StandingDisclosure
  string ModDigest; IReadOnlyList<(string id, string version)> Mods
  string DifficultyDigest
  IReadOnlyList<(string key, string value)> Difficulty
                            (R3E-15's `DIFFICULTY` copy: the 43 keys of R1-10's
                             `RaceDifficulty.Keys` in that order, stock difficulty settings
                             only, the stock Advanced and CommNet settings included; empty
                             for an older standing without the copy)
  bool TestToolingUsed      (key `testTooling`, R3E-15)
  string ContentDiffers     (key `contentDiffers`, R3E-25: what the player's tree and
                             counted parts differ in; "" when nothing does)

RacePlayerRecord                 (one per player, own included; built by R4-04 from the
                                  `RivalStandingVerdict` values (type R3E-04, filled by
                                  R3E-18) plus R1-08's manifests)
  string PlayerId, DisplayName; PlayerKind Kind (Human, Recorded, Ai); int Look;
  int SiteSlot; DateTime JoinedRealTimeUtc
  Standing Applied                       (own: the latest written)
  IReadOnlyList<Standing> Kept           (older complete standings kept by 6.3, by seq)
  Func<int, DateTime?> FirstSeenLocalUtc (witness; null for the own player)
  bool CheckedHere                       (false when Applied.RaceFormat is newer than
                                          RaceFormat.Current: the milestone block parsed,
                                          nothing else is promised)
  string FolderNote                      (the tamper mark of 7.15, display only; "" if none)

BoardRules                        (from RaceLink and the manifest)
  string LadderId; GameCalendar Calendar (read by RaceCalendar.TryRead); string DateUnit;
  bool NoRetakes; DateTime? EndRealTimeUtc; string ManifestModDigest;
  IReadOnlyList<(string, string)> ManifestMods; string ManifestDifficultyDigest;
  IReadOnlyList<(string key, string value)> ManifestDifficulty  (the manifest's `DIFFICULTY`)

LocalFacts                        (from the shell, once per board build)
  string LocalPlayerId; DateTime NowRealUtc; double NowUT;
  IReadOnlyCollection<string> KnownBodies
  IReadOnlyCollection<string> UncountedInstalledParts   (R6-12: installed parts outside
                                                         the race's counted sets)
```

The board's output (`RaceBoardResult`): `Present` and, once an end date is set, `Final`;
each a `RaceBoard` with per ladder milestone a `BoardRow` (holders, holder time, share each
as `RacePoints`, one `BoardCell` per player holding every entry earliest first with a
`ClaimStatus` flag set and its proof, and the index of the date that counts), per player
`RacePoints` total, held count and marks (R6-01's debug-completion mark), and for `Final`
the winners and the cut-off seq per player. `RacePoints` counts points in twelfths (one
`long`; design 7.8): at most four players can share a second and 12 divides by 2, 3 and 4,
so every share is a whole number of twelfths, nothing is rounded and "level on points" is
exact (section 9, item 13). Totals are shown with two decimals.

`ClaimStatus` flags: `Unverified`, `ToolMarked`, `SeenFirst`, `NotCheckedHere`,
`CannotWatchHere`, `AfterTheEnd`, `ArrivedLate`, `HistoryIncomplete`, `BadDate`,
`UncountedParts`, `SaveMarked` (the last two land with R6-12). A date scores when it has
none of `Unverified`, `ToolMarked`, `SeenFirst`, `BadDate`, `UncountedParts`, `SaveMarked`:
the one test of design 7.8.

### R4-01 The race calendar and the date rule

- **Change:** dates compare to the exact second of game time (owner, 2026-11-15, replacing
  ruling D1's whole days and ties split by day); the calendar only formats dates for
  display. R1-10 creates `RaceCore/RaceCalendar.cs` first, under this task's name and
  reason (OV-30, A4): `TryAcceptDateRule(dateUnit, out reason)` refuses any
  `dateUnit` other than `SECOND` with reason `date-unit-not-second` (this task adds the
  `calendar` argument); `RaceInstallCheck` calls it. The `dateUnit` key stays so a later format could
  add a unit. As built (2026-12-22): the calendar is `GameCalendar` (`Core`), so a planet
  pack's day and year travel too. `RaceCalendar.Write` makes the `calendar` value: `KERBIN`,
  `EARTH`, or the seconds of a minute, an hour, a day and a year (`60 3600 36000 15768000`);
  `TryRead` takes only what `Write` makes, and anything else is refused with
  `calendar-unknown`, by a create and by a join (both run `RaceInstallCheck`). The
  `date-unit-not-second` rule and its reason
  string stay as R1-10 wrote them (one rule, one reason). The arithmetic is specified
  here and lands with its first production caller (A1, uncalled-method ratchet), each as
  an edit to this file: `SameSecond(a, b)` (floor(a) == floor(b): two dates are the same
  when they fall in the same whole second) and `IsValidDate(ut)` (finite, not negative)
  with R4-04's board; for display only, over the calendar's own lengths,
  `DayIndex(ut, calendar)` = floor(ut / day) (day 1 is index 0) and `DayNumber` = index + 1
  with R4-07's message text; `TimeOfDay(ut, calendar, out h, out m, out s)` with R4-07's
  message text and R4-10's cells and date hover. No game type, no culture-sensitive formatting.
- **Proof:** `RaceCalendarTests`: the `calendar-unknown` refusal (R1-10's cell for
  `date-unit-not-second` stays); each arithmetic member's cells land with it: 43300.2 and
  43300.7 are the same second, 43300.9 and 43301.0 are not; day boundaries for display
  (21599.999 and 21600 are different Kerbin days, the same Earth day), day 1 at UT 0, NaN
  and negative refused, `de-DE` culture does not move anything.
- **Registers:** caller: R1-10's `RaceInstallCheck` already calls `TryAcceptDateRule` (the
  11 section's "a manifest whose dateUnit is not the supported one is refused"); the new
  refusal needs no new call. No new static.
- **Size:** S. **Depends on:** R1-08, R1-10. **PC:** no. **Risk:** low; arithmetic
  only.

### R4-02 The ladder table standard-1

Lands in R4-01's pull request (2026-12-22): two small tables with the same start.

- **As built (2026-12-22):** a join refuses an unknown ladder with the same `ladder-unknown` as a
  create. The type is `RaceLadder`, since `Ladder` is a part kind in the module scan.
- **Change:** `RaceCore/RaceLadder.cs` (`LadderMilestone`: `Id` ("Mun/Landing"), `Body`,
  `Step`, `DisplayName` ("Mun Landing"), `Points` (int), `StockIds`, `Order`;
  `RaceLadder.TryGet(ladderId, out RaceLadder)`, `RaceLadder.IsKnown`, `RaceLadder.MemberOf(stockId)`) and
  `RaceCore/LadderStandard1.cs` (the data, built once in a static initializer as a
  read-only list). Proposed numbers, tunable until the play test (13.C.1), every value in
  the one data file:

  | Step | Members (stock id after the body) | Base |
  |------|-----------------------------------|------|
  | Flyby | `Flyby` | 1 |
  | Orbit | `Orbit` | 2 |
  | Landing | `Landing`, `Splashdown` (whichever came first) | 3 |
  | Kerbal on the surface | `SurfaceEVA`, `FlagPlant` | 1 |
  | Return from orbit | `ReturnFromOrbit` | 2 |
  | Return from the surface | `ReturnFromSurface` | 4 |

  Bodies and multipliers: Mun, Minmus 1; Duna, Ike, Eve, Gilly 2; Moho, Dres, Laythe, Vall,
  Tylo, Bop, Pol 3; Eeloo 4; override Eve return from the surface multiplier 6. Jool:
  flyby, orbit, return from orbit only, multiplier 3 (section 9 item 3). Kerbin: two fixed
  rows, `ReachedSpace` 1 and `Kerbin/Orbit` 1. Left out: the Sun, `FirstLaunch`, the four
  records, and every other stock node. 89 rows, grouped by body in stock order. (R7-04 replaced the points
  and added four rows near Kerbin: design 7.9.)
- **Proof:** `LadderStandard1Tests`: ids unique; every member id is spelled as
  `QualifyMilestoneId` would produce (`Body/Node` or a bare top-level id) and is in a fixed
  list copied from the decompiled node ids of section 3; no member in two rows; points are
  positive integers; a golden table (id, points), changed on purpose only while no game can name
  the ladder: from then on a retune is a new ladder id;
  `TryGet` of an unknown id fails. The live check of the ladder against stock moved here
  from R4-13 (2026-11-15, so it flies at wave 8 instead of 18): an in-game cell
  `SpaceRace.LadderMembersExistInStock` (SPACECENTER): every member id of every ladder row
  exists in the live `ProgressTracking` tree under the qualification `QualifyMilestoneId`
  gives; hosted by RACE-9 (T-29), which this pull request joins with the `SpaceRace`
  category. The cell is the in-game caller of `IsKnown` and the data before R4-04.
- **Registers:** callers: R1-10's `RaceInstallCheck` refusal list refuses an unknown
  `ladderId` (`ladder-unknown`) through `RaceLadder.IsKnown`, added here; that call is this
  pull request's only production caller, so it lands the data and `IsKnown` only (A1).
  `TryGet` and `MemberOf` land in R4-04's pull request (R4-03's filter and the board are
  their first callers), and each `LadderMilestone` member lands with its first reader if
  `IsKnown` does not already read it (`Points`, `StockIds`, `Order` with R4-04;
  `DisplayName` with R4-07; `Body`, `Step` with R4-10); `LadderStandard1Tests` cells move
  with them.
- **Size:** S. **Depends on:** R1-08, R1-10. **PC:** yes (through RACE-9).
  **Risk:** low; a misspelt stock id would score nothing, caught by the cell above.

**As built (2026-12-23, R4-03 to R4-06).** The rules take the race's own `RaceManifest` in place of
`BoardRules` and the set of known body names in place of `LocalFacts`: `RaceBoard.Compute(ladderId,
players, knownBodies)`, reached from `RaceSync.Run` through `SyncInputs.Race` and
`SyncInputs.KnownBodies` (the host's `ParsekRaceBoot.LiveBodyNames`, null when they cannot be read:
then no row is marked). A later stage adds the argument it reads. `RacePlayerRecord` holds `PlayerId`,
`DisplayName`, `Applied` and `CheckedHere`; look, slot, kind, `Kept`, the witness and the folder note
land with their first readers (R4-10, R6-02, R6-03, R6-05). The result is one `RaceBoard`; the pair
`Present` / `Final` comes with R6-03. The driver keeps the last run's board (`RaceRuntime.Board`).
A date's flags are `BoardEntry.Marks`, a row's milestone `BoardRow.LadderRow`: the architecture map's
text scan reads `Status` and `Milestone` as types of other modules.

### R4-03 The ladder filter at board time

Lands in R4-04's pull request.

- **Change:** R3E-11 owns `RaceCore/MilestoneTable.cs` (OV-29): the 4-field
  `MilestoneReachRow`, covering resolution, `since` assignment, and every once-ever stock id
  exported in `MILESTONES` (so a ladder retune needs no new export); the lowest-recording-id
  rule for an exact duplicate (same id, same UT) is its `Build`'s tie-break. This task adds
  only the filter the board applies when it is built: `RaceCore/LadderFilter.cs`,
  `LadderFilter.Apply(standing.Milestones, ladder)` gives, per ladder row, the entries whose
  stock id `RaceLadder.TryGetRow` maps to that row, earliest first (UT, then recording id);
  entries whose id is in no row are ignored by the board and stay in the standing.
- **Proof:** in `RaceBoardTests`: `Mun/Landing` and `Mun/Splashdown` fall in one
  row; a stock id outside the ladder is ignored and the standing is not changed; a rewind
  and an earlier re-earn give two entries in the row, earliest first; the result is
  independent of the input order.
- **Registers:** caller: `RaceBoard.Compute` (R4-04); this task lands in R4-04's pull
  request so the filter has its production caller (uncalled-method ratchet).
- **Size:** S. **Depends on:** R4-02, R3E-11 (the block it filters; the tests use
  hand-written entries). **PC:** no. **Risk:** low; the VERIFY items of 7.8 (later row kept
  after an earlier re-earn; a Re-Fly that removes a flight holding a later repeat, since
  the credited flight is closed to Re-Fly, design 7.5) belong to R3E-11's tests.

### R4-04 The board: shapes, exact points and the base rule

- **Change:** `RaceCore/RacePoints.cs` (a whole number of twelfths, one `long`, design 7.8;
  `FromWhole(int)`, `Add`, `Share(int holders)` for 1 to 4 holders, refusing any other
  count, `CompareTo`, `ToDisplay()` with two decimals, invariant culture); `RaceCore/RaceBoard.cs`
  (`RaceBoard`, `BoardRow`, `BoardCell`, `BoardEntry`, `ClaimStatus`); `RaceCore/RacePlayerRecords.cs`:
  `Build(verdicts, manifests, ownStanding, kept, firstSeen)` makes one `RacePlayerRecord`
  per player (OV-37) from the `RivalStandingVerdict` values (declared by R3E-04, filled by
  R3E-18) (`Applied` = the verdict's
  standing; `CheckedHere` false for status `NewerFormat`; `FolderNote` from its marks) plus
  R1-08's player manifests (name, kind, look, slot, joined time) and the own latest
  standing; `Kept` comes from R3E-21's kept standings and `FirstSeenLocalUtc` from R3E-19's
  witness log, empty and null until those land. The base rule: per ladder row and player,
  the entries R4-03's filter gives for `Applied.Milestones`, earliest first; a `BadDate`
  entry is kept and marked; the date that counts is the earliest scoring one; the holder
  time is the earliest of the players' dates that count, compared to the exact second
  (owner, 2026-11-15); the holders are every player whose date that counts falls in that
  same second (`RaceCalendar.SameSecond`, expected almost never); each gets
  `RacePoints.FromWhole(Points).Share(holders)`. A player's score is the sum of their
  shares. Players are processed in player id order, so the result does not depend on input
  order. Rules are a fixed pipeline: claim checks (R4-05, R6-01), install notes (R4-06),
  house rules (R6-02), the end-date stage (R6-03), each a function the pipeline calls in
  order.
- **Proof:** `RaceBoardTests`: rows T1 and T6 of section 6; a milestone nobody reached has no
  holder; a player's two dates count once (the earliest); shuffled player and entry order give an
  equal board; the board for one folder is the same under either local calendar setting and either
  manifest calendar (the calendar only formats dates); `RacePointsTests`: three thirds of 1 point
  are 4 twelfths each and add to exactly 12 (1 point), display `0.33`; halves and quarters are whole
  twelfths (6 and 3); a share among 5 holders is refused; comparison is exact; each verdict status (Applied, KeptPrevious, NewerFormat, Refused) maps
  to the record as stated above, a manifest with no verdict gives a player with no dates;
  T-52's `RealLedgerBoardTests` (the career campaign's flown ledgers, firsts traded by a UT
  shift, holders and points pinned) prove the board on real milestone tables. T-30 (the board
  written as text for the harness) lands in this pull request, with the board it writes. Log:
  `[RaceBoard]` Info `Board computed: players=N rows=M held=K` once per build (Verbose when
  unchanged); T-28 RACE-6 and T-32 RACE-7 read this line in their `logContract` (OV-07).
- **Registers:** caller: `RaceSync.Run` (R3E-04), after R3E-18's import step, builds the
  records and puts `RaceBoard.Compute`'s result in `SyncResult`; the one call is added
  here as an edit to R3E-04's `RaceSync.cs`, with R4-03's filter and the calendar and
  ladder members R4-01 and R4-02 specify (A1). Members with a later first reader land with
  it: `RacePoints.ToDisplay` with R4-10; result members the board itself does not read
  with R4-07's diff or R4-10's row model. The codec's `ToolsFromUT` / `ToolIds` view is
  not derived here (R6-01 lands it). New log tag `RaceBoard`, added to R1-06's race tag list
  (OV-57) and `scripts/arch/log_tags.json` refresh, report-only.
- **Size:** M. **Depends on:** R4-01, R4-02, R4-03, R1-08, R3E-01, R3E-04, R3E-18.
  **PC:** no. **Risk:** low; the shapes are the contract with two other plans, so a
  mismatch shows as a compile error in the call.

### R4-05 The replay is the proof: claim checks and the cover check

- **Change:** `RaceCore/FlightCover.cs`, one per standing, asked for every date in
  `RaceBoard.CheckClaims` (as built: no `IClaimCheck` list; each later check is one more line of that
  stage). The rows come from another PC, so the missions' recordings are sorted once and a date is
  looked up. The check: find the recording
  the entry names in `standing.Recordings`; none, or an empty id: `Unverified` (reason
  `no-flight` / `flight-not-listed`); else any listed recording with the same `TreeId`
  whose `[StartUT - 1, EndUT + 1]` contains the date: verified; else `Unverified`
  (`not-covered`). Skipped (no mark) when the player's `CheckedHere` is false (R4-06).
- **Proof:** `RaceBoardTests`: inside the named recording; inside a sibling of the same
  tree; 0.9 s past the end (verified) and 1.1 s past (unverified); a recording of another tree
  covering the date does not verify; an empty id; a named id that is not listed (row T4); a landing
  whose flight is debris (a probe thrown at Eeloo with one piece left) is verified like any other,
  because stock gives it to any vessel of the player's, and its hover names that piece (full
  review, section 6). Board rows: an unverified earlier date holds nothing and the next scoring
  date holds.
- **Registers:** lands with its stage call in `RaceBoard.Compute` (an edit to R4-04's
  file in this pull request, A1).
- **Size:** S. **Depends on:** R4-04. **PC:** no. **Risk:** low.

### R4-06 Rows this install cannot fully read

Lands in R4-05's pull request (2026-12-22).

- **Change:** in the pipeline: a player with `CheckedHere == false` has every entry marked
  `NotCheckedHere` and the cover check skipped (its rows count as stated, 7.8); an entry
  whose ladder body is not in `LocalFacts.KnownBodies` is marked `CannotWatchHere` and
  still scores. Wording in section 9 item 7.
- **Proof:** row T8; a missing body still scores and is marked; both marks together.
- **Registers:** its stage call in `RaceBoard.Compute` lands in this pull request.
- **Size:** S. **Depends on:** R4-05. **PC:** no. **Risk:** low.

### R4-07 Holder-change events, message text and posting

- **Change:** `RaceCore/RaceMessages.cs`: `Diff(previous, next, localPlayerId, displayNames,
  calendar)` returns ordered `RaceMessage { Kind, Text, MilestoneId }`. Rules: no message when
  `previous` is null (nothing was ever shown on this PC); a row is considered
  only when the local player is a holder before or after AND a rival is a holder before or after;
  kinds `Taken` ("Bogdan took Mun Landing: day 30 beats your day 42"), `Regained` ("Mun Landing is
  yours now: day 42"), `Won` ("Mun Landing is yours: day 31 beats Bogdan's day 40"), `Shared`
  ("Bogdan matched your day 42 on Mun Landing: you share its points"), `LostShare`; at most 2
  messages, more becomes one `Summary` ("Space Race: 5 firsts changed hands - see the Space Race
  window"). Day text is `"day " + DayNumber` (invariant); when the two dates a message compares fall
  on the same race day, each also carries its time of day to the second (`day 42, 1:00:05`, hours
  without a leading zero, as design 7.8 and 7.13 write it), since dates compare to the second.
  `Shared` now means the very same second. `RaceSession` (R1-08) keeps the previous
  `RaceBoardResult` on its instance; `RaceSync.Run` (R3E-04), after R4-04's board call in each tick
  (an own export and an import share one tick), diffs against it, appends each message to
  `SyncResult.Messages` (OV-38) and logs `[RaceBoard] Holder changed: milestone=Mun/Landing
  from=<ids> to=<ids> ut=..` (Info, one per change up to 20, then a summary line).
  **Beaten while you were away** (2026-12-22, second review). With the board of the cache as the
  baseline, whatever changed while the game was closed, or arrived in the last tick before it
  closed, would never be told: at the next load the change is already in the cache. So the
  baseline is what the player was last TOLD: `local.cfg` keeps `TOLD { ROW { id ut holders } }`, the
  holders of every held row at the last tick whose messages were posted (`RaceLocal`, optional and
  additive; at most 89 short rows). It is read when the session is built and written after the
  driver has posted. The first import tick after a load, which runs at the Space Center or Tracking
  Station entry (R3E-17), diffs against it and posts through the same site; more than two changes
  read "While you were away 5 firsts changed hands - see the Space Race window". A load straight
  into a flight keeps them for the first tick after it. No `TOLD` block: the first tick writes it
  and says nothing (a newcomer, an own history that was rebuilt). It posts nothing
  itself: the driver shows `SyncResult.Messages` with `ParsekLog.ScreenMessage`, the one producer
  site R3E-22 lands and R3E-18 / R3E-20 also use.
  **As built (2026-12-23):**
  - `RaceMessages.Since(told, board, ...)` compares with `RaceTold`, the `TOLD` rows, and never with an
    earlier board. In a visit of the save `SyncMemory.Told` is the newest; `RaceSession` keeps nothing.
  - A message compares the dates the two players have NOW, so it is true whatever happened in
    between. Without a date of the other's to compare it says who holds the first: "Mun Landing is
    yours now: day 42" (M2; it may never have been theirs before, so not "again"), "Bogdan now
    holds Mun Landing: day 50" (the own date is gone, by a rewind).
  - Only a run that could take the rivals' results in tells anything (`SyncResult.ImportHold` null).
    A first whose holder has no standing on the board now is left as it was told: a folder that cannot be
    read is no withdrawal.
  - The one posting site (`RaceSyncDriver.Post`) lands here and not with R3E-22: this is the first task
    with a message. R3E-22 appends to the list.
  - A flight takes nothing of a rival in, so it posts none of these; the next Space Center does.
- **Rule:** messages only when a rival is involved (question Q2, owner, 2026-11-15); a first
  no rival had reached shows only on the board.
- **Proof:** `RaceMessagesTests`, rows M1 to M12 of section 6 (a session closed before the
  message, and one that changed while the game was closed, are told once at the next first tick and
  not at the one after), asserting the
  `SyncResult.Messages` content and the log sink for the Info lines (the posting is the
  driver's, tested by R3E's driver tests).
- **Registers:** no new screen message producer site (design-gui-inventory 3.14: a "Space
  Race" message class under the driver's one site); caller: `RaceSync.Run`'s board step,
  an edit to R3E-04's `RaceSync.cs` in this pull request (A1), with the previous-board
  field on R1-08's `RaceSession` and the `TOLD` block in its `RaceLocal` codec.
  T-28 RACE-6 and T-32 RACE-7 carry the `Holder changed: milestone=Kerbin/Orbit` line and
  the message-posted line in their `logContract` (OV-07).
- **Size:** S. **Depends on:** R4-04, R1-08, R3E-04, R3E-22. **PC:** no (the in-game sight of it
  is T-32 RACE-7). **Risk:** low; the risk is noise, bounded by the rival-involved rule and
  the cap.

### R4-08 Shared table-window chrome (A6)

- **Change:** `UI/TableWindowChrome.cs`: an instance helper holding window id key, rect,
  first-open placement callback, minimum size, resize state, input lock id, last logged
  rect, the tooltip strip, and `Draw(mainRect, title, drawBody)` that does exactly what
  `StructureListWindowUI.DrawIfOpen` and its footer do today (section 3), plus
  `ReleaseInputLock`. `StructureListWindowUI` moves onto it with no behavior change (same
  window ids, lock ids, sizes, log lines, footer order).
- **Proof:** the existing `StructureListWindowTitleTests`, `TableRowInsetAlignmentTests`,
  `ParsekUiScaleTests`, `TooltipEchoBudgetTests`, `ParsekUIWindowSetCharacterizationTests`
  and the GUI census lanes GUI-1 / GUI-3 stay green; a new `TableWindowChromeTests` for the
  pure placement and lock decisions.
- **Registers:** none new (a refactor). The helper holds only the members
  `StructureListWindowUI` calls, so each has a production caller from this pull request
  (A1); anything the Space Race window needs beyond them lands with R4-09. Update the 3.7
  paragraph of design-gui-inventory if it names the inline methods.
- **Size:** S. **Depends on:** nothing (base Parsek). **PC:** the census lanes on the
  owner's PC prove the pictures did not move (optional; the unit gates cover the code).
  **Risk:** low; source gates that grep `StructureListWindowUI.cs` for the inline calls may
  need their needle moved, which the PR shows.
- **Landed shape (2026-11-16):** the constructor takes the window id key, lock id, the two log
  names (position `StructureList` / `RouteHistory`, resize `Structure window` / `Route History
  window`), the minimum size, the first-open rect as a `Func<Rect, Rect>`, the owner-built
  `TooltipEchoBox` (so the strip height stays in the window's own file, which
  `TooltipEchoBudgetTests` reads) and the owner's Close callback. `WindowRect` backs the
  owner's `WindowRectForTesting`. The pure decisions are `NeedsFirstOpenPlacement` and
  `DecideInputLock`. The chrome names `ParsekUI`, so it joins the dependency knot (437 -> 438,
  canary re-pinned in `scripts/arch/test_archview.py`). `ParsekUI.cs` is untouched. Gates whose
  needle moved: `SharedStyleConsistencyTests.MissionLogEmpty_*` (the body in
  `StructureListWindowUI.DrawWindowBody`, the strip / Close order in the chrome's `DrawWindow`)
  and `PickerWindowLayoutTests` (`DrawWindowBody`).

### R4-09 The Space Race window: skeleton and registration

**Replaced 2026-12-29 (owner): this window looks like every other Parsek window; `StockSkin` is gone.** Until then: owner ruling, 2026-12-22: the
multiplayer screens must look like stock KSP, and so must this window. How: it stays an IMGUI window on `TableWindowChrome`, drawn with a skin copied from stock. A
stock popup would hold about 450 live text objects, jump to the top at every sync, carry no hover
text and be unreadable for the automated tests, and this window's hover carries every reason why a
date scores or not. Parsek's other windows keep the plain skin.

- **The skin:** `UI/StockSkin.cs` builds one `GUISkin` from `HighLogic.UISkin` (window, button, box,
  toggle, text field, label, scroll bars): each `UIStyleState.background` is a `Sprite`, copied to a
  texture the way `ParsekUI.MakeOpaqueCopy` does, with the sprite's border. `SpaceRaceWindowUI` sets
  `GUI.skin` before the window call and puts the old one back after it, on every way out.
  Parsek's windows take their own style from a cached one, not from `GUI.skin`, so
  `TableWindowChrome.Draw` and `LogTableWindowFrame.Draw` take an optional window style. When a
  sprite does not copy the window uses `HighLogic.Skin`, stock's older IMGUI skin, whole.
  **Proven by spike S6** (2026-12-22): the whole copy takes 6 to 10 ms and 0.19 MB, so it is made
  at the window's first use in a scene and freed with the scene. The switch (toggle) comes FIRST in this task, because it is the
  one style that came out wrong: far too big, over its own text, and it looks off when it is on. Look at
  long lines too: the sample text was cut at its right edge, in the copied skin and in the skin Parsek's
  windows use today.

- **Change:** `UI/SpaceRaceWindowUI.cs` on `TableWindowChrome`: title `Parsek - Space Race`,
  window id key `ParsekSpaceRace`, lock id `Parsek_SpaceRaceWindow`, first-open 760 x 420,
  minimum 480 x 200, Flight and Space Center only, not the Tracking Station (owner,
  2026-11-15). Body: the game name line (owner, 2026-11-15: the creator names the game),
  which reads "<name> - Test game" when the manifest says `testGame = True` (R1-23; design
  7.2 and 7.12, owner ruling 2026-11-15: every player of a test game sees it named as one,
  the words after the race name), and an empty table
  (milestone column, one column per player, points column) with the empty-state row "No
  milestone reached yet." Registration, every site in one change: `ISpaceRaceWindow` in
  `ParsekUIWindowContracts.cs` and in `IParsekUIWindows`; the field, constructor line and
  getter in `ParsekWindowSet`; `ParsekUI` draw method `DrawSpaceRaceWindowIfOpen`, its
  `Cleanup` lock release, and an entry in the
  Esc-close list (`ParsekWindowSet.BuildEscClosableSubWindows`; the Y key hides it with the main
  window), a `Space Race` launcher (hover "Who holds each first, and
  the points.", under 62 characters) drawn only when `RaceGate.IsRaceActive` and the
  `RaceRuntime` facade is present, in both complexity modes, with no `UiSurface` key
  (15.14); the draw call in `ParsekFlight.DrawFlightWindows` and `ParsekKSC.DrawKscWindows`;
  the seam token `spacerace` in `TestCommandUiAction` (spec row, Flight and Space Center),
  its handle in `ParsekTestCommandAddon.UiAction.cs`, a refusal `window-race-only` for
  `op=open` when no race is active; hlib `UIACTION_WINDOW_VALUES` and its reason table if one
  mirrors refusals. The window reads its data only through the facade and the row model;
  it names no store. This task adds `RaceRuntime.CurrentBoard` (the last `SyncResult`'s
  board, players and rules) on R1-08's facade, its first caller (OV-39). In R1-18's
  Multiplayer section of Settings it adds a `Sync now` button and the sync status text
  (the last `SyncResult.Status` of R3E-16: offline, exporting n, "receiving 120 of 900 files", the
  "waiting: ..." states of a held export, so that a pause never reads as "up to date", up to
  date, and R3E-20's two pauses, "written from two computers" and "this save is a copy of ...", which
  Sync now ends), read through
  the facade beside `CurrentBoard` (OV-40). The button is `RequestSyncNow()`'s first
  production caller, so this task adds that member (and its `SyncNow` tick) to R3E-17's
  driver file as an edit in this pull request (A1); R3E-17 specifies it.
- **Proof:** `ParsekUIWindowSetCharacterizationTests` (window count; draw calls one more than
  today's 8 and 7: recount when the task starts), `GuiCensusApplierSourceGateTests` row,
  `TestCommandUiActionTests` token cases, `GuiCensusSeamVerbTests` (hlib mirror),
  `TooltipEchoBudgetTests` (new strip row, two lines at 760 px, and the main window launcher),
  `ParsekUiScaleTests` (automatic), a launcher-gate test (absent in a single-player save, present
  in a race save) with the facade faked; a header test for the "Test game" words with the facade
  faked; `TooltipEchoBudgetTests` for the `Sync now` hover; a status-text test per
  `SyncResult.Status` value; a test that the button calls `RequestSyncNow` once; `StockSkinTests` over
  a fake `UISkinDef` (every style filled, a missing sprite falls back whole, `GUI.skin` put back
  after an exception in the body). Log: `UI` Verbose
  `Space Race window toggled: open|closed` and `Sync now requested`.
- **Registers:** design-gui-inventory 3.0 (new row), a new section for the window, 3.1
  (the launcher), the Settings section (the button and the status line), 3.12 / 3.14
  untouched; check that R1-14's `.claude/CLAUDE.md` UI exception names the Space Race
  window (R1-14 owns the edit, OV-42); CHANGELOG entry "Space Race window" (inert outside
  race saves); the lane catalog only if a spec changes.
- **Size:** M. **Depends on:** R4-04, R4-08, P11-01, P11-02, R1-04, R1-08, R1-14, R1-18, R3E-17,
  R1-23. Built right after MS-1d, with R4-10 (2026-12-22). **PC:** the window drawn and read
  through `UiAction op=open` / `op=state` on RACE-9 and RACE-10 (R4-13) and the census (R4-12); the
  look is on the one owner list. **Risk:** medium; many registration sites, each with a gate that
  names the miss.

  **As built (2026-12-23, with R4-10):**
  - The switch: stock's dialogs take its box and check mark from the prefab `UITogglePrefab`
    (decompiled `DialogGUIToggle.Create`), not from `UISkin.toggle`, which holds only the hover and
    pressed swaps. `StockSkin` puts one picture per state together from those two.
  - `RaceRuntime.Board` was there already (R4-04); no `CurrentBoard`.
  - `Sync now` and the status text came later, on branch `mp/r6-04-notes`: `RaceSyncReport` is what `RaceSyncDriver`
    tells of its last run, `RaceSettingsText.Sync` the line. `RequestSyncNow` begins a poll when nothing is at work;
    there is no `TickKind.SyncNow`. R3E-20's two pauses get their rows in `RaceSettingsText.Waits`, and end by a hook on
    `RequestSyncNow`.
  - A race without a board says why in one line: its ladder or file cannot be read, or no scene has
    worked one out yet.
  - The board is `SyncMemory.Board`, kept by the host for as long as the game stays in the save
    (`ParsekRaceBoot.StartSync`): a flight shows the one of the scene before it, and works out a new one
    when its own flight is committed (R3E-17).

### R4-10 The row model and the drawn board

- **Change:** `RaceCore/RaceBoardPresentation.cs` (no text, numbers and codes only):
  `Build(RaceBoardResult, players, rules, LocalFacts, view)` gives a `SpaceRaceView`: player blocks
  (name, look index, points, held count, frontier day, last shared UTC, site slot, kind, is-local,
  show state from the facade, and the site's ground height read from R2-01's `SiteTable` row
  for that slot, design 7.13's header), ladder rows grouped by body (row name, points, per player a
  `CellView`: day number of the date that counts, or of the earliest date when none counts, its UT,
  `ShowTimeOfDay` (true when another player's shown date in the same row falls on the same race day,
  design 7.13), count of other dates, holder or co-holder, the status flags, the watch target
  `(playerId, recordingId, ut)`), and the chronological list (every entry of every player by UT,
  then player id). `UI/SpaceRaceText.cs` (pure, invariant): `day 31`, the hover sentences per flag
  (unverified, flown with a tool, seen first with its proof, not checked here, cannot be watched
  here, after the end, arrived late, history incomplete, co-holders and their share, every date of
  the cell), the cell text `day 31`, or `day 31, 2:14:05` when `ShowTimeOfDay` is set, the date
  hover, which always gives the time of day to the second (`day 31, 3:12:05 (a race day is 6
  hours)`), a real-time duration formatter (24-hour days). The window draws: holder cell in the
  look's color, co-holder cells in the same color dimmed, a non-scoring date in the house muted grey
  with a one-character mark (`?` unverified, `!` tool, `s` seen first, `~` not checked here) and
  `+N` for more dates, every meaning in the hover; the points column; the header with the race
  name (followed by "Test game" in a test game, "<name> - Test game", R4-09) and the player
  blocks (the site line reads "space center 3, 520 m"; the time left or "final" and the disclosure marks
  join the header in R6-07); a two-button view switch `By milestone` / `By date`. Colors come from
  R5-07's `RaceLookTable` (look index to UI color, OV-41).
  The line with the view switch ends "41 firsts open": the ladder rows nobody holds, so a player who
  holds nothing sees what is left. "Shared 5 minutes ago" is in the hover of the player's name, which
  keeps the header to four lines.
  Each rival's player block carries a show / hide toggle; this task adds the SHOW setter on R1-08's
  facade, its first caller (OV-39): it writes the rival's entry of `RaceLocal`'s `SHOW` block
  (R1-08's codec key, OV-27) to `local.cfg` through the `RaceLocal` writer (R1-10); R3W-13's reader
  applies it at the next scene.
- **Proof:** `RaceBoardPresentationTests` (grouping, cell choice, chronological order, the watch
  target, the count of open firsts, the show state, `ShowTimeOfDay` set on both cells when two
  players' dates in a row fall on one race day and on neither when they do not, under both
  calendars), `SpaceRaceTextTests` (every sentence under `de-DE`), the `TooltipEchoBudgetTests`
  direct assertions for the longest built sentences; a setter test over R1-08's in-memory
  `IRaceFolder` (hide then show round-trips `SHOW` through the codec). Log: `UI` Verbose `Rival
  shown: player=.. shown=..`.
- **Registers:** caller: `SpaceRaceWindowUI`. hlib `UIACTION_WINDOW_TABS` gains
  `spacerace: ("milestones", "dates")` with the C# tab handling, so a census can photograph
  both views.
- **Size:** M. **Depends on:** R4-09, R4-05, R4-06, R5-07, R1-10, R2-01. **PC:** the census
  (R4-12) and `op=state` rows on RACE-9 (R4-13); the look is on the owner list. **Risk:** medium;
  the hover corpus is the window's main surface and must stay in budget.

  **As built (2026-12-23, with R4-09):**
  - The heading of each body is a line of its own; a first of no body (`ReachedSpace`) is listed under
    the home world.
  - `RaceCore/RaceDate.cs` holds the day and time of day; a date no game reaches shows `day ?`.
  - The stock site reads `KSC`, not `site 0`. Marks built: `?`, `~`, `*` (cannot be watched here); the
    others join with their checks.
  - Only the rows in view are drawn, because a list by date can hold thousands.
  - `RaceShow` (pure, the `SHOW` block) and `RacePlayerSettings.TrySetShown` write the choice;
    `RaceRuntime.IsRivalShown` answers it, for this window and for R3W-13. The log line is `[Race]` Info
    `Rival shown: player=.. shown=..`: a player's choice, not a draw detail.
  - The watch target joins `RaceDateView` with R4-11, its first reader.

### R4-11 Click to watch

- **Change:** `RaceCore/WatchCellDecision.cs` (pure): from the cell's target, the scene, whether
  the facade reports the ghost live, and `NowUT`: `Watch`, `FliesLater(dayNumber)`,
  `FlewBefore(dayNumber)` ("Rewind, or rewatch one of your flights from day 30, to see it"; full
  review F15: a Mission Rewatch of an own flight of that day draws the rival's ghost too),
  `NotInThisScene` (the Space Center shows no rival ghosts in the first build, owner, 2026-11-15;
  rival buildings show there), `CannotWatchHere`. Every outcome is a hover sentence and nothing
  else: the cell is not a click target and there is no stub (2026-12-22, PC review: a click that
  answers "not available" is worse than none). `Watch` reads "Flying now: look for it on the map".
  The camera half waits with P3b, which is deferred out of R0b and built when watching a rival
  flight is scheduled (with R3W-26, which brings the click and `TryWatchRivalFlight`, and R5-06);
  the first race build has no Watch camera for rivals.
- **Proof:** `WatchCellDecisionTests` (truth table over scene x live x past / future) and the
  sentences' budget in `TooltipEchoBudgetTests`. The camera half, when
  scheduled, adds an in-game cell that asserts the watch target id through `UiAction
  op=state`; its feel is on the one owner list.
- **Registers:** none new.
- **Size:** S. **Depends on:** R4-10; camera half: P3b-04, R3W-26. **PC:** yes, in flight,
  for the camera half when it is scheduled. **Risk:** medium for the camera half (the
  watch code is the most fragile on the path), low for the hover half.

  **As built (2026-12-23, the hover half):**
  - `WatchCellDecision.Decide` answers `FliesLater`, `FlyingNow`, `FlyingInFlight` (at the Space
    Center: "Flying now: in a flight, look for it on the map."), `FlewBefore` or nothing. Nothing is
    said for an own date, a rival whose flights are hidden, a date without a listed flight and a body
    this game lacks (the mark's own sentence says that).
  - Now, later and before are read from the flight's own start and end in the shared standing, not
    from a live ghost: the board needs no rival flight loaded. The day named is the day the flight
    starts, because that is where a rewind has to go.
  - The hover strip holds 248 characters. The date, the points and the marks are always said; the way
    to see the flight, the other dates and the length of a race day follow in that order as far as
    they fit. So the length of the day is now the last sentence, "A game day is 6 hours."
  - The words are made anew once a second while the window is open. The cells are in
    `RaceBoardPresentationTests`.

### R4-12 Gallery mock states and the census

- **Change:** `UI/Gallery/GuiMockSpaceRaceStates.cs`: hand-written `Standing` and
  `RacePlayerRecord` values fed through the real `RaceBoard.Compute` and
  `RaceBoardPresentation.Build` (the gallery rule), states: empty race, opening day with a
  three-way tie in one second, mid-race with every mark, final board with joint winners. A mock
  injection seam on the window (the `StructureListWindowUI` shape: capture, restore, open
  with a supplied view). `GuiMockSession.SpaceRaceWindow` token, `SupportedWindows`, hlib
  `UIACTION_MOCKABLE_WINDOWS`. A mock is allowed outside a race save (it is synthetic);
  `op=open` is not (R4-09).
- **Proof:** the gallery's unit cells (unique ids, every state builds), the
  `grep-audit-gui-mock-writeset` gate (nothing names a store or a file API), one operator
  census lane step that photographs the four states (GUI-1 or a new census spec, operator
  tier).
- **Registers:** design-gui-inventory "Pictures" line for the window; `autotest-status.md`
  if a lane is added.
- **Size:** S. **Depends on:** R4-10. **PC:** the census photographs. **Risk:** low.

  **As built (2026-12-23):** five states: no milestone yet, the opening day with three players in
  one second, a race under way with every mark built so far, the same by date, and two players with
  the same points. The final board joins with R6-03, which brings it. No capture and restore of the
  window's target: its content is the running race, so clearing the mock is enough
  (`SpaceRaceWindowUI.ShowGalleryView(null, null)`). GUI-4 photographs them after the Mission
  Profile's gallery states; it is a single-player save, where the window opens for a mock only.

### R4-13 In-game checks: the ladder against stock, the window drawn

Lands in R4-12's pull request (2026-12-22): the gallery states are what it draws.

- **Change:** `InGameTests/SpaceRaceTests.cs`, one category per scene (OV-09): category
  `SpaceRace` (SPACECENTER): the window opens, draws a mocked view and closes with its lock
  released (the ladder-against-stock cell of this category moved to R4-02 on 2026-11-15);
  category `SpaceRaceFlight` (FLIGHT): the same open, draw and close.
- **Proof:** the host lanes run them in a race save: `SpaceRace` on RACE-9 (SPACECENTER),
  `SpaceRaceFlight` on RACE-10 (FLIGHT), both landed before this task.
- **Registers:** two new categories: `python harness/tools/lane_catalog.py` regenerated
  `docs/dev/flight-profiles.md` in the same commit; T-29's host table names both (a host
  slot each); no committed spec pins them before T-29 (RACE-9) and T-35 (RACE-10).
- **Size:** S. **Depends on:** R4-02, R4-12. **PC:** yes. **Risk:** low.

  **As built (2026-12-23, not flown):** both cells are in `InGameTests/SpaceRaceInGameTests.cs`, need
  the race save, and draw the running race, each gallery state and the running race again before
  they close. `SpaceRace` is on RACE-9 (2 cells). RACE-10 has not landed, so no lane hosts
  `SpaceRaceFlight` yet; T-35's pull request takes it.

### R4-14 Harness: the board in the two-player lanes

Dropped: replaced by T-28 and T-32 (OV-07).

### R6-01 Tool marks

- **Change:** second claim check `ToolMarked` in `ClaimChecks.cs`: for an entry, take the
  `TreeId` of the recording it names; the entry is `ToolMarked` when any listed recording of
  that tree has `ToolsFromUT <= entry.UT` (so a tool in an earlier recording of the same
  flight marks it, a tool used later does not reach back). Every milestone the flight
  reaches after the tool was used is marked, also after the tool is switched off (owner,
  2026-11-15): `ToolsFromUT` is the first use and nothing clears it; the proof carries the recording
  id and tool ids. Applied also when `CheckedHere` is false if the recordings block was
  read. `ToolsFromUT` and `ToolIds` are the codec's derived view of R3E-10's `TOOL` children
  (OV-32). Debug completions (OV-34, owner decision D3: a debug tool means no score): before
  the claim checks, every entry of `Applied.Milestones` (and of the standings R6-02 / R6-03
  read) whose id and UT match an entry of the standing's `Standing.DebugCompletions`
  (R3E-09's save-level debug-completion fact, wire form `DISCLOSURE` rows
  `DEBUG_COMPLETION`, persisted through R3E-15's race facts child) is dropped from the
  board, so it holds nothing and blocks nothing, and the player is marked (a per-player
  `DebugCompleted` mark with the count, shown with the disclosure marks, R6-05). Every
  way to complete a milestone from the debug menu is seen (S9), so none is out of reach. The match is
  by id and UT alone: a cheated milestone's events do not tell it from a real one (a right click on
  Max Progression and the console's `b4d455` fire no Achieved event, a left click does), and one left
  click brings 392 rows. A mark lasts as long as
  what it marks: a rewind that keeps a cheat keeps its mark (R3E-09, R3E-15), so the board needs
  no rule of its own for it. What can still make a tool mark (2026-12-22): Parsek refuses stock's
  hack gravity switch, and the stock teleport buttons lead into the teleport test mode, which
  marks nothing because nothing from it is kept or shared; a teleport or a gravity change by
  another mod still marks. Test games (design
  7.12, owner ruling 2026-11-15): when the race manifest says `testGame = True` (R1-23), the
  check skips the `TestTooling` tool kind only: a date whose only tool is the test tooling
  counts; every other tool kind, the debug completions and every other mark apply
  unchanged. The standing still carries `testTooling` and the mark is still shown.
- **Proof:** `ClaimChecksToolTests`: row T3 and its variants (earlier recording, later
  recording, later in the same recording); a marked date holds nothing and does not keep
  points from the next player; with a later clean date that one counts; in a test game a
  date marked only by `TestTooling` counts, one marked by `TestTooling` and the cheat menu
  does not, and in a normal game a `TestTooling` date counts nothing.
  `DebugCompletionTests`: a debug-completed date is not on the board and the next player
  holds; the player carries the mark with the count; a debug completion on another
  milestone or another UT drops nothing. Log: `[RaceBoard]` Verbose `Debug completions
  dropped: player=.. count=..`.
- **Registers:** its stage call in `RaceBoard.Compute` lands in this pull request. The
  standing codec's derived `ToolsFromUT` / `ToolIds` view (specified by R3E-10) lands here
  too, as an edit to R3E's codec file, since this check is its first production caller
  (A1); its codec cells (two uses, none) move with it.
- **Size:** S. **Depends on:** R4-05, R3E-07, R3E-09, R3E-10, R1-23 (the test game key,
  read through R1-08's manifest codec). **PC:** no. **Spikes:** S9 (done).
  **Risk:** low.

- **As built** (2026-12-23, branch `mp/r6-01-tool-marks`, with R3E-10; todo id `MP-TOOL-MARKS`):
  - `RaceCore/FlightTools.cs` keeps two first uses per mission, the test tools' and any other tool's,
    and `RaceBoard.CheckClaims` asks it; there is no `ClaimChecks.cs`. Two, because in a test game the
    test tools must never hide a cheat used beside them.
  - The date's `BoardEntry.Tool` is the use that marks it, for the hover and `ListHandles kind=board`.
    In a test game a date flown with the test tools alone carries it without `ToolMarked`.
  - `RaceBoard.Compute` takes the race's `RaceManifest` in place of the ladder id.
  - **The debug completions** came with R3E-09 (branch `mp/r3e-09-debug-tools`): `RaceBoard.Enter` leaves out a
    date whose milestone and whole second a `Standing.DebugCompletions` entry of the same player names, before any
    other rule sees it. By the second, because a milestone's date is compared to the second everywhere on the board.
    `RaceBoard.DebugDrops` counts them per player for the log line.

### R6-02 No retakes

- **Change:** `RaceCore/HouseRules.cs`: `NoRetakes.Apply(board, players)` when
  `BoardRules.NoRetakes`. For player P's entry e of ladder row m: find P's standing with
  seq `e.Since` (Applied or Kept); missing: mark `HistoryIncomplete`, not blocked. Else for
  every rival R of kind `Human` in R's standing in effect (Applied, or the pre-end one on
  the final board): every entry f of R for m that passes the claim checks (blockers are
  judged by 7.8's scoring, not by their own block status: any real, clean rival flight the
  player's game had seen blocks, even one that won nothing; section 10 Q1, owner,
  2026-11-15; the claim checks include R6-12's two, so a date flown with uncounted parts or
  after a save mark never blocks) blocks e when
  `f.Since <= seen(P@e.Since, R).Seq`. A blocked entry is `SeenFirst` with the proof
  (P's seq, R's seq, R's date). Entries of a `Recorded` or `Ai` player are never blocked and
  never block (7.11, 15.10). The holder is then recomputed from the dates that still score.
  The rule is only as good as "had seen": R3E-17 imports nothing while an own flight is not shared
  yet, so `Seen` of the standing a date first appears in never holds a rival's flight that came
  after it was flown; R3E-11 keeps the first `since`, and R3E-29 brings the history back.
- **Proof:** `NoRetakesTests`, rows T2, T5, T7, T10, T11, T12, T13 of section 6; a rival
  standing with no `Seen` entry for P; a landing flown on day 25 and waiting in the merge dialog
  while the rival's day-30 landing lies in the folder (through R3E-17's driver: not blocked, the
  same flight flown after the import: blocked); a pure cycle in forged receipts cannot loop (the
  rule is not recursive).
- **Registers:** called by the pipeline when the flag is on (the stage call lands in this
  pull request); log `[RaceBoard]` Verbose
  `No retakes: blocked=N incompleteHistory=M`.
- **Size:** M. **Depends on:** R6-01, R3E-21 (the kept standings). **PC:** no.
  **Risk:** medium; it decides points from receipts, so its truth table is the review
  focus.

- **As built** (2026-12-23, branch `mp/r6-02-no-retakes`, with R6-03; todo id `MP-NO-RETAKES`):
  - `NoRetakes.Apply(players, rows)` runs inside `RaceBoard.Compute`, between the marks of the single
    dates and the award. `HistoryIncomplete` is set only where a rival has a scoring date for the milestone:
    without one there is nothing to check.
  - The proof on a blocked entry is `SeenFirst` (the rival's entry, whose own `since` is the rival's number)
    and `SeenFirstOf` (the rival's place). The player's number is the entry's own `since`.
  - `RacePlayerRecord.StandingOf(seq)` looks in the newest standing, in the one before the end and then asks
    `Kept`. The own ones are read from `own/standings`, each once in a visit of the save.
  - `Standing.Seen` (player id to highest number) comes from R3E-19's receipts. T-31's made-up races carry
    them, so the rule is proven through the driver and the import on every PC.
  - Row T12 waits for the recorded opponents.
  - The counts are part of the line `Board computed: ... seenFirst=N historyIncomplete=M`, in a race
    with the rule. Marks in the window: `s` seen first, `#` cannot be checked, `>` after the end.

### R6-03 The end date and the final board

Carries R6-04, so the pull request waits for R3E-19 too (2026-12-22).

- **Change:** `RaceCore/RaceFinal.cs`: when `EndRealTimeUtc` is set, per player the standing with
  the highest seq whose `ExportedRealTimeUtc < End` among Applied and Kept (R3E-18 fetches it from
  the shared folder when this PC never had it, R3E-21 keeps it); a player with none is
  left out of the final board. The final board runs the same pipeline over those standings (blockers
  from the pre-end standings). Winners: the players with the highest exact total, every one of them
  when level ("joint winners"; no tiebreak step, owner, 2026-11-15: with dates compared to the
  second there is nothing left to break); no winner when nobody holds anything. `IsFinal` when
  `NowRealUtc >= End`. The present board marks an entry `AfterTheEnd` when it first appears in a
  standing numbered after the player's counting one (`Since` greater than
  that standing's `Seq`; every entry of a player with no counting standing). Share numbers decide,
  not the stamps (2026-12-22): a share carries the PC's clock as it was, the numbers alone say
  which came first, so a clock that was wrong on one evening touches only that evening's shares.
- **Proof:** `RaceFinalTests`: row T9 (before and after the late standing arrives); a player who
  joined after the end; joint winners from shares in twelfths (thirds); stamps equal to the end are
  after it; a share numbered after the counting one but stamped before it (a clock put right) and
  one stamped early by a wrong clock: the numbers decide; no end date gives no final board.
- **Registers:** called by `RaceBoard.Compute` (the stage call lands in this pull
  request); log `[RaceBoard]` Info `Final board:
  winners=.. cutoffs=p_a:7,p_b:9`.
- **Size:** M. **Depends on:** R6-02, R3E-21 (the kept pre-end standing, 6.3).
  **PC:** no. **Risk:** medium; correctness rests on the importers keeping the pre-end
  standing, which R3E-21's keep rule tests.

- **As built** (2026-12-23, branch `mp/r6-02-no-retakes`):
  - `RaceFinal.Compute` is called by `RaceSync.Run` beside the present board, not by `RaceBoard.Compute`: it
    is the same `RaceBoard.Compute` over the players with a standing from before the end, each with that
    standing as the newest one. `SyncResult.Final` is null while the race goes on; `NoteAfterTheEnd` marks
    the present board.
  - `KeepRule.IsAfterEnd` says for both, and for the files that are kept, that the end itself is after the end.
  - The rivals' `BeforeEnd` and `Kept` come from the rival cache (`RivalImport.VerdictOf`). R6-04 is not in it: it needs
    R3E-19's first-seen times.
  - Log: `[RaceBoard] Final board: winners=p_a cutoffs=p_a:7,p_b:9 held Mun/Orbit=p_a@..`, when it changes.
  - The own standing counts only once it is in the shared folder (`RaceSync.LastCounted`), as the rivals see it; until
    then the one before it does.

### R6-04 Arrived late

Lands in R6-03's pull request.

- **Change:** in `RaceFinal`: an entry of a rival's pre-end standing is `ArrivedLate` when
  `FirstSeenLocalUtc(seq) > End + RaceTuning.ArrivedLateGrace` (1 hour, section 9 item 14).
  The own player never. Still counts.
- **Proof:** `RaceFinalTests` late cases: inside the grace, past it, unknown first-seen
  time (not marked).
- **Registers:** `RaceCore/RaceTuning.cs` (constants, no statics that mutate); the check
  runs inside `RaceFinal`'s stage, so it has R6-03's caller.
- **Size:** S. **Depends on:** R6-03, R3E-19 (the witness first-seen times). **PC:** no.
  **Risk:** low.

  **As built (2026-12-23, branch `mp/r6-04-notes`, todo id `MP-RACE-NOTES`):**
  - Per date, not per player: `RaceFinal.NoteShares` marks a date `ArrivedLate` when the first of the player's shares from
    before the end that hold it (from `Claim.Since` on) came more than the hour late. `WitnessLog.FirstSeen(from, to)` is that time.
    Without one there is no mark.
  - It marks both boards, the final and the present one. The mark is `<`, `arrived-late` on the command seam.
  - It depends on when a PC looked, so it is the one mark in which two boards from the same files may differ.

### R6-05 Disclosure facts

Carries R6-06 (2026-12-22).

- **Change:** `RaceCore/RaceDisclosure.cs`: per player `ModsDiffer` (digest differs from
  the manifest's) with the added and missing mod ids and versions, `DifficultyDiffers` with
  the names of the settings that differ from the manifest's `DIFFICULTY` node, both read as
  R1-10's race difficulty list (`RaceDifficulty.Keys`: forty-three stock difficulty settings named
  field by field, quickload and revert, the stock Advanced and CommNet settings included; no other
  `CustomParameterNode`, so Parsek's or another mod's settings never mark a player)
  (owner,
  2026-11-15: a player may change their own difficulty mid-game; nothing is blocked, and a
  mark next to the name says which settings changed; the values are R3E-15's `DIFFICULTY`
  copy; apart from the progression settings, which are locked, R1-21 / design 7.12, so
  they never differ from the manifest's),
  `TestToolingUsed` (R3E-15's key `testTooling`, OV-32), the count of tool-marked dates,
  and R6-01's debug-completion mark with its count (OV-34). Exposed to the row model's
  player block.
- **Proof:** `RaceDisclosureTests`: equal digests, differing lists, a version change only,
  test tooling, one and three changed difficulty settings named, a standing with no
  `DIFFICULTY` copy (digest only: the mark without names), a `ParsekSettings` value changed
  in the player's save (no mark: it is not on the list), an `AdvancedParams` value changed
  (`GKerbalLimits`: a mark naming it).
- **Registers:** called by `RaceBoardPresentation.Build` (the call lands in this pull
  request).
- **As built, mods and settings (2026-12-23, with R3E-15's first half):** `RaceDisclosure.Of(standing,
  race)` compares the standing's `MOD_LIST` and `DIFFICULTY` with the manifest's, value by value; what
  one of them does not say is no difference. The player's block carries it, the header shows `! ` before
  the name (before, because a long name is cut at its end), and the hover of the name adds `Other
  settings: reentry heat, CommNet.` and `Other mods: MechJeb2 added, FAR missing, Parsek other
  version.` within the strip's 248 characters, the rest as a count. The names of the settings are
  `UI/RaceSettingNames.cs`. Test tooling came with R3E-15's second half (`Parsek's test tools ran in this
  game.`, before the settings; the `! ` too). The debug completions came with R3E-09
  (`392 milestones from the debug menu are left out.`, the `! ` too), and a save mark from the ledger says which
  currency was cheated.
- **Size:** S. **Depends on:** R4-10, R6-01, R3E-15 (the `DISCLOSURE` block). **PC:** no.
  **Risk:** low.

### R6-06 Missing-parts, newer-version and cannot-be-watched notes

Lands in R6-05's pull request.

- **Change:** `RaceCore/RaceNotes.cs`: per player `MissingParts` = the names R3W-21 took out of
  that player's flights when it opened them, handed in through the facade (sorted, capped at 10 in
  the hover with a count; the standing carries no part list, 2026-12-22), `NewerParsek` when
  `CheckedHere` is false or a recording format is newer (R3E-18's verdict status `NewerFormat`
  reports the latter), bodies not known here. This task adds `MissingPartsOf(playerId)` and
  `KnownBodies` on R1-08's `RaceRuntime` facade, their first caller (OV-39): `RaceWorld` fills the
  first from the rival store and the second from `FlightGlobals.Bodies` once per scene, in a
  `[MethodImpl(NoInlining)]` core, and the board build reads them into `LocalFacts`.
- **Proof:** `RaceNotesTests`; the window header shows "Carol uses parts you do not have"
  and "Ana runs a newer Parsek" (text tests in `SpaceRaceTextTests`).
- **Registers:** `RaceNotes` is called by `RaceBoardPresentation.Build` and the facade
  members by the board build; both calls land in this pull request (A1).
- **Size:** S. **Depends on:** R4-10, R1-08, R3E-18, R3W-21. **PC:** no. **Risk:** low.

  **As built (2026-12-23, branch `mp/r6-04-notes`, todo id `MP-RACE-NOTES`):**
  - `RaceCore/RacePlayerNotes.cs`, made of the player's record, with two that the task did not name: the sentence for changed
    files and the one for a disagreement (R3E-19, design 7.15).
  - `RaceRuntime.MissingPartsOf` gathers in `SyncMemory` over the scenes of a visit: a scene without rivals still knows them. The window asks
    each second, since flights open one after the other.
  - No bodies: a KSP with other planets than the game's is refused when it joins (R1-20, R7-17), and a cell already has `cannot-watch`.

### R6-07 The window at the end and its header

Carries R6-08 (2026-12-22).

- **Change:** `SpaceRaceWindowUI` and the row model: header "12d 4h left" (real time) or "Final" or
  nothing; with a final board, a winner line ("Ana wins with 14.00 points", "Joint winners: Ana and
  Carol, 9.50 points each") and a two-button switch `Final board` / `Now`; disclosure marks and
  notes after each player's name with their hover; the folder note of 7.15 when set. The end date
  is typed and shown in the player's own local time and stored in UTC (R1-15 writes it), with the
  words "your time" beside it, so two players in different countries see the same moment each in
  their own clock.
  Since R7-16 a third button, "What next...", stands in that line while no stage runs, and the finished stages stand in the
  Ranking tab (design 7.10).
- **Proof:** `RaceBoardPresentationTests` and `SpaceRaceTextTests` additions; a gallery
  state for each (R4-12 builder); live, T-40's RACE-14 reads the header marks through
  `UiAction op=state` on the Space Race window.
- **Registers:** design-gui-inventory window section; tooltip budget assertions.
- **Size:** M. **Depends on:** R6-03, R6-05, R6-06. **PC:** through T-40; the look is on the
  owner list. **Risk:** low.

- **As built** (2026-12-23, branch `mp/r6-07-final-board`, with R6-08; todo id `MP-RACE-END`):
  - The view carries `End`, `Winners` (blocks of the final board; null while there is none) and `IsFinal`. The window
    opens on the final board; `Now` is not kept over scenes.
  - The time stands at the right of the game's name; the hover is the Join page's `Ends ..., your time.` It reads
    `Ended` from the end date until a run of the exchange has worked out the final board: a flight has none.
  - Open: R6-06's notes and the folder note of 7.15.

### R6-08 End-of-race messages

Lands in R6-07's pull request.

- **Change:** after the end only final results are announced (question Q3, owner, 2026-11-15).
  `RaceMessages`: when the board becomes final, one message "The race is over: Ana wins" (or joint
  winners), once and not once per session: this task adds one optional key to `local.cfg`
  (`END_SHOWN { end winners }`, the end date and the winners it named; additive, no format step), so
  it is told at the first sync after the end, however long after, and never again; the end date
  itself never changes (7.10). A later sync that changes the final board (a late standing) is
  compared with the winners named there, also in a later session: one message, "A late
  standing changed the final board: Bogdan now wins", when they changed, else "A late
  standing changed the final board". After the end, holder changes on the present board show in the
  window and send nothing.
- **Proof:** `RaceMessagesTests` end rows (shown at the first sync after the end, a week late too,
  silent in the next session; other winners found in a later session are told once).
- **Registers:** appended to `SyncResult.Messages` like R4-07's; the driver's (R3E-22)
  one producer site posts them (no new site, OV-38).
- **Size:** S. **Depends on:** R6-03, R4-07. **PC:** no. **Risk:** low.

- **As built** (2026-12-23): `RaceMessages.Since` takes the final board. What was told is the child `END { winners
  players held }` of `TOLD`, not a key of its own; the end date is not in it, for it never changes. `held` is
  the hash of who holds what: a late standing that changes nothing there is not told. A player who was on
  the final board and is missing from it now is no news. The words say "a late share", for a player does not know what
  a standing is.

### R6-09 The no-retakes preview for the Join dialog

Dropped: the design asks only that the Join dialog says so before the player commits (7.2,
7.11), and R1-17's Join page already shows that sentence when the race's `noRetakes` is set.
A list of the rows still open would need a board in the main menu, where there is no session
and no import. If the owner wants the list, it is a later task that reads the shared folder
from the Join button.

### R6-10 Poll tuning

- **Change:** `RaceCore/RacePollPolicy.cs` (pure): next poll delay from the last poll's outcome: 60
  s steady; 5 s while listed files are still arriving in the folder (what is there already is
  copied every frame, R3E-16); doubling from 60 s to 10 min while the folder is unreachable; never
  in flight. R3E-17's 60 s poll reads it instead of its constant. Numbers from S8a, S8b.
- **Proof:** `RacePollPolicyTests`; a diagnostics-line budget on a lane (the poll line
  `[RaceSync] Poll: delay=.. reason=..`, the `RaceSync` tag, OV-57, counted per minute on
  RACE-8 against the policy); the measurement with real sync clients on the owner's PC is on
  the one owner list.
- **Registers:** the call from R3E-17's poll lands in this pull request, as an edit to
  R3E-17's driver file (A1). As the last task of the plan, it also writes the warning of
  design 8, case 22 into the branch's `1.1.0` CHANGELOG section: "Do not open a race save
  with an older Parsek: it does not set up the race's space centers, and vessels at a moved
  site may be destroyed" (README rule 10). Not needed since R7-11: an older Parsek cannot open the save, and the
  CHANGELOG line of R7-11 says so.
- **Size:** S. **Depends on:** R3E-17, S8a, S8b. **PC:** yes, for the numbers.
  **Risk:** low.
- **When:** last, after S8a and S8b (wave 11), which run after the end-to-end race (T-28).
  Until then R3E-17 polls at its 60 s constant.

### R6-11 No retakes and the end date on generator-built rival folders

- **Change:** the scoring `SeenFirst` is flown live: T-56 (RACE-26) plays a no-retakes race in a test
  game (R1-23), where the test-tools mark does not stop a flight from scoring, and asserts
  B's row is marked "seen first". This task keeps the cases a flight cannot make, proven
  headless on rival folders built by T-16's `RaceFolderBuilder`: exact arithmetic for an end
  date that falls between two standings, and standings whose dates are set to the second,
  with no retakes and no flight time. The two folders are T-17's, written by its env-gated
  fixture writer and kept current by its currency test: `noretakes-seen-first` and
  `enddate-between`. This task adds no folder.
  `Source/Parsek.Tests/Race/RaceRulesFolderTests.cs`: each folder is read with the production codec
  (R3E-01), its standings become verdicts and R4-04's
  player records, and `RaceBoard.Compute` runs. Case 1 (`noretakes-seen-first`,
  `noRetakes = true`): A reaches `Kerbin/Orbit` (standing A3); B's standing B4 lists
  `Seen` A3 and an earlier date for `Kerbin/Orbit` since B4; B's date is `SeenFirst`, A
  holds, and the log shows `No retakes: blocked=1`. Case 2 (`enddate-between`, an end date
  between B's standings): the final board takes the pre-end standings, its `Final board:`
  line names the cutoffs, and a date first listed after the end is `AfterTheEnd` on the
  present board only.
- **Proof:** the tests (xUnit, headless).
- **Registers:** `harness/fixtures/race/README.md` (two rows, T-17's list); no lane, no
  catalog row.
- **Size:** S. **Depends on:** R6-02, R6-03, T-16, T-17. **PC:** no.
  **Risk:** low; the rules' truth tables are R6-02's and R6-03's, this task proves them on
  folders the production reader accepts.
- **As built (2026-12-23, branch `mp/r3e-15b-race-facts`):** the tests are a part of the import's test class
  (`RaceSyncImportTests.Rules.cs`), not a file of their own: a game joins each folder and takes it in through the
  real driver, and the board, the marks and the log lines are the driver's. `noretakes-seen-first` is
  `holder-gen2` with "No retakes" and the receipt, so Ada's orbit is in her standing 1 and Bela's in Bela's 2. The
  log says `Board computed: ... seenFirst=1`, not `blocked=1`.

### R6-12 The parts mark, the save marks and "not scoring"

Owner rulings of 2026-11-15 (design 7.8, 7.12, 7.13): a date with a part outside the
counted sets (or a counted part with changed values) on its path, or at or after a
save-wide mark, does not score and is shown at 0 points with every reason; a player whose
game differs shows "not scoring"; the header counts the installed parts that do not count.

- **Change:**
  - Two claim checks in `ClaimChecks.cs` after R6-01's: `UncountedParts`, when the
    recording the entry names lists an `Uncounted` child with `UT <= entry.UT` (the proof
    carries the names and the why); `SaveMarked`, when the standing lists a `SaveMarks` row
    with `UT <= entry.UT` (the proof carries the kind and date). Both are applied also when
    `CheckedHere` is false if the block was read. Both are in the non-scoring set, so such
    a date holds nothing and, under no retakes, blocks nothing (R6-02).
  - `RaceBoardPresentation`: the cell marks `p` (parts) and `m` (save mark); a cell failing
    several checks shows the first mark and lists every reason in its hover. The player
    block gains `NotScoring` (`Disclosure.ContentDiffers` not empty) and the header gains
    the count of `LocalFacts.UncountedInstalledParts`.
  - `SpaceRaceText`: "0 points: flown with parts outside this game's list: <names>" (owner,
    2026-11-15), "0 points: <names> with changed values", "0 points: after a save mark on
    day N (debug progression outside a flight | research under another tree)", "not
    scoring" with the content difference in its hover, and "12 installed parts do not
    count" with the first ten names and a count in its hover; all invariant.
  - This task adds `UncountedInstalledParts` on R1-08's `RaceRuntime` facade (its first
    caller, OV-39): `RaceWorld` fills it once per scene from `PartLoader.LoadedPartsList`
    through R1-22's `UncountedParts.Classify`, in the `NoInlining` core R6-06 added, and the
    board build reads it into `LocalFacts`.
  - T-16's `RaceFolderBuilder` gains the `UNCOUNTED`, `SAVE_MARK` and `contentDiffers`
    writers (an edit to T-16's file), so the cells below run on built folders.
- **Proof:** rows T15 and T16 of section 6; `ClaimChecksPartsTests`: an `outside` child before the
  date marks it, one after does not; a `changed` child marks it; a save mark before the date marks
  every later date of that player and none earlier; a marked date holds nothing and the next player
  holds; a date failing a tool and a parts check lists both. `RaceBoardPresentationTests` and
  `SpaceRaceTextTests` (every new sentence under `de-DE`, the longest in the tooltip budget). A
  gallery state with each mark (R4-12's builder). Log: `[RaceBoard]` Verbose `Parts and save marks:
  player=.. uncounted=.. saveMarked=..`.
- **Registers:** the stage calls land in `RaceBoard.Compute` and
  `RaceBoardPresentation.Build` in this pull request (A1); `TooltipEchoBudgetTests`
  assertions; design-gui-inventory's window section (the marks and the header line).
- **Note (2026-12-22):** a save mark whose cause is a ledger row (debug-menu funds, science or
  reputation) is read from that row by the exporter, so it survives a rewind exactly as the money
  does (R3E-09). This task only reads the marks.
- **Size:** S-M. **Depends on:** R4-05, R4-10, R6-01, R6-06, R3E-25, R1-19, T-16. **PC:** no.
- **Risk:** low; each check compares two dates, and the path itself is the exporter's
  (R3E-25).
- **As built (2026-12-23, branch `mp/r3e-15b-race-facts`):**
  - The checks are in `RaceBoard.CheckClaims`, beside the tool check (`ClaimChecks.cs` was never made): `UncountedParts`
    and `AfterSaveMark`. Only the earliest row of a flight, and of the save, is compared, because a file can hold
    thousands of dates and of parts; the hover alone goes through the names.
  - A cell shows every mark (`!pm`), like the marks before it.
  - `contentDiffers` lists what differs, with commas between: `tree`, `physics`, `planets`, `parts`. The writer takes it from
    what `FactCapture` marks the flights with, so the two agree, and a change of it is a new share.
  - "Not scoring" stands behind the frontier while the tree, the physics settings or the planets differ. Parts with other
    values alone do not bring it: only a flight with one of them gets 0 points, and the hover of the name says it.
  - A save mark also says so at the name ("Nothing scores from day 15 on"), because it lasts when the mod is gone. Once
    the player's game has come to that date it reads "not scoring" too (branch `mp/r3e-25-import-check`).
  - The parts of the header are those under one of the editor's tabs and under a tech node, without launch clamps
    (`RaceRuntime.UncountedInstalledParts`), with those with changed values; worked out once per session. The line is short,
    "12 parts do not count", because its column is 190 pixels wide.
  - A tool use `ContentDiffers` reads "flown with another tech tree" and the like.
  - The seam's `kind=board` names both marks (`parts:`, `save-mark:`). The gallery has them in its race under way.
  - `RaceFolderBuilder` got no writers of its own: `Says` changes a shared standing in any way a test needs.

## 5. Parallel tracks

- **Pull requests (2026-12-22):** R4-01 with R4-02; R4-04 with R4-03 and T-30; R4-05 with R4-06;
  R4-12 with R4-13; R6-03 with R6-04; R6-05 with R6-06; R6-07 with R6-08.
- **Track A, rules (RaceCore, headless):** R4-01 first (after R1-10; R3E-11
  depends on no R4 task, so nothing here lands inside R3); then R4-04 (after R3E-11 and R3E-18);
  then R4-05 and R4-07 in parallel; then R6-01; then R6-02, R6-03; R6-12 after
  R6-06 and R3E-25; R6-10 runs last, after S8.
- **Track B, window (UI):** R4-08 is merged. R4-09 needs R4-04, P11-01, P11-02, R1-14, R1-18 and
  R3E-17; then R4-10 (both right after MS-1d, with R4-05 and R4-06), then R4-11 (hover half),
  R4-12, R6-05 in parallel, then R6-07. The camera half of R4-11 waits with P3b and R3W-26.
- **Track C, folder proof:** R6-11 after R6-02, R6-03 and T-16 / T-17 (headless, no lane).
  The board's log lines ride T-28 RACE-6 and T-32 RACE-7 (OV-07).

Hot files (one task at a time):

- `RaceCore/RaceBoard.cs` (the pipeline): every rule task adds one stage call. Conflicts
  are one-line; land in the order of track A.
- `RaceCore/ClaimChecks.cs`: R4-05, R6-01, R6-12.
- `ParsekUI.cs`, `UI/ParsekWindowSet.cs`, `UI/ParsekUIWindowContracts.cs`,
  `ParsekFlight.cs`, `ParsekKSC.cs`, `TestCommands/TestCommandUiAction.cs`,
  `harness/lib/hlib.py`, `docs/dev/design-gui-inventory.md`: R4-09 (and anything else that
  adds a window or a launcher in the same period).
- `UI/SettingsWindowUI.cs`: R1-18's Multiplayer section first, then R4-09's `Sync now`
  button and status text.
- `RaceWorld/RaceRuntime.cs` (R1-08's facade): R4-09 (`CurrentBoard`), R4-10 (SHOW
  setter), R6-06
  (`MissingPartsOf` / `KnownBodies`), R6-12 (`UncountedInstalledParts`), beside R3W-08's scene
  calls.
- Other plans' files this plan edits (A1: a member lands with its first production
  caller): `RaceCalendar.cs` (R1-10; R4-01, then R4-04, R4-07, R4-10 for the arithmetic),
  `RaceInstallCheck` (R1-10; R4-02), `RaceSync.cs` (R3E-04; R4-04, R4-07), the standing
  codec file (R3E; R6-01 lands the derived `ToolsFromUT` / `ToolIds` view), R3E-17's
  driver file (R4-09 lands `RequestSyncNow`, R6-10 the poll call), `RaceSession` (R1-08;
  R4-07), T-17's fixtures (R6-11 reads them).

## 6. Tests and proof

Fixture convention for the rows below: Kerbin calendar; "day d" means UT = (d - 1) * 21600
+ 3600 unless a row says otherwise; players A (Ana), B (Bogdan), C (Carol), D (Dan), all
`Human` unless stated; `Ax` is A's standing with seq x; `Seen` lists a standing's
receipts; every entry is covered by a clean recording of its tree unless stated. Points:
`ReachedSpace` 1, `Kerbin/Orbit` 1, `Mun/Orbit` 2, `Mun/Landing` 3, `Minmus/Flyby` 1.

| Row | Case | Input | Expected (no retakes off) | Expected (no retakes on) |
|-----|------|-------|---------------------------|--------------------------|
| T1 | Same milestone, same game day, different seconds | `Kerbin/Orbit`: A UT 43300, B UT 63000 (both day 3) | A holds alone (exact second, owner 2026-11-15) | same |
| T1b | Same second | A UT 43300.2, B UT 43300.7 | A and B hold, 0.50 each | same |
| T1d | Second boundary | A UT 43300.9, B UT 43301.0 | A holds alone | same |
| T1c | The calendar does not score | A UT 50000, B UT 80000 (Earth day 1; Kerbin days 3 and 4) | A holds alone under both calendars | same |
| T2 | Rewind and an earlier re-earn | `Mun/Landing`: A [day 31 since A6, day 55 since A3], A6 Seen C2, A3 Seen none; C [day 40 since C2] | A holds with day 31, 3 points | A's day 31 "seen first" (C2 <= 2); A's 55 counts but is later; C holds with 40 |
| T2b | Improving never hurts | as T2 but A's older date is day 38 since A3 (blind) | A holds with 31 | A holds with 38 |
| T3 | Tool-marked earliest, no later clean one | `Mun/Orbit`: B [day 12, tree recording with tools from day 11]; A [day 20] | A holds; B's 12 marked, scores 0 | same |
| T3b | Tool-marked earliest and a later clean one | B [day 12 tool, day 25 clean]; A [day 20] / A [day 30] | A holds / B holds with 25 | same |
| T3c | Where the tool was | B's day 12 in recording r2; tool in r1 of the same tree starting day 10 / tool in r3 starting day 13 / tool in r2 itself from day 14 | marked / not marked / not marked | same |
| T4 | Unverified date | `Minmus/Flyby`: C [day 8, recording ""]; A [day 9] | A holds; C's 8 "unverified" | same; A had seen C's 8: not blocked |
| T4b | Cover tolerance | C's date 0.9 s after its recording's end / 1.1 s after | verified / unverified | same |
| T5 | A rival who lists two dates | `Mun/Landing`: B [day 20 since B5, day 35 since B2], B5 Seen A3; A [day 25 since A3] | B holds with 20 | B's 20 seen first; B's 35 is later than A's 25; A holds |
| T6 | Three-way tie on a 1-point milestone | `ReachedSpace`: A, B, C all day 1 (the same second), nothing else | each 1/3, 4 twelfths (shown 0.33); totals equal exactly; joint winners at the end | same |
| T7 | Late joiner | D joined last; D2 Seen A9, B7, C5; D [`Mun/Landing` day 20 since D2, `Duna/Orbit` day 300 since D2]; C [`Mun/Landing` day 40 since C2]; later A [`Duna/Orbit` day 280 since A10], A10 Seen D2 | D holds both; then A takes `Duna/Orbit` | D's 20 seen first, C holds `Mun/Landing`; D holds `Duna/Orbit`; A's 280 seen first, D keeps it |
| T8 | Standing from a newer build | A Applied raceFormat 2 (local 1), `CheckedHere` false; A [`Mun/Landing` day 31, named recording not listed]; C [day 40] | A holds, cell "not checked here"; header "Ana runs a newer Parsek" | same; A's entries never blocked when its receipts did not parse |
| T8b | Same with a readable standing | as T8 but `CheckedHere` true | A's 31 unverified; C holds | same |
| T9 | End date, late-arriving standing | End E. B8 stamped E-2d (no `Mun/Landing`), B9 stamped E-10min [day 28], B10 stamped E+1d [day 20]; A7 stamped E-1d [day 31]. Before B9 arrives: B Applied B10, Kept B8. After: B9 first seen E+1d | before: final A holds; present B holds with 20 "after the end". After: final B holds with 28, "arrived late"; B10 never on the final board | same, blockers taken from B9 and A7 |
| T10 | Only a scoring date blocks | C [`Minmus/Flyby` day 8, tool-marked] seen by A before A's day 9 | A holds | A holds (not blocked) |
| T11 | A block lasts while the claim stands | T2 with no retakes, then C's next standing drops day 40 | - | A's 31 counts again; A holds |
| T12 | Recorded opponent | R (`Recorded`) [`Mun/Landing` day 10]; A saw it, A [day 9] | A holds | A holds; R never blocked and blocks nobody |
| T13 | Missing since standing | A's entry since A4; A4 neither Applied nor Kept | normal | not blocked, cell "history incomplete" |
| T14 | Same files, same board | T2 to T9 with player order, entry order and local calendar setting permuted | identical boards | identical boards |
| T15 | Uncounted part on the path | `Mun/Landing`: B [day 12, named recording lists `UNCOUNTED` outside from day 10]; A [day 20] | A holds; B's 12 at 0 points, mark `p`, hover names the part | same; B's 12 never blocks |
| T16 | Save mark | B lists `SAVE_MARK` research-under-other-tree at day 15; B [`Mun/Orbit` day 12, `Mun/Landing` day 18]; A [`Mun/Landing` day 25] | B holds `Mun/Orbit`; A holds `Mun/Landing`; B's 18 mark `m` | same |

Messages (local player A):

| Row | Before | After | Message |
|-----|--------|-------|---------|
| M1 | A holds `Mun/Landing` day 42 | B holds day 30 | "Bogdan took Mun Landing: day 30 beats your day 42" |
| M2 | B holds day 30, A has day 42 | B's date left; A holds 42 | "Mun Landing is yours now: day 42" |
| M3 | A holds day 42 | A and B hold day 42 (the same second) | "Bogdan matched your day 42 on Mun Landing: you share its points" |
| M4 | B holds day 40 | A holds day 31 (own export) | "Mun Landing is yours: day 31 beats Bogdan's day 40" |
| M5 | B holds | C holds, A never involved | none |
| M6 | nothing ever told on this PC | any | none |
| M7 | 5 rows change for A | | one summary |
| M8 | nobody holds | A holds, no rival has a date | none |
| M9 | B holds day 30, A has 42 | B holds day 29 | none (A did not hold before or after) |
| M11 | told: A holds; the game is closed; B's day 30 arrives | first tick after the next load | the M1 text, once; the tick after it: none |
| M12 | told: A holds five rows; closed; B takes all five | first tick after the next load | "While you were away 5 firsts changed hands - see the Space Race window" |
| M10 | A holds day 42 at 2:00:00 | B holds day 42 at 1:00:05 | "Bogdan took Mun Landing: day 42, 1:00:05 beats your day 42, 2:00:00" |

Other proof:

- Unit (xUnit, headless, `Source/Parsek.Tests/Race/`): the classes named per task, a small
  test-only `BoardFixture` builder for `Standing` / `RacePlayerRecord`, every text test
  under `de-DE`; R6-11's no-retakes and end-date cases on T-16 / T-17 folders. All rule
  classes are `[Collection("Sequential")]` only where they capture `ParsekLog`.
- Source gates: the registration gates of R4-09, the tooltip budget, the UI-scale gates,
  the gallery write-set gate.
- In-game (owner's PC): R4-13 (ladder ids live, window draws in both scenes; categories
  `SpaceRace` and `SpaceRaceFlight`, hosted by T-29's RACE-9 and T-35's RACE-10), R4-11 camera
  half in flight once P3b is scheduled, R6-07 look.
- Harness (owner's PC): the census photographs of R4-12; at the end, after S8, the poll
  measurement of R6-10.
  The board's log lines (`Board computed`, `Holder changed`, the message-posted line) are
  asserted by T-28 RACE-6 and T-32 RACE-7 (OV-07); no lane is planned here.

## 7. Gates and registrations

- **Architecture map:** no new module and no file in the root of `Source/Parsek` (a new file's
  module is the folder it is created in; all files go under `RaceCore/`, `UI/`,
  `UI/Gallery/`, `InGameTests/`, plus members on R1-08's `RaceWorld/RaceRuntime.cs`).
  `RaceCore` stays headless: no game type in any file of this plan except the shell halves
  that live in `RaceWorld` (the facade members of R4-09, R4-10, R4-11; R6-06 part and body
  lists). Message posting is R3E-22's driver site, not this plan's. No `RaceCore` file names
  `UI` or a `*Store` (15.4 grep gate). The UI references only `RaceCore` and the
  `RaceRuntime` facade (15.4).
- **Uncalled-method ratchet (A1):** no task adds a production member without a production
  caller in the same pull request; a member a later task first calls lands with that task,
  as an edit to the earlier file (R4-01's arithmetic, R4-02's lookups, the codec's derived
  tool view with R6-01, `RequestSyncNow` with R4-09). Every task names its production
  caller in "Registers"; each rule stage lands with its call in `RaceBoard.Compute`; the
  pipeline is called by `RaceSync.Run` from R4-04 on (R4-03's filter lands in R4-04's pull
  request); the row model by the window; the gallery adds a second caller; R4-08's chrome
  holds only what `StructureListWindowUI` calls; each facade member lands with its first
  caller (R4-09, R4-10, R4-11 or R3W-26, R6-06; OV-39). No task lands a rule without its
  call.
- **Statics:** none new and mutable; the ladder is a static initializer's read-only list;
  the previous board lives on the `RaceSession` instance; no `*ForTesting` hooks (rules take
  their inputs as arguments).
- **Complexity gate:** keep each rule function under 45; the pipeline is a list of stage
  calls, not one method.
- **Log tags:** `RaceBoard` (new, in R1-06's race tag list, OV-57); the poll logs under
  R3E's `RaceSync`; refresh `scripts/arch/log_tags.json`.
- **Save format:** nothing here is persisted except the SHOW setter's write to
  `local.cfg`, a key R1-08's codec already carries (OV-27). R4 adds nothing to the wire
  (OV-32): `ToolsFromUT` and `ToolIds` are the codec's derived view of R3E-10's `TOOL`
  children, `TestToolingUsed` is R3E-15's `testTooling`, the debug-completion fact is
  R3E-09's, and the `UNCOUNTED`, `SAVE_MARK` and `contentDiffers` keys are R3E-25's and
  R3E-09's; their golden coverage is R3E-04's `v5` folder (OV-15).
- **GUI gates:** R4-09 list (window count, draw calls, census applier row, seam token,
  hlib mirrors, tooltip budget, UI-scale, the `Sync now` hover); R4-10 tab vocabulary;
  R4-12 gallery tables; design-gui-inventory 3.0, 3.1, the window section, the Settings
  section, 3.14 (a message class under the driver's one site, no new producer). No
  `UiSurface` key.
- **Docs:** CHANGELOG one entry (R4-09) edited by later window tasks; todo entries for the
  items of section 9 the owner leaves open; R4-09 checks that R1-14's `.claude/CLAUDE.md` UI
  exception names the window (OV-42); the lane catalog with R4-13's two categories, and
  T-29's host table naming them (OV-09); `autotest-status.md` only if R4-12 adds a census
  lane.

## 8. Risks

- **The input contract drifts.** Three plans meet in the `Standing` shape. Noticed at
  compile time (one type) and by R3E-04's codec round-trip feeding R4-04's fixtures; the
  plan's shape block is the review checklist.
- **A1 does not keep the later row after an earlier re-earn.** Then T2 is unreachable in
  play and under no retakes a player can lose a date they should keep. Noticed by R3E-11's
  own tests (7.8 VERIFY); this plan's rules are correct either way.
- **The exporter loses `since` continuity** (local race directory rebuilt, previous own
  standing unreadable): every date gets a new `since` and, under no retakes, may become
  "seen first". Noticed by a test in R3E-11: its `Build` must be fed the latest own
  standing from the mirror or, failing that, the shared folder copy.
- **Noise.** Too many messages early in a race. Bounded by the rival-involved rule and the
  cap of two; T-28 RACE-6 and T-32 RACE-7 read the log.
- **Float creep.** Avoided by counting in twelfths (design 7.8); `RacePointsTests` pin it.
- **The hover corpus outgrows the strip.** The tooltip budget gate reds the PR.
- **Stock id spelling** (`ReachedSpace`, `ReturnFromFlyBy`): R4-13 checks against the live
  tree.
- **Tool marks over-mark** if a `TOOL` child's `ut` is not the tool's real first
  use: visible as marked dates whose tool came later. Settled in shape by OV-32 (the
  codec derives `ToolsFromUT` from R3E-10's `ut` values); R3E-07's capture tests own the
  value.

## 9. Corrections and gaps

1. **Stock defines landings on every body.** 7.9 leaves out "anything stock does not define
   (a landing on Jool or the Sun)". `CelestialBodySubtree::.ctor` builds `Landing`,
   `Splashdown` and the return nodes for every body, Jool and the Sun included. The ladder
   leaves them out by choice; the plan says so in `LadderStandard1.cs`.
2. **Stock id spellings.** The "reach space" node id is `ReachedSpace` (unqualified) and
   the return ids are `ReturnFromFlyBy`, `ReturnFromOrbit`, `ReturnFromSurface`. The
   design's prose names would not match.
3. **The ladder is underspecified.** 7.9 gives no multiplier for Jool itself or the Sun,
   and "surface EVA or flag 1 more" can be read as one step or two. The plan assumes Jool 3
   (flyby, orbit, return from orbit), the Sun out, and one step "kerbal on the surface"
   (`SurfaceEVA` or `FlagPlant`, first wins) worth 1. All numbers stay tunable (13.C.1).
4. **Tool marks need a time inside the recording.** 7.12 marks a date "when a recording of
   its tree that begins at or before that date carries a tool" and also says "a tool used
   later in the same flight does not reach back". With only a per-recording flag, a tool
   used after the date inside the same recording marks it. The plan asks A3 and the
   standing's `REC` entry for `toolsFromUT` (the first UT a listed tool was on or used) and
   marks when any recording of the tree has `toolsFromUT <= date`. Settled (OV-32, E.1.11):
   no new key; R3E-10's `TOOL { kind detail ut }` children are the wire form and the codec
   derives `ToolsFromUT` (least `ut`) and `ToolIds` (the kinds).
5. **Test tooling is per save.** 7.12 says a race save in which Parsek's test tooling ran
   "says so for good". The design's `DISCLOSURE` block has no field for it; the plan adds
   `testTooling` there (a player mark). Per-flight scoring follows only from A3 marking the
   recordings flown with it. Settled (OV-32, DC-008): R3E-15 owns the key `testTooling`
   (persisted through R1-03's child hooks), read here as `TestToolingUsed`.
6. **What the `MILESTONES` id is.** 6.1 and 7.9 call it the ladder id `Body/Step`. With
   ladder rows that unite two stock nodes (landing or splashdown), the plan stores the stock
   qualified id per entry and maps to ladder rows in the board, so a ladder retune needs no
   new export and `since` stays per exact stock date. Settled (OV-29): R3E-11 owns
   `MilestoneTable.cs` and exports every once-ever stock id; R4-03 maps them to ladder rows
   when the board is built.
7. **Two marks called "not checked here".** 7.6 uses it for a body this install lacks (the
   date is still checked and scores) and 7.8 for a newer build (not checked, counts as
   stated). The plan words the first "cannot be watched here".
8. **What "a newer build" is.** 6.3 treats a newer `raceFormat` and newer recordings alike;
   7.8 says a newer build's rows "cannot be checked". The check reads only the standing, so
   the plan marks rows "not checked here" only for a newer `raceFormat`; newer recordings
   only stop the ghosts.
9. **Can a "seen first" date block?** 7.11 says only a scoring date blocks; whether a date
   that is itself blocked still blocks is open. The plan says yes (judged by 7.8's scoring
   alone), which is not recursive and cannot loop on forged receipts. Settled: question Q1,
   answered (owner, 2026-11-15).
10. **A date whose status changes while it stands.** 7.11 says a date that becomes scoring
    later blocks "from the standing in which the scoring date first appeared". The kept
    standings (6.3) do not hold enough history to find that standing, so the plan uses the
    entry's `since`. It differs only when a flight is added later that covers an older
    unverified date, which the exporter does not produce.
11. **Messages are underspecified.** 7.8 does not say what the first board of a session
    compares against, nor whether an uncontested own first is announced. The plan: the
    board built from the rival cache at load is the baseline (no persistence), and only a
    change with a rival involved is announced (Q2). After the end only final-board changes
    are announced (Q3). Settled: both answered (owner, 2026-11-15). The baseline changed on
    2026-12-22: it is what the player was last told, kept in `local.cfg`, so a first lost while
    the game was closed is told at the next load (R4-07).
12. **A missing `since` standing.** If P's standing named by `since` is not available, the
    receipts cannot be read. The plan does not block and marks "history incomplete".
13. **Unrounded shares need exact arithmetic.** With doubles, three thirds do not add to 1
    and "level on points" can fail. The plan counts points in twelfths (one `long`), as
    design 7.8 does: at most four holders, and 12 divides by 2, 3 and 4.
14. **"Arrived late" has no threshold.** 7.10 says "long after". The plan: first seen
    locally more than 1 hour after the end date (a tunable constant).
15. **Day display.** The design writes "day 30" and never a year. The plan counts days from
    day 1 with no year, in both calendars, with the time of day to the second in the hover,
    and in the cells and messages when two compared dates fall on one day (design 7.8,
    7.13). Since dates
    compare to the second (owner, 2026-11-15), the calendar (the creator's 6-hour or
    24-hour setting, question Q-09) only formats dates, so the board reads the same for
    everyone.
16. **A player with no pre-end standing** (joined after the end, 7.2) is left out of the
    final board; the design is silent.
17. **The race calendar cannot use the house formatters.** `ParsekTimeFormat` and
    `KSPUtil.PrintDateCompact` follow the player's own calendar setting (section 3); the
    window needs its own day and real-time formatters.
18. **Message text lives in `RaceCore`.** 15.2 says the row model's text is formatted in
    `UI`; the messages are posted by the shell in `RaceWorld`, which may not name `UI`, so
    their text is built in `RaceCore` (plain words, integers only). Settled (OV-38): the
    text stays in `RaceCore` and goes into `SyncResult.Messages`; R3E-22's driver site
    posts it.
19. **Checked again on 2026-12-22.** "After the end" was decided by a standing's stamp, which the
    plan forced to grow by a second per share; the stamp is now the clock as it is and the share
    number decides (R6-03). "The race is over" was once per session; it is told once, with the
    winners it named remembered (R6-08). The gate is `IsRaceActive`. Cheat marks follow the ledger
    row that caused them.
20. **Added by the full review of 2026-12-22:** the stock skin (R4-09), the count of open firsts and
    the two ways to see a past flight (R4-10, R4-11), a landing by wreckage (R4-05). The part list
    of a standing is dropped: nobody wrote it, and the missing-parts note reads what R3W-21 found.

## 10. Questions for the owner

- **Q1. With "no retakes" on: Bogdan's earlier Mun landing is itself "seen first" (he knew
  about yours when he flew it) and does not count. Does Ana, who saw Bogdan's landing,
  still count as having "seen" it when she flies an even earlier one?**
  Options: (a) yes, any real flight you had seen blocks you, whether or not it counts
  itself; (b) no, only a date that counts can block. Recommendation: (a). It matches "you
  cannot take a first you already knew about", it never depends on a chain of other
  players' receipts, and it cannot loop on edited files.
  Answered (owner, 2026-11-15): (a). Any real, clean rival flight (in the shared folder,
  tool-free) that your game had already seen blocks you, even one that won nothing.
- **Q2. Should the game announce a first you take that no rival had reached ("Mun Landing
  is yours: day 31") with an on-screen message?** Options: (a) only when a rival is
  involved (you beat, lost to, or tied with someone); (b) every first you take. Recommendation:
  (a): the opening hour would otherwise post a message for every new first, and the window
  already shows it.
  Answered (owner, 2026-11-15): (a), only when a rival is involved.
- **Q3. After the end date, should holder changes on the "now" board still send messages?**
  Options: (a) no, only a change to the final board (a late standing) and the one "race is
  over" message; (b) yes, as before the end. Recommendation: (a): after the end the race is
  decided, and the window shows the "now" board for anyone who keeps playing.
  Answered (owner, 2026-11-15): (a). After the end, one "race is over" message and a
  message when a late file changes the final board; present-board changes show in the
  window only.
