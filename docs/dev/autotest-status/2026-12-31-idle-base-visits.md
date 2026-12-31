# A drill that stopped by itself, and a lamp clip read from the model

No new lane. Two lanes check more, both owed a flight (todos VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE and
ANIMATED-LIGHT-COUNTS-AS-AN-ACTION):

- MINE-15 has a second cell: a running drill stops itself through stock's own checks (too little ore, a heat
  core over its limit) and its event says so (`outOfOre=-1 tooHot=-1`); a stop pressed by the player does not.
- PP-108 proves that the Spectrometron's clip is read from its model, and ends with a batch of category
  `LightOnlyClips` over every installed part.

Unit tests: `ConverterOwnSwitchTests`, `LightOnlyClipTests`, `PromotionPartStateTests`, `RailsSpanPartStateDiffTests`,
`ConverterWorkNotIdleTests`, `StationScienceTests`, `MirroredTrackerAndClipLampTests`.
