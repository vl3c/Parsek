# CCR-1: contracts of a contract pack across a Rewind-to-Launch

Branch `claude/project-thread-o68cww`, todo STRATEGIA-SUPPORT, first part. Host `career-pad-craft` on
`modded-discovery`, which now also takes the repository folder `ParsekTestContractPack` (three
one-at-a-time Contract Configurator contracts), so that install is provisioned again before the
flight. New `KscAction` contract argument `pack:<type name>`: the first offer of that type in the mod's
own list, which stock's list does not show. The ContractPack in-game category has three cells that
skip anywhere else. The tally is pinned whole since the first green flight, `2026-12-28_1401`.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| CCR-1-contract-pack-across-rewind | operator by the calibration discipline (modded-discovery) | **LIVE-PROVEN 2026-12-28 `_1401`** (e10cfaab, PASS attempt 1, batch 3/3). Two pack contracts accepted after a committed launch and a third the mod accepts itself; after the rewind the other copy on offer is withdrawn, no second copy is offered or accepted, and each contract is open once when its date comes, no advance paid twice (funds 548,132 before the rewind and at the end). Not covered: a moment when only Parsek's rule keeps the mod from starting its own contract again | D8 funds, contracts, recalc-engine, ksp-state-patcher, action-blocking; D9 rewind-to-launch; D14 career, scene-ksc |
