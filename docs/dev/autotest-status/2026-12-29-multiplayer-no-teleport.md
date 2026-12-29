# Multiplayer: no teleports, and a funds cheat ends the scoring (branch `mp/no-teleport`, 2026-12-29)

No new lane. RACE-10's teleport is refused in every multiplayer game now, so its game is created without the `teleport` argument, which
`RaceSetup` no longer has. Its RaceFacts cell `CheatedFundsMarkARaceFlightOnly` presses the funds button of the debug menu's own
page instead of calling `Funding`, and the lane requires the line `Cheat ends the scoring: control=funds`. RACE-19 reads the last
Create page without the teleport switch. RACE-20's save is a sandbox one, so the
cell skips there.

| Lane | State |
|---|---|
| RACE-10-flight-batch | owed after this change |
| RACE-19-setup-screens | owed after this change |
| RACE-21 (pictures of the pages) | owed after this change |
