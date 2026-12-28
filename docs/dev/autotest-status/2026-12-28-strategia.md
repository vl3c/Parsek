# SGA-1 and SGA-2: Strategia's strategies across a Rewind-to-Launch

Branch `claude/project-thread-o68cww`, todo STRATEGIA-SUPPORT, second and third part. Host
`career-pad-craft` on the new install `modded-strategia` (stock-minimal plus ReStrategia 2.0.0,
CustomBarnKit 1.1.23.1 and Contract Configurator 2.14.0.0, kRPC port base 50520). The mod reads the open
Administration screen in `CanBeActivated`, so the lanes activate with that screen open. Both
were green on their second flight; the first one found the crew reputation without a ledger row.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| SGA-1-strategia-monthly-pay-and-upgrade-across-rewind | operator by the calibration discipline (modded-strategia) | **LIVE-PROVEN 2026-12-28 `_1616`** (3a4c25d0, PASS attempt 1, `total=3 passed=2 skipped=1`; first flight `_1506` PARSEK-FAIL(results), fixed). Free Ice Cream I, its monthly payment and its upgrade to level II, committed after a launch; after the rewind level I is refused as reserved, comes back at its date for nothing, the month the mod pays again is counted once, level II replaces it and takes over the reputation it gave; funds 248,882 and reputation 303.68 before the rewind and after the crossing | D8 funds, reputation, strategies, recalc-engine, ksp-state-patcher, action-blocking, ground-truth-harness; D9 rewind-to-launch; D14 career, scene-ksc |
| SGA-2-strategia-slot-and-exclusion-after-rewind | operator by the calibration discipline (modded-strategia) | **LIVE-PROVEN 2026-12-28 `_1613`** (3a4c25d0, PASS attempt 1; first flight `_1503` PARSEK-FAIL(expectations), fixed). With Pilot Focus I in the timeline's future: itself, the excluded Engineer Focus I and, for the mod's one slot, Free Ice Cream I are refused; the crossing switches it on once | D8 strategies, ksp-state-patcher, action-blocking; D9 rewind-to-launch; D14 career, scene-ksc |
