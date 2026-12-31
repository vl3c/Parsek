# A drill that stopped by itself, and a lamp clip read from the model

No new lane. Two lanes check more, both green on their first flight at d4f16bd5 (todos VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE and
ANIMATED-LIGHT-COUNTS-AS-AN-ACTION):

- MINE-15 has a second cell: a running drill stops itself through stock's own checks (too little ore, a heat
  core over its limit) and its event says so (`outOfOre=-1 tooHot=-1`); a stop pressed by the player does not. Green `2026-12-31_1520`.
- PP-108 proves that the Spectrometron's clip is read from its model, and ends with a batch of category
  `LightOnlyClips` over every installed part. Green `2026-12-31_1525`: of 87 clips 8 are lamps, the four labs of
  Station Science, three of Kerbal Planetary Base Systems and the screen of ReStock's surface scanner.

Unit tests: `ConverterOwnSwitchTests`, `LightOnlyClipTests`, `PromotionPartStateTests`, `RailsSpanPartStateDiffTests`,
`ConverterWorkNotIdleTests`, `StationScienceTests`, `MirroredTrackerAndClipLampTests`.
