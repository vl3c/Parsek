# DKN-14: a half with no command part that undocks from the player's ship

The lane for todo UNDOCKED-DEPOT-NOT-RECORDED: a tug docks with a depot that has no command part,
undocks and keeps the player, so the depot is the vessel that leaves. New host
`dkn-drift-dock-tug-keeps` (`harness/tools/build_dock_neighbours_fixtures.py`), first loaded in the
game by that flight. The log patterns were tested against lines written from the C# format strings, each with
its line taken out as well. Flown green on its first flight, `2026-12-30_2330`.

Owed for todo DEBRIS-GONE-UNTIL-ITS-DOCK, no lane yet: a flight like DKN-14's, then a second mission that
docks with that half later, then a rewind of the first mission. The half's ghost must be drawn from
its own end to the later dock (census row `drawn`, line `Ghost coasts past its end for the later
recording`), with no real half in between. RLH-10 is the pattern for the two missions. It needs a
host where the undock does not throw the half away from the second tug: a port with no undock push,
or a heavy depot, and a third ship drifting onto it.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| DKN-14-dead-half-leaves-and-comes-back | operator by the calibration discipline (stock-minimal) | **Green `2026-12-30_2330`, first flight.** The leaving half gets one debris recording under an UNDOCK separation; after a Rewind to Launch its ghost is drawn whole (`drawn:2/2/2`) beside the ship without its parts (`drawn:3/3/5`), and both come back as real ships at the end, the half once | D5 cross-tree-foreign-dock, undock-split, bg-recording; D9 rewind-to-launch |
