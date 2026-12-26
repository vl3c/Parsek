# SGH-3: a probe's ghost where a section recorded beside its ship ends after its last sample

Written 2026-12-26 (todo REWATCH-ENDS-IN-SECTION-TAIL-HOLE). The owner's rewatch of a mission with four probes ended
when the first probe's ghost was hidden for one frame. The lane plays a made-up probe through such holes with the real
engine and positioner. The first flight (2026-12-25_2213) was red through the test's own data: its points said
"0 m above the ground", so the ghost was drawn on the ground, 422 m under the path. It was hidden in 0 of 77 frames.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SGH-3-section-tail-hole | operator by the calibration discipline (stock-minimal, `mun-landing-recorded-v4`) | **LIVE-PROVEN 2026-12-26 (2026-12-25_2224, 61 s).** In-game category `SectionTailHole`, 2 cells (the second: `2026-12-26-seam-carry.md`): the ghost is drawn in every frame, within 1 m of its path, through a hole of 0.04 s before a section with samples and one of 1 s before an orbit. Flown: 77 frames, 32 of them in the holes, 0 hidden, 0.000 m off the path. | - |
