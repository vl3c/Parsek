# ParsekTestContractPack

Test-only contracts the `modded-discovery` profile installs beside Contract Configurator
(`repoFolder` in `profiles/modded-discovery.toml`). Never part of a Parsek release.

Three contract types for lane CCR-1 (todo STRATEGIA-SUPPORT), each one at a time
(`maxSimultaneous = 1`), each with an advance of its own (11,000 / 13,000 / 17,000 funds) and one
parameter that needs 1,000 days, so none ends during the lane:

- `ParsekTestOffer`: always on offer. The lane declines the first one after the launch and accepts
  the second, so the rewound game holds another copy than the timeline accepts.
- `ParsekTestKept`: always on offer. The lane accepts the one that was on offer at the launch, so
  the rewound game holds the very contract the timeline accepts.
- `ParsekTestProgram`: accepted by the mod on its own as soon as a `ParsekTestOffer` contract is
  open, as Strategia's programs are when their strategy is on.

`ContractPackInGameTests` reads these names.
