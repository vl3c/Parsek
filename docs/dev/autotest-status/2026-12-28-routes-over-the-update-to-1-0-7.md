# FFL-146: a supply route saved by 1.0.6 with its ship under way

A route now saves the date from which the rules of 1.0.7 hold for it (`loopRules107FromUT`), so its ship under way at the update
keeps its path and is paid once, and the next launch meets the moon before the landing (todo
ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON). The lane loads a made-up save with such a route (preset family `forged-old-route-NAME`,
`LoopRules/ForgedSave.cs`) and warps over the end of the old run and over the next one. A rewind, an F9, a Re-Fly and a time jump over
the hand-over have unit tests only (`RouteRules107HandOverTests`).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-146-route-of-1-0-6-under-way-past-ike | operator by the calibration discipline (stock-minimal) | **NOT FLOWN YET** (authored 2026-12-28; its steps pass without the game in `RouteTimelineLaneTests`). A supply route of 1.0.6 to a Duna base past Ike: the run under way ends as it left, the next flies by the rules of 1.0.7, each paid once | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, duna, sandbox, scene-ksc, warp-rails |
