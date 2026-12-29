# ParsekTestRescale

Test-only config the `modded-rescale` profile installs beside Sigma Dimensions (`repoFolder` in
`profiles/modded-rescale.toml`). Never part of a Parsek release.

- `Rescale25.cfg`: makes the stock planets and their orbits 2.5 times larger. The numbers are those of
  the add-on Rescale! 1.0.2.8 (`RESCALE_25/2.5xKSP.cfg`, public domain). Its other lines are for mods
  that are not installed here, so the add-on itself is not needed.

`RescaledTable.TwoAndAHalf` (`Source/Parsek.Tests/LoopRules/RescaledTable.cs`) carries the same numbers:
the made-up flights of the `forged-x25-` presets are computed with them, and lane PP-135 holds the
bodies of the install to that table. Change both together.
