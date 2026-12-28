# SGA-1 and SGA-2: Strategia's strategies across a Rewind-to-Launch

Branch `claude/project-thread-o68cww`, todo STRATEGIA-SUPPORT, second and third part. Host
`career-pad-craft` on the new install `modded-strategia` (stock-minimal plus ReStrategia 2.0.0,
CustomBarnKit 1.1.23.1 and Contract Configurator 2.14.0.0, kRPC port base 50520). The mod reads the open
Administration screen in `CanBeActivated`, so the lanes activate with that screen open. The ground
truth tally's split of SGA-1 stays a pattern until its first green flight.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SGA-1-strategia-monthly-pay-and-upgrade-across-rewind | operator by the calibration discipline (modded-strategia) | **NOT GREEN YET: flown once, 2026-12-28_1506, PARSEK-FAIL(results): the reputation the mod pays for a recovered pilot had no ledger row (fixed in this PR); every other pattern but the rewind date matched.** Free Ice Cream I, its monthly payment and its upgrade to level II, committed after a launch; after the rewind level I is refused as reserved, comes back at its date for nothing, the month the mod pays again is counted once, level II replaces it and takes over the reputation it gave | D14 career, scene-ksc |
| SGA-2-strategia-slot-and-exclusion-after-rewind | operator by the calibration discipline (modded-strategia) | **NOT GREEN YET: flown once, 2026-12-28_1503, PARSEK-FAIL(expectations): the same reputation and the rewind date in one pattern; the rest matched.** With Pilot Focus I in the timeline's future: itself, the excluded Engineer Focus I and, for the mod's one slot, Free Ice Cream I are refused; the crossing switches it on once | D14 career, scene-ksc |
