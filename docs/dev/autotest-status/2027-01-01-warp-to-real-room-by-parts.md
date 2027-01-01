# RSC-23 and RSC-24: Warp to Real beside a station, room by its real parts

Todo WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION (design `design-realspawn-time-jump-move.md` 4.4). Two lanes over two
new presets, `station-panels-folded` and `station-panels-open`: the same 17-part station about 14 m from the Kerbal X,
differing in the saved state of its solar panels alone. Not flown yet.

Changed with them, and owed a flight: RSC-3 (slide under 16 m, `by=parts`), RSC-19 (slide under 20 m, distance under 35;
steam-mirror, only when the owner is not playing) and OSC-1 (a fifth cell: every part of the install that opens is
larger open than folded).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-23-warp-between-the-arms-of-a-station | nightly, never flown | A Warp to Real level with two hull parts of a station, its panels folded, leaves the ship where it is and the station is real on its recorded orbit | D13 real-spawn-control; D14 kerbin, sandbox, scene-flight |
| RSC-24-warp-beside-an-open-panel | nightly, never flown | The same Warp with the panels open: one reaches the ship, so the group slides back along the orbit until it is clear, and the station is real on its recorded orbit | D13 real-spawn-control; D14 kerbin, sandbox, scene-flight |
