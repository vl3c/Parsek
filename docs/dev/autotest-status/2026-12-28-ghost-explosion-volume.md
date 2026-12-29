# H30 checks that a ghost's explosions follow the Ghost audio setting

Todo GHOST-EXPLOSIONS-IGNORE-THE-VOLUME-SETTING. No new lane: H30-ghost-audio runs the GhostAudio category, which has
three more cells (`GhostExplosionVolumeInGameTests`), `total=12`:

- `GhostExplosion_FollowsTheSetting_ARealOneDoesNot`: at 25%, a ghost's blast and two ghosts' blasts in one play at a
  quarter of stock's volume; a real part's blast, and one that a ghost and a real part share, at stock's.
- `GhostExplosion_AtZero_IsSilent`: at 0% the explosion is drawn and its source is at volume 0.
- `OneShotUnderWay_FollowsTheVolumeSetAfterIt`: measures the output of a sound started by `PlayOneShot` before and after
  its source is turned down. On a machine that gives no audio output it skips, and the lane reds.

First flight `2026-12-28_1645`: PARSEK-FAIL, 8 passed, 2 failed, 2 skipped. Both volume cells read 1.00 one frame after the
fix had turned the source down: stock's `VolumeController` on the effect sets it again in its `Start`. Corrected. The third
cell skipped, its limit too high for a listener at 1%; it now compares a ratio.

Second flight `2026-12-28_1650`: PASS on attempt 1, `total=12 passed=11 failed=0 skipped=1`, pinned whole (the skip is the
Space Center cell). Measured at 25%: real 1.000, ghost 0.250, shared 1.000 and 1.000, two ghosts 0.250; at 0% silent; the
output of a one-shot under way 0.00354 to 0.00088.
