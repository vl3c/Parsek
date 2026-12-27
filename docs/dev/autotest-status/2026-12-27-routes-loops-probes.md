# MRW-28, IR-19, LSD-26, PRB-1 and CX-7: routes and loops through a rewatch, a warp back and a lost station, probes released one by one, a kerbal who stands still

Authored 2026-12-27 from a reading of the code for what no single-player lane plays; each row says whether it has flown. Every one is
seam only, on a committed fixture, with no retry. The regexes were matched offline against lines built from the C# format
strings; numbers no run has measured are named in each spec as read on the first flight.

Three in-game categories no lane had run get one: `GuiMock` rides at the end of IR-19 (the seam opens the Parsek
window first, which is what its cells need at the Space Center), `LadderGhost` and `ForeignAnchor` in PRB-1. Their totals are
pinned and the split is interim until the first green flight; a skip reds. `MissionRewatch` still has no lane: a batch in FLIGHT
ends by loading its baseline, which the scene-load gate of a rewatch refuses and answers by ending the visit.

LSD-26 recovers the station with the seam's `CleanVessel` (its first use in a lane), not from the Tracking Station: stock
recovers only a landed or splashed vessel there, and this station orbits. A reading `StationReadHold` keeps over a scene
change while the station is taken away in between is therefore held by xUnit alone.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MRW-28-rewatch-while-a-route-runs | operator by the calibration discipline (stock-minimal, `rover-route-recorded`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0429`, 194 s). A supply route runs while a pad hop is flown and committed; the player rewatches the hop, watches it to its end and returns. The visit leaves the career unchanged (careerCompare), and the deliveries after it come once each: two completed, none skipped, the tank at 195.2 | D14 sandbox, scene-flight (boot only until green) |
| IR-19-timeline-warp-back-with-a-route-on | operator by the calibration discipline (stock-minimal, `rover-route-recorded`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0432`, 89 s). The Timeline's Warp to goes forward over four docks of a running route, back before them, over them again (one at 10x, three by the button), and back to just after the first: at every stop the route's counters and the target's tank are those of that date, each delivery applied once. Then `GuiMock`, `total=4`, split interim | D14 sandbox, scene-flight (boot only until green) |
| LSD-26-looped-dock-station-recovered | operator by the calibration discipline (stock-minimal, `bdock-relative-recorded`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0122`, 358 s). The real station of a looped dock is recovered 20 s into a launch. The loop reads it `class=Gone`, keeps its launch, goes on over the recorded orbit through the Space Center and a load, draws the recorded docked pair at the dock and has a later launch; it never reads the station as there again | D14 sandbox, scene-flight (boot only until green) |
| PRB-1-probes-released-one-by-one | operator by the calibration discipline (stock-minimal, `satellite-carrier-lko`) | **Authored 2026-12-27, not flown yet.** Four probes released five seconds apart, visited twice round by the map's Switch To, one moved 20 km up while the player is on the carrier; after commit, save, load and two more visits all five ships live once each, by the pids of the release, on the orbit their recording ends on, with no ghost chain and no claim by their own tree; the last visit is no Separation row of the Timeline. `LeafVesselPlacement`, `LadderGhost`, `ForeignAnchor`, `total=1` each, split interim | D14 kerbin, sandbox, scene-flight (boot only until green) |
| CX-7-kerbal-stands-still-boards-then-f9 | operator by the calibration discipline (stock-minimal, `gloops-airshow-career`) | **LIVE-PROVEN 2026-12-27** (`2026-12-27_0108`, 180 s). A kerbal leaves the pod, stands still for over a minute and boards; F5, F9, then the pod is recovered. The Board point is where the recorder stopped, not his last sample, and after a cold load he is held by nobody and has no stand-in | D14 career, scene-flight (boot only until green) |
