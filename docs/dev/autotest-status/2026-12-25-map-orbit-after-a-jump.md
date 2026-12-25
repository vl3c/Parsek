# LCO-2: the map after a time jump into a coast that ends on the ground

Written 2026-12-25 (todo MAP-KEEPS-THE-OLD-ORBIT-AFTER-A-JUMP). LCO-2 was red on one `line-blink` (`2026-12-25_1230`):
after its clock jump over the capture and the deorbit burn at Dres, the map kept the orbit from before the jump.
No lane was added or changed. `MarkerMatrixTests.AfterAJump_TheMapDrawsNoOrbitTheShipHasLeft` checks every gap of
every situation row after every orbit of its flight, with no game. Owed: one flight of LCO-2 on the fix, green, with a
`Held orbit left behind` line and no `coverage=InInteriorGap treatment=StockConic` after the jump.
