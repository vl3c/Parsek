# KSCE-1 and KSCE-2: launch sites and money of KSC Enhanced

Two lanes on `modded-sites`, which now also installs KSC Enhanced 2.0.0 and the three model packs it needs
(todo LAUNCH-SITE-MOD-SUPPORT-PRIORITY). The four zips are seeded from a CKAN download folder and never
downloaded by provisioning. KKS-1 passed again on the
build of KSCE-2 (`2026-12-28_1409`). The in-game category is `KscEnhanced` (four cells, SPACECENTER).

| Test case | Tier | Parsek surface verified | Coverage cells |
| --- | --- | --- | --- |
| KSCE-1-ksc-enhanced-pads-and-runway | operator by the calibration discipline (modded-sites; tag `flown`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1423` PASS** attempt 1, with the name rule's line. The first flight (`2026-12-28_1400`, PASS) recorded from the rollout, before the ground wrote its stock name; the runway recording starts 8 s later now. A ship on Launch Pad 2 and a plane on KSC Runway 2, both Kerbal Konstructs copies of stock buildings: each recording names its own site, no replay stands on it, and after a rewind the plane is put away | - |
| KSCE-2-ksc-enhanced-career-money | operator by the calibration discipline (modded-sites; tag `flown`) | **LIVE-PROVEN 2026-12-28: `2026-12-28_1355` PASS** attempt 1, `total=4 passed=4`. In a career: Launch Pad 2's price and refund filed once under its name, a destroyed building of it back up for good when the pad is reopened, the extra recovery money filed once | D8 facilities, funds, ksp-state-patcher; D14 career, scene-ksc |
