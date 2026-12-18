# Plan: re-aim to eccentric targets (Moho, Eeloo) - the fixed v-infinity search, measured

Status 2026-12-18: steps 1, 2 and 3 DONE (branch `claude/project-thread-9z85s3`, PR #3308). Step 3
flew M2-periodicity-solver green (20 of 20 loop windows on the planet for Moho and Eeloo, none
banded) and V11A / V12A / V13A green with their armed tokens unmoved; the band constants are now
documented as a fallback width. Step 4 stays unbuilt. Todo entry
REAIM-ECCENTRIC-FIXED-VINF-SEARCH, which also records where the build departed from this plan.

Short answer: the measurement does not support building the fixed v-infinity transfer search. It
shows two smaller defects that cause every bad window in the sample, and both have small repairs.
The plan is those two repairs (steps 1 and 2). The fixed v-infinity search is kept here as a
described, not recommended, step 4.

## 1. The question

Owner request: does the "compatibility method" of Gavira-Aladro and Bombardelli ("Lambert-Free
Solution of Multiple-Gravity-Assist Optimization Problem", Journal of Guidance, Control, and
Dynamics, 2024, DOI 10.2514/1.G007999; implemented in the planner github.com/ArolaunTech/kspmga)
improve the mission-loop re-aim solver for eccentric targets?

The method in plain terms: fix how fast the ship leaves the launch planet (the v-infinity of the
escape burn). For a candidate target position there are at most four departure velocities of that
speed whose orbit passes through it (the roots of a quartic). Each gives a flight time; the target
is only really there at one time. So walk the target around its whole orbit (about 100 points),
watch the difference between "time the ship needs" and "time the target needs" change sign, and
refine each sign change with regula falsi. The result is every ballistic arrival the recorded burn
can reach, with no Lambert solve.

The idea for Parsek was: keep the recorded escape burn's energy, find the exact arrival, and stop
depending on the time-of-flight band of `Reaim/ReaimTofSearch.cs` (recorded tof +-6%, widened with
target eccentricity to at most +-20% by the placeholder constants `EccGain` and
`MaxHalfWidthFraction`).

## 2. What the code does today (read before the numbers)

`ReaimPlaybackResolver.BuildWindowSegments`, direct departure (both committed recordings are
direct; `DepartedFromHeliocentricPark` is false):

- The departure is fixed at the loop's replay time of the recorded departure, `D_k`.
- The drawn heliocentric leg always covers the full recorded span, departure to recorded arrival.
  The in-SOI replay starts at the recorded arrival on the loop clock. Nothing on this path moves
  the arrival (the capture re-time, `captureShift`, exists only on the parking-departure path and
  only moves the arrival earlier).
- So the only candidate whose drawn leg ends ON the target is candidate 0, the recorded tof. A
  Lambert solve from the launch planet at `D_k` to the target's real position at
  `D_k + recorded tof` exists in every window; an eccentric target changes the transfer's shape
  and speed, not whether it exists. There is no "needed tof" that drifts out of a band.
- A candidate with another tof is aimed at where the target is at `D_k + that tof`, but is drawn
  until `D_k + recorded tof`. Its line ends off the target. `design-mission-periodicity.md`
  ("REJECTED approach: the tof-as-phase-lever") already states the cause: the synthesized tof
  reshapes the arc and re-times nothing.

So the band is not a search for the right transfer. It is a fallback for when candidate 0 is
refused, and what it finds is drawn with a gap at the arrival.

## 3. The measurement

`Source/Parsek.Tests/ReaimEccentricWindowMeasurementTests.cs`, run with
`scripts/cloud-test.sh -class Parsek.Tests.ReaimEccentricWindowMeasurementTests -xml out.xml`
(the tables are the test's output; 4 tests, about 5 s, same output on repeat runs under mono;
the Windows .NET host may differ in the last bits, which the asserts' margins absorb).

It is a MODEL of the window search, because the live synthesizer needs stock `Orbit` and
`CelestialBody`: the planets are two-body conics from the stock elements; the Lambert solve
(`UvLambert`), the candidate list (`ReaimTofSearch.BuildCandidateTofs`) and every guard helper
(sane conic, direction, the tilt dispositions) are the product's own code in the product's order;
the encounter check is the product's 96-sample proximity rule plus a fine search near the arrival
in place of stock's patched-conic pass. The plan comes from the committed recordings
(`moho-orbit-recorded`, `eeloo-orbit-recorded`) through `ReaimClassifier.Classify`. Twenty loop
windows each, stepped by whole synodic periods (Moho 1, Eeloo 5). For Moho this is a sample, not
the loop's own windows: `ReaimWindowPlanner.PadAlignLaunch` sets the Moho cadence to 135 sidereal
days (2,909,172.4 s, as V11A's header records) and moves D0 to 3,361,722.05, while the model steps
434,377.6 + k x 2,918,346.4, so it drifts about 9,174 s per window. Eeloo's 5-synodic cadence is
not pad-aligned, so its windows are the loop's; the lane's window is the table's w1.

The model is tied to the game: for the window that lanes V11A and V12A flew, it returns the
conic the game printed (for Moho this is a separate check at the lane's departure, not the
table's w0, whose ecc is 0.465). Moho: sma 9076495286 against 9076495318, ecc 0.5023, inc 23.5906,
tilt `retained`, all as printed. Eeloo: sma 47537901015 against 47537901349, ecc 0.7529,
inc 4.0725, tilt `noop`, all as printed.

Columns: `today` = the candidate the search takes (c0 = recorded tof); `why c0 failed`; `miss` =
how far from the target the drawn leg ends, in target SOI radii; then, with the two repairs of
section 5, the candidate-0 transfer's eccentricity, v-infinity (m/s) and tilt disposition; last,
the arrival shift (s) of the nearest transfer that keeps window 0's v-infinity.

Moho (recorded tof 2,446,150 s; band +-16%, 65 candidates; Moho SOI 9,647 km):

```
 w | today | tof off | why c0 failed          |  miss | ecc   | v-inf | tilt             | fixed v-inf shift
 0 | c0    |  0.0%   | -                      |   0.0 | 0.465 |  3241 | retained         |         0
 1 | c0    |  0.0%   | -                      |   0.0 | 0.503 |  4422 | retained         |     93853
 2 | c0    |  0.0%   | -                      |   0.0 | 0.395 |  2490 | noop             |    -17622
 3 | c0    |  0.0%   | -                      |   0.0 | 0.439 |  3173 | retained         |      8228
 4 | c0    |  0.0%   | -                      |   0.0 | 0.518 |  5417 | retained         |   -105037
 5 | c0    |  0.0%   | -                      |   0.0 | 0.407 |  2959 | retained         |    -12471
 6 | c0    |  0.0%   | -                      |   0.0 | 0.414 |  3127 | retained         |     11564
 7 | c0    |  0.0%   | -                      |   0.0 | 0.526 | 10443 | retained         |    -39688
 8 | c0    |  0.0%   | -                      |   0.0 | 0.422 |  3201 | retained         |     -2544
 9 | c0    |  0.0%   | -                      |   0.0 | 0.395 |  3133 | retained         |      9004
10 | c0    |  0.0%   | -                      |   0.0 | 0.527 |  2905 | noop             |     25370
11 | c0    |  0.0%   | -                      |   0.0 | 0.438 |  3388 | retained         |     11397
12 | c0    |  0.0%   | -                      |   0.0 | 0.383 |  3214 | retained         |      1751
13 | c15   | +4.0%   | repin-miss (8.4 SOI)   |  47.0 | 0.519 |  3173 | retained-on-miss |     17564
14 | c0    |  0.0%   | -                      |   0.0 | 0.456 |  3582 | retained         |     29252
15 | c0    |  0.0%   | -                      |   0.0 | 0.379 |  3409 | retained         |     -7389
16 | c0    |  0.0%   | -                      |   0.0 | 0.502 |  3285 | retained         |     -8908
17 | c0    |  0.0%   | -                      |   0.0 | 0.475 |  3824 | retained         |     51461
18 | c10   | -2.5%   | repin-miss (30.3 SOI)  |  31.1 | 0.382 |  3957 | retained-on-miss |    -14954
19 | c0    |  0.0%   | -                      |   0.0 | 0.478 |  3271 | retained         |     -4797
```

Eeloo (recorded tof 41,843,984 s; band +-19%, 77 candidates; Eeloo SOI 119,083 km):

```
 w | today    | tof off | why c0 failed          |  miss | ecc   | v-inf | tilt             | fixed v-inf shift
 0 | c0       |  0.0%   | -                      |   0.0 | 0.741 |  4425 | retained         |         0
 1 | c3       | +1.0%   | lambert                |  11.2 | 0.753 |  4728 | noop             |  -1594477
 2 | faithful | -       | repin-miss (16.8 SOI)  |     - | 0.816 |  5392 | retained-on-miss |      none
 3 | c0       |  0.0%   | -                      |   0.0 | 0.758 |  5311 | retained         |   1715076
 4 | c3       | +1.0%   | lambert                |  11.4 | 0.721 |  3880 | retained         |   3192140
 5 | c0       |  0.0%   | -                      |   0.0 | 0.817 |  5700 | noop             |      none
 6 | c0       |  0.0%   | -                      |   0.0 | 0.776 |  4912 | retained         |   2281850
 7 | c6       | -1.5%   | lambert                |  14.5 | 0.707 |  3547 | retained         |  -4398839
 8 | c0       |  0.0%   | -                      |   0.0 | 0.813 |  5856 | noop             | -15605839
 9 | c0       |  0.0%   | -                      |   0.0 | 0.791 |  4688 | retained         |   4671197
10 | c65      | -16.5%  | repin-miss (12.3 SOI)  | 114.4 | 0.714 |  3429 | retained-on-miss |  -3267432
11 | c0       |  0.0%   | -                      |   0.0 | 0.800 |  5756 | noop             |  -9678656
12 | c0       |  0.0%   | -                      |   0.0 | 0.804 |  4813 | retained         |      none
13 | c0       |  0.0%   | -                      |   0.0 | 0.729 |  2981 | noop             |  -2100719
14 | c3       | +1.0%   | lambert                |  10.2 | 0.776 |  5298 | noop             |  -4978730
15 | c0       |  0.0%   | -                      |   0.0 | 0.812 |  5130 | retained         |      none
16 | c0       |  0.0%   | -                      |   0.0 | 0.746 |  4928 | retained         |    606147
17 | c1       | +0.5%   | lambert                |   5.7 | 0.743 |  4483 | noop             |   -304366
18 | c44      | +11.0%  | repin-miss (8.9 SOI)   |  57.0 | 0.817 |  5486 | retained-on-miss |      none
19 | c0       |  0.0%   | -                      |   0.0 | 0.763 |  5233 | retained         |   1953771
```

Totals (windows taking candidate 0 / another candidate / faithful, of 20):

```
                                      Moho          Eeloo
today (model)                         18 / 2 / 0    12 / 7 / 1
+ bracketed Lambert solve             18 / 2 / 0    17 / 2 / 1
+ keep the conic when a re-pin misses 20 / 0 / 0    20 / 0 / 0
```

What the numbers say:

1. No window in the sample fails because the band is too narrow. Every window that leaves
   candidate 0 does so for one of two reasons, below.
2. `lambert` (Eeloo, 5 of 20): the recorded Eeloo transfer is a slow long-way arc (tof 1.22 times
   the Hohmann time, swept angle 242 degrees). On an arc over 180 degrees the Newton iteration in
   `UvLambert.Solve` starts at z = 0, and its first step jumps past z = (2 pi)^2 (measured on the
   lane's own window: z goes 0, 53.2, 58.2, 65.1, ... while the root is at 17.15). From there it
   wanders, and whether it ever comes back depends on the last bits of the inputs. The game solved
   the lane's window; the model, whose inputs agree with the game to about 8 digits, does not. A solution exists every
   time: a bracketed solve finds it, and it is the conic the game printed. So the Eeloo "today"
   row is a sample of how often this happens, not a prediction of which windows fail in the game.
3. `repin-miss` (Moho 2, Eeloo 3 of 20): the tilt correction fires (the solved plane is steeper
   than the target's and the achievability gate says the target's plane is reachable), the conic
   is re-pinned onto the target's plane, and the re-pinned conic then passes 8 to 30 SOI radii
   from the target. The candidate is refused, although the conic it started from passes through
   the target's centre. (The `Retain` disposition keeps exactly that conic when the gate says
   unreachable; this is the same case found one step later.)
4. What the band gives those windows today: a line that ends 5.7 to 114 SOI radii from the
   target (Moho: 300,000 to 450,000 km; Eeloo: 680,000 km to 13.6 million km), or the recorded
   transfer.
5. With both repairs every window uses the recorded tof: the leg ends on the target at the
   recorded arrival, and the hold and trim machinery is untouched.
6. Fixed v-infinity (window 0's value, 3241 m/s Moho, 4425 m/s Eeloo). Moho: a transfer exists
   in 20 of 20 windows; its arrival is within one Kerbin day of the recorded one in 14, median
   shift 12,471 s (3.5 hours), worst 105,037 s (4.9 Kerbin days). Eeloo: a transfer exists in 15
   of 20; within one day in 1 (window 0 itself); median shift 2,281,850 s (106 Kerbin days),
   worst 15,605,839 s (722 Kerbin days). Five Eeloo windows have none at all.
7. The speed the drawn transfer implies does vary: with the recorded tof kept, the v-infinity at
   departure runs 2490 to 10443 m/s at Moho and 2981 to 5856 m/s at Eeloo. This is the one thing
   a fixed v-infinity search would improve. A player cannot read it off the map; what shows is the
   angle at which the line leaves Kerbin and how fast the icon first moves.
8. "The recorded v-infinity" is not one number. The Moho recording's own heliocentric leg leaves
   at 2468 m/s in the ecliptic (inclination 0.01 degrees, with corrections later); the single
   conic that reaches Moho from the same departure needs 3241 m/s at 23.6 degrees. The transfer
   the loop draws was never the one flown.

Not measured here: stock's patched-conic pass (the fine search stands in for it; the five
re-pin misses are 8 SOI radii or more, so no stock encounter is plausible), the
parking-departure path (no eccentric-target recording with a heliocentric park exists), and
whether these windows read the same in the game (step 3).

## 4. Why not the fixed v-infinity search

- The arrival moves and nothing can carry it. On the direct path the in-SOI replay starts at the
  recorded arrival on the loop clock. Moving it needs three new things: a capture re-time on the
  direct path in both directions (today: parking path only, earlier only); a leg that keeps
  being drawn through inserted time when the arrival is later (the arrival hold is a wait at the
  SOI edge, not more transfer); and a per-window shift fed into the hold and trim planners, which
  today work from the recorded arrival. All of it is in the loop clock both render paths share.
- The room is not there. A later arrival lengthens the span; the cadence is the smallest whole
  number of synodic periods that holds the span and must not change per window (owner ruling:
  the cadence stays synodic). Eeloo's median shift is 106 days and five windows have no transfer,
  so the search would still need today's fallback behind it.
- It fixes nothing a player sees that the two repairs do not fix. The visible faults are lines
  that end off the target and windows that fall back to the recorded transfer.
- kspmga's search is randomized (`Math.random` throughout `js/mga.js`); re-aim must give the same
  answer on every load. Only the deterministic core (sample, bracket, refine) could be used, and
  that core is ordinary root bracketing.

What is worth keeping from the method is that discipline: bracket the root first, refine inside
the bracket. Step 1 applies it to our own Lambert solve.

## 5. The plan

Nothing is written to a recording; all of this is playback. No per-leg Lambert inside a moon
system is added (the solve stays the one heliocentric leg). A window that cannot be solved still
fails closed to faithful and is never skipped.

### Step 1: a bracketed fallback in `UvLambert.Solve`

File: `Source/Parsek/Trajectory/UvLambert.cs` (owned and extended, per the Reuse mandate; the
`ITransferSolver` seam and its contract do not change; MechJebLib's Gooding stays the sanctioned
swap if this is not enough).

- When the Newton iteration fails (does not converge, leaves the single-revolution range
  z < (2 pi)^2, or fails the residual check), solve the same time equation by bracketing: it
  rises with z across the single-revolution range, so bisection (or regula falsi with a
  bisection guard) between a low z and just under (2 pi)^2 cannot leave the branch. Then the
  same Lagrange coefficients give the velocities.
- Byte-identical where it matters: a solve that converges today returns before the fallback
  runs, so every Duna, Dres, Eve and Jool window, the Curtis 5.2 case, both armed arrival lanes
  and the Mission Profile's measured orbit (which refuses arcs of 180 degrees or more before it
  calls) are unchanged. The measurement found no Newton answer off the single-revolution branch
  (0 of the candidate solves the today pick tried before it accepted one), so no accepted window
changes conic.
- Determinism: the fallback is not chaotic, so the answer stops depending on last-bit behaviour
  of the runtime. Cost: at most about 60 evaluations of the time equation, only after a Newton
  failure, once per window per member (the resolver caches the window).
- Tests: `UvLambertTests` (Curtis 5.2 unchanged to the bit; round trips by propagation for swept
  angles 190 to 350 degrees; the lane V12A Eeloo window as a fixed vector that Newton alone
  fails; still fail-closed on collinear endpoints and bad input);
  `ReaimEccentricWindowMeasurementTests` drops its own prototype solve and asserts the "today"
  and "bracketed" rows are equal.

### Step 2: a re-pinned conic that misses the target keeps the conic it came from

File: `Source/Parsek/Reaim/ReaimTransferSynthesizer.cs`, after the `Fire` disposition's encounter
check.

- When the tilt correction fired and neither stock's patched conics nor the proximity check finds
  the target, rebuild the conic from the un-corrected velocity and run the same encounter checks
  on it. This is the existing `Retain` outcome reached one step later; the decision goes in a
  pure helper beside `DecideTiltDisposition`.
- Log it on the tilt line (`state=retained reason=repin-missed-target`) and count it in a new
  counter; do not reuse `UnreachablePlaneDeclineCount`, whose zero for Duna is an in-game
  invariant.
- Byte-identical: a re-pin that reaches the target (the Duna case the correction was built for)
  is untouched; `Noop` and `Retain` are untouched.
- Tests: xUnit for the pure decision; the measurement test's third row becomes the product's
  behaviour for these windows; in game, `ReaimEndToEndInGameTest` gets the five measured windows
  as pinned departures (the model's Moho windows 13 and 18 and Eeloo 2, 10 and 18; for Moho re-derive
  them on the pad-aligned cadence first, since the model's Moho windows are not the loop's) asserting candidate 0 and an arrival inside the SOI.

### Step 3: read it in the game

- A manual 20-window sweep through the pinned harness for Moho and Eeloo (the `re-aimed transfer
  ready` line prints `devFromRecorded`; the `seam-endpoint` census prints `outsideSoi`), before
  and after steps 1 and 2. Re-fly V11A, V12A and V13A: their armed tokens must not move.
- Then decide the band constants. If the sweep shows the widened band is no longer reached on
  the direct path, `EccGain` and `MaxHalfWidthFraction` stop being "unmeasured placeholders for
  eccentric targets" and become "fallback width, parking path is the live consumer"; fix the
  comment and close lane V12A's finding M-MIS-3-BAND-COMPUTED-NOT-EXERCISED
  (`autotest-status.md`). No constant changes before the sweep.

### Step 4 (not recommended): the fixed v-infinity search

Only if the owner wants the drawn transfer to carry the recorded burn's speed and accepts a
moving arrival. It would be a pure helper behind `ReaimTofSearch` returning arrival candidates
for a given v-infinity, found by bracketing over the tof with the owned Lambert solve (the test's
`FixedVInfTofs` is that prototype; about 500 to 530 solves per window, once per window), gated to
eccentric targets and to shifts the cadence slack holds, with step 1 to 3 behaviour as the
fallback. It needs the three loop-clock changes of section 4 first; those are the cost, not the
search.

### License

kspmga is GPL-3.0 and Parsek is MIT. kspmga's code was read only to understand the method and
nothing of it is used. Steps 1 and 2 are written from our own `UvLambert` (Curtis, "Orbital
Mechanics for Engineering Students", Algorithm 5.2; Bate, Mueller and White) plus textbook root
bracketing. If step 4 is ever built it is written from the paper and textbook mathematics, never
ported from kspmga.

## 6. Risks

- The model is not the game. Step 3 is the check; steps 1 and 2 are each safe on their own
  (they only act where a candidate is refused today).
- A retained conic can be steep (the Moho window-0 conic is at 23.6 degrees today and is
  accepted). Step 2 makes more windows look like that instead of ending off the target.
- A lane that pins a tilt or decline token on a window whose outcome changes would red. The
  armed arrival lanes pin window 0 (candidate 0 already); check V10 and V13A tokens before
  merging step 2.
- The bracketed solve must not be reached on an arc Newton already solves; the "today equals
  bracketed" assert and the Curtis bit-equality test hold that.

## 7. Questions for the owner

1. On a looped Moho or Eeloo mission some windows draw the transfer line ending far from the
   planet (measured up to 450,000 km at Moho and 13.6 million km at Eeloo), or replay the old
   recorded transfer. Fix that so every window's line ends on the planet at the recorded arrival
   time? Recommended: yes (steps 1 and 2).
2. With that fix the line always starts at Kerbin and ends on the planet on time, but in some
   windows it implies leaving Kerbin faster or slower than the ship you flew (Moho: 2.5 to
   10.4 km/s against about 3.2). Accept that? Recommended: yes. The alternative keeps your burn's
   speed and moves the arrival: by hours at Moho, by a median of 106 days at Eeloo, with no such
   transfer at all in 5 of 20 Eeloo windows.
3. In the windows where flattening the transfer onto the planet's orbit plane makes it miss the
   planet, show the tilted transfer that does reach it (as other windows already do)?
   Recommended: yes.
4. Should the wide time-of-flight search stay as the last fallback (it draws a line that ends off
   the planet) or should such a window show the recorded transfer instead? Recommended: leave it
   as it is until the in-game sweep of step 3 shows whether any window still reaches it.
5. Is a steady burn speed across windows worth a moving arrival day (step 4)? Recommended: no.
