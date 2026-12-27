# RACE-7 reads the Space Race window's words in the messages

2026-12-27, branch `mp/r7-14-leftovers` (multiplayer R7-14). No lane added, none flown with it yet.

- **RACE-7**: two pins changed. The messages are `Bela took Kerbin orbit: day 1, 0:20:00 beats your day 1, 0:53:20` and
  `Bela: Mun landing, day 4 (1st)`; before, both words began with a capital. A DLL without this branch reds it on these two.
- No other lane reads the name of a milestone in a message.

Checked before a flight: `Race7LaneLogTests` plays the lane over the committed folders and matches every pattern against what
the game's own code writes. Fly first: RACE-7 (about 60 s).
