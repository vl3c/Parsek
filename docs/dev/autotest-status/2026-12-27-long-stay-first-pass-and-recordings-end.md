# FFL-109, FFL-110, SGH-5 and LSD-27: a long docked stay, a landing on the first pass, a ship that flies to the end of its recording, and a loop from an undock

2026-12-27, branch `local/lanes`. Four lanes for four fixes that had unit tests only. FFL-110 and LSD-27 flew green on
their first flight (2026-12-27, commit 6473b3b69); FFL-109 and SGH-5 were red, and green on their second
the same day (471dca7b8).

FFL-109 (todo LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT) is FFL-105 with 60 hours docked at the second station: the loop leaves that time
out and is docked there for 13,492 s on one launch and 5,181 s on the next. The player sits on the second station and then on the
third, so all docks and undocks there are beside the real one. FFL-110 (todo LANDING-FROM-ORBIT-WAITS-TOO-MANY-LAPS) loops a ship
that starts in a low orbit round the Mun: it is down 1,338 s after it appears, where it flew two laps more before.
`ReplayLaneSpecTests` flies both with no game and reads every pattern against the lines the code writes.

SGH-5 (todo GHOST-STANDS-STILL-AT-A-SECTION-END) replays two made-up ships once, on the orbit of the player's own ship, over a new
injected preset (`open-tail`, `SyntheticRecordingTests.OpenTailRecording`). The fixtures with such an end all load after it and
carry no launch save, so none of them can be replayed. `SectionEndFramesTests` flies the two with no game and runs the lane's
patterns over a ship that flies on (all met) and one that stands still (six missed, the forbidden one hit).

LSD-27 (todo LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH point 5) is LSD-23's loop with the start trimmed as a player does it, by the two
intervals before the undock, so that Station A's own half stays in; the tug is watched to the end of the run.
`FirstShipTests.LaneLsd27_TrimmedToTheUndock_IsTimedByTheTug` builds the loop from the lane's own steps and reads the build's lines
with its patterns; with no ship snapshots in memory the station is taken and the three that name the ship miss. The watch's own
lines are checked against the code's text alone, and no copy flies when the run ends, so the lane reads which ship the watch asks
for and not a watch that starts again.

The two red flights, 2026-12-27:

- FFL-109 red (run `2026-12-27_0857`), a fault of Parsek: with the player on the second station the ship lost its shorter stay and
  stayed docked for the recorded 60 hours. Fixed, see the todo; green in run `2026-12-27_0940`.
- SGH-5 red (run `2026-12-27_0907`), a fault of its flight: the made-up samples had a ground clearance of 0, so both ghosts were drawn
  on the ground 103 km below. They carry none now, as recorded samples in space do, and `SectionEndFramesTests` checks it. Green in run `2026-12-27_0931`.

Nothing owed.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-109-long-stay-at-middle-station-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-kerbin-station-long-stay`) | GREEN 2026-12-27. Two launches running of a loop between three stations, docked 60 hours at the second as recorded: the plan leaves docked time out (`cut<=212656.6s`), the ship leaves the second station 13,492 and 5,181 s after its dock, and every dock and undock at the second and third stations is within 100 m of the real one beside the player | D9 fast-forward, D11 zero-drift-schedule, D14 boot facts |
| FFL-110-mun-orbit-landing-first-pass-loop | operator by the calibration discipline (stock-minimal, `pad-runway-pair` + preset `forged-mun-orbit-landing`) | GREEN 2026-12-27. A looped landing from a low Mun orbit begins two laps later in its recording (`lands on the first pass`) and touches down 1,338 s after each of two launches, under a far watch that finds the ghost on its recorded way | D9 fast-forward, D11 zero-drift-schedule, D14 boot facts |
| SGH-5-ship-flies-to-its-recordings-end | operator by the calibration discipline (stock-minimal, `eva2-lko-crewed` + preset `open-tail`) | GREEN 2026-12-27. Two ghosts whose last sample lies 2.58 s before their recording ends stay beside the real Kerbal X to the last 0.4 s, one along the orbit it coasted in on, one along its last stretch, and the end is placed past the last sample | D14 boot facts only until the first green flight |
| LSD-27-watch-loop-from-undock | operator by the calibration discipline (stock-minimal, `station-direct-recorded`) | GREEN 2026-12-27. A loop that starts at an undock, both halves in it, is timed by the tug and not by Station A, launches when LSD-23 does, and a watch on the tug asks for the tug's row when the run ends | D11 leg-trim, zero-drift-schedule, station-phase-lock, D14 boot facts |
