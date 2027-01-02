# Parsek Basic / Advanced UI Mode - Design Document

*Design specification for a Settings-level UI complexity mode that hides non-essential Parsek windows and controls behind an Advanced toggle.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document specifies the UI complexity mode: which surfaces Basic hides, how the gate is implemented, and the visibility-only guarantee.*

**Status:** SHIPPED and in use. All blocking decisions are RESOLVED. First-run default (section 7.3): the stored setting always wins, Basic is the default for new installs only, an existing install is never changed. Basic hide-set (section 4): as specified, with Logistics explicitly kept visible for discoverability (philosophy 7); the conditional "appear once used" variant is rejected in section 10. Naming (section 4.1): the main-window button, window title, and first/default tab all become Missions in BOTH modes, the one deliberate Advanced-visible change in this feature; section 4.2 lists the "Recordings" strings that must NOT be renamed.
**Logistics (section 4.6):** the Logistics window draws in both modes; its route TUNING controls are hidden in Basic under `UiSurface.LogisticsRouteTuning`.

**Amendment 2027-01-01 (owner, todo ROUTE-LINK-REMOVED):** the Logistics `Link round-trip...` button and its link picker are REMOVED, in both modes. A route that an older save linked keeps `Unlink` (Advanced) and its note. The section 7.2 close set is now the Settings-launched `testRunnerUI` alone.

**Amendment 2026-12-31 (owner, todo WARP-TO-REAL-MISSING-AT-A-CHAIN-STATION):** Real Spawn Control is there in Basic too ("Yes, only near a ship"): its button is drawn in both modes while a ghost is within 200 m at up to 20 m/s, `UiSurface.MainButtonSpawnControl` is KEEP, and `spawnControlUI` left the section 7.2 close set, which is now the Settings-launched `testRunnerUI` and the Logistics link picker.

**Amendment 2026-12-09 (owner ruling, todo MANUAL-FOLDERS-REMOVED):** the Recordings tab's manual folders are REMOVED - the group picker popup, its `GroupPicker` entry in the section 7.2 close set (and `CloseGroupPickerForModeChange`), `New Group`, the `G` / `S` / `X` folder controls and the `Confirm: Disband Group` dialog. The close set was then `spawnControlUI` (out of it since 2026-12-31), the Settings-launched `testRunnerUI` and the Logistics link picker (pinned by `UiComplexityModeCloseHandlerTests.ApplyingBasicClosesEveryGatedWindowAndTheLinkPicker`). The rows below that name the group picker are kept as the record of the decision they took.

**Amendment 2026-10-05 (owner decision):** the Gloops Flight Recorder is DELETED from Parsek - its window, its launcher, `UiSurface.MainButtonGloops`, its entry in the section 7.2 close set, and the Basic-mode guard that refused the switch to Basic while a Gloops take recorded. `MainButtonGloops` was the only retired key, so the retirement gate (`UiSurfaceVisibility.IsRetired`) went with it: no surface is retired, Advanced draws every surface, and `HiddenSurfaces(Advanced)` is empty again (pinned by `AdvancedHidesNothing` in `UiComplexityModeTests.cs`). Gloops is planned as a separate mod (`docs/dev/gloops-recorder-design.md`).

**Amendment 2026-09-27 (owner decision, section 4 Career row):** the Career State window is REMOVED in both modes - its class, its launcher, `UiSurface.MainButtonCareer` and its entry in the section 7.2 close set. Its one unique fact, the slots the committed future reserves, is the last sentence of the Timeline's `Contracts` / `Strategies` button hovers in Career mode (the Timeline is kept in Basic, so that fact is now visible in Basic too). The Career rows below are kept as the record of the decision they took.

**Amendment 2026-09-22 (owner re-ruling, section 4 Kerbals row):** the Kerbals window is visible in Basic - it is the only surface that says why a reserved kerbal is missing from stock crew assignment, and it is read-only. `UiSurface.MainButtonKerbals` is KEEP and `kerbalsUI` left the Advanced -> Basic close set (section 7.2).

**Amendment 2026-11-22 (section 4.5, owner decision):** the Missions tab's `Clone` and `Delete` are REMOVED from Parsek (not just hidden): the loop grid loses its column A, the store API (`MissionStore.Clone` / `Delete` / `CanDelete`) and the automation-only `UiAction op=clone` go with them, and `MissionStore.Load` drops every mission after a tree's first (a legacy clone) on load (`MissionStore.DropLegacyClones`), so a tree always has exactly one mission. Plan: `docs/dev/plans/remove-player-looping.md` section 10.5 item 1.

**Amendment 2026-08-18 (section 4.5):** manual-loop AUTHORING is hidden in Basic - the Missions tab's `Loop` toggle, loop-period cell, include checkboxes and `Clone` button (Clone added 2026-08-20) under the new `UiSurface.MissionsLoopControls` key, and the Settings `Looping` section under `UiSurface.SettingsSectionLooping`; everything that REPORTS or NAVIGATES a running loop stays. Philosophy 3 is amended in place to say which sense of "loop" it means.
**Review:** 2026-07-28 four-lens plan review (inventory, sufficiency, risk/invariants, implementation) folded in. Load-bearing changes from that review: install-level footprint + persist-on-resolve + two-input resolve seam (7.3), the Timeline Go to disposition (4.1a), the frame-latched mode apply rule (7.2), the DrawIfOpen never-gated rule (7.1), the widened close set (7.2), and the Basic v1 limitation on retroactive playback-disable (4.3).
**Version:** 0.6
**Out of scope:** any change to recording, playback, logistics dispatch, or ledger behavior. This is a visibility gate only, see section 9.
**Related docs:** `docs/dev/design-mission-abstractions.md` (Missions tab), `docs/parsek-timeline-design.md` (Timeline), `docs/parsek-logistics-supply-routes-design.md` (Logistics).

---

## 1. Introduction

Players report the Parsek UI is too complicated. The main window's launchers open a dozen distinct IMGUI windows, and several of those surfaces are raw tables, power-user tools or developer instrumentation that a player never needs in order to use the mod's core loop.

This document specifies a **UI complexity mode**: a single Settings toggle with two values, `Basic` and `Advanced`. `Advanced` is the full UI. `Basic` hides the surfaces that are not required to fly, commit, watch, and rewind.

This document covers:
- A full inventory of every Parsek UI surface (section 3).
- The essentiality analysis that decides what Basic hides (section 4).
- The pure-decision-core gate design and its data model (sections 5 and 6).
- Behavior on mode switch, including open windows and input locks (section 7).
- Separate UI improvement proposals, independent of this feature (section 17).

This document does NOT cover: restyling any window, changing any window's internal layout beyond hiding whole sections, or a new onboarding flow (proposed in section 17, deferred).

### 1.1 What the player sees

| Situation | What happens |
|-----------|--------------|
| Fresh install (no Parsek footprint anywhere), first open of the main window | Five buttons: Timeline, Missions, Logistics, Kerbals, Settings |
| Player flies near a ghost craft (200 m, 20 m/s), in either mode | `Real Spawn Control (N)` appears above them; it goes again when no ghost is near |
| Player sets Settings -> Interface -> Advanced | On the next frame the Missions window gains its `Recordings` tab and the manual-loop controls, and Settings gains its Looping, Recorder Sample Density and Diagnostics sections |
| Player switches back to Basic while the In-Game Test Runner is open | That window closes, its input lock is released, its state is preserved |
| Player in Basic mode flies, commits, watches, and rewinds a mission | Every step works; no hidden window is required at any point |
| Existing install (any Parsek footprint), first run after update | Stays on Advanced (see section 7.3), so nothing the player used disappears |

### 1.2 Worked example

A new player installs Parsek and starts a career save.

1. Main window opens with `Timeline`, `Missions`, `Logistics`, `Kerbals`, `Settings`.
2. They launch a rocket. Recording starts automatically, no UI needed.
3. They return to the Space Center. The flight is kept by itself, with no question, in both modes.
4. They open `Missions` and see one mission: its name and summary, `Profile`, `Log`, `Watch`, `Rewind`, the collapse caret.
5. They open `Timeline`, find the launch row, and click `R` to rewind to it.
6. The ghost of the first flight replays alongside their new one.

At no point did they need the Recordings tab (the raw per-recording table), manual loop authoring, or the Looping / Sample Density / Diagnostics settings. Those are what Basic hides.

---

## 2. Design Philosophy

1. **Visibility only, never behavior.** Basic hides UI. It never disables recording, playback, dispatch, or ledger work. A route keeps delivering whether or not the Logistics window is reachable. This is the single most important invariant, and section 9 lists what it protects.
2. **Nothing is destroyed, only hidden.** Switching Basic -> Advanced restores every window with its state intact. No data is dropped, no setting is reset. The mode is reversible at any time with no cost.
3. **Basic must be sufficient, not merely smaller.** The Basic set is chosen so the full core loop (fly, commit, loop, watch, rewind, supply) is reachable. If a Basic player has to switch to Advanced to finish a normal task, the split is wrong. AMENDED 2026-08-18 (section 4.5): the "loop" in that list means *seeing recorded flights play back*, which is automatic and needs no control. MANUALLY looping a mission - re-launching one recorded flight on a period as a visual effect - is not part of it, and its authoring controls are hidden in Basic.
4. **One pure decision point.** Every gate call routes through one pure, Unity-free predicate so the split is unit-testable and greppable, rather than eight scattered `if` statements that drift.
5. **Read-only panels are the first thing to cut.** A window that only reports state a player can find on stock screens is the cheapest thing to hide and the least missed.
6. **Advanced is behaviorally identical to today, with one named exception.** The feature must not become an excuse to restyle the existing UI; any improvement in section 17 ships as its own change. The single deliberate exception is the Recordings-to-Missions rename and tab reorder of section 4.1, which applies in BOTH modes by explicit decision, because a label that differs between modes would defeat the consistency it exists to create. No other Advanced-visible change ships with this feature.
7. **Basic is a starting point, not a cage.** The goal is a UI a new player can take in at a glance, not the smallest possible UI. A feature the player should eventually discover and use stays visible in Basic even when it is not strictly required, because a button they grow into is how they learn the mod exists. This is what separates a surface that is HIDDEN (a raw table or a developer panel they would never grow into) from one that is merely NOT YET USED (Logistics). It is also why conditional "appear once used" visibility is rejected in section 10: a surface that materializes only after you already found the feature cannot teach you the feature is there.

---

## 3. Full UI Inventory

The measured structural map of every window, tab, dialog and overlay is `docs/dev/design-gui-inventory.md` section 3; this section lists only what the gate decides over.

### 3.1 Main window (`ParsekUI.DrawWindow`)

The launcher, opened by the stock ApplicationLauncher toolbar button in FLIGHT / MAPVIEW (`ParsekFlight`) and SPACECENTER (`ParsekKSC`). Contents in draw order:

| Element | Condition | Gate key |
|---------|-----------|----------|
| `Real Spawn Control (N)` | InFlight only, drawn only while a ghost is near (N > 0), never disabled | `MainButtonSpawnControl` (visible in both modes since 2026-12-31) |
| `Timeline` | always | `MainButtonTimeline` |
| `Missions` | always | `MainButtonRecordings` |
| Supply Route candidate banner (`Open Logistics`, `Dismiss`) | when `RouteRunPrompt.HasPendingPrompt` | none |
| `Logistics` | while no candidate banner is drawn (its `Open Logistics` opens the same window), red tint when a route is hard-broken | `MainButtonLogistics` |
| `Kerbals` | always | `MainButtonKerbals` |
| `Settings` | always | `MainButtonSettings` |
| Tooltip strip, version label + `Close` | always | none |

