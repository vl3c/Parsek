# FW-43: a landed ship stands where it ended until its next flight starts

A ship that landed and was taken on by a later flight vanished from the replay at the end of the first one (todo
LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT). FW-22 and FW-24 fly the same hand-over in orbit; no lane had a landed ship. Its log
patterns were read against sample lines, and it was green on its first flight. CI-14
(row in `2026-12-24-todo-close-out.md`) flew again too, `2026-12-29_0550` PASS: it now forbids the stand-in ghost beside the coasting one.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| FW-43-landed-ship-stands-until-its-next-flight | operator by the calibration discipline (stock-minimal) | **LIVE-PROVEN 2026-12-29: `2026-12-29_0535` PASS**, 299 s wall (PR 4050, 4b3ffcf5ab). After a Rewind to Launch a rover's first replay ends on the ground and its ghost stands there, seen from a second rover beside it and then watched, until the flight that took it from the Tracking Station takes over | boot facts only |
