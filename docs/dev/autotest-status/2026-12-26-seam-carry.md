# SGH-3 widened: a ship that undocks is drawn until the two ships after it are

Written 2026-12-26 (todo SHIPS-BLINK-AT-DOCK-SEAM). No new lane: a second cell in the category `SectionTailHole`, flown by
SGH-3. The real engine and flight positioner play a made-up ship that undocks into two, with 0.12 s that no recording covers.
In every frame a ship is drawn, within 1 m of the straight path, and never the old one together with both new ones; once as a
plain flight and once as the second round of a mission loop. LIVE-PROVEN `2026-12-26_0006` (952089e5, 55 s): 61 frames each way, 5 in
the gap, no frame without a ship, none with old and new together, 0.003 m off the path.
