# Parsek Architecture (Index)

High-level orientation for anyone new to the codebase. This doc deliberately stays short: it shows the component picture and points at the live, per-subsystem design docs that hold the real detail. When details rot, they rot there — not here.

Historical note: the original 0.4.3-era architecture spec (class-level pseudo-code) now lives at [`dev/done/parsek-architecture-v0.4.3.md`](dev/done/parsek-architecture-v0.4.3.md) as a snapshot of early conceptual thinking. Class names in that document do not match current code.

---

## Block diagram

```
                                Player (KSP)
                                     |
         +---------------------------+-----------------------------+
         |                           |                             |
         v                           v                             v
   ParsekFlight               ParsekKSC / ParsekTrackingStation            Stock KSP events
  (Flight + Map scene)       (KSC + Tracking Station)         (contracts, funds,
                                                               parts, facilities,
                                                               crew, milestones)
         |                           |                             |
         v                           v                             v
  +----------------+         +--------------------+       +--------------------+
  | FlightRecorder |         |  GameStateRecorder |       |  KspStatePatcher   |
  | - trajectory   |         |  - career events   |       |  - restore KSP     |
  |   sampling     |         |  - resource deltas |       |    state on load/  |
  | - part events  |         |  - milestones      |       |    revert/rewind   |
  | - commit+snap  |         +--------------------+       +--------------------+
  +----------------+                     |                           ^
         |                               v                           |
         |                       +-------------------+                |
         |                       | LedgerOrchestrator|                |
         |                       | + 8 modules:      |                |
         |                       |   Funds, Science, |----------------+
         |                       |   Reputation,     |
         |                       |   Contracts,      |
         |                       |   Strategies,     |
         |                       |   Facilities,     |
         |                       |   Milestones,     |
         |                       |   Kerbals         |
         |                       +-------------------+
         |                               |
         v                               v
  +----------------+             +-----------------+
  | RecordingStore |             |    Ledger       |
  | (sidecar files |             | (GameAction     |
  |  .prec, .craft)|             |  list, source of|
  |                |             |  truth per save)|
  +----------------+             +-----------------+
         |                               |
         +-------+------------------+----+
                 |                  |
                 v                  v
        +------------------+  +------------------+
        | GhostPlayback    |  | ParsekScenario   |
        | Engine           |  | (save/load glue) |
        | - ghost vessel   |  +------------------+
        |   spawn/despawn  |
        | - trajectory &   |
        |   event replay   |
        | - loop / overlap |
        | - WatchMode      |
        +------------------+

    -------------------------- UI layer --------------------------
      ParsekUI (main window + launcher column)
         -> Timeline, Missions (Missions + Recordings tabs),
            Logistics, Kerbals, Real Spawn Control (flight),
            Settings. Inventory:
            dev/design-gui-inventory.md
```

Supply routes (`Logistics/`) keep their own store and event log in the PARSEK node and replay a mission through the loop engine; they write no ledger rows.

The windows draw from the stores above and keep no career state of their own. They also act: rename, loop, archive, seal, rewind, warp, make and trim routes, change settings. Each action goes through its owning class, never by editing a store from a window. Cache invalidation fans out through a single event (`LedgerTimelineSignal.OnTimelineDataChanged`) after every recalculation walk.

---

## Subsystem design docs

Each of these is the authoritative source for its area. This index doesn't duplicate their content.