### 3.2 Windows launched from the main window

| Window | File | Nature |
|--------|------|--------|
| Missions (Missions tab + Recordings tab) | `UI/RecordingsTableUI.cs` (chrome, Recordings tab), `UI/MissionsWindowUI.cs` (Missions tab) | The Recordings tab is the densest control surface in the mod; the Missions tab is the mission-level control surface |
| Timeline | `UI/TimelineWindowUI.cs` | Actionable (rewind, fast-forward, warp, re-fly) |
| Logistics | `UI/LogisticsWindowUI.cs` | Route management |
| Kerbals | `UI/KerbalsWindowUI.cs` | Read-only reference: every control is a fold or a Timeline cross-link |
| Settings | `UI/SettingsWindowUI.cs` | Configuration |
| Real Spawn Control | `UI/SpawnControlUI.cs` | InFlight utility |

### 3.3 Tabs inside windows

| Host window | Tabs |
|-------------|------|
| Missions | `Missions`, `Recordings` (`RecordingsTableUI.TabLabels`) |
| Kerbals | `Roster`, `Flights` (seam tokens `roster` / `outcomes`) |

The Timeline's view row (`Overview` / `Details` / `Rewind/FF` / `Re-Fly` / `Career`) is a filter, not a tab bar; nothing in it is mode-gated.

### 3.4 Settings window sections

`SettingsWindowUI.cs`, in draw order: `Interface`, `Ghosts`, `Looping`, `Recorder Sample Density`, `Diagnostics`. The Diagnostics section also hosts the in-game Test Runner launch.

### 3.5 Contextual surfaces (not launched from the main window)

