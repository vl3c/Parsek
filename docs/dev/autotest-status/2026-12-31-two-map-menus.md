# CN-2 gains a cell: a ghost's map menu beside stock's Add Maneuver menu

Todo GHOST-MENU-DEAD-UNDER-ADD-MANEUVER, from the owner's game: Set As Target did nothing while both menus stood. No lane
is added: `CN-2-ghost-commnet-live-probe` flies the cell in Duna orbit, on the made-up station of the `TargetMarker` cell,
which is 300 m ahead on the active vessel's own orbit line. The new category `MapMenus` has one cell. It opens the map, the
ghost's menu and, through stock's own `OrbitTargeter`, the Add Maneuver menu, in both orders. At the middle of every entry
of both, Unity's pointer raycast (what a mouse press uses) must reach that entry. It then presses Set As Target and wants
the ghost as the target and both menus closed. Two controls: with the ghost menu's raycasts switched off, as stock alone
leaves them, the press reaches nothing; and a dialog on top of the two still keeps the presses to itself.

The lane's batch is `GhostCommNetLive,Watch,TargetMarker,MapMenus`, the aggregate 8 of 8. First flight owed.
