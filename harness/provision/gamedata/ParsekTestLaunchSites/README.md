# ParsekTestLaunchSites

Test-only configs the `modded-sites` profile installs beside Kerbal Konstructs and KSC Switcher
(`repoFolder` in `profiles/modded-sites.toml`). Never part of a Parsek release.

- `TestPads.cfg`: three Kerbal Konstructs launch sites built from the mod's own invisible
  `UniversalSpawnPoint` static, free and open in every game: "Parsek Test Pad" on Kerbin, 1 km
  south of the KSC runway, "Parsek Test Mun Pad" on the Mun, where the fixture
  `mun-landing-recorded` has its lander, and "Parsek Test Duna Pad" on Duna, which no lane launches
  from: it is there because the position stock stores for a site that far away is tens to
  hundreds of metres off, and Parsek must not use it.
- `SecondSpaceCenter.cfg`: a second KSC Switcher site, `parsektestnorth`, 0.5 degrees north of the
  stock KSC. A save picks it with `LastLaunchSite = parsektestnorth` in its `LastKSC` scenario; every
  other save keeps the mod's default, the stock spot.

`ModdedLaunchSiteInGameTests` compares the live game with these positions.
