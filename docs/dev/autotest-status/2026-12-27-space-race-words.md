# Words in place of the Space Race window's one-letter marks: RACE-9, RACE-10, RACE-14 and GUI-4 are changed

2026-12-27, branch `mp/r7-09-words` (multiplayer R7-09). No lane added, none flown with it yet.

- **GUI-4**: twenty Space Race pictures. The four new ones, `mock-spacerace-board-words`, `-board-narrow`, `-ranking-words` and
  `-timeline-words`, show one ended game with dates at "0 points" and "after the end" and a player each with "other settings",
  "files changed" and "not scoring"; the narrow one is the table in the smallest window. Each apply is answered OK only when the words are drawn.
- **RACE-9 and RACE-10** (`SpaceRace`, `SpaceRaceFlight`): the cell draws the twenty boards and fails when one shows no date with the words it is
  there for, or cuts a text; the pin is `WindowDraws: ... tabs=3 boards=21`.
- **RACE-14**: the header reads `Ada, day 4, not scoring; Bela, at day 1; Cora, day 2, not scoring`, without the `! `. The board's marks keep
  their names on the seam, so no other pin moved. `race14-ranking` and `race14-marks` show "0 points" on a real board.

Checked before a flight: `Race9LaneLogTests`, `Race10LaneLogTests` and `Race14LaneLogTests` match every pattern against what the game's own
code writes, and `GuiMockCatalogueTests` and `SpaceRaceTextTests` read the four new states.
