# MWS-2: the Missions window opens at the newest mission

Todo MISSIONS-OPENS-AT-NEWEST (owner, 2026-12-31). The lane draws the Missions list for the first time in a low window at
the Space Center, reads that it stands on the newest mission, scrolls it by hand and reopens the window. MWS-1 now scrolls to
the top before it times the top of the list, because the list no longer opens there.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| MWS-2-missions-opens-at-newest | daily (stock-minimal) | **LIVE-PROVEN 2026-12-31: `2026-12-31_2330` PASS, first attempt** (56 s, on b24b3925, list offset 455 px). The first draw of the Missions list settles on the last mission, a scroll by the player is not undone, and a close and reopen keeps the place. | D14 sandbox, scene-ksc |
