# ParsekTestLaunchSites

Test-only configs the `modded-sites` profile installs beside Kerbal Konstructs and KSC Switcher
(`repoFolder` in `profiles/modded-sites.toml`). Never part of a Parsek release.

- `TestPads.cfg`: two Kerbal Konstructs launch sites built from the mod's own invisible
  `UniversalSpawnPoint` static, free and open in every game: "Parsek Test Pad" on Kerbin, 1 km
  south of the KSC runway, and "Parsek Test Mun Pad" on the Mun, where the fixture
  `mun-landing-recorded` has its lander.
- `SecondSpaceCenter.cfg`: a second KSC Switcher site, `parsektestnorth`, 0.5 degrees north of the
  stock KSC. A save picks it with `LastLaunchSite = parsektestnorth` in its `LastKSC` scenario; every
  other save keeps the mod's default, the stock spot.

`ModdedLaunchSiteInGameTests` compares the live game with these positions.
