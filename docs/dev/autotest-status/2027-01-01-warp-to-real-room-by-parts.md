# RSC-23 and RSC-24: Warp to Real beside a station, room by its real parts

Todo WARP-TO-REAL-ROOM-LARGER-THAN-THE-STATION (design `design-realspawn-time-jump-move.md` 4.4). Two lanes over two
new presets, `station-panels-folded` and `station-panels-open`: the same 17-part station about 14 m from the Kerbal X,
differing in the saved state of its solar panels alone. Both green on their first flight (commit 9cc0d31a), and
again on 51b8a57a after the panels were moved 2 m out, so that the open one overlaps the ship and is not only close to it.

Changed with them: RSC-3 and OSC-1 (green on 51b8a57a) and RSC-19 (the owner's heavy station, steam-mirror: **PASS
2027-01-02_0142** on 5c24e200, 122 parts, slide 0.0 m, distance 14.6 m, where the cube gave 35 m and 42.6 m; its windows
are now no slide and 13 to 17 m). OSC-1 has a fifth cell: every part of the install that opens is
larger open than folded.

- RSC-3, first flight since, 2027-01-01_1256: PARSEK-FAIL by a fault of the lane. It wanted a slide at 6.0 m, and there
  is room at 6.0 m: the Kerbal X reaches 3.8 m from its centre of mass with every part and collider and the probe 0.6 m
  (both read in that flight), so at least 1.6 m are free whichever way they lie, 2 m by the parts as they lay, and
  stock's own collider query at the spawn found nothing within 1 m. New preset `spawn-room-taken`: the probe stands
  1.2 m from the Kerbal X's middle, inside its hull. **PASS 2027-01-01_1313**, slide 8.0 m, distance 9.2 m.
- OSC-1, 2027-01-01_1258: PARSEK-FAIL by a fault of the new cell. 22 of 24 parts are larger open than folded; the other two
  (`solarPanels5`, `LgRadialSolarPanel`) are flat panels with no fold animation, one size in every state, 0.33 m and
  0.98 m, which is the size the room is asked with. The cell now tells them apart as stock does
  (`ModuleDeployablePart.FindAnimations`) and lists them. **PASS 2027-01-01_1319**, 5 of 5, 22 parts.

Flown beside them on 9cc0d31a, all green and with no slide: RSC-5, RSC-9, RSC-13, RSC-20, RSC-22, H81, CI-9 (_1300 to _1323).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RSC-23-warp-between-the-arms-of-a-station | nightly | First flight 2027-01-01_1251 **PASS**, 71 s, slide 0.0 m, distance 14.0 m; again _1317. A Warp to Real level with two hull parts of a station, its panels folded, leaves the ship where it is and the station is real on its recorded orbit | D13 real-spawn-control; D14 kerbin, sandbox, scene-flight |
| RSC-24-warp-beside-an-open-panel | nightly | First flight 2027-01-01_1254 **PASS**, 68 s, slide 5.0 m, distance 19.0 m; with the panel overlapping the ship, _1315 **PASS**, slide 7.0 m, distance 21.0 m. The same Warp with the panels open: one reaches the ship, so the group slides back along the orbit until it is clear, and the station is real on its recorded orbit | D13 real-spawn-control; D14 kerbin, sandbox, scene-flight |
