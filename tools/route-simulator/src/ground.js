// ---- from the ground to a station round the same body. The launch site lies on the equator and the recorded flight set off
// in the station's own plane. The whole recorded flight is turned with the body, so takeoff, climb and fallen stages stay
// exactly on their ground. The ship leaves when the station then passes the turned meeting point: early or late by no more
// than the station's own margin, and beside it by no more than 2% of its speed can move the ship over on the last quarter lap.
// Its way there is turned from the recorded one by no more than SLANT, a tenth of its speed: on the other side of its orbit a
// station with a steep tilt crosses the very same point the other way, north instead of south.
const SLANT = 0.1;
function pad(body, Bo, tilt = 0, turn = 0, park = false) {
  const lo = O[body].lo,
    s = same(body, [lo, lo], Bo, 0, turn),
    up = s.TA / 4,
    c = { ...s, kind: "pad", TA: rot(body), wr: O[body].w, up, tau: up + s.tau, tilt: (tilt * Math.PI) / 180, tiltD: tilt, h1: 0 };
  c.back = tilt > 90;
  c.pass = TAU / Math.abs(((c.back ? -1 : 1) * TAU) / c.TB - c.wr);
  c.tol = c.TB * TOL;
  c.far = Math.max(500, (LIM * Math.sqrt(c.mu / c.aB) * (c.TB / 4)) / 1.5);
  c.meet = in3(c, [-c.rM, 0]);
  // park: the recorded flight went up into a low orbit first. Only a level station can use that (padParked)
  c.park = park && !tilt;
  return c;
}
// a point of the station's plane (the launch site lies at angle -90 degrees in it) in space; z points north
const in3 = (c, [x, y]) => [x * Math.cos(c.tilt), y, x * Math.sin(c.tilt)],
  spin = ([x, y, z], a) => [x * Math.cos(a) - y * Math.sin(a), x * Math.sin(a) + y * Math.cos(a), z];
const speedAt = (c, s) => {
  const p = in3(c, posB(c, s - 0.5)),
    q = in3(c, posB(c, s + 0.5));
  return [q[0] - p[0], q[1] - p[1], q[2] - p[2]];
};
// a launch at L: how late the station is at its nearest, how far beside the turned meeting point it passes then, and how far
// its way there is turned (slant, as a share of its speed)
function passing(c, L, ph) {
  const m = spin(c.meet, c.wr * L),
    s0 = L + c.tau - ph,
    d = (s) => {
      const p = in3(c, posB(c, s0 + s));
      return Math.hypot(p[0] - m[0], p[1] - m[1], p[2] - m[2]);
    };
  let lo = -c.TB / 12,
    hi = -lo;
  for (let i = 0; i < 40; i++) {
    const a = lo + (hi - lo) * 0.382,
      b = lo + (hi - lo) * 0.618;
    if (d(a) < d(b)) hi = b;
    else lo = a;
  }
  const late = (lo + hi) / 2,
    v = speedAt(c, s0 + late),
    was = speedAt(c, 0),
    u = spin(was, c.wr * L);
  return { late, miss: d(late), slant: Math.hypot(v[0] - u[0], v[1] - u[1], v[2] - u[2]) / Math.hypot(...was) };
}
const good = (c, q) => Math.abs(q.late) <= c.tol && q.miss <= c.far && q.slant <= SLANT;
// the first pass: at the start the station is (ph - tau) seconds of its lap behind
function pass0(c, ph) {
  const w = ((c.back ? -1 : 1) * TAU) / c.TB;
  return mod(((ph - c.tau) * w) / (w - c.wr), c.pass);
}
function padTurned(c, due, ph) {
  const p0 = pass0(c, ph);
  for (let k = Math.ceil((due - p0) / c.pass - 1e-9), z = 0; z < 4096; z++, k++) {
    const L = p0 + k * c.pass,
      q = passing(c, L, ph);
    if (!good(c, q)) continue;
    const dock = L + c.tau + q.late;
    return { L, G: L, E: dock, dock, n: 0, nb: 0, x: 0, miss: q.miss, ok: true };
  }
  return null;
}
// the planned rule: turned, unless so few passes fit that the exact window comes more often
function padUse(c, ph) {
  let n = 0;
  const p0 = pass0(c, ph);
  for (let k = 0; k < 360; k++) {
    const q = passing(c, p0 + k * c.pass, ph);
    if (good(c, q)) n++;
  }
  return n / 360;
}
// With the low orbit that was flown (c.park): that orbit is round, so the ship may leave it after any part of a lap. The launch turns with
// its ground, and the path to the station stays where it was in space: the station is there once in every lap of its own. For a
// level station only: a tilted one needs its plane too. G: leaves the low orbit; at: its angle there, 0 where the path begins.
function padParked(c, due, ph) {
  const w = TAU / (4 * c.up);
  for (let k = Math.ceil((due + c.tau - ph) / c.TB); ; k++) {
    const dock = ph + k * c.TB,
      G = dock - c.tau + c.up,
      L = G - c.up - part(-c.wr * (G - c.up)) / (w - c.wr);
    if (L >= due - 1e-6) return { L, G, E: dock, dock, n: 0, nb: 0, x: 0, miss: 0, at: (t) => w * (t - G), ok: true };
  }
}
function padGen(c, due, ph) {
  if (c.park) return padParked(c, due, ph);
  if (c.useAt !== ph) {
    c.useAt = ph;
    c.use = padUse(c, ph);
    c.turned = c.use > 0 && c.pass / c.use <= c.TA * Math.max(1, c.TB / (2 * c.tol));
  }
  return c.turned ? padTurned(c, due, ph) : sameExact(c, due, ph);
}
// the same place on a flight by the low orbit, t seconds on the clock: up from its ground, round the low orbit, then the path to M
function posParked(c, r, t) {
  if (t >= r.G) return pos(c.mu, c.rD, c.rM, Math.min(t, r.dock) - r.G);
  const f = Math.min(1, Math.max(0, (t - r.L) / c.up)),
    a = f < 1 ? r.at(r.L + c.up) - (Math.PI / 2) * (1 - f * f) : r.at(t),
    h = c.R + (c.rD - c.R) * Math.sin((f * Math.PI) / 2);
  return [h * Math.cos(a), h * Math.sin(a)];
}
// where the ship is s seconds after liftoff, in the station's plane: a quarter lap of climb, then half way round to M
function posPad(c, s) {
  if (s >= c.up) return pos(c.mu, c.rD, c.rM, Math.min(s - c.up, c.tau - c.up));
  const f = Math.max(0, s / c.up),
    a = (-Math.PI / 2) * (1 - f),
    r = c.R + (c.rD - c.R) * Math.sin((f * Math.PI) / 2);
  return [r * Math.cos(a), r * Math.sin(a)];
}
