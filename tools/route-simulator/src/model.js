// ---- one trip between two places, and the next launch that fits. The bodies: bodies.js
const TOL = 1 / 120,
  LIM = 0.02;
// ---- both stations round one body. A, Bo: [lowest, highest] km. The ship leaves A at A's lowest point D and meets B at M,
// half way round. leave: the height (km) of D, when the ship left a stretched A elsewhere. tilt: B's plane against A's, about the line D to M. turn: how far B's highest point lies past M (degrees).
function same(body, A, Bo, tilt = 0, turn = 0, leave = A[0]) {
  const { mu, R, atm } = O[body],
    aA = R + (A[0] + A[1]) * 500,
    aB = R + (Bo[0] + Bo[1]) * 500,
    eB = ((Bo[1] - Bo[0]) * 500) / aB,
    nM = Math.PI - (turn * TAU) / 360,
    D = leave,
    rD = R + D * 1e3,
    rM = (aB * (1 - eB * eB)) / (1 + eB * Math.cos(nM)),
    M = Math.round((rM - R) / 1e3),
    name = "",
    sub = "",
    at = (rD + rM) / 2,
    v = (a) => Math.sqrt(mu * (2 / rD - 1 / a));
  const c = {
    kind: "same",
    body,
    b1: body,
    b2: body,
    h1: D,
    h2: M,
    name,
    sub,
    mu,
    R,
    atm,
    aA,
    aB,
    rD,
    rM,
    at,
    TA: per(mu, aA),
    TB: per(mu, aB),
    Tt: per(mu, at),
    tau: per(mu, at) / 2,
    vA: v(aA),
    vt: v(at),
    vo: Math.sqrt(mu / aA),
    tilt: (tilt * Math.PI) / 180,
    A0: A,
    B0: Bo,
    tiltD: tilt,
    turn,
    eB,
    nM,
  };
  c.max = LIM * c.vo;
  c.pl = places(c);
  c.lim = lims(c);
  return c;
}
// Where the ship can circle: at D, on any orbit between A's and the trip's, or on the trip just before it meets B. The game
// takes any moment of the recorded trip that is on record, but none beside B (nearer than 2.5 km). A coast in time warp is
// on record only where it starts and ends, so the page takes the ship out of warp a minute before the meeting: a fast one
// has its place there, and in a slow one, between two orbits of almost one height, the ship is beside B by then.
// lo, hi: the speeds of the recorded flight at the place.
const OUT = 60,
  BESIDE = 2500;
