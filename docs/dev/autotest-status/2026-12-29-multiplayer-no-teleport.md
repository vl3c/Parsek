# Multiplayer: no teleports, and a funds cheat ends the scoring (branch `mp/no-teleport`, 2026-12-29)

No new lane. RACE-10's teleport is refused in every multiplayer game now, so its game is created without the `teleport` argument, which
`RaceSetup` no longer has. Its RaceFacts cell `CheatedFundsMarkARaceFlightOnly` presses the funds button of the debug menu's own
page instead of calling `Funding`, and the lane requires the line `Cheat ends the scoring: control=funds`. RACE-19 reads the last
Create page without the teleport switch. RACE-20's save is a sandbox one, so the
cell skips there.

Not flown yet: owed are RACE-10, RACE-19 and RACE-21 (its pictures of the last Create page and of Join).
