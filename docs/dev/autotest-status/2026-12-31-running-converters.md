# Another converter switched on a part that already runs

No new lane. MINE-15's one cell checks more, not flown yet (todo VISIT-TO-A-RUNNING-DRILL-IS-NEVER-IDLE): each start event says which
converters run, and another converter of the running ISRU switched on and off again is one `ConvertersChanged` each (`switched=2`).

Unit tests: `PromotionPartStateTests`, `PartStatePollerCharacterizationTests`, `ConverterPromotionSeedTests`.
