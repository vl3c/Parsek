// A station that was pushed since the recorded flight: what a ship has to change to meet it, and what a route or a loop then does.
// The rule: docs/dev/route-and-loop-rules.md, "When a station counts as moved" (owner, 2026-12-29).
//
// One body, one plane. The station was on a round orbit when the flight was recorded and met the ship at M. The ship came up to M on its last coast,
// from a lower orbit. The coast is aimed as the game does it (StationApproachCoast.cs): from one of four places on it to where it ended, moved along
// with the station, and what that changes of the ship's speed at both ends is what following costs.
const PUSH = 5, // m/s that a station may be pushed, all together: never a reason to stop
  PUSH_SHARE = 0.05, // of the station's speed, where that is less
  REACH = 100, // m/s that a ship may change its last coast by
  REACH_SHARE = 0.1,
  SLIDE = 300, // s: a ship that has no coast to aim slides over in the last 5 minutes
  SLIDE_FAST = 30, // m/s that it slides at most: with more to go it starts earlier
  STEEP = 1.5, // the fastest part of a smooth change, against its mean
  NOW_PUSH = 0.4, // today's game: a push of this size, by how far off the station is
  NOW_SPEED = 2, // and by its speed, m/s
  NOW_SHARE = 0.02,
  APART = 30, // m: a station this near to its place needs no other coast
  STARTS = 4,
  SHORTEST = 30; // s: of a coast that can be aimed
const add2 = (p, q, k = 1) => [p[0] + k * q[0], p[1] + k * q[1]],
  len = (p) => Math.hypot(p[0], p[1]),
  smooth = (x) => (x <= 0 ? 0 : x >= 1 ? 1 : x * x * (3 - 2 * x));
// Where a ship at p with speed v is dt seconds later, on any orbit (universal variables).
function fly(mu, [p, v], dt) {
  if (!dt) return [p, v];
  const r0 = len(p),
    q = Math.sqrt(mu),
    vr = (p[0] * v[0] + p[1] * v[1]) / r0,
    al = 2 / r0 - (v[0] * v[0] + v[1] * v[1]) / mu;
  if (al > 0) dt = near(dt, TAU / (q * al ** 1.5));
  const C = (z) => (z > 1e-6 ? (1 - Math.cos(Math.sqrt(z))) / z : z < -1e-6 ? (Math.cosh(Math.sqrt(-z)) - 1) / -z : 0.5 - z / 24),
    S = (z) => {
      const s = Math.sqrt(Math.abs(z));
      return z > 1e-6 ? (s - Math.sin(s)) / s ** 3 : z < -1e-6 ? (Math.sinh(s) - s) / s ** 3 : 1 / 6 - z / 120;
    };
  let x = al > 0 ? q * al * dt : (Math.sign(dt) * q * Math.abs(dt)) / r0;
  for (let i = 0; i < 60; i++) {
    const z = al * x * x,
      F = ((r0 * vr) / q) * x * x * C(z) + (1 - al * r0) * x ** 3 * S(z) + r0 * x - q * dt,
      D = ((r0 * vr) / q) * x * (1 - z * S(z)) + (1 - al * r0) * x * x * C(z) + r0,
      d = F / D;
    x -= d;
    if (Math.abs(d) < 1e-9 * Math.max(1, Math.abs(x))) break;
  }
  const z = al * x * x,
    f = 1 - ((x * x) / r0) * C(z),
    g = dt - (x ** 3 / q) * S(z),
    P = add2([f * p[0], f * p[1]], v, g),
    r = len(P),
    fd = (q / (r * r0)) * (al * x ** 3 * S(z) - x),
    gd = 1 - ((x * x) / r) * C(z);
  return [P, add2([fd * p[0], fd * p[1]], v, gd)];
}
// ---- the recorded flight. b: the body, h: the height of the station, km, coast: how long the last coast was, s (0: flown without time warp, so
// there is none to aim). It ends at M, at angle 0, at second 0, after it left the low orbit half a lap before; a shorter one began at a burn on the way.
function flown(b, h, coast) {
  const { mu, R } = O[b],
    rs = R + h * 1e3,
    vs = Math.sqrt(mu / rs),
    // from the low orbit, or from one a fifth lower than the station's when that is not lower
    r0 = R + (O[b].lo < 0.85 * h ? O[b].lo : Math.max(O[b].min, 0.8 * h)) * 1e3,
    a = (rs + r0) / 2,
    half = per(mu, a) / 2,
    way = coast ? Math.min(coast, half) : 0;
  return { b, h, mu, R, rs, vs, r0, half, way, TA: per(mu, rs), then: [[rs, 0], [0, vs]], end: [[rs, 0], [0, Math.sqrt(mu * (2 / rs - 1 / a))]] };
}
// ---- what became of the station: its place and speed where it passes nearest to M, at second 0.
// push: m/s along its way, on the other side of its orbit, where that moves it farthest here. raise: km, on a round orbit again.
function station(f, { push = 0, raise = 0 }) {
  if (raise) {
    const r = f.rs + raise * 1e3;
    return [[r, 0], [0, Math.sqrt(f.mu / r)]];
  }
  return fly(f.mu, [[-f.rs, 0], [0, -f.vs - push]], per(f.mu, 1 / (2 / f.rs - (f.vs + push) ** 2 / f.mu)) / 2);
}
const gapOf = (f, now) => len(add2(now[0], f.then[0], -1)),
  speedOf = (f, now) => len(add2(now[1], f.then[1], -1)),
  pushMost = (f) => Math.min(PUSH, PUSH_SHARE * f.vs),
  reachMost = (f) => Math.min(REACH * GROW, REACH_SHARE * f.vs);
