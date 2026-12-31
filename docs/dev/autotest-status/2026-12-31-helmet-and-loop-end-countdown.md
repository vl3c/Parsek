# The helmet taken off, and "Watch ending" at a loop's end

No new lane. Five lanes check more. Green 2026-12-31: EVA-27 `_0010`, EVA-28 `_0013`, FW-45 `_0015`, FW-14 `_0032`, and FW-37 `_0051`, whose
first flight (`_0023`) proved the new part and was red for an older check, see below:

- EVA-27: an eighth cell of the in-game category `KerbalMotions`, `TheHelmetComesOffWhenItDid`: on every suit the pieces the replay hides are the
  ones stock hides, for the helmet off, the ring off too, and both on again.
- EVA-28: on his walk at night Jebediah also takes the helmet off and puts it on (`EvaMove helmet=on|off`, new), and his ghost does both.
- FW-45, FW-37 and FW-14: the hold at the end of a watched supply run, of a loop that ends in orbit and of one that ends in a crash counts
  "Watch ending" from 5 to 1 (`watch end countdown: start reason=loop-ended`).
- FW-37, act 2, checks something else now. It asked for a hold that ends after 45 s because no copy of the mission is drawn. Since the ruling of 2026-12-26
  a looped ship is always drawn, so the camera goes on to the copy that coasts between its two recordings, and the lane asks for that. The 45 s are left for
  a loop from which the player takes a middle recording out; `LoopFallEndTests.Watch_HoldWithNoCopyToFollow_*` hold them, no lane does.

Unit tests: `KerbalHelmetTests`, `WatchLoopEndCountdownTests`.
