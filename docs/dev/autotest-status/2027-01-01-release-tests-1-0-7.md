# Flights of every lane for 1.0.7: what they found in the lanes

The lanes fly on one commit of main (15389d6e88), daily lanes first, then the lanes that are new or changed since 1.0.6, then the rest.
No new lane here.

- Daily lanes: 42 of 42 green.
- `L5-career-contract-complete` read one recording where its pin wanted exactly two (`2027-01-01_0153`): the capsule stood 4.98 s on the
  ground before it was recovered, and the cut at the landing needs 5.0 s. Right by the rule. The pin is 1 or 2 now, as on
  `L3-career-science-recover`.
- `RSC-19-heavy-station-from-the-owners-game`: the game stood still once while loading (`2027-01-01_0347`), todo FREEZE-ON-LOAD-ONCE.
- `AST-4-klaw-refly`, `RF-14-rtl-refly-load-sweep` and `RF-29-restart-after-a-merged-refly` each read one recording more than their pin
  (`2027-01-01_0634`, `_0645`, `_0842`). Right by the rule: since PR 4074 a merge keeps the re-flown ship's first half second, up to the
  rewind point, as a piece of its own. The pins count it now. Four lanes whose last green flight had that cut refused get the same number
  before they fly: `ESP-2`, `RF-33`, `RF-35`, `VN-14` (derived); `STR-2`'s window moves by one.
- `DSI-1-duna-station-ike-orbit-record` was given up by its pilot twice (`2027-01-01_0727`, `_0745`): its orbits of Ike ended at 19.1 and
  18.0 km where it wanted 20 km or more. It takes 16 km now, 3 km above the highest ground.
- `WF-1-world-first-reearned-after-rewind` found a fault, mended in PR 4248 (todo AWARD-RIGHT-AFTER-AN-EVA-FILED-UNDER-NO-FLIGHT).
- `MRW-29-whole-mun-mission-to-its-end` stopped twice at its flag (`2027-01-01_0829`, `_0851`): the lander stood on a slope and the kerbal
  fell over. Stock lets the kerbal you control up only while a movement key is pressed, and the step pressed none. `PlantFlag` holds one
  now while he lies there.
- `RVR-29-route-ended-at-earlier-stop` (`2027-01-01_1124`, `_1130`): both runs delivered at their times, 44279.10 and 65828.52. The line its
  launch grid was read from is no longer written for a route that has run nothing yet; the lane reads the grid from the waiting line now.
- `LSD-23-mission-loop-two-stations` (`2027-01-01_1218`, `_1225`): same launch, same method; since PR 4155 the plan asks one more method first
  (ground-on-the-way) and names why it does not apply. The pin lists both.
- `LX-4-refly-an-open-slot-of-a-running-loop` (`2027-01-01_1328`): the Re-Fly and its merge went as before; the watching Jumping Flea then had
  no pilot (`0 are available`), and stock asked about a ship without control. Since PR 4106 nobody stands in for a kerbal who is away, and no
  other kerbal of this save is at home. The lane watches from a probe now.
- `MRW-5-rewatch-jump` (`2027-01-01_1852`): everything as before, but the map opened 1.96 s after V, before the camera's 2.0 s ease had ended, so
  the view it came back to (the ease's end, pitch -69.5) differed by 0.3 degrees from the last one (-69.2). Earlier runs had 2.0 to 3.2 s
  there. The map opens one second later now.
- `RVR-36-route-base-driven-away` (`2027-01-02_0442`): both deliveries and the hold as before; the message now says how far the base stands from
  its place, `(105 m away)` (owner, 2026-12-29). The lane was last flown the day before that ruling was built. The pin reads the distance too.
