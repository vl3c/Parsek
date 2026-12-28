# SOI-4: a ship Parsek put back that is lost at the Space Center

Todo PUT-BACK-SHIP-LOST-OUTSIDE-FLIGHT-FORGOTTEN. Two new cells in `ClockJumpOtherShips` (6 -> 8), flown by
SOI-4 alone. Both put a committed recording's ship back through `VesselSpawner.RespawnVessel` and let stock's
rails warp at the Space Center remove it:

- `lost`: on a path into the Mun, removed hours later. The timeline must hold its lost row.
- `failed spawn`: 20 km under the Mun's ground, in 1000x warp, removed at stock's first check. No row, so the
  spawn is tried again.

FLOWN GREEN `2026-12-28_1905` PASS on the first try (build 5fc787140f, 260 s): `ClockJumpOtherShips` 8 of 8,
`ClockJumpCrewLoss` 1 of 1, every orbit gap 0.0 m. No new lane, so no row here; SOI-4's row is in `../autotest-status.md`.