function places(c) {
  const h = Math.sqrt(c.mu * c.aB * (1 - c.eB * c.eB)),
    vM = Math.sqrt(c.mu * (2 / c.rM - 1 / c.at)),
    // B at M: along its way, up or down, and out of the ship's plane
    along = h / c.rM,
    up = (c.mu / h) * c.eB * Math.sin(c.nM),
    pass = Math.hypot(along * Math.cos(c.tilt) - vM, along * Math.sin(c.tilt), up),
    o = [{ r: c.rD, lo: Math.min(c.vA, c.vt), hi: Math.max(c.vA, c.vt) }];
  if (pass * OUT > BESIDE) {
    const r = c.rM + 0.5 * (vM * vM - c.mu / c.rM) * (OUT * OUT) / c.rM,
      v = Math.sqrt(c.mu * (2 / r - 1 / c.at));
    o.push({ r, lo: v, hi: v });
  }
  return o.map((p) => reach(c, p));
}
// la: the laps a place allows, each burn changing the speed by half the limit, on an orbit that stays out of the air. As in
// the game, a body without air has no lower limit but its ground.
function reach(c, p) {
  const f = (v) => per(c.mu, 1 / (2 / p.r - (v * v) / c.mu)),
    low = Math.sqrt(c.mu * (2 / p.r - 2 / (p.r + c.R + (O[c.body].air ? c.atm : 0))));
  p.la = [f(Math.max(p.lo - c.max / 2, Math.min(low, p.lo))), f(p.hi + c.max / 2)];
  return p;
}
// how far B may be from its place for a flight as recorded: 3 degrees, less on a very short trip
const slack = (c) => Math.max(1, Math.min(c.TB * TOL, (0.05 * c.tau) / 1.55));
function lims(c) {
  return [Math.min(...c.pl.map((p) => p.la[0])), Math.max(...c.pl.map((p) => p.la[1]))];
}
function smaOf(c, T) {
  return Math.cbrt(c.mu * (T / TAU) ** 2);
}
// the extra fuel of an orbit with a lap of Tp, and the place it is flown at; null when no place allows it
function cost(c, Tp) {
  let b = null;
  c.pl.forEach((p, i) => {
    if (Tp < p.la[0] - 1e-6 || Tp > p.la[1] + 1e-6) return;
    const v = Math.sqrt(c.mu * (2 / p.r - 1 / smaOf(c, Tp))),
      x = Math.round(200 * Math.max(0, p.lo - v, v - p.hi)) / 100;
    if (!b || x < b[0]) b = [x, i];
  });
  return b;
}
function sameGen(c, due, ph) {
  const lim = c.lim,
    e0 = slack(c),
    k0 = Math.ceil(due / c.TA - 1e-9);
  let m = Math.ceil((k0 * c.TA + c.tau - ph - e0) / c.TB);
  for (let z = 0; z < 2000; z++, m++) {
    const dock = ph + m * c.TB;
    let b = null;
    for (let k = Math.floor((dock - c.tau + e0) / c.TA); k >= k0; k--) {
      const E = dock - c.tau - k * c.TA;
      if (Math.abs(E) <= e0) {
        b = { x: 0, n: 0, k, Tp: 0, at: 0 };
        break;
      }
      const n0 = Math.max(1, Math.ceil(E / lim[1] - 1e-12));
      if (n0 > 400 || (b && !b.x && n0 >= b.n)) break;
      for (let n = n0; n <= Math.min(400, Math.floor(E / lim[0] + 1e-12)); n++) {
        const x = cost(c, E / n);
        // the least fuel, then the fewest laps, then the latest launch
        if (x && (!b || x[0] < b.x || (x[0] == b.x && n < b.n))) b = { x: x[0], n, k, Tp: E / n, at: x[1] };
        if (x && !x[0]) break;
      }
    }
    if (!b) continue;
    const L = b.k * c.TA,
      r = { L, dock, x: b.x, ok: true };
    if (!b.n) return { ...r, G: L, E: dock, n: 0, Tp: 0, nb: 0 };
    if (b.at) return { ...r, G: L, E: L + c.tau, n: 0, Tp: 0, nb: b.n, Tb: b.Tp };
    return { ...r, G: dock - c.tau, E: dock, n: b.n, Tp: b.Tp, nb: 0 };
  }
  return null;
}
function sameNow(c, due, ph) {
  const tol = c.TB * TOL,
    k = Math.ceil(due / c.TA - 1e-9);
  let b = null,
    inc = false;
  for (let i = 0; ; i++) {
    const L = (k + i) * c.TA;
    if (L > due + 43200 && !inc) break;
    if (b && L >= b.s) break;
    for (let n = 0; n <= 30; n++) {
      const s = L + n * c.Tt;
      if (b && s >= b.s) break;
      const e = near(L + c.tau + n * c.Tt - ph, c.TB);
      if (Math.abs(e) <= tol) {
        b = { s, L, n, e };
        if (L <= due + 43200) inc = true;
        break;
      }
    }
  }
  if (b)
    return { L: b.L, G: b.s, E: b.s + c.tau - b.e, dock: b.s + c.tau - b.e, n: b.n, Tp: c.Tt, nb: 0, x: 0, ok: true };
  const m = Math.ceil((due + c.tau - ph) / c.TB),
    d = ph + m * c.TB;
  return { L: d - c.tau, G: d - c.tau, E: d, dock: d, n: 0, nb: 0, x: 0, ok: false };
}
function sameExact(c, due, ph) {
  const tol = c.TB * TOL,
    dr = near(c.TA, c.TB);
  let k = Math.ceil(due / c.TA - 1e-9);
  for (let i = 0; i < 3e5; i++) {
    const L = k * c.TA,
      e = near(L + c.tau - ph, c.TB);
    if (Math.abs(e) <= tol) return { L, G: L, E: L + c.tau - e, dock: L + c.tau - e, n: 0, nb: 0, x: 0, ok: true };
    if (Math.abs(dr) < 1e-3) return null;
    let j = 1;
    if (Math.abs(dr) < tol) {
      const g = dr > 0 ? -tol - e : e - tol;
      j = Math.max(1, Math.floor(mod(g, c.TB) / Math.abs(dr)));
    }
    k += j;
  }
  return null;
}
// ---- stations round two bodies
// the part of a lap that is left to go; what is a hair short of a whole lap is there already
const part = (f) => {
  const a = mod(f, TAU);
  return TAU - a < 1e-6 ? 0 : a;
};
// laps that fill a wait: w = d + j*T seconds, laps between lo and hi seconds long
function fit(T, lo, hi, d) {
  d = mod(d, T);
  if (d < 0.1 || T - d < 0.1) return { w: 0, n: 0, Tp: 0 };
  for (let j = 0; j < 4000; j++) {
    const w = d + j * T,
      n = Math.max(1, Math.ceil(w / hi - 1e-9));
    if (w / n >= lo - 1e-9) return { w, n, Tp: w / n };
  }
  return { w: d, n: 1, Tp: d };
}
// burn at height r to leave (or reach) the frame of `anc` with speed v there
function burn(b, r, v, anc) {
  if (b == anc) return v;
  const { mu } = O[b];
  v = edge(b, v, anc);
  return Math.sqrt(v * v + (2 * mu) / r) - Math.sqrt(mu / r);
}
// the speed against b at the edge of its space, for a ship that has the speed v against the outermost of the bodies between b
// and anc: from there down to b, moon by moon
function edge(b, v, anc) {
  const { par, a } = O[b];
  if (par == anc) return v;
  const u = edge(par, v, anc),
    { mu } = O[par];
  return Math.abs(Math.sqrt(u * u + (2 * mu) / a) - Math.sqrt(mu / a));
}
// ---- moons that have to be in place at one end of a trip. The path between two planets is aimed at the planet. When the ship
// starts at its moon, or at a moon of that moon, all of these have to stand to it as in the recorded flight: one clock for
// each, innermost first. T: how often a moon stands so to the way its own planet moves; p: the first time.
const clocks = (list, at) =>
    list.map((m) => {
      const T = 1 / Math.abs(1 / O[m].T - 1 / O[O[m].par].T);
      return { m, T, p: mod((at - O[m].l0) / (TAU / O[m].T), T) };
    }),
  outer = (C) => C[C.length - 1],
  // the recorded flight was at the moon at t: from now on in place means as then
  asThen = (C, t) => C.length > 1 && C.forEach((q) => (q.p = mod(t, q.T))),
  // t: a moment when the outermost one is in place. The nearest moment when all are: the innermost one exactly, and every one
  // further out as near as that lets it, half a lap of the one inside it at most.
  settle = (C, t) => {
    for (let i = C.length - 2; i >= 0; i--) t += near(C[i].p - t, C[i].T);
    return t;
  };
