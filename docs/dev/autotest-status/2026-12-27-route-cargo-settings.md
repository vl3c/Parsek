# RVR-35: the cargo settings of a supply route, and the lanes the new default moved

Since 2026-12-27 a supply route fills one inventory space per stored-part type at its destination, tops
stacks up first, and delivers only what the player ticks (todo SUPPLY-ROUTE-PARTS-FILL-THE-STATION).
RVR-35 plays the settings between four runs and flew green the same day, and so did
the lanes below (the run of each is in its own row; the three GUI lanes last). `RouteCargoLaneFixtureTests` runs the planner over their own saves for the numbers.

Lanes whose later runs stored the same parts again were pinned anew, and each row says so: RVR-2, RVR-16
and RVR-33 raise the number of spaces through `RouteCommand action=cargo`; RVR-18, IR-1, IR-2, IR-3, IR-6
and IR-6T keep the default and pin what it stores. The relay lanes' rover A already holds the parts the
route brings, so it would take fewer of them: RVR-7, RVR-8, RVR-9, RVR-14, RVR-24, RVR-25, RVR-26, H74,
H75 and GUI-20 start it empty; RVR-13, RVR-20 and GUI-22 clear it before they fill it; RVR-10, RVR-11,
RVR-12 and GUI-21 pin the smaller ask.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RVR-35-route-cargo-settings | operator by the calibration discipline (stock-minimal, `rover-route-recorded` with the endpoint's containers emptied; tag `flown`) | **LIVE-PROVEN on its first flight: `2026-12-27_2217` PASS attempt 1** (78 s, 2bd966e362, automation DLL sha256 prefix 44537bc8fb02; the report-only routes block had 0 mismatches). Run 1 stores one space of each of three parts; with the fuel and the kit left out run 2 is held on `part-number:evaChute`; with 2 spaces for the evaChute and the kit back, run 3 stores one evaChute in a new slot and the kit on its stack; with every part left out run 4 is held on `cargo-left-out` | D14 sandbox, scene-flight |
