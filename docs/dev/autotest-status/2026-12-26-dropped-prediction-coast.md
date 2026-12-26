# A coast on the end orbit of a dropped prediction

Written 2026-12-26 (todo CHAIN-PAUSE-COAST-ON-A-DROPPED-PREDICTION). No new lane. `RecordedEndOrbitTests` builds the shape by
hand: a piece that ends on a Mun flyby and keeps an end orbit round the Sun dated long after it. The coast, the map icon and the
held orbit answer the flyby, and a watched coast whose next ghost stays unloaded builds it after 1 s and hands over once. The
fault was found, and the fix is flown, by an operator-only lane on a private save, which stays on the PC.

LIVE-PROVEN on that lane (2026-12-26, commit 59405d7c): the coast ran round the right moon and the watch went on 0.21 m apart. The
load of a far next ghost did not run there (it was already built), so it has only its unit test. The second fix, a chain piece
of a single moment, has unit tests (`ChainPauseCoastTests`).
