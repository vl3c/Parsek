# A ship a rewind holds back, and a hidden next flight

One new lane for what HIDDEN-FLIGHT-HIDES-THE-WAITING-SHIP had left: WSH-13 rewinds to the ship's own flight, whose replay
then ends before a hidden one; WSH-14 rewinds to another mission after that flight, so the ship's stand-in comes from the
rewind's copy. It also loads a quicksave made after the hidden flight began.

The log patterns were compared with sample lines written from the C# format strings. Not flown yet.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| WSH-14-held-ship-waits-through-a-hidden-flight | operator by the calibration discipline (stock-minimal, `b17-duna-pad`) | NOT FLOWN. The stand-in ghost of a ship a rewind holds stays through a flight whose playback box is unticked until the next drawn one: in the Tracking Station, in flight, on the flight map, and after a load from the middle of the wait | D1 switch-segment; D9 rewind-to-launch |