// ---- the last coast, made to end where the station is now
function aim(f, now, most = Infinity) {
  if (f.way < SHORTEST) return null;
  const at = (s, t) => fly(f.mu, s, t),
    shift = (t) => {
      const p = at(now, t),
        q = at(f.then, t);
      return [add2(p[0], q[0], -1), add2(p[1], q[1], -1)];
    },
    S = shift(0),
    to = [add2(f.end[0], S[0]), add2(f.end[1], S[1])];
  let best = null;
  for (let k = 0; k < STARTS; k++) {
    const from = -f.way * (1 - k / STARTS);
    if (-from < SHORTEST) break;
    const [p, v0] = at(f.end, from);
    let v = v0,
      ok = false;
    for (let i = 0; i < 30 && !ok; i++) {
      const miss = add2(to[0], at([p, v], -from)[0], -1);
      if (len(miss) < 0.01) {
        ok = true;
        break;
      }
      const e = 0.01,
        o = at([p, v], -from)[0],
        c = [0, 1].map((j) => add2(at([p, add2(v, j ? [0, e] : [e, 0])], -from)[0], o, -1)).map((q) => [q[0] / e, q[1] / e]),
        d = c[0][0] * c[1][1] - c[1][0] * c[0][1];
      if (!d) break;
      v = add2(v, [(miss[0] * c[1][1] - c[1][0] * miss[1]) / d, (c[0][0] * miss[1] - miss[0] * c[0][1]) / d]);
      if (!(len(add2(v, v0, -1)) < f.vs)) break;
    }
    if (!ok) continue;
    const start = len(add2(v, v0, -1)),
      end = len(add2(at([p, v], -from)[1], to[1], -1)),
      cost = start + end,
      low = Math.min(...Array.from({ length: 49 }, (_, i) => len(at([p, v], (-from * i) / 48)[0])));
    if (cost <= most && low >= Math.min(f.r0, f.R + O[f.b].atm) - 100 && !(best && best.cost <= cost)) best = { from, p, v, cost, start, end };
  }
  return best;
}
// ---- the rule. mode: "new" is the rule of 2026-12-29, "game" is today's game. loop: a looped mission instead of a supply route.
// how: "same" it stands where it was, "aim" the ship bends its coast, "slide" it slides over, "far" it cannot follow
function follow(f, by, mode, coast = aim(f, station(f, by))) {
  const now = station(f, by),
    gap = gapOf(f, now),
    speed = speedOf(f, now),
    // as far off, and as much faster or slower, as the largest push allowed can bring it. Today's game takes the distance of a much smaller one
    worst = station(f, { push: mode == "new" ? pushMost(f) : NOW_PUSH }),
    small = gap <= gapOf(f, worst) + 1 && speed <= (mode == "new" ? speedOf(f, worst) + 0.01 : Math.min(NOW_SPEED, NOW_SHARE * f.vs)),
    most = mode == "new" ? reachMost(f) : REACH * GROW,
    aimed = coast && coast.cost <= most ? coast : null,
    how = gap <= APART ? "same" : !small && !(mode == "new" && aimed) ? "far" : aimed ? "aim" : "slide",
    lead = mode == "new" ? Math.max(SLIDE, (STEEP * gap) / SLIDE_FAST) : 20;
  return { now, gap, speed, small, most, coast, aimed: how == "aim" ? aimed : null, how, lead, slide: (STEEP * gap) / lead };
}
// The most that a change may be, 0 to top, while the ship still follows
function most1(top, ok) {
  let lo = 0,
    hi = Math.min(1, top);
  while (hi < top && ok(hi)) ((lo = hi), (hi = Math.min(top, 2 * hi)));
  if (ok(hi)) return hi;
  for (let i = 0; i < 24; i++) {
    const m = (lo + hi) / 2;
    if (ok(m)) lo = m;
    else hi = m;
  }
  return lo;
}
// The farthest that a ship of this flight can follow a station that was raised, or sank (sign -1), km
const reachKm = (f, sign = 1, mode = "new") => most1(sign > 0 ? 50 * (f.rs / 1e3) : f.h - O[f.b].min, (k) => follow(f, { raise: sign * k }, mode).how != "far"),
  // and how far off a station may pass that was pushed, km
  pushedKm = (f) => gapOf(f, station(f, { push: most1(0.35 * f.vs, (v) => follow(f, { push: v }, "new").how != "far") })) / 1e3;
