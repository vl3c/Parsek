# PSW-1: the watch after a switch arms once the kerbal has let go of the ladder

No new lane; the row of PSW-1-post-switch-seed-order is edited in `../autotest-status.md`.

RED `2026-12-27_1523` (PARSEK-FAIL, expectation, on eede23f43e): `trigger=OrbitChange` started the kerbal's recording
0.2 s after the let-go, 10 s before the lane's own spin, so `trigger=AttitudeChange` and the skipped seed point it is
about never came. The mod was right: the kerbal's orbit had changed. The recordings of the run's save show the bump:
within 0.1 s the kerbal lost 0.24 m/s (149 m of semi-major axis, the limit is 5 m) and began to turn at 38 degrees a
second, while the ship gained 0.8 m, the opposite half of one push. In the green flight `2026-12-25_1818` the ship's
orbit does not change. One let-go in the last 26 archived flights of CI-1 and PSW-1 did this.

CORRECTED: the watch is off during the EVA. After the let-go a SpinVessel of 0.001 rad/s takes out any turn, stock's own
`]` and `[` keys switch away and back with the watch on, and the lane waits until 436 before its spin. Both required
patterns are unchanged and still refuse an orbit trigger.

GREEN `2026-12-27_1534` (attempt 1, 121 s): let-go at 17:36:00, watch armed at 17:36:05, spin at 17:36:11,
`trigger=AttitudeChange decision=PromoteTrackedRecording`, then `Seed point skipped: reason=post-switch attitude
baseline ... seedUT=429.07 lastRecordedUT=436.21`. This let-go had no bump, so the case with one is covered by the order
of the steps, not by a flight.
