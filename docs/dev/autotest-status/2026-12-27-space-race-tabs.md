# The Space Race window's three tabs: RACE-6, RACE-7, RACE-9, RACE-10, RACE-14, RACE-26, RACE-30 and GUI-4 are changed

2026-12-27, branch `mp/r7-06-ranking-timeline` (multiplayer R7-06 to R7-08). No lane added, none flown with it yet. The window opens on
`Ranking`; `Timeline` replaces the list by date, and the table of before is `Milestones`.

- **RACE-9 and RACE-10** (`SpaceRace`, `SpaceRaceFlight`): the cell opens all three tabs on the running game and then draws the sixteen sample
  boards; the pin is `WindowDraws: ... tabs=3 boards=16`.
- **RACE-6** (operator): `ListHandles kind=racetimeline` in Bob's game has Ana's launch with ship and site and the orbit flown with it, and
  neither once her flight has left. Pictures `race6-b-ranking`, `race6-b-timeline`, `race6-b-space-race`.
- **RACE-7**: the picture is of the Milestones tab. Its board pin was stale since the points for later places (R7-13): Ada is 2nd at Kerbin
  Orbit and has 18 points, not 0.
- **RACE-14 and RACE-26**: `op=tab tab=milestones` before the header is read and the marks are photographed; RACE-14 also photographs the Ranking.
- **RACE-30a / 30b**: one more picture, `race30-timeline`.
- **GUI-4**: seventeen Space Race pictures, ten of them of the new tabs, two in the narrowest window; `mock-spacerace-dates-mid-race` is gone. GREEN 2026-12-27 on 079550dac2 (sixteen of them). Since then the Milestones tab has the words of the two other tabs ("Home from surface", not "Return from the surface") and a picture of the same race, `mock-spacerace-board-season`, and a name in Ranking uses the room its day leaves: green on 7f4962e3ad. The window opens 1100 wide now, so that "Home from surface" stands whole; owed: one more run, RACE-9 (its pin of the pictures is 21 now) and RACE-10.

Seam: `UiAction op=tab window=spacerace tab=ranking|timeline|milestones` (`dates` is gone) and the reading `ListHandles kind=racetimeline`
(`TestCommandRaceTimelineReadbackTests`; hlib `LISTHANDLES_RACETIMELINE_*`, `ListHandlesSourceSyncTests`). `kind=board` is unchanged.

Checked before a flight: `Race6LaneLogTests`, `Race7LaneLogTests`, `Race9LaneLogTests`, `Race10LaneLogTests` and `Race14LaneLogTests` match every
pattern against what the game's own code writes.
