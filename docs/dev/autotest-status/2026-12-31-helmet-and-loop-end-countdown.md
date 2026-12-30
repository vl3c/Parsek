# The helmet taken off, and "Watch ending" at a loop's end

No new lane. Four lanes check more, none of it flown yet:

- EVA-27: an eighth cell of the in-game category `KerbalMotions`, `TheHelmetComesOffWhenItDid`: on every suit the pieces the replay hides are the
  ones stock hides, for the helmet off, the ring off too, and both on again.
- EVA-28: on his walk at night Jebediah also takes the helmet off and puts it on (`EvaMove helmet=on|off`, new), and his ghost does both.
- FW-45, FW-37 and FW-14: the hold at the end of a watched supply run, of a loop that ends in orbit and of one that ends in a crash counts
  "Watch ending" from 5 to 1 (`watch end countdown: start reason=loop-ended`).

Unit tests: `KerbalHelmetTests`, `WatchLoopEndCountdownTests`.
