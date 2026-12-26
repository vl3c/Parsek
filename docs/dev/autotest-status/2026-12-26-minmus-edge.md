# V49G, FFL-7 and FFL-98: the way out from Minmus is aimed

Written 2026-12-26 (todo LOOP-STEP-AT-THE-EDGE-OF-MINMUS). No new lane. A looped ship from Minmus' ground or a station round it
to another planet is aimed with one burn between Minmus and Kerbin's edge, so its launch hours moved: V49G's stops of its second
launch by 18 s, FFL-98's of its third ship by 6,801 s, FFL-7's not at all (they count from each launch). The three lanes now ask
for the build's line `moon turn ELIGIBLE (Minmus, aimed on the way ...`. All three are flown dry with no game
(`ReplayLaneSpecTests`, `MoonLaunchLaneSpecTests`; the second now gives the builder the bodies the game gives it, so it reads the
aimed launches). They owe a flight.
