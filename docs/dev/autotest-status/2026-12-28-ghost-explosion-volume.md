# H30 checks that a ghost's explosions follow the Ghost audio setting

Todo GHOST-EXPLOSIONS-IGNORE-THE-VOLUME-SETTING. No new lane: H30-ghost-audio runs the GhostAudio category, which has
three more cells (`GhostExplosionVolumeInGameTests`), `total=12`:

- `GhostExplosion_FollowsTheSetting_ARealOneDoesNot`: at 25%, a ghost's blast and two ghosts' blasts in one play at a
  quarter of stock's volume; a real part's blast, and one that a ghost and a real part share, at stock's.
- `GhostExplosion_AtZero_IsSilent`: at 0% the explosion is drawn and its source is at volume 0.
- `OneShotUnderWay_FollowsTheVolumeSetAfterIt`: measures the output of a sound started by `PlayOneShot` before and after
  its source is turned down. It skips on a machine that gives no audio output, and then the lane does not prove the fix: look for `One-shot under way: peak` in the log.

Not flown yet: `passed=` and `skipped=` stay open in the spec, and H30 is in `INTERIM_PIN_IDS`, until the first flight.
