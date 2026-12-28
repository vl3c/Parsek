# FFL-146: a supply route saved by 1.0.6 with its ship under way

A route now saves the date from which the rules of 1.0.7 hold for it (`loopRules107FromUT`), so its ship under way at the update
keeps its path and is paid once, and the next launch meets the moon before the landing (todo
ROUTE-SHIP-JUMPS-AT-THE-UPDATE-PAST-A-MOON). The lane loads a made-up save with such a route (preset family `forged-old-route-NAME`,
`LoopRules/ForgedSave.cs`) and warps over the end of the old run and over the next one. A rewind, an F9, a Re-Fly and a time jump over
the hand-over have unit tests only (`RouteRules107HandOverTests`). Flown green at the first attempt, 2026-12-28, 390 s, most of it the two warps
at 100000x. A route of 1.0.6 with several ships keeps
its old path until it is started again (todo ROUTES-KEEP-RULES-OF-1-0-6): unit test only.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-146-route-of-1-0-6-under-way-past-ike | operator by the calibration discipline (stock-minimal; tag `flown`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1657` PASS** on b855fce602 (before that `_1520`, d41176ec2e), each at the first attempt. A supply route of 1.0.6 to a Duna base past Ike: the run under way ends as it left, the next flies by the rules of 1.0.7, each paid once | D10 delivery, resource-cargo, dispatch-cadence; D14 kerbin, duna, sandbox, scene-ksc, warp-rails |
