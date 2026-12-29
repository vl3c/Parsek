# RF-37 to RF-40: Unfinished Flights lists only ships that crashed or are falling

Owner ruling 2026-12-29 (rewind design 1.9, todo DESIGN-REVIEW-2026-12-23, plan row 10). A ship left in orbit or
on an escape path is no longer listed; its flight stays open and Fly and Seal stay on its own row. The lanes read
the new `UnfinishedFlightListed=` line, the folder's count and the Timeline's Re-Fly view; the rule itself is held by
`UnfinishedFlightsListRuleTests`. Regression on the same build, green 2026-12-29: GS-3 (_2049, a deployed
probe glanced at keeps its rewind point), RF-24 (_2051) and RF-25 (_2052), Fly and Seal on a safe ship. The in-game test `StableLeafGroupSealAndLastSlotReap`
(category Rewind, Space Center) asserts the new membership.

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| RF-37-four-probes-one-staging-two-lost | operator by the calibration discipline (stock-minimal, `satellite-carrier-lko`) | **Green 2026-12-29 (2026-12-29_2019).** One stage press lets go of four probes, two are lost: the list holds those two, all four slots stay open over a reload, the Timeline's Re-Fly view shows four Fly buttons | D5 controlled-decoupled-child; D9 rewind-to-separation |
| RF-38-four-probes-four-releases-two-lost | operator by the calibration discipline (stock-minimal, `satellite-carrier-lko`) | **Green 2026-12-29 (2026-12-29_2022).** The same with a separation for each probe (four rewind points); the first probe, safe and not listed, is flown again and the attempt discarded, which changes nothing | D5 controlled-decoupled-child; D9 rewind-to-separation, revert-during-refly-dialog |
| RF-39-tanker-visit-lists-nothing | operator by the calibration discipline (stock-minimal, `lab-lko-tender-rcs`) | **Green 2026-12-29 (2026-12-29_2046).** First flight 2026-12-29_2027 red on the lane's own step: act B's plain `LoadGame` is an in-session load and kept act A's flight; it now loads as the player does (`playerLoad`). A tanker undocks from a station; the flight ends once on the station and once on the tanker: nothing is listed, the tanker's row offers Fly and Seal | D1 switch-segment; D9 rewind-to-separation |
| RF-40-escape-is-not-listed | operator by the calibration discipline (stock-minimal, `kerbin-escape-probe-stack`) | **Green 2026-12-29 (2026-12-29_2048).** The crewed ship on a Kerbin escape (stored SubOrbital) and the stage it dropped (ends orbiting the Sun): neither is listed, both stay open | D5 controlled-decoupled-child; D9 rewind-to-separation |