| Surface | File | Opened from |
|---------|------|-------------|
| Mission Log (mission step list) | `UI/StructureListWindowUI.cs` | Missions row `Log` |
| Route History (a route's runs; second instance of the same class) | `UI/StructureListWindowUI.cs` | Logistics route `Log` |
| Mission Profile (a mission's phases, burns and events) | `UI/MissionProfileWindowUI.cs` | Missions row `Profile` |
| Group picker popup (removed 2026-12-09) | was `UI/GroupPickerUI.cs` | was Recordings tab group assignment |
| Logistics link picker (removed 2027-01-01) | was `UI/LogisticsWindowUI.cs` | was Logistics |
| Settings-launched test runner window | `UI/TestRunnerUI.cs` (`ParsekTestRunner`) | Settings -> Diagnostics |
| Global test runner window (separate window, separate lock) | `InGameTests/TestRunnerShortcut.cs` (`ParsekTestRunnerGlobal`) | Ctrl+Shift+T, any scene |
| Merge / Discard dialogs | `MergeDialog.cs` | Leaving a Re-Fly; a map Switch To during one |
| Missions warp-to-launch confirm | `MissionsWindowUI.ShowMissionWarpToWindowConfirmation` | Missions `Warp to...` |
| Rewind / fast-forward / re-fly / warp confirms | `RecordingsTableUI.ShowRewindConfirmation` / `ShowFastForwardConfirmation`, `RewindInvoker`, `ReFlyRevertDialog`, `WarpToTimeController` | Missions, Recordings tab, Timeline |
| Seal confirm | `UnfinishedFlightSealHandler` | Missions / Recordings / Timeline `Seal` |
| Logistics delete and depot configuration confirms | `LogisticsWindowUI` | Logistics |
| Route Trim / Create Route window | `UI/RouteTrimWindowUI.cs` | Logistics route `Trim...`, candidate `Create Route` |
| Mission Rewatch confirm and leave-rewatch confirm | `UI/MissionsWindowUI.Interact.cs`, `Controllers/RewatchLeaveConfirmDialog.cs` | Missions `Rewatch` at the Space Center; leaving the rewatch |
| Launch-site recover dialog | `Controllers/LaunchSiteRecoverDialog.cs` | Arriving at the Space Center with a ship left on a pad or runway; NO parent window |
| Teleport test mode confirm | `Controllers/CheatTeleportTestMode.cs` | A stock cheat teleport |
| Flight-map ghost marker menu | `Controllers/ParsekFlightMapMarkers.GhostMenu.cs` | Clicking a Parsek-drawn ghost marker in the flight map; NO parent window |
| Save-failed popup | `SceneExitInterceptor` | Scene-exit save failure |
| Blocked-action popup | `CommittedActionDialog` | A refused stock-control click, no UI parent |
| Flight-map ghost icon menu | `Patches/GhostVesselLoadPatch.cs` (`ParsekGhostIconMenu`) | Clicking a ghost icon in the flight map; NO parent window |
| Tracking Station ghost icon menu | `ParsekTrackingStation` (`ParsekTrackingStationGhostMenu`) | Clicking a ghost icon in the TS; NO parent window |
| Flight map markers | `ParsekFlightMapMarkers.DrawMapMarkers` | Map view |
| Tracking Station markers | `ParsekTrackingStation.OnGUI` | Tracking Station |

Most of these are reached only through a parent surface or a game-flow event, so gating the parent gates them implicitly. Explicit exceptions with their own rules: the two test runner windows (section 6.3: only the Settings-launched instance is affected, the global Ctrl+Shift+T window is never gated), the Group picker (force-closed on mode change until its removal 2026-12-09, section 7.2), and the three ghost menus (parentless; deliberately NOT gated: they are playback surfaces, not complexity surfaces, and hold no input locks). The Timeline `Go to` cross-link targets the Missions tab (section 4.1a), so no kept surface links to a hidden one.

---

## 4. Essentiality Analysis

The test applied to each surface: **can a player complete the core loop (fly -> commit -> loop / watch -> rewind -> supply) without it?** Read `loop` there as philosophy 3 amends it: ghosts replaying committed flights, not the manual per-mission loop authoring of section 4.5.

| Surface | Basic | Rationale |
|---------|-------|-----------|
| Timeline | **Keep** | The only access to rewind (`R`), fast-forward (`FF`), and `Warp to time`. Irreplaceable. |
| Logistics | **Keep** (route tuning hidden, section 4.6) | The only surface for supply routes. Broken-route red tint is a player-visible error channel. Kept visible even for a player with zero routes, per philosophy 7: it is the button that teaches them supply routes exist. See section 10 for the rejected conditional-visibility variant. Inside the window, route tuning is Advanced-only (section 4.6); every route, its read-only interval, status and next run, and Activate / Pause / Cancel / Send / Go to / Watch / Log / Rename / Delete show in both modes. |
| Settings | **Keep** | Hosts the mode toggle itself. Must always be reachable. |
| Missions tab | **Keep** | The player-facing mission abstraction: name and rename, summary, `Profile`, `Log`, `Watch`, `Rewind` / `Forward`, the collapse caret, `Fly` / `Seal`, `Go to` and the Docked partner rows. Sufficient for all routine recording management. Its manual-loop AUTHORING surface (`Warp to...`, the `Loop` toggle and period, the summary countdown, the include checkboxes and the per-vessel interval detail) is the one carve-out: hidden in Basic per section 4.5. |
| Recordings tab | **Hide** | The raw per-recording table, the mod's densest control surface. Almost everything a normal player needs is expressed at the Mission level; the one known exception is retroactive per-recording playback-disable, accepted as a v1 limitation in section 4.3. This is the single largest complexity reduction available. |
| Kerbals window | **Keep** | Zero mutations (every control is a fold or a Timeline cross-link). Reports roster state and per-kerbal mission outcomes, and is the one surface that lists every reserved, stand-in, retired and lost kerbal with the reason. Read-only, so showing it costs nothing a Basic player could break. Same window in both modes; no Basic-specific variant. |
| Real Spawn Control | **Keep** (owner, 2026-12-31: "Yes, only near a ship"; hidden until then) | Warp to Real: the one way to be beside a recorded ship when it becomes real, because under a normal time warp any drift carries the player away from it. Hiding it took away a capability, which a mode must not do (philosophy 3): the owner sat 14 m from his station in Basic and no button came. It clutters nothing: in both modes the button is there only while a ghost is near. |
| Settings: Looping | **Hide** | The global half of the section 4.5 authoring set: the auto-launch period, which IS the period of any Auto-unit mission, i.e. the value the hidden loop-period cell would show. |
| Settings: Diagnostics | **Hide** | Verbose logging, ghost / map / ledger tracing, the render probe, readable recording copies, Test Runner, Diagnostics Report. Developer instrumentation; the tracing toggles warn about huge logs. Also hides the RewindPoints disk-usage readout, a power-user report rather than developer instrumentation; accepted. |
| Settings: Sample Density | **Hide** | Recorder fidelity tuning. A wrong value degrades recordings; the Medium default is correct for normal play. |

There is no Career window and no Settings Data Management section in either mode: contracts and strategies are read through stock Mission Control / Administration and the Timeline's Career view, and recordings are never player-deletable (the per-row Archive checkbox is the only way to stop seeing a recording).

**Result.** Both modes show the same main-window buttons (Timeline, Missions, Logistics, Kerbals, Settings, and `Real Spawn Control` near a ghost); Basic shows one tab instead of two in the Missions window; and two Settings sections (`Interface`, `Ghosts`) instead of five.

### 4.1 Naming and tab order (DECIDED, applies to BOTH modes)

Missions is the primary identity of this window in both modes, because in Basic, where the Recordings tab is hidden, a window named after recordings would be wrong, and a label that changed with the mode would be worse:

- The main-window button reads **`Missions`** (a constant in `ParsekUI.DrawWindow`; no mode-dependent label helper).
- The window title reads **`Parsek - Missions`**.
- The tab order is **`{ "Missions", "Recordings" }`** (`RecordingsTableUI.TabLabels`), `TabMissions = 0`, `TabRecordings = 1`, and the default is `selectedTab = TabMissions`, so Missions is both first and the default selection.
- `selectedTab` is transient (never persisted), so no stored tab index exists to migrate.
- The dispatch is keyed on the named constants (`selectedTab == TabMissions`), never on literal ints, and `TabRecordings` / `TabMissions` / `TabLabels` / `selectedTab` have no consumers outside `RecordingsTableUI.cs` and its tests.

### 4.1a Timeline Go to cross-link

Timeline `RecordingStart` and separation rows carry a `Go to` button that navigates from a timeline row to the flight it belongs to (`TimelineWindowUI.DrawEntryRow`). It targets the **Missions tab** - a surface Basic keeps - so it is present and useful in both modes:

- `TimelineWindowUI` calls `RecordingsTableUI.ShowMissionForRecording(recordingId)`, which force-opens the window, sets `selectedTab = TabMissions`, and delegates to `MissionsWindowUI.RevealMissionForRecording`.
- Resolution is recording -> `Recording.TreeId` -> `MissionStore.FindOriginalMission(treeId)`. A tree carries one mission (`MissionStore.Load` drops any legacy clone); it is the name-linked one (the same pick `MissionGroupLink` makes).
- The reveal schedules a scroll through a two-frame handshake: the target mission's header row is located during a Repaint pass, and the scroll is applied at the top of a later pass, before `BeginScrollView` (writing `scrollPos` afterwards is a no-op for that frame). The scroll target is the DIFFERENCE between the target header's y and the first header's y, so it is a distance between two rects rather than a raw layout coordinate.
- A **collapsed** target mission (`Mission.Collapsed`) is expanded, queued and applied on the tab's next Layout pass, so the rows the player navigated to see are drawn; one click on its collapse caret folds it back.
- Every failure (recording not committed, no `TreeId`, tree not yet seeded with a mission, target never drawn) warns and lands the player on the tab unscrolled. A pending target is never left armed to fire on an unrelated later frame.
- The button is gated by `IsVisible(UiSurface.TabMissions, mode)` - the key of its TARGET surface, not of its host window. It hides nothing today (Missions is visible in both modes); it exists so that re-pointing Go to at a hidden surface would hide the button again instead of stranding the player.
- Tooltip: `"Show this recording's mission"`, greyed `"This recording is not part of a mission"`.
- `RecordingsTableUI.ScrollToRecording` is the Recordings tab's own navigation API (it sets `selectedTab = TabRecordings`) and has no production caller. `RecordingsTableApiTests` covers its resolve, un-archive, group expansion and scheduled scroll, so a callerless API cannot rot behind test names that merely look like coverage.

### 4.2 Strings that must NOT be renamed

"Recordings" appears in several places that are not this button. Renaming any of them is a defect:

| Site | Why it must not change |
|------|------------------------|
| `RecordingsTableUI.WindowIdKey = "ParsekRecordings"` (hashed into the IMGUI window id) | Changing it gives the window a new identity, resetting its saved position and size and risking an ID collision with another window. |
| `Path.Combine("Parsek", "Recordings", ...)` (`RecordingPaths`, `RecordingFileJanitor`, `Analyzer/Rules/Inv7bAnnotationStale.cs`, the Parsek.Tests and `InGameTests/RuntimeTests.cs` sites, `scripts/collect-logs.py`, `harness/run.py`, `harness/lib/_fake_ksp.py`, `harness/lib/test_run_smoke.py`) | The on-disk sidecar directory. Renaming it orphans every existing recording. |
| ALL diagnostic log text containing "Recordings": `LogWindowPosition("Recordings", ...)`, `"Recordings window toggled"`, the resize / log keys, the tab-switch log `"Recordings window: tab switched"` (asserted verbatim by `RecordingsTableUITests`) | Diagnostic log keys. Changing any breaks grep continuity with every historical KSP.log and collected log snapshot; the tab-switch string additionally has a unit test asserting it. Blanket rule: log strings keep "Recordings". |
| The Timeline's `Recordings` source toggle (`TimelineWindowUI.DrawSourceToggles`) | A Timeline entry-type filter that genuinely filters recording rows. Correctly named. |
| The `Recordings` tab label itself | It names the raw per-recording table, which is what it is. |

A grep for `"Recordings"` surfaces all of the above; the table is the disposition for each hit.

### 4.3 Known Basic v1 limitation: retroactive playback-disable (from review)

The only UI writing `Recording.PlaybackEnabled` is the hidden Recordings tab (per-row toggle, header select-all, group aggregates, chain block). The Missions tab deliberately has no per-row enable (its first column is a blank enable slot); its include checkboxes write `Mission.ExcludedIntervalKeys`, read by the loop-unit pipeline, the Mission Log (excluded intervals' rows dropped) and Watch (target picked from the trimmed windows), while non-loop ghost playback, KSC showcase, and map presence gate on `PlaybackEnabled`. The collapse caret is view state only and leaves loop / ghost state untouched; there is no mission delete (a tree keeps its one mission).

Consequence: "I flew this and want its ghost gone" is Advanced-only in v1. An ordinary flight is kept without a question, so what Basic has is a stock revert before leaving the flight, or quitting without saving. After that the only switch is the Recordings tab, in Advanced. The hover of `Advanced` in Settings names it: "Adds loops and the Recordings tab (ghosts on/off)." (owner, 2026-12-29; it also named Real Spawn Control until 2026-12-31). This is a deliberate, documented exception to philosophy 3, accepted because fixing it inside this feature would require a new Missions-tab control in both modes, violating philosophy 6. The follow-up is section 17.8 (mission-level ghost-visibility toggle). Related: debris recordings never become mission rows (debris rides its parent), so individual debris enable / hide is likewise Advanced-only; acceptable because debris follows its parent's loop inclusion.

Not to be confused with `Recording.Hidden`, the OTHER Recordings-tab-only flag, which is a different axis and is NOT a v1 limitation: it is decided in section 4.4.

### 4.4 What `Recording.Hidden` (Archive) means on the Timeline (DECIDED)

**The decision (owner ruling 2026-10-04).**

> **Archive belongs to the Recordings tab. The Timeline never lists an archived recording's rows and carries no archive control.**

- Every writer of `Recording.Hidden` lives in the Recordings tab (the per-row Archive checkbox and the folder / block aggregates), and so does the one filter control over it, the Archive header checkbox (`GroupHierarchyStore.HideActive`, persisted, default on: archived recordings hidden).
- `TimelineBuilder.Build` skips every recording with `Recording.Hidden` set, unconditionally, and reads no store; the collector's `Recording collector:` Verbose line counts the skips as `hidden=`. The Recordings tab's Archive header filter does not reach the Timeline: flipping it changes only the Recordings tab.
- The Timeline's filter area has no Archived control in either mode, and the seam's `op=state key=archived` is a `missions`-window key only.
- Writing the flag invalidates the Timeline's cache: the Recordings tab's archive writes call `NotifyTimelineOfArchiveChange` (`ParsekWindowSet.Of(parentUI)?.GetTimelineUI()?.InvalidateCache()`), because timeline invalidation otherwise fires only from `LedgerTimelineSignal.OnTimelineDataChanged` and an archive is not a ledger event. The header filter needs no call, since the Timeline does not read it.

**What that means in Basic.** Basic hides the Recordings tab, so a Basic player can neither archive nor un-archive. A recording archived in Advanced stays off the Timeline in Basic until the player switches to Advanced and clears its Archive box. Accepted by the ruling: archive is a Recordings-tab feature, and the Timeline is not a second place to manage it.

The Missions tab's collapse caret is a different flag (`Mission.Collapsed`, view state over one mission's rows) and does not reach the Timeline.

**Nothing here reads the mode.** The Timeline's row set is identical in Basic and Advanced; the mode symbol does not appear in `Source/Parsek/Timeline/` and the section 13.4 grep gate's allowlist does not include it. The same holds for the whole filter area and its Career view (contracts, strategies, facilities, milestones, tech): identical controls in Basic and Advanced, gated only by the GAME mode (Science shows three categories, Sandbox none).

**Rejected: have the Timeline ignore `Hidden` in Basic.** Three reasons, any one sufficient:

- It inverts the mental model. Every other mode difference is Basic is a subset of Advanced; this would make Basic show rows Advanced does not, so switching Basic -> Advanced would silently delete Timeline rows - the exact "a default changed what the player sees" failure section 7.3 exists to prevent.
- It crosses the section 5 / 9.1 line. The mode may decide what a message SAYS, never "whether it fires, what is detected". A per-row inclusion decision inside `TimelineBuilder` is detection.
- It would force `Source/Parsek/Timeline/` onto the 13.4 grep-gate allowlist, weakening the mechanism that keeps section 9 honest, in order to make a data filter mode-dependent.

**Consistent precedent.** The Recordings tab refuses to archive an Unfinished Flight (`IsArchiveRefusedForUnfinishedFlight`, "rewind access must remain visible"), so archiving can never sweep a re-fly opportunity off the Timeline.

**Known residual.** Archive hides only the four row flavours the recording collector emits (RecordingStart, Separation / UnfinishedFlightSeparation, VesselSpawn, CrewDeath); the same flight's ledger action rows and legacy event rows come from collectors that never read the flag, so an archived flight's career actions stay on the Timeline. Making the flag reach the action collectors is a scope-and-semantics question of its own.

### 4.5 Manual mission looping is Advanced-only (DECIDED)

The Missions tab is kept in Basic, but its manual-loop AUTHORING surface is not, and the Settings `Looping` section goes with it.

**The decision.**

> **Basic hides the controls that AUTHOR a manual mission loop. It keeps every control that REPORTS or NAVIGATES a loop that is already running.**

Hidden in Basic (two gate keys: `UiSurface.MissionsLoopControls` for the Missions tab's controls, `UiSurface.SettingsSectionLooping` for the Settings section - two keys because they gate different windows and the Settings one is an ordinary section gate like Diagnostics, not a control group):

| Control | Site | Why it goes |
|---------|------|-------------|
| `Loop` label + toggle + `every` (loop grid column B, mission bar line 2) | `MissionsWindowUI` mission bar | The authoring act itself. |
| The loop-period cell beside it (value field + unit button cycling `sec` / `min` / `hr` / `auto`; only the phase-locked / re-aim states render a read-only value label) | `DrawMissionLoopPeriodCell` | It configures the toggle. Keeping the tab's most cryptic control as the ONLY surviving loop control is worse than hiding both. |
| The per-row include checkboxes (the per-vessel include, the interval / chapter toggles, and the partner-journey link toggle) and the per-vessel interval detail they live in | `DrawVesselRow`, `DrawCompositionRow`, `DrawChapterHeaderRow`, `DrawForeignDockLinkRows` | They write `Mission.ExcludedIntervalKeys` / `Mission.IncludedForeignDockLinkIds`, which the loop-unit pipeline reads, and so do the Mission Log (since MISSION-LOG-REWORK 2026-10-01 it drops the rows of excluded intervals: `StructureListWindowUI`, `MissionStructureList`) and Watch (it picks its target from the trimmed windows, also on a mission that does not loop: `MissionsWindowUI.Interact`). The selection is authored for the loop, so it hides with the Loop toggle; a selection made in Advanced keeps trimming the Log and Watch in Basic. Basic never expands a vessel row, since the detail is the authoring surface. |
| `Warp to...` (loop grid column B, line 1) | mission bar | It depends on Advanced mission looping: it jumps to a looping mission's next launch. In Advanced it is drawn in every state and greyed with its reason (`MissionWarpToDisabledReason`, including `Turn Loop on to warp to the next launch`), because the fix sits right under it. (`Clone` and `Delete` once sat in a column A beside it; they were removed from Parsek on 2026-11-22, see the amendment at the top.) |
| The summary line's `Next launch T- ...` countdown | `DrawMissionSummaryCell` | Basic reads no loop word. |
| The loop-selection styling: dimmed excluded vessels, the `(partial)` suffix, the chapter header's dimming and `[~]` marker, a Docked partner row's dimming and the partner-journey rows an include pulls in | `DrawVesselRow`, `DrawChapterHeaderRow`, `DrawForeignDockLinkRows` | They report a selection that only means something to a loop. Basic draws the rows plain and a Docked partner row without its journey; the selection itself is untouched. |
| The Settings `Looping` section: auto-launch period + unit button | `SettingsWindowUI.DrawLoopingSettings` (gate key `UiSurface.SettingsSectionLooping`) | The same decision, one window over. The auto-launch period IS the period of any mission whose unit is `Auto` - exactly the value the hidden per-mission cell would show. Hiding per-mission loop authoring while keeping the global that governs it would split one decision across two windows. |

Kept in Basic, deliberately: the route-bound mission's `Route` button (owner request 2026-12-12, replacing the `Run by route` label; it opens the Logistics window on the route; hover `Run on the schedule of route '<name>'. Shows it in the Logistics window.`, Advanced `Looped by route: <name>. ...`, the words following the frame-latched mode through `MissionsWindowUI.RouteBoundTooltip`, because Basic reads no loop word), `Watch`, `Rewind` / `Forward`, `Profile` and `Log` (column C of the name cell), `Fly` / `Seal` and `Go to` (the Interact column), the collapse caret (the `#` column), the rename, the ship-row rename (a double-click on a ship row, owner ruling 2026-12-04; not mode-gated), the sort headers, the chapter headers, the Docked partner rows and the vessel rows of the composition tree.

**Why.** Manually looping a mission is a presentation choice with no career consequence: it re-launches one recorded flight on a period so the player can watch it repeat. Nothing downstream depends on it - not the ledger, not a contract, not a route delivery. The three controls are also the tab's densest cluster, and the period cell in particular ("`~14.5d (Minmus window, varies)`", an overlap-cap clamp tint, a unit button cycling into `Auto` which then inherits a global setting the player has not seen) is the hardest thing on the tab to explain. It is exactly the "advanced staging tool" shape section 4 hides everywhere else; it survived the original pass only because it sits inside a window that survives. The Settings `Looping` section is the same argument reaching its other half: `Auto` is a unit the hidden cell offers, and the section is where that unit's value actually lives, so keeping it would leave a Basic player tuning a period for a control they can no longer see.

**This is a philosophy-3 amendment, not an exception to it.** The original wording listed `loop` in the core loop. That word covers two different things, and the amendment splits them: *ghosts replaying committed flights* is automatic (no control authors it, and Basic is unaffected), while *manual per-mission looping* is an authoring act. Basic keeps the first and drops the second.

**Philosophy 1 is untouched.** The gate is visibility only, in both directions:

- Nothing here writes `Mission.LoopPlayback`, `Mission.LoopIntervalSeconds`, `ExcludedIntervalKeys` or `IncludedForeignDockLinkIds`. A mission looped in Advanced KEEPS LOOPING after the switch, with its selection intact; the ghosts keep flying and the player keeps seeing them, and `Watch` still reaches them. (The TTL countdown and `Warp to...` were kept for the same reason until Missions Model 1, 2026-09-29, which ruled them Advanced-only: Basic reads no loop word.)
- Supply route DELIVERY is unaffected, and route CADENCE is not reachable from either key. A route drives its tree through `RouteBackingMission`, a synthesized mission never inserted into `MissionStore` and never rendered on the Missions tab, built `LoopPlayback=true` / `LoopTimeUnit.Sec` / `LoopIntervalSeconds = route.DispatchInterval` - so its period comes from the route, set in the Logistics window's route details (`Runs every:`), in both modes (section 4.6). The auto-launch period never touches it (that value is only read for an `Auto`-unit mission). The two keys gate different values, and neither writes the other's.
- Honest exception, accepted, and narrower than it first reads (OVERTAKEN 2026-08-27: the settings simplification pinned landing-body alignment at Loose via the compile-time `ParsekSettings.LandingBodyAlignmentMode` and made `forceFaithfulLoopPlayback` harness-only, so neither value is player-reachable in ANY mode any more and the reachability delta below is moot; kept for the record of the original decision): two of the `Looping` section's values were also read by routes. `RouteOrchestrator` took `TransitedBodyRotationMode` and `forceFaithfulLoopPlayback` off `ParsekSettings` and folds them into the delivery clock's builder signature, so the clock phase-locks identically to the rendered ghost. This is NOT one window's gate reaching another - the Logistics window's own gate (section 4.6) hides only route-local controls and reads neither value, and the Missions-tab half of 4.5 has no route relevance whatever; it is two global settings with a second consumer.
  What Basic changes here is REACHABILITY ONLY, not behavior: the stored values are untouched and keep driving route playback exactly as before the switch, so a route in flight is bit-identical across the mode change. What goes away is the ability to RETUNE those two values without returning to Advanced. Accepted for the usual reason - both ship on the value a route wants (`Loose`, re-aim ON) and both are explicitly A/B tuning knobs, the "advanced staging tool" shape section 4 hides everywhere else - and recorded here rather than filed under a blanket "routes are untouched", which would be true of the Missions half and too broad for this one.
- Switching back to Advanced restores every hidden control - the tab's three and the whole `Looping` section - with its state (philosophy 2).

**Accepted consequence.** A mission looped in Advanced can only be UN-looped in Advanced, and its period - per-mission or the global `Auto` one - can only be retuned there. This is the same shape as the section 4.3 limitation (retroactive playback-disable) and is accepted for the same reason: the escape hatch is the always-visible Interface section of Settings, one click away, and the state it leaves running is a visual one the player deliberately turned on. The alternative - clearing `LoopPlayback` when Basic is applied - was REJECTED: it is a behavior write driven by a visibility mode, which is the one thing section 5 forbids, and it would make the switch destructive (philosophy 2).

**Layout.** Each draw site reads the gate through `MissionsWindowUI.ShowsLoopAuthoringControls` and drops controls only (`DrawMissionsTabContent` draws nothing for it and only tears down edit state). Each hidden checkbox is replaced by the SAME single blank cell the non-selectable rows draw, so the `#` column keeps its width and every row stays aligned with the column header. In Advanced, `Warp to...` over the `Loop [x] every [10] [sec]` row (period slot inside it) form column B of a fixed two-column grid whose column C is `Profile` over `Log`, right-aligned in the name cell and spanning the bar's two lines, and every control in it is fixed-width, so nothing moves when the loop is switched on or off; Basic draws no column B, the summary takes the freed width and `Profile` / `Log` keep column C at the same place. `Watch` (line 1) and `Rewind` / `Forward` (line 2) sit at the same x in the Interact column in both modes, and the mission index renders in the `#` column with the collapse caret under it, so that sortable header keeps its referent. No COLUMN is mode-gated; `MissionsTabColumnSequenceTests` pins by source scan that the header and every row kind, both lines of the mission bar included, draw the same columns in both modes.

**Edit-state cleanup.** The loop-period field commits on Enter or click-away, so an edit can be open when the mode changes. `DrawMissionsTabContent` DROPS an open edit in Basic instead of committing it against a `loopPeriodEditRect` no longer being drawn - the Escape path, not data loss (`Mission.LoopIntervalSeconds` is untouched). This is required by philosophy 1, not merely tidy: every OTHER teardown (the click-away commit, Enter, the unit button, loop-off, the auto / phase-locked branches) needs the mission's own period cell to draw, which is what Basic does not do, so an armed focus id would survive - and the click-away branch would then commit the stale buffer to `Mission.LoopIntervalSeconds` on the next MouseDown anywhere in the window, a loop write performed in Basic. The drop routes through `CommitMissionLoopPeriodEdit(null)`, the documented "just ends the edit" path, so the text buffer and the now-undrawn field's keyboard focus are released exactly as on every other exit, minus the commit.

The `Looping` section has the SAME shape and takes the same treatment: `DrawSettingsWindow`'s window-level click-away commit for the auto-launch period runs before any section draws, so leaving it live in Basic would let the next MouseDown anywhere in the Settings window write the stale buffer to `autoLoopIntervalSeconds`. The check is gated on `SettingsSectionLooping` and the hidden branch ends the edit through a shared `EndAutoLoopEdit()` (flag + rect + keyboard focus), which `CommitAutoLoopEdit` and the `Defaults` button also call, so every exit leaves identical state. This is why the mode latch is read at the TOP of `DrawSettingsWindow` rather than at the first gated section. Basic's content fit is below the window's first-open height (600), and GUILayout only auto-corrects the grow direction, so the first-open rect init in `DrawIfOpen` requests the same height re-measure a mode switch gets.

---

### 4.6 Logistics route tuning is Advanced-only

One key, `UiSurface.LogisticsRouteTuning`, splits the Logistics window by mode.

> **Basic shows every route and what it is doing, and every action that starts, stops, tests, opens, renames or deletes it. It hides the detail behind a route: its run count, its flights and the old round-trip link.**

Owner ruling 2027-01-01: how often a route runs and its priority are set in Basic too. "i think the Every column is not useful and we should remove it; we let Every in the dropdown area of the route - and I think we should show it there in Basic also", and on priority "i think priority is needed; we should probably show it also in Basic UI mode".

| Hidden in Basic | Shown in both modes |
|---|---|
| The Runs column ("3, 1 held") | Route (name over a grey from/to line), Delivers, Next (the Missions amber countdown), the Status cell |
| Unlink, on a route an older save linked | The Interact grid: Activate / Pause / Cancel with Send, then Go to and Watch |
| Flights used | The `Runs every:` and `Priority:` steppers of the details, the round-trip pairing note when a route is linked, Delivers each run, next run, dated hold / partial lines, Last delivered, "Built from mission 'X'." |
| The manual-looping clause after "Built from mission 'X'." | Rename and Delete, Warp to next..., Log, Trim..., Add docked modules (the detail block's Interact stack), Re-scan for a lost endpoint, the Route History window |

**Why.** How often a route runs is part of having one, so a Basic player sets it. Unlink serves only pairs of older saves. Add docked modules (once `Update parts`; owner ruling 2026-10-07) changes which parts of its stations take the cargo, not when it runs, so it is endpoint upkeep like Re-scan and stays in Basic; it sits on the block's fifth line in both modes, after Trim... and before Unlink, so a mode switch never moves it. The flight list is a diagnostic. A switch only adds or drops the Runs column and never resizes the window (one `MinWindowWidth`).

**Philosophy 1 holds.** Nothing here writes a route field. A route keeps its schedule, priority and link across a mode switch.

**Edit state.** The typed time of `Runs every:` draws in both modes, so a switch leaves an open edit alone; folding the route's details or its section drops it (discarded like Escape, never committed). Sorting by the Advanced-only Runs column reads as a Route-name sort in Basic without changing the stored sort. The header and every row read ONE bool latched at the top of `LogisticsWindowUI.DrawWindow`, so the Layout and Repaint passes of a frame always draw the same columns.

---

## 5. Mental Model

```
                    ParsekSettings.uiComplexityMode  (persisted, global)
                                   |
                                   v
                      UiComplexityMode { Basic=0, Advanced=1 }
                                   |
                                   v
        +-------------------------------------------------------+
        |  UiSurfaceVisibility.IsVisible(surface, mode) : bool   |   <- pure, Unity-free, unit-tested
        +-------------------------------------------------------+
             |            |             |               |
             v            v             v               v
      main-window     window tabs   settings        window
        buttons                     sections      auto-close
     (ParsekUI)     (Missions       (SettingsUI)   (mode-change
                     window), and                   handler)
                     the Missions
                     loop controls

   Invariant: the gate feeds THREE consumers and no others -
              (1) LAUNCHER / CONTENT draw sites,
              (2) the mode-change close handler,
              (3) player-facing TEXT that names a gated surface (section 9.1).
              No recorder, playback, dispatch, or ledger path ever reads it, and
              consumer (3) may decide only what a message SAYS, never whether it
              fires or what any action does. Note what is NOT a consumer: which
              DATA a kept surface shows. When a hidden surface owns the only
              writer of a flag a kept list consumes, the fix is a reachable
              control, never a mode-dependent filter (section 4.4).
              The per-window DrawIfOpen call sites are NEVER gated
              (section 7.1) - their !IsOpen -> ReleaseInputLock() prologue is the
              per-frame lock self-heal and must keep running in both modes.
```

---

## 6. Data Model

### 6.1 New types

`UiComplexityMode` (new file `Source/Parsek/UI/UiComplexityMode.cs`), explicit int values because the value is persisted:

```
Basic    = 0 - reduced surface set, default for new installs only (section 7.3)
Advanced = 1 - today's full UI, unchanged
```

`UiSurface` (same file), the enumerated gate keys. Explicit int values are NOT required (never persisted, resolved by name at each call site):

```
MainButtonSpawnControl  - Real Spawn Control launcher
MainButtonTimeline      - Timeline launcher
MainButtonRecordings    - Recordings / Missions launcher
MainButtonLogistics     - Logistics launcher
MainButtonKerbals       - Kerbals launcher
MainButtonSettings      - Settings launcher
TabRecordings           - the raw per-recording table tab
TabMissions             - the mission abstraction tab
MissionsLoopControls    - the Missions tab's manual-loop authoring controls (4.5):
                          the Loop toggle, the loop-period cell, and the include
                          checkboxes. One key for all three; they are one decision.
LogisticsRouteTuning    - the Logistics window's route tuning (4.6): the
                          Runs column, a linked route's
                          Unlink, Recent runs, Flights used.
SettingsSectionLooping        - the Looping settings section (4.5): auto-launch
                                period (alignment + force-faithful rows retired
                                2026-08-27)
SettingsSectionDiagnostics    - verbose logging, tracing toggles, Test Runner
SettingsSectionSampleDensity  - recorder fidelity tuning
```

`UiSurfaceVisibility` (same file), a pure static class:

```
IsVisible(UiSurface surface, UiComplexityMode mode) : bool
    - the single decision predicate; Advanced returns true for every surface.
      Contract: an unhandled UiSurface value THROWS (no silent default), so the
      EverySurfaceIsDecided reflection test can fail on an undecided addition.
HiddenSurfaces(UiComplexityMode mode) : IEnumerable<UiSurface>
    - enumeration used by the mode-change LOG line (ParsekUI.FormatHiddenSurfaces,
      printed by ApplyPendingUiComplexityModeIfAny) and by tests. NOT the close set:
      that is the hand-written BuildGatedWindowCloseSet (see the notes in 7.2).
ResolveMode(int? storedValue, bool installHasParsekFootprint) : UiComplexityMode
    - first-run default, see section 7.3. Takes the STORED VALUE as an input so
      that stored-vs-footprint precedence is expressed inside the pure seam and
      StoredValueAlwaysWinsOverFootprint can actually fail if it inverts.
```

`MissionsLoopControls` is the first key that gates a CONTROL GROUP inside a kept window rather than a whole window, tab or settings section. It maps to no entry in the section 7.2 close set (there is no window to close and no input lock to release); the draw sites simply stop emitting those controls. The Timeline Go to button (section 4.1a) reuses `UiSurface.TabMissions` as its gate key; no dedicated surface value exists for it. That key is visible in both modes, so the gate hides nothing today - it is what makes "Go to can never point at a hidden destination" mechanical rather than a comment.

### 6.2 Changes to existing types

**`ParsekSettings`** (`Source/Parsek/Config/ParsekSettings.cs`):
- `uiComplexityMode: int` - stored as int to match the existing `samplingDensity` / `autoLoopTimeUnit` convention rather than introducing an enum-typed persisted field. The RAW field default is `Advanced` (fail-open): the default is nearly irrelevant because `ApplyTo` always resolves the effective value (stored key, else first-run resolution), and if any path reads the field before a restore, showing everything is the safe wrong answer. No `CustomParameterUI` attribute: the stock difficulty screen would be a second writer bypassing the setter seam.
- A clamping typed accessor following the `SamplingDensity` precedent (`ParsekSettings.cs:108-114`): an out-of-range stored int resolves to **Advanced** (fail-open: showing everything is the safe wrong answer; hiding windows is not).

**`ParsekSettingsPersistence`** (`Source/Parsek/Config/ParsekSettingsPersistence.cs`), following the full bool-setting-analog wiring (the stored `ghostRenderTracing` family), adjusted for int (those are bool via `TryLoadBool`; the int path is `ParseStoredInt` `:173-180`):
- `UiComplexityModeKey` const (`:45` area) and `RecordUiComplexityMode(int)`.
- The `LoadIfNeeded` parse call, the stored-value restore branch in `ApplyTo` (`:246-253` shape), the `Save()` AddValue branch (`:382-383` shape), and BOTH diagnostic lines (load-side `:142` shape, save-side `:406` shape).
- `ResetForTesting` (`:426`) and the `GetStored...` / `SetStored...ForTesting` seams (`:447`, `:494`) that every other persisted setting carries; section 13.1's tests need them.
- A new `HasAnyStoredValue()` query (or equivalent settings-file-exists check): footprint signal 3 of section 7.3 needs "does the store contain any stored keys", which no current member exposes.

**Single setter seam (from review).** ALL mode writes route through one entry point, `ParsekUI.SetUiComplexityMode(UiComplexityMode next)` (or an equivalent static seam reachable from SettingsWindowUI and tests), which performs: settings write + `RecordUiComplexityMode` + scheduling the deferred apply of section 7.2 (close handler + clamp). Rationale: window BODIES are deliberately not gated, so any writer that bypasses the seam (an in-game test writing `ParsekSettings.Current.uiComplexityMode` directly, or a future Settings "Defaults" button) would leave hidden windows open in Basic. The 13.3 in-game tests MUST call the seam, not the field, or they test nothing.

**`ParsekUI`** (`Source/Parsek/UI/ParsekUI.cs`):
- `SetUiComplexityMode` (the setter seam), `ApplyPendingUiComplexityModeIfAny` (the deferred apply) and `CloseGatedWindowsForBasic` over `BuildGatedWindowCloseSet` (the close handler of section 7.2), run from the deferred apply, never mid-OnGUI.
- The main-window button label is the constant `"Missions"` in both modes (section 4.1).

**`RecordingsTableUI`** (`Source/Parsek/UI/RecordingsTableUI.cs`):
- `TabMissions = 0`, `TabRecordings = 1`, `internal` (with `TabLabels`) so 13.1's tests can assert them; `selectedTab` defaults to `TabMissions`.
- `TabLabels` is the single two-entry array `{ "Missions", "Recordings" }`. There is NO separate Basic array: in Basic the toolbar is simply not drawn (section 7.4). The pure `internal static int VisibleTabCount(UiComplexityMode mode)` is the testable seam for the zero-toolbar rule.
- The window title is `"Parsek - Missions"`.
- `ScrollToRecording` sets `selectedTab = TabRecordings` and has no production caller; `ShowMissionForRecording` (the Timeline Go to target) sets `TabMissions`, which is Basic-valid by construction.
- The window ID key `"ParsekRecordings"` and the `"Recordings"` log keys are unchanged. See section 4.2.

### 6.3 Serialization

The mode is a global (not per-save) preference, persisted through the existing `ParsekSettingsPersistence` store alongside the other install-wide settings. No recording schema change, no ledger change, no `.sfs` change beyond the existing settings node. `RecordingStore.CurrentRecordingSchemaGeneration` is untouched.

There are TWO test runner windows, not one with two entry points (review correction): the Settings-launched `ParsekTestRunner` (`UI/TestRunnerUI.cs`, opened by the Diagnostics section's `In-Game Test Runner` button -> `ParsekUI.ToggleTestRunner`) and the DDOL global `ParsekTestRunnerGlobal` (`InGameTests/TestRunnerShortcut.cs`, Ctrl+Shift+T), with separate locks. Basic gates only the former's launcher and force-closes an open instance on mode change (section 7.2); the global window and its shortcut are never gated in either mode. The shortcut is a developer entry point that must remain available for the automated-testing harness (`PARSEK_AUTORUN_TESTS`), which never opens the Settings window.

---

## 7. Behavior

### 7.1 Drawing

Each gated draw site wraps its existing block in `if (UiSurfaceVisibility.IsVisible(UiSurface.X, mode))`, where `mode` is the FRAME-LATCHED applied mode of section 7.2, never a raw read of the settings field. No draw-site logic changes beyond the wrap. In Advanced the predicate is constant-true, so Advanced output is identical to today.

**What is gated: launcher buttons, the tab bar + tab-content dispatch, the Missions tab's loop-authoring controls (4.5), settings sections, the Timeline `Go to` button (4.1a), and player-facing text that names a gated surface (section 9.1). What is NEVER gated: the per-window `Draw*WindowIfOpen` / `DrawIfOpen` call sites** (`ParsekFlight.OnGUI`, `ParsekKSC.OnGUI`). Every window's `DrawIfOpen` begins `if (!IsOpen) { ReleaseInputLock(); return; }` and also releases on mouse-leave; this per-frame prologue is the self-heal that makes the 7.2 close path leak-proof in any ordering. Wrapping those calls in `IsVisible(...)` would silently delete the safety net and convert any missed release into a scene-long soft-lock. Do not add a scene guard that skips a window's `DrawIfOpen` call either: it bypasses the same `!IsOpen` release path.

Separator spacing needs care: `ParsekUI.cs` emits `GUILayout.Space(SpacingLarge)` between button groups. When Basic removes a whole group, the separator that opens it must go too, or Basic shows a double gap. The spacing belongs inside the same visibility block as the buttons it separates: the Real Spawn Control block carries its own trailing gap, drawn only with the button, and the gap that opens the Kerbals group is gated on the Kerbals button drawing. Kerbals draws in both modes, so Basic reads Timeline, Missions, Logistics, one gap, Kerbals, one gap, Settings.

### 7.2 Switching mode

**Frame-latched apply (from review).** The mode toggle is the first Parsek setting whose value changes IMGUI control counts. Unity IMGUI requires the control count to match between the Layout and Repaint passes of one frame; an immediate mid-event flip (the toggle click lands during an event pass, and Looping + Sample Density + Diagnostics draw AFTER the Interface section in the same window callback, `SettingsWindowUI.DrawSettingsWindow`) raises `ArgumentException: Getting control N's position in a group with only M controls`. The codebase defers exactly this class of change elsewhere too: the RouteRunPrompt banner is cleared only on the Layout event "so the same frame's Repaint pass sees the identical control count" (`ParsekUI.DrawWindow`).

Rule: the toggle click calls the setter seam (section 6.2), which writes + persists the setting and records a PENDING mode. The pending mode is APPLIED outside OnGUI (in the controller's `Update()`), which latches the effective mode all `IsVisible` calls read for the whole next frame and runs the close handler. Every gate therefore sees one stable mode per frame; the UI change appears one frame after the click, imperceptibly.

Apply sequence (in `Update()`, not mid-OnGUI):

1. Latch the applied mode; log at Info: `Mode changed: uiComplexityMode=Advanced->Basic`.
2. Advanced -> Basic close set, each wrapped in its own try/catch (`InputLockManager.RemoveControlLock` fires `GameEvents.onInputLocksModified`; a throwing listener must not abort the loop - precedent `RouteCreationDialog.cs:466-480`): for the Settings-launched `testRunnerUI` (`spawnControlUI` left the set on 2026-12-31, when Basic got the window; `kerbalsUI` left the set with the 2026-09-22 re-ruling, `careerStateUI` with the 2026-09-27 removal of its window, `gloopsUI` with the 2026-10-05 removal of the Gloops recorder), set `IsOpen = false` and call `ReleaseInputLock()`; (until 2026-12-09 also `groupPicker.Close()`, removed with the group picker) and, from 2026-10-02 to 2027-01-01, the Logistics link picker (removed). Apply the tab clamp (7.4). Log one Verbose line per closed window (window name, whether it held a lock).
3. Basic -> Advanced: nothing to close. Windows reopen on demand with preserved state.
4. BOTH directions: request a one-shot height re-measure of the Settings window (`SettingsWindowUI.RequestHeightRemeasure`), the one window whose own content changes with the mode - Basic drops the Looping + Diagnostics + Sample Density sections and Advanced restores them, and its height is fixed with no resize handle, so without this it keeps dead space in Basic and clips in Advanced. Only the height is re-derived (x / y / width untouched); the request just sets a flag the next Layout pass consumes, so no control count changes mid-frame. That consume does TWO things, and the second is the load-bearing one: it drops the `GUILayout.Height` option AND hands GUILayout a zero-height rect. A GUILayout window resolves to `Max(passedHeight, contentMin)` - `GUI.CallWindowDelegate` seeds the window's layout group with `Width`/`Height` from the window's CURRENT rect before the caller's options are applied over it, so omitting Height alone leaves that seeded height standing and `GUILayoutUtility.LayoutSingleGroup` clamps an over-tall window straight back to itself: the window grows (the direction `contentMin` pushes) but never shrinks. Releasing the height resolves the clamp to `contentMin`, the true fit, both ways. The stored rect keeps its old height across that pass (`SettingsWindowPresentation.KeepStoredHeightAcrossFitPass`) because it is also the hit rect behind the window's CAMERACONTROLS lock. The consume waits for a pass with the bottom tooltip box down (the pointer sits on the mode toggle right after the click, and measuring then would bake in a height that vanishes with the tooltip). The Missions window is deliberately NOT re-measured: its height is player-owned (resize handle) and its tab bar sits above a scroll view that absorbs the freed space.

Notes on the close set:
- It is enumerated from `HiddenSurfaces(Basic)` PLUS the two review additions that do not map 1:1 to a surface: `testRunnerUI` (its launcher lives in the hidden Diagnostics section; without closing it, an open instance has no reopen path in Basic - the Ctrl+Shift+T shortcut opens the SEPARATE global `ParsekTestRunnerGlobal` window, which is never gated) and `groupPicker`.
- `RecordingsTableUI` itself is NOT closed (it survives as the Missions window); neither `StructureListWindowUI` instance is closed (the Mission Log and the Route History open from the Missions and Logistics rows, both kept), nor the Mission Profile (`MissionProfileWindowUI`, opened from the Missions rows in both modes).
- Do not copy `ParsekUI.Cleanup()` (`ParsekUI.cs:2047-2053`) as the enumeration source: it omits `logisticsUI` and `testRunnerUI`. The handler owns its own explicit list, and 13.1 has a test pinning that list to the lock-owning gated windows.
- A missed close self-heals in bounded time: `DrawIfOpen` keeps running ungated (7.1) and releases the lock next frame once `IsOpen` is false, and KSP clears all input locks on scene transition regardless.

### 7.3 First-run default (DECIDED; mechanism reworked after review)

The governing rule: **the mode is a saved preference, and a default must never change what an existing player already sees.** Basic is the default only where there is nothing to change, which is a new INSTALL. The decision (stored wins; Basic for new installs only; existing installs never changed) is settled; the review found the original per-save mechanism could not deliver it, so the mechanism below is install-level.

Resolution order, expressed by the pure seam `ResolveMode(int? storedValue, bool installHasParsekFootprint)`:

- **Stored value present -> use it, always.** This wins unconditionally. Once the player has a mode, no default logic runs again, in any version.
- No stored value AND no install footprint -> `Basic`. A genuinely new player, nothing to disrupt.
- No stored value AND an install footprint -> `Advanced`. An existing player updating into this feature; every window they used stays exactly where it was.

**The footprint is INSTALL-level, not per-save.** The settings store is per-install (`GameData/Parsek/PluginData/settings.cfg`, `ParsekSettingsPersistence`), so a per-save footprint would make the resolved default depend on which save happens to load first: an existing player whose first post-update load is a brand-new sandbox would resolve Basic and lose four windows on every veteran save. `installHasParsekFootprint` is true when ANY of:

1. Any `saves/<name>/Parsek/` directory exists (cheap `Directory.Exists` walk over the saves root; no `.sfs` parsing).
2. The CURRENT save's `SCENARIO{name=ParsekScenario}` node is populated (available for free in `ParsekScenario.OnLoad`; reuses `PreParsekBackup`'s authority concept).
3. The settings store already contains any stored keys (Parsek ran before this feature existed; the strongest cheap signal).

**The resolved default is persisted immediately.** When resolution runs (no stored value), the result is written back via `RecordUiComplexityMode` in the same step. Without this, resolution re-runs every session, and by session 2 a fresh install HAS a footprint (its own `Parsek/` sidecar dir and populated scenario node), silently flipping the new player from Basic to Advanced - exactly the "default changed what the player sees" failure this section exists to prevent. Persisting on first resolve makes resolution run at most once per install, ever, and makes "stored value present" the steady state.

**When it runs.** Once, at the first settings restore that finds no `uiComplexityMode` key, during a COLD `ParsekScenario.OnLoad` (the settings restore runs there, with the scenario node at hand). Never on warm OnLoads (rewind quickloads, scene changes) - by then the value is stored anyway.

The rejected alternative was defaulting Basic unconditionally: one line, but it silently removes four windows from every existing install on update, which reads as a regression rather than a simplification. The requirement is not "make everyone start in Basic", it is "make Basic the starting point for people who have no history to lose".

**Implication for phase 3.** The stored-value branch must be written and tested before the footprint branch, so that an absent key is the only path that can ever reach footprint resolution. Because the seam takes the stored value as an INPUT, `StoredValueAlwaysWinsOverFootprint` (section 13.1) genuinely fails if the precedence inverts; `ResolutionIsSticky` covers the persist-on-resolve rule.

### 7.4 Tab-index clamp

`RecordingsTableUI.selectedTab` is transient runtime state, not persisted, so this is a within-session concern only.

With `TabMissions = 0`, index 0 is valid and means Missions in both modes. The only out-of-range case left is a player sitting on the Recordings tab (index 1) when Basic is selected, and clamping that to 0 lands on Missions, which is both in range and the semantically right destination.

Putting Missions at index 0 makes the clamp a rare no-op rather than the common path: a player on the default tab never needs one.

Clamp in the deferred mode-apply step (7.2) and defensively on draw; the on-draw clamp reads the frame-latched mode, so it is deterministic within a frame (same result in Layout and Repaint) and layout-safe. Log the clamp at Verbose with old index, new index, and active tab count. Entering Advanced needs no clamp, since every Basic index is valid.

In Basic the tab bar renders zero tabs rather than a single one-button toolbar - `GUILayout.Toolbar` with one entry is visual noise; the window title (`Parsek - Missions`) carries the identity. `TabLabels` remains the single two-entry array (section 6.2); Basic simply skips drawing the toolbar and pins the dispatch to Missions. `VisibleTabCount(mode)` is the pure, testable expression of this rule.

One more Go to consequence (4.1a): the only production tab mover is `ShowMissionForRecording`, which writes `TabMissions` - the very index Basic clamps TO, so it can never produce a Basic-invalid selection. `ScrollToRecording` (no production caller) is the one that still writes `TabRecordings`; the defensive clamp covers it and any future caller regardless.

---

## 8. Edge Cases

1. **Window open when Basic is selected.** Force-closed and its input lock released (section 7.2). State preserved for the next Advanced session.
2. **Input lock leak.** A gated window that held a lock at hide time would soft-lock the player's mouse. `ReleaseInputLock()` is mandatory in the close handler (per-window try/catch, section 7.2), and is the highest-risk defect in this feature. Two backstops bound the blast radius: the ungated `DrawIfOpen` prologue releases the lock on the next frame once `IsOpen` is false (7.1), and KSP clears all input locks on scene transition. Neither excuses the handler: a leak would still cost the player up to a scene session.
3. **`selectedTab` out of range.** Only reachable from the Recordings tab (index 1) when Basic is selected. Clamped to 0 (Missions) in the deferred mode-apply and defensively on draw (section 7.4).
3a. **Window position reset by a rename.** If the window ID key `RecordingsTableUI.WindowIdKey` (`"ParsekRecordings"`) is changed along with the title, every player's saved window position and size for this window is silently discarded. The ID is deliberately excluded from the rename (section 4.2). A test cannot easily catch this; it is a review checklist item.
3b. **Timeline "Recordings" filter mistaken for the renamed button.** The Timeline's `Recordings` source toggle is an unrelated entry-type filter that correctly says "Recordings". A global find-and-replace would rename it and break the Timeline's filter labelling. Section 4.2 is the disposition table for every hit.
4. **Contextual window orphaned.** The Log window (`StructureListWindowUI`) can be opened from a Missions row, which stays visible in Basic. It remains reachable and is not gated. The Group picker is reachable only from the hidden Recordings tab, BUT an already-open picker survives the switch (it draws from `RecordingsTableUI.DrawIfOpen` regardless of tab) and could still mutate group assignments; the close handler calls `groupPicker.Close()` (section 7.2). It holds no input lock, so this is a reachability rule, not a lock rule.
5. **Route candidate banner in Basic.** Kept. It carries `Open Logistics` and `Dismiss`, both of which target a surface Basic keeps.
6. **No destructive data actions.** Settings has no data-management section in either mode: recordings are never player-deletable (a deletion breaks the timeline and the ledger), and the per-row Archive checkbox is the only way to stop seeing a recording.
7. **Scene differences.** The main window exists in exactly TWO scenes: FLIGHT (`ParsekFlight`) and SPACECENTER (`ParsekKSC`), both through the single `ParsekUI.DrawWindow` path; the Tracking Station has NO main window (`ParsekTrackingStation.cs` draws markers and the ghost menu only), so no gated window can be open in a scene where the Settings toggle is unreachable. The InFlight-only button (Real Spawn Control) depends on the scene and on a ghost being near, not on the mode.
8. **Harness and in-game tests.** Any in-game test that drives a gated window must either force Advanced for its duration or assert against the mode. Tests must not assume the Advanced set is present. Review audit result: NO existing in-game test opens or draws a gated window through the UI (they call mode-independent internal statics; `LogisticsTooltipEchoImguiTest` drives Logistics, which is kept), and the harness autorun path uses the ungated global `TestRunnerShortcut` window. Expect the phase-7 audit to confirm near-zero forcing is needed.
9. **Mode changed while a gated window is mid-drag / mid-resize.** The apply runs in `Update()`, decoupled from the click; it may therefore coincide with any window state. The close path must not assume the window was idle (it only sets `IsOpen` and releases the lock, both safe mid-resize).
10. **Toolbar button in Basic.** Unchanged. The launcher is not gated; only the main window's contents are.
11. **No mode switch is refused.** Neither option of the Settings toggle is ever greyed; a gated window that is open at the switch is force-closed with its state kept (section 7.2).
12. **Timeline Go to.** See section 4.1a: Go to targets the Missions tab through `ShowMissionForRecording`, so it is visible in both modes, and its gate key is its target's, `TabMissions`.
13. **Two test runner windows.** The Settings-launched `ParsekTestRunner` window is in the close set (no reopen path in Basic); the global Ctrl+Shift+T `ParsekTestRunnerGlobal` window is a separate window with a separate lock and is never gated (section 6.3).
14. **Auto-record has no control in either mode.** `autoRecordOnLaunch` / `autoRecordOnEva` / `autoRecordOnFirstModificationAfterSwitch` are hidden fields clamped on at load (Settings has no Recording section), so every mode records automatically and no player can turn it off; there is no manual recorder in either mode.
15. **A Recordings-tab-only flag reaching a Basic-kept surface.** `Recording.Hidden` (Archive) is written only from the Recordings tab, which Basic hides, and the Timeline (kept in Basic) never lists archived recordings. Section 4.4 accepts that an archive made in Advanced is undone only in Advanced: the Timeline carries no archive control, and the filter is never made mode-dependent.

---

## 9. What Doesn't Change

The visibility-only invariant (philosophy 1) protects all of the following. None of them read `uiComplexityMode`:

- Recording: `FlightRecorder`, auto-record on launch / EVA / first modification.
- Playback: `GhostPlaybackEngine`, ghost spawning, loop scheduling, map rendering.
- Logistics: route dispatch, delivery, hold and block states, candidate derivation.
- Ledger and career state: `LedgerOrchestrator`, recalculation, `KspStatePatcher`.
- Rewind: `RewindInvoker`, merge journal, supersede.
- Kerbal stand-in mechanics: reservations, retirement, displacement.
- The recording schema, sidecar layout, and `.sfs` contents beyond the settings node.
- Advanced-mode rendering, which stays byte-identical to today.

A grep gate is proposed in section 13.4 to enforce that the mode symbol appears only in UI draw paths.

### 9.1 Player-facing text that names a gated surface

One narrow extension of the gate's consumer set. A message telling the player to open a window whose launcher Basic has removed is worse than saying nothing: it is a 10-second on-screen instruction with no button behind it. So such text may vary by mode.

The rule is deliberately tight:

- The mode may change what a message SAYS, never whether it fires, what is detected, or what any action does. Everything past the wording is behavior the mode is not allowed to touch.
- Non-UI code must not name the mode enums. It asks a reachability question of the UI coordinator, which keeps the `IsVisible` read where every other one lives.
- Such an accessor is ITSELF one of the grep gate's scanned patterns (section 13.4). Without that, it would be a mode read wearing a plain-bool name: any file in the repo could consume it for any purpose and the gate would still report OK, which is precisely the rot the gate exists to prevent. With it, every consumer is a real hit that has to be allowlisted with a rationale, so the "wording only" rule is enforced by review at a place review actually happens rather than by prose alone.
- The message formatter itself stays pure and mode-blind: it takes a bool.

No text uses this today. The one that did, the proximity notification of Real Spawn Control (`SelectiveSpawnUI.FormatProximityNotification`, which dropped "Open Real Spawn Control" in Basic), says the same in both modes since the button is there in both (2026-12-31), and its accessor `ParsekUI.IsSpawnControlReachable` is gone.

The related case that is NOT this: a message naming a window that is visible in both modes but is the wrong place to send the player. `MergeDialog`'s post-merge seal guidance pointed at the "Recordings window" when Seal is actually reachable from the Timeline and from the Missions tab's Re-Fly cell. That is a plain wording fix with no mode read.

---

## 10. Out of Scope

- Restyling or relayout of any window. Section 17 proposes improvements; each ships separately.
- A per-window "show this window" checklist. Two named modes are the requested feature; a bespoke picker is more configuration, not less.
- **Conditional "appear once used" visibility for Logistics** (show the button only after a route or candidate exists, the pattern Real Spawn Control uses near a ghost). Considered and REJECTED: it inverts philosophy 7. A player who has never made a supply route is exactly the player who needs to see that supply routes exist; a button that appears only after you found the feature cannot introduce you to it. Real Spawn Control can use that pattern because its button appears exactly where it can be used: beside a recorded ship. Do not revive this for Logistics without revisiting philosophy 7 first.
- Per-save mode. The mode is a player preference, not save state.
- A first-run onboarding panel (section 17.4), which is a separate feature with its own design.
- Any third mode.

---

## 11. Backward Compatibility

No recording-schema or ledger change. `CurrentRecordingFormatVersion` and `CurrentRecordingSchemaGeneration` are untouched. A save written by a build with this feature loads on a build without it (the unknown settings key is ignored), and vice versa (the missing key resolves through `ResolveMode`, section 7.3). No migration path is needed.

---

## 12. Diagnostic Logging

### 12.1 Subsystem tags

| Tag | Owns |
|-----|------|
| `[UI]` | mode changes, gated-surface skips, window auto-close on mode change |

The existing `[UI]` tag is correct here; this feature introduces no new subsystem.

### 12.2 Logged events

| Event | Level | When | Context |
|-------|-------|------|---------|
| Mode changed | Info | Deferred apply (Update), after a toggle click | `previous->next` |
| First-run default resolved | Info | First settings restore with no stored value; at most ONCE per install (persisted on resolve, 7.3) | `installHasParsekFootprint` with which of the three signals fired, chosen mode, `persisted=true` |
| Window auto-closed on mode change | Verbose | Advanced -> Basic, per closed window | window name, whether it held an input lock |
| Close-handler exception swallowed | Warn | Per-window try/catch caught | window name, exception type + message |
| Tab index clamped | Verbose | Deferred apply or draw | old index, new index, active tab count |
| Gated surface skipped | (none) | per draw | Deliberately NOT logged: this is a per-frame path and would spam. The mode-change line is sufficient to reconstruct which surfaces were hidden. |

---

## 13. Test Plan

### 13.1 Unit tests (`Source/Parsek.Tests`)

- **`AdvancedShowsEverySurface`** - `IsVisible(s, Advanced)` is true for every `UiSurface` value, walked by reflection over the enum. Fails if a new surface defaults to hidden in Advanced.
- **`BasicHidesExactlyTheDocumentedSet`** - `HiddenSurfaces(Basic)` equals the section 4 set exactly. Fails on silent scope drift in either direction.
- **`BasicKeepsCoreLoopSurfaces`** - Timeline, Logistics, Settings, and TabMissions are visible in Basic. This is the philosophy-3 guard.
- **`ResolveModeUsesFootprintOnlyWhenNoStoredValue`** - stored null: footprint true -> Advanced, false -> Basic.
- **`StoredValueAlwaysWinsOverFootprint`** - `ResolveMode(stored, footprint)` returns the stored mode unchanged for BOTH footprint values, including the stored-Advanced-with-no-footprint and stored-Basic-with-footprint crossings. Genuinely falsifiable because the stored value is a seam INPUT (section 7.3); it fails if footprint logic is ever allowed to override a saved preference.
- **`ResolutionIsSticky`** - after a no-stored-value resolution, the resolved mode is recorded (via the `SetStored...ForTesting` / `GetStored...` seams), so a second resolution sees a stored value and the footprint no longer matters. Guards the session-2 flip failure of section 7.3.
- **`OutOfRangeStoredValueResolvesToAdvanced`** - the clamping accessor maps any out-of-range int to Advanced (fail-open, section 6.2).
- **`EverySurfaceIsDecided`** - reflection walk asserting `IsVisible` throws on an unhandled enum value (the documented contract, section 6.1), so adding a `UiSurface` without a Basic decision fails the build rather than defaulting silently.
- **`EverySurfaceKeyHasAtLeastOneEnforcementSite`** - source scan over `Source/Parsek/**.cs` (excluding the decision point itself) asserting every `UiSurface` value is read at a draw site as `IsVisible(UiSurface.<Key>, ...)`. Without it a key classified "keep" could have no call site at all and the gate table would describe a gate the product does not apply, invisibly, because the unenforced answer agrees with the enforced one. The scan matches whitespace-tolerantly: `TimelineWindowUI` wraps `IsVisible(` onto the line before its `UiSurface.TabMissions` argument, and a contiguous scan read that real site as a missing one.
- **`TabIndexClampsIntoRange`** - clamp helper over both modes' visible tab counts, including the index-1-into-Basic case.
- **`MissionsIsTheDefaultAndFirstTab`** - asserts `TabMissions == 0`, that `selectedTab` initializes to it, that `TabLabels[0]` is "Missions" (single array, section 6.2), and that `VisibleTabCount(Basic) == 0` / `VisibleTabCount(Advanced) == 2`. Requires the constants and `TabLabels` to be `internal` (6.2). Fails if a future edit reorders the tabs back, which would silently restore the Recordings tab as the landing view and re-widen the clamp case of section 7.4.
- **Section 4.5 Settings half** - `SettingsSectionGateWiringTests.LoopingSectionIsGatedWithItsSeparator` (the section + its trailing separator sit inside the gate) and `TheAutoLoopClickAwayCommitIsGatedAndDropsTheEditInBasic` (the click-away commit is the `else` of the gate, the hidden branch ends the edit through the shared teardown, and the latch is read before the check). `NoOtherSettingsSectionIsGated` pins the count at three gated sections plus that one edit-state read.
- **Section 4.6 Logistics route tuning** - `LogisticsRoutePresentationTests` (the gate in both modes, the Basic sort fallback for the Advanced-only Runs column, Send-armed routes kept in the Active table while they send, with a live Cancel before launch and a greyed Delivering... in flight, the merged Status cell including a held PAUSED route, the Missions countdown and its dated hover, the dated detail sentences, InvariantCulture under de-DE) plus two source gates in `TableRowInsetAlignmentTests` (the header and every row read ONE latched `drawTuning`, so Layout and Repaint draw the same columns; Delete sits in the detail block and the candidates keep their own Actions width).
- **Section 4.5 loop-control gate** - `MissionsWindowLoopGateTests` (3 cells over `MissionsWindowUI.ShowsLoopAuthoringControls`: hidden in Basic and kept in Advanced; derived from `UiSurfaceVisibility.IsVisible` rather than a private second opinion; and the scope guard that hiding the controls does not hide the Missions tab or its launcher). The four draw sites are IMGUI callbacks with no headless seam, so the shared decision they read is what is pinned; `BasicHidesExactlyTheDocumentedSet` covers the key's membership in the hide-set.
- **`RecordingStoragePathsAreUnaffectedByRename`** - asserts `RecordingPaths` still resolves the `Parsek/Recordings` directory (`RecordingPaths` already has xUnit precedent). Guards the section 4.2 trap where an over-eager rename orphans every recording on disk.
- **`CloseHandlerCoversEveryGatedLockOwner`** - pins the section 7.2 close set: every lock-owning window whose launcher Basic hides (settings-launched test runner; spawn control until 2026-12-31, kerbals until 2026-09-22, career until its removal 2026-09-27, gloops until its removal 2026-10-05) appears in the handler's list (the group picker and the Logistics link picker left it when they were removed, 2026-12-09 and 2027-01-01). Guards the drift failure the existing `Cleanup()` sweep exhibits (it omits two windows).
- **`ScrollToRecordingSelectsRecordingsTab`** - phase 1 guard for section 4.1a, asserting the explicit `selectedTab = TabRecordings` write. After the 4.1a revision it guards the Recordings tab's own navigation API rather than a live cross-link; the cross-link's own cells live in `TimelineGoToMissionTests` (happy path, tab move off Recordings, mid-scene default-mission seeding, original-not-clone pick, the three Archive-filter rules, the three headless-reachable failure paths, the stale-target clear, the gate key in both modes, and a source-text gate over both button sites). The fourth failure path - target armed but never drawn - is draw-loop-only and has no headless cell.
- **Section 4.4 archive on the Timeline** - `TimelineArchivedRowsTests` (6 cells: an archived recording contributes no rows, the unarchived control does, a mixed list keeps exactly the unarchived flight, the Recordings tab's `HideActive` filter in either position does not reach the Timeline, and the collector's `hidden=` diagnostic) plus `TimelineNoArchiveControlTests` (3 source-text cells over `TimelineWindowUI.cs`, comments stripped: no `"Archived"` control, no read or write of `GroupHierarchyStore.HideActive`, no `[archived]` row marker). The seam side is `TestCommandUiWindowStateTests.TheArchivedKeyIsRejectedOnTheTimeline`. No mode cell is needed or wanted: 4.4 reads no mode, and the existing 13.4 grep gate is what proves it.

### 13.2 Log-assertion tests

- **`ModeChangeLogsTransition`** - captures via `ParsekLog.TestSinkForTesting`, asserts the `[UI]` line contains both old and new mode. Catches silent removal of the transition diagnostic.
- **`AutoCloseLogsPerWindow`** - asserts one Verbose line per closed window on Advanced -> Basic.

Both classes need `[Collection("Sequential")]` per the `ParsekLog` static-state rule.

### 13.3 In-game tests (`InGameTests/`)

New category `UiComplexityMode`:
- **`BasicModeReleasesInputLocks`** - open every gated window in Advanced, switch to Basic THROUGH THE SETTER SEAM (section 6.2; writing the field directly bypasses the close handler and tests nothing), let the deferred apply run, assert no Parsek input lock remains held. This is the edge-case-2 regression guard and the most valuable test in the set.
- **`ModeRoundTripPreservesWindowState`** - set state in a gated window, round-trip Basic and back via the seam, assert state survived.
- **`AdvancedRenderParityAfterRoundTrip`** - assert the Advanced main-window control count is unchanged after a Basic round trip.
- Settings flip/restore follows the existing try/finally pattern (the pattern the retired `RouteLineDrawInGameTest` used), with the seam call replacing the raw field write for the mode itself.

Existing in-game tests that drive gated windows must force Advanced for their duration (edge case 8). The review audit found none that currently do (edge case 8); the phase-7 audit re-confirms this rather than assuming it.

### 13.4 Grep gate

`scripts/grep-audit-ui-complexity-mode.ps1`, modeled on `scripts/grep-audit-ers-els.ps1` specifically (allowlist file with directory-prefix entries, exit codes 0/1/2, scan root `Source/Parsek` - which makes "tests allowed" free), NOT on the zero-reference gates (`grep-audit-active-leg-recordings.ps1` hardcodes per-file patterns). Run from an xUnit test in the `GrepAuditTests` style (pwsh-on-PATH check with graceful skip, 60s timeout, exit-code assert, repo-root walk-up): assert `uiComplexityMode` and `UiSurfaceVisibility` appear only in `Source/Parsek/UI/**`, `Source/Parsek/InGameTests/**` (the phase-7 `UiComplexityMode` in-game category legitimately drives the mode through the setter seam, and unlike `Source/Parsek.Tests` it lives inside the `Source/Parsek` scan root), `ParsekUI.cs`, `ParsekFlight.cs` and `ParsekKSC.cs` (the two deferred-apply hosts), and `ParsekSettings*.cs`. `ParsekScenario.cs` is deliberately NOT allowlisted: the 7.3 footprint resolution keeps the mode symbols out of it by passing the scenario-node signal as a bare bool into the persistence layer (the scenario knows "is my node populated", not "what is the mode"). Enforces the section 9 invariant mechanically, so a future change cannot quietly make recording or dispatch mode-dependent.

---

## 14. Implementation Phasing

| Phase | Scope | Notes |
|-------|-------|-------|
| 1 | Recordings -> Missions rename + tab reorder + Go to tab-select fix (sections 4.1, 4.1a) | Independent of the mode gate and applies to BOTH modes, so it lands first and alone. User-visible: needs a CHANGELOG entry in its own commit. Verify the section 4.2 must-not-rename table before committing. Guard tests land IN this commit: `MissionsIsTheDefaultAndFirstTab`, `RecordingStoragePathsAreUnaffectedByRename`, `ScrollToRecordingSelectsRecordingsTab`. |
| 2 | `UiComplexityMode.cs`: enum, surfaces, pure `UiSurfaceVisibility` + `ResolveMode` + unit tests | No behavior change; pure core lands green before any draw site moves |
| 3 | `ParsekSettings` field + full persistence wiring + install-footprint resolution + Settings toggle UI + setter seam | Toggle live and persisting, gates not yet wired. Stored-value branch written and tested BEFORE the footprint branch; persist-on-resolve included (section 7.3). |
| 4 | Main-window button gates + separator spacing + frame-latched mode apply skeleton | The visible payoff, four buttons in Basic. The Update-side latch lands here since the first gate needs it. |
| 5 | Tab-bar gate in Basic + tab clamp + Go to button gate | Smaller than it was pre-rename: phase 1 already put Missions at index 0 |
| 6 | Settings section gates (Looping, Diagnostics, Sample Density) | Test Runner Ctrl+Shift+T global window stays live; only the Settings-launched instance loses its launcher |
| 7 | Mode-change close handler + input-lock release + in-game tests | Edge case 2, the highest-risk item. Explicit per-window close list (NOT `Cleanup()` as source, NOT a pre-landed base-class refactor - section 17.1), `CloseHandlerCoversEveryGatedLockOwner` pins it. |
| 8 | Grep gate + doc updates (CHANGELOG, todo, this doc status) | |

Phase 1 is deliberately first and standalone. It is the only phase whose effect is visible to existing Advanced users, so isolating it in one commit keeps it revertable without unwinding any of the mode work, and keeps its CHANGELOG entry honest about who is affected. (Revertability is scoped to the landing window: once phase 5 lands, the clamp and zero-toolbar logic assume Missions == 0, so a later phase-1 revert would touch gate code too.)

Phases land as sequential commits on this one branch and release together; no release ships between phases. That is why the phase-3 "toggle live before gates exist" intermediate state is acceptable - no player ever sees it (the repo precedent for intermediate landings is inert-INTERNAL states; a visible inert control would not pass on its own).

New source files: `Source/Parsek/UI/UiComplexityMode.cs`, `Source/Parsek.Tests/UiComplexityModeTests.cs`, `scripts/grep-audit-ui-complexity-mode.ps1`.

---

## 15. Open Questions

### 15.1 Timeline tier filters

The Timeline's filter area is two or three rows of up to six buttons (views, the selected view's context toggles when it has any, time range). Whether those should collapse in Basic is a within-window simplification, deliberately deferred out of v1 (which gates whole surfaces only). Flagged because Timeline is the window a Basic player uses most.

---

## 16. Code Layout

| Concept | Code |
|---------|------|
| Mode enum + surfaces + predicate + `ResolveMode` | `Source/Parsek/UI/UiComplexityMode.cs` |
| Persisted value | `ParsekSettings.uiComplexityMode` + clamping accessor, `ParsekSettingsPersistence` (full bool-setting-analog wiring, section 6.2) |
| Setter seam (all mode writes) | `ParsekUI.SetUiComplexityMode` (section 6.2) |
| Frame-latched deferred apply | controller `Update()` (`ParsekFlight` / `ParsekKSC`), section 7.2 |
| Toggle UI | `UI/SettingsWindowUI.cs` (`Interface` section, drawn first) |
| Main-window gates | `ParsekUI.DrawWindow` |
| Tab gates + order + clamp | `RecordingsTableUI.TabMissions` / `TabRecordings` / `TabLabels` / `VisibleTabCount` / `ClampTabIndexForMode` |
| Missions loop-control gate | `MissionsWindowUI.ShowsLoopAuthoringControls` (section 4.5) |
| Go to cross-link fix + gate | `UI/RecordingsTableUI.ShowMissionForRecording`, `UI/MissionsWindowUI.RevealMissionForRecording`, `UI/TimelineWindowUI.DrawEntryRow` (section 4.1a) |
| Archive on the Timeline (section 4.4) | `Timeline/TimelineBuilder.CollectRecordingEntries` (the `Recording.Hidden` skip); `UI/RecordingsTableUI.NotifyTimelineOfArchiveChange`; the Recordings tab's filter state `GroupHierarchyStore.HideActive` |
| Names (button, title, tooltips) | `ParsekUI.DrawWindow`, the `RecordingsTableUI` window title, `TimelineWindowUI.GetGoToMissionTooltip` |
| Rename exclusions | `RecordingsTableUI.WindowIdKey` (window ID), log strings (section 4.2 blanket rule), `RecordingPaths.cs` (storage), the Timeline `Recordings` source toggle (unrelated filter) |
| Mode-change close handler | `ParsekUI.CloseGatedWindowsForBasic` over `BuildGatedWindowCloseSet` (explicit per-window list, section 7.2) |
| Invariant enforcement | `scripts/grep-audit-ui-complexity-mode.ps1` |

---

## 17. Separate UI Improvement Proposals

Independent of the Basic/Advanced feature. Each would ship as its own change; none is assumed by this design. Ordered by value against the "too complicated" complaint.

### 17.1 Extract shared window chrome (highest structural value; NOT a prerequisite)

EIGHT files independently implement the same window scaffolding: `*HasInputLock`, `isResizing*`, `IsOpen`, `ReleaseInputLock`, `IsMouseOverOpenWindow` (`KerbalsWindowUI`, `LogisticsWindowUI`, `RecordingsTableUI`, `SettingsWindowUI`, `SpawnControlUI`, `StructureListWindowUI`, `TestRunnerUI`, `TimelineWindowUI`). A shared `ParsekWindowBase` would remove eight copies of the same lifecycle.

Review verdict (settled for this feature): do NOT pre-land this refactor before phase 7. The windows are instance classes with uniform chrome shape but non-uniform signatures (`DrawIfOpen(Rect)` vs `(Rect, ParsekFlight, bool)` vs `(Rect, MonoBehaviour)`; Timeline's close routes through `CloseWindow()` with warp-date persistence while Kerbals is a plain field set), so the extraction is a mid-size refactor of hot IMGUI paths inside a feature whose core invariant is "Advanced stays byte-identical". The de-risking it promised is achieved more cheaply by the explicit per-window close list + `CloseHandlerCoversEveryGatedLockOwner` (section 7.2), backstopped by the ungated `DrawIfOpen` self-heal (7.1). Ship the feature first; extract afterwards if ever.

### 17.2 Main window has no visual grouping

Five or six buttons in a flat stack with only blank-space separators and no labels. Group headers would make the launcher scannable. Cheap, and it helps Advanced users, who are not served by the mode toggle at all.

### 17.3 No search or filter in the Recordings table

Verified: the only `TextField` uses in `RecordingsTableUI` are rename and loop-period editing. With many recordings the table is a long scroll with sort as the only narrowing tool. A single name-filter field is a small change with a large effect. The same argument applies to the Missions tab (sort and the per-mission collapse caret, but no name filter), which is the primary landing view in both modes; if this ships, cover both tabs.

### 17.4 First-run onboarding

A one-time panel stating the three-step loop (fly, commit, rewind) with a "Show advanced features" action that flips the mode. Pairs naturally with this feature and addresses the underlying problem (players do not know what the mod wants them to do) rather than only the symptom (too many buttons). Deferred as its own design.

### 17.5 Toolbar button carries no state

The Logistics button tints red for hard-broken routes, but only once the main window is open. A player with the window closed has no signal. Tinting the ApplicationLauncher icon (registered by `ParsekFlight` and `ParsekKSC`) would surface the error where it can actually be seen. Applies in both modes.

### 17.6 Settings is one long scroll

Five sections in Advanced, no folds. The codebase already has caret and foldout helpers in `RecordingsTableUI`. Collapsible sections, with `Interface` open by default, would shorten it. Mostly mitigated by this feature (Basic draws two sections), so low priority.

### 17.7 "Recordings" versus "Missions" naming (RESOLVED, now in scope)

Folded into the feature proper: the Missions naming and tab order apply in both modes. See section 4.1 for the decision, 4.2 for the strings excluded from it.

### 17.8 Mission-level ghost-visibility toggle (follow-up for the section 4.3 limitation)

A per-mission (or per-composition-row) control in the Missions tab that writes `Recording.PlaybackEnabled` for the mission's recordings, giving Basic players retroactive "hide this ghost" without the raw table. Deliberately NOT in this feature: it is a new control visible in both modes, which philosophy 6 forbids here. Design questions for its own change: mission-level vs row-level granularity, interaction with the include checkboxes (loop intervals vs playback enable are different axes), and whether debris follows the parent toggle. Until it ships, section 4.3 documents the limitation.
