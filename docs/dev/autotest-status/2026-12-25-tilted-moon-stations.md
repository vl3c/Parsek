# Seven lanes re-timed for stations on tilted orbits round a moon

2026-12-25, todo TILTED-MOON-STATION-FEW-LAUNCHES: such a station is met on nearly every lap now, so the flights of seven lanes leave at other
times. Their steps and patterns come from flying them with no game (`RouteTimelineLaneTests`, `ReplayLaneSpecTests`,
`DockedHoldTests.Lane_Lsd24_SeesTheHoldAndTheLeave`, `MarkerMatrixTests.Lane_Lsd25_SeesThePathBesideTheStation`). **All seven flew green on 2026-12-25**: at b82edf92a
IR-17 `_1653`, FFL-65 `_1656`, FFL-57 `_1659`, FFL-66 `_1710`, LSD-25 `_1720` and LP-13 `_1725`; at fbd08880f3 LSD-24 `_1849` (dock 2.98 m, undock 3.0 m from
the station). LSD-24's first flight (`_1704`) was red with a real fault: at the undock the ship jumped to 98 m from the station (`TiltedSamples`, fixed);
their rows in `../autotest-status.md`, `2026-12-24-moon-tours.md`, `2026-12-24-ships-beside-stations.md`, `2026-12-24-map-beside-stations.md` and
`2026-12-25-kerbin-station-then-mun-station.md` tell of the times before.

- LSD-24 and LSD-25: the launch waits 1,139 s less in its low orbit; the dock comes at +279698.5.
- LP-13: launches 283724.3, 567419.8 and 851119.7, waits 185.7, 371.0 and 557.0 s.
- IR-17: launches 283724.28 and 567419.79 (were 1062057.71 and 2139876.15), docks 563422.87 and 847303.68.
- FFL-57: launches 478028.92 and 803963.63 (were 2395441.75 and 3352874.99), docks 668682.92 and 994617.64.
- FFL-65 and FFL-66: launches 141055.02 and 182110.04, waits 852.9 and 1705.8 s, then coasts 505.4 and 1010.8 s shorter. FFL-66 crosses a coast flown
  shorter now, where the clock steps ahead; the longer coast it was written for is flown by FFL-64.