- **Flight recorder + ghost playback**: [`parsek-flight-recorder-design.md`](parsek-flight-recorder-design.md) — trajectory sampling, part-event capture, commit/discard, ghost spawn/despawn, loop and overlap semantics, watch mode.
- **Recording finalization reliability**: [`parsek-recording-finalization-design.md`](parsek-recording-finalization-design.md) — terminal-state and synthetic-tail contract for scene exit, crash, vessel unload/delete, background recordings, and Rewind-to-Separation dependencies.
- **Timeline**: [`parsek-timeline-design.md`](parsek-timeline-design.md) - timeline entry model, significance tiers, views and Career categories, source toggles, time-range filter, row actions.
- **Game actions & career resources**: [`parsek-game-actions-and-resources-recorder-design.md`](parsek-game-actions-and-resources-recorder-design.md) — how KSP career events become `GameAction` ledger entries, resource module semantics, recalculation engine, action replay.
- **Logistics / Supply Routes**: [`parsek-logistics-supply-routes-design.md`](parsek-logistics-supply-routes-design.md) - stock-first Supply Runs and Supply Routes; dock / transfer / undock (and claw / grapple) validation, non-KSC origins, pickup and mixed windows, multi-stop / multi-origin / round-trip linking, and inter-body routes.
- **Missions (whole-mission looping)**: [`parsek-missions-design.md`](parsek-missions-design.md) - group a recording tree into a mission and loop it as a unit; launch-window periodicity / phase-locking, interplanetary transfer re-aim, and destination-SOI arrival holds. Logistics routes are built on this layer.
- **Map / Tracking-Station ghost rendering**: [`parsek-ghost-trajectory-rendering-design.md`](parsek-ghost-trajectory-rendering-design.md) - the flight-scene ghost-geometry pipeline (smoothing / anchor-correction / terrain / outlier); the map / Tracking-Station draw layer is covered by [`dev/design-map-ts-render-architecture.md`](dev/design-map-ts-render-architecture.md).
- **Rewind to Separation (v0.9)**: [`parsek-rewind-to-separation-design.md`](parsek-rewind-to-separation-design.md) — re-fly unfinished sibling missions from a past multi-controllable split. Effective-state model (ERS / ELS), append-only supersede relations, session-suppressed subtree, journaled staged merge, post-load strip, broad reviewed-career tombstone scope.
- **Window structure (all windows)**: [`dev/design-gui-inventory.md`](dev/design-gui-inventory.md) - what each window draws; [`dev/design-ui-basic-advanced.md`](dev/design-ui-basic-advanced.md) - what Basic hides; [`dev/design-gui-kerbals-window.md`](dev/design-gui-kerbals-window.md) - the Kerbals window.
- **Far watch (camera drone, live follow)**: [`dev/design-far-watch.md`](dev/design-far-watch.md) - watching any flying ghost past 200 km and at any body through a temporary drone vessel.
- **Mission Profile**: [`dev/design-mission-profile.md`](dev/design-mission-profile.md); how a flight is cut into rows: [`dev/design-split-rule-v4.md`](dev/design-split-rule-v4.md); map lines by section: [`dev/design-map-lines-by-section.md`](dev/design-map-lines-by-section.md).
- **Mission Rewatch**: [`dev/design-mission-rewatch.md`](dev/design-mission-rewatch.md).
- **Saves**: [`dev/design-save-format-policy.md`](dev/design-save-format-policy.md) (formats), [`dev/design-load-restores-the-save.md`](dev/design-load-restores-the-save.md) (what F9 and Load do), [`dev/design-uninstall-gap-takeover.md`](dev/design-uninstall-gap-takeover.md) (played without Parsek in between).
- **Vessel and mission names**: [`dev/design-vessel-and-mission-names.md`](dev/design-vessel-and-mission-names.md).
- **All supply route documents and rulings**: [`dev/supply-routes-index.md`](dev/supply-routes-index.md).
- **Multiplayer (Space Race, own branch)**: [`dev/design-competitive-multiplayer.md`](dev/design-competitive-multiplayer.md).

Completed design specs (now implementation-historical) live under [`dev/done/`](dev/done/). Recent ones worth knowing:

- `design-committed-action-replay.md` — how committed game actions replay on rewind.
- `design-going-back-in-time.md` — rewind data model and safety rules.
- `design-mission-tree.md` — tree / group structure for related recordings.
- `design-timeline.md` — implementation-level spec companion to the live `parsek-timeline-design.md`.
- `design-camera-follow-ghost.md`, `design-restore-points.md`, `design-orbital-rotation.md`, `design-reentry-fx.md`.

---

## Entry points by KSP scene

| Scene | Class | What runs |
|---|---|---|
| Flight / Map | `ParsekFlight` | Recorder, ghost playback engine, watch mode, UI, toolbar button |
| KSC | `ParsekKSC` | UI, game-state recorder, toolbar button, ghosts near the Space Center, ships that become real at the end of their flight |
| Tracking Station | `ParsekTrackingStation` | Ghost ProtoVessel + icon presence, ghost CommNet, the ghost Warp to Spawn popup (no Parsek window or toolbar button) |
| (save/load glue) | `ParsekScenario` | All persistence: committed recordings, game-action ledger, milestones, kerbal slots |

The `KspStatePatcher` runs during save-load and after rewind to restore stock KSP state (funds, reputation, science, facilities, contracts, crew) to match the ledger's committed position.

---

## File inventory

The canonical, up-to-date map of key source files and their contracts is maintained in `.claude/CLAUDE.md` ("Key source files"; mirrored byte-for-byte at the repo-root `AGENTS.md`). That file is updated as a matter of routine when subsystems move; this index deliberately does not duplicate it.

---

## Invariants worth remembering

- `Ledger.Actions` is the single authoritative source of career-state truth per save. Modules hold terminal-state snapshots derived from walking the ledger.
- Recording format 1, schema generation 4 is the 1.0 save-format baseline. New recordings are format 2 since 1.0.5 (`RecordingSchema.CurrentRecordingFormatVersion`, `docs/dev/design-recorder-format-step.md`). Every versioned format is registered in `SaveFormat.cs` and every build loads every 1.0+ save: a shape change bumps its format and ships an upgrade step, and data newer than the build is held and written back (a recording tree inert, the ledger held). Pre-1.0 saves load best effort; recordings stamped below the baseline are rejected (`RecordingStore.IsRecordingSchemaCompatible`). Policy: `docs/dev/design-save-format-policy.md`. The legacy v5 world-offset RELATIVE contract was purged in PR #916, leaving a single current RELATIVE contract.
- All recordings are tree recordings; the standalone format was removed in PR #214.
- Save-file writes go through sidecar files under `saves/<save>/Parsek/Recordings/` (`.prec`, `_vessel.craft`, `_ghost.craft`; the legacy `.pcrf` ghost-geometry file is no longer written). Only lightweight metadata + mutable state live in `.sfs`.
- KSP surface-frame rotation is stored unconditionally surface-relative since the format reset.