function cross(b1, h1, b2, h2, a1 = 0, a2 = 2) {
  const u1 = up(b1),
    u2 = up(b2),
    anc = u1.find((n) => u2.includes(n)),
    k1 = u1[u1.indexOf(anc) - 1] || null,
    k2 = u2[u2.indexOf(anc) - 1] || null,
    g = O[anc];
  const C1 = clocks(u1.slice(0, Math.max(0, u1.indexOf(k1))), 2),
    C2 = clocks(u2.slice(0, Math.max(0, u2.indexOf(k2))), 4),
    rA = O[b1].R + h1 * 1e3,
    rB = O[b2].R + h2 * 1e3,
    r1 = k1 ? O[k1].a : rA,
    r2 = k2 ? O[k2].a : rB,
    at = (r1 + r2) / 2;
  const c = {
    kind: "cross",
    anc,
    b1,
    b2,
    h1,
    h2,
    k1,
    k2,
    m1: C1.length ? b1 : null,
    m2: C2.length ? b2 : null,
    C1,
    C2,
    M1: C1.length ? outer(C1).T : 0,
    M2: C2.length ? outer(C2).T : 0,
    rA,
    rB,
    r1,
    r2,
    mu: g.mu,
    R: g.R,
    TA: per(O[b1].mu, rA),
    TB: per(O[b2].mu, rB),
    Tt: per(g.mu, at),
    tau: per(g.mu, at) / 2,
    T1: per(g.mu, r1),
    T2: per(g.mu, r2),
  };
  c.turn = !O[anc].par || (k1 && k2); // the whole flight is turned to follow the bodies
  c.syn = 1 / Math.abs(1 / c.T1 - 1 / c.T2);
  const el = (b, r) => per(O[b].mu, (r + 0.8 * O[b].soi) / 2);
  c.la = k1 ? [c.TA, el(b1, rA)] : [Math.min(c.T1, c.Tt), Math.max(c.T1, c.Tt)];
  c.lb = k2 ? [c.TB, el(b2, rB)] : [Math.min(c.T2, c.Tt), Math.max(c.T2, c.Tt)];
  const v = (r) => Math.sqrt(g.mu * (2 / r - 1 / at)),
    vi1 = Math.abs(v(r1) - Math.sqrt(g.mu / r1)),
    vi2 = Math.abs(v(r2) - Math.sqrt(g.mu / r2));
  c.dv = burn(b1, rA, vi1, anc) + burn(b2, rB, vi2, anc);
  c.max = LIM * c.dv;
  // angles in the common frame; first moment the pair is in place
  c.w1 = TAU / c.T1;
  c.w2 = TAU / c.T2;
  c.a1 = k1 ? O[k1].l0 : a1;
  c.a2 = k2 ? O[k2].l0 : a2;
  if (c.turn && Math.abs(c.T1 / c.T2 - 1) < STILL) {
    // two bodies on one orbit never move against each other: the ship can leave at any time, always on the same path, which is
    // the cheapest one between two places that far apart
    c.still = true;
    c.dv = 0;
    c.tau = c.T1 * TOL;
    for (let f = 0.1, b = Infinity; f < 1.9; f += 0.005) {
      const x = trip(c, 0, f * c.T1);
      if (x < b) [b, c.tau] = [x, f * c.T1];
    }
    c.dv = trip(c, 0, c.tau);
    c.max = LIM * c.dv;
    c.syn = c.TA;
    c.W0 = 0;
  } else if (c.turn) {
    const need = Math.PI - c.w2 * c.tau,
      now = c.a2 - c.a1,
      dw = c.w2 - c.w1;
    c.W0 = mod((need - now) / dw, c.syn);
  } else if (k2)
    c.W0 = mod((1.1 - c.a2) / c.w2, c.T2) - c.tau; // moon back at its recorded place on arrival
  else c.W0 = mod((1.1 - c.a1) / c.w1, c.T1);
  c.P = c.turn ? c.syn : k2 ? c.T2 : c.T1;
  // where the ship leaves or reaches an orbit round anc, when the moon at the other end has moons to wait for
  if (!c.turn && c.m2) c.a1 = 1.1 - Math.PI;
  if (!c.turn && c.m1) c.a2 = 1.1 - Math.PI;
  return c;
}
// flight time -> speeds, two points in one plane (universal variables)
function lamb(mu, r1, r2, th, dt) {
  th = mod(th, TAU);
  if (Math.abs(th - Math.PI) < 1e-4) th += 2e-4;
  const A = Math.sin(th) * Math.sqrt((r1 * r2) / (1 - Math.cos(th)));
  const F = (z) => {
    const s = Math.sqrt(Math.abs(z)),
      C = z > 1e-6 ? (1 - Math.cos(s)) / z : z < -1e-6 ? (Math.cosh(s) - 1) / -z : 0.5,
      S = z > 1e-6 ? (s - Math.sin(s)) / (s * z) : z < -1e-6 ? (Math.sinh(s) - s) / (s * -z) : 1 / 6;
    y = r1 + r2 + (A * (z * S - 1)) / Math.sqrt(C);
    return y <= 0 ? -dt : ((y / C) * Math.sqrt(y / C) * S + A * Math.sqrt(y)) / Math.sqrt(mu) - dt;
  };
  let y = 0,
    lo = -30,
    hi = TAU * TAU * 0.98,
    fl = F(lo),
    fh = F(hi),
    side = 0;
  for (let i = 0; i < 80; i++) {
    let z = i < 3 || i % 4 == 3 ? (lo + hi) / 2 : (lo * fh - hi * fl) / (fh - fl);
    const q = F(z);
    if (Math.abs(q) < 1e-9 * dt) break;
    if (q < 0) {
      lo = z;
      fl = q;
      if (side < 0) fh /= 2;
      side = -1;
    } else {
      hi = z;
      fh = q;
      if (side > 0) fl /= 2;
      side = 1;
    }
  }
  const f = 1 - y / r1,
    g = A * Math.sqrt(y / mu),
    gd = 1 - y / r2,
    c = Math.cos(th),
    s = Math.sin(th);
  return [
    [(r2 * c - f * r1) / g, (r2 * s) / g],
    [(gd * r2 * c - r1) / g, (gd * r2 * s) / g],
  ];
}
const trip = (c, G, E) => costOf(c, c.a2 + c.w2 * E - c.a1 - c.w1 * G, E - G);
// what a path costs more than the recorded one, when it goes `th` round the middle body in dt seconds
function costOf(c, th, dt) {
  const m = lamb(c.mu, c.r1, c.r2, th, dt),
    C = Math.cos(th),
    S = Math.sin(th),
    v1 = Math.sqrt(c.mu / c.r1),
    v2 = Math.sqrt(c.mu / c.r2);
  const i1 = Math.hypot(m[0][0], m[0][1] - v1),
    i2 = Math.hypot(m[1][0] + v2 * S, m[1][1] - v2 * C);
  return Math.max(0, burn(c.b1, c.rA, i1, c.anc) + burn(c.b2, c.rB, i2, c.anc) - c.dv);
}
function best(f, x0, w) {
  let b = x0,
    fb = f(x0);
  for (let s = w; s > w / 400; s /= 2)
    for (const q of [b - s, b + s]) {
      const v = f(q);
      if (v < fb) {
        fb = v;
        b = q;
      }
    }
  return [b, fb];
}
// the cheapest path of window j that has the moons in place: [extra m/s, arrives, leaves], or nothing when none fits. A new path to
// another planet is outside the 2% limit. It is the same whoever asks, so it is worked out once.
function pathOf(c, j) {
  if (!c.done) c.done = new Map();
  if (!c.done.has(j)) c.done.set(j, cheapest(c, c.W0 + j * c.P));
  return c.done.get(j);
}
function cheapest(c, W) {
  if (!c.M1 && !c.M2) return [0, W + c.tau, W];
  const w = c.syn * 0.2,
    Gs = [],
    Es = [],
    all = [],
    N = 24,
    F = W + c.tau,
    // a moon that is in place less often than a window comes (from a low orbit round the Sun; or a moon that takes a year): then
    // it decides, and the path starts from the moment when the two ends lie opposite each other
    slow1 = c.M1 > c.P,
    slow2 = c.M2 > c.P;
  if (slow1) Gs.push(settle(c.C1, W - c.P / 2 + mod(outer(c.C1).p - W + c.P / 2, c.M1)));
  else if (c.M1) {
    const s = Math.max(c.M1, (2 * w) / N),
      { p } = outer(c.C1),
      g0 = W + near(p - W, c.M1);
    for (let g = W - w + mod(p - (W - w), c.M1); g < W + w; g += Math.max(1, Math.round(s / c.M1)) * c.M1)
      Gs.push(settle(c.C1, g));
    for (let i = -3; i <= 3; i++) Gs.push(settle(c.C1, g0 + i * c.M1));
  }
  if (c.M2) {
    const e0 = F + near(outer(c.C2).p - F, c.M2);
    for (let i = -12; i <= 12; i++) {
      const e = settle(c.C2, e0 + i * c.M2);
      if (Math.abs(e - F) < (slow2 ? 0.51 * c.P : 0.35 * c.tau)) Es.push(e);
    }
  }
  const add = (g, e, x) => {
    x = Math.round(x * 100) / 100;
    if (x < 1e6) all.push([x, e, g]);
  };
  if (c.M1 && c.M2) {
    for (const g of new Set(Gs)) for (const e of Es) add(g, e, trip(c, g, e));
  } else if (c.M1)
    for (const g of new Set(Gs)) {
      const e0 = g + c.tau + (slow1 ? near(c.a1 + c.w1 * g + Math.PI - c.a2 - c.w2 * (g + c.tau), TAU) / c.w2 : 0),
        [e, x] = best((e) => (e > g + 0.3 * c.tau ? trip(c, g, e) : 1e9), e0, slow1 ? Math.min(0.2 * c.tau, 0.1 * c.T2) : 0.2 * c.tau);
      add(g, e, x);
    }
  else
    for (const e of Es) {
      const g0 = slow2 ? W + near((c.a2 + c.w2 * e - Math.PI - c.a1) / c.w1 - W, c.T1) : e - c.tau,
        [g, x] = best((g) => (e > g + 0.3 * c.tau ? trip(c, g, e) : 1e9), g0, slow2 ? Math.min(0.2 * c.tau, 0.1 * c.T1) : 0.2 * c.tau);
      add(g, e, x);
    }
  return all.sort((a, b) => a[0] - b[0] || a[1] - b[1])[0];
}
// Laps beside a station that turns with w (radians a second), until the angle `a` is gone: T, lo and hi are the lap of the station
// and the shortest and longest lap of the ship.
const NO = { w: 0, n: 0, Tp: 0 };
// The two ends of a trip between stations. before(G): the laps from the start until the path begins at G. after(E): the laps from
// its end until the dock. The side on which the ship leaves a body turns with the way of that body (for a planet and its own moon:
// with the moon). ph: when B stands where the path of window 0 needs it. On its way round the Sun a station needs no laps.
function stations(c, ph) {
  const lap = (b, T, la, s, t0) => {
    if (c.turn && b == c.anc) return () => NO;
    const m = O[b == c.anc ? c.k1 || c.k2 : b].T;
    return (t) => fit(T, la[0], la[1], s * (t - ph * (s < 0) - ((t - t0) * T) / m));
  };
  return { up: 0, dn: 0, before: lap(c.b1, c.TA, c.la, 1, c.W0), after: lap(c.b2, c.TB, c.lb, -1, c.W0 + c.tau) };
}
// The next launch from `due` on. x: the ends of the trip: up and dn, the seconds from the ground up to the path and down from it, and before
// and after, as in stations(). x.soon: when a later launch is there sooner, that one (G4).
function crossGen(c, due, x) {
  let j = Math.max(0, Math.floor((due - c.W0) / c.P)),
    r = null,
    n = 0;
  for (let z = 0; r ? x.soon && z < n + 20 && c.W0 + (j - 1) * c.P + 0.85 * c.tau < r.dock : z < 400; z++, j++) {
    const q = pathOf(c, j);
    if (!q) continue;
    const [m, E, G] = q,
      a = x.before(G),
      L = G - x.up - a.w;
    if (L < due - 0.5 || (r && E >= r.dock)) continue;
    const f = flown(L, G, E, a, x.after(E), x.dn, m);
    if (!r) n = z;
    if (!r || f.dock < r.dock - 1) r = f;
  }
  return r;
}
// one flight, in the form that all rules give back. L: leaves its start; G, E: start and end of the path; dock: is there. n laps of
// Tp seconds before the path and nb laps of Tb after it; at, at2: the place of the ship on them, when they are laps of a low orbit.
const flown = (L, G, E, a, b, dn, x) => ({
  L,
  G,
  E,
  dock: E + b.w + dn,
  n: a.n,
  Tp: a.Tp,
  nb: b.n,
  Tb: b.Tp,
  x,
  ok: true,
  ...(a.at ? { at: a.at } : {}),
  ...(b.at ? { at2: b.at } : {}),
});
function crossExact(c, due, ph, maxw = 400) {
  const tP = c.P * TOL,
    p1 = c.m1 && outer(c.C1).p,
    p2 = c.m2 && outer(c.C2).p,
    inner = (C, t) => C.slice(0, -1).every((q) => Math.abs(near(t - q.p, q.T)) <= q.T * TOL);
  let j = Math.max(0, Math.floor((due - c.W0 - tP) / c.P));
  for (let z = 0; z < maxw; z++, j++) {
    const W = c.W0 + j * c.P,
      a = Math.max(W - tP, due),
      e = W + tP;
    const step = c.m1 ? c.M1 : 1e99;
    for (let g0 = c.m1 ? a - 2 * c.M1 * TOL + mod(p1 - (a - 2 * c.M1 * TOL), c.M1) : 0; g0 < e + c.P; g0 += step) {
      const lo = c.m1 ? Math.max(a, g0 - c.M1 * TOL) : a,
        hi = c.m1 ? Math.min(e, g0 + c.M1 * TOL) : e;
      if (c.m1 && g0 - c.M1 * TOL > e) break;
      for (let k = Math.ceil(lo / c.TA); k * c.TA <= hi; k++) {
        const G = k * c.TA,
          E = G + c.tau;
        if (c.m2 && Math.abs(near(E - p2, c.M2)) > c.M2 * TOL) {
          const s = mod(p2 - c.M2 * TOL - E, c.M2);
          if (s > c.TA) k += Math.floor(s / c.TA) - 1;
          continue;
        }
        const x = near(E - ph, c.TB);
        if (Math.abs(x) <= c.TB * TOL && inner(c.C1, G) && inner(c.C2, E)) return { L: G, G, E: E - x, dock: E - x, n: 0, nb: 0, x: 0, ok: true };
      }
      if (!c.m1) break;
    }
  }
  return null;
}
// B seen from the body, s seconds after it was at M (M lies at angle 180 degrees)
function kepE(M, e) {
  let E = e > 0.8 ? Math.PI : M;
  for (let i = 0; i < 30; i++) {
    const d = (E - e * Math.sin(E) - M) / (1 - e * Math.cos(E));
    E -= d;
    if (Math.abs(d) < 1e-11) break;
  }
  return E;
}
function posB(c, s) {
  const e = c.eB,
    E0 = 2 * Math.atan(Math.sqrt((1 - e) / (1 + e)) * Math.tan(c.nM / 2)),
    M = mod(E0 - e * Math.sin(E0) + (TAU * s) / c.TB, TAU),
    E = kepE(M, e),
    nu = 2 * Math.atan2(Math.sqrt(1 + e) * Math.sin(E / 2), Math.sqrt(1 - e) * Math.cos(E / 2)),
    r = c.aB * (1 - e * Math.cos(E)),
    w = Math.PI + nu - c.nM;
  return [r * Math.cos(w), r * Math.sin(w)];
}
// ---- one entry point
const make = (b1, h1, b2, h2) => (b1 == b2 ? same(b1, [h1, h1], [h2, h2]) : cross(b1, h1, b2, h2));
const gen = (c, d, p) => (c.kind == "same" ? sameGen(c, d, p) : c.kind == "pad" ? padGen(c, d, p) : crossGen(c, d, stations(c, p))),
  exact = (c, d, p) => (c.kind == "cross" ? crossExact : sameExact)(c, d, p),
  now = sameNow;
function chain(f, N, end) {
  let d = 0,
    o = [];
  for (let i = 0; i < N; i++) {
    const r = f(d);
    if (!r) break;
    o.push(r);
    d = r.dock;
    if (end && d > end) break;
  }
  return o;
}
function mean(c, f, N = 8) {
  const R = chain((d) => f(c, d, c.kind == "same" ? c.tau + 0.37 * c.TB : 0.37 * c.TB), N);
  return R.length < 2 ? Infinity : (R[R.length - 1].dock - R[0].dock) / (R.length - 1);
}
