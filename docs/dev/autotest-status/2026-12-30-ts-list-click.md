# H23 and PP-133: a click on a ghost in the Tracking Station list opens no popup

No new lane. The owner's ruling of 2026-12-30 (todo TS-LIST-CLICK-OPENS-GHOST-POPUP) turned what two H23
cells and the PP-133 cell required of a list row click: the map focuses the ghost and its popup stays
closed for 40 frames, longer than an icon click's popup intent lives. H23's cell also clicks the row over
the popup an icon click just opened, which closes it. The icon click must still open the popup.

- H23-tracking-station (stock-minimal): totals unchanged (14, 13 passed, 1 skipped). Green 2026-12-30, `2026-12-30_2123` (68 s) at db1195952b.
- PP-133-tracking-station-evolved-list (modded-parts): Tracking Station Evolved's own rows. Green
  2026-12-30, `2026-12-30_2125` (139 s) at db1195952b.
