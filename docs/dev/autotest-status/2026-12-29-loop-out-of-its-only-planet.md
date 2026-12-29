# FFL-152: a looped ship flies on round the Sun after it left the one planet it went to

The recording of the flight ends on the way out of Eve. Until this branch the looped ship jumped at the edge of Eve's space to
where the recorded flight was round the Sun (todo LOOP-DIRECT-FLIGHT-JUMPS-PAST-ITS-PLANET). The lane follows it over that edge and
looks again 100,000 s later, on two launches running. Its place on every frame is compared offline by
`harness/tools/compare_ghost_samples.py`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FFL-152-kerbin-out-of-eve-loop | operator by the calibration discipline (stock-minimal) | PASS `2026-12-29_0405`, 311 s, and on the merged code `2026-12-29_0446`, 335 s: the ship crosses out of Eve's space with a gap of 0 m on both launches and is still followed 100,000 s later. A looped ship of a flight to one planet on the predicted ending of its recording: over the edge of the planet's space and on round the Sun, two launches | D9 fast-forward, D11 reaim-lambert, D14 kerbin, eve, scene-flight, sandbox |
